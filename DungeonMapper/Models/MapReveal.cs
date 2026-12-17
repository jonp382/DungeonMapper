using System;
using System.Collections.Generic;
using System.Linq;

namespace DungeonMapper.Models;

/// which kinds of items the reveal tool's item mode touches
[Flags]
public enum RevealItems { None = 0, Labels = 1, Doors = 2, Objects = 4, Pawns = 8, Images = 16, All = Labels | Doors | Objects | Pawns | Images }

// multiplayer reveal state (see Agent.md "Multiplayer Design"). Revealed is a
// mask of cells the DM has shown to players; DmOnly on labels, doors, objects
// and pawns hides an item even on revealed cells. both are DM edits: saved
// with the map and undoable.
public sealed partial class MapDocument
{
    /// a cell with any floor: a room cell, or a cell a flood region floor
    /// covers at its center or near a corner (diagonal cut cells)
    public bool IsFloorCell(CellKey c)
    {
        if (Cells.Contains(c)) return true;
        if (FloodRegions.Count == 0) return false;
        foreach (var (fx, fy) in new[] { (0.5, 0.5), (0.1, 0.1), (0.9, 0.1), (0.1, 0.9), (0.9, 0.9) })
            if (FloorAt(c.X + fx, c.Y + fy)) return true;
        return false;
    }

    /// every cell with floor: room cells plus the cells flood floors cover
    public HashSet<CellKey> FloorCells()
    {
        var all = new HashSet<CellKey>(Cells);
        foreach (var fr in FloodRegions)
        {
            var (minX, minY, maxX, maxY) = fr.Bounds();
            for (int y = (int)Math.Floor(minY); y < (int)Math.Ceiling(maxY); y++)
                for (int x = (int)Math.Floor(minX); x < (int)Math.Ceiling(maxX); x++)
                {
                    var c = new CellKey(x, y);
                    if (!all.Contains(c) && IsFloorCell(c)) all.Add(c);
                }
        }
        return all;
    }

    /// shows or hides cells. only floor cells are revealed, any cell can be
    /// hidden. returns how many changed
    public int SetRevealed(IEnumerable<CellKey> cells, bool show)
    {
        int n = 0;
        foreach (var c in cells)
            if (show ? IsFloorCell(c) && Revealed.Add(c) : Revealed.Remove(c)) n++;
        return n;
    }

    /// the room around a cell for "reveal room": room cells up to the walls
    /// (doors count as walls), or the floor cells of the flood floor under it
    public HashSet<CellKey> RevealRoomCells(CellKey start)
    {
        if (Cells.Contains(start)) return RoomAround(start);
        var room = new HashSet<CellKey>();
        foreach (var fr in FloodRegions)
        {
            if (!PointInRings(start.X + 0.5, start.Y + 0.5, fr.Rings)) continue;
            var (minX, minY, maxX, maxY) = fr.Bounds();
            for (int y = (int)Math.Floor(minY); y < (int)Math.Ceiling(maxY); y++)
                for (int x = (int)Math.Floor(minX); x < (int)Math.Ceiling(maxX); x++)
                {
                    var c = new CellKey(x, y);
                    foreach (var (fx, fy) in new[] { (0.5, 0.5), (0.1, 0.1), (0.9, 0.1), (0.1, 0.9), (0.9, 0.9) })
                        if (PointInRings(c.X + fx, c.Y + fy, fr.Rings)) { room.Add(c); break; }
                }
        }
        return room;
    }

    /// the world point a door on an angled wall sits at
    public static (double x, double y) AngledDoorPoint(AngledWall w, AngledDoor d)
    {
        double dx = w.Bx - w.Ax, dy = w.By - w.Ay;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len <= 0) return (w.Ax, w.Ay);
        return (w.Ax + dx * d.T / len, w.Ay + dy * d.T / len);
    }

    /// every item of the chosen kinds touching the cell rect [x0,y0]-[x1,y1]
    /// (inclusive). doors touch when a cell on either side of their edge is in
    /// the rect, vertex and angled doors when their point is on or in it
    public List<object> ItemsIn(int x0, int y0, int x1, int y1, RevealItems kinds)
    {
        bool In(CellKey c) => c.X >= x0 && c.X <= x1 && c.Y >= y0 && c.Y <= y1;
        bool PtIn(double x, double y) => x >= x0 && x <= x1 + 1 && y >= y0 && y <= y1 + 1;
        var list = new List<object>();
        if (kinds.HasFlag(RevealItems.Labels))
            foreach (var l in Labels)
                if (l.Cell.X <= x1 && l.Cell.X + l.W - 1 >= x0 && l.Cell.Y <= y1 && l.Cell.Y + l.H - 1 >= y0) list.Add(l);
        if (kinds.HasFlag(RevealItems.Doors))
        {
            foreach (var (e, d) in Doors) if (In(e.Cell) || In(e.NeighborCell())) list.Add(d);
            foreach (var (k, d) in VertexDoors) if (PtIn(k.X, k.Y)) list.Add(d);
            foreach (var (w, doors) in AngledDoors)
                foreach (var d in doors)
                {
                    var (px, py) = AngledDoorPoint(w, d);
                    if (PtIn(px, py)) list.Add(d);
                }
        }
        if (kinds.HasFlag(RevealItems.Objects))
            foreach (var o in Objects) if (o.Touches(x0, y0, x1, y1)) list.Add(o);
        if (kinds.HasFlag(RevealItems.Images))
            foreach (var im in Images) if (im.Touches(x0, y0, x1, y1)) list.Add(im);
        if (kinds.HasFlag(RevealItems.Pawns))
            foreach (var (c, p) in Pawns) if (In(c)) list.Add(p);
        return list;
    }

    /// every item on the given cells (an area of any shape): pawns on them,
    /// labels, objects and images covering one, doors with a cell on either
    /// side of their edge in it, vertex and angled doors whose point is in or
    /// on one of the cells
    public List<object> ItemsOnCells(IEnumerable<CellKey> cells)
    {
        var set = cells as IReadOnlySet<CellKey> ?? cells.ToHashSet();
        var list = new List<object>();
        if (set.Count == 0) return list;
        bool Covers(int x, int y, int w, int h)
        {
            for (int yy = y; yy < y + h; yy++)
                for (int xx = x; xx < x + w; xx++)
                    if (set.Contains(new CellKey(xx, yy))) return true;
            return false;
        }
        bool PtOn(double x, double y)
        {
            // a point on a cell's edge or corner touches every cell around it
            int fx = (int)Math.Floor(x), fy = (int)Math.Floor(y);
            for (int dy = -1; dy <= 0; dy++)
                for (int dx = -1; dx <= 0; dx++)
                {
                    int cx = fx + dx, cy = fy + dy;
                    if (x >= cx && x <= cx + 1 && y >= cy && y <= cy + 1 && set.Contains(new CellKey(cx, cy))) return true;
                }
            return set.Contains(new CellKey(fx, fy));
        }
        foreach (var (c, p) in Pawns) if (set.Contains(c)) list.Add(p);
        foreach (var o in Objects) if (Covers(o.X, o.Y, o.W, o.H)) list.Add(o);
        foreach (var (e, d) in Doors) if (set.Contains(e.Cell) || set.Contains(e.NeighborCell())) list.Add(d);
        foreach (var (k, d) in VertexDoors) if (PtOn(k.X, k.Y)) list.Add(d);
        foreach (var (w, doors) in AngledDoors)
            foreach (var d in doors)
            {
                var (px, py) = AngledDoorPoint(w, d);
                if (PtOn(px, py)) list.Add(d);
            }
        foreach (var l in Labels) if (Covers(l.Cell.X, l.Cell.Y, l.W, l.H)) list.Add(l);
        foreach (var im in Images) if (Covers(im.X, im.Y, im.W, im.H)) list.Add(im);
        return list;
    }

    /// every item with a DM only flag (the manage reveal dialog, whole map
    /// reveal): pawns, objects, doors of all three kinds, labels, images
    public List<object> RevealableItems()
    {
        var list = new List<object>();
        list.AddRange(Pawns.Values);
        list.AddRange(Objects);
        list.AddRange(Doors.Values);
        list.AddRange(VertexDoors.Values);
        foreach (var doors in AngledDoors.Values) list.AddRange(doors);
        list.AddRange(Labels);
        list.AddRange(Images);
        return list;
    }

    /// the cells players see (revealed floor; on a picture map the cells whose
    /// center is revealed), as PlayerView counts them for the items on them
    public HashSet<CellKey> PlayerShownCells()
    {
        var shown = new HashSet<CellKey>(Revealed.Where(IsFloorCell));
        if (Backdrop is { } b) shown.UnionWith(PlayerView.PictureShownCells(this, b));
        return shown;
    }

    /// whether the area under an item lets players see it (its flag aside),
    /// by PlayerView's rules: images and player-made labels need no area
    public bool AreaShows(object item, IReadOnlySet<CellKey> shown)
    {
        bool Covers(int x, int y, int w, int h)
        {
            for (int yy = y; yy < y + h; yy++)
                for (int xx = x; xx < x + w; xx++)
                    if (shown.Contains(new CellKey(xx, yy))) return true;
            return false;
        }
        bool Around(double x, double y)
        {
            int fx = (int)Math.Floor(x), fy = (int)Math.Floor(y);
            for (int dy = -1; dy <= 0; dy++)
                for (int dx = -1; dx <= 0; dx++)
                {
                    int cx = fx + dx, cy = fy + dy;
                    if (x >= cx && x <= cx + 1 && y >= cy && y <= cy + 1 && shown.Contains(new CellKey(cx, cy))) return true;
                }
            return false;
        }
        switch (item)
        {
            case Pawn p: return shown.Contains(p.Cell);
            case MapObject o: return Covers(o.X, o.Y, o.W, o.H);
            case MapLabel l: return l.CreatedBy is not null || Covers(l.Cell.X, l.Cell.Y, l.W, l.H);
            case MapImage: return true;
            case Door d:
                foreach (var (e, dd) in Doors)
                    if (ReferenceEquals(dd, d)) return shown.Contains(e.Cell) || shown.Contains(e.NeighborCell());
                return false;
            case VertexDoor vd:
                foreach (var (k, dd) in VertexDoors)
                    if (ReferenceEquals(dd, vd)) return VertexStraddles(k).Any(e => shown.Contains(e.Cell) || shown.Contains(e.NeighborCell()));
                return false;
            case AngledDoor ad:
                foreach (var (w, doors) in AngledDoors)
                    if (doors.Contains(ad)) { var (x, y) = AngledDoorPoint(w, ad); return Around(x, y); }
                return false;
        }
        return false;
    }

    // ---- prepared regions on both map kinds (reveal overhaul step 3) ----
    // a region's outline is in picture pixels on a picture map and in grid
    // points (cell corners) on a drawn map; a map never changes kind

    /// a drawn map's region: the floor cells whose center is inside it
    public List<CellKey> RegionFloorCells(RevealRegion r)
    {
        var list = new List<CellKey>();
        if (r.Ring.Count < 3) return list;
        var b = r.Bounds;
        for (int y = (int)Math.Floor(b.Y); y < (int)Math.Ceiling(b.Y + b.H); y++)
            for (int x = (int)Math.Floor(b.X); x < (int)Math.Ceiling(b.X + b.W); x++)
            {
                var c = new CellKey(x, y);
                if (r.Contains(new Pt(x + 0.5, y + 0.5)) && IsFloorCell(c)) list.Add(c);
            }
        return list;
    }

    /// how much of a region players see, on either map kind
    public RegionShown RegionShownOf(RevealRegion r)
    {
        if (Backdrop is not null) return RegionState.Of(r, PictureReveal);
        var cells = RegionFloorCells(r);
        int shown = cells.Count(Revealed.Contains);
        return cells.Count == 0 || shown == 0 ? RegionShown.Hidden : shown == cells.Count ? RegionShown.Shown : RegionShown.Partly;
    }

    /// the outline of a set of cells in grid points, as one ring: the outer
    /// boundary (holes inside are left out), corners only (no points along
    /// a straight side). null for no cells
    public static List<Pt>? OutlineOf(IReadOnlyCollection<CellKey> cells)
    {
        if (cells.Count == 0) return null;
        var set = cells as IReadOnlySet<CellKey> ?? cells.ToHashSet();
        // the boundary as directed unit edges, the cells on their right
        // (clockwise with y down), from corner to corner
        var next = new Dictionary<(int x, int y), List<(int x, int y)>>();
        void Edge((int, int) a, (int, int) b)
        {
            if (!next.TryGetValue(a, out var l)) next[a] = l = new();
            l.Add(b);
        }
        foreach (var c in set)
        {
            int x = c.X, y = c.Y;
            if (!set.Contains(new CellKey(x, y - 1))) Edge((x, y), (x + 1, y));
            if (!set.Contains(new CellKey(x + 1, y))) Edge((x + 1, y), (x + 1, y + 1));
            if (!set.Contains(new CellKey(x, y + 1))) Edge((x + 1, y + 1), (x, y + 1));
            if (!set.Contains(new CellKey(x - 1, y))) Edge((x, y + 1), (x, y));
        }
        // chain the edges into loops; the outer one has the largest area
        List<(int x, int y)>? best = null;
        double bestArea = 0;
        while (next.Count > 0)
        {
            var start = next.Keys.OrderBy(k => k.y).ThenBy(k => k.x).First();
            var loop = new List<(int x, int y)>();
            var at = start;
            (int x, int y)? from = null;
            while (next.TryGetValue(at, out var outs) && outs.Count > 0)
            {
                // two ways out of one corner (cells touching at a corner): keep
                // turning right, so each loop stays simple
                var pick = outs[0];
                if (outs.Count > 1 && from is { } f)
                {
                    var (dx, dy) = (at.x - f.x, at.y - f.y);
                    var right = (at.x - dy, at.y + dx);
                    pick = outs.Contains(right) ? right : outs[0];
                }
                outs.Remove(pick);
                if (outs.Count == 0) next.Remove(at);
                loop.Add(at);
                from = at;
                at = pick;
                if (at == start) break;
            }
            double area = 0;
            for (int i = 0; i < loop.Count; i++)
            {
                var (ax, ay) = loop[i];
                var (bx, by) = loop[(i + 1) % loop.Count];
                area += ax * by - bx * ay;
            }
            if (Math.Abs(area) > bestArea) { bestArea = Math.Abs(area); best = loop; }
        }
        if (best is null || best.Count < 3) return null;
        // corners only: drop points in the middle of a straight run
        var ring = new List<Pt>();
        for (int i = 0; i < best.Count; i++)
        {
            var p = best[(i + best.Count - 1) % best.Count];
            var c = best[i];
            var n = best[(i + 1) % best.Count];
            if ((c.x - p.x) * (n.y - c.y) - (c.y - p.y) * (n.x - c.x) != 0) ring.Add(new Pt(c.x, c.y));
        }
        return ring.Count >= 3 ? ring : null;
    }

    public static bool IsDmOnly(object item) => item switch
    {
        MapLabel l => l.DmOnly, IDoorConfig d => d.DmOnly, MapObject o => o.DmOnly, Pawn p => p.DmOnly, MapImage im => im.DmOnly, _ => false,
    };

    public static void SetDmOnly(object item, bool dmOnly)
    {
        switch (item)
        {
            case MapLabel l: l.DmOnly = dmOnly; break;
            case IDoorConfig d: d.DmOnly = dmOnly; break;
            case MapObject o: o.DmOnly = dmOnly; break;
            case Pawn p: p.DmOnly = dmOnly; break;
            case MapImage im: im.DmOnly = dmOnly; break;
        }
    }

    /// marks the items of the chosen kinds in the rect as DM-only or visible.
    /// returns how many changed
    public int SetDmOnly(int x0, int y0, int x1, int y1, RevealItems kinds, bool dmOnly)
    {
        int n = 0;
        foreach (var item in ItemsIn(x0, y0, x1, y1, kinds))
            if (IsDmOnly(item) != dmOnly) { SetDmOnly(item, dmOnly); n++; }
        return n;
    }

    /// every item of the chosen kinds on the map
    public List<object> AllItems(RevealItems kinds)
    {
        var list = new List<object>();
        if (kinds.HasFlag(RevealItems.Labels)) list.AddRange(Labels);
        if (kinds.HasFlag(RevealItems.Doors))
        {
            list.AddRange(Doors.Values);
            list.AddRange(VertexDoors.Values);
            foreach (var doors in AngledDoors.Values) list.AddRange(doors);
        }
        if (kinds.HasFlag(RevealItems.Objects)) list.AddRange(Objects);
        if (kinds.HasFlag(RevealItems.Images)) list.AddRange(Images);
        if (kinds.HasFlag(RevealItems.Pawns)) list.AddRange(Pawns.Values);
        return list;
    }

    /// DM-only count per kind, for the reveal panel
    public (int labels, int doors, int objects, int pawns, int images) DmOnlyCounts() => (
        AllItems(RevealItems.Labels).Count(IsDmOnly),
        AllItems(RevealItems.Doors).Count(IsDmOnly),
        AllItems(RevealItems.Objects).Count(IsDmOnly),
        AllItems(RevealItems.Pawns).Count(IsDmOnly),
        AllItems(RevealItems.Images).Count(IsDmOnly));
}
