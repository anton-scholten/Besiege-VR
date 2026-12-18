using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>The mod's version. A GitHub release tagged vX.Y.Z above it is offered as an update.</summary>
    public static class VrVersion
    {
        public const string Current = "0.1.0";
        public const string Repository = "anton-scholten/Besiege-VR";
        public const string RepositoryUrl = "https://github.com/" + Repository;
    }

    /// <summary>
    /// Updates the mod from GitHub releases (fetched by the plugin's libcurl: Unity 5.4's own TLS
    /// cannot reach GitHub). At start it asks the GitHub API for the latest
    /// release; if its tag is newer than VrVersion.Current and it carries the update archive
    /// (an uncompressed tar laid out as the Besiege folder: the game's Mono has no zlib), a
    /// window on the title screen offers it: update, see what is new (the release page, in the
    /// browser), or not now (asked again next start).
    ///
    /// Updating writes each file beside its target and renames it over (rename(2)): the running
    /// game keeps the files it has open or mapped (BesiegeVR.dll, libbesiegevr.so, doorstop), so
    /// this session goes on with the version it started with and the next start loads the new
    /// one. A copy over a mapped library would crash the game. Installs whose files are links
    /// (tools/install.sh, a developer's) are not touched. Windows cannot write over a loaded DLL
    /// either, but lets it be renamed: there each file in use is moved aside (".bvr-old"), the new
    /// one put in its name, and the old ones deleted at the next start (CleanOld).
    /// </summary>
    public class VrUpdate : MonoBehaviour
    {
        public static string AssetName
        {
            get { return Windows ? "besiege-vr-update-windows.tar" : "besiege-vr-update.tar"; }
        }

        static bool Windows { get { return Application.platform == RuntimePlatform.WindowsPlayer; } }

        /// <summary>Windows: the files an update moved aside, in use then, deleted now.</summary>
        public static void CleanOld()
        {
            if (!Windows) return;
            try
            {
                string game = Path.GetDirectoryName(Application.dataPath);
                foreach (string old in Directory.GetFiles(game, "*.bvr-old", SearchOption.AllDirectories))
                {
                    try { File.Delete(old); }
                    catch (System.Exception) { }   // still in use (another copy running): next time
                }
            }
            catch (System.Exception e)
            {
                VrLog.Warn("update: could not clear old files: " + e.Message);
            }
        }

        // The updater's state (no enums: they crash the game's compiler).
        const int Checking = 0, Idle = 1, Offer = 2, Working = 3, Done = 4, Failed = 5, Dismissed = 6;
        int phase = Checking;

        string latestTag = "", releaseUrl = "", assetUrl = "", message = "";
        VrUpdatePanel panel;

        [System.Serializable]
        public class ReleaseJson
        {
            public string tag_name = "";
            public string html_url = "";
            public AssetJson[] assets = new AssetJson[0];
        }

        [System.Serializable]
        public class AssetJson
        {
            public string name = "";
            public string browser_download_url = "";
        }

        static string Env(string name)
        {
            string v = System.Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(v)) return v;
            string t;
            return trial != null && trial.TryGetValue(name, out t) ? t : null;
        }

        // A trial update (tools/try-update.sh): update-trial.txt in the config folder, lines
        // "BESIEGEVR_UPDATE_FILE=<archive>" and "BESIEGEVR_UPDATE_DIR=<scratch folder>", read once and
        // deleted, so the next start is normal. It stands for the environment variables, which are
        // awkward to hand a game Steam starts.
        static Dictionary<string, string> trial;

        static void ReadTrial()
        {
            string path = VrPaths.Config("update-trial.txt");
            if (!File.Exists(path)) return;
            trial = new Dictionary<string, string>();
            try
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) trial[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
                File.Delete(path);
            }
            catch (System.Exception e)
            {
                VrLog.Warn("update: could not read " + path + ": " + e.Message);
            }
            // Never into the game itself: a trial without a scratch folder is no trial.
            string dir;
            if (!trial.TryGetValue("BESIEGEVR_UPDATE_DIR", out dir) || string.IsNullOrEmpty(dir)) trial = null;
            else VrLog.Info("update: trial from " + path + ", installing into " + dir);
        }

        void Start()
        {
            ReadTrial();
            if (!VrSettings.CheckUpdates && string.IsNullOrEmpty(Env("BESIEGEVR_UPDATE_FILE")))
            {
                phase = Idle;
                return;
            }
            StartCoroutine(Check());
        }

        string CurrentVersion
        {
            get { return string.IsNullOrEmpty(Env("BESIEGEVR_UPDATE_VERSION")) ? VrVersion.Current : Env("BESIEGEVR_UPDATE_VERSION"); }
        }

        IEnumerator Check()
        {
            // Testing: a local archive stands for a release.
            string file = Env("BESIEGEVR_UPDATE_FILE");
            if (!string.IsNullOrEmpty(file))
            {
                latestTag = "v9.9.9";
                releaseUrl = VrVersion.RepositoryUrl + "/releases";
                assetUrl = "file://" + file;
                phase = Offer;
                VrLog.Info("update: test archive " + file);
                yield break;
            }
            string repo = string.IsNullOrEmpty(Env("BESIEGEVR_UPDATE_REPO")) ? VrVersion.Repository : Env("BESIEGEVR_UPDATE_REPO");
            yield return StartCoroutine(Get("https://api.github.com/repos/" + repo + "/releases/latest"));
            if (fetched == null || fetchStatus != 200)
            {
                // 404: no release yet, or the repository is private.
                VrLog.Info("update: no release found (" + fetchMessage + ")");
                phase = Idle;
                yield break;
            }
            ReleaseJson release;
            try
            {
                release = JsonUtility.FromJson<ReleaseJson>(System.Text.Encoding.UTF8.GetString(fetched));
            }
            catch (System.Exception e)
            {
                VrLog.Warn("update: could not read the release: " + e.Message);
                phase = Idle;
                yield break;
            }
            latestTag = release.tag_name ?? "";
            releaseUrl = release.html_url ?? "";
            foreach (AssetJson a in release.assets ?? new AssetJson[0])
                if (a != null && a.name == AssetName) assetUrl = a.browser_download_url;
            bool newer = Compare(latestTag, CurrentVersion) > 0;
            VrLog.Info("update: latest release " + latestTag + ", this is v" + CurrentVersion
                       + (newer ? (assetUrl.Length > 0 ? ": offering it" : ", but it has no " + AssetName) : ": up to date"));
            phase = newer && assetUrl.Length > 0 ? Offer : Idle;
        }

        /// <summary>Compares "v1.2.3"-style versions; missing parts are 0.</summary>
        public static int Compare(string a, string b)
        {
            int[] x = Parts(a), y = Parts(b);
            for (int i = 0; i < 3; i++)
                if (x[i] != y[i]) return x[i] < y[i] ? -1 : 1;
            return 0;
        }

        static int[] Parts(string v)
        {
            int[] p = new int[3];
            v = (v ?? "").Trim().TrimStart('v', 'V');
            string[] s = v.Split('.', '-', '+');
            for (int i = 0; i < 3 && i < s.Length; i++) int.TryParse(s[i], out p[i]);
            return p;
        }

        void Update()
        {
            bool show = phase == Offer || phase == Working || phase == Done || phase == Failed;
            Transform hud = show ? VrUpdatePanel.TitleHud() : null;
            if (hud == null)
            {
                if (panel != null) panel.Destroy();
                panel = null;
                return;
            }
            if (panel == null || !panel.Alive) panel = VrUpdatePanel.Make(hud);
            if (panel == null) return;
            switch (phase)
            {
                case Offer:
                    panel.Show("BESIEGE VR " + latestTag.ToUpper() + " IS OUT", "YOU HAVE V" + CurrentVersion,
                               "UPDATE", "WHAT'S NEW", "NOT NOW");
                    break;
                case Working:
                    panel.Show("UPDATING BESIEGE VR", message, "", "", "");
                    break;
                case Done:
                    panel.Show("BESIEGE VR " + latestTag.ToUpper() + " IS INSTALLED", "PLEASE RESTART BESIEGE TO APPLY THE UPDATE.",
                               "", "WHAT'S NEW", "OK");
                    break;
                case Failed:
                    panel.Show("BESIEGE VR COULD NOT UPDATE", message, "", "WHAT'S NEW", "OK");
                    break;
            }
            string clicked = panel.TakeClick();
            if (clicked == "UPDATE" && phase == Offer)
            {
                phase = Working;
                message = "DOWNLOADING...";
                StartCoroutine(Apply());
            }
            else if (clicked == "WHAT'S NEW" && releaseUrl.Length > 0)
            {
                Application.OpenURL(releaseUrl);
            }
            else if (clicked == "NOT NOW" || clicked == "OK")
            {
                phase = Dismissed;
                panel.Destroy();
                panel = null;
            }
        }

        IEnumerator Apply()
        {
            byte[] tar = null;
            if (assetUrl.StartsWith("file://"))
            {
                try { tar = File.ReadAllBytes(assetUrl.Substring(7)); }
                catch (System.Exception e) { message = "COULD NOT READ " + e.Message.ToUpper(); }
            }
            else
            {
                yield return StartCoroutine(Get(assetUrl));
                if (fetched == null || fetchStatus != 200) message = "DOWNLOAD FAILED: " + fetchMessage.ToUpper();
                else tar = fetched;
            }
            if (tar == null || tar.Length < 1024)
            {
                if (message.StartsWith("DOWNLOADING")) message = "THE DOWNLOAD WAS EMPTY";
                phase = Failed;
                yield break;
            }
            message = "INSTALLING...";
            yield return null;
            string error = Install(tar, GameFolder());
            if (error == null)
            {
                phase = Done;
                VrLog.Info("update: " + latestTag + " installed; it loads at the next start");
            }
            else
            {
                message = error.ToUpper();
                phase = Failed;
                VrLog.Warn("update: " + error);
            }
        }

        byte[] fetched;
        int fetchStatus;
        string fetchMessage = "";

        /// <summary>GET through the plugin; leaves fetched/fetchStatus/fetchMessage.</summary>
        IEnumerator Get(string url)
        {
            fetched = null;
            fetchStatus = -1;
            fetchMessage = "";
            float until = Time.realtimeSinceStartup + 10f;
            while (!VrNative.Fetch(url))
            {
                if (!VrNative.Available || Time.realtimeSinceStartup > until)
                {
                    fetchMessage = "the plugin is not loaded";
                    yield break;
                }
                yield return null;
            }
            while ((fetchStatus = VrNative.FetchStatus()) == 0) yield return null;
            if (fetchStatus < 0) fetchMessage = VrNative.FetchError();
            else
            {
                fetchMessage = "HTTP " + fetchStatus;
                fetched = VrNative.FetchBody();
            }
        }

        static string GameFolder()
        {
            string target = Env("BESIEGEVR_UPDATE_DIR");   // testing: somewhere other than the game
            return string.IsNullOrEmpty(target) ? Path.GetDirectoryName(Application.dataPath) : target;
        }

        [DllImport("libc", SetLastError = true)]
        static extern int rename(string from, string to);
        [DllImport("libc", SetLastError = true)]
        static extern int chmod(string path, uint mode);
        [DllImport("libc", SetLastError = true)]
        static extern int readlink(string path, byte[] buffer, int size);

        struct Entry
        {
            public string Name;
            public int Offset, Size;
            public uint Mode;
        }

        /// <summary>Unpacks a ustar archive over `folder`. Returns null, or what went wrong.</summary>
        static string Install(byte[] tar, string folder)
        {
            List<Entry> files = new List<Entry>();
            int at = 0;
            while (at + 512 <= tar.Length)
            {
                if (tar[at] == 0) break;   // the two empty blocks at the end
                string name = Text(tar, at, 100);
                string prefix = Text(tar, at + 345, 155);
                if (prefix.Length > 0) name = prefix + "/" + name;
                int size = (int)Octal(tar, at + 124, 12);
                uint mode = (uint)Octal(tar, at + 100, 8);
                char type = (char)tar[at + 156];
                if ((type == '0' || type == '\0') && size >= 0 && at + 512 + size <= tar.Length)
                {
                    Entry e = new Entry();
                    e.Name = name.StartsWith("./") ? name.Substring(2) : name;
                    e.Offset = at + 512;
                    e.Size = size;
                    e.Mode = mode & 0x1FF;
                    if (e.Name.Length > 0 && !e.Name.Contains("..") && !e.Name.StartsWith("/")) files.Add(e);
                }
                at += 512 + (size + 511) / 512 * 512;
            }
            bool hasMod = false;
            foreach (Entry e in files) if (e.Name == "BesiegeVR/BesiegeVR.dll") hasMod = true;
            if (!hasMod) return "the archive holds no BesiegeVR/BesiegeVR.dll";
            byte[] link = new byte[1024];
            if (!Windows)
                foreach (Entry e in files)
                    if (readlink(Path.Combine(folder, e.Name), link, link.Length) >= 0)
                        return "this install is links into a source tree (" + e.Name + "): update it with git";
            foreach (Entry e in files)
            {
                string target = Path.Combine(folder, e.Name);
                string temp = target + ".bvr-new";
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using (FileStream s = new FileStream(temp, FileMode.Create, FileAccess.Write))
                        s.Write(tar, e.Offset, e.Size);
                    if (Windows)
                    {
                        if (File.Exists(target))
                        {
                            string old = target + ".bvr-old";
                            if (File.Exists(old)) File.Delete(old);
                            File.Move(target, old);   // a loaded DLL can be renamed, not written over
                        }
                        File.Move(temp, target);
                        continue;
                    }
                    chmod(temp, e.Mode != 0 ? e.Mode : 0x1A4);   // 0644 when the archive says nothing
                    if (rename(temp, target) != 0) return "could not replace " + e.Name + " (errno " + Marshal.GetLastWin32Error() + ")";
                }
                catch (System.Exception ex)
                {
                    return "could not write " + e.Name + ": " + ex.Message;
                }
            }
            return null;
        }

        static string Text(byte[] b, int at, int length)
        {
            int n = 0;
            while (n < length && b[at + n] != 0) n++;
            return System.Text.Encoding.ASCII.GetString(b, at, n);
        }

        static long Octal(byte[] b, int at, int length)
        {
            long v = 0;
            for (int i = 0; i < length; i++)
            {
                byte c = b[at + i];
                if (c >= (byte)'0' && c <= (byte)'7') v = v * 8 + (c - '0');
                else if (v > 0 || (c != (byte)' ' && c != 0)) break;
            }
            return v;
        }
    }
}
