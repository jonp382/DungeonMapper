using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DungeonMapper.Plugins;

namespace DungeonMapper.PluginSupport;

/// a plugin folder's plugin.json
public sealed class PluginManifest
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    /// the contract it was built for ("1.0")
    [JsonPropertyName("contract")] public string Contract { get; set; } = "";
    /// its dll, in the same folder
    [JsonPropertyName("assembly")] public string Assembly { get; set; } = "";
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
    /// built for a contract this app does not have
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
    internal IPlugin? Instance;
    internal Type? EntryType;
    /// what Start registered, undone when it is switched off (newest first)
    internal readonly List<Action> Undo = new();
}

/// finds, loads, starts and stops plugins (agent/plugins.md). a plugin that
/// throws is stopped and marked failed; the app carries on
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

    /// reads plugins/*/plugin.json for folders not seen yet (nothing is
    /// loaded yet) and returns the new entries. a folder without one is not a
    /// plugin and is skipped. a plugin already found is not read again: a new
    /// dll in its folder needs a restart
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
            else if (!Compatible(m!.Contract)) { entry.State = PluginState.Incompatible; entry.Error = $"built for contract {m.Contract}, this app has {Contract.Version}"; }
            _plugins.Add(entry);
            found.Add(entry);
        }
        return found;
    }

    private static string? Check(PluginManifest? m)
    {
        if (m is null) return "plugin.json is empty";
        if (!IdShape.IsMatch(m.Id)) return "plugin.json needs an id: lowercase letters, digits and dashes";
        if (string.IsNullOrWhiteSpace(m.Assembly) || m.Assembly != Path.GetFileName(m.Assembly) || !m.Assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            return "plugin.json needs an assembly: the plugin's dll in its folder";
        return null;
    }

    /// the same major, and a minor this app has
    public static bool Compatible(string contract)
    {
        var parts = contract.Split('.');
        return parts.Length == 2 && int.TryParse(parts[0], out int major) && int.TryParse(parts[1], out int minor)
            && major == Contract.Major && minor >= 0 && minor <= Contract.Minor;
    }

    /// switches a plugin on: loads its dll the first time, then starts it.
    /// false (and the entry says why) when it can not
    [UnconditionalSuppressMessage("Trimming", "IL2077", Justification = "a plugin is loaded at run time; the csproj keeps what plugins may use (agent/plugins.md)")]
    public bool Enable(PluginEntry p)
    {
        if (p.State == PluginState.On) return true;
        if (p.State == PluginState.Incompatible || p.Manifest is null) return false;
        try
        {
            p.EntryType ??= LoadEntryType(p);
            p.Instance = (IPlugin)Activator.CreateInstance(p.EntryType)!;
            p.State = PluginState.On;
            p.Error = null;
            p.Instance.Start(_hostFor(this, p));
            return true;
        }
        catch (Exception ex)
        {
            Fail(p, ex);
            return false;
        }
    }

    /// switches a plugin off: stops it and removes everything it registered.
    /// its code stays loaded until the app closes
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

    private static string Message(Exception ex)
    {
        while (ex is TargetInvocationException { InnerException: { } inner }) ex = inner;
        return ex.Message;
    }

    private static void Unregister(PluginEntry p)
    {
        for (int i = p.Undo.Count - 1; i >= 0; i--)
        {
            try { p.Undo[i](); } catch { }
        }
        p.Undo.Clear();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "a plugin is loaded at run time; the csproj keeps what plugins may use (agent/plugins.md)")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "the plugin's own types are never trimmed")]
    private static Type LoadEntryType(PluginEntry p)
    {
        var path = Path.Combine(p.Folder, p.Manifest!.Assembly);
        if (!File.Exists(path)) throw new FileNotFoundException($"{p.Manifest.Assembly} is missing from its folder");
        var asm = new PluginContext(p.Folder, p.Id).LoadFromAssemblyPath(path);
        var types = asm.GetExportedTypes().Where(t => typeof(IPlugin).IsAssignableFrom(t) && t is { IsClass: true, IsAbstract: false }).ToList();
        if (types.Count != 1) throw new InvalidOperationException(types.Count == 0 ? "its dll has no public IPlugin class" : "its dll has more than one public IPlugin class");
        if (types[0].GetConstructor(Type.EmptyTypes) is null) throw new InvalidOperationException($"{types[0].Name} needs a constructor without parameters");
        return types[0];
    }

    /// a plugin's own load context: its extra dlls come from its folder. the
    /// contract, Avalonia and .NET always come from the app, so a plugin's
    /// controls and the contract's types are the app's own
    private sealed class PluginContext(string folder, string id) : AssemblyLoadContext($"plugin:{id}")
    {
        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "a plugin's own dlls, loaded at run time")]
        protected override Assembly? Load(AssemblyName name)
        {
            var n = name.Name ?? "";
            if (Shared(n)) return null;
            var path = Path.Combine(folder, n + ".dll");
            return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
        }

        private static bool Shared(string n) =>
            n == "DungeonMapper.Plugins" || n == "DungeonMapper" || n.StartsWith("Avalonia", StringComparison.Ordinal)
            || n.StartsWith("System", StringComparison.Ordinal) || n.StartsWith("Microsoft", StringComparison.Ordinal)
            || n == "netstandard" || n == "mscorlib" || n.StartsWith("SkiaSharp", StringComparison.Ordinal) || n.StartsWith("HarfBuzzSharp", StringComparison.Ordinal);
    }
}
