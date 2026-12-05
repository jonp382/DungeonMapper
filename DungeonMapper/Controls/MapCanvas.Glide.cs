using System;
using Avalonia;
using Avalonia.Threading;

namespace DungeonMapper.Controls;

// eased zoom and pan to an area of the map: the settings demo map (Dec 4),
// zoom to fit and the jumps to a pawn, a ping or a combat row (Dec 5). a
// mouse pan or wheel zoom stops a glide where it is.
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
        GlideTo(scale, world.Center, animate);
    }

    /// moves the view to a zoom and a world point in the middle, gliding
    /// there (ease in and out) or jumping
    public void GlideTo(double scale, Point center, bool animate)
    {
        StopWheelZoom();
        scale = Math.Clamp(scale, MinScale, MaxScale);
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

    /// a glide is under way
    public bool Gliding => _glideTimer is { IsEnabled: true };

    /// the user took the view (a pan or a wheel zoom): the glide stops where it is
    private void StopGlide() => _glideTimer?.Stop();

    /// jumps to the end of a glide in progress (tests: timers do not tick headless)
    public void FinishGlide()
    {
        if (_glideTimer is not { IsEnabled: true }) return;
        _glideTimer.Stop();
        SetView(_glideTo.scale, _glideTo.center);
    }

    public Point ViewCenter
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

    // ---- smooth wheel zoom (user, Dec 5) ----
    // each notch still zooms by WheelStep, but onto a target the view eases
    // toward, so spinning the wheel several notches flows instead of
    // stepping. the world point under the mouse stays under it.
    public const double WheelStep = 1.15;
    private const double WheelEaseMs = 70; // time constant: most of the way in ~150 ms
    private DispatcherTimer? _wheelTimer;
    private DateTime _wheelLast;
    private double _wheelTarget;
    private Point _wheelAnchorWorld, _wheelAnchorScreen;

    /// the zoom the wheel is easing toward (the current zoom when idle)
    public double WheelZoomTarget => _wheelTimer is { IsEnabled: true } ? _wheelTarget : _scale;

    /// one wheel notch at a screen point: +1 in, -1 out
    public void WheelZoom(Point screen, int notches)
    {
        StopGlide();
        double from = WheelZoomTarget;
        _wheelTarget = Math.Clamp(from * Math.Pow(WheelStep, notches), MinScale, MaxScale);
        // the anchor is where the mouse is now, on the view as it is now
        _wheelAnchorScreen = screen;
        _wheelAnchorWorld = ScreenToWorld(screen);
        if (_wheelTimer is null)
        {
            _wheelTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            _wheelTimer.Tick += (_, _) => WheelStepNow();
        }
        if (!_wheelTimer.IsEnabled) { _wheelLast = DateTime.Now; _wheelTimer.Start(); }
    }

    private void WheelStepNow()
    {
        var now = DateTime.Now;
        double dt = (now - _wheelLast).TotalMilliseconds;
        _wheelLast = now;
        double k = 1 - Math.Exp(-dt / WheelEaseMs);
        double ls = Math.Log(_scale), lt = Math.Log(_wheelTarget);
        double next = Math.Abs(lt - ls) < 0.002 ? _wheelTarget : Math.Exp(ls + (lt - ls) * k);
        SetWheelScale(next);
        if (next == _wheelTarget) _wheelTimer!.Stop();
    }

    private void SetWheelScale(double scale)
    {
        _scale = scale;
        _offset = new Point(_wheelAnchorWorld.X - _wheelAnchorScreen.X / _scale, _wheelAnchorWorld.Y - _wheelAnchorScreen.Y / _scale);
        InvalidateVisual();
    }

    /// a pan or a set zoom takes over: the wheel zoom stops where it is
    private void StopWheelZoom() => _wheelTimer?.Stop();

    /// jumps to the end of a wheel zoom in progress (tests: timers do not tick headless)
    public void FinishWheelZoom()
    {
        if (_wheelTimer is not { IsEnabled: true }) return;
        _wheelTimer.Stop();
        SetWheelScale(_wheelTarget);
    }
}
