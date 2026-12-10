using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ValcoSpreadsheets.Model;

namespace ValcoSpreadsheets
{
    static class RefRow
    {
        public static StackPanel Make(string label, TextBox box, double labelWidth = 110) =>
            VDialog.Row(new TextBlock { Text = label, Width = labelWidth, VerticalAlignment = VerticalAlignment.Center }, box);
    }

    /// <summary>Goal Seek: set cell, to value, by changing cell.</summary>
    public class GoalSeekDialog : VDialog
    {
        public string SetCell, ToValue, ChangingCell;

        public GoalSeekDialog(Window owner, string setCell, string changing) : base(owner, "Goal Seek", 300)
        {
            var sp = new StackPanel();
            var set = Box(setCell, 150); var to = Box("", 150); var by = Box(changing, 150);
            sp.Children.Add(RefRow.Make("Set cell:", set));
            sp.Children.Add(RefRow.Make("To value:", to));
            sp.Children.Add(RefRow.Make("By changing cell:", by));
            Build(sp, () =>
            {
                SetCell = set.Text.Trim(); ToValue = to.Text.Trim(); ChangingCell = by.Text.Trim();
                return true;
            });
            Loaded += (s, e) => { set.Focus(); set.SelectAll(); };
        }
    }

    /// <summary>The result of a Goal Seek, with OK to keep it and Cancel to put the old value back.</summary>
    public class GoalSeekStatusDialog : VDialog
    {
        public GoalSeekStatusDialog(Window owner, string setCell, bool found, string target, string current) : base(owner, "Goal Seek Status", 320)
        {
            var sp = new StackPanel();
            sp.Children.Add(Label("Goal Seeking with Cell " + setCell));
            sp.Children.Add(Label(found ? "found a solution." : "may not have found a solution."));
            var g = new System.Windows.Controls.Grid { Margin = new Thickness(0, 8, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition());
            void Put(string t, int r, int c) { var tb = new TextBlock { Text = t, Margin = new Thickness(0, 2, 0, 2) }; System.Windows.Controls.Grid.SetRow(tb, r); System.Windows.Controls.Grid.SetColumn(tb, c); g.Children.Add(tb); }
            Put("Target value:", 0, 0); Put(target, 0, 1);
            Put("Current value:", 1, 0); Put(current, 1, 1);
            sp.Children.Add(g);
            Build(sp, null);
        }
    }

    /// <summary>Data Table: row and column input cells.</summary>
    public class DataTableDialog : VDialog
    {
        public string RowInput, ColInput;

        public DataTableDialog(Window owner) : base(owner, "Data Table", 300)
        {
            var sp = new StackPanel();
            var row = Box("", 150); var col = Box("", 150);
            sp.Children.Add(RefRow.Make("Row input cell:", row));
            sp.Children.Add(RefRow.Make("Column input cell:", col));
            Build(sp, () => { RowInput = row.Text.Trim(); ColInput = col.Text.Trim(); return RowInput.Length > 0 || ColInput.Length > 0; });
            Loaded += (s, e) => row.Focus();
        }
    }

    /// <summary>Add Scenario / Edit Scenario: name, changing cells, comment, protection.</summary>
    public class ScenarioDialog : VDialog
    {
        public string ScenarioName, Cells, Comment;
        public bool Locked, Hidden;

        public ScenarioDialog(Window owner, string title, string name, string cells, string comment, bool locked, bool hidden, Func<string, bool> nameTaken) : base(owner, title, 380)
        {
            var sp = new StackPanel();
            sp.Children.Add(Label("Scenario name:"));
            var nm = Box(name); sp.Children.Add(nm);
            sp.Children.Add(Label("Changing cells:"));
            var cl = Box(cells); sp.Children.Add(cl);
            sp.Children.Add(new TextBlock { Text = "Ctrl+click cells to select non-adjacent changing cells.", Foreground = Brushes.DimGray, FontSize = 11, Margin = new Thickness(0, -3, 0, 6) });
            sp.Children.Add(Label("Comment:"));
            var cm = new TextBox { Text = comment ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 60, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 6) };
            sp.Children.Add(cm);
            var lk = Chk("Prevent changes", locked); var hd = Chk("Hide", hidden);
            var g = new StackPanel(); g.Children.Add(lk); g.Children.Add(hd);
            sp.Children.Add(Group("Protection", g));
            Build(sp, () =>
            {
                ScenarioName = nm.Text.Trim(); Cells = cl.Text.Trim(); Comment = cm.Text; Locked = lk.IsChecked == true; Hidden = hd.IsChecked == true;
                if (ScenarioName.Length == 0) { VistaDialog.Show(this, "Enter a name for the scenario.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning); return false; }
                if (nameTaken(ScenarioName)) { VistaDialog.Show(this, "Scenario name already exists. Type a different name for the scenario.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning); return false; }
                var cellList = WhatIf.Cells(Cells);
                if (cellList == null || cellList.Count == 0) { VistaDialog.Show(this, "Reference must be to cells on the active sheet (no more than 32).", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning); return false; }
                if (cellList.Count > 32) { VistaDialog.Show(this, "Too many changing cells. A scenario can have up to 32.", "Valco Spreadsheets", MessageBoxButton.OK, DlgIcon.Warning); return false; }
                return true;
            });
            Loaded += (s, e) => nm.Focus();
        }
    }

    /// <summary>Scenario Values: one box per changing cell.</summary>
    public class ScenarioValuesDialog : VDialog
    {
        public List<string> Values;

        public ScenarioValuesDialog(Window owner, List<string> cells, List<string> values) : base(owner, "Scenario Values", 300)
        {
            var sp = new StackPanel();
            sp.Children.Add(Label("Enter values for each of the changing cells."));
            var boxes = new List<TextBox>();
            var list = new StackPanel();
            for (int i = 0; i < cells.Count; i++)
            {
                var b = Box(i < values.Count ? values[i] : "", 140);
                boxes.Add(b);
                list.Children.Add(RefRow.Make((i + 1) + ":  " + cells[i], b, 120));
            }
            sp.Children.Add(new ScrollViewer { Content = list, MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Build(sp, () => { Values = boxes.Select(b => b.Text.Trim()).ToList(); return true; });
            Loaded += (s, e) => { if (boxes.Count > 0) { boxes[0].Focus(); boxes[0].SelectAll(); } };
        }
    }

    /// <summary>Scenario Summary: which cells to report.</summary>
    public class ScenarioSummaryDialog : VDialog
    {
        public string ResultCells;

        public ScenarioSummaryDialog(Window owner, string cells) : base(owner, "Scenario Summary", 300)
        {
            var sp = new StackPanel();
            var g = new StackPanel(); g.Children.Add(Radio("Scenario summary", "t", true));
            sp.Children.Add(Group("Report type", g));
            sp.Children.Add(Label("Result cells:"));
            var rc = Box(cells); sp.Children.Add(rc);
            Build(sp, () => { ResultCells = rc.Text.Trim(); return true; });
            Loaded += (s, e) => { rc.Focus(); rc.SelectAll(); };
        }
    }

    /// <summary>Scenario Manager: the sheet's scenarios, with Show, Add, Delete, Edit and Summary.</summary>
    public class ScenarioManagerDialog : VistaWindow
    {
        readonly ListBox _list = new ListBox { Height = 150, Width = 220 };
        readonly TextBlock _cells = new TextBlock { TextWrapping = TextWrapping.Wrap };
        readonly TextBlock _comment = new TextBlock { TextWrapping = TextWrapping.Wrap };
        readonly Func<List<ScenarioDef>> _items;
        public event Action Add;
        public event Action<ScenarioDef> Delete, Edit, ShowScenario;
        public event Action Summary;

        public ScenarioManagerDialog(Window owner, Func<List<ScenarioDef>> items)
        {
            _items = items;
            Title = "Scenario Manager";
            Owner = owner; ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize;
            Width = 400; SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var sp = new StackPanel();
            sp.Children.Add(VDialog.Label("Scenarios:"));
            var buttons = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
            Button B(string text, Action a)
            {
                var b = UI.Btn(text, (s, e) => a());
                b.Margin = new Thickness(0, 0, 0, 6); b.MinWidth = 90;
                buttons.Children.Add(b);
                return b;
            }
            B("Add...", () => Add?.Invoke());
            var del = B("Delete", () => { if (Selected is ScenarioDef s) Delete?.Invoke(s); });
            var edit = B("Edit...", () => { if (Selected is ScenarioDef s) Edit?.Invoke(s); });
            B("Summary...", () => Summary?.Invoke());
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(_list); row.Children.Add(buttons);
            sp.Children.Add(row);
            var info = new System.Windows.Controls.Grid { Margin = new Thickness(0, 10, 0, 0) };
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            info.ColumnDefinitions.Add(new ColumnDefinition());
            info.RowDefinitions.Add(new RowDefinition()); info.RowDefinitions.Add(new RowDefinition());
            void Put(UIElement el, int r, int c) { System.Windows.Controls.Grid.SetRow(el, r); System.Windows.Controls.Grid.SetColumn(el, c); info.Children.Add(el); }
            Put(new TextBlock { Text = "Changing cells:" }, 0, 0); Put(_cells, 0, 1);
            Put(new TextBlock { Text = "Comment:", Margin = new Thickness(0, 4, 0, 0) }, 1, 0); _comment.Margin = new Thickness(0, 4, 0, 0); Put(_comment, 1, 1);
            sp.Children.Add(info);
            var show = UI.Btn("Show", (s, e) => { if (Selected is ScenarioDef sd) ShowScenario?.Invoke(sd); }, true);
            Content = UI.DialogLayout(sp, UI.Strip(show, UI.Btn("Close", (s, e) => Close(), false, true)));
            _list.SelectionChanged += (s, e) =>
            {
                var sd = Selected;
                _cells.Text = sd == null ? "" : string.Join(",", sd.Inputs.Select(i => i.Cell));
                _comment.Text = sd?.Comment ?? "";
                del.IsEnabled = edit.IsEnabled = show.IsEnabled = sd != null;
            };
            _list.MouseDoubleClick += (s, e) => { if (Selected is ScenarioDef sd) ShowScenario?.Invoke(sd); };
            Reload();
        }

        ScenarioDef Selected => _list.SelectedItem is ListBoxItem li ? li.Tag as ScenarioDef : null;

        public void Reload(string select = null)
        {
            var items = _items();
            _list.Items.Clear();
            foreach (var s in items) _list.Items.Add(new ListBoxItem { Content = s.Name, Tag = s });
            if (items.Count == 0) _cells.Text = "No Scenarios defined. Choose Add to add scenarios.";
            int i = select == null ? 0 : items.FindIndex(s => s.Name == select);
            if (_list.Items.Count > 0) _list.SelectedIndex = Math.Max(0, i);
            else { _comment.Text = ""; }
        }
    }
}
