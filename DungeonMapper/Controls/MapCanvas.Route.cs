using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using DungeonMapper.Models;

namespace DungeonMapper.Controls;

// the route preview (see Agent.md "Route Design"). while a pawn is dragged
// with the select or pawn tool (a joined player: their own pawn with the
// pawn tool), a dotted circle marks where it started and a dotted line shows
// the cheapest route to the cell under the cursor, with its length in feet.
// green, orange from the first closed door or pawn in the way, red from the
// first locked door. no route: a red dotted straight line. reading only:
// nothing here changes a move, and nothing is sent to anyone.
//  - a player's route is worked out from their own copy of the map, which
//    holds only what they have been shown, over the cells they have seen.
//    nothing hidden can shape it or be counted
//  - the geometry is Models/Route.cs, cached until the map changes
public sealed partial class MapCanvas
{
    // a route shown without a drag (the settings demo and tests)
    private (CellKey from, CellKey to)? _routeShown;

    /// shows the route between two cells as if a pawn were dragged
    public void ShowRoute(CellKey from, CellKey to)
    {
        _routeShown = (from, to);
        InvalidateVisual();
    }

    public void ClearRoute()
    {
        if (_routeShown is null) return;
        _routeShown = null;
        InvalidateVisual();
    }

    // the drag's start and the cell under the cursor, or null
    private (CellKey from, CellKey to)? RouteEnds()
    {
        if (_routeShown is { } shown) return shown;
        if (!Settings.RouteOn || _preview is not null) return null;
        if (_remote is not null)
            return PlayerPawnsActive && _playerFrom is CellKey f && _playerOver is CellKey o && o != f ? (f, o) : null;
        if (_pawnDragging && _pawnDragPawn is not null && Mode is ToolMode.Select or ToolMode.Pawn && _pawnDragEnd != _pawnDragStart)
            return (_pawnDragStart, _pawnDragEnd);
        return null;
    }

    private Route.Map? _routeMap;
    private (MapDocument doc, long print, bool player, int bw, int bh, double bx, double by, double cell)? _routeMapKey;
    private RouteResult? _routeCache;
    private (MapDocument doc, long print, CellKey from, CellKey to, bool pawns, bool pathfinder)? _routeKey;

    /// the route being shown, or null with none or no way through (the
    /// readout; tests)
    public RouteResult? RouteNow() => RouteEnds() is { } ends ? RouteFor(ends.from, ends.to) : null;

    private RouteResult? RouteFor(CellKey from, CellKey to)
    {
        var doc = Document;
        bool player = _remote is not null;
        long print = Sight.Fingerprint(doc);
        var b = doc.Backdrop;
        var mapKey = (doc, print, player, b?.Width ?? 0, b?.Height ?? 0, (double)(b?.OffsetX ?? 0), (double)(b?.OffsetY ?? 0), (double)(b?.CellPx ?? 0));
        bool pawns = Settings.RoutePawns, pathfinder = Settings.RoutePathfinderDiagonals;
        var key = (doc, print, from, to, pawns, pathfinder);
        if (_routeKey == key) return _routeCache;
        if (_routeMap is null || _routeMapKey != mapKey)
        {
            // the DM walks any floor or picture; a player only what they have
            // seen (their copy has nothing else, and its Revealed is the seen cells)
            Func<CellKey, bool> walk = player
                ? c => PlayerPawns.Ground(doc, c) && PlayerPawns.Shown(doc, c)
                : c => PlayerPawns.Ground(doc, c);
            _routeMap = new Route.Map(doc, walk);
            _routeMapKey = mapKey;
        }
        // the moving pawn lifts off its cell; the DM's map holds hidden pawns
        // too (the DM sees them), a player's copy only the ones they see
        HashSet<CellKey>? cells = null;
        if (pawns)
        {
            cells = new HashSet<CellKey>(doc.Pawns.Keys);
            cells.Remove(from);
            cells.Remove(to);
        }
        _routeCache = _routeMap.Find(from, to, cells, pathfinder);
        _routeKey = key;
        return _routeCache;
    }

    private Color RouteClearColor => Color.FromRgb((byte)Settings.RouteClearR, (byte)Settings.RouteClearG, (byte)Settings.RouteClearB);
    private Color RouteClosedColor => Color.FromRgb((byte)Settings.RouteClosedR, (byte)Settings.RouteClosedG, (byte)Settings.RouteClosedB);
    private Color RouteLockedColor => Color.FromRgb((byte)Settings.RouteLockedR, (byte)Settings.RouteLockedG, (byte)Settings.RouteLockedB);
    private Color RouteLevelColor(int level) => level >= 2 ? RouteLockedColor : level == 1 ? RouteClosedColor : RouteClearColor;

    /// "35 ft · 2 closed doors · 1 pawn in the way"
    public static string RouteText(RouteResult r)
    {
        var parts = new List<string> { $"{r.Feet} ft" };
        if (r.LockedDoors > 0) parts.Add(r.LockedDoors == 1 ? "1 locked door" : $"{r.LockedDoors} locked doors");
        if (r.ClosedDoors > 0) parts.Add(r.ClosedDoors == 1 ? "1 closed door" : $"{r.ClosedDoors} closed doors");
        if (r.Pawns > 0) parts.Add(r.Pawns == 1 ? "1 pawn in the way" : $"{r.Pawns} pawns in the way");
        return string.Join(" · ", parts);
    }

    public const string NoRouteText = "no route";

    // drawn under the drag ghost, over the pawns
    private void DrawRoute(DrawingContext ctx)
    {
        if (RouteEnds() is not var (from, to)) return;
        var route = RouteFor(from, to);
        var a = WorldToScreen(from.X + 0.5, from.Y + 0.5);
        var b = WorldToScreen(to.X + 0.5, to.Y + 0.5);
        double width = 2.5;
        var dots = new DashStyle(new double[] { 1.2, 1.2 }, 0);
        var under = new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), width + 2) { LineJoin = PenLineJoin.Round };
        Color end;
        if (route is null)
        {
            end = RouteLockedColor;
            ctx.DrawLine(under, a, b);
            ctx.DrawLine(new Pen(new SolidColorBrush(end), width, dots), a, b);
        }
        else
        {
            end = RouteLevelColor(route.Level);
            // one line per color, so the dots run on through the corners
            var runs = new List<(int level, List<Point> pts)>();
            foreach (var p in route.Pieces)
            {
                var pa = WorldToScreen(p.Ax, p.Ay);
                var pb = WorldToScreen(p.Bx, p.By);
                if (runs.Count == 0 || runs[^1].level != p.Level) runs.Add((p.Level, new List<Point> { pa }));
                runs[^1].pts.Add(pb);
            }
            foreach (var (_, pts) in runs) ctx.DrawGeometry(null, under, Polyline(pts));
            foreach (var (level, pts) in runs)
                ctx.DrawGeometry(null, new Pen(new SolidColorBrush(RouteLevelColor(level)), width, dots) { LineJoin = PenLineJoin.Round }, Polyline(pts));
        }
        // the start: a dotted circle where the pawn was
        double r = _scale * 0.5; // just outside the pawn and its status ring
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), width + 2), a, r, r);
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(route is null ? RouteLockedColor : RouteClearColor), width, dots), a, r, r);

        var text = route is null ? NoRouteText : RouteText(route);
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Inter", FontStyle.Normal, FontWeight.Bold), 13, Brushes.White);
        double w = ft.Width + 10, h = ft.Height + 4;
        var box = new Rect(b.X + _scale * 0.5 + 4, b.Y - h - _scale * 0.3, w, h);
        ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(210, 12, 12, 16)), new Pen(new SolidColorBrush(end), 1), box, 4, 4);
        ctx.DrawText(ft, new Point(box.X + 5, box.Y + 2));
    }

    private static StreamGeometry Polyline(List<Point> pts)
    {
        var geo = new StreamGeometry();
        using var g = geo.Open();
        g.BeginFigure(pts[0], false);
        for (int i = 1; i < pts.Count; i++) g.LineTo(pts[i]);
        g.EndFigure(false);
        return geo;
    }
}
