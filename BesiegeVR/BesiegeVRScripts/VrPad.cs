using System.Collections.Generic;
using System.Reflection;
using Selectors;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The controllers' buttons and stick directions as keys a machine can be mapped to. The plugin
    /// sends every input of both hands as held (pose answer offset 280); each is a KeyCode the game
    /// sees pressed through the loader's patched Input.GetKey, so a block's key mapped to it fires
    /// as for a keyboard key. A, B, X and Y are Besiege's own gamepad face keys (the mapper draws
    /// their icons); the rest are Joystick 7's buttons, relabelled on the key caps ("RT", "LU"...).
    /// Besiege's mapper takes a key while a cap is hovered from `InputManager.GetKeys`, which first
    /// asks `Input.anyKeyDown` (not patched): a press is handed to its private `AddKey` instead.
    /// </summary>
    public static class VrPad
    {
        public const uint Trigger = 1, Grip = 2, Bottom = 4, Top = 8, StickClick = 16, Menu = 32,
                          StickUp = 64, StickDown = 128, StickLeft = 256, StickRight = 512;
        const int PerHand = 10;

        // Per input (left hand 0-9, right 10-19): its KeyCode and its label on a key cap.
        static KeyCode[] codes;
        static readonly string[] Labels = {
            "LT", "LG", "X", "Y", "LS", "LM", "LU", "LD", "LL", "LR",
            "RT", "RG", "A", "B", "RS", "RM", "RU", "RD", "RL", "RR" };
        static uint was;
        static MethodInfo addKey;
        static FieldInfo pressedEvent;
        static FieldInfo capText;
        static readonly List<KeySelectorExtender> caps = new List<KeySelectorExtender>();
        static readonly object[] one = new object[1], two = new object[2];
        static MethodInfo getText, setText;
        // Frames left to look for the key caps again: a key handed to the mapper is shown on a cap
        // Besiege makes for it, which no window opening found, and it read "Joystick719" until one did.
        static int recheck;

        static void Init()
        {
            if (codes != null) return;
            codes = new KeyCode[2 * PerHand];
            for (int i = 0; i < codes.Length; i++)
                codes[i] = (KeyCode)((int)KeyCode.Joystick7Button0 + i);
            // Joystick 7's 20 buttons: left 0-9, right 10-19; the face buttons are Besiege's own.
            // Not Joystick 8: Besiege takes its buttons 6-9 for a gamepad's d-pad and 18-19 for its
            // triggers (InputManager.GetKeys).
            try
            {
                codes[2] = InputManager.Joystick.Face.X();
                codes[3] = InputManager.Joystick.Face.Y();
                codes[PerHand + 2] = InputManager.Joystick.Face.A();
                codes[PerHand + 3] = InputManager.Joystick.Face.B();
            }
            catch (System.Exception e)
            {
                VrLog.Warn("pad: no gamepad face keys, Joystick 7 instead: " + e.Message);
            }
            BindingFlags any = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            addKey = typeof(InputManager).GetMethod("AddKey", any);
            pressedEvent = typeof(InputManager).GetField("KeyboardKeyPressed", any);
            capText = typeof(KeySelectorExtender).GetField("text", BindingFlags.Instance | BindingFlags.NonPublic);
            if (addKey == null) VrLog.Warn("pad: no InputManager.AddKey: the key mapper cannot take controller buttons");
        }

        /// <summary>The key a controller input stands for (hand 0 left, 1 right; input 0-9:
        /// trigger, grip, bottom and top face button, stick click, menu, stick up, down, left, right).</summary>
        public static KeyCode Code(int hand, int input)
        {
            Init();
            return codes[hand * PerHand + input];
        }

        /// <summary>The input is down in `pad` (VrLink.Pad).</summary>
        public static bool Held(uint pad, int hand, int input)
        {
            return Down(pad, hand * PerHand + input);
        }

        /// <summary>The input `index` (0-19) is down in `pad`.</summary>
        static bool Down(uint pad, int index)
        {
            int bit = index < PerHand ? index : 16 + index - PerHand;
            return (pad & (1u << bit)) != 0;
        }

        /// <summary>Presses and lets go of each input's key as the controllers do; a press while
        /// Besiege's mapper listens (a key cap hovered) is handed to it.</summary>
        public static void Apply(uint pad)
        {
            if (pad == was) return;
            Init();
            for (int i = 0; i < codes.Length; i++)
            {
                bool now = Down(pad, i), before = Down(was, i);
                if (now == before) continue;
                VrGameKeys.Set(codes[i], now, false);
                // The pointing hand's trigger and grip click the mouse on the hovered cap (Besiege
                // takes Mouse 0 / Mouse 1 from that); the mapper is not handed them a second time.
                int pointing = VrSettings.LeftHanded ? 0 : PerHand;
                bool isClick = i == pointing || i == pointing + 1;
                if (now && !isClick && addKey != null && pressedEvent != null && pressedEvent.GetValue(null) != null)
                {
                    one[0] = codes[i];
                    try { addKey.Invoke(null, one); recheck = 3; }
                    catch (System.Exception e) { VrLog.Warn("pad: AddKey failed: " + e.Message); addKey = null; }
                }
            }
            was = pad;
        }

        /// <summary>Lets go of every input's key (VR stops).</summary>
        public static void Release()
        {
            if (codes != null)
                for (int i = 0; i < codes.Length; i++)
                    if (Down(was, i)) VrGameKeys.Set(codes[i], false, false);
            was = 0;
        }

        /// <summary>Besiege's key mapper waits for a key: a key cap is hovered (it subscribes to
        /// InputManager.KeyboardKeyPressed on cursor enter, and leaves on exit).</summary>
        public static bool Listening
        {
            get
            {
                Init();
                return pressedEvent != null && pressedEvent.GetValue(null) != null;
            }
        }

        /// <summary>Which input a key stands for (hand 0 left, 1 right; input as in Code), false
        /// for any other key.</summary>
        public static bool InputOf(KeyCode key, out int hand, out int input)
        {
            Init();
            for (int i = 0; i < codes.Length; i++)
                if (codes[i] == key)
                {
                    hand = i / PerHand;
                    input = i % PerHand;
                    return true;
                }
            hand = input = -1;
            return false;
        }

        /// <summary>The label of a controller input's key, or null for any other key.</summary>
        public static string Label(KeyCode key)
        {
            Init();
            for (int i = 0; i < codes.Length; i++)
                if (codes[i] == key && (i % PerHand) != 2 && (i % PerHand) != 3) return Labels[i];
            return null;
        }

        /// <summary>A key cap made by the mod (the machine keys menu).</summary>
        public static void AddCap(KeySelectorExtender cap)
        {
            if (cap != null && !caps.Contains(cap)) caps.Add(cap);
        }

        /// <summary>The key caps in the scene, found again when a window opens or closes.</summary>
        public static void FindCaps()
        {
            caps.Clear();
            caps.AddRange(Object.FindObjectsOfType<KeySelectorExtender>());
        }

        /// <summary>Caps showing a controller input's key say which one ("RT", "LU"...): Besiege
        /// shows Joystick 7's buttons as a joystick and its number. At end of frame, after the caps'
        /// own updates.</summary>
        public static void Relabel()
        {
            if (recheck > 0)
            {
                recheck--;
                FindCaps();
            }
            if (caps.Count == 0) return;
            Init();
            if (capText == null) return;
            for (int i = caps.Count - 1; i >= 0; i--)
            {
                KeySelectorExtender c = caps[i];
                if (c == null) { caps.RemoveAt(i); continue; }
                if (!c.gameObject.activeInHierarchy) continue;
                string label = Label(c.myKey);
                if (label == null) continue;
                // DynamicText lives in an assembly the mod does not reference: through reflection.
                object t = capText.GetValue(c);
                if (t == null) continue;
                if (getText == null) getText = t.GetType().GetMethod("GetText", BindingFlags.Instance | BindingFlags.Public);
                if (setText == null) setText = typeof(ReferenceMaster).GetMethod("SetDynamicText", BindingFlags.Public | BindingFlags.Static);
                if (getText == null || setText == null) return;
                if ((getText.Invoke(t, null) as string) == label) continue;
                two[0] = t;
                two[1] = label;
                setText.Invoke(null, two);
            }
        }
    }
}
