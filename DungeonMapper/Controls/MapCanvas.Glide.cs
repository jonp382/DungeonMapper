using System;
using Avalonia;
using Avalonia.Threading;

namespace DungeonMapper.Controls;

// eased zoom and pan to an area of the map. first used by the settings demo
// map (Dec 4); the eased zoom todo can use it for zoom to fit and jumps.
public partial class MapCanvas
{
    public const double GlideMs = 350;
    private DispatcherTimer? _glideTimer;
    private DateTime _glideStart;
    private (double scale, Point center) _glideFrom, _glideTo;

    /// the world area the last ShowArea asked for (cells), null before any
    public Rect? ShowAreaTarget { get; private set; }

    /// the margin (cells, both sides together) the last ShowArea used
    public double ShowAreaMargin { get; private set; } = 1;

    /// fits the world rectangle (in cells) into the view with margin cells
    /// of room around it in all (half each side). animate glides there with
    /// an ease in and out, else jumps.
    public void ShowArea(Rect world, bool animate, double margin = 1)
    {
        ShowAreaTarget = world;
        ShowAreaMargin = margin;
        double availW = Bounds.Width > 0 ? Bounds.Width : 800;
        double availH = Bounds.Height > 0 ? Bounds.Height : 600;
        double scale = Math.Clamp(Math.Min(availW / (world.Width + margin), availH / (world.Height + margin)), MinScale, MaxScale);
        var center = world.Center;
        if (!animate || Bounds.Width <= 0)
        {
            _glideTimer?.Stop();
            SetView(scale, center);
            return;
        }
        _glideFrom = (_scale, ViewCenter);
        _glideTo = (scale, center);
        _glideStart = DateTime.Now;
        if (_glideTimer is null)
        {
            _glideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            _glideTimer.Tick += (_, _) => GlideStep();
        }
        _glideTimer.Start();
    }

    /// jumps to the end of a glide in progress (tests: timers do not tick headless)
    public void FinishGlide()
    {
        if (_glideTimer is not { IsEnabled: true }) return;
        _glideTimer.Stop();
        SetView(_glideTo.scale, _glideTo.center);
    }

    private Point ViewCenter
    {
        get
        {
            double availW = Bounds.Width > 0 ? Bounds.Width : 800;
            double availH = Bounds.Height > 0 ? Bounds.Height : 600;
            return new Point(_offset.X + availW / (2 * _scale), _offset.Y + availH / (2 * _scale));
        }
    }

    private void SetView(double scale, Point center)
    {
        double availW = Bounds.Width > 0 ? Bounds.Width : 800;
        double availH = Bounds.Height > 0 ? Bounds.Height : 600;
        _scale = scale;
        _offset = new Point(center.X - availW / (2 * scale), center.Y - availH / (2 * scale));
        InvalidateVisual();
    }

    private void GlideStep()
    {
        double t = Math.Clamp((DateTime.Now - _glideStart).TotalMilliseconds / GlideMs, 0, 1);
        // ease in and out (cubic)
        double e = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        // zoom moves evenly in log space, so zooming in and out feel the same speed
        double scale = Math.Exp(Math.Log(_glideFrom.scale) + (Math.Log(_glideTo.scale) - Math.Log(_glideFrom.scale)) * e);
        var c = _glideFrom.center + (_glideTo.center - _glideFrom.center) * e;
        SetView(scale, c);
        if (t >= 1) _glideTimer!.Stop();
    }
}
