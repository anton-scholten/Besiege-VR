using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Commands for a test game kept running (BESIEGEVR_CMD=1; tools/testgame.sh). Every quarter
    /// second the mod looks for cmd.txt in the config folder; each line is "<id> <command>", run in
    /// order, one at a time. Each ends with "cmd done <id>" (or "cmd failed <id>: why") in
    /// Player.log, which the script waits on. Restarting the game for every check cost a minute.
    ///
    ///   mismatch          the mods question with no mods; notice [text]: Besiege's bottom notice
    ///   click <paths>     press buttons, BESIEGEVR_CLICK_UI's syntax (';'-separated, ~tail, +show)
    ///   hover <path>      hold a button hovered (its tip shows); `unhover` lets every one go
    ///   panes <text>      write every pane whose name holds text as pane-<name>-<id>.png
    ///   eye               write the left eye's next render as eye-<id>.png
    ///   tree <roots>      BESIEGEVR_DUMP_TREE's roots, logged now
    ///   scene <name>      load a scene (name or build index); done once it has settled
    ///   settle [scene]    done once the scene (that one, if named) has settled: no loading flag for a second
    ///   vr <args>         the `vr` console command
    ///   call T.M [path]   a method with no arguments on the first active behaviour of type T
    ///   console <line>    one of Besiege's own console commands (help, reload, timescale, ...)
    ///   srdebug [open|close|find]  SRDebugger's settings logged; its panel opened or closed
    ///   set <NAME> <val>  set an environment variable (for switches read when used)
    ///   wait <seconds>    done after that long
    ///   scroll <0..1>     every open UIScrollbar list to that place (0 top, 1 bottom)
    ///   quit              quit the game
    /// </summary>
    public static class VrTestCommands
    {
        static int enabled = -1;
        static float nextPoll;
        static readonly Queue<string> queue = new Queue<string>();
        static string current, currentId;
        static float currentSince, waitUntil;
        static int currentFrame;
        // A command gives up after BESIEGEVR_CMD_TIMEOUT seconds (default 15); a scene load gets 120.
        static float timeout = 15f;

        public static void Poll(VrRig rig)
        {
            if (enabled < 0) enabled = System.Environment.GetEnvironmentVariable("BESIEGEVR_CMD") == "1" ? 1 : 0;
            if (enabled == 0) return;
            float now = Time.realtimeSinceStartup;
            if (now >= nextPoll)
            {
                nextPoll = now + 0.25f;
                string file = VrPaths.Config("cmd.txt");
                if (System.IO.File.Exists(file))
                {
                    string[] lines = System.IO.File.ReadAllLines(file);
                    System.IO.File.Delete(file);
                    foreach (string l in lines) if (l.Trim().Length > 0) queue.Enqueue(l.Trim());
                }
            }
            if (current == null)
            {
                if (queue.Count == 0) return;
                string line = queue.Dequeue();
                int sp = line.IndexOf(' ');
                currentId = sp > 0 ? line.Substring(0, sp) : line;
                current = sp > 0 ? line.Substring(sp + 1).Trim() : "";
                currentSince = now;
                currentFrame = Time.frameCount;
                timeout = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_CMD_TIMEOUT") ?? "", 15f);
                if (current.StartsWith("scene") || current.StartsWith("settle")) timeout = Mathf.Max(timeout, 120f);
                if (current.StartsWith("wait")) timeout = Mathf.Max(timeout, VrSettings.Parse(current.Substring(4).Trim(), 1f) + 5f);
                VrLog.Info("cmd start " + currentId + ": " + current);
                Start(rig, now);
            }
            if (current == null) return;
            string why;
            if (Finished(rig, now, out why)) Done();
            else if (now - currentSince > timeout)
            {
                string arg;
                string verb = Verb(out arg);
                if (verb == "click") rig.DropClicks(arg);
                else if (verb == "hover") rig.DropClicks("?" + arg);
                Fail("timed out after " + timeout + " s" + (why.Length > 0 ? ", waiting for " + why : ""));
            }
        }

        static string Verb(out string arg)
        {
            int sp = current.IndexOf(' ');
            arg = sp > 0 ? current.Substring(sp + 1).Trim() : "";
            return sp > 0 ? current.Substring(0, sp) : current;
        }

        static void Start(VrRig rig, float now)
        {
            string arg;
            string verb = Verb(out arg);
            try
            {
                switch (verb)
                {
                    case "click": rig.QueueClicks(arg); break;
                    case "hover": rig.QueueClicks("?" + arg); break;
                    case "unhover": rig.Unhover(); break;
                    case "forget": rig.ForgetClicks(); break;
                    case "panes": rig.DumpPanesNow(arg, currentId); break;
                    case "keyboard": rig.ToggleKeyboard(); break;
                    case "back": rig.MenuBack(); break;
                    case "aim": rig.SetAimTest(arg); break;
                    case "drag": DragMode(arg); break;
                    case "eye": rig.DumpEyeNow(currentId); break;
                    case "tree": rig.DumpTrees(arg); break;
                    case "scene":
                        int index;
                        if (int.TryParse(arg, out index)) Application.LoadLevel(index);
                        else Application.LoadLevel(arg);
                        break;
                    case "settle": break;
                    case "vr": VrCommands.Run(("vr " + arg).Split(' ')); break;
                    case "set":
                        int sp = arg.IndexOf(' ');
                        System.Environment.SetEnvironmentVariable(sp > 0 ? arg.Substring(0, sp) : arg, sp > 0 ? arg.Substring(sp + 1) : "");
                        break;
                    case "wait": waitUntil = now + VrSettings.Parse(arg, 1f); break;
                    case "srdebug": SrDebug(arg); break;
                    case "call": Call(arg); break;
                    case "where": Where(arg); break;
                    case "scroll": Scroll(VrSettings.Parse(arg, 1f)); break;
                    case "console": Console(arg); break;
                    case "mismatch": Mismatch(); break;
                    case "notice": Notice(arg); break;
                    case "texture": DumpTexture(arg); break;
                    case "quit": Done(); Application.Quit(); break;
                    default: Fail("unknown command " + verb); break;
                }
            }
            catch (System.Exception e)
            {
                Fail(e.Message);
            }
        }

        // SRDebugger 1.6 ships in the game (StompyRobot's debug panel: console, options, profiler,
        // bug reporter). `srdebug` logs its settings, `srdebug open` starts it (SRDebug.Init) and
        // shows the panel, `srdebug close` hides it.
        // "Type.Method [path part]": a method without arguments (public or not) on the first active
        // behaviour of that type name (whose place in the scene holds the path part, if given).
        // `where ~Parent/child`: each active match's collider in game pixels (top-left origin), for
        // `testgame.sh xclick`: a real click goes through Unity's mouse events and the mod's
        // collider placing, which `click` (a direct OnClick) skips.
        static void Scroll(float pct)
        {
            int n = 0;
            foreach (UIScrollbar u in Object.FindObjectsOfType<UIScrollbar>())
            {
                u.SetPct(Mathf.Clamp01(pct));
                n++;
                VrLog.Info("scroll: " + VrCommands.PathOf(u.transform) + " to " + pct + ", range " + VrDragScroll.Range(u) + (VrDragScroll.Range(u) <= 0f ? " (fits: the mod never drag-scrolls it)" : ""));
            }
            if (n == 0) VrLog.Info("scroll: no open list");
        }

        static void Where(string arg)
        {
            string tail = "/" + arg.TrimStart('~');
            int n = 0;
            foreach (Transform t in Object.FindObjectsOfType<Transform>())
            {
                if (!t.gameObject.activeInHierarchy) continue;
                string path = "/" + t.name;
                for (Transform u = t.parent; u != null && path.Length <= tail.Length; u = u.parent) path = "/" + u.name + path;
                if (!path.EndsWith(tail)) continue;
                Rect r;
                VrLog.Info("where " + path + ": " + (VrPanes.ColliderRect(t, out r) ? "centre " + (int)r.center.x + "," + (int)r.center.y + " rect " + r : "no collider"));
                if (++n >= 8) break;
            }
            if (n == 0) VrLog.Info("where " + arg + ": none");
        }

        static void Call(string arg)
        {
            int sp = arg.IndexOf(' ');
            string what = sp > 0 ? arg.Substring(0, sp) : arg, where = sp > 0 ? arg.Substring(sp + 1) : "";
            int dot = what.LastIndexOf('.');
            if (dot < 1) { Fail("call Type.Method"); return; }
            string type = what.Substring(0, dot), method = what.Substring(dot + 1);
            foreach (MonoBehaviour mb in Object.FindObjectsOfType<MonoBehaviour>())
            {
                if (mb == null || mb.GetType().Name != type) continue;
                string path = mb.name;
                for (Transform t = mb.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                if (where.Length > 0 && path.IndexOf(where) < 0) continue;
                System.Reflection.MethodInfo m = mb.GetType().GetMethod(method, System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, System.Type.EmptyTypes, null);
                if (m == null) { Fail(type + " has no " + method + "()"); return; }
                object r = m.Invoke(mb, null);
                VrLog.Info("call: " + type + "." + method + " on " + path + (r != null ? " -> " + r : ""));
                return;
            }
            Fail("no active " + type + (where.Length > 0 ? " under " + where : ""));
        }

        // The mods question without a server (no mods listed): Besiege's own ModMismatchUI.Show.
        // texture <name>: every loaded Texture2D of that name (or whose name contains it, with a
        // leading ~) written to the config folder as texture-<name>-<w>x<h>.png, alpha kept. The
        // game's textures are not readable, so each is copied through a RenderTexture.
        static void DumpTexture(string want)
        {
            bool part = want.StartsWith("~");
            if (part) want = want.Substring(1);
            int n = 0;
            foreach (Texture2D t in Resources.FindObjectsOfTypeAll<Texture2D>())
            {
                if (t == null || (part ? t.name.IndexOf(want, System.StringComparison.OrdinalIgnoreCase) < 0 : t.name != want)) continue;
                RenderTexture rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                RenderTexture before = RenderTexture.active;
                Graphics.Blit(t, rt);
                RenderTexture.active = rt;
                Texture2D copy = new Texture2D(t.width, t.height, TextureFormat.ARGB32, false);
                copy.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0);
                copy.Apply();
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(rt);
                string file = VrPaths.Config("texture-" + t.name + "-" + t.width + "x" + t.height + ".png");
                System.IO.File.WriteAllBytes(file, copy.EncodeToPNG());
                Object.Destroy(copy);
                VrLog.Info("texture dumped to " + file);
                n++;
            }
            if (n == 0) VrLog.Info("texture: none named " + want);
        }

        // drag on|off: Besiege's god tool that drags bodies about; drag hold|release: its mouse button,
        // through the loader (the world pointer aimed with BESIEGEVR_AIM_AT, the mouse on its pixel).
        static void DragMode(string arg)
        {
            if (arg == "hold" || arg == "release") { VrGameKeys.Set(KeyCode.Mouse0, arg == "hold"); return; }
            foreach (ToggleDragMode t in Resources.FindObjectsOfTypeAll<ToggleDragMode>())
            {
                if (t.godHandTool == null || t.gameObject.scene.name == null) continue;
                t.ToggleRule(arg != "off");
                string path = t.godHandTool.name;
                for (Transform u = t.godHandTool.parent; u != null; u = u.parent) path = u.name + "/" + path;
                VrLog.Info("drag mode " + StatMaster.GodTools.DragMode + ": " + path);
                return;
            }
            Fail("no ToggleDragMode");
        }

        static void Mismatch()
        {
            InternalModding.UI.ModMismatchUI.Show(new List<InternalModding.Mods.ModList.Mod>(), false);
            VrLog.Info("mismatch: shown");
        }

        // Besiege's bottom notice, as a mod disabled in the mods question shows it (text 3570, 10 s),
        // or with the given text.
        static void Notice(string text)
        {
            GenericUIPopup popup = SingleInstanceFindOnly<GenericUIPopup>.Instance;
            if (popup == null) { Fail("no GenericUIPopup"); return; }
            if (text.Length == 0) text = Localisation.LocalisationManager.GetTranslation(3570);
            popup.Show(text, 10f, GenericUIPopup.PopupPosition.Bottom);
            VrLog.Info("notice: " + text);
        }

        static bool srStarted;

        static void SrDebug(string arg)
        {
            SRDebugger.Settings st = SRDebugger.Settings.Instance;
            if (st == null) { VrLog.Info("srdebug: no settings asset"); return; }
            string keys = "";
            foreach (SRDebugger.Settings.KeyboardShortcut k in st.KeyboardShortcuts)
                keys += " " + (k.Control ? "Ctrl+" : "") + (k.Alt ? "Alt+" : "") + (k.Shift ? "Shift+" : "") + k.Key + "=" + k.Action;
            string code = "";
            foreach (int c in st.EntryCode) code += c;
            VrLog.Info("srdebug: enabled " + st.IsEnabled + ", autoload " + st.AutoLoad + ", trigger " + st.EnableTrigger
                       + " (" + st.TriggerBehaviour + ", " + st.TriggerPosition + "), keyboard " + st.EnableKeyboardShortcuts + ":" + keys
                       + ", entry code " + (st.RequireCode ? code : "none") + ", default tab " + st.DefaultTab
                       + ", debug build " + Debug.isDebugBuild + ", started " + srStarted);
            if (arg == "open")
            {
                SRDebug.Init();
                srStarted = true;
                SRDebug.Instance.ShowDebugPanel(false);
                VrLog.Info("srdebug: panel visible " + SRDebug.Instance.IsDebugPanelVisible);
            }
            if (arg == "open" || arg == "find")
            {
                // Its objects: scene roots named SR*, with their canvases.
                foreach (Transform t in Resources.FindObjectsOfTypeAll<Transform>())
                    if (t.parent == null && t.name.StartsWith("SR") && t.hideFlags == HideFlags.None)
                    {
                        Canvas cv = t.GetComponentInChildren<Canvas>(true);
                        VrLog.Info("srdebug: root " + t.name + (t.gameObject.activeInHierarchy ? "" : " (inactive)") + " scene "
                                   + t.gameObject.scene.name + (cv != null ? ", canvas " + cv.name + " " + cv.renderMode + " camera "
                                   + (cv.worldCamera != null ? cv.worldCamera.name : "none") + " enabled " + cv.enabled : ""));
                    }
            }
            else if (arg == "close" && srStarted)
                SRDebug.Instance.HideDebugPanel();
        }

        // Besiege's own console commands (`help` lists them: reload, loadlevel, timescale, stopsim,
        // show_log_framenumber...), run as typed in its console.
        static void Console(string line)
        {
            // ModConsole's private static consoleController, as VrConsole finds it.
            System.Reflection.FieldInfo field = typeof(Modding.ModConsole).GetField("consoleController",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            ConsoleController c = field == null ? null : field.GetValue(null) as ConsoleController;
            if (c == null) { Fail("no console yet"); return; }
            VrLog.Info("console: " + line);
            c.RunCommandString(line);
        }

        static bool Finished(VrRig rig, float now, out string why)
        {
            why = "";
            string arg;
            string verb = Verb(out arg);
            switch (verb)
            {
                case "click":
                case "hover":
                    return rig.ClicksDone(out why);
                case "panes":
                    why = "a frame with menus (VR on?)";
                    return !rig.PanesDumpPending;
                case "eye":
                    why = "an eye render (VR on?)";
                    return !rig.EyeDumpPending;
                case "scene":
                    why = "scene " + arg + " to settle";
                    return Time.frameCount > currentFrame + 1 && rig.SceneSettledNow();
                case "settle":
                    // A click on a level fades for over a second before any loading flag: name the
                    // scene to wait for it.
                    why = arg.Length > 0 ? "scene " + arg + " (now " + Application.loadedLevelName + ")" : "the scene to settle";
                    return (arg.Length == 0 || Application.loadedLevelName == arg) && rig.SceneSettledNow();
                case "wait":
                    return now >= waitUntil;
                default:
                    return true;
            }
        }

        static void Done()
        {
            if (current == null) return;
            VrLog.Info("cmd done " + currentId + ": " + current);
            current = null;
        }

        static void Fail(string why)
        {
            if (current == null) return;
            VrLog.Warn("cmd failed " + currentId + ": " + current + ": " + why);
            current = null;
        }
    }
}
