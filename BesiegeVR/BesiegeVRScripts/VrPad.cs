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

        // Analogue input: the inputs with an amount (per hand trigger, grip, stick up, down, left,
        // right, as the plugin sends them) and where each is in a hand's ten.
        static readonly int[] AnalogInput = { 0, 1, 6, 7, 8, 9 };
        // Held from a tenth of the way (the keys alone: from half the trigger, 0.6 of the stick), and
        // the value from 0 there to 1 at 0.95, so a key's value covers the whole push.
        const float AnalogFrom = 0.1f, AnalogFull = 0.95f;
        static readonly float[] valueSet = NoValues();
        static MethodInfo setKeyValue;
        static bool lookedValue;
        static readonly object[] keyValueArgs = new object[2];

        static float[] NoValues()
        {
            float[] a = new float[2 * PerHand];
            for (int i = 0; i < a.Length; i++) a[i] = 1f;
            return a;
        }

        /// <summary>As Apply(pad), with each analogue input's amount (VrLink.Analog; null if the
        /// plugin sent none). With analogue input on (`analog`), its key is held from a tenth of the
        /// way, and the loader gives Besiege's MKey.Value how far: blocks that read it (wheels, motors,
        /// steering) go that far. While the key mapper listens, a stick gives only the direction it is
        /// pushed most, once pushed past half: pushed a little off straight, left or right mapped as
        /// up or down, whichever passed its point first.</summary>
        public static void Apply(uint pad, byte[] amounts, bool analog)
        {
            Init();
            KeepLocalInput();
            bool listening = Listening;
            for (int h = 0; h < 2; h++)
            {
                for (int k = 0; k < AnalogInput.Length; k++)
                {
                    int i = h * PerHand + AnalogInput[k];
                    float v = 1f;
                    if (amounts != null && analog)
                    {
                        float amount = amounts[h * 6 + k] / 255f;
                        int bit = Bit(i);
                        if (amount > AnalogFrom)
                        {
                            pad |= 1u << bit;
                            v = Mathf.Clamp01((amount - AnalogFrom) / (AnalogFull - AnalogFrom));
                            v = Mathf.Round(v * 50f) / 50f;   // steps of 2 %: no call for a hand's tremor
                        }
                        // Not held by the controller: whole, so the same key held otherwise (the machine
                        // keys menu, a keyboard) is not held at nothing.
                        else pad &= ~(1u << bit);
                    }
                    if (v != valueSet[i]) SetValue(i, v);
                }
                if (listening && amounts != null) pad = MainDirection(pad, h, amounts);
            }
            Apply(pad);
        }

        const float MapFrom = 0.5f;

        // The loader counts amounts only for keys read through this machine's input controller (in
        // multiplayer the host reads every player's keys, each through a controller of its own).
        static FieldInfo machineInput, loaderLocal;
        static bool lookedLocal;
        static object localSet;

        static void KeepLocalInput()
        {
            if (!lookedLocal)
            {
                lookedLocal = true;
                machineInput = typeof(Machine).GetField("inputController", BindingFlags.Instance | BindingFlags.NonPublic);
                foreach (Assembly a in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    System.Type t = a.GetType("BesiegeVRLoader.Loader", false);
                    if (t != null) { loaderLocal = t.GetField("LocalInput", BindingFlags.Public | BindingFlags.Static); break; }
                }
                if (machineInput == null || loaderLocal == null) VrLog.Warn("pad: no machine input controller or loader LocalInput: analogue input is off");
            }
            if (machineInput == null || loaderLocal == null) return;
            Machine m = Machine.Active();
            object now = m != null ? machineInput.GetValue(m) : null;
            if (now == localSet) return;
            localSet = now;
            loaderLocal.SetValue(null, now);
        }

        // The stick's four directions (inputs 6-9) reduced to the one pushed most, past MapFrom.
        static uint MainDirection(uint pad, int h, byte[] amounts)
        {
            float best = MapFrom * 255f;
            int main = -1;
            for (int d = 0; d < 4; d++)
                if (amounts[h * 6 + 2 + d] > best) { best = amounts[h * 6 + 2 + d]; main = d; }
            for (int d = 0; d < 4; d++)
            {
                int bit = Bit(h * PerHand + 6 + d);
                if (d == main) pad |= 1u << bit;
                else pad &= ~(1u << bit);
            }
            return pad;
        }

        static int Bit(int index)
        {
            return index < PerHand ? index : 16 + index - PerHand;
        }

        // BESIEGEVR_TEST_ANALOG=<0..1>: 3 s into a level a wheel is added above the machine, its first
        // key held at that value through the loader, and MKey.Value logged a second later.
        static float testAnalog = -2f, testAt;
        static int testStep;
        static bool testSimWas;
        static MKey testKey;
        static bool testWheel, testMenu;

        public static void TestAnalog()
        {
            if (testAnalog == -2f) testAnalog = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_ANALOG") ?? "", -1f);
            if (testAnalog == -1f) return;
            if (StatMaster.levelSimulating != testSimWas) { testSimWas = StatMaster.levelSimulating; VrLog.Info("analog test: simulating " + testSimWas); }
            if (testAnalog < 0f) return;
            float now = Time.unscaledTime;
            if (testKey == null)
            {
                // A wheel to hold, added once while building, 3 s after a level is up.
                Machine built = Machine.Active();
                if (testWheel || built == null || StatMaster.isMainMenu || Time.timeSinceLevelLoad < 3f) return;
                testWheel = true;
                BlockBehaviour wheel;
                // Above the starting block, inside the build zone: a block out of it stops every run
                // (AddPiece.OutOfBounds), without a word in the log. AddBlock's position is in the
                // machine's own space.
                Vector3 at = built.BuildingBlocks.Count > 0 && built.BuildingBlocks[0] != null ? built.BuildingBlocks[0].transform.localPosition : Vector3.zero;
                bool added = built.AddBlock(at + Vector3.up * 1.5f, Quaternion.identity, BlockType.Wheel, false, out wheel);
                VrLog.Info("analog test: wheel " + (added && wheel != null ? "added" : "not added"));
                if (wheel != null)
                    foreach (MKey k in wheel.KeyList)
                        if (k != null && !k.isEmulator && k.KeysCount > 0 && k.GetKey(0) != KeyCode.None) { testKey = k; break; }
                if (testKey == null) { VrLog.Info("analog test: no keyed block"); testAnalog = -1f; return; }
                // BESIEGEVR_TEST_ANALOG_MENU=1: the right stick's up is made the wheel's key, which is held
                // as the machine keys menu holds it, with the stick at rest; MKey.Value must be whole.
                // (A key rebound on the building block does not reach the running copy.)
                if (System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_ANALOG_MENU") == "1")
                {
                    Init();
                    testMenu = true;
                    codes[PerHand + 6] = testKey.GetKey(0);   // the stick's up is the wheel's key
                }
                testStep = 0;
                testAt = now + 6f;
                return;
            }
            if (testAt <= 0f || now < testAt) return;
            // MKey.Value reads its keys only while simulating (its input controller is null while
            // building), so: Space once the machine has taken the wheel in (ReadyForSim is false while
            // it analyses), and the wheel's key only once running (Space with another key held is no
            // play key).
            KeyCode c = testKey.GetKey(0);
            switch (testStep++)
            {
                case 0:
                    VrGameKeys.Set(KeyCode.Space, true, true);
                    testAt = now + 0.3f;
                    break;
                case 1: VrGameKeys.Set(KeyCode.Space, false, true); testAt = now + 1f; break;
                case 2:
                    Init();
                    lookedValue = false;
                    SetValue(0, 1f);   // finds the loader's SetKeyValue
                    keyValueArgs[0] = (int)c;
                    keyValueArgs[1] = testAnalog;
                    if (setKeyValue != null && !testMenu) setKeyValue.Invoke(null, keyValueArgs);
                    VrGameKeys.Set(c, true, true);
                    VrLog.Info("analog test: holding " + c + " at " + testAnalog + (StatMaster.levelSimulating ? "" : " (not simulating)"));
                    testAt = now + 1f;
                    break;
                default:
                    testAt = 0f;
                    if (!StatMaster.levelSimulating) { VrLog.Info("analog test: not simulating"); return; }
                    // The running copy's key (the building block's has no input reader).
                    MKey running = null;
                    foreach (BlockBehaviour b in Machine.Active().SimulationBlocks)
                    {
                        if (b == null || b.Prefab == null || b.Prefab.Type != BlockType.Wheel) continue;
                        foreach (MKey k in b.KeyList)
                            if (k != null && !k.isEmulator && k.KeysCount > 0 && (k.GetKey(0) == c || k.HasKey(c))) { running = k; break; }
                        if (running != null) break;
                    }
                    if (running == null)
                    {
                        string keys = "";
                        foreach (BlockBehaviour b in Machine.Active().SimulationBlocks)
                            if (b != null && b.Prefab != null && b.Prefab.Type == BlockType.Wheel)
                                foreach (MKey k in b.KeyList) if (k != null && k.KeysCount > 0) keys += " " + k.GetKey(0);
                        VrLog.Info("analog test: no running wheel with " + c + "; wheels' keys:" + keys);
                        return;
                    }
                    VrLog.Info("analog test: MKey.Value " + running.Value.ToString("F3") + ", IsHeld " + running.IsHeld);
                    break;
            }
        }

        // BESIEGEVR_TEST_JOIN=<ip>[:port]: the multiverse's join tab, once shown, gets that address and
        // joins (a second game on this machine, hosting over LAN). BESIEGEVR_TEST_MPINPUT=1: every 5 s,
        // each player's machine and whether its keys' input controller is the loader's local one.
        static string testJoin, testHost;
        static bool hosted;
        static float hostReadyAt;
        static bool joined;
        static float nextJoinTry, nextMpLog;
        static int testMp = -1;

        public static void TestMultiplayer()
        {
            float now = Time.unscaledTime;
            if (testJoin == null) testJoin = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_JOIN") ?? "";
            if (testJoin.Length > 0 && !joined && now >= nextJoinTry)
            {
                nextJoinTry = now + 1f;
                MultiverseJoinTab tab = Object.FindObjectOfType<MultiverseJoinTab>();
                if (tab != null && tab.isActiveAndEnabled)
                {
                    joined = true;
                    BindingFlags f = BindingFlags.Instance | BindingFlags.NonPublic;
                    string[] parts = testJoin.Split(':');
                    UnityEngine.UI.InputField ip = typeof(MultiverseJoinTab).GetField("ipField", f).GetValue(tab) as UnityEngine.UI.InputField;
                    UnityEngine.UI.InputField port = typeof(MultiverseJoinTab).GetField("portField", f).GetValue(tab) as UnityEngine.UI.InputField;
                    if (ip != null) ip.text = parts[0];
                    if (port != null && parts.Length > 1) port.text = parts[1];
                    VrLog.Info("test: join " + testJoin + " (port field " + (port != null ? port.text : "none") + ")");
                    typeof(MultiverseJoinTab).GetMethod("OnStartJoin", f).Invoke(tab, null);
                }
            }
            // BESIEGEVR_TEST_HOST=1: the create tab's Host is pressed once its LAN choice is on (never
            // with Steam or Playfab chosen: that would open a server on the player's account).
            if (testHost == null) testHost = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_HOST") ?? "";
            if (testHost == "1" && !hosted && now >= nextJoinTry)
            {
                nextJoinTry = now + 1f;
                MultiverseHostTab tab = Object.FindObjectOfType<MultiverseHostTab>();
                Transform lan = tab != null ? tab.transform.Find("config/Connection Methods/LAN") : null;
                Transform host = tab != null ? tab.transform.Find("host") : null;
                UnityEngine.UI.Toggle on = lan != null ? lan.GetComponent<UnityEngine.UI.Toggle>() : null;
                UnityEngine.UI.Button press = host != null ? host.GetComponent<UnityEngine.UI.Button>() : null;
                if (on != null && press != null && tab.isActiveAndEnabled)
                {
                    if (!on.isOn) on.isOn = true;
                    else if (hostReadyAt <= 0f) hostReadyAt = now + 2f;
                    else if (now >= hostReadyAt)
                    {
                        hosted = true;
                        VrLog.Info("test: hosting over LAN");
                        press.onClick.Invoke();
                    }
                }
            }
            if (testMp < 0) testMp = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_MPINPUT") == "1" ? 1 : 0;
            if (testMp == 0 || now < nextMpLog || !StatMaster.isMP) return;
            nextMpLog = now + 5f;
            KeepLocalInput();
            string line = "test: mp input (" + (StatMaster.isHosting ? "host" : StatMaster.isClient ? "client" : "?") + ", local " + (localSet != null ? localSet.GetType().ToString() : "none") + "):";
            foreach (PlayerData p in Playerlist.Players)
            {
                if (p == null) continue;
                Machine m = p.machine;
                object c = m != null && machineInput != null ? machineInput.GetValue(m) : null;
                line += " " + p.name + (p.isLocalPlayer ? "(me)" : "") + " machine " + (m != null) + " input " + (c != null ? c.GetType().ToString() : "none") + (c != null && c == localSet ? " = local" : "");
            }
            VrLog.Info(line);
        }

        static void SetValue(int i, float v)
        {
            if (!lookedValue)
            {
                lookedValue = true;
                foreach (Assembly a in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    System.Type t = a.GetType("BesiegeVRLoader.Loader", false);
                    if (t == null) continue;
                    setKeyValue = t.GetMethod("SetKeyValue", BindingFlags.Public | BindingFlags.Static);
                    break;
                }
                if (setKeyValue == null) VrLog.Warn("pad: the loader has no SetKeyValue: analogue input is off");
            }
            valueSet[i] = v;
            if (setKeyValue == null) return;
            keyValueArgs[0] = (int)codes[i];
            keyValueArgs[1] = v;
            setKeyValue.Invoke(null, keyValueArgs);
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
                    try { addKey.Invoke(null, one); recheck = 3; VrHaptics.Mapped(i / PerHand); }
                    catch (System.Exception e) { VrLog.Warn("pad: AddKey failed: " + e.Message); addKey = null; }
                }
            }
            was = pad;
        }

        /// <summary>Lets go of every input's key (VR stops).</summary>
        public static void Release()
        {
            if (codes != null)
                for (int i = 0; i < valueSet.Length; i++)
                    if (valueSet[i] != 1f) SetValue(i, 1f);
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
            VrSceneScan.Refresh();
            caps.AddRange(VrSceneScan.Caps);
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
