using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ClosedXML.Excel;

namespace ValcoSpreadsheets.Model
{
    /// <summary>What-If Analysis: Goal Seek, data tables and scenarios.</summary>
    public static class WhatIf
    {
        // ================================================================ recalculation helpers
        /// <summary>What a cell holds, so it can be put back exactly (formula or value).</summary>
        public readonly struct Saved
        {
            public readonly string Formula;
            public readonly XLCellValue Value;
            public Saved(IXLCell c) { Formula = c.HasFormula ? c.FormulaA1 : null; Value = c.HasFormula ? Blank.Value : c.Value; }
            public void Restore(IXLCell c) { if (Formula != null) c.FormulaA1 = Formula; else c.Value = Value; }
        }

        public static void Recalc(XLWorkbook wb)
        {
            try { wb.RecalculateAllFormulas(); } catch { }
        }

        static XLCellValue Read(IXLCell c)
        {
            try { return c.Value; } catch { return XLError.IncompatibleValue; }
        }

        public static double? Number(XLCellValue v)
        {
            if (v.IsUnifiedNumber) return v.GetUnifiedNumber();
            if (v.IsBoolean) return v.GetBoolean() ? 1 : 0;
            if (v.IsBlank) return 0;
            return null;
        }

        // ================================================================ Goal Seek
        public class SeekResult
        {
            public bool Found;
            public double Input;     // value left in the changing cell
            public double? Value;    // the set cell's value with it
            public int Iterations;
        }

        /// <summary>
        /// Finds x so that f(x) is <paramref name="target"/>: Newton steps from a numeric derivative, halving a step that
        /// makes things worse, and bisection once a sign change brackets the answer. Same limits as Excel (100 steps, 0.001).
        /// </summary>
        public static SeekResult Seek(Func<double, double?> f, double start, double target, int maxIter = 100, double tol = 0.001)
        {
            var res = new SeekResult { Input = start };
            double x = start;
            double? fx0 = f(x);
            if (fx0 == null) { res.Value = null; return res; }
            double g = fx0.Value - target;
            res.Value = fx0;
            if (Math.Abs(g) <= tol) { res.Found = true; return res; }
            double? loX = null, hiX = null; // bracket: g(lo) < 0 < g(hi)
            double bestX = x, bestG = g;
            for (int it = 1; it <= maxIter; it++)
            {
                res.Iterations = it;
                double xn;
                if (loX.HasValue && hiX.HasValue) xn = (loX.Value + hiX.Value) / 2;
                else
                {
                    double h = Math.Max(Math.Abs(x) * 1e-6, 1e-6);
                    var fh = f(x + h);
                    double d = fh.HasValue ? (fh.Value - target - g) / h : double.NaN;
                    if (double.IsNaN(d) || double.IsInfinity(d) || d == 0)
                    {
                        // flat or undefined here: look further away, alternating sides
                        double jump = (x == 0 ? 1 : Math.Abs(x)) * Math.Pow(2, it / 2) * (it % 2 == 0 ? 1 : -1);
                        xn = x + jump;
                    }
                    else xn = x - g / d;
                }
                var fn = f(xn);
                int halvings = 0;
                while ((fn == null || double.IsNaN(fn.Value) || (!(loX.HasValue && hiX.HasValue) && Math.Abs(fn.Value - target) > Math.Abs(g) * 4)) && halvings < 20)
                {
                    xn = x + (xn - x) / 2;
                    fn = f(xn);
                    halvings++;
                }
                if (fn == null || double.IsNaN(fn.Value)) break;
                double gn = fn.Value - target;
                // keep a bracket once the sign changes
                if (Math.Sign(gn) != Math.Sign(g) && gn != 0)
                {
                    if (g < 0) { loX = x; hiX = xn; } else { loX = xn; hiX = x; }
                }
                else if (loX.HasValue && hiX.HasValue)
                {
                    if (gn < 0) loX = xn; else hiX = xn;
                }
                x = xn; g = gn;
                if (Math.Abs(g) < Math.Abs(bestG)) { bestX = x; bestG = g; }
                if (Math.Abs(g) <= tol) { res.Found = true; break; }
            }
            res.Input = res.Found ? x : bestX;
            res.Value = f(res.Input);
            return res;
        }

        /// <summary>Goal Seek on the sheet: changes <paramref name="changing"/> until <paramref name="set"/> equals <paramref name="target"/>.</summary>
        public static SeekResult GoalSeek(XLWorkbook wb, IXLCell set, IXLCell changing, double target)
        {
            double start = Number(Read(changing)) ?? 0;
            double? F(double x)
            {
                changing.Value = x;
                Recalc(wb);
                return Number(Read(set));
            }
            var r = Seek(F, start, target);
            F(r.Input);
            return r;
        }

        // ================================================================ data tables
        /// <summary>Works out a data table's results (the input cells are put back afterwards).</summary>
        public static Dictionary<(int, int), XLCellValue> Compute(XLWorkbook wb, IXLWorksheet ws, DataTableDef dt)
        {
            var results = new Dictionary<(int, int), XLCellValue>();
            var res = dt.Results;
            if (res.R2 < res.R1 || res.C2 < res.C1) return results;
            IXLCell rowIn = dt.RowInput != null ? ws.Cell(dt.RowInput) : null;
            IXLCell colIn = dt.ColInput != null ? ws.Cell(dt.ColInput) : null;
            var saveRow = rowIn != null ? new Saved(rowIn) : default;
            var saveCol = colIn != null ? new Saved(colIn) : default;
            try
            {
                if (dt.TwoD)
                {
                    var formula = ws.Cell(dt.Range.R1, dt.Range.C1);
                    for (int r = res.R1; r <= res.R2; r++)
                    {
                        colIn.Value = Read(ws.Cell(r, dt.Range.C1));
                        for (int c = res.C1; c <= res.C2; c++)
                        {
                            rowIn.Value = Read(ws.Cell(dt.Range.R1, c));
                            Recalc(wb);
                            results[(r, c)] = Read(formula);
                        }
                    }
                }
                else if (colIn != null)
                {
                    // input values down the left column, formulas along the top row
                    for (int r = res.R1; r <= res.R2; r++)
                    {
                        colIn.Value = Read(ws.Cell(r, dt.Range.C1));
                        Recalc(wb);
                        for (int c = res.C1; c <= res.C2; c++) results[(r, c)] = Read(ws.Cell(dt.Range.R1, c));
                    }
                }
                else if (rowIn != null)
                {
                    // input values across the top row, formulas down the left column
                    for (int c = res.C1; c <= res.C2; c++)
                    {
                        rowIn.Value = Read(ws.Cell(dt.Range.R1, c));
                        Recalc(wb);
                        for (int r = res.R1; r <= res.R2; r++) results[(r, c)] = Read(ws.Cell(r, dt.Range.C1));
                    }
                }
            }
            finally
            {
                if (rowIn != null) saveRow.Restore(rowIn);
                if (colIn != null) saveCol.Restore(colIn);
                Recalc(wb);
            }
            return results;
        }

        /// <summary>Recalculates a data table and writes its results into the sheet.</summary>
        public static void Fill(XLWorkbook wb, DataTableDef dt)
        {
            var ws = wb.Worksheets.FirstOrDefault(w => string.Equals(w.Name, dt.Sheet, StringComparison.OrdinalIgnoreCase));
            if (ws == null) return;
            var vals = Compute(wb, ws, dt);
            foreach (var kv in vals) ws.Cell(kv.Key.Item1, kv.Key.Item2).Value = kv.Value;
            Recalc(wb);
        }

        /// <summary>Why a data table can't be made from this selection and these input cells, or null.</summary>
        public static string DataTableProblem(CellRect sel, CellRect? rowIn, CellRect? colIn)
        {
            if (rowIn == null && colIn == null) return "Input cell reference is not valid.";
            if (sel.Rows < 2 || sel.Cols < 2) return "Select a range with input values and formulas: at least two rows and two columns.";
            if (rowIn is CellRect a && sel.Contains(a.R1, a.C1)) return "Input cell reference is not valid.";
            if (colIn is CellRect b && sel.Contains(b.R1, b.C1)) return "Input cell reference is not valid.";
            return null;
        }

        // ================================================================ scenarios
        public static string ValText(XLCellValue v)
        {
            if (v.IsUnifiedNumber) return v.GetUnifiedNumber().ToString("R", CultureInfo.InvariantCulture);
            if (v.IsBoolean) return v.GetBoolean() ? "TRUE" : "FALSE";
            if (v.IsBlank) return "";
            return v.ToString();
        }

        public static XLCellValue ParseVal(string s)
        {
            if (string.IsNullOrEmpty(s)) return Blank.Value;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
            if (s.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return true;
            if (s.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return false;
            return s;
        }

        /// <summary>Puts a scenario's values in its changing cells.</summary>
        public static void Show(IXLWorksheet ws, ScenarioDef s)
        {
            foreach (var (cell, val) in s.Inputs)
            {
                if (!A1.TryParse(cell, out var r)) continue;
                ws.Cell(r.R1, r.C1).Value = ParseVal(val);
            }
        }

        /// <summary>The cells a list like "B1:B3,C5" names, one by one.</summary>
        public static List<CellRect> Cells(string list)
        {
            var l = new List<CellRect>();
            if (string.IsNullOrWhiteSpace(list)) return l;
            foreach (var part in list.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Trim();
                int bang = p.LastIndexOf('!');
                if (bang >= 0) p = p.Substring(bang + 1);
                if (!A1.TryParse(p, out var r) || r.Count > 32) return null;
                for (int row = r.R1; row <= r.R2; row++) for (int c = r.C1; c <= r.C2; c++) l.Add(new CellRect(row, c, row, c));
            }
            return l;
        }

        /// <summary>The results of a scenario: every result cell's value with the scenario's inputs in place.</summary>
        public static List<XLCellValue> Results(XLWorkbook wb, IXLWorksheet ws, ScenarioDef s, List<CellRect> resultCells)
        {
            var saved = new List<(CellRect, Saved)>();
            foreach (var (cell, _) in s.Inputs)
                if (A1.TryParse(cell, out var r)) saved.Add((r, new Saved(ws.Cell(r.R1, r.C1))));
            try
            {
                Show(ws, s);
                Recalc(wb);
                return resultCells.Select(rc => Read(ws.Cell(rc.R1, rc.C1))).ToList();
            }
            finally
            {
                foreach (var (r, sv) in saved) sv.Restore(ws.Cell(r.R1, r.C1));
                Recalc(wb);
            }
        }
    }
}
