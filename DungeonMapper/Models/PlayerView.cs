using System;
using System.Collections.Generic;
using System.Linq;

namespace DungeonMapper.Models;

/// what a player is sent: the cut down map plus only the library entries,
/// pictures and presets it uses
public sealed class PlayerPackage
{
    public MapDocument Map { get; init; } = new();
    public PawnLibrary Library { get; init; } = new();
    public ObjectLibrary Objects { get; init; } = new();
    public CampaignPresets Presets { get; init; } = new();
    /// addons' campaign data, filtered for players (PlayerView.CampaignData)
    public Dictionary<string, System.Text.Json.Nodes.JsonObject> Campaign { get; init; } = new();
}

/// Builds the players' copy of a map (multiplayer, see Agent.md "Multiplayer
/// Design"). This is the anti-cheat: anything not in the result never leaves
/// the DM's machine. Every item is a fresh copy, nothing is shared with the
/// DM's map.
///  - floor: revealed room cells; flood floors clipped to revealed cells
///  - walls: edges with a revealed cell on at least one side, so a revealed
///    room shows its outline. nothing past them
///  - angled walls: the pieces (between lattice points on the wall) that pass
///    through a revealed cell
///  - doors: on a sent wall and not DM only. vertex doors bring their two
///    straddled walls (a door implies its walls)
///  - stairs and pawns: on revealed cells, pawns not DM only
///  - labels and objects: not DM only and covering at least one revealed cell.
///    labels players made go wherever they are (the players placed them)
public static class PlayerView
{
    /// lit: with sight fog on (doc.Fog), the cells the heroes see now
    /// (SightFog.Lit). they count as revealed, they go as the copy's Lit, and
    /// pawns go only on them (what is out of sight shows dim and empty)
    /// seen: that player's own memory (sight fog, each player their own view)
    public static MapDocument Build(MapDocument doc, HashSet<CellKey>? lit = null, IEnumerable<CellKey>? seen = null)
    {
        var shown = new HashSet<CellKey>(doc.Revealed.Where(doc.IsFloorCell));
        if (seen is not null && doc.Fog is not null) shown.UnionWith(seen.Where(doc.IsFloorCell));
        var litNow = doc.Fog is not null && doc.Backdrop is null ? new HashSet<CellKey>((lit ?? new()).Where(doc.IsFloorCell)) : null;
        if (litNow is not null) shown.UnionWith(litNow);
        // the map's key stays: a player's addon names the shown map by it
        var v = new MapDocument { Key = doc.Key, Lit = litNow };
        foreach (var c in shown) v.Revealed.Add(c);
        // a picture map: the grid and picture size go, never the picture (its
        // hash included), the reveal shapes or the prepared regions. players
        // get tiles (PlayerTiles). a cell whose center is revealed counts as
        // shown for the items on it (as ImageMapper)
        if (doc.Backdrop is { } b)
        {
            v.Backdrop = new MapBackdrop { Hash = "", Width = b.Width, Height = b.Height, CellPx = b.CellPx, OffsetX = b.OffsetX, OffsetY = b.OffsetY };
            // the players' copy has no reveal shapes: its Revealed lists the
            // shown picture cells so the player pawn rules work on it
            foreach (var c in PictureShownCells(doc, b)) { shown.Add(c); v.Revealed.Add(c); }
        }

        foreach (var c in doc.Cells) if (shown.Contains(c)) v.Cells.Add(c);
        foreach (var fr in doc.FloodRegions) ClipFlood(fr, shown, v);

        bool EdgeShown(EdgeKey e) => shown.Contains(e.Cell) || shown.Contains(e.NeighborCell());
        foreach (var (e, w) in doc.Walls)
            if (w && EdgeShown(e)) v.Walls[e] = true;
        foreach (var (e, d) in doc.Doors)
            if (!d.DmOnly && v.Walls.ContainsKey(e))
                v.Doors[e] = new Door { Type = d.Type, State = d.State, DmOnly = false };
        foreach (var (k, d) in doc.VertexDoors)
        {
            if (d.DmOnly) continue;
            var straddles = MapDocument.VertexStraddles(k);
            if (!straddles.Any(EdgeShown)) continue;
            foreach (var e in straddles) v.SetWall(e, true);
            v.VertexDoors[k] = new VertexDoor { Type = d.Type, State = d.State, DmOnly = false };
        }
        foreach (var w in doc.AngledWalls) ClipAngled(w, doc.GetAngledDoors(w), shown, v);

        foreach (var (c, s) in doc.Stairs)
            if (shown.Contains(c)) v.Stairs[c] = new Stair { Direction = s.Direction, TargetMap = s.TargetMap };
        foreach (var (c, p) in doc.Pawns)
            if (!p.DmOnly && shown.Contains(c) && (litNow is null || litNow.Contains(c)))
                v.Pawns[c] = new Pawn { Id = p.Id, Cell = c, TemplateId = p.TemplateId, Statuses = p.CloneStatuses(), DmOnly = false };
        CopyPluginData(doc, v);
        foreach (var l in doc.Labels)
            if (!l.DmOnly && (l.CreatedBy is not null || AnyShown(shown, l.Cell.X, l.Cell.Y, l.W, l.H)))
            {
                var n = l.CopyAt(l.Cell);
                n.DmOnly = false;
                v.Labels.Add(n);
            }
        foreach (var o in doc.Objects)
            if (!o.DmOnly && AnyShown(shown, o.X, o.Y, o.W, o.H))
            {
                var n = o.Copy();
                n.DmOnly = false;
                v.Objects.Add(n);
            }
        // images: every one not DM only, wherever it is (no floor needed under
        // it, so handouts beside the map work). DM only is what hides one
        foreach (var im in doc.Images)
            if (!im.DmOnly)
            {
                var n = im.Copy();
                n.DmOnly = false;
                v.Images.Add(n);
            }
        return v;
    }

    /// the map plus the pawn templates (those it uses and every Player pawn),
    /// the formations of only Player pawns, object types, pictures and door
    /// types it uses, all statuses. other formations and favorites stay behind
    /// plugins' data for players (agent/plugins.md): each section without its
    /// "dm" key, and its "pawns" (by pawn id) only for the pawns in the
    /// players' copy, each without its own "dm" key
    private static void CopyPluginData(MapDocument doc, MapDocument v)
    {
        var seen = v.Pawns.Values.Select(p => p.Id).ToHashSet();
        foreach (var (id, data) in doc.PluginData)
        {
            var copy = (System.Text.Json.Nodes.JsonObject)data.DeepClone();
            copy.Remove("dm");
            if (copy["pawns"] is System.Text.Json.Nodes.JsonObject pawns)
                foreach (var (pid, entry) in pawns.ToList())
                {
                    if (!seen.Contains(pid)) pawns.Remove(pid);
                    else if (entry is System.Text.Json.Nodes.JsonObject e) e.Remove("dm");
                }
            else copy.Remove("pawns");
            v.PluginData[id] = copy;
        }
    }

    /// addons' campaign data as players may see it (agent/plugins.md
    /// "Campaign data"): each section without its "dm" part, and "characters"
    /// holding only Player pawn types (never another affiliation, user), each
    /// without its own "dm" part
    public static Dictionary<string, System.Text.Json.Nodes.JsonObject> CampaignData(
        IReadOnlyDictionary<string, System.Text.Json.Nodes.JsonObject> data, PawnLibrary library)
    {
        var players = library.Pawns.Where(PlayerPawns.Controlled).Select(t => t.Id).ToHashSet();
        var result = new Dictionary<string, System.Text.Json.Nodes.JsonObject>();
        foreach (var (id, section) in data)
        {
            var copy = (System.Text.Json.Nodes.JsonObject)section.DeepClone();
            copy.Remove("dm");
            if (copy["characters"] is System.Text.Json.Nodes.JsonObject chars)
                foreach (var (tid, entry) in chars.ToList())
                {
                    if (!players.Contains(tid)) chars.Remove(tid);
                    else if (entry is System.Text.Json.Nodes.JsonObject e) e.Remove("dm");
                }
            else copy.Remove("characters");
            result[id] = copy;
        }
        return result;
    }

    public static PlayerPackage Package(MapDocument doc, PawnLibrary library, ObjectLibrary objects, CampaignPresets presets,
        IReadOnlyDictionary<string, System.Text.Json.Nodes.JsonObject>? campaign = null, HashSet<CellKey>? lit = null,
        IEnumerable<CellKey>? seen = null)
    {
        var map = Build(doc, lit, seen);

        var lib = new PawnLibrary();
        // the players' own pawns always go, so they can place them, and the
        // formations made only of them
        var templateIds = new HashSet<string>(map.Pawns.Values.Select(p => p.TemplateId)
            .Concat(library.Pawns.Where(PlayerPawns.Controlled).Select(t => t.Id)));
        foreach (var t in library.Pawns.Where(t => templateIds.Contains(t.Id)))
            lib.Pawns.AddRange(PawnLibraryClone(t));
        foreach (var f in library.Formations.Where(f => PlayerPawns.CheckFormation(library, f) is null))
            lib.Formations.Add(new Formation
            {
                Id = f.Id, Name = f.Name,
                Members = f.Members.Select(m => new FormationMember { TemplateId = m.TemplateId, Dx = m.Dx, Dy = m.Dy }).ToList(),
            });

        var types = objects.Types.Where(t => map.Objects.Any(o => o.TypeId == t.Id))
            .Select(t => new ObjectType { Id = t.Id, Name = t.Name, Look = t.Look.Clone() }).ToList();
        var objs = new ObjectLibrary { Types = types };
        objs.AddPictures(objects.UsedPictures(new[] { map }, types));

        var doorTypes = new HashSet<string>(map.AllDoors().Select(d => d.Type));
        // every status goes: players set the status of their own pawns
        var pre = new CampaignPresets
        {
            DoorTypes = presets.DoorTypes.Where(t => doorTypes.Contains(t.Name)).ToList(),
            PawnStatuses = presets.PawnStatuses.ToList(),
            AffiliationColors = presets.AffiliationColors.ToList(),
        };
        return new PlayerPackage { Map = map, Library = lib, Objects = objs, Presets = pre,
            Campaign = campaign is null ? new() : CampaignData(campaign, library) };
    }

    // a template copy through the wire format, without the DM's favorite mark
    private static List<PawnTemplate> PawnLibraryClone(PawnTemplate t)
    {
        var tmp = new PawnLibrary();
        tmp.Pawns.Add(t);
        var list = MapSerializer.LibraryFromDtos(MapSerializer.LibraryToDtos(tmp));
        foreach (var c in list) { c.Id = t.Id; c.Favorite = false; }
        return list;
    }

    /// a cell whose center is on the picture
    public static bool OnPicture(MapBackdrop b, CellKey cell)
    {
        var c = b.CellCenter(cell);
        return c.X >= 0 && c.Y >= 0 && c.X <= b.Width && c.Y <= b.Height;
    }

    /// a cell over the picture whose center is revealed (the DM's map: its
    /// reveal shapes)
    public static bool PictureCellShown(MapDocument doc, CellKey cell) =>
        doc.Backdrop is { } b && doc.PictureReveal.Ops.Count > 0 && OnPicture(b, cell) && doc.PictureReveal.IsRevealed(b.CellCenter(cell));

    /// the cells over the picture whose center is revealed
    public static IEnumerable<CellKey> PictureShownCells(MapDocument doc, MapBackdrop b)
    {
        if (doc.PictureReveal.Ops.Count == 0) yield break;
        var (wx, wy, ww, wh) = b.WorldRect;
        int x0 = (int)Math.Floor(wx), y0 = (int)Math.Floor(wy), x1 = (int)Math.Ceiling(wx + ww), y1 = (int)Math.Ceiling(wy + wh);
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                var k = new CellKey(x, y);
                if (OnPicture(b, k) && doc.PictureReveal.IsRevealed(b.CellCenter(k))) yield return k;
            }
    }

    private static bool AnyShown(HashSet<CellKey> shown, int x, int y, int w, int h)
    {
        for (int yy = y; yy < y + h; yy++)
            for (int xx = x; xx < x + w; xx++)
                if (shown.Contains(new CellKey(xx, yy))) return true;
        return false;
    }

    // the revealed cells in a flood floor's bounds as rectangles (row runs
    // stacked when rows repeat), each clipped from the floor as its own piece
    private static void ClipFlood(FloodRegion fr, HashSet<CellKey> shown, MapDocument v)
    {
        var (minX, minY, maxX, maxY) = fr.Bounds();
        int x0 = (int)Math.Floor(minX), x1 = (int)Math.Ceiling(maxX) - 1;
        int y0 = (int)Math.Floor(minY), y1 = (int)Math.Ceiling(maxY) - 1;
        var rects = new List<(int x0, int y0, int x1, int y1)>();
        var open = new Dictionary<(int, int), int>(); // run -> index in rects, for the row above
        for (int y = y0; y <= y1; y++)
        {
            var next = new Dictionary<(int, int), int>();
            int x = x0;
            while (x <= x1)
            {
                if (!shown.Contains(new CellKey(x, y))) { x++; continue; }
                int s = x;
                while (x + 1 <= x1 && shown.Contains(new CellKey(x + 1, y))) x++;
                if (open.TryGetValue((s, x), out int i)) { rects[i] = (s, rects[i].y0, x, y); next[(s, x)] = i; }
                else { rects.Add((s, y, x, y)); next[(s, x)] = rects.Count - 1; }
                x++;
            }
            open = next;
        }
        foreach (var (rx0, ry0, rx1, ry1) in rects)
        {
            var part = MapDocument.ClipFloodRegionToRect(fr, rx0, ry0, rx1, ry1);
            if (part.Rings.Count > 0) v.FloodRegions.Add(part);
        }
    }

    // an angled wall is split at the lattice points it passes through. pieces
    // that cross a revealed cell are kept, runs of kept pieces join back into
    // one wall, and doors whose center lands on a kept run go with it
    private static void ClipAngled(AngledWall w, List<AngledDoor> doors, HashSet<CellKey> shown, MapDocument v)
    {
        int dx = w.Bx - w.Ax, dy = w.By - w.Ay;
        int g = Gcd(Math.Abs(dx), Math.Abs(dy));
        if (g == 0) return;
        int sx = dx / g, sy = dy / g;
        double len = Math.Sqrt((double)dx * dx + (double)dy * dy), step = len / g;
        int i = 0;
        while (i < g)
        {
            bool Kept(int k) => MapDocument.CellsCrossed(w.Ax + sx * k, w.Ay + sy * k, w.Ax + sx * (k + 1), w.Ay + sy * (k + 1))
                .Any(shown.Contains);
            if (!Kept(i)) { i++; continue; }
            int s = i;
            while (i + 1 < g && Kept(i + 1)) i++;
            var piece = new AngledWall(w.Ax + sx * s, w.Ay + sy * s, w.Ax + sx * (i + 1), w.Ay + sy * (i + 1));
            v.AngledWalls.Add(piece);
            double t0 = s * step, t1 = (i + 1) * step;
            var kept = doors.Where(d => !d.DmOnly && d.T >= t0 && d.T <= t1)
                .Select(d => new AngledDoor { T = d.T - t0, Type = d.Type, State = d.State, DmOnly = false }).ToList();
            if (kept.Count > 0) v.AngledDoors[piece] = kept;
            i++;
        }
    }

    private static int Gcd(int a, int b) { while (b != 0) (a, b) = (b, a % b); return a; }
}
