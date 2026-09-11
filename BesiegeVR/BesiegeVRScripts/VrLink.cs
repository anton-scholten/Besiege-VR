using UnityEngine;
using UnityEngine.Networking;

namespace BesiegeVR
{
    /// <summary>
    /// The mod's side of the helper protocol (docs/PROTOCOL.md): one HTTP GET at a
    /// time to the helper on localhost, answered with the latest predicted eye poses.
    ///
    /// UnityWebRequest is the one network API the loader's blacklist leaves alone;
    /// P/Invoke into an XR runtime is refused outright.
    /// </summary>
    public class VrLink
    {
        public const uint Magic = 0x31525642u;   // "BVR1", little-endian
        public const int Size = 112;
        public const int SizeWithPointer = 140;
        public const uint FlagTracking = 1u;
        public const uint FlagPointer = 2u;

        public bool Connected;
        public bool TrackingValid;
        public uint PoseId;
        public uint Flags;
        public int RecommendedWidth;
        public int RecommendedHeight;
        public float RefreshRate;

        /// <summary>Per eye, in Unity's left-handed tracking space.</summary>
        public readonly Vector3[] EyePos = new Vector3[2];
        public readonly Quaternion[] EyeRot = { Quaternion.identity, Quaternion.identity };

        /// <summary>Per eye: tangents of the left, right, up and down half-angles.</summary>
        public readonly float[][] EyeTan = { new float[] { -1f, 1f, 1f, -1f }, new float[] { -1f, 1f, 1f, -1f } };

        /// <summary>A controller points into the world, along this ray (tracking space, same time as the eyes).</summary>
        public bool PointerActive;
        public Vector3 AimPos;
        public Quaternion AimRot = Quaternion.identity;

        UnityWebRequest request;
        float requestStart;
        float nextAttempt;
        int failures;

        /// <summary>Width over height of the left eye's field of view.</summary>
        public float EyeAspect()
        {
            float[] t = EyeTan[0];
            float h = t[2] - t[3];
            return h > 1e-4f ? (t[1] - t[0]) / h : 1f;
        }

        /// <summary>
        /// Call once per frame. Finishing a request starts the next at once. `query` is
        /// only called when a request is about to go out.
        /// </summary>
        public void Poll(System.Func<string> query)
        {
            float now = Time.realtimeSinceStartup;
            if (request != null)
            {
                if (!request.isDone)
                {
                    if (now - requestStart < 1f) return;
                    request.Abort();
                    Finish(false);
                    return;
                }
                bool ok = !request.isError && request.responseCode == 200
                          && Parse(request.downloadHandler.data);
                Finish(ok);
            }
            if (now < nextAttempt) return;
            request = UnityWebRequest.Get("http://127.0.0.1:" + VrSettings.Port + query());
            request.Send();
            requestStart = now;
        }

        public string Describe()
        {
            return "eye " + RecommendedWidth + "x" + RecommendedHeight + " @ " + RefreshRate + " Hz";
        }

        void Finish(bool ok)
        {
            request.Dispose();
            request = null;
            if (ok)
            {
                if (!Connected) VrLog.Info("helper connected on port " + VrSettings.Port);
                Connected = true;
                failures = 0;
                nextAttempt = 0f;
                return;
            }
            failures++;
            if (Connected && failures >= 3)
            {
                Connected = false;
                TrackingValid = false;
                VrLog.Info("helper lost");
            }
            if (!Connected) nextAttempt = Time.realtimeSinceStartup + 1f;
        }

        bool Parse(byte[] d)
        {
            if (d == null || d.Length < Size || U32(d, 0) != Magic) return false;
            PoseId = U32(d, 4);
            Flags = U32(d, 8);
            RecommendedWidth = (int)U32(d, 12);
            RecommendedHeight = (int)U32(d, 16);
            RefreshRate = F32(d, 20);
            TrackingValid = (Flags & FlagTracking) != 0;
            for (int e = 0; e < 2; e++)
            {
                int o = 24 + e * 44;
                EyePos[e] = VrMath.XrToUnity(F32(d, o), F32(d, o + 4), F32(d, o + 8));
                EyeRot[e] = VrMath.XrToUnity(F32(d, o + 12), F32(d, o + 16), F32(d, o + 20), F32(d, o + 24));
                for (int k = 0; k < 4; k++)
                    EyeTan[e][k] = Mathf.Tan(F32(d, o + 28 + 4 * k));
            }
            PointerActive = (Flags & FlagPointer) != 0 && d.Length >= SizeWithPointer;
            if (PointerActive)
            {
                AimPos = VrMath.XrToUnity(F32(d, 112), F32(d, 116), F32(d, 120));
                AimRot = VrMath.XrToUnity(F32(d, 124), F32(d, 128), F32(d, 132), F32(d, 136));
            }
            return true;
        }

        static uint U32(byte[] d, int o)
        {
            return System.BitConverter.ToUInt32(d, o);
        }

        static float F32(byte[] d, int o)
        {
            return System.BitConverter.ToSingle(d, o);
        }
    }

    public static class VrMath
    {
        /// <summary>OpenXR is right-handed (-Z forward), Unity left-handed (+Z forward): mirror Z.</summary>
        public static Vector3 XrToUnity(float x, float y, float z)
        {
            return new Vector3(x, y, -z);
        }

        public static Quaternion XrToUnity(float x, float y, float z, float w)
        {
            return new Quaternion(-x, -y, z, w);
        }

        /// <summary>
        /// Off-axis projection from half-angle tangents. Unity's camera space looks
        /// down -Z like OpenXR's view space, so the runtime's field of view applies as is.
        /// </summary>
        public static Matrix4x4 Projection(float left, float right, float up, float down, float near, float far)
        {
            Matrix4x4 m = Matrix4x4.zero;
            m.m00 = 2f / (right - left);
            m.m02 = (right + left) / (right - left);
            m.m11 = 2f / (up - down);
            m.m12 = (up + down) / (up - down);
            m.m22 = -(far + near) / (far - near);
            m.m23 = -2f * far * near / (far - near);
            m.m32 = -1f;
            return m;
        }

        /// <summary>Unity's worldToCameraMatrix for a camera at this pose: camera space looks down -Z.</summary>
        public static Matrix4x4 View(Vector3 position, Quaternion rotation)
        {
            return Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(position, rotation, Vector3.one).inverse;
        }

        /// <summary>Heading in degrees, ignoring pitch and roll.</summary>
        public static float Yaw(Quaternion q)
        {
            Vector3 f = q * Vector3.forward;
            if (f.x * f.x + f.z * f.z < 1e-6f) f = q * Vector3.down;   // looking straight up or down
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }
    }
}
