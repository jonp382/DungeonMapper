using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using DungeonMapper.Models;

namespace DungeonMapper.Controls;

// a picture map's picture (Models/MapPicture.cs, agent/upgrade.md step 3):
// drawn first, under everything, laid over cell space by the map's grid.
// decoded off the ui thread from the PicturePool, a few kept by hash.
public sealed partial class MapCanvas
{
    /// the longest side a map picture is decoded at (memory: 8192 square is 256 MB)
    public const int MaxPicturePixels = 8192;
    private const int KeptPictures = 3;

    private sealed class PictureEntry
    {
        public Bitmap? Bitmap;
        public bool Loading = true;
        public string? Error;
    }

    private readonly Dictionary<string, PictureEntry> _pictures = new();
    // most recently used last
    private readonly List<string> _pictureOrder = new();

    /// a map picture finished loading
    public event Action? PictureLoaded;

    /// the decoded picture of a backdrop, or null with why (loading, missing)
    public (Bitmap? bitmap, string? why) PictureState(MapBackdrop b)
    {
        var key = b.Hash;
        _pictureOrder.Remove(key);
        _pictureOrder.Add(key);
        if (!_pictures.TryGetValue(key, out var e))
        {
            e = new PictureEntry();
            _pictures[key] = e;
            while (_pictureOrder.Count > KeptPictures)
            {
                var old = _pictureOrder[0];
                _pictureOrder.RemoveAt(0);
                if (_pictures.Remove(old, out var gone)) gone.Bitmap?.Dispose();
            }
            var data = PicturePool.Get(key);
            if (data is null) { e.Loading = false; e.Error = "picture missing"; }
            else
                _ = Task.Run(() =>
                {
                    Bitmap? bmp = null;
                    string? error = null;
                    try
                    {
                        using var ms = new MemoryStream(data.Bytes, writable: false);
                        bmp = Math.Max(data.Width, data.Height) <= MaxPicturePixels
                            ? new Bitmap(ms)
                            : data.Width >= data.Height
                                ? Bitmap.DecodeToWidth(ms, MaxPicturePixels, BitmapInterpolationMode.HighQuality)
                                : Bitmap.DecodeToHeight(ms, MaxPicturePixels, BitmapInterpolationMode.HighQuality);
                    }
                    catch (Exception ex) { error = "picture unreadable: " + ex.Message; }
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!_pictures.TryGetValue(key, out var now) || now != e) { bmp?.Dispose(); return; }
                        e.Bitmap = bmp;
                        e.Error = error;
                        e.Loading = false;
                        InvalidateVisual();
                        PictureLoaded?.Invoke();
                    });
                });
        }
        if (e.Loading) return (null, "loading picture…");
        return (e.Bitmap, e.Bitmap is null ? e.Error ?? "picture missing" : null);
    }

    private void DrawBackdrop(DrawingContext ctx, MapDocument doc)
    {
        if (doc.Backdrop is not { } b) return;
        var (wx, wy, ww, wh) = b.WorldRect;
        var tl = WorldToScreen(wx, wy);
        var box = new Rect(tl.X, tl.Y, ww * _scale, wh * _scale);
        if (!box.Intersects(new Rect(Bounds.Size))) return;
        var (bmp, why) = PictureState(b);
        if (bmp is null)
        {
            ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(120, 30, 30, 38)), box);
            ctx.DrawRectangle(new Pen(new SolidColorBrush(Color.FromRgb(200, 200, 210)), 1.5, new DashStyle(new double[] { 4, 3 }, 0)), box.Deflate(1));
            var ft = new FormattedText(why ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter"), 14,
                new SolidColorBrush(Color.FromRgb(220, 220, 228)));
            var vis = box.Intersect(new Rect(Bounds.Size));
            ctx.DrawText(ft, new Point(vis.Center.X - ft.Width / 2, vis.Center.Y - ft.Height / 2));
            return;
        }
        using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            ctx.DrawImage(bmp, new Rect(0, 0, bmp.PixelSize.Width, bmp.PixelSize.Height), box);
    }
}
