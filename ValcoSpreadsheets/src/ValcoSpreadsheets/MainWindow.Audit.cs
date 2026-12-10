using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using ClosedXML.Excel;
using ValcoSpreadsheets.Model;

namespace ValcoSpreadsheets
{
    /// <summary>Formulas > Formula Auditing: Trace Precedents/Dependents/Error, Remove Arrows and the Watch Window.</summary>
    public partial class MainWindow
    {
        readonly TraceSet _traces = new TraceSet();
        WatchWindow _watch;

        void AttachTraces() { G.Traces = _traces; }

        void TracePrecedents()
        {
            AttachTraces();
            int n = _traces.TracePrecedents(_book.Wb, WS.Name, G.View.ActiveRow, G.View.ActiveCol);
            G.Redraw();
            if (n == 0 && !_traces.Arrows.Any(a => !a.Dependent))
                Warn("The active cell does not contain a formula that refers to a valid range, or no more precedents can be traced.");
        }

        void TraceDependents()
        {
            AttachTraces();
            BusyCursor(true);
            int n;
            try { n = _traces.TraceDependents(_book.Wb, WS.Name, G.View.ActiveRow, G.View.ActiveCol); }
            finally { BusyCursor(false); }
            G.Redraw();
            if (n == 0 && !_traces.Arrows.Any(a => a.Dependent))
                Warn("No formulas were found that refer to the active cell.");
        }

        void TraceError()
        {
            AttachTraces();
            if (!Audit.IsError(_book.Wb, WS.Name, G.View.ActiveRow, G.View.ActiveCol))
            {
                Warn("The active cell does not contain an error value.");
                return;
            }
            _traces.TraceError(_book.Wb, WS.Name, G.View.ActiveRow, G.View.ActiveCol);
            G.Redraw();
        }

        void RemoveArrows(bool? dependents)
        {
            _traces.Remove(dependents);
            G.Redraw();
        }

        /// <summary>Arrows go away when the sheet changes, like Excel.</summary>
        void ClearTracesAfterEdit()
        {
            if (_traces.Arrows.Count > 0) _traces.Arrows.Clear();
        }

        void ShowWatchWindow()
        {
            if (_watch == null || !_watch.IsLoaded)
            {
                _watch = new WatchWindow(this);
                _watch.Closed += (s, e) => _watch = null;
                _watch.Show();
            }
            else _watch.Activate();
            _watch.Reload();
        }

        internal void AddWatches(IEnumerable<CellRect> rects)
        {
            var sheet = WS.Name;
            int added = 0;
            foreach (var r in rects)
            {
                // a big selection adds its used cells only
                var cells = r.Count <= 500
                    ? Enumerable.Range(r.R1, r.Rows).SelectMany(row => Enumerable.Range(r.C1, r.Cols).Select(col => (row, col)))
                    : WS.Range(r.R1, r.C1, r.R2, r.C2).CellsUsed().Take(500).Select(c => (c.Address.RowNumber, c.Address.ColumnNumber));
                foreach (var (row, col) in cells)
                {
                    var a = A1.Cell(row, col);
                    if (_book.Watches.Any(w => string.Equals(w.Sheet, sheet, StringComparison.OrdinalIgnoreCase) && string.Equals(w.Cell, a, StringComparison.OrdinalIgnoreCase))) continue;
                    _book.Watches.Add((sheet, a));
                    added++;
                }
            }
            if (added > 0) { _book.Dirty = true; UpdateTitle(); }
            _watch?.Reload();
        }

        internal void DeleteWatches(IEnumerable<(string Sheet, string Cell)> items)
        {
            foreach (var w in items.ToList())
                _book.Watches.RemoveAll(x => string.Equals(x.Sheet, w.Sheet, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Cell, w.Cell, StringComparison.OrdinalIgnoreCase));
            _book.Dirty = true; UpdateTitle();
            _watch?.Reload();
        }

        internal IEnumerable<CellRect> SelectionRects => G.View.Selection.ToList();
        internal Book CurrentBook => _book;

        internal void GoToWatch(string sheet, string cell)
        {
            var ws = _book.Wb.Worksheets.FirstOrDefault(w => string.Equals(w.Name, sheet, StringComparison.OrdinalIgnoreCase));
            if (ws == null || !A1.TryParse(cell, out var r)) return;
            GoTo(ws.Position, r);
        }

        /// <summary>Error Checking > Circular References: the formula cells that end up reading themselves.</summary>
        MenuItem CircularMenu()
        {
            var mi = new MenuItem { Header = "Circular References" };
            List<SheetRef> found;
            BusyCursor(true);
            try { found = Audit.Circular(_book.Wb, 20); }
            finally { BusyCursor(false); }
            if (found.Count == 0) { mi.IsEnabled = false; return mi; }
            foreach (var r in found)
            {
                var target = r;
                mi.Items.Add(RB.MI((string.Equals(r.Sheet, WS.Name, StringComparison.OrdinalIgnoreCase) ? "" : r.Sheet + "!") + "$" + A1.Cell(r.Rect.R1, r.Rect.C1).Insert(A1.Cell(r.Rect.R1, r.Rect.C1).IndexOfAny("0123456789".ToCharArray()), "$"),
                    () => GoToWatch(target.Sheet, target.Rect.Address)));
            }
            return mi;
        }

        /// <summary>Called after every change: watched values follow.</summary>
        void RefreshWatches() => _watch?.Refresh();
    }

    /// <summary>Excel 2007's Watch Window: cells from any sheet with their value and formula, kept up to date.</summary>
    public class WatchWindow : VistaWindow
    {
        readonly MainWindow _main;
        readonly ListView _list = new ListView { SelectionMode = SelectionMode.Extended, MinHeight = 120 };
        readonly ObservableCollection<Row> _rows = new();
        readonly Button _delete;

        public class Row : System.ComponentModel.INotifyPropertyChanged
        {
            public string Book { get; set; }
            public string Sheet { get; set; }
            public string Name { get; set; }
            public string Cell { get; set; }
            string _value, _formula;
            public string Value { get => _value; set { _value = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Value))); } }
            public string Formula { get => _formula; set { _formula = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Formula))); } }
            public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        }

        public WatchWindow(MainWindow main)
        {
            _main = main;
            Owner = main;
            Title = "Watch Window";
            Width = 560; Height = 220;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.CanResizeWithGrip;

            var add = new Button { Content = "Add Watch...", Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 2, 8, 2) };
            add.Click += (s, e) => AddWatch();
            _delete = new Button { Content = "Delete Watch", Padding = new Thickness(8, 2, 8, 2), IsEnabled = false };
            _delete.Click += (s, e) => _main.DeleteWatches(_list.SelectedItems.Cast<Row>().Select(r => (r.Sheet, r.Cell)));
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            bar.Children.Add(add); bar.Children.Add(_delete);

            var gv = new GridView();
            foreach (var (h, p, w) in new[] { ("Book", "Book", 90.0), ("Sheet", "Sheet", 80.0), ("Name", "Name", 70.0), ("Cell", "Cell", 50.0), ("Value", "Value", 90.0), ("Formula", "Formula", 150.0) })
                gv.Columns.Add(new GridViewColumn { Header = h, Width = w, DisplayMemberBinding = new Binding(p) });
            _list.View = gv;
            _list.ItemsSource = _rows;
            _list.SelectionChanged += (s, e) => _delete.IsEnabled = _list.SelectedItems.Count > 0;
            _list.MouseDoubleClick += (s, e) => { if (_list.SelectedItem is Row r) _main.GoToWatch(r.Sheet, r.Cell); };
            _list.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Delete && _list.SelectedItems.Count > 0) _main.DeleteWatches(_list.SelectedItems.Cast<Row>().Select(r => (r.Sheet, r.Cell))); };

            var root = new DockPanel { Margin = new Thickness(8) };
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);
            root.Children.Add(_list);
            Content = root;
        }

        void AddWatch()
        {
            var sel = string.Join(",", _main.SelectionRects.Select(r => r.Address));
            var text = TextDialog.Ask(this, "Add Watch", "Select the cells that you would like to watch the value of:", sel);
            if (string.IsNullOrWhiteSpace(text)) return;
            var rects = new List<CellRect>();
            foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Trim().TrimStart('=');
                int bang = p.LastIndexOf('!');
                if (bang >= 0) p = p.Substring(bang + 1);   // other sheets: watch on the active sheet's address
                if (A1.TryParse(p.Replace("$", ""), out var r)) rects.Add(r);
            }
            if (rects.Count == 0) { VistaDialog.Error(this, "The reference isn't valid.", "Add Watch"); return; }
            _main.AddWatches(rects);
        }

        public void Reload()
        {
            var keep = _list.SelectedItems.Cast<Row>().Select(r => r.Sheet + "!" + r.Cell).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _rows.Clear();
            var book = _main.CurrentBook;
            foreach (var (sheet, cell) in book.Watches)
                _rows.Add(new Row { Book = System.IO.Path.GetFileName(book.FilePath ?? book.Title ?? "Book1"), Sheet = sheet, Cell = cell });
            Refresh();
            foreach (var r in _rows) if (keep.Contains(r.Sheet + "!" + r.Cell)) _list.SelectedItems.Add(r);
        }

        public void Refresh()
        {
            var book = _main.CurrentBook;
            foreach (var r in _rows)
            {
                try
                {
                    if (!book.Wb.Worksheets.TryGetWorksheet(r.Sheet, out var ws) || !A1.TryParse(r.Cell, out var a)) { r.Value = "#REF!"; r.Formula = ""; continue; }
                    var c = ws.Cell(a.R1, a.C1);
                    r.Value = Ops.SafeValue(c).IsBlank ? "" : c.GetFormattedString();
                    r.Formula = c.HasFormula ? "=" + c.FormulaA1 : "";
                    r.Name = NameOf(book.Wb, ws, a);
                }
                catch { r.Value = "#VALUE!"; }
            }
            _list.Items.Refresh();
        }

        static string NameOf(XLWorkbook wb, IXLWorksheet ws, CellRect a)
        {
            try
            {
                foreach (var n in wb.DefinedNames.Concat(ws.DefinedNames))
                {
                    var r = n.Ranges.FirstOrDefault();
                    if (r == null || r.Worksheet.Name != ws.Name) continue;
                    var ad = r.RangeAddress;
                    if (ad.FirstAddress.RowNumber == a.R1 && ad.FirstAddress.ColumnNumber == a.C1 && ad.LastAddress.RowNumber == a.R1 && ad.LastAddress.ColumnNumber == a.C1) return n.Name;
                }
            }
            catch { }
            return "";
        }
    }
}
