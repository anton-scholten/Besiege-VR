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
        static readonly string[] TitleHudSkip = { "TOOLTIPS", "FADE" };

        // Menus that are scene roots of their own, outside HUD and HUD Cam: the options window
        // (MainOptionsMenu, the title's OPTIONS and the cog in levels) and the title's mod list
        // (ModListUI). Both are mesh UI drawn by an interface camera, behind full-screen backdrops.
        static readonly string[] RootMenus = { "OptionsMenu", "Mod List" };
        static readonly GameObject[] rootMenus = new GameObject[RootMenus.Length];
        static float nextRootScan;

        // A renderer covering this share of the window is a backdrop (a blur, a click-catcher),
        // not the menu: left out of the menu's rectangle.
        const float BackdropShare = 0.8f;

        /// <param name="titleHud">Title mode: the title's logo and buttons (children of the "HUD
        /// Cam" object) are menus too.</param>
        public static List<VrPane> Detect(Rect clip, bool gameView, bool titleHud)
        {
            panes.Clear();
            names.Clear();
            if (gameView) Add("GameView", clip, clip);

            GameObject hud = GameObject.Find("HUD");
            // The block mapper's window is measured on its own (MapperRect); its HUD child, measured
            // whole, came out as a second, half-screen pane beside it.
            Transform mapperRoot = MapperRoot(hud);
            if (hud != null)
            {
                foreach (Transform child in hud.transform)
                {
                    if (!child.gameObject.activeInHierarchy || child == mapperRoot) continue;
                    if (VrSettings.Buttons && !(VrSettings.FanUi && IsFanMenu(child.name)) && IsButtonMenu(child.name))
                    {
                        AddButtons(child, clip);
                        continue;
                    }
                    Rect r;
                    if (VrSettings.FanUi && IsFanMenu(child.name) && VrFanUi.FanRects.TryGetValue(child.name, out r))
                        Add(child.name, r, clip, child);
                    else if (MeshRect(child, clip, out r)) Add(child.name, r, clip, child);
                }
            }

            if (titleHud)
            {
                GameObject title = GameObject.Find(TitleHudRoot);
                if (title != null)
                {
                    foreach (Transform child in title.transform)
                    {
                        if (System.Array.IndexOf(TitleHudSkip, child.name) >= 0) continue;
                        Rect r;
                        if (!child.gameObject.activeInHierarchy || !MeshRect(child, clip, out r)) continue;
                        // The logo and the corner buttons float with nothing behind them: the
                        // black they are drawn over is see-through, softly at the text's edges.
                        VrPane t = Add("Title_" + child.name, r, clip, child);
                        if (t != null) t.SeeThrough = t.SoftKey = true;
                    }
                }
            }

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
                if (g != null && g.activeInHierarchy && MeshRect(g.transform, clip, out r)) Add(RootMenus[i], r, clip, g.transform);
            }

            Rect mapper;
            if (MapperRect(out mapper)) Add("BlockMapper", mapper, clip, mapperRoot);

            if (Time.unscaledTime >= nextCanvasScan)
            {
                nextCanvasScan = Time.unscaledTime + 0.5f;
                canvases = Object.FindObjectsOfType<Canvas>();
            }
            foreach (Canvas canvas in canvases)
            {
                if (canvas == null || !canvas.isRootCanvas || !canvas.enabled || !canvas.gameObject.activeInHierarchy) continue;
                foreach (Transform child in canvas.transform)
                {
                    Rect r;
                    if (child.gameObject.activeInHierarchy && UiRect(canvas, child, clip, out r))
                        Add(canvas.name + "_" + child.name, r, clip);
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
            for (; t != null && t != root; t = t.parent)
                if (t.name.Contains("Tooltip") && t.GetComponent<Collider>() == null) return true;   // not "TooltipButton"
            return false;
        }

        public static bool MeshRect(Transform root, Rect clip, out Rect rect)
        {
            // Only what was drawn last frame: the HUD keeps whole off-screen strips (the
            // block bar's every block, ZONE COMPLETE's banner) that would stretch a
            // menu across the screen and beyond.
            Bounds2 box = new Bounds2();
            float backdrop = clip.width * clip.height * BackdropShare;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
            {
                // Not Renderer.isVisible: the interface renders only into a texture, every other
                // frame, so it is "not visible" half the time. Off-screen parts are clipped instead.
                // A tip is not the menu: it rises in front of it on its own (VrFanUi.FindRaised).
                // Counted in, the level editor's list grew sideways whenever a tip showed.
                if (!r.enabled || Transparent(r) || InTooltip(r.transform, root)) continue;
                Bounds2 one = new Bounds2();
                AddRenderer(r, ref one);
                if (one.Area(clip) >= backdrop) continue;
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
            return name == "RETURN_TO_MENU" || name == "OptionsMenu" || name == "Mod List" ||
                   name.StartsWith("BlockMapper") || name == "KeyMapper" || name == "Snap_left" || name == "Settings" ||
                   name == "JournalCanvas_Achievement_UI_List";   // the title's achievements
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
            foreach (Transform child in t)
            {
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
            foreach (Transform child in t)
            {
                if (!child.gameObject.activeSelf) continue;
                c = child.GetComponent<Collider>();
                if (c != null && c.enabled) return c;
            }
            return null;
        }

        public static bool IsButton(Transform t)
        {
            if (ButtonCollider(t) == null) return false;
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
            if (m.HasProperty("_Color") && m.color.a < 0.02f) return true;
            if (m.HasProperty("_TintColor") && m.GetColor("_TintColor").a < 0.02f) return true;
            return false;
        }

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
                if (!g.enabled || g.color.a < 0.02f || FadedOut(g)) continue;
                g.rectTransform.GetWorldCorners(corners);
                // A backdrop over most of the screen (the achievements list's blue) is no part of
                // the window: with it, the window measured as the screen and was dropped.
                Bounds2 one = new Bounds2();
                for (int i = 0; i < 4; i++) one.Add(RectTransformUtility.WorldToScreenPoint(camera, corners[i]));
                Rect gr;
                if (one.ToRect(out gr) && gr.width * gr.height > 0.6f * clip.width * clip.height) continue;
                for (int i = 0; i < 4; i++) box.Add(RectTransformUtility.WorldToScreenPoint(camera, corners[i]));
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

        static VrPane Add(string name, Rect r, Rect clip, Transform root = null)
        {
            float xMin = Mathf.Max(r.xMin, clip.xMin), yMin = Mathf.Max(r.yMin, clip.yMin);
            float xMax = Mathf.Min(r.xMax, clip.xMax), yMax = Mathf.Min(r.yMax, clip.yMax);
            if (xMax - xMin < MinSize || yMax - yMin < MinSize) return null;
            // Whole-screen "menus" are overlays Besiege keeps shown but invisible (ZONE COMPLETE);
            // one would shrink every real menu to fit it in.
            if (name != "GameView" && (xMax - xMin) * (yMax - yMin) >= clip.width * clip.height * 0.9f) return null;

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
}
