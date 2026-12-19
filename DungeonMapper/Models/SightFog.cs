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
    // what each hero cell sees, for one state of the walls, doors and radius
    private sealed class Cached
    {
        public long Key;
        public Dictionary<CellKey, HashSet<CellKey>> ByHero = new();
    }

    private static readonly ConditionalWeakTable<MapDocument, Cached> Cache = new();

    /// the heroes of a map: pawns players see whose type is a Player type
    public static IEnumerable<Pawn> Heroes(MapDocument doc, PawnLibrary lib) =>
        doc.Pawns.Values.Where(p => !p.DmOnly && PlayerPawns.Controlled(lib.Find(p.TemplateId)));

    /// a player's heroes: the Player types they play (PawnTemplate.PlayedBy)
    public static bool PlayedBy(PawnTemplate? t, string player) =>
        player.Length == 0 ? t?.PlayedBy is null : t?.PlayedBy is { } by && string.Equals(by, player, StringComparison.OrdinalIgnoreCase);

    /// the cells the map's heroes see now (only those of player when given:
    /// the heroes that player plays; "" = the heroes nobody plays); empty
    /// when sight fog is off
    public static HashSet<CellKey> Lit(MapDocument doc, PawnLibrary lib, Func<string, bool>? seeThrough = null, double doorPadCells = 0,
        string? player = null)
    {
        var lit = new HashSet<CellKey>();
        if (doc.Fog is null || doc.Backdrop is not null) return lit;
        foreach (var h in Heroes(doc, lib))
            if (player is null || PlayedBy(lib.Find(h.TemplateId), player))
                lit.UnionWith(SeenFrom(doc, h.Cell, seeThrough, doorPadCells));
        return lit;
    }

    // the floor cells seen from a hero standing on cell h (cached while the
    // walls, doors and radius stay the same)
    private static HashSet<CellKey> SeenFrom(MapDocument doc, CellKey h, Func<string, bool>? seeThrough, double doorPadCells)
    {
        var fog = doc.Fog!;
        long key = Sight.Fingerprint(doc);
        unchecked
        {
            key = key * 31 + fog.RadiusFeet;
            key = key * 31 + doorPadCells.GetHashCode();
            foreach (var d in doc.AllDoors()) if (seeThrough?.Invoke(d.Type) == true) key = key * 31 + d.Type.GetHashCode();
        }
        var cached = Cache.GetOrCreateValue(doc);
        if (cached.Key != key) { cached.Key = key; cached.ByHero = new(); }
        if (cached.ByHero.TryGetValue(h, out var known)) return known;

        var lit = CellsSeen(doc, h, fog.RadiusFeet, seeThrough, doorPadCells);
        if (cached.ByHero.Count > 256) cached.ByHero.Clear(); // heroes walk far: keep it small
        cached.ByHero[h] = lit;
        return lit;
    }

    /// the floor cells seen from cell h out to radiusFeet (0: as far as the
    /// walls let them), h itself always. closed doors block unless see-through
    public static HashSet<CellKey> CellsSeen(MapDocument doc, CellKey h, int radiusFeet, Func<string, bool>? seeThrough = null, double doorPadCells = 0)
    {
        var lit = new HashSet<CellKey> { h };
        var floor = doc.FloorCells();
        if (floor.Count > 0)
        {
            var segs = Sight.Blockers(doc, doorPadCells, seeThrough);
            double r = radiusFeet / 5.0;
            if (r <= 0)
            {
                // as far as the walls let them: past the far corner of the map
                int x0 = floor.Min(c => c.X), y0 = floor.Min(c => c.Y), x1 = floor.Max(c => c.X), y1 = floor.Max(c => c.Y);
                r = Math.Sqrt(Math.Pow(Math.Max(x1, h.X) - Math.Min(x0, h.X) + 2, 2) + Math.Pow(Math.Max(y1, h.Y) - Math.Min(y0, h.Y) + 2, 2));
            }
            var poly = Sight.Visible(h.X + 0.5, h.Y + 0.5, r, segs);
            int reach = (int)Math.Ceiling(r) + 1;
            for (int x = h.X - reach; x <= h.X + reach; x++)
                for (int y = h.Y - reach; y <= h.Y + reach; y++)
                {
                    var c = new CellKey(x, y);
                    if (floor.Contains(c) && Seen(poly, x, y)) lit.Add(c);
                }
        }
        return lit;
    }

    /// whether a straight line from the center of a to the center of b
    /// crosses no wall or closed door (see-through doors let it through)
    public static bool LineClear(MapDocument doc, CellKey a, CellKey b, Func<string, bool>? seeThrough = null, double doorPadCells = 0)
    {
        if (a == b) return true;
        var segs = Sight.Blockers(doc, doorPadCells, seeThrough);
        var (res, _) = Sight.Line(a.X + 0.5, a.Y + 0.5, b.X + 0.5, b.Y + 0.5, double.MaxValue, segs, Array.Empty<(double, double)>());
        return res != SightLine.Blocked;
    }

    /// with the campaign's see-through door types and the sight door padding setting
    public static HashSet<CellKey> Lit(MapDocument doc, PawnLibrary lib, CampaignPresets presets, AppSettings settings, string? player = null) =>
        Lit(doc, lib, n => presets.FindDoorType(n).SeeThrough, Pad(settings), player);

    public static int Remember(MapDocument doc, PawnLibrary lib, CampaignPresets presets, AppSettings settings) =>
        Remember(doc, lib, n => presets.FindDoorType(n).SeeThrough, Pad(settings));

    private static double Pad(AppSettings s) => Math.Clamp(s.SightDoorPadding, 0, AppSettings.MaxSightDoorPadding) / 60.0;

    /// remembers what the heroes see (it stays, dimmed once out of sight).
    /// shared view: revealed to every player. each player their own view:
    /// what a played hero sees goes to its player's memory (MapDocument.SeenBy),
    /// what a hero nobody plays sees is revealed to everyone. how many cells
    /// were new
    public static int Remember(MapDocument doc, PawnLibrary lib, Func<string, bool>? seeThrough = null, double doorPadCells = 0)
    {
        if (doc.Fog is not { } fog || doc.Backdrop is not null) return 0;
        int n = 0;
        var toAll = new List<CellKey>();
        foreach (var h in Heroes(doc, lib))
        {
            var seen = SeenFrom(doc, h.Cell, seeThrough, doorPadCells);
            if (!fog.Shared && lib.Find(h.TemplateId)?.PlayedBy is { } who)
            {
                if (!doc.SeenBy.TryGetValue(who, out var mine)) doc.SeenBy[who] = mine = new HashSet<CellKey>();
                foreach (var c in seen) if (!doc.Revealed.Contains(c) && mine.Add(c)) n++;
            }
            else toAll.AddRange(seen.Where(c => !doc.Revealed.Contains(c)));
        }
        if (toAll.Count > 0) n += doc.SetRevealed(toAll.Distinct().ToList(), true);
        return n;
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
