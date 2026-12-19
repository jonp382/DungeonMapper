using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DungeonMapper.PluginSupport;

/// a plugin folder's plugin.json
public sealed class PluginManifest
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    /// the addon API it was written for ("1.0")
    [JsonPropertyName("api")] public string Api { get; set; } = "";
    /// its main Lua file, in the same folder
    [JsonPropertyName("main")] public string Main { get; set; } = "";
    /// addons it can not run without: started first, and it stops when one does
    [JsonPropertyName("requires")] public List<string>? Requires { get; set; }
    /// addons it uses when they are on (started first when they will start)
    [JsonPropertyName("optional")] public List<string>? Optional { get; set; }
    [JsonPropertyName("author")] public string? Author { get; set; }
    /// a line or two on what it does (the addon browser shows it)
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("url")] public string? Url { get; set; }
}

[JsonSerializable(typeof(PluginManifest))]
internal partial class PluginJson : JsonSerializerContext { }

public enum PluginState
{
    /// found, switched off in settings
    Off,
    /// running
    On,
    /// could not be read, loaded or started, or threw: Error says why
    Failed,
    /// written for an addon API this app does not have
    Incompatible,
}

/// one plugin folder and what became of it
public sealed class PluginEntry
{
    public required string Folder { get; init; }
    public PluginManifest? Manifest { get; init; }
    public string Id => Manifest?.Id ?? Path.GetFileName(Folder);
    public string Name => string.IsNullOrWhiteSpace(Manifest?.Name) ? Id : Manifest!.Name;
    public PluginState State { get; internal set; }
    public string? Error { get; internal set; }
    internal LuaAddon? Instance;
    /// what Start registered, undone when it is switched off (newest first)
    internal readonly List<Action> Undo = new();
}

/// finds, starts and stops plugins: Lua addons (agent/plugins.md). an addon
/// that errors or runs too long is stopped and marked failed; the app
/// carries on
public sealed class PluginManager
{
    public string Folder { get; }
    public IReadOnlyList<PluginEntry> Plugins => _plugins;
    private readonly List<PluginEntry> _plugins = new();
    private readonly Func<PluginManager, PluginEntry, IPluginHost> _hostFor;

    /// a plugin failed (it threw, or would not load): the window says so
    public event Action<PluginEntry>? Failed;

    public PluginManager(string folder, Func<PluginManager, PluginEntry, IPluginHost> hostFor)
    {
        Folder = folder;
        _hostFor = hostFor;
    }

    /// the plugins folder next to the program
    public static string DefaultFolder() => Path.Combine(AppContext.BaseDirectory, "plugins");

    private static readonly Regex IdShape = new("^[a-z0-9][a-z0-9-]{0,39}$", RegexOptions.CultureInvariant);

    /// a plugin id: lowercase letters, digits and dashes, up to 40
    public static bool ValidId(string? id) => id is not null && IdShape.IsMatch(id);

    /// reads plugins/*/plugin.json for folders not seen yet (nothing runs
    /// yet) and returns the new entries. a folder without one is not a
    /// plugin and is skipped. its Lua is read each time it is switched on, so
    /// switching it off and on runs a changed addon
    public List<PluginEntry> Discover()
    {
        var found = new List<PluginEntry>();
        if (!Directory.Exists(Folder)) return found;
        foreach (var dir in Directory.GetDirectories(Folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            if (_plugins.Any(p => p.Folder == dir)) continue;
            // the addon browser's half-done installs (.install-*, .old-*)
            if (Path.GetFileName(dir).StartsWith('.')) continue;
            var file = Path.Combine(dir, "plugin.json");
            if (!File.Exists(file)) continue;
            PluginManifest? m = null;
            string? error = null;
            try { m = JsonSerializer.Deserialize(File.ReadAllText(file), PluginJson.Default.PluginManifest); }
            catch (Exception ex) { error = $"plugin.json can not be read: {ex.Message}"; }
            if (error is null) error = Check(m);
            if (error is null && _plugins.Any(p => p.Id == m!.Id)) error = $"another plugin already has the id \"{m!.Id}\"";
            var entry = new PluginEntry { Folder = dir, Manifest = error is null ? m : null, State = PluginState.Off };
            if (error is not null) { entry.State = PluginState.Failed; entry.Error = error; }
            else if (!Compatible(m!.Api)) { entry.State = PluginState.Incompatible; entry.Error = $"written for addon API {m.Api}, this app has {AddonApi.Version}"; }
            _plugins.Add(entry);
            found.Add(entry);
        }
        return found;
    }

    private static string? Check(PluginManifest? m)
    {
        if (m is null) return "plugin.json is empty";
        if (!IdShape.IsMatch(m.Id)) return "plugin.json needs an id: lowercase letters, digits and dashes";
        if (string.IsNullOrWhiteSpace(m.Main) || m.Main != Path.GetFileName(m.Main) || !m.Main.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
            return "plugin.json needs a main: the addon's .lua file in its folder";
        foreach (var (list, field) in new[] { (m.Requires, "requires"), (m.Optional, "optional") })
            foreach (var id in list ?? new())
            {
                if (!IdShape.IsMatch(id ?? "")) return $"plugin.json's {field} lists \"{id}\", which is not an addon id";
                if (id == m.Id) return $"plugin.json's {field} lists the addon itself";
            }
        return null;
    }

    /// the same major, and a minor this app has
    public static bool Compatible(string api)
    {
        var parts = api.Split('.');
        return parts.Length == 2 && int.TryParse(parts[0], out int major) && int.TryParse(parts[1], out int minor)
            && major == AddonApi.Major && minor >= 0 && minor <= AddonApi.Minor;
    }

    /// an addon switched on, off or failed (other addons hear "addons_changed")
    public event Action? Changed;

    public PluginEntry? Find(string id) => _plugins.FirstOrDefault(p => p.Id == id);

    /// drops a plugin that is not on from the list, so Discover reads its
    /// folder again (after the addon browser replaced or removed it)
    public bool Forget(PluginEntry p)
    {
        if (p.State == PluginState.On) return false;
        bool gone = _plugins.Remove(p);
        if (gone) Changed?.Invoke();
        return gone;
    }

    /// the addons p requires, and theirs, nearest first
    public List<PluginEntry> Needs(PluginEntry p)
    {
        var result = new List<PluginEntry>();
        void Walk(PluginEntry e)
        {
            foreach (var id in e.Manifest?.Requires ?? new())
                if (Find(id) is { } d && d != p && !result.Contains(d)) { result.Add(d); Walk(d); }
        }
        Walk(p);
        return result;
    }

    /// switches a plugin on: first what it requires (and the optional ones
    /// that will start anyway), then it reads and runs its main Lua file.
    /// keepOff: addons the user switched off, never started for another.
    /// false (and the entry says why) when it can not
    public bool Enable(PluginEntry p, IReadOnlyCollection<string>? keepOff = null)
    {
        bool ok = Enable(p, keepOff ?? Array.Empty<string>(), new List<string>());
        Changed?.Invoke();
        return ok;
    }

    private bool Enable(PluginEntry p, IReadOnlyCollection<string> keepOff, List<string> path)
    {
        if (p.State == PluginState.On) return true;
        if (p.State == PluginState.Incompatible || p.Manifest is null) return false;
        if (path.Contains(p.Id))
            return Refuse(p, $"{LoopText}{string.Join(" → ", path.SkipWhile(x => x != p.Id).Append(p.Id))}");
        path.Add(p.Id);
        try
        {
            foreach (var id in p.Manifest.Requires ?? new())
            {
                var d = Find(id);
                if (d is null) return Refuse(p, $"it needs the {id} addon, which is not installed");
                if (d.State == PluginState.On) continue;
                if (keepOff.Contains(id)) return Refuse(p, $"it needs {d.Name}, which is switched off");
                if (!Enable(d, keepOff, path))
                    return Refuse(p, d.Error?.StartsWith(LoopText, StringComparison.Ordinal) == true ? d.Error : $"it needs {d.Name}, which did not start: {d.Error}");
            }
            foreach (var id in p.Manifest.Optional ?? new())
                if (Find(id) is { State: PluginState.Off } d && !keepOff.Contains(id) && !path.Contains(id))
                    Enable(d, keepOff, path);
        }
        finally { path.RemoveAt(path.Count - 1); }
        try
        {
            var main = Path.Combine(p.Folder, p.Manifest.Main);
            if (!File.Exists(main)) throw new AddonException($"{p.Manifest.Main} is missing from its folder");
            p.State = PluginState.On;
            p.Error = null;
            p.Instance = LuaAddon.Start(main, _hostFor(this, p), new Links(this, p));
            return true;
        }
        catch (Exception ex)
        {
            Fail(p, ex);
            return false;
        }
    }

    private const string LoopText = "its requires go round in a loop: ";

    // not started for a reason outside it (a missing or switched off need)
    private bool Refuse(PluginEntry p, string why)
    {
        p.State = PluginState.Failed;
        p.Error = why;
        return false;
    }

    /// switches a plugin off: first the addons that require it, then it
    /// stops and everything it registered goes. returns those others
    public List<PluginEntry> Disable(PluginEntry p)
    {
        var also = new List<PluginEntry>();
        DisableWith(p, also, null);
        Changed?.Invoke();
        return also;
    }

    private void DisableWith(PluginEntry p, List<PluginEntry> also, string? why)
    {
        if (p.State != PluginState.On) return;
        foreach (var d in Dependents(p))
        {
            also.Add(d);
            DisableWith(d, also, $"it needs {p.Name}, which was switched off");
        }
        try { p.Instance?.Stop(); }
        catch (Exception ex) { p.Error = $"stopping it failed: {Message(ex)}"; }
        Unregister(p);
        p.Instance = null;
        p.State = PluginState.Off;
        if (why is not null) { p.State = PluginState.Failed; p.Error = why; }
    }

    /// the addons that are on and require p
    private List<PluginEntry> Dependents(PluginEntry p) =>
        _plugins.Where(d => d.State == PluginState.On && (d.Manifest?.Requires?.Contains(p.Id) ?? false)).ToList();

    /// the app is closing: every plugin stops
    public void StopAll()
    {
        foreach (var p in _plugins) DisableWith(p, new List<PluginEntry>(), null);
    }

    /// runs plugin code; if it throws, the plugin is switched off and marked
    /// failed. false when it threw
    public bool Guard(PluginEntry p, Action call)
    {
        if (p.State != PluginState.On) return false;
        try { call(); return true; }
        catch (Exception ex) { Fail(p, ex); return false; }
    }

    private void Fail(PluginEntry p, Exception ex)
    {
        var also = new List<PluginEntry>();
        if (p.State == PluginState.On)
        {
            // what requires it stops too, saying why
            foreach (var d in Dependents(p))
            {
                also.Add(d);
                DisableWith(d, also, $"it needs {p.Name}, which stopped");
            }
            try { p.Instance?.Stop(); } catch { }
            Unregister(p);
        }
        p.Instance = null;
        p.State = PluginState.Failed;
        p.Error = Message(ex);
        Failed?.Invoke(p);
        foreach (var d in also) Failed?.Invoke(d);
        Changed?.Invoke();
    }

    // how deep addons calling addons may go (a calls b calls a ...)
    private int _callDepth;
    private const int MaxCallDepth = 8;

    /// what one addon may reach of the others: the ones its plugin.json names
    private sealed class Links(PluginManager m, PluginEntry from) : IAddonLinks
    {
        public bool Declared(string id) =>
            (from.Manifest?.Requires?.Contains(id) ?? false) || (from.Manifest?.Optional?.Contains(id) ?? false);

        public IReadOnlyList<string>? Exports(string id) =>
            m.Find(id) is { State: PluginState.On, Instance: { } a } ? a.ExportNames : null;

        public int Emit(string name, JsonArray args)
        {
            if (m._callDepth >= MaxCallDepth) throw new AddonException($"addons calling addons went more than {MaxCallDepth} deep");
            string full = from.Id + "." + name;
            int heard = 0;
            m._callDepth++;
            try
            {
                foreach (var to in m._plugins.ToList())
                {
                    if (to == from || to is not { State: PluginState.On, Instance: { } a } || !a.Listens(full)) continue;
                    bool declared = (to.Manifest?.Requires?.Contains(from.Id) ?? false) || (to.Manifest?.Optional?.Contains(from.Id) ?? false);
                    if (!declared) continue;
                    // a listener that fails is switched off; the emitter carries on
                    if (m.Guard(to, () => a.FireFromAddon(full, (JsonArray)args.DeepClone()))) heard++;
                }
            }
            finally { m._callDepth--; }
            return heard;
        }

        public JsonArray Call(string id, string name, JsonArray args)
        {
            var to = m.Find(id);
            if (to is not { State: PluginState.On, Instance: { } a }) throw new AddonException($"the {id} addon is off");
            if (m._callDepth >= MaxCallDepth) throw new AddonException($"addons calling addons went more than {MaxCallDepth} deep");
            m._callDepth++;
            try { return a.CallExport(name, args); }
            catch (AddonException ex) when (ex.TimedOut)
            {
                // the addon called ran too long: it is switched off, like any
                m.Fail(to, ex);
                throw new AddonException($"{to.Name} stopped: {ex.Message}");
            }
            catch (AddonException ex) { throw new AddonException($"{id}.{name}: {ex.Message}"); }
            finally { m._callDepth--; }
        }
    }

    private static string Message(Exception ex) => ex.Message;

    private static void Unregister(PluginEntry p)
    {
        for (int i = p.Undo.Count - 1; i >= 0; i--)
        {
            try { p.Undo[i](); } catch { }
        }
        p.Undo.Clear();
    }
}
