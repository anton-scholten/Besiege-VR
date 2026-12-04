using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The native plugin (libbesiegevr.so in Besiege_Data/Plugins/x86_64, built from helper/):
    /// the OpenXR side, in the game. Requests that were HTTP to the helper are calls here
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
        [DllImport(Lib)] static extern int bvr_eyes_drawn(uint poseId, int width, int height);
        [DllImport(Lib)] static extern int bvr_request(string target, out int length);
        [DllImport(Lib)] static extern int bvr_response(byte[] buffer, int capacity);

        static bool available;
        static IntPtr renderEvent;
        static bool haveContext;

        public static bool Available { get { return available; } }

        /// <summary>Loads the plugin and starts its VR thread. False if it is not installed.</summary>
        public static bool Start()
        {
            if (available) return true;
            try
            {
                bvr_start(VrPaths.Config("vr.log"));
                renderEvent = bvr_render_event_func();
                available = true;
                VrLog.Info("native plugin started; its log is " + VrPaths.Config("vr.log"));
            }
            catch (Exception e)
            {
                VrLog.Warn("native plugin not loaded (is libbesiegevr.so in Besiege_Data/Plugins/x86_64?): " + e.Message);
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

        /// <summary>From the compositor's OnPostRender, after drawing: hand this frame over.</summary>
        public static void EyesDrawn(uint poseId)
        {
            if (!available) return;
            GL.IssuePluginEvent(renderEvent, bvr_eyes_drawn(poseId, Screen.width, Screen.height));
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
