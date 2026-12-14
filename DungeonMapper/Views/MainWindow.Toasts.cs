using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DungeonMapper.Models;
using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// addons' toasts (dm.toast): one line each, stacked like phone notifications
// where settings > plugins says (user, Dec 14: top left by default, since top
// center has the initiative strip). the newest is nearest the edge. each has
// an ✕; one with hide_after goes by itself
public partial class MainWindow
{
    public const int MaxAddonToasts = 8;
    private ComboBox? _toastPositionBox;

    /// the stack, for tests
    public Panel AddonToastStack => AddonToasts;

    private bool ToastsAtBottom => _settings.AddonToastPosition.StartsWith("bottom", StringComparison.Ordinal);

    /// puts the stack where the setting says
    private void PlaceAddonToasts()
    {
        var pos = _settings.AddonToastPosition;
        AddonToastsHost.HorizontalAlignment = pos.EndsWith("left", StringComparison.Ordinal) ? HorizontalAlignment.Left
            : pos.EndsWith("right", StringComparison.Ordinal) ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        AddonToastsHost.VerticalAlignment = ToastsAtBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        // the newest stays nearest the edge: reverse the stack when it moves between top and bottom
        bool newestFirst = !ToastsAtBottom;
        if (AddonToasts.Tag is bool was && was != newestFirst)
        {
            var list = AddonToasts.Children.ToList();
            list.Reverse();
            AddonToasts.Children.Clear();
            foreach (var c in list) AddonToasts.Children.Add(c);
        }
        AddonToasts.Tag = newestFirst;
    }

    internal void ShowAddonToast(string text, string? color, double? hideAfter)
    {
        PlaceAddonToasts();
        Border? toast = null;
        void Close() { if (toast is not null) AddonToasts.Children.Remove(toast); }
        var accent = color is not null && Color.TryParse(color, out var c) ? c : Color.FromRgb(80, 220, 255);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        grid.Children.Add(new TextBlock
        {
            Text = text, Classes = { "body" }, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center, Tag = "toast-text",
        });
        var x = Btn("✕");
        x.Classes.Add("quiet");
        x.Padding = new Thickness(6, 0);
        x.MinHeight = 0;
        x.Tag = "toast-close";
        ToolTip.SetTip(x, "close");
        x.Click += (_, _) => { Close(); FocusCanvas(); };
        Grid.SetColumn(x, 1);
        grid.Children.Add(x);
        toast = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(235, 22, 22, 30)),
            BorderBrush = new SolidColorBrush(accent), BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 3, 4, 3), Child = grid, Tag = "addon-toast",
        };
        if (ToastsAtBottom)
        {
            AddonToasts.Children.Add(toast);
            while (AddonToasts.Children.Count > MaxAddonToasts) AddonToasts.Children.RemoveAt(0);
        }
        else
        {
            AddonToasts.Children.Insert(0, toast);
            while (AddonToasts.Children.Count > MaxAddonToasts) AddonToasts.Children.RemoveAt(AddonToasts.Children.Count - 1);
        }
        if (hideAfter is { } s) DispatcherTimer.RunOnce(Close, TimeSpan.FromSeconds(s));
    }

    /// the settings > plugins row: where the toasts go
    private Grid BuildToastPositionRow()
    {
        _toastPositionBox = new ComboBox
        {
            ItemsSource = AppSettings.ToastPositions, SelectedItem = _settings.AddonToastPosition,
            MinWidth = 140, VerticalAlignment = VerticalAlignment.Center, Tag = "addon-toast-position",
        };
        _toastPositionBox.SelectionChanged += (_, _) =>
        {
            if (_toastPositionBox.SelectedItem is not string pos || pos == _settings.AddonToastPosition) return;
            _settings.AddonToastPosition = pos;
            PlaceAddonToasts();
            try { _settings.Save(); } catch { /* kept for this run */ }
        };
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Children = { new TextBlock { Classes = { "body" }, Text = "toast position" } } };
        ToolTip.SetTip(label, "where addons' notices stack over the map (a level up, a status wearing off). each stays until its ✕ unless the addon's own setting hides it");
        var row = new Grid { Classes = { "setting" }, ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { label } };
        Grid.SetColumn(_toastPositionBox, 1);
        row.Children.Add(_toastPositionBox);
        return row;
    }

    /// reset (settings) and import put the box back in step
    private void RefreshToastPosition()
    {
        if (_toastPositionBox is not null) _toastPositionBox.SelectedItem = _settings.AddonToastPosition;
        PlaceAddonToasts();
    }
}
