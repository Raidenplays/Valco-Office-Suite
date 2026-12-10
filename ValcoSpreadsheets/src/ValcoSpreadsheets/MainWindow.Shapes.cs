using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ValcoSpreadsheets.Grid;
using ValcoSpreadsheets.Model;

namespace ValcoSpreadsheets
{
    /// <summary>Insert > Shapes and Text Box, typing in shapes, and Drawing Tools > Format.</summary>
    public partial class MainWindow
    {
        const string DrawingTools = "Drawing Tools";
        TextBox _shapeEditor;
        ShapeModel _shapeEditing;

        void HookShapes()
        {
            G.ShapesSource = () => _book.Shapes;
            G.ObjectEditRequested += o => { if (o.Shape != null) EditShapeText(o.Shape); };
            G.ObjectSelected += o => SyncShapeUi();
            G.ShapeDrawn += ShapeDrawn;
        }

        /// <summary>Insert > Shapes: the next drag on the sheet draws the shape (a click gives the default size).</summary>
        internal void BeginDrawShape(string preset, bool textBox = false)
        {
            if (G.IsEditing) CommitEdit(0, 0);
            EndShapeEdit(true);
            if (_viewMode != SheetViewMode.Normal && _viewMode != SheetViewMode.PageBreakPreview) SetViewMode(SheetViewMode.Normal);
            G.ClearObjectSelection();
            G.BeginDraw(preset, textBox);
            StatusMsg.Text = (preset == "freeform" ? "Click to add points, drag to draw freehand; double-click or click the start point to finish. Esc cancels."
                : preset == "scribble" ? "Drag to draw." : "Click and drag to draw the shape. Hold Shift for a square, circle or straight line.");
        }

        void ShapeDrawn(string preset, bool textBox, Rect box, List<Point> pts, bool closed)
        {
            double z = G.Zoom;
            var s = ShapeModel.New(preset, textBox);
            s.Sheet = WS.Name;
            s.Name = (textBox ? "TextBox " : preset == "freeform" ? "Freeform " : preset == "scribble" ? "Scribble " : "Shape ") + (_book.Shapes.Count + 1);
            bool click = box.Width < 3 && box.Height < 3;
            if (s.IsPath)
            {
                if (pts.Count < 2 || click) { StatusMsg.Text = (""); return; }
                double w = Math.Max(1, box.Width), h = Math.Max(1, box.Height);
                s.Path = pts.Select(p => new Point((p.X - box.X) / w, (p.Y - box.Y) / h)).ToList();
                s.Closed = closed;
                if (!closed) s.Fill = null;
                if (preset == "scribble") s.Closed = false;
                s.Width = box.Width / z; s.Height = box.Height / z;
            }
            else if (s.IsLine)
            {
                if (click) box = new Rect(box.X, box.Y, s.Width * z, 0);
                else { s.FlipH = pts[1].X < pts[0].X; s.FlipV = pts[1].Y < pts[0].Y; }
                s.Width = box.Width / z; s.Height = box.Height / z;
            }
            else if (!click) { s.Width = Math.Max(4, box.Width / z); s.Height = Math.Max(4, box.Height / z); }
            if (s.IsLine && s.FlipH && s.FlipV) { s.FlipH = s.FlipV = false; (s.ArrowStart, s.ArrowEnd) = (s.ArrowEnd, s.ArrowStart); }
            var a = G.AnchorAt(box.TopLeft);
            s.Row = a.Row; s.Col = a.Col; s.OffsetX = a.OffX; s.OffsetY = a.OffY;
            ChangeShapes(textBox ? "Insert Text Box" : "Insert Shape", l => l.Add(s));
            G.Selected = new SheetCanvas.SheetObject { Shape = s, Row = s.Row, Col = s.Col, OffX = s.OffsetX, OffY = s.OffsetY, W = s.Width, H = s.Height };
            G.InvalidateVisual();
            SyncShapeUi();
            StatusMsg.Text = ("");
            if (textBox && !App.SelfTesting) Dispatcher.BeginInvoke(new Action(() => EditShapeText(s)), System.Windows.Threading.DispatcherPriority.Background);
        }

        ShapeModel SelectedShape => G.Selected?.Shape;

        /// <summary>Changes the shapes with undo (before/after copies, like charts).</summary>
        void ChangeShapes(string name, Action<List<ShapeModel>> change)
        {
            var list = _book.Shapes;
            var before = list.Select(c => c.Clone()).ToList();
            change(list);
            var after = list.Select(c => c.Clone()).ToList();
            _book.Undo.Record(new ShapeUndo { Name = name, SheetIndex = SheetIdx, Before = before, After = after, Selection = G.View.Selection.ToList() });
            G.InvalidateVisual();
            UpdateTitle();
        }

        void ChangeSelectedShape(string name, Action<ShapeModel> change)
        {
            var s = SelectedShape;
            if (s == null) return;
            ChangeShapes(name, l => change(s));
        }

        /// <summary>Puts a new shape near the active cell, selected; a text box starts with the cursor in it.</summary>
        internal ShapeModel InsertShape(string preset, bool textBox = false)
        {
            if (G.IsEditing) CommitEdit(0, 0);
            var s = ShapeModel.New(preset, textBox);
            s.Sheet = WS.Name;
            s.Row = G.View.ActiveRow; s.Col = G.View.ActiveCol;
            s.OffsetX = 8; s.OffsetY = 4;
            s.Name = (textBox ? "TextBox " : "Shape ") + (_book.Shapes.Count + 1);
            ChangeShapes(textBox ? "Insert Text Box" : "Insert Shape", l => l.Add(s));
            G.Selected = new SheetCanvas.SheetObject { Shape = s, Row = s.Row, Col = s.Col, OffX = s.OffsetX, OffY = s.OffsetY, W = s.Width, H = s.Height };
            G.EnsureVisible(s.Row, s.Col);
            G.InvalidateVisual();
            SyncShapeUi();
            if (textBox && !App.SelfTesting) Dispatcher.BeginInvoke(new Action(() => EditShapeText(s)), System.Windows.Threading.DispatcherPriority.Background);
            return s;
        }

        ContextMenu ShapesMenu()
        {
            var m = new ContextMenu();
            foreach (var (group, items) in ShapeRenderer.Gallery)
            {
                m.Items.Add(new MenuItem { Header = group, IsEnabled = false, FontWeight = FontWeights.SemiBold });
                var wrap = new WrapPanel { Width = 240, Margin = new Thickness(4, 0, 4, 4) };
                foreach (var (preset, name) in items)
                {
                    var p = preset;
                    var b = new Button { ToolTip = name, Padding = new Thickness(2), Margin = new Thickness(1), Style = (Style)FindResource("FmtButton"), Content = new Image { Source = ShapeRenderer.Icon(preset), Width = 18, Height = 18 } };
                    b.Click += (s, e) => { m.IsOpen = false; BeginDrawShape(p); };
                    wrap.Children.Add(b);
                }
                m.Items.Add(new MenuItem { Header = wrap, StaysOpenOnClick = true, Padding = new Thickness(0) });
            }
            return m;
        }

        // ---------------------------------------------------------------- typing in a shape
        void EditShapeText(ShapeModel s)
        {
            EndShapeEdit(true);
            var o = G.Objects().FirstOrDefault(x => x.Shape == s);
            if (o == null || s.IsLine) return;
            var r = G.ObjectRect(o);
            var tb = new TextBox
            {
                Text = s.Text ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray,
                FontFamily = new FontFamily(s.FontName ?? "Calibri"), FontSize = Math.Max(4, s.FontSize * 96 / 72 * G.Zoom),
                FontWeight = s.Bold ? FontWeights.Bold : FontWeights.Normal, FontStyle = s.Italic ? FontStyles.Italic : FontStyles.Normal,
                Foreground = new SolidColorBrush(Hex(s.FontColor ?? "000000")), Background = s.Fill == null ? Brushes.White : new SolidColorBrush(Hex(s.Fill)),
                TextAlignment = s.HAlign == "ctr" ? TextAlignment.Center : s.HAlign == "r" ? TextAlignment.Right : TextAlignment.Left,
                VerticalContentAlignment = s.VAlign == "ctr" ? VerticalAlignment.Center : s.VAlign == "b" ? VerticalAlignment.Bottom : VerticalAlignment.Top,
                Width = Math.Max(30, r.Width), Height = Math.Max(22, r.Height), Padding = new Thickness(5 * G.Zoom),
            };
            var layer = Sheet.Overlay;
            Canvas.SetLeft(tb, r.X); Canvas.SetTop(tb, r.Y);
            layer.Children.Add(tb);
            _shapeEditor = tb; _shapeEditing = s;
            G.SetEditingShape(s);
            tb.KeyDown += (x, e) => { if (e.Key == Key.Escape) { e.Handled = true; EndShapeEdit(true); G.Focus(); } };
            tb.LostKeyboardFocus += (x, e) => { if (_shapeEditor == tb) EndShapeEdit(true); };
            tb.Loaded += (x, e) => { tb.Focus(); tb.CaretIndex = tb.Text.Length; };
            StatusMsg.Text = "Type the text. Press Esc or click outside the shape to finish.";
        }

        void EndShapeEdit(bool commit)
        {
            var tb = _shapeEditor; var s = _shapeEditing;
            if (tb == null) return;
            _shapeEditor = null; _shapeEditing = null;
            Sheet.Overlay.Children.Remove(tb);
            G.SetEditingShape(null);
            StatusMsg.Text = "";
            if (commit && s != null && tb.Text != (s.Text ?? "")) ChangeShapes("Typing in Shape", l => s.Text = tb.Text);
        }

        static Color Hex(string h) { try { return (Color)ColorConverter.ConvertFromString("#" + h); } catch { return Colors.Black; } }
        static string ToHex(Color c) => $"{c.R:X2}{c.G:X2}{c.B:X2}";

        // ---------------------------------------------------------------- format
        void ShapeFillColor(FrameworkElement at) => ColorPicker.Show(at, "No Fill", c => ChangeSelectedShape("Shape Fill", s => s.Fill = c.HasValue ? ToHex(c.Value) : null));
        void ShapeOutlineColor(FrameworkElement at) => ColorPicker.Show(at, "No Outline", c => ChangeSelectedShape("Shape Outline", s => s.Line = c.HasValue ? ToHex(c.Value) : null));
        void ShapeFontColor(FrameworkElement at) => ColorPicker.Show(at, "Automatic", c => ChangeSelectedShape("Font Color", s => s.FontColor = c.HasValue ? ToHex(c.Value) : "000000"));

        MenuItem GradientMenu()
        {
            var g = new MenuItem { Header = "Gradient" };
            var cur = SelectedShape;
            g.Items.Add(RB.MI("No Gradient", () => ChangeSelectedShape("Shape Fill", s => s.Gradient = null), null, null, cur?.Gradient == null));
            g.Items.Add(new Separator());
            foreach (var (name, light, angle) in ShapeRenderer.GradientVariations)
            {
                bool l = light; double a = angle;
                var mi = RB.MI(name, () => ChangeSelectedShape("Shape Fill", s => ApplyGradient(s, l, a)), null, null,
                    cur?.Gradient != null && Math.Abs(cur.GradientAngle - a) < 0.5 && (string.Compare(cur.Gradient, cur.Fill, StringComparison.OrdinalIgnoreCase) != 0)
                        && Lum(cur.Gradient) > Lum(cur.Fill) == l);
                var preview = new ShapeModel { Preset = "rect", Fill = "4F81BD", Line = null };
                ApplyGradient(preview, l, a);
                mi.Icon = new System.Windows.Shapes.Rectangle { Width = 16, Height = 16, Fill = ShapeRenderer.FillBrush(preview) };
                g.Items.Add(mi);
            }
            return g;
        }

        static double Lum(string hex) { var c = Hex(hex ?? "000000"); return c.R * 0.3 + c.G * 0.59 + c.B * 0.11; }

        /// <summary>Light variations fade the fill toward white, dark ones toward black; the fill keeps its color at the start.</summary>
        static void ApplyGradient(ShapeModel s, bool light, double angle)
        {
            if (s.Fill == null) s.Fill = "4F81BD";
            s.Gradient = ShapeRenderer.Shade(s.Fill, light, light ? 0.6 : 0.45);
            s.GradientAngle = angle;
        }

        ContextMenu ShapeFillMenu(FrameworkElement at) => RB.Menu(
            RB.MI("Fill Color...", () => ShapeFillColor(at), "IconFillColor"),
            RB.MI("No Fill", () => ChangeSelectedShape("Shape Fill", s => { s.Fill = null; s.Gradient = null; })),
            GradientMenu());

        ContextMenu ShapeEffectsMenu() { var m = new ContextMenu(); foreach (var i in EffectItems()) m.Items.Add(i); return m; }

        static readonly (string Name, string Hex)[] GlowColors = { ("Blue", "4F81BD"), ("Red", "C0504D"), ("Green", "9BBB59"), ("Purple", "8064A2"), ("Aqua", "4BACC6"), ("Orange", "F79646") };
        static readonly (string Name, double Pt)[] Bevels = { ("Relaxed Inset", 4), ("Circle", 6), ("Soft Round", 8), ("Cool Slant", 10), ("Angle", 12) };

        /// <summary>Excel 2007's Shape Effects: shadow, reflection, glow and bevel (3-D).</summary>
        IEnumerable<MenuItem> EffectItems()
        {
            var s = SelectedShape;
            var shadow = new MenuItem { Header = "Shadow" };
            shadow.Items.Add(RB.MI("No Shadow", () => ChangeSelectedShape("Shape Effects", x => x.Shadow = false), null, null, s?.Shadow == false));
            shadow.Items.Add(RB.MI("Offset Diagonal Bottom Right", () => ChangeSelectedShape("Shape Effects", x => x.Shadow = true), null, null, s?.Shadow == true));
            yield return shadow;
            var refl = new MenuItem { Header = "Reflection" };
            refl.Items.Add(RB.MI("No Reflection", () => ChangeSelectedShape("Shape Effects", x => x.Reflection = false), null, null, s?.Reflection == false));
            refl.Items.Add(RB.MI("Half Reflection, touching", () => ChangeSelectedShape("Shape Effects", x => x.Reflection = true), null, null, s?.Reflection == true));
            yield return refl;
            var glow = new MenuItem { Header = "Glow" };
            glow.Items.Add(RB.MI("No Glow", () => ChangeSelectedShape("Shape Effects", x => x.Glow = null), null, null, s?.Glow == null));
            foreach (var size in new[] { 5.0, 8, 11, 18 })
            {
                var sub = new MenuItem { Header = size + " pt glow" };
                foreach (var (name, hex) in GlowColors)
                {
                    string h = hex; double z = size;
                    var mi = RB.MI(name, () => ChangeSelectedShape("Shape Effects", x => { x.Glow = h; x.GlowSize = z; }), null, null,
                        s?.Glow != null && string.Equals(s.Glow, h, StringComparison.OrdinalIgnoreCase) && Math.Abs(s.GlowSize - z) < 0.5);
                    mi.Icon = new System.Windows.Shapes.Rectangle { Width = 14, Height = 14, Fill = new SolidColorBrush(Hex(h)) };
                    sub.Items.Add(mi);
                }
                glow.Items.Add(sub);
            }
            yield return glow;
            var bevel = new MenuItem { Header = "Bevel" };
            bevel.Items.Add(RB.MI("No Bevel", () => ChangeSelectedShape("Shape Effects", x => x.Bevel = 0), null, null, s != null && s.Bevel <= 0));
            foreach (var (name, pt) in Bevels)
            {
                double v = pt;
                bevel.Items.Add(RB.MI(name, () => ChangeSelectedShape("Shape Effects", x => x.Bevel = v), null, null, s != null && Math.Abs(s.Bevel - v) < 0.5));
            }
            yield return bevel;
        }

        MenuItem WeightMenu()
        {
            var w = new MenuItem { Header = "Weight" };
            foreach (var pt in new[] { 0.25, 0.5, 0.75, 1, 1.5, 2.25, 3, 4.5, 6 })
            {
                var v = pt;
                w.Items.Add(RB.MI(v + " pt", () => ChangeSelectedShape("Shape Outline", s => s.LineWidth = v), null, null, SelectedShape != null && Math.Abs(SelectedShape.LineWidth - v) < 0.01));
            }
            w.Items.Add(new Separator());
            w.Items.Add(RB.MI("Dashes", () => ChangeSelectedShape("Shape Outline", s => s.LineDash = !s.LineDash), null, null, SelectedShape?.LineDash == true));
            return w;
        }

        void BringShape(bool front)
        {
            var s = SelectedShape;
            if (s == null) return;
            ChangeShapes(front ? "Bring to Front" : "Send to Back", l => { l.Remove(s); if (front) l.Add(s); else l.Insert(0, s); });
        }

        void AddShapeMenuItems(ItemsControl m, ShapeModel s, FrameworkElement at)
        {
            if (!s.IsLine) m.Items.Add(RB.MI("Edit Text", () => EditShapeText(s), "IconTextBox"));
            m.Items.Add(new Separator());
            if (!s.IsLine) m.Items.Add(RB.MI("Shape Fill...", () => ShapeFillColor(at), "IconFillColor"));
            if (!s.IsLine) m.Items.Add(GradientMenu());
            m.Items.Add(RB.MI("Shape Outline...", () => ShapeOutlineColor(at)));
            m.Items.Add(WeightMenu());
            var effects = new MenuItem { Header = "Shape Effects" };
            foreach (var i in EffectItems()) effects.Items.Add(i);
            m.Items.Add(effects);
            if (s.IsLine)
            {
                m.Items.Add(RB.MI("Arrow at End", () => ChangeSelectedShape("Arrows", x => x.ArrowEnd = !x.ArrowEnd), null, null, s.ArrowEnd));
                m.Items.Add(RB.MI("Arrow at Start", () => ChangeSelectedShape("Arrows", x => x.ArrowStart = !x.ArrowStart), null, null, s.ArrowStart));
            }
            else
            {
                var font = new MenuItem { Header = "Font", Icon = Ico("IconFont") };
                font.Items.Add(RB.MI("Bold", () => ChangeSelectedShape("Bold", x => x.Bold = !x.Bold), null, "Ctrl+B", s.Bold));
                font.Items.Add(RB.MI("Italic", () => ChangeSelectedShape("Italic", x => x.Italic = !x.Italic), null, "Ctrl+I", s.Italic));
                font.Items.Add(RB.MI("Underline", () => ChangeSelectedShape("Underline", x => x.Underline = !x.Underline), null, "Ctrl+U", s.Underline));
                font.Items.Add(new Separator());
                foreach (var size in new[] { 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 36, 48 })
                {
                    var v = size;
                    font.Items.Add(RB.MI(v.ToString(), () => ChangeSelectedShape("Font Size", x => x.FontSize = v), null, null, Math.Abs(s.FontSize - v) < 0.01));
                }
                font.Items.Add(new Separator());
                font.Items.Add(RB.MI("Font Color...", () => ShapeFontColor(at), "IconFontColor"));
                m.Items.Add(font);
                var align = new MenuItem { Header = "Align Text" };
                foreach (var (label, h) in new[] { ("Left", "l"), ("Center", "ctr"), ("Right", "r") })
                    align.Items.Add(RB.MI(label, () => ChangeSelectedShape("Align Text", x => x.HAlign = h), null, null, s.HAlign == h));
                align.Items.Add(new Separator());
                foreach (var (label, v) in new[] { ("Top", "t"), ("Middle", "ctr"), ("Bottom", "b") })
                    align.Items.Add(RB.MI(label, () => ChangeSelectedShape("Align Text", x => x.VAlign = v), null, null, s.VAlign == v));
                m.Items.Add(align);
                var change = new MenuItem { Header = "Change Shape" };
                foreach (var (group, items) in ShapeRenderer.Gallery.Skip(1))
                {
                    var g = new MenuItem { Header = group };
                    foreach (var (preset, name) in items)
                    {
                        var p = preset;
                        g.Items.Add(new MenuItem { Header = name, Icon = new Image { Source = ShapeRenderer.Icon(preset), Width = 16, Height = 16 } }.Also(mi => mi.Click += (x, e) => ChangeSelectedShape("Change Shape", sh => sh.Preset = p)));
                    }
                    change.Items.Add(g);
                }
                m.Items.Add(change);
            }
            var rotate = new MenuItem { Header = "Rotate", Icon = Ico("IconRotate") };
            rotate.Items.Add(RB.MI("Rotate Right 90°", () => ChangeSelectedShape("Rotate", x => x.Rotation = (x.Rotation + 90) % 360)));
            rotate.Items.Add(RB.MI("Rotate Left 90°", () => ChangeSelectedShape("Rotate", x => x.Rotation = (x.Rotation + 270) % 360)));
            rotate.Items.Add(RB.MI("Flip Vertical", () => ChangeSelectedShape("Flip", x => x.FlipV = !x.FlipV)));
            rotate.Items.Add(RB.MI("Flip Horizontal", () => ChangeSelectedShape("Flip", x => x.FlipH = !x.FlipH)));
            m.Items.Add(rotate);
            m.Items.Add(new Separator());
            m.Items.Add(RB.MI("Bring to Front", () => BringShape(true)));
            m.Items.Add(RB.MI("Send to Back", () => BringShape(false)));
            m.Items.Add(new Separator());
            m.Items.Add(RB.MI("Delete", DeleteSelectedObject, "IconDelete", "Del"));
        }

        // ---------------------------------------------------------------- Drawing Tools > Format
        FrameworkElement _shapeFillBtn, _shapeLineBtn;

        void BuildShapeTabs()
        {
            var color = Color.FromRgb(0xE3, 0x9C, 0x3A);
            _shapeFillBtn = RB.Large("IconFillColor", "Shape\nFill", null, "Fill the selected shape with a solid color or gradient.", () => ShapeFillMenu(_shapeFillBtn));
            _shapeLineBtn = RB.Large("IconBorders", "Shape\nOutline", null, "Specify the color, width, and line style for the outline of the selected shape.", () => { var m = new ContextMenu(); m.Items.Add(RB.MI("Outline Color...", () => ShapeOutlineColor(_shapeLineBtn))); m.Items.Add(WeightMenu()); return m; });
            var format = new RibbonTab("Format") { ContextGroup = DrawingTools, ContextColor = color, Visible = false }
                .Add(RB.Group("Insert Shapes", null,
                    RB.Large("IconShapes", "Shapes", null, "Insert ready-made shapes.", ShapesMenu),
                    RB.Large("IconTextBox", "Text\nBox", () => BeginDrawShape("rect", true), "Draw a text box on the sheet.")))
                .Add(RB.Group("Shape Styles", null,
                    _shapeFillBtn, _shapeLineBtn,
                    RB.Large("IconShapeEffects", "Shape\nEffects", null, "Apply a visual effect to the selected shape, such as shadow, reflection, glow or bevel.", ShapeEffectsMenu),
                    RB.Large("IconTextBox", "Edit\nText", () => { if (SelectedShape is ShapeModel s) EditShapeText(s); }, "Type text in the selected shape.")))
                .Add(RB.Group("Arrange", null,
                    RB.Stack(
                        RB.Small("IconMoveUp", "Bring to Front", () => BringShape(true), "Bring the selected object in front of all other objects."),
                        RB.Small("IconMoveDown", "Send to Back", () => BringShape(false), "Send the selected object behind all other objects."),
                        RB.Small("IconRotate", "Rotate", null, "Rotate or flip the selected object.", () => RB.Menu(
                            RB.MI("Rotate Right 90°", () => ChangeSelectedShape("Rotate", x => x.Rotation = (x.Rotation + 90) % 360)),
                            RB.MI("Rotate Left 90°", () => ChangeSelectedShape("Rotate", x => x.Rotation = (x.Rotation + 270) % 360)),
                            RB.MI("Flip Vertical", () => ChangeSelectedShape("Flip", x => x.FlipV = !x.FlipV)),
                            RB.MI("Flip Horizontal", () => ChangeSelectedShape("Flip", x => x.FlipH = !x.FlipH)))))))
                .Add(RB.Group("Size", null,
                    RB.Large("IconSize", "Size", () => ShapeSizeDialog(), "Set the height and width of the selected shape.")));
            Ribbon.AddTab(format);
        }

        void SyncShapeUi()
        {
            if (Ribbon == null) return;
            Ribbon.SetContextVisible(DrawingTools, SelectedShape != null);
        }

        void ShapeSizeDialog()
        {
            var s = SelectedShape;
            if (s == null) return;
            double toIn(double px) => Math.Round(px / 96, 2);
            var t = TextDialog.Ask(this, "Size", "Height and width in inches (for example 1.5 x 2):", $"{toIn(s.Height)} x {toIn(s.Width)}");
            if (string.IsNullOrWhiteSpace(t)) return;
            var parts = t.ToLowerInvariant().Split('x', '*', ',');
            if (parts.Length != 2 || !double.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var h) || !double.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var w))
            {
                VistaDialog.Show(this, "Type the height and the width, for example 1.5 x 2.", "Size", MessageBoxButton.OK, DlgIcon.Warning);
                return;
            }
            ChangeSelectedShape("Size", x => { x.Height = Math.Clamp(h, 0, 50) * 96; x.Width = Math.Clamp(w, 0, 50) * 96; });
        }
    }

    static class MenuItemExt
    {
        public static MenuItem Also(this MenuItem m, Action<MenuItem> a) { a(m); return m; }
    }
}
