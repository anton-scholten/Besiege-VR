using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace BesiegeVR
{
    /// <summary>
    /// A keyboard of the mod's own, a HUD menu (`HUD/VRKeyboard`) the plugin places like any other:
    /// key tiles in Besiege's font, lower case, upper case while Caps Lock is on, Shift for one key.
    ///
    /// Besiege's text fields lose focus on any click outside them, and so does a uGUI field (the
    /// chat), so the game never sees a click on the keyboard: while the pointer is on it the loader
    /// answers no mouse button (`Loader.MouseMuted`), and the keyboard reads the real button itself
    /// with the mute lifted for its own read. Keys are hit in screen pixels by the layout, no
    /// colliders. What a key types reaches every Besiege field through `Input.inputString`
    /// (`Loader.Type`: "\b" deletes, "\n" is enter, as Besiege's own fields read them), and a focused
    /// uGUI field, or the open chat while no other field has the keys, through its own events; Enter
    /// sends the chat (`CanvasInputView`'s controller, as Besiege's own Enter does).
    /// Shown in levels while VR runs; destroyed, and the mouse given back, when VR stops.
    /// </summary>
    public class VrKeyboard
    {
        public const string Name = "VRKeyboard";
        const float Unit = 64f, Gap = 8f, TextPixels = 30f, SmallText = 20f;
        const float RepeatAfter = 0.45f, RepeatEvery = 0.06f;

        // Rows of keys: a label each, wide ones as "LABEL|units".
        static readonly string[][] Rows = {
            new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "BACK|2" },
            new[] { "q", "w", "e", "r", "t", "y", "u", "i", "o", "p", "[", "]", "\\" },
            new[] { "CAPS|1.75", "a", "s", "d", "f", "g", "h", "j", "k", "l", ";", "'", "ENTER|1.75" },
            new[] { "SHIFT|2.25", "z", "x", "c", "v", "b", "n", "m", ",", ".", "/" },
            new[] { "SPACE|7" } };
        const string Plain = "1234567890-=[]\\;',./`";
        const string Shifted = "!@#$%^&*()_+{}|:\"<>?~";

        class Key
        {
            public string Label;
            public Rect Px;            // in the keyboard's pixels, y up, from its middle
            public Transform Look;     // tile and label: grown while hovered, the click box not
            public float Grow;
            public Renderer Tile;
            public TextMesh Text;
        }

        // A hovered key grows by at most this many pixels on each side (wide keys less, in share),
        // and the keyboard keeps that much room round its keys (clear corner marks), so a key grown
        // at its edge never changes the menu's measured rectangle: the plugin moved the menu then.
        const float GrowPixels = 6f, MaxGrow = 1.15f;
        Key hovered;
        bool shown;
        bool menuWas;

        GameObject root;
        Transform hud;
        Camera cam;
        Vector2 screenCentre;     // where the keyboard's middle is on the screen (pixels, y up)
        Material tile, red;
        readonly List<Key> keys = new List<Key>();
        bool caps, shift, wasDown, pressOutside;
        Key held;
        float heldSince, lastRepeat;
        float nextFind;

        static FieldInfo muted;
        static MethodInfo type;
        static readonly object[] typeArgs = new object[2];
        static readonly object boxTrue = true, boxFalse = false;
        static bool lookedLoader;

        bool builtTitle;

        /// <summary>`show`: VR draws a 3D view (a level, the title, the islands); `title` for the
        /// title and the islands, whose HUD is HUD Cam.</summary>
        public void Update(bool show, bool title, uint pad, uint flags, List<KeyCode> machineKeys)
        {
            if (!show)
            {
                Restore();
                return;
            }
            if (root != null && builtTitle != title) Restore();
            if (testShown == null)
            {
                testShown = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_KEYBOARD") ?? "";
                if (testShown.Length > 0) shown = true;
            }
            if (testRayOn == null) testRayOn = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_ONKEYBOARD") ?? "";
            RayOn = shown && ((flags & VrLink.FlagOnKeyboard) != 0 || testRayOn.Length > 0);
            ReadButton(pad, machineKeys);
            if (!shown)
            {
                if (root != null && root.activeSelf)
                {
                    root.SetActive(false);
                    Mute(false);
                    held = null;
                    Hover(null);
                }
                return;
            }
            if (root == null && !Build(title)) return;
            if (!root.activeSelf) root.SetActive(true);
            KeyColliders(RayOn);
            Step();
        }

        static string testShown, testRayOn;

        /// <summary>The plugin's pointing ray is on the keyboard (FlagOnKeyboard): the keyboard shares
        /// game pixels with what lies under it, an important window's top or the fanned bars, and the
        /// mouse's pixel alone took a ray on those for a press on a key. BESIEGEVR_TEST_ONKEYBOARD=1
        /// holds it on, for tests that click with XTest.</summary>
        public static bool RayOn;
        bool collidersOn = true;

        // The keys' colliders (for the hover search) only while the ray is on the keyboard: otherwise
        // they lay over the window under it and took its mouse events.
        void KeyColliders(bool on)
        {
            if (on == collidersOn || root == null) return;
            collidersOn = on;
            foreach (Key k in keys)
                if (k.Look != null && k.Look.parent != null)
                {
                    BoxCollider b = k.Look.parent.GetComponent<BoxCollider>();
                    if (b != null) b.enabled = on;
                }
        }

        void Hover(Key k)
        {
            if (k == hovered) return;
            if (hovered != null && hovered.Look != null)
            {
                hovered.Look.localScale = Vector3.one;
                hovered.Look.localPosition = Vector3.zero;
            }
            hovered = k;
            if (k != null && !wasDown) VrHaptics.Hover();
            if (k != null && k.Look != null)
            {
                k.Look.localScale = new Vector3(k.Grow, k.Grow, 1f);
                k.Look.localPosition = new Vector3(0f, 0f, -3f);
            }
        }

        /// <summary>The keyboard's pane: a level's HUD child, or the title's and islands' (HUD Cam,
        /// reported with "Title_" before it).</summary>
        public static bool IsPane(string name)
        {
            return name == Name || name == "Title_" + Name;
        }

        bool Build(bool title)
        {
            if (Time.unscaledTime < nextFind) return false;
            nextFind = Time.unscaledTime + 2f;
            GameObject h = GameObject.Find(title ? "HUD Cam" : "HUD");
            if (h == null) return false;
            Transform shown = null;
            if (title)
            {
                // The title's HUD Cam has no tools bar: its texts are on the layer its camera draws.
                foreach (TextMesh tm in h.GetComponentsInChildren<TextMesh>(true))
                    if (tm != null && !VrName.Of(tm.gameObject).StartsWith("VRBindings")) { shown = tm.transform; break; }
            }
            else
            {
                Transform top = h.transform.Find("TopBar");
                Renderer r = top != null ? top.GetComponentInChildren<Renderer>(true) : null;
                if (r != null) shown = r.transform;
            }
            if (shown == null) return false;
            int layer = shown.gameObject.layer;
            cam = VrPanes.CameraFor(layer);
            if (cam == null) return false;
            Font font = null;
            foreach (TextMesh m in h.GetComponentsInChildren<TextMesh>(true))
                if (m != null && m.font != null) { font = m.font; break; }
            if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            GameObject play = GameObject.Find("HUD/TopBar/Align (Top Left)/PlayButton/BG");
            // Kept from a level for the title, which has no play button.
            if (play != null && play.GetComponent<Renderer>() != null) tile = play.GetComponent<Renderer>().sharedMaterial;
            Shader sprite = Shader.Find("Sprites/Default");
            if (tile == null && sprite != null)
            {
                tile = new Material(sprite);
                tile.color = new Color(0.09f, 0.1f, 0.1f, 1f);
            }
            if (red == null && sprite != null)
            {
                red = new Material(sprite);
                red.color = new Color(0.86f, 0.16f, 0.27f, 1f);
            }
            hud = h.transform;
            builtTitle = title;

            root = new GameObject(Name);
            root.SetActive(false);
            root.transform.SetParent(hud, false);
            keys.Clear();
            float pitch = Unit + Gap;
            float height = Rows.Length * pitch - Gap;
            for (int r = 0; r < Rows.Length; r++)
            {
                float width = -Gap;
                foreach (string k in Rows[r]) width += Units(k) * Unit + (Units(k) - 1f) * Gap + Gap;
                float x = -width * 0.5f;
                float y = height * 0.5f - Unit * 0.5f - r * pitch;
                foreach (string k in Rows[r])
                {
                    float w = Units(k) * Unit + (Units(k) - 1f) * Gap;
                    keys.Add(MakeKey(k, new Rect(x, y - Unit * 0.5f, w, Unit), font, layer));
                    x += w + Gap;
                }
            }
            Corners(Bounds(), sprite);
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            Place(height);
            root.SetActive(true);
            Relabel();
            VrLog.Info("keyboard: " + keys.Count + " keys at " + screenCentre);
            return true;
        }

        static float Units(string k)
        {
            int bar = k.IndexOf('|');
            return bar < 0 ? 1f : VrSettings.Parse(k.Substring(bar + 1), 1f);
        }

        Key MakeKey(string spec, Rect px, Font font, int layer)
        {
            Key k = new Key();
            int bar = spec.IndexOf('|');
            k.Label = bar < 0 ? spec : spec.Substring(0, bar);
            k.Px = px;
            GameObject key = new GameObject("Key " + k.Label);
            key.transform.SetParent(root.transform, false);
            key.transform.localPosition = new Vector3(px.center.x, px.center.y, 0f);
            // A button to the mod's hover (a collider and a behaviour named as one): the key under
            // the pointer rises in front of the keyboard as other menus' buttons do (VrFanUi).
            BoxCollider box = key.AddComponent<BoxCollider>();
            box.size = new Vector3(px.width, px.height, 1f);
            key.AddComponent<VrKeyButton>();
            GameObject t = new GameObject("Look");
            t.transform.SetParent(key.transform, false);
            k.Look = t.transform;
            k.Grow = Mathf.Min(MaxGrow, 1f + 2f * GrowPixels / Mathf.Max(px.width, px.height));
            t.AddComponent<MeshFilter>().sharedMesh = VrFanUi.RoundedRect(Mathf.RoundToInt(px.width), Mathf.RoundToInt(px.height));
            k.Tile = t.AddComponent<MeshRenderer>();
            k.Tile.sharedMaterial = tile;
            k.Tile.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            GameObject g = new GameObject("Label");
            g.transform.SetParent(t.transform, false);
            g.transform.localPosition = new Vector3(0f, 0f, -2f);
            k.Text = g.AddComponent<TextMesh>();
            k.Text.font = font;
            k.Text.fontSize = 64;
            k.Text.characterSize = 1f;
            k.Text.anchor = TextAnchor.MiddleCenter;
            k.Text.alignment = TextAlignment.Center;
            k.Text.color = Color.white;
            MeshRenderer mr = g.GetComponent<MeshRenderer>();
            mr.sharedMaterial = font.material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // A line of a TextMesh is about fontSize x characterSize / 10 units tall.
            float size = (k.Label.Length > 1 ? SmallText : TextPixels) / 6.4f;
            g.transform.localScale = new Vector3(size, size, 1f);
            return k;
        }

        // Its middle at a spot of the screen no other menu uses (top middle, under the top edge),
        // facing the HUD camera, a unit a pixel.
        void Place(float height)
        {
            screenCentre = new Vector2(Screen.width * 0.5f, Screen.height - 30f - height * 0.5f);
            float depth = cam.nearClipPlane + (cam.farClipPlane - cam.nearClipPlane) * 0.05f;
            Transform t = root.transform;
            t.position = cam.ScreenToWorldPoint(new Vector3(screenCentre.x, screenCentre.y, depth));
            t.rotation = cam.transform.rotation;
            float perPixel = VrFanUi.PerPixel(cam, t.position);
            Vector3 s = hud.lossyScale;
            t.localScale = new Vector3(perPixel / Mathf.Max(1e-6f, Mathf.Abs(s.x)), perPixel / Mathf.Max(1e-6f, Mathf.Abs(s.y)),
                                       perPixel / Mathf.Max(1e-6f, Mathf.Abs(s.z)));
        }

        void Step()
        {
            Vector3 m = Input.mousePosition;
            Key over = null;
            Vector2 local = new Vector2(m.x - screenCentre.x, m.y - screenCentre.y);
            for (int i = 0; i < keys.Count; i++)
                if (keys[i].Px.Contains(local)) { over = keys[i]; break; }
            if (!RayOn) over = null;
            bool onBoard = RayOn && (over != null || Bounds().Contains(local));
            Hover(over);
            bool down = RealButton();
            if (down && !wasDown) pressOutside = !onBoard;
            if (!down) pressOutside = false;
            // The game sees no button while the pointer is on the keyboard, unless the press began
            // elsewhere (a drag carried over it must still end for the game).
            Mute(onBoard && !pressOutside || held != null);

            if (down && !wasDown && over != null)
            {
                held = over;
                heldSince = lastRepeat = Time.unscaledTime;
                Press(over);
            }
            else if (down && held != null && held.Label == "BACK" && Time.unscaledTime - heldSince > RepeatAfter &&
                     Time.unscaledTime - lastRepeat > RepeatEvery)
            {
                lastRepeat = Time.unscaledTime;
                Press(held);
            }
            if (!down) held = null;
            wasDown = down;
            Light();
        }

        // Four clear specks at the corners, GrowPixels out: the keyboard's rectangle as measured.
        void Corners(Rect b, Shader sprite)
        {
            if (sprite == null) return;
            b = Rect.MinMaxRect(b.xMin - GrowPixels, b.yMin - GrowPixels, b.xMax + GrowPixels, b.yMax + GrowPixels);
            Vector3[] v = new Vector3[16];
            Color[] c = new Color[16];
            int[] tri = new int[24];
            for (int i = 0; i < 4; i++)
            {
                float x = (i & 1) == 0 ? b.xMin : b.xMax - 1f, y = (i & 2) == 0 ? b.yMin : b.yMax - 1f;
                v[i * 4] = new Vector3(x, y, 0f);
                v[i * 4 + 1] = new Vector3(x + 1f, y, 0f);
                v[i * 4 + 2] = new Vector3(x, y + 1f, 0f);
                v[i * 4 + 3] = new Vector3(x + 1f, y + 1f, 0f);
                int[] q = { 0, 2, 1, 1, 2, 3 };
                for (int j = 0; j < 6; j++) tri[i * 6 + j] = i * 4 + q[j];
            }
            for (int i = 0; i < 16; i++) c[i] = Color.clear;
            Mesh mesh = new Mesh();
            mesh.vertices = v;
            mesh.colors = c;
            mesh.triangles = tri;
            GameObject g = new GameObject("Corners");
            g.transform.SetParent(root.transform, false);
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = g.AddComponent<MeshRenderer>();
            r.sharedMaterial = new Material(sprite);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>Shown or hidden (the pointing hand's menu button, the test command `keyboard`).</summary>
        public void Toggle()
        {
            shown = !shown;
            VrLog.Info("keyboard " + (shown ? "shown" : "hidden"));
        }

        // The pointing hand's menu button shows and hides the keyboard (the other hand's is Escape,
        // in the plugin); not while the simulating machine has that button mapped as a key.
        void ReadButton(uint pad, List<KeyCode> machineKeys)
        {
            int hand = VrSettings.LeftHanded ? 0 : 1;
            bool menu = VrPad.Held(pad, hand, 5);
            if (menu && !menuWas && !(StatMaster.levelSimulating && machineKeys.Contains(VrPad.Code(hand, 5)))) Toggle();
            menuWas = menu;
        }

        Rect Bounds()
        {
            Rect b = new Rect();
            for (int i = 0; i < keys.Count; i++)
                b = i == 0 ? keys[i].Px : Rect.MinMaxRect(Mathf.Min(b.xMin, keys[i].Px.xMin), Mathf.Min(b.yMin, keys[i].Px.yMin),
                                                           Mathf.Max(b.xMax, keys[i].Px.xMax), Mathf.Max(b.yMax, keys[i].Px.yMax));
            return b;
        }

        void Press(Key k)
        {
            VrHaptics.Key();
            switch (k.Label)
            {
                case "CAPS":
                    caps = !caps;
                    Relabel();
                    return;
                case "SHIFT":
                    shift = !shift;
                    Relabel();
                    return;
                case "BACK":
                    Send('\b');
                    return;
                case "ENTER":
                    Send('\n');
                    return;
                case "SPACE":
                    Send(' ');
                    return;
            }
            Send(Char(k.Label));
            if (shift)
            {
                shift = false;
                Relabel();
            }
        }

        char Char(string label)
        {
            char c = label[0];
            if (char.IsLetter(c)) return caps != shift ? char.ToUpperInvariant(c) : c;
            if (shift)
            {
                int i = Plain.IndexOf(c);
                if (i >= 0) return Shifted[i];
            }
            return c;
        }

        void Relabel()
        {
            foreach (Key k in keys)
                if (k.Label.Length == 1) k.Text.text = Char(k.Label).ToString();
                else k.Text.text = k.Label == "SPACE" ? "" : k.Label;
        }

        void Light()
        {
            foreach (Key k in keys)
            {
                bool on = k == held || (k.Label == "CAPS" && caps) || (k.Label == "SHIFT" && shift);
                Material want = on && red != null ? red : tile;
                if (k.Tile.sharedMaterial != want) k.Tile.sharedMaterial = want;
            }
        }

        // ---- the text's way into the game

        void Send(char c)
        {
            LoaderType(c.ToString());
            InputField field = UiField();
            if (field == null) return;
            if (c == '\n')
            {
                SendChat(field);
                return;
            }
            Event e = new Event();
            e.type = EventType.KeyDown;
            if (c == '\b') e.keyCode = KeyCode.Backspace;
            else e.character = c;
            if (!field.isFocused)
            {
                // The open chat, not focused: its text is set directly.
                if (c == '\b') field.text = field.text.Length > 0 ? field.text.Substring(0, field.text.Length - 1) : "";
                else field.text += c;
                return;
            }
            field.ProcessEvent(e);
            field.ForceLabelUpdate();
        }

        // A focused uGUI field, else the chat while it shows and no other field holds the keys.
        InputField UiField()
        {
            EventSystem es = EventSystem.current;
            GameObject sel = es != null ? es.currentSelectedGameObject : null;
            InputField f = sel != null ? sel.GetComponent<InputField>() : null;
            if (f != null && f.isFocused) return f;
            if (StatMaster.stopHotkeys) return null;   // a Besiege field has the keys
            CanvasInputView chat = Object.FindObjectOfType<CanvasInputView>();
            if (chat == null || !chat.IsVisible) return null;
            return chatField != null ? (InputField)chatField.GetValue(chat) : null;
        }

        static readonly FieldInfo chatField = typeof(CanvasInputView).GetField("inputField", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo chatController = typeof(CanvasInputView).GetField("controller", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly MethodInfo chatReset = typeof(CanvasInputView).GetMethod("ResetInputField", BindingFlags.Instance | BindingFlags.NonPublic);

        // Enter in the chat: what Besiege's own Enter does (CanvasInputView.OnEditComplete).
        void SendChat(InputField field)
        {
            CanvasInputView view = field.GetComponentInParent<CanvasInputView>();
            string text = field.text;
            if (view == null || chatController == null || string.IsNullOrEmpty(text))
            {
                field.onEndEdit.Invoke(text);
                return;
            }
            try
            {
                text = StaticSettings.SanatizeString(text);
                object controller = chatController.GetValue(view);
                MethodInfo handle = controller != null ? controller.GetType().GetMethod("HandleInput") : null;
                if (handle == null || string.IsNullOrEmpty(text)) return;
                handle.Invoke(controller, new object[] { text });
                if (chatReset != null) chatReset.Invoke(view, null);
                VrLog.Info("keyboard: chat sent");
            }
            catch (System.Exception e)
            {
                VrLog.Warn("keyboard: chat: " + (e.InnerException != null ? e.InnerException.Message : e.Message));
            }
        }

        static void FindLoader()
        {
            if (lookedLoader) return;
            lookedLoader = true;
            foreach (Assembly a in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                System.Type t = a.GetType("BesiegeVRLoader.Loader", false);
                if (t == null) continue;
                muted = t.GetField("MouseMuted", BindingFlags.Public | BindingFlags.Static);
                type = t.GetMethod("Type", BindingFlags.Public | BindingFlags.Static);
                break;
            }
            if (muted == null || type == null) VrLog.Warn("keyboard: the loader has no MouseMuted or Type: the keyboard cannot type");
        }

        static bool mutedNow;

        static void Mute(bool on)
        {
            Shield(on);
            FindLoader();
            if (muted == null || on == mutedNow) return;
            mutedNow = on;
            muted.SetValue(null, on ? boxTrue : boxFalse);
        }

        // While the pointer is on the keyboard nothing under its pixels is hovered: an important
        // window lies under it in the game window (the mod list under the keys), and its rows grew
        // and showed their tips under the pointer. Unity's mouse events go to no camera (eventMask 0)
        // and uGUI's raycasters are off; both put back when the pointer leaves. The keyboard needs
        // neither: it hits its keys by its own layout. Switched only on entering and leaving.
        static bool shielded;
        static readonly List<Camera> shieldedCams = new List<Camera>();
        static readonly List<int> shieldedMasks = new List<int>();
        static readonly List<UnityEngine.EventSystems.BaseRaycaster> shieldedRays = new List<UnityEngine.EventSystems.BaseRaycaster>();

        static void Shield(bool on)
        {
            if (on == shielded) return;
            shielded = on;
            if (on)
            {
                foreach (Camera c in Camera.allCameras)
                {
                    if (c == null || c.eventMask == 0) continue;
                    shieldedCams.Add(c);
                    shieldedMasks.Add(c.eventMask);
                    c.eventMask = 0;
                }
                foreach (UnityEngine.EventSystems.BaseRaycaster r in Object.FindObjectsOfType<UnityEngine.EventSystems.BaseRaycaster>())
                {
                    if (r == null || !r.enabled) continue;
                    shieldedRays.Add(r);
                    r.enabled = false;
                }
                return;
            }
            for (int i = 0; i < shieldedCams.Count; i++)
                if (shieldedCams[i] != null && shieldedCams[i].eventMask == 0) shieldedCams[i].eventMask = shieldedMasks[i];
            foreach (UnityEngine.EventSystems.BaseRaycaster r in shieldedRays)
                if (r != null) r.enabled = true;
            shieldedCams.Clear();
            shieldedMasks.Clear();
            shieldedRays.Clear();
        }

        // The mouse's left button as the X server has it, the loader's mute lifted for the read.
        static bool RealButton()
        {
            FindLoader();
            if (muted == null || !mutedNow) return Input.GetMouseButton(0);
            muted.SetValue(null, boxFalse);
            bool down = Input.GetMouseButton(0);
            muted.SetValue(null, boxTrue);
            return down;
        }

        static void LoaderType(string text)
        {
            FindLoader();
            if (type == null) return;
            typeArgs[0] = text;
            typeArgs[1] = Time.frameCount;
            type.Invoke(null, typeArgs);
        }

        // Drawn alone: on a layer no other object is on (VrPreview's, whose objects are active only
        // while it renders), by its own camera with that layer alone. Drawn as the other menus are,
        // with every camera of the interface and the others' renderers hidden, Unity UI windows
        // under it (the multiverse menu, behind the hovered key) and anything left on its layer
        // showed in its picture.
        const int AloneLayer = 31;
        readonly List<Transform> alone = new List<Transform>();

        /// <summary>Whether `t` is the keyboard or a part of it.</summary>
        public bool Owns(Transform t)
        {
            return root != null && t != null && (t == root.transform || t.IsChildOf(root.transform));
        }

        /// <summary>Renders `part` (the keyboard or a raised key of it) alone into `target`, over
        /// black, with no other object of the game.</summary>
        public bool RenderAlone(RenderTexture target, Transform part)
        {
            if (cam == null || part == null || !Owns(part)) return false;
            part.GetComponentsInChildren<Transform>(true, alone);
            if (alone.Count == 0) return false;
            int own = alone[0].gameObject.layer;
            for (int i = 0; i < alone.Count; i++) alone[i].gameObject.layer = AloneLayer;
            int mask = cam.cullingMask;
            CameraClearFlags clear = cam.clearFlags;
            Color back = cam.backgroundColor;
            RenderTexture was = cam.targetTexture;
            cam.cullingMask = 1 << AloneLayer;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.targetTexture = target;
            cam.Render();
            cam.targetTexture = was;
            cam.cullingMask = mask;
            cam.clearFlags = clear;
            cam.backgroundColor = back;
            for (int i = 0; i < alone.Count; i++)
                if (alone[i] != null) alone[i].gameObject.layer = own;
            alone.Clear();
            return true;
        }

        /// <summary>Shown: drawn in a picture of its own every frame.</summary>
        public bool Shown { get { return root != null && root.activeInHierarchy; } }

        public void Restore()
        {
            Mute(false);
            if (root != null) Object.Destroy(root);
            root = null;
            keys.Clear();
            held = null;
            hovered = null;
            wasDown = pressOutside = false;
            collidersOn = true;
            RayOn = false;
        }
    }

    /// <summary>A key of the VR keyboard to the mod's hover search (its type name holds "Button"):
    /// it does nothing itself, the keyboard reads the clicks.</summary>
    public class VrKeyButton : MonoBehaviour
    {
    }
}
