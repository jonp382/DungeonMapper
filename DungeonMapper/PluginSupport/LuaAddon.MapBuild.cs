using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lua;
using DungeonMapper.Models;

namespace DungeonMapper.PluginSupport;

// dm.map.build (addon API 1.3, agent/Agent.md "Core Map API Design"): the
// DM's addon changes the open map through b, as one undo step. any call
// refused (even one the addon catches with pcall) refuses the whole build and
// the map stays as it was
public sealed partial class LuaAddon
{
    private void AddMapBuild(LuaTable map)
    {
        map["build"] = new LuaFunction("build", (ctx, ct) => RunBuild(ctx, ct, "dm.map.build", 0, null));
    }

    // dm.map.build(step, fn) (key null: the open map) or dm.maps.build(id, step, fn)
    private ValueTask<int> RunBuild(LuaFunctionExecutionContext ctx, CancellationToken ct, string name, int at, string? key)
    {
        string step;
        LuaFunction fn;
        try { step = Text(ctx, at, $"{name}'s step name"); fn = Func(ctx, at + 1, $"{name}'s change"); }
        catch (DataError e) { throw new LuaRuntimeException(ctx.State, e.Message); }
        void Run(MapBuilder b)
        {
            ctx.State.CallAsync(fn, [BuilderTable(b)], ct).GetAwaiter().GetResult();
            if (b.Refused is { } why) throw new BuildError(why);
        }
        bool done;
        try { done = key is null ? _host.BuildMap(step, Run) : _host.BuildOn(key, step, Run); }
        catch (BuildError e) { throw new LuaRuntimeException(ctx.State, $"{name} changed nothing: {e.Message}"); }
        return new(ctx.Return(done));
    }

    // dm.maps: the campaign's maps by their saved id
    private LuaTable MapsTable()
    {
        var maps = new LuaTable();
        maps["list"] = Fn("list", ctx =>
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var m in _host.Maps)
            {
                var t = new LuaTable();
                t["id"] = m.Id; t["name"] = m.Name; t["kind"] = m.Kind; t["open"] = m.Open;
                list[i++] = t;
            }
            return ctx.Return(list);
        });
        maps["read"] = Fn("read", ctx =>
        {
            var key = Text(ctx, 0, "dm.maps.read's map id");
            var (area, kinds) = ReadOpts(ctx, 1, "dm.maps.read");
            return _host.MapByKey(key) is { } doc ? ctx.Return(ReadMap(doc, area, kinds)) : ctx.Return(LuaValue.Nil, $"no map with the id \"{key}\"");
        });
        maps["build"] = new LuaFunction("build", (ctx, ct) =>
        {
            string key;
            try { key = Text(ctx, 0, "dm.maps.build's map id"); }
            catch (DataError e) { throw new LuaRuntimeException(ctx.State, e.Message); }
            if (_host.IsDm && _host.MapByKey(key) is null) throw new LuaRuntimeException(ctx.State, $"dm.maps.build: no map with the id \"{key}\"");
            return RunBuild(ctx, ct, "dm.maps.build", 1, key);
        });
        maps["create"] = Fn("create", ctx =>
        {
            var spec = Arg(ctx, 0).Type == LuaValueType.Nil ? null : TableArg(ctx, 0, "dm.maps.create's description");
            string name = spec is null ? "Map" : OptText(spec, "name") ?? "Map";
            return _host.CreateMap(name) is { } id ? ctx.Return(id) : ctx.Return(LuaValue.Nil, "only the DM adds maps");
        });
        maps["open"] = Fn("open", ctx => ctx.Return(_host.OpenMap(Text(ctx, 0, "dm.maps.open's map id"))));
        return maps;
    }

    private static LuaTable BuilderTable(MapBuilder b)
    {
        var t = new LuaTable();
        // each b function: called with . or :, a refusal noted on the builder
        // (so pcall can not slip past it) and raised as a Lua error at the line
        void F(string name, Func<LuaFunctionExecutionContext, int, int> body) =>
            t[name] = new LuaFunction(name, (ctx, ct) =>
            {
                try { return new(body(ctx, Self(ctx, t))); }
                catch (BuildError e) { throw new LuaRuntimeException(ctx.State, $"b.{name}: {e.Message}"); }
                catch (DataError e)
                {
                    b.NoteRefused($"b.{name}: {e.Message}");
                    throw new LuaRuntimeException(ctx.State, $"b.{name}: {e.Message}");
                }
            });
        int I(LuaFunctionExecutionContext ctx, int i, string what) => IntArg(ctx, i, what);
        LuaTable? Opts(LuaFunctionExecutionContext ctx, int i, string what) =>
            Arg(ctx, i).Type == LuaValueType.Nil ? null : TableArg(ctx, i, what);

        F("room", (ctx, o) =>
        {
            var opts = Opts(ctx, o + 4, "b.room's options");
            b.Room(I(ctx, o, "x0"), I(ctx, o + 1, "y0"), I(ctx, o + 2, "x1"), I(ctx, o + 3, "y1"), opts is not null && OptBool(opts, "merge"));
            return 0;
        });
        F("floor", (ctx, o) => { b.Floor(I(ctx, o, "x0"), I(ctx, o + 1, "y0"), I(ctx, o + 2, "x1"), I(ctx, o + 3, "y1")); return 0; });
        F("polygon", (ctx, o) =>
        {
            var pts = Points(TableArg(ctx, o, "b.polygon's corners"), "b.polygon's corners");
            var opts = Opts(ctx, o + 1, "b.polygon's options");
            b.Polygon(pts, opts is not null && OptBool(opts, "merge"));
            return 0;
        });
        F("line", (ctx, o) => { b.Line(I(ctx, o, "x1"), I(ctx, o + 1, "y1"), I(ctx, o + 2, "x2"), I(ctx, o + 3, "y2")); return 0; });
        F("wall", (ctx, o) =>
        {
            var e = EdgeArg(ctx, "b.wall", o);
            int next = Arg(ctx, o).Type == LuaValueType.Table ? o + 1 : o + 3;
            var on = Arg(ctx, next);
            b.Wall(e, on.Type != LuaValueType.Boolean || on.Read<bool>());
            return 0;
        });
        F("door", (ctx, o) =>
        {
            var e = EdgeArg(ctx, "b.door", o);
            int next = Arg(ctx, o).Type == LuaValueType.Table ? o + 1 : o + 3;
            var (type, state, hidden) = DoorOpts(Opts(ctx, next, "b.door's options"));
            b.Door(e, type, state, hidden);
            return 0;
        });
        F("remove_door", (ctx, o) => ctx.Return(b.RemoveDoor(EdgeArg(ctx, "b.remove_door", o))));
        F("vertex_door", (ctx, o) =>
        {
            int x = I(ctx, o, "x"), y = I(ctx, o + 1, "y");
            var h = Arg(ctx, o + 2);
            if (h.Type != LuaValueType.Boolean) throw new DataError("horizontal must be true or false");
            var (type, state, hidden) = DoorOpts(Opts(ctx, o + 3, "b.vertex_door's options"));
            b.VertexDoor(x, y, h.Read<bool>(), type, state, hidden);
            return 0;
        });
        F("angled_door", (ctx, o) =>
        {
            var tv = Arg(ctx, o + 4);
            if (tv.Type != LuaValueType.Number) throw new DataError("t must be a number from 0 to 1");
            var (type, state, hidden) = DoorOpts(Opts(ctx, o + 5, "b.angled_door's options"));
            b.AngledDoor(I(ctx, o, "x1"), I(ctx, o + 1, "y1"), I(ctx, o + 2, "x2"), I(ctx, o + 3, "y2"), tv.Read<double>(), type, state, hidden);
            return 0;
        });
        F("stair", (ctx, o) =>
        {
            int x = I(ctx, o, "x"), y = I(ctx, o + 1, "y");
            var d = Arg(ctx, o + 2);
            string dir = d.Type == LuaValueType.String ? d.Read<string>().ToLowerInvariant() : "down";
            var sd = dir switch
            {
                "up" => StairDirection.Up, "down" => StairDirection.Down, "left" => StairDirection.Left, "right" => StairDirection.Right,
                _ => throw new DataError($"a stair goes \"up\", \"down\", \"left\" or \"right\", not \"{dir}\""),
            };
            b.Stair(x, y, sd);
            return 0;
        });
        F("remove_stair", (ctx, o) => ctx.Return(b.RemoveStair(I(ctx, o, "x"), I(ctx, o + 1, "y"))));
        F("label", (ctx, o) =>
        {
            var s = TableArg(ctx, o, "b.label's description");
            var align = (OptText(s, "align") ?? "center").ToLowerInvariant() switch
            {
                "left" => LabelAlign.Left, "center" => LabelAlign.Center, "right" => LabelAlign.Right,
                var a => throw new DataError($"align is \"left\", \"center\" or \"right\", not \"{a}\""),
            };
            (int, int, int)? color = null;
            if (OptText(s, "color") is { } cs)
                color = Hex(cs) is { } c
                    ? (Convert.ToInt32(c[1..3], 16), Convert.ToInt32(c[3..5], 16), Convert.ToInt32(c[5..7], 16))
                    : throw new DataError($"color is \"#rrggbb\", not \"{cs}\"");
            var spec = new MapBuilder.LabelSpec(
                ReqInt(s, "x"), ReqInt(s, "y"), OptInt(s, "w") ?? 1, OptInt(s, "h") ?? 1, OptText(s, "text") ?? "", align,
                OptInt(s, "size") ?? 0, color, OptHidden(s), OptBool(s, "players_edit"));
            return ctx.Return(b.Label(spec));
        });
        F("object", (ctx, o) =>
        {
            var s = TableArg(ctx, o, "b.object's description");
            string type = OptText(s, "type") ?? throw new DataError("an object needs a type (an object type's id)");
            return ctx.Return(b.Object(type, ReqInt(s, "x"), ReqInt(s, "y"), OptInt(s, "w") ?? 1, OptInt(s, "h") ?? 1, OptText(s, "name"), OptHidden(s)));
        });
        F("pawn", (ctx, o) =>
        {
            var s = TableArg(ctx, o, "b.pawn's description");
            string type = OptText(s, "type") ?? OptText(s, "template") ?? throw new DataError("a pawn needs a type (a pawn type's id)");
            return ctx.Return(b.Pawn(type, ReqInt(s, "x"), ReqInt(s, "y"), OptHidden(s)));
        });
        F("move_pawn", (ctx, o) =>
        {
            var idv = Arg(ctx, o);
            if (idv.Type != LuaValueType.String) throw new DataError("b.move_pawn needs a pawn's id");
            return ctx.Return(b.MovePawn(idv.Read<string>(), I(ctx, o + 1, "x"), I(ctx, o + 2, "y")));
        });
        F("remove", (ctx, o) => ctx.Return(b.Remove(Text(ctx, o, "b.remove's id"))));
        F("stamp", (ctx, o) =>
        {
            var s = TableArg(ctx, o, "b.stamp's description");
            string from = OptText(s, "from") ?? throw new DataError("b.stamp needs from (a map id from dm.maps.list)");
            int x = ReqInt(s, "x"), y = ReqInt(s, "y"), rot = OptInt(s, "rotate") ?? 0;
            string? mirror = OptText(s, "mirror");
            int given = (s["area"].Type != LuaValueType.Nil ? 1 : 0) + (s["room"].Type != LuaValueType.Nil ? 1 : 0) + (s["cells"].Type != LuaValueType.Nil ? 1 : 0);
            if (given != 1) throw new DataError("b.stamp copies one of: area { x0, y0, x1, y1 }, room { x, y } or cells { {x, y}, ... }");
            if (AreaOpt(s) is { } area) b.Stamp(from, area.X0, area.Y0, area.X1, area.Y1, x, y, rot, mirror);
            else if (s["room"].TryRead<LuaTable>(out var rt))
            {
                var at = Points(new LuaTable { [1] = rt }, "b.stamp's room");
                b.StampCells(from, b.RoomOn(from, at[0].x, at[0].y), x, y, rot, mirror);
            }
            else if (s["cells"].TryRead<LuaTable>(out var ct))
                b.StampCells(from, Points(ct, "b.stamp's cells").Select(p => new CellKey(p.x, p.y)).ToList(), x, y, rot, mirror);
            else throw new DataError("b.stamp's room is { x, y } and its cells a list of { x, y }");
            return 0;
        });
        // the addon's own data on this map (like dm.map.data / dm.map.edit), in the build's step
        F("data", (ctx, o) => ctx.Return(ToLua(b.Data())));
        F("fog", (ctx, o) =>
        {
            var v = Arg(ctx, o);
            if (v.Type == LuaValueType.Boolean && !v.Read<bool>()) { b.Fog(false, 0, false); return 0; }
            var t = v.TryRead<LuaTable>(out var tt) ? tt : new LuaTable();
            int radius = t["radius"].Type == LuaValueType.Number ? (int)t["radius"].Read<double>() : 30;
            bool own = t["own_view"].Type == LuaValueType.Boolean && t["own_view"].Read<bool>();
            b.Fog(true, radius, own);
            return 0;
        });
        F("set_data", (ctx, o) =>
        {
            var v = FromLua(Arg(ctx, o), 0, "b.set_data's data") as System.Text.Json.Nodes.JsonObject
                    ?? throw new DataError("b.set_data's data must be a table with named keys");
            b.SetData(v);
            return 0;
        });
        F("erase", (ctx, o) =>
        {
            var opts = Opts(ctx, o + 4, "b.erase's options");
            List<string>? kinds = null;
            bool fix = true;
            if (opts is not null)
            {
                if (opts["kinds"].Type != LuaValueType.Nil)
                {
                    if (!opts["kinds"].TryRead<LuaTable>(out var kt)) throw new DataError("kinds must be a list like { \"walls\", \"floor\" }");
                    kinds = new();
                    foreach (var (_, v) in kt)
                    {
                        var k = v.Type == LuaValueType.String ? v.Read<string>() : "";
                        if (!MapBuilder.EraseKinds.Contains(k)) throw new DataError($"no kind \"{k}\" (there are: {string.Join(", ", MapBuilder.EraseKinds)})");
                        kinds.Add(k);
                    }
                }
                if (opts["fix_walls"].Type != LuaValueType.Nil) fix = OptBool(opts, "fix_walls");
            }
            b.Erase(I(ctx, o, "x0"), I(ctx, o + 1, "y0"), I(ctx, o + 2, "x1"), I(ctx, o + 3, "y1"), kinds, fix);
            return 0;
        });
        F("reveal", (ctx, o) =>
        {
            var cells = Points(TableArg(ctx, o, "b.reveal's cells"), "b.reveal's cells").Select(p => new CellKey(p.x, p.y)).ToList();
            var on = Arg(ctx, o + 1);
            return ctx.Return(b.Reveal(cells, on.Type != LuaValueType.Boolean || on.Read<bool>()));
        });
        return t;
    }

    // { {x, y}, ... } or { {x = , y = }, ... }
    private static List<(int x, int y)> Points(LuaTable list, string what)
    {
        var pts = new List<(int, int)>();
        for (int i = 1; ; i++)
        {
            var v = list[i];
            if (v.Type == LuaValueType.Nil) break;
            if (!v.TryRead<LuaTable>(out var p)) throw new DataError($"{what} must be a list of {{ x, y }}");
            var x = p["x"].Type == LuaValueType.Nil ? p[1] : p["x"];
            var y = p["y"].Type == LuaValueType.Nil ? p[2] : p["y"];
            if (x.Type != LuaValueType.Number || y.Type != LuaValueType.Number) throw new DataError($"{what} must be a list of {{ x, y }}");
            pts.Add(((int)Math.Floor(x.Read<double>()), (int)Math.Floor(y.Read<double>())));
        }
        return pts;
    }

    private static (string? type, DoorState? state, bool? hidden) DoorOpts(LuaTable? o)
    {
        if (o is null) return (null, null, null);
        DoorState? st = OptText(o, "state")?.ToLowerInvariant() switch
        {
            null => null, "open" => DoorState.Open, "closed" => DoorState.Closed, "locked" => DoorState.Locked,
            var s => throw new DataError($"a door's state is \"open\", \"closed\" or \"locked\", not \"{s}\""),
        };
        return (OptText(o, "type"), st, OptHidden(o));
    }

    private static bool? OptHidden(LuaTable t) => t["hidden"].Type == LuaValueType.Nil ? null : OptBool(t, "hidden");

    private static int? OptInt(LuaTable t, string field) => OptNumber(t, field) is { } d ? (int)Math.Floor(d) : null;

    private static int ReqInt(LuaTable t, string field) => OptInt(t, field) ?? throw new DataError($"{field} is needed (a number)");
}
