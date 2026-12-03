using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using DungeonMapper.Models;

using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// open all / close all in a selected area's menu (user, Dec 3): when the doors
// they would change are of more than one door type, a box like the delete
// one asks which types: one row per type with how many doors, all ticked to
// start, all / none chips. one type changes them straight away.
public partial class MainWindow
{
    /// opens (closed ones) or closes (open ones) the given doors: one undo step
    private void ApplyDoorStates(bool open, IEnumerable<IDoorConfig> doors)
    {
        int n = 0;
        foreach (var d in doors)
        {
            if (open && d.State == DoorState.Closed) { d.State = DoorState.Open; n++; }
            else if (!open && d.State == DoorState.Open) { d.State = DoorState.Closed; n++; }
        }
        if (n > 0) MenuCommit($"{(open ? "opened" : "closed")} {Plural(n, "door")}");
    }

    private void ShowDoorRegion(bool open, List<IDoorConfig> doors)
    {
        string verb = open ? "open" : "close";
        var byType = doors.GroupBy(d => d.Type).OrderBy(g => ActivePresets.DoorTypes.FindIndex(t => t.Name == g.Key) is var i && i < 0 ? int.MaxValue : i)
            .ThenBy(g => g.Key).ToList();

        var dock = new DockPanel { Margin = new(16, 12, 16, 16) };
        var foot = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 12, 0, 0) };
        var confirm = Btn(verb, primary: true);
        var cancel = Btn("cancel");
        foot.Children.Add(confirm);
        foot.Children.Add(cancel);
        DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(foot);

        var summary = new TextBlock { Classes = { "body" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var info = new Border { Classes = { "infobox" }, Margin = new(0, 10, 0, 0), Child = summary };
        DockPanel.SetDock(info, Dock.Bottom);
        dock.Children.Add(info);

        var list = new StackPanel { Spacing = 2, Margin = new(0, 0, 14, 0) };
        dock.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        list.Children.Add(new TextBlock
        {
            Text = open ? "tick which door types to open. locked doors stay locked." : "tick which door types to close.",
            Classes = { "hint" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new(0, 0, 0, 4),
        });
        var chips = new WrapPanel { Margin = new(0, 0, 0, 4) };
        list.Children.Add(chips);

        var rows = new List<(CheckBox box, List<IDoorConfig> doors)>();
        List<IDoorConfig> Picked() => rows.Where(r => r.box.IsChecked == true).SelectMany(r => r.doors).ToList();
        void Update()
        {
            chips.Children.Clear();
            chips.Children.Add(Chip("all", rows.All(r => r.box.IsChecked == true), null, () => SetAll(true)));
            chips.Children.Add(Chip("none", rows.All(r => r.box.IsChecked != true), null, () => SetAll(false)));
            int n = Picked().Count;
            summary.Text = n == 0 ? "nothing ticked." : $"{(open ? "opens" : "closes")} {Plural(n, "door")}.";
            confirm.IsEnabled = n > 0;
        }
        void SetAll(bool on)
        {
            foreach (var (box, _) in rows) box.IsChecked = on;
            Update();
        }
        foreach (var g in byType)
        {
            var t = ActivePresets.FindDoorType(g.Key);
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            label.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = Rgb((t.R, t.G, t.B)), VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new TextBlock { Text = g.Key, VerticalAlignment = VerticalAlignment.Center });
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var cb = new CheckBox { Content = label, IsChecked = true, Tag = g.Key };
            cb.IsCheckedChanged += (_, _) => Update();
            row.Children.Add(cb);
            var c = Tx($"×{g.Count()}", "count");
            c.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(c, 1);
            row.Children.Add(c);
            list.Children.Add(row);
            rows.Add((cb, g.ToList()));
        }
        Update();

        confirm.Click += (_, _) =>
        {
            var picked = Picked();
            CloseModals();
            ApplyDoorStates(open, picked);
            FocusCanvas();
        };
        cancel.Click += (_, _) => { CloseModals(); FocusCanvas(); };

        // the delete box's size (MainWindow.DeleteRegion.cs), so the rows fit without scrolling
        ShowModal(420, 600, open ? "Open doors" : "Close doors", "in the selected area", dock);
        _modalKind = "door-region";
        // enter confirms
        Avalonia.Threading.Dispatcher.UIThread.Post(() => confirm.Focus());
    }
}
