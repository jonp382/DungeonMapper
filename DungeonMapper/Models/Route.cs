using System;
using System.Collections.Generic;

namespace DungeonMapper.Models;

/// one straight piece of a drawn route, in world units (cells). Level is
/// what has been passed by its end: 0 nothing, 1 a closed door or a pawn,
/// 2 a locked door
public readonly record struct RoutePiece(double Ax, double Ay, double Bx, double By, int Level);

/// a route from one cell to another: the cells walked (start first), its
/// length in feet and what it passes
public sealed class RouteResult
{
    public required List<CellKey> Cells;
    public required List<RoutePiece> Pieces;
    public int Feet;
    public int ClosedDoors, LockedDoors, Pawns;
    /// the highest level along it (the label's color)
    public int Level;
}

/// the route preview while a pawn is dragged (see Agent.md "Route Design"):
/// the cheapest walk over cells, read only, pure maths, no drawing.
///  - steps go to the 8 neighbours. both cells must be walkable (the caller
///    decides: floor or picture for the DM, and only cells the players have
///    seen for a player, whose copy of the map holds nothing hidden)
///  - walls, angled walls and the floor's edge block (Sight.Blockers with
///    every door left as a gap). open doors are ignored. closed and locked
///    doors are crossed and counted
///  - a diagonal step may not cut past a corner: no wall, floor edge or door
///    frame may touch the corner it passes, and the two cells beside it must
///    be walkable too
///  - feet: 5 a step. with Pathfinder diagonals the diagonals cost 5, 10, 5,
///    10... counted from the start of the route
///  - the cheapest route avoids locked doors if it can, then is the
///    shortest, then has the fewest closed doors, then the fewest pawns in the
///    way, then keeps closest to the straight line
public static class Route
{
    public const int FeetPerStep = 5;
    // states searched before giving up (a huge picture map)
    public const int MaxStates = 400_000;
    private const double Eps = 1e-6;

    private static readonly (int dx, int dy)[] Dirs =
        { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };

    // a step's outcome: blocked, or what doors it crosses
    private readonly record struct Step(bool Ok, int Closed, int Locked);

    // a closed or locked door's segment
    private readonly record struct DoorSeg(SightSegment S, bool Locked);

    /// what blocks steps on one map, worked out once and reused while the
    /// map stays the same. each step's outcome is kept once asked
    public sealed class Map
    {
        private readonly Func<CellKey, bool> _walkable;
        private readonly List<SightSegment> _walls;
        private readonly List<DoorSeg> _doors;
        // segments by the cells their box touches
        private readonly Dictionary<CellKey, List<int>> _wallCells = new(), _doorCells = new();
        private readonly Dictionary<(CellKey, int), Step> _steps = new();
        private readonly Dictionary<CellKey, bool> _walk = new();

        public Map(MapDocument doc, Func<CellKey, bool> walkable)
        {
            _walkable = walkable;
            // every door a gap: doors are counted, not blocking
            _walls = Sight.Blockers(doc, 0, _ => true);
            _doors = DoorSegments(doc);
            for (int i = 0; i < _walls.Count; i++) Bucket(_wallCells, _walls[i], i);
            for (int i = 0; i < _doors.Count; i++) Bucket(_doorCells, _doors[i].S, i);
        }

        public bool Walkable(CellKey c)
        {
            if (!_walk.TryGetValue(c, out bool w)) _walk[c] = w = _walkable(c);
            return w;
        }

        private static void Bucket(Dictionary<CellKey, List<int>> into, SightSegment s, int i)
        {
            int x0 = (int)Math.Floor(Math.Min(s.Ax, s.Bx) - Eps), x1 = (int)Math.Floor(Math.Max(s.Ax, s.Bx) + Eps);
            int y0 = (int)Math.Floor(Math.Min(s.Ay, s.By) - Eps), y1 = (int)Math.Floor(Math.Max(s.Ay, s.By) + Eps);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var k = new CellKey(x, y);
                    if (!into.TryGetValue(k, out var l)) into[k] = l = new List<int>();
                    l.Add(i);
                }
        }

        // the segments that may touch a step: those of the cells it covers
        private static HashSet<int> Near(Dictionary<CellKey, List<int>> from, CellKey a, int dx, int dy)
        {
            var set = new HashSet<int>();
            void Add(CellKey c) { if (from.TryGetValue(c, out var l)) set.UnionWith(l); }
            Add(a);
            Add(new CellKey(a.X + dx, a.Y + dy));
            if (dx != 0 && dy != 0) { Add(new CellKey(a.X + dx, a.Y)); Add(new CellKey(a.X, a.Y + dy)); }
            return set;
        }

        // direction index d into Dirs
        private Step StepFrom(CellKey a, int d)
        {
            if (_steps.TryGetValue((a, d), out var known)) return known;
            var (dx, dy) = Dirs[d];
            var s = Work(a, dx, dy);
            _steps[(a, d)] = s;
            return s;
        }

        private Step Work(CellKey a, int dx, int dy)
        {
            var b = new CellKey(a.X + dx, a.Y + dy);
            if (!Walkable(b)) return default;
            bool diagonal = dx != 0 && dy != 0;
            if (diagonal && (!Walkable(new CellKey(a.X + dx, a.Y)) || !Walkable(new CellKey(a.X, a.Y + dy)))) return default;
            double ax = a.X + 0.5, ay = a.Y + 0.5, bx = b.X + 0.5, by = b.Y + 0.5;
            foreach (int i in Near(_wallCells, a, dx, dy))
            {
                if (Contact(ax, ay, bx, by, _walls[i]) is not double u) continue;
                // a straight step may pass a wall's very end (half a vertex
                // door's wall); a diagonal may not touch a wall at all
                if (diagonal || !AtEnd(u, _walls[i])) return default;
            }
            int closed = 0, locked = 0;
            foreach (int i in Near(_doorCells, a, dx, dy))
            {
                var door = _doors[i];
                if (Contact(ax, ay, bx, by, door.S) is not double u) continue;
                // a diagonal past a door's frame (its end) cuts the corner
                if (diagonal && AtEnd(u, door.S)) return default;
                if (door.Locked) locked++; else closed++;
            }
            return new Step(true, closed, locked);
        }

        /// the outcome of one step from a (dx, dy each -1, 0 or 1): null when
        /// it is blocked, else the closed and locked doors it crosses
        public (int closed, int locked)? Try(CellKey a, int dx, int dy)
        {
            int d = Array.IndexOf(Dirs, (dx, dy));
            if (d < 0) return null;
            var s = StepFrom(a, d);
            return s.Ok ? (s.Closed, s.Locked) : null;
        }

        /// the cheapest route from one cell to another, or null when there is
        /// none. pawns: cells holding a pawn (the moving one and the target
        /// left out by the caller or here). pathfinder: 5 / 10 diagonals
        public RouteResult? Find(CellKey from, CellKey to, ISet<CellKey>? pawns, bool pathfinder)
        {
            if (from == to || !Walkable(to)) return null;
            double lx = to.X - from.X, ly = to.Y - from.Y, ll = Math.Sqrt(lx * lx + ly * ly);
            // how far a cell's center is from the straight line (the last tie break)
            double Off(CellKey c)
            {
                double px = c.X - from.X, py = c.Y - from.Y;
                double t = Math.Clamp((px * lx + py * ly) / (ll * ll), 0, 1);
                double qx = px - lx * t, qy = py - ly * t;
                return Math.Sqrt(qx * qx + qy * qy);
            }

            // a state is a cell and, with pathfinder diagonals, whether the
            // next diagonal costs 10
            var best = new Dictionary<(CellKey, bool), Cost>();
            var back = new Dictionary<(CellKey, bool), (CellKey, bool)>();
            var queue = new PriorityQueue<(CellKey c, bool odd), Cost>();
            var start = (from, false);
            best[start] = default;
            queue.Enqueue(start, default);
            (CellKey, bool)? end = null;
            int popped = 0;
            while (queue.TryDequeue(out var st, out var cost))
            {
                if (best.TryGetValue(st, out var known) && known.CompareTo(cost) < 0) continue;
                if (st.c == to) { end = st; break; }
                if (++popped > MaxStates) return null;
                for (int d = 0; d < Dirs.Length; d++)
                {
                    var s = StepFrom(st.c, d);
                    if (!s.Ok) continue;
                    var (dx, dy) = Dirs[d];
                    var nc = new CellKey(st.c.X + dx, st.c.Y + dy);
                    bool diagonal = dx != 0 && dy != 0;
                    int feet = diagonal && pathfinder && st.odd ? 2 * FeetPerStep : FeetPerStep;
                    bool odd = pathfinder && (diagonal ? !st.odd : st.odd);
                    int pawn = nc != to && pawns is not null && pawns.Contains(nc) ? 1 : 0;
                    var next = new Cost(cost.Locked + s.Locked, cost.Feet + feet, cost.Closed + s.Closed, cost.Pawns + pawn, cost.Off + Off(nc));
                    var ns = (nc, odd);
                    if (best.TryGetValue(ns, out var had) && had.CompareTo(next) <= 0) continue;
                    best[ns] = next;
                    back[ns] = st;
                    queue.Enqueue(ns, next);
                }
            }
            if (end is not { } last) return null;

            var states = new List<(CellKey c, bool odd)> { last };
            while (states[^1] != start) states.Add(back[states[^1]]);
            states.Reverse();
            var cells = states.ConvertAll(s => s.c);
            var total = best[last];
            return Describe(cells, pawns, total.Feet);
        }

        // the drawn pieces and counts of a route: the line changes color at a
        // door (the middle of the step that crosses it) or a pawn's center
        private RouteResult Describe(List<CellKey> cells, ISet<CellKey>? pawns, int feet)
        {
            var pieces = new List<RoutePiece>();
            int level = 0, closed = 0, locked = 0, pawnCount = 0;
            for (int i = 0; i + 1 < cells.Count; i++)
            {
                var a = cells[i];
                if (i > 0 && pawns is not null && pawns.Contains(a)) { pawnCount++; level = Math.Max(level, 1); }
                var b = cells[i + 1];
                var step = Try(a, b.X - a.X, b.Y - a.Y) ?? (0, 0);
                double ax = a.X + 0.5, ay = a.Y + 0.5, bx = b.X + 0.5, by = b.Y + 0.5;
                if (step.closed + step.locked == 0) { pieces.Add(new RoutePiece(ax, ay, bx, by, level)); continue; }
                double mx = (ax + bx) / 2, my = (ay + by) / 2;
                pieces.Add(new RoutePiece(ax, ay, mx, my, level));
                closed += step.closed;
                locked += step.locked;
                level = Math.Max(level, step.locked > 0 ? 2 : 1);
                pieces.Add(new RoutePiece(mx, my, bx, by, level));
            }
            return new RouteResult { Cells = cells, Pieces = pieces, Feet = feet, ClosedDoors = closed, LockedDoors = locked, Pawns = pawnCount, Level = level };
        }
    }

    // compared in order: locked doors, feet, closed doors, pawns, distance
    // from the straight line
    private readonly record struct Cost(int Locked, int Feet, int Closed, int Pawns, double Off) : IComparable<Cost>
    {
        public int CompareTo(Cost o)
        {
            int c = Locked.CompareTo(o.Locked);
            if (c == 0) c = Feet.CompareTo(o.Feet);
            if (c == 0) c = Closed.CompareTo(o.Closed);
            if (c == 0) c = Pawns.CompareTo(o.Pawns);
            if (c == 0 && Math.Abs(Off - o.Off) > 1e-9) c = Off.CompareTo(o.Off);
            return c;
        }
    }

    /// every closed or locked door as a segment: edge doors, vertex doors
    /// (half a cell either side of their vertex) and angled doors (one cell
    /// wide at their place on the wall)
    private static List<DoorSeg> DoorSegments(MapDocument d)
    {
        var list = new List<DoorSeg>();
        foreach (var (key, door) in d.Doors)
        {
            if (door.State == DoorState.Open || !d.Walls.TryGetValue(key, out bool on) || !on) continue;
            int x = key.Cell.X, y = key.Cell.Y;
            var s = key.Side == Side.North ? new SightSegment(x, y, x + 1, y) : new SightSegment(x + 1, y, x + 1, y + 1);
            list.Add(new DoorSeg(s, door.State == DoorState.Locked));
        }
        foreach (var (k, door) in d.VertexDoors)
        {
            if (door.State == DoorState.Open) continue;
            var s = k.Horizontal ? new SightSegment(k.X - 0.5, k.Y, k.X + 0.5, k.Y) : new SightSegment(k.X, k.Y - 0.5, k.X, k.Y + 0.5);
            list.Add(new DoorSeg(s, door.State == DoorState.Locked));
        }
        foreach (var w in d.AngledWalls)
        {
            double dx = w.Bx - w.Ax, dy = w.By - w.Ay, len = Math.Sqrt(dx * dx + dy * dy);
            if (len < Eps) continue;
            foreach (var door in d.GetAngledDoors(w))
            {
                if (door.State == DoorState.Open) continue;
                double lo = Math.Max(0, door.T - 0.5), hi = Math.Min(len, door.T + 0.5);
                var s = new SightSegment(w.Ax + dx * lo / len, w.Ay + dy * lo / len, w.Ax + dx * hi / len, w.Ay + dy * hi / len);
                list.Add(new DoorSeg(s, door.State == DoorState.Locked));
            }
        }
        return list;
    }

    // where the step (a to b) touches segment s, as a fraction along s; null
    // when they do not meet. touching counts
    private static double? Contact(double ax, double ay, double bx, double by, SightSegment s)
    {
        double rx = bx - ax, ry = by - ay, sx = s.Bx - s.Ax, sy = s.By - s.Ay;
        double den = rx * sy - ry * sx;
        double qx = s.Ax - ax, qy = s.Ay - ay;
        double rl = Math.Sqrt(rx * rx + ry * ry), sl = Math.Sqrt(sx * sx + sy * sy);
        if (sl < Eps) return Sight.SegmentDistance(s.Ax, s.Ay, ax, ay, bx, by) < Eps ? 0 : null;
        if (Math.Abs(den) > Eps * rl * sl)
        {
            double t = (qx * sy - qy * sx) / den, u = (qx * ry - qy * rx) / den;
            double te = Eps / rl, ue = Eps / sl;
            if (t < -te || t > 1 + te || u < -ue || u > 1 + ue) return null;
            return Math.Clamp(u, 0, 1);
        }
        // parallel: only a segment lying on the step touches it
        if (Sight.SegmentDistance(s.Ax, s.Ay, ax, ay, bx, by) < Eps) return 0;
        if (Sight.SegmentDistance(s.Bx, s.By, ax, ay, bx, by) < Eps) return 1;
        if (Sight.SegmentDistance(ax, ay, s.Ax, s.Ay, s.Bx, s.By) < Eps) return 0.5;
        return null;
    }

    // a fraction along s that is one of its ends
    private static bool AtEnd(double u, SightSegment s)
    {
        double sl = Math.Sqrt((s.Bx - s.Ax) * (s.Bx - s.Ax) + (s.By - s.Ay) * (s.By - s.Ay));
        double e = sl < Eps ? 1 : 1e-5 / sl;
        return u <= e || u >= 1 - e;
    }
}
