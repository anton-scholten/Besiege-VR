using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Points the game's own mouse picking along a controller ray.
    ///
    /// Every world pick in Besiege -- placing blocks (AddPiece), the level editor, the
    /// transform gizmos, selection -- is camera.ScreenPointToRay(mouse) and a physics
    /// raycast. A mod cannot move the mouse, but the helper can, and ScreenPointToRay
    /// uses the camera's view and projection matrices, which can be overridden without
    /// touching the transform MouseOrbit drives. So each eye camera gets a small viewport
    /// in an unused corner of the window, draws nothing there (culling mask 0), and looks
    /// down the controller ray; the helper parks the mouse at that viewport's centre.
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
        }

        const float FieldOfView = 20f;
        const float Near = 0.05f;

        readonly List<Held> held = new List<Held>();

        public bool Holds(Camera camera)
        {
            return Find(camera) != null;
        }

        public void Apply(List<Camera> cameras, Vector3 origin, Quaternion rotation)
        {
            Vector3 forward = rotation * Vector3.forward;
            foreach (Camera c in cameras)
            {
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
                    held.Add(h);
                }
                else if (c.cullingMask != 0)
                {
                    h.Mask = c.cullingMask;   // the game changed it since
                }
                c.cullingMask = 0;
                c.worldToCameraMatrix = view;
                c.projectionMatrix = Matrix4x4.Perspective(FieldOfView, 1f, Near, c.farClipPlane);
            }
        }

        public void Release()
        {
            foreach (Held h in held)
            {
                if (h.Camera == null) continue;
                if (h.Camera.cullingMask == 0) h.Camera.cullingMask = h.Mask;
                h.Camera.ResetWorldToCameraMatrix();
                h.Camera.ResetProjectionMatrix();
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
