using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ClosedXML.Excel;
using ValcoSpreadsheets.Model;

namespace ValcoSpreadsheets
{
    /// <summary>PivotTables: Insert > PivotTable, the Field List pane, PivotTable Tools on the Ribbon, refresh.</summary>
    public partial class MainWindow
    {
        const string PivotTools = "PivotTable Tools";
        PivotFieldList _fieldList;
        bool _fieldListOn = true;      // the user can close the pane; Field List on the Ribbon brings it back
        PivotInfo _boundPivot;
        ToggleButton _btnFieldList;

        // ===================================================================== lookup
        /// <summary>The PivotTable whose cells include (row, col) on the current sheet.</summary>
        PivotInfo PivotAt(int row, int col)
        {
            foreach (var p in _book.Extras.Pivots)
            {
                if (!string.Equals(p.Sheet, WS.Name, StringComparison.OrdinalIgnoreCase) || !p.Area.Contains(row, col)) continue;
                if (PivotSheet.Find(_book.Wb, p) != null) return p;
            }
            return null;
        }

        PivotInfo ActivePivot => PivotAt(G.View.ActiveRow, G.View.ActiveCol);

        static bool IsPlaceholder(PivotSpec s) => s.Rows.Count == 0 && s.Columns.Count == 0 && s.Values.Count == 0 && s.Filters.Count == 0;

        // ===================================================================== Ribbon
        void BuildPivotTabs()
        {
            var color = Color.FromRgb(0x74, 0xB2, 0x4E);
            _btnFieldList = RB.Toggle("IconFieldList", "Field\nList", on => { _fieldListOn = on; SyncPivotUi(); }, "Show or hide the PivotTable Field List.");
            _btnFieldList.IsChecked = true;
            var options = new RibbonTab("Options") { ContextGroup = PivotTools, ContextColor = color, Visible = false }
                .Add(RB.Group("PivotTable", null,
                    RB.Large("IconOptions", "Options", () => Cmd(PivotOptions), "Show the PivotTable Options dialog box.")))
                .Add(RB.Group("Active Field", null,
                    RB.Large("IconFieldSettings", "Field\nSettings", () => Cmd(PivotFieldSettings), "Display the Field Settings dialog box for the selected field.")))
                .Add(RB.Group("Data", null,
                    RB.Split("IconRefresh", "Refresh", () => Cmd(() => { if (ActivePivot is PivotInfo p) RefreshPivots(new[] { p }); }), () => RB.Menu(
                        RB.MI("Refresh", () => Cmd(() => { if (ActivePivot is PivotInfo p) RefreshPivots(new[] { p }); }), "IconRefresh", "Alt+F5"),
                        RB.MI("Refresh All", () => Cmd(RefreshAllData), null, "Ctrl+Alt+F5")), "Update the information in the PivotTable from the data source.", true),
                    RB.Large("IconChangeSource", "Change Data\nSource", () => Cmd(PivotChangeSource), "Change the source data for this PivotTable.")))
                .Add(RB.Group("Actions", null,
                    RB.Stack(
                        RB.Small("IconClear", "Clear All", () => Cmd(PivotClearAll), "Remove all fields, formatting and filters from the PivotTable."),
                        RB.Small("IconSelect", "Select Entire PivotTable", () => Cmd(PivotSelect), "Select the entire PivotTable."),
                        RB.Small("IconMovePivot", "Move PivotTable", () => Cmd(PivotMove), "Move the PivotTable to another location in the workbook."))))
                .Add(RB.Group("Show/Hide", null, _btnFieldList));
            var design = new RibbonTab("Design") { ContextGroup = PivotTools, ContextColor = color, Visible = false }
                .Add(RB.Group("Layout", null,
                    RB.Large("IconSubtotals", "Subtotals", null, "Show or hide subtotals.", () => RB.Menu(
                        RB.MI("Do Not Show Subtotals", () => Cmd(() => PivotSetTotals(subtotals: false))),
                        RB.MI("Show all Subtotals at Top of Group", () => Cmd(() => PivotSetTotals(subtotals: true))))),
                    RB.Large("IconGrandTotals", "Grand\nTotals", null, "Show or hide grand totals.", () => RB.Menu(
                        RB.MI("Off for Rows and Columns", () => Cmd(() => PivotSetTotals(grandRows: false, grandCols: false))),
                        RB.MI("On for Rows and Columns", () => Cmd(() => PivotSetTotals(grandRows: true, grandCols: true))),
                        RB.MI("On for Rows Only", () => Cmd(() => PivotSetTotals(grandRows: false, grandCols: true))),
                        RB.MI("On for Columns Only", () => Cmd(() => PivotSetTotals(grandRows: true, grandCols: false)))))))
                .Add(RB.Group("PivotTable Style Options", null,
                    RB.Stack(
                        (_pvToggles["ShowRowHeaders"] = RB.Toggle(null, "Row Headers", on => Cmd(() => PivotStyle("Row Headers", pt => pt.ShowRowHeaders = on)), "Show special formatting for the first column of the PivotTable.")),
                        (_pvToggles["ShowColumnHeaders"] = RB.Toggle(null, "Column Headers", on => Cmd(() => PivotStyle("Column Headers", pt => pt.ShowColumnHeaders = on)), "Show special formatting for the first row of the PivotTable."))),
                    RB.Stack(
                        (_pvToggles["ShowRowStripes"] = RB.Toggle(null, "Banded Rows", on => Cmd(() => PivotStyle("Banded Rows", pt => pt.ShowRowStripes = on)), "Display banded rows, in which even rows are formatted differently from odd rows.")),
                        (_pvToggles["ShowColumnStripes"] = RB.Toggle(null, "Banded Columns", on => Cmd(() => PivotStyle("Banded Columns", pt => pt.ShowColumnStripes = on)), "Display banded columns, in which even columns are formatted differently from odd columns.")))))
                .Add(RB.Group("PivotTable Styles", null,
                    RB.Large("IconTableStyle", "PivotTable\nStyles", null, "Choose a visual style for the PivotTable.", PivotStylesMenu)));
            Ribbon.AddTab(options);
            Ribbon.AddTab(design);
        }

        /// <summary>Changes a style setting of the active PivotTable (undoable) and draws it again in the new style.</summary>
        void PivotStyle(string undoName, Action<IXLPivotTable> set)
        {
            var info = ActivePivot;
            var pt = info == null ? null : PivotSheet.Find(_book.Wb, info);
            if (pt == null) return;
            var spec = PivotSheet.ReadSpec(pt, info);
            var plan = Plan(info, spec, out var error);
            if (plan == null) { Warn(error); return; }
            Change(undoName, () => { var p = PivotSheet.Find(_book.Wb, info); if (p != null) set(p); Execute(plan); }, structure: true);
        }

        ContextMenu PivotStylesMenu()
        {
            var m = new ContextMenu();
            var current = "";
            try { current = PivotSheet.Find(_book.Wb, ActivePivot)?.Theme.ToString() ?? ""; } catch { }
            foreach (var kind in new[] { ("Light", 28), ("Medium", 28), ("Dark", 28) })
            {
                var group = new MenuItem { Header = kind.Item1 };
                var wrap = new WrapPanel { Width = 7 * 34 };
                for (int n = 1; n <= kind.Item2; n++)
                {
                    var name = "PivotStyle" + kind.Item1 + n;
                    if (!Enum.TryParse<XLPivotTableTheme>(name, out var theme)) continue;
                    var b = new Button { ToolTip = "Pivot Style " + kind.Item1 + " " + n, Margin = new Thickness(1), Padding = new Thickness(1), Style = (Style)FindResource("FmtButton"), Content = StyleSwatch(PivotSheet.LookFor(name)) };
                    if (name == current) b.BorderBrush = Brushes.Orange;
                    var th = theme;
                    b.Click += (x, e) => { m.IsOpen = false; Cmd(() => PivotStyle("PivotTable Style", pt => pt.Theme = th)); };
                    wrap.Children.Add(b);
                }
                group.Items.Add(new MenuItem { Header = wrap, StaysOpenOnClick = true });
                m.Items.Add(group);
            }
            m.Items.Add(new Separator());
            m.Items.Add(RB.MI("Clear", () => Cmd(() => PivotStyle("PivotTable Style", pt => pt.Theme = XLPivotTableTheme.None))));
            return m;
        }

        static FrameworkElement StyleSwatch(PivotSheet.PivotLook look)
        {
            Brush B(XLColor c, Color fallback) { try { return c == null ? new SolidColorBrush(fallback) : new SolidColorBrush(Color.FromRgb(c.Color.R, c.Color.G, c.Color.B)); } catch { return new SolidColorBrush(fallback); } }
            var sp = new StackPanel { Width = 30, Height = 22 };
            sp.Children.Add(new Border { Height = 5, Background = B(look.HeadFill, Colors.White), BorderBrush = B(look.Line, Colors.Gray), BorderThickness = new Thickness(0, 0, 0, 1) });
            for (int i = 0; i < 4; i++)
                sp.Children.Add(new Border { Height = 4, Background = i % 2 == 0 ? B(look.Band ?? look.Body, Colors.White) : B(look.Body, Colors.White) });
            return new Border { Child = sp, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5) };
        }

        /// <summary>Shows PivotTable Tools and the Field List while the active cell is in a PivotTable.</summary>
        void SyncPivotUi()
        {
            if (Ribbon == null) return;
            PivotInfo p = null;
            try { p = ActivePivot; } catch { }
            Ribbon.SetContextVisible(PivotTools, p != null);
            if (_btnFieldList != null) _btnFieldList.IsChecked = _fieldListOn;
            if (p != null && _pvToggles.Count > 0)
                try
                {
                    var spt = PivotSheet.Find(_book.Wb, p);
                    if (spt != null)
                    {
                        _pvToggles["ShowRowHeaders"].IsChecked = spt.ShowRowHeaders; _pvToggles["ShowColumnHeaders"].IsChecked = spt.ShowColumnHeaders;
                        _pvToggles["ShowRowStripes"].IsChecked = spt.ShowRowStripes; _pvToggles["ShowColumnStripes"].IsChecked = spt.ShowColumnStripes;
                    }
                }
                catch { }
            if (p == null || !_fieldListOn)
            {
                if (_fieldList != null) _fieldList.Visibility = Visibility.Collapsed;
                _boundPivot = null;
                return;
            }
            EnsureFieldList();
            _fieldList.Visibility = Visibility.Visible;
            if (_boundPivot != null && _boundPivot.Sheet == p.Sheet && _boundPivot.Name == p.Name && !_fieldListStale) return;
            BindFieldList(p);
        }

        bool _fieldListStale;
        readonly Dictionary<string, ToggleButton> _pvToggles = new();
        string _pivotNote; // what happened to ClosedXML's definition on the last update (self-test log)

        void BindFieldList(PivotInfo p)
        {
            var pt = PivotSheet.Find(_book.Wb, p);
            if (pt == null) return;
            var src = PivotSheet.ReadSource(_book.Wb, p);
            var spec = PivotSheet.ReadSpec(pt, p);
            _fieldList.Bind(spec, src?.Fields ?? new List<string>(), f => src == null ? PivotFunc.Sum : PivotEngine.DefaultFunc(src, f));
            _boundPivot = p.Clone();
            _fieldListStale = false;
        }

        void EnsureFieldList()
        {
            if (_fieldList != null) return;
            _fieldList = new PivotFieldList();
            DockPanel.SetDock(_fieldList, Dock.Right);
            Root.Children.Insert(Root.Children.IndexOf(Sheet), _fieldList);
            _fieldList.Closed += () => { _fieldListOn = false; SyncPivotUi(); };
            _fieldList.SpecChanged += spec => { if (_boundPivot != null) ApplyPivot(_boundPivot, spec, "PivotTable Layout"); };
            _fieldList.ValueSettingsRequested += vf =>
            {
                var d = new ValueFieldDialog(this, vf, _fieldList.Spec);
                if (d.ShowDialog() == true) _fieldList.ReplaceValue(vf, d.Result);
            };
            _fieldList.FilterItemsRequested += field =>
            {
                if (_boundPivot == null) return;
                var src = PivotSheet.ReadSource(_book.Wb, _boundPivot);
                if (src == null) return;
                var items = PivotEngine.Items(src, field);
                var cur = _fieldList.Spec.Filters.FirstOrDefault(f => PivotSpec.Same(f.Source, field));
                if (cur != null)
                {
                    var d = new PivotItemsDialog(this, field, items, cur.Selected);
                    if (d.ShowDialog() == true) _fieldList.SetFilter(field, d.Selected);
                    return;
                }
                // a row or column field: the checked items are the ones shown
                var hidden = _fieldList.Spec.HiddenOf(field);
                var shown = hidden.Count == 0 ? null : items.Where(i => !hidden.Any(h => string.Equals(h, i, StringComparison.OrdinalIgnoreCase))).ToList();
                var dlg = new PivotItemsDialog(this, field, items, shown);
                if (dlg.ShowDialog() == true)
                    _fieldList.SetHidden(field, dlg.Selected == null ? null : items.Where(i => !dlg.Selected.Any(x => string.Equals(x, i, StringComparison.OrdinalIgnoreCase))).ToList());
            };
        }

        // ===================================================================== create
        void InsertPivotTable()
        {
            // default source: the table or the current region around the active cell
            int r = G.View.ActiveRow, c = G.View.ActiveCol;
            string source;
            var table = WS.Tables.FirstOrDefault(t => { var a = t.RangeAddress; return r >= a.FirstAddress.RowNumber && r <= a.LastAddress.RowNumber && c >= a.FirstAddress.ColumnNumber && c <= a.LastAddress.ColumnNumber; });
            if (table != null) source = table.Name;
            else
            {
                var region = G.ActiveRect.Count > 1 ? G.ActiveRect : Ops.CurrentRegion(WS, r, c);
                source = WS.Cell(r, c).IsEmpty() && G.ActiveRect.Count == 1 ? "" : PivotInfo.Quote(WS.Name) + "!" + PivotInfo.Abs(region);
            }
            var d = new CreatePivotDialog(this, source, PivotInfo.Quote(WS.Name) + "!" + PivotInfo.Abs(new CellRect(r, c, r, c)));
            if (d.ShowDialog() != true) return;
            if (!PivotSheet.TryParseSource(_book.Wb, WS, d.Source, out var src) || !PivotSheet.TryResolveSource(_book.Wb, src, out var srcWs, out var srcRect))
            {
                VistaDialog.Show(this, "Reference is not valid.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning);
                return;
            }
            var problem = PivotSource.Problem(srcWs, srcRect);
            if (problem != null) { VistaDialog.Show(this, problem, "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning); return; }
            var data = PivotSource.Read(srcWs, srcRect);
            var dup = data.Fields.GroupBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);

            // where it goes
            IXLWorksheet target = null; int row = 3, col = 1; bool newSheet = d.NewSheet;
            if (!newSheet)
            {
                if (!PivotSheet.TryParseSource(_book.Wb, WS, d.Location, out var loc) || loc.SourceName != null)
                {
                    VistaDialog.Show(this, "Reference is not valid.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning);
                    return;
                }
                target = _book.Wb.Worksheet(loc.SourceSheet);
                row = loc.SourceRect.R1; col = loc.SourceRect.C1;
                var placeholder = new CellRect(row, col, row + 17, col + 2);
                if (target.Name == srcWs.Name && placeholder.Intersects(srcRect))
                {
                    VistaDialog.Show(this, "The PivotTable report cannot overlap the source data.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning);
                    return;
                }
                if (PivotSheet.Overwrites(target, new CellRect(row, col, row, col), null) &&
                    VistaDialog.Show(this, "There's already data in [" + target.Name + "]. Do you want to replace it?", "Valco Spreadsheets", MessageBoxButton.OKCancel, DlgIcon.Warning) != MessageBoxResult.OK) return;
            }
            if (CreatePivot(src, newSheet ? null : target.Name, row, col) == null) return;
            if (dup != null) ShowMessageBar("PivotTable", "The source has more than one column named '" + dup.Key + "'. Only the first one can be used.", "IconInfo");
        }

        /// <summary>Makes an empty PivotTable on a new sheet (targetSheet null) or at (row, col) of a sheet, and shows it.</summary>
        PivotInfo CreatePivot(PivotInfo src, string targetSheet, int row, int col)
        {
            if (!PivotSheet.TryResolveSource(_book.Wb, src, out var srcWs, out var srcRect)) return null;
            bool newSheet = targetSheet == null;
            if (newSheet) { row = 3; col = 1; }
            string name = PivotSheet.NextName(_book.Wb);
            string sheetName = null;
            int position = SheetIdx;
            if (newSheet)
            {
                int n = _book.Wb.Worksheets.Count + 1;
                do sheetName = "Sheet" + n++; while (_book.Wb.Worksheets.Any(w => w.Name.Equals(sheetName, StringComparison.OrdinalIgnoreCase)));
            }
            int lastRow = srcRect.R2, lastCol = srcRect.C2;
            var used = srcWs.LastCellUsed(XLCellsUsedOptions.Contents);
            if (used != null) { lastRow = Math.Min(lastRow, Math.Max(srcRect.R1 + 1, used.Address.RowNumber)); lastCol = Math.Min(lastCol, Math.Max(srcRect.C1, used.Address.ColumnNumber)); }
            bool ok = false;
            Change("Insert PivotTable", () =>
            {
                var ws = newSheet ? _book.Wb.AddWorksheet(sheetName, position) : _book.Wb.Worksheet(targetSheet);
                var sws = _book.Wb.Worksheet(srcWs.Name);
                PivotSheet.Create(ws, row, col, sws.Range(srcRect.R1, srcRect.C1, lastRow, lastCol), name);
                src.Sheet = ws.Name; src.Name = name;
                src.Area = new CellRect(row, col, row + 17, col + 2);
                _book.Extras.Pivots.Add(src);
                ok = true;
            }, structure: true);
            if (!ok) return null;
            ShowSheet(newSheet ? position : _book.Wb.Worksheet(targetSheet).Position);
            G.Select(row, col);
            G.EnsureVisible(row, col);
            _fieldListOn = true;
            _fieldListStale = true;
            QueueSync();
            return _book.Extras.Pivot(src.Sheet, name);
        }

        // ===================================================================== update
        class PivotPlan
        {
            public PivotInfo Info;
            public PivotSpec Spec;
            public PivotSource Source;
            public PivotLayout Layout;
            public int Row, Col;
            public CellRect Area;
            public bool Placeholder;
        }

        PivotPlan Plan(PivotInfo info, PivotSpec spec, out string error)
        {
            error = null;
            var pt = PivotSheet.Find(_book.Wb, info);
            if (pt == null) { error = "The PivotTable report is not valid."; return null; }
            var src = PivotSheet.ReadSource(_book.Wb, info);
            if (src == null) { error = "Reference is not valid. The PivotTable's source data can't be found."; return null; }
            var plan = new PivotPlan { Info = info, Spec = spec, Source = src, Row = pt.TargetCell.Address.RowNumber, Col = pt.TargetCell.Address.ColumnNumber };
            if (IsPlaceholder(spec))
            {
                plan.Placeholder = true;
                plan.Area = new CellRect(plan.Row, plan.Col, plan.Row + 17, plan.Col + 2);
                return plan;
            }
            plan.Layout = PivotEngine.Build(spec, src);
            // report filters go above the table; push it down when there's no room
            if (plan.Row - plan.Layout.FilterRows < 1) plan.Row = 1 + plan.Layout.FilterRows;
            plan.Area = PivotSheet.AreaFor(plan.Layout, plan.Row, plan.Col);
            return plan;
        }

        /// <summary>Writes a plan into the workbook (inside an undoable change).</summary>
        void Execute(PivotPlan plan)
        {
            var info = _book.Extras.Pivot(plan.Info.Sheet, plan.Info.Name);
            var pt = info == null ? null : PivotSheet.Find(_book.Wb, info);
            if (pt == null) return;
            var ws = _book.Wb.Worksheet(info.Sheet);
            if (pt.TargetCell.Address.RowNumber != plan.Row || pt.TargetCell.Address.ColumnNumber != plan.Col)
                try { pt.TargetCell = ws.Cell(plan.Row, plan.Col); } catch { }
            _pivotNote = null;
            try { pt = PivotSheet.WriteSpec(pt, plan.Spec, info); }
            catch (Exception ex)
            {
                _pivotNote = "not updated: " + ex.Message;
                Dispatcher.BeginInvoke(new Action(() => StatusMsg.Text = "PivotTable definition not updated: " + ex.Message));
            }
            if (plan.Placeholder)
            {
                ws.Range(info.Area.R1, info.Area.C1, info.Area.R2, info.Area.C2).Clear(XLClearOptions.Contents | XLClearOptions.NormalFormats);
                info.Area = plan.Area;
            }
            else info.Area = PivotSheet.Render(ws, plan.Layout, plan.Row, plan.Col, info.Area, PivotSheet.LookOf(pt));
        }

        /// <summary>Changes a PivotTable's layout, asking first when it would grow over other data.</summary>
        void ApplyPivot(PivotInfo info, PivotSpec spec, string undoName)
        {
            var plan = Plan(info, spec, out var error);
            if (plan == null) { VistaDialog.Show(this, error, "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning); return; }
            var ws = _book.Wb.Worksheet(info.Sheet);
            var current = _book.Extras.Pivot(info.Sheet, info.Name);
            if (!plan.Placeholder && PivotSheet.Overwrites(ws, plan.Area, current?.Area) &&
                VistaDialog.Show(this, "There's already data in [" + ws.Name + "]. Do you want to replace it?", "Valco Spreadsheets", MessageBoxButton.OKCancel, DlgIcon.Warning) != MessageBoxResult.OK)
            {
                _fieldListStale = true; QueueSync();
                return;
            }
            Change(undoName, () => Execute(plan), structure: true);
            _fieldListStale = true;
            QueueSync();
        }

        void RefreshPivots(IEnumerable<PivotInfo> pivots)
        {
            var plans = new List<PivotPlan>();
            var errors = new List<string>();
            foreach (var p in pivots.ToList())
            {
                var pt = PivotSheet.Find(_book.Wb, p);
                if (pt == null) continue;
                var plan = Plan(p, PivotSheet.ReadSpec(pt, p), out var err);
                if (plan == null) errors.Add(p.Name + ": " + err); else plans.Add(plan);
            }
            if (plans.Count > 0) Change(plans.Count == 1 ? "Refresh" : "Refresh All", () => { foreach (var pl in plans) Execute(pl); }, structure: true);
            if (errors.Count > 0) VistaDialog.Show(this, string.Join("\n", errors), "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning);
            _fieldListStale = true;
            QueueSync();
        }

        /// <summary>Data > Refresh All: every PivotTable, every data table, every formula.</summary>
        void RefreshAllData()
        {
            if (_book.Extras.Pivots.Count > 0) RefreshPivots(_book.Extras.Pivots.Where(p => PivotSheet.Find(_book.Wb, p) != null));
            CalculateNow();
        }

        PivotSpec ActiveSpec(out PivotInfo info)
        {
            info = ActivePivot;
            if (info == null) return null;
            var pt = PivotSheet.Find(_book.Wb, info);
            return pt == null ? null : PivotSheet.ReadSpec(pt, info);
        }

        // ===================================================================== commands
        void PivotOptions()
        {
            var spec = ActiveSpec(out var info);
            if (spec == null) return;
            var d = new PivotOptionsDialog(this, info.Name, spec);
            if (d.ShowDialog() != true) return;
            if (!string.Equals(d.PivotName, info.Name, StringComparison.OrdinalIgnoreCase) &&
                _book.Wb.Worksheets.SelectMany(PivotSheet.All).Any(p => string.Equals(p.Name, d.PivotName, StringComparison.OrdinalIgnoreCase)))
            {
                VistaDialog.Show(this, "A PivotTable report with that name already exists on the destination sheet.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning);
                return;
            }
            spec.GrandRows = d.GrandRows; spec.GrandCols = d.GrandCols; spec.Subtotals = d.Subtotals;
            if (d.PivotName != info.Name)
            {
                string oldName = info.Name, newName = d.PivotName, sheet = info.Sheet;
                Change("PivotTable Options", () =>
                {
                    var i = _book.Extras.Pivot(sheet, oldName);
                    var pt = i == null ? null : PivotSheet.Find(_book.Wb, i);
                    if (pt == null) return;
                    pt.Name = newName;
                    i.Name = newName;
                }, structure: true);
                info = _book.Extras.Pivot(sheet, newName);
                if (info == null) return;
            }
            ApplyPivot(info, spec, "PivotTable Options");
        }

        void PivotSetTotals(bool? subtotals = null, bool? grandRows = null, bool? grandCols = null)
        {
            var spec = ActiveSpec(out var info);
            if (spec == null) return;
            if (subtotals.HasValue) spec.Subtotals = subtotals.Value;
            if (grandRows.HasValue) spec.GrandRows = grandRows.Value;
            if (grandCols.HasValue) spec.GrandCols = grandCols.Value;
            ApplyPivot(info, spec, subtotals.HasValue ? "Subtotals" : "Grand Totals");
        }

        /// <summary>The value field, row field or filter under the active cell.</summary>
        (PivotValueField Value, string Field) FieldAtActive(PivotInfo info, PivotSpec spec)
        {
            var src = PivotSheet.ReadSource(_book.Wb, info);
            if (src == null || IsPlaceholder(spec)) return (null, null);
            var plan = Plan(info, spec, out _);
            if (plan?.Layout == null) return (null, null);
            int dr = G.View.ActiveRow - plan.Area.R1, dc = G.View.ActiveCol - plan.Area.C1;
            var vals = spec.Values.Where(v => src.IndexOf(v.Source) >= 0).ToList();
            foreach (var c in plan.Layout.Cells)
            {
                if (c.Row != dr || c.Col != dc) continue;
                if (c.ValueIndex >= 0 && c.ValueIndex < vals.Count) return (vals[c.ValueIndex], null);
                if (c.Field != null) return (null, c.Field);
                if (c.Kind == PivotCellKind.FilterName || c.Kind == PivotCellKind.FilterValue)
                {
                    int fi = c.Row;
                    if (fi < spec.Filters.Count) return (null, spec.Filters[fi].Source);
                }
            }
            // a data cell with no value (blank) still belongs to a value column
            if (vals.Count == 1) return (vals[0], null);
            return (null, null);
        }

        void PivotFieldSettings()
        {
            var spec = ActiveSpec(out var info);
            if (spec == null) return;
            var (vf, field) = FieldAtActive(info, spec);
            if (vf != null)
            {
                var d = new ValueFieldDialog(this, vf, spec);
                if (d.ShowDialog() != true) return;
                int i = spec.Values.FindIndex(v => PivotSpec.Same(v.Name, vf.Name));
                if (i >= 0) spec.Values[i] = d.Result;
                ApplyPivot(info, spec, "Value Field Settings");
                return;
            }
            var filter = field == null ? null : spec.Filters.FirstOrDefault(f => PivotSpec.Same(f.Source, field));
            if (filter != null)
            {
                var src = PivotSheet.ReadSource(_book.Wb, info);
                var d = new PivotItemsDialog(this, field, PivotEngine.Items(src, field), filter.Selected);
                if (d.ShowDialog() != true) return;
                filter.Selected = d.Selected;
                ApplyPivot(info, spec, "Filter");
                return;
            }
            VistaDialog.Show(this, "Select a value or a report filter in the PivotTable to change its settings.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Info);
        }

        void PivotChangeSource()
        {
            var info = ActivePivot;
            if (info == null) return;
            var text = InputDialog.Ask(this, "Change PivotTable Data Source", "Table/Range:", info.SourceText);
            if (text == null) return;
            if (!PivotSheet.TryParseSource(_book.Wb, WS, text, out var src) || !PivotSheet.TryResolveSource(_book.Wb, src, out var sws, out var rect))
            {
                VistaDialog.Show(this, "Reference is not valid.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning);
                return;
            }
            var problem = PivotSource.Problem(sws, rect);
            if (problem != null) { VistaDialog.Show(this, problem, "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning); return; }
            var pt = PivotSheet.Find(_book.Wb, info);
            var spec = PivotSheet.ReadSpec(pt, info);
            var data = PivotSource.Read(sws, rect);
            // fields that aren't in the new source drop out
            foreach (var f in spec.Rows.Concat(spec.Columns).Concat(spec.Filters.Select(x => x.Source)).Concat(spec.Values.Select(v => v.Source)).ToList())
                if (data.IndexOf(f) < 0) spec.Remove(f);
            string sheet = info.Sheet, name = info.Name;
            int lastRow = rect.R2, lastCol = rect.C2;
            var used = sws.LastCellUsed(XLCellsUsedOptions.Contents);
            if (used != null) { lastRow = Math.Min(lastRow, Math.Max(rect.R1 + 1, used.Address.RowNumber)); lastCol = Math.Min(lastCol, Math.Max(rect.C1, used.Address.ColumnNumber)); }
            Change("Change Data Source", () =>
            {
                var i = _book.Extras.Pivot(sheet, name);
                var old = i == null ? null : PivotSheet.Find(_book.Wb, i);
                if (old == null) return;
                var ws = _book.Wb.Worksheet(sheet);
                int row = old.TargetCell.Address.RowNumber, col = old.TargetCell.Address.ColumnNumber;
                // a new cache: the PivotTable is made again on the new range with the same layout
                ws.PivotTables.Delete(name);
                var pt2 = PivotSheet.Create(ws, row, col, _book.Wb.Worksheet(sws.Name).Range(rect.R1, rect.C1, lastRow, lastCol), name);
                i.SourceSheet = src.SourceSheet; i.SourceRect = src.SourceRect; i.SourceName = src.SourceName;
                var plan = new PivotPlan { Info = i, Spec = spec, Source = data, Row = row, Col = col };
                if (IsPlaceholder(spec)) { plan.Placeholder = true; plan.Area = new CellRect(row, col, row + 17, col + 2); }
                else { plan.Layout = PivotEngine.Build(spec, data); if (plan.Row - plan.Layout.FilterRows < 1) plan.Row = 1 + plan.Layout.FilterRows; }
                Execute(plan);
            }, structure: true);
            _fieldListStale = true;
            QueueSync();
        }

        void PivotClearAll()
        {
            var info = ActivePivot;
            if (info == null) return;
            ApplyPivot(info, new PivotSpec { Name = info.Name }, "Clear All");
        }

        void PivotSelect()
        {
            var info = ActivePivot;
            if (info == null) return;
            G.SelectRect(info.Area, info.Area.R1, info.Area.C1);
        }

        void PivotMove()
        {
            var info = ActivePivot;
            if (info == null) return;
            var text = InputDialog.Ask(this, "Move PivotTable", "Location:", PivotInfo.Quote(WS.Name) + "!" + PivotInfo.Abs(new CellRect(info.Area.R1, info.Area.C1, info.Area.R1, info.Area.C1)));
            if (text == null) return;
            if (!PivotSheet.TryParseSource(_book.Wb, WS, text, out var loc) || loc.SourceName != null)
            {
                VistaDialog.Show(this, "Reference is not valid.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning);
                return;
            }
            var pt = PivotSheet.Find(_book.Wb, info);
            var spec = PivotSheet.ReadSpec(pt, info);
            var src = PivotSheet.ReadSource(_book.Wb, info);
            if (src == null) return;
            var target = _book.Wb.Worksheet(loc.SourceSheet);
            int filterRows = IsPlaceholder(spec) ? 0 : PivotEngine.Build(spec, src).FilterRows;
            int row = loc.SourceRect.R1 + filterRows, col = loc.SourceRect.C1;
            string sheet = info.Sheet, name = info.Name;
            bool sameSheet = string.Equals(target.Name, sheet, StringComparison.OrdinalIgnoreCase);
            var layout = IsPlaceholder(spec) ? null : PivotEngine.Build(spec, src);
            var newArea = layout == null ? new CellRect(row, col, row + 17, col + 2) : PivotSheet.AreaFor(layout, row, col);
            if (PivotSheet.Overwrites(target, newArea, sameSheet ? info.Area : (CellRect?)null) &&
                VistaDialog.Show(this, "There's already data in [" + target.Name + "]. Do you want to replace it?", "Valco Spreadsheets", MessageBoxButton.OKCancel, DlgIcon.Warning) != MessageBoxResult.OK) return;
            Change("Move PivotTable", () =>
            {
                var i = _book.Extras.Pivot(sheet, name);
                var old = i == null ? null : PivotSheet.Find(_book.Wb, i);
                if (old == null) return;
                var ows = _book.Wb.Worksheet(sheet);
                ows.Range(i.Area.R1, i.Area.C1, i.Area.R2, i.Area.C2).Clear(XLClearOptions.Contents | XLClearOptions.NormalFormats);
                var tws = _book.Wb.Worksheet(target.Name);
                if (sameSheet) old.TargetCell = tws.Cell(row, col);
                else
                {
                    // made again on the other sheet from the same source; the layout is written below
                    ows.PivotTables.Delete(name);
                    var range = SourceRange(i);
                    if (range == null) return;
                    PivotSheet.Create(tws, row, col, range, name);
                }
                i.Sheet = tws.Name;
                i.Area = new CellRect(row, col, row, col);
                var plan = new PivotPlan { Info = i, Spec = spec, Source = src, Row = row, Col = col };
                if (layout == null) { plan.Placeholder = true; plan.Area = newArea; } else plan.Layout = layout;
                Execute(plan);
            }, structure: true);
            ShowSheet(target.Position);
            G.Select(row, col);
            _fieldListStale = true;
            QueueSync();
        }

        /// <summary>A PivotTable's source cells, cut to the used part of the sheet.</summary>
        IXLRange SourceRange(PivotInfo info)
        {
            if (!PivotSheet.TryResolveSource(_book.Wb, info, out var sws, out var rect)) return null;
            int lastRow = rect.R2, lastCol = rect.C2;
            var used = sws.LastCellUsed(XLCellsUsedOptions.Contents);
            if (used != null) { lastRow = Math.Min(lastRow, Math.Max(rect.R1 + 1, used.Address.RowNumber)); lastCol = Math.Min(lastCol, Math.Max(rect.C1, used.Address.ColumnNumber)); }
            return sws.Range(rect.R1, rect.C1, lastRow, lastCol);
        }

        /// <summary>PivotTable items at the top of the cell menu.</summary>
        void AddPivotMenuItems(ContextMenu m)
        {
            var info = ActivePivot;
            if (info == null) return;
            var pt = PivotSheet.Find(_book.Wb, info);
            var spec = pt == null ? null : PivotSheet.ReadSpec(pt, info);
            m.Items.Add(RB.MI("Refresh", () => Cmd(() => RefreshPivots(new[] { info })), "IconRefresh"));
            if (spec != null)
            {
                var (vf, field) = FieldAtActive(info, spec);
                if (vf != null)
                {
                    var by = new MenuItem { Header = "Summarize Data By" };
                    foreach (var (f, label) in new[] { (PivotFunc.Sum, "Sum"), (PivotFunc.Count, "Count"), (PivotFunc.Average, "Average"), (PivotFunc.Max, "Max"), (PivotFunc.Min, "Min"), (PivotFunc.Product, "Product") })
                    {
                        var fn = f;
                        by.Items.Add(RB.MI(label, () => Cmd(() =>
                        {
                            var s2 = PivotSheet.ReadSpec(PivotSheet.Find(_book.Wb, info), info);
                            var v = s2.Values.FirstOrDefault(x => PivotSpec.Same(x.Name, vf.Name));
                            if (v == null) return;
                            bool autoName = PivotSpec.Same(v.Name, s2.DefaultValueName(v.Func, v.Source, v));
                            v.Func = fn;
                            if (autoName) v.Name = s2.DefaultValueName(fn, v.Source, v);
                            ApplyPivot(info, s2, "Summarize Data By");
                        }), null, null, vf.Func == fn));
                    }
                    m.Items.Add(by);
                    m.Items.Add(RB.MI("Value Field Settings...", () => Cmd(PivotFieldSettings)));
                    m.Items.Add(RB.MI("Remove \"" + vf.Name + "\"", () => Cmd(() =>
                    {
                        var s2 = PivotSheet.ReadSpec(PivotSheet.Find(_book.Wb, info), info);
                        s2.Values.RemoveAll(x => PivotSpec.Same(x.Name, vf.Name));
                        ApplyPivot(info, s2, "Remove Field");
                    })));
                }
                else if (field != null)
                {
                    if (spec.Rows.Any(x => PivotSpec.Same(x, field)) || spec.Columns.Any(x => PivotSpec.Same(x, field)))
                        m.Items.Add(PivotItemFilterMenu(info, field));
                    m.Items.Add(RB.MI("Remove \"" + field + "\"", () => Cmd(() =>
                    {
                        var s2 = PivotSheet.ReadSpec(PivotSheet.Find(_book.Wb, info), info);
                        s2.Rows.RemoveAll(x => PivotSpec.Same(x, field));
                        s2.Columns.RemoveAll(x => PivotSpec.Same(x, field));
                        s2.Filters.RemoveAll(x => PivotSpec.Same(x.Source, field));
                        ApplyPivot(info, s2, "Remove Field");
                    })));
                }
            }
            m.Items.Add(RB.MI(_fieldListOn ? "Hide Field List" : "Show Field List", () => { _fieldListOn = !_fieldListOn; SyncPivotUi(); }));
            m.Items.Add(new Separator());
        }

        /// <summary>Filter on a row/column label: keep or hide the selected items, or show them all again.</summary>
        MenuItem PivotItemFilterMenu(PivotInfo info, string field)
        {
            var menu = new MenuItem { Header = "Filter", Icon = Ico("IconFilter") };
            var picked = G.View.Selection.SelectMany(r => Enumerable.Range(r.R1, Math.Min(r.Rows, 500)).SelectMany(row => Enumerable.Range(r.C1, Math.Min(r.Cols, 50)).Select(col => WS.Cell(row, col).GetFormattedString())))
                .Where(t => !string.IsNullOrEmpty(t)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            List<string> Items()
            {
                var src = PivotSheet.ReadSource(_book.Wb, info);
                return src == null ? new List<string>() : PivotEngine.Items(src, field);
            }
            void Set(Func<List<string>, List<string>, List<string>> hidden, string undo)
            {
                Cmd(() =>
                {
                    var s2 = PivotSheet.ReadSpec(PivotSheet.Find(_book.Wb, info), info);
                    var all = Items();
                    var sel = all.Where(i => picked.Any(p => string.Equals(p, i, StringComparison.OrdinalIgnoreCase))).ToList();
                    var h = hidden(all, sel).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (h.Count >= all.Count) { Warn("You must keep at least one item."); return; }
                    if (h.Count == 0) s2.Hidden.Remove(field); else s2.Hidden[field] = h;
                    ApplyPivot(info, s2, undo);
                });
            }
            menu.Items.Add(RB.MI("Keep Only Selected Items", () => Set((all, sel) => sel.Count == 0 ? new List<string>() : all.Except(sel, StringComparer.OrdinalIgnoreCase).ToList(), "Filter")));
            menu.Items.Add(RB.MI("Hide Selected Items", () => Set((all, sel) => PivotSheet.ReadSpec(PivotSheet.Find(_book.Wb, info), info).HiddenOf(field).Concat(sel).ToList(), "Filter")));
            menu.Items.Add(new Separator());
            menu.Items.Add(RB.MI("Select Items...", () => Cmd(() =>
            {
                var s2 = PivotSheet.ReadSpec(PivotSheet.Find(_book.Wb, info), info);
                var all = Items();
                var hidden = s2.HiddenOf(field);
                var d = new PivotItemsDialog(this, field, all, hidden.Count == 0 ? null : all.Where(i => !hidden.Any(x => string.Equals(x, i, StringComparison.OrdinalIgnoreCase))).ToList());
                if (d.ShowDialog() != true) return;
                if (d.Selected == null) s2.Hidden.Remove(field);
                else s2.Hidden[field] = all.Where(i => !d.Selected.Any(x => string.Equals(x, i, StringComparison.OrdinalIgnoreCase))).ToList();
                ApplyPivot(info, s2, "Filter");
            })));
            var clear = RB.MI("Clear Filter From \"" + field + "\"", () => Set((all, sel) => new List<string>(), "Clear Filter"), "IconClearFilter");
            try { clear.IsEnabled = PivotSheet.ReadSpec(PivotSheet.Find(_book.Wb, info), info).HiddenOf(field).Count > 0; } catch { }
            menu.Items.Add(clear);
            return menu;
        }

        /// <summary>Typing over a PivotTable isn't allowed (Excel: "Cannot change this part of a PivotTable report.").</summary>
        bool BlockedByPivotOrTable(IEnumerable<CellRect> region)
        {
            foreach (var rc in region)
            {
                foreach (var p in _book.Extras.Pivots)
                    if (string.Equals(p.Sheet, WS.Name, StringComparison.OrdinalIgnoreCase) && p.Area.Intersects(rc) && PivotSheet.Find(_book.Wb, p) != null)
                    {
                        VistaDialog.Show(this, "Cannot change this part of a PivotTable report.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning);
                        return true;
                    }
                foreach (var d in _book.Extras.DataTables)
                    if (string.Equals(d.Sheet, WS.Name, StringComparison.OrdinalIgnoreCase) && d.Results.Intersects(rc))
                    {
                        VistaDialog.Show(this, "Cannot change part of a data table.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning);
                        return true;
                    }
            }
            return false;
        }
    }
}
