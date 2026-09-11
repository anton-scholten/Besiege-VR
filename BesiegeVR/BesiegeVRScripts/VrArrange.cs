using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace BesiegeVR
{
    /// <summary>
    /// Arrange mode: the game stops taking clicks, and dragging a menu with the mouse
    /// moves its floating quad in the headset. Alt+P flips the menu under the mouse
    /// between pinned in space and pinned to the view; Alt+O puts every menu back.
    ///
    /// The helper owns where menus are; this only reports what the mouse did, as
    /// events carried on the next pose request (docs/PROTOCOL.md).
    ///
    /// Shielding follows the overlay note: Besiege's mesh interface answers legacy
    /// OnMouse messages, which only a camera's eventMask stops; uGUI and the build
    /// tools are stopped by a transparent canvas over everything, because the game
    /// asks EventSystem.IsPointerOverGameObject before placing a block. (Disabling the
    /// EventSystem instead nulls EventSystem.current, and AddPiece.CheckHudOcclusion
    /// throws on it every frame.) All of it is put back on exit.
    /// </summary>
    public class VrArrange
    {
        class CameraMask
        {
            public Camera Camera;
            public int Mask;
        }

        public bool Active { get { return active; } }

        bool active;
        readonly Dictionary<int, CameraMask> masks = new Dictionary<int, CameraMask>();
        readonly List<CameraMask> maskList = new List<CameraMask>();
        GameObject shield;

        string dragging;
        Vector3 lastMouse;
        string dragName;
        int dragX, dragY;
        string toggleName;
        bool reset;

        public void SetActive(bool on)
        {
            if (on == active) return;
            active = on;
            if (on)
            {
                StatMaster.SetInMenu(true);
                EnsureShield();
                shield.SetActive(true);
                VrLog.Info("arrange mode: drag menus, Alt+P pins to space/view, Alt+O resets, Alt+A to finish");
                return;
            }
            StatMaster.SetInMenu(false);
            foreach (CameraMask m in maskList)
                if (m.Camera != null && m.Camera.eventMask == 0) m.Camera.eventMask = m.Mask;
            masks.Clear();
            maskList.Clear();
            if (shield != null) shield.SetActive(false);
            dragging = null;
            VrLog.Info("arrange mode off");
        }

        public void Update(List<VrPane> panes, bool pinPressed, bool resetPressed)
        {
            if (!active) return;
            Shield();

            Vector3 mouse = Input.mousePosition;
            Vector2 top = new Vector2(mouse.x, Screen.height - mouse.y);
            if (Input.GetMouseButtonDown(0))
            {
                dragging = PaneAt(panes, top);
                lastMouse = mouse;
            }
            if (dragging != null && Input.GetMouseButton(0))
            {
                int dx = (int)(mouse.x - lastMouse.x);
                int dy = (int)(lastMouse.y - mouse.y);   // window rows grow downwards
                if (dx != 0 || dy != 0)
                {
                    if (dragName != dragging)
                    {
                        dragName = dragging;
                        dragX = dragY = 0;
                    }
                    dragX += dx;
                    dragY += dy;
                    lastMouse = new Vector3(lastMouse.x + dx, lastMouse.y - dy, 0f);
                }
            }
            if (!Input.GetMouseButton(0)) dragging = null;

            if (pinPressed)
            {
                string pane = PaneAt(panes, top);
                if (pane != null) toggleName = pane;
            }
            if (resetPressed) reset = true;
        }

        /// <summary>The arrange state and whatever happened since the last request, once.</summary>
        public string TakeQuery()
        {
            if (!active) return "";
            string q = "&a=1";
            if (dragName != null && (dragX != 0 || dragY != 0)) q += "&d=" + dragName + "," + dragX + "," + dragY;
            if (toggleName != null) q += "&t=" + toggleName;
            if (reset) q += "&z=1";
            dragName = null;
            dragX = dragY = 0;
            toggleName = null;
            reset = false;
            return q;
        }

        // The smallest menu under the mouse: Besiege keeps full-screen overlays "shown" but
        // invisible (ZONE COMPLETE), and the topmost menu would always be one of those.
        static string PaneAt(List<VrPane> panes, Vector2 point)
        {
            VrPane best = null;
            foreach (VrPane p in panes)
            {
                if (!p.Rect.Contains(point)) continue;
                if (best == null || p.Rect.width * p.Rect.height < best.Rect.width * best.Rect.height) best = p;
            }
            return best != null ? best.Name : null;
        }

        void Shield()
        {
            foreach (Camera c in Camera.allCameras)
            {
                int id = c.GetInstanceID();
                if (!masks.ContainsKey(id))
                {
                    CameraMask m = new CameraMask();
                    m.Camera = c;
                    m.Mask = c.eventMask;
                    masks[id] = m;
                    maskList.Add(m);
                }
                c.eventMask = 0;
            }
        }

        /// <summary>An invisible, raycast-catching image over the whole screen, just under Dropdown's 30000.</summary>
        void EnsureShield()
        {
            if (shield != null) return;
            shield = new GameObject("BesiegeVR Arrange Shield");
            Object.DontDestroyOnLoad(shield);
            Canvas canvas = shield.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 29000;
            shield.AddComponent<GraphicRaycaster>();

            GameObject cover = new GameObject("Cover");
            cover.transform.SetParent(shield.transform, false);
            Image image = cover.AddComponent<Image>();
            image.color = new Color(0f, 0f, 0f, 0f);
            image.raycastTarget = true;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
