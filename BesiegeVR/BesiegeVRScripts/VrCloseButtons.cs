using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The close crosses of the mod list ("Close", a mesh UIButton that grows on hover), the
    /// options window ("QUIT WINDOW ICON") and the achievements ("Close_Button", uGUI) are small
    /// targets for a controller ray: twice the size while VR runs, collider and all (the collider
    /// scales with its transform, uGUI's hit area with its RectTransform). Put back when VR stops.
    /// </summary>
    public class VrCloseButtons
    {
        const float Factor = 2f;
        const float ServerFactor = 1.6f;
        static readonly System.Reflection.FieldInfo uiRest = typeof(ScaleOnMouseOverUIAuto).GetField("InitialScale",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        // uGUI crosses' hover scalers: they keep the scale they woke with and set it back on every
        // pointer exit, which undid the growth at the first hover.
        readonly List<ScaleOnMouseOverUIAuto> uiHovers = new List<ScaleOnMouseOverUIAuto>();
        readonly List<float> uiFactor = new List<float>();
        static readonly string[] meshRoots = { "Mod List", "OptionsMenu", "LEVEL SETTINGS", "SKIN PACK WINDOW", "FileBrowserView" };
        // Each corner cross the same size in the headset, about 3 cm, as the title's mod list's and
        // options' (measured from pane dumps: 28 px in the 1225 px mod list shown at twice the mod
        // list's scale, 0.031 m; options 0.029 m). The plugin shows important windows twice the mod
        // list's scale but no wider than about 70 degrees: the options (2245 px), level settings
        // (2334 px), skin pack window (2271 px) and file browser are held to that, the mod list
        // (1225 px) is not. Before: level settings' and the file browser's crosses were half the
        // options', the skin pack window's four fifths. The store announcement's, at rest, is the
        // mod list's already (measured hovered, Besiege's 1.4, it looked half again as large).
        static readonly float[] meshFactors = { 1.3f, 2f, 2f, 1.27f, 2.1f };
        static readonly string[] meshNames = { "Close", "QUIT WINDOW ICON", "Close Button" };
        static readonly System.Reflection.FieldInfo restScale = ScalerField("startScale");
        // Awake works the hovered, pressed and normal sizes out from startScale and keeps them; with
        // absoluteScale the scaler eases back to them every frame, so all four are grown, or the
        // mod list's and options' crosses went back to their own size.
        static readonly System.Reflection.FieldInfo[] sizeFields = {
            restScale, ScalerField("normalScale"), ScalerField("overScale"), ScalerField("pressedScale") };

        static System.Reflection.FieldInfo ScalerField(string name)
        {
            return typeof(ScaleOnMouseOver).GetField(name,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        }

        static void ScaleSizes(ScaleOnMouseOver s, float f)
        {
            foreach (System.Reflection.FieldInfo fi in sizeFields)
                if (fi != null && fi.FieldType == typeof(Vector3)) fi.SetValue(s, (Vector3)fi.GetValue(s) * f);
        }

        readonly List<Transform> grown = new List<Transform>();
        readonly List<Vector3> before = new List<Vector3>();
        readonly List<ScaleOnMouseOver> hovers = new List<ScaleOnMouseOver>();
        readonly List<float> hoverFactor = new List<float>();
        float nextScan;   // 0: search on the next update
        float rescanAt;
        int scanScene = -1;

        /// <param name="menusChanged">A window opened or closed since last frame. Only then, and
        /// in a new scene, is the scene searched: its FindObjectsOfType took up to 30 ms on the
        /// islands, and every half second they made a hitch.</param>
        public void Update(bool menusChanged)
        {
            // Once more 0.6 s after a window opened or closed: the mod list switches its parts on
            // after the frame it is reported, and its cross was never found.
            if (menusChanged) rescanAt = Time.unscaledTime + 0.6f;
            bool late = rescanAt > 0f && Time.unscaledTime >= rescanAt;
            if (late) rescanAt = 0f;
            if (!menusChanged && !late && Application.loadedLevel == scanScene && nextScan > 0f) return;
            scanScene = Application.loadedLevel;
            nextScan = 1f;
            for (int i = 0; i < meshRoots.Length; i++)
            {
                GameObject g = GameObject.Find(meshRoots[i]);
                if (g == null) continue;
                foreach (Transform t in g.GetComponentsInChildren<Transform>(false))
                {
                    if (TextCross(t)) MakeButton(t, g.transform);
                    if (System.Array.IndexOf(meshNames, t.name) >= 0 && t.GetComponent<Collider>() != null) Grow(t, meshFactors[i]);
                    else if (made.Contains(t)) Grow(t, meshFactors[i]);
                }
            }
            VrSceneScan.Refresh();
            foreach (UnityEngine.UI.Button b in VrSceneScan.Buttons)
            {
                if (b.name == "Close_Button") Grow(b.transform, Factor);
                // The server management's cross (multiplayer host): 25 px in a 1568 px window.
                else if (b.name == "r_closeButton" && b.transform.parent != null && b.transform.parent.name == "ServerManagementMenu")
                    Grow(b.transform, ServerFactor);
            }
        }

        // The level settings' cross is a red "X" TextMesh (`Cancel`) with no collider of its own; its
        // QUIT WINDOW ICON stays off, and a click there reaches the window's own backdrop.
        static bool TextCross(Transform t)
        {
            // The file browser's "X" is the text inside its Close Button, which grows already.
            if (t.GetComponent<Collider>() != null || (t.parent != null && t.parent.GetComponent<Collider>() != null)) return false;
            TextMesh m = t.GetComponent<TextMesh>();
            return m != null && m.text == "X";
        }

        // Parts added to text crosses (a collider, Besiege's hover scaler, the click forwarder),
        // destroyed when VR stops.
        readonly List<Transform> made = new List<Transform>();
        readonly List<Component> added = new List<Component>();

        // The level settings' "X" did not grow or rise on hover as the other crosses do: it had no
        // collider. It gets one round its text (a little larger, for the ray), Besiege's own
        // ScaleOnMouseOver (so it grows, and VrFanUi raises it as a button), and a forwarder that
        // hands its click to the window's backdrop, which used to take it (DisableObjectOnClick).
        void MakeButton(Transform t, Transform root)
        {
            if (made.Contains(t)) return;
            DisableObjectOnClick closer = null;
            foreach (DisableObjectOnClick d in root.GetComponentsInChildren<DisableObjectOnClick>(false))
                if (d.GetComponent<Collider>() != null) { closer = d; break; }
            if (closer == null) return;
            BoxCollider box = t.gameObject.AddComponent<BoxCollider>();   // sized to the text's mesh
            box.size = new Vector3(box.size.x * 1.6f, box.size.y * 1.6f, Mathf.Max(box.size.z, 0.01f));
            // Its Awake reads objToScale.localScale, and AddComponent runs Awake at once on an active
            // object: with objToScale still null it threw, kept a zero rest scale, and its OnDisable
            // shrank the cross to nothing when the window closed. Added while the cross is inactive,
            // Awake waits until objToScale is set.
            t.gameObject.SetActive(false);
            ScaleOnMouseOver hover = t.gameObject.AddComponent<ScaleOnMouseOver>();
            hover.objToScale = t;
            t.gameObject.SetActive(true);
            VrClickThrough through = t.gameObject.AddComponent<VrClickThrough>();
            through.Target = closer;
            added.Add(box);
            added.Add(hover);
            added.Add(through);
            made.Add(t);
            VrLog.Info("close cross made a button: " + t.name + ", click to " + closer.name);
        }

        void Grow(Transform t, float factor)
        {
            if (grown.Contains(t)) return;
            // Its scale at rest: a hovered one is 1.4 times that for the moment.
            Vector3 rest = t.localScale;
            ScaleOnMouseOver hover = null;
            foreach (ScaleOnMouseOver s in t.GetComponents<ScaleOnMouseOver>())
                if (s.objToScale == t || s.objToScale == null) hover = s;
            if (hover != null && restScale != null)
            {
                Vector3 start = (Vector3)restScale.GetValue(hover);
                if (start != Vector3.zero)
                {
                    rest = start;
                    hovers.Add(hover);
                    ScaleSizes(hover, factor);
                    hoverFactor.Add(factor);
                }
            }
            foreach (ScaleOnMouseOverUIAuto u in t.GetComponents<ScaleOnMouseOverUIAuto>())
                if (uiRest != null && (u.Target == null || u.Target == t))
                {
                    Vector3 start = (Vector3)uiRest.GetValue(u);
                    if (start == Vector3.zero) continue;
                    rest = start;
                    uiRest.SetValue(u, start * factor);
                    uiHovers.Add(u);
                    uiFactor.Add(factor);
                }
            grown.Add(t);
            before.Add(rest);
            t.localScale = rest * factor;
            VrLog.Info("close button made larger: " + t.name);
        }

        public void Restore()
        {
            for (int i = 0; i < added.Count; i++)
                if (added[i] != null) Object.Destroy(added[i]);
            added.Clear();
            made.Clear();
            for (int i = 0; i < hovers.Count; i++)
                if (hovers[i] != null) ScaleSizes(hovers[i], 1f / hoverFactor[i]);
            for (int i = 0; i < grown.Count; i++)
                if (grown[i] != null) grown[i].localScale = before[i];
            for (int i = 0; i < uiHovers.Count; i++)
                if (uiHovers[i] != null) uiRest.SetValue(uiHovers[i], (Vector3)uiRest.GetValue(uiHovers[i]) / uiFactor[i]);
            uiHovers.Clear();
            uiFactor.Clear();
            hovers.Clear();
            hoverFactor.Clear();
            grown.Clear();
            before.Clear();
            nextScan = 0f;
        }
    }

    /// <summary>A text cross's click, handed to the window's own closer.</summary>
    public class VrClickThrough : MonoBehaviour
    {
        public DisableObjectOnClick Target;

        void OnMouseUpAsButton()
        {
            if (Target != null && Target.isActiveAndEnabled) Target.OnClickReleased();
        }
    }
}
