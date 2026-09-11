using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Packs the menus into the window space the eyes leave free, one tile each, as large
    /// as fits -- full size when there is room, all shrunk by one factor when not. The
    /// helper crops each tile; the bigger it is, the sharper its text in the headset.
    ///
    /// MaxRects: the free space is kept as possibly overlapping rectangles -- to begin with
    /// the full-height column beside the eyes and the full-width strip below them -- so a tall
    /// window can take the column while wide bars still get the whole width underneath it.
    /// Tallest first, each into the free rectangle it fits most snugly, and every free
    /// rectangle it touches split around it.
    /// </summary>
    public static class VrAtlas
    {
        const float Gap = 4f;

        static readonly List<VrPane> order = new List<VrPane>();
        static readonly List<Rect> free = new List<Rect>();
        static Rect column, strip;

        public static float Scale { get; private set; }

        public static void Pack(List<VrPane> panes, VrLayout layout)
        {
            order.Clear();
            foreach (VrPane p in panes)
            {
                p.Atlas = new Rect();
                order.Add(p);
            }
            order.Sort(TallerFirst);
            column = layout.FreeColumn;
            strip = layout.FreeStrip;

            float scale = 1f;
            if (!Place(1f, false))
            {
                float lo = 0.05f, hi = 1f;
                for (int i = 0; i < 12; i++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (Place(mid, false)) lo = mid;
                    else hi = mid;
                }
                scale = lo;
            }
            Place(scale, true);
            Scale = scale;
        }

        static int TallerFirst(VrPane a, VrPane b)
        {
            int c = b.Rect.height.CompareTo(a.Rect.height);
            return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
        }

        static bool Place(float scale, bool assign)
        {
            free.Clear();
            if (column.width > 0f && column.height > 0f) free.Add(column);
            if (strip.width > 0f && strip.height > 0f) free.Add(strip);
            bool all = true;
            foreach (VrPane p in order)
            {
                float w = Mathf.Ceil(p.Rect.width * scale) + Gap, h = Mathf.Ceil(p.Rect.height * scale) + Gap;
                int best = -1;
                float bestShort = float.MaxValue, bestLong = float.MaxValue;
                for (int i = 0; i < free.Count; i++)
                {
                    Rect f = free[i];
                    if (w > f.width || h > f.height) continue;
                    float shortSide = Mathf.Min(f.width - w, f.height - h);
                    float longSide = Mathf.Max(f.width - w, f.height - h);
                    if (shortSide < bestShort || (shortSide == bestShort && longSide < bestLong))
                    {
                        best = i;
                        bestShort = shortSide;
                        bestLong = longSide;
                    }
                }
                if (best < 0)
                {
                    all = false;
                    continue;
                }
                Rect used = new Rect(free[best].x, free[best].y, w, h);
                if (assign) p.Atlas = new Rect(used.x, used.y, w - Gap, h - Gap);
                Split(used);
            }
            return all;
        }

        static void Split(Rect used)
        {
            for (int i = free.Count - 1; i >= 0; i--)
            {
                Rect f = free[i];
                if (!f.Overlaps(used)) continue;
                free.RemoveAt(i);
                if (used.xMin > f.xMin) free.Add(new Rect(f.xMin, f.yMin, used.xMin - f.xMin, f.height));
                if (used.xMax < f.xMax) free.Add(new Rect(used.xMax, f.yMin, f.xMax - used.xMax, f.height));
                if (used.yMin > f.yMin) free.Add(new Rect(f.xMin, f.yMin, f.width, used.yMin - f.yMin));
                if (used.yMax < f.yMax) free.Add(new Rect(f.xMin, used.yMax, f.width, f.yMax - used.yMax));
            }
            for (int i = free.Count - 1; i >= 0; i--)
            {
                for (int j = 0; j < free.Count; j++)
                {
                    if (i == j || !Inside(free[i], free[j])) continue;
                    free.RemoveAt(i);
                    break;
                }
            }
        }

        static bool Inside(Rect inner, Rect outer)
        {
            return inner.xMin >= outer.xMin && inner.yMin >= outer.yMin && inner.xMax <= outer.xMax && inner.yMax <= outer.yMax;
        }
    }
}
