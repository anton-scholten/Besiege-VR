using System.IO;
using System.Text;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// What a player's report needs. game.log in the config folder gets every message of the game's
    /// own log (the mod's, the game's, other mods', exceptions with their stack): Unity's Player.log
    /// lives elsewhere on each system and starts afresh with every run, and after a crash the player
    /// has restarted the game before anyone asks. The run before is kept as game-previous.log (the
    /// loader keeps loader.log and vr.log the same way). At start the system, the game and the
    /// settings are logged; `vr report` puts all of it into report.txt, one file to send.
    /// </summary>
    public static class VrDiag
    {
        const long MaxLog = 32L * 1024 * 1024;
        const int ReportTail = 256 * 1024;

        static readonly object gate = new object();
        static StreamWriter log;
        static long written;
        static string lastMessage;
        static int repeats;

        public static void Start()
        {
            try
            {
                string path = VrPaths.Config("game.log");
                if (File.Exists(path)) File.Copy(path, VrPaths.Config("game-previous.log"), true);
                FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                log = new StreamWriter(stream);
                log.AutoFlush = true;
                Application.logMessageReceivedThreaded += OnLog;
            }
            catch (System.Exception e)
            {
                VrLog.Warn("game.log not written: " + e.Message);
            }
            LogStartup();
        }

        static void OnLog(string message, string stack, LogType type)
        {
            lock (gate)
            {
                if (log == null) return;
                try
                {
                    if (message == lastMessage)
                    {
                        repeats++;
                        return;
                    }
                    if (repeats > 0) Write("  (the line above " + repeats + " more times)");
                    repeats = 0;
                    lastMessage = message;
                    string line = System.DateTime.Now.ToString("HH:mm:ss.fff") + " "
                        + (type == LogType.Log ? "" : type + ": ") + message;
                    if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
                        if (!string.IsNullOrEmpty(stack)) line += "\n" + stack.TrimEnd();
                    Write(line);
                }
                catch (System.Exception) { }
            }
        }

        static void Write(string line)
        {
            if (written > MaxLog)
                return;
            written += line.Length + 1;
            log.WriteLine(line);
            if (written > MaxLog) log.WriteLine("(game.log stops here: " + (MaxLog >> 20) + " MB)");
        }

        static void LogStartup()
        {
            try
            {
                VrLog.Info("Besiege VR " + VrVersion.Current + " on Besiege " + GameVersion() + ", Unity "
                    + Application.unityVersion + ", " + Application.platform);
                VrLog.Info("system: " + SystemInfo.operatingSystem + "; " + SystemInfo.processorType + " x"
                    + SystemInfo.processorCount + "; " + SystemInfo.systemMemorySize + " MB memory");
                VrLog.Info("graphics: " + SystemInfo.graphicsDeviceName + " (" + SystemInfo.graphicsDeviceVendor + "), "
                    + SystemInfo.graphicsDeviceVersion + ", " + SystemInfo.graphicsDeviceType + ", "
                    + SystemInfo.graphicsMemorySize + " MB");
                VrLog.Info("screen: " + Screen.width + "x" + Screen.height + (Screen.fullScreen ? " fullscreen" : " windowed")
                    + ", " + Screen.currentResolution.refreshRate + " Hz");
                VrLog.Info("game folder: " + Path.GetDirectoryName(Application.dataPath) + "; config folder: "
                    + Path.GetDirectoryName(VrPaths.Config("settings.txt")));
                string settings = VrPaths.Config("settings.txt");
                if (File.Exists(settings))
                    VrLog.Info("settings.txt: " + File.ReadAllText(settings).Trim().Replace("\r", "").Replace("\n", "; "));
                else
                    VrLog.Info("settings.txt: none yet (defaults)");
            }
            catch (System.Exception e)
            {
                VrLog.Warn("startup details not read: " + e.Message);
            }
        }

        static string GameVersion()
        {
            try { return VersionNumber.GetVersionString(); }
            catch (System.Exception) { return "?"; }
        }

        /// <summary>`vr report`: every log and setting of this run and the one before, in one file.</summary>
        public static string WriteReport()
        {
            string path = VrPaths.Config("report.txt");
            StringBuilder b = new StringBuilder();
            b.Append("Besiege VR report, ").Append(System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append('\n');
            b.Append("Besiege VR ").Append(VrVersion.Current).Append(", Besiege ").Append(GameVersion())
                .Append(", ").Append(SystemInfo.operatingSystem).Append(", ").Append(SystemInfo.graphicsDeviceName)
                .Append(", ").Append(SystemInfo.graphicsDeviceVersion).Append('\n');
            string[] files = { "loader.log", "vr.log", "game.log", "settings.txt", "keys.txt",
                "loader-previous.log", "vr-previous.log", "game-previous.log" };
            for (int i = 0; i < files.Length; i++)
            {
                b.Append("\n===== ").Append(files[i]).Append(" =====\n");
                b.Append(Tail(VrPaths.Config(files[i])));
            }
            File.WriteAllText(path, b.ToString());
            return path;
        }

        static string Tail(string path)
        {
            try
            {
                if (!File.Exists(path)) return "(none)\n";
                using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long start = s.Length > ReportTail ? s.Length - ReportTail : 0;
                    s.Seek(start, SeekOrigin.Begin);
                    byte[] bytes = new byte[s.Length - start];
                    int read = 0;
                    while (read < bytes.Length)
                    {
                        int n = s.Read(bytes, read, bytes.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    string text = Encoding.UTF8.GetString(bytes, 0, read);
                    return (start > 0 ? "(only the last " + (ReportTail >> 10) + " KB)\n" : "") + text
                        + (text.EndsWith("\n") ? "" : "\n");
                }
            }
            catch (System.Exception e)
            {
                return "(not read: " + e.Message + ")\n";
            }
        }
    }
}
