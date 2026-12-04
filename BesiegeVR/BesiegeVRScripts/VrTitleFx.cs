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
    ///
    /// Also gives the title's DynamicTexts ("Join the community") a camera of their own.
    /// DynamicText pixel-snaps its position through its camera (Camera.main, the title camera)
    /// whenever that camera moves, and sizes its font from that camera's view. The controller
    /// pointer holds the title camera in perspective, looking down the ray, for the game's
    /// picking; snapped through that, the line jumped to the middle of the screen at another
    /// size. The stand-in is a disabled camera kept to the title camera's own view.
    ///
    /// And puts the mod's credit under Besiege's own ("BY SPIDERLING"), a TextMesh in the same
    /// font, size and colour, part of the logo's menu; removed when VR stops or the title is left.
    ///
    /// And brings the ring orbiting the planet (Mover/MAIN/Orbit: the moon, the level editor,
    /// the other worlds) towards the player by titleOrbitCloser metres. Its colliders move with
    /// it, so the world pointer still picks what is seen; put back when the title is left.
    /// </summary>
    public class VrTitleFx
    {
        const float ScanInterval = 0.2f;   // ripples are made on a click and last about a second

        readonly List<Renderer> hidden = new List<Renderer>();
        readonly List<Component> texts = new List<Component>();
        readonly List<Camera> textCams = new List<Camera>();
        Camera textCam;
        GameObject credit;
        Transform orbit;
        Vector3 orbitHome, orbitSet;
        float nextScan;
        const string CreditText = "A VR MOD BY WIZZ6RD";
        static System.Type dynamicText;
        static System.Reflection.FieldInfo camField;

        /// <param name="title">The title camera, or null off the title.</param>
        /// <param name="ortho">Its own orthographic setting (the pointer clears the flag).</param>
        public void Update(Camera title, bool ortho)
        {
            if (title == null)
            {
                Restore();
                return;
            }
            KeepTextCam(title, ortho);
            MoveOrbit(title);
            if (Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + ScanInterval;
            StandInTexts(title);
            if (credit == null) AddCredit();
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
            for (int i = 0; i < texts.Count; i++)
                if (texts[i] != null && (Camera)camField.GetValue(texts[i]) == textCam)
                    camField.SetValue(texts[i], textCams[i]);
            texts.Clear();
            textCams.Clear();
            if (textCam != null) Object.Destroy(textCam.gameObject);
            textCam = null;
            if (credit != null) Object.Destroy(credit);
            credit = null;
            if (orbit != null && orbit.position == orbitSet) orbit.position = orbitHome;
            orbit = null;
        }

        void MoveOrbit(Camera title)
        {
            if (orbit == null)
            {
                GameObject o = GameObject.Find("Mover/MAIN/Orbit");
                if (o == null) return;
                orbit = o.transform;
                orbitHome = orbit.position;
            }
            else if (orbit.position != orbitSet)
            {
                orbitHome = orbit.position;   // the game moved it since
            }
            // TitleSize metres span the title camera's 2 x orthographicSize units.
            float units = VrSettings.TitleOrbitCloser * 2f * title.orthographicSize / Mathf.Max(0.1f, VrSettings.TitleSize);
            orbitSet = orbitHome - title.transform.forward * units;
            orbit.position = orbitSet;
        }

        void AddCredit()
        {
            GameObject by = GameObject.Find("BY SPIDERLING GAMES");
            if (by == null || !by.activeInHierarchy) return;
            TextMesh source = by.GetComponent<TextMesh>();
            MeshRenderer sourceRenderer = by.GetComponent<MeshRenderer>();
            if (source == null || sourceRenderer == null) return;
            // Beside the button, not in it: CrediteButton's collider opens the credits.
            Transform parent = by.transform.parent != null && by.transform.parent.parent != null
                             ? by.transform.parent.parent : by.transform.parent;
            credit = new GameObject("BesiegeVR Credit");
            credit.layer = by.layer;
            credit.transform.SetParent(parent, false);
            credit.transform.position = by.transform.position
                                      - by.transform.up * (sourceRenderer.bounds.size.y * 1.3f);
            credit.transform.rotation = by.transform.rotation;
            credit.transform.localScale = Vector3.one;
            Vector3 lossy = by.transform.lossyScale, own = credit.transform.lossyScale;
            credit.transform.localScale = new Vector3(lossy.x / own.x, lossy.y / own.y, lossy.z / own.z);
            TextMesh t = credit.AddComponent<TextMesh>();
            t.font = source.font;
            t.fontSize = source.fontSize;
            t.fontStyle = source.fontStyle;
            t.characterSize = source.characterSize;
            t.lineSpacing = source.lineSpacing;
            t.anchor = source.anchor;
            t.alignment = source.alignment;
            t.tabSize = source.tabSize;
            t.richText = source.richText;
            t.offsetZ = source.offsetZ;
            t.color = source.color;
            t.text = CreditText;
            credit.GetComponent<MeshRenderer>().sharedMaterial = sourceRenderer.sharedMaterial;
            VrLog.Info("title: credit added under " + parent.name);
        }

        void KeepTextCam(Camera title, bool ortho)
        {
            if (textCam == null)
            {
                GameObject go = new GameObject("BesiegeVR Text Camera");
                go.hideFlags = HideFlags.HideAndDontSave;
                textCam = go.AddComponent<Camera>();
                textCam.enabled = false;
            }
            textCam.transform.position = title.transform.position;
            textCam.transform.rotation = title.transform.rotation;
            textCam.orthographic = ortho;
            textCam.orthographicSize = title.orthographicSize;
            textCam.fieldOfView = title.fieldOfView;
            textCam.nearClipPlane = title.nearClipPlane;
            textCam.farClipPlane = title.farClipPlane;
            textCam.rect = new Rect(0f, 0f, 1f, 1f);
        }

        void StandInTexts(Camera title)
        {
            if (dynamicText == null)
            {
                dynamicText = System.Type.GetType("DynamicText, DynamicText");
                if (dynamicText == null) return;
                camField = dynamicText.GetField("cam");
            }
            if (camField == null) return;
            foreach (Object o in Object.FindObjectsOfType(dynamicText))
            {
                Component c = (Component)o;
                Camera cam = (Camera)camField.GetValue(c);
                if (cam != title) continue;
                texts.Add(c);
                textCams.Add(cam);
                camField.SetValue(c, textCam);
            }
        }

        void Hide(Renderer r)
        {
            if (r == null || !r.enabled) return;
            r.enabled = false;
            hidden.Add(r);
        }
    }
}
