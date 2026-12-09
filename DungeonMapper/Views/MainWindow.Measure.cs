using System.Linq;
using System.Text;
using Avalonia.Controls;
using DungeonMapper.Controls;
using DungeonMapper.Models;

namespace DungeonMapper.Views;

// measure tool side panel: centers / corners chips, the readout, pawns caught
// by a radius grouped by affiliation, and a clear button. the canvas half is
// Controls/MapCanvas.Measure.cs.
public partial class MainWindow
{
    private TextBlock? _measureInfo;
    private Button? _measureKeep;
    private StackPanel? _measureKeptHost;

    // wired once from the constructor
    private void InitMeasure()
    {
        Canvas.MeasureChanged += RefreshMeasureInfo;
    }

    private void BuildMeasurePanel()
    {
        ToolPanel.Clear("measure tool");
        AddToolHint(ToolMode.Measure);
        ToolPanel.AddChips(["cell centers", "cell corners", "free"], Canvas.MeasureFree ? "free" : Canvas.MeasureCorners ? "cell corners" : "cell centers",
            v => { Canvas.MeasureFree = v == "free"; Canvas.MeasureCorners = v == "cell corners"; FocusCanvas(); }, "ends snap to");
        _measureInfo = ToolPanel.AddInfo("");
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };
        _measureKeep = Ui.Btn("keep on map", primary: true);
        ToolTip.SetTip(_measureKeep, "leave this measurement on the map (until you remove it or close the app) and start a new one");
        _measureKeep.Click += (_, _) => { Canvas.KeepMeasure(); FocusCanvas(); };
        var clear = Ui.Btn("clear");
        clear.Click += (_, _) => { Canvas.ClearMeasure(); FocusCanvas(); };
        row.Children.Add(_measureKeep);
        row.Children.Add(clear);
        ToolPanel.AddButtonRaw(row);
        _measureKeptHost = new StackPanel { Spacing = 2 };
        ToolPanel.AddButtonRaw(_measureKeptHost);
        RefreshMeasureInfo();
    }

    private void RefreshMeasureInfo()
    {
        if (_measureInfo is null || Canvas.Mode != ToolMode.Measure) return;
        RefreshKeptMeasures();
        if (!Canvas.HasMeasure) { _measureInfo.Text = "nothing measured yet"; return; }
        var sb = new StringBuilder(string.Join("\n", Canvas.MeasureReadout()));
        if (Canvas.MeasureMode == MapCanvas.MeasureKind.Radius)
        {
            // caught pawns by affiliation, then their names
            var caught = Canvas.MeasureCaughtPawns()
                .Select(p => Canvas.Library.Find(p.TemplateId))
                .Select(t => (aff: t is null ? "unknown" : PawnTemplate.NormalizeAffiliation(t.Affiliation),
                              name: t is null ? "pawn" : PawnName(t)))
                .GroupBy(x => x.aff).OrderBy(g => g.Key);
            foreach (var g in caught)
                sb.Append($"\n\n{g.Key} ({g.Count()})\n").Append(string.Join("\n", g.Select(x => "  " + x.name).OrderBy(n => n)));
        }
        _measureInfo.Text = sb.ToString();
    }

    // the kept measurements of this map: one line each with an x, and a
    // button that removes them all
    private void RefreshKeptMeasures()
    {
        if (_measureKeep is not null) _measureKeep.IsEnabled = Canvas.HasMeasure;
        if (_measureKeptHost is null) return;
        _measureKeptHost.Children.Clear();
        var kept = Canvas.KeptMeasures;
        if (kept.Count == 0) return;
        _measureKeptHost.Children.Add(new TextBlock { Text = "kept on this map", Classes = { "colhead" }, Margin = new Avalonia.Thickness(0, 8, 0, 2) });
        foreach (var k in kept)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            g.Children.Add(new TextBlock { Text = Canvas.KeptSummary(k), Classes = { "body" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            var x = Ui.Btn("✕");
            x.Classes.Add("quiet");
            ToolTip.SetTip(x, "remove it from the map");
            x.Click += (_, _) => { Canvas.RemoveKept(k); FocusCanvas(); };
            Grid.SetColumn(x, 1);
            g.Children.Add(x);
            _measureKeptHost.Children.Add(g);
        }
        var all = Ui.Btn("clear kept");
        all.Margin = new Avalonia.Thickness(0, 4, 0, 0);
        all.Click += (_, _) => { Canvas.ClearKept(); FocusCanvas(); };
        _measureKeptHost.Children.Add(all);
    }
}
