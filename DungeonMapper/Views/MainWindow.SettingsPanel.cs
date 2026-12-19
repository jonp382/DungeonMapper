using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DungeonMapper.Controls;

namespace DungeonMapper.Views;

// the settings panel floats over the map (user, Dec 4): moved by its title,
// resized from any edge or corner, folded to its title. its place and size are
// kept in settings.json (settings_panel_*, this machine only) and it always
// stays inside the map area.
public partial class MainWindow
{
    public const double SettingsPanelDefault = 540, SettingsPanelMinW = 360, SettingsPanelMinH = 240;
    private bool _settingsFolded;
    private bool _settingsPanelWired;
    // what a press on the title or an edge started: the pointer and the
    // panel's box at that moment, and which edges move (left, top, right, bottom)
    private Point? _panelDragFrom;
    private Rect _panelDragBox;
    private (bool l, bool t, bool r, bool b) _panelEdges;

    // the panel's box over the map. folded, the panel is only its title, but
    // the box keeps the full size for unfolding
    private Rect _panelBox;
    private Rect SettingsPanelBox => _panelBox;

    private void WireSettingsPanel()
    {
        if (_settingsPanelWired) return;
        _settingsPanelWired = true;
        SettingsHeader.PointerPressed += (s, e) =>
        {
            if (e.Source is Visual v && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Button>(v, true) is not null) return;
            BeginPanelDrag(s, e, (true, true, true, true));
        };
        SettingsHeader.PointerMoved += PanelDragMove;
        SettingsHeader.PointerReleased += PanelDragEnd;
        SettingsFold.Click += (_, _) => FoldSettings(!_settingsFolded);
        BuildSettingsCategories();
        SettingsSearch.TextChanged += (_, _) => ApplySettingsView();
        SettingsScroll.ScrollChanged += (_, _) =>
        {
            if (SettingsScroll.Offset.Y > 0) _settingsPageTop = false; // scrolled away from the top
            UpdateSettingsDemo(true);
        };

        // thin grips over the edges and corners, on top of the panel's content
        var frame = SettingsFrame;
        SettingsOverlay.Child = null;
        var host = new Panel();
        host.Children.Add(frame);
        const double g = 6;
        void Grip(HorizontalAlignment h, VerticalAlignment v, double w, double ht, StandardCursorType cur, (bool, bool, bool, bool) edges)
        {
            var grip = new Border
            {
                Background = Brushes.Transparent, HorizontalAlignment = h, VerticalAlignment = v,
                Width = w, Height = ht, Cursor = new Cursor(cur), Tag = "settings-grip",
            };
            grip.PointerPressed += (s, e) => BeginPanelDrag(s, e, edges);
            grip.PointerMoved += PanelDragMove;
            grip.PointerReleased += PanelDragEnd;
            host.Children.Add(grip);
        }
        Grip(HorizontalAlignment.Left, VerticalAlignment.Stretch, g, double.NaN, StandardCursorType.LeftSide, (true, false, false, false));
        Grip(HorizontalAlignment.Right, VerticalAlignment.Stretch, g, double.NaN, StandardCursorType.RightSide, (false, false, true, false));
        Grip(HorizontalAlignment.Stretch, VerticalAlignment.Top, double.NaN, g, StandardCursorType.TopSide, (false, true, false, false));
        Grip(HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, g, StandardCursorType.BottomSide, (false, false, false, true));
        Grip(HorizontalAlignment.Left, VerticalAlignment.Top, g * 2, g * 2, StandardCursorType.TopLeftCorner, (true, true, false, false));
        Grip(HorizontalAlignment.Right, VerticalAlignment.Top, g * 2, g * 2, StandardCursorType.TopRightCorner, (false, true, true, false));
        Grip(HorizontalAlignment.Left, VerticalAlignment.Bottom, g * 2, g * 2, StandardCursorType.BottomLeftCorner, (true, false, false, true));
        Grip(HorizontalAlignment.Right, VerticalAlignment.Bottom, g * 2, g * 2, StandardCursorType.BottomRightCorner, (false, false, true, true));
        SettingsOverlay.Child = host;

        // a smaller window keeps the panel inside the map
        Canvas.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty && SettingsOverlay.IsVisible) PlaceSettingsPanel(SettingsPanelBox, false);
        };
    }

    // puts the panel where the settings say, centered the first time
    private void RestoreSettingsPanel()
    {
        WireSettingsPanel();
        var area = Canvas.Bounds;
        double w = _settings.SettingsPanelW > 0 ? _settings.SettingsPanelW : SettingsPanelDefault;
        double h = _settings.SettingsPanelH > 0 ? _settings.SettingsPanelH : SettingsPanelDefault;
        double x = _settings.SettingsPanelX >= 0 ? _settings.SettingsPanelX : (area.Width - w) / 2;
        double y = _settings.SettingsPanelY >= 0 ? _settings.SettingsPanelY : (area.Height - h) / 2;
        PlaceSettingsPanel(new Rect(x, y, w, h), false);
    }

    // sets the panel's box, shrunk and moved so it fits inside the map area.
    // save = write the place to the settings (a drag or resize that ended)
    private void PlaceSettingsPanel(Rect box, bool save)
    {
        var area = Canvas.Bounds;
        double aw = area.Width > 0 ? area.Width : 1000, ah = area.Height > 0 ? area.Height : 700;
        double w = Math.Clamp(box.Width, Math.Min(SettingsPanelMinW, aw), aw);
        double h = Math.Clamp(box.Height, Math.Min(SettingsPanelMinH, ah), ah);
        double x = Math.Clamp(box.X, 0, aw - w);
        // folded, only the title has to stay on the map
        double y = Math.Clamp(box.Y, 0, Math.Max(0, ah - (_settingsFolded ? Math.Min(h, 60) : h)));
        _panelBox = new Rect(x, y, w, h);
        SettingsOverlay.Margin = new Thickness(x, y, 0, 0);
        SettingsOverlay.Width = w;
        ApplySettingsFold();
        if (!save) return;
        _settings.SettingsPanelX = Math.Round(x); _settings.SettingsPanelY = Math.Round(y);
        _settings.SettingsPanelW = Math.Round(w); _settings.SettingsPanelH = Math.Round(h);
        MarkSetting();
    }

    private void BeginPanelDrag(object? sender, PointerPressedEventArgs e, (bool l, bool t, bool r, bool b) edges)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        // folded, the edges do nothing; only the title moves the panel
        if (_settingsFolded && edges != (true, true, true, true)) return;
        _panelDragFrom = e.GetPosition(this);
        _panelDragBox = SettingsPanelBox;
        _panelEdges = edges;
        e.Pointer.Capture((IInputElement?)sender);
        e.Handled = true;
    }

    private void PanelDragMove(object? sender, PointerEventArgs e)
    {
        if (_panelDragFrom is not { } from) return;
        var d = e.GetPosition(this) - from;
        var b = _panelDragBox;
        Rect box;
        if (_panelEdges == (true, true, true, true))
            box = b.Translate(d);
        else
        {
            // a moving left or top edge keeps the opposite edge where it was
            double minW = SettingsPanelMinW, minH = SettingsPanelMinH;
            double l = b.Left, t = b.Top, r = b.Right, bo = b.Bottom;
            if (_panelEdges.l) l = Math.Clamp(b.Left + d.X, 0, r - minW);
            if (_panelEdges.r) r = Math.Max(b.Right + d.X, l + minW);
            if (_panelEdges.t) t = Math.Clamp(b.Top + d.Y, 0, bo - minH);
            if (_panelEdges.b) bo = Math.Max(b.Bottom + d.Y, t + minH);
            box = new Rect(l, t, r - l, bo - t);
        }
        PlaceSettingsPanel(box, false);
    }

    private void PanelDragEnd(object? sender, PointerReleasedEventArgs e)
    {
        if (_panelDragFrom is null) return;
        _panelDragFrom = null;
        e.Pointer.Capture(null);
        PlaceSettingsPanel(SettingsPanelBox, true);
    }

    private void FoldSettings(bool folded)
    {
        _settingsFolded = folded;
        // unfolding near the bottom moves the panel up so it fits again
        PlaceSettingsPanel(_panelBox, false);
    }

    // folded shows only the title; the box keeps its size for unfolding
    private void ApplySettingsFold()
    {
        SettingsBody.IsVisible = !_settingsFolded;
        SettingsFooter.IsVisible = !_settingsFolded;
        SettingsFold.Content = _settingsFolded ? "▸" : "▾";
        ToolTip.SetTip(SettingsFold, _settingsFolded ? "show the settings" : "fold to the title");
        if (SettingsOverlay.Child is Panel host)
            foreach (var c in host.Children)
                if (c is Border { Tag: "settings-grip" } grip) grip.IsVisible = !_settingsFolded;
        // folded: the height follows the title
        if (_settingsFolded) SettingsOverlay.ClearValue(HeightProperty);
        else SettingsOverlay.Height = _panelBox.Height;
    }

    // ---- categories and search (step 2) ----
    // the category open in the panel, kept while the app runs
    private string _settingsCategory = "map";
    private bool _addonCategoriesFolded;
    private static bool IsAddonPage(string key) => key.StartsWith("addon-", StringComparison.Ordinal);
    private readonly Dictionary<string, Border> _settingsCategoryRows = new();

    private IEnumerable<StackPanel> SettingsCategoryPages =>
        SettingsPages.Children.OfType<StackPanel>().Where(p => p.Tag is string);

    private void BuildSettingsCategories()
    {
        SettingsCategories.Children.Clear();
        _settingsCategoryRows.Clear();
        // addons' categories sit under plugins, indented, and fold with it
        // (user: like WoW's addon settings)
        bool anyAddon = SettingsCategoryPages.Any(p => IsAddonPage((string)p.Tag!));
        foreach (var page in SettingsCategoryPages)
        {
            var key = (string)page.Tag!;
            bool addon = IsAddonPage(key);
            if (addon && _addonCategoriesFolded) continue;
            var title = page.Children.OfType<TextBlock>().First(t => t.Tag as string == "cat-title").Text ?? key;
            Control label = new TextBlock { Text = title, Classes = { "body" }, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            if (key == "plugins" && anyAddon)
            {
                var fold = new Button { Classes = { "btn", "quiet" }, Content = _addonCategoriesFolded ? "▸" : "▾", Padding = new Thickness(4, 0), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Tag = "plugins-fold" };
                ToolTip.SetTip(fold, _addonCategoriesFolded ? "show each plugin's settings" : "hide each plugin's settings");
                fold.Click += (_, _) =>
                {
                    _addonCategoriesFolded = !_addonCategoriesFolded;
                    if (_addonCategoriesFolded && IsAddonPage(_settingsCategory)) _settingsCategory = "plugins";
                    BuildSettingsCategories();
                };
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                g.Children.Add(label);
                Grid.SetColumn(fold, 1);
                g.Children.Add(fold);
                label = g;
            }
            var row = new Border
            {
                Classes = { "row", "compact" }, Height = addon ? 24 : 28,
                Margin = addon ? new Thickness(14, 0, 0, 0) : default,
                Child = label,
            };
            if (addon) ToolTip.SetTip(row, $"{title}: a plugin's settings");
            row.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
                SelectSettingsCategory(key);
                e.Handled = true;
            };
            _settingsCategoryRows[key] = row;
            SettingsCategories.Children.Add(row);
            // hovering a section (its heading or its rows) frames it in the demo
            TextBlock? heading = null;
            foreach (var child in page.Children)
            {
                if (child is TextBlock { Classes: var cl } h && cl.Contains("section")) { heading = h; continue; }
                if (child is not Border group) continue;
                var at = (key, heading?.Text);
                foreach (var c in heading is null ? new Control[] { group } : new Control[] { heading, group })
                {
                    c.PointerEntered += (_, _) => { _settingsHoverSection = at; UpdateSettingsDemo(true); };
                    c.PointerExited += (_, _) => { if (_settingsHoverSection == at) { _settingsHoverSection = null; UpdateSettingsDemo(true); } };
                }
                heading = null;
            }
        }
        ApplySettingsView();
    }

    // picking a category leaves the search
    private void SelectSettingsCategory(string key)
    {
        _settingsCategory = key;
        _settingsPageTop = true;
        if (!string.IsNullOrEmpty(SettingsSearch.Text)) SettingsSearch.Text = ""; // re-applies through TextChanged
        else ApplySettingsView();
        SettingsScroll.Offset = default;
    }

    // every word typed must appear in the setting's name, description, its
    // section or its category (so "sight" lists the whole sight category)
    public static bool SettingsMatch(string haystack, string query)
    {
        var words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var h = haystack.ToLowerInvariant();
        return words.All(h.Contains);
    }

    // the words a row can be found by: its texts (not error lines), tooltips
    // and checkbox captions
    private static string SettingsRowText(Control row)
    {
        var parts = new List<string>();
        foreach (var v in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(row).Prepend(row))
        {
            if (v is TextBlock tb && !tb.Classes.Contains("refusal") && tb.Text is { } t) parts.Add(t);
            if (v is CheckBox cb && cb.Content is string c) parts.Add(c);
            if (v is Control ctl && ToolTip.GetTip(ctl) is string tip) parts.Add(tip);
        }
        // rows built in xaml but not yet shown have no visual tree: read the logical one too
        foreach (var l in Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(row))
        {
            if (l is TextBlock tb && !tb.Classes.Contains("refusal") && tb.Text is { } t) parts.Add(t);
            if (l is CheckBox cb && cb.Content is string c) parts.Add(c);
            if (l is Control ctl && ToolTip.GetTip(ctl) is string tip) parts.Add(tip);
        }
        return string.Join(" ", parts);
    }

    // no search: only the chosen category, without its big title. a search:
    // every category with a match, titled, only the matching rows and their
    // sections
    private void ApplySettingsView()
    {
        var query = (SettingsSearch.Text ?? "").Trim();
        if (_settingsCategory == "plugins" && query.Length == 0 && SettingsOverlay.IsVisible) EnsureAddonIndex();
        bool searching = query.Length > 0;
        bool any = false;
        foreach (var page in SettingsCategoryPages)
        {
            var key = (string)page.Tag!;
            string catTitle = "";
            bool pageHit = false;
            TextBlock? section = null;
            foreach (var child in page.Children)
            {
                if (child is TextBlock { Tag: "cat-title" } title)
                {
                    catTitle = title.Text ?? "";
                    title.IsVisible = searching;
                }
                else if (child is TextBlock { Classes: var cl } sec && cl.Contains("section"))
                    section = sec;
                else if (child is Border group && group.Child is Panel rows)
                {
                    bool groupHit = false;
                    foreach (var row in rows.Children.OfType<Grid>())
                    {
                        bool hit = !searching || SettingsMatch($"{catTitle} {section?.Text} {SettingsRowText(row)}", query);
                        row.IsVisible = hit;
                        groupHit |= hit;
                    }
                    group.IsVisible = groupHit;
                    if (section is not null) section.IsVisible = groupHit;
                    section = null;
                    pageHit |= groupHit;
                }
            }
            page.IsVisible = searching ? pageHit : key == _settingsCategory;
            any |= page.IsVisible;
            if (_settingsCategoryRows.TryGetValue(key, out var r))
            {
                // searching: the categories with a match light up
                r.Classes.Set("selected", searching ? pageHit : key == _settingsCategory);
                r.Opacity = searching && !pageHit ? 0.5 : 1;
            }
        }
        SettingsNoMatch.IsVisible = !any;
        UpdateSettingsDemo(true); // a category switch glides like a hover (user)
        // the category reset names the open category; not while searching,
        // and not for a category with nothing it would reset
        SettingsResetCategory.Content = $"reset {CategoryTitle(_settingsCategory)}";
        SettingsResetCategory.IsVisible = !searching && CategoryHasResets(_settingsCategory);
    }

    private string CategoryTitle(string key) =>
        SettingsCategoryPages.FirstOrDefault(p => (string)p.Tag! == key)?.Children.OfType<TextBlock>()
            .FirstOrDefault(t => t.Tag as string == "cat-title")?.Text ?? key;

    private bool CategoryHasResets(string key)
    {
        var page = SettingsCategoryPages.FirstOrDefault(p => (string)p.Tag! == key);
        if (page is null) return false;
        if (key == "hotkeys") return true;
        if (_addonSettings.Values.FirstOrDefault(a => a.Page == page) is { } addon) return addon.Spec.Items.Any(i => i.Kind != "section");
        bool In(Control c) => Avalonia.LogicalTree.LogicalExtensions.IsLogicalAncestorOf(page, c);
        return _colorSettings.Any(c => In(c.Host)) || _numberSettings.Any(n => In(n.Box)) || In(SetShowMinor) || In(SetShowDots) || In(SetLabelText) || In(PictureToolRows);
    }

    // ---- demo map (step 5) ----
    private MapCanvas? _settingsDemo;
    // whether the demo shows the grid tool over its painted picture
    private bool _settingsDemoOnGrid;
    // the players' view of the demo, beside it on the reveal page
    private MapCanvas? _settingsDemoPlayer;
    private Grid? _settingsDemoGrid;
    private Border? _settingsDemoPlayerCell;
    private TextBlock? _settingsDemoCaption, _settingsDemoPlayerCaption;

    private static TextBlock DemoCaption(string text) => new()
    {
        Text = text, FontSize = 11, Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(170, 12, 12, 16)),
        Padding = new Thickness(6, 2), Margin = new Thickness(4), IsHitTestVisible = false,
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
    };
    private (string category, string? section)? _settingsHoverSection;
    // the category whose extras (measurements, sight) the demo shows
    private string? _settingsDemoCategory = null;
    // a category was just picked: its page shows from the top
    private bool _settingsPageTop = true;

    // a fresh demo each time the panel opens: the campaign's door types and
    // statuses may have changed since
    private void BuildSettingsDemo()
    {
        var (doc, lib, presets) = SettingsDemo.Build(ActivePresets);
        _settingsDemoOnGrid = false;
        _settingsDemo ??= new MapCanvas { IsHitTestVisible = false, Focusable = false };
        _settingsDemoPlayer ??= new MapCanvas { IsHitTestVisible = false, Focusable = false, ShowPreviewBanner = false };
        foreach (var c in new[] { _settingsDemo, _settingsDemoPlayer })
        {
            c.PlayerPreview = false;
            c.Settings = _settings;
            c.Presets = presets;
            c.Library = lib;
            c.Document = doc;
            c.TimerZoom = SettingsDemo.TimerZoom;
            c.TimedStatuses = true; // the demo shows the timer settings, combat addon or not
            c.CursorCell = SettingsDemo.HoverCell;
        }
        // the grid tool section's painted picture, below the rooms (DM's demo only)
        _settingsDemo.DemoBackdrop = SettingsDemo.Picture();
        _settingsDemo.CancelGrid();
        _settingsDemoPlayer.PlayerPreview = true; // exactly what players are sent
        _settingsDemoCategory = null; // the new demo gets its category's extras again
        if (_settingsDemoGrid is null)
        {
            // the demo, and on the reveal page the players' view beside it,
            // each with a small caption
            _settingsDemoGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
            _settingsDemoCaption = DemoCaption("reveal tool");
            _settingsDemoPlayerCaption = DemoCaption("players see");
            var playerCell = new Border { BorderBrush = SettingsDemoHost.BorderBrush, BorderThickness = new Thickness(1, 0, 0, 0), Child = _settingsDemoPlayer };
            Grid.SetColumn(playerCell, 1); Grid.SetColumn(_settingsDemoPlayerCaption, 1);
            _settingsDemoGrid.Children.Add(_settingsDemo);
            _settingsDemoGrid.Children.Add(playerCell);
            _settingsDemoGrid.Children.Add(_settingsDemoCaption);
            _settingsDemoGrid.Children.Add(_settingsDemoPlayerCaption);
            _settingsDemoPlayerCell = playerCell;
            SettingsDemoHost.Child = _settingsDemoGrid;
            // a new size keeps the same area in view
            foreach (var c in new[] { _settingsDemo, _settingsDemoPlayer })
                c.PropertyChanged += (_, e) =>
                {
                    if (e.Property == BoundsProperty && c.ShowAreaTarget is { } r) c.ShowArea(r, false, c.ShowAreaMargin);
                };
        }
        UpdateSettingsDemo(false);
    }

    /// the section the demo frames: the one under the mouse, else the first
    /// one showing at the top of the list
    public (string category, string? section)? SettingsDemoSection()
    {
        // a hovered section only counts while its category shows: switching
        // category under the mouse does not always send a pointer exit
        if (_settingsHoverSection is { } h && SettingsCategoryPages.Any(p => p.IsVisible && (string)p.Tag! == h.category)) return h;
        foreach (var page in SettingsCategoryPages.Where(p => p.IsVisible))
        {
            TextBlock? heading = null;
            foreach (var child in page.Children)
            {
                if (child is TextBlock { Classes: var cl } t && cl.Contains("section")) { heading = t; continue; }
                if (child is not Border { IsVisible: true } group) continue;
                // a page just switched to opens at the top, before its layout
                // is ready: its first group is the one showing
                if (_settingsPageTop || group.Bounds.Height <= 0) return ((string)page.Tag!, heading?.Text);
                // the group's bottom, in the scroll viewer's view
                var p = group.TranslatePoint(new Point(0, group.Bounds.Height), SettingsScroll);
                if (p is null || p.Value.Y > 4) return ((string)page.Tag!, heading?.Text);
                heading = null;
            }
        }
        return null;
    }

    private void UpdateSettingsDemo(bool animate)
    {
        if (_settingsDemo is null) return;
        var sec = SettingsDemoSection();
        Rect? frame = sec is { } s ? SettingsDemo.FramingFor(s.category, s.section) : null;
        double margin = sec is { } m ? SettingsDemo.MarginFor(m.category, m.section) : 1;
        // a demo coming into view jumps: there is nothing showing to glide from
        animate &= SettingsDemoHost.IsVisible;
        SettingsDemoHost.IsVisible = frame is not null && !_settingsFolded;
        // the picture map page glides to the painted picture below the rooms
        // and shows the grid tool over it (any section of the page)
        bool onGrid = sec is { } gs && gs.category == SettingsDemo.PictureCategory;
        if (onGrid != _settingsDemoOnGrid)
        {
            _settingsDemoOnGrid = onGrid;
            _settingsDemo.CancelGrid();
            if (onGrid)
            {
                SettingsDemo.ShowFor(_settingsDemo, null); // no measurements or sight over it
                _settingsDemo.Mode = ToolMode.Grid;
                _settingsDemo.GridSpanCells = SettingsDemo.GridBoxCells;
                _settingsDemo.ShowGridBox(SettingsDemo.GridBoxFrom, SettingsDemo.GridBoxTo);
                // no players' view beside it
                _settingsDemoPlayerCell!.IsVisible = _settingsDemoCaption!.IsVisible = _settingsDemoPlayerCaption!.IsVisible = false;
                Grid.SetColumnSpan(_settingsDemo, 2);
            }
            else _settingsDemoCategory = null; // the category's extras again
        }
        if (!onGrid && sec?.category is { } cat && cat != _settingsDemoCategory)
        {
            _settingsDemoCategory = cat;
            SettingsDemo.ShowFor(_settingsDemo, cat);
            // reveal: the players' view beside the reveal tool
            bool both = cat == "reveal";
            _settingsDemoPlayerCell!.IsVisible = _settingsDemoCaption!.IsVisible = _settingsDemoPlayerCaption!.IsVisible = both;
            Grid.SetColumnSpan(_settingsDemo, both ? 1 : 2);
            if (both && frame is { } pf) _settingsDemoPlayer!.ShowArea(pf, false, margin);
        }
        if (frame is { } f && (f != _settingsDemo.ShowAreaTarget || margin != _settingsDemo.ShowAreaMargin))
            _settingsDemo.ShowArea(f, animate && _settingsDemo.Bounds.Width > 0, margin);
    }
}
