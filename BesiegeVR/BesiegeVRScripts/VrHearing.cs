using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Sound heard from the player's head, not from Besiege's camera. Besiege's AudioListener sits on
    /// the main camera, with an AudioReverbZone round it; with the view free of that camera (or walked
    /// away from it) the player heard the level from wherever the camera was. While VR runs in a level
    /// the game's listener is switched off and one of the mod's own, on an object kept at the head
    /// every frame, hears instead, with a copy of the camera's reverb zone (on or off as the game's).
    /// Put back when VR stops and on the title, where the camera is where the view is.
    /// </summary>
    public class VrHearing
    {
        GameObject ear;
        AudioListener listener;
        AudioReverbZone reverb;
        AudioListener gameListener;     // switched off by the mod, to switch on again
        AudioReverbZone gameReverb;
        bool logged;
        float nextSearch;

        public void Follow(Vector3 position, Quaternion rotation)
        {
            // Besiege swaps listeners between scenes and modes (and its network scene adds one): take
            // whichever of its own is on, and switch it off.
            if ((gameListener == null && Time.unscaledTime >= nextSearch) || (gameListener != null && gameListener.enabled))
            {
                nextSearch = Time.unscaledTime + 2f;
                AudioListener found = FindGameListener();
                if (found != null && found != gameListener)
                {
                    Release();
                    gameListener = found;
                    gameReverb = found.GetComponent<AudioReverbZone>();
                    logged = false;
                }
            }
            if (gameListener == null) return;
            if (ear == null)
            {
                ear = new GameObject("BesiegeVR_Ear");
                Object.DontDestroyOnLoad(ear);
                listener = ear.AddComponent<AudioListener>();
                reverb = ear.AddComponent<AudioReverbZone>();
                reverb.enabled = false;
            }
            if (gameListener.enabled) gameListener.enabled = false;
            if (!listener.enabled) listener.enabled = true;
            ear.transform.position = position;
            ear.transform.rotation = rotation;
            if (gameReverb != null)
            {
                bool on = gameReverb.enabled && gameReverb.gameObject.activeInHierarchy;
                if (reverb.enabled != on) reverb.enabled = on;
                if (on && copiedFrom != gameReverb) CopyReverb();
            }
            else if (reverb.enabled) reverb.enabled = false;
            if (!logged)
            {
                logged = true;
                VrLog.Info("hearing from the head, not " + VrName.Of(gameListener.gameObject)
                           + (gameReverb != null ? " (reverb " + gameReverb.reverbPreset + ")" : ""));
            }
        }

        AudioReverbZone copiedFrom;

        // Every value, not the preset alone: Besiege's camera has a "User" preset, its own values.
        void CopyReverb()
        {
            copiedFrom = gameReverb;
            AudioReverbZone g = gameReverb;
            reverb.reverbPreset = g.reverbPreset;
            reverb.minDistance = g.minDistance;
            reverb.maxDistance = g.maxDistance;
            if (g.reverbPreset != AudioReverbPreset.User) return;
            reverb.room = g.room;
            reverb.roomHF = g.roomHF;
            reverb.roomLF = g.roomLF;
            reverb.decayTime = g.decayTime;
            reverb.decayHFRatio = g.decayHFRatio;
            reverb.reflections = g.reflections;
            reverb.reflectionsDelay = g.reflectionsDelay;
            reverb.reverb = g.reverb;
            reverb.reverbDelay = g.reverbDelay;
            reverb.HFReference = g.HFReference;
            reverb.LFReference = g.LFReference;
            reverb.diffusion = g.diffusion;
            reverb.density = g.density;
        }

        AudioListener FindGameListener()
        {
            Camera main = Camera.main;
            AudioListener l = main != null ? main.GetComponent<AudioListener>() : null;
            if (l != null && l.enabled) return l;
            // Elsewhere (a temporary one at a scene's start): searched only when the one held is
            // switched on again or gone, not every frame.
            AudioListener[] all = Object.FindObjectsOfType<AudioListener>();
            for (int i = 0; i < all.Length; i++)
                if (all[i] != listener && all[i].enabled) return all[i];
            return l;
        }

        /// <summary>The game's listener heard again; the mod's switched off.</summary>
        public void Release()
        {
            if (listener != null) listener.enabled = false;
            if (reverb != null) reverb.enabled = false;
            if (gameListener != null && !gameListener.enabled) gameListener.enabled = true;
            gameListener = null;
            gameReverb = null;
            copiedFrom = null;
        }

        public void Restore()
        {
            Release();
            if (ear != null) Object.Destroy(ear);
            ear = null;
            listener = null;
            reverb = null;
        }
    }
}
