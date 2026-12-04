using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Packs the menus into the window space the eyes leave free, one tile each, as large
    /// as fits -- full size when there is room, all shrunk by one factor when not. The
    /// plugin crops each tile; the bigger it is, the sharper its text in the headset.
    ///
    /// MaxRects: the free space is kept as possibly overlapping rectangles -- to begin with
    /// the full-height column beside the eyes and the full-width strip below them -- so a tall
    /// window can take the column while wide bars still get the whole width underneath it.
    /// Tallest first, each into the free rectangle it fits most snugly, and every free
    /// rectangle it touches split around it.
    ///
    /// Sticky: menus change size all the time (a list grows, a popup rises over the block bar),
    /// and packing afresh every frame moved them between the column and the strip from one frame
    /// to the next. Each repack moves menus about in the window and can resize their textures
    /// in the headset. So a menu keeps last frame's tile while it still fits there, tiles grow in steps,
    /// and the shrink factor only changes when the menus no longer fit or clearly could be larger.
    /// </summary>
    public static class VrAtlas
    {
        const float Gap = 4f;
        const float Step = 64f;        // tiles grow in these steps, so small size changes keep them
        const float SmallStep = 16f;   // ... in finer ones when the tile is small (buttons): 64 would waste most of it
        const float SmallTile = 128f;
        const float Grow = 1.15f;      // try a larger shrink factor only if this much larger fits

        static readonly Dictionary<string, Rect> kept = new Dictionary<string, Rect>();     // last tiles
        static readonly Dictionary<string, Rect> placed = new Dictionary<string, Rect>();   // this pass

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

            // Keep the last factor while it works and a clearly larger one does not.
            float last = Scale > 0f ? Scale : 1f;
            float scale;
            if (Place(last, false))
                scale = last < 1f && Place(Mathf.Min(1f, last * Grow), false) ? Mathf.Min(1f, last * Grow) : last;
            else if (Place(1f, false))
                scale = 1f;
            else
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
            if (Mathf.Abs(scale - last) > 1e-4f) kept.Clear();   // a new factor: every tile changes size anyway
            Place(scale, true);
            Scale = scale;
            kept.Clear();
            foreach (VrPane p in order)
            {
                Rect r;
                if (placed.TryGetValue(p.Name, out r)) kept[p.Name] = r;
            }
        }

        static int TallerFirst(VrPane a, VrPane b)
        {
            int c = b.Rect.height.CompareTo(a.Rect.height);
            return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
        }

        static float Stepped(float v)
        {
            float step = v < SmallTile ? SmallStep : Step;
            return Mathf.Ceil(v / step) * step;
        }

        static bool Place(float scale, bool assign)
        {
            free.Clear();
            placed.Clear();
            if (column.width > 0f && column.height > 0f) free.Add(column);
            if (strip.width > 0f && strip.height > 0f) free.Add(strip);
            bool all = true;

            // Menus that still fit their last tile stay in it.
            foreach (VrPane p in order)
            {
                Rect last;
                if (!kept.TryGetValue(p.Name, out last)) continue;
                float cw = Mathf.Ceil(p.Rect.width * scale), ch = Mathf.Ceil(p.Rect.height * scale);
                if (cw + Gap > last.width || ch + Gap > last.height || !InsideAnyFree(last)) continue;
                placed[p.Name] = last;
                if (assign) p.Atlas = new Rect(last.x, last.y, cw, ch);
                Split(last);
            }

            foreach (VrPane p in order)
            {
                if (placed.ContainsKey(p.Name)) continue;
                float cw = Mathf.Ceil(p.Rect.width * scale), ch = Mathf.Ceil(p.Rect.height * scale);
                float w = Stepped(cw + Gap), h = Stepped(ch + Gap);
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
                    // A stepped tile can miss where the exact size fits: try that before giving up.
                    w = cw + Gap;
                    h = ch + Gap;
                    for (int i = 0; i < free.Count && best < 0; i++)
                        if (w <= free[i].width && h <= free[i].height) best = i;
                    if (best < 0)
                    {
                        all = false;
                        continue;
                    }
                }
                Rect used = new Rect(free[best].x, free[best].y, w, h);
                placed[p.Name] = used;
                if (assign) p.Atlas = new Rect(used.x, used.y, cw, ch);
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

        static bool InsideAnyFree(Rect r)
        {
            foreach (Rect f in free)
                if (Inside(r, f)) return true;
            return false;
        }

        static bool Inside(Rect inner, Rect outer)
        {
            return inner.xMin >= outer.xMin && inner.yMin >= outer.yMin && inner.xMax <= outer.xMax && inner.yMax <= outer.yMax;
        }
    }
}
