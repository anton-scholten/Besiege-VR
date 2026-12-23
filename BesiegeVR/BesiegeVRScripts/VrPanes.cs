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
        public bool Linear;      // with SeeThrough: alpha is the brightness, white at a quarter is a quarter opaque (the value ruler)
        public bool SeeThrough;  // drawn over black, black see-through in VR (the fanned bars, raised parts)
        public bool Big;         // a popup the plugin shows twice as large again (the Paint tool's skin list)
        public bool Solid;       // with SeeThrough: opaque all over but at its corners (the skin lists: a black skin showed the world through)
        public bool OwnPicture;  // drawn alone into a picture of its own (VrRig.RenderRaised)
        public int EyeOnly;      // 1 left, 2 right: one eye's half of the hovered item's model (VrPreview)
        public Vector2 Anchor = new Vector2(-1f, -1f);   // a popup: where the plugin grows it from (VrFanUi.Raised.Anchor)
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
        // The title's logo, and what Besiege keeps inside it that is no part of it: the store
        // banner (OpenSteamStore, its art switched by which is advertised) and the window that
        // announces it once (AnnouncementWindow), both since 2026-12.
        const string TitleLogo = "TITLE BIT";
        public const string TitleBanner = "DLC WISHLIST", TitleAnnounce = "TB Announce Window";

        // Reports the banner and the announcement as menus of their own and leaves them out of
        // the logo's measure (skipMore, cleared by the caller).
        static void AddLogoParts(Transform logo, Rect clip)
        {
            skipMore.Clear();
            Transform banner = logo.Find(TitleBanner), announce = logo.Find(TitleAnnounce);
            Rect r;
            if (announce != null && announce.gameObject.activeInHierarchy && MeshRect(announce, clip, out r))
            {
                Add("Title_" + TitleAnnounce, r, clip, announce);
                ModalOpen = true;
            }
            if (banner != null && banner.gameObject.activeInHierarchy && MeshRect(banner, clip, out r))
            {
                VrPane b = Add("Title_" + TitleBanner, Pad(r, 4f), clip, banner);
                if (b != null)
                {
                    b.SeeThrough = true;
                    b.SoftKey = true;
                }
            }
            if (banner != null) skipMore.Add(banner);
            if (announce != null) skipMore.Add(announce);
        }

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
            // The mod list's own card is its window: with room round it, a border of the
            // translucent floor stood round the card.
            if (name == "Mod List") return 0f;
            // The destroy and clear-level questions are measured with their own dark card, which is
            // their window: with room round it they showed a ring of the translucent floor about the
            // card, a card in a card, unlike the other important windows.
            if (name == "DestroyConfirm" || name == ClearLevel) return 0f;
            if (name == "LEVEL SETTINGS") return 48f;
            if (name == FileBrowser) return 40f;
            // Its list and tabs ran to the pane's edges.
            if (name == Multiverse) return 48f;
            // Its own dark card is its window (as the mod list's): with room round it, a second edge.
            if (name == ModMismatch) return 0f;
            if (name == MultiversePopup) return 32f;
            // Measured by their panels and container only: the room holds their tips, which Besiege
            // puts beside their buttons, past the edges.
            if (name == ServerMenu) return 48f;
            // The small multiplayer menu (server health and settings, invite, chat) in a level: its
            // icons ran to its edges.
            if (name == "AlignBottomRight") return 20f;
            if (name == SkinPackWindow || name == "SKIN_PACK_WINDOW") return 48f;
            return 0f;
        }

        /// <summary>The "important" windows: the Home menu, the big options (in a level or the
        /// title), the destroy-machine question. Alone in the headset, fixed in front, the world
        /// darkened behind them; the plugin's modalWindow() names the same.</summary>
        public static bool IsModal(string name)
        {
            // Pane names have underscores and the title's a "Title_" prefix: without them the title's
            // mod list and options were no windows, and their close crosses were never found.
            return name == HomeMenu || name == "OptionsMenu" || name == "Mod List" || name == "Mod_List" || name == "Title_OptionsMenu" ||
                   name == "DestroyConfirm" || name == ClearLevel ||
                   name == FileBrowser || name == "LEVEL SETTINGS" || name == SkinPackWindow || name == "SKIN_PACK_WINDOW" || IsAchievements(name) ||
                   name == Multiverse || name == ModMismatch || name == MultiversePopup || name == ServerMenu;
        }

        /// <summary>The multiverse scene's menu (browse, host, join), a uGUI canvas.</summary>
        public const string Multiverse = "Canvas_MultiverseMenu";
        /// <summary>"The server uses different mods!" with "match mods and join", over the multiverse
        /// menu when a server's mods differ (ModMismatchUI).</summary>
        public const string ModMismatch = "Canvas_Mod Mismatch Screen";
        /// <summary>Besiege's notice that slides in at the top (GenericUIPopup), on the multiverse
        /// screen: "connecting...", "connection timed out!". There it is an important window in the
        /// middle of the view; in a level it stays an ordinary menu.</summary>
        public const string MultiversePopup = "Multiverse_Notice";
        const string GenericPopup = "Canvas_GenericUIPopup";
        /// <summary>The host's server management (players, kick and ban, server settings, playlist),
        /// opened from the small multiplayer menu: an important window, like the options.</summary>
        public const string ServerMenu = "Canvas_ServerManagementMenu";
        /// <summary>The multiplayer chat, opened by the bubble on the small multiplayer menu.</summary>
        public const string ChatPane = "Canvas_ChatView";
        static readonly string[] serverParts = { "title", "(panel)" };
        static readonly string[] chatParts = { "ChatViewContainer" };
        static bool multiverseShown, popupOnMultiverse, popupSeen;
        /// <summary>The level editor's "delete the level?" question (a HUD child).</summary>
        const string ClearLevel = "CLEAR LEVEL WARNING";
        /// <summary>Load and save, machines and levels: a HUD child made when it opens.</summary>
        const string FileBrowser = "FileBrowserView";
        /// <summary>A skin pack's settings (SetupSkinPackWindow), opened by "modify pack settings"
        /// in the skins' file browser, over it: modal too, or only the browser was shown.</summary>
        const string SkinPackWindow = "SKIN PACK WINDOW";

        /// <summary>
        /// Load and save (machines and levels) as tall as two rows of saves, whatever they hold:
        /// Besiege's window ends at its last row of cards, so with one row it was short and its
        /// background stopped at the cards, and each of the four came up a different size. Its
        /// width is at least 0.9 of the screen, about the machine browser's (the level browser's
        /// measured 0.87), about its own middle; two rows measured 0.55 of it. The space below
        /// the cards is the translucent floor every menu gets.
        /// </summary>
        static readonly List<Bounds2> depthMasks = new List<Bounds2>();
        // BESIEGEVR_TRACE_RECT=<menu>: every renderer counted into that menu's rectangle, every 120 frames.
        static readonly string traceRect = System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_RECT");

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
        /// of the screen; the browser shows the same tabs in its own corner. Also Besiege's own box
        /// selection rectangle (`Canvas_SelectionBox`), which floated as a window with handles: in VR
        /// the box is VrBoxSelect's pyramid.</summary>
        static bool DuplicateTabs(string name)
        {
            return name.StartsWith("Tabs") && name.Contains("Canvas") || name == "Canvas_SelectionBox";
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
            // BESIEGEVR_TEST_WIN=<seconds>: that many seconds after the scene's start, tries to win
            // the level as Besiege does, one way every 6 s until its win screen is up (logged), the
            // last forcing Visible (layout only).
            if (win != null && testWinAt > 0f) TestWin(win);
            WinShowing = win != null && win.Visible && win.gameObject.activeInHierarchy;
            if (!WinShowing)
            {
                WinBackdrops.Clear();
                if (textScaled.Count > 0) UndoWinText();
                if (buttonTexts.Count > 0) UndoButtonText();
                if (buttonScaled.Count > 0) UndoButtons();
                WinFlagParts.Clear();
                WinFlags = null;
                if (movedParts.Count > 0) UndoCompact();
                if (positioned.Count > 0) UndoPositions();
                winButtons.Clear();
            }
            if (WinShowing)
            {
                winRoot = win.transform;
                if (!winLogged)
                {
                    winLogged = true;
                    VrLog.Info("win screen: " + VrCommands.PathOf(winRoot));
                }
                // Three panes: the trumpets and flags at each edge (FLAGS/LEFT, FLAGS/RIGHT, held to
                // the head by the plugin, each drawn alone: their own roots) and everything else as
                // one compact panel (the plugin places it once, in front of the player, then leaves
                // it in space), drawn without the flags and without Besiege's backdrop.
                Rect wr;
                Transform flags = winRoot.Find("FLAGS");
                WinFlags = flags;
                Transform flagL = flags != null ? flags.Find("LEFT") : null;
                Transform flagR = flags != null ? flags.Find("RIGHT") : null;
                winButtons.Clear();
                AddButton(win.returnToMenuGO);
                AddButton(win.nextLevelGO);
                AddButton(win.closeWinScreenGO);
                UndoCompact();   // last frame's moves off first: the texts are spread from Besiege's places
                EnlargeWinText(win);
                CompactWin(winRoot, flags, clip, win);
                TuckButtons(win, flags, clip);
                LogWin(win, flags, clip);
                // Each flag group runs from the screen's edge it stands at to the inner end of the
                // longer of the two, the same on both sides and as tall as the taller: the right
                // group's own measure ended short of the edge, and the pair now mirror each other.
                Rect rl = new Rect(), rr2 = new Rect();
                bool hl = flagL != null && flagL.gameObject.activeInHierarchy && MeasureTrumpets(flagL, clip, out rl);
                bool hr = flagR != null && flagR.gameObject.activeInHierarchy && MeasureTrumpets(flagR, clip, out rr2);
                if (hl || hr)
                {
                    float span = Mathf.Max(hl ? rl.xMax - clip.xMin : 0f, hr ? clip.xMax - rr2.xMin : 0f) + 8f;
                    float top = Mathf.Min(hl ? rl.yMin : 1e9f, hr ? rr2.yMin : 1e9f) - 8f;
                    float bottom = Mathf.Max(hl ? rl.yMax : -1e9f, hr ? rr2.yMax : -1e9f) + 8f;
                    if (hl)
                    {
                        VrPane fl = Add(WinFlagLeft, new Rect(clip.xMin, top, span, bottom - top), clip, flagL);
                        if (fl != null) { fl.SeeThrough = true; fl.SoftKey = true; }
                    }
                    if (hr)
                    {
                        VrPane fr = Add(WinFlagRight, new Rect(clip.xMax - span, top, span, bottom - top), clip, flagR);
                        if (fr != null) { fr.SeeThrough = true; fr.SoftKey = true; }
                    }
                }
                measureSkip = flags;
                WinBackdrops.Clear();
                collectBackdrops = WinBackdrops;
                // Without the buttons: joined below at rest, so the hovered one, drawn larger, does
                // not widen the panel (it moved and changed size on hover).
                skipMore.Clear();
                skipMore.AddRange(winButtons);
                bool panel = MeshRect(winRoot, clip, out wr);
                skipMore.Clear();
                collectBackdrops = null;
                measureSkip = null;
                // The buttons hang elsewhere in the scene than the win screen's root: the panel is
                // the content and the buttons together.
                if (panel && winGroupValid) wr = UnionRect(wr, winGroup);
                if (panel)
                {
                    VrPane wp = Add(WinPane, Pad(wr, WinBorder), clip, winRoot);
                    // Logged when it changes: it must hold still while the pointer crosses it.
                    if (wp != null && (wp.Rect != lastWinRect || winHover != lastWinHover))
                    {
                        lastWinRect = wp.Rect;
                        lastWinHover = winHover;
                        VrLog.Info("win panel rect " + wp.Rect + ", button hovered " + winHover + ", mouse " + Input.mousePosition);
                    }
                }
                // What the panel's render hides besides the other menus: everything under FLAGS
                // (drawn at the view's edges only, even while their panes are not reported) and the
                // banners beside "SUCCESS!" and the dark bars, whatever their fade.
                WinFlagParts.Clear();
                if (flags != null) flags.GetComponentsInChildren<Renderer>(false, WinFlagParts);
                winRoot.GetComponentsInChildren<Renderer>(false, measured);
                foreach (Renderer r in measured)
                    if (IsWinBackdropPart(r) && !WinBackdrops.Contains(r)) WinBackdrops.Add(r);
            }

            VrProf.Mark("d.win");
            GameObject hud = GameObject.Find("HUD");
            // The block mapper's window is measured on its own (MapperRect); its HUD child, measured
            // whole, came out as a second, half-screen pane beside it.
            Transform mapperRoot = MapperRoot(hud);
            if (hud != null)
            {
                // A skin pack's settings open over the skins' file browser: then only they are shown
                // (the browser cannot be used meanwhile, and drawn see-through over it, the two mixed).
                bool packSettings = false;
                for (int ci0 = 0; ci0 < hud.transform.childCount && !packSettings; ci0++)
                {
                    Transform c0 = hud.transform.GetChild(ci0);
                    string n0 = VrName.Of(c0);
                    packSettings = c0.gameObject.activeInHierarchy && (n0 == SkinPackWindow || n0 == "SKIN_PACK_WINDOW");
                }
                for (int ci1 = 0; ci1 < hud.transform.childCount; ci1++)
                {
                    Transform child = hud.transform.GetChild(ci1);
                    if (!child.gameObject.activeInHierarchy || child == mapperRoot) continue;
                    if (packSettings && VrName.Of(child) == FileBrowser) continue;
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
                    else if (name == IntersectName)
                    {
                        // Besiege's "intersection" warning: put at the pointer, the bottom of the window
                        // cut it to a strip. The plugin holds it in the view (as the time dial); here it
                        // is centred in the window and measured without its arrow, which points at the
                        // block from the side: counted in, the card's left margin was twice the right.
                        CentreWarning(child);
                        if (WarningRect(child, out r)) Add(name, r, clip, child);
                        else
                        {
                            measureSkip = child.Find("VIS/Arrow");
                            bool got = MeshRect(child, clip, out r);
                            measureSkip = null;
                            if (got) Add(name, r, clip, child);
                        }
                    }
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
                        if (!child.gameObject.activeInHierarchy) continue;
                        // The logo holds the store banner (bottom left on the screen) and the window
                        // announcing it, which open on their own: each is a menu of its own (drawn
                        // apart, the logo without them and they without the logo). Measured in, the
                        // logo's picture took in the banner, 1600 pixels wide.
                        bool logo = child.name == TitleLogo;
                        if (logo) AddLogoParts(child, clip);
                        bool any = MeshRect(child, clip, out r);
                        skipMore.Clear();
                        if (!any) continue;
                        // The logo and the corner buttons float with nothing behind them: the
                        // black they are drawn over is see-through, softly at the text's edges.
                        // The Broken Beyond's name is "KingdomName (1)" (an inactive "KingdomName" beside
                        // it): the plugin places the isle's name by that one name.
                        string paneName = child.name.StartsWith("KingdomName") ? "Title_KingdomName" : "Title_" + child.name;
                        VrPane t = Add(paneName, Pad(r, Margin(paneName)), clip, child);
                        if (IsModal(child.name)) ModalOpen = true;
                        // Windows (options, the mod's own) are menus with a background like any
                        // other: see-through, their text floated over the planets unreadably.
                        bool window = child.name == "OptionsMenu" || child.name == VrUpdatePanel.Name;
                        // The VR keyboard: see-through as in a level (VrRig), keyed hard, with handles.
                        if (t != null && child.name == VrKeyboard.Name) t.SeeThrough = true;
                        else if (t != null && !window)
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
            HideUnderMismatch();
            bool multiverseNow = false, popupNow = false;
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
                    if (name == Multiverse && child.gameObject.activeInHierarchy) { TuckBack(child); multiverseNow = true; }
                    if (name == GenericPopup && multiverseShown && child.gameObject.activeInHierarchy)
                        name = MultiversePopup;
                    // Under the mods question the multiverse menu is not shown: it showed through it.
                    if (name == Multiverse && (mismatchUp || popupOnMultiverse)) continue;
                    if (DuplicateTabs(name) || !child.gameObject.activeInHierarchy) continue;
                    if (name == ServerMenu) TuckClose(child);
                    if (name == ChatPane) TuckChat(child);
                    // Measured by their own panels: by what they draw, Besiege's grown hovered tabs and
                    // their tips (TooltipUIAuto, beside the button, past the window's edge) changed the
                    // window's size, and the plugin moved it under the pointer.
                    bool measured = name == ModMismatch ? CardRect(canvas, child, cardParts, out r)
                        : name == ServerMenu ? CardRect(canvas, child, serverParts, out r)
                        : name == ChatPane ? CardRect(canvas, child, chatParts, out r)
                        : UiRect(canvas, child, clip, out r, name == Multiverse);
                    if (!measured) continue;
                    // The notice stays active once slid away above the screen: it counts only while
                    // measured on it, or the multiverse menu stayed hidden for good.
                    if (name == MultiversePopup)
                    {
                        float seen = Mathf.Max(0f, Mathf.Min(r.yMax, clip.yMax) - Mathf.Max(r.yMin, clip.yMin));
                        if (seen < 0.6f * r.height) continue;
                        popupNow = true;
                    }
                    Add(name, Pad(r, Margin(name)), clip);
                    // The multiverse menu is its scene's own menu, as the logo is the title's: the scene
                    // stays lit behind it.
                    if (IsModal(name) && name != Multiverse) ModalOpen = true;
                }
            }
            // The multiverse menu stays seen while hidden under a question or notice (it is skipped
            // then, not gone).
            multiverseShown = multiverseNow || ((mismatchUp || popupOnMultiverse) && multiverseShown);
            popupSeen = popupNow;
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
        // Buttons whose grown size the menu keeps room for (the title's corners): their transform and
        // how much they grow.
        static readonly List<Transform> roomFor = new List<Transform>();
        static readonly List<float> roomBy = new List<float>();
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
            roomFor.Clear();
            roomBy.Clear();
            // The title's corner menus (logo, top and bottom right) are not raised on hover: their
            // grown button is drawn in the menu's own picture, and MODS, the leftmost, was cut off on
            // the left. They keep room for every button grown.
            bool keepRoom = root.parent != null && VrName.Of(root.parent) == "HUD Cam";
            if (restScale != null)
            {
                root.GetComponentsInChildren<ScaleOnMouseOver>(false, scalers);
                foreach (ScaleOnMouseOver s in scalers)
                {
                    if (s.objToScale == null) continue;
                    if (keepRoom && s.sizeScaler > 1f)
                    {
                        roomFor.Add(s.objToScale);
                        roomBy.Add(s.sizeScaler);
                    }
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
            roomFor.Clear();
            roomBy.Clear();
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
            depthMasks.Clear();
            bool packWindow = VrName.Of(root) == SkinPackWindow;
            foreach (Renderer r in all)
                if (r.enabled && r.sharedMaterial != null && VrName.Of(r.sharedMaterial.shader).Contains("Stencil/Mask"))
                {
                    Bounds2 m = new Bounds2();
                    AddRenderer(r, ref m);
                    masks.Merge(m);
                }
                // A skin pack's settings hide their list's rows above and below it with depth masks
                // (`MaskShaderLate`, quads 874 px high): counted, the window measured the whole screen
                // high; their rows ran on below the list.
                // Only there: the level editor's object list has such masks too, and cut by them its
                // window lost its header and snap fields.
                else if (packWindow && r.enabled && r.sharedMaterial != null && VrName.Of(r.sharedMaterial.shader).StartsWith("MaskShader"))
                {
                    Bounds2 m = new Bounds2();
                    AddRenderer(r, ref m);
                    depthMasks.Add(m);
                }
            foreach (Renderer r in all)
            {
                // Not Renderer.isVisible: the interface renders only into a texture, every other
                // frame, so it is "not visible" half the time. Off-screen parts are clipped instead.
                // A tip is not the menu: it rises in front of it on its own (VrFanUi.FindRaised).
                // Counted in, the level editor's list grew sideways whenever a tip showed.
                if (!r.enabled || Transparent(r) || InTooltip(r.transform, root)) continue;
                if (measureSkip != null && r.transform.IsChildOf(measureSkip)) continue;
                if (skipMore.Count > 0 && InAny(r.transform, skipMore)) continue;
                // The level's opening title stamps dust (a particle system 14 m in front of it):
                // counted in, its card stood three times the height of its text.
                if (r is ParticleSystemRenderer && VrName.Of(root) == "LevelTitle") continue;
                Bounds2 one = new Bounds2();
                AddRenderer(r, ref one);
                if (collectBackdrops != null && IsWinBackdropPart(r))
                {
                    collectBackdrops.Add(r);
                    continue;
                }
                if (collectBackdrops != null && r is ParticleSystemRenderer) continue;   // the stamp's dust: no part of the card
                // Win screen parts Besiege keeps off the screen (the unused figures above it) are no
                // part of the card: counted in, the panel reached the screen's top, empty.
                Rect offTest;
                if (collectBackdrops != null && one.ToRect(out offTest)
                    && (offTest.yMax < clip.yMin || offTest.yMin > clip.yMax || offTest.xMax < clip.xMin || offTest.xMin > clip.xMax)) continue;
                if (one.Area(clip) >= backdrop)
                {
                    if (collectBackdrops != null) collectBackdrops.Add(r);
                    continue;
                }
                if (r.sharedMaterial != null && VrName.Of(r.sharedMaterial.shader).Contains("Stencil")) one.Clip(masks);
                if (depthMasks.Count > 0)
                {
                    if (r.sharedMaterial != null && VrName.Of(r.sharedMaterial.shader).StartsWith("MaskShader")) continue;
                    for (int dm = 0; dm < depthMasks.Count; dm++) one.Cut(depthMasks[dm]);
                }
                // An empty text mesh (LevelTitle's r_title_3 with no text) is a point far off the
                // screen; clipped, it stretched the title's rectangle to the top of the screen.
                Rect area;
                if (!one.ToRect(out area) || area.width < 0.5f || area.height < 0.5f) continue;
                if (traceRect != null && VrName.Of(root) == traceRect && Time.frameCount % 120 == 0)
                    VrLog.Info("rect trace " + traceRect + ": " + VrCommands.PathOf(r.transform) + " " + area);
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
            return name == "RETURN_TO_MENU" || name == "OptionsMenu" || name == "Mod List" || name == "Mod_List" || name == "Title_OptionsMenu" ||
                   name == "DestroyConfirm" ||
                   name == ClearLevel || name == "CLEAR_LEVEL_WARNING" || name == FileBrowser || name == SkinPackWindow || name == "SKIN_PACK_WINDOW" ||
                   name == "LEVEL SETTINGS" || name == "LEVEL_SETTINGS" ||
                   name == VrLinkNotice.Pane ||
                   name.StartsWith("BlockMapper") || name == "KeyMapper" || name == "Snap_left" || name == "Settings" ||
                   IsAchievements(name) ||   // the achievements, from the title or the Home menu
                   name == Multiverse || name == ModMismatch || name == ServerMenu || name == ChatPane ||
                   VrKeyboard.IsPane(name) && VrKeyboard.RayOn ||   // the bars' buttons under its keys, while the ray is on it
                   name == WinPane;   // over the fanned bars in the window: their colliders took its middle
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

        internal static bool HasButtonBehaviour(Transform t)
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

        static bool UiRect(Canvas canvas, Transform root, Rect clip, out Rect rect, bool skipTips = false)
        {
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Bounds2 box = new Bounds2();
            // The multiverse menu's tips (TooltipUIAuto's "Tooltip" children) are left out: refresh's
            // ran past the list, and the menu grew and moved as the pointer crossed it. Its margin
            // holds them.
            foreach (Graphic g in root.GetComponentsInChildren<Graphic>(false))
            {
                if (skipTips && UnderTip(g.transform, root)) continue;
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
            if (!box.ToRect(out rect)) return false;
            // Its sides and bottom are the panel's: Besiege grows the hovered tab (DIRECT CONNECT at
            // the right edge, ScaleOnMouseOverUIAuto), and the menu widened under the pointer.
            RectTransform panel = skipTips ? root.Find("MultiverseUINew") as RectTransform : null;
            if (panel != null)
            {
                panel.GetWorldCorners(corners);
                Bounds2 pb = new Bounds2();
                for (int i = 0; i < 4; i++) pb.Add(RectTransformUtility.WorldToScreenPoint(camera, corners[i]));
                Rect pr;
                if (pb.ToRect(out pr))
                    rect = Rect.MinMaxRect(Mathf.Max(rect.xMin, pr.xMin), rect.yMin, Mathf.Min(rect.xMax, pr.xMax), Mathf.Min(rect.yMax, pr.yMax));
            }
            return true;
        }

        // The mods question's card: its title bar, its "match mods and join" row and its list, by
        // their own rectangles. Measured by what it draws, it grew whenever Besiege grew a hovered
        // button (ScaleOnMouseOverUIAuto).
        static readonly string[] cardParts = { "Topbar", "AutoResolve", "Scroll View" };

        static bool CardRect(Canvas canvas, Transform root, string[] parts, out Rect rect)
        {
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Bounds2 box = new Bounds2();
            for (int p = 0; p < parts.Length; p++)
            {
                RectTransform part = root.Find(parts[p]) as RectTransform;
                if (part == null || !part.gameObject.activeInHierarchy) continue;
                part.GetWorldCorners(corners);
                for (int i = 0; i < 4; i++) box.Add(RectTransformUtility.WorldToScreenPoint(camera, corners[i]));
            }
            return box.ToRect(out rect);
        }

        static bool UnderTip(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
                if (VrName.Of(t).StartsWith("Tooltip", System.StringComparison.Ordinal)) return true;
            return false;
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
                for (int k = 0; k < roomFor.Count; k++)
                    if (roomFor[k] != null && (r.transform == roomFor[k] || r.transform.IsChildOf(roomFor[k])))
                    {
                        Vector3 pivot = roomFor[k].position;
                        Vector3 g = camera.WorldToScreenPoint(pivot + (corner - pivot) * roomBy[k]);
                        box.Add(new Vector2(g.x, g.y));
                    }
            }
        }

        /// <summary>The topmost camera drawing a layer: the interface is drawn last.</summary>
        public static Camera CameraFor(int layer)
        {
            Camera best = null;
            foreach (Camera c in Camera.allCameras)
            {
                if ((c.cullingMask & (1 << layer)) == 0 || VrRig.IsOwnCamera(c)) continue;
                // Not one the world pointer holds: what it draws measured inside the pointer's own
                // square (the key mapper's `3D` HUD, through 3D Hud Cam), covered it, and the
                // pointer moved, every frame, taking the measure with it.
                if (VrRig.PointerHolds(c)) continue;
                if (c.pixelRect.width < 1f || c.pixelRect.height < 1f) continue;
                if (best == null || c.depth > best.depth) best = c;
            }
            return best;
        }

        static bool InAny(Transform t, List<Transform> roots)
        {
            for (int i = 0; i < roots.Count; i++)
                if (roots[i] != null && t.IsChildOf(roots[i])) return true;
            return false;
        }

        // A trumpet or flag group, measured on its own (the panel's skip does not apply).
        static bool MeasureTrumpets(Transform t, Rect clip, out Rect r)
        {
            Transform keep = measureSkip;
            measureSkip = null;
            bool ok = MeshRect(t, clip, out r);
            measureSkip = keep;
            return ok;
        }

        static readonly List<Transform> winButtons = new List<Transform>();
        static Rect winGroup;       // the buttons, where they are drawn (top-left screen pixels)
        static bool winGroupValid;
        static float nextWinLog;

        /// <summary>A renderer of "Main menu" or "Next zone": drawn with the win panel wherever it hangs in the scene.</summary>
        public static bool IsWinButton(Renderer r)
        {
            return winButtons.Count > 0 && InAny(r.transform, winButtons);
        }

        static Rect UnionRect(Rect a, Rect b)
        {
            float xMin = Mathf.Min(a.xMin, b.xMin), yMin = Mathf.Min(a.yMin, b.yMin);
            return new Rect(xMin, yMin, Mathf.Max(a.xMax, b.xMax) - xMin, Mathf.Max(a.yMax, b.yMax) - yMin);
        }

        // Moves a transform on the screen by `dy` pixels (down is positive, as the rectangles count)
        // and `dx`, as seen by the camera that draws it. Its world move is returned.
        static Vector3 ScreenMove(Camera cam, Vector3 at, float dx, float dy)
        {
            Vector3 s = cam.WorldToScreenPoint(at);
            return cam.ScreenToWorldPoint(new Vector3(s.x + dx, s.y - dy, s.z)) - at;
        }

        /// <summary>What the panel holds, for the log: each button's state, then every part of the panel with its rectangle.</summary>
        static void LogWin(WinScreen win, Transform flags, Rect clip)
        {
            if (Time.unscaledTime < nextWinLog) return;
            nextWinLog = Time.unscaledTime + (winLogCount < 3 ? 1f : 4f);
            winLogCount++;
            System.Text.StringBuilder sb = new System.Text.StringBuilder("win panel:");
            GameObject[] gs = new GameObject[] { win.returnToMenuGO, win.nextLevelGO, win.closeWinScreenGO };
            string[] names = new string[] { "returnToMenuGO", "nextLevelGO", "closeWinScreenGO" };
            for (int i = 0; i < gs.Length; i++)
            {
                sb.Append("\n  ").Append(names[i]).Append(": ");
                if (gs[i] == null) { sb.Append("null"); continue; }
                Transform t = gs[i].transform;
                int n = 0;
                Bounds2 box = new Bounds2();
                Camera cam = null;
                foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
                    if (r.enabled) { n++; if (cam == null) cam = CameraFor(r.gameObject.layer); AddRenderer(r, ref box); }
                Rect rr;
                sb.Append(VrCommands.PathOf(t)).Append(" self=").Append(gs[i].activeSelf).Append(" inHierarchy=").Append(gs[i].activeInHierarchy)
                  .Append(" renderers=").Append(n).Append(" under win root=").Append(t.IsChildOf(win.transform))
                  .Append(" layer=").Append(gs[i].layer).Append(" camera=").Append(cam != null ? cam.name : "none")
                  .Append(" rect=").Append(box.ToRect(out rr) ? rr.ToString() : "none");
            }
            sb.Append("\n  tucked group: ").Append(winGroupValid ? winGroup.ToString() : "none");
            Renderer[] all = win.GetComponentsInChildren<Renderer>(false);
            int shown = 0;
            foreach (Renderer r in all)
            {
                if (!r.enabled || Transparent(r) || InAny(r.transform, winButtons) || (flags != null && r.transform.IsChildOf(flags))) continue;
                Bounds2 one = new Bounds2();
                AddRenderer(r, ref one);
                Rect rr;
                if (!one.ToRect(out rr) || rr.width < 0.5f || rr.height < 0.5f) continue;
                if (shown++ < 40)
                    sb.Append("\n  ").Append(r.GetType().Name).Append(' ').Append(VrCommands.PathOf(r.transform)).Append(' ').Append(rr)
                      .Append(one.Area(clip) >= clip.width * clip.height * BackdropShare ? " (backdrop)" : "");
            }
            sb.Append("\n  ").Append(shown).Append(" parts");
            VrLog.Info(sb.ToString());
        }

        static int winLogCount;
        static float nextButtonLog;

        /// <summary>
        /// Besiege lays the win screen out over the whole screen, with large gaps. In VR the parts
        /// are moved up to close them: the screen's renderers (not the buttons, flags or backdrops)
        /// are sorted into horizontal bands, and each band is moved up under the one above, a
        /// small gap between. Really moved, every frame (what Besiege's alignment puts back is
        /// moved again), colliders with them: the ray hits what is drawn.
        /// </summary>
        const float WinBandGap = 24f;   // pixels left between bands
        const float WinTopMargin = 70f; // pixels from the screen's top to the first part
        const float WinBandJoin = 70f;  // parts closer than this are one band
        static readonly List<Renderer> bandParts = new List<Renderer>();
        static readonly List<Rect> bandRects = new List<Rect>();
        static readonly Dictionary<Transform, Vector3> bandMoved = new Dictionary<Transform, Vector3>();
        // Where each moved part was left and by how much, so the next frame can start from Besiege's
        // own place for it (animated parts, the stamp, are rewritten by the game every frame; static
        // ones are not, and would be moved again from where they were left).
        static readonly List<Transform> movedParts = new List<Transform>();
        static readonly List<Vector3> movedAt = new List<Vector3>();
        static readonly List<Vector3> movedBy = new List<Vector3>();

        static void UndoCompact()
        {
            // Deepest first: a part under a moved one is still where it was left.
            for (int pass = 0; pass < 2; pass++)
                for (int i = movedParts.Count - 1; i >= 0; i--)
                {
                    Transform t = movedParts[i];
                    if (t == null) continue;
                    // In the part's own space: Besiege slides the bars' parents in, and a world
                    // position compared there left the move in place, to be taken for Besiege's own.
                    if ((t.localPosition - movedAt[i]).sqrMagnitude < PlacedSame) t.localPosition -= movedBy[i];
                    movedParts[i] = null;
                }
            movedParts.Clear();
            movedAt.Clear();
            movedBy.Clear();
        }

        // "Time taken" and "blocks used" as two columns, each value centred under its label, the two
        // side by side about the screen's middle (WinColumnGap apart). Moves recorded as CompactWin's.
        const float WinColumnGap = 220f;
        const float WinFigureGap = 12f;   // pixels between a label and its value below

        static void AlignFigures(WinScreen win, Rect clip)
        {
            Transform[] labels = new Transform[2], values = new Transform[2];
            if (win.timeTaken != null) { values[0] = win.timeTaken.transform; labels[0] = LabelOf(values[0]); }
            if (win.blocksUsed != null) { values[1] = win.blocksUsed.transform; labels[1] = LabelOf(values[1]); }
            Rect[] lr = new Rect[2], vr = new Rect[2];
            bool[] ok = new bool[2];
            Camera cam = null;
            for (int i = 0; i < 2; i++)
            {
                if (labels[i] == null || values[i] == null) continue;
                Renderer l = labels[i].GetComponent<Renderer>(), v = values[i].GetComponent<Renderer>();
                if (l == null || v == null || !l.enabled || !v.enabled) continue;
                Bounds2 bl = new Bounds2(), bv = new Bounds2();
                AddRenderer(l, ref bl);
                AddRenderer(v, ref bv);
                ok[i] = bl.ToRect(out lr[i]) && bv.ToRect(out vr[i]);
                if (ok[i] && cam == null) cam = CameraFor(l.gameObject.layer);
            }
            if (cam == null) return;
            float[] w = new float[2];
            float total = 0f;
            int shown = 0;
            for (int i = 0; i < 2; i++)
                if (ok[i]) { w[i] = Mathf.Max(lr[i].width, vr[i].width); total += w[i]; shown++; }
            total += WinColumnGap * Mathf.Max(0, shown - 1);
            float x = clip.center.x - total / 2f;
            for (int i = 0; i < 2; i++)
            {
                if (!ok[i]) continue;
                float centre = x + w[i] / 2f;
                MoveRecorded(cam, labels[i], centre - lr[i].center.x, 0f);
                // Besiege has label and value on one line; the value goes under its label.
                MoveRecorded(cam, values[i], centre - vr[i].center.x, lr[i].yMax + WinFigureGap - vr[i].yMin);
                x += w[i] + WinColumnGap;
            }
        }

        static void MoveRecorded(Camera cam, Transform t, float dx, float dy)
        {
            if (Mathf.Abs(dx) < 0.5f && Mathf.Abs(dy) < 0.5f) return;
            MovePart(t, ScreenMove(cam, t.position, dx, dy));
        }

        // Moves a part in the world and records the move in its own space, for UndoCompact.
        static void MovePart(Transform t, Vector3 by)
        {
            Vector3 before = t.localPosition;
            t.position += by;
            movedParts.Add(t);
            movedAt.Add(t.localPosition);
            movedBy.Add(t.localPosition - before);
        }

        static void CompactWin(Transform root, Transform flags, Rect clip, WinScreen win)
        {
            UndoCompact();
            AlignFigures(win, clip);
            bandParts.Clear();
            bandRects.Clear();
            float backdrop = clip.width * clip.height * BackdropShare;
            root.GetComponentsInChildren<Renderer>(false, measured);
            foreach (Renderer r in measured)
            {
                if (!r.enabled || r is ParticleSystemRenderer || InAny(r.transform, winButtons)) continue;
                if (flags != null && r.transform.IsChildOf(flags)) continue;
                if (IsWinBackdropPart(r)) continue;
                // The challenge icons' tips: moved with their band (they stay by their icon), never
                // measured (shown, they rise in front of the panel, VrFanUi.TipsOnly).
                if (InTooltip(r.transform, root))
                {
                    bandParts.Add(r);
                    bandRects.Add(new Rect());
                    continue;
                }
                if (Transparent(r)) continue;
                Bounds2 one = new Bounds2();
                AddRenderer(r, ref one);
                Rect rr;
                if (one.Area(clip) >= backdrop || !one.ToRect(out rr) || rr.width < 0.5f || rr.height < 0.5f) continue;
                // Off the screen (the HUD keeps whole strips there) is no part of what is shown; but
                // the figures bar (band 0) slides in from above, and a label still above the screen
                // was left out of its band's move while its value was moved: stacked by accident in
                // one win, on top of each other in the next.
                if (WinBandOf(r.transform) != 0 && (rr.yMax < 0f || rr.yMin > clip.height || rr.xMax < 0f || rr.xMin > clip.width)) continue;
                bandParts.Add(r);
                bandRects.Add(rr);
            }
            if (bandParts.Count < 2) return;
            // Besiege's own bands, top to bottom as it lays them out: the figures bar (0), the stamp
            // (1), "Zone conquered" (2), then the bottom bar's "SUCCESS!" (3), whose row also holds
            // the buttons (placed under it by TuckButtons). Each band moves as one, so what Besiege
            // overlaps on purpose stays so and what the enlarged texts push into each other is
            // pulled apart.
            const int Bands = 4;
            float[] top = new float[Bands], bottom = new float[Bands], bandShift = new float[Bands];
            // Each band centred across the screen, so the panel's parts stand centred in its card.
            float[] left = new float[Bands], right = new float[Bands], bandShiftX = new float[Bands];
            bool[] has = new bool[Bands];
            int[] id = new int[bandParts.Count];
            for (int i = 0; i < bandParts.Count; i++)
            {
                id[i] = WinBandOf(bandParts[i].transform);
                if (VrName.Of(bandParts[i].transform).StartsWith("DropShadow")) continue;   // wider than its text
                if (InTooltip(bandParts[i].transform, root)) continue;
                Rect rr = bandRects[i];
                int k0 = id[i];
                if (!has[k0]) { top[k0] = rr.y; bottom[k0] = rr.yMax; left[k0] = rr.x; right[k0] = rr.xMax; has[k0] = true; }
                else
                {
                    top[k0] = Mathf.Min(top[k0], rr.y); bottom[k0] = Mathf.Max(bottom[k0], rr.yMax);
                    left[k0] = Mathf.Min(left[k0], rr.x); right[k0] = Mathf.Max(right[k0], rr.xMax);
                }
            }
            float prevBottom = 0f;
            bool firstBand = true;
            for (int k = 0; k < Bands; k++)
            {
                if (!has[k]) continue;
                // The first goes WinTopMargin below the screen's top, the rest under it: the whole
                // panel, buttons too, must fit in the screen (below it they were cut off).
                float target = firstBand ? WinTopMargin : prevBottom + WinBandGap;
                bandShift[k] = target - top[k];
                bandShiftX[k] = clip.center.x - (left[k] + right[k]) / 2f;
                prevBottom = bottom[k] + bandShift[k];
                firstBand = false;
            }
            bandMoved.Clear();
            Camera cam = CameraFor(bandParts[0].gameObject.layer);
            if (cam == null) return;
            // Depth first: a part under another moved part is moved by the difference.
            List<int> order = new List<int>();
            float[] shifts = new float[bandParts.Count], shiftsX = new float[bandParts.Count];
            for (int i = 0; i < bandParts.Count; i++)
            {
                shifts[i] = bandShift[id[i]];
                shiftsX[i] = bandShiftX[id[i]];
                order.Add(i);
            }
            order.Sort(delegate(int a, int b) { return Depth(bandParts[a].transform).CompareTo(Depth(bandParts[b].transform)); });
            foreach (int i in order)
            {
                if (Mathf.Abs(shifts[i]) < 1f && Mathf.Abs(shiftsX[i]) < 1f && bandMoved.Count == 0) continue;
                Transform t = bandParts[i].transform;
                if (bandMoved.ContainsKey(t)) continue;
                Vector3 want = ScreenMove(cam, t.position, shiftsX[i], shifts[i]);
                Vector3 inherited = Vector3.zero;
                for (Transform a = t.parent; a != null; a = a.parent)
                {
                    Vector3 v;
                    if (bandMoved.TryGetValue(a, out v)) { inherited = v; break; }
                }
                bandMoved[t] = want;
                if ((want - inherited).sqrMagnitude > 1e-10f)
                {
                    MovePart(t, want - inherited);
                }
            }
        }

        // 0 the figures bar, 2 "Zone conquered" with its symbols, 3 the bottom bar ("SUCCESS!"), 1 the rest (the stamp).
        static int WinBandOf(Transform t)
        {
            for (Transform a = t; a != null; a = a.parent)
            {
                string n = VrName.Of(a);
                if (n == "TOP TRIUMPHANT") return 0;
                if (n == "BOTTOM TRIUMPHANT") return 3;
                if (n == "Zone Conquered" || n == "LeftSymbol" || n == "RightSymbol") return 2;
                if (n == "ZONE COMPLETE") break;
            }
            return 1;
        }

        static int Depth(Transform t)
        {
            int d = 0;
            for (; t != null; t = t.parent) d++;
            return d;
        }

        /// <summary>
        /// "Main menu" and "Next zone" hang along the bottom of the screen (and not under the win
        /// screen's root); in VR they are moved up under the rest of the panel, centred, a gap
        /// below it. Moved with their colliders, every frame.
        /// </summary>
        static void TuckButtons(WinScreen win, Transform flags, Rect clip)
        {
            winButtons.Clear();
            AddButton(win.returnToMenuGO);
            AddButton(win.nextLevelGO);
            AddButton(win.closeWinScreenGO);
            winGroupValid = false;
            if (winButtons.Count == 0) return;
            skipMore.Clear();
            skipMore.AddRange(winButtons);
            measureSkip = flags;
            WinBackdrops.Clear();
            collectBackdrops = WinBackdrops;   // left out of the content, as of the panel
            Rect content;
            bool haveContent = MeshRect(win.transform, clip, out content);
            collectBackdrops = null;
            measureSkip = null;
            skipMore.Clear();
            if (!haveContent) return;
            // Each button's rectangle now; Besiege leaves them at the screen's two far edges. Measured
            // at rest: ScaleOnMouseOver grows the hovered one's collider or arrow, and measured grown
            // the buttons moved and the panel changed size on hover.
            int n = winButtons.Count;
            Rect[] rects = new Rect[n];
            Camera cam = null;
            bool[] has = new bool[n];
            bool[] hovered = new bool[n];
            bool selfGrown = false;
            float total = 0f;
            for (int i = 0; i < n; i++)
            {
                grown.Clear();
                shrinkBy.Clear();
                hovered[i] = CollectGrown(winButtons[i]);
                // Besiege's own growth may already show ("Main menu"'s text, by about 1.2): grown here
                // too only if some of what it draws is left at rest ("Next zone"'s text, beside its
                // growing arrow). Both at once drew it 1.4 times larger.
                if (hovered[i])
                {
                    bool restLeft = false;
                    foreach (Renderer r in winButtons[i].GetComponentsInChildren<Renderer>(false))
                        if (r.enabled && AtRest(r.transform, Vector3.one) == Vector3.one) restLeft = true;
                    if (!restLeft) { hovered[i] = false; selfGrown = true; }
                }
                Bounds2 box = new Bounds2();
                foreach (Renderer r in winButtons[i].GetComponentsInChildren<Renderer>(false))
                {
                    if (!r.enabled) continue;
                    if (cam == null) cam = CameraFor(r.gameObject.layer);
                    AddRenderer(r, ref box);
                }
                has[i] = box.ToRect(out rects[i]);
                if (has[i]) total += rects[i].width;
            }
            grown.Clear();
            shrinkBy.Clear();
            if (cam == null) return;
            // Left to right as Besiege has them, side by side under the content, centred.
            int[] order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            System.Array.Sort(order, delegate(int a, int b) { return rects[a].x.CompareTo(rects[b].x); });
            int shown = 0;
            for (int i = 0; i < n; i++) if (has[i]) shown++;
            total += WinButtonGap * Mathf.Max(0, shown - 1);
            float x = clip.center.x - total / 2f;   // the bands are centred on the screen too
            float top = content.yMax + WinButtonsBelow;
            // Never below the screen: there they were cut off the panel and could not be seen.
            float tallest = 0f;
            for (int i = 0; i < n; i++) if (has[i]) tallest = Mathf.Max(tallest, rects[i].height);
            top = Mathf.Min(top, clip.yMax - tallest - 8f);
            bool any = false;
            Rect union = new Rect();
            foreach (int i in order)
            {
                if (!has[i]) continue;
                // Middles on one line: "Next zone" is taller (its arrow), and top-aligned its text sat lower.
                float dx = x - rects[i].x, dy = top + (tallest - rects[i].height) / 2f - rects[i].y;
                if (Mathf.Abs(dx) >= 1f || Mathf.Abs(dy) >= 1f)
                    winButtons[i].position += ScreenMove(cam, winButtons[i].position, dx, dy);
                Rect placed = new Rect(x, top + (tallest - rects[i].height) / 2f, rects[i].width, rects[i].height);
                // The hovered one drawn larger, about its own middle; the panel keeps the place and
                // size it has at rest (the card's border takes the growth).
                if (hovered[i])
                {
                    Transform b = winButtons[i];
                    float depth = cam.WorldToScreenPoint(b.position).z;
                    Vector3 c = cam.ScreenToWorldPoint(new Vector3(placed.center.x, Screen.height - placed.center.y, depth));
                    b.localScale = b.localScale * WinButtonHover;
                    b.position = c + (b.position - c) * WinButtonHover;
                    if (!lastWinHover)
                    {
                        Bounds2 hb = new Bounds2();
                        foreach (Renderer r in b.GetComponentsInChildren<Renderer>(false)) if (r.enabled) AddRenderer(r, ref hb);
                        Rect hr;
                        if (hb.ToRect(out hr)) VrLog.Info("win button hovered: rest " + placed + " drawn " + hr);
                    }
                }
                // The panel keeps room round each button for it hovered (Besiege's 1.2 or ours).
                float grow = (WinButtonRoom - 1f) / 2f;
                placed = new Rect(placed.x - placed.width * grow, placed.y - placed.height * grow,
                                  placed.width * (1f + 2f * grow), placed.height * (1f + 2f * grow));
                union = any ? UnionRect(union, placed) : placed;
                any = true;
                x += rects[i].width + WinButtonGap;
            }
            winGroup = union;
            winGroupValid = any;
            winHover = selfGrown;
            for (int i = 0; i < n; i++) if (hovered[i]) winHover = true;
            if (!winTucked && any)
            {
                winTucked = true;
                VrLog.Info("win screen: buttons placed under " + content + " at " + union);
            }
        }

        static Rect lastWinRect;
        static bool winHover, lastWinHover;
        const float WinButtonHover = 1.2f;   // the hovered button, larger by this, as Besiege's own
        const float WinButtonRoom = 1.25f;   // room kept round a button for it hovered

        // ScaleOnMouseOver behaviours in `button` whose object is grown (the mouse on it), into
        // grown / shrinkBy for AddRenderer's at-rest measure. True if any is.
        static bool CollectGrown(Transform button)
        {
            if (restScale == null) return false;
            button.GetComponentsInChildren<ScaleOnMouseOver>(false, scalers);
            foreach (ScaleOnMouseOver s in scalers)
            {
                if (s.objToScale == null) continue;
                Vector3 rest = (Vector3)restScale.GetValue(s);
                float now = Mathf.Abs(s.objToScale.localScale.x);
                if (rest == Vector3.zero || now < 1e-6f || Mathf.Abs(Mathf.Abs(rest.x) - now) < 1e-4f) continue;
                grown.Add(s.objToScale);
                shrinkBy.Add(Mathf.Abs(rest.x) / now);
            }
            return grown.Count > 0;
        }

        /// <summary>
        /// The objects ScaleOnMouseOver has grown under `root` (the mouse on them) and, for each,
        /// rest / now: for measuring a panel as it is at rest.
        /// </summary>
        public static void GrownUnder(Transform root, List<Transform> objs, List<float> factors)
        {
            objs.Clear();
            factors.Clear();
            if (restScale == null || root == null) return;
            root.GetComponentsInChildren<ScaleOnMouseOver>(false, scalers);
            foreach (ScaleOnMouseOver s in scalers)
            {
                if (s.objToScale == null) continue;
                Vector3 rest = (Vector3)restScale.GetValue(s);
                float now = Mathf.Abs(s.objToScale.localScale.x);
                if (rest == Vector3.zero || now < 1e-6f || Mathf.Abs(Mathf.Abs(rest.x) - now) < 1e-4f) continue;
                objs.Add(s.objToScale);
                factors.Add(Mathf.Abs(rest.x) / now);
            }
            // The skin pickers' skins grow by ScaleOnMouseOverNormalized instead, whose rest is
            // Vector3.one (1.4 hovered, 0.85 pressed).
            root.GetComponentsInChildren<ScaleOnMouseOverNormalized>(false, normalScalers);
            foreach (ScaleOnMouseOverNormalized s in normalScalers)
            {
                if (s.objToScale == null) continue;
                float now = Mathf.Abs(s.objToScale.localScale.x);
                if (now < 1e-6f || Mathf.Abs(now - 1f) < 1e-4f) continue;
                objs.Add(s.objToScale);
                factors.Add(1f / now);
            }
        }
        static readonly List<ScaleOnMouseOverNormalized> normalScalers = new List<ScaleOnMouseOverNormalized>();

        const float WinButtonGap = 360f;   // pixels between the buttons: closer, they read as one line
        const float WinButtonsBelow = 56f; // pixels between the panel's parts and the buttons

        static bool winTucked;

        // The win screen's figures and headers drawn larger in VR: "time taken" and "blocks used"
        // three times, the headers twice. A group is enlarged as a whole about its own middle
        // (positions and scales both), so labels and values keep their layout. Done again whenever
        // Besiege has written a scale since (its stamp animation).
        static readonly List<Transform> textScaled = new List<Transform>();
        static readonly List<Vector3> textApplied = new List<Vector3>();
        static readonly List<float> textFactor = new List<float>();

        static void UndoWinText()
        {
            for (int i = 0; i < textScaled.Count; i++)
            {
                Transform t = textScaled[i];
                if (t != null && (t.localScale - textApplied[i]).sqrMagnitude < 1e-8f)
                    t.localScale = textApplied[i] / textFactor[i];
            }
            textScaled.Clear();
            textApplied.Clear();
            textFactor.Clear();
        }

        static bool AppliedAlready(Transform t)
        {
            for (int i = 0; i < textScaled.Count; i++)
                if (textScaled[i] == t) return (t.localScale - textApplied[i]).sqrMagnitude < 1e-8f;
            return false;
        }

        static readonly List<Transform> group = new List<Transform>();

        static void Enlarge(float factor, bool aboutMiddle = true)
        {
            // Dropped: nothing, gone, or inside another of the group (it moves with it).
            for (int i = group.Count - 1; i >= 0; i--)
            {
                bool drop = group[i] == null || !group[i].gameObject.activeInHierarchy;
                for (int j = 0; j < group.Count && !drop; j++)
                    if (j != i && group[j] != null && group[i] != group[j] && group[i].IsChildOf(group[j])) drop = true;
                if (drop) group.RemoveAt(i);
            }
            if (group.Count == 0) return;
            foreach (Transform t in group)
            {
                if (AppliedAlready(t)) continue;
                int at = textScaled.IndexOf(t);
                if (at >= 0)
                {
                    textScaled.RemoveAt(at);
                    textApplied.RemoveAt(at);
                    textFactor.RemoveAt(at);
                }
                // Besiege's texts keep their own scale (LocalisationChild resets it), so their size
                // is the TextMesh's characterSize; anything else is scaled.
                // Texts are enlarged through characterSize (UndoButtonText puts it back), so their
                // scale is untouched and undone by 1: divided by the factor at every close, the
                // figures shrank threefold with each win until they showed nowhere.
                bool byText = ScaleTexts(t, factor);
                if (!byText) t.localScale = t.localScale * factor;
                textScaled.Add(t);
                textApplied.Add(t.localScale);
                textFactor.Add(byText ? 1f : factor);
            }
            if (!aboutMiddle) return;
            // Placed afresh every frame from Besiege's own places: each part is put back where
            // Besiege had it (or, if Besiege has placed it since, that is its place now), then the
            // group is spread about its middle. Spread once and remembered, a second win (Besiege
            // placing the texts again) left the values on top of their labels.
            foreach (Transform t in group) AtRest(t);
            Vector3 sum = Vector3.zero;
            int n = 0;
            foreach (Transform t in group)
                foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
                {
                    sum += r.bounds.center;
                    n++;
                }
            Vector3 c = n > 0 ? sum / n : group[0].position;
            foreach (Transform t in group)
            {
                t.position = c + (t.position - c) * factor;
                positionedTo[positioned.IndexOf(t)] = t.localPosition;
            }
        }

        // Within this (local units) of where the mod left it, a part has not been moved by Besiege;
        // the moves undone on top (UndoCompact) leave float error.
        const float PlacedSame = 1e-6f;

        // Puts a part spread about its group's middle back at Besiege's place for it.
        static void AtRest(Transform t)
        {
            int i = positioned.IndexOf(t);
            if (i < 0)
            {
                positioned.Add(t);
                positionedFrom.Add(t.localPosition);
                positionedTo.Add(t.localPosition);
                return;
            }
            if ((t.localPosition - positionedTo[i]).sqrMagnitude < PlacedSame) t.localPosition = positionedFrom[i];
            else positionedFrom[i] = t.localPosition;
        }

        // A value's label: "r_TIME TAKEN Number" is labelled by its sibling "TIME TAKEN".
        static Transform LabelOf(Transform value)
        {
            string n = VrName.Of(value);
            if (value.parent == null || !n.StartsWith("r_") || !n.EndsWith(" Number")) return null;
            return value.parent.Find(n.Substring(2, n.Length - 9));
        }

        // Texts enlarged through their TextMesh (original sizes kept), and what has been moved about
        // the middle of its group (once each: Besiege may reset a scale, never a place we chose).
        static readonly List<TextMesh> buttonTexts = new List<TextMesh>();
        static readonly List<float> buttonTextSize = new List<float>();
        static readonly List<Transform> positioned = new List<Transform>();
        static readonly List<Vector3> positionedFrom = new List<Vector3>();
        static readonly List<Vector3> positionedTo = new List<Vector3>();

        // Put back where Besiege had them, once the screen closes (after UndoCompact, whose moves
        // were made on top). Left moved, a second win in the same level moved them out from the
        // middle again, and after a few the figures stood off the panel and showed nowhere.
        static void UndoPositions()
        {
            for (int i = 0; i < positioned.Count; i++)
                if (positioned[i] != null && (positioned[i].localPosition - positionedTo[i]).sqrMagnitude < PlacedSame)
                    positioned[i].localPosition = positionedFrom[i];
            positioned.Clear();
            positionedFrom.Clear();
            positionedTo.Clear();
        }

        static bool ScaleTexts(Transform t, float factor)
        {
            bool any = false;
            foreach (TextMesh tm in t.GetComponentsInChildren<TextMesh>(false))
            {
                any = true;
                if (buttonTexts.Contains(tm)) continue;
                buttonTexts.Add(tm);
                buttonTextSize.Add(tm.characterSize);
                tm.characterSize = tm.characterSize * factor;
            }
            return any;
        }

        static void UndoButtonText()
        {
            for (int i = 0; i < buttonTexts.Count; i++)
                if (buttonTexts[i] != null) buttonTexts[i].characterSize = buttonTextSize[i];
            buttonTexts.Clear();
            buttonTextSize.Clear();
        }

        static void EnlargeWinText(WinScreen win)
        {
            group.Clear();
            if (win.timeTaken != null) { group.Add(win.timeTaken.transform); group.Add(LabelOf(win.timeTaken.transform)); }
            if (win.blocksUsed != null) { group.Add(win.blocksUsed.transform); group.Add(LabelOf(win.blocksUsed.transform)); }
            group.RemoveAll(delegate(Transform t) { return t == null; });
            Enlarge(3f);
            group.Clear();
            if (win.victoryHeader != null) group.Add(win.victoryHeader.transform);
            if (win.victorySubHeader != null) group.Add(win.victorySubHeader.transform);
            if (win.succesSubHeader != null) group.Add(win.succesSubHeader.transform);
            if (win.newSubHeader != null) group.Add(win.newSubHeader.transform);
            Enlarge(2f);
            group.Clear();
            ScaleButtons(2f);
            if (Time.unscaledTime >= nextButtonLog)
            {
                nextButtonLog = Time.unscaledTime + 3f;
                foreach (Transform b in winButtons)
                    VrLog.Info("win button " + VrName.Of(b) + " local " + b.localScale + " lossy " + b.lossyScale + " tracked " + textScaled.Contains(b));
            }
            group.Clear();
        }

        // "Main menu" and "Next zone" drawn twice as large, whole (text, arrow and click area): their
        // scale set every frame from the one Besiege gave them, and that and their place put back
        // when the screen closes or VR stops (TuckButtons moves them).
        static readonly List<Transform> buttonScaled = new List<Transform>();
        static readonly List<Vector3> buttonScale = new List<Vector3>();
        static readonly List<Vector3> buttonPlace = new List<Vector3>();

        static void ScaleButtons(float factor)
        {
            foreach (Transform b in winButtons)
            {
                int at = buttonScaled.IndexOf(b);
                if (at < 0)
                {
                    buttonScaled.Add(b);
                    buttonScale.Add(b.localScale);
                    buttonPlace.Add(b.localPosition);
                    at = buttonScaled.Count - 1;
                }
                b.localScale = buttonScale[at] * factor;
            }
        }

        static void UndoButtons()
        {
            for (int i = 0; i < buttonScaled.Count; i++)
            {
                Transform t = buttonScaled[i];
                if (t == null) continue;
                t.localScale = buttonScale[i];
                t.localPosition = buttonPlace[i];
            }
            buttonScaled.Clear();
            buttonScale.Clear();
            buttonPlace.Clear();
        }

        static void AddButton(GameObject g)
        {
            if (g == null || !g.activeInHierarchy) return;
            // One that sits inside another is moved with it.
            foreach (Transform t in winButtons)
                if (g.transform.IsChildOf(t)) return;
            winButtons.Add(g.transform);
        }

        /// <summary>The win screen's scale changes put back (VR stopped, or the screen closed).</summary>
        public const string IntersectName = "INTERSECT WARNING";
        static Transform warning;
        static Vector3 warningWas, warningSet;

        // The warning's dark card centred in the window, every frame while shown. Where Besiege
        // puts it anew (another warning) is taken as its place, and put back when VR stops.
        /// <summary>The last frame Besiege's intersection warning showed (VrHaptics).</summary>
        public static int WarningFrame = -10;

        static void CentreWarning(Transform w)
        {
            WarningFrame = Time.frameCount;
            Transform bg = w.Find("VIS/BG");
            Renderer br = bg != null ? bg.GetComponent<Renderer>() : null;
            Camera camera = CameraFor(w.gameObject.layer);
            if (br == null || camera == null) return;
            if (warning != w || w.position != warningSet)
            {
                warning = w;
                warningWas = w.position;
            }
            Vector3 c = br.bounds.center;
            Vector3 sp = camera.WorldToScreenPoint(c);
            Vector3 to = camera.ScreenToWorldPoint(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, sp.z));
            w.position += to - c;
            warningSet = w.position;
        }

        // The warning's text and icon with one margin all round, as wide as its dark card allows on
        // every side: cropped to the card, the text sat 25 px from its left edge and 9 from its top.
        static bool WarningRect(Transform w, out Rect r)
        {
            r = new Rect();
            Rect bg, text, icon;
            if (!PartRect(w, "VIS/BG", out bg) || !PartRect(w, "VIS/Text", out text) || !PartRect(w, "VIS/Icon", out icon)) return false;
            Rect c = Rect.MinMaxRect(Mathf.Min(text.xMin, icon.xMin), Mathf.Min(text.yMin, icon.yMin),
                                     Mathf.Max(text.xMax, icon.xMax), Mathf.Max(text.yMax, icon.yMax));
            float m = Mathf.Min(Mathf.Min(c.xMin - bg.xMin, bg.xMax - c.xMax), Mathf.Min(c.yMin - bg.yMin, bg.yMax - c.yMax));
            if (m < 2f) return false;
            r = Pad(c, m);
            return true;
        }

        static bool PartRect(Transform w, string path, out Rect r)
        {
            r = new Rect();
            Transform t = w.Find(path);
            Renderer rend = t != null ? t.GetComponent<Renderer>() : null;
            return rend != null && rend.enabled && VrFanUi.RendRect(rend, out r);
        }

        public static void RestoreWarning()
        {
            if (warning != null && warning.position == warningSet) warning.position = warningWas;
            warning = null;
            if (backButton != null && backButton.anchoredPosition == backSet) backButton.anchoredPosition = backWas;
            backButton = null;
            if (serverClose != null && serverClose.anchoredPosition == closeSet) serverClose.anchoredPosition = closeWas;
            serverClose = null;
            if (chatBox != null && chatBox.anchoredPosition == chatSet) chatBox.anchoredPosition = chatWas;
            chatBox = null;
            UntuckChatTips();
            ShowMultiverse();
            mismatchUp = false;
            popupOnMultiverse = popupSeen = multiverseShown = false;
        }

        // The multiverse menu's BACK sits in the screen's top left corner, far from the list: measured
        // in, the menu had an empty column beside the list and a lone arrow in its corner. While VR
        // runs it stands at the list's left edge, level with the title; put back when VR stops (if
        // Besiege has not moved it since).
        static bool mismatchUp;
        static CanvasGroup mismatchHides;

        // While the mods question (ModMismatchUI) is up, the multiverse menu under it is hidden with
        // a CanvasGroup of the mod's own: both are uGUI, drawn by one camera, and its tabs and buttons
        // showed through the question's translucent window. Besiege's own full-screen backdrop takes
        // the clicks meanwhile, so nothing changes for the game.
        static void HideUnderMismatch()
        {
            InternalModding.UI.ModMismatchUI ui = mismatchOf != null ? mismatchOf : null;
            if (Time.unscaledTime >= nextMismatchLook || (ui == null && mismatchUp))
            {
                nextMismatchLook = Time.unscaledTime + 1f;
                ui = null;
                if (canvases != null)
                    foreach (Canvas c in canvases)
                    {
                        if (c == null || !c.isRootCanvas) continue;
                        for (int i = 0; i < c.transform.childCount && ui == null; i++)
                        {
                            Transform t = c.transform.GetChild(i);
                            if (t.gameObject.activeInHierarchy && VrName.Of(t) == "Mod Mismatch Screen")
                                ui = t.GetComponent<InternalModding.UI.ModMismatchUI>();
                        }
                        if (ui != null) break;
                    }
                mismatchOf = ui;
            }
            bool up = ui != null && ui.gameObject.activeInHierarchy;
            bool hide = up || popupSeen;
            mismatchUp = up;
            popupOnMultiverse = popupSeen;
            if (hide == (mismatchHides != null)) return;
            if (hide)
            {
                GameObject menu = GameObject.Find("MultiverseMenu");
                if (menu != null && menu.GetComponent<CanvasGroup>() == null)
                {
                    mismatchHides = menu.AddComponent<CanvasGroup>();
                    // Not `interactable = false`: each Selectable keeps what its groups allowed when
                    // they last changed, and removing the group does not tell it. After a refused
                    // join the menu's tabs and buttons still grew under the pointer but took no
                    // click. Taking no raycasts is enough while it is hidden.
                    mismatchHides.alpha = 0f;
                    mismatchHides.blocksRaycasts = false;
                }
            }
            else ShowMultiverse();
        }

        static InternalModding.UI.ModMismatchUI mismatchOf;
        static float nextMismatchLook;

        static void ShowMultiverse()
        {
            if (mismatchHides != null)
            {
                // Left as Unity's defaults first, so anything that read the group sees it open.
                mismatchHides.alpha = 1f;
                mismatchHides.blocksRaycasts = true;
                mismatchHides.interactable = true;
                Object.Destroy(mismatchHides);
            }
            mismatchHides = null;
        }

        static RectTransform backButton;
        static Vector2 backWas, backSet;

        static RectTransform chatBox;
        static Vector2 chatWas, chatSet;
        const float ChatInset = 120f;

        // The chat stands in the screen's bottom right corner: its room and its invite button's tip
        // (under the input bar) were cut off at the screen's edges. While VR runs it stands
        // ChatInset pixels in from that corner; put back when VR stops (if Besiege has not moved it).
        static void TuckChat(Transform view)
        {
            RectTransform box = view.Find("ChatViewContainer") as RectTransform;
            if (box == null) return;
            if (chatBox != box || box.anchoredPosition != chatSet)
            {
                chatBox = box;
                chatWas = box.anchoredPosition;
            }
            box.anchoredPosition = chatWas + new Vector2(-ChatInset, ChatInset);
            chatSet = box.anchoredPosition;
            // Its tips open downwards under the input bar, past the window's bottom and right edges
            // ("INVITE FRIEND TO GAME" was cut off; opened upwards, centred on the button, it still
            // ran past the right edge): while VR runs they open to the left of their button, over
            // the input bar, inside the chat's own box, which is all the pane holds.
            if (chatTips.Count > 0 && chatTips[0] == null) UntuckChatTips();
            if (chatTips.Count == 0)
                foreach (TooltipUIAuto tip in box.GetComponentsInChildren<TooltipUIAuto>(true))
                {
                    if (tip.Direction != TooltipUIAuto.Dir.Down || tip.TooltipParent == null) continue;
                    RectTransform t = tip.TooltipParent;
                    chatTips.Add(tip);
                    chatTipWas.Add(new Vector4(t.anchorMin.x, t.anchorMin.y, t.anchorMax.x, t.anchorMax.y));
                    chatTipAt.Add(t.anchoredPosition);
                    t.anchorMin = t.anchorMax = new Vector2(0f, 0.5f);
                    t.anchoredPosition = new Vector2(-6f, 0f);
                    tip.Direction = TooltipUIAuto.Dir.Left;
                    tip.OnValidate();
                }
        }

        static readonly List<TooltipUIAuto> chatTips = new List<TooltipUIAuto>();
        static readonly List<Vector4> chatTipWas = new List<Vector4>();
        static readonly List<Vector2> chatTipAt = new List<Vector2>();

        static void UntuckChatTips()
        {
            for (int i = 0; i < chatTips.Count; i++)
            {
                TooltipUIAuto tip = chatTips[i];
                if (tip == null || tip.TooltipParent == null) continue;
                RectTransform t = tip.TooltipParent;
                t.anchorMin = new Vector2(chatTipWas[i].x, chatTipWas[i].y);
                t.anchorMax = new Vector2(chatTipWas[i].z, chatTipWas[i].w);
                t.anchoredPosition = chatTipAt[i];
                tip.Direction = TooltipUIAuto.Dir.Down;
                tip.OnValidate();
            }
            chatTips.Clear();
            chatTipWas.Clear();
            chatTipAt.Clear();
        }

        static RectTransform serverClose;
        static Vector2 closeWas, closeSet;

        // The server management's close cross sits in the screen's top right corner, far from its
        // panels (a column of nothing beside the playlist). While VR runs it stands at the panels'
        // right edge, level with the title; put back when VR stops (if Besiege has not moved it).
        static void TuckClose(Transform menu)
        {
            RectTransform close = menu.Find("r_closeButton") as RectTransform;
            RectTransform panel = menu.Find("(panel)") as RectTransform;
            RectTransform title = menu.Find("title") as RectTransform;
            RectTransform own = menu as RectTransform;
            if (close == null || panel == null || title == null || own == null) return;
            if (serverClose != close || close.anchoredPosition != closeSet)
            {
                serverClose = close;
                closeWas = close.anchoredPosition;
            }
            Vector3 right = own.InverseTransformPoint(panel.TransformPoint(new Vector3(panel.rect.xMax, 0f, 0f)));
            Vector3 mid = own.InverseTransformPoint(title.TransformPoint(title.rect.center));
            Vector3 at = own.InverseTransformPoint(close.TransformPoint(new Vector3(close.rect.xMax, close.rect.center.y, 0f)));
            close.anchoredPosition += new Vector2(right.x - at.x, mid.y - at.y);
            closeSet = close.anchoredPosition;
        }

        static void TuckBack(Transform menu)
        {
            RectTransform back = menu.Find("CloseButton") as RectTransform;
            RectTransform panel = menu.Find("MultiverseUINew") as RectTransform;
            RectTransform title = menu.Find("header/title") as RectTransform;
            RectTransform own = menu as RectTransform;
            if (back == null || panel == null || title == null || own == null) return;
            if (backButton != back || back.anchoredPosition != backSet)
            {
                backButton = back;
                backWas = back.anchoredPosition;
            }
            // In the menu's own space: the panel's left edge, the title's middle.
            Vector3 left = own.InverseTransformPoint(panel.TransformPoint(new Vector3(panel.rect.xMin, 0f, 0f)));
            Vector3 mid = own.InverseTransformPoint(title.TransformPoint(title.rect.center));
            // By its arrow's left edge: the button's own left padding put BACK 60 px inside the list's edge.
            RectTransform arrow = back.Find("arrow") as RectTransform;
            RectTransform by = arrow != null ? arrow : back;
            Vector3 at = own.InverseTransformPoint(by.TransformPoint(new Vector3(by.rect.xMin, by.rect.center.y, 0f)));
            back.anchoredPosition += new Vector2(left.x - at.x, mid.y - at.y);
            backSet = back.anchoredPosition;
        }

        public static void RestoreWin()
        {
            UndoButtons();
            UndoButtonText();
            UndoCompact();
            UndoPositions();
            UndoWinText();
            WinBackdrops.Clear();
        }

        /// <summary>The win screen's panel (all but the flags), placed in front of the player by the plugin.</summary>
        public const string WinPane = "WinScreen";
        /// <summary>The win screen's trumpets and flags, one pane at each edge, held to the head.</summary>
        public const string WinFlagLeft = "WinFlagL", WinFlagRight = "WinFlagR";
        // A subtree MeasureMeshes leaves out (the win screen's flags, measured on their own).
        static Transform measureSkip;
        // Renderers MeasureMeshes took for backdrops (larger than most of the screen, or Besiege's
        // "DarkBG" material) while collectBackdrops is set: hidden when the panel is drawn.
        static List<Renderer> collectBackdrops;
        public static readonly List<Renderer> WinBackdrops = new List<Renderer>();
        /// <summary>The win screen's trumpets and flags (under FLAGS): hidden in every render but their own panes'.</summary>
        public static readonly List<Renderer> WinFlagParts = new List<Renderer>();
        /// <summary>The trumpets and flags' parent, while the win screen shows.</summary>
        public static Transform WinFlags;
        const float WinBorder = 56f;   // pixels of card round the panel's parts
        // Subtrees MeasureMeshes leaves out besides measureSkip (the win screen's buttons).
        static readonly List<Transform> skipMore = new List<Transform>();
        /// <summary>
        /// Parts of the win screen drawn on its own bars that the card replaces or that stand at
        /// the view's edges instead: the dark bars behind it ("BACKGROUND", the "DarkBG" material)
        /// and the flags beside "SUCCESS!" (FlagL, FlagR).
        /// </summary>
        static bool IsWinBackdropPart(Renderer r)
        {
            if (r.sharedMaterial != null && r.sharedMaterial.name.StartsWith("DarkBG")) return true;
            string n = VrName.Of(r.transform);
            return n == "BACKGROUND" || n == "FlagL" || n == "FlagR";
        }

        static int testWinStage;
        static float testWinShown = -1f, testWinResume;
        static int testWinAgain = (int)VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_WIN_AGAIN") ?? "", 0f);
        static float testWinNext;

        // Wins the level as a player does: starts the simulation (the play button), then reports
        // every objective met, so Besiege's own WinCondition.Update shows its win screen with the
        // stamp, the figures and the buttons. Visible forced on only if that has not come up in 20 s.
        static void TestWin(WinScreen win)
        {
            // BESIEGEVR_TEST_WIN_AGAIN=<n>: 8 s after each win the simulation is stopped (the play
            // button again) and, 4 s later, won again, n more times: the screen must look the same.
            if (win.Visible)
            {
                if (testWinShown < 0f)
                {
                    testWinShown = Time.unscaledTime;
                    VrLog.Info("test: win: screen up (" + (testWinAgain + 1) + " left to go)");
                }
                if (testWinAgain > 0 && Time.unscaledTime > testWinShown + 8f)
                {
                    testWinAgain--;
                    testWinShown = -1f;
                    testWinStage = 0;
                    testWinResume = Time.unscaledTime + 4f;
                    PlayButton stop = Object.FindObjectOfType<PlayButton>();
                    if (stop != null) { stop.OnClicked(); stop.OnClickReleased(); }
                    VrLog.Info("test: win: stopped the simulation; visible now " + win.Visible);
                }
                return;
            }
            if (Time.timeSinceLevelLoad < testWinAt || Time.unscaledTime < testWinResume) return;
            try
            {
                WinCondition wc = WinCondition.Instance != null ? WinCondition.Instance : Object.FindObjectOfType<WinCondition>();
                if (testWinStage == 0)
                {
                    testWinStage = 1;
                    testWinNext = Time.timeSinceLevelLoad + 20f;
                    PlayButton play = Object.FindObjectOfType<PlayButton>();
                    VrLog.Info("test: win: play button " + (play != null) + ", win condition " + (wc != null) + (wc != null ? ", objectives " + wc.objectiveObjectCount : ""));
                    // Its click (OnActivation) starts the simulation; Play() only swaps the icon.
                    if (play != null) { play.OnClicked(); play.OnClickReleased(); }
                    return;
                }
                if (testWinStage == 1 && wc != null) WinCondition.currentObjsCompleted = wc.objectiveObjectCount;
                if (testWinStage == 1 && Time.timeSinceLevelLoad >= testWinNext)
                {
                    testWinStage = 2;
                    VrLog.Info("test: win: no win screen after 20 s (simulating " + StatMaster.levelSimulating + "), forcing Visible");
                    const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                    typeof(WinScreen).GetProperty("Visible", all).GetSetMethod(true).Invoke(win, new object[] { true });
                }
            }
            catch (System.Exception e)
            {
                testWinStage = 3;
                VrLog.Info("test: win attempt failed: " + e);
            }
        }

        static readonly float testWinAt = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_WIN") ?? "", 0f);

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

            /// <summary>Cuts off what a depth mask over a list's rows hides, when it spans this
            /// across: the mask counts as reaching on to the screen's edge on its side (it is shorter
            /// than the rows scrolled out); nothing is left if this lies wholly beyond its inner edge.</summary>
            public void Cut(Bounds2 other)
            {
                if (!any || !other.any || other.xMin > xMin + 1f || other.xMax < xMax - 1f) return;
                bool below = (other.yMin + other.yMax) * 0.5f < Screen.height * 0.5f;   // y up
                if (below)
                {
                    if (yMax <= other.yMax) any = false;
                    else yMin = Mathf.Max(yMin, other.yMax);
                }
                else
                {
                    if (yMin >= other.yMin) any = false;
                    else yMax = Mathf.Min(yMax, other.yMin);
                }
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
