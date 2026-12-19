using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using DungeonMapper.Controls;
using DungeonMapper.Models;

using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// settings modal. every row is fixed in MainWindow.axaml and styled by
// Styles/Ui.axaml. this file fills in the values, wires the boxes and puts a
// color button into each color host. changes apply live and are written to
// disk on close (FlushSettings), like every other settings change.
public partial class MainWindow
{
    private static readonly AppSettings SettingDefaults = new();
    // the "items in the area" choices (settings > reveal; the manage reveal dialog will show them too)
    private static readonly (string value, string label)[] RevealItemsChoices =
    [
        (AppSettings.RevealItemsAsk, "ask every time"),
        (AppSettings.RevealItemsAlways, "always change them too"),
        (AppSettings.RevealItemsNever, "leave them as they are"),
    ];
    private const int MaxGridSpacing = AppSettings.MaxGridSpacing, MaxAutosaveMinutes = AppSettings.MaxAutosaveMinutes;

    private sealed record ColorSetting(ContentControl Host, Button Reset,
        Func<AppSettings, (int r, int g, int b)> Get, Action<AppSettings, (int r, int g, int b)> Set);

    private sealed record NumberSetting(TextBox Box, TextBlock Error, Button Reset, int Min, int Max,
        Func<AppSettings, int> Get, Action<AppSettings, int> Set);

    private ColorSetting[] _colorSettings = [];
    private NumberSetting[] _numberSettings = [];
    private bool _settingsLoading;

    // wired once from the constructor
    private void InitSettings()
    {
        _colorSettings =
        [
            new(SetMajorColor, ResetMajorColor, s => (s.MajorGridR, s.MajorGridG, s.MajorGridB),
                (s, c) => (s.MajorGridR, s.MajorGridG, s.MajorGridB) = c),
            new(SetMinorColor, ResetMinorColor, s => (s.MinorGridR, s.MinorGridG, s.MinorGridB),
                (s, c) => (s.MinorGridR, s.MinorGridG, s.MinorGridB) = c),
            new(SetDotColor, ResetDotColor, s => (s.GridDotR, s.GridDotG, s.GridDotB),
                (s, c) => (s.GridDotR, s.GridDotG, s.GridDotB) = c),
            new(SetBackgroundColor, ResetBackgroundColor, s => (s.BackgroundR, s.BackgroundG, s.BackgroundB),
                (s, c) => (s.BackgroundR, s.BackgroundG, s.BackgroundB) = c),
            new(SetCellColor, ResetCellColor, s => (s.CellFillR, s.CellFillG, s.CellFillB),
                (s, c) => (s.CellFillR, s.CellFillG, s.CellFillB) = c),
            new(SetWallColor, ResetWallColor, s => (s.WallR, s.WallG, s.WallB),
                (s, c) => (s.WallR, s.WallG, s.WallB) = c),
            new(SetStairColor, ResetStairColor, s => (s.StairColorR, s.StairColorG, s.StairColorB),
                (s, c) => (s.StairColorR, s.StairColorG, s.StairColorB) = c),
            new(SetLabelColor, ResetLabelColor, s => (s.LabelR, s.LabelG, s.LabelB),
                (s, c) => (s.LabelR, s.LabelG, s.LabelB) = c),
            new(SetMeasureColor, ResetMeasureColor, s => (s.MeasureR, s.MeasureG, s.MeasureB),
                (s, c) => (s.MeasureR, s.MeasureG, s.MeasureB) = c),
            new(SetDimColor, ResetDimColor, s => (s.DimR, s.DimG, s.DimB),
                (s, c) => (s.DimR, s.DimG, s.DimB) = c),
            new(SetSightClearColor, ResetSightClearColor, s => (s.SightClearR, s.SightClearG, s.SightClearB),
                (s, c) => (s.SightClearR, s.SightClearG, s.SightClearB) = c),
            new(SetSightOneColor, ResetSightOneColor, s => (s.SightOneR, s.SightOneG, s.SightOneB),
                (s, c) => (s.SightOneR, s.SightOneG, s.SightOneB) = c),
            new(SetSightTwoColor, ResetSightTwoColor, s => (s.SightTwoR, s.SightTwoG, s.SightTwoB),
                (s, c) => (s.SightTwoR, s.SightTwoG, s.SightTwoB) = c),
            new(SetRouteClearColor, ResetRouteClearColor, s => (s.RouteClearR, s.RouteClearG, s.RouteClearB),
                (s, c) => (s.RouteClearR, s.RouteClearG, s.RouteClearB) = c),
            new(SetRouteClosedColor, ResetRouteClosedColor, s => (s.RouteClosedR, s.RouteClosedG, s.RouteClosedB),
                (s, c) => (s.RouteClosedR, s.RouteClosedG, s.RouteClosedB) = c),
            new(SetRouteLockedColor, ResetRouteLockedColor, s => (s.RouteLockedR, s.RouteLockedG, s.RouteLockedB),
                (s, c) => (s.RouteLockedR, s.RouteLockedG, s.RouteLockedB) = c),
            new(SetGridToolColor, ResetGridToolColor, s => (s.GridToolR, s.GridToolG, s.GridToolB),
                (s, c) => (s.GridToolR, s.GridToolG, s.GridToolB) = c),
            new(SetGridBoxColor, ResetGridBoxColor, s => (s.GridBoxR, s.GridBoxG, s.GridBoxB),
                (s, c) => (s.GridBoxR, s.GridBoxG, s.GridBoxB) = c),
        ];
        _numberSettings =
        [
            new(SetGridSpacing, SetGridSpacingError, ResetGridSpacing, 1, MaxGridSpacing,
                s => s.GridDrawSpacing, (s, v) => s.GridDrawSpacing = v),
            new(SetWallThickness, SetWallThicknessError, ResetWallThickness,
                AppSettings.MinWallThickness, AppSettings.MaxWallThickness,
                s => s.WallThickness, (s, v) => s.WallThickness = v),
            new(SetAutosave, SetAutosaveError, ResetAutosave, 0, MaxAutosaveMinutes,
                s => s.AutosaveMinutes, (s, v) => s.AutosaveMinutes = v),
            new(SetAutosaveKeep, SetAutosaveKeepError, ResetAutosaveKeep, 0, AppSettings.MaxAutosaveKeep,
                s => s.AutosaveKeep, (s, v) => s.AutosaveKeep = v),
            new(SetUndoMemory, SetUndoMemoryError, ResetUndoMemory, AppSettings.MinUndoMemoryMb, AppSettings.MaxUndoMemoryMb,
                s => s.UndoMemoryMb, (s, v) => s.UndoMemoryMb = v),
            new(SetUndoAsk, SetUndoAskError, ResetUndoAsk, 0, AppSettings.MaxUndoAskMinutes,
                s => s.UndoAskMinutes, (s, v) => s.UndoAskMinutes = v),
            new(SetFloorGridOpacity, SetFloorGridOpacityError, ResetFloorGridOpacity, 0, AppSettings.MaxFloorGridOpacity,
                s => s.FloorGridOpacity, (s, v) => s.FloorGridOpacity = v),
            new(SetWallShadow, SetWallShadowError, ResetWallShadow, 0, AppSettings.MaxWallShadow,
                s => s.WallShadow, (s, v) => s.WallShadow = v),
            new(SetToolbarButtonSize, SetToolbarButtonSizeError, ResetToolbarButtonSize, AppSettings.MinToolbarButtonSize, AppSettings.MaxToolbarButtonSize,
                s => s.ToolbarButtonSize, (s, v) => s.ToolbarButtonSize = v),
            new(SetToolbarHeight, SetToolbarHeightError, ResetToolbarHeight, AppSettings.MinToolbarHeight, AppSettings.MaxToolbarHeight,
                s => s.ToolbarHeight, (s, v) => s.ToolbarHeight = v),
            new(SetDoorWallGap, SetDoorWallGapError, ResetDoorWallGap, 0, AppSettings.MaxDoorWallGap,
                s => s.DoorWallGap, (s, v) => s.DoorWallGap = v),
            new(SetPawnStatusGap, SetPawnStatusGapError, ResetPawnStatusGap, 0, AppSettings.MaxPawnStatusGap,
                s => s.PawnStatusGap, (s, v) => s.PawnStatusGap = v),
            new(SetTimerDistance, SetTimerDistanceError, ResetTimerDistance, 0, AppSettings.MaxTimerDistance,
                s => s.TimerDistance, (s, v) => s.TimerDistance = v),
            new(SetMeasureShade, SetMeasureShadeError, ResetMeasureShade, 0, AppSettings.MaxMeasureShadeOpacity,
                s => s.MeasureShadeOpacity, (s, v) => s.MeasureShadeOpacity = v),
            new(SetDimOpacity, SetDimOpacityError, ResetDimOpacity, 0, AppSettings.MaxDimOpacity,
                s => s.DimOpacity, (s, v) => s.DimOpacity = v),
            new(SetRevealFadeMs, SetRevealFadeMsError, ResetRevealFadeMs, AppSettings.MinRevealFadeMs, AppSettings.MaxRevealFadeMs,
                s => s.RevealFadeMs, (s, v) => s.RevealFadeMs = v),
            new(SetSightOpacity, SetSightOpacityError, ResetSightOpacity, 0, AppSettings.MaxSightOpacity,
                s => s.SightOpacity, (s, v) => s.SightOpacity = v),
            new(SetSightDim, SetSightDimError, ResetSightDim, 0, AppSettings.MaxSightDim,
                s => s.SightDim, (s, v) => s.SightDim = v),
            new(SetSightDoorPadding, SetSightDoorPaddingError, ResetSightDoorPadding, 0, AppSettings.MaxSightDoorPadding,
                s => s.SightDoorPadding, (s, v) => s.SightDoorPadding = v),
            new(SetGridToolOpacity, SetGridToolOpacityError, ResetGridToolOpacity, 0, AppSettings.MaxGridToolOpacity,
                s => s.GridToolOpacity, (s, v) => s.GridToolOpacity = v),
        ];
        // descriptions are tooltips on the setting's name (user, Dec 4). these
        // two hold limits from code, so they are set here
        ToolTip.SetTip((Control)SetWallThicknessError.Parent!, $"pixels, {AppSettings.MinWallThickness} to {AppSettings.MaxWallThickness}.");
        ToolTip.SetTip((Control)SetAutosaveError.Parent!, $"minutes, 0 to {MaxAutosaveMinutes}. 0 turns autosave off.");
        ToolTip.SetTip((Control)SetAutosaveKeepError.Parent!, $"how many autosaves to keep, 0 to {AppSettings.MaxAutosaveKeep}. after each autosave the oldest past this number are deleted. 0 keeps them all. only autosaves are ever deleted, never your saved maps or backups.");
        ToolTip.SetTip((Control)SetUndoMemoryError.Parent!,
            $"megabytes, {AppSettings.MinUndoMemoryMb} to {AppSettings.MaxUndoMemoryMb}. the oldest undo steps are dropped past this.");
        ToolTip.SetTip((Control)SetRevealFadeMsError.Parent!, $"how long a fade in takes, milliseconds, {AppSettings.MinRevealFadeMs} to {AppSettings.MaxRevealFadeMs}.");

        foreach (var c in _colorSettings)
            c.Reset.Click += (_, _) =>
            {
                c.Set(_settings, c.Get(SettingDefaults));
                SettingChanged();
                RefreshSettings();
            };

        // numbers apply on enter or when the box loses focus, so a half typed
        // value never reaches the map. esc puts the saved value back.
        foreach (var n in _numberSettings)
        {
            n.Box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { ApplyNumber(n); e.Handled = true; }
                else if (e.Key == Key.Escape) { RefreshSettings(); FocusCanvas(); e.Handled = true; }
            };
            n.Box.LostFocus += (_, _) => ApplyNumber(n);
            n.Reset.Click += (_, _) =>
            {
                n.Set(_settings, n.Get(SettingDefaults));
                SettingChanged();
                RefreshSettings();
            };
        }

        SetLabelText.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { ApplyLabelText(); e.Handled = true; }
            else if (e.Key == Key.Escape) { RefreshSettings(); FocusCanvas(); e.Handled = true; }
        };
        SetLabelText.LostFocus += (_, _) => ApplyLabelText();
        ResetLabelText.Click += (_, _) =>
        {
            _settings.DefaultLabelText = SettingDefaults.DefaultLabelText;
            MarkSetting();
            RefreshSettings();
        };

        // a slider applies live while dragging and keeps its box in step.
        // the box is a NumberSetting above, RefreshSettings moves the slider
        // to whatever the box applied.
        foreach (var (slider, number) in SliderSettings())
        {
            // the slider spans the setting's own limits
            slider.Minimum = number.Min;
            slider.Maximum = number.Max;
        }
        foreach (var (slider, number) in SliderSettings())
            slider.ValueChanged += (_, _) =>
            {
                if (_settingsLoading) return;
                int v = (int)Math.Round(slider.Value);
                number.Box.Text = v.ToString();
                number.Box.Classes.Remove("invalid");
                number.Error.IsVisible = false;
                if (v == number.Get(_settings)) return;
                number.Set(_settings, v);
                SettingChanged();
                RefreshSettingResets();
            };

        SetShowMinor.IsCheckedChanged += (_, _) =>
        {
            if (_settingsLoading) return;
            _settings.ShowMinorGrid = SetShowMinor.IsChecked == true;
            SettingChanged();
            RefreshSettings();
        };
        SetShowDots.IsCheckedChanged += (_, _) =>
        {
            if (_settingsLoading) return;
            _settings.ShowGridDots = SetShowDots.IsChecked == true;
            SettingChanged();
            RefreshSettings();
        };
        SetCheckUpdates.IsCheckedChanged += (_, _) =>
        {
            if (_settingsLoading) return;
            _settings.CheckUpdatesOnStart = SetCheckUpdates.IsChecked == true;
            SettingChanged();
            RefreshSettings();
        };
        SetCpuRenderer.IsCheckedChanged += (_, _) =>
        {
            if (_settingsLoading) return;
            _settings.CpuRenderer = SetCpuRenderer.IsChecked == true;
            SettingChanged();
            RefreshSettings();
            if (_settings.CpuRenderer != Program.CpuRendering)
                SetStatus("restart the app to change how it draws", StatusKind.Warning);
        };
        SetStatusTimersHover.IsCheckedChanged += (_, _) =>
        {
            if (_settingsLoading) return;
            _settings.StatusTimersOnHover = SetStatusTimersHover.IsChecked == true;
            SettingChanged();
            RefreshSettings();
        };
        void RouteToggle(CheckBox box, Action<bool> set) => box.IsCheckedChanged += (_, _) =>
        {
            if (_settingsLoading) return;
            set(box.IsChecked == true);
            SettingChanged();
            RefreshSettings();
        };
        RouteToggle(SetRouteOn, v => _settings.RouteOn = v);
        RouteToggle(SetRoutePawns, v => _settings.RoutePawns = v);
        RouteToggle(SetRoutePathfinder, v => _settings.RoutePathfinderDiagonals = v);
        RouteToggle(SetRevealFade, v => _settings.RevealFade = v);
        SetRevealItems.ItemsSource = RevealItemsChoices.Select(c => c.label).ToList();
        SetRevealItems.SelectionChanged += (_, _) =>
        {
            if (_settingsLoading || SetRevealItems.SelectedIndex < 0) return;
            _settings.RevealItemsWithArea = RevealItemsChoices[SetRevealItems.SelectedIndex].value;
            SettingChanged();
        };
        SetShowPermanentTimers.IsCheckedChanged += (_, _) =>
        {
            if (_settingsLoading) return;
            _settings.ShowPermanentTimers = SetShowPermanentTimers.IsChecked == true;
            SettingChanged();
            RefreshSettings();
        };

        SettingsClose.Click += (_, _) => CloseSettings();
        SettingsResetCategory.Click += (_, _) => ConfirmFlyout(SettingsResetCategory,
            $"put every {CategoryTitle(_settingsCategory)} setting back to its default?",
            () => ResetSettingsCategory(_settingsCategory), SettingsResetCategory.Content as string ?? "reset");
        SettingsResetAll.Click += (_, _) => ConfirmFlyout(SettingsResetAll,
            "put every setting here back to its default, hotkeys included? door presets are not touched.",
            ResetAllSettings, "reset all");
        SetImagesFolder.Click += async (_, _) =>
        {
            var start = ImageStore.FolderOk ? await StorageProvider.TryGetFolderFromPathAsync(ImageStore.Folder) : null;
            var picked = await StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
            {
                Title = "images folder", AllowMultiple = false, SuggestedStartLocation = start,
            });
            if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
            SetImagesFolderPath(path);
        };
        ResetImagesFolder.Click += (_, _) => SetImagesFolderPath("");
        SettingsExport.Click += async (_, _) => await ExportSettings();
        SettingsImport.Click += async (_, _) => await ImportSettings();
    }

    private void ShowSettings()
    {
        FlushSettings();
        SettingsOverlay.IsVisible = true;
        RestoreSettingsPanel();
        BuildSettingsDemo();
        BuildHotkeyRows();
        BuildPictureToolRows();
        RefreshSettings();
    }

    private void CloseSettings()
    {
        foreach (var n in _numberSettings) ApplyNumber(n);
        ApplyLabelText();
        FlushSettings();
        SettingsOverlay.IsVisible = false;
        FocusCanvas();
    }

    // puts every value from _settings into the controls and clears refusals
    private void RefreshSettings()
    {
        RefreshToastPosition();
        RefreshUndoMemoryHint();
        // picture map tool switches (an import or reset changes them) and the toolbar
        RefreshPictureToolRows();
        RefreshToolVisibility();
        _settingsLoading = true;
        foreach (var n in _numberSettings)
        {
            n.Box.Text = n.Get(_settings).ToString();
            n.Box.Classes.Remove("invalid");
            n.Error.IsVisible = false;
        }
        foreach (var c in _colorSettings)
        {
            // minor color is greyed out while minor lines are hidden,
            // the dot color while the dots are
            bool enabled = (c.Host != SetMinorColor || _settings.ShowMinorGrid) && (c.Host != SetDotColor || _settings.ShowGridDots);
            var b = ColorButton(c.Get(_settings), v =>
            {
                c.Set(_settings, v);
                SettingChanged();
                RefreshSettingResets();
            }, enabled);
            // fixed width so the swatches line up whatever the hex text is
            b.Width = 92;
            b.HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            c.Host.Content = b;
        }
        SetShowMinor.IsChecked = _settings.ShowMinorGrid;
        SetShowDots.IsChecked = _settings.ShowGridDots;
        SetStatusTimersHover.IsChecked = _settings.StatusTimersOnHover;
        SetCpuRenderer.IsChecked = _settings.CpuRenderer;
        SetCheckUpdates.IsChecked = _settings.CheckUpdatesOnStart;
        SetCpuRendererNow.Text = (Program.CpuRendering ? "currently using CPU rendering" : "currently using GPU rendering")
            + (_settings.CpuRenderer != Program.CpuRendering ? ". changes after a restart" : "");
        SetShowPermanentTimers.IsChecked = _settings.ShowPermanentTimers;
        SetRouteOn.IsChecked = _settings.RouteOn;
        SetRoutePawns.IsChecked = _settings.RoutePawns;
        SetRoutePathfinder.IsChecked = _settings.RoutePathfinderDiagonals;
        SetRevealFade.IsChecked = _settings.RevealFade;
        SetRevealItems.SelectedIndex = Math.Max(0, Array.FindIndex(RevealItemsChoices, c => c.value == _settings.RevealItemsWithArea));
        foreach (var (slider, number) in SliderSettings()) slider.Value = number.Get(_settings);
        SetLabelText.Text = _settings.DefaultLabelText;
        SetLabelText.Classes.Remove("invalid");
        SetLabelTextError.IsVisible = false;
        RefreshSettingResets();
        RefreshImagesFolderText();
        _settingsLoading = false;
    }

    // number rows that also have a slider: the slider applies live while
    // dragging and keeps the box in step, the box moves the slider
    private IEnumerable<(Slider slider, NumberSetting number)> SliderSettings()
    {
        foreach (var n in _numberSettings)
        {
            if (n.Box == SetFloorGridOpacity) yield return (SetFloorGridOpacitySlider, n);
            else if (n.Box == SetWallThickness) yield return (SetWallThicknessSlider, n);
            else if (n.Box == SetDoorWallGap) yield return (SetDoorWallGapSlider, n);
            else if (n.Box == SetWallShadow) yield return (SetWallShadowSlider, n);
            else if (n.Box == SetToolbarButtonSize) yield return (SetToolbarButtonSizeSlider, n);
            else if (n.Box == SetToolbarHeight) yield return (SetToolbarHeightSlider, n);
            else if (n.Box == SetPawnStatusGap) yield return (SetPawnStatusGapSlider, n);
            else if (n.Box == SetTimerDistance) yield return (SetTimerDistanceSlider, n);
            else if (n.Box == SetMeasureShade) yield return (SetMeasureShadeSlider, n);
            else if (n.Box == SetDimOpacity) yield return (SetDimOpacitySlider, n);
            else if (n.Box == SetRevealFadeMs) yield return (SetRevealFadeMsSlider, n);
            else if (n.Box == SetSightOpacity) yield return (SetSightOpacitySlider, n);
            else if (n.Box == SetSightDim) yield return (SetSightDimSlider, n);
            else if (n.Box == SetSightDoorPadding) yield return (SetSightDoorPaddingSlider, n);
            else if (n.Box == SetGridToolOpacity) yield return (SetGridToolOpacitySlider, n);
        }
    }

    // a reset button only shows on rows that differ from the default
    private void RefreshSettingResets()
    {
        foreach (var n in _numberSettings) n.Reset.IsVisible = n.Get(_settings) != n.Get(SettingDefaults);
        foreach (var c in _colorSettings) c.Reset.IsVisible = c.Get(_settings) != c.Get(SettingDefaults);
        ResetLabelText.IsVisible = _settings.DefaultLabelText != SettingDefaults.DefaultLabelText;
    }

    private void SetImagesFolderPath(string path)
    {
        _settings.ImagesFolder = path;
        ImageStore.Folder = path;
        ImageStore.Forget();
        Canvas.ReloadImages();
        MarkSetting();
        RefreshImagesFolderText();
        RefreshImagePanel();
        SetStatus(path.Length == 0 ? "images folder cleared" : $"images folder: {path}");
    }

    private void RefreshImagesFolderText()
    {
        var f = _settings.ImagesFolder;
        SetImagesFolderText.Text = f.Length == 0 ? "not set" : Directory.Exists(f) ? f : f + " (not found)";
        ResetImagesFolder.IsEnabled = f.Length > 0;
    }

    private void SettingChanged()
    {
        ApplyUndoBudget();
        RefreshUndoMemoryHint();
        Canvas.Refresh();
        _settingsDemo?.InvalidateVisual(); // the demo map draws with the same settings
        ApplyToolbar();
        MarkSetting();
    }

    private void ApplyNumber(NumberSetting n)
    {
        if (_settingsLoading) return;
        string text = (n.Box.Text ?? "").Trim();
        if (!int.TryParse(text, out int v) || v < n.Min || v > n.Max)
        {
            n.Box.Classes.Add("invalid");
            n.Error.Text = $"use a whole number from {n.Min} to {n.Max}.";
            n.Error.IsVisible = true;
            return;
        }
        n.Box.Classes.Remove("invalid");
        n.Error.IsVisible = false;
        n.Box.Text = v.ToString();
        if (v == n.Get(_settings)) return;
        n.Set(_settings, v);
        foreach (var (slider, number) in SliderSettings())
            if (number == n)
            {
                _settingsLoading = true;
                slider.Value = v;
                _settingsLoading = false;
            }
        SettingChanged();
        RefreshSettingResets();
    }

    private void ApplyLabelText()
    {
        if (_settingsLoading) return;
        string text = SetLabelText.Text ?? "";
        if (text.Trim().Length == 0)
        {
            SetLabelText.Classes.Add("invalid");
            SetLabelTextError.Text = "new labels need some text.";
            SetLabelTextError.IsVisible = true;
            return;
        }
        SetLabelText.Classes.Remove("invalid");
        SetLabelTextError.IsVisible = false;
        if (text == _settings.DefaultLabelText) return;
        _settings.DefaultLabelText = text;
        MarkSetting();
        RefreshSettingResets();
    }

    // only the settings on this page. door presets, hotkeys and pawn data
    // live in the same file but have their own menus.
    private void ResetAllSettings()
    {
        ResetSettingsWhere(_ => true);
        ResetAllHotkeys();
        SetStatus("settings reset to defaults");
    }

    // reset all, limited to one category's page (user, Dec 4)
    private void ResetSettingsCategory(string key)
    {
        var page = SettingsCategoryPages.FirstOrDefault(p => (string)p.Tag! == key);
        if (page is null) return;
        if (key == "hotkeys") ResetAllHotkeys();
        else ResetSettingsWhere(c => Avalonia.LogicalTree.LogicalExtensions.IsLogicalAncestorOf(page, c));
        SetStatus($"{CategoryTitle(key)} settings reset to defaults");
    }

    // what reset all puts back: every color and number, minor lines and the
    // label text. on: is this setting's control in the part being reset
    private void ResetSettingsWhere(Func<Control, bool> on)
    {
        foreach (var c in _colorSettings) if (on(c.Host)) c.Set(_settings, c.Get(SettingDefaults));
        foreach (var n in _numberSettings) if (on(n.Box)) n.Set(_settings, n.Get(SettingDefaults));
        if (on(SetShowMinor)) _settings.ShowMinorGrid = SettingDefaults.ShowMinorGrid;
        if (on(SetShowDots)) _settings.ShowGridDots = SettingDefaults.ShowGridDots;
        if (on(SetRouteOn)) _settings.RouteOn = SettingDefaults.RouteOn;
        if (on(SetRoutePawns)) _settings.RoutePawns = SettingDefaults.RoutePawns;
        if (on(SetRoutePathfinder)) _settings.RoutePathfinderDiagonals = SettingDefaults.RoutePathfinderDiagonals;
        if (on(SetRevealFade)) _settings.RevealFade = SettingDefaults.RevealFade;
        if (on(SetRevealItems)) _settings.RevealItemsWithArea = SettingDefaults.RevealItemsWithArea;
        if (on(SetLabelText)) _settings.DefaultLabelText = SettingDefaults.DefaultLabelText;
        if (on(PictureToolRows)) _settings.PictureMapHiddenTools = new();
        if (_toastPositionBox is not null && on(_toastPositionBox)) _settings.AddonToastPosition = SettingDefaults.AddonToastPosition;
        ResetAddonSettings(on);
        SettingChanged();
        RefreshSettings();
    }

    // every app wide setting: this page, the default label text and the
    // hotkeys. door presets, pawn statuses and affiliation colors live in the
    // campaign file and have their own import and export.
    private async Task ExportSettings()
    {
        foreach (var n in _numberSettings) ApplyNumber(n);
        ApplyLabelText();
        FlushSettings();
        var dir = Path.GetDirectoryName(_settings.SettingsPath())!;
        Directory.CreateDirectory(dir);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export settings",
            SuggestedFileName = "dungeon mapper settings.json",
            DefaultExtension = "json",
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(new Uri(dir + "/")),
            FileTypeChoices = new[] { new FilePickerFileType("JSON files") { Patterns = new[] { "*.json" } } },
        });
        if (file is null) return;
        try
        {
            File.WriteAllText(file.Path.LocalPath, _settings.ExportJson());
            SetStatus($"settings exported to {Path.GetFileName(file.Path.LocalPath)}", StatusKind.Success);
        }
        catch (Exception ex) { SetStatus($"settings export failed: {ex.Message}", StatusKind.Error); }
    }

    private async Task ImportSettings()
    {
        var dir = Path.GetDirectoryName(_settings.SettingsPath())!;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import settings",
            AllowMultiple = false,
            SuggestedStartLocation = Directory.Exists(dir)
                ? await StorageProvider.TryGetFolderFromPathAsync(new Uri(dir + "/")) : null,
            FileTypeFilter = new[] { new FilePickerFileType("JSON files") { Patterns = new[] { "*.json" } } },
        });
        if (files.Count == 0) return;
        var path = files[0].Path.LocalPath;
        var name = Path.GetFileName(path);
        AppSettings? read;
        try { read = AppSettings.ParseImport(File.ReadAllText(path)); }
        catch (Exception ex)
        {
            SetStatus($"could not read {name}: {ex.Message}", StatusKind.Error);
            return;
        }
        if (read is null)
        {
            SetStatus($"{name} is not a settings file", StatusKind.Error);
            return;
        }
        ConfirmFlyout(SettingsImport,
            $"replace the app settings and hotkeys with the ones in {name}? door presets, pawn statuses and affiliation colors are not touched. the current settings are kept as settings before import.json.",
            () => ApplyImportedSettings(read, name), "import");
    }

    private void ApplyImportedSettings(AppSettings read, string name)
    {
        try
        {
            FlushSettings();
            var current = _settings.SettingsPath();
            if (File.Exists(current))
                File.Copy(current, Path.Combine(Path.GetDirectoryName(current)!, "settings before import.json"), true);
        }
        catch (Exception ex)
        {
            // the confirm promised a backup, so no backup means no import
            SetStatus($"settings not imported, could not keep the current ones: {ex.Message}", StatusKind.Error);
            return;
        }
        _settings.CopyAppWideFrom(read);
        MarkSetting();
        FlushSettings();
        Canvas.Refresh();
        RefreshToolLabels();
        RefreshSettings();
        if (Canvas.Mode == ToolMode.Pawn) BuildPawnPanel(); else PopulatePanel(Canvas.Mode);
        SetStatus($"settings imported from {name}", StatusKind.Success);
    }
}
