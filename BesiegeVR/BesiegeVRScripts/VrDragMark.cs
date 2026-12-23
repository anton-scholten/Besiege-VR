using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The mark of Besiege's own drag god tool (`HUD/GOD TOOLS/GodHandTool`, StatMaster.GodTools.DragMode):
    /// a square on what is held and a dashed line to the pointer. Besiege draws it on the HUD, moved
    /// about the screen (GodHandController), so in the headset it was a menu with handles. While VR runs
    /// the HUD's parts are not drawn and the same square, line and dot, in Besiege's materials, stand in
    /// the world instead: the square on the point of the block or level object that was grabbed, the line
    /// to where the controller ray pulls it. On the handles' layer (`3D Hud Cam`, which clears depth for
    /// the eyes), so the body does not hide them, as on the monitor; there only while the eyes render.
    /// </summary>
    public class VrDragMark
    {
        const int Layer = 23;
        // Sizes as seen from the head: parts of the distance, so the mark looks alike near and far
        // (on the monitor the square is 30 px of 1440 high, about one degree).
        const float Square = 0.024f, Dot = 0.2f * Square, End = 0.35f * Square, Line = 0.005f, Dash = 0.027f;

        static readonly System.Reflection.FieldInfo jointField = typeof(DragRigidbody).GetField("extraJoint",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        GodHandController tool;
        Renderer[] flat;            // the HUD's own parts, not drawn while VR runs
        float nextLook;
        GameObject root;
        Transform square, dot, end, line;
        Mesh quad, strip;
        Material dashes;
        readonly Vector3[] stripVerts = new Vector3[4];
        readonly Vector2[] stripUvs = new Vector2[4];
        bool logged;

        /// <summary>Once a frame: the tool found when it is first switched on, its HUD parts hidden.</summary>
        public void Update()
        {
            if (tool != null || !StatMaster.GodTools.DragMode || Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 1f;
            tool = Object.FindObjectOfType<GodHandController>();
            if (tool == null || tool.visHolder == null) return;
            flat = tool.visHolder.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in flat) r.enabled = false;
            Build();
        }

        void Build()
        {
            if (root != null) Object.Destroy(root);
            Renderer sq = tool.squareIcon1 != null ? tool.squareIcon1.GetComponent<Renderer>() : null;
            Renderer ln = tool.lineObj != null ? tool.lineObj.GetComponentInChildren<LineRenderer>(true) : null;
            Renderer fill = null;   // the plain white of the square's dot and of the line's end
            foreach (Renderer r in flat)
                if (r != sq && r is MeshRenderer) fill = r;
            if (quad == null)
            {
                quad = new Mesh();
                quad.vertices = new Vector3[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
                quad.uv = new Vector2[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
                quad.triangles = new int[] { 0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3 };
                strip = new Mesh();
                strip.MarkDynamic();
                strip.vertices = stripVerts;
                strip.triangles = new int[] { 0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3 };
            }
            root = new GameObject("BesiegeVR_DragMark");
            line = Part("Line", strip, ln);
            if (ln != null)
            {
                // A copy: Besiege stretches its own over the HUD line's length every frame (DrawLineRender).
                if (dashes != null) Object.Destroy(dashes);
                dashes = new Material(ln.sharedMaterial);
                dashes.mainTextureScale = Vector2.one;
                line.GetComponent<MeshRenderer>().sharedMaterial = dashes;
            }
            square = Part("Square", quad, sq);
            dot = Part("Dot", quad, fill);
            end = Part("End", quad, fill);
            root.SetActive(false);
        }

        Transform Part(string name, Mesh mesh, Renderer like)
        {
            GameObject g = new GameObject("BesiegeVR_Drag" + name);
            g.layer = Layer;
            g.transform.parent = root.transform;
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = g.AddComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (like != null) r.sharedMaterial = like.sharedMaterial;
            else r.enabled = false;
            return g.transform;
        }

        /// <summary>Before the eyes render: on the held body, facing the head. Hide() after them.</summary>
        public void Show(Vector3 head)
        {
            if (tool == null || root == null || jointField == null || tool.dragRigidbody == null) return;
            FixedJoint joint = jointField.GetValue(tool.dragRigidbody) as FixedJoint;
            Rigidbody held = joint != null ? joint.connectedBody : null;
            Rigidbody pull = tool.dragRigidbody.springBody;
            if (held == null || pull == null) return;
            // On the body itself: the joint's own body between it and the pull is interpolated apart.
            Vector3 at = held.transform.TransformPoint(joint.connectedAnchor);
            Vector3 to = pull.transform.position;
            float dAt = Vector3.Distance(head, at), dTo = Vector3.Distance(head, to);
            if (dAt < 1e-3f || dTo < 1e-3f) return;
            Place(square, at, head, Square * dAt);
            Place(dot, at, head, Dot * dAt);
            Place(end, to, head, End * dTo);
            Vector3 along = to - at;
            Vector3 sideAt = Vector3.Cross(along, at - head).normalized * (Line * 0.5f * dAt);
            Vector3 sideTo = Vector3.Cross(along, to - head).normalized * (Line * 0.5f * dTo);
            stripVerts[0] = at - sideAt;
            stripVerts[1] = to - sideTo;
            stripVerts[2] = to + sideTo;
            stripVerts[3] = at + sideAt;
            float tiles = along.magnitude / (Dash * dAt);
            stripUvs[1] = new Vector2(tiles, 0f);
            stripUvs[2] = new Vector2(tiles, 1f);
            stripUvs[3] = new Vector2(0f, 1f);
            strip.vertices = stripVerts;
            strip.uv = stripUvs;
            strip.RecalculateBounds();
            root.SetActive(true);
            if (!logged)
            {
                logged = true;
                VrLog.Info("drag tool: holding " + held.name + ", mark at " + at + " (" + dAt.ToString("F1") + " from the head), Besiege's at "
                           + joint.transform.position + ", pulled to " + to);
            }
        }

        static void Place(Transform t, Vector3 at, Vector3 head, float size)
        {
            t.position = at;
            t.rotation = Quaternion.LookRotation(at - head, Vector3.up);
            t.localScale = new Vector3(size, size, size);
        }

        public void Hide()
        {
            if (root != null) root.SetActive(false);
        }

        /// <summary>VR stops: Besiege's own mark is drawn again.</summary>
        public void Restore()
        {
            if (flat != null)
                foreach (Renderer r in flat)
                    if (r != null) r.enabled = true;
            flat = null;
            tool = null;
            logged = false;
            nextLook = 0f;
            if (root != null) Object.Destroy(root);
            if (quad != null) Object.Destroy(quad);
            if (strip != null) Object.Destroy(strip);
            if (dashes != null) Object.Destroy(dashes);
            dashes = null;
            root = null;
            quad = null;
            strip = null;
        }
    }
}
