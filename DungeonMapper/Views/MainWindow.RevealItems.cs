using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using DungeonMapper.Models;

using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// the item picker (reveal overhaul step 1, user Dec 17): which items of an
// area to reveal to players or hide from them. a box like the door one: the
// items grouped by type (pawns, objects, doors, labels, images), a checkbox
// per type (all of its items) and per item, everything ticked to start,
// select all / select none. a type folds away with the arrow beside it (user:
// a hundred doors). only items whose flag would change are listed.
// used by the select tool's area menu; the reveal tool will open it too
// (step 2)
public partial class MainWindow
{
    private static readonly (string title, Func<object, bool> isKind)[] RevealItemKinds =
    [
        ("pawns", i => i is Pawn),
        ("objects", i => i is MapObject),
        ("doors", i => i is IDoorConfig),
        ("labels", i => i is MapLabel),
        ("images", i => i is MapImage),
    ];

    /// the items of the list whose flag reveal (or hide) would change
    private static List<object> ItemsToChange(IEnumerable<object> items, bool reveal)
        => items.Where(i => MapDocument.IsDmOnly(i) == reveal).ToList();

    /// what a row calls an item: a pawn's name, an object's name, a door's
    /// type and state, a label's first line, an image's file
    private string RevealItemName(object item) => item switch
    {
        Pawn p => ActiveLibrary.Find(p.TemplateId)?.Name is { Length: > 0 } n ? n : "pawn",
        MapObject o => o.DisplayName(ActiveObjects) is { Length: > 0 } n ? n : "object",
        IDoorConfig d => $"{d.Type}, {d.State.ToString().ToLowerInvariant()}",
        MapLabel l => (l.Text ?? "").Split('\n').FirstOrDefault(s => s.Trim().Length > 0)?.Trim() is { Length: > 0 } t ? t : "label",
        MapImage im => System.IO.Path.GetFileName(im.Path) is { Length: > 0 } f ? f : "image",
        _ => "item",
    };

    /// where an item is, "x,y" (its top left cell; a door's cell or point)
    private string RevealItemPlace(object item)
    {
        static string At(double x, double y) => $"{Math.Floor(x)},{Math.Floor(y)}";
        switch (item)
        {
            case Pawn p: return At(p.Cell.X, p.Cell.Y);
            case MapObject o: return At(o.X, o.Y);
            case MapLabel l: return At(l.Cell.X, l.Cell.Y);
            case MapImage im: return At(im.X, im.Y);
            case Door d:
                foreach (var (e, dd) in _doc.Doors) if (ReferenceEquals(dd, d)) return At(e.Cell.X, e.Cell.Y);
                break;
            case VertexDoor vd:
                foreach (var (k, dd) in _doc.VertexDoors) if (ReferenceEquals(dd, vd)) return At(k.X, k.Y);
                break;
            case AngledDoor ad:
                foreach (var (w, doors) in _doc.AngledDoors)
                    if (doors.Contains(ad)) { var (x, y) = MapDocument.AngledDoorPoint(w, ad); return At(x, y); }
                break;
        }
        return "";
    }

    /// reveals (or hides) the given items: one undo step
    private void ApplyRevealItems(bool reveal, IEnumerable<object> items)
    {
        int n = 0;
        foreach (var i in items)
            if (MapDocument.IsDmOnly(i) == reveal) { MapDocument.SetDmOnly(i, !reveal); n++; }
        if (n > 0) MenuCommit(reveal ? $"{Plural(n, "item")} revealed to players" : $"{Plural(n, "item")} hidden from players");
    }

    // what closing the picker without its button does (the reveal tool: the
    // area change alone is committed). run once by CloseModals
    private Action? _revealItemsCancel;

    /// the picker for the items of an area. items: everything in the area
    /// (those already as asked are left out). where: the box's subtitle.
    /// onApply gets the ticked items in place of revealing them here (the
    /// reveal tool commits them with its area); onCancel runs on cancel, esc
    /// or anything else that closes the box
    private void ShowRevealItems(bool reveal, IEnumerable<object> items, string where, Action<List<object>>? onApply = null, Action? onCancel = null)
    {
        var change = ItemsToChange(items, reveal);
        string verb = reveal ? "reveal" : "hide";

        var dock = new DockPanel { Margin = new(16, 12, 16, 16) };
        var foot = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 12, 0, 0) };
        var confirm = Btn(verb, primary: true);
        confirm.Tag = "reveal-items-apply";
        var cancel = Btn("cancel");
        foot.Children.Add(confirm);
        foot.Children.Add(cancel);
        DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(foot);

        var summary = new TextBlock { Classes = { "body" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var info = new Border { Classes = { "infobox" }, Margin = new(0, 10, 0, 0), Child = summary };
        DockPanel.SetDock(info, Dock.Bottom);
        dock.Children.Add(info);

        var top = new StackPanel { Spacing = 6, Margin = new(0, 0, 0, 8) };
        top.Children.Add(new TextBlock
        {
            Text = reveal ? "tick the items players should see. items on hidden floor stay out of sight until the floor is revealed."
                          : "tick the items to hide from players.",
            Classes = { "hint" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        });
        var quick = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var all = Btn("select all");
        var none = Btn("select none");
        all.Tag = "reveal-items-all";
        none.Tag = "reveal-items-none";
        quick.Children.Add(all);
        quick.Children.Add(none);
        top.Children.Add(quick);
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);

        var list = new StackPanel { Spacing = 2, Margin = new(0, 0, 14, 0) };
        dock.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });

        // each type: its own box and its items' boxes. syncing guards the
        // type box while the item boxes set it, and the other way round
        var groups = new List<(CheckBox head, List<(CheckBox box, object item)> rows)>();
        bool syncing = false;
        List<object> Picked() => groups.SelectMany(g => g.rows).Where(r => r.box.IsChecked == true).Select(r => r.item).ToList();
        void Update()
        {
            syncing = true;
            foreach (var (head, rows) in groups)
                head.IsChecked = rows.All(r => r.box.IsChecked == true) ? true : rows.All(r => r.box.IsChecked != true) ? false : null;
            syncing = false;
            int n = Picked().Count;
            summary.Text = n == 0 ? (onApply is null ? "nothing ticked." : $"nothing ticked: only the area is {(reveal ? "revealed" : "hidden")}.")
                : $"{(reveal ? "reveals" : "hides")} {Plural(n, "item")}{(onApply is null ? "" : " with the area")}.";
            // the reveal tool's area changes even with no item ticked
            confirm.IsEnabled = n > 0 || onApply is not null;
        }
        void SetAll(bool on)
        {
            syncing = true;
            foreach (var (_, rows) in groups) foreach (var (box, _) in rows) box.IsChecked = on;
            syncing = false;
            Update();
        }
        all.Click += (_, _) => SetAll(true);
        none.Click += (_, _) => SetAll(false);

        foreach (var (title, isKind) in RevealItemKinds)
        {
            var of = change.Where(isKind).ToList();
            if (of.Count == 0) continue;
            var headRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new(0, groups.Count == 0 ? 0 : 8, 0, 0) };
            var body = new StackPanel { Spacing = 2, Tag = "items:" + title };
            // the arrow folds the type's items away (their ticks stay)
            var fold = new Button { Content = "▾", Classes = { "btn", "quiet" }, Padding = new(4, 0), MinWidth = 0, VerticalAlignment = VerticalAlignment.Center, Tag = "fold:" + title };
            ToolTip.SetTip(fold, $"fold {title} away");
            fold.Click += (_, _) =>
            {
                body.IsVisible = !body.IsVisible;
                fold.Content = body.IsVisible ? "▾" : "▸";
                ToolTip.SetTip(fold, body.IsVisible ? $"fold {title} away" : $"show the {title}");
            };
            headRow.Children.Add(fold);
            var head = new CheckBox { Content = new TextBlock { Text = title, Classes = { "strong" } }, IsChecked = true, Tag = "kind:" + title, Margin = new(4, 0, 0, 0) };
            Grid.SetColumn(head, 1);
            headRow.Children.Add(head);
            var count = Tx($"×{of.Count}", "count");
            count.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(count, 2);
            headRow.Children.Add(count);
            list.Children.Add(headRow);
            list.Children.Add(body);
            var rows = new List<(CheckBox box, object item)>();
            foreach (var item in of.OrderBy(RevealItemName, StringComparer.OrdinalIgnoreCase))
            {
                var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                if (item is IDoorConfig d && ActivePresets.FindDoorType(d.Type) is { } dt)
                    label.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = Rgb((dt.R, dt.G, dt.B)), VerticalAlignment = VerticalAlignment.Center });
                label.Children.Add(new TextBlock { Text = RevealItemName(item), VerticalAlignment = VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, MaxWidth = 260 });
                label.Children.Add(new TextBlock { Text = RevealItemPlace(item), Classes = { "hint" }, VerticalAlignment = VerticalAlignment.Center });
                var cb = new CheckBox { Content = label, IsChecked = true, Margin = new(48, 0, 0, 0), Tag = item };
                cb.IsCheckedChanged += (_, _) => { if (!syncing) Update(); };
                body.Children.Add(cb);
                rows.Add((cb, item));
            }
            // a type's box: a click ticks all of its items, or clears them
            // when they were all ticked (a part ticked type ticks them all)
            head.Click += (_, _) =>
            {
                bool on = !rows.All(r => r.box.IsChecked == true);
                syncing = true;
                foreach (var (box, _) in rows) box.IsChecked = on;
                syncing = false;
                Update();
            };
            groups.Add((head, rows));
        }
        Update();

        confirm.Click += (_, _) =>
        {
            var picked = Picked();
            _revealItemsCancel = null;
            CloseModals();
            if (onApply is not null) onApply(picked);
            else ApplyRevealItems(reveal, picked);
            FocusCanvas();
        };
        cancel.Click += (_, _) => { CloseModals(); FocusCanvas(); };

        ShowModal(440, 600, reveal ? "Reveal items" : "Hide items", where, dock);
        _modalKind = "reveal-items";
        _revealItemsCancel = onCancel;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => confirm.Focus());
    }
}
