using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Owns the VR frame. Each frame: ask the plugin for poses, render both eyes through the
    /// game's own camera stack, render the game's interface into a full-size texture, and have
    /// the compositor paint the window with the eyes and each menu packed into the space left
    /// over (VrLayout, VrAtlas), then hand the frame to the plugin (VrNative).
    ///
    /// Eyes and interface render at end of frame, after the game has placed its cameras, by
    /// pointing each camera at a texture and calling Render; the cameras are put back at once,
    /// so the game never sees the change. The compositor shows them during the next frame and
    /// hands them over with the pose they were rendered at.
    ///
    /// The interface keeps rendering to the whole window as well, underneath: Unity sends
    /// legacy mouse events (Besiege's mesh menus) only through cameras rendering to the screen.
    /// </summary>
    public class VrRig : MonoBehaviour
    {
        public static VrRig Instance;

        public VrLink Link;
        public bool Active { get { return active; } }

        VrPanel panel;
        VrLayout layout;
        readonly VrPointer pointer = new VrPointer();
        readonly VrPace pace = new VrPace();
        readonly VrTitleFx titleFx = new VrTitleFx();
        readonly VrCloseButtons closeButtons = new VrCloseButtons();
        readonly VrSliderLines sliderLines = new VrSliderLines();
        readonly VrSubButtons subButtons = new VrSubButtons();
        readonly VrKeyMenu keyMenu = new VrKeyMenu();
        readonly VrKeyboard keyboard = new VrKeyboard();

        // The other hand's menu button is Escape (the plugin), which closes Besiege's windows. Where
        // Escape does nothing it presses the screen's own back button, as a click on it does: on a
        // world's islands the back arrow (`HUD Cam/BackArrow`, a StartGameButton); on the title's
        // sandboxes and expansions views (the title scene, moved by PlanetSandboxToggler) its
        // `backToPlanetObject`; on the multiverse screen its BACK (`Canvas/MultiverseMenu/CloseButton`).
        bool otherMenuWas;
        StartGameButton backArrow;
        PlanetSandboxToggler toggler;
        GameObject backToPlanet;
        UnityEngine.UI.Button multiverseBack;
        int backScene = -1;

        void MenuBack(uint pad)
        {
            int hand = VrSettings.LeftHanded ? 1 : 0;
            bool menu = VrPad.Held(pad, hand, 5);
            bool pressed = menu && !otherMenuWas;
            otherMenuWas = menu;
            if (pressed) MenuBack();
        }

        /// <summary>The screen's back button, where Escape does nothing (the test command `back`).</summary>
        public void MenuBack()
        {
            if (VrPanes.ModalOpen || StartGameButton.isLoadingLevel) return;
            if (backScene != SceneLoads)
            {
                // Looked up once a scene.
                backScene = SceneLoads;
                GameObject b = GameObject.Find("HUD Cam/BackArrow");
                backArrow = b != null ? b.GetComponent<StartGameButton>() : null;
                toggler = Object.FindObjectOfType<PlanetSandboxToggler>();
                backToPlanet = null;
                if (toggler != null)
                {
                    System.Reflection.FieldInfo f = typeof(PlanetSandboxToggler).GetField("backToPlanetObject",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    backToPlanet = f != null ? f.GetValue(toggler) as GameObject : null;
                }
                GameObject mb = GameObject.Find("Canvas/MultiverseMenu/CloseButton");
                multiverseBack = mb != null ? mb.GetComponent<UnityEngine.UI.Button>() : null;
            }
            if (IslandsShown() && backArrow != null && backArrow.gameObject.activeInHierarchy)
            {
                VrLog.Info("menu button: back to the title");
                backArrow.OnClicked();
                backArrow.OnClickReleased();
                return;
            }
            if (backToPlanet != null && backToPlanet.activeInHierarchy)
            {
                ClickBehaviour click = backToPlanet.GetComponentInChildren<ClickBehaviour>();
                VrLog.Info("menu button: back to the planet (" + (click != null ? VrName.Of(click.gameObject) : "no button") + ")");
                if (click != null)
                {
                    // By message: the subclass's OnClicked (SandboxToggleButton) whether or not it overrides.
                    click.gameObject.SendMessage("OnClicked", SendMessageOptions.DontRequireReceiver);
                    click.gameObject.SendMessage("OnClickReleased", SendMessageOptions.DontRequireReceiver);
                }
                return;
            }
            if (multiverseBack != null && multiverseBack.gameObject.activeInHierarchy && multiverseBack.interactable)
            {
                VrLog.Info("menu button: back from the multiverse");
                multiverseBack.onClick.Invoke();
            }
        }

        /// <summary>Shows or hides the VR keyboard (the test command `keyboard`).</summary>
        public void ToggleKeyboard() { keyboard.Toggle(); }
        // BESIEGEVR_TRACE_HOVER: every 2 s, the block Besiege has under the mouse, whether it
        // thinks a menu covers the mouse (AddPiece.hudOccluding), and the mouse: for the hover
        // highlight in build mode.
        static readonly System.Reflection.FieldInfo hudOccluding = typeof(AddPiece).GetField("hudOccluding",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        string traceHover;
        float nextHoverTrace;

        void TraceHover()
        {
            if (traceHover == null) traceHover = System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_HOVER") ?? "";
            if (traceHover.Length == 0 || Time.unscaledTime < nextHoverTrace) return;
            nextHoverTrace = Time.unscaledTime + 2f;
            AddPiece ap = Object.FindObjectOfType<AddPiece>();
            if (ap == null) return;
            BlockBehaviour b = ap.HoveredBlock;
            VrLog.Info("hover: block " + (b != null ? b.name : "none") + ", hud occluding " + (hudOccluding != null ? hudOccluding.GetValue(ap) : "?")
                       + ", over uGUI " + (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
                       + ", mouse " + Input.mousePosition);
            DestructionBar db = Object.FindObjectOfType<DestructionBar>();
            WinCondition wc = WinCondition.Instance;
            if (db != null)
                VrLog.Info("progress: bar percent " + db.percent + " full " + db.fullPercent + " active " + db.gameObject.activeInHierarchy
                           + " isMP " + StatMaster.isMP + " simulating " + StatMaster.levelSimulating
                           + (wc != null ? ", win: toWin " + wc.percentageToWin + " objects " + wc.objectiveObjectCount + "/" + wc.fullObjectiveObjectCount
                              + " completion " + wc.completion : ", no WinCondition"));
            // BESIEGEVR_TRACE_HOVER=buttons: where each tool button's collider is on the screen, in
            // the game's pixels (the window shows the packed menus, not where the game has them).
            // Not while a level loads: what the bars hold then is still being set up.
            if (Application.isLoadingLevel || (lastLoadingAt > 0f && Time.realtimeSinceStartup - lastLoadingAt < 5f)) return;
            if (traceHover.Contains("buttons"))
            {
                // Both bars, nested buttons too (set on ground, the skins); spaces in names as '_'.
                System.Text.StringBuilder sb = new System.Text.StringBuilder("tool buttons:");
                foreach (string bar in new string[] { "HUD/TopBar", "HUD/BottomBar" })
                {
                    GameObject top = GameObject.Find(bar);
                    if (top == null) continue;
                    foreach (Collider c in top.GetComponentsInChildren<Collider>())
                    {
                        if (!c.enabled) continue;
                        Camera cam = VrPanes.CameraFor(c.gameObject.layer);
                        if (cam == null) continue;
                        Vector3 p = cam.WorldToScreenPoint(c.bounds.center);
                        sb.Append(" " + (c.transform.parent != null ? c.transform.parent.name.Replace(' ', '_') + "/" : "") + c.name.Replace(' ', '_') + "@" + Mathf.RoundToInt(p.x) + "," + Mathf.RoundToInt(Screen.height - p.y));
                    }
                }
                VrLog.Info(sb.ToString());
            }
            // BESIEGEVR_TRACE_HOVER=blocks: where each block button of the bar is, and every raised
            // part: what it draws (Content) and the tile it gets (Rect), in the game's pixels.
            if (traceHover.Contains("blocks"))
            {
                GameObject bottom = GameObject.Find("HUD/BottomBar");
                if (bottom == null) return;
                System.Text.StringBuilder sb = new System.Text.StringBuilder("block buttons:");
                foreach (BlockButtonControl bb in bottom.GetComponentsInChildren<BlockButtonControl>())
                {
                    Collider c = bb.GetComponent<Collider>();
                    if (c == null || !c.enabled) continue;
                    Camera cam = VrPanes.CameraFor(c.gameObject.layer);
                    if (cam == null) continue;
                    Vector3 p = cam.WorldToScreenPoint(c.bounds.center);
                    sb.Append(" " + VrName.Of(bb) + "@" + Mathf.RoundToInt(p.x) + "," + Mathf.RoundToInt(Screen.height - p.y));
                }
                VrLog.Info(sb.ToString());
                sb = new System.Text.StringBuilder("raised:");
                foreach (VrFanUi.Raised r in fanUi.RaisedParts)
                    sb.Append(" " + r.Name + " content " + r.Content + " tile " + r.Rect);
                VrLog.Info(sb.ToString());
            }
        }

        string testKnob;   // BESIEGEVR_TEST_KNOB: degrees a second the time knob turns, held, for a test
        readonly VrLinkNotice linkNotice = new VrLinkNotice();
        readonly VrFanUi fanUi = new VrFanUi();
        readonly VrPreview preview = new VrPreview();
        readonly VrNoDrag noDrag = new VrNoDrag();
        readonly VrHands hands = new VrHands();
        List<VrPane> panes = new List<VrPane>();
        Camera compositor;
        readonly RenderTexture[] eyeTextures = new RenderTexture[2];
        readonly Rect[] eyeRects = new Rect[2];
        RenderTexture uiTexture;
        bool haveUi;
        int uiFrame;

        // `vr stats`: CPU milliseconds per part, averaged since the last call.
        readonly System.Diagnostics.Stopwatch timer = new System.Diagnostics.Stopwatch();
        double eyesMs, uiMs, detectMs, frameSeconds;
        int statFrames, uiRenders;
        // Frame pacing for the stutter (docs/STUTTER.md): shortest and longest frame, frames over
        // 1.5 times the target, and garbage collections, since the last stats.
        float frameMin = float.MaxValue, frameMax;
        int frameLong, gcAtStats = -1;
        readonly Dictionary<string, int> paneFrames = new Dictionary<string, int>();
        readonly List<string> paneNames = new List<string>();
        uint renderedPoseId;
        bool haveEyes;
        readonly List<Camera> stack = new List<Camera>();
        readonly List<Camera> uiStack = new List<Camera>();
        readonly List<Vector3> savedPosition = new List<Vector3>();
        readonly List<Quaternion> savedRotation = new List<Quaternion>();
        readonly List<Rect> savedRect = new List<Rect>();
        readonly List<float> savedFov = new List<float>();
        readonly List<VrPane> apart = new List<VrPane>();
        readonly List<Transform> apartMenus = new List<Transform>();
        readonly List<Transform> unpackedMenus = new List<Transform>();
        readonly VrConfetti confetti = new VrConfetti();   // present but not packed (an important window is open)
        readonly List<Renderer> hiddenMenus = new List<Renderer>();
        RenderTexture apartTexture;
        readonly Dictionary<string, Rect> uiRects = new Dictionary<string, Rect>();  // menu rectangles as last rendered
        bool active;

        // Screen mode: a scene with no perspective game camera -- the title screen, its
        // settings, loading screens -- has no world to stand in. The whole game window is then
        // shown as one floating screen (the "GameView" menu), the controller ray drives the
        // mouse on it, and the eyes shrink to nothing and show black.
        bool screenMode;

        // Title mode: the title screen is a 3D scene seen through an orthographic camera. The
        // eyes draw it in perspective from a point behind that camera, scaled so its view
        // fills a space in front of the player, instead of falling back to screen mode.
        Camera titleCamera;
        float titleDepth = -1f;   // how deep the title's scene sits in front of its camera, smoothed, scene units

        // Where each camera in the stack draws from: in title mode the planets and the nearer
        // menu layer (logo, buttons) each have their own anchor; elsewhere all share one.
        readonly List<Vector3> camAnchorPos = new List<Vector3>();
        readonly List<Quaternion> camAnchorRot = new List<Quaternion>();
        readonly List<float> camScale = new List<float>();
        readonly List<float> camExtraFar = new List<float>();
        readonly List<Vector3> aimOrigins = new List<Vector3>();
        readonly List<Quaternion> aimRotations = new List<Quaternion>();
        string lastStackNames = "";
        int seenRecenters = -1;

        /// <summary>The flat game view is shown as a menu: by setting, or because of screen mode.</summary>
        bool GameViewShown
        {
            get { return VrSettings.GameView || screenMode; }
        }
        bool loggedFirstFrame;
        bool warnedNoCamera;
        bool runInBackgroundBefore;
        Material opaque;
        bool warnedNoOpaque;

        // Tracking-space origin set by recentring: head position and heading.
        bool haveOrigin;
        Vector3 originPosition;
        float originYaw;

        // The world pointer's ray as last applied, for `vr pick`.
        Vector3 aimOrigin;
        Quaternion aimRotation = Quaternion.identity;

        static readonly Rect Whole = new Rect(0f, 0f, 1f, 1f);

        /// <summary>Cameras this mod adds, which must never be posed, nested or rendered as eyes.</summary>
        public static bool IsOwnCamera(Camera c)
        {
            return Instance != null && (c == Instance.compositor || c == Instance.nearCamera || Instance.panel.IsOwn(c));
        }

        /// <summary>A camera the world pointer holds: its viewport is the pointer's square.</summary>
        public static bool PointerHolds(Camera c)
        {
            return Instance != null && Instance.pointer.Holds(c);
        }

        /// <summary>
        /// A game camera that belongs in the eyes: perspective, drawing to the screen,
        /// and drawing something (mask 0 = only a screen effect, like the editor's blur).
        /// </summary>
        public static bool IsEyeCamera(Camera c)
        {
            // A camera the world pointer holds has mask 0 between frames but is still an eye camera.
            bool draws = c.cullingMask != 0 || (Instance != null && Instance.pointer.Holds(c));
            bool ortho = Instance != null ? Instance.pointer.IsOrthographic(c) : c.orthographic;
            return c.targetTexture == null && !ortho && draws && !IsOwnCamera(c)
                   && !VrSettings.IsExcluded(c.name);
        }

        /// <summary>
        /// A camera that shows the world the player stands in: an eye camera, or in title mode
        /// one of the title's orthographic cameras. These get the pointer's viewport (VrPanel).
        /// </summary>
        public static bool IsWorldCamera(Camera c)
        {
            if (IsEyeCamera(c)) return true;
            Camera title = Instance != null ? Instance.titleCamera : null;
            return title != null && c.targetTexture == null && !IsOwnCamera(c) && SameView(c, title);
        }

        static bool MouseHeld()
        {
            return Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);
        }

        /// <summary>Picking follows a controller: only with the flat game view hidden, which it replaces.</summary>
        bool Pointing()
        {
            return active && !GameViewShown && (Link.PointerActive || AimTest() != null);
        }

        /// <summary>Test command `aim <object>`: BESIEGEVR_AIM_AT's object changed while the game runs.</summary>
        public void SetAimTest(string name) { aimTest = name; }

        // BESIEGEVR_AIM_AT: the world pointer aims from the head at the object of that name, for
        // tests without a tracked controller (park the mouse on the pointer pixel by hand).
        static string aimTest;
        static string AimTest()
        {
            if (aimTest == null) aimTest = System.Environment.GetEnvironmentVariable("BESIEGEVR_AIM_AT") ?? "";
            return aimTest.Length > 0 ? aimTest : null;
        }
        float nextAimLog;

        void Awake()
        {
            Instance = this;
            Link = new VrLink();
            panel = new VrPanel();
            layout = new VrLayout();
            Camera.onPreCull += QuietPreCull;
            Camera.onPostRender += QuietPostRender;
            StartCoroutine(EndOfFrame());
        }

        // Interface cameras drawing to the window: everything they draw there is painted over
        // by the compositor. Unity's legacy mouse events need them enabled, on the screen, with
        // their own culling mask -- but only outside rendering. So cull nothing for the render
        // itself and put the mask straight back. Renders into the interface texture are untouched.
        readonly List<Camera> quieted = new List<Camera>();
        readonly List<int> quietedMasks = new List<int>();

        void QuietPreCull(Camera c)
        {
            if (!active || VrSettings.ScreenInterface || c.targetTexture != null || c.cullingMask == 0) return;
            if (c == compositor || IsEyeCamera(c)) return;
            if (GameViewShown && !panel.IsOwn(c)) return;
            quieted.Add(c);
            quietedMasks.Add(c.cullingMask);
            c.cullingMask = 0;
        }

        void QuietPostRender(Camera c)
        {
            int i = quieted.IndexOf(c);
            if (i < 0) return;
            c.cullingMask = quietedMasks[i];
            quieted.RemoveAt(i);
            quietedMasks.RemoveAt(i);
        }


        void OnApplicationQuit()
        {
            VrNative.Shutdown();   // ends the headset session the way the runtime wants
        }

        void OnDestroy()
        {
            Camera.onPreCull -= QuietPreCull;
            Camera.onPostRender -= QuietPostRender;
            pointer.Release();
            hands.Destroy();
            confetti.Destroy();
            preview.Release();
            panel.Restore();
            ReleaseTextures();
            if (compositor != null) Destroy(compositor.gameObject);
            if (Instance == this) Instance = null;
        }

        // The fan rearranges the game's toolbars after the game has placed them this frame: just
        // before the first camera draws, since the block bar is re-placed by the game in its own
        // late updates (a LateUpdate here moved the top bar but not the block bar).
        int fanFrame = -1;
        // The fan only while VR runs: without a headset Besiege's own bars stay as they are, and
        // VR stopping puts them back (SetActive).
        bool fanShown;

        void OnEnable()
        {
            Camera.onPreCull += FanBeforeDraw;
            Camera.onPreRender += FanPreRender;
            Camera.onPostRender += FanPostRender;
        }

        void OnDisable()
        {
            Camera.onPreCull -= FanBeforeDraw;
            Camera.onPreRender -= FanPreRender;
            Camera.onPostRender -= FanPostRender;
        }

        void FanPreRender(Camera c)
        {
            if (!fanShown) return;
            try
            {
                double profAt = VrProf.Now();
                fanUi.BeforeRender(c);
                VrProf.Add("fan.prerender", profAt);
            }
            catch (System.Exception e)
            {
                VrLog.Warn("fan failed, switched off: " + e);
                VrSettings.FanUi = false;
                fanUi.Restore();
            }
        }

        void FanPostRender(Camera c)
        {
            if (!fanShown) return;
            try
            {
                double profAt = VrProf.Now();
                fanUi.AfterRender(c);
                VrProf.Add("fan.postrender", profAt);
            }
            catch (System.Exception e)
            {
                VrLog.Warn("fan failed, switched off: " + e);
                VrSettings.FanUi = false;
                fanUi.Restore();
            }
        }

        void FanBeforeDraw(Camera c)
        {
            if (Time.frameCount == fanFrame) return;
            fanFrame = Time.frameCount;
            if (!active) return;
            fanShown = true;
            try
            {
                double profAt = VrProf.Now();
                fanUi.Apply();
                VrProf.Add("fan.apply", profAt);
            }
            catch (System.Exception e)
            {
                VrLog.Warn("fan failed, switched off: " + e);
                VrSettings.FanUi = false;
                fanUi.Restore();
            }
        }

        void Update()
        {
            // Runs from the title screen on: a fault switches VR off once, cleanly, rather than
            // throwing every frame.
            try
            {
                VrConsole.TryRegister();
                VrNative.Tick();
                TimeSceneLoads();
                TestHooks();
                VrPad.TestMultiplayer();
                VrTestCommands.Poll(this);
                Frame();
            }
            catch (System.Exception e)
            {
                VrLog.Warn("frame failed, VR switched off: " + e);
                VrSettings.Enabled = false;
                if (active) SetActive(false);
            }
        }

        // For testing without clicking (docs/TESTING.md): BESIEGEVR_LOAD_LEVEL loads a scene (its
        // name or build index) 20 s after the start; BESIEGEVR_STATS_EVERY logs `vr stats` every
        // so many seconds.
        bool testStarted;
        float traceUntil;
        float nextUiClick;
        readonly List<string> uiClicked = new List<string>();
        string traced = "";
        float traceStart = -1f;

        // After a test click: every frame slower than 50 ms and every change of scene or loading flags.
        void TraceLoading(float now)
        {
            if (traceStart < 0f) traceStart = now;
            string state = Application.loadedLevelName + " isLoadingLevel=" + Application.isLoadingLevel
                           + " entryLoading=" + BesiegeEntryPoint.loadingLevel + " startButton=" + StartGameButton.isLoadingLevel;
            if (state != traced || Time.unscaledDeltaTime > 0.05f)
                VrLog.Info("trace +" + (now - traceStart).ToString("F2") + " s: " + state + ", frame "
                           + (Time.unscaledDeltaTime * 1000f).ToString("F0") + " ms");
            traced = state;
        }
        bool dumped;
        float statsEvery;
        float nextStats;

        bool wasLoading;
        float lastLoadingAt = -1f;
        float loadingSince;

        bool Loading()
        {
            // Unity's own flag covers the asynchronous load itself; Besiege's title buttons fade out
            // first and its entry point starts a server after (the level editor).
            // Measured (level editor, flat): the button's flag for a frame, 1.2 s of fade with no flag
            // at all, then 10 s of asynchronous load. Held 1.5 s past the last flag to bridge the fade.
            bool flagged = Application.isLoadingLevel || BesiegeEntryPoint.loadingLevel || StartGameButton.isLoadingLevel;
            if (flagged) lastLoadingAt = Time.realtimeSinceStartup;
            bool now = flagged || (lastLoadingAt > 0f && Time.realtimeSinceStartup - lastLoadingAt < 1.5f);
            if (now != wasLoading)
            {
                if (now) loadingSince = Time.realtimeSinceStartup;
                else VrLog.Info("scene loading took " + (Time.realtimeSinceStartup - loadingSince).ToString("F2") + " s");
                wasLoading = now;
            }
            return now;
        }

        // How long the frame that loaded a scene took: Application.LoadLevel blocks it whole.
        string lastScene = "";
        float lastUpdateAt;
        /// <summary>Counts scene changes. Besiege's scene numbers repeat: the title after the
        /// multiverse has the title's number, and a lookup "once a scene" by that number found the
        /// destroyed objects of the first title.</summary>
        public static int SceneLoads;

        void TimeSceneLoads()
        {
            float now = Time.realtimeSinceStartup;
            string scene = Application.loadedLevelName;
            if (Application.isLoadingLevel || BesiegeEntryPoint.loadingLevel || StartGameButton.isLoadingLevel || scene != lastScene)
                settledSince = now;
            if (scene != lastScene)
            {
                SceneLoads++;
                if (lastScene.Length > 0)
                    VrLog.Info("scene " + scene + " loaded: that frame took " + (now - lastUpdateAt).ToString("F2") + " s");
                lastScene = scene;
            }
            lastUpdateAt = now;
        }

        string clickLevel;
        float islandsSince;
        // Since when the scene has been loaded with no loading flag up: test hooks start once a
        // scene other than INITIALISER has been settled BESIEGEVR_TEST_SETTLE seconds (default 1).
        float settledSince;
        float settleFor = -1f;

        bool SceneSettled(float now)
        {
            if (settleFor < 0f) settleFor = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_SETTLE") ?? "", 1f);
            return Application.loadedLevelName != "INITIALISER" && lastScene.Length > 0 && now - settledSince >= settleFor;
        }

        void TestHooks()
        {
            float now = Time.realtimeSinceStartup;
            if (!testStarted && SceneSettled(now))
            {
                testStarted = true;
                VrLog.Info("test: started in " + Application.loadedLevelName);
                string level = System.Environment.GetEnvironmentVariable("BESIEGEVR_LOAD_LEVEL");
                string island = System.Environment.GetEnvironmentVariable("BESIEGEVR_CLICK_ISLAND");
                if (!string.IsNullOrEmpty(island))
                {
                    // As a click on a title island would: Besiege's own path to that scene.
                    IslandController[] all = Resources.FindObjectsOfTypeAll<IslandController>();
                    VrLog.Info("test: " + all.Length + " islands in " + Application.loadedLevelName);
                    foreach (IslandController c in all)
                        VrLog.Info("test: island " + c.name + " loads " + c.levelToLoad + (c.gameObject.activeInHierarchy ? "" : " (inactive)"));
                    foreach (IslandController c in all)
                        if (c.levelToLoad == island && c.gameObject.activeInHierarchy)
                        {
                            VrLog.Info("test: clicking the island for " + island);
                            c.onlyLoadOnHover = false;
                            c.OnClickReleased();
                            traceUntil = now + 40f;
                        }
                    if (island == "LevelEditor")
                        foreach (StartLevelEditor e in Object.FindObjectsOfType<StartLevelEditor>())
                        {
                            VrLog.Info("test: opening the level editor (" + e.name + ")");
                            e.LoadLevel();
                            traceUntil = now + 40f;
                            break;
                        }
                    foreach (StartGameButton b in Resources.FindObjectsOfTypeAll<StartGameButton>())
                    {
                        VrLog.Info("test: start button " + b.name + " loads " + b.levelToLoad + (b.gameObject.activeInHierarchy ? "" : " (inactive)"));
                        if (b.levelToLoad != island || !b.gameObject.activeInHierarchy || traceUntil > now) continue;
                        VrLog.Info("test: clicking " + b.name);
                        b.OnClickReleased();
                        traceUntil = now + 40f;
                    }
                }
                else if (!string.IsNullOrEmpty(level))
                {
                    VrLog.Info("test: loading " + level);
                    int index;
                    if (int.TryParse(level, out index)) Application.LoadLevel(index);
                    else Application.LoadLevel(level);
                }
                statsEvery = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_STATS_EVERY") ?? "", 0f);
                nextStats = now + statsEvery;
            }
            // BESIEGEVR_CLICK_LEVEL: on a world's islands, the level of that name (its object, as
            // "Cottage"), clicked as the player would, BESIEGEVR_CLICK_LEVEL_AFTER seconds (default 3)
            // after the islands load.
            if (clickLevel == null) clickLevel = System.Environment.GetEnvironmentVariable("BESIEGEVR_CLICK_LEVEL") ?? "";
            if (clickLevel.Length > 0 && Application.loadedLevelName.StartsWith("LevelSelect"))
            {
                if (islandsSince == 0f) islandsSince = now;
                if (now > islandsSince + VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_CLICK_LEVEL_AFTER") ?? "", 3f))
                    foreach (LoadALevel l in Object.FindObjectsOfType<LoadALevel>())
                        if (l.name == clickLevel)
                        {
                            VrLog.Info("test: clicking level " + l.name + " (scene " + l.levelToLoad + ")");
                            clickLevel = "";
                            l.OnClickReleased();
                            break;
                        }
            }
            // BESIEGEVR_DUMP_TREE: roots to list, ';'-separated ("cameras" for the cameras, "colliders" for every enabled collider), at
            // BESIEGEVR_DUMP_AT seconds (default 30).
            if (!dumped && now > VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_DUMP_AT") ?? "", 30f))
            {
                dumped = true;
                if (System.Environment.GetEnvironmentVariable("BESIEGEVR_DUMP_PREFABS") != null) VrCommands.DumpPrefabs();
                if (System.Environment.GetEnvironmentVariable("BESIEGEVR_DUMP_FIELDS") != null) VrRulers.Dump();
                string dump = System.Environment.GetEnvironmentVariable("BESIEGEVR_DUMP_TREE");
                DumpTrees(dump);
            }
            if (now < traceUntil) TraceLoading(now);
            // "?~path" in BESIEGEVR_CLICK_UI: held hovered from then on (its tip shows), every frame.
            for (int hv = 0; hv < uiHovered.Count; hv++)
                if (uiHovered[hv] != null)
                {
                    uiHovered[hv].SendMessage("OnMouseOver", SendMessageOptions.DontRequireReceiver);
                    uiHovered[hv].SendMessage("OnCursorOver", SendMessageOptions.DontRequireReceiver);
                }
            // BESIEGEVR_CLICK_UI: buttons to press, ';'-separated, in order, each once when it shows: uGUI
            // ones by onClick, Besiege's mesh ones by the mouse messages its ClickBehaviours take.
            // Not before the test hooks start (the scene settled), nor before BESIEGEVR_CLICK_AT seconds
            // since the game started if that is set; uiClicks also takes `click` commands (VrTestCommands).
            if (uiClicks == null) uiClicks = System.Environment.GetEnvironmentVariable("BESIEGEVR_CLICK_UI") ?? "";
            if (testStarted && uiClicks.Length > 0 && now > VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_CLICK_AT") ?? "", 0f) && now >= nextUiClick)
            {
                nextUiClick = now + 0.25f;
                string clicks = uiClicks;
                foreach (string name in clicks.Split(';'))
                {
                    if (name.Length == 0 || uiClicked.Contains(name)) continue;
                    clickWaiting = name;
                    bool hover = name[0] == '?';
                    string look = hover ? name.Substring(1) : name;
                    if (hover)
                    {
                        GameObject hg = null;
                        string htail = "/" + look.Substring(1);
                        foreach (Transform t in Object.FindObjectsOfType<Transform>())
                        {
                            if (!t.gameObject.activeInHierarchy) continue;
                            string path = "/" + t.name;
                            for (Transform u = t.parent; u != null && path.Length <= htail.Length; u = u.parent) path = "/" + u.name + path;
                            if (path.EndsWith(htail)) { hg = t.gameObject; break; }
                        }
                        if (hg == null) break;
                        VrLog.Info("test: hovering " + look);
                        uiClicked.Add(name);
                        uiHovered.Add(hg);
                        hg.SendMessage("OnMouseEnter", SendMessageOptions.DontRequireReceiver);
                        continue;
                    }
                    if (name[0] == '+')
                    {
                        // "+parent/child": switch on an inactive child (GameObject.Find sees only active ones).
                        int slash = name.LastIndexOf('/');
                        GameObject holder = slash > 1 ? GameObject.Find(name.Substring(1, slash - 1)) : null;
                        Transform child = holder != null ? holder.transform.Find(name.Substring(slash + 1)) : null;
                        if (child == null) break;   // in order: each waits for the one before
                        VrLog.Info("test: showing " + name.Substring(1));
                        uiClicked.Add(name);
                        child.gameObject.SetActive(true);
                        continue;
                    }
                    GameObject g = null;
                    if (name[0] == '~')
                    {
                        // "~Parent/child": an active object whose path ends so, anywhere.
                        string tail = "/" + name.Substring(1);
                        foreach (Transform t in Object.FindObjectsOfType<Transform>())
                        {
                            if (!t.gameObject.activeInHierarchy) continue;
                            string path = "/" + t.name;
                            for (Transform u = t.parent; u != null && path.Length <= tail.Length; u = u.parent) path = "/" + u.name + path;
                            if (path.EndsWith(tail)) { g = t.gameObject; break; }
                        }
                    }
                    else g = GameObject.Find(name);
                    if (g == null) break;   // in order: a tab's blocks show only once it is clicked
                    PrefabVisualUI picker = g != null ? g.GetComponent<PrefabVisualUI>() : null;
                    if (picker != null)
                    {
                        // A block's skin picker: opened as its tab's click would.
                        VrLog.Info("test: opening skin picker " + name);
                        uiClicked.Add(name);
                        picker.Open();
                        continue;
                    }
                    UnityEngine.UI.Toggle toggle = g != null ? g.GetComponent<UnityEngine.UI.Toggle>() : null;
                    if (toggle != null)
                    {
                        VrLog.Info("test: switching on " + name);
                        uiClicked.Add(name);
                        toggle.isOn = true;
                        continue;
                    }
                    UnityEngine.UI.Button b = g != null ? g.GetComponent<UnityEngine.UI.Button>() : null;
                    SimpleUIButton ui = g != null ? g.GetComponent<SimpleUIButton>() : null;
                    if (ui != null)
                    {
                        // Besiege's UIButton takes clicks from its own raycast in LateUpdate.
                        VrLog.Info("test: clicking UIButton " + name);
                        uiClicked.Add(name);
                        System.Reflection.MethodInfo fire = typeof(SimpleUIButton).GetMethod("_InvokeOnClick",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                        if (fire != null) fire.Invoke(ui, null);
                        // UIButtonExtended (symmetry's Placement, Select, Erase) acts on the press.
                        System.Reflection.MethodInfo down = ui.GetType().GetMethod("_InvokeOnDown",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        if (down != null) down.Invoke(ui, null);
                        continue;
                    }
                    if (b == null && ui == null && g.GetComponent<Collider>() == null && g.GetComponent<ClickBehaviour>() == null)
                    {
                        // A button whose collider is on a child (the block bar's category tabs).
                        Collider inner = g.GetComponentInChildren<Collider>();
                        if (inner != null) g = inner.gameObject;
                    }
                    if (b == null && g != null && (g.GetComponent<Collider>() != null || g.GetComponent<ClickBehaviour>() != null))
                    {
                        VrLog.Info("test: clicking " + name);
                        uiClicked.Add(name);
                        foreach (string m in new string[] { "OnMouseEnter", "OnMouseOver", "OnMouseDown", "OnMouseUp", "OnMouseUpAsButton", "OnClickReleased", "OnClicked" })
                            g.SendMessage(m, SendMessageOptions.DontRequireReceiver);
                        continue;
                    }
                    if (b == null || !b.IsInteractable()) continue;
                    VrLog.Info("test: pressing " + name);
                    uiClicked.Add(name);
                    b.onClick.Invoke();
                }
            }
            if (statsEvery > 0f && now >= nextStats)
            {
                nextStats = now + statsEvery;
                LogStats();
            }
        }

        /// <summary>BESIEGEVR_DUMP_TREE's roots, ';'-separated, logged now (also the `tree` test command).</summary>
        public void DumpTrees(string dump)
        {
            if (string.IsNullOrEmpty(dump)) return;
            foreach (string root in dump.Split(';'))
            {
                if (root == "buttons")
            {
                foreach (UnityEngine.UI.Button b in Object.FindObjectsOfType<UnityEngine.UI.Button>())
                {
                    string path = b.name;
                    for (Transform t = b.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                    VrLog.Info("button " + path + (b.IsInteractable() ? "" : " (not interactable)"));
                }
                continue;
            }
            if (root == "big")
            {
                // The largest renderers (sea, sky, backdrops), widest first in no order.
                foreach (Renderer r in Object.FindObjectsOfType<Renderer>())
                {
                    if (!r.enabled || Mathf.Max(r.bounds.size.x, r.bounds.size.z) < 20f) continue;
                    string path = r.name;
                    for (Transform t = r.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                    Material m = r.sharedMaterial;
                    VrLog.Info("dump: big " + r.GetType().Name + " L" + r.gameObject.layer + " " + path + " " + r.bounds
                               + " mat " + (m != null ? m.name + " / " + (m.shader != null ? m.shader.name : "?") : "none"));
                }
                continue;
            }
            if (root == "colliders")
            {
                // Every enabled collider in the scene: what can stop a pick.
                foreach (Collider col in Object.FindObjectsOfType<Collider>())
                {
                    if (!col.enabled) continue;
                    string path = col.name;
                    for (Transform t = col.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                    VrLog.Info("dump: collider " + col.GetType().Name + (col.isTrigger ? " trigger" : "") + " L" +
                               col.gameObject.layer + " " + path + " " + col.bounds);
                }
                continue;
            }
            if (root == "particles")
            {
                // Every particle system loaded, prefabs in memory too: effects to borrow.
                foreach (ParticleSystem ps in Resources.FindObjectsOfTypeAll<ParticleSystem>())
                {
                    Renderer r = ps.GetComponent<Renderer>();
                    Material m = r != null ? r.sharedMaterial : null;
                    VrLog.Info("dump: particles " + VrCommands.PathOf(ps.transform) + " scene=" + ps.gameObject.scene.IsValid()
                               + " mat " + (m != null ? m.name + " / " + (m.shader != null ? m.shader.name : "?") + " / " + (m.mainTexture != null ? m.mainTexture.name : "-") : "none")
                               + " life " + ps.startLifetime + " size " + ps.startSize + " speed " + ps.startSpeed + " rate " + ps.emission.rate.constantMax);
                }
                continue;
            }
            if (root == "audio")
            {
                // Every sound source loaded (prefabs in memory too) and every clip: sounds to borrow.
                foreach (AudioSource a in Resources.FindObjectsOfTypeAll<AudioSource>())
                    VrLog.Info("dump: audio " + VrCommands.PathOf(a.transform) + " scene=" + a.gameObject.scene.IsValid()
                               + " clip " + (a.clip != null ? a.clip.name + " " + a.clip.length.ToString("F2") + " s" : "none")
                               + " loop " + a.loop + " volume " + a.volume + " pitch " + a.pitch + " blend " + a.spatialBlend);
                foreach (AudioClip c in Resources.FindObjectsOfTypeAll<AudioClip>())
                    VrLog.Info("dump: clip " + c.name + " " + c.length.ToString("F2") + " s");
                continue;
            }
            if (root.StartsWith("meshes:"))
            {
                // Loaded meshes whose name holds that text (any case), with their size: what
                // a model could be copied from.
                string want = root.Substring(7).ToLowerInvariant();
                foreach (Mesh mesh in Resources.FindObjectsOfTypeAll<Mesh>())
                    if (mesh.name.ToLowerInvariant().Contains(want))
                        VrLog.Info("dump: mesh " + mesh.name + " " + mesh.vertexCount + " vertices, " + mesh.subMeshCount + " parts, bounds " + mesh.bounds.size.ToString("F2"));
                foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
                    if (go.name.ToLowerInvariant().Contains(want))
                    {
                        MeshFilter mf = go.GetComponent<MeshFilter>();
                        VrLog.Info("dump: object " + VrCommands.PathOf(go.transform) + " scene=" + go.scene.IsValid() + (mf != null && mf.sharedMesh != null ? " mesh " + mf.sharedMesh.name : ""));
                    }
                continue;
            }
            if (root.StartsWith("asset:"))
            {
                // Loaded objects of that name, scene or not (prefabs in memory).
                string want = root.Substring(6);
                int n = 0;
                foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
                    if (go.name == want && n++ < 3)
                    {
                        VrLog.Info("dump: asset " + want + " scene=" + go.scene.IsValid() + " parent=" + (go.transform.parent != null ? go.transform.parent.name : "-"));
                        VrCommands.DumpTree(go.transform, "");
                    }
                if (n == 0) VrLog.Info("dump: no asset " + want);
                continue;
            }
            if (root.StartsWith("type:"))
            {
                // Every object carrying a behaviour of that type (no loader, no blacklist).
                string type = root.Substring(5);
                foreach (MonoBehaviour mb in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
                    if (mb != null && mb.GetType().Name == type && mb.gameObject.scene.IsValid())
                    {
                        string path = mb.name;
                        for (Transform t = mb.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                        VrLog.Info("dump: " + type + " on " + path + (mb.gameObject.activeInHierarchy ? "" : " (inactive)"));
                        VrCommands.DumpTree(mb.transform, "");
                    }
                continue;
            }
            if (root == "cameras")
                {
                    VrCommands.Dump();
                    continue;
                }
                GameObject g = GameObject.Find(root);
                if (g != null) VrCommands.DumpTree(g.transform, "");
                else
                {
                    // Inactive, or a path GameObject.Find misses: every transform of that name.
                    bool found = false;
                    foreach (Transform t in Resources.FindObjectsOfTypeAll<Transform>())
                        if (t.name == root && t.gameObject.scene.IsValid())
                        {
                            found = true;
                            VrLog.Info("dump: " + root + " under " + (t.parent != null ? t.parent.name : "(root)") + (t.gameObject.activeInHierarchy ? "" : " (inactive)"));
                            VrCommands.DumpTree(t, "");
                        }
                    if (!found) VrLog.Info("dump: no " + root);
                }
            }
        }

        readonly List<GameObject> uiHovered = new List<GameObject>();
        string uiClicks;
        // BESIEGEVR_TEST_OFFSKINS: as if the pointing ray were on a bar off the skin list, for a
        // test that clicks a tool under the open list with the real mouse (testgame.sh xclick).
        static readonly bool testOffSkins = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_OFFSKINS") != null;
        string clickWaiting = "";

        /// <summary>True once every queued click is done; else the path waited for.</summary>
        public bool ClicksDone(out string waiting)
        {
            waiting = clickWaiting;
            if (string.IsNullOrEmpty(uiClicks)) return true;
            foreach (string name in uiClicks.Split(';'))
                if (name.Length > 0 && !uiClicked.Contains(name)) { waiting = name; return false; }
            return true;
        }

        /// <summary>Queues buttons to press or hover (BESIEGEVR_CLICK_UI's syntax), from a test command.</summary>
        public void QueueClicks(string paths)
        {
            if (uiClicks == null) uiClicks = System.Environment.GetEnvironmentVariable("BESIEGEVR_CLICK_UI") ?? "";
            uiClicks = uiClicks.Length > 0 ? uiClicks + ";" + paths : paths;
            foreach (string p in paths.Split(';')) uiClicked.Remove(p);
            nextUiClick = 0f;
        }

        /// <summary>Stops holding every hovered button (`?path` clicks).</summary>
        public void Unhover()
        {
            for (int i = 0; i < uiHovered.Count; i++)
                if (uiHovered[i] != null) uiHovered[i].SendMessage("OnMouseExit", SendMessageOptions.DontRequireReceiver);
            uiHovered.Clear();
        }

        /// <summary>Takes queued paths out again (a test command that failed): clicks are pressed in
        /// order, and one that never matches would hold back every later one.</summary>
        public void DropClicks(string paths)
        {
            if (string.IsNullOrEmpty(uiClicks)) return;
            List<string> keep = new List<string>(uiClicks.Split(';'));
            foreach (string p in paths.Split(';')) keep.Remove(p);
            uiClicks = string.Join(";", keep.ToArray());
        }

        /// <summary>Forgets which queued clicks were done, so the same path can be pressed again.</summary>
        public void ForgetClicks()
        {
            uiClicked.Clear();
            uiClicks = "";
        }

        void Frame()
        {
            VrProf.EndFrame(Time.unscaledDeltaTime, pace.Target > 0 ? 1.5f / pace.Target : 0f);
            HandleKeys();
            bool world = HasWorldCamera();
            Camera title = world || !VrSettings.Title3D ? null : FindTitleCamera();
            bool screen = !world && title == null;
            if ((screen != screenMode || (title != null) != (titleCamera != null)) && active)
                VrLog.Info(screen ? "screen mode: no world camera in " + Application.loadedLevelName + ", showing the game as a screen"
                           : title != null ? "title mode: " + title.name + " (orthographic, size " + title.orthographicSize
                                             + ") drawn in 3D"
                           : "world camera found: back to standing in the game");
            screenMode = screen;
            titleCamera = title;
            int recommended = Mathf.RoundToInt(Mathf.Max(Link.RecommendedWidth, Link.RecommendedHeight) * VrSettings.Supersample);
            // Screen mode needs no picture in the eyes: keep them tiny, so the screen gets the window.
            if (screenMode) recommended = 64;
            layout.Compute(Screen.width, Screen.height, Link.EyeAspect(), VrSettings.UiReserve, VrSettings.EyeScale, recommended);
            fanUi.Windows.Clear();   // only while VR shows them; on the monitor the bars are on top
            if (active)
            {
                if (!haveOrigin) Recenter(true);
                timer.Reset();
                timer.Start();
                linkNotice.Update();
                VrProf.Start();
                panes = VrPanes.Detect(new Rect(0f, 0f, Screen.width, Screen.height), GameViewShown, titleCamera != null || DlcIslands());
                // On the screen every menu is already in the picture; separate copies would cover it.
                if (screenMode) panes.RemoveAll(IsNotGameView);
                // The world pointer's pixel first: raised parts come and go with the pointer, and
                // moving its pixel with them made the block ghost flicker.
                // Not while a mouse button is held: Besiege starts a box selection when the cursor
                // travels Screen.height / 80 with the button down (SelectionTool), and deselects
                // everything; a menu opening over the pixel during a held trigger would do that.
                else if (!MouseHeld()) layout.PlacePointer(panes);
                HoldZoom(!screenMode && MouseOnMenu());
                VrProf.Mark("detect");
                fanUi.ClearHoverMenus();
                VrFanUi.RayOffSkins = (Link.Flags & VrLink.FlagOnBar) != 0 && (Link.Flags & VrLink.FlagOnSkins) == 0 || testOffSkins;
                foreach (VrPane p in panes)
                {
                    // Not while a ray is on a bar (flag from the plugin): the win screen covers the tools
                    // in the game window, and its rectangle took their clicks away while simulating.
                    if (VrPanes.IsWindow(p.Name) && (Link.Flags & VrLink.FlagOnBar) == 0) fanUi.Windows.Add(p.Rect);
                    // Every other Besiege mesh menu (the level editor, options, the title's corners):
                    // its button under the mouse rises too.
                    // Not the level settings: Besiege lights its rows itself, and risen on a card the
                    // last of its rules (a masked, scrolling list) showed the wrong row.
                    // Nor the controllers' bindings panels: drawn in the window over the level editor's
                    // object list (its first three rows), the smaller panel was taken for the menu under
                    // the mouse, it has no buttons, and those objects neither rose nor showed a model.
                    if (p.Root != null && p.Menu == null && p.Group.Length == 0 && p.Lift == 0 && !IsFanMenu(p.Name) &&
                        p.Name != "LEVEL_SETTINGS" && p.Name.IndexOf(VrBindings.Prefix, System.StringComparison.Ordinal) < 0)
                        fanUi.AddHoverMenu(p.Root, p.Name, p.Rect);   // the win panel: its tips only (VrFanUi.TipsOnly)
                }
                VrProf.Mark("hovermenus");
                if (!screenMode) AddRaisedPanes();
                VrProf.Mark("raisedpanes");
                if (!screenMode && VrSettings.Preview3D) preview.Update(fanUi.RaisedParts, panes);
                VrProf.Mark("preview");
                TipsLast();
                LogPaneChange();
                if (screenMode && !MouseHeld()) layout.PlacePointer(panes);
                VrAtlas.Pack(panes, layout);
                VrProf.Mark("pack");
                detectMs += timer.Elapsed.TotalMilliseconds;
                frameSeconds += Time.unscaledDeltaTime;
                statFrames++;
                float dt = Time.unscaledDeltaTime;
                if (dt < frameMin) frameMin = dt;
                if (dt > frameMax) frameMax = dt;
                if (pace.Target > 0 && dt > 1.5f / pace.Target) frameLong++;
                foreach (VrPane p in panes)
                {
                    int seen;
                    paneFrames.TryGetValue(p.Name, out seen);
                    if (seen == 0) paneNames.Add(p.Name);
                    paneFrames[p.Name] = seen + 1;
                }
                VrProf.Start();
                panel.Reconcile(!GameViewShown, Pointing(), layout.PointerViewport());
                VrProf.Mark("panel");
                pace.Update(Link.RefreshRate);
                titleFx.Update(titleCamera, titleCamera != null && pointer.IsOrthographic(titleCamera), titleCamera == null && DlcIslands() ? Camera.main : null);
                VrProf.Mark("titlefx");
                if (menusChanged) VrPad.FindCaps();
                VrProf.Mark("w.caps");
                closeButtons.Update(menusChanged);
                VrProf.Mark("w.close");
                sliderLines.Update(menusChanged);
                VrProf.Mark("w.sliders");
                noDrag.Update(menusChanged);
                VrProf.Mark("w.nodrag");
                subButtons.Update(fanUi);
                keyMenu.Update();
                keyboard.Update(!screenMode, titleCamera != null || IslandsShown(), Link.Pad, Link.Flags, keyMenu.Keys);
                MenuBack(Link.Pad);
                godButtons.Update();
                bindings.Update(VrSettings.ShowBindings && !screenMode, titleCamera != null && !IslandsShown(), IslandsShown(),
                                MouseOnMenu(), sizeHeld, freeView, Link.Pad, keyMenu.Keys);
                menusChanged = false;
                VrProf.Mark("closebuttons");
                TraceHover();
                if (testKnob == null) testKnob = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_KNOB") ?? "";
                float knobAt;
                if (testKnob.Length > 0 && float.TryParse(testKnob, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out knobAt))
                    fanUi.Arcs.Knob(true, knobAt * Time.realtimeSinceStartup, fanUi.BackingMaterial);   // a test: the knob held, turning this many degrees a second
                else
                    fanUi.Arcs.Knob(Link.KnobHeld, Link.Knob, fanUi.BackingMaterial);
                if (ZoomShown && MouseOrbit.hasInstance())
                    fanUi.Arcs.Zoom(MouseOrbit.Instance.distance, MouseOrbit.Instance.minZoom, MouseOrbit.maxZoom, fanUi.BackingMaterial);
                else if (WorldSizeShown) fanUi.Arcs.WorldSize(1f / Mathf.Max(1e-4f, CurrentScale()), fanUi.BackingMaterial);
                else fanUi.Arcs.Recenter(Link.RecenterSeconds, fanUi.BackingMaterial);
            }
            else
            {
                panes.Clear();
            }
            Link.Poll(BuildQuery);
            // Controller buttons press Besiege's keys inside the game (VrGameKeys).
            if (active) gameKeys.Apply(Link.Keys);
            // Besiege's drag god tool: its mark in the world, not on the HUD.
            if (active) dragMark.Update();
            if (active) VrHaptics.Update(!screenMode && MouseOnMenu(), Loading(), Link.Keys, Link.Pad);
            // The other hand's Y (B left-handed), held, turns the right stick into the world's size
            // (sideways, about the head: only the eyes' spacing changes) and Besiege's zoom (up and
            // down); ScaleWorld, ZoomCamera. Both hands' inputs as machine keys: VrPad.
            if (active)
            {
                int other = VrSettings.LeftHanded ? 16 : 0;
                uint pad = Link.Pad;
                uint now = (pad >> other) & VrPad.Top;
                sizeHeld = now != 0;
                if (now == 0 && scalePadWas != 0 && sizeChanged)
                {
                    sizeChanged = false;
                    VrSettings.Save();
                    VrLog.Info("scale " + CurrentScale());
                }
                scalePadWas = now;
                VrPad.TestAnalog();
                VrPad.Apply(pad, Link.AnalogKnown ? Link.Analog : null, VrSettings.AnalogInput);
                // Value boxes as drag sliders (VrValueDrag); BESIEGEVR_TEST_DRAG drives one.
                TestSkins();
                if (testDrag == -2f) testDrag = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_DRAG") ?? "", -1f);
                // BESIEGEVR_TEST_MAPPER=<seconds>: then a wheel is added above the machine and Besiege's
                // block mapper opened on it, for BESIEGEVR_TEST_DRAG on a block's field.
                if (testMapper == -2f) testMapper = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_MAPPER") ?? "", -1f);
                if (testMapper >= 0f && Time.realtimeSinceStartup > testMapper && titleCamera == null && Machine.Active() != null)
                {
                    testMapper = -1f;
                    BlockBehaviour wheel;
                    Machine m = Machine.Active();
                    if (m.AddBlock(m.BuildingMachine.position + Vector3.up * 3f, Quaternion.identity, BlockType.Wheel, false, out wheel) && wheel != null)
                    {
                        // As the game does it: the modify tool, the block selected, then its own check.
                        AdvancedBlockEditor.Instance.SetActiveTool(StatMaster.Tool.Modify);
                        BlockSelectionTool picker = AdvancedBlockEditor.Instance.selectionController;
                        picker.DeselectAll(true, true);
                        picker.Select(new List<BlockBehaviour> { wheel }, true, true);
                        AdvancedBlockEditor.Instance.CheckShowBlockMapper();
                        VrLog.Info("test: block mapper " + (BlockMapper.IsOpen ? "opened" : "not opened") + " on " + wheel.name);
                    }
                }
                if (testDrag >= 0f && Time.realtimeSinceStartup > testDrag && titleCamera == null && !screenMode && Camera.main != null) TestDrag(Time.realtimeSinceStartup - testDrag);
                else
                {
                    // The plugin's x for the pointing hand, past the window's edge too: the mouse
                    // stops there, and a box near the edge (the level editor's snap fields, 118 px
                    // in) could not be dragged more than two marks towards it.
                    Vector3 mouse = Input.mousePosition;
                    if (!float.IsNaN(Link.DragX)) mouse.x = Link.DragX;
                    valueDrag.Update(Input.GetMouseButtonDown(0), Input.GetMouseButton(0), mouse);
                }
            }
            // Recentred in the runtime (SteamVR's dashboard): recentre here as well.
            if (Link.RuntimeRecenters != seenRecenters)
            {
                if (seenRecenters >= 0 && active) Recenter();
                seenRecenters = Link.RuntimeRecenters;
            }

            bool want = VrSettings.Enabled && Link.Connected && Link.TrackingValid;
            if (want != active) SetActive(want);
        }

        // Metres along the world pointer's ray (play space) to the first collider the world or title
        // camera would pick, 0 for none; the plugin ends the drawn ray there (rh=).
        float worldHit;

        /// <summary>The controller ray, as mapped into the main (or title) camera's view, cast
        /// against what that camera draws: the plugin's ray stops on a block, a level object or a
        /// planet instead of running 30 m on through it. Triggers (zones, the islands' hit boxes,
        /// which stand in the air over a level) and Ignore Raycast are left out. Called before the
        /// pointer takes the masks.</summary>
        float WorldHit(Vector3 aimLocal, Quaternion aimTurn)
        {
            float best = 0f;
            for (int i = 0; i < stack.Count && i < camAnchorPos.Count; i++)
            {
                Camera c = stack[i];
                if (c == null || !(c.CompareTag("MainCamera") || c == titleCamera) || camScale[i] <= 0f) continue;
                float reach = Mathf.Max(c.farClipPlane, titleCamera == c ? TitleFar : 0f);
                Vector3 from = camAnchorPos[i] + camAnchorRot[i] * (aimLocal * camScale[i]);
                Vector3 along = camAnchorRot[i] * aimTurn * Vector3.forward;
                float units = RayHit(from, along, reach, c.cullingMask & ~(1 << 2));
                // On a world's islands the sea ends a ray too (it has no collider to the horizon).
                float sea = VrTitleFx.SeaHit(from, along);
                if (sea > 0f && (units <= 0f || sea < units)) units = sea;
                float metres = units / camScale[i];
                if (metres > 0f && (best <= 0f || metres < best)) best = metres;
                if (rayTrace && Time.unscaledTime > nextRayTrace)
                {
                    nextRayTrace = Time.unscaledTime + 2f;
                    VrLog.Info("ray trace: " + c.name + " " + metres.ToString("F3") + " m, hit "
                               + (lastRayHit != null ? VrCommands.PathOf(lastRayHit.transform) + " layer " + lastRayHit.gameObject.layer + " trigger " + lastRayHit.isTrigger : "nothing"));
                }
            }
            return best;
        }
        static readonly bool rayTrace = System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_RAY") != null;
        static float nextRayTrace;
        static Collider lastRayHit;

        /// <summary>What Unity's own mouse events hit last (SendMouseEvents.m_LastHit, private): "object@camera" each.</summary>
        public static string MouseEventHits()
        {
            bool any;
            return MouseEventHits(out any);
        }

        static string MouseEventHits(out bool anyTarget)
        {
            anyTarget = false;
            System.Type sme = typeof(Camera).Assembly.GetType("UnityEngine.SendMouseEvents");
            System.Reflection.FieldInfo lastField = sme != null ? sme.GetField("m_LastHit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static) : null;
            System.Array last = lastField != null ? lastField.GetValue(null) as System.Array : null;
            if (last == null) return "?";
            string unity = "";
            foreach (object info in last)
            {
                System.Reflection.FieldInfo tf = info.GetType().GetField("target");
                System.Reflection.FieldInfo cf = info.GetType().GetField("camera");
                GameObject go = tf.GetValue(info) as GameObject;
                Camera cam = cf.GetValue(info) as Camera;
                if (go != null) anyTarget = true;
                unity += " " + (go != null ? (go.transform.parent != null ? go.transform.parent.name + "/" : "") + go.name : "-") + "@" + (cam != null ? cam.name : "-");
            }
            return unity;
        }

        // On a world's islands: when the controller's ray meets a level and Unity's mouse events
        // have hit nothing, or uGUI holds the pointer (Besiege then refuses a level's hover:
        // UIMask.InsideMask), for three checks a second apart, what stands in the way is logged once
        // a scene.
        float nextIslandCheck;
        int islandMisses, islandCheckScene = -1;
        bool islandLogged;

        void IslandPickCheck()
        {
            if (titleCamera == null || !Leveled(titleCamera.transform) || Time.unscaledTime < nextIslandCheck) return;
            nextIslandCheck = Time.unscaledTime + 1f;
            if (Application.loadedLevel != islandCheckScene)
            {
                islandCheckScene = Application.loadedLevel;
                islandMisses = 0;
                islandLogged = false;
            }
            if (islandLogged) return;
            int i = stack.IndexOf(titleCamera);
            if (i < 0 || i >= aimOrigins.Count) return;
            RaycastHit hit;
            bool onLevel = Physics.Raycast(aimOrigins[i], aimRotations[i] * Vector3.forward, out hit, Mathf.Max(titleCamera.farClipPlane, TitleFar),
                                           titleCamera.cullingMask, QueryTriggerInteraction.Collide)
                           && hit.collider.GetComponentInParent<LoadALevel>() != null;
            bool unityHit;
            string unity = MouseEventHits(out unityHit);
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            bool overUi = es != null && es.IsPointerOverGameObject();
            if (!onLevel || (unityHit && !overUi))
            {
                islandMisses = 0;
                return;
            }
            if (++islandMisses < 3) return;
            islandLogged = true;
            string cams = "";
            foreach (Camera c in Camera.allCameras)
                cams += " " + c.name + "(depth " + c.depth + ", events " + c.eventMask + ", cull " + c.cullingMask
                        + (c.targetTexture != null ? ", to texture" : "") + ", rect " + c.pixelRect + ", far " + c.farClipPlane.ToString("F0") + ")";
            string ui = "none";
            if (es != null)
            {
                ui = es.name + (overUi ? " over a uGUI object" : " over nothing");
                UnityEngine.EventSystems.PointerEventData data = new UnityEngine.EventSystems.PointerEventData(es);
                data.position = Input.mousePosition;
                List<UnityEngine.EventSystems.RaycastResult> results = new List<UnityEngine.EventSystems.RaycastResult>();
                es.RaycastAll(data, results);
                for (int k = 0; k < results.Count && k < 4; k++)
                    if (results[k].gameObject != null) ui += " | now under it: " + VrCommands.PathOf(results[k].gameObject.transform);
            }
            Rect pr = layout.Pointer;
            VrLog.Info("islands: the ray meets " + hit.collider.GetComponentInParent<LoadALevel>().name + " (" + hit.collider.name
                       + ") but Unity's mouse events hit" + unity + "; mouse " + V(Input.mousePosition) + ", pointer pixel " + pr
                       + ", queriesHitTriggers " + Physics.queriesHitTriggers + ", uGUI " + ui + ", cameras:" + cams);
        }

        /// <summary>
        /// World units to the first solid collider, or to one of the mod's own hit boxes (title
        /// expansions: triggers round where they are drawn, the water planet metres off its
        /// collider); 0 for nothing. Other triggers are left out: the islands' level boxes
        /// stand in the air over the buildings.
        /// </summary>
        static float RayHit(Vector3 from, Vector3 along, float reach, int mask)
        {
            RaycastHit hit;
            float best = Physics.Raycast(from, along, out hit, reach, mask, QueryTriggerInteraction.Ignore) ? hit.distance : 0f;
            lastRayHit = best > 0f ? hit.collider : null;
            if (VrTitleFx.TitleBoxCount > 0)
            {
                int n = Physics.RaycastNonAlloc(from, along, triggerHits, best > 0f ? best : reach, mask, QueryTriggerInteraction.Collide);
                for (int k = 0; k < n; k++)
                    if (triggerHits[k].collider != null && triggerHits[k].collider.isTrigger && VrTitleFx.IsTitleBox(triggerHits[k].collider)
                        && (best <= 0f || triggerHits[k].distance < best))
                        best = triggerHits[k].distance;
            }
            return best;
        }
        static readonly RaycastHit[] triggerHits = new RaycastHit[16];

        /// <summary>Per hand (0 left, 1 right): metres along its ray on no menu to the world, 0 for nothing.</summary>
        readonly float[] handHits = new float[2];

        /// <summary>Asks the plugin to put every menu back in its default place (the VR MOD options
        /// tab's "Reset menu places"); sent once, with the next request.</summary>
        public static void ResetPanes()
        {
            resetPanes = true;
        }
        static bool resetPanes;

        /// <summary>Only built when a request is actually sent, so the reset goes out exactly once.</summary>
        string BuildQuery()
        {
            // b=1 while a scene loads: Besiege loads the level editor asynchronously, frames keep
            // coming, and the plugin's own stall test never saw it. It shows its spinner for this too.
            string q = layout.Query(panes) + "&u=" + uiSerial + (Loading() ? "&b=1" : "")
                   + "&f=" + FocusMetres().ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                   + "&o=" + VrSettings.MenuOpacity.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                   + (VrSettings.MenuBlur ? "&mb=1" : "")
                   + "&hv=" + VrSettings.Vibration.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                   + (worldHit > 0f ? "&rh=" + worldHit.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) : "")
                   + (handHits[0] > 0f || handHits[1] > 0f
                      ? "&ra=" + handHits[0].ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + ","
                        + handHits[1].ToString("F3", System.Globalization.CultureInfo.InvariantCulture) : "")
                   + (VrSettings.LeftHanded ? "&lh=1" : "")
                   // The mapper listens: the stick's up and down are machine keys, not the wheel,
                   // which the mapper took as "mouse scroll".
                   + (VrPad.Listening ? "&kl=1" : "")
                   + (resetPanes ? "&z=1" : "");
            resetPanes = false;
            return q;
        }

        IEnumerator EndOfFrame()
        {
            WaitForEndOfFrame wait = new WaitForEndOfFrame();
            while (true)
            {
                yield return wait;
                if (active) RenderEndOfFrame();
                // After VR's renders too: the fan's draw-only moves go back.
                if (fanShown) try
                {
                    double profAt = VrProf.Now();
                    fanUi.AfterDraw();
                    VrProf.Add("fan.afterdraw", profAt);
                }
                catch (System.Exception e)
                {
                    VrLog.Warn("fan failed, switched off: " + e);
                    VrSettings.FanUi = false;
                    fanUi.Restore();
                }
            }
        }

        void RenderEndOfFrame()
        {
            VrPad.Relabel();
            try
            {
                // The plugin takes the menus with every frame, but drawing the whole
                // interface again at full size costs the GPU every time.
                timer.Reset();
                timer.Start();
                VrProf.Start();
                RenderEyes();
                VrProf.Mark("eyes");
                // The hovered item's model, from where each eye is now: the plugin copies it with
                // the menus, so they count as drawn again.
                if (preview.Draw(Link)) uiSerial++;
                VrProf.Mark("previewdraw");
                eyesMs += timer.Elapsed.TotalMilliseconds;
                // The screen is the whole game: draw it every frame, not at the menus' rate.
                if (screenMode || !haveUi || (VrSettings.UiRate > 0 && ++uiFrame % VrSettings.UiRate == 0))
                {
                    timer.Reset();
                    timer.Start();
                    RenderUi();
                    uiMs += timer.Elapsed.TotalMilliseconds;
                    uiRenders++;
                }
            }
            catch (System.Exception e)
            {
                VrLog.Warn("rendering failed, VR switched off: " + e);
                VrSettings.Enabled = false;
                SetActive(false);
            }
        }

        // The left thumbstick walks the player through the level, level with the ground, where
        // the head faces; kept beside the game camera, so the game's own camera is left alone.
        // Recentring and a new scene bring the player back to the camera.
        Vector3 walked;
        string walkedScene;
        const float WalkSpeed = 3f;   // metres a second at full stick, times the world scale, with no MouseOrbit

        // World units a second at full stick: what Besiege's own WASD moves (MouseOrbit.WASD),
        // faster the further the camera is zoomed out, without its Shift boost.
        float WalkUnitsPerSecond(float scale)
        {
            if (!MouseOrbit.hasInstance()) return WalkSpeed * scale;
            MouseOrbit orbit = MouseOrbit.Instance;
            float range = MouseOrbit.maxZoom - orbit.minZoom;
            float f = range > 0f ? Mathf.Clamp01((orbit.distance - orbit.minZoom) / range) : 0f;
            return orbit.wasdSpeed * 100f * 0.72f * (0.1f + 5f * Mathf.Pow(f, 0.7f));
        }

        const float OrbitDegreesPerSecond = 90f;

        // The player's view is free of Besiege's camera by default: it stands where the camera stood
        // when the level had settled (startPos, startYaw) and follows nothing, the machine included.
        // A middle click (the right stick's click: Besiege's focus on what the pointer is on) ties it
        // to the camera again, which then follows what was clicked; holding the stick to recenter
        // (F1) frees it again, back at the start. Tied to the camera always, the player was carried
        // along by every machine.
        bool freeView, startTaken;
        Vector3 freePos, startPos;
        float freeYaw, startYaw;
        string freeScene;
        const float FreeAfter = 2f;   // seconds a scene is settled before its start view is taken

        void FreeView(ref Vector3 anchorPosition, ref Quaternion anchorRotation)
        {
            string scene = Application.loadedLevelName;
            if (freeScene != scene)
            {
                freeScene = scene;
                freeView = false;
                startTaken = false;
            }
            if (!startTaken && !Loading() && SceneSettled(Time.realtimeSinceStartup - FreeAfter))
            {
                startTaken = true;
                startPos = anchorPosition;
                startYaw = anchorRotation.eulerAngles.y;
                SetFree(true, "the level's start view");
            }
            if (Input.GetMouseButtonUp(2) && freeView) SetFree(false, "middle click");
            if (Input.GetKeyDown(KeyCode.F1) && startTaken) SetFree(true, "recentre");
            if (!freeView) return;
            anchorPosition = freePos;
            anchorRotation = Quaternion.Euler(0f, freeYaw, 0f);
        }

        void SetFree(bool free, string why)
        {
            if (free)
            {
                freePos = startPos;
                freeYaw = startYaw;
            }
            if (free != freeView || free) VrLog.Info("view " + (free ? "free at " + freePos.ToString("F1") : "follows Besiege's camera") + " (" + why + ")");
            freeView = free;
        }

        /// <summary>While the view is free there is nothing to orbit: the right stick sideways turns the
        /// player about the head, stick left turning left.</summary>
        void TurnInPlace(Quaternion anchorRotation, float scale)
        {
            if (sizeHeld || !haveOrigin) return;
            float stick = SidewaysStick();
            if (TestStick().Length == 2) stick = Mathf.Abs(testStick[0]) > Mathf.Abs(testStick[1]) ? testStick[0] : 0f;
            if (Mathf.Abs(stick) < 0.01f) return;
            float turn = stick * OrbitDegreesPerSecond * Time.unscaledDeltaTime;
            // The head keeps its place: head = anchor + walked + yaw * h.
            Quaternion unturn = Quaternion.Euler(0f, -originYaw, 0f);
            Vector3 h = unturn * ((Link.EyePos[0] + Link.EyePos[1]) * 0.5f - originPosition) * scale;
            Quaternion after = Quaternion.Euler(0f, freeYaw + turn, 0f);
            walked += anchorRotation * h - after * h;
            freeYaw += turn;
        }

        // The right stick sideways turns Besiege's own camera round what it orbits (the machine,
        // or the block centred by a middle click), as dragging with the right mouse button does.
        // Up and down moves the player up and down instead (Rise).
        /// <summary>The right stick sideways, only while sideways leads.</summary>
        float SidewaysStick()
        {
            return Mathf.Abs(Link.Orbit) > Mathf.Abs(Link.OrbitY) ? Link.Orbit : 0f;
        }

        void Orbit()
        {
            if (sizeHeld) return;   // Y held: the stick is the world's size and the zoom (ScaleWorld)
            float stick = SidewaysStick();
            if (TestStick().Length == 2) stick = Mathf.Abs(testStick[0]) > Mathf.Abs(testStick[1]) ? testStick[0] : 0f;
            if (Mathf.Abs(stick) < 0.01f) return;
            MouseOrbit orbit = Camera.main != null ? Camera.main.GetComponent<MouseOrbit>() : null;
            if (orbit == null) orbit = Object.FindObjectOfType<MouseOrbit>();
            if (orbit == null || !orbit.isActive) return;
            // Stick left turns the view left: the camera goes round the other way.
            orbit.x -= stick * OrbitDegreesPerSecond * Time.unscaledDeltaTime;
        }

        // The right stick up and down moves the player straight up and down: part of the walk
        // (walked.y), at the walk's speed, so recentring, a new scene and a middle click undo it.
        void Rise(float scale)
        {
            if (sizeHeld) return;
            float up = Mathf.Abs(Link.OrbitY) > Mathf.Abs(Link.Orbit) ? Link.OrbitY : 0f;
            if (TestStick().Length == 2) up = Mathf.Abs(testStick[1]) > Mathf.Abs(testStick[0]) ? testStick[1] : 0f;
            if (Mathf.Abs(up) < 0.1f) return;
            walked.y += up * WalkUnitsPerSecond(scale) * Time.unscaledDeltaTime;
            if (Time.unscaledTime >= nextRiseLog && System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_HOVER") != null)
            {
                nextRiseLog = Time.unscaledTime + 2f;
                VrLog.Info("rise: stick " + up.ToString("F2") + ", walked " + walked.ToString("F1"));
            }
        }
        float nextRiseLog;

        float[] testWalk;

        void Walk(Quaternion anchorRotation, float scale)
        {
            if (walkedScene != Application.loadedLevelName)
            {
                walkedScene = Application.loadedLevelName;
                walked = Vector3.zero;
            }
            // BESIEGEVR_TEST_WALK=x,y,z: stood that far off (play-space metres, x and z along the view), for a test without a stick.
            if (testWalk == null)
            {
                string[] tw = (System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_WALK") ?? "").Split(',');
                testWalk = tw.Length == 3 ? new float[] { VrSettings.Parse(tw[0], 0f), VrSettings.Parse(tw[1], 0f), VrSettings.Parse(tw[2], 0f) } : new float[0];
            }
            if (testWalk.Length == 3)
            {
                float testYaw = VrMath.Yaw(anchorRotation * (Quaternion.Euler(0f, -originYaw, 0f) * Link.EyeRot[0]));
                walked = (Quaternion.Euler(0f, testYaw, 0f) * new Vector3(testWalk[0], 0f, testWalk[2]) + Vector3.up * testWalk[1]) * scale;
                return;
            }
            Vector2 stick = Link.Walk;
            if (stick.sqrMagnitude < 0.0001f) return;
            Quaternion unturn = Quaternion.Euler(0f, -originYaw, 0f);
            float yaw = VrMath.Yaw(anchorRotation * (unturn * Link.EyeRot[0]));
            Quaternion heading = Quaternion.Euler(0f, yaw, 0f);
            Vector3 step = heading * new Vector3(stick.x, 0f, stick.y);
            if (step.sqrMagnitude > 1f) step.Normalize();
            walked += step * (WalkUnitsPerSecond(scale) * Time.unscaledDeltaTime);
        }

        // A middle click (the right stick's click) is Besiege's focus: the camera's orbit moves to
        // the point under the pointer at the same distance (MouseOrbit.GetTarget, on release). The
        // walk is the mod's own and would keep the player off the camera, so it eases back to
        // nothing over a quarter second, while Besiege's camera glides to its new centre.
        float walkReturnUntil = -1f;

        void ReturnOnFocus()
        {
            // A middle click (the right stick's press) or F1, Besiege's camera reset (the left stick's).
            if (Input.GetMouseButtonUp(2) || Input.GetKeyDown(KeyCode.F1)) walkReturnUntil = Time.unscaledTime + 0.6f;
            if (Time.unscaledTime >= walkReturnUntil) return;
            walked = Vector3.Lerp(walked, Vector3.zero, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
            if (walked.sqrMagnitude < 1e-6f)
            {
                walked = Vector3.zero;
                walkReturnUntil = -1f;
            }
        }

        public void Recenter()
        {
            Recenter(false);
        }

        /// <summary>The world's anchor at the head. `playSpaceForward` (when VR starts): facing the
        /// play space's forward, not the head's, as the plugin's menus are placed (the title's logo
        /// straight ahead of the play space): from the head's heading at start the planet stood off
        /// to the side of the logo until SteamVR was recentred.</summary>
        void Recenter(bool playSpaceForward)
        {
            walked = Vector3.zero;
            if (!Link.TrackingValid) return;
            originPosition = (Link.EyePos[0] + Link.EyePos[1]) * 0.5f;
            originYaw = playSpaceForward ? 0f : VrMath.Yaw(Link.EyeRot[0]);
            haveOrigin = true;
            VrLog.Info("recentred");
        }

        bool sizeHeld;                // the other hand's Y: the right stick sizes the world and zooms
        bool sizeChanged;
        float worldScaleStep = 1f;    // a step from the keys or the console, taken at the next frame
        float worldSizeShownUntil = -1f;
        const float WorldScalePerSecond = 1.8f;   // with the stick all the way
        const float ZoomPerSecond = 2f;

        float zoomShownUntil = -1f;
        /// <summary>The camera's zoom on the time dial, while Y and the stick change it and a moment after.</summary>
        public bool ZoomShown { get { return Time.unscaledTime < zoomShownUntil; } }

        /// <summary>World size on the time dial, while it changes and a moment after.</summary>
        public bool WorldSizeShown { get { return Time.unscaledTime < worldSizeShownUntil; } }

        /// <summary>
        /// With the other hand's Y held, the right stick sideways makes the world bigger (right) or
        /// smaller (left) about the head: the head stays where it is in the world and only the eyes'
        /// spacing (and the hands' reach) changes, so the world looks larger or smaller without the
        /// view moving. `Alt+=` and `Alt+-` step it by 1.25. (Held X and Y scaled it about Besiege's
        /// camera focus, moving the player: replaced.)
        /// </summary>
        void ScaleWorld(Vector3 anchorPosition, Quaternion anchorRotation, ref float scale)
        {
            float stick = 0f;
            if (sizeHeld)
            {
                stick = SidewaysStick();
                if (TestStick().Length == 2) stick = testStick[0];
                if (Mathf.Abs(stick) < 0.15f) stick = 0f;
            }
            float k = worldScaleStep * Mathf.Pow(WorldScalePerSecond, -stick * Time.unscaledDeltaTime);
            worldScaleStep = 1f;
            float s2 = Mathf.Clamp(scale * k, 0.05f, 1000f);
            if (Mathf.Abs(s2 - scale) < 1e-6f) return;
            worldSizeShownUntil = Time.unscaledTime + 1.2f;
            sizeChanged = true;
            zoomShownUntil = -1f;
            if (Link.TrackingValid)
            {
                // head = anchor + walked + turn * (scale * l), the same before and after.
                Vector3 l = Quaternion.Euler(0f, -originYaw, 0f) * ((Link.EyePos[0] + Link.EyePos[1]) * 0.5f - originPosition);
                walked += anchorRotation * ((scale - s2) * l);
            }
            // Each doubling or halving of the world is felt, Besiege's own size harder.
            float was = Mathf.Log(scale, 2f), size = Mathf.Log(s2, 2f);
            if (Mathf.Floor(was) != Mathf.Floor(size))
                VrHaptics.Detent(VrHaptics.Pointing, Mathf.RoundToInt(Mathf.Max(Mathf.Floor(was), Mathf.Floor(size))) == 0);
            scale = s2;
            VrSettings.FollowScale = s2;
        }

        /// <summary>With the other hand's Y held, the right stick up and down zooms Besiege's camera
        /// in and out (`MouseOrbit.distance`, as its mouse wheel does).</summary>
        static System.Reflection.FieldInfo resettingScrl;
        float nextZoomLog;
        static readonly object BoxedFalse = false;   // boxed once: no garbage a frame
        void ZoomCamera()
        {
            if (!sizeHeld) return;
            float up = Mathf.Abs(Link.OrbitY) > Mathf.Abs(Link.Orbit) ? Link.OrbitY : 0f;
            if (TestStick().Length == 2) up = testStick[1];
            if (Mathf.Abs(up) < 0.15f) return;
            MouseOrbit orbit = Camera.main != null ? Camera.main.GetComponent<MouseOrbit>() : null;
            if (orbit == null || !orbit.isActive) return;
            float before = orbit.distance;
            orbit.distance = Mathf.Clamp(orbit.distance * Mathf.Pow(ZoomPerSecond, -up * Time.unscaledDeltaTime),
                                         orbit.minZoom, MouseOrbit.maxZoom);
            // The zoom's end is a stop.
            if (orbit.distance != before && (orbit.distance == orbit.minZoom || orbit.distance == MouseOrbit.maxZoom))
                VrHaptics.Detent(VrHaptics.Pointing, true);
            zoomShownUntil = Time.unscaledTime + 1.2f;
            worldSizeShownUntil = -1f;
            // Until the wheel is first turned, Besiege eases the distance back to the level's start
            // every frame (its private resettingScrl, cleared by a scroll): the zoom did nothing.
            if (resettingScrl == null)
                resettingScrl = typeof(MouseOrbit).GetField("resettingScrl", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (resettingScrl != null) resettingScrl.SetValue(orbit, BoxedFalse);
            if (Time.unscaledTime >= nextZoomLog && System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_HOVER") != null)
            {
                nextZoomLog = Time.unscaledTime + 1f;
                VrLog.Info("zoom: stick " + up.ToString("F2") + ", distance " + orbit.distance);
            }
        }


        public void SetScale(float scale)
        {
            scale = Mathf.Clamp(scale, 0.05f, 1000f);
            VrSettings.FollowScale = scale;
            VrSettings.Save();
            VrLog.Info("scale " + scale);
        }

        /// <summary>The frame rate the game is held to (0: not held).</summary>
        public int PaceTarget()
        {
            return pace.Target;
        }

        /// <summary>
        /// How far, in real metres, what the eyes mostly show is: the plugin places the eye
        /// images at that depth, so it stays put as the head moves between render and display.
        /// Title: its planets. Elsewhere: what the game camera orbits.
        /// </summary>
        float FocusMetres()
        {
            if (titleCamera != null)
            {
                float near = titleFx.NearestWorldMetres(titleCamera);
                return near > 0.2f ? Mathf.Min(VrSettings.TitleDistance, near) : VrSettings.TitleDistance;
            }
            if (DlcIslands()) return VrSettings.TitleDistance;   // an expansion's islands
            if (MouseOrbit.hasInstance() && MouseOrbit.Instance.distance > 0f)
                return MouseOrbit.Instance.distance / Mathf.Max(CurrentScale(), 0.01f);
            return 0f;
        }

        public float CurrentScale()
        {
            return VrSettings.FollowScale;
        }

        void HandleKeys()
        {
            if (Pressed("vr-toggle"))
            {
                VrSettings.Enabled = !VrSettings.Enabled;
                VrSettings.Save();
                VrLog.Info(VrSettings.Enabled ? "enabled" : "disabled");
            }
            if (!active) return;
            // Alt+= a bigger world (the player smaller), Alt+- a smaller one.
            if (Pressed("vr-scale-up")) { worldScaleStep /= 1.25f; scaleSaveAt = Time.unscaledTime + 0.5f; }
            if (Pressed("vr-scale-down")) { worldScaleStep *= 1.25f; scaleSaveAt = Time.unscaledTime + 0.5f; }
            if (scaleSaveAt > 0f && Time.unscaledTime > scaleSaveAt)
            {
                scaleSaveAt = -1f;
                VrSettings.Save();
                VrLog.Info("scale " + CurrentScale());
            }
        }

        static bool Pressed(string name)
        {
            return VrKeys.Pressed(name);
        }

        void SetActive(bool on)
        {
            active = on;
            if (on)
            {
                VrLog.Info("rendering VR, " + Link.Describe());
                loggedFirstFrame = false;
                warnedNoCamera = false;
                if (compositor == null) compositor = VrCompositor.Create();
                compositor.enabled = true;
                // The player pauses when its window loses focus, and in a headset
                // it usually has: without this the game freezes and the link times out.
                runInBackgroundBefore = Application.runInBackground;
                Application.runInBackground = true;
                VrCommands.Dump();   // what the eyes and the menus have to work with, once per start
                return;
            }
            Application.runInBackground = runInBackgroundBefore;
            pace.Restore();
            titleFx.Restore();
            closeButtons.Restore();
            sliderLines.Restore();
            subButtons.Restore();
            godTools.Restore();
            hearing.Restore();
            bindings.Restore();
            boxSelect.Restore();
            dragMark.Restore();
            valueDrag.Restore();
            godButtons.Restore();
            keyMenu.Restore();
            keyboard.Restore();
            fanUi.Restore();
            fanShown = false;
            fanUi.Arcs.Restore();
            linkNotice.Restore();
            noDrag.Restore();
            VrPanes.RestoreBacks();
            VrPanes.RestoreWin();
            VrPanes.RestoreWarning();
            pointer.Release();
            hands.Destroy();
            confetti.Destroy();
            preview.Release();
            gameKeys.Release();
            VrPad.Release();
            scalePadWas = 0;
            HoldZoom(false);
            if (compositor != null) compositor.enabled = false;
            panel.Restore();
            ReleaseTextures();
            VrLog.Info("VR stopped, game view restored");
        }

        readonly VrGizmos gizmos = new VrGizmos();
        readonly VrHearing hearing = new VrHearing();
        readonly VrBindings bindings = new VrBindings();
        readonly VrGameKeys gameKeys = new VrGameKeys();
        readonly VrOutline outline = new VrOutline();

        void RenderEyes()
        {
            pointer.Release();   // the eyes need the cameras' own masks and matrices
            if (screenMode)
            {
                ClearEyes();
                return;
            }
            if (titleCamera != null) CollectTitleStack(titleCamera);
            else CollectStack();
            if (stack.Count == 0)
            {
                if (!warnedNoCamera) VrLog.Warn("no camera to render the eyes from in scene " + Application.loadedLevelName);
                warnedNoCamera = true;
                haveEyes = false;
                return;
            }
            Camera anchor = Camera.main;
            if (anchor == null) anchor = stack[stack.Count - 1];

            Vector3 anchorPosition;
            Quaternion anchorRotation;
            float scale;
            camAnchorPos.Clear();
            camAnchorRot.Clear();
            camScale.Clear();
            camExtraFar.Clear();
            if (titleCamera != null)
            {
                UpdateTitleDepth(titleCamera);
                TurnIslands();
                float extra;
                TitleAnchor(titleCamera, out anchorPosition, out anchorRotation, out scale, out extra);
                // A world's islands: the left stick walks over them, as in a level.
                bool islands = Leveled(titleCamera.transform);
                if (islands)
                {
                    Walk(anchorRotation, scale);
                    anchorPosition += walked;
                }
                foreach (Camera c in stack)
                {
                    Vector3 p;
                    Quaternion q;
                    float sc;
                    TitleAnchor(c, out p, out q, out sc, out extra);
                    if (islands) p += walked;
                    camAnchorPos.Add(p);
                    camAnchorRot.Add(q);
                    camScale.Add(sc);
                    camExtraFar.Add(extra);
                }
            }
            else if (DlcIslands() && anchor != null)
            {
                // The expansions' islands (LevelSelectWater, LevelSelectSpace) are seen through a
                // perspective camera, so as a level: the player stood life size at Besiege's camera,
                // 140 m off. They get the islands' view instead (DlcIslandAnchor).
                TurnIslands();
                float extra;
                DlcIslandAnchor(anchor, out anchorPosition, out anchorRotation, out scale, out extra);
                Walk(anchorRotation, scale);
                anchorPosition += walked;
                foreach (Camera c in stack)
                {
                    camAnchorPos.Add(anchorPosition);
                    camAnchorRot.Add(anchorRotation);
                    camScale.Add(scale);
                    camExtraFar.Add(extra);
                }
            }
            else
            {
                ComputeAnchor(anchor, out anchorPosition, out anchorRotation, out scale);
                // On the multiverse screen the player stands among its bridges (VrMultiverse).
                anchorPosition += VrMultiverse.Offset(anchor);
                FreeView(ref anchorPosition, ref anchorRotation);
                ScaleWorld(anchorPosition, anchorRotation, ref scale);
                ZoomCamera();
                Walk(anchorRotation, scale);
                Rise(scale);
                ReturnOnFocus();
                if (freeView) TurnInPlace(anchorRotation, scale);
                else Orbit();
                anchorPosition += walked;
                foreach (Camera c in stack)
                {
                    camAnchorPos.Add(anchorPosition);
                    camAnchorRot.Add(anchorRotation);
                    camScale.Add(scale);
                    camExtraFar.Add(0f);
                }
            }
            LogStackChange();

            Quaternion unturn = Quaternion.Euler(0f, -originYaw, 0f);
            if (titleCamera == null)
            {
                // The handles sized for the headset's eye, not the game camera's (VrGizmos).
                Vector3 head = unturn * ((Link.EyePos[0] + Link.EyePos[1]) * 0.5f - originPosition);
                gizmos.Rescale(anchorPosition + anchorRotation * (head * scale),
                               anchorRotation * (unturn * Link.EyeRot[0]) * Vector3.forward);
                dragMark.Show(anchorPosition + anchorRotation * (head * scale));
                // A won level: confetti round the player (VrConfetti); the win screen itself is
                // held in front of the eyes by the plugin.
                confetti.Update(VrPanes.WinShowing, anchorPosition + anchorRotation * (head * scale), scale);
                // Sound heard from the head (VrHearing), not from Besiege's camera.
                hearing.Follow(anchorPosition + anchorRotation * (head * scale), anchorRotation * (unturn * Link.EyeRot[0]));
            }
            else
            {
                hearing.Release();
                Vector3 head = unturn * ((Link.EyePos[0] + Link.EyePos[1]) * 0.5f - originPosition);
                titleFx.FaceHead(titleCamera, anchorPosition + anchorRotation * (head * scale));
            }
            GodTools(unturn, anchorPosition, anchorRotation, scale);
            if (VrSettings.DrawControllers) hands.Show(Link, anchorPosition, anchorRotation, scale, originPosition, unturn, titleCamera != null || DlcIslands());
            outline.BeginEyes();
            for (int e = 0; e < 2; e++)
            {
                Rect r = e == 0 ? layout.LeftEye : layout.RightEye;
                Vector3 local = unturn * (Link.EyePos[e] - originPosition);
                Quaternion turn = unturn * Link.EyeRot[e];
                RenderEye(e, EyeTexture(e, (int)r.width, (int)r.height), local, turn, Link.EyeTan[e]);
                eyeRects[e] = r;
            }
            hands.Hide();
            dragMark.Hide();
            titleFx.UnfaceHead();
            renderedPoseId = Link.PoseId;
            haveEyes = true;

            // For the next frame's picking: the controller ray, mapped into the world the
            // same way the eyes were.
            // Each hand's ray on no menu ends on what it meets as well, not only the pointing one's.
            for (int h = 0; h < 2; h++)
                handHits[h] = Link.HandAimActive[h]
                    ? WorldHit(unturn * (Link.HandAimPos[h] - originPosition), unturn * Link.HandAimRot[h]) : 0f;
            worldHit = 0f;
            if (Pointing())
            {
                Vector3 aimLocal = unturn * (Link.AimPos - originPosition);
                Quaternion aimTurn = unturn * Link.AimRot;
                GameObject aimAt = AimTest() != null ? GameObject.Find(AimTest()) : null;
                if (aimAt != null)
                {
                    // From between the eyes towards the object's collider, in tracking space.
                    aimLocal = unturn * ((Link.EyePos[0] + Link.EyePos[1]) * 0.5f - originPosition);
                    Collider col = aimAt.GetComponentInChildren<Collider>();
                    Vector3 target = col != null ? col.bounds.center : aimAt.transform.position;
                    Vector3 from = anchorPosition + anchorRotation * (aimLocal * scale);
                    aimTurn = Quaternion.Inverse(anchorRotation) * Quaternion.LookRotation(target - from);
                }
                aimOrigin = anchorPosition + anchorRotation * (aimLocal * scale);
                aimRotation = anchorRotation * aimTurn;
                // Each camera picks along the ray as mapped into its own view, so a button
                // in the nearer menu layer is hit where it is seen.
                aimOrigins.Clear();
                aimRotations.Clear();
                for (int i = 0; i < stack.Count; i++)
                {
                    aimOrigins.Add(camAnchorPos[i] + camAnchorRot[i] * (aimLocal * camScale[i]));
                    aimRotations.Add(camAnchorRot[i] * aimTurn);
                }
                worldHit = WorldHit(aimLocal, aimTurn);
                IslandPickCheck();
                pointer.Apply(stack, aimOrigins, aimRotations, titleCamera != null || DlcIslands());
                // A handle held: dragged here along the ray, with the pointer aimed (VrGizmos.Drag).
                if (titleCamera == null)
                {
                    int mi = stack.IndexOf(Camera.main);
                    if (mi >= 0) gizmos.Drag(aimOrigins[mi], aimRotations[mi] * Vector3.forward);
                }
                if (aimAt != null && Time.unscaledTime >= nextAimLog)
                {
                    nextAimLog = Time.unscaledTime + 2f;
                    Rect pr = layout.Pointer;
                    Vector3 pixel = new Vector3(pr.x + pr.width * 0.5f, Screen.height - (pr.y + pr.height * 0.5f), 0f);
                    string hits = "";
                    foreach (Camera c in stack)
                    {
                        RaycastHit hit;
                        hits += " " + c.name + ": " + (Physics.Raycast(c.ScreenPointToRay(pixel), out hit, 1000f, c.cullingMask)
                            ? hit.collider.name + " (" + (hit.rigidbody != null ? hit.rigidbody.name : "-") + ") at " + hit.distance.ToString("F1") : "nothing");
                    }
                    string unity = MouseEventHits();
                    VrLog.Info("aim test: at " + AimTest() + ", ray ends at " + worldHit.ToString("F2") + " m, pointer pixel " + V(pixel) + ", mouse " + V(Input.mousePosition) + ", hits" + hits + "; mouse events hit" + unity);
                    string cams = "";
                    foreach (Camera c in Camera.allCameras)
                        cams += " " + c.name + "(depth " + c.depth + ", events " + c.eventMask + ", cull " + c.cullingMask + ", clear " + c.clearFlags
                                + (c.targetTexture != null ? ", to texture" : "") + ", rect " + c.pixelRect + (c.pixelRect.Contains(Input.mousePosition) ? " HAS MOUSE" : "")
                                + ", far " + c.farClipPlane.ToString("F0") + ")";
                    System.Type smt = typeof(Camera).Assembly.GetType("UnityEngine.SendMouseEvents");
                    System.Reflection.FieldInfo used = smt != null ? smt.GetField("s_MouseUsed", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static) : null;
                    VrLog.Info("aim test: mouseUsed " + (used != null ? used.GetValue(null) : "?") + ", cameras:" + cams);
                }
            }

            if (!loggedFirstFrame)
            {
                string names = "";
                foreach (Camera c in stack) names += " " + c.name + "(" + c.depth + ")";
                VrLog.Info("first eyes: window " + Screen.width + "x" + Screen.height
                           + ", eyes " + (int)eyeRects[0].width + "x" + (int)eyeRects[0].height
                           + ", cameras:" + names);
                loggedFirstFrame = true;
            }
        }

        /// <summary>
        /// The interface, again, into a texture the size of the window: every camera that draws
        /// it -- not the eyes, not screen effects, not cameras painting a backdrop -- in depth
        /// order. With the game view shown, the world goes in as well.
        /// </summary>
        // Counts the menus' drawings (sent as `u`): the plugin copies a menu again only when it
        // was drawn again or moved.
        uint uiSerial;

        void RenderUi()
        {
            VrProf.Start();
            uiSerial++;
            // Where each menu is in the picture about to be rendered: the composite crops with
            // these, not with where the menus are by the time it paints (a frame or two later,
            // with uirate 2). Cropping by the newer rectangle showed pieces of neighbouring menus
            // while one moved or resized (the block bar inside the level editor's window).
            uiRects.Clear();
            foreach (VrPane p in panes) uiRects[p.Name] = p.Rect;
            if (uiTexture == null || uiTexture.width != Screen.width || uiTexture.height != Screen.height)
            {
                if (uiTexture != null)
                {
                    uiTexture.Release();
                    Destroy(uiTexture);
                }
                uiTexture = new RenderTexture(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32);
                uiTexture.name = "BesiegeVR interface";
                uiTexture.Create();
            }

            uiStack.Clear();
            foreach (Camera c in Camera.allCameras)
            {
                if (c.targetTexture != null || c == compositor) continue;
                if (IsEyeCamera(c))
                {
                    if (GameViewShown) uiStack.Add(c);
                    continue;
                }
                bool backdrop = c.clearFlags == CameraClearFlags.SolidColor || c.clearFlags == CameraClearFlags.Skybox;
                if (!panel.IsOwn(c) && (c.cullingMask == 0 || (backdrop && !GameViewShown))) continue;
                uiStack.Add(c);
            }
            uiStack.Sort(CompareDepth);
            raisedDrawn.Clear();
            fanUi.FindRaised();
            VrProf.Mark("ui.findraised");
            RenderMenusApart();
            VrProf.Mark("ui.apart");
            RenderRaised();
            VrProf.Mark("ui.raised");
            // The whole interface in one picture, only when some menu is painted from it: with
            // every menu drawn apart (the level's two bars) it was a third of the cost for nothing.
            if (WholeNeeded())
                foreach (Camera c in uiStack)
                {
                    c.targetTexture = uiTexture;
                    c.Render();
                    c.targetTexture = null;
                }
            VrProf.Mark("ui.whole");
            haveUi = true;
        }

        /// <summary>Whether Composite will paint any menu from the shared picture (uiTexture):
        /// the same choice it makes, after the menus were drawn apart.</summary>
        bool WholeNeeded()
        {
            foreach (VrPane p in panes)
            {
                if (p.Atlas.width <= 0f || p.OwnPicture || preview.Texture(p.Name) != null) continue;
                RenderTexture own;
                if (raisedDrawn.Contains(p.Name) && raisedTextures.TryGetValue(p.Name, out own) && own != null) continue;
                if (p.Root == null && uguiDrawn) continue;
                return true;
            }
            return false;
        }

        // --- raised in VR: hovered buttons, popups and tips of the fanned bars ----------------

        readonly Dictionary<string, RenderTexture> raisedTextures = new Dictionary<string, RenderTexture>();
        readonly List<string> raisedTextureNames = new List<string>();
        readonly HashSet<string> raisedDrawn = new HashSet<string>();
        readonly HashSet<Renderer> raisedKeep = new HashSet<Renderer>();
        readonly List<Renderer> raisedHidden = new List<Renderer>();

        readonly List<VrPane> tipPanes = new List<VrPane>();

        // Tips (lift 3) go after every other pane: the plugin submits layers in pane order, and the
        // hovered button and the block's 3D model, listed after the block's card, covered the tip
        // of its arrow (on the block's top edge) and the card's bottom line.
        void TipsLast()
        {
            tipPanes.Clear();
            for (int i = panes.Count - 1; i >= 0; i--)
                if (panes[i].Lift == 3)
                {
                    tipPanes.Insert(0, panes[i]);
                    panes.RemoveAt(i);
                }
            panes.AddRange(tipPanes);
        }

        // Last frame's raised parts, as panes of their own, after the menu they rise from: the
        // plugin draws each a little in front of it (docs/PROTOCOL.md, `n`).
        void AddRaisedPanes()
        {
            // The machine keys float as their keys, like the bars' buttons (VrKeyMenu).
            for (int i = 0; i < panes.Count; i++)
                if (panes[i].Name == VrKeyMenu.Name || VrKeyboard.IsPane(panes[i].Name)) panes[i].SeeThrough = true;
            if (!VrSettings.FanUi) return;
            int count = panes.Count;
            // The fanned bars float as their buttons, without the black between them.
            foreach (string raw in VrSettings.FanMenus.Split(','))
                for (int i = 0; i < count; i++)
                    if (panes[i].Name == raw.Trim()) panes[i].SeeThrough = true;
            foreach (VrFanUi.Raised r in fanUi.RaisedParts)
            {
                bool parent = r.Parent.Length == 0;   // a window of its own (settings)
                for (int i = 0; i < panes.Count; i++)   // settings' tips: settings, added just before
                    if (panes[i].Name == r.Parent) parent = true;
                if (!parent || r.Rect.width < 2f || r.Rect.height < 2f) continue;
                VrPane p = new VrPane();
                p.Name = r.Name;
                p.Rect = r.Rect;
                p.Lift = r.Lift;
                p.Parent = r.Parent;
                p.Anchor = r.Anchor;
                p.SeeThrough = true;
                p.Linear = r.Linear;
                p.Solid = r.Solid;
                p.Big = r.Big;
                p.OwnPicture = true;
                panes.Add(p);
            }
        }

        static bool IsFanMenu(string name)
        {
            if (!VrSettings.FanUi) return false;
            foreach (string raw in VrSettings.FanMenus.Split(','))
                if (raw.Trim() == name) return true;
            return false;
        }

        // What a raised part draws: its renderers, less those raised on their own.
        void Kept(VrFanUi.Raised r, HashSet<Renderer> into)
        {
            foreach (Transform keep in r.Keep)
            {
                if (keep == null) continue;
                foreach (Renderer rend in keep.GetComponentsInChildren<Renderer>(false))
                {
                    if (!rend.enabled) continue;
                    bool skipped = false;
                    foreach (Transform s in r.Skip)
                        if (s != null && rend.transform.IsChildOf(s)) skipped = true;
                    if (!skipped) into.Add(rend);
                }
            }
        }

        /// <summary>
        /// Each raised part drawn alone over black (everything else of the interface switched
        /// off, put back at once: no game code runs) and its rectangle copied into a picture of
        /// its own, which Composite paints into its tile. The plugin makes the black see-through.
        /// </summary>
        void RenderRaised()
        {
            if (fanUi.RaisedParts.Count == 0 || Application.isLoadingLevel) return;
            EnsureApartTexture();
            GameObject hud = GameObject.Find("HUD");
            GameObject tips = GameObject.Find("_PERSISTENT/BLOCKS/Tooltips (runtime)");
            foreach (VrFanUi.Raised r in fanUi.RaisedParts)
            {
                raisedKeep.Clear();
                Kept(r, raisedKeep);
                if (r.Keep.Count == 0)
                {
                    // Gone a moment ago, kept listed: an empty (see-through) picture.
                    RenderTexture empty = OwnTexture(r.Name, (int)r.Rect.width, (int)r.Rect.height);
                    RenderTexture keepActive = RenderTexture.active;
                    RenderTexture.active = empty;
                    GL.Clear(true, true, Color.black);
                    RenderTexture.active = keepActive;
                    raisedDrawn.Add(r.Name);
                    continue;
                }
                // A key of the VR keyboard is drawn alone, by its own camera: with the interface's
                // cameras, Unity UI under it (the multiverse menu) showed round the risen key.
                if (VrKeyboard.IsPane(r.Parent) && r.Keep.Count > 0 && keyboard.RenderAlone(apartTexture, r.Keep[0]))
                {
                    CopyRaised(r);
                    continue;
                }
                raisedHidden.Clear();
                HideAllBut(hud, raisedKeep);
                HideAllBut(tips, raisedKeep);
                // A button of a menu outside HUD (the title's, options): its own root, too.
                foreach (Transform k in r.Keep)
                    if (k != null && (hud == null || k.root != hud.transform)) HideAllBut(k.root.gameObject, raisedKeep);
                ShiftKept(r, true);
                RenderTexture was = RenderTexture.active;
                RenderTexture.active = apartTexture;
                GL.Clear(true, true, Color.black);
                if (Backed(r)) DrawBacking(r);
                RenderTexture.active = was;
                foreach (Camera c in uiStack)
                {
                    // Cleared above; a clearing camera (the panel's own black) would wipe the backing.
                    if ((c.clearFlags == CameraClearFlags.SolidColor || c.clearFlags == CameraClearFlags.Skybox)) continue;
                    c.targetTexture = apartTexture;
                    c.Render();
                    c.targetTexture = null;
                }
                ShiftKept(r, false);
                foreach (Renderer h in raisedHidden)
                    if (h != null) h.enabled = true;
                raisedHidden.Clear();
                CopyRaised(r);
            }
        }

        // The raised part's rectangle of the one-menu picture into a picture of its own.
        void CopyRaised(VrFanUi.Raised r)
        {
            int x = Mathf.Clamp((int)r.Rect.x, 0, apartTexture.width - 1);
            int w = Mathf.Clamp((int)r.Rect.width, 1, apartTexture.width - x);
            int top = Mathf.Clamp((int)r.Rect.y, 0, apartTexture.height - 1);
            int h2 = Mathf.Clamp((int)r.Rect.height, 1, apartTexture.height - top);
            RenderTexture own = OwnTexture(r.Name, w, h2);
            Graphics.CopyTexture(apartTexture, 0, 0, x, apartTexture.height - top - h2, w, h2, own, 0, 0, 0, 0);
            raisedDrawn.Add(r.Name);
        }

        readonly List<Vector3> shiftedFrom = new List<Vector3>();

        // A part Besiege drew partly off the screen (VrFanUi.Raised.Shift) is moved onto it for
        // its own render, by the same window pixels through the camera that draws it, and back.
        void ShiftKept(VrFanUi.Raised r, bool on)
        {
            if (r.Shift == Vector2.zero) return;
            if (!on)
            {
                for (int i = 0; i < r.Keep.Count && i < shiftedFrom.Count; i++)
                    if (r.Keep[i] != null) r.Keep[i].position = shiftedFrom[i];
                shiftedFrom.Clear();
                return;
            }
            shiftedFrom.Clear();
            foreach (Transform k in r.Keep)
            {
                shiftedFrom.Add(k != null ? k.position : Vector3.zero);
                if (k == null) continue;
                Camera cam = null;
                // Besiege's mesh interface is drawn by an orthographic camera (HUD Cam); the
                // mod's uGUI camera, perspective, sees the layer too.
                foreach (Camera c in uiStack)
                    if ((c.cullingMask & (1 << k.gameObject.layer)) != 0 && (cam == null || (c.orthographic && !cam.orthographic))) cam = c;
                if (cam == null) continue;
                Vector3 at = cam.WorldToScreenPoint(k.position);
                Vector3 to = at + new Vector3(r.Shift.x, -r.Shift.y, 0f);   // screen y is up
                k.position = cam.ScreenToWorldPoint(to);
            }
        }

        // A tip, and a raised button of a menu that is not a fanned bar (whose tiles are their
        // own), get a dark rounded card behind them: raised over the rest of the menu, the level
        // editor's tips and icons were see-through where Besiege draws nothing behind them.
        bool Backed(VrFanUi.Raised r)
        {
            // The bars' and the settings' tips have a bubble of their own, turned with the fan: a
            // card behind it showed as a second, unturned rectangle.
            // A world's name and its levels' names float over the islands with nothing behind
            // them: the name's title has a collider, rose on hover and stood on a dark card.
            if (r.Parent == "Title_KingdomName" || r.Parent.StartsWith("Title_") && r.Parent.EndsWith("_TT")) return false;
            // A tip whose text runs out of its own bubble (symmetry's pivot) gets the card anyway.
            if (r.Linear) return false;   // the value ruler: nothing behind its ticks
            // A key of the VR keyboard rises on its own rounded tile: a card behind it was a second background.
            if (VrKeyboard.IsPane(r.Parent)) return false;
            if (r.Backing) return true;
            return (r.Kind == "tip" || r.Kind == "hover") && !IsFanMenu(r.Parent) && r.Parent != "Settings";
        }

        const int BackingCorner = 16;    // pixels of the window
        const int BackingPad = 10;
        Texture2D backing;

        void DrawBacking(VrFanUi.Raised r)
        {
            // Where it was drawn this frame (VrFanUi measures tips between their placing and their
            // drawing); measuring the renderers here instead found them where the game keeps them.
            Rect box = r.Content;
            if (box.width < 1f || box.height < 1f) return;
            // A tip with a background of its own: the card is that background, no larger.
            if (r.TipBg.width >= 2f * BackingCorner && r.TipBg.height >= 2f * BackingCorner)
                box = Rect.MinMaxRect(Mathf.Max(r.TipBg.xMin, r.Rect.xMin + 1f), Mathf.Max(r.TipBg.yMin, r.Rect.yMin + 1f),
                                      Mathf.Min(r.TipBg.xMax, r.Rect.xMax - 1f), Mathf.Min(r.TipBg.yMax, r.Rect.yMax - 1f));
            else box = Rect.MinMaxRect(Mathf.Max(box.xMin - BackingPad, r.Rect.xMin + 1f), Mathf.Max(box.yMin - BackingPad, r.Rect.yMin + 1f),
                                  Mathf.Min(box.xMax + BackingPad, r.Rect.xMax - 1f), Mathf.Min(box.yMax + BackingPad, r.Rect.yMax - 1f));
            if (box.width < 2f * BackingCorner || box.height < 2f * BackingCorner) return;
            if (backing == null) backing = MakeBacking();
            GL.PushMatrix();
            GL.LoadPixelMatrix(0f, apartTexture.width, 0f, apartTexture.height);
            // Nine pieces: the corners at their own size, edges and middle stretched.
            float c = BackingCorner;
            float[] xs = { box.xMin, box.xMin + c, box.xMax - c, box.xMax };
            float[] ys = { box.yMin, box.yMin + c, box.yMax - c, box.yMax };
            float[] us = { 0f, 0.25f, 0.75f, 1f };
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    Rect piece = Rect.MinMaxRect(xs[i], ys[j], xs[i + 1], ys[j + 1]);
                    Rect source = Rect.MinMaxRect(us[i], 1f - us[j + 1], us[i + 1], 1f - us[j]);
                    DrawOpaque(FromTop(piece), backing, source);
                }
            GL.PopMatrix();
        }

        // 64 x 64: the fan tiles' dark grey with a rounded corner of 16 in each quarter, black
        // (see-through once keyed) outside it.
        static Texture2D MakeBacking()
        {
            const int n = 64;
            const float rad = 16f;
            Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            t.wrapMode = TextureWrapMode.Clamp;
            Color dark = new Color(0.07f, 0.07f, 0.08f, 1f);
            Color[] px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float fx = x + 0.5f, fy = y + 0.5f;
                    float qx = Mathf.Max(Mathf.Max(rad - fx, fx - (n - rad)), 0f);
                    float qy = Mathf.Max(Mathf.Max(rad - fy, fy - (n - rad)), 0f);
                    bool inside = qx * qx + qy * qy <= rad * rad;
                    px[y * n + x] = inside ? dark : Color.black;
                }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        RenderTexture OwnTexture(string name, int w, int h)
        {
            w = Mathf.Max(w, 1);
            h = Mathf.Max(h, 1);
            RenderTexture own;
            raisedTextures.TryGetValue(name, out own);
            if (own != null && own.width == w && own.height == h)
            {
                // Lost when the game changes resolution or goes fullscreen (Besiege does, once the
                // title has loaded): a camera recreates its target, CopyTexture's destination is not.
                if (!own.IsCreated()) own.Create();
                return own;
            }
            if (own != null)
            {
                own.Release();
                Destroy(own);
            }
            own = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
            own.name = "BesiegeVR " + name;
            own.Create();
            raisedTextures[name] = own;
            if (!raisedTextureNames.Contains(name)) raisedTextureNames.Add(name);
            return own;
        }

        void HideAllBut(GameObject root, HashSet<Renderer> keep)
        {
            if (root == null) return;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || keep.Contains(r)) continue;
                r.enabled = false;
                raisedHidden.Add(r);
            }
        }

        void EnsureApartTexture()
        {
            if (apartTexture != null && apartTexture.width == uiTexture.width && apartTexture.height == uiTexture.height) return;
            if (apartTexture != null)
            {
                apartTexture.Release();
                Destroy(apartTexture);
            }
            apartTexture = new RenderTexture(uiTexture.width, uiTexture.height, 24, RenderTextureFormat.ARGB32);
            apartTexture.name = "BesiegeVR one menu";
            apartTexture.Create();
        }

        /// <summary>
        /// Each Besiege menu drawn again with the other menus hidden, and its rectangle copied over
        /// the shared picture. On a monitor menus overlap (the block bar's popup rises over the level
        /// editor's window); in VR each is its own panel, and the overlap showed as pieces of one
        /// menu inside another. Hiding is Renderer.enabled, put back at once: no game code runs.
        /// Unity UI windows (no Root) keep the shared picture.
        /// </summary>
        readonly List<Renderer> strays = new List<Renderer>();
        readonly List<Renderer> cardRenderers = new List<Renderer>();
        readonly List<Renderer> cardFound = new List<Renderer>();
        readonly List<Transform> strayParents = new List<Transform>();

        void RenderMenusApart()
        {
            uguiDrawn = false;
            apart.Clear();
            apartMenus.Clear();
            unpackedMenus.Clear();
            // Not while a scene loads: its menus are being destroyed under us.
            if (!VrSettings.MenusApart || Application.isLoadingLevel) return;
            // Menus present but not packed (all but the important window while one is open) are
            // drawn in the shared picture all the same: the important window must be drawn apart
            // from them, or the bars' icons showed inside the Home menu.
            bool unpacked = false;
            foreach (VrPane p in panes)
            {
                if (p.Root != null && p.Atlas.width <= 0f)
                {
                    unpacked = true;
                    Transform m = MenuOf(p);
                    if (m != null && !unpackedMenus.Contains(m)) unpackedMenus.Add(m);
                }
                if (p.Root == null || p.Atlas.width <= 0f || p.Rect.width < 1f || p.Rect.height < 1f) continue;
                apart.Add(p);
                Transform menu = MenuOf(p);
                if (!apartMenus.Contains(menu)) apartMenus.Add(menu);
            }
            // One render per menu, however many button panes it has. With parts raised in VR,
            // every menu is drawn apart, without them: they leave a gap they rise from.
            raisedKeep.Clear();
            foreach (VrFanUi.Raised r in fanUi.RaisedParts) Kept(r, raisedKeep);
            // The win screen's panel is always drawn apart: cut from the shared picture it showed the
            // trumpets and Besiege's dark backdrop.
            // So is the VR keyboard: cut from the shared picture, the Unity UI under it showed in it.
            if (apartMenus.Count < 2 && raisedKeep.Count == 0 && !unpacked && !VrPanes.WinShowing && !keyboard.Shown) return;
            EnsureApartTexture();
            // The HUD's other children, reported as no menu, are drawn in none: one of them left a
            // dark band along the bottom of the block bar's picture.
            // So are the other children of any menu's parent: under the title's `HUD Cam` the planet
            // glow (`Quad Big`, additive, larger than the screen) lay behind the logo and both
            // corner menus, a haze the see-through key could not take out.
            strays.Clear();
            strayParents.Clear();
            GameObject hud = GameObject.Find("HUD");
            if (hud != null) strayParents.Add(hud.transform);
            foreach (Transform menu in apartMenus)
                if (menu != null && menu.parent != null && !strayParents.Contains(menu.parent)) strayParents.Add(menu.parent);
            foreach (Transform parent in strayParents)
                foreach (Transform child in parent)
                    if (!apartMenus.Contains(child))
                        foreach (Renderer r in child.GetComponentsInChildren<Renderer>(false))
                            if (r.enabled && !VrPanes.IsWinButton(r)) strays.Add(r);
            // The block bar's card is no child of the HUD, so no stray; it was hidden only once
            // raised, and on the frame it came up (fading in, not raised yet) or moved it showed
            // inside the tools bar's picture for a frame. It is drawn in its own raised render only.
            cardRenderers.Clear();
            foreach (Transform t in fanUi.BlockTips)
                if (t != null)
                {
                    t.GetComponentsInChildren<Renderer>(false, cardFound);
                    cardRenderers.AddRange(cardFound);
                }
            foreach (Transform menu in apartMenus)
            {
                hiddenMenus.Clear();
                if (menu == null) continue;   // destroyed since Detect
                foreach (Renderer r in strays)
                {
                    if (r == null || !r.enabled || r.transform.IsChildOf(menu)) continue;
                    r.enabled = false;
                    hiddenMenus.Add(r);
                }
                foreach (Transform other in unpackedMenus)
                {
                    if (other == null || other == menu || menu.IsChildOf(other)) continue;
                    foreach (Renderer r in other.GetComponentsInChildren<Renderer>(false))
                    {
                        if (!r.enabled) continue;
                        r.enabled = false;
                        hiddenMenus.Add(r);
                    }
                }
                foreach (Transform other in apartMenus)
                {
                    if (other == menu || other == null) continue;
                    foreach (Renderer r in other.GetComponentsInChildren<Renderer>(false))
                    {
                        // The win screen's flags are menus of their own inside its root: the flags
                        // are drawn without the panel and the panel without them, but each is
                        // drawn with its own parts.
                        if (!r.enabled || (menu.IsChildOf(other) && r.transform.IsChildOf(menu))) continue;
                        r.enabled = false;
                        hiddenMenus.Add(r);
                    }
                }
                foreach (Renderer r in raisedKeep)
                {
                    if (r == null || !r.enabled) continue;
                    r.enabled = false;
                    hiddenMenus.Add(r);
                }
                foreach (Renderer r in cardRenderers)
                {
                    if (r == null || !r.enabled || r.transform.IsChildOf(menu)) continue;
                    r.enabled = false;
                    hiddenMenus.Add(r);
                }
                // The win screen's backdrop, dark over the whole screen, is no part of its panel.
                foreach (Renderer r in VrPanes.WinBackdrops)
                {
                    if (r == null || !r.enabled) continue;
                    r.enabled = false;
                    hiddenMenus.Add(r);
                }
                // Its trumpets and flags are drawn only in their own panes at the view's edges.
                bool flagPane = VrPanes.WinFlags != null && menu.IsChildOf(VrPanes.WinFlags);
                foreach (Renderer r in VrPanes.WinFlagParts)
                {
                    if (r == null || !r.enabled || (flagPane && r.transform.IsChildOf(menu))) continue;
                    r.enabled = false;
                    hiddenMenus.Add(r);
                }
                // The VR keyboard alone, by its own camera: nothing of the game can show in it.
                if (keyboard.Owns(menu)) keyboard.RenderAlone(apartTexture, menu);
                else foreach (Camera c in uiStack)
                {
                    // Not the uGUI windows' camera: the title's achievements list showed inside
                    // the logo's and both corner menus' pictures. The clearing camera stays: without
                    // it the last frame's Unity UI picture showed through.
                    if (panel.IsUiCamera(c)) continue;
                    c.targetTexture = apartTexture;
                    c.Render();
                    c.targetTexture = null;
                }
                foreach (Renderer r in hiddenMenus)
                    if (r != null) r.enabled = true;
                foreach (VrPane p in apart)
                {
                    if (MenuOf(p) != menu) continue;
                    // Texture rows count from the bottom; the pane's rectangle is from the top.
                    // Into a picture of its own: copied back into the shared one, a menu lying
                    // over another (the block mapper over the bars) blanked part of it.
                    int x = Mathf.Clamp((int)p.Rect.x, 0, uiTexture.width - 1);
                    int w = Mathf.Clamp((int)p.Rect.width, 1, uiTexture.width - x);
                    int top = Mathf.Clamp((int)p.Rect.y, 0, uiTexture.height - 1);
                    int h = Mathf.Clamp((int)p.Rect.height, 1, uiTexture.height - top);
                    int y = uiTexture.height - top - h;
                    Graphics.CopyTexture(apartTexture, 0, 0, x, y, w, h, OwnTexture(p.Name, w, h), 0, 0, 0, 0);
                    raisedDrawn.Add(p.Name);
                }
            }
            hiddenMenus.Clear();
            // Unity UI windows (no Root) are cut from the shared picture, where a mesh menu may
            // lie under them: an invisible popup showed a strip of the fanned top bar. Drawn once
            // more with every mesh menu hidden, for them.
            bool ugui = false;
            foreach (VrPane p in panes)
                if (p.Root == null && !p.OwnPicture && p.Atlas.width > 0f) ugui = true;
            if (!ugui) return;
            // Only the Unity UI cameras, over a cleared picture: with the mesh cameras (every mesh
            // menu hidden but those left unpacked) the title's logo, corner buttons and the
            // planet's glow showed behind the achievements list.
            EnsureApartTexture();
            RenderTexture was = RenderTexture.active;
            RenderTexture.active = apartTexture;
            GL.Clear(true, true, Color.clear);
            RenderTexture.active = was;
            foreach (Camera c in uiStack)
            {
                if (!panel.IsUiCamera(c)) continue;
                c.targetTexture = apartTexture;
                c.Render();
                c.targetTexture = null;
            }
            // Into a picture of their own: copied into the shared one, they covered the mesh
            // menus under them (the top bar's tools).
            if (uguiTexture == null || uguiTexture.width != uiTexture.width || uguiTexture.height != uiTexture.height)
            {
                if (uguiTexture != null)
                {
                    uguiTexture.Release();
                    Destroy(uguiTexture);
                }
                uguiTexture = new RenderTexture(uiTexture.width, uiTexture.height, 0, RenderTextureFormat.ARGB32);
                uguiTexture.name = "BesiegeVR Unity UI";
                uguiTexture.Create();
            }
            if (!uguiTexture.IsCreated()) uguiTexture.Create();   // lost on a resolution change, see OwnTexture
            Graphics.CopyTexture(apartTexture, uguiTexture);
            uguiDrawn = true;
        }

        RenderTexture uguiTexture;
        bool uguiDrawn;

        static Transform MenuOf(VrPane p)
        {
            return p.Menu != null ? p.Menu : p.Root;
        }

        /// <summary>Called from the compositor camera's OnPostRender: paints the whole window.</summary>
        public void Composite()
        {
            if (!active || !haveEyes) return;
            GL.PushMatrix();
            GL.LoadPixelMatrix();
            DrawOpaque(FromTop(new Rect(0f, 0f, Screen.width, Screen.height)), Texture2D.blackTexture, Whole);
            if (haveUi)
            {
                foreach (VrPane p in panes)
                {
                    if (p.Atlas.width <= 0f) continue;
                    RenderTexture own = preview.Texture(p.Name);
                    if (own != null)
                    {
                        DrawOpaque(FromTop(p.Atlas), own, Whole);
                        continue;
                    }
                    if (raisedDrawn.Contains(p.Name) && raisedTextures.TryGetValue(p.Name, out own) && own != null)
                    {
                        DrawOpaque(FromTop(p.Atlas), own, Whole);   // drawn apart, into a picture of its own
                        continue;
                    }
                    if (p.OwnPicture) continue;
                    Rect drawn;
                    if (!uiRects.TryGetValue(p.Name, out drawn)) continue;   // not in the picture yet
                    DrawOpaque(FromTop(p.Atlas), p.Root == null && uguiDrawn ? uguiTexture : uiTexture, TextureRect(drawn));
                }
            }
            GL.PopMatrix();
            if (haveUi) DumpPanes();
            VrNative.EyesDrawn(renderedPoseId, eyeTextures[0], eyeTextures[1]);
        }

        // BESIEGEVR_DUMP_PANES="<text>@<seconds>[,<seconds>...]": every pane whose name holds the
        // text, as packed into the window, written to pane-<name>-<seconds>.png in the config
        // folder at those times since start: the picture the plugin crops and shows.
        static readonly string dumpPanes = System.Environment.GetEnvironmentVariable("BESIEGEVR_DUMP_PANES");
        float[] dumpPanesAt;
        int dumpPanesNext;

        string panesNow, panesNowLabel;

        /// <summary>Writes every pane whose name holds `want` at the next frame, as pane-<name>-<label>.png.</summary>
        public void DumpPanesNow(string want, string label)
        {
            panesNow = want;
            panesNowLabel = label;
        }

        public bool PanesDumpPending { get { return panesNow != null; } }

        void DumpPanes()
        {
            if (panesNow != null)
            {
                string want = panesNow, label = panesNowLabel;
                panesNow = null;
                WritePanes(want, label);
            }
            if (string.IsNullOrEmpty(dumpPanes)) return;
            int atSign = dumpPanes.IndexOf('@');
            if (atSign < 0) return;
            if (dumpPanesAt == null)
            {
                List<float> at = new List<float>();
                foreach (string part in dumpPanes.Substring(atSign + 1).Split(',')) if (part.Trim().Length > 0) at.Add(VrSettings.Parse(part, 0f));
                dumpPanesAt = at.ToArray();
            }
            if (dumpPanesNext >= dumpPanesAt.Length || Time.realtimeSinceStartup < dumpPanesAt[dumpPanesNext]) return;
            float when = dumpPanesAt[dumpPanesNext++];
            WritePanes(dumpPanes.Substring(0, atSign), Mathf.RoundToInt(when).ToString());
        }

        void WritePanes(string want, string label)
        {
            int written = 0;
            foreach (VrPane p in panes)
            {
                if (p.Atlas.width < 1f || p.Atlas.height < 1f || p.Name.IndexOf(want) < 0) continue;
                Rect r = FromTop(p.Atlas);
                int x = Mathf.Max(0, Mathf.RoundToInt(r.x)), y = Mathf.Max(0, Mathf.RoundToInt(r.y));
                int w = Mathf.Min(Screen.width - x, Mathf.RoundToInt(r.width)), h = Mathf.Min(Screen.height - y, Mathf.RoundToInt(r.height));
                if (w < 1 || h < 1) continue;
                Texture2D copy = new Texture2D(w, h, TextureFormat.RGB24, false);
                copy.ReadPixels(new Rect(x, y, w, h), 0, 0);
                copy.Apply();
                string file = VrPaths.Config("pane-" + p.Name + "-" + label + ".png");
                System.IO.File.WriteAllBytes(file, copy.EncodeToPNG());
                Destroy(copy);
                written++;
                VrLog.Info("pane dumped to " + file + " (" + p.Atlas + ")");
            }
            VrLog.Info("panes dumped: " + written + " matching \"" + want + "\" (" + label + ")");
        }

        /// <summary>
        /// DrawTexture's default material alpha-blends, and a camera texture's alpha is whatever
        /// the cameras left there (deferred lighting leaves it partial), so stale window content
        /// shows through. Hidden/BlitCopy writes colour as is; it is on the player's always-included
        /// shader list. It samples the texture the other way up from DrawTexture's own material,
        /// hence the flipped rect.
        /// </summary>
        void DrawOpaque(Rect rect, Texture texture, Rect source)
        {
            if (opaque == null && !warnedNoOpaque)
            {
                Shader shader = Shader.Find("Hidden/BlitCopy");
                if (shader != null) opaque = new Material(shader);
                else VrLog.Warn("Hidden/BlitCopy not found; eyes may show old window content through them");
                warnedNoOpaque = true;
            }
            if (opaque != null)
                Graphics.DrawTexture(new Rect(rect.x, rect.yMax, rect.width, -rect.height), texture, source, 0, 0, 0, 0, opaque);
            else
                Graphics.DrawTexture(rect, texture, source, 0, 0, 0, 0);
        }

        static Rect FromTop(Rect r)
        {
            return new Rect(r.x, Screen.height - r.y - r.height, r.width, r.height);
        }

        /// <summary>A window rectangle (top-left) as texture coordinates of a window-sized texture.</summary>
        static Rect TextureRect(Rect r)
        {
            return new Rect(r.x / Screen.width, (Screen.height - r.y - r.height) / Screen.height,
                            r.width / Screen.width, r.height / Screen.height);
        }

        /// <summary>
        /// `vr pick`: the ray the game itself would pick with right now, beside the ray the
        /// pointer meant, and what it hits. Proves ScreenPointToRay follows the controller.
        /// </summary>
        public void LogPick()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                VrLog.Info("pick: no main camera");
                return;
            }
            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            RaycastHit hit;
            string hits = Physics.Raycast(ray, out hit) ? hit.collider.name + " at " + hit.distance.ToString("F2") : "nothing";
            Vector3 aimDirection = aimRotation * Vector3.forward;
            VrLog.Info("pick: pointer " + (Pointing() ? "on" : "off") + ", mouse " + V(Input.mousePosition)
                       + ", game ray " + V(ray.origin) + " -> " + V(ray.direction)
                       + ", aim " + V(aimOrigin) + " -> " + V(aimDirection)
                       + ", angle " + Vector3.Angle(ray.direction, aimDirection).ToString("F2") + " deg, hits " + hits
                       + ", menus at " + VrAtlas.Scale.ToString("F2") + " of full size");
        }

        /// <summary>`vr stats`: where the frame goes, since the last call.</summary>
        public void LogStats()
        {
            int n = Mathf.Max(statFrames, 1);
            VrLog.Info("stats over " + statFrames + " frames: " + (n / Mathf.Max((float)frameSeconds, 1e-3f)).ToString("F0") + " fps"
                       + ", menus " + (detectMs / n).ToString("F2") + " ms, eyes " + (eyesMs / n).ToString("F2") + " ms"
                       + ", interface " + (uiMs / Mathf.Max(uiRenders, 1)).ToString("F2") + " ms x " + uiRenders
                       + ", eyes " + (int)layout.LeftEye.width + " px, " + panes.Count + " menus at "
                       + VrAtlas.Scale.ToString("F2") + ", uirate " + VrSettings.UiRate + ", effects "
                       + (VrSettings.HideEffects ? "hidden" : "shown") + ", screen interface "
                       + (VrSettings.ScreenInterface ? "on" : "off") + ", held to " + pace.Target + " fps ("
                       + VrSettings.FrameRate + ")");
            int gc = System.GC.CollectionCount(0);
            VrLog.Info("stats frames: " + (frameMin == float.MaxValue ? 0f : frameMin * 1000f).ToString("F1") + "-"
                       + (frameMax * 1000f).ToString("F1") + " ms, " + frameLong + " over 1.5 x target, "
                       + (gcAtStats < 0 ? 0 : gc - gcAtStats) + " collections, heap "
                       + (System.GC.GetTotalMemory(false) / (1024 * 1024)) + " MB");
            gcAtStats = gc;
            frameMin = float.MaxValue;
            frameMax = 0f;
            frameLong = 0;
            if (VrProf.On) VrLog.Info("stats sections (ms a frame):" + VrProf.Take(n));
            string seen = "";
            foreach (string name in paneNames) seen += " " + name + "=" + paneFrames[name];
            VrLog.Info("stats menus seen (frames):" + (seen.Length > 0 ? seen : " none"));
            eyesMs = uiMs = detectMs = frameSeconds = 0;
            statFrames = uiRenders = 0;
            paneFrames.Clear();
            paneNames.Clear();
        }

        static string V(Vector3 v)
        {
            return "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ", " + v.z.ToString("F3") + ")";
        }

        /// <summary>
        /// Maps tracking space into the world: world = position + rotation * (scale * local).
        /// The head is at the game camera, with its heading. (A table mode, the world shrunk in
        /// front of the player, was removed: players wanted to be close to the machine.)
        /// </summary>
        void ComputeAnchor(Camera anchor, out Vector3 position, out Quaternion rotation, out float scale)
        {
            Transform t = anchor.transform;
            scale = CurrentScale();
            position = t.position;
            rotation = Quaternion.Euler(0f, VrMath.Yaw(t.rotation), 0f);
        }

        /// <summary>
        /// The title screen's world camera: orthographic, drawing to the screen, drawing world
        /// layers and clearing (so not an overlay). Null when the scene has none.
        /// </summary>
        Camera FindTitleCamera()
        {
            Camera main = Camera.main;
            if (main == null || !pointer.IsOrthographic(main) || main.targetTexture != null || main.cullingMask == 0
                || !main.enabled || !main.gameObject.activeInHierarchy || IsOwnCamera(main)
                || main.clearFlags == CameraClearFlags.Depth || main.clearFlags == CameraClearFlags.Nothing)
                return null;
            return main;
        }

        /// <summary>
        /// The title camera, and any other orthographic screen camera seeing the same view
        /// (same place, same size): the 3D parts of the title drawn in layers of their own.
        /// Interface cameras elsewhere become menus as usual.
        /// </summary>
        void CollectTitleStack(Camera title)
        {
            stack.Clear();
            foreach (Camera c in Camera.allCameras)
            {
                if (c.targetTexture != null || IsOwnCamera(c)) continue;
                // A camera VrPointer holds has mask 0 and is perspective for the moment: still in.
                if (c.cullingMask == 0 && !pointer.Holds(c)) continue;
                if (SameView(c, title)) stack.Add(c);
            }
            stack.Sort(CompareDepth);
        }

        // Part of the title's 3D scene: the title camera, or one seeing exactly the same view
        // (same place, direction and orthographic size). Besiege's logo (Title CAm) and buttons
        // (HUD Cam) use a smaller size and are not: they are floating menus (VrPanes, titleHud),
        // because the game re-aligns them to the corners of whatever their camera's view is
        // every frame, so drawn in 3D they cling to the edges of the eyes. VrPointer clears the
        // orthographic flag while it holds a camera, so the size decides, not the flag.
        static bool SameView(Camera c, Camera title)
        {
            if (c == title) return true;
            return (c.transform.position - title.transform.position).sqrMagnitude < 1e-4f
                   && Quaternion.Angle(c.transform.rotation, title.transform.rotation) < 0.1f
                   && Mathf.Abs(c.orthographicSize - title.orthographicSize) < 1e-3f;
        }

        /// <summary>
        /// Where a title camera draws from. The planets' camera: scaled so its view's height is
        /// TitleSize metres, from a point TitleDistance metres before the scene (its depth found
        /// by raycasts, so zooming in on an island keeps it at arm's length). A camera with
        /// another orthographic size (logo, buttons) is a nearer menu layer: MenuSize metres
        /// high, MenuDistance metres away. `extraFar`: scene units the far plane must reach
        /// beyond the camera's own, when the player stands behind it.
        /// </summary>
        void TitleAnchor(Camera c, out Vector3 position, out Quaternion rotation, out float scale, out float extraFar)
        {
            Transform t = c.transform;
            bool planets = c == titleCamera || Mathf.Abs(c.orthographicSize - titleCamera.orthographicSize) < 1e-3f;
            float height = 2f * Mathf.Max(0.01f, c.orthographicSize);
            float size = planets ? VrSettings.TitleSize : VrSettings.MenuSize;
            float distance = planets ? VrSettings.TitleDistance : VrSettings.MenuDistance;
            if (planets) StepTitleView();
            scale = height / Mathf.Max(0.1f, size);
            // The planets: far enough back that no orbiting world comes near the eye (15 % of
            // the outermost reach beyond it).
            if (planets && !Leveled(t) && titleFx.OrbitReach > 0f)
                distance = Mathf.Max(distance, (titleFx.OrbitReach * 1.1f - titleFx.PlanetRadius) / scale);
            if (planets && !Leveled(t)) distance *= titlePush;
            float back = distance * scale - titleDepth;   // negative: in front of the camera
            rotation = t.rotation;
            position = t.position - t.forward * back;
            if (planets && Leveled(t))
            {
                // A world's islands (LevelSelect*): Besiege looks down on them 28 degrees, and
                // that view taken whole tilted the islands forward in the headset. Level, from
                // the same place on the camera's line through them, turned about them by the
                // right stick (islandYaw): the player looks down on level ground.
                // The view is the mod's own there, fixed when the islands are entered: the middle
                // of the island's levels, Besiege's view direction and scale then. Besiege zooms
                // its camera towards the mouse (the pointer's pixel, anywhere), which moved the
                // view sideways on every island but Ipsilon; the right stick up and down moves the
                // eye towards that middle and back instead (islandZoom).
                IslandView(t, scale);
                Vector3 target = islandTarget;
                scale = islandScale;
                Quaternion turn = Quaternion.Euler(0f, islandYaw, 0f);
                rotation = Quaternion.Euler(0f, islandForwardYaw + islandYaw, 0f);
                position = target - turn * islandForward * (distance * scale * islandZoom) + Vector3.up * (VrSettings.TitleLower * scale);
                back = Vector3.Dot(position - t.position, -t.forward);
                // The sea copied out to the horizon (VrTitleFx.ExtendSea) is that far off.
                back = Mathf.Max(back, VrTitleFx.SeaReach - c.farClipPlane);
            }
            // The planets a little lower than straight ahead: the player looks down on them; and
            // the world in view (the planet, or an expansion's or the sandboxes' world swung in)
            // straight ahead, under the logo: Besiege frames them off to one side.
            else if (planets)
            {
                position += t.up * (VrSettings.TitleLower * scale);
                position += t.right * titleShift;
            }
            extraFar = Mathf.Max(0f, back);
            if (planets)
            {
                TitleEye = position;
                TitleScale = scale;
                TitleFar = c.farClipPlane + extraFar;
            }
        }

        // While an important window is open on the title (options, mods, achievements) the planets
        // stand this many times further off, so the window is in front of them; eased over a
        // fifth of a second. `titleShift`: title units the eye is moved right to stand before the
        // world in view (VrTitleFx.FocusPoint), eased too.
        const float TitlePushed = 2.5f;
        float titlePush = 1f, titleShift;
        int titleStepFrame = -1;
        float nextTitleTrace;

        void StepTitleView()
        {
            if (titleStepFrame == Time.frameCount) return;
            titleStepFrame = Time.frameCount;
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            titlePush = Mathf.MoveTowards(titlePush, VrPanes.ModalOpen ? TitlePushed : 1f, dt * (TitlePushed - 1f) * 5f);
            float want = 0f;
            Vector3 focus = Vector3.zero;
            if (titleCamera != null && titleFx.FocusPoint(titleCamera, out focus))
                want = Vector3.Dot(focus - titleCamera.transform.position, titleCamera.transform.right);
            titleShift = Mathf.Lerp(titleShift, want, 1f - Mathf.Exp(-dt * 4f));
            if (traceHover != null && traceHover.Length > 0 && Time.unscaledTime >= nextTitleTrace)
            {
                nextTitleTrace = Time.unscaledTime + 2f;
                VrLog.Info("title view: focus " + titleFx.FocusName + ", shift " + titleShift + " of " + want + ", push " + titlePush + ", focus off the eye's axis " + (titleCamera != null ? Vector3.Dot(focus - TitleEye, titleCamera.transform.right).ToString("F3") : "?"));
            }
        }

        // The islands' view turned by the right stick, degrees; back to 0 in each new scene.
        float islandYaw;
        string islandScene = "";

        /// <summary>A title camera that looks down on its scene (a world's islands), not
        /// straight ahead like the title's planets.</summary>
        public static bool Leveled(Transform t)
        {
            float pitch = Mathf.DeltaAngle(0f, t.eulerAngles.x);
            return Mathf.Abs(pitch) > 3f;
        }

        void TurnIslands()
        {
            if (islandScene != Application.loadedLevelName)
            {
                islandScene = Application.loadedLevelName;
                islandYaw = 0f;
                islandZoom = 1f;
                islandViewSet = false;
                walked = Vector3.zero;   // a world entered: its default view, wherever the player walked last time
            }
            if (titleCamera == null && !DlcIslands()) return;
            if (titleCamera != null && !Leveled(titleCamera.transform))
            {
                TurnPlanets();
                return;
            }
            islandYaw = Mathf.Repeat(islandYaw + SidewaysStick() * OrbitDegreesPerSecond * Time.unscaledDeltaTime, 360f);
            float up = Mathf.Abs(Link.OrbitY) > Mathf.Abs(Link.Orbit) ? Link.OrbitY : 0f;
            if (TestStick().Length == 2) up = TestStick()[1];
            if (Mathf.Abs(up) > 0.1f)
                islandZoom = Mathf.Clamp(islandZoom * Mathf.Exp(-up * IslandZoomPerSecond * Time.unscaledDeltaTime), IslandZoomMin, IslandZoomMax);
        }

        // The islands' view, fixed when they are entered (TitleAnchor).
        const float IslandZoomPerSecond = 0.9f;   // e-folds of the eye's distance a second, stick full up
        const float IslandZoomMin = 0.3f, IslandZoomMax = 2.5f;
        float islandZoom = 1f, islandScale = 1f, islandForwardYaw, islandSetAt = -1f;
        Vector3 islandTarget, islandForward = Vector3.forward;
        bool islandViewSet;

        void IslandView(Transform t, float scale)
        {
            if (islandViewSet) return;
            if (islandSetAt < 0f || Time.unscaledTime - islandSetAt > 5f) islandSetAt = Time.unscaledTime;
            // Followed for the first second (the depth settles), then held.
            islandScale = scale;
            islandForward = t.forward;
            islandForwardYaw = t.eulerAngles.y;
            islandTarget = t.position + t.forward * titleDepth;
            Vector3 sum = Vector3.zero;
            int n = 0;
            foreach (LoadALevel l in Object.FindObjectsOfType<LoadALevel>())
            {
                if (!l.gameObject.activeInHierarchy) continue;
                sum += l.transform.position;
                n++;
            }
            if (n > 0)
            {
                // The levels' middle, at the height the camera's line meets the ground.
                Vector3 m = sum / n;
                islandTarget = new Vector3(m.x, islandTarget.y, m.z);
            }
            if (Time.unscaledTime - islandSetAt > 1f)
            {
                islandViewSet = true;
                islandSetAt = -1f;
                VrLog.Info("islands: view on " + islandTarget + " (" + n + " levels), scale " + islandScale + ", levels within " + (LevelSpread(islandTarget) / islandScale).ToString("F2") + " m");
            }
        }

        /// <summary>
        /// The expansions' islands, as the other worlds' (TitleAnchor's islands view): level, from
        /// Besiege's line of view through the middle of the levels, as far back as `titleDistance`
        /// at a scale that frames them as Besiege's camera does (the height its view spans there
        /// over `titleSize`), turned and zoomed by the right stick. Fixed a second after entering.
        /// </summary>
        void DlcIslandAnchor(Camera cam, out Vector3 position, out Quaternion rotation, out float scale, out float extraFar)
        {
            Transform t = cam.transform;
            if (!islandViewSet)
            {
                if (islandSetAt < 0f || Time.unscaledTime - islandSetAt > 5f) islandSetAt = Time.unscaledTime;
                Vector3 sum = Vector3.zero;
                int n = 0;
                foreach (LoadALevel l in Object.FindObjectsOfType<LoadALevel>())
                {
                    if (!l.gameObject.activeInHierarchy) continue;
                    sum += l.transform.position;
                    n++;
                }
                Vector3 target = t.position + t.forward * 100f;
                if (n > 0)
                {
                    // The levels' middle, where Besiege's line of view meets their height.
                    Vector3 m = sum / n;
                    float along = Mathf.Abs(t.forward.y) > 0.05f ? (m.y - t.position.y) / t.forward.y : Vector3.Distance(t.position, m);
                    Vector3 onLine = t.position + t.forward * Mathf.Max(1f, along);
                    target = new Vector3(m.x, onLine.y, m.z);
                }
                float d = Vector3.Distance(t.position, target);
                islandScale = 2f * d * Mathf.Tan(Mathf.Clamp(cam.fieldOfView, 5f, 120f) * 0.5f * Mathf.Deg2Rad) / Mathf.Max(0.1f, VrSettings.TitleSize);
                // Their levels spread wider than the other worlds' (about 1 m framed so, against
                // 0.34-0.72 m): shrunk until they reach no further than DlcSpread, the view as near.
                islandScale = Mathf.Max(islandScale, LevelSpread(target) / DlcSpread);
                islandForward = t.forward;
                islandForwardYaw = t.eulerAngles.y;
                islandTarget = target;
                if (Time.unscaledTime - islandSetAt > 1f)
                {
                    islandViewSet = true;
                    islandSetAt = -1f;
                    VrLog.Info("islands: expansion's view on " + islandTarget + " (" + n + " levels), scale " + islandScale + ", levels within " + (LevelSpread(islandTarget) / islandScale).ToString("F2") + " m");
                }
            }
            scale = islandScale;
            Quaternion turn = Quaternion.Euler(0f, islandYaw, 0f);
            rotation = Quaternion.Euler(0f, islandForwardYaw + islandYaw, 0f);
            float back = VrSettings.TitleDistance * scale * islandZoom;
            position = islandTarget - turn * islandForward * back + Vector3.up * (VrSettings.TitleLower * scale);
            // The sea copied out to the horizon (VrTitleFx.ExtendSea) is that far off.
            extraFar = Mathf.Max(0f, VrTitleFx.SeaReach + back - cam.farClipPlane);
            TitleEye = position;
            TitleScale = scale;
            TitleFar = cam.farClipPlane + extraFar;
        }

        const float DlcSpread = 0.65f;   // metres from the middle to the farthest level, expansions' islands

        // Game units from `middle` (level) to the farthest level of the islands shown.
        static float LevelSpread(Vector3 middle)
        {
            float far = 0f;
            foreach (LoadALevel l in Object.FindObjectsOfType<LoadALevel>())
            {
                if (!l.gameObject.activeInHierarchy) continue;
                Vector3 d = l.transform.position - middle;
                d.y = 0f;
                far = Mathf.Max(far, d.magnitude);
            }
            return far;
        }

        static float[] TestStick()
        {
            if (testStick == null)
            {
                testStick = new float[0];
                string[] v = (System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_STICK") ?? "").Split(',');
                if (v.Length == 2) testStick = new float[] { VrSettings.Parse(v[0], 0f), VrSettings.Parse(v[1], 0f) };
            }
            return testStick;
        }

        const float PlanetRadiansPerSecond = 1.5f;
        readonly List<Rigidbody> planets = new List<Rigidbody>();
        static float[] testStick;
        bool loggedPlanetBody;
        float nextPlanetScan;

        /// <summary>
        /// On the title the right stick turns the planet, and with it every world orbiting it
        /// (VrTitleFx lays the orbits out in the planet's turn): sideways about the view's up, as
        /// a right-button drag does in Besiege (PlanetRotateMouse), up and down about the view's
        /// right, its near side going the stick's way. Set on the planet's Rigidbody; its own
        /// angular drag slows it once the stick is let go.
        /// </summary>
        void TurnPlanets()
        {
            float stick = Link.Orbit, tilt = Link.OrbitY;
            // BESIEGEVR_TEST_STICK=x,y: the right stick held there, for a test without controllers.
            if (TestStick().Length == 2)
            {
                stick = testStick[0];
                tilt = testStick[1];
            }
            bool held = Mathf.Abs(stick) >= 0.1f || Mathf.Abs(tilt) >= 0.1f;
            Transform view = titleCamera != null ? titleCamera.transform : null;
            Vector3 up = view != null ? view.up : Vector3.up, right = view != null ? view.right : Vector3.right;
            // Stick right: the near side goes right (as a drag to the right); up: it goes up.
            // Let go, the spin dies away as Besiege's drag does.
            if (!held) return;   // let go: Besiege's angular drag slows the bodies
            planetSpin = (-up * stick + right * tilt) * PlanetRadiansPerSecond;
            if (Time.unscaledTime >= nextPlanetScan)
            {
                nextPlanetScan = Time.unscaledTime + 1f;
                planets.Clear();
                foreach (PlanetRotateMouse p in Object.FindObjectsOfType<PlanetRotateMouse>())
                {
                    Rigidbody rb = p.GetComponent<Rigidbody>();
                    if (rb == null || rb.isKinematic) continue;
                    planets.Add(rb);
                    if (!loggedPlanetBody)
                    {
                        loggedPlanetBody = true;
                        VrLog.Info("title: planet body " + p.name + " constraints " + rb.constraints + ", drag " + rb.angularDrag);
                    }
                }
            }
            // Physics turns the bodies (set directly, the transforms were mostly put back each
            // frame). A body turns about its centre of mass, and the planet's was off its middle:
            // it swung towards the player and back as the stick tipped it. So the planet's centre
            // of mass is put at its fixed middle (VrTitleFx.PlanetCentreRest). The worlds' orbits
            // follow the planet's turn (VrTitleFx.PlaceExpansions): the whole system spins about it.
            Collider pc = titleFx.PlanetCollider();
            foreach (Rigidbody rb in planets)
            {
                if (rb == null) continue;
                Collider own = rb.GetComponent<Collider>();
                if (own != null && own == pc)
                {
                    titleFx.HoldCentre(rb, rb.transform.InverseTransformPoint(titleFx.PlanetCentreRest));
                }
                rb.angularVelocity = planetSpin;
            }
            if (Time.unscaledTime >= nextSpinLog && pc != null && System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_HOVER") != null)
            {
                nextSpinLog = Time.unscaledTime + 2f;
                Rigidbody prb = pc.attachedRigidbody;
                VrLog.Info("title: spin " + planetSpin.magnitude.ToString("F2") + " rad/s, planet middle drawn at " + pc.bounds.center.ToString("F2")
                           + " held " + titleFx.PlanetCentreRest.ToString("F2") + (prb != null ? " com " + prb.worldCenterOfMass.ToString("F2") + " w " + prb.angularVelocity.magnitude.ToString("F2") : ""));
            }
        }

        Vector3 planetSpin;                      // radians a second, world axis
        float nextSpinLog;

        /// <summary>Where the title's eyes are drawn from (the planets' stand-in for the head),
        /// units per metre there, and how far they see: for the star field (VrStars).</summary>
        public static Vector3 TitleEye;
        public static float TitleScale = 1f, TitleFar = 100f;

        /// <summary>
        /// How deep the title's scene sits in front of its camera: rays straight down the
        /// orthographic view from a 3x3 grid, nearest hits, smoothed. Planets have colliders.
        /// </summary>
        void UpdateTitleDepth(Camera c)
        {
            Transform t = c.transform;
            float size = c.orthographicSize;
            float aspect = Screen.height > 0 ? (float)Screen.width / Screen.height : 1.78f;
            int mask = pointer.Holds(c) ? pointer.OriginalMask(c) : c.cullingMask;
            float best = float.MaxValue;
            RaycastHit hit;
            // On the title the planet alone: the other worlds circle it, and the nearest of all
            // hits brought the planet nearer and sent it back as they crossed in front of it.
            // Out of view (Besiege moved on to the expansions' worlds), whatever the rays meet.
            Collider planet = Leveled(t) ? null : titleFx.PlanetCollider();
            bool onPlanet = false;
            for (int pass = planet != null ? 0 : 1; pass < 2 && best == float.MaxValue; pass++)
                for (int gy = -1; gy <= 1; gy++)
                    for (int gx = -1; gx <= 1; gx++)
                    {
                        Vector3 origin = t.position + t.right * (gx * 0.5f * size * aspect) + t.up * (gy * 0.5f * size);
                        bool met = pass == 0 ? planet.Raycast(new Ray(origin, t.forward), out hit, c.farClipPlane)
                                             : Physics.Raycast(origin, t.forward, out hit, c.farClipPlane, mask, QueryTriggerInteraction.Ignore);
                        if (met && hit.distance < best) { best = hit.distance; onPlanet = pass == 0; }
                    }
            // The planet in view: its depth from its middle and radius, not its surface. Turned by
            // the stick, its towers and hills came nearer and went, and the whole title changed size.
            if (onPlanet)
                best = Mathf.Max(0.1f * titleFx.PlanetRadius, Vector3.Dot(titleFx.PlanetCentreRest - t.position, t.forward) - titleFx.PlanetRadius);
            if (best == float.MaxValue)
            {
                if (titleDepth < 0f) titleDepth = size;   // nothing hit yet: about the view's half-height
                return;
            }
            titleDepth = titleDepth < 0f ? best : Mathf.Lerp(titleDepth, best, 0.1f);
        }

        string lastPaneNames = "";

        // The menus found changed: name them once, with their rectangles.
        // A menu's first size, to notice one that suddenly grows (the title's "Join the community"
        // measured the bottom-right quarter of the screen in a headset session): its parts, once.
        readonly Dictionary<string, float> firstArea = new Dictionary<string, float>();
        readonly HashSet<string> grewLogged = new HashSet<string>();

        void LogGrowth()
        {
            foreach (VrPane p in panes)
            {
                if (p.Root == null || p.Lift > 0) continue;
                float area = p.Rect.width * p.Rect.height, first;
                if (!firstArea.TryGetValue(p.Name, out first))
                {
                    firstArea[p.Name] = area;
                    continue;
                }
                if (area < first * 4f || !grewLogged.Add(p.Name)) continue;
                string parts = "";
                foreach (Renderer r in p.Root.GetComponentsInChildren<Renderer>(false))
                {
                    Rect rr;
                    if (r.enabled && VrFanUi.RendRect(r, out rr)) parts += " " + r.name + "(" + r.GetType().Name + " " + (int)rr.x + "," + (int)rr.y + " " + (int)rr.width + "x" + (int)rr.height + ")";
                }
                VrLog.Info("menu " + p.Name + " grew to " + p.Rect + ":" + parts);
            }
        }

        // The names of the menus on screen changed this frame (LogPaneChange); read by the scans
        // that only need doing when a window opens.
        bool menusChanged;
        /// <summary>Counts window opens and closes, for scans elsewhere that wait for one.</summary>
        public static int WindowsSerial;
        string lastWindowNames = "";

        void LogPaneChange()
        {
            LogGrowth();
            string names = "", windows = "";
            foreach (VrPane p in panes)
            {
                names += " " + p.Name;
                if (VrPanes.IsWindow(p.Name) || VrPanes.IsModal(p.Name)) windows += " " + p.Name;
            }
            // Tips and hovered parts come and go all the time; the scans want windows only.
            if (windows != lastWindowNames)
            {
                lastWindowNames = windows;
                menusChanged = true;
                WindowsSerial++;
            }
            if (names == lastPaneNames) return;
            lastPaneNames = names;
            string detail = "";
            foreach (VrPane p in panes)
                detail += " " + p.Name + "(" + (int)p.Rect.x + "," + (int)p.Rect.y + " " + (int)p.Rect.width + "x" + (int)p.Rect.height + ")";
            VrLog.Info("menus:" + (detail.Length > 0 ? detail : " none"));
        }

        // Which cameras draw the eyes changed: say so once, with where they draw from.
        void LogStackChange()
        {
            string names = "";
            for (int i = 0; i < stack.Count; i++) names += " " + stack[i].name;
            if (names == lastStackNames) return;
            lastStackNames = names;
            string detail = "";
            for (int i = 0; i < stack.Count; i++)
                detail += " " + stack[i].name + "(scale " + camScale[i].ToString("F1") + ")";
            VrLog.Info("eye cameras:" + detail + (titleCamera != null ? ", title depth " + titleDepth.ToString("F1") : ""));
            if (titleCamera != null) VrCommands.DumpLayers((1 << 13) | (1 << 19));
        }

        /// <summary>Screen mode's eyes: black, but handed over, so the plugin keeps submitting frames.</summary>
        void ClearEyes()
        {
            for (int e = 0; e < 2; e++)
            {
                Rect r = e == 0 ? layout.LeftEye : layout.RightEye;
                RenderTexture t = EyeTexture(e, (int)r.width, (int)r.height);
                RenderTexture before = RenderTexture.active;
                RenderTexture.active = t;
                GL.Clear(true, true, Color.black);
                RenderTexture.active = before;
                eyeRects[e] = r;
            }
            renderedPoseId = Link.PoseId;
            haveEyes = true;
        }

        // With a ray on a menu the plugin sends the right stick's up and down as the mouse wheel too,
        // to scroll the menu's list; Besiege zooms its camera with the same wheel, so the camera
        // moved unlike with the ray off the menu. Its zoom is held off while the mouse is on one
        // (Besiege's own counter, as its scroll lists use), and let go when VR stops.
        bool zoomHeld;
        void HoldZoom(bool on)
        {
            if (on == zoomHeld) return;
            zoomHeld = on;
            StatMaster.DisableCameraZoom(on);
        }

        // The god tools (VrGodTools): both grips and the pointing ray in the world, at the eyes' moment.
        readonly VrGodTools godTools = new VrGodTools();
        readonly VrBoxSelect boxSelect = new VrBoxSelect();
        readonly VrDragMark dragMark = new VrDragMark();
        readonly VrValueDrag valueDrag = new VrValueDrag();
        float testBox = -2f;
        bool testBoxLevel;
        float testIntersect = -2f;
        uint scalePadWas;
        bool boxArmed;
        float scaleSaveAt = -1f;
        float testDrag = -2f;
        float testSkins = -2f;

        // BESIEGEVR_TEST_SKINS=<seconds>: then the Paint tool's skin list opens (SkinPaintTool.Open),
        // and its packs and pages are logged.
        void TestSkins()
        {
            if (testSkins == -2f) testSkins = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_SKINS") ?? "", -1f);
            if (testSkins < 0f || Time.realtimeSinceStartup < testSkins) return;
            testSkins = -1f;
            foreach (SkinPaintTool t in Resources.FindObjectsOfTypeAll<SkinPaintTool>())
            {
                if (!t.gameObject.activeInHierarchy) continue;
                t.Open();
                System.Reflection.PropertyInfo pages = typeof(SkinPaintTool).GetProperty("numOfPages", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                VrLog.Info("skins test: opened " + t.name + ", " + (t.skinPacks != null ? t.skinPacks.Count : -1) + " packs, "
                           + (t.icons != null ? t.icons.Count : -1) + " icons, pages " + (pages != null ? pages.GetValue(t, null) : "?"));
                return;
            }
            VrLog.Info("skins test: no active SkinPaintTool");
        }
        Selectors.ValueHolder testHolder;
        bool testDragDown;

        // BESIEGEVR_TEST_DRAG=<seconds>: from then, every 6 s, a drag on the first value box shown
        // (open one first, e.g. with BESIEGEVR_CLICK_UI): pressed at its middle, moved 400 pixels
        // right over 3 s, held 1 s, let go.
        float testMapper = -2f;
        // BESIEGEVR_TEST_DRAG_PATH: the test drags the first box whose path holds this.
        // BESIEGEVR_TEST_DRAG_PX: how far right (negative: left) the test drags, 400 px by default.
        static readonly float testDragPixels = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_DRAG_PX") ?? "", 400f);
        static readonly string testDragPath = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_DRAG_PATH") ?? "";
        bool loggedHolders;

        void TestDrag(float since)
        {
            float t = since % 6f;
            if (testHolder == null || !testHolder.isActiveAndEnabled)
            {
                testHolder = null;
                // An open block mapper's boxes first (BESIEGEVR_TEST_MAPPER opens one).
                Transform mapper = BlockMapper.IsOpen && BlockMapper.CurrentInstance != null ? BlockMapper.CurrentInstance.transform : null;
                foreach (Selectors.ValueHolder h in Object.FindObjectsOfType<Selectors.ValueHolder>())
                    if (h.isActiveAndEnabled && h.GetComponentInChildren<Collider>() != null && (mapper == null || h.transform.IsChildOf(mapper))
                        && (testDragPath.Length == 0 || VrValueDrag.PathOf(h.transform).IndexOf(testDragPath, System.StringComparison.OrdinalIgnoreCase) >= 0))
                    { testHolder = h; break; }
                if (testHolder == null && !loggedHolders && testDragPath.Length > 0)
                {
                    loggedHolders = true;
                    foreach (Selectors.ValueHolder h in Object.FindObjectsOfType<Selectors.ValueHolder>())
                        VrLog.Info("value drag test: no match, holder " + VrValueDrag.PathOf(h.transform) + " active " + h.isActiveAndEnabled);
                }
                if (testHolder == null && mapper != null && !loggedHolders)
                {
                    loggedHolders = true;
                    foreach (Selectors.ValueHolder h in Object.FindObjectsOfType<Selectors.ValueHolder>())
                        VrLog.Info("value drag test: holder " + VrValueDrag.PathOf(h.transform) + " active " + h.isActiveAndEnabled
                                   + " collider " + (h.GetComponentInChildren<Collider>() != null) + ", mapper " + VrValueDrag.PathOf(mapper));
                }
                if (testHolder == null) return;
                Collider tc = testHolder.GetComponentInChildren<Collider>();
                Camera tcam = VrPanes.CameraFor(testHolder.gameObject.layer);
                VrLog.Info("value drag test: " + testHolder.name + " = " + testHolder.ValueNumber + ", layer " + testHolder.gameObject.layer
                           + ", collider " + VrName.Of(tc.transform) + " layer " + tc.gameObject.layer + " enabled " + tc.enabled
                           + ", camera " + (tcam != null ? VrName.Of(tcam.transform) + " at " + tcam.WorldToScreenPoint(tc.bounds.center) : "none"));
            }
            Collider c = testHolder.GetComponentInChildren<Collider>();
            Camera cam = VrPanes.CameraFor(testHolder.gameObject.layer);
            if (c == null || cam == null) return;
            Vector3 mid = cam.WorldToScreenPoint(c.bounds.center);
            bool down = t < 4f;
            Vector3 mouse = mid + Vector3.right * (testDragPixels * Mathf.Clamp01(t / 3f));
            valueDrag.Update(down && !testDragDown, down, mouse);
            if (testDragDown && !down)
                VrLog.Info("value drag test: let go at " + testHolder.ValueNumber + ", snap entity " + EntityTranslateTool.SNAP_VALUE + ", plugin x " + Link.DragX + ", snap position " + StatMaster.Mode.Transform.Snap.position
                           + ", rotation " + StatMaster.Mode.Transform.Snap.rotation);
            testDragDown = down;
        }
        readonly VrGodButtons godButtons = new VrGodButtons();
        readonly Vector3[] godHandPos = new Vector3[2];
        readonly Quaternion[] godHandRot = new Quaternion[2];
        readonly bool[] godHandOk = new bool[2];
        static string testGod;
        float testBatLog;
        float testEntityAt = -2f;
        int testEntityId = 1002;
        string testEntityName;

        // A level object's id by its prefab's name (BESIEGEVR_TEST_ENTITY=<name>@<seconds>); every
        // name is logged when none matches.
        static int EntityId(string name)
        {
            string all = "";
            foreach (object pair in (System.Collections.IEnumerable)PrefabMaster.LevelPrefabs)
            {
                object inner = pair.GetType().GetProperty("Value").GetValue(pair, null);
                System.Reflection.PropertyInfo values = inner != null ? inner.GetType().GetProperty("Values") : null;
                System.Collections.IEnumerable list = values != null ? values.GetValue(inner, null) as System.Collections.IEnumerable : null;
                if (list == null) continue;
                foreach (object o in list)
                {
                    LevelPrefab lp = o as LevelPrefab;
                    if (lp == null) continue;
                    if (string.Equals(lp.name, name, System.StringComparison.OrdinalIgnoreCase)) return lp.ID;
                    all += " " + lp.name + "=" + lp.ID;
                }
            }
            VrLog.Info("entity test: no level object " + name + "; there are:" + all);
            return -1;
        }

        static readonly bool testSwing = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_SWING") == "1";

        void GodTools(Quaternion unturn, Vector3 anchorPosition, Quaternion anchorRotation, float scale)
        {
            bool level = titleCamera == null && !screenMode && Camera.main != null;
            for (int h = 0; h < 2; h++)
            {
                godHandOk[h] = Link.HandActive[h];
                if (!godHandOk[h]) continue;
                godHandPos[h] = anchorPosition + anchorRotation * ((unturn * (Link.HandPos[h] - originPosition)) * scale);
                godHandRot[h] = anchorRotation * (unturn * Link.HandRot[h]);
            }
            Vector3 origin = Vector3.zero, dir = Vector3.forward;
            bool aim = Link.PointerActive;
            if (aim)
            {
                origin = anchorPosition + anchorRotation * ((unturn * (Link.AimPos - originPosition)) * scale);
                dir = anchorRotation * (unturn * Link.AimRot) * Vector3.forward;
            }
            // BESIEGEVR_TEST_GOD=wind|meteor|sun: that tool at the machine from 10 m while the level
            // simulates; held throughout (the wind 5 s of every 8), the meteor pulled every 3 s.
            if (testGod == null) testGod = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_GOD") ?? "";
            bool test = testGod == "wind" || testGod == "meteor" || testGod == "sun";
            // =bats: the swords switched on once the level simulates (as a player does from the
            // fold-out), and the machine's first body's speed logged each second: made at the world's
            // origin and swept to the hand, they flung the starting block.
            if (testGod == "bats")
            {
                bool simNow = level && StatMaster.levelSimulating;
                VrSettings.GodTool = simNow ? "bats" : "";
                Machine bm = Machine.Active();
                if (simNow && bm != null && bm.SimulationMachine != null && Time.time >= testBatLog)
                {
                    testBatLog = Time.time + 1f;
                    Rigidbody first = bm.SimulationMachine.GetComponentInChildren<Rigidbody>();
                    if (first != null) VrLog.Info("god test: swords, " + first.name + " at " + first.position.ToString("F1") + " speed " + first.velocity.magnitude.ToString("F1"));
                }
            }
            // BESIEGEVR_TEST_SWING=1 with =bats: the right hand's sword swings through the machine's first
            // body and back each second, for a test of what a hit does (VrSwordFeel).
            if (testSwing && testGod == "bats" && level && StatMaster.levelSimulating)
            {
                Machine sm = Machine.Active();
                Rigidbody body = sm != null && sm.SimulationMachine != null ? sm.SimulationMachine.GetComponentInChildren<Rigidbody>() : null;
                if (body != null)
                {
                    godHandOk[1] = true;
                    godHandPos[1] = body.worldCenterOfMass + Vector3.back * scale + Vector3.right * (1.5f * Mathf.Sin(Time.time * Mathf.PI * 2f) * scale);
                    godHandRot[1] = Quaternion.identity;
                }
            }
            if (test)
            {
                VrSettings.GodTool = testGod;
                origin = anchorPosition + anchorRotation * ((unturn * ((Link.EyePos[0] + Link.EyePos[1]) * 0.5f - originPosition)) * scale);
                dir = anchorRotation * (unturn * Link.EyeRot[0]) * Vector3.forward;
                Machine m = Machine.Active();
                if (m != null && m.SimulationMachine != null)
                {
                    Vector3 at = m.SimulationMachine.position;
                    Rigidbody first = m.SimulationMachine.GetComponentInChildren<Rigidbody>();
                    if (first != null) at = first.worldCenterOfMass;
                    dir = (at - origin).normalized;
                    // The wind from just below the head, so its dust and twirls are seen going out.
                    if (testGod == "wind") origin += Vector3.down * 0.3f * scale;
                    else origin = at - dir * 10f;
                }
            }
            // The wind in gusts, 5 s on and 3 s off, so its fronts are seen going out and dying away.
            bool firing = test ? (testGod == "meteor" ? Time.time % 3f < 0.2f : testGod != "wind" || Time.time % 8f < 5f) : aim && Input.GetMouseButton(0) && !MouseOnMenu();
            godTools.Update(level, godHandPos, godHandRot, godHandOk, scale, origin, dir, firing, test || aim && !MouseOnMenu());
            // BESIEGEVR_TEST_BOX=<seconds>: from then, a box swept from the head, 25 degrees across in a
            // second, at the machine, as if the trigger were held, from 30 cm right of and below the
            // head (from the eye its edges were seen end-on); again every 6 s.
            // BESIEGEVR_TEST_INTERSECT=<seconds>: from then, Besiege's "intersecting" warning every second,
            // as if a block were placed into another (the first time, where its text is logged).
            if (testIntersect == -2f) testIntersect = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_INTERSECT") ?? "", -1f);
            if (testIntersect >= 0f && Time.realtimeSinceStartup > testIntersect && level)
            {
                testIntersect = Time.realtimeSinceStartup + 1f;
                IntersectWarning.Warning();
                IntersectWarning w = Object.FindObjectOfType<IntersectWarning>();
                if (w != null && w.text != null)
                {
                    string path = w.text.name;
                    for (Transform t = w.text.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                    VrLog.Info("intersect test: warning shown, its text at " + path + " \"" + w.text.text + "\"");
                }
            }
            // BESIEGEVR_TEST_ENTITY=<id or name>@<seconds>: in the level editor, that level object added by the
            // machine and opened in the level's modify tool (its mapper), as a click with that tool does.
            if (testEntityAt == -2f)
            {
                string e = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_ENTITY") ?? "";
                int at = e.IndexOf('@');
                testEntityAt = at > 0 ? VrSettings.Parse(e.Substring(at + 1), -1f) : -1f;
                if (at > 0 && !int.TryParse(e.Substring(0, at), out testEntityId)) testEntityName = e.Substring(0, at);
            }
            if (testEntityName != null && testEntityAt >= 0f && StatMaster.isMP && LevelEditor.Instance != null)
            {
                testEntityId = EntityId(testEntityName);
                testEntityName = null;
                if (testEntityId < 0) testEntityAt = -1f;
            }
            if (testEntityAt >= 0f && Time.realtimeSinceStartup > testEntityAt && StatMaster.isMP && LevelEditor.Instance != null && Machine.Active() != null)
            {
                testEntityAt = -1f;
                Vector3 c = Machine.Active().BuildingMachine.position + new Vector3(0f, 0f, 4f);
                LevelEditor.Instance.AddEntity(testEntityId, c, Quaternion.identity, Vector3.one, false);
                LevelEditor.Instance.SetActiveTool(StatMaster.Tool.Modify);
                List<LevelEntity> entities = LevelEditor.Instance.Entities;
                LevelEntity added = entities != null && entities.Count > 0 ? entities[entities.Count - 1] : null;
                if (added != null)
                {
                    LevelEditor.Instance.selectionController.Select(new List<ISelectable> { added }, true, false,
                                                                    new List<SelectionTool.AdditionalData>());
                    // As LevelEditor.LateUpdate does on a click with the modify tool.
                    System.Reflection.MethodInfo open = typeof(LevelEditor).GetMethod("OpenBlockMapper",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    GenericEntity ge = added.GetComponent<GenericEntity>();
                    if (open != null && ge != null) open.Invoke(LevelEditor.Instance, new object[] { ge });
                    VrLog.Info("entity test: " + added.name + " added and selected with the modify tool, mapper " + (BlockMapper.IsOpen ? "open" : "closed"));
                }
            }
            if (testBox == -2f) testBox = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_BOX") ?? "", -1f);
            if (testBox >= 0f && Time.realtimeSinceStartup > testBox)
            {
                // In the level editor (opened from the title): three huts by the machine and the level's
                // move tool, so the box is the level objects' (AddPiece.isEditingLevel).
                if (StatMaster.isMP && !testBoxLevel && LevelEditor.Instance != null && Machine.Active() != null)
                {
                    testBoxLevel = true;
                    Vector3 c = Machine.Active().BuildingMachine.position;
                    for (int i = -1; i <= 1; i++)
                        LevelEditor.Instance.AddEntity(1002, c + new Vector3(4f * i, 0f, 4f), Quaternion.identity, Vector3.one, false);
                    LevelEditor.Instance.SetActiveTool(StatMaster.Tool.Translate);
                    VrLog.Info("box select test: 3 huts added, level editor's move tool, editing level " + AddPiece.isEditingLevel);
                }
                float t = (Time.realtimeSinceStartup - testBox) % 6f;
                Vector3 head = anchorPosition + anchorRotation * ((unturn * ((Link.EyePos[0] + Link.EyePos[1]) * 0.5f - originPosition)) * scale);
                Machine m = Machine.Active();
                Vector3 at = m != null && m.BuildingMachine != null ? m.BuildingMachine.position : head + Vector3.forward;
                Vector3 look = (at - head).normalized;
                Vector3 side = Vector3.Cross(Vector3.up, look).normalized;
                Quaternion sweep = Quaternion.AngleAxis(-12f + 25f * Mathf.Clamp01(t - 0.5f), Vector3.up) * Quaternion.AngleAxis(-8f + 12f * Mathf.Clamp01(t - 0.5f), side);
                boxSelect.Test = true;
                Vector3 hand = head + (side * 0.3f - Vector3.up * 0.3f) * scale;   // where a right hand would be
                boxSelect.Update(level, hand, sweep * (at - hand).normalized, t < 5f, true, scale);
            }
            else
            {
                // Only a press that starts in the world: one that started on a menu (dragging a
                // value off it) became a press the moment the ray left the menu, and a box opened
                // behind it.
                if (Input.GetMouseButtonDown(0)) boxArmed = aim && !MouseOnMenu() && !valueDrag.Busy;
                if (!Input.GetMouseButton(0)) boxArmed = false;
                boxSelect.Update(level, origin, dir, aim && boxArmed && Input.GetMouseButton(0), aim && !MouseOnMenu(), scale);
            }
        }

        static int islandsLevel = -2;
        static bool islandsShown;

        // A world's islands (LevelSelect*), worked out once a scene: the name is a new string a read.
        /// <summary>
        /// An expansion's islands (Splintered Sea, Broken Beyond), settled: seen through a perspective
        /// camera, given the islands' view (DlcIslandAnchor). Never while a scene loads: from an
        /// island into a level the old scene's name came with the level's camera, and the islands'
        /// sea, haze and anchor were set up on the level.
        /// </summary>
        bool DlcIslands()
        {
            if (titleCamera != null || Loading()) return false;
            string scene = Application.loadedLevelName;
            return scene == "LevelSelectWater" || scene == "LevelSelectSpace";
        }

        static bool IslandsShown()
        {
            int level = Application.loadedLevel;
            if (level != islandsLevel)
            {
                islandsLevel = level;
                islandsShown = Application.loadedLevelName.StartsWith("LevelSelect");
            }
            return islandsShown;
        }

        bool MouseOnMenu()
        {
            Vector3 mouse = Input.mousePosition;
            Vector2 top = new Vector2(mouse.x, Screen.height - mouse.y);
            for (int i = 0; i < panes.Count; i++)
                if (panes[i].Name != "GameView" && panes[i].Rect.Contains(top)) return true;
            return false;
        }

        static bool IsNotGameView(VrPane p)
        {
            return p.Name != "GameView";
        }

        /// <summary>Any perspective game camera to stand in: without one the scene is shown as a screen.</summary>
        static bool HasWorldCamera()
        {
            foreach (Camera c in Camera.allCameras)
                if (IsEyeCamera(c)) return true;
            return false;
        }

        /// <summary>
        /// Perspective game cameras drawing to the screen, in depth order. A scene
        /// with none (the title screen is all orthographic) falls back to the main camera.
        /// </summary>
        void CollectStack()
        {
            stack.Clear();
            foreach (Camera c in Camera.allCameras)
                if (IsEyeCamera(c)) stack.Add(c);
            if (stack.Count == 0 && Camera.main != null && Camera.main.targetTexture == null) stack.Add(Camera.main);
            stack.Sort(CompareDepth);
        }

        static int CompareDepth(Camera a, Camera b)
        {
            return a.depth.CompareTo(b.depth);
        }

        // `local`, `turn`: the eye in tracking space, recentred; each camera maps it through its anchor.
        static Material dimMaterial;

        // Besiege's dark see-through over the whole of an eye's picture, behind a modal window
        // (the Home menu). In the eyes, not as a quad of the plugin's: Monado drew nothing of a
        // quad near the head much wider than the view.
        static void DimEye(RenderTexture target)
        {
            if (dimMaterial == null)
            {
                Shader shader = Shader.Find("Particles/Alpha Blended");
                if (shader == null) return;
                dimMaterial = new Material(shader);
                dimMaterial.SetColor("_TintColor", new Color(0.01f, 0.01f, 0.015f, 0.3f));   // the shader doubles it
            }
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = target;
            GL.PushMatrix();
            GL.LoadOrtho();
            dimMaterial.SetPass(0);
            GL.Begin(GL.QUADS);
            GL.Color(Color.white);
            GL.Vertex3(0f, 0f, 0f);
            GL.Vertex3(0f, 1f, 0f);
            GL.Vertex3(1f, 1f, 0f);
            GL.Vertex3(1f, 0f, 0f);
            GL.End();
            GL.PopMatrix();
            RenderTexture.active = before;
        }

        void RenderEye(int eye, RenderTexture target, Vector3 local, Quaternion turn, float[] tan)
        {
            savedPosition.Clear();
            savedRotation.Clear();
            savedRect.Clear();
            savedFov.Clear();
            foreach (Camera c in stack)
            {
                savedPosition.Add(c.transform.localPosition);
                savedRotation.Add(c.transform.localRotation);
                savedRect.Add(c.rect);
            }
            VrMultiverse.Save(Camera.main);

            // Pose the transform rather than overriding the view matrix, so fog,
            // image effects and LOD that read the camera's position agree with it.
            for (int i = 0; i < stack.Count; i++)
            {
                Camera c = stack[i];
                float extraFar = camExtraFar[i];
                c.transform.position = camAnchorPos[i] + camAnchorRot[i] * (local * camScale[i]);
                c.transform.rotation = camAnchorRot[i] * turn;
                VrMultiverse.Hold();   // the multiverse's world hangs from the main camera
                c.targetTexture = target;
                c.rect = Whole;
                // An orthographic camera (the title screen's) is drawn in perspective: the flag
                // is cleared for the render, since setting it resets the projection, and Unity
                // takes some orthographic paths from the flag rather than the matrix.
                bool ortho = c.orthographic;
                if (ortho) c.orthographic = false;
                // Image effects (volumetric fog, ColorfulFog, planar water reflections) rebuild
                // world positions from fieldOfView and aspect, not the projection matrix. Left at
                // the game's 45 degrees under a 100-degree eye, the level's fog sat as a band that
                // slid against head turns and swallowed the mountains when looking down. The
                // properties are set first: setting them resets the projection matrix.
                savedFov.Add(c.fieldOfView);
                c.fieldOfView = 2f * Mathf.Atan((tan[2] - tan[3]) * 0.5f) * Mathf.Rad2Deg;
                c.aspect = (tan[1] - tan[0]) / Mathf.Max(tan[2] - tan[3], 1e-4f);
                c.projectionMatrix = VrMath.Projection(tan[0], tan[1], tan[2], tan[3], c.nearClipPlane, c.farClipPlane + extraFar);
                // The handles' camera (move, turn, scale) clears nothing: on the monitor the main
                // camera renders deferred, so its depth is not in the back buffer and the handles
                // draw over the blocks. In the eye's texture that depth is there, and the handles
                // were cut away wherever a block stood in front of them.
                CameraClearFlags clear = c.clearFlags;
                if (c.name == "3D Hud Cam" && clear == CameraClearFlags.Nothing) c.clearFlags = CameraClearFlags.Depth;
                // The hovered block's outline, from this eye (VrOutline).
                outline.Before(c, eye, target);
                c.Render();
                outline.After();
                if (c == Camera.main) RenderNearSlice(c, target, tan, camScale[i]);
                c.clearFlags = clear;
                if (ortho)
                {
                    c.ResetProjectionMatrix();
                    c.orthographic = true;
                }
            }
            if (VrPanes.ModalOpen) DimEye(target);
            DumpEye(eye, target);

            // Local poses restore correctly whatever the parenting between cameras.
            for (int i = 0; i < stack.Count; i++)
            {
                Camera c = stack[i];
                c.targetTexture = null;
                c.fieldOfView = savedFov[i];
                c.ResetAspect();
                c.ResetProjectionMatrix();
                c.rect = savedRect[i];
                c.transform.localPosition = savedPosition[i];
                c.transform.localRotation = savedRotation[i];
            }
            VrMultiverse.Release();
        }

        // BESIEGEVR_DUMP_EYE="<seconds>[,<seconds>...]": the left eye's render written to
        // eye-<seconds>.png in the config folder at those times since start (the Monado window
        // lies under the fullscreen game and cannot be captured from outside).
        float[] dumpEyeAt;
        int dumpEyeNext;
        string eyeNowLabel;

        /// <summary>Writes the left eye's next render to eye-<label>.png in the config folder.</summary>
        public void DumpEyeNow(string label)
        {
            eyeNowLabel = label;
        }

        public bool EyeDumpPending { get { return eyeNowLabel != null; } }

        public bool TestStarted { get { return testStarted; } }

        public bool SceneSettledNow() { return SceneSettled(Time.realtimeSinceStartup); }

        void DumpEye(int eye, RenderTexture target)
        {
            if (eye != 0 || target == null) return;
            if (dumpEyeAt == null)
            {
                string[] parts = (System.Environment.GetEnvironmentVariable("BESIEGEVR_DUMP_EYE") ?? "").Split(',');
                List<float> at = new List<float>();
                foreach (string part in parts) if (part.Trim().Length > 0) at.Add(VrSettings.Parse(part, 0f));
                dumpEyeAt = at.ToArray();
            }
            string label = eyeNowLabel;
            eyeNowLabel = null;
            if (label == null)
            {
                if (dumpEyeNext >= dumpEyeAt.Length || Time.realtimeSinceStartup < dumpEyeAt[dumpEyeNext]) return;
                label = Mathf.RoundToInt(dumpEyeAt[dumpEyeNext++]).ToString();
            }
            RenderTexture was = RenderTexture.active;
            RenderTexture.active = target;
            Texture2D copy = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            copy.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            copy.Apply();
            RenderTexture.active = was;
            string file = VrPaths.Config("eye-" + label + ".png");
            System.IO.File.WriteAllBytes(file, copy.EncodeToPNG());
            Destroy(copy);
            VrLog.Info("eye dumped to " + file + " (scale " + CurrentScale() + ")" + (Camera.main != null ? hands.Where(Camera.main) : ""));
        }

        Camera nearCamera;

        /// <summary>
        /// What lies nearer than the main camera's near plane: Besiege moves it out with the zoom
        /// (`MouseOrbit.SetNearClip`, up to 10 units), and the controllers, held 0.3 units from
        /// the eye, were cut away whole. The slice from a hand's reach to that plane is drawn
        /// after the main camera with its depth cleared: all of it is in front of everything the
        /// main camera drew, so nothing is wrongly hidden.
        /// </summary>
        void RenderNearSlice(Camera main, RenderTexture target, float[] tan, float scale)
        {
            float near = 0.03f * scale;
            if (main.nearClipPlane <= near * 1.5f) return;
            if (nearCamera == null)
            {
                GameObject g = new GameObject("BesiegeVR near slice");
                Object.DontDestroyOnLoad(g);
                nearCamera = g.AddComponent<Camera>();
                nearCamera.enabled = false;
                nearCamera.renderingPath = RenderingPath.Forward;
                nearCamera.clearFlags = CameraClearFlags.Depth;
                nearCamera.useOcclusionCulling = false;
            }
            nearCamera.transform.position = main.transform.position;
            nearCamera.transform.rotation = main.transform.rotation;
            nearCamera.cullingMask = main.cullingMask;
            nearCamera.targetTexture = target;
            nearCamera.rect = Whole;
            nearCamera.nearClipPlane = near;
            nearCamera.farClipPlane = main.nearClipPlane;
            nearCamera.fieldOfView = main.fieldOfView;
            nearCamera.aspect = main.aspect;
            nearCamera.projectionMatrix = VrMath.Projection(tan[0], tan[1], tan[2], tan[3], near, main.nearClipPlane);
            nearCamera.Render();
            nearCamera.targetTexture = null;
        }

        RenderTexture EyeTexture(int eye, int width, int height)
        {
            RenderTexture rt = eyeTextures[eye];
            if (rt != null && rt.width == width && rt.height == height) return rt;
            if (rt != null)
            {
                rt.Release();
                Destroy(rt);
            }
            rt = new RenderTexture(width, height, 24, RenderTextureFormat.Default);
            rt.antiAliasing = Mathf.Max(1, QualitySettings.antiAliasing);
            rt.name = "BesiegeVR eye " + eye;
            rt.Create();
            eyeTextures[eye] = rt;
            return rt;
        }

        void ReleaseTextures()
        {
            outline.Dispose();
            if (nearCamera != null) Destroy(nearCamera.gameObject);
            nearCamera = null;
            haveEyes = false;
            haveUi = false;
            for (int e = 0; e < 2; e++)
            {
                if (eyeTextures[e] == null) continue;
                eyeTextures[e].Release();
                Destroy(eyeTextures[e]);
                eyeTextures[e] = null;
            }
            if (uiTexture != null)
            {
                uiTexture.Release();
                Destroy(uiTexture);
                uiTexture = null;
            }
            if (apartTexture != null)
            {
                apartTexture.Release();
                Destroy(apartTexture);
                apartTexture = null;
            }
        }
    }
}
