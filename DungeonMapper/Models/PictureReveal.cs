using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace DungeonMapper.Models;

// Reveal on picture maps (agent/upgrade.md step 5, ported from ImageMapper).
// A picture map's revealed area is a list of shapes in PICTURE PIXELS, so it
// sticks to the picture when the grid is recalibrated. Ops apply in order;
// the last op covering a point decides. Drawn maps keep MapDocument.Revealed
// (cells) instead.

/// a point in picture pixels
public readonly record struct Pt(double X, double Y)
{
    public static double Dist(Pt a, Pt b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

/// a rectangle in picture pixels
public readonly record struct RectD(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public bool IsEmpty => W <= 0 || H <= 0;
    public bool Contains(Pt p) => p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;
    public bool Intersects(RectD o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
    public RectD Inflate(double d) => new(X - d, Y - d, W + 2 * d, H + 2 * d);
    public static RectD FromCorners(Pt a, Pt b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    public static RectD Around(IReadOnlyList<Pt> pts)
    {
        if (pts.Count == 0) return default;
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var p in pts)
        {
            x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y);
            x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y);
        }
        return new(x0, y0, x1 - x0, y1 - y0);
    }
}

public static class Geo
{
    /// even-odd point in polygon (ring, closing edge implied)
    public static bool InPolygon(IReadOnlyList<Pt> ring, Pt p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var a = ring[i]; var b = ring[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    public static double DistToSegment(Pt p, Pt a, Pt b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        if (len2 == 0) return Pt.Dist(p, a);
        double t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
        return Pt.Dist(p, new Pt(a.X + t * dx, a.Y + t * dy));
    }
}

public enum RevealMode { Reveal, Hide }

public enum RevealOpShape
{
    /// the whole map (reveal / hide whole map)
    All,
    /// Points[0], Points[1] = opposite corners
    Rect,
    /// the ellipse inside the Points[0], Points[1] box
    Ellipse,
    /// Points = the ring, closing edge implied
    Polygon,
    /// free brush: Points = the stroke's path, Width = brush diameter
    Stroke,
    /// whole grid cells (snapped brush, stepped circle): Points[0] = the grid
    /// origin (a line crossing), Width = cell size, Points[1..] = cell numbers.
    /// Keeps its own grid, so recalibrating later does not move what was revealed
    Cells,
}

/// one reveal or hide action, in picture pixels
public sealed class RevealOp
{
    public RevealMode Mode { get; set; } = RevealMode.Reveal;
    public RevealOpShape Shape { get; set; }
    public List<Pt> Points { get; set; } = new();
    public double Width { get; set; }

    public static RevealOp All(RevealMode m) => new() { Mode = m, Shape = RevealOpShape.All };
    public static RevealOp Rect(RevealMode m, Pt a, Pt b) => new() { Mode = m, Shape = RevealOpShape.Rect, Points = { a, b } };
    public static RevealOp Ellipse(RevealMode m, Pt a, Pt b) => new() { Mode = m, Shape = RevealOpShape.Ellipse, Points = { a, b } };
    public static RevealOp Circle(RevealMode m, Pt c, double r) => Ellipse(m, new Pt(c.X - r, c.Y - r), new Pt(c.X + r, c.Y + r));
    public static RevealOp Polygon(RevealMode m, IEnumerable<Pt> ring) => new() { Mode = m, Shape = RevealOpShape.Polygon, Points = ring.ToList() };
    public static RevealOp Stroke(RevealMode m, IEnumerable<Pt> path, double width) => new() { Mode = m, Shape = RevealOpShape.Stroke, Points = path.ToList(), Width = width };
    public static RevealOp Cells(RevealMode m, MapBackdrop g, IEnumerable<CellKey> cells)
    {
        var op = new RevealOp { Mode = m, Shape = RevealOpShape.Cells, Width = g.CellPx, Points = { new Pt(g.OffsetX, g.OffsetY) } };
        op.Points.AddRange(cells.Distinct().Select(c => new Pt(c.X, c.Y)));
        return op;
    }

    /// Cells: the picture pixel rect of cell i (i >= 1)
    public RectD CellRectAt(int i) => new(Points[0].X + Points[i].X * Width, Points[0].Y + Points[i].Y * Width, Width, Width);

    /// a shape with nothing in it (a click with no drag, a 2 point polygon)
    public bool IsEmpty => Shape switch
    {
        RevealOpShape.All => false,
        RevealOpShape.Stroke => Points.Count == 0 || Width <= 0,
        RevealOpShape.Polygon => Points.Count < 3,
        RevealOpShape.Cells => Points.Count < 2 || Width <= 0,
        _ => Points.Count < 2 || RectD.FromCorners(Points[0], Points[1]).IsEmpty,
    };

    private HashSet<(double, double)>? _cellSet;

    public bool Contains(Pt p)
    {
        switch (Shape)
        {
            case RevealOpShape.All: return true;
            case RevealOpShape.Rect: return Points.Count >= 2 && RectD.FromCorners(Points[0], Points[1]).Contains(p);
            case RevealOpShape.Ellipse:
            {
                if (Points.Count < 2) return false;
                var r = RectD.FromCorners(Points[0], Points[1]);
                if (r.IsEmpty) return false;
                double rx = r.W / 2, ry = r.H / 2, dx = (p.X - r.X - rx) / rx, dy = (p.Y - r.Y - ry) / ry;
                return dx * dx + dy * dy <= 1;
            }
            case RevealOpShape.Polygon: return Points.Count >= 3 && Geo.InPolygon(Points, p);
            case RevealOpShape.Stroke:
            {
                double half = Width / 2;
                if (Points.Count == 1) return Pt.Dist(p, Points[0]) <= half;
                for (int i = 1; i < Points.Count; i++)
                    if (Geo.DistToSegment(p, Points[i - 1], Points[i]) <= half) return true;
                return false;
            }
            case RevealOpShape.Cells:
            {
                if (Points.Count < 2 || Width <= 0) return false;
                _cellSet ??= Points.Skip(1).Select(q => (q.X, q.Y)).ToHashSet();
                return _cellSet.Contains((Math.Floor((p.X - Points[0].X) / Width), Math.Floor((p.Y - Points[0].Y) / Width)));
            }
        }
        return false;
    }

    /// the picture pixel box the op can change (+2 px: soft edges, and hide
    /// ops are drawn larger, see RevealRaster)
    public RectD Bounds()
    {
        if (Shape == RevealOpShape.All) return new RectD(-1e9, -1e9, 2e9, 2e9);
        if (Points.Count == 0) return default;
        if (Shape == RevealOpShape.Cells)
        {
            if (Points.Count < 2) return default;
            var idx = Points.Skip(1).ToList();
            double x0 = idx.Min(c => c.X), y0 = idx.Min(c => c.Y), x1 = idx.Max(c => c.X) + 1, y1 = idx.Max(c => c.Y) + 1;
            return new RectD(Points[0].X + x0 * Width, Points[0].Y + y0 * Width, (x1 - x0) * Width, (y1 - y0) * Width).Inflate(2);
        }
        var b = RectD.Around(Points);
        return Shape == RevealOpShape.Stroke ? b.Inflate(Width / 2 + 2) : b.Inflate(2);
    }

    public RevealOp Copy() => new() { Mode = Mode, Shape = Shape, Points = Points.ToList(), Width = Width };
}

/// what players may see of a picture map's picture. nothing by default
public sealed class RevealMask
{
    public List<RevealOp> Ops { get; set; } = new();

    /// bumped on every change, so renderers know to rebuild their cached mask
    public int Version { get; private set; }
    public void Touch() => Version++;

    /// adds an op. "all" ops reset the list: hide all empties it, reveal all
    /// leaves just itself, so the list never grows past what still matters
    public void Add(RevealOp op)
    {
        if (op.IsEmpty) return;
        if (op.Shape == RevealOpShape.All)
        {
            Ops.Clear();
            if (op.Mode == RevealMode.Reveal) Ops.Add(op.Copy());
        }
        else Ops.Add(op.Copy());
        Touch();
    }

    /// the ops whose box touches r, in order
    public List<RevealOp> Affecting(RectD r) => Ops.Where(o => o.Bounds().Intersects(r)).ToList();

    public bool IsRevealed(Pt p)
    {
        for (int i = Ops.Count - 1; i >= 0; i--)
            if (Ops[i].Contains(p)) return Ops[i].Mode == RevealMode.Reveal;
        return false;
    }

    public void CopyFrom(RevealMask other)
    {
        Ops = other.Ops.Select(o => o.Copy()).ToList();
        Touch();
    }
}

/// a prepared region on a picture map (upgrade.md step 5b): a named outline in
/// picture pixels, traced ahead of play and revealed or hidden in one go.
/// Its visibility is not stored: it is read from the reveal shapes
public sealed class RevealRegion
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public List<Pt> Ring { get; set; } = new();
    /// the DM's notes (what is in the room; user, Dec 8). never sent to players
    public string Notes { get; set; } = "";

    public bool Contains(Pt p) => Ring.Count >= 3 && Geo.InPolygon(Ring, p);
    public RectD Bounds => RectD.Around(Ring);
    public RevealOp ToOp(RevealMode m) => RevealOp.Polygon(m, Ring);
    public RevealRegion Copy() => new() { Id = Id, Name = Name, Notes = Notes, Ring = Ring.ToList() };

    /// up to n x n sample points inside the outline (cell centers of a lattice over its box)
    public IEnumerable<Pt> Samples(int n = 16)
    {
        var b = Bounds;
        if (b.IsEmpty) yield break;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                var p = new Pt(b.X + (i + 0.5) * b.W / n, b.Y + (j + 0.5) * b.H / n);
                if (Contains(p)) yield return p;
            }
    }
}

public enum RegionShown { Hidden, Partly, Shown }

public static class RegionState
{
    /// how much of the region players see, from sample points
    public static RegionShown Of(RevealRegion r, RevealMask mask)
    {
        int shown = 0, total = 0;
        foreach (var p in r.Samples()) { total++; if (mask.IsRevealed(p)) shown++; }
        return total == 0 || shown == 0 ? RegionShown.Hidden : shown == total ? RegionShown.Shown : RegionShown.Partly;
    }
}

/// Draws reveal ops with skia: the DM's hidden-area overlay (and, in step 6,
/// the players' masked tiles).
public static class RevealRaster
{
    /// draws the ops onto a canvas set up in picture pixels. Edges are soft;
    /// hide ops grow 1.5 px and reveal ops 0.5 px (unit = one device px), so a
    /// hide always covers a reveal's soft edge and neighbouring reveals leave
    /// no seam (ImageMapper, Nov 24)
    public static void Draw(SKCanvas c, IEnumerable<RevealOp> ops, SKPaint revealPaint, SKPaint hidePaint, double unit = 1)
    {
        foreach (var op in ops)
        {
            bool hide = op.Mode == RevealMode.Hide;
            var paint = hide ? hidePaint : revealPaint;
            double grow = (hide ? 1.5 : 0.5) * unit;
            if (op.Shape == RevealOpShape.All)
            {
                c.DrawRect(new SKRect(-1e7f, -1e7f, 1e7f, 1e7f), paint);
                continue;
            }
            if (op.Shape == RevealOpShape.Stroke)
            {
                using var stroke = paint.Clone();
                stroke.Style = SKPaintStyle.Stroke;
                stroke.StrokeWidth = (float)(op.Width + 2 * grow);
                stroke.StrokeCap = SKStrokeCap.Round;
                stroke.StrokeJoin = SKStrokeJoin.Round;
                using var line = new SKPath();
                line.MoveTo((float)op.Points[0].X, (float)op.Points[0].Y);
                if (op.Points.Count == 1) line.LineTo((float)op.Points[0].X + 0.001f, (float)op.Points[0].Y);
                for (int i = 1; i < op.Points.Count; i++) line.LineTo((float)op.Points[i].X, (float)op.Points[i].Y);
                c.DrawPath(line, stroke);
                continue;
            }
            using var path = PathOf(op);
            if (path is null) continue;
            c.DrawPath(path, paint);
            if (grow > 0)
            {
                using var edge = paint.Clone();
                edge.Style = SKPaintStyle.Stroke;
                edge.StrokeWidth = (float)(2 * grow);
                edge.StrokeJoin = SKStrokeJoin.Miter;
                c.DrawPath(path, edge);
            }
        }
    }

    private static SKPath? PathOf(RevealOp op)
    {
        var path = new SKPath();
        switch (op.Shape)
        {
            case RevealOpShape.Rect: path.AddRect(Rect(op)); break;
            case RevealOpShape.Ellipse: path.AddOval(Rect(op)); break;
            case RevealOpShape.Polygon:
                path.FillType = SKPathFillType.EvenOdd;
                path.MoveTo((float)op.Points[0].X, (float)op.Points[0].Y);
                for (int i = 1; i < op.Points.Count; i++) path.LineTo((float)op.Points[i].X, (float)op.Points[i].Y);
                path.Close();
                break;
            case RevealOpShape.Cells:
                path.FillType = SKPathFillType.Winding;
                for (int i = 1; i < op.Points.Count; i++)
                {
                    var r = op.CellRectAt(i);
                    path.AddRect(new SKRect((float)r.X, (float)r.Y, (float)r.Right, (float)r.Bottom), SKPathDirection.Clockwise);
                }
                break;
            default: path.Dispose(); return null;
        }
        return path;
    }

    private static SKRect Rect(RevealOp op)
    {
        var r = RectD.FromCorners(op.Points[0], op.Points[1]);
        return new SKRect((float)r.X, (float)r.Y, (float)r.Right, (float)r.Bottom);
    }

    /// the reveal mask (opaque = revealed, clear = hidden), drawn in a layer
    /// whose alpha snaps at the ends (<= 8 -> 0, >= 247 -> 255) so a hide over
    /// a reveal leaves nothing and neighbouring shapes leave no seam
    public static void DrawMask(SKCanvas c, IEnumerable<RevealOp> ops, double unit = 1)
    {
        using var layer = new SKPaint { ColorFilter = SKColorFilter.CreateTable(AlphaSnap, Identity, Identity, Identity) };
        c.SaveLayer(layer);
        using var reveal = new SKPaint { Color = SKColors.White, IsAntialias = true, BlendMode = SKBlendMode.SrcOver };
        using var hide = new SKPaint { Color = SKColors.Transparent, IsAntialias = true, BlendMode = SKBlendMode.Clear };
        Draw(c, ops, reveal, hide, unit);
        c.Restore();
    }

    private static readonly byte[] AlphaSnap = Enumerable.Range(0, 256).Select(i => i <= 8 ? (byte)0 : i >= 247 ? (byte)255 : (byte)i).ToArray();
    private static readonly byte[] Identity = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();

    /// the DM's overlay: dim color over hidden parts, clear over revealed
    /// parts, for the whole picture at a reduced size (longest side <= maxSide).
    /// returns the bitmap and its scale (bitmap px per picture px)
    public static (SKBitmap bmp, double scale) HiddenOverlay(int picW, int picH, IEnumerable<RevealOp> ops, SKColor dim, int maxSide = 2048)
    {
        double scale = Math.Min(1.0, (double)maxSide / Math.Max(picW, picH));
        int w = Math.Max(1, (int)Math.Ceiling(picW * scale)), h = Math.Max(1, (int)Math.Ceiling(picH * scale));
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.Transparent);
        c.Scale((float)scale);
        DrawMask(c, ops, 1 / scale);
        c.ResetMatrix();
        using var dimPaint = new SKPaint { Color = dim, BlendMode = SKBlendMode.SrcOut };
        c.DrawPaint(dimPaint);
        c.Flush();
        return (bmp, scale);
    }
}
