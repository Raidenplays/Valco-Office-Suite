using System;
using System.Collections.Generic;
using System.Linq;
using ClosedXML.Excel;

namespace ValcoSpreadsheets.Model
{
    /// <summary>
    /// PivotTables on the sheet: ClosedXML keeps the definition (so Excel opens a real PivotTable and refreshes it),
    /// and the cells are filled here (ClosedXML doesn't calculate PivotTables).
    /// </summary>
    public static class PivotSheet
    {
        public static IEnumerable<IXLPivotTable> All(IXLWorksheet ws)
        {
            var l = new List<IXLPivotTable>();
            try { foreach (IXLPivotTable p in ws.PivotTables) l.Add(p); } catch { }
            return l;
        }

        public static IXLPivotTable Find(XLWorkbook wb, PivotInfo info)
        {
            var ws = wb.Worksheets.FirstOrDefault(w => string.Equals(w.Name, info.Sheet, StringComparison.OrdinalIgnoreCase));
            return ws == null ? null : All(ws).FirstOrDefault(p => string.Equals(p.Name, info.Name, StringComparison.OrdinalIgnoreCase));
        }

        public static string NextName(XLWorkbook wb)
        {
            var used = new HashSet<string>(wb.Worksheets.SelectMany(All).Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
            for (int i = 1; ; i++) if (!used.Contains("PivotTable" + i)) return "PivotTable" + i;
        }

        // ------------------------------------------------------------------ source
        /// <summary>The sheet and cells a PivotTable reads (a table or a defined name is looked up now).</summary>
        public static bool TryResolveSource(XLWorkbook wb, PivotInfo info, out IXLWorksheet ws, out CellRect rect)
        {
            ws = null; rect = default;
            if (info.SourceName != null)
            {
                foreach (var w in wb.Worksheets)
                    foreach (var t in w.Tables)
                        if (string.Equals(t.Name, info.SourceName, StringComparison.OrdinalIgnoreCase))
                        {
                            var a = t.RangeAddress; ws = w;
                            rect = new CellRect(a.FirstAddress.RowNumber, a.FirstAddress.ColumnNumber, a.LastAddress.RowNumber, a.LastAddress.ColumnNumber);
                            return true;
                        }
                try
                {
                    var dn = wb.DefinedNames.FirstOrDefault(n => string.Equals(n.Name, info.SourceName, StringComparison.OrdinalIgnoreCase));
                    if (dn != null)
                    {
                        var r = dn.Ranges.FirstOrDefault();
                        if (r != null)
                        {
                            var a = r.RangeAddress; ws = r.Worksheet;
                            rect = new CellRect(a.FirstAddress.RowNumber, a.FirstAddress.ColumnNumber, a.LastAddress.RowNumber, a.LastAddress.ColumnNumber);
                            return true;
                        }
                    }
                }
                catch { }
                return false;
            }
            ws = wb.Worksheets.FirstOrDefault(w => string.Equals(w.Name, info.SourceSheet, StringComparison.OrdinalIgnoreCase));
            rect = info.SourceRect;
            return ws != null && rect.R1 > 0;
        }

        /// <summary>Parses "Sheet1!$A$1:$D$20", "'My sheet'!A1:D20", "A1:D20" (on <paramref name="current"/>) or a table name.</summary>
        public static bool TryParseSource(XLWorkbook wb, IXLWorksheet current, string text, out PivotInfo src)
        {
            src = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim();
            if (text.StartsWith("=")) text = text.Substring(1).Trim();
            string sheet = current?.Name, addr = text;
            int bang = text.LastIndexOf('!');
            if (bang > 0)
            {
                sheet = text.Substring(0, bang).Trim();
                if (sheet.StartsWith("'") && sheet.EndsWith("'") && sheet.Length >= 2) sheet = sheet.Substring(1, sheet.Length - 2).Replace("''", "'");
                addr = text.Substring(bang + 1);
            }
            if (A1.TryParse(addr, out var r))
            {
                var ws = wb.Worksheets.FirstOrDefault(w => string.Equals(w.Name, sheet, StringComparison.OrdinalIgnoreCase));
                if (ws == null) return false;
                src = new PivotInfo { SourceSheet = ws.Name, SourceRect = r };
                return true;
            }
            if (bang < 0)
            {
                var probe = new PivotInfo { SourceName = text };
                if (TryResolveSource(wb, probe, out _, out _)) { src = probe; return true; }
            }
            return false;
        }

        public static PivotSource ReadSource(XLWorkbook wb, PivotInfo info)
        {
            if (!TryResolveSource(wb, info, out var ws, out var rect)) return null;
            return PivotSource.Read(ws, rect);
        }

        // ------------------------------------------------------------------ definition <-> spec
        static PivotFunc FromSummary(XLPivotSummary s) => s switch
        {
            XLPivotSummary.Count => PivotFunc.Count, XLPivotSummary.Average => PivotFunc.Average, XLPivotSummary.Maximum => PivotFunc.Max,
            XLPivotSummary.Minimum => PivotFunc.Min, XLPivotSummary.Product => PivotFunc.Product, XLPivotSummary.CountNumbers => PivotFunc.CountNumbers,
            XLPivotSummary.StandardDeviation => PivotFunc.StdDev, XLPivotSummary.PopulationStandardDeviation => PivotFunc.StdDevp,
            XLPivotSummary.Variance => PivotFunc.Var, XLPivotSummary.PopulationVariance => PivotFunc.Varp, _ => PivotFunc.Sum
        };

        static XLPivotSummary ToSummary(PivotFunc f) => f switch
        {
            PivotFunc.Count => XLPivotSummary.Count, PivotFunc.Average => XLPivotSummary.Average, PivotFunc.Max => XLPivotSummary.Maximum,
            PivotFunc.Min => XLPivotSummary.Minimum, PivotFunc.Product => XLPivotSummary.Product, PivotFunc.CountNumbers => XLPivotSummary.CountNumbers,
            PivotFunc.StdDev => XLPivotSummary.StandardDeviation, PivotFunc.StdDevp => XLPivotSummary.PopulationStandardDeviation,
            PivotFunc.Var => XLPivotSummary.Variance, PivotFunc.Varp => XLPivotSummary.PopulationVariance, _ => XLPivotSummary.Sum
        };

        static PivotShowAs FromCalc(XLPivotCalculation c) => c switch
        {
            XLPivotCalculation.PercentageOfTotal => PivotShowAs.PercentOfTotal, XLPivotCalculation.PercentageOfColumn => PivotShowAs.PercentOfColumn,
            XLPivotCalculation.PercentageOfRow => PivotShowAs.PercentOfRow, _ => PivotShowAs.Normal
        };

        static XLPivotCalculation ToCalc(PivotShowAs s) => s switch
        {
            PivotShowAs.PercentOfTotal => XLPivotCalculation.PercentageOfTotal, PivotShowAs.PercentOfColumn => XLPivotCalculation.PercentageOfColumn,
            PivotShowAs.PercentOfRow => XLPivotCalculation.PercentageOfRow, _ => XLPivotCalculation.Normal
        };

        static IEnumerable<IXLPivotField> Fields(IXLPivotFields f)
        {
            var l = new List<IXLPivotField>();
            try { foreach (IXLPivotField x in f) l.Add(x); } catch { }
            return l;
        }

        public static PivotSpec ReadSpec(IXLPivotTable pt, PivotInfo info = null)
        {
            var s = new PivotSpec { Name = pt.Name };
            foreach (var f in Fields(pt.RowLabels)) if (!f.SourceName.StartsWith("{{")) s.Rows.Add(f.SourceName);
            foreach (var f in Fields(pt.ColumnLabels)) if (!f.SourceName.StartsWith("{{")) s.Columns.Add(f.SourceName);
            foreach (var f in Fields(pt.ReportFilters))
            {
                if (f.SourceName.StartsWith("{{")) continue;
                List<string> sel = null;
                if (info != null && info.FilterSel.TryGetValue(f.SourceName, out var l) && l != null) sel = l.ToList();
                s.Filters.Add(new PivotFilterField { Source = f.SourceName, Selected = sel });
            }
            if (info != null)
                foreach (var kv in info.Hidden)
                    if (kv.Value != null && kv.Value.Count > 0 && (s.Rows.Any(x => PivotSpec.Same(x, kv.Key)) || s.Columns.Any(x => PivotSpec.Same(x, kv.Key))))
                        s.Hidden[kv.Key] = kv.Value.ToList();
            try
            {
                foreach (IXLPivotValue v in pt.Values)
                {
                    var vf = new PivotValueField { Source = v.SourceName, Func = FromSummary(v.SummaryFormula), ShowAs = FromCalc(v.Calculation) };
                    vf.Name = string.IsNullOrEmpty(v.CustomName) ? s.DefaultValueName(vf.Func, vf.Source) : v.CustomName;
                    s.Values.Add(vf);
                }
            }
            catch { }
            try
            {
                s.GrandCols = pt.ShowGrandTotalsRows;      // Excel: "grand totals for rows" is the column at the right
                s.GrandRows = pt.ShowGrandTotalsColumns;   // ...and "for columns" is the row at the bottom
                s.Subtotals = pt.Subtotals != XLPivotSubtotals.DoNotShow;
            }
            catch { }
            return s;
        }

        /// <summary>
        /// Writes a layout into ClosedXML's PivotTable definition. The PivotTable is made again on the same cache
        /// (changing one ClosedXML loaded from a file isn't reliable), keeping its part in the file so no copy is left behind.
        /// Report filter selections go into <paramref name="info"/>. Returns the PivotTable to use from now on.
        /// </summary>
        public static IXLPivotTable WriteSpec(IXLPivotTable pt, PivotSpec s, PivotInfo info)
        {
            var ws = pt.Worksheet;
            string name = pt.Name;
            var cell = pt.TargetCell;
            var cache = pt.PivotCache;
            try { cache.Refresh(); } catch { }
            ws.PivotTables.Delete(name);
            var npt = ws.PivotTables.Add(name, cell, cache);
            CopyRelId(pt, npt);
            CopySettings(pt, npt);
            Fill(npt, s);
            if (info != null)
            {
                info.FilterSel.Clear();
                foreach (var f in s.Filters) if (f.Selected != null) info.FilterSel[f.Source] = f.Selected.ToList();
                info.Hidden.Clear();
                foreach (var kv in s.Hidden)
                    if (kv.Value != null && kv.Value.Count > 0 && (s.Rows.Any(x => PivotSpec.Same(x, kv.Key)) || s.Columns.Any(x => PivotSpec.Same(x, kv.Key))))
                        info.Hidden[kv.Key] = kv.Value.ToList();
            }
            return npt;
        }

        /// <summary>
        /// Everything else about the old PivotTable (its style, style options, captions, layout and print settings) carries over to the rebuilt one,
        /// so a PivotTable styled in Excel keeps its look when the layout changes.
        /// </summary>
        static readonly HashSet<string> NotCopied = new() { "Name", "TargetCell", "PivotCache", "ShowGrandTotalsRows", "ShowGrandTotalsColumns", "Subtotals" };
        static void CopySettings(IXLPivotTable from, IXLPivotTable to)
        {
            foreach (var p in typeof(IXLPivotTable).GetProperties())
            {
                if (!p.CanRead || !p.CanWrite || NotCopied.Contains(p.Name)) continue;
                var t = p.PropertyType;
                if (!(t.IsValueType || t == typeof(string))) continue;
                try { p.SetValue(to, p.GetValue(from)); } catch { }
            }
        }

        /// <summary>The new PivotTable takes over the old one's part in the package (ClosedXML's RelId), so saving replaces it.</summary>
        static void CopyRelId(IXLPivotTable from, IXLPivotTable to)
        {
            try
            {
                var p = from.GetType().GetProperty("RelId", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                var v = p?.GetValue(from) as string;
                if (p != null && p.CanWrite && !string.IsNullOrEmpty(v)) p.SetValue(to, v);
            }
            catch { }
        }

        static void Fill(IXLPivotTable pt, PivotSpec s)
        {
            pt.ShowGrandTotalsRows = s.GrandCols;
            pt.ShowGrandTotalsColumns = s.GrandRows;
            pt.Subtotals = s.Subtotals ? XLPivotSubtotals.AtTop : XLPivotSubtotals.DoNotShow;
            pt.ReportFilters.Clear();
            pt.ColumnLabels.Clear();
            pt.RowLabels.Clear();
            pt.Values.Clear();
            foreach (var f in s.Filters) pt.ReportFilters.Add(f.Source);
            foreach (var c in s.Columns) pt.ColumnLabels.Add(c);
            foreach (var r in s.Rows) pt.RowLabels.Add(r);
            foreach (var v in s.Values)
            {
                var pv = pt.Values.Add(v.Source, v.Name);
                pv.SetSummaryFormula(ToSummary(v.Func));
                if (v.ShowAs != PivotShowAs.Normal) pv.SetCalculation(ToCalc(v.ShowAs));
            }
        }

        public static IXLPivotTable Create(IXLWorksheet target, int row, int col, IXLRange source, string name)
        {
            var pt = target.PivotTables.Add(name, target.Cell(row, col), source);
            try { pt.PivotCache.SetRefreshDataOnOpen(true); } catch { }
            return pt;
        }

        // ------------------------------------------------------------------ cells
        /// <summary>The colours a PivotTable style gives the cells (an approximation of Excel 2007's built-in styles).</summary>
        public class PivotLook
        {
            public XLColor HeadFill = XLColor.FromHtml("#DCE6F1"), HeadFont = XLColor.Black, Line = XLColor.FromHtml("#95B3D7"), Band = XLColor.FromHtml("#EEF3F9"), Body = null, BodyFont = null;
            public bool RowHeaders = true, ColHeaders = true, RowStripes, ColStripes;
        }

        static readonly string[] Accents = { "7F7F7F", "4F81BD", "C0504D", "9BBB59", "8064A2", "4BACC6", "F79646" };
        static string Mix(string a, string b, double t)
        {
            int P(string h, int i) => int.Parse(h.Substring(i, 2), System.Globalization.NumberStyles.HexNumber);
            string C(int i) => ((int)Math.Round(P(a, i) + (P(b, i) - P(a, i)) * t)).ToString("X2");
            return "#" + C(0) + C(2) + C(4);
        }

        /// <summary>The look of a style name such as PivotStyleLight16, PivotStyleMedium9, PivotStyleDark2.</summary>
        public static PivotLook LookFor(string theme)
        {
            var look = new PivotLook();
            var m = System.Text.RegularExpressions.Regex.Match(theme ?? "", @"PivotStyle(Light|Medium|Dark)(\d+)");
            if (!m.Success) { if (theme == "None") { look.HeadFill = null; look.Line = XLColor.FromHtml("#A0A0A0"); look.Band = null; } return look; }
            string kind = m.Groups[1].Value; int n = int.Parse(m.Groups[2].Value);
            string acc = Accents[(n - 1) % 7];
            if (acc == "7F7F7F" && kind != "Light") acc = "404040";
            int group = (n - 1) / 7;
            switch (kind)
            {
                case "Light":
                    look.Line = XLColor.FromHtml("#" + acc);
                    look.Band = XLColor.FromHtml(Mix(acc, "FFFFFF", 0.85));
                    if (group == 0) { look.HeadFill = null; }
                    else if (group == 1) { look.HeadFill = XLColor.FromHtml("#" + acc); look.HeadFont = XLColor.White; }
                    else look.HeadFill = XLColor.FromHtml(Mix(acc, "FFFFFF", 0.8));
                    break;
                case "Medium":
                    look.HeadFill = XLColor.FromHtml(group == 1 ? Mix(acc, "000000", 0.25) : "#" + acc);
                    look.HeadFont = XLColor.White;
                    look.Line = XLColor.FromHtml("#" + acc);
                    look.Band = XLColor.FromHtml(Mix(acc, "FFFFFF", group >= 2 ? 0.6 : 0.8));
                    if (group == 3) look.Body = XLColor.FromHtml(Mix(acc, "FFFFFF", 0.85));
                    break;
                default: // Dark
                    look.HeadFill = XLColor.FromHtml(Mix(acc, "000000", 0.5));
                    look.HeadFont = XLColor.White;
                    look.Line = XLColor.FromHtml("#" + acc);
                    look.Body = XLColor.FromHtml("#" + acc);
                    look.BodyFont = XLColor.White;
                    look.Band = XLColor.FromHtml(Mix(acc, "000000", 0.15));
                    break;
            }
            return look;
        }

        public static PivotLook LookOf(IXLPivotTable pt)
        {
            if (pt == null) return new PivotLook();
            PivotLook look;
            try { look = LookFor(pt.Theme.ToString()); } catch { look = new PivotLook(); }
            try { look.RowHeaders = pt.ShowRowHeaders; look.ColHeaders = pt.ShowColumnHeaders; look.RowStripes = pt.ShowRowStripes; look.ColStripes = pt.ShowColumnStripes; } catch { }
            return look;
        }

        /// <summary>The cells a layout will fill when its table body starts at (row, col).</summary>
        public static CellRect AreaFor(PivotLayout L, int row, int col) =>
            new CellRect(row - L.FilterRows, col, row - L.FilterRows + Math.Max(1, L.Rows) - 1, col + Math.Max(1, L.Cols) - 1);

        /// <summary>Clears the old cells and writes the PivotTable's cells, styled like PivotStyleLight16.</summary>
        public static CellRect Render(IXLWorksheet ws, PivotLayout L, int row, int col, CellRect? old, PivotLook look = null)
        {
            look ??= new PivotLook();
            var HeadFill = look.HeadFill; var Line = look.Line;
            if (old is CellRect o && o.R1 > 0)
                ws.Range(o.R1, o.C1, o.R2, o.C2).Clear(XLClearOptions.Contents | XLClearOptions.NormalFormats);
            var area = AreaFor(L, row, col);
            int top = area.R1;
            // header band (the rows between the report filters and the first item)
            int headTop = top + L.FilterRows;
            int headRows = L.HeaderRows;
            if (headRows > 0)
            {
                // body first, so bands and headers go on top
                int bodyTop = headTop + headRows;
                if (bodyTop <= area.R2)
                {
                    var body = ws.Range(bodyTop, area.C1, area.R2, area.C2);
                    if (look.Body != null) body.Style.Fill.BackgroundColor = look.Body;
                    if (look.BodyFont != null) body.Style.Font.FontColor = look.BodyFont;
                    if (look.RowStripes && look.Band != null)
                        for (int rr = bodyTop; rr <= area.R2; rr += 2) ws.Range(rr, area.C1, rr, area.C2).Style.Fill.BackgroundColor = look.Band;
                    if (look.ColStripes && look.Band != null)
                        for (int cc = area.C1 + 1; cc <= area.C2; cc += 2) ws.Range(bodyTop, cc, area.R2, cc).Style.Fill.BackgroundColor = look.Band;
                }
                var band = ws.Range(headTop, area.C1, headTop + headRows - 1, area.C2);
                if (look.ColHeaders)
                {
                    if (HeadFill != null) band.Style.Fill.BackgroundColor = HeadFill;
                    band.Style.Font.FontColor = look.HeadFont;
                    band.Style.Font.Bold = true;
                }
                ws.Range(headTop + headRows - 1, area.C1, headTop + headRows - 1, area.C2).Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                ws.Range(headTop + headRows - 1, area.C1, headTop + headRows - 1, area.C2).Style.Border.BottomBorderColor = Line;
            }
            var grandRows = new HashSet<int>();
            foreach (var c in L.Cells)
            {
                var cell = ws.Cell(top + c.Row, col + c.Col);
                cell.Value = c.Value;
                if (c.NumberFormat != null) cell.Style.NumberFormat.Format = c.NumberFormat;
                switch (c.Kind)
                {
                    case PivotCellKind.RowItemParent: if (look.RowHeaders) cell.Style.Font.Bold = true; break;
                    case PivotCellKind.FilterName: cell.Style.Font.Bold = true; break;
                    case PivotCellKind.GrandLabel: if (c.Row >= L.FilterRows + headRows) grandRows.Add(top + c.Row); break;
                }
                if (c.Kind == PivotCellKind.RowItem || c.Kind == PivotCellKind.RowItemParent)
                {
                    if (c.Indent > 0) cell.Style.Alignment.Indent = c.Indent;
                    cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
                }
                if (c.Kind == PivotCellKind.ColItem || c.Kind == PivotCellKind.FilterValue) cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
            }
            foreach (var gr in grandRows)
            {
                var band = ws.Range(gr, area.C1, gr, area.C2);
                band.Style.Font.Bold = true;
                if (HeadFill != null) { band.Style.Fill.BackgroundColor = HeadFill; band.Style.Font.FontColor = look.HeadFont; }
                band.Style.Border.TopBorder = XLBorderStyleValues.Thin;
                band.Style.Border.TopBorderColor = Line;
            }
            // widen columns that are too narrow for their text (Excel's "Autofit column widths on update")
            for (int c = area.C1; c <= area.C2; c++)
            {
                int longest = 0;
                foreach (var pc in L.Cells.Where(x => col + x.Col == c))
                {
                    string t = pc.Value.IsText ? pc.Value.GetText() : pc.Value.IsUnifiedNumber ? pc.Value.GetUnifiedNumber().ToString("#,##0.##") : pc.Value.ToString();
                    longest = Math.Max(longest, t.Length + pc.Indent * 2 + (pc.Kind is PivotCellKind.Header or PivotCellKind.Caption ? 3 : 0));
                }
                double want = Math.Min(60, longest * 1.1 + 2);
                var column = ws.Column(c);
                if (column.Width < want) column.Width = want;
            }
            return area;
        }

        /// <summary>Cells of a planned area that already hold something and aren't the PivotTable's own.</summary>
        public static bool Overwrites(IXLWorksheet ws, CellRect area, CellRect? own)
        {
            foreach (var cell in ws.Range(area.R1, area.C1, area.R2, area.C2).CellsUsed(XLCellsUsedOptions.Contents))
            {
                int r = cell.Address.RowNumber, c = cell.Address.ColumnNumber;
                if (own is CellRect o && o.Contains(r, c)) continue;
                return true;
            }
            return false;
        }
    }
}
