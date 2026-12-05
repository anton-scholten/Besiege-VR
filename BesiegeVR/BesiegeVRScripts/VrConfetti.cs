using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Confetti falling all round the player when a level is won (Besiege's win screen comes up).
    /// One dynamic mesh of small two-sided paper quads in the world, on the Default layer, so the
    /// main camera draws it into both eyes: pieces start in a ring of air above the head, drift
    /// down with a flutter and tumble about their own axes, and are put back on top while the
    /// burst lasts. Sizes and speeds are in metres, times the world's scale (units per metre).
    /// Gone when the pieces have fallen past the feet, with the scene, or when VR stops.
    /// </summary>
    public class VrConfetti
    {
        const int Pieces = 900;
        const float Burst = 8f;          // seconds pieces keep coming back to the top
        const float Radius = 3.2f;       // metres round the head
        const float Top = 2.6f;          // metres above the head pieces start
        const float Floor = -2.2f;       // metres below the head they are gone
        const float Fall = 0.9f;         // metres a second, on average
        static readonly Color[] Palette =
        {
            new Color(0.95f, 0.22f, 0.25f), new Color(1f, 0.78f, 0.18f), new Color(0.25f, 0.7f, 0.95f),
            new Color(0.35f, 0.85f, 0.4f), new Color(0.95f, 0.95f, 0.92f), new Color(0.75f, 0.4f, 0.95f)
        };

        GameObject go;
        Mesh mesh;
        Material material;
        readonly Vector3[] pos = new Vector3[Pieces];      // metres from the centre
        readonly Vector3[] vel = new Vector3[Pieces];
        readonly Vector3[] axis = new Vector3[Pieces];
        readonly float[] spin = new float[Pieces], angle = new float[Pieces], phase = new float[Pieces];
        readonly Vector3[] verts = new Vector3[Pieces * 4];
        Vector3 centre;
        float scale = 1f, started;
        bool wasWon;

        /// <summary>Once a frame before the eyes, in a level. `won`: the win screen is up.
        /// `head`: the head in the world; `worldScale`: world units per metre.</summary>
        public void Update(bool won, Vector3 head, float worldScale)
        {
            if (won && !wasWon) Start(head, worldScale);
            wasWon = won;
            // Left with the scene: its object went with it.
            if (go == null && mesh != null) Destroy();
            if (go == null) return;
            float now = Time.unscaledTime;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            bool refill = now - started < Burst;
            bool any = false;
            for (int i = 0; i < Pieces; i++)
            {
                Vector3 p = pos[i];
                if (p.y < Floor)
                {
                    if (!refill)
                    {
                        Hide(i);
                        continue;
                    }
                    p = Spawn(i, Top);
                }
                any = true;
                // A flutter: paper swings sideways as it falls, slowing as it turns flat.
                float s = Mathf.Sin(now * 2.3f + phase[i]);
                p += (vel[i] + new Vector3(s * 0.35f, -Mathf.Abs(s) * 0.25f, Mathf.Cos(now * 1.7f + phase[i]) * 0.3f)) * dt;
                pos[i] = p;
                angle[i] += spin[i] * dt;
                Quaternion q = Quaternion.AngleAxis(angle[i], axis[i]);
                Vector3 a = q * new Vector3(0.026f, 0f, 0f) * scale, b = q * new Vector3(0f, 0.016f, 0f) * scale;
                Vector3 c = centre + p * scale;
                int v = i * 4;
                verts[v] = c - a - b;
                verts[v + 1] = c + a - b;
                verts[v + 2] = c + a + b;
                verts[v + 3] = c - a + b;
            }
            if (!any)
            {
                Destroy();
                return;
            }
            mesh.vertices = verts;
        }

        void Start(Vector3 head, float worldScale)
        {
            Destroy();
            centre = head;
            scale = Mathf.Max(1e-3f, worldScale);
            started = Time.unscaledTime;
            go = new GameObject("BesiegeVR_Confetti");
            go.layer = 0;
            mesh = new Mesh();
            mesh.name = "BesiegeVR confetti";
            mesh.MarkDynamic();
            Color[] colours = new Color[Pieces * 4];
            int[] tris = new int[Pieces * 6];
            for (int i = 0; i < Pieces; i++)
            {
                // The first burst fills the whole column, so it rains at once.
                Spawn(i, Random.Range(Floor * 0.3f, Top));
                Color col = Palette[Random.Range(0, Palette.Length)];
                for (int k = 0; k < 4; k++) colours[i * 4 + k] = col;
                int v = i * 4, t = i * 6;
                tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
            }
            mesh.vertices = verts;
            mesh.colors = colours;
            mesh.triangles = tris;
            // Placed in world coordinates by the vertices: bounds round the whole column.
            mesh.bounds = new Bounds(centre, Vector3.one * (Radius * 2f + Top - Floor) * scale * 2f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            if (material == null)
            {
                // Vertex colour, unlit, both sides (Cull Off).
                Shader s = Shader.Find("Sprites/Default");
                if (s == null) s = Shader.Find("Particles/Alpha Blended");
                material = new Material(s);
                material.name = "BesiegeVR confetti";
            }
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        Vector3 Spawn(int i, float height)
        {
            float a = Random.value * Mathf.PI * 2f;
            // Not straight overhead in the face: from half a metre out, thinning outwards.
            float d = Mathf.Lerp(0.5f, Radius, Mathf.Sqrt(Random.value));
            pos[i] = new Vector3(Mathf.Cos(a) * d, height, Mathf.Sin(a) * d);
            vel[i] = new Vector3(Random.Range(-0.15f, 0.15f), -Fall * Random.Range(0.7f, 1.3f), Random.Range(-0.15f, 0.15f));
            axis[i] = Random.onUnitSphere;
            spin[i] = Random.Range(180f, 720f) * (Random.value < 0.5f ? -1f : 1f);
            angle[i] = Random.Range(0f, 360f);
            phase[i] = Random.Range(0f, 10f);
            return pos[i];
        }

        void Hide(int i)
        {
            int v = i * 4;
            verts[v] = verts[v + 1] = verts[v + 2] = verts[v + 3] = centre;
        }

        /// <summary>The confetti gone (the win screen closed, the scene left, VR stopped).</summary>
        public void Destroy()
        {
            if (go != null) Object.Destroy(go);
            if (mesh != null) Object.Destroy(mesh);
            go = null;
            mesh = null;
        }
    }
}
