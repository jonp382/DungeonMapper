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

    /// PicturePool key
    public string Hash { get; set; } = "";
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
