// Starts Besiege VR without Besiege's mod loader (docs/NATIVE-PLAN.md).
//
// UnityDoorstop (third_party/doorstop) runs Doorstop.Entrypoint.Start() before any game
// assembly is loaded. Here UnityEngine.dll is read with Cecil, a call to
// Loader.OnUnityReady() is put at the start of Input's static constructor, and the patched
// image is loaded from memory; Unity then uses it. That constructor first runs from the
// game's InputManager.Awake, on the main thread, where OnUnityReady loads BesiegeVR.dll
// beside this file and calls BesiegeVR.BesiegeVRMod.Boot().
//
// This assembly references neither UnityEngine nor the game, so nothing here can load the
// unpatched UnityEngine.dll first. Every failure leaves the game as it was; the log is
// besiege-vr/loader.log in the user's config folder.
using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Doorstop
{
    public static class Entrypoint
    {
        public static void Start()
        {
            BesiegeVRLoader.Loader.Start();
        }
    }
}

namespace BesiegeVRLoader
{
    public static class Loader
    {
        static StreamWriter log;
        static string here;
        static bool started;

        public static void Start()
        {
            try
            {
                here = Path.GetDirectoryName(typeof(Loader).Assembly.Location);
                KeepPrevious("loader.log");
                KeepPrevious("vr.log");
                string managed = FindManaged();
                Log("Besiege VR loader, in " + here + "; game assemblies in " + managed + "; Mono " + Environment.Version);
                LogSystem(managed);
                if (Environment.GetEnvironmentVariable("BESIEGEVR_DISABLE") == "1")
                {
                    Log("BESIEGEVR_DISABLE=1: the game is left alone");
                    return;
                }

                DefaultAssemblyResolver resolver = new DefaultAssemblyResolver();
                resolver.AddSearchDirectory(managed);
                resolver.AddSearchDirectory(here);
                ReaderParameters rp = new ReaderParameters();
                rp.AssemblyResolver = resolver;

                AssemblyDefinition ue = AssemblyDefinition.ReadAssembly(Path.Combine(managed, "UnityEngine.dll"), rp);
                TypeDefinition input = ue.MainModule.GetType("UnityEngine.Input");
                MethodDefinition cctor = null;
                if (input != null)
                    foreach (MethodDefinition m in input.Methods)
                        if (m.Name == ".cctor") cctor = m;
                if (cctor == null || !cctor.HasBody)
                {
                    Log("UnityEngine.Input has no static constructor (a different Unity?): the game is left alone");
                    return;
                }
                // The reference is taken through Cecil from this module, not by reflection.
                ModuleDefinition self = ModuleDefinition.ReadModule(typeof(Loader).Assembly.Location, rp);
                MethodDefinition ready = null;
                foreach (MethodDefinition m in self.GetType("BesiegeVRLoader.Loader").Methods)
                    if (m.Name == "OnUnityReady") ready = m;
                cctor.Body.GetILProcessor().InsertBefore(cctor.Body.Instructions[0],
                    Instruction.Create(OpCodes.Call, ue.MainModule.Import(ready)));
                PatchOpenURL(ue, self);
                PatchKeys(ue, self);
                PatchMouseAndText(ue, self);

                MemoryStream ms = new MemoryStream();
                ue.Write(ms);
                Assembly.Load(ms.ToArray());
                Log("UnityEngine patched: Besiege VR starts from Input's static constructor");
                PatchGame(managed, rp, self);
            }
            catch (Exception e)
            {
                Log("loader failed, the game is left as it was: " + e);
            }
        }

        /// <summary>
        /// Application.OpenURL(string) is an internal call, with no body to put a call into. It
        /// becomes a managed method that tells us, then calls an internal-call overload
        /// OpenURL(string, bool): Mono binds internal calls by class and method name when no
        /// signature was registered (Unity registers none), so the overload reaches the same
        /// native function, which ignores the extra argument. Any failure leaves it as it was.
        /// </summary>
        static void PatchOpenURL(AssemblyDefinition ue, ModuleDefinition self)
        {
            try
            {
                TypeDefinition app = ue.MainModule.GetType("UnityEngine.Application");
                MethodDefinition open = null;
                if (app != null)
                    foreach (MethodDefinition m in app.Methods)
                        if (m.Name == "OpenURL" && m.IsInternalCall && m.Parameters.Count == 1 &&
                            m.Parameters[0].ParameterType.FullName == "System.String")
                            open = m;
                MethodDefinition hook = null;
                foreach (MethodDefinition m in self.GetType("BesiegeVRLoader.Loader").Methods)
                    if (m.Name == "OnOpenURL") hook = m;
                if (open == null || hook == null)
                {
                    Log("Application.OpenURL is not an internal call here: opened links are not noticed");
                    return;
                }
                MethodDefinition native = new MethodDefinition("OpenURL", open.Attributes, open.ReturnType);
                native.ImplAttributes = open.ImplAttributes;
                native.Parameters.Add(new ParameterDefinition("url", Mono.Cecil.ParameterAttributes.None, open.Parameters[0].ParameterType));
                native.Parameters.Add(new ParameterDefinition("unused", Mono.Cecil.ParameterAttributes.None, ue.MainModule.TypeSystem.Boolean));
                foreach (CustomAttribute a in open.CustomAttributes) native.CustomAttributes.Add(a);
                app.Methods.Add(native);

                open.ImplAttributes = Mono.Cecil.MethodImplAttributes.IL | Mono.Cecil.MethodImplAttributes.Managed;
                open.CustomAttributes.Clear();
                open.Body = new Mono.Cecil.Cil.MethodBody(open);
                ILProcessor il = open.Body.GetILProcessor();
                il.Append(il.Create(OpCodes.Ldarg_0));
                il.Append(il.Create(OpCodes.Call, ue.MainModule.Import(hook)));
                il.Append(il.Create(OpCodes.Ldarg_0));
                il.Append(il.Create(OpCodes.Ldc_I4_0));
                il.Append(il.Create(OpCodes.Call, native));
                il.Append(il.Create(OpCodes.Ret));
                Log("Application.OpenURL patched: opened links are noticed");
            }
            catch (Exception e)
            {
                Log("Application.OpenURL not patched: " + e.Message);
            }
        }

        /// <summary>
        /// For test runs only (BESIEGEVR_TEST_NOWORKSHOP=1): Besiege always loads every subscribed
        /// Workshop mod (ModManager.SetUp adds a WorkshopModSource; there is no switch), 9-14 s of
        /// every start with many subscriptions. WorkshopModSource.GetMods(register, done) is made
        /// to call done at once, and Assembly-CSharp is loaded patched from memory after the
        /// patched UnityEngine. Mods in Besiege_Data/Mods still load. Any failure leaves it as it was.
        /// </summary>
        static bool SkipWorkshop(AssemblyDefinition game)
        {
            try
            {
                TypeDefinition source = game.MainModule.GetType("InternalModding.Loading.Sources.WorkshopModSource");
                MethodDefinition getMods = null;
                if (source != null)
                    foreach (MethodDefinition m in source.Methods)
                        if (m.Name == "GetMods" && m.HasBody && m.Parameters.Count == 2) getMods = m;
                if (getMods == null)
                {
                    Log("BESIEGEVR_TEST_NOWORKSHOP: no WorkshopModSource.GetMods, Workshop mods load as usual");
                    return false;
                }
                ILProcessor il = getMods.Body.GetILProcessor();
                Instruction first = getMods.Body.Instructions[0];
                Instruction ret = il.Create(OpCodes.Ret);
                il.InsertBefore(first, il.Create(OpCodes.Ldarg_2));
                il.InsertBefore(first, il.Create(OpCodes.Brfalse, ret));
                il.InsertBefore(first, il.Create(OpCodes.Ldarg_2));
                il.InsertBefore(first, il.Create(OpCodes.Callvirt, game.MainModule.Import(typeof(Action).GetMethod("Invoke"))));
                il.InsertBefore(first, ret);
                Log("BESIEGEVR_TEST_NOWORKSHOP: Workshop mods are not loaded this run");
                return true;
            }
            catch (Exception e)
            {
                Log("BESIEGEVR_TEST_NOWORKSHOP failed, Workshop mods load as usual: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Assembly-CSharp, patched and loaded from memory after the patched UnityEngine, when there
        /// is anything to patch: MKey's value always (analogue input), the Workshop skip for tests.
        /// Any failure leaves the game's own assembly to load from disk as usual.
        /// </summary>
        static void PatchGame(string managed, ReaderParameters rp, ModuleDefinition self)
        {
            try
            {
                AssemblyDefinition game = AssemblyDefinition.ReadAssembly(Path.Combine(managed, "Assembly-CSharp.dll"), rp);
                bool any = PatchKeyValue(game, self);
                if (Environment.GetEnvironmentVariable("BESIEGEVR_TEST_NOWORKSHOP") == "1") any |= SkipWorkshop(game);
                if (!any) return;
                MemoryStream ms = new MemoryStream();
                game.Write(ms);
                Assembly.Load(ms.ToArray());
                Log("Assembly-CSharp patched and loaded");
            }
            catch (Exception e)
            {
                Log("Assembly-CSharp not patched, it loads as usual: " + e.Message);
            }
        }

        /// <summary>
        /// MKey.Value (get_Value) is 1 when one of the key's keys is held: the 1 becomes
        /// KeyValue(that key), which is 1 unless the mod set an amount for it (a controller's stick or
        /// trigger, with analogue input on). Blocks that read Value (wheels, motors, steering hinges
        /// and blocks, rudders, grid fins, balloons, steering thrusters...) then go as far as the
        /// stick is pushed.
        /// </summary>
        static bool PatchKeyValue(AssemblyDefinition game, ModuleDefinition self)
        {
            try
            {
                TypeDefinition mkey = game.MainModule.GetType("MKey");
                MethodDefinition get = null;
                if (mkey != null)
                    foreach (MethodDefinition m in mkey.Methods)
                        if (m.Name == "get_Value" && m.HasBody && m.Parameters.Count == 0) get = m;
                MethodDefinition hook = null;
                foreach (MethodDefinition m in self.GetType("BesiegeVRLoader.Loader").Methods)
                    if (m.Name == "KeyValue") hook = m;
                if (get == null || hook == null)
                {
                    Log("MKey.Value not found: analogue input is off");
                    return false;
                }
                // ldarg.0, ldfld inputController, ldarg.0, ldfld _keyCodes, ldloc i, callvirt get_Item,
                // callvirt IsHeld, brfalse, ldc.r4 1: the six that load the controller and the key are
                // copied in place of the 1, then KeyValue(controller, key).
                var code = get.Body.Instructions;
                for (int i = 6; i + 2 < code.Count; i++)
                {
                    MethodReference held = code[i].Operand as MethodReference;
                    if (held == null || held.Name != "IsHeld" || code[i + 2].OpCode != OpCodes.Ldc_R4 || (float)code[i + 2].Operand != 1f) continue;
                    if (code[i - 1].OpCode != OpCodes.Callvirt && code[i - 1].OpCode != OpCodes.Call) continue;
                    FieldReference controller = code[i - 5].Operand as FieldReference;
                    if (code[i - 6].OpCode != OpCodes.Ldarg_0 || controller == null || controller.Name != "inputController") continue;
                    ILProcessor il = get.Body.GetILProcessor();
                    Instruction one = code[i + 2];
                    Instruction[] load = new Instruction[6];
                    for (int k = 0; k < 6; k++)
                    {
                        Instruction src = code[i - 6 + k];
                        load[k] = Instruction.Create(OpCodes.Nop);
                        load[k].OpCode = src.OpCode;
                        load[k].Operand = src.Operand;
                    }
                    il.Replace(one, load[0]);
                    Instruction at = load[0];
                    for (int k = 1; k < 6; k++)
                    {
                        il.InsertAfter(at, load[k]);
                        at = load[k];
                    }
                    il.InsertAfter(at, il.Create(OpCodes.Call, game.MainModule.Import(hook)));
                    Log("MKey.Value patched: analogue input can reach the blocks");
                    return true;
                }
                Log("MKey.Value not as expected: analogue input is off");
                return false;
            }
            catch (Exception e)
            {
                Log("MKey.Value not patched, analogue input is off: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Input.GetKey, GetKeyDown and GetKeyUp(KeyCode) first ask VirtualKey, VirtualKeyDown and
        /// VirtualKeyUp with the key and Time.frameCount, and answer true when they do; otherwise the
        /// game's own keyboard. The controllers press Besiege's keys through SetKey: keys sent to
        /// the X server went to whichever window had the keyboard focus, often not the game's.
        /// Any failure leaves them as they were.
        /// </summary>
        static void PatchKeys(AssemblyDefinition ue, ModuleDefinition self)
        {
            try
            {
                TypeDefinition input = ue.MainModule.GetType("UnityEngine.Input");
                TypeDefinition time = ue.MainModule.GetType("UnityEngine.Time");
                MethodDefinition frameCount = null;
                foreach (MethodDefinition m in time.Methods)
                    if (m.Name == "get_frameCount") frameCount = m;
                string[] names = { "GetKey", "GetKeyDown", "GetKeyUp" };
                int patched = 0;
                for (int i = 0; i < names.Length; i++)
                {
                    MethodDefinition hook = null;
                    foreach (MethodDefinition m in self.GetType("BesiegeVRLoader.Loader").Methods)
                        if (m.Name == "Virtual" + names[i].Substring(3)) hook = m;
                    foreach (MethodDefinition m in input.Methods)
                    {
                        if (m.Name != names[i] || !m.HasBody || m.Parameters.Count != 1 ||
                            m.Parameters[0].ParameterType.FullName != "UnityEngine.KeyCode") continue;
                        ILProcessor il = m.Body.GetILProcessor();
                        Instruction first = m.Body.Instructions[0];
                        il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
                        il.InsertBefore(first, il.Create(OpCodes.Call, frameCount));
                        il.InsertBefore(first, il.Create(OpCodes.Call, ue.MainModule.Import(hook)));
                        il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
                        il.InsertBefore(first, il.Create(OpCodes.Ldc_I4_1));
                        il.InsertBefore(first, il.Create(OpCodes.Ret));
                        patched++;
                    }
                }
                Log(patched == 3 ? "Input.GetKey, GetKeyDown, GetKeyUp patched: the controllers press keys in the game"
                                 : "Input keys patched " + patched + " of 3: controller keys may not reach the game");
            }
            catch (Exception e)
            {
                Log("Input keys not patched: " + e.Message);
            }
        }

        /// <summary>
        /// The mod's keyboard in VR: while the pointer is on it the game must not see the click
        /// (a Besiege text field, and a uGUI one, lose focus on any click outside them), and what it
        /// types reaches every Besiege text field through Input.inputString. GetMouseButton,
        /// GetMouseButtonDown and GetMouseButtonUp(int) answer false while MouseMuted; GetKey and
        /// friends do for the mouse's KeyCodes (Besiege reads its left button as KeyCode.Mouse0);
        /// get_inputString answers the mod's typed text in the frame it is typed. Any failure leaves
        /// them as they were.
        /// </summary>
        static void PatchMouseAndText(AssemblyDefinition ue, ModuleDefinition self)
        {
            try
            {
                TypeDefinition input = ue.MainModule.GetType("UnityEngine.Input");
                TypeDefinition time = ue.MainModule.GetType("UnityEngine.Time");
                MethodDefinition frameCount = null;
                foreach (MethodDefinition m in time.Methods)
                    if (m.Name == "get_frameCount") frameCount = m;
                MethodDefinition mutedButton = null, mutedKey = null, typed = null;
                foreach (MethodDefinition m in self.GetType("BesiegeVRLoader.Loader").Methods)
                {
                    if (m.Name == "MutedButton") mutedButton = m;
                    if (m.Name == "MutedKey") mutedKey = m;
                    if (m.Name == "TypedText") typed = m;
                }
                int patched = 0;
                List<MethodDefinition> methods = new List<MethodDefinition>(input.Methods);
                foreach (MethodDefinition m in methods)
                {
                    bool button = (m.Name == "GetMouseButton" || m.Name == "GetMouseButtonDown" || m.Name == "GetMouseButtonUp") &&
                                  m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "System.Int32";
                    bool key = (m.Name == "GetKey" || m.Name == "GetKeyDown" || m.Name == "GetKeyUp") &&
                               m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "UnityEngine.KeyCode";
                    bool text = m.Name == "get_inputString" && m.Parameters.Count == 0;
                    if (!button && !key && !text) continue;
                    // GetMouseButton* and get_inputString are internal calls: given a body first.
                    if (m.IsInternalCall) GiveBody(ue, input, m);
                    if (!m.HasBody) continue;
                    if (button || key)
                    {
                        // Before everything, the virtual keys' prefix included: a muted button is up.
                        ILProcessor il = m.Body.GetILProcessor();
                        Instruction first = m.Body.Instructions[0];
                        il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
                        il.InsertBefore(first, il.Create(OpCodes.Call, ue.MainModule.Import(button ? mutedButton : mutedKey)));
                        il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
                        il.InsertBefore(first, il.Create(OpCodes.Ldc_I4_0));
                        il.InsertBefore(first, il.Create(OpCodes.Ret));
                        patched++;
                    }
                    else
                    {
                        // typed = TypedText(frame); if (typed != null) return typed; ...
                        ILProcessor il = m.Body.GetILProcessor();
                        Instruction first = m.Body.Instructions[0];
                        Instruction ret = il.Create(OpCodes.Ret);
                        il.InsertBefore(first, il.Create(OpCodes.Call, frameCount));
                        il.InsertBefore(first, il.Create(OpCodes.Call, ue.MainModule.Import(typed)));
                        il.InsertBefore(first, il.Create(OpCodes.Dup));
                        il.InsertBefore(first, il.Create(OpCodes.Brtrue, ret));
                        il.InsertBefore(first, il.Create(OpCodes.Pop));
                        il.InsertBefore(first, il.Create(OpCodes.Br, first));
                        il.InsertBefore(first, ret);
                        patched++;
                    }
                }
                Log(patched == 7 ? "Input mouse buttons and inputString patched: the VR keyboard types into the game"
                                 : "Input mouse and text patched " + patched + " of 7: the VR keyboard may not work");
            }
            catch (Exception e)
            {
                Log("Input mouse and text not patched: " + e.Message);
            }
        }

        /// <summary>An internal call becomes a managed method calling an internal-call overload with an
        /// extra unused bool, which Mono binds to the same native function (as OpenURL).</summary>
        static void GiveBody(AssemblyDefinition ue, TypeDefinition type, MethodDefinition icall)
        {
            MethodDefinition native = new MethodDefinition(icall.Name, icall.Attributes, icall.ReturnType);
            native.ImplAttributes = icall.ImplAttributes;
            foreach (ParameterDefinition p in icall.Parameters)
                native.Parameters.Add(new ParameterDefinition(p.Name, Mono.Cecil.ParameterAttributes.None, p.ParameterType));
            native.Parameters.Add(new ParameterDefinition("unused", Mono.Cecil.ParameterAttributes.None, ue.MainModule.TypeSystem.Boolean));
            foreach (CustomAttribute a in icall.CustomAttributes) native.CustomAttributes.Add(a);
            type.Methods.Add(native);

            icall.ImplAttributes = Mono.Cecil.MethodImplAttributes.IL | Mono.Cecil.MethodImplAttributes.Managed;
            icall.CustomAttributes.Clear();
            icall.Body = new Mono.Cecil.Cil.MethodBody(icall);
            ILProcessor il = icall.Body.GetILProcessor();
            for (int i = 0; i < icall.Parameters.Count; i++) il.Append(il.Create(OpCodes.Ldarg, icall.Parameters[i]));
            il.Append(il.Create(OpCodes.Ldc_I4_0));
            il.Append(il.Create(OpCodes.Call, native));
            il.Append(il.Create(OpCodes.Ret));
        }

        /// <summary>Set by the mod while the pointer is on its keyboard: the game sees no mouse button.</summary>
        public static bool MouseMuted;

        public static bool MutedButton(int button)
        {
            return MouseMuted;
        }

        public static bool MutedKey(int key)
        {
            return MouseMuted && key >= 323 && key <= 329;   // KeyCode.Mouse0 to Mouse6
        }

        static string typedText;
        static int typedFrame = int.MinValue;

        /// <summary>Text for Input.inputString in frame `frame` (the next one): what the VR keyboard
        /// typed. "\b" deletes, "\n" is enter, as the keyboard's own. Called by the mod.</summary>
        public static void Type(string text, int frame)
        {
            if (typedFrame == frame + 1 && typedText != null) typedText += text;
            else typedText = text;
            typedFrame = frame + 1;
        }

        public static string TypedText(int frame)
        {
            return frame == typedFrame ? typedText : null;
        }

        // Keys the mod holds down for the controllers, by KeyCode: down or up from frame `since` on.
        const int KeyCount = 1024;
        static readonly bool[] keyDown = new bool[KeyCount];
        static readonly int[] keySince = Never();

        static int[] Never()
        {
            int[] a = new int[KeyCount];
            for (int i = 0; i < a.Length; i++) a[i] = int.MinValue;
            return a;
        }

        /// <summary>Presses or lets go of a key for Input.GetKey and friends from the next frame on;
        /// `frame` is the current Time.frameCount. Called by the mod.</summary>
        public static void SetKey(int key, bool down, int frame)
        {
            if (key <= 0 || key >= KeyCount || keyDown[key] == down) return;
            keyDown[key] = down;
            keySince[key] = frame + 1;
        }

        public static bool VirtualKey(int key, int frame)
        {
            if (key <= 0 || key >= KeyCount) return false;
            return frame >= keySince[key] ? keyDown[key] : !keyDown[key];
        }

        public static bool VirtualKeyDown(int key, int frame)
        {
            return key > 0 && key < KeyCount && keyDown[key] && frame == keySince[key];
        }

        public static bool VirtualKeyUp(int key, int frame)
        {
            return key > 0 && key < KeyCount && !keyDown[key] && frame == keySince[key];
        }

        // A key's value for MKey.Value while held: 1, or the amount the mod set (analogue input).
        static readonly float[] keyValue = Ones();

        static float[] Ones()
        {
            float[] a = new float[KeyCount];
            for (int i = 0; i < a.Length; i++) a[i] = 1f;
            return a;
        }

        /// <summary>The input controller of the machine played here (Machine.inputController), set
        /// by the mod. In multiplayer the host reads other players' keys through controllers of their
        /// own (NetKeyInputController): this player's stick must not scale their machines.</summary>
        public static object LocalInput;

        /// <summary>The value MKey.Value gives for a held key (patched in): the amount set for it if
        /// the key is read through this player's machine, else 1.</summary>
        public static float KeyValue(object controller, int key)
        {
            if (controller == null || controller != LocalInput) return 1f;
            return key > 0 && key < KeyCount ? keyValue[key] : 1f;
        }

        /// <summary>Sets a held key's value for MKey.Value (0-1); 1 for the usual. Called by the mod.</summary>
        public static void SetKeyValue(int key, float value)
        {
            if (key > 0 && key < KeyCount) keyValue[key] = value;
        }

        /// <summary>Links opened in the browser since the game started (Application.OpenURL);
        /// the mod polls it to say so in the headset.</summary>
        public static int UrlsOpened;

        public static void OnOpenURL(string url)
        {
            UrlsOpened++;
            Log("link opened: " + url);
        }

        /// <summary>Called first thing in UnityEngine.Input's static constructor.</summary>
        public static void OnUnityReady()
        {
            if (started) return;
            started = true;
            try
            {
                Assembly mod = Assembly.LoadFrom(Path.Combine(here, "BesiegeVR.dll"));
                Type entry = mod.GetType("BesiegeVR.BesiegeVRMod", true);
                entry.GetMethod("Boot", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
                Log("BesiegeVR.dll started");
            }
            catch (Exception e)
            {
                Log("BesiegeVR.dll did not start: " + e);
            }
        }

        static string FindManaged()
        {
            string exe = Environment.GetEnvironmentVariable("DOORSTOP_PROCESS_PATH");
            if (!string.IsNullOrEmpty(exe))
            {
                string data = Path.Combine(Path.GetDirectoryName(exe), Path.GetFileNameWithoutExtension(exe) + "_Data");
                if (Directory.Exists(data)) return Path.Combine(data, "Managed");
            }
            return Path.Combine(Path.Combine(Path.GetDirectoryName(here), "Besiege_Data"), "Managed");
        }

        static void Log(string s)
        {
            try
            {
                if (log == null)
                {
                    log = new StreamWriter(Path.Combine(ConfigDir(), "loader.log"), false);
                    log.AutoFlush = true;
                }
                log.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + s);
            }
            catch (Exception) { }
        }

        /// <summary>
        /// A log of the run before is kept as name-previous.log: the loader, the plugin (vr.log) and
        /// the mod (game.log) each start their file afresh, and after a crash the player restarts
        /// the game before anyone asks for the logs. The loader runs first, so it keeps vr.log too.
        /// </summary>
        static void KeepPrevious(string name)
        {
            try
            {
                string dir = ConfigDir();
                string from = Path.Combine(dir, name);
                if (File.Exists(from))
                    File.Copy(from, Path.Combine(dir, Path.GetFileNameWithoutExtension(name) + "-previous.log"), true);
            }
            catch (Exception) { }
        }

        /// <summary>
        /// What a player's report needs before anything else: the system, how the game was
        /// started, and which of the mod's files are where they should be, with their sizes and
        /// hashes (which build they are). The game's folder is the one above BesiegeVR.
        /// </summary>
        static void LogSystem(string managed)
        {
            try
            {
                bool windows = Environment.OSVersion.Platform == PlatformID.Win32NT;
                Log("system: " + Environment.OSVersion + ", " + (IntPtr.Size * 8) + "-bit process, "
                    + Environment.ProcessorCount + " processors");
                Log("command line: " + Environment.CommandLine);
                System.Collections.IDictionary env = Environment.GetEnvironmentVariables();
                System.Collections.Generic.List<string> names = new System.Collections.Generic.List<string>();
                foreach (System.Collections.DictionaryEntry e in env)
                {
                    string name = e.Key as string;
                    if (name == null) continue;
                    if (name.StartsWith("BESIEGEVR_") || name.StartsWith("DOORSTOP_") || name.StartsWith("XR_")
                        || name.StartsWith("PROTON_") || name == "LD_PRELOAD" || name == "GLIBC_TUNABLES"
                        || name == "WINEDLLOVERRIDES" || name == "SteamAppId" || name == "XDG_SESSION_TYPE"
                        || name == "WAYLAND_DISPLAY" || name == "DISPLAY" || name == "STEAM_COMPAT_TOOL_PATHS")
                        names.Add(name + "=" + e.Value);
                }
                names.Sort();
                Log("environment: " + (names.Count == 0 ? "(none of interest)" : string.Join("; ", names.ToArray())));

                string game = Path.GetDirectoryName(here);
                string data = Path.GetDirectoryName(managed);
                LogFile(Path.Combine(here, "BesiegeVR.dll"));
                LogFile(Path.Combine(here, "BesiegeVR.Loader.dll"));
                if (windows)
                {
                    LogFile(Path.Combine(Path.Combine(data, "Plugins"), "besiegevr.dll"));
                    LogFile(Path.Combine(game, "openxr_loader.dll"));
                    LogFile(Path.Combine(game, "winhttp.dll"));
                    LogFile(Path.Combine(game, "doorstop_config.ini"));
                }
                else
                {
                    LogFile(Path.Combine(Path.Combine(Path.Combine(data, "Plugins"), "x86_64"), "libbesiegevr.so"));
                    LogFile(Path.Combine(game, "libdoorstop.so"));
                    LogFile(Path.Combine(game, "run_besiegevr.sh"));
                }
                LogFile(Path.Combine(managed, "Assembly-CSharp.dll"));
                Log("config folder: " + ConfigDir());
            }
            catch (Exception e)
            {
                Log("system details not read: " + e.Message);
            }
        }

        static void LogFile(string path)
        {
            try
            {
                FileInfo f = new FileInfo(path);
                if (!f.Exists)
                {
                    Log("file MISSING: " + path);
                    return;
                }
                string hash;
                using (FileStream s = f.OpenRead())
                using (System.Security.Cryptography.MD5 md5 = System.Security.Cryptography.MD5.Create())
                    hash = BitConverter.ToString(md5.ComputeHash(s)).Replace("-", "").ToLowerInvariant().Substring(0, 12);
                Log("file " + path + ": " + f.Length + " bytes, " + f.LastWriteTime.ToString("yyyy-MM-dd HH:mm")
                    + ", md5 " + hash);
            }
            catch (Exception e)
            {
                Log("file " + path + ": not read (" + e.Message + ")");
            }
        }

        /// <summary>Same folder as the plugin's: %APPDATA%\besiege-vr, else $XDG_CONFIG_HOME or ~/.config.</summary>
        static string ConfigDir()
        {
            string dir;
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                dir = Environment.GetEnvironmentVariable("APPDATA");
            else
            {
                dir = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Environment.GetEnvironmentVariable("HOME"), ".config");
            }
            dir = Path.Combine(dir, "besiege-vr");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
