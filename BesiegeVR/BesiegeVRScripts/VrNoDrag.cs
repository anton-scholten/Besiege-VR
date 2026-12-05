using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Besiege's own window dragging (the level editor's header, uGUI windows' title bars) is
    /// switched off while VR runs: in the headset menus are carried by their handles, and a
    /// window dragged in the game moved its picture inside its own panel and out of its crop.
    /// The drag behaviours are disabled, never removed, and enabled again when VR stops.
    /// `ClickBehaviour.OnCursorOver` returns at once on a disabled behaviour; uGUI sends no
    /// drag events to one.
    /// </summary>
    public class VrNoDrag
    {
        readonly List<Behaviour> disabled = new List<Behaviour>();
        float nextScan;   // 0: search on the next update
        int scanScene = -1;

        /// <summary>Twice a second: windows open and scenes load while VR runs.</summary>
        /// <param name="menusChanged">A window opened or closed since last frame. Only then, and
        /// in a new scene, is the scene searched: its FindObjectsOfType took up to 30 ms on the
        /// islands, and every half second they made a hitch.</param>
        public void Update(bool menusChanged)
        {
            if (!menusChanged && Application.loadedLevel == scanScene && nextScan > 0f) return;
            scanScene = Application.loadedLevel;
            nextScan = 1f;
            disabled.RemoveAll(IsGone);
            // UIDragExt is a UIDrag. Only active objects are found.
            Off(Object.FindObjectsOfType<UIDrag>());
            Off(Object.FindObjectsOfType<DragWindow>());
            Off(Object.FindObjectsOfType<DragableUI>());
            Off(Object.FindObjectsOfType<DragableUIAlternative>());
            Off(Object.FindObjectsOfType<PanelDragBehavior>());
            // Anything else under the HUD's windows whose type says it drags.
            GameObject hud = GameObject.Find("HUD");
            if (hud == null) return;
            foreach (Transform menu in hud.transform)
            {
                if (!menu.gameObject.activeInHierarchy || !VrPanes.IsWindow(menu.name)) continue;
                menu.GetComponentsInChildren<MonoBehaviour>(false, found);
                foreach (MonoBehaviour b in found)
                {
                    if (b == null || !b.enabled) continue;
                    string full = b.GetType().ToString();
                    if (full.IndexOf("drag", System.StringComparison.OrdinalIgnoreCase) >= 0) Off(new Behaviour[] { b });
                }
                if (listed.Add(menu.name)) ListClickables(menu);
            }
        }

        readonly List<MonoBehaviour> found = new List<MonoBehaviour>();
        readonly HashSet<string> listed = new HashSet<string>();

        // Once per window: every behaviour on a part with a collider, to find what else could
        // move the window when its header is dragged.
        void ListClickables(Transform menu)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (Collider c in menu.GetComponentsInChildren<Collider>(false))
            {
                string path = c.name;
                for (Transform t = c.transform.parent; t != null && t != menu; t = t.parent) path = t.name + "/" + path;
                sb.Append(" | ").Append(path).Append(":");
                foreach (MonoBehaviour b in c.GetComponents<MonoBehaviour>())
                    if (b != null) sb.Append(" ").Append(b.GetType().ToString()).Append(b.enabled ? "" : "(off)");
            }
            VrLog.Info("window " + menu.name + " clickables:" + sb.ToString());
        }

        void Off(Behaviour[] list)
        {
            foreach (Behaviour b in list)
            {
                if (b == null || !b.enabled) continue;
                b.enabled = false;
                disabled.Add(b);
                VrLog.Info("Besiege's own dragging off: " + b.GetType().ToString() + " on " + b.name);
            }
        }

        public void Restore()
        {
            foreach (Behaviour b in disabled)
                if (b != null) b.enabled = true;
            disabled.Clear();
        }

        static bool IsGone(Behaviour b)
        {
            return b == null;
        }
    }
}
