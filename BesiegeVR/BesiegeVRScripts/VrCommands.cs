using System.Collections.Generic;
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
            if (verb == "report")
            {
                try { VrLog.Info("report written: " + VrDiag.WriteReport() + " (send this file)"); }
                catch (System.Exception e) { VrLog.Warn("report not written: " + e.Message); }
                return;
            }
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
                case "scale":
                    rig.SetScale(VrSettings.Parse(value, rig.CurrentScale()));
                    break;
                case "freeze":
                    // Reprojection test: the plugin keeps submitting the last eyes at their pose.
                    byte[] answer;
                    VrNative.Request("/debug/freeze", out answer);
                    VrLog.Info("eyes " + (answer != null ? System.Text.Encoding.ASCII.GetString(answer).Trim() : "?"));
                    return;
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
                case "framerate":
                    if (VrSettings.ValidFrameRate(value))
                    {
                        VrSettings.FrameRate = value;
                        VrSettings.Save();
                    }
                    VrLog.Info("framerate " + VrSettings.FrameRate + ": game held to " + rig.PaceTarget() + " fps"
                               + " (auto, full, half or off)");
                    return;
                case "fan":
                    VrSettings.FanUi = value != "off";
                    VrSettings.Save();
                    VrLog.Info("fan " + (VrSettings.FanUi ? "on" : "off") + " for " + VrSettings.FanMenus);
                    return;
                case "menusapart":
                    VrSettings.MenusApart = value != "off";
                    VrSettings.Save();
                    break;
                case "buttons":
                    VrSettings.Buttons = value != "off";
                    VrSettings.Save();
                    break;
                case "screenui":
                    VrSettings.ScreenInterface = value == "on";
                    VrSettings.Save();
                    break;
                case "keys":
                    VrKeys.Load();
                    VrLog.Info("keys (" + VrPaths.Config("keys.txt") + "): " + VrKeys.Describe());
                    return;
            }
            VrLog.Info("enabled=" + VrSettings.Enabled + " headset=" + (rig.Link.Connected ? "connected" : "not connected")
                       + " active=" + rig.Active

                       + " scale=" + rig.CurrentScale());
        }

        /// <summary>Every scene camera and root canvas, for deciding what goes in the eyes and what in the panel.</summary>
        /// <summary>
        /// Scene roots holding renderers on the given layers (title screen: HUD 13, logo 19),
        /// with their children: what the title's interface is made of.
        /// </summary>
        public static void DumpLayers(int mask)
        {
            Dictionary<Transform, List<string>> roots = new Dictionary<Transform, List<string>>();
            List<Transform> order = new List<Transform>();
            foreach (Renderer r in Object.FindObjectsOfType<Renderer>())
            {
                if (((1 << r.gameObject.layer) & mask) == 0) continue;
                Transform root = r.transform.root;
                List<string> list;
                if (!roots.TryGetValue(root, out list))
                {
                    list = new List<string>();
                    roots[root] = list;
                    order.Add(root);
                }
                if (list.Count < 40) list.Add(Path(r.transform) + "[L" + r.gameObject.layer + (r.gameObject.activeInHierarchy ? "" : ",off") + "]");
            }
            foreach (Transform root in order)
                VrLog.Info("layer root " + root.name + ": " + string.Join(" | ", roots[root].ToArray()));
        }

        /// <summary>Every active object under `t`, with what draws it (BESIEGEVR_DUMP_TREE).</summary>
        public static void DumpTree(Transform t, string indent)
        {
            string what = "";
            Renderer r = t.GetComponent<Renderer>();
            if (r != null && r.enabled)
            {
                Material m = r.sharedMaterial;
                what = " [" + r.GetType().ToString().Replace("UnityEngine.", "") + " L" + t.gameObject.layer;
                if (m != null)
                    what += " mat=" + m.name + " shader=" + m.shader.name + (m.HasProperty("_Color") ? " color=" + m.color : "")
                            + (m.mainTexture != null ? " tex=" + m.mainTexture.name : "");
                TextMesh text = t.GetComponent<TextMesh>();
                if (text != null) what += " text=\"" + text.text.Replace("\n", " ") + "\" fontSize=" + text.fontSize + " charSize=" + text.characterSize + " font=" + (text.font != null ? text.font.name + (text.font.dynamic ? " dynamic" : "") : "none");
                Rect rect;
                if (VrFanUi.RendRect(r, out rect)) what += " at " + rect;
                what += "]";
            }
            Collider col = t.GetComponent<Collider>();
            if (col != null)
            {
                what += " collider" + (col.enabled ? "" : " (off)");
                BoxCollider box = col as BoxCollider;
                if (box != null) what += " box c=" + box.center.ToString("F2") + " s=" + box.size.ToString("F2");
            }
            string parts = "";
            foreach (Component c in t.GetComponents<Component>())
                if (c != null && !(c is Transform)) parts += c.GetType().ToString().Replace("UnityEngine.", "") + " ";
            if (parts.Length > 0) what += " {" + parts + "}";
            what += " lp=" + t.localPosition.ToString("F2") + " ls=" + t.localScale.ToString("F2") + " wp=" + t.position.ToString("F2") + " wr=" + t.eulerAngles.ToString("F0");
            RectTransform rt = t as RectTransform;
            if (rt != null) what += " rect=" + rt.rect.ToString("F0") + " anchors=" + rt.anchorMin.ToString("F2") + rt.anchorMax.ToString("F2");
            UnityEngine.UI.Graphic gr = t.GetComponent<UnityEngine.UI.Graphic>();
            if (gr != null) what += " graphic=" + (gr.enabled ? "on" : "off") + " a=" + gr.color.a.ToString("F2") + " rgb=" + gr.color.r.ToString("F2") + "," + gr.color.g.ToString("F2") + "," + gr.color.b.ToString("F2");
            VrLog.Info("tree " + indent + t.name + (t.gameObject.activeSelf ? "" : " (off)") + what);
            foreach (Transform c in t) DumpTree(c, indent + "  ");
        }

        /// <summary>
        /// Every level object Besiege keeps (`_PERSISTENT`'s OBJECTS/Prefabs, the Unused folder too),
        /// with its folder, category, ID, DLC and the parts that matter for a god tool
        /// (BESIEGEVR_DUMP_PREFABS).
        /// </summary>
        public static void DumpPrefabs()
        {
            PrefabMaster master = Object.FindObjectOfType<PrefabMaster>();
            Transform container = master != null ? master.transform.Find("OBJECTS/Prefabs") : null;
            if (container == null)
            {
                VrLog.Info("prefabs: no OBJECTS/Prefabs");
                return;
            }
            // DlcManager is internal: its prefab ID -> DLC map through reflection.
            System.Collections.IDictionary dlcTypes = null;
            System.Type dm = typeof(PrefabMaster).Assembly.GetType("BesiegeDlc.DlcManager");
            if (dm != null)
            {
                const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                System.Reflection.PropertyInfo inst = dm.GetProperty("Instance", any);
                System.Reflection.FieldInfo instF = inst == null ? dm.GetField("Instance", any) : null;
                object manager = inst != null ? inst.GetValue(null, null) : instF != null ? instF.GetValue(null) : null;
                System.Reflection.FieldInfo map = dm.GetField("levelPrefabs", any);
                if (manager != null && map != null) dlcTypes = map.GetValue(manager) as System.Collections.IDictionary;
            }
            VrLog.Info("prefabs: DLC map " + (dlcTypes != null ? dlcTypes.Count + " entries" : "not found"));
            for (int f = 0; f < container.childCount; f++)
            {
                Transform folder = container.GetChild(f);
                for (int i = 0; i < folder.childCount; i++)
                {
                    Transform t = folder.GetChild(i);
                    LevelPrefab lp = t.GetComponent<LevelPrefab>();
                    string dlc = "";
                    if (lp != null && dlcTypes != null)
                    {
                        object found = null;
                        System.Collections.IDictionary map = dlcTypes;
                        if (map.Contains(lp.ID)) found = map[lp.ID];
                        if (found != null) dlc = " dlc=" + found;
                    }
                    string parts = "";
                    foreach (Component c in t.GetComponentsInChildren<Component>(true))
                    {
                        if (c == null) continue;
                        string n = c.GetType().Name;
                        if (n.Contains("Explo") || n.Contains("Fire") || n == "Rigidbody" || n.Contains("Particle") || n == "Light"
                            || n.Contains("Laser") || n.Contains("Meteor") || n.Contains("Asteroid") || n.Contains("Bomb") || n.Contains("Damage"))
                            if (!parts.Contains(" " + n)) parts += " " + n;
                    }
                    VrLog.Info("prefab " + folder.name + "/" + t.name + (lp != null ? " id=" + lp.ID + " cat=" + lp.category : " (no LevelPrefab)") + dlc + " |" + parts);
                }
            }
        }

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
                           + (c.orthographic ? " size=" + c.orthographicSize : "")
                           + " pos=" + c.transform.position + " rot=" + c.transform.eulerAngles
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
                    bool measured = child.gameObject.activeInHierarchy && VrPanes.MeshRect(child, new Rect(0f, 0f, Screen.width, Screen.height), out r);
                    VrLog.Info("hud " + child.name + " active=" + child.gameObject.activeInHierarchy
                               + (measured ? " rect=" + r : " (nothing drawn)"));
                }
            }
            Rect whole = new Rect(0f, 0f, Screen.width, Screen.height);
            foreach (VrPane pane in VrPanes.Detect(whole, VrSettings.GameView, false))
            {
                if (pane.Group.Length > 0)
                    VrLog.Info("button group=" + pane.Group + " order=" + pane.Order + " " + pane.Name + " rect=" + pane.Rect
                               + " root=" + Path(pane.Root));
                else
                    VrLog.Info("pane " + pane.Name + " rect=" + pane.Rect + (pane.ViewPinned ? " view-pinned" : " space-pinned"));
            }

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

        public static string PathOf(Transform t)
        {
            return Path(t);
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
