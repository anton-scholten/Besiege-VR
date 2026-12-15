using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The eyes' size, and where the menus sit in the game window, which the plugin reads
    /// back. The eyes are textures of their own, handed over apart (VrNative.EyesDrawn), at
    /// the headset's recommended size whatever the window's; LeftEye and RightEye are their
    /// sizes, side by side as the plugin names them. The whole window is free for the menu
    /// tiles, which VrAtlas packs into it. The game's own interface
    /// still renders to the whole window underneath (legacy mouse events need that) and is
    /// painted over; the mouse works in its full-size coordinates.
    /// </summary>
    public class VrLayout
    {
        public const int Gap = 4;
        public const int PointerSize = 128;

        public int Width;
        public int Height;
        public Rect LeftEye;
        public Rect RightEye;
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
            // Not limited by the window any more: when the eyes had to fit beside the menus in a
            // 4K window, they came out at half the G2's resolution and the world looked pixelated.
            int box = recommended > 0 ? recommended : 1440;
            box = Mathf.Clamp(Mathf.RoundToInt(box * Mathf.Clamp(eyeScale, 0.25f, 1f)), 64, 4096);

            int ew = box;
            int eh = box;
            if (eyeAspect >= 1f) eh = Mathf.RoundToInt(box / eyeAspect);
            else ew = Mathf.RoundToInt(box * eyeAspect);

            LeftEye = new Rect(0, 0, ew, eh);
            RightEye = new Rect(ew, 0, ew, eh);
            FreeColumn = new Rect(0, 0, width, height);
            FreeStrip = new Rect();
        }

        public void PlacePointer(List<VrPane> panes)
        {
            // Kept while no menu covers it, rather than chosen afresh every frame: in the key mapper
            // it flipped between two cells every few frames (a `3D` HUD part measured through the
            // pointer's own camera covered it: VrPanes.CameraFor), and each flip left the mouse for
            // a frame outside the picking camera's new viewport. The block under the ray lost its
            // hover, and a held trigger on it looked like selecting and letting go over and over.
            if (Pointer.width > 0f && Pointer.xMax <= Width && Pointer.yMax <= Height && !Covered(Pointer, panes)) return;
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
            sb.Append("/frame?v=3&w=").Append(Width).Append("&h=").Append(Height)
              .Append("&l=").Append(R(LeftEye)).Append("&r=").Append(R(RightEye)).Append("&p=").Append(R(capture))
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
                int flags = (p.SoftKey ? 1 : 0) | (p.EyeOnly == 1 ? 2 : p.EyeOnly == 2 ? 4 : 0) | (p.Linear ? 8 : 0) | (p.Solid ? 16 : 0) | (p.Big ? 32 : 0);
                bool anchored = keyed && p.Anchor.x >= 0f && p.Anchor.y >= 0f;
                if (keyed && (flags != 0 || anchored)) sb.Append(',').Append(flags);
                if (anchored) sb.Append(',').Append((int)p.Anchor.x).Append(',').Append((int)p.Anchor.y);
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
}
