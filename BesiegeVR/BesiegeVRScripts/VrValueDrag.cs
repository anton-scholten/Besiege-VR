using System.Collections.Generic;
using Selectors;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Besiege's value boxes (`Selectors.ValueHolder`: a tool's step, a block's slider values) as
    /// drag sliders. Pressed and dragged sideways more than 12 pixels, a box stops taking text and
    /// its value moves along a ruler of marks worth stopping at, evenly spaced (rotation 0, 11.25,
    /// 22.5, 30, 45...), between them in proportion, and catches on a mark it comes near, as the
    /// time knob does. The ruler is drawn above the box while dragging, as a child named as a tip,
    /// so it rises in front of its menu as Besiege's tips do. A click without a drag is Besiege's
    /// as before: the box takes text.
    /// </summary>
    public class VrValueDrag
    {
        const float StartPixels = 12f;      // sideways travel before a press is a drag
        const float Spacing = 70f;          // pixels between marks
        const float Catch = 0.18f;          // of a mark's spacing: within it, the value is the mark
        const int Shown = 9;                // marks drawn at once

        // Without a line in the rulers' files (VrRulers) and without a range of its own.
        static readonly float[] Nice = { 0f, 0.1f, 0.25f, 0.5f, 1f, 2f, 5f, 10f, 25f, 50f, 100f, 250f, 500f, 1000f };

        ValueHolder held;
        Camera heldCamera;
        float startX, startU, startValue;
        bool dragging;
        int feltMark;   // the mark last felt (VrHaptics)
        int unfocusFrames;
        float[] marks;
        float ruleMin, ruleMax;
        readonly List<float> markList = new List<float>();
        readonly HashSet<string> logged = new HashSet<string>();

        // The ruler: ticks over a base line and the marks' values, one local unit a pixel.
        GameObject ruler;
        Mesh rulerMesh;
        readonly List<TextMesh> labels = new List<TextMesh>();
        readonly List<Vector3> rv = new List<Vector3>();
        readonly List<Color> rc = new List<Color>();
        readonly List<int> rt = new List<int>();
        Material rulerMaterial;
        bool rulerPlaced;
        Vector3 rulerLocalPos, rulerLocalScale;
        Quaternion rulerLocalRot;

        static readonly System.Reflection.MethodInfo onValueChanged = typeof(ValueHolder).GetMethod("OnValueChanged",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        public bool Dragging { get { return dragging; } }

        const string RulerName = "BesiegeVR Ruler Tooltip";
        const float TickHalf = 1.5f;   // half a tick's width
        const float RulerTop = 44f;    // above the tallest value (20 px glyphs from 6 up)

        /// <summary>The ruler, raised as a tip: keyed by brightness alone (VrPane.Linear).</summary>
        /// <summary>The box being dragged now (or held off typing just after), else null: the fan
        /// keeps the popup round it where it was, so its picture does not move as the text changes.</summary>
        public static Transform Dragged;
        /// <summary>The box pressed on (dragging or not yet), and the frame the press came: what
        /// shows it keeps the place it had before the press (VrFanUi.HoldWhileDragged).</summary>
        public static Transform Pressed;
        public static int PressedFrame = -1;

        public static bool IsRuler(Transform t)
        {
            return t.name == RulerName;
        }

        /// <summary>A press on a value box is held (dragging or not yet): no box selection starts.</summary>
        public bool Busy { get { return held != null; } }

        // The mouse's x eased over 60 ms: the hand's tremor on a menu shown 1.6 times its size
        // moved the value back and forth by a pixel or two every frame.
        float smoothX;
        const float SmoothSeconds = 0.06f;

        /// <summary>Each frame: `down` the button went down this frame, `heldDown` it is down,
        /// `mouse` the mouse in screen pixels (Unity's, bottom-left origin).</summary>
        public void Update(bool down, bool heldDown, Vector3 mouse)
        {
            if (unfocusFrames > 0)
            {
                unfocusFrames--;
                if (held != null) held.IsFocused = false;
                if (unfocusFrames == 0) held = null;
            }
            if (down && unfocusFrames == 0)
            {
                held = HolderAt(mouse, out heldCamera);
                dragging = false;
                if (held != null)
                {
                    PressedFrame = Time.frameCount;
                    startX = mouse.x;
                    smoothX = mouse.x;
                    startValue = held.ValueNumber;
                }
            }
            Dragged = held != null && (dragging || unfocusFrames > 0) ? held.transform : null;
            Pressed = held != null ? held.transform : null;
            if (held == null || unfocusFrames > 0) return;
            if (!heldDown)
            {
                if (dragging)
                {
                    // Besiege focuses a box on the release that ends a click: held off a few frames.
                    unfocusFrames = 3;
                    dragging = false;
                    HideRuler();
                }
                else held = null;
                return;
            }
            smoothX += (mouse.x - smoothX) * (1f - Mathf.Exp(-Time.unscaledDeltaTime / SmoothSeconds));
            float dx = smoothX - startX;
            if (!dragging)
            {
                if (Mathf.Abs(dx) < StartPixels) return;
                dragging = true;
                rulerPlaced = false;
                Dragged = held.transform;
                string where;
                marks = MarksFor(held, out where);
                startU = ToU(marks, startValue);
                feltMark = Mathf.RoundToInt(startU);
                // Each field once: the names to write its line in the rulers' files by.
                if (logged.Add(where))
                    VrLog.Info("value drag: " + where + " from " + startValue + ", range " + held.minValue + ".." + held.maxValue
                               + ", marks " + Format(marks[0]) + ".." + Format(marks[marks.Length - 1]) + " (" + marks.Length + ")");
            }
            held.IsFocused = false;
            float u = Mathf.Clamp(startU + (dx - Mathf.Sign(dx) * StartPixels) / Spacing, 0f, marks.Length - 1);
            float nearest = Mathf.Round(u);
            if (Mathf.Abs(u - nearest) < Catch) u = nearest;
            if (u == nearest && (int)nearest != feltMark)
            {
                feltMark = (int)nearest;
                VrHaptics.Detent(VrHaptics.Pointing, feltMark == 0 || feltMark == marks.Length - 1);
            }
            float v = FromU(marks, u);
            if (held.maxValue > held.minValue) v = Mathf.Clamp(v, held.minValue, held.maxValue);
            v = Mathf.Clamp(v, ruleMin, ruleMax);
            if (Mathf.Abs(v - held.ValueNumber) > 1e-6f)
            {
                // ValueNumber shows the value; what uses it (the tools' steps, a block's
                // slider) listens to ValueChanged, raised as when a typed value is committed.
                held.ValueNumber = v;
                if (onValueChanged != null) onValueChanged.Invoke(held, null);
            }
            DrawRuler(u);
        }

        public void Restore()
        {
            if (ruler != null) Object.Destroy(ruler);
            ruler = null;
            labels.Clear();
            held = null;
            dragging = false;
            unfocusFrames = 0;
            Dragged = null;
            Pressed = null;
        }

        // The value box under the mouse: a ray through the interface camera of each box's layer.
        static ValueHolder HolderAt(Vector3 mouse, out Camera camera)
        {
            camera = null;
            for (int layer = 0; layer < 32; layer++)
            {
                // Every layer an interface camera draws, not the world's: the block mapper's boxes are
                // on a layer of their own (19, `HUD Cam (Late)`), and only 13, 23 and 5 were tried.
                Camera c = VrPanes.CameraFor(layer);
                if (c == null || c == Camera.main || !c.pixelRect.Contains(mouse)) continue;
                // Every hit, nearest first: the mapper's backing has a collider of its own in front.
                RaycastHit[] hits = Physics.RaycastAll(c.ScreenPointToRay(mouse), c.farClipPlane, 1 << layer, QueryTriggerInteraction.Collide);
                ValueHolder best = null;
                float bestDistance = float.MaxValue;
                for (int i = 0; i < hits.Length; i++)
                {
                    ValueHolder h = hits[i].collider.GetComponentInParent<ValueHolder>();
                    if (h == null || !h.isActiveAndEnabled || hits[i].distance >= bestDistance) continue;
                    best = h;
                    bestDistance = hits[i].distance;
                }
                if (best == null) continue;
                camera = c;
                return best;
            }
            return null;
        }

        float[] MarksFor(ValueHolder h, out string where)
        {
            ruleMin = float.NegativeInfinity;
            ruleMax = float.PositiveInfinity;
            VrRulers.Rule rule = VrRulers.For(h, out where);
            markList.Clear();
            if (rule != null)
            {
                ruleMin = rule.Min;
                ruleMax = rule.Max;
                for (int i = 0; i < rule.Marks.Length; i++)
                    if (!(h.maxValue > h.minValue) || (rule.Marks[i] >= h.minValue && rule.Marks[i] <= h.maxValue))
                        if (rule.Marks[i] >= ruleMin && rule.Marks[i] <= ruleMax) markList.Add(rule.Marks[i]);
                if (markList.Count >= 2) return markList.ToArray();
                markList.Clear();
                where += " (its marks are outside the field's range)";
            }
            else where += " (no line)";
            if (h.maxValue > h.minValue && h.maxValue - h.minValue < 100000f
                && !float.IsInfinity(h.maxValue) && !float.IsInfinity(h.minValue))
            {
                for (int i = 0; i <= 10; i++) markList.Add(h.minValue + (h.maxValue - h.minValue) * i / 10f);
                return markList.ToArray();
            }
            if (h.negativeNumbers)
                for (int i = Nice.Length - 1; i > 0; i--) markList.Add(-Nice[i]);
            for (int i = 0; i < Nice.Length; i++)
                if (!(h.maxValue > h.minValue) || (Nice[i] >= h.minValue && Nice[i] <= h.maxValue)) markList.Add(Nice[i]);
            if (markList.Count < 2) { markList.Clear(); markList.AddRange(Nice); }
            return markList.ToArray();
        }

        // A value's place on the marks (index, fractional between two), and back.
        static float ToU(float[] m, float v)
        {
            if (v <= m[0]) return 0f;
            for (int i = 1; i < m.Length; i++)
                if (v <= m[i]) return i - 1 + (v - m[i - 1]) / Mathf.Max(1e-6f, m[i] - m[i - 1]);
            return m.Length - 1;
        }

        static float FromU(float[] m, float u)
        {
            int i = Mathf.Clamp(Mathf.FloorToInt(u), 0, m.Length - 2);
            return Mathf.Lerp(m[i], m[i + 1], u - i);
        }

        public static string PathOf(Transform t)
        {
            string p = t.name;
            for (Transform q = t.parent; q != null; q = q.parent) p = q.name + "/" + p;
            return p;
        }

        void HideRuler()
        {
            if (ruler != null) ruler.SetActive(false);
        }

        // The ruler above the box, its marks sliding under a fixed pointer at the box's middle.
        void DrawRuler(float u)
        {
            Renderer box = held.BG != null ? held.BG.GetComponent<Renderer>() : held.GetComponentInChildren<Renderer>();
            if (box == null || heldCamera == null) return;
            if (ruler == null) MakeRuler();
            if (ruler.transform.parent != held.transform) ruler.transform.SetParent(held.transform, false);
            ruler.layer = held.gameObject.layer;
            for (int i = 0; i < labels.Count; i++) labels[i].gameObject.layer = ruler.layer;
            ruler.SetActive(true);
            // Placed once a drag, then kept in the box's own frame: Besiege sizes the box's backing
            // to its text, and centred on it afresh every frame the ruler slid along the tool as the
            // value changed.
            if (!rulerPlaced)
            {
                Bounds b = box.bounds;
                Vector3 top = heldCamera.WorldToScreenPoint(new Vector3(b.center.x, b.max.y, b.center.z));
                float upp = heldCamera.orthographic ? 2f * heldCamera.orthographicSize / heldCamera.pixelHeight
                                                    : (heldCamera.ScreenToWorldPoint(top + Vector3.right).x - heldCamera.ScreenToWorldPoint(top).x);
                Vector3 at = heldCamera.ScreenToWorldPoint(top + new Vector3(0f, 48f, 0f));
                ruler.transform.position = at - heldCamera.transform.forward * (upp * 20f);
                ruler.transform.rotation = heldCamera.transform.rotation;
                Vector3 lossyParent = ruler.transform.parent.lossyScale;
                ruler.transform.localScale = new Vector3(upp / Mathf.Max(1e-6f, lossyParent.x), upp / Mathf.Max(1e-6f, lossyParent.y), 1f);
                rulerLocalPos = ruler.transform.localPosition;
                rulerLocalRot = ruler.transform.localRotation;
                rulerLocalScale = ruler.transform.localScale;
                rulerPlaced = true;
            }
            else
            {
                ruler.transform.localPosition = rulerLocalPos;
                ruler.transform.localRotation = rulerLocalRot;
                ruler.transform.localScale = rulerLocalScale;
            }

            rv.Clear(); rc.Clear(); rt.Clear();
            // No backing: the marks and their values over a base line, as wide at every value so
            // the ruler's rectangle (it rises as a tip, measured by what it draws) never changes
            // and its tile does not shimmer as the marks slide. Values fade out towards the ends,
            // so the ones near the pointer read.
            // Drawn over black and keyed by brightness alone in the headset (VrPane.Linear): a mark's
            // alpha is how much it shows, so ticks, values and the base line all fade to nothing
            // towards the ends rather than to grey.
            float half = Spacing * Shown * 0.5f + 30f;
            // The base line runs from the first mark to the last, no further: past them it went on
            // to the ruler's ends as if there were values there. It ends at the end ticks' outer
            // edges (half a tick past their middles), or their outer corners were left open.
            // Clear quads at the four corners keep the rectangle the same at every value: measured
            // by what it draws, the values' glyphs ("1", "0.25") changed its height, and the plugin,
            // which places a tip by its rectangle, moved the ruler and its numbers as it was dragged.
            Quad(-half, -30f, -half + 1f, -29f, Color.clear);
            Quad(half - 1f, -30f, half, -29f, Color.clear);
            Quad(-half, RulerTop - 1f, -half + 1f, RulerTop, Color.clear);
            Quad(half - 1f, RulerTop - 1f, half, RulerTop, Color.clear);
            float lineFrom = Mathf.Max(-half, -u * Spacing - TickHalf), lineTo = Mathf.Min(half, (marks.Length - 1 - u) * Spacing + TickHalf);
            const int Pieces = 24;
            for (int i = 0; i < Pieces && lineTo > lineFrom; i++)
            {
                float x0 = Mathf.Lerp(lineFrom, lineTo, (float)i / Pieces), x1 = Mathf.Lerp(lineFrom, lineTo, (float)(i + 1) / Pieces);
                QuadH(x0, -26f, x1, -23f, new Color(1f, 1f, 1f, 0.8f * Fade(x0, half)), new Color(1f, 1f, 1f, 0.8f * Fade(x1, half)));
            }
            int first = Mathf.CeilToInt(u - Shown * 0.5f), last = Mathf.FloorToInt(u + Shown * 0.5f);
            int li = 0;
            for (int k = Mathf.Max(0, first); k <= Mathf.Min(marks.Length - 1, last); k++)
            {
                float x = (k - u) * Spacing;
                if (Mathf.Abs(x) > half - 4f) continue;
                bool on = Mathf.Abs(k - u) < 0.01f;
                float fade = Fade(x, half);
                Quad(x - TickHalf, -23f, x + TickHalf, -8f, on ? new Color(0.9f, 0.2f, 0.2f, 1f) : new Color(1f, 1f, 1f, 0.9f * fade));
                if (li < labels.Count)
                {
                    TextMesh t = labels[li++];
                    bool show = fade > 0.01f && Mathf.Abs(x) < half - 40f;
                    if (t.gameObject.activeSelf != show) t.gameObject.SetActive(show);
                    if (!show) continue;
                    t.transform.localPosition = new Vector3(x, 6f, -0.5f);
                    string str = Format(marks[k]);
                    if (t.text != str) t.text = str;
                    t.color = on ? new Color(1f, 0.35f, 0.35f, 1f) : new Color(1f, 1f, 1f, fade);
                }
            }
            for (; li < labels.Count; li++) labels[li].gameObject.SetActive(false);
            // The pointer: Besiege's red, over the middle, down through the base line.
            Quad(-2f, -30f, 2f, -4f, new Color(0.85f, 0.15f, 0.15f, 1f));
            rulerMesh.Clear();
            rulerMesh.SetVertices(rv);
            rulerMesh.SetColors(rc);
            rulerMesh.SetTriangles(rt, 0);
            rulerMesh.RecalculateBounds();
        }

        // 1 near the pointer, 0 at the ruler's ends.
        static float Fade(float x, float half)
        {
            return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0.95f, Mathf.Abs(x) / half));
        }

        // A quad whose left and right edges have colours of their own.
        void QuadH(float x0, float y0, float x1, float y1, Color left, Color right)
        {
            int v = rv.Count;
            rv.Add(new Vector3(x0, y0, 0f)); rv.Add(new Vector3(x0, y1, 0f));
            rv.Add(new Vector3(x1, y1, 0f)); rv.Add(new Vector3(x1, y0, 0f));
            rc.Add(left); rc.Add(left); rc.Add(right); rc.Add(right);
            rt.Add(v); rt.Add(v + 1); rt.Add(v + 2);
            rt.Add(v); rt.Add(v + 2); rt.Add(v + 3);
        }

        static string Format(float v)
        {
            return v.ToString(Mathf.Abs(v - Mathf.Round(v)) < 1e-4f ? "0" : "0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        void Quad(float x0, float y0, float x1, float y1, Color c)
        {
            int v = rv.Count;
            rv.Add(new Vector3(x0, y0, 0f)); rv.Add(new Vector3(x0, y1, 0f));
            rv.Add(new Vector3(x1, y1, 0f)); rv.Add(new Vector3(x1, y0, 0f));
            for (int i = 0; i < 4; i++) rc.Add(c);
            rt.Add(v); rt.Add(v + 1); rt.Add(v + 2);
            rt.Add(v); rt.Add(v + 2); rt.Add(v + 3);
        }

        void MakeRuler()
        {
            ruler = new GameObject(RulerName);
            rulerMesh = new Mesh();
            rulerMesh.MarkDynamic();
            ruler.AddComponent<MeshFilter>().sharedMesh = rulerMesh;
            MeshRenderer mr = ruler.AddComponent<MeshRenderer>();
            if (rulerMaterial == null) rulerMaterial = new Material(Shader.Find("Sprites/Default"));
            mr.sharedMaterial = rulerMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            Font font = null;
            TextMesh any = Object.FindObjectOfType<TextMesh>();
            if (any != null) font = any.font;
            if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            for (int i = 0; i < Shown + 2; i++)
            {
                GameObject go = new GameObject("Mark");
                go.transform.SetParent(ruler.transform, false);
                TextMesh t = go.AddComponent<TextMesh>();
                t.font = font;
                t.fontSize = 64;
                t.characterSize = 1f;
                t.anchor = TextAnchor.LowerCenter;
                t.alignment = TextAlignment.Center;
                MeshRenderer r = go.GetComponent<MeshRenderer>();
                r.sharedMaterial = font.material;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                float k = 20f / 6.4f;   // 20 pixels tall
                go.transform.localScale = new Vector3(k, k, 1f);
                go.transform.localPosition = new Vector3(0f, 0f, -0.5f);
                labels.Add(t);
            }
        }
    }
}
