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
        /// <summary>A stick's or pad's variants: as it is, pressed (its click: the middle filled),
        /// pushed up and down (arrows above and below), pushed sideways (arrows left and right), and
        /// pushed one way (one arrow: a machine key's cap stands for one direction).</summary>
        public const int Plain = 0, Pressed = 1, UpDown = 2, Sides = 3, Up = 4, Down = 5, Left = 6, Right = 7;
        const int Variants = 8;
        // [variant * Count + kind]
        static readonly Texture2D[] made = new Texture2D[Variants * Count];

        static int Variant(int kind, int variant)
        {
            return kind == Stick || kind == Pad ? variant : Plain;
        }

        /// <summary>The picture of an input in a variant (only sticks and pads have any).</summary>
        public static Texture2D Get(int kind, int variant)
        {
            if (kind <= 0 || kind >= Count) kind = Other;
            variant = Variant(kind, variant);
            int i = variant * Count + kind;
            if (made[i] == null) made[i] = Draw(kind, variant);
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
        public static bool DarkLetter(int kind, int variant)
        {
            return Variant(kind, variant) == Pressed;
        }

        /// <summary>Where the letter sits, in the icon's height from its middle (the trigger's is low).</summary>
        public static float LetterDrop(int kind)
        {
            return kind == Trigger || kind == Select ? -0.1f : 0f;
        }

        /// <summary>The letter's height, a share of the icon's.</summary>
        public static float LetterSize(int kind, int variant)
        {
            int v = Variant(kind, variant);
            if (v >= UpDown) return kind == Stick ? 0.4f : 0.28f;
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

        static Texture2D Draw(int kind, int variant)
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
                    float a = Alpha(kind, variant, p, pixel);
                    px[y * Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        const float Line = 0.13f;   // outline width, of the icon's half size

        static float Alpha(int kind, int variant, Vector2 p, float pixel)
        {
            bool pressed = variant == Pressed;
            bool arrows = variant >= UpDown;
            switch (kind)
            {
                case Trigger:
                case Select:
                    return Outline(TriggerShape(p), pixel);
                case Grip:
                    return Outline(RoundBox(p, new Vector2(0.92f, 0.6f), 0.4f, 0.16f), pixel);
                case Stick:
                    if (arrows)
                        return Mathf.Max(Outline(Circle(p, 0.64f), pixel), Arrows(p, variant, 0.84f, pixel));
                    return Mathf.Max(Outline(Circle(p, 0.92f), pixel, 0.09f),
                                     pressed ? Fill(Circle(p, 0.64f), pixel) : Outline(Circle(p, 0.64f), pixel));
                case Pad:
                {
                    if (arrows) return Mathf.Max(Outline(Circle(p, 0.84f), pixel), Arrows(p, variant, 0.52f, pixel));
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

        // Two small filled triangles pointing out, `at` from the middle: up and down, or left and right.
        static float Arrows(Vector2 p, int variant, float at, float pixel)
        {
            // Turned so the arrow's way is +y (the triangle is the same either side of its axis).
            Vector2 q;
            switch (variant)
            {
                case UpDown: q = new Vector2(p.x, Mathf.Abs(p.y)); break;
                case Sides: q = new Vector2(p.y, Mathf.Abs(p.x)); break;
                case Up: q = p; break;
                case Down: q = new Vector2(p.x, -p.y); break;
                case Left: q = new Vector2(p.y, -p.x); break;
                default: q = new Vector2(p.y, p.x); break;
            }
            return Fill(Triangle(q - new Vector2(0f, at), 0.25f, 0.21f), pixel);
        }

        // A triangle pointing up (+y), `half` wide each side at its base (y = -h/2), `h` high.
        static float Triangle(Vector2 p, float half, float h)
        {
            Vector2 a = new Vector2(-half, -h * 0.5f), b = new Vector2(half, -h * 0.5f), c = new Vector2(0f, h * 0.5f);
            float d = Mathf.Min(Segment(p, a, b), Mathf.Min(Segment(p, b, c), Segment(p, c, a)));
            bool inside = Cross(b - a, p - a) >= 0f && Cross(c - b, p - b) >= 0f && Cross(a - c, p - c) >= 0f;
            return inside ? -d : d;
        }

        static float Cross(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }

        static float TriggerShape(Vector2 p)
        {
            return RoundBox(p, new Vector2(0.62f, 0.9f), 0.62f, 0.16f);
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
