using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The time scale and the level's progress as arcs under the fanned top bar, and the time
    /// knob's dial at the left hand.
    ///
    /// Under the bar's innermost row: the time scale, a band with a white knob dragged along it
    /// (snapping at every 25 % from 0 to 200 %), and below it the level's progress, filled
    /// clockwise as Besiege's own bar fills. A level without a progress bar leaves its place
    /// empty, so nothing above moves. Besiege's time slider tile and progress bar are not drawn;
    /// the slider stays the game's, set through TimeSliderView as its own knob does, and read
    /// back every frame, so the automatic time scale moves the arc too.
    ///
    /// The dial ("VRTimeKnob", a HUD child, so a menu of its own the plugin stands above the left
    /// controller) shows while the left grip turns the time knob (VrLink.KnobHeld).
    /// </summary>
    public class VrTimeArcs
    {
        public const string DialName = "VRTimeKnob";
        const float Max = 2f;                 // the time scale at the arc's right end (200 %)
        const float Step = 0.25f;             // snapping points
        const float Snap = 0.04f;             // how near a snapping point catches
        const float LabelPixels = 48f;        // the fan's time scale text, tall
        const float KnobDegreesPerUnit = 90f;  // the wrist turned this far moves the scale by 100 %: 180 degrees for all of it
        static readonly Color Red = new Color(0.86f, 0.16f, 0.27f, 1f);   // Besiege's red
        static readonly Color Fill = new Color(0.92f, 0.92f, 0.92f, 0.95f);
        static readonly Color Tick = new Color(1f, 1f, 1f, 0.35f);
        static readonly Color Dark = new Color(0.09f, 0.1f, 0.11f, 0.9f);

        static readonly System.Reflection.FieldInfo viewAuto = typeof(TimeSliderView).GetField("autoModeActive",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        static readonly System.Reflection.PropertyInfo sliderActive = typeof(TimeSliderView).GetProperty("SliderActive",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        static readonly System.Reflection.FieldInfo barVisible = typeof(DestructionBar).GetField("currentVis",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

        class Part
        {
            public GameObject Go;
            public Mesh Mesh;
            public MeshRenderer R;
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Color> C = new List<Color>();
            public readonly List<Vector2> UV = new List<Vector2>();
            public readonly List<int> T = new List<int>();

            public void Begin()
            {
                V.Clear();
                C.Clear();
                UV.Clear();
                T.Clear();
            }

            public void End()
            {
                Mesh.Clear();
                Mesh.SetVertices(V);
                Mesh.SetColors(C);
                Mesh.SetUVs(0, UV);
                Mesh.SetTriangles(T, 0);
                Mesh.RecalculateBounds();
            }
        }

        // The fan's arcs.
        GameObject root;
        Part band, over;
        TextMesh label;
        MeshCollider catcher;

        /// <summary>The time arc's click catcher off while the mouse is on a window (VrFanUi.AfterDraw):
        /// in the game window the arc lies under the win screen, and took "Main menu"'s and "Next
        /// zone"'s clicks wherever it crossed their text.</summary>
        public void Mute(bool muted)
        {
            this.muted = muted;
            if (catcher == null) return;
            bool on = !muted && catcherKey != -1 && catcher.sharedMesh != null;
            if (catcher.enabled != on) catcher.enabled = on;
        }
        int catcherKey = -1;
        // Muted (VrFanUi.AfterDraw): the mouse is on a window or on a popup over the arc. The drag
        // starts from the arc's geometry, not its collider: a click on the info panel's keys toggle,
        // which lies over the band in the game window, moved the time scale.
        bool muted;
        // The dial.
        GameObject dial;
        Part dialBand, dialOver;
        TextMesh dialLabel;
        TextMesh dialCaption;

        Material flat;
        bool dragging;
        bool knobWas;
        float knobStart;
        DestructionBar bar;
        float nextBarScan;
        float shownScale = -1f;

        // This frame's fan geometry, screen pixels from the top left.
        Vector2 centre;
        float rTime, rProgress, wTime, wProgress, span;
        float shownProgress;
        bool placed;

        /// <summary>Where the arcs are on screen (pixels from the top left), reserved whether shown or not.</summary>
        public Rect ScreenRect;

        /// <summary>Besiege's own progress bar this frame, to be left undrawn; null when none.</summary>
        public Transform BarToHide;

        // --- the game's time scale --------------------------------------------------------------

        /// <summary>The time scale the slider is set to, 1 for 100 %; negative outside a level.</summary>
        public static float Scale()
        {
            // The slider's own value: the scale in force (delegateTimeScale) stays 1 while building.
            TimeSlider s = TimeSlider.Instance;
            return s != null ? s.percentagey * 2f : -1f;
        }

        /// <summary>The automatic time scale off (as Besiege's own knob does), then the slider set.</summary>
        static void SetScale(float v)
        {
            TimeSliderView view = TimeSliderView.Instance;
            bool active = view != null && (sliderActive == null || (bool)sliderActive.GetValue(view, null));
            if (!active) return;   // a multiplayer client's
            view.SetAuto(false, false);
            // The view's autoModeActive is false only while its own knob is dragged, and then
            // SetPercentage does nothing; its knob is not drawn here.
            if (viewAuto != null) viewAuto.SetValue(view, true);
            view.SetPercentage(Mathf.Clamp(v, 0f, Max));
        }

        static float Snapped(float v)
        {
            v = Mathf.Clamp(v, 0f, Max);
            float near = Mathf.Round(v / Step) * Step;
            return Mathf.Abs(v - near) < Snap ? near : v;
        }

        // Each snapping point of the time scale is felt as it is reached: 0, 100 and 200 % harder.
        int feltStep;

        static int StepOf(float v)
        {
            return Mathf.RoundToInt(v / Step);
        }

        void Feel(int hand, float v)
        {
            int k = StepOf(v);
            if (k == feltStep || Mathf.Abs(v - k * Step) > 0.001f) return;
            feltStep = k;
            VrHaptics.Detent(hand, k % 4 == 0);
        }

        static string Percent(float v)
        {
            return Mathf.RoundToInt(v * 100f).ToString() + "%";
        }

        // --- the fan's arcs ---------------------------------------------------------------------

        /// <summary>
        /// Places the arcs for this frame. `fanCentre` is the top bar's arcs' centre in pixels from
        /// the top left; `innerRow` the innermost row's radius, `rowStep` the (negative) radius step
        /// between rows, `tallest` the rows' tile height. `depth`: the bar's buttons' distance from
        /// the camera.
        /// </summary>
        public void Place(Transform menu, int layer, Material backing, Camera camera, Vector2 fanCentre, float innerRow, float rowStep, float tallest, float widest, float depth, bool timeShown)
        {
            placed = false;
            if (menu == null || camera == null) return;
            centre = fanCentre;
            wTime = tallest * 0.55f;
            wProgress = tallest * 0.35f;
            rTime = innerRow - tallest * 0.5f - 22f - wTime * 0.5f;
            // The time scale's value just under its arc, then the progress arc.
            rProgress = rTime - wTime * 0.5f - LabelPixels - 18f - wProgress * 0.5f;
            // As long as the bar's longest row, so the arcs read as part of the fan.
            // As wide as the buttons above, whatever the fan's radius (fanRadius): a fixed least
            // span stretched it far past them on a flat fan.
            span = Mathf.Clamp(widest / Mathf.Max(1f, rTime) * Mathf.Rad2Deg, 8f, 160f);
            if (rProgress - wProgress < tallest) return;
            float half = span * 0.5f * Mathf.Deg2Rad;
            float outer = rTime + wTime * 0.5f;
            float lowEnds = centre.y - (rProgress - wProgress * 0.5f) * Mathf.Cos(half) + wProgress * 0.5f;
            float lowText = centre.y - (rTime - wTime * 0.5f - 6f) + LabelPixels + 8f;
            ScreenRect = Rect.MinMaxRect(centre.x - outer * Mathf.Sin(half) - wTime, centre.y - outer - 8f,
                                         centre.x + outer * Mathf.Sin(half) + wTime, Mathf.Max(lowEnds, lowText));

            if (root == null)
            {
                root = new GameObject("VR time arcs");
                band = NewPart(root.transform, "Band", 0f);
                over = NewPart(root.transform, "Over", -0.05f);
                catcher = band.Go.AddComponent<MeshCollider>();
            }
            if (root.transform.parent != menu) root.transform.SetParent(menu, false);
            SetLayer(root, layer);
            Pose(root.transform, camera, centre, depth + 0.3f);
            band.R.sharedMaterial = backing != null ? backing : Flat();
            over.R.sharedMaterial = Flat();
            if (label == null) label = NewLabel(root.transform, menu, TextAnchor.UpperCenter, LabelPixels);

            float scale = Scale();
            bool time = timeShown && scale >= 0f;
            float progress = Progress();
            Color bandColour = backing != null ? Color.white : Dark;

            band.Begin();
            over.Begin();
            float a0 = 90f + span * 0.5f;
            if (time)
            {
                AddArc(band, rTime - wTime * 0.5f, rTime + wTime * 0.5f, a0, a0 - span, bandColour, true);
                for (float v = 0f; v <= Max + 0.001f; v += Step)
                {
                    float a = a0 - span * v / Max;
                    float len = Mathf.Abs(v - 1f) < 0.001f ? wTime * 0.8f : wTime * 0.5f;
                    AddTick(over, rTime - len * 0.5f, rTime + len * 0.5f, a, 3f, Mathf.Abs(v - 1f) < 0.001f ? Fill : Tick);
                }
                AddArc(over, rTime - 3f, rTime + 3f, a0, a0 - span * Mathf.Clamp01(scale / Max), new Color(1f, 1f, 1f, 0.6f), true);
                float ka = (a0 - span * Mathf.Clamp01(scale / Max)) * Mathf.Deg2Rad;
                AddDisc(over, new Vector2(rTime * Mathf.Cos(ka), rTime * Mathf.Sin(ka)), wTime * 0.42f, dragging ? Red : Color.white);
            }
            if (progress >= 0f)
            {
                AddArc(band, rProgress - wProgress * 0.5f, rProgress + wProgress * 0.5f, a0, a0 - span, bandColour, true);
                if (progress > 0.005f)
                    AddArc(over, rProgress - wProgress * 0.3f, rProgress + wProgress * 0.3f, a0, a0 - span * Mathf.Clamp01(progress), Red, true);   // fills in Besiege's red
            }
            band.End();
            over.End();
            int key = time ? Mathf.RoundToInt(rTime * 10f) + Mathf.RoundToInt(wTime) * 100000 + (progress >= 0f ? 1 : 0) : -1;
            if (key != catcherKey)
            {
                catcherKey = key;
                catcher.sharedMesh = null;
                if (time) catcher.sharedMesh = band.Mesh;
                catcher.enabled = time;
            }
            if (label != null)
            {
                label.gameObject.SetActive(time);
                label.text = time ? Percent(scale) : "";
                label.transform.localPosition = new Vector3(0f, rTime - wTime * 0.5f - 6f, -0.15f / Mathf.Max(1e-6f, root.transform.lossyScale.z));
            }
            placed = time;
            if (!logged)
            {
                logged = true;
                VrLog.Info("time arcs: centre " + centre + " time r " + rTime + " progress r " + rProgress + " rect " + ScreenRect
                           + " shown " + time + " scale " + scale + " progress " + progress + " root " + root.transform.position
                           + " lossy " + root.transform.lossyScale + " band verts " + band.V.Count + " material " + band.R.sharedMaterial
                           + " flat " + over.R.sharedMaterial + " camera " + camera.name + " layer " + root.layer);
            }
        }
        bool logged;

        /// <summary>The mouse on the time arc drags its knob (the controller's trigger, through the plugin).</summary>
        public void Drag()
        {
            if (!placed)
            {
                dragging = false;
                return;
            }
            Vector2 m = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            float dx = m.x - centre.x, dy = centre.y - m.y;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float a = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
            float a0 = 90f + span * 0.5f;
            if (Input.GetMouseButtonDown(0) && !muted && Mathf.Abs(r - rTime) < wTime * 0.8f && a <= a0 + 4f && a >= a0 - span - 4f)
            {
                dragging = true;
                feltStep = StepOf(Scale());
            }
            if (!Input.GetMouseButton(0)) dragging = false;
            if (!dragging) return;
            float v = Snapped(Max * (a0 - a) / span);
            Feel(VrHaptics.Pointing, v);
            if (Mathf.Abs(v - Scale()) > 0.004f) SetScale(v);
        }

        // Besiege's progress, 0 to 1, or -1 when the level shows no progress bar.
        float Progress()
        {
            BarToHide = null;
            if (bar == null && Time.unscaledTime > nextBarScan)
            {
                nextBarScan = Time.unscaledTime + 1f;
                bar = Object.FindObjectOfType<DestructionBar>();
            }
            if (bar == null || !bar.gameObject.activeInHierarchy) return -1f;
            bool shown = barVisible == null || (bool)barVisible.GetValue(bar);
            if (!shown) return -1f;
            // The level editor (and multiplayer) shows Besiege's bar whenever it simulates, goal or
            // none; there the arc shows only for a level with objectives or once progress is made.
            if (StatMaster.isMP)
            {
                WinCondition win = WinCondition.Instance;
                bool goal = win != null && win.fullObjectiveObjectCount > 0;
                if (!goal && bar.percent < 0.5f) return -1f;
            }
            BarToHide = bar.transform;
            // Besiege eases its own number (smoothPercentage) only while its percent box is drawn,
            // which it is not here: it stayed at its starting 6 % and the arc showed a stub. So
            // `percent` is eased here, at Besiege's rate (6 a second while simulating).
            float target = Mathf.Clamp01(bar.percent / 100f);
            if (!StatMaster.levelSimulating) shownProgress = target;
            else shownProgress = Mathf.Lerp(shownProgress, target, Mathf.Clamp01(Time.unscaledDeltaTime * 6f));
            return shownProgress;
        }

        // --- the dial at the left hand ----------------------------------------------------------

        /// <summary>
        /// The time knob: while the left grip holds it, the wrist's turn since it was taken moves
        /// the time scale (KnobDegreesPerUnit for 100 %, snapping), and the dial shows.
        /// </summary>
        public void Knob(bool held, float degrees, Material backing)
        {
            float scale = Scale();
            if (!held || scale < 0f)
            {
                knobWas = false;
                if (dial != null && dial.activeSelf) dial.SetActive(false);
                return;
            }
            if (!knobWas)
            {
                knobWas = true;
                feltStep = StepOf(scale);
                knobStart = scale - degrees / KnobDegreesPerUnit;
            }
            float want = Snapped(knobStart + degrees / KnobDegreesPerUnit);
            Feel(VrHaptics.Other, want);
            // Past either end the knob slips, so turning back moves it at once.
            float raw = knobStart + degrees / KnobDegreesPerUnit;
            if (raw < 0f) knobStart -= raw;
            if (raw > Max) knobStart -= raw - Max;
            if (Mathf.Abs(want - scale) > 0.004f)
            {
                SetScale(want);
                scale = Scale();
            }
            DrawDial(Mathf.Clamp01(scale / Max), true, Percent(scale), "TIME SCALE", backing);
        }

        /// <summary>The camera reset's countdown on the same dial: the right stick held `seconds`
        /// (the plugin resets at RecenterSeconds); shown from RecenterShowSeconds, unless the knob
        /// is turning.</summary>
        public void Recenter(float seconds, Material backing)
        {
            if (knobWas) return;
            if (seconds < RecenterShowSeconds || seconds >= RecenterSeconds)
            {
                if (dial != null && dial.activeSelf) dial.SetActive(false);
                return;
            }
            DrawDial(seconds / RecenterSeconds, false, seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s",
                     "RECENTER\nVIEW", backing);
        }

        public const float RecenterShowSeconds = 0.3f, RecenterSeconds = 1.5f;

        /// <summary>The world's size on the same dial while the other hand's Y and the right stick change it:
        /// 1 is Besiege's own, the band runs from 1/8 to 8 by powers of two.</summary>
        public void WorldSize(float size, Material backing)
        {
            if (knobWas) return;
            float f = Mathf.Clamp01((Mathf.Log(Mathf.Max(size, 1e-4f), 2f) + 3f) / 6f);
            string value = size.ToString(size >= 10f ? "0" : size >= 1f ? "0.0" : "0.00", System.Globalization.CultureInfo.InvariantCulture) + "x";
            DrawDial(f, false, value, "WORLD\nSIZE", backing);
        }

        /// <summary>Besiege's camera zoom on the same dial while the other hand's Y and the right stick
        /// change it: the orbit's distance, the band full when zoomed all the way in (`min`) and empty
        /// all the way out (`max`), by its logarithm, as the stick changes it.</summary>
        public void Zoom(float distance, float min, float max, Material backing)
        {
            if (knobWas) return;
            min = Mathf.Max(min, 0.01f);
            max = Mathf.Max(max, min * 1.01f);
            float f = 1f - Mathf.Clamp01(Mathf.Log(Mathf.Max(distance, min) / min) / Mathf.Log(max / min));
            string value = distance.ToString(distance >= 10f ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture) + " m";
            DrawDial(f, false, value, "ZOOM", backing);
        }

        // The dial: a band filled to `f` (0..1), the time scale's ticks if `ticks`, `value` large in
        // the middle and `caption` under it.
        void DrawDial(float f, bool ticks, string value, string caption, Material backing)
        {
            GameObject hud = GameObject.Find("HUD");
            Transform top = hud != null ? hud.transform.Find("TopBar") : null;
            if (hud == null || top == null) return;
            Transform tile = FindDeep(top, "PlayButton");
            int layer = tile != null ? tile.gameObject.layer : top.gameObject.layer;
            Camera camera = VrPanes.CameraFor(layer);
            if (camera == null) return;
            if (dial == null)
            {
                dial = new GameObject(DialName);
                dialBand = NewPart(dial.transform, "Band", 0f);
                dialOver = NewPart(dial.transform, "Over", -0.05f);
            }
            if (dial.transform.parent != hud.transform) dial.transform.SetParent(hud.transform, false);
            dial.SetActive(true);
            SetLayer(dial, layer);
            // Bottom right of the window, out of the bars' way; the plugin stands it at the hand.
            Vector2 at = new Vector2(Screen.width - 200f, Screen.height - 170f);
            float depth = camera.WorldToScreenPoint(tile != null ? tile.position : top.position).z;
            Pose(dial.transform, camera, at, depth);
            dialBand.R.sharedMaterial = backing != null ? backing : Flat();
            dialOver.R.sharedMaterial = Flat();
            if (dialLabel == null) dialLabel = NewLabel(dial.transform, top, TextAnchor.MiddleCenter, 64f);
            if (dialCaption == null) dialCaption = NewLabel(dial.transform, top, TextAnchor.MiddleCenter, 30f);

            const float r = 110f, w = 24f, arc = 240f;
            float a0 = 90f + arc * 0.5f;
            dialBand.Begin();
            dialOver.Begin();
            // A dark disc behind, so the text reads over anything.
            AddDisc(dialBand, Vector2.zero, r + w * 0.5f + 14f, backing != null ? Color.white : Dark);
            AddArc(dialOver, r - w * 0.5f, r + w * 0.5f, a0, a0 - arc, new Color(1f, 1f, 1f, 0.12f), true);
            for (float v = 0f; ticks && v <= Max + 0.001f; v += Step)
            {
                bool mid = Mathf.Abs(v - 1f) < 0.001f;
                AddTick(dialOver, r - w * (mid ? 0.45f : 0.3f), r + w * (mid ? 0.45f : 0.3f), a0 - arc * v / Max, 3f, mid ? Fill : Tick);
            }
            AddArc(dialOver, r - 4f, r + 4f, a0, a0 - arc * f, new Color(1f, 1f, 1f, 0.7f), true);
            float ka = (a0 - arc * f) * Mathf.Deg2Rad;
            AddDisc(dialOver, new Vector2(r * Mathf.Cos(ka), r * Mathf.Sin(ka)), w * 0.55f, Color.white);
            dialBand.End();
            dialOver.End();
            float lift = -0.15f / Mathf.Max(1e-6f, dial.transform.lossyScale.z);
            if (dialLabel != null)
            {
                if (dialLabel.text != value) dialLabel.text = value;
                dialLabel.transform.localPosition = new Vector3(0f, 18f, lift);
            }
            if (dialCaption != null)
            {
                if (dialCaption.text != caption) dialCaption.text = caption;
                dialCaption.color = new Color(1f, 1f, 1f, 0.75f);
                // Two lines (RECENTER / VIEW) sit lower, clear of the value.
                dialCaption.transform.localPosition = new Vector3(0f, caption.IndexOf('\n') >= 0 ? -50f : -34f, lift);
            }
        }

        // --- pieces -----------------------------------------------------------------------------

        // `t` at `screen` (pixels from the top left), facing `camera`, one local unit a pixel in x
        // and y and a world unit in z.
        static void Pose(Transform t, Camera camera, Vector2 screen, float depth)
        {
            Vector3 world = camera.ScreenToWorldPoint(new Vector3(screen.x, Screen.height - screen.y, depth));
            t.position = world;
            t.rotation = camera.transform.rotation;
            float perPixel = (camera.ScreenToWorldPoint(new Vector3(1f, 0f, depth)) - camera.ScreenToWorldPoint(new Vector3(0f, 0f, depth))).magnitude;
            Vector3 parent = t.parent != null ? t.parent.lossyScale : Vector3.one;
            t.localScale = new Vector3(perPixel / Mathf.Max(1e-6f, Mathf.Abs(parent.x)), perPixel / Mathf.Max(1e-6f, Mathf.Abs(parent.y)),
                                       1f / Mathf.Max(1e-6f, Mathf.Abs(parent.z)));
        }

        static void SetLayer(GameObject go, int layer)
        {
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        Part NewPart(Transform parent, string name, float z)
        {
            Part p = new Part();
            p.Go = new GameObject(name);
            p.Go.transform.SetParent(parent, false);
            p.Go.transform.localPosition = new Vector3(0f, 0f, z);
            p.Mesh = new Mesh();
            p.Mesh.MarkDynamic();
            p.Go.AddComponent<MeshFilter>().sharedMesh = p.Mesh;
            p.R = p.Go.AddComponent<MeshRenderer>();
            p.R.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            p.R.receiveShadows = false;
            return p;
        }

        // White text in Besiege's own font, `pixels` tall, its parent one local unit a pixel.
        static TextMesh NewLabel(Transform parent, Transform menu, TextAnchor anchor, float pixels)
        {
            Font font = null;
            foreach (TextMesh m in menu.GetComponentsInChildren<TextMesh>(true))
                if (m.font != null)
                {
                    font = m.font;
                    break;
                }
            if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            GameObject go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            go.transform.localRotation = Quaternion.identity;
            TextMesh t = go.AddComponent<TextMesh>();
            t.font = font;
            t.fontSize = 64;
            t.characterSize = 1f;
            t.anchor = anchor;
            t.alignment = TextAlignment.Center;
            t.color = Color.white;
            MeshRenderer r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = font.material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // A line of a TextMesh is about fontSize x characterSize / 10 units tall.
            float k = pixels / 6.4f;
            go.transform.localScale = new Vector3(k, k, 1f);
            go.layer = parent.gameObject.layer;
            return t;
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                Transform f = FindDeep(c, name);
                if (f != null) return f;
            }
            return null;
        }

        Material Flat()
        {
            if (flat != null) return flat;
            Shader s = Shader.Find("Sprites/Default");
            if (s == null) s = Shader.Find("UI/Default");
            flat = new Material(s);
            flat.name = "VR flat";
            return flat;
        }

        // A band between radii `rIn` and `rOut`, from angle `a` to `b` (degrees, anticlockwise from
        // the right), rounded at both ends.
        static void AddArc(Part p, float rIn, float rOut, float a, float b, Color c, bool round)
        {
            if (Mathf.Abs(b - a) < 0.01f) return;
            int n = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(b - a) / 1.5f));
            int start = p.V.Count;
            for (int i = 0; i <= n; i++)
            {
                float t = Mathf.Lerp(a, b, i / (float)n) * Mathf.Deg2Rad;
                Vector2 d = new Vector2(Mathf.Cos(t), Mathf.Sin(t));
                Add(p, d * rIn, c);
                Add(p, d * rOut, c);
            }
            for (int i = 0; i < n; i++)
            {
                int k = start + i * 2;
                Tri(p, k, k + 1, k + 3);
                Tri(p, k, k + 3, k + 2);
            }
            if (!round) return;
            float mid = (rIn + rOut) * 0.5f, cap = (rOut - rIn) * 0.5f;
            float ar = a * Mathf.Deg2Rad, br = b * Mathf.Deg2Rad;
            // Half discs out past each end, not whole ones: a whole disc lay over the band's end too,
            // and the two translucent layers there drew a dark spot on each end.
            float dir = Mathf.Sign(b - a);
            AddHalfDisc(p, ar, mid, cap, -dir, c);
            AddHalfDisc(p, br, mid, cap, dir, c);
        }

        // A half disc at angle `t` on radius `mid`, from the band's outer edge round to its inner
        // edge, bulging along the circle's tangent towards increasing angle times `side`.
        static void AddHalfDisc(Part p, float t, float mid, float r, float side, Color c)
        {
            const int n = 12;
            Vector2 radial = new Vector2(Mathf.Cos(t), Mathf.Sin(t));
            Vector2 outward = new Vector2(-radial.y, radial.x) * side;
            Vector2 at = radial * mid;
            int k = p.V.Count;
            Add(p, at, c);
            for (int i = 0; i <= n; i++)
            {
                float f = i * Mathf.PI / n;
                Add(p, at + (radial * Mathf.Cos(f) + outward * Mathf.Sin(f)) * r, c);
            }
            for (int i = 0; i < n; i++) Tri(p, k, k + 1 + i, k + 2 + i);
        }

        static void AddTick(Part p, float rIn, float rOut, float angle, float width, Color c)
        {
            float t = angle * Mathf.Deg2Rad;
            Vector2 d = new Vector2(Mathf.Cos(t), Mathf.Sin(t));
            Vector2 s = new Vector2(-d.y, d.x) * (width * 0.5f);
            int k = p.V.Count;
            Add(p, d * rIn - s, c);
            Add(p, d * rIn + s, c);
            Add(p, d * rOut + s, c);
            Add(p, d * rOut - s, c);
            Tri(p, k, k + 1, k + 2);
            Tri(p, k, k + 2, k + 3);
        }

        static void AddDisc(Part p, Vector2 at, float r, Color c)
        {
            const int n = 24;
            int k = p.V.Count;
            Add(p, at, c);
            for (int i = 0; i <= n; i++)
            {
                float t = i * Mathf.PI * 2f / n;
                Add(p, at + new Vector2(Mathf.Cos(t), Mathf.Sin(t)) * r, c);
            }
            for (int i = 0; i < n; i++) Tri(p, k, k + 1 + i, k + 2 + i);
        }

        static void Add(Part p, Vector2 v, Color c)
        {
            p.V.Add(new Vector3(v.x, v.y, 0f));
            p.C.Add(c);
            p.UV.Add(new Vector2(0.5f, 0.5f));   // a backing material's flat middle
        }

        // Clockwise as the camera sees it (x right, y up, looking down +z): Unity's front face.
        static void Tri(Part p, int a, int b, int c)
        {
            Vector3 u = p.V[b] - p.V[a], w = p.V[c] - p.V[a];
            bool anticlockwise = u.x * w.y - u.y * w.x > 0f;
            p.T.Add(a);
            p.T.Add(anticlockwise ? c : b);
            p.T.Add(anticlockwise ? b : c);
        }

        /// <summary>The fan's arcs gone (the fan switched off); the dial stays the rig's.</summary>
        public void RestoreFan()
        {
            if (root != null) Object.Destroy(root);
            root = null;
            label = null;
            catcher = null;
            catcherKey = -1;
            dragging = false;
            placed = false;
        }

        public void Restore()
        {
            if (root != null) Object.Destroy(root);
            if (dial != null) Object.Destroy(dial);
            root = null;
            dial = null;
            label = null;
            dialLabel = null;
            dialCaption = null;
            catcher = null;
            catcherKey = -1;
            dragging = false;
            knobWas = false;
            placed = false;
        }
    }
}
