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
    ///   click <paths>     press buttons, BESIEGEVR_CLICK_UI's syntax (';'-separated, ~tail, +show)
    ///   hover <path>      hold a button hovered (its tip shows); `unhover` lets every one go
    ///   panes <text>      write every pane whose name holds text as pane-<name>-<id>.png
    ///   eye               write the left eye's next render as eye-<id>.png
    ///   tree <roots>      BESIEGEVR_DUMP_TREE's roots, logged now
    ///   scene <name>      load a scene (name or build index); done once it has settled
    ///   settle [scene]    done once the scene (that one, if named) has settled: no loading flag for a second
    ///   vr <args>         the `vr` console command
    ///   console <line>    one of Besiege's own console commands (help, reload, timescale, ...)
    ///   srdebug [open|close|find]  SRDebugger's settings logged; its panel opened or closed
    ///   set <NAME> <val>  set an environment variable (for switches read when used)
    ///   wait <seconds>    done after that long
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
        const float Timeout = 60f;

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
                VrLog.Info("cmd start " + currentId + ": " + current);
                Start(rig, now);
            }
            if (current == null) return;
            string why;
            if (Finished(rig, now, out why)) Done();
            else if (now - currentSince > Timeout) Fail("timed out" + (why.Length > 0 ? ", waiting for " + why : ""));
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
                    case "console": Console(arg); break;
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
