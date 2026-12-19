using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace DungeonMapper.Models;

/// sight fog (Agent.md "Dungeon Crawl Game Design", vision): the cells the
/// heroes see. A hero is a pawn of a Player type that players see (not DM
/// only). Sight goes from its cell's center, stopped by walls and closed
/// doors (see-through door types and the door padding as the sight tool),
/// not by pawns, out to the map's light radius. A floor cell is seen when its
/// center or a point near one of its corners is.
public static class SightFog
{
    private sealed class Cached
    {
        public long Key;
        public HashSet<CellKey> Lit = new();
    }

    private static readonly ConditionalWeakTable<MapDocument, Cached> Cache = new();

    /// the heroes of a map: pawns players see whose type is a Player type
    public static IEnumerable<Pawn> Heroes(MapDocument doc, PawnLibrary lib) =>
        doc.Pawns.Values.Where(p => !p.DmOnly && PlayerPawns.Controlled(lib.Find(p.TemplateId)));

    /// the cells the map's heroes see now; empty when sight fog is off or no hero stands on it
    public static HashSet<CellKey> Lit(MapDocument doc, PawnLibrary lib, Func<string, bool>? seeThrough = null, double doorPadCells = 0)
    {
        if (doc.Fog is not { } fog || doc.Backdrop is not null) return new();
        var heroes = Heroes(doc, lib).Select(p => p.Cell).OrderBy(c => c.X).ThenBy(c => c.Y).ToList();
        long key = Sight.Fingerprint(doc);
        unchecked
        {
            key = key * 31 + fog.RadiusFeet;
            key = key * 31 + doorPadCells.GetHashCode();
            foreach (var c in heroes) key = (key * 31 + c.X) * 31 + c.Y;
            foreach (var d in doc.AllDoors()) if (seeThrough?.Invoke(d.Type) == true) key = key * 31 + d.Type.GetHashCode();
        }
        var cached = Cache.GetOrCreateValue(doc);
        if (cached.Key == key && key != 0) return new HashSet<CellKey>(cached.Lit);

        var lit = new HashSet<CellKey>();
        if (heroes.Count > 0)
        {
            var floor = doc.FloorCells();
            var segs = Sight.Blockers(doc, doorPadCells, seeThrough);
            double r = fog.RadiusFeet / 5.0;
            if (r <= 0)
            {
                // as far as the walls let them: past the far corner of the map
                int x0 = floor.Min(c => c.X), y0 = floor.Min(c => c.Y), x1 = floor.Max(c => c.X), y1 = floor.Max(c => c.Y);
                r = Math.Sqrt(Math.Pow(x1 - x0 + 2, 2) + Math.Pow(y1 - y0 + 2, 2));
            }
            foreach (var h in heroes)
            {
                double ox = h.X + 0.5, oy = h.Y + 0.5;
                var poly = Sight.Visible(ox, oy, r, segs);
                int reach = (int)Math.Ceiling(r) + 1;
                for (int x = h.X - reach; x <= h.X + reach; x++)
                    for (int y = h.Y - reach; y <= h.Y + reach; y++)
                    {
                        var c = new CellKey(x, y);
                        if (lit.Contains(c) || !floor.Contains(c)) continue;
                        if (Seen(poly, x, y)) lit.Add(c);
                    }
                lit.Add(h);
            }
        }
        cached.Key = key;
        cached.Lit = lit;
        return new HashSet<CellKey>(lit);
    }

    /// with the campaign's see-through door types and the sight door padding setting
    public static HashSet<CellKey> Lit(MapDocument doc, PawnLibrary lib, CampaignPresets presets, AppSettings settings) =>
        Lit(doc, lib, n => presets.FindDoorType(n).SeeThrough, Pad(settings));

    public static int Remember(MapDocument doc, PawnLibrary lib, CampaignPresets presets, AppSettings settings) =>
        Remember(doc, lib, n => presets.FindDoorType(n).SeeThrough, Pad(settings));

    private static double Pad(AppSettings s) => Math.Clamp(s.SightDoorPadding, 0, AppSettings.MaxSightDoorPadding) / 60.0;

    /// reveals what the heroes see (it stays revealed, dimmed for players once
    /// out of sight): the cells newly revealed
    public static int Remember(MapDocument doc, PawnLibrary lib, Func<string, bool>? seeThrough = null, double doorPadCells = 0)
    {
        if (doc.Fog is null) return 0;
        var add = Lit(doc, lib, seeThrough, doorPadCells).Where(c => !doc.Revealed.Contains(c)).ToList();
        return add.Count == 0 ? 0 : doc.SetRevealed(add, true);
    }

    // a cell is seen when its center or a point a little in from a corner is
    // inside the visible polygon (a cell half behind a wall corner still shows)
    private static bool Seen(List<(double x, double y)> poly, int x, int y)
    {
        foreach (var (fx, fy) in Probes)
            if (Inside(poly, x + fx, y + fy)) return true;
        return false;
    }

    private static readonly (double, double)[] Probes = { (0.5, 0.5), (0.15, 0.15), (0.85, 0.15), (0.15, 0.85), (0.85, 0.85) };

    private static bool Inside(List<(double x, double y)> poly, double px, double py)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var (xi, yi) = poly[i];
            var (xj, yj) = poly[j];
            if ((yi > py) != (yj > py) && px < (xj - xi) * (py - yi) / (yj - yi) + xi) inside = !inside;
        }
        return inside;
    }
}
