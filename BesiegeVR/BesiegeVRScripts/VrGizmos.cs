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
        readonly List<PlayerLabel> labels = new List<PlayerLabel>();
        PlayerLabelManager labelManager;
        // What Unity's mouse events saw the button go down on (SendMouseEvents.m_MouseDownHit,
        // private): the handle being dragged, without searching the scene.
        static readonly System.Reflection.FieldInfo downHit = DownHitField();
        static System.Reflection.FieldInfo hitTarget;

        static System.Reflection.FieldInfo DownHitField()
        {
            System.Type sme = typeof(Camera).Assembly.GetType("UnityEngine.SendMouseEvents");
            return sme != null ? sme.GetField("m_MouseDownHit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static) : null;
        }

        TransformTool HeldTool()
        {
            if (dragging != null && dragging.isActiveAndEnabled && (bool)wasClicked.GetValue(dragging)) return dragging;
            System.Array hits = downHit != null ? downHit.GetValue(null) as System.Array : null;
            if (hits == null) return null;
            foreach (object info in hits)
            {
                if (hitTarget == null) hitTarget = info.GetType().GetField("target");
                GameObject go = hitTarget != null ? hitTarget.GetValue(info) as GameObject : null;
                if (go == null) continue;
                TransformTool t = go.GetComponentInParent<TransformTool>();
                if (t != null && t.isActiveAndEnabled && (bool)wasClicked.GetValue(t)) return t;
            }
            return null;
        }

        const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        static readonly System.Reflection.FieldInfo wasClicked = typeof(TransformTool).GetField("wasClicked", Own);
        static readonly System.Reflection.FieldInfo lastMove = typeof(TransformTool).GetField("lastMove", Own);
        static readonly System.Reflection.FieldInfo clickOffset = typeof(TransformTool).GetField("clickOffset", Own);
        static readonly System.Reflection.FieldInfo deltaAngle = typeof(TransformTool).GetField("deltaAngle", Own);
        static readonly System.Reflection.FieldInfo localDir = typeof(TransformTool).GetField("localDir", Own);
        static readonly System.Reflection.MethodInfo mouseOffset = typeof(TransformTool).GetMethod("GetMouseOffset", Own);

        TransformTool dragging;
        Vector3 dragFacing, lastRing;
        bool haveRing;
        float ringRadius;
        // The ray a held handle follows turns this much of the hand's turn (its origin moves with
        // the hand in full). Players asked for 1:1 again after trying a half.
        const float DragGain = 1f;
        // What a drag has moved in steps so far: each step is a detent (VrHaptics).
        Vector3 feltAt, feltScale;
        bool feltMoved;
        int feltTurn;
        static readonly System.Reflection.FieldInfo selected = typeof(TransformTool).GetField("selectedObjects", Own);

        void Feel(TransformTool held, bool turning, bool begun)
        {
            if (turning)
            {
                float snap = held is BlockRotateTool && !StatMaster.advancedBuilding ? 45f : StatMaster.Mode.Transform.Snap.rotation;
                if (snap < 1f || deltaAngle == null) return;
                int turn = Mathf.RoundToInt((float)deltaAngle.GetValue(held) / snap);
                if (!begun && turn != feltTurn) VrHaptics.Detent(VrHaptics.Pointing, false);
                feltTurn = turn;
                return;
            }
            // Moved or scaled: with snapping on it stands still and then jumps, and each jump is felt;
            // without, it changes every frame, and only the start of a movement is.
            Vector3 at = held.GizmoPosition, scale = Vector3.one;
            List<ISelectable> sel = selected != null ? selected.GetValue(held) as List<ISelectable> : null;
            if (sel != null && sel.Count > 0 && sel[0] != null && !sel[0].IsDestroyed) scale = sel[0].GetTransform().localScale;
            bool moved = !begun && ((at - feltAt).sqrMagnitude > 1e-8f || (scale - feltScale).sqrMagnitude > 1e-8f);
            if (moved && !feltMoved) VrHaptics.Detent(VrHaptics.Pointing, false);
            feltMoved = moved;
            feltAt = at;
            feltScale = scale;
        }

        float nextDragLog;
        float nextScan;
        int scanScene = -1;
        int scanSerial = -1;

        /// <param name="eye">The headset's eye, world position.</param>
        /// <param name="forward">Where it looks, world.</param>
        public void Rescale(Vector3 eye, Vector3 forward)
        {
            if (initialScale == null) return;
            // The handles are made with the scene: looked for in a new scene and every few seconds
            // (a FindObjectsOfType of a script type cost milliseconds, a hitch twice a second).
            if (Time.unscaledTime >= nextScan || Application.loadedLevel != scanScene || VrSceneScan.Serial != scanSerial)
            {
                nextScan = Time.unscaledTime + 4f;
                if (Application.loadedLevel != scanScene || VrSceneScan.Serial == scanSerial) VrSceneScan.Refresh();
                scanScene = Application.loadedLevel;
                scanSerial = VrSceneScan.Serial;
                found.Clear();
                // Not a name label's: Besiege sizes those, the mod only turns them.
                foreach (ScaleRelativeToCamera s in VrSceneScan.Gizmos)
                    if (s != null && s.GetComponentInParent<PlayerLabel>() == null) found.Add(s);
                // Besiege makes 50 labels with the scene (PlayerLabelManager's pool) and only
                // switches them on and off: kept all, inactive too, each is turned the frame it
                // shows. Found as active ones every few seconds, a player's label stood square to
                // the game's camera for up to 4 s after the simulation started.
                if (labelManager == null)
                {
                    labelManager = VrSceneScan.Labels;
                    labels.Clear();
                    if (labelManager != null && labelManager.template != null && labelManager.template.transform.parent != null)
                        labelManager.template.transform.parent.GetComponentsInChildren<PlayerLabel>(true, labels);
                }
            }
            // Players' name labels (multiplayer, the level editor) face the player: Besiege turns
            // each, every LateUpdate, square to its own camera's view, which the head is not. Turned
            // about the vertical only, upright, towards the head; size and the rest stay Besiege's.
            foreach (PlayerLabel l in labels)
            {
                if (l == null || !l.isActiveAndEnabled) continue;
                Transform t = l.transform;
                Vector3 toHead = eye - t.position;
                toHead.y = 0f;
                if (toHead.sqrMagnitude > 1e-8f) t.rotation = Quaternion.LookRotation(toHead, Vector3.up);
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
    
        /// <summary>
        /// A handle held in the world follows the controller ray. Besiege drags its handles in the
        /// tool's LateUpdate (TransformTool.OnClickDrag) only when the cursor has moved a pixel, and
        /// the pointer's pixel stands still while the ray moves (VrPointer): the drag ran only on
        /// stray pixel moves, and then all at once. Moving: the ray meets a plane through the handle
        /// facing Camera.main's transform, which is Besiege's camera, not the ray; seen from the
        /// player (on the table above all) that plane lay almost along the ray, and a small turn of
        /// the hand threw the block far. Turning: the angle is the mouse's travel (Mouse X/Y), and
        /// the mouse does not travel.
        /// So right after the pointer is aimed for the next frame, the held handle is dragged here:
        /// moving with Besiege's camera turned for the call to face along the ray as it was when the
        /// drag began, the offset of the grab taken again on that plane; turning by the angle the
        /// ray swept round the ring (its hit on the ring's plane about the handle's middle), added to
        /// the tool's own angle. Besiege's own call that frame then sees no cursor move and returns.
        /// Both follow a damped ray (DragGain), the main camera's view set down it for the call. The
        /// ring is met by the ray's nearest point to the handle's middle, laid onto the ring's plane:
        /// the ray's hit on that plane ran off to infinity with the ring seen edge-on, and the angle
        /// spun when the ray passed near the middle, so that is ignored (a third of the grab's radius).
        /// </summary>
        public void Drag(Vector3 origin, Vector3 direction)
        {
            TransformTool held = null;
            if (wasClicked != null && lastMove != null && InputManager.LeftMouseButtonHeld()) held = HeldTool();
            if (held == null)
            {
                dragging = null;
                return;
            }
            Camera cam = Camera.main;
            if (cam == null) return;
            bool turning = held is BlockRotateTool || held is EntityRotateTool;
            bool begun = held != dragging;
            if (begun)
            {
                dragging = held;
                dragFacing = direction;
                haveRing = false;
            }
            // The damped ray: from the hand, its direction a part of the way from the grab's to now.
            direction = Vector3.Slerp(dragFacing, direction, DragGain).normalized;
            Matrix4x4 keepView = cam.worldToCameraMatrix;
            Quaternion along = Quaternion.LookRotation(direction, cam.transform.rotation * Vector3.up);
            cam.worldToCameraMatrix = VrMath.View(origin - direction * cam.nearClipPlane, along);
            Transform ct = cam.transform;
            Quaternion keep = ct.rotation;
            try
            {
                if (turning)
                {
                    Vector3 n = held.transform.up, c = held.GizmoPosition;
                    float along2 = Vector3.Dot(c - origin, direction);
                    Vector3 nearest = origin + direction * Mathf.Max(0f, along2);
                    {
                        Vector3 v = Vector3.ProjectOnPlane(nearest - c, n);
                        if (!haveRing) ringRadius = v.magnitude;
                        if (v.sqrMagnitude > 1e-8f && v.magnitude >= ringRadius / 3f)
                        {
                            if (haveRing && deltaAngle != null && localDir != null)
                            {
                                float a = Mathf.Atan2(Vector3.Dot(Vector3.Cross(lastRing, v), n), Vector3.Dot(lastRing, v)) * Mathf.Rad2Deg;
                                held.RotateGizmoAround(c, n, a);
                                deltaAngle.SetValue(held, (float)deltaAngle.GetValue(held) + a);
                                localDir.SetValue(held, held.InverseGizmoDirection(held.transform.up));
                            }
                            lastRing = v;
                            haveRing = true;
                        }
                    }
                }
                else
                {
                    ct.rotation = Quaternion.LookRotation(dragFacing, keep * Vector3.up);
                    if (begun && clickOffset != null)
                    {
                        // The translate tools have a private GetMouseOffset of their own (across the
                        // surface's normal), not an override: take the tool's own first.
                        System.Reflection.MethodInfo m = held.GetType().GetMethod("GetMouseOffset", Own);
                        if (m == null) m = mouseOffset;
                        if (m != null)
                        {
                            clickOffset.SetValue(held, Vector3.zero);
                            clickOffset.SetValue(held, m.Invoke(held, null));
                        }
                    }
                }
                lastMove.SetValue(held, new Vector2(-1f, -1f));
                held.OnClickDrag();
            }
            finally
            {
                ct.rotation = keep;
                cam.worldToCameraMatrix = keepView;
            }
            Feel(held, turning, begun);
            if (Time.unscaledTime >= nextDragLog && System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_HOVER") != null)
            {
                nextDragLog = Time.unscaledTime + 1f;
                VrLog.Info("gizmo drag: " + held.GetType().FullName + (turning ? " turned " + (deltaAngle != null ? ((float)deltaAngle.GetValue(held)).ToString("F1") : "?") : " at " + held.GizmoPosition.ToString("F2")));
            }
        }
    }
}
