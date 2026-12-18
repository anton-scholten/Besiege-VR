using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The multiverse screen's world (bridges, the two guardian statues, the black hole, the star
    /// sphere) is `Main Camera/EnvRoot`: a child of Besiege's camera, which stands still there. The
    /// eyes render by posing that camera at the head, and the world went with it: it followed every
    /// head movement. While an eye renders it is held where Besiege has it (`Hold`), and put back
    /// after (`Release`). The player stands in line with the first bridge section ahead, 10 m short of
    /// it and 10 m over it (`Offset`), not at Besiege's camera.
    /// </summary>
    static class VrMultiverse
    {
        static Camera lookedAt;
        static Transform env;
        static Vector3 standLocal;   // where the eye stands, in the camera's space
        static bool haveStand;

        static Vector3 heldPosition, savedLocalPosition;
        static Quaternion heldRotation, savedLocalRotation;
        static bool held;

        /// <summary>The camera's EnvRoot, found once per camera (a new scene brings a new camera).</summary>
        static Transform Env(Camera main)
        {
            if (main != lookedAt)
            {
                lookedAt = main;
                env = main != null ? main.transform.Find("EnvRoot") : null;
                haveStand = env != null && FindStand(main.transform, env, out standLocal);
                if (env != null)
                    VrLog.Info("multiverse: world under the camera" + (haveStand ? ", the player stands at " + standLocal.ToString("F1") + " from it" : ", no bridges found"));
            }
            return env != null && env.gameObject.activeInHierarchy ? env : null;
        }

        /// <summary>How far the eye stands from Besiege's camera, in the world; zero outside the
        /// multiverse screen.</summary>
        public static Vector3 Offset(Camera main)
        {
            if (main == null || Env(main) == null || !haveStand) return Vector3.zero;
            return main.transform.TransformPoint(standLocal) - main.transform.position;
        }

        /// <summary>Before the eye cameras are posed: where the world is now.</summary>
        public static void Save(Camera main)
        {
            held = false;
            Transform e = main != null ? Env(main) : null;
            if (e == null) return;
            heldPosition = e.position;
            heldRotation = e.rotation;
            savedLocalPosition = e.localPosition;
            savedLocalRotation = e.localRotation;
            held = true;
        }

        /// <summary>After a camera is posed for an eye: the world back where Besiege has it.</summary>
        public static void Hold()
        {
            if (!held || env == null) return;
            env.position = heldPosition;
            env.rotation = heldRotation;
        }

        /// <summary>After the eye: the world's own place under the camera again.</summary>
        public static void Release()
        {
            if (!held || env == null) return;
            env.localPosition = savedLocalPosition;
            env.localRotation = savedLocalRotation;
            held = false;
        }

        // The bridge section nearest ahead (within 17 degrees of the view's line): the eye in line with its middle, StandBefore short of
        // its near end along the view, StandAbove over its top.
        static bool FindStand(Transform cam, Transform root, out Vector3 stand)
        {
            stand = Vector3.zero;
            Transform bridges = root.Find("Container/Visuals/Bridges");
            if (bridges == null) return false;
            Bounds first = new Bounds();
            float firstZ = float.MaxValue;
            string firstName = null;
            foreach (Renderer r in bridges.GetComponentsInChildren<Renderer>())
            {
                // Bridge meshes only (crystals hang among them), and only near the view's line: the
                // first one left of it is nearer than the one leading straight on to the statues.
                if (!VrName.Of(r).StartsWith("bridge")) continue;
                Vector3 c = cam.InverseTransformPoint(r.bounds.center);
                if (c.z > 0f && Mathf.Abs(c.x) < 0.3f * c.z && c.z < firstZ) { firstZ = c.z; first = r.bounds; firstName = VrName.Of(r); }
            }
            if (firstZ == float.MaxValue) return false;
            // Its near end in the camera's space, over the bounds' eight corners.
            float near = float.MaxValue;
            for (int k = 0; k < 8; k++)
            {
                Vector3 corner = new Vector3((k & 1) == 0 ? first.min.x : first.max.x,
                    (k & 2) == 0 ? first.min.y : first.max.y, (k & 4) == 0 ? first.min.z : first.max.z);
                near = Mathf.Min(near, cam.InverseTransformPoint(corner).z);
            }
            Vector3 middle = cam.InverseTransformPoint(first.center);
            Vector3 top = cam.InverseTransformPoint(new Vector3(first.center.x, first.max.y + StandAbove, first.center.z));
            stand = new Vector3(middle.x, top.y, near - StandBefore);
            VrLog.Info("multiverse: first bridge " + firstName + " at " + middle.ToString("F0"));
            return true;
        }

        const float StandBefore = 10f;
        const float StandAbove = 10f;
    }
}
