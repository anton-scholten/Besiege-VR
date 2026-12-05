using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace BesiegeVR
{
    public class VrPane
    {
        public string Name;
        public Rect Rect;        // window pixels, top-left origin, at the game's full size
        public bool ViewPinned;  // default pin: bars along the screen's top or bottom edge
        public Rect Atlas;       // its tile in the window (VrAtlas); empty when it did not fit
        public Transform Root;   // a Besiege mesh menu (or one button of it): its hierarchy, drawn on its own (VrRig.RenderUi)
        public Transform Menu;   // for a button: the menu it belongs to (rendered once for all its buttons); else null
        public string Group = "";   // for a button: its menu's name; "" for an ordinary menu
        public int Order;        // for a button: its place among its group's buttons, left to right, then top to bottom
        public int Lift;         // raised over its menu in VR (VrFanUi.Raised): 1 a hovered button, 2 a popup, 3 a tip (drawn only)
        public string Parent = "";  // the menu it rises from
        public bool SoftKey;     // with SeeThrough: alpha from brightness, edges soft (the title's text)
        public bool SeeThrough;  // drawn over black, black see-through in VR (the fanned bars, raised parts)
        public bool OwnPicture;  // drawn alone into a picture of its own (VrRig.RenderRaised)
        public int EyeOnly;      // 1 left, 2 right: one eye's half of the hovered item's model (VrPreview)
    }

    /// <summary>
    /// Finds Besiege's menus inside the panel, each a window rectangle the plugin crops
    /// into its own floating quad:
    /// - mesh UI under the scene's HUD root (top bar, block bar, editor windows), one pane
    ///   per active child, measured by projecting its renderers through the camera that
    ///   draws their layer;
    /// - the block mapper, whose window is its tallest renderer named Background;
    /// - uGUI canvases (other mods' windows), one pane per child with visible graphics.
    /// </summary>
    public static class VrPanes
    {
        const float MinSize = 12f;

        static readonly List<VrPane> panes = new List<VrPane>();
        static readonly HashSet<string> names = new HashSet<string>();
        static readonly Vector3[] corners = new Vector3[4];
        static Canvas[] canvases = new Canvas[0];

        /// <summary>The scene's canvases, as last searched (twice a second, by Detect); VrPanel
        /// converts them from the same list rather than searching again.</summary>
        public static Canvas[] Canvases
        {
            get { return canvases; }
        }
        static float nextCanvasScan;
        static readonly List<VrPane> found = new List<VrPane>();
        static readonly List<MonoBehaviour> behaviours = new List<MonoBehaviour>();

        // Each button menu's buttons, found by walking its hierarchy: the block bar holds every
        // block in the game, so the walk is repeated only every ButtonScan seconds; rectangles are
        // measured every frame.
        const float ButtonScan = 0.5f;
        static readonly Dictionary<Transform, List<Transform>> buttonLists = new Dictionary<Transform, List<Transform>>();
        static readonly Dictionary<Transform, float> buttonScanAt = new Dictionary<Transform, float>();

        // The title screen's interface root, and its children that are not menus: the planets'
        // hover labels (they belong beside the planets) and a full-screen fade.
        const string TitleHudRoot = "HUD Cam";
        static readonly string[] TitleHudSkip = { "TOOLTIPS", "FADE", "Quad Big" };   // Quad Big: the planets' glow, larger than the screen

        // Menus that are scene roots of their own, outside HUD and HUD Cam: the options window
        // (MainOptionsMenu, the title's OPTIONS and the cog in levels) and the title's mod list
        // (ModListUI). Both are mesh UI drawn by an interface camera, behind full-screen backdrops.
        static readonly string[] RootMenus = { "OptionsMenu", "Mod List" };
        static readonly GameObject[] rootMenus = new GameObject[RootMenus.Length];
        static float nextRootScan;

        // A renderer covering this share of the window is a backdrop (a blur, a click-catcher),
        // not the menu: left out of the menu's rectangle.
        const float BackdropShare = 0.8f;

        // The Home menu (the level's "RETURN TO MENU"): Besiege's panel behind it stops short of
        // its last lines (quit, cancel). Its panel is hidden while VR runs and the menu gets an
        // even margin, all of it the menus' own see-through background in the headset.
        const string HomeMenu = "RETURN TO MENU";

        /// <summary>A level's Home menu or big options are open: the plugin gives them every click
        /// and the eyes are darkened behind them (VrRig.DimEye).</summary>
        public static bool ModalOpen;
        const float HomeMargin = 56f;
        static readonly List<Renderer> hiddenBacks = new List<Renderer>();

        static void HideBack(Transform back)
        {
            Renderer r = back != null ? back.GetComponent<Renderer>() : null;
            if (r == null || !r.enabled) return;
            r.enabled = false;
            hiddenBacks.Add(r);
        }

        /// <summary>Puts back the menu panels hidden for VR.</summary>
        public static void RestoreBacks()
        {
            foreach (Renderer r in hiddenBacks)
                if (r != null) r.enabled = true;
            hiddenBacks.Clear();
        }

        /// <summary>Extra room round a window's content, window pixels: the options window's text
        /// ran to its card's edges, the Home menu's panel stops short of its last lines.</summary>
        static float Margin(string name)
        {
            if (name == HomeMenu) return HomeMargin;
            if (name == "OptionsMenu") return 96f;
            if (name == "Mod List") return 40f;
            if (name == "DestroyConfirm" || name == ClearLevel) return 40f;
            if (name == "LEVEL SETTINGS") return 48f;
            if (name == FileBrowser) return 40f;
            return 0f;
        }

        /// <summary>The "important" windows: the Home menu, the big options (in a level or the
        /// title), the destroy-machine question. Alone in the headset, fixed in front, the world
        /// darkened behind them; the plugin's modalWindow() names the same.</summary>
        public static bool IsModal(string name)
        {
            return name == HomeMenu || name == "OptionsMenu" || name == "Mod List" || name == "DestroyConfirm" || name == ClearLevel ||
                   name == FileBrowser || name == "LEVEL SETTINGS" || IsAchievements(name);
        }

        /// <summary>The level editor's "delete the level?" question (a HUD child).</summary>
        const string ClearLevel = "CLEAR LEVEL WARNING";
        /// <summary>Load and save, machines and levels: a HUD child made when it opens.</summary>
        const string FileBrowser = "FileBrowserView";

        /// <summary>
        /// Load and save (machines and levels) as tall as two rows of saves, whatever they hold:
        /// Besiege's window ends at its last row of cards, so with one row it was short and its
        /// background stopped at the cards, and each of the four came up a different size. Its
        /// width is at least 0.9 of the screen, about the machine browser's (the level browser's
        /// measured 0.87), about its own middle; two rows measured 0.55 of it. The space below
        /// the cards is the translucent floor every menu gets.
        /// </summary>
        static Rect TwoRows(Rect r)
        {
            float w = Mathf.Min(Mathf.Max(r.width, Screen.width * 0.9f), Screen.width);
            float x = Mathf.Clamp(r.center.x - w * 0.5f, 0f, Screen.width - w);
            float h = Mathf.Max(r.height, w * 0.55f);
            return new Rect(x, r.y, w, h);
        }
        /// <summary>The achievements list (canvas_child): JournalCanvas_ on the title, Canvas_
        /// from a level's Home menu.</summary>
        static bool IsAchievements(string name)
        {
            return name == "JournalCanvas_Achievement_UI_List" || name == "Canvas_Achievement_UI_List";
        }
        /// <summary>The file browser's tabs again, large, as a canvas of their own across the top
        /// of the screen; the browser shows the same tabs in its own corner.</summary>
        static bool DuplicateTabs(string name)
        {
            return name.StartsWith("Tabs") && name.Contains("Canvas");
        }

        static Rect Pad(Rect r, float m)
        {
            return new Rect(r.x - m, r.y - m, r.width + 2f * m, r.height + 2f * m);
        }

        /// <param name="titleHud">Title mode: the title's logo and buttons (children of the "HUD
        /// Cam" object) are menus too.</param>
        public static List<VrPane> Detect(Rect clip, bool gameView, bool titleHud)
        {
            panes.Clear();
            names.Clear();
            ModalOpen = VrLinkNotice.Showing;
            if (gameView) Add("GameView", clip, clip);

            // A won (or lost) level's win screen: the fanfare, flags and trumpets, the results and
            // their buttons. Besiege draws it over the whole screen, which the whole-screen rule
            // dropped, so it never showed in the headset. Measured without its backdrop; the
            // plugin holds it in front of the eyes (viewFixed).
            Transform winRoot = null;
            // Our own lookup: SingleInstanceFindOnly's Instance searches the scene on every call
            // while none exists (5 ms a frame on the islands).
            // Only in a level (a scene with a HUD), and then once in the scene and every few seconds
            // after: a FindObjectOfType took 7 ms on the islands.
            if (Application.loadedLevel != winScene)
            {
                winScene = Application.loadedLevel;
                winScreen = null;
                nextWinLookup = 0f;
            }
            if (winScreen == null && Time.unscaledTime >= nextWinLookup)
            {
                nextWinLookup = Time.unscaledTime + 3f;
                if (GameObject.Find("HUD") != null) winScreen = Object.FindObjectOfType<WinScreen>();
            }
            WinScreen win = winScreen;
            WinShowing = win != null && win.Visible && win.gameObject.activeInHierarchy;
            if (WinShowing)
            {
                winRoot = win.transform;
                if (!winLogged)
                {
                    winLogged = true;
                    VrLog.Info("win screen: " + VrCommands.PathOf(winRoot));
                }
                Rect wr;
                if (MeshRect(winRoot, clip, out wr)) Add(WinPane, Pad(wr, 24f), clip, winRoot);
            }

            VrProf.Mark("d.win");
            GameObject hud = GameObject.Find("HUD");
            // The block mapper's window is measured on its own (MapperRect); its HUD child, measured
            // whole, came out as a second, half-screen pane beside it.
            Transform mapperRoot = MapperRoot(hud);
            if (hud != null)
            {
                for (int ci1 = 0; ci1 < hud.transform.childCount; ci1++)
                {
                    Transform child = hud.transform.GetChild(ci1);
                    if (!child.gameObject.activeInHierarchy || child == mapperRoot) continue;
                    if (winRoot != null && (child == winRoot || winRoot.IsChildOf(child))) continue;
                    string name = VrName.Of(child);
                    if (VrSettings.Buttons && !(VrSettings.FanUi && IsFanMenu(name)) && IsButtonMenu(name))
                    {
                        AddButtons(child, clip);
                        continue;
                    }
                    Rect r;
                    if (DuplicateTabs(name)) continue;
                    // The level's progress is an arc under the fanned tools (VrTimeArcs); Besiege's
                    // own bar, left active in the sandbox with nothing to show, floated as an empty
                    // dark strip with handles.
                    if (VrSettings.FanUi && name == "ProgressBar") continue;
                    if (name == HomeMenu) HideBack(child.Find("BG"));
                    if (IsModal(name)) ModalOpen = true;
                    if (VrSettings.FanUi && IsFanMenu(name) && VrFanUi.FanRects.TryGetValue(name, out r))
                        Add(name, r, clip, child);
                    else if (MeshRect(child, clip, out r))
                    {
                        if (name == FileBrowser) r = TwoRows(r);
                        Add(name, Pad(r, Margin(name)), clip, child);
                    }
                }
            }

            VrProf.Mark("d.hud");
            if (titleHud)
            {
                GameObject title = GameObject.Find(TitleHudRoot);
                if (title != null)
                {
                    for (int ci2 = 0; ci2 < title.transform.childCount; ci2++)
                    {
                        Transform child = title.transform.GetChild(ci2);
                        if (child.name == "TOOLTIPS" && child.gameObject.activeInHierarchy)
                        {
                            // What an island or planet under the pointer is ("IPSILON TOOLTIP":
                            // its name, conquered or locked). Besiege shows it beside the planet;
                            // as Title_<name>_TT the plugin stands it under the logo, as the
                            // islands' level tips (placeByLogo). Shown ones have their renderers on.
                            for (int ci3 = 0; ci3 < child.childCount; ci3++)
                            {
                                Transform tip = child.GetChild(ci3);
                                Rect tr;
                                if (!tip.gameObject.activeInHierarchy || !MeshRect(tip, clip, out tr)) continue;
                                VrPane tp = Add("Title_" + tip.name + "_TT", Pad(tr, 8f), clip, tip);
                                if (tp != null)
                                {
                                    tp.SeeThrough = true;
                                    tp.SoftKey = true;
                                }
                            }
                            continue;
                        }
                        if (System.Array.IndexOf(TitleHudSkip, child.name) >= 0) continue;
                        Rect r;
                        if (!child.gameObject.activeInHierarchy || !MeshRect(child, clip, out r)) continue;
                        // The logo and the corner buttons float with nothing behind them: the
                        // black they are drawn over is see-through, softly at the text's edges.
                        VrPane t = Add("Title_" + child.name, Pad(r, Margin(child.name)), clip, child);
                        if (IsModal(child.name)) ModalOpen = true;
                        // Windows (options, the mod's own) are menus with a background like any
                        // other: see-through, their text floated over the planets unreadably.
                        bool window = child.name == "OptionsMenu" || child.name == VrUpdatePanel.Name;
                        if (t != null && !window)
                        {
                            t.SeeThrough = true;
                            t.SoftKey = true;
                        }
                    }
                }
            }

            VrProf.Mark("d.title");
            // GameObject.Find only finds active objects, so a scan finds the menus that are open.
            if (Time.unscaledTime >= nextRootScan)
            {
                nextRootScan = Time.unscaledTime + 0.25f;
                for (int i = 0; i < RootMenus.Length; i++)
                {
                    GameObject g = GameObject.Find(RootMenus[i]);
                    rootMenus[i] = g != null && g.transform.parent == null ? g : null;
                }
            }
            for (int i = 0; i < rootMenus.Length; i++)
            {
                GameObject g = rootMenus[i];
                Rect r;
                if (g != null && g.activeInHierarchy && MeshRect(g.transform, clip, out r))
                {
                    Add(RootMenus[i], Pad(r, Margin(RootMenus[i])), clip, g.transform);
                    if (IsModal(RootMenus[i])) ModalOpen = true;
                }
            }

            VrProf.Mark("d.roots");
            Rect mapper;
            if (MapperRect(out mapper)) Add("BlockMapper", mapper, clip, mapperRoot);

            if (Time.unscaledTime >= nextCanvasScan)
            {
                nextCanvasScan = Time.unscaledTime + 0.5f;
                canvases = Object.FindObjectsOfType<Canvas>();
            }
            VrProf.Mark("d.mapper");
            foreach (Canvas canvas in canvases)
            {
                if (canvas == null || !canvas.isRootCanvas || !canvas.enabled || !canvas.gameObject.activeInHierarchy) continue;
                // The credits are one window: a header, the scrolling names under a mask and a
                // footer, each a child of the canvas. Apart they were three bars in the headset.
                if (canvas.GetComponentInChildren<CreditsNewController>() != null)
                {
                    Bounds2 all = new Bounds2();
                    for (int ci4 = 0; ci4 < canvas.transform.childCount; ci4++)
                    {
                        Transform child = canvas.transform.GetChild(ci4);
                        Rect cr;
                        if (!child.gameObject.activeInHierarchy || !UiRect(canvas, child, clip, out cr)) continue;
                        all.Add(new Vector2(cr.xMin, cr.yMin));
                        all.Add(new Vector2(cr.xMax, cr.yMax));
                    }
                    Rect credits;
                    if (all.ToRect(out credits)) Add(CreditsPane, credits, clip);
                    continue;
                }
                for (int ci5 = 0; ci5 < canvas.transform.childCount; ci5++)
                {
                    Transform child = canvas.transform.GetChild(ci5);
                    Rect r;
                    string name = canvas.name + "_" + child.name;
                    if (DuplicateTabs(name) || !child.gameObject.activeInHierarchy || !UiRect(canvas, child, clip, out r)) continue;
                    Add(name, r, clip);
                    if (IsModal(name)) ModalOpen = true;
                }
            }
            return panes;
        }

        /// <summary>
        /// Union of a hierarchy's renderers on screen, window pixels, top-left origin. Renderers
        /// covering most of `clip` are backdrops and left out: the options window sits on a
        /// full-screen blur and click-catcher, which would make the whole thing one screen-sized
        /// "menu" (and those are dropped as invisible overlays).
        /// </summary>
        public static bool InTooltip(Transform t, Transform root)
        {
            if (root != null && VrName.Of(root) == "DestroyConfirm") return false;   // its text is named TooltipText
            for (; t != null && t != root; t = t.parent)
                if (VrName.Of(t).Contains("Tooltip") && t.GetComponent<Collider>() == null) return true;   // not "TooltipButton"
            return false;
        }

        static readonly System.Reflection.FieldInfo restScale = typeof(ScaleOnMouseOver).GetField("startScale",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        // Buttons grown by ScaleOnMouseOver this measure: the grown transform and rest / now.
        static readonly List<Transform> grown = new List<Transform>();
        static readonly List<float> shrinkBy = new List<float>();
        // MeshRect's lists, kept: arrays made for every menu each frame were garbage.
        static readonly List<ScaleOnMouseOver> scalers = new List<ScaleOnMouseOver>();
        static readonly List<Renderer> measured = new List<Renderer>();

        public static bool MeshRect(Transform root, Rect clip, out Rect rect)
        {
            // Measured at rest: Besiege's ScaleOnMouseOver grows a button under the mouse (by
            // 1.4 the title's cog), and the menu grew and shrank in the headset with it. The
            // hovered button rises on its own (VrFanUi.FindMenuHover), so nothing is cut off.
            // Its drawn bounds are shrunk back about its pivot; the transforms are not touched
            // (scaling them back and forth here crashed the player during a level load).
            grown.Clear();
            shrinkBy.Clear();
            if (restScale != null)
            {
                root.GetComponentsInChildren<ScaleOnMouseOver>(false, scalers);
                foreach (ScaleOnMouseOver s in scalers)
                {
                    if (s.objToScale == null) continue;
                    Vector3 rest = (Vector3)restScale.GetValue(s);
                    float now = Mathf.Abs(s.objToScale.localScale.x);
                    if (rest == Vector3.zero || now < 1e-6f || Mathf.Abs(Mathf.Abs(rest.x) - now) < 1e-4f) continue;
                    grown.Add(s.objToScale);
                    shrinkBy.Add(Mathf.Abs(rest.x) / now);
                }
            }
            bool any = MeasureMeshes(root, clip, out rect);
            grown.Clear();
            shrinkBy.Clear();
            return any;
        }

        // The point as it would be with every grown button above `t` back at rest.
        static Vector3 AtRest(Transform t, Vector3 p)
        {
            for (int i = 0; i < grown.Count; i++)
                if (t == grown[i] || t.IsChildOf(grown[i]))
                {
                    Vector3 pivot = grown[i].position;
                    p = pivot + (p - pivot) * shrinkBy[i];
                }
            return p;
        }

        static bool MeasureMeshes(Transform root, Rect clip, out Rect rect)
        {
            // Only what was drawn last frame: the HUD keeps whole off-screen strips (the
            // block bar's every block, ZONE COMPLETE's banner) that would stretch a
            // menu across the screen and beyond.
            Bounds2 box = new Bounds2();
            float backdrop = clip.width * clip.height * BackdropShare;
            // Scrolled lists draw through a stencil mask (the mod list's rows): whatever draws
            // with a stencil shader shows only inside the masks, so it counts only there.
            // Counted whole, the rows scrolled out of the list grew the menu as it scrolled.
            root.GetComponentsInChildren<Renderer>(false, measured);
            List<Renderer> all = measured;
            Bounds2 masks = new Bounds2();
            foreach (Renderer r in all)
                if (r.enabled && r.sharedMaterial != null && VrName.Of(r.sharedMaterial.shader).Contains("Stencil/Mask"))
                {
                    Bounds2 m = new Bounds2();
                    AddRenderer(r, ref m);
                    masks.Merge(m);
                }
            foreach (Renderer r in all)
            {
                // Not Renderer.isVisible: the interface renders only into a texture, every other
                // frame, so it is "not visible" half the time. Off-screen parts are clipped instead.
                // A tip is not the menu: it rises in front of it on its own (VrFanUi.FindRaised).
                // Counted in, the level editor's list grew sideways whenever a tip showed.
                if (!r.enabled || Transparent(r) || InTooltip(r.transform, root)) continue;
                // The level's opening title stamps dust (a particle system 14 m in front of it):
                // counted in, its card stood three times the height of its text.
                if (r is ParticleSystemRenderer && VrName.Of(root) == "LevelTitle") continue;
                Bounds2 one = new Bounds2();
                AddRenderer(r, ref one);
                if (one.Area(clip) >= backdrop) continue;
                if (r.sharedMaterial != null && VrName.Of(r.sharedMaterial.shader).Contains("Stencil")) one.Clip(masks);
                // An empty text mesh (LevelTitle's r_title_3 with no text) is a point far off the
                // screen; clipped, it stretched the title's rectangle to the top of the screen.
                Rect area;
                if (!one.ToRect(out area) || area.width < 0.5f || area.height < 0.5f) continue;
                box.Merge(one);
            }
            return box.ToRect(out rect);
        }

        // A toolbar the fan arranges in the game (VrFanUi) goes to the plugin whole: one menu,
        // already laid out, not a group of buttons to lay out again.
        /// <summary>
        /// A window to read and click, which the plugin floats in front of the player: the pause
        /// menu, options, the mod list, the block and key mappers. In the window the fanned bars
        /// overlap them, and the bars' colliders, nearer the camera, took their clicks.
        /// </summary>
        public static bool IsWindow(string name)
        {
            // Snap_left: the level editor's window; Settings: the settings fold-out, a window in VR.
            return name == "RETURN_TO_MENU" || name == "OptionsMenu" || name == "Mod List" || name == "DestroyConfirm" ||
                   name == ClearLevel || name == "CLEAR_LEVEL_WARNING" || name == FileBrowser ||
                   name == "LEVEL SETTINGS" || name == "LEVEL_SETTINGS" ||
                   name == VrLinkNotice.Pane ||
                   name.StartsWith("BlockMapper") || name == "KeyMapper" || name == "Snap_left" || name == "Settings" ||
                   IsAchievements(name);   // the achievements, from the title or the Home menu
        }

        static bool IsFanMenu(string name)
        {
            foreach (string m in VrSettings.FanMenus.Split(','))
                if (m.Trim() == name) return true;
            return false;
        }

        static bool IsButtonMenu(string name)
        {
            foreach (string m in VrSettings.ButtonMenus.Split(','))
                if (m.Trim() == name) return true;
            return false;
        }

        /// <summary>
        /// One pane per button of a menu (VrSettings.ButtonMenus): every transform with an enabled
        /// collider and a Besiege button behaviour, nested ones included, measured by its collider.
        /// </summary>
        static void AddButtons(Transform menu, Rect clip)
        {
            found.Clear();
            List<Transform> buttons;
            float due;
            if (!buttonLists.TryGetValue(menu, out buttons))
            {
                buttons = new List<Transform>();
                buttonLists[menu] = buttons;
            }
            if (!buttonScanAt.TryGetValue(menu, out due) || Time.unscaledTime >= due)
            {
                buttons.Clear();
                Collect(menu, buttons);
                buttonScanAt[menu] = Time.unscaledTime + ButtonScan;
            }
            foreach (Transform b in buttons)
            {
                if (b == null || !b.gameObject.activeInHierarchy) continue;   // gone or hidden since the scan
                Rect r, drawn;
                // The clickable area, not everything the button draws: a tooltip or popup under it
                // grew the drawn rectangle on hover, and the button with it.
                if (!ColliderRect(b, out r) || !MeshRect(b, clip, out drawn)) continue;   // draws nothing
                VrPane pane = Add(ButtonName(menu, b), r, clip, b);
                if (pane == null) continue;
                pane.Menu = menu;
                found.Add(pane);
            }
            if (found.Count == 0) return;
            string group = Sanitize(menu.name, 40);
            found.Sort(ReadingOrder);
            for (int i = 0; i < found.Count; i++)
            {
                found[i].Group = group;
                found[i].Order = i;
            }
        }

        // Every button, nested ones too: the block bar's blocks sit inside their category's tab,
        // and stopping at the outermost button hid them all.
        static void Collect(Transform t, List<Transform> buttons)
        {
            for (int ci7 = 0; ci7 < t.childCount; ci7++)
            {
                Transform child = t.GetChild(ci7);
                if (!child.gameObject.activeSelf) continue;
                if (IsButton(child)) buttons.Add(child);
                Collect(child, buttons);
            }
        }

        /// <summary>A button's collider, projected through the camera that draws its layer.</summary>
        public static bool ColliderRect(Transform t, out Rect rect)
        {
            rect = new Rect();
            Collider c = ButtonCollider(t);
            Camera camera = CameraFor(t.gameObject.layer);
            if (c == null || camera == null) return false;
            Bounds b = c.bounds;
            if (b.size.sqrMagnitude <= 0f) return false;
            Bounds2 box = new Bounds2();
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x,
                                             (i & 2) == 0 ? b.min.y : b.max.y,
                                             (i & 4) == 0 ? b.min.z : b.max.z);
                Vector3 sp = camera.WorldToScreenPoint(corner);
                box.Add(new Vector2(sp.x, sp.y));
            }
            return box.ToRect(out rect);
        }

        /// <summary>
        /// An enabled collider and a MonoBehaviour that is a Besiege button: a type whose name
        /// contains "Button", or one derived from ClickBehaviour. Names only: the types live in
        /// a namespace the loader blacklists.
        /// </summary>
        /// <summary>
        /// A button's collider: its own, or else one on a direct child. The top bar's tools keep
        /// theirs on a child called BG, so requiring it on the button itself found none of them.
        /// </summary>
        public static Collider ButtonCollider(Transform t)
        {
            Collider c = t.GetComponent<Collider>();
            if (c != null && c.enabled) return c;
            for (int ci8 = 0; ci8 < t.childCount; ci8++)
            {
                Transform child = t.GetChild(ci8);
                if (!child.gameObject.activeSelf) continue;
                c = child.GetComponent<Collider>();
                if (c != null && c.enabled) return c;
            }
            return null;
        }

        public static bool IsButton(Transform t)
        {
            if (ButtonCollider(t) == null) return false;
            return HasButtonBehaviour(t);
        }

        // Whether an object carries a Besiege button behaviour, by instance: the walk over its
        // behaviours' type names cost the fanned bars about a millisecond a frame.
        static readonly Dictionary<int, bool> buttonBehaviour = new Dictionary<int, bool>();

        static bool HasButtonBehaviour(Transform t)
        {
            int id = t.GetInstanceID();
            bool known;
            if (buttonBehaviour.TryGetValue(id, out known)) return known;
            if (buttonBehaviour.Count > 50000) buttonBehaviour.Clear();
            known = FindButtonBehaviour(t);
            buttonBehaviour[id] = known;
            return known;
        }

        static bool FindButtonBehaviour(Transform t)
        {
            t.GetComponents<MonoBehaviour>(behaviours);
            foreach (MonoBehaviour b in behaviours)
            {
                if (b == null) continue;
                for (System.Type type = b.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                {
                    // Type.Name is blacklisted (MemberInfo); ToString() is the full name, namespace included.
                    string full = type.ToString();
                    if (full.Contains("Button") || full.EndsWith("ClickBehaviour")) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Menu_path/to/button, at most 36 characters: a longer one keeps its start and ends in a
        /// hash of the whole path, so deep buttons stay apart. Two buttons with the same path
        /// (siblings of one name) are told apart by Add, in hierarchy order, which is stable.
        /// </summary>
        static string ButtonName(Transform menu, Transform button)
        {
            string path = button.name;
            for (Transform t = button.parent; t != null && t != menu; t = t.parent) path = t.name + "/" + path;
            string full = Sanitize(menu.name + "_" + path, int.MaxValue);
            if (full.Length <= 36) return full;
            uint h = 2166136261u;
            foreach (char ch in menu.name + "_" + path) h = (h ^ ch) * 16777619u;
            return full.Substring(0, 29) + "_" + (h & 0xFFFFFFu).ToString("x6");
        }

        static int ReadingOrder(VrPane a, VrPane b)
        {
            float ax = Mathf.Round(a.Rect.x / 8f), bx = Mathf.Round(b.Rect.x / 8f);
            if (ax != bx) return ax.CompareTo(bx);
            int c = a.Rect.y.CompareTo(b.Rect.y);
            return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
        }

        static Transform MapperRoot(GameObject hud)
        {
            if (hud == null || !BlockMapper.IsOpen || BlockMapper.CurrentInstance == null) return null;
            for (Transform t = BlockMapper.CurrentInstance.transform; t != null; t = t.parent)
                if (t.parent == hud.transform) return t;
            return null;
        }

        static bool MapperRect(out Rect rect)
        {
            rect = new Rect();
            if (!BlockMapper.IsOpen) return false;
            BlockMapper mapper = BlockMapper.CurrentInstance;
            if (mapper == null) return false;
            // The window is the tallest renderer named Background (docking note 05).
            Renderer best = null;
            float tallest = 0f;
            foreach (Renderer r in mapper.GetComponentsInChildren<Renderer>(false))
            {
                if (r.name != "Background" || !r.enabled) continue;
                if (r.bounds.size.y > tallest)
                {
                    best = r;
                    tallest = r.bounds.size.y;
                }
            }
            if (best == null) return false;
            Bounds2 box = new Bounds2();
            AddRenderer(best, ref box);
            return box.ToRect(out rect);
        }

        /// <summary>
        /// Faded out: HUD pieces that are "shown" but invisible (ZONE COMPLETE sits there
        /// all the time) keep their renderers and fade the material's colour instead.
        /// </summary>
        public static bool Transparent(Renderer r)
        {
            Material m = r.sharedMaterial;
            if (m == null) return false;
            if (colorId == 0)
            {
                colorId = Shader.PropertyToID("_Color");
                tintId = Shader.PropertyToID("_TintColor");
            }
            if (m.HasProperty(colorId) && m.GetColor(colorId).a < 0.02f) return true;
            if (m.HasProperty(tintId) && m.GetColor(tintId).a < 0.02f) return true;
            return false;
        }
        static int colorId, tintId;

        /// <summary>A uGUI graphic hidden by a faded CanvasGroup above it.</summary>
        static bool FadedOut(Graphic g)
        {
            foreach (CanvasGroup group in g.GetComponentsInParent<CanvasGroup>())
            {
                if (group.alpha < 0.02f) return true;
                if (group.ignoreParentGroups) break;
            }
            return false;
        }

        static bool UiRect(Canvas canvas, Transform root, Rect clip, out Rect rect)
        {
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Bounds2 box = new Bounds2();
            foreach (Graphic g in root.GetComponentsInChildren<Graphic>(false))
            {
                // CrossFadeAlpha fades the CanvasRenderer, not the colour: GenericUIPopup (the
                // notices that slide in at the top) sat faded out as an empty dark bar.
                if (!g.enabled || g.color.a < 0.02f || g.canvasRenderer.GetAlpha() < 0.02f || FadedOut(g)) continue;
                g.rectTransform.GetWorldCorners(corners);
                // A backdrop over most of the screen (the achievements list's blue) is no part of
                // the window: with it, the window measured as the screen and was dropped.
                Bounds2 one = new Bounds2();
                for (int i = 0; i < 4; i++) one.Add(RectTransformUtility.WorldToScreenPoint(camera, corners[i]));
                Rect gr;
                if (one.ToRect(out gr) && gr.width * gr.height > 0.6f * clip.width * clip.height) continue;
                // A scrolled list's rows run past its viewport, masked: only what shows counts,
                // or the achievements list measured with empty bands above and below it.
                Transform up = g.transform.parent;
                for (; up != null && up != root.parent; up = up.parent)
                {
                    UnityEngine.UI.Mask mask = up.GetComponent<UnityEngine.UI.Mask>();
                    if ((mask != null && mask.enabled) || up.GetComponent<UnityEngine.UI.RectMask2D>() != null)
                    {
                        ((RectTransform)up).GetWorldCorners(corners);
                        Bounds2 m = new Bounds2();
                        for (int i = 0; i < 4; i++) m.Add(RectTransformUtility.WorldToScreenPoint(camera, corners[i]));
                        one.Clip(m);
                    }
                }
                box.AddBounds(one);
            }
            return box.ToRect(out rect);
        }

        static void AddRenderer(Renderer r, ref Bounds2 box)
        {
            Camera camera = CameraFor(r.gameObject.layer);
            if (camera == null) return;
            Bounds b = r.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x,
                                             (i & 2) == 0 ? b.min.y : b.max.y,
                                             (i & 4) == 0 ? b.min.z : b.max.z);
                if (grown.Count > 0) corner = AtRest(r.transform, corner);
                Vector3 s = camera.WorldToScreenPoint(corner);
                box.Add(new Vector2(s.x, s.y));
            }
        }

        /// <summary>The topmost camera drawing a layer: the interface is drawn last.</summary>
        public static Camera CameraFor(int layer)
        {
            Camera best = null;
            foreach (Camera c in Camera.allCameras)
            {
                if ((c.cullingMask & (1 << layer)) == 0 || VrRig.IsOwnCamera(c)) continue;
                if (c.pixelRect.width < 1f || c.pixelRect.height < 1f) continue;
                if (best == null || c.depth > best.depth) best = c;
            }
            return best;
        }

        /// <summary>The win screen's pane, held in front of the eyes by the plugin.</summary>
        public const string WinPane = "WinScreen";

        /// <summary>Besiege's win screen is up this frame (the level won, or lost in multiplayer).</summary>
        public static bool WinShowing;
        static bool winLogged;
        static WinScreen winScreen;
        static float nextWinLookup;
        static int winScene = -1;

        /// <summary>The credits scene's window (one pane, placed in front by the plugin).</summary>
        public const string CreditsPane = "Credits";

        static VrPane Add(string name, Rect r, Rect clip, Transform root = null)
        {
            float xMin = Mathf.Max(r.xMin, clip.xMin), yMin = Mathf.Max(r.yMin, clip.yMin);
            float xMax = Mathf.Min(r.xMax, clip.xMax), yMax = Mathf.Min(r.yMax, clip.yMax);
            if (xMax - xMin < MinSize || yMax - yMin < MinSize) return null;
            // Whole-screen "menus" are overlays Besiege keeps shown but invisible (ZONE COMPLETE);
            // one would shrink every real menu to fit it in.
            if (name != "GameView" && name != CreditsPane && name != WinPane && (xMax - xMin) * (yMax - yMin) >= clip.width * clip.height * 0.9f) return null;

            string id = Sanitize(name);
            string unique = id;
            for (int k = 2; names.Contains(unique); k++) unique = id + "_" + k;
            names.Add(unique);

            VrPane pane = new VrPane();
            pane.Name = unique;
            pane.Rect = new Rect(Mathf.Floor(xMin), Mathf.Floor(yMin), Mathf.Ceil(xMax - xMin), Mathf.Ceil(yMax - yMin));
            // Every menu starts pinned in space, the toolbars too: fixed in the room they stay put
            // as the head moves, which was easier to use than bars following the view. Alt+P
            // still pins one to the view.
            pane.ViewPinned = false;
            pane.Root = root;
            panes.Add(pane);
            return pane;
        }

        static string Sanitize(string name)
        {
            return Sanitize(name, 40);
        }

        static string Sanitize(string name, int limit)
        {
            StringBuilder sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
                sb.Append(ok ? c : '_');
                if (sb.Length >= limit) break;
            }
            return sb.Length > 0 ? sb.ToString() : "Pane";
        }

        /// <summary>Screen-space min/max in Unity's bottom-left pixels.</summary>
        struct Bounds2
        {
            bool any;
            float xMin, yMin, xMax, yMax;

            public void Add(Vector2 p)
            {
                if (!any)
                {
                    xMin = xMax = p.x;
                    yMin = yMax = p.y;
                    any = true;
                    return;
                }
                xMin = Mathf.Min(xMin, p.x);
                xMax = Mathf.Max(xMax, p.x);
                yMin = Mathf.Min(yMin, p.y);
                yMax = Mathf.Max(yMax, p.y);
            }

            public void AddBounds(Bounds2 other)
            {
                if (!other.any) return;
                Add(new Vector2(other.xMin, other.yMin));
                Add(new Vector2(other.xMax, other.yMax));
            }

            /// <summary>Only what lies inside `other` too (a stencil mask's area); nothing if apart.</summary>
            public void Clip(Bounds2 other)
            {
                if (!any || !other.any) return;
                xMin = Mathf.Max(xMin, other.xMin);
                yMin = Mathf.Max(yMin, other.yMin);
                xMax = Mathf.Min(xMax, other.xMax);
                yMax = Mathf.Min(yMax, other.yMax);
                if (xMin >= xMax || yMin >= yMax) any = false;
            }

            public void Merge(Bounds2 other)
            {
                if (!other.any) return;
                Add(new Vector2(other.xMin, other.yMin));
                Add(new Vector2(other.xMax, other.yMax));
            }

            /// <summary>Area inside `clip` (window pixels; clip's y is top-left, but only sizes matter
            /// here and clip spans the window).</summary>
            public float Area(Rect clip)
            {
                if (!any) return 0f;
                Rect r;
                ToRect(out r);
                float w = Mathf.Min(r.xMax, clip.xMax) - Mathf.Max(r.xMin, clip.xMin);
                float h = Mathf.Min(r.yMax, clip.yMax) - Mathf.Max(r.yMin, clip.yMin);
                return w > 0f && h > 0f ? w * h : 0f;
            }

            public bool ToRect(out Rect rect)
            {
                rect = any ? new Rect(xMin, Screen.height - yMax, xMax - xMin, yMax - yMin) : new Rect();
                return any;
            }
        }
    }

    /// <summary>
    /// Object names, kept. Unity's `name` makes a new string from native memory on every call, and
    /// the fan and the menu search read hundreds a frame: that garbage set off a collection, a
    /// 10-15 ms pause, more than once a second (docs/STUTTER.md). Kept per instance; all forgotten
    /// every few seconds and in each new scene, so a renamed object is seen again soon.
    /// </summary>
    public static class VrName
    {
        static readonly System.Collections.Generic.Dictionary<int, string> names = new System.Collections.Generic.Dictionary<int, string>();
        static readonly System.Collections.Generic.Dictionary<int, bool> foldOuts = new System.Collections.Generic.Dictionary<int, bool>();
        static float forgetAt;
        static int scene = -1;

        public static string Of(Object o)
        {
            Forget();
            int id = o.GetInstanceID();
            string n;
            if (!names.TryGetValue(id, out n))
            {
                n = o.name;
                names[id] = n;
            }
            return n;
        }

        /// <summary>Whether the name has "fold out" in it, any case.</summary>
        public static bool FoldOut(Object o)
        {
            Forget();
            int id = o.GetInstanceID();
            bool f;
            if (!foldOuts.TryGetValue(id, out f))
            {
                f = o.name.ToLower().Contains("fold out");
                foldOuts[id] = f;
            }
            return f;
        }

        static void Forget()
        {
            float now = Time.unscaledTime;
            if (now < forgetAt && Application.loadedLevel == scene) return;
            names.Clear();
            foldOuts.Clear();
            forgetAt = now + 4f;
            scene = Application.loadedLevel;
        }
    }
}
