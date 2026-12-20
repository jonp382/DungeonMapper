using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Reactive;
using Avalonia.Styling;
using DungeonMapper.Controls;
using DungeonMapper.Models;

using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

public partial class MainWindow : Window
{
    private MapProject _project = new();
    private MapDocument _doc => _project.Active;
    // undo and redo are campaign-wide: Views/MainWindow.Undo.cs

    // removes a hero from every map but keep. the maps that lose it are part
    // of the placing action's undo step (_alsoTouched). returns one removed
    // copy, null when there was none
    private Pawn? TakeHeroFromMapsExcept(MapDocument keep, string id)
    {
        Pawn? taken = null;
        foreach (var m in _project.Maps)
        {
            if (m.Doc == keep) continue;
            var cells = m.Doc.Pawns.Where(kv => kv.Value.TemplateId == id).Select(kv => kv.Key).ToList();
            if (cells.Count == 0) continue;
            foreach (var c in cells) { taken ??= m.Doc.Pawns[c]; m.Doc.Pawns.Remove(c); }
            _alsoTouched.Add(m.Doc);
        }
        return taken;
    }
    private readonly AppSettings _settings = AppSettings.Load();
    // per-project pawn library: each project file carries its own library
    // (embedded "pawn_library" field, v3), keyed by project reference. (undo
    // is one campaign-wide timeline: CampaignHistory.) there is NO global library: a project's library starts
    // empty and its embedded templates are appended on load (fresh ids for
    // collisions), remapping the loaded pawns' ids. template edits persist with
    // the project file (Ctrl+S / autosave), not to any global file.
    private readonly Dictionary<MapProject, PawnLibrary> _libraries = new();
    private PawnLibrary ActiveLibrary => LibraryFor(_project);
    // the object types of each campaign, keyed like the pawn libraries
    private readonly Dictionary<MapProject, ObjectLibrary> _objectLibraries = new();
    private ObjectLibrary ActiveObjects => ObjectsFor(_project);
    private ObjectLibrary ObjectsFor(MapProject p)
    {
        if (!_objectLibraries.TryGetValue(p, out var lib)) _objectLibraries[p] = lib = new ObjectLibrary();
        return lib;
    }
    private PawnLibrary LibraryFor(MapProject p)
    {
        if (!_libraries.TryGetValue(p, out var lib))
        {
            lib = new PawnLibrary();
            _libraries[p] = lib;
        }
        return lib;
    }
    // door presets, pawn statuses and affiliation colors of each campaign,
    // keyed like the libraries. they persist with the campaign file. a
    // campaign without its own (a new one, or a file from before they moved
    // into the campaign) gets the built-in starters.
    private readonly Dictionary<MapProject, CampaignPresets> _presets = new();
    private CampaignPresets ActivePresets => PresetsFor(_project);
    private CampaignPresets PresetsFor(MapProject p)
    {
        if (!_presets.TryGetValue(p, out var pr))
        {
            pr = CampaignPresets.Default();
            _presets[p] = pr;
        }
        return pr;
    }
    // hands the open campaign's library and presets to the canvas. a default
    // door type the campaign lacks goes back to standard.
    private void SyncCampaign()
    {
        Canvas.Library = ActiveLibrary;
        Canvas.Presets = ActivePresets;
        Canvas.ObjectTypes = ActiveObjects;
        if (Canvas.ArmedObject is { } armed && ActiveObjects.Find(armed.Id) != armed) Canvas.ArmedObject = null;
        if (!ActivePresets.DoorTypes.Any(t => t.Name == Canvas.DefaultDoorType))
            Canvas.DefaultDoorType = CampaignPresets.StandardDoor;
    }
    // settings dirty flag: fields mutate live, the json write flushes once at
    // modal close / tool switch / menu open / autosave tick (avoids hundreds of
    // writes during color-wheel drags)
    private bool _settingsDirty;
    // the file the current map was loaded from / saved to; Ctrl+S saves over it.
    // null for a brand-new map (picker default maps/, then set after first save).
    private string? _currentMapPath;
    private Avalonia.Threading.DispatcherTimer? _autosaveTimer;
    private DateTime _lastAutosave = DateTime.MinValue;

    public MainWindow()
    {
        InitializeComponent();

        Canvas.Document = _doc;
        Canvas.Settings = _settings;
        ImageStore.Folder = _settings.ImagesFolder;
        // the door presets, statuses and affiliations used to live in
        // settings.json. the first start after they moved into the campaign
        // seeds the campaign it opens with them. settings.json drops them the
        // next time it is written.
        if (AppSettings.LegacyPresets() is { } legacy)
            _presets[_project] = CampaignPresets.ForCampaign(legacy);
        SyncCampaign();
        ResetTimeline(); // the undo timeline starts at the campaign as opened
        // a click anywhere ends a typing or color step before what it starts
        AddHandler(PointerPressedEvent, (_, _) => FlushEdit(), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        // hotbar icons. tools without a png yet get a drawn placeholder.
        SetIcon(ToolSelect, PngIcon("DMSelect"));
        SetIcon(ToolRoom, PngIcon("DMRoom2"));
        SetIcon(ToolFloor, PngIcon("DMFloor"));
        SetIcon(ToolWall, PngIcon("DMWall"));
        SetIcon(ToolPolygon, PngIcon("DMPolygon"));
        SetIcon(ToolDoor, PngIcon("DMDoor"));
        SetIcon(ToolStair, PngIcon("DMStairs"));
        SetIcon(ToolLabel, PngIcon("DMLabel"));
        SetIcon(ToolPawn, PngIcon("DMPawn"));
        // no png for objects yet: a drawn rounded block
        SetIcon(ToolObject, new Border
        {
            Width = 18, Height = 14, CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.FromRgb(140, 140, 150)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(216, 216, 224)), BorderThickness = new Thickness(1.5),
        });
        // no png for images yet: a drawn picture frame with a mountain and sun
        SetIcon(ToolImage, new Avalonia.Controls.Shapes.Path
        {
            Width = 20, Height = 20, Stretch = Stretch.None,
            Data = Geometry.Parse("M2,4 L18,4 L18,16 L2,16 Z M3,15 L8,9 L11,12 L13,10 L17,15 M13.5,6.5 A1.5,1.5 0 1 1 13.49,6.5 Z"),
            Stroke = new SolidColorBrush(Color.FromRgb(216, 216, 224)), StrokeThickness = 1.6,
            StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
        });
        SetIcon(ToolErase, PngIcon("DMErase"));
        // no png for the grid tool yet: a drawn # inside a frame
        SetIcon(ToolGrid, new Avalonia.Controls.Shapes.Path
        {
            Width = 20, Height = 20, Stretch = Stretch.None,
            Data = Geometry.Parse("M3,3 L17,3 L17,17 L3,17 Z M7.7,3 L7.7,17 M12.3,3 L12.3,17 M3,7.7 L17,7.7 M3,12.3 L17,12.3"),
            Stroke = new SolidColorBrush(Color.FromRgb(216, 216, 224)), StrokeThickness = 1.6,
            StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
        });
        // no png for measure yet: a drawn ruler line with end ticks
        SetIcon(ToolMeasure, new Avalonia.Controls.Shapes.Path
        {
            Width = 20, Height = 20, Stretch = Stretch.None,
            Data = Geometry.Parse("M4,16 L16,4 M2,14 L6,18 M14,2 L18,6 M8,10 L10,12 M11,7 L13,9"),
            Stroke = new SolidColorBrush(Color.FromRgb(216, 216, 224)), StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
        });
        // no png for sight yet: an eye with sight lines fanning out
        SetIcon(ToolSight, new Avalonia.Controls.Shapes.Path
        {
            Width = 20, Height = 20, Stretch = Stretch.None,
            Data = Geometry.Parse("M2,10 Q6,5 10,10 Q6,15 2,10 Z M12,10 L18,10 M12,7.5 L17,4 M12,12.5 L17,16"),
            Stroke = new SolidColorBrush(Color.FromRgb(216, 216, 224)), StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
        });
        // no png for reveal yet: a drawn eye with a slash (show / hide for players)
        SetIcon(ToolReveal, new Avalonia.Controls.Shapes.Path
        {
            Width = 20, Height = 20, Stretch = Stretch.None,
            Data = Geometry.Parse("M2,10 Q10,2 18,10 Q10,18 2,10 Z M10,7.5 A2.5,2.5 0 1 1 9.99,7.5 Z M3,17 L17,3"),
            Stroke = new SolidColorBrush(Color.FromRgb(236, 90, 220)), StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
        });
        SetIcon(BtnManageMaps, PngIcon("DMMaps", 18));
        ApplyToolbar(); // the tool buttons' size from the settings
        ToolTip.SetTip(BtnManageMaps, "Manage maps");
        ToolTip.SetTip(MapList, "Switch map");
        RefreshToolLabels();

        // map list (item 8)
        RefreshMapList();
        MapList.SelectionChanged += (_, _) =>
        {
            if (_suppressMapSelect) return;
            int idx = MapList.SelectedIndex;
            if (idx >= 0 && idx != _project.ActiveIndex) SwitchMap(idx);
        };

        // Tool buttons
        ToolSelect.Click += (_, _) => SetTool(ToolMode.Select);
        ToolRoom.Click += (_, _) => SetTool(ToolMode.Room);
        ToolFloor.Click += (_, _) => SetTool(ToolMode.Floor);
        ToolWall.Click += (_, _) => SetTool(ToolMode.Wall);
        ToolDoor.Click += (_, _) => SetTool(ToolMode.Door);
        ToolStair.Click += (_, _) => SetTool(ToolMode.Stair);
        ToolLabel.Click += (_, _) => SetTool(ToolMode.Label);
        ToolErase.Click += (_, _) => SetTool(ToolMode.Erase);
        ToolPawn.Click += (_, _) => SetTool(ToolMode.Pawn);
        ToolObject.Click += (_, _) => SetTool(ToolMode.Object);
        ToolImage.Click += (_, _) => SetTool(ToolMode.Image);
        ToolPolygon.Click += (_, _) => SetTool(ToolMode.Polygon);
        ToolMeasure.Click += (_, _) => SetTool(ToolMode.Measure);
        ToolSight.Click += (_, _) => SetTool(ToolMode.Sight);
        ToolReveal.Click += (_, _) => SetTool(ToolMode.Reveal);
        // right-click: the reveal view in every tool (session only)
        ToolReveal.ContextRequested += (_, e) => { SetRevealView(!Canvas.RevealView); e.Handled = true; };
        ToolGrid.Click += (_, _) => SetTool(ToolMode.Grid);
        Canvas.GridChanged += () => { if (Canvas.Mode == ToolMode.Grid) BuildGridPanel(); };


        // file and manage menus
        MenuSave.Icon = MenuIcon("DMSave");
        MenuLoad.Icon = MenuIcon("DMOpen");
        MenuSettings.Icon = MenuIcon("DMSettings");
        MenuDoorPresets.Icon = MenuIcon("DMDoor");
        MenuUndo.Icon = MenuIcon("DMUndo");
        MenuRedo.Icon = MenuIcon("DMRedo");
        MenuFit.Icon = MenuIcon("DMFit");
        MenuMaps.Icon = MenuIcon("DMMaps");
        MenuPawns.Icon = MenuIcon("DMPawn");
        MenuHotkeys.Icon = MenuIcon("DMHotkeys");
        MenuUndo.Click += (_, _) => DoUndo();
        MenuRedo.Click += (_, _) => DoRedo();
        MenuFit.Click += (_, _) => Canvas.AutoFit(animate: true);
        MenuPlayerPreview.Click += (_, _) => SetPlayerPreview(!Canvas.PlayerPreview);
        MenuHostPlays.Click += (_, _) => SetHostPlays(!HostPlays);
        MenuSave.Click += (_, _) => SaveCurrent();
        MenuSaveAs.Click += (_, _) => SaveMap();
        MenuLoad.Click += (_, _) => LoadMap();
        MenuLoadLast.Click += (_, _) => { if (LastCampaignPath() is { } p) LoadCampaignFrom(p); };
        MenuFile.SubmenuOpened += (_, _) => RefreshLastCampaign();
        RefreshLastCampaign();
        MenuImportMaps.Click += (_, _) => ImportMaps();
        MenuExportMap.Click += (_, _) => ExportMap(_project.Maps[_project.ActiveIndex]);
        MenuMaps.Click += (_, _) => { CloseModals(); ShowMaps(); };
        MenuSettings.Click += (_, _) => { CloseModals(); ShowSettings(); };
        MenuPawns.Click += (_, _) => { CloseModals(); ShowPawnManagement(); };
        MenuObjects.Click += (_, _) => { CloseModals(); ShowObjectManagement(); };
        MenuReveal.Click += (_, _) => { CloseModals(); ShowRevealManagement(); };
        MenuDoorPresets.Click += (_, _) => { CloseModals(); ShowDoorPresets(); };
        MenuHotkeys.Click += (_, _) => { CloseModals(); ShowHotkeys(); };

        // settings, door presets and hotkeys modal popups
        InitSettings();
        InitMeasure();
        InitSight();
        InitReveal();
        InitSession();
        InitDoorPresets();
        InitHotkeys();
        InitMaps();
        InitModal();

        // autosave: ticks every minute; writes to maps/autosaves when the
        // configured interval has elapsed (0 = off). Flushes pending settings.
        _autosaveTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _autosaveTimer.Tick += (_, _) =>
        {
            FlushSettings();
            if (_settings.AutosaveMinutes <= 0) return;
            if ((DateTime.Now - _lastAutosave).TotalMinutes < _settings.AutosaveMinutes) return;
            RunAutosave(); // skips when nothing changed since the last autosave or save
        };
        _autosaveTimer.Start();
        // old autosaves past the keep setting go at start too (off the ui thread)
        int keepAutosaves = _settings.AutosaveKeep;
        _ = System.Threading.Tasks.Task.Run(() => MapFile.PruneAutosaves(AutosaveDir, keepAutosaves));

        Canvas.ActionCompleted += name =>
        {
            CommitStep(name);
            RefreshMaps();
            RefreshToolInfo();
        };
        Canvas.DoorConfigRequested += d => ShowDoorConfig(d);
        Canvas.StairConfigRequested += s => ShowStairConfig(s);
        Canvas.LabelConfigRequested += l => ShowLabelConfig(l);
        // rebuild so the size box and the reopen spot follow the new range
        Canvas.LabelResized += l => { if (Canvas.SelectedLabel == l) ShowLabelConfig(l); };
        Canvas.LabelEditRequested += l => BeginLabelEdit(l);
        Canvas.ViewChanged += PlaceLabelEditor;
        Canvas.PawnConfigRequested += p => { if (RealPawn(p) is { } real) ShowPawnInfo(real); };
        Canvas.ObjectConfigRequested += o => ShowObjectInfo(o);
        InitContextMenus();
        MenuHelpArticle.Click += async (_, _) => await OpenHelpArticle();
        MenuAbout.Click += (_, _) => { CloseModals(); ShowAbout(); };
        InitUpdates();
        ToggleBuildTools.Click += (_, _) => { _settings.BuildToolsFolded = !_settings.BuildToolsFolded; SettingChanged(); ShowBuildTools(); FocusCanvas(); };
        ShowBuildTools();
        // the item being edited is ringed on the map; any new view drops it
        ToolPanel.Cleared += () => Canvas.ClearHighlight();
        // an item's view links back to the tool's view ("← door tool")
        ToolPanel.BackLink = () => ($"{Canvas.Mode.ToString().ToLowerInvariant()} tool", () => { BackToToolView(); FocusCanvas(); });
        // a click on nothing: an open item's view goes back to the tool's
        Canvas.NothingClicked += () => { if (ToolPanel.ItemView) BackToToolView(); };
        Canvas.FormationDeployed += () => { PawnViewsChanged(); RefreshMaps(); };
        Canvas.ObjectsChanged += () => { RefreshObjectPanel(); RefreshObjectManager(); };
        Canvas.ImageConfigRequested += im => ShowImageConfig(im);
        InitPictureRegions();
        InitHideUi();
        Canvas.ImagesChanged += () => { if (_imageViewId is null) RefreshImagePanel(); };
        // a picture finished loading: thumbnails and "missing" lines follow
        Canvas.ImagesLoaded += () => RefreshImagePanel();
        Canvas.PawnPlaced += id =>
        {
            ActiveLibrary.NoteRecent(id);
            PawnViewsChanged();
            RefreshDoorPresets();
            RefreshMaps();
            RefreshToolInfo();
        };
        Canvas.TakeHeroFromOtherMaps = id => TakeHeroFromMapsExcept(_doc, id);
        Canvas.StatusMessage += msg => SetStatus(msg, Canvas.LastStatusKind);

        // a panel button click counts as a cancel of an armed move: the ghost is
        // disarmed, rotation resets, and hotkeys are restored. the hook fires
        // before the button's own action (see ToolPanel.AddButton).
        ToolPanel.ButtonHook = () => { Canvas.CancelMove(); Canvas.Refresh(); FocusCanvas(); };

        SetTool(ToolMode.Room);
        Canvas.Refresh();
        MarkSaved(); // the empty starting campaign has nothing to save
        InitPlugins(); // last: a plugin starts with the window ready
        StartFrameBench(); // DM_FRAMEBENCH=1 only
    }

    // shift up: a press drags again (the map's move cursor comes back)
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key is Key.LeftShift or Key.RightShift) Canvas.RefreshCursor(false);
        base.OnKeyUp(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // typing in a field (label text, rename, settings, dropdowns) must not
        // trigger tool hotkeys
        if (IsTyping()) { base.OnKeyDown(e); return; }
        if (e.Key is Key.LeftShift or Key.RightShift) Canvas.RefreshCursor(true);
        // F9: Avalonia's frame rate overlay (frames a second and frame times),
        // to check how smooth zooming and panning run on this machine
        if (e.Key == Key.F9 && e.KeyModifiers == KeyModifiers.None)
        {
            RendererDiagnostics.DebugOverlays ^= Avalonia.Rendering.RendererDebugOverlays.Fps;
            e.Handled = true; return;
        }
        if ((Canvas.PlayerPreview || HostPlays) && PreviewKey(e)) { e.Handled = true; return; }
        if (_client is not null && PlayerKey(e)) { e.Handled = true; return; }

        if (e.KeyModifiers == KeyModifiers.Control)
        {
            switch (e.Key)
            {
                case Key.S: SaveCurrent(); e.Handled = true; return; // Ctrl+S: save over the current map
                case Key.Z: DoUndo(); e.Handled = true; return;
                case Key.Y: DoRedo(); e.Handled = true; return;
                case Key.C: Canvas.CopySelection(); Canvas.Refresh(); e.Handled = true; return;
                case Key.V: Canvas.PasteAtCursor(); Canvas.Refresh(); e.Handled = true; return;
                case Key.X: Canvas.CutSelection(); Canvas.Refresh(); e.Handled = true; return;
                case Key.F: FocusPawnSearch(); e.Handled = true; return;
            }
        }
        else if (e.Key == Key.Delete)
        {
            // hotkeys are disabled while a move is armed and not yet placed
            if (Canvas.HotkeysDisabled || ModalOverlay.IsVisible) { e.Handled = true; return; }
            DeleteKey((e.KeyModifiers & KeyModifiers.Shift) != 0);
            e.Handled = true; return;
        }
        else if (e.Key == Key.Enter && Canvas.PicturePolygonOpen && !IsTyping())
        {
            Canvas.FinishPicturePolygon(); e.Handled = true; return;
        }
        else if (e.Key == Key.Back && Canvas.PicturePolygonOpen && !IsTyping())
        {
            Canvas.PicturePolygonBack(); e.Handled = true; return;
        }
        else if (e.Key == Key.Enter && Canvas.Mode == ToolMode.Polygon && !IsTyping())
        {
            // Enter closes the polygon by appending the first vertex
            Canvas.ClosePolygon(); Canvas.Refresh(); e.Handled = true; return;
        }
        else if (e.Key == Key.Escape)
        {
            // esc on the exit prompt is cancel, never no
            if (ModalOverlay.IsVisible && _modalKind == "exit") { CloseExitPrompt(); e.Handled = true; return; }
            if (ModalOverlay.IsVisible && _modalKind == "undo") { AnswerStep(false); e.Handled = true; return; }
            if (ModalOverlay.IsVisible && _modalKind is "close-doors" or "add-status" or "delete-region" or "door-region" or "reveal-items" or "about" or "updates") { CloseModals(); FocusCanvas(); e.Handled = true; return; }
            if (ModalOverlay.IsVisible && _modalKind is "host" or "join") { CloseModals(); FocusCanvas(); e.Handled = true; return; }
            if (ModalOverlay.IsVisible && _modalKind == "objects") { CloseManage(); e.Handled = true; return; }
            if (ModalOverlay.IsVisible && _modalKind == "reveal-manage") { CloseRevealManage(); e.Handled = true; return; }
            if (DoorPresetsOverlay.IsVisible) { CloseDoorPresets(); e.Handled = true; return; }
            if (ModalOverlay.IsVisible && _modalKind == "preset-import" && _presetImportBack is { } back) { back(); e.Handled = true; return; }
            if (SettingsOverlay.IsVisible && !string.IsNullOrEmpty(SettingsSearch.Text)) { SettingsSearch.Text = ""; e.Handled = true; return; }
            if (SettingsOverlay.IsVisible) { CloseSettings(); e.Handled = true; return; }
            // a formation capture or an armed formation goes first
            if (Canvas.CancelGrid()) { e.Handled = true; return; }
            if (Canvas.CancelPictureReveal()) { SetStatus("shape cancelled"); e.Handled = true; return; }
            if (Canvas.PickingArea) { Canvas.CancelAreaPick(); SetStatus("formation capture cancelled"); e.Handled = true; return; }
            if (Canvas.FormationArmed) { Canvas.CancelFormation(); SetStatus("deploy cancelled"); e.Handled = true; return; }
            // Escape cancels an armed move (disarm ghost, reset rotation, restore
            // hotkeys) and discards polygon vertices.
            if (Canvas.MoveArmed) { Canvas.CancelMove(); Canvas.Refresh(); e.Handled = true; return; }
            // the maps panel is not modal, so an armed move is cancelled first
            if (MapsOverlay.IsVisible) { CloseMaps(); e.Handled = true; return; }
            if (Canvas.Mode == ToolMode.Polygon && !IsTyping())
            { Canvas.CancelPolygon(); Canvas.Refresh(); e.Handled = true; return; }
            if (Canvas.Mode == ToolMode.Wall && !IsTyping())
            { Canvas.CancelLine(); Canvas.Refresh(); e.Handled = true; return; }
            if (Canvas.Mode == ToolMode.Measure && Canvas.HasMeasure && !IsTyping())
            { Canvas.ClearMeasure(); e.Handled = true; return; }
            if (Canvas.Mode == ToolMode.Sight && Canvas.HasSight && !IsTyping())
            { Canvas.ClearSight(); e.Handled = true; return; }
        }
        else if (e.Key == Key.R && Canvas.FormationArmed && !IsTyping())
        {
            // R turns an armed formation clockwise, Shift+R counterclockwise
            Canvas.RotateFormation(e.KeyModifiers == KeyModifiers.Shift ? 1 : -1);
            e.Handled = true; return;
        }
        else if (e.Key == Key.R && Canvas.CanRotate && !IsTyping())
        {
            // R rotates the armed snapshot clockwise, Shift+R counterclockwise.
            // Only fires when a snapshot is armed in Move/Select mode; otherwise
            // R falls through to the Room tool hotkey.
            Canvas.RotateRegion(e.KeyModifiers == KeyModifiers.Shift ? 1 : -1);
            Canvas.Refresh(); e.Handled = true; return;
        }
        else if (e.KeyModifiers == KeyModifiers.None)
        {
            // zoom to fit only changes the view, so it works while a move is armed.
            // ctrl+z never gets here, the ctrl branch above handles it.
            if (Enum.TryParse<Key>(_settings.ToolHotkeys.GetValueOrDefault(AppSettings.FitHotkey, ""), out var fit) && fit == e.Key)
            { Canvas.AutoFit(animate: true); e.Handled = true; return; }
            if (IsPingKey(e.Key)) { DoPing(); e.Handled = true; return; }
            if (!Canvas.HotkeysDisabled && AddonHotkeyPressed(e.Key)) { e.Handled = true; return; }
            if (!Canvas.HotkeysDisabled
                && Enum.TryParse<Key>(_settings.ToolHotkeys.GetValueOrDefault(AppSettings.FormationHotkey, ""), out var form) && form == e.Key)
            { DeployLastFormation(); e.Handled = true; return; }
            // tool hotkeys from the configurable table (item 7). disabled while a
            // move is armed and not yet placed.
            if (!Canvas.HotkeysDisabled)
                foreach (var (modeName, keyName) in _settings.ToolHotkeys)
                {
                    if (Enum.TryParse<Key>(keyName, out var k) && k == e.Key)
                    {
                        if (Enum.TryParse<ToolMode>(modeName, out var mode))
                        {
                            SetTool(mode);
                            e.Handled = true;
                            return;
                        }
                    }
                }
        }
        base.OnKeyDown(e);
    }

    // True when keyboard focus sits in a text field - typing there must not
    // fire tool hotkeys. ComboBox/CheckBox focus is NOT guarded: clicking a
    // checkbox (e.g. paste ghost toggle) leaves focus on it, and Ctrl+V /
    // hotkeys must still work. Ctrl+ shortcuts are never blocked.
    private bool IsTyping()
    {
        var f = this.FocusManager.GetFocusedElement();
        return f is TextBox;
    }

    // Returns keyboard focus to the canvas after toolbar/panel interactions.
    // A ComboBox, ScrollBar, or CheckBox that keeps focus consumes Ctrl+V and
    // tool-letter keys (type-ahead), so hotkeys stop working until the canvas
    // is refocused. The canvas is Focusable, so this restores the hotkeys.
    private void FocusCanvas()
    {
        Canvas.Focus();
    }

    // "Tool (K)" tooltip from the configurable hotkey table
    private void LabelTool(Button b, string modeName)
    {
        // the wording lives in Assets/tool_text.json; the tool's name if it has none
        var tip = ToolText.Get(modeName.ToLowerInvariant(), "tooltip", ToolHotkeyLabel(modeName));
        ToolTip.SetTip(b, tip.Length > 0 ? tip : modeName);
    }

    /// a tool's hotkey as shown to people ("D", "\\"), "" when it has none
    private string ToolHotkeyLabel(string modeName) =>
        _settings.ToolHotkeys.TryGetValue(modeName, out var k) && k.Length > 0 ? AppSettings.HotkeyLabel(k) : "";

    /// a tool's side panel hint from Assets/tool_text.json (variant: a
    /// joined player's or another mode's, falling back to the plain hint);
    /// nothing when the file has none
    private void AddToolHint(ToolMode mode, string? variant = null)
    {
        string tool = mode.ToString().ToLowerInvariant();
        string field = variant is not null && ToolText.Has(tool, variant) ? variant : "hint";
        var text = ToolText.Get(tool, field, ToolHotkeyLabel(mode.ToString()));
        if (text.Length > 0) ToolPanel.AddHint(text);
    }

    // re-tooltip all tool buttons, also after a hotkey edit
    private void RefreshToolLabels()
    {
        LabelTool(ToolSelect, "Select");
        LabelTool(ToolRoom, "Room");
        LabelTool(ToolFloor, "Floor");
        LabelTool(ToolWall, "Wall");
        LabelTool(ToolDoor, "Door");
        LabelTool(ToolStair, "Stair");
        LabelTool(ToolLabel, "Label");
        LabelTool(ToolErase, "Erase");
        LabelTool(ToolPawn, "Pawn");
        LabelTool(ToolPolygon, "Polygon");
        LabelTool(ToolObject, "Object");
        LabelTool(ToolImage, "Image");
        LabelTool(ToolMeasure, "Measure");
        LabelTool(ToolSight, "Sight");
        LabelTool(ToolReveal, "Reveal");
        LabelTool(ToolGrid, "Grid");
        // the view menu shows the zoom to fit letter, display only
        MenuFit.InputGesture = Enum.TryParse<Key>(_settings.ToolHotkeys.GetValueOrDefault(AppSettings.FitHotkey, ""), out var fit)
            ? new KeyGesture(fit) : null;
    }

    private Button ToolButton(ToolMode mode) => mode switch
    {
        ToolMode.Select => ToolSelect,
        ToolMode.Room => ToolRoom,
        ToolMode.Floor => ToolFloor,
        ToolMode.Wall => ToolWall,
        ToolMode.Door => ToolDoor,
        ToolMode.Stair => ToolStair,
        ToolMode.Label => ToolLabel,
        ToolMode.Erase => ToolErase,
        ToolMode.Pawn => ToolPawn,
        ToolMode.Object => ToolObject,
        ToolMode.Image => ToolImage,
        ToolMode.Measure => ToolMeasure,
        ToolMode.Sight => ToolSight,
        ToolMode.Reveal => ToolReveal,
        ToolMode.Grid => ToolGrid,
        _ => ToolPolygon,
    };

    // the asset pngs are 1080px, decode them small once and share them
    private static readonly Dictionary<string, Avalonia.Media.Imaging.Bitmap> _iconCache = new();
    private static Avalonia.Media.Imaging.Bitmap IconBitmap(string name)
    {
        if (_iconCache.TryGetValue(name, out var bmp)) return bmp;
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri($"avares://DungeonMapper/Assets/{name}.png"));
        bmp = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(stream, 64, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        _iconCache[name] = bmp;
        return bmp;
    }

    private static Control PngIcon(string name, double size = 22)
    {
        var img = new Image { Source = IconBitmap(name), Width = size, Height = size };
        RenderOptions.SetBitmapInterpolationMode(img, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        return img;
    }

    private static Control MenuIcon(string name) => PngIcon(name, 16);

    private static void SetIcon(Button b, Control icon) => b.Content = icon;

    // ---- toolbar size (user, Dec 5) ----
    // the tool buttons along the top are ToolbarButtonSize square (the 38 px
    // they were designed at scales their icons and the group dividers); the
    // bar is at least ToolbarHeight tall and grows to fit
    public const double ToolbarDesignSize = 38;

    private void ApplyToolbar()
    {
        double size = Math.Clamp(_settings.ToolbarButtonSize, AppSettings.MinToolbarButtonSize, AppSettings.MaxToolbarButtonSize);
        double k = size / ToolbarDesignSize;
        Hotbar.MinHeight = Math.Clamp(_settings.ToolbarHeight, AppSettings.MinToolbarHeight, AppSettings.MaxToolbarHeight) + Hotbar.BorderThickness.Bottom;
        foreach (var c in HotbarTools.GetLogicalDescendants().OfType<Control>())
        {
            if (c is Button { Classes: var cl } b && cl.Contains("hot"))
            {
                b.Height = size;
                if (!cl.Contains("fold")) b.Width = size;
                if (b.Content is Control icon)
                {
                    icon.RenderTransformOrigin = RelativePoint.Center;
                    icon.RenderTransform = k == 1 ? null : new ScaleTransform(k, k);
                }
                else b.FontSize = 11 * k; // the fold arrow
            }
            else if (c is Border { Classes: var bl } sep && bl.Contains("sep")) sep.Height = 24 * k;
        }
    }

    // the popups share the space over the map, only one shows at a time
    /// the build group shown or folded behind its arrow (settings)
    private void ShowBuildTools()
    {
        bool folded = _settings.BuildToolsFolded;
        BuildTools.IsVisible = !folded;
        ToggleBuildTools.Content = folded ? "▸" : "◂";
        ToolTip.SetTip(ToggleBuildTools, folded ? "show the map building tools" : "fold the map building tools away (their hotkeys still work)");
    }

    private void CloseModals()
    {
        FlushSettings();
        if (_modalKind == "undo") AnswerStep(false);
        if (_modalKind == "join") StopBrowsing();
        if (_modalKind == "updates") _updateCts?.Cancel();
        if (_modalKind == "reveal-items" && _revealItemsCancel is { } revealCancel) { _revealItemsCancel = null; revealCancel(); }
        ModalOverlay.IsVisible = false;
        _modalKind = null;
        _presetImportBack = null;
        SettingsOverlay.IsVisible = false;
        DoorPresetsOverlay.IsVisible = false;
        FinishMapRename(true);
        MapsOverlay.IsVisible = false;
    }

    private void SetTool(ToolMode mode)
    {
        if (ToolHidden(mode))
        {
            SetStatus($"the {HotkeyName(mode.ToString())} tool is switched off for picture maps (settings, picture map)", StatusKind.Warning);
            return;
        }
        FlushSettings(); // switching tools flushes pending settings changes
        SetPlayerPreview(false); // a tool means editing again
        if (!PlayTool(mode)) SetHostPlays(false); // and so does a DM tool
        // switching tools counts as a cancel of an armed move: the ghost is
        // disarmed, rotation resets, and hotkeys are restored.
        Canvas.CancelMove();
        Canvas.CancelFormation();
        Canvas.CancelAreaPick();
        Canvas.Mode = mode;
        Canvas.RefreshCursor(false);
        foreach (var m in Enum.GetValues<ToolMode>())
            ToolButton(m).Classes.Set("active", m == mode);
        // re-selecting a tool resets the armed pawn template: the user expects
        // clicking the pawn tool again to clear a stale selection.
        Canvas.ArmedPawn = null;
        Canvas.ArmedObject = null;
        Canvas.ArmedImage = null;
        Canvas.CancelLine(); // a half-dragged line ghost must not survive a tool switch
        Canvas.ClearMeasure(); // a measurement lasts until a tool switch
        Canvas.ClearSight(); // line of sight lasts until a tool switch
        Canvas.CancelGrid();
        Canvas.ResetReveal();
        SetStatus(ToolText.Get(mode.ToString().ToLowerInvariant(), "status", ToolHotkeyLabel(mode.ToString())));
        PopulatePanel(mode);
        Canvas.Refresh();
        FocusCanvas(); // restore hotkey focus after the tool button click
    }

    // Rebuilds the map dropdown from the project, keeping the active map selected.
    // Deselects before mutating items so the selection model never enumerates a
    // stale index against a cleared list (avoids ArgumentOutOfRangeException), and
    // suppresses the SelectionChanged handler so a programmatic reselect does not
    // re-trigger SwitchMap.
    private bool _suppressMapSelect;
    private void RefreshMapList()
    {
        _suppressMapSelect = true;
        MapList.SelectedIndex = -1;
        MapList.Items.Clear();
        foreach (var m in _project.Maps) MapList.Items.Add(m.Name);
        MapList.SelectedIndex = _project.ActiveIndex;
        _suppressMapSelect = false;
    }

    // Switches the canvas to a map by index. Switching is not an undo step.
    private void SwitchMap(int index)
    {
        _project.SetActive(index);
        Canvas.Document = _doc;
        // keep the armed selection + clipboard so cross-map move and cut/paste
        // work: select on map1, switch to map2, click the destination.
        Canvas.AutoFit();
        RefreshMapList();
        if (MapsOverlay.IsVisible) ShowMaps();
        SetStatus($"switched to {_project.ActiveName}");
        Canvas.Refresh();
        PawnViewsChanged();
        RefreshDoorPresets();
        RefreshToolInfo();
        FocusCanvas(); // combo kept focus; restore it so hotkeys/paste work
    }

    private void AddMap()
    {
        string name = _project.UniqueName($"Map {_project.Maps.Count + 1}");
        _project.AddMap(name);
        Canvas.Document = _doc;
        CommitCampaignStep($"add map {name}");
        Canvas.ClearSelection();
        Canvas.ResetClipboard(); // new empty map: a cut from the old map must not paste/delete here
        Canvas.AutoFit();
        RefreshMapList();
        PawnViewsChanged();
        RefreshDoorPresets();
        RefreshToolInfo();
        SetStatus($"added {name}");
        Canvas.Refresh();
        FocusCanvas();
    }

    private async void SaveMap() => await SaveMapAsync();

    // false when the picker was cancelled or the write failed
    private async Task<bool> SaveMapAsync() => await SaveMapAsync(null);

    // suggested: a path to start from (an old .json campaign saved as .map).
    // brand-new map: default save location is the maps subfolder in the app's
    // base directory, name pre-filled Map_{datetime}.map, .map typing enforced.
    private async Task<bool> SaveMapAsync(string? suggested)
    {
        var mapsDir = System.IO.Path.Combine(AppContext.BaseDirectory, "maps");
        System.IO.Directory.CreateDirectory(mapsDir);
        var folder = suggested is not null ? System.IO.Path.GetDirectoryName(suggested) : null;
        if (folder is null || !System.IO.Directory.Exists(folder)) folder = mapsDir;
        var startFolder = await this.StorageProvider.TryGetFolderFromPathAsync(new Uri(folder + "/"));
        var file = await this.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggested is not null ? System.IO.Path.GetFileName(suggested) : $"Map_{Stamp()}{MapFile.Extension}",
            DefaultExtension = "map",
            SuggestedStartLocation = startFolder,
            FileTypeChoices = new[]
            {
                new FilePickerFileType("DungeonMapper maps") { Patterns = new[] { "*.map" } },
            },
        });
        if (file is null) return false;
        var path = MapFile.WithExtension(file.Path.LocalPath);
        try { MapSerializer.SaveProject(_project, path, ActiveLibrary, ActivePresets, ActiveObjects); }
        catch (Exception ex) { SetStatus($"save failed: {ex.Message}", StatusKind.Error); return false; }
        _currentMapPath = path; // Ctrl+S saves over this file from now on
        RememberCampaign(path);
        MarkSaved();
        SetStatus($"saved {path}", StatusKind.Success);
        return true;
    }

    // Ctrl+S: save over the map the user loaded (the user-selected json, NOT the
    // backup). A brand-new map with no load/save history opens the picker once,
    // then Ctrl+S saves over that file.
    private async void SaveCurrent() => await SaveCurrentAsync();

    private async Task<bool> SaveCurrentAsync()
    {
        FlushPendingEdits();
        if (_currentMapPath is null) return await SaveMapAsync();
        // an old .json campaign is saved as <name>.map beside it (the .json is
        // left alone). if that name is taken, the picker asks where instead
        if (!MapFile.HasExtension(_currentMapPath))
        {
            var target = MapFile.WithExtension(_currentMapPath);
            if (System.IO.File.Exists(target)) return await SaveMapAsync(target);
            _currentMapPath = target;
        }
        try { MapSerializer.SaveProject(_project, _currentMapPath, ActiveLibrary, ActivePresets, ActiveObjects); }
        catch (Exception ex) { SetStatus($"save failed: {ex.Message}", StatusKind.Error); return false; }
        RememberCampaign(_currentMapPath);
        MarkSaved();
        SetStatus($"saved {_currentMapPath}", StatusKind.Success);
        return true;
    }

    private async void LoadMap()
    {
        var files = await this.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("DungeonMapper maps") { Patterns = MapFile.OpenPatterns },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });
        if (files.Count == 0) return;
        LoadCampaignFrom(files[0].Path.LocalPath);
    }

    // ---- File > Load Last Campaign: the campaign file last opened or saved
    // (settings last_campaign, this machine only). greyed out when there is
    // none or the file is gone, nothing said about it.
    private string? LastCampaignPath()
    {
        var p = _settings.LastCampaign;
        return !string.IsNullOrWhiteSpace(p) && System.IO.File.Exists(p) ? p : null;
    }

    private void RefreshLastCampaign()
    {
        var p = LastCampaignPath();
        MenuLoadLast.IsEnabled = p is not null;
        MenuLoadLast.Header = p is null ? "Load Last Campaign"
            : $"Load Last Campaign: {System.IO.Path.GetFileNameWithoutExtension(p)}";
    }

    private void RememberCampaign(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        if (_settings.LastCampaign != path)
        {
            _settings.LastCampaign = path;
            _settings.Save();
        }
        RefreshLastCampaign();
    }

    private void LoadCampaignFrom(string path)
    {
        try
        {
            // VERY FIRST step, before ANY parsing/rendering/modification: copy
            // the file byte for byte to maps/backups, name + datetime stamp,
            // same extension (.map or an old .json).
            var backupDir = System.IO.Path.Combine(AppContext.BaseDirectory, "maps", "backups");
            System.IO.Directory.CreateDirectory(backupDir);
            var backupName = $"{System.IO.Path.GetFileNameWithoutExtension(path)}_{Stamp()}{System.IO.Path.GetExtension(path)}";
            System.IO.File.Copy(path, System.IO.Path.Combine(backupDir, backupName), overwrite: true);
            string text = MapFile.ReadJson(path);
            MapFile.ReadPictures(path); // a picture map's pictures, into the PicturePool

            // a campaign opens as is. a single map file (or an old bare map)
            // opens as a new campaign holding just that map.
            var kind = MapSerializer.DetectKind(text);
            var imported = MapSerializer.ImportFromJson(text, System.IO.Path.GetFileNameWithoutExtension(path));
            var project = new MapProject();
            project.Maps.Clear();
            project.Maps.AddRange(imported.Maps);
            if (project.Maps.Count == 0) project.Maps.Add(new MapEntry());
            project.EnsureUniqueKeys();
            project.ActiveIndex = Math.Clamp(imported.Active, 0, project.Maps.Count - 1);
            _project = project;
            // a campaign file keeps its own presets. a map file opened as a new
            // campaign gets the ones it carries plus the built-in starters.
            _presets[project] = kind == SaveFileKind.Campaign
                ? CampaignPresets.ForCampaign(imported.Presets)
                : CampaignPresets.ForMapFile(imported.Presets);
            // the embedded library goes into the new campaign's (empty) library,
            // pawn references remapped through the id map. images travel as
            // base64 on the templates, so nothing is written to disk.
            var templates = MapSerializer.LibraryFromDtos(imported.Library);
            var idMap = ActiveLibrary.MergeAppend(templates);
            RemapPawns(_project, idMap);
            // formations come with a campaign file, members re-pointed like pawns
            foreach (var f in imported.Formations)
            {
                foreach (var m in f.Members)
                    if (idMap.TryGetValue(m.TemplateId, out var nid)) m.TemplateId = nid;
                ActiveLibrary.Formations.Add(f);
            }
            // addons' campaign data, its characters re-pointed like pawns
            foreach (var (id, data) in imported.Plugins)
            {
                if (data["characters"] is System.Text.Json.Nodes.JsonObject chars)
                    foreach (var (tid, entry) in chars.ToList())
                        if (idMap.TryGetValue(tid, out var nid) && nid != tid && entry is not null)
                        {
                            chars.Remove(tid);
                            chars[nid] = entry;
                        }
                project.PluginData[id] = data;
            }
            MergeObjects(imported, _project.Maps);
            ActiveLibrary.AdoptLegacyStatuses(_project.Maps.Select(m => m.Doc));
            SyncCampaign();
            Canvas.InvalidateImageCache();
            // Ctrl+S saves over the opened campaign. a map file is not a
            // campaign, so the first save asks where to put the new campaign.
            _currentMapPath = kind == SaveFileKind.Campaign ? path : null;
            if (kind == SaveFileKind.Campaign) RememberCampaign(path);
            Canvas.Document = _doc;
            ResetTimeline(); // a loaded campaign starts its own undo timeline
            Canvas.ClearSelection();
            Canvas.ResetClipboard(); // loaded project replaces all maps; old cut sources are stale
            Canvas.AutoFit();
            RefreshMapList();
            if (MapsOverlay.IsVisible) ShowMaps();
            RefreshToolInfo();
            // a map file opened as a new campaign has no campaign file yet, so
            // it counts as unsaved
            if (kind == SaveFileKind.Campaign) MarkSaved(); else _autosavedContent = null;
            // a new undo timeline: pictures no map of this campaign uses can go
            PicturePool.Retain(_project.Maps.Select(m => m.Doc.Backdrop?.Hash).OfType<string>());
            SetStatus($"loaded {path} ({_project.Maps.Count} maps)", StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus($"load failed: {ex.Message}", StatusKind.Error);
        }
    }

    // settings dirty flag helpers: fields mutate live, json write flushes once
    private void MarkSetting() { _settingsDirty = true; }
    private void FlushSettings()
    {
        if (!_settingsDirty) return;
        _settingsDirty = false;
        _settings.Save();
    }

    // datetime stamp for autosave/backup names: valid on linux and windows
    // (no : / etc). yyyy-MM-dd_HH-mm-ss.
    private static string Stamp() => DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");

    // ---- in place label editing: a text box laid over the label on the map,
    // like editing a cell in a spreadsheet. enter keeps the text, shift+enter
    // or alt+enter starts a new line, escape puts the old text back, and
    // clicking away keeps it.

    private TextBox? _labelEditor;
    private MapLabel? _editingLabel;
    private bool _labelBoxWrap;
    private string _editOriginal = "";

    private TextBox LabelEditor()
    {
        if (_labelEditor is not null) return _labelEditor;
        var tb = new TextBox
        {
            IsVisible = false,
            AcceptsReturn = true,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(2, 0),
            MinHeight = 0,
            Background = new SolidColorBrush(Color.FromArgb(200, 20, 24, 32)),
            BorderBrush = new SolidColorBrush(Color.Parse("#5b8def")),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(0),
        };
        // the fluent theme repaints the box when it is focused or hovered,
        // keep it looking like the label instead
        foreach (var state in new[] { ":focus", ":pointerover" })
        {
            var st = new Avalonia.Styling.Style(x => x.OfType<TextBox>().Class(state)
                .Template().OfType<Border>().Name("PART_BorderElement"));
            st.Setters.Add(new Avalonia.Styling.Setter(Border.BackgroundProperty, tb.Background));
            st.Setters.Add(new Avalonia.Styling.Setter(Border.BorderBrushProperty, tb.BorderBrush));
            st.Setters.Add(new Avalonia.Styling.Setter(Border.BorderThicknessProperty, tb.BorderThickness));
            tb.Styles.Add(st);
        }
        tb.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) { EndLabelEdit(false); e.Handled = true; }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if ((e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Alt)) == 0) { EndLabelEdit(true); return; }
                InsertNewline(tb);
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        tb.TextChanged += (_, _) =>
        {
            if (_editingLabel is null) return;
            _editingLabel.Text = (tb.Text ?? "").Replace("\r\n", "\n");
            // a range label's default size follows its text
            PlaceLabelEditor();
        };
        tb.LostFocus += (_, _) => EndLabelEdit(true);
        // sits just above the map, under the tool panel and the popups
        var host = (Panel)Canvas.Parent!;
        host.Children.Insert(host.Children.IndexOf(Canvas) + 1, tb);
        return _labelEditor = tb;
    }

    // replaces the selection with a line break and puts the caret after it
    private static void InsertNewline(TextBox tb)
    {
        var t = tb.Text ?? "";
        int a = Math.Min(tb.SelectionStart, tb.SelectionEnd), b = Math.Max(tb.SelectionStart, tb.SelectionEnd);
        a = Math.Clamp(a, 0, t.Length); b = Math.Clamp(b, a, t.Length);
        tb.Text = t[..a] + "\n" + t[b..];
        tb.SelectionStart = tb.SelectionEnd = tb.CaretIndex = a + 1;
    }

    private void BeginLabelEdit(MapLabel label)
    {
        if (ReferenceEquals(_editingLabel, label)) return;
        EndLabelEdit(true);
        var tb = LabelEditor();
        _editOriginal = label.Text;
        tb.Text = label.Text;
        _editingLabel = label;
        Canvas.EditingLabel = label;
        tb.Foreground = Canvas.LabelTextBrush(label);
        tb.TextAlignment = label.Align switch
        {
            LabelAlign.Left => TextAlignment.Left,
            LabelAlign.Right => TextAlignment.Right,
            _ => TextAlignment.Center,
        };
        PlaceLabelEditor();
        tb.IsVisible = true;
        tb.Focus();
        tb.SelectAll();
        Canvas.Refresh();
    }

    // keeps the box over the label at its drawn size as the map pans or zooms
    private void PlaceLabelEditor()
    {
        if (_editingLabel is null || _labelEditor is null) return;
        var r = Canvas.LabelScreenRect(_editingLabel);
        _labelEditor.Margin = new Thickness(r.X, r.Y, 0, 0);
        _labelEditor.MinWidth = r.Width;
        _labelEditor.MinHeight = r.Height;
        _labelEditor.FontSize = Canvas.LabelRenderSize(_editingLabel);
    }

    private void EndLabelEdit(bool keep)
    {
        if (_editingLabel is null || _labelEditor is null) return;
        var label = _editingLabel;
        _editingLabel = null;
        Canvas.EditingLabel = null;
        _labelEditor.IsVisible = false;
        if (!keep) label.Text = _editOriginal;
        else if (label.Text != _editOriginal) CommitLabel(label);
        Canvas.Refresh();
        ShowLabelConfig(label);
        FocusCanvas();
    }

    // Delete a template, warning if live pawns reference it. Counting live pawns
    // from the canvas document; a confirmation flyout requires an explicit "delete".
    private void DeleteTemplateWithWarning(PawnTemplate t, Control anchor)
    {
        int live = 0;
        foreach (var p in _doc.Pawns.Values)
            if (p.TemplateId == t.Id) live++;

        void doDelete()
        {
            ActiveLibrary.Remove(t.Id);
            if (Canvas.ArmedPawn == t) Canvas.ArmedPawn = null;
            if (_manageEditId == t.Id) _manageEditId = null;
            PawnsChanged($"delete pawn {PawnName(t)}");
            RefreshManageModal();
            // a side panel still showing the deleted pawn goes back to the tool panel
            if (Canvas.Mode == ToolMode.Pawn) BuildPawnPanel(); else PopulatePanel(Canvas.Mode);
        }

        if (live == 0)
        {
            doDelete();
            return;
        }

        var popup = new StackPanel { Spacing = 6 };
        popup.Children.Add(new TextBlock
        {
            Text = $"deleting removes {live} live pawn(s) on the map. they will render as X (broken reference) and can be replaced with Change Pawn. delete?",
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 240,
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var flyout = new Flyout { Content = popup };
        var yes = new Button { Content = "delete" };
        var no = new Button { Content = "cancel" };
        yes.Click += (_, _) => { flyout.Hide(); doDelete(); };
        no.Click += (_, _) => flyout.Hide();
        row.Children.Add(yes);
        row.Children.Add(no);
        popup.Children.Add(row);
        flyout.ShowAt(anchor);
    }

    // Delete an affiliation. Every template in that affiliation is reassigned to
    // "Neutral". Player/Ally/Enemy/Neutral are hard defaults and
    // undeletable. Confirmation flyout counts affected templates.
    private void DeleteAffiliationWithWarning(AffiliationColor ac, Control anchor)
    {
        if (ac.Name == "Player" || ac.Name == "Ally" || ac.Name == "Enemy" || ac.Name == "Neutral") return;

        int affected = 0;
        foreach (var t in ActiveLibrary.Pawns)
            if (PawnTemplate.NormalizeAffiliation(t.Affiliation) == ac.Name) affected++;

        void doDelete()
        {
            foreach (var t in ActiveLibrary.Pawns)
                if (PawnTemplate.NormalizeAffiliation(t.Affiliation) == ac.Name)
                {
                    t.Affiliation = "Neutral";
                    if (!t.ColorOverride) t.ApplyAffiliationDefaults();
                }
            ActivePresets.AffiliationColors.Remove(ac);
            PawnsChanged($"delete affiliation {ac.Name}");
            ShowPawnManagement();
        }

        if (affected == 0) { doDelete(); return; }

        var popup = new StackPanel { Spacing = 6 };
        popup.Children.Add(new TextBlock
        {
            Text = $"deleting {ac.Name} reassigns {affected} template(s) to Neutral. delete?",
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 240,
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var flyout = new Flyout { Content = popup };
        var yes = new Button { Content = "delete" };
        var no = new Button { Content = "cancel" };
        yes.Click += (_, _) => { flyout.Hide(); doDelete(); };
        no.Click += (_, _) => flyout.Hide();
        row.Children.Add(yes);
        row.Children.Add(no);
        popup.Children.Add(row);
        flyout.ShowAt(anchor);
    }

    // Delete a status style. Placed pawns reference statuses by name. Deleting
    // a style takes it off every placed pawn on every map. "none" itself is the
    // hard default and un-deletable. Confirmation flyout counts affected pawns.
    private void DeleteStatusWithWarning(PawnStatus st, Control anchor)
    {
        if (st.Name == "none") return; // hard default, un-deletable

        int affected = _project.Maps.Sum(m => m.Doc.Pawns.Values.Count(p => p.HasStatus(st.Name)));

        void doDelete()
        {
            foreach (var m in _project.Maps)
                foreach (var p in m.Doc.Pawns.Values)
                    p.Statuses.RemoveAll(s => s.Name == st.Name);
            ActivePresets.PawnStatuses.Remove(st);
            PawnsChanged($"delete status {st.Name}");
            ShowPawnManagement();
        }

        if (affected == 0)
        {
            doDelete();
            return;
        }

        var popup = new StackPanel { Spacing = 6 };
        popup.Children.Add(new TextBlock
        {
            Text = $"deleting takes this status off {affected} placed pawn(s) on your maps. delete?",
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 240,
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var flyout = new Flyout { Content = popup };
        var yes = new Button { Content = "delete" };
        var no = new Button { Content = "cancel" };
        yes.Click += (_, _) => { flyout.Hide(); doDelete(); };
        no.Click += (_, _) => flyout.Hide();
        row.Children.Add(yes);
        row.Children.Add(no);
        popup.Children.Add(row);
        flyout.ShowAt(anchor);
    }

    // a file's object pictures and types into this campaign, its placed objects
    // re-pointed at the merged types. pictures inline in an older file's looks
    // move into the pool first, so the look compare sees picture keys
    private void MergeObjects(ImportedMaps imported, IEnumerable<MapEntry> maps)
    {
        var lib = ActiveObjects;
        lib.AddPictures(imported.ObjectPictures);
        var types = MapSerializer.TidyObjectTypes(imported.ObjectTypes);
        lib.AdoptLegacy(types.Select(t => t.Look)
            .Concat(maps.SelectMany(m => m.Doc.Objects).Where(o => o.Look is not null).Select(o => o.Look!)));
        RemapObjects(maps, lib.MergeAppend(types));
    }

    // re-points placed objects through the id remap from an object library merge
    private static void RemapObjects(IEnumerable<MapEntry> maps, Dictionary<string, string> map)
    {
        foreach (var m in maps)
            foreach (var o in m.Doc.Objects)
                if (map.TryGetValue(o.TypeId, out var nid)) o.TypeId = nid;
    }

    // re-points every pawn in the project through the id remap from a library merge.
    private void RemapPawns(MapProject project, Dictionary<string, string> map)
    {
        foreach (var m in project.Maps)
            foreach (var p in m.Doc.Pawns.Values)
                if (map.TryGetValue(p.TemplateId, out var nid)) p.TemplateId = nid;
    }


    private bool IsInvalid(PawnTemplate t)
    {
        var aff = PawnTemplate.NormalizeAffiliation(t.Affiliation);
        if (!PanelPresets.AffiliationColors.Any(a => a.Name == aff)) return true;
        var nm = (t.Name ?? "").Trim().ToLowerInvariant();
        int same = 0;
        foreach (var o in PanelLibrary.Pawns)
            if ((o.Name ?? "").Trim().ToLowerInvariant() == nm
                && PawnTemplate.NormalizeAffiliation(o.Affiliation) == aff) same++;
        return same > 1;
    }
}
