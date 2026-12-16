using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace DungeonMapper.Views;

// the older fixed frames (the shared dialog frame of pawn management and the
// other dialogs, door presets, the maps panel) float like the addon panels
// (user, Dec 16): moved by the title, folded to the title (▾), resized from
// the bottom right corner. each open puts the frame back where it starts
// (dialogs centered, maps bottom left), unfolded, at its own size; inside the
// map area. their contents are unchanged
public partial class MainWindow
{
    private sealed class FloatState
    {
        public required Border Header;
        public required Func<Rect, Size, Point> Start; // where it opens: the area and the frame's size
        public double DefaultW, DefaultH;
        public double MinW = FloatMinW; // the least width a resize leaves
        public bool Folded;
        public double KeptH = double.NaN;
        public Point? From;
        public Thickness FromMargin;
        public Size FromSize;
        public bool Resizing;
        public Button? Fold;
        public List<(Control c, bool was)> Hidden = new();
    }

    private readonly Dictionary<Border, FloatState> _floats = new();
    private const double FloatMinW = 300, FloatMinH = 120;
    private const double PawnManageMinW = FloatMinW * 2.5, ObjectManageMinW = PawnManageMinW * 0.75;

    private Rect FloatArea(Border frame) =>
        (frame.Parent as Control)?.Parent is Control host && host.Bounds.Width > 0 ? new Rect(host.Bounds.Size) : new Rect(0, 0, 1000, 700);

    private static Point Centered(Rect area, Size s) => new(Math.Max(0, (area.Width - s.Width) / 2), Math.Max(0, (area.Height - s.Height) / 2));

    /// makes a fixed frame float. its child is a DockPanel whose first child is
    /// the header (a Border with a Grid of columns, close in the last)
    private void MakeFloating(Border frame, Func<Rect, Size, Point> start)
    {
        if (_floats.ContainsKey(frame) || frame.Child is not DockPanel dock || dock.Children.FirstOrDefault() is not Border header) return;
        var st = new FloatState { Header = header, Start = start, DefaultW = frame.Width, DefaultH = frame.Height };
        _floats[frame] = st;
        if (frame.Parent is Control scope)
        {
            scope.HorizontalAlignment = HorizontalAlignment.Left;
            scope.VerticalAlignment = VerticalAlignment.Top;
            scope.Margin = default;
        }

        // the fold button, before close
        if (header.Child is Grid g)
        {
            int last = g.ColumnDefinitions.Count - 1;
            g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            foreach (var c in g.Children.Where(c => Grid.GetColumn(c) == last).ToList()) Grid.SetColumn(c, last + 1);
            var fold = new Button { Classes = { "btn" }, Content = "▾", Margin = new Thickness(6, 0, 6, 0), Cursor = new Cursor(StandardCursorType.Arrow), Tag = "float-fold", VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(fold, "fold to the title");
            fold.Click += (_, _) => FoldFloating(frame, !st.Folded);
            Grid.SetColumn(fold, last);
            g.Children.Add(fold);
            st.Fold = fold;
        }

        // moved by the title (not its buttons, tabs or boxes)
        header.Background ??= Brushes.Transparent;
        header.Cursor = new Cursor(StandardCursorType.SizeAll);
        header.PointerPressed += (s, e) =>
        {
            if (e.Source is Visual v && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Button>(v, true) is not null) return;
            if (e.Source is Visual tv && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<TextBox>(tv, true) is not null) return;
            BeginFloat(frame, e, false);
        };
        header.PointerMoved += (_, e) => MoveFloat(frame, e);
        header.PointerReleased += (_, e) => { st.From = null; e.Pointer.Capture(null); };

        // the resize corner, over the content
        frame.Child = null;
        var host = new Panel();
        host.Children.Add(dock);
        var grip = new Border
        {
            Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Width = 14, Height = 14, Cursor = new Cursor(StandardCursorType.BottomRightCorner), Tag = "float-grip",
            Child = new TextBlock { Text = "◢", FontSize = 8, Foreground = new SolidColorBrush(Color.Parse("#70707a")), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 2, 1) },
        };
        ToolTip.SetTip(grip, "drag to resize");
        grip.PointerPressed += (_, e) => BeginFloat(frame, e, true);
        grip.PointerMoved += (_, e) => MoveFloat(frame, e);
        grip.PointerReleased += (_, e) => { st.From = null; e.Pointer.Capture(null); };
        host.Children.Add(grip);
        frame.Child = host;
    }

    /// puts a floating frame where it opens, unfolded. size: the frame's own
    /// for this open (a dialog sets it first), else its default
    private void OpenFloating(Border frame, bool keepSize = false)
    {
        if (!_floats.TryGetValue(frame, out var st)) return;
        FoldFloating(frame, false);
        if (!keepSize) { frame.Width = st.DefaultW; frame.Height = st.DefaultH; }
        var area = FloatArea(frame);
        if (double.IsNaN(frame.Width) || double.IsNaN(frame.Height)) frame.Measure(Size.Infinity);
        double w = double.IsNaN(frame.Width) ? frame.DesiredSize.Width : frame.Width;
        double h = double.IsNaN(frame.Height) ? Math.Max(frame.DesiredSize.Height, 200) : frame.Height;
        var at = st.Start(area, new Size(w, h));
        frame.Margin = new Thickness(at.X, at.Y, 0, 0);
    }

    private void FoldFloating(Border frame, bool fold)
    {
        if (!_floats.TryGetValue(frame, out var st) || st.Folded == fold) return;
        st.Folded = fold;
        if (st.Fold is { } b) { b.Content = fold ? "▸" : "▾"; ToolTip.SetTip(b, fold ? "unfold" : "fold to the title"); }
        var dock = frame.Child is Panel p ? p.Children.OfType<DockPanel>().FirstOrDefault() : null;
        if (fold)
        {
            st.KeptH = frame.Height;
            st.Hidden.Clear();
            if (dock is not null)
                foreach (var c in dock.Children.OfType<Control>().Where(c => c != st.Header)) { st.Hidden.Add((c, c.IsVisible)); c.IsVisible = false; }
            frame.Height = double.NaN;
        }
        else
        {
            foreach (var (c, was) in st.Hidden) c.IsVisible = was;
            st.Hidden.Clear();
            frame.Height = st.KeptH;
        }
        if (frame.Child is Panel host) foreach (var g in host.Children.OfType<Border>().Where(x => x.Tag as string == "float-grip")) g.IsVisible = !fold;
    }

    private void BeginFloat(Border frame, PointerPressedEventArgs e, bool resize)
    {
        if (!_floats.TryGetValue(frame, out var st) || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        st.From = e.GetPosition(this);
        st.FromMargin = frame.Margin;
        st.FromSize = frame.Bounds.Size;
        st.Resizing = resize;
        e.Pointer.Capture((IInputElement?)e.Source);
        e.Handled = true;
    }

    private void MoveFloat(Border frame, PointerEventArgs e)
    {
        if (!_floats.TryGetValue(frame, out var st) || st.From is not { } from) return;
        var d = e.GetPosition(this) - from;
        var area = FloatArea(frame);
        if (st.Resizing)
        {
            frame.Width = Math.Clamp(st.FromSize.Width + d.X, st.MinW, Math.Max(st.MinW, area.Width - frame.Margin.Left));
            frame.Height = Math.Clamp(st.FromSize.Height + d.Y, FloatMinH, Math.Max(FloatMinH, area.Height - frame.Margin.Top));
        }
        else
        {
            double x = Math.Clamp(st.FromMargin.Left + d.X, 0, Math.Max(0, area.Width - frame.Bounds.Width));
            double y = Math.Clamp(st.FromMargin.Top + d.Y, 0, Math.Max(0, area.Height - 40));
            frame.Margin = new Thickness(x, y, 0, 0);
        }
    }
}
