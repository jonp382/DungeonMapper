using System;
using System.Collections.Generic;
using System.Linq;
using DungeonMapper.Models;

namespace DungeonMapper.PluginSupport;

/// `DungeonMapper --check-plugins`: finds the plugins next to the program,
/// starts and stops each one with a host that only prints, says what became
/// of each and exits (1 when one failed). for checking an addon while
/// writing it, and that a trimmed release still runs Lua. no window opens:
/// the map is empty and can not be edited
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
        public bool EditMap(string stepName, Action<System.Text.Json.Nodes.JsonObject, IPawnEdits> change) => false;
        public System.Text.Json.Nodes.JsonObject CampaignData => new();
        public bool EditCampaign(string stepName, Action<System.Text.Json.Nodes.JsonObject> change) => false;
        public IReadOnlyList<PawnTypeInfo> PawnTypes => Array.Empty<PawnTypeInfo>();
        public void PickTextFile(string title, IReadOnlyList<string> extensions, Action<string?, string?> done) { }
        public event Action? MapChanged { add { } remove { } }
        public bool FindPawn(string pawnId) => false;
        public string PlayerName => "";
        public bool SendToDm(string action, System.Text.Json.Nodes.JsonObject data) => false;
        public Func<string, string, System.Text.Json.Nodes.JsonObject, string?>? PlayerActionHandler { get; set; }
        // the UI is described but not drawn: what it asked for is listed
        private readonly HashSet<string> _buttons = new();
        public void SetBarButton(string key, BarButtonSpec? spec) { if (spec is not null && _buttons.Add(key)) Console.WriteLine($"  {p.Id} adds a plugin bar button: {spec.Label}"); }
        private readonly HashSet<string> _shown = new();
        public void SetPanel(string key, PanelSpec? spec) { if (spec is not null && _panels.Add(key)) Console.WriteLine($"  {p.Id} adds a panel: {spec.Title}"); }
        private readonly HashSet<string> _panels = new();
        public void ShowPanel(string key, bool shown) { if (shown) _shown.Add(key); else _shown.Remove(key); }
        public bool PanelShown(string key) => _shown.Contains(key);
        private SettingsCategorySpec? _category;
        public void SetSettingsCategory(SettingsCategorySpec? spec)
        {
            _category = spec;
            if (spec is not null) Console.WriteLine($"  {p.Id} adds settings: {spec.Title} ({spec.Items.Count(i => i.Kind != "section")} settings)");
        }
        public System.Text.Json.Nodes.JsonNode? GetSetting(string key) => _category?.Items.FirstOrDefault(i => i.Key == key)?.Default?.DeepClone();
        public event Action<string, System.Text.Json.Nodes.JsonNode?>? SettingChanged { add { } remove { } }
        public void SetStrip(string key, List<UiNode>? content) { if (content is not null && _strips.Add(key)) Console.WriteLine($"  {p.Id} adds a strip under the toolbar"); }
        private readonly HashSet<string> _strips = new();
        public void ShowStrip(string key, bool shown) { }
        public bool StripShown(string key) => false;
        public void SetPawnMarks(IReadOnlyDictionary<string, string> marks) { }
        public void SetPawnBadges(IReadOnlyDictionary<string, PawnBadge> badges) { }
        public bool SetHotkey(string id, string? key, Action? onPress) => key is null || Enum.TryParse<Avalonia.Input.Key>(key, true, out _);
        public void SetTimedStatuses(bool on) { if (on) Console.WriteLine($"  {p.Id} counts status turns"); }
        public void SetPawnSection(PawnSectionSpec? spec) { if (spec is not null) Console.WriteLine($"  {p.Id} adds a pawn menu section: {spec.Title}"); }
    }

    public static int Run(string? folder = null)
    {
        var m = new PluginManager(folder ?? PluginManager.DefaultFolder(), (_, p) => new PrintHost(p));
        m.Discover();
        Console.WriteLine($"DungeonMapper {Net.NetProtocol.AppVersion}, addon API {AddonApi.Version}, plugins in {m.Folder}");
        if (m.Plugins.Count == 0) Console.WriteLine("  no plugins found");
        bool allOk = true;
        foreach (var p in m.Plugins)
        {
            // each one from a clean start: one left on by an earlier check (a
            // required or optional addon) would later be stopped, and marked
            // failed, when what it needs is switched off
            m.StopAll();
            m.Enable(p);
            bool ok = p.State == PluginState.On;
            allOk &= ok;
            Console.WriteLine(ok ? $"{p.Id}: ok ({p.Name} {p.Manifest?.Version})" : $"{p.Id}: {p.State.ToString().ToLowerInvariant()}: {p.Error}");
        }
        m.StopAll();
        return allOk ? 0 : 1;
    }
}
