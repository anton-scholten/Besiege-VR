using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BesiegeVR
{
    /// <summary>
    /// The two controllers, drawn into the world where the hands hold them, mapped into the
    /// world exactly as the eyes are. They exist only while the eyes render: the game's own
    /// view, its picking and its physics never see them.
    ///
    /// When the runtime has its own model of a controller (SteamVR does, through
    /// XR_EXT_render_model) that is what is drawn, its buttons and stick moving as the runtime
    /// reports them; the plugin hands over the glTF once per model (/model) and its pose every
    /// frame. Otherwise a few primitives at the grip pose stand in.
    /// </summary>
    public class VrHands
    {
        readonly GameObject[] simple = new GameObject[2];

        // The runtime's models, per hand.
        readonly GameObject[] model = new GameObject[2];
        readonly uint[] modelVersion = new uint[2];
        readonly uint[] failedVersion = new uint[2];
        readonly Vector3[] offsetPos = new Vector3[2];      // the model's origin in the grip's frame
        readonly Quaternion[] offsetRot = { Quaternion.identity, Quaternion.identity };
        readonly bool[] haveOffset = new bool[2];
        readonly List<Transform>[] moving = { new List<Transform>(), new List<Transform>() };
        Material baseMaterial;
        // Black on the title (Show's dark): its lights lit the models bright and odd.
        readonly bool[] darkModel = new bool[2], darkSimple = new bool[2];

        /// <summary>Places and shows each tracked controller; call right before the eyes render.</summary>
        public void Show(VrLink link, Vector3 anchorPosition, Quaternion anchorRotation, float scale,
                         Vector3 originPosition, Quaternion unturn, bool dark)
        {
            for (int h = 0; h < 2; h++)
            {
                if (model[h] != null && darkModel[h] != dark) { Darken(model[h], dark); darkModel[h] = dark; }
                if (simple[h] != null && darkSimple[h] != dark) { Darken(simple[h], dark); darkSimple[h] = dark; }
                FetchModel(link, h);
                // The model's own pose comes and goes; between, it keeps its place on the grip.
                // Falling back to the stand-in for those frames drew both, flickering.
                bool haveModel = model[h] != null && modelVersion[h] == link.ModelVersion[h];
                if (haveModel && link.ModelLocated[h] && link.HandActive[h])
                {
                    Quaternion inv = Quaternion.Inverse(link.HandRot[h]);
                    offsetPos[h] = inv * (link.ModelPos[h] - link.HandPos[h]);
                    offsetRot[h] = inv * link.ModelRot[h];
                    haveOffset[h] = true;
                }
                bool runtimeModel = haveModel && (link.ModelLocated[h] || (haveOffset[h] && link.HandActive[h]));
                if (runtimeModel)
                {
                    Vector3 at = link.ModelPos[h];
                    Quaternion turn = link.ModelRot[h];
                    if (!link.ModelLocated[h])
                    {
                        at = link.HandPos[h] + link.HandRot[h] * offsetPos[h];
                        turn = link.HandRot[h] * offsetRot[h];
                    }
                    Place(model[h].transform, at, turn, anchorPosition, anchorRotation, scale, originPosition, unturn);
                    PoseParts(link, h);
                    model[h].SetActive(true);
                    Report(link, h, anchorPosition, anchorRotation, scale, originPosition, unturn);
                }
                else if (model[h] != null) model[h].SetActive(false);

                if (runtimeModel || !link.HandActive[h])
                {
                    if (simple[h] != null) simple[h].SetActive(false);
                    continue;
                }
                if (simple[h] == null) simple[h] = BuildSimple(h);
                Place(simple[h].transform, link.HandPos[h], link.HandRot[h], anchorPosition, anchorRotation, scale,
                      originPosition, unturn);
                simple[h].SetActive(true);
            }
        }

        /// <summary>For a test: where each shown model is in that camera's view.</summary>
        public string Where(Camera c)
        {
            string w = "";
            for (int h = 0; h < 2; h++)
            {
                GameObject g = model[h] != null && model[h].activeSelf ? model[h] : simple[h] != null && simple[h].activeSelf ? simple[h] : null;
                if (g == null) { w += " hand " + h + " none;"; continue; }
                w += " hand " + h + " at " + c.WorldToViewportPoint(g.transform.position).ToString("F2");
                foreach (Renderer r in g.GetComponentsInChildren<Renderer>(true))
                {
                    w += " [" + r.enabled + " " + r.gameObject.activeInHierarchy + " " + r.isVisible + " "
                         + (r.sharedMaterial != null ? r.sharedMaterial.shader.name + " " + r.sharedMaterial.color : "no material") + "]";
                    break;
                }
                w += ";";
            }
            return w;
        }

        /// <summary>Hides both again; call right after the eyes render.</summary>
        public void Hide()
        {
            for (int h = 0; h < 2; h++)
            {
                if (simple[h] != null) simple[h].SetActive(false);
                if (model[h] != null) model[h].SetActive(false);
            }
        }

        /// <summary>When VR stops: nothing of this stays in the scene.</summary>
        public void Destroy()
        {
            for (int h = 0; h < 2; h++)
            {
                if (simple[h] != null && darkSimple[h]) Darken(simple[h], false);
                if (simple[h] != null) Object.Destroy(simple[h]);
                simple[h] = null;
                darkSimple[h] = false;
                DropModel(h);
                failedVersion[h] = 0;
            }
            if (baseMaterial != null) Object.Destroy(baseMaterial);
            baseMaterial = null;
        }

        // Once per scene and hand, where the runtime's model went: it was fetched and built
        // but never seen in the headset (December 2026), so say what it is and where.
        readonly string[] reportedScene = { "", "" };
        readonly string[] sceneSince = { "", "" };
        readonly float[] sceneAt = new float[2];

        void Report(VrLink link, int h, Vector3 anchorPosition, Quaternion anchorRotation, float scale,
                    Vector3 originPosition, Quaternion unturn)
        {
            string scene = Application.loadedLevelName;
            if (reportedScene[h] == scene) return;
            if (sceneSince[h] != scene)
            {
                sceneSince[h] = scene;
                sceneAt[h] = Time.realtimeSinceStartup;
            }
            if (Time.realtimeSinceStartup - sceneAt[h] < 3f) return;   // settled, not its first frame
            reportedScene[h] = scene;
            int nodesShown = 0;
            foreach (bool v in link.NodeVisible[h]) if (v) nodesShown++;
            Vector3 grip = anchorPosition + anchorRotation * ((unturn * (link.HandPos[h] - originPosition)) * scale);
            Bounds b = new Bounds();
            int count = 0, visible = 0;
            string shader = "";
            foreach (Renderer r in model[h].GetComponentsInChildren<Renderer>(true))
            {
                if (count == 0) b = r.bounds;
                else b.Encapsulate(r.bounds);
                count++;
                if (r.enabled && r.gameObject.activeInHierarchy) visible++;
                if (shader.Length == 0 && r.sharedMaterial != null) shader = r.sharedMaterial.shader.name;
            }
            Camera c = Camera.main;
            VrLog.Info((h == 0 ? "left" : "right") + " controller model in " + scene + ": at " + model[h].transform.position
                       + ", grip at " + grip + " (" + (link.HandActive[h] ? "tracked" : "untracked") + "), apart "
                       + (model[h].transform.position - grip).magnitude.ToString("F3") + ", tracking apart "
                       + (link.ModelPos[h] - link.HandPos[h]).magnitude.ToString("F3") + " m, scale " + scale.ToString("F2")
                       + ", " + visible + "/" + count + " renderers shown, bounds " + b.center + " size " + b.size
                       + ", shader " + shader + ", layer " + model[h].layer + ", runtime shows " + nodesShown + "/"
                       + link.NodeVisible[h].Count + " parts, stand-in " + (simple[h] != null && simple[h].activeSelf ? "on" : "off")
                       + (c != null ? ", main camera at " + c.transform.position + " mask 0x" + c.cullingMask.ToString("X8") + " near " + c.nearClipPlane + ", eye distance "
                          + Vector3.Distance(c.transform.position, model[h].transform.position) : ""));
        }

        static void Place(Transform t, Vector3 trackingPos, Quaternion trackingRot, Vector3 anchorPosition,
                          Quaternion anchorRotation, float scale, Vector3 originPosition, Quaternion unturn)
        {
            Vector3 local = unturn * (trackingPos - originPosition);
            t.position = anchorPosition + anchorRotation * (local * scale);
            t.rotation = anchorRotation * (unturn * trackingRot);
            t.localScale = Vector3.one * scale;
        }

        // The runtime's moving parts: buttons, stick, trigger. Poses are relative to each
        // node's parent, which for the models SteamVR hands out is the model itself.
        void PoseParts(VrLink link, int h)
        {
            List<Transform> parts = moving[h];
            int n = Mathf.Min(parts.Count, link.NodePos[h].Count);
            // Every mesh of SteamVR's G2 model hangs from a moving part. With every part reported
            // hidden (as seen in the level editor) nothing at all was drawn: trust the flags
            // only while they leave something showing.
            bool anyShown = false;
            for (int i = 0; i < n; i++)
                if (link.NodeVisible[h][i]) anyShown = true;
            for (int i = 0; i < n; i++)
            {
                Transform t = parts[i];
                if (t == null) continue;
                t.localPosition = link.NodePos[h][i];
                t.localRotation = link.NodeRot[h][i];
                t.gameObject.SetActive(link.NodeVisible[h][i] || !anyShown);
            }
        }

        // --- the runtime's model ---------------------------------------------------------

        // BESIEGEVR_TEST_MODEL: the runtime's models as last saved (controller-left.bvrm,
        // controller-right.bvrm in the config folder), drawn at the grips on a runtime without
        // models (Monado), to see what SteamVR's look like without SteamVR.
        static int testModel = -1;

        static bool TestModel()
        {
            if (testModel < 0) testModel = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_MODEL") != null ? 1 : 0;
            return testModel == 1;
        }

        void FetchModel(VrLink link, int h)
        {
            if (TestModel())
            {
                if (!link.HandActive[h])
                {
                    // No controllers (Monado's simulated headset): held 25 cm to the side, 30 cm
                    // down and 45 cm ahead of the head, pointing forward and a little down.
                    Vector3 eye = (link.EyePos[0] + link.EyePos[1]) * 0.5f;
                    link.HandPos[h] = eye + link.EyeRot[0] * new Vector3(h == 0 ? -0.25f : 0.25f, -0.3f, 0.45f);
                    link.HandRot[h] = link.EyeRot[0] * Quaternion.Euler(20f, 0f, 0f);
                    link.HandActive[h] = true;
                    link.ModelPos[h] = link.HandPos[h];
                    link.ModelRot[h] = link.HandRot[h];
                    link.ModelLocated[h] = true;
                }
                if (link.ModelVersion[h] == 0)
                {
                    link.ModelVersion[h] = 0x7E570000u;
                    link.ModelPos[h] = link.HandPos[h];
                    link.ModelRot[h] = link.HandRot[h];
                    link.ModelLocated[h] = link.HandActive[h];
                }
                if (model[h] != null || failedVersion[h] == link.ModelVersion[h]) return;
                string file = VrPaths.Config(h == 0 ? "controller-left.bvrm" : "controller-right.bvrm");
                failedVersion[h] = link.ModelVersion[h];
                if (!System.IO.File.Exists(file)) { VrLog.Warn("test model: no " + file); return; }
                Unpack(h, System.IO.File.ReadAllBytes(file));
                modelVersion[h] = link.ModelVersion[h];
                return;
            }
            uint want = link.ModelVersion[h];
            if (want == 0)
            {
                if (model[h] != null) DropModel(h);
                return;
            }
            // A scene load destroys what it does not know to keep: fetch again if that happened.
            if (want == modelVersion[h] && model[h] == null) modelVersion[h] = 0;
            if (want == modelVersion[h] || want == failedVersion[h]) return;
            byte[] asset;
            if (VrNative.Request("/model?hand=" + h, out asset) == 200)
            {
                // Kept for BESIEGEVR_TEST_MODEL: the runtime's model, to look at without it.
                try { System.IO.File.WriteAllBytes(VrPaths.Config(h == 0 ? "controller-left.bvrm" : "controller-right.bvrm"), asset); }
                catch (System.Exception e) { VrLog.Warn("controller model " + h + ": not saved (" + e.Message + ")"); }
                Unpack(h, asset);
            }
            else
            {
                VrLog.Warn("controller model " + h + ": not available");
                failedVersion[h] = want;
            }
        }

        // "BVRM", version, node count, node names (64 bytes each), glTF size, glTF.
        void Unpack(int h, byte[] d)
        {
            uint version = 0;
            try
            {
                if (d.Length < 16 || System.BitConverter.ToUInt32(d, 0) != 0x4D525642u) throw new System.Exception("bad header");
                version = System.BitConverter.ToUInt32(d, 4);
                int nodes = (int)System.BitConverter.ToUInt32(d, 8);
                int o = 12;
                List<string> names = new List<string>();
                for (int i = 0; i < nodes; i++, o += 64)
                {
                    int len = 0;
                    while (len < 64 && d[o + len] != 0) len++;
                    names.Add(System.Text.Encoding.UTF8.GetString(d, o, len));
                }
                int size = (int)System.BitConverter.ToUInt32(d, o);
                o += 4;
                if (size <= 0 || o + size > d.Length) throw new System.Exception("truncated");
                byte[] glb = new byte[size];
                System.Array.Copy(d, o, glb, 0, size);

                Dictionary<string, Transform> named = new Dictionary<string, Transform>();
                string error;
                GameObject g = VrGltf.Load(glb, h == 0 ? "BesiegeVR left controller model" : "BesiegeVR right controller model",
                                           BaseMaterial(), named, out error);
                if (g == null) throw new System.Exception(error);

                DropModel(h);
                // Kept across scene loads: loading the level editor destroyed it, and the
                // simple stand-in was drawn from then on.
                Object.DontDestroyOnLoad(g);
                model[h] = g;
                modelVersion[h] = version;
                moving[h].Clear();
                int found = 0;
                for (int i = 0; i < names.Count; i++)
                {
                    Transform t;
                    named.TryGetValue(names[i], out t);
                    moving[h].Add(t);
                    if (t != null) found++;
                }
                VrLog.Info((h == 0 ? "left" : "right") + " controller: the runtime's model, " + named.Count + " nodes, "
                           + found + "/" + names.Count + " moving parts found");
            }
            catch (System.Exception e)
            {
                VrLog.Warn("controller model " + h + " unusable (" + e.Message + "); drawing the simple one");
                failedVersion[h] = version != 0 ? version : failedVersion[h];
            }
        }

        // Unlit, so the title's blue light shows on no part of them (the Standard shader, even with a
        // black albedo, showed it in its reflections), and dark, but with the model's own texture
        // darkened (Mobile/Unlit, which the game ships, over a darkened copy of the texture, which
        // LoadImage leaves readable), so the buttons still show. Untextured parts, and the stand-in, are a dark grey
        // (Unlit/Color). The model's own materials are kept and put back off the title.
        const float DarkTint = 0.55f;
        static Material black;
        static readonly Dictionary<Renderer, Material[]> lit = new Dictionary<Renderer, Material[]>();
        static readonly Dictionary<Material, Material> darkOf = new Dictionary<Material, Material>();
        static Material DarkFor(Material own)
        {
            if (black == null)
            {
                Shader unlit = Shader.Find("Unlit/Color");
                if (unlit == null) return null;
                black = new Material(unlit);
                black.color = new Color(0.07f, 0.07f, 0.075f);
            }
            Texture tex = own != null ? own.mainTexture : null;
            if (tex == null) return black;
            Material dark;
            if (darkOf.TryGetValue(own, out dark) && dark != null) return dark;
            // BESIEGEVR_TEST_DARK=<shader>|<tint>: another shader or tint, for a test.
            string[] test = (System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_DARK") ?? "").Split('|');
            float tint = DarkTint;
            if (test.Length > 1) float.TryParse(test[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out tint);
            Shader textured = Shader.Find(test[0].Length > 0 ? test[0] : "Mobile/Unlit (Supports Lightmap)");
            VrLog.Info("dark controller: " + (textured != null ? textured.name : "no shader") + ", tint " + tint);
            Texture2D source = tex as Texture2D;
            if (textured == null || source == null) return black;
            Color32[] px;
            try { px = source.GetPixels32(); }
            catch (System.Exception) { return black; }   // not readable
            for (int i = 0; i < px.Length; i++)
            {
                px[i].r = (byte)(px[i].r * tint);
                px[i].g = (byte)(px[i].g * tint);
                px[i].b = (byte)(px[i].b * tint);
            }
            Texture2D rt = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true);
            rt.name = "BesiegeVR dark controller";
            rt.wrapMode = source.wrapMode;
            rt.SetPixels32(px);
            rt.Apply(true, true);
            dark = new Material(textured);
            dark.mainTexture = rt;
            darkOf[own] = dark;
            return dark;
        }

        static void Darken(GameObject g, bool dark)
        {
            foreach (Renderer r in g.GetComponentsInChildren<Renderer>(true))
            {
                Material[] own;
                if (dark)
                {
                    if (!lit.ContainsKey(r)) lit[r] = r.sharedMaterials;
                    Material[] o = lit[r];
                    Material[] b = new Material[Mathf.Max(1, o.Length)];
                    for (int k = 0; k < b.Length; k++) b[k] = DarkFor(k < o.Length ? o[k] : null);
                    if (b[0] == null) continue;
                    r.sharedMaterials = b;
                }
                else if (lit.TryGetValue(r, out own))
                {
                    r.sharedMaterials = own;
                    lit.Remove(r);
                    for (int k = 0; k < own.Length; k++)
                    {
                        Material d;
                        if (own[k] == null || !darkOf.TryGetValue(own[k], out d)) continue;
                        darkOf.Remove(own[k]);
                        if (d == null) continue;
                        if (d.mainTexture != null) Object.Destroy(d.mainTexture);
                        Object.Destroy(d);
                    }
                }
            }
        }

        void DropModel(int h)
        {
            if (model[h] != null && darkModel[h]) Darken(model[h], false);
            darkModel[h] = false;
            if (model[h] == null) return;
            // Meshes, textures and materials were made here, so they are destroyed here too.
            foreach (MeshFilter f in model[h].GetComponentsInChildren<MeshFilter>(true))
                if (f.sharedMesh != null) Object.Destroy(f.sharedMesh);
            foreach (MeshRenderer r in model[h].GetComponentsInChildren<MeshRenderer>(true))
            {
                Material m = r.sharedMaterial;
                if (m == null) continue;
                if (m.mainTexture != null) Object.Destroy(m.mainTexture);
                Object.Destroy(m);
            }
            Object.Destroy(model[h]);
            model[h] = null;
            modelVersion[h] = 0;
            moving[h].Clear();
        }

        // Unity's default material (the Standard shader), which every build includes: taken
        // from a primitive rather than Shader.Find, which only finds shaders the game shipped.
        Material BaseMaterial()
        {
            if (baseMaterial != null) return baseMaterial;
            GameObject probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
            probe.SetActive(false);   // not drawn, not collided with, for the frame before it goes
            baseMaterial = new Material(probe.GetComponent<Renderer>().sharedMaterial);
            Object.Destroy(probe);
            return baseMaterial;
        }

        // --- the simple stand-in ---------------------------------------------------------

        // In the grip pose's frame (Unity's, Z mirrored from OpenXR): the handle runs along Z
        // through the closed hand, forward is +Z, up out of the top of the fist is +Y.
        static GameObject BuildSimple(int hand)
        {
            GameObject root = new GameObject(hand == 0 ? "BesiegeVR left controller" : "BesiegeVR right controller");
            root.SetActive(false);
            Color body = new Color(0.12f, 0.12f, 0.13f);
            Color accent = hand == 0 ? new Color(0.25f, 0.55f, 1f) : new Color(1f, 0.45f, 0.2f);

            // Handle: a capsule along Z, a little behind the palm.
            Part(root, PrimitiveType.Capsule, new Vector3(0f, -0.005f, -0.01f), Quaternion.Euler(90f, 0f, 0f),
                 new Vector3(0.036f, 0.065f, 0.036f), body);
            // Head: a flat disc in front and above the fist, like the tracking ring.
            Part(root, PrimitiveType.Cylinder, new Vector3(0f, 0.03f, 0.075f), Quaternion.Euler(60f, 0f, 0f),
                 new Vector3(0.075f, 0.008f, 0.075f), body);
            // Thumbstick and trigger, so the controller reads which way round it is.
            Part(root, PrimitiveType.Sphere, new Vector3(0f, 0.042f, 0.045f), Quaternion.identity,
                 new Vector3(0.016f, 0.016f, 0.016f), accent);
            Part(root, PrimitiveType.Cube, new Vector3(0f, -0.018f, 0.045f), Quaternion.Euler(-30f, 0f, 0f),
                 new Vector3(0.014f, 0.03f, 0.012f), accent);
            return root;
        }

        static void Part(GameObject root, PrimitiveType type, Vector3 position, Quaternion rotation, Vector3 size, Color color)
        {
            GameObject g = GameObject.CreatePrimitive(type);
            Collider c = g.GetComponent<Collider>();
            if (c != null)
            {
                c.enabled = false;   // never in the game's physics or picking, not even for a frame
                Object.Destroy(c);
            }
            g.transform.SetParent(root.transform, false);
            g.transform.localPosition = position;
            g.transform.localRotation = rotation;
            g.transform.localScale = size;
            Renderer r = g.GetComponent<Renderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.material.color = color;
            g.layer = 0;
        }
    }
}
