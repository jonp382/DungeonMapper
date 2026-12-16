using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DungeonMapper.Models;
using DungeonMapper.PluginSupport;
using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// the schema UI addons ask for (agent/plugins.md, step 3), drawn in the app's
// own styles: buttons on the plugin bar (the map strip, right of the map
// list, extra ones behind » like spreadsheet tabs), floating panels over the
// map (dragged by their title, like the combat tracker), a settings category
// each, and a section at the end of the pawn menu. every addon callback runs
// through the plugin manager's guard: an addon that fails is switched off and
// everything it added goes.
public partial class MainWindow
{
    private sealed class AddonBarItem(PluginEntry entry, string key, BarButtonSpec spec)
    {
        public PluginEntry Entry = entry;
        public string Key = key;
        public BarButtonSpec Spec = spec;
        public Button? Button;
        /// its width when last shown (0: not measured yet)
        public double Width;
    }

    private sealed class AddonPanel(PluginEntry entry, string key, PanelSpec spec)
    {
        public PluginEntry Entry = entry;
        public string Key = key;
        public PanelSpec Spec = spec;
        public readonly Border Frame = new()
        {
            Classes = { "addon-panel" }, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            IsVisible = false,
        };
        public bool Shown, Folded, Placed, Dirty;
        // where it was scrolled to, kept across redraws (user: adding an item
        // jumped back to the top); the size the user dragged it to
        public double ScrollY;
        /// the footer's scroll offset, kept while it shows the same thing
        /// (its first piece's text: a calendar day), so adding a note to the
        /// footer does not send it back to the top (user)
        public double FooterScrollY;
        public string? FooterKey;
        /// what was picked (active) in the content when last drawn: a newly
        /// picked one is scrolled into view, above the footer (user)
        public string? PickedKey;
        public double? UserWidth, UserHeight;
    }

    private sealed class AddonSettings(PluginEntry entry, SettingsCategorySpec spec, StackPanel page)
    {
        public PluginEntry Entry = entry;
        public SettingsCategorySpec Spec = spec;
        public StackPanel Page = page;
    }

    private readonly List<AddonBarItem> _addonBar = new();
    private readonly List<AddonPanel> _addonPanels = new();
    private readonly Dictionary<PluginEntry, AddonSettings> _addonSettings = new();
    private readonly List<(PluginEntry Entry, PawnSectionSpec Spec)> _addonPawnSections = new();
    // the pawn menu's addon part and the pawn it is for (null: not open)
    private StackPanel? _addonPawnHost;
    private Pawn? _addonPawnFor;
    private bool _addonPawnPosted;

    /// tests: the plugin bar buttons shown and those behind »
    internal IReadOnlyList<(string label, bool shown)> PluginBarButtons =>
        _addonBar.Select(b => (b.Spec.Label, b.Button?.IsVisible == true)).ToList();

    private void InitAddonUi()
    {
        // a long map name is cut short with ... (user, Dec 11); the list shows it whole on hover
        MapList.MaxWidth = 260;
        MapList.ItemTemplate = new FuncDataTemplate<string>((name, _) => // not recycled: the text comes from the item
        {
            var tb = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(tb, name);
            return tb;
        }, false);
        // after the layout pass that resized it (measuring the buttons inside
        // that pass does not take), and only when its width really changed
        PluginBar.SizeChanged += (_, e) => { if (e.WidthChanged) QueuePluginBarLayout(); };
        PluginBarMore.Click += (_, _) => ShowPluginBarMore();
        ToolTip.SetTip(PluginBarMore, "more plugin buttons");
    }

    /// an addon asks for a text file: an open dialog, then its text (2 MB at
    /// most) and name go to the addon, guarded. cancelled: nothing happens
    private async void PickAddonTextFile(PluginEntry p, string title, IReadOnlyList<string> extensions, Action<string?, string?> done)
    {
        try
        {
            var types = extensions.Count == 0 ? null : new[] { new FilePickerFileType(string.Join(", ", extensions)) { Patterns = extensions.Select(e => "*." + e).ToList() } };
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = $"{p.Name}: {title}", AllowMultiple = false, FileTypeFilter = types });
            if (files.Count == 0 || p.State != PluginState.On) return;
            var f = files[0];
            string text;
            await using (var s = await f.OpenReadAsync())
            {
                if (s.CanSeek && s.Length > LuaAddon.MaxTextFile) { SetStatus($"{f.Name} is too big for {p.Name} (2 MB at most)", StatusKind.Warning); return; }
                using var r = new System.IO.StreamReader(s);
                var buf = new char[LuaAddon.MaxTextFile + 1];
                int n = await r.ReadBlockAsync(buf, 0, buf.Length);
                if (n > LuaAddon.MaxTextFile) { SetStatus($"{f.Name} is too big for {p.Name} (2 MB at most)", StatusKind.Warning); return; }
                text = new string(buf, 0, n);
            }
            AddonCall(p, () => done(text, f.Name));
        }
        catch (Exception ex) { SetStatus($"could not open the file: {ex.Message}", StatusKind.Error); }
    }

    /// runs an addon's callback; a failure switches the addon off
    private void AddonCall(PluginEntry p, Action? call)
    {
        if (call is null || _pluginManager is null) return;
        _pluginManager.Guard(p, call);
    }

    /// everything an addon added goes (switched off, failed)
    private void RemoveAddonUi(PluginEntry p)
    {
        foreach (var x in _addonStrips.Where(x => x.Entry == p).ToList()) SetAddonStrip(p, x.Key, null);
        SetAddonMarks(p, new Dictionary<string, string>());
        SetAddonBadges(p, new Dictionary<string, PawnBadge>());
        _addonHotkeys.RemoveAll(h => h.Entry == p);
        SetAddonTimedStatuses(p, false);
        foreach (var b in _addonBar.Where(b => b.Entry == p).ToList()) SetAddonBarButton(p, b.Key, null);
        foreach (var x in _addonPanels.Where(x => x.Entry == p).ToList()) SetAddonPanel(p, x.Key, null);
        SetAddonSettings(p, null);
        SetAddonPawnSection(p, null);
    }

    // ---------- plugin bar ----------

    private void SetAddonBarButton(PluginEntry p, string key, BarButtonSpec? spec)
    {
        var item = _addonBar.FirstOrDefault(b => b.Entry == p && b.Key == key);
        if (spec is null)
        {
            if (item is null) return;
            _addonBar.Remove(item);
            if (item.Button is not null) PluginBar.Children.Remove(item.Button);
        }
        else if (item is null)
        {
            item = new AddonBarItem(p, key, spec);
            var b = new Button { Classes = { "btn" }, FontSize = 12, Padding = new Thickness(10, 3), VerticalAlignment = VerticalAlignment.Center, Tag = $"bar-{p.Id}-{key}" };
            b.Click += (_, _) => { AddonCall(item.Entry, item.Spec.OnClick); FocusCanvas(); };
            item.Button = b;
            _addonBar.Add(item);
            PluginBar.Children.Add(b);
        }
        else item.Spec = spec;
        if (item?.Button is { } btn && spec is not null)
        {
            if (btn.Content as string != spec.Label) item.Width = 0;
            btn.Content = spec.Label;
            btn.Classes.Set("primary", spec.Active);
            ToolTip.SetTip(btn, string.IsNullOrWhiteSpace(spec.Tip) ? $"{spec.Label} ({p.Name})" : $"{spec.Tip} ({p.Name})");
        }
        QueuePluginBarLayout();
    }

    private bool _pluginBarPosted;

    private void QueuePluginBarLayout()
    {
        if (_pluginBarPosted) return;
        _pluginBarPosted = true;
        Dispatcher.UIThread.Post(() => { _pluginBarPosted = false; LayoutPluginBar(); });
    }

    // shows the buttons that fit, the rest go behind » (its menu lists them)
    private void LayoutPluginBar()
    {
        double room = PluginBar.Bounds.Width;
        if (room <= 0) room = double.PositiveInfinity; // not laid out yet: all show
        double used = 0, more = 34;
        // a hidden button measures 0: each keeps the width it had when shown
        var widths = _addonBar.Select(b =>
        {
            if (b.Button!.IsVisible || b.Width <= 0) { bool was = b.Button.IsVisible; b.Button.IsVisible = true; b.Button.Measure(Size.Infinity); b.Width = b.Button.DesiredSize.Width; b.Button.IsVisible = was; }
            return b.Width + PluginBar.Spacing;
        }).ToList();
        bool all = widths.Sum() <= room;
        bool full = false;
        for (int i = 0; i < _addonBar.Count; i++)
        {
            bool fits = !full && (all || used + widths[i] <= room - more);
            if (fits) used += widths[i];
            else full = true;
            _addonBar[i].Button!.IsVisible = fits;
        }
        PluginBarMore.IsVisible = !all;
    }

    private void ShowPluginBarMore()
    {
        var menu = new MenuFlyout();
        foreach (var b in _addonBar.Where(b => b.Button?.IsVisible != true))
        {
            var item = b;
            var mi = new MenuItem { Header = b.Spec.Label + (b.Spec.Active ? "  ●" : "") };
            ToolTip.SetTip(mi, item.Entry.Name);
            mi.Click += (_, _) => { AddonCall(item.Entry, item.Spec.OnClick); FocusCanvas(); };
            menu.Items.Add(mi);
        }
        menu.ShowAt(PluginBarMore);
    }

    // ---------- panels ----------

    private AddonPanel? FindAddonPanel(PluginEntry p, string key) => _addonPanels.FirstOrDefault(x => x.Entry == p && x.Key == key);

    private void SetAddonPanel(PluginEntry p, string key, PanelSpec? spec)
    {
        var panel = FindAddonPanel(p, key);
        if (spec is null)
        {
            if (panel is null) return;
            _addonPanels.Remove(panel);
            AddonPanels.Children.Remove(panel.Frame);
            return;
        }
        if (panel is null)
        {
            panel = new AddonPanel(p, key, spec) { Frame = { Tag = $"panel-{p.Id}-{key}" } };
            _addonPanels.Add(panel);
            AddonPanels.Children.Add(panel.Frame);
        }
        else panel.Spec = spec;
        QueueAddonPanel(panel);
    }

    // floating text over a panel: rises and fades over the piece with that key
    // (or the panel's title), one after another
    private readonly Dictionary<AddonPanel, Queue<(string Text, Color Color, string? Anchor)>> _addonFloats = new();

    private void FloatAddonPanelText(PluginEntry p, string key, string text, string? color, string? anchor)
    {
        if (FindAddonPanel(p, key) is not { } panel) return;
        var col = Color.TryParse(color, out var c) ? c : Color.Parse("#f2c94c");
        if (!_addonFloats.TryGetValue(panel, out var q)) _addonFloats[panel] = q = new();
        q.Enqueue((text, col, anchor));
        if (q.Count == 1) Dispatcher.UIThread.Post(() => NextAddonFloat(panel), DispatcherPriority.Background);
    }

    public static int AddonFloatMs = 1800;
    // the floats rising now: each ends at once (tests, a closing panel)
    private readonly List<Action> _addonFloatEnds = new();

    /// ends the floating texts now; the next queued ones start
    public void FinishAddonFloats() { foreach (var end in _addonFloatEnds.ToList()) end(); }

    private void NextAddonFloat(AddonPanel panel)
    {
        if (!_addonFloats.TryGetValue(panel, out var q) || q.Count == 0) return;
        var (text, col, anchor) = q.Peek();
        void Done()
        {
            if (q.Count > 0) q.Dequeue();
            if (q.Count > 0) NextAddonFloat(panel);
        }
        if (!panel.Shown || !_addonPanels.Contains(panel)) { Done(); return; }
        Control target = panel.Frame;
        if (anchor is not null)
            foreach (var v in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(panel.Frame))
                if (v is Control ctl && Equals(ctl.Tag, "addon-key:" + anchor) && ctl.IsEffectivelyVisible) { target = ctl; break; }
        var at = target.TranslatePoint(new Point(0, 0), AddonPanels) ?? new Point(panel.Frame.Margin.Left, panel.Frame.Margin.Top);
        var label = new TextBlock
        {
            Text = text, Foreground = new SolidColorBrush(col), FontSize = 18, FontWeight = FontWeight.Bold, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Tag = "addon-float",
            Effect = new DropShadowEffect { BlurRadius = 6, OffsetX = 0, OffsetY = 1, Color = Colors.Black, Opacity = 0.9 },
        };
        double x0 = at.X, y0 = at.Y - 26;
        label.Margin = new Thickness(x0, y0, 0, 0);
        AddonPanels.Children.Add(label);
        var started = DateTime.UtcNow;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        Action? end = null;
        end = () =>
        {
            timer.Stop();
            _addonFloatEnds.Remove(end!);
            AddonPanels.Children.Remove(label);
            Done();
        };
        _addonFloatEnds.Add(end);
        timer.Tick += (_, _) =>
        {
            double t = (DateTime.UtcNow - started).TotalMilliseconds / AddonFloatMs;
            if (t >= 1) { end(); return; }
            label.Margin = new Thickness(x0, y0 - 34 * t, 0, 0);
            label.Opacity = t < 0.7 ? 1 : 1 - (t - 0.7) / 0.3;
        };
        timer.Start();
    }

    private void ShowAddonPanel(PluginEntry p, string key, bool shown)
    {
        if (FindAddonPanel(p, key) is not { } panel) return;
        panel.Shown = shown;
        if (shown && !panel.Placed)
        {
            // a new panel opens near the top left of the map, under any open one
            int open = _addonPanels.Count(x => x.Shown && x != panel);
            panel.Frame.Margin = new Thickness(12 + 24 * open, 12 + 24 * open, 0, 0);
            panel.Placed = true;
        }
        panel.Frame.IsVisible = shown;
        QueueAddonPanel(panel);
    }

    // a panel redraws once after its addon is done changing it (not inside
    // the addon's own call, which may come from a click in that panel)
    private void QueueAddonPanel(AddonPanel panel)
    {
        if (panel.Dirty) return;
        panel.Dirty = true;
        Dispatcher.UIThread.Post(() =>
        {
            panel.Dirty = false;
            if (_addonPanels.Contains(panel)) RenderAddonPanel(panel);
        });
    }

    /// a grid with cell_width: its columns follow its width (as many cells of
    /// at least that width as fit), the cells reflowing in order
    private static void FlowGridColumns(Grid g, double least)
    {
        int shown = -1;
        void Flow(double width)
        {
            if (width <= 0) return;
            int cols = Math.Max(1, (int)Math.Floor((width + g.ColumnSpacing) / (least + g.ColumnSpacing)));
            if (cols == shown) return;
            shown = cols;
            g.ColumnDefinitions.Clear();
            for (int i = 0; i < cols; i++) g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            g.RowDefinitions.Clear();
            int count = g.Children.Count;
            for (int r = 0; r < (count + cols - 1) / cols; r++) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int i = 0; i < count; i++)
            {
                Grid.SetColumn(g.Children[i], i % cols);
                Grid.SetRow(g.Children[i], i / cols);
            }
        }
        g.SizeChanged += (_, e) => Flow(e.NewSize.Width);
    }

    /// a panel's part at its scale (PanelSpec.Scale): laid out smaller, drawn bigger
    private static Control Scaled(Control c, double scale) =>
        scale == 1 ? c : new LayoutTransformControl { LayoutTransform = new ScaleTransform(scale, scale), Child = c };

    private void RenderAddonPanel(AddonPanel panel)
    {
        var p = panel.Entry;
        panel.Frame.Width = panel.UserWidth ?? panel.Spec.Width;
        var dock = new DockPanel();
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeAll), Margin = new Thickness(10, 6, 4, 6) };
        head.Children.Add(new TextBlock { Text = panel.Spec.Title, Classes = { "body", "strong" }, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var fold = Btn(panel.Folded ? "▸" : "▾");
        fold.Classes.Add("quiet");
        fold.Padding = new Thickness(6, 0);
        ToolTip.SetTip(fold, panel.Folded ? "unfold" : "fold to the title");
        fold.Click += (_, _) => { panel.Folded = !panel.Folded; RenderAddonPanel(panel); FocusCanvas(); };
        Grid.SetColumn(fold, 1);
        head.Children.Add(fold);
        var close = Btn("×");
        close.Classes.Add("quiet");
        close.Padding = new Thickness(6, 0);
        ToolTip.SetTip(close, "close");
        close.Click += (_, _) => { ShowAddonPanel(p, panel.Key, false); FocusCanvas(); };
        Grid.SetColumn(close, 2);
        head.Children.Add(close);
        Point? from = null;
        Thickness start = default;
        head.PointerPressed += (_, e) =>
        {
            if (e.Source is Visual v && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Button>(v, true) is not null) return;
            from = e.GetPosition(this);
            start = panel.Frame.Margin;
            e.Pointer.Capture(head);
        };
        head.PointerMoved += (_, e) =>
        {
            if (from is not { } f) return;
            var now = e.GetPosition(this);
            var area = Canvas.Bounds;
            double x = Math.Clamp(start.Left + now.X - f.X, 0, Math.Max(0, area.Width - panel.Frame.Bounds.Width));
            double y = Math.Clamp(start.Top + now.Y - f.Y, 0, Math.Max(0, area.Height - 40));
            panel.Frame.Margin = new Thickness(x, y, 0, 0);
        };
        head.PointerReleased += (_, e) => { from = null; e.Pointer.Capture(null); };
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        // the header: pinned under the title, over the content, never scrolled away
        if (!panel.Folded && panel.Spec.Header is { Count: > 0 } top)
        {
            var hwrap = new DockPanel { Tag = "addon-panel-header" };
            var hbody = new StackPanel { Spacing = 6, Margin = new Thickness(10, 0, 14, 8) };
            RenderAddonNodes(p, top, hbody);
            Control htop = Scaled(hbody, panel.Spec.Scale);
            var hline = new Border { Classes = { "divider" }, Width = double.NaN, Height = 1, Margin = new Thickness(10, 0, 10, 6) };
            DockPanel.SetDock(htop, Dock.Top);
            DockPanel.SetDock(hline, Dock.Bottom);
            hwrap.Children.Add(hline);
            hwrap.Children.Add(htop);
            DockPanel.SetDock(hwrap, Dock.Top);
            dock.Children.Add(hwrap);
        }
        // the content and the footer share one height (user, Dec 14): a footer
        // takes its room from the content, so the panel does not grow or
        // shrink as one comes and goes. a short panel still fits what it has
        var bodyDock = new DockPanel { Tag = "addon-panel-body" };
        if (panel.UserHeight is { } uh) bodyDock.Height = uh;
        else bodyDock.MaxHeight = Math.Max(160, Canvas.Bounds.Height * 0.7);
        if (!panel.Folded) dock.Children.Add(bodyDock);
        if (!panel.Folded)
        {
            var body = new StackPanel { Spacing = 6, Margin = new Thickness(10, 0, 14, 10) };
            RenderAddonNodes(p, panel.Spec.Content, body);
            var scaledBody = Scaled(body, panel.Spec.Scale);
            var sv = new ScrollViewer
            {
                Content = scaledBody,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                AllowAutoHide = false, // a scroll bar that stays (user)
                Tag = "addon-panel-scroll",
            };
            // back to where it was once laid out, then follow the user's scrolling;
            // a newly picked row or cell is brought into view (not one picked
            // before: scrolling away from it stays where it is)
            var picked = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(body).OfType<Control>().FirstOrDefault(c => c.Classes.Contains("picked"));
            string? pickedKey = picked is null ? null : string.Join("|", Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(picked).OfType<TextBlock>().Select(t => t.Text));
            bool newPick = picked is not null && pickedKey != panel.PickedKey;
            panel.PickedKey = pickedKey;
            double keep = panel.ScrollY;
            bool restoring = keep > 0 || newPick;
            sv.ScrollChanged += (_, _) => { if (!restoring) panel.ScrollY = sv.Offset.Y; };
            if (restoring)
            {
                void Restore(object? _, EventArgs __)
                {
                    if (sv.Extent.Height <= 0) return;
                    sv.LayoutUpdated -= Restore;
                    double max = Math.Max(0, sv.Extent.Height - sv.Viewport.Height);
                    double y = Math.Min(keep, max);
                    if (newPick && picked!.TranslatePoint(new Point(0, 0), scaledBody) is { } at)
                    {
                        double top = at.Y - 4, bottom = at.Y + picked.Bounds.Height + 4;
                        if (bottom > y + sv.Viewport.Height) y = Math.Min(max, bottom - sv.Viewport.Height);
                        if (top < y) y = Math.Max(0, top);
                    }
                    sv.Offset = new Vector(0, y);
                    restoring = false;
                    panel.ScrollY = sv.Offset.Y;
                }
                sv.LayoutUpdated += Restore;
            }
            bodyDock.Children.Add(sv);
        }
        // the footer: pinned under the content, scrolling on its own when long
        if (!panel.Folded && panel.Spec.Footer is { Count: > 0 } foot)
        {
            var fbody = new StackPanel { Spacing = 6, Margin = new Thickness(10, 6, 14, 10) };
            RenderAddonNodes(p, foot, fbody);
            var fsv = new ScrollViewer
            {
                // at most half the shared height: the content always keeps some
                Content = Scaled(fbody, panel.Spec.Scale), MaxHeight = Math.Max(60, (panel.UserHeight ?? Math.Max(160, Canvas.Bounds.Height * 0.7)) * 0.5), Tag = "addon-panel-footer",
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, AllowAutoHide = false,
            };
            string footKey = (foot[0].Text ?? foot[0].Label ?? foot[0].Kind) ?? "";
            if (footKey != panel.FooterKey) { panel.FooterKey = footKey; panel.FooterScrollY = 0; }
            double fkeep = panel.FooterScrollY;
            bool frestoring = fkeep > 0;
            fsv.ScrollChanged += (_, _) => { if (!frestoring) panel.FooterScrollY = fsv.Offset.Y; };
            if (frestoring)
            {
                void FRestore(object? _, EventArgs __)
                {
                    if (fsv.Extent.Height <= 0) return;
                    fsv.LayoutUpdated -= FRestore;
                    fsv.Offset = new Vector(0, Math.Min(fkeep, Math.Max(0, fsv.Extent.Height - fsv.Viewport.Height)));
                    frestoring = false;
                    panel.FooterScrollY = fsv.Offset.Y;
                }
                fsv.LayoutUpdated += FRestore;
            }
            var fwrap = new DockPanel();
            var line = new Border { Classes = { "divider" }, Width = double.NaN, Height = 1, Margin = new Thickness(10, 0, 10, 0) };
            DockPanel.SetDock(line, Dock.Top);
            fwrap.Children.Add(line);
            fwrap.Children.Add(fsv);
            DockPanel.SetDock(fwrap, Dock.Bottom);
            // docked before the content, so the content takes what is left
            bodyDock.Children.Insert(0, fwrap);
        }
        // a corner to drag the panel bigger or smaller
        var grip = new Border
        {
            Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.BottomRightCorner), IsVisible = !panel.Folded, Tag = "addon-panel-grip",
            Child = new TextBlock { Text = "◢", FontSize = 9, Opacity = 0.45, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 2, 1) },
        };
        ToolTip.SetTip(grip, "drag to resize");
        Point? gripFrom = null;
        Size gripStart = default;
        grip.PointerPressed += (_, e) =>
        {
            gripFrom = e.GetPosition(this);
            gripStart = new Size(panel.Frame.Bounds.Width, bodyDock.Bounds.Height > 0 ? bodyDock.Bounds.Height : 200);
            e.Pointer.Capture(grip);
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (gripFrom is not { } f) return;
            var now = e.GetPosition(this);
            ResizeAddonPanel(panel, gripStart.Width + now.X - f.X, gripStart.Height + now.Y - f.Y);
            bodyDock.Height = panel.UserHeight!.Value;
            bodyDock.MaxHeight = double.PositiveInfinity;
            panel.Frame.Width = panel.UserWidth!.Value;
        };
        grip.PointerReleased += (_, e) => { gripFrom = null; e.Pointer.Capture(null); };
        panel.Frame.Child = new Grid { Children = { dock, grip } };
    }

    /// the user drags a panel's corner: its width and the height of its
    /// content, kept within the map area
    private void ResizeAddonPanel(AddonPanel panel, double width, double height)
    {
        var area = Canvas.Bounds;
        panel.UserWidth = Math.Clamp(width, 220, Math.Max(220, area.Width - panel.Frame.Margin.Left - 8));
        panel.UserHeight = Math.Clamp(height, 80, Math.Max(80, area.Height - panel.Frame.Margin.Top - 60));
    }

    // ---------- the pieces (UiNode) ----------

    // a collapsible section's state, by addon and its key (or title), kept
    // across redraws
    private readonly Dictionary<string, bool> _addonCollapsed = new();

    private void RenderAddonNodes(PluginEntry p, List<UiNode> nodes, Panel into)
    {
        // a collapsible section hides what follows it, up to the next section
        List<Control>? under = null;
        bool hidden = false;
        foreach (var n in nodes)
        {
            if (n.Kind == "section")
            {
                under = null;
                hidden = false;
                if (n.Collapsible)
                {
                    string id = $"{p.Id}:{n.Key ?? n.Text}";
                    hidden = _addonCollapsed.TryGetValue(id, out var was) ? was : n.Collapsed;
                    var list = new List<Control>();
                    under = list;
                    into.Children.Add(CollapsibleSection(n, hidden, folded =>
                    {
                        _addonCollapsed[id] = folded;
                        foreach (var c in list) c.IsVisible = !folded;
                    }));
                    continue;
                }
            }
            var ctl = RenderAddonNode(p, n);
            if (under is not null) { under.Add(ctl); ctl.IsVisible = !hidden; }
            into.Children.Add(ctl);
        }
    }

    // a section title with an arrow: clicking it folds what is under it
    private Control CollapsibleSection(UiNode n, bool folded, Action<bool> set)
    {
        var arrow = new TextBlock { Text = folded ? "▸" : "▾", Width = 12, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 2, 0), Opacity = 0.7 };
        var sec = Section(n.Text ?? "", n.Sub);
        var head = new DockPanel { Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Tag = "addon-collapsible" };
        DockPanel.SetDock(arrow, Dock.Left);
        head.Children.Add(arrow);
        head.Children.Add(sec);
        ToolTip.SetTip(head, "click to fold or unfold");
        bool now = folded;
        head.PointerPressed += (_, e) =>
        {
            now = !now;
            arrow.Text = now ? "▸" : "▾";
            set(now);
            e.Handled = true;
        };
        return head;
    }

    private Control RenderAddonNode(PluginEntry p, UiNode n)
    {
        Control c;
        switch (n.Kind)
        {
            case "section":
                c = Section(n.Text ?? "", n.Sub);
                break;
            case "icon":
            {
                // an icon, maybe with its number or word after it (+10, 1d8+5)
                var brush = Color.TryParse(n.Color, out var icol) ? new SolidColorBrush(icol) : (IBrush)(this.FindResource("TextBrush") as IBrush ?? Brushes.White);
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
                sp.Children.Add(AddonIcons.Make(n.Icon ?? "alert", brush, 13));
                if (!string.IsNullOrEmpty(n.Text))
                {
                    var tb = new TextBlock { Text = n.Text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                    tb.Classes.Add(n.Style == "muted" ? "muted" : "body");
                    if (n.Color is not null) tb.Foreground = brush;
                    sp.Children.Add(tb);
                }
                if (!string.IsNullOrWhiteSpace(n.Tip)) ToolTip.SetTip(sp, n.Tip);
                c = sp;
                break;
            }
            case "tag":
            {
                // a colored pill: the color's text on a faint wash of it
                var col = Color.TryParse(n.Color, out var tc) ? tc : Colors.White;
                c = new Border
                {
                    Background = new SolidColorBrush(col, 0.16), BorderBrush = new SolidColorBrush(col, 0.7), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1), VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = n.Text, Foreground = new SolidColorBrush(col), FontSize = 12, FontWeight = FontWeight.SemiBold },
                };
                if (!string.IsNullOrWhiteSpace(n.Tip)) ToolTip.SetTip(c, n.Tip);
                break;
            }
            case "divider":
                c = new Border { Classes = { "divider" }, Width = double.NaN, Height = 1, Margin = new Thickness(0, 2) }; // the style is a vertical line: this one lies flat
                break;
            case "button":
            {
                var b = Btn(n.Label ?? "", primary: n.Style == "primary", danger: n.Style == "danger");
                if (n.Style == "quiet") b.Classes.Add("quiet");
                b.IsEnabled = n.Enabled && n.OnClick is not null;
                if (n.Key is not null) b.Tag = "addon-key:" + n.Key;
                b.Click += (_, _) => { AddonCall(p, n.OnClick); FocusCanvas(); };
                c = b;
                break;
            }
            case "row":
            {
                var row = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 4 };
                RenderAddonNodes(p, n.Items, row);
                c = row;
                break;
            }
            case "column":
            {
                var col = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Top };
                if (n.Width is { } cw) col.Width = cw;
                RenderAddonNodes(p, n.Items, col);
                c = col;
                break;
            }
            case "toggle":
                c = ToggleRow(n.Label ?? "", n.BoolValue, v => AddonCall(p, () => n.OnChange?.Invoke(v)));
                break;
            case "number":
                c = Labeled(n.Label, AddonNumberBox(n.NumberValue, n.Min, n.Max, v => AddonCall(p, () => n.OnChange?.Invoke(v)), n.Relative));
                break;
            case "textbox" when n.Suggestions.Count > 0:
                c = Labeled(n.Label, SuggestBox(n.StringValue ?? "", n.Placeholder, n.Suggestions, v => AddonCall(p, () => n.OnChange?.Invoke(v))));
                break;
            case "textbox":
            {
                var tb = new TextBox { Text = n.StringValue ?? "", PlaceholderText = n.Placeholder, Classes = { "field" } };
                string current = tb.Text;
                void Apply()
                {
                    var v = tb.Text ?? "";
                    if (v == current) return;
                    current = v;
                    AddonCall(p, () => n.OnChange?.Invoke(v));
                }
                tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Apply(); e.Handled = true; } };
                tb.LostFocus += (_, _) => Apply();
                c = Labeled(n.Label, tb);
                break;
            }
            case "grid":
            {
                // equal columns; a cell is a box with its text, a line under, and
                // a click. a cell with no text is an empty space (before the 1st)
                var g = new Grid { ColumnSpacing = 3, RowSpacing = 3 };
                // widths: those columns fixed, the grid as wide as they make it
                for (int ci = 0; ci < n.Columns; ci++)
                    g.ColumnDefinitions.Add(new ColumnDefinition(n.Widths is { } ws && ci < ws.Count ? new GridLength(ws[ci]) : GridLength.Star));
                if (n.Widths is { } wl && wl.Count >= n.Columns) g.HorizontalAlignment = HorizontalAlignment.Left;
                int row = 0;
                if (n.Options.Count > 0)
                {
                    g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    for (int ci = 0; ci < Math.Min(n.Columns, n.Options.Count); ci++)
                    {
                        var h = new TextBlock { Text = n.Options[ci], Classes = { "muted" }, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
                        Grid.SetColumn(h, ci);
                        g.Children.Add(h);
                    }
                    row = 1;
                }
                // cells with text: their look (MainWindow.GridCells.cs); with on_move they drag to reorder
                bool dragging = false;
                var cells = new List<(Border box, int index, UiNode item)>();
                for (int i = 0; i < n.Items.Count; i++)
                {
                    if (i % n.Columns == 0) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    var it = n.Items[i];
                    Control cell;
                    if (it.Check is { } ticked)
                    {
                        // a checkbox: its click is the cell's
                        var cb = new CheckBox { IsChecked = ticked, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Tag = "grid-check", MinWidth = 0 };
                        if (!string.IsNullOrEmpty(it.Tip)) ToolTip.SetTip(cb, it.Tip);
                        if (it.OnClick is { } tick) cb.Click += (_, _) => { AddonCall(p, tick); FocusCanvas(); };
                        else cb.IsEnabled = false;
                        cell = cb;
                    }
                    else if (string.IsNullOrEmpty(it.Text)) cell = new Border();
                    else
                    {
                        var box = BuildGridCell(p, n, it, () => dragging);
                        cells.Add((box, i, it));
                        if (n.OnMove is null && it.OnClick is { } go)
                        {
                            box.Cursor = new Cursor(StandardCursorType.Hand);
                            box.PointerPressed += (_, _) => { AddonCall(p, go); FocusCanvas(); };
                        }
                        cell = box;
                    }
                    Grid.SetColumn(cell, i % n.Columns);
                    Grid.SetRow(cell, row + i / n.Columns);
                    g.Children.Add(cell);
                }
                if (n.OnMove is not null) WireGridDrag(p, n, g, cells, v => dragging = v);
                if (n.CellWidth is { } least && n.Options.Count == 0 && n.Widths is null) FlowGridColumns(g, least);
                c = g;
                break;
            }
            case "color":
            {
                // the app's color button (presets + a full picker). the color is
                // given when the picker closes: one change, and the redraw that
                // follows does not close it mid-drag
                bool has = Color.TryParse(n.StringValue ?? "", out var start);
                (int r, int g, int b) picked = has ? (start.R, start.G, start.B) : (128, 128, 128);
                bool moved = false;
                var btn = ColorButton(picked, rgb => { picked = rgb; moved = true; });
                if (!has && btn.Content is StackPanel { Children.Count: > 1 } bsp && bsp.Children[1] is TextBlock htb) htb.Text = "none";
                if (btn.Flyout is Flyout fly)
                    fly.Closed += (_, _) => { if (moved) { moved = false; var hex = HexOf(picked); AddonCall(p, () => n.OnChange?.Invoke(hex)); } };
                if (!string.IsNullOrWhiteSpace(n.Tip)) ToolTip.SetTip(btn, n.Tip);
                Control body = btn;
                if (n.Clearable && has)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                    row.Children.Add(btn);
                    var none = new Button { Classes = { "btn", "quiet" }, Content = "none", VerticalAlignment = VerticalAlignment.Center };
                    ToolTip.SetTip(none, "no color");
                    none.Click += (_, _) => AddonCall(p, () => n.OnChange?.Invoke(""));
                    row.Children.Add(none);
                    body = row;
                }
                c = Labeled(n.Label, body);
                break;
            }
            case "choice" when n.Style == "dropdown":
            {
                var combo = new ComboBox { MinWidth = 90, VerticalAlignment = VerticalAlignment.Center, PlaceholderText = "pick" };
                ComboBoxItem? current = null;
                foreach (var o in n.Options)
                {
                    // a disabled option shows greyed out and can not be picked
                    var item = new ComboBoxItem { Content = o, Tag = o, IsEnabled = !n.Disabled.Contains(o) };
                    combo.Items.Add(item);
                    if (o == n.StringValue) current = item;
                }
                combo.SelectedItem = current;
                combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is ComboBoxItem { Tag: string o } && o != n.StringValue) AddonCall(p, () => n.OnChange?.Invoke(o)); };
                if (!string.IsNullOrWhiteSpace(n.Tip)) ToolTip.SetTip(combo, n.Tip);
                c = Labeled(n.Label, combo);
                break;
            }
            case "choice":
            {
                var chips = new WrapPanel();
                foreach (var o in n.Options)
                {
                    var opt = o;
                    var chip = Chip(o, o == n.StringValue, null, () => AddonCall(p, () => n.OnChange?.Invoke(opt)));
                    chip.IsEnabled = !n.Disabled.Contains(o);
                    chips.Children.Add(chip);
                }
                c = Labeled(n.Label, chips);
                break;
            }
            case "list":
            {
                var list = new StackPanel { Spacing = 1 };
                if (n.Items.Count == 0 && !string.IsNullOrEmpty(n.Empty)) list.Children.Add(Tx(n.Empty, "muted"));
                foreach (var it in n.Items) list.Children.Add(AddonListItem(p, it));
                c = list;
                break;
            }
            default:
            {
                var tb = new TextBlock { Text = n.Text ?? "", TextWrapping = TextWrapping.Wrap };
                var style = n.Style is "muted" or "strong" or "label" or "refusal" or "hint" ? n.Style : "body";
                tb.Classes.Add(style);
                if (style == "strong") tb.Classes.Add("body");
                if (n.Color is { } col) tb.Foreground = new SolidColorBrush(Color.Parse(col));
                c = tb;
                break;
            }
        }
        if (!string.IsNullOrWhiteSpace(n.Tip) && n.Kind != "item") ToolTip.SetTip(c, n.Tip);
        return c;
    }

    private static Control Labeled(string? label, Control control)
    {
        if (string.IsNullOrEmpty(label)) return control;
        var sp = new StackPanel { Spacing = 2 };
        sp.Children.Add(FieldLabel(label));
        sp.Children.Add(control);
        return sp;
    }

    // a number box for addons: decimals allowed, applies on enter or focus
    // loss, out of range is refused in red
    /// a textbox offering suggestions as the user types (an item catalog).
    /// a suggestion picked with the mouse, or highlighted when enter is
    /// pressed, is what it gives (user: clicking one gave the half-typed
    /// text). enter gives typed text; leaving the box only a whole suggestion
    public static AutoCompleteBox SuggestBox(string value, string? placeholder, IReadOnlyList<string> suggestions, Action<string> onChange)
    {
        var ab = new AutoCompleteBox
        {
            ItemsSource = suggestions, Text = value, Watermark = placeholder,
            FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, MaxDropDownHeight = 260, MinWidth = 160,
        };
        string current = value;
        void Give(string v)
        {
            if (v == current) return;
            current = v;
            onChange(v);
        }
        // enter: the highlighted suggestion when the list is open, else the text.
        // caught before the box handles enter itself
        ab.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            var v = ab.IsDropDownOpen && ab.SelectedItem is string s ? s : ab.Text ?? "";
            ab.IsDropDownOpen = false;
            Give(v);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // a suggestion clicked: the list closes with it picked
        ab.DropDownClosed += (_, _) => { if (ab.SelectedItem is string s) Give(s); };
        // leaving the box gives the text only when it is a whole suggestion
        // ("wizard" is Wizard): half-typed text never is (user: clicking a
        // suggestion gave "Rope"), and a name of its own needs enter
        ab.LostFocus += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (ab.IsDropDownOpen || ab.IsKeyboardFocusWithin) return;
            var t = (ab.Text ?? "").Trim();
            if (suggestions.FirstOrDefault(s => string.Equals(s, t, StringComparison.OrdinalIgnoreCase)) is { } whole) Give(whole);
        });
        return ab;
    }

    /// what a number box's text means: a number from min to max, or with
    /// relative, "-7" / "+5" from the current value (kept within min and
    /// max). null when it is not a number it takes
    public static double? NumberEntry(string? text, double current, double min, double max, bool relative)
    {
        var s = (text ?? "").Trim().Replace(" ", "");
        bool change = relative && s.Length > 1 && (s[0] == '-' || s[0] == '+');
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return null;
        if (change) return Math.Clamp(current + v, min, max);
        return v >= min && v <= max ? v : null;
    }

    private static TextBox AddonNumberBox(double value, double min, double max, Action<double> onChange, bool relative = false)
    {
        string Show(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        var tb = new TextBox { Text = Show(value), Classes = { "field", "number" }, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 64 };
        var range = min > -999999 || max < 999999 ? $"{Show(min)} to {Show(max)}" : null;
        var tip = relative ? (range is null ? "" : range + ". ") + "type -7 or +5 to change it by that much" : range;
        if (tip is not null) ToolTip.SetTip(tb, tip);
        double current = value;
        void Apply()
        {
            if (NumberEntry(tb.Text, current, min, max, relative) is double v)
            {
                tb.Classes.Remove("invalid");
                tb.Text = Show(v);
                if (v != current) { current = v; onChange(v); }
            }
            else tb.Classes.Add("invalid");
        }
        tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Apply(); e.Handled = true; } };
        tb.LostFocus += (_, _) => Apply();
        return tb;
    }

    // a list row: a pawn's icon when it is one, text and a second line, the
    // addon's controls at the right. the current one is highlighted, a done
    // one greyed. a click runs on_click, or finds the pawn
    private Control AddonListItem(PluginEntry p, UiNode it)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 6 };
        Pawn? pawn = it.PawnId is { } id ? PanelDoc.Pawns.Values.FirstOrDefault(q => q.Id == id) : null;
        if (pawn is not null && PanelLibrary.Find(pawn.TemplateId) is { } t) g.Children.Add(PawnIcon(t, 20, statuses: pawn.Statuses));
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        mid.Children.Add(new TextBlock { Text = it.Text, Classes = { "body" }, TextTrimming = TextTrimming.CharacterEllipsis });
        if (it.Parts.Count > 0)
        {
            var line = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 10, LineSpacing = 2 };
            RenderAddonNodes(p, it.Parts, line);
            mid.Children.Add(line);
        }
        else if (!string.IsNullOrEmpty(it.Sub)) mid.Children.Add(new TextBlock { Text = it.Sub, Classes = { "muted" }, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(mid, 1);
        g.Children.Add(mid);
        Panel? right = null;
        if (it.Right.Count > 0)
        {
            right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            foreach (var n in it.Right)
            {
                var ctl = RenderAddonNode(p, n);
                if (ctl is Button b) b.Padding = new Thickness(6, 1);
                right.Children.Add(ctl);
            }
            Grid.SetColumn(right, 2);
            g.Children.Add(right);
        }
        var row = new Border { Child = g, Classes = { "row", "compact" }, Padding = new Thickness(4, 2), Background = Brushes.Transparent };
        // a second line or controls need more than the compact row's height
        // (user: the lines ran into the next item's)
        if (!string.IsNullOrEmpty(it.Sub) || it.Parts.Count > 0 || right is not null) { row.Height = double.NaN; row.MinHeight = 26; row.Padding = new Thickness(4, 3); }
        if (it.Active) { row.Classes.Add("selected"); row.Classes.Add("picked"); }
        if (it.Dim) row.Opacity = 0.55;
        if (!string.IsNullOrWhiteSpace(it.Tip)) ToolTip.SetTip(row, it.Tip);
        else if (pawn is not null && it.OnClick is null) ToolTip.SetTip(row, "click to find it on the map");
        if (it.OnClick is not null || pawn is not null)
        {
            row.Cursor = new Cursor(StandardCursorType.Hand);
            row.PointerPressed += (_, e) =>
            {
                if (right is not null && e.Source is Visual v && IsInside(v, right)) return;
                if (it.OnClick is not null) AddonCall(p, it.OnClick);
                else if (pawn is not null) Canvas.CenterOn(pawn.Cell);
                FocusCanvas();
            };
        }
        return row;
    }

    private static bool IsInside(Visual v, Visual target)
    {
        for (Visual? x = v; x is not null; x = Avalonia.VisualTree.VisualExtensions.GetVisualParent(x))
            if (ReferenceEquals(x, target)) return true;
        return false;
    }

    // ---------- settings ----------

    private JsonObject AddonSettingValues(PluginEntry p)
    {
        if (!_settings.PluginSettings.TryGetValue(p.Id, out var v)) _settings.PluginSettings[p.Id] = v = new JsonObject();
        return v;
    }

    private JsonNode? GetAddonSetting(PluginEntry p, string key)
    {
        var spec = _addonSettings.TryGetValue(p, out var s) ? s.Spec.Items.FirstOrDefault(i => i.Kind != "section" && i.Key == key) : null;
        var stored = _settings.PluginSettings.TryGetValue(p.Id, out var v) ? v[key] : null;
        if (stored is not null && (spec is null || Fits(spec, stored))) return stored.DeepClone();
        return spec?.Default?.DeepClone();
    }

    // a stored value that still fits the setting (an addon update may change it)
    private static bool Fits(SettingSpec s, JsonNode v) => s.Kind switch
    {
        "toggle" => v is JsonValue jv && jv.TryGetValue<bool>(out _),
        "number" => v is JsonValue nv && nv.TryGetValue<double>(out var d) && d >= s.Min && d <= s.Max,
        "choice" => v is JsonValue cv && cv.TryGetValue<string>(out var o) && s.Options.Contains(o),
        "color" => v is JsonValue kv && kv.TryGetValue<string>(out var col) && LuaAddon.ColorText(col) is not null,
        _ => v is JsonValue tv && tv.TryGetValue<string>(out _),
    };

    private void SetAddonSetting(PluginEntry p, string key, JsonNode? value, SettingSpec spec)
    {
        var values = AddonSettingValues(p);
        if (value is null || JsonNode.DeepEquals(value, spec.Default)) values.Remove(key);
        else values[key] = value.DeepClone();
        if (values.Count == 0) _settings.PluginSettings.Remove(p.Id);
        SettingChanged();
        foreach (var h in _pluginHosts.Where(h => h.Entry == p).ToList())
            AddonCall(p, () => h.RaiseSettingChanged(key, GetAddonSetting(p, key)));
        if (_addonSettings.TryGetValue(p, out var s)) RenderAddonSettings(s);
    }

    private void SetAddonSettings(PluginEntry p, SettingsCategorySpec? spec)
    {
        if (_addonSettings.TryGetValue(p, out var old))
        {
            SettingsPages.Children.Remove(old.Page);
            _addonSettings.Remove(p);
            if (_settingsCategory == (string)old.Page.Tag!) _settingsCategory = "plugins";
        }
        if (spec is not null)
        {
            var page = new StackPanel { Tag = "addon-" + p.Id, Spacing = 6 };
            var s = new AddonSettings(p, spec, page);
            _addonSettings[p] = s;
            // addon categories go after the app's own (the plugins page is last of those)
            SettingsPages.Children.Add(page);
            RenderAddonSettings(s);
        }
        BuildSettingsCategories();
    }

    // the page in the settings panel's layout: sections, then groups of rows
    // (label with the hint as its tooltip, the control, a reset when changed)
    private void RenderAddonSettings(AddonSettings s)
    {
        var p = s.Entry;
        var page = s.Page;
        page.Children.Clear();
        page.Children.Add(new TextBlock { Classes = { "title" }, Text = s.Spec.Title, Tag = "cat-title", Margin = new Thickness(0, 8, 0, 0) });
        StackPanel? rows = null;
        void NewGroup(string? title)
        {
            if (title is not null) page.Children.Add(new TextBlock { Classes = { "section" }, Text = title });
            rows = new StackPanel { Spacing = 8 };
            page.Children.Add(new Border { Classes = { "group" }, Child = rows });
        }
        foreach (var item in s.Spec.Items)
        {
            if (item.Kind == "section") { NewGroup(item.Label); continue; }
            if (rows is null) NewGroup(null);
            var spec = item;
            var value = GetAddonSetting(p, spec.Key);
            var row = new Grid { Classes = { "setting" }, ColumnDefinitions = new ColumnDefinitions("*,Auto,58"), Tag = $"setting-{p.Id}-{spec.Key}" };
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
            label.Children.Add(new TextBlock { Classes = { "body" }, Text = spec.Label, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrWhiteSpace(spec.Hint)) ToolTip.SetTip(label, spec.Hint);
            row.Children.Add(label);
            Control control;
            switch (spec.Kind)
            {
                case "toggle":
                {
                    var cb = new CheckBox { Classes = { "toggle" }, Content = "on", IsChecked = value is JsonValue b && b.TryGetValue<bool>(out var on) && on, Margin = new Thickness(0, 0, 10, 0) };
                    cb.IsCheckedChanged += (_, _) => SetAddonSetting(p, spec.Key, JsonValue.Create(cb.IsChecked == true), spec);
                    control = cb;
                    break;
                }
                case "number":
                {
                    double d = value is JsonValue nv && nv.TryGetValue<double>(out var x) ? x : 0;
                    var box = AddonNumberBox(d, spec.Min, spec.Max, v => SetAddonSetting(p, spec.Key, JsonValue.Create(v), spec));
                    box.Margin = new Thickness(0, 0, 10, 0);
                    control = box;
                    break;
                }
                case "choice":
                {
                    var combo = new ComboBox { MinWidth = 110, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                    foreach (var o in spec.Options) combo.Items.Add(o);
                    combo.SelectedItem = value?.GetValue<string>();
                    combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string o) SetAddonSetting(p, spec.Key, JsonValue.Create(o), spec); };
                    control = combo;
                    break;
                }
                case "color":
                {
                    var c = Color.TryParse(value?.GetValue<string>() ?? "", out var col) ? col : Colors.White;
                    control = ColorButton((c.R, c.G, c.B), rgb => SetAddonSetting(p, spec.Key, JsonValue.Create(HexOf(rgb)), spec));
                    control.Margin = new Thickness(0, 0, 10, 0);
                    break;
                }
                default:
                {
                    var tb = new TextBox { Text = value?.GetValue<string>() ?? "", Classes = { "field" }, MinWidth = 140, Margin = new Thickness(0, 0, 10, 0) };
                    void Apply() { if ((tb.Text ?? "") != (GetAddonSetting(p, spec.Key)?.GetValue<string>() ?? "")) SetAddonSetting(p, spec.Key, JsonValue.Create(tb.Text ?? ""), spec); }
                    tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Apply(); e.Handled = true; } };
                    tb.LostFocus += (_, _) => Apply();
                    control = tb;
                    break;
                }
            }
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
            var reset = new Button { Classes = { "btn", "quiet" }, Content = "reset", IsVisible = !JsonNode.DeepEquals(value, spec.Default) };
            reset.Click += (_, _) => SetAddonSetting(p, spec.Key, null, spec);
            Grid.SetColumn(reset, 2);
            row.Children.Add(reset);
            rows!.Children.Add(row);
        }
        if (s.Spec.Items.All(i => i.Kind == "section"))
        {
            if (rows is null) NewGroup(null);
            rows!.Children.Add(SettingRow(new TextBlock { Classes = { "dim" }, Text = "no settings" }));
        }
        if (_settingsCategoryRows.Count > 0) ApplySettingsView();
    }

    /// reset (the category's or all): an addon's settings go back to their defaults
    private void ResetAddonSettings(Func<Control, bool> on)
    {
        foreach (var s in _addonSettings.Values.ToList())
        {
            // on asks about a control inside the page (the page is not inside itself)
            if (s.Page.Children.Count == 0 || !on(s.Page.Children[0])) continue;
            foreach (var item in s.Spec.Items.Where(i => i.Kind != "section"))
                if (_settings.PluginSettings.TryGetValue(s.Entry.Id, out var v) && v.ContainsKey(item.Key))
                    SetAddonSetting(s.Entry, item.Key, null, item);
        }
    }

    // ---------- strips under the toolbar ----------

    private sealed class AddonStrip(PluginEntry entry, string key)
    {
        public PluginEntry Entry = entry;
        public string Key = key;
        public List<UiNode> Content = new();
        public bool Shown, Dirty;
        public readonly Border Frame = new()
        {
            Classes = { "addon-panel" }, HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false,
            Padding = new Thickness(8, 6),
        };
    }

    private readonly List<AddonStrip> _addonStrips = new();

    private AddonStrip? FindAddonStrip(PluginEntry p, string key) => _addonStrips.FirstOrDefault(x => x.Entry == p && x.Key == key);

    private void SetAddonStrip(PluginEntry p, string key, List<UiNode>? content)
    {
        var strip = FindAddonStrip(p, key);
        if (content is null)
        {
            if (strip is null) return;
            _addonStrips.Remove(strip);
            AddonStrips.Children.Remove(strip.Frame);
            return;
        }
        if (strip is null)
        {
            strip = new AddonStrip(p, key) { Frame = { Tag = $"strip-{p.Id}-{key}" } };
            _addonStrips.Add(strip);
            AddonStrips.Children.Add(strip.Frame);
        }
        strip.Content = content;
        QueueAddonStrip(strip);
    }

    private void ShowAddonStrip(PluginEntry p, string key, bool shown)
    {
        if (FindAddonStrip(p, key) is not { } strip) return;
        strip.Shown = shown;
        strip.Frame.IsVisible = shown;
        QueueAddonStrip(strip);
    }

    private void QueueAddonStrip(AddonStrip strip)
    {
        if (strip.Dirty) return;
        strip.Dirty = true;
        Dispatcher.UIThread.Post(() =>
        {
            strip.Dirty = false;
            if (!_addonStrips.Contains(strip)) return;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var n in strip.Content)
            {
                var c = n.Kind == "portrait" ? AddonPortrait(strip.Entry, n) : RenderAddonNode(strip.Entry, n);
                c.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(c);
            }
            strip.Frame.Child = new ScrollViewer
            {
                Content = row,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            };
        });
    }

    // one turn in a strip: the pawn's picture, its name and a line under it.
    // the current one is highlighted, a done one greyed. a click runs
    // on_click, or finds the pawn
    private Control AddonPortrait(PluginEntry p, UiNode it)
    {
        var sp = new StackPanel { Spacing = 2, Width = 64 };
        Pawn? pawn = it.PawnId is { } id ? PanelDoc.Pawns.Values.FirstOrDefault(q => q.Id == id) : null;
        if (pawn is not null && PanelLibrary.Find(pawn.TemplateId) is { } t)
        {
            var icon = PawnIcon(t, 36, statuses: pawn.Statuses);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(icon);
        }
        sp.Children.Add(new TextBlock { Text = it.Text, Classes = { "body" }, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center });
        if (!string.IsNullOrEmpty(it.Sub)) sp.Children.Add(new TextBlock { Text = it.Sub, Classes = { "muted" }, FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center });
        var card = new Border { Child = sp, Classes = { "row" }, Padding = new Thickness(4), Background = Brushes.Transparent, Tag = "portrait" };
        if (it.Active) { card.Classes.Add("selected"); card.Classes.Add("picked"); }
        if (it.Dim) card.Opacity = 0.5;
        ToolTip.SetTip(card, !string.IsNullOrWhiteSpace(it.Tip) ? it.Tip : pawn is not null ? $"{it.Text}: click to find it on the map" : it.Text);
        if (it.OnClick is not null || pawn is not null)
        {
            card.Cursor = new Cursor(StandardCursorType.Hand);
            card.PointerPressed += (_, _) =>
            {
                if (it.OnClick is not null) AddonCall(p, it.OnClick);
                else if (pawn is not null) Canvas.CenterOn(pawn.Cell);
                FocusCanvas();
            };
        }
        return card;
    }

    // ---------- pawn marks, hotkeys, timed statuses ----------

    private readonly Dictionary<PluginEntry, Dictionary<string, string>> _addonMarks = new();

    private void SetAddonMarks(PluginEntry p, IReadOnlyDictionary<string, string> marks)
    {
        if (marks.Count == 0) _addonMarks.Remove(p); else _addonMarks[p] = marks.ToDictionary(k => k.Key, k => k.Value);
        Canvas.PawnMarks.Clear();
        foreach (var m in _addonMarks.Values)
            foreach (var (id, hex) in m)
                if (Color.TryParse(hex, out var c)) Canvas.PawnMarks[id] = c;
        Canvas.Refresh();
    }

    private readonly Dictionary<PluginEntry, Dictionary<string, PawnBadge>> _addonBadges = new();

    private void SetAddonBadges(PluginEntry p, IReadOnlyDictionary<string, PawnBadge> badges)
    {
        if (badges.Count == 0) { if (!_addonBadges.Remove(p)) return; }
        else _addonBadges[p] = badges.ToDictionary(k => k.Key, k => k.Value);
        Canvas.PawnBadges.Clear();
        foreach (var m in _addonBadges.Values)
            foreach (var (id, b) in m)
                if (Color.TryParse(b.Color, out var c)) Canvas.PawnBadges[id] = (b.Text, c);
        Canvas.Refresh();
    }

    private sealed record AddonHotkey(PluginEntry Entry, string Id, Key Key, Action OnPress);
    private readonly List<AddonHotkey> _addonHotkeys = new();

    private bool SetAddonHotkey(PluginEntry p, string id, string? key, Action? onPress)
    {
        _addonHotkeys.RemoveAll(h => h.Entry == p && h.Id == id);
        if (key is null || onPress is null) return true;
        if (!Enum.TryParse<Key>(key, true, out var k) || k == Key.None) return false;
        _addonHotkeys.Add(new AddonHotkey(p, id, k, onPress));
        return true;
    }

    /// a key over the map: an addon's hotkey (after the app's own fixed keys)
    private bool AddonHotkeyPressed(Key k)
    {
        if (_addonHotkeys.FirstOrDefault(h => h.Key == k) is not { } h) return false;
        AddonCall(h.Entry, h.OnPress);
        return true;
    }

    private readonly HashSet<PluginEntry> _timedStatusAddons = new();

    /// an addon counts status turns: the turns on statuses and their timers show
    internal bool TimedStatuses => _timedStatusAddons.Count > 0;

    private void SetAddonTimedStatuses(PluginEntry p, bool on)
    {
        bool before = TimedStatuses;
        if (on) _timedStatusAddons.Add(p); else _timedStatusAddons.Remove(p);
        if (before == TimedStatuses) return;
        Canvas.TimedStatuses = TimedStatuses;
        Canvas.Refresh();
        ReopenConfigView();
    }

    // ---------- pawn menu ----------

    private void SetAddonPawnSection(PluginEntry p, PawnSectionSpec? spec)
    {
        _addonPawnSections.RemoveAll(x => x.Entry == p);
        if (spec is not null) _addonPawnSections.Add((p, spec));
        QueueAddonPawnSections();
    }

    /// the pawn menu's place for addon sections (ShowPawnInfo, ShowPlayerPawnInfo)
    private void AddAddonPawnSections(Pawn pawn)
    {
        _addonPawnHost = new StackPanel { Spacing = 6 };
        _addonPawnFor = pawn;
        ToolPanel.AddButtonRaw(_addonPawnHost);
        QueueAddonPawnSections();
        // addons hear which pawn opened, once the menu is up (user: an open
        // inventory should switch to the pawn clicked next)
        Dispatcher.UIThread.Post(() =>
        {
            if (!PanelDoc.Pawns.Values.Contains(pawn)) return;
            var info = PawnInfoOf(pawn);
            foreach (var h in _pluginHosts.ToList())
                if (h.Entry.Instance is LuaAddon a) AddonCall(h.Entry, () => a.FirePawnOpened(info));
        });
    }

    // drawn after whatever opened the menu or changed the map is done
    private void QueueAddonPawnSections()
    {
        if (_addonPawnPosted) return;
        _addonPawnPosted = true;
        Dispatcher.UIThread.Post(() => { _addonPawnPosted = false; RenderAddonPawnSections(); });
    }

    private void RenderAddonPawnSections()
    {
        if (_addonPawnHost is not { } host || _addonPawnFor is not { } pawn) return;
        if (!ToolPanel.Target.Children.Contains(host) || !PanelDoc.Pawns.Values.Contains(pawn)) { _addonPawnHost = null; _addonPawnFor = null; return; }
        host.Children.Clear();
        var info = PawnInfoOf(pawn);
        // by the order an addon asked for (lower first), then as they started
        foreach (var (p, spec) in _addonPawnSections.Select((x, i) => (x, i)).OrderBy(t => t.x.Spec.Order).ThenBy(t => t.i).Select(t => t.x).ToList())
        {
            List<UiNode>? nodes = null;
            AddonCall(p, () => nodes = spec.Build(info));
            if (nodes is null) continue;
            var sec = Section(spec.Title);
            sec.Margin = new Thickness(0, 6, 0, 0);
            ToolTip.SetTip(sec, $"from {p.Name}");
            host.Children.Add(sec);
            RenderAddonNodes(p, nodes, host);
        }
    }

    private PawnInfo PawnInfoOf(Pawn q)
    {
        var t = PanelLibrary.Find(q.TemplateId);
        return new PawnInfo(q.Id, q.Cell.X, q.Cell.Y, q.TemplateId, t is null ? "" : PawnName(t),
            t?.Affiliation ?? "", t?.Hero == true, q.DmOnly, q.Statuses.Select(s => s.Name).ToList(),
                q.Statuses.Where(s => s.Number > 0).ToDictionary(s => s.Name, s => s.Number));
    }
}
