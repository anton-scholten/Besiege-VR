using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Packs the menus into the window space the eyes leave free, one tile each, as large
    /// as fits -- full size when there is room, the largest shrunk first when not (down to a
    /// common size, `cap`), so a big popup does not blur the small menus. The plugin crops
    /// each tile; the bigger it is, the sharper its text in the headset.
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

        static Dictionary<string, Rect> kept = new Dictionary<string, Rect>();     // last tiles
        static Dictionary<string, Rect> spare = new Dictionary<string, Rect>();    // kept, while a fresh pack is tried
        static readonly Dictionary<string, Rect> placed = new Dictionary<string, Rect>();   // this pass

        static readonly List<VrPane> order = new List<VrPane>();
        static readonly List<Rect> free = new List<Rect>();
        static Rect column, strip;

        /// <summary>The smallest share of full size any menu got in the last pack (logs).</summary>
        public static float Scale { get; private set; }

        // Menus are shrunk only down to this side (square root of the area), the larger ones
        // first: one factor for all, the skin picker opening blurred every menu in the headset.
        static float cap = NoCap;
        const float NoCap = float.MaxValue;

        // The VR keyboard over an important window is packed at this share of its size, the largest of
        // KeyboardScales that leaves the window whole: shrunk with it to one cap, the options window
        // came out at 0.6 and blurred. Its keys are large; it reads well at half.
        static float keyboardScale = 1f;
        static readonly float[] KeyboardScales = { 1f, 0.75f, 0.6f, 0.5f, 0.4f, 0.3f };

        static float PaneScale(VrPane p, float side)
        {
            float k = VrKeyboard.IsPane(p.Name) || p.Lift > 0 && VrKeyboard.IsPane(p.Parent) ? keyboardScale : 1f;
            if (side >= NoCap) return k;
            float own = Mathf.Sqrt(Mathf.Max(1f, p.Rect.width * p.Rect.height));
            return Mathf.Min(k, side / own);
        }

        public static void Pack(List<VrPane> panes, VrLayout layout)
        {
            order.Clear();
            // While an important window is open the plugin shows nothing else, so nothing else is
            // packed: beside four or five other menus it was shrunk and blurred, and with no room
            // left beside the kept tiles it did not show until another menu moved.
            bool modal = false;
            foreach (VrPane p in panes) modal = modal || (p.Lift == 0 && ModalPane(p.Name));
            foreach (VrPane p in panes)
            {
                p.Atlas = new Rect();
                // The controllers' bindings stay beside them while a modal window is open, and the VR
                // keyboard (and its raised key) stays to type into it.
                if (modal && !ModalPane(p.Name) && !(p.Lift > 0 && (ModalPane(p.Parent) || VrKeyboard.IsPane(p.Parent))) &&
                    !VrKeyboard.IsPane(p.Name) && p.Name.IndexOf(VrBindings.Prefix, System.StringComparison.Ordinal) < 0) continue;
                order.Add(p);
            }
            order.Sort(TallerFirst);
            column = layout.FreeColumn;
            strip = layout.FreeStrip;
            keyboardScale = 1f;
            bool keyboard = false;
            foreach (VrPane p in order) keyboard = keyboard || VrKeyboard.IsPane(p.Name);
            if (modal && keyboard)
                foreach (float k in KeyboardScales)
                {
                    keyboardScale = k;
                    if (PlaceAfresh(NoCap)) break;
                }

            // Keep the last cap while it works and neither none nor a clearly larger one does.
            float last = cap, next;
            if (Place(last, false))
            {
                if (last >= NoCap) next = last;
                else if (PlaceAfresh(NoCap)) next = NoCap;
                else if (PlaceAfresh(last * Grow)) next = last * Grow;
                else next = last;
            }
            else if (PlaceAfresh(NoCap))
                next = NoCap;
            else
            {
                float lo = 8f, hi = 0f;
                foreach (VrPane p in order) hi = Mathf.Max(hi, Mathf.Sqrt(p.Rect.width * p.Rect.height));
                for (int i = 0; i < 14; i++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (Place(mid, false)) lo = mid;
                    else hi = mid;
                }
                next = lo;
            }
            if (next != last) kept.Clear();   // a new cap: the large tiles change size anyway
            Place(next, true);
            cap = next;
            Scale = 1f;
            foreach (VrPane p in order) Scale = Mathf.Min(Scale, PaneScale(p, cap));
            kept.Clear();
            foreach (VrPane p in order)
            {
                Rect r;
                if (placed.TryGetValue(p.Name, out r)) kept[p.Name] = r;
            }
        }

        // A larger size that does not fit around last frame's tiles may fit packed afresh: an important
        // window opening found the bindings panels' tiles where it needed room, and stayed shrunk to 0.8
        // (blurred) for as long as it was open. Packed afresh, the kept tiles are dropped.
        static bool PlaceAfresh(float side)
        {
            if (Place(side, false)) return true;
            if (kept.Count == 0) return false;
            Dictionary<string, Rect> t = spare;
            spare = kept;
            kept = t;
            kept.Clear();
            if (Place(side, false)) return true;
            t = kept;
            kept = spare;
            spare = t;
            return false;
        }

        /// <summary>The plugin's modalWindow(), by pane name.</summary>
        public static bool ModalPane(string name)
        {
            return name == "RETURN_TO_MENU" || name == "OptionsMenu" || name == "Title_OptionsMenu" || name == "DestroyConfirm" ||
                   name == "BesiegeVRLink_Notice" || name == "FileBrowserView" || name == "CLEAR_LEVEL_WARNING" ||
                   name == "JournalCanvas_Achievement_UI_List" || name == "Canvas_Achievement_UI_List" || name == "Mod_List" ||
                   name == "LEVEL_SETTINGS" || name == "SKIN_PACK_WINDOW" || name == "Title_TB_Announce_Window" ||
                   name == "Canvas_MultiverseMenu" || name == "Canvas_Mod_Mismatch_Screen" || name == "Multiverse_Notice" ||
                   name == "Canvas_ServerManagementMenu";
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

        static bool Place(float side, bool assign)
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
                float scale = PaneScale(p, side);
                float cw = Mathf.Ceil(p.Rect.width * scale), ch = Mathf.Ceil(p.Rect.height * scale);
                if (cw + Gap > last.width || ch + Gap > last.height || !InsideAnyFree(last)) continue;
                placed[p.Name] = last;
                if (assign) p.Atlas = new Rect(last.x, last.y, cw, ch);
                Split(last);
            }

            foreach (VrPane p in order)
            {
                if (placed.ContainsKey(p.Name)) continue;
                float scale = PaneScale(p, side);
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
