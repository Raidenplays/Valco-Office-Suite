// Pictures and shapes outside the text flow: Behind Text and In Front of Text (Word 2007's Text Wrapping).
// The document holds a zero-size FloatAnchor at the start of the paragraph the picture belongs to; the
// picture itself sits on the FloatBack canvas (under the text, tables and their shading) or the
// FloatFront canvas (over the text). It moves with its paragraph, like Word's "Move object with text".
//   ColX = distance from the left edge of the text column, DY = distance from the top of the anchor's line.
// Saved in .docx as <wp:anchor> with <wp:wrapNone/> and behindDoc; printed and exported to PDF by DecoratedPaginator.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace ValcoWord
{
    public class FloatAnchor : FrameworkElement
    {
        public Image Img;
        public double ColX, DY;
        public bool Behind;
        public FloatAnchor() { Width = 0; Height = 0; Focusable = false; }

        public static InlineUIContainer Wrap(FloatAnchor fa, TextPointer at = null)
        {
            var c = at == null ? new InlineUIContainer(fa) : new InlineUIContainer(fa, at);
            c.BaselineAlignment = BaselineAlignment.Top;
            return c;
        }
    }

    public partial class MainWindow
    {
        FloatAnchor _fDrag;
        Point _fStart;
        double _fOrigX, _fOrigY;
        bool _fMoved, _fPositioning, _fixingSel;

        static TextPointer SkipAnchors(TextPointer p)
        {
            for (int guard = 0; guard < 8; guard++)
            {
                var fwd = p.GetAdjacentElement(LogicalDirection.Forward);
                if (fwd is InlineUIContainer c && c.Child is FloatAnchor) { p = c.ElementEnd; continue; }
                if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.ElementStart && fwd is Run r && r.Text.Length == 0) { p = r.ElementEnd; continue; }
                break;
            }
            return p;
        }

        void InitFloats()
        {
            Editor.TextChanged += (o, e) => _floatCache = null;
            // a selection that starts at the paragraph start would take the floating picture's anchor with it
            // (and typing would delete the picture): start it after the anchor instead
            Editor.SelectionChanged += (o, e) =>
            {
                var sel = Editor.Selection;
                if (sel.IsEmpty || _fixingSel || Floats().Count == 0) return;
                _fixingSel = true;
                try
                {
                    var start = SkipAnchors(sel.Start);
                    var end = sel.End;
                    if (start.CompareTo(sel.Start) != 0 && start.CompareTo(end) < 0)
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            // after the current edit has finished, and only if the selection is still the same
                            try { if (Editor.Selection.End.CompareTo(end) == 0) { _fixingSel = true; Editor.Selection.Select(start, end); } }
                            catch (Exception ex) { LogQuiet(ex); }
                            finally { _fixingSel = false; }
                        }), System.Windows.Threading.DispatcherPriority.Input);
                }
                catch (Exception ex) { LogQuiet(ex); }
                finally { _fixingSel = false; }
            };
            Editor.LayoutUpdated += (o, e) => PositionFloats();
            Editor.PreviewMouseMove += (o, e) =>
            {
                if (_fDrag == null) return;
                var p = e.GetPosition(PageGrid);
                double dx = p.X - _fStart.X, dy = p.Y - _fStart.Y;
                if (!_fMoved && Math.Abs(dx) < 3 && Math.Abs(dy) < 3) return;
                _fMoved = true;
                _fDrag.ColX = _fOrigX + dx;
                _fDrag.DY = _fOrigY + dy;
                PositionFloats();
                e.Handled = true;
            };
            Editor.PreviewMouseLeftButtonUp += (o, e) =>
            {
                if (_fDrag == null) return;
                if (_fMoved) MarkDirty();
                _fDrag = null;
                Editor.ReleaseMouseCapture();
                e.Handled = true;
            };
            Editor.PreviewMouseRightButtonDown += (o, e) =>
            {
                var fa = FloatHit(e.GetPosition(Editor));
                if (fa == null) return;
                SelectFloat(fa);
                var m = new ContextMenu();
                m.Items.Add(RB.MI("Cu_t", () => { CopyFloat(fa); DeleteFloat(fa); }, "IconCut"));
                m.Items.Add(RB.MI("_Copy", () => CopyFloat(fa), "IconCopy"));
                m.Items.Add(RB.MI("_Delete", () => DeleteFloat(fa), "IconDelete"));
                m.Items.Add(new Separator());
                m.Items.Add(RB.MI("Picture _Size...", () => PictureSize(fa.Img), "IconPicture"));
                var wrap = RB.MI("Text _Wrapping", null, "IconWrap");
                foreach (var it in WrapItems()) wrap.Items.Add(it);
                m.Items.Add(wrap);
                m.Items.Add(RB.MI("Bring to Fron_t", () => WrapPicture("front"), null, null, !fa.Behind));
                m.Items.Add(RB.MI("Send to Bac_k", () => WrapPicture("behind"), null, null, fa.Behind));
                m.PlacementTarget = Editor;
                m.IsOpen = true;
                e.Handled = true;
            };
        }

        List<FloatAnchor> _floatCache;
        FlowDocument _floatDoc;

        /// <summary>The document's floating-picture anchors (rescanned only when the text changes).</summary>
        List<FloatAnchor> Floats()
        {
            if (_floatCache == null || _floatDoc != Editor.Document) { _floatCache = ScanFloats().ToList(); _floatDoc = Editor.Document; }
            return _floatCache;
        }

        IEnumerable<FloatAnchor> ScanFloats()
        {
            foreach (var b in Fmt.AllBlocks(Editor.Document.Blocks))
                if (b is Paragraph p)
                    foreach (var i in Fmt.Descendants(p))
                        if (i is InlineUIContainer c && c.Child is FloatAnchor fa) yield return fa;
        }

        bool IsFloating(Image img) => img != null && (img.Parent == FloatBack || img.Parent == FloatFront);
        FloatAnchor AnchorOf(Image img) => img == null ? null : Floats().FirstOrDefault(f => f.Img == img);

        /// <summary>Left edge of the text column, in page coordinates.</summary>
        double ColumnLeft() => Editor.TranslatePoint(new Point(0, 0), PageGrid).X;

        /// <summary>Puts every floating picture on its layer, next to its anchor; drops pictures whose anchor was deleted.</summary>
        void PositionFloats()
        {
            try { PositionFloatsCore(); } catch (Exception ex) { _fPositioning = false; LogQuiet(ex); }
        }

        void PositionFloatsCore()
        {
            if (_fPositioning) return;
            _fPositioning = true;
            try
            {
                var live = new HashSet<Image>();
                bool any = false;
                foreach (var fa in Floats())
                {
                    any = true;
                    var img = fa.Img;
                    if (img == null) continue;
                    live.Add(img);
                    var layer = fa.Behind ? FloatBack : FloatFront;
                    if (img.Parent != layer)
                    {
                        (img.Parent as Panel)?.Children.Remove(img);
                        if (img.Parent != null) continue;
                        // still held by the text box's layout (e.g. just undone); try again on the next pass
                        if (VisualTreeHelper.GetParent(img) != null) { Dispatcher.BeginInvoke(new Action(PositionFloats), System.Windows.Threading.DispatcherPriority.Background); continue; }
                        try { layer.Children.Add(img); } catch { continue; }
                    }
                    if (!fa.IsVisible) { if (img.Visibility != Visibility.Collapsed) img.Visibility = Visibility.Collapsed; continue; }
                    if (img.Visibility != Visibility.Visible) img.Visibility = Visibility.Visible;
                    var a = fa.TranslatePoint(new Point(0, 0), PageGrid);
                    double x = Math.Round(ColumnLeft() + fa.ColX), y = Math.Round(a.Y + fa.DY);
                    if (Canvas.GetLeft(img) != x) Canvas.SetLeft(img, x);
                    if (Canvas.GetTop(img) != y) Canvas.SetTop(img, y);
                }
                if (!any && FloatBack.Children.Count == 0 && FloatFront.Children.Count == 0) return;
                foreach (var layer in new[] { FloatBack, FloatFront })
                    foreach (var img in layer.Children.OfType<Image>().Where(i => !live.Contains(i)).ToList())
                    {
                        if (_selectedImage == img) RemoveImageAdorner();
                        layer.Children.Remove(img);
                    }
            }
            finally { _fPositioning = false; }
        }

        /// <summary>The floating picture under a point (Editor coordinates). Pictures behind text only count where there's no text, or when already selected.</summary>
        FloatAnchor FloatHit(Point ptInEditor)
        {
            var p = Editor.TranslatePoint(ptInEditor, PageGrid);
            bool InIt(FloatAnchor fa)
            {
                var img = fa.Img;
                if (img == null || img.Visibility != Visibility.Visible) return false;
                return new Rect(Canvas.GetLeft(img), Canvas.GetTop(img), img.ActualWidth, img.ActualHeight).Contains(p);
            }
            var all = Floats().Where(f => f.Img != null).ToList();
            var front = all.Where(f => !f.Behind).Reverse().FirstOrDefault(InIt);
            if (front != null) return front;
            var behind = all.Where(f => f.Behind).Reverse().FirstOrDefault(InIt);
            if (behind == null) return null;
            if (Editor.GetPositionFromPoint(ptInEditor, false) == null) return behind; // text on top of it gets the click
            return null;
        }

        /// <summary>Called first from the editor's mouse-down: selects and starts dragging a floating picture.</summary>
        bool FloatMouseDown(MouseButtonEventArgs e)
        {
            var fa = FloatHit(e.GetPosition(Editor));
            if (fa == null)
            {
                if (IsFloating(_selectedImage)) RemoveImageAdorner();
                return false;
            }
            SelectFloat(fa);
            if (e.ClickCount == 2) { PictureSize(fa.Img); return true; }
            _fDrag = fa;
            _fStart = e.GetPosition(PageGrid);
            _fOrigX = fa.ColX; _fOrigY = fa.DY; _fMoved = false;
            Editor.CaptureMouse();
            return true;
        }

        void SelectFloat(FloatAnchor fa)
        {
            if (_selectedImage != fa.Img) RemoveImageAdorner();
            ShowImageAdorner(fa.Img);
            Editor.Focus();
            UpdateContextualTabs();
        }

        /// <summary>Delete, and the arrow keys to nudge (Ctrl for 1 pixel), while a floating picture is selected.</summary>
        bool FloatKey(KeyEventArgs e)
        {
            if (!IsFloating(_selectedImage)) return false;
            var fa = AnchorOf(_selectedImage);
            if (fa == null) return false;
            double step = (Keyboard.Modifiers & ModifierKeys.Control) != 0 ? 1 : 8;
            switch (e.Key)
            {
                case Key.Delete: case Key.Back: DeleteFloat(fa); return true;
                case Key.Left: fa.ColX -= step; break;
                case Key.Right: fa.ColX += step; break;
                case Key.Up: fa.DY -= step; break;
                case Key.Down: fa.DY += step; break;
                case Key.Escape: RemoveImageAdorner(); UpdateContextualTabs(); return true;
                default: return false;
            }
            PositionFloats();
            MarkDirty();
            return true;
        }

        void DeleteFloat(FloatAnchor fa)
        {
            RemoveImageAdorner();
            (fa.Img?.Parent as Panel)?.Children.Remove(fa.Img);
            if (fa.Parent is InlineUIContainer c) c.SiblingInlines.Remove(c);
            fa.Img = null;
            _floatCache = null;
            MarkDirty(); ScheduleLayout(); UpdateContextualTabs();
        }

        void CopyFloat(FloatAnchor fa)
        {
            if (fa.Img?.Source is System.Windows.Media.Imaging.BitmapSource bs) Clipboard.SetImage(bs);
        }

        Image CopyImage(Image old)
        {
            var img = new Image
            {
                Source = old.Source, Width = old.Width, Height = old.Height, Stretch = old.Stretch, Tag = old.Tag,
                Effect = old.Effect, Opacity = old.Opacity, RenderTransform = old.RenderTransform, RenderTransformOrigin = old.RenderTransformOrigin,
                SnapsToDevicePixels = old.SnapsToDevicePixels,
            };
            if (double.IsNaN(img.Width)) img.Width = old.ActualWidth;
            if (double.IsNaN(img.Height)) img.Height = old.ActualHeight;
            RenderOptions.SetBitmapScalingMode(img, RenderOptions.GetBitmapScalingMode(old));
            if (PicStates.TryGetValue(old, out var st)) PicStates.AddOrUpdate(img, st);
            return img;
        }

        IEnumerable<MenuItem> WrapItems()
        {
            string cur = _selectedImage == null ? null
                : IsFloating(_selectedImage) ? (AnchorOf(_selectedImage)?.Behind == true ? "behind" : "front")
                : Fmt.Ancestor<Floater>(_selectedImage.Parent as TextElement) is Floater f ? (f.HorizontalAlignment == HorizontalAlignment.Right ? "right" : "left")
                : "inline";
            yield return RB.MI("In Line with Text", () => WrapPicture("inline"), "IconWrap", null, cur == "inline");
            yield return RB.MI("Square — Left (text wraps on the right)", () => WrapPicture("left"), "IconWrap", null, cur == "left");
            yield return RB.MI("Square — Right (text wraps on the left)", () => WrapPicture("right"), "IconWrap", null, cur == "right");
            yield return RB.MI("Behind Text", () => WrapPicture("behind"), "IconWrap", null, cur == "behind");
            yield return RB.MI("In Front of Text", () => WrapPicture("front"), "IconWrap", null, cur == "front");
            yield return RB.MI("Top and Bottom (centred on its own line)", () => { WrapPicture("inline"); AlignPicture(TextAlignment.Center); }, "IconWrap");
        }

        /// <summary>Changes how the selected picture sits in the text: inline, left, right, behind or front.</summary>
        void WrapPicture(string mode)
        {
            var img = _selectedImage;
            if (img == null) { Flash("Click a picture first."); return; }
            Point? was = null;
            try { if (img.IsVisible) was = img.TranslatePoint(new Point(0, 0), PageGrid); } catch { }
            RemoveImageAdorner();
            Editor.BeginChange();
            TextPointer pos;
            var parent = img.Parent;
            if (parent is Panel layer)
            {
                var old = AnchorOf(img);
                layer.Children.Remove(img);
                if (old?.Parent is InlineUIContainer oc) { pos = oc.ElementStart; oc.SiblingInlines.Remove(oc); old.Img = null; }
                else pos = Editor.CaretPosition;
            }
            else if (parent is InlineUIContainer iuc)
            {
                pos = iuc.ElementStart;
                iuc.Child = null;
                iuc.SiblingInlines.Remove(iuc);
            }
            else if (parent is BlockUIContainer buc)
            {
                var fl = Fmt.Ancestor<Floater>(buc);
                pos = fl != null ? fl.ElementStart : buc.ElementStart;
                buc.Child = null;
                if (fl != null) fl.SiblingInlines.Remove(fl);
                else buc.SiblingBlocks.Remove(buc);
            }
            else pos = Editor.CaretPosition;
            pos = pos.GetInsertionPosition(LogicalDirection.Forward);

            FloatAnchor fa = null;
            switch (mode)
            {
                case "left":
                case "right":
                    var side = mode == "left" ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                    double w = double.IsNaN(img.Width) ? img.ActualWidth : img.Width;
                    new Floater(new BlockUIContainer(img), pos) { HorizontalAlignment = side, Width = w + 8, Padding = new Thickness(side == HorizontalAlignment.Left ? 0 : 8, 0, side == HorizontalAlignment.Left ? 8 : 0, 4), Tag = "Wrap" };
                    break;
                case "behind":
                case "front":
                    // anchor at the start of the paragraph, like Word
                    var para = pos.Paragraph;
                    var at = para != null ? para.ContentStart.GetInsertionPosition(LogicalDirection.Forward) : pos;
                    // the text box keeps the old picture as a visual child until its next layout, so the layer gets a copy
                    if (!(parent is Panel)) img = CopyImage(img);
                    fa = new FloatAnchor { Img = img, Behind = mode == "behind" };
                    FloatAnchor.Wrap(fa, at);
                    break;
                default:
                    var c = new InlineUIContainer(img, pos);
                    Editor.CaretPosition = c.ElementEnd;
                    break;
            }
            Editor.EndChange();
            _floatCache = null;
            MarkDirty(); ScheduleLayout();
            if (fa == null) { Dispatcher.BeginInvoke(new Action(() => { if (img.IsLoaded) SelectImage(img); }), System.Windows.Threading.DispatcherPriority.Loaded); return; }

            // keep the picture where it was on the page
            Editor.UpdateLayout();
            try
            {
                var a = fa.TranslatePoint(new Point(0, 0), PageGrid);
                if (was != null) { fa.ColX = was.Value.X - ColumnLeft(); fa.DY = was.Value.Y - a.Y; }
            }
            catch { }
            PositionFloats();
            Dispatcher.BeginInvoke(new Action(() => SelectFloat(fa)), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }
}
