using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;

namespace ValcoSpreadsheets.Model
{
    public abstract class UndoEntry
    {
        public string Name;
        public int SheetIndex;          // 1-based position of the sheet to show after undo/redo
        public List<CellRect> Selection; // selection to restore
        public BookExtras ExtrasBefore, ExtrasAfter; // PivotTable / data table records beside the workbook
        public abstract void Undo(Book b);
        public abstract void Redo(Book b);
        public virtual void Drop() { }
    }

    /// <summary>The state of some cell rectangles: values, formulas, formats and merges.</summary>
    class RangeState
    {
        readonly List<(int R, int C, string Formula, XLCellValue Value, int StyleRow)> _cells = new();
        readonly List<string> _merges = new();
        readonly IXLWorksheet _styles; // one cell per captured cell holds its style
        readonly List<CellRect> _rects;

        RangeState(IXLWorksheet styles, List<CellRect> rects) { _styles = styles; _rects = rects; }

        public static RangeState Capture(IXLWorksheet ws, List<CellRect> rects, IXLWorksheet styleStore)
        {
            var st = new RangeState(styleStore, rects);
            int n = 0;
            foreach (var rc in rects)
            {
                foreach (var cell in ws.Range(rc.R1, rc.C1, rc.R2, rc.C2).CellsUsed(XLCellsUsedOptions.Contents | XLCellsUsedOptions.NormalFormats))
                {
                    n++;
                    styleStore.Cell(n, 1).Style = cell.Style;
                    string f = cell.HasFormula ? cell.FormulaA1 : null;
                    st._cells.Add((cell.Address.RowNumber, cell.Address.ColumnNumber, f, f == null ? cell.Value : Blank.Value, n));
                }
                foreach (var m in ws.MergedRanges)
                {
                    var a = m.RangeAddress;
                    var mr = new CellRect(a.FirstAddress.RowNumber, a.FirstAddress.ColumnNumber, a.LastAddress.RowNumber, a.LastAddress.ColumnNumber);
                    if (rc.Intersects(mr)) st._merges.Add(mr.Address);
                }
            }
            return st;
        }

        public void Restore(IXLWorksheet ws)
        {
            foreach (var rc in _rects)
            {
                var range = ws.Range(rc.R1, rc.C1, rc.R2, rc.C2);
                foreach (var m in ws.MergedRanges.ToList())
                {
                    var a = m.RangeAddress;
                    var mr = new CellRect(a.FirstAddress.RowNumber, a.FirstAddress.ColumnNumber, a.LastAddress.RowNumber, a.LastAddress.ColumnNumber);
                    if (rc.Intersects(mr)) m.Unmerge();
                }
                foreach (var cell in range.CellsUsed(XLCellsUsedOptions.Contents | XLCellsUsedOptions.NormalFormats).ToList())
                    cell.Clear(XLClearOptions.Contents | XLClearOptions.NormalFormats);
            }
            foreach (var (r, c, f, v, sr) in _cells)
            {
                var cell = ws.Cell(r, c);
                cell.Style = _styles.Cell(sr, 1).Style;
                if (f != null) cell.FormulaA1 = f; else cell.Value = v;
            }
            foreach (var m in _merges.Distinct()) try { ws.Range(m).Merge(); } catch { }
        }
    }

    class RangeUndo : UndoEntry
    {
        public RangeState Before, After;
        public IXLWorksheet BeforeStore, AfterStore;
        public override void Undo(Book b) => Before.Restore(b.Wb.Worksheet(SheetIndex));
        public override void Redo(Book b) => After.Restore(b.Wb.Worksheet(SheetIndex));
        public override void Drop()
        {
            try { BeforeStore?.Delete(); } catch { }
            try { AfterStore?.Delete(); } catch { }
        }
    }

    class SnapshotUndo : UndoEntry
    {
        public byte[] Before, After;
        public override void Undo(Book b) => b.ReplaceWorkbook(new XLWorkbook(new MemoryStream(Before)));
        public override void Redo(Book b) => b.ReplaceWorkbook(new XLWorkbook(new MemoryStream(After)));
    }

    /// <summary>Charts live outside ClosedXML's workbook, so their changes are recorded as before/after copies.</summary>
    public class ChartUndo : UndoEntry
    {
        public List<ChartModel> Before, After;
        public override void Undo(Book b) => ChartStore.Set(b, Before.Select(c => c.Clone()).ToList());
        public override void Redo(Book b) => ChartStore.Set(b, After.Select(c => c.Clone()).ToList());
    }

    public class ShapeUndo : UndoEntry
    {
        public List<ShapeModel> Before, After;
        public override void Undo(Book b) => Set(b, Before);
        public override void Redo(Book b) => Set(b, After);
        static void Set(Book b, List<ShapeModel> l) { b.Shapes.Clear(); b.Shapes.AddRange(l.Select(x => x.Clone())); }
    }

    class SizeUndo : UndoEntry
    {
        public bool Columns;
        public List<(int Index, double Size, bool Hidden)> Before = new(), After = new();
        public override void Undo(Book b) => Apply(b, Before);
        public override void Redo(Book b) => Apply(b, After);
        void Apply(Book b, List<(int Index, double Size, bool Hidden)> list)
        {
            var ws = b.Wb.Worksheet(SheetIndex);
            foreach (var (i, s, h) in list)
            {
                if (Columns) { var c = ws.Column(i); c.Width = s; if (h) c.Hide(); else c.Unhide(); }
                else { var r = ws.Row(i); r.Height = s; if (h) r.Hide(); else r.Unhide(); }
            }
        }

        public static List<(int, double, bool)> Read(IXLWorksheet ws, bool columns, IEnumerable<int> indexes)
        {
            var l = new List<(int, double, bool)>();
            foreach (var i in indexes)
            {
                if (columns) { var c = ws.Column(i); l.Add((i, c.Width, c.IsHidden)); }
                else { var r = ws.Row(i); l.Add((i, r.Height, r.IsHidden)); }
            }
            return l;
        }
    }

    /// <summary>Undo/Redo for a book. Cell edits store only the affected cells; structural changes store the whole workbook.</summary>
    public class UndoStack
    {
        readonly Book _book;
        readonly List<UndoEntry> _undo = new(), _redo = new();
        XLWorkbook _store;
        int _storeSeq;
        const int Limit = 100;
        public event Action StackChanged;

        public UndoStack(Book book) { _book = book; }

        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;
        public IEnumerable<string> UndoNames => Enumerable.Reverse(_undo).Select(u => u.Name);
        public IEnumerable<string> RedoNames => Enumerable.Reverse(_redo).Select(u => u.Name);

        IXLWorksheet NewStoreSheet()
        {
            _store ??= new XLWorkbook();
            return _store.AddWorksheet("u" + (++_storeSeq));
        }

        static long UsedCells(IXLWorksheet ws, List<CellRect> rects)
        {
            long n = 0;
            foreach (var r in rects) { n += ws.Range(r.R1, r.C1, r.R2, r.C2).CellsUsed(XLCellsUsedOptions.Contents | XLCellsUsedOptions.NormalFormats).Count(); if (n > 150000) break; }
            return n;
        }

        /// <summary>
        /// Runs a change and records it. <paramref name="region"/> lists the cells it can touch; null means
        /// it may change anything (inserting rows, sorting, sheets...) so the whole workbook is recorded.
        /// </summary>
        public void Do(string name, int sheetIndex, List<CellRect> region, Action change, List<CellRect> selection = null)
        {
            var ws = _book.Wb.Worksheet(sheetIndex);
            UndoEntry entry;
            var extrasBefore = _book.Extras.Clone();
            // whole rows/columns: format the used part + the row/column styles -> record everything
            if (region != null && (region.Any(r => r.Count > 4_000_000) || UsedCells(ws, region) > 150000)) region = null;
            if (region == null)
            {
                var before = Snapshot();
                change();
                entry = new SnapshotUndo { Before = before, After = Snapshot() };
            }
            else
            {
                var bs = NewStoreSheet();
                var before = RangeState.Capture(ws, region, bs);
                change();
                var asSheet = NewStoreSheet();
                var after = RangeState.Capture(_book.Wb.Worksheet(sheetIndex), region, asSheet);
                entry = new RangeUndo { Before = before, After = after, BeforeStore = bs, AfterStore = asSheet };
            }
            entry.Name = name; entry.SheetIndex = sheetIndex; entry.Selection = selection ?? region;
            entry.ExtrasBefore = extrasBefore; entry.ExtrasAfter = _book.Extras.Clone();
            Push(entry);
        }

        /// <summary>Records column widths / row heights / hiding.</summary>
        public void DoSizes(string name, int sheetIndex, bool columns, IEnumerable<int> indexes, Action change)
        {
            var ws = _book.Wb.Worksheet(sheetIndex);
            var list = indexes.Distinct().ToList();
            var e = new SizeUndo { Name = name, SheetIndex = sheetIndex, Columns = columns, Before = SizeUndo.Read(ws, columns, list) };
            change();
            e.After = SizeUndo.Read(_book.Wb.Worksheet(sheetIndex), columns, list);
            Push(e);
        }

        byte[] Snapshot()
        {
            var ms = new MemoryStream();
            FilterFix.Prune(_book.Wb);
            _book.Wb.SaveAs(ms, new SaveOptions { EvaluateFormulasBeforeSaving = false, ValidatePackage = false });
            // a PivotTable that was made again must not come back twice
            if (_book.Extras.Pivots.Count > 0) try { ms.Position = 0; ExtrasIO.CleanPivotParts(ms, _book.Wb); } catch { }
            return ms.ToArray();
        }

        /// <summary>Records a change made outside the workbook (charts).</summary>
        public void Record(UndoEntry e) => Push(e);

        void Push(UndoEntry e)
        {
            _undo.Add(e);
            foreach (var r in _redo) r.Drop();
            _redo.Clear();
            while (_undo.Count > Limit) { _undo[0].Drop(); _undo.RemoveAt(0); }
            _book.RaiseChanged();
            StackChanged?.Invoke();
        }

        public UndoEntry UndoOne()
        {
            if (_undo.Count == 0) return null;
            var e = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            e.Undo(_book);
            if (e.ExtrasBefore != null) _book.Extras = e.ExtrasBefore.Clone();
            _redo.Add(e);
            _book.RaiseChanged();
            StackChanged?.Invoke();
            return e;
        }

        public UndoEntry RedoOne()
        {
            if (_redo.Count == 0) return null;
            var e = _redo[^1];
            _redo.RemoveAt(_redo.Count - 1);
            e.Redo(_book);
            if (e.ExtrasAfter != null) _book.Extras = e.ExtrasAfter.Clone();
            _undo.Add(e);
            _book.RaiseChanged();
            StackChanged?.Invoke();
            return e;
        }

        public void Clear()
        {
            foreach (var e in _undo.Concat(_redo)) e.Drop();
            _undo.Clear(); _redo.Clear();
            StackChanged?.Invoke();
        }
    }
}
