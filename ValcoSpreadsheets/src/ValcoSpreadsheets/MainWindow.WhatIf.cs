using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClosedXML.Excel;
using ValcoSpreadsheets.Model;

namespace ValcoSpreadsheets
{
    /// <summary>Data > What-If Analysis: Goal Seek, Data Table and Scenario Manager.</summary>
    public partial class MainWindow
    {
        /// <summary>A single cell on the active sheet ("B5", "$B$5", "Sheet1!B5").</summary>
        bool ParseCellOnSheet(string text, out CellRect cell)
        {
            cell = default;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim().TrimStart('=');
            int bang = text.LastIndexOf('!');
            if (bang >= 0)
            {
                var sheet = text.Substring(0, bang).Trim().Trim('\'').Replace("''", "'");
                if (!string.Equals(sheet, WS.Name, StringComparison.OrdinalIgnoreCase)) return false;
                text = text.Substring(bang + 1);
            }
            if (A1.TryParse(text, out var r) && r.Count == 1) { cell = r; return true; }
            // a defined name for one cell on this sheet
            var dn = _book.Wb.DefinedNames.FirstOrDefault(n => string.Equals(n.Name, text, StringComparison.OrdinalIgnoreCase));
            var range = dn?.Ranges.FirstOrDefault();
            if (range != null && range.Worksheet.Name == WS.Name && range.RangeAddress.FirstAddress.RowNumber == range.RangeAddress.LastAddress.RowNumber &&
                range.RangeAddress.FirstAddress.ColumnNumber == range.RangeAddress.LastAddress.ColumnNumber)
            {
                cell = new CellRect(range.RangeAddress.FirstAddress.RowNumber, range.RangeAddress.FirstAddress.ColumnNumber, range.RangeAddress.FirstAddress.RowNumber, range.RangeAddress.FirstAddress.ColumnNumber);
                return true;
            }
            return false;
        }

        void Warn(string text)
        {
            // the self-test can't answer a message box: note it instead
            if (App.SelfTesting) { _selfTestWarnings.Add(text); return; }
            VistaDialog.Show(this, text, "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning);
        }
        readonly List<string> _selfTestWarnings = new();

        // ===================================================================== Goal Seek
        void GoalSeekDialogShow()
        {
            var d = new GoalSeekDialog(this, PivotInfo.Abs(new CellRect(G.View.ActiveRow, G.View.ActiveCol, G.View.ActiveRow, G.View.ActiveCol)), "");
            if (d.ShowDialog() != true) return;
            if (!ParseCellOnSheet(d.SetCell, out var set)) { Warn("Reference must be to a single cell."); return; }
            if (!double.TryParse(d.ToValue, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var target)) { Warn("Invalid value."); return; }
            if (!ParseCellOnSheet(d.ChangingCell, out var chg)) { Warn("Reference must be to a single cell."); return; }
            if (!WS.Cell(set.R1, set.C1).HasFormula) { Warn("Cell must contain a formula."); return; }
            if (WS.Cell(chg.R1, chg.C1).HasFormula) { Warn("Cell must contain a value."); return; }
            if (WS.IsProtected && WS.Cell(chg.R1, chg.C1).Style.Protection.Locked) { G_ProtectedMessage(); return; }
            WhatIf.SeekResult res = null;
            var region = new List<CellRect> { chg };
            BusyCursor(true);
            try
            {
                _book.Undo.Do("Goal Seek", SheetIdx, region, () => res = WhatIf.GoalSeek(_book.Wb, WS.Cell(set.R1, set.C1), WS.Cell(chg.R1, chg.C1), target), region);
            }
            catch (Exception ex) { BusyCursor(false); Warn(ex.Message); return; }
            BusyCursor(false);
            AfterChange();
            if (res == null) return;
            string current;
            try { current = WS.Cell(set.R1, set.C1).GetFormattedString(); } catch { current = res.Value?.ToString(CultureInfo.CurrentCulture) ?? ""; }
            var st = new GoalSeekStatusDialog(this, A1.Cell(set.R1, set.C1), res.Found, target.ToString(CultureInfo.CurrentCulture), current);
            if (st.ShowDialog() != true) UndoCmd();
        }

        void BusyCursor(bool busy) => System.Windows.Input.Mouse.OverrideCursor = busy ? System.Windows.Input.Cursors.Wait : null;

        // ===================================================================== Data Table
        void DataTableDialogShow()
        {
            var sel = G.ActiveRect;
            if (G.View.Selection.Count != 1 || sel.Rows < 2 || sel.Cols < 2)
            {
                Warn("Select the range for the data table first: input values down the left column and/or across the top row, with the formula where they meet or along the other edge.");
                return;
            }
            var d = new DataTableDialog(this);
            if (d.ShowDialog() != true) return;
            CellRect? rowIn = null, colIn = null;
            if (d.RowInput.Length > 0) { if (!ParseCellOnSheet(d.RowInput, out var r)) { Warn("Input cell reference is not valid."); return; } rowIn = r; }
            if (d.ColInput.Length > 0) { if (!ParseCellOnSheet(d.ColInput, out var c)) { Warn("Input cell reference is not valid."); return; } colIn = c; }
            var problem = WhatIf.DataTableProblem(sel, rowIn, colIn);
            if (problem != null) { Warn(problem); return; }
            var def = new DataTableDef
            {
                Sheet = WS.Name, Range = sel,
                RowInput = rowIn is CellRect a ? A1.Cell(a.R1, a.C1) : null,
                ColInput = colIn is CellRect b ? A1.Cell(b.R1, b.C1) : null,
            };
            BusyCursor(true);
            try
            {
                Change("Data Table", () =>
                {
                    _book.Extras.DataTables.RemoveAll(x => string.Equals(x.Sheet, def.Sheet, StringComparison.OrdinalIgnoreCase) && x.Range.Intersects(sel));
                    _book.Extras.DataTables.Add(def.Clone());
                    WhatIf.Fill(_book.Wb, def);
                }, new List<CellRect> { sel });
            }
            finally { BusyCursor(false); }
        }

        bool _dataTablesBusy;

        /// <summary>Works every data table out again (F9 / Refresh All), or only small ones after an edit.</summary>
        void RecalcDataTables(bool all)
        {
            if (_dataTablesBusy || _book.Extras.DataTables.Count == 0) return;
            _dataTablesBusy = true;
            try
            {
                foreach (var dt in _book.Extras.DataTables.ToList())
                {
                    var ws = _book.Wb.Worksheets.FirstOrDefault(w => string.Equals(w.Name, dt.Sheet, StringComparison.OrdinalIgnoreCase));
                    if (ws == null) continue;
                    // a table whose results were all cleared was deleted by the user
                    if (ws.Range(dt.Results.R1, dt.Results.C1, dt.Results.R2, dt.Results.C2).IsEmpty())
                    {
                        _book.Extras.DataTables.Remove(dt);
                        continue;
                    }
                    try { WhatIf.Fill(_book.Wb, dt); } catch { }
                }
            }
            finally { _dataTablesBusy = false; }
        }

        void AutoRecalcDataTables()
        {
            if (_dataTablesBusy || _book.Extras.DataTables.Count == 0) return;
            if (_dataTablesManual) return; // "Automatic except for Data Tables": wait for F9
            long cells = _book.Extras.DataTables.Sum(d => d.Results.Count);
            if (cells <= 400) { RecalcDataTables(false); return; }
            var old = Mouse.OverrideCursor;
            Mouse.OverrideCursor = Cursors.Wait;
            try { RecalcDataTables(false); }
            finally { Mouse.OverrideCursor = old; }
        }

        bool _dataTablesManual;

        ContextMenu CalcOptionsMenu() => RB.Menu(
            RB.MI("Automatic", () => _dataTablesManual = false, null, null, !_dataTablesManual),
            RB.MI("Automatic except for Data Tables", () => _dataTablesManual = true, null, null, _dataTablesManual));

        // ===================================================================== Scenario Manager
        List<ScenarioDef> SheetScenarios() => _book.Scenarios.Where(s => string.Equals(s.Sheet, WS.Name, StringComparison.OrdinalIgnoreCase)).ToList();

        void ScenarioManager()
        {
            ScenarioManagerDialog dlg = null;
            dlg = new ScenarioManagerDialog(this, SheetScenarios);
            dlg.Add += () => EditScenario(null, dlg);
            dlg.Edit += s => EditScenario(s, dlg);
            dlg.Delete += s => { _book.Scenarios.Remove(s); _book.RaiseChanged(); UpdateTitle(); dlg.Reload(); };
            dlg.ShowScenario += s =>
            {
                var cells = s.Inputs.Select(i => A1.TryParse(i.Cell, out var r) ? r : default).Where(r => r.R1 > 0).ToList();
                if (cells.Count == 0) return;
                if (WS.IsProtected && cells.Any(r => WS.Cell(r.R1, r.C1).Style.Protection.Locked)) { G_ProtectedMessage(); return; }
                _book.Undo.Do("Show Scenario", SheetIdx, cells, () => WhatIf.Show(WS, s), G.View.Selection.ToList());
                AfterChange(rowsChanged: true);
            };
            dlg.Summary += () => ScenarioSummary(dlg);
            dlg.ShowDialog();
        }

        void EditScenario(ScenarioDef existing, ScenarioManagerDialog dlg)
        {
            string cells = existing != null
                ? string.Join(",", existing.Inputs.Select(i => A1.TryParse(i.Cell, out var r) ? PivotInfo.Abs(r) : i.Cell))
                : string.Join(",", G.View.Selection.Select(PivotInfo.Abs));
            string user = Environment.UserName;
            string comment = existing != null
                ? (existing.Comment ?? "") + (string.IsNullOrEmpty(existing.Comment) ? "" : "\r\n") + "Modified by " + user + " on " + DateTime.Today.ToString("d", CultureInfo.CurrentCulture)
                : "Created by " + user + " on " + DateTime.Today.ToString("d", CultureInfo.CurrentCulture);
            var d = new ScenarioDialog(dlg, existing == null ? "Add Scenario" : "Edit Scenario", existing?.Name ?? "", cells, comment,
                existing?.Locked ?? true, existing?.Hidden ?? false,
                n => SheetScenarios().Any(s => s != existing && string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase)));
            if (d.ShowDialog() != true) return;
            var list = WhatIf.Cells(d.Cells);
            var addrs = list.Select(r => A1.Cell(r.R1, r.C1)).ToList();
            var values = addrs.Select(a =>
            {
                var old = existing?.Inputs.FirstOrDefault(i => string.Equals(i.Cell, a, StringComparison.OrdinalIgnoreCase));
                if (old?.Cell != null) return old.Value.Value;
                try { return WhatIf.ValText(WS.Cell(a).Value); } catch { return ""; }
            }).ToList();
            var v = new ScenarioValuesDialog(dlg, list.Select(PivotInfo.Abs).ToList(), values);
            if (v.ShowDialog() != true) return;
            var sd = new ScenarioDef { Sheet = WS.Name, Name = d.ScenarioName, Comment = d.Comment, User = user, Locked = d.Locked, Hidden = d.Hidden };
            for (int i = 0; i < addrs.Count; i++)
            {
                var text = v.Values[i];
                // numbers typed the local way are stored the Excel way
                if (double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var num)) text = num.ToString("R", CultureInfo.InvariantCulture);
                sd.Inputs.Add((addrs[i], text));
            }
            if (existing != null)
            {
                int idx = _book.Scenarios.IndexOf(existing);
                if (idx >= 0) _book.Scenarios[idx] = sd; else _book.Scenarios.Add(sd);
            }
            else _book.Scenarios.Add(sd);
            _book.RaiseChanged();
            UpdateTitle();
            dlg.Reload(sd.Name);
        }

        void ScenarioSummary(Window owner)
        {
            var scen = SheetScenarios();
            if (scen.Count == 0) { VistaDialog.Show(owner, "No scenarios defined. Choose Add to add scenarios.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Info); return; }
            var d = new ScenarioSummaryDialog(owner, "");
            if (d.ShowDialog() != true) return;
            var results = d.ResultCells.Length == 0 ? new List<CellRect>() : WhatIf.Cells(d.ResultCells);
            if (results == null) { VistaDialog.Show(owner, "Reference must be to cells on the active sheet.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning); return; }
            var changing = new List<string>();
            foreach (var s in scen) foreach (var (c, _) in s.Inputs) if (!changing.Contains(c, StringComparer.OrdinalIgnoreCase)) changing.Add(c);
            var src = WS;
            var current = changing.Select(c => SafeValue(src.Cell(c))).ToList();
            var currentResults = results.Select(r => SafeValue(src.Cell(r.R1, r.C1))).ToList();
            var perScenario = new List<List<XLCellValue>>();
            BusyCursor(true);
            try { foreach (var s in scen) perScenario.Add(WhatIf.Results(_book.Wb, src, s, results)); }
            finally { BusyCursor(false); }

            string name = "Scenario Summary"; int n = 2;
            while (_book.Wb.Worksheets.Any(w => w.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) name = "Scenario Summary " + n++;
            int position = SheetIdx;
            string srcName = src.Name;
            var head = XLColor.FromHtml("#DCE6F1");
            Change("Scenario Summary", () =>
            {
                var s0 = _book.Wb.Worksheet(srcName);
                var ws = _book.Wb.AddWorksheet(name, position);
                ws.ShowGridLines = false;
                ws.Column(1).Width = 2; ws.Column(2).Width = 3; ws.Column(3).Width = 18;
                ws.Cell(2, 2).Value = "Scenario Summary";
                ws.Cell(2, 2).Style.Font.Bold = true; ws.Cell(2, 2).Style.Font.FontSize = 12;
                int lastCol = 4 + scen.Count;
                ws.Cell(3, 4).Value = "Current Values:";
                for (int i = 0; i < scen.Count; i++) ws.Cell(3, 5 + i).Value = scen[i].Name;
                var hr = ws.Range(3, 2, 3, lastCol);
                hr.Style.Fill.BackgroundColor = head; hr.Style.Font.Bold = true;
                hr.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                for (int c = 4; c <= lastCol; c++) ws.Column(c).Width = Math.Max(14, (c == 4 ? 15 : scen[c - 5].Name.Length + 2));
                int row = 5;
                ws.Cell(row, 2).Value = "Changing Cells:"; ws.Cell(row, 2).Style.Font.Bold = true; row++;
                for (int i = 0; i < changing.Count; i++, row++)
                {
                    A1.TryParse(changing[i], out var cr);
                    ws.Cell(row, 3).Value = PivotInfo.Abs(cr);
                    Put(ws.Cell(row, 4), current[i], s0.Cell(changing[i]));
                    for (int k = 0; k < scen.Count; k++)
                    {
                        var input = scen[k].Inputs.FirstOrDefault(x => string.Equals(x.Cell, changing[i], StringComparison.OrdinalIgnoreCase));
                        var cell = ws.Cell(row, 5 + k);
                        if (input.Cell != null) { Put(cell, WhatIf.ParseVal(input.Value), s0.Cell(changing[i])); cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#D9D9D9"); }
                    }
                }
                if (results.Count > 0)
                {
                    ws.Cell(row, 2).Value = "Result Cells:"; ws.Cell(row, 2).Style.Font.Bold = true; row++;
                    for (int i = 0; i < results.Count; i++, row++)
                    {
                        ws.Cell(row, 3).Value = PivotInfo.Abs(results[i]);
                        var fmtSrc = s0.Cell(results[i].R1, results[i].C1);
                        Put(ws.Cell(row, 4), currentResults[i], fmtSrc);
                        for (int k = 0; k < scen.Count; k++) Put(ws.Cell(row, 5 + k), perScenario[k][i], fmtSrc);
                    }
                }
                ws.Range(row - 1, 2, row - 1, lastCol).Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                ws.Cell(row, 2).Value = "Notes:  Current Values column represents values of changing cells at";
                ws.Cell(row + 1, 2).Value = "time Scenario Summary Report was created.  Changing cells for each";
                ws.Cell(row + 2, 2).Value = "scenario are highlighted in gray.";
                ws.Range(row, 2, row + 2, 2).Style.Font.FontSize = 9;
            }, structure: true);
            owner.Close();
            ShowSheet(position);
        }

        static XLCellValue SafeValue(IXLCell c) { try { return c.Value; } catch { return Blank.Value; } }

        static void Put(IXLCell cell, XLCellValue v, IXLCell formatFrom)
        {
            cell.Value = v;
            try
            {
                var nf = formatFrom.Style.NumberFormat;
                if (!string.IsNullOrEmpty(nf.Format)) cell.Style.NumberFormat.Format = nf.Format;
                else if (nf.NumberFormatId > 0) cell.Style.NumberFormat.NumberFormatId = nf.NumberFormatId;
            }
            catch { }
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        }
    }
}
