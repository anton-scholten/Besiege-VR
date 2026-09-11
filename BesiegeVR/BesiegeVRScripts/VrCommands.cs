using UnityEngine;

namespace BesiegeVR
{
    /// <summary>The `vr` console command, and the camera/canvas inventory behind `vr dump`.</summary>
    public static class VrCommands
    {
        public static void Run(string[] args)
        {
            int i = args.Length > 0 && args[0] == "vr" ? 1 : 0;
            string verb = args.Length > i ? args[i] : "status";
            string value = args.Length > i + 1 ? args[i + 1] : "";
            VrRig rig = VrRig.Instance;
            if (rig == null)
            {
                VrLog.Warn("not running");
                return;
            }

            switch (verb)
            {
                case "on":
                case "off":
                    VrSettings.Enabled = verb == "on";
                    VrSettings.Save();
                    break;
                case "recenter":
                    rig.Recenter();
                    break;
                case "mode":
                    rig.SetMode(value == "table" ? VrSettings.ModeTable : VrSettings.ModeFollow);
                    break;
                case "scale":
                    rig.SetScale(VrSettings.Parse(value, rig.CurrentScale()));
                    break;
                case "port":
                    VrSettings.Port = VrSettings.ParseInt(value, VrSettings.Port);
                    VrSettings.Save();
                    break;
                case "dump":
                    Dump();
                    return;
                case "pick":
                    rig.LogPick();
                    return;
                case "stats":
                    rig.LogStats();
                    return;
                case "eyescale":
                    VrSettings.EyeScale = Mathf.Clamp(VrSettings.Parse(value, VrSettings.EyeScale), 0.25f, 1f);
                    VrSettings.Save();
                    break;
                case "reserve":
                    VrSettings.UiReserve = Mathf.Clamp(VrSettings.Parse(value, VrSettings.UiReserve), 0.1f, 0.6f);
                    VrSettings.Save();
                    break;
                case "uirate":
                    VrSettings.UiRate = Mathf.Max(0, VrSettings.ParseInt(value, VrSettings.UiRate));
                    VrSettings.Save();
                    break;
                case "effects":
                    VrSettings.HideEffects = value != "on";
                    VrSettings.Save();
                    break;
                case "screenui":
                    VrSettings.ScreenInterface = value == "on";
                    VrSettings.Save();
                    break;
            }
            VrLog.Info("enabled=" + VrSettings.Enabled + " helper=" + (rig.Link.Connected ? "connected" : "not connected")
                       + " port=" + VrSettings.Port + " active=" + rig.Active
                       + " mode=" + (VrSettings.Mode == VrSettings.ModeTable ? "table" : "follow")
                       + " scale=" + rig.CurrentScale());
        }

        /// <summary>Every scene camera and root canvas, for deciding what goes in the eyes and what in the panel.</summary>
        public static void Dump()
        {
            VrLog.Info("screen " + Screen.width + "x" + Screen.height + " fullscreen=" + Screen.fullScreen
                       + " colorSpace=" + QualitySettings.activeColorSpace + " aa=" + QualitySettings.antiAliasing
                       + " scene=" + Application.loadedLevelName + " main=" + (Camera.main != null ? Camera.main.name : "none"));

            foreach (Camera c in Resources.FindObjectsOfTypeAll<Camera>())
            {
                if (!c.gameObject.scene.IsValid()) continue;
                string components = "";
                foreach (Behaviour b in c.GetComponents<Behaviour>())
                    components += " " + b.ToString() + (b.enabled ? "" : "(off)");
                VrLog.Info("camera " + Path(c.transform)
                           + " active=" + c.gameObject.activeInHierarchy + " enabled=" + c.enabled
                           + " depth=" + c.depth + " mask=0x" + c.cullingMask.ToString("X8")
                           + " clear=" + c.clearFlags + " ortho=" + c.orthographic
                           + " fov=" + c.fieldOfView + " clip=" + c.nearClipPlane + ".." + c.farClipPlane
                           + " rect=" + c.rect + " target=" + (c.targetTexture != null ? c.targetTexture.name : "screen")
                           + " path=" + c.actualRenderingPath + " hdr=" + c.hdr
                           + " components:" + components);
            }

            foreach (Canvas cv in Resources.FindObjectsOfTypeAll<Canvas>())
            {
                if (!cv.gameObject.scene.IsValid() || !cv.isRootCanvas) continue;
                VrLog.Info("canvas " + Path(cv.transform)
                           + " active=" + cv.gameObject.activeInHierarchy + " mode=" + cv.renderMode
                           + " order=" + cv.sortingOrder + " layer=" + cv.gameObject.layer
                           + " camera=" + (cv.worldCamera != null ? cv.worldCamera.name : "none"));
            }

            // The menu inventory: every HUD child's screen rectangle, and the panes found.
            GameObject hud = GameObject.Find("HUD");
            if (hud != null)
            {
                foreach (Transform child in hud.transform)
                {
                    Rect r = new Rect();
                    bool measured = child.gameObject.activeInHierarchy && VrPanes.MeshRect(child, out r);
                    VrLog.Info("hud " + child.name + " active=" + child.gameObject.activeInHierarchy
                               + (measured ? " rect=" + r : " (nothing drawn)"));
                }
            }
            Rect whole = new Rect(0f, 0f, Screen.width, Screen.height);
            foreach (VrPane pane in VrPanes.Detect(whole, VrSettings.GameView))
                VrLog.Info("pane " + pane.Name + " rect=" + pane.Rect + (pane.ViewPinned ? " view-pinned" : " space-pinned"));

            if (MouseOrbit.hasInstance())
            {
                MouseOrbit o = MouseOrbit.Instance;
                VrLog.Info("MouseOrbit cam=" + Name(o.cam) + " farCam=" + Name(o.farCam) + " hud3Dcam=" + Name(o.hud3Dcam)
                           + " target=" + (o.target != null ? Path(o.target) : "none")
                           + " distance=" + o.distance + " isActive=" + o.isActive);
            }
        }

        static string Name(Camera c)
        {
            return c != null ? Path(c.transform) : "none";
        }

        static string Path(Transform t)
        {
            string path = t.name;
            while (t.parent != null)
            {
                t = t.parent;
                path = t.name + "/" + path;
            }
            return path;
        }
    }
}
