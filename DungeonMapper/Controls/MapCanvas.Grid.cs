using System;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using DungeonMapper.Models;

namespace DungeonMapper.Controls;

// grid tool (agent/upgrade.md step 4): lines a picture map's cells up with
// the grid painted in its picture. drag a square box exactly over
// GridSpanCells x GridSpanCells painted cells (more cells = more accurate);
// the cell size and offset follow from it. the side panel's boxes fine tune
// it (MainWindow.Grid.cs). one undo step per drag. items stay on their
// cells: calibrating moves the picture under them.
public sealed partial class MapCanvas
{
    /// how many painted cells the calibration box spans on each side
    public int GridSpanCells { get; set; } = 1;
    /// fires after a calibration drag so the panel shows the new numbers
    public event Action? GridChanged;

    private Point? _gridFrom;
    private Point _gridTo;

    private bool GridPressed(PointerPressedEventArgs e, Point world)
    {
        if (Mode != ToolMode.Grid) return false;
        if (Document.Backdrop is null) { Status("the grid tool lines up a picture map's grid; this map has no picture", StatusKind.Warning); return true; }
        _gridFrom = world;
        _gridTo = world;
        e.Pointer.Capture(this);
        return true;
    }

    private bool GridMoved(Point world)
    {
        if (Mode != ToolMode.Grid || _gridFrom is null) return false;
        _gridTo = world;
        InvalidateVisual();
        return true;
    }

    private bool GridReleased(PointerReleasedEventArgs e)
    {
        if (Mode != ToolMode.Grid || _gridFrom is not { } from) return false;
        _gridTo = ScreenToWorld(e.GetPosition(this)); // where it was let go
        _gridFrom = null;
        e.Pointer.Capture(null);
        InvalidateVisual();
        if (Document.Backdrop is not { } b) return true;
        var box = SquareBox(from, _gridTo);
        // world (cells) -> picture pixels under the current calibration
        double side = box.Width * b.CellPx;
        double cell = side / Math.Max(1, GridSpanCells);
        if (cell < MapBackdrop.MinCellPx || cell > MapBackdrop.MaxCellPx)
        {
            Status("drag a box over one or more of the picture's grid cells", StatusKind.Warning);
            return true;
        }
        SetGrid(b, cell, b.OffsetX + box.X * b.CellPx, b.OffsetY + box.Y * b.CellPx);
        Status($"grid set: {b.CellPx:0.##} px per cell", StatusKind.Info);
        Commit();
        GridChanged?.Invoke();
        return true;
    }

    /// cells are square: the box is a square from the press point, side =
    /// the average of the drag's width and height
    private static Rect SquareBox(Point from, Point to)
    {
        double side = (Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y)) / 2;
        double x = to.X >= from.X ? from.X : from.X - side, y = to.Y >= from.Y ? from.Y : from.Y - side;
        return new Rect(x, y, side, side);
    }

    /// sets the cell size and puts a grid line crossing on picture pixel
    /// (lineX, lineY). of all the offsets that do that, the one that moves
    /// the picture least is kept, so items stay over what they were on
    public static void SetGrid(MapBackdrop b, double cellPx, double lineX, double lineY)
    {
        double oldX = b.OffsetX / b.CellPx, oldY = b.OffsetY / b.CellPx;
        b.CellPx = cellPx;
        double c = b.CellPx;
        b.OffsetX = lineX + Math.Round((oldX * c - lineX) / c) * c;
        b.OffsetY = lineY + Math.Round((oldY * c - lineY) / c) * c;
    }

    /// a panel edit of the grid is done: one undo step named what
    public void CommitGrid(string what)
    {
        Status(what, StatusKind.Info);
        Commit();
    }

    /// the settings demo has no mouse: it shows a box as if one were being dragged
    public void ShowGridBox(Point from, Point to)
    {
        _gridFrom = from;
        _gridTo = to;
        InvalidateVisual();
    }

    private static byte C(int v) => (byte)Math.Clamp(v, 0, 255);

    /// with the grid tool: the cell lines over the picture, and the box being dragged
    private void DrawGridOverlay(DrawingContext ctx)
    {
        // the grid tool, and the reveal tool on a picture map while snapping
        bool revealGrid = PictureRevealing && SnapNow;
        if ((Mode != ToolMode.Grid && !revealGrid) || Document.Backdrop is not { } b) return;
        var (wx, wy, ww, wh) = b.WorldRect;
        byte alpha = (byte)Math.Round(255 * Math.Clamp(Settings.GridToolOpacity, 0, 100) / 100.0);
        var GridLinePen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, C(Settings.GridToolR), C(Settings.GridToolG), C(Settings.GridToolB))), 1);
        var GridCalPen = new Pen(new SolidColorBrush(Color.FromRgb(C(Settings.GridBoxR), C(Settings.GridBoxG), C(Settings.GridBoxB))), 2);
        if (_scale >= 4 && alpha > 0)
        {
            var tl = ScreenToWorld(new Point(0, 0));
            var br = ScreenToWorld(new Point(Bounds.Width, Bounds.Height));
            double x0 = Math.Max(wx, tl.X), x1 = Math.Min(wx + ww, br.X), y0 = Math.Max(wy, tl.Y), y1 = Math.Min(wy + wh, br.Y);
            if (x0 < x1 && y0 < y1)
            {
                var top = WorldToScreen(0, y0).Y; var bottom = WorldToScreen(0, y1).Y;
                var left = WorldToScreen(x0, 0).X; var right = WorldToScreen(x1, 0).X;
                for (int x = (int)Math.Ceiling(x0); x <= x1; x++)
                {
                    double sx = WorldToScreen(x, 0).X;
                    ctx.DrawLine(GridLinePen, new Point(sx, top), new Point(sx, bottom));
                }
                for (int y = (int)Math.Ceiling(y0); y <= y1; y++)
                {
                    double sy = WorldToScreen(0, y).Y;
                    ctx.DrawLine(GridLinePen, new Point(left, sy), new Point(right, sy));
                }
            }
        }
        if (_gridFrom is not { } from) return;
        var box = SquareBox(from, _gridTo);
        var a = WorldToScreen(box.X, box.Y);
        var r = new Rect(a.X, a.Y, box.Width * _scale, box.Height * _scale);
        ctx.DrawRectangle(null, GridCalPen, r);
        int n = Math.Max(1, GridSpanCells);
        for (int i = 1; i < n; i++)
        {
            ctx.DrawLine(GridCalPen, new Point(r.X + r.Width * i / n, r.Y), new Point(r.X + r.Width * i / n, r.Bottom));
            ctx.DrawLine(GridCalPen, new Point(r.X, r.Y + r.Height * i / n), new Point(r.Right, r.Y + r.Height * i / n));
        }
    }

    /// Esc / tool switch: drops a half dragged box
    public bool CancelGrid()
    {
        bool had = _gridFrom is not null;
        _gridFrom = null;
        if (had) InvalidateVisual();
        return had;
    }
}
