using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Points the game's own mouse picking along a controller ray.
    ///
    /// Every world pick in Besiege -- placing blocks (AddPiece), the level editor, the
    /// transform gizmos, selection -- is camera.ScreenPointToRay(mouse) and a physics
    /// raycast. A mod cannot move the mouse, but the plugin can, and ScreenPointToRay
    /// uses the camera's view and projection matrices, which can be overridden without
    /// touching the transform MouseOrbit drives. So each eye camera gets a small viewport
    /// in an unused corner of the window, draws nothing there (culling mask 0), and looks
    /// down the controller ray; the plugin parks the mouse at that viewport's centre.
    ///
    /// The override is released before the eyes render and applied again after, for the
    /// next frame's picking.
    /// </summary>
    public class VrPointer
    {
        class Held
        {
            public Camera Camera;
            public int Mask;
            public bool Ortho;
            public float Far;
        }

        const float FieldOfView = 20f;
        const float Near = 0.05f;

        class Muted
        {
            public Camera Camera;
            public int EventMask;
        }

        readonly List<Held> held = new List<Held>();
        readonly List<Muted> muted = new List<Muted>();

        public bool Holds(Camera camera)
        {
            return Find(camera) != null;
        }

        /// <summary>The culling mask the game gave a held camera.</summary>
        public int OriginalMask(Camera camera)
        {
            Held h = Find(camera);
            return h != null ? h.Mask : camera.cullingMask;
        }

        /// <summary>Orthographic by the game's own setting: held cameras are perspective for picking.</summary>
        public bool IsOrthographic(Camera camera)
        {
            Held h = Find(camera);
            return h != null ? h.Ortho : camera.orthographic;
        }

        /// <param name="keepMask">Leave the cameras' culling masks: needed where the game picks with
        /// Unity's own mouse events (OnMouseDown and friends, the title screen), which raycast with
        /// the camera's mask. The camera then draws a small view in its corner, which the compositor
        /// paints over. Besiege's explicit picking in levels uses its own masks, so there the main
        /// camera's is 0; the cameras over it keep theirs (the handles are clicked by mouse events).</param>
        /// <param name="origins">Per camera, the ray mapped into that camera's view.</param>
        /// <remarks>With keepMask, every other camera drawing to the screen stops taking part in
        /// Unity's mouse events (eventMask 0) while the controller points into the world. They are
        /// the title's logo and button cameras, above the planets' camera: SendMouseEvents takes the
        /// hit of the last camera that has one, and HUD Cam carries full-screen colliders (BLUR,
        /// CanvasBackCollider) that caught every pick before it reached a planet.</remarks>
        public void Apply(List<Camera> cameras, List<Vector3> origins, List<Quaternion> rotations, bool keepMask)
        {
            if (keepMask)
            {
                foreach (Camera other in Camera.allCameras)
                {
                    if (other.targetTexture != null || other.eventMask == 0 || cameras.Contains(other)
                        || VrRig.IsOwnCamera(other)) continue;
                    Muted m = new Muted();
                    m.Camera = other;
                    m.EventMask = other.eventMask;
                    muted.Add(m);
                    other.eventMask = 0;
                }
            }
            for (int i = 0; i < cameras.Count; i++)
            {
                Camera c = cameras[i];
                Vector3 origin = origins[i];
                Quaternion rotation = rotations[i];
                Vector3 forward = rotation * Vector3.forward;
                // ScreenPointToRay starts the ray on the camera's nearClipPlane -- the
                // property, not the overridden projection's near -- so stand the camera
                // that far behind the controller for the ray to start at the hand.
                Matrix4x4 view = VrMath.View(origin - forward * c.nearClipPlane, rotation);
                Held h = Find(c);
                if (h == null)
                {
                    h = new Held();
                    h.Camera = c;
                    h.Mask = c.cullingMask;
                    h.Ortho = c.orthographic;
                    h.Far = c.farClipPlane;
                    held.Add(h);
                }
                else if (c.cullingMask != 0)
                {
                    h.Mask = c.cullingMask;   // the game changed it since
                }
                // The cameras over the main one keep their mask: the move, rotate and scale handles
                // (TransformTool, a ClickBehaviour on layer 23, drawn by 3D Hud Cam) are clicked
                // through Unity's own mouse events, which raycast with the camera's mask; at 0 no
                // handle could be clicked. They draw little (the handles), so their corner costs
                // nothing to speak of. The main camera's picking is Besiege's own raycasts.
                if (!keepMask && c.CompareTag("MainCamera")) c.cullingMask = 0;
                // The title screen's camera is orthographic, and ScreenPointToRay would then
                // shoot straight down the camera's own axis: make it a perspective camera
                // for picking. Clearing the flag resets the projection, so do it first.
                if (c.orthographic) c.orthographic = false;
                // Unity's mouse events cast only as far as the far plane (the property). On the
                // title the player stands well behind the game's camera (VrRig.TitleAnchor), and
                // the far levels of a world's islands were out of the ray's reach.
                if (keepMask && VrRig.TitleFar > c.farClipPlane) c.farClipPlane = VrRig.TitleFar;
                c.worldToCameraMatrix = view;
                c.projectionMatrix = Matrix4x4.Perspective(FieldOfView, 1f, Near, c.farClipPlane);
            }
        }

        public void Release()
        {
            foreach (Muted m in muted)
                if (m.Camera != null) m.Camera.eventMask = m.EventMask;
            muted.Clear();
            foreach (Held h in held)
            {
                if (h.Camera == null) continue;
                if (h.Camera.cullingMask == 0) h.Camera.cullingMask = h.Mask;
                h.Camera.ResetWorldToCameraMatrix();
                h.Camera.ResetProjectionMatrix();
                h.Camera.farClipPlane = h.Far;
                if (h.Ortho) h.Camera.orthographic = true;
            }
            held.Clear();
        }

        Held Find(Camera camera)
        {
            foreach (Held h in held)
                if (h.Camera == camera) return h;
            return null;
        }
    }
}
