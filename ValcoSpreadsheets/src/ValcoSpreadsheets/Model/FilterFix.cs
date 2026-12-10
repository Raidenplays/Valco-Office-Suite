using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClosedXML.Excel;

namespace ValcoSpreadsheets.Model
{
    /// <summary>
    /// ClosedXML's AutoFilter.Column(n) adds an empty filter column (FilterType None) just by being asked,
    /// and saving a workbook that has one throws NotSupportedException ("Specified method is not supported").
    /// These helpers look at filter columns without adding them, and drop the empty ones before saving.
    /// </summary>
    public static class FilterFix
    {
        static FieldInfo _field;

        static IDictionary Columns(IXLAutoFilter af)
        {
            if (af == null) return null;
            _field ??= af.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .FirstOrDefault(f => typeof(IDictionary).IsAssignableFrom(f.FieldType) && f.FieldType.IsGenericType && f.FieldType.GetGenericArguments()[0] == typeof(int));
            return _field?.GetValue(af) as IDictionary;
        }

        /// <summary>The filter type of a column of the AutoFilter (1-based within the range), without adding the column.</summary>
        public static XLFilterType TypeOf(IXLAutoFilter af, int column)
        {
            var d = Columns(af);
            if (d == null) return XLFilterType.None;
            return d.Contains(column) && d[column] is IXLFilterColumn fc ? fc.FilterType : XLFilterType.None;
        }

        /// <summary>Removes the filter columns that have no criteria, on every sheet and table, so the workbook can be saved.</summary>
        public static void Prune(XLWorkbook wb)
        {
            if (wb == null) return;
            foreach (var ws in wb.Worksheets)
            {
                try { Prune(ws.AutoFilter); } catch { }
                try { foreach (var t in ws.Tables) if (t.ShowAutoFilter) Prune(t.AutoFilter); } catch { }
            }
        }

        static void Prune(IXLAutoFilter af)
        {
            var d = Columns(af);
            if (d == null) return;
            var empty = new List<object>();
            foreach (DictionaryEntry e in d)
                if (e.Value is IXLFilterColumn fc && fc.FilterType is not (XLFilterType.Regular or XLFilterType.Custom or XLFilterType.TopBottom or XLFilterType.Dynamic))
                    empty.Add(e.Key);
            foreach (var k in empty) d.Remove(k);
        }
    }
}
