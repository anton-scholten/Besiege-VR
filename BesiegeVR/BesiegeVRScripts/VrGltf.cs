using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Builds a GameObject from a glTF binary (.glb): the controller models the runtime hands
    /// over (XR_EXT_render_model). Just what those models use: meshes of triangles with
    /// positions, normals and one set of UVs, base colour textures (PNG or JPEG), and nodes
    /// with translation/rotation/scale and children. glTF is right-handed like OpenXR; Z is
    /// mirrored into Unity's left-handed space the same way VrMath.XrToUnity does it.
    /// </summary>
    public static class VrGltf
    {
        /// <summary>
        /// The model under a new, inactive root. `named` gets every node by its glTF name, so
        /// the runtime's moving parts can be posed. `material` is copied for each texture.
        /// Null, with `error` set, if the file is not something this can read.
        /// </summary>
        public static GameObject Load(byte[] glb, string name, Material material,
                                      Dictionary<string, Transform> named, out string error)
        {
            error = null;
            try
            {
                return Build(glb, name, material, named);
            }
            catch (System.Exception e)
            {
                error = e.Message;
                return null;
            }
        }

        static GameObject Build(byte[] glb, string name, Material material, Dictionary<string, Transform> named)
        {
            if (glb.Length < 20 || U32(glb, 0) != 0x46546C67u) throw new System.Exception("not a glTF binary");
            int jsonLength = (int)U32(glb, 12);
            if (U32(glb, 16) != 0x4E4F534Au) throw new System.Exception("no JSON chunk");
            string text = Encoding.UTF8.GetString(glb, 20, jsonLength);
            int binStart = 20 + jsonLength + 8;
            if (binStart > glb.Length) binStart = glb.Length;

            Dictionary<string, object> root = (Dictionary<string, object>)new Json(text).Value();
            Model m = new Model();
            m.glb = glb;
            m.bin = binStart;
            m.root = root;
            m.material = material;

            GameObject top = new GameObject(name);
            top.SetActive(false);
            List<object> nodes = Arr(root, "nodes");
            List<object> scenes = Arr(root, "scenes");
            List<object> rootNodes = null;
            if (scenes != null && scenes.Count > 0)
                rootNodes = Arr((Dictionary<string, object>)scenes[(int)Num(root, "scene", 0)], "nodes");
            if (rootNodes == null && nodes != null)
            {
                // No scene: every node nobody lists as a child.
                HashSet<int> children = new HashSet<int>();
                for (int i = 0; i < nodes.Count; i++)
                {
                    List<object> c = Arr((Dictionary<string, object>)nodes[i], "children");
                    if (c != null) for (int k = 0; k < c.Count; k++) children.Add(ToInt(c[k]));
                }
                rootNodes = new List<object>();
                for (int i = 0; i < nodes.Count; i++) if (!children.Contains(i)) rootNodes.Add((double)i);
            }
            if (rootNodes != null)
                for (int i = 0; i < rootNodes.Count; i++) AddNode(m, nodes, ToInt(rootNodes[i]), top.transform, named, 0);
            return top;
        }

        class Model
        {
            public byte[] glb;
            public int bin;
            public Dictionary<string, object> root;
            public Material material;
            public readonly Dictionary<int, Mesh> meshes = new Dictionary<int, Mesh>();
            public readonly Dictionary<int, Material> materials = new Dictionary<int, Material>();
        }

        static void AddNode(Model m, List<object> nodes, int index, Transform parent,
                            Dictionary<string, Transform> named, int depth)
        {
            if (depth > 32 || index < 0 || index >= nodes.Count) return;
            Dictionary<string, object> n = (Dictionary<string, object>)nodes[index];
            string nodeName = Str(n, "name", "node" + index);
            GameObject g = new GameObject(nodeName);
            Transform t = g.transform;
            t.SetParent(parent, false);
            List<object> tr = Arr(n, "translation");
            List<object> rot = Arr(n, "rotation");
            List<object> sc = Arr(n, "scale");
            if (tr != null && tr.Count == 3)
                t.localPosition = new Vector3(F(tr[0]), F(tr[1]), -F(tr[2]));
            if (rot != null && rot.Count == 4)
                t.localRotation = new Quaternion(-F(rot[0]), -F(rot[1]), F(rot[2]), F(rot[3]));
            if (sc != null && sc.Count == 3)
                t.localScale = new Vector3(F(sc[0]), F(sc[1]), F(sc[2]));
            if (!named.ContainsKey(nodeName)) named[nodeName] = t;

            if (n.ContainsKey("mesh")) AddMesh(m, ToInt(n["mesh"]), g);
            List<object> children = Arr(n, "children");
            if (children != null)
                for (int i = 0; i < children.Count; i++) AddNode(m, nodes, ToInt(children[i]), t, named, depth + 1);
        }

        // One child object per primitive, so each keeps its own material.
        static void AddMesh(Model m, int meshIndex, GameObject owner)
        {
            List<object> meshes = Arr(m.root, "meshes");
            if (meshes == null || meshIndex < 0 || meshIndex >= meshes.Count) return;
            List<object> prims = Arr((Dictionary<string, object>)meshes[meshIndex], "primitives");
            if (prims == null) return;
            for (int p = 0; p < prims.Count; p++)
            {
                Dictionary<string, object> prim = (Dictionary<string, object>)prims[p];
                if ((int)Num(prim, "mode", 4) != 4) continue;   // triangles only
                Dictionary<string, object> attrs = (Dictionary<string, object>)prim["attributes"];
                if (!attrs.ContainsKey("POSITION")) continue;

                Vector3[] pos = Vec3(m, ToInt(attrs["POSITION"]));
                Mesh mesh = new Mesh();
                mesh.name = owner.name;
                mesh.vertices = pos;
                if (attrs.ContainsKey("NORMAL")) mesh.normals = Vec3(m, ToInt(attrs["NORMAL"]));
                if (attrs.ContainsKey("TEXCOORD_0"))
                {
                    Vector2[] uv = Vec2(m, ToInt(attrs["TEXCOORD_0"]));
                    for (int i = 0; i < uv.Length; i++) uv[i].y = 1f - uv[i].y;   // glTF's V runs down
                    mesh.uv = uv;
                }
                int[] tris;
                if (prim.ContainsKey("indices")) tris = Indices(m, ToInt(prim["indices"]));
                else
                {
                    tris = new int[pos.Length];
                    for (int i = 0; i < tris.Length; i++) tris[i] = i;
                }
                // Mirroring Z turns every triangle inside out: swap two corners back.
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    int a = tris[i + 1];
                    tris[i + 1] = tris[i + 2];
                    tris[i + 2] = a;
                }
                mesh.triangles = tris;
                if (!attrs.ContainsKey("NORMAL")) mesh.RecalculateNormals();
                mesh.RecalculateBounds();

                GameObject part = owner;
                if (prims.Count > 1)
                {
                    part = new GameObject(owner.name + "_" + p);
                    part.transform.SetParent(owner.transform, false);
                }
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer r = part.AddComponent<MeshRenderer>();
                r.sharedMaterial = MaterialFor(m, (int)Num(prim, "material", -1));
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
        }

        static Material MaterialFor(Model m, int index)
        {
            Material cached;
            if (m.materials.TryGetValue(index, out cached)) return cached;
            Material mat = new Material(m.material);
            List<object> materials = Arr(m.root, "materials");
            if (index >= 0 && materials != null && index < materials.Count)
            {
                Dictionary<string, object> def = (Dictionary<string, object>)materials[index];
                Dictionary<string, object> pbr = def.ContainsKey("pbrMetallicRoughness")
                    ? (Dictionary<string, object>)def["pbrMetallicRoughness"] : null;
                Color color = Color.white;
                if (pbr != null)
                {
                    List<object> f = Arr(pbr, "baseColorFactor");
                    if (f != null && f.Count == 4) color = new Color(F(f[0]), F(f[1]), F(f[2]), F(f[3]));
                    if (pbr.ContainsKey("baseColorTexture"))
                    {
                        Texture2D tex = Texture(m, (int)Num((Dictionary<string, object>)pbr["baseColorTexture"], "index", -1));
                        if (tex != null) mat.mainTexture = tex;
                    }
                    if (mat.HasProperty("_Glossiness"))
                        mat.SetFloat("_Glossiness", 1f - (float)Num(pbr, "roughnessFactor", 1));
                    if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", (float)Num(pbr, "metallicFactor", 1));
                }
                mat.color = color;
            }
            m.materials[index] = mat;
            return mat;
        }

        static Texture2D Texture(Model m, int textureIndex)
        {
            List<object> textures = Arr(m.root, "textures");
            List<object> images = Arr(m.root, "images");
            if (textures == null || images == null || textureIndex < 0 || textureIndex >= textures.Count) return null;
            int source = (int)Num((Dictionary<string, object>)textures[textureIndex], "source", -1);
            if (source < 0 || source >= images.Count) return null;
            Dictionary<string, object> image = (Dictionary<string, object>)images[source];
            if (!image.ContainsKey("bufferView")) return null;   // external files: not in a .glb from a runtime
            int offset, length, stride;
            View(m, ToInt(image["bufferView"]), out offset, out length, out stride);
            byte[] bytes = new byte[length];
            System.Array.Copy(m.glb, offset, bytes, 0, length);
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            if (!tex.LoadImage(bytes)) return null;   // PNG and JPEG only
            tex.wrapMode = TextureWrapMode.Repeat;
            return tex;
        }

        // --- accessors -------------------------------------------------------------------

        static void View(Model m, int viewIndex, out int offset, out int length, out int stride)
        {
            Dictionary<string, object> v = (Dictionary<string, object>)Arr(m.root, "bufferViews")[viewIndex];
            offset = m.bin + (int)Num(v, "byteOffset", 0);
            length = (int)Num(v, "byteLength", 0);
            stride = (int)Num(v, "byteStride", 0);
            if (offset < 0 || offset + length > m.glb.Length) throw new System.Exception("buffer view out of range");
        }

        // Where an accessor's elements start, how far apart, how many, and their component type.
        static void Accessor(Model m, int index, int components, out int start, out int stride, out int count, out int type)
        {
            Dictionary<string, object> a = (Dictionary<string, object>)Arr(m.root, "accessors")[index];
            count = (int)Num(a, "count", 0);
            type = (int)Num(a, "componentType", 5126);
            int size = type == 5126 || type == 5125 ? 4 : type == 5123 || type == 5122 ? 2 : 1;
            int viewOffset, viewLength, viewStride;
            View(m, ToInt(a["bufferView"]), out viewOffset, out viewLength, out viewStride);
            start = viewOffset + (int)Num(a, "byteOffset", 0);
            stride = viewStride > 0 ? viewStride : size * components;
            if (count > 0 && start + stride * (count - 1) + size * components > m.glb.Length)
                throw new System.Exception("accessor out of range");
        }

        static Vector3[] Vec3(Model m, int index)
        {
            int start, stride, count, type;
            Accessor(m, index, 3, out start, out stride, out count, out type);
            if (type != 5126) throw new System.Exception("vertex data is not float");
            Vector3[] v = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                int o = start + i * stride;
                v[i] = new Vector3(System.BitConverter.ToSingle(m.glb, o), System.BitConverter.ToSingle(m.glb, o + 4),
                                   -System.BitConverter.ToSingle(m.glb, o + 8));
            }
            return v;
        }

        static Vector2[] Vec2(Model m, int index)
        {
            int start, stride, count, type;
            Accessor(m, index, 2, out start, out stride, out count, out type);
            Vector2[] v = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                int o = start + i * stride;
                if (type == 5126)
                    v[i] = new Vector2(System.BitConverter.ToSingle(m.glb, o), System.BitConverter.ToSingle(m.glb, o + 4));
                else if (type == 5123)
                    v[i] = new Vector2(System.BitConverter.ToUInt16(m.glb, o) / 65535f, System.BitConverter.ToUInt16(m.glb, o + 2) / 65535f);
                else
                    v[i] = new Vector2(m.glb[o] / 255f, m.glb[o + 1] / 255f);
            }
            return v;
        }

        static int[] Indices(Model m, int index)
        {
            int start, stride, count, type;
            Accessor(m, index, 1, out start, out stride, out count, out type);
            int[] v = new int[count];
            for (int i = 0; i < count; i++)
            {
                int o = start + i * stride;
                v[i] = type == 5125 ? (int)System.BitConverter.ToUInt32(m.glb, o)
                     : type == 5123 ? System.BitConverter.ToUInt16(m.glb, o) : m.glb[o];
            }
            return v;
        }

        // --- small helpers ---------------------------------------------------------------

        static uint U32(byte[] d, int o)
        {
            return System.BitConverter.ToUInt32(d, o);
        }

        static List<object> Arr(Dictionary<string, object> o, string key)
        {
            object v;
            return o != null && o.TryGetValue(key, out v) ? v as List<object> : null;
        }

        static double Num(Dictionary<string, object> o, string key, double fallback)
        {
            object v;
            return o != null && o.TryGetValue(key, out v) && v is double ? (double)v : fallback;
        }

        static string Str(Dictionary<string, object> o, string key, string fallback)
        {
            object v;
            return o != null && o.TryGetValue(key, out v) && v is string ? (string)v : fallback;
        }

        static int ToInt(object v)
        {
            return v is double ? (int)(double)v : -1;
        }

        static float F(object v)
        {
            return v is double ? (float)(double)v : 0f;
        }

        /// <summary>Just enough JSON: objects, arrays, numbers, strings, true/false/null.</summary>
        class Json
        {
            readonly string s;
            int i;

            public Json(string text)
            {
                s = text;
            }

            public object Value()
            {
                Skip();
                if (i >= s.Length) throw new System.Exception("unexpected end of JSON");
                char c = s[i];
                if (c == '{') return Obj();
                if (c == '[') return List();
                if (c == '"') return Text();
                if (c == 't') { i += 4; return true; }
                if (c == 'f') { i += 5; return false; }
                if (c == 'n') { i += 4; return null; }
                return Number();
            }

            Dictionary<string, object> Obj()
            {
                Dictionary<string, object> o = new Dictionary<string, object>();
                i++;
                Skip();
                if (s[i] == '}') { i++; return o; }
                for (;;)
                {
                    Skip();
                    string key = Text();
                    Skip();
                    i++;   // ':'
                    o[key] = Value();
                    Skip();
                    char c = s[i++];
                    if (c == '}') return o;
                    if (c != ',') throw new System.Exception("bad JSON object");
                }
            }

            List<object> List()
            {
                List<object> l = new List<object>();
                i++;
                Skip();
                if (s[i] == ']') { i++; return l; }
                for (;;)
                {
                    l.Add(Value());
                    Skip();
                    char c = s[i++];
                    if (c == ']') return l;
                    if (c != ',') throw new System.Exception("bad JSON array");
                }
            }

            string Text()
            {
                StringBuilder b = new StringBuilder();
                i++;   // opening quote
                while (s[i] != '"')
                {
                    char c = s[i++];
                    if (c != '\\')
                    {
                        b.Append(c);
                        continue;
                    }
                    char e = s[i++];
                    if (e == 'u')
                    {
                        b.Append((char)System.Convert.ToInt32(s.Substring(i, 4), 16));
                        i += 4;
                    }
                    else b.Append(e == 'n' ? '\n' : e == 't' ? '\t' : e == 'r' ? '\r' : e == 'b' ? '\b' : e == 'f' ? '\f' : e);
                }
                i++;
                return b.ToString();
            }

            object Number()
            {
                int start = i;
                while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
                return double.Parse(s.Substring(start, i - start), System.Globalization.CultureInfo.InvariantCulture);
            }

            void Skip()
            {
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            }
        }
    }
}
