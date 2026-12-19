using System;
using System.Collections.Generic;
using System.Linq;
using DungeonMapper.Models;

namespace DungeonMapper.PluginSupport;

/// a change an addon's build can not make; the whole build is refused
public sealed class BuildError(string message) : Exception(message);

/// what dm.map.build's b does (agent/Agent.md "Core Map API Design"): each
/// call changes the map the way the app's own tool does (room tool, floor
/// tool, wall line, door tool, eraser...). new items start DM only unless
/// hidden = false. a call it can not make throws a BuildError; the host then
/// puts the map back as it was, so a build is all or nothing
public sealed class MapBuilder(MapDocument doc, IReadOnlyList<string> doorTypes, IReadOnlyCollection<string> objectTypes,
    IReadOnlyList<PawnTypeInfo> pawnTypes, Func<string, MapDocument?>? mapByKey = null, string? addonId = null)
{
    public const int MaxCoord = 100_000;
    public const int MaxRectCells = 250_000;

    public MapDocument Doc => doc;
    /// the first call refused, kept even when the addon caught it with pcall
    public string? Refused { get; private set; }

    /// a call refused before it reached the builder (a bad argument)
    public void NoteRefused(string why) => Refused ??= why;

    private T Fail<T>(string why)
    {
        Refused ??= why;
        throw new BuildError(why);
    }
    private void Fail(string why) => Fail<bool>(why);

    private void Coord(int x, int y)
    {
        if (Math.Abs(x) > MaxCoord || Math.Abs(y) > MaxCoord) Fail($"{x},{y} is too far out (cells go to ±{MaxCoord})");
    }

    private (int x0, int y0, int x1, int y1) Rect(int x0, int y0, int x1, int y1)
    {
        Coord(x0, y0); Coord(x1, y1);
        var r = (Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(x0, x1), Math.Max(y0, y1));
        if ((long)(r.Item3 - r.Item1 + 1) * (r.Item4 - r.Item2 + 1) > MaxRectCells) Fail($"a rectangle is {MaxRectCells} cells at most");
        return r;
    }

    // ---- floor and walls ----

    /// the room tool: floor with walls around it. merge opens it to rooms it touches
    public void Room(int x0, int y0, int x1, int y1, bool merge)
    {
        var r = Rect(x0, y0, x1, y1);
        doc.AddRoom(r.x0, r.y0, r.x1, r.y1, mergeNearby: merge);
    }

    /// the floor tool: floor, no walls of its own; walls inside it go
    public void Floor(int x0, int y0, int x1, int y1)
    {
        var r = Rect(x0, y0, x1, y1);
        doc.AddFloor(r.x0, r.y0, r.x1, r.y1);
    }

    /// the polygon tool: a room from cell corners, straight or angled sides
    public void Polygon(IReadOnlyList<(int x, int y)> corners, bool merge)
    {
        var pts = corners.ToList();
        foreach (var (x, y) in pts) Coord(x, y);
        if (pts.Count > 1 && pts[^1] == pts[0]) pts.RemoveAt(pts.Count - 1);
        if (pts.Distinct().Count() < 3) Fail("a polygon needs at least 3 different corners");
        var xs = pts.Select(p => p.x); var ys = pts.Select(p => p.y);
        Rect(xs.Min(), ys.Min(), xs.Max(), ys.Max());
        pts.Add(pts[0]);
        doc.AddPolygon(pts, mergeNearby: merge);
    }

    /// the wall line tool: a wall between two cell corners (straight or angled)
    public void Line(int ax, int ay, int bx, int by)
    {
        Coord(ax, ay); Coord(bx, by);
        if (ax == bx && ay == by) Fail("a wall line needs two different corners");
        doc.AddLine(ax, ay, bx, by);
    }

    /// a wall on one edge, or with on false none (its door goes too)
    public void Wall(EdgeKey e, bool on)
    {
        Coord(e.Cell.X, e.Cell.Y);
        doc.SetWall(e, on);
    }

    // ---- doors ----

    private string DoorType(string? type)
    {
        if (doorTypes.Count == 0) return type ?? "standard";
        if (type is null) return doorTypes.FirstOrDefault(t => t == "standard") ?? doorTypes[0];
        return doorTypes.FirstOrDefault(t => string.Equals(t, type, StringComparison.OrdinalIgnoreCase))
               ?? Fail<string>($"no door type \"{type}\" (there are: {string.Join(", ", doorTypes)})");
    }

    private void Configure(IDoorConfig d, bool isNew, string? type, DoorState? state, bool? hidden)
    {
        if (isNew || type is not null) d.Type = DoorType(type);
        if (state is { } s) d.State = s;
        else if (isNew) d.State = DoorState.Closed;
        if (hidden is { } h) d.DmOnly = h;
        else if (isNew) d.DmOnly = true;
    }

    /// the door tool: a door on an edge. an edge without a wall gets one
    /// (a door is a wall with a gap). an existing door keeps what is not given
    public void Door(EdgeKey e, string? type, DoorState? state, bool? hidden)
    {
        Coord(e.Cell.X, e.Cell.Y);
        var key = EdgeKey.Normalize(e.Cell, e.Side);
        string t = DoorType(type); // check before changing anything
        bool isNew = !doc.Doors.ContainsKey(key);
        if (!doc.HasWall(key)) doc.SetWall(key, true);
        doc.TryPlaceDoor(key, t, "closed", out var door);
        Configure(door, isNew, type, state, hidden);
    }

    public bool RemoveDoor(EdgeKey e)
    {
        var key = EdgeKey.Normalize(e.Cell, e.Side);
        if (!doc.Doors.ContainsKey(key)) return false;
        doc.RemoveDoor(key);
        return true;
    }

    /// a door centered on a cell corner, across a straight wall
    public void VertexDoor(int x, int y, bool horizontal, string? type, DoorState? state, bool? hidden)
    {
        Coord(x, y);
        string t = DoorType(type);
        var key = new VertexDoorKey(x, y, horizontal);
        bool isNew = !doc.VertexDoors.ContainsKey(key);
        if (!doc.TryPlaceVertexDoor(x, y, horizontal, t, "closed", out var door))
            Fail($"no door can go on the corner {x},{y}: it needs a straight {(horizontal ? "horizontal" : "vertical")} wall through it and nothing across");
        Configure(door, isNew, type, state, hidden);
    }

    /// a door on an angled wall, at t (0 to 1) along it
    public void AngledDoor(int ax, int ay, int bx, int by, double t, string? type, DoorState? state, bool? hidden)
    {
        if (!(t >= 0 && t <= 1)) Fail("an angled door's t is from 0 to 1");
        string tp = DoorType(type);
        AngledWall? found = null;
        foreach (var w in doc.AngledWalls)
            if ((w.Ax, w.Ay, w.Bx, w.By) == (ax, ay, bx, by)) { found = w; break; }
            else if ((w.Ax, w.Ay, w.Bx, w.By) == (bx, by, ax, ay)) { found = w; t = 1 - t; break; }
        if (found is not { } wall) { Fail($"no angled wall from {ax},{ay} to {bx},{by}"); return; }
        if (!doc.TryPlaceAngledDoor(wall, t, tp, "closed", out var door)) Fail("no room for a door there on that angled wall");
        Configure(door, true, type, state, hidden);
    }

    // ---- stairs ----

    public void Stair(int x, int y, StairDirection dir)
    {
        Coord(x, y);
        doc.Stairs[new CellKey(x, y)] = new Stair { Direction = dir };
    }

    public bool RemoveStair(int x, int y) => doc.Stairs.Remove(new CellKey(x, y));

    // ---- labels, objects, pawns ----

    public sealed record LabelSpec(int X, int Y, int W, int H, string Text, LabelAlign Align, int Size, (int r, int g, int b)? Color,
        bool? Hidden, bool PlayersEdit);

    public string Label(LabelSpec s)
    {
        Coord(s.X, s.Y);
        if (s.W < 1 || s.H < 1 || s.W > 500 || s.H > 500) Fail("a label is 1 to 500 cells wide and high");
        if (s.Text.Length > 2000) Fail("a label's text is 2000 characters at most");
        var l = new MapLabel
        {
            Cell = new CellKey(s.X, s.Y), W = s.W, H = s.H, Text = s.Text, Align = s.Align, FontSize = s.Size,
            DmOnly = s.Hidden ?? true, ClientEditable = s.PlayersEdit, Id = MapLabel.NewId(),
        };
        if (s.Color is { } c) (l.R, l.G, l.B) = c;
        doc.Labels.Add(l);
        return l.Id;
    }

    public string Object(string type, int x, int y, int w, int h, string? name, bool? hidden)
    {
        Coord(x, y);
        if (!objectTypes.Contains(type)) Fail($"no object type with the id \"{type}\" (dm.campaign.object_types lists them)");
        if (w < 1 || h < 1 || w > 500 || h > 500) Fail("an object is 1 to 500 cells wide and high");
        var o = new MapObject { TypeId = type, X = x, Y = y, W = w, H = h, Name = string.IsNullOrEmpty(name) ? null : name, DmOnly = hidden ?? true };
        doc.Objects.Add(o);
        return o.Id;
    }

    public string Pawn(string template, int x, int y, bool? hidden)
    {
        Coord(x, y);
        var t = pawnTypes.FirstOrDefault(p => p.Id == template) ?? Fail<PawnTypeInfo>($"no pawn type with the id \"{template}\"");
        var cell = new CellKey(x, y);
        if (t.Hero)
        {
            // a hero is one of a kind: placing it moves it, from this map or
            // another (the host takes it off the others in the same step)
            var here = doc.Pawns.Values.FirstOrDefault(p => p.TemplateId == template);
            if (doc.Pawns.TryGetValue(cell, out var on) && on != here) Fail($"a pawn already stands on {x},{y}");
            HeroesPlaced.Add(template);
            if (here is not null)
            {
                doc.Pawns.Remove(here.Cell);
                var moved = here.MovedTo(cell);
                if (hidden is { } hh) moved.DmOnly = hh;
                doc.Pawns[cell] = moved;
                return moved.Id;
            }
        }
        if (doc.Pawns.ContainsKey(cell)) Fail($"a pawn already stands on {x},{y}");
        var p = new Pawn { Cell = cell, TemplateId = template, DmOnly = hidden ?? !t.Hero };
        doc.PlacePawn(p);
        return p.Id;
    }

    /// heroes placed in this build: the host takes their copies off every other map
    public HashSet<string> HeroesPlaced { get; } = new();

    /// moves the pawn with that id on this map to (x, y), everything else about
    /// it kept. false when there is no such pawn here
    public bool MovePawn(string id, int x, int y)
    {
        Coord(x, y);
        var p = doc.Pawns.Values.FirstOrDefault(q => q.Id == id);
        if (p is null) return false;
        var to = new CellKey(x, y);
        if (p.Cell == to) return true;
        if (doc.Pawns.ContainsKey(to)) Fail($"a pawn already stands on {x},{y}");
        doc.Pawns.Remove(p.Cell);
        doc.Pawns[to] = p.MovedTo(to);
        return true;
    }

    /// removes the label, object, image or pawn with that id
    public bool Remove(string id)
    {
        if (id.Length == 0) return false;
        if (doc.Labels.RemoveAll(l => l.Id == id) > 0) return true;
        if (doc.Objects.RemoveAll(o => o.Id == id) > 0) return true;
        if (doc.Images.RemoveAll(i => i.Id == id) > 0) return true;
        var pawn = doc.Pawns.FirstOrDefault(p => p.Value.Id == id);
        if (pawn.Value is not null) { doc.Pawns.Remove(pawn.Key); return true; }
        return false;
    }

    // ---- stamping: copy and paste from a map ----

    /// copies the rectangle [x0,y0]-[x1,y1] of the map with key source (this
    /// map too) and pastes it with its top-left on (x, y), like copy and paste:
    /// floor, walls, doors, stairs, labels, objects, images and pawns, hidden
    /// flags kept. mirror "x" flips left and right, "y" top and bottom, before
    /// turning clockwise by rotate degrees (0, 90, 180, 270). heroes are refused
    public void Stamp(string source, int x0, int y0, int x1, int y1, int x, int y, int rotate, string? mirror) =>
        Stamp(source, x0, y0, x1, y1, null, x, y, rotate, mirror);

    /// Stamp of only some cells (a room): what stands on them and the walls
    /// and doors on their edges, nothing of the neighbours. (x, y) is where
    /// the top-left of the cells' bounding box goes
    public void StampCells(string source, IReadOnlyCollection<CellKey> cells, int x, int y, int rotate, string? mirror)
    {
        if (cells.Count == 0) Fail("no cells to copy");
        Stamp(source, cells.Min(c => c.X), cells.Min(c => c.Y), cells.Max(c => c.X), cells.Max(c => c.Y), cells.ToHashSet(), x, y, rotate, mirror);
    }

    /// the cells of the room around (x, y) on the map with key source (none
    /// when that cell is not floor)
    public IReadOnlyCollection<CellKey> RoomOn(string source, int x, int y)
    {
        var src = mapByKey?.Invoke(source) ?? Fail<MapDocument>($"no map with the id \"{source}\" (dm.maps.list gives them)");
        var c = new CellKey(x, y);
        if (!src.IsFloorCell(c)) Fail($"{x},{y} is not floor on that map, so there is no room there");
        return src.RevealRoomCells(c);
    }

    // a snapshot cut down to some cells: floor, stairs, pawns and labels on
    // them, objects and images wholly on them, walls and doors on their edges,
    // angled walls through them, polygon floors under them
    private static MapDocument.RegionSnapshot OnlyCells(MapDocument.RegionSnapshot snap, HashSet<CellKey> keep)
    {
        bool EdgeKept(EdgeKey e) => keep.Contains(e.Cell) || keep.Contains(e.NeighborCell());
        bool RectKept(int x, int y, int w, int h)
        {
            for (int i = x; i < x + w; i++)
                for (int j = y; j < y + h; j++)
                    if (!keep.Contains(new CellKey(i, j))) return false;
            return true;
        }
        var s = new MapDocument.RegionSnapshot { OriginX = snap.OriginX, OriginY = snap.OriginY };
        foreach (var c in snap.Cells) if (keep.Contains(c)) s.Cells.Add(c);
        foreach (var (e, w) in snap.Walls) if (EdgeKept(e)) s.Walls[e] = w;
        foreach (var (e, d) in snap.Doors) if (EdgeKept(e)) s.Doors[e] = d;
        foreach (var (c, st) in snap.Stairs) if (keep.Contains(c)) s.Stairs[c] = st;
        foreach (var l in snap.Labels) if (keep.Contains(l.Cell)) s.Labels.Add(l);
        foreach (var p in snap.Pawns) if (keep.Contains(p.Cell)) s.Pawns.Add(p);
        foreach (var o in snap.Objects) if (RectKept(o.X, o.Y, o.W, o.H)) s.Objects.Add(o);
        foreach (var im in snap.Images) if (RectKept(im.X, im.Y, im.W, im.H)) s.Images.Add(im);
        foreach (var w in snap.AngledWalls)
        {
            if (!keep.Any(c => MapDocument.AngledWallIntersectsRect(w, c.X, c.Y, c.X, c.Y))) continue;
            s.AngledWalls.Add(w);
            if (snap.AngledDoors.TryGetValue(w, out var ds)) s.AngledDoors[w] = ds;
        }
        foreach (var (k, d) in snap.VertexDoors)
            if (MapDocument.VertexStraddles(k).Any(EdgeKept)) s.VertexDoors[k] = d;
        foreach (var fr in snap.FloodRegions)
            if (keep.Any(c => MapDocument.PointInRings(c.X + 0.5, c.Y + 0.5, fr.Rings))) s.FloodRegions.Add(fr);
        return s;
    }

    private void Stamp(string source, int x0, int y0, int x1, int y1, HashSet<CellKey>? only, int x, int y, int rotate, string? mirror)
    {
        var src = mapByKey?.Invoke(source) ?? Fail<MapDocument>($"no map with the id \"{source}\" (dm.maps.list gives them)");
        var r = Rect(x0, y0, x1, y1);
        Coord(x, y);
        if (rotate % 90 != 0) Fail("rotate is 0, 90, 180 or 270 (degrees clockwise)");
        bool? vertical = mirror switch
        {
            null or "" => null, "x" => false, "y" => true,
            _ => Fail<bool?>($"mirror is \"x\" (left and right) or \"y\" (top and bottom), not \"{mirror}\""),
        };
        var snap = src.CaptureRegion(r.x0, r.y0, r.x1, r.y1);
        if (only is not null) snap = OnlyCells(snap, only);
        foreach (var p in snap.Pawns)
            if (pawnTypes.FirstOrDefault(t => t.Id == p.TemplateId) is { Hero: true } h)
                Fail($"the area holds {h.Name}, a hero: addons can not copy heroes");
        if (vertical is { } v) snap = MapDocument.Mirror(snap, v, r.x0, r.y0, r.x1, r.y1);
        int turns = ((-rotate / 90) % 4 + 4) % 4; // Rotate turns counterclockwise
        snap = MapDocument.Rotate(snap, turns);
        // where the rectangle went: the same turn applied to its corners
        (int, int) Turned(int cx, int cy)
        {
            int dx = cx - r.x0, dy = cy - r.y0;
            for (int i = 0; i < turns; i++) (dx, dy) = (dy, -dx - 1);
            return (r.x0 + dx, r.y0 + dy);
        }
        var (ax, ay) = Turned(r.x0, r.y0);
        var (bx, by) = Turned(r.x1, r.y1);
        int ox = x - Math.Min(ax, bx), oy = y - Math.Min(ay, by);
        foreach (var p in snap.Pawns)
        {
            var at = new CellKey(p.Cell.X + ox, p.Cell.Y + oy);
            if (doc.Pawns.ContainsKey(at)) Fail($"a pawn already stands on {at.X},{at.Y}");
        }
        doc.PasteRegion(snap, snap.OriginX + ox, snap.OriginY + oy);
    }

    // ---- the addon's own data on this map, in the same step ----

    /// a copy of the building addon's data on this map (empty when none)
    public System.Text.Json.Nodes.JsonObject Data() =>
        addonId is not null && doc.PluginData.TryGetValue(addonId, out var d) ? (System.Text.Json.Nodes.JsonObject)d.DeepClone() : new();

    /// replaces the building addon's data on this map (empty removes it)
    /// sight fog on this map: players see what their heroes see out to
    /// radiusFeet (0: walls only), each player only their own heroes' when
    /// ownView. off: null. picture maps have none
    public void Fog(bool on, int radiusFeet, bool ownView)
    {
        if (doc.Backdrop is not null) Fail("picture maps have no sight fog");
        doc.Fog = on ? new SightFogSettings { RadiusFeet = Math.Clamp(radiusFeet, 0, SightFogSettings.MaxFeet), Shared = !ownView } : null;
    }

    public void SetData(System.Text.Json.Nodes.JsonObject data)
    {
        if (addonId is null) Fail("this build can not keep addon data");
        if (data.Count == 0) doc.PluginData.Remove(addonId!);
        else doc.PluginData[addonId!] = data;
    }

    // ---- the eraser ----

    public static readonly string[] EraseKinds = { "floor", "walls", "stairs", "labels", "pawns", "objects", "images" };

    /// the eraser over a rectangle, only the kinds given (null: all). fixWalls
    /// walls the floor left at the rectangle's edge (as the delete key does)
    public void Erase(int x0, int y0, int x1, int y1, IReadOnlyCollection<string>? kinds, bool fixWalls)
    {
        var r = Rect(x0, y0, x1, y1);
        bool K(string k) => kinds is null || kinds.Contains(k);
        for (int x = r.x0; x <= r.x1; x++)
            for (int y = r.y0; y <= r.y1; y++)
            {
                var c = new CellKey(x, y);
                if (K("floor")) doc.Cells.Remove(c);
                if (K("stairs")) doc.Stairs.Remove(c);
                if (K("pawns")) doc.Pawns.Remove(c);
                if (K("labels")) doc.Labels.RemoveAll(l => l.Covers(c));
                if (K("walls"))
                    foreach (var side in new[] { Side.North, Side.East, Side.South, Side.West })
                        doc.SetWall(new EdgeKey(c, side), false);
            }
        if (K("walls"))
        {
            foreach (var w in doc.AngledWalls.Where(w => MapDocument.AngledWallIntersectsRect(w, r.x0, r.y0, r.x1, r.y1)).ToList())
                doc.AngledDoors.Remove(w);
            doc.AngledWalls.RemoveAll(w => MapDocument.AngledWallIntersectsRect(w, r.x0, r.y0, r.x1, r.y1));
        }
        // polygon and floor tool fills lose the rectangle, the rest stays
        if (K("floor")) doc.SubtractFloorRect(r.x0, r.y0, r.x1, r.y1);
        if (K("objects")) doc.Objects.RemoveAll(o => o.Touches(r.x0, r.y0, r.x1, r.y1));
        if (K("images")) doc.Images.RemoveAll(o => o.Touches(r.x0, r.y0, r.x1, r.y1));
        if (fixWalls && K("floor")) doc.RebuildRoomBoundaryWalls(r.x0, r.y0, r.x1, r.y1);
    }

    // ---- reveal ----

    /// shows or hides cells to players. drawn maps: only floor is revealed;
    /// picture maps: the cells' squares of the picture. how many cells it got
    public int Reveal(IReadOnlyCollection<CellKey> cells, bool show)
    {
        foreach (var c in cells) Coord(c.X, c.Y);
        if (doc.Backdrop is { } b)
        {
            if (cells.Count == 0) return 0;
            doc.PictureReveal.Add(RevealOp.Cells(show ? RevealMode.Reveal : RevealMode.Hide, b, cells));
            return cells.Count;
        }
        return doc.SetRevealed(cells, show);
    }
}
