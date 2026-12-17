using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using DungeonMapper.Models;

namespace DungeonMapper.Controls;

// fade in (user, Dec 17; settings > reveal > fade in): in the players' view
// (a joined session or the player view preview) newly revealed cells fade in
// instead of popping: everything on them, the picture of a picture map
// included, is covered with the background color, which then clears. items
// that turn up there on their own (made visible by the DM, placed, or partly
// on a newly revealed cell) fade in too: pawns, objects, images, labels and
// doors (user, Dec 17). a door
// that opens, closes or locks crossfades from its old look, in every view.
// like slides, changes are found when drawing, by comparing with the last
// frame; another map starts fresh.
public partial class MapCanvas
{
    /// the map a joined session shows (its name). a new name is another map,
    /// so nothing fades in from a map switch
    public string? RemoteMapName { get; set; }

    private object? _fadeKey;                                    // the map last frame
    private HashSet<CellKey>? _fadeShown;                        // last frame's shown cells (players' view only)
    private readonly Dictionary<CellKey, DateTime> _fadeCells = new();
    private Dictionary<EdgeKey, DoorState>? _fadeDoorLast;
    private Dictionary<VertexDoorKey, DoorState>? _fadeVertexLast;
    private readonly Dictionary<EdgeKey, (DoorState from, DateTime start)> _fadeDoors = new();
    private readonly Dictionary<VertexDoorKey, (DoorState from, DateTime start)> _fadeVertexDoors = new();
    private HashSet<string>? _fadeItemLast;                     // last frame's items (players' view only)
    private readonly Dictionary<string, DateTime> _fadeItems = new();
    private DispatcherTimer? _fadeTimer;

    private int FadeCount => _fadeCells.Count + _fadeDoors.Count + _fadeVertexDoors.Count + _fadeItems.Count;

    // an item's key across session updates (each a new copy of the map):
    // ids where there are, a label by its place and text
    private static string FadePawnKey(Pawn p) => "p:" + p.Id;
    private static string FadeObjectKey(MapObject o) => "o:" + o.Id;
    private static string FadeImageKey(MapImage im) => "i:" + im.Id;
    private static string FadeLabelKey(MapLabel l) => $"l:{l.Cell.X},{l.Cell.Y},{l.W},{l.H}:{l.Text}";
    private static string FadeDoorKey(EdgeKey e) => $"d:{e.Cell.X},{e.Cell.Y},{e.Side}";
    private static string FadeVertexKey(VertexDoorKey k) => $"v:{k.X},{k.Y},{k.Horizontal}";

    /// an item fading in (tests): see the key helpers
    public bool IsItemFading(Pawn p) => _fadeItems.ContainsKey(FadePawnKey(p));
    public bool IsItemFading(MapObject o) => _fadeItems.ContainsKey(FadeObjectKey(o));
    public bool IsItemFading(MapImage im) => _fadeItems.ContainsKey(FadeImageKey(im));
    public bool IsItemFading(MapLabel l) => _fadeItems.ContainsKey(FadeLabelKey(l));
    public bool IsNewDoorFading(EdgeKey e) => _fadeItems.ContainsKey(FadeDoorKey(e));

    /// how much of an item shows: 1 unless it is fading in
    private double ItemShown(string key, DateTime now) => _fadeItems.TryGetValue(key, out var start) ? 1 - FadeLeft(start, now) : 1;

    /// draws what follows at the item's fade (nothing pushed when it is not fading)
    private IDisposable? ItemFade(DrawingContext ctx, string key, DateTime now)
        => _fadeItems.TryGetValue(key, out var start) ? ctx.PushOpacity(1 - FadeLeft(start, now)) : null;

    private bool FadeOn => Settings.RevealFade;
    private double FadeMs => Math.Clamp(Settings.RevealFadeMs, AppSettings.MinRevealFadeMs, AppSettings.MaxRevealFadeMs);

    /// a cell fading in (tests)
    public bool IsFading(CellKey c) => _fadeCells.ContainsKey(c);
    /// a door crossfading from its old state (tests)
    public bool IsDoorFading(EdgeKey e) => _fadeDoors.ContainsKey(e);

    /// ends every fade (tests: timers do not tick headless)
    public void FinishFades()
    {
        _fadeCells.Clear();
        _fadeDoors.Clear();
        _fadeVertexDoors.Clear();
        _fadeItems.Clear();
        _fadeTimer?.Stop();
        InvalidateVisual();
    }

    // how much of the old look is left: 1 when it starts, 0 at the end. eases
    // out, so the new look comes quickly and settles gently
    private double FadeLeft(DateTime start, DateTime now)
    {
        double t = Math.Clamp((now - start).TotalMilliseconds / FadeMs, 0, 1);
        return (1 - t) * (1 - t);
    }

    /// compares the shown cells and door states with the last frame. called
    /// once a frame, before anything is drawn
    private void UpdateFades(DateTime now)
    {
        var doc = Document;
        object key = _remote is not null ? RemoteMapName ?? "" : _document;
        bool newMap = !Equals(key, _fadeKey);
        _fadeKey = key;
        // only the players' view hides cells: the DM sees every cell anyway
        var shown = ReadOnlyView ? new HashSet<CellKey>(doc.Revealed) : null;
        var doors = doc.Doors.ToDictionary(kv => kv.Key, kv => kv.Value.State);
        var vertex = doc.VertexDoors.ToDictionary(kv => kv.Key, kv => kv.Value.State);
        var lastShown = _fadeShown;
        var lastDoors = _fadeDoorLast;
        var lastVertex = _fadeVertexLast;
        HashSet<string>? items = null;
        if (shown is not null)
        {
            items = new HashSet<string>();
            foreach (var p in doc.Pawns.Values) items.Add(FadePawnKey(p));
            foreach (var o in doc.Objects) items.Add(FadeObjectKey(o));
            foreach (var im in doc.Images) items.Add(FadeImageKey(im));
            foreach (var l in doc.Labels) items.Add(FadeLabelKey(l));
            foreach (var e in doc.Doors.Keys) items.Add(FadeDoorKey(e));
            foreach (var k in doc.VertexDoors.Keys) items.Add(FadeVertexKey(k));
        }
        var lastItems = _fadeItemLast;
        _fadeShown = shown;
        _fadeDoorLast = doors;
        _fadeVertexLast = vertex;
        _fadeItemLast = items;
        if (newMap || !FadeOn)
        {
            _fadeCells.Clear(); _fadeDoors.Clear(); _fadeVertexDoors.Clear(); _fadeItems.Clear();
            return;
        }

        bool Ended(DateTime start) => (now - start).TotalMilliseconds >= FadeMs;
        foreach (var k in _fadeCells.Where(kv => Ended(kv.Value) || shown is null || !shown.Contains(kv.Key)).Select(kv => kv.Key).ToList())
            _fadeCells.Remove(k);
        foreach (var k in _fadeDoors.Where(kv => Ended(kv.Value.start) || !doors.ContainsKey(kv.Key)).Select(kv => kv.Key).ToList())
            _fadeDoors.Remove(k);
        foreach (var k in _fadeVertexDoors.Where(kv => Ended(kv.Value.start) || !vertex.ContainsKey(kv.Key)).Select(kv => kv.Key).ToList())
            _fadeVertexDoors.Remove(k);
        foreach (var k in _fadeItems.Where(kv => Ended(kv.Value) || items is null || !items.Contains(kv.Key)).Select(kv => kv.Key).ToList())
            _fadeItems.Remove(k);

        // the first frame of the players' view (the preview just turned on)
        // has nothing to compare with: everything is simply there
        var newCells = new HashSet<CellKey>();
        if (shown is not null && lastShown is not null)
            foreach (var c in shown)
                if (!lastShown.Contains(c)) { _fadeCells[c] = now; newCells.Add(c); }
        // items new to the players' view. a pawn or door on a cell revealed
        // just now is inside its cover already; objects, images and labels
        // may reach past it onto cells that were not shown, so they fade too
        if (items is not null && lastItems is not null)
        {
            void Add(string key) { if (!lastItems.Contains(key)) _fadeItems[key] = now; }
            foreach (var (c, p) in doc.Pawns) if (!newCells.Contains(c)) Add(FadePawnKey(p));
            foreach (var o in doc.Objects) Add(FadeObjectKey(o));
            foreach (var im in doc.Images) Add(FadeImageKey(im));
            foreach (var l in doc.Labels) Add(FadeLabelKey(l));
            foreach (var e in doc.Doors.Keys) if (!newCells.Contains(e.Cell) && !newCells.Contains(e.NeighborCell())) Add(FadeDoorKey(e));
            foreach (var k in doc.VertexDoors.Keys)
                if (!MapDocument.VertexStraddles(k).Any(e => newCells.Contains(e.Cell) || newCells.Contains(e.NeighborCell()))) Add(FadeVertexKey(k));
        }
        if (lastDoors is not null)
            foreach (var (e, state) in doors)
                if (lastDoors.TryGetValue(e, out var was) && was != state) _fadeDoors[e] = (was, now);
        if (lastVertex is not null)
            foreach (var (k, state) in vertex)
                if (lastVertex.TryGetValue(k, out var was) && was != state) _fadeVertexDoors[k] = (was, now);

        if (FadeCount == 0) return;
        if (_fadeTimer is null)
        {
            _fadeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            _fadeTimer.Tick += (_, _) =>
            {
                if (FadeCount == 0) { _fadeTimer!.Stop(); return; }
                InvalidateVisual();
            };
        }
        _fadeTimer.Start();
    }

    /// a door changing state: its old look over the new one, fading out
    private void DrawDoorFade(DrawingContext ctx, EdgeKey e, Point a, Point b, Door door, DateTime now)
    {
        if (!_fadeDoors.TryGetValue(e, out var f)) return;
        double left = FadeLeft(f.start, now);
        if (left <= 0) return;
        using (ctx.PushOpacity(left))
            DrawDoor(ctx, e, a, b, new Door { Type = door.Type, State = f.from, DmOnly = door.DmOnly });
    }

    private void DrawVertexDoorFade(DrawingContext ctx, VertexDoorKey k, VertexDoor door, DateTime now)
    {
        if (!_fadeVertexDoors.TryGetValue(k, out var f)) return;
        double left = FadeLeft(f.start, now);
        if (left <= 0) return;
        using (ctx.PushOpacity(left))
            DrawVertexDoor(ctx, k, new VertexDoor { Type = door.Type, State = f.from, DmOnly = door.DmOnly });
    }

    /// covers the cells fading in with the background color, clearing as they
    /// fade. drawn over everything on the map (floor, picture, walls, items,
    /// pawns), under the tool overlays. a cover reaches half a wall past each
    /// side, except toward a cell that was shown before: the wall or door
    /// there is drawn again over the cover, as it was already in view
    private void DrawRevealFade(DrawingContext ctx, Point topLeft, Point bottomRight, DateTime now)
    {
        if (_fadeCells.Count == 0 || _fadeShown is null) return;
        bool Old(CellKey c) => _fadeShown.Contains(c) && !_fadeCells.ContainsKey(c);
        double reach = WallWidth / 2 + 1;
        var bg = ((SolidColorBrush)Background).Color;
        var edges = new HashSet<EdgeKey>();
        foreach (var group in _fadeCells.GroupBy(kv => kv.Value))
        {
            double left = FadeLeft(group.Key, now);
            if (left <= 0) continue;
            var cover = new GeometryGroup { FillRule = FillRule.NonZero };
            foreach (var (c, _) in group)
            {
                if (c.X + 1 < topLeft.X || c.X > bottomRight.X || c.Y + 1 < topLeft.Y || c.Y > bottomRight.Y) continue;
                var p0 = WorldToScreen(c.X, c.Y);
                bool n = Old(new CellKey(c.X, c.Y - 1)), s = Old(new CellKey(c.X, c.Y + 1));
                bool w = Old(new CellKey(c.X - 1, c.Y)), e = Old(new CellKey(c.X + 1, c.Y));
                double x0 = p0.X - (w ? 0 : reach), y0 = p0.Y - (n ? 0 : reach);
                double x1 = p0.X + _scale + (e ? 0 : reach), y1 = p0.Y + _scale + (s ? 0 : reach);
                cover.Children.Add(new RectangleGeometry(new Rect(x0, y0, x1 - x0, y1 - y0)));
                if (n) edges.Add(EdgeKey.Normalize(c, Side.North));
                if (s) edges.Add(EdgeKey.Normalize(c, Side.South));
                if (w) edges.Add(EdgeKey.Normalize(c, Side.West));
                if (e) edges.Add(EdgeKey.Normalize(c, Side.East));
            }
            if (cover.Children.Count > 0)
                ctx.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * left), bg.R, bg.G, bg.B)), null, cover);
        }
        // the half of a wall (or door) on the cover's side, between a fading
        // cell and one already in view
        foreach (var e in edges)
        {
            if (!Document.HasWall(e)) continue;
            var seg = EdgeSegment(e);
            var a = WorldToScreen(seg.a.X, seg.a.Y);
            var b = WorldToScreen(seg.b.X, seg.b.Y);
            ctx.DrawLine(WallPen, a, b);
            if (Document.Doors.TryGetValue(e, out var door))
            {
                using (ItemFade(ctx, FadeDoorKey(e), now)) DrawDoor(ctx, e, a, b, door);
                DrawDoorFade(ctx, e, a, b, door, now);
            }
        }
    }
}
