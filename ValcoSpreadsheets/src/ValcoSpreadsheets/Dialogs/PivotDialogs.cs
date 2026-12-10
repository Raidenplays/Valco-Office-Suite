using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ValcoSpreadsheets.Model;

namespace ValcoSpreadsheets
{
    /// <summary>Insert > PivotTable: the source range and where the report goes.</summary>
    public class CreatePivotDialog : VDialog
    {
        public string Source, Location;
        public bool NewSheet = true;

        public CreatePivotDialog(Window owner, string source, string location) : base(owner, "Create PivotTable", 420)
        {
            var sp = new StackPanel();
            sp.Children.Add(Label("Choose the data that you want to analyze"));
            var src = Box(source, 300);
            sp.Children.Add(Group("Select a table or range", Row(new TextBlock { Text = "Table/Range:", Width = 80, VerticalAlignment = VerticalAlignment.Center }, src)));
            sp.Children.Add(Label("Choose where you want the PivotTable report to be placed", 6));
            var rNew = Radio("New Worksheet", "loc", true);
            var rOld = Radio("Existing Worksheet", "loc", false);
            var loc = Box(location, 300); loc.IsEnabled = false;
            rOld.Checked += (s, e) => { loc.IsEnabled = true; loc.Focus(); loc.SelectAll(); };
            rNew.Checked += (s, e) => loc.IsEnabled = false;
            var g = new StackPanel();
            g.Children.Add(rNew); g.Children.Add(rOld);
            g.Children.Add(Row(new TextBlock { Text = "Location:", Width = 80, VerticalAlignment = VerticalAlignment.Center }, loc));
            sp.Children.Add(Group("Placement", g));
            Build(sp, () =>
            {
                Source = src.Text.Trim(); NewSheet = rNew.IsChecked == true; Location = loc.Text.Trim();
                return Source.Length > 0 && (NewSheet || Location.Length > 0);
            });
            Loaded += (s, e) => { src.Focus(); src.SelectAll(); };
        }
    }

    /// <summary>Value Field Settings: how a value field is summarized and shown.</summary>
    public class ValueFieldDialog : VDialog
    {
        public PivotValueField Result;
        static readonly (PivotFunc F, string Name)[] Funcs =
        {
            (PivotFunc.Sum, "Sum"), (PivotFunc.Count, "Count"), (PivotFunc.Average, "Average"), (PivotFunc.Max, "Max"), (PivotFunc.Min, "Min"),
            (PivotFunc.Product, "Product"), (PivotFunc.CountNumbers, "Count Numbers"), (PivotFunc.StdDev, "StdDev"), (PivotFunc.StdDevp, "StdDevp"),
            (PivotFunc.Var, "Var"), (PivotFunc.Varp, "Varp"),
        };
        static readonly (PivotShowAs S, string Name)[] Shows =
        {
            (PivotShowAs.Normal, "Normal"), (PivotShowAs.PercentOfRow, "% of row"), (PivotShowAs.PercentOfColumn, "% of column"), (PivotShowAs.PercentOfTotal, "% of total"),
        };

        public ValueFieldDialog(Window owner, PivotValueField field, PivotSpec spec) : base(owner, "Value Field Settings", 340)
        {
            var sp = new StackPanel();
            sp.Children.Add(Row(new TextBlock { Text = "Source Name:", Width = 90 }, new TextBlock { Text = field.Source, FontWeight = FontWeights.SemiBold }));
            var name = Box(field.Name, 220);
            sp.Children.Add(Row(new TextBlock { Text = "Custom Name:", Width = 90, VerticalAlignment = VerticalAlignment.Center }, name));
            var tabs = new TabControl { Margin = new Thickness(0, 6, 0, 0) };
            var list = new ListBox { Height = 150, Margin = new Thickness(6) };
            foreach (var f in Funcs) list.Items.Add(f.Name);
            list.SelectedIndex = Array.FindIndex(Funcs, f => f.F == field.Func);
            var p1 = new StackPanel();
            p1.Children.Add(new TextBlock { Text = "Summarize value field by", FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 6, 6, 0) });
            p1.Children.Add(new TextBlock { Text = "Choose the type of calculation that you want to use to summarize data from selected field", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 6, 0) });
            p1.Children.Add(list);
            tabs.Items.Add(new TabItem { Header = "Summarize by", Content = p1 });
            var show = Combo(Shows.Select(s => s.Name), Math.Max(0, Array.FindIndex(Shows, s => s.S == field.ShowAs)), 200);
            show.Margin = new Thickness(6);
            var p2 = new StackPanel();
            p2.Children.Add(new TextBlock { Text = "Show values as", Margin = new Thickness(6, 6, 6, 0) });
            p2.Children.Add(show);
            tabs.Items.Add(new TabItem { Header = "Show values as", Content = p2 });
            sp.Children.Add(tabs);
            // the default name follows the function, like Excel
            string auto = spec.DefaultValueName(field.Func, field.Source, field);
            list.SelectionChanged += (s, e) =>
            {
                if (list.SelectedIndex < 0) return;
                if (name.Text == auto || name.Text == field.Name && field.Name == auto)
                    name.Text = auto = spec.DefaultValueName(Funcs[list.SelectedIndex].F, field.Source, field);
            };
            Build(sp, () =>
            {
                var n = name.Text.Trim();
                if (n.Length == 0) return false;
                if (spec.Values.Any(v => v != field && PivotSpec.Same(v.Name, n)))
                {
                    VistaDialog.Show(this, "PivotTable field name already exists.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning);
                    return false;
                }
                Result = field.Clone();
                Result.Name = n;
                Result.Func = Funcs[Math.Max(0, list.SelectedIndex)].F;
                Result.ShowAs = Shows[Math.Max(0, show.SelectedIndex)].S;
                return true;
            });
            Loaded += (s, e) => name.Focus();
        }
    }

    /// <summary>A report filter's item checklist.</summary>
    public class PivotItemsDialog : VDialog
    {
        public List<string> Selected; // null = all

        public PivotItemsDialog(Window owner, string field, List<string> items, List<string> selected) : base(owner, "Select Items: " + field, 280)
        {
            var sp = new StackPanel();
            var all = Chk("(All)", selected == null);
            var boxes = new List<CheckBox>();
            var list = new StackPanel();
            bool syncing = false;
            foreach (var it in items)
            {
                var cb = Chk(it, selected == null || selected.Any(s => string.Equals(s, it, StringComparison.OrdinalIgnoreCase)));
                cb.Margin = new Thickness(14, 1, 0, 1);
                cb.Click += (s, e) => { syncing = true; all.IsChecked = boxes.All(b => b.IsChecked == true) ? true : boxes.Any(b => b.IsChecked == true) ? null : false; syncing = false; };
                boxes.Add(cb); list.Children.Add(cb);
            }
            all.IsThreeState = false;
            all.Click += (s, e) => { if (syncing) return; bool on = all.IsChecked == true; foreach (var b in boxes) b.IsChecked = on; };
            sp.Children.Add(all);
            sp.Children.Add(new ScrollViewer { Content = list, Height = 200, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Build(sp, () =>
            {
                var on = boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Content).ToList();
                if (on.Count == 0) { VistaDialog.Show(this, "You must select at least one item.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning); return false; }
                Selected = on.Count == boxes.Count ? null : on;
                return true;
            });
        }
    }

    /// <summary>PivotTable Options: name, totals.</summary>
    public class PivotOptionsDialog : VDialog
    {
        public string PivotName;
        public bool GrandRows, GrandCols, Subtotals;

        public PivotOptionsDialog(Window owner, string name, PivotSpec spec) : base(owner, "PivotTable Options", 340)
        {
            var sp = new StackPanel();
            var nm = Box(name, 220);
            sp.Children.Add(Row(new TextBlock { Text = "Name:", Width = 60, VerticalAlignment = VerticalAlignment.Center }, nm));
            var gc = Chk("Show grand totals for rows", spec.GrandCols);
            var gr = Chk("Show grand totals for columns", spec.GrandRows);
            var st = Chk("Show subtotals", spec.Subtotals);
            var g = new StackPanel(); g.Children.Add(gc); g.Children.Add(gr); g.Children.Add(st);
            sp.Children.Add(Group("Totals", g));
            Build(sp, () =>
            {
                PivotName = nm.Text.Trim();
                if (PivotName.Length == 0) return false;
                GrandCols = gc.IsChecked == true; GrandRows = gr.IsChecked == true; Subtotals = st.IsChecked == true;
                return true;
            });
        }
    }

    /// <summary>
    /// The PivotTable Field List pane: tick fields to add them, drag them between Report Filter, Column Labels,
    /// Row Labels and Σ Values, and open each field's menu.
    /// </summary>
    public class PivotFieldList : Border
    {
        const string DragFormat = "ValcoPivotField";
        public event Action<PivotSpec> SpecChanged;
        public event Action Closed;
        public event Action<PivotValueField> ValueSettingsRequested;
        public event Action<string> FilterItemsRequested;

        PivotSpec _spec;
        List<string> _fields = new();
        Func<string, PivotFunc> _defaultFunc = _ => PivotFunc.Sum;
        readonly StackPanel _fieldPanel = new StackPanel();
        readonly Dictionary<PivotZone, StackPanel> _zones = new();
        readonly CheckBox _defer;
        readonly Button _update;
        Point _dragStart;
        bool _pendingUpdate;

        public PivotFieldList()
        {
            Width = 250;
            BorderThickness = new Thickness(1, 0, 0, 0);
            SetResourceReference(BackgroundProperty, "Rb.TabStrip");
            SetResourceReference(BorderBrushProperty, "ChromeLine");
            var root = new DockPanel { Margin = new Thickness(6, 4, 6, 6) };

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var close = new Button { Style = (Style)Application.Current.FindResource("FmtButton"), ToolTip = "Close", Padding = new Thickness(3), Content = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L7,7 M7,0 L0,7"), StrokeThickness = 1.4 } };
            ((System.Windows.Shapes.Path)close.Content).SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Rb.Text");
            close.Click += (s, e) => Closed?.Invoke();
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(Text("PivotTable Field List", true));
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            // bottom: defer layout update
            var bottom = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            _update = new Button { Content = "Update", Style = (Style)Application.Current.FindResource("DialogButton"), MinWidth = 60, IsEnabled = false };
            _update.Click += (s, e) => { _pendingUpdate = false; _update.IsEnabled = false; SpecChanged?.Invoke(_spec.Clone()); };
            DockPanel.SetDock(_update, Dock.Right);
            bottom.Children.Add(_update);
            _defer = new CheckBox { Content = "Defer Layout Update", VerticalAlignment = VerticalAlignment.Center };
            _defer.SetResourceReference(Control.ForegroundProperty, "Rb.Text");
            _defer.Click += (s, e) => { if (_defer.IsChecked != true && _pendingUpdate) { _pendingUpdate = false; _update.IsEnabled = false; SpecChanged?.Invoke(_spec.Clone()); } };
            bottom.Children.Add(_defer);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);

            // the four areas
            var areas = new System.Windows.Controls.Grid { Height = 230 };
            areas.ColumnDefinitions.Add(new ColumnDefinition()); areas.ColumnDefinitions.Add(new ColumnDefinition());
            areas.RowDefinitions.Add(new RowDefinition()); areas.RowDefinitions.Add(new RowDefinition());
            void AddZone(PivotZone z, string title, int r, int c)
            {
                var panel = new StackPanel();
                _zones[z] = panel;
                var box = new Border
                {
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(c == 0 ? 0 : 3, 0, c == 0 ? 3 : 0, 0),
                    Child = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, AllowDrop = true, Tag = z
                };
                Field(box);
                box.DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
                box.Drop += (s, e) => DropOn(z, panel, e);
                var dock = new DockPanel { Margin = new Thickness(0, r == 0 ? 0 : 4, 0, 0) };
                var lbl = Text(title, false);
                lbl.Margin = new Thickness(0, 0, 0, 2);
                DockPanel.SetDock(lbl, Dock.Top);
                dock.Children.Add(lbl);
                dock.Children.Add(box);
                System.Windows.Controls.Grid.SetRow(dock, r); System.Windows.Controls.Grid.SetColumn(dock, c);
                areas.Children.Add(dock);
            }
            AddZone(PivotZone.Filters, "Report Filter", 0, 0);
            AddZone(PivotZone.Columns, "Column Labels", 0, 1);
            AddZone(PivotZone.Rows, "Row Labels", 1, 0);
            AddZone(PivotZone.Values, "Σ Values", 1, 1);
            var areaHead = Text("Drag fields between areas below:", false);
            areaHead.Margin = new Thickness(0, 6, 0, 4);
            var areaDock = new DockPanel();
            DockPanel.SetDock(areaHead, Dock.Top);
            areaDock.Children.Add(areaHead);
            areaDock.Children.Add(areas);
            DockPanel.SetDock(areaDock, Dock.Bottom);
            root.Children.Add(areaDock);

            // fields
            var fh = Text("Choose fields to add to report:", false);
            fh.Margin = new Thickness(0, 0, 0, 3);
            DockPanel.SetDock(fh, Dock.Top);
            root.Children.Add(fh);
            var fieldBox = new Border
            {
                BorderThickness = new Thickness(1), AllowDrop = true,
                Child = new ScrollViewer { Content = _fieldPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(3) }
            };
            Field(fieldBox);
            // dragging a field out of an area back to the list removes it, like Excel
            fieldBox.DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
            fieldBox.Drop += (s, e) =>
            {
                if (!(e.Data.GetData(DragFormat) is string d)) return;
                var (zone, index, field) = Parse(d);
                if (zone == null) return;
                RemoveAt(zone.Value, index, field);
                Changed();
            };
            root.Children.Add(fieldBox);
            Child = root;
        }

        /// <summary>The list boxes follow the colour scheme like the ribbon's fields.</summary>
        static void Field(Border b)
        {
            b.SetResourceReference(BackgroundProperty, "Rb.Field");
            b.SetResourceReference(BorderBrushProperty, "Rb.FieldBorder");
        }

        static TextBlock Text(string t, bool bold)
        {
            var tb = new TextBlock { Text = t, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "Rb.Text");
            return tb;
        }

        public PivotSpec Spec => _spec;

        /// <summary>Shows a PivotTable's fields and layout.</summary>
        public void Bind(PivotSpec spec, List<string> fields, Func<string, PivotFunc> defaultFunc)
        {
            _spec = spec.Clone();
            _fields = fields ?? new List<string>();
            _defaultFunc = defaultFunc ?? (_ => PivotFunc.Sum);
            _pendingUpdate = false; _update.IsEnabled = false;
            Rebuild();
        }

        void Rebuild()
        {
            _fieldPanel.Children.Clear();
            foreach (var f in _fields)
            {
                if (string.IsNullOrEmpty(f)) continue;
                var used = _spec.Uses(f);
                var cb = new CheckBox { Content = f, IsChecked = used, Margin = new Thickness(0, 1, 0, 1), FontWeight = used ? FontWeights.Bold : FontWeights.Normal };
                cb.SetResourceReference(Control.ForegroundProperty, "Rb.FieldText");
                string field = f;
                cb.Click += (s, e) =>
                {
                    if (cb.IsChecked == true)
                    {
                        // numbers go to Values, everything else to Row Labels (Excel's rule)
                        var fn = _defaultFunc(field);
                        if (fn == PivotFunc.Sum) _spec.Values.Add(new PivotValueField { Source = field, Func = fn, Name = _spec.DefaultValueName(fn, field) });
                        else _spec.Rows.Add(field);
                    }
                    else _spec.Remove(field);
                    Changed();
                };
                cb.PreviewMouseLeftButtonDown += (s, e) => _dragStart = e.GetPosition(this);
                cb.MouseMove += (s, e) => StartDrag(e, "new|-1|" + field, cb);
                _fieldPanel.Children.Add(cb);
            }
            foreach (var z in _zones.Keys.ToList())
            {
                var panel = _zones[z];
                panel.Children.Clear();
                var names = Names(z);
                for (int i = 0; i < names.Count; i++) panel.Children.Add(Chip(z, i, names[i].Field, names[i].Label));
            }
        }

        List<(string Field, string Label)> Names(PivotZone z) => z switch
        {
            PivotZone.Filters => _spec.Filters.Select(f => (f.Source, f.Source)).ToList(),
            PivotZone.Columns => _spec.Columns.Select(c => (c, c)).ToList(),
            PivotZone.Rows => _spec.Rows.Select(r => (r, r)).ToList(),
            _ => _spec.Values.Select(v => (v.Source, v.Name)).ToList(),
        };

        FrameworkElement Chip(PivotZone z, int index, string field, string label)
        {
            var arrow = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L6,0 L3,3.5 Z"), Fill = new SolidColorBrush(Color.FromRgb(0x3B, 0x4A, 0x5C)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 2, 0) };
            var dock = new DockPanel();
            DockPanel.SetDock(arrow, Dock.Right);
            dock.Children.Add(arrow);
            dock.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var chip = new Border
            {
                Child = dock, Margin = new Thickness(2, 2, 2, 0), Padding = new Thickness(4, 2, 2, 2), Tag = index, Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x9E, 0xB6, 0xCE)),
                Background = new LinearGradientBrush(Color.FromRgb(0xF7, 0xFA, 0xFD), Color.FromRgb(0xDD, 0xE8, 0xF5), 90),
                ToolTip = label
            };
            chip.PreviewMouseLeftButtonDown += (s, e) => _dragStart = e.GetPosition(this);
            chip.MouseMove += (s, e) => StartDrag(e, z + "|" + index + "|" + field, chip);
            chip.MouseLeftButtonUp += (s, e) => { var m = ChipMenu(z, index, field); m.PlacementTarget = chip; m.Placement = PlacementMode.Bottom; m.IsOpen = true; };
            return chip;
        }

        ContextMenu ChipMenu(PivotZone z, int index, string field)
        {
            int count = Names(z).Count;
            var m = new ContextMenu();
            void Item(string text, Action a, bool enabled = true)
            {
                var mi = new MenuItem { Header = text, IsEnabled = enabled };
                mi.Click += (s, e) => { a(); Changed(); };
                m.Items.Add(mi);
            }
            Item("Move Up", () => Move(z, index, index - 1), index > 0);
            Item("Move Down", () => Move(z, index, index + 1), index < count - 1);
            Item("Move to Beginning", () => Move(z, index, 0), index > 0);
            Item("Move to End", () => Move(z, index, count - 1), index < count - 1);
            m.Items.Add(new Separator());
            Item("Move to Report Filter", () => MoveTo(z, index, field, PivotZone.Filters, -1), z != PivotZone.Filters);
            Item("Move to Row Labels", () => MoveTo(z, index, field, PivotZone.Rows, -1), z != PivotZone.Rows);
            Item("Move to Column Labels", () => MoveTo(z, index, field, PivotZone.Columns, -1), z != PivotZone.Columns);
            Item("Move to Values", () => MoveTo(z, index, field, PivotZone.Values, -1), z != PivotZone.Values);
            m.Items.Add(new Separator());
            Item("Remove Field", () => RemoveAt(z, index, field));
            if (z == PivotZone.Values)
            {
                m.Items.Add(new Separator());
                var mi = new MenuItem { Header = "Value Field Settings..." };
                mi.Click += (s, e) => { if (index < _spec.Values.Count) ValueSettingsRequested?.Invoke(_spec.Values[index]); };
                m.Items.Add(mi);
            }
            else
            {
                m.Items.Add(new Separator());
                var mi = new MenuItem { Header = z == PivotZone.Filters ? "Select Items..." : "Filter Items..." };
                mi.Click += (s, e) => FilterItemsRequested?.Invoke(field);
                m.Items.Add(mi);
            }
            return m;
        }

        void StartDrag(MouseEventArgs e, string payload, FrameworkElement source)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            DragDrop.DoDragDrop(source, new DataObject(DragFormat, payload), DragDropEffects.Move);
        }

        static (PivotZone? Zone, int Index, string Field) Parse(string d)
        {
            var parts = d.Split(new[] { '|' }, 3);
            if (parts.Length < 3) return (null, -1, null);
            PivotZone? z = Enum.TryParse<PivotZone>(parts[0], out var zz) ? zz : (PivotZone?)null;
            int.TryParse(parts[1], out int i);
            return (z, i, parts[2]);
        }

        void DropOn(PivotZone target, StackPanel panel, DragEventArgs e)
        {
            if (!(e.Data.GetData(DragFormat) is string d)) return;
            var (zone, index, field) = Parse(d);
            // insert before the chip under the mouse
            int at = -1;
            for (int i = 0; i < panel.Children.Count; i++)
            {
                if (!(panel.Children[i] is FrameworkElement fe)) continue;
                var pt = e.GetPosition(fe);
                if (pt.Y < fe.ActualHeight / 2) { at = i; break; }
            }
            if (zone == null) AddTo(target, field, at);
            else if (zone == target)
            {
                int count = Names(target).Count;
                int to = at < 0 ? count - 1 : at > index ? at - 1 : at;
                Move(target, index, to);
            }
            else MoveTo(zone.Value, index, field, target, at);
            e.Handled = true;
            Changed();
        }

        void Move(PivotZone z, int from, int to)
        {
            static void M<T>(List<T> l, int a, int b)
            {
                if (a < 0 || a >= l.Count) return;
                b = Math.Clamp(b, 0, l.Count - 1);
                var x = l[a]; l.RemoveAt(a); l.Insert(b, x);
            }
            switch (z)
            {
                case PivotZone.Filters: M(_spec.Filters, from, to); break;
                case PivotZone.Columns: M(_spec.Columns, from, to); break;
                case PivotZone.Rows: M(_spec.Rows, from, to); break;
                default: M(_spec.Values, from, to); break;
            }
        }

        void RemoveAt(PivotZone z, int index, string field)
        {
            switch (z)
            {
                case PivotZone.Filters: if (index >= 0 && index < _spec.Filters.Count) _spec.Filters.RemoveAt(index); break;
                case PivotZone.Columns: if (index >= 0 && index < _spec.Columns.Count) _spec.Columns.RemoveAt(index); break;
                case PivotZone.Rows: if (index >= 0 && index < _spec.Rows.Count) _spec.Rows.RemoveAt(index); break;
                default: if (index >= 0 && index < _spec.Values.Count) _spec.Values.RemoveAt(index); break;
            }
        }

        void MoveTo(PivotZone from, int index, string field, PivotZone to, int at)
        {
            RemoveAt(from, index, field);
            AddTo(to, field, at);
        }

        /// <summary>Adds a field to an area. Row, column and filter fields can only be in one of the three.</summary>
        void AddTo(PivotZone z, string field, int at)
        {
            static void Ins<T>(List<T> l, T x, int i) { if (i < 0 || i > l.Count) l.Add(x); else l.Insert(i, x); }
            if (z == PivotZone.Values)
            {
                var fn = _defaultFunc(field);
                if (fn != PivotFunc.Sum) fn = PivotFunc.Count;
                Ins(_spec.Values, new PivotValueField { Source = field, Func = fn, Name = _spec.DefaultValueName(fn, field) }, at);
                return;
            }
            _spec.Filters.RemoveAll(f => PivotSpec.Same(f.Source, field));
            _spec.Columns.RemoveAll(c => PivotSpec.Same(c, field));
            _spec.Rows.RemoveAll(r => PivotSpec.Same(r, field));
            switch (z)
            {
                case PivotZone.Filters: Ins(_spec.Filters, new PivotFilterField { Source = field }, at); break;
                case PivotZone.Columns: Ins(_spec.Columns, field, at); break;
                default: Ins(_spec.Rows, field, at); break;
            }
        }

        /// <summary>Applies a changed value field (from Value Field Settings) or filter selection.</summary>
        public void ReplaceValue(PivotValueField old, PivotValueField now)
        {
            int i = _spec.Values.FindIndex(v => PivotSpec.Same(v.Name, old.Name));
            if (i < 0) return;
            _spec.Values[i] = now;
            Changed();
        }

        /// <summary>Row/column field filter: the unchecked items (null or empty shows them all).</summary>
        public void SetHidden(string field, List<string> hidden)
        {
            if (hidden == null || hidden.Count == 0) _spec.Hidden.Remove(field); else _spec.Hidden[field] = hidden;
            Changed();
        }

        public void SetFilter(string field, List<string> selected)
        {
            var f = _spec.Filters.FirstOrDefault(x => PivotSpec.Same(x.Source, field));
            if (f == null) return;
            f.Selected = selected;
            Changed();
        }

        void Changed()
        {
            Rebuild();
            if (_defer.IsChecked == true) { _pendingUpdate = true; _update.IsEnabled = true; return; }
            SpecChanged?.Invoke(_spec.Clone());
        }
    }
}
