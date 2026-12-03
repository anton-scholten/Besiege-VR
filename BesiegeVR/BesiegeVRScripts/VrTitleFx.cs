using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Hides the title screen's click effects while VR is on. Both are drawn for a flat screen:
    /// ScreenSpaceParticleOnClick puts particles where the mouse is, a fixed distance in front of
    /// the camera, and SoundRipple grows a distortion ripple. In the headset they become a wavy
    /// plane floating in front of the buttons. Their renderers are switched off, and back on
    /// when VR stops or the title is left.
    /// </summary>
    public class VrTitleFx
    {
        const float ScanInterval = 0.2f;   // ripples are made on a click and last about a second

        readonly List<Renderer> hidden = new List<Renderer>();
        float nextScan;

        public void Update(bool title)
        {
            if (!title)
            {
                Restore();
                return;
            }
            if (Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + ScanInterval;
            foreach (ScreenSpaceParticleOnClick s in Object.FindObjectsOfType<ScreenSpaceParticleOnClick>())
                if (s.particleSys != null) Hide(s.particleSys.GetComponent<Renderer>());
            foreach (SoundRipple r in Object.FindObjectsOfType<SoundRipple>())
                Hide(r.GetComponent<Renderer>());
        }

        public void Restore()
        {
            foreach (Renderer r in hidden)
                if (r != null) r.enabled = true;
            hidden.Clear();
        }

        void Hide(Renderer r)
        {
            if (r == null || !r.enabled) return;
            r.enabled = false;
            hidden.Add(r);
        }
    }
}
