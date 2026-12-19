using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using DungeonMapper.Controls;
using DungeonMapper.Models;
using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// campaign-wide undo and redo: one timeline for every map, the pawn library,
// formations, object types, presets and the map list (Models/CampaignHistory.cs,
// Agent.md "Campaign Undo Design"). app settings and hotkeys stay out.
//  - CommitStep(name): a finished action on a map (the open one by default)
//  - CommitCampaignStep(name): an action on anything else, or on several maps
//  - NoteEdit(name): typing and color drags, one step after a short pause or
//    when the field is left (FlushEdit)
// undoing a step on another map, or one older than the undo_ask_minutes
// setting, asks first. players in a session have no undo.
public partial class MainWindow
{
    private readonly CampaignHistory _timeline = new();
    private DispatcherTimer? _editTimer;
    private string? _pendingEdit;
    // an old step was confirmed: no more age questions until the next commit
    private bool _ageConfirmed;
    private bool _undoAsking;
    private const int EditPauseMs = 800;

    private Dictionary<string, string> CaptureParts() =>
        CampaignParts.Capture(_project, ActiveLibrary, ActiveObjects, ActivePresets);

    private long UndoBudgetBytes => Math.Clamp(_settings.UndoMemoryMb, AppSettings.MinUndoMemoryMb, AppSettings.MaxUndoMemoryMb) * 1024L * 1024L;

    /// a fresh timeline at the campaign as it is (startup, load)
    private void ResetTimeline()
    {
        _editTimer?.Stop();
        _pendingEdit = null;
        _ageConfirmed = false;
        _timeline.MaxBytes = UndoBudgetBytes;
        _timeline.Initialize(CaptureParts());
        RefreshUndoLabels();
    }

    // the undo memory setting changed: drop old steps now if over
    private void ApplyUndoBudget()
    {
        _timeline.MaxBytes = UndoBudgetBytes;
        _timeline.Trim();
        RefreshUndoLabels();
    }

    // the settings row says what the budget holds now
    private void RefreshUndoMemoryHint()
    {
        double mb = _timeline.Bytes / (1024.0 * 1024.0);
        int steps = _timeline.StepCount;
        string per = steps > 1 ? $", about {Math.Max(1, (int)(UndoBudgetBytes / Math.Max(1.0, _timeline.Bytes / (double)steps)))} steps at this campaign's size" : "";
        // the description is the row's tooltip (MainWindow.Settings.cs), the live numbers stay on the row
        SetUndoMemoryHint.Text = $"now {steps - 1} undo steps in {mb:0.#} MB{per}.";
    }

    // menus and boxes showing map or campaign data that an undo may have
    // changed: the ones that rebuild do (above), the small ones built for one
    // item close
    private void RefreshOpenMenus()
    {
        if (ModalOverlay.IsVisible && _modalKind is "close-doors" or "delete-region" or "door-region" or "reveal-items" or "add-status")
        {
            ModalOverlay.IsVisible = false;
            _modalKind = null;
        }
    }

    private MapEntry? EntryOf(MapDocument doc) => _project.Maps.FirstOrDefault(m => ReferenceEquals(m.Doc, doc));
    // other maps the current action changed (a hero taken off another map),
    // so they are part of its step instead of a step of their own
    private readonly HashSet<MapDocument> _alsoTouched = new(ReferenceEqualityComparer.Instance);

    /// a finished action on one map (the open one unless given). changes
    /// elsewhere that nobody committed (a pending edit) go first as their own step
    private void CommitStep(string name, MapDocument? doc = null)
    {
        if (Joined) { _alsoTouched.Clear(); return; } // players have no undo
        _editTimer?.Stop();
        var keys = new HashSet<string>();
        foreach (var d in _alsoTouched.Append(doc ?? _doc))
        {
            // sight fog: what the heroes see now is revealed, in this step
            SightFog.Remember(d, ActiveLibrary, ActivePresets, _settings);
            if (EntryOf(d) is { } e) keys.Add(CampaignHistory.MapPart(e.Id));
        }
        _alsoTouched.Clear();
        string? pending = _pendingEdit;
        _pendingEdit = null;
        if (_timeline.Commit(name, CaptureParts(), keys.Contains, stray => pending ?? StrayName(stray)))
            _ageConfirmed = false;
        RefreshUndoLabels();
        NotifyPluginsMapChanged();
    }

    /// an action on the campaign: the library, presets, object types, the map
    /// list or several maps at once. everything that changed is the step
    private void CommitCampaignStep(string name)
    {
        if (Joined) return;
        FlushEdit();
        if (_timeline.Commit(name, CaptureParts())) _ageConfirmed = false;
        RefreshUndoLabels();
    }

    /// typing or dragging a color: the step is recorded after a short pause,
    /// when the field is left, or before any other step, undo or save
    private void NoteEdit(string name)
    {
        if (Joined) return;
        if (_pendingEdit is not null && _pendingEdit != name) FlushEdit();
        _pendingEdit = name;
        if (_editTimer is null)
        {
            _editTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(EditPauseMs) };
            _editTimer.Tick += (_, _) => FlushEdit();
        }
        _editTimer.Stop();
        _editTimer.Start();
    }

    private void FlushEdit()
    {
        _editTimer?.Stop();
        if (_pendingEdit is not { } name) return;
        _pendingEdit = null;
        if (_timeline.Commit(name, CaptureParts())) _ageConfirmed = false;
        RefreshUndoLabels();
    }

    // a name for changes nobody named, by what they touched
    private string StrayName(IReadOnlySet<string> keys)
    {
        var names = new List<string>();
        if (keys.Contains(CampaignHistory.MapListPart)) names.Add("map list");
        if (keys.Contains(CampaignHistory.LibraryPart)) names.Add("pawn library");
        if (keys.Contains(CampaignHistory.ObjectsPart)) names.Add("object types");
        if (keys.Contains(CampaignHistory.PresetsPart)) names.Add("presets");
        if (keys.Contains(CampaignHistory.PluginsPart)) names.Add("addon data");
        var maps = keys.Select(k => CampaignHistory.IsMapPart(k, out int id) ? _project.Maps.FirstOrDefault(m => m.Id == id)?.Name : null)
            .Where(n => n is not null).ToList();
        if (maps.Count == 1) names.Add(maps[0]!);
        else if (maps.Count > 1) names.Add($"{maps.Count} maps");
        return names.Count == 0 ? "edit" : "edit " + string.Join(", ", names);
    }

    // the Edit menu names the steps. underscores doubled so they are not
    // taken as access keys
    private void RefreshUndoLabels()
    {
        static string Esc(string s) => s.Replace("_", "__");
        MenuUndo.Header = _timeline.UndoStep is { } u ? $"_Undo: {Esc(u.Name)}" : "_Undo";
        MenuRedo.Header = _timeline.RedoStep is { } r ? $"_Redo: {Esc(r.Name)}" : "_Redo";
    }

    private async void DoUndo() => await StepAsync(undo: true);
    private async void DoRedo() => await StepAsync(undo: false);

    private async Task StepAsync(bool undo)
    {
        if (_undoAsking) return;
        string verb = undo ? "undo" : "redo";
        if (Joined) { SetStatus($"{verb} is the DM's in a session", StatusKind.Warning); return; }
        FlushPendingEdits();
        FlushEdit();
        var step = undo ? _timeline.UndoStep : _timeline.RedoStep;
        if (step is null) { SetStatus($"nothing to {verb}", StatusKind.Warning); return; }

        // a step on maps other than the open one, and an old step, ask first
        var maps = StepMaps(step);
        var activeEntry = _project.Maps[_project.ActiveIndex];
        MapEntry? jump = maps.Count > 0 && !maps.Contains(activeEntry) ? maps[0] : null;
        int minutes = (int)(DateTime.Now - step.Time).TotalMinutes;
        bool old = _settings.UndoAskMinutes > 0 && minutes >= _settings.UndoAskMinutes && !_ageConfirmed;
        if (jump is not null || old)
        {
            var lines = new List<string>();
            string Verb = undo ? "Undo" : "Redo";
            if (jump is not null) lines.Add($"{Verb} \"{step.Name}\" on map {jump.Name}?");
            if (old) lines.Add($"{Verb} changes from {minutes} minutes ago?");
            if (!await AskStep(Verb, lines)) { SetStatus($"{verb} cancelled", StatusKind.Warning); return; }
            if (old) _ageConfirmed = true;
        }

        var r = undo ? _timeline.Undo() : _timeline.Redo();
        if (r is not { } res) return;
        ApplyRestore(res.parts, res.changed);
        if (jump is not null && _project.Maps.IndexOf(jump) is int at and >= 0 && at != _project.ActiveIndex)
        {
            SwitchMap(at);
            _suppressMapSelect = true;
            MapList.SelectedIndex = at;
            _suppressMapSelect = false;
        }
        RefreshUndoLabels();
        SetStatus($"{(undo ? "Undo" : "Redo")}: {step.Name}");
    }

    // the maps a step changed that exist now
    private List<MapEntry> StepMaps(UndoStep step)
    {
        var list = new List<MapEntry>();
        foreach (var k in step.Changed)
            if (CampaignHistory.IsMapPart(k, out int id) && _project.Maps.FirstOrDefault(m => m.Id == id) is { } e)
                list.Add(e);
        return list;
    }

    // the confirm box: enter or the button goes ahead, esc or cancel does not
    private TaskCompletionSource<bool>? _askStep;
    private Task<bool> AskStep(string verb, List<string> lines)
    {
        CloseModals();
        Canvas.CancelMove();
        _undoAsking = true;
        var tcs = new TaskCompletionSource<bool>();
        _askStep = tcs;
        var body = new StackPanel { Spacing = 14, Margin = new(16, 12, 16, 16) };
        foreach (var l in lines)
            body.Children.Add(new TextBlock { Text = l, Classes = { "body" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var yes = Btn(verb.ToLowerInvariant(), primary: true);
        var cancel = Btn("cancel");
        yes.Click += (_, _) => AnswerStep(true);
        cancel.Click += (_, _) => AnswerStep(false);
        row.Children.Add(yes);
        row.Children.Add(cancel);
        body.Children.Add(row);
        ShowModal(420, 140 + 24 * lines.Count, $"{verb}?", null, body);
        _modalKind = "undo";
        yes.Focus();
        return tcs.Task;
    }

    private void AnswerStep(bool yes)
    {
        if (_modalKind == "undo")
        {
            ModalOverlay.IsVisible = false;
            _modalKind = null;
        }
        _undoAsking = false;
        var tcs = _askStep;
        _askStep = null;
        tcs?.TrySetResult(yes);
        FocusCanvas();
    }

    // puts a state back and brings every view in step: the map list, the
    // canvas, side panels, open menus. anything holding a type finds it again
    // by id or name
    private void ApplyRestore(IReadOnlyDictionary<string, string> parts, IReadOnlySet<string> changed)
    {
        var before = _doc;
        string? armedPawn = Canvas.ArmedPawn?.Id;
        string? doorSel = _doorSel?.Name;
        CampaignParts.Restore(parts, changed, _project, ActiveLibrary, ActiveObjects, ActivePresets);
        if (!ReferenceEquals(before, _doc))
        {
            // the open map went away (an added map undone): its selection and
            // clipboard went with it
            Canvas.ClearSelection();
            Canvas.ResetClipboard();
            Canvas.Document = _doc;
            Canvas.AutoFit();
        }
        if (armedPawn is not null) Canvas.ArmedPawn = ActiveLibrary.Find(armedPawn);
        if (doorSel is not null) _doorSel = ActivePresets.DoorTypes.FirstOrDefault(t => t.Name == doorSel);
        if (Canvas.ArmedObject is { } ao) Canvas.ArmedObject = ActiveObjects.Find(ao.Id);
        SyncCampaign();
        if (changed.Contains(CampaignHistory.LibraryPart) || changed.Contains(CampaignHistory.ObjectsPart))
            Canvas.InvalidateImageCache();
        if (changed.Contains(CampaignHistory.MapListPart))
        {
            _suppressMapSelect = true;
            RefreshMapList();
            MapList.SelectedIndex = _project.ActiveIndex;
            _suppressMapSelect = false;
            if (MapsOverlay.IsVisible) ShowMaps();
        }
        Canvas.Refresh();
        PawnViewsChanged();
        RefreshDoorPresets();
        RefreshMaps();
        RefreshToolInfo();
        RefreshOpenMenus();
        ReopenConfigView();
    }
}
