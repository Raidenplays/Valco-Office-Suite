using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ClosedXML.Excel;
using ValcoSpreadsheets.Grid;
using ValcoSpreadsheets.Model;

namespace ValcoSpreadsheets
{
    public enum SheetViewMode { Normal, PageLayout, PageBreakPreview }

    /// <summary>View > Workbook Views: Normal, Page Layout and Page Break Preview (also the buttons on the status bar).</summary>
    public partial class MainWindow
    {
        SheetViewMode _viewMode = SheetViewMode.Normal;
        PageLayoutPanel _pageLayout;
        bool _pageBreakHooked;
        double _normalZoom = 1;

        internal SheetViewMode ViewMode => _viewMode;

        void SetViewMode(SheetViewMode mode)
        {
            if (G.IsEditing) CommitEdit(0, 0);
            if (mode == _viewMode) { SyncViewButtons(); return; }
            var old = _viewMode;
            _viewMode = mode;
            if (old == SheetViewMode.Normal) _normalZoom = G.Zoom;

            // Page Break Preview lives in the grid
            G.PageBreakPreview = mode == SheetViewMode.PageBreakPreview;
            if (!_pageBreakHooked) { G.PageBreakMoved += MovePageBreak; _pageBreakHooked = true; }
            if (mode == SheetViewMode.PageBreakPreview)
            {
                RefreshPageBreaks();
                if (old == SheetViewMode.Normal && Math.Abs(G.Zoom - 1) < 0.01) SetZoom(0.6);   // Excel opens it at 60%
            }
            else if (old == SheetViewMode.PageBreakPreview && mode == SheetViewMode.Normal) SetZoom(_normalZoom);

            // Page Layout is its own panel over the grid
            if (mode == SheetViewMode.PageLayout)
            {
                if (_pageLayout == null)
                {
                    _pageLayout = new PageLayoutPanel(this);
                    var parent = (Panel)Sheet.Parent;
                    parent.Children.Insert(parent.Children.IndexOf(Sheet) + 1, _pageLayout);
                }
                _pageLayout.Visibility = Visibility.Visible;
                Sheet.Visibility = Visibility.Collapsed;
                _pageLayout.Rebuild();
                _pageLayout.Focus();
            }
            else
            {
                if (_pageLayout != null) _pageLayout.Visibility = Visibility.Collapsed;
                Sheet.Visibility = Visibility.Visible;
                G.Focus();
            }
            G.Redraw();
            SyncViewButtons();
        }

        /// <summary>After a change or a sheet switch: the page breaks and the Page Layout pages follow.</summary>
        void RefreshViewMode()
        {
            if (_viewMode == SheetViewMode.PageBreakPreview) RefreshPageBreaks();
            else if (_viewMode == SheetViewMode.PageLayout) _pageLayout?.QueueRebuild();
        }

        void RefreshPageBreaks()
        {
            try
            {
                G.Pages = SheetPrinter.Paginate(WS, G.Layout, PrintSetup.For(WS));
                G.ManualRowBreaks = new HashSet<int>(WS.PageSetup.RowBreaks);
                G.ManualColBreaks = new HashSet<int>(WS.PageSetup.ColumnBreaks);
            }
            catch { G.Pages = null; }
        }

        /// <summary>A page break dragged in Page Break Preview becomes a manual break at its new place (dragged off the print area, it goes).</summary>
        void MovePageBreak(bool row, int from, int to)
        {
            var area = G.Pages?.Area ?? new CellRect(1, 1, 1, 1);
            Change("Move Page Break", () =>
            {
                var p = WS.PageSetup;
                var list = row ? p.RowBreaks : p.ColumnBreaks;
                list.Remove(from);
                int lo = row ? area.R1 : area.C1, hi = row ? area.R2 : area.C2;
                if (to >= lo && to < hi && !list.Contains(to))
                {
                    if (row) p.AddHorizontalPageBreak(to); else p.AddVerticalPageBreak(to);
                }
            }, structure: true);
        }

        void SyncViewButtons()
        {
            if (CkRuler != null) CkRuler.IsEnabled = _viewMode == SheetViewMode.PageLayout;
            if (ViewButtons == null) return;
            for (int i = 0; i < ViewButtons.Children.Count; i++)
                if (ViewButtons.Children[i] is ToggleButton b) b.IsChecked = i == (int)_viewMode;
        }

        // ---- Page Layout view: callbacks from the panel
        internal Book PageBook => _book;
        internal IXLWorksheet PageSheet => WS;
        internal SheetLayout PageLayoutMetrics => G.Layout;
        internal double PageZoom => G.Zoom;
        internal (int Row, int Col) PageActive => (G.View.ActiveRow, G.View.ActiveCol);

        internal void PageSelect(int row, int col, bool extend)
        {
            G.Select(row, col, extend);
            QueueSync();
        }

        internal void PageCommit(int row, int col, string text)
        {
            G.Select(row, col);
            CommitText(text, false);
        }

        internal string PageEditText(int row, int col)
        {
            var c = WS.Cell(row, col);
            return c.HasFormula ? "=" + c.FormulaA1 : c.GetFormattedString();
        }

        /// <summary>Header/footer typed on the page: part 0 left, 1 center, 2 right.</summary>
        /// <summary>Called when a margin is dragged on a Page Layout ruler. side: 0 top, 1 bottom, 2 left, 3 right; inches.</summary>
        internal void PageSetMargin(int side, double inches)
        {
            inches = Math.Round(Math.Max(0, inches) * 100) / 100;
            PageChange(p =>
            {
                switch (side)
                {
                    case 0: p.Margins.Top = inches; break;
                    case 1: p.Margins.Bottom = inches; break;
                    case 2: p.Margins.Left = inches; break;
                    default: p.Margins.Right = inches; break;
                }
            });
        }

        internal void PageSetHeaderFooter(bool header, int part, string text)
        {
            Change(header ? "Header" : "Footer", () =>
            {
                var hf = header ? WS.PageSetup.Header : WS.PageSetup.Footer;
                var item = part == 0 ? hf.Left : part == 1 ? hf.Center : hf.Right;
                item.Clear();
                if (!string.IsNullOrEmpty(text)) item.AddText(text, XLHFOccurrence.AllPages);
            }, structure: true);
        }
    }

    /// <summary>
    /// Excel 2007's Page Layout view: the sheet as printed pages, with the header and footer areas on each page.
    /// Click a cell to select it, type or double-click to edit it; click a header or footer area to type in it.
    /// </summary>
    public class PageLayoutPanel : ScrollViewer
    {
        readonly MainWindow _w;
        readonly StackPanel _pages = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(20) };
        readonly List<(PageMap Map, Canvas Overlay)> _maps = new();
        PageGrid _grid;
        PrintSetup _setup;
        TextBox _editor;
        bool _queued;

        public PageLayoutPanel(MainWindow w)
        {
            _w = w;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Focusable = true;
            SetResourceReference(BackgroundProperty, "Rb.Workspace");
            Content = _pages;
            PreviewKeyDown += OnKey;
            IsVisibleChanged += (s, e) => { if (IsVisible) Dispatcher.BeginInvoke(new Action(RenderVisible), System.Windows.Threading.DispatcherPriority.Loaded); };
            SizeChanged += (s, e) => RenderVisible();
            TextInput += (s, e) =>
            {
                if (_editor != null || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
                var (r, c) = _w.PageActive;
                BeginEdit(r, c, e.Text);
                e.Handled = true;
            };
        }

        public void QueueRebuild()
        {
            if (_queued) return;
            _queued = true;
            Dispatcher.BeginInvoke(new Action(() => { _queued = false; if (IsVisible) Rebuild(); }), System.Windows.Threading.DispatcherPriority.Background);
        }

        public void Rebuild()
        {
            EndEdit(false);
            _pages.Children.Clear();
            _maps.Clear();
            var ws = _w.PageSheet;
            var layout = _w.PageLayoutMetrics;
            _setup = PrintSetup.For(ws);
            _setup.Selection = null;
            try { _grid = SheetPrinter.Paginate(ws, layout, _setup); }
            catch { return; }
            double zoom = _w.PageZoom;
            int count = _grid.Pages.Count;
            _images.Clear();
            _tops.Clear();
            double y = 20;   // the StackPanel's top margin
            for (int i = 0; i < count; i++)
            {
                var map = _grid.Maps[i];
                // pages are drawn when they scroll into view (RenderVisible), so any number of pages opens quickly
                var img = new Image { Width = _setup.PageW, Height = _setup.PageH, Stretch = Stretch.Fill };
                _images.Add(img);
                _tops.Add(y);
                y += _setup.PageH * zoom + 2 + 18 + (Settings.Current.ShowRuler ? PageRuler.Thick + 2 : 0);
                var overlay = new Canvas { Width = _setup.PageW, Height = _setup.PageH, Background = Brushes.Transparent };
                var page = new System.Windows.Controls.Grid { Width = _setup.PageW, Height = _setup.PageH, Margin = new Thickness(0, 0, 0, 18), LayoutTransform = new ScaleTransform(zoom, zoom) };
                page.Children.Add(img);
                page.Children.Add(overlay);
                var frame = new Border { Child = page, BorderBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x9A, 0xB2)), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18) };
                frame.Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 2, Opacity = 0.35, BlurRadius = 4 };
                page.Margin = new Thickness(0);
                if (Settings.Current.ShowRuler)
                {
                    frame.Margin = new Thickness(0);
                    var holder = new System.Windows.Controls.Grid { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18) };
                    holder.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    holder.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    holder.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    holder.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var top = new PageRuler(_w, _setup, true, zoom) { Margin = new Thickness(1, 0, 1, 2) };
                    var side = new PageRuler(_w, _setup, false, zoom) { Margin = new Thickness(0, 1, 2, 1) };
                    System.Windows.Controls.Grid.SetColumn(top, 1);
                    System.Windows.Controls.Grid.SetRow(side, 1);
                    System.Windows.Controls.Grid.SetRow(frame, 1); System.Windows.Controls.Grid.SetColumn(frame, 1);
                    holder.Children.Add(top); holder.Children.Add(side); holder.Children.Add(frame);
                    _pages.Children.Add(holder);
                }
                else _pages.Children.Add(frame);
                AddHeaderFooterZones(overlay, i);
                var idx = i;
                overlay.MouseLeftButtonDown += (s, e) => PageClick(idx, e);
                _maps.Add((map, overlay));
            }
            ShowSelection();
            Dispatcher.BeginInvoke(new Action(RenderVisible), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        readonly List<Image> _images = new();
        readonly List<double> _tops = new();   // each page's top in the scrolled content

        protected override void OnScrollChanged(ScrollChangedEventArgs e)
        {
            base.OnScrollChanged(e);
            RenderVisible();
        }

        /// <summary>Draws the pages within a screen of the viewport that are not drawn yet.</summary>
        public void RenderVisible()
        {
            if (_grid == null || _images.Count == 0 || !IsVisible) return;
            var ws = _w.PageSheet;
            var layout = _w.PageLayoutMetrics;
            // positions are worked out from the page sizes, so this works before layout too
            double h = ViewportHeight > 0 ? ViewportHeight : ActualHeight > 0 ? ActualHeight : 1000;
            double top = VerticalOffset - h, bottom = VerticalOffset + 2 * h, ph = _setup.PageH * _w.PageZoom;
            for (int i = 0; i < _images.Count; i++)
            {
                var img = _images[i];
                if (img.Source != null) continue;
                if (_tops[i] + ph < top) continue;
                if (_tops[i] > bottom) break;
                try
                {
                    var drawing = SheetPrinter.DrawSinglePage(_w.PageBook, ws, layout, _setup, _grid, i);
                    drawing.Freeze();
                    img.Source = new DrawingImage(drawing);
                }
                catch { }
            }
        }

        /// <summary>For the self-test: how many pages exist and how many are drawn.</summary>
        internal (int Pages, int Drawn) PageCounts => (_images.Count, _images.Count(i => i.Source != null));

        static readonly string[] Parts = { "Left", "Center", "Right" };

        void AddHeaderFooterZones(Canvas overlay, int page)
        {
            double w = _setup.PageW, left = _setup.Left * 96, right = _setup.Right * 96;
            double zw = (w - left - right) / 3;
            foreach (bool header in new[] { true, false })
            {
                double top = header ? _setup.HeaderMargin * 96 : _setup.PageH - _setup.Bottom * 96 + 4;
                double h = header ? Math.Max(18, _setup.Top * 96 - _setup.HeaderMargin * 96 - 4) : Math.Max(18, _setup.Bottom * 96 - _setup.FooterMargin * 96 - 4);
                for (int part = 0; part < 3; part++)
                {
                    string cur = header ? new[] { _setup.HeaderL, _setup.HeaderC, _setup.HeaderR }[part] : new[] { _setup.FooterL, _setup.FooterC, _setup.FooterR }[part];
                    var zone = new Border { Width = zw, Height = h, Background = Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Cursor = Cursors.IBeam };
                    var hint = new TextBlock
                    {
                        Text = part == 1 && string.IsNullOrEmpty(cur) && page == 0 ? (header ? "Click to add header" : "Click to add footer") : "",
                        Foreground = Brushes.Gray, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed
                    };
                    zone.Child = hint;
                    zone.MouseEnter += (s, e) => { zone.BorderBrush = new SolidColorBrush(Color.FromRgb(0x9E, 0xB6, 0xCE)); zone.Background = new SolidColorBrush(Color.FromArgb(0x30, 0xDC, 0xE6, 0xF2)); hint.Visibility = Visibility.Visible; };
                    zone.MouseLeave += (s, e) => { zone.BorderBrush = Brushes.Transparent; zone.Background = Brushes.Transparent; hint.Visibility = Visibility.Collapsed; };
                    if (part == 1 && string.IsNullOrEmpty(cur) && page == 0) hint.Visibility = Visibility.Visible;
                    int p = part; bool hd = header;
                    zone.MouseLeftButtonDown += (s, e) =>
                    {
                        e.Handled = true;
                        EndEdit(true);
                        var tb = NewEditor(overlay, new Rect(left + p * zw, top, zw, h), cur);
                        tb.TextAlignment = p == 0 ? TextAlignment.Left : p == 1 ? TextAlignment.Center : TextAlignment.Right;
                        tb.Tag = (Action<string>)(t => _w.PageSetHeaderFooter(hd, p, t));
                    };
                    Canvas.SetLeft(zone, left + part * zw); Canvas.SetTop(zone, top);
                    overlay.Children.Add(zone);
                }
            }
        }

        void PageClick(int page, MouseButtonEventArgs e)
        {
            var overlay = _maps[page].Overlay;
            var p = e.GetPosition(overlay);
            var cell = _maps[page].Map.CellAt(p, _w.PageLayoutMetrics);
            if (cell == null) return;
            EndEdit(true);
            Focus();
            if (e.ClickCount == 2) { BeginEdit(cell.Value.Row, cell.Value.Col, null); e.Handled = true; return; }
            _w.PageSelect(cell.Value.Row, cell.Value.Col, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            ShowSelection();
            e.Handled = true;
        }

        /// <summary>Draws the active cell's outline on the page(s) that show it.</summary>
        void ShowSelection()
        {
            var (r, c) = _w.PageActive;
            foreach (var (map, overlay) in _maps)
            {
                foreach (var old in overlay.Children.OfType<System.Windows.Shapes.Rectangle>().Where(x => (string)x.Tag == "sel").ToList()) overlay.Children.Remove(old);
                var box = map.BoxOf(r, c, _w.PageLayoutMetrics);
                if (box == null) continue;
                var rect = new System.Windows.Shapes.Rectangle { Width = box.Value.Width + 2, Height = box.Value.Height + 2, Stroke = Brushes.Black, StrokeThickness = 2, Tag = "sel", IsHitTestVisible = false };
                Canvas.SetLeft(rect, box.Value.X - 1); Canvas.SetTop(rect, box.Value.Y - 1);
                overlay.Children.Add(rect);
            }
        }

        void BeginEdit(int row, int col, string typed)
        {
            foreach (var (map, overlay) in _maps)
            {
                var box = map.BoxOf(row, col, _w.PageLayoutMetrics);
                if (box == null) continue;
                _w.PageSelect(row, col, false);
                var tb = NewEditor(overlay, new Rect(box.Value.X, box.Value.Y, Math.Max(box.Value.Width, 60), box.Value.Height), typed ?? _w.PageEditText(row, col));
                tb.Tag = (Action<string>)(t => _w.PageCommit(row, col, t));
                if (typed != null) tb.CaretIndex = tb.Text.Length;
                return;
            }
        }

        TextBox NewEditor(Canvas overlay, Rect at, string text)
        {
            var tb = new TextBox { Text = text ?? "", Width = at.Width, MinHeight = Math.Max(at.Height, 16), BorderThickness = new Thickness(1), BorderBrush = Brushes.Black, Padding = new Thickness(1, 0, 1, 0), FontFamily = new FontFamily("Calibri"), FontSize = 14.67 };
            Canvas.SetLeft(tb, at.X); Canvas.SetTop(tb, at.Y);
            overlay.Children.Add(tb);
            _editor = tb;
            tb.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; var (r, c) = _w.PageActive; EndEdit(true); _w.PageSelect(r + 1, c, false); ShowSelection(); Focus(); }
                else if (e.Key == Key.Escape) { e.Handled = true; EndEdit(false); Focus(); }
            };
            tb.LostKeyboardFocus += (s, e) => { if (_editor == tb) EndEdit(true); };
            tb.Loaded += (s, e) => { tb.Focus(); if (tb.CaretIndex == 0) tb.SelectAll(); };
            return tb;
        }

        void EndEdit(bool commit)
        {
            var tb = _editor;
            if (tb == null) return;
            _editor = null;
            (tb.Parent as Canvas)?.Children.Remove(tb);
            if (commit && tb.Tag is Action<string> done) done(tb.Text);
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (_editor != null) return;
            var (r, c) = _w.PageActive;
            int dr = 0, dc = 0;
            switch (e.Key)
            {
                case Key.Up: dr = -1; break;
                case Key.Down: case Key.Enter: dr = 1; break;
                case Key.Left: dc = -1; break;
                case Key.Right: case Key.Tab: dc = 1; break;
                case Key.F2: BeginEdit(r, c, null); e.Handled = true; return;
                case Key.Delete: _w.PageCommit(r, c, ""); e.Handled = true; return;
                default: return;
            }
            _w.PageSelect(Math.Max(1, r + dr), Math.Max(1, c + dc), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && e.Key != Key.Enter && e.Key != Key.Tab);
            ShowSelection();
            e.Handled = true;
        }
    }

    /// <summary>
    /// The inch ruler above (horizontal) or beside (vertical) each page in Page Layout view. The margins are shaded;
    /// drag a margin edge to change it, like Excel 2007.
    /// </summary>
    public class PageRuler : FrameworkElement
    {
        public const double Thick = 18;
        readonly MainWindow _w;
        readonly PrintSetup _s;
        readonly bool _horz;
        readonly double _zoom;
        int _drag = -1;          // margin side being dragged
        double _dragAt;          // its position in page pixels while dragging

        public PageRuler(MainWindow w, PrintSetup s, bool horizontal, double zoom)
        {
            _w = w; _s = s; _horz = horizontal; _zoom = zoom;
            if (horizontal) { Width = s.PageW * zoom; Height = Thick; }
            else { Width = Thick; Height = s.PageH * zoom; }
            ToolTip = horizontal ? "Drag the edge of the shaded area to change the left or right margin." : "Drag the edge of the shaded area to change the top or bottom margin.";
        }

        double Length => _horz ? _s.PageW : _s.PageH;
        double Near => (_horz ? _s.Left : _s.Top) * 96;
        double Far => Length - (_horz ? _s.Right : _s.Bottom) * 96;
        int NearSide => _horz ? 2 : 0;
        int FarSide => _horz ? 3 : 1;

        protected override void OnRender(DrawingContext dc)
        {
            double len = Length * _zoom;
            double near = (_drag == NearSide ? _dragAt : Near) * _zoom, far = (_drag == FarSide ? _dragAt : Far) * _zoom;
            Rect R(double a, double b) => _horz ? new Rect(a, 0, Math.Max(0, b - a), Thick) : new Rect(0, a, Thick, Math.Max(0, b - a));
            var margin = new SolidColorBrush(Color.FromRgb(0xC5, 0xD3, 0xE6));
            var body = Brushes.White;
            var line = new Pen(new SolidColorBrush(Color.FromRgb(0x8A, 0x9A, 0xB2)), 1);
            dc.DrawRectangle(margin, null, R(0, near));
            dc.DrawRectangle(body, null, R(near, far));
            dc.DrawRectangle(margin, null, R(far, len));
            dc.DrawRectangle(null, line, R(0, len));
            // ticks from the left/top margin, like Excel: numbers at each inch, ticks at 1/8"
            var tick = new Pen(new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50)), 1);
            var face = new Typeface("Segoe UI");
            double step = 96 / 8.0 * _zoom;
            for (int sign = -1; sign <= 1; sign += 2)
            {
                for (int i = sign > 0 ? 1 : 1; ; i++)
                {
                    double pos = near + sign * i * step;
                    if (pos < 0 || pos > len) break;
                    double size = i % 8 == 0 ? 0 : i % 4 == 0 ? 6 : i % 2 == 0 ? 4 : 2;
                    if (size == 0)
                    {
                        var ft = new FormattedText((i / 8).ToString(), System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 9, Brushes.Black, 1.0);
                        if (_horz) dc.DrawText(ft, new Point(pos - ft.Width / 2, (Thick - ft.Height) / 2));
                        else dc.DrawText(ft, new Point((Thick - ft.Width) / 2, pos - ft.Height / 2));
                        continue;
                    }
                    if (_horz) dc.DrawLine(tick, new Point(pos + 0.5, Thick / 2 - size / 2), new Point(pos + 0.5, Thick / 2 + size / 2));
                    else dc.DrawLine(tick, new Point(Thick / 2 - size / 2, pos + 0.5), new Point(Thick / 2 + size / 2, pos + 0.5));
                }
            }
            if (_drag >= 0)
            {
                var guide = new Pen(Brushes.Black, 1) { DashStyle = DashStyles.Dash };
                double at = _dragAt * _zoom;
                if (_horz) dc.DrawLine(guide, new Point(at, 0), new Point(at, Thick)); else dc.DrawLine(guide, new Point(0, at), new Point(Thick, at));
            }
        }

        double Pos(MouseEventArgs e) { var p = e.GetPosition(this); return (_horz ? p.X : p.Y) / _zoom; }

        int SideAt(double pos)
        {
            double tol = 4 / _zoom;
            if (Math.Abs(pos - Near) <= tol) return NearSide;
            if (Math.Abs(pos - Far) <= tol) return FarSide;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            double pos = Pos(e);
            if (_drag >= 0)
            {
                double min = _drag == NearSide ? 0 : Near + 24, max = _drag == NearSide ? Far - 24 : Length;
                _dragAt = Math.Clamp(pos, min, max);
                InvalidateVisual();
                return;
            }
            Cursor = SideAt(pos) >= 0 ? (_horz ? Cursors.SizeWE : Cursors.SizeNS) : null;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            double pos = Pos(e);
            int side = SideAt(pos);
            if (side < 0) return;
            _drag = side; _dragAt = side == NearSide ? Near : Far;
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_drag < 0) return;
            int side = _drag; _drag = -1;
            ReleaseMouseCapture();
            double inches = side == NearSide ? _dragAt / 96 : (Length - _dragAt) / 96;
            InvalidateVisual();
            _w.PageSetMargin(side, inches);
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (_drag >= 0) { _drag = -1; InvalidateVisual(); }
        }
    }
}
