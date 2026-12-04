// Spike loader (see VrSpike.cs): what BepInEx would do, without MonoMod, whose runtime
// detours crash on Besiege's Mono (DetourHelper.GetIdentifiable / NativeDetour NREs).
//
// UnityDoorstop runs Doorstop.Entrypoint.Start() before any game assembly is loaded. Here:
//  - UnityEngine.dll is read with Cecil, Input's static constructor gets a call to
//    Loader.OnUnityReady() at its start, and the patched image is loaded from memory;
//  - Assembly-CSharp.dll is read with Cecil and every call to Input.get_mousePosition is
//    rewritten to VrInput.get_mousePosition (the input plan in docs/NATIVE-PLAN.md);
//  - OnUnityReady loads VrSpike.dll and adds its VrSpike component to a kept GameObject.
// Log: ~/.config/besiege-vr/loader.log.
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
            BesiegeVRSpike.Loader.Start();
        }
    }
}

namespace BesiegeVRSpike
{
    public static class VrInput
    {
        public static int Reads;
        public static UnityEngine.Vector3 get_mousePosition()
        {
            Reads++;
            return UnityEngine.Input.mousePosition;
        }
    }

    public static class Loader
    {
        static StreamWriter log;
        static string here;
        static bool started;

        public static void Log(string s)
        {
            try
            {
                if (log == null)
                {
                    string dir = Path.Combine(Environment.GetEnvironmentVariable("HOME"), ".config/besiege-vr");
                    Directory.CreateDirectory(dir);
                    log = new StreamWriter(Path.Combine(dir, "loader.log"), false);
                    log.AutoFlush = true;
                }
                log.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " " + s);
            }
            catch (Exception) { }
        }

        public static void Start()
        {
            try
            {
                here = Path.GetDirectoryName(typeof(Loader).Assembly.Location);
                string managed = Path.Combine(Path.GetDirectoryName(Environment.GetEnvironmentVariable("DOORSTOP_PROCESS_PATH") ?? ""), "Besiege_Data/Managed");
                if (!Directory.Exists(managed)) managed = Path.Combine(Directory.GetCurrentDirectory(), "Besiege_Data/Managed");
                Log("loader start: here " + here + ", managed " + managed + ", mono " + Environment.Version);
                AppDomain.CurrentDomain.AssemblyResolve += Resolve;

                DefaultAssemblyResolver resolver = new DefaultAssemblyResolver();
                resolver.AddSearchDirectory(managed);
                resolver.AddSearchDirectory(here);
                ReaderParameters rp = new ReaderParameters();
                rp.AssemblyResolver = resolver;
                ModuleDefinition loaderModule = ModuleDefinition.ReadModule(typeof(Loader).Assembly.Location, rp);

                // UnityEngine: boot hook in Input..cctor.
                AssemblyDefinition ue = AssemblyDefinition.ReadAssembly(Path.Combine(managed, "UnityEngine.dll"), rp);
                TypeDefinition input = ue.MainModule.GetType("UnityEngine.Input");
                MethodDefinition cctor = null;
                foreach (MethodDefinition m in input.Methods) if (m.Name == ".cctor") cctor = m;
                MethodReference ready = ue.MainModule.Import(Find(loaderModule, "BesiegeVRSpike.Loader", "OnUnityReady"));
                cctor.Body.GetILProcessor().InsertBefore(cctor.Body.Instructions[0], Instruction.Create(OpCodes.Call, ready));
                Log("UnityEngine: " + Rewrite(ue, loaderModule) + " Input.mousePosition call sites rewritten (SendMouseEvents, uGUI-free)");
                Load(ue, "UnityEngine");

                // Assembly-CSharp: every Input.get_mousePosition call goes through VrInput.
                AssemblyDefinition game = AssemblyDefinition.ReadAssembly(Path.Combine(managed, "Assembly-CSharp.dll"), rp);
                Log("Assembly-CSharp: " + Rewrite(game, loaderModule) + " Input.mousePosition call sites rewritten");
                Load(game, "Assembly-CSharp");
            }
            catch (Exception e) { Log("loader failed: " + e); }
        }

        static int Rewrite(AssemblyDefinition a, ModuleDefinition loaderModule)
        {
            MethodReference vr = a.MainModule.Import(Find(loaderModule, "BesiegeVRSpike.VrInput", "get_mousePosition"));
            int sites = 0;
            foreach (TypeDefinition t in a.MainModule.GetTypes())
            {
                if (t.FullName == "UnityEngine.Input") continue;
                foreach (MethodDefinition m in t.Methods)
                {
                    if (!m.HasBody) continue;
                    foreach (Instruction i in m.Body.Instructions)
                    {
                        MethodReference r = i.Operand as MethodReference;
                        if (r != null && r.Name == "get_mousePosition" && r.DeclaringType.FullName == "UnityEngine.Input")
                        {
                            i.Operand = vr;
                            sites++;
                        }
                    }
                }
            }
            return sites;
        }

        // Through Cecil, not reflection: reflecting on VrInput would load the unpatched
        // UnityEngine.dll from disk before the patched one.
        static MethodDefinition Find(ModuleDefinition m, string type, string method)
        {
            foreach (MethodDefinition d in m.GetType(type).Methods) if (d.Name == method) return d;
            throw new Exception(type + "." + method + " not found");
        }

        static void Load(AssemblyDefinition a, string name)
        {
            MemoryStream ms = new MemoryStream();
            a.Write(ms);
            Assembly loaded = Assembly.Load(ms.ToArray());
            Log(name + " patched and loaded from memory: " + loaded.FullName);
        }

        static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == name) return a;
            string path = Path.Combine(here, name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        }

        public static void OnUnityReady()
        {
            if (started) return;
            started = true;
            try
            {
                Log("Input..cctor: Unity ready, loading VrSpike");
                Assembly spike = Assembly.LoadFrom(Path.Combine(here, "VrSpike.dll"));
                UnityEngine.GameObject go = new UnityEngine.GameObject("BesiegeVRSpike");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent(spike.GetType("VrSpike"));
                Log("VrSpike added; game assemblies: " + Describe());
            }
            catch (Exception e) { Log("OnUnityReady failed: " + e); }
        }

        static string Describe()
        {
            string s = "";
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                string n = a.GetName().Name;
                if (n == "Assembly-CSharp" || n == "UnityEngine")
                    s += n + " (" + (a.Location == "" ? "memory" : a.Location) + ") ";
            }
            return s;
        }
    }
}
