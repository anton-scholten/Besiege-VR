using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// A button in Besiege's own mesh interface: Unity's mouse events (as the title's buttons
    /// take them), Besiege's ScaleOnMouseOver copied from "BY SPIDERLING" for the hover, and
    /// either a URL to open or a flag for whoever polls it.
    /// </summary>
    public class VrMeshButton : MonoBehaviour
    {
        public string Url = "";
        public bool Clicked;

        // A text button's colours (the update window's): `Rest`, and `Hover` while the mouse is on it.
        public TextMesh Tint;
        public Color Rest = Color.white, Hover = new Color(0.86f, 0.16f, 0.27f, 1f);   // Besiege's red

        void OnMouseEnter()
        {
            if (Tint != null) Tint.color = Hover;
        }

        void OnMouseExit()
        {
            if (Tint != null) Tint.color = Rest;
        }

        void OnDisable()
        {
            if (Tint != null) Tint.color = Rest;
        }

        void OnMouseUpAsButton()
        {
            Clicked = true;
            if (Url.Length > 0) Application.OpenURL(Url);
        }

        /// <summary>
        /// Makes `go` a button: a box collider round what it draws, and the hover of `style` (a
        /// ScaleOnMouseOver on one of Besiege's buttons), copied before it wakes.
        /// </summary>
        public static VrMeshButton Make(GameObject go, Component style, string url)
        {
            return Make(go, style, url, 0f);
        }

        /// <summary>As above, grown `grow` times under the mouse (0: as `style` grows). The scaler
        /// reads its size in Awake, so it is set while the copy is still switched off.</summary>
        public static VrMeshButton Make(GameObject go, Component style, string url, float grow)
        {
            BoxCollider box = go.GetComponent<BoxCollider>();
            if (box == null) box = go.AddComponent<BoxCollider>();
            Fit(box);   // while active: an inactive renderer has no bounds
            bool was = go.activeSelf;
            go.SetActive(false);
            Rigidbody body = go.GetComponent<Rigidbody>();
            if (body == null) body = go.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            if (style != null)
            {
                Component scale = go.AddComponent(style.GetType());
                foreach (FieldInfo f in style.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
                    if (f.Name != "objToScale") f.SetValue(scale, f.GetValue(style));
                FieldInfo target = style.GetType().GetField("objToScale");
                if (target != null) target.SetValue(scale, go.transform);
                FieldInfo scaler = style.GetType().GetField("sizeScaler");
                if (grow > 0f && scaler != null) scaler.SetValue(scale, grow);
            }
            VrMeshButton b = go.AddComponent<VrMeshButton>();
            b.Url = url ?? "";
            go.SetActive(was);
            return b;
        }

        /// <summary>The collider over everything `box`'s object draws, in its own space.</summary>
        public static void Fit(BoxCollider box)
        {
            Transform t = box.transform;
            bool any = false;
            Bounds local = new Bounds();
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
            {
                Bounds w = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = w.center + Vector3.Scale(w.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 l = t.InverseTransformPoint(c);
                    if (!any) local = new Bounds(l, Vector3.zero);
                    else local.Encapsulate(l);
                    any = true;
                }
            }
            if (!any) return;
            box.center = local.center;
            Vector3 size = local.size;
            size.z = Mathf.Max(size.z, 0.05f);
            box.size = size * 1.1f;
        }

        /// <summary>The ScaleOnMouseOver Besiege puts on "BY SPIDERLING", for the same hover.</summary>
        public static Component TitleHoverStyle()
        {
            GameObject credits = GameObject.Find("CrediteButton");
            if (credits == null) return null;
            foreach (Component c in credits.GetComponents<Component>())
                if (c != null && c.GetType().Name == "ScaleOnMouseOver") return c;
            return null;
        }
    }

    /// <summary>
    /// A window in Besiege's title style, built in the title's mesh interface (a child of
    /// `HUD Cam`, so it is a menu in VR as on the monitor): a heading, a line, up to three
    /// buttons, in the title's font over a dark see-through card.
    /// </summary>
    public class VrUpdatePanel
    {
        public const string Name = "BesiegeVRWindow";

        GameObject root;
        TextMesh heading, line;
        readonly TextMesh[] labels = new TextMesh[3];
        readonly VrMeshButton[] buttons = new VrMeshButton[3];
        readonly string[] shown = { null, null, null };

        public bool Alive { get { return root != null; } }

        /// <summary>The title's interface camera object, when the title is up.</summary>
        public static Transform TitleHud()
        {
            GameObject by = GameObject.Find("BY SPIDERLING GAMES");
            if (by == null) return null;
            for (Transform t = by.transform; t != null; t = t.parent)
                if (t.name == "HUD Cam") return t;
            return null;
        }

        public static VrUpdatePanel Make(Transform hud)
        {
            GameObject by = GameObject.Find("BY SPIDERLING GAMES");
            TextMesh font = by != null ? by.GetComponent<TextMesh>() : null;
            if (font == null) return null;
            Material fontMaterial = by.GetComponent<MeshRenderer>().sharedMaterial;
            VrUpdatePanel p = new VrUpdatePanel();
            p.root = new GameObject(Name);
            p.root.layer = by.layer;
            p.root.transform.SetParent(hud, false);
            // In front of the HUD's full-screen blur and click-catcher (3.8 units out).
            p.root.transform.localPosition = new Vector3(0f, -0.3f, 3f);

            GameObject card = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(card.GetComponent<Collider>());
            card.name = "Card";
            card.layer = by.layer;
            card.transform.SetParent(p.root.transform, false);
            card.transform.localPosition = new Vector3(0f, 0f, 0.05f);
            card.transform.localScale = new Vector3(6.4f, 2.6f, 1f);
            Shader shader = Shader.Find("Particles/Alpha Blended");
            if (shader != null)
            {
                Material m = new Material(shader);
                m.SetColor("_TintColor", new Color(0.03f, 0.035f, 0.045f, 0.47f));   // the shader doubles it
                card.GetComponent<Renderer>().sharedMaterial = m;
            }

            // Heading and line grey, one size; the buttons
            // larger and white, red and grown under the mouse.
            p.heading = Text(p.root.transform, "Heading", font, fontMaterial, new Vector3(0f, 0.7f, 0f), TextSize);
            p.line = Text(p.root.transform, "Line", font, fontMaterial, new Vector3(0f, 0.2f, 0f), TextSize);
            // "BY SPIDERLING"'s own grey is dark on the card: the lighter grey of Besiege's menu text.
            p.heading.color = p.line.color = TextGrey;
            for (int i = 0; i < 3; i++)
            {
                p.labels[i] = Text(p.root.transform, "Button" + i, font, fontMaterial, new Vector3(-2f + 2f * i, -0.75f, 0f), ButtonSize);
                p.labels[i].color = Color.white;
            }
            return p;
        }

        const int TextSize = 30, ButtonSize = 40;
        static readonly Color TextGrey = new Color(0.62f, 0.63f, 0.65f, 1f);
        const float ButtonGrow = 1.2f;   // the buttons' size under the mouse

        static TextMesh Text(Transform parent, string name, TextMesh style, Material material, Vector3 at, int size)
        {
            GameObject go = new GameObject(name);
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            TextMesh t = go.AddComponent<TextMesh>();
            t.font = style.font;
            t.fontSize = size;
            t.characterSize = 0.05f;
            t.anchor = TextAnchor.MiddleCenter;
            t.alignment = TextAlignment.Center;
            t.color = style.color;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return t;
        }

        /// <summary>Sets the texts; a button with an empty label is hidden.</summary>
        public void Show(string head, string text, string a, string b, string c)
        {
            if (root == null) return;
            heading.text = head;
            line.text = Wrap(text, 46);
            string[] wanted = { a, b, c };
            List<int> on = new List<int>();
            for (int i = 0; i < 3; i++) if (wanted[i].Length > 0) on.Add(i);
            for (int i = 0; i < 3; i++)
            {
                if (shown[i] == wanted[i]) continue;
                shown[i] = wanted[i];
                labels[i].text = wanted[i];
                labels[i].gameObject.SetActive(wanted[i].Length > 0);
                if (wanted[i].Length == 0) continue;
                if (buttons[i] == null)
                {
                    buttons[i] = VrMeshButton.Make(labels[i].gameObject, VrMeshButton.TitleHoverStyle(), "", ButtonGrow);
                    buttons[i].Tint = labels[i];
                }
                else VrMeshButton.Fit(labels[i].GetComponent<BoxCollider>());
            }
            for (int k = 0; k < on.Count; k++)
            {
                float x = (k - (on.Count - 1) * 0.5f) * 2.1f;
                labels[on[k]].transform.localPosition = new Vector3(x, -0.7f, 0f);
            }
        }

        static string Wrap(string s, int width)
        {
            if (s.Length <= width) return s;
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            int col = 0;
            foreach (string word in s.Split(' '))
            {
                if (col > 0 && col + 1 + word.Length > width)
                {
                    b.Append('\n');
                    col = 0;
                }
                else if (col > 0)
                {
                    b.Append(' ');
                    col++;
                }
                b.Append(word);
                col += word.Length;
            }
            return b.ToString();
        }

        /// <summary>The label of the button clicked since the last call, or null.</summary>
        public string TakeClick()
        {
            for (int i = 0; i < 3; i++)
                if (buttons[i] != null && buttons[i].Clicked)
                {
                    buttons[i].Clicked = false;
                    return shown[i];
                }
            return null;
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root);
            root = null;
        }
    }
}

namespace BesiegeVR
{
    /// <summary>
    /// Press inside a Besiege scrolled list (any UIScrollbar with a content mask: the mod list,
    /// the options) and drag up or down: the list follows, as on a phone. Past a few pixels it is
    /// a drag, not a click: the list's colliders are off until the button is let go, so the row
    /// under the pointer is not toggled on release.
    /// </summary>
    public class VrDragScroll : MonoBehaviour
    {
        const float DragPixels = 12f;
        const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

        static readonly System.Reflection.FieldInfo sizeField = typeof(UIScrollbar).GetField("contentSize", Private);
        static readonly System.Reflection.FieldInfo pctField = typeof(UIScrollbar).GetField("relativeScrollerPosPct", Private);
        // Besiege's other list scroller (Scrollbar: the skin pack window's block list, among others)
        // has the same parts but no SetPct, and moves its list only on a frame with wheel input:
        // set here as its Update would, from its private bounds.
        static readonly System.Reflection.FieldInfo sbSize = typeof(Scrollbar).GetField("contentSize", Private);
        static readonly System.Reflection.FieldInfo sbPct = typeof(Scrollbar).GetField("relativeScrollerPosPct", Private);
        static readonly System.Reflection.FieldInfo sbYMax = typeof(Scrollbar).GetField("yMax", Private);
        static readonly System.Reflection.FieldInfo sbSpectrum = typeof(Scrollbar).GetField("spectrumSize", Private);
        static readonly System.Reflection.FieldInfo sbMaskMin = typeof(Scrollbar).GetField("maskMin", Private);

        Behaviour[] bars = new Behaviour[0];
        readonly List<Behaviour> found = new List<Behaviour>();
        float nextScan;
        int scanScene = -1, scanWindows = -1;
        int scanSerial = -1;
        Behaviour held;
        Camera heldCam;
        float pct;    // where the drag has the list, 0 top to 1 bottom
        bool onBar;   // pressed on a Scrollbar's own bar: the handle is dragged, not the rows
        Vector2 pressedAt;
        float lastY;
        bool dragging;
        readonly List<Collider> muted = new List<Collider>();
        int unmuteFrame = -1;
        // Let go while moving, a list glides on and slows, as uGUI's ScrollRect does (the
        // achievements list): `velocity` in list fractions a second, decaying by `Decel`.
        Behaviour gliding;
        float velocity;
        const float Decel = 0.135f;   // ScrollRect's default decelerationRate: speed kept after a second

        // LateUpdate: after Besiege's own handle drag (Scrollbar.OnClickHeld, through Main Camera,
        // which the world pointer holds), which threw the handle to an end every frame: the drag's
        // place is kept here (`pct`) and set last.
        void LateUpdate()
        {
            if (unmuteFrame >= 0 && Time.frameCount >= unmuteFrame) Unmute();
            Glide();
            // Lists come with the scene or a window: looked for then, and every few seconds (a
            // FindObjectsOfType of a script type cost milliseconds, a hitch twice a second).
            if (Time.unscaledTime >= nextScan || Application.loadedLevel != scanScene || VrRig.WindowsSerial != scanWindows
                || VrSceneScan.Serial != scanSerial)   // the close crosses' search 0.6 s after a window: its late parts
            {
                nextScan = Time.unscaledTime + 4f;
                scanScene = Application.loadedLevel;
                scanWindows = VrRig.WindowsSerial;
                double profAt = VrProf.Now();
                found.Clear();
                VrSceneScan.Refresh();
                scanSerial = VrSceneScan.Serial;
                found.AddRange(VrSceneScan.Lists);
                bars = found.ToArray();
                VrProf.Add("w.lists", profAt);
            }
            Vector2 mouse = Input.mousePosition;
            if (Input.GetMouseButtonDown(0))
            {
                held = Under(mouse);
                if (held != null) gliding = null;   // a press stops a glide
                // A list that fits its window does not scroll, as Besiege's own wheel does not
                // (UIScrollbar.Update returns while contentSize is under the mask's height):
                // dragged, the level editor's modify window for a hut slid down and left an empty
                // band above its rows.
                if (held != null && Range(held) <= 0f) held = null;
                pressedAt = mouse;
                dragging = false;
                if (held != null)
                {
                    lastY = World(heldCam, mouse).y;
                    pct = Pct(held);
                    // Besiege's own handle drag (OnClickHeld, through Main Camera) runs after this
                    // and put the list back: the drag's place is set again before each camera
                    // culls (PreCull). Switched off instead, the Scrollbar's OnEnable sent the
                    // list back to its top at the release.
                    if (onBar) barHeld = held;
                }
            }
            if (held == null) return;
            // A press on a value box is the ruler's (VrValueDrag): the list stays where it is. In
            // the level editor's modify window the rows scrolled as a value was dragged, the hand's
            // drift up or down being 12 pixels before its sideways travel was.
            if (!dragging && !onBar && VrValueDrag.Pressed != null)
            {
                held = null;
                barHeld = null;
                return;
            }
            if (!Input.GetMouseButton(0) || !held.isActiveAndEnabled)
            {
                barHeld = null;
                if (dragging && !onBar && Mathf.Abs(velocity) > 0.05f) gliding = held;   // a handle stops where let go
                held = null;
                if (dragging) unmuteFrame = Time.frameCount + 2;   // after the release has gone nowhere
                return;
            }
            if (!dragging && Mathf.Abs(mouse.y - pressedAt.y) < DragPixels)
            {
                if (onBar) SetPct(held, pct);   // Besiege's own handle drag runs from the press
                return;
            }
            if (!dragging)
            {
                dragging = true;
                velocity = 0f;
                Mute(held);
            }
            float y = World(heldCam, mouse).y;
            // On the bar the handle follows the pointer (down is further on); in the list the rows do.
            float range = onBar ? -Spectrum(held) : Range(held);
            if (Mathf.Abs(range) > 1e-5f)
            {
                float step = (y - lastY) / range;
                pct = Mathf.Clamp01(pct + step);
                // Smoothed, as ScrollRect does, so the last jittery frame does not decide the glide.
                float dt = Mathf.Max(0.001f, Time.unscaledDeltaTime);
                velocity = Mathf.Lerp(velocity, step / dt, Mathf.Clamp01(dt * 10f));
            }
            SetPct(held, pct);
            lastY = y;
        }

        Behaviour barHeld;   // a Scrollbar whose handle is being dragged: set again before culling

        void OnEnable()
        {
            Camera.onPreCull += PreCull;
        }

        void PreCull(Camera c)
        {
            if (barHeld != null && barHeld.isActiveAndEnabled) SetPct(barHeld, pct);
        }

        void Glide()
        {
            if (gliding == null) return;
            if (!gliding.isActiveAndEnabled || Mathf.Abs(velocity) < 0.01f)
            {
                gliding = null;
                return;
            }
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            velocity *= Mathf.Pow(Decel, dt);
            float pct = Pct(gliding) + velocity * dt;
            if (pct <= 0f || pct >= 1f) velocity = 0f;   // stops at the ends
            SetPct(gliding, Mathf.Clamp01(pct));
        }

        static Camera Cam(Behaviour b)
        {
            UIScrollbar u = b as UIScrollbar;
            return u != null ? u.camUsed : ((Scrollbar)b).camUsed;
        }

        static Transform Mask(Behaviour b)
        {
            UIScrollbar u = b as UIScrollbar;
            return u != null ? u.contentMask : ((Scrollbar)b).contentMask;
        }

        static Transform Content(Behaviour b)
        {
            UIScrollbar u = b as UIScrollbar;
            return u != null ? u.contentParent : ((Scrollbar)b).contentParent;
        }

        internal static float Range(Behaviour b)
        {
            UIScrollbar u = b as UIScrollbar;
            if (u != null) return (float)sizeField.GetValue(u) - u.contentMask.lossyScale.y;
            Scrollbar s = (Scrollbar)b;
            return (float)sbSize.GetValue(s) - s.contentMask.localScale.y;
        }

        static float Pct(Behaviour b)
        {
            UIScrollbar u = b as UIScrollbar;
            return u != null ? (float)pctField.GetValue(u) : (float)sbPct.GetValue(b);
        }

        static void SetPct(Behaviour b, float pct)
        {
            UIScrollbar u = b as UIScrollbar;
            if (u != null)
            {
                u.SetPct(pct);
                return;
            }
            // As Scrollbar.Update does for the wheel: the handle from the top of its run, the list
            // from the mask's lowest place.
            Scrollbar s = (Scrollbar)b;
            float yMax = (float)sbYMax.GetValue(s), spectrum = (float)sbSpectrum.GetValue(s);
            Vector3 sp = s.scroller.position;
            s.scroller.position = new Vector3(sp.x, yMax - pct * spectrum, sp.z);
            sbPct.SetValue(s, pct);
            float y = (float)sbMaskMin.GetValue(s) + ((float)sbSize.GetValue(s) - s.contentMask.localScale.y) * pct;
            Vector3 cp = s.contentParent.position;
            s.contentParent.position = new Vector3(cp.x, y, cp.z);
        }

        static Vector3 World(Camera cam, Vector2 mouse)
        {
            return cam.ScreenToWorldPoint(new Vector3(mouse.x, mouse.y, 10f));
        }

        // The camera that draws the list, not its camUsed: Besiege's Scrollbar names Main Camera,
        // which the world pointer holds looking down the controller ray, and every pointer place
        // came out at the origin (its own handle drag barely moved for the same reason).
        static Camera ListCamera(Behaviour b)
        {
            Camera c = VrPanes.CameraFor(Mask(b).gameObject.layer);
            return c != null ? c : Cam(b);
        }

        static float Spectrum(Behaviour b)
        {
            Scrollbar s = b as Scrollbar;
            return s != null ? (float)sbSpectrum.GetValue(s) : 0f;
        }

        Behaviour Under(Vector2 mouse)
        {
            if (sizeField == null || pctField == null || sbSize == null || sbPct == null || sbYMax == null || sbSpectrum == null || sbMaskMin == null) return null;
            foreach (Behaviour b in bars)
            {
                if (b == null || !b.isActiveAndEnabled || Cam(b) == null || Mask(b) == null || Content(b) == null) continue;
                // The mask's renderer, else its collider (the pack window's `masking` has only a box).
                Renderer mask = Mask(b).GetComponent<Renderer>();
                Collider maskBox = mask == null ? Mask(b).GetComponent<Collider>() : null;
                if (mask == null && maskBox == null) continue;
                Bounds world = mask != null ? mask.bounds : maskBox.bounds;
                Camera cam = ListCamera(b);
                Vector3 p = World(cam, mouse);
                heldCam = cam;
                onBar = false;
                // Besiege's Scrollbar: on its own bar, the handle is dragged. Looked at first: the
                // pack window's mask box reaches over the bar.
                Collider bar = b is Scrollbar ? b.GetComponent<Collider>() : null;
                if (bar != null && bar.enabled && Spectrum(b) > 0f)
                {
                    Bounds bb = bar.bounds;
                    if (p.x >= bb.min.x && p.x <= bb.max.x && p.y >= bb.min.y && p.y <= bb.max.y)
                    {
                        onBar = true;
                        return b;
                    }
                }
                if (p.x >= world.min.x && p.x <= world.max.x && p.y >= world.min.y && p.y <= world.max.y) return b;
            }
            return null;
        }

        void Mute(Behaviour bar)
        {

            foreach (Collider c in Content(bar).GetComponentsInChildren<Collider>(false))
                if (c.enabled)
                {
                    c.enabled = false;
                    muted.Add(c);
                }
        }

        void Unmute()
        {
            foreach (Collider c in muted)
                if (c != null) c.enabled = true;
            muted.Clear();
            unmuteFrame = -1;
        }

        void OnDisable()
        {
            Camera.onPreCull -= PreCull;
            barHeld = null;
            Unmute();
        }
    }
}

namespace BesiegeVR
{
    /// <summary>
    /// The block mapper's slider lines (`Slider/Background`, material BMSlider) are dark on its
    /// translucent dark backing: on the monitor the world behind lightens the backing round them.
    /// In the headset menus are drawn over black and keyed by brightness, so line and backing came
    /// out alike and the line was not seen. While VR runs the line's tint is lightened; put back
    /// when VR stops. Looked for when a window opens or closes.
    /// </summary>
    public class VrSliderLines
    {
        static readonly System.Reflection.FieldInfo backgroundField = typeof(Selectors.SliderSelector).GetField("sliderBackground",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        static readonly Color Lit = new Color(0.32f, 0.32f, 0.34f, 0.5f);   // the shader doubles it
        readonly List<Material> changed = new List<Material>();
        readonly List<Color> before = new List<Color>();

        public void Update(bool menusChanged)
        {
            if (!menusChanged || backgroundField == null) return;
            VrSceneScan.Refresh();
            foreach (Selectors.SliderSelector s in VrSceneScan.Sliders)
            {
                Transform bg = backgroundField.GetValue(s) as Transform;
                Renderer r = bg != null ? bg.GetComponent<Renderer>() : null;
                Material m = r != null ? r.sharedMaterial : null;
                if (m == null || !m.HasProperty("_TintColor") || changed.Contains(m)) continue;
                changed.Add(m);
                before.Add(m.GetColor("_TintColor"));
                VrLog.Info("slider line " + m.name + " (" + m.shader.name + "): tint " + m.GetColor("_TintColor") + " lightened while VR runs");
                m.SetColor("_TintColor", Lit);
            }
        }

        public void Restore()
        {
            for (int i = 0; i < changed.Count; i++)
                if (changed[i] != null) changed[i].SetColor("_TintColor", before[i]);
            changed.Clear();
            before.Clear();
        }
    }
}
