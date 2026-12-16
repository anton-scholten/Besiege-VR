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
                string managed = FindManaged();
                Log("Besiege VR loader, in " + here + "; game assemblies in " + managed + "; Mono " + Environment.Version);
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

                MemoryStream ms = new MemoryStream();
                ue.Write(ms);
                Assembly.Load(ms.ToArray());
                Log("UnityEngine patched: Besiege VR starts from Input's static constructor");
                if (Environment.GetEnvironmentVariable("BESIEGEVR_TEST_NOWORKSHOP") == "1")
                    SkipWorkshop(managed, rp);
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
        static void SkipWorkshop(string managed, ReaderParameters rp)
        {
            try
            {
                AssemblyDefinition game = AssemblyDefinition.ReadAssembly(Path.Combine(managed, "Assembly-CSharp.dll"), rp);
                TypeDefinition source = game.MainModule.GetType("InternalModding.Loading.Sources.WorkshopModSource");
                MethodDefinition getMods = null;
                if (source != null)
                    foreach (MethodDefinition m in source.Methods)
                        if (m.Name == "GetMods" && m.HasBody && m.Parameters.Count == 2) getMods = m;
                if (getMods == null)
                {
                    Log("BESIEGEVR_TEST_NOWORKSHOP: no WorkshopModSource.GetMods, Workshop mods load as usual");
                    return;
                }
                ILProcessor il = getMods.Body.GetILProcessor();
                Instruction first = getMods.Body.Instructions[0];
                Instruction ret = il.Create(OpCodes.Ret);
                il.InsertBefore(first, il.Create(OpCodes.Ldarg_2));
                il.InsertBefore(first, il.Create(OpCodes.Brfalse, ret));
                il.InsertBefore(first, il.Create(OpCodes.Ldarg_2));
                il.InsertBefore(first, il.Create(OpCodes.Callvirt, game.MainModule.Import(typeof(Action).GetMethod("Invoke"))));
                il.InsertBefore(first, ret);
                MemoryStream ms = new MemoryStream();
                game.Write(ms);
                Assembly.Load(ms.ToArray());
                Log("BESIEGEVR_TEST_NOWORKSHOP: Workshop mods are not loaded this run");
            }
            catch (Exception e)
            {
                Log("BESIEGEVR_TEST_NOWORKSHOP failed, Workshop mods load as usual: " + e.Message);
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
