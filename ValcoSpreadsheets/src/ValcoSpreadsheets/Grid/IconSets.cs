using System;
using System.Windows;
using System.Windows.Media;
using ClosedXML.Excel;

namespace ValcoSpreadsheets.Grid
{
    /// <summary>Draws the Excel 2007 conditional formatting icon sets (arrows, traffic lights, flags, signs, symbols, ratings, quarters).</summary>
    public static class IconSets
    {
        public static int Count(XLIconSetStyle s) => s switch
        {
            XLIconSetStyle.FourArrows or XLIconSetStyle.FourArrowsGray or XLIconSetStyle.FourRedToBlack or XLIconSetStyle.FourRating or XLIconSetStyle.FourTrafficLights => 4,
            XLIconSetStyle.FiveArrows or XLIconSetStyle.FiveArrowsGray or XLIconSetStyle.FiveRating or XLIconSetStyle.FiveQuarters => 5,
            _ => 3
        };

        /// <summary>The styles in the order of Excel 2007's Icon Sets gallery, with their names.</summary>
        public static readonly (XLIconSetStyle Style, string Name)[] Gallery =
        {
            (XLIconSetStyle.ThreeArrows, "3 Arrows (Colored)"), (XLIconSetStyle.ThreeArrowsGray, "3 Arrows (Gray)"),
            (XLIconSetStyle.FourArrows, "4 Arrows (Colored)"), (XLIconSetStyle.FourArrowsGray, "4 Arrows (Gray)"),
            (XLIconSetStyle.FiveArrows, "5 Arrows (Colored)"), (XLIconSetStyle.FiveArrowsGray, "5 Arrows (Gray)"),
            (XLIconSetStyle.ThreeTrafficLights1, "3 Traffic Lights (Unrimmed)"), (XLIconSetStyle.ThreeTrafficLights2, "3 Traffic Lights (Rimmed)"),
            (XLIconSetStyle.ThreeSigns, "3 Signs"), (XLIconSetStyle.FourTrafficLights, "4 Traffic Lights"), (XLIconSetStyle.FourRedToBlack, "Red To Black"),
            (XLIconSetStyle.ThreeSymbols, "3 Symbols (Circled)"), (XLIconSetStyle.ThreeSymbols2, "3 Symbols (Uncircled)"), (XLIconSetStyle.ThreeFlags, "3 Flags"),
            (XLIconSetStyle.FourRating, "4 Ratings"), (XLIconSetStyle.FiveQuarters, "5 Quarters"), (XLIconSetStyle.FiveRating, "5 Ratings"),
        };

        static readonly Color Green = Color.FromRgb(0x1E, 0x9E, 0x3E), Yellow = Color.FromRgb(0xF4, 0xB4, 0x00), Red = Color.FromRgb(0xD9, 0x2B, 0x1C),
            Gray = Color.FromRgb(0x80, 0x80, 0x80), Black = Color.FromRgb(0x30, 0x30, 0x30), Pink = Color.FromRgb(0xF0, 0x9C, 0x9C), Blue = Color.FromRgb(0x3A, 0x6E, 0xC4);

        enum Kind { Arrow, Circle, Triangle, Diamond, Flag, Check, Bang, Cross, Rating, Quarter }

        /// <summary>idx 0 is the icon for the lowest values.</summary>
        static (Kind kind, Color color, double arg, bool circled) Icon(XLIconSetStyle s, int idx)
        {
            switch (s)
            {
                case XLIconSetStyle.ThreeArrows: return (Kind.Arrow, new[] { Red, Yellow, Green }[idx], new[] { 270, 0, 90 }[idx], false);
                case XLIconSetStyle.ThreeArrowsGray: return (Kind.Arrow, Gray, new[] { 270, 0, 90 }[idx], false);
                case XLIconSetStyle.FourArrows: return (Kind.Arrow, new[] { Red, Yellow, Yellow, Green }[idx], new[] { 270, 315, 45, 90 }[idx], false);
                case XLIconSetStyle.FourArrowsGray: return (Kind.Arrow, Gray, new[] { 270, 315, 45, 90 }[idx], false);
                case XLIconSetStyle.FiveArrows: return (Kind.Arrow, new[] { Red, Yellow, Yellow, Yellow, Green }[idx], new[] { 270, 315, 0, 45, 90 }[idx], false);
                case XLIconSetStyle.FiveArrowsGray: return (Kind.Arrow, Gray, new[] { 270, 315, 0, 45, 90 }[idx], false);
                case XLIconSetStyle.ThreeFlags: return (Kind.Flag, new[] { Red, Yellow, Green }[idx], 0, false);
                case XLIconSetStyle.ThreeTrafficLights1: return (Kind.Circle, new[] { Red, Yellow, Green }[idx], 0, false);
                case XLIconSetStyle.ThreeTrafficLights2: return (Kind.Circle, new[] { Red, Yellow, Green }[idx], 0, true);
                case XLIconSetStyle.FourTrafficLights: return (Kind.Circle, new[] { Black, Red, Yellow, Green }[idx], 0, false);
                case XLIconSetStyle.FourRedToBlack: return (Kind.Circle, new[] { Black, Gray, Pink, Red }[idx], 0, false);
                case XLIconSetStyle.ThreeSigns: return idx == 0 ? (Kind.Diamond, Red, 0, false) : idx == 1 ? (Kind.Triangle, Yellow, 0, false) : (Kind.Circle, Green, 0, false);
                case XLIconSetStyle.ThreeSymbols: return idx == 0 ? (Kind.Cross, Red, 0, true) : idx == 1 ? (Kind.Bang, Yellow, 0, true) : (Kind.Check, Green, 0, true);
                case XLIconSetStyle.ThreeSymbols2: return idx == 0 ? (Kind.Cross, Red, 0, false) : idx == 1 ? (Kind.Bang, Yellow, 0, false) : (Kind.Check, Green, 0, false);
                case XLIconSetStyle.FourRating: return (Kind.Rating, Blue, idx + 1, false);
                case XLIconSetStyle.FiveRating: return (Kind.Rating, Blue, idx, false);
                case XLIconSetStyle.FiveQuarters: return (Kind.Quarter, Black, idx, false);
            }
            return (Kind.Circle, Gray, 0, false);
        }

        static readonly System.Collections.Generic.Dictionary<Color, SolidColorBrush> Brushes = new();
        static SolidColorBrush B(Color c) { if (!Brushes.TryGetValue(c, out var b)) { b = new SolidColorBrush(c); b.Freeze(); Brushes[c] = b; } return b; }
        static Color Dark(Color c) => Color.FromRgb((byte)(c.R * 0.7), (byte)(c.G * 0.7), (byte)(c.B * 0.7));

        /// <summary>Draws icon idx of the style in the square r.</summary>
        public static void Draw(DrawingContext dc, XLIconSetStyle s, int idx, Rect r)
        {
            int n = Count(s);
            idx = Math.Clamp(idx, 0, n - 1);
            var (kind, color, arg, circled) = Icon(s, idx);
            double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, rad = Math.Min(r.Width, r.Height) / 2 - 0.5;
            var fill = B(color); var edge = new Pen(B(Dark(color)), 0.8);
            var white = new Pen(System.Windows.Media.Brushes.White, Math.Max(1.4, rad * 0.32)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var stroke = new Pen(fill, Math.Max(1.4, rad * 0.36)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            switch (kind)
            {
                case Kind.Arrow:
                {
                    // an arrow pointing right, rotated: 90 = up
                    var g = Geometry.Parse("M-1,-0.28 L0.1,-0.28 L0.1,-0.75 L1,0 L0.1,0.75 L0.1,0.28 L-1,0.28 Z").Clone();
                    var t = new TransformGroup();
                    t.Children.Add(new ScaleTransform(rad * 0.95, rad * 0.95));
                    t.Children.Add(new RotateTransform(-arg));
                    t.Children.Add(new TranslateTransform(cx, cy));
                    g.Transform = t;
                    dc.DrawGeometry(fill, edge, g);
                    break;
                }
                case Kind.Circle:
                    if (circled)
                    {
                        dc.DrawRoundedRectangle(B(Black), null, new Rect(cx - rad - 0.5, cy - rad - 0.5, rad * 2 + 1, rad * 2 + 1), rad * 0.4, rad * 0.4);
                        rad *= 0.78;
                    }
                    dc.DrawEllipse(new RadialGradientBrush(Color.FromRgb((byte)Math.Min(255, color.R + 80), (byte)Math.Min(255, color.G + 80), (byte)Math.Min(255, color.B + 80)), color) { GradientOrigin = new Point(0.35, 0.3) }, edge, new Point(cx, cy), rad, rad);
                    break;
                case Kind.Triangle:
                {
                    var g = new StreamGeometry();
                    using (var c = g.Open()) { c.BeginFigure(new Point(cx, cy - rad), true, true); c.LineTo(new Point(cx + rad, cy + rad * 0.85), true, false); c.LineTo(new Point(cx - rad, cy + rad * 0.85), true, false); }
                    dc.DrawGeometry(fill, edge, g);
                    break;
                }
                case Kind.Diamond:
                {
                    var g = new StreamGeometry();
                    using (var c = g.Open()) { c.BeginFigure(new Point(cx, cy - rad), true, true); c.LineTo(new Point(cx + rad, cy), true, false); c.LineTo(new Point(cx, cy + rad), true, false); c.LineTo(new Point(cx - rad, cy), true, false); }
                    dc.DrawGeometry(fill, edge, g);
                    break;
                }
                case Kind.Flag:
                {
                    dc.DrawLine(new Pen(B(Black), Math.Max(1, rad * 0.16)), new Point(cx - rad * 0.6, cy - rad), new Point(cx - rad * 0.6, cy + rad));
                    var g = new StreamGeometry();
                    using (var c = g.Open()) { c.BeginFigure(new Point(cx - rad * 0.55, cy - rad), true, true); c.LineTo(new Point(cx + rad, cy - rad * 0.45), true, false); c.LineTo(new Point(cx - rad * 0.55, cy + rad * 0.1), true, false); }
                    dc.DrawGeometry(fill, edge, g);
                    break;
                }
                case Kind.Check:
                case Kind.Bang:
                case Kind.Cross:
                {
                    var p = circled ? white : stroke;
                    double k = circled ? rad * 0.5 : rad * 0.8;
                    if (circled) dc.DrawEllipse(fill, edge, new Point(cx, cy), rad, rad);
                    if (kind == Kind.Check)
                    {
                        var g = new StreamGeometry();
                        using (var c = g.Open()) { c.BeginFigure(new Point(cx - k, cy), false, false); c.LineTo(new Point(cx - k * 0.25, cy + k * 0.75), true, false); c.LineTo(new Point(cx + k, cy - k * 0.75), true, false); }
                        dc.DrawGeometry(null, p, g);
                    }
                    else if (kind == Kind.Cross)
                    {
                        dc.DrawLine(p, new Point(cx - k * 0.8, cy - k * 0.8), new Point(cx + k * 0.8, cy + k * 0.8));
                        dc.DrawLine(p, new Point(cx + k * 0.8, cy - k * 0.8), new Point(cx - k * 0.8, cy + k * 0.8));
                    }
                    else
                    {
                        dc.DrawLine(p, new Point(cx, cy - k), new Point(cx, cy + k * 0.25));
                        dc.DrawEllipse(p.Brush, null, new Point(cx, cy + k * 0.85), p.Thickness * 0.55, p.Thickness * 0.55);
                    }
                    break;
                }
                case Kind.Rating:
                {
                    // four bars of rising height; arg of them are filled
                    double w = r.Width / 4.6;
                    for (int i = 0; i < 4; i++)
                    {
                        double h = r.Height * (0.35 + 0.65 * (i + 1) / 4);
                        var bar = new Rect(r.X + 0.5 + i * (w + r.Width * 0.05), r.Bottom - h, w, h);
                        dc.DrawRectangle(i < arg ? fill : B(Color.FromRgb(0xD8, 0xDE, 0xE8)), new Pen(B(Color.FromRgb(0x8A, 0x9A, 0xB2)), 0.6), bar);
                    }
                    break;
                }
                case Kind.Quarter:
                {
                    dc.DrawEllipse(System.Windows.Media.Brushes.White, new Pen(B(Black), 0.9), new Point(cx, cy), rad, rad);
                    if (arg >= 4) dc.DrawEllipse(B(Black), null, new Point(cx, cy), rad, rad);
                    else if (arg > 0)
                    {
                        double a = arg / 4 * 2 * Math.PI;
                        var end = new Point(cx + rad * Math.Sin(a), cy - rad * Math.Cos(a));
                        var g = new StreamGeometry();
                        using (var c = g.Open())
                        {
                            c.BeginFigure(new Point(cx, cy), true, true);
                            c.LineTo(new Point(cx, cy - rad), false, false);
                            c.ArcTo(end, new Size(rad, rad), 0, arg > 2, SweepDirection.Clockwise, false, false);
                        }
                        dc.DrawGeometry(B(Black), null, g);
                    }
                    break;
                }
            }
        }
    }
}
