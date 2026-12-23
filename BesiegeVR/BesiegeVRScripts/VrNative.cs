using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The native plugin (libbesiegevr.so in Besiege_Data/Plugins/x86_64, built from plugin/):
    /// the OpenXR side, in the game. Requests that were HTTP to the separate helper are calls here
    /// (same paths and answers, docs/PROTOCOL.md), and the eyes reach it by a render event
    /// after the compositor has drawn them, carrying the pose they were rendered with.
    /// </summary>
    public static class VrNative
    {
        const string Lib = "besiegevr";

        [DllImport(Lib)] static extern int bvr_start(string logPath);
        [DllImport(Lib)] static extern void bvr_shutdown();
        [DllImport(Lib)] static extern IntPtr bvr_render_event_func();
        [DllImport(Lib)] static extern int bvr_have_context();
        [DllImport(Lib)] static extern int bvr_eyes_drawn(uint poseId, int width, int height, int eyeWidth, int eyeHeight);
        [DllImport(Lib)] static extern int bvr_request(string target, out int length);
        [DllImport(Lib)] static extern int bvr_response(byte[] buffer, int capacity);
        [DllImport(Lib)] static extern void bvr_haptic(int hand, float amplitude, float seconds, float hz, float delay);
        [DllImport(Lib)] static extern int bvr_fetch(string url);
        [DllImport(Lib)] static extern int bvr_fetch_status(out int length);
        [DllImport(Lib)] static extern int bvr_fetch_read(byte[] buffer, int capacity);
        [DllImport(Lib)] static extern int bvr_fetch_error(System.Text.StringBuilder buffer, int capacity);

        /// <summary>Starts an HTTPS GET through the plugin's libcurl (Unity 5.4's own TLS fails on
        /// GitHub). False if the plugin is missing or a fetch is still running.</summary>
        public static bool Fetch(string url)
        {
            if (!available) return false;
            return bvr_fetch(url) != 0;
        }

        /// <summary>0 while the fetch runs; then the HTTP status, or -1 with FetchError.</summary>
        public static int FetchStatus()
        {
            int length;
            return available ? bvr_fetch_status(out length) : -1;
        }

        public static byte[] FetchBody()
        {
            int length;
            bvr_fetch_status(out length);
            byte[] body = new byte[length];
            if (length > 0) bvr_fetch_read(body, length);
            return body;
        }

        public static string FetchError()
        {
            System.Text.StringBuilder b = new System.Text.StringBuilder(512);
            bvr_fetch_error(b, 512);
            return b.ToString();
        }

        static bool available;
        static IntPtr renderEvent;
        static bool haveContext;

        public static bool Available { get { return available; } }

        /// <summary>Loads the plugin and starts its VR thread. False if it is not installed.</summary>
        public static bool Start()
        {
            if (available) return true;
            // The plugin takes the frame from the game's OpenGL context. Besiege draws with
            // Direct3D 11 on Windows unless started with -force-glcore (Steam launch option).
            string api = SystemInfo.graphicsDeviceType.ToString();
            if (!api.StartsWith("OpenGL"))
            {
                VrLog.Warn("the game draws with " + api + ", not OpenGL: VR needs Besiege started with -force-glcore"
                           + " (Steam: Besiege, Properties, Launch options)");
                return false;
            }
            try
            {
                bvr_start(VrPaths.Config("vr.log"));
                renderEvent = bvr_render_event_func();
                available = true;
                VrLog.Info("native plugin started; its log is " + VrPaths.Config("vr.log"));
            }
            catch (Exception e)
            {
                VrLog.Warn("native plugin not loaded (is " + (Application.platform == RuntimePlatform.WindowsPlayer ? "besiegevr.dll" : "libbesiegevr.so")
                           + " in Besiege_Data/Plugins/x86_64?): " + e.Message);
            }
            return available;
        }

        public static void Shutdown()
        {
            if (!available) return;
            try { bvr_shutdown(); }
            catch (Exception) { }
        }

        /// <summary>Every frame: until the plugin has seen the game's GL context, show it on the render thread.</summary>
        public static void Tick()
        {
            if (!available || haveContext) return;
            if (bvr_have_context() != 0)
            {
                haveContext = true;
                return;
            }
            GL.IssuePluginEvent(renderEvent, 0);
        }

        /// <summary>
        /// From the compositor's OnPostRender, after drawing the menus: hand this frame over, the
        /// window and then each eye. An eye is handed over by making its texture the render
        /// target before its event: on the render thread the plugin copies whatever framebuffer
        /// is bound, which needs no texture handle (asking Unity for one waits for its render
        /// thread, and the handle changed under us while scenes loaded).
        /// </summary>
        public static void EyesDrawn(uint poseId, RenderTexture left, RenderTexture right)
        {
            if (!available || left == null || right == null) return;
            int e = bvr_eyes_drawn(poseId, Screen.width, Screen.height, left.width, left.height);
            GL.IssuePluginEvent(renderEvent, e);
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = left;
            GL.IssuePluginEvent(renderEvent, e + 1);
            RenderTexture.active = right;
            GL.IssuePluginEvent(renderEvent, e + 2);
            RenderTexture.active = before;
        }

        /// <summary>Vibrates a controller (0 left, 1 right) `delay` seconds from now (VrHaptics).</summary>
        public static void Haptic(int hand, float amplitude, float seconds, float hz, float delay)
        {
            if (available) bvr_haptic(hand, amplitude, seconds, hz, delay);
        }

        /// <summary>One request of the protocol: the status (200, 503, 404), the answer in `body`.</summary>
        public static int Request(string target, out byte[] body)
        {
            body = null;
            if (!available) return 0;
            int length;
            int status = bvr_request(target, out length);
            body = new byte[length];
            if (length > 0) bvr_response(body, length);
            return status;
        }
    }
}
