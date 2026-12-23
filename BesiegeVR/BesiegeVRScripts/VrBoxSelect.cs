using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Box selection with the controller's ray. Besiege's own (`SelectionTool.ProcessDragSelecting`)
    /// is a rectangle on the screen that starts once the cursor has moved `Screen.height / 80` with
    /// the button down; the world pointer's pixel stands still, so it never starts in VR. Here the
    /// rectangle is spanned by rays: pull the trigger in the world, sweep the ray, and everything whose
    /// centre lies in the pyramid between the ray at the press and the ray now, from the hand where it
    /// was at the press, is selected, live, as Besiege does on the monitor (the machine's
    /// `BuildingBlocks`, or for level objects `LevelEditor.Instance.Entities`; `GetCenter`, the active selection tool's `Select` and `Deselect`). Without Shift the selection is
    /// cleared when the box starts (`DeselectAll`), with Shift (the other hand's trigger) it adds. The
    /// pyramid is drawn see-through into the eyes while it is open, its edges dashed as Besiege's
    /// rectangle is (each dash a thin cross of two quads, seen from any side, all of one size in the
    /// play space, more of them on longer edges). Nothing starts on a menu, on a
    /// gizmo (`StatMaster.Mode.isTranslating` and the rest), during a simulation, or where Besiege's
    /// own tool would not drag (`CanDrag`, `hudOccluding`, `gizmoOccluding`).
    /// </summary>
    public class VrBoxSelect
    {
        const float StartDegrees = 1.5f;
        /// <summary>BESIEGEVR_TEST_BOX: no controller parks the mouse off the HUD, so `hudOccluding` is not asked.</summary>
        public bool Test;     // the ray turned this far from the press: the box opens

        bool wasHeld, pressed, open, additive;
        SelectionTool tool;
        Vector3 o, f, r, u;                   // the box's apex and frame, fixed at the press
        Vector2 a, b;                         // its corners on the plane one unit out along f
        Vector3 pressDir;
        float reach = 10f;
        readonly HashSet<long> ours = new HashSet<long>();
        readonly List<ISelectable> add = new List<ISelectable>(), drop = new List<ISelectable>();
        readonly List<long> dropIds = new List<long>();
        readonly List<ISelectable> candidates = new List<ISelectable>();
        static readonly List<SelectionTool.AdditionalData> none = new List<SelectionTool.AdditionalData>();
        GameObject shape;
        Mesh mesh;
        readonly Vector3[] verts = new Vector3[5];
        readonly Color[] colours = new Color[5];
        static readonly int[] tris = { 0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 1, 1, 2, 3, 1, 3, 4 };
        bool logged, trisSet;
        // The dashed edges: one mesh of up to MaxDashes dashes, unused ones folded to a point.
        const int MaxDashes = 3000;
        // Dashes: near the hand 3 cm long and 6 mm wide (play-space metres), further out a fixed
        // angle as seen from the hand (2.5 % and 0.5 % of the distance), so the far ones stay
        // visible: 5 cm long and 8 mm wide all along, they were a few pixels thin beyond a metre.
        const float DashMetres = 0.03f, DashWidthMetres = 0.006f, DashAngle = 0.025f, WidthAngle = 0.005f;
        static readonly Color DashColour = new Color(1f, 1f, 1f, 0.95f);
        float drawScale = 1f;
        GameObject edges;
        Mesh edgeMesh;
        readonly Vector3[] dashVerts = new Vector3[MaxDashes * 8];
        readonly Color[] dashColours = new Color[MaxDashes * 8];
        int dashCount;
        string sceneLogged;
        int refusedLogs;

        /// <param name="held">The pointing trigger is down.</param>
        /// <param name="free">The ray is in the world, on no menu: a press here may open a box.</param>
        public void Update(bool level, Vector3 origin, Vector3 dir, bool held, bool free, float scale)
        {
            bool press = held && !wasHeld;
            wasHeld = held;
            // Once a scene, the first press: everything that decides whether a box can open.
            if (Input.GetMouseButton(0) && sceneLogged != Application.loadedLevelName)
            {
                sceneLogged = Application.loadedLevelName;
                refusedLogs = 0;
                SelectionTool t = ActiveTool();
                VrLog.Info("box select: first press in " + sceneLogged + ": held " + held + ", free " + free + ", level " + level
                           + ", simulating " + StatMaster.levelSimulating + ", shift " + (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                           + ", tool " + (t != null ? t.GetType().Name : "none") + ", can drag " + (t != null && t.CanDrag())
                           + ", advanced " + StatMaster.advancedBuilding + ", hud " + StatMaster.hudOccluding + ", gizmo " + StatMaster.gizmoOccluding
                           + ", handle " + Gizmo() + ", editing level " + AddPiece.isEditingLevel + ", block editor " + (AdvancedBlockEditor.Instance != null)
                           + (AdvancedBlockEditor.Instance != null && AdvancedBlockEditor.Instance.selectionController != null
                              ? " (its tool active " + AdvancedBlockEditor.Instance.selectionController.active + ")" : ""));
            }
            if (!held || !level || StatMaster.levelSimulating)
            {
                Close();
                pressed = false;
                return;
            }
            if (press)
            {
                Close();
                tool = ActiveTool();
                pressed = free && tool != null && tool.CanDrag() && (Test || !StatMaster.hudOccluding) && !StatMaster.gizmoOccluding && !Gizmo();
                if (!pressed)
                {
                    if (refusedLogs++ < 8)   // the first few refused presses a scene: the reason matters
                    {
                        VrLog.Info("box select: press refused: free " + free + ", tool " + (tool != null ? tool.GetType().Name : "none")
                                   + ", can drag " + (tool != null && tool.CanDrag()) + ", hud " + StatMaster.hudOccluding
                                   + ", gizmo " + StatMaster.gizmoOccluding + ", handle " + Gizmo()
                                   + ", block editor " + (AdvancedBlockEditor.Instance != null));
                    }
                    return;
                }
                o = origin;
                pressDir = dir.normalized;
                f = pressDir;
                r = Vector3.Cross(Vector3.up, f);
                if (r.sqrMagnitude < 1e-4f) r = Vector3.Cross(Vector3.forward, f);
                r.Normalize();
                u = Vector3.Cross(f, r);
                a = Vector2.zero;
                RaycastHit hit;
                reach = Physics.Raycast(origin, dir, out hit, 3000f, ~(1 << 2), QueryTriggerInteraction.Ignore) ? hit.distance : 10f * scale;
                return;
            }
            if (!pressed || tool == null) return;
            if (Gizmo())
            {
                Close();
                pressed = false;
                return;
            }
            dir.Normalize();
            if (!open)
            {
                if (Vector3.Angle(pressDir, dir) < StartDegrees) return;
                open = true;
                additive = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (!additive) tool.DeselectAll(true, true);
                ours.Clear();
                VrLog.Info("box select: opened" + (additive ? ", adding" : "") + " with " + tool.GetType().Name);
            }
            float df = Vector3.Dot(dir, f);
            if (df > 0.05f) b = new Vector2(Vector3.Dot(dir, r) / df, Vector3.Dot(dir, u) / df);
            // The pyramid ends just past the farthest thing in it; holding nothing, where the press ray
            // met something but at most 5 m (play space). Out to whatever the rays met, it reached the
            // ground far beyond the machine (200 units), where the level's fog hid it.

            float x0 = Mathf.Min(a.x, b.x), x1 = Mathf.Max(a.x, b.x), y0 = Mathf.Min(a.y, b.y), y1 = Mathf.Max(a.y, b.y);
            add.Clear();
            drop.Clear();
            dropIds.Clear();
            bool blocks = tool is BlockSelectionTool;
            float far = 0f;
            // Blocks from the machine itself, level objects from the level editor's own list:
            // `ReferenceMaster.Selectables` was empty for both.
            List<ISelectable> all = candidates;
            candidates.Clear();
            if (blocks)
            {
                Machine machine = Machine.Active();
                // Each read of `BuildingBlocks` copies the whole list: once.
                List<BlockBehaviour> built = machine != null ? machine.BuildingBlocks : null;
                for (int i = 0; built != null && i < built.Count; i++)
                    if (built[i] != null) candidates.Add(built[i]);
            }
            else if (LevelEditor.Instance != null)
            {
                List<LevelEntity> entities = LevelEditor.Instance.Entities;
                for (int i = 0; entities != null && i < entities.Count; i++)
                    if (entities[i] != null) candidates.Add(entities[i]);
            }
            for (int i = 0; all != null && i < all.Count; i++)
            {
                ISelectable s = all[i];
                if (s == null || s.IsDestroyed) continue;
                if (blocks ? !(s is BlockBehaviour) : !(s is LevelEntity)) continue;
                Vector3 v = s.GetCenter() - o;
                float d = Vector3.Dot(v, f);
                bool inside = false;
                if (d > 0f)
                {
                    float x = Vector3.Dot(v, r) / d, y = Vector3.Dot(v, u) / d;
                    inside = x >= x0 && x <= x1 && y >= y0 && y <= y1;
                }
                long id = s.identifier;
                if (inside)
                {
                    far = Mathf.Max(far, d);
                    if (!s.IsSelected)
                    {
                        add.Add(s);
                        ours.Add(id);
                    }
                }
                else if (ours.Contains(id))
                {
                    if (s.IsSelected) drop.Add(s);
                    dropIds.Add(id);
                }
            }
            for (int i = 0; i < dropIds.Count; i++) ours.Remove(dropIds[i]);
            if (add.Count > 0 || drop.Count > 0) VrHaptics.BoxChanged(add.Count > 0);
            if (drop.Count > 0) tool.Deselect(drop, false);
            if (add.Count > 0) tool.Select(add, true, false, none);
            if (!logged && (add.Count > 0 || drop.Count > 0))
            {
                logged = true;
                VrLog.Info("box select: " + add.Count + " in, " + drop.Count + " out" + (additive ? ", adding" : "") + " (logged once)");
            }
            drawScale = scale;
            Draw(x0, x1, y0, y1, far > 0f ? far * 1.1f : Mathf.Min(reach, 5f * scale));
        }

        static bool Gizmo()
        {
            return StatMaster.Mode.isTranslating || StatMaster.Mode.isRotating || StatMaster.Mode.isScaling;
        }

        // The selection tool in use: the level editor's while the level is edited (`AddPiece.isEditingLevel`),
        // else the machine's. The level editor's tool stays `active` while a machine is built in that
        // scene too, and taken then it refused every box (its CanSelect wants the level edited).
        static SelectionTool ActiveTool()
        {
            if (StatMaster.isMP && AddPiece.isEditingLevel && LevelEditor.Instance != null
                && LevelEditor.Instance.selectionController != null && LevelEditor.Instance.selectionController.active)
                return LevelEditor.Instance.selectionController;
            if (AdvancedBlockEditor.Instance != null && AdvancedBlockEditor.Instance.selectionController != null
                && AdvancedBlockEditor.Instance.selectionController.active)
                return AdvancedBlockEditor.Instance.selectionController;
            return null;
        }

        // The pyramid: apex at the hand, its far face `length` out along the press ray.
        void Draw(float x0, float x1, float y0, float y1, float length)
        {
            if (shape == null)
            {
                Shader s = Shader.Find("Sprites/Default");
                if (s == null) return;
                shape = new GameObject("BesiegeVR BoxSelect");
                Object.DontDestroyOnLoad(shape);
                mesh = new Mesh();
                mesh.MarkDynamic();
                shape.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer mr = shape.AddComponent<MeshRenderer>();
                mr.sharedMaterial = new Material(s);
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                colours[0] = new Color(0.6f, 0.85f, 1f, 0.06f);
                for (int i = 1; i < 5; i++) colours[i] = new Color(0.6f, 0.85f, 1f, 0.3f);
            }
            shape.SetActive(true);
            shape.transform.position = o;
            shape.transform.rotation = Quaternion.identity;
            verts[0] = Vector3.zero;
            verts[1] = (f + r * x0 + u * y0) * length;
            verts[2] = (f + r * x1 + u * y0) * length;
            verts[3] = (f + r * x1 + u * y1) * length;
            verts[4] = (f + r * x0 + u * y1) * length;
            mesh.vertices = verts;
            mesh.colors = colours;
            if (!trisSet) mesh.triangles = tris;
            trisSet = true;
            mesh.RecalculateBounds();
            DrawEdges(length);
        }

        // All eight edges dashed: every dash the same length, gap and width in the play space
        // whatever the box's size. The pattern is fixed where the box started and never slides
        // along an edge: the edges from the hand count from the hand, the far rectangle's from the
        // press ray's corner (`a`), so sweeping the box larger reveals more dashes and smaller
        // hides them again, like an arm in a sleeve; each dash's colour is its own, by its place.
        void DrawEdges(float length)
        {
            if (edges == null)
            {
                edges = new GameObject("BesiegeVR BoxSelect edges");
                edges.transform.SetParent(shape.transform, false);
                edgeMesh = new Mesh();
                edgeMesh.MarkDynamic();
                int[] t = new int[MaxDashes * 12];
                for (int i = 0; i < MaxDashes * 2; i++)
                {
                    int v = i * 4, k = i * 6;
                    t[k] = v; t[k + 1] = v + 1; t[k + 2] = v + 2;
                    t[k + 3] = v; t[k + 4] = v + 2; t[k + 5] = v + 3;
                }
                edgeMesh.vertices = dashVerts;
                edgeMesh.colors = dashColours;
                edgeMesh.triangles = t;
                edges.AddComponent<MeshFilter>().sharedMesh = edgeMesh;
                MeshRenderer er = edges.AddComponent<MeshRenderer>();
                er.sharedMaterial = shape.GetComponent<MeshRenderer>().sharedMaterial;
                er.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                er.receiveShadows = false;
            }
            dashCount = 0;
            float dMin = DashMetres * drawScale, wMin = DashWidthMetres * drawScale;
            // From the hand: each dash as long as the distance asks, its gap as long, counted
            // from the hand, so a dash keeps its place along the edge however long it grows.
            for (int k = 1; k <= 4; k++)
            {
                float len = verts[k].magnitude;
                if (len < 1e-4f) continue;
                Vector3 dir = verts[k] / len;
                float at = 0f;
                while (at < len && dashCount < MaxDashes)
                {
                    float d = Mathf.Max(dMin, DashAngle * at);
                    float end = Mathf.Min(at + d, len);
                    Dash(dir * at, dir * end, Mathf.Max(wMin, WidthAngle * (at + end) * 0.5f));
                    at += 2f * d;
                }
            }
            // The far rectangle: dashes a fixed angle long on the plane a unit out (so they keep
            // their place as the rectangle moves nearer or further), counted from the press corner's
            // coordinate along each side, whichever way the side runs.
            float du = Mathf.Max(dMin / length, DashAngle), w = Mathf.Max(wMin, WidthAngle * length);
            Vector3 origin = (f + r * a.x + u * a.y) * length;
            float xa = Mathf.Min(a.x, b.x), xb = Mathf.Max(a.x, b.x), ya = Mathf.Min(a.y, b.y), yb = Mathf.Max(a.y, b.y);
            for (int side = 0; side < 2; side++)
            {
                float y = side == 0 ? ya : yb;
                Pattern(origin + u * ((y - a.y) * length), r * length, xa - a.x, xb - a.x, du, w);
                float x = side == 0 ? xa : xb;
                Pattern(origin + r * ((x - a.x) * length), u * length, ya - a.y, yb - a.y, du, w);
            }
            for (int i = dashCount * 8; i < dashVerts.Length; i++) dashVerts[i] = Vector3.zero;
            for (int i = 0; i < dashColours.Length; i++) dashColours[i] = DashColour;
            edgeMesh.vertices = dashVerts;
            edgeMesh.colors = dashColours;
            edgeMesh.RecalculateBounds();
        }

        // The dashes of a line through `zero` along `step` (one unit of the pattern's coordinate)
        // between s0 and s1: dash n covers [2n, 2n + 1) dashes from `zero`, cut at the line's ends.
        void Pattern(Vector3 zero, Vector3 step, float s0, float s1, float dash, float width)
        {
            if (s1 - s0 < 1e-5f || dash <= 0f) return;
            int n = Mathf.FloorToInt(s0 / (2f * dash));
            for (; dashCount < MaxDashes; n++)
            {
                float d0 = n * 2f * dash, d1 = d0 + dash;
                if (d0 >= s1) break;
                float c0 = Mathf.Max(d0, s0), c1 = Mathf.Min(d1, s1);
                if (c1 - c0 < 1e-6f) continue;
                Dash(zero + step * c0, zero + step * c1, width);
            }
        }

        void Dash(Vector3 p0, Vector3 p1, float w)
        {
            Vector3 d = (p1 - p0).normalized;
            Vector3 a = Vector3.Cross(d, Mathf.Abs(d.y) < 0.9f ? Vector3.up : Vector3.right).normalized * (w * 0.5f);
            Vector3 b = Vector3.Cross(d, a);
            int v = dashCount * 8;
            dashVerts[v] = p0 - a; dashVerts[v + 1] = p0 + a; dashVerts[v + 2] = p1 + a; dashVerts[v + 3] = p1 - a;
            dashVerts[v + 4] = p0 - b; dashVerts[v + 5] = p0 + b; dashVerts[v + 6] = p1 + b; dashVerts[v + 7] = p1 - b;
            dashCount++;
        }

        void Close()
        {
            open = false;
            ours.Clear();
            if (shape != null) shape.SetActive(false);
        }

        public void Restore()
        {
            Close();
            if (shape != null)
            {
                MeshRenderer mr = shape.GetComponent<MeshRenderer>();
                if (mr != null && mr.sharedMaterial != null) Object.Destroy(mr.sharedMaterial);
                Object.Destroy(shape);
            }
            if (mesh != null) Object.Destroy(mesh);
            if (edgeMesh != null) Object.Destroy(edgeMesh);
            edges = null;
            edgeMesh = null;
            shape = null;
            mesh = null;
            trisSet = false;
        }
    }
}
