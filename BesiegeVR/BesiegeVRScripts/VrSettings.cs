using System.Globalization;
using System.Text;

namespace BesiegeVR
{
    /// <summary>
    /// Player settings, kept as key=value lines in the mod's data folder
    /// (Besiege_Data/Mods/Data/BesiegeVR_&lt;id&gt;/settings.txt).
    /// </summary>
    public static class VrSettings
    {
        const string FileName = "settings.txt";

        public const int ModeFollow = 0;
        public const int ModeTable = 1;

        /// <summary>Render VR whenever the helper is connected.</summary>
        public static bool Enabled = true;
        public static int Port = 47811;
        public static int Mode = ModeFollow;

        /// <summary>World units per real metre, per mode. Table mode shrinks the world.</summary>
        public static float FollowScale = 1f;
        public static float TableScale = 20f;

        /// <summary>Where the table's centre sits relative to the recentred head, in metres.</summary>
        public static float TableHeight = -0.35f;
        public static float TableDistance = 0.6f;

        /// <summary>Share of the window width given to the flat UI panel.</summary>
        public static float PanelFraction = 1f / 3f;

        /// <summary>Fraction of the largest eye size the window allows.</summary>
        public static float EyeScale = 1f;

        /// <summary>Comma-separated camera names never rendered into the eyes.</summary>
        public static string ExcludeCameras = "";

        /// <summary>
        /// Also float the flat game view as a pane. Off: only menus float, and the game's
        /// world cameras draw nothing but the eyes.
        /// </summary>
        public static bool GameView = false;

        public static void Load()
        {
            try
            {
                if (!Modding.ModIO.ExistsFile(FileName, true)) return;
                foreach (string raw in Modding.ModIO.ReadAllLines(FileName, true))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    Set(raw.Substring(0, eq).Trim(), raw.Substring(eq + 1).Trim());
                }
            }
            catch (System.Exception e)
            {
                VrLog.Warn("settings not loaded: " + e.Message);
            }
        }

        public static void Save()
        {
            StringBuilder sb = new StringBuilder();
            Line(sb, "enabled", Enabled ? "true" : "false");
            Line(sb, "port", Port.ToString(CultureInfo.InvariantCulture));
            Line(sb, "mode", Mode == ModeTable ? "table" : "follow");
            Line(sb, "followScale", F(FollowScale));
            Line(sb, "tableScale", F(TableScale));
            Line(sb, "tableHeight", F(TableHeight));
            Line(sb, "tableDistance", F(TableDistance));
            Line(sb, "panelFraction", F(PanelFraction));
            Line(sb, "eyeScale", F(EyeScale));
            Line(sb, "excludeCameras", ExcludeCameras);
            Line(sb, "gameView", GameView ? "true" : "false");
            try
            {
                Modding.ModIO.WriteAllText(FileName, sb.ToString(), true);
            }
            catch (System.Exception e)
            {
                VrLog.Warn("settings not saved: " + e.Message);
            }
        }

        static void Set(string key, string value)
        {
            switch (key)
            {
                case "enabled": Enabled = value == "true"; break;
                case "port": Port = ParseInt(value, Port); break;
                case "mode": Mode = value == "table" ? ModeTable : ModeFollow; break;
                case "followScale": FollowScale = Parse(value, FollowScale); break;
                case "tableScale": TableScale = Parse(value, TableScale); break;
                case "tableHeight": TableHeight = Parse(value, TableHeight); break;
                case "tableDistance": TableDistance = Parse(value, TableDistance); break;
                case "panelFraction": PanelFraction = Parse(value, PanelFraction); break;
                case "eyeScale": EyeScale = Parse(value, EyeScale); break;
                case "excludeCameras": ExcludeCameras = value; break;
                case "gameView": GameView = value == "true"; break;
            }
        }

        public static bool IsExcluded(string cameraName)
        {
            if (ExcludeCameras.Length == 0) return false;
            foreach (string name in ExcludeCameras.Split(','))
                if (name.Trim() == cameraName) return true;
            return false;
        }

        public static float Parse(string s, float fallback)
        {
            float v;
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        public static int ParseInt(string s, int fallback)
        {
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        static string F(float v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        static void Line(StringBuilder sb, string key, string value)
        {
            sb.Append(key).Append('=').Append(value).Append('\n');
        }
    }
}
