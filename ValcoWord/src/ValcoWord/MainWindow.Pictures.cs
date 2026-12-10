using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace ValcoWord
{
    public partial class MainWindow
    {
        // Room kept to the right of a picture so its resize handle (which sticks out ~4px) isn't clipped by the page.
        const double PictureHandleRoom = 6;

        /// <summary>
        /// The widest an in-line picture can be and still show completely, with its resize handle, inside the text area
        /// it sits in (the page body, less paragraph/list indents, or the table column it's in). Returns null when the
        /// picture isn't an in-line one we should limit (floating or wrapped pictures size themselves differently).
        /// </summary>
        double? MaxPictureWidth(Image img)
        {
            if (!(img?.Parent is TextElement container)) return null;
            if (!(container is InlineUIContainer) && !(container is BlockUIContainer)) return null;
            double avail = _page.BodyWidthPx;
            DependencyObject d = container;
            while (d is TextElement te)
            {
                if (d is Floater || d is Figure) return null;
                if (d is TableCell cell)
                {
                    // Inside a table: limit to the cell's column when the column has a fixed width.
                    var row = cell.Parent as TableRow;
                    var table = (row?.Parent as TableRowGroup)?.Parent as Table;
                    if (table == null || row == null) return null;
                    int col = 0;
                    foreach (var c in row.Cells) { if (c == cell) break; col += Math.Max(1, c.ColumnSpan); }
                    double w = 0;
                    for (int i = col; i < col + Math.Max(1, cell.ColumnSpan); i++)
                    {
                        if (i >= table.Columns.Count || !table.Columns[i].Width.IsAbsolute) return Math.Max(16, avail - PictureHandleRoom);
                        w += table.Columns[i].Width.Value;
                    }
                    double inner = w - cell.Padding.Left - cell.Padding.Right - cell.BorderThickness.Left - cell.BorderThickness.Right;
                    return Math.Max(16, Math.Min(avail, inner) - PictureHandleRoom);
                }
                if (d is Block b)
                {
                    avail -= Pos(b.Margin.Left) + Pos(b.Margin.Right) + Pos(b.Padding.Left) + Pos(b.Padding.Right);
                    if (b is Paragraph p && p.TextIndent > 0) avail -= p.TextIndent;
                }
                else if (d is ListItem li)
                    avail -= Pos(li.Margin.Left) + Pos(li.Margin.Right) + Pos(li.Padding.Left) + Pos(li.Padding.Right);
                d = te.Parent;
            }
            return Math.Max(16, avail - PictureHandleRoom);
        }

        static double Pos(double v) => double.IsNaN(v) || v < 0 ? 0 : v;

        /// <summary>Shrinks a picture (keeping its shape) so it fits the text area. Returns true if it changed.</summary>
        bool FitPictureToPage(Image img)
        {
            var max = MaxPictureWidth(img);
            if (max == null) return false;
            double w = double.IsNaN(img.Width) ? img.ActualWidth : img.Width;
            double h = double.IsNaN(img.Height) ? img.ActualHeight : img.Height;
            if (w <= max.Value + 0.5 || w <= 0) return false;
            img.Width = Math.Round(max.Value);
            if (h > 0) img.Height = Math.Max(1, Math.Round(h * max.Value / w));
            return true;
        }

        /// <summary>Fits every in-line picture in the document to the page, e.g. after opening a file whose pictures run past the margins.</summary>
        void FitPicturesToPage(FlowDocument doc)
        {
            foreach (var img in DocumentImages(doc).ToList()) FitPictureToPage(img);
        }

        static IEnumerable<Image> DocumentImages(FlowDocument doc)
        {
            var stack = new Stack<object>(doc.Blocks.Reverse());
            while (stack.Count > 0)
            {
                switch (stack.Pop())
                {
                    case Paragraph p: foreach (var i in p.Inlines.Reverse()) stack.Push(i); break;
                    case Span s: foreach (var i in s.Inlines.Reverse()) stack.Push(i); break;
                    case InlineUIContainer iu: if (iu.Child is Image a) yield return a; break;
                    case BlockUIContainer bu: if (bu.Child is Image b) yield return b; break;
                    case Section sec: foreach (var x in sec.Blocks.Reverse()) stack.Push(x); break;
                    case List l: foreach (var x in l.ListItems.Reverse()) stack.Push(x); break;
                    case ListItem li: foreach (var x in li.Blocks.Reverse()) stack.Push(x); break;
                    case Table t: foreach (var g in t.RowGroups.Reverse()) foreach (var r in g.Rows.Reverse()) foreach (var c in r.Cells.Reverse()) stack.Push(c); break;
                    case TableCell c: foreach (var x in c.Blocks.Reverse()) stack.Push(x); break;
                }
            }
        }
    }
}
