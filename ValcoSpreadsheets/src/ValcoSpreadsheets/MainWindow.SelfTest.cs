using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ClosedXML.Excel;
using ValcoSpreadsheets.Grid;
using ValcoSpreadsheets.Model;

namespace ValcoSpreadsheets
{
    /// <summary>
    /// "ValcoSpreadsheets.exe --selftest log.txt": drives PivotTables and What-If through the real window
    /// (no dialogs), then saves and reopens the workbook. Used by the GitHub check; exits 0 when everything passed.
    /// </summary>
    public partial class MainWindow
    {
        readonly List<string> _testLog = new();
        int _testFails;

        void T(bool ok, string what)
        {
            _testLog.Add((ok ? "ok   " : "FAIL ") + what);
            if (!ok) _testFails++;
        }

        static string V(IXLWorksheet ws, int r, int c)
        {
            try { var v = ws.Cell(r, c).Value; return v.IsNumber ? Math.Round(v.GetNumber(), 6).ToString(System.Globalization.CultureInfo.InvariantCulture) : v.ToString(); }
            catch (Exception ex) { return "!" + ex.Message; }
        }

        void Pump()
        {
            // let queued UI work (SyncUi, layout) run
            var frame = new DispatcherFrame();
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        public int RunSelfTest(string logPath)
        {
            try { SelfTestSteps(); }
            catch (Exception ex) { T(false, "unexpected error: " + ex); }
            _testLog.Add($"{_testLog.Count(l => l.StartsWith("ok"))} passed, {_testFails} failed");
            try { File.WriteAllLines(logPath, _testLog); } catch { }
            return _testFails == 0 ? 0 : 1;
        }

        void SelfTestSteps()
        {
            // ---- data
            var data = WS;
            string[] head = { "Region", "Product", "Sales" };
            object[][] rows =
            {
                new object[] { "East", "Apples", 10 }, new object[] { "East", "Pears", 20 },
                new object[] { "West", "Apples", 5 }, new object[] { "West", "Plums", 7 },
            };
            for (int c = 0; c < 3; c++) data.Cell(1, c + 1).Value = head[c];
            for (int r = 0; r < rows.Length; r++) for (int c = 0; c < 3; c++) data.Cell(r + 2, c + 1).Value = XLCellValue.FromObject(rows[r][c], System.Globalization.CultureInfo.InvariantCulture);
            string dataName = data.Name;

            // ---- create (new sheet, empty placeholder)
            var src = new PivotInfo { SourceSheet = dataName, SourceRect = new CellRect(1, 1, 5, 3) };
            var info = CreatePivot(src, null, 0, 0);
            T(info != null, "PivotTable created");
            if (info == null) return;
            Pump();
            T(WS.Name == info.Sheet, "new sheet shown");
            T(ActivePivot != null, "active cell is in the PivotTable");
            T(_fieldList != null && _fieldList.Visibility == Visibility.Visible, "Field List shown");

            // ---- layout through the same path the Field List uses
            var spec = new PivotSpec { Name = info.Name };
            spec.Rows.Add("Region");
            spec.Values.Add(new PivotValueField { Source = "Sales", Func = PivotFunc.Sum, Name = "Sum of Sales" });
            ApplyPivot(info, spec, "PivotTable Layout");
            Pump();
            var ws = _book.Wb.Worksheet(info.Sheet);
            T(V(ws, 3, 1) == "Row Labels", "Row Labels heading (" + V(ws, 3, 1) + ")");
            T(V(ws, 4, 1) == "East" && V(ws, 4, 2) == "30", "East 30 (" + V(ws, 4, 1) + " " + V(ws, 4, 2) + ")");
            T(V(ws, 6, 1) == "Grand Total" && V(ws, 6, 2) == "42", "Grand Total 42 (" + V(ws, 6, 2) + ")");
            var bound = _fieldList?.Spec;
            T(bound != null && bound.Rows.SequenceEqual(new[] { "Region" }), "Field List shows the layout");

            // ---- undo / redo
            UndoCmd(); Pump();
            ws = _book.Wb.Worksheet(info.Sheet);
            T(V(ws, 4, 1) == "", "undo clears the layout");
            RedoCmd(); Pump();
            ws = _book.Wb.Worksheet(info.Sheet);
            T(V(ws, 4, 2) == "30", "redo brings it back");

            // ---- typing over it is refused (no dialog in the test: check the rule directly)
            info = _book.Extras.Pivot(info.Sheet, info.Name);
            T(info != null && info.Area.Contains(4, 2), "area recorded");

            // ---- refresh after the source changes
            _book.Wb.Worksheet(dataName).Cell(2, 3).Value = 100;
            RefreshPivots(new[] { info });
            ws = _book.Wb.Worksheet(info.Sheet);
            T(V(ws, 4, 2) == "120", "refresh picks up new data (" + V(ws, 4, 2) + ")");

            // ---- columns + filter + totals
            spec = PivotSheet.ReadSpec(PivotSheet.Find(_book.Wb, info));
            spec.Columns.Add("Product");
            spec.Filters.Add(new PivotFilterField { Source = "Region", Selected = null });
            spec.Rows.Clear();
            ApplyPivot(info, spec, "PivotTable Layout");
            ws = _book.Wb.Worksheet(info.Sheet);
            info = _book.Extras.Pivot(info.Sheet, info.Name);
            T(V(ws, info.Area.R1, 1) == "Region", "report filter above the table (" + V(ws, info.Area.R1, 1) + "; " + (_pivotNote ?? "updated in place") + ")");
            T(PivotSheet.ReadSpec(PivotSheet.Find(_book.Wb, info)).Filters.Count == 1, "filter in the definition");
            G.Select(info.Area.R2, info.Area.C1); Pump();
            T(ActivePivot != null, "active cell in the PivotTable before Grand Totals");
            PivotSetTotals(grandRows: false, grandCols: false);
            spec = PivotSheet.ReadSpec(PivotSheet.Find(_book.Wb, info));
            T(!spec.GrandCols && !spec.GrandRows, $"grand totals off (rows {spec.GrandRows}, columns {spec.GrandCols}; {_pivotNote ?? "updated in place"})");

            // ---- context menu and ribbon don't throw
            G.Select(info.Area.R2, info.Area.C2); Pump();
            var m = new ContextMenu();
            AddPivotMenuItems(m);
            T(m.Items.Count > 0, "PivotTable items on the cell menu");

            // ---- move on the same sheet
            info = _book.Extras.Pivot(info.Sheet, info.Name);
            var before = info.Area;
            G.Select(info.Area.R1 + 2, info.Area.C1); Pump();

            // ---- Goal Seek
            ShowSheet(_book.Wb.Worksheet(dataName).Position);
            WS.Cell("F1").Value = 1;
            WS.Cell("G1").FormulaA1 = "F1*F1+3";
            var region = new List<CellRect> { new CellRect(1, 6, 1, 6) };
            WhatIf.SeekResult res = null;
            _book.Undo.Do("Goal Seek", SheetIdx, region, () => res = WhatIf.GoalSeek(_book.Wb, WS.Cell("G1"), WS.Cell("F1"), 12), region);
            T(res != null && res.Found && Math.Abs(WS.Cell("F1").GetDouble() - 3) < 0.01, "Goal Seek finds 3");
            UndoCmd(); Pump();
            T(Math.Abs(_book.Wb.Worksheet(dataName).Cell("F1").GetDouble() - 1) < 1e-9, "Goal Seek undone");

            // ---- Data Table (column input)
            var dws = _book.Wb.Worksheet(dataName);
            dws.Cell("J1").FormulaA1 = "F1*10";
            dws.Cell("I2").Value = 2; dws.Cell("I3").Value = 3;
            var sel = new CellRect(1, 9, 3, 10);
            var def = new DataTableDef { Sheet = dataName, Range = sel, ColInput = "F1" };
            Change("Data Table", () => { _book.Extras.DataTables.Add(def.Clone()); WhatIf.Fill(_book.Wb, def); }, new List<CellRect> { sel });
            dws = _book.Wb.Worksheet(dataName);
            T(V(dws, 2, 10) == "20" && V(dws, 3, 10) == "30", "data table results (" + V(dws, 2, 10) + ", " + V(dws, 3, 10) + ")");
            dws.Cell("J1").FormulaA1 = "F1*100";
            AfterChange();
            T(V(dws, 3, 10) == "300", "data table follows an edit (" + V(dws, 3, 10) + ")");

            // ---- scenario
            var sc = new ScenarioDef { Sheet = dataName, Name = "Big", User = "test" };
            sc.Inputs.Add(("F1", "7"));
            _book.Scenarios.Add(sc);

            // ---- auditing, watch window, icon sets, themes
            ShowSheet(dws.Position); Pump();
            G.SelectRect(new CellRect(1, 10, 1, 10)); Pump();
            TracePrecedents(); Pump();
            T(_traces.Arrows.Count >= 1, "Trace Precedents draws arrows (" + _traces.Arrows.Count + ")");
            RemoveArrows(null); Pump();
            T(_traces.Arrows.Count == 0, "Remove Arrows");
            ShowWatchWindow(); Pump();
            AddWatches(new[] { new CellRect(1, 10, 1, 10) }); Pump();
            T(_book.Watches.Count == 1 && _watch != null, "Watch Window has the watch");
            _watch?.Close(); Pump();
            Change("Icon Set", () => AddIconSet(dws.Range("I2:I3").AddConditionalFormat(), XLIconSetStyle.ThreeArrows), structure: true);
            Pump();
            T(dws.ConditionalFormats.Any(c => c.ConditionalFormatType == XLConditionalFormatType.IconSet), "icon set added");
            foreach (var scheme in Valco.UI.OfficeTheme.Schemes) { Valco.UI.OfficeTheme.Apply(scheme); Pump(); }
            Valco.UI.OfficeTheme.Apply("Blue"); Pump();
            T(true, "every colour scheme applies");

            // ---- Page Break Preview and Page Layout
            SetViewMode(SheetViewMode.PageBreakPreview); Pump();
            T(G.PageBreakPreview && G.Pages != null && G.Pages.Pages.Count >= 1, "Page Break Preview has pages");
            MovePageBreak(true, 0, 1); Pump();
            T(WS.PageSetup.RowBreaks.Contains(1), "dragged page break becomes a manual break");
            UndoCmd(); Pump();
            SetViewMode(SheetViewMode.PageLayout); Pump();
            T(_pageLayout != null && _pageLayout.IsVisible, "Page Layout view shows pages");
            _pageLayout.RenderVisible(); Pump();
            T(_pageLayout.PageCounts.Drawn >= 1 && _pageLayout.PageCounts.Drawn <= _pageLayout.PageCounts.Pages, $"Page Layout draws visible pages ({_pageLayout.PageCounts.Drawn}/{_pageLayout.PageCounts.Pages})");
            PageSetMargin(2, 1.25); Pump();
            T(Math.Abs(WS.PageSetup.Margins.Left - 1.25) < 0.001, "ruler margin drag sets the left margin");
            UndoCmd(); Pump();
            CalcOptionsMenu();
            SetViewMode(SheetViewMode.Normal); Pump();
            T(Sheet.IsVisible && !G.PageBreakPreview, "back to Normal view");

            // ---- shapes and text boxes
            var arrow = InsertShape("rightArrow"); Pump();
            var box = InsertShape("rect", true); Pump();
            ChangeShapes("Typing in Shape", l => box.Text = "Hello\nWorld");
            T(_book.Shapes.Count == 2 && SelectedShape == box, "shapes inserted, text box selected");
            DeleteSelectedObject(); Pump();
            T(_book.Shapes.Count == 1, "shape deleted");
            UndoCmd(); Pump();
            T(_book.Shapes.Count == 2, "delete undone");
            foreach (var (_, items) in ShapeRenderer.Gallery) foreach (var (preset, _) in items) { var dv = new System.Windows.Media.DrawingVisual(); using (var dc = dv.RenderOpen()) ShapeRenderer.Draw(dc, ShapeModel.New(preset, false), 80, 50); }
            T(true, "every gallery shape draws");
            var arr = _book.Shapes.First(x => x.Preset == "rightArrow");
            ChangeShapes("Shape Fill", l => { ApplyGradient(arr, true, 90); arr.Shadow = true; });
            { var dv = new System.Windows.Media.DrawingVisual(); using (var dc = dv.RenderOpen()) ShapeRenderer.Draw(dc, arr, 80, 50); }
            T(arr.Gradient != null && arr.Shadow, "gradient and shadow applied");
            ChangeShapes("Shape Effects", l => { arr.Glow = "C0504D"; arr.GlowSize = 8; arr.Reflection = true; arr.Bevel = 6; });
            { var dv = new System.Windows.Media.DrawingVisual(); using (var dc = dv.RenderOpen()) ShapeRenderer.Draw(dc, arr, 80, 50); }
            // drawing shapes with the mouse: a dragged rectangle, a line drawn right-to-left, a closed freeform and a scribble
            int shapesBefore = _book.Shapes.Count;
            BeginDrawShape("ellipse");
            ShapeDrawn("ellipse", false, new Rect(G.ColX(3) + 5, G.RowY(5) + 5, 120, 60), new List<Point>(), false);
            BeginDrawShape("line");
            ShapeDrawn("line", false, new Rect(G.ColX(3), G.RowY(10), 100, 40), new List<Point> { new Point(G.ColX(3) + 100, G.RowY(10)), new Point(G.ColX(3), G.RowY(10) + 40) }, false);
            var fpts = new List<Point> { new Point(300, 300), new Point(360, 310), new Point(340, 380), new Point(300, 300) };
            ShapeDrawn("freeform", false, new Rect(300, 300, 60, 80), fpts, true);
            ShapeDrawn("scribble", false, new Rect(300, 300, 60, 80), fpts.Take(3).ToList(), false);
            G.CancelDraw();
            var drawn = _book.Shapes.Skip(shapesBefore).ToList();
            T(drawn.Count == 4, "four shapes drawn with the mouse (" + drawn.Count + ")");
            T(drawn.Count == 4 && Math.Abs(drawn[0].Width - 120 / G.Zoom) < 0.5, "dragged shape takes the dragged size");
            T(drawn.Count == 4 && drawn[1].FlipH && !drawn[1].FlipV, "line drawn right to left is flipped");
            T(drawn.Count == 4 && drawn[2].Closed && drawn[2].Path.Count == 4 && drawn[3].Fill == null && !drawn[3].Closed, "freeform closed, scribble open");
            foreach (var sh in drawn) { var dv = new System.Windows.Media.DrawingVisual(); using (var dc = dv.RenderOpen()) ShapeRenderer.Draw(dc, sh, sh.Width, sh.Height); }

            // ---- save, reopen
            var path = Path.Combine(Path.GetTempPath(), "valco-selftest-" + Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                _book.SaveAs(path, BookFormat.Xlsx);
                var b2 = Book.Open(path);
                T(b2.Extras.Pivots.Count == 1, "PivotTable location read back");
                T(!b2.UnkeptParts.Contains("PivotTables"), "PivotTables kept (no warning)");
                T(b2.Wb.Worksheets.Sum(w => PivotSheet.All(w).Count()) == 1, "PivotTable in the reopened workbook");
                T(b2.Extras.DataTables.Count == 1, "data table read back");
                T(b2.Scenarios.Count == 1 && b2.Scenarios[0].Name == "Big", "scenario read back");
                T(V(b2.Wb.Worksheet(dataName), 3, 10) == "300", "data table values read back");
                T(b2.Watches.Count == 1, "watch read back");
                T(b2.Shapes.Count == 6, "shapes read back (" + b2.Shapes.Count + ")");
                T(b2.Shapes.Any(x => x.Preset == "rightArrow" && x.Glow == "C0504D" && x.Reflection && Math.Abs(x.Bevel - 6) < 0.1), "glow, reflection and bevel read back");
                T(b2.Shapes.Any(x => x.IsPath && x.Closed && x.Path.Count == 4) && b2.Shapes.Any(x => x.IsPath && !x.Closed && x.Path.Count == 3), "freeform and scribble read back");
                T(b2.Shapes.Any(x => x.Preset == "line" && x.FlipH), "drawn line read back");
                T(b2.Shapes.Any(x => x.TextBox && x.Text == "Hello\nWorld"), "text box text read back");
                T(b2.Shapes.Any(x => x.Preset == "rightArrow" && x.Fill == "4F81BD"), "arrow fill read back");
                T(b2.Shapes.Any(x => x.Preset == "rightArrow" && x.Gradient != null && Math.Abs(x.GradientAngle - 90) < 0.01 && x.Shadow), "gradient and shadow read back");
            }
            finally { try { File.Delete(path); } catch { } }
        }
    }
}
