using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The mod's god tools (VrGodTools) as buttons of Besiege's settings fold-out, under its own GOD
    /// group: a copy of that group ("VR GOD", two rows of two) below it, its backing (`BG`) stretched
    /// over them. Each button is a copy of one of Besiege's god buttons with its toggle swapped for
    /// VrGodToggle (a ToggleGodModeButton, so Besiege's red/dark look, click and lock work as for
    /// its own), its icon the mod's own (`BesiegeVR/Icons/god-<tool>.png`, else a level object's `LevelPrefab.icon`) and its tip rewritten. At most one
    /// is on: they set `godTool` in settings.txt. Made once a scene in each fold-out that has a GOD
    /// group (the fanned bar's and Besiege's own), destroyed and the backing put back when VR stops.
    /// </summary>
    public class VrGodButtons
    {
        static readonly string[] Tools = { "bats", "wind", "meteor", "sun" };
        static readonly string[] Names = { "SWORDS", "WIND", "METEOR", "SUN RAY" };
        static readonly string[] Tips = {
            "Both controllers hold swords: hit things",
            "Hold the trigger: wind along the ray",
            "Pull the trigger: a meteor where you point",
            "Hold the trigger: sunlight burns where you point",
        };
        // Level objects whose icons the buttons show; the first found of each list.
        static readonly string[][] Icons = {
            new[] { "Weaponry/ChrushingLog", "Props/Plank" },
            new[] { "Virtual/Wind" },
            new[] { "Foliage & Environment/Asteroid", "Props/BoulderBall" },
            new[] { "Props/Beacon", "Props/LargeTorch" },
        };
        const float Column = 0.5f;          // Besiege's GOD grid: columns and rows this far apart
        const float RowStep = 0.55f;

        class Made
        {
            public GameObject Group;
            public Transform Bg;
            public Vector3 BgPos, BgScale;
        }

        readonly List<Made> made = new List<Made>();
        int scene = -1;

        static readonly bool trace = System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_GOD") != null;
        float nextTrace;

        public void Update()
        {
            if (trace && Time.unscaledTime > nextTrace)
            {
                nextTrace = Time.unscaledTime + 3f;
                Trace();
            }
            if (Application.loadedLevel == scene) return;
            Restore();
            scene = Application.loadedLevel;
            GameObject hud = GameObject.Find("HUD");
            if (hud == null) return;
            // Every GOD group under the HUD with Besiege's god buttons (a walk, once a scene).
            List<Transform> gods = new List<Transform>();
            Find(hud.transform, gods);
            for (int i = 0; i < gods.Count; i++) Make(gods[i]);
        }

        // BESIEGEVR_TRACE_GOD: each VR GOD button's click area on the screen, and what a ray from
        // its camera through that point meets first.
        void Trace()
        {
            for (int i = 0; i < made.Count; i++)
            {
                if (made[i].Group == null || !made[i].Group.activeInHierarchy) continue;
                foreach (Collider c in made[i].Group.GetComponentsInChildren<Collider>(false))
                {
                    Camera cam = VrPanes.CameraFor(c.gameObject.layer);
                    if (cam == null) continue;
                    Vector3 sp = cam.WorldToScreenPoint(c.bounds.center);
                    RaycastHit hit;
                    string first = Physics.Raycast(cam.ScreenPointToRay(sp), out hit, 1000f, cam.cullingMask)
                        ? VrCommands.PathOf(hit.collider.transform) : "nothing";
                    VrLog.Info("god trace: " + VrCommands.PathOf(c.transform) + " at " + sp.x.ToString("F0") + "," + (Screen.height - sp.y).ToString("F0")
                        + " (top-left) screen " + Screen.width + "x" + Screen.height + " cam " + cam.name + " hits " + first);
                }
            }
        }

        static void Find(Transform t, List<Transform> found)
        {
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                if (c.name == "GOD" && c.Find("INFINITE AMMO") != null && c.parent.Find("BG") != null) found.Add(c);
                else Find(c, found);
            }
        }

        void Make(Transform god)
        {
            Transform panel = god.parent;
            Transform bg = panel.Find("BG");
            // The template: one of Besiege's god buttons (its group: BUTTON, Tooltip, Icon).
            Transform template = god.Find("INFINITE AMMO");
            Transform heading = null;
            for (int i = 0; i < god.childCount; i++)
                if (god.GetChild(i).GetComponent<TextMesh>() != null) heading = god.GetChild(i);
            if (template == null || heading == null) return;

            // Where Besiege's grid ends, in the panel's space: its lowest button's bottom.
            float lowest = float.MaxValue, half = 0.3f;
            for (int i = 0; i < god.childCount; i++)
            {
                Transform c = god.GetChild(i);
                if (c == heading || c.Find("BUTTON") == null && c.Find(" BUTTON") == null && c.Find("CANNON BUTTON") == null) continue;
                lowest = Mathf.Min(lowest, c.localPosition.y);
            }
            if (lowest == float.MaxValue) return;
            float headingAbove = heading.localPosition.y - template.localPosition.y;

            GameObject group = new GameObject("VR GOD");
            group.layer = god.gameObject.layer;
            group.transform.SetParent(panel, false);
            // Heading, then two rows: the group's origin is placed so its heading sits a row's
            // gap under Besiege's last row.
            float top = god.localPosition.y + lowest - half - 0.12f;
            float originY = top - (headingAbove + template.localPosition.y) - 0.2f;
            group.transform.localPosition = new Vector3(god.localPosition.x, originY, god.localPosition.z);
            group.transform.localRotation = god.localRotation;
            group.transform.localScale = god.localScale;

            GameObject head = (GameObject)Object.Instantiate(heading.gameObject);
            head.name = "VR GOD";
            head.transform.SetParent(group.transform, false);
            head.transform.localPosition = heading.localPosition;
            head.transform.localRotation = heading.localRotation;
            head.transform.localScale = heading.localScale;
            StripLocalisation(head);
            TextMesh headText = head.GetComponent<TextMesh>();
            if (headText != null) headText.text = "VR GOD";

            Dictionary<string, Texture> icons = IconTextures();
            float firstRow = template.localPosition.y;
            for (int k = 0; k < Tools.Length; k++)
            {
                GameObject b = (GameObject)Object.Instantiate(template.gameObject);
                b.name = Names[k];
                b.transform.SetParent(group.transform, false);
                b.transform.localRotation = template.localRotation;
                b.transform.localScale = template.localScale;
                b.transform.localPosition = new Vector3((k % 2 == 0 ? -0.5f : 0.5f) * Column, firstRow - (k / 2) * RowStep, template.localPosition.z);
                Dress(b.transform, k, icons);
            }
            group.SetActive(true);

            Made m = new Made();
            m.Group = group;
            m.Bg = bg;
            m.BgPos = bg.localPosition;
            m.BgScale = bg.localScale;
            made.Add(m);
            // The backing reaches the new group's last row: its bottom edge moves, its top stays.
            float bottom = originY + firstRow - RowStep - half - 0.1f;
            float sy = bg.localScale.y;   // Besiege's is negative (flipped); the size is its magnitude
            float topEdge = bg.localPosition.y + Mathf.Abs(sy) * 0.5f;
            if (bottom < bg.localPosition.y - Mathf.Abs(sy) * 0.5f)
            {
                float height = topEdge - bottom;
                bg.localScale = new Vector3(bg.localScale.x, Mathf.Sign(sy) * height, bg.localScale.z);
                bg.localPosition = new Vector3(bg.localPosition.x, topEdge - height * 0.5f, bg.localPosition.z);
            }
            VrLog.Info("god buttons: added under " + VrName.Of(panel.gameObject) + " (backing to " + bottom.ToString("F2") + ")");
        }

        static readonly string[] ScalerFields = { "startScale", "normalScale", "overScale", "pressedScale" };

        /// <summary>One copied god button made the k-th tool's: toggle, icon and tip.</summary>
        static void Dress(Transform b, int k, Dictionary<string, Texture> icons)
        {
            ToggleGodModeButton old = b.GetComponentInChildren<ToggleGodModeButton>(true);
            if (old != null)
            {
                GameObject at = old.gameObject;
                Material red = old.redMaterial, dark = old.darkMaterial;
                GameObject lockIcon = old.lockIcon;
                Renderer rendy = old.rendy != null ? old.rendy : at.GetComponent<Renderer>();
                bool active = at.activeSelf;
                at.SetActive(false);   // the new toggle's OnEnable runs once it has its materials
                Object.DestroyImmediate(old);
                VrGodToggle t = at.AddComponent<VrGodToggle>();
                t.Tool = Tools[k];
                t.redMaterial = red;
                t.darkMaterial = dark;
                t.lockIcon = lockIcon;
                t.rendy = rendy;
                at.SetActive(active);
            }
            Transform icon = b.Find("Icon");
            Texture tex;
            Texture2D own = OwnIcon(k);
            if (icon != null && own != null)
            {
                // The mod's own glyph (BesiegeVR/Icons), white on clear like Besiege's. At the
                // template's size it came out two thirds as large as theirs. Grown, and its rest
                // size with it: a hover scaler (ScaleOnMouseOver's private startScale, kept from
                // Awake) put three of the four back to the template's size.
                Renderer r = icon.GetComponent<Renderer>();
                if (r != null && r.sharedMaterial != null)
                {
                    const float grow = 1.56f;   // 1.2 times the 1.3 that matched Besiege's glyphs (2 and 1.5 were too large)
                    icon.localScale = new Vector3(icon.localScale.x * grow, icon.localScale.y * grow, icon.localScale.z);
                    // The button's own ScaleOnMouseOver scales the icon (objToScale) and, with
                    // absoluteScale, eases it back to its startScale every frame: grown on the icon
                    // alone, the icon stayed at the template's size.
                    foreach (MonoBehaviour mb in b.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (mb == null) continue;
                        if (mb.transform != icon)
                        {
                            ScaleOnMouseOver so = mb as ScaleOnMouseOver;
                            if (so == null || so.objToScale != icon) continue;
                        }
                        // Awake keeps the hovered and pressed sizes too, worked out from startScale.
                        foreach (string f in ScalerFields)
                        {
                            System.Reflection.FieldInfo rest = mb.GetType().GetField(f,
                                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                            if (rest == null || rest.FieldType != typeof(Vector3)) continue;
                            Vector3 v = (Vector3)rest.GetValue(mb);
                            rest.SetValue(mb, new Vector3(v.x * grow, v.y * grow, v.z));
                        }
                    }
                    Material m = new Material(r.sharedMaterial);
                    m.mainTexture = own;
                    m.mainTextureScale = Vector2.one;
                    m.mainTextureOffset = Vector2.zero;
                    r.sharedMaterial = m;
                }
            }
            else if (icon != null && icons.TryGetValue(Tools[k], out tex) && tex != null)
            {
                Renderer r = icon.GetComponent<Renderer>();
                if (r != null && r.sharedMaterial != null)
                {
                    Material m = new Material(r.sharedMaterial);
                    m.mainTexture = tex;
                    m.mainTextureScale = Vector2.one;
                    m.mainTextureOffset = Vector2.zero;
                    r.sharedMaterial = m;
                    // A level object's icon fills its square; Besiege's glyphs are drawn smaller.
                    icon.localScale = new Vector3(0.36f, 0.36f, icon.localScale.z);
                }
            }
            // The tip: the first line the name, the second what it does.
            List<TextMesh> lines = new List<TextMesh>();
            Transform tip = b.Find("Tooltip");
            if (tip == null) tip = b.Find("Tooltip (off)");
            if (tip != null)
                for (int i = 0; i < tip.childCount; i++)
                {
                    TextMesh text = tip.GetChild(i).GetComponent<TextMesh>();
                    if (text == null) continue;
                    StripLocalisation(text.gameObject);
                    lines.Add(text);
                }
            if (lines.Count > 0) lines[0].text = Names[k];
            if (lines.Count > 1) lines[1].text = Tips[k];
        }

        static void StripLocalisation(GameObject g)
        {
            foreach (MonoBehaviour mb in g.GetComponents<MonoBehaviour>())
                if (mb != null && mb.GetType().ToString().StartsWith("Localisation")) Object.DestroyImmediate(mb);
        }

        // The mod's icons, one per tool in Tools' order, read once: BesiegeVR/Icons/god-<tool>.png.
        static readonly Texture2D[] ownIcons = new Texture2D[4];
        static readonly bool[] ownTried = new bool[4];

        static Texture2D OwnIcon(int k)
        {
            if (k < 0 || k >= ownIcons.Length) return null;
            if (ownTried[k]) return ownIcons[k];
            ownTried[k] = true;
            string dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath), "BesiegeVR");
            string file = System.IO.Path.Combine(System.IO.Path.Combine(dir, "Icons"), "god-" + Tools[k] + ".png");
            try
            {
                if (!System.IO.File.Exists(file)) return null;
                Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!t.LoadImage(System.IO.File.ReadAllBytes(file)))
                {
                    Object.Destroy(t);
                    return null;
                }
                t.wrapMode = TextureWrapMode.Clamp;
                t.name = "god-" + Tools[k];
                Object.DontDestroyOnLoad(t);
                ownIcons[k] = t;
            }
            catch (System.Exception e)
            {
                VrLog.Info("god buttons: icon " + file + " not read: " + e.Message);
            }
            return ownIcons[k];
        }

        static Dictionary<string, Texture> IconTextures()
        {
            Dictionary<string, Texture> found = new Dictionary<string, Texture>();
            PrefabMaster master = Object.FindObjectOfType<PrefabMaster>();
            Transform prefabs = master != null ? master.transform.Find("OBJECTS/Prefabs") : null;
            if (prefabs == null) return found;
            for (int k = 0; k < Tools.Length; k++)
                for (int i = 0; i < Icons[k].Length; i++)
                {
                    Transform t = prefabs.Find(Icons[k][i]);
                    LevelPrefab lp = t != null ? t.GetComponent<LevelPrefab>() : null;
                    if (lp == null || lp.icon == null) continue;
                    found[Tools[k]] = lp.icon;
                    break;
                }
            return found;
        }

        public void Restore()
        {
            for (int i = 0; i < made.Count; i++)
            {
                Made m = made[i];
                if (m.Group != null) Object.Destroy(m.Group);
                if (m.Bg != null)
                {
                    m.Bg.localPosition = m.BgPos;
                    m.Bg.localScale = m.BgScale;
                }
            }
            made.Clear();
            scene = -1;
        }
    }

    /// <summary>A VR god tool's button: on while settings.txt's `godTool` is its tool.</summary>
    public class VrGodToggle : ToggleGodModeButton
    {
        public string Tool;
        bool shown;

        public override string GetModeName()
        {
            return "BesiegeVR_" + Tool;
        }

        public override bool IsRuleOn()
        {
            return VrSettings.GodTool == Tool;
        }

        public override void ToggleRule(bool toggle)
        {
            string want = toggle ? Tool : (VrSettings.GodTool == Tool ? "off" : VrSettings.GodTool);
            if (want == VrSettings.GodTool) return;
            VrSettings.GodTool = want;
            VrSettings.Save();
            VrLog.Info("god tool: " + want);
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            shown = IsRuleOn();
        }

        void Update()
        {
            // Another of these switched on turns this one off: show it.
            bool on = IsRuleOn();
            if (on == shown || rendy == null) return;
            shown = on;
            UpdateVisual();
        }
    }
}
