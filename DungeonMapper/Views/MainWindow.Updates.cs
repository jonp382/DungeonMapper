using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DungeonMapper.Models;
using DungeonMapper.Net;

using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// Help > Check for updates and the quiet check a few seconds after startup
// (Models/UpdateCheck.cs, Agent.md "Update Check Design"). it only tells:
// nothing is downloaded or installed, and the one button opens the release
// page in the browser when the user clicks it. the startup check says
// something only when there is a newer release, in the status bar.
public partial class MainWindow
{
    /// off in the test harness, so building windows never touches the network
    public static bool StartupUpdateCheckAllowed { get; set; } = true;
    // swappable for tests
    private Func<CancellationToken, Task<UpdateCheck.Latest>> _fetchLatest = UpdateCheck.FetchAsync;
    private const int StartupCheckDelayMs = 4000;

    private void InitUpdates()
    {
        MenuCheckUpdates.Click += (_, _) => { CloseModals(); ShowUpdates(); };
        if (!StartupUpdateCheckAllowed || !(_settings.CheckUpdatesOnStart || _settings.CheckAddonUpdatesOnStart)) return;
        Opened += (_, _) =>
        {
            var once = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(StartupCheckDelayMs) };
            once.Tick += async (_, _) => { once.Stop(); await StartupUpdateCheck(); };
            once.Start();
        };
    }

    // quiet: a newer release or addon updates get one status line, anything
    // else nothing. the addons are checked after the app, so one line can say both
    private async Task StartupUpdateCheck()
    {
        string? app = null;
        if (_settings.CheckUpdatesOnStart)
        {
            try
            {
                var latest = await _fetchLatest(CancellationToken.None);
                if (UpdateCheck.IsNewer(latest.Tag, NetProtocol.AppVersion))
                    app = $"{latest.Tag} is available (you have {CurrentVersion()}): Help > Check for updates";
            }
            catch { /* offline or GitHub busy: say nothing at startup */ }
        }
        // (never in the test harness: the addon list is only read for real)
        int addons = _settings.CheckAddonUpdatesOnStart && StartupUpdateCheckAllowed ? await StartupAddonCheck() : 0;
        string? addonText = addons == 0 ? null : $"{addons} addon update{(addons == 1 ? "" : "s")}: settings > plugins";
        if (app is not null || addonText is not null)
            SetStatus(app is not null && addonText is not null ? $"{app}; {addonText}" : app ?? addonText!, StatusKind.Success);
    }

    // the version without the commit a local build adds after "+"
    private static string CurrentVersion()
    {
        var full = NetProtocol.AppVersion;
        int plus = full.IndexOf('+');
        return plus < 0 ? full : full[..plus];
    }

    private CancellationTokenSource? _updateCts;

    private void ShowUpdates()
    {
        var body = new StackPanel { Spacing = 10, Margin = new Thickness(20, 14, 20, 18) };
        var facts = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 14, RowSpacing = 4 };
        var latestText = new TextBlock { Text = "checking…", Classes = { "body" } };
        void Fact(int row, string label, Control value)
        {
            facts.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = Tx(label, "colhead"); Grid.SetRow(l, row); facts.Children.Add(l);
            Grid.SetRow(value, row); Grid.SetColumn(value, 1); facts.Children.Add(value);
        }
        Fact(0, "you have", new TextBlock { Text = CurrentVersion(), Classes = { "body" } });
        Fact(1, "latest", latestText);
        body.Children.Add(new Border { Classes = { "infobox" }, Child = facts });

        var verdict = new TextBlock { Classes = { "body" }, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        body.Children.Add(verdict);
        var notes = new SelectableTextBlock { Classes = { "body" }, TextWrapping = TextWrapping.Wrap };
        var notesBox = new Border
        {
            Classes = { "infobox" }, IsVisible = false,
            Child = new ScrollViewer { Content = notes, MaxHeight = 220, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
        };
        body.Children.Add(notesBox);
        body.Children.Add(new TextBlock
        {
            Text = "Dungeon Mapper never downloads or installs anything. To update, get the new version from the release page yourself.",
            Classes = { "hint" }, TextWrapping = TextWrapping.Wrap,
        });

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var open = Btn("open release page", primary: true);
        open.IsVisible = false;
        var again = Btn("check again");
        var close = Btn("close");
        row.Children.Add(open);
        row.Children.Add(again);
        row.Children.Add(close);
        body.Children.Add(row);

        string? page = null;
        open.Click += async (_, _) =>
        {
            if (page is null) return;
            var launcher = TopLevel.GetTopLevel(this)?.Launcher;
            bool ok = launcher is not null && await launcher.LaunchUriAsync(new Uri(page));
            SetStatus(ok ? "release page opened in your browser" : $"could not open a browser. the release page is {page}", ok ? StatusKind.Info : StatusKind.Warning);
        };
        close.Click += (_, _) => { CloseModals(); FocusCanvas(); };

        async Task Check()
        {
            _updateCts?.Cancel();
            var cts = _updateCts = new CancellationTokenSource();
            latestText.Text = "checking…";
            verdict.IsVisible = false; notesBox.IsVisible = false; open.IsVisible = false; again.IsEnabled = false;
            try
            {
                var latest = await _fetchLatest(cts.Token);
                if (cts.IsCancellationRequested) return;
                page = latest.PageUrl;
                latestText.Text = latest.Tag;
                bool newer = UpdateCheck.IsNewer(latest.Tag, NetProtocol.AppVersion);
                verdict.Text = newer ? $"{latest.Tag} is available. Its release page has the download and what changed."
                    : UpdateCheck.Parse(NetProtocol.AppVersion) is null ? "this build has no version number, so it can not be compared."
                    : "you have the latest version.";
                verdict.IsVisible = true;
                open.IsVisible = true;
                open.Content = newer ? "open release page" : "open latest release page";
                notes.Text = latest.Notes;
                notesBox.IsVisible = newer && latest.Notes.Length > 0;
            }
            catch (Exception ex)
            {
                if (cts.IsCancellationRequested) return;
                latestText.Text = "unknown";
                verdict.Text = $"could not check: {(ex is TaskCanceledException ? "no answer from GitHub" : ex.Message)}";
                verdict.IsVisible = true;
            }
            finally { again.IsEnabled = true; }
        }
        again.Click += async (_, _) => await Check();

        ShowModal(480, 460, "Check for updates", null, body);
        _modalKind = "updates";
        _ = Check();
    }
}
