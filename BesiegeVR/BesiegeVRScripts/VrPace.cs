using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Holds the game to the headset's frame rate while VR is on, and puts the game's own
    /// frame cap and vsync back after.
    ///
    /// Every game frame is a new pair of eyes. Faster than the headset is wasted GPU time the
    /// runtime's compositor needs (SteamVR on Linux with NVIDIA has no async reprojection, so a
    /// busy GPU drops headset frames); a little slower than the headset is worse, an uneven
    /// cadence that judders, though the plugin's reprojection hides most of that. So: the
    /// headset's rate, or half of it -- every frame shown exactly twice -- when the game manages
    /// less than KeepUp of it. `auto` measures and decides, and tries the full rate again in
    /// each new scene. Measured: level editor 77 fps uncapped; halved to 45 it doubled the
    /// picture's age (6 headset frames against 3) and its frames showed double.
    /// </summary>
    public class VrPace
    {
        const float Window = 5f;         // seconds measured before deciding
        // Share of the full rate that counts as keeping up. Low: the plugin reprojects the eyes
        // every headset frame, so an uneven 77 fps on 90 Hz is smoother, and half as late, as an
        // even 45. Halving is for a game that really cannot keep up.
        const float KeepUp = 0.6f;
        const float Hitch = 0.25f;       // a frame this long is a load or a stall, not the pace

        bool applied;
        int targetBefore;
        int vsyncBefore;
        bool half;
        string scene = "";
        float windowStart;
        int windowFrames;

        public int Target { get; private set; }
        public bool Half { get { return half; } }

        /// <param name="refreshHz">The headset's display rate, from the plugin.</param>
        public void Update(float refreshHz)
        {
            string mode = VrSettings.FrameRate;
            if (mode == "off")
            {
                Restore();
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (!applied)
            {
                targetBefore = Application.targetFrameRate;
                vsyncBefore = QualitySettings.vSyncCount;
                applied = true;
                half = false;
                StartWindow(now);
            }
            string level = Application.loadedLevelName;
            if (level != scene)
            {
                scene = level;
                if (half && mode == "auto") VrLog.Info("new scene: trying the headset's full frame rate again");
                half = false;
                StartWindow(now);
            }

            int full = Mathf.RoundToInt(refreshHz);
            if (full < 30) full = 90;

            if (mode == "auto" && !half)
            {
                if (Time.unscaledDeltaTime > Hitch)
                {
                    StartWindow(now);
                }
                else
                {
                    windowFrames++;
                    float elapsed = now - windowStart;
                    if (elapsed >= Window)
                    {
                        float fps = windowFrames / elapsed;
                        if (fps < full * KeepUp)
                        {
                            half = true;
                            VrLog.Info("game at " + fps.ToString("F0") + " fps for a " + full + " Hz headset: holding it to "
                                       + (full / 2) + " fps, every frame shown twice (vr framerate full to override)");
                        }
                        StartWindow(now);
                    }
                }
            }

            bool useHalf = mode == "half" || (mode == "auto" && half);
            Target = useHalf ? full / 2 : full;
            if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;   // the monitor's 60 Hz must not pace it
            if (Application.targetFrameRate != Target) Application.targetFrameRate = Target;
        }

        public void Restore()
        {
            if (!applied) return;
            Application.targetFrameRate = targetBefore;
            QualitySettings.vSyncCount = vsyncBefore;
            applied = false;
            Target = 0;
        }

        void StartWindow(float now)
        {
            windowStart = now;
            windowFrames = 0;
        }
    }
}
