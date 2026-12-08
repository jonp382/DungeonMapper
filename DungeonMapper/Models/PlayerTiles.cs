using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;

namespace DungeonMapper.Models;

/// one tile of the players' picture: column, row and the key of its pixels
public readonly record struct TileRef(int Tx, int Ty, string Key);

/// Cuts a picture map's picture into tiles holding only revealed pixels
/// (upgrade.md step 6, from ImageMapper). This is the anti-cheat for the
/// picture: a tile with nothing revealed is never made, and in a tile that is
/// made every hidden pixel is cleared to transparent black BEFORE encoding.
/// Players never get the picture, only these.
///
/// A tile's pixels depend only on the picture and the reveal ops whose bounds
/// touch it, so a tile is re-rendered only when that set changes (revealing
/// one room re-encodes the few tiles it touches). The key is a hash of the
/// encoded tile, so the host sends each tile to each player once.
///
/// Not thread safe: one Build at a time (the DM's app runs it off the ui thread).
public sealed class PlayerTiles : IDisposable
{
    public const int DefaultTileSize = 512;
    /// lossy webp keeps tiles small on wifi; alpha is kept exactly
    public const int Quality = 90;

    public int TileSize { get; }

    private SKBitmap? _pic;
    private string? _picHash;
    private readonly Dictionary<(int, int), (string sig, string? key)> _bySig = new();
    private Dictionary<string, byte[]> _data = new();

    public PlayerTiles(int tileSize = DefaultTileSize) => TileSize = tileSize;

    /// the tiles players may have now, and the encoded bytes of each key.
    /// empty when the picture can not be read
    public (List<TileRef> tiles, Dictionary<string, byte[]> data) Build(PictureData pic, IReadOnlyList<RevealOp> ops)
    {
        if (_picHash != pic.Hash)
        {
            _pic?.Dispose();
            _pic = SKBitmap.Decode(pic.Bytes);
            _picHash = pic.Hash;
            _bySig.Clear();
            _data.Clear();
        }
        var tiles = new List<TileRef>();
        var used = new Dictionary<string, byte[]>();
        if (_pic is null) return (tiles, used);
        var mask = new RevealMask { Ops = ops.ToList() };
        int w = _pic.Width, h = _pic.Height;
        int cols = (w + TileSize - 1) / TileSize, rows = (h + TileSize - 1) / TileSize;
        for (int ty = 0; ty < rows; ty++)
            for (int tx = 0; tx < cols; tx++)
            {
                var rect = TileRect(w, h, tx, ty);
                var touching = mask.Affecting(rect);
                if (!touching.Any(o => o.Mode == RevealMode.Reveal)) { _bySig.Remove((tx, ty)); continue; }
                string sig = Signature(pic.Hash, touching);
                string? key;
                if (_bySig.TryGetValue((tx, ty), out var hit) && hit.sig == sig && (hit.key is null || _data.ContainsKey(hit.key)))
                    key = hit.key;
                else
                {
                    var bytes = Render(rect, touching);
                    key = bytes is null ? null : KeyOf(bytes);
                    if (key is not null) _data[key] = bytes!;
                    _bySig[(tx, ty)] = (sig, key);
                }
                if (key is null) continue; // every pixel hidden after all
                tiles.Add(new TileRef(tx, ty, key));
                used[key] = _data[key];
            }
        _data = used;
        return (tiles, new Dictionary<string, byte[]>(used));
    }

    public RectD TileRect(int picW, int picH, int tx, int ty)
    {
        int x = tx * TileSize, y = ty * TileSize;
        return new RectD(x, y, Math.Min(TileSize, picW - x), Math.Min(TileSize, picH - y));
    }

    // the tile with hidden pixels cleared, encoded; null when nothing shows
    private byte[]? Render(RectD rect, List<RevealOp> ops)
    {
        int w = (int)rect.W, h = (int)rect.H;
        using var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Transparent);
            c.Translate((float)-rect.X, (float)-rect.Y);
            RevealRaster.DrawMask(c, ops);
            // keep the picture only where the mask is: SrcIn takes the
            // picture's color and the mask's alpha. premultiplied, so a fully
            // hidden pixel is 0,0,0,0 and carries nothing of the picture
            using var pin = new SKPaint { BlendMode = SKBlendMode.SrcIn };
            c.DrawBitmap(_pic!, 0, 0, pin);
            c.Flush();
        }
        if (!AnyAlpha(bmp)) return null;
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Webp, Quality);
        return data.ToArray();
    }

    private static bool AnyAlpha(SKBitmap bmp)
    {
        var span = bmp.GetPixelSpan();
        for (int i = 3; i < span.Length; i += 4) if (span[i] != 0) return true;
        return false;
    }

    private static string Signature(string picHash, List<RevealOp> ops)
    {
        var sb = new StringBuilder(picHash);
        foreach (var o in ops)
        {
            sb.Append('|').Append((int)o.Mode).Append(',').Append((int)o.Shape).Append(',').Append(o.Width.ToString("R"));
            foreach (var p in o.Points) sb.Append(';').Append(p.X.ToString("R")).Append(',').Append(p.Y.ToString("R"));
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    public static string KeyOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..24].ToLowerInvariant();

    public void Dispose()
    {
        _pic?.Dispose();
        _pic = null;
    }
}
