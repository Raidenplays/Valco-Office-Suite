using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;

namespace ValcoSpreadsheets.Model
{
    /// <summary>Where a PivotTable gets its data and which cells it fills (ClosedXML doesn't expose either).</summary>
    public class PivotInfo
    {
        public string Sheet;        // sheet the PivotTable is on
        public string Name;         // PivotTable name
        public string SourceSheet;  // source range...
        public CellRect SourceRect;
        public string SourceName;   // ...or a table / defined name
        public CellRect Area;       // cells it fills, report filters included
        public PivotInfo Clone() => (PivotInfo)MemberwiseClone();
        public string SourceText => SourceName ?? (Quote(SourceSheet) + "!" + Abs(SourceRect));

        public static string Quote(string sheet) => sheet.Any(ch => !char.IsLetterOrDigit(ch) && ch != '_') ? "'" + sheet.Replace("'", "''") + "'" : sheet;
        public static string Abs(CellRect r) =>
            r.R1 == r.R2 && r.C1 == r.C2 ? "$" + A1.Col(r.C1) + "$" + r.R1 : "$" + A1.Col(r.C1) + "$" + r.R1 + ":$" + A1.Col(r.C2) + "$" + r.R2;
    }

    /// <summary>A What-If data table: the formulas along the top row and/or left column are worked out for each input value.</summary>
    public class DataTableDef
    {
        public string Sheet;
        public CellRect Range;    // the whole selection: input values + formulas + results
        public string RowInput;   // A1 address on the same sheet (values across the top row go here)
        public string ColInput;   // A1 address (values down the left column go here)
        public CellRect Results => new CellRect(Range.R1 + 1, Range.C1 + 1, Range.R2, Range.C2);
        public bool TwoD => RowInput != null && ColInput != null;
        public DataTableDef Clone() => (DataTableDef)MemberwiseClone();
    }

    /// <summary>A Scenario Manager scenario: values for a set of changing cells.</summary>
    public class ScenarioDef
    {
        public string Sheet;
        public string Name;
        public string Comment;
        public string User;
        public bool Locked = true, Hidden;
        public List<(string Cell, string Value)> Inputs = new();
        public ScenarioDef Clone() => new ScenarioDef { Sheet = Sheet, Name = Name, Comment = Comment, User = User, Locked = Locked, Hidden = Hidden, Inputs = Inputs.ToList() };
    }

    /// <summary>Workbook parts that live beside ClosedXML's workbook and follow undo/redo with it.</summary>
    public class BookExtras
    {
        public List<PivotInfo> Pivots = new();
        public List<DataTableDef> DataTables = new();

        public BookExtras Clone() => new BookExtras
        {
            Pivots = Pivots.Select(p => p.Clone()).ToList(),
            DataTables = DataTables.Select(d => d.Clone()).ToList(),
        };

        public PivotInfo Pivot(string sheet, string name) =>
            Pivots.FirstOrDefault(p => string.Equals(p.Sheet, sheet, StringComparison.OrdinalIgnoreCase) && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

        public void RenameSheet(string oldName, string newName)
        {
            bool Is(string s) => string.Equals(s, oldName, StringComparison.OrdinalIgnoreCase);
            foreach (var p in Pivots) { if (Is(p.Sheet)) p.Sheet = newName; if (Is(p.SourceSheet)) p.SourceSheet = newName; }
            foreach (var d in DataTables) if (Is(d.Sheet)) d.Sheet = newName;
        }
    }

    /// <summary>Reads PivotTable locations, data tables and scenarios from an .xlsx, and writes data tables and scenarios back (ClosedXML keeps neither).</summary>
    public static class ExtrasIO
    {
        static readonly XNamespace M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        public class ReadResult
        {
            public List<PivotInfo> Pivots = new();
            public List<DataTableDef> DataTables = new();
            public List<ScenarioDef> Scenarios = new();
            /// <summary>Cached values of data table result cells: sheet -> (row, col) -> value.</summary>
            public Dictionary<string, Dictionary<(int, int), XLCellValue>> TableValues = new();
            public int PivotParts;
        }

        static XDocument Load(OpenXmlPart part)
        {
            using var s = part.GetStream(FileMode.Open, FileAccess.Read);
            return XDocument.Load(s);
        }

        public static ReadResult Read(string path)
        {
            var res = new ReadResult();
            using var doc = SpreadsheetDocument.Open(path, false);
            var wbp = doc.WorkbookPart;
            if (wbp == null) return res;
            var wbx = Load(wbp);
            List<string> shared = null;
            foreach (var sh in wbx.Root.Element(M + "sheets")?.Elements(M + "sheet") ?? Enumerable.Empty<XElement>())
            {
                string name = (string)sh.Attribute("name");
                string rid = (string)sh.Attribute(XName.Get("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships"));
                if (name == null || rid == null) continue;
                if (!(TryPart(wbp, rid) is WorksheetPart wsp)) continue;

                // ---- PivotTables
                foreach (var ptp in wsp.PivotTableParts)
                {
                    res.PivotParts++;
                    try
                    {
                        var def = Load(ptp).Root;
                        var loc = def.Element(M + "location");
                        if (loc == null || !A1.TryParse((string)loc.Attribute("ref"), out var body)) continue;
                        int pageRows = (int?)loc.Attribute("rowPageCount") ?? 0;
                        var info = new PivotInfo { Sheet = name, Name = (string)def.Attribute("name"), Area = body };
                        if (pageRows > 0) info.Area = new CellRect(Math.Max(1, body.R1 - pageRows - 1), body.C1, body.R2, Math.Max(body.C2, body.C1 + 1));
                        var cdp = ptp.PivotTableCacheDefinitionPart;
                        var src = cdp == null ? null : Load(cdp).Root.Element(M + "cacheSource")?.Element(M + "worksheetSource");
                        if (src != null)
                        {
                            var sref = (string)src.Attribute("ref");
                            if (sref != null && A1.TryParse(sref, out var sr)) { info.SourceRect = sr; info.SourceSheet = (string)src.Attribute("sheet") ?? name; }
                            else info.SourceName = (string)src.Attribute("name");
                        }
                        if (info.Name != null) res.Pivots.Add(info);
                    }
                    catch { }
                }

                // ---- data tables and scenarios live in the sheet XML
                XDocument x;
                try { x = Load(wsp); } catch { continue; }
                foreach (var f in x.Root.Descendants(M + "f").Where(f => (string)f.Attribute("t") == "dataTable"))
                {
                    if (!A1.TryParse((string)f.Attribute("ref"), out var results)) continue;
                    bool twoD = (string)f.Attribute("dt2D") is "1" or "true";
                    bool rowInput = (string)f.Attribute("dtr") is "1" or "true";
                    string r1 = (string)f.Attribute("r1"), r2 = (string)f.Attribute("r2");
                    var dt = new DataTableDef { Sheet = name, Range = new CellRect(results.R1 - 1, results.C1 - 1, results.R2, results.C2) };
                    if (dt.Range.R1 < 1 || dt.Range.C1 < 1) continue;
                    if (twoD) { dt.RowInput = r1; dt.ColInput = r2; }
                    else if (rowInput) dt.RowInput = r1;
                    else dt.ColInput = r1;
                    res.DataTables.Add(dt);
                    // the cached results, so the sheet shows them before the first recalculation
                    var vals = new Dictionary<(int, int), XLCellValue>();
                    shared ??= SharedStrings(wbp);
                    foreach (var row in x.Root.Element(M + "sheetData")?.Elements(M + "row") ?? Enumerable.Empty<XElement>())
                    {
                        int rn = (int?)row.Attribute("r") ?? 0;
                        if (rn < results.R1 || rn > results.R2) continue;
                        foreach (var c in row.Elements(M + "c"))
                        {
                            if (!A1.TryParse((string)c.Attribute("r"), out var cr) || !results.Contains(cr.R1, cr.C1)) continue;
                            var v = CellValue(c, shared);
                            if (v.HasValue) vals[(cr.R1, cr.C1)] = v.Value;
                        }
                    }
                    if (!res.TableValues.TryGetValue(name, out var all)) res.TableValues[name] = all = new Dictionary<(int, int), XLCellValue>();
                    foreach (var kv in vals) all[kv.Key] = kv.Value;
                }
                var scen = x.Root.Element(M + "scenarios");
                if (scen != null)
                    foreach (var s in scen.Elements(M + "scenario"))
                    {
                        var sd = new ScenarioDef
                        {
                            Sheet = name, Name = (string)s.Attribute("name"), Comment = (string)s.Attribute("comment"), User = (string)s.Attribute("user"),
                            Locked = (string)s.Attribute("locked") is "1" or "true", Hidden = (string)s.Attribute("hidden") is "1" or "true",
                        };
                        foreach (var ic in s.Elements(M + "inputCells")) sd.Inputs.Add(((string)ic.Attribute("r"), (string)ic.Attribute("val") ?? ""));
                        if (sd.Name != null) res.Scenarios.Add(sd);
                    }
            }
            return res;
        }

        static OpenXmlPart TryPart(WorkbookPart wbp, string rid)
        {
            try { return wbp.GetPartById(rid); } catch { return null; }
        }

        static List<string> SharedStrings(WorkbookPart wbp)
        {
            var l = new List<string>();
            try
            {
                var sp = wbp.SharedStringTablePart;
                if (sp == null) return l;
                foreach (var si in Load(sp).Root.Elements(M + "si"))
                    l.Add(string.Concat(si.Descendants(M + "t").Select(t => (string)t)));
            }
            catch { }
            return l;
        }

        static XLCellValue? CellValue(XElement c, List<string> shared)
        {
            var t = (string)c.Attribute("t");
            var v = (string)c.Element(M + "v");
            switch (t)
            {
                case "s": return int.TryParse(v, out int i) && i >= 0 && i < shared.Count ? (XLCellValue?)shared[i] : null;
                case "str": return (XLCellValue?)(v ?? "");
                case "inlineStr": return (XLCellValue?)string.Concat(c.Element(M + "is")?.Descendants(M + "t").Select(x => (string)x) ?? Enumerable.Empty<string>());
                case "b": return (XLCellValue?)(v == "1");
                case "e":
                    return (XLCellValue?)(v switch
                    {
                        "#DIV/0!" => XLError.DivisionByZero, "#N/A" => XLError.NoValueAvailable, "#NAME?" => XLError.NameNotRecognized,
                        "#NULL!" => XLError.NullValue, "#NUM!" => XLError.NumberInvalid, "#REF!" => XLError.CellReference, _ => XLError.IncompatibleValue
                    });
                default:
                    if (v == null) return null;
                    return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (XLCellValue?)null;
            }
        }

        /// <summary>Puts data tables and scenarios into a saved .xlsx.</summary>
        public static void Write(string path, IEnumerable<DataTableDef> tables, IEnumerable<ScenarioDef> scenarios)
        {
            var dts = tables.ToList();
            var scs = scenarios.ToList();
            if (dts.Count == 0 && scs.Count == 0) return;
            using var doc = SpreadsheetDocument.Open(path, true);
            var wbp = doc.WorkbookPart;
            var wbx = Load(wbp);
            foreach (var sh in wbx.Root.Element(M + "sheets")?.Elements(M + "sheet") ?? Enumerable.Empty<XElement>())
            {
                string name = (string)sh.Attribute("name");
                var myTables = dts.Where(d => string.Equals(d.Sheet, name, StringComparison.OrdinalIgnoreCase)).ToList();
                var myScen = scs.Where(s => string.Equals(s.Sheet, name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (myTables.Count == 0 && myScen.Count == 0) continue;
                string rid = (string)sh.Attribute(XName.Get("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships"));
                if (!(TryPart(wbp, rid) is WorksheetPart wsp)) continue;
                var x = Load(wsp);
                var root = x.Root;

                foreach (var dt in myTables)
                {
                    var res = dt.Results;
                    var c = FindCell(root, res.R1, res.C1, true);
                    if (c == null) continue;
                    c.Elements(M + "f").Remove();
                    var f = new XElement(M + "f", new XAttribute("t", "dataTable"), new XAttribute("ref", res.Address),
                        new XAttribute("dt2D", dt.TwoD ? "1" : "0"), new XAttribute("dtr", dt.TwoD || dt.ColInput == null ? "1" : "0"));
                    if (dt.TwoD) { f.Add(new XAttribute("r1", dt.RowInput)); f.Add(new XAttribute("r2", dt.ColInput)); }
                    else f.Add(new XAttribute("r1", dt.RowInput ?? dt.ColInput));
                    c.AddFirst(f);
                }

                root.Elements(M + "scenarios").Remove();
                if (myScen.Count > 0)
                {
                    var el = new XElement(M + "scenarios", new XAttribute("current", "0"), new XAttribute("show", "0"));
                    foreach (var s in myScen)
                    {
                        var se = new XElement(M + "scenario", new XAttribute("name", s.Name), new XAttribute("count", s.Inputs.Count));
                        if (s.Locked) se.Add(new XAttribute("locked", "1"));
                        if (s.Hidden) se.Add(new XAttribute("hidden", "1"));
                        if (!string.IsNullOrEmpty(s.User)) se.Add(new XAttribute("user", s.User));
                        if (!string.IsNullOrEmpty(s.Comment)) se.Add(new XAttribute("comment", s.Comment));
                        foreach (var (cell, val) in s.Inputs) se.Add(new XElement(M + "inputCells", new XAttribute("r", cell), new XAttribute("val", val ?? "")));
                        el.Add(se);
                    }
                    // CT_Worksheet order: sheetData, sheetCalcPr, sheetProtection, protectedRanges, scenarios, autoFilter...
                    var after = root.Elements().LastOrDefault(e => e.Name.LocalName is "sheetData" or "sheetCalcPr" or "sheetProtection" or "protectedRanges");
                    if (after != null) after.AddAfterSelf(el); else root.Add(el);
                }

                using (var s = wsp.GetStream(FileMode.Create, FileAccess.Write)) x.Save(s);
            }
        }

        /// <summary>The &lt;c&gt; element of a cell in the sheet XML; made (in order) when asked and missing.</summary>
        static XElement FindCell(XElement root, int r, int col, bool create)
        {
            var data = root.Element(M + "sheetData");
            if (data == null) return null;
            var row = data.Elements(M + "row").FirstOrDefault(e => (int?)e.Attribute("r") == r);
            string addr = A1.Cell(r, col);
            if (row == null)
            {
                if (!create) return null;
                row = new XElement(M + "row", new XAttribute("r", r));
                var next = data.Elements(M + "row").FirstOrDefault(e => ((int?)e.Attribute("r") ?? 0) > r);
                if (next != null) next.AddBeforeSelf(row); else data.Add(row);
            }
            foreach (var c in row.Elements(M + "c"))
            {
                if (!A1.TryParse((string)c.Attribute("r"), out var cr)) continue;
                if (cr.C1 == col) return c;
                if (cr.C1 > col)
                {
                    if (!create) return null;
                    var nc = new XElement(M + "c", new XAttribute("r", addr));
                    c.AddBeforeSelf(nc);
                    return nc;
                }
            }
            if (!create) return null;
            var last = new XElement(M + "c", new XAttribute("r", addr));
            row.Add(last);
            return last;
        }
    }
}
