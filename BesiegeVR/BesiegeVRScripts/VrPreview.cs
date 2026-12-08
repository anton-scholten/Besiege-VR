using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The hovered block or level object as a turning 3D model, in stereo, in front of its button.
    ///
    /// A copy of the item's meshes (no scripts, no colliders) is drawn twice, once from each eye's
    /// position, through the quad the plugin shows it on (an off-axis frustum through the quad's
    /// corners), each into its own tile. The plugin shows each tile to its eye only, at that quad
    /// (lift 4), and reports where the quad is (VrLink.Preview*). Drawn into the eyes instead, it
    /// would trail head and hand by a game frame, as the controllers did; as quad layers the
    /// runtime places it every display frame.
    /// </summary>
    public class VrPreview
    {
        public const string LeftName = "Model_L";
        public const string RightName = "Model_R";
        const int Layer = 31;            // drawn only by this camera, and only while it renders
        const float Spin = 40f;          // degrees a second
        const float SizeOfButton = 2f;   // the quad, in button sizes

        GameObject root;      // inactive except while rendering
        Transform spinner;    // turns; the model inside it is centred and scaled
        Camera camera;
        Object source;        // what the model is a copy of
        Object sourceLook;    // the skin it was copied with (the icon's mesh, then its texture)
        static readonly MaterialPropertyBlock props = new MaterialPropertyBlock();

        static Object Look(Object found, Transform from)
        {
            if (!(found is BlockButtonControl) || from == null) return null;
            Renderer r = from.GetComponent<Renderer>();
            if (r != null)
            {
                r.GetPropertyBlock(props);
                Texture t = props.GetTexture("_MainTex");
                if (t != null) return t;
            }
            MeshFilter f = from.GetComponent<MeshFilter>();
            return f != null ? f.sharedMesh : null;
        }
        readonly RenderTexture[] textures = new RenderTexture[2];
        bool drawn;

        string parent = "";
        Rect rect;
        bool loggedSkip, loggedDraw;

        public bool Active
        {
            get { return root != null && parent.Length > 0; }
        }

        /// <summary>The picture for a pane, when it is one of the model's halves and has been drawn.</summary>
        public RenderTexture Texture(string pane)
        {
            if (!drawn || !Active) return null;
            if (pane == LeftName) return textures[0];
            if (pane == RightName) return textures[1];
            return null;
        }

        /// <summary>
        /// Picks the hovered item from this frame's raised parts and adds the model's two panes.
        /// </summary>
        public void Update(List<VrFanUi.Raised> raised, List<VrPane> panes)
        {
            VrFanUi.Raised hover = null;
            Object found = null;
            Transform from = null;
            Quaternion turn = Quaternion.identity;
            foreach (VrFanUi.Raised r in raised)
            {
                if (r.Kind != "hover" || r.Keep.Count == 0 || r.Keep[0] == null) continue;
                if (Find(r.Keep[0], out found, out from, out turn))
                {
                    hover = r;
                    break;
                }
            }
            if (hover == null)
            {
                parent = "";
                return;
            }
            // A block's icon takes the skin picked for it (BlockButtonControl.SetMesh, and its
            // texture through a property block): a new skin is a new model.
            Object look = Look(found, from);
            if (found != source || look != sourceLook)
            {
                Build(found, from, turn);
                sourceLook = look;
                if (System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_HOVER") != null)
                    VrLog.Info("preview: " + VrName.Of(from) + " as " + (look != null ? look.name : "its own look"));
            }
            if (root == null)
            {
                parent = "";
                return;
            }
            parent = hover.Parent;
            float side = Mathf.Max(hover.Rect.width, hover.Rect.height) * SizeOfButton;
            side = Mathf.Ceil(side / 64f) * 64f;   // one tile size for every button: no repacking
            Vector2 c = hover.Rect.center;
            rect = new Rect(c.x - side * 0.5f, c.y - side * 0.5f, side, side);
            for (int e = 0; e < 2; e++)
            {
                VrPane p = new VrPane();
                p.Name = e == 0 ? LeftName : RightName;
                p.Rect = rect;
                p.Lift = 4;
                p.Parent = parent;
                p.SeeThrough = true;
                p.OwnPicture = true;
                p.EyeOnly = e + 1;
                panes.Add(p);
            }
        }

        // What a hovered button shows: a block's own icon model, or a level object's prefab.
        static bool Find(Transform button, out Object found, out Transform from, out Quaternion turn)
        {
            found = null;
            from = null;
            turn = Quaternion.identity;
            BlockButtonControl block = button.GetComponentInParent<BlockButtonControl>();
            if (block != null && block.myRenderer != null)
            {
                // The icon is the block's model, already turned to show it well (<Icon> in its XML).
                found = block;
                from = block.myRenderer.transform;
                turn = from.localRotation;
                return true;
            }
            LevelPrefabButton level = button.GetComponentInParent<LevelPrefabButton>();
            if (level != null && level.prefab != null)
            {
                found = level.prefab;
                from = level.prefab.hasCustomGhost && level.prefab.ghostPrefab != null
                    ? level.prefab.ghostPrefab.transform : level.prefab.transform;
                return true;
            }
            return false;
        }

        void Build(Object found, Transform from, Quaternion turn)
        {
            Clear();
            source = found;
            root = new GameObject("BesiegeVR preview");
            Object.DontDestroyOnLoad(root);
            root.SetActive(false);
            root.transform.position = new Vector3(0f, -10000f, 0f);

            spinner = new GameObject("spin").transform;
            spinner.SetParent(root.transform, false);
            Transform model = new GameObject("model").transform;
            model.SetParent(spinner, false);
            Transform copy = Copy(from, model, false);
            if (model.GetComponentsInChildren<MeshFilter>(true).Length == 0)
            {
                // Nothing shown on the prefab itself: the game switches some parts on when it
                // places the object. Take them all.
                Object.Destroy(copy.gameObject);
                copy.SetParent(null);
                copy = Copy(from, model, true);
            }
            copy.localPosition = Vector3.zero;
            copy.localRotation = turn;
            copy.localScale = from.localScale;

            // Centred on the spinner, its largest extent 1: Draw scales it to the quad.
            Bounds b;
            if (!MeshBounds(model, out b) || b.size.magnitude < 1e-5f)
            {
                string kinds = "";
                foreach (Component c in from.GetComponentsInChildren<Component>(true))
                    if (c is Renderer || c is LODGroup) kinds += " " + c.name + ":" + c.GetType().Name.Replace("UnityEngine.", "");
                VrLog.Info("preview: nothing to draw in " + from.name + (kinds.Length > 0 ? ", has" + kinds : ", no renderers"));
                Clear();
                source = found;   // tried: not again every frame
                return;
            }
            float scale = 1f / Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            model.localScale = Vector3.one * scale;
            model.localPosition = -b.center * scale;

            GameObject light = new GameObject("light");
            light.transform.SetParent(root.transform, false);
            light.transform.localRotation = Quaternion.Euler(40f, -30f, 0f);
            Light l = light.AddComponent<Light>();
            l.type = LightType.Directional;
            l.intensity = 1f;
            l.shadows = LightShadows.None;

            GameObject cam = new GameObject("camera");
            cam.transform.SetParent(root.transform, false);
            camera = cam.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            camera.cullingMask = 1 << Layer;
            camera.renderingPath = RenderingPath.Forward;
            camera.hdr = false;
            camera.useOcclusionCulling = false;
        }

        // Meshes and materials only: nothing of the game's runs on the copy.
        static Transform Copy(Transform from, Transform under, bool all)
        {
            GameObject g = new GameObject(from.name);
            g.layer = Layer;
            g.transform.SetParent(under, false);
            g.transform.localPosition = from.localPosition;
            g.transform.localRotation = from.localRotation;
            g.transform.localScale = from.localScale;
            Mesh mesh = null;
            Material[] materials = null;
            MeshRenderer mr = from.GetComponent<MeshRenderer>();
            MeshFilter mf = from.GetComponent<MeshFilter>();
            if (mr != null && (mr.enabled || all) && mf != null && mf.sharedMesh != null)
            {
                mesh = mf.sharedMesh;
                materials = mr.sharedMaterials;
            }
            SkinnedMeshRenderer smr = from.GetComponent<SkinnedMeshRenderer>();
            if (smr != null && (smr.enabled || all) && smr.sharedMesh != null)
            {
                mesh = smr.sharedMesh;
                materials = smr.sharedMaterials;
            }
            if (mesh != null)
            {
                g.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer r = g.AddComponent<MeshRenderer>();
                r.sharedMaterials = materials;
                // The skin's texture is in the source's property block, not its material.
                Renderer src = mr != null && mesh == (mf != null ? mf.sharedMesh : null) ? (Renderer)mr : smr;
                if (src != null)
                {
                    src.GetPropertyBlock(props);
                    r.SetPropertyBlock(props);
                }
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            foreach (Transform child in from)
                if (child.gameObject.activeSelf || all) Copy(child, g.transform, all);
            return g.transform;
        }

        // In `space`'s own frame, from the meshes (renderer bounds are empty while inactive).
        static bool MeshBounds(Transform space, out Bounds b)
        {
            b = new Bounds();
            bool any = false;
            Matrix4x4 toSpace = space.worldToLocalMatrix;
            foreach (MeshFilter f in space.GetComponentsInChildren<MeshFilter>(true))
            {
                Bounds mb = f.sharedMesh.bounds;
                Matrix4x4 m = toSpace * f.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) != 0 ? 1 : -1, (i & 2) != 0 ? 1 : -1, (i & 4) != 0 ? 1 : -1));
                    Vector3 p = m.MultiplyPoint3x4(corner);
                    if (!any) b = new Bounds(p, Vector3.zero);
                    else b.Encapsulate(p);
                    any = true;
                }
            }
            return any;
        }

        /// <summary>
        /// At end of frame: each eye's half, from where that eye is, through the quad where the
        /// plugin shows it. Returns whether anything was drawn (the plugin then copies it).
        /// </summary>
        public bool Draw(VrLink link)
        {
            drawn = false;
            if (!Active || !link.PreviewShown || link.PreviewSize.x <= 0f || link.PreviewSize.y <= 0f) return false;
            int px = Mathf.Max(64, Mathf.RoundToInt(rect.width));
            float w = link.PreviewSize.x, h = link.PreviewSize.y;
            Quaternion toQuad = Quaternion.Inverse(link.PreviewRot);
            Transform anchor = root.transform;

            // Model: in the middle of the quad, coming out of it towards the viewer.
            float size = Mathf.Min(w, h) * 0.7f;
            spinner.localScale = Vector3.one * size;
            spinner.localPosition = new Vector3(0f, 0f, -size * 0.35f);
            spinner.localRotation = Quaternion.Euler(0f, Time.realtimeSinceStartup * Spin, 0f);

            Color ambient = RenderSettings.ambientLight;
            UnityEngine.Rendering.AmbientMode ambientMode = RenderSettings.ambientMode;
            bool fog = RenderSettings.fog;
            root.SetActive(true);
            try
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);
                RenderSettings.fog = false;
                for (int e = 0; e < 2; e++)
                {
                    // The eye in the quad's frame (Unity's: x right, y up, the viewer at -z).
                    Vector3 c = toQuad * (link.EyePos[e] - link.PreviewPos);
                    float d = -c.z;
                    if (d < 0.02f)
                    {
                        // Behind or at the quad: that eye's half is left out, not both.
                        if (!loggedSkip)
                        {
                            loggedSkip = true;
                            VrLog.Info("preview: " + (e == 0 ? "left" : "right") + " eye not in front of the model's quad: eye "
                                       + link.EyePos[e].ToString("F3") + ", quad " + link.PreviewPos.ToString("F3")
                                       + ", in the quad's frame " + c.ToString("F3"));
                        }
                        continue;
                    }
                    if (textures[e] == null || textures[e].width != px)
                    {
                        if (textures[e] != null)
                        {
                            textures[e].Release();
                            Object.Destroy(textures[e]);
                        }
                        textures[e] = new RenderTexture(px, px, 24, RenderTextureFormat.ARGB32);
                        textures[e].antiAliasing = 4;
                        textures[e].name = "BesiegeVR model " + e;
                        textures[e].Create();
                    }
                    else if (!textures[e].IsCreated()) textures[e].Create();
                    camera.transform.position = anchor.position + c;
                    camera.transform.rotation = anchor.rotation;
                    camera.nearClipPlane = 0.005f;
                    camera.farClipPlane = d + 2f;
                    camera.projectionMatrix = VrMath.Projection((-w * 0.5f - c.x) / d, (w * 0.5f - c.x) / d,
                                                                (h * 0.5f - c.y) / d, (-h * 0.5f - c.y) / d,
                                                                camera.nearClipPlane, camera.farClipPlane);
                    camera.targetTexture = textures[e];
                    camera.Render();
                    camera.targetTexture = null;
                }
                drawn = true;
                if (!loggedDraw)
                {
                    loggedDraw = true;
                    VrLog.Info("preview: drawn from eyes " + link.EyePos[0].ToString("F3") + " and " + link.EyePos[1].ToString("F3")
                               + " through a " + w.ToString("F3") + " x " + h.ToString("F3") + " m quad at " + link.PreviewPos.ToString("F3"));
                }
            }
            finally
            {
                RenderSettings.ambientMode = ambientMode;
                RenderSettings.ambientLight = ambient;
                RenderSettings.fog = fog;
                root.SetActive(false);
            }
            return drawn;
        }

        /// <summary>Everything made here is destroyed (VR stops, a new item).</summary>
        public void Clear()
        {
            if (root != null) Object.Destroy(root);
            root = null;
            spinner = null;
            camera = null;
            source = null;
            drawn = false;
        }

        public void Release()
        {
            Clear();
            parent = "";
            for (int e = 0; e < 2; e++)
            {
                if (textures[e] == null) continue;
                textures[e].Release();
                Object.Destroy(textures[e]);
                textures[e] = null;
            }
        }
    }
}
