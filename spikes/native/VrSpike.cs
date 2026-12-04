// Spike for docs/NATIVE-PLAN.md, questions 1-3. Throwaway: not part of the mod.
//
// 1. Does a loader outside the mod loader (Loader.cs, on UnityDoorstop) load this into
//    Besiege (Unity 5.4), from a shell and from Steam? Do Cecil call-site rewrites of
//    Input.mousePosition take? Does P/Invoke reach a native plugin?
// 2. Does the native plugin get Unity's GL context on the render thread, and see the
//    GL name of a RenderTexture?
// 3. Can that plugin run OpenXR in-process, on a thread of its own with a context shared
//    with Unity's, and show the game's texture in the headset at the headset's rate?
//
// Log: ~/.config/besiege-vr/loader.log (loader and this component) and ~/.config/besiege-vr/spike.log (native).
using System;
using System.Collections;
using System.Runtime.InteropServices;
using UnityEngine;

public class VrSpike : MonoBehaviour
{
    [DllImport("vrspike")] static extern int vrspike_version();
    [DllImport("vrspike")] static extern IntPtr vrspike_render_event_func();
    [DllImport("vrspike")] static extern void vrspike_set_texture(IntPtr tex, int w, int h);
    [DllImport("vrspike")] static extern IntPtr vrspike_status();
    [DllImport("vrspike")] static extern void vrspike_shutdown();

    IntPtr renderEvent = IntPtr.Zero;
    RenderTexture rt;
    IntPtr sentName = IntPtr.Zero;
    int frames;
    float since;
    int gameFps;

    void Awake()
    {
        Log("spike loaded: Unity " + Application.unityVersion + ", graphics " +
                       SystemInfo.graphicsDeviceVersion + ", multithreaded " +
                       SystemInfo.graphicsMultiThreaded);
        try
        {
            Log("native: vrspike_version " + vrspike_version());
            renderEvent = vrspike_render_event_func();
        }
        catch (Exception e) { Log("native: " + e); }
        string cap = Environment.GetEnvironmentVariable("VRSPIKE_GAME_FPS");
        if (!string.IsNullOrEmpty(cap))
        {
            gameFps = int.Parse(cap);
            Log("game held to " + cap + " fps");
        }
        StartCoroutine(EndOfFrame());
    }

    IEnumerator EndOfFrame()
    {
        WaitForEndOfFrame wait = new WaitForEndOfFrame();
        while (true)
        {
            yield return wait;
            try { Tick(); }
            catch (Exception e) { Log("tick: " + e); renderEvent = IntPtr.Zero; }
        }
    }

    void Tick()
    {
        frames++;
        if (gameFps > 0)
        {
            // Besiege sets its own cap and vsync from its settings; insist every frame.
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = gameFps;
        }
        if (renderEvent == IntPtr.Zero) return;
        if (rt == null) rt = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32);
        if (!rt.IsCreated()) { rt.Create(); Log("render texture (re)created"); }
        // Unity can recreate the texture (screen resize, fullscreen switch): pass its native
        // name on whenever it changes, or the plugin copies whatever now has the old name.
        IntPtr name = rt.GetNativeTexturePtr();
        if (name != sentName)
        {
            Log("texture name " + sentName + " -> " + name);
            sentName = name;
            vrspike_set_texture(name, rt.width, rt.height);
        }
        Camera c = PickCamera();
        if (c != null)
        {
            RenderTexture old = c.targetTexture;
            c.targetTexture = rt;
            c.Render();
            c.targetTexture = old;
        }
        else
        {
            RenderTexture.active = rt;
            float s = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3f);
            GL.Clear(true, true, new Color(s, 0.2f, 1f - s, 1f));
            RenderTexture.active = null;
        }
        GL.IssuePluginEvent(renderEvent, 1);

        since += Time.unscaledDeltaTime;
        if (since >= 2f)
        {
            Log(string.Format("{0:F0} game fps, cursor reads {1}, native: {2}",
                frames / since, BesiegeVRSpike.VrInput.Reads, Marshal.PtrToStringAnsi(vrspike_status())));
            frames = 0;
            since = 0f;
        }
    }

    string lastPick = "";

    // Camera.main, else the enabled camera with the lowest depth (the world, under the
    // interface cameras). Logs the choice and every camera whenever the choice changes.
    Camera PickCamera()
    {
        Camera c = Camera.main;
        string why = "Camera.main";
        if (c == null)
        {
            why = "lowest depth";
            foreach (Camera k in Camera.allCameras)
                if (k.enabled && k.targetTexture == null && (c == null || k.depth < c.depth)) c = k;
        }
        string pick = c == null ? "none" : c.name + " (" + why + ")";
        if (pick != lastPick)
        {
            lastPick = pick;
            string all = "";
            foreach (Camera k in Camera.allCameras)
                all += " " + k.name + "[depth " + k.depth + (k.orthographic ? ", ortho" : "") +
                       (k.CompareTag("MainCamera") ? ", MainCamera" : "") + "]";
            Log("camera: " + pick + " in " + Application.loadedLevelName + "; cameras:" + all);
        }
        return c;
    }

    int dumps;
    float nextDump = 8f;

    // A few PNGs of what the camera drew into the texture, to tell a bad render from a bad
    // hand-off: ~/.config/besiege-vr/spike-N.png, alpha forced opaque in a second copy.
    void DumpNow()
    {
        if (dumps >= 4 || Time.unscaledTime < nextDump) return;
        nextDump = Time.unscaledTime + 10f;
        RenderTexture.active = rt;
        Texture2D t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
        t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        RenderTexture.active = null;
        string dir = System.IO.Path.Combine(Environment.GetEnvironmentVariable("HOME"), ".config/besiege-vr");
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "spike-" + dumps + ".png"), t.EncodeToPNG());
        Color32[] px = t.GetPixels32();
        for (int i = 0; i < px.Length; i++) px[i].a = 255;
        t.SetPixels32(px);
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "spike-" + dumps + "-opaque.png"), t.EncodeToPNG());
        Color32 c = px[px.Length / 2 + rt.width / 2];
        Log("dumped spike-" + dumps + ".png in " + Application.loadedLevelName + ", centre " + c.r + " " + c.g + " " + c.b);
        Destroy(t);
        dumps++;
    }

    static void Log(string s) { BesiegeVRSpike.Loader.Log("[spike] " + s); }

    void OnApplicationQuit()
    {
        try { vrspike_shutdown(); } catch (Exception) { }
    }
}
