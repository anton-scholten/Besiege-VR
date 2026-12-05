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

            p.heading = Text(p.root.transform, "Heading", font, fontMaterial, new Vector3(0f, 0.75f, 0f), 44);
            p.line = Text(p.root.transform, "Line", font, fontMaterial, new Vector3(0f, 0.2f, 0f), 26);
            p.line.color = new Color(0.8f, 0.85f, 0.88f, 1f);
            for (int i = 0; i < 3; i++)
                p.labels[i] = Text(p.root.transform, "Button" + i, font, fontMaterial, new Vector3(-2f + 2f * i, -0.7f, 0f), 34);
            return p;
        }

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
            line.text = Wrap(text, 52);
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
                if (buttons[i] == null) buttons[i] = VrMeshButton.Make(labels[i].gameObject, VrMeshButton.TitleHoverStyle(), "");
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

        static readonly System.Reflection.FieldInfo sizeField = typeof(UIScrollbar).GetField("contentSize",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        static readonly System.Reflection.FieldInfo pctField = typeof(UIScrollbar).GetField("relativeScrollerPosPct",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        UIScrollbar[] bars = new UIScrollbar[0];
        float nextScan;
        int scanScene = -1, scanWindows = -1;
        UIScrollbar held;
        Vector2 pressedAt;
        float lastY;
        bool dragging;
        readonly List<Collider> muted = new List<Collider>();
        int unmuteFrame = -1;
        // Let go while moving, a list glides on and slows, as uGUI's ScrollRect does (the
        // achievements list): `velocity` in list fractions a second, decaying by `Decel`.
        UIScrollbar gliding;
        float velocity;
        const float Decel = 0.135f;   // ScrollRect's default decelerationRate: speed kept after a second

        void Update()
        {
            if (unmuteFrame >= 0 && Time.frameCount >= unmuteFrame) Unmute();
            Glide();
            // Lists come with the scene or a window: looked for then, and every few seconds (a
            // FindObjectsOfType of a script type cost milliseconds, a hitch twice a second).
            if (Time.unscaledTime >= nextScan || Application.loadedLevel != scanScene || VrRig.WindowsSerial != scanWindows)
            {
                nextScan = Time.unscaledTime + 4f;
                scanScene = Application.loadedLevel;
                scanWindows = VrRig.WindowsSerial;
                bars = Object.FindObjectsOfType<UIScrollbar>();
            }
            Vector2 mouse = Input.mousePosition;
            if (Input.GetMouseButtonDown(0))
            {
                held = Under(mouse);
                if (held != null) gliding = null;   // a press stops a glide
                pressedAt = mouse;
                dragging = false;
                if (held != null) lastY = World(held, mouse).y;
            }
            if (held == null) return;
            if (!Input.GetMouseButton(0) || !held.isActiveAndEnabled)
            {
                if (dragging && Mathf.Abs(velocity) > 0.05f) gliding = held;
                held = null;
                if (dragging) unmuteFrame = Time.frameCount + 2;   // after the release has gone nowhere
                return;
            }
            if (!dragging && Mathf.Abs(mouse.y - pressedAt.y) < DragPixels) return;
            if (!dragging)
            {
                dragging = true;
                velocity = 0f;
                Mute(held);
            }
            float y = World(held, mouse).y;
            float range = (float)sizeField.GetValue(held) - held.contentMask.lossyScale.y;
            if (range > 0f)
            {
                float step = (y - lastY) / range;
                float pct = Mathf.Clamp01((float)pctField.GetValue(held) + step);
                held.SetPct(pct);
                // Smoothed, as ScrollRect does, so the last jittery frame does not decide the glide.
                float dt = Mathf.Max(0.001f, Time.unscaledDeltaTime);
                velocity = Mathf.Lerp(velocity, step / dt, Mathf.Clamp01(dt * 10f));
            }
            lastY = y;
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
            float pct = (float)pctField.GetValue(gliding) + velocity * dt;
            if (pct <= 0f || pct >= 1f) velocity = 0f;   // stops at the ends
            gliding.SetPct(Mathf.Clamp01(pct));
        }

        static Vector3 World(UIScrollbar bar, Vector2 mouse)
        {
            return bar.camUsed.ScreenToWorldPoint(new Vector3(mouse.x, mouse.y, 10f));
        }

        UIScrollbar Under(Vector2 mouse)
        {
            if (sizeField == null || pctField == null) return null;
            foreach (UIScrollbar b in bars)
            {
                if (b == null || !b.isActiveAndEnabled || b.camUsed == null || b.contentMask == null || b.contentParent == null) continue;
                Renderer mask = b.contentMask.GetComponent<Renderer>();
                if (mask == null) continue;
                Bounds world = mask.bounds;
                Vector3 p = World(b, mouse);
                if (p.x >= world.min.x && p.x <= world.max.x && p.y >= world.min.y && p.y <= world.max.y) return b;
            }
            return null;
        }

        void Mute(UIScrollbar bar)
        {
            foreach (Collider c in bar.contentParent.GetComponentsInChildren<Collider>(false))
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
            Unmute();
        }
    }
}
