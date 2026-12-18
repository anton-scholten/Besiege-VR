using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// The controller inputs' small pictures for the bindings panels (VrBindings): white outlines
    /// on clear, drawn once from signed distances, 128 pixels square. Kinds are the plugin's
    /// (common.h, kBound*); the letter inside (A, B, X, Y, L, R) is a TextMesh of VrBindings'.
    /// </summary>
    public static class VrBindingIcons
    {
        public const int Trigger = 1, Grip = 2, A = 3, B = 4, X = 5, Y = 6, Stick = 7, Pad = 8, Menu = 9,
                         System = 10, Select = 11, Other = 12, DpadUp = 13, DpadDown = 14, DpadLeft = 15,
                         DpadRight = 16, View = 17;
        const int Size = 128;
        const int Count = 18;
        // [kind], and for a stick or pad pressed (its click) a filled middle: [Count + kind].
        static readonly Texture2D[] made = new Texture2D[2 * Count];

        /// <summary>The picture of an input; `pressed`: a stick's or pad's click.</summary>
        public static Texture2D Get(int kind, bool pressed)
        {
            if (kind <= 0 || kind >= Count) kind = Other;
            if (kind != Stick && kind != Pad) pressed = false;
            int i = pressed ? Count + kind : kind;
            if (made[i] == null) made[i] = Draw(kind, pressed);
            return made[i];
        }

        /// <summary>The letter inside, for this hand (0 left, 1 right); "" for none.</summary>
        public static string Letter(int kind, int hand)
        {
            switch (kind)
            {
                case A: return "A";
                case B: return "B";
                case X: return "X";
                case Y: return "Y";
                case Trigger:
                case Grip:
                case Stick:
                case Pad:
                case Select:
                    return hand == 0 ? "L" : "R";
                case Other: return "?";
                default: return "";
            }
        }

        /// <summary>The letter is drawn dark on a filled middle.</summary>
        public static bool DarkLetter(int kind, bool pressed)
        {
            return pressed && (kind == Stick || kind == Pad);
        }

        /// <summary>Where the letter sits, in the icon's height from its middle (the trigger's is low).</summary>
        public static float LetterDrop(int kind)
        {
            return kind == Trigger || kind == Select ? -0.1f : 0f;
        }

        /// <summary>The letter's height, a share of the icon's.</summary>
        public static float LetterSize(int kind)
        {
            switch (kind)
            {
                case Stick: return 0.4f;
                case Pad: return 0.32f;
                case Trigger:
                case Select:
                case Grip:
                    return 0.42f;
                default: return 0.5f;
            }
        }

        static Texture2D Draw(int kind, bool pressed)
        {
            Texture2D t = new Texture2D(Size, Size, TextureFormat.ARGB32, false);
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            Color32[] px = new Color32[Size * Size];
            float pixel = 2f / Size;
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    Vector2 p = new Vector2((x + 0.5f) * pixel - 1f, (y + 0.5f) * pixel - 1f);
                    float a = Alpha(kind, pressed, p, pixel);
                    px[y * Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        const float Line = 0.13f;   // outline width, of the icon's half size

        static float Alpha(int kind, bool pressed, Vector2 p, float pixel)
        {
            switch (kind)
            {
                case Trigger:
                case Select:
                    return Outline(RoundBox(p, new Vector2(0.62f, 0.9f), 0.62f, 0.16f), pixel);
                case Grip:
                    return Outline(RoundBox(p, new Vector2(0.92f, 0.6f), 0.4f, 0.16f), pixel);
                case Stick:
                    return Mathf.Max(Outline(Circle(p, 0.92f), pixel, 0.09f),
                                     pressed ? Fill(Circle(p, 0.64f), pixel) : Outline(Circle(p, 0.64f), pixel));
                case Pad:
                {
                    float a = Outline(Circle(p, 0.84f), pixel);
                    for (int i = 0; i < 4; i++)
                    {
                        Vector2 d = i == 0 ? Vector2.up : i == 1 ? Vector2.down : i == 2 ? Vector2.left : Vector2.right;
                        a = Mathf.Max(a, Fill(Segment(p, d * 0.52f, d * 0.66f) - 0.045f, pixel));
                    }
                    if (pressed) a = Mathf.Max(a, Fill(Circle(p, 0.42f), pixel));
                    return a;
                }
                case Menu:
                {
                    float a = Outline(Circle(p, 0.84f), pixel);
                    for (int i = -1; i <= 1; i++)
                        a = Mathf.Max(a, Fill(Segment(p, new Vector2(-0.38f, 0.26f * i), new Vector2(0.38f, 0.26f * i)) - 0.055f, pixel));
                    return a;
                }
                case System:
                    return Mathf.Max(Outline(Circle(p, 0.84f), pixel), Fill(Circle(p, 0.3f), pixel));
                case View:
                    return Mathf.Max(Outline(RoundBox(p - new Vector2(-0.16f, 0.16f), new Vector2(0.5f, 0.42f), 0.1f, 0.1f), pixel, 0.09f),
                                     Outline(RoundBox(p - new Vector2(0.16f, -0.16f), new Vector2(0.5f, 0.42f), 0.1f, 0.1f), pixel, 0.09f));
                case DpadUp:
                case DpadDown:
                case DpadLeft:
                case DpadRight:
                {
                    float plus = Mathf.Min(RoundBox(p, new Vector2(0.3f, 0.86f), 0.08f, 0.08f), RoundBox(p, new Vector2(0.86f, 0.3f), 0.08f, 0.08f));
                    Vector2 d = kind == DpadUp ? Vector2.up : kind == DpadDown ? Vector2.down : kind == DpadLeft ? Vector2.left : Vector2.right;
                    Vector2 c = d * 0.56f;
                    Vector2 half = d.x != 0f ? new Vector2(0.3f, 0.3f) : new Vector2(0.3f, 0.3f);
                    return Mathf.Max(Outline(plus, pixel, 0.09f), Fill(RoundBox(p - c, half, 0.06f, 0.06f), pixel));
                }
                default:   // face buttons, anything else: a ring
                    return Outline(Circle(p, 0.84f), pixel);
            }
        }

        static float Circle(Vector2 p, float r)
        {
            return p.magnitude - r;
        }

        // A box of half size `b`, its top corners rounded by `top`, its bottom ones by `bottom`.
        static float RoundBox(Vector2 p, Vector2 b, float top, float bottom)
        {
            float r = p.y > 0f ? top : bottom;
            r = Mathf.Min(r, Mathf.Min(b.x, b.y));
            Vector2 q = new Vector2(Mathf.Abs(p.x) - b.x + r, Mathf.Abs(p.y) - b.y + r);
            Vector2 outside = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f));
            return outside.magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - r;
        }

        static float Segment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            return (p - (a + ab * t)).magnitude;
        }

        static float Outline(float d, float pixel)
        {
            return Outline(d, pixel, Line);
        }

        static float Outline(float d, float pixel, float width)
        {
            return Mathf.Clamp01((width * 0.5f - Mathf.Abs(d + width * 0.5f)) / pixel + 0.5f);
        }

        static float Fill(float d, float pixel)
        {
            return Mathf.Clamp01(-d / pixel + 0.5f);
        }
    }
}
