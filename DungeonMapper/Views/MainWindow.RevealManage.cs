using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DungeonMapper.Controls;
using DungeonMapper.Models;

using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// the manage reveal dialog (reveal overhaul step 4, user Dec 17): every
// revealable thing on the map in one floating list, opened from the reveal
// panel and Manage > Reveal. regions, pawns, objects, doors, labels and images
// (no floors). a row: kind, name, place, what players see, an eye that flips
// it and a locate button. filters: hidden / revealed / all (by what players
// actually see), a kind, search. ctrl+click adds a row to the selection,
// shift+click a range; the eye on a selected row flips all of them, one undo
// step. at the bottom the whole map buttons (red, with a confirm), for the
// map, its items or both.
// a region's eye changes its area only: its items are rows of their own here
public partial class MainWindow
{
    private string _revealManageShow = "all"; // all, hidden, revealed
    private string _revealManageKind = "all";
    private string _revealManageSearch = "";
    private string _revealWholeWhat = "map"; // map, items, both
    // selected rows: the items themselves, regions by id (an undo makes new
    // copies, so a selection of items does not outlive one)
    private readonly HashSet<object> _revealManageSel = new(ReferenceEqualityComparer.Instance);
    private object? _revealManageAnchor;
    private StackPanel? _revealManageList;
    private WrapPanel? _revealManageChips;
    private TextBlock? _revealManageFooter;

    private static readonly string[] RevealManageKinds = ["all", "regions", "pawns", "objects", "doors", "labels", "images"];

    private bool RevealManageOpen => ModalOverlay.IsVisible && _modalKind == "reveal-manage" && _revealManageList is not null;

    private void ShowRevealManagement()
    {
        _revealManageSel.Clear();
        _revealManageAnchor = null;
        var dock = new DockPanel { Margin = new Thickness(12, 12, 12, 10) };

        var search = SearchBox("search", _revealManageSearch);
        search.Margin = new Thickness(0, 0, 0, 8);
        search.TextChanged += (_, _) => { _revealManageSearch = search.Text ?? ""; RefreshRevealManage(); };
        DockPanel.SetDock(search, Dock.Top);
        dock.Children.Add(search);

        _revealManageChips = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(_revealManageChips, Dock.Top);
        dock.Children.Add(_revealManageChips);

        var hint = new TextBlock
        {
            Text = "ctrl+click and shift+click pick more rows, the eye on a picked row flips them all. a region's eye changes its area, not the items in it.",
            Classes = { "hint" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6),
        };
        DockPanel.SetDock(hint, Dock.Top);
        dock.Children.Add(hint);

        // the whole map: what it changes, then reveal / hide (red, confirmed)
        var foot = new StackPanel { Spacing = 6 };
        var whatRow = new WrapPanel();
        whatRow.Children.Add(new TextBlock { Text = "whole map", Classes = { "label" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        foreach (var (k, label) in new[] { ("map", "map only"), ("items", "items only"), ("both", "map and items") })
        {
            var key = k;
            var chip = Chip(label, _revealWholeWhat == key, null, () => { _revealWholeWhat = key; ShowRevealManagement(); });
            chip.Tag = "whole-" + key;
            whatRow.Children.Add(chip);
        }
        foot.Children.Add(whatRow);
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 8 };
        var revealAll = Btn("reveal whole map", danger: true);
        revealAll.Tag = "whole-reveal";
        revealAll.Click += (_, _) => ConfirmFlyout(revealAll, WholeMapQuestion(true), () => WholeMapReveal(true, _revealWholeWhat), "reveal");
        var hideAll = Btn("hide whole map", danger: true);
        hideAll.Tag = "whole-hide";
        hideAll.Click += (_, _) => ConfirmFlyout(hideAll, WholeMapQuestion(false), () => WholeMapReveal(false, _revealWholeWhat), "hide");
        buttons.Children.Add(revealAll);
        AddCell(buttons, hideAll, 1);
        _revealManageFooter = Tx("", "small");
        _revealManageFooter.HorizontalAlignment = HorizontalAlignment.Right;
        AddCell(buttons, _revealManageFooter, 2);
        foot.Children.Add(buttons);
        var footBorder = new Border { Child = foot, Classes = { "footer" } };
        DockPanel.SetDock(footBorder, Dock.Bottom);
        dock.Children.Add(footBorder);

        _revealManageList = new StackPanel { Spacing = 1, Margin = new Thickness(0, 2, 0, 0) };
        dock.Children.Add(new ScrollViewer { Content = _revealManageList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });

        ShowModal(560, 640, "Reveal management", null, dock, minWidth: FloatMinW * 1.4);
        _modalKind = "reveal-manage";
        ModalClose.IsVisible = true;
        Grid.SetColumnSpan(ModalTitleStack, 1);
        RefreshRevealManage();
    }

    private void CloseRevealManage()
    {
        ModalOverlay.IsVisible = false;
        _modalKind = null;
        _revealManageList = null;
        FocusCanvas();
    }

    private string WholeMapQuestion(bool show)
    {
        string verb = show ? "Reveal" : "Hide";
        string to = show ? "to" : "from";
        return _revealWholeWhat switch
        {
            "items" => $"{verb} every item {to} players? {(show ? "every image shows, wherever it is. items on hidden floor stay out of sight until it is revealed." : "the floor stays as it is.")}",
            "both" => $"{verb} the whole map and every item {to} players?{(show ? " every image shows too." : "")}",
            _ => $"{verb} the whole map {to} players? items keep their own setting.",
        };
    }

    /// the whole map revealed or hidden: the floor (or picture), the items'
    /// flags, or both, one undo step
    private void WholeMapReveal(bool show, string what)
    {
        bool map = what != "items", items = what != "map";
        bool mapChanged = false;
        if (map)
        {
            if (_doc.Backdrop is not null)
            {
                _doc.PictureReveal.Add(RevealOp.All(show ? RevealMode.Reveal : RevealMode.Hide));
                mapChanged = true;
            }
            else mapChanged = (show ? _doc.SetRevealed(_doc.FloorCells(), true) : _doc.SetRevealed(_doc.Revealed.ToList(), false)) > 0;
        }
        int n = 0;
        if (items)
            foreach (var i in _doc.RevealableItems())
                if (MapDocument.IsDmOnly(i) == show) { MapDocument.SetDmOnly(i, !show); n++; }
        if (!mapChanged && n == 0)
        {
            SetStatus(show ? "everything was already revealed" : "everything was already hidden", StatusKind.Warning);
            return;
        }
        string done = show ? "revealed" : "hid";
        string status = (mapChanged, n) switch
        {
            (true, 0) => $"{done} the whole map",
            (false, _) => $"{done} {Plural(n, "item")}",
            _ => $"{done} the whole map and {Plural(n, "item")}",
        };
        MenuCommit(status);
    }

    // ---- rows ----

    private sealed record RevealRow(object Thing, string Kind, string Name, string Place, bool Flag, bool Seen, string State, CellKey? At);

    private static string RevealKindOf(object o) => o switch
    {
        RevealRegion => "regions", Pawn => "pawns", MapObject => "objects", IDoorConfig => "doors", MapLabel => "labels", MapImage => "images", _ => "",
    };

    /// the cell a locate goes to: an item's middle cell, a region's middle
    private CellKey? RevealItemCell(object item)
    {
        static CellKey Mid(int x, int y, int w, int h) => new(x + (w - 1) / 2, y + (h - 1) / 2);
        switch (item)
        {
            case Pawn p: return p.Cell;
            case MapObject o: return Mid(o.X, o.Y, o.W, o.H);
            case MapLabel l: return Mid(l.Cell.X, l.Cell.Y, l.W, l.H);
            case MapImage im: return Mid(im.X, im.Y, im.W, im.H);
            case Door d:
                foreach (var (e, dd) in _doc.Doors) if (ReferenceEquals(dd, d)) return e.Cell;
                break;
            case VertexDoor vd:
                foreach (var (k, dd) in _doc.VertexDoors) if (ReferenceEquals(dd, vd)) return new CellKey(k.X, k.Y);
                break;
            case AngledDoor ad:
                foreach (var (w, doors) in _doc.AngledDoors)
                    if (doors.Contains(ad)) { var (x, y) = MapDocument.AngledDoorPoint(w, ad); return new CellKey((int)Math.Floor(x), (int)Math.Floor(y)); }
                break;
            case RevealRegion r:
            {
                var b = r.Bounds;
                double cx = b.X + b.W / 2, cy = b.Y + b.H / 2;
                if (_doc.Backdrop is { } bd) (cx, cy) = bd.ToWorld(new Pt(cx, cy));
                return new CellKey((int)Math.Floor(cx), (int)Math.Floor(cy));
            }
        }
        return null;
    }

    private List<RevealRow> RevealRows()
    {
        var shown = _doc.PlayerShownCells();
        var rows = new List<RevealRow>();
        foreach (var r in _doc.PictureRegions)
        {
            var st = _doc.RegionShownOf(r);
            rows.Add(new RevealRow(r, "regions", r.Name.Length > 0 ? r.Name : "region", "", st == RegionShown.Shown, st == RegionShown.Shown,
                st switch { RegionShown.Shown => "visible", RegionShown.Partly => "partly visible", _ => "hidden" }, RevealItemCell(r)));
        }
        foreach (var i in _doc.RevealableItems())
        {
            bool flag = !MapDocument.IsDmOnly(i);
            bool area = _doc.AreaShows(i, shown);
            string state = !flag ? "DM only" : area ? "visible" : "visible · area hidden";
            rows.Add(new RevealRow(i, RevealKindOf(i), RevealItemName(i), RevealItemPlace(i), flag, flag && area, state, RevealItemCell(i)));
        }
        return rows;
    }

    private List<RevealRow> ShownRevealRows()
    {
        var q = _revealManageSearch.Trim();
        return RevealRows().Where(r =>
                (_revealManageKind == "all" || r.Kind == _revealManageKind)
                && (_revealManageShow == "all" || (_revealManageShow == "revealed") == r.Seen)
                && (q.Length == 0 || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(r => Array.IndexOf(RevealManageKinds, r.Kind))
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// rebuilds the list from the map (any reveal change, undo, map switch)
    private void RefreshRevealManage()
    {
        if (!RevealManageOpen) return;
        _revealManageChips!.Children.Clear();
        foreach (var f in new[] { "all", "hidden", "revealed" })
        {
            var k = f;
            var chip = Chip(k, _revealManageShow == k, null, () => { _revealManageShow = k; RefreshRevealManage(); });
            chip.Tag = "show-" + k;
            _revealManageChips.Children.Add(chip);
        }
        _revealManageChips.Children.Add(new Border { Width = 1, Height = 18, Background = Hx("#3a3a46"), Margin = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center });
        foreach (var f in RevealManageKinds)
        {
            var k = f;
            var chip = Chip(k == "all" ? "every kind" : k, _revealManageKind == k, null, () => { _revealManageKind = k; RefreshRevealManage(); });
            chip.Tag = "kind-" + k;
            _revealManageChips.Children.Add(chip);
        }

        var all = RevealRows();
        var rows = ShownRevealRows();
        // a selection only holds what is still on the map
        var live = all.Select(r => r.Thing).ToHashSet(ReferenceEqualityComparer.Instance);
        _revealManageSel.RemoveWhere(o => !live.Contains(o));

        _revealManageList!.Children.Clear();
        string? kind = null;
        foreach (var r in rows)
        {
            if (r.Kind != kind)
            {
                kind = r.Kind;
                var head = Tx(kind, "colhead");
                head.Margin = new Thickness(6, kind == rows[0].Kind ? 0 : 8, 0, 2);
                _revealManageList.Children.Add(head);
            }
            _revealManageList.Children.Add(RevealManageRow(r, rows));
        }
        if (rows.Count == 0)
        {
            var none = Tx(all.Count == 0 ? "nothing on this map to reveal yet." : "nothing matches", "muted");
            none.Margin = new Thickness(6);
            _revealManageList.Children.Add(none);
        }
        int seen = all.Count(r => r.Seen);
        if (_revealManageFooter is not null) _revealManageFooter.Text = $"{seen} of {all.Count} visible";
    }

    private Control RevealManageRow(RevealRow r, List<RevealRow> rows)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*,Auto,Auto,Auto"), ColumnSpacing = 8 };
        var eye = EyeButton(r.Flag, r.Kind == "regions" ? (r.Flag ? "hide the region's area" : "reveal the region's area") : r.Flag ? "make it DM only" : "make it visible to players");
        eye.Tag = "eye";
        eye.Click += (_, _) => FlipRevealRows(r);
        g.Children.Add(eye);
        var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (r.Thing is IDoorConfig d && ActivePresets.FindDoorType(d.Type) is { } dt)
            name.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = Rgb((dt.R, dt.G, dt.B)), VerticalAlignment = VerticalAlignment.Center });
        var nt = Tx(r.Name, "body");
        nt.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Children.Add(nt);
        if (r.Place.Length > 0) name.Children.Add(Tx(r.Place, "hint"));
        AddCell(g, name, 1);
        var state = Tx(r.State, r.Seen ? "small" : "muted");
        if (!r.Seen && r.Flag) state.Foreground = Hx("#e0a050"); // visible, but the area hides it
        AddCell(g, state, 2);
        var loc = LocateButton("find on map", () =>
        {
            if (r.At is { } c) Canvas.CenterOn(c);
        });
        loc.IsEnabled = r.At is not null;
        loc.Tag = "locate";
        AddCell(g, loc, 3);
        var row = new Border { Child = g, Classes = { "row", "dense" }, Tag = r.Thing };
        row.Classes.Set("selected", _revealManageSel.Contains(r.Thing));
        row.Classes.Set("faded", !r.Seen);
        row.PointerPressed += (_, e) =>
        {
            if (e.Source is Visual v && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Button>(v, includeSelf: true) is not null) return;
            SelectRevealRow(r.Thing, e.KeyModifiers, rows);
        };
        return row;
    }

    /// a click picks one row, ctrl adds or drops one, shift picks from the
    /// last clicked row to this one (in the list as filtered)
    private void SelectRevealRow(object thing, KeyModifiers mods, List<RevealRow> rows)
    {
        bool ctrl = (mods & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        bool shift = (mods & KeyModifiers.Shift) != 0;
        if (shift && _revealManageAnchor is not null)
        {
            int a = rows.FindIndex(x => ReferenceEquals(x.Thing, _revealManageAnchor));
            int b = rows.FindIndex(x => ReferenceEquals(x.Thing, thing));
            if (a >= 0 && b >= 0)
            {
                if (!ctrl) _revealManageSel.Clear();
                for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) _revealManageSel.Add(rows[i].Thing);
                RefreshRevealManage();
                return;
            }
        }
        if (ctrl)
        {
            if (!_revealManageSel.Remove(thing)) _revealManageSel.Add(thing);
        }
        else
        {
            _revealManageSel.Clear();
            _revealManageSel.Add(thing);
        }
        _revealManageAnchor = thing;
        RefreshRevealManage();
    }

    /// the eye: flips the row, or every selected row when it is one of them,
    /// all to the opposite of the clicked row. one undo step
    private void FlipRevealRows(RevealRow clicked)
    {
        bool show = !clicked.Flag;
        var things = _revealManageSel.Contains(clicked.Thing) ? _revealManageSel.ToList() : new List<object> { clicked.Thing };
        int items = 0, regions = 0;
        foreach (var t in things)
        {
            if (t is RevealRegion reg)
            {
                bool done = false;
                if (_doc.Backdrop is not null)
                {
                    _doc.PictureReveal.Add(reg.ToOp(show ? RevealMode.Reveal : RevealMode.Hide));
                    done = true;
                }
                else done = _doc.SetRevealed(_doc.RegionFloorCells(reg), show) > 0;
                if (done) regions++;
            }
            else if (MapDocument.IsDmOnly(t) == show) { MapDocument.SetDmOnly(t, !show); items++; }
        }
        if (items + regions == 0) { SetStatus(show ? "already visible" : "already hidden", StatusKind.Warning); return; }
        string what = things.Count == 1
            ? (clicked.Thing is RevealRegion r0 ? r0.Name : clicked.Name)
            : string.Join(" and ", new[] { regions > 0 ? Plural(regions, "region") : null, items > 0 ? Plural(items, "item") : null }.Where(x => x is not null));
        MenuCommit(things.Count == 1 && clicked.Thing is not RevealRegion
            ? $"{what} now {(show ? "visible to players" : "DM only")}"
            : $"{(show ? "revealed" : "hid")} {what}");
    }

    /// an eye drawn with shapes (open: visible, struck through: hidden)
    private static Button EyeButton(bool open, string tip)
    {
        var path = new Path
        {
            Width = 18, Height = 14, Stretch = Stretch.None,
            Data = Geometry.Parse(open
                ? "M1,7 Q9,0 17,7 Q9,14 1,7 Z M9,4.6 A2.4,2.4 0 1 1 8.99,4.6 Z"
                : "M1,7 Q9,0 17,7 Q9,14 1,7 Z M9,4.6 A2.4,2.4 0 1 1 8.99,4.6 Z M2,13 L16,1"),
            Stroke = open ? Hx("#e6e6ee") : Hx("#7a7a88"), StrokeThickness = 1.5,
            StrokeLineCap = PenLineCap.Round,
        };
        var b = new Button { Content = path, Classes = { "locate" } };
        ToolTip.SetTip(b, tip);
        return b;
    }
}
