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
        static readonly string[] meshNames = { "Close", "QUIT WINDOW ICON" };
        static readonly System.Reflection.FieldInfo restScale = typeof(ScaleOnMouseOver).GetField("startScale",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

        readonly List<Transform> grown = new List<Transform>();
        readonly List<Vector3> before = new List<Vector3>();
        readonly List<ScaleOnMouseOver> hovers = new List<ScaleOnMouseOver>();
        readonly List<Vector3> hoverBefore = new List<Vector3>();
        float nextScan;   // 0: search on the next update
        int scanScene = -1;

        /// <param name="menusChanged">A window opened or closed since last frame. Only then, and
        /// in a new scene, is the scene searched: its FindObjectsOfType took up to 30 ms on the
        /// islands, and every half second they made a hitch.</param>
        public void Update(bool menusChanged)
        {
            if (!menusChanged && Application.loadedLevel == scanScene && nextScan > 0f) return;
            scanScene = Application.loadedLevel;
            nextScan = 1f;
            foreach (string root in meshRoots)
            {
                GameObject g = GameObject.Find(root);
                if (g == null) continue;
                foreach (Transform t in g.GetComponentsInChildren<Transform>(false))
                    if (System.Array.IndexOf(meshNames, t.name) >= 0 && t.GetComponent<Collider>() != null) Grow(t);
            }
            foreach (UnityEngine.UI.Button b in Object.FindObjectsOfType<UnityEngine.UI.Button>())
                if (b.name == "Close_Button") Grow(b.transform);
        }

        void Grow(Transform t)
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
                    hoverBefore.Add(start);
                    restScale.SetValue(hover, start * Factor);
                }
            }
            grown.Add(t);
            before.Add(rest);
            t.localScale = rest * Factor;
            VrLog.Info("close button made larger: " + t.name);
        }

        public void Restore()
        {
            for (int i = 0; i < hovers.Count; i++)
                if (hovers[i] != null) restScale.SetValue(hovers[i], hoverBefore[i]);
            for (int i = 0; i < grown.Count; i++)
                if (grown[i] != null) grown[i].localScale = before[i];
            hovers.Clear();
            hoverBefore.Clear();
            grown.Clear();
            before.Clear();
            nextScan = 0f;
        }
    }
}
