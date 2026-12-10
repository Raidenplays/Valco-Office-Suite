using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ClosedXML.Excel;

namespace ValcoSpreadsheets.Model
{
    public enum PivotFunc { Sum, Count, Average, Max, Min, Product, CountNumbers, StdDev, StdDevp, Var, Varp }
    public enum PivotShowAs { Normal, PercentOfTotal, PercentOfColumn, PercentOfRow }
    public enum PivotZone { Filters, Columns, Rows, Values }

    public class PivotValueField
    {
        public string Source;
        public string Name;
        public PivotFunc Func;
        public PivotShowAs ShowAs;
        public PivotValueField Clone() => (PivotValueField)MemberwiseClone();
    }

    public class PivotFilterField
    {
        public string Source;
        /// <summary>Item texts that are shown; null shows everything.</summary>
        public List<string> Selected;
        public PivotFilterField Clone() => new PivotFilterField { Source = Source, Selected = Selected?.ToList() };
    }

    /// <summary>The layout of a PivotTable: which fields are where. Kept in ClosedXML's pivot table so Excel opens it as a real PivotTable.</summary>
    public class PivotSpec
    {
        public string Name;
        public List<PivotFilterField> Filters = new();
        public List<string> Columns = new();
        public List<string> Rows = new();
        public List<PivotValueField> Values = new();
        public bool GrandRows = true, GrandCols = true, Subtotals = true;
        /// <summary>Row and column label items unchecked in the field's filter (field -> item texts); they're left out of the report and its totals.</summary>
        public Dictionary<string, List<string>> Hidden = new(StringComparer.OrdinalIgnoreCase);

        public PivotSpec Clone() => new PivotSpec
        {
            Name = Name, Filters = Filters.Select(f => f.Clone()).ToList(), Columns = Columns.ToList(), Rows = Rows.ToList(),
            Values = Values.Select(v => v.Clone()).ToList(), GrandRows = GrandRows, GrandCols = GrandCols, Subtotals = Subtotals,
            Hidden = new Dictionary<string, List<string>>(Hidden.Where(kv => kv.Value != null && kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase)
        };

        /// <summary>The hidden items of a row or column field (empty when all are shown).</summary>
        public List<string> HiddenOf(string field) => Hidden.TryGetValue(field, out var h) && h != null ? h : new List<string>();

        public bool Uses(string field) =>
            Filters.Any(f => Same(f.Source, field)) || Columns.Any(c => Same(c, field)) || Rows.Any(r => Same(r, field)) || Values.Any(v => Same(v.Source, field));

        public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        public static string FuncName(PivotFunc f) => f switch
        {
            PivotFunc.Sum => "Sum", PivotFunc.Count => "Count", PivotFunc.Average => "Average", PivotFunc.Max => "Max", PivotFunc.Min => "Min",
            PivotFunc.Product => "Product", PivotFunc.CountNumbers => "Count", PivotFunc.StdDev => "StdDev", PivotFunc.StdDevp => "StdDevp",
            PivotFunc.Var => "Var", PivotFunc.Varp => "Varp", _ => "Sum"
        };

        /// <summary>"Sum of Sales", made unique among the value fields like Excel ("Sum of Sales2").</summary>
        public string DefaultValueName(PivotFunc f, string source, PivotValueField except = null)
        {
            var baseName = FuncName(f) + " of " + source;
            var name = baseName;
            for (int i = 2; Values.Any(v => v != except && Same(v.Name, name)); i++) name = baseName + i;
            return name;
        }

        /// <summary>Removes a field from every area.</summary>
        public void Remove(string field)
        {
            Filters.RemoveAll(f => Same(f.Source, field));
            Columns.RemoveAll(c => Same(c, field));
            Rows.RemoveAll(r => Same(r, field));
            Values.RemoveAll(v => Same(v.Source, field));
            Hidden.Remove(field);
        }
    }

    /// <summary>The source records of a PivotTable: the header row gives the field names.</summary>
    public class PivotSource
    {
        public List<string> Fields = new();
        public List<XLCellValue[]> Records = new();

        public int IndexOf(string field) => Fields.FindIndex(f => PivotSpec.Same(f, field));

        public static PivotSource Read(IXLWorksheet ws, CellRect r)
        {
            var src = new PivotSource();
            int lastRow = r.R2, lastCol = r.C2;
            // whole columns / rows: only the used part
            var used = ws.LastCellUsed(XLCellsUsedOptions.Contents);
            if (used != null)
            {
                lastRow = Math.Min(lastRow, Math.Max(r.R1, used.Address.RowNumber));
                lastCol = Math.Min(lastCol, Math.Max(r.C1, used.Address.ColumnNumber));
            }
            for (int c = r.C1; c <= lastCol; c++)
            {
                var v = Safe(ws.Cell(r.R1, c));
                src.Fields.Add(v.IsBlank ? "" : ItemText(v));
            }
            for (int row = r.R1 + 1; row <= lastRow; row++)
            {
                var rec = new XLCellValue[src.Fields.Count];
                for (int c = 0; c < rec.Length; c++) rec[c] = Safe(ws.Cell(row, r.C1 + c));
                src.Records.Add(rec);
            }
            return src;
        }

        static XLCellValue Safe(IXLCell c)
        {
            try { return c.Value; } catch { return Blank.Value; }
        }

        /// <summary>Why this range can't hold a PivotTable (Excel's own messages), or null.</summary>
        public static string Problem(IXLWorksheet ws, CellRect r)
        {
            if (r.Rows < 1) return "The reference isn't valid.";
            for (int c = r.C1; c <= Math.Min(r.C2, r.C1 + 16383); c++)
            {
                if (c > r.C1 && ws.LastCellUsed(XLCellsUsedOptions.Contents) is IXLCell last && c > last.Address.ColumnNumber) break;
                var v = ws.Cell(r.R1, c);
                if (v.IsEmpty()) return "The PivotTable field name is not valid. To create a PivotTable report, you must use data that is organized as a list with labeled columns. If you are changing the name of a PivotTable field, you must type a new name for the field.";
            }
            return null;
        }

        public static string ItemText(XLCellValue v)
        {
            switch (v.Type)
            {
                case XLDataType.Blank: return "(blank)";
                case XLDataType.Number: return v.GetNumber().ToString(CultureInfo.CurrentCulture);
                case XLDataType.Text: return v.GetText();
                case XLDataType.Boolean: return v.GetBoolean() ? "TRUE" : "FALSE";
                case XLDataType.DateTime:
                    var d = v.GetDateTime();
                    return d.TimeOfDay == TimeSpan.Zero ? d.ToString("d", CultureInfo.CurrentCulture) : d.ToString("g", CultureInfo.CurrentCulture);
                case XLDataType.TimeSpan: return v.GetTimeSpan().ToString();
                case XLDataType.Error: return v.ToString();
                default: return v.ToString();
            }
        }

        /// <summary>Items that are the same to a PivotTable get the same key (text ignores case, like Excel).</summary>
        public static string Key(XLCellValue v)
        {
            switch (v.Type)
            {
                case XLDataType.Blank: return "\u0002";
                case XLDataType.Number: case XLDataType.DateTime: case XLDataType.TimeSpan:
                    return "n" + v.GetUnifiedNumber().ToString("R", CultureInfo.InvariantCulture);
                case XLDataType.Text: return "t" + v.GetText().ToUpperInvariant();
                case XLDataType.Boolean: return "b" + (v.GetBoolean() ? "1" : "0");
                default: return "e" + v.ToString();
            }
        }

        /// <summary>Excel's item order: numbers and dates, then text A-Z, then TRUE/FALSE, then errors, blank last.</summary>
        public static int Compare(XLCellValue a, XLCellValue b)
        {
            int Rank(XLCellValue v) => v.Type switch
            {
                XLDataType.Number or XLDataType.DateTime or XLDataType.TimeSpan => 0,
                XLDataType.Text => 1, XLDataType.Boolean => 2, XLDataType.Error => 3, _ => 4
            };
            int ra = Rank(a), rb = Rank(b);
            if (ra != rb) return ra.CompareTo(rb);
            switch (ra)
            {
                case 0: return a.GetUnifiedNumber().CompareTo(b.GetUnifiedNumber());
                case 1: return string.Compare(a.GetText(), b.GetText(), CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);
                case 2: return a.GetBoolean().CompareTo(b.GetBoolean());
                case 3: return string.CompareOrdinal(a.ToString(), b.ToString());
                default: return 0;
            }
        }
    }

    /// <summary>What a rendered cell is, so the sheet can give it the PivotTable look.</summary>
    public enum PivotCellKind { Caption, Header, RowItem, RowItemParent, ColItem, GrandLabel, Value, SubtotalValue, GrandValue, FilterName, FilterValue }

    public class PivotCell
    {
        public int Row, Col; // 0-based from the top-left of the rendered area
        public XLCellValue Value;
        public PivotCellKind Kind;
        public int Indent;
        public string NumberFormat;
        public int ValueIndex = -1; // which value field a data cell (or value heading) belongs to
        public string Field;        // the row field of a row item
    }

    /// <summary>A PivotTable worked out from its source: the cells to write, top-left first.</summary>
    public class PivotLayout
    {
        public List<PivotCell> Cells = new();
        public int Rows, Cols;
        /// <summary>Rows taken by report filters above the table (filters + the gap row).</summary>
        public int FilterRows;
        /// <summary>Rows of column headings (light blue band).</summary>
        public int HeaderRows;
        public int BodyRows => Rows - FilterRows;
    }

    /// <summary>Running totals for one value of one row/column combination.</summary>
    public class PivotAcc
    {
        public int Count, Nums;
        public double Sum, SumSq, Product = 1, Min = double.MaxValue, Max = double.MinValue;

        public void Add(XLCellValue v)
        {
            if (v.IsBlank) return;
            Count++;
            if (!v.IsUnifiedNumber) return;
            double d = v.GetUnifiedNumber();
            Nums++; Sum += d; SumSq += d * d; Product *= d;
            if (d < Min) Min = d;
            if (d > Max) Max = d;
        }

        public XLCellValue Result(PivotFunc f)
        {
            switch (f)
            {
                case PivotFunc.Count: return Count == 0 ? (XLCellValue)Blank.Value : (XLCellValue)Count;
                case PivotFunc.CountNumbers: return Nums == 0 ? (XLCellValue)Blank.Value : (XLCellValue)Nums;
            }
            if (Count == 0) return Blank.Value;
            if (Nums == 0) return f is PivotFunc.Sum or PivotFunc.Max or PivotFunc.Min or PivotFunc.Product ? (XLCellValue)0 : (XLCellValue)XLError.DivisionByZero;
            double mean = Sum / Nums;
            double ss = Math.Max(0, SumSq - Nums * mean * mean);
            switch (f)
            {
                case PivotFunc.Sum: return Sum;
                case PivotFunc.Average: return mean;
                case PivotFunc.Max: return Max;
                case PivotFunc.Min: return Min;
                case PivotFunc.Product: return Product;
                case PivotFunc.StdDev: return Nums < 2 ? (XLCellValue)XLError.DivisionByZero : (XLCellValue)Math.Sqrt(ss / (Nums - 1));
                case PivotFunc.StdDevp: return Math.Sqrt(ss / Nums);
                case PivotFunc.Var: return Nums < 2 ? (XLCellValue)XLError.DivisionByZero : (XLCellValue)(ss / (Nums - 1));
                case PivotFunc.Varp: return ss / Nums;
            }
            return Sum;
        }
    }

    /// <summary>Works out a PivotTable in Excel 2007's compact form: Row Labels down the left, Column Labels across.</summary>
    public static class PivotEngine
    {
        class Node
        {
            public XLCellValue Value;
            public string Key;
            public string Path; // keys from the top, joined
            public int Depth;
            public List<Node> Children = new();
            readonly Dictionary<string, Node> _byKey = new();
            public Node Child(XLCellValue v, string key)
            {
                if (_byKey.TryGetValue(key, out var n)) return n;
                n = new Node { Value = v, Key = key, Path = Path == null ? key : Path + "\u0001" + key, Depth = Depth + 1 };
                _byKey[key] = n; Children.Add(n);
                return n;
            }
            public void Sort()
            {
                Children.Sort((a, b) => PivotSource.Compare(a.Value, b.Value));
                foreach (var c in Children) c.Sort();
            }
        }

        enum ColKind { Item, Subtotal, Grand, All }
        class ColEntry { public Node Node; public ColKind Kind; }

        public static bool Passes(PivotSpec spec, PivotSource src, XLCellValue[] rec)
        {
            foreach (var f in spec.Filters)
            {
                if (f.Selected == null) continue;
                int i = src.IndexOf(f.Source);
                if (i < 0) continue;
                var t = PivotSource.ItemText(rec[i]);
                if (!f.Selected.Any(s => string.Equals(s, t, StringComparison.OrdinalIgnoreCase))) return false;
            }
            foreach (var kv in spec.Hidden)
            {
                if (kv.Value == null || kv.Value.Count == 0) continue;
                if (!spec.Rows.Any(x => PivotSpec.Same(x, kv.Key)) && !spec.Columns.Any(x => PivotSpec.Same(x, kv.Key))) continue;
                int i = src.IndexOf(kv.Key);
                if (i < 0) continue;
                var t = PivotSource.ItemText(rec[i]);
                if (kv.Value.Any(s => string.Equals(s, t, StringComparison.OrdinalIgnoreCase))) return false;
            }
            return true;
        }

        /// <summary>The distinct items of a field, in PivotTable order.</summary>
        public static List<string> Items(PivotSource src, string field)
        {
            int i = src.IndexOf(field);
            if (i < 0) return new List<string>();
            var seen = new Dictionary<string, XLCellValue>();
            foreach (var r in src.Records) { var k = PivotSource.Key(r[i]); if (!seen.ContainsKey(k)) seen[k] = r[i]; }
            return seen.Values.OrderBy(v => v, Comparer<XLCellValue>.Create(PivotSource.Compare)).Select(PivotSource.ItemText).ToList();
        }

        /// <summary>Default summary for a field: Sum for numbers, Count otherwise (like Excel).</summary>
        public static PivotFunc DefaultFunc(PivotSource src, string field)
        {
            int i = src.IndexOf(field);
            if (i < 0) return PivotFunc.Count;
            bool any = false;
            foreach (var r in src.Records)
            {
                if (r[i].IsBlank) continue;
                if (!r[i].IsUnifiedNumber) return PivotFunc.Count;
                any = true;
            }
            return any ? PivotFunc.Sum : PivotFunc.Count;
        }

        public static PivotLayout Build(PivotSpec spec, PivotSource src)
        {
            var L = new PivotLayout();
            var rowIdx = spec.Rows.Select(src.IndexOf).Where(i => i >= 0).ToList();
            var colIdx = spec.Columns.Select(src.IndexOf).Where(i => i >= 0).ToList();
            var vals = spec.Values.Where(v => src.IndexOf(v.Source) >= 0).ToList();
            var valIdx = vals.Select(v => src.IndexOf(v.Source)).ToList();
            int R = rowIdx.Count, C = colIdx.Count, V = vals.Count;

            // ---- group and total
            var rowRoot = new Node { Depth = 0 };
            var colRoot = new Node { Depth = 0 };
            var acc = new Dictionary<string, PivotAcc[]>();
            PivotAcc[] Get(string rk, string ck)
            {
                var k = rk + "\u0003" + ck;
                if (!acc.TryGetValue(k, out var a)) { a = new PivotAcc[V]; for (int i = 0; i < V; i++) a[i] = new PivotAcc(); acc[k] = a; }
                return a;
            }
            // an item shows as it first appears in the source (before filtering), like Excel's cache
            var canon = new Dictionary<string, XLCellValue>();
            foreach (var fi in rowIdx.Concat(colIdx).Distinct())
                foreach (var rec in src.Records)
                {
                    var k = fi + "\u0004" + PivotSource.Key(rec[fi]);
                    if (!canon.ContainsKey(k)) canon[k] = rec[fi];
                }
            XLCellValue Canon(int fi, XLCellValue v, string key) => canon.TryGetValue(fi + "\u0004" + key, out var c) ? c : v;
            var rowKeys = new string[R + 1];
            var colKeys = new string[C + 1];
            foreach (var rec in src.Records)
            {
                if (!Passes(spec, src, rec)) continue;
                var rn = rowRoot; rowKeys[0] = "";
                for (int i = 0; i < R; i++) { var v = rec[rowIdx[i]]; var k = PivotSource.Key(v); rn = rn.Child(Canon(rowIdx[i], v, k), k); rowKeys[i + 1] = rn.Path; }
                var cn = colRoot; colKeys[0] = "";
                for (int i = 0; i < C; i++) { var v = rec[colIdx[i]]; var k = PivotSource.Key(v); cn = cn.Child(Canon(colIdx[i], v, k), k); colKeys[i + 1] = cn.Path; }
                for (int i = 0; i <= R; i++)
                    for (int j = 0; j <= C; j++)
                    {
                        var a = Get(rowKeys[i], colKeys[j]);
                        for (int k = 0; k < V; k++) a[k].Add(rec[valIdx[k]]);
                    }
            }
            rowRoot.Sort(); colRoot.Sort();

            // ---- columns: items, subtotals after each group, grand total
            var cols = new List<ColEntry>();
            if (C == 0) cols.Add(new ColEntry { Node = colRoot, Kind = ColKind.All });
            else
            {
                void Walk(Node n)
                {
                    foreach (var ch in n.Children)
                    {
                        if (ch.Depth == C) cols.Add(new ColEntry { Node = ch, Kind = ColKind.Item });
                        else
                        {
                            Walk(ch);
                            if (spec.Subtotals) cols.Add(new ColEntry { Node = ch, Kind = ColKind.Subtotal });
                        }
                    }
                }
                Walk(colRoot);
                if (spec.GrandCols) cols.Add(new ColEntry { Node = colRoot, Kind = ColKind.Grand });
            }
            int perCol = Math.Max(1, V);
            int labelCols = (R > 0 || C > 0 || V > 1) ? 1 : 0;
            int dataCols = cols.Count * perCol;

            // ---- report filters above the table
            int top = 0;
            if (spec.Filters.Count > 0)
            {
                foreach (var f in spec.Filters)
                {
                    Add(L, top, 0, f.Source, PivotCellKind.FilterName);
                    string shown = f.Selected == null ? "(All)" : f.Selected.Count == 1 ? f.Selected[0] : "(Multiple Items)";
                    Add(L, top, 1, shown, PivotCellKind.FilterValue);
                    top++;
                }
                top++; // gap row
                L.FilterRows = top;
            }

            // ---- header rows
            string RowLabels() => R > 0 ? "Row Labels" : "";
            int headerRows;
            if (C == 0 && V <= 1)
            {
                headerRows = 1;
                if (labelCols > 0) Add(L, top, 0, RowLabels(), PivotCellKind.Header);
                if (V == 1) L.Cells.Add(new PivotCell { Row = top, Col = labelCols, Value = vals[0].Name, Kind = PivotCellKind.Header, ValueIndex = 0 });
            }
            else
            {
                int levels = C + (V > 1 ? 1 : 0);
                headerRows = 1 + levels;
                // caption row: "Sum of X | Column Labels" (or "| Values")
                if (V == 1) L.Cells.Add(new PivotCell { Row = top, Col = 0, Value = vals[0].Name, Kind = PivotCellKind.Caption, ValueIndex = 0 });
                Add(L, top, labelCols, C > 0 ? "Column Labels" : "Values", PivotCellKind.Caption);
                for (int lvl = 0; lvl < levels; lvl++)
                {
                    int hr = top + 1 + lvl;
                    bool valuesLevel = V > 1 && lvl == levels - 1;
                    if (lvl == levels - 1) Add(L, hr, 0, RowLabels(), PivotCellKind.Header);
                    for (int ci = 0; ci < cols.Count; ci++)
                    {
                        var e = cols[ci];
                        int x0 = labelCols + ci * perCol;
                        if (valuesLevel)
                        {
                            if (e.Kind == ColKind.Grand) continue;
                            for (int k = 0; k < V; k++) L.Cells.Add(new PivotCell { Row = hr, Col = x0 + k, Value = vals[k].Name, Kind = PivotCellKind.ColItem, ValueIndex = k });
                            continue;
                        }
                        switch (e.Kind)
                        {
                            case ColKind.Item:
                            {
                                // the item of this level, shown where its group starts
                                var n = AncestorAt(e.Node, lvl + 1, colRoot);
                                var prev = ci > 0 ? cols[ci - 1] : null;
                                bool starts = prev == null || prev.Kind != ColKind.Item || AncestorAt(prev.Node, lvl + 1, colRoot) != n;
                                if (prev != null && prev.Kind == ColKind.Subtotal) starts = true;
                                if (starts) Add(L, hr, x0, n.Value, PivotCellKind.ColItem);
                                break;
                            }
                            case ColKind.Subtotal:
                                if (e.Node.Depth - 1 == lvl)
                                {
                                    if (V > 1) for (int k = 0; k < V; k++) Add(L, hr, x0 + k, PivotSource.ItemText(e.Node.Value) + " " + vals[k].Name, PivotCellKind.ColItem);
                                    else Add(L, hr, x0, PivotSource.ItemText(e.Node.Value) + " Total", PivotCellKind.ColItem);
                                }
                                break;
                            case ColKind.Grand:
                                if (lvl == 0)
                                {
                                    if (V > 1) for (int k = 0; k < V; k++) Add(L, hr, x0 + k, "Total " + vals[k].Name, PivotCellKind.GrandLabel);
                                    else Add(L, hr, x0, "Grand Total", PivotCellKind.GrandLabel);
                                }
                                break;
                        }
                    }
                }
            }
            L.HeaderRows = headerRows;
            int y = top + headerRows;

            // ---- rows
            double grandTotal(int k) => Num(Value(acc, "", "", k, vals[k].Func));
            void DataRow(int yy, string rk, PivotCellKind kind)
            {
                for (int ci = 0; ci < cols.Count; ci++)
                {
                    var e = cols[ci];
                    string ck = e.Kind == ColKind.Grand || e.Kind == ColKind.All ? "" : e.Node.Path;
                    for (int k = 0; k < V; k++)
                    {
                        var vf = vals[k];
                        var v = Value(acc, rk, ck, k, vf.Func);
                        string fmt = null;
                        if (vf.ShowAs != PivotShowAs.Normal && !v.IsBlank && v.IsUnifiedNumber)
                        {
                            double denom = vf.ShowAs switch
                            {
                                PivotShowAs.PercentOfTotal => grandTotal(k),
                                PivotShowAs.PercentOfColumn => Num(Value(acc, "", ck, k, vf.Func)),
                                PivotShowAs.PercentOfRow => Num(Value(acc, rk, "", k, vf.Func)),
                                _ => 1
                            };
                            v = denom == 0 ? (XLCellValue)XLError.DivisionByZero : v.GetUnifiedNumber() / denom;
                            fmt = "0.00%";
                        }
                        var ck2 = e.Kind == ColKind.Grand ? PivotCellKind.GrandValue : e.Kind == ColKind.Subtotal ? PivotCellKind.SubtotalValue : kind;
                        if (!v.IsBlank) L.Cells.Add(new PivotCell { Row = yy, Col = labelCols + ci * perCol + k, Value = v, Kind = ck2, NumberFormat = fmt, ValueIndex = k });
                    }
                }
            }
            if (R == 0)
            {
                if (V > 0) { DataRow(y, "", PivotCellKind.Value); y++; }
            }
            else
            {
                void WalkRows(Node n)
                {
                    foreach (var ch in n.Children)
                    {
                        bool parent = ch.Depth < R;
                        L.Cells.Add(new PivotCell { Row = y, Col = 0, Value = ch.Value.IsBlank ? (XLCellValue)"(blank)" : ch.Value, Kind = parent ? PivotCellKind.RowItemParent : PivotCellKind.RowItem, Indent = ch.Depth - 1, Field = src.Fields[rowIdx[ch.Depth - 1]] });
                        if (!parent || spec.Subtotals) DataRow(y, ch.Path, parent ? PivotCellKind.SubtotalValue : PivotCellKind.Value);
                        y++;
                        if (parent) WalkRows(ch);
                    }
                }
                WalkRows(rowRoot);
                if (spec.GrandRows)
                {
                    Add(L, y, 0, "Grand Total", PivotCellKind.GrandLabel);
                    if (V > 0) DataRow(y, "", PivotCellKind.GrandValue);
                    y++;
                }
            }
            L.Rows = Math.Max(y, top + headerRows);
            L.Cols = Math.Max(1, labelCols + (C == 0 && V == 0 ? 0 : dataCols));
            if (spec.Filters.Count > 0) L.Cols = Math.Max(L.Cols, 2);
            return L;
        }

        static Node AncestorAt(Node leaf, int depth, Node root)
        {
            // walk down from the root along the leaf's path
            var keys = leaf.Path.Split('\u0001');
            var n = root;
            for (int i = 0; i < depth && i < keys.Length; i++) n = n.Children.First(c => c.Key == keys[i]);
            return n;
        }

        static XLCellValue Value(Dictionary<string, PivotAcc[]> acc, string rk, string ck, int k, PivotFunc f) =>
            acc.TryGetValue(rk + "\u0003" + ck, out var a) ? a[k].Result(f) : Blank.Value;

        static double Num(XLCellValue v) => v.IsUnifiedNumber ? v.GetUnifiedNumber() : 0;

        static void Add(PivotLayout L, int r, int c, XLCellValue v, PivotCellKind kind) =>
            L.Cells.Add(new PivotCell { Row = r, Col = c, Value = v, Kind = kind });
    }
}
