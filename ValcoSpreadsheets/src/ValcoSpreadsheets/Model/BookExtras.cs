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
        /// <summary>Report filter selections (field -> shown items). Kept here, and written into the file on save.</summary>
        public Dictionary<string, List<string>> FilterSel = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Row and column label items that are filtered out (field -> hidden items); saved as h="1" items.</summary>
        public Dictionary<string, List<string>> Hidden = new(StringComparer.OrdinalIgnoreCase);
        public PivotInfo Clone()
        {
            var c = (PivotInfo)MemberwiseClone();
            c.FilterSel = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in FilterSel) c.FilterSel[kv.Key] = kv.Value?.ToList();
            c.Hidden = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in Hidden) c.Hidden[kv.Key] = kv.Value?.ToList();
            return c;
        }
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
            /// <summary>Watch Window cells (sheet, A1 address).</summary>
            public List<(string Sheet, string Cell)> Watches = new();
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
                        try { ReadSelections(def, cdp == null ? null : Load(cdp).Root, info); } catch { }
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
                var watches = x.Root.Element(M + "cellWatches");
                if (watches != null)
                    foreach (var w in watches.Elements(M + "cellWatch"))
                        if ((string)w.Attribute("r") is string wr && wr.Length > 0) res.Watches.Add((name, wr));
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

        /// <summary>
        /// Finishes a saved .xlsx: drops PivotTable parts ClosedXML left behind, and writes report filter selections,
        /// data tables and scenarios (ClosedXML keeps none of them).
        /// </summary>
        public static void Write(string path, XLWorkbook wb, IEnumerable<PivotInfo> pivots, IEnumerable<DataTableDef> tables, IEnumerable<ScenarioDef> scenarios,
            IEnumerable<(string Sheet, string Cell)> watches = null)
        {
            using var doc = SpreadsheetDocument.Open(path, true);
            Write(doc, wb, pivots, tables, scenarios, watches);
        }

        public static void Write(SpreadsheetDocument doc, XLWorkbook wb, IEnumerable<PivotInfo> pivots, IEnumerable<DataTableDef> tables, IEnumerable<ScenarioDef> scenarios,
            IEnumerable<(string Sheet, string Cell)> watches = null)
        {
            var wbp = doc.WorkbookPart;
            if (wbp == null) return;
            var wbx = Load(wbp);
            if (wb != null) CleanPivotParts(wbp, wbx, wb);
            var pvs = (pivots ?? Enumerable.Empty<PivotInfo>()).Where(p => p.FilterSel.Count > 0 || p.Hidden.Count > 0).ToList();
            if (pvs.Count > 0) WriteSelections(wbp, wbx, pvs);
            var dts = (tables ?? Enumerable.Empty<DataTableDef>()).ToList();
            var scs = (scenarios ?? Enumerable.Empty<ScenarioDef>()).ToList();
            var wts = (watches ?? Enumerable.Empty<(string Sheet, string Cell)>()).ToList();
            if (dts.Count == 0 && scs.Count == 0 && wts.Count == 0) return;
            foreach (var sh in wbx.Root.Element(M + "sheets")?.Elements(M + "sheet") ?? Enumerable.Empty<XElement>())
            {
                string name = (string)sh.Attribute("name");
                var myTables = dts.Where(d => string.Equals(d.Sheet, name, StringComparison.OrdinalIgnoreCase)).ToList();
                var myScen = scs.Where(s => string.Equals(s.Sheet, name, StringComparison.OrdinalIgnoreCase)).ToList();
                var myWatch = wts.Where(w => string.Equals(w.Sheet, name, StringComparison.OrdinalIgnoreCase)).Select(w => w.Cell).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (myTables.Count == 0 && myScen.Count == 0 && myWatch.Count == 0) continue;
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

                root.Elements(M + "cellWatches").Remove();
                if (myWatch.Count > 0)
                {
                    var el = new XElement(M + "cellWatches", myWatch.Select(c => new XElement(M + "cellWatch", new XAttribute("r", c))));
                    // CT_Worksheet order: ... rowBreaks, colBreaks, customProperties, cellWatches, ignoredErrors, smartTags, drawing ...
                    var later = new HashSet<string> { "ignoredErrors", "smartTags", "drawing", "legacyDrawing", "legacyDrawingHF", "drawingHF", "picture", "oleObjects", "controls", "webPublishItems", "tableParts", "extLst" };
                    var before = root.Elements().FirstOrDefault(e => later.Contains(e.Name.LocalName));
                    if (before != null) before.AddBeforeSelf(el); else root.Add(el);
                }

                using (var s = wsp.GetStream(FileMode.Create, FileAccess.Write)) x.Save(s);
            }
        }

        static IEnumerable<(string Name, WorksheetPart Part)> Sheets(WorkbookPart wbp, XDocument wbx)
        {
            foreach (var sh in wbx.Root.Element(M + "sheets")?.Elements(M + "sheet") ?? Enumerable.Empty<XElement>())
            {
                string rid = (string)sh.Attribute(XName.Get("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships"));
                if (rid != null && TryPart(wbp, rid) is WorksheetPart wsp) yield return ((string)sh.Attribute("name"), wsp);
            }
        }

        /// <summary>
        /// ClosedXML never removes the part of a PivotTable that was deleted or made again, so the file would
        /// keep a stale copy: parts whose PivotTable isn't in the workbook any more are removed.
        /// </summary>
        static void CleanPivotParts(WorkbookPart wbp, XDocument wbx, XLWorkbook wb)
        {
            var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ws in wb.Worksheets) foreach (var p in PivotSheet.All(ws)) live.Add(ws.Name + "\u0001" + p.Name);
            foreach (var (name, wsp) in Sheets(wbp, wbx).ToList())
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var ptp in wsp.PivotTableParts.ToList())
                {
                    string pname;
                    try { pname = (string)Load(ptp).Root.Attribute("name"); } catch { continue; }
                    var key = name + "\u0001" + pname;
                    if (!live.Contains(key) || !seen.Add(key)) wsp.DeletePart(ptp);
                }
            }
        }

        /// <summary>Removes left-behind PivotTable parts from a workbook saved to a stream (undo snapshots).</summary>
        public static void CleanPivotParts(Stream package, XLWorkbook wb)
        {
            using var doc = SpreadsheetDocument.Open(package, true);
            var wbp = doc.WorkbookPart;
            if (wbp == null) return;
            CleanPivotParts(wbp, Load(wbp), wb);
        }

        // ---------------------------------------------------------------- report filter selections
        /// <summary>The text of each shared item of a cache field, as Valco shows items.</summary>
        static List<string> SharedItems(XElement cacheDef, int field)
        {
            var cf = cacheDef?.Element(M + "cacheFields")?.Elements(M + "cacheField").ElementAtOrDefault(field);
            var si = cf?.Element(M + "sharedItems");
            var l = new List<string>();
            if (si == null) return l;
            foreach (var e in si.Elements())
            {
                var v = (string)e.Attribute("v");
                switch (e.Name.LocalName)
                {
                    case "n": l.Add(double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? PivotSource.ItemText(d) : v); break;
                    case "d": l.Add(DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? PivotSource.ItemText(dt) : v); break;
                    case "b": l.Add(v == "1" || v == "true" ? "TRUE" : "FALSE"); break;
                    case "m": l.Add("(blank)"); break;
                    default: l.Add(v ?? ""); break;
                }
            }
            return l;
        }

        static List<string> CacheFieldNames(XElement cacheDef) =>
            cacheDef?.Element(M + "cacheFields")?.Elements(M + "cacheField").Select(c => (string)c.Attribute("name") ?? "").ToList() ?? new List<string>();

        static void ReadSelections(XElement def, XElement cacheDef, PivotInfo info)
        {
            var names = CacheFieldNames(cacheDef);
            var pfs = def.Element(M + "pivotFields")?.Elements(M + "pivotField").ToList() ?? new List<XElement>();
            foreach (var pg in def.Element(M + "pageFields")?.Elements(M + "pageField") ?? Enumerable.Empty<XElement>())
            {
                int fld = (int?)pg.Attribute("fld") ?? -1;
                if (fld < 0 || fld >= names.Count || fld >= pfs.Count) continue;
                var shared = SharedItems(cacheDef, fld);
                var items = pfs[fld].Element(M + "items")?.Elements(M + "item").Where(i => i.Attribute("t") == null).ToList() ?? new List<XElement>();
                string Text(XElement it) { int x = (int?)it.Attribute("x") ?? -1; return x >= 0 && x < shared.Count ? shared[x] : null; }
                int? item = (int?)pg.Attribute("item");
                if (item.HasValue && item.Value >= 0 && item.Value < items.Count)
                {
                    var t = Text(items[item.Value]);
                    if (t != null) info.FilterSel[names[fld]] = new List<string> { t };
                }
                else if (items.Any(i => (string)i.Attribute("h") is "1" or "true"))
                {
                    var shown = items.Where(i => !((string)i.Attribute("h") is "1" or "true")).Select(Text).Where(t => t != null).ToList();
                    if (shown.Count > 0) info.FilterSel[names[fld]] = shown;
                }
            }
            // row and column fields: unchecked items
            for (int fld = 0; fld < pfs.Count && fld < names.Count; fld++)
            {
                var axis = (string)pfs[fld].Attribute("axis");
                if (axis != "axisRow" && axis != "axisCol") continue;
                var items = pfs[fld].Element(M + "items")?.Elements(M + "item").Where(i => i.Attribute("t") == null).ToList() ?? new List<XElement>();
                if (!items.Any(i => (string)i.Attribute("h") is "1" or "true")) continue;
                var shared = SharedItems(cacheDef, fld);
                var hidden = items.Where(i => (string)i.Attribute("h") is "1" or "true").Select(i => { int x = (int?)i.Attribute("x") ?? -1; return x >= 0 && x < shared.Count ? shared[x] : null; }).Where(t => t != null).ToList();
                if (hidden.Count > 0) info.Hidden[names[fld]] = hidden;
            }
        }

        static void WriteSelections(WorkbookPart wbp, XDocument wbx, List<PivotInfo> pivots)
        {
            foreach (var (sheet, wsp) in Sheets(wbp, wbx))
                foreach (var ptp in wsp.PivotTableParts)
                {
                    XDocument dx;
                    try { dx = Load(ptp); } catch { continue; }
                    var def = dx.Root;
                    var info = pivots.FirstOrDefault(p => string.Equals(p.Sheet, sheet, StringComparison.OrdinalIgnoreCase) && string.Equals(p.Name, (string)def.Attribute("name"), StringComparison.OrdinalIgnoreCase));
                    var cdp = ptp.PivotTableCacheDefinitionPart;
                    if (info == null || cdp == null) continue;
                    var cacheDef = Load(cdp).Root;
                    var names = CacheFieldNames(cacheDef);
                    var pfs = def.Element(M + "pivotFields")?.Elements(M + "pivotField").ToList() ?? new List<XElement>();
                    bool changed = false;
                    foreach (var pg in def.Element(M + "pageFields")?.Elements(M + "pageField") ?? Enumerable.Empty<XElement>())
                    {
                        int fld = (int?)pg.Attribute("fld") ?? -1;
                        if (fld < 0 || fld >= names.Count || fld >= pfs.Count) continue;
                        if (!info.FilterSel.TryGetValue(names[fld], out var sel) || sel == null || sel.Count == 0) continue;
                        var shared = SharedItems(cacheDef, fld);
                        var items = pfs[fld].Element(M + "items")?.Elements(M + "item").Where(i => i.Attribute("t") == null).ToList() ?? new List<XElement>();
                        bool Shown(XElement it)
                        {
                            int x = (int?)it.Attribute("x") ?? -1;
                            return x >= 0 && x < shared.Count && sel.Any(s => string.Equals(s, shared[x], StringComparison.OrdinalIgnoreCase));
                        }
                        if (items.Count == 0) continue;
                        if (sel.Count == 1)
                        {
                            int at = items.FindIndex(Shown);
                            if (at < 0) continue;
                            pg.SetAttributeValue("item", at);
                        }
                        else
                        {
                            pg.SetAttributeValue("item", null);
                            pfs[fld].SetAttributeValue("multipleItemSelectionAllowed", "1");
                            foreach (var it in items) it.SetAttributeValue("h", Shown(it) ? null : "1");
                        }
                        changed = true;
                    }
                    for (int fld = 0; fld < pfs.Count && fld < names.Count; fld++)
                    {
                        var axis = (string)pfs[fld].Attribute("axis");
                        if (axis != "axisRow" && axis != "axisCol") continue;
                        if (!info.Hidden.TryGetValue(names[fld], out var hid) || hid == null || hid.Count == 0) continue;
                        var shared = SharedItems(cacheDef, fld);
                        foreach (var it in pfs[fld].Element(M + "items")?.Elements(M + "item").Where(i => i.Attribute("t") == null) ?? Enumerable.Empty<XElement>())
                        {
                            int x = (int?)it.Attribute("x") ?? -1;
                            bool h = x >= 0 && x < shared.Count && hid.Any(t => string.Equals(t, shared[x], StringComparison.OrdinalIgnoreCase));
                            it.SetAttributeValue("h", h ? "1" : null);
                            changed = true;
                        }
                    }
                    if (changed) using (var s = ptp.GetStream(FileMode.Create, FileAccess.Write)) dx.Save(s);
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
