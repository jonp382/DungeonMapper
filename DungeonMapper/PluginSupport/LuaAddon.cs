using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using Lua;
using Lua.Standard;
using DungeonMapper.Models;

namespace DungeonMapper.PluginSupport;

/// an addon's error: its own message, file and line (no interpreter prefix)
public sealed class AddonException(string message, bool timedOut = false) : Exception(message)
{
    /// it ran past its time limit (not an error in its code)
    public bool TimedOut { get; } = timedOut;
}

/// what one addon reaches of the others (PluginManager.Links): only the
/// addons its plugin.json requires or lists as optional
public interface IAddonLinks
{
    bool Declared(string id);
    /// the functions that addon provides, or null when it is not on
    IReadOnlyList<string>? Exports(string id);
    /// calls one of them; arguments and results are copied as data.
    /// throws AddonException with the message for the caller
    JsonArray Call(string id, string name, JsonArray args);
    /// dm.emit: the addons that declared this one and listen for name hear
    /// it, now, with the arguments copied as data. how many heard it
    int Emit(string name, JsonArray args) => 0;
}

/// one running Lua addon (agent/plugins.md): its own sandboxed Lua state
/// (only the basic, string, table and math libraries, without dofile,
/// loadfile, load or require: no files, network or .NET), and the `dm` API
/// table its main file gets as `...`. every call into Lua has a time limit;
/// running past it stops the call with an error the addon can not catch.
/// LuaCSharp runs synchronously here: the API has nothing to wait on
public sealed partial class LuaAddon
{
    /// how long one call into an addon may run (an event, a click)
    public static int CallLimitMs = 5000;
    /// how long its main file may run when it starts
    public static int StartLimitMs = 5000;
    /// how long a click marked slow = true may run (a dungeon generator)
    public static int SlowLimitMs = 30000;
    /// how deep saved data may nest (and where a table that holds itself stops)
    private const int MaxDepth = 64;

    private readonly LuaState _state;
    private readonly IPluginHost _host;
    private readonly IAddonLinks _links;
    // the addon's own folder: dm.files.bundled reads files shipped in it
    private string _folder = "";
    private readonly Dictionary<string, List<LuaFunction>> _handlers = new();
    // what it provides to other addons (dm.provide)
    private readonly Dictionary<string, LuaFunction> _exports = new();
    private bool _stopped;

    private LuaAddon(IPluginHost host, IAddonLinks links)
    {
        _host = host;
        _links = links;
        _state = LuaState.Create();
        _state.OpenBasicLibrary();
        _state.OpenStringLibrary();
        _state.OpenTableLibrary();
        _state.OpenMathLibrary();
        foreach (var n in new[] { "dofile", "loadfile", "load", "require", "collectgarbage" }) _state.Environment[n] = LuaValue.Nil;
        // print goes to the status bar (WoW prints to chat)
        _state.Environment["print"] = Fn("print", ctx =>
        {
            _host.Status(string.Join(" ", ctx.Arguments.ToArray().Select(a => a.ToString())));
            return 0;
        });
    }

    /// loads and runs an addon's main file; throws AddonException when it
    /// can not be read, does not parse, errors or runs too long
    public static LuaAddon Start(string mainFile, IPluginHost host, IAddonLinks? links = null)
    {
        string source;
        try { source = File.ReadAllText(mainFile); }
        catch (Exception ex) { throw new AddonException($"{Path.GetFileName(mainFile)} can not be read: {ex.Message}"); }
        var addon = new LuaAddon(host, links ?? NoLinks.Instance) { _folder = Path.GetDirectoryName(Path.GetFullPath(mainFile)) ?? "" };
        Run(StartLimitMs, ct =>
        {
            var chunk = addon._state.Load(source, "@" + Path.GetFileName(mainFile), null);
            addon._state.CallAsync(chunk, [addon.BuildApi()], ct).GetAwaiter().GetResult();
        });
        host.MapChanged += addon.OnMapChanged;
        host.PawnMoved += addon.OnPawnMoved;
        host.SettingChanged += addon.OnSettingChanged;
        host.PlayerActionHandler = addon.OnPlayerAction;
        return addon;
    }

    /// switched off or the app closes: its "stop" handlers run, then nothing more
    public void Stop()
    {
        if (_stopped) return;
        _host.MapChanged -= OnMapChanged;
        _host.SettingChanged -= OnSettingChanged;
        _host.PlayerActionHandler = null;
        try { Fire("stop"); }
        finally { _stopped = true; }
    }

    private void OnMapChanged() => Fire("map_changed");
    private void OnPawnMoved(PawnInfo p, int fromX, int fromY)
    {
        var from = new LuaTable(); from["x"] = fromX; from["y"] = fromY;
        var to = new LuaTable(); to["x"] = p.X; to["y"] = p.Y;
        Fire("pawn_moved", PawnToLua(p), from, to);
    }
    private void OnSettingChanged(string key, JsonNode? value) => Fire("setting_changed", key, ToLua(value));

    /// a player's action reached the DM: each player_action handler runs; one
    /// returning false (and a reason) refuses it. null when taken
    private string? OnPlayerAction(string player, string action, JsonObject data)
    {
        if (_stopped) return "it is off";
        if (!_handlers.TryGetValue("player_action", out var list) || list.Count == 0) return "it takes no player actions";
        foreach (var fn in list.ToList())
        {
            var r = Call(fn, player, action, ToLua(data));
            if (r.Length > 0 && r[0].Type == LuaValueType.Boolean && !r[0].Read<bool>())
                return r.Length > 1 && r[1].Type == LuaValueType.String ? r[1].Read<string>() : "refused";
        }
        return null;
    }

    /// a player asks to move a pawn (the DM's app): each player_move handler
    /// runs with the route as that player sees the map (nil: no way there
    /// over cells they have seen); one returning false (and a reason) refuses
    /// it. null when allowed
    public string? JudgePlayerMove(string player, PawnInfo p, CellKey from, CellKey to, RouteResult? route)
    {
        if (_stopped || !_handlers.TryGetValue("player_move", out var list)) return null;
        var f = new LuaTable(); f["x"] = from.X; f["y"] = from.Y;
        var t = new LuaTable(); t["x"] = to.X; t["y"] = to.Y;
        LuaValue r = LuaValue.Nil;
        if (route is not null)
        {
            var rt = new LuaTable();
            rt["feet"] = route.Feet;
            rt["cells"] = CellsToLua(route.Cells);
            rt["closed_doors"] = route.ClosedDoors;
            rt["locked_doors"] = route.LockedDoors;
            r = rt;
        }
        foreach (var fn in list.ToList())
        {
            var res = Call(fn, player, PawnToLua(p), f, t, r);
            if (res.Length > 0 && res[0].Type == LuaValueType.Boolean && !res[0].Read<bool>())
                return res.Length > 1 && res[1].Type == LuaValueType.String ? res[1].Read<string>() : "refused";
        }
        return null;
    }

    private sealed class NoLinks : IAddonLinks
    {
        public static readonly NoLinks Instance = new();
        public bool Declared(string id) => false;
        public IReadOnlyList<string>? Exports(string id) => null;
        public JsonArray Call(string id, string name, JsonArray args) => throw new AddonException($"the {id} addon is off");
    }

    /// whether it listens for that event ("id.event" for another addon's)
    public bool Listens(string name) => !_stopped && _handlers.ContainsKey(name);

    /// another addon's event reached it: its handlers run with the data
    public void FireFromAddon(string name, JsonArray args) => Fire(name, args.Select(a => ToLua(a)).ToArray());

    /// the names of the functions it provides
    public IReadOnlyList<string> ExportNames => _exports.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    /// another addon calls one of its functions: the arguments come in as
    /// data, the results go back as data. throws AddonException
    public JsonArray CallExport(string name, JsonArray args)
    {
        if (_stopped || !_exports.TryGetValue(name, out var fn)) throw new AddonException($"it provides no {name}");
        var la = args.Select(a => ToLua(a)).ToArray();
        var r = Call(fn, la);
        var result = new JsonArray();
        try { foreach (var v in r) result.Add(FromLua(v, 0, "its result")); }
        catch (DataError e) { throw new AddonException(e.Message); }
        return result;
    }

    /// runs the handlers for an event. throws AddonException when one fails
    /// a pawn's menu opened (the user clicked it): addons with a window about
    /// one pawn switch it to this one
    public void FirePawnOpened(PawnInfo p) => Fire("pawn_opened", PawnToLua(p));

    /// the date dm.today gives (tests set it)
    public static Func<DateTime> Today { get; set; } = () => DateTime.Now;

    public void Fire(string name, params LuaValue[] args)
    {
        if (_stopped || !_handlers.TryGetValue(name, out var list)) return;
        foreach (var fn in list.ToList()) Call(fn, args);
    }

    /// calls an addon function (a handler, a click) with the time limit
    public LuaValue[] Call(LuaFunction fn, params LuaValue[] args) => CallWithin(CallLimitMs, fn, args);

    private LuaValue[] CallWithin(int limitMs, LuaFunction fn, params LuaValue[] args)
    {
        if (_stopped) return [];
        // a call made inside a slow click (an addon calling another, an
        // event it emits) may run as long as that click
        limitMs = Math.Max(limitMs, _outerLimit);
        int was = _outerLimit;
        _outerLimit = limitMs;
        LuaValue[] result = [];
        try { Run(limitMs, ct => result = _state.CallAsync(fn, args, ct).GetAwaiter().GetResult()); }
        finally { _outerLimit = was; }
        return result;
    }

    [ThreadStatic] private static int _outerLimit;

    // a click: slow = true on its piece gives it SlowLimitMs instead of CallLimitMs
    private Action ClickCall(LuaFunction f, bool slow) => slow ? () => CallWithin(SlowLimitMs, f) : () => Call(f);

    private static void Run(int limitMs, Action<CancellationToken> call)
    {
        using var cts = new CancellationTokenSource(limitMs);
        try { call(cts.Token); }
        catch (AddonException) { throw; }
        catch (OperationCanceledException) { throw new AddonException($"it ran longer than {limitMs / 1000.0:0.#} s and was stopped", timedOut: true); }
        catch (LuaRuntimeException ex) { throw new AddonException(Clean(ex.Message)); }
        catch (LuaCompileException ex) { throw new AddonException(Clean(ex.Message)); }
        catch (LuaParseException ex) { throw new AddonException(Clean(ex.Message)); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { throw new AddonException(Clean(ex.Message)); }
    }

    // "Lua-CSharp: sample.lua:3: boom" -> "sample.lua:3: boom"
    private static string Clean(string m) => m.StartsWith("Lua-CSharp: ", StringComparison.Ordinal) ? m["Lua-CSharp: ".Length..] : m;

    // ---- the dm table ----

    /// data an addon can not save (a function in it, a table holding itself)
    private sealed class DataError(string message) : Exception(message);

    /// a dm function. a DataError in it becomes a Lua error at the
    /// addon's line
    private static LuaFunction Fn(string name, Func<LuaFunctionExecutionContext, int> body) =>
        new(name, (ctx, ct) =>
        {
            try { return new(body(ctx)); }
            catch (DataError e) { throw new LuaRuntimeException(ctx.State, e.Message); }
        });

    /// a handle's method works called with . or : (h.show() or h:show())
    private static int Self(LuaFunctionExecutionContext ctx, LuaTable handle) =>
        ctx.ArgumentCount > 0 && ctx.GetArgument(0).TryRead<LuaTable>(out var t) && ReferenceEquals(t, handle) ? 1 : 0;

    private static LuaValue Arg(LuaFunctionExecutionContext ctx, int i) => ctx.ArgumentCount > i ? ctx.GetArgument(i) : LuaValue.Nil;

    private static LuaTable TableArg(LuaFunctionExecutionContext ctx, int i, string what) =>
        Arg(ctx, i).TryRead<LuaTable>(out var t) ? t : throw new DataError($"{what} must be a table");

    private static string Text(LuaFunctionExecutionContext ctx, int i, string what)
    {
        var v = ctx.ArgumentCount > i ? ctx.GetArgument(i) : LuaValue.Nil;
        if (v.Type == LuaValueType.String) return v.Read<string>();
        throw new DataError($"{what} must be a string");
    }

    private static LuaFunction Func(LuaFunctionExecutionContext ctx, int i, string what)
    {
        var v = ctx.ArgumentCount > i ? ctx.GetArgument(i) : LuaValue.Nil;
        if (v.TryRead<LuaFunction>(out var f)) return f;
        throw new DataError($"{what} must be a function");
    }

    /// the most text an addon reads from a file or decodes as json
    public const int MaxTextFile = 2 * 1024 * 1024;

    private static readonly string[] Events = ["map_changed", "stop", "setting_changed", "player_action", "addons_changed", "pawn_opened", "pawn_moved", "player_move"];

    private LuaTable BuildApi()
    {
        var dm = new LuaTable();
        dm["api_version"] = AddonApi.Version;
        dm["app_version"] = _host.AppVersion;
        dm["status"] = Fn("status", ctx =>
        {
            var text = Text(ctx, 0, "dm.status's text");
            var kind = ctx.ArgumentCount > 1 && ctx.GetArgument(1).Type == LuaValueType.String ? ctx.GetArgument(1).Read<string>() : "info";
            _host.Status(text, kind switch { "success" => StatusKind.Success, "warning" => StatusKind.Warning, "error" => StatusKind.Error, _ => StatusKind.Info });
            return 0;
        });
        dm["is_dm"] = Fn("is_dm", ctx => ctx.Return(_host.IsDm));
        // host modes: the name the host plays as, whether they play now, and the switch
        dm["host_name"] = Net.SessionHost.HostName;
        dm["host_plays"] = Fn("host_plays", ctx => ctx.Return(_host.IsDm && _host.HostPlays));
        dm["set_host_plays"] = Fn("set_host_plays", ctx =>
        {
            var v = Arg(ctx, 0);
            if (v.Type != LuaValueType.Boolean) throw new DataError("dm.set_host_plays takes true or false");
            return ctx.Return(_host.SetHostPlays(v.Read<bool>()));
        });
        // a toast over the map: dm.toast { text = "Ana: level 3!", color = "#f2c94c", hide_after = 10 }.
        // stays until its ✕ unless hide_after (seconds) says otherwise
        dm["toast"] = Fn("toast", ctx =>
        {
            var spec = TableArg(ctx, 0, "dm.toast's description");
            string text = OptText(spec, "text") ?? throw new DataError("a toast needs text");
            if (text.Length > 200) text = text[..200];
            string? color = OptText(spec, "color");
            if (color is not null && Hex(color) is null) throw new DataError($"a toast's color is \"#rrggbb\", not \"{color}\"");
            double? hide = OptNumber(spec, "hide_after");
            if (hide is { } hs && !(hs > 0)) hide = null;
            _host.Toast(text, color, hide is { } h2 ? Math.Min(h2, 600) : null);
            return 0;
        });
        // the date here, "2026-12-12" (addons have no clock of their own)
        dm["today"] = Fn("today", ctx => ctx.Return(Today().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        dm["player_name"] = Fn("player_name", ctx => ctx.Return(_host.PlayerName));
        dm["send"] = Fn("send", ctx =>
        {
            var action = Text(ctx, 0, "dm.send's action");
            if (action.Length == 0 || action.Length > 64) throw new DataError("dm.send's action must be 1 to 64 characters");
            var v = Arg(ctx, 1);
            JsonObject data = v.Type == LuaValueType.Nil ? new JsonObject()
                : FromLua(v, 0, "dm.send's data") as JsonObject ?? throw new DataError("dm.send's data must be a table with named keys");
            if (data.ToJsonString().Length > 16 * 1024) throw new DataError("dm.send's data is too big (16 KB at most)");
            return ctx.Return(_host.SendToDm(action, data));
        });
        dm["on"] = Fn("on", ctx =>
        {
            var name = Text(ctx, 0, "dm.on's event");
            // another addon's event: "id.event", from an addon named in plugin.json
            if (name.IndexOf('.') is int dot and > 0)
            {
                var from = name[..dot];
                if (!_links.Declared(from))
                    throw new DataError($"dm.on: add \"{from}\" to requires or optional in plugin.json first");
                if (!System.Text.RegularExpressions.Regex.IsMatch(name[(dot + 1)..], "^[a-z_][a-z0-9_]{0,39}$"))
                    throw new DataError($"dm.on: \"{name}\" is not an addon event (like combat.turn_changed)");
            }
            else if (!Events.Contains(name)) throw new DataError($"dm.on: no event \"{name}\" (there are: {string.Join(", ", Events)})");
            var fn = Func(ctx, 1, "dm.on's handler");
            if (!_handlers.TryGetValue(name, out var list)) _handlers[name] = list = new();
            list.Add(fn);
            return 0;
        });

        var map = new LuaTable();
        map["name"] = Fn("name", ctx => ctx.Return(_host.MapName));
        map["pawns"] = Fn("pawns", ctx => ctx.Return(PawnsToLua(_host.Pawns)));
        map["data"] = Fn("data", ctx => ctx.Return(ToLua(_host.MapData)));
        map["find_pawn"] = Fn("find_pawn", ctx => ctx.Return(_host.FindPawn(Text(ctx, 0, "dm.map.find_pawn's pawn id"))));
        map["edit"] = new LuaFunction("edit", (ctx, ct) =>
        {
            string step;
            LuaFunction fn;
            try { step = Text(ctx, 0, "dm.map.edit's step name"); fn = Func(ctx, 1, "dm.map.edit's change"); }
            catch (DataError e) { throw new LuaRuntimeException(ctx.State, e.Message); }
            bool done = _host.EditMap(step, (data, pawns) =>
            {
                var table = ToLua(data).Read<LuaTable>();
                ctx.State.CallAsync(fn, [table, PawnEditsTable(pawns)], ct).GetAwaiter().GetResult();
                JsonObject back;
                try { back = FromLua(table, 0, "the map data") as JsonObject ?? new JsonObject(); }
                catch (DataError e) { throw new LuaRuntimeException(ctx.State, e.Message); }
                data.Clear();
                foreach (var (k, v) in back.ToList()) { back.Remove(k); data[k] = v; }
            });
            return new(ctx.Return(done));
        });
        AddMapReads(map);
        AddMapBuild(map);
        dm["map"] = map;
        dm["maps"] = MapsTable();

        // other addons: functions this one offers, and the ones it declared
        dm["provide"] = Fn("provide", ctx =>
        {
            var t = TableArg(ctx, 0, "dm.provide's functions");
            foreach (var (k, v) in t)
            {
                if (k.Type != LuaValueType.String || !System.Text.RegularExpressions.Regex.IsMatch(k.Read<string>(), "^[a-z_][a-z0-9_]{0,39}$"))
                    throw new DataError("dm.provide: names are like max_hp (lowercase letters, digits and _)");
                if (!v.TryRead<LuaFunction>(out var f)) throw new DataError($"dm.provide: {k.Read<string>()} must be a function");
                _exports[k.Read<string>()] = f;
            }
            return 0;
        });
        dm["emit"] = Fn("emit", ctx =>
        {
            var name = Text(ctx, 0, "dm.emit's event");
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z_][a-z0-9_]{0,39}$"))
                throw new DataError("dm.emit: event names are like turn_changed (lowercase letters, digits and _)");
            var args = new JsonArray();
            for (int i = 1; i < ctx.ArgumentCount; i++) args.Add(FromLua(ctx.GetArgument(i), 0, $"dm.emit's argument"));
            return ctx.Return(_links.Emit(name, args));
        });
        dm["addon"] = Fn("addon", ctx =>
        {
            var id = Text(ctx, 0, "dm.addon's id");
            if (!_links.Declared(id))
                throw new DataError($"dm.addon: add \"{id}\" to requires or optional in plugin.json first");
            if (_links.Exports(id) is not { } names) return ctx.Return(LuaValue.Nil);
            var proxy = new LuaTable();
            foreach (var name in names)
            {
                var n = name;
                proxy[n] = new LuaFunction(n, (c2, ct) =>
                {
                    var args = new JsonArray();
                    try
                    {
                        for (int i = Self(c2, proxy); i < c2.ArgumentCount; i++) args.Add(FromLua(c2.GetArgument(i), 0, $"{id}.{n}'s argument"));
                    }
                    catch (DataError e) { throw new LuaRuntimeException(c2.State, e.Message); }
                    JsonArray result;
                    try { result = _links.Call(id, n, args); }
                    catch (AddonException e) { throw new LuaRuntimeException(c2.State, e.Message); }
                    var values = result.Select(v => ToLua(v)).ToArray();
                    return new(c2.Return(values));
                });
            }
            return ctx.Return(proxy);
        });

        // the whole campaign: data that follows characters across maps
        var camp = new LuaTable();
        camp["data"] = Fn("data", ctx => ctx.Return(ToLua(_host.CampaignData)));
        camp["edit"] = new LuaFunction("edit", (ctx, ct) =>
        {
            string step;
            LuaFunction fn;
            try { step = Text(ctx, 0, "dm.campaign.edit's step name"); fn = Func(ctx, 1, "dm.campaign.edit's change"); }
            catch (DataError e) { throw new LuaRuntimeException(ctx.State, e.Message); }
            bool done = _host.EditCampaign(step, data =>
            {
                var table = ToLua(data).Read<LuaTable>();
                ctx.State.CallAsync(fn, [table], ct).GetAwaiter().GetResult();
                JsonObject back;
                try { back = FromLua(table, 0, "the campaign data") as JsonObject ?? new JsonObject(); }
                catch (DataError e) { throw new LuaRuntimeException(ctx.State, e.Message); }
                data.Clear();
                foreach (var (k, v) in back.ToList()) { back.Remove(k); data[k] = v; }
            });
            return new(ctx.Return(done));
        });
        camp["pawn_types"] = Fn("pawn_types", ctx =>
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var t in _host.PawnTypes)
            {
                var e = new LuaTable();
                e["id"] = t.Id; e["name"] = t.Name; e["side"] = t.Affiliation; e["hero"] = t.Hero;
                if (t.PlayedBy is { } by) e["played_by"] = by;
                list[i++] = e;
            }
            return ctx.Return(list);
        });
        camp["door_types"] = Fn("door_types", ctx =>
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var t in _host.DoorTypes)
            {
                var e = new LuaTable();
                e["name"] = t.Name; e["color"] = t.Color; e["see_through"] = t.SeeThrough;
                list[i++] = e;
            }
            return ctx.Return(list);
        });
        camp["object_types"] = Fn("object_types", ctx =>
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var t in _host.ObjectTypes)
            {
                var e = new LuaTable();
                e["id"] = t.Id; e["name"] = t.Name;
                list[i++] = e;
            }
            return ctx.Return(list);
        });
        // a new pawn type (the DM's): { name, side = "Player" | "Ally" | "Enemy" | "Neutral", hero }
        camp["add_pawn_type"] = Fn("add_pawn_type", ctx =>
        {
            var spec = TableArg(ctx, 0, "dm.campaign.add_pawn_type's description");
            string name = (OptText(spec, "name") ?? "").Trim();
            if (name.Length == 0) throw new DataError("a pawn type needs a name");
            if (name.Length > 60) throw new DataError("a pawn type's name is 60 letters at most");
            string side = OptText(spec, "side") ?? "Neutral";
            if (side is not ("Player" or "Ally" or "Enemy" or "Neutral")) throw new DataError($"no side \"{side}\" (there are: Player, Ally, Enemy, Neutral)");
            bool hero = spec["hero"].Type == LuaValueType.Boolean && spec["hero"].Read<bool>();
            var id = _host.AddPawnType(name, side, hero);
            return id is null ? ctx.Return(LuaValue.Nil, "only the DM adds pawn types") : ctx.Return(id);
        });
        // who plays a Player pawn type (the DM's): a joined player's name,
        // dm.host_name (the host), or nil (nobody). one undo step
        camp["set_played_by"] = Fn("set_played_by", ctx =>
        {
            string id = Text(ctx, 0, "dm.campaign.set_played_by's type id");
            var who = ctx.ArgumentCount > 1 && ctx.GetArgument(1).Type == LuaValueType.String ? ctx.GetArgument(1).Read<string>().Trim() : null;
            if (who is { Length: > 60 }) throw new DataError("a player's name is 60 letters at most");
            return ctx.Return(_host.SetPlayedBy(id, string.IsNullOrEmpty(who) ? null : who));
        });
        // a new object type (the DM's): { name, color = "#rrggbb", border = "#rrggbb", caption }
        camp["add_object_type"] = Fn("add_object_type", ctx =>
        {
            var spec = TableArg(ctx, 0, "dm.campaign.add_object_type's description");
            string name = (OptText(spec, "name") ?? "").Trim();
            if (name.Length == 0) throw new DataError("an object type needs a name");
            if (name.Length > 60) throw new DataError("an object type's name is 60 letters at most");
            string Color(string key, string def)
            {
                var c = OptText(spec, key) ?? def;
                if (!System.Text.RegularExpressions.Regex.IsMatch(c, "^#[0-9a-fA-F]{6}$")) throw new DataError($"dm.campaign.add_object_type's {key} is like #a07040");
                return c.ToLowerInvariant();
            }
            string color = Color("color", ObjectLook.DefaultA), border = Color("border", ObjectLook.DefaultBorder);
            bool caption = spec["caption"].Type == LuaValueType.Boolean && spec["caption"].Read<bool>();
            var id = _host.AddObjectType(name, color, border, caption);
            return id is null ? ctx.Return(LuaValue.Nil, "only the DM adds object types") : ctx.Return(id);
        });
        // status presets: dm.campaign.statuses() lists them; set_statuses(list,
        // step) adds or replaces by name, one undo step (the DM's)
        camp["statuses"] = Fn("statuses", ctx =>
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var s in _host.Statuses)
            {
                var e = new LuaTable();
                e["name"] = s.Name; e["color"] = s.Color; e["thickness"] = s.Thickness; e["turns"] = s.Turns;
                e["numbered"] = s.Numbered; e["drops"] = s.Drops;
                list[i++] = e;
            }
            return ctx.Return(list);
        });
        camp["set_statuses"] = Fn("set_statuses", ctx =>
        {
            var given = TableArg(ctx, 0, "dm.campaign.set_statuses' list");
            string step = (Arg(ctx, 1).Type == LuaValueType.String ? Arg(ctx, 1).Read<string>() : "set statuses").Trim();
            var list = new List<StatusInfo>();
            for (int k = 1; given[k].Type != LuaValueType.Nil; k++)
            {
                if (given[k].Type != LuaValueType.Table) throw new DataError($"status {k} must be a table");
                var t = given[k].Read<LuaTable>();
                string name = (OptText(t, "name") ?? "").Trim();
                if (name.Length == 0 || name.Length > 60) throw new DataError($"status {k} needs a name of 1 to 60 letters");
                if (name == Models.CampaignPresets.NoStatus) throw new DataError($"status {k} can not be \"{name}\"");
                string color = OptText(t, "color") ?? "#ffffff";
                if (Hex(color) is null) throw new DataError($"status {k}'s color is \"#rrggbb\", not \"{color}\"");
                int thick = (int)Math.Clamp(OptNumber(t, "thickness") ?? 3, 0, Models.CampaignPresets.MaxThickness);
                int turns = Models.TurnTracker.CleanTurns((int)(OptNumber(t, "turns") ?? -1));
                bool numbered = t["numbered"].Type == LuaValueType.Boolean && t["numbered"].Read<bool>();
                bool drops = numbered && t["drops"].Type == LuaValueType.Boolean && t["drops"].Read<bool>();
                list.Add(new StatusInfo(name, color.ToLowerInvariant(), thick, turns, numbered, drops));
            }
            return _host.SetStatuses(list, step.Length == 0 ? "set statuses" : step) ? ctx.Return(list.Count) : ctx.Return(LuaValue.Nil, "only the DM changes statuses");
        });
        dm["campaign"] = camp;

        // json text in and out (a character exported from another app)
        var json = new LuaTable();
        json["decode"] = Fn("decode", ctx =>
        {
            var text = Text(ctx, 0, "dm.json.decode's text");
            if (text.Length > MaxTextFile) return ctx.Return(LuaValue.Nil, "the text is too big (2 MB at most)");
            try
            {
                var node = JsonNode.Parse(text, documentOptions: new System.Text.Json.JsonDocumentOptions { MaxDepth = 64 });
                return ctx.Return(ToLua(node));
            }
            catch (System.Text.Json.JsonException e) { return ctx.Return(LuaValue.Nil, "not json: " + e.Message); }
        });
        json["encode"] = Fn("encode", ctx => ctx.Return((FromLua(Arg(ctx, 0), 0, "dm.json.encode's value") ?? JsonValue.Create("")!).ToJsonString()));
        dm["json"] = json;

        // a text file the user picks (the addon never sees the path)
        var files = new LuaTable();
        files["open_text"] = Fn("open_text", ctx =>
        {
            var spec = TableArg(ctx, 0, "dm.files.open_text's description");
            var title = OptText(spec, "title") ?? "open a file";
            var exts = OptList(spec, "extensions");
            if (exts.Any(e => e.Length == 0 || e.Length > 10 || !e.All(char.IsLetterOrDigit)))
                throw new DataError("extensions are like \"json\" or \"txt\"");
            var open = OptFunc(spec, "on_open") ?? throw new DataError("dm.files.open_text needs on_open(text, name)");
            _host.PickTextFile(title, exts, (text, name) => { if (text is not null) Call(open, text, name ?? ""); });
            return 0;
        });
        // a text file shipped in the addon's own folder (its rules tables):
        // a plain file name, no folders, 2 MB at most
        files["bundled"] = Fn("bundled", ctx =>
        {
            var name = Text(ctx, 0, "dm.files.bundled's file name");
            if (name != Path.GetFileName(name) || name.StartsWith('.') || name.Length > 80 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new DataError($"dm.files.bundled: \"{name}\" is not a file name in the addon's folder");
            var path = Path.Combine(_folder, name);
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) return ctx.Return(LuaValue.Nil, $"{name} is not in the addon's folder");
                if (info.LinkTarget is not null) return ctx.Return(LuaValue.Nil, $"{name} is a link, not a file in the addon's folder");
                if (info.Length > MaxTextFile) return ctx.Return(LuaValue.Nil, $"{name} is too big (2 MB at most)");
                return ctx.Return(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ctx.Return(LuaValue.Nil, $"{name} can not be read: {ex.Message}"); }
        });
        dm["files"] = files;

        BuildUiApi(dm);
        return dm;
    }

    // the second argument of dm.map.edit's change: map.tick(ids),
    // map.clear_timed(ids), each returning { { pawn = id, status = name } }
    private static LuaTable PawnEditsTable(IPawnEdits edits)
    {
        static List<string> Ids(LuaFunctionExecutionContext ctx, LuaTable self)
        {
            var t = TableArg(ctx, Self(ctx, self), "a list of pawn ids");
            var ids = new List<string>();
            for (int i = 1; i <= t.ArrayLength; i++) ids.Add(t[i].Type == LuaValueType.String ? t[i].Read<string>() : throw new DataError("pawn ids must be strings"));
            return ids;
        }
        static LuaTable Gone(List<(string pawn, string status)> gone)
        {
            var list = new LuaTable();
            for (int i = 0; i < gone.Count; i++) { var g = new LuaTable(); g["pawn"] = gone[i].pawn; g["status"] = gone[i].status; list[i + 1] = g; }
            return list;
        }
        var m = new LuaTable();
        m["tick"] = Fn("tick", ctx => ctx.Return(Gone(edits.Tick(Ids(ctx, m)))));
        m["clear_timed"] = Fn("clear_timed", ctx => ctx.Return(Gone(edits.ClearTimed(Ids(ctx, m)))));
        return m;
    }

    private static LuaTable PawnToLua(PawnInfo p)
    {
        var t = new LuaTable();
        t["id"] = p.Id; t["x"] = p.X; t["y"] = p.Y; t["template"] = p.TemplateId; t["name"] = p.Name;
        t["side"] = p.Affiliation; t["hero"] = p.Hero; t["hidden"] = p.Hidden;
        var st = new LuaTable();
        for (int k = 0; k < p.Statuses.Count; k++) st[k + 1] = p.Statuses[k];
        t["statuses"] = st;
        t["numbers"] = NumbersToLua(p);
        return t;
    }

    // a numbered status's number by its name: { frightened = 2 }
    private static LuaTable NumbersToLua(PawnInfo p)
    {
        var n = new LuaTable();
        foreach (var (name, v) in p.Numbers ?? new Dictionary<string, int>()) n[name] = v;
        return n;
    }

    // ---- the schema UI: dm.bar, dm.panel, dm.settings, dm.pawn_menu ----

    private int _nextKey;

    private void BuildUiApi(LuaTable dm)
    {
        var bar = new LuaTable();
        bar["button"] = Fn("button", ctx =>
        {
            var spec = TableArg(ctx, 0, "dm.bar.button's description");
            string key = OptText(spec, "id") ?? $"button{++_nextKey}";
            string label = OptText(spec, "label") ?? throw new DataError("a bar button needs a label");
            string? tip = OptText(spec, "tip");
            bool active = OptBool(spec, "active");
            var click = OptFunc(spec, "on_click") ?? throw new DataError("a bar button needs on_click");
            bool slow = OptBool(spec, "slow");
            void Push() => _host.SetBarButton(key, new BarButtonSpec(label, tip, active, ClickCall(click, slow)));
            Push();
            var h = new LuaTable();
            h["set"] = Fn("set", c =>
            {
                var ch = TableArg(c, Self(c, h), "button.set's changes");
                label = OptText(ch, "label") ?? label;
                tip = OptText(ch, "tip") ?? tip;
                if (ch["active"].Type != LuaValueType.Nil) active = OptBool(ch, "active");
                if (ch["slow"].Type != LuaValueType.Nil) slow = OptBool(ch, "slow");
                click = OptFunc(ch, "on_click") ?? click;
                Push();
                return 0;
            });
            h["remove"] = Fn("remove", c => { _host.SetBarButton(key, null); return 0; });
            return ctx.Return(h);
        });
        dm["bar"] = bar;

        dm["panel"] = Fn("panel", ctx =>
        {
            var spec = TableArg(ctx, 0, "dm.panel's description");
            string key = OptText(spec, "id") ?? $"panel{++_nextKey}";
            string title = OptText(spec, "title") ?? throw new DataError("a panel needs a title");
            double width = Math.Clamp(OptNumber(spec, "width") ?? 260, 160, 900);
            double scale = Math.Clamp(OptNumber(spec, "scale") ?? 1, 1, 2);
            var content = new List<UiNode>();
            List<UiNode>? footer = null, header = null;
            void Push() => _host.SetPanel(key, new PanelSpec(title, width, content, footer, header, scale));
            Push();
            var h = new LuaTable();
            h["set"] = Fn("set", c => { content = Nodes(TableArg(c, Self(c, h), "panel.set's content"), "panel.set"); Push(); return 0; });
            h["title"] = Fn("title", c => { title = Text(c, Self(c, h), "panel.title's text"); Push(); return 0; });
            // pieces pinned at the bottom, out of the scrolling; nil or {} takes them away
            h["footer"] = Fn("footer", c =>
            {
                int at = Self(c, h);
                footer = c.ArgumentCount > at && c.GetArgument(at).TryRead<LuaTable>(out var ft) ? Nodes(ft, "panel.footer") : null;
                if (footer is { Count: 0 }) footer = null;
                Push();
                return 0;
            });
            // pieces pinned at the top, under the title, out of the scrolling; nil or {} takes them away
            h["header"] = Fn("header", c =>
            {
                int at = Self(c, h);
                header = c.ArgumentCount > at && c.GetArgument(at).TryRead<LuaTable>(out var ht) ? Nodes(ht, "panel.header") : null;
                if (header is { Count: 0 }) header = null;
                Push();
                return 0;
            });
            // text that rises and fades over a piece with that key (a button),
            // one at a time: panel.float(text, color, key)
            h["float"] = Fn("float", c =>
            {
                int at = Self(c, h);
                string text = Text(c, at, "panel.float's text");
                string? color = c.ArgumentCount > at + 1 && c.GetArgument(at + 1).TryRead<string>(out var fc) ? Hex(fc) : null;
                string? anchor = c.ArgumentCount > at + 2 && c.GetArgument(at + 2).TryRead<string>(out var fa) ? fa : null;
                _host.FloatPanelText(key, text, color, anchor);
                return 0;
            });
            h["show"] = Fn("show", c => { _host.ShowPanel(key, true); return 0; });
            h["hide"] = Fn("hide", c => { _host.ShowPanel(key, false); return 0; });
            h["toggle"] = Fn("toggle", c => { _host.ShowPanel(key, !_host.PanelShown(key)); return 0; });
            h["shown"] = Fn("shown", c => c.Return(_host.PanelShown(key)));
            h["remove"] = Fn("remove", c => { _host.SetPanel(key, null); return 0; });
            return ctx.Return(h);
        });

        var settings = new LuaTable();
        settings["category"] = Fn("category", ctx =>
        {
            var spec = TableArg(ctx, 0, "dm.settings.category's description");
            string title = OptText(spec, "title") ?? throw new DataError("a settings category needs a title");
            var items = new List<SettingSpec>();
            var keys = new HashSet<string>();
            for (int i = 1; i <= spec.ArrayLength; i++)
            {
                if (!spec[i].TryRead<LuaTable>(out var it)) throw new DataError($"setting {i} must be a table");
                var item = Setting(it, i);
                if (item.Kind != "section" && !keys.Add(item.Key)) throw new DataError($"two settings have the key \"{item.Key}\"");
                items.Add(item);
            }
            _host.SetSettingsCategory(new SettingsCategorySpec(title, items));
            return 0;
        });
        settings["get"] = Fn("get", ctx => ctx.Return(ToLua(_host.GetSetting(Text(ctx, 0, "dm.settings.get's key")))));
        dm["settings"] = settings;

        dm["strip"] = Fn("strip", ctx =>
        {
            var spec = Arg(ctx, 0).TryRead<LuaTable>(out var st) ? st : new LuaTable();
            string key = OptText(spec, "id") ?? $"strip{++_nextKey}";
            _host.SetStrip(key, new List<UiNode>());
            var h = new LuaTable();
            h["set"] = Fn("set", c => { _host.SetStrip(key, Nodes(TableArg(c, Self(c, h), "strip.set's content"), "strip.set")); return 0; });
            h["show"] = Fn("show", c => { _host.ShowStrip(key, true); return 0; });
            h["hide"] = Fn("hide", c => { _host.ShowStrip(key, false); return 0; });
            h["shown"] = Fn("shown", c => c.Return(_host.StripShown(key)));
            h["remove"] = Fn("remove", c => { _host.SetStrip(key, null); return 0; });
            return ctx.Return(h);
        });

        dm["map"].Read<LuaTable>()["mark"] = Fn("mark", ctx =>
        {
            var marks = new Dictionary<string, string>();
            if (Arg(ctx, 0).TryRead<LuaTable>(out var t))
                foreach (var kv in t)
                {
                    if (kv.Key.Type != LuaValueType.String || kv.Value.Type != LuaValueType.String) throw new DataError("dm.map.mark takes { [pawn id] = \"#rrggbb\" }");
                    marks[kv.Key.Read<string>()] = ColorText(kv.Value.Read<string>()) ?? throw new DataError($"dm.map.mark: \"{kv.Value.Read<string>()}\" is not a color like \"#ffb020\"");
                }
            _host.SetPawnMarks(marks);
            return 0;
        });

        dm["map"].Read<LuaTable>()["badge"] = Fn("badge", ctx =>
        {
            const string shape = "dm.map.badge takes { [pawn id] = { text = \"12\", color = \"#rrggbb\" } }";
            var badges = new Dictionary<string, PawnBadge>();
            if (Arg(ctx, 0).TryRead<LuaTable>(out var t))
                foreach (var kv in t)
                {
                    if (kv.Key.Type != LuaValueType.String || !kv.Value.TryRead<LuaTable>(out var b)) throw new DataError(shape);
                    var text = OptText(b, "text") ?? throw new DataError(shape);
                    if (text.Length > 24) throw new DataError("dm.map.badge: a badge's text is 24 characters at most");
                    var color = OptText(b, "color") ?? "#f0f0f5";
                    badges[kv.Key.Read<string>()] = new PawnBadge(text, ColorText(color) ?? throw new DataError($"dm.map.badge: \"{color}\" is not a color like \"#ffb020\""));
                }
            _host.SetPawnBadges(badges);
            return 0;
        });

        // combat text: dm.map.float(pawn id or { x, y }, "-5", "#ff5a5a", seconds) rises and fades
        // over that pawn (or cell) on this app's open map (nothing when the pawn is not there,
        // like a monster hidden from a player). reading only: nothing is saved or sent
        dm["map"].Read<LuaTable>()["float"] = Fn("float", ctx =>
        {
            var at = Arg(ctx, 0);
            string? id = at.Type == LuaValueType.String ? at.Read<string>() : null;
            (int X, int Y)? cell = null;
            if (id is null)
            {
                if (!at.TryRead<LuaTable>(out var ct) || OptNumber(ct, "x") is not { } fx || OptNumber(ct, "y") is not { } fy)
                    throw new DataError("dm.map.float takes a pawn id or a cell { x, y }, then the text");
                cell = ((int)Math.Floor(fx), (int)Math.Floor(fy));
            }
            var text = Text(ctx, 1, "dm.map.float's text");
            if (text.Length > 40) text = text[..40];
            var cv = Arg(ctx, 2);
            string? color = cv.Type == LuaValueType.String ? cv.Read<string>() : null;
            if (color is not null && ColorText(color) is null) throw new DataError($"dm.map.float: \"{color}\" is not a color like \"#ff5a5a\"");
            var col = color is null ? null : ColorText(color);
            var sv = Arg(ctx, 3);
            double? secs = sv.Type == LuaValueType.Number ? Math.Clamp(sv.Read<double>(), 0.5, 10) : null;
            return ctx.Return(id is not null ? _host.FloatPawnText(id, text, col, secs) : _host.FloatCellText(cell!.Value.X, cell.Value.Y, text, col, secs));
        });

        dm["hotkey"] = Fn("hotkey", ctx =>
        {
            var spec = TableArg(ctx, 0, "dm.hotkey's description");
            string id = OptText(spec, "id") ?? $"key{++_nextKey}";
            var press = OptFunc(spec, "on_press") ?? throw new DataError("a hotkey needs on_press");
            string? key = OptText(spec, "key");
            if (!_host.SetHotkey(id, key, () => Call(press))) throw new DataError($"\"{key}\" is not a key name (like \"N\", \"Space\" or \"F5\")");
            var h = new LuaTable();
            h["set"] = Fn("set", c =>
            {
                var k = Arg(c, Self(c, h));
                string? nk = k.Type == LuaValueType.String ? k.Read<string>() : null;
                return c.Return(_host.SetHotkey(id, nk, () => Call(press)));
            });
            h["remove"] = Fn("remove", c => { _host.SetHotkey(id, null, null); return 0; });
            return ctx.Return(h);
        });

        var statuses = new LuaTable();
        statuses["timed"] = Fn("timed", ctx => { _host.SetTimedStatuses(Arg(ctx, 0).Type != LuaValueType.Boolean || Arg(ctx, 0).Read<bool>()); return 0; });
        dm["statuses"] = statuses;

        var pawnMenu = new LuaTable();
        pawnMenu["section"] = Fn("section", ctx =>
        {
            var spec = TableArg(ctx, 0, "dm.pawn_menu.section's description");
            string title = OptText(spec, "title") ?? throw new DataError("a pawn menu section needs a title");
            var build = OptFunc(spec, "build") ?? throw new DataError("a pawn menu section needs build, a function(pawn) returning its content");
            double order = OptNumber(spec, "order") ?? 100;
            _host.SetPawnSection(new PawnSectionSpec(title, pawn =>
            {
                var r = Call(build, PawnToLua(pawn));
                if (r.Length == 0 || r[0].Type == LuaValueType.Nil) return new List<UiNode>();
                if (!r[0].TryRead<LuaTable>(out var t)) throw new AddonException($"the pawn menu section \"{title}\"'s build must return a table");
                try { return Nodes(t, "the pawn menu section"); }
                catch (DataError e) { throw new AddonException(e.Message); }
            }, order));
            return 0;
        });
        dm["pawn_menu"] = pawnMenu;
    }

    // ---- reading the addon's tables ----

    private static string? OptText(LuaTable t, string field)
    {
        var v = t[field];
        if (v.Type == LuaValueType.Nil) return null;
        if (v.Type == LuaValueType.String) return v.Read<string>();
        if (v.Type == LuaValueType.Number) return v.Read<double>().ToString(CultureInfo.InvariantCulture);
        throw new DataError($"{field} must be a string");
    }

    private static bool OptBool(LuaTable t, string field)
    {
        var v = t[field];
        if (v.Type == LuaValueType.Nil) return false;
        if (v.Type == LuaValueType.Boolean) return v.Read<bool>();
        throw new DataError($"{field} must be true or false");
    }

    private static double? OptNumber(LuaTable t, string field)
    {
        var v = t[field];
        if (v.Type == LuaValueType.Nil) return null;
        if (v.Type == LuaValueType.Number) return v.Read<double>();
        throw new DataError($"{field} must be a number");
    }

    private static LuaFunction? OptFunc(LuaTable t, string field)
    {
        var v = t[field];
        if (v.Type == LuaValueType.Nil) return null;
        if (v.TryRead<LuaFunction>(out var f)) return f;
        throw new DataError($"{field} must be a function");
    }

    private static List<string> OptList(LuaTable t, string field)
    {
        var v = t[field];
        var list = new List<string>();
        if (v.Type == LuaValueType.Nil) return list;
        if (!v.TryRead<LuaTable>(out var lt)) throw new DataError($"{field} must be a list");
        for (int i = 1; i <= lt.ArrayLength; i++)
            list.Add(lt[i].Type == LuaValueType.String ? lt[i].Read<string>() : throw new DataError($"{field} must be a list of strings"));
        return list;
    }

    private static LuaValue FromNet(object v) => v switch
    {
        bool b => b,
        double d => d,
        int i => i,
        string s => s,
        _ => LuaValue.Nil,
    };

    private Action? Click(LuaTable t, string field) => OptFunc(t, field) is { } f ? ClickCall(f, OptBool(t, "slow")) : null;
    private Action<object>? Change(LuaTable t) => OptFunc(t, "on_change") is { } f ? v => Call(f, FromNet(v)) : null;

    /// a list of UI pieces (a panel's content, a row, a pawn menu section)
    private List<UiNode> Nodes(LuaTable list, string where, int depth = 0)
    {
        if (depth > 8) throw new DataError($"{where} nests rows and lists deeper than 8");
        var nodes = new List<UiNode>();
        for (int i = 1; i <= list.ArrayLength; i++)
        {
            if (!list[i].TryRead<LuaTable>(out var t)) throw new DataError($"{where}: piece {i} must be a table");
            nodes.Add(Node(t, $"{where}: piece {i}", depth));
        }
        return nodes;
    }

    private UiNode Node(LuaTable t, string where, int depth)
    {
        string kind = OptText(t, "kind") ?? "text";
        if (!UiNode.Kinds.Contains(kind)) throw new DataError($"{where}: no kind \"{kind}\" (there are: {string.Join(", ", UiNode.Kinds)})");
        try
        {
            return kind switch
            {
                "text" => new UiNode { Kind = kind, Text = OptText(t, "text") ?? "", Style = OptText(t, "style"), Color = Hex(OptText(t, "color")), Tip = OptText(t, "tip") },
                "tag" => new UiNode
                {
                    Kind = kind, Text = OptText(t, "text") ?? "", Tip = OptText(t, "tip"),
                    Color = OptText(t, "color") is { } tc && System.Text.RegularExpressions.Regex.IsMatch(tc, "^#[0-9a-fA-F]{6}$") ? tc
                        : throw new DataError("a tag's color is \"#rrggbb\""),
                },
                "section" => new UiNode
                {
                    Kind = kind, Text = OptText(t, "title") ?? OptText(t, "text") ?? "", Sub = OptText(t, "description"), Key = OptText(t, "key"),
                    Collapsible = OptBool(t, "collapsible"), Collapsed = OptBool(t, "collapsed"),
                },
                "icon" => new UiNode
                {
                    Kind = kind, Icon = OptText(t, "icon") is { } ic && AddonIcons.Paths.ContainsKey(ic) ? ic
                        : throw new DataError($"no icon \"{OptText(t, "icon")}\" (there are: {string.Join(", ", AddonIcons.Names)})"),
                    Text = OptText(t, "text"), Tip = OptText(t, "tip"), Color = Hex(OptText(t, "color")), Style = OptText(t, "style"),
                },
                "divider" => new UiNode { Kind = kind },
                "button" => new UiNode
                {
                    Kind = kind, Label = OptText(t, "label") ?? throw new DataError("a button needs a label"), Style = OptText(t, "style"),
                    Tip = OptText(t, "tip"), Enabled = t["enabled"].Type == LuaValueType.Nil || OptBool(t, "enabled"), OnClick = Click(t, "on_click"),
                    Key = OptText(t, "key"),
                },
                "column" => new UiNode
                {
                    Kind = kind, Width = OptNumber(t, "width") is { } cw ? Math.Clamp(cw, 60, 1200) : null,
                    Items = t["items"].TryRead<LuaTable>(out var ci) ? Nodes(ci, where, depth + 1) : Nodes(t, where, depth + 1),
                },
                "row" => new UiNode { Kind = kind, Items = t["items"].TryRead<LuaTable>(out var ri) ? Nodes(ri, where, depth + 1) : Nodes(t, where, depth + 1) },
                "color" => new UiNode { Kind = kind, Label = OptText(t, "label"), StringValue = Hex(OptText(t, "value")), Tip = OptText(t, "tip"), OnChange = Change(t),
                    Clearable = OptBool(t, "clearable") },
                "toggle" => new UiNode { Kind = kind, Label = OptText(t, "label") ?? "", BoolValue = OptBool(t, "value"), Tip = OptText(t, "tip"), OnChange = Change(t) },
                "number" => new UiNode
                {
                    Kind = kind, Label = OptText(t, "label"), NumberValue = OptNumber(t, "value") ?? 0, Min = OptNumber(t, "min") ?? -999999,
                    Max = OptNumber(t, "max") ?? 999999, Tip = OptText(t, "tip"), OnChange = Change(t),
                    Relative = t["relative"].Type == LuaValueType.Boolean && t["relative"].Read<bool>(),
                },
                "textbox" => new UiNode { Kind = kind, Label = OptText(t, "label"), StringValue = OptText(t, "value") ?? "", Placeholder = OptText(t, "placeholder"), Tip = OptText(t, "tip"), OnChange = Change(t),
                    Suggestions = OptList(t, "suggestions") },
                "choice" => new UiNode { Kind = kind, Label = OptText(t, "label"), Options = OptList(t, "options"), Disabled = OptList(t, "disabled"), StringValue = OptText(t, "value"), OnChange = Change(t),
                    Style = OptText(t, "style"), Tip = OptText(t, "tip") },
                "portrait" => new UiNode
                {
                    Kind = kind, Text = OptText(t, "text") ?? "", Sub = OptText(t, "sub"), PawnId = OptText(t, "pawn"), Tip = OptText(t, "tip"),
                    Active = OptBool(t, "active"), Dim = OptBool(t, "dim"), OnClick = Click(t, "on_click"),
                },
                // cells in rows of `columns` (a calendar month); headers over the columns
                "grid" => new UiNode
                {
                    Kind = kind, Columns = (int)Math.Clamp(OptNumber(t, "columns") ?? 7, 1, 12), Options = OptList(t, "headers"),
                    Items = t["items"].TryRead<LuaTable>(out var gi) ? Items(gi, where, depth) : new List<UiNode>(),
                    CellStyle = t["cell_style"].Type == LuaValueType.Nil ? null
                        : t["cell_style"].TryRead<LuaTable>(out var gs) ? CellStyleOf(gs, "cell_style") : throw new DataError("cell_style must be a table"),
                    OnMove = OptFunc(t, "on_move") is { } mv ? (a, b) => Call(mv, a, b) : null,
                    Widths = GridWidths(t),
                    CellHeight = OptNumber(t, "cell_height") is { } chh ? Math.Clamp(chh, 8, 200) : null,
                    CellWidth = OptNumber(t, "cell_width") is { } cww ? Math.Clamp(cww, 30, 600) : null,
                },
                "list" => new UiNode
                {
                    Kind = kind, Empty = OptText(t, "empty"),
                    Items = t["items"].TryRead<LuaTable>(out var li) ? Items(li, where, depth) : new List<UiNode>(),
                },
                _ => throw new DataError($"{where}: no kind \"{kind}\""),
            };
        }
        catch (DataError e) when (!e.Message.StartsWith(where, StringComparison.Ordinal)) { throw new DataError($"{where} ({kind}): {e.Message}"); }
    }

    // ---- grid cell styles (CellStyle) ----

    /// "#rgb", "#rrggbb" or "#rrggbbaa", lowercase, or null
    public static string? AlphaColor(string s)
    {
        if (ColorText(s) is { } c) return c;
        s = s.Trim().ToLowerInvariant();
        return s.Length == 9 && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit) ? s : null;
    }

    private static string? StyleColor(LuaTable t, string field, string where)
    {
        var v = OptText(t, field);
        if (v is null) return null;
        return AlphaColor(v) ?? throw new DataError($"{where}: {field} is a color like \"#ffb020\" or \"#ffb02080\", not \"{v}\"");
    }

    /// every key of t is one of allowed (so a typo is an error, not ignored)
    private static void OnlyFields(LuaTable t, string[] allowed, string where)
    {
        foreach (var kv in t)
        {
            if (kv.Key.Type == LuaValueType.Number) continue; // a list's items
            var k = kv.Key.Type == LuaValueType.String ? kv.Key.Read<string>() : kv.Key.ToString();
            if (!allowed.Contains(k)) throw new DataError($"{where}: no field \"{k}\" (there are: {string.Join(", ", allowed)})");
        }
    }

    private static double Frac(LuaTable t, string field, double def) => Math.Clamp(OptNumber(t, field) ?? def, 0, 1);

    private static CellBorder? BorderOf(LuaTable t, string field, string where)
    {
        var v = t[field];
        if (v.Type == LuaValueType.Nil) return null;
        if (!v.TryRead<LuaTable>(out var b)) throw new DataError($"{where}: {field} must be a table like {{ color = \"#ffffff\", width = 2, dash = \"dashed\" }}");
        OnlyFields(b, ["color", "width", "dash"], $"{where}: {field}");
        var dash = OptText(b, "dash");
        if (dash is not null && !CellStyle.Dashes.Contains(dash)) throw new DataError($"{where}: {field}'s dash is one of {string.Join(", ", CellStyle.Dashes)}");
        return new CellBorder(StyleColor(b, "color", $"{where}: {field}"), OptNumber(b, "width") is { } w ? Math.Clamp(w, 0, 6) : null, dash);
    }

    private static CellStyle CellStyleOf(LuaTable t, string where, bool allowHover = true)
    {
        OnlyFields(t, allowHover ? CellStyle.Fields : CellStyle.Fields.Where(f => f != "hover").ToArray(), where);
        var align = OptText(t, "text_align");
        if (align is not null && align is not ("left" or "center")) throw new DataError($"{where}: text_align is left or center");
        Dictionary<string, string>? corners = null;
        if (t["corners"].Type != LuaValueType.Nil)
        {
            if (!t["corners"].TryRead<LuaTable>(out var ct)) throw new DataError($"{where}: corners must be a table like {{ bottom_right = \"#f2c94c\" }}");
            OnlyFields(ct, CellStyle.CornerNames, $"{where}: corners");
            corners = new();
            foreach (var name in CellStyle.CornerNames) if (StyleColor(ct, name, $"{where}: corners") is { } cc) corners[name] = cc;
        }
        List<CellIcon>? icons = null;
        if (t["icons"].Type != LuaValueType.Nil)
        {
            if (!t["icons"].TryRead<LuaTable>(out var it)) throw new DataError($"{where}: icons must be a list");
            icons = new();
            for (int i = 1; i <= Math.Min(it.ArrayLength, 16); i++)
            {
                if (!it[i].TryRead<LuaTable>(out var ic)) throw new DataError($"{where}: icon {i} must be a table");
                OnlyFields(ic, ["icon", "x", "y", "size", "color"], $"{where}: icon {i}");
                var name = OptText(ic, "icon");
                if (name is null || !AddonIcons.Paths.ContainsKey(name)) throw new DataError($"{where}: icon {i}: no icon \"{name}\" (there are: {string.Join(", ", AddonIcons.Names)})");
                icons.Add(new CellIcon(name, Frac(ic, "x", 0.85), Frac(ic, "y", 0.2), Math.Clamp(OptNumber(ic, "size") ?? 12, 6, 48), StyleColor(ic, "color", $"{where}: icon {i}")));
            }
        }
        List<CellShape>? shapes = null;
        if (t["shapes"].Type != LuaValueType.Nil)
        {
            if (!t["shapes"].TryRead<LuaTable>(out var st)) throw new DataError($"{where}: shapes must be a list");
            shapes = new();
            for (int i = 1; i <= Math.Min(st.ArrayLength, 32); i++)
            {
                string sw = $"{where}: shape {i}";
                if (!st[i].TryRead<LuaTable>(out var sh)) throw new DataError($"{sw} must be a table");
                var kind = OptText(sh, "kind");
                if (kind is null || !CellStyle.ShapeKinds.Contains(kind)) throw new DataError($"{sw}: kind is one of {string.Join(", ", CellStyle.ShapeKinds)}");
                string[] coordNames = kind switch
                {
                    "line" => ["x1", "y1", "x2", "y2"],
                    "triangle" => ["x1", "y1", "x2", "y2", "x3", "y3"],
                    _ => ["x", "y", "w", "h"],
                };
                OnlyFields(sh, [.. coordNames, "kind", "color", "width", "filled", "over"], sw);
                var coords = coordNames.Select(n => OptNumber(sh, n) is { } v ? Math.Clamp(v, 0, 1) : throw new DataError($"{sw} ({kind}) needs {string.Join(", ", coordNames)}")).ToList();
                var color = StyleColor(sh, "color", sw) ?? throw new DataError($"{sw} needs a color");
                bool filled = sh["filled"].Type == LuaValueType.Nil || OptBool(sh, "filled");
                shapes.Add(new CellShape(kind, coords, color, Math.Clamp(OptNumber(sh, "width") ?? 1, 0.5, 6), filled && kind != "line", OptBool(sh, "over")));
            }
        }
        CellStyle? hover = null;
        if (allowHover && t["hover"].Type != LuaValueType.Nil)
            hover = t["hover"].TryRead<LuaTable>(out var ht) ? CellStyleOf(ht, $"{where}: hover", false) : throw new DataError($"{where}: hover must be a table");
        return new CellStyle
        {
            Fill = StyleColor(t, "fill", where), TextColor = StyleColor(t, "text_color", where), SubColor = StyleColor(t, "sub_color", where),
            TextAlign = align, Corners = corners, CornerSize = OptNumber(t, "corner_size") is { } cz ? Math.Clamp(cz, 0.05, 1) : null,
            Border = BorderOf(t, "border", where), SelectedBorder = BorderOf(t, "selected_border", where),
            Icons = icons, Shapes = shapes, Hover = hover,
        };
    }

    private static string? Hex(string? c) => c is not null && System.Text.RegularExpressions.Regex.IsMatch(c, "^#[0-9a-fA-F]{6}$") ? c : null;

    /// a grid's `widths`: a pixel width for each column from the first (8 to 400)
    private static List<double>? GridWidths(LuaTable t)
    {
        if (t["widths"].Type == LuaValueType.Nil) return null;
        if (!t["widths"].TryRead<LuaTable>(out var w)) throw new DataError("a grid's widths is a list of numbers");
        var o = new List<double>();
        for (int i = 1; i <= Math.Min(w.ArrayLength, 12); i++)
        {
            if (!w[i].TryRead<double>(out var d)) throw new DataError($"a grid's widths: {i} is not a number");
            o.Add(Math.Clamp(d, 8, 400));
        }
        return o;
    }

    private List<UiNode> Items(LuaTable list, string where, int depth)
    {
        var items = new List<UiNode>();
        for (int i = 1; i <= list.ArrayLength; i++)
        {
            if (!list[i].TryRead<LuaTable>(out var t)) throw new DataError($"{where}: list item {i} must be a table");
            items.Add(new UiNode
            {
                Kind = "item", Text = OptText(t, "text") ?? "", Sub = OptText(t, "sub"), PawnId = OptText(t, "pawn"), Tip = OptText(t, "tip"),
                Active = OptBool(t, "active"), Dim = OptBool(t, "dim"), OnClick = Click(t, "on_click"),
                Color = Hex(OptText(t, "color")), Fill = Hex(OptText(t, "fill")), Outline = Hex(OptText(t, "outline")),
                Icon = OptText(t, "icon") is { } ii && AddonIcons.Paths.ContainsKey(ii) ? ii : null,
                Parts = t["parts"].TryRead<LuaTable>(out var pt) ? Nodes(pt, $"{where}: list item {i}", depth + 1) : new List<UiNode>(),
                Right = t["right"].TryRead<LuaTable>(out var r) ? Nodes(r, $"{where}: list item {i}", depth + 1) : new List<UiNode>(),
                // a grid cell's look (a list item ignores it)
                CellStyle = t["style"].TryRead<LuaTable>(out var cs) ? CellStyleOf(cs, $"{where}: item {i}'s style") : null,
                Check = t["check"].Type == LuaValueType.Nil ? null
                    : t["check"].TryRead<bool>(out var ck) ? ck : throw new DataError($"{where}: item {i}'s check is true or false"),
            });
        }
        return items;
    }

    private static SettingSpec Setting(LuaTable t, int i)
    {
        string kind = OptText(t, "kind") ?? "toggle";
        if (!SettingSpec.Kinds.Contains(kind)) throw new DataError($"setting {i}: no kind \"{kind}\" (there are: {string.Join(", ", SettingSpec.Kinds)})");
        string label = OptText(t, "label") ?? OptText(t, "title") ?? "";
        if (kind == "section") return new SettingSpec { Kind = kind, Label = label };
        string key = OptText(t, "key") ?? throw new DataError($"setting {i} ({label}) needs a key");
        var options = OptList(t, "options");
        JsonNode? def = kind switch
        {
            "toggle" => JsonValue.Create(OptBool(t, "default")),
            "number" => JsonValue.Create(OptNumber(t, "default") ?? 0),
            "choice" => JsonValue.Create(OptText(t, "default") ?? options.FirstOrDefault() ?? ""),
            "color" => JsonValue.Create(ColorText(OptText(t, "default") ?? "#ffffff") ?? throw new DataError($"setting {i} ({label}): default must be a color like \"#ffb020\"")),
            _ => JsonValue.Create(OptText(t, "default") ?? ""),
        };
        if (kind == "choice" && options.Count == 0) throw new DataError($"setting {i} ({label}) needs options");
        return new SettingSpec
        {
            Kind = kind, Key = key, Label = label, Hint = OptText(t, "hint"), Default = def,
            Min = OptNumber(t, "min") ?? -999999, Max = OptNumber(t, "max") ?? 999999, Options = options,
        };
    }

    /// "#rgb" or "#rrggbb" as "#rrggbb", or null
    public static string? ColorText(string s)
    {
        s = s.Trim().ToLowerInvariant();
        if (s.Length == 4 && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit)) return $"#{s[1]}{s[1]}{s[2]}{s[2]}{s[3]}{s[3]}";
        if (s.Length == 7 && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit)) return s;
        return null;
    }

    // ---- json <-> lua ----

    /// json to a Lua value: objects and arrays become tables (arrays from 1)
    public static LuaValue ToLua(JsonNode? n)
    {
        switch (n)
        {
            case null: return LuaValue.Nil;
            case JsonObject o:
            {
                var t = new LuaTable();
                foreach (var (k, v) in o) if (v is not null) t[k] = ToLua(v);
                return t;
            }
            case JsonArray a:
            {
                var t = new LuaTable();
                for (int i = 0; i < a.Count; i++) if (a[i] is not null) t[i + 1] = ToLua(a[i]);
                return t;
            }
            case JsonValue v:
                if (v.TryGetValue<bool>(out var b)) return b;
                if (v.TryGetValue<string>(out var s)) return s;
                if (v.TryGetValue<double>(out var d)) return d;
                // numbers made in this run keep their .NET type (a Lua 20 is a long)
                if (v.TryGetValue<long>(out var l)) return (double)l;
                if (v.TryGetValue<int>(out var n32)) return (double)n32;
                if (v.TryGetValue<decimal>(out var m)) return (double)m;
                if (v.TryGetValue<float>(out var f)) return (double)f;
                if (v.GetValueKind() == System.Text.Json.JsonValueKind.Number && double.TryParse(v.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pd)) return pd;
                return v.ToJsonString();
        }
        return LuaValue.Nil;
    }

    /// a Lua value to json, for saving: a table with only 1..n keys becomes
    /// an array, any other table an object (number keys as text). functions
    /// and other values that can not be saved are an error
    public static JsonNode? FromLua(LuaValue v, int depth, string where)
    {
        if (depth > MaxDepth) throw new DataError($"{where} nests deeper than {MaxDepth} (does a table hold itself?)");
        switch (v.Type)
        {
            case LuaValueType.Nil: return null;
            case LuaValueType.Boolean: return JsonValue.Create(v.Read<bool>());
            case LuaValueType.String: return JsonValue.Create(v.Read<string>());
            case LuaValueType.Number:
            {
                double d = v.Read<double>();
                if (double.IsNaN(d) || double.IsInfinity(d)) throw new DataError($"{where} has a number that can not be saved ({d})");
                return d == Math.Floor(d) && Math.Abs(d) < 9e15 ? JsonValue.Create((long)d) : JsonValue.Create(d);
            }
            case LuaValueType.Table:
            {
                var t = v.Read<LuaTable>();
                if (t.HashMapCount == 0 && t.ArrayLength > 0)
                {
                    var a = new JsonArray();
                    for (int i = 1; i <= t.ArrayLength; i++) a.Add(FromLua(t[i], depth + 1, where));
                    return a;
                }
                var o = new JsonObject();
                foreach (var kv in t)
                {
                    string key = kv.Key.Type switch
                    {
                        LuaValueType.String => kv.Key.Read<string>(),
                        LuaValueType.Number => kv.Key.Read<double>().ToString(CultureInfo.InvariantCulture),
                        _ => throw new DataError($"{where} has a {kv.Key.Type.ToString().ToLowerInvariant()} as a key; only strings and numbers can be saved"),
                    };
                    var val = FromLua(kv.Value, depth + 1, where);
                    if (val is not null) o[key] = val;
                }
                return o;
            }
            default:
                throw new DataError($"{where} holds a {v.Type.ToString().ToLowerInvariant()}, which can not be saved");
        }
    }
}
