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

                MemoryStream ms = new MemoryStream();
                ue.Write(ms);
                Assembly.Load(ms.ToArray());
                Log("UnityEngine patched: Besiege VR starts from Input's static constructor");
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
