using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DungeonMapper.Models;

namespace DungeonMapper.Controls;

public enum PictureRevealShape { Box, Circle, Polygon, Brush, Region }

// the reveal tool on a picture map (agent/upgrade.md step 5, from ImageMapper).
// "picture" takes the place of "cells": every finished shape is one RevealOp
// (picture pixels) and one undo step. Shift while pressing flips reveal /
// hide for that shape. Snapping (default on, panel switch; Alt flips it for
// one shape):
//  - box: every cell the drag spans; a click is the cell under it
//  - circle: center on a crossing or cell center, whole cell radius, the cells
//    whose center is inside (a stepped circle)
//  - polygon: corners on grid crossings. click the first point, double click
//    or Enter to finish, Backspace drops the last point, Esc cancels
//  - brush: whole n x n cell blocks (free: a round stroke). shift+scroll sizes it
//  - region (5b, user Dec 8): traces a polygon like the polygon shape, which
//    becomes a prepared region instead of revealing anything. A click on a
//    region opens its view (name, visible to players). With the reveal tool,
//    regions are outlined and named on the map and the hovered one is filled;
//    a right click gives its menu. No list of regions anywhere (user)
// hidden parts of the picture are dimmed with the dim settings, only while
// the reveal tool is picked (user, Dec 7).
public sealed partial class MapCanvas
{
    public PictureRevealShape PictureShape { get; set { field = value; CancelPictureReveal(); InvalidateVisual(); } } = PictureRevealShape.Box;
    /// snap shapes to the grid (session; Alt flips it for one shape)
    public bool SnapReveal { get; set; } = true;
    /// brush size in cells (session)
    public double BrushCells { get; set; } = 1;
    public const double MaxBrushCells = 20;
    /// shift+scroll changed the brush size: the panel follows
    public event Action? BrushChanged;

    /// a picture map with the reveal tool changing the picture (not items)
    private bool PictureRevealing => Mode == ToolMode.Reveal && Document.Backdrop is not null;

    private Pt? _picFrom;
    private Point _picFromScreen;
    private Pt _picTo;
    private RevealMode _picMode;
    private bool _picSnap;
    private bool _altHeld;
    private readonly List<Pt> _picPoly = new();
    private List<Pt>? _picStroke;
    private HashSet<CellKey>? _picBrushCells;
    private Pt _picBrushLast;
    private Pt? _picHover;

    private RevealMode PanelMode => RevealShow ? RevealMode.Reveal : RevealMode.Hide;
    private bool SnapNow => SnapReveal ^ _altHeld;
    private double BrushPx(MapBackdrop b) => Math.Max(1, BrushCells * b.CellPx);
    private int BrushN => Math.Max(1, (int)Math.Round(BrushCells));

    public bool PicturePolygonOpen => _picPoly.Count > 0;

    /// a click on a prepared region (region shape, or the select tool on an empty cell)
    public event Action<RevealRegion>? PictureRegionRequested;
    /// the region whose view is open: drawn highlighted in every tool
    public string? SelectedPictureRegionId { get; set; }
    /// the region under the cursor (reveal tool), filled on the map. on a
    /// drawn map _picHover and _picPoly are in grid units (MapCanvas.Reveal)
    public RevealRegion? HoveredPictureRegion =>
        Mode == ToolMode.Reveal && _picHover is { } h && _picPoly.Count == 0 ? Document.PictureRegionAt(h) : null;

    /// tracing a new region: the region shape of either map kind
    private bool TracingRegion => Document.Backdrop is null ? RevealShape == RevealShape.Region : PictureShape == PictureRevealShape.Region;

    /// a region outline point on screen: picture pixels on a picture map,
    /// grid units on a drawn one
    private Point RegionScreen(Pt p) => Document.Backdrop is { } b ? PicScreen(b, p) : WorldToScreen(p.X, p.Y);

    // the select tool: the region under the mouse when nothing else is on
    // that spot (what a click would open), drawn as a dotted ghost (user, Dec 8)
    private string? _selectHoverRegionId;

    private void SelectRegionHover(Point? world)
    {
        string? id = null;
        if (world is { } w && Mode == ToolMode.Select && !ReadOnlyView
            && PictureRegionAtWorld(w) is { } r && !SomethingElseAt(w))
            id = r.Id;
        if (id == _selectHoverRegionId) return;
        _selectHoverRegionId = id;
        InvalidateVisual();
    }

    /// what the select tool would open before a region (SelectClick's order)
    private bool SomethingElseAt(Point world)
    {
        var cell = new CellKey((int)Math.Floor(world.X), (int)Math.Floor(world.Y));
        return Document.Pawns.ContainsKey(cell) || DoorAt(world) is not null || Document.Stairs.ContainsKey(cell)
            || LabelAt(cell) is not null || Document.ImageAt(cell) is not null || Document.ObjectAt(cell) is not null;
    }

    /// the region the select tool would open, under the mouse (tests)
    public string? SelectHoverRegionId => _selectHoverRegionId;

    /// the prepared region under a world point, or null (either map kind)
    public RevealRegion? PictureRegionAtWorld(Point world) =>
        Document.PictureRegionAt(Document.Backdrop is { } b ? b.ToPicture(world.X, world.Y) : new Pt(world.X, world.Y));

    /// reveal or hide a prepared region: one undo step (with the items in it,
    /// the item picker). a drawn map's region reveals its floor cells
    public void ApplyPictureRegion(RevealRegion r, bool show)
    {
        string status = $"{(show ? "revealed" : "hid")} {r.Name}";
        if (Document.Backdrop is null)
        {
            var cells = Document.RegionFloorCells(r);
            AreaChange(show, cells, () =>
            {
                int n = Document.SetRevealed(cells, show);
                return (n > 0 ? status : $"{r.Name} was already {(show ? "revealed" : "hidden")}", n > 0);
            });
            return;
        }
        var op = r.ToOp(show ? RevealMode.Reveal : RevealMode.Hide);
        AreaChange(show, PictureOpCells(op), () => { Document.PictureReveal.Add(op); return (status, true); });
    }

    /// the cells a picture shape covers: those whose center it holds (items
    /// show where their cell's center is revealed, PlayerView)
    public List<CellKey> PictureOpCells(RevealOp op)
    {
        var list = new List<CellKey>();
        if (Document.Backdrop is not { } b) return list;
        var (wx, wy, ww, wh) = b.WorldRect;
        for (int y = (int)Math.Floor(wy); y < (int)Math.Ceiling(wy + wh); y++)
            for (int x = (int)Math.Floor(wx); x < (int)Math.Ceiling(wx + ww); x++)
            {
                var c = new CellKey(x, y);
                var p = b.CellCenter(c);
                if (p.X < 0 || p.Y < 0 || p.X > b.Width || p.Y > b.Height) continue;
                if (op.Contains(p)) list.Add(c);
            }
        return list;
    }

    public void StepBrush(int dir)
    {
        BrushCells = SnapReveal
            ? Math.Clamp(Math.Round(BrushCells) + dir, 1, MaxBrushCells)
            : Math.Clamp(BrushCells + dir * (BrushCells < 2 ? 0.25 : 0.5), 0.25, MaxBrushCells);
        BrushChanged?.Invoke();
        Status(SnapReveal ? $"brush {BrushN} x {BrushN} cells" : $"brush {BrushCells:0.##} cells");
        InvalidateVisual();
    }

    private Pt PicPoint(MapBackdrop b, Point world) => b.ToPicture(world.X, world.Y);
    private Point PicScreen(MapBackdrop b, Pt p) { var (x, y) = b.ToWorld(p); return WorldToScreen(x, y); }
    private Rect PicScreen(MapBackdrop b, RectD r)
    {
        var a = PicScreen(b, new Pt(r.X, r.Y));
        var c = PicScreen(b, new Pt(r.Right, r.Bottom));
        return new Rect(a, c);
    }

    private static RevealMode Flip(RevealMode m) => m == RevealMode.Reveal ? RevealMode.Hide : RevealMode.Reveal;

    // ---- pointer (called from MapCanvas.Reveal.cs) ----

    private bool PictureRevealPressed(PointerPressedEventArgs e, Point world)
    {
        if (!PictureRevealing || Document.Backdrop is not { } b) return false;
        _altHeld = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        _picMode = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? Flip(PanelMode) : PanelMode;
        _picSnap = SnapNow;
        var p = PicPoint(b, world);
        switch (PictureShape)
        {
            case PictureRevealShape.Box:
            case PictureRevealShape.Circle:
                _picFrom = p; _picFromScreen = e.GetPosition(this); _picTo = p;
                e.Pointer.Capture(this);
                break;
            case PictureRevealShape.Brush:
                if (_picSnap) { _picBrushCells = new HashSet<CellKey>(b.Block(p, BrushN)); _picBrushLast = p; }
                else _picStroke = new List<Pt> { p };
                e.Pointer.Capture(this);
                break;
            case PictureRevealShape.Region when _picPoly.Count == 0 && Document.PictureRegionAt(p) is { } hit:
                SelectedPictureRegionId = hit.Id;
                PictureRegionRequested?.Invoke(hit);
                InvalidateVisual();
                return true;
            case PictureRevealShape.Polygon:
            case PictureRevealShape.Region:
            {
                var q = _picSnap ? b.NearestCrossing(p) : p;
                var first = _picPoly.Count > 0 ? PicScreen(b, _picPoly[0]) : default;
                var d = e.GetPosition(this) - first;
                if (_picPoly.Count >= 3 && (e.ClickCount >= 2 || q == _picPoly[0] || Math.Sqrt(d.X * d.X + d.Y * d.Y) <= 10))
                {
                    FinishPicturePolygon();
                    return true;
                }
                if (_picPoly.Count == 0 || q != _picPoly[^1]) _picPoly.Add(q);
                break;
            }
        }
        InvalidateVisual();
        return true;
    }

    private bool PictureRevealMoved(PointerEventArgs e, Point world)
    {
        if (!PictureRevealing || Document.Backdrop is not { } b) return false;
        var p = PicPoint(b, world);
        _picHover = p;
        bool busy = _picFrom is not null || _picStroke is not null || _picBrushCells is not null;
        if (!busy) _altHeld = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (_picFrom is not null) _picTo = p;
        if (_picStroke is { } s && Pt.Dist(s[^1], p) >= Math.Max(1, BrushPx(b) / 6)) s.Add(p);
        if (_picBrushCells is { } cells)
        {
            // fill in between samples so a fast drag leaves no gaps
            double step = b.CellPx / 2, len = Pt.Dist(_picBrushLast, p);
            int n = Math.Max(1, (int)Math.Ceiling(len / step));
            for (int i = 1; i <= n; i++)
            {
                var q = new Pt(_picBrushLast.X + (p.X - _picBrushLast.X) * i / n, _picBrushLast.Y + (p.Y - _picBrushLast.Y) * i / n);
                foreach (var c in b.Block(q, BrushN)) cells.Add(c);
            }
            _picBrushLast = p;
        }
        InvalidateVisual();
        return busy;
    }

    private bool PictureRevealReleased(PointerReleasedEventArgs e)
    {
        if (!PictureRevealing || Document.Backdrop is not { } b) return false;
        var screen = e.GetPosition(this);
        var p = PicPoint(b, ScreenToWorld(screen));
        if (_picBrushCells is { } bc)
        {
            PictureRevealMoved(e, ScreenToWorld(screen));
            _picBrushCells = null;
            e.Pointer.Capture(null);
            AddRevealOp(RevealOp.Cells(_picMode, b, bc), "brush");
            return true;
        }
        if (_picStroke is { } s)
        {
            if (Pt.Dist(s[^1], p) > 0) s.Add(p);
            _picStroke = null;
            e.Pointer.Capture(null);
            AddRevealOp(RevealOp.Stroke(_picMode, s, BrushPx(b)), "brush");
            return true;
        }
        if (_picFrom is not { } from) return PictureShape is PictureRevealShape.Polygon or PictureRevealShape.Region;
        _picFrom = null;
        e.Pointer.Capture(null);
        var d = screen - _picFromScreen;
        bool click = Math.Abs(d.X) < 4 && Math.Abs(d.Y) < 4;
        if (PictureShape == PictureRevealShape.Box)
        {
            var r = click || _picSnap ? b.CellSpan(b.CellAt(from), b.CellAt(click ? from : p)) : RectD.FromCorners(from, p);
            AddRevealOp(RevealOp.Rect(_picMode, new Pt(r.X, r.Y), new Pt(r.Right, r.Bottom)), "box");
        }
        else if (PictureShape == PictureRevealShape.Circle && !click)
        {
            if (_picSnap) AddRevealOp(RevealOp.Cells(_picMode, b, SnappedCircle(b, from, p).cells), "circle");
            else AddRevealOp(RevealOp.Circle(_picMode, from, Pt.Dist(from, p)), "circle");
        }
        InvalidateVisual();
        return true;
    }

    /// the stepped circle for a drag: center on the half cell lattice, radius
    /// in whole cells (at least one)
    private static (Pt center, double r, List<CellKey> cells) SnappedCircle(MapBackdrop b, Pt from, Pt to)
    {
        var center = b.NearestHalf(from);
        double r = Math.Max(1, Math.Round(Pt.Dist(center, to) / b.CellPx));
        return (center, r, b.CellsInCircle(center, r).ToList());
    }

    /// Enter, a double click or a click on the first point
    public void FinishPicturePolygon()
    {
        if (_picPoly.Count < 3) { Status("a polygon needs at least 3 points", StatusKind.Warning); return; }
        var ring = _picPoly.ToList();
        _picPoly.Clear();
        if (TracingRegion)
        {
            int n = 1;
            while (Document.PictureRegions.Any(r => r.Name == $"region {n}")) n++;
            var reg = new RevealRegion { Name = $"region {n}", Ring = ring };
            Document.PictureRegions.Add(reg);
            Status($"traced {reg.Name}");
            Commit();
            SelectedPictureRegionId = reg.Id;
            PictureRegionRequested?.Invoke(reg);
        }
        else AddRevealOp(RevealOp.Polygon(_picMode, ring), "polygon");
        InvalidateVisual();
    }

    /// Backspace: drops the polygon's last point
    public bool PicturePolygonBack()
    {
        if (_picPoly.Count == 0) return false;
        _picPoly.RemoveAt(_picPoly.Count - 1);
        InvalidateVisual();
        return true;
    }

    private void AddRevealOp(RevealOp op, string what)
    {
        if (op.IsEmpty) return;
        bool show = op.Mode == RevealMode.Reveal;
        AreaChange(show, PictureOpCells(op), () => { Document.PictureReveal.Add(op); return ($"{(show ? "revealed" : "hid")} a {what}", true); });
    }

    /// reveal / hide the whole picture (the panel asks yes or no first)
    public void PictureWholeMap(bool show)
    {
        Document.PictureReveal.Add(RevealOp.All(show ? RevealMode.Reveal : RevealMode.Hide));
        Status(show ? "revealed the whole map" : "hid the whole map");
        Commit();
        RevealChanged?.Invoke();
        InvalidateVisual();
    }

    /// Esc, a tool or shape switch: drops a shape in progress. true when there was one
    public bool CancelPictureReveal()
    {
        bool had = _picFrom is not null || _picStroke is not null || _picBrushCells is not null || _picPoly.Count > 0;
        _picFrom = null; _picStroke = null; _picBrushCells = null; _picPoly.Clear();
        if (had) InvalidateVisual();
        return had;
    }

    // ---- drawing ----

    private Bitmap? _hiddenBmp;
    private (string hash, int version, int count, Color dim, int alpha) _hiddenKey;

    /// the dim over the hidden parts of the picture, cached until the shapes
    /// or the dim settings change
    private void DrawPictureHidden(DrawingContext ctx, MapBackdrop b)
    {
        byte alpha = (byte)Math.Clamp(Settings.DimOpacity * 255 / 100, 0, 255);
        DrawPictureHidden(ctx, b, Document.PictureReveal, DimColor, alpha);
    }

    /// covers the hidden parts of the picture in a color (the dim with the
    /// reveal tool; the background, fully, in the player view preview)
    private void DrawPictureHidden(DrawingContext ctx, MapBackdrop b, RevealMask mask, Color dim, byte alpha)
    {
        if (alpha == 0) return;
        var key = (b.Hash + "|" + b.Width + "x" + b.Height, mask.Version, mask.Ops.Count, dim, (int)alpha);
        if (_hiddenBmp is null || key != _hiddenKey)
        {
            _hiddenBmp?.Dispose();
            var (sk, _) = RevealRaster.HiddenOverlay(b.Width, b.Height, mask.Ops, new SkiaSharp.SKColor(dim.R, dim.G, dim.B, alpha));
            using (sk) _hiddenBmp = ToAvalonia(sk);
            _hiddenKey = key;
        }
        var (wx, wy, ww, wh) = b.WorldRect;
        var tl = WorldToScreen(wx, wy);
        using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.LowQuality }))
            ctx.DrawImage(_hiddenBmp, new Rect(0, 0, _hiddenBmp.PixelSize.Width, _hiddenBmp.PixelSize.Height), new Rect(tl.X, tl.Y, ww * _scale, wh * _scale));
    }

    private static Bitmap ToAvalonia(SkiaSharp.SKBitmap sk)
    {
        var wb = new WriteableBitmap(new PixelSize(sk.Width, sk.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Premul);
        using var fb = wb.Lock();
        int rowBytes = sk.Width * 4;
        var bytes = sk.Bytes; // a copy, sk.RowBytes per row
        for (int y = 0; y < sk.Height; y++)
            System.Runtime.InteropServices.Marshal.Copy(bytes, y * sk.RowBytes, fb.Address + y * fb.RowBytes, rowBytes);
        return wb;
    }

    private static readonly Color RegionColor = Color.FromRgb(236, 90, 220);
    private static readonly IPen RegionPen = new Pen(new SolidColorBrush(RegionColor), 1.5, new DashStyle(new double[] { 4, 3 }, 0));
    private static readonly IPen RegionGhostPen = new Pen(new SolidColorBrush(RegionColor), 2, new DashStyle(new double[] { 0.5, 2 }, 0), PenLineCap.Round);
    private static readonly IPen RegionSelectedPen = new Pen(new SolidColorBrush(RegionColor), 3);
    private static readonly IBrush RegionHoverFill = new SolidColorBrush(Color.FromArgb(60, 236, 90, 220));
    private static readonly IBrush RegionNameBack = new SolidColorBrush(Color.FromArgb(170, 20, 20, 24));

    /// prepared regions: every outline and name with the reveal tool (picture
    /// target), the hovered one filled; in any tool the open one stands out
    private void DrawPictureRegions(DrawingContext ctx)
    {
        if (Document.PictureRegions.Count == 0) return;
        bool all = Mode == ToolMode.Reveal;
        var hover = HoveredPictureRegion;
        foreach (var r in Document.PictureRegions)
        {
            bool selected = r.Id == SelectedPictureRegionId;
            bool ghost = !all && !selected && Mode == ToolMode.Select && r.Id == _selectHoverRegionId;
            if (!all && !selected && !ghost) continue;
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(RegionScreen(r.Ring[0]), true);
                foreach (var p in r.Ring.Skip(1)) g.LineTo(RegionScreen(p));
                g.EndFigure(true);
            }
            ctx.DrawGeometry(ReferenceEquals(r, hover) ? RegionHoverFill : null, selected ? RegionSelectedPen : ghost ? RegionGhostPen : RegionPen, geo);
            if (!all || string.IsNullOrEmpty(r.Name)) continue;
            var t = new FormattedText(r.Name, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Typeface.Default, 12, Brushes.White);
            var bx = r.Bounds;
            var c = RegionScreen(new Pt(bx.X + bx.W / 2, bx.Y + bx.H / 2));
            var back = new Rect(c.X - t.Width / 2 - 4, c.Y - t.Height / 2 - 1, t.Width + 8, t.Height + 2);
            ctx.DrawRectangle(RegionNameBack, null, back, 3, 3);
            ctx.DrawText(t, new Point(c.X - t.Width / 2, c.Y - t.Height / 2));
        }
    }

    private static readonly IBrush PicRevealFill = new SolidColorBrush(Color.FromArgb(70, 120, 220, 140));
    private static readonly IBrush PicHideFill = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0));
    private static readonly IPen PicRevealPen = new Pen(new SolidColorBrush(Color.FromRgb(120, 220, 140)), 2);
    private static readonly IPen PicHidePen = new Pen(new SolidColorBrush(Color.FromRgb(230, 120, 120)), 2);
    private static readonly IPen PicGuidePen = new Pen(new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)), 1, new DashStyle(new double[] { 3, 3 }, 0));

    /// the shape being made (box, circle, brush, polygon) and the cursor
    private void DrawPictureRevealPreview(DrawingContext ctx, MapBackdrop b)
    {
        bool busy = _picFrom is not null || _picStroke is not null || _picBrushCells is not null || _picPoly.Count > 0;
        var mode = busy ? _picMode : PanelMode;
        bool snap = _picFrom is not null || _picStroke is not null || _picBrushCells is not null ? _picSnap : SnapNow;
        var fill = mode == RevealMode.Reveal ? PicRevealFill : PicHideFill;
        var pen = mode == RevealMode.Reveal ? PicRevealPen : PicHidePen;
        // tracing a region reveals nothing: drawn in the region color
        if (PictureShape == PictureRevealShape.Region) pen = RegionSelectedPen;

        if (_picFrom is { } from)
        {
            if (PictureShape == PictureRevealShape.Box)
            {
                var r = snap ? b.CellSpan(b.CellAt(from), b.CellAt(_picTo)) : RectD.FromCorners(from, _picTo);
                ctx.DrawRectangle(fill, pen, PicScreen(b, r));
            }
            else if (PictureShape == PictureRevealShape.Circle)
            {
                if (snap)
                {
                    var (center, rr, cells) = SnappedCircle(b, from, _picTo);
                    foreach (var c in cells) ctx.DrawRectangle(fill, null, PicScreen(b, b.CellRect(c)));
                    double rad = rr * _scale;
                    ctx.DrawEllipse(null, PicGuidePen, PicScreen(b, center), rad, rad);
                }
                else
                {
                    double rad = Pt.Dist(from, _picTo) / b.CellPx * _scale;
                    ctx.DrawEllipse(fill, pen, PicScreen(b, from), rad, rad);
                }
            }
        }
        if (_picStroke is { Count: > 0 } s)
        {
            double w = BrushPx(b) / b.CellPx * _scale;
            var sp = new Pen(fill, w, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            if (s.Count == 1) ctx.DrawEllipse(fill, null, PicScreen(b, s[0]), w / 2, w / 2);
            for (int i = 1; i < s.Count; i++) ctx.DrawLine(sp, PicScreen(b, s[i - 1]), PicScreen(b, s[i]));
        }
        if (_picBrushCells is { } bc)
            foreach (var c in bc) ctx.DrawRectangle(fill, null, PicScreen(b, b.CellRect(c)));
        if (_picPoly.Count > 0)
        {
            for (int i = 1; i < _picPoly.Count; i++) ctx.DrawLine(pen, PicScreen(b, _picPoly[i - 1]), PicScreen(b, _picPoly[i]));
            if (_picHover is { } h) ctx.DrawLine(pen, PicScreen(b, _picPoly[^1]), PicScreen(b, snap ? b.NearestCrossing(h) : h));
            ctx.DrawEllipse(null, pen, PicScreen(b, _picPoly[0]), 6, 6);
        }
        if (_picHover is not { } hv) return;
        // cursors: the brush footprint, the snapped polygon corner
        if (PictureShape == PictureRevealShape.Brush && _picStroke is null && _picBrushCells is null)
        {
            if (snap)
            {
                var cells = b.Block(hv, BrushN).ToList();
                var a = b.CellRect(cells[0]);
                ctx.DrawRectangle(null, pen, PicScreen(b, new RectD(a.X, a.Y, BrushN * b.CellPx, BrushN * b.CellPx)));
            }
            else
            {
                double r = BrushPx(b) / b.CellPx * _scale / 2;
                ctx.DrawEllipse(null, pen, PicScreen(b, hv), r, r);
            }
        }
        else if (PictureShape is PictureRevealShape.Polygon or PictureRevealShape.Region && snap && HoveredPictureRegion is null)
            ctx.DrawEllipse(pen.Brush, null, PicScreen(b, b.NearestCrossing(hv)), 3.5, 3.5);
    }
}
