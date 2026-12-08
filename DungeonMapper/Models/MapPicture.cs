using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using SkiaSharp;

namespace DungeonMapper.Models;

/// A picture map's backdrop (agent/upgrade.md step 3): which picture, its
/// size in pixels and the grid calibration. The world stays in cells; the
/// picture is laid over cell space by the grid, so calibrating only moves
/// and scales the picture, never the items on the map.
public sealed class MapBackdrop
{
    public const double MinCellPx = 4, MaxCellPx = 1000, DefaultCellPx = 100;

    /// PicturePool key. empty in a player's copy: players never get the picture
    public string Hash { get; set; } = "";

    // a player's copy only (step 6, never saved): the masked tiles to draw
    // instead of the picture (Models/PlayerTiles.cs). null on the DM's maps
    public List<TileRef>? Tiles { get; set; }
    public int TileSize { get; set; } = PlayerTiles.DefaultTileSize;
    public Dictionary<string, byte[]>? TileData { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    private double _cellPx = DefaultCellPx;
    /// picture pixels per cell
    public double CellPx { get => _cellPx; set => _cellPx = Math.Clamp(double.IsFinite(value) ? value : DefaultCellPx, MinCellPx, MaxCellPx); }
    /// picture pixel position of the top-left corner of cell 0,0
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }

    /// where the picture sits, in cells
    public (double X, double Y, double W, double H) WorldRect =>
        (-OffsetX / CellPx, -OffsetY / CellPx, Width / CellPx, Height / CellPx);

    public MapBackdrop Copy() => (MapBackdrop)MemberwiseClone();

    // ---- the grid in picture pixels (reveal shapes, step 5) ----
    // picture pixel p <-> world (cells) (p - Offset) / CellPx

    public Pt ToPicture(double wx, double wy) => new(OffsetX + wx * CellPx, OffsetY + wy * CellPx);
    public (double X, double Y) ToWorld(Pt p) => ((p.X - OffsetX) / CellPx, (p.Y - OffsetY) / CellPx);

    public CellKey CellAt(Pt p) => new((int)Math.Floor((p.X - OffsetX) / CellPx), (int)Math.Floor((p.Y - OffsetY) / CellPx));
    public RectD CellRect(CellKey c) => new(OffsetX + c.X * CellPx, OffsetY + c.Y * CellPx, CellPx, CellPx);
    public Pt CellCenter(CellKey c) => new(OffsetX + (c.X + 0.5) * CellPx, OffsetY + (c.Y + 0.5) * CellPx);

    /// the cells spanned by two cells, as one picture pixel rect
    public RectD CellSpan(CellKey a, CellKey b)
    {
        int x0 = Math.Min(a.X, b.X), y0 = Math.Min(a.Y, b.Y), x1 = Math.Max(a.X, b.X), y1 = Math.Max(a.Y, b.Y);
        return new RectD(OffsetX + x0 * CellPx, OffsetY + y0 * CellPx, (x1 - x0 + 1) * CellPx, (y1 - y0 + 1) * CellPx);
    }

    /// the grid line crossing nearest to p
    public Pt NearestCrossing(Pt p) => new(
        OffsetX + Math.Round((p.X - OffsetX) / CellPx) * CellPx,
        OffsetY + Math.Round((p.Y - OffsetY) / CellPx) * CellPx);

    /// the nearest crossing or cell center (the half cell lattice)
    public Pt NearestHalf(Pt p)
    {
        double h = CellPx / 2;
        return new(OffsetX + Math.Round((p.X - OffsetX) / h) * h, OffsetY + Math.Round((p.Y - OffsetY) / h) * h);
    }

    /// cells whose center is within r cells of center (a stepped circle)
    public IEnumerable<CellKey> CellsInCircle(Pt center, double rCells)
    {
        var c0 = CellAt(center);
        int n = (int)Math.Ceiling(rCells) + 1;
        double r2 = rCells * CellPx * rCells * CellPx + 1e-6;
        for (int y = c0.Y - n; y <= c0.Y + n; y++)
            for (int x = c0.X - n; x <= c0.X + n; x++)
            {
                var cc = CellCenter(new CellKey(x, y));
                double dx = cc.X - center.X, dy = cc.Y - center.Y;
                if (dx * dx + dy * dy <= r2) yield return new CellKey(x, y);
            }
    }

    /// an n x n block of cells around p (the snapped brush)
    public IEnumerable<CellKey> Block(Pt p, int n)
    {
        // centered: odd sizes on the cell under p, even sizes on the nearest crossing
        int x0, y0;
        if (n % 2 == 1) { var c = CellAt(p); x0 = c.X - n / 2; y0 = c.Y - n / 2; }
        else { var q = NearestCrossing(p); var c = CellAt(new Pt(q.X + 1e-6, q.Y + 1e-6)); x0 = c.X - n / 2; y0 = c.Y - n / 2; }
        for (int y = y0; y < y0 + n; y++)
            for (int x = x0; x < x0 + n; x++) yield return new CellKey(x, y);
    }
}

/// One picture's original bytes, never re-encoded.
public sealed class PictureData
{
    public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp" };

    public required byte[] Bytes { get; init; }
    /// lower case with the dot
    public required string Ext { get; init; }
    public required string Hash { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    /// file name inside a .map zip
    public string EntryName => MapFile.PicturesFolder + Hash + Ext;

    public static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..32].ToLowerInvariant();

    /// reads the size without decoding the pixels. null when skia can not read it
    public static PictureData? FromBytes(byte[] bytes, string ext)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0) return null;
        ext = ext.ToLowerInvariant();
        if (Array.IndexOf(Extensions, ext) < 0) ext = ".png";
        return new PictureData { Bytes = bytes, Ext = ext, Hash = HashOf(bytes), Width = codec.Info.Width, Height = codec.Info.Height };
    }
}

/// Every picture the app holds, by content hash. Shared by all campaigns in
/// the process (content addressed, so that is safe). Pictures stay here for
/// the whole session so undo can bring back a deleted picture map; opening a
/// campaign (a new undo timeline) drops the ones it does not use (Retain).
/// Saves write the pictures their maps use into the .map zip.
public static class PicturePool
{
    private static readonly ConcurrentDictionary<string, PictureData> _pictures = new();

    public static PictureData? Get(string? hash) =>
        hash is not null && _pictures.TryGetValue(hash, out var p) ? p : null;

    /// adds a picture (or finds the same one). null when it can not be read
    public static PictureData? Add(byte[] bytes, string ext)
    {
        var hash = PictureData.HashOf(bytes);
        if (_pictures.TryGetValue(hash, out var have)) return have;
        var p = PictureData.FromBytes(bytes, ext);
        if (p is null) return null;
        return _pictures.GetOrAdd(p.Hash, p);
    }

    public static PictureData? AddFile(string path) => Add(File.ReadAllBytes(path), Path.GetExtension(path));

    /// drops every picture not in keep
    public static void Retain(IEnumerable<string> keep)
    {
        var set = new HashSet<string>(keep);
        foreach (var k in _pictures.Keys)
            if (!set.Contains(k)) _pictures.TryRemove(k, out _);
    }

    public static int Count => _pictures.Count;

    /// the pictures these maps use, each once (missing ones left out)
    public static List<PictureData> UsedBy(IEnumerable<MapDocument> docs) =>
        docs.Select(d => d.Backdrop?.Hash).Where(h => h is not null).Distinct()
            .Select(Get).Where(p => p is not null).Select(p => p!).ToList();
}
