using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace ValcoSpreadsheets.Model
{
    /// <summary>A range on a sheet, for Trace Precedents/Dependents and the Watch Window.</summary>
    public readonly struct SheetRef : IEquatable<SheetRef>
    {
        public readonly string Sheet;
        public readonly CellRect Rect;
        public SheetRef(string sheet, CellRect rect) { Sheet = sheet; Rect = rect; }
        public bool Equals(SheetRef o) => string.Equals(Sheet, o.Sheet, StringComparison.OrdinalIgnoreCase) && Rect.R1 == o.Rect.R1 && Rect.C1 == o.Rect.C1 && Rect.R2 == o.Rect.R2 && Rect.C2 == o.Rect.C2;
        public override bool Equals(object obj) => obj is SheetRef o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(Sheet?.ToUpperInvariant(), Rect.R1, Rect.C1, Rect.R2, Rect.C2);
        public override string ToString() => $"{Sheet}!{Rect.Address}";
    }

    /// <summary>Formula auditing: which cells a formula reads (precedents) and which formulas read a cell (dependents).</summary>
    public static class Audit
    {
        const int MaxRow = 1048576, MaxCol = 16384;

        // [sheet!] then a cell or range, a whole-column range (A:C) or a whole-row range (1:3); or a name
        static readonly Regex Token = new Regex(
            @"(?<![A-Za-z0-9_.""'!\]])" +
            @"(?:(?<sheet>'(?:[^']|'')+'|[A-Za-z_À-￿][A-Za-z0-9_.À-￿]*)!)?" +
            @"(?:(?<cell>\$?[A-Za-z]{1,3}\$?\d{1,7}(?::\$?[A-Za-z]{1,3}\$?\d{1,7})?)(?![A-Za-z0-9_(])" +
            @"|(?<cols>\$?[A-Za-z]{1,3}:\$?[A-Za-z]{1,3})(?![A-Za-z0-9_(])" +
            @"|(?<rows>\$?\d{1,7}:\$?\d{1,7})(?![0-9])" +
            @"|(?<name>[A-Za-z_\\][A-Za-z0-9_.]*)(?![A-Za-z0-9_.(!]))",
            RegexOptions.Compiled);

        /// <summary>The formula with string literals blanked out, so text that looks like a reference is skipped.</summary>
        static string Clean(string f)
        {
            var sb = new StringBuilder(f.Length);
            bool inStr = false;
            foreach (var ch in f) { if (ch == '"') { inStr = !inStr; sb.Append(ch); continue; } sb.Append(inStr ? ' ' : ch); }
            return sb.ToString();
        }

        static string Unquote(string s) => s.Length >= 2 && s[0] == '\'' ? s.Substring(1, s.Length - 2).Replace("''", "'") : s;

        /// <summary>The ranges a formula (without or with "=") refers to, resolved against the sheet it's on; defined names are expanded.</summary>
        public static List<SheetRef> References(XLWorkbook wb, string sheet, string formula, int depth = 0)
        {
            var list = new List<SheetRef>();
            if (string.IsNullOrWhiteSpace(formula) || depth > 5) return list;
            var text = Clean(formula.TrimStart('='));
            foreach (Match m in Token.Matches(text))
            {
                string sh = m.Groups["sheet"].Success ? Unquote(m.Groups["sheet"].Value) : sheet;
                if (wb != null && m.Groups["sheet"].Success && !wb.Worksheets.TryGetWorksheet(sh, out _)) continue;
                if (m.Groups["cell"].Success)
                {
                    if (A1.TryParse(m.Groups["cell"].Value, out var r)) list.Add(new SheetRef(sh, r));
                }
                else if (m.Groups["cols"].Success)
                {
                    var p = m.Groups["cols"].Value.Replace("$", "").Split(':');
                    int c1 = ColNum(p[0]), c2 = ColNum(p[1]);
                    if (c1 > 0 && c2 > 0) list.Add(new SheetRef(sh, new CellRect(1, Math.Min(c1, c2), MaxRow, Math.Max(c1, c2))));
                }
                else if (m.Groups["rows"].Success)
                {
                    var p = m.Groups["rows"].Value.Replace("$", "").Split(':');
                    if (int.TryParse(p[0], out var r1) && int.TryParse(p[1], out var r2) && r1 > 0 && r2 > 0)
                        list.Add(new SheetRef(sh, new CellRect(Math.Min(r1, r2), 1, Math.Max(r1, r2), MaxCol)));
                }
                else if (m.Groups["name"].Success && wb != null)
                {
                    var name = m.Groups["name"].Value;
                    if (name.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || name.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) continue;
                    var refers = NameRefersTo(wb, sheet, name);
                    if (refers != null) list.AddRange(References(wb, sheet, refers, depth + 1));
                }
            }
            return list.Distinct().ToList();
        }

        static int ColNum(string s)
        {
            int n = 0;
            foreach (var ch in s.ToUpperInvariant()) { if (ch < 'A' || ch > 'Z') return 0; n = n * 26 + (ch - 'A' + 1); }
            return n <= MaxCol ? n : 0;
        }

        static string NameRefersTo(XLWorkbook wb, string sheet, string name)
        {
            try
            {
                if (wb.Worksheets.TryGetWorksheet(sheet, out var ws) && ws.DefinedNames.TryGetValue(name, out var local)) return local.RefersTo;
                if (wb.DefinedNames.TryGetValue(name, out var global)) return global.RefersTo;
            }
            catch { }
            // tables: Table1[...] isn't parsed; a bare table name means its data
            try
            {
                foreach (var w in wb.Worksheets)
                    foreach (var t in w.Tables)
                        if (t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                        {
                            var a = (t.DataRange ?? t.AsRange()).RangeAddress;
                            return $"'{w.Name.Replace("'", "''")}'!{a.FirstAddress.ToStringRelative()}:{a.LastAddress.ToStringRelative()}";
                        }
            }
            catch { }
            return null;
        }

        /// <summary>Precedents of one cell: what its formula reads (empty for a constant).</summary>
        public static List<SheetRef> Precedents(XLWorkbook wb, string sheet, int row, int col)
        {
            try
            {
                var c = wb.Worksheet(sheet).Cell(row, col);
                if (!c.HasFormula) return new List<SheetRef>();
                return References(wb, sheet, c.FormulaA1);
            }
            catch { return new List<SheetRef>(); }
        }

        /// <summary>Formula cells anywhere in the workbook that read the cell.</summary>
        public static List<(string Sheet, int Row, int Col)> Dependents(XLWorkbook wb, string sheet, int row, int col)
        {
            var list = new List<(string, int, int)>();
            foreach (var ws in wb.Worksheets)
            {
                IEnumerable<IXLCell> cells;
                try { cells = ws.CellsUsed(XLCellsUsedOptions.Contents, c => c.HasFormula).ToList(); } catch { continue; }
                foreach (var c in cells)
                {
                    List<SheetRef> refs;
                    try { refs = References(wb, ws.Name, c.FormulaA1); } catch { continue; }
                    if (refs.Any(r => string.Equals(r.Sheet, sheet, StringComparison.OrdinalIgnoreCase) && r.Rect.Contains(row, col)))
                        list.Add((ws.Name, c.Address.RowNumber, c.Address.ColumnNumber));
                }
            }
            return list;
        }

        /// <summary>Formula cells that refer back to themselves (directly or through other cells), at most max of them.</summary>
        public static List<SheetRef> Circular(XLWorkbook wb, int max)
        {
            // graph of single-cell formula dependencies, then a search from each formula cell
            var formulas = new Dictionary<(string, int, int), List<(string, int, int)>>();
            foreach (var ws in wb.Worksheets)
            {
                List<IXLCell> cells;
                try { cells = ws.CellsUsed(XLCellsUsedOptions.Contents, c => c.HasFormula).ToList(); } catch { continue; }
                foreach (var c in cells)
                {
                    var key = (ws.Name.ToUpperInvariant(), c.Address.RowNumber, c.Address.ColumnNumber);
                    var outs = new List<(string, int, int)>();
                    try
                    {
                        foreach (var r in References(wb, ws.Name, c.FormulaA1))
                        {
                            if (r.Rect.Count > 5000) { if (r.Rect.Contains(key.Item2, key.Item3) && string.Equals(r.Sheet, ws.Name, StringComparison.OrdinalIgnoreCase)) outs.Add(key); continue; }
                            for (int rr = r.Rect.R1; rr <= r.Rect.R2; rr++)
                                for (int cc = r.Rect.C1; cc <= r.Rect.C2; cc++) outs.Add((r.Sheet.ToUpperInvariant(), rr, cc));
                        }
                    }
                    catch { }
                    formulas[key] = outs;
                }
            }
            var result = new List<SheetRef>();
            var names = wb.Worksheets.ToDictionary(w => w.Name.ToUpperInvariant(), w => w.Name);
            foreach (var start in formulas.Keys)
            {
                if (result.Count >= max) break;
                var seen = new HashSet<(string, int, int)>();
                var stack = new Stack<(string, int, int)>(formulas[start]);
                bool loop = false;
                while (stack.Count > 0 && !loop && seen.Count < 20000)
                {
                    var n = stack.Pop();
                    if (n.Equals(start)) { loop = true; break; }
                    if (!seen.Add(n) || !formulas.TryGetValue(n, out var next)) continue;
                    foreach (var x in next) stack.Push(x);
                }
                if (loop) result.Add(new SheetRef(names.TryGetValue(start.Item1, out var nm) ? nm : start.Item1, new CellRect(start.Item2, start.Item3, start.Item2, start.Item3)));
            }
            return result;
        }

        /// <summary>True when the cell shows an error value.</summary>
        public static bool IsError(XLWorkbook wb, string sheet, int row, int col)
        {
            try { return wb.Worksheet(sheet).Cell(row, col).Value.IsError; } catch { return false; }
        }
    }

    /// <summary>One traced arrow: from a precedent range to the cell that reads it.</summary>
    public class TraceArrow
    {
        public SheetRef From;           // precedent (may be on another sheet)
        public string ToSheet; public int ToRow, ToCol;
        public bool Dependent;          // made by Trace Dependents
        public bool Error;              // red: part of an error trace
        public bool External => !string.Equals(From.Sheet, ToSheet, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The arrows on the sheets, grown one level per click like Excel.</summary>
    public class TraceSet
    {
        public readonly List<TraceArrow> Arrows = new();

        bool Has(TraceArrow a) => Arrows.Any(x => x.From.Equals(a.From) && x.ToRow == a.ToRow && x.ToCol == a.ToCol && string.Equals(x.ToSheet, a.ToSheet, StringComparison.OrdinalIgnoreCase));

        /// <summary>Adds the next level of precedent arrows for the cell; returns how many were added.</summary>
        public int TracePrecedents(XLWorkbook wb, string sheet, int row, int col)
        {
            // cells already reached by precedent arrows that end at (or descend from) this cell
            var frontier = new List<(string, int, int)> { (sheet, row, col) };
            var seen = new HashSet<(string, int, int)>();
            for (int level = 0; level < 50; level++)
            {
                int added = 0;
                var next = new List<(string, int, int)>();
                foreach (var (s, r, c) in frontier)
                {
                    if (!seen.Add((s.ToUpperInvariant(), r, c))) continue;
                    var existing = Arrows.Where(a => !a.Dependent && a.ToRow == r && a.ToCol == c && string.Equals(a.ToSheet, s, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (existing.Count == 0)
                    {
                        foreach (var p in Audit.Precedents(wb, s, r, c))
                        {
                            var a = new TraceArrow { From = p, ToSheet = s, ToRow = r, ToCol = c };
                            if (!Has(a)) { Arrows.Add(a); added++; }
                        }
                    }
                    else
                        foreach (var a in existing)
                            if (!a.External && a.From.Rect.Count <= 1)   // follow single cells, like Excel
                                next.Add((a.From.Sheet, a.From.Rect.R1, a.From.Rect.C1));
                }
                if (added > 0) return added;
                if (next.Count == 0) return 0;
                frontier = next;
            }
            return 0;
        }

        /// <summary>Adds the next level of dependent arrows for the cell; returns how many were added.</summary>
        public int TraceDependents(XLWorkbook wb, string sheet, int row, int col)
        {
            var frontier = new List<(string, int, int)> { (sheet, row, col) };
            var seen = new HashSet<(string, int, int)>();
            for (int level = 0; level < 50; level++)
            {
                int added = 0;
                var next = new List<(string, int, int)>();
                foreach (var (s, r, c) in frontier)
                {
                    if (!seen.Add((s.ToUpperInvariant(), r, c))) continue;
                    var existing = Arrows.Where(a => a.Dependent && a.From.Rect.R1 == r && a.From.Rect.C1 == c && string.Equals(a.From.Sheet, s, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (existing.Count == 0)
                    {
                        foreach (var (ds, dr, dc) in Audit.Dependents(wb, s, r, c))
                        {
                            var a = new TraceArrow { From = new SheetRef(s, new CellRect(r, c, r, c)), ToSheet = ds, ToRow = dr, ToCol = dc, Dependent = true };
                            if (!Has(a)) { Arrows.Add(a); added++; }
                        }
                    }
                    else
                        foreach (var a in existing)
                            if (!a.External) next.Add((a.ToSheet, a.ToRow, a.ToCol));
                }
                if (added > 0) return added;
                if (next.Count == 0) return 0;
                frontier = next;
            }
            return 0;
        }

        /// <summary>Trace Error: red arrows from the error cell back through every precedent that also shows an error.</summary>
        public int TraceError(XLWorkbook wb, string sheet, int row, int col)
        {
            int added = 0;
            var todo = new Queue<(string, int, int)>(); todo.Enqueue((sheet, row, col));
            var seen = new HashSet<(string, int, int)>();
            while (todo.Count > 0 && seen.Count < 500)
            {
                var (s, r, c) = todo.Dequeue();
                if (!seen.Add((s.ToUpperInvariant(), r, c))) continue;
                foreach (var p in Audit.Precedents(wb, s, r, c))
                {
                    bool err = false;
                    try
                    {
                        var ws = wb.Worksheet(p.Sheet);
                        var rect = p.Rect;
                        // look inside the range (bounded) for error cells to follow
                        foreach (var cell in ws.Range(rect.R1, rect.C1, Math.Min(rect.R2, rect.R1 + 2000), Math.Min(rect.C2, rect.C1 + 200)).CellsUsed())
                            if (cell.Value.IsError) { err = true; todo.Enqueue((p.Sheet, cell.Address.RowNumber, cell.Address.ColumnNumber)); }
                    }
                    catch { }
                    var a = new TraceArrow { From = p, ToSheet = s, ToRow = r, ToCol = c, Error = err };
                    if (!Has(a)) { Arrows.Add(a); added++; }
                }
            }
            return added;
        }

        /// <summary>Remove Precedent Arrows / Remove Dependent Arrows: drops the outermost level on the selection's side (all of that kind when none touch it).</summary>
        public void Remove(bool? dependents) { if (dependents == null) Arrows.Clear(); else Arrows.RemoveAll(a => a.Dependent == dependents.Value); }

        public IEnumerable<TraceArrow> OnSheet(string sheet) =>
            Arrows.Where(a => string.Equals(a.ToSheet, sheet, StringComparison.OrdinalIgnoreCase) || string.Equals(a.From.Sheet, sheet, StringComparison.OrdinalIgnoreCase));
    }
}
