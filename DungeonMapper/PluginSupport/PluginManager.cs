using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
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
    [JsonPropertyName("author")] public string? Author { get; set; }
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
        return null;
    }

    /// the same major, and a minor this app has
    public static bool Compatible(string api)
    {
        var parts = api.Split('.');
        return parts.Length == 2 && int.TryParse(parts[0], out int major) && int.TryParse(parts[1], out int minor)
            && major == AddonApi.Major && minor >= 0 && minor <= AddonApi.Minor;
    }

    /// switches a plugin on: reads and runs its main Lua file. false (and
    /// the entry says why) when it can not
    public bool Enable(PluginEntry p)
    {
        if (p.State == PluginState.On) return true;
        if (p.State == PluginState.Incompatible || p.Manifest is null) return false;
        try
        {
            var main = Path.Combine(p.Folder, p.Manifest.Main);
            if (!File.Exists(main)) throw new AddonException($"{p.Manifest.Main} is missing from its folder");
            p.State = PluginState.On;
            p.Error = null;
            p.Instance = LuaAddon.Start(main, _hostFor(this, p));
            return true;
        }
        catch (Exception ex)
        {
            Fail(p, ex);
            return false;
        }
    }

    /// switches a plugin off: stops it and removes everything it registered
    public void Disable(PluginEntry p)
    {
        if (p.State != PluginState.On) return;
        try { p.Instance?.Stop(); }
        catch (Exception ex) { p.Error = $"stopping it failed: {Message(ex)}"; }
        Unregister(p);
        p.Instance = null;
        p.State = PluginState.Off;
    }

    /// the app is closing: every plugin stops
    public void StopAll()
    {
        foreach (var p in _plugins) Disable(p);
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
        if (p.State == PluginState.On)
        {
            try { p.Instance?.Stop(); } catch { }
            Unregister(p);
        }
        p.Instance = null;
        p.State = PluginState.Failed;
        p.Error = Message(ex);
        Failed?.Invoke(p);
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
