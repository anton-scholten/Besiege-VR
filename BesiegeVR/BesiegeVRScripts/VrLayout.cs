using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Where each part of the VR frame sits in the game window, which the helper captures.
    /// Top-left origin, window pixels:
    ///
    ///   +-----------+-----------+-------+
    ///   | left eye  | right eye |       |   FreeColumn: full height
    ///   +-----------+-----------+       |
    ///   | stamp                         |
    ///   +-------------------------------+
    ///   |                               |   FreeStrip: full width (overlaps the column)
    ///   +-------------------------------+
    ///
    /// Menu tiles are packed into that free space by VrAtlas. The game's own interface
    /// still renders to the whole window underneath (legacy mouse events need that) and is
    /// painted over; the mouse works in its full-size coordinates.
    /// </summary>
    public class VrLayout
    {
        public const int Cell = 8;
        public const int Gap = 4;
        public const int PointerSize = 128;

        public int Width;
        public int Height;
        public Rect LeftEye;
        public Rect RightEye;
        public Rect Stamp;
        // The space the eyes leave, as two overlapping rectangles for VrAtlas: the full-height
        // column to their right and the full-width strip below them.
        public Rect FreeColumn;
        public Rect FreeStrip;

        /// <summary>
        /// Where the world pointer's cameras sit (VrPointer): a square of the full-size interface
        /// that no menu covers, nearest the centre. The mouse goes to its centre.
        /// </summary>
        public Rect Pointer;

        /// <param name="recommended">The runtime's recommended eye height or width, whichever is larger,
        /// times the supersample setting; 0 if unknown. No point rendering (and capturing) more.</param>
        public void Compute(int width, int height, float eyeAspect, float uiReserve, float eyeScale, int recommended)
        {
            Width = width;
            Height = height;
            int reserve = Mathf.RoundToInt(height * Mathf.Clamp(uiReserve, 0.1f, 0.6f));
            int box = Mathf.Min(width / 2, height - reserve - Cell - Gap);
            if (recommended > 0) box = Mathf.Min(box, recommended);
            box = Mathf.Max(64, Mathf.RoundToInt(box * Mathf.Clamp(eyeScale, 0.25f, 1f)));

            int ew = box;
            int eh = box;
            if (eyeAspect >= 1f) eh = Mathf.RoundToInt(box / eyeAspect);
            else ew = Mathf.RoundToInt(box * eyeAspect);

            LeftEye = new Rect(0, 0, ew, eh);
            RightEye = new Rect(ew, 0, ew, eh);
            Stamp = new Rect(0, eh, VrStamp.Bits * Cell, Cell);
            float below = eh + Cell + Gap;
            FreeColumn = new Rect(2 * ew + Gap, 0, Mathf.Max(0, width - 2 * ew - Gap), height);
            FreeStrip = new Rect(0, below, width, height - below);
        }

        public void PlacePointer(List<VrPane> panes)
        {
            Vector2 centre = new Vector2(Width * 0.5f, Height * 0.5f);
            Rect best = new Rect(centre.x - PointerSize * 0.5f, centre.y - PointerSize * 0.5f, PointerSize, PointerSize);
            float bestDistance = float.MaxValue;
            for (int gy = 0; gy < 9; gy++)
            {
                for (int gx = 0; gx < 16; gx++)
                {
                    Rect r = new Rect((gx + 0.5f) * Width / 16f - PointerSize * 0.5f,
                                      (gy + 0.5f) * Height / 9f - PointerSize * 0.5f, PointerSize, PointerSize);
                    if (Covered(r, panes)) continue;
                    float d = (r.center - centre).sqrMagnitude;
                    if (d < bestDistance)
                    {
                        best = r;
                        bestDistance = d;
                    }
                }
            }
            Pointer = new Rect(Mathf.Round(best.x), Mathf.Round(best.y), PointerSize, PointerSize);
        }

        static bool Covered(Rect r, List<VrPane> panes)
        {
            Rect margin = new Rect(r.x - 24f, r.y - 24f, r.width + 48f, r.height + 48f);
            foreach (VrPane p in panes)
                if (p.Name != "GameView" && p.Rect.Overlaps(margin)) return true;
            return false;
        }

        /// <summary>The pointer's square as a camera viewport: normalised, bottom-left origin.</summary>
        public Rect PointerViewport()
        {
            return new Rect(Pointer.x / Width, (Height - Pointer.y - Pointer.height) / Height,
                            Pointer.width / Width, Pointer.height / Height);
        }

        /// <summary>
        /// The layout, and each packed menu as Name,x,y,w,h,v,ax,ay,aw,ah: its full-size
        /// rectangle (for input), its default pin, and its tile (for capture). docs/PROTOCOL.md.
        /// </summary>
        public string Query(List<VrPane> panes)
        {
            Rect capture = new Rect();
            bool any = false;
            foreach (VrPane p in panes)
            {
                if (p.Atlas.width <= 0f) continue;
                capture = any ? Union(capture, p.Atlas) : p.Atlas;
                any = true;
            }

            StringBuilder sb = new StringBuilder(384);
            sb.Append("/frame?v=2&w=").Append(Width).Append("&h=").Append(Height)
              .Append("&l=").Append(R(LeftEye)).Append("&r=").Append(R(RightEye)).Append("&p=").Append(R(capture))
              .Append("&s=").Append((int)Stamp.x).Append(',').Append((int)Stamp.y).Append(',')
              .Append(Cell).Append(',').Append(VrStamp.Bits)
              .Append("&m=").Append((int)Pointer.center.x).Append(',').Append((int)Pointer.center.y);
            bool first = true;
            foreach (VrPane p in panes)
            {
                if (p.Atlas.width <= 0f) continue;
                sb.Append(first ? "&n=" : ";");
                first = false;
                sb.Append(p.Name).Append(',').Append(R(p.Rect)).Append(',').Append(p.ViewPinned ? '1' : '0')
                  .Append(',').Append(R(p.Atlas));
                bool keyed = p.Lift > 0 || p.SeeThrough;
                if (p.Group.Length > 0 || keyed) sb.Append(',').Append(p.Group).Append(',').Append(p.Order);
                if (keyed) sb.Append(',').Append(p.Lift).Append(',').Append(p.Parent);
            }
            return sb.ToString();
        }

        static Rect Union(Rect a, Rect b)
        {
            float xMin = Mathf.Min(a.xMin, b.xMin), yMin = Mathf.Min(a.yMin, b.yMin);
            return new Rect(xMin, yMin, Mathf.Max(a.xMax, b.xMax) - xMin, Mathf.Max(a.yMax, b.yMax) - yMin);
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
