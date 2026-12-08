using System;
using System.Globalization;
using Avalonia.Controls;
using DungeonMapper.Controls;
using DungeonMapper.Models;
using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// grid tool side panel (agent/upgrade.md step 4): how many cells the
// calibration box spans, and number boxes to fine tune the picture's pixels
// per cell and offset. a box applies on enter or leaving it, one undo step
// when the value changed; a bad value is refused with the red line. the
// canvas half is Controls/MapCanvas.Grid.cs.
public partial class MainWindow
{
    private TextBox? _gridCellBox, _gridOffXBox, _gridOffYBox;
    private TextBlock? _gridInfo;
    private MapBackdrop? _gridPanelFor;

    private void BuildGridPanel()
    {
        ToolPanel.Clear("grid tool");
        AddToolHint(ToolMode.Grid);
        _gridCellBox = _gridOffXBox = _gridOffYBox = null;
        _gridPanelFor = _doc.Backdrop;
        if (_doc.Backdrop is not { } b)
        {
            _gridInfo = ToolPanel.AddInfo("This map has no picture. The grid tool lines a picture map's cells up with the grid painted in its picture.");
            return;
        }
        ToolPanel.AddNumber("cells the box spans", Canvas.GridSpanCells, v => Canvas.GridSpanCells = Math.Clamp(v, 1, 100));
        _gridCellBox = GridBox("pixels per cell", b.CellPx, v => v >= MapBackdrop.MinCellPx && v <= MapBackdrop.MaxCellPx,
            $"a number from {MapBackdrop.MinCellPx:0} to {MapBackdrop.MaxCellPx:0}",
            (bd, v) => { bd.CellPx = v; return $"grid: {v:0.##} px per cell"; });
        _gridOffXBox = GridBox("offset x (pixels)", b.OffsetX, _ => true, "a number",
            (bd, v) => { bd.OffsetX = v; return $"grid offset x: {v:0.##} px"; });
        _gridOffYBox = GridBox("offset y (pixels)", b.OffsetY, _ => true, "a number",
            (bd, v) => { bd.OffsetY = v; return $"grid offset y: {v:0.##} px"; });
        _gridInfo = ToolPanel.AddInfo("");
        RefreshGridInfo();
    }

    // a decimal box: enter or leaving it applies, esc puts the value back
    private TextBox GridBox(string label, double initial, Func<double, bool> ok, string refusal, Func<MapBackdrop, double, string> apply)
    {
        var box = ToolPanel.AddText(label, Fmt(initial), _ => { });
        box.Classes.Add("number");
        var line = RefusalLine();
        ToolPanel.AddButtonRaw(line);
        double Current() => _doc.Backdrop is { } bd
            ? ReferenceEquals(box, _gridCellBox) ? bd.CellPx : ReferenceEquals(box, _gridOffXBox) ? bd.OffsetX : bd.OffsetY
            : initial;
        void Apply()
        {
            if (_doc.Backdrop is not { } bd || !ReferenceEquals(bd, _gridPanelFor)) return;
            var text = (box.Text ?? "").Trim().Replace(',', '.');
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v) || !ok(v))
            {
                box.Classes.Add("invalid");
                SetRefusal(line, refusal);
                return;
            }
            box.Classes.Remove("invalid");
            SetRefusal(line, null);
            if (Math.Abs(v - Current()) < 1e-9) return;
            var what = apply(bd, v);
            Canvas.CommitGrid(what);
            RefreshGridInfo();
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) { Apply(); FocusCanvas(); e.Handled = true; }
            else if (e.Key == Avalonia.Input.Key.Escape)
            {
                box.Text = Fmt(Current());
                box.Classes.Remove("invalid");
                SetRefusal(line, null);
                FocusCanvas();
                e.Handled = true;
            }
        };
        box.LostFocus += (_, _) => Apply();
        return box;
    }

    private static string Fmt(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private void RefreshGridInfo()
    {
        if (_gridInfo is null || _doc.Backdrop is not { } b) return;
        _gridInfo.Text = $"picture {b.Width} x {b.Height} px, about {b.Width / b.CellPx:0.#} x {b.Height / b.CellPx:0.#} cells";
    }

    // after undo, a map switch or a load: the boxes show the map's numbers.
    // a box being typed in is left alone
    private void RefreshGridPanel()
    {
        if (Canvas.Mode != ToolMode.Grid) return;
        bool typing = _gridCellBox?.IsFocused == true || _gridOffXBox?.IsFocused == true || _gridOffYBox?.IsFocused == true;
        if (!ReferenceEquals(_doc.Backdrop, _gridPanelFor)) { BuildGridPanel(); return; }
        if (typing || _doc.Backdrop is not { } b) return;
        if (_gridCellBox is not null) _gridCellBox.Text = Fmt(b.CellPx);
        if (_gridOffXBox is not null) _gridOffXBox.Text = Fmt(b.OffsetX);
        if (_gridOffYBox is not null) _gridOffYBox.Text = Fmt(b.OffsetY);
        RefreshGridInfo();
    }
}
