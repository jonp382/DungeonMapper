using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DungeonMapper.PluginSupport;

namespace DungeonMapper.Views;

// addon grid cells (kind "grid"): the text, the look the addon describes
// (CellStyle: fill, corners, shapes, borders, icons where it says, a hover
// look; user, Dec 14) and dragging cells to reorder them (on_move)
public partial class MainWindow
{
    /// "#rrggbb" or "#rrggbbaa" (the addon's order, not Avalonia's #aarrggbb)
    internal static Color? CellColor(string? s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        if (s.Length == 9 && s[0] == '#'
            && uint.TryParse(s.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
            return Color.FromArgb((byte)(v & 0xff), (byte)(v >> 24), (byte)((v >> 16) & 0xff), (byte)((v >> 8) & 0xff));
        return Color.TryParse(s, out var c) ? c : null;
    }

    /// one cell: a box with its text and two layers (under the text: corners
    /// and shapes; over it: shapes marked over, the border, icons)
    private Border BuildGridCell(PluginEntry p, UiNode grid, UiNode it, Func<bool> dragging)
    {
        var baseStyle = CellStyle.Merge(grid.CellStyle, it.CellStyle) ?? new CellStyle();
        var stack = new StackPanel { Spacing = 1, Margin = new Thickness(4, 3) };
        var title = new TextBlock { Text = it.Text, FontSize = 13, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.Classes.Add("body");
        stack.Children.Add(title);
        TextBlock? sub = null;
        if (!string.IsNullOrEmpty(it.Sub))
        {
            sub = new TextBlock { Text = it.Sub, Classes = { "muted" }, FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis };
            stack.Children.Add(sub);
        }
        var under = new CellLayer(false);
        var over = new CellLayer(true);
        var icons = new CellIcons();
        var inner = new Grid { Children = { under, stack, over, icons } };
        if (it.Icon is not null)
        {
            // the old corner icon, in the cell's color or the text's
            var ib = CellColor(it.Color ?? it.Fill) is { } icc ? new SolidColorBrush(icc) : new SolidColorBrush(Colors.White, 0.8);
            var ic = AddonIcons.Make(it.Icon, ib, 12);
            ic.HorizontalAlignment = HorizontalAlignment.Right;
            ic.VerticalAlignment = VerticalAlignment.Top;
            ic.Margin = new Thickness(4, 3);
            inner.Children.Insert(2, ic);
        }
        if (grid.CellHeight is not null) { stack.Margin = new Thickness(2, 0); stack.VerticalAlignment = VerticalAlignment.Center; title.FontSize = 11; }
        var box = new Border
        {
            Child = inner, Classes = { "row", "grid-cell" }, MinHeight = grid.CellHeight ?? 40, Padding = new Thickness(0), CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(0), BorderBrush = Brushes.Transparent, ClipToBounds = true,
        };
        if (grid.CellHeight is { } cellH) box.Height = cellH;
        bool hovered = false;
        void Apply()
        {
            var st = hovered ? CellStyle.Merge(baseStyle, baseStyle.Hover)! : baseStyle;
            // fill: the style's, else the old one. "#rrggbb" a faint tint, "#rrggbbaa" as given
            var fillText = st.Fill ?? it.Fill;
            var fill = CellColor(fillText);
            box.Background = fill is { } f
                ? (fillText!.Length == 9 ? new SolidColorBrush(f) : new SolidColorBrush(f, it.Active ? 0.4 : 0.25))
                : new SolidColorBrush(Colors.White, it.Active || hovered ? 0.12 : 0.03);
            var tc = CellColor(st.TextColor ?? it.Color);
            if (tc is { } t1) title.Foreground = new SolidColorBrush(t1); else title.ClearValue(TextBlock.ForegroundProperty);
            if (sub is not null)
            {
                if (CellColor(st.SubColor) is { } s1) sub.Foreground = new SolidColorBrush(s1); else sub.ClearValue(TextBlock.ForegroundProperty);
            }
            var align = st.TextAlign == "center" ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            title.HorizontalAlignment = align;
            title.TextAlignment = st.TextAlign == "center" ? TextAlignment.Center : TextAlignment.Left;
            if (sub is not null) { sub.HorizontalAlignment = align; sub.TextAlignment = title.TextAlignment; }
            // the border: the old look unless the style says
            var outline = CellColor(it.Outline);
            var (defColor, defWidth) = it.Active ? (Color.FromArgb(230, 255, 255, 255), outline is null ? 1.0 : 2.0)
                : outline is { } o1 ? (o1, 2.0) : fill is { } f1 && fillText!.Length != 9 ? (Color.FromArgb(153, f1.R, f1.G, f1.B), 1.0)
                : (Color.FromArgb(31, 255, 255, 255), 1.0);
            var b = it.Active ? st.SelectedBorder : st.Border;
            under.Set(st, null, 0, "solid", it.Active);
            over.Set(st, CellColor(b?.Color) ?? defColor, b?.Width ?? defWidth, b?.Dash ?? "solid", it.Active);
            icons.Set(st.Icons);
        }
        Apply();
        if (baseStyle.Hover is not null)
        {
            box.PointerEntered += (_, _) => { if (dragging()) return; hovered = true; Apply(); };
            box.PointerExited += (_, _) => { if (!hovered) return; hovered = false; Apply(); };
        }
        if (it.Dim) box.Opacity = 0.5;
        if (!string.IsNullOrWhiteSpace(it.Tip)) ToolTip.SetTip(box, it.Tip);
        if (it.Active) box.Classes.Add("picked"); // a newly picked cell is scrolled into view
        return box;
    }

    /// the drag to reorder of a grid with on_move: press a cell, drag it onto
    /// another, let go: on_move(from, to). a press without a drag is a click
    private void WireGridDrag(PluginEntry p, UiNode grid, Grid g, List<(Border box, int index, UiNode item)> cells, Action<bool> setDragging)
    {
        foreach (var (box, index, item) in cells)
        {
            Point? from = null;
            bool moved = false;
            (Border box, int index)? target = null;
            static CellLayer Over(Border b) => ((Grid)b.Child!).Children.OfType<CellLayer>().First(l => l.IsOver);
            void ClearTarget() { if (target is { } t) Over(t.box).DropTarget = false; target = null; }
            box.Cursor = new Cursor(StandardCursorType.Hand);
            box.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(box).Properties.IsLeftButtonPressed) return;
                from = e.GetPosition(g);
                moved = false;
                e.Pointer.Capture(box);
                e.Handled = true;
            };
            box.PointerMoved += (_, e) =>
            {
                if (from is not { } f) return;
                var at = e.GetPosition(g);
                if (!moved && Math.Abs(at.X - f.X) + Math.Abs(at.Y - f.Y) < 6) return;
                if (!moved) { moved = true; setDragging(true); box.Opacity = 0.45; box.Cursor = new Cursor(StandardCursorType.SizeAll); }
                var over = cells.FirstOrDefault(c => c.box != box && c.box.Bounds.Contains(at));
                if (target?.box == over.box) return;
                ClearTarget();
                if (over.box is not null)
                {
                    target = (over.box, over.index);
                    Over(over.box).DropTarget = true;
                }
            };
            box.PointerReleased += (_, e) =>
            {
                if (from is null) return;
                from = null;
                e.Pointer.Capture(null);
                if (!moved)
                {
                    if (item.OnClick is { } go) { AddonCall(p, go); FocusCanvas(); }
                    return;
                }
                setDragging(false);
                box.Opacity = item.Dim ? 0.5 : 1;
                box.Cursor = new Cursor(StandardCursorType.Hand);
                var to = target?.index;
                ClearTarget();
                if (to is { } t2 && t2 != index && grid.OnMove is { } mv) AddonCall(p, () => mv(index + 1, t2 + 1));
                FocusCanvas();
            };
            box.PointerCaptureLost += (_, _) =>
            {
                if (from is null) return;
                from = null;
                if (moved) { setDragging(false); box.Opacity = item.Dim ? 0.5 : 1; ClearTarget(); }
            };
        }
    }
}

/// a layer over or under a grid cell's text: draws what the style says
/// (under: corners and shapes; over: shapes marked over, the border, the drop
/// ring). it takes no room of its own and no clicks
public sealed class CellLayer : Control
{
    private readonly bool over;
    private CellStyle _style = new();
    private Color _border;
    private double _borderWidth;
    private string _dash = "solid";
    private bool _dropTarget;

    public CellLayer(bool over) { this.over = over; IsHitTestVisible = false; }

    public bool IsOver => over;

    /// the cell a drag would land on (drag to reorder): a dashed accent ring
    public bool DropTarget { get => _dropTarget; set { _dropTarget = value; InvalidateVisual(); } }

    public void Set(CellStyle style, Color? border, double borderWidth, string dash, bool active)
    {
        _style = style;
        _border = border ?? Colors.Transparent;
        _borderWidth = borderWidth;
        _dash = dash;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => default;

    private static DashStyle? Dash(string dash) => dash switch
    {
        "dashed" => new DashStyle(new double[] { 3, 2 }, 0),
        "dotted" => new DashStyle(new double[] { 0.01, 2 }, 0),
        _ => null,
    };

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        if (!over && _style.Corners is { Count: > 0 } corners)
        {
            double s = (_style.CornerSize ?? 0.35) * h;
            foreach (var (name, hex) in corners)
            {
                if (MainWindow.CellColor(hex) is not { } c) continue;
                var (cx, cy, dx, dy) = name switch
                {
                    "top_left" => (0.0, 0.0, 1.0, 1.0),
                    "top_right" => (w, 0.0, -1.0, 1.0),
                    "bottom_left" => (0.0, h, 1.0, -1.0),
                    _ => (w, h, -1.0, -1.0),
                };
                ctx.DrawGeometry(new SolidColorBrush(c), null, Poly(new Point(cx, cy), new Point(cx + dx * s, cy), new Point(cx, cy + dy * s)));
            }
        }
        foreach (var sh in _style.Shapes ?? new())
        {
            if (sh.Over != over || MainWindow.CellColor(sh.Color) is not { } c) continue;
            var k = sh.Coords;
            var brush = new SolidColorBrush(c);
            var pen = new Pen(brush, sh.Width, lineCap: PenLineCap.Round);
            switch (sh.Kind)
            {
                case "line":
                    ctx.DrawLine(pen, new Point(k[0] * w, k[1] * h), new Point(k[2] * w, k[3] * h));
                    break;
                case "triangle":
                    ctx.DrawGeometry(sh.Filled ? brush : null, sh.Filled ? null : pen, Poly(new Point(k[0] * w, k[1] * h), new Point(k[2] * w, k[3] * h), new Point(k[4] * w, k[5] * h)));
                    break;
                case "circle":
                    ctx.DrawEllipse(sh.Filled ? brush : null, sh.Filled ? null : pen, new Rect(k[0] * w, k[1] * h, k[2] * w, k[3] * h));
                    break;
                default:
                    ctx.DrawRectangle(sh.Filled ? brush : null, sh.Filled ? null : pen, new Rect(k[0] * w, k[1] * h, k[2] * w, k[3] * h));
                    break;
            }
        }
        if (over && _borderWidth > 0 && _border.A > 0)
        {
            double half = _borderWidth / 2;
            var r = new Rect(half, half, Math.Max(0, w - _borderWidth), Math.Max(0, h - _borderWidth));
            ctx.DrawRectangle(null, new Pen(new SolidColorBrush(_border), _borderWidth, Dash(_dash), PenLineCap.Round), r, 4, 4);
        }
        if (over && _dropTarget)
        {
            var r = new Rect(1, 1, Math.Max(0, w - 2), Math.Max(0, h - 2));
            ctx.DrawRectangle(new SolidColorBrush(Color.FromRgb(80, 220, 255), 0.15), new Pen(new SolidColorBrush(Color.FromRgb(80, 220, 255)), 2, new DashStyle(new double[] { 3, 2 }, 0)), r, 4, 4);
        }
    }

    private static StreamGeometry Poly(params Point[] pts)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(pts[0], true);
            for (int i = 1; i < pts.Length; i++) c.LineTo(pts[i]);
            c.EndFigure(true);
        }
        return g;
    }
}

/// a grid cell's icons, each centered at its fraction of the cell (kept inside it)
internal sealed class CellIcons : Panel
{
    public CellIcons() { IsHitTestVisible = false; }

    public void Set(List<CellIcon>? icons)
    {
        Children.Clear();
        foreach (var ic in icons ?? new())
        {
            var brush = MainWindow.CellColor(ic.Color) is { } c ? new SolidColorBrush(c) : new SolidColorBrush(Colors.White, 0.85);
            var v = AddonIcons.Make(ic.Icon, brush, ic.Size);
            v.Tag = ic;
            Children.Add(v);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var c in Children) c.Measure(Size.Infinity);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var c in Children)
        {
            if (c.Tag is not CellIcon ic) continue;
            var d = c.DesiredSize;
            double x = Math.Clamp(ic.X * finalSize.Width - d.Width / 2, 0, Math.Max(0, finalSize.Width - d.Width));
            double y = Math.Clamp(ic.Y * finalSize.Height - d.Height / 2, 0, Math.Max(0, finalSize.Height - d.Height));
            c.Arrange(new Rect(x, y, d.Width, d.Height));
        }
        return finalSize;
    }
}
