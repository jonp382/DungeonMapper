using System;
using System.Collections.Generic;
using System.Linq;

namespace DungeonMapper.Models;

/// multiplayer: the pawns a joined player may place, move, set the status of
/// and keep formations of: every pawn with the Player affiliation, hero or
/// not. Ally, Enemy and Neutral pawns are the DM's. the player's app checks
/// with these to refuse early; the DM's app checks again on the real map
/// (with its own library) and applies.
public static class PlayerPawns
{
    public const string HiddenHero = "the DM has that hero hidden";

    public static bool Controlled(PawnTemplate? t) =>
        t is not null && PawnTemplate.NormalizeAffiliation(t.Affiliation) == "Player";

    /// a cell players see: revealed (drawn maps, and the players' copy of a
    /// picture map), or with its center in the picture's revealed part (the
    /// DM's picture map), as PlayerView decides what to send
    public static bool Shown(MapDocument doc, CellKey c) =>
        _seenAs is { } a ? a.Shown.Contains(c) : doc.Revealed.Contains(c) || PlayerView.PictureCellShown(doc, c);

    /// what one player sees under sight fog (the DM's app checks their
    /// requests by it): the cells shown to them, and the lit cells where they
    /// see pawns (null: every shown cell)
    public sealed record PlayerSight(HashSet<CellKey> Shown, HashSet<CellKey>? Lit);

    [ThreadStatic] private static PlayerSight? _seenAs;

    /// the checks below judge by what this player sees until disposed
    public static IDisposable SeenAs(PlayerSight? s)
    {
        var before = _seenAs;
        _seenAs = s;
        return new Restore(() => _seenAs = before);
    }

    private sealed class Restore(Action undo) : IDisposable { public void Dispose() => undo(); }

    /// a cell a pawn can stand on: floor, or anywhere over a picture map's picture
    public static bool Ground(MapDocument doc, CellKey c) =>
        doc.IsFloorCell(c) || (doc.Backdrop is { } b && PlayerView.OnPicture(b, c));

    /// a pawn the players see: not DM only, on a shown cell
    public static bool Visible(MapDocument doc, Pawn p) =>
        !p.DmOnly && Shown(doc, p.Cell) && (_seenAs?.Lit is not { } lit || lit.Contains(p.Cell));

    // shown ground: where a player may put a pawn, if nothing is on it
    private static bool OpenGround(MapDocument doc, CellKey c) => Shown(doc, c) && Ground(doc, c);

    // only pawns players can see block them (user, Dec 8): refusing a move
    // onto a hidden pawn told players where it stood. the DM's app moves a
    // hidden pawn aside instead (MakeRoom)
    private static bool Blocks(MapDocument doc, CellKey c) => doc.Pawns.TryGetValue(c, out var p) && Visible(doc, p);

    // where a player may put a pawn: revealed floor with no pawn they see on it
    private static string? CheckTarget(MapDocument doc, CellKey to)
    {
        if (!OpenGround(doc, to)) return "pawns can only go onto revealed floor";
        if (Blocks(doc, to)) return "that cell already has a pawn";
        return null;
    }

    /// a hidden pawn moved off a cell a player's pawn lands on
    public sealed record SteppedAside(string TemplateId, CellKey From, CellKey To);

    /// the cells of this map's copies of the heroes among these templates
    /// (they come off their cells when placed or deployed)
    public static IEnumerable<CellKey> HeroCells(MapDocument doc, PawnLibrary lib, IEnumerable<string> templateIds)
    {
        var heroes = templateIds.Where(id => lib.Find(id)?.Hero == true).ToHashSet();
        return doc.Pawns.Where(kv => heroes.Contains(kv.Value.TemplateId)).Select(kv => kv.Key).ToList();
    }

    // offsets around a cell, nearest first (ties top to bottom, left to right)
    private const int AsideRadius = 30;
    private static readonly (int dx, int dy)[] AsideOrder = Enumerable.Range(-AsideRadius, 2 * AsideRadius + 1)
        .SelectMany(dy => Enumerable.Range(-AsideRadius, 2 * AsideRadius + 1).Select(dx => (dx, dy)))
        .Where(o => o != (0, 0))
        .OrderBy(o => o.dx * o.dx + o.dy * o.dy).ThenBy(o => o.dy).ThenBy(o => o.dx).ToArray();

    /// the DM's app, after a check passed and before applying: each pawn
    /// players can not see on a landing cell moves to the nearest free
    /// ground (no pawn, not a landing, not a cell a moving pawn leaves),
    /// keeping everything else about it. players see nothing happen. null
    /// (and nothing moved) when one has nowhere to go
    public static List<SteppedAside>? MakeRoom(MapDocument doc, IEnumerable<CellKey> landings, IEnumerable<CellKey> leaving)
    {
        var land = landings.ToHashSet();
        var taken = land.Concat(leaving).ToHashSet();
        var plan = new List<(Pawn pawn, CellKey from, CellKey to)>();
        foreach (var c in land.OrderBy(c => c.Y).ThenBy(c => c.X))
        {
            if (!doc.Pawns.TryGetValue(c, out var p) || Visible(doc, p)) continue;
            CellKey? to = null;
            foreach (var (dx, dy) in AsideOrder)
            {
                var n = new CellKey(c.X + dx, c.Y + dy);
                if (taken.Contains(n) || doc.Pawns.ContainsKey(n) || !Ground(doc, n)) continue;
                to = n;
                break;
            }
            if (to is not { } dest) return null;
            taken.Add(dest);
            plan.Add((p, c, dest));
        }
        foreach (var (_, from, _) in plan) doc.Pawns.Remove(from);
        foreach (var (p, _, to) in plan) { p.Cell = to; doc.Pawns[to] = p; }
        return plan.Select(x => new SteppedAside(x.pawn.TemplateId, x.from, x.to)).ToList();
    }

    /// a hero is one of a kind: placing it moves the copy the players see.
    /// a copy they can not see (DM only, unrevealed, or on another map:
    /// onOtherMap) is the DM's secret, so placing it is refused
    private static bool HeroHidden(MapDocument doc, string templateId, bool onOtherMap) =>
        onOtherMap || doc.Pawns.Values.Any(p => p.TemplateId == templateId && !Visible(doc, p));

    /// why a player can not move the pawn at from to to, null when they can
    public static string? CheckMove(MapDocument doc, PawnLibrary lib, CellKey from, CellKey to)
    {
        if (!doc.Pawns.TryGetValue(from, out var p) || !Visible(doc, p)) return "there is no pawn there";
        if (!Controlled(lib.Find(p.TemplateId))) return "only the DM moves that pawn";
        if (from == to) return "that pawn is already there";
        return CheckTarget(doc, to);
    }

    /// why a player can not place the template at to, null when they can.
    /// onOtherMap: the template is a hero placed on another map (the DM's
    /// app knows; the player's passes false)
    public static string? CheckPlace(MapDocument doc, PawnLibrary lib, string templateId, CellKey to, bool onOtherMap = false)
    {
        var t = lib.Find(templateId);
        if (!Controlled(t)) return "only the DM places that pawn";
        if (t!.Hero && HeroHidden(doc, templateId, onOtherMap)) return HiddenHero;
        return CheckTarget(doc, to);
    }

    /// why a player can not set the statuses of the pawn at the cell (empty =
    /// none), null when they can
    public static string? CheckStatus(MapDocument doc, PawnLibrary lib, CampaignPresets presets, CellKey at, IReadOnlyList<PawnStatusEntry> statuses)
    {
        if (!doc.Pawns.TryGetValue(at, out var p) || !Visible(doc, p)) return "there is no pawn there";
        if (!Controlled(lib.Find(p.TemplateId))) return "only the DM changes that pawn";
        if (statuses.Any(s => !presets.PawnStatuses.Any(x => x.Name == s.Name))) return "that status does not exist";
        return null;
    }

    /// why a player can not deploy these pawns (template id, cell), null when
    /// they can. a cell may hold a hero of the deploy, which moves.
    /// onOtherMap tells which heroes are on another map (the DM's app)
    public static string? CheckDeploy(MapDocument doc, PawnLibrary lib, IReadOnlyList<(string id, CellKey cell)> pawns, Func<string, bool>? onOtherMap = null)
    {
        if (pawns.Count == 0) return "no pawns to deploy";
        if (pawns.Select(p => p.cell).Distinct().Count() != pawns.Count) return "two pawns on one cell";
        var heroes = new HashSet<string>();
        foreach (var (id, _) in pawns)
        {
            var t = lib.Find(id);
            if (!Controlled(t)) return "only the DM places some of those pawns";
            if (t!.Hero)
            {
                if (HeroHidden(doc, id, onOtherMap?.Invoke(id) ?? false)) return HiddenHero;
                heroes.Add(id);
            }
        }
        foreach (var (_, cell) in pawns)
        {
            if (!OpenGround(doc, cell)) return "pawns can only go onto revealed floor";
            if (doc.Pawns.TryGetValue(cell, out var occ) && Visible(doc, occ) && !heroes.Contains(occ.TemplateId)) return "a cell already has a pawn";
        }
        return null;
    }

    /// why a player can not move these pawns together (from, to each; a
    /// shift+drag box), null when they can. every pawn is a visible Player
    /// pawn; each landing cell is revealed floor, empty or left by the group
    /// (no swaps, like a single move)
    public static string? CheckMoveMany(MapDocument doc, PawnLibrary lib, IReadOnlyList<(CellKey from, CellKey to)> moves)
    {
        if (moves.Count == 0) return "no pawns to move";
        if (moves.Select(m => m.from).Distinct().Count() != moves.Count) return "a pawn is moved twice";
        if (moves.Select(m => m.to).Distinct().Count() != moves.Count) return "two pawns on one cell";
        var leaving = moves.Select(m => m.from).ToHashSet();
        foreach (var (from, _) in moves)
        {
            if (!doc.Pawns.TryGetValue(from, out var p) || !Visible(doc, p)) return "there is no pawn there";
            if (!Controlled(lib.Find(p.TemplateId))) return "only the DM moves some of those pawns";
        }
        if (moves.All(m => m.from == m.to)) return "those pawns are already there";
        foreach (var (_, to) in moves)
        {
            if (!OpenGround(doc, to)) return "pawns can only go onto revealed floor";
            if (Blocks(doc, to) && !leaving.Contains(to)) return "a cell already has a pawn";
        }
        return null;
    }

    /// moves them all at once (status kept, visible). call CheckMoveMany first
    public static void ApplyMoveMany(MapDocument doc, IReadOnlyList<(CellKey from, CellKey to)> moves)
    {
        var pawns = moves.Select(m => doc.Pawns[m.from]).ToList();
        foreach (var (from, _) in moves) doc.Pawns.Remove(from);
        for (int i = 0; i < moves.Count; i++)
        {
            var moved = pawns[i].MovedTo(moves[i].to);
            moved.DmOnly = false;
            doc.Pawns[moves[i].to] = moved;
        }
    }

    /// moves the pawn (status kept, visible). call CheckMove first
    public static void ApplyMove(MapDocument doc, CellKey from, CellKey to)
    {
        var p = doc.Pawns[from];
        doc.Pawns.Remove(from);
        var moved = p.MovedTo(to);
        moved.DmOnly = false;
        doc.Pawns[to] = moved;
    }

    /// places the pawn, visible. a hero moves from where it stands on this
    /// map, keeping its status; other pawns are a new copy. true when a hero
    /// moved. call CheckPlace first
    public static bool ApplyPlace(MapDocument doc, PawnTemplate t, CellKey to) =>
        ApplyDeploy(doc, new[] { t }, new[] { (t.Id, to) }) > 0;

    /// places all of them in one go (heroes come off their old cells first,
    /// status kept). returns how many heroes moved. call CheckDeploy first
    public static int ApplyDeploy(MapDocument doc, IEnumerable<PawnTemplate> templates, IReadOnlyList<(string id, CellKey cell)> pawns)
    {
        var heroes = templates.Where(t => t.Hero).Select(t => t.Id).ToHashSet();
        var statuses = new Dictionary<string, List<PawnStatusEntry>>();
        var ids = new Dictionary<string, string>(); // a hero keeps its pawn id (the same hero, moved)
        foreach (var (c, p) in doc.Pawns.Where(kv => heroes.Contains(kv.Value.TemplateId)).ToList())
        {
            if (!pawns.Any(x => x.id == p.TemplateId)) continue;
            statuses.TryAdd(p.TemplateId, p.CloneStatuses());
            ids.TryAdd(p.TemplateId, p.Id);
            doc.Pawns.Remove(c);
        }
        foreach (var (id, cell) in pawns)
        {
            var placed = new Pawn { Cell = cell, TemplateId = id, Statuses = statuses.GetValueOrDefault(id) ?? new(), DmOnly = false };
            if (ids.TryGetValue(id, out var heroId)) placed.Id = heroId;
            doc.Pawns[cell] = placed;
        }
        return statuses.Count;
    }

    /// why a player can not keep this formation (all members are theirs)
    public static string? CheckFormation(PawnLibrary lib, Formation f)
    {
        if (string.IsNullOrEmpty(f.Id)) return "that formation has no id";
        if (f.Members.Count == 0) return "a formation needs pawns";
        if (f.Members.Any(m => !Controlled(lib.Find(m.TemplateId)))) return "formations can only hold player pawns";
        return null;
    }
}
