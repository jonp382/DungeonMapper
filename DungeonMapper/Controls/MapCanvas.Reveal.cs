using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using DungeonMapper.Models;

namespace DungeonMapper.Controls;

public enum RevealShape { Box, Room, Circle, Region }

// the reveal tool (multiplayer, see Agent.md "Multiplayer Design" and
// "Reveal Overhaul Design"). the DM decides what players see. the tool
// changes areas: floor cells by box (a click is one cell), room (a click
// fills to the walls, doors count as walls) or circle (drag out from a
// center that snaps to the closest cell center, corner or pawn) or region
// (click cell corners to trace a prepared region, click one to open it);
// picture maps their own shapes (MapCanvas.PictureReveal). shift while pressing
// flips reveal / hide. a click on an item (pawn, door, label, image,
// object) without a drag flips that item between visible and DM only.
// the items of an area are the window's (AreaRevealed: the item picker).
// every change is one undo step. while the tool is selected, unrevealed floor
// is dimmed (dim color and darkness) and DM-only items get a dashed outline.
public sealed partial class MapCanvas
{
    public RevealShape RevealShape { get; set; } = RevealShape.Box;
    /// true shows (reveal / visible), false hides (unreveal / DM-only)
    public bool RevealShow { get; set; } = true;

    /// a reveal or visibility change landed (panel counts)
    public event Action? RevealChanged;

    /// an area is to be revealed (true) or hidden: the cells its shape covers
    /// and the change itself, not made yet (it returns the status line and
    /// whether anything changed). the window asks about the items there and
    /// makes the change with them, or not at all when the ask is cancelled
    /// (user: one action, nothing before the confirm). unset, the canvas
    /// makes the change and commits it itself
    public Action<bool, IReadOnlyCollection<CellKey>, Func<(string status, bool changed)>>? AreaRevealed { get; set; }

    private bool _revealDragging;
    private bool _revealShowNow = true;        // this drag's action (shift flips the panel's)
    private bool _revealShiftHover;            // shift held while hovering (the room preview's tint)
    private object? _revealItemPress;          // the item under the press: a click flips it
    private CellKey _revealItemCell;
    private CellKey _revealStart, _revealEnd;
    private Point _revealCenter;
    private int _revealRadius;
    private CellKey? _revealHover;

    private static readonly Color DmOnlyColor = Color.FromRgb(236, 90, 220);

    /// the cells the current drag (or hover, for room) would change
    public List<CellKey> RevealPreviewCells()
    {
        if (RevealShape == RevealShape.Room)
            return _revealHover is CellKey h ? Document.RevealRoomCells(h).ToList() : new();
        if (!_revealDragging) return new();
        // a press on an item shows nothing until it drags (a click flips the item)
        if (_revealItemPress is not null && (RevealShape == RevealShape.Circle ? _revealRadius == 0 : _revealEnd == _revealStart)) return new();
        if (RevealShape == RevealShape.Circle) return CellsInRadius(_revealCenter, _revealRadius);
        var (x0, y0, x1, y1) = NormRect(_revealStart, _revealEnd);
        var list = new List<CellKey>();
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++) list.Add(new CellKey(x, y));
        return list;
    }

    // ---- pointer ----

    private bool RevealPressed(PointerPressedEventArgs e, Point world, CellKey cell)
    {
        if (Mode != ToolMode.Reveal) return false;
        if (Document.Backdrop is null && RevealShape == RevealShape.Region) { RegionTracePressed(e, world); return true; }
        // an item under the press: released without a drag, it flips
        _revealItemPress = RevealItemAt(world, cell);
        _revealItemCell = cell;
        // on a picture map or with the room shape a press on an item only
        // waits for its release (RevealReleased)
        if (_revealItemPress is not null && (PictureRevealing || RevealShape == RevealShape.Room))
        {
            e.Pointer.Capture(this);
            return true;
        }
        if (PictureRevealPressed(e, world)) return true;
        _revealShowNow = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? !RevealShow : RevealShow;
        if (RevealShape == RevealShape.Room)
        {
            ApplyReveal(Document.RevealRoomCells(cell), "room", _revealShowNow);
            return true;
        }
        _revealDragging = true;
        _revealStart = _revealEnd = cell;
        _revealCenter = SnapCenter(world);
        _revealRadius = 0;
        e.Pointer.Capture(this);
        InvalidateVisual();
        return true;
    }

    private bool RevealMoved(PointerEventArgs e, Point world)
    {
        if (Mode != ToolMode.Reveal) return false;
        if (PictureRevealing) return PictureRevealMoved(e, world);
        // a drawn map's regions: the hovered one fills, a trace follows the mouse
        if (Document.PictureRegions.Count > 0 || RevealShape == RevealShape.Region)
        {
            _picHover = new Pt(world.X, world.Y);
            InvalidateVisual();
        }
        var cell = new CellKey((int)Math.Floor(world.X), (int)Math.Floor(world.Y));
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (!_revealDragging)
        {
            // room mode previews the room under the cursor
            if (RevealShape == RevealShape.Room && (_revealHover != cell || _revealShiftHover != shift))
            {
                _revealHover = cell;
                _revealShiftHover = shift;
                InvalidateVisual();
            }
            return false; // let hover handling elsewhere run
        }
        _revealEnd = cell;
        _revealRadius = (int)Math.Round(Dist(_revealCenter, world));
        InvalidateVisual();
        return true;
    }

    private bool RevealReleased(PointerReleasedEventArgs e)
    {
        if (Mode != ToolMode.Reveal) return false;
        if (_revealItemPress is { } item && !_revealDragging)
        {
            // room shape: the press waited for the release
            _revealItemPress = null;
            e.Pointer.Capture(null);
            if (CellOf(e) == _revealItemCell) FlipRevealItem(item);
            return true;
        }
        if (PictureRevealReleased(e)) return true;
        if (!_revealDragging) return false;
        e.Pointer.Capture(null);
        var clicked = _revealItemPress;
        _revealItemPress = null;
        // a click on an item (no box drawn, no circle pulled out) flips it
        if (clicked is not null && (RevealShape == RevealShape.Circle ? _revealRadius == 0 : _revealEnd == _revealStart))
        {
            _revealDragging = false;
            FlipRevealItem(clicked);
            return true;
        }
        var cells = RevealPreviewCells();
        _revealDragging = false;
        ApplyReveal(cells, RevealShape == RevealShape.Circle ? "circle" : "area", _revealShowNow);
        return true;
    }

    /// the region shape on a drawn map: a click on a region (not tracing)
    /// opens it; else each click adds the nearest cell corner. a click on the
    /// first point, a double click or Enter finishes (FinishPicturePolygon)
    private void RegionTracePressed(PointerPressedEventArgs e, Point world)
    {
        if (_picPoly.Count == 0 && PictureRegionAtWorld(world) is { } hit)
        {
            SelectedPictureRegionId = hit.Id;
            PictureRegionRequested?.Invoke(hit);
            InvalidateVisual();
            return;
        }
        var q = new Pt(Math.Round(world.X), Math.Round(world.Y));
        if (_picPoly.Count >= 3)
        {
            var first = WorldToScreen(_picPoly[0].X, _picPoly[0].Y);
            var d = e.GetPosition(this) - first;
            if (e.ClickCount >= 2 || q == _picPoly[0] || Math.Sqrt(d.X * d.X + d.Y * d.Y) <= 10)
            {
                FinishPicturePolygon();
                return;
            }
        }
        if (_picPoly.Count == 0 || q != _picPoly[^1]) _picPoly.Add(q);
        InvalidateVisual();
    }

    private CellKey CellOf(PointerEventArgs e)
    {
        var w = ScreenToWorld(e.GetPosition(this));
        return new CellKey((int)Math.Floor(w.X), (int)Math.Floor(w.Y));
    }

    /// what a reveal tool click flips: a door near the point, else the pawn,
    /// image, label or object on the cell (the topmost drawn first)
    private object? RevealItemAt(Point world, CellKey cell)
    {
        if (DoorAt(world) is { } d) return d;
        if (Document.Pawns.TryGetValue(cell, out var p)) return p;
        if (Document.ImageAt(cell) is { } im) return im;
        if (LabelAt(cell) is { } l) return l;
        if (Document.ObjectAt(cell) is { } o) return o;
        return null;
    }

    /// what a status line calls an item
    private string RevealItemWord(object item) => item switch
    {
        Pawn p => Library.Find(p.TemplateId)?.Name is { Length: > 0 } n ? n : "pawn",
        IDoorConfig => "door",
        MapLabel => "label",
        MapImage => "image",
        MapObject o => o.DisplayName(ObjectTypes) is { Length: > 0 } n ? n : "object",
        _ => "item",
    };

    private void FlipRevealItem(object item)
    {
        bool dmOnly = !MapDocument.IsDmOnly(item);
        MapDocument.SetDmOnly(item, dmOnly);
        Status($"{RevealItemWord(item)} now {(dmOnly ? "DM only" : "visible to players")}");
        Commit();
        RevealChanged?.Invoke();
        InvalidateVisual();
    }

    private void ApplyReveal(IEnumerable<CellKey> cells, string what, bool show)
    {
        var shape = cells as IReadOnlyCollection<CellKey> ?? cells.ToList();
        AreaChange(show, shape, () =>
        {
            int n = Document.SetRevealed(shape, show);
            return (n == 0
                ? $"nothing to {(show ? "reveal" : "hide")} in that {what}"
                : $"{(show ? "revealed" : "hid")} {n} {(n == 1 ? "cell" : "cells")}", n > 0);
        });
    }

    /// an area change to make: the window takes it from here (the items
    /// there, then the change), or the canvas makes and commits it
    private void AreaChange(bool show, IReadOnlyCollection<CellKey> cells, Func<(string status, bool changed)> change)
    {
        if (AreaRevealed is { } handler && _remote is null && _preview is null) handler(show, cells, change);
        else
        {
            var (status, changed) = change();
            if (changed) Commit();
            Status(status, changed ? StatusKind.Info : StatusKind.Warning);
        }
        RevealChanged?.Invoke();
        InvalidateVisual();
    }

    /// whole map: reveal or hide every floor cell. returns how many changed
    public int RevealAll(bool show)
    {
        int n = show ? Document.SetRevealed(Document.FloorCells(), true)
                     : Document.SetRevealed(Document.Revealed.ToList(), false);
        if (n > 0) Commit();
        RevealChanged?.Invoke();
        InvalidateVisual();
        return n;
    }

    /// a tool switch drops a drag in progress
    public void ResetReveal()
    {
        _revealDragging = false;
        _revealHover = null;
        _revealItemPress = null;
        CancelPictureReveal();
        _picHover = null;
    }

    // ---- drawing ----

    // one rect per run of cells in a row, filled with the even odd rule off
    private void FillCellRuns(DrawingContext ctx, IEnumerable<CellKey> cells, IBrush brush, IPen? pen = null)
    {
        var geo = new StreamGeometry();
        bool any = false;
        using (var g = geo.Open())
        {
            foreach (var row in cells.GroupBy(c => c.Y))
            {
                var xs = row.Select(c => c.X).Distinct().OrderBy(x => x).ToList();
                int i = 0;
                while (i < xs.Count)
                {
                    int j = i;
                    while (j + 1 < xs.Count && xs[j + 1] == xs[j] + 1) j++;
                    var a = WorldToScreen(xs[i], row.Key);
                    var b = WorldToScreen(xs[j] + 1, row.Key + 1);
                    g.BeginFigure(a, true);
                    g.LineTo(new Point(b.X, a.Y));
                    g.LineTo(b);
                    g.LineTo(new Point(a.X, b.Y));
                    g.EndFigure(true);
                    any = true;
                    i = j + 1;
                }
            }
        }
        if (any) ctx.DrawGeometry(brush, pen, geo);
    }

    /// the reveal view (right-click the Reveal toolbar button, session only):
    /// the overlay below (dimmed hidden floor, DM only items, regions) in
    /// every tool. never in the player preview or a joined session
    public bool RevealView { get; set { field = value; InvalidateVisual(); } }

    /// the reveal overlay is drawn: the reveal tool, or the reveal view
    private bool RevealOverlayOn => Mode == ToolMode.Reveal || (RevealView && !ReadOnlyView);

    private void DrawRevealOverlay(DrawingContext ctx)
    {
        if (!RevealOverlayOn) { DrawPictureRegions(ctx); return; }

        // a picture map: the hidden parts of the picture, dimmed, and its regions
        if (Document.Backdrop is { } pb) DrawPictureHidden(ctx, pb);
        DrawPictureRegions(ctx);

        // unrevealed floor, dimmed with the dim settings
        var hidden = Document.FloorCells().Where(c => !Document.Revealed.Contains(c));
        byte alpha = (byte)Math.Clamp(Settings.DimOpacity * 255 / 100, 0, 255);
        var dim = DimColor;
        if (alpha > 0) FillCellRuns(ctx, hidden, new SolidColorBrush(Color.FromArgb(alpha, dim.R, dim.G, dim.B)));

        // DM-only items: a dashed outline
        var pen = new Pen(new SolidColorBrush(DmOnlyColor), 2, new DashStyle(new double[] { 3, 2 }, 0));
        void Box(double x0, double y0, double x1, double y1, double inset)
        {
            var a = WorldToScreen(x0, y0);
            var b = WorldToScreen(x1, y1);
            double k = inset * _scale;
            ctx.DrawRectangle(null, pen, new Rect(a.X + k, a.Y + k, Math.Max(1, b.X - a.X - 2 * k), Math.Max(1, b.Y - a.Y - 2 * k)), 3, 3);
        }
        void Dot(double wx, double wy)
        {
            var p = WorldToScreen(wx, wy);
            double r = Math.Max(6, _scale * 0.3);
            ctx.DrawEllipse(null, pen, p, r, r);
        }
        foreach (var l in Document.Labels) if (l.DmOnly) Box(l.Cell.X, l.Cell.Y, l.Cell.X + l.W, l.Cell.Y + l.H, 0.06);
        foreach (var o in Document.Objects) if (o.DmOnly) Box(o.X, o.Y, o.X + o.W, o.Y + o.H, 0.02);
        foreach (var im in Document.Images) if (im.DmOnly) Box(im.X, im.Y, im.X + im.W, im.Y + im.H, 0.04);
        foreach (var (c, p) in Document.Pawns)
            if (p.DmOnly)
            {
                var ctr = WorldToScreen(c.X + 0.5, c.Y + 0.5);
                double r = _scale * 0.48;
                ctx.DrawEllipse(null, pen, ctr, r, r);
            }
        foreach (var (e, d) in Document.Doors)
            if (d.DmOnly)
            {
                if (e.Side == Side.North) Dot(e.Cell.X + 0.5, e.Cell.Y);
                else Dot(e.Cell.X + 1, e.Cell.Y + 0.5); // normalized keys are north or east
            }
        foreach (var (k, d) in Document.VertexDoors) if (d.DmOnly) Dot(k.X, k.Y);
        foreach (var (w, doors) in Document.AngledDoors)
            foreach (var d in doors)
                if (d.DmOnly) { var (px, py) = MapDocument.AngledDoorPoint(w, d); Dot(px, py); }

        // another tool with the reveal view on: no reveal tool previews
        if (Mode != ToolMode.Reveal) return;

        // what the drag (or room hover) will change: green shows, red hides
        bool show = _revealDragging ? _revealShowNow : RevealShow != _revealShiftHover;
        var tint = show ? Color.FromRgb(90, 220, 120) : Color.FromRgb(235, 80, 80);
        if (PictureRevealing && Document.Backdrop is { } rb) DrawPictureRevealPreview(ctx, rb);
        else if (RevealShape == RevealShape.Region)
        {
            // a region being traced, in the region color, to the snapped corner
            var tracePen = RegionSelectedPen;
            Point S(Pt p) => WorldToScreen(p.X, p.Y);
            for (int i = 1; i < _picPoly.Count; i++) ctx.DrawLine(tracePen, S(_picPoly[i - 1]), S(_picPoly[i]));
            var corner = _picHover is { } hv ? new Pt(Math.Round(hv.X), Math.Round(hv.Y)) : (Pt?)null;
            if (_picPoly.Count > 0)
            {
                if (corner is { } c) ctx.DrawLine(tracePen, S(_picPoly[^1]), S(c));
                ctx.DrawEllipse(null, tracePen, S(_picPoly[0]), 6, 6);
            }
            if (corner is { } cc && HoveredPictureRegion is null) ctx.DrawEllipse(tracePen.Brush, null, S(cc), 3.5, 3.5);
        }
        else
        {
            var cells = RevealPreviewCells();
            if (cells.Count > 0)
                FillCellRuns(ctx, cells, new SolidColorBrush(tint, 0.3), new Pen(new SolidColorBrush(tint, 0.9), 1));
            if (_revealDragging && RevealShape == RevealShape.Circle && _revealRadius > 0)
            {
                var ctr = WorldToScreen(_revealCenter.X, _revealCenter.Y);
                ctx.DrawEllipse(null, new Pen(new SolidColorBrush(tint), 1.5), ctr, _revealRadius * _scale, _revealRadius * _scale);
            }
        }
    }

    /// the dim over hidden floor (reveal tool) and outside the sight region
    private Color DimColor => Color.FromRgb((byte)Settings.DimR, (byte)Settings.DimG, (byte)Settings.DimB);

    /// the closest cell center or cell corner, or the pawn on that cell (the
    /// reveal circle's center)
    public Point SnapCenter(Point world)
    {
        var cell = new CellKey((int)Math.Floor(world.X), (int)Math.Floor(world.Y));
        var center = CellCenter(cell);
        if (Document.Pawns.ContainsKey(cell)) return center;
        var corner = new Point(Math.Round(world.X), Math.Round(world.Y));
        return Dist(world, corner) < Dist(world, center) ? corner : center;
    }
}
