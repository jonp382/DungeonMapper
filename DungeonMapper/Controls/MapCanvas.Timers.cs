using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using DungeonMapper.Models;

namespace DungeonMapper.Controls;

// status turn timers (turn tracking): a filled circle in each status's color
// just outside the pawn's ring, at the middle of that status's arc, with the
// turns left inside (∞ for a permanent one, or none: a setting). only on the
// map and only zoomed in near max, where they are readable; drawn after every
// pawn so a neighbour never covers them. reading only. a numbered status
// shows "number|turns" (user, Dec 16: "fear 2 for 6 turns" is 2|6), or just
// its number while turns are not counted; a wide one is a pill.
public sealed partial class MapCanvas
{
    /// pixels per cell from which the timers show (the zoom goes to MaxScale)
    public const double TimerMinScale = 120;

    /// what a timer shows: the turns, "99+" past 99, ∞ for permanent (null =
    /// no timer: a permanent one with the setting off)
    public static string? TimerText(int turns, bool showPermanent) =>
        turns < 0 ? (showPermanent ? "∞" : null) : turns > 99 ? "99+" : turns.ToString(CultureInfo.InvariantCulture);

    /// a status circle's text: a numbered one "number|turns" (turns as
    /// TimerText; just the number while turns are not counted or for a
    /// permanent one with ∞ off), any other its turns while counted. null = none
    public static string? CircleText(int number, int turns, bool timed, bool showPermanent)
    {
        string? t = timed ? TimerText(turns, showPermanent) : null;
        if (number <= 0) return t;
        string n = number > 99 ? "99+" : number.ToString(CultureInfo.InvariantCulture);
        return t is null ? n : $"{n}|{t}";
    }

    /// where timer i of n sits, around a pawn centered at center with ring
    /// radius r and timer radius br (screen units). distance, percent: 0 on
    /// the ring, 50 just touching it from outside, 100 a timer radius clear
    public static Point TimerCenter(Point center, double r, double br, int i, int n, int distance = 50)
    {
        double a = ArcMiddle(i, n) * Math.PI / 180, d = r + br * Math.Clamp(distance, 0, 100) / 50.0;
        return new Point(center.X + d * Math.Cos(a), center.Y + d * Math.Sin(a));
    }

    /// the zoom the timers need. the settings demo map lowers it: its strip
    /// is too short to zoom to 120 (Views/SettingsDemo.cs)
    public double TimerZoom { get; set; } = TimerMinScale;

    /// zoomed in close enough for timers (both modes)
    public bool TimersShown => TimedStatuses && _scale >= TimerZoom;

    /// zoomed in close enough for the circles: timers, or numbered statuses' numbers
    private bool CirclesZoom => _scale >= TimerZoom;

    /// status turns count down (an addon does it, MainWindow.AddonUi.cs):
    /// without one statuses have no timers. the settings demo map always shows them
    public bool TimedStatuses { get; set; }

    /// whether pawn p at cell c shows its timers: every pawn, or with the
    /// hover setting only the one under the cursor (any tool)
    public bool TimersOn(CellKey c) => CirclesZoom && (!Settings.StatusTimersOnHover || CursorCell == c);

    /// the cursor moved to another cell: in hover mode, redraw when a pawn's
    /// timers come or go
    private void HoverTimers(CellKey? before)
    {
        if (before == CursorCell) return;
        // a hovered pawn shows its whole name: redraw moving onto or off one
        bool names = Settings.ShowPawnNames && _scale >= 14;
        if (!names && (!Settings.StatusTimersOnHover || !CirclesZoom)) return;
        if ((before is { } b && Document.Pawns.ContainsKey(b)) || (CursorCell is { } n && Document.Pawns.ContainsKey(n)))
            InvalidateVisual();
    }

    private void DrawStatusTimers(DrawingContext ctx, Point topLeft, Point bottomRight, DateTime now)
    {
        if (!CirclesZoom) return;
        double r = _scale * 0.42, br = _scale * 0.12;
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(230, 12, 12, 16)), Math.Max(1.5, _scale * 0.012));
        foreach (var (c, p) in Document.Pawns)
        {
            if (p.Statuses.Count == 0 || !TimersOn(c)) continue;
            if (!_slides.ContainsKey(c) && (c.X + 2 < topLeft.X || c.X - 1 > bottomRight.X || c.Y + 2 < topLeft.Y || c.Y - 1 > bottomRight.Y)) continue;
            var ring = RingStatuses(Presets, p.Statuses);
            var center = WorldToScreen(c.X + 0.5, c.Y + 0.5) + PawnShift(c, now); // sliding pawns take their timers along
            for (int i = 0; i < ring.Count; i++)
            {
                var st = ring[i];
                var entry = p.Statuses.First(e => e.Name == st.Name);
                string? text = CircleText(entry.Number, entry.Turns, TimedStatuses, Settings.ShowPermanentTimers);
                if (text is null) continue;
                var at = TimerCenter(center, r, br, i, ring.Count, Settings.TimerDistance);
                var fill = Color.FromRgb((byte)st.R, (byte)st.G, (byte)st.B);
                // dark text on light colors, white on dark ones
                double lum = 0.299 * st.R + 0.587 * st.G + 0.114 * st.B;
                double fs = br * (text.Length <= 1 ? 1.25 : text.Length == 2 ? 1.0 : 0.85);
                var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Inter", FontStyle.Normal, FontWeight.Bold), fs, lum > 150 ? Brushes.Black : Brushes.White);
                // a circle, or a pill as wide as a longer text ("2|6")
                double halfW = Math.Max(br, ft.Width / 2 + br * 0.35);
                if (halfW <= br) ctx.DrawEllipse(new SolidColorBrush(fill), edge, at, br, br);
                else ctx.DrawRectangle(new SolidColorBrush(fill), edge, new Rect(at.X - halfW, at.Y - br, halfW * 2, br * 2), br, br);
                ctx.DrawText(ft, new Point(at.X - ft.Width / 2, at.Y - ft.Height / 2));
            }
        }
    }
}
