using UnityEngine;
using UnityEngine.UI;

namespace BesiegeVR
{
    /// <summary>
    /// "Link opened in your browser": in the headset nobody sees the browser come up on the
    /// desktop. The loader turns Application.OpenURL into a call that counts the links opened
    /// (BesiegeVRLoader.Loader.UrlsOpened); when the count moves, a small window shows in front,
    /// modal like the Home menu, until OK or a few seconds pass.
    /// </summary>
    public class VrLinkNotice
    {
        /// <summary>The pane the window makes: canvas name, "_", child name (VrPanes).</summary>
        public const string Pane = "BesiegeVRLink_Notice";
        const float ShowSeconds = 5f;

        static System.Reflection.FieldInfo opened;
        static bool looked;
        int seen = -1;
        GameObject canvas, notice;
        Button ok;
        float hideAt;

        /// <summary>The window is up (VrPanes counts it a modal window).</summary>
        public static bool Showing;

        static int Opened()
        {
            if (!looked)
            {
                looked = true;
                foreach (System.Reflection.Assembly a in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    System.Type t = a.GetType("BesiegeVRLoader.Loader", false);
                    if (t == null) continue;
                    opened = t.GetField("UrlsOpened", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    break;
                }
                if (opened == null) VrLog.Info("link notice: the loader keeps no count of opened links");
            }
            return opened != null ? (int)opened.GetValue(null) : 0;
        }

        public void Update()
        {
            int now = Opened();
            if (seen < 0) seen = now;
            if (now != seen)
            {
                seen = now;
                Show();
            }
            if (Showing && (Time.unscaledTime > hideAt || notice == null)) Hide();
        }

        void Show()
        {
            if (canvas == null) Build();
            if (notice == null) return;
            notice.SetActive(true);
            Showing = true;
            hideAt = Time.unscaledTime + ShowSeconds;
            VrLog.Info("link notice shown");
        }

        void Hide()
        {
            if (notice != null) notice.SetActive(false);
            Showing = false;
        }

        void Build()
        {
            canvas = new GameObject("BesiegeVRLink");
            Canvas c = canvas.AddComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 32000;
            canvas.AddComponent<GraphicRaycaster>();
            Font font = GameFont();

            notice = new GameObject("Notice");
            notice.transform.SetParent(canvas.transform, false);
            RectTransform r = notice.AddComponent<RectTransform>();
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(1200f, 380f);
            Image card = notice.AddComponent<Image>();
            card.color = new Color(0.06f, 0.07f, 0.09f, 0.94f);

            Label(notice.transform, "Text", font, "Link opened in your browser, check your desktop!", 46,
                  new Vector2(0f, 60f), new Vector2(1120f, 160f), Color.white);

            GameObject button = new GameObject("OK");
            button.transform.SetParent(notice.transform, false);
            RectTransform br = button.AddComponent<RectTransform>();
            br.anchoredPosition = new Vector2(0f, -100f);
            br.sizeDelta = new Vector2(260f, 100f);
            Image bi = button.AddComponent<Image>();
            bi.color = new Color(0.86f, 0.16f, 0.27f, 1f);   // Besiege's red
            ok = button.AddComponent<Button>();
            ok.targetGraphic = bi;
            ok.onClick.AddListener(Hide);
            Label(button.transform, "Label", font, "OK", 48, Vector2.zero, br.sizeDelta, Color.white);
            notice.SetActive(false);
        }

        static void Label(Transform parent, string name, Font font, string text, int size, Vector2 at, Vector2 box, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform r = go.AddComponent<RectTransform>();
            r.anchoredPosition = at;
            r.sizeDelta = box;
            Text t = go.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.alignment = TextAnchor.MiddleCenter;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.color = color;
            t.text = text;
            t.raycastTarget = false;
        }

        /// <summary>The font of Besiege's own uGUI text, or Unity's built-in one.</summary>
        static Font GameFont()
        {
            foreach (Text t in Resources.FindObjectsOfTypeAll<Text>())
                if (t != null && t.font != null && t.font.name != "Arial") return t.font;
            return Resources.GetBuiltinResource<Font>("Arial.ttf");
        }

        public void Restore()
        {
            if (canvas != null) Object.Destroy(canvas);
            canvas = null;
            notice = null;
            Showing = false;
        }
    }
}
