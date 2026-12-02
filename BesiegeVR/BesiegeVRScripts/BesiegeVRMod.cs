using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Entry point. Creates the persistent rig and the `vr` console command.
    /// </summary>
    public class BesiegeVRMod : Modding.ModEntryPoint
    {
        public override void OnLoad()
        {
            if (VrRig.Instance != null) return;

            // This runs on the title screen, before the player can reach the Mods menu to turn
            // the mod off again: nothing that fails here may reach the game.
            try
            {
                VrSettings.Load();
                GameObject go = new GameObject("BesiegeVR");
                Object.DontDestroyOnLoad(go);
                go.AddComponent<VrRig>();

                Modding.ModConsole.RegisterCommand("vr", VrCommands.Run,
                    "Besiege VR. vr [status | on | off | recenter | mode follow|table | scale <n> | port <n> | dump | pick"
                    + " | stats | eyescale <n> | reserve <n> | uirate <n> | effects on|off | screenui on|off]");
                VrLog.Info("loaded; waiting for the helper on port " + VrSettings.Port);
            }
            catch (System.Exception e)
            {
                VrLog.Warn("could not start, the game is left as it was: " + e);
            }
        }

        /// <summary>Adds no blocks or entities, so nothing saved depends on it.</summary>
        public override bool IsRequiredForMachine(Modding.Blocks.PlayerMachineInfo machine)
        {
            return false;
        }

        public override bool IsRequiredForLevel(Modding.Levels.Level level)
        {
            return false;
        }
    }

    public static class VrLog
    {
        public static void Info(string message)
        {
            Debug.Log("[BesiegeVR] " + message);
        }

        public static void Warn(string message)
        {
            Debug.LogWarning("[BesiegeVR] " + message);
        }
    }
}
