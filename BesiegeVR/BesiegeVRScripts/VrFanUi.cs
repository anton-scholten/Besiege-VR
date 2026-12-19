using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Rearranges Besiege's own toolbar buttons into fans on the screen: rows of buttons side by
    /// side along concentric arcs, each turned so its up points away from the arcs' centre, as
    /// they will stand around a controller in VR. The buttons stay the game's own, so clicking,
    /// hover and tooltips work as ever, on a monitor and, through the menu capture, in VR.
    ///
    /// Top bar (fanned from the top of the screen): the tools on the outer arc, their drop-downs
    /// opening outwards; save, load, undo, redo, delete machine, more, info on the next;
    /// simulation, time, reset camera, options, home on the innermost, which is all a simulation
    /// shows, so nothing moves when one starts or stops. Each row keeps its own arc.
    /// Block bar (fanned from the bottom): the categories on a tight inner arc, the blocks on arcs
    /// above it, at most BlocksPerArc to an arc. The selected block's skin tab stays on it; the
    /// search box sits beside the search button.
    ///
    /// Buttons are moved and turned for good each frame (the game re-aligns its toolbars every
    /// frame, so that is undone rather than fought once). What the game eases or places itself
    /// (drop-downs, popups, tooltips) is moved only for drawing and put back after every camera
    /// has drawn; their colliders are offset to where they were drawn, so they are clicked there.
    /// Everything goes back when the fan is switched off.
    /// </summary>
    public class VrFanUi
    {
        const float Gap = 10f;           // pixels between neighbouring backings, at their inner corners
        const float MaxArc = 150f;       // degrees one arc may span before the row continues on the next
        const float FanArcLimit = 170f;  // the most any arc spans, whatever fanRadius
        const float Top = 360f;          // pixels from the top of the screen to the top bar's outer arc: room for its drop-downs
        const float Bottom = 40f;        // pixels from the bottom of the screen to the block bar's inner arc's ends
        const float BottomArc = 100f;    // degrees the block bar's categories span
        const float Corner = 16f;        // pixels: corner radius of the buttons' backings
        const float PanelLift = 12f;      // world units: the skin panel, past the blocks around it
        const float Lift = 3f;           // world units: tips and open panels brought towards the HUD camera, past the blocks' 3D models

        // The top bar's rows, outer first, in this order. The innermost holds what the game shows
        // during a simulation too, so those buttons stay put when it starts and stops.
        static readonly string[][] TopRows =
        {
            // Without advanced building Besiege swaps mirror for the ground tool and paint for the
            // eraser, and shows the bounds toggle: named here, they went to the end of the middle row.
            new string[] { "Translate Tool", "Rotate Tool", "Mirror Tool", "Ground Tool", "Modify Tool", "Paint Tool", "Erase Tool", "SymmetryTool" },
            new string[] { "Save Button", "Open Button", "Undo Button", "Redo Button", "Destroy", "MORE (old)", "Bounds Toggle", "INFO" },
            new string[] { "PlayButton", "TimeScale", "ResetCam", "SettingsButton", "QuitButton" },
        };
        const int TopOtherRow = 1;       // a button not named above: right end of the middle row
        const int BlocksPerArc = 7;      // the block bar's blocks: at most this many side by side

        class Moved
        {
            public Transform T;
            public Vector3 Local;        // where the game had it
            public Quaternion LocalRot;
            public float OriginalX;      // its screen x then: a row keeps the toolbar's order
            public float Order;          // its place in a named row
            public float W, H;           // its size in pixels, upright
            public float TW, TH;         // its backing's: the same for every button of a bar (the time slider keeps its width)
            public bool Block;
            public float Angle;          // degrees turned on its arc
            public bool TurnAtDraw;      // kept upright for the game, turned only while drawn
            public Vector3 SetLocal;     // where the fan left it last frame: anything else is the game's
            public Quaternion SetRot;
            public bool Placed;
        }

        // A transform moved, turned or resized only for drawing.
        class Drawn
        {
            public Transform T;
            public Vector3 Pos, Scale, Set;
            public Quaternion Rot;
        }

        readonly List<Moved> moved = new List<Moved>();
        readonly Dictionary<Transform, Moved> movedBy = new Dictionary<Transform, Moved>();
        readonly List<Renderer> hidden = new List<Renderer>();      // bar backgrounds; decided each frame
        readonly List<Renderer> drawHidden = new List<Renderer>();  // off for this frame's drawing only
        readonly List<Drawn> drawn = new List<Drawn>();
        readonly List<Transform> drawnAway = new List<Transform>(); // hidden: their colliders out of reach
        readonly HashSet<Transform> buttonSet = new HashSet<Transform>();
        readonly List<Transform> found = new List<Transform>();
        readonly List<MonoBehaviour> behaviours = new List<MonoBehaviour>();
        readonly Dictionary<string, int> logged = new Dictionary<string, int>();
        readonly List<Moved> topRow = new List<Moved>();
        /// <summary>The time scale and progress arcs under the top bar, and the time knob's dial.</summary>
        public readonly VrTimeArcs Arcs = new VrTimeArcs();
        Transform timeTile;          // Besiege's time slider tile: the arc stands in for it, it is not drawn
        Vector2 topCentre;           // the top bar's arcs' centre, pixels from the top left
        float topRadius, topStep, topTallest;
        float topWidest;             // pixels along its arc: the top bar's longest row
        bool topFanned;
        bool loggedStart;

        // BESIEGEVR_TEST_ADVANCED=<seconds>: in a level, advanced building is switched every that
        // many seconds, twice, as Besiege's own key does, for a test of the bars' layout.
        static readonly float testAdvanced = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_ADVANCED") ?? "", 0f);
        int advancedFlips, advancedScene = -1;

        void TestAdvanced()
        {
            if (testAdvanced <= 0f) return;
            if (Application.loadedLevel != advancedScene)
            {
                advancedScene = Application.loadedLevel;
                advancedFlips = 0;
            }
            if (advancedFlips >= 2 || Time.timeSinceLevelLoad < testAdvanced * (advancedFlips + 1)) return;
            advancedFlips++;
            OptionsMaster.BesiegeConfig.AdvancedBuilding = !OptionsMaster.BesiegeConfig.AdvancedBuilding;
            if (ReferenceMaster.onAdvancedBuildingToggled != null) ReferenceMaster.onAdvancedBuildingToggled();
            VrLog.Info("test: advanced building " + OptionsMaster.BesiegeConfig.AdvancedBuilding);
        }

        public void Apply()
        {
            if (!VrSettings.FanUi)
            {
                Restore();
                return;
            }
            VrProf.Start();
            GameObject hud = GameObject.Find("HUD");
            if (hud == null) return;
            TestAdvanced();
            // What was hidden is decided afresh each frame: a panel growing open passes through
            // shapes that look like a bar's background strip (settings did, and lost its labels).
            foreach (Renderer r in hidden)
                if (r != null) r.enabled = true;
            hidden.Clear();
            rigid.Clear();
            stretch.Clear();
            rowAligns.Clear();
            selectedLook.Clear();
            timeTile = null;
            topFanned = false;
            if (!loggedStart)
            {
                loggedStart = true;
                VrLog.Info("fan on for " + VrSettings.FanMenus);
            }
            foreach (string raw in VrSettings.FanMenus.Split(','))
            {
                string name = raw.Trim();
                Transform menu = hud.transform.Find(name);
                if (menu == null || !menu.gameObject.activeInHierarchy) continue;
                bool blockBar = name == "BottomBar";
                found.Clear();
                VrProf.Mark("fa.pre");
                if (blockBar) AllButtons(menu, found);
                else Outermost(menu, found);
                VrProf.Mark("fa.find");
                List<List<Moved>> rows = blockBar ? BlockRows(found) : TopBarRows(found);
                VrProf.Mark("fa.rows");
                // fanRadius (VR MOD tab) scales both arcs: larger is flatter.
                if (blockBar) Fan(rows, false, 520f, BlocksPerArc);
                else Fan(rows, true, Screen.width * 0.45f / Mathf.Sin(MaxArc * 0.5f * Mathf.Deg2Rad) * VrSettings.FanRadius, 0);
                VrProf.Mark("fa.fan");
                HideBackground(menu, found);
                VrProf.Mark("fa.hidebg");
                if (blockBar)
                {
                    PlaceSearchField(menu, rows[0]);
                    PlaceSkinPicker(menu, rows);
                }
                else
                {
                    foreach (List<Moved> row in rows)
                        foreach (Moved m in row)
                        {
                            FollowPopups(m);
                            FollowFoldOut(m);
                        }
                    if (rows.Count > 0)
                        foreach (Moved m in rows[0])
                        {
                            MirrorUp(m);
                            FitBelowTop(m);
                        }
                }
                VrProf.Mark("fa.popups");
                Backings(rows);
                VrProf.Mark("fa.backings");
                LogOnce(name, found);
                bool arcs = !blockBar && topFanned;
                if (arcs) PlaceArcs(menu, rows);
                VrProf.Mark("fa.arcs");
                NoteFanRect(name, rows, arcs);
                VrProf.Mark("fa.rect");
            }
            if (Time.frameCount % 15 == 0) SeparateBars();
            TooltipsInFront();
            VrProf.Mark("fa.tips");
            foreach (Drawn d in drawn)
                if (d.T != null) d.Set = d.T.localPosition;
            foreach (Moved m in moved)
                if (m.T != null)
                {
                    m.SetLocal = m.T.localPosition;
                    m.SetRot = m.T.localRotation;
                    m.Placed = true;
                }
        }

        /// <summary>
        /// After every camera has drawn this frame (the game's and VR's): parts moved only for
        /// drawing go back, so the game's own easing never starts from where they were drawn, and
        /// their colliders stay where they were drawn, for the next frame's clicks.
        /// </summary>
        public void AfterDraw()
        {
            // First noted wins. On a frame with a render, its places were noted in AfterRender,
            // before all of this; on one without, the last render's places come first likewise:
            // after the hidden parts, the open skin picker's skins were sent away on every frame
            // without a render, and a click on a skin hit nothing. Then the bars under a window
            // the mouse is on, hidden, then set outright, then as drawn.
            KeepDrawnTargets();
            // The block bar's open skin list lies over the tools in the game window (the info
            // button under its default skin): a click the ray put on a tool pressed a skin. With the
            // pointing ray on a bar but not on the list, the list takes no clicks, and a click closes
            // it, as a click anywhere else does in Besiege.
            if (skinHolder != null && skinOpen && RayOffSkins)
            {
                if (skinOverlay != null) SendAwayBut(skinHolder, skinOverlay.transform);
                if (Input.GetMouseButtonDown(0) && skinPicker != null && !skinPicker.collapsed)
                {
                    // On its own block or the tab over it the press waits for the release: that
                    // button is the picker's `openButton`, which opens it on release (`Click`), so a
                    // list closed at the press was opened again by the same click.
                    if (MouseOnSkinBlock()) closeSkinsAtUp = true;
                    else skinPicker.Close();
                }
            }
            if (closeSkinsAtUp && !Input.GetMouseButton(0))
            {
                closeSkinsAtUp = false;
                if (skinPicker != null && !skinPicker.collapsed && MouseOnSkinBlock()) skinPicker.Close();
            }
            bool onWindow = MouseOnWindow();
            Transform popup = MouseOnPopup();
            // A popup (a tool's options, symmetry's, the info and toggles panels, the skins) lies over
            // other buttons and the time arc in the game window, and in the headset it is shown
            // larger, in front: with the mouse on it nothing else of the bars takes the click.
            // The settings fold-out reaches down over the block bar's backing (`BLOCK BUTTONS/MenuBG`,
            // nearer the camera), which took the clicks of the VR GOD group's lower row: with the
            // mouse on the fold-out, nothing else of the bars takes the click.
            if (popup == null && !onWindow && settingsShown != null && Time.frameCount - settingsShownFrame < 30
                && settingsShownRect.Contains(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y)))
                popup = settingsShown;
            Arcs.Mute(onWindow || popup != null);
            if (popup != null && !onWindow)
            {
                GameObject hud = GameObject.Find("HUD");
                if (hud != null)
                    foreach (string raw in VrSettings.FanMenus.Split(','))
                    {
                        Transform menu = hud.transform.Find(raw.Trim());
                        if (menu != null) SendAwayBut(menu, popup);
                    }
            }
            if (onWindow)
            {
                GameObject hud = GameObject.Find("HUD");
                if (hud != null)
                    foreach (string raw in VrSettings.FanMenus.Split(','))
                    {
                        Transform menu = hud.transform.Find(raw.Trim());
                        if (menu != null) NoteColliders(menu, true);
                    }
            }
            if (hoverBar.Length > 0)
            {
                GameObject hud = GameObject.Find("HUD");
                if (hud != null)
                    foreach (string raw in VrSettings.FanMenus.Split(','))
                    {
                        string other = raw.Trim();
                        if (other == hoverBar) continue;
                        Transform menu = hud.transform.Find(other);
                        if (menu != null) NoteColliders(menu, true);
                    }
            }
            foreach (Transform t in drawnAway) { NoteColliders(t, true); }
            explicitList.Clear();
            foreach (BoxCollider bc in explicitTargetsKeys()) explicitList.Add(bc);
            foreach (BoxCollider bc in explicitList)
            {
                if (bc == null || colliderTargets.ContainsKey(bc)) continue;
                if (!colliderCentre.ContainsKey(bc))
                {
                    colliderCentre[bc] = bc.center;
                    colliderList.Add(bc);
                }
                colliderTargets[bc] = explicitTargets[bc];
                targetList.Add(bc);
            }
            explicitTargets.Clear();
            UndoLifts();
            foreach (Drawn d in drawn) NoteColliders(d.T, false);
            for (int i = drawn.Count - 1; i >= 0; i--)
            {
                Drawn d = drawn[i];
                if (d.T == null) continue;
                d.T.localScale = d.Scale;
                d.T.localRotation = d.Rot;
                if ((d.T.localPosition - d.Set).sqrMagnitude < 1e-10f) d.T.localPosition = d.Pos;
            }
            drawn.Clear();
            drawnAway.Clear();
            foreach (Renderer r in drawHidden)
                if (r != null) r.enabled = true;
            drawHidden.Clear();
            ApplyColliders();
            PushAreas();
            TracePaintRay();
        }

        // The pushed hover areas' boxes back behind the list's buttons. A box placed where drawn
        // (ApplyColliders, afresh every frame) goes back from there; one the fan never placed keeps
        // its own centre, put back when the list is no longer shrunk or VR stops.
        readonly Dictionary<BoxCollider, Vector3> areaHome = new Dictionary<BoxCollider, Vector3>();
        readonly List<BoxCollider> areaHomeList = new List<BoxCollider>();
        void PushAreas()
        {
            bool active = Time.frameCount - pushedFrame <= 10;
            for (int i = areaHomeList.Count - 1; i >= 0; i--)
            {
                BoxCollider c = areaHomeList[i];
                if (active && c != null && pushedAreas.Contains(c)) continue;
                if (c != null && !colliderCentre.ContainsKey(c)) c.center = areaHome[c];
                areaHome.Remove(c);
                areaHomeList.RemoveAt(i);
            }
            if (!active) return;
            foreach (BoxCollider c in pushedAreas)
            {
                if (c == null) continue;
                Vector3 back = c.transform.InverseTransformVector(pushedBack * AreaPush);
                if (colliderCentre.ContainsKey(c)) c.center += back;   // placed afresh this frame
                else
                {
                    if (!areaHome.ContainsKey(c))
                    {
                        areaHome[c] = c.center;
                        areaHomeList.Add(c);
                    }
                    c.center = areaHome[c] + back;
                }
            }
        }

        void UnpushAreas()
        {
            foreach (BoxCollider c in areaHomeList)
                if (c != null) c.center = areaHome[c];
            areaHome.Clear();
            areaHomeList.Clear();
            pushedAreas.Clear();
            pushedFrame = -100;
        }

        /// <summary>
        /// Each fanned bar's place on screen, by its buttons' click areas: what VR crops as the
        /// bar. Measured whole, a tip or popup showing (raised in VR on its own) widened it, and
        /// the bar's frame and handles jumped in the headset. Grows in 32-pixel steps.
        /// </summary>
        public static readonly Dictionary<string, Rect> FanRects = new Dictionary<string, Rect>();

        void NoteFanRect(string name, List<List<Moved>> rows, bool arcs)
        {
            bool any = arcs;
            Rect u = arcs ? Arcs.ScreenRect : new Rect();
            foreach (List<Moved> row in rows)
                foreach (Moved m in row)
                {
                    Rect r;
                    if (m.T == null || !m.T.gameObject.activeInHierarchy) continue;
                    if (!VrPanes.ColliderRect(m.T, out r) && !Measure(m.T, out r)) continue;   // the selected block has none
                    u = any ? Rect.MinMaxRect(Mathf.Min(u.xMin, r.xMin), Mathf.Min(u.yMin, r.yMin), Mathf.Max(u.xMax, r.xMax), Mathf.Max(u.yMax, r.yMax)) : r;
                    any = true;
                }
            if (!any)
            {
                FanRects.Remove(name);
                return;
            }
            const float pad = 40f, step = 32f;
            float x0 = Mathf.Max(0f, Mathf.Floor((u.xMin - pad) / step) * step);
            float y0 = Mathf.Max(0f, Mathf.Floor((u.yMin - pad) / step) * step);
            float x1 = Mathf.Min(Screen.width, Mathf.Ceil((u.xMax + pad) / step) * step);
            float y1 = Mathf.Min(Screen.height, Mathf.Ceil((u.yMax + pad) / step) * step);
            FanRects[name] = Rect.MinMaxRect(x0, y0, x1, y1);
        }

        /// <summary>Tooltips anywhere in a button (a sub-button's, as set-on-ground's), outermost only.</summary>
        static void Tooltips(Transform t, List<Transform> into)
        {
            for (int ci1 = 0; ci1 < t.childCount; ci1++)
            {
                Transform child = t.GetChild(ci1);
                if (!child.gameObject.activeInHierarchy) continue;
                // A tip is drawn only. Settings' tooltip switch ("TooltipButton", with a collider)
                // is a button: raised as a tip it stood out as a bare red square, its icon left behind.
                if (VrName.Of(child).Contains("Tooltip") && child.GetComponent<Collider>() == null && !HoldsTips(child)) into.Add(child);
                else Tooltips(child, into);
            }
        }

        /// <summary>A holder of tips, not a tip: the skin pack window's "Tooltips" holds PaintTooltip,
        /// SelectTooltip and DeleteTooltip. Raised whole, a new tip and the one fading out came up in one
        /// picture, two cards side by side. A tip's own parts (TooltipText, TooltipBG) do not end so.</summary>
        static bool HoldsTips(Transform t)
        {
            for (int i = 0; i < t.childCount; i++)
                if (VrName.Of(t.GetChild(i)).EndsWith("Tooltip")) return true;
            return false;
        }
        readonly List<Transform> tipList = new List<Transform>();
        readonly HashSet<Transform> tipSeen = new HashSet<Transform>();

        public void Restore()
        {
            UnpushAreas();
            FanRects.Clear();
            AfterDraw();
            drawnTargets.Clear();
            drawnTargetList.Clear();
            colliderTargets.Clear();
            ApplyColliders();
            // Children first, so a parent's restore is not undone by moving a child after it.
            for (int i = moved.Count - 1; i >= 0; i--)
                if (moved[i].T != null)
                {
                    moved[i].T.localPosition = moved[i].Local;
                    moved[i].T.localRotation = moved[i].LocalRot;
                }
            moved.Clear();
            movedBy.Clear();
            RemoveBackings();
            Arcs.RestoreFan();
            foreach (Renderer r in hidden)
                if (r != null) r.enabled = true;
            hidden.Clear();
        }

        // --- which buttons, in which rows ----------------------------------------------------

        // A button whose fold-out panel is its sibling (more, info) moves with its parent, so the
        // panel opens beside it and not where the bar was. Not settings: its panel is as tall as
        // the screen and stays at the right edge, where the game opens it.
        static void Outermost(Transform t, List<Transform> buttons)
        {
            if (FoldOut(t) && t.name != "SettingsContainer")
                foreach (Transform child in t)
                    if (child.gameObject.activeInHierarchy && VrPanes.IsButton(child))
                    {
                        buttons.Add(t);   // the fold-out's own buttons stay inside it
                        return;
                    }
            for (int ci2 = 0; ci2 < t.childCount; ci2++)
            {
                Transform child = t.GetChild(ci2);
                if (!child.gameObject.activeInHierarchy || IsFoldOut(child)) continue;
                if (VrPanes.IsButton(child)) buttons.Add(child);
                else Outermost(child, buttons);
            }
        }

        static bool FoldOut(Transform t)
        {
            for (int ci23 = 0; ci23 < t.childCount; ci23++)
            {
                Transform child = t.GetChild(ci23);
                if (IsFoldOut(child)) return true;
            }
            return false;
        }

        static bool IsFoldOut(Transform t)
        {
            return VrName.FoldOut(t);
        }

        // Nested ones too. The selected block has its collider switched off by the game, so
        // blocks go by type.
        void AllButtons(Transform t, List<Transform> buttons)
        {
            for (int ci3 = 0; ci3 < t.childCount; ci3++)
            {
                Transform child = t.GetChild(ci3);
                if (!child.gameObject.activeInHierarchy) continue;
                if (VrPanes.IsButton(child) || IsBlock(child)) buttons.Add(child);
                AllButtons(child, buttons);
            }
        }

        bool IsBlock(Transform t)
        {
            return TypeOf(t).Contains("BlockButtonControl");
        }

        List<List<Moved>> TopBarRows(List<Transform> buttons)
        {
            List<List<Moved>> rows = new List<List<Moved>>();
            for (int i = 0; i < TopRows.Length; i++) rows.Add(new List<Moved>());
            foreach (Transform b in buttons)
            {
                if (b.name == "TimeScale")
                {
                    timeTile = b;   // an arc of its own (VrTimeArcs)
                    continue;
                }
                Moved m = Remember(b);
                if (m == null) continue;
                int row = TopOtherRow;
                m.Order = 100f + m.OriginalX / 10000f;
                for (int i = 0; i < TopRows.Length; i++)
                {
                    int at = System.Array.IndexOf(TopRows[i], b.name);
                    if (at < 0) continue;
                    row = i;
                    m.Order = at;
                }
                rows[row].Add(m);
            }
            foreach (List<Moved> row in rows) row.Sort(ByOrder);
            return rows;
        }

        // Categories (tab buttons) on the inner row; blocks on the row(s) above. The skin
        // picker's buttons and the like stay the game's.
        List<List<Moved>> BlockRows(List<Transform> buttons)
        {
            List<Moved> tabs = new List<Moved>(), blocks = new List<Moved>();
            foreach (Transform b in buttons)
            {
                string type = TypeOf(b);
                bool block = type.Contains("BlockButtonControl");
                bool tab = type.Contains("BlockTab");
                if (!block && !tab) continue;
                Moved m = Remember(b);
                if (m == null) continue;
                m.Block = block;
                if (block) blocks.Add(m);
                else tabs.Add(m);
            }
            tabs.Sort(ByOriginalX);
            blocks.Sort(ByOriginalX);
            List<List<Moved>> rows = new List<List<Moved>>();
            rows.Add(tabs);
            rows.Add(blocks);
            return rows;
        }

        // The full type name of the button behaviour (Type.Name is blacklisted; ToString is not).
        // By instance: looked up for every button of the bars every frame.
        readonly Dictionary<int, string> typeOf = new Dictionary<int, string>();

        string TypeOf(Transform t)
        {
            int id = t.GetInstanceID();
            string known;
            if (typeOf.TryGetValue(id, out known)) return known;
            if (typeOf.Count > 50000) typeOf.Clear();
            known = FindTypeOf(t);
            typeOf[id] = known;
            return known;
        }

        string FindTypeOf(Transform t)
        {
            t.GetComponents<MonoBehaviour>(behaviours);
            foreach (MonoBehaviour b in behaviours)
            {
                if (b == null) continue;
                string full = b.GetType().ToString();
                if (full.Contains("Button") || full.EndsWith("ClickBehaviour")) return full;
            }
            return "";
        }

        // First seen is where the game put it, upright: its size is kept from then.
        Moved Remember(Transform t)
        {
            Moved m;
            if (movedBy.TryGetValue(t, out m))
            {
                // Moved by the game since: its place from now on. Switching advanced building
                // moves the info button and the bin, and shifts the blocks after the build
                // surface along by one; kept, the old places came back when VR stopped and the
                // blocks kept their old order.
                if (m.Placed && (t.localPosition - m.SetLocal).sqrMagnitude > 1e-8f)
                {
                    Camera camera = VrPanes.CameraFor(t.gameObject.layer);
                    if (camera != null && t.parent != null)
                        m.OriginalX += camera.WorldToScreenPoint(t.parent.TransformPoint(t.localPosition)).x
                                       - camera.WorldToScreenPoint(t.parent.TransformPoint(m.Local)).x;
                    m.Local = t.localPosition;
                }
                if (m.Placed && Quaternion.Angle(t.localRotation, m.SetRot) > 0.01f) m.LocalRot = t.localRotation;
                m.Placed = false;
                return m;
            }
            Rect r;
            if (!Measure(t, out r) || r.width < 2f || r.height < 2f) return null;
            m = new Moved();
            m.T = t;
            m.Local = t.localPosition;
            m.LocalRot = t.localRotation;
            m.OriginalX = r.center.x;
            m.W = r.width;
            m.H = r.height;
            moved.Add(m);
            movedBy[t] = m;
            return m;
        }

        static int ByOrder(Moved a, Moved b)
        {
            return a.Order.CompareTo(b.Order);
        }

        static int ByOriginalX(Moved a, Moved b)
        {
            return a.OriginalX.CompareTo(b.OriginalX);
        }

        // How a moved button is turned against where the game had it.
        static Quaternion Turn(Moved m)
        {
            Quaternion was = (m.T.parent != null ? m.T.parent.rotation : Quaternion.identity) * m.LocalRot;
            return m.T.rotation * Quaternion.Inverse(was);
        }

        // Where the game had a moved button, in the world.
        static Vector3 WasAt(Moved m)
        {
            return m.T.parent != null ? m.T.parent.TransformPoint(m.Local) : m.Local;
        }

        // --- the fan ---------------------------------------------------------------------------

        /// <summary>
        /// Lays rows on concentric arcs around one centre below them: from the top of the screen
        /// (`fromTop`) the first row is the outer arc and later rows go inwards; from the bottom
        /// the first row is the inner arc and later rows go outwards. A row too long for MaxArc
        /// (or with more than `perArc` buttons, after the first row) continues on the next arc.
        /// Each button is turned so its up points away from the centre. Buttons are spaced by their
        /// backings at the arc's inner edge, where turned neighbours come closest.
        /// </summary>
        // The top bar is lifted this far (pixels, only ever more) so that no button of it shares a
        // screen pixel with one of the block bar: both are fans from opposite edges and in a
        // 1440-pixel window they crossed on the flanks, where the one pixel the pointer maps to
        // belongs to two buttons (the cog took the Boulder's click, the block bar was hovered on the
        // top bar's lower part). The drop-downs' room above (Top) is what is spent.
        float topUp;
        const float MaxTopUp = 240f;
        const float BarMargin = 12f;

        void SeparateBars()
        {
            if (topUp >= MaxTopUp) return;
            float need = 0f;
            Rect a, b;
            foreach (Moved t in moved)
            {
                if (t.T == null || !t.T.gameObject.activeInHierarchy || MenuName(t.T) != "TopBar" || !Measure(t.T, out a)) continue;
                a = Rect.MinMaxRect(a.xMin - BarMargin, a.yMin - BarMargin, a.xMax + BarMargin, a.yMax + BarMargin);
                foreach (Moved u in moved)
                {
                    if (u.T == null || !u.T.gameObject.activeInHierarchy || MenuName(u.T) != "BottomBar" || !Measure(u.T, out b)) continue;
                    if (!a.Overlaps(b) || a.center.y > b.center.y) continue;
                    need = Mathf.Max(need, a.yMax - b.yMin);
                }
            }
            if (need > 1f) topUp = Mathf.Min(MaxTopUp, topUp + need);
        }

        void Fan(List<List<Moved>> rows, bool fromTop, float radius, int perArc)
        {
            // One backing size for the whole top bar (the time slider keeps its width); for the
            // block bar one for the categories and one for the blocks.
            for (int k = 0; k < rows.Count; k++)
            {
                float w = 0f, h = 0f;
                for (int g = 0; g < rows.Count; g++)
                {
                    if (!fromTop && (g == 0) != (k == 0)) continue;
                    foreach (Moved m in rows[g])
                    {
                        h = Mathf.Max(h, m.H);
                        if (m.T.name != "TimeScale") w = Mathf.Max(w, m.W);
                    }
                }
                foreach (Moved m in rows[k])
                {
                    m.TW = m.T.name == "TimeScale" ? m.W : w;
                    m.TH = h;
                }
            }
            float tallest = 0f;
            foreach (List<Moved> row in rows)
                foreach (Moved m in row) tallest = Mathf.Max(tallest, m.TH);
            if (tallest <= 0f) return;
            // The top row's drop-downs open outwards, so rows sit close.
            float step = fromTop ? -(tallest + 24f) : tallest + Gap;
            // fanRadius (VR MOD tab) scales the radius. A smaller one must still leave room inwards for
            // every row and the time arcs under them, or rows ran out of room and the arcs vanished.
            if (fromTop) radius = Mathf.Max(radius, rows.Count * (tallest + 24f) + tallest * 2.5f);
            float cx = Screen.width * 0.5f;
            float r0 = radius;
            float cy;
            if (fromTop)
            {
                cy = Top - topUp + tallest * 0.5f + radius;
                topCentre = new Vector2(cx, cy);
                topRadius = radius;
                topStep = step;
                topTallest = tallest;
                topFanned = true;
                topWidest = 0f;
            }
            else
            {
                // From the bottom the inner arc's ends are its lowest points: size it so the first
                // row spans about BottomArc degrees, and lift it until those ends are on screen.
                float length = 0f;
                if (rows.Count > 0)
                    foreach (Moved m in rows[0]) length += m.TW + Gap;
                // Scaled by fanRadius, but the categories stay one arc (at most FanArcLimit degrees).
                r0 = Mathf.Max(Mathf.Max(radius, length / (BottomArc * Mathf.Deg2Rad)) * VrSettings.FanRadius,
                               length / (FanArcLimit * Mathf.Deg2Rad));
                float half = Mathf.Min(length / r0, MaxArc * Mathf.Deg2Rad) * 0.5f;
                float drop = r0 * (1f - Mathf.Cos(half));
                cy = Screen.height - Bottom - tallest * 0.5f - drop + r0;
                blockCentre = new Vector2(cx, cy);
                blockInner = r0 - tallest * 0.5f;
            }
            // A row wraps where it would at the default radius: the limit grows as the radius
            // shrinks (the same buttons span more degrees), up to FanArcLimit.
            float maxArc = Mathf.Min(MaxArc / VrSettings.FanRadius, FanArcLimit) * Mathf.Deg2Rad;
            for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            {
                List<Moved> row = rows[rowIndex];
                // From the top each row has its own arc, filled or not, so a row does not move
                // when buttons of another come and go (most of them hide in a simulation).
                if (fromTop) r0 = radius + rowIndex * step;
                int cap = rowIndex > 0 ? perArc : 0;
                int start = 0;
                while (start < row.Count)
                {
                    float inner = r0 - tallest * 0.5f;
                    if (inner < tallest) return;   // no room inwards
                    int end = start;
                    float total = 0f;
                    while (end < row.Count)
                    {
                        float a = (row[end].TW + Gap) / inner;
                        if (end > start && total + a > maxArc) break;
                        if (cap > 0 && end - start >= cap) break;
                        total += a;
                        end++;
                    }
                    if (fromTop) topWidest = Mathf.Max(topWidest, total * inner);
                    float angle = Mathf.PI * 0.5f + total * 0.5f;
                    for (int i = start; i < end; i++)
                    {
                        Moved m = row[i];
                        float half = (m.TW + Gap) * 0.5f / inner;
                        angle -= half;
                        // A button with a fold-out (more, info) stays upright for the game, which
                        // lays the panel out in straight screen directions; it is turned, panel and
                        // all, only while drawn.
                        m.Angle = (angle - Mathf.PI * 0.5f) * Mathf.Rad2Deg;
                        m.TurnAtDraw = FoldOut(m.T);
                        TurnTo(m, m.TurnAtDraw ? 0f : m.Angle);
                        // Its inner corners on the arc's inner circle: a wide tile (the time slider)
                        // sits a little lower than its centre on the arc would put it.
                        float half2 = m.TW * 0.5f;
                        float rb = Mathf.Sqrt(Mathf.Max(0f, inner * inner - half2 * half2));
                        float rc = rb + m.TH * 0.5f;
                        MoveTo(m.T, new Vector2(cx + rc * Mathf.Cos(angle), cy - rc * Mathf.Sin(angle)), m.TurnAtDraw);
                        angle -= half;
                    }
                    start = end;
                    r0 += step;
                }
            }
        }

        /// <summary>
        /// The time scale and progress arcs under the top bar's innermost row (VrTimeArcs). The
        /// game's time slider tile and progress bar are not drawn, and take no clicks.
        /// </summary>
        void PlaceArcs(Transform menu, List<List<Moved>> rows)
        {
            // The buttons' camera and layer: the bar's root is on another layer.
            Transform button = null;
            for (int i = rows.Count - 1; i >= 0 && button == null; i--)
                if (rows[i].Count > 0 && rows[i][0].T != null) button = rows[i][0].T;
            if (button == null) return;
            Camera camera = VrPanes.CameraFor(button.gameObject.layer);
            if (camera == null) return;
            Vector3 at = button.position;
            float depth = camera.WorldToScreenPoint(at).z;
            bool timeShown = timeTile != null && timeTile.gameObject.activeInHierarchy;
            if (timeTile != null)
            {
                ResetTimeTile();
                HideAll(timeTile);
            }
            Arcs.Place(menu, button.gameObject.layer, backingMaterial, camera, topCentre, topRadius + (TopRows.Length - 1) * topStep, topStep, topTallest, topWidest, depth, timeShown);
            Arcs.Drag();
            if (Arcs.BarToHide != null) HideAll(Arcs.BarToHide);
        }

        // A tile moved before the arc took its place goes back where the game had it.
        void ResetTimeTile()
        {
            Moved m;
            if (!movedBy.TryGetValue(timeTile, out m)) return;
            timeTile.localPosition = m.Local;
            timeTile.localRotation = m.LocalRot;
            movedBy.Remove(timeTile);
            moved.Remove(m);
        }

        /// <summary>The fanned tiles' own dark material, for the time knob's dial.</summary>
        public Material BackingMaterial
        {
            get { return backingMaterial; }
        }

        // Turned by `degrees` (anticlockwise on screen) from how the game had it.
        static void TurnTo(Moved m, float degrees)
        {
            Camera camera = VrPanes.CameraFor(m.T.gameObject.layer);
            if (camera == null) return;
            Quaternion was = (m.T.parent != null ? m.T.parent.rotation : Quaternion.identity) * m.LocalRot;
            m.T.rotation = Quaternion.AngleAxis(degrees, camera.transform.forward) * was;
        }

        float blockSize = 162f;   // the last block measured by its collider

        /// <summary>
        /// A button's rectangle on screen (top-left pixels): its collider, or for a block whose
        /// collider the game switched off (the selected one), a block's size around its position.
        /// </summary>
        bool Measure(Transform t, out Rect rect)
        {
            if (VrPanes.ColliderRect(t, out rect))
            {
                if (IsBlock(t) && t.rotation == t.parent.rotation) blockSize = rect.width;
                return true;
            }
            if (!IsBlock(t))
            {
                // A button's parent moved with it: measured by the button inside.
                foreach (Transform child in t)
                    if (child.gameObject.activeInHierarchy && VrPanes.IsButton(child) && VrPanes.ColliderRect(child, out rect))
                        return true;
                return false;
            }
            Camera camera = VrPanes.CameraFor(t.gameObject.layer);
            if (camera == null) return false;
            Vector3 sp = camera.WorldToScreenPoint(t.position);
            rect = new Rect(sp.x - blockSize * 0.5f, Screen.height - sp.y - blockSize * 0.5f, blockSize, blockSize);
            return true;
        }

        /// <summary>Moves a button so its centre, measured now, lands on `target` (top-left pixels).</summary>
        /// <remarks>
        /// A button turned only while drawn (info, more) is measured by its collider's game centre in
        /// its own frame: its collider is kept where it was drawn, turned about that centre, on frames
        /// without a render, and measured there the button was moved by the turn's offset, back the
        /// next frame, jittering ever faster as the arc's radius left the default.
        /// </remarks>
        void MoveTo(Transform t, Vector2 target, bool byOwnCentre = false)
        {
            Rect now;
            Camera camera = VrPanes.CameraFor(t.gameObject.layer);
            if (camera == null) return;
            float depth = camera.WorldToScreenPoint(t.position).z;
            Vector3 from;
            Rect local;
            if (byOwnCentre && ColliderLocal(t, out local))
            {
                from = t.TransformPoint(new Vector3(local.center.x, local.center.y, 0f));
                from = camera.ScreenToWorldPoint(new Vector3(camera.WorldToScreenPoint(from).x, camera.WorldToScreenPoint(from).y, depth));
            }
            else
            {
                if (!Measure(t, out now)) return;
                from = camera.ScreenToWorldPoint(new Vector3(now.center.x, Screen.height - now.center.y, depth));
            }
            Vector3 to = camera.ScreenToWorldPoint(new Vector3(target.x, Screen.height - target.y, depth));
            t.position += to - from;
        }

        // --- measuring in a button's own frame -------------------------------------------------

        /// <summary>
        /// A renderer's rectangle in `frame`'s local x/y (y up), from its mesh where it has one,
        /// so a turned button's parts measure as they would upright.
        /// </summary>
        static bool LocalRect(Renderer r, Transform frame, out Rect rect)
        {
            rect = new Rect();
            if (r == null) return false;
            MeshFilter mf = r.GetComponent<MeshFilter>();
            Bounds b;
            bool local = mf != null && mf.sharedMesh != null;
            b = local ? mf.sharedMesh.bounds : r.bounds;
            if (b.size.sqrMagnitude <= 0f) return false;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                if (local) corner = r.transform.TransformPoint(corner);
                Vector3 p = frame.InverseTransformPoint(corner);
                x0 = Mathf.Min(x0, p.x);
                x1 = Mathf.Max(x1, p.x);
                y0 = Mathf.Min(y0, p.y);
                y1 = Mathf.Max(y1, p.y);
            }
            rect = Rect.MinMaxRect(x0, y0, x1, y1);
            return rect.width > 0f || rect.height > 0f;
        }

        // The button's collider in its own frame (a disabled one too: the selected block's).
        bool ColliderLocal(Transform button, out Rect rect)
        {
            rect = new Rect();
            Collider c = VrPanes.ButtonCollider(button);
            if (c == null)
                for (int ci24 = 0; ci24 < button.childCount; ci24++)
                {
                    Transform child = button.GetChild(ci24);
                    if (c == null && child.gameObject.activeInHierarchy && VrPanes.IsButton(child)) c = VrPanes.ButtonCollider(child);
                }
            if (c == null) c = button.GetComponent<BoxCollider>();
            BoxCollider box = c as BoxCollider;
            if (box == null) return false;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = GameCentre(box) + Vector3.Scale(box.size * 0.5f, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 p = button.InverseTransformPoint(box.transform.TransformPoint(corner));
                x0 = Mathf.Min(x0, p.x);
                x1 = Mathf.Max(x1, p.x);
                y0 = Mathf.Min(y0, p.y);
                y1 = Mathf.Max(y1, p.y);
            }
            rect = Rect.MinMaxRect(x0, y0, x1, y1);
            return rect.height > 0f;
        }

        /// <summary>One renderer's own rectangle on screen (top-left pixels), without its children.</summary>
        public static bool RendRect(Renderer r, out Rect rect)
        {
            rect = new Rect();
            if (r == null) return false;
            Camera camera = VrPanes.CameraFor(r.gameObject.layer);
            if (camera == null) return false;
            Bounds b = r.bounds;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                Vector3 sp = camera.WorldToScreenPoint(corner);
                x0 = Mathf.Min(x0, sp.x);
                x1 = Mathf.Max(x1, sp.x);
                y0 = Mathf.Min(y0, Screen.height - sp.y);
                y1 = Mathf.Max(y1, Screen.height - sp.y);
            }
            rect = new Rect(x0, y0, x1 - x0, y1 - y0);
            return rect.width > 0f && rect.height > 0f;
        }

        // The union of a subtree's renderers' own rectangles on screen, off-screen parts included.
        static bool AnyRect(Transform t, out Rect rect)
        {
            rect = new Rect();
            bool any = false;
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
            {
                Rect d;
                if (!r.enabled || !RendRect(r, out d)) continue;
                rect = any ? Rect.MinMaxRect(Mathf.Min(rect.xMin, d.xMin), Mathf.Min(rect.yMin, d.yMin), Mathf.Max(rect.xMax, d.xMax), Mathf.Max(rect.yMax, d.yMax)) : d;
                any = true;
            }
            return any;
        }

        static bool InTooltip(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
                if (VrName.Of(t).Contains("Tooltip") && t.GetComponent<Collider>() == null) return true;   // not "TooltipButton"
            return false;
        }

        // Resized along whichever of its own axes lies along `up`, by `f`.
        static void ScaleAlong(Transform t, Vector3 up, float f)
        {
            Vector3 sc = t.localScale;
            if (Mathf.Abs(Vector3.Dot(t.right, up)) > Mathf.Abs(Vector3.Dot(t.up, up))) sc.x *= f;
            else sc.y *= f;
            t.localScale = sc;
        }

        // --- moved only for drawing ------------------------------------------------------------

        // Remembers a transform before it is moved for drawing; AfterDraw puts it back.
        void Draw(Transform t)
        {
            foreach (Drawn x in drawn)
                if (x.T == t) return;
            Drawn d = new Drawn();
            d.T = t;
            d.Pos = t.localPosition;
            d.Rot = t.localRotation;
            d.Scale = t.localScale;
            drawn.Add(d);
        }

        void HideAll(Transform t)
        {
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
                if (r.enabled)
                {
                    r.enabled = false;
                    drawHidden.Add(r);
                }
            drawnAway.Add(t);
        }

        void HideOne(Renderer r)
        {
            if (!r.enabled) return;
            r.enabled = false;
            drawHidden.Add(r);
            drawnAway.Add(r.transform);
        }

        // --- colliders where things were drawn -------------------------------------------------

        readonly Dictionary<BoxCollider, Vector3> colliderCentre = new Dictionary<BoxCollider, Vector3>();  // the game's
        readonly List<BoxCollider> colliderList = new List<BoxCollider>();
        readonly Dictionary<BoxCollider, Vector3> colliderTargets = new Dictionary<BoxCollider, Vector3>(); // world, as drawn
        readonly Dictionary<BoxCollider, Vector3> explicitTargets = new Dictionary<BoxCollider, Vector3>(); // world, set outright
        readonly List<BoxCollider> explicitList = new List<BoxCollider>();
        readonly List<BoxCollider> targetList = new List<BoxCollider>();

        // Before a drawn transform goes back: where its colliders were drawn (or, hidden, nowhere
        // a pointer can reach).
        void NoteColliders(Transform t, bool away)
        {
            if (t == null) return;
            foreach (BoxCollider c in t.GetComponentsInChildren<BoxCollider>(true))
            {
                if (!colliderCentre.ContainsKey(c))
                {
                    colliderCentre[c] = c.center;
                    colliderList.Add(c);
                }
                if (colliderTargets.ContainsKey(c)) continue;
                Vector3 world = c.transform.TransformPoint(colliderCentre[c]);
                if (away) world = Away(c, world);
                colliderTargets[c] = world;
                targetList.Add(c);
                if (notingDrawn && !drawnTargets.ContainsKey(c))
                {
                    drawnTargets[c] = world;
                    drawnTargetList.Add(c);
                }
            }
        }

        Transform settingsShown;
        Rect settingsShownRect;
        int settingsShownFrame = -100;

        // Every collider under `t` away for this frame but those in `keep`, whatever was noted for
        // them already (parts placed at draw time keep their drawn places first).
        void SendAwayBut(Transform t, Transform keep)
        {
            t.GetComponentsInChildren<BoxCollider>(true, scratchColliders);
            foreach (BoxCollider c in scratchColliders)
            {
                if (c == null || c.transform.IsChildOf(keep)) continue;
                if (!colliderCentre.ContainsKey(c))
                {
                    colliderCentre[c] = c.center;
                    colliderList.Add(c);
                }
                if (!colliderTargets.ContainsKey(c)) targetList.Add(c);
                colliderTargets[c] = Away(c, c.transform.TransformPoint(colliderCentre[c]));
            }
        }
        readonly List<BoxCollider> scratchColliders = new List<BoxCollider>();

        // The open popup the mouse is on, by where it was drawn: what it raises (its root), or null.
        Transform MouseOnPopup()
        {
            Vector2 mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            foreach (Raised up in RaisedParts)
            {
                if (up.Lift != 2 || up.Keep.Count == 0 || up.Keep[0] == null || !up.Content.Contains(mouse)) continue;
                // The skin list over a tool the ray is on: the tool's, not the list's (it sent the
                // info button's collider away, and the click went to a skin).
                if (RayOffSkins && up.Keep[0] == skinHolder) continue;
                return up.Keep[0];
            }
            return null;
        }

        // Where the last render that placed things drew their colliders. The interface is not
        // drawn every frame (only when its picture changes), and on a frame without a draw the
        // draw-time placements (the skin picker above all) were not noted: their colliders went
        // back to the game's place, and a click on a skin drawn above its block hit nothing.
        // On such a frame the last draw's places are kept.
        readonly Dictionary<BoxCollider, Vector3> drawnTargets = new Dictionary<BoxCollider, Vector3>();
        readonly List<BoxCollider> drawnTargetList = new List<BoxCollider>();
        bool notingDrawn;

        void KeepDrawnTargets()
        {
            if (collidersNotedFrame == Time.frameCount) return;   // drawn this frame: noted afresh
            foreach (BoxCollider c in drawnTargetList)
            {
                if (c == null || colliderTargets.ContainsKey(c)) continue;
                if (!colliderCentre.ContainsKey(c))
                {
                    colliderCentre[c] = c.center;
                    colliderList.Add(c);
                }
                colliderTargets[c] = drawnTargets[c];
                targetList.Add(c);
            }
        }

        /// <summary>
        /// Where a collider takes no clicks: beyond its camera's far plane, straight back along
        /// the camera's ray, so it stays at the same screen point. Sent up out of the view
        /// instead, Besiege hid the button's icon (the bars showed bare tiles, flickering as the
        /// mouse crossed a window).
        /// </summary>
        static Vector3 Away(Collider c, Vector3 world)
        {
            Camera camera = VrPanes.CameraFor(c.gameObject.layer);
            if (camera == null) return world + Vector3.up * 100000f;
            Vector3 back = camera.orthographic ? camera.transform.forward
                                               : (world - camera.transform.position).normalized;
            return world + back * (camera.farClipPlane * 2f + 1000f);
        }

        // No foreach over a Dictionary's keys or values (the old compiler): copied out by enumerator.
        List<BoxCollider> explicitTargetsKeys()
        {
            List<BoxCollider> keys = new List<BoxCollider>();
            Dictionary<BoxCollider, Vector3>.Enumerator e = explicitTargets.GetEnumerator();
            while (e.MoveNext()) keys.Add(e.Current.Key);
            return keys;
        }

        /// <summary>A collider's centre where the game has it (the fan moves some for a frame).</summary>
        public Vector3 GameCentre(BoxCollider c)
        {
            Vector3 centre;
            return colliderCentre.TryGetValue(c, out centre) ? centre : c.center;
        }

        // After they went back: each noted collider's centre set to where it was drawn, every
        // other one to the game's own.
        void ApplyColliders()
        {
            for (int i = colliderList.Count - 1; i >= 0; i--)
            {
                BoxCollider c = colliderList[i];
                if (c == null)
                {
                    colliderList.RemoveAt(i);
                    continue;
                }
                Vector3 world;
                if (colliderTargets.TryGetValue(c, out world)) c.center = c.transform.InverseTransformPoint(world);
                else
                {
                    c.center = colliderCentre[c];
                    colliderCentre.Remove(c);
                    colliderList.RemoveAt(i);
                }
            }
            colliderTargets.Clear();
            targetList.Clear();
        }

        // --- drop-downs outwards ---------------------------------------------------------------

        /// <summary>
        /// A tool's drop-down (the selected tool's backing, Global/Pivot/Linked, snapping; the
        /// symmetry options) hangs below its button. On the top row it opens outwards instead:
        /// every part below the button's centre, in the button's own frame, is mirrored about
        /// that centre, each by its own rectangle, so nothing is turned or scaled and text reads
        /// as ever. Only a plain backing that runs through the button from off the screen is
        /// cut to the opened panel's length.
        /// </summary>
        // MirrorUp's lists, kept between calls: arrays made fresh for every tool each frame were
        // a large part of the fan's garbage.
        readonly List<BoxCollider> mirrorBoxes = new List<BoxCollider>();
        readonly List<Renderer> mirrorParts = new List<Renderer>();
        readonly List<Transform> mirrorTransforms = new List<Transform>();
        readonly List<Transform> mirrorTips = new List<Transform>();
        readonly List<float> mirrorTargets = new List<float>(), mirrorHeights = new List<float>(), mirrorTipMoves = new List<float>();
        readonly List<bool> mirrorFlip = new List<bool>();
        readonly List<float> mirrorCentres = new List<float>();
        readonly List<Transform> mirrorMovedTiles = new List<Transform>();

        Transform rulerMoveOf;
        float rulerMove;

        void MirrorUp(Moved m)
        {
            Transform button = m.T;
            Rect c;
            if (!ColliderLocal(button, out c)) return;
            float e = c.height * 0.03f;
            // The Paint tool's skin list is left to FitBelowTop, which moves it as one piece.
            Transform skinPanel = null;
            Transform bgT = button.Find("BG");
            if (bgT != null)
                for (int ci = 0; ci < bgT.childCount && skinPanel == null; ci++)
                {
                    Transform o = bgT.GetChild(ci);
                    if (o.gameObject.activeInHierarchy && VrName.Of(o).StartsWith("Advanced") && o.GetComponentInChildren<SkinPaintTool>() != null) skinPanel = o;
                }
            // Its clickable parts (Global/Pivot/Linked, snapping, X/Y/Z) are clicked where drawn:
            // their colliders mirrored likewise, from where they are now.
            button.GetComponentsInChildren<BoxCollider>(false, mirrorBoxes);
            foreach (BoxCollider bc in mirrorBoxes)
            {
                if (InTooltip(bc.transform, button) || skinPanel != null && bc.transform.IsChildOf(skinPanel)) continue;
                Vector3 local = button.InverseTransformPoint(bc.transform.TransformPoint(GameCentre(bc)));
                if (local.y >= c.center.y - e) continue;
                local.y = 2f * c.center.y - local.y;
                explicitTargets[bc] = button.TransformPoint(local);
            }
            button.GetComponentsInChildren<Renderer>(false, mirrorParts);
            List<Renderer> parts = mirrorParts;
            int count = parts.Count;
            while (mirrorTargets.Count < count)
            {
                mirrorTargets.Add(0f);
                mirrorHeights.Add(0f);
                mirrorFlip.Add(false);
                mirrorCentres.Add(0f);
            }
            List<float> targets = mirrorTargets, heights = mirrorHeights;
            List<bool> flip = mirrorFlip;
            for (int i = 0; i < count; i++)
            {
                targets[i] = 0f;
                heights[i] = 0f;
                flip[i] = false;
            }
            for (int i = 0; i < count; i++)
            {
                Rect d;
                if (!parts[i].enabled || VrName.Of(parts[i]) == BackingName || InTooltip(parts[i].transform, button)
                    || skinPanel != null && parts[i].transform.IsChildOf(skinPanel) || !LocalRect(parts[i], button, out d)) continue;
                // A plain backing from the button down through its panel (the tools' options
                // backing, the symmetry panel's): kept out from behind the button. Not a blurred
                // one (symmetry's advanced backing), which is left to be hidden below.
                bool backing = d.yMax > c.center.y && d.yMin < c.yMin - e && VrName.Of(parts[i]).Contains("BG")
                    && !(parts[i].transform.parent != null && VrName.Of(parts[i].transform.parent) == "Advanced" && HasBlur(parts[i].transform));
                if (!backing && d.center.y >= c.center.y - e)
                {
                    // Whatever stays and still hangs below the button (symmetry's blurred
                    // backing showed as a see-through cut over the info button) is not drawn.
                    if (d.yMin < c.yMin - e) HideOne(parts[i]);
                    continue;
                }
                flip[i] = true;
                if (backing)
                {
                    // From the button's outer edge to the far end of the options, mirrored: not
                    // behind the button, where it would cover the button's own backing.
                    float far = 2f * c.center.y - d.yMin;
                    heights[i] = far - c.yMax;
                    targets[i] = (far + c.yMax) * 0.5f;
                }
                else targets[i] = 2f * c.center.y - d.center.y;
                mirrorCentres[i] = d.center.y;
            }
            mirrorMovedTiles.Clear();
            // A part beside its own tile (symmetry's Select arrow beside its "BG") keeps its place
            // on that tile: mirrored by its own rectangle, the arrow, whose picture lies off its
            // quad's middle and which Besiege sets off to match, came out below its tile.
            for (int i = 0; i < count; i++)
            {
                if (!flip[i] || heights[i] > 0f) continue;
                // Select/IconHolder/Icon beside Select/BG: the nearest ancestor below the button
                // with a "BG" child.
                Transform tile = null;
                for (Transform q = parts[i].transform.parent; q != null && q != button && tile == null; q = q.parent)
                    tile = q.Find("BG");
                if (tile == null || tile == parts[i].transform || parts[i].transform.IsChildOf(tile)) continue;
                bool matched = false;
                for (int j = 0; j < count; j++)
                    if (j != i && flip[j] && heights[j] <= 0f && parts[j].transform == tile)
                    {
                        targets[i] = targets[j] + (mirrorCentres[i] - mirrorCentres[j]);
                        matched = true;
                        break;
                    }
                // A toggle that is off has its tile inactive (Besiege's ToggleBG), so it is not among
                // the parts: it is mirrored here all the same, and the icon with it. Left where it was,
                // the row laid out by the tiles (RowAlign) lifted the part by the whole mirroring
                // again, and the icon of every toggle that was off stood far above the screen.
                Rect td;
                // Only a toggle's own tile (UIButtonExtended.BG): the skin list's skins have an
                // inactive "BG" beside their icons as well, and mirrored by it the list fell apart.
                UIButtonExtended toggle = tile.parent != null ? tile.parent.GetComponent<UIButtonExtended>() : null;
                if (!matched && toggle != null && toggle.BG == tile.gameObject && !tile.gameObject.activeInHierarchy
                    && LocalRect(tile.GetComponent<Renderer>(), button, out td))
                {
                    float tileTarget = 2f * c.center.y - td.center.y;
                    targets[i] = tileTarget + (mirrorCentres[i] - td.center.y);
                    if (!mirrorMovedTiles.Contains(tile))
                    {
                        mirrorMovedTiles.Add(tile);
                        Draw(tile);
                        tile.position += button.TransformVector(new Vector3(0f, tileTarget - td.center.y, 0f));
                    }
                }
            }
            // A drop-down part's own tip (symmetry's "set pivot") goes with it, as it is.
            List<Transform> tipParts = mirrorTips;
            List<float> tipMoves = mirrorTipMoves;
            tipParts.Clear();
            tipMoves.Clear();
            button.GetComponentsInChildren<Transform>(false, mirrorTransforms);
            foreach (Transform t in mirrorTransforms)
            {
                if (!VrName.Of(t).Contains("Tooltip") || t.parent == button || InTooltip(t.parent, button)
                    || skinPanel != null && t.IsChildOf(skinPanel)) continue;
                Rect o;
                if (!OwnerRect(t.parent, button, out o) || o.center.y >= c.center.y - e) continue;
                // The value drag's ruler goes with its box's backing, as the backing is mirrored: by
                // the whole box, text included, it moved as the digits changed ("1.667", "5.00").
                Selectors.ValueHolder vh = VrValueDrag.IsRuler(t) ? t.parent.GetComponent<Selectors.ValueHolder>() : null;
                Renderer vhBg = vh != null && vh.BG != null ? vh.BG.GetComponent<Renderer>() : null;
                if (vhBg != null) LocalRect(vhBg, button, out o);
                float move = 2f * (c.center.y - o.center.y);
                // Even the backing changes height a little with the digits ("0.25" against "1"), and
                // the ruler, moved by twice that, jumped up and down a few pixels as it snapped from
                // mark to mark: the move is kept from the first frame of the drag until let go.
                if (vh != null)
                {
                    if (VrValueDrag.Pressed == null) rulerMoveOf = null;
                    else if (rulerMoveOf == t) move = rulerMove;
                    else
                    {
                        rulerMoveOf = t;
                        rulerMove = move;
                    }
                }
                tipParts.Add(t);
                tipMoves.Add(move);
            }
            // Parents come first in the list; a child is measured after its parent has moved.
            for (int i = 0; i < count; i++)
            {
                Rect d;
                if (!flip[i] || !LocalRect(parts[i], button, out d)) continue;
                Transform t = parts[i].transform;
                Draw(t);
                if (heights[i] > 0f && d.height > 0f)
                {
                    ScaleAlong(t, button.up, heights[i] / d.height);
                    if (!LocalRect(parts[i], button, out d)) continue;
                }
                t.position += button.TransformVector(new Vector3(0f, targets[i] - d.center.y, 0f));
            }
            for (int i = 0; i < tipParts.Count; i++)
            {
                Draw(tipParts[i]);
                tipParts[i].position += button.TransformVector(new Vector3(0f, tipMoves[i], 0f));
            }
        }

        /// <summary>
        /// A tool's options, mirrored above it, that run off the top of the screen (the skin tool's
        /// list of skins, 470 px tall over a top-row tool) are shrunk about their bottom edge's
        /// middle until they fit, for drawing and clicking alike: cut at the screen's edge, the
        /// list lost its lower rows, and the pointer could not reach them. The headset shows
        /// popups larger anyway (kPopupScale).
        /// </summary>
        void FitBelowTop(Moved m)
        {
            Transform bg = m.T.Find("BG");
            if (bg == null) return;
            for (int ci = 0; ci < bg.childCount; ci++)
            {
                Transform panel = bg.GetChild(ci);
                Rect r;
                // Without its tips and its BLUR quad (the skin list's runs 260 px past the list, and
                // the list was shrunk to fit that instead of itself).
                if (!panel.gameObject.activeInHierarchy || !VrName.Of(panel).StartsWith("Advanced") || !ShownRect(panel, out r, true, true)) continue;
                Renderer any = panel.GetComponentInChildren<Renderer>();
                Camera camera = any != null ? VrPanes.CameraFor(any.gameObject.layer) : null;
                if (camera == null) continue;
                // The Paint tool's skin list stands upright, turned about the middle of its bottom
                // edge: turned with its tool on the arc, it stood at a slant, and the dark card it
                // stands on in the headset (Backed) showed as a second, upright rectangle round it.
                if (panel.GetComponentInChildren<SkinPaintTool>() != null)
                {
                    // Laid out here as one piece and moved as one transform, its click areas with it
                    // (MirrorUp leaves it alone): mirrored piece by piece, each skin by its own
                    // rectangle and each click area apart, then turned upright, the skins were drawn
                    // up to 50 px from where they took the click.
                    Draw(panel);
                    Vector3 fwd = camera.transform.forward;
                    Vector3 from = Vector3.ProjectOnPlane(panel.up, fwd), to = camera.transform.up;
                    float angle = Vector3.Angle(from, to) * Mathf.Sign(Vector3.Dot(fwd, Vector3.Cross(from, to)));
                    float pz = camera.WorldToScreenPoint(panel.position).z;
                    if (Mathf.Abs(angle) > 0.5f)
                    {
                        Vector3 foot = camera.ScreenToWorldPoint(new Vector3(r.center.x, Screen.height - r.yMax, pz));
                        panel.RotateAround(foot, fwd, angle);
                        if (!ShownRect(panel, out r, true, true)) continue;
                    }
                    // Wholly above its tool, centred on it: in the game it hangs below, over the tool.
                    Rect tool;
                    if (ToolRect(m.T, out tool))
                    {
                        Vector3 bottom = camera.ScreenToWorldPoint(new Vector3(r.center.x, Screen.height - r.yMax, pz));
                        Vector3 onTool = camera.ScreenToWorldPoint(new Vector3(tool.center.x, Screen.height - tool.yMin, pz));
                        panel.position += onTool - bottom;
                        if (!ShownRect(panel, out r, true, true)) continue;
                    }
                    if (skinsTrace && Time.unscaledTime > nextFitLog)
                    {
                        nextFitLog = Time.unscaledTime + 2f;
                        VrLog.Info("skins fit: turned " + angle + ", tool " + tool + ", list " + r);
                    }
                }
                const float margin = 4f;
                if (r.yMin >= margin || r.yMax <= margin + 1f) continue;
                float k = (r.yMax - margin) / r.height;
                Vector3 pivot = camera.ScreenToWorldPoint(new Vector3(r.center.x, Screen.height - r.yMax, camera.WorldToScreenPoint(panel.position).z));
                Draw(panel);
                panel.localScale *= k;
                panel.position = pivot + (panel.position - pivot) * k;
                // Its hover areas' boxes (the skin list's BGs/COL, UIHoverAreas over the whole list)
                // behind its buttons: click areas are kept where drawn by their middles only, not
                // shrunk with the panel, and one, a little nearer the camera than the page buttons,
                // reached over them at full size: Prev and Next took no click. Only the boxes go
                // back (ApplyColliders), not their objects, which hold the list's buttons.
                if (pushedFrame != Time.frameCount) pushedAreas.Clear();
                panel.GetComponentsInChildren<UIHoverArea>(false, hoverAreas);
                foreach (UIHoverArea a in hoverAreas)
                {
                    // A bare hover area only: the page buttons, sort and the search field carry one too.
                    BoxCollider box = a.GetComponent<BoxCollider>();
                    if (box == null || a.GetComponent<Renderer>() != null || a.GetComponents<MonoBehaviour>().Length != 1) continue;
                    if (!pushedAreas.Contains(box)) pushedAreas.Add(box);
                }
                pushedFrame = Time.frameCount;
                pushedBack = camera.transform.forward;
                if (skinsTrace && Time.unscaledTime > nextPushLog)
                {
                    nextPushLog = Time.unscaledTime + 2f;
                    VrLog.Info("skins fit: shrunk " + k + ", " + pushedAreas.Count + " hover areas pushed back, frame " + Time.frameCount);
                }
            }
        }
        // Hover areas whose click boxes stand back behind their list's buttons, while it is shrunk.
        readonly List<BoxCollider> pushedAreas = new List<BoxCollider>();
        int pushedFrame = -100;
        Vector3 pushedBack;
        const float AreaPush = 3f;
        readonly List<UIHoverArea> hoverAreas = new List<UIHoverArea>();
        float nextPushLog;

        // A popup holding the value box pressed on keeps the rectangle it had before the press,
        // until the drag ends: measured afresh, it changed with the box's text, and the plugin, which
        // centres a popup across its tool, moved the box and its text about under the pointer. Held
        // only from the drag's start (12 pixels on), it had already changed with the press, and the
        // box jumped once as the drag began.
        class PopupSeen
        {
            public Rect Last, Before;    // its rectangle the last frame it was measured, and the one before
            public int LastFrame = -1, BeforeFrame = -1;
        }
        readonly Dictionary<Transform, PopupSeen> popupSeen = new Dictionary<Transform, PopupSeen>();
        Transform heldPopup;
        float nextHoldLog;
        Rect heldPopupRect;
        Rect HoldWhileDragged(Transform popup, Rect r)
        {
            PopupSeen seen;
            if (!popupSeen.TryGetValue(popup, out seen))
            {
                seen = new PopupSeen();
                popupSeen[popup] = seen;
            }
            Transform box = VrValueDrag.Pressed;
            bool holding = box != null && box.IsChildOf(popup);
            if (!holding)
            {
                if (heldPopup == popup) heldPopup = null;
            }
            else if (heldPopup != popup)
            {
                heldPopup = popup;
                // The last rectangle measured before the press's frame.
                int press = VrValueDrag.PressedFrame;
                heldPopupRect = seen.LastFrame >= 0 && seen.LastFrame < press ? seen.Last
                              : seen.BeforeFrame >= 0 && seen.BeforeFrame < press ? seen.Before : r;
            }
            if (seen.LastFrame != Time.frameCount)
            {
                seen.Before = seen.Last;
                seen.BeforeFrame = seen.LastFrame;
                seen.Last = r;
                seen.LastFrame = Time.frameCount;
            }
            if (!holding) return r;
            if (Time.unscaledTime > nextHoldLog && System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_DRAG") != null)
            {
                nextHoldLog = Time.unscaledTime + 0.5f;
                VrLog.Info("value drag: popup " + VrName.Of(popup) + " held at " + heldPopupRect + ", measured " + r);
            }
            return heldPopupRect;
        }

        static bool HasBlur(Transform t)
        {
            foreach (Transform u in t.GetComponentsInChildren<Transform>(true))
                if (VrName.Of(u).Contains("BLUR")) return true;
            return false;
        }

        // A row part's tile (its child "BG"), else all it draws: placed by everything it draws,
        // symmetry's Select, whose arrow icon is larger than its tile and off its middle, stood
        // off the row's line and spacing.
        static bool TileRect(Transform part, Transform frame, out Rect rect)
        {
            Transform bg = part.Find("BG");
            Renderer r = bg != null ? bg.GetComponent<Renderer>() : null;
            if (r != null && LocalRect(r, frame, out rect)) return true;
            return OwnerRect(part, frame, out rect);
        }

        // The rectangle of what a part draws, its tips left out.
        static bool OwnerRect(Transform owner, Transform frame, out Rect rect)
        {
            rect = new Rect();
            bool any = false;
            foreach (Renderer r in owner.GetComponentsInChildren<Renderer>(true))
            {
                Rect d;
                if (InTooltip(r.transform, owner) || !LocalRect(r, frame, out d)) continue;
                rect = any ? Rect.MinMaxRect(Mathf.Min(rect.xMin, d.xMin), Mathf.Min(rect.yMin, d.yMin), Mathf.Max(rect.xMax, d.xMax), Mathf.Max(rect.yMax, d.yMax)) : d;
                any = true;
            }
            return any;
        }

        /// <summary>
        /// A panel a button opens below itself (the symmetry options: a cap behind the button,
        /// X/Y/Z, the pivot, a row of advanced modes), placed by the game relative to the button.
        /// To close it the game slides it up past the button, off the top of the screen on a
        /// monitor and on show here: while its cap is above the button it is not drawn. Its cap, a
        /// square behind the button, is left out. The advanced row's buttons are placed by the game late and
        /// apart from their own backing; they are drawn along it (RowAlign, at render time).
        /// </summary>
        void FollowPopups(Moved m)
        {
            Rect c;
            if (!ColliderLocal(m.T, out c)) return;
            for (int ci7 = 0; ci7 < m.T.childCount; ci7++)
            {
                Transform child = m.T.GetChild(ci7);
                if (!child.gameObject.activeInHierarchy) continue;
                Transform cap = child.Find("BG Top");
                Rect capRect;
                if (cap == null || !LocalRect(cap.GetComponent<Renderer>(), m.T, out capRect)) continue;
                if (capRect.center.y > c.center.y + c.height * 0.03f)
                {
                    HideAll(child);
                    continue;
                }
                // The cap is a square behind the button: off, the button's own rounded backing shows.
                Renderer capR = cap.GetComponent<Renderer>();
                if (capR != null && capR.enabled)
                {
                    capR.enabled = false;
                    drawHidden.Add(capR);
                }
                for (int ci8 = 0; ci8 < child.childCount; ci8++)
                {
                    Transform group = child.GetChild(ci8);
                    Transform bg = group.Find("BG");
                    Rect b;
                    if (bg == null || group == cap || VrName.Of(group) != "Advanced" || !LocalRect(bg.GetComponent<Renderer>(), m.T, out b)) continue;
                    RowAlign ra = null;
                    for (int ci9 = 0; ci9 < group.childCount; ci9++)
                    {
                        Transform part = group.GetChild(ci9);
                        if (part == bg || !part.gameObject.activeInHierarchy) continue;
                        Renderer pr = part.GetComponentInChildren<Renderer>();
                        Rect d;
                        if (pr == null || !LocalRect(pr, m.T, out d)) continue;
                        if (ra == null)
                        {
                            ra = new RowAlign();
                            ra.Owner = m;
                            ra.Bg = bg.GetComponent<Renderer>();
                        }
                        ra.Parts.Add(part);
                    }
                    if (ra != null) rowAligns.Add(ra);
                }
            }
        }

        // A row of buttons the game places late in screen space (symmetry's placement, select,
        // erase): laid evenly along their own backing at draw time, in the button's frame.
        static readonly bool skinsTrace = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_SKINS") != null;
        float nextFitLog;

        class RowAlign
        {
            public Moved Owner;
            public Renderer Bg;
            public readonly List<Transform> Parts = new List<Transform>();
            public readonly List<Vector3> Was = new List<Vector3>();
            public readonly List<Quaternion> WasRot = new List<Quaternion>();
            public readonly List<Vector3> TileAt = new List<Vector3>();   // each part's tile's middle as drawn (world); NaN when not placed
        }
        readonly List<RowAlign> rowAligns = new List<RowAlign>();
        readonly Dictionary<Transform, Renderer> selectedLook = new Dictionary<Transform, Renderer>();

        // --- fold-outs (more, info) ------------------------------------------------------------

        class Rigid
        {
            public Transform T;
            public Moved Owner;
            public Vector3 Pos;
            public Quaternion Rot;
        }

        class Stretch
        {
            public Renderer R;
            public Moved Owner;
            public Vector3 Pos, Scale;
            public Material Material;
        }

        // Parts the game places after the fan has run, late in the frame, in screen space where
        // the bar was (the info panel's keys, centre of mass and aero, and the backing it sizes to
        // reach them): carried along with their button, turned and all, only for the length of
        // each interface camera's render, so the game never sees them anywhere but its own place.
        readonly List<Rigid> rigid = new List<Rigid>();
        readonly List<Stretch> stretch = new List<Stretch>();
        bool rendering;
        int collidersNotedFrame = -1;

        /// <summary>
        /// A fold-out moved with its button. Its parts left at the bar's place are carried along
        /// at draw time (BeforeRender). Its backing draws only inside the bar group's stencil
        /// mask, which stays where the bar was and is itself visible (a grey strip), so it cannot
        /// come along: the backing is drawn in the play button's unmasked backing material instead.
        /// </summary>
        void FollowFoldOut(Moved m)
        {
            if (!FoldOut(m.T)) return;
            Camera camera = VrPanes.CameraFor(m.T.gameObject.layer);
            if (camera == null) return;
            float wasX = camera.WorldToScreenPoint(WasAt(m)).x, nowX = camera.WorldToScreenPoint(m.T.position).x;
            if (Mathf.Abs(wasX - nowX) < 1f) return;
            Rect c;
            ColliderLocal(m.T, out c);
            for (int ci10 = 0; ci10 < m.T.childCount; ci10++)
            {
                Transform fold = m.T.GetChild(ci10);
                if (!IsFoldOut(fold) || !fold.gameObject.activeInHierarchy) continue;
                // Closing, the game slides the panel up past the button (behind the bar on a
                // monitor): not drawn once its button's ToggleSettings is off. Without one, once
                // its top leaves the button's; not with one: the info panel's backing is sized to
                // end where the bar was, above the button, and the open panel was never drawn.
                ToggleSettings toggle = ToggleOf(m.T, fold);
                Transform top = fold.Find("BG");
                Rect tr;
                if (toggle != null ? !toggle.settingsOn
                    : top != null && LocalRect(top.GetComponent<Renderer>(), m.T, out tr) && tr.yMax > c.yMax + c.height * 0.05f)
                {
                    HideAll(fold);
                    continue;
                }
                for (int ci11 = 0; ci11 < fold.childCount; ci11++)
                {
                    Transform part = fold.GetChild(ci11);
                    Rect d;
                    if (!part.gameObject.activeInHierarchy || !(ShownRect(part, out d, true) || AnyRect(part, out d))) continue;
                    // Left by the game where the bar was, not carried by the button already
                    // (measured without its tips: the centre-of-mass toggle's wide tip put it
                    // off both, and it stayed behind).
                    if (Mathf.Abs(d.center.x - wasX) > Mathf.Min(m.W, Mathf.Abs(d.center.x - nowX))) continue;
                    // Wholly above the screen is the game closing the panel.
                    bool shown = false;
                    foreach (Renderer r in part.GetComponentsInChildren<Renderer>(false))
                    {
                        Rect q;
                        if (r.enabled && RendRect(r, out q) && q.yMax > 1f) shown = true;
                    }
                    if (!shown)
                    {
                        HideAll(part);
                        continue;
                    }
                    AddRigid(part, m);
                }
                Transform backing = fold.Find("BG");
                Renderer br = backing != null ? backing.GetComponent<Renderer>() : null;
                Rect b;
                if (br == null || !br.enabled || !LocalRect(br, m.T, out b)) continue;
                Stretch s = new Stretch();
                s.R = br;
                s.Owner = m;
                stretch.Add(s);
            }
        }

        // The ToggleSettings under `button` that opens `fold` (its settingsParent), kept per fold.
        readonly Dictionary<int, ToggleSettings> toggles = new Dictionary<int, ToggleSettings>();

        ToggleSettings ToggleOf(Transform button, Transform fold)
        {
            ToggleSettings t;
            int id = fold.GetInstanceID();
            if (toggles.TryGetValue(id, out t) && (t == null || t.settingsParent == fold)) return t;
            t = null;
            foreach (ToggleSettings ts in button.GetComponentsInChildren<ToggleSettings>(true))
                if (ts.settingsParent == fold) t = ts;
            toggles[id] = t;
            return t;
        }

        void AddRigid(Transform t, Moved owner)
        {
            Rigid r = new Rigid();
            r.T = t;
            r.Owner = owner;
            rigid.Add(r);
        }

        readonly List<Moved> turnedAtDraw = new List<Moved>();
        readonly List<Transform> heldTips = new List<Transform>();
        readonly List<Vector3> heldTipPos = new List<Vector3>(), heldTipLocalPos = new List<Vector3>();
        readonly List<Quaternion> heldTipRot = new List<Quaternion>(), heldTipLocalRot = new List<Quaternion>();
        readonly List<Vector3> turnedPos = new List<Vector3>();
        readonly List<Quaternion> turnedRot = new List<Quaternion>();

        // What BeforeRender looks at, gathered once a frame: it runs before every camera's render
        // (the game's, each eye, each menu drawn apart), and walking every block each time cost
        // most of a millisecond a frame. `fanLayers`: every layer any of it is on, so a camera
        // that draws none of them (the world's) is passed over at once.
        readonly List<Moved> turnCandidates = new List<Moved>();
        readonly List<Transform> popupTips = new List<Transform>();
        int candidatesFrame = -1, fanLayers;

        void GatherForRender()
        {
            if (candidatesFrame == Time.frameCount) return;
            candidatesFrame = Time.frameCount;
            turnCandidates.Clear();
            int layers = 0;
            foreach (Moved m in moved)
            {
                if (m.T == null) continue;
                layers |= 1 << m.T.gameObject.layer;
                if (m.TurnAtDraw && Mathf.Abs(m.Angle) > 0.01f && m.T.gameObject.activeInHierarchy) turnCandidates.Add(m);
            }
            foreach (RowAlign ra in rowAligns)
                if (ra.Bg != null) layers |= 1 << ra.Bg.gameObject.layer;
            foreach (Transform t in blockTips)
            {
                Renderer tr = t != null ? t.GetComponentInChildren<Renderer>() : null;
                if (tr != null) layers |= 1 << tr.gameObject.layer;
            }
            foreach (Rigid r in rigid)
            {
                Renderer rr = r.T != null ? r.T.GetComponentInChildren<Renderer>() : null;
                if (rr != null) layers |= 1 << rr.gameObject.layer;
            }
            if (skinHolder != null) layers |= 1 << skinHolder.gameObject.layer;
            fanLayers = layers;
            // Tips nested in a button's popups, not the button's own.
            popupTips.Clear();
            foreach (Transform tip in tips)
                if (tip != null && tip.parent != null && !buttonSet.Contains(tip.parent)) popupTips.Add(tip);
        }

        public void BeforeRender(Camera camera)
        {
            if (rendering) return;
            turnedAtDraw.Clear();
            GatherForRender();
            // The Paint tool's skin list as drawn, open or closed (without its skins' names, which
            // rise apart): the fan places it for the draw and puts it back after.
            Rect paintNow;
            if (paintOptions != null && paintList != null && paintOptions.gameObject.activeInHierarchy
                && (camera.cullingMask & (1 << paintOptions.gameObject.layer)) != 0 && ShownRect(paintOptions, out paintNow, true, true)
                && paintDrawnFrame != Time.frameCount)
            {
                paintDrawn = paintNow;
                paintDrawnFrame = Time.frameCount;
                if (Time.unscaledTime > nextPaintDrawLog && System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_SKINS") != null && paintList.icons != null)
                {
                    nextPaintDrawLog = Time.unscaledTime + 2f;
                    for (int k = 0; k < paintList.icons.Count; k += 4)
                    {
                        Component ic = paintList.icons[k] as Component;
                        Renderer ir = ic != null ? ic.GetComponentInChildren<Renderer>() : null;
                        Collider col = ic != null ? ic.GetComponentInChildren<Collider>() : null;
                        if (ir == null) continue;
                        Vector3 sc = camera.WorldToScreenPoint(ir.bounds.center);
                        Vector3 cc = col != null ? camera.WorldToScreenPoint(col.bounds.center) : Vector3.zero;
                        VrLog.Info("skins list: icon " + k + " drawn at " + sc.x + "," + (Screen.height - sc.y) + ", its collider now at " + cc.x + "," + (Screen.height - cc.y)
                                   + " (" + (col != null ? col.GetType().Name : "none") + "), camera " + VrName.Of(camera.transform));
                    }
                }
            }
            if ((camera.cullingMask & fanLayers) == 0) return;
            foreach (Moved m in turnCandidates)
                if (m.T != null && (camera.cullingMask & (1 << m.T.gameObject.layer)) != 0)
                    turnedAtDraw.Add(m);
            if (rigid.Count + stretch.Count + turnedAtDraw.Count + rowAligns.Count + blockTips.Count == 0 && skinHolder == null) return;
            bool any = turnedAtDraw.Count > 0;
            foreach (RowAlign ra in rowAligns)
                if (ra.Bg != null && (camera.cullingMask & (1 << ra.Bg.gameObject.layer)) != 0) any = true;
            foreach (Transform t in blockTips)
            {
                Renderer tr = t != null ? t.GetComponentInChildren<Renderer>() : null;
                if (tr != null && (camera.cullingMask & (1 << tr.gameObject.layer)) != 0) any = true;
            }
            foreach (Rigid r in rigid)
            {
                if (r.T == null) continue;
                r.Pos = r.T.position;
                r.Rot = r.T.rotation;
                Renderer rr = r.T.GetComponentInChildren<Renderer>();
                if (rr != null && (camera.cullingMask & (1 << rr.gameObject.layer)) != 0) any = true;
            }
            if (skinHolder != null && (camera.cullingMask & (1 << skinHolder.gameObject.layer)) != 0) any = true;
            if (!any) return;
            rendering = true;
            foreach (Rigid r in rigid)
            {
                if (r.T == null || r.Owner.T == null) continue;
                Quaternion turn = Turn(r.Owner);
                r.T.position = r.Owner.T.position + turn * (r.Pos - WasAt(r.Owner));
                r.T.rotation = turn * r.Rot;
            }
            // The backing out to the farthest part carried along, its near end kept.
            foreach (Stretch s in stretch)
            {
                if (s.R == null) continue;
                Transform t = s.R.transform;
                Transform frame = s.Owner.T;
                s.Pos = t.localPosition;
                s.Scale = t.localScale;
                s.Material = s.R.sharedMaterial;
                if (backingMaterial != null) s.R.sharedMaterial = backingMaterial;
                Rect b, d;
                if (!LocalRect(s.R, frame, out b) || b.height <= 0f) continue;
                float far = b.yMin;
                foreach (Rigid r in rigid)
                    if (r.Owner == s.Owner && r.T != null && !VrName.Of(r.T).StartsWith("Mask"))
                        foreach (Renderer pr in r.T.GetComponentsInChildren<Renderer>(false))
                            if (pr.enabled && LocalRect(pr, frame, out d)) far = Mathf.Min(far, d.yMin);
                // From the button's bottom (not over the button, where it showed as a square) to
                // the farthest part.
                Rect oc;
                float top = ColliderLocal(frame, out oc) ? Mathf.Min(b.yMax, oc.yMin) : b.yMax;
                if (top - far <= 0.001f) continue;
                ScaleAlong(t, frame.up, (top - far) / b.height);
                if (LocalRect(s.R, frame, out d)) t.position += frame.TransformVector(new Vector3(0f, top - d.yMax, 0f));
            }
            foreach (RowAlign ra in rowAligns)
            {
                ra.Was.Clear();
                foreach (Transform p in ra.Parts) { ra.Was.Add(p != null ? p.position : Vector3.zero); }
                ra.WasRot.Clear();
                foreach (Transform p in ra.Parts) { ra.WasRot.Add(p != null ? p.rotation : Quaternion.identity); }
                ra.TileAt.Clear();
                foreach (Transform p in ra.Parts) { ra.TileAt.Add(new Vector3(float.NaN, 0f, 0f)); }
                Rect b;
                if (ra.Owner.T == null || !LocalRect(ra.Bg, ra.Owner.T, out b)) continue;
                // Across, the row spans the button, as in Besiege, where the column hangs the button's
                // width under it: its own backing is placed in screen terms and, with the button
                // turned on the arc, stood 15 % of a tile to one side, and the row with it.
                Rect own;
                if (ColliderLocal(ra.Owner.T, out own))
                {
                    // The backing too: left at its place it stood out beside the row as a dark sliver.
                    Draw(ra.Bg.transform);
                    ra.Bg.transform.position += ra.Owner.T.TransformVector(new Vector3(own.center.x - b.center.x, 0f, 0f));
                    b = Rect.MinMaxRect(own.xMin, b.yMin, own.xMax, b.yMax);
                }
                for (int i = 0; i < ra.Parts.Count; i++)
                {
                    Rect d;
                    if (ra.Parts[i] == null || !TileRect(ra.Parts[i], ra.Owner.T, out d)) continue;
                    // Placed by the game in screen directions, it is upright: turned with the button.
                    Quaternion turn = Turn(ra.Owner);
                    if (Quaternion.Angle(ra.Parts[i].rotation, ra.Owner.T.rotation) > Mathf.Abs(ra.Owner.Angle) * 0.5f + 0.5f)
                    {
                        ra.Parts[i].rotation = turn * ra.Parts[i].rotation;
                        if (!TileRect(ra.Parts[i], ra.Owner.T, out d)) continue;
                    }
                    Vector2 target = new Vector2(b.xMin + (i + 0.5f) * b.width / ra.Parts.Count, b.center.y);
                    ra.Parts[i].position += ra.Owner.T.TransformVector(new Vector3(target.x - d.center.x, target.y - d.center.y, 0f));
                    // By the tile's mesh: an off toggle's tile is inactive (Besiege's ToggleBG), and an
                    // inactive renderer's bounds are empty at the world's origin, where its click
                    // area went: a toggle once off could not be switched on again.
                    Transform tile = ra.Parts[i].Find("BG");
                    MeshFilter tm = tile != null ? tile.GetComponent<MeshFilter>() : null;
                    if (tm != null && tm.sharedMesh != null) ra.TileAt[i] = tile.TransformPoint(tm.sharedMesh.bounds.center);
                }
            }
            PlaceSkinPickerNow(camera);
            PlaceBlockTips(camera);
            // Last, the upright ones turned about their centres, everything they carry along.
            turnedPos.Clear();
            turnedRot.Clear();
            heldTips.Clear();
            heldTipPos.Clear();
            heldTipRot.Clear();
            heldTipLocalPos.Clear();
            heldTipLocalRot.Clear();
            foreach (Moved m in turnedAtDraw)
            {
                turnedPos.Add(m.T.position);
                turnedRot.Add(m.T.rotation);
                // Its panel (info) stays upright under the button: turned with it, it hung at a
                // slant down into the time arc, and its raised picture, measured upright, cut it off.
                int folds = heldTips.Count;
                for (int ci26 = 0; ci26 < m.T.childCount; ci26++)
                {
                    Transform f = m.T.GetChild(ci26);
                    if (!IsFoldOut(f) || !f.gameObject.activeInHierarchy || heldTips.Contains(f)) continue;
                    heldTips.Add(f);
                    heldTipPos.Add(f.position);
                    heldTipRot.Add(f.rotation);
                }
                int foldsEnd = heldTips.Count;
                // Its tips likewise stay where they were made upright and measured: turned with
                // it, the info and toggles tips stood at a slant, off their button, and cut by
                // their tile. Not the panel's own tips (free build, centre of forces): the panel
                // carries them back, and held apart they were set first and then moved again
                // with the panel, at a slant and off their button.
                foreach (Transform tip in tips)
                {
                    if (tip == null || !tip.IsChildOf(m.T) || heldTips.Contains(tip)) continue;
                    bool inFold = false;
                    for (int k = folds; k < foldsEnd && !inFold; k++) inFold = tip.IsChildOf(heldTips[k]);
                    if (inFold) continue;
                    heldTips.Add(tip);
                    heldTipPos.Add(tip.position);
                    heldTipRot.Add(tip.rotation);
                }
                Rect c;
                Vector3 pivot = ColliderLocal(m.T, out c) ? m.T.TransformPoint(new Vector3(c.center.x, c.center.y, 0f)) : m.T.position;
                m.T.RotateAround(pivot, camera.transform.forward, m.Angle);
                // In front of the buttons its panel opens over, and its colliders too.
                m.T.position -= camera.transform.forward * Lift;
            }
            for (int i = 0; i < heldTips.Count; i++)
            {
                heldTipLocalPos.Add(heldTips[i].localPosition);
                heldTipLocalRot.Add(heldTips[i].localRotation);
                heldTips[i].position = heldTipPos[i] - camera.transform.forward * Lift;
                heldTips[i].rotation = heldTipRot[i];
            }
            // Where these were drawn, for raising them in VR (they are back in the game's place
            // by the time the raised pictures are measured).
            // The first render of the frame that draws each counts: the frame's first render
            // with a fan layer may not draw the turned buttons (then the info panel was measured
            // where the game keeps its keys and centre-of-mass toggles, far to the side).
            if (drawnRectsFrame != Time.frameCount)
            {
                drawnRectsFrame = Time.frameCount;
                drawnRects.Clear();
                drawnCounts.Clear();
            }
            foreach (Transform t in blockTips) { NoteDrawnOnce(t); }
            foreach (Moved m in turnedAtDraw)
                for (int ci25 = 0; ci25 < m.T.childCount; ci25++)
                {
                    Transform f = m.T.GetChild(ci25);
                    if (IsFoldOut(f)) NoteDrawnOnce(f, true);
                }
            // The tips in popups too: what Besiege places late is drawn away from where the game
            // has it (a fold-out's keys, centre-of-mass and aero toggles, carried with their
            // button), or turned with its tool (symmetry's pivot), and measured where the game
            // has it a tip was raised somewhere else, or cut off.
            foreach (Transform tip in popupTips) { NoteDrawnOnce(tip); }
            foreach (RowAlign ra in rowAligns) NoteDrawnOnce(ra.Bg != null ? ra.Bg.transform.parent : null);
            // The open skin picker's tips, placed with it only for the draw.
            if (skinHolder != null && skinOpen)
            {
                if (skinTipsFrame != Time.frameCount)
                {
                    skinTipsFrame = Time.frameCount;
                    skinTips.Clear();
                    Tooltips(skinHolder, skinTips);
                }
                foreach (Transform t in skinTips) { NoteDrawnOnce(t); }
            }
        }

        readonly List<Transform> skinTips = new List<Transform>();
        int skinTipsFrame = -1;
        Transform paintOptions;
        SkinPaintTool paintList;
        Rect paintDrawn;
        float nextAnchorLog;
        int paintDrawnFrame = -100;
        float nextPaintDrawLog;
        float nextPaintLog;

        public void AfterRender(Camera camera)
        {
            if (!rendering) return;
            rendering = false;
            bool note = collidersNotedFrame != Time.frameCount;
            collidersNotedFrame = Time.frameCount;
            if (note)
            {
                drawnTargets.Clear();
                drawnTargetList.Clear();
                notingDrawn = true;
                foreach (Moved m in turnedAtDraw)
                    if (m.T != null) NoteColliders(m.T, false);
                foreach (Rigid r in rigid) NoteColliders(r.T, false);
                foreach (RowAlign ra in rowAligns)
                    for (int i = 0; i < ra.Parts.Count; i++)
                    {
                        Transform p = ra.Parts[i];
                        NoteColliders(p, false);
                        // Its click box on its tile as drawn: the part's own box lies far from its
                        // tile (symmetry's Placement, Select and Erase: 470 px below it, where the game
                        // has the panel unmirrored), and moved with the part it took no clicks.
                        BoxCollider c = p != null ? p.GetComponent<BoxCollider>() : null;
                        if (c == null || i >= ra.TileAt.Count || float.IsNaN(ra.TileAt[i].x)) continue;
                        colliderTargets[c] = ra.TileAt[i];
                        drawnTargets[c] = ra.TileAt[i];
                    }
            }
            for (int i = 0; i < turnedAtDraw.Count && i < turnedPos.Count; i++)
                if (turnedAtDraw[i].T != null)
                {
                    turnedAtDraw[i].T.position = turnedPos[i];
                    turnedAtDraw[i].T.rotation = turnedRot[i];
                }
            // Their tips' places within them, as before the draw.
            for (int i = 0; i < heldTips.Count && i < heldTipLocalPos.Count; i++)
                if (heldTips[i] != null)
                {
                    heldTips[i].localPosition = heldTipLocalPos[i];
                    heldTips[i].localRotation = heldTipLocalRot[i];
                }
            heldTips.Clear();
            foreach (Rigid r in rigid)
            {
                if (r.T == null) continue;
                r.T.position = r.Pos;
                r.T.rotation = r.Rot;
            }
            foreach (RowAlign ra in rowAligns)
            {
                for (int i = 0; i < ra.Parts.Count && i < ra.Was.Count; i++)
                    if (ra.Parts[i] != null)
                    {
                        ra.Parts[i].position = ra.Was[i];
                        if (i < ra.WasRot.Count) ra.Parts[i].rotation = ra.WasRot[i];
                    }
            }
            for (int i = 0; i < blockTips.Count && i < tipWasPos.Count; i++)
                if (blockTips[i] != null)
                {
                    blockTips[i].position = tipWasPos[i];
                    blockTips[i].rotation = tipWasRot[i];
                }
            UnplaceSkinPicker(note);
            notingDrawn = false;
            foreach (Stretch s in stretch)
                if (s.R != null)
                {
                    s.R.transform.localPosition = s.Pos;
                    s.R.transform.localScale = s.Scale;
                    if (s.Material != null) s.R.sharedMaterial = s.Material;
                }
        }

        // --- the block bar's search box and skins ----------------------------------------------

        /// <summary>
        /// The block search's text box (its background, text and caret; the results are blocks and
        /// fan with the others) beside the search button, turned with it.
        /// </summary>
        // The block bar's arcs: their centre (screen pixels, from the top) and the categories'
        // inner radius, for what stands in the hollow under them (the search field).
        Vector2 blockCentre;
        float blockInner;

        /// <summary>
        /// The block search's field stands upright in the hollow under the categories' arc, its
        /// top just below the arc's middle: in the fan's middle, between the first row and the
        /// menu's handle under it. Beside its button, turned with it, it ran off the fan's end.
        /// </summary>
        void PlaceSearchField(Transform menu, List<Moved> tabs)
        {
            Transform field = FindKept(menu, "SearchField");
            if (field == null || !field.gameObject.activeInHierarchy) return;
            Transform background = field.Find("Background");
            Moved search = null;
            foreach (Moved m in tabs)
                if (TypeOf(m.T).Contains("BlockTabSearchButton")) search = m;
            Rect b, d;
            Renderer bg = background != null ? background.GetComponent<Renderer>() : null;
            if (search == null || bg == null || !Measure(search.T, out b) || !RendRect(bg, out d)) return;
            Camera camera = VrPanes.CameraFor(search.T.gameObject.layer);
            if (camera == null) return;
            if (blockInner <= 0f) return;
            Vector2 target = new Vector2(blockCentre.x, blockCentre.y - blockInner + 16f + d.height * 0.5f);
            Vector2 move = target - d.center;
            float perPixel = PerPixel(camera, field.position);
            for (int ci13 = 0; ci13 < field.childCount; ci13++)
            {
                Transform child = field.GetChild(ci13);
                if (!child.gameObject.activeInHierarchy || IsBlock(child)) continue;
                Draw(child);
                child.position += camera.transform.right * move.x * perPixel - camera.transform.up * move.y * perPixel;
            }
        }

        public static float PerPixel(Camera camera, Vector3 at)
        {
            float depth = camera.WorldToScreenPoint(at).z;
            return (camera.ScreenToWorldPoint(new Vector3(1f, 0f, depth)) - camera.ScreenToWorldPoint(new Vector3(0f, 0f, depth))).magnitude;
        }

        // The skin picker found this frame, placed at draw time.
        Transform skinHolder;

        bool closeSkinsAtUp;

        bool MouseOnSkinBlock()
        {
            Vector2 mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            Rect r;
            if (skinOverlay != null && VrPanes.ColliderRect(skinOverlay.transform, out r) && r.Contains(mouse)) return true;
            return skinSel != null && skinSel.T != null && VrPanes.ColliderRect(skinSel.T, out r) && r.Contains(mouse);
        }
        BoxCollider skinOverlay;
        Moved skinSel;
        const float TabGap = 4f;   // pixels between the selected block's tile and its skins tab
        Vector3 skinHolderPos;
        Quaternion skinHolderRot;
        readonly List<Renderer> skinOff = new List<Renderer>();
        readonly List<Transform> skinScaled = new List<Transform>();
        readonly List<Vector3> skinScaledPos = new List<Vector3>();
        readonly List<Vector3> skinScaledScale = new List<Vector3>();

        /// <summary>
        /// The selected block's skin picker: a tab on the block that opens a panel upwards. The game
        /// places it late in the frame, by where the block was on the bar, with the closed panel
        /// below the tab, hidden behind the bar. Here it is drawn on the block where it is now,
        /// turned with it, in front of the blocks around it, and whatever of it reaches below the
        /// block's top is cut off (shortened, or hidden when wholly below): at draw time, from
        /// where the game has it then.
        /// </summary>
        void PlaceSkinPicker(Transform menu, List<List<Moved>> rows)
        {
            skinHolder = null;
            Transform holder = FindKept(menu, "SkinUIHolder");
            if (holder == null || !holder.gameObject.activeInHierarchy) return;
            Transform overlay = Find(holder, "OverlayButton");
            if (overlay == null || !overlay.gameObject.activeInHierarchy) return;
            BoxCollider oc = overlay.GetComponent<BoxCollider>();
            if (oc == null) return;
            // The selected block is the one whose collider the game switched off.
            Moved sel = null;
            foreach (List<Moved> row in rows)
                foreach (Moved m in row)
                {
                    Rect r;
                    if (sel == null && m.Block && !VrPanes.ColliderRect(m.T, out r)) sel = m;
                }
            if (sel == null) return;
            skinHolder = holder;
            skinOverlay = oc;
            skinSel = sel;
        }

        // The picker's renderers, found once a placing: it walked them four times.
        readonly List<Renderer> skinParts = new List<Renderer>();
        readonly List<BoxCollider> skinBoxes = new List<BoxCollider>();

        void PlaceSkinPickerNow(Camera camera)
        {
            skinPlaceFrame = Time.frameCount;
            skinMapped = false;
            if (skinHolder == null || skinSel == null || skinSel.T == null || skinOverlay == null) return;
            Transform holder = skinHolder;
            Moved sel = skinSel;
            Rect sc;
            if (!ColliderLocal(sel.T, out sc)) return;
            skinHolderPos = holder.position;
            skinHolderRot = holder.rotation;
            holder.GetComponentsInChildren<Renderer>(false, skinParts);
            Rect holderRect = new Rect();
            bool anyPart = false;
            foreach (Renderer r in skinParts)
            {
                Rect d;
                if (!r.enabled || !RendRect(r, out d)) continue;
                holderRect = anyPart ? Rect.MinMaxRect(Mathf.Min(holderRect.xMin, d.xMin), Mathf.Min(holderRect.yMin, d.yMin), Mathf.Max(holderRect.xMax, d.xMax), Mathf.Max(holderRect.yMax, d.yMax)) : d;
                anyPart = true;
            }
            Vector3 selCentre = sel.T.TransformPoint(new Vector3(sc.center.x, sc.center.y, 0f));
            // The game's centre: the collider itself may still be where it was drawn last frame.
            Vector3 overlayCentre = skinOverlay.transform.TransformPoint(GameCentre(skinOverlay));
            // Open, upright, not turned with its block on the arc: turned, it swung far to the side
            // of the block (on the bar's left flank, left and down) and read at a slant. Closed, it is
            // only its tab (the dark strip with the skins icon) and is turned with the block, about the
            // block's middle, so the tab lies along the tile's top edge: upright, it stood askew over
            // the turned tile.
            Quaternion turn = Quaternion.identity;
            Vector3 tabLift = Vector3.zero;
            if (skinPicker != null && skinPicker.collapsed)
            {
                Vector3 fwd = camera.transform.forward;
                Vector3 tileUp = Vector3.ProjectOnPlane(sel.T.up, fwd), holderUp = Vector3.ProjectOnPlane(holder.up, fwd);
                if (tileUp.sqrMagnitude > 1e-8f && holderUp.sqrMagnitude > 1e-8f)
                {
                    turn = Quaternion.AngleAxis(Vector3.Angle(holderUp, tileUp) * Mathf.Sign(Vector3.Dot(Vector3.Cross(holderUp, tileUp), fwd)), fwd);
                    // The tab stands on the block's click area, and the rounded tile drawn round
                    // the block is larger: it overlapped the tile's top. Raised to the tile's top
                    // edge and TabGap beyond.
                    float perPixel = PerPixel(camera, selCentre);
                    float blockHalf = 0.5f * sel.T.TransformVector(new Vector3(0f, sc.height, 0f)).magnitude;
                    float extra = Mathf.Max(0f, 0.5f * sel.TH * perPixel - blockHalf) + TabGap * perPixel;
                    tabLift = tileUp.normalized * extra;
                }
            }
            Vector3 was = holder.position;
            Vector3 offset = was - overlayCentre;
            offset -= Vector3.Project(offset, camera.transform.forward);
            Vector3 at = selCentre + turn * offset;
            holder.rotation = turn * holder.rotation;
            holder.position = at + Vector3.Project(was - at, camera.transform.forward) + tabLift;
            // As near the camera as its parts allow (the blocks' 3D models reach far forward).
            float nearest = float.MaxValue;
            foreach (Renderer r in skinParts)
                if (r.enabled) nearest = Mathf.Min(nearest, camera.WorldToScreenPoint(r.bounds.min).z, camera.WorldToScreenPoint(r.bounds.max).z);
            // Its click areas too: the skins' boxes stand a unit nearer than their pictures, and
            // lifted by the pictures alone they ended before the camera's near plane, where the
            // mouse's ray starts: no skin could be clicked. From the boxes' own shape (no physics
            // query while drawing).
            holder.GetComponentsInChildren<BoxCollider>(false, skinBoxes);
            foreach (BoxCollider bc in skinBoxes)
            {
                if (!bc.enabled) continue;
                Vector3 c = bc.transform.TransformPoint(GameCentre(bc));
                float half = 0.5f * Mathf.Abs(Vector3.Dot(bc.transform.TransformVector(bc.size), camera.transform.forward));
                nearest = Mathf.Min(nearest, camera.WorldToScreenPoint(c).z - half);
            }
            float lift = nearest == float.MaxValue ? PanelLift : Mathf.Clamp(nearest - camera.nearClipPlane - 0.5f, 0f, PanelLift);
            holder.position -= camera.transform.forward * lift;
            // Its skins' tooltips, placed by the game by the holder's own place, follow it.
            skinMapped = true;
            skinMappedFrame = Time.frameCount;
            skinWasPos = was;
            skinWasRot = skinHolderRot;
            skinNowPos = holder.position;
            skinNowRot = holder.rotation;
            skinWasRect = holderRect;
            // The block's top, in the upright holder's frame: what reaches below it is cut there.
            float blockH = sel.T.TransformVector(new Vector3(0f, sc.height, 0f)).magnitude;
            Vector3 frameUp = holder.up;
            float top = holder.InverseTransformPoint(selCentre + frameUp * blockH * 0.5f + tabLift).y;
            float h = holder.InverseTransformVector(frameUp * blockH).magnitude;
            sc = Rect.MinMaxRect(0f, top - h, 1f, top);
            float e = sc.height * 0.02f;
            foreach (Renderer rend in skinParts)
            {
                Rect d;
                if (!rend.enabled || !LocalRect(rend, holder, out d) || d.height <= 0f) continue;
                // An empty slot's silhouette (`InactiveSkinIcon`, shader `Silhouette`) draws what is
                // behind it on the screen, and in the picker's own render that was pieces of its header:
                // on the last page a second "< 3" and arrow ends stood in the empty slots. Hidden for
                // the draw, as cut parts are.
                Material sm = rend.sharedMaterial;
                bool secondPageNum = sm != null && VrName.Of(sm) == "InactiveSkinIcon";
                if (!secondPageNum && (d.yMin >= sc.yMax - e || rend.transform.IsChildOf(skinOverlay.transform))) continue;   // the tab itself stays clickable
                Transform t = rend.transform;
                skinScaled.Add(t);
                skinScaledPos.Add(t.localPosition);
                skinScaledScale.Add(t.localScale);
                // Not switched off: this runs after culling, where switching a renderer off
                // crashed the player. Shrunk to nothing instead.
                if (d.yMax <= sc.yMax + e || secondPageNum)
                {
                    t.localScale = Vector3.one * 1e-5f;
                    skinOff.Add(rend);
                    continue;
                }
                ScaleAlong(t, frameUp, (d.yMax - sc.yMax) / d.height);
                Rect after;
                if (LocalRect(rend, holder, out after)) t.position += holder.TransformVector(new Vector3(0f, d.yMax - after.yMax, 0f));
            }
            // Open: something of it stands well above the block (not just the tab). Where it is
            // drawn, without the parts shrunk away, for raising it in VR.
            // Open is the picker's own state where it has one: measured from what is drawn, a
            // render with the other menus' renderers off (drawing menus apart) found it closed,
            // and if that render noted the colliders the open skins were sent away.
            bool open = false, any = false;
            Rect rect = new Rect();
            // At rest: the skin under the mouse is grown by ScaleOnMouseOver, and with it in the
            // measure the panel widened on that side (the default skin's, the right-hand column's),
            // and the plugin, centring it across its block, moved it the other way.
            VrPanes.GrownUnder(holder, skinGrown, skinGrownBy);
            foreach (Renderer rend in skinParts)
            {
                Rect d, q;
                // Not its skins' tips (their names), which rise in front of it on their own:
                // measured in, the panel grew and moved whenever one showed.
                if (!rend.enabled || skinOff.Contains(rend) || VrPanes.Transparent(rend) || InTooltip(rend.transform, holder) || !RendRect(rend, out q)) continue;
                for (int g = 0; g < skinGrown.Count; g++)
                {
                    if (rend.transform != skinGrown[g] && !rend.transform.IsChildOf(skinGrown[g])) continue;
                    Camera gc = VrPanes.CameraFor(rend.gameObject.layer);
                    if (gc == null) break;
                    Vector3 pv = gc.WorldToScreenPoint(skinGrown[g].position);
                    Vector2 pivot = new Vector2(pv.x, Screen.height - pv.y);
                    float k = skinGrownBy[g];
                    q = Rect.MinMaxRect(pivot.x + (q.xMin - pivot.x) * k, pivot.y + (q.yMin - pivot.y) * k,
                                        pivot.x + (q.xMax - pivot.x) * k, pivot.y + (q.yMax - pivot.y) * k);
                    break;
                }
                if (!rend.transform.IsChildOf(skinOverlay.transform) && LocalRect(rend, holder, out d) && d.yMax > sc.yMax + sc.height) open = true;
                rect = any ? Rect.MinMaxRect(Mathf.Min(rect.xMin, q.xMin), Mathf.Min(rect.yMin, q.yMin), Mathf.Max(rect.xMax, q.xMax), Mathf.Max(rect.yMax, q.yMax)) : q;
                any = true;
            }
            if (skinPickerOf != holder)
            {
                skinPickerOf = holder;
                skinPicker = holder.GetComponentInChildren<PrefabVisualUI>(true);
            }
            if (skinPicker != null) skinOpen = !skinPicker.collapsed;
            else if (any) skinOpen = open;
            // Room on every side for a skin grown under the mouse at the panel's edge: its picture
            // is cut by the panel's tile, and the hovered default skin showed a stray bit of itself.
            if (any) rect = Rect.MinMaxRect(rect.xMin - SkinHoverRoom, rect.yMin, rect.xMax + SkinHoverRoom, rect.yMax + SkinHoverRoom);
            if (any && open && pickerTrace && skinOpen && (Mathf.Abs(rect.xMin - skinRect.xMin) > 1f || Mathf.Abs(rect.xMax - skinRect.xMax) > 1f
                                                         || Mathf.Abs(rect.yMin - skinRect.yMin) > 1f || Mathf.Abs(rect.yMax - skinRect.yMax) > 1f))
            {
                string edges = "";
                foreach (Renderer rend in skinParts)
                {
                    Rect q;
                    if (!rend.enabled || skinOff.Contains(rend) || VrPanes.Transparent(rend) || InTooltip(rend.transform, holder) || !RendRect(rend, out q)) continue;
                    if (Mathf.Abs(q.xMin - rect.xMin) < 1f || Mathf.Abs(q.xMax - rect.xMax) < 1f || Mathf.Abs(q.yMin - rect.yMin) < 1f || Mathf.Abs(q.yMax - rect.yMax) < 1f)
                        edges += " | " + VrCommands.PathOf(rend.transform) + " " + q;
                }
                VrLog.Info("picker rect " + skinRect + " -> " + rect + ", mouse " + (int)Input.mousePosition.x + "," + (Screen.height - (int)Input.mousePosition.y) + ", on its edges:" + edges);
            }
            if (any && open) skinRect = rect;
            skinOpenFrame = Time.frameCount;
            if (pickerTrace && skinPicker != null && skinPicker.collapsed && !pickerOpened && Time.timeSinceLevelLoad > pickerAt)
            {
                pickerOpened = true;
                skinPicker.Open();
                VrLog.Info("test: block skin picker opened");
            }
        }
        static readonly float pickerPagesAt = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_PICKER_PAGES") ?? "", 0f);
        float nextPickerPage;
        float nextSkinTrace, nextPaintRayLog;
        static readonly bool pickerTrace = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_PICKER") != null;
        static readonly float pickerAt = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_PICKER") ?? "", 20f);
        bool pickerOpened;

        // BESIEGEVR_TRACE_HOVER: each skin's click area and the picker's state, every 2 s, for a
        // test click. Outside rendering: Collider.bounds read from the camera callbacks, where the
        // picker is placed, went with native crashes at a level's load.
        void TracePaintRay()
        {
            if (paintList != null && !paintList.collapsed && Time.unscaledTime >= nextPaintRayLog && System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_SKINS") != null)
            {
                nextPaintRayLog = Time.unscaledTime + 2f;
                Camera pcam = VrPanes.CameraFor(paintList.gameObject.layer);
                string along = "";
                if (pcam != null)
                    foreach (RaycastHit h in Physics.RaycastAll(pcam.ScreenPointToRay(Input.mousePosition), 100000f))
                    {
                        string comps = "";
                        foreach (Component cp in h.collider.GetComponents<Component>()) comps += cp.GetType().Name + " ";
                        along += " " + VrCommands.PathOf(h.collider.transform) + " [" + comps + "] size " + (h.collider is BoxCollider ? ((BoxCollider)h.collider).size.ToString() : h.collider.GetType().Name) + "@" + h.distance.ToString("F2");
                    }
                BoxCollider colBox = null;
                foreach (UIHoverArea a in paintList.GetComponentsInChildren<UIHoverArea>(false)) if (colBox == null) colBox = a.GetComponent<BoxCollider>();
                if (colBox != null) along += " | COL centre " + colBox.center + " world " + colBox.bounds.center + (colliderTargets.ContainsKey(colBox) ? " targeted" : "") + (drawnTargets.ContainsKey(colBox) ? " drawn " + drawnTargets[colBox] : "");
                along += " | pushed " + pushedAreas.Count + " " + (Time.frameCount - pushedFrame) + " frames ago, homes " + areaHomeList.Count;
                foreach (BoxCollider pb in pushedAreas) if (pb != null) along += " " + VrName.Of(pb.transform.parent) + "/" + VrName.Of(pb.transform) + (colliderCentre.ContainsKey(pb) ? "(placed)" : "");
                VrLog.Info("skins list ray: mouse " + (int)Input.mousePosition.x + "," + (Screen.height - (int)Input.mousePosition.y) + " hits" + along);
            }
        }

        void TraceSkins()
        {
            // BESIEGEVR_TEST_PICKER_PAGES=<seconds>: from then on, the open picker turns a page
            // every 8 s, as its Next button does.
            if (pickerPagesAt > 0f && skinPicker != null && !skinPicker.collapsed && Time.timeSinceLevelLoad > pickerPagesAt
                && Time.unscaledTime > nextPickerPage)
            {
                nextPickerPage = Time.unscaledTime + 8f;
                skinPicker.NextPage();
                VrLog.Info("test: block skin picker next page");
            }
            Transform holder = skinHolder;
            Moved sel = skinSel;
            if (holder == null || sel == null || sel.T == null) return;
            if (Time.unscaledTime >= nextSkinTrace && System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_HOVER") != null)
            {
                // Each skin's click area, as drawn, and its picture's rectangle: for a test click.
                nextSkinTrace = Time.unscaledTime + 2f;
                Rect selR;
                object active = ReferenceMaster.ActiveSkin;
                System.Reflection.FieldInfo skinName = active != null ? active.GetType().GetField("texPath") : null;
                string wins = "";
                foreach (Rect w in Windows) wins += w + " ";
                string line = "skins: windows [" + wins + "] onWindow " + MouseOnWindow() + " hoverBar '" + hoverBar + "' hits " + VrRig.MouseEventHits() + " active " + (active == null ? "none" : skinName != null ? "" + skinName.GetValue(active) : active.ToString()) + " frame " + Time.frameCount + " placed " + skinPlaceFrame + " mapped " + skinMappedFrame + " unplaced " + skinUnplaceFrame + " noted " + skinNoteFrame + " sel " + VrName.Of(sel.T) + (VrPanes.ColliderRect(sel.T, out selR) ? " " + selR : " (no collider)") + " " + (skinOpen ? "open " : "closed ") + skinRect + " mouse " + (int)Input.mousePosition.x + "," + (Screen.height - (int)Input.mousePosition.y);
                foreach (Collider c in holder.GetComponentsInChildren<Collider>(false))
                {
                    Rect cr;
                    BoxCollider bc = c as BoxCollider;
                    Vector3 home;
                    string shifted = bc != null && colliderCentre.TryGetValue(bc, out home) ? ((bc.center - home).sqrMagnitude > 1e-6f ? " shifted" : " home") : " untracked";
                    if (c.enabled && VrPanes.ColliderRect(c.transform, out cr)) line += "; " + VrName.Of(c.transform) + " " + (int)cr.center.x + "," + (int)cr.center.y + " " + (int)cr.width + "x" + (int)cr.height + shifted;
                }
                Camera hc = VrPanes.CameraFor(holder.gameObject.layer);
                if (hc != null)
                {
                    Ray ray = hc.ScreenPointToRay(Input.mousePosition);
                    line += " | cam " + VrName.Of(hc.transform) + " ortho " + hc.orthographic + " clip " + hc.nearClipPlane + ".." + hc.farClipPlane + " eventMask " + hc.eventMask + " at " + hc.transform.position + " ray " + ray.origin + ">" + ray.direction + " hits:";
                    foreach (RaycastHit h in Physics.RaycastAll(ray, 100000f))
                        line += " " + VrName.Of(h.collider.transform) + "@" + h.distance.ToString("F1") + "L" + h.collider.gameObject.layer;
                }
                VrLog.Info(line);
            }
        }


        bool skinOpen;
        // Set by VrRig every frame: the pointing ray is on a fanned bar but not on the open skin list.
        public static bool RayOffSkins;
        Rect skinRect;
        readonly List<Transform> skinGrown = new List<Transform>();
        readonly List<float> skinGrownBy = new List<float>();
        const float SkinHoverRoom = 24f;   // pixels: the selected skin's 108-pixel backing grown 1.4 times reaches 22 further
        Transform skinPickerOf;
        PrefabVisualUI skinPicker;
        int skinOpenFrame = -1;

        void AwayExcept(Transform t, Transform keep)
        {
            if (t == keep) return;
            if (!keep.IsChildOf(t))
            {
                NoteColliders(t, true);
                return;
            }
            BoxCollider own = t.GetComponent<BoxCollider>();
            if (own != null && !colliderTargets.ContainsKey(own))
            {
                if (!colliderCentre.ContainsKey(own))
                {
                    colliderCentre[own] = own.center;
                    colliderList.Add(own);
                }
                colliderTargets[own] = t.TransformPoint(colliderCentre[own]) + Vector3.up * 100000f;
                targetList.Add(own);
                if (notingDrawn && !drawnTargets.ContainsKey(own))
                {
                    drawnTargets[own] = colliderTargets[own];
                    drawnTargetList.Add(own);
                }
            }
            for (int ci36 = 0; ci36 < t.childCount; ci36++) { Transform child = t.GetChild(ci36); AwayExcept(child, keep); }
        }

        int skinUnplaceFrame, skinNoteFrame, skinPlaceFrame, skinMappedFrame;
        void UnplaceSkinPicker(bool note)
        {
            skinUnplaceFrame = Time.frameCount;
            if (note) skinNoteFrame = Time.frameCount;
            if (skinHolder == null || !skinMapped) return;
            if (note)
            {
                foreach (Renderer r in skinOff) NoteColliders(r.transform, true);
                // Closed, the picker stays active, faded out, and its skins' colliders came along
                // above the block: invisible buttons in mid-screen that took world clicks (and
                // the build ghost). Only its tab stays where it is drawn.
                if (!skinOpen) AwayExcept(skinHolder, skinOverlay.transform);
                NoteColliders(skinHolder, false);
            }
            for (int i = skinScaled.Count - 1; i >= 0; i--)
                if (skinScaled[i] != null)
                {
                    skinScaled[i].localPosition = skinScaledPos[i];
                    skinScaled[i].localScale = skinScaledScale[i];
                }
            skinScaled.Clear();
            skinScaledPos.Clear();
            skinScaledScale.Clear();
            skinOff.Clear();
            skinHolder.position = skinHolderPos;
            skinHolder.rotation = skinHolderRot;
            skinMapped = false;
        }

        // --- backgrounds -----------------------------------------------------------------------

        /// <summary>
        /// The toolbar's own drawing that is not part of a button (the dark strips the buttons sat
        /// on) stays where the bar was: off while fanned. Only wide strips at the screen's edge,
        /// never inside a fold-out: panels the game opens (the skin picker, settings) must show.
        /// </summary>
        readonly List<Renderer> menuRenderers = new List<Renderer>();
        readonly HashSet<int> buttonStripChecked = new HashSet<int>();

        void HideBackground(Transform menu, List<Transform> buttons)
        {
            buttonSet.Clear();
            foreach (Transform b in buttons) { buttonSet.Add(b); }
            Rect screen = new Rect(0f, 0f, Screen.width, Screen.height);
            menu.GetComponentsInChildren<Renderer>(false, menuRenderers);
            foreach (Renderer r in menuRenderers)
            {
                if (!r.enabled) continue;
                if (InsideButton(r.transform, menu))
                {
                    // Measured once per renderer, for the log only: every block's icon measured
                    // every frame cost the fan most of a millisecond.
                    Rect b;
                    if (buttonStripChecked.Add(r.GetInstanceID()) && RendRect(r, out b)) NoteEdgeStrip(r, b, "in a button", false, b);
                    continue;
                }
                Rect d;
                // A closed fold-out (settings) is a hairline along the screen's edge: in VR a
                // dark line along the top of the tools and the bottom of the blocks. Open, it is
                // taller at once, so this is decided afresh every frame.
                Rect own;
                if (RendRect(r, out own) && own.height <= 4f && own.width >= 50f &&
                    (own.yMin <= 2f || own.yMax >= Screen.height - 2f))
                {
                    r.enabled = false;
                    hidden.Add(r);
                    continue;
                }
                if (InsideFoldOut(r.transform, menu))
                {
                    NoteEdgeStrip(r, own, "in a fold-out", false, own);
                    continue;
                }
                // The bar groups' stencil masks draw too: thin lines at the screen's edge.
                if (VrName.Of(r).StartsWith("Mask"))
                {
                    r.enabled = false;
                    hidden.Add(r);
                    continue;
                }
                bool measured = VrPanes.MeshRect(r.transform, screen, out d);
                bool strip = measured && d.width > 2f * d.height && (d.yMin <= 2f || d.yMax >= Screen.height - 2f);
                // A piece in a bottom corner (the mod categories' slider backing, bottom left).
                bool corner = measured && d.yMax >= Screen.height - 20f && (d.xMin <= 2f || d.xMax >= Screen.width - 2f);
                if (corner) strip = true;
                if (!strip)
                {
                    NoteEdgeStrip(r, own, measured ? "measured " : "not measured", measured, d);
                    continue;
                }
                r.enabled = false;
                hidden.Add(r);
            }
        }

        // Once per renderer: a wide, low piece along the screen's top or bottom edge that is left
        // drawn (a dark band along a bar in VR), with why, for finding what it is.
        readonly HashSet<int> edgeNoted = new HashSet<int>();
        void NoteEdgeStrip(Renderer r, Rect own, string why, bool withRect, Rect rect)
        {
            // What shows of it: a tall piece mostly off the screen is a band along its edge.
            own = Rect.MinMaxRect(Mathf.Max(own.xMin, 0f), Mathf.Max(own.yMin, 0f),
                                  Mathf.Min(own.xMax, Screen.width), Mathf.Min(own.yMax, Screen.height));
            if (own.width <= 0f || own.height <= 0f) return;
            if (own.width < 200f || own.height > 80f || (own.yMin > 2f && own.yMax < Screen.height - 2f)) return;
            if (!edgeNoted.Add(r.GetInstanceID())) return;
            string path = r.name;
            for (Transform t = r.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
            VrLog.Info("edge strip left drawn: " + path + " " + own + " (" + why + (withRect ? rect.ToString() : "") + ")");
        }

        static bool InsideFoldOut(Transform t, Transform menu)
        {
            for (; t != null && t != menu; t = t.parent)
                if (IsFoldOut(t)) return true;
            return false;
        }

        bool InsideButton(Transform t, Transform menu)
        {
            for (; t != null && t != menu; t = t.parent)
                if (buttonSet.Contains(t)) return true;
            return false;
        }

        // --- backings --------------------------------------------------------------------------

        const string BackingName = "VR backing";
        readonly Dictionary<Transform, GameObject> backings = new Dictionary<Transform, GameObject>();
        readonly List<GameObject> backingList = new List<GameObject>();
        static readonly Dictionary<int, Mesh> backingMeshes = new Dictionary<int, Mesh>();
        Material backingMaterial;
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        /// <summary>
        /// A rectangle with rounded corners behind every toolbar button and block category, in
        /// the material of the play button's own square backing. A button's own square backing
        /// (play's and home's, a selected tool's red, a selected category's black, the selected
        /// block's red) is switched off and its material used for the rounded one instead. Blocks
        /// have one only while selected.
        /// </summary>
        void Backings(List<List<Moved>> rows)
        {
            if (backingMaterial == null)
            {
                GameObject play = GameObject.Find("HUD/TopBar/Align (Top Left)/PlayButton/BG");
                if (play == null || play.GetComponent<Renderer>() == null) return;
                backingMaterial = play.GetComponent<Renderer>().sharedMaterial;
            }
            foreach (List<Moved> row in rows)
                foreach (Moved m in row)
                {
                    Renderer own;
                    if (!selectedLook.TryGetValue(m.T, out own)) own = OwnBacking(m);
                    // The skins tool shows itself selected by a red square inside its own backing
                    // (BG/Active, MenuPinkRed): drawn deeper than the rounded tile, it was hidden
                    // behind it. Showing, it is the tile's look, and is hidden for drawing too.
                    Renderer inner = own != null ? ShownInside(own) : null;
                    if (inner != null)
                    {
                        own.enabled = false;
                        drawHidden.Add(own);
                        own = inner;
                    }
                    Material material = own != null ? own.sharedMaterial : (m.Block ? null : backingMaterial);
                    // A selected tool's red is the game's per-renderer colour over a dark material.
                    if (own != null) own.GetPropertyBlock(block);
                    else block.Clear();
                    // Off for drawing only: the game switches a deselected one off itself, and must
                    // find it as it left it.
                    if (own != null)
                    {
                        own.enabled = false;
                        drawHidden.Add(own);
                    }
                    PlaceBacking(m, material);
                }
        }

        // A child of a button's own backing drawing over the same square, switched on (a selected look).
        static Renderer ShownInside(Renderer own)
        {
            Transform t = own.transform;
            Bounds ob = own.bounds;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform child = t.GetChild(i);
                if (!child.gameObject.activeInHierarchy) continue;
                Renderer r = child.GetComponent<Renderer>();
                if (r == null || !r.enabled || r.GetComponent<MeshFilter>() == null) continue;
                Bounds b = r.bounds;
                if (Mathf.Abs(b.size.x - ob.size.x) > ob.size.x * 0.3f || Mathf.Abs(b.size.y - ob.size.y) > ob.size.y * 0.3f) continue;
                if (!b.Contains(new Vector3(ob.center.x, ob.center.y, b.center.z))) continue;
                return r;
            }
            return null;
        }

        // A direct child drawing a plain square about the button's own size, behind it.
        Renderer OwnBacking(Moved m)
        {
            Rect c;
            if (!ColliderLocal(m.T, out c)) return null;
            for (int ci14 = 0; ci14 < m.T.childCount; ci14++)
            {
                Transform child = m.T.GetChild(ci14);
                if (!child.gameObject.activeInHierarchy || VrName.Of(child) == BackingName) continue;
                string n = VrName.Of(child);
                if (n.Contains("Icon") || n.Contains("Shadow") || n.Contains("Tooltip")) continue;
                Renderer r = child.GetComponent<Renderer>();
                Rect d;
                if (r == null || !r.enabled || VrPanes.Transparent(r) || r.GetComponent<MeshFilter>() == null || !LocalRect(r, m.T, out d)) continue;
                if (Mathf.Abs(d.width - c.width) > c.width * 0.3f || Mathf.Abs(d.height - c.height) > c.height * 0.3f) continue;
                if (!d.Contains(c.center)) continue;
                return r;
            }
            return null;
        }

        void PlaceBacking(Moved m, Material material)
        {
            Transform button = m.T;
            GameObject backing;
            backings.TryGetValue(button, out backing);
            Camera camera = VrPanes.CameraFor(button.gameObject.layer);
            Rect c;
            if (material == null || camera == null || !Measure(button, out c))
            {
                if (backing != null) backing.SetActive(false);
                return;
            }
            int w = Mathf.RoundToInt(m.TW), h = Mathf.RoundToInt(m.TH);
            if (backing == null)
            {
                backing = new GameObject(BackingName);
                backing.layer = button.gameObject.layer;
                backing.transform.SetParent(button, false);
                backing.AddComponent<MeshFilter>();
                backing.AddComponent<MeshRenderer>();
                backings[button] = backing;
                backingList.Add(backing);
            }
            backing.SetActive(true);
            backing.GetComponent<MeshFilter>().sharedMesh = RoundedRect(w, h);
            MeshRenderer mr = backing.GetComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.SetPropertyBlock(block);
            // Just behind what the button draws. Panels opening over other buttons (info over
            // home) are brought forward themselves.
            // Its own visuals only (itself and its direct children): a panel it opens can sit much
            // deeper (symmetry's blurred backing), and behind that the backing fell past the
            // camera's far plane.
            float far = float.MinValue;
            for (int ci15 = 0; ci15 < button.childCount; ci15++)
            {
                Transform t = button.GetChild(ci15);
                Renderer r = t.GetComponent<Renderer>();
                if (r != null && t.gameObject != backing && r.enabled && t.gameObject.activeInHierarchy && !VrName.Of(t).Contains("Tooltip"))
                    far = Mathf.Max(far, camera.WorldToScreenPoint(r.bounds.center).z);
            }
            if (far == float.MinValue) far = camera.WorldToScreenPoint(button.position).z;
            Vector3 centre = camera.ScreenToWorldPoint(new Vector3(c.center.x, Screen.height - c.center.y, far + 0.2f));
            float perPixel = PerPixel(camera, centre);
            backing.transform.position = centre;
            backing.transform.rotation = Turn(m) * camera.transform.rotation;
            Vector3 parent = button.lossyScale;
            backing.transform.localScale = new Vector3(perPixel / Mathf.Max(1e-6f, Mathf.Abs(parent.x)), perPixel / Mathf.Max(1e-6f, Mathf.Abs(parent.y)), 1f);
        }

        // A w x h pixel rectangle with rounded corners, centred, facing a camera looking down +z,
        // every vertex sampling the middle of the texture: a flat colour from the material.
        public static Mesh RoundedRect(int w, int h)
        {
            int key = w * 10000 + h;
            Mesh mesh;
            if (backingMeshes.TryGetValue(key, out mesh) && mesh != null) return mesh;
            const int perCorner = 8;
            float rad = Mathf.Min(Corner, Mathf.Min(w, h) * 0.5f);
            float hx = w * 0.5f - rad, hy = h * 0.5f - rad;
            int n = perCorner * 4;
            Vector3[] v = new Vector3[n + 1];
            Vector2[] uv = new Vector2[n + 1];
            int[] tri = new int[n * 3];
            v[0] = Vector3.zero;
            uv[0] = new Vector2(0.5f, 0.5f);
            Vector2[] corners = { new Vector2(hx, hy), new Vector2(-hx, hy), new Vector2(-hx, -hy), new Vector2(hx, -hy) };
            for (int k = 0; k < 4; k++)
                for (int j = 0; j < perCorner; j++)
                {
                    float a = (k * 90f + j * 90f / (perCorner - 1)) * Mathf.Deg2Rad;
                    int i = k * perCorner + j;
                    v[i + 1] = new Vector3(corners[k].x + rad * Mathf.Cos(a), corners[k].y + rad * Mathf.Sin(a), 0f);
                    uv[i + 1] = new Vector2(0.5f, 0.5f);
                }
            for (int i = 0; i < n; i++)
            {
                tri[i * 3] = 0;
                tri[i * 3 + 1] = (i + 1) % n + 1;
                tri[i * 3 + 2] = i + 1;
            }
            mesh = new Mesh();
            mesh.vertices = v;
            mesh.uv = uv;
            mesh.triangles = tri;
            mesh.RecalculateBounds();
            backingMeshes[key] = mesh;
            return mesh;
        }

        void RemoveBackings()
        {
            foreach (GameObject g in backingList)
                if (g != null) Object.Destroy(g);
            backingList.Clear();
            backings.Clear();
        }

        // --- tips in front ---------------------------------------------------------------------

        readonly List<Transform> tips = new List<Transform>();
        readonly HashSet<Transform> liftedTips = new HashSet<Transform>();
        readonly List<Transform> liftUndo = new List<Transform>();
        readonly List<Vector3> liftUndoBy = new List<Vector3>();
        readonly List<Transform> uprightUndo = new List<Transform>();
        readonly List<Quaternion> uprightUndoRot = new List<Quaternion>();

        bool IsDrawn(Transform t)
        {
            foreach (Drawn x in drawn)
                if (x.T == t) return true;
            return false;
        }

        void UndoLifts()
        {
            for (int i = 0; i < liftUndo.Count; i++)
                if (liftUndo[i] != null) liftUndo[i].position += liftUndoBy[i];
            liftUndo.Clear();
            liftUndoBy.Clear();
            for (int i = uprightUndo.Count - 1; i >= 0; i--)
                if (uprightUndo[i] != null) uprightUndo[i].localRotation = uprightUndoRot[i];
            uprightUndo.Clear();
            uprightUndoRot.Clear();
        }

        /// <summary>
        /// The buttons' own tips are brought towards the camera for drawing (the orthographic HUD
        /// camera keeps them in place on screen), a category's name over the blocks above it: the
        /// blocks' pictures are 3D models that reach well towards the camera. Blocks' tooltips are
        /// only collected here; they are placed at draw time (PlaceBlockTips).
        /// </summary>
        void TooltipsInFront()
        {
            tips.Clear();
            foreach (Moved b in moved)
            {
                if (b.T == null || !b.T.gameObject.activeInHierarchy) continue;
                // A sub-button's too (set-on-ground, reset rotation): left behind, the next tiles
                // on the arc covered it.
                Tooltips(b.T, tips);
            }
            blockTips.Clear();
            GameObject root = GameObject.Find("_PERSISTENT/BLOCKS/Tooltips (runtime)");
            if (root != null)
                for (int ci26 = 0; ci26 < root.transform.childCount; ci26++)
                {
                    Transform t = root.transform.GetChild(ci26);
                    if (t.gameObject.activeInHierarchy) blockTips.Add(t);
                }
            // Each once: a tip inside a nested button is found from every button around it, and
            // lifted once for each it went behind the HUD camera and was not drawn at all.
            liftedTips.Clear();
            foreach (Transform t in tips)
            {
                if (!liftedTips.Add(t)) continue;
                Renderer r = t.GetComponentInChildren<Renderer>();
                Camera camera = r != null ? VrPanes.CameraFor(r.gameObject.layer) : null;
                if (camera == null) continue;
                Vector3 toward = camera.transform.forward * Lift;
                // Upright, about its own pivot: a tip turns with its tile on the arc, and set-on-
                // ground's and reset rotation's labels, risen on their own, read at a slant.
                uprightUndo.Add(t);
                uprightUndoRot.Add(t.localRotation);
                Vector3 e = (Quaternion.Inverse(camera.transform.rotation) * t.rotation).eulerAngles;
                t.rotation = camera.transform.rotation * Quaternion.Euler(e.x, e.y, 0f);
                // Then against its own button, on the side Besiege has it: placed by Besiege for
                // the flat bar, it kept that offset as the button turned on the arc, and stood over
                // the next tile with its arrow pointing past its button (set on ground, reset
                // rotation; the tools' and categories' names alike).
                Vector3 beside = BesideOwner(t, camera);
                // A tip moved for drawing already (a drop-down's own) goes back with that move.
                // Any other is put back by the same step in AfterDraw, whatever the game did to it
                // meanwhile: put back only if untouched, a tip the game eases (set-on-ground's)
                // kept every frame's lift and was soon behind the camera.
                if (IsDrawn(t)) t.position -= toward;
                else
                {
                    t.position -= toward;
                    liftUndo.Add(t);
                    liftUndoBy.Add(toward - beside);
                }
            }
        }

        const float TipGap = 4f;   // window pixels between a tip and its button

        /// <summary>
        /// Moves a tip (upright already) so its edge facing its button stands TipGap from the
        /// button's click area, centred along that edge, on whichever side Besiege put it. The
        /// one rule for every fanned button's tip. Returns the world move.
        /// </summary>
        static Vector3 BesideOwner(Transform tip, Camera camera)
        {
            Transform owner = TipOwner(tip);
            Rect o, r;
            if (owner == null || owner == tip || !camera.orthographic || !ShownRect(tip, out r)) return Vector3.zero;
            // By its click area, unless it draws somewhere else: what Besiege places late (a
            // fold-out's keys, centre-of-mass and aero toggles, symmetry's pivot) is drawn away
            // from the game's place, where its tip still is, and its collider is kept where drawn;
            // measured by that, the tip was moved twice and drawn off the screen. The keys' and
            // centre of mass's own backing draws nothing: then the toggle round it, its icons.
            Rect c;
            bool hasCollider = VrPanes.ColliderRect(owner, out c);
            bool drawn = ShownRect(owner, out o, true)
                         || InsideFoldOut(owner, null) && owner.parent != null && ShownRect(owner.parent, out o, true);
            if (hasCollider && !(drawn && (c.center - o.center).magnitude > Mathf.Max(c.width, c.height))) o = c;
            else if (!drawn) return Vector3.zero;
            Vector2 d = r.center - o.center;
            Vector2 want;
            if (Mathf.Abs(d.y) * o.width >= Mathf.Abs(d.x) * o.height)
                want = new Vector2(o.center.x, d.y < 0f ? o.yMin - TipGap - r.height * 0.5f : o.yMax + TipGap + r.height * 0.5f);
            else
                want = new Vector2(d.x < 0f ? o.xMin - TipGap - r.width * 0.5f : o.xMax + TipGap + r.width * 0.5f, o.center.y);
            Vector2 px = want - r.center;   // window pixels, y down
            float perPixel = 2f * camera.orthographicSize / camera.pixelHeight;
            Vector3 move = camera.transform.right * (px.x * perPixel) - camera.transform.up * (px.y * perPixel);
            tip.position += move;
            return move;
        }

        // The button whose Tooltip shows this tip (by `tooltipParent`), as Faded finds it.
        static Transform TipOwner(Transform tip)
        {
            Tooltip t = OwnerOf(tip);
            return t != null && t.transform != tip ? t.transform : null;
        }

        static readonly Dictionary<Transform, Tooltip> tipOwners = new Dictionary<Transform, Tooltip>();
        static float tipOwnersClearAt;

        /// <summary>
        /// The Tooltip that shows `tip` (its `tooltipParent`, or the tip itself, the block tips'
        /// holder). Usually on a parent of the tip; in a fold-out the tips are the panel's own
        /// children and their buttons siblings (free build, allow intersection, centre of forces),
        /// so each ancestor's subtree is searched, nearest first. Kept for 4 s.
        /// </summary>
        static Tooltip OwnerOf(Transform tip)
        {
            if (tip == null) return null;
            if (Time.unscaledTime > tipOwnersClearAt)
            {
                tipOwners.Clear();
                tipOwnersClearAt = Time.unscaledTime + 4f;
            }
            Tooltip owner;
            if (tipOwners.TryGetValue(tip, out owner) && (owner == null || owner.tooltipParent == tip || owner.transform == tip))
                return owner;
            owner = null;
            foreach (Tooltip t in tip.GetComponentsInParent<Tooltip>(true))
                if (t.tooltipParent == tip || t.transform == tip) owner = t;
            for (Transform a = tip.parent; owner == null && a != null && a.parent != null; a = a.parent)
                foreach (Tooltip t in a.GetComponentsInChildren<Tooltip>(true))
                    if (t.tooltipParent == tip) { owner = t; break; }
            if (owner == null) owner = tip.GetComponentInChildren<Tooltip>(true);
            tipOwners[tip] = owner;
            return owner;
        }

        // --- block tooltips, placed at draw time ------------------------------------------------

        readonly List<Transform> blockTips = new List<Transform>();
        /// <summary>The block bar's cards (`_PERSISTENT/BLOCKS/Tooltips (runtime)`), shown ones.</summary>
        public List<Transform> BlockTips { get { return blockTips; } }
        readonly List<Vector3> tipWasPos = new List<Vector3>();
        readonly List<Quaternion> tipWasRot = new List<Quaternion>();
        readonly List<Transform> placedTips = new List<Transform>();
        readonly List<Vector3> placedTipPos = new List<Vector3>();
        readonly List<Quaternion> placedTipRot = new List<Quaternion>();
        int placedTipsFrame = -1;
        bool skinMapped;
        Vector3 skinWasPos, skinNowPos;
        Quaternion skinWasRot, skinNowRot;
        Rect skinWasRect;

        /// <summary>
        /// A block's tooltip (`_PERSISTENT/BLOCKS/Tooltips (runtime)`, not under the HUD) is placed
        /// by the game late in the frame, and on its first frame not yet by its block. So it is
        /// placed here at draw time, from the block under the mouse: its arrow's tip on the block's
        /// top edge, upright, brought in front of the blocks' 3D models. A skin's tooltip (the game
        /// places it by the skin panel's own place) is carried along with the panel as drawn. The
        /// first render of a frame places it; later ones that frame reuse that place.
        /// </summary>
        void PlaceBlockTips(Camera camera)
        {
            tipWasPos.Clear();
            tipWasRot.Clear();
            foreach (Transform t in blockTips)
            {
                tipWasPos.Add(t != null ? t.position : Vector3.zero);
                tipWasRot.Add(t != null ? t.rotation : Quaternion.identity);
            }
            Vector2 mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            foreach (Transform tip in blockTips)
            {
                if (tip == null) continue;
                Renderer any = tip.GetComponentInChildren<Renderer>();
                if (any == null || (camera.cullingMask & (1 << any.gameObject.layer)) == 0) continue;
                // Placed once a frame; every later render that frame (the raised tip's own, at end
                // of frame) puts it in the same place. Placed afresh there, from the bar as it then
                // was, the card was drawn up and to the left of the rectangle measured for it, and
                // the tile cut its name off.
                int at = placedTips.IndexOf(tip);
                if (placedTipsFrame == Time.frameCount && at >= 0)
                {
                    tip.position = placedTipPos[at];
                    tip.rotation = placedTipRot[at];
                    continue;
                }
                Rect tr;
                if (!AnyRect(tip, out tr)) continue;
                Transform arrowT = tip.Find("Arrow");
                Rect ar;
                Vector2 arrow = arrowT != null && RendRect(arrowT.GetComponent<Renderer>(), out ar) ? new Vector2(ar.center.x, ar.yMax) : new Vector2(tr.center.x, tr.yMax);
                if (skinMapped && skinWasRect.Contains(arrow))
                {
                    Quaternion r = skinNowRot * Quaternion.Inverse(skinWasRot);
                    tip.position = skinNowPos + r * (tip.position - skinWasPos);
                    tip.rotation = r * tip.rotation;
                }
                else
                {
                    Moved block = BlockFor(tip, mouse);
                    Rect bc;
                    if (block == null || !ColliderLocal(block.T, out bc)) continue;
                    float depth = camera.WorldToScreenPoint(tip.position).z;
                    Vector3 topWorld = block.T.TransformPoint(new Vector3(bc.center.x, bc.yMax, 0f));
                    Vector3 topScreen = camera.WorldToScreenPoint(topWorld);
                    Vector3 pivot = camera.ScreenToWorldPoint(new Vector3(topScreen.x, topScreen.y, depth));
                    Vector3 arrowWorld = camera.ScreenToWorldPoint(new Vector3(arrow.x, Screen.height - arrow.y, depth));
                    // Upright, its arrow on the block's top edge: turned with the block on the arc,
                    // the card's rectangle on screen was half again as large as the card, and its
                    // name read at a slant.
                    tip.position += pivot - arrowWorld;
                }
                tip.position -= camera.transform.forward * Lift;
                if (placedTipsFrame != Time.frameCount)
                {
                    placedTipsFrame = Time.frameCount;
                    placedTips.Clear();
                    placedTipPos.Clear();
                    placedTipRot.Clear();
                }
                placedTips.Add(tip);
                placedTipPos.Add(tip.position);
                placedTipRot.Add(tip.rotation);
            }
        }

        // The block under the mouse; else the one the tooltip is named after.
        Moved BlockFor(Transform tip, Vector2 mouse)
        {
            Moved best = null;
            float bestD = float.MaxValue;
            foreach (Moved b in moved)
            {
                if (b.T == null || !b.Block || !b.T.gameObject.activeInHierarchy) continue;
                Rect br;
                if (!Measure(b.T, out br) || !br.Contains(mouse)) continue;
                float d = (br.center - mouse).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = b;
                }
            }
            if (best != null) return best;
            string want = Plain(tip.name.Replace("BlockTooltip - ", ""));
            foreach (Moved b in moved)
                if (b.T != null && b.Block && b.T.gameObject.activeInHierarchy && Plain(b.T.name) == want) return b;
            return null;
        }

        // A name without case, spaces or a " (1)" copy number.
        static string Plain(string name)
        {
            int paren = name.IndexOf('(');
            if (paren > 0) name = name.Substring(0, paren);
            return name.Replace(" ", "").ToLower();
        }

        // --- raised in VR -----------------------------------------------------------------------

        /// <summary>
        /// Something drawn a little in front of its menu in VR: the hovered button, and every
        /// popup or tip that is open. Keep: what it draws; Skip: inside Keep, raised on its own.
        /// VrRig draws each alone into its own picture and leaves it out of its menu's.
        /// </summary>
        public class Raised
        {
            public string Name, Parent, Kind = "";
            public int Lift;
            public Rect Rect;
            public Rect Content;     // what it draws, measured where it is drawn; Rect is rounded up (Settle)
            public Vector2 Shift;    // window pixels (y down) it is moved by for its own render: Besiege put it partly off screen
            public Vector2 Anchor = new Vector2(-1f, -1f);   // a popup: its tool's edge facing it, window pixels (y down); the plugin grows it from there
            public bool Backing;     // a tip whose text runs out of its own bubble: drawn on the mod's dark card (VrRig.Backed)
            public bool Linear;      // the value ruler (VrValueDrag): drawn over black, its brightness is its opacity
            public Rect TipBg;       // a tip's own background, where it is drawn: the card is fitted to it (VrRig.DrawBacking)
            // A panel of block skins: opaque all over but at its corners. Keyed black see-through as
            // popups are, a black skin (bottom left of Ballast's twelve) showed the world through it.
            public bool Solid;
            public bool Big;           // shown twice as large again by the plugin (flag 32): both skin lists
            public readonly List<Transform> Keep = new List<Transform>();
            public readonly List<Transform> Skip = new List<Transform>();
        }

        public readonly List<Raised> RaisedParts = new List<Raised>();
        readonly Dictionary<Transform, Rect> drawnRects = new Dictionary<Transform, Rect>();
        int drawnRectsFrame = -1;
        readonly Dictionary<string, int> raisedCount = new Dictionary<string, int>();

        void NoteDrawn(Transform t)
        {
            Rect r;
            if (t != null && ShownRect(t, out r)) drawnRects[t] = r;
        }

        // The renders that draw these are the drawn-apart ones (VrRig), each with every other
        // menu's and raised part's renderers off: a tip's own render showed only the info panel's
        // centre-of-mass toggle, and the panel was measured as that. The render showing most of
        // it counts.
        readonly Dictionary<Transform, int> drawnCounts = new Dictionary<Transform, int>();

        void NoteDrawnOnce(Transform t)
        {
            NoteDrawnOnce(t, false);
        }

        // `noTips`: a fold-out's own tips rise apart; counted in, the info panel was measured
        // half again as wide, off its button, with the button's own tip inside it.
        void NoteDrawnOnce(Transform t, bool noTips)
        {
            if (t == null) return;
            Rect r;
            int n = ShownCount(t, out r, noTips), was;
            if (n > 0 && (!drawnCounts.TryGetValue(t, out was) || n > was))
            {
                drawnRects[t] = r;
                drawnCounts[t] = n;
            }
        }

        static int ShownCount(Transform t, out Rect rect, bool noTips)
        {
            rect = new Rect();
            int n = 0;
            t.GetComponentsInChildren<Renderer>(false, scratchRenderers);
            foreach (Renderer r in scratchRenderers)
            {
                Rect d;
                if (!r.enabled || VrPanes.Transparent(r) || (noTips && InTooltip(r.transform, t)) || !RendRect(r, out d) || FarOff(d)) continue;
                rect = n > 0 ? Rect.MinMaxRect(Mathf.Min(rect.xMin, d.xMin), Mathf.Min(rect.yMin, d.yMin), Mathf.Max(rect.xMax, d.xMax), Mathf.Max(rect.yMax, d.yMax)) : d;
                n++;
            }
            return n;
        }

        // Where it is drawn: as measured at draw time for what is placed then, else now. The
        // interface is not drawn every frame: the last draw's, if a recent one (taken only from
        // this frame, the info panel was measured where the game parks its toggles, off to the
        // side, two frames in three).
        bool DrawnRect(Transform t, out Rect r)
        {
            if (Time.frameCount - drawnRectsFrame <= 4 && drawnRects.TryGetValue(t, out r)) return true;
            return ShownRect(t, out r);
        }

        // As AnyRect, counting only what draws: a tip fading out stays active, see-through.
        static bool ShownRect(Transform t, out Rect rect)
        {
            return ShownRect(t, out rect, false);
        }

        // Kept for the walks below, which run for many tips with every render: a fresh array each
        // time was garbage, and the collector stops the game.
        static readonly List<Renderer> scratchRenderers = new List<Renderer>();

        static bool ShownRect(Transform t, out Rect rect, bool noTips)
        {
            return ShownRect(t, out rect, noTips, true);
        }

        // noBlur: without blur quads ("BLUR"), which draw nothing in the picture. The Paint tool's
        // skin list has one 730 px tall where the list ends at 470, symmetry's options one 397 px
        // tall round a 260 px panel: measured in, the picture was half empty and the popup, grown
        // from its bottom edge, stood far above its tool.
        static bool ShownRect(Transform t, out Rect rect, bool noTips, bool noBlur)
        {
            rect = new Rect();
            bool any = false;
            t.GetComponentsInChildren<Renderer>(false, scratchRenderers);
            foreach (Renderer r in scratchRenderers)
            {
                Rect d;
                if (!r.enabled || VrPanes.Transparent(r) || (noTips && InTooltip(r.transform, t)) || (noBlur && VrName.Of(r).Contains("BLUR"))
                    || !RendRect(r, out d) || FarOff(d)) continue;
                rect = any ? Rect.MinMaxRect(Mathf.Min(rect.xMin, d.xMin), Mathf.Min(rect.yMin, d.yMin), Mathf.Max(rect.xMax, d.xMax), Mathf.Max(rect.yMax, d.yMax)) : d;
                any = true;
            }
            return any;
        }

        // Wholly more than a screen beyond its edge: a panel the game keeps parked (the skin
        // tool's closed list, 7000 px above). Measured in, the tool's little "selected skin" square
        // rose as a pane the screen's width, and stood far to the side of its tool.
        static bool FarOff(Rect d)
        {
            return d.yMax < -Screen.height || d.yMin > 2f * Screen.height || d.xMax < -Screen.width || d.xMin > 2f * Screen.width;
        }

        static System.Reflection.FieldInfo tipPercent;

        /// <summary>
        /// A tip Besiege has faded out: its `Tooltip` (on the button, pointing at the tip by
        /// `tooltipParent`, or on the tip itself, the block tips' holder) at alpha 0. The fade is
        /// `Tooltip.percent`, private, set with every step; the tip stays active.
        /// </summary>
        public static bool Faded(Transform tip)
        {
            if (tip == null) return true;
            Tooltip owner = OwnerOf(tip);
            if (owner == null) return false;
            if (tipPercent == null)
                tipPercent = typeof(Tooltip).GetField("percent", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (tipPercent == null) return false;
            return (float)tipPercent.GetValue(owner) < 0.02f;
        }

        static string MenuName(Transform t)
        {
            for (; t != null && t.parent != null; t = t.parent)
                if (t.parent.name == "HUD") return t.name;
            return "";
        }

        Raised AddRaised(string parent, int lift, string kind, Transform keep, Rect rect)
        {
            // Besiege fades a tip out and leaves it active: raised, it was an empty card that
            // stayed, and four of them crowded the window's packing.
            if (kind == "tip" && Faded(keep)) return null;
            int n;
            raisedCount.TryGetValue(parent + kind, out n);
            raisedCount[parent + kind] = n + 1;
            Raised r = new Raised();
            r.Name = "Up" + parent + "_" + kind + (n > 0 ? n.ToString() : "");
            r.Parent = parent;
            r.Lift = lift;
            r.Kind = kind;
            if (kind == "tip")
            {
                // Besiege puts the level editor's tips to the left of their button, and the window
                // is at the screen's left edge: "reset rotation" ran off it and was cut. A tip is
                // moved onto the screen for its own render (VrRig.RenderRaised).
                r.Shift = new Vector2(Mathf.Max(0f, -rect.xMin) - Mathf.Max(0f, rect.xMax - Screen.width),
                                      Mathf.Max(0f, -rect.yMin) - Mathf.Max(0f, rect.yMax - Screen.height));
                rect.position += r.Shift;
            }
            // Clipped to the window, like any menu (VrPanes.Add): the settings fold-out reached
            // 140 px above the top, never drawn, and its picture and the pointer's mapping onto
            // it disagreed by that much (the tip of the row below showed).
            r.Rect = Rect.MinMaxRect(Mathf.Max(0f, rect.xMin), Mathf.Max(0f, rect.yMin),
                                     Mathf.Min(Screen.width, rect.xMax), Mathf.Min(Screen.height, rect.yMax));
            r.Keep.Add(keep);
            r.Linear = keep != null && VrValueDrag.IsRuler(keep);
            if (kind == "tip" && !r.Linear)
            {
                r.Backing = Overflows(keep);
                // The card behind a tip that has a background of its own is that background's size:
                // padded round the whole tip, it showed in two shades beside the tip's arrow (the
                // skin pack window's "apply pack to machine").
                Rect bg;
                if (!r.Backing && TipBackground(keep, out bg))
                {
                    bg.position += r.Shift;
                    r.TipBg = bg;
                }
            }
            RaisedParts.Add(r);
            return r;
        }

        /// <summary>
        /// Anchors a popup (a tool's options, symmetry's, a fold-out panel) on its tool, and makes
        /// the tips of what is inside it its own. They rise on their own: drawn in its picture too,
        /// which is shown larger, allow intersection's tip showed twice, once cut by the panel's
        /// tile. And they go with it: the plugin shows the popup larger, grown from its tool, and
        /// moves a tip with the same anchor along. Most stand beside their toggle, outside the
        /// popup, and going by place they stayed at their size and off their toggle (centre of
        /// forces beside the keys). Tips raised already this frame (FindRaised raises tips first).
        /// </summary>
        void AdoptTips(Raised popup, Transform tool, Transform root, bool clear = false)
        {
            if (popup == null) return;
            AnchorAt(popup, tool, clear);
            foreach (Raised up in RaisedParts)
            {
                if (up.Kind != "tip" || up.Keep.Count == 0 || up.Keep[0] == null || !up.Keep[0].IsChildOf(root)) continue;
                popup.Skip.Add(up.Keep[0]);
                up.Anchor = popup.Anchor;
            }
        }

        /// <summary>
        /// Whether a tip's text runs out of its bubble (its renderers named ...BG): symmetry's
        /// pivot's two lines hang below its card, and raised over the sky they were hard to read.
        /// </summary>
        static bool TipBackground(Transform tip, out Rect bg)
        {
            bg = new Rect();
            bool any = false;
            Rect d;
            tip.GetComponentsInChildren<Renderer>(false, scratchRenderers);
            foreach (Renderer r in scratchRenderers)
            {
                if (!r.enabled || r.GetComponent<TextMesh>() != null || !VrName.Of(r).Contains("BG") || !RendRect(r, out d)) continue;
                bg = any ? Rect.MinMaxRect(Mathf.Min(bg.xMin, d.xMin), Mathf.Min(bg.yMin, d.yMin), Mathf.Max(bg.xMax, d.xMax), Mathf.Max(bg.yMax, d.yMax)) : d;
                any = true;
            }
            return any;
        }

        static bool Overflows(Transform tip)
        {
            Rect bg = new Rect(), text = new Rect(), d;
            bool anyBg = false, anyText = false;
            tip.GetComponentsInChildren<Renderer>(false, scratchRenderers);
            foreach (Renderer r in scratchRenderers)
            {
                if (!r.enabled || !RendRect(r, out d)) continue;
                if (r.GetComponent<TextMesh>() != null)
                {
                    text = anyText ? Rect.MinMaxRect(Mathf.Min(text.xMin, d.xMin), Mathf.Min(text.yMin, d.yMin), Mathf.Max(text.xMax, d.xMax), Mathf.Max(text.yMax, d.yMax)) : d;
                    anyText = true;
                }
                else if (VrName.Of(r).Contains("BG"))
                {
                    bg = anyBg ? Rect.MinMaxRect(Mathf.Min(bg.xMin, d.xMin), Mathf.Min(bg.yMin, d.yMin), Mathf.Max(bg.xMax, d.xMax), Mathf.Max(bg.yMax, d.yMax)) : d;
                    anyBg = true;
                }
            }
            const float slack = 4f;
            return anyBg && anyText && (text.xMin < bg.xMin - slack || text.yMin < bg.yMin - slack
                                        || text.xMax > bg.xMax + slack || text.yMax > bg.yMax + slack);
        }

        // The middle of the tool's edge that faces its popup: the plugin shows popups larger,
        // grown from there, so they stay on their tool. Grown from the popup's own bottom edge,
        // symmetry's stood off its tool (its rectangle takes in a square behind the tool).
        //
        // clear: a tool's options (translate, rotate, symmetry, the Paint tool's skin list) stand
        // wholly beyond the tool's edge, their near edge on it. The anchor is then the point that,
        // grown from by the plugin's popup scale, puts the popup's near edge on the tool's: the skin
        // list, drawn over its tool in the game, hid the Paint tool; the others stood off the tool by
        // their gap in the game grown 1.6 times, or overlapped it.
        const float PluginPopupScale = 1.6f;   // kPopupScale in xr_core.cpp
        void AnchorAt(Raised up, Transform tool, bool clear = false)
        {
            Rect b;
            if (up == null || tool == null || !ToolRect(tool, out b)) return;
            Vector2 d = up.Rect.center - b.center;
            float S = up.Big ? 2f * PluginPopupScale : PluginPopupScale;
            // A cleared popup stands above or below its tool, whichever way its middle lies: the skin
            // list's middle is more beside the Paint tool than above it, and grown from the tool's
            // side it still covered the tool.
            if (clear || Mathf.Abs(d.y) * b.width >= Mathf.Abs(d.x) * b.height)
            {
                float y = d.y < 0f ? b.yMin : b.yMax;
                if (clear && d.y < 0f) y = (S * up.Rect.yMax - b.yMin) / (S - 1f);
                else if (clear && d.y >= 0f) y = (S * up.Rect.yMin - b.yMax) / (S - 1f);
                up.Anchor = new Vector2(b.center.x, y);
            }
            else
                up.Anchor = new Vector2(d.x < 0f ? b.xMin : b.xMax, b.center.y);
        }

        // A tool's rectangle in the window: its click area, or for the selected block (whose
        // collider Besiege switched off) its icon.
        bool ToolRect(Transform tool, out Rect b)
        {
            if (VrPanes.ColliderRect(tool, out b)) return true;
            return Measure(tool, out b);
        }

        bool Open(Transform t, float minW, float minH, out Rect r)
        {
            return t != null && t.gameObject.activeInHierarchy && DrawnRect(t, out r) && r.width >= minW && r.height >= minH
                || Fail(out r);
        }

        // As Open, without the popup's tips, which rise apart (AdoptTips): measured in, set pivot's
        // tip, two lines running below the panel, grew symmetry's options while it showed, and the
        // plugin, which centres a popup across its tool, moved the panel and its buttons.
        bool OpenNoTips(Transform t, float minW, float minH, out Rect r)
        {
            return t != null && t.gameObject.activeInHierarchy && ShownRect(t, out r, true) && r.width >= minW && r.height >= minH
                || Fail(out r);
        }

        static bool Fail(out Rect r)
        {
            r = new Rect();
            return false;
        }

        /// <summary>
        /// What rises in VR this frame (VrRig calls this after the interface is drawn): every open
        /// popup and tip of the fanned bars, then the button under the mouse, if the mouse is not
        /// on one of those.
        /// </summary>
        /// <summary>
        /// In VR: the rectangles of the windows (VrPanes.IsWindow) shown this frame. The fanned
        /// bars lie under them in the window, so with the mouse on one the bars take no clicks
        /// and raise nothing. Empty on the monitor, where the bars are drawn over them.
        /// </summary>
        public readonly List<Rect> Windows = new List<Rect>();

        bool MouseOnWindow()
        {
            Vector2 mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            foreach (Rect w in Windows)
                if (w.Contains(mouse)) return true;
            return false;
        }

        public void FindRaised()
        {
            tipSeen.Clear();
            hoverBar = "";
            RaisedParts.Clear();
            raisedCount.Clear();
            if (!VrSettings.FanUi) return;
            TraceSkins();
            Rect r;
            GameObject settings = GameObject.Find("HUD/TopBar/Align (Top Right)/SettingsContainer/Settings (Fold Out)");
            Transform settingsT = settings != null ? settings.transform : null;
            foreach (Moved m in moved)
            {
                if (m.T == null || !m.T.gameObject.activeInHierarchy) continue;
                string menu = MenuName(m.T);
                if (menu.Length == 0) continue;
                tipList.Clear();
                Tooltips(m.T, tipList);
                // A button's own tip, under it, covered the top of its open panel (more, info)
                // and the toggle there: not raised while the panel is open.
                bool panelOpen = false;
                for (int ci27 = 0; ci27 < m.T.childCount && !panelOpen; ci27++)
                {
                    Transform f = m.T.GetChild(ci27);
                    panelOpen = IsFoldOut(f) && Open(f, m.W * 0.5f, m.H * 1.5f, out r);
                }
                foreach (Transform tip in tipList)
                    if (settingsT != null && tip.IsChildOf(settingsT)) continue;   // settings' own: below
                    else if (panelOpen && !InsideFoldOut(tip, m.T)) continue;
                    else
                    {
                        if (tipSeen.Add(tip) && Open(tip, 30f, 30f, out r)) AddRaised(menu, 3, "tip", tip, r);
                    }
                for (int ci19 = 0; ci19 < m.T.childCount; ci19++)
                {
                    Transform child = m.T.GetChild(ci19);
                    if (!child.gameObject.activeInHierarchy) continue;
                    // Symmetry's options (not while slid away) and a tool's options.
                    Transform cap = child.Find("BG Top");
                    Rect capRect, c;
                    if (cap != null && ColliderLocal(m.T, out c) && LocalRect(cap.GetComponent<Renderer>(), m.T, out capRect)
                        && capRect.center.y <= c.center.y + c.height * 0.03f && OpenNoTips(child, 30f, 30f, out r))
                        AdoptTips(AddRaised(menu, 2, "drop", child, HoldWhileDragged(child, r)), m.T, child, true);
                    if (child.name == "BG")
                        foreach (Transform options in child)
                        {
                            if (!options.name.StartsWith("Advanced")) continue;
                            // The Paint tool's skin list (a SkinPaintTool under its options): open
                            // or closed is its own `collapsed`, and it is measured as shown now,
                            // without its tips (a skin's name). Measured as drawn, a render with the
                            // other menus switched off found it closed, and only its selected-skin
                            // square rose; with the names in, it moved as the pointer crossed them.
                            SkinPaintTool paint = options.GetComponentInChildren<SkinPaintTool>();
                            bool ok;
                            if (paint != null)
                            {
                                // Placed with the fan only for the draw: measured now, it was cropped
                                // where the game keeps it, 500 px off what the window showed.
                                paintOptions = options;
                                paintList = paint;
                                r = paintDrawn;
                                bool drawn = Time.frameCount - paintDrawnFrame <= 4;
                                if (!drawn) drawn = ShownRect(options, out r, true, true);
                                if (Time.unscaledTime > nextPaintLog && System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_SKINS") != null)
                                {
                                    nextPaintLog = Time.unscaledTime + 2f;
                                    Rect tool;
                                    VrPanes.ColliderRect(m.T, out tool);
                                    System.Reflection.FieldInfo pageF = typeof(SkinPaintTool).GetField("currentPage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                                    string along = "";
                                    Camera hcam = VrPanes.CameraFor(options.gameObject.layer);
                                    if (hcam != null)
                                        foreach (RaycastHit h in Physics.RaycastAll(hcam.ScreenPointToRay(Input.mousePosition), 100000f, 1 << options.gameObject.layer))
                                            along += " " + VrCommands.PathOf(h.collider.transform).Replace("HUD/TopBar/Mover/Align (Middle)/Buttons/5th slot/Paint Tool/", "") + "@" + h.distance.ToString("F2");
                                    VrLog.Info("skins list: page " + (pageF != null ? pageF.GetValue(paint) : "?") + ", mouse hits" + VrRig.MouseEventHits() + ", along the ray:" + along);
                                    VrLog.Info("skins list: " + (drawn ? "drawn " : "") + r + ", noted " + (Time.frameCount - paintDrawnFrame) + " frames ago, layer " + options.gameObject.layer + ", tool " + tool);
                                    Camera pc = VrPanes.CameraFor(options.gameObject.layer);
                                    Component[] tops = { paint.prevPageButton, paint.nextPageButton, paint.sortButton, paint.machineSkinsButton, paint.searchField };
                                    for (int k = 0; pc != null && k < tops.Length; k++)
                                    {
                                        if (tops[k] == null) continue;
                                        Collider col = tops[k].GetComponentInChildren<Collider>();
                                        Renderer rr = tops[k].GetComponentInChildren<Renderer>();
                                        Rect drawnAt;
                                        Vector3 sc = col != null ? pc.WorldToScreenPoint(col.bounds.center) : Vector3.zero;
                                        VrLog.Info("skins list: top " + VrCommands.PathOf(tops[k].transform) + " active " + tops[k].gameObject.activeInHierarchy
                                                   + (col != null ? " collider " + col.GetType().Name + " at " + sc.x + "," + (Screen.height - sc.y) + " enabled " + col.enabled + " layer " + col.gameObject.layer : " no collider")
                                                   + (rr != null && RendRect(rr, out drawnAt) ? " drawn at " + drawnAt : ""));
                                    }
                                    if (pc != null && paint.icons != null)
                                        for (int k = 0; k < paint.icons.Count; k += 4)
                                        {
                                            Component ic = paint.icons[k] as Component;
                                            Collider col = ic != null ? ic.GetComponentInChildren<Collider>() : null;
                                            if (col == null) continue;
                                            Vector3 sc = pc.WorldToScreenPoint(col.bounds.center);
                                            Rect drawnAt;
                                            Renderer icr = ic.GetComponentInChildren<Renderer>();
                                            string seen = icr != null && RendRect(icr, out drawnAt) ? " drawn at " + drawnAt.center : "";
                                            VrLog.Info("skins list: icon " + k + " collider at " + sc.x + "," + (Screen.height - sc.y) + seen + " enabled " + col.enabled
                                                       + " over " + paint.MouseOver() + ", mouse " + Input.mousePosition.x + "," + (Screen.height - Input.mousePosition.y)
                                                       + ", collapsed " + paint.collapsed + ", skin " + (SkinPaintTool.Skin != null ? SkinPaintTool.Skin.path : "none"));
                                        }
                                }
                                // Closed, it is the selected skin's square alone, which opens the list
                                // when clicked: raised only while open, it never showed in the
                                // headset, and the list could not be opened.
                                ok = drawn && r.width >= 30f && r.height >= 30f;
                            }
                            else ok = Open(options, 30f, 30f, out r);
                            Raised dropped = ok ? AddRaised(menu, 2, "drop", options, HoldWhileDragged(options, r)) : null;
                            // The skin list, open, twice as large again (flag 32): its skins and
                            // page buttons were small to aim at. Set before its anchor is worked out.
                            if (dropped != null && paint != null && !paint.collapsed) dropped.Big = true;
                            if (dropped != null) AdoptTips(dropped, m.T, options, true);
                            // The skin list on the dark card: its empty slots draw their block shapes
                            // in black, and a popup is see-through where it is black (key 5), so the
                            // world showed through as holes in the list.
                            if (dropped != null && paint != null && !paint.collapsed)
                            {
                                dropped.Backing = true;
                                dropped.Solid = true;
                            }
                            if (paint != null && dropped != null && Time.unscaledTime > nextAnchorLog
                                && System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_SKINS") != null)
                            {
                                nextAnchorLog = Time.unscaledTime + 2f;
                                VrLog.Info("skins list raised " + dropped.Rect + " anchored at " + dropped.Anchor);
                            }
                        }
                    // A fold-out open below its button (more, info). Its tips rise on their own:
                    // drawn in its picture too, which is shown larger, allow intersection's tip
                    // showed twice, once cut by the panel's tile.
                    if (IsFoldOut(child) && Open(child, m.W * 0.5f, m.H * 1.5f, out r))
                        AdoptTips(AddRaised(menu, 2, "fold", child, HoldWhileDragged(child, r)), m.T, child);
                }
            }
            // Settings' panel, a window of its own in VR: in front of the player, not on the bar.
            // Measured without its tips, which rise from it on their own: a tip showing grew the
            // panel, and the window jumped about as the pointer went over its buttons.
            if (settingsT != null && settings.activeInHierarchy && ShownRect(settingsT, out r, true)
                && r.width >= 100f && r.height >= 300f)
            {
                Raised own = AddRaised("", 0, "", settingsT, r);
                own.Name = "Settings";
                settingsShown = settingsT;
                settingsShownRect = r;
                settingsShownFrame = Time.frameCount;
                tipList.Clear();
                Tooltips(settingsT, tipList);
                foreach (Transform tip in tipList)
                {
                    own.Skip.Add(tip);
                    if (Open(tip, 30f, 30f, out r)) AddRaised("Settings", 3, "tip", tip, r);
                }
            }
            // The other menus' tips (the level editor's list): each a window of its own, in front.
            for (int i = 0; i < hoverMenus.Count; i++)
            {
                // The destroy question's lines are named TooltipText: its text, not tips.
                if (hoverMenus[i] == null || hoverMenuNames[i] == "DestroyConfirm") continue;
                tipList.Clear();
                Tooltips(hoverMenus[i], tipList);
                foreach (Transform tip in tipList)
                {
                    if (tipSeen.Add(tip) && Open(tip, 30f, 30f, out r)) AddRaised(hoverMenuNames[i], 3, "tip", tip, r);
                }
            }
            foreach (Transform t in blockTips)
            {
                if (Open(t, 30f, 30f, out r)) AddRaised("BottomBar", 3, "tip", t, r);
            }
            // As last placed: the interface is not drawn every frame (only when it changes), and
            // asking for this frame's placement raised the open panel only now and then.
            if (skinHolder != null && skinOpen && Time.frameCount - skinOpenFrame < 120)
            {
                Raised skins = AddRaised("BottomBar", 2, "skins", skinHolder, skinRect);
                skins.Solid = true;
                // Twice as large again, as the Paint tool's list: at 1.6 its skins were small to aim at.
                skins.Big = true;
                // Wholly above its block, tab and all: grown from the block's top edge, the tab and
                // the room below it (40 pixels, 128 grown) lay over the block's icon in the headset,
                // which then could hardly be clicked again to close the list.
                AnchorAt(skins, skinSel != null ? skinSel.T : null, true);
                // Its tips (a skin's name) rise in front of it, a little nearer, and the panel
                // keeps its size and place.
                tipList.Clear();
                Tooltips(skinHolder, tipList);
                foreach (Transform tip in tipList)
                {
                    skins.Skip.Add(tip);
                    // With the picker's anchor: the plugin shows the picker 3.2 times its size,
                    // grown from its block, and a tip raised by its own place stood off its skin.
                    Raised up = tipSeen.Add(tip) && Open(tip, 30f, 30f, out r) ? AddRaised("BottomBar", 3, "tip", tip, r) : null;
                    if (up != null) up.Anchor = skins.Anchor;
                }
            }

            Vector2 mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            bool onPopup = false;
            foreach (Raised up in RaisedParts)
                if (up.Lift > 0 && up.Kind != "tip" && up.Rect.Contains(mouse))
                {
                    onPopup = true;
                    if (TraceNow())
                        VrLog.Info("hover: on raised " + up.Name + " " + up.Kind + " " + (up.Keep.Count > 0 && up.Keep[0] != null ? VrCommands.PathOf(up.Keep[0]) : "?") + " " + up.Rect);
                }
            if (!onPopup)
            {
                int before = RaisedParts.Count;
                if (!MouseOnWindow()) FindHover(mouse);
                if (RaisedParts.Count == before) FindMenuHover(mouse);
            }
            // Besiege parks some tips far off the screen rather than hiding them (one at
            // y = -3918): listed, each took room in the window's packing and moved the rest.
            Rect screen = new Rect(0f, 0f, Screen.width, Screen.height);
            for (int i = RaisedParts.Count - 1; i >= 0; i--)
                if (RaisedParts[i].Lift > 0 && !RaisedParts[i].Rect.Overlaps(screen)) RaisedParts.RemoveAt(i);
            Settle();
        }

        // The fanned bar whose button the mouse is on this frame ("" when none). The bars overlap
        // on screen (the top bar's cog over the block bar's boulder): Unity picks the collider
        // nearer its camera, which was the other bar's, so a click on the raised cog pressed a block.
        string hoverBar = "";

        void FindHover(Vector2 mouse)
        {
            Moved hover = null;
            float best = float.MaxValue;
            foreach (Moved m in moved)
            {
                Rect br;
                if (m.T == null || !m.T.gameObject.activeInHierarchy || !Measure(m.T, out br) || !br.Contains(mouse)) continue;
                float d = (br.center - mouse).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    hover = m;
                }
            }
            if (hover == null) return;
            string hm = MenuName(hover.T);
            if (hm.Length == 0) return;
            hoverBar = hm;
            RaiseHover(hover.T, hm);
        }

        // The other menus VrRig found this frame (not the fanned bars): their roots, pane names and
        // rectangles. The button under the mouse in the smallest one containing it rises as on the bars.
        readonly List<Transform> hoverMenus = new List<Transform>();
        readonly List<string> hoverMenuNames = new List<string>();
        readonly List<Rect> hoverMenuRects = new List<Rect>();
        readonly List<Transform> hoverButtons = new List<Transform>();
        Transform scannedMenu;
        float rescanAt;

        public void ClearHoverMenus()
        {
            hoverMenus.Clear();
            hoverMenuNames.Clear();
            hoverMenuRects.Clear();
        }

        public void AddHoverMenu(Transform root, string name, Rect rect)
        {
            hoverMenus.Add(root);
            hoverMenuNames.Add(name);
            hoverMenuRects.Add(rect);
        }

        void FindMenuHover(Vector2 mouse)
        {
            int menu = -1;
            for (int i = 0; i < hoverMenus.Count; i++)
                if (hoverMenus[i] != null && hoverMenuRects[i].Contains(mouse)
                    && (menu < 0 || Area(hoverMenuRects[i]) < Area(hoverMenuRects[menu])))
                    menu = i;
            // Windows floated flat in front (the mod list, options, the Home menu) show Besiege's own
            // hover where it is: raised, the mod list's close button drew as a broken square, and
            // its rows' buttons and scrollbar went wrong the same way.
            if (TraceNow() && menu < 0)
                VrLog.Info("hover: no menu under " + mouse + " among " + hoverMenus.Count);
            if (menu < 0 || FlatWindow(hoverMenuNames[menu]) || TipsOnly(hoverMenuNames[menu])) return;
            // Its buttons found again twice a second, or when the mouse moves to another menu.
            if (hoverMenus[menu] != scannedMenu || Time.unscaledTime >= rescanAt)
            {
                scannedMenu = hoverMenus[menu];
                rescanAt = Time.unscaledTime + 0.5f;
                hoverButtons.Clear();
                AllButtons(scannedMenu, hoverButtons);
            }
            Transform hover = null;
            Rect mr = hoverMenuRects[menu];
            float best = float.MaxValue;
            foreach (Transform b in hoverButtons)
            {
                Rect br;
                // A collider over most of the menu both ways is a click-catcher, not a button. By area
                // alone (a quarter of the menu), the title's ACHIEVEMENTS, a wide word in a one-row
                // menu, was taken for one and never rose on its card.
                if (b == null || !b.gameObject.activeInHierarchy || !VrPanes.ColliderRect(b, out br) || !br.Contains(mouse) || Area(br) >= best) continue;
                if (br.width > mr.width * 0.6f && br.height > mr.height * 0.6f && Area(br) > Area(mr) * 0.25f) continue;
                best = Area(br);
                hover = b;
            }
            if (hover != null) RaiseHover(hover, hoverMenuNames[menu]);
            if (TraceNow())
                VrLog.Info("hover: menu " + hoverMenuNames[menu] + " " + mr + " of " + hoverButtons.Count + " buttons: " +
                           (hover != null ? VrCommands.PathOf(hover) : "none") + ", raised " + RaisedParts.Count);
        }

        // Menus whose tips rise but not the button under the mouse: the win panel's buttons grow in
        // place (VrPanes.TuckButtons), and its challenge icons' tips (No damage, Vanilla) rise in
        // front of it instead of growing the panel.
        // BESIEGEVR_TRACE_HOVER: at most one hover trace line of each kind a second.
        static float traceAt;
        static int traceFrame;
        static readonly bool traceHover = System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_HOVER") != null;
        static bool TraceNow()
        {
            if (!traceHover) return false;
            if (Time.frameCount == traceFrame) return true;
            if (Time.unscaledTime < traceAt) return false;
            traceAt = Time.unscaledTime + 1f;
            traceFrame = Time.frameCount;
            return true;
        }

        static bool TipsOnly(string name)
        {
            return name == VrPanes.WinPane;
        }

        static bool FlatWindow(string name)
        {
            return name == "Mod List" || name == "Mod_List" || name == "OptionsMenu" || name == "Title_OptionsMenu" ||
                   name == "RETURN TO MENU" || name == "RETURN_TO_MENU";
        }

        static float Area(Rect r)
        {
            return r.width * r.height;
        }

        void RaiseHover(Transform button, string hm)
        {
            // The whole button rises, its tile with it; whatever rises on its own stays out.
            Raised h = AddRaised(hm, 1, "hover", button, new Rect());
            foreach (Raised up in RaisedParts)
                if (up != h)
                    foreach (Transform k in up.Keep)
                    {
                        if (k.IsChildOf(button)) h.Skip.Add(k);
                    }
            bool any = false;
            Rect icon = new Rect();
            foreach (Renderer rend in button.GetComponentsInChildren<Renderer>(false))
            {
                Rect d;
                bool skipped = false;
                foreach (Transform s in h.Skip)
                {
                    if (rend.transform.IsChildOf(s)) skipped = true;
                }
                if (skipped || !rend.enabled || VrPanes.Transparent(rend) || !RendRect(rend, out d)) continue;
                // Drawn through a stencil mask (the block mapper's toggles, copy and paste in a level
                // object's mapper, `Custom/Stencil/*`): raised alone, without the mask, it drew
                // nothing and rose as an empty dark card. Besiege's own hover shows in the menu.
                if (rend.sharedMaterial != null && VrName.Of(rend.sharedMaterial.shader).Contains("Stencil"))
                {
                    RaisedParts.Remove(h);
                    return;
                }
                icon = any ? Rect.MinMaxRect(Mathf.Min(icon.xMin, d.xMin), Mathf.Min(icon.yMin, d.yMin), Mathf.Max(icon.xMax, d.xMax), Mathf.Max(icon.yMax, d.yMax)) : d;
                any = true;
            }
            if (!any)
            {
                RaisedParts.Remove(h);
                return;
            }
            // A button turned only while drawn (info, more) is measured upright here: its turned
            // tile's corners were cut off the raised picture. Its rectangle turned both ways about
            // the turn's pivot covers it.
            foreach (Moved m in moved)
            {
                Rect pr;
                if (m.T == null || !m.TurnAtDraw || !(button == m.T || button.IsChildOf(m.T))) continue;
                if (!VrPanes.ColliderRect(button, out pr)) pr = icon;
                Rect both = icon;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Quaternion q = Quaternion.Euler(0f, 0f, sign * m.Angle);
                    for (int i = 0; i < 4; i++)
                    {
                        Vector2 c = new Vector2((i & 1) == 0 ? icon.xMin : icon.xMax, (i & 2) == 0 ? icon.yMin : icon.yMax);
                        Vector2 p = pr.center + (Vector2)(q * (c - pr.center));
                        both = Rect.MinMaxRect(Mathf.Min(both.xMin, p.x), Mathf.Min(both.yMin, p.y), Mathf.Max(both.xMax, p.x), Mathf.Max(both.yMax, p.y));
                    }
                }
                icon = both;
                break;
            }
            h.Rect = icon;
        }

        // Each raised part's tile keeps one size (64-pixel steps, about its centre), and a part
        // gone stays listed, empty, for a second: the window's packing then stays as it is while
        // the pointer moves from button to button. (With the separate helper a new packing held
        // the menus back until the window showed it; the plugin takes each frame's packing with
        // the frame, but fewer repacks still mean fewer swapchain resizes.)
        const float StickySeconds = 1f;
        readonly Dictionary<string, Raised> lastRaised = new Dictionary<string, Raised>();
        readonly Dictionary<string, float> lastRaisedAt = new Dictionary<string, float>();
        readonly List<string> lastRaisedNames = new List<string>();

        readonly Dictionary<string, float> shrinkSince = new Dictionary<string, float>();

        void Settle()
        {
            float now = Time.unscaledTime;
            foreach (Raised up in RaisedParts)
            {
                up.Content = up.Rect;
                if (up.Lift == 3)
                {
                    // A tip keeps exactly what it draws, to whole pixels. Rounded up to 64 and never
                    // smaller for a second, a short block name after a long one stood in the long
                    // one's tile, a wide empty margin round the card in the headset.
                    up.Rect = Rect.MinMaxRect(Mathf.Floor(up.Rect.xMin), Mathf.Floor(up.Rect.yMin),
                                              Mathf.Ceil(up.Rect.xMax), Mathf.Ceil(up.Rect.yMax));
                }
                else if (up.Lift > 0)
                {
                    float w = Mathf.Ceil(up.Rect.width / 64f) * 64f, h = Mathf.Ceil(up.Rect.height / 64f) * 64f;
                    Raised was;
                    // Never smaller than it was a moment ago: no new packing for a smaller tip. But
                    // smaller once a second has passed: a panel is measured where the game opens it
                    // on its first frame (the info panel joined with its toggles far to the side,
                    // 700 px wide), and that tile stayed as long as the panel was open.
                    float since;
                    if (lastRaised.TryGetValue(up.Name, out was) && (w < was.Rect.width || h < was.Rect.height))
                    {
                        if (!shrinkSince.TryGetValue(up.Name, out since)) shrinkSince[up.Name] = since = now;
                        if (now - since < 1f)
                        {
                            w = Mathf.Max(w, was.Rect.width);
                            h = Mathf.Max(h, was.Rect.height);
                        }
                        else shrinkSince.Remove(up.Name);
                    }
                    else shrinkSince.Remove(up.Name);
                    up.Rect = new Rect(up.Rect.center.x - w * 0.5f, up.Rect.center.y - h * 0.5f, w, h);
                    // Kept on the screen, where alone it is drawn.
                    if (w <= Screen.width) up.Rect.x = Mathf.Clamp(up.Rect.x, 0f, Screen.width - w);
                    if (h <= Screen.height) up.Rect.y = Mathf.Clamp(up.Rect.y, 0f, Screen.height - h);
                }
                if (!lastRaised.ContainsKey(up.Name)) lastRaisedNames.Add(up.Name);
                lastRaised[up.Name] = up;
                lastRaisedAt[up.Name] = now;
            }
            for (int i = lastRaisedNames.Count - 1; i >= 0; i--)
            {
                string name = lastRaisedNames[i];
                bool shown = false;
                foreach (Raised up in RaisedParts)
                    if (up.Name == name) shown = true;
                if (shown) continue;
                if (now - lastRaisedAt[name] > StickySeconds || lastRaised[name].Lift == 0)
                {
                    lastRaised.Remove(name);
                    lastRaisedAt.Remove(name);
                    lastRaisedNames.RemoveAt(i);
                    continue;
                }
                Raised was = lastRaised[name];
                Raised empty = new Raised();
                empty.Name = was.Name;
                empty.Parent = was.Parent;
                empty.Lift = was.Lift;
                empty.Kind = was.Kind;
                empty.Rect = was.Rect;
                RaisedParts.Add(empty);
            }
        }

        // --- what was found, once per change ---------------------------------------------------

        void LogOnce(string menu, List<Transform> buttons)
        {
            int last;
            if (logged.TryGetValue(menu, out last) && last == buttons.Count) return;
            logged[menu] = buttons.Count;
            string list = "";
            foreach (Transform b in buttons)
            {
                Moved m;
                movedBy.TryGetValue(b, out m);
                list += " " + b.name + "[" + TypeOf(b).Replace("UnityEngine.", "") + (m != null ? " " + (int)m.W + "x" + (int)m.H : "") + " in " + (b.parent != null ? b.parent.name : "") + "]";
            }
            VrLog.Info("fan " + menu + ": " + buttons.Count + " buttons:" + list);
        }

        static Transform Find(Transform t, string name)
        {
            if (VrName.Of(t) == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform f = Find(t.GetChild(i), name);
                if (f != null) return f;
            }
            return null;
        }

        // Found objects kept by name under a menu: the block bar holds every block, and walking it
        // twice a frame for the search field and the skin picker cost most of a millisecond. A
        // found one is kept while it lives under that menu; nothing found is looked for again
        // after a quarter of a second.
        class Kept
        {
            public Transform Menu, Found;
            public float RetryAt;
            public bool Had;
        }
        readonly Dictionary<string, Kept> kept = new Dictionary<string, Kept>();

        Transform FindKept(Transform menu, string name)
        {
            Kept k;
            if (!kept.TryGetValue(name, out k))
            {
                k = new Kept();
                kept[name] = k;
            }
            if (k.Menu == menu && k.Found != null && k.Found.IsChildOf(menu)) return k.Found;
            float now = Time.unscaledTime;
            // Gone (destroyed, or moved out): looked for again at once, it may have been remade.
            if (k.Menu == menu && !k.Had && now < k.RetryAt) return null;
            k.Menu = menu;
            k.Found = Find(menu, name);
            k.Had = k.Found != null;
            k.RetryAt = now + 0.25f;
            return k.Found;
        }
    }
}
