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

            VrSettings.Load();
            GameObject go = new GameObject("BesiegeVR");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<VrRig>();

            Modding.ModConsole.RegisterCommand("vr", VrCommands.Run,
                "Besiege VR. vr [status | on | off | recenter | mode follow|table | scale <n> | port <n> | dump | pick"
                + " | stats | eyescale <n> | reserve <n> | uirate <n> | effects on|off | screenui on|off]");
            VrLog.Info("loaded; waiting for the helper on port " + VrSettings.Port);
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
