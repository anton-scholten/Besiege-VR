using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Selectors;

namespace BesiegeVR
{
    /// <summary>
    /// While the player's machine simulates, a menu of every key mapped on it (`HUD/MachineKeys`,
    /// found and placed by VrPanes and the plugin like any HUD menu). Each key is Besiege's own key
    /// cap from the block mapper (a copy of a `KeySelectorExtender`, its `myKey` set and its
    /// `UpdateVisual` run, so numpad keys, arrows and mouse buttons show as the mapper shows them),
    /// its behaviours switched off and its colliders removed; a click box of the mod's own
    /// (`VrKeyCap`) holds the key down in the game (`VrGameKeys.Set`) while the trigger is held on it.
    /// Rows of at most `Columns`. Built when the simulation starts, destroyed when it stops or VR does.
    /// </summary>
    public class VrKeyMenu
    {
        public const string Name = "MachineKeys";
        const int Columns = 6;
        const float CapPixels = 84f, GapPixels = 26f;

        GameObject root;
        bool wasSimulating;
        KeySelectorExtender template;
        Material tile, red;
        int templateScene = -1;
        static readonly MethodInfo updateVisual = typeof(KeySelectorExtender).GetMethod("UpdateVisual", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        readonly List<KeyCode> keys = new List<KeyCode>();
        /// <summary>The keys mapped on the simulating machine (empty while building).</summary>
        public List<KeyCode> Keys { get { return wasSimulating ? keys : None; } }
        static readonly List<KeyCode> None = new List<KeyCode>();
        readonly List<Renderer> rends = new List<Renderer>();

        public void Update()
        {
            bool sim = StatMaster.levelSimulating && !StatMaster.isMainMenu;
            if (sim == wasSimulating && (root != null || !sim)) return;
            if (sim && !wasSimulating) Build();
            if (!sim) Restore();
            wasSimulating = sim;
        }

        void Build()
        {
            Restore();
            Machine machine = Machine.Active();
            GameObject hud = GameObject.Find("HUD");
            if (machine == null || hud == null) return;
            keys.Clear();
            foreach (BlockBehaviour b in machine.BuildingBlocks)
            {
                if (b == null) continue;
                foreach (MKey k in b.KeyList)
                {
                    if (k == null || k.isEmulator || k.Ignored) continue;
                    for (int i = 0; i < k.KeysCount; i++)
                    {
                        KeyCode c = k.GetKey(i);
                        if (c != KeyCode.None && !keys.Contains(c)) keys.Add(c);
                    }
                }
            }
            // BESIEGEVR_TEST_KEYMENU=Keypad4,UpArrow,...: these keys instead of the machine's.
            string test = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_KEYMENU");
            if (!string.IsNullOrEmpty(test))
            {
                keys.Clear();
                foreach (string name in test.Split(','))
                    try
                    {
                        keys.Add((KeyCode)System.Enum.Parse(typeof(KeyCode), name.Trim()));
                    }
                    catch (System.Exception)
                    {
                        VrLog.Warn("machine keys: no key " + name);
                    }
            }
            if (keys.Count == 0)
            {
                VrLog.Info("machine keys: none mapped");
                return;
            }
            if (template == null || templateScene != Application.loadedLevel)
            {
                templateScene = Application.loadedLevel;
                template = null;
                KeySelectorExtender[] all = Resources.FindObjectsOfTypeAll<KeySelectorExtender>();
                foreach (KeySelectorExtender e in all)
                    if (e != null && (template == null || (e.GetType() == typeof(KeySelectorExtender) && template.GetType() != typeof(KeySelectorExtender))))
                        template = e;
                string seen = "";
                for (int i = 0; i < all.Length && i < 8; i++) seen += " " + all[i].GetType().Name + ":" + all[i].name;
                VrLog.Info("machine keys: " + all.Length + " key caps loaded" + seen);
                // The fanned bars' tile (the play button's own backing), and Besiege's red for a held key.
                GameObject play = GameObject.Find("HUD/TopBar/Align (Top Left)/PlayButton/BG");
                tile = play != null && play.GetComponent<Renderer>() != null ? play.GetComponent<Renderer>().sharedMaterial : null;
                if (red == null)
                {
                    Shader sprite = Shader.Find("Sprites/Default");
                    if (sprite != null)
                    {
                        red = new Material(sprite);
                        red.color = new Color(0.86f, 0.16f, 0.27f, 1f);
                    }
                }
                VrLog.Info("machine keys: tile " + (tile != null ? tile.name : "not found") + ", red " + (red != null ? "made" : "no shader"));
            }
            if (template == null)
            {
                VrLog.Warn("machine keys: no key cap to copy");
                return;
            }
            // The HUD's camera and layer: a fanned bar's.
            Transform top = hud.transform.Find("TopBar");
            // (its root is on a layer no camera draws; its buttons' renderers are on the HUD's).
            Renderer shown = top != null ? top.GetComponentInChildren<Renderer>() : null;
            int layer = shown != null ? shown.gameObject.layer : 13;
            Camera cam = VrPanes.CameraFor(layer);
            if (cam == null)
            {
                foreach (Camera c in Camera.allCameras)
                    if ((c.cullingMask & (1 << layer)) != 0 && c.orthographic) cam = c;
            }
            if (cam == null)
            {
                VrLog.Warn("machine keys: no camera draws layer " + layer);
                return;
            }

            root = new GameObject(Name);
            root.SetActive(false);
            root.layer = layer;
            root.transform.SetParent(hud.transform, false);
            int rows = (keys.Count + Columns - 1) / Columns, cols = Mathf.Min(keys.Count, Columns);
            float step = CapPixels + GapPixels;
            // On the screen's right, middle height; nearer the camera than the rest of the HUD.
            Vector2 centre = new Vector2(Screen.width * 0.82f, Screen.height * 0.5f);
            float depth = cam.nearClipPlane + (cam.farClipPlane - cam.nearClipPlane) * 0.05f;
            for (int i = 0; i < keys.Count; i++)
            {
                int row = i / Columns, col = i % Columns;
                int inRow = row < rows - 1 ? cols : keys.Count - row * Columns;
                Vector2 px = centre + new Vector2((col - (inRow - 1) * 0.5f) * step, ((rows - 1) * 0.5f - row) * step);
                MakeCap(keys[i], cam, layer, cam.ScreenToWorldPoint(new Vector3(px.x, px.y, depth)));
            }
            root.SetActive(true);
            // UpdateVisual once active (the cap's own Awake has run).
            foreach (VrKeyCap cap in root.GetComponentsInChildren<VrKeyCap>(true)) cap.Show(updateVisual);
            VrLog.Info("machine keys: " + keys.Count + " keys, " + rows + " rows");
        }

        void MakeCap(KeyCode key, Camera cam, int layer, Vector3 at)
        {
            GameObject g = (GameObject)Object.Instantiate(template.gameObject);
            g.name = "Key " + key;
            KeySelectorExtender ext = g.GetComponent<KeySelectorExtender>();
            ext.myKey = key;
            VrPad.AddCap(ext);
            if (ext.trashButton != null) ext.trashButton.gameObject.SetActive(false);
            foreach (Collider c in g.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
            foreach (Transform t in g.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            g.transform.SetParent(root.transform, false);
            g.transform.rotation = cam.transform.rotation;
            g.transform.position = at;
            g.transform.localScale = Vector3.one;
            g.SetActive(true);   // the mapper's caps are kept inactive; under the inactive root it wakes with it
            VrKeyCap cap = g.AddComponent<VrKeyCap>();
            cap.Key = key;
            cap.Extender = ext;
            cap.Cam = cam;
            cap.Pixels = CapPixels;
            cap.Tile = tile;
            cap.Red = red;
        }

        public void Restore()
        {
            if (root != null)
            {
                foreach (VrKeyCap cap in root.GetComponentsInChildren<VrKeyCap>(true)) cap.Release();
                Object.Destroy(root);
            }
            root = null;
            wasSimulating = false;
        }
    }

    /// <summary>One key of the machine keys menu: held down in the game while clicked.</summary>
    public class VrKeyCap : MonoBehaviour
    {
        public KeyCode Key;
        public KeySelectorExtender Extender;
        public Camera Cam;
        public float Pixels;
        public Material Tile;   // the fanned bars' tile
        public Material Red;    // Besiege's red, while the key is held
        Renderer back;          // the rounded tile behind the key
        bool down, lit = true;

        // Besiege's look for the key, then the cap sized to `Pixels` on the screen, its behaviours off
        // and a click box round what it draws.
        public void Show(MethodInfo updateVisual)
        {
            try
            {
                if (updateVisual != null && Extender != null) updateVisual.Invoke(Extender, null);
            }
            catch (System.Exception e)
            {
                VrLog.Warn("machine keys: " + Key + ": " + (e.InnerException != null ? e.InnerException.Message : e.Message));
            }
            foreach (MonoBehaviour b in GetComponentsInChildren<MonoBehaviour>(true))
                if (b != this && b.GetType().Name != "DynamicText") b.enabled = false;
            // Measured by the cap itself (its own renderer, the key's background): with every part
            // in, an arrow's or mouse button's cap measured far wider and shrank to a dot.
            Bounds bounds = new Bounds();
            Renderer own = GetComponent<Renderer>();
            bool any = own != null;
            if (any) bounds = own.bounds;
            if (any && Cam != null)
            {
                float wide = Mathf.Abs(Cam.WorldToScreenPoint(bounds.max).x - Cam.WorldToScreenPoint(bounds.min).x);
                if (wide > 1f) transform.localScale *= Pixels / wide;
                bounds.center = transform.position + (bounds.center - transform.position) * (Pixels / Mathf.Max(wide, 1f));
                bounds.size *= Pixels / Mathf.Max(wide, 1f);
            }
            // Like a fanned bar's button: no cap of its own (its red background, its Background child
            // and its shadow are switched off), the bars' rounded dark tile behind the key's symbol,
            // red while the key is held (from here or the keyboard). Only the material changes,
            // never the size: a cap grown on hover changed the menu's measured rectangle, and the
            // menu moved and changed size under the pointer.
            Transform background = transform.Find("Background"), shadow = transform.Find("Shadow");
            if (own != null) own.enabled = false;
            if (background != null && background.GetComponent<Renderer>() != null) background.GetComponent<Renderer>().enabled = false;
            if (shadow != null && shadow.GetComponent<Renderer>() != null) shadow.GetComponent<Renderer>().enabled = false;
            if (any && Cam != null && Tile != null)
            {
                GameObject t = new GameObject("VR tile");
                t.layer = gameObject.layer;
                t.transform.SetParent(transform, false);
                t.AddComponent<MeshFilter>().sharedMesh = VrFanUi.RoundedRect(Mathf.RoundToInt(Pixels), Mathf.RoundToInt(Pixels));
                back = t.AddComponent<MeshRenderer>();
                back.sharedMaterial = Tile;
                // Behind everything the key draws, at its middle, facing the camera, a pixel a unit.
                float far = Cam.WorldToScreenPoint(bounds.center).z;
                foreach (Renderer r in GetComponentsInChildren<Renderer>(false))
                    if (r != back && r.enabled) far = Mathf.Max(far, Cam.WorldToScreenPoint(r.bounds.center).z);
                Vector3 sc = Cam.WorldToScreenPoint(bounds.center);
                Vector3 centre = Cam.ScreenToWorldPoint(new Vector3(sc.x, sc.y, far + 0.2f));
                float perPixel = VrFanUi.PerPixel(Cam, centre);
                t.transform.position = centre;
                t.transform.rotation = Cam.transform.rotation;
                Vector3 lossy = transform.lossyScale;
                t.transform.localScale = new Vector3(perPixel / Mathf.Max(1e-6f, Mathf.Abs(lossy.x)), perPixel / Mathf.Max(1e-6f, Mathf.Abs(lossy.y)), 1f);
            }
            ShowPadIcon(bounds, any);
            Light(false);
            BoxCollider box = gameObject.AddComponent<BoxCollider>();
            if (any)
            {
                Vector3 size = transform.InverseTransformVector(bounds.size);
                box.center = transform.InverseTransformPoint(bounds.center);
                box.size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Max(Mathf.Abs(size.z), 0.01f));
            }
        }

        // A controller input's key shows that input's picture, as the bindings panels do (the trigger,
        // the stick pushed up...), in place of the cap's text ("RU") or Besiege's gamepad face icon.
        void ShowPadIcon(Bounds bounds, bool any)
        {
            int kind, variant, hand;
            if (!any || Cam == null || back == null || !VrBindings.PadIcon(Key, out kind, out variant, out hand)) return;
            // Besiege's font, from a text of the HUD (the caps draw theirs through DynamicText).
            if (font == null)
                foreach (TextMesh m in transform.root.GetComponentsInChildren<TextMesh>(true))
                    if (m != null && m.font != null) { font = m.font; break; }
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                if (r != back) r.enabled = false;
            Transform tile = back.transform;
            GameObject icon = VrBindings.MakeIcon(transform, font, kind, variant, hand, 1f, gameObject.layer);
            // On the tile, a little nearer the camera, its size a share of the tile's.
            icon.transform.position = tile.position - Cam.transform.forward * 0.1f;
            icon.transform.rotation = tile.rotation;
            Vector3 lossy = transform.lossyScale;
            float perPixel = VrFanUi.PerPixel(Cam, tile.position);
            float wide = Pixels * IconShare * perPixel;
            icon.transform.localScale = new Vector3(wide / Mathf.Max(1e-6f, Mathf.Abs(lossy.x)), wide / Mathf.Max(1e-6f, Mathf.Abs(lossy.y)), 1f);
        }

        const float IconShare = 0.62f;
        static Font font;

        void Light(bool on)
        {
            if (on == lit) return;
            lit = on;
            if (back != null) back.sharedMaterial = on && Red != null ? Red : Tile;
        }

        void OnMouseDown()
        {
            if (down) return;
            down = true;
            VrGameKeys.Set(Key, true);
        }

        void OnMouseUp() { Release(); }

        void Update()
        {
            if (down && !Input.GetMouseButton(0)) Release();
            Light(down || Input.GetKey(Key));
        }

        public void Release()
        {
            if (!down) return;
            down = false;
            VrGameKeys.Set(Key, false);
        }

        void OnDisable() { Release(); }
    }
}
