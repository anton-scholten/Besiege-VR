using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The mod's side of the protocol (docs/PROTOCOL.md): once a frame, the layout goes to
    /// the native plugin (VrNative) and the latest predicted eye poses come back, in the
    /// same call. Was an HTTP GET to a separate helper program while the mod went through Besiege's
    /// loader, which refused native code.
    /// </summary>
    public class VrLink
    {
        public const uint Magic = 0x31525642u;   // "BVR1", little-endian
        public const int Size = 112;
        public const int SizeWithPointer = 140;
        public const int SizeWithHands = 196;
        public const int SizeWithWalk = 204;
        public const int SizeWithOrbit = 212;
        public const int SizeWithKnob = 216;
        public const int SizeWithAims = 272;
        public const int SizeWithKeys = 276;
        public const int SizeWithRecenter = 280;
        public const int SizeWithPad = 284;
        public const int SizeWithDragX = 288;
        public const int SizeWithBindings = 316;
        public const int SizeWithAnalog = 328;
        public const uint FlagTracking = 1u;
        public const uint FlagPointer = 2u;
        public const uint FlagLeftHand = 4u;
        public const uint FlagRightHand = 8u;
        public const uint FlagWalk = 16u;
        public const uint FlagOrbit = 32u;
        public const uint FlagKnob = 64u;
        public const uint FlagLeftAim = 65536u;
        public const uint FlagRightAim = 131072u;
        public const uint FlagOnBar = 262144u;   // a ray is on a fanned bar or a part raised from one
        public const uint FlagOnSkins = 524288u;
        public const uint FlagOnKeyboard = 2097152u;   // the pointing ray is on the VR keyboard (or its raised key)
        public const uint FlagBindings = 1048576u; // the actions' bound inputs follow the drag x // the pointing ray is on the block bar's open skin list
        public const uint ModelMagic = 0x48525642u;   // "BVRH"
        public const uint PreviewMagic = 0x50525642u; // "BVRP", 44 bytes, last

        /// <summary>Where the plugin shows the model preview's quad (VrPreview): tracking space, metres.</summary>
        public bool PreviewShown;
        public Vector3 PreviewPos;
        public Quaternion PreviewRot = Quaternion.identity;
        public Vector2 PreviewSize;

        public bool Connected;
        /// <summary>How often the runtime recentred (mod 256): the mod follows when it changes.</summary>
        public int RuntimeRecenters = -1;
        public bool TrackingValid;
        /// <summary>The left thumbstick (x right, y forward, -1..1), zero at rest: the player walks.</summary>
        public Vector2 Walk;
        /// <summary>The right thumbstick sideways (-1..1), zero at rest: Besiege's camera orbits.</summary>
        public float Orbit;
        /// <summary>The right stick's up/down (up positive), sent with Orbit.</summary>
        public float OrbitY;
        /// <summary>The left grip holds the time knob (FlagKnob); Knob: degrees turned since, clockwise.</summary>
        public bool KnobHeld;
        public float Knob;
        /// <summary>Besiege keys the controllers hold down (VrGameKeys bits).</summary>
        public uint Keys;
        /// <summary>The right stick held for a camera reset: seconds so far (0: not held, or done).</summary>
        public float RecenterSeconds;
        /// <summary>Every controller input as held (VrPad bits; the right hand shifted by 16).</summary>
        public uint Pad;
        /// <summary>What each binding row is bound to: [hand * 14 + row * 2 + k], VrBindings' kinds,
        /// 0 for none; valid while BoundKnown.</summary>
        public readonly byte[] Bound = new byte[28];
        public bool BoundKnown;
        /// <summary>The pointing hand's x on its menu in game pixels, not held inside the window (the
        /// mouse is): a value drag goes on past the window's edge. NaN while it is on no menu.</summary>
        public float DragX = float.NaN;
        /// <summary>How far each analogue input is pushed, 0-255: per hand (left, right) trigger,
        /// grip, stick up, down, left, right; valid while AnalogKnown.</summary>
        public readonly byte[] Analog = new byte[12];
        public bool AnalogKnown;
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

        /// <summary>Per hand (0 left, 1 right): the controller is tracked, at this grip pose (tracking space, same time as the eyes).</summary>
        public readonly bool[] HandActive = new bool[2];
        public readonly Vector3[] HandPos = new Vector3[2];
        public readonly Quaternion[] HandRot = { Quaternion.identity, Quaternion.identity };

        /// <summary>Per hand: its ray is on no menu, along this aim pose (tracking space, same time as the eyes).</summary>
        public readonly bool[] HandAimActive = new bool[2];
        public readonly Vector3[] HandAimPos = new Vector3[2];
        public readonly Quaternion[] HandAimRot = { Quaternion.identity, Quaternion.identity };

        /// <summary>
        /// Per hand: the runtime's own controller model, when it has one (SteamVR does).
        /// ModelVersion 0: none; it changes when the model does, and the asset is then fetched
        /// from /model (VrHands). Node poses are relative to the model, in the asset's node order.
        /// </summary>
        public readonly uint[] ModelVersion = new uint[2];
        public readonly bool[] ModelLocated = new bool[2];
        public readonly Vector3[] ModelPos = new Vector3[2];
        public readonly Quaternion[] ModelRot = { Quaternion.identity, Quaternion.identity };
        public readonly List<Vector3>[] NodePos = { new List<Vector3>(), new List<Vector3>() };
        public readonly List<Quaternion>[] NodeRot = { new List<Quaternion>(), new List<Quaternion>() };
        public readonly List<bool>[] NodeVisible = { new List<bool>(), new List<bool>() };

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
        /// Call once per frame. While the headset is not there, only once a second. `query`
        /// is only called when a request actually goes out, so its events are sent once.
        /// </summary>
        public void Poll(System.Func<string> query)
        {
            if (!Connected && Time.realtimeSinceStartup < nextAttempt) return;
            byte[] answer;
            int status = VrNative.Request(query(), out answer);
            Finish(status == 200 && Parse(answer));
        }

        public string Describe()
        {
            return "eye " + RecommendedWidth + "x" + RecommendedHeight + " @ " + RefreshRate + " Hz";
        }

        void Finish(bool ok)
        {
            if (ok)
            {
                if (!Connected) VrLog.Info("headset connected");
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
                VrLog.Info("headset lost");
            }
            if (!Connected) nextAttempt = Time.realtimeSinceStartup + 1f;
        }

        // BESIEGEVR_TEST_RATE=1: the rate as SteamVR gives it while frames are missed. Its display
        // period is two or three times the headset's then: for 0.3 s of every second here.
        // BESIEGEVR_TEST_RATE=<hz>@<seconds>: the same, and the player sets the headset to that rate then.
        static readonly string testRate = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_RATE") ?? "";
        static readonly bool TestRate = testRate.Length > 0 && testRate != "0";

        static float FakeRate(float hz)
        {
            float t = Time.realtimeSinceStartup;
            int at = testRate.IndexOf('@');
            if (at > 0 && t >= VrSettings.Parse(testRate.Substring(at + 1), 0f)) hz = VrSettings.Parse(testRate.Substring(0, at), hz);
            if (t % 1f > 0.3f) return hz;
            return (int)t % 5 == 0 ? hz / 3f : hz / 2f;
        }

        bool Parse(byte[] d)
        {
            if (d == null || d.Length < Size || U32(d, 0) != Magic) return false;
            PoseId = U32(d, 4);
            Flags = U32(d, 8);
            RecommendedWidth = (int)U32(d, 12);
            RecommendedHeight = (int)U32(d, 16);
            RefreshRate = F32(d, 20);
            if (TestRate) RefreshRate = FakeRate(RefreshRate);
            TrackingValid = (Flags & FlagTracking) != 0;
            RuntimeRecenters = (int)((Flags >> 8) & 0xFFu);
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
            for (int h = 0; h < 2; h++)
            {
                HandActive[h] = (Flags & (h == 0 ? FlagLeftHand : FlagRightHand)) != 0 && d.Length >= SizeWithHands;
                if (!HandActive[h]) continue;
                int o = 140 + 28 * h;
                HandPos[h] = VrMath.XrToUnity(F32(d, o), F32(d, o + 4), F32(d, o + 8));
                HandRot[h] = VrMath.XrToUnity(F32(d, o + 12), F32(d, o + 16), F32(d, o + 20), F32(d, o + 24));
            }
            bool walk = (Flags & FlagWalk) != 0 && d.Length >= SizeWithWalk;
            Walk = walk ? new Vector2(F32(d, 196), F32(d, 200)) : Vector2.zero;
            bool orbit = (Flags & FlagOrbit) != 0 && d.Length >= SizeWithOrbit;
            Orbit = orbit ? F32(d, 204) : 0f;
            OrbitY = orbit ? F32(d, 208) : 0f;
            Keys = d.Length >= SizeWithKeys ? U32(d, SizeWithAims) : 0u;
            RecenterSeconds = d.Length >= SizeWithRecenter ? F32(d, SizeWithKeys) : 0f;
            Pad = d.Length >= SizeWithPad && U32(d, SizeWithRecenter) != ModelMagic ? U32(d, SizeWithRecenter) : 0u;
            float dx = d.Length >= SizeWithDragX && models0(d) ? F32(d, SizeWithPad) : -1e9f;
            DragX = dx > -1e8f ? dx : float.NaN;
            BoundKnown = (Flags & FlagBindings) != 0 && d.Length >= SizeWithBindings && models0(d);
            if (BoundKnown) System.Buffer.BlockCopy(d, SizeWithDragX, Bound, 0, 28);
            AnalogKnown = d.Length >= SizeWithAnalog && models0(d) && U32(d, SizeWithDragX) != ModelMagic && U32(d, SizeWithBindings) != ModelMagic;
            if (AnalogKnown) System.Buffer.BlockCopy(d, SizeWithBindings, Analog, 0, 12);
            KnobHeld = (Flags & FlagKnob) != 0 && d.Length >= SizeWithKnob;
            Knob = KnobHeld ? F32(d, 212) : 0f;
            for (int h = 0; h < 2; h++)
            {
                HandAimActive[h] = (Flags & (h == 0 ? FlagLeftAim : FlagRightAim)) != 0 && d.Length >= SizeWithAims;
                if (!HandAimActive[h]) continue;
                int o = 216 + 28 * h;
                HandAimPos[h] = VrMath.XrToUnity(F32(d, o), F32(d, o + 4), F32(d, o + 8));
                HandAimRot[h] = VrMath.XrToUnity(F32(d, o + 12), F32(d, o + 16), F32(d, o + 20), F32(d, o + 24));
            }
            // The controller models follow the fixed answer, which grew twice (walk, orbit).
            int models = SizeWithHands;
            if (d.Length >= SizeWithWalk && U32(d, SizeWithHands) != ModelMagic) models = SizeWithWalk;
            if (models == SizeWithWalk && d.Length >= SizeWithOrbit && U32(d, SizeWithWalk) != ModelMagic) models = SizeWithOrbit;
            if (models == SizeWithOrbit && d.Length >= SizeWithKnob && U32(d, SizeWithOrbit) != ModelMagic) models = SizeWithKnob;
            if (models == SizeWithKnob && d.Length >= SizeWithAims && U32(d, SizeWithKnob) != ModelMagic) models = SizeWithAims;
            if (models == SizeWithAims && d.Length >= SizeWithKeys && U32(d, SizeWithAims) != ModelMagic) models = SizeWithKeys;
            if (models == SizeWithKeys && d.Length >= SizeWithRecenter && U32(d, SizeWithKeys) != ModelMagic) models = SizeWithRecenter;
            if (models == SizeWithRecenter && d.Length >= SizeWithPad && U32(d, SizeWithRecenter) != ModelMagic) models = SizeWithPad;
            if (models == SizeWithPad && d.Length >= SizeWithDragX && U32(d, SizeWithPad) != ModelMagic) models = SizeWithDragX;
            if (models == SizeWithDragX && d.Length >= SizeWithBindings && U32(d, SizeWithDragX) != ModelMagic) models = SizeWithBindings;
            if (models == SizeWithBindings && d.Length >= SizeWithAnalog && U32(d, SizeWithBindings) != ModelMagic) models = SizeWithAnalog;
            ParseModels(d, models);
            int t = d.Length - 44;
            PreviewShown = t >= SizeWithHands && U32(d, t) == PreviewMagic && (U32(d, t + 4) & 1u) != 0;
            if (PreviewShown)
            {
                PreviewPos = VrMath.XrToUnity(F32(d, t + 8), F32(d, t + 12), F32(d, t + 16));
                PreviewRot = VrMath.XrToUnity(F32(d, t + 20), F32(d, t + 24), F32(d, t + 28), F32(d, t + 32));
                PreviewSize = new Vector2(F32(d, t + 36), F32(d, t + 40));
            }
            return true;
        }

        // The controller-model trailer after the fixed answer, if the plugin sent one.
        // The fixed answer reaches the drag x (not the controller models' magic in its place).
        static bool models0(byte[] d)
        {
            return U32(d, SizeWithRecenter) != ModelMagic && U32(d, SizeWithPad) != ModelMagic;
        }

        void ParseModels(byte[] d, int start)
        {
            int o = start;
            bool have = d.Length >= o + 4 && U32(d, o) == ModelMagic;
            o += 4;
            for (int h = 0; h < 2; h++)
            {
                NodePos[h].Clear();
                NodeRot[h].Clear();
                NodeVisible[h].Clear();
                if (!have || d.Length < o + 40)
                {
                    have = false;
                    ModelVersion[h] = 0;
                    ModelLocated[h] = false;
                    continue;
                }
                ModelVersion[h] = U32(d, o);
                ModelLocated[h] = (U32(d, o + 4) & 1u) != 0;
                ModelPos[h] = VrMath.XrToUnity(F32(d, o + 8), F32(d, o + 12), F32(d, o + 16));
                ModelRot[h] = VrMath.XrToUnity(F32(d, o + 20), F32(d, o + 24), F32(d, o + 28), F32(d, o + 32));
                int count = (int)U32(d, o + 36);
                o += 40;
                if (count < 0 || d.Length < o + count * 32)
                {
                    have = false;
                    ModelVersion[h] = 0;
                    ModelLocated[h] = false;
                    continue;
                }
                for (int i = 0; i < count; i++, o += 32)
                {
                    NodePos[h].Add(VrMath.XrToUnity(F32(d, o), F32(d, o + 4), F32(d, o + 8)));
                    NodeRot[h].Add(VrMath.XrToUnity(F32(d, o + 12), F32(d, o + 16), F32(d, o + 20), F32(d, o + 24)));
                    NodeVisible[h].Add(U32(d, o + 28) != 0);
                }
            }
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
