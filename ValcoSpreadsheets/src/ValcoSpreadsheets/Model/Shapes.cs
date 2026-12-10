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
    /// <summary>A drawn shape or text box floating over the cells (Insert > Shapes / Text Box).</summary>
    public class ShapeModel
    {
        public string Sheet;
        public string Name = "";
        /// <summary>DrawingML preset geometry: rect, roundRect, ellipse, rightArrow, line, ...</summary>
        public string Preset = "rect";
        public bool TextBox;
        public string Text = "";
        /// <summary>RRGGBB, or null for no fill / no outline.</summary>
        public string Fill = "4F81BD", Line = "385D8A";
        /// <summary>Second gradient stop (RRGGBB), or null for a solid fill. GradientAngle in degrees (90 = top to bottom).</summary>
        public string Gradient;
        public double GradientAngle = 90;
        /// <summary>Outer drop shadow (down-right, like Excel's "Offset Diagonal Bottom Right").</summary>
        public bool Shadow;
        public double LineWidth = 2;          // points
        public bool LineDash;
        public bool ArrowEnd, ArrowStart;     // for lines
        public string FontColor = "FFFFFF";
        public double FontSize = 11;          // points
        public bool Bold, Italic, Underline;
        public string FontName = "Calibri";
        public string HAlign = "ctr";         // l, ctr, r
        public string VAlign = "ctr";         // t, ctr, b
        public double Rotation;               // degrees
        public bool FlipH, FlipV;
        // anchor: top-left cell, offset and size in pixels
        public int Row = 2, Col = 2;
        public double OffsetX, OffsetY, Width = 144, Height = 96;
        // when the file only gives the bottom-right cell, the size is worked out later
        public int ToCol, ToRow;
        public double ToOffX, ToOffY;

        public bool IsLine => Preset is "line" or "straightConnector1" or "bentConnector3" or "curvedConnector3";

        public ShapeModel Clone() => (ShapeModel)MemberwiseClone();

        /// <summary>Excel's defaults: a blue shape with white text, or a white text box with black text.</summary>
        public static ShapeModel New(string preset, bool textBox)
        {
            var s = new ShapeModel { Preset = preset, TextBox = textBox };
            if (textBox) { s.Fill = "FFFFFF"; s.Line = "000000"; s.LineWidth = 0.75; s.FontColor = "000000"; s.HAlign = "l"; s.VAlign = "t"; s.Width = 160; s.Height = 60; }
            if (s.IsLine) { s.Fill = null; s.Line = "4F81BD"; s.LineWidth = 2.25; s.Height = 0; s.Width = 120; s.ArrowEnd = preset == "straightConnector1"; }
            return s;
        }
    }

    /// <summary>Reading and writing shapes (xdr:sp, xdr:cxnSp) in the drawing parts of an .xlsx; ClosedXML keeps none of them.</summary>
    public static class ShapeIO
    {
        static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
        static readonly XNamespace XDR = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        const double EmuPerPx = 9525, EmuPerPt = 12700;

        // Office 2007 theme colours, for schemeClr in files written by Excel
        static readonly Dictionary<string, string> Scheme = new()
        {
            ["dk1"] = "000000", ["tx1"] = "000000", ["lt1"] = "FFFFFF", ["bg1"] = "FFFFFF", ["dk2"] = "1F497D", ["tx2"] = "1F497D", ["lt2"] = "EEECE1", ["bg2"] = "EEECE1",
            ["accent1"] = "4F81BD", ["accent2"] = "C0504D", ["accent3"] = "9BBB59", ["accent4"] = "8064A2", ["accent5"] = "4BACC6", ["accent6"] = "F79646",
        };

        static string Color(XElement holder)
        {
            if (holder == null) return null;
            var srgb = holder.Element(A + "srgbClr");
            string hex = null;
            XElement clr = srgb;
            if (srgb != null) hex = (string)srgb.Attribute("val");
            else if (holder.Element(A + "schemeClr") is XElement sc) { clr = sc; Scheme.TryGetValue((string)sc.Attribute("val") ?? "", out hex); }
            else if (holder.Element(A + "sysClr") is XElement sys) { clr = sys; hex = (string)sys.Attribute("lastClr") ?? "000000"; }
            if (hex == null) return null;
            // shade/tint, roughly like Office
            if (clr?.Element(A + "shade") is XElement sh && int.TryParse((string)sh.Attribute("val"), out var shade)) hex = Mix(hex, "000000", 1 - shade / 100000.0);
            if (clr?.Element(A + "tint") is XElement ti && int.TryParse((string)ti.Attribute("val"), out var tint)) hex = Mix(hex, "FFFFFF", 1 - tint / 100000.0);
            return hex.ToUpperInvariant();
        }

        static string Mix(string a, string b, double t)
        {
            int P(string h, int i) => int.Parse(h.Substring(i, 2), NumberStyles.HexNumber);
            string C(int i) => ((int)Math.Round(P(a, i) + (P(b, i) - P(a, i)) * Math.Clamp(t, 0, 1))).ToString("X2");
            return C(0) + C(2) + C(4);
        }

        /// <summary>Shapes and text boxes of every sheet.</summary>
        public static List<ShapeModel> Read(string path)
        {
            var list = new List<ShapeModel>();
            try
            {
                using var doc = SpreadsheetDocument.Open(path, false);
                var wbPart = doc.WorkbookPart;
                foreach (var sheet in wbPart.Workbook.Sheets.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>())
                {
                    if (!(wbPart.GetPartById(sheet.Id) is WorksheetPart wsPart) || wsPart.DrawingsPart == null) continue;
                    XDocument dx;
                    using (var s = wsPart.DrawingsPart.GetStream()) dx = XDocument.Load(s);
                    foreach (var anchor in dx.Root.Elements().Where(e => e.Name == XDR + "twoCellAnchor" || e.Name == XDR + "oneCellAnchor"))
                    {
                        var sp = anchor.Element(XDR + "sp") ?? anchor.Element(XDR + "cxnSp");
                        if (sp == null) continue;
                        var m = FromXml(sp);
                        if (m == null) continue;
                        m.Sheet = sheet.Name;
                        var from = anchor.Element(XDR + "from");
                        if (from == null) continue;
                        m.Col = (int)from.Element(XDR + "col") + 1; m.Row = (int)from.Element(XDR + "row") + 1;
                        m.OffsetX = (long)from.Element(XDR + "colOff") / EmuPerPx; m.OffsetY = (long)from.Element(XDR + "rowOff") / EmuPerPx;
                        var xfrmExt = sp.Element(XDR + "spPr")?.Element(A + "xfrm")?.Element(A + "ext");
                        var ext = anchor.Element(XDR + "ext");
                        var to = anchor.Element(XDR + "to");
                        if (xfrmExt != null) { m.Width = (long)xfrmExt.Attribute("cx") / EmuPerPx; m.Height = (long)xfrmExt.Attribute("cy") / EmuPerPx; }
                        else if (ext != null) { m.Width = (long)ext.Attribute("cx") / EmuPerPx; m.Height = (long)ext.Attribute("cy") / EmuPerPx; }
                        else if (to != null)
                        {
                            m.ToCol = (int)to.Element(XDR + "col") + 1; m.ToRow = (int)to.Element(XDR + "row") + 1;
                            m.ToOffX = (long)to.Element(XDR + "colOff") / EmuPerPx; m.ToOffY = (long)to.Element(XDR + "rowOff") / EmuPerPx;
                        }
                        list.Add(m);
                    }
                }
            }
            catch { }
            return list;
        }

        static ShapeModel FromXml(XElement sp)
        {
            var nv = sp.Element(XDR + "nvSpPr") ?? sp.Element(XDR + "nvCxnSpPr");
            var spPr = sp.Element(XDR + "spPr");
            var m = new ShapeModel
            {
                Name = (string)nv?.Element(XDR + "cNvPr")?.Attribute("name") ?? "",
                TextBox = (string)nv?.Element(XDR + "cNvSpPr")?.Attribute("txBox") == "1",
            };
            m.Preset = (string)spPr?.Element(A + "prstGeom")?.Attribute("prst") ?? (spPr?.Element(A + "custGeom") != null ? "rect" : "rect");
            var xfrm = spPr?.Element(A + "xfrm");
            if (xfrm != null)
            {
                if (long.TryParse((string)xfrm.Attribute("rot"), out var rot)) m.Rotation = rot / 60000.0;
                m.FlipH = (string)xfrm.Attribute("flipH") == "1"; m.FlipV = (string)xfrm.Attribute("flipV") == "1";
            }
            // defaults: from the shape's style (Excel's inserted shapes use accent1), else text box / line defaults
            var style = sp.Element(XDR + "style");
            bool line = m.IsLine;
            if (m.TextBox) { m.Fill = "FFFFFF"; m.Line = null; m.FontColor = "000000"; m.HAlign = "l"; m.VAlign = "t"; m.LineWidth = 0.75; }
            if (style != null)
            {
                var fillRef = Color(style.Element(A + "fillRef")); if (fillRef != null && (int?)style.Element(A + "fillRef")?.Attribute("idx") != 0) m.Fill = fillRef;
                var lnRef = Color(style.Element(A + "lnRef")); if (lnRef != null && (int?)style.Element(A + "lnRef")?.Attribute("idx") != 0) m.Line = lnRef;
                var fontRef = Color(style.Element(A + "fontRef")); if (fontRef != null) m.FontColor = fontRef;
            }
            else if (!m.TextBox) { m.Fill = null; m.Line = "000000"; m.FontColor = "000000"; }
            if (line) m.Fill = null;
            if (spPr != null)
            {
                if (spPr.Element(A + "noFill") != null) m.Fill = null;
                else if (spPr.Element(A + "solidFill") is XElement sf) m.Fill = Color(sf) ?? m.Fill;
                else if (spPr.Element(A + "gradFill") is XElement gf)
                {
                    var stops = gf.Element(A + "gsLst")?.Elements(A + "gs").OrderBy(g => (int?)g.Attribute("pos") ?? 0).ToList() ?? new List<XElement>();
                    m.Fill = Color(stops.FirstOrDefault()) ?? m.Fill;
                    if (stops.Count > 1) m.Gradient = Color(stops.Last());
                    if (long.TryParse((string)gf.Element(A + "lin")?.Attribute("ang"), out var ang)) m.GradientAngle = ang / 60000.0;
                }
                m.Shadow = spPr.Element(A + "effectLst")?.Element(A + "outerShdw") != null;
                if (spPr.Element(A + "ln") is XElement ln)
                {
                    if (long.TryParse((string)ln.Attribute("w"), out var w)) m.LineWidth = w / EmuPerPt;
                    if (ln.Element(A + "noFill") != null) m.Line = null;
                    else if (ln.Element(A + "solidFill") is XElement lf) m.Line = Color(lf) ?? m.Line;
                    var dash = (string)ln.Element(A + "prstDash")?.Attribute("val");
                    m.LineDash = dash != null && dash != "solid";
                    m.ArrowEnd = ln.Element(A + "tailEnd") is XElement te && (string)te.Attribute("type") is string tt && tt != "none";
                    m.ArrowStart = ln.Element(A + "headEnd") is XElement he && (string)he.Attribute("type") is string ht && ht != "none";
                }
            }
            var body = sp.Element(XDR + "txBody");
            if (body != null)
            {
                var bodyPr = body.Element(A + "bodyPr");
                m.VAlign = (string)bodyPr?.Attribute("anchor") ?? (m.TextBox ? "t" : "t");
                var paras = body.Elements(A + "p").ToList();
                m.Text = string.Join("\n", paras.Select(p => string.Concat(p.Elements().Select(e => e.Name == A + "r" || e.Name == A + "fld" ? (string)e.Element(A + "t") ?? "" : e.Name == A + "br" ? "\n" : ""))));
                var algn = paras.Select(p => (string)p.Element(A + "pPr")?.Attribute("algn")).FirstOrDefault(a => a != null);
                m.HAlign = algn ?? (m.TextBox ? "l" : "l");
                var rPr = body.Descendants(A + "rPr").FirstOrDefault() ?? body.Descendants(A + "endParaRPr").FirstOrDefault();
                if (rPr != null)
                {
                    if (int.TryParse((string)rPr.Attribute("sz"), out var sz)) m.FontSize = sz / 100.0;
                    m.Bold = (string)rPr.Attribute("b") == "1"; m.Italic = (string)rPr.Attribute("i") == "1";
                    m.Underline = (string)rPr.Attribute("u") is string u && u != "none";
                    if (rPr.Element(A + "solidFill") is XElement fc) m.FontColor = Color(fc) ?? m.FontColor;
                    if ((string)rPr.Element(A + "latin")?.Attribute("typeface") is string tf && !tf.StartsWith("+")) m.FontName = tf;
                }
            }
            return m;
        }

        /// <summary>Writes the shapes into the saved file (after the charts), replacing any shapes ClosedXML carried over.</summary>
        public static void Write(string path, IEnumerable<ShapeModel> shapes, XLWorkbook wb)
        {
            var bySheet = shapes.GroupBy(s => s.Sheet).ToList();
            using var doc = SpreadsheetDocument.Open(path, true);
            var wbPart = doc.WorkbookPart;
            foreach (var wsp in wbPart.WorksheetParts)
            {
                var dpOld = wsp.DrawingsPart;
                if (dpOld == null) continue;
                XDocument ox;
                using (var s = dpOld.GetStream()) ox = XDocument.Load(s);
                var old = ox.Root.Elements().Where(e => e.Element(XDR + "sp") != null || e.Element(XDR + "cxnSp") != null).ToList();
                if (old.Count == 0) continue;
                foreach (var e in old) e.Remove();
                using (var s = dpOld.GetStream(FileMode.Create)) ox.Save(s);
            }
            foreach (var group in bySheet)
            {
                var sheet = wbPart.Workbook.Sheets.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().FirstOrDefault(s => s.Name == group.Key);
                if (sheet == null) continue;
                var wsPart = (WorksheetPart)wbPart.GetPartById(sheet.Id);
                var ws = wb.Worksheets.FirstOrDefault(w => w.Name == group.Key);
                DrawingsPart dp = wsPart.DrawingsPart;
                XDocument dx;
                if (dp == null)
                {
                    dp = wsPart.AddNewPart<DrawingsPart>();
                    dx = new XDocument(new XElement(XDR + "wsDr", new XAttribute(XNamespace.Xmlns + "xdr", XDR), new XAttribute(XNamespace.Xmlns + "a", A)));
                    var drawing = new DocumentFormat.OpenXml.Spreadsheet.Drawing { Id = wsPart.GetIdOfPart(dp) };
                    var wsEl = wsPart.Worksheet;
                    var before = wsEl.Elements().FirstOrDefault(e => e.LocalName is "legacyDrawing" or "legacyDrawingHF" or "picture" or "oleObjects" or "controls" or "webPublishItems" or "tableParts" or "extLst");
                    if (before != null) wsEl.InsertBefore(drawing, before); else wsEl.Append(drawing);
                    wsEl.Save();
                }
                else using (var s = dp.GetStream()) dx = XDocument.Load(s);
                int id = dx.Root.Descendants(XDR + "cNvPr").Select(e => (int?)e.Attribute("id") ?? 0).DefaultIfEmpty(1).Max() + 1;
                foreach (var sh in group) dx.Root.Add(Anchor(sh, id++, ws));
                using (var s = dp.GetStream(FileMode.Create)) dx.Save(s);
            }
        }

        static XElement Fill(string hex) => hex == null ? new XElement(A + "noFill") : new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", hex)));

        static XElement Anchor(ShapeModel m, int id, IXLWorksheet ws)
        {
            double ColPx(int c) => ws == null ? 64 : Grid.Units.ColWidthToPx(ws.Column(c).IsHidden ? 0 : ws.Column(c).Width);
            double RowPx(int r) => ws == null ? 20 : Grid.Units.PtToPx(ws.Row(r).IsHidden ? 0 : ws.Row(r).Height);
            int c2 = m.Col; double x = m.OffsetX + m.Width;
            while (x > ColPx(c2) && c2 < 16384) { x -= ColPx(c2); c2++; }
            int r2 = m.Row; double y = m.OffsetY + m.Height;
            while (y > RowPx(r2) && r2 < 1048576) { y -= RowPx(r2); r2++; }
            XElement Pos(string name, int col, double colOff, int row, double rowOff) => new XElement(XDR + name,
                new XElement(XDR + "col", col - 1), new XElement(XDR + "colOff", (long)(colOff * EmuPerPx)),
                new XElement(XDR + "row", row - 1), new XElement(XDR + "rowOff", (long)(rowOff * EmuPerPx)));
            // absolute offset of the shape for a:xfrm
            double ax = m.OffsetX, ay = m.OffsetY;
            for (int c = 1; c < m.Col && c < 2000; c++) ax += ColPx(c);
            for (int r = 1; r < m.Row && r < 20000; r++) ay += RowPx(r);

            var xfrm = new XElement(A + "xfrm",
                new XElement(A + "off", new XAttribute("x", (long)(ax * EmuPerPx)), new XAttribute("y", (long)(ay * EmuPerPx))),
                new XElement(A + "ext", new XAttribute("cx", (long)(m.Width * EmuPerPx)), new XAttribute("cy", (long)(m.Height * EmuPerPx))));
            if (Math.Abs(m.Rotation) > 0.01) xfrm.SetAttributeValue("rot", (long)(m.Rotation * 60000));
            if (m.FlipH) xfrm.SetAttributeValue("flipH", "1");
            if (m.FlipV) xfrm.SetAttributeValue("flipV", "1");
            var ln = new XElement(A + "ln", new XAttribute("w", (long)(m.LineWidth * EmuPerPt)), Fill(m.Line));
            if (m.LineDash) ln.Add(new XElement(A + "prstDash", new XAttribute("val", "dash")));
            if (m.ArrowStart) ln.Add(new XElement(A + "headEnd", new XAttribute("type", "triangle")));
            if (m.ArrowEnd) ln.Add(new XElement(A + "tailEnd", new XAttribute("type", "triangle")));
            var spPr = new XElement(XDR + "spPr", xfrm, new XElement(A + "prstGeom", new XAttribute("prst", m.Preset), new XElement(A + "avLst")));
            if (!m.IsLine) spPr.Add(m.Fill != null && m.Gradient != null
                ? new XElement(A + "gradFill", new XAttribute("rotWithShape", "1"),
                    new XElement(A + "gsLst",
                        new XElement(A + "gs", new XAttribute("pos", 0), new XElement(A + "srgbClr", new XAttribute("val", m.Fill))),
                        new XElement(A + "gs", new XAttribute("pos", 100000), new XElement(A + "srgbClr", new XAttribute("val", m.Gradient)))),
                    new XElement(A + "lin", new XAttribute("ang", (long)(m.GradientAngle * 60000)), new XAttribute("scaled", "1")))
                : Fill(m.Fill));
            spPr.Add(ln);
            if (m.Shadow)
                spPr.Add(new XElement(A + "effectLst",
                    new XElement(A + "outerShdw", new XAttribute("blurRad", 50800), new XAttribute("dist", 38100), new XAttribute("dir", 2700000),
                        new XAttribute("algn", "tl"), new XAttribute("rotWithShape", "0"),
                        new XElement(A + "prstClr", new XAttribute("val", "black"), new XElement(A + "alpha", new XAttribute("val", 40000))))));

            string name = string.IsNullOrEmpty(m.Name) ? (m.TextBox ? "TextBox " : m.IsLine ? "Straight Connector " : "Shape ") + id : m.Name;
            XElement shape;
            if (m.IsLine)
            {
                shape = new XElement(XDR + "cxnSp", new XAttribute("macro", ""),
                    new XElement(XDR + "nvCxnSpPr", new XElement(XDR + "cNvPr", new XAttribute("id", id), new XAttribute("name", name)), new XElement(XDR + "cNvCxnSpPr")),
                    spPr);
            }
            else
            {
                var cNvSpPr = new XElement(XDR + "cNvSpPr");
                if (m.TextBox) cNvSpPr.SetAttributeValue("txBox", "1");
                var rPr = new XElement(A + "rPr", new XAttribute("lang", "en-US"), new XAttribute("sz", (int)Math.Round(m.FontSize * 100)));
                if (m.Bold) rPr.SetAttributeValue("b", "1");
                if (m.Italic) rPr.SetAttributeValue("i", "1");
                if (m.Underline) rPr.SetAttributeValue("u", "sng");
                rPr.Add(Fill(m.FontColor ?? "000000"));
                rPr.Add(new XElement(A + "latin", new XAttribute("typeface", m.FontName ?? "Calibri")));
                var body = new XElement(XDR + "txBody",
                    new XElement(A + "bodyPr", new XAttribute("vertOverflow", "clip"), new XAttribute("wrap", "square"), new XAttribute("rtlCol", "0"), new XAttribute("anchor", m.VAlign ?? "t")),
                    new XElement(A + "lstStyle"));
                foreach (var line in (m.Text ?? "").Replace("\r", "").Split('\n'))
                {
                    var p = new XElement(A + "p", new XElement(A + "pPr", new XAttribute("algn", m.HAlign ?? "l")));
                    if (line.Length > 0) p.Add(new XElement(A + "r", new XElement(rPr), new XElement(A + "t", line)));
                    p.Add(new XElement(A + "endParaRPr", rPr.Attributes().Where(a => a.Name != "lang"), new XAttribute("lang", "en-US")));
                    body.Add(p);
                }
                shape = new XElement(XDR + "sp", new XAttribute("macro", ""), new XAttribute("textlink", ""),
                    new XElement(XDR + "nvSpPr", new XElement(XDR + "cNvPr", new XAttribute("id", id), new XAttribute("name", name)), cNvSpPr),
                    spPr, body);
            }
            return new XElement(XDR + "twoCellAnchor", new XAttribute("editAs", "oneCell"),
                Pos("from", m.Col, m.OffsetX, m.Row, m.OffsetY),
                Pos("to", c2, x, r2, y),
                shape,
                new XElement(XDR + "clientData"));
        }
    }
}
