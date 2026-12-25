using System;
using System.Collections.Generic;

namespace CLSR.Presentation
{
    /// <summary>
    /// The binocular picture in screen pixels (y down): the union of two equal, overlapping circles at the
    /// same height. Both are true circles at every window shape because everything is computed in pixels.
    /// The builder frames each site inside this shape, the screen masks everything outside it, and the
    /// checks test the same function. Presentation only.
    /// </summary>
    public readonly struct BinocularSight
    {
        /// <summary>Circle centres sit this many radii left and right of the middle.</summary>
        public const float Offset = .5f;
        /// <summary>Clear edge around the picture, as a share of the smaller fit.</summary>
        public const float Margin = .02f;
        /// <summary>Width kept free at each side for the focus wheel, in interface units.</summary>
        public const float SideControls = 88f;
        /// <summary>Height of the lower range scale below the middle, in radii.</summary>
        public const float ScaleHeight = .80f;

        public readonly float Width, Height, Radius;

        public BinocularSight(float width, float height)
        {
            Width = Math.Max(1f, width);
            Height = Math.Max(1f, height);
            // The union is 2(1 + Offset) radii wide and 2 radii high. In narrow windows it also stops short
            // of the focus wheel, which scales with the interface.
            float controls = SideControls * Math.Min(Width / 1060f, Height / 620f);
            Radius = Math.Max(1f, Math.Min((Width - 2f * controls) / (2f * (1f + Offset)), Height * .5f)) * (1f - 2f * Margin);
        }

        public float CenterY => Height * .5f;
        public float LeftX => Width * .5f - Offset * Radius;
        public float RightX => Width * .5f + Offset * Radius;

        /// <summary>Signed distance to the edge in pixels: negative inside the picture.</summary>
        public float Distance(float x, float y)
        {
            double dy = y - CenterY, a = x - LeftX, b = x - RightX;
            return (float)(Math.Sqrt(Math.Min(a * a, b * b) + dy * dy) - Radius);
        }

        public bool Contains(float x, float y, float inset = 0f) => Distance(x, y) <= -inset;

        /// <summary>Distance from the middle of the window to the edge in a direction (radians).</summary>
        public float EdgeAt(double angle)
        {
            double c = Math.Abs(Math.Cos(angle)), s = Math.Sin(angle);
            return (float)(Radius * (Offset * c + Math.Sqrt(1.0 - Offset * Offset * s * s)));
        }

        /// <summary>Share of the window height the picture covers. Framing divides by it, so every window shape shows the same scene.</summary>
        public static float DiameterShare(float aspect) => new BinocularSight(Math.Max(.1f, aspect) * 1000f, 1000f).Radius / 500f;

        public readonly struct Mark
        {
            public readonly float X0, Y0, X1, Y1;
            public Mark(float x0, float y0, float x1, float y1) { X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; }
        }

        /// <summary>
        /// Decorative range scale: alternating short and long ticks along the lower part, a shorter column
        /// at each side and three small reference marks. Fixed to the screen, without numbers, and the same
        /// for every site, so it says nothing about distance, focus or people. Marks end inside the edge.
        /// </summary>
        public List<Mark> Marks()
        {
            var marks = new List<Mark>();
            float r = Radius, cx = Width * .5f, cy = CenterY, inset = r * .05f;
            BinocularSight self = this;
            void Add(float x0, float y0, float x1, float y1)
            {
                if (self.Contains(x0, y0, inset) && self.Contains(x1, y1, inset)) marks.Add(new Mark(x0, y0, x1, y1));
            }
            float baseY = cy + ScaleHeight * r;
            for (int i = -16; i <= 16; i++)
            {
                float x = cx + i * r * .055f;
                Add(x, baseY, x, baseY - r * (i % 2 == 0 ? .045f : .022f));
            }
            foreach (int side in new[] { -1, 1 })
                for (int i = -4; i <= 4; i++)
                {
                    float x = cx + side * 1.40f * r, y = cy + i * r * .055f;
                    Add(x, y, x - side * r * (i % 2 == 0 ? .045f : .022f), y);
                }
            foreach (float at in new[] { -.44f, 0f, .44f })
                Add(cx + at * r - r * .012f, baseY + r * .035f, cx + at * r + r * .012f, baseY + r * .035f);
            return marks;
        }
    }
}
