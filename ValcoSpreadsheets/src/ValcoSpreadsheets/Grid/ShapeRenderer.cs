using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using ValcoSpreadsheets.Model;

namespace ValcoSpreadsheets.Grid
{
    /// <summary>Draws shapes and text boxes (DrawingML preset geometries) on the sheet, in print and in the gallery.</summary>
    public static class ShapeRenderer
    {
        /// <summary>The Insert > Shapes gallery, grouped like Excel 2007.</summary>
        public static readonly (string Group, (string Preset, string Name)[] Items)[] Gallery =
        {
            ("Lines", new[] { ("line", "Line"), ("straightConnector1", "Arrow"), ("freeform", "Freeform"), ("scribble", "Scribble") }),
            ("Basic Shapes", new[] { ("rect", "Rectangle"), ("roundRect", "Rounded Rectangle"), ("ellipse", "Oval"), ("triangle", "Isosceles Triangle"), ("rtTriangle", "Right Triangle"),
                ("parallelogram", "Parallelogram"), ("trapezoid", "Trapezoid"), ("diamond", "Diamond"), ("pentagon", "Regular Pentagon"), ("hexagon", "Hexagon"), ("octagon", "Octagon"),
                ("plus", "Cross"), ("can", "Can"), ("cube", "Cube"), ("donut", "Donut"), ("smileyFace", "Smiley Face"), ("heart", "Heart"), ("lightningBolt", "Lightning Bolt"), ("moon", "Moon"), ("frame", "Frame") }),
            ("Block Arrows", new[] { ("rightArrow", "Right Arrow"), ("leftArrow", "Left Arrow"), ("upArrow", "Up Arrow"), ("downArrow", "Down Arrow"), ("leftRightArrow", "Left-Right Arrow"),
                ("upDownArrow", "Up-Down Arrow"), ("chevron", "Chevron"), ("homePlate", "Pentagon (Arrow)"), ("notchedRightArrow", "Notched Right Arrow") }),
            ("Flowchart", new[] { ("flowChartProcess", "Process"), ("flowChartDecision", "Decision"), ("flowChartTerminator", "Terminator"), ("flowChartInputOutput", "Data"),
                ("flowChartDocument", "Document"), ("flowChartConnector", "Connector"), ("flowChartPredefinedProcess", "Predefined Process"), ("flowChartManualInput", "Manual Input") }),
            ("Stars and Banners", new[] { ("star4", "4-Point Star"), ("star5", "5-Point Star"), ("star6", "6-Point Star"), ("star8", "8-Point Star"), ("irregularSeal1", "Explosion 1") }),
            ("Callouts", new[] { ("wedgeRectCallout", "Rectangular Callout"), ("wedgeRoundRectCallout", "Rounded Rectangular Callout"), ("wedgeEllipseCallout", "Oval Callout"), ("cloudCallout", "Cloud Callout") }),
        };

        static Color C(string hex)
        {
            try { return (Color)ColorConverter.ConvertFromString("#" + hex); } catch { return Colors.Black; }
        }

        static Geometry Poly(double w, double h, params double[] xy)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(xy[0] * w, xy[1] * h), true, true);
                for (int i = 2; i + 1 < xy.Length; i += 2) c.LineTo(new Point(xy[i] * w, xy[i + 1] * h), true, true);
            }
            g.Freeze();
            return g;
        }

        static Geometry Star(double w, double h, int points, double inner)
        {
            var xy = new List<double>();
            for (int i = 0; i < points * 2; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / points;
                double r = i % 2 == 0 ? 0.5 : 0.5 * inner;
                xy.Add(0.5 + r * Math.Cos(a)); xy.Add(0.5 + r * Math.Sin(a));
            }
            return Poly(w, h, xy.ToArray());
        }

        /// <summary>The outline of a preset in a w x h box (lines are handled separately).</summary>
        public static Geometry Outline(string preset, double w, double h)
        {
            double m = Math.Min(w, h);
            switch (preset)
            {
                case "roundRect": case "flowChartAlternateProcess": return new RectangleGeometry(new Rect(0, 0, w, h), m * 0.16, m * 0.16);
                case "ellipse": case "flowChartConnector": return new EllipseGeometry(new Rect(0, 0, w, h));
                case "triangle": return Poly(w, h, 0.5, 0, 1, 1, 0, 1);
                case "rtTriangle": return Poly(w, h, 0, 0, 1, 1, 0, 1);
                case "parallelogram": case "flowChartInputOutput": return Poly(w, h, 0.25, 0, 1, 0, 0.75, 1, 0, 1);
                case "trapezoid": return Poly(w, h, 0.25, 0, 0.75, 0, 1, 1, 0, 1);
                case "flowChartManualInput": return Poly(w, h, 0, 0.2, 1, 0, 1, 1, 0, 1);
                case "diamond": case "flowChartDecision": return Poly(w, h, 0.5, 0, 1, 0.5, 0.5, 1, 0, 0.5);
                case "pentagon": return Poly(w, h, 0.5, 0, 1, 0.38, 0.81, 1, 0.19, 1, 0, 0.38);
                case "hexagon": return Poly(w, h, 0.25, 0, 0.75, 0, 1, 0.5, 0.75, 1, 0.25, 1, 0, 0.5);
                case "octagon": return Poly(w, h, 0.29, 0, 0.71, 0, 1, 0.29, 1, 0.71, 0.71, 1, 0.29, 1, 0, 0.71, 0, 0.29);
                case "plus": return Poly(w, h, 0.25, 0, 0.75, 0, 0.75, 0.25, 1, 0.25, 1, 0.75, 0.75, 0.75, 0.75, 1, 0.25, 1, 0.25, 0.75, 0, 0.75, 0, 0.25, 0.25, 0.25);
                case "rightArrow": return Poly(w, h, 0, 0.25, 0.6, 0.25, 0.6, 0, 1, 0.5, 0.6, 1, 0.6, 0.75, 0, 0.75);
                case "leftArrow": return Poly(w, h, 1, 0.25, 0.4, 0.25, 0.4, 0, 0, 0.5, 0.4, 1, 0.4, 0.75, 1, 0.75);
                case "upArrow": return Poly(w, h, 0.25, 1, 0.25, 0.4, 0, 0.4, 0.5, 0, 1, 0.4, 0.75, 0.4, 0.75, 1);
                case "downArrow": return Poly(w, h, 0.25, 0, 0.25, 0.6, 0, 0.6, 0.5, 1, 1, 0.6, 0.75, 0.6, 0.75, 0);
                case "leftRightArrow": return Poly(w, h, 0, 0.5, 0.25, 0, 0.25, 0.25, 0.75, 0.25, 0.75, 0, 1, 0.5, 0.75, 1, 0.75, 0.75, 0.25, 0.75, 0.25, 1);
                case "upDownArrow": return Poly(w, h, 0.5, 0, 1, 0.25, 0.75, 0.25, 0.75, 0.75, 1, 0.75, 0.5, 1, 0, 0.75, 0.25, 0.75, 0.25, 0.25, 0, 0.25);
                case "notchedRightArrow": return Poly(w, h, 0, 0.25, 0.6, 0.25, 0.6, 0, 1, 0.5, 0.6, 1, 0.6, 0.75, 0, 0.75, 0.12, 0.5);
                case "chevron": return Poly(w, h, 0, 0, 0.7, 0, 1, 0.5, 0.7, 1, 0, 1, 0.3, 0.5);
                case "homePlate": return Poly(w, h, 0, 0, 0.75, 0, 1, 0.5, 0.75, 1, 0, 1);
                case "star4": return Star(w, h, 4, 0.38);
                case "star5": return Star(w, h, 5, 0.38);
                case "star6": return Star(w, h, 6, 0.5);
                case "star8": return Star(w, h, 8, 0.6);
                case "irregularSeal1": return Poly(w, h, 0.5, 0, 0.6, 0.25, 0.85, 0.08, 0.78, 0.35, 1, 0.42, 0.8, 0.58, 0.95, 0.85, 0.65, 0.75, 0.55, 1, 0.42, 0.78, 0.15, 0.95, 0.22, 0.65, 0, 0.55, 0.2, 0.4, 0.05, 0.15, 0.35, 0.25);
                case "lightningBolt": return Poly(w, h, 0.4, 0, 0.62, 0.3, 0.52, 0.34, 0.78, 0.62, 0.68, 0.66, 1, 1, 0.45, 0.72, 0.56, 0.68, 0.22, 0.44, 0.34, 0.4, 0, 0.16);
                case "flowChartTerminator": return new RectangleGeometry(new Rect(0, 0, w, h), h / 2, h / 2);
                case "flowChartDocument":
                {
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(new Point(0, 0), true, true);
                        c.LineTo(new Point(w, 0), true, true); c.LineTo(new Point(w, h * 0.83), true, true);
                        c.BezierTo(new Point(w * 0.75, h * 0.7), new Point(w * 0.5, h * 1.08), new Point(0, h * 0.9), true, true);
                    }
                    g.Freeze(); return g;
                }
                case "can":
                {
                    var gg = new GeometryGroup { FillRule = FillRule.Nonzero };
                    double e = Math.Min(h * 0.15, w * 0.3);
                    gg.Children.Add(new RectangleGeometry(new Rect(0, e, w, h - 2 * e)));
                    gg.Children.Add(new EllipseGeometry(new Rect(0, h - 2 * e, w, 2 * e)));
                    gg.Children.Add(new EllipseGeometry(new Rect(0, 0, w, 2 * e)));
                    return gg;
                }
                case "cube": return Poly(w, h, 0, 0.25, 0.25, 0, 1, 0, 1, 0.75, 0.75, 1, 0, 1);
                case "donut": return new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(new Rect(0, 0, w, h)), new EllipseGeometry(new Rect(w * 0.25, h * 0.25, w * 0.5, h * 0.5)));
                case "frame": return new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, w, h)), new RectangleGeometry(new Rect(m * 0.12, m * 0.12, Math.Max(0, w - m * 0.24), Math.Max(0, h - m * 0.24))));
                case "moon":
                    return new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(new Rect(0, 0, w * 2, h)), new EllipseGeometry(new Rect(w * 0.5, 0, w * 2, h)));
                case "heart":
                {
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(new Point(w / 2, h * 0.25), true, true);
                        c.BezierTo(new Point(w * 0.5, 0), new Point(0, 0), new Point(0, h * 0.3), true, true);
                        c.BezierTo(new Point(0, h * 0.6), new Point(w * 0.4, h * 0.75), new Point(w / 2, h), true, true);
                        c.BezierTo(new Point(w * 0.6, h * 0.75), new Point(w, h * 0.6), new Point(w, h * 0.3), true, true);
                        c.BezierTo(new Point(w, 0), new Point(w * 0.5, 0), new Point(w / 2, h * 0.25), true, true);
                    }
                    g.Freeze(); return g;
                }
                case "smileyFace": return new EllipseGeometry(new Rect(0, 0, w, h));
                case "wedgeRectCallout": return Poly(w, h, 0, 0, 1, 0, 1, 0.75, 0.42, 0.75, 0.2, 1.1, 0.25, 0.75, 0, 0.75);
                case "wedgeRoundRectCallout":
                    return new CombinedGeometry(GeometryCombineMode.Union, new RectangleGeometry(new Rect(0, 0, w, h * 0.75), m * 0.1, m * 0.1), Poly(w, h, 0.25, 0.7, 0.42, 0.7, 0.2, 1.1));
                case "wedgeEllipseCallout":
                    return new CombinedGeometry(GeometryCombineMode.Union, new EllipseGeometry(new Rect(0, 0, w, h * 0.8)), Poly(w, h, 0.25, 0.6, 0.4, 0.7, 0.15, 1.1));
                case "cloudCallout":
                {
                    var gg = new GeometryGroup { FillRule = FillRule.Nonzero };
                    foreach (var (x, y, r) in new[] { (0.25, 0.35, 0.22), (0.5, 0.25, 0.25), (0.75, 0.35, 0.22), (0.7, 0.6, 0.2), (0.4, 0.62, 0.22), (0.2, 0.55, 0.18) })
                        gg.Children.Add(new EllipseGeometry(new Point(x * w, y * h), r * w, r * h));
                    gg.Children.Add(new EllipseGeometry(new Point(0.15 * w, 0.95 * h), 0.04 * w, 0.04 * h));
                    return gg;
                }
                case "freeform": return Poly(w, h, 0.1, 0.9, 0.05, 0.3, 0.45, 0.05, 0.6, 0.5, 0.95, 0.35, 0.8, 0.95);
                case "scribble":
                {
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(new Point(0, h * 0.7), false, false);
                        c.BezierTo(new Point(w * 0.2, -h * 0.2), new Point(w * 0.4, h * 1.1), new Point(w * 0.6, h * 0.4), true, true);
                        c.BezierTo(new Point(w * 0.75, 0), new Point(w * 0.9, h * 0.3), new Point(w, h * 0.2), true, true);
                    }
                    g.Freeze(); return g;
                }
                case "flowChartPredefinedProcess":
                case "flowChartProcess":
                default:
                    return new RectangleGeometry(new Rect(0, 0, w, h));
            }
        }

        /// <summary>The shape's outline: its freeform points when it has them, else its preset.</summary>
        public static Geometry Geo(ShapeModel s, double w, double h)
        {
            if (s.IsPath && s.Path != null && s.Path.Count >= 2)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(s.Path[0].X * w, s.Path[0].Y * h), s.Closed, s.Closed);
                    c.PolyLineTo(s.Path.Skip(1).Select(p => new Point(p.X * w, p.Y * h)).ToList(), true, true);
                }
                g.Freeze();
                return g;
            }
            return Outline(s.Preset, w, h);
        }

        /// <summary>Draws the shape in the box (0,0,w,h) of the current transform, at the given zoom for line widths.</summary>
        public static void Draw(DrawingContext dc, ShapeModel s, double w, double h, double zoom = 1)
        {
            var pen = s.Line == null ? null : new Pen(new SolidColorBrush(C(s.Line)), Math.Max(0.5, s.LineWidth * 96 / 72 * zoom)) { LineJoin = PenLineJoin.Round };
            if (pen != null && s.LineDash) pen.DashStyle = DashStyles.Dash;
            bool rotated = Math.Abs(s.Rotation) > 0.01 || s.FlipH || s.FlipV;
            Transform Spin()
            {
                var t = new TransformGroup();
                t.Children.Add(new ScaleTransform(s.FlipH ? -1 : 1, s.FlipV ? -1 : 1, w / 2, h / 2));
                t.Children.Add(new RotateTransform(s.Rotation, w / 2, h / 2));
                return t;
            }
            if (s.Shadow)
            {
                // soft drop shadow 3pt down-right, unaffected by rotation (rotWithShape=0)
                double d = 3 * 96 / 72.0 * zoom;
                dc.PushTransform(new TranslateTransform(d, d));
                if (rotated) dc.PushTransform(Spin());
                var sb = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0));
                if (s.IsLine) { if (pen != null) dc.DrawLine(new Pen(sb, pen.Thickness), new Point(0, 0), new Point(w, h)); }
                else dc.DrawGeometry(HasFill(s) ? sb : null, !HasFill(s) && pen != null ? new Pen(sb, pen.Thickness) : null, Geo(s, w, h));
                if (rotated) dc.Pop();
                dc.Pop();
            }
            if (s.Reflection && !s.IsLine)
            {
                // mirror under the bottom edge, fading out over half the height
                dc.PushTransform(new MatrixTransform(1, 0, 0, -1, 0, 2 * h + 2 * zoom));
                dc.PushOpacityMask(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0x70, 0, 0, 0), new Point(0, 0), new Point(0, 1)) { MappingMode = BrushMappingMode.RelativeToBoundingBox, StartPoint = new Point(0, 0.45), EndPoint = new Point(0, 1) });
                if (rotated) dc.PushTransform(Spin());
                dc.DrawGeometry(HasFill(s) ? FillBrush(s) : null, pen, Geo(s, w, h));
                if (rotated) dc.Pop();
                dc.Pop(); dc.Pop();
            }
            if (rotated) dc.PushTransform(Spin());
            if (s.Glow != null)
            {
                // soft halo: concentric strokes fading out
                var gc = C(s.Glow);
                double size = s.GlowSize * 96 / 72 * zoom;
                var geo = s.IsLine ? new LineGeometry(new Point(0, 0), new Point(w, h)) : Geo(s, w, h);
                for (int i = 4; i >= 1; i--)
                    dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(0x22 + (4 - i) * 0x12), gc.R, gc.G, gc.B)), size * 2 * i / 4) { LineJoin = PenLineJoin.Round }, geo);
            }
            if (s.IsLine)
            {
                var p1 = new Point(0, 0); var p2 = new Point(w, h);
                if (pen != null)
                {
                    dc.DrawLine(pen, p1, p2);
                    if (s.ArrowEnd) Head(dc, p1, p2, pen);
                    if (s.ArrowStart) Head(dc, p2, p1, pen);
                }
            }
            else
            {
                var g = Geo(s, w, h);
                var fill = HasFill(s) ? FillBrush(s) : null;
                dc.DrawGeometry(fill, null, g);
                if (s.Bevel > 0 && fill != null)
                {
                    // bevel: a lit top-left edge and a shaded bottom-right edge, inside the outline
                    double b = s.Bevel * 96 / 72 * zoom;
                    var lit = new LinearGradientBrush(new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF), 0), new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.5),
                        new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 0.5), new GradientStop(Color.FromArgb(0x70, 0, 0, 0), 1),
                    }, new Point(0, 0), new Point(1, 1));
                    dc.PushClip(g);
                    dc.DrawGeometry(null, new Pen(lit, b * 2) { LineJoin = PenLineJoin.Round }, g);
                    dc.Pop();
                }
                if (pen != null) dc.DrawGeometry(null, pen, g);
                if (!s.IsPath) Decorate(dc, s, w, h, pen);
            }
            if (rotated) dc.Pop();
            if (!s.IsLine && !string.IsNullOrEmpty(s.Text)) DrawText(dc, s, w, h, zoom);
        }

        static bool HasFill(ShapeModel s) => s.Fill != null && (!s.IsPath || s.Closed || s.Path == null && s.Preset == "freeform");

        /// <summary>Solid or two-stop linear gradient fill (angle as in DrawingML: 0 = left to right, 90 = top to bottom).</summary>
        public static Brush FillBrush(ShapeModel s)
        {
            if (s.Fill == null) return null;
            if (s.Gradient == null) return new SolidColorBrush(C(s.Fill));
            double a = s.GradientAngle * Math.PI / 180;
            double dx = Math.Cos(a) / 2, dy = Math.Sin(a) / 2;
            return new LinearGradientBrush(C(s.Fill), C(s.Gradient), new Point(0.5 - dx, 0.5 - dy), new Point(0.5 + dx, 0.5 + dy));
        }

        /// <summary>Excel 2007's gradient variations: a lighter or darker shade of the fill in a direction.</summary>
        public static readonly (string Name, bool Light, double Angle)[] GradientVariations =
        {
            ("Light Linear Down", true, 90), ("Light Linear Right", true, 0), ("Light Linear Diagonal", true, 45), ("Light Linear Up", true, 270),
            ("Dark Linear Down", false, 90), ("Dark Linear Right", false, 0), ("Dark Linear Diagonal", false, 45), ("Dark Linear Up", false, 270),
        };

        /// <summary>Mixes an RRGGBB color toward white (light) or black (dark) by the amount (0..1).</summary>
        public static string Shade(string hex, bool lighter, double amount)
        {
            var c = C(hex ?? "4F81BD");
            byte M(byte v) => (byte)Math.Round(lighter ? v + (255 - v) * amount : v * (1 - amount));
            return $"{M(c.R):X2}{M(c.G):X2}{M(c.B):X2}";
        }

        static void Head(DrawingContext dc, Point from, Point to, Pen pen)
        {
            var v = to - from; if (v.Length < 1) return; v.Normalize();
            var n = new Vector(-v.Y, v.X);
            double size = Math.Max(6, pen.Thickness * 3);
            var b = to - v * size;
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(to, true, true); c.LineTo(b + n * size / 2, true, true); c.LineTo(b - n * size / 2, true, true); }
            dc.DrawGeometry(pen.Brush, null, g);
        }

        /// <summary>Inner lines some presets have (cube faces, process bars, a smile...).</summary>
        static void Decorate(DrawingContext dc, ShapeModel s, double w, double h, Pen pen)
        {
            if (pen == null && s.Preset != "smileyFace") return;
            var p = pen ?? new Pen(Brushes.Black, 1);
            switch (s.Preset)
            {
                case "cube":
                    dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), p, Poly(w, h, 0, 0.25, 0.25, 0, 1, 0, 0.75, 0.25));
                    dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)), p, Poly(w, h, 0.75, 0.25, 1, 0, 1, 0.75, 0.75, 1));
                    break;
                case "can":
                {
                    double e = Math.Min(h * 0.15, w * 0.3);
                    dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), p, new Point(w / 2, e), w / 2, e);
                    break;
                }
                case "flowChartPredefinedProcess":
                    dc.DrawLine(p, new Point(w * 0.12, 0), new Point(w * 0.12, h)); dc.DrawLine(p, new Point(w * 0.88, 0), new Point(w * 0.88, h));
                    break;
                case "smileyFace":
                    dc.DrawEllipse(p.Brush, null, new Point(w * 0.33, h * 0.38), w * 0.05, h * 0.06);
                    dc.DrawEllipse(p.Brush, null, new Point(w * 0.67, h * 0.38), w * 0.05, h * 0.06);
                    var smile = new StreamGeometry();
                    using (var c = smile.Open()) { c.BeginFigure(new Point(w * 0.28, h * 0.65), false, false); c.QuadraticBezierTo(new Point(w * 0.5, h * 0.85), new Point(w * 0.72, h * 0.65), true, true); }
                    dc.DrawGeometry(null, p, smile);
                    break;
            }
        }

        static void DrawText(DrawingContext dc, ShapeModel s, double w, double h, double zoom)
        {
            double pad = 7 * zoom;
            double tw = Math.Max(1, w - 2 * pad), th = Math.Max(1, h - 2 * pad);
            var face = new Typeface(new FontFamily(s.FontName ?? "Calibri"), s.Italic ? FontStyles.Italic : FontStyles.Normal, s.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            var ft = new FormattedText(s.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, Math.Max(1, s.FontSize * 96 / 72 * zoom), new SolidColorBrush(C(s.FontColor ?? "000000")), 1.0)
            {
                MaxTextWidth = tw, Trimming = TextTrimming.None,
                TextAlignment = s.HAlign == "ctr" ? TextAlignment.Center : s.HAlign == "r" ? TextAlignment.Right : TextAlignment.Left,
            };
            if (s.Underline) ft.SetTextDecorations(TextDecorations.Underline);
            double y = s.VAlign == "ctr" ? pad + (th - ft.Height) / 2 : s.VAlign == "b" ? pad + th - ft.Height : pad;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
            dc.DrawText(ft, new Point(pad, Math.Max(pad * 0.3, y)));
            dc.Pop();
        }

        /// <summary>A small picture of a preset for the gallery menu.</summary>
        public static ImageSource Icon(string preset)
        {
            var s = ShapeModel.New(preset, false);
            if (!s.IsLine) { s.Fill = "DCE6F2"; s.Line = "4F81BD"; s.LineWidth = 1; }
            else s.LineWidth = 1;
            var dg = new DrawingGroup();
            using (var dc = dg.Open())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 18, 18));
                dc.PushTransform(new TranslateTransform(1, 2));
                Draw(dc, s, 16, s.IsLine ? 14 : 14);
                dc.Pop();
            }
            dg.Freeze();
            return new DrawingImage(dg);
        }
    }
}
