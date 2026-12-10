using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using ValcoSpreadsheets.Model;

static class Program
{
    static int _fails, _passes;

    static void Check(bool ok, string what)
    {
        if (ok) _passes++; else { _fails++; Console.WriteLine("FAIL: " + what); }
    }

    static void Eq(object expected, object actual, string what) =>
        Check(Equals(expected, actual) || expected?.ToString() == actual?.ToString(), what + $" (expected '{expected}', got '{actual}')");

    static int Main()
    {
        var tests = new (string, Action)[]
        {
            ("pivot rows + sum", PivotRows),
            ("pivot rows x columns", PivotColumns),
            ("pivot nested rows, two values", PivotNested),
            ("pivot report filter", PivotFilter),
            ("pivot percent of total", PivotPercent),
            ("pivot in ClosedXML: save, read back", PivotRoundTrip),
            ("pivot layout changed again and again", PivotRewrite),
            ("goal seek", GoalSeek),
            ("data table, column input", DataTableColumn),
            ("data table, two inputs", DataTable2D),
            ("data tables and scenarios saved and read", ExtrasRoundTrip),
            ("scenario results", ScenarioResults),
            ("pivot row items filtered out", PivotHidden),
            ("formula references", AuditRefs),
            ("trace precedents and dependents", AuditTrace),
            ("watches saved and read", WatchRoundTrip),
            ("filtered sheet saves after its columns were looked at", FilterSave),
        };
        foreach (var (name, t) in tests)
        {
            try { t(); Console.WriteLine("ok   " + name); }
            catch (Exception ex) { _fails++; Console.WriteLine("FAIL " + name + ": " + ex); }
        }
        Console.WriteLine($"{_passes} checks passed, {_fails} failed");
        return _fails == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ data
    static XLWorkbook Sales(out IXLWorksheet ws)
    {
        var wb = new XLWorkbook();
        ws = wb.AddWorksheet("Data");
        var rows = new object[][]
        {
            new object[] { "Region", "Product", "Year", "Sales" },
            new object[] { "East", "Apples", 2025, 10 },
            new object[] { "East", "Pears", 2025, 20 },
            new object[] { "West", "Apples", 2025, 5 },
            new object[] { "West", "Apples", 2026, 7 },
            new object[] { "east", "Pears", 2026, 3 },   // same item as East
            new object[] { "North", "Plums", 2026, 1 },
        };
        for (int r = 0; r < rows.Length; r++)
            for (int c = 0; c < rows[r].Length; c++)
                ws.Cell(r + 1, c + 1).Value = XLCellValue.FromObject(rows[r][c], System.Globalization.CultureInfo.InvariantCulture);
        return wb;
    }

    static string At(PivotLayout L, int r, int c)
    {
        var cell = L.Cells.LastOrDefault(x => x.Row == r && x.Col == c);
        if (cell == null) return "";
        var v = cell.Value;
        if (v.IsNumber) return Math.Round(v.GetNumber(), 6).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return v.ToString();
    }

    static PivotSource Src() { var wb = Sales(out var ws); return PivotSource.Read(ws, new CellRect(1, 1, 7, 4)); }

    // ------------------------------------------------------------------ pivots
    static void PivotRows()
    {
        var src = Src();
        var spec = new PivotSpec();
        spec.Rows.Add("Region");
        spec.Values.Add(new PivotValueField { Source = "Sales", Func = PivotFunc.Sum, Name = "Sum of Sales" });
        var L = PivotEngine.Build(spec, src);
        Eq("Row Labels", At(L, 0, 0), "header");
        Eq("Sum of Sales", At(L, 0, 1), "value header");
        Eq("East", At(L, 1, 0), "first item sorted");
        Eq("33", At(L, 1, 1), "East total (case-insensitive items)");
        Eq("North", At(L, 2, 0), "second item");
        Eq("West", At(L, 3, 0), "third item");
        Eq("12", At(L, 3, 1), "West total");
        Eq("Grand Total", At(L, 4, 0), "grand total label");
        Eq("46", At(L, 4, 1), "grand total");
        Eq(5, L.Rows, "rows");
        Eq(2, L.Cols, "cols");
        Eq(PivotFunc.Sum, PivotEngine.DefaultFunc(src, "Sales"), "numbers sum");
        Eq(PivotFunc.Count, PivotEngine.DefaultFunc(src, "Product"), "text counts");
    }

    static void PivotColumns()
    {
        var src = Src();
        var spec = new PivotSpec();
        spec.Rows.Add("Product");
        spec.Columns.Add("Year");
        spec.Values.Add(new PivotValueField { Source = "Sales", Func = PivotFunc.Sum, Name = "Sum of Sales" });
        var L = PivotEngine.Build(spec, src);
        Eq("Sum of Sales", At(L, 0, 0), "caption");
        Eq("Column Labels", At(L, 0, 1), "column labels caption");
        Eq("Row Labels", At(L, 1, 0), "row labels");
        Eq("2025", At(L, 1, 1), "first year");
        Eq("2026", At(L, 1, 2), "second year");
        Eq("Grand Total", At(L, 1, 3), "grand total column");
        Eq("Apples", At(L, 2, 0), "apples");
        Eq("15", At(L, 2, 1), "apples 2025");
        Eq("7", At(L, 2, 2), "apples 2026");
        Eq("22", At(L, 2, 3), "apples total");
        Eq("", At(L, 4, 1), "plums 2025 is blank");
        Eq("Grand Total", At(L, 5, 0), "grand total row");
        Eq("46", At(L, 5, 3), "grand total");
    }

    static void PivotNested()
    {
        var src = Src();
        var spec = new PivotSpec();
        spec.Rows.Add("Region"); spec.Rows.Add("Product");
        spec.Values.Add(new PivotValueField { Source = "Sales", Func = PivotFunc.Sum, Name = "Sum of Sales" });
        spec.Values.Add(new PivotValueField { Source = "Sales", Func = PivotFunc.Count, Name = "Count of Sales" });
        var L = PivotEngine.Build(spec, src);
        // two values: "Values" caption row, then the headings
        Eq("Values", At(L, 0, 1), "values caption");
        Eq("Row Labels", At(L, 1, 0), "row labels");
        Eq("Sum of Sales", At(L, 1, 1), "first value heading");
        Eq("Count of Sales", At(L, 1, 2), "second value heading");
        Eq("East", At(L, 2, 0), "outer item");
        Eq("33", At(L, 2, 1), "subtotal at top");
        Eq("3", At(L, 2, 2), "count subtotal");
        Eq("Apples", At(L, 3, 0), "inner item");
        Eq("10", At(L, 3, 1), "inner value");
        Check(L.Cells.Any(c => c.Row == 3 && c.Col == 0 && c.Indent == 1), "inner item indented");
        Check(L.Cells.Any(c => c.Row == 2 && c.Col == 0 && c.Kind == PivotCellKind.RowItemParent), "outer item bold");
        spec.Subtotals = false;
        var L2 = PivotEngine.Build(spec, src);
        Eq("", At(L2, 2, 1), "no subtotal");
    }

    static void PivotFilter()
    {
        var src = Src();
        var spec = new PivotSpec();
        spec.Filters.Add(new PivotFilterField { Source = "Year", Selected = new List<string> { "2026" } });
        spec.Rows.Add("Region");
        spec.Values.Add(new PivotValueField { Source = "Sales", Func = PivotFunc.Sum, Name = "Sum of Sales" });
        var L = PivotEngine.Build(spec, src);
        Eq(2, L.FilterRows, "filter rows");
        Eq("Year", At(L, 0, 0), "filter name");
        Eq("2026", At(L, 0, 1), "filter value");
        Eq("Row Labels", At(L, 2, 0), "table under filter");
        Eq("East", At(L, 3, 0), "east");
        Eq("3", At(L, 3, 1), "east 2026");
        Eq("Grand Total", At(L, 6, 0), "grand total");
        Eq("11", At(L, 6, 1), "total 2026");
        CollectionEq(new[] { "2025", "2026" }, PivotEngine.Items(src, "Year"), "items");
    }

    static void CollectionEq(IEnumerable<string> a, IEnumerable<string> b, string what) => Eq(string.Join("|", a), string.Join("|", b), what);

    static void PivotPercent()
    {
        var src = Src();
        var spec = new PivotSpec();
        spec.Rows.Add("Region");
        spec.Values.Add(new PivotValueField { Source = "Sales", Func = PivotFunc.Sum, Name = "Sum of Sales", ShowAs = PivotShowAs.PercentOfTotal });
        var L = PivotEngine.Build(spec, src);
        Eq(Math.Round(33.0 / 46, 6).ToString(System.Globalization.CultureInfo.InvariantCulture), At(L, 1, 1), "east share");
        Eq("1", At(L, 4, 1), "grand total is 100%");
        Check(L.Cells.Any(c => c.Row == 1 && c.Col == 1 && c.NumberFormat == "0.00%"), "percent format");
    }

    static void PivotRoundTrip()
    {
        var wb = Sales(out var data);
        var target = wb.AddWorksheet("Pivot");
        var info = new PivotInfo { Sheet = "Pivot", Name = "PivotTable1", SourceSheet = "Data", SourceRect = new CellRect(1, 1, 7, 4) };
        var pt = PivotSheet.Create(target, 3, 1, data.Range(1, 1, 7, 4), "PivotTable1");
        var spec = new PivotSpec { Name = "PivotTable1" };
        spec.Filters.Add(new PivotFilterField { Source = "Year" });
        spec.Rows.Add("Region");
        spec.Columns.Add("Product");
        spec.Values.Add(new PivotValueField { Source = "Sales", Func = PivotFunc.Average, Name = "Average of Sales" });
        spec.GrandRows = false;
        spec.GrandCols = false;
        var src = PivotSheet.ReadSource(wb, info);
        Check(src != null && src.Fields.Count == 4, "source read");
        spec.Filters[0].Selected = new List<string> { "2026" };
        pt = PivotSheet.WriteSpec(pt, spec, info);
        var L = PivotEngine.Build(spec, src);
        int row = 3; if (row - L.FilterRows < 1) row = 1 + L.FilterRows;
        info.Area = PivotSheet.Render(target, L, row, 1, null);
        Eq("Year", target.Cell(info.Area.R1, 1).GetString(), "filter rendered");
        var back = PivotSheet.ReadSpec(pt, info);
        CollectionEq(spec.Rows, back.Rows, "rows read back in memory");
        CollectionEq(spec.Columns, back.Columns, "columns read back in memory");
        Eq(PivotFunc.Average, back.Values.Single().Func, "function read back in memory");
        Eq(false, back.GrandRows, "grand rows in memory");
        Eq(false, back.GrandCols, "grand columns in memory");

        var path = Path.Combine(Path.GetTempPath(), "valco-pivot-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            wb.SaveAs(path);
            ExtrasIO.Write(path, wb, new[] { info }, null, null);
            var x = ExtrasIO.Read(path);
            Eq(1, x.PivotParts, "pivot part saved");
            var pi = x.Pivots.Single();
            Eq("PivotTable1", pi.Name, "pivot name in file");
            Eq("Pivot", pi.Sheet, "pivot sheet in file");
            Eq("Data", pi.SourceSheet, "source sheet in file");
            Eq("A1:D7", pi.SourceRect.Address, "source range in file");
            using var wb2 = new XLWorkbook(path);
            var pt2 = PivotSheet.All(wb2.Worksheet("Pivot")).Single();
            var spec2 = PivotSheet.ReadSpec(pt2, pi);
            CollectionEq(new[] { "2026" }, spec2.Filters.Single().Selected ?? new List<string>(), "filter selection after reload");
            CollectionEq(spec.Rows, spec2.Rows, "rows after reload");
            CollectionEq(spec.Columns, spec2.Columns, "columns after reload");
            CollectionEq(new[] { "Year" }, spec2.Filters.Select(f => f.Source), "filters after reload");
            Eq("Average of Sales", spec2.Values.Single().Name, "value name after reload");
            Eq(PivotFunc.Average, spec2.Values.Single().Func, "function after reload");
            Eq(false, spec2.GrandRows, "grand rows after reload");
            Eq(false, spec2.GrandCols, "grand columns after reload");
            // and it survives a second save (undo snapshots do this all the time)
            var path2 = path + "2.xlsx";
            wb2.SaveAs(path2);
            ExtrasIO.Write(path2, wb2, new[] { pi }, null, null);
            using var wb3 = new XLWorkbook(path2);
            Eq(1, PivotSheet.All(wb3.Worksheet("Pivot")).Count(), "pivot after second save");
            File.Delete(path2);
        }
        finally { try { File.Delete(path); } catch { } }
    }

    static void PivotRewrite()
    {
        var wb = Sales(out var data);
        var target = wb.AddWorksheet("Pivot");
        var pt = PivotSheet.Create(target, 3, 1, data.Range(1, 1, 7, 4), "PivotTable1");
        var src = PivotSource.Read(data, new CellRect(1, 1, 7, 4));
        var info = new PivotInfo { Sheet = "Pivot", Name = "PivotTable1", SourceSheet = "Data", SourceRect = new CellRect(1, 1, 7, 4) };
        var steps = new List<PivotSpec>();
        var a = new PivotSpec(); a.Rows.Add("Region"); a.Values.Add(new PivotValueField { Source = "Sales", Func = PivotFunc.Sum, Name = "Sum of Sales" }); steps.Add(a);
        var b = a.Clone(); b.Columns.Add("Product"); b.Filters.Add(new PivotFilterField { Source = "Year" }); b.Rows.Clear(); steps.Add(b);
        var c = b.Clone(); c.GrandRows = false; c.GrandCols = false; steps.Add(c);
        var d = c.Clone(); d.Filters[0].Selected = new List<string> { "2026" }; steps.Add(d);
        var e = d.Clone(); e.Values.Add(new PivotValueField { Source = "Product", Func = PivotFunc.Count, Name = "Count of Product" }); steps.Add(e);
        var f = new PivotSpec(); steps.Add(f);
        int n = 0;
        foreach (var s in steps)
        {
            n++;
            pt = PivotSheet.WriteSpec(pt, s, info);
            var back = PivotSheet.ReadSpec(pt, info);
            CollectionEq(s.Rows, back.Rows, $"step {n} rows");
            CollectionEq(s.Columns, back.Columns, $"step {n} columns");
            CollectionEq(s.Filters.Select(x => x.Source), back.Filters.Select(x => x.Source), $"step {n} filters");
            CollectionEq(s.Filters.Select(x => x.Selected == null ? "*" : string.Join(",", x.Selected)), back.Filters.Select(x => x.Selected == null ? "*" : string.Join(",", x.Selected)), $"step {n} filter items");
            CollectionEq(s.Values.Select(x => x.Name + "/" + x.Func), back.Values.Select(x => x.Name + "/" + x.Func), $"step {n} values");
            Eq(s.GrandRows, back.GrandRows, $"step {n} grand rows");
            Eq(s.GrandCols, back.GrandCols, $"step {n} grand columns");
        }
        var path = Path.Combine(Path.GetTempPath(), "valco-rewrite-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try { wb.SaveAs(path); ExtrasIO.Write(path, wb, new[] { info }, null, null); using var wb2 = new XLWorkbook(path); Eq(1, PivotSheet.All(wb2.Worksheet("Pivot")).Count(), "saves after rewrites"); }
        finally { try { File.Delete(path); } catch { } }
    }

    // ------------------------------------------------------------------ what-if
    static void GoalSeek()
    {
        var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("S");
        ws.Cell("A1").Value = 1;
        ws.Cell("B1").FormulaA1 = "A1*A1+3";
        var r = WhatIf.GoalSeek(wb, ws.Cell("B1"), ws.Cell("A1"), 12);
        Check(r.Found, "goal seek found");
        Check(Math.Abs(ws.Cell("A1").GetDouble() - 3) < 0.01, "A1 ~ 3 (got " + ws.Cell("A1").GetDouble() + ")");
        // loan payment: what rate gives a 500 payment?
        ws.Cell("C1").Value = 0.05;
        ws.Cell("D1").FormulaA1 = "-PMT(C1/12,60,25000)";
        var r2 = WhatIf.GoalSeek(wb, ws.Cell("D1"), ws.Cell("C1"), 500);
        Check(r2.Found, "rate found");
        Check(Math.Abs(ws.Cell("D1").GetDouble() - 500) < 0.01, "payment 500 (got " + ws.Cell("D1").GetDouble() + ")");
        // no solution: x^2 + 3 = 1
        ws.Cell("A1").Value = 1;
        var r3 = WhatIf.GoalSeek(wb, ws.Cell("B1"), ws.Cell("A1"), 1);
        Check(!r3.Found, "no solution reported");
    }

    static void DataTableColumn()
    {
        var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("S");
        ws.Cell("A1").Value = 5;
        ws.Cell("D1").FormulaA1 = "A1*10";
        ws.Cell("E1").FormulaA1 = "A1+1";
        ws.Cell("C2").Value = 1; ws.Cell("C3").Value = 2; ws.Cell("C4").Value = 3;
        var dt = new DataTableDef { Sheet = "S", Range = new CellRect(1, 3, 4, 5), ColInput = "A1" };
        WhatIf.Fill(wb, dt);
        Eq(10.0, ws.Cell("D2").GetDouble(), "D2");
        Eq(30.0, ws.Cell("D4").GetDouble(), "D4");
        Eq(4.0, ws.Cell("E4").GetDouble(), "E4");
        Eq(5.0, ws.Cell("A1").GetDouble(), "input put back");
        Eq(50.0, ws.Cell("D1").GetDouble(), "formula back to normal");
    }

    static void DataTable2D()
    {
        var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("S");
        ws.Cell("A1").Value = 1; ws.Cell("A2").Value = 1;
        ws.Cell("C3").FormulaA1 = "A1*A2";
        ws.Cell("D3").Value = 2; ws.Cell("E3").Value = 3;   // row input values (A1)
        ws.Cell("C4").Value = 10; ws.Cell("C5").Value = 20; // column input values (A2)
        var dt = new DataTableDef { Sheet = "S", Range = new CellRect(3, 3, 5, 5), RowInput = "A1", ColInput = "A2" };
        WhatIf.Fill(wb, dt);
        Eq(20.0, ws.Cell("D4").GetDouble(), "2 x 10");
        Eq(60.0, ws.Cell("E5").GetDouble(), "3 x 20");
    }

    static void ExtrasRoundTrip()
    {
        var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("S");
        ws.Cell("A1").Value = 5;
        ws.Cell("D1").FormulaA1 = "A1*10";
        ws.Cell("C2").Value = 1; ws.Cell("C3").Value = 2;
        var dt = new DataTableDef { Sheet = "S", Range = new CellRect(1, 3, 3, 4), ColInput = "A1" };
        WhatIf.Fill(wb, dt);
        var sc = new ScenarioDef { Sheet = "S", Name = "Best case", Comment = "Created by test", User = "test" };
        sc.Inputs.Add(("A1", "100"));
        var path = Path.Combine(Path.GetTempPath(), "valco-extras-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            wb.SaveAs(path);
            ExtrasIO.Write(path, wb, null, new[] { dt }, new[] { sc });
            var x = ExtrasIO.Read(path);
            var d2 = x.DataTables.Single();
            Eq("C1:D3", d2.Range.Address, "data table range");
            Eq("A1", d2.ColInput, "column input");
            Eq(null, d2.RowInput, "no row input");
            Eq(20.0, x.TableValues["S"][(3, 4)].GetNumber(), "cached result");
            var s2 = x.Scenarios.Single();
            Eq("Best case", s2.Name, "scenario name");
            Eq("A1", s2.Inputs.Single().Cell, "scenario cell");
            Eq("100", s2.Inputs.Single().Value, "scenario value");
            // ClosedXML still opens the file (and keeps the values)
            using var wb2 = new XLWorkbook(path);
            Check(wb2.Worksheet("S").Cell("A1").GetDouble() == 5, "file still opens");
        }
        finally { try { File.Delete(path); } catch { } }
    }

    static void ScenarioResults()
    {
        var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("S");
        ws.Cell("A1").Value = 2; ws.Cell("A2").Value = 3;
        ws.Cell("B1").FormulaA1 = "A1*A2";
        var sc = new ScenarioDef { Sheet = "S", Name = "Big" };
        sc.Inputs.Add(("A1", "10")); sc.Inputs.Add(("A2", "4"));
        var res = WhatIf.Results(wb, ws, sc, new List<CellRect> { new CellRect(1, 2, 1, 2) });
        Eq(40.0, res[0].GetNumber(), "result with scenario");
        Eq(6.0, ws.Cell("B1").GetDouble(), "sheet put back");
        WhatIf.Show(ws, sc);
        Eq(40.0, ws.Cell("B1").GetDouble(), "show scenario");
    }

    // ------------------------------------------------------------------ formula auditing
    static void AuditRefs()
    {
        var wb = new XLWorkbook();
        var a = wb.AddWorksheet("A"); wb.AddWorksheet("Other Sheet");
        a.Cell("H1").Value = 1;
        wb.DefinedNames.Add("Rate", a.Range("H1"));
        var refs = Audit.References(wb, "A", "=SUM(B1:B3)+'Other Sheet'!$C$2*Rate+IF(D:D=\"A1\",1:2,LOG10(4))");
        var text = refs.Select(r => r.ToString()).ToList();
        Check(text.Contains("A!B1:B3"), "range: " + string.Join(" ", text));
        Check(text.Contains("Other Sheet!C2"), "other sheet: " + string.Join(" ", text));
        Check(text.Contains("A!H1"), "defined name: " + string.Join(" ", text));
        Check(text.Contains("A!D1:D1048576"), "whole column: " + string.Join(" ", text));
        Check(text.Contains("A!A1:XFD2"), "whole rows: " + string.Join(" ", text));
        Check(!text.Any(t => t.EndsWith("!A1")), "text in quotes isn't a reference");
        Eq(5, refs.Count, "reference count");
    }

    static void AuditTrace()
    {
        var wb = new XLWorkbook();
        var s = wb.AddWorksheet("S"); var t = wb.AddWorksheet("T");
        s.Cell("A1").Value = 2; s.Cell("A2").Value = 3;
        s.Cell("B1").FormulaA1 = "A1*A2";
        s.Cell("C1").FormulaA1 = "B1+1";
        t.Cell("A1").FormulaA1 = "S!C1*2";
        var deps = Audit.Dependents(wb, "S", 1, 2);
        Eq("S!C1", string.Join(",", deps.Select(d => $"{d.Sheet}!{ValcoSpreadsheets.Model.A1.Cell(d.Row, d.Col)}")), "dependents of B1");
        var ts = new TraceSet();
        Eq(1, ts.TracePrecedents(wb, "S", 1, 3), "first level: C1 <- B1");
        Eq(2, ts.TracePrecedents(wb, "S", 1, 3), "second level: B1 <- A1, A2");
        Eq(0, ts.TracePrecedents(wb, "S", 1, 3), "nothing more");
        Eq(1, ts.TraceDependents(wb, "S", 1, 3), "C1 -> T!A1");
        Check(ts.Arrows.Single(x => x.Dependent).External, "dependent on another sheet is external");
        ts.Remove(false);
        Eq(1, ts.Arrows.Count, "remove precedent arrows keeps the dependent one");
        // errors
        s.Cell("D1").FormulaA1 = "1/0"; s.Cell("D2").FormulaA1 = "D1+1";
        var te = new TraceSet();
        Check(te.TraceError(wb, "S", 2, 4) >= 1 && te.Arrows.Any(x => x.Error), "trace error is red");
        // circular
        s.Cell("E1").FormulaA1 = "E2+1"; s.Cell("E2").FormulaA1 = "E1+1";
        var circ = Audit.Circular(wb, 10).Select(r => r.ToString()).ToList();
        Check(circ.Contains("S!E1") && circ.Contains("S!E2") && circ.Count == 2, "circular: " + string.Join(" ", circ));
    }

    static void WatchRoundTrip()
    {
        var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("S");
        ws.Cell("A1").Value = 5;
        ws.Cell("B2").FormulaA1 = "A1*2";
        var path = Path.Combine(Path.GetTempPath(), "valco-watch-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            wb.SaveAs(path);
            ExtrasIO.Write(path, wb, null, null, null, new[] { ("S", "B2"), ("S", "A1") });
            var x = ExtrasIO.Read(path);
            Eq("S!B2,S!A1", string.Join(",", x.Watches.Select(w => w.Sheet + "!" + w.Cell)), "watches");
            using var wb2 = new XLWorkbook(path);
            Eq(10.0, wb2.Worksheet("S").Cell("B2").GetDouble(), "file still opens");
        }
        finally { try { File.Delete(path); } catch { } }
    }

    static void PivotHidden()
    {
        var src = Src();
        var spec = new PivotSpec();
        spec.Rows.Add("Region");
        spec.Values.Add(new PivotValueField { Source = "Sales", Func = PivotFunc.Sum, Name = "Sum of Sales" });
        spec.Hidden["Region"] = new List<string> { "north" };
        var L = PivotEngine.Build(spec, src);
        Eq("East", At(L, 1, 0), "East shown");
        Eq("West", At(L, 2, 0), "North hidden");
        Eq("Grand Total", At(L, 3, 0), "grand total row");
        Eq("45", At(L, 3, 1), "grand total leaves the hidden item out");
        Eq(1, spec.Clone().Hidden["Region"].Count, "clone keeps hidden items");

        // in the file: h="1" on the row field's item
        var wb = Sales(out var data);
        var target = wb.AddWorksheet("Pivot");
        var info = new PivotInfo { Sheet = "Pivot", Name = "PivotTable1", SourceSheet = "Data", SourceRect = new CellRect(1, 1, 7, 4) };
        var pt = PivotSheet.Create(target, 3, 1, data.Range(1, 1, 7, 4), "PivotTable1");
        pt.Theme = XLPivotTableTheme.PivotStyleMedium9; pt.ShowRowStripes = true;
        pt = PivotSheet.WriteSpec(pt, spec, info);
        Eq(XLPivotTableTheme.PivotStyleMedium9, pt.Theme, "style kept when the layout is rebuilt");
        Check(pt.ShowRowStripes, "banded rows kept when the layout is rebuilt");
        Check(PivotSheet.LookOf(pt).HeadFont.Equals(XLColor.White), "Medium 9 has white header text");
        Eq("north", string.Join(",", info.Hidden["Region"]).ToLowerInvariant(), "hidden kept in the info");
        var path = Path.Combine(Path.GetTempPath(), "valco-hidden-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            wb.SaveAs(path);
            ExtrasIO.Write(path, wb, new[] { info }, null, null);
            var pi = ExtrasIO.Read(path).Pivots.Single();
            Check(pi.Hidden.TryGetValue("Region", out var h) && h.Count == 1 && string.Equals(h[0], "North", StringComparison.OrdinalIgnoreCase), "hidden item read back: " + (pi.Hidden.TryGetValue("Region", out var hh) ? string.Join(",", hh) : "none"));
            using var wb2 = new XLWorkbook(path);
            var back = PivotSheet.ReadSpec(PivotSheet.All(wb2.Worksheet("Pivot")).Single(), pi);
            Eq(1, back.HiddenOf("Region").Count, "spec after reload");
            Eq(XLPivotTableTheme.PivotStyleMedium9, PivotSheet.All(wb2.Worksheet("Pivot")).Single().Theme, "style after reload");
        }
        finally { try { File.Delete(path); } catch { } }
    }

    static void FilterSave()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("DVDs");
        ws.Cell(1, 1).Value = "Title"; ws.Cell(1, 2).Value = "Genre"; ws.Cell(1, 3).Value = "Year";
        string[] g = { "Drama", "Comedy", "Horror" };
        for (int r = 2; r <= 10; r++) { ws.Cell(r, 1).Value = "Movie " + r; ws.Cell(r, 2).Value = g[r % 3]; ws.Cell(r, 3).Value = 1990 + r; }
        ws.Range("A1:C10").SetAutoFilter();
        // what drawing the filter buttons and opening a dropdown used to do: ask for columns without filtering them
        _ = ws.AutoFilter.Column(1).FilterType;
        _ = ws.AutoFilter.Column(3).FilterType;
        ws.AutoFilter.Column(2).AddFilter("Drama");
        Eq(XLFilterType.Regular, FilterFix.TypeOf(ws.AutoFilter, 2), "filtered column type");
        Eq(XLFilterType.None, FilterFix.TypeOf(ws.AutoFilter, 3), "empty column type");
        bool threw = false;
        try { using var probe = new MemoryStream(); wb.SaveAs(probe); } catch (NotSupportedException) { threw = true; }
        Check(threw, "ClosedXML still throws on an empty filter column (if not, FilterFix may be unneeded)");
        FilterFix.Prune(wb);
        var ms = new MemoryStream();
        Exception err = null;
        try { wb.SaveAs(ms); } catch (Exception e) { err = e; }
        Check(err == null, "saves after Prune: " + err?.Message);
        ms.Position = 0;
        using var wb2 = new XLWorkbook(ms);
        Eq(XLFilterType.Regular, FilterFix.TypeOf(wb2.Worksheet(1).AutoFilter, 2), "filter kept after save");
    }
}
