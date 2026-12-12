using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The mod's keys, kept in keys.txt in the config folder as `name=Modifier+Trigger` lines
    /// (Unity KeyCode names; `None` for no modifier). Written with the defaults on first start;
    /// edit the file to rebind, then restart the game or type `vr keys`. The names are the ones
    /// Mod.xml declared when the mod went through Besiege's loader.
    /// </summary>
    public static class VrKeys
    {
        const string FileName = "keys.txt";

        // LeftAlt: unused by Besiege's own default bindings, so no key fires twice.
        // Retired, never to be given to another key (old keys.txt files still carry them, and are
        // read without complaint): vr-mode, vr-turn-left, vr-turn-right (table mode); vr-arrange,
        // vr-pin, vr-reset-panes (arrange mode; menus are reset from the VR MOD options tab);
        // vr-recenter (SteamVR's own recenter and the held right stick do it).
        static readonly string[] Defaults = {
            "vr-toggle", "LeftAlt+V",
            "vr-scale-up", "LeftAlt+Equals",
            "vr-scale-down", "LeftAlt+Minus",
        };

        class Binding
        {
            public KeyCode Modifier;
            public KeyCode Trigger;
        }

        static readonly Dictionary<string, Binding> bindings = new Dictionary<string, Binding>();

        public static void Load()
        {
            bindings.Clear();
            for (int i = 0; i < Defaults.Length; i += 2) Bind(Defaults[i], Defaults[i + 1]);
            string path = VrPaths.Config(FileName);
            try
            {
                if (!File.Exists(path))
                {
                    List<string> lines = new List<string>();
                    lines.Add("# Besiege VR keys: name=Modifier+Trigger, Unity KeyCode names, None for no modifier.");
                    for (int i = 0; i < Defaults.Length; i += 2) lines.Add(Defaults[i] + "=" + Defaults[i + 1]);
                    File.WriteAllLines(path, lines.ToArray());
                    return;
                }
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (line.StartsWith("#") || eq <= 0) continue;
                    if (!Bind(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim()))
                        VrLog.Warn("keys.txt: cannot read \"" + line + "\"");
                }
            }
            catch (System.Exception e)
            {
                VrLog.Warn("keys not loaded, defaults kept: " + e.Message);
            }
        }

        static bool Bind(string name, string keys)
        {
            string[] parts = keys.Split('+');
            Binding b = new Binding();
            try
            {
                if (parts.Length == 1)
                {
                    b.Modifier = KeyCode.None;
                    b.Trigger = (KeyCode)System.Enum.Parse(typeof(KeyCode), parts[0].Trim(), true);
                }
                else if (parts.Length == 2)
                {
                    b.Modifier = (KeyCode)System.Enum.Parse(typeof(KeyCode), parts[0].Trim(), true);
                    b.Trigger = (KeyCode)System.Enum.Parse(typeof(KeyCode), parts[1].Trim(), true);
                }
                else return false;
            }
            catch (System.ArgumentException)
            {
                return false;
            }
            bindings[name] = b;
            return true;
        }

        /// <summary>The trigger went down this frame with the modifier held.</summary>
        public static bool Pressed(string name)
        {
            Binding b;
            if (!bindings.TryGetValue(name, out b) || b.Trigger == KeyCode.None) return false;
            return Input.GetKeyDown(b.Trigger) && (b.Modifier == KeyCode.None || Input.GetKey(b.Modifier));
        }

        public static string Describe()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < Defaults.Length; i += 2)
            {
                Binding b;
                if (!bindings.TryGetValue(Defaults[i], out b)) continue;
                sb.Append(Defaults[i]).Append('=')
                  .Append(b.Modifier == KeyCode.None ? "" : b.Modifier + "+").Append(b.Trigger).Append("  ");
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// The config folder the plugin uses too: %APPDATA%\besiege-vr on Windows, else
    /// $XDG_CONFIG_HOME/besiege-vr or ~/.config/besiege-vr.
    /// </summary>
    public static class VrPaths
    {
        static string dir;

        public static string Config(string name)
        {
            if (dir == null)
            {
                string baseDir;
                if (Application.platform == RuntimePlatform.WindowsPlayer)
                    baseDir = System.Environment.GetEnvironmentVariable("APPDATA");
                else
                {
                    baseDir = System.Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                    if (string.IsNullOrEmpty(baseDir))
                        baseDir = Path.Combine(System.Environment.GetEnvironmentVariable("HOME"), ".config");
                }
                dir = Path.Combine(baseDir, "besiege-vr");
                Directory.CreateDirectory(dir);
            }
            return Path.Combine(dir, name);
        }
    }
}
