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
public sealed class AddonException(string message) : Exception(message);

/// one running Lua addon (agent/plugins.md): its own sandboxed Lua state
/// (only the basic, string, table and math libraries, without dofile,
/// loadfile, load or require: no files, network or .NET), and the `dm` API
/// table its main file gets as `...`. every call into Lua has a time limit;
/// running past it stops the call with an error the addon can not catch.
/// LuaCSharp runs synchronously here: the API has nothing to wait on
public sealed class LuaAddon
{
    /// how long one call into an addon may run (an event, a click)
    public static int CallLimitMs = 500;
    /// how long its main file may run when it starts
    public static int StartLimitMs = 2000;
    /// how deep saved data may nest (and where a table that holds itself stops)
    private const int MaxDepth = 64;

    private readonly LuaState _state;
    private readonly IPluginHost _host;
    private readonly Dictionary<string, List<LuaFunction>> _handlers = new();
    private bool _stopped;

    private LuaAddon(IPluginHost host)
    {
        _host = host;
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
    public static LuaAddon Start(string mainFile, IPluginHost host)
    {
        string source;
        try { source = File.ReadAllText(mainFile); }
        catch (Exception ex) { throw new AddonException($"{Path.GetFileName(mainFile)} can not be read: {ex.Message}"); }
        var addon = new LuaAddon(host);
        Run(StartLimitMs, ct =>
        {
            var chunk = addon._state.Load(source, "@" + Path.GetFileName(mainFile), null);
            addon._state.CallAsync(chunk, [addon.BuildApi()], ct).GetAwaiter().GetResult();
        });
        host.MapChanged += addon.OnMapChanged;
        return addon;
    }

    /// switched off or the app closes: its "stop" handlers run, then nothing more
    public void Stop()
    {
        if (_stopped) return;
        _host.MapChanged -= OnMapChanged;
        try { Fire("stop"); }
        finally { _stopped = true; }
    }

    private void OnMapChanged() => Fire("map_changed");

    /// runs the handlers for an event. throws AddonException when one fails
    public void Fire(string name, params LuaValue[] args)
    {
        if (_stopped || !_handlers.TryGetValue(name, out var list)) return;
        foreach (var fn in list.ToList()) Call(fn, args);
    }

    /// calls an addon function (a handler, a click) with the time limit
    public LuaValue[] Call(LuaFunction fn, params LuaValue[] args)
    {
        if (_stopped) return [];
        LuaValue[] result = [];
        Run(CallLimitMs, ct => result = _state.CallAsync(fn, args, ct).GetAwaiter().GetResult());
        return result;
    }

    private static void Run(int limitMs, Action<CancellationToken> call)
    {
        using var cts = new CancellationTokenSource(limitMs);
        try { call(cts.Token); }
        catch (AddonException) { throw; }
        catch (OperationCanceledException) { throw new AddonException($"it ran longer than {limitMs / 1000.0:0.#} s and was stopped"); }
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

    private static LuaFunction Fn(string name, Func<LuaFunctionExecutionContext, int> body) =>
        new(name, (ctx, ct) => new(body(ctx)));

    private static string Text(LuaFunctionExecutionContext ctx, int i, string what)
    {
        var v = ctx.ArgumentCount > i ? ctx.GetArgument(i) : LuaValue.Nil;
        if (v.Type == LuaValueType.String) return v.Read<string>();
        throw new LuaRuntimeException(ctx.State, $"{what} must be a string");
    }

    private static LuaFunction Func(LuaFunctionExecutionContext ctx, int i, string what)
    {
        var v = ctx.ArgumentCount > i ? ctx.GetArgument(i) : LuaValue.Nil;
        if (v.TryRead<LuaFunction>(out var f)) return f;
        throw new LuaRuntimeException(ctx.State, $"{what} must be a function");
    }

    private static readonly string[] Events = ["map_changed", "stop"];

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
        dm["on"] = Fn("on", ctx =>
        {
            var name = Text(ctx, 0, "dm.on's event");
            if (!Events.Contains(name)) throw new LuaRuntimeException(ctx.State, $"dm.on: no event \"{name}\" (there are: {string.Join(", ", Events)})");
            var fn = Func(ctx, 1, "dm.on's handler");
            if (!_handlers.TryGetValue(name, out var list)) _handlers[name] = list = new();
            list.Add(fn);
            return 0;
        });

        var map = new LuaTable();
        map["name"] = Fn("name", ctx => ctx.Return(_host.MapName));
        map["pawns"] = Fn("pawns", ctx =>
        {
            var list = new LuaTable();
            int i = 1;
            foreach (var p in _host.Pawns)
            {
                var t = new LuaTable();
                t["id"] = p.Id; t["x"] = p.X; t["y"] = p.Y; t["template"] = p.TemplateId; t["name"] = p.Name;
                t["side"] = p.Affiliation; t["hero"] = p.Hero; t["hidden"] = p.Hidden;
                var st = new LuaTable();
                for (int k = 0; k < p.Statuses.Count; k++) st[k + 1] = p.Statuses[k];
                t["statuses"] = st;
                list[i++] = t;
            }
            return ctx.Return(list);
        });
        map["data"] = Fn("data", ctx => ctx.Return(ToLua(_host.MapData)));
        map["edit"] = new LuaFunction("edit", (ctx, ct) =>
        {
            var step = Text(ctx, 0, "dm.map.edit's step name");
            var fn = Func(ctx, 1, "dm.map.edit's change");
            bool done = _host.EditMap(step, data =>
            {
                var table = ToLua(data).Read<LuaTable>();
                ctx.State.CallAsync(fn, [table], ct).GetAwaiter().GetResult();
                JsonObject back;
                try { back = FromLua(table, 0, "the map data") as JsonObject ?? new JsonObject(); }
                catch (DataError e) { throw new LuaRuntimeException(ctx.State, e.Message); }
                data.Clear();
                foreach (var (k, v) in back.ToList()) { back.Remove(k); data[k] = v; }
            });
            return new(ctx.Return(done));
        });
        dm["map"] = map;
        return dm;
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
