using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Small buttons Besiege sets in a corner of a larger one (set on ground and reset rotation on
    /// the machine's move and turn tools; reset rotation and edit grid in the level editor's window)
    /// are hard to hit with a controller ray. Each gets a second click box on its own object, from
    /// its own box out to that corner of the larger button: the whole corner is the small button's.
    /// Unity's mouse events go to the object whose collider is hit, so the click reaches the small
    /// button's own behaviour; its first collider stays its measure (`VrPanes.ButtonCollider`).
    /// Found among the HUD's colliders (a native type, cheap) in a new scene and every 2 s; the
    /// boxes are destroyed when VR stops.
    /// </summary>
    public class VrSubButtons
    {
        readonly List<BoxCollider> boxes = new List<BoxCollider>();
        readonly List<Transform> owners = new List<Transform>();       // the small button of each box
        readonly List<BoxCollider> scratch = new List<BoxCollider>();
        readonly List<BoxCollider> own = new List<BoxCollider>();
        float nextScan;
        int scanScene = -1;

        static readonly System.Reflection.FieldInfo restScale = typeof(ScaleOnMouseOver).GetField("startScale",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

        VrFanUi fan;

        public void Update(VrFanUi fanUi)
        {
            fan = fanUi;
            if (Application.loadedLevel == scanScene && Time.unscaledTime < nextScan) return;
            if (Application.loadedLevel != scanScene) Restore();
            scanScene = Application.loadedLevel;
            nextScan = Time.unscaledTime + 2f;
            for (int i = owners.Count - 1; i >= 0; i--)
                if (owners[i] == null || boxes[i] == null)
                {
                    owners.RemoveAt(i);
                    boxes.RemoveAt(i);
                }
            GameObject hud = GameObject.Find("HUD");
            if (hud == null) return;
            hud.GetComponentsInChildren<BoxCollider>(false, scratch);
            for (int i = 0; i < scratch.Count; i++)
            {
                BoxCollider small = scratch[i];
                if (small == null || !small.enabled) continue;
                Transform s = small.transform;
                if (owners.Contains(s) || s.GetComponent<Collider>() != small) continue;
                if (!VrPanes.IsButton(s)) continue;
                s.GetComponents<BoxCollider>(own);
                if (own.Count > 1) continue;
                Transform parent = s.parent;
                if (parent == null) continue;
                // The larger button: its parent, or a sibling.
                if (TryCorner(small, parent)) continue;
                for (int c = 0; c < parent.childCount; c++)
                {
                    Transform sib = parent.GetChild(c);
                    if (sib != s && sib.gameObject.activeInHierarchy && TryCorner(small, sib)) break;
                }
            }
        }

        // `small` lies in a corner of `big`'s box: a second box on it reaching that corner.
        bool TryCorner(BoxCollider small, Transform big)
        {
            BoxCollider box = big.GetComponent<BoxCollider>();
            if (box == null || !box.enabled) return false;
            if (!VrPanes.IsButton(big)) return Why(small, big, "no button");
            // A sibling is measured at rest: a hovered button is grown by ScaleOnMouseOver; tried
            // again later. A parent's scale (the fan sizes the tools' tiles) carries its child along.
            ScaleOnMouseOver hover = big.GetComponent<ScaleOnMouseOver>();
            if (hover != null && (hover.objToScale == null || hover.objToScale == big) && restScale != null && small.transform.parent != big)
            {
                Vector3 rest = (Vector3)restScale.GetValue(hover);
                if (rest != Vector3.zero && (big.localScale - rest).sqrMagnitude > 1e-4f * rest.sqrMagnitude) return Why(small, big, "grown");
            }
            Transform s = small.transform;
            // The big box's corners in the small button's frame.
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = Centre(box) + Vector3.Scale(box.size * 0.5f, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, 0f));
                Vector3 p = s.InverseTransformPoint(big.TransformPoint(corner));
                x0 = Mathf.Min(x0, p.x);
                x1 = Mathf.Max(x1, p.x);
                y0 = Mathf.Min(y0, p.y);
                y1 = Mathf.Max(y1, p.y);
            }
            Vector3 c = Centre(small), h = small.size * 0.5f;
            float w = x1 - x0, ht = y1 - y0;
            if (w <= 0f || ht <= 0f) return Why(small, big, "flat");
            // A button, not a bar (the level editor's title bar and its close cross).
            if (w > 2f * ht || ht > 2f * w) return Why(small, big, "a bar");
            // Its middle inside the big box, off its middle on both axes, and at most a quarter of it.
            if (c.x <= x0 || c.x >= x1 || c.y <= y0 || c.y >= y1) return Why(small, big, "outside " + x0 + ".." + x1 + ", " + y0 + ".." + y1 + " at " + c);
            float mx = (x0 + x1) * 0.5f, my = (y0 + y1) * 0.5f;
            if (Mathf.Abs(c.x - mx) < 0.15f * w || Mathf.Abs(c.y - my) < 0.15f * ht) return Why(small, big, "middle");
            if (4f * h.x * h.y > 0.25f * w * ht) return Why(small, big, "large");
            float ax0 = c.x < mx ? x0 : c.x - h.x, ax1 = c.x < mx ? c.x + h.x : x1;
            float ay0 = c.y < my ? y0 : c.y - h.y, ay1 = c.y < my ? c.y + h.y : y1;
            BoxCollider corner2 = s.gameObject.AddComponent<BoxCollider>();
            corner2.isTrigger = small.isTrigger;
            corner2.center = new Vector3((ax0 + ax1) * 0.5f, (ay0 + ay1) * 0.5f, c.z);
            corner2.size = new Vector3(ax1 - ax0, ay1 - ay0, small.size.z);
            boxes.Add(corner2);
            owners.Add(s);
            // What a ray through the corner, just inside, meets (the log's proof).
            string hit = "nothing";
            Camera cam = VrPanes.CameraFor(s.gameObject.layer);
            if (cam != null)
            {
                float ix = c.x < mx ? x0 + 0.05f * w : x1 - 0.05f * w, iy = c.y < my ? y0 + 0.05f * ht : y1 - 0.05f * ht;
                Ray ray = cam.ScreenPointToRay(cam.WorldToScreenPoint(s.TransformPoint(new Vector3(ix, iy, c.z))));
                RaycastHit rh;
                if (Physics.Raycast(ray, out rh, cam.farClipPlane, 1 << s.gameObject.layer)) hit = VrName.Of(rh.collider.transform);
            }
            VrLog.Info("sub-button " + VrName.Of(s) + " takes the corner of " + VrName.Of(big) + " (a ray there meets " + hit + ")");
            return true;
        }

        static string trace;
        static bool Why(BoxCollider small, Transform big, string why)
        {
            if (trace == null) trace = System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_SUB") ?? "";
            if (trace.Length > 0) VrLog.Info("sub-button? " + VrName.Of(small.transform) + " in " + VrName.Of(big) + ": " + why);
            return false;
        }

        // Where the game has it: the fan sends colliders away along the camera's ray for a frame.
        Vector3 Centre(BoxCollider b)
        {
            return fan != null ? fan.GameCentre(b) : b.center;
        }

        public void Restore()
        {
            foreach (BoxCollider b in boxes)
                if (b != null) Object.Destroy(b);
            boxes.Clear();
            owners.Clear();
            scanScene = -1;
        }
    }
}
