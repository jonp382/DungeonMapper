using System;
using System.Collections.Generic;
using Avalonia.Controls;
using System.Linq;
using DungeonMapper.Controls;
using DungeonMapper.Models;

namespace DungeonMapper.Views;

// reveal tool side panel (multiplayer): reveal or hide, the shape, counts and
// the manage reveal button (the whole map buttons are in that dialog). the
// tool changes areas; a click flips one item, and the items of a revealed or hidden area go through the item picker
// (HandleAreaReveal, the "items with an area reveal" setting). the canvas
// half is Controls/MapCanvas.Reveal.cs.
public partial class MainWindow
{
    // wired once from the constructor
    private void InitReveal()
    {
        Canvas.RevealChanged += RefreshToolInfo;
        Canvas.AreaRevealed = HandleAreaReveal;
        Canvas.BrushChanged += () =>
        {
            if (_brushSlider is null) return;
            _brushSyncing = true;
            _brushSlider.Value = Canvas.BrushCells;
            _brushSyncing = false;
        };
    }

    private Slider? _brushSlider;
    private bool _brushSyncing;
    // the reveal panel was built for a picture map (rebuilt when the map changes kind)
    private bool _revealPanelPicture;
    private MapDocument? _revealPanelDoc;

    // after a map switch, load or undo: another map drops a shape in progress,
    // and a map of the other kind gets the other panel
    private void RefreshRevealPanel()
    {
        if (Canvas.Mode != ToolMode.Reveal) return;
        bool otherMap = !ReferenceEquals(_revealPanelDoc, _doc);
        if (otherMap) Canvas.ResetReveal();
        if (otherMap || (_doc.Backdrop is not null) != _revealPanelPicture) BuildRevealPanel();
    }

    private void BuildRevealPanel()
    {
        ToolPanel.Clear("reveal tool");
        bool picture = _doc.Backdrop is not null;
        _revealPanelPicture = picture;
        _revealPanelDoc = _doc;
        _brushSlider = null;
        AddToolHint(ToolMode.Reveal, picture ? "hint_picture" : null);
        ToolPanel.AddChips(new[] { "reveal", "hide" }, Canvas.RevealShow ? "reveal" : "hide",
            v => { Canvas.RevealShow = v == "reveal"; Canvas.Refresh(); FocusCanvas(); },
            "action (shift flips it)");
        if (picture)
        {
            ToolPanel.AddChips(new[] { "box", "circle", "polygon", "brush", "region" }, Canvas.PictureShape.ToString().ToLowerInvariant(),
                v =>
                {
                    Canvas.PictureShape = v switch { "circle" => PictureRevealShape.Circle, "polygon" => PictureRevealShape.Polygon, "brush" => PictureRevealShape.Brush, "region" => PictureRevealShape.Region, _ => PictureRevealShape.Box };
                    BuildRevealPanel(); Canvas.Refresh(); FocusCanvas();
                },
                "shape");
            ToolPanel.AddCheck("snap to the grid", Canvas.SnapReveal, v => { Canvas.SnapReveal = v; Canvas.Refresh(); FocusCanvas(); },
                "shapes follow the grid. hold Alt to do the opposite for one shape.");
            if (Canvas.PictureShape == PictureRevealShape.Region)
                ToolPanel.AddHint("click corners to trace a new region, click the first one or press enter to finish. click a region to open it.");
            if (Canvas.PictureShape == PictureRevealShape.Brush)
                _brushSlider = ToolPanel.AddSlider("brush size (cells, shift+scroll)", 0.25, MapCanvas.MaxBrushCells, 0.25, Canvas.BrushCells, v =>
                {
                    if (_brushSyncing) return;
                    Canvas.BrushCells = v;
                    Canvas.Refresh();
                });
            ToolPanel.AddHint("click an item to make it visible or DM only.");
            _toolInfo = ToolPanel.AddInfo("");
        }
        else
        {
            ToolPanel.AddChips(new[] { "box", "room", "circle", "region" }, Canvas.RevealShape.ToString().ToLowerInvariant(),
                v =>
                {
                    Canvas.RevealShape = v switch { "room" => RevealShape.Room, "circle" => RevealShape.Circle, "region" => RevealShape.Region, _ => RevealShape.Box };
                    Canvas.ResetReveal(); BuildRevealPanel(); Canvas.Refresh(); FocusCanvas();
                },
                "shape");
            if (Canvas.RevealShape == RevealShape.Region)
                ToolPanel.AddHint("click cell corners to trace a new region, click the first one or press enter to finish. click a region to open it. right-click a room for \"make this room a region\".");
            else ToolPanel.AddHint("click an item to make it visible or DM only.");
            _toolInfo = ToolPanel.AddInfo("");
        }
        // sight fog (drawn maps): the heroes' sight reveals the map
        if (!picture)
        {
            ToolPanel.AddCheck("players see what their heroes see", _doc.Fog is not null, v =>
            {
                if (v == (_doc.Fog is not null)) return;
                _doc.Fog = v ? new SightFogSettings() : null;
                CommitStep(v ? "sight fog on" : "sight fog off");
                BuildRevealPanel(); Canvas.Refresh(); FocusCanvas();
            }, "what heroes have seen stays revealed, dimmed and empty once out of sight.");
            if (_doc.Fog is { } own)
                ToolPanel.AddCheck("each player sees only their own heroes", !own.Shared, v =>
                {
                    if (_doc.Fog is not { } f || f.Shared == !v) return;
                    f.Shared = !v;
                    CommitStep(v ? "each player their own view" : "the party shares one view");
                    Canvas.Refresh(); FocusCanvas();
                }, "harder: a player sees and remembers only what the heroes they play see. players pick their heroes when they join; change it in the hosting window.");
            if (_doc.Fog is { } fog)
                ToolPanel.AddSlider("light radius", 0, SightFogSettings.MaxFeet, 5, fog.RadiusFeet, v =>
                {
                    int ft = (int)Math.Round(v / 5) * 5;
                    if (_doc.Fog is not { } f || f.RadiusFeet == ft) return;
                    f.RadiusFeet = ft;
                    NoteEdit("light radius");
                    Canvas.Refresh();
                }, v => v < 2.5 ? "no limit (walls only)" : $"{Math.Round(v / 5) * 5:0} ft");
        }
        // the whole map buttons live in the manage reveal dialog (step 4)
        ToolPanel.AddButton("manage reveal...", () => { CloseModals(); ShowRevealManagement(); });
        ToolPanel.AddButton("preview player view", () => SetPlayerPreview(true));
        RefreshToolInfo();
    }

    /// the reveal view on or off (right-click the Reveal toolbar button): the
    /// reveal overlay in every tool, the button orange. not saved
    private void SetRevealView(bool on)
    {
        Canvas.RevealView = on;
        ToolReveal.Classes.Set("revealview", on);
        SetStatus(on ? "reveal view on: hidden floor, DM only items and regions show in every tool" : "reveal view off");
        Canvas.Refresh();
    }

    /// an area is to be revealed or hidden (change makes it): the items
    /// there whose flag would change follow the "items in the area" setting:
    /// the item picker (ask), all of them (always) or none (never). nothing
    /// changes before the picker's confirm, and its cancel changes nothing
    /// (user). the area and the items are one undo step
    private void HandleAreaReveal(bool show, IReadOnlyCollection<CellKey> cells, Func<(string status, bool changed)> change)
    {
        var items = ItemsToChange(_doc.ItemsOnCells(cells), show);
        string mode = _settings.RevealItemsWithArea;
        // makes the area change and the picked items' change, one undo step
        void Apply(IEnumerable<object> picked)
        {
            var (status, changed) = change();
            int n = 0;
            foreach (var i in picked) if (MapDocument.IsDmOnly(i) == show) { MapDocument.SetDmOnly(i, !show); n++; }
            if (!changed && n == 0) { SetStatus(status, StatusKind.Warning); return; }
            MenuCommit(n == 0 ? status : changed ? $"{status}, {Plural(n, "item")} {(show ? "revealed" : "hidden")}" : $"{Plural(n, "item")} {(show ? "revealed to players" : "hidden from players")}");
            // an open view (a region's badge and counts) shows the change
            if (ToolPanel.ItemView) ReopenConfigView();
        }
        if (items.Count == 0 || mode == AppSettings.RevealItemsNever) { Apply([]); return; }
        if (mode == AppSettings.RevealItemsAlways) { Apply(items); return; }
        ShowRevealItems(show, items, show ? "in the area to reveal" : "in the area to hide", picked => Apply(picked),
            () => SetStatus($"{(show ? "reveal" : "hide")} cancelled", StatusKind.Warning));
    }

    /// the reveal panel's info box: revealed floor (or picture cells) and DM-only counts
    public static string RevealInfo(MapDocument doc)
    {
        if (doc.Backdrop is { } b)
        {
            // the cells of the picture whose center is revealed
            var (wx, wy, ww, wh) = b.WorldRect;
            int x0 = (int)Math.Floor(wx), y0 = (int)Math.Floor(wy), x1 = (int)Math.Ceiling(wx + ww), y1 = (int)Math.Ceiling(wy + wh);
            int total = 0, picShown = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    var c = b.CellCenter(new CellKey(x, y));
                    if (c.X < 0 || c.Y < 0 || c.X > b.Width || c.Y > b.Height) continue;
                    total++;
                    if (doc.PictureReveal.IsRevealed(c)) picShown++;
                }
            var (pl, pd, po, pp, pim) = doc.DmOnlyCounts();
            return $"{picShown} of {Plural(total, "picture cell")} revealed\n"
                 + $"DM only: {Plural(pl, "label")}, {Plural(po, "object")}, {Plural(pp, "pawn")}, {Plural(pim, "image")}";
        }
        var floor = doc.FloorCells();
        int shown = floor.Count(doc.Revealed.Contains);
        var (l, d, o, p, im) = doc.DmOnlyCounts();
        return $"{shown} of {Plural(floor.Count, "floor cell")} revealed\n"
             + $"DM only: {Plural(l, "label")}, {Plural(d, "door")}, {Plural(o, "object")}, {Plural(p, "pawn")}, {Plural(im, "image")}";
    }
}

// player view preview: the canvas draws the players' copy of the map (see
// Models/PlayerView.cs), read only. View menu or the reveal panel turns it on,
// esc or picking a tool turns it off
public partial class MainWindow
{
    private void SetPlayerPreview(bool on)
    {
        if (Canvas.PlayerPreview == on) { MenuPlayerPreview.IsChecked = on; return; }
        if (on) { Canvas.CancelMove(); Canvas.CancelFormation(); Canvas.CancelAreaPick(); Canvas.CancelLine(); }
        Canvas.PlayerPreview = on;
        MenuPlayerPreview.IsChecked = on;
        ToolPanel.IsEnabled = !on; // panel buttons would act on the preview copy
        SetStatus(on
            ? "player view preview: this is what players are sent. editing is off, esc returns"
            : "back to editing");
        FocusCanvas();
    }

    // keys while previewing: esc leaves, saving, undo and redo, zoom to fit
    // and tool letters (which leave through SetTool) still work. everything
    // else that would edit is swallowed. true when the key was handled here
    private bool PreviewKey(Avalonia.Input.KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers == Avalonia.Input.KeyModifiers.Control;
        if (e.Key == Avalonia.Input.Key.Escape)
        {
            if (ModalOverlay.IsVisible || SettingsOverlay.IsVisible
                || DoorPresetsOverlay.IsVisible || MapsOverlay.IsVisible) return false;
            SetPlayerPreview(false);
            SetHostPlays(false);
            return true;
        }
        if (IsPingKey(e.Key) && e.KeyModifiers == Avalonia.Input.KeyModifiers.None) return false;
        if (ctrl) return e.Key is not (Avalonia.Input.Key.S or Avalonia.Input.Key.Z or Avalonia.Input.Key.Y);
        if (e.Key == Avalonia.Input.Key.Delete) return true;
        if (e.KeyModifiers != Avalonia.Input.KeyModifiers.None) return true; // shift+r and friends
        if (System.Enum.TryParse<Avalonia.Input.Key>(_settings.ToolHotkeys.GetValueOrDefault(AppSettings.FormationHotkey, ""), out var form) && form == e.Key)
            return true;
        return false;
    }
}
