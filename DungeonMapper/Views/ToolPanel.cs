using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// right docked floating panel that hosts the per-tool options and the config
// views for a selected door, stair, label or pawn. fields apply live on change.
public sealed class ToolPanel : Border
{
    // side panel titles are 14, a step below the modal titles
    private readonly TextBlock _title = new() { Classes = { "title" }, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _band = new() { CornerRadius = new CornerRadius(4) };
    private readonly Button _back = new()
    {
        Classes = { "btn", "quiet" }, Padding = new Thickness(4, 0), FontSize = 11, IsVisible = false,
        HorizontalAlignment = HorizontalAlignment.Left,
    };
    // the item views' tint (the accent, dimmed)
    private static readonly IBrush ItemBand = new SolidColorBrush(Color.FromRgb(0x2b, 0x37, 0x58));

    /// where an item's back link goes: the tool's name and how to get there
    public Func<(string label, Action go)>? BackLink { get; set; }

    // right of the title: the open item's hidden / visible badge
    private readonly ContentControl _badge = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _content = new() { Spacing = 6 };
    private readonly ScrollViewer _scroll;
    // where the Add* builders append
    public Panel Target => _content;

    public ToolPanel()
    {
        Padding = new Thickness(10);
        Width = 220;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(0, 48, 8, 0); // sits below the toolbar, over the canvas
        // content scrolls so long panels (pawn grid, an addon's character
        // sheet) fit: the panel's height is capped to the map area it sits
        // in (FitParent), the title stays and the content gets the rest
        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _content,
        };
        var root = new DockPanel();
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        head.Children.Add(_title);
        Grid.SetColumn(_badge, 1);
        head.Children.Add(_badge);
        // an item's view: a tinted band with the way back to the tool's view
        // over the title, so it never looks like the tool's own settings
        _back.Click += (_, _) => BackLink?.Invoke().go();
        var band = new StackPanel { Spacing = 2 };
        band.Children.Add(_back);
        band.Children.Add(head);
        _band.Child = band;
        _band.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(_band, Dock.Top);
        root.Children.Add(_band);
        root.Children.Add(_scroll);
        Child = root;
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Parent is Control area)
        {
            FitParent(area);
            area.SizeChanged += (_, _) => FitParent(area);
        }
    }

    /// the panel never runs past the bottom of the map area (8 px kept)
    private void FitParent(Control area) =>
        MaxHeight = Math.Max(160, area.Bounds.Height - Margin.Top - 8);

    /// true while the panel shows one placed item (a door, a pawn...) rather
    /// than its tool's own view
    public bool ItemView { get; private set; }

    /// starts a placed item's view (ClearItem) or a tool's view (Clear)
    public void ClearItem(string title)
    {
        Clear(title);
        ItemView = true;
        _band.Background = ItemBand;
        _band.Padding = new Thickness(6, 4, 6, 6);
        if (BackLink?.Invoke() is var (label, _))
        {
            _back.Content = "← " + label;
            _back.IsVisible = true;
        }
    }

    public string Title => _title.Text ?? "";

    /// the back link's text, null when the view has none (tests)
    public string? BackText => _back.IsVisible ? _back.Content as string : null;

    /// the panel changed views (the map's item highlight goes)
    public event Action? Cleared;

    public void Clear(string title)
    {
        Cleared?.Invoke();
        ItemView = false;
        _band.Background = null;
        _band.Padding = new Thickness(0);
        _back.IsVisible = false;
        _title.Text = title;
        Target.Children.Clear();
        DeleteAction = null;
        _badge.Content = null;
        BadgeClick = null;
    }

    /// clicking the badge (null when the view has none)
    public Action? BadgeClick { get; private set; }
    /// the badge's text, null when there is none
    public string? BadgeText => (_badge.Content as Border)?.Child is TextBlock t ? t.Text : null;

    /// the item's hidden / visible badge by the title (user): pink "hidden"
    /// for DM only, grey "visible"; a click flips it
    public void SetBadge(bool hidden, Action onClick)
    {
        BadgeClick = onClick;
        var pill = new Border
        {
            Background = hidden ? new SolidColorBrush(Color.FromRgb(236, 90, 220)) : new SolidColorBrush(Color.FromRgb(0x3a, 0x3a, 0x46)) /* Ui.Bg.Button */,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 1, 8, 2),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            Child = new TextBlock { Text = hidden ? "hidden" : "visible", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = hidden ? Brushes.Black : Brushes.White },
        };
        ToolTip.SetTip(pill, hidden ? "hidden from players (DM only), even on revealed floor. click to show it to them"
                                    : "players see it when it is on revealed floor. click to hide it from them");
        pill.PointerPressed += (_, e) => { e.Handled = true; onClick(); };
        _badge.Content = pill;
    }

    /// the open item view's delete (the delete key runs it), null when the
    /// panel shows no deletable item
    public Action? DeleteAction { get; set; }

    public void AddHint(string text)
    {
        Target.Children.Add(new TextBlock { Text = text, Classes = { "body" }, TextWrapping = TextWrapping.Wrap });
    }

    // a toggle, with an optional muted line under it explaining what it does
    public CheckBox AddCheck(string label, bool initial, Action<bool> onChange, string? hint = null)
    {
        var cb = ToggleRow(label, initial, onChange);
        if (hint is null) { Target.Children.Add(cb); return cb; }
        var sp = new StackPanel { Spacing = 0 };
        sp.Children.Add(cb);
        sp.Children.Add(new TextBlock { Text = hint, Classes = { "hint" }, Margin = new Thickness(28, 0, 0, 2) });
        Target.Children.Add(sp);
        return cb;
    }

    // a list of named rows under a label (the pawn view's statuses), one line
    // each (user, Dec 16): an optional dot and the name; a numbered status's
    // number as a small − n + stepper (values, onValue); with a number (the
    // turns left, -1 = until removed, onNumber) a duration button, "∞" or
    // "6 turns", whose pop-up picks until removed or for N turns (the same
    // choice as the status styles editor); an x that removes the row.
    // empty shows emptyText
    public StackPanel AddRemovableList(string label, IEnumerable<(string name, Control? dot, int? number)> items, Action<string> onRemove,
        Func<int, string?>? checkNumber = null, Action<string, int>? onNumber = null, string? numberTip = null, string emptyText = "none",
        IReadOnlyDictionary<string, int>? values = null, Action<string, int>? onValue = null, int maxValue = 99)
    {
        Target.Children.Add(FieldLabel(label));
        var list = new StackPanel { Spacing = 2 };
        foreach (var (name, dot, number) in items)
        {
            var n = name;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 4 };
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            if (dot is not null) { dot.VerticalAlignment = VerticalAlignment.Center; content.Children.Add(dot); }
            content.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(content);
            if (values is not null && onValue is not null && values.TryGetValue(name, out int value))
                AddAt(row, NumberStepper(n, value, maxValue, onValue), 1);
            if (number is int start && onNumber is not null)
                AddAt(row, DurationButton(n, start, checkNumber, onNumber, numberTip), 2);
            var remove = new Button { Content = "✕", Classes = { "btn", "quiet" }, Tag = "remove:" + name, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 2) };
            ToolTip.SetTip(remove, $"remove {name}");
            remove.Click += (_, _) => { ButtonHook?.Invoke(); onRemove(n); };
            AddAt(row, remove, 3);
            list.Children.Add(row);
        }
        if (list.Children.Count == 0) list.Children.Add(new TextBlock { Text = emptyText, Classes = { "hint" } });
        Target.Children.Add(list);
        return list;
    }

    /// after a duration pop-up closed with a change (the pawn view rebuilds then,
    /// not while it is open: a rebuild would close it mid-edit)
    public Action? AfterDurationPopup { get; set; }

    private static void AddAt(Grid g, Control c, int column) { Grid.SetColumn(c, column); g.Children.Add(c); }

    // − 2 +: one click a step, 1 to the most
    private Control NumberStepper(string name, int value, int max, Action<string, int> onValue)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var shown = new TextBlock { Text = value.ToString(), MinWidth = 18, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Classes = { "body" }, Tag = "value:" + name };
        ToolTip.SetTip(shown, $"{name}'s number");
        Button Step(string text, int by, string tag)
        {
            var b = new Button { Content = text, Classes = { "btn", "quiet" }, Padding = new Thickness(5, 0), MinWidth = 0, VerticalAlignment = VerticalAlignment.Center, Tag = tag + name };
            ToolTip.SetTip(b, by < 0 ? $"{name} down one" : $"{name} up one");
            b.Click += (_, _) =>
            {
                ButtonHook?.Invoke();
                int v = Math.Clamp(value + by, 1, max);
                if (v == value) return;
                value = v;
                shown.Text = v.ToString();
                onValue(name, v);
            };
            return b;
        }
        sp.Children.Add(Step("−", -1, "dec:"));
        sp.Children.Add(shown);
        sp.Children.Add(Step("+", 1, "inc:"));
        return sp;
    }

    // "∞" or "6 turns"; its pop-up: until removed, or for [n] turns
    private Control DurationButton(string name, int start, Func<int, string?>? checkNumber, Action<string, int> onNumber, string? tip)
    {
        int last = start;
        bool changed = false;
        int count = start < 0 ? 3 : start; // what a permanent one gets when it is timed again
        string Label(int v) => v < 0 ? "∞" : v == 1 ? "1 turn" : $"{v} turns";
        var btn = new Button { Content = Label(start), Classes = { "btn" }, Padding = new Thickness(6, 1), MinWidth = 0, VerticalAlignment = VerticalAlignment.Center, Tag = "turns:" + name };
        ToolTip.SetTip(btn, (tip ?? "turns left") + ": click to change");
        var forever = new RadioButton { Content = "until removed", GroupName = "dur-" + name, IsChecked = start < 0, Tag = "permanent:" + name };
        var timed = new RadioButton { Content = "for", GroupName = "dur-" + name, IsChecked = start >= 0, VerticalAlignment = VerticalAlignment.Center, Tag = "timed:" + name };
        var box = new TextBox { Text = count.ToString(), Classes = { "field", "number" }, Tag = name, Width = 56, IsEnabled = start >= 0, VerticalAlignment = VerticalAlignment.Center };
        if (tip is not null) ToolTip.SetTip(box, tip);
        var refusal = RefusalLine();
        void Set(int v)
        {
            if (v == last) return;
            last = v;
            changed = true;
            if (v >= 0) count = v;
            btn.Content = Label(v);
            onNumber(name, v);
        }
        forever.IsCheckedChanged += (_, _) => { if (forever.IsChecked == true) { box.IsEnabled = false; SetRefusal(refusal, null); Set(-1); } };
        timed.IsCheckedChanged += (_, _) =>
        {
            if (timed.IsChecked != true) return;
            box.IsEnabled = true;
            Set(int.TryParse(box.Text, out int typed) && checkNumber?.Invoke(typed) is null ? typed : count);
        };
        void Apply()
        {
            if (timed.IsChecked != true) return;
            string? why = int.TryParse(box.Text, out int v) ? checkNumber?.Invoke(v) : "a whole number";
            SetRefusal(refusal, why);
            if (why is null) Set(v);
        }
        box.TextChanged += (_, _) => SetRefusal(refusal, int.TryParse(box.Text, out int v) ? checkNumber?.Invoke(v) : "a whole number");
        box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { Apply(); e.Handled = true; } };
        box.LostFocus += (_, _) => Apply();
        var timedRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        timedRow.Children.Add(timed);
        timedRow.Children.Add(box);
        timedRow.Children.Add(new TextBlock { Text = "turns", VerticalAlignment = VerticalAlignment.Center });
        var pop = new StackPanel { Spacing = 4, Tag = "duration-pop:" + name };
        pop.Children.Add(forever);
        pop.Children.Add(timedRow);
        pop.Children.Add(refusal);
        btn.Flyout = new Flyout { Content = pop, Placement = PlacementMode.BottomEdgeAlignedRight };
        btn.Flyout.Closed += (_, _) =>
        {
            Apply();
            if (!changed) return;
            changed = false;
            AfterDurationPopup?.Invoke();
        };
        // the pop-up's pieces, for tests (a flyout's content is not in the visual tree until shown)
        btn.Resources["duration-pop"] = pop;
        return btn;
    }

    // a read only facts box (counts). returns the text so the caller can update it in place
    public TextBlock AddInfo(string text)
    {
        var tb = new TextBlock { Text = text, Classes = { "body" }, TextWrapping = TextWrapping.Wrap };
        Target.Children.Add(new Border { Classes = { "infobox" }, Child = tb, Margin = new Thickness(0, 4, 0, 0) });
        return tb;
    }

    // onChange fires on every keystroke for a live preview. onDone fires when
    // the edit ends: focus leaves the box or the box is removed from the panel.
    public TextBox AddText(string label, string initial, Action<string> onChange, bool multiline = false, Action? onDone = null)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(FieldLabel(label));
        var tb = new TextBox { Text = initial, AcceptsReturn = multiline, Classes = { "field" } };
        tb.TextChanged += (_, _) => onChange(tb.Text ?? "");
        if (onDone is not null)
        {
            tb.LostFocus += (_, _) => onDone();
            tb.DetachedFromVisualTree += (_, _) => onDone();
        }
        panel.Children.Add(tb);
        Target.Children.Add(panel);
        return tb;
    }

    // onChange fires on every parsed keystroke for a live preview. onDone fires
    // when the edit ends: enter, focus leaving the box, or the box being removed.
    public TextBox AddNumber(string label, int initial, Action<int> onChange, Action? onDone = null)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(FieldLabel(label));
        var tb = new TextBox { Text = initial.ToString(), Classes = { "field", "number" }, HorizontalAlignment = HorizontalAlignment.Left };
        tb.TextChanged += (_, _) =>
        {
            if (int.TryParse(tb.Text, out int v)) onChange(v);
        };
        if (onDone is not null)
        {
            tb.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { onDone(); e.Handled = true; } };
            tb.LostFocus += (_, _) => onDone();
            tb.DetachedFromVisualTree += (_, _) => onDone();
        }
        panel.Children.Add(tb);
        Target.Children.Add(panel);
        return tb;
    }

    // a row of chips where exactly one is active, clicking one makes it active.
    // label puts a field label above the row, dot gives a chip a leading marker.
    public void AddChips(string[] options, string current, Action<string> onChange, string? label = null, Func<string, Control?>? dot = null)
    {
        if (label is not null) Target.Children.Add(FieldLabel(label));
        var row = new WrapPanel();
        void Build(string active)
        {
            row.Children.Clear();
            foreach (var o in options)
            {
                var opt = o;
                row.Children.Add(Chip(opt, opt == active, dot?.Invoke(opt), () =>
                {
                    ButtonHook?.Invoke();
                    Build(opt);
                    onChange(opt);
                }));
            }
        }
        Build(current);
        Target.Children.Add(row);
    }

    // a labelled slider snapping to step. onChange fires live while dragging.
    // readout: the label ends with the value as it gives it ("30 ft"), kept up to date
    public Slider AddSlider(string label, double min, double max, double step, double initial, Action<double> onChange,
        Func<double, string>? readout = null)
    {
        var head = FieldLabel(readout is null ? label : $"{label}: {readout(initial)}");
        Target.Children.Add(head);
        var sl = new Slider
        {
            Minimum = min, Maximum = max, SmallChange = step, LargeChange = step,
            TickFrequency = step, IsSnapToTickEnabled = true, Value = initial,
        };
        sl.ValueChanged += (_, e) =>
        {
            if (readout is not null && head is TextBlock tb) tb.Text = $"{label}: {readout(e.NewValue)}";
            onChange(e.NewValue);
        };
        Target.Children.Add(sl);
        return sl;
    }

    public void AddButton(string label, Action onClick)
    {
        var b = Btn(label);
        b.Click += (_, _) =>
        {
            // a panel button click counts as a cancel of an armed move (restores
            // hotkeys); the hook fires before the button's own action.
            ButtonHook?.Invoke();
            onClick();
        };
        Target.Children.Add(b);
    }

    /// Fires on every panel button click. MainWindow wires this to cancel an
    /// armed move (a button click counts as a cancel, restoring hotkeys).
    public Action? ButtonHook { get; set; }

    // Append a pre-built control (e.g. a button with its own flyout).
    public void AddButtonRaw(Control c) => Target.Children.Add(c);

    // Insert a control right after an existing one (used to show inner/outer color
    // fields in place when "custom colors" is checked, without rebuilding the panel).
    public void InsertAfter(Control after, Control item)
    {
        int i = Target.Children.IndexOf(after);
        Target.Children.Insert(i >= 0 ? i + 1 : Target.Children.Count, item);
    }

    public void RemoveControl(Control c) => Target.Children.Remove(c);
}
