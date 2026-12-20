using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DungeonMapper.Models;
using DungeonMapper.PluginSupport;

using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// plugins (agent/plugins.md): Lua addons, found in plugins/ next to the
// program at startup and started unless switched off in settings > plugins.
// switching one on or off there takes effect at once (and on again runs its
// Lua as it is now). an addon that errors or runs too long is switched off
// and the status bar names it.
public partial class MainWindow
{
    /// tests point this at their own plugins folder; null = plugins/ next to the program
    public static string? PluginFolderOverride;

    private PluginManager? _pluginManager;
    private StackPanel? _pluginsPage;
    private StackPanel? _pluginRows;

    /// the plugins found, for tests
    internal PluginManager? Plugins => _pluginManager;

    // the hosts of the plugins that are on, told when the map changes
    private readonly List<WindowHost> _pluginHosts = new();
    private bool _pluginMapChangePosted, _pluginAddonsPosted;
    // where each pawn of the open map stood at the last map change (pawn_moved)
    private MapDocument? _pawnSpotsDoc;
    private Dictionary<string, CellKey> _pawnSpots = new();
    // the map the DM sent last (joined), for MapName
    private string _remoteMapName = "map";
    // the addons' campaign data the DM sent last (joined): the Player characters only
    private Dictionary<string, JsonObject> _remoteCampaign = new();

    /// what a plugin gets from this window
    private sealed class WindowHost(MainWindow w, PluginEntry p) : IPluginHost
    {
        public PluginEntry Entry => p;
        public string AppVersion => Net.NetProtocol.AppVersion;
        public bool IsDm => !w.Joined;
        public string MapName => w.Joined ? w._remoteMapName : w._project.ActiveName;
        public MapDocument? Map => w.PanelDoc;
        public Func<string, bool>? SeeThrough => n => w.ActivePresets.FindDoorType(n).SeeThrough;
        public double DoorPad => Math.Clamp(w._settings.SightDoorPadding, 0, AppSettings.MaxSightDoorPadding) / 60.0;

        public IReadOnlyList<PawnInfo> Pawns => PawnsOn(w.PanelDoc);

        public IReadOnlyList<PawnInfo> PawnsOn(MapDocument doc)
        {
            var lib = w.PanelLibrary;
            return doc.Pawns.Values.OrderBy(q => q.Cell.Y).ThenBy(q => q.Cell.X).Select(q =>
            {
                var t = lib.Find(q.TemplateId);
                return new PawnInfo(q.Id, q.Cell.X, q.Cell.Y, q.TemplateId, t is null ? "" : PawnName(t),
                    t?.Affiliation ?? "", t?.Hero == true, q.DmOnly, q.Statuses.Select(s => s.Name).ToList(),
                    q.Statuses.Where(s => s.Number > 0).ToDictionary(s => s.Name, s => s.Number));
            }).ToList();
        }

        public IReadOnlyList<MapInfo> Maps => w.Joined
            ? [new MapInfo(w.PanelDoc.Key, w._remoteMapName, w.PanelDoc.Backdrop is null ? "drawn" : "picture", true)]
            : w._project.Maps.Select((m, i) => new MapInfo(m.Doc.Key, m.Name, m.Doc.Backdrop is null ? "drawn" : "picture", i == w._project.ActiveIndex)).ToList();

        public MapDocument? MapByKey(string key) => w.Joined
            ? (w.PanelDoc.Key == key ? w.PanelDoc : null)
            : w._project.Maps.FirstOrDefault(m => m.Doc.Key == key)?.Doc;

        public bool BuildOn(string key, string stepName, Action<MapBuilder> build)
        {
            if (w.Joined || w._project.Maps.FirstOrDefault(m => m.Doc.Key == key)?.Doc is not { } doc) return false;
            return Build(doc, stepName, build);
        }

        public string? CreateMap(string name)
        {
            if (w.Joined) return null;
            name = string.IsNullOrWhiteSpace(name) ? "Map" : name.Trim();
            if (name.Length > 80) name = name[..80];
            var entry = new MapEntry { Name = w._project.UniqueName(name) };
            w._project.Maps.Add(entry);
            w._project.EnsureUniqueKeys();
            w.CommitCampaignStep($"add map {entry.Name}");
            w.RefreshMapList();
            w.NotifyPluginsMapChanged();
            return entry.Doc.Key;
        }

        public bool OpenMap(string key)
        {
            if (w.Joined) return false;
            int i = w._project.Maps.FindIndex(m => m.Doc.Key == key);
            if (i < 0) return false;
            if (i != w._project.ActiveIndex) w.SwitchMap(i);
            return true;
        }

        public JsonObject MapData =>
            w.PanelDoc.PluginData.TryGetValue(p.Id, out var d) ? (JsonObject)d.DeepClone() : new JsonObject();

        public bool EditMap(string stepName, Action<JsonObject, IPawnEdits> change)
        {
            if (w.Joined) return false;
            var doc = w._doc;
            // edited on a copy: a change that throws leaves the map as it was
            var data = doc.PluginData.TryGetValue(p.Id, out var d) ? (JsonObject)d.DeepClone() : new JsonObject();
            var pawns = new WindowPawnEdits(doc, w.ActivePresets);
            try { change(data, pawns); }
            catch { pawns.Restore(); throw; }
            if (data.Count == 0) doc.PluginData.Remove(p.Id);
            else doc.PluginData[p.Id] = data;
            w.CommitStep(string.IsNullOrWhiteSpace(stepName) ? $"{p.Name} change" : stepName, doc);
            if (pawns.Touched)
            {
                w.Canvas.Refresh();
                w.Canvas.ShowWoreOff(pawns.Gone);
                w.PawnViewsChanged();
                w.ReopenConfigView();
                w.RefreshMaps();
            }
            w.NotifyPluginsMapChanged();
            return true;
        }

        public bool BuildMap(string stepName, Action<MapBuilder> build) => !w.Joined && Build(w._doc, stepName, build);

        private bool Build(MapDocument doc, string stepName, Action<MapBuilder> build)
        {
            // all or nothing: a build that throws puts the map back as it was
            var before = MapSerializer.ToCompactJson(doc);
            var b = new MapBuilder(doc, w.ActivePresets.DoorTypes.Select(t => t.Name).ToList(),
                w.ActiveObjects.Types.Select(t => t.Id).ToHashSet(), PawnTypes, MapByKey, p.Id);
            try { build(b); }
            catch
            {
                doc.ApplyFrom(MapSerializer.FromJson(before));
                w.Canvas.Refresh();
                throw;
            }
            // heroes placed here come off every other map, in this step
            // (it keeps its statuses: the same hero walked through)
            foreach (var tid in b.HeroesPlaced)
                if (w.TakeHeroFromMapsExcept(doc, tid) is { } was && doc.Pawns.Values.FirstOrDefault(q => q.TemplateId == tid) is { } now)
                    now.Statuses = was.Statuses.Select(x => x.Clone()).ToList();
            w.CommitStep(string.IsNullOrWhiteSpace(stepName) ? $"{p.Name} build" : stepName, doc);
            w.Canvas.Refresh();
            w.PawnViewsChanged();
            w.RefreshMaps();
            w.RefreshToolInfo();
            w.ReopenConfigView();
            w.NotifyPluginsMapChanged();
            return true;
        }

        public JsonObject CampaignData
        {
            get
            {
                var all = w.Joined ? w._remoteCampaign : w._project.PluginData;
                return all.TryGetValue(p.Id, out var d) ? (JsonObject)d.DeepClone() : new JsonObject();
            }
        }

        public bool EditCampaign(string stepName, Action<JsonObject> change)
        {
            if (w.Joined) return false;
            var all = w._project.PluginData;
            // edited on a copy: a change that throws leaves the data as it was
            var data = all.TryGetValue(p.Id, out var d) ? (JsonObject)d.DeepClone() : new JsonObject();
            change(data);
            if (data.Count == 0) all.Remove(p.Id);
            else all[p.Id] = data;
            w.CommitCampaignStep(string.IsNullOrWhiteSpace(stepName) ? $"{p.Name} change" : stepName);
            w.NotifyPluginsMapChanged();
            return true;
        }

        public IReadOnlyList<DoorTypeInfo> DoorTypes =>
            w.PanelPresets.DoorTypes.Select(t => new DoorTypeInfo(t.Name, $"#{t.R:x2}{t.G:x2}{t.B:x2}", t.SeeThrough)).ToList();

        public IReadOnlyList<ObjectTypeInfo> ObjectTypes =>
            (w.Joined ? w.Canvas.ObjectTypes : w.ActiveObjects).Types.Select(t => new ObjectTypeInfo(t.Id, t.Name)).ToList();

        public IReadOnlyList<PawnTypeInfo> PawnTypes =>
            w.PanelLibrary.Pawns.Select(t => new PawnTypeInfo(t.Id, PawnName(t), t.Affiliation, t.Hero, t.PlayedBy)).ToList();

        public void FloatPanelText(string panelKey, string text, string? color, string? anchor) => w.FloatAddonPanelText(p, panelKey, text, color, anchor);
        public void Toast(string text, string? color, double? hideAfter) => w.ShowAddonToast(text, color, hideAfter);
        public bool FloatPawnText(string pawnId, string text, string? color, double? seconds = null)
        {
            var pawn = w._doc.Pawns.Values.FirstOrDefault(x => x.Id == pawnId);
            if (pawn is null) return false;
            w.Canvas.ShowFloatingText(pawn.Cell, text, color is not null && Avalonia.Media.Color.TryParse(color, out var c) ? c : Avalonia.Media.Colors.White, seconds ?? DungeonMapper.Controls.MapCanvas.FloatSeconds);
            return true;
        }
        public bool FloatCellText(int x, int y, string text, string? color, double? seconds = null)
        {
            w.Canvas.ShowFloatingText(new CellKey(x, y), text, color is not null && Avalonia.Media.Color.TryParse(color, out var c) ? c : Avalonia.Media.Colors.White, seconds ?? DungeonMapper.Controls.MapCanvas.FloatSeconds);
            return true;
        }

        public string? AddPawnType(string name, string side, bool hero)
        {
            if (w.Joined) return null;
            var t = new PawnTemplate { Name = name, Affiliation = side, Hero = hero };
            t.ApplyAffiliationDefaults();
            w.ActiveLibrary.Add(t);
            w.PawnsChanged($"add pawn type {name}");
            w.NotifyPluginsMapChanged();
            return t.Id;
        }

        public bool SetPlayedBy(string typeId, string? player)
        {
            if (w.Joined || w.ActiveLibrary.Find(typeId) is not { } t || !PlayerPawns.Controlled(t)) return false;
            w.SetHeroPlayer(t, player);
            return true;
        }

        public bool HostPlays => w.HostPlays;

        public bool SetHostPlays(bool on)
        {
            if (w.Joined) return false;
            // later: the addon's call is inside a handler or click
            Dispatcher.UIThread.Post(() => w.SetHostPlays(on));
            return true;
        }

        public string? AddObjectType(string name, string color, string border, bool caption)
        {
            if (w.Joined) return null;
            var t = w.ActiveObjects.Add(new ObjectType { Name = name, Look = new ObjectLook
            {
                ColorA = color, ColorB = color, BorderColor = border, Caption = caption ? ObjectCaption.Name : ObjectCaption.None,
            } });
            w.ObjectViewsChanged($"add object type {name}");
            w.NotifyPluginsMapChanged();
            return t.Id;
        }

        public IReadOnlyList<StatusInfo> Statuses =>
            w.PanelPresets.PawnStatuses.Where(s => s.Name != CampaignPresets.NoStatus)
                .Select(s => new StatusInfo(s.Name, $"#{s.R:x2}{s.G:x2}{s.B:x2}", s.Thickness, s.DefaultTurns, s.Numbered, s.NumberDrops)).ToList();

        public bool SetStatuses(IReadOnlyList<StatusInfo> list, string step)
        {
            if (w.Joined) return false;
            var presets = w.ActivePresets.PawnStatuses;
            foreach (var s in list)
            {
                var st = presets.FirstOrDefault(x => string.Equals(x.Name, s.Name, StringComparison.OrdinalIgnoreCase));
                if (st is null) { st = new PawnStatus { Name = s.Name }; presets.Add(st); }
                st.R = Convert.ToInt32(s.Color[1..3], 16); st.G = Convert.ToInt32(s.Color[3..5], 16); st.B = Convert.ToInt32(s.Color[5..7], 16);
                st.Thickness = s.Thickness;
                st.DefaultTurns = s.Turns;
                st.Numbered = s.Numbered;
                st.NumberDrops = s.Drops;
                // pawns that have it follow its numbered option
                foreach (var m in w._project.Maps)
                    foreach (var p in m.Doc.Pawns.Values)
                        foreach (var e in p.Statuses)
                            if (e.Name == st.Name) e.Number = st.Numbered ? Math.Max(1, e.Number) : 0;
            }
            w.PawnsChanged(step);
            w.NotifyPluginsMapChanged();
            return true;
        }

        public void PickTextFile(string title, IReadOnlyList<string> extensions, Action<string?, string?> done) =>
            w.PickAddonTextFile(p, title, extensions, done);

        public void SetStrip(string key, List<UiNode>? content) => w.SetAddonStrip(p, key, content);
        public void ShowStrip(string key, bool shown) => w.ShowAddonStrip(p, key, shown);
        public bool StripShown(string key) => w.FindAddonStrip(p, key)?.Shown == true;
        public void SetPawnMarks(IReadOnlyDictionary<string, string> marks) => w.SetAddonMarks(p, marks);
        public void SetPawnBadges(IReadOnlyDictionary<string, PawnBadge> badges) => w.SetAddonBadges(p, badges);
        public bool SetHotkey(string id, string? key, Action? onPress) => w.SetAddonHotkey(p, id, key, onPress);
        public void SetTimedStatuses(bool on) => w.SetAddonTimedStatuses(p, on);

        public event Action? MapChanged;
        public void RaiseMapChanged() => MapChanged?.Invoke();
        public event Action<PawnInfo, int, int>? PawnMoved;
        public void RaisePawnMoved(PawnInfo pawn, int fx, int fy) => PawnMoved?.Invoke(pawn, fx, fy);

        public string PlayerName => w._client is not null ? w._playerName.Trim() : "";

        public bool SendToDm(string action, JsonObject data)
        {
            if (w._client is not { } cl) return false;
            _ = cl.SendAddonAction(p.Id, action, data);
            return true;
        }

        public Func<string, string, JsonObject, string?>? PlayerActionHandler { get; set; }

        public bool FindPawn(string pawnId)
        {
            if (w.PanelDoc.Pawns.Values.FirstOrDefault(q => q.Id == pawnId) is not { } q) return false;
            w.Canvas.CenterOn(q.Cell);
            return true;
        }

        public void SetBarButton(string key, BarButtonSpec? spec) => w.SetAddonBarButton(p, key, spec);
        public void SetPanel(string key, PanelSpec? spec) => w.SetAddonPanel(p, key, spec);
        public void ShowPanel(string key, bool shown) => w.ShowAddonPanel(p, key, shown);
        public bool PanelShown(string key) => w.FindAddonPanel(p, key)?.Shown == true;
        public void SetSettingsCategory(SettingsCategorySpec? spec) => w.SetAddonSettings(p, spec);
        public JsonNode? GetSetting(string key) => w.GetAddonSetting(p, key);
        public event Action<string, JsonNode?>? SettingChanged;
        public void RaiseSettingChanged(string key, JsonNode? value) => SettingChanged?.Invoke(key, value);
        public void SetPawnSection(PawnSectionSpec? spec) => w.SetAddonPawnSection(p, spec);

        public void Status(string text, StatusKind kind = StatusKind.Info)
        {
            if (Dispatcher.UIThread.CheckAccess()) w.SetStatus(text, kind);
            else Dispatcher.UIThread.Post(() => w.SetStatus(text, kind));
        }
    }

    /// an addon's status ticks inside its map edit: what it touched can be put
    /// back if the edit fails, and what wore off shows as floating text
    private sealed class WindowPawnEdits(MapDocument doc, CampaignPresets presets) : IPawnEdits
    {
        private readonly List<(Pawn pawn, List<PawnStatusEntry> statuses)> _before = new();
        public readonly List<TurnTracker.WoreOff> Gone = new();
        public bool Touched => _before.Count > 0;

        private List<Pawn> Find(IEnumerable<string> ids)
        {
            var set = ids.ToHashSet();
            var list = doc.Pawns.Values.Where(q => set.Contains(q.Id)).ToList();
            foreach (var q in list)
                if (!_before.Any(b => ReferenceEquals(b.pawn, q)))
                    _before.Add((q, q.CloneStatuses()));
            return list;
        }

        private List<(string, string)> Report(List<Pawn> pawns, List<TurnTracker.WoreOff> gone)
        {
            Gone.AddRange(gone);
            return gone.Select(g => (pawns.First(q => q.Cell == g.Cell).Id, g.Name)).ToList();
        }

        public List<(string pawn, string status)> Tick(IEnumerable<string> pawnIds) { var ps = Find(pawnIds); return Report(ps, TurnTracker.Tick(ps, n => presets.FindPawnStatus(n).NumberDrops)); }
        public List<(string pawn, string status)> ClearTimed(IEnumerable<string> pawnIds) { var ps = Find(pawnIds); return Report(ps, TurnTracker.ClearTimed(ps)); }

        public void Restore()
        {
            foreach (var (q, st) in _before) q.Statuses = st;
            Gone.Clear();
        }
    }

    /// startup: find the plugins and start the ones not switched off
    private void InitPlugins()
    {
        _pluginManager = new PluginManager(PluginFolderOverride ?? PluginManager.DefaultFolder(), (_, p) =>
        {
            var host = new WindowHost(this, p);
            _pluginHosts.Add(host);
            p.Undo.Add(() => _pluginHosts.Remove(host)); // switched off: no more events
            p.Undo.Add(() => RemoveAddonUi(p)); // and what it added goes
            return host;
        });
        _pluginManager.Failed += p => Dispatcher.UIThread.Post(() =>
        {
            SetStatus($"plugin {p.Name} stopped: {p.Error}", StatusKind.Error);
            RefreshPluginsPage();
        });
        // an addon came or went: the others hear "addons_changed" (an
        // optional one they use), once the change is done
        _pluginManager.Changed += () =>
        {
            if (_pluginAddonsPosted) return;
            _pluginAddonsPosted = true;
            Dispatcher.UIThread.Post(() =>
            {
                _pluginAddonsPosted = false;
                foreach (var h in _pluginHosts.ToList())
                    if (h.Entry.Instance is { } a) _pluginManager.Guard(h.Entry, () => a.Fire("addons_changed"));
            });
        };
        Closed += (_, _) => _pluginManager.StopAll();
        InitAddonUi();
        BuildPluginsPage();
        StartFoundPlugins();
    }

    /// the map changed (switch, load, edit, undo, redo, a new copy from the
    /// DM): every plugin that is on hears it once, after the change is done
    private void NotifyPluginsMapChanged()
    {
        if (HostPlays) Canvas.Refresh(); // the host's play view follows every change
        if (_pluginMapChangePosted || _pluginHosts.Count == 0) return;
        _pluginMapChangePosted = true;
        Dispatcher.UIThread.Post(() =>
        {
            _pluginMapChangePosted = false;
            // pawns that stand elsewhere than at the last change (same map)
            var doc = PanelDoc;
            var now = doc.Pawns.Values.ToDictionary(q => q.Id, q => q.Cell);
            var moved = ReferenceEquals(_pawnSpotsDoc, doc)
                ? now.Where(kv => _pawnSpots.TryGetValue(kv.Key, out var was) && was != kv.Value).Select(kv => (kv.Key, _pawnSpots[kv.Key])).ToList()
                : new List<(string, CellKey)>();
            _pawnSpotsDoc = doc;
            _pawnSpots = now;
            foreach (var h in _pluginHosts.ToList())
            {
                if (moved.Count > 0)
                {
                    var infos = h.PawnsOn(doc).ToDictionary(i => i.Id);
                    foreach (var (id, from) in moved)
                        if (infos.TryGetValue(id, out var info)) _pluginManager?.Guard(h.Entry, () => h.RaisePawnMoved(info, from.X, from.Y));
                }
                _pluginManager?.Guard(h.Entry, h.RaiseMapChanged);
            }
            QueueAddonPawnSections(); // the pawn menu's addon part follows the map
        });
    }

    /// the DM: a player's addon sent an action. the DM's copy of that addon
    /// takes it or says why not (told to that player); without it on, the
    /// player hears that
    private void OnAddonActionRequest(Net.SessionHost host, Net.AddonActionRequest r)
    {
        var entry = _pluginManager?.Plugins.FirstOrDefault(p => p.Id == r.Addon);
        var h = _pluginHosts.FirstOrDefault(x => x.Entry == entry);
        if (entry is null || entry.State != PluginState.On || h?.PlayerActionHandler is not { } handle)
        {
            host.Notice(r, $"the DM does not have the {entry?.Name ?? r.Addon} plugin on");
            return;
        }
        string? refused = null;
        if (!_pluginManager!.Guard(entry, () => refused = handle(r.Name, r.Action, r.Data)))
            refused = $"the DM's {entry.Name} plugin failed";
        if (refused is not null) host.Notice(r, $"{entry.Name}: {refused}");
    }

    /// looks in the plugins folder and starts what is new there (not switched off)
    private void StartFoundPlugins()
    {
        if (_pluginManager is not { } m) return;
        foreach (var p in m.Discover())
        {
            if (p.State == PluginState.Off && !_settings.PluginsOff.Contains(p.Id)) m.Enable(p, _settings.PluginsOff);
            if (p.State is PluginState.Failed or PluginState.Incompatible)
                SetStatus($"plugin {p.Name} did not start: {p.Error}", StatusKind.Error);
        }
        RefreshPluginsPage();
    }

    /// switches a plugin on or off from settings (at once), and remembers it
    private void SetPluginOn(PluginEntry p, bool on)
    {
        if (_pluginManager is not { } m) return;
        if (on)
        {
            // what it requires comes on with it
            var needs = m.Needs(p).Where(d => d.State != PluginState.On).ToList();
            _settings.PluginsOff.Remove(p.Id);
            foreach (var d in needs) _settings.PluginsOff.Remove(d.Id);
            if (m.Enable(p, _settings.PluginsOff) && needs.Where(d => d.State == PluginState.On).ToList() is var started)
                SetStatus($"plugin {p.Name} on" + (started.Count > 0 ? $" (and {string.Join(", ", started.Select(d => d.Name))}, which it needs)" : ""), StatusKind.Success);
            else SetStatus($"plugin {p.Name} did not start: {p.Error}", StatusKind.Error);
        }
        else
        {
            if (!_settings.PluginsOff.Contains(p.Id)) _settings.PluginsOff.Add(p.Id);
            var also = m.Disable(p);
            SetStatus($"plugin {p.Name} off" + (also.Count > 0 ? $" (and {string.Join(", ", also.Select(d => d.Name))}, which need it)" : ""));
        }
        try { _settings.Save(); } catch { /* kept for this run */ }
        RefreshPluginsPage();
    }

    /// settings > plugins: built here (the other categories are in the axaml)
    private void BuildPluginsPage()
    {
        _pluginRows = new StackPanel { Spacing = 8 };
        var openFolder = new Button { Classes = { "btn" }, Content = "open plugins folder", Tag = "plugins-open-folder" };
        ToolTip.SetTip(openFolder, "a plugin is a folder inside the plugins folder next to DungeonMapper. to install one, unzip it there; to remove it, delete its folder.");
        openFolder.Click += async (_, _) =>
        {
            if (_pluginManager is not { } m) return;
            try { Directory.CreateDirectory(m.Folder); }
            catch (Exception ex) { SetStatus($"could not make the plugins folder: {ex.Message}", StatusKind.Error); return; }
            var launcher = TopLevel.GetTopLevel(this)?.Launcher;
            bool ok = launcher is not null && await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(m.Folder));
            if (!ok) SetStatus($"could not open a file browser. the plugins folder is {m.Folder}", StatusKind.Warning);
        };
        var lookAgain = new Button { Classes = { "btn" }, Content = "look again", Tag = "plugins-look-again" };
        ToolTip.SetTip(lookAgain, "finds plugins added to the folder since the app started. to run a changed plugin, switch it off and on.");
        lookAgain.Click += (_, _) =>
        {
            int before = _pluginManager?.Plugins.Count ?? 0;
            StartFoundPlugins();
            int found = (_pluginManager?.Plugins.Count ?? 0) - before;
            SetStatus(found == 0 ? "no new plugins in the plugins folder" : $"found {found} new plugin{(found == 1 ? "" : "s")}");
        };
        _pluginsPage = new StackPanel
        {
            Tag = "plugins", Spacing = 6,
            Children =
            {
                new TextBlock { Classes = { "title" }, Text = "plugins", Tag = "cat-title", Margin = new Avalonia.Thickness(0, 8, 0, 0) },
                new TextBlock { Classes = { "section" }, Text = "installed" },
                new Border { Classes = { "group" }, Child = _pluginRows },
                new TextBlock { Classes = { "section" }, Text = "toasts" },
                new Border { Classes = { "group" }, Child = new StackPanel { Spacing = 8, Children = { BuildToastPositionRow() } } },
                new TextBlock { Classes = { "section" }, Text = "plugins folder" },
                // every line in a group is a setting row (a Grid): the settings
                // view shows and searches rows, and hides a group without any
                new Border
                {
                    Classes = { "group" },
                    Child = new StackPanel
                    {
                        Spacing = 8,
                        Children =
                        {
                            SettingRow(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { openFolder, lookAgain } }),
                            // what a plugin can reach: it stays on the page
                            SettingRow(new TextBlock { Name = "PluginsTrust", Classes = { "hint" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                                Text = "plugins can only use what DungeonMapper gives them: the open map and the app's own menus, never your files or the internet." }),
                        },
                    },
                },
            },
        };
        // get addons sits under installed
        var browser = BuildAddonBrowser();
        for (int i = 0; i < browser.Length; i++) _pluginsPage.Children.Insert(3 + i, browser[i]);
        SettingsPages.Children.Add(_pluginsPage);
    }

    /// one line of a settings group, as the settings view expects it
    private static Grid SettingRow(Control content) =>
        new() { Classes = { "setting" }, ColumnDefinitions = new ColumnDefinitions("*"), Children = { content } };

    private void RefreshPluginsPage()
    {
        RefreshAddonBrowser();
        if (_pluginRows is null || _pluginManager is not { } m) return;
        _pluginRows.Children.Clear();
        if (m.Plugins.Count == 0)
        {
            _pluginRows.Children.Add(SettingRow(new TextBlock { Classes = { "dim" }, Text = "no plugins installed", VerticalAlignment = VerticalAlignment.Center }));
            return;
        }
        foreach (var p in m.Plugins)
        {
            var version = p.Manifest?.Version is { Length: > 0 } v ? $" {v}" : "";
            var needs = p.Manifest?.Requires is { Count: > 0 } r ? "needs " + string.Join(", ", r.Select(id => m.Find(id)?.Name ?? id)) : null;
            var by = p.Manifest?.Author is { Length: > 0 } a ? $"by {a}" : null;
            string? line = p.State switch
            {
                PluginState.Failed or PluginState.Incompatible => p.Error,
                _ => string.Join(" · ", new[] { by, needs }.Where(x => x is not null)) is { Length: > 0 } l ? l : null,
            };
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Background = Avalonia.Media.Brushes.Transparent };
            text.Children.Add(new TextBlock { Classes = { "body" }, Text = p.Name + version });
            if (line is not null)
                text.Children.Add(new TextBlock { Classes = { p.State is PluginState.Failed or PluginState.Incompatible ? "refusal" : "dim" }, Text = line, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            ToolTip.SetTip(text, p.Folder);
            var toggle = new CheckBox
            {
                Classes = { "toggle" }, Content = "on", VerticalAlignment = VerticalAlignment.Center,
                IsChecked = p.State == PluginState.On,
                IsEnabled = p.State != PluginState.Incompatible && p.Manifest is not null,
                Tag = "plugin-" + p.Id,
            };
            var entry = p;
            toggle.IsCheckedChanged += (_, _) =>
            {
                bool on = toggle.IsChecked == true;
                if (on != (entry.State == PluginState.On)) SetPluginOn(entry, on);
            };
            Button? remove = null;
            remove = Btn("remove", danger: true);
            remove.Tag = "plugin-remove-" + p.Id;
            remove.VerticalAlignment = VerticalAlignment.Center;
            remove.Margin = new Avalonia.Thickness(0, 0, 8, 0);
            ToolTip.SetTip(remove, "deletes the addon's folder. what it saved in your maps and campaign stays, and comes back if you install it again.");
            remove.Click += (_, _) =>
            {
                var needing = m.Plugins.Where(d => d.Manifest?.Requires?.Contains(entry.Id) == true).Select(d => d.Name).ToList();
                ConfirmFlyout(remove!, $"remove {entry.Name}? its folder is deleted." + (needing.Count > 0 ? $" {string.Join(", ", needing)} need{(needing.Count == 1 ? "s" : "")} it and will stop." : ""),
                    () => RemoveAddon(entry), "remove");
            };
            var row = new Grid { Classes = { "setting" }, ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
            row.Children.Add(text);
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
            Grid.SetColumn(toggle, 2);
            row.Children.Add(toggle);
            _pluginRows.Children.Add(row);
        }
    }
}
