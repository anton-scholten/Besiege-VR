using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Player settings, kept as key=value lines in settings.txt in the config folder
    /// (VrPaths: ~/.config/besiege-vr, %APPDATA%\besiege-vr), beside the plugin's panes.txt.
    /// The first start copies the file the mod kept while Besiege's loader ran it
    /// (Besiege_Data/Mods/Data/BesiegeVR_&lt;id&gt;/settings.txt).
    /// </summary>
    public static class VrSettings
    {
        const string FileName = "settings.txt";

        /// <summary>The ID Besiege's loader gave the mod; only to find the old settings.</summary>
        const string OldModId = "c9e69ec2-69a6-4b3d-a63f-7292d208d90c";

        /// <summary>Render VR whenever the plugin is connected.</summary>
        public static bool Enabled = true;

        /// <summary>World units per real metre. (A table mode had its own; it was removed, and
        /// settings files' mode and table lines are ignored.)</summary>
        public static float FollowScale = 1f;

        /// <summary>Unused since the eyes left the window (the menus have all of it); kept so old settings files read.</summary>
        public static float UiReserve = 0.25f;

        /// <summary>Fraction of the largest eye size the window allows.</summary>
        public static float EyeScale = 1f;

        /// <summary>Eyes are never rendered bigger than the headset's recommended size times this.</summary>
        public static float Supersample = 1f;

        /// <summary>Render the interface texture every this many frames: 1 updates the menus with every frame, 2 halves their cost.</summary>
        public static int UiRate = 2;

        /// <summary>
        /// While VR is on, collapse the game's screen-effect cameras (culling mask 0, like the
        /// level editor's blur): their output is painted over and never seen.
        /// </summary>
        public static bool HideEffects = true;

        /// <summary>
        /// Let the interface cameras draw to the window as well as into the interface texture.
        /// Off: they still receive the mouse, but draw nothing there, since the window is
        /// painted over anyway.
        /// </summary>
        public static bool ScreenInterface = false;

        /// <summary>Comma-separated camera names never rendered into the eyes.</summary>
        public static string ExcludeCameras = "";

        /// <summary>
        /// Also float the flat game view as a pane. Off: only menus float, and the game's
        /// world cameras draw nothing but the eyes.
        /// </summary>
        public static bool GameView = false;

        /// <summary>
        /// The title screen in stereo 3D (its orthographic camera drawn in perspective, the
        /// planets around you). Off: shown as a flat screen like the other menu scenes.
        /// </summary>
        public static bool Title3D = true;

        /// <summary>Metres the title's planets view spans in height, and how far away it sits.</summary>
        public static float TitleSize = 1.6f;
        public static float TitleDistance = 1f;
        /// <summary>Metres the title's planets are drawn below eye level's default.</summary>
        public static float TitleLower = 0.3f;
        /// <summary>Metres the moons and planets orbiting the title's planet are brought towards you.</summary>
        public static float TitleOrbitCloser = 0.25f;
        /// <summary>Metres the statue that opens the sandboxes and expansions is brought towards you.</summary>
        public static float TitleExpansionsCloser = 0.35f;
        /// <summary>Metres the sandboxes' worlds (behind the expansions statue) come nearer.</summary>
        public static float TitleSandboxesCloser = 0.3f;
        /// <summary>The move, turn and scale handles' size in the headset: 1 is their size on a
        /// monitor at 41 degrees, as large to the eye at any distance (VrGizmos).</summary>
        public static float GizmoScale = 2f;

        /// <summary>Look for a newer release on GitHub at start, and offer it on the title screen.</summary>
        public static bool CheckUpdates = true;

        /// <summary>How opaque menu backgrounds are in the headset: 0 none (only buttons and
        /// text), 1 solid. Besiege's own look is about 0.72.</summary>
        public static float MenuOpacity = 0.72f;
        /// <summary>The world behind the translucent menus is blurred in the eyes (the plugin).</summary>
        public static bool MenuBlur = true;

        /// <summary>The title's logo and buttons: a nearer layer, this high and this far away, metres.</summary>
        public static float MenuSize = 0.5f;
        public static float MenuDistance = 0.7f;

        /// <summary>
        /// The game's frame rate while VR is on: auto (the headset's rate, or half of it when the
        /// game cannot keep up), full, half, or off (the game's own cap). VrPace.
        /// </summary>
        public static string FrameRate = "auto";

        /// <summary>Draw each Besiege menu on its own, so overlapping menus do not show in each other's panels.</summary>
        public static bool MenusApart = true;
        // Draw the controllers in the eyes (the runtime's model, else a simple stand-in). On by
        // default since 2026-12-18 (the player's choice); they lag the hands by a game frame.
        public static bool DrawControllers = true;
        /// <summary>The controllers' roles swapped: the left hand points, clicks and orbits, the right
        /// one holds Shift, turns the time knob and walks.</summary>
        public static bool LeftHanded = false;
        /// <summary>Each controller's buttons and what they do now, beside it (VrBindings).</summary>
        public static bool ShowBindings = true;
        /// <summary>Sticks, triggers and grips mapped as machine keys give how far they are pushed
        /// (VrPad): a wheel turns at half speed with the stick half pushed. Off: on or off, as keys.</summary>
        public static bool AnalogInput = true;
        /// <summary>How strong the controllers vibrate, 0 (not at all) to 1 (VrHaptics).</summary>
        public static float Vibration = 1f;
        /// <summary>The god tool in levels (VrGodTools): "off", "bats" (both controllers are long
        /// rods that hit things) or "wind" (the pointing hand's trigger blows along its ray while
        /// the level simulates).</summary>
        public static string GodTool = "off";

        /// <summary>The fanned toolbars' arc radius against the mod's own (VrFanUi): above 1 flatter,
        /// below 1 more curved. 0.5 to 3.</summary>
        public static float FanRadius = 1f;
        /// <summary>The hovered block or level object turns as a 3D model in front of its button (VrPreview).</summary>
        public static bool Preview3D = true;

        /// <summary>Rearrange the toolbars' buttons into a fan on the screen (VrFanUi), while VR runs.</summary>
        public static bool FanUi = true;
        public static string FanMenus = "TopBar,BottomBar";

        /// <summary>
        /// Report each button of the HUD menus named in ButtonMenus as its own pane, grouped by
        /// menu (docs/DESIGN-BUTTONS.md). Off: those menus are one pane each, as before.
        /// </summary>
        public static bool Buttons = true;
        public static string ButtonMenus = "TopBar,BottomBar";

        public static void Load()
        {
            try
            {
                string path = VrPaths.Config(FileName);
                if (!File.Exists(path))
                {
                    string old = Path.Combine(Application.dataPath, "Mods/Data/BesiegeVR_" + OldModId + "/" + FileName);
                    if (!File.Exists(old)) return;
                    File.Copy(old, path);
                    VrLog.Info("settings copied from " + old);
                }
                foreach (string raw in File.ReadAllLines(path))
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
            Line(sb, "followScale", F(FollowScale));
            Line(sb, "uiReserve", F(UiReserve));
            Line(sb, "supersample", F(Supersample));
            Line(sb, "uiRate", UiRate.ToString(CultureInfo.InvariantCulture));
            Line(sb, "hideEffects", HideEffects ? "true" : "false");
            Line(sb, "screenInterface", ScreenInterface ? "true" : "false");
            Line(sb, "eyeScale", F(EyeScale));
            Line(sb, "excludeCameras", ExcludeCameras);
            Line(sb, "gameView", GameView ? "true" : "false");
            Line(sb, "title3d", Title3D ? "true" : "false");
            Line(sb, "titleSize", F(TitleSize));
            Line(sb, "titleDistance", F(TitleDistance));
            Line(sb, "titleLower", F(TitleLower));
            Line(sb, "titleOrbitCloser", F(TitleOrbitCloser));
            Line(sb, "titleExpansionsCloser", F(TitleExpansionsCloser));
            Line(sb, "titleSandboxesCloser", F(TitleSandboxesCloser));
            Line(sb, "gizmoScale", F(GizmoScale));
            Line(sb, "checkUpdates", CheckUpdates ? "true" : "false");
            Line(sb, "menuOpacity", F(MenuOpacity));
            Line(sb, "menuBlur", MenuBlur ? "true" : "false");
            Line(sb, "menuSize", F(MenuSize));
            Line(sb, "menuDistance", F(MenuDistance));
            Line(sb, "frameRate", FrameRate);
            Line(sb, "menusApart", MenusApart ? "true" : "false");
            Line(sb, "drawControllers", DrawControllers ? "true" : "false");
            Line(sb, "leftHanded", LeftHanded ? "true" : "false");
            Line(sb, "showBindings", ShowBindings ? "true" : "false");
            Line(sb, "analogInput", AnalogInput ? "true" : "false");
            Line(sb, "vibration", F(Vibration));
            Line(sb, "godTool", GodTool);
            Line(sb, "fanRadius", F(FanRadius));
            Line(sb, "preview3d", Preview3D ? "true" : "false");
            Line(sb, "fanMenus", FanMenus);
            Line(sb, "buttons", Buttons ? "true" : "false");
            Line(sb, "buttonMenus", ButtonMenus);
            try
            {
                File.WriteAllText(VrPaths.Config(FileName), sb.ToString());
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
                case "followScale": FollowScale = Parse(value, FollowScale); break;
                case "uiReserve": UiReserve = Parse(value, UiReserve); break;
                case "supersample": Supersample = Parse(value, Supersample); break;
                case "uiRate": UiRate = ParseInt(value, UiRate); break;
                case "hideEffects": HideEffects = value == "true"; break;
                case "screenInterface": ScreenInterface = value == "true"; break;
                case "eyeScale": EyeScale = Parse(value, EyeScale); break;
                case "excludeCameras": ExcludeCameras = value; break;
                case "gameView": GameView = value == "true"; break;
                case "title3d": Title3D = value == "true"; break;
                case "titleSize": TitleSize = Parse(value, TitleSize); break;
                case "titleDistance": TitleDistance = Parse(value, TitleDistance); break;
                case "titleLower": TitleLower = Parse(value, TitleLower); break;
                case "titleOrbitCloser": TitleOrbitCloser = Parse(value, TitleOrbitCloser); break;
                case "titleExpansionsCloser": TitleExpansionsCloser = Parse(value, TitleExpansionsCloser); break;
                case "titleSandboxesCloser": TitleSandboxesCloser = Parse(value, TitleSandboxesCloser); break;
                case "gizmoScale": GizmoScale = Parse(value, GizmoScale); break;
                case "checkUpdates": CheckUpdates = value.Trim().ToLower() != "false"; break;
                case "menuOpacity": MenuOpacity = Mathf.Clamp01(Parse(value, MenuOpacity)); break;
                case "menuBlur": MenuBlur = value.Trim().ToLowerInvariant() != "false"; break;
                case "menuSize": MenuSize = Parse(value, MenuSize); break;
                case "menuDistance": MenuDistance = Parse(value, MenuDistance); break;
                case "frameRate": FrameRate = ValidFrameRate(value) ? value : FrameRate; break;
                case "menusApart": MenusApart = value == "true"; break;
                case "drawControllers": DrawControllers = value == "true"; break;
                case "leftHanded": LeftHanded = value == "true"; break;
                case "showBindings": ShowBindings = value == "true"; break;
                case "analogInput": AnalogInput = value == "true"; break;
                case "vibration": Vibration = Mathf.Clamp01(Parse(value, Vibration)); break;
                case "godTool": GodTool = value == "bats" || value == "wind" || value == "meteor" || value == "sun" ? value : "off"; break;
                case "fanRadius": FanRadius = Mathf.Clamp(Parse(value, FanRadius), 0.5f, 3f); break;
                case "preview3d": Preview3D = value != "false"; break;
                case "fanUi": break;   // always on now; `vr fan off` still turns it off until restart
                case "fanMenus": FanMenus = value; break;
                case "buttons": Buttons = value == "true"; break;
                case "buttonMenus": ButtonMenus = value; break;
            }
        }

        public static bool ValidFrameRate(string v)
        {
            return v == "auto" || v == "full" || v == "half" || v == "off";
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
