using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Layout;
using DungeonMapper.Controls;
using DungeonMapper.Models;

namespace DungeonMapper.Views;

// which tools a picture map shows (user, Dec 8): every tool exists on both
// kinds of map; the "picture map" settings page leaves some out of the
// toolbar while a picture map is open. their hotkeys do nothing there
public partial class MainWindow
{
    /// the tool is left out on the open map (a picture map, and switched off in the settings)
    private bool ToolHidden(ToolMode m) =>
        m != ToolMode.Select && Canvas.Document.Backdrop is not null && _settings.PictureMapHiddenTools.Contains(m.ToString());

    /// shows or hides the tool buttons for the open map; a hidden tool in use
    /// goes back to select
    private void RefreshToolVisibility()
    {
        foreach (var m in Enum.GetValues<ToolMode>()) ToolButton(m).IsVisible = !ToolHidden(m);
        if (ToolHidden(Canvas.Mode)) SetTool(ToolMode.Select);
    }

    private bool _pictureToolSyncing;

    // one switch per tool, in toolbar order. Select always shows
    private void BuildPictureToolRows()
    {
        PictureToolRows.Children.Clear();
        foreach (var m in Enum.GetValues<ToolMode>().Where(m => m != ToolMode.Select))
        {
            string name = m.ToString();
            var g = new Grid { Classes = { "setting" }, ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Background = Avalonia.Media.Brushes.Transparent };
            left.Children.Add(new TextBlock { Text = HotkeyName(name), Classes = { "body" } });
            ToolTip.SetTip(left, $"show the {HotkeyName(name)} tool in the toolbar while a picture map is open. drawn maps always show every tool.");
            g.Children.Add(left);
            var check = new CheckBox { Classes = { "toggle" }, Content = "show", Tag = name, VerticalAlignment = VerticalAlignment.Center };
            check.IsCheckedChanged += (_, _) =>
            {
                if (_pictureToolSyncing) return;
                var hidden = _settings.PictureMapHiddenTools;
                hidden.Remove(name);
                if (check.IsChecked != true) hidden.Add(name);
                SettingChanged();
                RefreshToolVisibility();
            };
            Grid.SetColumn(check, 1);
            g.Children.Add(check);
            PictureToolRows.Children.Add(g);
        }
        RefreshPictureToolRows();
    }

    private void RefreshPictureToolRows()
    {
        _pictureToolSyncing = true;
        foreach (var c in Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(PictureToolRows).OfType<CheckBox>())
            c.IsChecked = !_settings.PictureMapHiddenTools.Contains(c.Tag as string ?? "");
        _pictureToolSyncing = false;
    }
}
