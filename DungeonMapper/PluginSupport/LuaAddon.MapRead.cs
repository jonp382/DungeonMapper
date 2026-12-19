using System;
using System.Collections.Generic;
using System.Linq;
using Lua;
using DungeonMapper.Models;

namespace DungeonMapper.PluginSupport;

// dm.map.read and its helpers (addon API 1.3, agent/Agent.md "Core Map API
// Design"): the open map as plain tables. a player's addon reads the
// players' copy the DM's app sent, so nothing hidden can reach it
public sealed partial class LuaAddon
{
    static readonly string[] MapKinds =
    {
        "floor", "floor_shapes", "walls", "doors", "angled_walls", "vertex_doors", "stairs",
        "labels", "objects", "images", "pawns", "revealed", "regions",
    };

    private void AddMapReads(LuaTable map)
    {
        map["kind"] = Fn("kind", ctx => _host.Map is { } d ? ctx.Return(d.Backdrop is null ? "drawn" : "picture") : ctx.Return(LuaValue.Nil));
        map["read"] = Fn("read", ctx =>
        {
            var (area, kinds) = ReadOpts(ctx, 0, "dm.map.read");
            return ctx.Return(_host.Map is { } doc ? ReadMap(doc, area, kinds) : new LuaTable());
        });
        map["bounds"] = Fn("bounds", ctx =>
        {
            // a table that works as dm.map.read's area
            if (_host.Map?.ContentBounds() is not { } b) return ctx.Return(LuaValue.Nil);
            var t = new LuaTable();
            t["x0"] = b.minX; t["y0"] = b.minY; t["x1"] = b.maxX; t["y1"] = b.maxY;
            return ctx.Return(t);
        });
        map["is_floor"] = Fn("is_floor", ctx =>
        {
            var c = CellArg(ctx, 0, "dm.map.is_floor");
            return ctx.Return(_host.Map?.IsFloorCell(c) == true);
        });
        map["wall_at"] = Fn("wall_at", ctx =>
        {
            var e = EdgeArg(ctx, "dm.map.wall_at");
            return ctx.Return(_host.Map?.HasWall(e) == true);
        });
        map["door_at"] = Fn("door_at", ctx =>
        {
            var e = EdgeArg(ctx, "dm.map.door_at");
            return _host.Map?.GetDoor(e) is { } d ? ctx.Return(DoorToLua(EdgeKey.Normalize(e.Cell, e.Side), d)) : ctx.Return(LuaValue.Nil);
        });
        map["room_at"] = Fn("room_at", ctx =>
        {
            var c = CellArg(ctx, 0, "dm.map.room_at");
            var doc = _host.Map;
            if (doc is null || !doc.IsFloorCell(c)) return ctx.Return(new LuaTable());
            return ctx.Return(CellsToLua(Sorted(doc.RevealRoomCells(c))));
        });
        // route and sight (crawl phase 2): an enemy finds its way, a hero
        // spots it. a player's addon gets answers on their copy only
        map["route"] = Fn("route", ctx =>
        {
            var (from, i) = CellAt(ctx, 0, "dm.map.route's from");
            var (to, j) = CellAt(ctx, i, "dm.map.route's to");
            bool pawns = true, pathfinder = false;
            if (ctx.ArgumentCount > j && ctx.GetArgument(j).TryRead<LuaTable>(out var o))
            {
                if (o["pawns"].Type == LuaValueType.Boolean) pawns = o["pawns"].Read<bool>();
                if (o["diagonals"].Type == LuaValueType.String)
                    pathfinder = o["diagonals"].Read<string>() switch
                    {
                        "5-10" => true,
                        "5" => false,
                        var v => throw new DataError($"dm.map.route's diagonals is \"5\" or \"5-10\", not \"{v}\""),
                    };
            }
            if (_host.Map is not { } doc) return ctx.Return(LuaValue.Nil);
            var rm = new Route.Map(doc, c => PlayerPawns.Ground(doc, c));
            HashSet<CellKey>? cells = null;
            if (pawns) { cells = new HashSet<CellKey>(doc.Pawns.Keys); cells.Remove(from); cells.Remove(to); }
            var r = rm.Find(from, to, cells, pathfinder);
            if (r is null) return ctx.Return(LuaValue.Nil);
            var t = new LuaTable();
            t["feet"] = r.Feet;
            t["cells"] = CellsToLua(r.Cells);
            t["closed_doors"] = r.ClosedDoors;
            t["locked_doors"] = r.LockedDoors;
            t["pawns"] = r.Pawns;
            return ctx.Return(t);
        });
        map["sees"] = Fn("sees", ctx =>
        {
            var (a, i) = CellAt(ctx, 0, "dm.map.sees's from");
            var (b, _) = CellAt(ctx, i, "dm.map.sees's to");
            return ctx.Return(_host.Map is { } doc && SightFog.LineClear(doc, a, b, _host.SeeThrough, _host.DoorPad));
        });
        map["seen_from"] = Fn("seen_from", ctx =>
        {
            var (c, i) = CellAt(ctx, 0, "dm.map.seen_from");
            int feet = 0;
            if (ctx.ArgumentCount > i && ctx.GetArgument(i).Type == LuaValueType.Number)
                feet = Math.Clamp((int)ctx.GetArgument(i).Read<double>(), 0, SightFogSettings.MaxFeet);
            if (_host.Map is not { } doc) return ctx.Return(new LuaTable());
            return ctx.Return(CellsToLua(Sorted(SightFog.CellsSeen(doc, c, feet, _host.SeeThrough, _host.DoorPad))));
        });
        map["rooms"] = Fn("rooms", ctx =>
        {
            var list = new LuaTable();
            if (_host.Map is not { } doc) return ctx.Return(list);
            var left = doc.FloorCells();
            int i = 1;
            foreach (var start in Sorted(left.ToList()))
            {
                if (!left.Contains(start)) continue;
                var room = doc.RevealRoomCells(start);
                room.IntersectWith(left);
                room.Add(start);
                left.ExceptWith(room);
                var t = new LuaTable();
                t["cells"] = CellsToLua(Sorted(room));
                t["x0"] = room.Min(c => c.X); t["y0"] = room.Min(c => c.Y);
                t["x1"] = room.Max(c => c.X); t["y1"] = room.Max(c => c.Y);
                list[i++] = t;
            }
            return ctx.Return(list);
        });
    }

    // ---- arguments ----

    private static (Area? area, HashSet<string> kinds) ReadOpts(LuaFunctionExecutionContext ctx, int i, string fn)
    {
        var opts = Arg(ctx, i).Type == LuaValueType.Nil ? null : TableArg(ctx, i, $"{fn}'s options");
        var area = opts is null ? null : AreaOpt(opts);
        var kinds = new HashSet<string>(MapKinds);
        if (opts is not null && opts["kinds"].Type != LuaValueType.Nil)
        {
            if (!opts["kinds"].TryRead<LuaTable>(out var kt)) throw new DataError("kinds must be a list like { \"walls\", \"doors\" }");
            kinds.Clear();
            foreach (var (_, v) in kt)
            {
                var k = v.Type == LuaValueType.String ? v.Read<string>() : "";
                if (!MapKinds.Contains(k)) throw new DataError($"{fn}: no kind \"{k}\" (there are: {string.Join(", ", MapKinds)})");
                kinds.Add(k);
            }
        }
        return (area, kinds);
    }

    private readonly record struct Area(int X0, int Y0, int X1, int Y1)
    {
        public bool Has(CellKey c) => c.X >= X0 && c.X <= X1 && c.Y >= Y0 && c.Y <= Y1;
        public bool Touches(int x, int y, int w, int h) => x <= X1 && x + w - 1 >= X0 && y <= Y1 && y + h - 1 >= Y0;
        // a point in cell corner units (a wall's end, a door's vertex)
        public bool HasPoint(double x, double y) => x >= X0 && x <= X1 + 1 && y >= Y0 && y <= Y1 + 1;
        public bool Overlaps(double minX, double minY, double maxX, double maxY) => minX <= X1 + 1 && maxX >= X0 && minY <= Y1 + 1 && maxY >= Y0;
    }

    private static Area? AreaOpt(LuaTable opts)
    {
        var v = opts["area"];
        if (v.Type == LuaValueType.Nil) return null;
        if (!v.TryRead<LuaTable>(out var t)) throw new DataError("area must be a table { x0, y0, x1, y1 }");
        int N(string k, int i)
        {
            var x = t[k].Type == LuaValueType.Nil ? t[i] : t[k];
            if (x.Type != LuaValueType.Number) throw new DataError("area needs x0, y0, x1 and y1 (cells, both corners inside)");
            return (int)Math.Floor(x.Read<double>());
        }
        int x0 = N("x0", 1), y0 = N("y0", 2), x1 = N("x1", 3), y1 = N("y1", 4);
        return new Area(Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(x0, x1), Math.Max(y0, y1));
    }

    private static int IntArg(LuaFunctionExecutionContext ctx, int i, string what)
    {
        var v = Arg(ctx, i);
        if (v.Type != LuaValueType.Number) throw new DataError($"{what} must be a number");
        return (int)Math.Floor(v.Read<double>());
    }

    private static CellKey CellArg(LuaFunctionExecutionContext ctx, int i, string fn) =>
        new(IntArg(ctx, i, $"{fn}'s x"), IntArg(ctx, i + 1, $"{fn}'s y"));

    // a cell as (x, y) or ({ x, y }) at i, and the argument after it
    private static (CellKey cell, int next) CellAt(LuaFunctionExecutionContext ctx, int i, string fn)
    {
        if (ctx.ArgumentCount > i && ctx.GetArgument(i).TryRead<LuaTable>(out var t))
        {
            if (t["x"].Type != LuaValueType.Number || t["y"].Type != LuaValueType.Number) throw new DataError($"{fn} needs x and y");
            return (new CellKey((int)Math.Floor(t["x"].Read<double>()), (int)Math.Floor(t["y"].Read<double>())), i + 1);
        }
        return (CellArg(ctx, i, fn), i + 2);
    }

    // (x, y, side) or ({ x, y, side }); side "n", "e", "s", "w" (or the whole word)
    private static EdgeKey EdgeArg(LuaFunctionExecutionContext ctx, string fn, int at = 0)
    {
        int x, y;
        string? side;
        if (Arg(ctx, at).TryRead<LuaTable>(out var t))
        {
            if (t["x"].Type != LuaValueType.Number || t["y"].Type != LuaValueType.Number) throw new DataError($"{fn}'s edge needs x and y");
            x = (int)Math.Floor(t["x"].Read<double>()); y = (int)Math.Floor(t["y"].Read<double>());
            side = OptText(t, "side");
        }
        else
        {
            x = IntArg(ctx, at, $"{fn}'s x"); y = IntArg(ctx, at + 1, $"{fn}'s y");
            side = Arg(ctx, at + 2).Type == LuaValueType.String ? Arg(ctx, at + 2).Read<string>() : null;
        }
        var s = SideOf(side) ?? throw new DataError($"{fn}'s side is \"n\", \"e\", \"s\" or \"w\"");
        return new EdgeKey(new CellKey(x, y), s);
    }

    private static Side? SideOf(string? s) => s?.ToLowerInvariant() switch
    {
        "n" or "north" => Side.North,
        "e" or "east" => Side.East,
        "s" or "south" => Side.South,
        "w" or "west" => Side.West,
        _ => null,
    };

    // ---- the map as tables ----

    private static List<CellKey> Sorted(IEnumerable<CellKey> cells) => cells.OrderBy(c => c.Y).ThenBy(c => c.X).ToList();

    private static LuaTable CellsToLua(IEnumerable<CellKey> cells)
    {
        var list = new LuaTable();
        int i = 1;
        foreach (var c in cells)
        {
            var t = new LuaTable();
            t["x"] = c.X; t["y"] = c.Y;
            list[i++] = t;
        }
        return list;
    }

    private static string StateName(DoorState s) => s switch { DoorState.Open => "open", DoorState.Locked => "locked", _ => "closed" };

    private static LuaTable DoorToLua(EdgeKey e, IDoorConfig d)
    {
        var t = new LuaTable();
        t["x"] = e.Cell.X; t["y"] = e.Cell.Y; t["side"] = e.Side == Side.North ? "n" : "e";
        t["type"] = d.Type; t["state"] = StateName(d.State); t["hidden"] = d.DmOnly;
        return t;
    }

    private static LuaTable PawnsToLua(IEnumerable<PawnInfo> pawns)
    {
        var list = new LuaTable();
        int i = 1;
        foreach (var p in pawns)
        {
            var t = new LuaTable();
            t["id"] = p.Id; t["x"] = p.X; t["y"] = p.Y; t["template"] = p.TemplateId; t["name"] = p.Name;
            t["side"] = p.Affiliation; t["hero"] = p.Hero; t["hidden"] = p.Hidden;
            var st = new LuaTable();
            for (int k = 0; k < p.Statuses.Count; k++) st[k + 1] = p.Statuses[k];
            t["statuses"] = st;
            t["numbers"] = NumbersToLua(p);
            list[i++] = t;
        }
        return list;
    }

    private static LuaTable PointsToLua(IEnumerable<(double x, double y)> pts)
    {
        var list = new LuaTable();
        int i = 1;
        foreach (var (x, y) in pts)
        {
            var t = new LuaTable();
            t["x"] = x; t["y"] = y;
            list[i++] = t;
        }
        return list;
    }

    // an edge (normalized: north or east of its cell) is in the area when a
    // cell on either side is
    private static bool EdgeIn(Area? a, EdgeKey e) => a is not { } r || r.Has(e.Cell) || r.Has(e.NeighborCell());

    private LuaTable ReadMap(MapDocument doc, Area? area, HashSet<string> kinds)
    {
        var m = new LuaTable();
        bool In(CellKey c) => area is not { } r || r.Has(c);
        m["kind"] = doc.Backdrop is null ? "drawn" : "picture";
        if (doc.Backdrop is { } bd)
        {
            var (px, py, pw, ph) = bd.WorldRect;
            var pic = new LuaTable();
            pic["x"] = px; pic["y"] = py; pic["w"] = pw; pic["h"] = ph;
            m["picture"] = pic;
        }
        if (kinds.Contains("floor")) m["floor"] = CellsToLua(Sorted(doc.FloorCells().Where(In)));
        if (kinds.Contains("floor_shapes"))
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var fr in doc.FloodRegions)
            {
                var (minX, minY, maxX, maxY) = fr.Bounds();
                if (area is { } r && !r.Overlaps(minX, minY, maxX, maxY)) continue;
                var rings = new LuaTable();
                int k = 1;
                foreach (var ring in fr.Rings) rings[k++] = PointsToLua(ring);
                list[i++] = rings;
            }
            m["floor_shapes"] = list;
        }
        if (kinds.Contains("walls"))
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var (e, on) in doc.Walls.OrderBy(w => w.Key.Cell.Y).ThenBy(w => w.Key.Cell.X).ThenBy(w => w.Key.Side))
            {
                if (!on || !EdgeIn(area, e)) continue;
                var t = new LuaTable();
                t["x"] = e.Cell.X; t["y"] = e.Cell.Y; t["side"] = e.Side == Side.North ? "n" : "e";
                list[i++] = t;
            }
            m["walls"] = list;
        }
        if (kinds.Contains("doors"))
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var (e, d) in doc.Doors.OrderBy(w => w.Key.Cell.Y).ThenBy(w => w.Key.Cell.X).ThenBy(w => w.Key.Side))
                if (EdgeIn(area, e)) list[i++] = DoorToLua(e, d);
            m["doors"] = list;
        }
        if (kinds.Contains("angled_walls"))
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var w in doc.AngledWalls)
            {
                if (area is { } r && !r.Overlaps(Math.Min(w.Ax, w.Bx), Math.Min(w.Ay, w.By), Math.Max(w.Ax, w.Bx), Math.Max(w.Ay, w.By))) continue;
                var t = new LuaTable();
                t["x1"] = w.Ax; t["y1"] = w.Ay; t["x2"] = w.Bx; t["y2"] = w.By;
                var doors = new LuaTable();
                int k = 1;
                if (doc.AngledDoors.TryGetValue(w, out var ds))
                    foreach (var d in ds)
                    {
                        var dt = new LuaTable();
                        dt["t"] = d.T; dt["type"] = d.Type; dt["state"] = StateName(d.State); dt["hidden"] = d.DmOnly;
                        doors[k++] = dt;
                    }
                t["doors"] = doors;
                list[i++] = t;
            }
            m["angled_walls"] = list;
        }
        if (kinds.Contains("vertex_doors"))
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var (v, d) in doc.VertexDoors.OrderBy(v => v.Key.Y).ThenBy(v => v.Key.X))
            {
                if (area is { } r && !r.HasPoint(v.X, v.Y)) continue;
                var t = new LuaTable();
                t["x"] = v.X; t["y"] = v.Y; t["horizontal"] = v.Horizontal;
                t["type"] = d.Type; t["state"] = StateName(d.State); t["hidden"] = d.DmOnly;
                list[i++] = t;
            }
            m["vertex_doors"] = list;
        }
        if (kinds.Contains("stairs"))
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var (c, s) in doc.Stairs.OrderBy(s => s.Key.Y).ThenBy(s => s.Key.X))
            {
                if (!In(c)) continue;
                var t = new LuaTable();
                t["x"] = c.X; t["y"] = c.Y; t["direction"] = s.Direction.ToString().ToLowerInvariant();
                list[i++] = t;
            }
            m["stairs"] = list;
        }
        if (kinds.Contains("labels"))
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var l in doc.Labels)
            {
                if (area is { } r && !r.Touches(l.Cell.X, l.Cell.Y, l.W, l.H)) continue;
                var t = new LuaTable();
                t["id"] = l.Id; t["x"] = l.Cell.X; t["y"] = l.Cell.Y; t["w"] = l.W; t["h"] = l.H;
                t["text"] = l.Text; t["align"] = l.Align.ToString().ToLowerInvariant(); t["size"] = l.FontSize;
                if (l.HasOwnColor) t["color"] = $"#{l.R:x2}{l.G:x2}{l.B:x2}";
                t["hidden"] = l.DmOnly; t["players_edit"] = l.ClientEditable;
                if (l.CreatedBy is { } by) t["made_by"] = by;
                list[i++] = t;
            }
            m["labels"] = list;
        }
        if (kinds.Contains("objects"))
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var o in doc.Objects)
            {
                if (area is { } r && !r.Touches(o.X, o.Y, o.W, o.H)) continue;
                var t = new LuaTable();
                t["id"] = o.Id; t["type"] = o.TypeId; t["x"] = o.X; t["y"] = o.Y; t["w"] = o.W; t["h"] = o.H;
                if (o.Name is { } n) t["name"] = n;
                t["hidden"] = o.DmOnly;
                list[i++] = t;
            }
            m["objects"] = list;
        }
        if (kinds.Contains("images"))
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var im in doc.Images)
            {
                if (area is { } r && !r.Touches(im.X, im.Y, im.W, im.H)) continue;
                var t = new LuaTable();
                t["id"] = im.Id; t["x"] = im.X; t["y"] = im.Y; t["w"] = im.W; t["h"] = im.H;
                t["file"] = im.Path; t["fit"] = im.Fit.ToString().ToLowerInvariant(); t["turns"] = im.Turns;
                t["hidden"] = im.DmOnly;
                list[i++] = t;
            }
            m["images"] = list;
        }
        if (kinds.Contains("pawns")) m["pawns"] = PawnsToLua(_host.PawnsOn(doc).Where(p => In(new CellKey(p.X, p.Y))));
        if (kinds.Contains("revealed"))
        {
            var shown = new HashSet<CellKey>(doc.Revealed);
            if (doc.Backdrop is { } b) shown.UnionWith(PlayerView.PictureShownCells(doc, b));
            m["revealed"] = CellsToLua(Sorted(shown.Where(In)));
        }
        if (kinds.Contains("regions"))
        {
            // DM only: never in the players' copy, so a player's list is empty
            var list = new LuaTable();
            int i = 1;
            foreach (var reg in doc.PictureRegions)
            {
                var pts = reg.Ring.Select(p => doc.Backdrop is { } b ? b.ToWorld(p) : (p.X, p.Y)).ToList();
                if (pts.Count == 0) continue;
                if (area is { } r && !r.Overlaps(pts.Min(p => p.Item1), pts.Min(p => p.Item2), pts.Max(p => p.Item1), pts.Max(p => p.Item2))) continue;
                var t = new LuaTable();
                t["id"] = reg.Id; t["name"] = reg.Name; t["notes"] = reg.Notes;
                t["points"] = PointsToLua(pts);
                list[i++] = t;
            }
            m["regions"] = list;
        }
        return m;
    }
}
