// Print Layout with real pages: each page is its own sheet with a gap of workspace between them, and
// paragraphs and tables that would run across the bottom of a page move to the top of the next one
// (like Word). The editor is still one long text box: a block is moved down by adding to its top
// margin. Those additions are layout only: they're made with undo switched off, and PageGaps gives
// writers the block's real spacing, so they never reach the saved file or Ctrl+Z.
// Also fits tables that are wider than the text column back inside the margins.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ValcoWord
{
    /// <summary>The spacing a block really has, without the space added to move it to the next page.</summary>
    public static class PageGaps
    {
        internal class Rec { public double OrigTop, SetTop; }
        internal static readonly Dictionary<Block, Rec> Map = new Dictionary<Block, Rec>();
        /// <summary>Every page-move spacing ever applied (set → original): a paragraph split with Enter, or brought back by
        /// undo, can carry one of these values without being in Map.</summary>
        internal static readonly Dictionary<double, double> Applied = new Dictionary<double, double>();
        public static double Top(Block b)
        {
            if (b == null) return 0;
            if (Map.TryGetValue(b, out var r) && Math.Abs(b.Margin.Top - r.SetTop) < 0.01) return r.OrigTop;
            return Applied.TryGetValue(Math.Round(b.Margin.Top, 3), out var o) ? o : b.Margin.Top;
        }
    }

    /// <summary>Table alignment on the page (Word's Table Properties → Alignment): "left", "center" or "right".</summary>
    public static class TableAlign
    {
        public static readonly DependencyProperty AlignProperty = DependencyProperty.RegisterAttached("Align", typeof(string), typeof(TableAlign), new PropertyMetadata("left"));
        public static string Get(Table t) => (string)t.GetValue(AlignProperty) ?? "left";
        public static void Set(Table t, string v) => t.SetValue(AlignProperty, v);
        static readonly DependencyProperty IndentProperty = DependencyProperty.RegisterAttached("Indent", typeof(double), typeof(TableAlign), new PropertyMetadata(0.0));
        /// <summary>The table's own indent from the left margin (its Margin.Left holds the centring offset while aligned).</summary>
        public static double Indent(Table t) => Get(t) == "left" ? (double.IsNaN(t.Margin.Left) ? 0 : t.Margin.Left) : (double)t.GetValue(IndentProperty);
        public static void SetIndent(Table t, double v) => t.SetValue(IndentProperty, v);
        public static double Width(Table t) => t.Columns.Where(c => c.Width.IsAbsolute).Sum(c => c.Width.Value);
    }

    public partial class MainWindow
    {
        const double PageGapPx = 18;

        /// <summary>Centred and right-aligned tables: their left margin is worked out from the column width.</summary>
        void AlignTables()
        {
            double col = Editor.ActualWidth > 0 ? Editor.ActualWidth : _page.BodyWidthPx;
            var changes = new List<(Table T, double Left)>();
            foreach (var t in Editor.Document.Blocks.OfType<Table>())
            {
                var a = TableAlign.Get(t);
                if (a == "left") continue;
                double w = TableAlign.Width(t) + 2;
                double left = Math.Max(0, a == "center" ? (col - w) / 2 : col - w);
                if (double.IsNaN(t.Margin.Left) || Math.Abs(t.Margin.Left - left) > 0.5) changes.Add((t, Math.Round(left)));
            }
            if (changes.Count == 0) return;
            WithoutUndo(() => { foreach (var (t, left) in changes) t.Margin = new Thickness(left, t.Margin.Top, t.Margin.Right, t.Margin.Bottom); });
        }

        /// <summary>Word 2007's Table Properties: alignment, indent and the current column's width.</summary>
        void TablePropertiesDialog()
        {
            var cur = CurrentCell(); if (cur == null) { Flash("Click in a table first."); return; }
            var (t, _, _, _, colIdx) = cur.Value;
            var d = new DialogBase(this, "Table Properties", 380);
            string align = TableAlign.Get(t);
            RadioButton R(string label, string val) { var r = new RadioButton { Content = label, IsChecked = align == val, Margin = new Thickness(0, 0, 14, 0), GroupName = "talign" }; return r; }
            var left = R("_Left", "left"); var center = R("_Center", "center"); var right = R("_Right", "right");
            var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(left); row.Children.Add(center); row.Children.Add(right);
            var indent = D.Box(D.In(TableAlign.Indent(t) / 96).TrimEnd('"'), 60);
            void Sync() => indent.IsEnabled = left.IsChecked == true;
            foreach (var r in new[] { left, center, right }) r.Click += (s, e) => Sync();
            Sync();
            while (t.Columns.Count <= colIdx) t.Columns.Add(new TableColumn { Width = new GridLength(96) });
            var cw = t.Columns[colIdx].Width;
            var width = D.Box(D.In((cw.IsAbsolute ? cw.Value : 96) / 96).TrimEnd('"'), 60);
            var form = D.Form(("Alignment:", row), ("Indent from left (in):", indent), ($"Column {colIdx + 1} width (in):", width));
            d.Content = UI.DialogLayout(form, UI.Strip(UI.Btn("OK", (s, e) => d.DialogResult = true, true), UI.Btn("Cancel", null, false, true)));
            if (d.ShowDialog() != true) return;
            Editor.BeginChange();
            try
            {
                string a = center.IsChecked == true ? "center" : right.IsChecked == true ? "right" : "left";
                if (a == "left")
                {
                    double ind = Math.Max(0, (D.ParseNum(indent.Text) ?? 0) * 96);
                    TableAlign.Set(t, "left");
                    t.Margin = new Thickness(ind, t.Margin.Top, t.Margin.Right, t.Margin.Bottom);
                }
                else
                {
                    if (TableAlign.Get(t) == "left") TableAlign.SetIndent(t, double.IsNaN(t.Margin.Left) ? 0 : t.Margin.Left);
                    TableAlign.Set(t, a);
                }
                var v = D.ParseNum(width.Text);
                if (v != null && v > 0.1 && v < 20) t.Columns[colIdx].Width = new GridLength(v.Value * 96);
            }
            finally { Editor.EndChange(); }
            AlignTables();
            MarkDirty(); ScheduleLayout();
        }

        /// <summary>Home → Center/Align Right with the whole table selected aligns the table, like Word.</summary>
        bool AlignSelectedTable(TextAlignment a)
        {
            var sel = Editor.Selection;
            var t = Fmt.AncestorAt<Table>(sel.Start);
            if (t == null || Fmt.Ancestor<TableCell>(t) != null) return false;
            if (sel.Start.CompareTo(t.ContentStart.GetInsertionPosition(LogicalDirection.Forward)) > 0 || sel.End.CompareTo(t.ContentEnd.GetInsertionPosition(LogicalDirection.Backward)) < 0) return false;
            Editor.BeginChange();
            try
            {
                double ind = TableAlign.Indent(t);
                if (a == TextAlignment.Left) { TableAlign.Set(t, "left"); t.Margin = new Thickness(ind, t.Margin.Top, t.Margin.Right, t.Margin.Bottom); }
                else { if (TableAlign.Get(t) == "left") TableAlign.SetIndent(t, ind); TableAlign.Set(t, a == TextAlignment.Center ? "center" : "right"); }
            }
            finally { Editor.EndChange(); }
            AlignTables();
            MarkDirty(); ScheduleLayout();
            return true;
        }
        bool _paginating;

        /// <summary>Height from one page's body to the next (body + bottom margin + gap + top margin).</summary>
        double PagePitch => _page.BodyHeightPx + _page.MarginBottom * 96 + PageGapPx + _page.MarginTop * 96;
        double SheetHeight => _page.MarginTop * 96 + _page.BodyHeightPx + _page.MarginBottom * 96;
        bool RealPages => _view == "print";

        // ---- undo off while moving blocks (WPF clears the undo history on changes made outside an edit otherwise)
        static object UndoManagerOf(RichTextBox box)
        {
            const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
            try
            {
                // the text container's own undo manager (the one that records edits to this document)
                var tc = typeof(FlowDocument).GetProperty("TextContainer", F)?.GetValue(box.Document);
                var um = tc?.GetType().GetProperty("UndoManager", F)?.GetValue(tc);
                if (um != null) return um;
            }
            catch { }
            try
            {
                var t = typeof(RichTextBox).Assembly.GetType("MS.Internal.Documents.UndoManager");
                return t?.GetMethod("GetUndoManager", BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, new object[] { box });
            }
            catch { return null; }
        }

        bool WithoutUndo(Action a)
        {
            var um = UndoManagerOf(Editor);
            var en = um?.GetType().GetProperty("IsEnabled", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
            bool was = false, off = false;
            try { if (en != null) { was = (bool)en.GetValue(um); en.SetValue(um, false); off = true; } } catch { off = false; }
            if (!off && Editor.CanUndo) return false; // can't switch undo off: leave the document alone rather than lose Ctrl+Z
            _paginating = true;
            try { a(); }
            catch (Exception ex) { LogQuiet(ex); return false; }
            finally
            {
                _paginating = false;
                if (off) try { en.SetValue(um, was); } catch { }
            }
            return true;
        }

        static void LogQuiet(Exception ex)
        {
            try
            {
                var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Valco", "Word");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "errors.log"), $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} (handled)\n{ex}\n\n");
            }
            catch { }
        }

        /// <summary>Paragraphs (outside tables) and top-level tables, in document order: the blocks that move to the next page.</summary>
        IEnumerable<Block> PageUnits(BlockCollection blocks)
        {
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case Paragraph p: yield return p; break;
                    case Table t: yield return t; break;
                    case List l: foreach (var li in l.ListItems) foreach (var x in PageUnits(li.Blocks)) yield return x; break;
                    case Section s: foreach (var x in PageUnits(s.Blocks)) yield return x; break;
                    default: yield return b; break;
                }
            }
        }

        static (double Top, double Bottom)? Extent(Block b)
        {
            var r1 = b.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            var r2 = b.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            if (r1.IsEmpty || r2.IsEmpty) return null;
            double top = r1.Top, bottom = Math.Max(r1.Bottom, r2.Bottom);
            if (b is Table) { top -= 4; bottom += 4; } // cell padding and borders
            return (top, bottom);
        }

        void RestorePageGaps()
        {
            if (PageGaps.Applied.Count > 0)
                foreach (var b in PageUnits(Editor.Document.Blocks))
                {
                    if (PageGaps.Map.ContainsKey(b)) continue;
                    double top = Math.Round(b.Margin.Top, 3);
                    if (PageGaps.Applied.TryGetValue(top, out var orig))
                        b.Margin = new Thickness(b.Margin.Left, orig, b.Margin.Right, b.Margin.Bottom);
                }
            foreach (var kv in PageGaps.Map.ToList())
            {
                var b = kv.Key;
                if (Math.Abs(b.Margin.Top - kv.Value.SetTop) < 0.01)
                    b.Margin = new Thickness(b.Margin.Left, kv.Value.OrigTop, b.Margin.Right, b.Margin.Bottom);
            }
            PageGaps.Map.Clear();
        }

        /// <summary>Tables wider than the text column are narrowed proportionally so their right edge isn't cut off.</summary>
        void FitTables()
        {
            double col = Editor.ActualWidth > 0 ? Editor.ActualWidth : _page.BodyWidthPx;
            foreach (var t in Editor.Document.Blocks.OfType<Table>().Concat(Fmt.AllBlocks(Editor.Document.Blocks).OfType<Table>()).Distinct())
            {
                if (Fmt.Ancestor<TableCell>(t) != null) continue;
                var cols = t.Columns;
                if (cols.Count == 0 || cols.Any(c => !c.Width.IsAbsolute)) continue;
                double indent = TableAlign.Get(t) == "left" ? (double.IsNaN(t.Margin.Left) ? 0 : Math.Max(0, t.Margin.Left)) : 0;
                double avail = col - indent - 2, sum = cols.Sum(c => c.Width.Value);
                if (sum <= avail + 0.5 || avail < 40) continue;
                double k = avail / sum;
                foreach (var c in cols) c.Width = new GridLength(Math.Max(10, Math.Floor(c.Width.Value * k)));
            }
        }

        /// <summary>Lays the document out on pages; returns false when it couldn't (UpdatePages then uses the continuous layout).</summary>
        bool PaginateWithGaps()
        {
            try { return PaginateCore(); }
            catch (Exception ex) { LogQuiet(ex); try { WithoutUndo(RestorePageGaps); } catch { } return false; }
        }

        bool PaginateCore()
        {
            if (!RealPages) { if (PageGaps.Map.Count > 0) WithoutUndo(RestorePageGaps); AlignTables(); return false; }
            double bodyH = _page.BodyHeightPx, P = PagePitch;
            var manualStarts = new HashSet<int>();
            bool ok = WithoutUndo(() =>
            {
                RestorePageGaps();
                FitTables();
                AlignTablesNow();
                Editor.UpdateLayout();
                var units = PageUnits(Editor.Document.Blocks).ToList();
                var ext = units.Select(Extent).ToList();
                double shift = 0;
                var pushes = new List<(Block B, double D)>();
                for (int i = 0; i < units.Count; i++)
                {
                    var e = ext[i];
                    if (e == null) continue;
                    var b = units[i];
                    double t = e.Value.Top + shift, bt = e.Value.Bottom + shift, h = bt - t;
                    int k = (int)Math.Floor((t + 0.5) / P);
                    double pageTop = k * P, pageEnd = pageTop + bodyH;
                    double d = 0;
                    if (b.BreakPageBefore && t > pageTop + 1) { d = (k + 1) * P - t; manualStarts.Add(k + 1); }
                    else if (t > pageEnd - 0.5) d = (k + 1) * P - t; // starts in the gap
                    else if (bt > pageEnd + 0.5 && h <= bodyH && t > pageTop + 1) d = (k + 1) * P - t; // runs past the bottom: next page
                    if (d > 0.5) { pushes.Add((b, d)); shift += d; }
                }
                foreach (var (b, d) in pushes)
                {
                    double orig = b.Margin.Top;
                    double prevBottom = b.PreviousBlock?.Margin.Bottom ?? 0;
                    if (double.IsNaN(orig)) orig = 0;
                    if (double.IsNaN(prevBottom)) prevBottom = 0;
                    double set = Math.Round(Math.Max(orig, prevBottom) + d, 3) + 0.0007; // adjacent margins collapse, so start from the larger; the odd fraction marks it as ours
                    b.Margin = new Thickness(b.Margin.Left, set, b.Margin.Right, b.Margin.Bottom);
                    PageGaps.Map[b] = new PageGaps.Rec { OrigTop = orig, SetTop = set };
                    if (PageGaps.Applied.Count > 2000) PageGaps.Applied.Clear();
                    PageGaps.Applied[Math.Round(set, 3)] = orig;
                }
                Editor.UpdateLayout();
            });
            if (!ok) return false;

            var endRect = Editor.Document.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            double bottom = endRect.IsEmpty ? 0 : endRect.Bottom;
            int pages = Math.Max(1, (int)Math.Floor(Math.Max(0, bottom - 1) / P) + 1);
            _boundaries.Clear();
            for (int k = 1; k < pages; k++) _boundaries.Add((k * P, manualStarts.Contains(k)));
            _pageCount = pages;
            double minH = (pages - 1) * P + bodyH;
            if (Math.Abs(Editor.MinHeight - minH) > 0.5) Editor.MinHeight = minH;
            return true;
        }

        void AlignTablesNow()
        {
            double col = Editor.ActualWidth > 0 ? Editor.ActualWidth : _page.BodyWidthPx;
            foreach (var t in Editor.Document.Blocks.OfType<Table>())
            {
                var a = TableAlign.Get(t);
                if (a == "left") continue;
                double w = TableAlign.Width(t) + 2, left = Math.Round(Math.Max(0, a == "center" ? (col - w) / 2 : col - w));
                if (double.IsNaN(t.Margin.Left) || Math.Abs(t.Margin.Left - left) > 0.5) t.Margin = new Thickness(left, t.Margin.Top, t.Margin.Right, t.Margin.Bottom);
            }
        }

        /// <summary>The grey gaps between sheets, drawn under the text.</summary>
        void DrawPageGaps()
        {
            if (!RealPages || _pageCount < 2) return;
            var ws = TryFindResource("Rb.Workspace") as Brush ?? new SolidColorBrush(Color.FromRgb(0xA4, 0xBA, 0xD6));
            var edge = new SolidColorBrush(Color.FromRgb(0x8E, 0xA2, 0xBC));
            double w = _page.WidthPx, P = PagePitch, H = SheetHeight;
            for (int k = 1; k < _pageCount; k++)
            {
                double y = (k - 1) * P + H;
                var band = new System.Windows.Shapes.Rectangle { Width = w + 4, Height = PageGapPx, Fill = ws };
                Canvas.SetLeft(band, -2); Canvas.SetTop(band, y);
                Underlay.Children.Add(band);
                // sheet edges with a soft shadow under the page above
                Underlay.Children.Add(new System.Windows.Shapes.Line { X1 = 0, X2 = w, Y1 = y + 0.5, Y2 = y + 0.5, Stroke = edge, StrokeThickness = 1 });
                var shadow = new System.Windows.Shapes.Rectangle { Width = w, Height = 4, Fill = new LinearGradientBrush(Color.FromArgb(0x50, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90) };
                Canvas.SetLeft(shadow, 0); Canvas.SetTop(shadow, y + 1);
                Underlay.Children.Add(shadow);
                Underlay.Children.Add(new System.Windows.Shapes.Line { X1 = 0, X2 = w, Y1 = y + PageGapPx - 0.5, Y2 = y + PageGapPx - 0.5, Stroke = edge, StrokeThickness = 1 });
            }
        }

        /// <summary>Top of sheet k (0-based) in page coordinates.</summary>
        double SheetTop(int k) => RealPages ? k * PagePitch : (k == 0 ? 0 : Editor.Margin.Top + _boundaries[k - 1].Y - _page.MarginTop * 96);
    }
}
