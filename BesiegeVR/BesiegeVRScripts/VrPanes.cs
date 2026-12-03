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
        public Transform Root;   // a Besiege mesh menu: its hierarchy, drawn on its own (VrRig.RenderUi)
    }

    /// <summary>
    /// Finds Besiege's menus inside the panel, each a window rectangle the helper crops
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
            if (hud != null)
            {
                foreach (Transform child in hud.transform)
                {
                    Rect r;
                    if (child.gameObject.activeInHierarchy && MeshRect(child, clip, out r)) Add(child.name, r, clip, child);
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
                        if (child.gameObject.activeInHierarchy && MeshRect(child, clip, out r)) Add("Title_" + child.name, r, clip, child);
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
            if (MapperRect(out mapper)) Add("BlockMapper", mapper, clip);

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
                    if (child.gameObject.activeInHierarchy && UiRect(canvas, child, out r))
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
                if (!r.enabled || Transparent(r)) continue;
                Bounds2 one = new Bounds2();
                AddRenderer(r, ref one);
                if (one.Area(clip) >= backdrop) continue;
                box.Merge(one);
            }
            return box.ToRect(out rect);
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
        static bool Transparent(Renderer r)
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

        static bool UiRect(Canvas canvas, Transform root, out Rect rect)
        {
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Bounds2 box = new Bounds2();
            foreach (Graphic g in root.GetComponentsInChildren<Graphic>(false))
            {
                if (!g.enabled || g.color.a < 0.02f || FadedOut(g)) continue;
                g.rectTransform.GetWorldCorners(corners);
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
        static Camera CameraFor(int layer)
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

        static void Add(string name, Rect r, Rect clip, Transform root = null)
        {
            float xMin = Mathf.Max(r.xMin, clip.xMin), yMin = Mathf.Max(r.yMin, clip.yMin);
            float xMax = Mathf.Min(r.xMax, clip.xMax), yMax = Mathf.Min(r.yMax, clip.yMax);
            if (xMax - xMin < MinSize || yMax - yMin < MinSize) return;
            // Whole-screen "menus" are overlays Besiege keeps shown but invisible (ZONE COMPLETE);
            // one would shrink every real menu to fit it in.
            if (name != "GameView" && (xMax - xMin) * (yMax - yMin) >= clip.width * clip.height * 0.9f) return;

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
        }

        static string Sanitize(string name)
        {
            StringBuilder sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
                sb.Append(ok ? c : '_');
                if (sb.Length >= 40) break;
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
