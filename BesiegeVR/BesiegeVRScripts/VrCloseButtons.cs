using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The close crosses of the mod list ("Close", a mesh UIButton that grows on hover), the
    /// options window ("QUIT WINDOW ICON") and the achievements ("Close_Button", uGUI) are small
    /// targets for a controller ray: twice the size while VR runs, collider and all (the collider
    /// scales with its transform, uGUI's hit area with its RectTransform). Put back when VR stops.
    /// </summary>
    public class VrCloseButtons
    {
        const float Factor = 2f;
        static readonly string[] meshRoots = { "Mod List", "OptionsMenu" };
        // Each cross the same size in the headset as the achievements' (42 px grown, in a 1600 px
        // window). The plugin shows important windows twice the mod list's scale but no wider than
        // about 70 degrees: the achievements (1600 px) and options (2245 px) are held to that, so
        // their crosses come out about 4 cm at 2; the mod list (1305 px) is not, and at 2 its cross
        // was half again as large.
        static readonly float[] meshFactors = { 1.3f, 2f };
        static readonly string[] meshNames = { "Close", "QUIT WINDOW ICON" };
        static readonly System.Reflection.FieldInfo restScale = ScalerField("startScale");
        // Awake works the hovered, pressed and normal sizes out from startScale and keeps them; with
        // absoluteScale the scaler eases back to them every frame, so all four are grown, or the
        // mod list's and options' crosses went back to their own size.
        static readonly System.Reflection.FieldInfo[] sizeFields = {
            restScale, ScalerField("normalScale"), ScalerField("overScale"), ScalerField("pressedScale") };

        static System.Reflection.FieldInfo ScalerField(string name)
        {
            return typeof(ScaleOnMouseOver).GetField(name,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        }

        static void ScaleSizes(ScaleOnMouseOver s, float f)
        {
            foreach (System.Reflection.FieldInfo fi in sizeFields)
                if (fi != null && fi.FieldType == typeof(Vector3)) fi.SetValue(s, (Vector3)fi.GetValue(s) * f);
        }

        readonly List<Transform> grown = new List<Transform>();
        readonly List<Vector3> before = new List<Vector3>();
        readonly List<ScaleOnMouseOver> hovers = new List<ScaleOnMouseOver>();
        readonly List<float> hoverFactor = new List<float>();
        float nextScan;   // 0: search on the next update
        float rescanAt;
        int scanScene = -1;

        /// <param name="menusChanged">A window opened or closed since last frame. Only then, and
        /// in a new scene, is the scene searched: its FindObjectsOfType took up to 30 ms on the
        /// islands, and every half second they made a hitch.</param>
        public void Update(bool menusChanged)
        {
            // Once more 0.6 s after a window opened or closed: the mod list switches its parts on
            // after the frame it is reported, and its cross was never found.
            if (menusChanged) rescanAt = Time.unscaledTime + 0.6f;
            bool late = rescanAt > 0f && Time.unscaledTime >= rescanAt;
            if (late) rescanAt = 0f;
            if (!menusChanged && !late && Application.loadedLevel == scanScene && nextScan > 0f) return;
            scanScene = Application.loadedLevel;
            nextScan = 1f;
            for (int i = 0; i < meshRoots.Length; i++)
            {
                GameObject g = GameObject.Find(meshRoots[i]);
                if (g == null) continue;
                foreach (Transform t in g.GetComponentsInChildren<Transform>(false))
                    if (System.Array.IndexOf(meshNames, t.name) >= 0 && t.GetComponent<Collider>() != null) Grow(t, meshFactors[i]);
            }
            foreach (UnityEngine.UI.Button b in Object.FindObjectsOfType<UnityEngine.UI.Button>())
                if (b.name == "Close_Button") Grow(b.transform, Factor);
        }

        void Grow(Transform t, float factor)
        {
            if (grown.Contains(t)) return;
            // Its scale at rest: a hovered one is 1.4 times that for the moment.
            Vector3 rest = t.localScale;
            ScaleOnMouseOver hover = null;
            foreach (ScaleOnMouseOver s in t.GetComponents<ScaleOnMouseOver>())
                if (s.objToScale == t || s.objToScale == null) hover = s;
            if (hover != null && restScale != null)
            {
                Vector3 start = (Vector3)restScale.GetValue(hover);
                if (start != Vector3.zero)
                {
                    rest = start;
                    hovers.Add(hover);
                    ScaleSizes(hover, factor);
                    hoverFactor.Add(factor);
                }
            }
            grown.Add(t);
            before.Add(rest);
            t.localScale = rest * factor;
            VrLog.Info("close button made larger: " + t.name);
        }

        public void Restore()
        {
            for (int i = 0; i < hovers.Count; i++)
                if (hovers[i] != null) ScaleSizes(hovers[i], 1f / hoverFactor[i]);
            for (int i = 0; i < grown.Count; i++)
                if (grown[i] != null) grown[i].localScale = before[i];
            hovers.Clear();
            hoverFactor.Clear();
            grown.Clear();
            before.Clear();
            nextScan = 0f;
        }
    }
}
