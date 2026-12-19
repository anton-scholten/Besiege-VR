using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Each controller's buttons and what they do now, as two small menus the plugin stands beside
    /// the controllers (`VRBindings_L`, `VRBindings_R`; `showBindings` in settings.txt, "Show bindings
    /// on controllers" in the VR MOD tab). Rows of Besiege's font, the button in grey and its job in
    /// white, Besiege's red while held, over black, which the plugin makes the menus' translucent
    /// floor with round corners. Only buttons with a job now are listed, and the jobs follow what
    /// the pointer is on (a menu or the world), the other hand's Y held (world size and zoom), the
    /// simulation (god tools, machine keys mapped to controller buttons), the title and the islands.
    /// Texts are set only when they change, and the panels measured again only then.
    /// </summary>
    public class VrBindings
    {
        public const string Prefix = "VRBindings_";
        // Rows: trigger, grip, bottom, top, stick up/down, stick left/right, stick click, menu.
        const int Inputs = 8;
        const int PluginRows = 7;             // the plugin's rows: the stick is one
        const int StickUpDown = 4, StickSides = 5;
        static readonly int[] PluginRow = { 0, 1, 2, 3, 4, 4, 5, 6 };
        const int PerRow = 2;                 // inputs shown a row at most
        const float RowPixels = 58f, IconPixels = 50f, IconGap = 6f, TextPixels = 28f, Pad = 18f, Gap = 20f;
        static readonly Color Red = new Color(0.86f, 0.16f, 0.27f, 1f);
        // VrPad's inputs for each row (the stick row: its four directions, 6-9).
        static readonly int[] PadInput = { 0, 1, 2, 3, -1, -1, 4, 5 };
        // What each row is bound to when the plugin has not said (a runtime with no controllers),
        // per hand: Touch-style. BESIEGEVR_TEST_BOUND=<profile> shows another (Presets).
        static readonly byte[] Fallback = Preset("touch");

        class Icon
        {
            public GameObject Go;
            public Material Mat;
            public TextMesh Letter;
            public int Kind = -1;
            public int Variant = -1;
        }

        class Panel
        {
            public GameObject Root;
            public Transform Back;
            public Icon[] Icons = new Icon[Inputs * PerRow];
            public TextMesh[] Jobs = new TextMesh[Inputs];
            public string[] Shown = new string[Inputs];
            public string[] Base = new string[Inputs];
            public bool[] Keyed = new bool[Inputs];
            public byte[] Kinds = new byte[Inputs * PerRow];
            public bool[] Lit = new bool[Inputs];
            public bool Dirty = true;
            public float Width, Height;
        }

        readonly Panel[] panels = new Panel[2];
        readonly string[] jobs = new string[Inputs];
        Transform parent;
        Camera camera;
        float depth;

        // The HUD the panels stand in (a level's HUD, the title's or islands' HUD Cam), a text or
        // button of it for the layer and depth: found by name once, again 2 s after a miss.
        Transform hud, depthOf;
        int layer;
        bool hudTitle;
        float nextFind;

        bool FindHud(bool title)
        {
            if (hud != null && hudTitle == title) return true;
            hud = null;
            if (Time.unscaledTime < nextFind) return false;
            nextFind = Time.unscaledTime + 2f;
            GameObject root = GameObject.Find(title ? "HUD Cam" : "HUD");
            if (root == null) return false;
            depthOf = null;
            if (title)
            {
                foreach (TextMesh t in root.GetComponentsInChildren<TextMesh>(true))
                    if (t != null && !VrName.Of(t.gameObject).StartsWith(Prefix)) { depthOf = t.transform; break; }
            }
            else
            {
                Transform top = root.transform.Find("TopBar");
                if (top != null)
                    foreach (Renderer r in top.GetComponentsInChildren<Renderer>(true))
                        if (r != null) { depthOf = r.transform; break; }
            }
            if (depthOf == null) return false;
            hud = root.transform;
            hudTitle = title;
            layer = depthOf.gameObject.layer;
            return true;
        }

        /// <summary>Every frame while VR runs; `title` for the title and the islands (HUD Cam).</summary>
        public void Update(bool show, bool title, bool islands, bool onMenu, bool sizeHeld, bool freeView, uint pad, List<KeyCode> machineKeys)
        {
            Transform parentHud = show && FindHud(title || islands) ? hud : null;
            if (!show || parentHud == null)
            {
                Hide();
                return;
            }
            Camera cam = VrPanes.CameraFor(layer);
            if (cam == null)
            {
                Hide();
                return;
            }
            if (parent != parentHud)
            {
                Restore();
                parent = parentHud;
            }
            camera = cam;
            depth = depthOf != null ? cam.WorldToScreenPoint(depthOf.position).z : (cam.nearClipPlane + cam.farClipPlane) * 0.5f;
            bool sim = !title && !islands && StatMaster.levelSimulating;
            int pointing = VrSettings.LeftHanded ? 0 : 1;
            for (int h = 0; h < 2; h++)
            {
                Jobs(h == pointing, title, islands, sim, onMenu, sizeHeld, freeView);
                Show(h, layer, pad, sim ? machineKeys : null);
            }
        }

        void Jobs(bool pointing, bool title, bool islands, bool sim, bool onMenu, bool sizeHeld, bool freeView)
        {
            bool level = !title && !islands;
            for (int i = 0; i < Inputs; i++) jobs[i] = null;
            if (pointing)
            {
                string god = VrSettings.GodTool;
                jobs[0] = onMenu || !level ? "CLICK"
                        : sim && god == "wind" ? "WIND"
                        : sim && god == "meteor" ? "METEOR"
                        : sim && god == "sun" ? "SUN RAY"
                        : sim ? "CLICK" : "SELECT, DRAG A BOX";
                jobs[1] = onMenu ? "RIGHT CLICK" : level ? "DELETE" : null;
                if (level) jobs[2] = sim ? "STOP" : "SIMULATE";
                if (level && !sim) jobs[3] = "ROTATE BLOCK";
                jobs[StickUpDown] = title ? "TILT THE PLANET"
                        : islands || sizeHeld ? "ZOOM"
                        : onMenu ? "SCROLL, UP AND DOWN" : "UP AND DOWN";
                jobs[StickSides] = title ? "TURN THE PLANET"
                        : islands ? "TURN"
                        : sizeHeld ? "WORLD SIZE"
                        : freeView ? "TURN" : "ORBIT";
                if (level) jobs[6] = "FOLLOW, HOLD: RECENTER";
            }
            else
            {
                jobs[0] = "CARRY MENUS BY THEIR BARS";
                if (level) jobs[1] = "TIME SCALE: TURN THE WRIST";
                if (level && !sim) jobs[2] = "FLIP OR REVERSE BLOCK";
                if (level) jobs[3] = sizeHeld ? "STICK: WORLD SIZE AND ZOOM" : "HOLD: WORLD SIZE AND ZOOM";
                if (!title) jobs[StickUpDown] = "WALK FORWARD AND BACK";
                if (!title) jobs[StickSides] = "WALK SIDEWAYS";
            }
            // The pointing hand's menu button shows the keyboard (VrKeyboard), the other hand's is Escape.
            if (pointing) jobs[7] = "KEYBOARD";
            else jobs[7] = level ? "PAUSE, BACK" : "BACK";
        }

        // The inputs a row is bound to on hand `h`, from the plugin, a test preset or the fallback.
        static string testBound;
        static byte[] testPreset;

        static byte Kind(int h, int row, int k)
        {
            if (testBound == null)
            {
                testBound = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_BOUND") ?? "";
                if (testBound.Length > 0) testPreset = Preset(testBound);
            }
            int i = h * 14 + PluginRow[row] * 2 + k;
            if (testPreset != null) return testPreset[i];
            VrLink link = VrRig.Instance != null ? VrRig.Instance.Link : null;
            if (link != null && link.BoundKnown) return link.Bound[i];
            return Fallback[i];
        }

        /// <summary>The suggested bindings of a few profiles (controllers.cpp), for tests and the
        /// fallback: rows trigger, grip, bottom, top, stick, stick click, menu; left then right.</summary>
        static byte[] Preset(string profile)
        {
            const byte T = VrBindingIcons.Trigger, G = VrBindingIcons.Grip, S = VrBindingIcons.Stick, P = VrBindingIcons.Pad,
                       M = VrBindingIcons.Menu, A = VrBindingIcons.A, B = VrBindingIcons.B, X = VrBindingIcons.X, Y = VrBindingIcons.Y;
            byte[] l, r;
            switch (profile)
            {
                case "index":
                    l = new byte[] { T, G, A, 0, S, S, B };
                    r = new byte[] { T, G, A, 0, S, S, B };
                    break;
                case "vive":
                    l = new byte[] { T, G, 0, 0, P, P, M };
                    r = new byte[] { T, G, 0, 0, P, P, M };
                    break;
                case "wmr":
                    l = new byte[] { T, G, P, 0, S, S, M };
                    r = new byte[] { T, G, P, 0, S, S, M };
                    break;
                case "frame":
                    l = new byte[] { T, G, VrBindingIcons.DpadDown, VrBindingIcons.DpadUp, S, S, VrBindingIcons.View };
                    r = new byte[] { T, G, A, B, S, S, M };
                    break;
                case "simple":
                    l = new byte[] { VrBindingIcons.Select, 0, 0, 0, 0, 0, M };
                    r = new byte[] { VrBindingIcons.Select, 0, 0, 0, 0, 0, M };
                    break;
                case "hp":
                    l = new byte[] { T, G, X, Y, S, S, M };
                    r = new byte[] { T, G, A, B, S, S, M };
                    break;
                default:   // touch: no right menu (the runtime's system button)
                    l = new byte[] { T, G, X, Y, S, S, M };
                    r = new byte[] { T, G, A, B, S, S, 0 };
                    break;
            }
            byte[] o = new byte[28];
            for (int row = 0; row < PluginRows; row++)
            {
                o[row * 2] = l[row];
                o[14 + row * 2] = r[row];
            }
            return o;
        }

        void Show(int h, int layer, uint pad, List<KeyCode> machineKeys)
        {
            Panel p = panels[h];
            if (p == null || p.Root == null) p = panels[h] = Make(h == 0 ? "L" : "R", layer);
            if (p == null) return;
            if (p.Root.layer != layer) SetLayer(p.Root, layer);
            for (int i = 0; i < Inputs; i++)
            {
                bool bound = false;
                for (int k = 0; k < PerRow; k++)
                {
                    byte kind = Kind(h, i, k);
                    bound |= kind != 0;
                    if (p.Kinds[i * PerRow + k] != kind)
                    {
                        p.Kinds[i * PerRow + k] = kind;
                        p.Dirty = true;
                    }
                }
                bool keyed = bound && machineKeys != null && Mapped(machineKeys, h, i);
                string job = bound ? jobs[i] : null;
                if (p.Base[i] != job || p.Keyed[i] != keyed)
                {
                    p.Base[i] = job;
                    p.Keyed[i] = keyed;
                    string text = job == null ? (keyed ? "MACHINE KEY" : null) : keyed ? job + " + MACHINE KEY" : job;
                    if (p.Shown[i] != text)
                    {
                        p.Shown[i] = text;
                        p.Dirty = true;
                    }
                }
                bool lit = Held(pad, h, i);
                if (lit != p.Lit[i])
                {
                    p.Lit[i] = lit;
                    p.Jobs[i].color = lit ? Red : Color.white;
                    for (int k = 0; k < PerRow; k++) Tint(p.Icons[i * PerRow + k], lit);
                }
            }
            bool any = false;
            for (int i = 0; i < Inputs; i++) any |= p.Shown[i] != null;
            if (p.Root.activeSelf != any) p.Root.SetActive(any);
            if (!any) return;
            if (p.Dirty) Lay(p, h);
            Place(p, h);
        }

        static void Tint(Icon c, bool lit)
        {
            Color tint = lit ? Red : Color.white;
            c.Mat.color = tint;
            c.Letter.color = VrBindingIcons.DarkLetter(c.Kind, c.Variant) ? Color.black : tint;
        }

        static bool Mapped(List<KeyCode> keys, int h, int row)
        {
            if (keys.Count == 0) return false;
            int input = PadInput[row];
            if (input >= 0) return keys.Contains(VrPad.Code(h, input));
            int d0 = row == StickUpDown ? 6 : 8;   // up, down; left, right
            for (int d = d0; d <= d0 + 1; d++)
                if (keys.Contains(VrPad.Code(h, d))) return true;
            return false;
        }

        static bool Held(uint pad, int h, int row)
        {
            int input = PadInput[row];
            if (input >= 0) return VrPad.Held(pad, h, input);
            int d0 = row == StickUpDown ? 6 : 8;
            for (int d = d0; d <= d0 + 1; d++)
                if (VrPad.Held(pad, h, d)) return true;
            return false;
        }

        // Rows top down, the shown ones only: the inputs' pictures, then the job; the black backing
        // round them (the plugin's floor).
        void Lay(Panel p, int h)
        {
            p.Dirty = false;
            int icons = 1;
            float jobWidth = 0f;
            int rows = 0;
            for (int i = 0; i < Inputs; i++)
            {
                bool on = p.Shown[i] != null;
                p.Jobs[i].gameObject.SetActive(on);
                for (int k = 0; k < PerRow; k++)
                {
                    int kind = p.Kinds[i * PerRow + k];
                    Icon c = p.Icons[i * PerRow + k];
                    bool shown = on && kind != 0;
                    c.Go.SetActive(shown);
                    if (!shown) continue;
                    icons = Mathf.Max(icons, k + 1);
                    // A stick's or pad's movement: arrows up and down or left and right; its click
                    // (any other row): its middle filled.
                    int variant = i == StickUpDown ? VrBindingIcons.UpDown : i == StickSides ? VrBindingIcons.Sides : VrBindingIcons.Pressed;
                    if (c.Kind != kind || c.Variant != variant)
                    {
                        c.Kind = kind;
                        c.Variant = variant;
                        c.Mat.mainTexture = VrBindingIcons.Get(kind, variant);
                        float size = VrBindingIcons.LetterSize(kind, variant) / 6.4f;
                        c.Letter.transform.localScale = new Vector3(size, size, 1f);
                        c.Letter.text = VrBindingIcons.Letter(kind, h);
                        Tint(c, p.Lit[i]);
                    }
                }
                if (!on) continue;
                if (p.Jobs[i].text != p.Shown[i]) p.Jobs[i].text = p.Shown[i];
                jobWidth = Mathf.Max(jobWidth, TextWidth(p.Jobs[i]));
                rows++;
            }
            float iconsWidth = icons * IconPixels + (icons - 1) * IconGap;
            int row = 0;
            for (int i = 0; i < Inputs; i++)
            {
                if (p.Shown[i] == null) continue;
                float y = -(Pad + RowPixels * (row + 0.5f));
                int n = 0;
                for (int k = 0; k < PerRow; k++) n += p.Kinds[i * PerRow + k] != 0 ? 1 : 0;
                // Fewer inputs than the widest row: right-aligned against the jobs.
                float x = Pad + iconsWidth - n * IconPixels - (n - 1) * IconGap + IconPixels * 0.5f;
                for (int k = 0; k < PerRow; k++)
                {
                    Icon c = p.Icons[i * PerRow + k];
                    if (!c.Go.activeSelf) continue;
                    c.Go.transform.localPosition = new Vector3(x, y, 0.5f);
                    c.Letter.transform.localPosition = new Vector3(0f, VrBindingIcons.LetterDrop(c.Kind), -0.25f);
                    x += IconPixels + IconGap;
                }
                p.Jobs[i].transform.localPosition = new Vector3(Pad + iconsWidth + Gap, y, 0f);
                row++;
            }
            p.Width = Pad * 2f + iconsWidth + Gap + jobWidth;
            p.Height = Pad * 2f + RowPixels * rows;
            p.Back.gameObject.SetActive(rows > 0);
            p.Back.localPosition = new Vector3(p.Width * 0.5f, -p.Height * 0.5f, 1f);
            p.Back.localScale = new Vector3(p.Width, p.Height, 1f);
        }

        // Width in the panel's pixels of what a text draws.
        static float TextWidth(TextMesh t)
        {
            Renderer r = t.GetComponent<Renderer>();
            Transform panel = t.transform.parent;
            if (r == null || panel == null) return 0f;
            Bounds b = r.bounds;
            Vector3 a = panel.InverseTransformPoint(b.min), c = panel.InverseTransformPoint(b.max);
            return Mathf.Abs(c.x - a.x);
        }

        // On the screen where it is out of the way (the plugin places it by the hand): the left
        // hand's on the left edge, the right hand's on the right, a third of the way down.
        void Place(Panel p, int h)
        {
            Transform t = p.Root.transform;
            if (t.parent != parent) t.SetParent(parent, false);
            float x = h == 0 ? 20f : Screen.width - 20f - p.Width;
            Vector2 screen = new Vector2(x, Screen.height * 0.3f);
            Vector3 world = camera.ScreenToWorldPoint(new Vector3(screen.x, Screen.height - screen.y, depth));
            t.position = world;
            t.rotation = camera.transform.rotation;
            float perPixel = (camera.ScreenToWorldPoint(new Vector3(1f, 0f, depth)) - camera.ScreenToWorldPoint(new Vector3(0f, 0f, depth))).magnitude;
            Vector3 s = t.parent != null ? t.parent.lossyScale : Vector3.one;
            t.localScale = new Vector3(perPixel / Mathf.Max(1e-6f, Mathf.Abs(s.x)), perPixel / Mathf.Max(1e-6f, Mathf.Abs(s.y)),
                                       0.01f / Mathf.Max(1e-6f, Mathf.Abs(s.z)));
        }

        Panel Make(string side, int layer)
        {
            Font font = FindFont();
            if (font == null) return null;
            Panel p = new Panel();
            p.Root = new GameObject(Prefix + side);
            p.Root.transform.SetParent(parent, false);
            GameObject back = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(back.GetComponent<Collider>());
            back.name = "Back";
            back.transform.SetParent(p.Root.transform, false);
            Shader unlit = Shader.Find("Unlit/Color");
            if (unlit != null)
            {
                Material m = new Material(unlit);
                m.color = Color.black;
                back.GetComponent<Renderer>().sharedMaterial = m;
            }
            p.Back = back.transform;
            Shader sprite = Shader.Find("Sprites/Default");
            for (int i = 0; i < Inputs * PerRow; i++)
            {
                Icon c = new Icon();
                c.Go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.Destroy(c.Go.GetComponent<Collider>());
                c.Go.name = "Icon" + i;
                c.Go.transform.SetParent(p.Root.transform, false);
                c.Go.transform.localScale = new Vector3(IconPixels, IconPixels, 1f);
                c.Mat = new Material(sprite);
                Renderer r = c.Go.GetComponent<Renderer>();
                r.sharedMaterial = c.Mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                // The letter: a child of the icon, so its size is a share of the icon's.
                c.Letter = Label(c.Go.transform, font, "Letter", Color.white, 0.52f);
                c.Letter.anchor = TextAnchor.MiddleCenter;
                c.Letter.alignment = TextAlignment.Center;
                c.Go.SetActive(false);
                p.Icons[i] = c;
            }
            for (int i = 0; i < Inputs; i++) p.Jobs[i] = Label(p.Root.transform, font, "Job" + i, Color.white, TextPixels);
            SetLayer(p.Root, layer);
            return p;
        }

        // VrPad's inputs (trigger, grip, bottom, top, stick click, menu, stick up, down, left, right)
        // as rows of the panel, and the picture's variant for each.
        static readonly int[] PadRow = { 0, 1, 2, 3, 6, 7, StickUpDown, StickUpDown, StickSides, StickSides };
        static readonly int[] PadVariant = { VrBindingIcons.Plain, VrBindingIcons.Plain, VrBindingIcons.Plain, VrBindingIcons.Plain,
                                             VrBindingIcons.Pressed, VrBindingIcons.Plain, VrBindingIcons.Up, VrBindingIcons.Down,
                                             VrBindingIcons.Left, VrBindingIcons.Right };

        /// <summary>The picture of a controller input's key (VrPad), as the runtime has it bound now:
        /// false for any other key, or an input bound to nothing.</summary>
        public static bool PadIcon(KeyCode key, out int kind, out int variant, out int hand)
        {
            int input;
            kind = variant = 0;
            if (!VrPad.InputOf(key, out hand, out input)) return false;
            kind = Kind(hand, PadRow[input], 0);
            variant = PadVariant[input];
            return kind != 0;
        }

        /// <summary>An input's picture with its letter, `pixels` across in its parent's units, on
        /// `layer`: the machine keys menu's caps (VrKeyMenu).</summary>
        public static GameObject MakeIcon(Transform parent, Font font, int kind, int variant, int hand, float pixels, int layer)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(go.GetComponent<Collider>());
            go.name = "VR icon";
            go.transform.SetParent(parent, false);
            go.transform.localScale = new Vector3(pixels, pixels, 1f);
            Material m = new Material(Shader.Find("Sprites/Default"));
            m.mainTexture = VrBindingIcons.Get(kind, variant);
            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (font != null)
            {
                TextMesh letter = Label(go.transform, font, "Letter", VrBindingIcons.DarkLetter(kind, variant) ? Color.black : Color.white, 0.52f);
                letter.anchor = TextAnchor.MiddleCenter;
                letter.alignment = TextAlignment.Center;
                letter.text = VrBindingIcons.Letter(kind, hand);
                float size = VrBindingIcons.LetterSize(kind, variant) / 6.4f;
                letter.transform.localScale = new Vector3(size, size, 1f);
                letter.transform.localPosition = new Vector3(0f, VrBindingIcons.LetterDrop(kind), -0.25f);
            }
            SetLayer(go, layer);
            return go;
        }

        static TextMesh Label(Transform parent, Font font, string name, Color color, float pixels)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            TextMesh t = go.AddComponent<TextMesh>();
            t.font = font;
            t.fontSize = 64;
            t.characterSize = 1f;
            t.anchor = TextAnchor.MiddleLeft;
            t.alignment = TextAlignment.Left;
            t.color = color;
            MeshRenderer r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = font.material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // A line of a TextMesh is about fontSize x characterSize / 10 units tall.
            float k = pixels / 6.4f;
            go.transform.localScale = new Vector3(k, k, 1f);
            return t;
        }

        // Besiege's own font, from a text of the HUD it stands in.
        Font FindFont()
        {
            foreach (TextMesh m in parent.GetComponentsInChildren<TextMesh>(true))
                if (m != null && m.font != null && !VrName.Of(m.gameObject).StartsWith(Prefix)) return m.font;
            return Resources.GetBuiltinResource<Font>("Arial.ttf");
        }

        static void SetLayer(GameObject go, int layer)
        {
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        void Hide()
        {
            for (int h = 0; h < 2; h++)
                if (panels[h] != null && panels[h].Root != null && panels[h].Root.activeSelf) panels[h].Root.SetActive(false);
        }

        /// <summary>Gone when VR stops or the HUD changes.</summary>
        public void Restore()
        {
            for (int h = 0; h < 2; h++)
            {
                if (panels[h] != null && panels[h].Root != null) Object.Destroy(panels[h].Root);
                panels[h] = null;
            }
            parent = null;
        }
    }
}
