using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Where each part of the VR frame sits in the game window, which the helper
    /// captures. Top-left origin, window pixels:
    ///
    ///   +-----------+-----------+
    ///   | left eye  | right eye |
    ///   +-----------+-----------+
    ///   | stamp (pose id bits)
    ///   +---------------+
    ///   | UI panel      |   the game's flat view and interface, shown as a
    ///   +---------------+   floating screen in the headset
    /// </summary>
    public class VrLayout
    {
        public const int Cell = 8;

        public int Width;
        public int Height;
        public Rect LeftEye;
        public Rect RightEye;
        public Rect Stamp;
        public Rect Panel;

        public void Compute(int width, int height, float eyeAspect, float panelFraction, float eyeScale)
        {
            Width = width;
            Height = height;
            int panelW = Mathf.RoundToInt(width * Mathf.Clamp(panelFraction, 0.15f, 0.5f));
            int panelH = panelW * 9 / 16;
            int box = Mathf.Min(width / 2, height - panelH - Cell);
            box = Mathf.Max(64, Mathf.RoundToInt(box * Mathf.Clamp(eyeScale, 0.25f, 1f)));

            int ew = box;
            int eh = box;
            if (eyeAspect >= 1f) eh = Mathf.RoundToInt(box / eyeAspect);
            else ew = Mathf.RoundToInt(box * eyeAspect);

            LeftEye = new Rect(0, 0, ew, eh);
            RightEye = new Rect(ew, 0, ew, eh);
            Stamp = new Rect(0, eh, VrStamp.Bits * Cell, Cell);
            Panel = new Rect(0, eh + Cell, panelW, panelH);
        }

        /// <summary>The panel as a camera viewport: normalised, bottom-left origin.</summary>
        public Rect PanelViewport()
        {
            return new Rect(Panel.x / Width, (Height - Panel.y - Panel.height) / Height,
                            Panel.width / Width, Panel.height / Height);
        }

        /// <summary>The layout, and each menu as Name,x,y,w,h,viewPinned (docs/PROTOCOL.md).</summary>
        public string Query(List<VrPane> panes)
        {
            StringBuilder sb = new StringBuilder(256);
            sb.Append("/frame?v=1&w=").Append(Width).Append("&h=").Append(Height)
              .Append("&l=").Append(R(LeftEye)).Append("&r=").Append(R(RightEye)).Append("&p=").Append(R(Panel))
              .Append("&s=").Append((int)Stamp.x).Append(',').Append((int)Stamp.y).Append(',')
              .Append(Cell).Append(',').Append(VrStamp.Bits);
            if (panes.Count > 0)
            {
                sb.Append("&n=");
                for (int i = 0; i < panes.Count; i++)
                {
                    if (i > 0) sb.Append(';');
                    sb.Append(panes[i].Name).Append(',').Append(R(panes[i].Rect)).Append(',').Append(panes[i].ViewPinned ? '1' : '0');
                }
            }
            return sb.ToString();
        }

        static string R(Rect r)
        {
            return (int)r.x + "," + (int)r.y + "," + (int)r.width + "," + (int)r.height;
        }
    }

    /// <summary>
    /// A row of black/white cells telling the helper which pose a frame was rendered
    /// with, so it submits that pose and the runtime's reprojection covers the lag.
    /// 64 bits, least significant first: 0xB2 start, 32-bit pose id, 16-bit check, 0x4D end.
    /// </summary>
    public class VrStamp
    {
        public const int Bits = 64;

        Texture2D texture;
        readonly Color32[] pixels = new Color32[Bits];

        public static uint Check(uint id)
        {
            return (id ^ (id >> 16) ^ 0x5A5Au) & 0xFFFFu;
        }

        public static ulong Encode(uint id)
        {
            return 0xB2UL | ((ulong)id << 8) | ((ulong)Check(id) << 40) | (0x4DUL << 56);
        }

        /// <summary>Draws into the active pixel matrix; call between GL.PushMatrix/PopMatrix.</summary>
        public void Draw(Rect rect, uint id)
        {
            if (texture == null)
            {
                texture = new Texture2D(Bits, 1, TextureFormat.RGB24, false);
                texture.filterMode = FilterMode.Point;
                texture.wrapMode = TextureWrapMode.Clamp;
            }
            ulong code = Encode(id);
            for (int i = 0; i < Bits; i++)
            {
                byte v = ((code >> i) & 1UL) != 0 ? (byte)255 : (byte)0;
                pixels[i] = new Color32(v, v, v, 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false);
            Graphics.DrawTexture(rect, texture);
        }

        public void Destroy()
        {
            if (texture != null) Object.Destroy(texture);
            texture = null;
        }
    }
}
