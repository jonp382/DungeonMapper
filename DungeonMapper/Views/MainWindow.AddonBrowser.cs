using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DungeonMapper.Models;
using DungeonMapper.PluginSupport;

using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// settings > plugins > get addons: the addons released on GitHub (the Addons
// release's addons.json, PluginSupport/AddonIndex.cs). the list is read when
// the page is first shown (and by "check again"); install, update and remove
// happen only on a click, and an addon swapped in starts at once. the startup
// check (MainWindow.Updates.cs) only counts updates for the status bar.
public partial class MainWindow
{
    // swappable for tests
    private Func<CancellationToken, Task<string>> _fetchAddonIndex = AddonIndex.FetchAsync;
    private Func<AddonListing, CancellationToken, Task<byte[]>> _downloadAddon = AddonIndex.DownloadAsync;

    private List<AddonListing>? _addonIndex;
    private string? _addonIndexError;
    private bool _addonIndexLoading, _addonBusy;
    private StackPanel? _addonBrowserRows;
    private CheckBox? _addonUpdatesToggle;

    /// the addon list, for tests
    internal IReadOnlyList<AddonListing>? AddonIndexList => _addonIndex;

    /// the "get addons" part of settings > plugins (rows are filled by RefreshAddonBrowser)
    private Control[] BuildAddonBrowser()
    {
        _addonBrowserRows = new StackPanel { Spacing = 8 };
        var again = new Button { Classes = { "btn" }, Content = "check again", Tag = "addons-check-again" };
        ToolTip.SetTip(again, "reads the list of released addons from GitHub again");
        again.Click += async (_, _) => await LoadAddonIndex();
        _addonUpdatesToggle = new CheckBox { Classes = { "toggle" }, Content = "check", VerticalAlignment = VerticalAlignment.Center, Tag = "addons-check-on-start" };
        _addonUpdatesToggle.IsChecked = _settings.CheckAddonUpdatesOnStart;
        _addonUpdatesToggle.IsCheckedChanged += (_, _) =>
        {
            _settings.CheckAddonUpdatesOnStart = _addonUpdatesToggle.IsChecked == true;
            try { _settings.Save(); } catch { /* kept for this run */ }
        };
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Children = { new TextBlock { Classes = { "body" }, Text = "check for addon updates on startup" } } };
        ToolTip.SetTip(label, "reads the addon list a few seconds after the app opens and mentions updates for your addons in the status bar. nothing is installed until you click update.");
        var toggleRow = new Grid { Classes = { "setting" }, ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { label } };
        Grid.SetColumn(_addonUpdatesToggle, 1);
        toggleRow.Children.Add(_addonUpdatesToggle);
        RefreshAddonBrowser();
        return new Control[]
        {
            new TextBlock { Classes = { "section" }, Text = "get addons" },
            new Border
            {
                Classes = { "group" },
                Child = new StackPanel
                {
                    Spacing = 8,
                    Children = { _addonBrowserRows, SettingRow(again), toggleRow },
                },
            },
        };
    }

    /// settings > plugins came into view: the list is read once
    private void EnsureAddonIndex()
    {
        if (_addonIndex is not null || _addonIndexLoading || _addonIndexError is not null || !StartupUpdateCheckAllowed) return;
        _ = LoadAddonIndex();
    }

    private async Task LoadAddonIndex()
    {
        if (_addonIndexLoading) return;
        _addonIndexLoading = true;
        _addonIndexError = null;
        RefreshAddonBrowser();
        try { _addonIndex = AddonIndex.Parse(await _fetchAddonIndex(CancellationToken.None)); }
        catch (Exception ex) { _addonIndexError = ex.Message; }
        _addonIndexLoading = false;
        RefreshAddonBrowser();
    }

    /// startup: how many installed addons have a newer release (0 offline)
    private async Task<int> StartupAddonCheck()
    {
        try
        {
            _addonIndex = AddonIndex.Parse(await _fetchAddonIndex(CancellationToken.None));
            _addonIndexError = null;
            RefreshAddonBrowser();
            return _addonIndex.Count(l => InstalledAddon(l.Id) is { } p && AddonIndex.IsNewer(l, p.Manifest?.Version));
        }
        catch { return 0; }
    }

    private PluginEntry? InstalledAddon(string id) => _pluginManager?.Find(id) is { Manifest: not null } p ? p : null;

    private void RefreshAddonBrowser()
    {
        if (_addonBrowserRows is null) return;
        _addonBrowserRows.Children.Clear();
        void Line(string text, string cls) =>
            _addonBrowserRows.Children.Add(SettingRow(new TextBlock { Classes = { cls }, Text = text, TextWrapping = TextWrapping.Wrap }));
        if (_addonIndexLoading && _addonIndex is null) { Line("reading the addon list…", "dim"); return; }
        if (_addonIndexError is not null) { Line($"could not read the addon list: {_addonIndexError}", "refusal"); if (_addonIndex is null) return; }
        if (_addonIndex is null) { Line("the addon list is read from GitHub when this page opens", "dim"); return; }
        if (_addonIndex.Count == 0) { Line("no addons released yet", "dim"); return; }
        foreach (var l in _addonIndex) _addonBrowserRows.Children.Add(AddonListingRow(l));
    }

    private Grid AddonListingRow(AddonListing l)
    {
        var have = InstalledAddon(l.Id);
        string? haveVersion = have?.Manifest?.Version;
        bool newer = have is not null && AddonIndex.IsNewer(l, haveVersion);
        bool fits = PluginManager.Compatible(l.Api);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
        text.Children.Add(new TextBlock { Classes = { "body" }, Text = $"{l.Name} {l.Version}" + (newer ? $" (you have {haveVersion})" : "") });
        if (l.Description.Length > 0)
            text.Children.Add(new TextBlock { Classes = { "dim" }, Text = l.Description, TextWrapping = TextWrapping.Wrap });
        var by = l.Author.Length > 0 ? $"by {l.Author}" : null;
        var needs = l.Requires.Count > 0 ? "needs " + string.Join(", ", l.Requires.Select(id => _addonIndex?.FirstOrDefault(x => x.Id == id)?.Name ?? id)) : null;
        if (string.Join(" · ", new[] { by, needs }.Where(x => x is not null)) is { Length: > 0 } sub)
            text.Children.Add(new TextBlock { Classes = { "dim" }, Text = sub, TextWrapping = TextWrapping.Wrap });
        if (ChangesText(l, newer ? haveVersion : null) is { } tip) ToolTip.SetTip(text, tip);

        Control action;
        if (!fits)
            action = new TextBlock { Classes = { "refusal" }, Text = "needs a newer DungeonMapper", VerticalAlignment = VerticalAlignment.Center };
        else if (have is not null && !newer)
            action = new TextBlock { Classes = { "dim" }, Text = "installed", VerticalAlignment = VerticalAlignment.Center };
        else
        {
            var b = Btn(_addonBusy ? "…" : newer ? "update" : "install", primary: true);
            b.Tag = "addon-get-" + l.Id;
            b.VerticalAlignment = VerticalAlignment.Center;
            b.IsEnabled = !_addonBusy;
            b.Click += (_, _) => GetAddon(l, b);
            action = b;
        }
        var row = new Grid { Classes = { "setting" }, ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { text } };
        Grid.SetColumn(action, 1);
        row.Children.Add(action);
        return row;
    }

    /// what is new: the changes after the version installed, else the newest
    private static string? ChangesText(AddonListing l, string? since)
    {
        var list = since is null ? l.Changes.Take(1) : l.Changes.Where(c => UpdateCheck.IsNewer(c.Version, since));
        var parts = list.Select(c =>
        {
            var lines = new List<string> { c.Version + (c.Date.Length > 0 ? $" ({c.Date})" : "") };
            if (c.Notes.Length > 0) lines.Add(c.Notes);
            lines.AddRange(c.Commits.Select(x => "• " + x));
            return string.Join("\n", lines);
        }).ToList();
        return parts.Count == 0 ? null : string.Join("\n\n", parts);
    }

    /// install or update, first asking about required addons it brings along
    private void GetAddon(AddonListing l, Button anchor)
    {
        if (_addonBusy || _pluginManager is not { } m || _addonIndex is not { } index) return;
        var (also, missing) = AddonIndex.Needs(l, index, id => InstalledAddon(id) is not null);
        if (missing.Count > 0)
        {
            SetStatus($"{l.Name} needs {string.Join(", ", missing)}, which is not in the addon list", StatusKind.Error);
            return;
        }
        if (also.Count == 0) { _ = InstallAddons(new List<AddonListing> { l }); return; }
        ConfirmFlyout(anchor, $"{l.Name} needs {string.Join(", ", also.Select(a => a.Name))}, which {(also.Count == 1 ? "is" : "are")} not installed. install {(also.Count == 1 ? "it" : "them")} too?",
            () => _ = InstallAddons(also.Append(l).ToList()), "install all", danger: false);
    }

    /// downloads every one first, then swaps them in and starts them. an
    /// addon being updated is switched off for the swap and back on after,
    /// with the addons that need it
    private async Task InstallAddons(List<AddonListing> list)
    {
        if (_pluginManager is not { } m) return;
        _addonBusy = true;
        RefreshAddonBrowser();
        var names = string.Join(", ", list.Select(l => l.Name));
        SetStatus($"downloading {names}…");
        try
        {
            var data = new List<(AddonListing l, byte[] zip)>();
            foreach (var l in list) data.Add((l, await _downloadAddon(l, CancellationToken.None)));

            var restart = new List<string>();
            foreach (var (l, zip) in data)
            {
                var old = InstalledAddon(l.Id) ?? m.Find(l.Id);
                if (old is not null)
                {
                    if (old.State == PluginState.On) restart.Add(old.Id);
                    restart.AddRange(m.Disable(old).Select(d => d.Id));
                    AddonIndex.Install(zip, l, m.Folder, old.Folder);
                    m.Forget(old);
                }
                else
                {
                    AddonIndex.Install(zip, l, m.Folder);
                    _settings.PluginsOff.Remove(l.Id); // a new install comes on
                }
            }
            try { _settings.Save(); } catch { /* kept for this run */ }
            StartFoundPlugins();
            // the ones switched off for the swap (and what needs them) come back
            foreach (var id in restart.Distinct())
                if (m.Find(id) is { State: not PluginState.On } p && !_settings.PluginsOff.Contains(id)) m.Enable(p, _settings.PluginsOff);
            var failed = list.Select(l => m.Find(l.Id)).Where(p => p is null || p.State != PluginState.On && !_settings.PluginsOff.Contains(p.Id)).ToList();
            if (failed.Count == 0) SetStatus($"installed {names}", StatusKind.Success);
            else SetStatus($"installed {names}, but {string.Join(", ", failed.Select(p => p?.Name))} did not start: {failed[0]?.Error}", StatusKind.Error);
        }
        catch (Exception ex)
        {
            SetStatus($"could not install {names}: {ex.Message}", StatusKind.Error);
        }
        finally
        {
            _addonBusy = false;
            RefreshPluginsPage();
        }
    }

    /// settings > plugins > remove: switched off and its folder deleted. what it
    /// saved in maps and the campaign stays (as for any addon not installed)
    private void RemoveAddon(PluginEntry p)
    {
        if (_pluginManager is not { } m) return;
        try
        {
            var also = p.State == PluginState.On ? m.Disable(p) : new List<PluginEntry>();
            AddonIndex.Uninstall(p.Folder, m.Folder);
            m.Forget(p);
            _settings.PluginsOff.Remove(p.Id);
            try { _settings.Save(); } catch { /* kept for this run */ }
            SetStatus($"removed {p.Name}" + (also.Count > 0 ? $" ({string.Join(", ", also.Select(d => d.Name))}, which need it, switched off)" : ""));
        }
        catch (Exception ex) { SetStatus($"could not remove {p.Name}: {ex.Message}", StatusKind.Error); }
        RefreshPluginsPage();
    }
}
