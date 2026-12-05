using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The level editor's and the build mode's move, turn and scale handles (and the players'
    /// name labels) keep one size on the screen: ScaleRelativeToCamera scales each, every
    /// LateUpdate, by its distance from Camera.main's plane times that camera's field of view
    /// over 41 degrees. In the headset the eye stands somewhere else than the game's camera, so
    /// the handles came out far too large, reaching past the eye's near plane, where they were
    /// cut away. At the end of each frame, before the eyes render, they are scaled again by
    /// their distance from the headset, at 41 degrees; the scale stays until the game's next
    /// LateUpdate, so their colliders match what is drawn for the next frame's picking.
    /// </summary>
    public class VrGizmos
    {
        static readonly System.Reflection.FieldInfo initialScale = typeof(ScaleRelativeToCamera).GetField("initialScale",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        readonly List<ScaleRelativeToCamera> found = new List<ScaleRelativeToCamera>();
        float nextScan;
        int scanScene = -1;

        /// <param name="eye">The headset's eye, world position.</param>
        /// <param name="forward">Where it looks, world.</param>
        public void Rescale(Vector3 eye, Vector3 forward)
        {
            if (initialScale == null) return;
            // The handles are made with the scene: looked for in a new scene and every few seconds
            // (a FindObjectsOfType of a script type cost milliseconds, a hitch twice a second).
            if (Time.unscaledTime >= nextScan || Application.loadedLevel != scanScene)
            {
                nextScan = Time.unscaledTime + 4f;
                scanScene = Application.loadedLevel;
                found.Clear();
                found.AddRange(Object.FindObjectsOfType<ScaleRelativeToCamera>());
            }
            Plane plane = new Plane(forward, eye);
            foreach (ScaleRelativeToCamera s in found)
            {
                if (s == null || !s.isActiveAndEnabled) continue;
                Vector3 rest = (Vector3)initialScale.GetValue(s);
                float d = plane.GetDistanceToPoint(s.transform.position) * s.objectScale * VrSettings.GizmoScale;
                Vector3 v = rest * d;
                s.transform.localScale = new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
            }
        }
    }
}
