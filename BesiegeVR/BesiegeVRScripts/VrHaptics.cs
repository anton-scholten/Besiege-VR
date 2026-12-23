using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The controllers' vibrations that say something about the game (`vibration` in settings.txt,
    /// "Controller vibration %" in the VR MOD tab). Each kind of thing has a feel of its own: ticks for
    /// what the pointer passes over, a firmer click for a press, a low thud for something built, two
    /// short buzzes for a refusal, a rumble for as long as a god tool runs. The plugin plays them
    /// (`bvr_haptic`), and has those of the menus' handles, docking and the recentre countdown itself
    /// (controllers.cpp), where they need no game frame. A weaker pulse never cuts a stronger one
    /// short (the plugin). `BESIEGEVR_TRACE_HAPTICS=1` logs each, here by name and in vr.log as played.
    /// </summary>
    public static class VrHaptics
    {
        /// <summary>The hand that points (0 left, 1 right), and the other one.</summary>
        public static int Pointing { get { return VrSettings.LeftHanded ? 0 : 1; } }
        public static int Other { get { return VrSettings.LeftHanded ? 1 : 0; } }

        static readonly bool trace = System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_HAPTICS") != null;
        const float TickEvery = 0.04f;   // seconds between two ticks of what is swept over
        static float nextTick;
        static bool failed;

        static void Play(string what, int hand, float amplitude, float seconds, float hz, float delay)
        {
            if (VrSettings.Vibration <= 0f) return;
            if (trace) VrLog.Info("haptic " + what + ": hand " + hand + " " + amplitude.ToString("F2") + " " + (seconds * 1000f).ToString("F0") + " ms");
            VrNative.Haptic(hand, amplitude, seconds, hz, delay);
        }

        static void Both(string what, float amplitude, float seconds, float hz, float delay)
        {
            Play(what, 0, amplitude, seconds, hz, delay);
            Play(what, 1, amplitude, seconds, hz, delay);
        }

        static bool TickDue()
        {
            if (Time.unscaledTime < nextTick) return false;
            nextTick = Time.unscaledTime + TickEvery;
            return true;
        }

        // ---- what is felt ------------------------------------------------------------------------

        public static void Hover() { if (TickDue()) Play("hover", Pointing, 0.2f, 0.012f, 200f, 0f); }
        public static void Click() { Play("click", Pointing, 0.45f, 0.018f, 200f, 0f); }
        public static void Key() { Play("key", Pointing, 0.35f, 0.015f, 220f, 0f); }
        /// <summary>A controller button did something (menu, rotate, flip).</summary>
        public static void Button(int hand) { Play("button", hand, 0.35f, 0.018f, 180f, 0f); }

        /// <summary>A knob, slider or handle came onto a step; `strong` for its ends and its normal value.</summary>
        public static void Detent(int hand, bool strong)
        {
            if (strong) Play("detent (strong)", hand, 0.6f, 0.025f, 160f, 0f);
            else if (TickDue()) Play("detent", hand, 0.3f, 0.014f, 200f, 0f);
        }

        public static void Placed() { Play("placed", Pointing, 0.6f, 0.04f, 80f, 0f); }

        public static void Erased()
        {
            Play("erased", Pointing, 0.6f, 0.015f, 200f, 0f);
            Play("erased", Pointing, 0.3f, 0.03f, 90f, 0.045f);
        }

        /// <summary>Refused: two buzzes.</summary>
        public static void Refused()
        {
            Play("refused", Pointing, 0.6f, 0.06f, 60f, 0f);
            Play("refused", Pointing, 0.6f, 0.06f, 60f, 0.12f);
        }

        /// <summary>A controller input taken by Besiege's key mapper.</summary>
        public static void Mapped(int hand)
        {
            Play("mapped", hand, 0.4f, 0.02f, 180f, 0f);
            Play("mapped", hand, 0.6f, 0.03f, 220f, 0.08f);
        }

        /// <summary>The box selection took something in, or let something go.</summary>
        public static void BoxChanged(bool more) { if (TickDue()) Play("box", Pointing, more ? 0.35f : 0.18f, 0.014f, 200f, 0f); }

        static void Simulation(bool on)
        {
            // Rising for a start, falling for a stop.
            Both(on ? "start" : "stop", on ? 0.3f : 0.6f, 0.04f, on ? 90f : 160f, 0f);
            Both(on ? "start" : "stop", on ? 0.7f : 0.25f, on ? 0.08f : 0.04f, on ? 160f : 90f, 0.08f);
        }

        static void Won()
        {
            for (int i = 0; i < 3; i++) Both("won", 0.4f + 0.1f * i, 0.05f, 160f, 0.13f * i);
            Both("won", 0.9f, 0.3f, 200f, 0.42f);
        }

        /// <summary>A sword hit something: harder and longer the faster (`force` 0 to 1).</summary>
        public static void SwordHit(int hand, float force)
        {
            force = Mathf.Clamp01(force);
            Play("sword", hand, 0.2f + 0.8f * force, 0.025f + 0.065f * force, Mathf.Lerp(160f, 70f, force), 0f);
        }

        public static void MeteorCalled() { Play("meteor called", Pointing, 0.4f, 0.05f, 100f, 0f); }

        /// <summary>A meteor landed `metres` away: a thud in both hands that dies away.</summary>
        public static void MeteorLanded(float metres)
        {
            float a = Mathf.Clamp(1.1f - metres / 120f, 0.15f, 1f);
            Both("meteor landed", a, 0.13f, 50f, 0f);
            Both("meteor landed", a * 0.55f, 0.13f, 45f, 0.13f);
            Both("meteor landed", a * 0.25f, 0.2f, 40f, 0.26f);
        }

        // Held tools: short pulses, each a little longer than the wait for the next, so the rumble has
        // no gaps and stops by itself with the tool.
        const float RumbleEvery = 0.06f, RumbleSeconds = 0.1f;
        static float nextRumble;

        static bool RumbleDue()
        {
            if (Time.unscaledTime < nextRumble) return false;
            nextRumble = Time.unscaledTime + RumbleEvery;
            return true;
        }

        /// <summary>The wind blows: low and uneven, stronger the more bodies it pushes.</summary>
        public static void Wind(int bodies)
        {
            if (!RumbleDue()) return;
            float gust = Mathf.PerlinNoise(Time.unscaledTime * 3f, 0.5f);
            Play("wind", Pointing, 0.12f + 0.18f * gust + Mathf.Min(0.2f, bodies * 0.015f), RumbleSeconds, 60f, 0f);
        }

        /// <summary>The sun ray burns: a steady high hum.</summary>
        public static void Sun()
        {
            if (RumbleDue()) Play("sun", Pointing, 0.35f + 0.08f * Mathf.Sin(Time.unscaledTime * 23f), RumbleSeconds, 170f, 0f);
        }

        // ---- what is watched ---------------------------------------------------------------------

        static readonly System.Reflection.FieldInfo lastHits = LastHits();
        static System.Reflection.FieldInfo hitTarget;

        static System.Reflection.FieldInfo LastHits()
        {
            System.Type sme = typeof(Camera).Assembly.GetType("UnityEngine.SendMouseEvents");
            return sme != null ? sme.GetField("m_LastHit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static) : null;
        }

        static GameObject under;
        static bool underButton;
        static int scene = -1;
        static bool simulating, won, warned;
        static int blocks = -1, entities = -1;
        static Machine machine;
        static float pressedAt = -10f;
        static uint keysWere, padWas;

        /// <summary>Once a frame while VR shows, after the pose answer. `onMenu`: the mouse is on a menu.</summary>
        public static void Update(bool onMenu, bool loading, uint keys, uint pad)
        {
            if (failed) return;
            try
            {
                Watch(onMenu, loading, keys, pad);
            }
            catch (System.Exception e)
            {
                failed = true;
                VrLog.Warn("haptics: switched off what follows the game: " + e);
            }
        }

        static void Watch(bool onMenu, bool loading, uint keys, uint pad)
        {
            bool fresh = Application.loadedLevel != scene || loading;
            int sceneWas = scene;
            scene = Application.loadedLevel;

            // The button, handle or level under the pointer, by Unity's own mouse events.
            GameObject now = Under();
            if (now != under)
            {
                under = now;
                underButton = now != null && IsButton(now.transform);
                if (underButton && !fresh && !Input.GetMouseButton(0)) Hover();
            }
            if (Input.GetMouseButtonDown(0) && (underButton || onMenu) || Input.GetMouseButtonDown(1) && onMenu) Click();

            // Controller buttons whose job has no feel of its own.
            uint down = keys & ~keysWere;
            keysWere = keys;
            if ((down & VrGameKeys.Escape) != 0) Button(Other);
            if (!StatMaster.levelSimulating && !StatMaster.isMainMenu)
            {
                if ((down & VrGameKeys.Rotate) != 0) Button(Pointing);
                if ((down & VrGameKeys.Flip) != 0) Button(Other);
            }
            if (VrPad.Held(pad, Pointing, 5) && !VrPad.Held(padWas, Pointing, 5)) Button(Pointing);
            padWas = pad;

            bool sim = StatMaster.levelSimulating;
            // Not `fresh`: Besiege flags a load for a moment when a run ends in the level editor.
            if (sim != simulating && scene == sceneWas) Simulation(sim);
            bool settled = sim == simulating && !sim;
            simulating = sim;

            // Something built or removed by the player's trigger or delete key (not a machine loading).
            if (Input.GetMouseButton(0) || (keys & VrGameKeys.Delete) != 0) pressedAt = Time.unscaledTime;
            Machine m = Machine.Active();
            int count = m != null ? m.DisplayBlockCount : -1;
            int things = StatMaster.isMP && LevelEditor.Instance != null && !loading && LevelEditor.Instance.Entities != null
                         ? LevelEditor.Instance.Entities.Count : -1;
            if (!fresh && settled && m == machine && Time.unscaledTime - pressedAt < 0.5f)
            {
                if (blocks >= 0 && count > blocks || entities >= 0 && things > entities) Placed();
                else if (count >= 0 && count < blocks || things >= 0 && things < entities) Erased();
            }
            machine = m;
            blocks = count;
            entities = things;

            bool warning = VrPanes.WarningFrame >= Time.frameCount - 2;
            // Only after a press: Besiege shows it for a moment as a level comes up as well.
            if (warning && !warned && !fresh && Time.unscaledTime - pressedAt < 1f) Refused();
            warned = warning;

            if (VrPanes.WinShowing && !won) Won();
            won = VrPanes.WinShowing;
        }

        static GameObject Under()
        {
            System.Array hits = lastHits != null ? lastHits.GetValue(null) as System.Array : null;
            if (hits == null) return null;
            for (int i = 0; i < hits.Length; i++)
            {
                object info = hits.GetValue(i);
                if (hitTarget == null) hitTarget = info.GetType().GetField("target");
                GameObject g = hitTarget != null ? hitTarget.GetValue(info) as GameObject : null;
                if (g != null) return g;
            }
            return null;
        }

        static bool IsButton(Transform t)
        {
            return VrPanes.HasButtonBehaviour(t) || t.GetComponent<VrKeyCap>() != null
                   || t.GetComponentInParent<Selectors.ValueHolder>() != null || t.GetComponentInParent<LoadALevel>() != null;
        }
    }

    /// <summary>On a sword (VrGodTools): what it hits is felt in the hand that holds it.</summary>
    public class VrSwordFeel : MonoBehaviour
    {
        internal int Hand;
        internal float Scale = 1f;
        const float FullSpeed = 8f;   // metres a second of real swing: the hardest hit
        float next;

        void OnCollisionEnter(Collision c)
        {
            // The body moves in the game's time: at a slow time scale its speed is that much higher.
            float speed = c.relativeVelocity.magnitude * Time.timeScale / Mathf.Max(1e-3f, Scale);
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.05f;
            VrHaptics.SwordHit(Hand, speed / FullSpeed);
        }
    }
}
