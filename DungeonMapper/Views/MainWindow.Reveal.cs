using System;
using System.Collections.Generic;
using Avalonia.Controls;
using System.Linq;
using DungeonMapper.Controls;
using DungeonMapper.Models;

namespace DungeonMapper.Views;

// reveal tool side panel (multiplayer): what it changes (cells or items),
// show or hide, the shape for cells or the item kinds for items, counts, and
// whole map buttons. the canvas half is Controls/MapCanvas.Reveal.cs.
public partial class MainWindow
{
    // wired once from the constructor
    private void InitReveal()
    {
        Canvas.RevealChanged += RefreshToolInfo;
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
        bool cells = Canvas.RevealTarget == RevealTarget.Cells;
        bool picture = _doc.Backdrop is not null;
        _revealPanelPicture = picture;
        _revealPanelDoc = _doc;
        _brushSlider = null;
        // a picture map changes the picture where a drawn map changes cells
        string what = picture ? "picture" : "cells";
        AddToolHint(ToolMode.Reveal, !cells ? "hint_items" : picture ? "hint_picture" : null);
        ToolPanel.AddChips(new[] { what, "items" }, cells ? what : "items",
            v => { Canvas.RevealTarget = v == what ? RevealTarget.Cells : RevealTarget.Items; Canvas.ResetReveal(); BuildRevealPanel(); Canvas.Refresh(); FocusCanvas(); },
            "changes");
        string[] actions = cells ? new[] { "reveal", "hide" } : new[] { "visible", "DM only" };
        ToolPanel.AddChips(actions, Canvas.RevealShow ? actions[0] : actions[1],
            v => { Canvas.RevealShow = v == actions[0]; Canvas.Refresh(); FocusCanvas(); },
            "action");
        if (cells && picture)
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
            _toolInfo = ToolPanel.AddInfo("");
            AddConfirmButton("reveal whole map", "Reveal the whole picture to players?", "reveal", () => Canvas.PictureWholeMap(true));
            AddConfirmButton("hide whole map", "Hide the whole picture from players?", "hide", () => Canvas.PictureWholeMap(false));
        }
        else if (cells)
        {
            ToolPanel.AddChips(new[] { "box", "room", "circle" }, Canvas.RevealShape.ToString().ToLowerInvariant(),
                v =>
                {
                    Canvas.RevealShape = v switch { "room" => RevealShape.Room, "circle" => RevealShape.Circle, _ => RevealShape.Box };
                    Canvas.ResetReveal(); Canvas.Refresh(); FocusCanvas();
                },
                "shape");
            _toolInfo = ToolPanel.AddInfo("");
            ToolPanel.AddButton("reveal whole map", () => { int n = Canvas.RevealAll(true); SetStatus($"revealed {Plural(n, "cell")}"); FocusCanvas(); });
            ToolPanel.AddButton("hide whole map", () => { int n = Canvas.RevealAll(false); SetStatus($"hid {Plural(n, "cell")}"); FocusCanvas(); });
        }
        else
        {
            void Kind(string label, RevealItems k) =>
                ToolPanel.AddCheck(label, Canvas.RevealKinds.HasFlag(k), v =>
                {
                    Canvas.RevealKinds = v ? Canvas.RevealKinds | k : Canvas.RevealKinds & ~k;
                    FocusCanvas();
                });
            ToolPanel.AddHint("the box changes these:");
            Kind("labels", RevealItems.Labels);
            Kind("doors", RevealItems.Doors);
            Kind("objects", RevealItems.Objects);
            Kind("pawns", RevealItems.Pawns);
            Kind("images", RevealItems.Images);
            _toolInfo = ToolPanel.AddInfo("");
            ToolPanel.AddButton("make all ticked visible", () => { int n = Canvas.SetAllDmOnly(false); SetStatus($"{Plural(n, "item")} now visible to players"); FocusCanvas(); });
            ToolPanel.AddButton("make all ticked DM only", () => { int n = Canvas.SetAllDmOnly(true); SetStatus($"{Plural(n, "item")} now DM only"); FocusCanvas(); });
        }
        ToolPanel.AddButton("preview player view", () => SetPlayerPreview(true));
        RefreshToolInfo();
    }

    // a panel button that asks yes or no first (whole map reveal / hide on picture maps)
    private void AddConfirmButton(string label, string question, string yes, System.Action onYes)
    {
        var b = Ui.Btn(label);
        b.Click += (_, _) =>
        {
            ToolPanel.ButtonHook?.Invoke();
            Ui.ConfirmFlyout(b, question, () => { onYes(); FocusCanvas(); }, yes);
        };
        ToolPanel.AddButtonRaw(b);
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
