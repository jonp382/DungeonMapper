using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Threading;
using DungeonMapper.Controls;

namespace DungeonMapper.Views;

// DM_FRAMEBENCH=1 (a diagnostic, never in normal use): opens the last campaign
// (or DM_FRAMEBENCH_MAP=<campaign file>),
// then zooms and pans around the zoom to fit view for a few seconds per phase,
// with parts of the drawing switched off in some phases, and prints the frame
// rate the real renderer (GPU or CPU) reached in each. then the app closes.
public partial class MainWindow
{
    private void StartFrameBench()
    {
        if (Environment.GetEnvironmentVariable("DM_FRAMEBENCH") != "1") return;
        Opened += (_, _) => DispatcherTimer.RunOnce(() =>
        {
            var given = Environment.GetEnvironmentVariable("DM_FRAMEBENCH_MAP");
            if ((string.IsNullOrEmpty(given) ? LastCampaignPath() : given) is { } p) LoadCampaignFrom(p);
            DispatcherTimer.RunOnce(RunFrameBench, TimeSpan.FromSeconds(1.5));
        }, TimeSpan.FromSeconds(1));
    }

    private void RunFrameBench()
    {
        Canvas.AutoFit();
        Canvas.FinishGlide();
        double fit = Canvas.ViewScale;
        var center = Canvas.ViewCenter;
        int shadowWas = _settings.WallShadow, gridWas = _settings.FloorGridOpacity;
        var phases = new List<(string name, bool zoom, Action setup)>
        {
            ("zoom", true, () => { }),
            ("pan", false, () => { }),
            ("zoom, no wall shadow", true, () => _settings.WallShadow = 0),
            ("zoom, no floor grid", true, () => { _settings.WallShadow = shadowWas; _settings.FloorGridOpacity = 0; }),
            ("zoom, no grid dots", true, () => { _settings.FloorGridOpacity = gridWas; MapCanvas.BenchSkip = "dots"; }),
            ("zoom, no labels", true, () => MapCanvas.BenchSkip = "labels"),
            ("zoom, no walls or doors", true, () => MapCanvas.BenchSkip = "walls"),
            ("zoom, none of those", true, () => { MapCanvas.BenchSkip = "dots,labels,walls"; _settings.WallShadow = 0; _settings.FloorGridOpacity = 0; }),
            ("zoom again", true, () => { MapCanvas.BenchSkip = ""; _settings.WallShadow = shadowWas; _settings.FloorGridOpacity = gridWas; }),
        };
        int phase = -1;
        var stamps = new List<TimeSpan>();
        DateTime phaseStart = DateTime.Now;
        Console.WriteLine($"FRAMEBENCH map {Canvas.Document.Cells.Count} cells, {Canvas.Document.Labels.Count} labels, window {Canvas.Bounds.Width:0}x{Canvas.Bounds.Height:0}, fit zoom {fit:0.00}, renderer {(Program.CpuRendering ? "cpu" : "gpu (default)")}");
        void Next()
        {
            if (phase >= 0 && stamps.Count > 2)
            {
                var gaps = stamps.Zip(stamps.Skip(1), (a, b) => (b - a).TotalMilliseconds).OrderBy(x => x).ToList();
                double fps = (gaps.Count) / (stamps[^1] - stamps[0]).TotalSeconds;
                Console.WriteLine($"FRAMEBENCH {phases[phase].name,-26} {fps,6:0.0} fps   median {gaps[gaps.Count / 2],5:0.0} ms   worst 5% {gaps[(int)(gaps.Count * 0.95)],5:0.0} ms");
            }
            phase++;
            stamps.Clear();
            if (phase >= phases.Count) { Console.WriteLine("FRAMEBENCH done"); Close(); return; }
            phases[phase].setup();
            phaseStart = DateTime.Now;
        }
        Next();
        void Frame(TimeSpan t)
        {
            if (phase >= phases.Count) return;
            double s = (DateTime.Now - phaseStart).TotalSeconds;
            if (s > 0.3) stamps.Add(t); // skip the first frames of a phase
            if (phases[phase].zoom)
                Canvas.GlideTo(fit * (1.15 + 0.15 * Math.Sin(s * 3)), center, false);
            else
                Canvas.GlideTo(fit * 1.15, center + new Vector(3 * Math.Sin(s * 3), 2 * Math.Cos(s * 3)), false);
            if (s > 4) Next();
            RequestAnimationFrame(Frame);
        }
        RequestAnimationFrame(Frame);
    }
}
