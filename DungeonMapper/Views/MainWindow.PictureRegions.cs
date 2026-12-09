using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DungeonMapper.Controls;
using DungeonMapper.Models;

namespace DungeonMapper.Views;

// a picture map's prepared regions (upgrade.md step 5b, user Dec 8): no list.
// A region is opened from the map (a click with the reveal tool's region
// shape, or the select tool on an empty spot) or changed from its right
// click menu. Its view: name, notes (DM only), the visible / hidden badge,
// reveal / hide, delete
public partial class MainWindow
{
    private void InitPictureRegions()
    {
        Canvas.PictureRegionRequested += ShowPictureRegionConfig;
    }

    private static string RegionShownText(RegionShown s) => s switch
    {
        RegionShown.Shown => "players see all of it",
        RegionShown.Partly => "players see part of it",
        _ => "players see none of it",
    };

    private void ShowPictureRegionConfig(RevealRegion region)
    {
        string id = region.Id;
        ToolPanel.ClearItem("prepared region");
        Canvas.SelectedPictureRegionId = id;
        Canvas.Refresh();
        var state = RegionState.Of(region, _doc.PictureReveal);

        void Changed(string status)
        {
            CommitStep(status);
            Canvas.Refresh();
            RefreshToolInfo();
            SetStatus(status);
            if (_doc.PictureRegions.Contains(region)) ShowPictureRegionConfig(region);
            FocusCanvas();
        }

        // the visible / hidden badge: shows the whole region, or hides it
        ToolPanel.SetBadge(state != RegionShown.Shown, () =>
        {
            bool show = RegionState.Of(region, _doc.PictureReveal) != RegionShown.Shown;
            _doc.PictureReveal.Add(region.ToOp(show ? RevealMode.Reveal : RevealMode.Hide));
            Changed($"{(show ? "revealed" : "hid")} {region.Name}");
        });

        // the name: one undo step when the edit ends (enter or focus leaving)
        string start = region.Name;
        TextBox? box = null;
        void NameDone()
        {
            if (!_doc.PictureRegions.Contains(region) || region.Name == start) return;
            if (region.Name.Length == 0) { region.Name = start; if (box is not null) box.Text = start; Canvas.Refresh(); return; }
            CommitStep($"rename region {start} to {region.Name}");
            start = region.Name;
        }
        box = ToolPanel.AddText("name", region.Name, t =>
        {
            if (box?.IsKeyboardFocusWithin != true) return;
            region.Name = t.Trim();
            Canvas.Refresh();
        }, onDone: NameDone);
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; FocusCanvas(); }
            else if (e.Key == Key.Escape) { e.Handled = true; region.Name = start; box.Text = start; Canvas.Refresh(); FocusCanvas(); }
        }, RoutingStrategies.Tunnel);

        // the DM's notes (user, Dec 8): enter starts a new line, one undo step
        // when the edit ends, esc puts back what was there. never sent to players
        string startNotes = region.Notes;
        TextBox? notesBox = null;
        void NotesDone()
        {
            if (!_doc.PictureRegions.Contains(region) || region.Notes == startNotes) return;
            CommitStep($"notes for region {region.Name}");
            startNotes = region.Notes;
        }
        notesBox = ToolPanel.AddText("notes (DM only)", region.Notes, t =>
        {
            if (notesBox?.IsKeyboardFocusWithin != true) return;
            region.Notes = t.Replace("\r\n", "\n");
        }, multiline: true, onDone: NotesDone);
        notesBox.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        notesBox.MinHeight = 60;
        notesBox.MaxHeight = 240;
        notesBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; region.Notes = startNotes; notesBox.Text = startNotes; FocusCanvas(); }
        }, RoutingStrategies.Tunnel);
        if (notesBox.Parent is Panel notesField)
            notesField.Children.Add(new TextBlock { Text = "players never see these.", Classes = { "hint" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap });

        ToolPanel.AddInfo(RegionShownText(state));
        AddActions(
            ("reveal", false, () => { _doc.PictureReveal.Add(region.ToOp(RevealMode.Reveal)); Changed($"revealed {region.Name}"); }),
            ("hide", false, () => { _doc.PictureReveal.Add(region.ToOp(RevealMode.Hide)); Changed($"hid {region.Name}"); }),
            ("back", false, () => { Canvas.SelectedPictureRegionId = null; BackToToolView(); Canvas.Refresh(); FocusCanvas(); }),
            ("delete", true, () => DeletePictureRegion(region)));
        ToolPanel.AddHint("delete removes the outline only: what players see stays as it is.");

        SetReopen(() =>
        {
            if (_doc.PictureRegions.FirstOrDefault(r => r.Id == id) is { } again) ShowPictureRegionConfig(again);
            else { Canvas.SelectedPictureRegionId = null; BackToToolView(); }
        });
        // a rename still being typed is its own undo step before an undo runs
        _flushConfig = () => { NameDone(); NotesDone(); };
    }

    private void DeletePictureRegion(RevealRegion region)
    {
        if (!_doc.PictureRegions.Remove(region)) return;
        if (Canvas.SelectedPictureRegionId == region.Id) Canvas.SelectedPictureRegionId = null;
        if (ToolPanel.ItemView) BackToToolView();
        MenuCommit($"region {region.Name} deleted");
    }

    /// the right click menu of a prepared region
    private List<Control> PictureRegionMenu(RevealRegion region)
    {
        var state = RegionState.Of(region, _doc.PictureReveal);
        return new List<Control>
        {
            MenuLabel(region.Name),
            MenuAction("edit...", () => ShowPictureRegionConfig(region)),
            MenuAction("reveal", () => Canvas.ApplyPictureRegion(region, true), state != RegionShown.Shown),
            MenuAction("hide", () => Canvas.ApplyPictureRegion(region, false), state != RegionShown.Hidden),
            new Separator(),
            MenuAction("delete", () => DeletePictureRegion(region)),
        };
    }
}
