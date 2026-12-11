using System.Reflection;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Besiege's keys pressed by the controllers (the pose answer's keys word, offset 272), pressed
    /// inside the game: the loader patches Input.GetKey, GetKeyDown and GetKeyUp(KeyCode) to ask
    /// BesiegeVRLoader.Loader first, and this sets its keys. They were sent through the X server
    /// before, which delivers keys to whichever window has the keyboard focus: with the player in a
    /// headset that was often SteamVR's or a terminal, and A, B and the right grip's Delete did
    /// nothing.
    /// </summary>
    public class VrGameKeys
    {
        public const uint Simulate = 1u, Escape = 2u, Delete = 4u, ResetCamera = 8u, Shift = 32u;   // 16 was arrange mode

        static readonly uint[] Bits = { Simulate, Escape, Delete, ResetCamera, Shift };
        static readonly KeyCode[] Codes = { KeyCode.Space, KeyCode.Escape, KeyCode.Delete, KeyCode.F1, KeyCode.LeftShift };

        MethodInfo setKey;
        bool looked;
        uint held;
        readonly object[] args = new object[3];

        /// <summary>Presses and lets go of keys as `keys` says, from the next frame on.</summary>
        public void Apply(uint keys)
        {
            for (int i = 0; i < Bits.Length; i++)
            {
                bool now = (keys & Bits[i]) != 0;
                if (now != ((held & Bits[i]) != 0)) Set(Codes[i], now);
            }
            held = keys;
        }

        /// <summary>Lets every key go (VR stopping).</summary>
        public void Release()
        {
            for (int i = 0; i < Bits.Length; i++)
                if ((held & Bits[i]) != 0) Set(Codes[i], false);
            held = 0;
        }

        void Set(KeyCode key, bool down)
        {
            if (!looked)
            {
                looked = true;
                foreach (Assembly a in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    System.Type t = a.GetType("BesiegeVRLoader.Loader", false);
                    if (t == null) continue;
                    setKey = t.GetMethod("SetKey", BindingFlags.Public | BindingFlags.Static);
                    break;
                }
                if (setKey == null) VrLog.Warn("the loader has no SetKey: controller buttons cannot press keys");
            }
            if (setKey == null) return;
            VrLog.Info("controller key " + key + (down ? " down" : " up") + " at frame " + Time.frameCount
                       + (StatMaster.levelSimulating ? " (simulating)" : ""));
            args[0] = (int)key;
            args[1] = down;
            args[2] = Time.frameCount;
            try
            {
                setKey.Invoke(null, args);
            }
            catch (System.Exception e)
            {
                VrLog.Warn("key " + key + ": " + e.Message);
                setKey = null;
            }
        }
    }
}
