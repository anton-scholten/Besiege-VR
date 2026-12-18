using System.Reflection;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Entry point, called by the loader (loader/Loader.cs) from UnityEngine.Input's static
    /// constructor, the first time the game's InputManager wakes. Creates the persistent rig;
    /// the `vr` console command follows once the game's console exists (VrConsole).
    /// </summary>
    public static class BesiegeVRMod
    {
        public static void Boot()
        {
            if (VrRig.Instance != null) return;

            // This runs before the title screen: nothing that fails here may reach the game.
            try
            {
                VrDiag.Start();
                VrSettings.Load();
                VrKeys.Load();
                VrUpdate.CleanOld();
                GameObject go = new GameObject("BesiegeVR");
                Object.DontDestroyOnLoad(go);
                go.AddComponent<VrRig>();
                go.AddComponent<VrUpdate>();
                go.AddComponent<VrOptionsTab>();
                go.AddComponent<VrDragScroll>();
                VrNative.Start();
                VrLog.Info("loaded");
            }
            catch (System.Exception e)
            {
                VrLog.Warn("could not start, the game is left as it was: " + e);
            }
        }
    }

    /// <summary>
    /// The `vr` console command, put into the game's own console. Besiege's
    /// ModConsole.RegisterCommand refuses callers not listed in a mod manifest, so this goes
    /// one level down: ModConsole's private static BesiegeConsoleController and
    /// ConsoleController's private RegisterCommand(name, handler, help), which is what
    /// ModConsole calls for a command no other mod has taken.
    /// </summary>
    public static class VrConsole
    {
        const string Help = "Besiege VR. vr [status | report | on | off | recenter | scale <n> | port <n> | dump | pick"
            + " | stats | eyescale <n> | reserve <n> | uirate <n> | effects on|off | screenui on|off | keys]";

        static bool done;
        static float nextTry;

        /// <summary>Called every frame until it has worked; the console comes up after the mod starts.</summary>
        public static void TryRegister()
        {
            if (done || Time.unscaledTime < nextTry) return;
            nextTry = Time.unscaledTime + 1f;
            try
            {
                const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                FieldInfo field = typeof(Modding.ModConsole).GetField("consoleController", any);
                object controller = field == null ? null : field.GetValue(null);
                if (controller == null) return;
                MethodInfo has = typeof(ConsoleController).GetMethod("HasCommand", any);
                MethodInfo register = typeof(ConsoleController).GetMethod("RegisterCommand", any, null,
                    new System.Type[] { typeof(string), typeof(CommandHandler), typeof(string) }, null);
                if (register == null)
                {
                    done = true;
                    VrLog.Warn("the game's console has changed; no `vr` command");
                    return;
                }
                if (has == null || !(bool)has.Invoke(controller, new object[] { "vr" }))
                    register.Invoke(controller, new object[] { "vr", new CommandHandler(VrCommands.Run), Help });
                done = true;
                VrLog.Info("`vr` console command ready");
            }
            catch (System.Exception e)
            {
                done = true;
                VrLog.Warn("no `vr` console command: " + e);
            }
        }
    }

    public static class VrLog
    {
        // Seconds since the game started, on every line: Player.log has no times, and test runs
        // are timed and waited on by them (tools/testgame.sh).
        static readonly System.DateTime started = StartTime();

        static System.DateTime StartTime()
        {
            try { return System.Diagnostics.Process.GetCurrentProcess().StartTime; }
            catch (System.Exception) { return System.DateTime.Now; }
        }

        static string Stamp()
        {
            return ((System.DateTime.Now - started).TotalSeconds).ToString("F1") + " ";
        }

        public static void Info(string message)
        {
            Debug.Log("[BesiegeVR] " + Stamp() + message);
        }

        public static void Warn(string message)
        {
            Debug.LogWarning("[BesiegeVR] " + Stamp() + message);
        }
    }
}
