using System;
using System.Collections.Generic;
using System.Linq;
using DungeonMapper.Plugins;

namespace DungeonMapper.PluginSupport;

/// `DungeonMapper --check-plugins`: finds the plugins next to the program,
/// starts and stops each one with a host that only prints, says what became
/// of each and exits (1 when one failed). for checking an install, and for
/// checking that a trimmed release can still load plugins. no window opens,
/// so a plugin that builds controls in Start may fail here and still work in
/// the app
public static class CheckPlugins
{
    private sealed class PrintHost(PluginEntry p) : IPluginHost
    {
        public string AppVersion => Net.NetProtocol.AppVersion;
        public void Status(string text, StatusKind kind = StatusKind.Info) => Console.WriteLine($"  {p.Id} says: {text}");
        // no window: an empty map that can not be edited
        public bool IsDm => true;
        public string MapName => "";
        public IReadOnlyList<PawnInfo> Pawns => Array.Empty<PawnInfo>();
        public System.Text.Json.Nodes.JsonObject MapData => new();
        public bool EditMap(string stepName, Action<System.Text.Json.Nodes.JsonObject> change) => false;
        public event Action? MapChanged { add { } remove { } }
    }

    public static int Run(string? folder = null)
    {
        var m = new PluginManager(folder ?? PluginManager.DefaultFolder(), (_, p) => new PrintHost(p));
        m.Discover();
        Console.WriteLine($"DungeonMapper {Net.NetProtocol.AppVersion}, plugin contract {Contract.Version}, plugins in {m.Folder}");
        if (m.Plugins.Count == 0) Console.WriteLine("  no plugins found");
        foreach (var p in m.Plugins)
        {
            m.Enable(p);
            bool ok = p.State == PluginState.On;
            m.Disable(p);
            Console.WriteLine(ok ? $"{p.Id}: ok ({p.Name} {p.Manifest?.Version})" : $"{p.Id}: {p.State.ToString().ToLowerInvariant()}: {p.Error}");
        }
        return m.Plugins.All(p => p.State == PluginState.Off) ? 0 : 1;
    }
}
