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

namespace DungeonMapper.Views;

// plugins (agent/plugins.md): found in plugins/ next to the program at
// startup and started unless switched off in settings > plugins. switching
// one on or off there takes effect at once. a plugin that throws is switched
// off and the status bar names it.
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
    private bool _pluginMapChangePosted;
    // the map the DM sent last (joined), for MapName
    private string _remoteMapName = "map";

    /// what a plugin gets from this window
    private sealed class WindowHost(MainWindow w, PluginEntry p) : DungeonMapper.Plugins.IPluginHost
    {
        public PluginEntry Entry => p;
        public string AppVersion => Net.NetProtocol.AppVersion;
        public bool IsDm => !w.Joined;
        public string MapName => w.Joined ? w._remoteMapName : w._project.ActiveName;

        public IReadOnlyList<DungeonMapper.Plugins.PawnInfo> Pawns
        {
            get
            {
                var lib = w.PanelLibrary;
                return w.PanelDoc.Pawns.Values.OrderBy(q => q.Cell.Y).ThenBy(q => q.Cell.X).Select(q =>
                {
                    var t = lib.Find(q.TemplateId);
                    return new DungeonMapper.Plugins.PawnInfo(q.Id, q.Cell.X, q.Cell.Y, q.TemplateId, t is null ? "" : PawnName(t),
                        t?.Affiliation ?? "", t?.Hero == true, q.DmOnly, q.Statuses.Select(s => s.Name).ToList());
                }).ToList();
            }
        }

        public JsonObject MapData =>
            w.PanelDoc.PluginData.TryGetValue(p.Id, out var d) ? (JsonObject)d.DeepClone() : new JsonObject();

        public bool EditMap(string stepName, Action<JsonObject> change)
        {
            if (w.Joined) return false;
            var doc = w._doc;
            // edited on a copy: a change that throws leaves the map as it was
            var data = doc.PluginData.TryGetValue(p.Id, out var d) ? (JsonObject)d.DeepClone() : new JsonObject();
            change(data);
            if (data.Count == 0) doc.PluginData.Remove(p.Id);
            else doc.PluginData[p.Id] = data;
            w.CommitStep(string.IsNullOrWhiteSpace(stepName) ? $"{p.Name} change" : stepName, doc);
            w.NotifyPluginsMapChanged();
            return true;
        }

        public event Action? MapChanged;
        public void RaiseMapChanged() => MapChanged?.Invoke();

        public void Status(string text, DungeonMapper.Plugins.StatusKind kind = DungeonMapper.Plugins.StatusKind.Info)
        {
            var k = kind switch
            {
                DungeonMapper.Plugins.StatusKind.Success => StatusKind.Success,
                DungeonMapper.Plugins.StatusKind.Warning => StatusKind.Warning,
                DungeonMapper.Plugins.StatusKind.Error => StatusKind.Error,
                _ => StatusKind.Info,
            };
            if (Dispatcher.UIThread.CheckAccess()) w.SetStatus(text, k);
            else Dispatcher.UIThread.Post(() => w.SetStatus(text, k));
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
            return host;
        });
        _pluginManager.Failed += p => Dispatcher.UIThread.Post(() =>
        {
            SetStatus($"plugin {p.Name} stopped: {p.Error}", StatusKind.Error);
            RefreshPluginsPage();
        });
        Closed += (_, _) => _pluginManager.StopAll();
        BuildPluginsPage();
        StartFoundPlugins();
    }

    /// the map changed (switch, load, edit, undo, redo, a new copy from the
    /// DM): every plugin that is on hears it once, after the change is done
    private void NotifyPluginsMapChanged()
    {
        if (_pluginMapChangePosted || _pluginHosts.Count == 0) return;
        _pluginMapChangePosted = true;
        Dispatcher.UIThread.Post(() =>
        {
            _pluginMapChangePosted = false;
            foreach (var h in _pluginHosts.ToList()) _pluginManager?.Guard(h.Entry, h.RaiseMapChanged);
        });
    }

    /// looks in the plugins folder and starts what is new there (not switched off)
    private void StartFoundPlugins()
    {
        if (_pluginManager is not { } m) return;
        foreach (var p in m.Discover())
        {
            if (p.State == PluginState.Off && !_settings.PluginsOff.Contains(p.Id)) m.Enable(p);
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
            _settings.PluginsOff.Remove(p.Id);
            if (m.Enable(p)) SetStatus($"plugin {p.Name} on", StatusKind.Success);
            else SetStatus($"plugin {p.Name} did not start: {p.Error}", StatusKind.Error);
        }
        else
        {
            if (!_settings.PluginsOff.Contains(p.Id)) _settings.PluginsOff.Add(p.Id);
            m.Disable(p);
            SetStatus($"plugin {p.Name} off");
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
        ToolTip.SetTip(lookAgain, "finds plugins added to the folder since the app started. a changed plugin needs a restart.");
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
                            // a warning, not a description: it stays on the page
                            SettingRow(new TextBlock { Name = "PluginsTrust", Classes = { "hint" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                                Text = "a plugin runs with the same rights as DungeonMapper: only install plugins you trust." }),
                        },
                    },
                },
            },
        };
        SettingsPages.Children.Add(_pluginsPage);
    }

    /// one line of a settings group, as the settings view expects it
    private static Grid SettingRow(Control content) =>
        new() { Classes = { "setting" }, ColumnDefinitions = new ColumnDefinitions("*"), Children = { content } };

    private void RefreshPluginsPage()
    {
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
            string? line = p.State switch
            {
                PluginState.Failed or PluginState.Incompatible => p.Error,
                _ => p.Manifest?.Author is { Length: > 0 } a ? $"by {a}" : null,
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
            var row = new Grid { Classes = { "setting" }, ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(text);
            Grid.SetColumn(toggle, 1);
            row.Children.Add(toggle);
            _pluginRows.Children.Add(row);
        }
    }
}
