using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DungeonMapper.Models;
using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// the combat tracker: a small panel floating over the map while the open map
// is in combat (Agent.md "Combat Tracker Design"). one row per pawn on the
// map, grouped by affiliation: the pawn, its statuses as colored dots with
// turns left, and a box ticked once it has gone this round. pass turn unticks
// them all. a tick is Pawn.HasGone: saved with the map, one undo step each,
// so undoing pass turn brings the ticks back. drag the title to move it, the
// arrow folds it, a row click finds the pawn. pass turn and end combat
// buttons sit under the list too (and fold with it). DM only.
public partial class MainWindow
{
    private bool _trackerFolded;
    private Point? _trackerDragFrom;
    private Thickness _trackerDragMargin;

    /// a new round (pass turn), or combat starting or ending: nobody has gone.
    /// part of that action's undo step
    private static void ClearGone(MapDocument doc)
    {
        foreach (var p in doc.Pawns.Values) p.HasGone = false;
    }

    private void RefreshCombatTracker()
    {
        bool show = !Joined && TurnTracker.InCombat(_doc);
        CombatTracker.IsVisible = show;
        if (!show) return;
        var pawns = _doc.Pawns.Values.ToList();

        var dock = new DockPanel();
        // title: turn, how many have gone, fold
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeAll), Margin = new Thickness(10, 6, 4, 6) };
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(Tx($"turn {_doc.CombatTurn}", "body", "strong"));
        title.Children.Add(Tx($"{pawns.Count(p => p.HasGone)} of {pawns.Count} gone", "muted"));
        head.Children.Add(title);
        var fold = Btn(_trackerFolded ? "▸" : "▾");
        fold.Classes.Add("quiet");
        fold.Padding = new Thickness(6, 0);
        ToolTip.SetTip(fold, _trackerFolded ? "show the pawns" : "fold to the title");
        fold.Click += (_, _) => { _trackerFolded = !_trackerFolded; RefreshCombatTracker(); FocusCanvas(); };
        Grid.SetColumn(fold, 1);
        head.Children.Add(fold);
        head.PointerPressed += TrackerDragStart;
        head.PointerMoved += TrackerDragMove;
        head.PointerReleased += (_, e) => { _trackerDragFrom = null; e.Pointer.Capture(null); };
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);

        if (!_trackerFolded)
        {
            var list = new StackPanel { Spacing = 1, Margin = new Thickness(6, 0, 6, 6) };
            if (pawns.Count == 0) list.Children.Add(new TextBlock { Text = "no pawns on this map", Classes = { "muted" }, Margin = new Thickness(4) });
            var known = new HashSet<string>(ActivePresets.AffiliationColors.Select(a => a.Name));
            string AffOf(Pawn p) => ActiveLibrary.Find(p.TemplateId) is { } t ? PawnTemplate.NormalizeAffiliation(t.Affiliation) : "";
            string NameOf(Pawn p) => ActiveLibrary.Find(p.TemplateId) is { } t ? PawnName(t) : "pawn";
            void Group(string name, Control? dot, List<Pawn> members)
            {
                if (members.Count == 0) return;
                var gh = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(4, 6, 0, 2) };
                if (dot is not null) gh.Children.Add(dot);
                gh.Children.Add(Tx($"{name} · {members.Count(p => p.HasGone)}/{members.Count}", "colhead"));
                list.Children.Add(gh);
                foreach (var p in members.OrderBy(NameOf, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Cell.Y).ThenBy(p => p.Cell.X))
                    list.Children.Add(TrackerRow(p, NameOf(p)));
            }
            foreach (var ac in ActivePresets.AffiliationColors)
                Group(ac.Name, AffDot(ac, 10), pawns.Where(p => AffOf(p) == ac.Name).ToList());
            Group("no affiliation", null, pawns.Where(p => !known.Contains(AffOf(p))).ToList());
            // the same as the status bar's buttons; they fold away with the list
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(10, 0, 10, 8), HorizontalAlignment = HorizontalAlignment.Right };
            var pass = Btn("pass turn", primary: true);
            pass.Click += (_, _) => { PassTurn(); FocusCanvas(); };
            var end = Btn("end combat");
            end.Click += (_, _) => { EndCombat(); FocusCanvas(); };
            bar.Children.Add(pass);
            bar.Children.Add(end);
            DockPanel.SetDock(bar, Dock.Bottom);
            dock.Children.Add(bar);
            dock.Children.Add(new ScrollViewer
            {
                Content = list,
                MaxHeight = Math.Max(160, Bounds.Height * 0.6),
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            });
        }
        CombatTracker.Child = dock;
    }

    // one pawn: icon, name, status dots with turns left, the gone box. a
    // click on the row (not the box) finds the pawn on the map
    private Control TrackerRow(Pawn p, string name)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 6 };
        var t = ActiveLibrary.Find(p.TemplateId);
        if (t is not null) g.Children.Add(PawnIcon(t, 20, statuses: p.Statuses));
        var mid = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        mid.Children.Add(new TextBlock { Text = name, Classes = { "body" }, Margin = new Thickness(0, 0, 8, 0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        foreach (var s in p.Statuses)
        {
            var ps = ActivePresets.FindPawnStatus(s.Name);
            var chip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            chip.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = Rgb((ps.R, ps.G, ps.B)), VerticalAlignment = VerticalAlignment.Center });
            if (s.Turns > 0) chip.Children.Add(new TextBlock { Text = s.Turns.ToString(), Classes = { "small" }, VerticalAlignment = VerticalAlignment.Center });
            ToolTip.SetTip(chip, s.Turns > 0 ? $"{s.Name}, {s.Turns} turn{(s.Turns == 1 ? "" : "s")} left" : $"{s.Name}, permanent");
            mid.Children.Add(chip);
        }
        Grid.SetColumn(mid, 1);
        g.Children.Add(mid);
        var box = new CheckBox { IsChecked = p.HasGone, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0, Padding = new Thickness(0) };
        ToolTip.SetTip(box, "has gone this round");
        box.IsCheckedChanged += (_, _) =>
        {
            bool on = box.IsChecked == true;
            if (on == p.HasGone) return;
            p.HasGone = on;
            CommitStep(on ? $"{name} has gone" : $"{name} has not gone");
            Canvas.Refresh();
            RefreshMaps();
            RefreshCombatTracker();
            FocusCanvas();
        };
        Grid.SetColumn(box, 2);
        g.Children.Add(box);
        var row = new Border { Child = g, Classes = { "row", "compact" }, Padding = new Thickness(4, 2), Cursor = new Cursor(StandardCursorType.Hand) };
        if (p.HasGone) row.Opacity = 0.55;
        ToolTip.SetTip(row, "click to find it on the map");
        row.PointerPressed += (_, e) =>
        {
            if (e.Source is Visual v && IsInside(v, box)) return;
            Canvas.CenterOn(p.Cell);
            FocusCanvas();
        };
        return row;
    }

    private static bool IsInside(Visual v, Visual target)
    {
        for (Visual? x = v; x is not null; x = Avalonia.VisualTree.VisualExtensions.GetVisualParent(x))
            if (ReferenceEquals(x, target)) return true;
        return false;
    }

    private void TrackerDragStart(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual v && v is not Grid && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Button>(v, true) is not null) return;
        _trackerDragFrom = e.GetPosition(this);
        _trackerDragMargin = CombatTracker.Margin;
        e.Pointer.Capture((IInputElement?)sender);
    }

    // the panel follows the title, kept inside the map area
    private void TrackerDragMove(object? sender, PointerEventArgs e)
    {
        if (_trackerDragFrom is not { } from) return;
        var now = e.GetPosition(this);
        var area = Canvas.Bounds;
        double x = Math.Clamp(_trackerDragMargin.Left + now.X - from.X, 0, Math.Max(0, area.Width - CombatTracker.Bounds.Width));
        double y = Math.Clamp(_trackerDragMargin.Top + now.Y - from.Y, 0, Math.Max(0, area.Height - 40));
        CombatTracker.Margin = new Thickness(x, y, 0, 0);
    }
}
