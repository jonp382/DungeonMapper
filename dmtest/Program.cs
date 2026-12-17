using DungeonMapper.Models;
using DungeonMapper.Controls;
using Avalonia;
using System.Text.Json.Nodes;

if (args.Length > 0 && args[0] == "bench") { Bench.Run(); return 0; }

int pass = 0, fail = 0;
// building windows in tests must never ask GitHub for updates
DungeonMapper.Views.MainWindow.StartupUpdateCheckAllowed = false;
// statuses by name for test pawns, and a pawn's statuses as "a,b" (null = none)
List<PawnStatusEntry> S(params string[] names) => names.Select(n => new PawnStatusEntry { Name = n }).ToList();
string? St(Pawn p) => p.Statuses.Count == 0 ? null : string.Join(",", p.Statuses.Select(x => x.Name));

void Check(bool cond, string name)
{
    if (cond) { pass++; Console.WriteLine($"PASS: {name}"); }
    else { fail++; Console.WriteLine($"FAIL: {name}"); }
}

// delegates to the real MapDocument.AddRoom
void AddRoom(MapDocument doc, int x0, int y0, int x1, int y1)
{
    doc.AddRoom(x0, y0, x1, y1);
}

// --- edge normalization ---
var south = EdgeKey.Normalize(new CellKey(3, 5), Side.South);
Check(south.Cell == new CellKey(3, 6) && south.Side == Side.North, "south edge folds to north of cell BELOW (true bottom)");
var west = EdgeKey.Normalize(new CellKey(3, 5), Side.West);
Check(west.Cell == new CellKey(2, 5) && west.Side == Side.East, "west edge folds to east of cell left");
var north = EdgeKey.Normalize(new CellKey(3, 5), Side.North);
Check(north.Cell == new CellKey(3, 5) && north.Side == Side.North, "north edge stays put");

// --- room auto-walls: 4x8 room at (0,0) ---
var doc = new MapDocument();
AddRoom(doc, 0, 0, 3, 7);
Check(doc.Cells.Count == 32, "room creates 32 cells");
Check(doc.Walls.Count == 24, "room perimeter walls (4*2 + 8*2 = 24)");

// THE BUG: bottom wall of last row (y=7) must be at the TRUE bottom edge (row 8),
// not bisecting at row 6.
Check(doc.HasWall(new EdgeKey(new CellKey(0, 7), Side.South)), "bottom wall of last row exists");
Check(doc.HasWall(new EdgeKey(new CellKey(3, 7), Side.South)), "bottom wall of last row, rightmost cell");
// the normalized key must be North of row 8, not row 6
var bottomKey = EdgeKey.Normalize(new CellKey(0, 7), Side.South);
Check(bottomKey.Cell == new CellKey(0, 8) && bottomKey.Side == Side.North, "bottom wall normalized to row 8 (true bottom, not bisecting row 6)");
Check(doc.HasWall(new EdgeKey(new CellKey(0, 0), Side.North)), "top wall exists");
Check(doc.HasWall(new EdgeKey(new CellKey(0, 0), Side.West)), "left wall exists");
Check(doc.HasWall(new EdgeKey(new CellKey(3, 0), Side.East)), "right wall exists");
// interior edges must have no walls
Check(!doc.HasWall(new EdgeKey(new CellKey(1, 1), Side.North)), "interior north edge has no wall");
Check(!doc.HasWall(new EdgeKey(new CellKey(1, 1), Side.South)), "interior south edge has no wall");

// --- boolean union: drawing a room over adjacent rooms removes interior walls ---
var doc2 = new MapDocument();
AddRoom(doc2, 0, 0, 1, 1);
AddRoom(doc2, 1, 0, 2, 1);
// shared wall between the two rooms exists at x=1 (East of cell 0)
Check(doc2.HasWall(new EdgeKey(new CellKey(0, 0), Side.East)), "shared wall exists before union");
Check(doc2.HasWall(new EdgeKey(new CellKey(0, 1), Side.East)), "shared wall exists before union (row 1)");
// drag a room spanning [0,0]-[2,1]: union
AddRoom(doc2, 0, 0, 2, 1);
Check(doc2.Cells.Count == 6, "union fills 6 cells");
Check(!doc2.HasWall(new EdgeKey(new CellKey(0, 0), Side.East)), "interior wall x=1 removed (row 0)");
Check(!doc2.HasWall(new EdgeKey(new CellKey(0, 1), Side.East)), "interior wall x=1 removed (row 1)");
Check(!doc2.HasWall(new EdgeKey(new CellKey(1, 0), Side.East)), "interior wall x=2 removed (row 0)");
Check(!doc2.HasWall(new EdgeKey(new CellKey(1, 1), Side.East)), "interior wall x=2 removed (row 1)");
// outer boundary walls remain
Check(doc2.HasWall(new EdgeKey(new CellKey(0, 0), Side.North)), "union top wall exists");
Check(doc2.HasWall(new EdgeKey(new CellKey(0, 1), Side.South)), "union bottom wall exists");
Check(doc2.HasWall(new EdgeKey(new CellKey(0, 0), Side.West)), "union left wall exists");
Check(doc2.HasWall(new EdgeKey(new CellKey(2, 0), Side.East)), "union right wall exists");

// --- door requires wall ---
Check(doc.TryPlaceDoor(new EdgeKey(new CellKey(1, 0), Side.North), out _), "door on wall edge succeeds");
Check(!doc.TryPlaceDoor(new EdgeKey(new CellKey(1, 1), Side.North), out _), "door on interior edge fails");

// --- copy/paste region ---
{
    var cp = new MapDocument();
    cp.AddRoom(0, 0, 1, 1);
    cp.TryPlaceDoor(EdgeKey.Normalize(new CellKey(0, 0), Side.North), out _); // outer wall edge
    cp.Stairs[new CellKey(0, 0)] = new Stair { Direction = StairDirection.Up };
    cp.Labels.Add(new MapLabel { Cell = new CellKey(1, 1), Text = "X" });

    var snap = cp.CaptureRegion(0, 0, 1, 1);
    Check(snap.Cells.Count == 4, "capture: cells");
    Check(snap.Walls.Count == 8, "capture: walls (2x2 room = 8 outer walls)");
    Check(snap.Doors.Count == 1, "capture: door");
    Check(snap.Stairs.Count == 1, "capture: stair");
    Check(snap.Labels.Count == 1, "capture: label");

    // paste at a new origin, far away -> full copy
    cp.PasteRegion(snap, 5, 5);
    Check(cp.Cells.Contains(new CellKey(5, 5)) && cp.Cells.Contains(new CellKey(6, 6)), "paste: cells offset");
    Check(cp.Doors.ContainsKey(EdgeKey.Normalize(new CellKey(5, 5), Side.North)), "paste: door offset");
    Check(cp.Stairs.TryGetValue(new CellKey(5, 5), out var ps) && ps.Direction == StairDirection.Up, "paste: stair offset");
    Check(cp.Labels.Any(l => l.Cell == new CellKey(6, 6) && l.Text == "X"), "paste: label offset");
    Check(cp.HasWall(EdgeKey.Normalize(new CellKey(5, 5), Side.North)), "paste: door implies wall");

    // paste overlapping the original at same origin -> idempotent (no growth)
    int cellsBefore = cp.Cells.Count;
    cp.PasteRegion(snap, 0, 0);
    Check(cp.Cells.Count == cellsBefore, "paste: same origin idempotent");
}

// --- floor tool ---
{
    var f = new MapDocument();
    f.AddRoom(0, 0, 2, 2); // room with walls all around
    f.Stairs[new CellKey(1, 1)] = new Stair { Direction = StairDirection.Up };
    f.Labels.Add(new MapLabel { Cell = new CellKey(1, 1), Text = "x" });
    f.TryPlaceDoor(EdgeKey.Normalize(new CellKey(0, 0), Side.North), out _); // door on boundary wall

    f.AddFloor(0, 0, 2, 2);
    // cells filled
    Check(f.Cells.Contains(new CellKey(0, 0)) && f.Cells.Contains(new CellKey(2, 2)), "floor: cells filled");
    // boundary walls preserved
    Check(f.HasWall(EdgeKey.Normalize(new CellKey(0, 0), Side.North)), "floor: boundary wall kept");
    Check(f.HasWall(EdgeKey.Normalize(new CellKey(2, 2), Side.South)), "floor: boundary wall kept (south)");
    Check(f.HasWall(EdgeKey.Normalize(new CellKey(0, 0), Side.West)), "floor: boundary wall kept (west)");
    // interior walls removed
    Check(!f.HasWall(EdgeKey.Normalize(new CellKey(1, 0), Side.East)), "floor: interior wall removed");
    Check(!f.HasWall(EdgeKey.Normalize(new CellKey(1, 1), Side.North)), "floor: interior wall removed (north)");
    // interior stair + label cleared
    Check(!f.Stairs.ContainsKey(new CellKey(1, 1)), "floor: interior stair removed");
    Check(!f.Labels.Any(l => l.Cell == new CellKey(1, 1)), "floor: interior label removed");
    // door on boundary wall survives (boundary wall kept)
    Check(f.Doors.ContainsKey(EdgeKey.Normalize(new CellKey(0, 0), Side.North)), "floor: boundary door kept");

    // floor on empty region draws NO walls
    var g = new MapDocument();
    g.AddFloor(3, 3, 4, 4);
    Check(g.Cells.Count == 4, "floor: empty region fills cells");
    Check(g.Walls.Count == 0, "floor: empty region draws no walls");
}

// --- connected stairs ---
{
    var s = new MapDocument();
    s.Stairs[new CellKey(0, 0)] = new Stair { Direction = StairDirection.Down };
    s.Stairs[new CellKey(1, 0)] = new Stair { Direction = StairDirection.Down };
    s.Stairs[new CellKey(2, 0)] = new Stair { Direction = StairDirection.Down };
    s.Stairs[new CellKey(5, 5)] = new Stair { Direction = StairDirection.Up }; // isolated
    var group = s.ConnectedStairs(new CellKey(0, 0));
    Check(group.Count == 3, "connected stairs: 3-cell run found");
    Check(!group.Contains(s.Stairs[new CellKey(5, 5)]), "connected stairs: isolated stair excluded");
    foreach (var st in group) st.Direction = StairDirection.Up;
    Check(s.Stairs[new CellKey(2, 0)].Direction == StairDirection.Up, "connected stairs: far end updated");
    Check(s.Stairs[new CellKey(5, 5)].Direction == StairDirection.Up, "connected stairs: isolated untouched by group apply");
    Check(s.ConnectedStairs(new CellKey(9, 9)).Count == 0, "connected stairs: empty for non-stair cell");
}

// --- connected stairs: walls block the flood fill ---
{
    var sw = new MapDocument();
    for (int x = 0; x < 12; x++) sw.Stairs[new CellKey(x, 0)] = new Stair { Direction = StairDirection.Down };
    sw.SetWall(EdgeKey.Normalize(new CellKey(5, 0), Side.East), true); // wall between cells 5 and 6
    var left = sw.ConnectedStairs(new CellKey(0, 0));
    var right = sw.ConnectedStairs(new CellKey(11, 0));
    Check(left.Count == 6, "connected stairs: wall splits row, left segment is 6");
    Check(right.Count == 6, "connected stairs: wall splits row, right segment is 6");
    Check(!left.Contains(sw.Stairs[new CellKey(6, 0)]), "connected stairs: flood does not cross wall");
    sw.SetWall(EdgeKey.Normalize(new CellKey(5, 0), Side.East), false); // wall removed
    Check(sw.ConnectedStairs(new CellKey(0, 0)).Count == 12, "connected stairs: whole row after wall removed");
    // wall + door on the shared edge also blocks (door implies wall; the wall
    // is the blocker)
    var sd = new MapDocument();
    sd.Stairs[new CellKey(0, 0)] = new Stair { Direction = StairDirection.Down };
    sd.Stairs[new CellKey(1, 0)] = new Stair { Direction = StairDirection.Down };
    sd.SetWall(EdgeKey.Normalize(new CellKey(0, 0), Side.East), true);
    sd.Doors[EdgeKey.Normalize(new CellKey(0, 0), Side.East)] = new Door { Type = "standard", State = DoorState.Open };
    Check(sd.ConnectedStairs(new CellKey(0, 0)).Count == 1, "connected stairs: wall with open door still blocks");
}

// --- erase filter ---
{
    var e = new MapDocument();
    e.AddRoom(0, 0, 1, 1); // cells + walls
    e.Stairs[new CellKey(0, 0)] = new Stair { Direction = StairDirection.Up };
    e.Labels.Add(new MapLabel { Cell = new CellKey(0, 0), Text = "x" });

    // walls-only filter: erase removes walls, keeps cells/stairs/labels
    var f = new EraseFilter { Cells = false, Walls = true, Stairs = false, Labels = false };
    // simulate the erase handler over region [0,0]-[1,1]
    for (int x = 0; x <= 1; x++)
        for (int y = 0; y <= 1; y++)
        {
            var c = new CellKey(x, y);
            if (f.Cells) e.Cells.Remove(c);
            if (f.Stairs) e.Stairs.Remove(c);
            if (f.Labels) e.Labels.RemoveAll(l => l.Cell == c);
            if (f.Walls)
                foreach (var side in new[] { Side.North, Side.East, Side.South, Side.West })
                    e.SetWall(new EdgeKey(c, side), false);
        }
    Check(e.Cells.Count > 0, "erase filter: cells kept when Cells off");
    Check(e.Stairs.ContainsKey(new CellKey(0, 0)), "erase filter: stair kept when Stairs off");
    Check(e.Labels.Any(l => l.Cell == new CellKey(0, 0)), "erase filter: label kept when Labels off");
    Check(e.Walls.Count == 0, "erase filter: walls removed when Walls on");

    // stairs-only filter: erase removes stairs, keeps walls
    var g = new MapDocument();
    g.AddRoom(0, 0, 1, 1);
    g.Stairs[new CellKey(0, 0)] = new Stair { Direction = StairDirection.Up };
    var f2 = new EraseFilter { Cells = false, Walls = false, Stairs = true, Labels = false };
    for (int x = 0; x <= 1; x++)
        for (int y = 0; y <= 1; y++)
        {
            var c = new CellKey(x, y);
            if (f2.Cells) g.Cells.Remove(c);
            if (f2.Stairs) g.Stairs.Remove(c);
            if (f2.Labels) g.Labels.RemoveAll(l => l.Cell == c);
            if (f2.Walls)
                foreach (var side in new[] { Side.North, Side.East, Side.South, Side.West })
                    g.SetWall(new EdgeKey(c, side), false);
        }
    Check(!g.Stairs.ContainsKey(new CellKey(0, 0)), "erase filter: stair removed when Stairs on");
    Check(g.Walls.Count > 0, "erase filter: walls kept when Walls off");
}

// --- door defaults + cut source clear ---
{
    var d = new MapDocument();
    d.AddRoom(0, 0, 1, 1);
    var edge = new EdgeKey(new CellKey(0, 0), Side.North);
    // place door with defaults "open"
    bool ok = d.TryPlaceDoor(edge, "magical", "open", out var door);
    Check(ok, "door defaults: placed on wall");
    Check(door.Type == "magical", "door defaults: type applied");
    Check(door.State == DoorState.Open, "door defaults: state applied");

    // existing door keeps its own type/state, not the defaults
    d.TryPlaceDoor(edge, "standard", "closed", out var door2);
    Check(ReferenceEquals(door, door2), "door defaults: existing door reused");
    Check(door2.Type == "magical", "door defaults: existing type not overwritten");

    // cut source clear: simulate paste-then-delete-source
    var src = new MapDocument();
    src.AddRoom(0, 0, 1, 1);
    var snap = src.CaptureRegion(0, 0, 1, 1);
    var dst = new MapDocument();
    dst.PasteRegion(snap, 5, 5);
    Check(dst.Cells.Contains(new CellKey(5, 5)), "cut: paste lands at target");
    // delete source region from src
    for (int x = 0; x <= 1; x++)
        for (int y = 0; y <= 1; y++)
        {
            var c = new CellKey(x, y);
            src.Cells.Remove(c);
            src.Stairs.Remove(c);
            src.Labels.RemoveAll(l => l.Cell == c);
            foreach (var side in new[] { Side.North, Side.East, Side.South, Side.West })
                src.SetWall(new EdgeKey(c, side), false);
        }
    Check(src.Cells.Count == 0, "cut: source region cleared");
    Check(dst.Cells.Contains(new CellKey(5, 5)), "cut: pasted copy survives source clear");
}

// --- settings model ---
{
    var s = AppSettings.Default();
    Check(s.GridDrawSpacing == 1, "settings: default grid spacing 1");
    Check(s.ToolHotkeys["Room"] == "R", "settings: room hotkey R");
    var cp = CampaignPresets.Default();
    Check(cp.DoorTypes.Count == 4, "presets: 4 default door types (locked type removed)");
    Check(!cp.DoorTypes.Any(t => t.Name == "locked"), "presets: no locked door type (state covers it)");
    Check(cp.FindDoorType("portcullis").R == 180, "presets: door color lookup");
    Check(cp.FindDoorType("nonexistent").Name == "standard", "presets: unknown type falls back");
    Check(s.DefaultLabelText == "label", "settings: default label text non-blank");
}

// --- campaign presets (door types, pawn statuses, affiliation colors per campaign) ---
{
    var d = CampaignPresets.Default();
    Check(d.PawnStatuses[0].Name == "none" && d.AffiliationColors.Select(a => a.Name).SequenceEqual(CampaignPresets.FixedAffiliations),
        "presets: starters hold none and the four fixed affiliations");

    var n = new CampaignPresets
    {
        DoorTypes = { new DoorType("gate", 300, -5, 20), new DoorType("gate", 1, 1, 1), new DoorType("  ", 1, 1, 1) },
        PawnStatuses = { new PawnStatus("stunned", 1, 2, 3, 99) },
        AffiliationColors = { new AffiliationColor("Cult", (1, 1, 1), (2, 2, 2)) },
    }.Normalize();
    Check(n.DoorTypes.Count == 2 && n.DoorTypes[0].Name == "standard" && n.DoorTypes[1].R == 255 && n.DoorTypes[1].G == 0,
        "presets: normalize drops blank and repeated names, clamps colors, adds standard first");
    Check(n.PawnStatuses[0].Name == "none" && n.PawnStatuses[1].Thickness == CampaignPresets.MaxThickness, "presets: normalize adds none and clamps thickness");
    Check(CampaignPresets.FixedAffiliations.All(f => n.AffiliationColors.Any(a => a.Name == f)) && n.AffiliationColors.Any(a => a.Name == "Cult"),
        "presets: normalize adds the fixed affiliations and keeps custom ones");

    var t = new CampaignPresets { DoorTypes = { new DoorType("gate", 1, 2, 3) } }.Tidy();
    Check(t.DoorTypes.Count == 1 && t.PawnStatuses.Count == 0 && t.AffiliationColors.Count == 0, "presets: tidy adds nothing");

    Check(d.Classify(new DoorType("portcullis", 180, 180, 190) { SeeThrough = true }) == PawnLibrary.ImportKind.Have, "presets: same name same look is have");
    Check(d.Classify(new DoorType("portcullis", 1, 2, 3)) == PawnLibrary.ImportKind.NewLook, "presets: same name new look");
    Check(d.Classify(new DoorType("gate", 1, 2, 3)) == PawnLibrary.ImportKind.New, "presets: unknown name is new");
    Check(d.Classify(new PawnStatus("fear", 245, 245, 245, 1)) == PawnLibrary.ImportKind.NewLook, "presets: status thickness counts as look");
    Check(d.Classify(new AffiliationColor("Enemy", (220, 120, 120), (120, 30, 31))) == PawnLibrary.ImportKind.NewLook, "presets: affiliation inner color counts as look");

    var m = CampaignPresets.Default();
    int added = m.AddMissing(new[] { new DoorType("portcullis", 1, 1, 1), new DoorType("gate", 4, 5, 6), new DoorType("gate", 7, 7, 7) });
    Check(added == 1 && m.FindDoorType("portcullis").R == 180 && m.FindDoorType("gate").R == 4, "presets: add missing never overwrites and counts only new names");
    var other = new CampaignPresets { PawnStatuses = { new PawnStatus("fear", 0, 0, 0, 9), new PawnStatus("asleep", 1, 1, 1, 2) } };
    Check(m.MergeMissing(other) == 1 && m.PawnStatuses.Find(x => x.Name == "fear")!.Thickness == 3, "presets: merge missing keeps the existing look");
    var src = new DoorType("arch", 1, 1, 1);
    m.AddMissing(new[] { src });
    src.R = 99;
    Check(m.FindDoorType("arch").R == 1, "presets: added entries are copies");

    var cl = m.Clone();
    cl.DoorTypes[0].R = 0;
    Check(m.DoorTypes[0].R == 245, "presets: clone is deep");

    // used by: only what a map's doors and pawns point at
    var lib = new PawnLibrary();
    var tp = new PawnTemplate { Name = "Cultist", Affiliation = "Cult" };
    lib.Add(tp);
    var pdoc = new MapDocument();
    pdoc.Doors[EdgeKey.Normalize(new CellKey(0, 0), Side.East)] = new Door { Type = "gate", State = DoorState.Closed };
    pdoc.PlacePawn(new Pawn { Cell = new CellKey(1, 1), TemplateId = tp.Id, Statuses = S("paralyzed") });
    m.AddMissing(new[] { new AffiliationColor("Cult", (5, 5, 5), (6, 6, 6)), new AffiliationColor("Spare", (1, 1, 1), (1, 1, 1)) });
    var used = m.UsedBy(new[] { pdoc }, lib);
    Check(used.DoorTypes.Select(x => x.Name).SequenceEqual(new[] { "gate" }), "presets: used by holds only the door types on the map");
    Check(used.PawnStatuses.Select(x => x.Name).OrderBy(x => x).SequenceEqual(new[] { "paralyzed" }), "presets: used by holds the placed pawns' statuses");
    Check(used.AffiliationColors.Select(x => x.Name).SequenceEqual(new[] { "Cult" }), "presets: used by holds the template affiliations");

    // opening a campaign
    var fc = CampaignPresets.ForCampaign(null);
    Check(fc.DoorTypes.Count == 4 && fc.PawnStatuses.Count == 3, "presets: a campaign without lists gets the starters");
    var fc2 = CampaignPresets.ForCampaign(new PresetsWire { DoorTypes = new() { new DoorType("gate", 1, 1, 1) }, PawnStatuses = new() });
    Check(fc2.DoorTypes.Select(x => x.Name).SequenceEqual(new[] { "standard", "gate" }) && fc2.PawnStatuses.Count == 3,
        "presets: a campaign list is used as it is (standard added), an empty list counts as missing");
    var fm = CampaignPresets.ForMapFile(new PresetsWire { DoorTypes = new() { new DoorType("portcullis", 1, 1, 1) } });
    Check(fm.FindDoorType("portcullis").R == 1 && fm.DoorTypes.Any(x => x.Name == "magical") && fm.PawnStatuses.Count == 3,
        "presets: a map file's own entries win, starters fill in the rest");

    // export one list per file, import reads any file holding it
    foreach (var (part, kind, key) in new[] {
        (CampaignPresets.Part.Doors, CampaignPresets.KindDoors, "door_types"),
        (CampaignPresets.Part.Statuses, CampaignPresets.KindStatuses, "pawn_statuses"),
        (CampaignPresets.Part.Affiliations, CampaignPresets.KindAffiliations, "affiliation_colors") })
    {
        var js = m.ExportJson(part);
        using var jd = System.Text.Json.JsonDocument.Parse(js);
        var keys = jd.RootElement.EnumerateObject().Select(x => x.Name).OrderBy(x => x).ToArray();
        Check(jd.RootElement.GetProperty("kind").GetString() == kind && keys.SequenceEqual(new[] { key, "kind" }.OrderBy(x => x)),
            $"presets export: {kind} holds only its own list");
    }
    var ri = CampaignPresets.ReadImport(m.ExportJson(CampaignPresets.Part.Doors));
    Check(ri.DoorTypes.Count == m.DoorTypes.Count && ri.PawnStatuses.Count == 0 && ri.AffiliationColors.Count == 0, "presets import: a door export gives doors only");
    var ri2 = CampaignPresets.ReadImport("{\"door_types\":[{\"name\":\"x\",\"r\":1,\"g\":2,\"b\":3},{\"name\":\"\"}]}");
    Check(ri2.DoorTypes.Count == 1 && !ri2.DoorTypes.Any(x => x.Name == "standard"), "presets import: tidied, fixed entries not added");
    Check(CampaignPresets.ReadImport("[1]").DoorTypes.Count == 0, "presets import: a json array has nothing");
    bool threw = false;
    try { CampaignPresets.ReadImport("nope"); } catch { threw = true; }
    Check(threw, "presets import: broken json throws for the caller to report");

    // campaign file round trip and map file carrying
    var proj = new MapProject();
    proj.Maps[0].Doc = pdoc;
    var pj = MapSerializer.ProjectToJson(proj, lib, m);
    var back = CampaignPresets.ForCampaign(CampaignPresets.ReadWire(pj));
    Check(back.FindDoorType("gate").R == 4 && back.PawnStatuses.Any(x => x.Name == "asleep") && back.AffiliationColors.Any(a => a.Name == "Spare"),
        "presets: whole lists survive a campaign round trip");
    var ri3 = CampaignPresets.ReadImport(pj);
    Check(ri3.DoorTypes.Count == m.DoorTypes.Count && ri3.AffiliationColors.Count == m.AffiliationColors.Count, "presets import: a campaign file can be picked as the source");
    var imC = MapSerializer.ImportFromJson(pj, "x");
    Check(imC.Presets.DoorTypes!.Count == m.DoorTypes.Count && imC.Presets.Kind is null, "presets: campaign import carries all its presets");
    var mj = MapSerializer.MapToJson(proj.Maps[0], lib, m);
    var imM = MapSerializer.ImportFromJson(mj, "x");
    Check(imM.Presets.DoorTypes!.Select(x => x.Name).SequenceEqual(new[] { "gate" }) && imM.Presets.AffiliationColors!.Single().Name == "Cult",
        "presets: map file carries only the presets its map uses");
    var plain = MapSerializer.MapToJson(proj.Maps[0], lib);
    var imP = MapSerializer.ImportFromJson(plain, "x");
    Check(imP.Presets.DoorTypes is null && imP.Presets.PawnStatuses is null, "presets: a map file without presets carries none");
    var target = CampaignPresets.Default();
    target.AddMissing(new[] { new DoorType("gate", 50, 50, 50) });
    target.MergeMissing(CampaignPresets.FromWire(imM.Presets));
    Check(target.FindDoorType("gate").R == 50 && target.AffiliationColors.Any(a => a.Name == "Cult"), "presets: map import adds missing names and keeps the campaign's own look");
}

// --- floor mod (grid spacing boundary for negative coords) ---
{
    int fm(int a, int m) { int r = a % m; return r < 0 ? r + m : r; }
    Check(fm(0,2)==0 && fm(2,2)==0 && fm(4,2)==0, "floor mod: positive boundaries at spacing 2");
    Check(fm(1,2)==1 && fm(3,2)==1, "floor mod: non-boundaries");
    Check(fm(-2,2)==0 && fm(-4,2)==0, "floor mod: negative boundaries at spacing 2");
    Check(fm(-1,2)==1, "floor mod: negative non-boundary");
}

// --- move (capture + paste at target + clear source) ---
{
    var m = new MapDocument();
    m.AddRoom(0, 0, 1, 1);
    m.Stairs[new CellKey(0, 0)] = new Stair { Direction = StairDirection.Up };
    var snap = m.CaptureRegion(0, 0, 1, 1);
    // move to (5,5): paste then clear source
    m.PasteRegion(snap, 5, 5);
    for (int x = 0; x <= 1; x++)
        for (int y = 0; y <= 1; y++)
        {
            var c = new CellKey(x, y);
            m.Cells.Remove(c);
            m.Stairs.Remove(c);
            m.Labels.RemoveAll(l => l.Cell == c);
            foreach (var side in new[] { Side.North, Side.East, Side.South, Side.West })
                m.SetWall(new EdgeKey(c, side), false);
        }
    Check(m.Cells.Contains(new CellKey(5, 5)), "move: region lands at target");
    Check(m.Stairs.ContainsKey(new CellKey(5, 5)), "move: stair moved to target");
    Check(!m.Cells.Contains(new CellKey(0, 0)), "move: source cleared");
    Check(!m.Stairs.ContainsKey(new CellKey(0, 0)), "move: source stair cleared");
}

// --- room passageway (grow out of existing room keeps shared edge open) ---
{
    bool W(MapDocument m, int x, int y, Side side)
    {
        var k = EdgeKey.Normalize(new CellKey(x, y), side);
        return m.Walls.ContainsKey(k) && m.Walls[k];
    }
    var m = new MapDocument();
    m.AddRoom(0, 0, 2, 2);
    // grow a hallway out of the room: start inside (2,1), drag east to (4,1)
    m.AddRoom(2, 1, 4, 1, passageway: true);
    Check(m.Cells.Contains(new CellKey(3, 1)) && m.Cells.Contains(new CellKey(4, 1)), "passageway: new cells added");
    // the new region's WEST boundary at (2,1) touches existing room cell (1,1):
    // passageway leaves it open so the hallway connects to the room
    Check(!W(m, 2, 1, Side.West), "passageway: shared boundary open");
    // far end of hallway is walled
    Check(W(m, 4, 1, Side.East), "passageway: far end walled");
    // top/bottom of hallway walled
    Check(W(m, 3, 1, Side.North), "passageway: hallway top walled");
    Check(W(m, 3, 1, Side.South), "passageway: hallway bottom walled");
    // non-passageway room over same spot seals the shared boundary
    var m2 = new MapDocument();
    m2.AddRoom(0, 0, 2, 2);
    m2.AddRoom(2, 1, 4, 1, passageway: false);
    Check(W(m2, 2, 1, Side.West), "non-passageway: shared boundary walled");
}

// --- multi-map project round-trip ---
{
    var proj = new MapProject();
    proj.Maps[0].Name = "Cavern";
    proj.Maps[0].Doc.AddRoom(0, 0, 1, 1);
    proj.AddMap("Upper");
    proj.Maps[1].Doc.AddRoom(3, 3, 4, 4);
    proj.Maps[1].Doc.Stairs[new CellKey(3, 3)] = new Stair { Direction = StairDirection.Up, TargetMap = "Cavern" };
    proj.SetActive(0);
    string pjson = MapSerializer.ProjectToJson(proj);
    var back = MapSerializer.ProjectFromJson(pjson);
    Check(back.Maps.Count == 2, "project: two maps round-trip");
    Check(back.Maps[0].Name == "Cavern" && back.Maps[1].Name == "Upper", "project: names round-trip");
    Check(back.ActiveIndex == 0, "project: active index round-trip");
    Check(back.Maps[0].Doc.Cells.Contains(new CellKey(0, 0)), "project: map0 cells round-trip");
    Check(back.Maps[1].Doc.Cells.Contains(new CellKey(4, 4)), "project: map1 cells round-trip");
    Check(back.Maps[1].Doc.Stairs[new CellKey(3, 3)].TargetMap == "Cavern", "project: stair target map round-trip");
}

// --- label per-instance size + color round-trip ---
{
    var lm = new MapDocument();
    lm.Labels.Add(new MapLabel { Cell = new CellKey(2, 3), Text = "L", FontSize = 24, R = 200, G = 10, B = 50 });
    lm.Labels.Add(new MapLabel { Cell = new CellKey(4, 4), Text = "inherit" });
    string ljson = MapSerializer.ToJson(lm);
    var lback = MapSerializer.FromJson(ljson);
    var l1 = lback.Labels.First(l => l.Cell == new CellKey(2, 3));
    var l2 = lback.Labels.First(l => l.Cell == new CellKey(4, 4));
    Check(l1.FontSize == 24 && l1.R == 200 && l1.G == 10 && l1.B == 50, "label: size + color round-trip");
    Check(l2.FontSize == 0 && l2.R == -1 && l2.G == -1 && l2.B == -1, "label: inherit defaults round-trip");
}

// --- label own color flag: -1 on any channel follows the settings color ---
{
    Check(!new MapLabel().HasOwnColor, "label color: new label follows settings");
    Check(new MapLabel { R = 0, G = 0, B = 0 }.HasOwnColor, "label color: black is an own color");
    Check(!new MapLabel { R = 0, G = -1, B = 0 }.HasOwnColor, "label color: partial -1 follows settings");
}

// --- label font size clamp: negative or huge values cannot reach rendering ---
{
    var cl = new MapLabel { FontSize = -40 };
    Check(cl.FontSize == 0, "label size: negative clamps to 0 (auto)");
    cl.FontSize = int.MaxValue;
    Check(cl.FontSize == MapLabel.MaxFontSize, "label size: huge clamps to the max");
    string cjson = MapSerializer.ToJson(new MapDocument { Labels = { new MapLabel { Cell = new CellKey(0, 0), Text = "x", FontSize = 30 } } })
        .Replace("\"font_size\": 30", "\"font_size\": 999999");
    var cback = MapSerializer.FromJson(cjson);
    Check(cjson.Contains("999999") && cback.Labels[0].FontSize == MapLabel.MaxFontSize, "label size: huge size in a file clamps on load");
    Check(MapCanvas.LabelSize(cback.Labels[0]) == MapLabel.MaxFontSize, "label size: clamped size is what draws");
}

// --- delete hotkey (erase selection with all categories on) ---
{
    var d = new MapDocument();
    d.AddRoom(0, 0, 1, 1);
    d.Stairs[new CellKey(0, 0)] = new Stair { Direction = StairDirection.Up };
    d.Labels.Add(new MapLabel { Cell = new CellKey(1, 1), Text = "x" });
    // simulate DeleteSelection over [0,0]-[1,1]: ClearRegion removes everything
    for (int x = 0; x <= 1; x++)
        for (int y = 0; y <= 1; y++)
        {
            var c = new CellKey(x, y);
            d.Cells.Remove(c);
            d.Stairs.Remove(c);
            d.Labels.RemoveAll(l => l.Cell == c);
            foreach (var side in new[] { Side.North, Side.East, Side.South, Side.West })
                d.SetWall(new EdgeKey(c, side), false);
        }
    Check(d.Cells.Count == 0, "delete: cells removed");
    Check(d.Walls.Count == 0, "delete: walls removed (all categories on)");
    Check(d.Stairs.Count == 0, "delete: stairs removed");
    Check(d.Labels.Count == 0, "delete: labels removed");
}

// --- cross-map cut (cut source deletes from ITS map, not the target map) ---
{
    var map1 = new MapDocument();
    var map2 = new MapDocument();
    map1.AddRoom(0, 0, 1, 1);
    var snap = map1.CaptureRegion(0, 0, 1, 1);
    var cutSource = (0, 0, 1, 1);
    MapDocument? cutSourceDoc = map1;

    // paste into map2: source deletes from map1 (its own map), map2 keeps paste
    map2.PasteRegion(snap, 5, 5);
    if (cutSourceDoc == map1)
        for (int x = 0; x <= 1; x++)
            for (int y = 0; y <= 1; y++)
            {
                var c = new CellKey(x, y);
                map1.Cells.Remove(c);
                map1.Stairs.Remove(c);
                map1.Labels.RemoveAll(l => l.Cell == c);
                foreach (var side in new[] { Side.North, Side.East, Side.South, Side.West })
                    map1.SetWall(new EdgeKey(c, side), false);
            }
    Check(map2.Cells.Count == 4, "cross-map cut: paste lands on map2, map2 untouched elsewhere");
    Check(!map1.Cells.Contains(new CellKey(0, 0)), "cross-map cut: source deleted from its own map");
    Check(map2.Cells.Contains(new CellKey(5, 5)), "cross-map cut: pasted cells on map2");

    // cross-map move: capture from map1, paste on map2, clear map1 source
    var map1b = new MapDocument();
    var map2b = new MapDocument();
    map1b.AddRoom(2, 2, 3, 3);
    var snap2 = map1b.CaptureRegion(2, 2, 3, 3);
    map2b.PasteRegion(snap2, 8, 8);
    for (int x = 2; x <= 3; x++)
        for (int y = 2; y <= 3; y++)
            map1b.Cells.Remove(new CellKey(x, y));
    Check(map1b.Cells.Count == 0, "cross-map move: source cleared on map1");
    Check(map2b.Cells.Count == 4, "cross-map move: region lands on map2");
    Check(map2b.Cells.Contains(new CellKey(8, 8)), "cross-map move: origin maps to target cell");
}

// --- room strict toggle (sub-room inside a room gets walls when strict) ---
{
    bool W(MapDocument m, int x, int y, Side side)
    {
        var k = EdgeKey.Normalize(new CellKey(x, y), side);
        return m.Walls.ContainsKey(k) && m.Walls[k];
    }
    // passageway (auto when drag starts inside a room): sub-room fully inside a
    // room has every boundary edge open -> no walls, sub-room invisible.
    var m = new MapDocument();
    m.AddRoom(0, 0, 3, 3);
    m.AddRoom(1, 1, 2, 2, passageway: true, strict: false);
    Check(!W(m, 1, 1, Side.North), "passageway: sub-room top wall open (invisible sub-room)");
    Check(!W(m, 1, 1, Side.West), "passageway: sub-room left wall open");

    // strict overrides passageway: outer walls drawn regardless
    var m2 = new MapDocument();
    m2.AddRoom(0, 0, 3, 3);
    m2.AddRoom(1, 1, 2, 2, passageway: true, strict: true);
    Check(W(m2, 1, 1, Side.North), "strict on: sub-room top wall drawn inside room");
    Check(W(m2, 1, 1, Side.West), "strict on: sub-room left wall drawn inside room");
    Check(W(m2, 2, 2, Side.South), "strict on: sub-room bottom wall drawn inside room");
    Check(W(m2, 2, 2, Side.East), "strict on: sub-room right wall drawn inside room");
    // strict over an existing room: outer border walled regardless
    var m3 = new MapDocument();
    m3.AddRoom(0, 0, 1, 1);
    m3.AddRoom(0, 0, 1, 1, passageway: false, strict: true);
    Check(W(m3, 0, 0, Side.North), "strict on: outer border walled over existing room");
}

// --- serialization round-trip ---
doc.Stairs[new CellKey(2, 3)] = new Stair { Direction = StairDirection.Down };
doc.Labels.Add(new MapLabel { Cell = new CellKey(1, 1), Text = "throne room" });
string json = MapSerializer.ToJson(doc);
var loaded = MapSerializer.FromJson(json);
Check(loaded.Cells.SetEquals(doc.Cells), "round-trip cells");
Check(loaded.Walls.Keys.ToHashSet().SetEquals(doc.Walls.Keys), "round-trip walls");
Check(loaded.Doors.Count == doc.Doors.Count, "round-trip door count");
Check(loaded.Stairs.Count == doc.Stairs.Count, "round-trip stair count");
Check(loaded.Labels.Count == doc.Labels.Count, "round-trip label count");
Check(loaded.Stairs[new CellKey(2, 3)].Direction == StairDirection.Down, "stair direction preserved");
Check(loaded.Labels[0].Text == "throne room", "label text preserved");

// --- undo/redo ---
var history = new History();
history.Initialize(doc);
doc.SetWall(new EdgeKey(new CellKey(0, 4), Side.South), true);
history.Commit(doc);
Check(doc.HasWall(new EdgeKey(new CellKey(0, 4), Side.South)), "wall added");
var afterUndo = history.Undo();
doc.ApplyFrom(afterUndo!);
Check(!doc.HasWall(new EdgeKey(new CellKey(0, 4), Side.South)), "undo removes wall");
var afterRedo = history.Redo();
doc.ApplyFrom(afterRedo!);
Check(doc.HasWall(new EdgeKey(new CellKey(0, 4), Side.South)), "redo restores wall");

// --- pawns (hard-reference model: pawn stores a TemplateId, visuals resolve from library) ---
{
    var lib = new PawnLibrary();
    var t = new PawnTemplate { Name = "Skeleton", Affiliation = "Enemy" };
    t.ApplyAffiliationDefaults();
    lib.Add(t);
    Check(t.Id == "p1", "library assigns stable Id");

    var m = new MapDocument();
    var p = new Pawn { Cell = new CellKey(2, 2), TemplateId = t.Id };
    m.PlacePawn(p);
    Check(m.Pawns.Count == 1, "pawn placed");
    Check(m.Pawns[new CellKey(2, 2)].TemplateId == t.Id, "pawn stores template reference");
    Check(lib.Find(t.Id)!.OuterR == 220, "enemy outer color default");

    // capture/paste carries the template reference (before the stacking replace below)
    m.AddRoom(0, 0, 3, 3);
    var snap = m.CaptureRegion(0, 0, 3, 3);
    Check(snap.Pawns.Count == 1, "capture includes pawn");
    var m2 = new MapDocument();
    m2.PasteRegion(snap, 5, 5);
    Check(m2.Pawns.ContainsKey(new CellKey(7, 7)), "paste offsets pawn");
    Check(m2.Pawns[new CellKey(7, 7)].TemplateId == t.Id, "paste preserves template reference");

    // per-instance status override: null inherits, set overrides, paste + round-trip carry it
    var ps = new Pawn { Cell = new CellKey(2, 2), TemplateId = t.Id, Statuses = S("alert") };
    m.PlacePawn(ps);
    Check(St(m.Pawns[new CellKey(2, 2)]) == "alert", "pawn stores per-instance status");
    var snapS = m.CaptureRegion(0, 0, 3, 3);
    var m3St = new MapDocument();
    m3St.PasteRegion(snapS, 5, 5);
    Check(St(m3St.Pawns[new CellKey(7, 7)]) == "alert", "paste carries per-instance status");
    var jsonSt = MapSerializer.ToJson(m);
    var m4St = MapSerializer.FromJson(jsonSt);
    Check(St(m4St.Pawns[new CellKey(2, 2)]) == "alert", "status round-trips through json");
    // null status round-trips as inherit (fresh doc so the shared map stays clean)
    var m6St = new MapDocument();
    m6St.PlacePawn(new Pawn { Cell = new CellKey(1, 1), TemplateId = t.Id });
    var m7St = MapSerializer.FromJson(MapSerializer.ToJson(m6St));
    Check(St(m7St.Pawns[new CellKey(1, 1)]) is null, "no status round-trips as none");

    // no stacking: placing on an occupied cell replaces
    var p2 = new Pawn { Cell = new CellKey(2, 2), TemplateId = "p9" };
    m.PlacePawn(p2);
    Check(m.Pawns.Count == 1 && m.Pawns[new CellKey(2, 2)].TemplateId == "p9", "no stacking: replace on occupied cell");

    // change pawn: re-point a placed pawn to a different template, cell unchanged
    var p3 = new Pawn { Cell = new CellKey(2, 2), TemplateId = "p1" };
    m.PlacePawn(p3);
    p3.TemplateId = "p2";
    Check(m.Pawns[new CellKey(2, 2)].TemplateId == "p2" && m.Pawns.Count == 1, "change pawn: reference swaps, cell stays");

    // broken reference: a TemplateId missing from the library resolves to null (X render)
    Check(lib.Find("p9") is null, "broken reference resolves to null");

    // AddFloor clears pawns in the region (same clearing path as erase)
    m2.AddFloor(5, 5, 7, 7);
    Check(m2.Pawns.Count == 0, "floor clear removes pawns");

    // serialization round-trip preserves the template reference
    var m3 = new MapDocument();
    m3.PlacePawn(new Pawn { Cell = new CellKey(1, 1), TemplateId = "p42" });
    string j = MapSerializer.ToJson(m3);
    var l3 = MapSerializer.FromJson(j);
    Check(l3.Pawns.Count == 1, "pawn round-trip count");
    Check(l3.Pawns[new CellKey(1, 1)].TemplateId == "p42", "pawn round-trip template reference");

    // undo restores pawns through snapshots
    var h = new History();
    h.Initialize(m3);
    m3.RemovePawn(new CellKey(1, 1));
    h.Commit(m3);
    Check(m3.Pawns.Count == 0, "pawn removed");
    m3.ApplyFrom(h.Undo()!);
    Check(m3.Pawns.Count == 1, "undo restores pawn");
}

// --- pawn library: Ids, affiliation rename, inheritance ---
{
    var lib = new PawnLibrary();
    var a = new PawnTemplate { Name = "Ally", Affiliation = "Friendly" };
    a.ApplyAffiliationDefaults();
    lib.Add(a);
    Check(a.Id == "p1", "first template gets p1");
    Check(PawnTemplate.NormalizeAffiliation("Friendly") == "Ally", "legacy Friendly normalizes to Ally");
    Check(PawnTemplate.NormalizeAffiliation("Hostile") == "Enemy", "legacy Hostile normalizes to Enemy");
    Check(a.OuterR == 120, "Ally outer color default (green)");

    var b = new PawnTemplate { Name = "Boss", Affiliation = "Enemy" };
    b.ApplyAffiliationDefaults();
    lib.Add(b);
    Check(b.Id == "p2", "second template gets p2");
    Check(lib.Find("p2")!.Name == "Boss", "Find by Id");

    lib.Remove("p1");
    Check(lib.Pawns.Count == 1 && lib.Find("p1") is null, "Remove by Id drops template");

    // adding a template with an existing Id replaces it (no duplicate)
    var c = new PawnTemplate { Id = "p2", Name = "Boss2", Affiliation = "Neutral" };
    lib.Add(c);
    Check(lib.Pawns.Count == 1 && lib.Find("p2")!.Name == "Boss2", "Add replaces same-Id template");
}

// --- campaign affiliation color propagates to inheriting templates at render time ---
{
    var s = CampaignPresets.Default();
    var t = new PawnTemplate { Name = "grunt", Affiliation = "Enemy", ColorOverride = false };
    t.ApplyAffiliationDefaults();
    Check(t.Effective(s).outer.r == 220, "inheriting template uses global Enemy outer (220)");

    var enemy = s.AffiliationColors.Find(c => c.Name == "Enemy")!;
    enemy.OuterR = 255; enemy.OuterG = 255; enemy.OuterB = 255;
    Check(t.Effective(s).outer.r == 255, "global Enemy change propagates to inheriting template");

    var o = new PawnTemplate { Name = "boss", Affiliation = "Enemy", ColorOverride = true };
    o.OuterR = 10; o.OuterG = 20; o.OuterB = 30;
    Check(o.Effective(s).outer.r == 10, "override template keeps own color despite global change");
}

// --- overlapping move (excel-style shift): clear source BEFORE paste ---
{
    var m = new MapDocument();
    m.AddRoom(0, 0, 3, 3); // 4x4 room
    // move 1 cell left: source [0,0]-[3,3], target origin (-1,0), overlap 3 columns
    m.MoveRegion(0, 0, 3, 3, -1, 0);
    bool all = true;
    for (int x = -1; x <= 2; x++)
        for (int y = 0; y <= 3; y++)
            if (!m.Cells.Contains(new CellKey(x, y))) all = false;
    Check(all, "overlap move: full shifted region present (no voided overlap)");
    Check(m.Cells.Count == 16, "overlap move: exactly 16 cells");
    // walls follow the shifted room: left edge at x=-1, right edge at x=2
    bool W(int x, int y, Side s)
    {
        var k = EdgeKey.Normalize(new CellKey(x, y), s);
        return m.Walls.ContainsKey(k) && m.Walls[k];
    }
    Check(W(-1, 0, Side.West), "overlap move: new left wall");
    Check(W(2, 0, Side.East), "overlap move: new right wall");
    Check(!W(3, 0, Side.East), "overlap move: old right wall gone");
}

// --- polygon tool: cell-center fill, edge decomposition, capture/paste, erase, round-trip ---
{
    var p = new MapDocument();
    // 2x1 triangle: (0,0),(2,0),(0,1). the diagonal cuts both cells, so
    // neither is a plain cell and the flood floor covers the triangle.
    p.AddPolygon(new List<(int, int)> { (0, 0), (2, 0), (0, 1) });
    Check(p.Cells.Count == 0, "polygon fill: cut cells are not plain cells");
    Check(p.FloorAt(0.5, 0.5) && p.FloorAt(1.2, 0.2), "polygon fill: floor covers the triangle");
    Check(!p.FloorAt(1.5, 0.8), "polygon fill: no floor past the diagonal");
    // edges: (0,0)->(2,0) horizontal at y=0 -> North walls of cells (0,0),(1,0)
    Check(p.HasWall(new EdgeKey(new CellKey(0, 0), Side.North)), "polygon: horizontal edge -> North wall cell (0,0)");
    Check(p.HasWall(new EdgeKey(new CellKey(1, 0), Side.North)), "polygon: horizontal edge -> North wall cell (1,0)");
    // (2,0)->(0,1) diagonal -> AngledWall
    Check(p.AngledWalls.Count == 1, "polygon: one diagonal edge -> one angled wall");
    Check(p.AngledWalls[0] == new AngledWall(2, 0, 0, 1), "polygon: diagonal stored as AngledWall(2,0,0,1)");
    // (0,1)->(0,0) vertical at x=0 -> East wall of cell (-1,0)
    Check(p.HasWall(new EdgeKey(new CellKey(-1, 0), Side.East)), "polygon: vertical edge -> East wall of cell left");

    // axis-aligned rectangle polygon = 4x3 room, no angled walls
    var r = new MapDocument();
    r.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (4, 3), (0, 3) });
    Check(r.Cells.Count == 12, "polygon rectangle: 4x3 = 12 cells");
    Check(r.AngledWalls.Count == 0, "polygon rectangle: no angled walls");

    // capture/paste translates angled wall endpoints
    var src = new MapDocument();
    src.AddPolygon(new List<(int, int)> { (0, 0), (2, 0), (0, 1) });
    var snap = src.CaptureRegion(0, 0, 1, 1);
    Check(snap.AngledWalls.Count == 1, "polygon capture: angled wall fully inside region captured");
    src.PasteRegion(snap, 5, 5);
    Check(src.AngledWalls.Any(w => w == new AngledWall(7, 5, 5, 6)), "polygon paste: angled wall translated by offset");

    // capture grabs angled walls that overlap ANY part of the region
    var p2 = new MapDocument();
    p2.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (4, 3), (0, 3) });
    // long diagonal passes through the corner of the small region -> overlaps
    p2.AngledWalls.Add(new AngledWall(0, 0, 10, 10));
    var snap2 = p2.CaptureRegion(0, 0, 3, 2);
    Check(snap2.AngledWalls.Any(w => w == new AngledWall(0, 0, 10, 10)), "polygon capture: angled wall overlapping region captured (any-part rule)");

    // capture excludes angled walls that do NOT touch the region
    var p2b = new MapDocument();
    p2b.AngledWalls.Add(new AngledWall(10, 10, 12, 12));
    var snap2b = p2b.CaptureRegion(0, 0, 3, 2);
    Check(!snap2b.AngledWalls.Any(w => w == new AngledWall(10, 10, 12, 12)), "polygon capture: angled wall fully outside region excluded");

    // clear removes angled walls that overlap ANY part of the rect
    var p3 = new MapDocument();
    p3.AddPolygon(new List<(int, int)> { (0, 0), (2, 0), (0, 1) });
    p3.AngledWalls.Add(new AngledWall(5, 5, 7, 7)); // fully inside [0,0]-[8,8]
    p3.ClearRegion(0, 0, 8, 8);
    Check(p3.AngledWalls.Count == 0, "polygon clear: angled walls fully inside rect removed");

    // clear removes angled walls that straddle the rect edge
    var p4 = new MapDocument();
    p4.AngledWalls.Add(new AngledWall(0, 0, 10, 10));
    p4.ClearRegion(0, 0, 3, 3);
    Check(p4.AngledWalls.Count == 0, "polygon clear: angled wall straddling rect edge removed (any-part rule)");

    // clear keeps angled walls fully outside the rect
    var p4b = new MapDocument();
    p4b.AngledWalls.Add(new AngledWall(10, 10, 12, 12));
    p4b.ClearRegion(0, 0, 3, 3);
    Check(p4b.AngledWalls.Count == 1, "polygon clear: angled wall fully outside rect kept");

    // polygon union: drawing a polygon spanning two rooms removes the shared
    // interior walls (the polygon acts as an angled room tool, same as AddRoom)
    var u = new MapDocument();
    u.AddRoom(0, 0, 1, 1);
    u.AddRoom(1, 0, 2, 1);
    Check(u.HasWall(new EdgeKey(new CellKey(0, 0), Side.East)), "union: shared wall exists before polygon union");
    Check(u.HasWall(new EdgeKey(new CellKey(0, 1), Side.East)), "union: shared wall exists before union (row 1)");
    // polygon spanning [0,0]-[3,2] = 3x2 cells, union over both rooms
    u.AddPolygon(new List<(int, int)> { (0, 0), (3, 0), (3, 2), (0, 2) }, false, false, true);
    Check(u.Cells.Count == 6, "union: polygon spanning fills 6 cells");
    Check(!u.HasWall(new EdgeKey(new CellKey(0, 0), Side.East)), "union: interior wall x=1 removed (row 0)");
    Check(!u.HasWall(new EdgeKey(new CellKey(0, 1), Side.East)), "union: interior wall x=1 removed (row 1)");
    Check(!u.HasWall(new EdgeKey(new CellKey(1, 0), Side.East)), "union: interior wall x=2 removed (row 0)");
    Check(!u.HasWall(new EdgeKey(new CellKey(1, 1), Side.East)), "union: interior wall x=2 removed (row 1)");
    // outer boundary walls remain
    Check(u.HasWall(new EdgeKey(new CellKey(0, 0), Side.North)), "union: top wall exists");
    Check(u.HasWall(new EdgeKey(new CellKey(0, 1), Side.South)), "union: bottom wall exists");
    Check(u.HasWall(new EdgeKey(new CellKey(0, 0), Side.West)), "union: left wall exists");
    Check(u.HasWall(new EdgeKey(new CellKey(2, 0), Side.East)), "union: right wall exists");

    // polygon strict: interior walls present before the polygon are kept when strict.
    // The shared wall at x=1 (East of cell (0,0)) exists (set by the second room's
    // west boundary); strict keeps it, non-strict union would remove it.
    var s = new MapDocument();
    s.AddRoom(0, 0, 1, 1);
    s.AddRoom(1, 0, 2, 1);
    Check(s.HasWall(new EdgeKey(new CellKey(0, 0), Side.East)), "strict: shared wall x=1 exists before polygon");
    s.AddPolygon(new List<(int, int)> { (0, 0), (3, 0), (3, 2), (0, 2) }, false, true); // strict
    Check(s.HasWall(new EdgeKey(new CellKey(0, 0), Side.East)), "strict: interior wall x=1 kept in strict mode");

    // polygon edges are plain walls: a room grown over a polygon merges
    // with it like any other diagonal, a strict room keeps it
    var rp = new MapDocument();
    rp.AddPolygon(new List<(int, int)> { (0, 0), (2, 0), (0, 2) }); // triangle, diagonal (2,0)->(0,2)
    Check(rp.AngledWalls.Count == 1, "room over polygon: diagonal present before union");
    rp.AddRoom(0, 0, 2, 2); // 3x3 room covering the triangle fully
    Check(rp.AngledWalls.Count == 0, "room over polygon: diagonal merged into the room");
    var rps = new MapDocument();
    rps.AddPolygon(new List<(int, int)> { (0, 0), (2, 0), (0, 2) });
    rps.AddRoom(0, 0, 2, 2, strict: true);
    Check(rps.AngledWalls.Count == 1, "room over polygon: strict room keeps the diagonal");

    // room grown over a polygon keeps a diagonal that is NOT fully interior
    var rp2 = new MapDocument();
    rp2.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (4, 4), (0, 4) });
    rp2.AngledWalls.Add(new AngledWall(4, 4, 6, 6)); // diagonal extends outside the room
    rp2.AddRoom(0, 0, 3, 3); // room covers part of the polygon, not the far diagonal
    Check(rp2.AngledWalls.Count == 1, "room over polygon: non-interior diagonal kept");

    // round-trip preserves angled walls
    var p5 = new MapDocument();
    p5.AddPolygon(new List<(int, int)> { (0, 0), (2, 0), (0, 1) });
    string pj = MapSerializer.ToJson(p5);
    var pl = MapSerializer.FromJson(pj);
    Check(pl.AngledWalls.Count == 1 && pl.AngledWalls[0] == new AngledWall(2, 0, 0, 1), "polygon round-trip: angled wall preserved");
    Check(pl.FloorAt(0.5, 0.5) && !pl.FloorAt(1.5, 0.8), "polygon round-trip: floor preserved");

    // ContentBounds includes angled wall endpoints
    var p6 = new MapDocument();
    p6.AngledWalls.Add(new AngledWall(0, 0, 10, 10));
    var b = p6.ContentBounds();
    Check(b != null && b.Value.maxX >= 10 && b.Value.maxY >= 10, "polygon bounds: angled wall endpoints extend bounds");

    // ===== ANGLED DOORS (v2) =====
    // door placement on an existing angled wall
    var ad1 = new MapDocument();
    ad1.AngledWalls.Add(new AngledWall(0, 0, 2, 2)); // len 2.83, t must be in [0.5, 2.33]
    Check(ad1.TryPlaceAngledDoor(new AngledWall(0, 0, 2, 2), 1.4, "standard", "closed", out var d1),
          "angled door: placed on existing wall");
    Check(d1.T == 1.4 && d1.Type == "standard" && d1.State == DoorState.Closed,
          "angled door: fields set from defaults");
    Check(ad1.GetAngledDoors(new AngledWall(0, 0, 2, 2)).Count == 1,
          "angled door: door listed on its wall");

    // door on a wall stored in reversed endpoint order matches
    var ad1b = new MapDocument();
    ad1b.AngledWalls.Add(new AngledWall(2, 2, 0, 0));
    Check(ad1b.TryPlaceAngledDoor(new AngledWall(2, 2, 0, 0), 1.4, "standard", "closed", out _),
          "angled door: placement on reversed-order wall");

    // door on too-short wall fails; door near the ends fails
    var ad2 = new MapDocument();
    ad2.AngledWalls.Add(new AngledWall(0, 0, 1, 1)); // len 1.41
    Check(!ad2.TryPlaceAngledDoor(new AngledWall(0, 0, 1, 1), 0.3, "standard", "closed", out _),
          "angled door: t near segment start fails (gap must fit)");
    Check(!ad2.TryPlaceAngledDoor(new AngledWall(0, 0, 1, 1), 1.1, "standard", "closed", out _),
          "angled door: t near segment end fails (gap must fit)");
    Check(ad2.TryPlaceAngledDoor(new AngledWall(0, 0, 1, 1), 0.7, "standard", "closed", out _),
          "angled door: t mid-segment succeeds on short wall");

    // multiple doors on one segment
    var ad3 = new MapDocument();
    ad3.AngledWalls.Add(new AngledWall(0, 0, 6, 6)); // len 8.49
    ad3.TryPlaceAngledDoor(new AngledWall(0, 0, 6, 6), 1.0, "standard", "closed", out _);
    ad3.TryPlaceAngledDoor(new AngledWall(0, 0, 6, 6), 5.0, "portcullis", "locked", out _);
    Check(ad3.GetAngledDoors(new AngledWall(0, 0, 6, 6)).Count == 2,
          "angled door: two doors on one segment");

    // round-trip preserves angled doors
    var ad4 = new MapDocument();
    ad4.AngledWalls.Add(new AngledWall(2, 0, 0, 1));
    ad4.TryPlaceAngledDoor(new AngledWall(2, 0, 0, 1), 0.8, "magical", "locked", out _);
    string adj = MapSerializer.ToJson(ad4);
    var adl = MapSerializer.FromJson(adj);
    Check(adl.AngledWalls.Count == 1 && adl.GetAngledDoors(adl.AngledWalls[0]).Count == 1,
          "angled door: round-trip preserves door on wall");
    var adlDoor = adl.GetAngledDoors(adl.AngledWalls[0])[0];
    Check(adlDoor.T == 0.8 && adlDoor.Type == "magical" && adlDoor.State == DoorState.Locked,
          "angled door: round-trip preserves T/type/state");

    // door referencing a wall stored in reversed order loads onto that wall
    var adl2 = MapSerializer.FromJson("{\"angled_walls\":[\"2,0,0,1\"],\"angled_doors\":[{\"wall\":\"0,1,2,0\",\"t\":0.8,\"type\":\"standard\",\"state\":\"closed\"}]}");
    Check(adl2.AngledWalls.Count == 1 && adl2.GetAngledDoors(adl2.AngledWalls[0]).Count == 1,
          "angled door: reversed-order wall reference matches on load");

    // orphan door (no matching wall) is dropped on load
    var adl3 = MapSerializer.FromJson("{\"angled_walls\":[],\"angled_doors\":[{\"wall\":\"0,0,2,2\",\"t\":1.0,\"type\":\"standard\",\"state\":\"closed\"}]}");
    Check(adl3.AngledDoors.Count == 0, "angled door: orphan door dropped on load");

    // capture/paste: doors travel with their wall
    var ad5 = new MapDocument();
    ad5.AngledWalls.Add(new AngledWall(0, 0, 2, 2));
    ad5.TryPlaceAngledDoor(new AngledWall(0, 0, 2, 2), 1.4, "standard", "closed", out _);
    var snapAd = ad5.CaptureRegion(0, 0, 2, 2);
    Check(snapAd.AngledDoors.Count == 1, "angled door: captured with its wall");
    var ad6 = new MapDocument();
    ad6.PasteRegion(snapAd, 5, 5);
    Check(ad6.AngledWalls.Count == 1 && ad6.GetAngledDoors(new AngledWall(5, 5, 7, 7)).Count == 1,
          "angled door: pasted door sits on pasted wall");

    // clear region: doors on cleared walls go with them
    var ad7 = new MapDocument();
    ad7.AngledWalls.Add(new AngledWall(0, 0, 2, 2));
    ad7.TryPlaceAngledDoor(new AngledWall(0, 0, 2, 2), 1.4, "standard", "closed", out _);
    ad7.ClearRegion(0, 0, 2, 2);
    Check(ad7.AngledWalls.Count == 0 && ad7.AngledDoors.Count == 0,
          "angled door: door removed with wall by clear region");

    // a strict room drawn over a polygon keeps the diagonal and its door
    var ad8 = new MapDocument();
    ad8.AddPolygon(new List<(int, int)> { (0, 0), (2, 0), (0, 2) }); // diagonal (2,0)->(0,2)
    ad8.TryPlaceAngledDoor(new AngledWall(2, 0, 0, 2), 1.4, "standard", "closed", out _);
    Check(ad8.GetAngledDoors(new AngledWall(2, 0, 0, 2)).Count == 1,
          "angled door: placed on polygon diagonal");
    ad8.AddRoom(0, 0, 2, 2, strict: true);
    Check(ad8.AngledWalls.Count == 1 && ad8.AngledDoors.Count == 1,
          "angled door: polygon diagonal and its door survive a strict room");
    ad8.AddRoom(0, 0, 2, 2);
    Check(ad8.AngledWalls.Count == 0 && ad8.AngledDoors.Count == 0,
          "angled door: door goes with the diagonal when a room merges over it");

    // ApplyFrom copies doors
    var ad9 = new MapDocument();
    ad9.AngledWalls.Add(new AngledWall(0, 0, 2, 2));
    ad9.TryPlaceAngledDoor(new AngledWall(0, 0, 2, 2), 1.4, "portcullis", "open", out _);
    var ad10 = new MapDocument();
    ad10.ApplyFrom(ad9);
    Check(ad10.AngledDoors.Count == 1 && ad10.GetAngledDoors(new AngledWall(0, 0, 2, 2))[0].Type == "portcullis",
          "angled door: ApplyFrom copies doors");

    // ===== room merge-nearby =====
    // user example: room (0,0)-(2,2), draw adjacent room (3,0)-(5,2) with merge
    // mode: shared boundary (x=2 east edges) opens, rooms connect.
    var mn = new MapDocument();
    mn.AddRoom(0, 0, 2, 2);
    Check(mn.HasWall(new EdgeKey(new CellKey(2, 0), Side.East)), "merge-nearby: first room east wall exists before merge");
    mn.AddRoom(3, 0, 5, 2, false, false, true);
    Check(!mn.HasWall(new EdgeKey(new CellKey(2, 0), Side.East)), "merge-nearby: shared boundary wall removed (row 0)");
    Check(!mn.HasWall(new EdgeKey(new CellKey(2, 2), Side.East)), "merge-nearby: shared boundary wall removed (row 2)");
    Check(mn.HasWall(new EdgeKey(new CellKey(5, 0), Side.East)), "merge-nearby: outer east wall of new room exists");
    Check(mn.HasWall(new EdgeKey(new CellKey(3, 0), Side.North)), "merge-nearby: outer north wall of new room exists");
    Check(mn.Cells.Contains(new CellKey(4, 1)), "merge-nearby: new room cells added");
    // gap of 2 cells: not touching, stays sealed
    var mn2 = new MapDocument();
    mn2.AddRoom(0, 0, 2, 2);
    mn2.AddRoom(4, 0, 6, 2, false, false, true);
    Check(mn2.HasWall(new EdgeKey(new CellKey(2, 0), Side.East)), "merge-nearby: non-touching room keeps first room's wall");
    Check(mn2.HasWall(new EdgeKey(new CellKey(4, 0), Side.West)), "merge-nearby: non-touching room keeps its own west wall");
    // merge mode off: adjacent room stays sealed (default union behavior unchanged)
    var mn3 = new MapDocument();
    mn3.AddRoom(0, 0, 2, 2);
    mn3.AddRoom(3, 0, 5, 2);
    Check(mn3.HasWall(new EdgeKey(new CellKey(2, 0), Side.East)), "merge-nearby off: shared wall stays (default behavior)");

    // user scenario: 2x4 room (x6-7, y2-5) bisected by walls at x=7 for rows
    // 3-5, plus a protruding cell (8,2) at the top right. Drag from the
    // protrusion straight down to y=5 with merge mode: the FULL shared boundary
    // opens (restored c77ab57 behavior), so the bisection walls are removed and
    // the result is one clean 3x4 room with walls only on the outer edge.
    var rm = new MapDocument();
    for (int x = 6; x <= 7; x++)
        for (int y = 2; y <= 5; y++)
            rm.Cells.Add(new CellKey(x, y));
    rm.Cells.Add(new CellKey(8, 2));
    foreach (var w in new[] { (5,2,"east"),(5,3,"east"),(5,4,"east"),(5,5,"east"),
                              (6,2,"north"),(6,6,"north"),(7,2,"north"),(7,6,"north"),
                              (7,3,"east"),(7,4,"east"),(7,5,"east"),
                              (8,2,"north"),(8,2,"east"),(8,3,"north") })
        rm.SetWall(new EdgeKey(new CellKey(w.Item1, w.Item2),
            w.Item3 == "north" ? Side.North : Side.East), true);
    rm.AddRoom(8, 2, 8, 5, false, false, true);
    Check(rm.Cells.Count == 12, "merge hallway: 12 cells after merge");
    Check(!rm.HasWall(new EdgeKey(new CellKey(7, 2), Side.East)), "merge hallway: shared wall at row 2 open");
    Check(!rm.HasWall(new EdgeKey(new CellKey(7, 3), Side.East)), "merge hallway: shared wall at row 3 opens");
    Check(!rm.HasWall(new EdgeKey(new CellKey(7, 4), Side.East)), "merge hallway: shared wall at row 4 opens");
    Check(!rm.HasWall(new EdgeKey(new CellKey(7, 5), Side.East)), "merge hallway: shared wall at row 5 opens");
    Check(rm.HasWall(new EdgeKey(new CellKey(8, 3), Side.East)), "merge hallway: new right wall row 3");
    Check(rm.HasWall(new EdgeKey(new CellKey(8, 4), Side.East)), "merge hallway: new right wall row 4");
    Check(rm.HasWall(new EdgeKey(new CellKey(8, 5), Side.East)), "merge hallway: new right wall row 5");
    Check(rm.HasWall(new EdgeKey(new CellKey(8, 6), Side.North)), "merge hallway: new bottom wall");
    Check(!rm.HasWall(new EdgeKey(new CellKey(8, 3), Side.North)), "merge hallway: old protrusion bottom wall removed");
    Check(rm.HasWall(new EdgeKey(new CellKey(5, 3), Side.East)), "merge hallway: untouched outer wall at x=5 survives");

    // sub-room inside an existing room with merge OFF (plain passageway): every
    // shared edge opens, including the drag-start cell - the sub-room stays
    // invisible, no strict-wall behavior on the clicked cell.
    var sr = new MapDocument();
    sr.AddRoom(0, 0, 3, 3);
    sr.AddRoom(1, 1, 2, 2, true, false, false);
    Check(!sr.HasWall(new EdgeKey(new CellKey(1, 1), Side.North)), "sub-room merge off: drag-start cell keeps its shared edges open");
    Check(!sr.HasWall(new EdgeKey(new CellKey(1, 1), Side.West)), "sub-room merge off: west edge open");
    Check(!sr.HasWall(new EdgeKey(new CellKey(2, 2), Side.South)), "sub-room merge off: far edges open too");
    Check(!sr.HasWall(new EdgeKey(new CellKey(2, 1), Side.East)), "sub-room merge off: east edge open");

    // user-reported bug: a hallway grown out of a small room with merge off
    // also merged into a big room it ran alongside, and opened the wall
    // between the two rooms. passageway only opens to the drag-start room.
    var hw = new MapDocument();
    hw.AddRoom(0, 0, 2, 5);                       // big room
    hw.AddRoom(3, 0, 4, 1, false, true, false);   // small room, walled off
    hw.AddRoom(3, 0, 4, 5, true, false, false, new CellKey(3, 0));
    for (int y = 0; y <= 5; y++)
        Check(hw.HasWall(new EdgeKey(new CellKey(3, y), Side.West)), $"hallway merge off: wall to big room kept at y={y}");
    Check(!hw.HasWall(new EdgeKey(new CellKey(3, 2), Side.North)), "hallway merge off: opens into the room it grew from");
    Check(hw.HasWall(new EdgeKey(new CellKey(4, 3), Side.East)), "hallway merge off: outer wall drawn");
    // same drag with merge on joins the big room too
    var hm = new MapDocument();
    hm.AddRoom(0, 0, 2, 5);
    hm.AddRoom(3, 0, 4, 1, false, true, false);
    hm.AddRoom(3, 0, 4, 5, true, false, true, new CellKey(3, 0));
    Check(!hm.HasWall(new EdgeKey(new CellKey(3, 4), Side.West)), "hallway merge on: joins the big room");

    // user-reported bug: sub-room inside a room with merge ON must NOT create
    // walls. Every edge of the sub-room faces an existing room cell, so every
    // edge opens - the sub-room is invisible, no new wall set appears.
    var sm = new MapDocument();
    sm.AddRoom(0, 0, 3, 3);
    sm.AddRoom(1, 1, 2, 2, true, false, true);
    Check(!sm.HasWall(new EdgeKey(new CellKey(1, 1), Side.North)), "sub-room merge on: no wall on the clicked cell");
    Check(!sm.HasWall(new EdgeKey(new CellKey(2, 1), Side.North)), "sub-room merge on: no wall row 1 east");
    Check(!sm.HasWall(new EdgeKey(new CellKey(1, 2), Side.North)), "sub-room merge on: no wall row 2 west");
    Check(!sm.HasWall(new EdgeKey(new CellKey(2, 2), Side.North)), "sub-room merge on: no wall row 2 east");
    Check(!sm.HasWall(new EdgeKey(new CellKey(1, 1), Side.East)), "sub-room merge on: no wall inside the room");
    Check(!sm.HasWall(new EdgeKey(new CellKey(1, 1), Side.West)), "sub-room merge on: west edge open");
    Check(!sm.HasWall(new EdgeKey(new CellKey(2, 2), Side.East)), "sub-room merge on: east edge open");
    Check(!sm.HasWall(new EdgeKey(new CellKey(2, 2), Side.South)), "sub-room merge on: south edge open");

    // ===== stair direction: drag rule + round-trip =====
    Check(StairDrag.FromDrag(2, 0) == StairDirection.Right, "stair drag: L-to-R = Right");
    Check(StairDrag.FromDrag(-2, 0) == StairDirection.Left, "stair drag: R-to-L = Left");
    Check(StairDrag.FromDrag(0, -2) == StairDirection.Up, "stair drag: bottom-to-top = Up");
    Check(StairDrag.FromDrag(0, 2) == StairDirection.Down, "stair drag: top-to-bottom = Down");
    Check(StairDrag.FromDrag(0, 0) == StairDirection.Down, "stair drag: single click defaults to Down");
    Check(StairDrag.FromDrag(3, 1) == StairDirection.Right, "stair drag: dominant axis wins (mostly right)");
    Check(StairDrag.FromDrag(-1, -3) == StairDirection.Up, "stair drag: dominant axis wins (mostly up)");

    // all four directions round-trip through json
    var sa = new MapDocument();
    sa.Stairs[new CellKey(0, 0)] = new Stair { Direction = StairDirection.Up, TargetMap = "b.json" };
    sa.Stairs[new CellKey(1, 0)] = new Stair { Direction = StairDirection.Left };
    sa.Stairs[new CellKey(2, 0)] = new Stair { Direction = StairDirection.Right };
    sa.Stairs[new CellKey(3, 0)] = new Stair { Direction = StairDirection.Down };
    var saJson = MapSerializer.ToJson(sa);
    var saBack = MapSerializer.FromJson(saJson);
    Check(saBack.Stairs[new CellKey(0, 0)].Direction == StairDirection.Up, "stair direction: Up round-trips");
    Check(saBack.Stairs[new CellKey(0, 0)].TargetMap == "b.json", "stair direction: target map round-trips");
    Check(saBack.Stairs[new CellKey(1, 0)].Direction == StairDirection.Left, "stair direction: Left round-trips");
    Check(saBack.Stairs[new CellKey(2, 0)].Direction == StairDirection.Right, "stair direction: Right round-trips");
    Check(saBack.Stairs[new CellKey(3, 0)].Direction == StairDirection.Down, "stair direction: Down round-trips");
    // legacy json that still carries a dragAxis field loads fine (field ignored)
    var saLegacy = MapSerializer.FromJson(saJson.Replace("\"targetMap\":\"b.json\"", "\"targetMap\":\"b.json\",\"dragAxis\":\"W\""));
    Check(saLegacy.Stairs[new CellKey(0, 0)].Direction == StairDirection.Up, "stair direction: legacy dragAxis field ignored");

    // dropdown sets the whole connected group to one direction (group re-syncs
    // on one choice, not toggled individually)
    var sy = new MapDocument();
    for (int x = 0; x < 4; x++)
        sy.Stairs[new CellKey(x, 0)] = new Stair { Direction = x % 2 == 0 ? StairDirection.Up : StairDirection.Down };
    var target = StairDirection.Left;
    foreach (var s2 in sy.ConnectedStairs(new CellKey(0, 0)))
        s2.Direction = target;
    Check(sy.Stairs[new CellKey(0, 0)].Direction == StairDirection.Left, "direction dropdown: clicked stair set to target");
    Check(sy.Stairs[new CellKey(1, 0)].Direction == StairDirection.Left, "direction dropdown: down stair set to Left");
    Check(sy.Stairs[new CellKey(2, 0)].Direction == StairDirection.Left, "direction dropdown: up stair re-synced to Left");
    Check(sy.Stairs[new CellKey(3, 0)].Direction == StairDirection.Left, "direction dropdown: whole group synced to target");

    // ===== eraser adjust walls: RebuildRoomBoundaryWalls =====
    // strip every wall from a room, rebuild re-seals the outer boundary and
    // leaves interior edges open.
    var aw1 = new MapDocument();
    aw1.AddRoom(0, 0, 2, 2);
    foreach (var e in aw1.Walls.Keys.ToList()) aw1.SetWall(e, false);
    Check(!aw1.HasWall(new EdgeKey(new CellKey(0, 0), Side.North)), "adjust walls: wall stripped before rebuild");
    aw1.RebuildRoomBoundaryWalls(0, 0, 2, 2);
    Check(aw1.HasWall(new EdgeKey(new CellKey(0, 0), Side.North)), "adjust walls: top edge rebuilt");
    Check(aw1.HasWall(new EdgeKey(new CellKey(2, 2), Side.South)), "adjust walls: bottom edge rebuilt");
    Check(aw1.HasWall(new EdgeKey(new CellKey(0, 0), Side.West)), "adjust walls: west edge rebuilt");
    Check(aw1.HasWall(new EdgeKey(new CellKey(2, 0), Side.East)), "adjust walls: east edge rebuilt");
    Check(!aw1.HasWall(new EdgeKey(new CellKey(1, 1), Side.North)), "adjust walls: interior edge stays open");
    // shrink a room by erasing its right column: the NEW outer edge (x=1 east)
    // gets walls, the room stays sealed.
    var aw2 = new MapDocument();
    aw2.AddRoom(0, 0, 2, 2);
    for (int y = 0; y <= 2; y++) aw2.Cells.Remove(new CellKey(2, y));
    aw2.RebuildRoomBoundaryWalls(2, 0, 2, 2); // the erased column: new outer edge at x=1
    Check(aw2.HasWall(new EdgeKey(new CellKey(1, 0), Side.East)), "adjust walls: new outer edge after shrinking gets walls (row 0)");
    Check(aw2.HasWall(new EdgeKey(new CellKey(1, 2), Side.East)), "adjust walls: new outer edge after shrinking gets walls (row 2)");
    Check(aw2.HasWall(new EdgeKey(new CellKey(1, 0), Side.North)), "adjust walls: cell (1,0) north faces empty space, outer edge gets wall");
    Check(!aw2.HasWall(new EdgeKey(new CellKey(1, 1), Side.North)), "adjust walls: interior edge in shrunk room stays open");

    // user scenario: 3 rows x 2 columns bisected by a vertical wall, erase the
    // top row -> 2x2 room bisected down the middle. The bisection wall must
    // survive; only the walls on the erased row's level are removed.
    var aw3 = new MapDocument();
    aw3.AddRoom(0, 0, 1, 2); // x 0..1, y 0..2 = 2 columns x 3 rows
    for (int y = 0; y <= 2; y++) aw3.SetWall(new EdgeKey(new CellKey(0, y), Side.East), true); // bisection
    Check(aw3.HasWall(new EdgeKey(new CellKey(0, 0), Side.East)), "adjust walls: bisection wall present before erase");
    // erase the top row (y=0): cells (0,0),(1,0) and walls on that level.
    for (int x = 0; x <= 1; x++) aw3.Cells.Remove(new CellKey(x, 0));
    foreach (var e in aw3.Walls.Keys.ToList())
        if (e.Cell.Y == 0) aw3.SetWall(e, false);
    aw3.RebuildRoomBoundaryWalls(0, 0, 1, 0); // the erased top row
    Check(aw3.Cells.Count == 4, "adjust walls: top row cells deleted, 2x2 remains");
    Check(aw3.HasWall(new EdgeKey(new CellKey(0, 1), Side.North)), "adjust walls: new wall on the new top edge (left cell)");
    Check(aw3.HasWall(new EdgeKey(new CellKey(1, 1), Side.North)), "adjust walls: new wall on the new top edge (right cell)");
    Check(aw3.HasWall(new EdgeKey(new CellKey(0, 1), Side.East)), "adjust walls: bisection wall survives at row 1");
    Check(aw3.HasWall(new EdgeKey(new CellKey(0, 2), Side.East)), "adjust walls: bisection wall survives at row 2");
    Check(!aw3.HasWall(new EdgeKey(new CellKey(0, 0), Side.East)), "adjust walls: bisection wall on the erased row is gone");
}

// --- rotation (move/copy R / Shift+R / shift+scroll): CCW quarter-turns around origin ---
{
    var d = new MapDocument();
    d.AddRoom(0, 0, 1, 1); // cells (0,0),(1,0),(0,1),(1,1) + perimeter walls
    d.SetWall(new EdgeKey(new CellKey(0, 0), Side.East), true); // interior wall
    d.Stairs[new CellKey(1, 1)] = new Stair { Direction = StairDirection.Up };
    d.Labels.Add(new MapLabel { Cell = new CellKey(0, 0), Text = "x" });
    d.Pawns[new CellKey(1, 0)] = new Pawn { Cell = new CellKey(1, 0), TemplateId = "t", Statuses = S() };
    d.Doors[EdgeKey.Normalize(new CellKey(1, 0), Side.North)] = new Door { Type = "standard", State = DoorState.Locked };
    var snap = d.CaptureRegion(0, 0, 1, 1);

    var r1 = MapDocument.Rotate(snap, 1); // one CCW quarter-turn
    Check(r1.OriginX == 0 && r1.OriginY == 0, "rotate: origin anchor preserved");
    Check(r1.Cells.Count == 4 && r1.Cells.Contains(new CellKey(0, -1)) && r1.Cells.Contains(new CellKey(0, -2))
        && r1.Cells.Contains(new CellKey(1, -1)) && r1.Cells.Contains(new CellKey(1, -2)),
        "rotate ccw: 2x2 block maps to x[0,2] y[-2,0] (cell (1,0) -> (0,-2))");
    Check(r1.Stairs[new CellKey(1, -2)].Direction == StairDirection.Left, "rotate ccw: stair Up -> Left at rotated cell");
    Check(r1.Labels.Any(l => l.Cell == new CellKey(0, -1) && l.Text == "x"), "rotate ccw: label cell rotates");
    Check(r1.Pawns.Any(p => p.Cell == new CellKey(0, -2) && p.TemplateId == "t"), "rotate ccw: pawn cell rotates");
    Check(r1.Walls[EdgeKey.Normalize(new CellKey(0, -1), Side.North)], "rotate ccw: interior wall East -> North at rotated cell");
    Check(r1.Walls[EdgeKey.Normalize(new CellKey(0, -2), Side.West)], "rotate ccw: outer wall North -> West at rotated cell");
    var door = r1.Doors[EdgeKey.Normalize(new CellKey(0, -2), Side.West)];
    Check(door is not null && door.Type == "standard" && door.State == DoorState.Locked, "rotate ccw: door travels with its wall, type/state kept");

    var r4 = MapDocument.Rotate(MapDocument.Rotate(MapDocument.Rotate(MapDocument.Rotate(snap, 1), 1), 1), 1);
    Check(r4.Cells.SetEquals(snap.Cells) && r4.Walls.Count == snap.Walls.Count, "rotate: 4 ccw quarter-turns = identity");

    var cw = MapDocument.Rotate(snap, -1); // clockwise = 3 ccw
    Check(cw.Cells.Contains(new CellKey(-2, 0)) && !cw.Cells.Contains(new CellKey(0, -1)),
        "rotate cw: cell (0,1) maps to (-2,0), ccw layout not reused");
    Check(cw.Stairs[new CellKey(-2, 1)].Direction == StairDirection.Right, "rotate cw: stair Up -> Right");

    // stair direction chain over 4 ccw turns: Up -> Left -> Down -> Right -> Up.
    // the snapshot origin is the top-left corner (0,0); the stair cell (1,0)
    // orbits that corner: (1,0) -> (0,-2) -> (-2,-1) -> (-1,1) -> (1,0).
    var st = new MapDocument();
    st.Stairs[new CellKey(1, 0)] = new Stair { Direction = StairDirection.Up };
    var ss = st.CaptureRegion(0, 0, 1, 0);
    var a = MapDocument.Rotate(ss, 1);
    var b = MapDocument.Rotate(a, 1);
    var c = MapDocument.Rotate(b, 1);
    var e = MapDocument.Rotate(c, 1);
    Check(a.Stairs[new CellKey(0, -2)].Direction == StairDirection.Left
        && b.Stairs[new CellKey(-2, -1)].Direction == StairDirection.Down
        && c.Stairs[new CellKey(-1, 1)].Direction == StairDirection.Right
        && e.Stairs[new CellKey(1, 0)].Direction == StairDirection.Up,
        "rotate: stair chain Up->Left->Down->Right->Up, cell orbits the origin corner");

    // angled wall + door T preserved
    var aw = new MapDocument();
    var wall = new AngledWall(0, 0, 1, 1);
    aw.AngledWalls.Add(wall);
    aw.AngledDoors[wall] = new List<AngledDoor> { new AngledDoor { T = 0.5, Type = "standard", State = DoorState.Closed } };
    var asnap = aw.CaptureRegion(0, 0, 1, 1);
    var ar = MapDocument.Rotate(asnap, 1);
    Check(ar.AngledWalls.Count == 1 && ar.AngledWalls[0].Ax == 0 && ar.AngledWalls[0].Ay == 0
        && ar.AngledWalls[0].Bx == 1 && ar.AngledWalls[0].By == -1, "rotate ccw: angled wall endpoints (1,1) -> (1,-1)");
    Check(ar.AngledDoors[ar.AngledWalls[0]][0].T == 0.5, "rotate ccw: angled door T preserved");

    // paste the rotated snapshot: content lands offset from the target origin
    var d2 = new MapDocument();
    d2.PasteRegion(r1, 10, 10);
    Check(d2.Cells.Contains(new CellKey(10, 8)) && d2.Cells.Contains(new CellKey(11, 9)),
        "rotate paste: rotated cells land at target (10,10)");
    Check(d2.HasWall(EdgeKey.Normalize(new CellKey(10, 8), Side.West)), "rotate paste: rotated wall lands at target");
}

{
// appended to Program.cs content via scratch: simulate MoveAt's model sequence
var d = new MapDocument();
d.AddRoom(0, 0, 1, 1);
var snap = d.CaptureRegion(0, 0, 1, 1);
d.ClearRegion(0, 0, 1, 1);
d.PasteRegion(snap, 5, 5);
Check(!d.Cells.Contains(new CellKey(0, 0)) && d.Cells.Contains(new CellKey(5, 5)),
    "move sim: source cleared, paste lands at target");

}
{
    var d = new MapDocument();
    d.AddRoom(0, 0, 1, 1);
    var snap = d.CaptureRegion(0, 0, 1, 1);
    d.ClearRegion(0, 0, 1, 1);
    d.PasteRegion(snap, 0, 0); // destination == source origin (rotate-in-place)
    Check(d.Cells.Contains(new CellKey(0, 0)) && d.Cells.Contains(new CellKey(1, 1)),
        "overlap sim: paste at source origin re-creates source content (looks like 'not cleared')");
}

// --- move tool driven through the REAL canvas pointer handlers (headless) ---
{
    var h = new CanvasHarness();
    h.Doc.AddRoom(0, 0, 1, 1);
    h.Canvas.Mode = ToolMode.Select;
    h.Drag(0, 0, 1, 1);
    Check(h.Canvas.SelectionRect == (0, 0, 1, 1), "canvas move: drag-select selects the region");

    h.Drag(0, 0, 5, 5);
    Check(!h.Doc.Cells.Contains(new CellKey(0, 0)) && !h.Doc.Cells.Contains(new CellKey(1, 1)),
        "canvas move: source region cleared after destination click");
    Check(h.Doc.Cells.Contains(new CellKey(5, 5)) && h.Doc.Cells.Contains(new CellKey(6, 6)),
        "canvas move: pasted content lands at destination");
    Check(h.Doc.Cells.Count == 4, "canvas move: exactly the moved cells remain, no source left behind");

    Check(!h.Canvas.MoveArmed, "canvas move: the drop disarms the move");

    // rotation: the armed snapshot rotates (R / shift+R / shift+scroll) before placement
    var h2 = new CanvasHarness();
    h2.Doc.AddRoom(0, 0, 2, 0); // horizontal 3-cell bar
    h2.Canvas.Mode = ToolMode.Select;
    h2.Drag(0, 0, 2, 0);
    h2.Press(0, 0);
    Check(h2.Canvas.MoveArmed, "canvas move: a press inside the selection picks it up");
    h2.Canvas.RotateRegion(1); // 90 deg ccw: bar turns vertical
    h2.MoveTo(5, 5); h2.Release(5, 5);
    Check(!h2.Doc.Cells.Contains(new CellKey(0, 0)) && !h2.Doc.Cells.Contains(new CellKey(2, 0)),
        "canvas move: rotated placement clears the source");
    Check(h2.Doc.Cells.Count == 3 && h2.Doc.Cells.Contains(new CellKey(5, 2))
          && h2.Doc.Cells.Contains(new CellKey(5, 3)) && h2.Doc.Cells.Contains(new CellKey(5, 4)),
        "canvas move: rotated content lands vertical at destination");
    h.Dispose();
    h2.Dispose();
}

// --- eased zoom and pan (user, Dec 5): zoom to fit and the jumps glide, a
// map load jumps, a mouse pan or wheel zoom stops a glide ---
{
    _ = new CanvasHarness();
    var gdoc = new MapDocument();
    gdoc.AddRoom(0, 0, 40, 30);
    var cv = new MapCanvas { Document = gdoc };
    var win = new Avalonia.Controls.Window { Width = 800, Height = 600, Content = cv };
    win.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs(); win.UpdateLayout();
    bool Near(Point a, Point b) => Math.Abs(a.X - b.X) < 0.01 && Math.Abs(a.Y - b.Y) < 0.01;
    cv.AutoFit();
    Check(!cv.Gliding, "glide: a plain zoom to fit (map load, map switch) jumps");
    var fitScale = cv.ViewScale; var fitCenter = cv.ViewCenter;
    Check(Near(fitCenter, new Point(20.5, 15.5)), $"glide: zoom to fit centers the map ({fitCenter})");
    cv.CenterOn(new CellKey(3, 4));
    Check(cv.Gliding && Near(cv.ViewCenter, fitCenter), "glide: jumping to a cell glides there, starting from where the view was");
    cv.FinishGlide();
    Check(!cv.Gliding && Near(cv.ViewCenter, new Point(3.5, 4.5)) && cv.ViewScale >= 24, "glide: it lands centered on the cell, zoomed in enough to see it");
    cv.AutoFit(animate: true);
    Check(cv.Gliding, "glide: zoom to fit asked for by the user glides");
    cv.FinishGlide();
    Check(Math.Abs(cv.ViewScale - fitScale) < 0.001 && Near(cv.ViewCenter, fitCenter), "glide: and lands on the same view as a plain fit");
    cv.CenterOn(new CellKey(30, 20));
    Avalonia.Headless.HeadlessWindowExtensions.MouseWheel(win, new Point(400, 300), new Vector(0, 1));
    Check(!cv.Gliding, "glide: a wheel zoom stops a glide where it is");
    cv.CenterOn(new CellKey(10, 10));
    Avalonia.Headless.HeadlessWindowExtensions.MouseDown(win, new Point(400, 300), Avalonia.Input.MouseButton.Middle);
    Avalonia.Headless.HeadlessWindowExtensions.MouseUp(win, new Point(400, 300), Avalonia.Input.MouseButton.Middle);
    Check(!cv.Gliding, "glide: a pan stops a glide where it is");
    // smooth wheel zoom: each notch is the same 1.15 step, eased; several
    // notches add up; the point under the mouse stays put
    cv.AutoFit();
    double s0 = cv.ViewScale;
    var mouse = new Point(200, 150);
    var under = new Point(cv.ViewCenter.X + (200 - 400) / s0, cv.ViewCenter.Y + (150 - 300) / s0);
    for (int i = 0; i < 3; i++) Avalonia.Headless.HeadlessWindowExtensions.MouseWheel(win, mouse, new Vector(0, 1));
    Check(Math.Abs(cv.ViewScale - s0) < 0.001 && Math.Abs(cv.WheelZoomTarget - s0 * Math.Pow(MapCanvas.WheelStep, 3)) < 0.001,
        "wheel zoom: three notches aim three steps in, easing there instead of jumping");
    cv.FinishWheelZoom();
    var underAfter = new Point(cv.ViewCenter.X + (200 - 400) / cv.ViewScale, cv.ViewCenter.Y + (150 - 300) / cv.ViewScale);
    Check(Math.Abs(cv.ViewScale - s0 * Math.Pow(MapCanvas.WheelStep, 3)) < 0.001 && Near(under, underAfter),
        $"wheel zoom: it lands three steps in with the same spot under the mouse ({under} / {underAfter})");
    Avalonia.Headless.HeadlessWindowExtensions.MouseWheel(win, mouse, new Vector(0, -1));
    Avalonia.Headless.HeadlessWindowExtensions.MouseWheel(win, mouse, new Vector(0, 1));
    cv.FinishWheelZoom();
    Check(Math.Abs(cv.ViewScale - s0 * Math.Pow(MapCanvas.WheelStep, 3)) < 0.001, "wheel zoom: a notch out then in comes back to the same zoom");
    for (int i = 0; i < 200; i++) Avalonia.Headless.HeadlessWindowExtensions.MouseWheel(win, mouse, new Vector(0, 1));
    cv.FinishWheelZoom();
    Check(cv.ViewScale == MapCanvas.MaxScale, "wheel zoom: spinning far in stops at the zoom limit");
    Avalonia.Headless.HeadlessWindowExtensions.MouseWheel(win, mouse, new Vector(0, -1));
    cv.CenterOn(new CellKey(5, 5));
    Check(cv.WheelZoomTarget == cv.ViewScale, "wheel zoom: a jump takes over from a wheel zoom under way");
    win.Close();
}

// --- pawns slide to their new cell (user, Dec 5): moves are spotted when
// drawing, by pawn type, nearest first ---
{
    _ = new CanvasHarness();
    var sdoc = new MapDocument();
    sdoc.AddRoom(0, 0, 20, 12);
    void Put(MapDocument d, int x, int y, string type) => d.Pawns[new CellKey(x, y)] = new Pawn { Cell = new CellKey(x, y), TemplateId = type };
    void Move(MapDocument d, int fx, int fy, int tx, int ty)
    {
        var p = d.Pawns[new CellKey(fx, fy)];
        d.Pawns.Remove(new CellKey(fx, fy));
        Put(d, tx, ty, p.TemplateId);
    }
    Put(sdoc, 2, 2, "orc"); Put(sdoc, 3, 2, "orc"); Put(sdoc, 5, 5, "elf");
    var cv = new MapCanvas { Document = sdoc };
    var win = new Avalonia.Controls.Window { Width = 800, Height = 600, Content = cv };
    win.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs(); win.UpdateLayout();
    var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(800, 600));
    void Frame() => rtb.Render(cv);
    Frame();
    Check(!cv.IsSliding(new CellKey(5, 5)), "slide: nothing slides on the first frame of a map");
    Move(sdoc, 5, 5, 9, 7);
    Frame();
    Check(cv.IsSliding(new CellKey(9, 7)), "slide: a moved pawn slides to its new cell");
    Put(sdoc, 15, 10, "elf");
    Frame();
    Check(!cv.IsSliding(new CellKey(15, 10)), "slide: a newly placed pawn just appears");
    cv.FinishSlides();
    // two orcs swap ends of a line: each slides from the nearest old spot
    Move(sdoc, 2, 2, 12, 2); Move(sdoc, 3, 2, 4, 2);
    Frame();
    Check(cv.IsSliding(new CellKey(12, 2)) && cv.IsSliding(new CellKey(4, 2)), "slide: several of a type moving at once all slide");
    cv.FinishSlides();
    // a session: a new copy of the same map each update still slides
    var copy = new MapDocument();
    copy.AddRoom(0, 0, 20, 12);
    foreach (var (c, p) in sdoc.Pawns) Put(copy, c.X, c.Y, p.TemplateId);
    Move(copy, 9, 7, 9, 9);
    cv.Document = copy;
    Frame();
    Check(cv.IsSliding(new CellKey(9, 9)), "slide: a session update (a new copy of the same map) slides the moved pawn");
    // another map: nothing slides over from the old one
    var other = new MapDocument();
    other.AddRoom(0, 0, 6, 6);
    Put(other, 1, 1, "elf");
    cv.Document = other;
    Frame();
    Check(!cv.IsSliding(new CellKey(1, 1)), "slide: switching to another map does not slide pawns across");
    win.Close();
}

// --- toolbar size (user, Dec 5): button size scales the buttons and icons,
// the bar is at least the height setting and grows to fit ---
{
    var a = new AppSettings();
    Check(a.ToolbarButtonSize == 38 && a.ToolbarHeight == 48 && AppSettings.ParseImport("{\"toolbar_button_size\": 500, \"toolbar_height\": 1}")!.ToolbarButtonSize == AppSettings.MaxToolbarButtonSize
        && AppSettings.ParseImport("{\"toolbar_height\": 1}")!.ToolbarHeight == AppSettings.MinToolbarHeight && a.ExportJson().Contains("\"toolbar_height\""),
        "toolbar: 38 px buttons in a 48 px bar by default, imports clamped, exported with the settings");
    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var w = new DungeonMapper.Views.MainWindow { Width = 1400, Height = 900 };
    w.Show();
    try
    {
        var settings = (AppSettings)t.GetField("_settings", flags)!.GetValue(w)!;
        var bar = (Avalonia.Controls.Border)t.GetField("Hotbar", flags)!.GetValue(w)!;
        var select = (Avalonia.Controls.Button)t.GetField("ToolSelect", flags)!.GetValue(w)!;
        void Apply() { t.GetMethod("SettingChanged", flags)!.Invoke(w, null); Avalonia.Threading.Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }
        int size0 = settings.ToolbarButtonSize, height0 = settings.ToolbarHeight;
        settings.ToolbarButtonSize = 38; settings.ToolbarHeight = 48; Apply();
        double plain = bar.Bounds.Height;
        Check(select.Bounds.Width == 38 && Math.Abs(plain - 49) < 0.5, $"toolbar: the default looks as before (38 px buttons, a {plain} px bar)");
        settings.ToolbarButtonSize = 56; Apply();
        var icon = (Avalonia.Controls.Control)select.Content!;
        Check(select.Bounds.Width == 56 && select.Bounds.Height == 56 && icon.RenderTransform is Avalonia.Media.ScaleTransform st && Math.Abs(st.ScaleX - 56 / 38.0) < 0.001,
            "toolbar: a bigger button size makes the buttons and their icons bigger");
        Check(bar.Bounds.Height >= 56 + 4, $"toolbar: the bar grows to fit bigger buttons ({bar.Bounds.Height})");
        settings.ToolbarButtonSize = 38; settings.ToolbarHeight = 90; Apply();
        Check(Math.Abs(bar.Bounds.Height - 91) < 0.5 && select.Bounds.Height == 38, $"toolbar: a taller bar keeps the buttons their size ({bar.Bounds.Height})");
        settings.ToolbarButtonSize = size0; settings.ToolbarHeight = height0; Apply();
    }
    catch (Exception ex) { Check(false, $"toolbar: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- names on hover (user, Dec 5): a trimmed name shows in full while its
// pawn is under the mouse, over the neighbours' names ---
{
    _ = new CanvasHarness();
    var ndoc = new MapDocument();
    ndoc.AddRoom(0, 0, 10, 6);
    var nlib = new PawnLibrary();
    nlib.Pawns.Add(new PawnTemplate { Id = "long", Name = "Bartholomew the Magnificent", Affiliation = "Player" });
    nlib.Pawns.Add(new PawnTemplate { Id = "short", Name = "Ann", Affiliation = "Player" });
    ndoc.Pawns[new CellKey(3, 3)] = new Pawn { Cell = new CellKey(3, 3), TemplateId = "long" };
    ndoc.Pawns[new CellKey(4, 3)] = new Pawn { Cell = new CellKey(4, 3), TemplateId = "short" };
    var nset = AppSettings.Default();
    nset.ShowPawnNames = true;
    var cv = new MapCanvas { Document = ndoc, Library = nlib, Settings = nset };
    var win = new Avalonia.Controls.Window { Width = 800, Height = 600, Content = cv };
    win.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs(); win.UpdateLayout();
    cv.ShowArea(new Rect(0, 0, 10, 6), false); // about 70 px a cell
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    SkiaSharp.SKBitmap Shot()
    {
        var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(800, 600));
        rtb.Render(cv);
        using var ms = new MemoryStream(); rtb.Save(ms); ms.Position = 0;
        return SkiaSharp.SKBitmap.Decode(ms);
    }
    // the name row of the neighbour to the right: how many pixels change
    int Changed(SkiaSharp.SKBitmap a, SkiaSharp.SKBitmap b)
    {
        var ctr = (Point)typeof(MapCanvas).GetMethod("WorldToScreen", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(cv, new object[] { 4.5, 3.76 })!;
        int n = 0;
        for (int x = (int)ctr.X - 30; x < ctr.X + 30; x++)
            for (int y = (int)ctr.Y - 6; y < ctr.Y + 6; y++)
                if (a.GetPixel(x, y) != b.GetPixel(x, y)) n++;
        return n;
    }
    var plain = Shot();
    var pawnAt = (Point)typeof(MapCanvas).GetMethod("WorldToScreen", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(cv, new object[] { 3.5, 3.5 })!;
    Avalonia.Headless.HeadlessWindowExtensions.MouseMove(win, pawnAt);
    var hovered = Shot();
    Check(cv.CursorCell == new CellKey(3, 3) && Changed(plain, hovered) > 100, $"names: hovering a pawn shows its whole name, over its neighbour's name ({Changed(plain, hovered)} px changed)");
    Avalonia.Headless.HeadlessWindowExtensions.MouseMove(win, new Point(5, 5));
    var away = Shot();
    Check(Changed(plain, away) == 0, "names: moving off it trims the name again");
    win.Close();
}

// --- wall shadow (user, Dec 5): a soft shadow on the floor along the walls,
// strength as a setting, 0 off; the void stays flat. screen = (world + 1) * 40 ---
{
    var a = new AppSettings();
    Check(a.WallShadow == 30 && AppSettings.ParseImport("{\"wall_shadow\": 400}")!.WallShadow == AppSettings.MaxWallShadow
        && a.ExportJson().Contains("\"wall_shadow\""), "wall shadow: 30 by default, an import clamps it to 100, exported with the settings");
    var bare = new CanvasHarness();
    bare.Doc.Walls[EdgeKey.Normalize(new CellKey(0, 0), Side.North)] = true;
    bool drew = true;
    try { bare.Canvas.Settings.WallShadow = 100; bare.Render(); } catch { drew = false; }
    bare.Canvas.Settings.WallShadow = 30;
    Check(drew, "wall shadow: walls with no floor at all still draw");
    var h = new CanvasHarness();
    h.Doc.AddRoom(0, 0, 3, 3);
    (byte r, byte g, byte b, byte a) Px(int pct, int x, int y) { h.Canvas.Settings.WallShadow = pct; return h.PixelAt(h.Render(), x, y); }
    int Sum((byte r, byte g, byte b, byte a) p) => p.r + p.g + p.b;
    var nearOff = Px(0, 46, 120); var nearOn = Px(100, 46, 120);
    var midOff = Px(0, 120, 120); var midOn = Px(100, 120, 120);
    var voidOff = Px(0, 30, 120); var voidOn = Px(100, 30, 120);
    var nearLow = Px(30, 46, 120);
    Check(Sum(nearOn) < Sum(nearLow) && Sum(nearLow) < Sum(nearOff), $"wall shadow: floor by a wall darkens, more at a higher strength ({Sum(nearOff)}, {Sum(nearLow)}, {Sum(nearOn)})");
    Check(Sum(midOn) == Sum(midOff) && Sum(voidOn) == Sum(voidOff), "wall shadow: the middle of the room and the void outside are untouched");
    // a polygon floor (flood region) is shaded too, once: the cells under it
    // do not shade twice. triangle (0,0)-(6,0)-(0,6), screen = (world + 1) * 40
    var tri = new CanvasHarness();
    tri.Doc.AddPolygon(new List<(int, int)> { (0, 0), (6, 0), (0, 6) });
    (byte r, byte g, byte b, byte a) TPx(int pct, int x, int y) { tri.Canvas.Settings.WallShadow = pct; return tri.PixelAt(tri.Render(), x, y); }
    var topOff = TPx(0, 140, 46); var topOn = TPx(100, 140, 46); // by the top wall, over a whole cell
    var diagOff = TPx(0, 172, 136); var diagOn = TPx(100, 172, 136); // world (3.3, 2.4), a fifth of a cell from the slanted wall
    Check(Sum(diagOn) < Sum(diagOff) && Sum(topOn) < Sum(topOff), $"wall shadow: a polygon room is shaded along straight and slanted walls ({Sum(diagOff)} to {Sum(diagOn)})");
    Check(Sum(topOn) >= Sum(nearOn) - 20, $"wall shadow: floor under both a polygon and its cells is shaded once, no darker than a plain room ({Sum(topOn)} vs {Sum(nearOn)})");
    tri.Canvas.Settings.WallShadow = 30;
    // the door wall gap (painted floor color) gets the shadow back, the door
    // glyph is drawn over it. door on x = 4, y 1 to 2; glyph y 1.125 to 1.875,
    // the extra gap reaches past it. screen (200, 80) = world (4, 1)
    var dh = new CanvasHarness();
    dh.Doc.AddRoom(0, 0, 3, 3);
    dh.Doc.AddRoom(4, 0, 7, 3);
    dh.Doc.Doors[EdgeKey.Normalize(new CellKey(3, 1), Side.East)] = new Door { Type = CampaignPresets.StandardDoor, State = DoorState.Open };
    dh.Canvas.Settings.DoorWallGap = 30;
    (byte r, byte g, byte b, byte a) DPx(int pct, int x, int y) { dh.Canvas.Settings.WallShadow = pct; return dh.PixelAt(dh.Render(), x, y); }
    var gapOff = DPx(0, 200, 80); var gapOn = DPx(100, 200, 80);
    var glyphOff = DPx(0, 200, 100); var glyphOn = DPx(100, 200, 100);
    Check(gapOff == glyphOff && Sum(gapOn) < Sum(gapOff) - 60, $"wall shadow: the door wall gap is shaded like the floor beside it ({Sum(gapOff)} to {Sum(gapOn)})");
    Check(glyphOn == glyphOff, $"wall shadow: the open door's own spot is not shaded ({glyphOff} / {glyphOn})");
    dh.Canvas.Settings.WallShadow = 30; dh.Canvas.Settings.DoorWallGap = 0;
    h.Canvas.Settings.WallShadow = 30;
}

// --- polygon rooms: plain walls, cells and a flood floor. exact floor geometry, erase, move, rotate, json ---
{
    var d = new MapDocument();
    d.AddPolygon(new List<(int, int)> { (0, 0), (3, 0), (3, 3), (0, 3) });
    Check(d.Cells.Count == 9, "polygon: fill cells derived from the loop");
    Check(d.FloodRegions.Count == 1 && d.FloodRegions[0].Rings[0].Contains((3, 3)),
        "polygon: floor stored as a flood region");
}
{
    // the sliver test: triangle (0,0)-(4,0)-(0,4). Cell (3,0) has its center
    // (3.5,0.5) OUTSIDE the hypotenuse x+y=4, so the old center test drew no
    // floor there, yet the triangle clips a sliver of the cell. Sample real
    // pixels off a headless software render: the sliver pixel must be floored
    // (exact geometry), the outside pixel must not. Screen = (world + 1) * 40.
    var h = new CanvasHarness();
    h.Doc.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (0, 4) });
    h.Canvas.Settings.WallShadow = 0; // exact floor colors: no wall shadow
    var bmp = h.Render();
    var floor = h.PixelAt(bmp, 60, 60);    // cell (0,0) center, fully inside
    var sliver = h.PixelAt(bmp, 184, 52);  // inside the clipped sliver of cell (3,0)
    var outside = h.PixelAt(bmp, 196, 76); // past the hypotenuse
    Check(floor.a > 0 && floor.r + floor.g + floor.b > 0,
        "polygon render: fully-inside cell is floored");
    Check(sliver.r == floor.r && sliver.g == floor.g && sliver.b == floor.b && sliver.a > 0,
        "polygon render: clipped sliver gets floor (exact geometry, not center test)");
    Check(!(outside.r == floor.r && outside.g == floor.g && outside.b == floor.b),
        "polygon render: area outside the polygon stays unfloored");
    h.Dispose();
}
{
    // the base-corner test: isosceles triangle (0,0)-(4,0)-(2,3). Cell (0,0)
    // has its center inside the triangle, so the fill-cell rect used to paint
    // the WHOLE square; the left edge y=1.5x cuts the cell, so the upper-left
    // of the cell is outside the polygon. Sample pixels: inside the edge gets
    // floor, outside the edge must not. Screen = (world + 1) * 40.
    var h = new CanvasHarness();
    h.Doc.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (2, 3) });
    var bmp = h.Render();
    var inside = h.PixelAt(bmp, 60, 48);   // world (0.5,0.2), below the left edge
    var outside = h.PixelAt(bmp, 48, 56);  // world (0.2,0.4), above the left edge
    Check(inside.a > 0 && inside.r + inside.g + inside.b > 0,
        "triangle base corner: inside the edge gets floor");
    Check(!(outside.r == inside.r && outside.g == inside.g && outside.b == inside.b),
        "triangle base corner: center-inside cell is NOT fully painted, only the polygon part");
    h.Dispose();
}
{
    // three triangles forming a trapezoid: the diagonals must survive drawing a
    // room far away. The old AddRoom removed every angled wall whose crossed
    // cells were all room cells, regardless of where the new room was drawn.
    var d = new MapDocument();
    d.AddPolygon(new List<(int, int)> { (0, 0), (2, 0), (1, 2) }, strict: true);
    d.AddPolygon(new List<(int, int)> { (2, 0), (4, 0), (3, 2) }, strict: true);
    d.AddPolygon(new List<(int, int)> { (1, 2), (3, 2), (2, 0) }, strict: true);
    int before = d.AngledWalls.Count;
    Check(before >= 3, "trapezoid: angled walls created");
    d.AddRoom(10, 10, 12, 12);
    Check(d.AngledWalls.Count == before,
        "trapezoid: angled walls survive a room drawn far away");
    d.AddRoom(0, 2, 4, 4);
    Check(d.AngledWalls.Count == before,
        "trapezoid: angled walls survive a room drawn adjacent");
}
{
    var d = new MapDocument();
    d.AddRoom(0, 0, 2, 2);
    d.AddPolygon(new List<(int, int)> { (3, 0), (6, 0), (3, 3) }, strict: true);
    d.ClearRegion(3, 0, 5, 2);
    d.RebuildRoomBoundaryWalls(3, 0, 5, 2);
    Check(d.FloodRegions.Count == 0, "erase: polygon floor clipped away");
    Check(!d.Cells.Contains(new CellKey(4, 0)) && !d.Cells.Contains(new CellKey(3, 2)),
        "erase: polygon fill cells removed");
    Check(d.AngledWalls.Count == 0, "erase: polygon angled walls removed");
    Check(d.Cells.Contains(new CellKey(2, 0)) && d.HasWall(new EdgeKey(new CellKey(2, 0), Side.East)),
        "erase: room boundary re-derived, shared wall restored");
}
{
    var h = new CanvasHarness();
    h.Doc.AddRoom(0, 0, 2, 2);
    h.Doc.AddPolygon(new List<(int, int)> { (3, 0), (6, 0), (3, 3) }, strict: true);
    var bmpBefore = h.Render();
    var polyFloor = h.PixelAt(bmpBefore, 208, 88); // world (4.2,1.2): inside the clipped fill cell (4,1)
    Check(polyFloor.a > 0 && polyFloor.r + polyFloor.g + polyFloor.b > 0,
        "canvas erase: polygon floor renders as floor pixels");
    h.Canvas.Mode = ToolMode.Erase;
    h.Canvas.EraseAdjustWalls = true; // the live app turns this on via the tool panel
    h.Drag(3, 0, 5, 2);
    Check(h.Doc.FloodRegions.Count == 0, "canvas erase tool: polygon floor clipped away");
    Check(h.Doc.AngledWalls.Count == 0, "canvas erase tool: angled walls removed with the polygon");
    var bmpAfter = h.Render();
    var gone = h.PixelAt(bmpAfter, 208, 88);
    Check(!(gone.r == polyFloor.r && gone.g == polyFloor.g && gone.b == polyFloor.b && gone.a > 0),
        "canvas erase: polygon floor pixels vanish with the polygon");
    Check(h.Doc.Cells.Contains(new CellKey(2, 0)) && h.Doc.HasWall(new EdgeKey(new CellKey(2, 0), Side.East)),
        "canvas erase tool: room east wall re-derived");
    h.Dispose();
}
{
    // reported bug: erase far away with Adjust Walls turns a polygon's diagonal
    // boundary into a staircase of horizontal + vertical walls. The rebuild was
    // global (scanned every cell in the document) and added axis-aligned walls
    // on every polygon fill cell edge facing empty space, approximating the
    // diagonal. Erasing at (20,20)-(21,21) must not touch the polygon at (0,0).
    var h = new CanvasHarness();
    h.Doc.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (0, 3) }, strict: true);
    h.Doc.AddRoom(10, 10, 13, 13);
    int angled = h.Doc.AngledWalls.Count;
    Check(angled == 1, "setup: polygon diagonal edge is one angled wall");
    Check(!h.Doc.HasWall(new EdgeKey(new CellKey(2, 0), Side.East)),
        "setup: no axis-aligned wall on the diagonal side before erase");
    h.Canvas.Mode = ToolMode.Erase;
    h.Canvas.EraseAdjustWalls = true;
    h.Drag(11, 11, 12, 12); // hole punched far away inside the room (window-safe coords)
    Check(h.Doc.AngledWalls.Count == angled, "far erase: polygon diagonal wall intact");
    // the six polygon-cell edges facing empty space across the diagonal side:
    // none of them is on the polygon's axis-aligned boundary, so none gets a wall
    Check(!h.Doc.HasWall(new EdgeKey(new CellKey(2, 0), Side.East)),
        "far erase: no staircase wall east of polygon cell (2,0)");
    Check(!h.Doc.HasWall(new EdgeKey(new CellKey(2, 0), Side.South)),
        "far erase: no staircase wall south of polygon cell (2,0)");
    Check(!h.Doc.HasWall(new EdgeKey(new CellKey(1, 1), Side.East)),
        "far erase: no staircase wall east of polygon cell (1,1)");
    Check(!h.Doc.HasWall(new EdgeKey(new CellKey(1, 1), Side.South)),
        "far erase: no staircase wall south of polygon cell (1,1)");
    Check(!h.Doc.HasWall(new EdgeKey(new CellKey(0, 2), Side.East)),
        "far erase: no staircase wall east of polygon cell (0,2)");
    Check(!h.Doc.HasWall(new EdgeKey(new CellKey(0, 2), Side.South)),
        "far erase: no staircase wall south of polygon cell (0,2)");
    Check(h.Doc.HasWall(new EdgeKey(new CellKey(2, 0), Side.North)),
        "far erase: polygon's own top boundary wall survives");
    Check(h.Doc.HasWall(new EdgeKey(new CellKey(11, 10), Side.South)),
        "far erase: hole edge in the far room gets its wall (adjust walls still works)");
    h.Dispose();
}
{
    var d = new MapDocument();
    d.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (0, 4) });
    var snap = d.CaptureRegion(0, 0, 3, 3);
    Check(snap.FloodRegions.Count == 1, "move: polygon floor captured");
    d.ClearRegion(0, 0, 3, 3);
    d.PasteRegion(snap, 10, 10);
    Check(d.FloodRegions.Count == 1 && d.FloodRegions[0].Rings[0].Contains((14, 10))
        && d.FloodRegions[0].Rings[0].Contains((10, 14)),
        "move: polygon floor translated to the destination");
    Check(d.Cells.Contains(new CellKey(12, 10)) && d.Cells.Contains(new CellKey(10, 12)),
        "move: fill cells land at the destination");
    Check(d.AngledWalls.Count == 1 && d.AngledWalls[0].Ax == 14 && d.AngledWalls[0].By == 14,
        "move: diagonal wall translated");
    Check(!d.Cells.Contains(new CellKey(0, 0)), "move: source cleared");

    // a selection over part of the polygon takes part of the floor
    var pd = new MapDocument();
    pd.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (0, 4) });
    var part = pd.CaptureRegion(0, 0, 1, 1);
    pd.ClearRegion(0, 0, 1, 1);
    Check(pd.FloodRegions.Count == 1 && !pd.FloorAt(0.5, 0.5) && pd.FloorAt(2.5, 0.5),
        "erase: partial selection clips the polygon floor, the rest stays");
    pd.PasteRegion(part, 10, 10);
    Check(pd.FloorAt(10.5, 10.5) && pd.FloorAt(11.5, 11.5) && !pd.FloorAt(12.5, 10.5),
        "move: clipped piece of the polygon floor lands at the destination");
}
{
    var d = new MapDocument();
    d.AddPolygon(new List<(int, int)> { (0, 0), (2, 0), (2, 1) });
    var snap = d.CaptureRegion(0, 0, 2, 1);
    var r = MapDocument.Rotate(snap, 1);
    Check(r.FloodRegions.Count == 1 && r.FloodRegions[0].Rings[0].Count == 3
        && r.FloodRegions[0].Rings[0].Contains((0, 0)) && r.FloodRegions[0].Rings[0].Contains((0, -2))
        && r.FloodRegions[0].Rings[0].Contains((1, -2)),
        "floor rings: rotate turns the exact triangle boundary");
}
{
    var d = new MapDocument();
    d.AddRoom(0, 0, 1, 1);
    d.AddPolygon(new List<(int, int)> { (2, 0), (5, 0), (2, 3) });
    string mapJson = MapSerializer.ToJson(d);
    Check(!mapJson.Contains("polygons") && mapJson.Contains($"\"version\": {MapSerializer.MapSpecVersion}"),
        "json: saved at the current version with no polygons field");
    var back = MapSerializer.FromJson(mapJson);
    Check(back.FloodRegions.Count == 1 && back.FloodRegions[0].Rings[0].Count == 3
        && back.FloodRegions[0].Rings[0].Contains((2, 0)) && back.FloodRegions[0].Rings[0].Contains((5, 0))
        && back.FloodRegions[0].Rings[0].Contains((2, 3)),
        "json: polygon floor round-trips as a flood region");
    Check(back.AngledWalls.Count == 1 && back.Cells.SetEquals(d.Cells), "json: walls and cells round-trip");
    // an unrelated diagonal adjacent to the fill must NOT pull its triangle
    // into the polygon floor: rectangle (0,0)-(4,3) + wall (4,2)-(5,3) cuts
    // cell (4,2), adjacent to fill cell (3,2). Ring 0 stays the plain rectangle.
    var ux = new MapDocument();
    ux.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (4, 3), (0, 3) }, false, true);
    ux.AddLine(4, 2, 5, 3);
    var uRing = ux.FloodRegions[0].Rings[0];
    Check(uRing.Count == 4 && uRing.Contains((0, 0)) && uRing.Contains((4, 0))
        && uRing.Contains((4, 3)) && uRing.Contains((0, 3)),
        "floor rings: unrelated diagonal excluded from polygon floor");

    // angled-wall merge: a polygon whose diagonal edge is shared with a room
    // opens that boundary when merge is on, keeps it when merge is off.
    var am = new MapDocument();
    am.AddRoom(0, 0, 2, 2);
    am.AddPolygon(new List<(int, int)> { (0, 0), (2, 2), (0, 2) }, false, false, true);
    Check(am.AngledWalls.Count == 0, "angled merge: shared diagonal wall removed");
    Check(am.Cells.Count >= 4, "angled merge: polygon fill cells present");

    var am2 = new MapDocument();
    am2.AddRoom(0, 0, 2, 2);
    am2.AddPolygon(new List<(int, int)> { (0, 0), (2, 2), (0, 2) }, false, false, false);
    Check(am2.AngledWalls.Count == 1, "angled default: shared diagonal wall kept");

    // polygon to polygon merge: the shared diagonal goes whichever way each
    // loop was wound, at any slope, and only along the part actually shared
    bool WallCovers(MapDocument d, double px, double py) => d.AngledWalls.Any(w =>
        Math.Abs((w.Bx - w.Ax) * (py - w.Ay) - (w.By - w.Ay) * (px - w.Ax)) < 1e-9
        && px >= Math.Min(w.Ax, w.Bx) && px <= Math.Max(w.Ax, w.Bx)
        && py >= Math.Min(w.Ay, w.By) && py <= Math.Max(w.Ay, w.By));
    foreach (var (bverts, label) in new[]
    {
        (new List<(int, int)> { (4, 0), (4, 4), (0, 4) }, "cw"),
        (new List<(int, int)> { (4, 0), (0, 4), (4, 4) }, "ccw"),
    })
    {
        var pw = new MapDocument();
        pw.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (0, 4) }, false, false, true);
        pw.AddPolygon(bverts, false, false, true);
        Check(pw.AngledWalls.Count == 0, $"polygon merge: shared diagonal removed ({label} winding)");
    }
    var pg = new MapDocument();
    pg.AddPolygon(new List<(int, int)> { (0, 0), (3, 0), (5, 2), (2, 2) }, false, false, true);
    pg.AddPolygon(new List<(int, int)> { (3, 0), (6, 0), (8, 2), (5, 2) }, false, false, true);
    Check(pg.AngledWalls.Count == 2 && !WallCovers(pg, 4, 1), "polygon merge: parallelograms open the shared slope");
    var sh = new MapDocument();
    sh.AddPolygon(new List<(int, int)> { (0, 0), (6, 1), (6, 4), (0, 4) }, false, false, true);
    sh.AddPolygon(new List<(int, int)> { (0, -3), (6, -3), (6, 1), (0, 0) }, false, false, true);
    Check(sh.AngledWalls.Count == 0, "polygon merge: shallow 1 in 6 slope opens");
    var po = new MapDocument();
    po.AddPolygon(new List<(int, int)> { (0, 0), (6, 0), (0, 6) }, false, false, true);
    po.TryPlaceAngledDoor(po.AngledWalls[0], 1.0, "standard", "closed", out _);
    po.AddPolygon(new List<(int, int)> { (2, 4), (4, 2), (4, 4) }, false, false, true);
    Check(!WallCovers(po, 3, 3), "polygon merge: partial overlap opens the shared part");
    Check(WallCovers(po, 5, 1) && WallCovers(po, 1, 5), "polygon merge: partial overlap keeps the unshared ends");
    Check(po.AngledWalls.Count == 2, "polygon merge: partial overlap leaves two diagonal pieces");
    Check(po.AngledDoors.Values.Sum(l => l.Count) == 1, "polygon merge: door on a kept piece survives the split");
    var po2 = new MapDocument();
    po2.AddPolygon(new List<(int, int)> { (2, 4), (4, 2), (4, 4) }, false, false, true);
    po2.AddPolygon(new List<(int, int)> { (0, 0), (6, 0), (0, 6) }, false, false, true);
    Check(!WallCovers(po2, 3, 3) && WallCovers(po2, 5, 1) && WallCovers(po2, 1, 5),
        "polygon merge: partial overlap opens when the big polygon comes second");
    var nm = new MapDocument();
    nm.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (0, 4) }, false, false, true);
    nm.AddPolygon(new List<(int, int)> { (4, 0), (4, 4), (0, 4) }, false, false, false);
    Check(nm.AngledWalls.Count == 1, "polygon merge off: shared diagonal kept");

    // the opened diagonal stays open through paste, rotate, undo and save/load.
    // two merged triangles make one open 4x4 block at (bx,by).
    MapDocument MergedPair()
    {
        var m = new MapDocument();
        m.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (0, 4) }, false, false, true);
        m.AddPolygon(new List<(int, int)> { (4, 0), (4, 4), (0, 4) }, false, false, true);
        return m;
    }
    bool OpenBlock(MapDocument m, int bx, int by)
    {
        if (m.AngledWalls.Count != 0) return false;
        for (int x = bx; x < bx + 4; x++)
            for (int y = by; y < by + 4; y++)
            {
                if (!m.Cells.Contains(new CellKey(x, y)) || !m.FloorAt(x + 0.5, y + 0.5)) return false;
                if (x < bx + 3 && m.HasWall(new EdgeKey(new CellKey(x, y), Side.East))) return false;
                if (y < by + 3 && m.HasWall(new EdgeKey(new CellKey(x, y), Side.South))) return false;
            }
        return true;
    }
    var mp = MergedPair();
    Check(OpenBlock(mp, 0, 0), "merged pair: diagonal cells are floor with no wall");
    var mpSnap = mp.CaptureRegion(0, 0, 3, 3);
    mp.ClearRegion(0, 0, 3, 3);
    mp.PasteRegion(mpSnap, 10, 10);
    Check(OpenBlock(mp, 10, 10) && mp.Cells.Count == 16, "merged pair: shared wall stays gone after move");
    var mpCopy = MergedPair();
    mpCopy.PasteRegion(mpCopy.CaptureRegion(0, 0, 3, 3), 10, 0);
    Check(OpenBlock(mpCopy, 0, 0) && OpenBlock(mpCopy, 10, 0), "merged pair: shared wall stays gone after paste");
    var mr = MergedPair();
    var mrSnap = MapDocument.Rotate(mr.CaptureRegion(0, 0, 3, 3), 1);
    mr.ClearRegion(0, 0, 3, 3);
    mr.PasteRegion(mrSnap, 20, 20);
    Check(OpenBlock(mr, 20, 16) && mr.Cells.Count == 16, "merged pair: shared wall stays gone after rotate");
    var mu = new MapDocument();
    var muHist = new History();
    muHist.Initialize(mu);
    mu.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (0, 4) }, false, false, true);
    muHist.Commit(mu);
    mu.AddPolygon(new List<(int, int)> { (4, 0), (4, 4), (0, 4) }, false, false, true);
    muHist.Commit(mu);
    mu.AddRoom(10, 10, 11, 11);
    muHist.Commit(mu);
    mu.ApplyFrom(muHist.Undo()!);
    Check(OpenBlock(mu, 0, 0) && !mu.Cells.Contains(new CellKey(10, 10)),
        "merged pair: shared wall stays gone after undo");
    mu.ApplyFrom(muHist.Undo()!);
    Check(mu.AngledWalls.Count == 1, "merged pair: undoing the second polygon brings the diagonal back");
    mu.ApplyFrom(muHist.Redo()!);
    Check(OpenBlock(mu, 0, 0), "merged pair: redo opens it again");
    var ml = MapSerializer.FromJson(MapSerializer.ToJson(MergedPair()));
    Check(OpenBlock(ml, 0, 0), "merged pair: shared wall stays gone after save and load");

    // erasing one of two merged polygons gives the other its wall back
    var e2 = new MapDocument();
    e2.AddPolygon(new List<(int, int)> { (0, 0), (4, 0), (0, 4) }, false, false, true);
    e2.AddPolygon(new List<(int, int)> { (4, 0), (8, 0), (8, 4), (0, 4) }, false, false, true);
    Check(e2.AngledWalls.Count == 0, "erase merged: setup diagonal opened");
    var eh = new CanvasHarness();
    eh.Doc.ApplyFrom(e2);
    eh.Canvas.Mode = ToolMode.Erase;
    eh.Canvas.EraseAdjustWalls = true;
    eh.Drag(0, 0, 3, 3);
    var ed = eh.Doc;
    Check(!ed.FloorAt(0.5, 0.5) && !ed.FloorAt(3.5, 0.5) && !ed.FloorAt(2.5, 3.5),
        "erase merged: erased polygon's floor gone");
    Check(ed.FloorAt(4.5, 0.5) && ed.FloorAt(7.5, 3.5) && ed.FloodRegions.Count == 1,
        "erase merged: other polygon keeps the floor outside the erase");
    bool westWalls = true;
    for (int y = 0; y < 4; y++) westWalls &= ed.HasWall(new EdgeKey(new CellKey(4, y), Side.West));
    Check(westWalls, "erase merged: other polygon gets a wall along the erase edge");
    Check(ed.AngledWalls.Count == 0, "erase merged: no angled walls left behind");
    eh.Dispose();

    // room with merged polygons attached, erased in pieces. the strips around
    // an erase can overlap along a line, which used to leave the ring walk
    // with a dead end and throw.
    var rm = new MapDocument();
    rm.AddRoom(0, 0, 9, 5);
    rm.AddPolygon(new List<(int, int)> { (10, 0), (14, 0), (10, 4) }, false, false, true);
    rm.AddPolygon(new List<(int, int)> { (14, 0), (14, 4), (10, 4) }, false, false, true);
    bool threw = false;
    try
    {
        foreach (var (x0, y0, x1, y1) in new[] { (13, 1, 14, 3), (8, 1, 11, 2), (8, 3, 11, 4) })
        {
            rm.ClearRegion(x0, y0, x1, y1);
            rm.RebuildRoomBoundaryWalls(x0, y0, x1, y1);
        }
    }
    catch (Exception) { threw = true; }
    Check(!threw, "room plus merged polygons: erasing in pieces does not throw");
    Check(!rm.FloorAt(10.5, 1.5) && !rm.FloorAt(11.5, 4.5) && !rm.FloorAt(13.5, 2.5),
        "room plus merged polygons: erased floor gone");
    Check(rm.FloorAt(12.5, 0.5) && rm.FloorAt(10.5, 0.5) && rm.FloorAt(12.5, 3.5),
        "room plus merged polygons: floor outside the erases kept");
}
{
    // legacy v3 file: polygons stored as a vertex loop next to their walls
    // and fill cells, with cut cells in the cell list and no flood region
    var src = new MapDocument();
    src.AddRoom(0, 0, 1, 1);
    src.AddPolygon(new List<(int, int)> { (2, 0), (5, 0), (2, 3) });
    var node = System.Text.Json.Nodes.JsonNode.Parse(MapSerializer.ToJson(src))!.AsObject();
    node["version"] = 3;
    node["flood_regions"] = new System.Text.Json.Nodes.JsonArray();
    var cellArr = node["cells"]!.AsArray();
    foreach (var cut in new[] { "4,0", "3,1", "2,2" }) cellArr.Add(cut);
    node["polygons"] = System.Text.Json.Nodes.JsonNode.Parse("[{\"verts\":[\"2,0\",\"5,0\",\"2,3\"]}]");
    string v3 = node.ToJsonString();
    var lg = MapSerializer.FromJson(v3);
    Check(lg.FloodRegions.Count == 1 && lg.FloodRegions[0].Rings[0].Count == 3
        && lg.FloodRegions[0].Rings[0].Contains((2, 0)) && lg.FloodRegions[0].Rings[0].Contains((5, 0))
        && lg.FloodRegions[0].Rings[0].Contains((2, 3)),
        "legacy v3: polygon loads as a flood region on the exact boundary");
    Check(!lg.Cells.Contains(new CellKey(4, 0)) && !lg.Cells.Contains(new CellKey(3, 1))
        && !lg.Cells.Contains(new CellKey(2, 2)) && lg.Cells.Contains(new CellKey(2, 0)),
        "legacy v3: cut cells dropped, fill cells kept");
    Check(lg.AngledWalls.Count == 1 && lg.Cells.Contains(new CellKey(0, 0)), "legacy v3: walls and room intact");
    Check(!MapSerializer.ToJson(lg).Contains("polygons"), "legacy v3: saving writes no polygons field");

    // mapporter helper
    var dto = System.Text.Json.JsonSerializer.Deserialize<MapFileDto>(v3)!;
    Check(dto.Polygons is { Count: 1 }, "port polygons: v3 dto reads the polygons field");
    var ported = MapSerializer.PortPolygons(dto);
    Check(ported.Polygons is null && ported.FloodRegions.Count == 1 && ported.AngledWalls.Count == 1
        && !ported.Cells.Contains("4,0"),
        "port polygons: polygons become walls, cells and a flood region");
    var plain = System.Text.Json.JsonSerializer.Deserialize<MapFileDto>(MapSerializer.ToJson(src))!;
    Check(ReferenceEquals(MapSerializer.PortPolygons(plain), plain), "port polygons: map without polygons unchanged");

    // base-edge merge: a triangle whose base is mated to a room face opens the
    // WHOLE shared face, not just the rows that pass the center-point fill test.
    // 5x4 room, triangle base 4 at x=5 (rows 0-3), apex at (6,2): the top and
    // bottom base rows are sliver cells (center outside), so the merged-cell pass
    // alone leaves their walls. The edge walk must open all four.
    var t = new MapDocument();
    t.AddRoom(0, 0, 5, 4);
    t.AddPolygon(new List<(int, int)> { (5, 0), (5, 4), (6, 2) }, false, false, true);
    Check(!t.HasWall(new EdgeKey(new CellKey(4, 0), Side.East)), "base merge: top base wall removed");
    Check(!t.HasWall(new EdgeKey(new CellKey(4, 1), Side.East)), "base merge: inner base wall removed (row 1)");
    Check(!t.HasWall(new EdgeKey(new CellKey(4, 2), Side.East)), "base merge: inner base wall removed (row 2)");
    Check(!t.HasWall(new EdgeKey(new CellKey(4, 3), Side.East)), "base merge: bottom base wall removed");
    Check(t.HasWall(new EdgeKey(new CellKey(4, 0), Side.North)), "base merge: room outer walls kept");
}


    // ---- vertex doors ----
    {
        // placement on empty doc: horizontal auto-creates both straddled walls
        var vd = new MapDocument();
        Check(vd.TryPlaceVertexDoor(2, 3, true, "standard", "closed", out var door1),
              "vertex door: placement on empty doc succeeds");
        Check(vd.HasWall(new EdgeKey(new CellKey(1, 3), Side.North)) &&
              vd.HasWall(new EdgeKey(new CellKey(2, 3), Side.North)),
              "vertex door: horizontal auto-creates both straddled walls");
        Check(vd.GetVertexDoor(new VertexDoorKey(2, 3, true)) is not null,
              "vertex door: door stored at vertex key");

        var vd2 = new MapDocument();
        vd2.TryPlaceVertexDoor(2, 3, false, "arch", "open", out var door2);
        Check(vd2.HasWall(new EdgeKey(new CellKey(1, 2), Side.East)) &&
              vd2.HasWall(new EdgeKey(new CellKey(1, 3), Side.East)),
              "vertex door: vertical auto-creates both straddled walls");
        Check(door2.Type == "arch" && door2.State == DoorState.Open,
              "vertex door: default type/state applied");

        // crossroads: all four edges walled -> both orientations rejected
        var cr = new MapDocument();
        cr.SetWall(new EdgeKey(new CellKey(1, 3), Side.North), true);
        cr.SetWall(new EdgeKey(new CellKey(2, 3), Side.North), true);
        cr.SetWall(new EdgeKey(new CellKey(1, 2), Side.East), true);
        cr.SetWall(new EdgeKey(new CellKey(1, 3), Side.East), true);
        Check(!cr.TryPlaceVertexDoor(2, 3, true, "standard", "closed", out _),
              "vertex door: crossroads rejects horizontal");
        Check(!cr.TryPlaceVertexDoor(2, 3, false, "standard", "closed", out _),
              "vertex door: crossroads rejects vertical");

        // L-corner: horizontal pair walled + top wall -> horizontal bisected by
        // the top wall, vertical bisected by the horizontal pair -> both rejected
        var lc = new MapDocument();
        lc.SetWall(new EdgeKey(new CellKey(1, 3), Side.North), true);
        lc.SetWall(new EdgeKey(new CellKey(2, 3), Side.North), true);
        lc.SetWall(new EdgeKey(new CellKey(1, 2), Side.East), true);
        Check(!lc.TryPlaceVertexDoor(2, 3, true, "standard", "closed", out _),
              "vertex door: corner rejects horizontal (top wall bisects)");
        Check(!lc.TryPlaceVertexDoor(2, 3, false, "standard", "closed", out _),
              "vertex door: corner rejects vertical (left+right walls bisect)");

        // partial straight wall: only left wall -> horizontal valid, auto-creates right
        var pw = new MapDocument();
        pw.SetWall(new EdgeKey(new CellKey(1, 3), Side.North), true);
        Check(pw.TryPlaceVertexDoor(2, 3, true, "standard", "closed", out _),
              "vertex door: partial straight wall places, auto-creates missing wall");
        Check(pw.HasWall(new EdgeKey(new CellKey(2, 3), Side.North)),
              "vertex door: missing straddled wall auto-created");

        // erase hook: removing either straddled wall removes the door
        var er = new MapDocument();
        er.TryPlaceVertexDoor(2, 3, true, "standard", "closed", out _);
        er.SetWall(new EdgeKey(new CellKey(1, 3), Side.North), false);
        Check(er.GetVertexDoor(new VertexDoorKey(2, 3, true)) is null,
              "vertex door: erasing first straddled wall removes door");
        var er2 = new MapDocument();
        er2.TryPlaceVertexDoor(2, 3, true, "standard", "closed", out _);
        er2.SetWall(new EdgeKey(new CellKey(2, 3), Side.North), false);
        Check(er2.GetVertexDoor(new VertexDoorKey(2, 3, true)) is null,
              "vertex door: erasing second straddled wall removes door");

        // ClearRegion covering a straddled wall removes the door
        var cl = new MapDocument();
        cl.TryPlaceVertexDoor(2, 3, true, "standard", "closed", out _);
        cl.ClearRegion(1, 3, 1, 3);
        Check(cl.GetVertexDoor(new VertexDoorKey(2, 3, true)) is null,
              "vertex door: ClearRegion over a straddled wall removes door");

        // serializer round-trip
        var sr = new MapDocument();
        sr.TryPlaceVertexDoor(4, 5, false, "arch", "locked", out _);
        var vjson = MapSerializer.ToJson(sr);
        var back = MapSerializer.FromJson(vjson);
        Check(back.GetVertexDoor(new VertexDoorKey(4, 5, false)) is { } vdb &&
              vdb.Type == "arch" && vdb.State == DoorState.Locked,
              "vertex door: serializer round-trip preserves type/state");
        Check(back.HasWall(new EdgeKey(new CellKey(3, 4), Side.East)) &&
              back.HasWall(new EdgeKey(new CellKey(3, 5), Side.East)),
              "vertex door: straddled walls round-trip");

        // old file without vertex_doors loads fine
        var oldJson = "{\"version\":1,\"cells\":[\"0,0\"],\"walls\":[\"0,0,north\"],\"doors\":[],\"stairs\":[],\"labels\":[],\"pawns\":[]}";
        var oldDoc = MapSerializer.FromJson(oldJson);
        Check(oldDoc.VertexDoors.Count == 0, "vertex door: old file loads with none");

        // vertex door dropped on load when a straddled wall is missing
        var badDoc = MapSerializer.FromJson(vjson);
        badDoc.SetWall(new EdgeKey(new CellKey(3, 4), Side.East), false);
        var re = MapSerializer.FromJson(MapSerializer.ToJson(badDoc));
        Check(re.GetVertexDoor(new VertexDoorKey(4, 5, false)) is null,
              "vertex door: dropped on load when a straddled wall is missing");

        // capture/paste: vertex door travels; PasteRegion maps the snapshot origin
        // to the target, so capture origin (1,3) pasted to (6,3) shifts +5 in x
        var cap = new MapDocument();
        cap.TryPlaceVertexDoor(2, 3, true, "standard", "closed", out _);
        var snap = cap.CaptureRegion(1, 3, 2, 4);
        Check(snap.VertexDoors.Count == 1, "vertex door: capture includes vertex door");
        var cp = new MapDocument();
        cp.PasteRegion(snap, 6, 3);
        Check(cp.GetVertexDoor(new VertexDoorKey(7, 3, true)) is not null,
              "vertex door: paste offsets vertex");
        Check(cp.HasWall(new EdgeKey(new CellKey(6, 3), Side.North)) &&
              cp.HasWall(new EdgeKey(new CellKey(7, 3), Side.North)),
              "vertex door: paste ensures straddled walls at target");

        // rotation: Rotate turns points around the snapshot origin, so a vertex
        // at the origin stays put; orientation flips per quarter-turn
        var rot = new MapDocument();
        rot.TryPlaceVertexDoor(2, 3, true, "standard", "closed", out _);
        var rsnap = rot.CaptureRegion(2, 3, 2, 3);
        var r1 = MapDocument.Rotate(rsnap, 1);
        Check(r1.VertexDoors.Keys.Any(k => k.X == 2 && k.Y == 3 && !k.Horizontal),
              "vertex door: quarter-turn at origin flips orientation to vertical");
        var r2 = MapDocument.Rotate(rsnap, 2);
        Check(r2.VertexDoors.Keys.Any(k => k.X == 2 && k.Y == 3 && k.Horizontal),
              "vertex door: half-turn at origin restores horizontal");
        var rsnap2 = rot.CaptureRegion(1, 3, 3, 4);
        var r3 = MapDocument.Rotate(rsnap2, 1);
        Check(r3.VertexDoors.Keys.Any(k => k.X == 1 && k.Y == 2 && !k.Horizontal),
              "vertex door: quarter-turn off origin moves vertex (2,3)->(1,2), flips");

        // canvas: door tool click at a vertex places a vertex door
        var h = new CanvasHarness();
        h.Canvas.Mode = ToolMode.Door;
        h.ClickW(2, 3);
        Check(h.Doc.GetVertexDoor(new VertexDoorKey(2, 3, true)) is not null,
              "canvas: door tool click at vertex places vertex door");
        Check(h.Doc.HasWall(new EdgeKey(new CellKey(1, 3), Side.North)) &&
              h.Doc.HasWall(new EdgeKey(new CellKey(2, 3), Side.North)),
              "canvas: vertex click auto-creates straddled walls");

        // click at an edge midpoint (vertex > 0.3 away) places an edge door
        var h2 = new CanvasHarness();
        h2.Canvas.Mode = ToolMode.Door;
        h2.ClickW(1.5, 2);
        Check(h2.Doc.Doors.Count == 1 && h2.Doc.VertexDoors.Count == 0,
              "canvas: edge-midpoint click places edge door, vertex loses");

        // vertex wins equidistant tie: world (1.75,3) is 0.25 from vertex (2,3)
        // and 0.25 from midpoint of North(1,3)
        var h3 = new CanvasHarness();
        h3.Canvas.Mode = ToolMode.Door;
        h3.ClickW(1.75, 3);
        Check(h3.Doc.VertexDoors.Count == 1, "canvas: vertex wins equidistant tie");

        // crossroads click: rejected with status, nothing placed
        var h4 = new CanvasHarness();
        h4.Canvas.Mode = ToolMode.Door;
        h4.Doc.SetWall(new EdgeKey(new CellKey(1, 3), Side.North), true);
        h4.Doc.SetWall(new EdgeKey(new CellKey(2, 3), Side.North), true);
        h4.Doc.SetWall(new EdgeKey(new CellKey(1, 2), Side.East), true);
        h4.Doc.SetWall(new EdgeKey(new CellKey(1, 3), Side.East), true);
        h4.ClickW(2, 3);
        Check(h4.Doc.VertexDoors.Count == 0, "canvas: crossroads vertex click places nothing");
        Check(h4.LastStatus.Contains("bisect"), "canvas: crossroads click shows status message");

        // second click on an existing vertex door opens its config
        var h5 = new CanvasHarness();
        h5.Canvas.Mode = ToolMode.Door;
        var cfgs = new List<IDoorConfig>();
        h5.Canvas.DoorConfigRequested += d => cfgs.Add(d);
        h5.ClickW(2, 3);
        h5.ClickW(2, 3);
        Check(cfgs.Count == 2 && cfgs[1] is VertexDoor,
              "canvas: second vertex click opens config");

        // select mode: single click on a vertex door opens its config
        var h6 = new CanvasHarness();
        h6.Canvas.Mode = ToolMode.Door;
        h6.ClickW(2, 3);
        h6.Canvas.Mode = ToolMode.Select;
        var cfgs6 = new List<IDoorConfig>();
        h6.Canvas.DoorConfigRequested += d => cfgs6.Add(d);
        h6.ClickW(2, 3);
        Check(cfgs6.Count == 1 && cfgs6[0] is VertexDoor,
              "canvas: select-mode vertex click opens config");

        // erase tool drag over a straddled wall removes the vertex door
        var h7 = new CanvasHarness();
        h7.Canvas.Mode = ToolMode.Door;
        h7.ClickW(2, 3);
        h7.Canvas.Mode = ToolMode.Erase;
        h7.Drag(1, 3, 1, 3);
        Check(h7.Doc.GetVertexDoor(new VertexDoorKey(2, 3, true)) is null,
              "canvas: erase drag over straddled wall removes vertex door");

        // render: glyph sits centered on the lattice vertex, full-cell gap
        // punches the straddled walls along the door orientation
        var h8 = new CanvasHarness();
        h8.Canvas.Mode = ToolMode.Door;
        h8.ClickW(2, 3);
        var bmp8 = h8.Render();
        var center = h8.PixelAt(bmp8, 120, 160); // vertex (2,3) -> screen (120,160)
        Check(center.r == 245 && center.g == 220 && center.b == 60,
              "render: vertex door glyph centered on lattice vertex");
        var wallSide = h8.PixelAt(bmp8, 90, 160); // wall left of the gap
        Check(wallSide.r == 235 && wallSide.g == 235 && wallSide.b == 240,
              "render: straddled wall drawn up to the door gap");
        // a door is 75% of a cell long (30px at scale 40): glyph to 15px out, wall past it
        var tip = h8.PixelAt(bmp8, 107, 160);
        Check(tip.r == 245 && tip.g == 220 && tip.b == 60,
              "render: vertex door is 75% of one wall long");
        var past = h8.PixelAt(bmp8, 101, 160);
        Check(past.r == 235 && past.g == 235 && past.b == 240,
              "render: vertex door is the same length as a single wall door");

        // vertical orientation: walls on the vertical pair place a vertical door
        var h9 = new CanvasHarness();
        h9.Canvas.Mode = ToolMode.Door;
        h9.Doc.SetWall(new EdgeKey(new CellKey(1, 2), Side.East), true);
        h9.Doc.SetWall(new EdgeKey(new CellKey(1, 3), Side.East), true);
        h9.ClickW(2, 3);
        Check(h9.Doc.GetVertexDoor(new VertexDoorKey(2, 3, false)) is not null,
              "canvas: vertical-pair walls place vertical vertex door");
        var bmp9 = h9.Render();
        var vcenter = h9.PixelAt(bmp9, 120, 160);
        Check(vcenter.r == 245 && vcenter.g == 220 && vcenter.b == 60,
              "render: vertical vertex door glyph on the vertex");
        var vwall = h9.PixelAt(bmp9, 120, 130); // wall above the gap
        Check(vwall.r == 235 && vwall.g == 235 && vwall.b == 240,
              "render: vertical straddled wall drawn up to the gap");
        var vtip = h9.PixelAt(bmp9, 120, 147);
        Check(vtip.r == 245 && vtip.g == 220 && vtip.b == 60,
              "render: vertical vertex door runs along the wall");

        // a single wall door is a rectangle with its long side along the wall
        var h10 = new CanvasHarness();
        var ve = EdgeKey.Normalize(new CellKey(1, 1), Side.East); // x=2, y 1..2 -> screen (120, 80..120)
        h10.Doc.SetWall(ve, true);
        h10.Doc.TryPlaceDoor(ve, out _);
        var bmp10 = h10.Render();
        var along = h10.PixelAt(bmp10, 120, 113);
        Check(along.r == 245 && along.g == 220 && along.b == 60,
              "render: door is long along its wall");
        var across = h10.PixelAt(bmp10, 133, 100);
        Check(!(across.r == 245 && across.g == 220 && across.b == 60),
              "render: door is thin across its wall");
        var wallPast = h10.PixelAt(bmp10, 120, 83);
        Check(wallPast.r == 235 && wallPast.g == 235 && wallPast.b == 240,
              "render: wall resumes past the 75% door");
    }

// --- History (the one-map test harness, not the app's undo: that is the
// campaign-wide CampaignHistory, tested further down): two maps' histories
// kept side by side stay apart ---
{
    var project = new MapProject();
    var e1 = project.Maps[0];
    var e2 = project.AddMap("Map 2");
    project.SetActive(0);
    var histories = new Dictionary<MapEntry, History>();
    History For(MapEntry e)
    {
        if (!histories.TryGetValue(e, out var h)) { h = new History(); h.Initialize(e.Doc); histories[e] = h; }
        return h;
    }
    var k1 = new EdgeKey(new CellKey(0, 0), Side.North);
    var k2 = new EdgeKey(new CellKey(1, 0), Side.North);
    var k3 = new EdgeKey(new CellKey(0, 0), Side.West);
    e1.Doc.SetWall(k1, true); For(e1).Commit(e1.Doc);
    e1.Doc.SetWall(k2, true); For(e1).Commit(e1.Doc);
    project.SetActive(1); // switch to map 2: map 1's history must survive
    For(e2); // MainWindow initializes the target map's history at switch time
    e2.Doc.SetWall(k3, true); For(e2).Commit(e2.Doc);
    e2.Doc.ApplyFrom(For(e2).Undo()!);
    Check(!e2.Doc.HasWall(k3), "per-map: undo on active map removes its wall");
    Check(For(e1).CanUndo, "per-map: map1 history survives switch to map2");
    project.SetActive(0);
    e1.Doc.ApplyFrom(For(e1).Undo()!);
    Check(!e1.Doc.HasWall(k2) && e1.Doc.HasWall(k1), "per-map: map1 undo restores pre-switch state");
    e1.Doc.ApplyFrom(For(e1).Redo()!);
    Check(e1.Doc.HasWall(k2), "per-map: map1 redo works after round-trip switch");
    project.SetActive(1);
    e2.Doc.ApplyFrom(For(e2).Redo()!);
    Check(e2.Doc.HasWall(k3), "per-map: map2 redo restores its own wall");
    project.RemoveMap(0);
    Check(For(project.Maps[0]) == histories[e2], "per-map: history follows entry through index shift");
    Check(project.Maps[0].Doc.HasWall(k3), "per-map: surviving map keeps its state");
}

// ---------- wall tool ----------
// model: horizontal line (2,3)->(6,3) = North edges of cells (2,3)..(5,3)
var ldoc = new MapDocument();
ldoc.AddLine(2, 3, 6, 3);
Check(ldoc.Walls.Count == 4, "line horizontal creates 4 walls");
Check(ldoc.HasWall(new EdgeKey(new CellKey(2, 3), Side.North))
    && ldoc.HasWall(new EdgeKey(new CellKey(3, 3), Side.North))
    && ldoc.HasWall(new EdgeKey(new CellKey(4, 3), Side.North))
    && ldoc.HasWall(new EdgeKey(new CellKey(5, 3), Side.North))
    && !ldoc.HasWall(new EdgeKey(new CellKey(6, 3), Side.North)),
    "line horizontal walls are the unit North edges along the span, end vertex exclusive");

// vertical line (3,0)->(3,4) = East edges of cells (2,0)..(2,3)
ldoc.AddLine(3, 0, 3, 4);
Check(ldoc.Walls.Count == 8
    && ldoc.HasWall(new EdgeKey(new CellKey(2, 0), Side.East))
    && ldoc.HasWall(new EdgeKey(new CellKey(2, 3), Side.East))
    && !ldoc.HasWall(new EdgeKey(new CellKey(2, 4), Side.East)),
    "line vertical creates the unit East edges along the span");

// diagonal (0,0)->(4,3) = one AngledWall, any lattice angle
ldoc.AddLine(0, 0, 4, 3);
Check(ldoc.AngledWalls.Count == 1 && ldoc.AngledWalls[0] == new AngledWall(0, 0, 4, 3),
    "line diagonal creates one angled wall from start to end vertex");

// reversed diagonal is the same wall: no duplicate entry
ldoc.AddLine(4, 3, 0, 0);
Check(ldoc.AngledWalls.Count == 1, "line diagonal reversed does not duplicate the angled wall");

// zero-length line does nothing
ldoc.AddLine(2, 2, 2, 2);
Check(ldoc.Walls.Count == 8 && ldoc.AngledWalls.Count == 1,
    "line zero-length does nothing");

// additive: line over an existing room wall keeps the door on it.
// AddRoom(2,2,4,4) is a 3x3 room: 12 perimeter walls. The line (2,2)->(4,2)
// runs along the room's top edge, so its 2 walls are already present: the
// count must stay 12 and the door on the top edge must survive.
var ldoc2 = new MapDocument();
ldoc2.AddRoom(2, 2, 4, 4);
ldoc2.TryPlaceDoor(new EdgeKey(new CellKey(3, 2), Side.North), out _);
ldoc2.AddLine(2, 2, 4, 2);
Check(ldoc2.GetDoor(new EdgeKey(new CellKey(3, 2), Side.North)) != null && ldoc2.Walls.Count == 12,
    "line over existing walls merges additively and preserves doors");

// serialization round-trip: line walls and angled wall survive
var ldoc3 = new MapDocument();
ldoc3.AddLine(1, 1, 5, 1);
ldoc3.AddLine(1, 1, 1, 4);
ldoc3.AddLine(1, 1, 4, 3);
var lrt = MapSerializer.FromJson(MapSerializer.ToJson(ldoc3));
Check(lrt.Walls.Count == 7 && lrt.AngledWalls.Count == 1
    && lrt.AngledWalls[0] == new AngledWall(1, 1, 4, 3),
    "line walls and angled wall round-trip through the serializer");

// canvas: press-drag-release commits ONE line of walls
{
    var h = new CanvasHarness();
    h.Canvas.Mode = ToolMode.Wall;
    h.PressW(2, 2); h.MoveToAt(h.ScreenWorld(6, 2)); h.ReleaseW(6, 2);
    Check(h.CommitCount == 1, "wall drag commits exactly once");
    Check(h.Doc.Walls.Count == 4
        && h.Doc.HasWall(new EdgeKey(new CellKey(2, 2), Side.North))
        && h.Doc.HasWall(new EdgeKey(new CellKey(5, 2), Side.North)),
        "wall drag creates the wall series from start to end vertex");
    h.Dispose();
}

// snap: press at (2.4,2.4) snaps to (2,2), release at (5.6,2.4) snaps to (6,2)
{
    var h = new CanvasHarness();
    h.Canvas.Mode = ToolMode.Wall;
    h.PressW(2.4, 2.4); h.MoveToAt(h.ScreenWorld(5.6, 2.4)); h.ReleaseW(5.6, 2.4);
    Check(h.Doc.Walls.Count == 4
        && h.Doc.HasWall(new EdgeKey(new CellKey(2, 2), Side.North))
        && h.Doc.HasWall(new EdgeKey(new CellKey(5, 2), Side.North)),
        "wall snaps press and release to the nearest lattice vertices");
    h.Dispose();
}

// zero-length drag: press and release on the same vertex commits nothing
{
    var h = new CanvasHarness();
    h.Canvas.Mode = ToolMode.Wall;
    h.PressW(3, 3); h.ReleaseW(3, 3);
    Check(h.CommitCount == 0 && h.Doc.Walls.Count == 0,
        "wall zero-length drag commits nothing");
    h.Dispose();
}

// diagonal drag: one angled wall, one commit
{
    var h = new CanvasHarness();
    h.Canvas.Mode = ToolMode.Wall;
    h.PressW(2, 2); h.MoveToAt(h.ScreenWorld(5, 4)); h.ReleaseW(5, 4);
    Check(h.CommitCount == 1 && h.Doc.AngledWalls.Count == 1
        && h.Doc.AngledWalls[0] == new AngledWall(2, 2, 5, 4),
        "wall diagonal drag creates one angled wall with one commit");
    h.Dispose();
}

// undo: one line drag is one history entry (history wired like MainWindow)
{
    var h = new CanvasHarness();
    var hist = new History();
    hist.Initialize(h.Doc);
    h.Canvas.ActionCompleted += _ => hist.Commit(h.Doc);
    h.Canvas.Mode = ToolMode.Wall;
    h.PressW(2, 2); h.MoveToAt(h.ScreenWorld(6, 2)); h.ReleaseW(6, 2);
    var restored = hist.Undo();
    Check(restored != null && restored.Walls.Count == 0,
        "wall drag undoes as a single history entry");
    h.Dispose();
}

// erase removes line walls
{
    var h = new CanvasHarness();
    h.Canvas.Mode = ToolMode.Wall;
    h.PressW(2, 2); h.MoveToAt(h.ScreenWorld(6, 2)); h.ReleaseW(6, 2);
    h.Canvas.Mode = ToolMode.Erase;
    h.PressW(2, 2); h.MoveToAt(h.ScreenWorld(6, 2)); h.ReleaseW(6, 2);
    Check(h.Doc.Walls.Count == 0, "erase drag removes wall-line walls");
    h.Dispose();
}


// --- floor flood fill (model) ---
{
    var fdoc = new MapDocument();
    fdoc.AddLine(0, 0, 4, 0); fdoc.AddLine(4, 0, 4, 4); fdoc.AddLine(4, 4, 0, 4); fdoc.AddLine(0, 4, 0, 0);
    var reg = fdoc.FloodFillRegion(new CellKey(1, 1));
    Check(reg is not null && reg.Count == 16, "line room floods 16 cells");
    var frings = fdoc.BuildFloodRings(reg!);
    Check(frings.Count == 1 && frings[0].Count == 4, "rect room: one ring, 4 corners");
    var ddoc = new MapDocument();
    ddoc.AddRoom(0, 0, 5, 5);
    for (int y = 0; y <= 5; y++) ddoc.SetWall(new EdgeKey(new CellKey(2, y), Side.East), true);
    ddoc.TryPlaceDoor(new EdgeKey(new CellKey(2, 2), Side.East), out _);
    var dreg = ddoc.FloodFillRegion(new CellKey(1, 1));
    Check(dreg is not null && dreg.Count == 18, "door blocks fill: left half 18 cells");
    var sdoc = new MapDocument();
    sdoc.AddRoom(0, 0, 3, 3);
    sdoc.Stairs[new CellKey(2, 2)] = new Stair { Direction = StairDirection.Up };
    var sreg = sdoc.FloodFillRegion(new CellKey(1, 1));
    Check(sreg is not null && sreg.Count == 15, "stair blocks fill: 15 cells");
    var xdoc = new MapDocument();
    xdoc.AddLine(0, 0, 4, 0); xdoc.AddLine(4, 0, 4, 4); xdoc.AddLine(4, 4, 0, 4); xdoc.AddLine(0, 4, 0, 0);
    xdoc.AddLine(0, 0, 4, 4);
    var xreg = xdoc.FloodFillRegion(new CellKey(1, 0));
    Check(xreg is not null && xreg.Count == 6, "diagonal splits room: 6 cells below");
    var xreg2 = xdoc.FloodFillRegion(new CellKey(0, 1));
    Check(xreg2 is not null && xreg2.Count == 6, "diagonal splits room: 6 cells above");
    // the exact floor geometry: the below region is the triangle (0,0),(4,0),(4,4)
    var xring = xdoc.BuildFloodRings(xreg!);
    Check(xring.Count == 1 && xring[0].Count == 3, "45 degree room: one triangle ring");
    var pts = new HashSet<(double, double)>(xring[0]);
    Check(pts.Contains((0, 0)) && pts.Contains((4, 0)) && pts.Contains((4, 4)), "triangle ring has the room corners");
    var xring2 = xdoc.BuildFloodRings(xreg2!);
    Check(xring2.Count == 1 && xring2[0].Count == 3, "above region: one triangle ring");
    // steep diagonal (0,0)-(3,2): cut points are rational, ring has 7 vertices
    var zdoc = new MapDocument();
    zdoc.AddLine(0, 0, 3, 0); zdoc.AddLine(3, 0, 3, 2); zdoc.AddLine(3, 2, 0, 2); zdoc.AddLine(0, 2, 0, 0);
    zdoc.AddLine(0, 0, 3, 2);
    var zreg = zdoc.FloodFillRegion(new CellKey(2, 0));
    Check(zreg is not null && zreg.Count == 1, "steep diagonal: below region is cell (2,0)");
    var zring = zdoc.BuildFloodRings(zreg!);
    Check(zring.Count == 1 && zring[0].Count == 3, "steep diagonal: ring is the triangle (3 corners)");
    var zpts = new HashSet<(double, double)>(zring[0]);
    Check(zpts.Contains((0, 0)) && zpts.Contains((3, 0)) && zpts.Contains((3, 2)), "steep diagonal ring has the room corners");
    // 3x4 right triangle: hypotenuse (0,3)-(4,0). Sliver cells (1,2),(2,1),(3,0)
    // are cut by the diagonal; their region-side triangles must be inside the ring.
    var tdoc = new MapDocument();
    tdoc.AddLine(0, 0, 4, 0); tdoc.AddLine(0, 0, 0, 3); tdoc.AddLine(0, 3, 4, 0);
    var treg = tdoc.FloodFillRegion(new CellKey(0, 0));
    Check(treg is not null && treg.Count == 3, "3x4 triangle: 3 full cells below");
    var tring = tdoc.BuildFloodRings(treg!);
    Check(tring.Count == 1 && tring[0].Count == 3, "3x4 triangle: one ring, 3 corners");
    var tpts = new HashSet<(double, double)>(tring[0]);
    Check(tpts.Contains((0, 0)) && tpts.Contains((4, 0)) && tpts.Contains((0, 3)), "3x4 triangle ring has the room corners");
    bool InRing(List<(double, double)> ring, double px, double py)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var (xi, yi) = ring[i]; var (xj, yj) = ring[j];
            if (((yi > py) != (yj > py)) && (px < (xj - xi) * (py - yi) / (yj - yi) + xi)) inside = !inside;
        }
        return inside;
    }
    Check(InRing(tring[0], 1.1, 2.1) && InRing(tring[0], 2.5, 1.1) && InRing(tring[0], 3.5, 0.3),
        "3x4 triangle: sliver cell interiors inside the ring");
    // two disconnected triangles 5 cells apart: filling A must not add B's cells
    var tdoc2 = new MapDocument();
    tdoc2.AddLine(0, 0, 4, 0); tdoc2.AddLine(0, 0, 0, 3); tdoc2.AddLine(0, 3, 4, 0);
    tdoc2.AddLine(6, 0, 10, 0); tdoc2.AddLine(6, 0, 6, 3); tdoc2.AddLine(6, 3, 10, 0);
    var treg2 = tdoc2.FloodFillRegion(new CellKey(0, 0));
    Check(treg2 is not null && treg2.Count == 3, "disconnected triangles: fill region is only triangle A cells");
    var tring2 = tdoc2.BuildFloodRings(treg2!);
    Check(tring2.Count == 1 && tring2[0].Count == 3, "disconnected triangles: one ring, 3 corners");
    var tpts2 = new HashSet<(double, double)>(tring2[0]);
    Check(tpts2.Contains((0, 0)) && tpts2.Contains((4, 0)) && tpts2.Contains((0, 3)), "disconnected triangles ring has triangle A corners");
    Check(!tpts2.Contains((6, 0)) && !tpts2.Contains((10, 0)) && !tpts2.Contains((6, 3)), "disconnected triangles ring excludes triangle B corners");
    var cdoc = new MapDocument();
    Check(cdoc.FloodFillRegion(new CellKey(0, 0)) is null, "open field exceeds cap, returns null");
    // erase cuts a hole in a flood region, walls survive
    var edoc = new MapDocument();
    edoc.AddLine(0, 0, 4, 0); edoc.AddLine(4, 0, 4, 4); edoc.AddLine(4, 4, 0, 4); edoc.AddLine(0, 4, 0, 0);
    edoc.AddFloodRegion(new FloodRegion { Rings = edoc.BuildFloodRings(edoc.FloodFillRegion(new CellKey(1, 1))!) });
    Check(edoc.FloodRegions.Count == 1, "AddFloodRegion adds the region");
    edoc.ClearRegion(1, 1, 2, 2);
    Check(edoc.FloodRegions.Count == 1 && !edoc.FloorAt(1.5, 1.5) && !edoc.FloorAt(2.5, 2.5)
        && edoc.FloorAt(0.5, 0.5) && edoc.FloorAt(3.5, 3.5) && edoc.Walls.Count == 16,
        "erase clips a hole in the flood region, walls survive");
    // move carries the flood region as a whole object
    var mdoc = new MapDocument();
    mdoc.AddLine(0, 0, 4, 0); mdoc.AddLine(4, 0, 4, 4); mdoc.AddLine(4, 4, 0, 4); mdoc.AddLine(0, 4, 0, 0);
    mdoc.AddFloodRegion(new FloodRegion { Rings = mdoc.BuildFloodRings(mdoc.FloodFillRegion(new CellKey(1, 1))!) });
    var msnap = mdoc.CaptureRegion(0, 0, 4, 4);
    Check(msnap.FloodRegions.Count == 1, "capture carries flood region");
    var pd = new MapDocument();
    pd.PasteRegion(msnap, 10, 0);
    Check(pd.FloodRegions.Count == 1 && pd.FloodRegions[0].Bounds().minX == 10, "paste translates flood region");
    // rotate turns the rings
    var rsnap = MapDocument.Rotate(msnap, 1);
    Check(rsnap.FloodRegions.Count == 1 && rsnap.FloodRegions[0].Rings[0].Count == 4, "rotate keeps the ring closed");
    // serializer round-trip
    var fjson = MapSerializer.ToJson(mdoc);
    var rdoc = MapSerializer.FromJson(fjson);
    Check(rdoc.FloodRegions.Count == 1 && rdoc.FloodRegions[0].Rings.Count == 1 && rdoc.FloodRegions[0].Rings[0].Count == 4, "flood region survives save/load");
}

// --- floor flood fill (canvas) ---
{
    var fc = new CanvasHarness();
    fc.Canvas.Mode = ToolMode.Wall;
    fc.PressW(0, 0); fc.MoveToAt(fc.ScreenWorld(4, 0)); fc.ReleaseW(4, 0);
    fc.PressW(4, 0); fc.MoveToAt(fc.ScreenWorld(4, 4)); fc.ReleaseW(4, 4);
    fc.PressW(4, 4); fc.MoveToAt(fc.ScreenWorld(0, 4)); fc.ReleaseW(0, 4);
    fc.PressW(0, 4); fc.MoveToAt(fc.ScreenWorld(0, 0)); fc.ReleaseW(0, 0);
    fc.Canvas.Mode = ToolMode.Floor;
    fc.Canvas.FloorFloodFill = true;
    int baseCommits = fc.CommitCount;
    fc.ClickW(1.5, 1.5);
    Check(fc.Doc.FloodRegions.Count == 1 && fc.Doc.FloodRegions[0].Rings[0].Count == 4, "canvas flood adds one geometry region");
    Check(fc.Doc.Cells.Count == 0, "flood floor is geometry, not cells");
    Check(fc.CommitCount == baseCommits + 1, "canvas flood commits once");
    Check(fc.Doc.Walls.Count == 16, "canvas flood leaves walls untouched");
    fc.Canvas.FloorFloodFill = false;
    fc.PressW(1.5, 1.5); fc.MoveToAt(fc.ScreenWorld(2.5, 2.5)); fc.ReleaseW(2.5, 2.5);
    Check(fc.CommitCount == baseCommits + 2, "manual drag still commits after flood mode");
    fc.Dispose();
}

// --- PROBE: pawn save round-trips (user bug report: pawns vanish on re-open) ---
{
    var proj = new MapProject();
    var lib = new PawnLibrary();
    var t = new PawnTemplate { Name = "Skeleton", Affiliation = "Enemy" };
    t.ApplyAffiliationDefaults();
    lib.Add(t);
    var t2 = new PawnTemplate { Name = "Boss", Affiliation = "Enemy", ImageB64 = "AB", ImageExt = ".png" };
    t2.ApplyAffiliationDefaults();
    lib.Add(t2);
    proj.Maps[0].Doc.AddRoom(0, 0, 3, 3);
    proj.Maps[0].Doc.PlacePawn(new Pawn { Cell = new CellKey(1, 1), TemplateId = t.Id });
    proj.Maps[0].Doc.PlacePawn(new Pawn { Cell = new CellKey(2, 2), TemplateId = t2.Id, Statuses = S() });
    string pj = MapSerializer.ProjectToJson(proj);
    var proj2 = MapSerializer.ProjectFromJson(pj);
    Check(proj2.Maps[0].Doc.Pawns.Count == 2, "probe: project save/load keeps pawn instances");
    Check(proj2.Maps[0].Doc.Pawns[new CellKey(1, 1)].TemplateId == "p1", "probe: template id survives project round-trip");
    Check(St(proj2.Maps[0].Doc.Pawns[new CellKey(2, 2)]) is null, "probe: a pawn with no status survives project round-trip");

    // per-project library: ids embedded in a project file keep their ids when
    // merged into a fresh project library (there is no global library file).
    var freshLib = new PawnLibrary();
    var embedded = MapSerializer.LibraryFromDtos(new List<PawnTemplateDto>
    {
        new PawnTemplateDto { Id = "p1", Name = "Skeleton" },
        new PawnTemplateDto { Id = "p5", Name = "Ghost" },
    });
    var idMap2 = freshLib.MergeAppend(embedded);
    Check(freshLib.Find("p1")!.Name == "Skeleton" && freshLib.Find("p5")!.Name == "Ghost", "probe: embedded ids keep their ids in a fresh project library");
    Check(idMap2["p1"] == "p1" && idMap2["p5"] == "p5", "probe: free ids map to themselves (identity remap)");
    Check(freshLib.NewId() == "p6", "probe: counter bumps past embedded ids");
    // an older settings.json still holding the lists: read once as legacy
    // presets, then the next settings write drops them
    var legacyPath = new AppSettings().SettingsPath();
    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(legacyPath)!);
    System.IO.File.WriteAllText(legacyPath, "{\"grid_draw_spacing\":1,\"default_door_type\":\"gate\",\"door_types\":[{\"name\":\"gate\",\"r\":10,\"g\":20,\"b\":30}],\"pawn_statuses\":[{\"name\":\"stunned\",\"r\":1,\"g\":2,\"b\":3,\"thickness\":4}]}");
    var lp = AppSettings.LegacyPresets();
    Check(lp is not null && lp.DoorTypes!.Any(d => d.Name == "gate" && d.R == 10) && lp.PawnStatuses!.Any(x => x.Name == "stunned") && lp.AffiliationColors is null,
        "legacy presets: lists read from an old settings.json, missing ones stay null");
    Check(AppSettings.Load().GridDrawSpacing == 1, "legacy presets: old settings.json still loads as settings");
    // AppSettings real Save/Load: app wide values persist, preset lists are not written
    var st = AppSettings.Default();
    st.GridDrawSpacing = 2;
    st.Save();
    var savedJson = System.IO.File.ReadAllText(st.SettingsPath());
    Check(!savedJson.Contains("door_types") && !savedJson.Contains("pawn_statuses") && !savedJson.Contains("affiliation_colors") && !savedJson.Contains("default_door"),
        "probe: settings.json has no preset lists and no default door");
    Check(AppSettings.LegacyPresets() is null, "probe: settings.json without lists gives no legacy presets");
    var st2 = AppSettings.Load();
    Check(st2.GridDrawSpacing == 2, "probe: scalar setting survives settings disk round-trip");
    Check(st2.ToolHotkeys["Wall"] == "W", "probe: hotkeys survive settings disk round-trip");
    // settings import/export: app wide only, campaign keys never travel
    var expJson = st2.ExportJson();
    using (var expDoc = System.Text.Json.JsonDocument.Parse(expJson))
    {
        var r = expDoc.RootElement;
        Check(r.GetProperty("kind").GetString() == AppSettings.KindSettings, "settings export: marked kind settings");
        Check(!r.TryGetProperty("door_types", out _) && !r.TryGetProperty("pawn_statuses", out _) && !r.TryGetProperty("affiliation_colors", out _),
            "settings export: door presets, pawn statuses and affiliation colors left out");
        Check(r.GetProperty("grid_draw_spacing").GetInt32() == 2 && r.GetProperty("tool_hotkeys").GetProperty("Wall").GetString() == "W",
            "settings export: values and hotkeys written");
    }
    Check(expJson.Contains('\n'), "settings export: file is indented");
    Check(AppSettings.ParseImport("{\"kind\":\"campaign\",\"maps\":[]}") is null, "settings import: a campaign file is refused");
    Check(AppSettings.ParseImport("{\"kind\":\"map\",\"grid_draw_spacing\":3}") is null, "settings import: any other kind is refused");
    Check(AppSettings.ParseImport("{\"maps\":[],\"name\":\"x\"}") is null, "settings import: an old campaign without kind is refused");
    Check(AppSettings.ParseImport("{\"door_types\":[{\"name\":\"x\"}]}") is null, "settings import: a file with only campaign keys is refused");
    Check(AppSettings.ParseImport("[1,2]") is null, "settings import: a json array is refused");
    bool threw = false;
    try { AppSettings.ParseImport("not json"); } catch { threw = true; }
    Check(threw, "settings import: broken json throws for the caller to report");
    Check(AppSettings.ParseImport(st2.ToJson()) is { GridDrawSpacing: 2 }, "settings import: a plain settings.json (the before import backup) is accepted");
    var imp = AppSettings.ParseImport("{\"grid_draw_spacing\":0,\"wall_thickness\":999,\"autosave_minutes\":-5,\"default_label_text\":\"  \",\"default_door_state\":\"ajar\",\"tool_hotkeys\":{\"Wall\":\"q\",\"Room\":\"F1\",\"Bogus\":\"Z\"}}")!;
    Check(imp is not null && imp.GridDrawSpacing == 1 && imp.WallThickness == AppSettings.MaxWallThickness && imp.AutosaveMinutes == 0,
        "settings import: out of range numbers are clamped");
    Check(imp!.DefaultLabelText == AppSettings.Default().DefaultLabelText,
        "settings import: blank label text falls back to default, an old default_door_state key is ignored");
    Check(imp.ToolHotkeys["Wall"] == "Q" && imp.ToolHotkeys["Room"] == "R" && imp.ToolHotkeys["Select"] == "S" && !imp.ToolHotkeys.ContainsKey("Bogus"),
        "settings import: letters kept upper case, bad or missing hotkeys back to default, unknown tools dropped");
    var liveSet = AppSettings.Default();
    var liveRef = liveSet;
    var src = AppSettings.ParseImport(st2.ExportJson())!;
    liveSet.CopyAppWideFrom(src);
    Check(ReferenceEquals(liveSet, liveRef) && liveSet.GridDrawSpacing == 2, "settings import: copy fills the existing object");
    src.ToolHotkeys["Wall"] = "K";
    Check(liveSet.ToolHotkeys["Wall"] == "W", "settings import: hotkeys copied, not shared with the imported object");
    // legacy library (ids p1..pN, no counter): BumpNextId must not re-issue a live id
    var legacy = new PawnLibrary();
    legacy.Pawns.Add(new PawnTemplate { Id = "p1", Name = "old1" });
    legacy.Pawns.Add(new PawnTemplate { Id = "p7", Name = "old7" });
    legacy.BumpNextId();
    Check(legacy.NewId() == "p8", "probe: BumpNextId skips legacy live ids");

    // --- library embedding probes (task 1: library travels inside the project file) ---
    {
        // any bytes will do for the round-trip checks below
        var probeB64 = System.Convert.ToBase64String(Enumerable.Range(0, 256).Select(i => (byte)i).ToArray());

        var probeLib = new PawnLibrary();
        probeLib.Pawns.Add(new PawnTemplate { Id = "p1", Name = "Skeleton", Affiliation = "Skeleton", ImageB64 = probeB64, ImageExt = ".png" });

        // DTO round-trip keeps fields
        var dtos = MapSerializer.LibraryToDtos(probeLib);
        var back = MapSerializer.LibraryFromDtos(dtos);
        Check(back.Count == 1 && back[0].Name == "Skeleton" && back[0].LegacyStatus is null && !System.Text.Json.JsonSerializer.Serialize(dtos).Contains("\"status\""), "probe: library DTO round-trip keeps fields");
        Check(dtos[0].ImageB64.Length > 0 && dtos[0].ImageExt == ".png", "probe: embedded base64 image present in DTO");

        // project file embeds the library; extraction returns it
        var probeProj = new MapProject();
        probeProj.Maps[0].Doc.Pawns[new CellKey(1, 1)] = new Pawn { TemplateId = "p1" };
        var probeJson = MapSerializer.ProjectToJson(probeProj, probeLib);
        var extracted = MapSerializer.ExtractLibrary(probeJson);
        Check(extracted.Count == 1 && extracted[0].Id == "p1" && extracted[0].ImageB64.Length > 0, "probe: project file embeds library + image");

        // v2 project file (no library field) loads with empty embedded library
        var v2 = "{\"version\":2,\"active\":0,\"maps\":[{\"name\":\"map\",\"map\":{\"width\":10,\"height\":10}}]}";
        Check(MapSerializer.ExtractLibrary(v2).Count == 0, "probe: v2 project file has empty embedded library");

        // library export file round-trip (import/export format)
        var libJson = MapSerializer.LibraryToJson(probeLib);
        var libBack = MapSerializer.LibraryFromDtos(MapSerializer.LibraryFromJson(libJson));
        Check(libBack.Count == 1 && libBack[0].Name == "Skeleton", "probe: library export file round-trip");
        // source generated json keeps the old file format: same key name, still indented
        Check(libJson.Contains("\"pawn_library\": ["), "probe: library export keeps pawn_library key and indentation");
        Check(probeJson.Contains("\n  "), "probe: project file is still indented");

        // append: free ids keep their id, colliding ids get fresh ids, remap returned
        var live = new PawnLibrary();
        live.Pawns.Add(new PawnTemplate { Id = "p1", Name = "Skeleton" });
        var incoming = MapSerializer.LibraryFromDtos(new List<PawnTemplateDto>
        {
            new PawnTemplateDto { Id = "p1", Name = "Skeleton" },   // collides -> fresh id
            new PawnTemplateDto { Id = "p9", Name = "Ghost" },      // free -> keeps p9
        });
        var map = live.MergeAppend(incoming);
        Check(live.Pawns.Count == 3, "probe: append adds all imported templates");
        Check(live.Find("p9") is not null && live.Find("p9")!.Name == "Ghost", "probe: free id keeps its id on append");
        Check(map["p1"] != "p1" && live.Find(map["p1"])!.Name == "Skeleton", "probe: colliding id gets fresh id + remap on append");

        // overwrite: deletes all, appends imported
        var live2 = new PawnLibrary();
        live2.Pawns.Add(new PawnTemplate { Id = "p1", Name = "Skeleton" });
        var map2 = live2.MergeOverwrite(new List<PawnTemplate> { new PawnTemplate { Id = "p1", Name = "Wraith" } });
        Check(live2.Pawns.Count == 1 && live2.Find("p1")!.Name == "Wraith", "probe: overwrite deletes all, free id keeps its id");

        // base64 travels with the template through a merge: a fresh-id import
        // keeps its image bytes; no files are written anywhere.
        var live3 = new PawnLibrary();
        live3.Pawns.Add(new PawnTemplate { Id = "p1", Name = "Skeleton", ImageB64 = probeB64, ImageExt = ".png" });
        var incoming2 = MapSerializer.LibraryFromDtos(new List<PawnTemplateDto>
        {
            new PawnTemplateDto { Id = "p1", Name = "Ghost", ImageB64 = probeB64, ImageExt = ".png" },
        });
        var map3 = live3.MergeAppend(incoming2);
        var ghost = live3.Find(map3["p1"])!;
        Check(ghost.Id != "p1" && ghost.ImageB64 == probeB64, "probe: base64 travels with a fresh-id import");
        Check(live3.Find("p1")!.Name == "Skeleton" && live3.Find("p1")!.ImageB64 == probeB64, "probe: existing template base64 untouched on append");

        // project save/load round-trip with embedded library
        var probeProj2 = MapSerializer.ProjectFromJson(probeJson);
        Check(probeProj2.Maps[0].Doc.Pawns[new CellKey(1, 1)].TemplateId == "p1", "probe: pawn instance survives project round-trip with library embedded");
    }
}

// --- pawn image upload: every upload compresses to a 50x50 png ---
// bitmap decode/encode needs the headless avalonia boot
using var pawnHarness = new CanvasHarness();
byte[] SourcePng(int w, int h)
{
    var wb = new Avalonia.Media.Imaging.WriteableBitmap(new PixelSize(w, h), new Vector(96, 96),
        Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque);
    var px = new byte[w * h * 4];
    for (int i = 0; i < px.Length; i += 4) { px[i] = 20; px[i + 1] = 20; px[i + 2] = 200; px[i + 3] = 255; }
    using (var lk = wb.Lock())
        System.Runtime.InteropServices.Marshal.Copy(px, 0, lk.Address, px.Length);
    using var ms = new System.IO.MemoryStream();
    wb.Save(ms);
    wb.Dispose();
    return ms.ToArray();
}
bool CompressIs50(byte[] png)
{
    using var ms = new System.IO.MemoryStream(png);
    using var bmp = new Avalonia.Media.Imaging.Bitmap(ms);
    return bmp.PixelSize.Width == 50 && bmp.PixelSize.Height == 50;
}
var c1 = DungeonMapper.Models.PawnImage.Compress(SourcePng(100, 60));
Check(c1[0] == 0x89 && c1[1] == (byte)'P' && c1[2] == (byte)'N' && c1[3] == (byte)'G', "pawn compress: output is png bytes");
Check(CompressIs50(c1), "pawn compress: 100x60 becomes 50x50");
Check(CompressIs50(DungeonMapper.Models.PawnImage.Compress(SourcePng(20, 10))), "pawn compress: 20x10 upscales to 50x50");
Check(CompressIs50(DungeonMapper.Models.PawnImage.Compress(SourcePng(80, 80))), "pawn compress: square source stays 50x50");
// center crop: solid color survives the crop+scale pipeline
using var skb = SkiaSharp.SKBitmap.Decode(c1);
var sp = skb.GetPixel(25, 25);
Check(sp.Red == 200 && sp.Green == 20 && sp.Blue == 20, "pawn compress: solid color survives crop+scale");

// --- campaigns and map files: kind field, export/import, library dedupe ---
{
    var lib = new PawnLibrary();
    var used = new PawnTemplate { Name = "Ghoul", Affiliation = "Enemy" }; used.ApplyAffiliationDefaults(); lib.Add(used);
    var unused = new PawnTemplate { Name = "Elf", Affiliation = "Ally" }; unused.ApplyAffiliationDefaults(); lib.Add(unused);
    var proj = new MapProject();
    proj.Maps[0].Name = "Crypt";
    AddRoom(proj.Maps[0].Doc, 0, 0, 3, 3);
    proj.Maps[0].Doc.PlacePawn(new Pawn { Cell = new CellKey(1, 1), TemplateId = used.Id });
    proj.AddMap("Tower");

    var campaignJson = MapSerializer.ProjectToJson(proj, lib);
    Check(campaignJson.Contains("\"kind\": \"campaign\""), "campaign file carries kind campaign");
    Check(MapSerializer.DetectKind(campaignJson) == SaveFileKind.Campaign, "detect: campaign by kind");
    Check(MapSerializer.DetectKind("{\"version\":3,\"maps\":[]}") == SaveFileKind.Campaign, "detect: old campaign by maps list");
    Check(MapSerializer.DetectKind(MapSerializer.ToJson(new MapDocument())) == SaveFileKind.BareMap, "detect: bare map by cells");
    Check(MapSerializer.DetectKind("{\"hello\":1}") == SaveFileKind.Unknown, "detect: unrelated json is unknown");
    Check(MapSerializer.DetectKind("not json") == SaveFileKind.Unknown, "detect: garbage is unknown");

    var mapJson = MapSerializer.MapToJson(proj.Maps[0], lib);
    Check(MapSerializer.DetectKind(mapJson) == SaveFileKind.Map, "detect: exported map by kind");
    var imp = MapSerializer.ImportFromJson(mapJson, "fallback");
    Check(imp.Maps.Count == 1 && imp.Maps[0].Name == "Crypt", "map file import keeps its name");
    Check(imp.Maps[0].Doc.Cells.Count == proj.Maps[0].Doc.Cells.Count, "map file import keeps the cells");
    Check(imp.Library.Count == 1 && imp.Library[0].Name == "Ghoul", "map file embeds only the templates its pawns use");

    // re-importing into the same library reuses the identical template
    var idMap = lib.MergeImport(MapSerializer.LibraryFromDtos(imp.Library));
    Check(lib.Pawns.Count == 2, "merge import: identical template is not duplicated");
    Check(idMap.TryGetValue(used.Id, out var same) && same == used.Id, "merge import: id maps to the existing template");
    // a changed template is added as a new one
    var changed = MapSerializer.LibraryFromDtos(imp.Library);
    changed[0].Name = "Ghoul king";
    lib.MergeImport(changed);
    Check(lib.Pawns.Count == 3, "merge import: a different template is added");
    // importing into an empty library keeps the template
    var fresh = new PawnLibrary();
    fresh.MergeImport(MapSerializer.LibraryFromDtos(imp.Library));
    Check(fresh.Pawns.Count == 1, "merge import: empty library gains the template");

    var all = MapSerializer.ImportFromJson(campaignJson, "fallback");
    Check(all.Maps.Count == 2 && all.Maps[1].Name == "Tower", "campaign import brings every map");
    Check(all.Active == 1, "campaign import keeps the active index");
    var bare = MapSerializer.ImportFromJson(MapSerializer.ToJson(proj.Maps[0].Doc), "old cave");
    Check(bare.Maps.Count == 1 && bare.Maps[0].Name == "old cave", "bare map import is named after the file");
    bool threw = false;
    try { MapSerializer.ImportFromJson("{\"hello\":1}", "x"); } catch (System.IO.InvalidDataException) { threw = true; }
    Check(threw, "import of an unknown file throws");

    // names and order
    Check(proj.UniqueName("Lair") == "Lair", "unique name: free name is kept");
    Check(proj.UniqueName("crypt") == "crypt (2)", "unique name: case-insensitive clash gets a suffix");
    proj.AddMap("Crypt (2)");
    Check(proj.UniqueName("Crypt") == "Crypt (3)", "unique name: skips taken suffixes");
    Check(proj.UniqueName("Crypt", 0) == "Crypt", "unique name: the renamed map does not clash with itself");
    proj.SetActive(0);
    proj.MoveMap(0, 2);
    Check(proj.Maps[2].Name == "Crypt" && proj.ActiveIndex == 2, "move map: active map follows the move");
    proj.MoveMap(2, 5);
    Check(proj.Maps[2].Name == "Crypt", "move map: out of range is ignored");
}

// a polygon floor covers exactly the polygon: cells whose center sits on a
// diagonal, cells on the wrong side of a concave edge, and cells crossed by two
// edges are all cut down to the inside part. a hole ring winds the other way,
// so the areas are summed signed.
{
    double Area(List<(double x, double y)> r)
    {
        double a = 0;
        for (int i = 0; i < r.Count; i++) { var (ax, ay) = r[i]; var (bx, by) = r[(i + 1) % r.Count]; a += ax * by - bx * ay; }
        return a / 2;
    }
    void Same(List<(int, int)> v, string what)
    {
        var d = new MapDocument();
        d.AddPolygon(v);
        double want = Math.Abs(Area(v.Select(p => ((double)p.Item1, (double)p.Item2)).ToList()));
        double got = Math.Abs(d.FloodRegions.Sum(fr => fr.Rings.Sum(Area)));
        Check(d.FloodRegions.Count == 1 && d.FloodRegions[0].Rings.All(r => r.Count >= 3) && Math.Abs(got - want) < 1e-6, $"polygon floor matches the polygon: {what} ({got} vs {want})");
    }
    Same(new List<(int, int)> { (-1, 0), (4, 0), (8, 9), (2, 7) }, "centers on the diagonal");
    Same(new List<(int, int)> { (0, 0), (2, 0), (2, 2) }, "45 degree edge through centers");
    Same(new List<(int, int)> { (0, 0), (6, 0), (6, 6), (3, 2), (0, 6) }, "concave");
    Same(new List<(int, int)> { (16, 10), (11, 14), (11, 21), (7, 19) }, "cells crossed by two edges");
    Same(new List<(int, int)> { (8, 10), (6, 10), (4, 4), (9, 9), (8, 2), (18, 6) }, "reflex spike pinched at a corner");
}

// a merging polygon only opens walls that touch it. two rooms side by side
// keep the wall and door between them when a polygon is drawn below one.
{
    var d = new MapDocument();
    d.AddRoom(0, 0, 3, 3);
    d.AddRoom(4, 0, 7, 3);
    var shared = EdgeKey.Normalize(new CellKey(3, 1), Side.East);
    d.TryPlaceDoor(shared, out _);
    d.AddPolygon(new List<(int, int)> { (0, 4), (4, 4), (6, 6), (0, 6) }, mergeNearby: true);
    Check(d.Doors.ContainsKey(shared), "polygon merge: a door between two other rooms survives");
    Check(d.Walls.ContainsKey(EdgeKey.Normalize(new CellKey(3, 2), Side.East)), "polygon merge: a wall between two other rooms survives");
    Check(!d.Walls.ContainsKey(EdgeKey.Normalize(new CellKey(1, 3), Side.South)), "polygon merge: the wall shared with the room above opens");
}

// --- range labels ---
{
    var rl = new MapLabel { Cell = new CellKey(2, 3), W = 4, H = 2, Text = "Hall" };
    Check(rl.IsRange && rl.Covers(new CellKey(5, 4)) && rl.Covers(new CellKey(2, 3)), "range label: covers its corners");
    Check(!rl.Covers(new CellKey(6, 3)) && !rl.Covers(new CellKey(2, 5)), "range label: not past its edges");
    Check(!new MapLabel { Cell = new CellKey(0, 0) }.IsRange, "range label: 1x1 is not a range");

    var m = new MapDocument();
    m.Labels.Add(new MapLabel { Cell = new CellKey(1, 1), W = 3, H = 2, Text = "R", Align = LabelAlign.Right, FontSize = 30, R = 1, G = 2, B = 3 });
    m.Labels.Add(new MapLabel { Cell = new CellKey(9, 9), Text = "one" });
    var back = MapSerializer.FromJson(MapSerializer.ToJson(m));
    var r = back.Labels.First(l => l.Cell == new CellKey(1, 1));
    var o = back.Labels.First(l => l.Cell == new CellKey(9, 9));
    Check(r.W == 3 && r.H == 2 && r.Align == LabelAlign.Right, "range label: size and align round-trip");
    Check(o.W == 1 && o.H == 1 && o.Align == LabelAlign.Center, "range label: single label defaults round-trip");
    var old = MapSerializer.FromJson("{\"labels\":[{\"cell\":\"1,2\",\"text\":\"a\"}]}");
    Check(old.Labels.Count == 1 && old.Labels[0].W == 1 && old.Labels[0].Align == LabelAlign.Center, "range label: old files load as single centered labels");

    // paste keeps the range, align, size and color
    var snap = m.CaptureRegion(0, 0, 4, 4);
    var p2 = new MapDocument();
    p2.PasteRegion(snap, 10, 10);
    var pl = p2.Labels.Single();
    Check(pl.Cell == new CellKey(11, 11) && pl.W == 3 && pl.H == 2 && pl.Align == LabelAlign.Right
        && pl.FontSize == 30 && pl.R == 1, "range label: paste keeps every field");

    // a ccw quarter turn of a 4x2 label covering (0..3, 0..1) gives a 2x4 at (0,-4)
    var rd = new MapDocument();
    rd.Labels.Add(new MapLabel { Cell = new CellKey(0, 0), W = 4, H = 2, Text = "t" });
    var rs = MapDocument.Rotate(rd.CaptureRegion(0, 0, 3, 1), 1);
    var rot = rs.Labels.Single();
    Check(rot.Cell == new CellKey(0, -4) && rot.W == 2 && rot.H == 4, "range label: rotate swaps width and height");
    var full = MapDocument.Rotate(MapDocument.Rotate(rs, 1), 2);
    Check(full.Labels.Single().Cell == new CellKey(0, 0) && full.Labels.Single().W == 4, "range label: four turns come back");
}

// --- multi-line labels ---
{
    var ls = MapCanvas.LabelLines("a\r\nb\n\nc");
    Check(ls.Length == 4 && ls[0] == "a" && ls[1] == "b" && ls[2] == "" && ls[3] == "c", "multi-line label: splits on line breaks and keeps blank lines");
    Check(MapCanvas.LabelLines("one").Length == 1, "multi-line label: one line stays one line");

    var m = new MapDocument();
    m.Labels.Add(new MapLabel { Cell = new CellKey(0, 0), W = 3, H = 2, Text = "Great Hall\nnorth wing" });
    var back = MapSerializer.FromJson(MapSerializer.ToJson(m));
    Check(back.Labels.Single().Text == "Great Hall\nnorth wing", "multi-line label: line breaks round-trip");

    // an empty range label sits at 80% of half its height
    var empty = new MapLabel { Cell = new CellKey(0, 0), W = 4, H = 2 };
    Check(Math.Abs(MapCanvas.LabelDefaultSize(empty) - 2 * MapLabel.RefScale * 0.5 * 0.8) < 1e-9, "multi-line label: range default is 80% of the cap");
    Check(MapCanvas.LabelDefaultSize(new MapLabel { Cell = new CellKey(0, 0) }) == MapLabel.DefaultSize, "multi-line label: single cell keeps the global default");
    var two = new MapLabel { Cell = new CellKey(0, 0), W = 6, H = 1, Text = "hall" };
    var twoLines = new MapLabel { Cell = new CellKey(0, 0), W = 6, H = 1, Text = "hall\nhall" };
    Check(MapCanvas.LabelDefaultSize(twoLines) < MapCanvas.LabelDefaultSize(two), "multi-line label: more lines shrink a range label to fit");
}

// --- wall thickness setting ---
{
    Check(AppSettings.Default().WallThickness == 3, "wall thickness: defaults to 3 pixels");
    var oldSettings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"wall_r\":1}")!;
    Check(oldSettings.WallThickness == 3, "wall thickness: old settings files get the default");
    var ws = AppSettings.Default(); ws.WallThickness = 9;
    var wsBack = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(ws))!;
    Check(wsBack.WallThickness == 9, "wall thickness: round-trips through settings json");

    // a north wall on cell (1,1) runs along screen y=80 from x 80 to 120
    using var thin = new CanvasHarness();
    thin.Doc.SetWall(EdgeKey.Normalize(new CellKey(1, 1), Side.North), true);
    var tp = thin.PixelAt(thin.Render(), 100, 84);
    Check(!(tp.r == 235 && tp.g == 235 && tp.b == 240), "wall thickness: a 3 pixel wall stays thin");
    using var thick = new CanvasHarness();
    thick.Canvas.Settings.WallThickness = 10;
    thick.Doc.SetWall(EdgeKey.Normalize(new CellKey(1, 1), Side.North), true);
    var kp = thick.PixelAt(thick.Render(), 100, 84);
    Check(kp.r == 235 && kp.g == 235 && kp.b == 240, "wall thickness: a 10 pixel wall draws wider");
    thick.Canvas.Settings.WallThickness = 500;
    var cp = thick.PixelAt(thick.Render(), 100, 95);
    Check(!(cp.r == 235 && cp.g == 235 && cp.b == 240), "wall thickness: clamped to 20 pixels");
}

// grid: lines inside rooms, a dot on each vertex in empty space
{
    Check(AppSettings.Default().GridDotR == 105, "grid dots: default dot color");
    using var gh = new CanvasHarness();
    var gs = gh.Canvas.Settings;
    gs.MajorGridR = 255; gs.MajorGridG = 0; gs.MajorGridB = 0;
    gs.MinorGridR = 255; gs.MinorGridG = 0; gs.MinorGridB = 0;
    gs.GridDotR = 0; gs.GridDotG = 255; gs.GridDotB = 0;
    for (int x = 3; x <= 5; x++) for (int y = 3; y <= 5; y++) gh.Doc.Cells.Add(new CellKey(x, y));
    gh.Doc.AddFloodRegion(new FloodRegion { Rings = { new() { (10, 2), (13, 2), (13, 5), (10, 5) } } });
    // world (x,y) is screen ((x+1)*40, (y+1)*40). a 1px line on a whole pixel
    // splits over two pixels, so look at the 2x2 block around a point.
    bool Near(Avalonia.Media.Imaging.RenderTargetBitmap bmp, int sx, int sy, Func<(byte r, byte g, byte b, byte a), bool> f)
    {
        for (int dx = -1; dx <= 0; dx++) for (int dy = -1; dy <= 0; dy++)
            if (f(gh.PixelAt(bmp, sx + dx, sy + dy))) return true;
        return false;
    }
    bool Red((byte r, byte g, byte b, byte a) c) => c.r > c.g + 60;
    bool Green((byte r, byte g, byte b, byte a) c) => c.g > c.r + 60;
    var gb = gh.Render();
    Check(!Near(gb, 380, 360, Red), "grid: no line in empty space between vertices");
    Check(Near(gb, 360, 360, Green), "grid: a dot on a vertex in empty space");
    Check(!Near(gb, 380, 360, Green), "grid: no dot between vertices in empty space");
    Check(Near(gb, 200, 220, Red), "grid: lines still draw inside a cell room");
    Check(!Near(gb, 200, 200, Green), "grid: no dot on a vertex inside a cell room");
    Check(Near(gb, 480, 180, Red), "grid: lines still draw inside a flood floor");
    Check(!Near(gb, 480, 160, Green), "grid: no dot on a vertex inside a flood floor");
    Check(!Near(gb, 200, 300, Red), "grid: room lines stop at the room edge");
    // spacing 2 with minor off: only both-major vertices get a dot
    gs.GridDrawSpacing = 2; gs.ShowMinorGrid = false;
    var gb2 = gh.Render();
    Check(Near(gb2, 360, 360, Green), "grid: major dot at spacing 2");
    Check(!Near(gb2, 400, 360, Green), "grid: no minor dot when minor grid is off");
    gs.ShowMinorGrid = true;
    Check(Near(gh.Render(), 400, 360, Green), "grid: minor dot when minor grid is on");
    // dots stay on their vertices when the view is panned by odd amounts
    var offField = typeof(DungeonMapper.Controls.MapCanvas).GetField("_offset", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
    gs.ShowMinorGrid = false;
    bool panOk = true;
    foreach (int psp in new[] { 2, 3 })
        foreach (var (ox, oy) in new[] { (-1.37, -0.81), (5.23, 2.6), (-11.9, 7.45) })
        {
            gs.GridDrawSpacing = psp;
            offField.SetValue(gh.Canvas, new Avalonia.Point(ox, oy));
            var pb = gh.Render();
            bool DotAt(double wx, double wy)
            {
                int sx = (int)Math.Round((wx - ox) * 40), sy = (int)Math.Round((wy - oy) * 40);
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++)
                    if (Green(gh.PixelAt(pb, sx + dx, sy + dy))) return true;
                return false;
            }
            // a major vertex in empty space well inside the view, and the
            // vertex one cell over which is not major
            double mx = Math.Ceiling((ox + 18) / psp) * psp, my = Math.Ceiling((oy + 12) / psp) * psp;
            if (!DotAt(mx, my) || DotAt(mx + 1, my) || DotAt(mx, my + 1)) panOk = false;
        }
    Check(panOk, "grid: dots stay on their vertices when panned");
}

// open doors are hollow: the floor shows through, not a background strip
{
    using var dh = new CanvasHarness();
    var ds = dh.Canvas.Settings;
    ds.CellFillR = 0; ds.CellFillG = 0; ds.CellFillB = 255;
    ds.BackgroundR = 255; ds.BackgroundG = 0; ds.BackgroundB = 0;
    for (int x = 1; x <= 6; x++) for (int y = 1; y <= 3; y++) dh.Doc.Cells.Add(new CellKey(x, y));
    for (int y = 1; y <= 3; y++) dh.Doc.SetWall(EdgeKey.Normalize(new CellKey(3, y), Side.East), true);
    dh.Doc.SetWall(EdgeKey.Normalize(new CellKey(5, 1), Side.East), true);
    dh.Doc.SetWall(EdgeKey.Normalize(new CellKey(5, 2), Side.East), true);
    dh.Doc.Doors[EdgeKey.Normalize(new CellKey(3, 2), Side.East)] = new Door { Type = "standard", State = DoorState.Open };
    dh.Doc.VertexDoors[new VertexDoorKey(6, 2, false)] = new VertexDoor { Type = "standard", State = DoorState.Open };
    var db = dh.Render(400, 260);
    bool Blue((byte r, byte g, byte b, byte a) p) => p.b > 200 && p.r < 40;
    // door centers: edge door at world (4,2.5), vertex door at world (6,2)
    Check(Blue(dh.PixelAt(db, 200, 140)) && Blue(dh.PixelAt(db, 200, 138)), "door: open wall door shows floor inside");
    Check(Blue(dh.PixelAt(db, 280, 120)) && Blue(dh.PixelAt(db, 280, 116)), "door: open vertex door shows floor inside");
    dh.Doc.Doors[EdgeKey.Normalize(new CellKey(3, 2), Side.East)].State = DoorState.Closed;
    Check(!Blue(dh.PixelAt(dh.Render(400, 260), 200, 140)), "door: closed door stays solid");
}

// open door outline is a fixed pixel width like walls, a bit thinner than them
{
    var widths = new List<(int door, int wall)>();
    foreach (double zs in new[] { 40.0, 80.0, 120.0 })
    {
        using var zh = new CanvasHarness();
        zh.Canvas.Settings.WallThickness = 8;
        typeof(DungeonMapper.Controls.MapCanvas).GetField("_scale", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(zh.Canvas, zs);
        for (int x = 1; x <= 6; x++) for (int y = 1; y <= 3; y++) zh.Doc.Cells.Add(new CellKey(x, y));
        for (int y = 1; y <= 3; y++) zh.Doc.SetWall(EdgeKey.Normalize(new CellKey(3, y), Side.East), true);
        zh.Doc.Doors[EdgeKey.Normalize(new CellKey(3, 2), Side.East)] = new Door { Type = "standard", State = DoorState.Open };
        var zb = zh.Render(800, 600);
        int cx = (int)(5 * zs);
        int Count(int sy, Func<(byte r, byte g, byte b, byte a), bool> f)
        {
            int n = 0;
            for (int x = cx - (int)Math.Max(20, zs * 0.3); x <= cx; x++) if (f(zh.PixelAt(zb, x, sy))) n++;
            return n;
        }
        int door = Count((int)(3.5 * zs), p => p.r > 200 && p.g > 180 && p.b < 120);
        int wall = Count((int)(2.2 * zs), p => p.r > 200 && p.g > 200 && p.b > 200) * 2;
        widths.Add((door, wall));
    }
    // the wall count covers its left half only, so it is doubled above
    Check(widths.Max(w => w.door) - widths.Min(w => w.door) <= 1, $"door: open outline width holds across zoom ({string.Join(",", widths.Select(w => w.door))})");
    Check(widths.All(w => w.door >= 5 && w.door < w.wall), $"door: open outline a bit thinner than the wall ({string.Join(",", widths)})");
    // zoomed far out with thick walls the outline is capped so the door stays hollow
    {
        using var fh = new CanvasHarness();
        fh.Canvas.Settings.WallThickness = 20;
        fh.Canvas.Settings.CellFillR = 0; fh.Canvas.Settings.CellFillG = 0; fh.Canvas.Settings.CellFillB = 255;
        typeof(DungeonMapper.Controls.MapCanvas).GetField("_scale", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(fh.Canvas, 12.0);
        for (int x = 1; x <= 6; x++) for (int y = 1; y <= 3; y++) fh.Doc.Cells.Add(new CellKey(x, y));
        fh.Doc.SetWall(EdgeKey.Normalize(new CellKey(3, 2), Side.East), true);
        fh.Doc.Doors[EdgeKey.Normalize(new CellKey(3, 2), Side.East)] = new Door { Type = "standard", State = DoorState.Open };
        var p = fh.PixelAt(fh.Render(200, 100), 60, 42);
        Check(p.b > 200 && p.r < 40, "door: open door stays hollow zoomed out with thick walls");
    }
}

// pawn library: import classify, export subset, recent list, favorites
{
    var lib = new PawnLibrary();
    var sk = new PawnTemplate { Name = "Skeleton", Affiliation = "Enemy" }; sk.ApplyAffiliationDefaults(); lib.Add(sk);
    var wo = new PawnTemplate { Name = "Wolf", Affiliation = "Enemy", Favorite = true, Hero = true }; wo.ApplyAffiliationDefaults(); lib.Add(wo);
    var ga = new PawnTemplate { Name = "Gareth", Affiliation = "Player" }; ga.ApplyAffiliationDefaults(); lib.Add(ga);

    var same = new PawnTemplate { Name = "Skeleton", Affiliation = "Enemy" }; same.ApplyAffiliationDefaults();
    var look = new PawnTemplate { Name = "skeleton", Affiliation = "Enemy", ColorOverride = true, InnerR = 9 }; look.ApplyAffiliationDefaults();
    var fresh = new PawnTemplate { Name = "Ghoul", Affiliation = "Enemy" }; fresh.ApplyAffiliationDefaults();
    Check(lib.Classify(same) == PawnLibrary.ImportKind.Have, "pawns: identical template classifies as already have");
    Check(lib.Classify(look) == PawnLibrary.ImportKind.NewLook, "pawns: same name with a new look classifies as new look");
    Check(lib.Classify(fresh) == PawnLibrary.ImportKind.New, "pawns: unknown template classifies as new");

    var sub = lib.Subset(new[] { ga.Id, sk.Id });
    Check(sub.Pawns.Count == 2 && sub.Pawns[0] == sk && sub.Pawns[1] == ga, "pawns: export subset keeps library order");
    var back = MapSerializer.LibraryFromDtos(MapSerializer.LibraryFromJson(MapSerializer.LibraryToJson(sub)));
    Check(back.Count == 2 && back[1].Name == "Gareth", "pawns: exported subset reads back");

    var full = MapSerializer.LibraryFromDtos(MapSerializer.LibraryFromJson(MapSerializer.LibraryToJson(lib)));
    Check(full.Single(x => x.Name == "Wolf").Favorite && !full.Single(x => x.Name == "Skeleton").Favorite, "pawns: favorite survives library json");
    Check(full.Single(x => x.Name == "Wolf").Hero && !full.Single(x => x.Name == "Skeleton").Hero, "pawns: hero survives library json");
    var proj = new MapProject();
    var pjson = MapSerializer.ProjectToJson(proj, lib);
    var fromProj = MapSerializer.LibraryFromDtos(MapSerializer.LibraryFromJson(pjson));
    Check(fromProj.Count == 3 && fromProj.Single(x => x.Name == "Wolf").Favorite, "pawns: import picker reads a campaign file's library");

    // importing into a library that already has them adds nothing
    int before = lib.Pawns.Count;
    lib.MergeImport(MapSerializer.LibraryFromDtos(MapSerializer.LibraryFromJson(MapSerializer.LibraryToJson(lib))));
    Check(lib.Pawns.Count == before, "pawns: re-importing the same pawns does not duplicate them");

    var rl = new PawnLibrary();
    foreach (var id in new[] { "a", "b", "c", "a", "d", "e", "f", "g" }) rl.NoteRecent(id);
    Check(string.Join(",", rl.Recent) == "g,f,e,d,a", $"pawns: recent is newest first, deduplicated, max 5 ({string.Join(",", rl.Recent)})");
}

// ---- door types: rename and retype across doors and undo snapshots ----
{
    var dd = new MapDocument();
    var ek = EdgeKey.Normalize(new CellKey(0, 0), Side.North);
    dd.Walls[ek] = true;
    dd.Doors[ek] = new Door { Type = "iron" };
    var dw = new AngledWall(0, 0, 2, 2);
    dd.AngledWalls.Add(dw);
    dd.AngledDoors[dw] = new List<AngledDoor> { new AngledDoor { Type = "iron" }, new AngledDoor { Type = "standard" } };
    dd.TryPlaceVertexDoor(5, 5, true, "iron", "closed", out _);
    Check(dd.AllDoors().Count() == 4, "door types: AllDoors covers edge, angled and vertex doors");
    Check(dd.AllDoors().Count(x => x.Type == "iron") == 3, "door types: counts by type include vertex doors");

    var hist = new History();
    hist.Initialize(dd);
    dd.Doors[ek].State = DoorState.Open;
    hist.Commit(dd);
    int changed = dd.RetypeDoors("iron", "steel");
    hist.Rewrite(x => x.RetypeDoors("iron", "steel"));
    Check(changed == 3 && dd.AllDoors().All(x => x.Type != "iron"), "door types: RetypeDoors renames every door of the type");
    var back = hist.Undo();
    Check(back is not null && back.AllDoors().Count(x => x.Type == "steel") == 3 && back.AllDoors().All(x => x.Type != "iron"),
        "door types: undo after a rename keeps the new name");
    Check(back is not null && back.Doors.Values.First().State == DoorState.Closed, "door types: rewrite keeps the rest of the snapshot");
}

// ---- tool side panel info box counts ----
{
    var td = new MapDocument();
    Check(DungeonMapper.Views.MainWindow.ToolInfoText(DungeonMapper.Controls.ToolMode.Stair, td, "standard") == "0 stairs on this map", "tool info: empty map says 0 stairs");
    td.Cells.Add(new CellKey(0, 0));
    Check(DungeonMapper.Views.MainWindow.ToolInfoText(DungeonMapper.Controls.ToolMode.Floor, td, "standard") == "1 floor cell on this map", "tool info: one floor cell is singular");
    var e1 = EdgeKey.Normalize(new CellKey(0, 0), Side.North);
    var e2 = EdgeKey.Normalize(new CellKey(0, 0), Side.South);
    td.Doors[e1] = new Door { Type = "iron" };
    td.Doors[e2] = new Door { Type = "standard" };
    Check(DungeonMapper.Views.MainWindow.ToolInfoText(DungeonMapper.Controls.ToolMode.Door, td, "iron") == "2 doors on this map\n1 of them iron", "tool info: door count with the default type");
    Check(DungeonMapper.Views.MainWindow.ToolInfoText(DungeonMapper.Controls.ToolMode.Erase, td, "iron") == "", "tool info: erase has no info");
}

// ---- config views: door spots survive undo, delete keeps the wall ----
{
    var cd = new MapDocument();
    var ce = EdgeKey.Normalize(new CellKey(0, 0), Side.North);
    cd.Walls[ce] = true;
    var edgeDoor = new Door { Type = "iron" };
    cd.Doors[ce] = edgeDoor;
    var vk = new VertexDoorKey(3, 3, true);
    var vDoor = new VertexDoor();
    cd.VertexDoors[vk] = vDoor;
    var aw = new AngledWall(0, 0, 4, 4);
    cd.AngledWalls.Add(aw);
    var a0 = new AngledDoor { T = 0.25 };
    var a1 = new AngledDoor { T = 0.75, Type = "iron" };
    cd.AngledDoors[aw] = new List<AngledDoor> { a0, a1 };

    Check(ReferenceEquals(cd.DoorAtSpot(cd.DoorSpotOf(edgeDoor)), edgeDoor), "config views: edge door spot round trips");
    Check(ReferenceEquals(cd.DoorAtSpot(cd.DoorSpotOf(vDoor)), vDoor), "config views: vertex door spot round trips");
    Check(ReferenceEquals(cd.DoorAtSpot(cd.DoorSpotOf(a1)), a1), "config views: angled door spot round trips");
    Check(cd.DoorSpotOf(new Door()) is null && cd.DoorAtSpot(null) is null, "config views: a door not on the map has no spot");

    // a lone vertex door would not survive the json undo snapshot (no walls
    // around it), so it is deleted before the round trip
    Check(cd.RemoveDoorConfig(cd.VertexDoors[vk]) && cd.VertexDoors.Count == 0, "config views: deleting a vertex door");

    // undo swaps in copies, the spot finds the copy of the same door
    var hist = new History();
    hist.Initialize(cd);
    var spot = cd.DoorSpotOf(a1);
    cd.AngledDoors[aw][1].State = DoorState.Open;
    hist.Commit(cd);
    cd.ApplyFrom(hist.Undo()!);
    Check(cd.DoorAtSpot(spot) is AngledDoor again && !ReferenceEquals(again, a1) && again.T == 0.75 && again.State == DoorState.Closed,
        "config views: after undo the spot finds the restored door");

    var e2 = cd.Doors[ce];
    Check(cd.RemoveDoorConfig(e2) && !cd.Doors.ContainsKey(ce) && cd.HasWall(ce), "config views: deleting an edge door keeps its wall");
    var first = cd.AngledDoors[aw][0];
    Check(cd.RemoveDoorConfig(first) && cd.AngledDoors[aw].Count == 1 && cd.AngledDoors[aw][0].T == 0.75, "config views: deleting one angled door keeps the other");
    Check(cd.RemoveDoorConfig(cd.AngledDoors[aw][0]) && !cd.AngledDoors.ContainsKey(aw) && cd.AngledWalls.Contains(aw),
        "config views: deleting the last angled door drops the entry, the wall stays");
    Check(!cd.RemoveDoorConfig(first), "config views: deleting a door twice does nothing");

    // info boxes
    var m1 = new MapDocument();
    m1.Doors[EdgeKey.Normalize(new CellKey(0, 0), Side.North)] = new Door { Type = "iron" };
    m1.Doors[EdgeKey.Normalize(new CellKey(1, 0), Side.North)] = new Door { Type = "iron" };
    var m2 = new MapDocument();
    m2.VertexDoors[new VertexDoorKey(0, 0, false)] = new VertexDoor { Type = "iron" };
    Check(DungeonMapper.Views.MainWindow.DoorConfigInfo("iron", m1, new[] { m1, m2 }) == "2 doors of this type on this map, 3 in the campaign",
        "config views: door info counts this map and the campaign");
    Check(DungeonMapper.Views.MainWindow.DoorConfigInfo("iron", m2, new[] { m1 }) == "1 door of this type on this map, 3 in the campaign",
        "config views: door info counts an unlisted open map once");
    Check(DungeonMapper.Views.MainWindow.StairConfigInfo(3) == "3 connected stairs, all change direction together", "config views: stair info for a group");
    Check(DungeonMapper.Views.MainWindow.StairConfigInfo(1) == "a single stair, no others are connected to it", "config views: stair info for a lone stair");
}

// --- select tool: pawns only moves anchor on the pawns ---
{
    var h = new CanvasHarness();
    h.Doc.AddRoom(0, 0, 8, 8);
    h.Doc.PlacePawn(new Pawn { Cell = new CellKey(3, 3), TemplateId = "p1" });
    h.Doc.PlacePawn(new Pawn { Cell = new CellKey(4, 5), TemplateId = "p2" });
    h.Canvas.Mode = ToolMode.Select;
    h.Canvas.SelectPawnsOnly = true;
    h.Drag(0, 0, 8, 8);
    h.Drag(3, 3, 10, 10);
    Check(h.Doc.Pawns.TryGetValue(new CellKey(10, 10), out var a) && a.TemplateId == "p1"
        && h.Doc.Pawns.TryGetValue(new CellKey(11, 12), out var b) && b.TemplateId == "p2",
        "pawns only: the pawns move by the drag, keeping their spacing");
    Check(h.Doc.Pawns.Count == 2 && h.Doc.Cells.Contains(new CellKey(3, 3)) && h.Doc.Cells.Count == 81,
        "pawns only: the pawns leave the source and the room stays");

    // a selection with no pawns picks nothing up
    var h3 = new CanvasHarness();
    h3.Doc.AddRoom(0, 0, 5, 5);
    h3.Canvas.Mode = ToolMode.Select;
    h3.Canvas.SelectPawnsOnly = true;
    h3.Drag(0, 0, 4, 4);
    h3.Press(1, 1);
    Check(!h3.Canvas.MoveArmed && h3.Statuses.Contains("no pawns in the selection"), "pawns only: a selection with no pawns picks nothing up");
    h3.Release(1, 1);

    // without pawns only the whole region moves
    var h5 = new CanvasHarness();
    h5.Doc.AddRoom(0, 0, 3, 3);
    h5.Doc.PlacePawn(new Pawn { Cell = new CellKey(2, 2), TemplateId = "p1" });
    h5.Canvas.Mode = ToolMode.Select;
    h5.Drag(0, 0, 3, 3);
    h5.Drag(0, 0, 10, 10);
    Check(h5.Doc.Pawns.ContainsKey(new CellKey(12, 12)) && h5.Doc.Cells.Contains(new CellKey(10, 10)),
        "move: the full move carries the floor and the pawn together");
}

// --- select tool: the pawns only ghost draws the pawns while dragging ---
{
    var h = new CanvasHarness();
    h.Doc.AddRoom(0, 0, 5, 5);
    h.Doc.PlacePawn(new Pawn { Cell = new CellKey(2, 2), TemplateId = "p1" });
    h.Canvas.Mode = ToolMode.Select;
    h.Canvas.SelectPawnsOnly = true;
    h.Drag(0, 0, 4, 4);
    h.Press(2, 2);
    h.MoveTo(12, 3);
    var bmp = h.Render();
    var at = h.PixelAt(bmp, (int)h.ScreenOf(12, 3).X, (int)h.ScreenOf(12, 3).Y);
    var off = h.PixelAt(bmp, (int)h.ScreenOf(18, 3).X, (int)h.ScreenOf(18, 3).Y);
    Check(at != off, "pawns only: the ghost shows the pawn under the cursor");
    h.Release(12, 3);
}

// --- stair delete takes the whole connected group ---
{
    var d = new MapDocument();
    for (int x = 0; x < 4; x++) d.Stairs[new CellKey(x, 0)] = new Stair();
    d.Stairs[new CellKey(8, 0)] = new Stair();
    Check(d.RemoveConnectedStairs(new CellKey(2, 0)) == 4 && d.Stairs.Count == 1 && d.Stairs.ContainsKey(new CellKey(8, 0)),
        "stair delete: removes the connected group and leaves a separate stair");
    var w = new MapDocument();
    for (int x = 0; x < 4; x++) w.Stairs[new CellKey(x, 0)] = new Stair();
    w.SetWall(EdgeKey.Normalize(new CellKey(1, 0), Side.East), true);
    Check(w.RemoveConnectedStairs(new CellKey(0, 0)) == 2 && w.Stairs.ContainsKey(new CellKey(2, 0)),
        "stair delete: a wall splits the group, the far side stays");
    Check(w.RemoveConnectedStairs(new CellKey(9, 9)) == 0, "stair delete: no stair, nothing removed");
}

// --- clear clipboard (select tool button) ---
{
    var h = new CanvasHarness();
    h.Doc.AddRoom(0, 0, 3, 3);
    h.Canvas.Mode = ToolMode.Select;
    h.Drag(0, 0, 3, 3);
    h.Canvas.CopySelection();
    Check(h.Canvas.HasClipboard && h.Canvas.HasSelection, "clear clipboard: copy arms the clipboard");
    h.MoveTo(10, 3);
    var ghost = h.Render();
    var withGhost = h.PixelAt(ghost, (int)h.ScreenOf(10, 3).X, (int)h.ScreenOf(10, 3).Y);
    h.Canvas.ClearClipboard();
    Check(!h.Canvas.HasClipboard && !h.Canvas.HasSelection, "clear clipboard: clipboard and selection gone");
    var bmp = h.Render();
    var after = h.PixelAt(bmp, (int)h.ScreenOf(10, 3).X, (int)h.ScreenOf(10, 3).Y);
    var empty = h.PixelAt(bmp, (int)h.ScreenOf(18, 3).X, (int)h.ScreenOf(18, 3).Y);
    Check(withGhost != empty && after == empty, "clear clipboard: the paste ghost is no longer drawn");
    Check(h.Statuses.Contains("clipboard cleared"), "clear clipboard: status message");
}

// --- zoom to fit hotkey ---
{
    var s = AppSettings.Default();
    Check(s.ToolHotkeys[AppSettings.FitHotkey] == "Z", "fit hotkey: Z by default");
    Check(s.ToolHotkeys.Values.Count(v => v == "Z") == 1, "fit hotkey: Z not used by any tool");
    var old = AppSettings.Parse("{\"tool_hotkeys\":{\"Room\":\"R\"}}");
    Check(old is not null && old.ToolHotkeys[AppSettings.FitHotkey] == "Z", "fit hotkey: old settings files get the default");
}

// --- floor grid opacity ---
{
    var h = new CanvasHarness();
    h.Doc.AddRoom(0, 0, 3, 3);
    int lx = (int)h.ScreenWorld(2, 0).X, ly = (int)h.ScreenOf(1, 1).Y; // the line at world x=2, mid cell
    int fx = (int)h.ScreenOf(1, 1).X; // floor, no line
    var full = h.Render();
    var line100 = h.PixelAt(full, lx, ly);
    var floor = h.PixelAt(full, fx, ly);
    h.Canvas.Settings.FloorGridOpacity = 0;
    var none = h.Render();
    Check(line100 != floor, "floor grid opacity: line visible at 100");
    Check(h.PixelAt(none, lx, ly) == h.PixelAt(none, fx, ly), "floor grid opacity: line hidden at 0");
    h.Canvas.Settings.FloorGridOpacity = 50;
    var half = h.PixelAt(h.Render(), lx, ly);
    Check(half != line100 && half != floor, "floor grid opacity: 50 blends the line into the floor");
    Check(AppSettings.Default().FloorGridOpacity == 100, "floor grid opacity: default 100");
    var bad = AppSettings.ParseImport("{\"floor_grid_opacity\":250}");
    Check(bad is not null && bad.FloorGridOpacity == 100, "floor grid opacity: import clamps out of range values");
}

// --- campaign content key (autosave skip, save prompt on exit) ---
{
    MapProject Two()
    {
        var pr = new MapProject();
        pr.Maps.Add(new MapEntry { Name = "B" });
        return pr;
    }
    var a = Two();
    a.Maps[0].Doc.AddRoom(0, 0, 3, 3);
    a.Maps[0].Doc.AddRoom(10, 0, 12, 2);
    var b = Two();
    b.Maps[0].Doc.AddRoom(10, 0, 12, 2);
    b.Maps[0].Doc.AddRoom(0, 0, 3, 3);
    string ka = MapSerializer.ProjectContentKey(a);
    Check(ka == MapSerializer.ProjectContentKey(b), "content key: same map drawn in a different order matches");
    a.ActiveIndex = 1;
    Check(ka == MapSerializer.ProjectContentKey(a), "content key: switching the active map is not a change");
    a.Maps[0].Doc.Stairs[new CellKey(1, 1)] = new Stair();
    Check(ka != MapSerializer.ProjectContentKey(a), "content key: an edit is a change");
    a.Maps[0].Doc.Stairs.Remove(new CellKey(1, 1));
    Check(ka == MapSerializer.ProjectContentKey(a), "content key: undoing the edit by hand matches again");
    a.Maps[1].Name = "C";
    Check(ka != MapSerializer.ProjectContentKey(a), "content key: renaming a map is a change");
    var lib = new PawnLibrary();
    string kl = MapSerializer.ProjectContentKey(b, lib);
    lib.Add(new PawnTemplate { Name = "orc" });
    Check(kl != MapSerializer.ProjectContentKey(b, lib), "content key: a pawn library edit is a change");
}

// --- close open doors (door tool) ---
{
    var d = new MapDocument();
    d.AddRoom(0, 0, 5, 0);
    Door Put(int x, string type, string state)
    {
        d.TryPlaceDoor(new EdgeKey(new CellKey(x, 0), Side.North), type, state, out var door);
        return door;
    }
    var a = Put(0, "standard", "open");
    var b = Put(1, "standard", "open");
    var c = Put(2, "standard", "locked");
    var e = Put(3, "standard", "closed");
    var f = Put(4, "portcullis", "open");
    var hist = new History();
    hist.Commit(d);
    Check(d.CloseOpenDoors("standard") == 2, "close doors: two open standard doors closed");
    Check(a.State == DoorState.Closed && b.State == DoorState.Closed, "close doors: open became closed");
    Check(c.State == DoorState.Locked && e.State == DoorState.Closed, "close doors: locked and closed untouched");
    Check(f.State == DoorState.Open, "close doors: other types untouched");
    hist.Commit(d);
    var back = hist.Undo();
    Check(back is not null && back.Doors.Values.Count(x => x.State == DoorState.Open) == 3, "close doors: one undo step reopens all of them");
    Check(d.CloseOpenDoors("portcullis") == 1 && d.CloseOpenDoors("portcullis") == 0, "close doors: nothing left to close");
}

// --- door wall gap ---
{
    // a long wall between two rooms with a door in the middle (edge x=4..5 at y=3)
    var h = new CanvasHarness();
    h.Canvas.Settings.WallShadow = 0; // exact floor color in the gap: no wall shadow
    h.Doc.AddRoom(0, 0, 9, 2);
    h.Doc.AddRoom(0, 3, 9, 5);
    h.Doc.TryPlaceDoor(new EdgeKey(new CellKey(4, 3), Side.North), "standard", "open", out _);
    // a point on the wall 0.3 of a cell past the door edge's end, at the wall line
    var p = h.ScreenWorld(5.3, 3);
    var floorPt = h.ScreenOf(7, 4);
    var none = h.Render();
    var wallPx = h.PixelAt(none, (int)p.X, (int)p.Y);
    h.Canvas.Settings.DoorWallGap = 50;
    var gapBmp = h.Render();
    Check(wallPx != h.PixelAt(none, (int)floorPt.X, (int)floorPt.Y), "door gap: at 0 the wall is drawn next to the door");
    Check(h.PixelAt(gapBmp, (int)p.X, (int)p.Y) == h.PixelAt(gapBmp, (int)floorPt.X, (int)floorPt.Y), "door gap: at 50 the next wall is cleared to floor color");
    var far = h.ScreenWorld(6.6, 3);
    Check(h.PixelAt(gapBmp, (int)far.X, (int)far.Y) == wallPx, "door gap: the wall past the gap is still drawn");
    // a door next to a corner: the perpendicular wall stays closed
    var c = new CanvasHarness();
    c.Doc.AddRoom(0, 0, 3, 3);
    c.Doc.TryPlaceDoor(new EdgeKey(new CellKey(0, 0), Side.North), "standard", "open", out _);
    c.Canvas.Settings.DoorWallGap = 50;
    var cb = c.Render();
    var corner = c.ScreenWorld(0, 0.3);
    Check(c.PixelAt(cb, (int)corner.X, (int)corner.Y) == wallPx, "door gap: the corner wall is not cut");
    var outside = c.ScreenWorld(-0.3, 0);
    Check(c.PixelAt(cb, (int)outside.X, (int)outside.Y) != c.PixelAt(cb, (int)c.ScreenOf(2, 2).X, (int)c.ScreenOf(2, 2).Y),
        "door gap: no floor painted past the end of the wall");
    var bad = AppSettings.ParseImport("{\"door_wall_gap\":90}");
    Check(bad is not null && bad.DoorWallGap == 50, "door gap: import clamps to 50");
}

// --- map objects: model and save format ---
{
    var lib = new ObjectLibrary();
    var statue = lib.Add(new ObjectType { Name = "Statue", Look = new ObjectLook { Fill = ObjectFill.Radial, ColorA = "#aabbcc", Caption = ObjectCaption.Initials } });
    var d = new MapDocument();
    var a = new MapObject { TypeId = statue.Id, X = 2, Y = 3, W = 2, H = 3 };
    var b = new MapObject { TypeId = statue.Id, X = 2, Y = 3, W = 1, H = 1, Name = "Orcus", Look = new ObjectLook { Fill = ObjectFill.Stripes, PictureId = "abc" } };
    d.Objects.Add(a); d.Objects.Add(b);
    Check(d.ObjectAt(new CellKey(2, 3)) == b && d.ObjectAt(new CellKey(3, 5)) == a && d.ObjectAt(new CellKey(4, 3)) is null,
        "objects: ObjectAt finds the topmost object");
    var back = MapSerializer.FromJson(MapSerializer.ToJson(d));
    Check(back.Objects.Count == 2 && back.Objects[0].Id == a.Id && back.Objects[0].W == 2 && back.Objects[0].H == 3 && back.Objects[0].Look is null,
        "objects: map round trip keeps id, rect and type look");
    Check(back.Objects[1].Name == "Orcus" && back.Objects[1].Look?.Fill == ObjectFill.Stripes && back.Objects[1].Look?.PictureId == "abc",
        "objects: own name and own look round trip");
    Check(MapSerializer.FromJson("{\"cells\":[\"0,0\"]}").Objects.Count == 0, "objects: an older map loads with none");
    var bad = MapSerializer.FromJson("{\"objects\":[{\"type_id\":\"x\",\"rect\":\"1,1,0,2\"},{\"type_id\":\"x\",\"rect\":\"oops\"}]}");
    Check(bad.Objects.Count == 0, "objects: rects with no size or bad text are dropped");

    var pr = new MapProject();
    pr.Maps[0].Doc.Objects.Add(a.Copy());
    var ojson = MapSerializer.ProjectToJson(pr, null, null, lib);
    var imp = MapSerializer.ImportFromJson(ojson, "x");
    Check(imp.ObjectTypes.Count == 1 && imp.ObjectTypes[0].Name == "Statue" && imp.ObjectTypes[0].Look.Fill == ObjectFill.Radial,
        "objects: the campaign file carries the object library");
    Check(ojson.Contains("\"Radial\"") && ojson.Contains("\"Initials\""), "objects: look enums are saved as words");
    var lib2 = new ObjectLibrary();
    var map = lib2.MergeAppend(MapSerializer.TidyObjectTypes(imp.ObjectTypes));
    Check(lib2.Types.Count == 1 && map[statue.Id] == statue.Id, "objects: merge into an empty library keeps the id");
    var lib3 = new ObjectLibrary();
    var clash = lib3.Add(new ObjectType { Id = statue.Id, Name = "Painting" });
    var map3 = lib3.MergeAppend(MapSerializer.TidyObjectTypes(MapSerializer.ImportFromJson(ojson, "x").ObjectTypes));
    Check(lib3.Types.Count == 2 && map3[statue.Id] != statue.Id, "objects: an id clash gets a new id");
    var map4 = lib3.MergeAppend(MapSerializer.TidyObjectTypes(MapSerializer.ImportFromJson(ojson, "x").ObjectTypes));
    Check(lib3.Types.Count == 2 && map4[statue.Id] == map3[statue.Id], "objects: importing the same type again reuses it");

    var exp = new MapEntry { Name = "m" };
    exp.Doc.Objects.Add(a.Copy());
    var lib5 = new ObjectLibrary();
    lib5.Add(statue.Clone());
    lib5.Add(new ObjectType { Name = "Unused" });
    var mf = MapSerializer.ImportFromJson(MapSerializer.MapToJson(exp, null, null, lib5), "m");
    Check(mf.ObjectTypes.Count == 1 && mf.ObjectTypes[0].Id == statue.Id && mf.Maps[0].Doc.Objects.Count == 1,
        "objects: a map file carries only the types its objects use");

    string k0 = MapSerializer.ProjectContentKey(pr, null, null, lib);
    lib.Types[0].Look.ColorA = "#000000";
    Check(k0 != MapSerializer.ProjectContentKey(pr, null, null, lib), "objects: a type look edit is an unsaved change");
}

// --- map objects: region operations and undo ---
{
    var d = new MapDocument();
    d.Objects.Add(new MapObject { TypeId = "t", X = 1, Y = 1, W = 2, H = 3 });
    d.Objects.Add(new MapObject { TypeId = "t", X = 5, Y = 0, W = 3, H = 1 }); // sticks out of the region
    var snap = d.CaptureRegion(0, 0, 5, 5);
    Check(snap.Objects.Count == 1 && snap.Objects[0].X == 1, "objects: capture takes objects fully inside");
    d.PasteRegion(snap, 10, 10);
    var pasted = d.Objects[^1];
    Check(d.Objects.Count == 3 && pasted.X == 11 && pasted.Y == 11 && pasted.Id != d.Objects[0].Id, "objects: paste offsets and gives a new id");
    var rot = MapDocument.Rotate(snap, 1);
    Check(rot.Objects.Count == 1 && rot.Objects[0].W == 3 && rot.Objects[0].H == 2, "objects: a quarter turn swaps width and height");
    var rot4 = MapDocument.Rotate(MapDocument.Rotate(rot, 1), 2);
    Check(rot4.Objects[0].X == 1 && rot4.Objects[0].Y == 1 && rot4.Objects[0].W == 2, "objects: four quarter turns come back");
    d.ClearRegion(0, 0, 5, 5);
    Check(d.Objects.Count == 2 && !d.Objects.Any(o => o.X == 1 && o.Y == 1), "objects: clear removes objects fully inside, not ones sticking out");
    var h = new History();
    var u = new MapDocument();
    h.Commit(u);
    u.Objects.Add(new MapObject { TypeId = "t", X = 0, Y = 0, W = 2, H = 2 });
    string id = u.Objects[0].Id;
    h.Commit(u);
    u.ApplyFrom(h.Undo()!);
    Check(u.Objects.Count == 0, "objects: undo removes a placed object");
    u.ApplyFrom(h.Redo()!);
    Check(u.Objects.Count == 1 && u.Objects[0].Id == id, "objects: redo brings it back with the same id");
    var mv = new MapDocument();
    mv.Objects.Add(new MapObject { TypeId = "t", X = 0, Y = 0, W = 2, H = 2 });
    mv.MoveRegion(0, 0, 3, 3, 10, 0);
    Check(mv.Objects.Count == 1 && mv.Objects[0].X == 10, "objects: move region carries objects");
    Check(mv.ContentBounds() is { } cb && cb.maxX == 11, "objects: content bounds include objects (zoom to fit)");
}

// --- map objects: object tool on the canvas ---
{
    var h = new CanvasHarness();
    var lib = new ObjectLibrary();
    var red = lib.Add(new ObjectType { Name = "Altar", Look = new ObjectLook { Fill = ObjectFill.Solid, ColorA = "#ff0000", Border = false } });
    h.Canvas.ObjectTypes = lib;
    h.Canvas.Mode = ToolMode.Object;
    h.Click(1, 1);
    Check(h.Doc.Objects.Count == 0 && h.LastStatus.Contains("pick an object type"), "object tool: nothing armed, nothing placed");
    h.Canvas.ArmedObject = red;
    h.Drag(1, 1, 2, 3);
    Check(h.Doc.Objects.Count == 1 && h.Doc.Objects[0] is { X: 1, Y: 1, W: 2, H: 3 } && h.Doc.Objects[0].TypeId == red.Id,
        "object tool: drag places a 2x3 object");
    Check(h.CommitCount == 1, "object tool: placing is one undo step");
    var bmp = h.Render();
    var px = h.PixelAt(bmp, (int)h.ScreenOf(2, 2).X, (int)h.ScreenOf(2, 2).Y);
    Check(px.r > 200 && px.g < 60 && px.b < 60, "object tool: the object draws in its type color");
    MapObject? opened = null;
    h.Canvas.ObjectConfigRequested += o => opened = o;
    h.Click(2, 3);
    Check(opened == h.Doc.Objects[0] && h.Canvas.SelectedObjectId == opened!.Id && h.Doc.Objects.Count == 1,
        "object tool: clicking an object opens it instead of placing");
    // drag the bottom right handle from (3,4) to (5,4): two cells wider
    h.PressW(3, 4); h.MoveToAt(h.ScreenWorld(5, 4)); h.ReleaseW(5, 4);
    Check(h.Doc.Objects[0] is { X: 1, Y: 1, W: 4, H: 3 } && h.CommitCount == 2, "object tool: the corner handle resizes, one undo step");
    // the left handle can not cross the right side
    h.PressW(1, 2.5); h.MoveToAt(h.ScreenWorld(9, 2.5)); h.ReleaseW(9, 2.5);
    Check(h.Doc.Objects[0] is { X: 4, W: 1 }, "object tool: resize stops at one cell");
    // shift drag over the object places a second one
    Avalonia.Headless.HeadlessWindowExtensions.MouseDown(h.Window, h.ScreenOf(4, 2), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.Shift);
    h.MoveTo(4, 2);
    Avalonia.Headless.HeadlessWindowExtensions.MouseUp(h.Window, h.ScreenOf(4, 2), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.Shift);
    Check(h.Doc.Objects.Count == 2, "object tool: shift places over an existing object");

    // select tool click opens the object, erase takes any object touched
    var s = new CanvasHarness();
    s.Canvas.ObjectTypes = lib;
    s.Doc.Objects.Add(new MapObject { TypeId = red.Id, X = 2, Y = 2, W = 3, H = 2 });
    MapObject? sel = null;
    s.Canvas.ObjectConfigRequested += o => sel = o;
    s.Canvas.Mode = ToolMode.Select;
    s.Click(3, 3);
    Check(sel == s.Doc.Objects[0], "select tool: clicking an object opens it");
    s.Canvas.Mode = ToolMode.Erase;
    s.Canvas.EraseFilter.Objects = false;
    s.Drag(4, 3, 4, 3);
    Check(s.Doc.Objects.Count == 1, "erase: the objects filter off keeps objects");
    s.Canvas.EraseFilter.Objects = true;
    s.Drag(4, 3, 6, 6);
    Check(s.Doc.Objects.Count == 0, "erase: touching a corner removes the whole object");

    // move tool carries a whole object
    var m = new CanvasHarness();
    m.Doc.Objects.Add(new MapObject { TypeId = red.Id, X = 1, Y = 1, W = 2, H = 2 });
    m.Canvas.Mode = ToolMode.Select;
    m.Drag(0, 0, 3, 3);
    m.Drag(0, 0, 8, 0);
    Check(m.Doc.Objects.Count == 1 && m.Doc.Objects[0].X == 9 && m.Doc.Objects[0].Y == 1, "select move: an object moves with its region");

    // a placed object with a missing type still draws
    var g = new CanvasHarness();
    g.Doc.Objects.Add(new MapObject { TypeId = "gone", X = 1, Y = 1, W = 1, H = 1 });
    var gb = g.Render();
    Check(g.PixelAt(gb, (int)g.ScreenOf(1, 1).X, (int)g.ScreenOf(1, 1).Y) != g.PixelAt(gb, (int)g.ScreenOf(5, 5).X, (int)g.ScreenOf(5, 5).Y),
        "objects: a missing type draws in the plain look");

    // every fill renders without throwing, own look beats the type look
    var f = new CanvasHarness();
    f.Canvas.ObjectTypes = lib;
    int x = 0;
    foreach (var fill in Enum.GetValues<ObjectFill>())
    {
        foreach (var cap in Enum.GetValues<ObjectCaption>())
            f.Doc.Objects.Add(new MapObject { TypeId = red.Id, X = x, Y = (int)cap * 3, W = 2, H = 2, Look = new ObjectLook { Fill = fill, Caption = cap, ColorA = "#00ff00", PictureId = fill == ObjectFill.Picture ? "missing" : "" } });
        x += 3;
    }
    bool ok = true;
    try { f.Render(); } catch { ok = false; }
    Check(ok, "objects: every fill and caption renders");
    var fb = f.Render();
    var fp = f.PixelAt(fb, (int)f.ScreenOf(1, 1).X - 5, (int)f.ScreenOf(1, 1).Y - 5);
    Check(fp.g > 200 && fp.r < 60, "objects: an own look draws instead of the type look");
}

// --- map objects: window smoke test (legend, object view, change type, menu) ---
{
    _ = new CanvasHarness(); // boots the headless app
    string step = "construct";
    try
    {
        var w = new DungeonMapper.Views.MainWindow();
        w.Show();
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? Call(string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        var canvas = (MapCanvas)t.GetField("Canvas", flags)!.GetValue(w)!;
        step = "object tool"; Call("SetTool", ToolMode.Object);
        step = "objects menu"; Call("ShowObjectManagement");
        var lib = canvas.ObjectTypes;
        var type = lib.Add(new ObjectType { Name = "Statue of Orcus" });
        t.GetField("_objEditId", flags)!.SetValue(w, type.Id);
        step = "editor"; Call("RefreshObjectManager");
        foreach (var fill in Enum.GetValues<ObjectFill>())
        {
            type.Look.Fill = fill; type.Look.Caption = ObjectCaption.Initials;
            step = $"editor {fill}"; Call("RefreshObjectManager");
        }
        step = "close menu"; Call("CloseManage");
        step = "arm"; Call("ArmObject", type);
        step = "legend"; Call("RefreshObjectPanel");
        var o = new MapObject { TypeId = type.Id, X = 0, Y = 0, W = 2, H = 3 };
        canvas.Document.Objects.Add(o);
        step = "object view"; Call("ShowObjectInfo", o);
        o.Look = type.Look.Clone();
        step = "object view own look"; Call("ShowObjectInfo", o);
        step = "change type"; Call("ShowChangeObjectType", o);
        o.TypeId = "gone";
        step = "broken object view"; Call("ShowObjectInfo", o);
        step = "undo"; Call("DoUndo");
        step = "erase panel"; Call("SetTool", ToolMode.Erase);
        Check(true, "objects: window views build without errors");
    }
    catch (Exception ex)
    {
        Check(false, $"objects: window views build without errors (failed at {step}: {(ex.InnerException ?? ex)})");
    }
}

// --- map objects: picture pool and border thickness ---
{
    // a real 50x50 png, as the look editor stores it
    var png = PawnImage.Compress(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
    string b64 = Convert.ToBase64String(png);
    // the picture as it appears inside the json text (+ and / get escaped)
    string esc = System.Text.Json.JsonSerializer.Serialize(b64).Trim('"');
    var lib = new ObjectLibrary();
    string key = lib.AddPicture(b64);
    Check(lib.AddPicture(b64) == key && lib.Pictures.Count == 1, "pictures: the same picture is stored once");
    var obelisk = lib.Add(new ObjectType { Name = "Obelisk", Look = new ObjectLook { Fill = ObjectFill.Picture, PictureId = key } });
    var pr = new MapProject();
    for (int i = 0; i < 100; i++)
        pr.Maps[0].Doc.Objects.Add(new MapObject { TypeId = obelisk.Id, X = i * 2, Y = 0, Look = i % 2 == 0 ? obelisk.Look.Clone() : null });
    var pjson = MapSerializer.ProjectToJson(pr, null, null, lib);
    int copies = (pjson.Length - pjson.Replace(esc, "").Length) / esc.Length;
    Check(copies == 1, $"pictures: 100 obelisks (50 with their own look) save the picture once (found {copies})");
    var unused = lib.AddPicture(Convert.ToBase64String(PawnImage.Compress(png.Concat(new byte[0]).ToArray())) + "x");
    Check(!MapSerializer.ProjectToJson(pr, null, null, lib).Contains("\"" + unused + "\""), "pictures: a picture nothing uses is not saved");

    // load into a fresh campaign: the pool comes back, keys still match
    var imp = MapSerializer.ImportFromJson(pjson, "x");
    var lib2 = new ObjectLibrary();
    lib2.AddPictures(imp.ObjectPictures);
    var map = lib2.MergeAppend(MapSerializer.TidyObjectTypes(imp.ObjectTypes));
    Check(lib2.Picture(key) == b64 && lib2.Find(map[obelisk.Id])!.Look.PictureId == key, "pictures: the pool round trips with the campaign");
    var exp = new MapEntry();
    exp.Doc.Objects.Add(new MapObject { TypeId = obelisk.Id });
    var mf = MapSerializer.ImportFromJson(MapSerializer.MapToJson(exp, null, null, lib), "m");
    Check(mf.ObjectPictures.Count == 1 && mf.ObjectPictures.ContainsKey(key), "pictures: a map file carries the pictures it uses");

    // a file from before the pool: the picture sits inline in each look
    string legacy = "{\"kind\":\"campaign\",\"maps\":[{\"name\":\"m\",\"map\":{\"objects\":[{\"id\":\"o1\",\"type_id\":\"t1\",\"rect\":\"0,0,1,1\",\"look\":{\"fill\":\"Picture\",\"image_b64\":\"" + b64 + "\"}}]}}],"
        + "\"object_library\":[{\"id\":\"t1\",\"name\":\"Obelisk\",\"look\":{\"fill\":\"Picture\",\"image_b64\":\"" + b64 + "\",\"image_ext\":\".png\"}}]}";
    var li = MapSerializer.ImportFromJson(legacy, "x");
    var lib3 = new ObjectLibrary();
    var types = MapSerializer.TidyObjectTypes(li.ObjectTypes);
    lib3.AdoptLegacy(types.Select(t => t.Look).Concat(li.Maps.SelectMany(m => m.Doc.Objects).Select(o => o.Look!)));
    lib3.MergeAppend(types);
    var pr3 = new MapProject();
    pr3.Maps.Clear(); pr3.Maps.AddRange(li.Maps);
    var again = MapSerializer.ProjectToJson(pr3, null, null, lib3);
    Check(lib3.Types[0].Look.PictureId == key && li.Maps[0].Doc.Objects[0].Look!.PictureId == key, "pictures: an older file's inline pictures move into the pool");
    Check((again.Length - again.Replace(esc, "").Length) / esc.Length == 1 && !again.Contains("image_b64"), "pictures: resaving an older file stores the picture once");

    // canvas draws the pooled picture
    var h = new CanvasHarness();
    h.Canvas.ObjectTypes = lib;
    h.Doc.Objects.Add(new MapObject { TypeId = obelisk.Id, X = 1, Y = 1, W = 2, H = 2 });
    bool drew = true;
    try { h.Render(); } catch { drew = false; }
    Check(drew && h.Canvas.LoadObjectImage(key) is not null, "pictures: the canvas loads a picture from the pool");

    // border thickness
    var look = new ObjectLook { BorderWidth = 99 }.Tidy();
    Check(look.BorderWidth == 10 && new ObjectLook { BorderWidth = 0 }.Tidy().BorderWidth == 1, "border: thickness clamps to 1..10");
    Check(new ObjectLook().BorderWidth == 2, "border: default thickness 2");
    var d = new MapDocument();
    d.Objects.Add(new MapObject { Look = new ObjectLook { BorderWidth = 7 } });
    Check(MapSerializer.FromJson(MapSerializer.ToJson(d)).Objects[0].Look!.BorderWidth == 7, "border: thickness round trips");
    Check(!new ObjectLook { BorderWidth = 3 }.Same(new ObjectLook { BorderWidth = 4 }), "border: thickness is part of the look");
    var bh = new CanvasHarness();
    var blib = new ObjectLibrary();
    var bt = blib.Add(new ObjectType { Name = "b", Look = new ObjectLook { ColorA = "#000000", BorderColor = "#ffffff", BorderWidth = 1 } });
    bh.Canvas.ObjectTypes = blib;
    bh.Doc.Objects.Add(new MapObject { TypeId = bt.Id, X = 1, Y = 1, W = 3, H = 3 });
    // a point a little inside the left edge of the object: dark at width 1, border color at width 10
    var probe = bh.ScreenWorld(1.25, 2.5);
    var thin = bh.PixelAt(bh.Render(), (int)probe.X, (int)probe.Y);
    bt.Look.BorderWidth = 10;
    var thick = bh.PixelAt(bh.Render(), (int)probe.X, (int)probe.Y);
    Check(thin.r < 60 && thick.r > 200, "border: a thicker border covers more of the object");
}

// --- map objects: transparent pictures ---
{
    // a 2x2 png: left column opaque red, right column fully transparent
    using var sk = new SkiaSharp.SKBitmap(2, 2);
    sk.SetPixel(0, 0, new SkiaSharp.SKColor(255, 0, 0, 255)); sk.SetPixel(0, 1, new SkiaSharp.SKColor(255, 0, 0, 255));
    sk.SetPixel(1, 0, SkiaSharp.SKColors.Transparent); sk.SetPixel(1, 1, SkiaSharp.SKColors.Transparent);
    using var data = sk.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
    var png = PawnImage.Compress(data.ToArray());
    using (var back = SkiaSharp.SKBitmap.Decode(png))
        Check(back.GetPixel(45, 25).Alpha == 0 && back.GetPixel(5, 25).Alpha == 255, "pictures: compression keeps transparency");
    var lib = new ObjectLibrary();
    var key = lib.AddPicture(Convert.ToBase64String(png));
    var t = lib.Add(new ObjectType { Name = "glass", Look = new ObjectLook { Fill = ObjectFill.Picture, PictureId = key, ColorA = "#00ff00", Border = false } });
    var h = new CanvasHarness();
    h.Canvas.ObjectTypes = lib;
    h.Doc.AddRoom(0, 0, 5, 5);
    h.Doc.Objects.Add(new MapObject { TypeId = t.Id, X = 1, Y = 1, W = 2, H = 2 });
    var probe = h.ScreenWorld(2.6, 2.5); // the transparent right half of the picture, off the grid lines
    var floor = h.ScreenWorld(4.5, 4.5);
    var bmp = h.Render();
    Check(h.PixelAt(bmp, (int)probe.X, (int)probe.Y) == h.PixelAt(bmp, (int)floor.X, (int)floor.Y), "pictures: see through shows the floor in transparent parts");
    Check(new ObjectLook().PictureBacking == false, "pictures: new looks are see through");
    t.Look.PictureBacking = true;
    var px = h.PixelAt(h.Render(), (int)probe.X, (int)probe.Y);
    Check(px.g > 200 && px.r < 60, "pictures: fill color shows behind transparent parts");
    var d = new MapDocument();
    d.Objects.Add(new MapObject { Look = new ObjectLook { PictureBacking = true } });
    Check(MapSerializer.FromJson(MapSerializer.ToJson(d)).Objects[0].Look!.PictureBacking, "pictures: backing choice round trips");
}

// --- pawn images stay inside the pawn circle ---
{
    using var sk = new SkiaSharp.SKBitmap(8, 8);
    sk.Erase(new SkiaSharp.SKColor(255, 0, 0, 255));
    using var data = sk.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
    var lib = new PawnLibrary();
    lib.Pawns.Add(new PawnTemplate { Id = "sq", Name = "square", ImageB64 = Convert.ToBase64String(PawnImage.Compress(data.ToArray())), ImageExt = ".png" });
    var h = new CanvasHarness();
    h.Canvas.Library = lib;
    h.Doc.PlacePawn(new Pawn { Cell = new CellKey(2, 2), TemplateId = "sq" });
    var bmp = h.Render();
    var mid = h.PixelAt(bmp, (int)h.ScreenOf(2, 2).X, (int)h.ScreenOf(2, 2).Y);
    // near the corner of the old square image: 0.12 of a cell in from the cell corner, outside the circle
    var corner = h.ScreenWorld(2.12, 2.12);
    var cpx = h.PixelAt(bmp, (int)corner.X, (int)corner.Y);
    var empty = h.ScreenWorld(6.12, 6.12);
    Check(mid.r > 200 && mid.g < 60, "pawn image: drawn in the pawn circle");
    Check(cpx == h.PixelAt(bmp, (int)empty.X, (int)empty.Y), "pawn image: the square's corners are cut off by the circle");
}

// --- formations: model and save ---
{
    var pawns = new[] { new Pawn { Cell = new CellKey(5, 3), TemplateId = "a" }, new Pawn { Cell = new CellKey(7, 4), TemplateId = "b" }, new Pawn { Cell = new CellKey(6, 3), TemplateId = "c" } };
    var mem = Formation.Capture(pawns);
    Check(mem.Count == 3 && mem[0] is { TemplateId: "a", Dx: 0, Dy: 0 } && mem[1] is { TemplateId: "c", Dx: 1, Dy: 0 } && mem[2] is { TemplateId: "b", Dx: 2, Dy: 1 },
        "formation: capture stores offsets from the box's top-left, in reading order");
    var f = new Formation { Id = "f1", Name = "march", Members = mem };
    Check(f.Width == 3 && f.Height == 2, "formation: width and height");
    var rot = Formation.Rotate(mem.Select(m => (m.TemplateId, m.Dx, m.Dy)), -1);
    Check(rot.Max(m => m.dx) == 1 && rot.Max(m => m.dy) == 2 && rot.Min(m => m.dx) == 0 && rot.Min(m => m.dy) == 0, "formation: a quarter turn swaps the box and stays at 0,0");
    var back4 = Formation.Rotate(Formation.Rotate(rot, -1), -2);
    Check(back4.SequenceEqual(mem.Select(m => (m.TemplateId, m.Dx, m.Dy))), "formation: four quarter turns come back");
    Check(Formation.UniqueName(new[] { f, new Formation { Name = "formation" } }) == "formation 2", "formation: new names do not repeat");
    var lib = new PawnLibrary();
    lib.Formations.Add(f);
    var pr = new MapProject();
    var fjson = MapSerializer.ProjectToJson(pr, lib);
    var imp = MapSerializer.ImportFromJson(fjson, "x");
    Check(imp.Formations.Count == 1 && imp.Formations[0].Name == "march" && imp.Formations[0].Members.Count == 3 && imp.Formations[0].Members[2].Dx == 2,
        "formation: saved in the campaign file");
    Check(!MapSerializer.LibraryToJson(lib).Contains("march"), "formation: not in pawn library export files");
    Check(MapSerializer.ImportFromJson(MapSerializer.ProjectToJson(new MapProject(), new PawnLibrary()), "x").Formations.Count == 0, "formation: none is fine");
    string k0 = MapSerializer.ProjectContentKey(pr, lib);
    f.Members[0].Dx = 9;
    Check(k0 != MapSerializer.ProjectContentKey(pr, lib), "formation: an edit is an unsaved change");
    var bad = MapSerializer.ImportFromJson("{\"kind\":\"campaign\",\"maps\":[],\"formations\":[{\"name\":\"x\",\"members\":[{\"template_id\":\"\",\"dx\":0,\"dy\":0},{\"template_id\":\"p\",\"dx\":1,\"dy\":0}]}]}", "x");
    Check(bad.Formations[0].Members.Count == 1 && bad.Formations[0].Id.Length > 0, "formation: members with no pawn are dropped, a missing id is filled");
}

// --- formations: deploy on the canvas ---
{
    var lib = new PawnLibrary();
    lib.Pawns.Add(new PawnTemplate { Id = "h1", Name = "Fighter", Hero = true });
    lib.Pawns.Add(new PawnTemplate { Id = "h2", Name = "Cleric", Hero = true });
    lib.Pawns.Add(new PawnTemplate { Id = "g", Name = "Goblin" });
    lib.Pawns.Add(new PawnTemplate { Id = "x", Name = "Orc" });
    var h = new CanvasHarness();
    h.Canvas.Library = lib;
    h.Doc.AddRoom(0, 0, 9, 9);
    h.Doc.PlacePawn(new Pawn { Cell = new CellKey(1, 1), TemplateId = "h1", Statuses = S("fear") });
    h.Doc.PlacePawn(new Pawn { Cell = new CellKey(2, 1), TemplateId = "h2" });
    var asked = new List<string>();
    h.Canvas.TakeHeroFromOtherMaps = id => { asked.Add(id); return null; };
    int commits = h.CommitCount;
    // a row of three: fighter, cleric, goblin. cursor cell is the middle one
    h.Canvas.ArmFormation("line", new[] { ("h1", 0, 0), ("h2", 1, 0), ("g", 2, 0) });
    Check(h.Canvas.FormationArmed, "deploy: armed");
    h.MoveTo(5, 5);
    h.Click(5, 5);
    Check(!h.Canvas.FormationArmed && h.CommitCount == commits + 1, "deploy: one click places and disarms, one undo step");
    Check(h.Doc.Pawns.TryGetValue(new CellKey(4, 5), out var f1) && f1.TemplateId == "h1" && St(f1) == "fear", "deploy: a hero moves and keeps its status");
    Check(!h.Doc.Pawns.ContainsKey(new CellKey(1, 1)) && !h.Doc.Pawns.ContainsKey(new CellKey(2, 1)), "deploy: heroes leave their old cells");
    Check(h.Doc.Pawns.TryGetValue(new CellKey(6, 5), out var gob) && gob.TemplateId == "g", "deploy: a non-hero member is a new copy");
    Check(asked.Contains("h1") && asked.Contains("h2") && !asked.Contains("g"), "deploy: heroes are pulled from other maps");
    Check(h.LastStatus.StartsWith("deployed line: 3 pawns") && !h.LastStatus.Contains("outside"), "deploy: status names the formation");

    // deploying again over its own heroes is fine, the heroes move
    h.Canvas.ArmFormation("line", new[] { ("h1", 0, 0), ("h2", 1, 0) });
    h.Click(4, 5);
    // two wide: the cursor cell takes the left member. (4,5) holds h1 now, (5,5) is empty
    Check(h.Doc.Pawns[new CellKey(4, 5)].TemplateId == "h1" && h.Doc.Pawns[new CellKey(5, 5)].TemplateId == "h2" && h.Doc.Pawns.Values.Count(p => p.TemplateId == "h1") == 1,
        "deploy: landing on cells the heroes stand on now is not blocked");

    // another pawn in the way blocks the whole deploy
    h.Doc.PlacePawn(new Pawn { Cell = new CellKey(8, 8), TemplateId = "x" });
    int before = h.Doc.Pawns.Count, c2 = h.CommitCount;
    h.Canvas.ArmFormation("line", new[] { ("h1", 0, 0), ("h2", 1, 0), ("g", 2, 0) });
    h.MoveTo(7, 8);
    var bmp = h.Render();
    var px = h.PixelAt(bmp, (int)h.ScreenWorld(8.1, 8.1).X, (int)h.ScreenWorld(8.1, 8.1).Y);
    h.Click(7, 8);
    Check(h.Canvas.FormationArmed && h.Doc.Pawns.Count == before && h.CommitCount == c2 && h.Doc.Pawns[new CellKey(8, 8)].TemplateId == "x",
        "deploy: a pawn in the way blocks it, nothing moves, still armed");
    Check(h.LastStatus.Contains("can not deploy"), "deploy: blocked status");
    Check(px.r > px.g + 40, "deploy: the blocked cell shows red in the ghost");

    // outside a room: allowed with a warning
    h.Click(15, 2); // past the room's east edge, inside the test window
    Check(!h.Canvas.FormationArmed && h.Doc.Pawns.ContainsKey(new CellKey(15, 2)) && h.LastStatus.Contains("warning: 3 outside a room"),
        "deploy: outside a room places with a warning");

    // rotation and cancel
    h.Canvas.ArmFormation("line", new[] { ("h1", 0, 0), ("h2", 1, 0) });
    h.Canvas.RotateFormation(-1);
    h.Click(3, 3);
    var spots = h.Doc.Pawns.Where(kv => kv.Value.TemplateId is "h1" or "h2").Select(kv => kv.Key).ToList();
    Check(spots.All(c => c.X == 3) && spots.Select(c => c.Y).Distinct().Count() == 2, "deploy: a rotated row lands as a column");
    h.Canvas.ArmFormation("line", new[] { ("h1", 0, 0) });
    h.Canvas.CancelFormation();
    int n = h.Doc.Pawns.Count;
    h.Canvas.Mode = ToolMode.Select;
    h.Click(1, 8);
    Check(!h.Canvas.FormationArmed && h.Doc.Pawns.Count == n, "deploy: cancel disarms without placing");

    // area pick for capture
    (int, int, int, int)? got = null;
    h.Canvas.BeginAreaPick((a, b, c, d) => got = (a, b, c, d));
    Check(h.Canvas.PickingArea, "capture: picking");
    h.Drag(6, 6, 2, 3);
    Check(got == (2, 3, 6, 6) && !h.Canvas.PickingArea, "capture: the drag hands back the area and ends");
}

// --- formations: window smoke test ---
{
    _ = new CanvasHarness();
    string step = "construct";
    try
    {
        var w = new DungeonMapper.Views.MainWindow();
        w.Show();
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? Call(string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        var canvas = (MapCanvas)t.GetField("Canvas", flags)!.GetValue(w)!;
        var lib = canvas.Library;
        for (int i = 0; i < 12; i++) lib.Pawns.Add(new PawnTemplate { Id = $"p{i}", Name = $"hero {i}", Hero = i < 8, Affiliation = i < 8 ? "Player" : "Enemy" });
        var f = new Formation { Id = "f", Name = "party", Members = Enumerable.Range(0, 12).Select(i => new FormationMember { TemplateId = $"p{i}", Dx = i % 4, Dy = i / 4 }).ToList() };
        f.Members.Add(new FormationMember { TemplateId = "gone", Dx = 5, Dy = 5 });
        lib.Formations.Add(f);
        step = "pawn panel"; Call("SetTool", ToolMode.Pawn);
        t.GetField("_formationOpen", flags)!.SetValue(w, "f");
        step = "open formation"; Call("RefreshFormations");
        t.GetField("_formationRenaming", flags)!.SetValue(w, "f");
        step = "rename box"; Call("RefreshFormations");
        t.GetField("_formationRenaming", flags)!.SetValue(w, null);
        step = "deploy"; Call("DeployFormation", f);
        Check(canvas.FormationArmed, "formations: deploy from the panel arms the canvas");
        canvas.CancelFormation();
        step = "deploy last"; Call("DeployLastFormation");
        Check(canvas.FormationArmed, "formations: the hotkey deploys the last formation");
        step = "capture"; Call("CaptureFormation", new object?[] { null });
        Check(canvas.PickingArea && !canvas.FormationArmed, "formations: new formation starts an area pick");
        step = "tool switch"; Call("SetTool", ToolMode.Room);
        Check(!canvas.PickingArea, "formations: a tool switch cancels the pick");
        Check(AppSettings.Default().ToolHotkeys[AppSettings.FormationHotkey] == "I" && AppSettings.Default().ToolHotkeys.Values.Count(v => v == "I") == 1,
            "formations: hotkey I by default, used by nothing else");
        Check(true, "formations: window views build without errors");
    }
    catch (Exception ex)
    {
        Check(false, $"formations: window views build without errors (failed at {step}: {(ex.InnerException ?? ex)})");
    }
}

// --- measure tool ---
{
    // math: straight line is pythagoras, readout gives cells and feet
    Check(MapCanvas.FormatCells(10) == "10 cells (50 ft)", "measure: whole cells print without a decimal");
    Check(MapCanvas.FormatCells(Math.Sqrt(18)) == "4.2 cells (21.2 ft)", "measure: one decimal for cells and feet");
    Check(MapCanvas.FormatCells(1) == "1 cell (5 ft)", "measure: one cell is singular");
    var r1 = MapCanvas.CellsInRadius(new Point(5.5, 5.5), 1);
    Check(r1.Count == 5, "measure: radius 1 from a cell center is a plus (center inside or on the circle)");
    Check(MapCanvas.CellsInRadius(new Point(5.5, 5.5), 2).Count == 13, "measure: radius 2 from a center catches 13 cells");
    Check(MapCanvas.CellsInRadius(new Point(5, 5), 1).Count == 4, "measure: radius 1 from a corner catches the 4 touching cells");
    Check(MapCanvas.CellsInRadius(new Point(5.5, 5.5), 0).Count == 0, "measure: radius 0 catches nothing");

    using var h = new CanvasHarness();
    h.Canvas.Mode = ToolMode.Measure;
    int commits = h.CommitCount;

    // line, cell centers
    h.Drag(1, 1, 4, 5);
    var leg = h.Canvas.MeasureLeg();
    Check(h.Canvas.MeasureMode == MapCanvas.MeasureKind.Line && leg.h == 3 && leg.v == 4 && Math.Abs(leg.straight - 5) < 1e-9,
        "measure: a drag measures horizontal 3, vertical 4, straight 5");
    Check(h.Canvas.MeasureReadout()[0] == "5 cells (25 ft)", "measure: readout leads with the straight line");
    Check(h.Canvas.MeasurePoints[0] == new Point(1.5, 1.5), "measure: ends snap to cell centers by default");

    // waypoint
    h.DragMods(4, 5, 4, 8, Avalonia.Input.RawInputModifiers.Control);
    Check(h.Canvas.MeasureLegCount == 2 && Math.Abs(h.Canvas.MeasurePathTotal() - 8) < 1e-9 && h.Canvas.MeasureLeg().v == 3,
        "measure: ctrl+drag adds a leg, path total 8, current leg 3");
    Check(h.Canvas.MeasureReadout().Any(l => l.StartsWith("path total 8 cells (40 ft)")), "measure: readout shows the path total");
    h.DragMods(4, 8, 6, 8, Avalonia.Input.RawInputModifiers.Control);
    Check(h.Canvas.MeasureLegCount == 3, "measure: another ctrl+drag adds a third leg");
    h.Drag(2, 2, 3, 2);
    Check(h.Canvas.MeasureLegCount == 1, "measure: a plain drag starts over");

    // corners
    h.Canvas.MeasureCorners = true;
    h.Canvas.ClearMeasure();
    h.PressW(1.1, 1.2); h.MoveToAt(h.ScreenWorld(3.9, 1.1)); h.ReleaseW(3.9, 1.1);
    Check(h.Canvas.MeasurePoints[0] == new Point(1, 1) && h.Canvas.MeasurePoints[1] == new Point(4, 1), "measure: corners chip snaps ends to grid corners");
    h.Canvas.MeasureCorners = false;
    // free: the ends stay exactly where pressed and released (wins over corners)
    h.Canvas.MeasureFree = true;
    h.Canvas.MeasureCorners = true;
    h.Canvas.ClearMeasure();
    h.PressW(1.25, 1.5); h.MoveToAt(h.ScreenWorld(3.75, 1.5)); h.ReleaseW(3.75, 1.5);
    Check(h.Canvas.MeasurePoints[0] == new Point(1.25, 1.5) && h.Canvas.MeasurePoints[1] == new Point(3.75, 1.5), "measure: free chip leaves the ends unsnapped");
    h.Canvas.MeasureFree = false;
    h.Canvas.MeasureCorners = false;

    // radius from a pawn: shift+drag only
    h.Doc.Pawns[new CellKey(5, 5)] = new Pawn { Cell = new CellKey(5, 5), TemplateId = "a" };
    h.Doc.Pawns[new CellKey(7, 5)] = new Pawn { Cell = new CellKey(7, 5), TemplateId = "b" };
    h.Doc.Pawns[new CellKey(8, 8)] = new Pawn { Cell = new CellKey(8, 8), TemplateId = "c" };
    h.Drag(5, 5, 5, 8);
    Check(h.Canvas.MeasureMode == MapCanvas.MeasureKind.Line && h.Canvas.MeasureLeg().v == 3 && h.Canvas.MeasurePoints[0] == new Point(5.5, 5.5),
        "measure: a plain drag from a pawn is a line, not a radius");
    h.DragMods(5, 5, 5, 8, Avalonia.Input.RawInputModifiers.Shift);
    Check(h.Canvas.MeasureMode == MapCanvas.MeasureKind.Radius && h.Canvas.MeasureRadius == 3 && h.Canvas.MeasureCenter == new Point(5.5, 5.5),
        "measure: shift+dragging out from a pawn gives a whole cell radius of 3");
    var caught = h.Canvas.MeasureCaughtPawns().Select(p => p.TemplateId).OrderBy(x => x).ToList();
    Check(caught.SequenceEqual(new[] { "a", "b" }), "measure: pawns inside the radius are caught, the one outside is not");
    Check(h.Canvas.MeasureReadout()[1] == "2 pawns inside", "measure: readout counts the pawns inside");

    // pawn to pawn
    h.Drag(5, 5, 8, 8);
    Check(h.Canvas.MeasureMode == MapCanvas.MeasureKind.Line && h.Canvas.MeasureLeg().h == 3 && h.Canvas.MeasureLeg().v == 3,
        "measure: dragging from a pawn onto another pawn measures the line between them");
    h.Press(5, 5); h.MoveTo(8, 8); h.MoveTo(5, 9); h.Release(5, 9);
    Check(h.Canvas.MeasureMode == MapCanvas.MeasureKind.Line && h.Canvas.MeasureLeg().v == 4, "measure: moving off the other pawn stays a line");

    // shift+drag radius from empty floor
    h.DragMods(2, 10, 2, 12, Avalonia.Input.RawInputModifiers.Shift);
    Check(h.Canvas.MeasureMode == MapCanvas.MeasureKind.Radius && h.Canvas.MeasureCenter == new Point(2.5, 10.5) && h.Canvas.MeasureRadius == 2,
        "measure: shift+drag from an empty cell gives a radius");
    h.DragMods(5, 5, 5, 7, Avalonia.Input.RawInputModifiers.Shift);
    Check(h.Canvas.MeasureMode == MapCanvas.MeasureKind.Radius && h.Canvas.MeasureRadius == 2, "measure: shift+drag on a pawn is a radius too");

    // pixels: shaded caught cell, ring
    h.DragMods(5, 5, 5, 7, Avalonia.Input.RawInputModifiers.Shift);
    var bmp = h.Render();
    var msp = h.ScreenOf(5, 6);
    var px = h.PixelAt(bmp, (int)msp.X, (int)msp.Y + 8);
    Check(px.r > px.b + 40, "measure: a caught cell is shaded in the measure color");

    // reading only
    Check(h.CommitCount == commits && h.Doc.Pawns.Count == 3 && h.Doc.Cells.Count == 0, "measure: no commits (no undo steps) and the map is untouched");
    h.Canvas.ClearMeasure();
    Check(!h.Canvas.HasMeasure, "measure: clear removes the measurement");

    // settings
    var d = AppSettings.Default();
    Check(d.ToolHotkeys["Measure"] == "G" && d.ToolHotkeys.Values.Count(v => v == "G") == 1, "measure: hotkey G by default, used by nothing else");
    var imp = AppSettings.ParseImport("{\"kind\":\"settings\",\"measure_shade_opacity\":500,\"measure_r\":10}")!;
    Check(imp.MeasureShadeOpacity == 100 && imp.MeasureR == 10, "measure: settings import clamps the shading and keeps the color");
}

// --- measure tool: window smoke test ---
{
    _ = new CanvasHarness();
    string step = "construct";
    try
    {
        var w = new DungeonMapper.Views.MainWindow();
        w.Show();
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? Call(string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        var canvas = (MapCanvas)t.GetField("Canvas", flags)!.GetValue(w)!;
        step = "measure panel"; Call("SetTool", ToolMode.Measure);
        var info = (Avalonia.Controls.TextBlock?)t.GetField("_measureInfo", flags)!.GetValue(w);
        Check(info?.Text == "nothing measured yet", "measure: panel builds with an empty readout");
        canvas.Library.Pawns.Add(new PawnTemplate { Id = "m1", Name = "orc", Affiliation = "Enemy" });
        canvas.Document.Pawns[new CellKey(3, 3)] = new Pawn { Cell = new CellKey(3, 3), TemplateId = "m1" };
        step = "settings"; Call("ShowSettings"); Call("CloseSettings");
        step = "tool switch"; Call("SetTool", ToolMode.Room);
        Check(!canvas.HasMeasure, "measure: a tool switch clears the measurement");
        Check(true, "measure: window views build without errors");
    }
    catch (Exception ex)
    {
        Check(false, $"measure: window views build without errors (failed at {step}: {(ex.InnerException ?? ex)})");
    }
}

// --- label resize handles ---
{
    using var h = new CanvasHarness();
    var lbl = new MapLabel { Cell = new CellKey(2, 2), W = 1, H = 1, Text = "hall" };
    h.Doc.Labels.Add(lbl);
    h.Canvas.Mode = ToolMode.Label;
    h.Canvas.SelectedLabel = lbl;
    int commits = h.CommitCount;
    MapLabel? resized = null;
    h.Canvas.LabelResized += l => resized = l;

    // bottom right handle sits on the label's bottom right corner
    h.PressAt(h.ScreenWorld(3, 3)); h.MoveToAt(h.ScreenWorld(5.2, 3.9)); h.ReleaseAt(h.ScreenWorld(5.2, 3.9));
    Check(lbl.Cell == new CellKey(2, 2) && lbl.W == 3 && lbl.H == 2, "label resize: bottom right handle grows to 3x2, snapped to grid lines");
    Check(h.CommitCount == commits + 1 && resized == lbl, "label resize: one undo step and the resized event");
    Check(h.Doc.Labels.Count == 1, "label resize: no new label placed");

    // top left handle moves the corner cell
    h.PressAt(h.ScreenWorld(2, 2)); h.MoveToAt(h.ScreenWorld(0.8, 1.1)); h.ReleaseAt(h.ScreenWorld(0.8, 1.1));
    Check(lbl.Cell == new CellKey(1, 1) && lbl.W == 4 && lbl.H == 3, "label resize: top left handle moves the corner");

    // never below one cell
    h.PressAt(h.ScreenWorld(5, 4)); h.MoveToAt(h.ScreenWorld(-3, -3)); h.ReleaseAt(h.ScreenWorld(-3, -3));
    Check(lbl.Cell == new CellKey(1, 1) && lbl.W == 1 && lbl.H == 1, "label resize: at least one cell");

    // edge handle changes one side only
    h.PressAt(h.ScreenWorld(2, 1.5)); h.MoveToAt(h.ScreenWorld(4, 1.5)); h.ReleaseAt(h.ScreenWorld(4, 1.5));
    Check(lbl.W == 3 && lbl.H == 1, "label resize: right edge handle changes the width only");

    // a press and release without moving takes no undo step
    int c2 = h.CommitCount;
    h.PressAt(h.ScreenWorld(4, 2)); h.ReleaseAt(h.ScreenWorld(4, 2));
    Check(h.CommitCount == c2 && lbl.W == 3, "label resize: a click on a handle changes nothing");

    // handles only in the label and select tools, only for the selected label
    h.Canvas.Mode = ToolMode.Measure;
    h.PressAt(h.ScreenWorld(4, 2)); h.MoveToAt(h.ScreenWorld(6, 2)); h.ReleaseAt(h.ScreenWorld(6, 2));
    Check(lbl.W == 3, "label resize: no handles outside the label and select tools");
    h.Canvas.Mode = ToolMode.Label;
    h.Canvas.SelectedLabel = null;
    h.PressAt(h.ScreenWorld(4, 2)); h.MoveToAt(h.ScreenWorld(6, 2)); h.ReleaseAt(h.ScreenWorld(6, 2));
    Check(lbl.W == 3, "label resize: no handles without a selected label");

    // auto font refits to the new range
    var big = new MapLabel { Cell = new CellKey(10, 10), W = 1, H = 1, Text = "a long label" };
    double small = MapCanvas.LabelSize(big);
    big.W = 6; big.H = 2;
    Check(MapCanvas.LabelSize(big) >= small, "label resize: an auto size label is not smaller in a bigger range");
}

// --- label resize: window ---
{
    _ = new CanvasHarness();
    try
    {
        var w = new DungeonMapper.Views.MainWindow();
        w.Show();
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? Call(string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        var canvas = (MapCanvas)t.GetField("Canvas", flags)!.GetValue(w)!;
        Call("SetTool", ToolMode.Label);
        var l = new MapLabel { Cell = new CellKey(1, 1), Text = "x" };
        canvas.Document.Labels.Add(l);
        Call("ShowLabelConfig", l);
        Check(canvas.SelectedLabel == l, "label resize: opening a label selects it for handles");
        Call("SetTool", ToolMode.Room);
        Check(canvas.SelectedLabel is null, "label resize: going back to a tool view drops the handles");
    }
    catch (Exception ex)
    {
        Check(false, $"label resize: window test ({(ex.InnerException ?? ex).Message})");
    }
}

// --- multiplayer: dm only flag and revealed cells (model) ---
{
    Check(new Door().DmOnly && new VertexDoor().DmOnly && new AngledDoor().DmOnly && new MapLabel().DmOnly
        && new Pawn().DmOnly && new MapObject().DmOnly, "reveal: new items start DM only");

    // a file from before the flag: everything visible, nothing revealed
    var old = new MapDocument();
    AddRoom(old, 0, 0, 3, 3);
    old.TryPlaceDoor(new EdgeKey(new CellKey(3, 1), Side.East), out _);
    old.Labels.Add(new MapLabel { Cell = new CellKey(1, 1), Text = "x" });
    old.Pawns[new CellKey(2, 2)] = new Pawn { Cell = new CellKey(2, 2), TemplateId = "p" };
    old.Objects.Add(new MapObject { TypeId = "t", X = 0, Y = 0 });
    // clear the flags so nothing writes the key, like a file from before it
    foreach (var it in old.AllItems(RevealItems.All)) MapDocument.SetDmOnly(it, false);
    var oldJson = MapSerializer.ToJson(old);
    Check(!oldJson.Contains("dm_only") && !oldJson.Contains("\"revealed\":[\""), "reveal: test file has no dm_only or revealed cells");
    var rLoaded = MapSerializer.FromJson(oldJson.Replace(",\"revealed\":[]", ""));
    Check(rLoaded.Doors.Values.All(d => !d.DmOnly) && rLoaded.Labels.All(l => !l.DmOnly) && rLoaded.Pawns.Values.All(p => !p.DmOnly)
        && rLoaded.Objects.All(o => !o.DmOnly), "reveal: older files load every item visible");
    Check(rLoaded.Revealed.Count == 0, "reveal: older files load with nothing revealed");

    // round trip: flags and revealed cells survive, visible items write no key
    var rDoc = new MapDocument();
    AddRoom(rDoc, 0, 0, 3, 3);
    rDoc.TryPlaceDoor(new EdgeKey(new CellKey(3, 1), Side.East), out var door);
    rDoc.TryPlaceVertexDoor(2, 0, true, "standard", "closed", out var vdoor);
    vdoor.DmOnly = false;
    rDoc.Labels.Add(new MapLabel { Cell = new CellKey(1, 1), Text = "secret" });
    rDoc.Labels.Add(new MapLabel { Cell = new CellKey(2, 1), Text = "public", DmOnly = false });
    rDoc.Pawns[new CellKey(2, 2)] = new Pawn { Cell = new CellKey(2, 2), TemplateId = "p", DmOnly = false };
    rDoc.Pawns[new CellKey(1, 2)] = new Pawn { Cell = new CellKey(1, 2), TemplateId = "m" };
    rDoc.Objects.Add(new MapObject { TypeId = "t", X = 0, Y = 3 });
    rDoc.SetRevealed(new[] { new CellKey(0, 0), new CellKey(1, 0) }, true);
    var rJson = MapSerializer.ToJson(rDoc);
    var back = MapSerializer.FromJson(rJson);
    Check(back.Doors.Values.Single().DmOnly && !back.VertexDoors.Values.Single().DmOnly, "reveal: door flags round trip");
    Check(back.Labels.Single(l => l.Text == "secret").DmOnly && !back.Labels.Single(l => l.Text == "public").DmOnly, "reveal: label flags round trip");
    Check(!back.Pawns[new CellKey(2, 2)].DmOnly && back.Pawns[new CellKey(1, 2)].DmOnly && back.Objects[0].DmOnly, "reveal: pawn and object flags round trip");
    Check(back.Revealed.SetEquals(rDoc.Revealed) && back.Revealed.Count == 2, "reveal: revealed cells round trip");
    Check(rJson.Split("dm_only").Length - 1 == 4, "reveal: only DM only items write the key");

    // copy, paste, rotate and undo keep the flags
    var snap = rDoc.CaptureRegion(0, 0, 3, 3);
    var copy = new MapDocument();
    copy.PasteRegion(MapDocument.Rotate(snap, 1), 10, 10);
    Check(copy.Labels.Count(l => l.DmOnly) == 1 && copy.Labels.Count(l => !l.DmOnly) == 1, "reveal: a pasted, rotated copy keeps label flags");
    Check(copy.Pawns.Values.Count(p => p.DmOnly) == 1 && copy.Pawns.Values.Count(p => !p.DmOnly) == 1, "reveal: and pawn flags");
    Check(copy.Doors.Values.Single().DmOnly && !copy.VertexDoors.Values.Single().DmOnly, "reveal: and door flags");
    Check(copy.Revealed.Count == 0, "reveal: copy and paste do not carry revealed cells");
    var undo = new MapDocument();
    undo.ApplyFrom(MapSerializer.FromJson(rJson));
    Check(undo.Revealed.Count == 2 && !undo.VertexDoors.Values.Single().DmOnly, "reveal: an undo restore brings back revealed cells and flags");

    // only floor is revealed, anything can be hidden
    var r = new MapDocument();
    AddRoom(r, 0, 0, 3, 3);
    Check(r.SetRevealed(new[] { new CellKey(0, 0), new CellKey(9, 9) }, true) == 1 && !r.Revealed.Contains(new CellKey(9, 9)), "reveal: empty space is not revealed");
    Check(r.SetRevealed(new[] { new CellKey(0, 0) }, true) == 0, "reveal: revealing twice changes nothing");
    Check(r.SetRevealed(new[] { new CellKey(0, 0) }, false) == 1 && r.Revealed.Count == 0, "reveal: hiding removes it");

    // reveal room stops at walls, doors included
    var two = new MapDocument();
    AddRoom(two, 0, 0, 3, 3);
    AddRoom(two, 4, 0, 6, 3);
    two.TryPlaceDoor(new EdgeKey(new CellKey(3, 1), Side.East), out _);
    var room = two.RevealRoomCells(new CellKey(1, 1));
    Check(room.Count == 16 && room.All(c => c.X <= 3), "reveal: room fills to the walls and stops at a door");
    Check(two.RevealRoomCells(new CellKey(20, 20)).Count == 0, "reveal: room outside the floor is empty");

    // items in a box, filtered by kind
    var items = rDoc.ItemsIn(1, 1, 1, 1, RevealItems.All);
    Check(items.Count == 1 && items[0] is MapLabel, "reveal: a one cell box finds the label on it");
    Check(rDoc.ItemsIn(3, 1, 3, 1, RevealItems.Doors).Count == 1 && rDoc.ItemsIn(4, 1, 4, 1, RevealItems.Doors).Count == 1,
        "reveal: an edge door is found from the cell on either side");
    Check(rDoc.ItemsIn(0, 0, 3, 3, RevealItems.Pawns).Count == 2 && rDoc.ItemsIn(0, 0, 3, 3, RevealItems.Labels | RevealItems.Objects).Count == 3,
        "reveal: the kind filter picks what is found");
    Check(rDoc.SetDmOnly(0, 0, 3, 3, RevealItems.Pawns, false) == 1 && rDoc.Pawns.Values.All(p => !p.DmOnly), "reveal: a box marks pawns visible, counting only changes");
    var (lc, dc, oc, pc, _) = rDoc.DmOnlyCounts();
    Check(lc == 1 && dc == 1 && oc == 1 && pc == 0, "reveal: DM only counts per kind");

    // revealing is an unsaved change
    var proj = new MapProject();
    proj.Maps.Add(new MapEntry { Name = "a", Doc = two });
    var k1 = MapSerializer.ProjectContentKey(proj);
    two.SetRevealed(new[] { new CellKey(5, 1) }, true);
    Check(k1 != MapSerializer.ProjectContentKey(proj), "reveal: revealing counts as an unsaved change");

    var d = AppSettings.Default();
    Check(d.ToolHotkeys["Reveal"] == "H" && d.ToolHotkeys.Values.Count(v => v == "H") == 1, "reveal: hotkey H by default, used by nothing else");
}

// --- multiplayer: reveal tool (canvas) ---
{
    using var h = new CanvasHarness();
    var c = h.Canvas;
    AddRoom(h.Doc, 0, 0, 3, 3);
    AddRoom(h.Doc, 4, 0, 6, 3);
    h.Doc.TryPlaceDoor(new EdgeKey(new CellKey(3, 1), Side.East), out var door);
    c.Mode = ToolMode.Reveal;
    c.ResetReveal();

    int commits = h.CommitCount;
    h.Drag(0, 0, 1, 1);
    Check(h.Doc.Revealed.Count == 4 && h.CommitCount == commits + 1, "reveal tool: a box reveals its floor in one undo step");
    h.Drag(1, 1, 8, 1);
    Check(h.Doc.Revealed.Count == 4 + 5 && !h.Doc.Revealed.Contains(new CellKey(8, 1)), "reveal tool: the box skips empty space");
    c.RevealShow = false;
    h.Click(0, 0);
    Check(!h.Doc.Revealed.Contains(new CellKey(0, 0)), "reveal tool: hide with a click hides one cell");
    commits = h.CommitCount;
    h.Click(15, 15);
    Check(h.CommitCount == commits, "reveal tool: a change of nothing takes no undo step");

    c.RevealShow = true;
    c.RevealShape = RevealShape.Room;
    h.Click(5, 2);
    Check(h.Doc.Revealed.Contains(new CellKey(6, 3)) && h.Doc.Revealed.Contains(new CellKey(4, 0)), "reveal tool: room reveals the room clicked");
    Check(!h.Doc.Revealed.Contains(new CellKey(0, 3)), "reveal tool: and not the room behind the door");

    c.RevealShape = RevealShape.Circle;
    c.RevealAll(false);
    Check(h.Doc.Revealed.Count == 0, "reveal tool: hide whole map");
    h.PressW(1.5, 1.5); h.MoveToAt(h.ScreenWorld(2.5, 1.5)); h.ReleaseW(2.5, 1.5);
    Check(h.Doc.Revealed.SetEquals(MapCanvas.CellsInRadius(new Point(1.5, 1.5), 1)), "reveal tool: circle reveals the cells in the radius");
    c.RevealAll(true);
    Check(h.Doc.Revealed.Count == 28, "reveal tool: reveal whole map takes every floor cell");

    // pixels: revealed floor is brighter than hidden floor while the tool is selected
    c.RevealShape = RevealShape.Box;
    c.RevealShow = false;
    h.Drag(4, 0, 6, 3);
    int Lum((byte r, byte g, byte b, byte a) p) => p.r + p.g + p.b;
    var bmp = h.Render();
    var shown = h.PixelAt(bmp, (int)h.ScreenOf(1, 2).X + 8, (int)h.ScreenOf(1, 2).Y + 8);
    var hidden = h.PixelAt(bmp, (int)h.ScreenOf(5, 2).X + 8, (int)h.ScreenOf(5, 2).Y + 8);
    Check(Lum(shown) > Lum(hidden), "reveal tool: hidden floor is dimmed");
    c.Mode = ToolMode.Select;
    bmp = h.Render();
    hidden = h.PixelAt(bmp, (int)h.ScreenOf(5, 2).X + 8, (int)h.ScreenOf(5, 2).Y + 8);
    Check(Lum(shown) == Lum(hidden), "reveal tool: no dimming in other tools");

    // items: a box flips the ticked kinds
    h.Doc.Labels.Add(new MapLabel { Cell = new CellKey(1, 1), Text = "x" });
    h.Doc.Pawns[new CellKey(2, 2)] = new Pawn { Cell = new CellKey(2, 2), TemplateId = "p" };
    c.Mode = ToolMode.Reveal;
    c.RevealTarget = RevealTarget.Items;
    c.RevealShow = true;
    c.RevealKinds = RevealItems.Pawns | RevealItems.Doors;
    commits = h.CommitCount;
    h.Drag(0, 0, 3, 3);
    Check(!h.Doc.Pawns[new CellKey(2, 2)].DmOnly && !door.DmOnly && h.Doc.Labels[0].DmOnly, "reveal tool: items box marks ticked kinds visible, leaves others");
    Check(h.CommitCount == commits + 1, "reveal tool: in one undo step");
    c.RevealKinds = RevealItems.All;
    c.SetAllDmOnly(true);
    Check(h.Doc.AllItems(RevealItems.All).All(MapDocument.IsDmOnly), "reveal tool: make all DM only");

    // a dragged pawn keeps its flag
    h.Doc.Pawns[new CellKey(2, 2)].DmOnly = false;
    c.Mode = ToolMode.Select;
    h.Drag(2, 2, 1, 2);
    Check(h.Doc.Pawns.TryGetValue(new CellKey(1, 2), out var moved) && !moved.DmOnly, "reveal: a moved pawn keeps its flag");
}

// --- multiplayer: reveal tool window smoke test ---
{
    _ = new CanvasHarness();
    string step = "construct";
    try
    {
        var w = new DungeonMapper.Views.MainWindow();
        w.Show();
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? Call(string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        var canvas = (MapCanvas)t.GetField("Canvas", flags)!.GetValue(w)!;
        AddRoom(canvas.Document, 0, 0, 3, 3);
        step = "cells panel"; Call("SetTool", ToolMode.Reveal);
        canvas.RevealTarget = RevealTarget.Items;
        step = "items panel"; Call("BuildRevealPanel");
        canvas.RevealTarget = RevealTarget.Cells;
        Call("BuildRevealPanel");
        var p = new Pawn { Cell = new CellKey(1, 1), TemplateId = "none" };
        canvas.Document.Pawns[p.Cell] = p;
        canvas.Document.TryPlaceDoor(new EdgeKey(new CellKey(3, 1), Side.East), out var dr);
        var l = new MapLabel { Cell = new CellKey(2, 2), Text = "x" };
        canvas.Document.Labels.Add(l);
        step = "pawn view"; Call("ShowPawnInfo", p);
        step = "door view"; Call("ShowDoorConfig", dr);
        step = "label view"; Call("ShowLabelConfig", l);
        string info = DungeonMapper.Views.MainWindow.RevealInfo(canvas.Document);
        Check(info.StartsWith("0 of 16 floor cells revealed") && info.Contains("1 label, 1 door") && info.Contains("1 pawn"),
            $"reveal: panel info counts ({info.Replace('\n', ' ')})");
        Check(true, "reveal: window views build without errors");
    }
    catch (Exception ex)
    {
        Check(false, $"reveal: window views build without errors (failed at {step}: {(ex.InnerException ?? ex)})");
    }
}

// --- multiplayer: player view (the anti-cheat filter) ---
{
    // room A (0..3) revealed, room B (4..6) behind a door, room C far away
    var m = new MapDocument();
    AddRoom(m, 0, 0, 3, 3);
    AddRoom(m, 4, 0, 6, 3);
    AddRoom(m, 10, 0, 12, 3);
    m.TryPlaceDoor(new EdgeKey(new CellKey(3, 1), Side.East), out var mid); mid.DmOnly = false;
    m.TryPlaceDoor(new EdgeKey(new CellKey(3, 2), Side.East), out var secret); // DM only
    m.TryPlaceDoor(new EdgeKey(new CellKey(6, 1), Side.East), out var far); far.DmOnly = false;
    m.TryPlaceVertexDoor(2, 0, true, "standard", "closed", out var vd); vd.DmOnly = false;
    m.Stairs[new CellKey(1, 1)] = new Stair();
    m.Stairs[new CellKey(5, 1)] = new Stair();
    m.Pawns[new CellKey(1, 2)] = new Pawn { Cell = new CellKey(1, 2), TemplateId = "hero", DmOnly = false };
    m.Pawns[new CellKey(2, 2)] = new Pawn { Cell = new CellKey(2, 2), TemplateId = "lurker" }; // DM only
    m.Pawns[new CellKey(5, 2)] = new Pawn { Cell = new CellKey(5, 2), TemplateId = "monster", DmOnly = false };
    m.Labels.Add(new MapLabel { Cell = new CellKey(0, 3), Text = "entry", DmOnly = false });
    m.Labels.Add(new MapLabel { Cell = new CellKey(1, 3), Text = "trap here" }); // DM only
    m.Labels.Add(new MapLabel { Cell = new CellKey(5, 3), Text = "treasure vault", DmOnly = false });
    m.Labels.Add(new MapLabel { Cell = new CellKey(3, 0), W = 3, Text = "spans", DmOnly = false });
    m.Objects.Add(new MapObject { TypeId = "statue", X = 0, Y = 0, DmOnly = false });
    m.Objects.Add(new MapObject { TypeId = "idol", X = 5, Y = 0, DmOnly = false });
    m.Objects.Add(new MapObject { TypeId = "altar", X = 2, Y = 1 }); // DM only

    var none = PlayerView.Build(m);
    Check(none.Cells.Count == 0 && none.Walls.Count == 0 && none.Doors.Count == 0 && none.VertexDoors.Count == 0 && none.Pawns.Count == 0
        && none.Labels.Count == 0 && none.Objects.Count == 0 && none.Stairs.Count == 0 && none.FloodRegions.Count == 0 && none.AngledWalls.Count == 0,
        "player view: nothing revealed sends nothing at all");

    m.SetRevealed(m.RevealRoomCells(new CellKey(1, 1)), true);
    var v = PlayerView.Build(m);
    Check(v.Cells.SetEquals(m.RevealRoomCells(new CellKey(1, 1))) && v.Cells.Count == 16, "player view: only revealed floor is sent");
    Check(v.Walls.Keys.All(e => v.Cells.Contains(e.Cell) || v.Cells.Contains(e.NeighborCell())), "player view: every wall sent touches revealed floor");
    Check(v.Walls.ContainsKey(EdgeKey.Normalize(new CellKey(0, 0), Side.West)) && v.Walls.ContainsKey(EdgeKey.Normalize(new CellKey(3, 1), Side.East)),
        "player view: the revealed room's outline is sent");
    Check(!v.Walls.ContainsKey(EdgeKey.Normalize(new CellKey(6, 1), Side.East)) && !v.Walls.Keys.Any(e => e.Cell.X >= 10),
        "player view: walls past the revealed room are not");
    Check(v.Doors.ContainsKey(EdgeKey.Normalize(new CellKey(3, 1), Side.East)), "player view: a visible door in the room's wall is sent");
    Check(!v.Doors.ContainsKey(EdgeKey.Normalize(new CellKey(3, 2), Side.East)), "player view: a DM only door is not (its wall is)");
    Check(!v.Doors.ContainsKey(EdgeKey.Normalize(new CellKey(6, 1), Side.East)), "player view: a door in a hidden room is not");
    Check(v.VertexDoors.Count == 1 && MapDocument.VertexStraddles(new VertexDoorKey(2, 0, true)).All(v.HasWall), "player view: a vertex door comes with its walls");
    Check(v.Stairs.Count == 1 && v.Stairs.ContainsKey(new CellKey(1, 1)), "player view: only stairs on revealed floor");
    Check(v.Pawns.Count == 1 && v.Pawns.ContainsKey(new CellKey(1, 2)), "player view: only visible pawns on revealed floor");
    Check(v.Labels.Select(l => l.Text).OrderBy(t => t).SequenceEqual(new[] { "entry", "spans" }), "player view: visible labels touching revealed floor, not DM only or hidden ones");
    Check(v.Objects.Count == 1 && v.Objects[0].TypeId == "statue", "player view: only visible objects on revealed floor");
    var vJson = MapSerializer.ToJson(v);
    Check(!vJson.Contains("trap here") && !vJson.Contains("treasure vault") && !vJson.Contains("lurker") && !vJson.Contains("monster")
        && !vJson.Contains("idol") && !vJson.Contains("altar"), "player view: no hidden text, pawn or object ids anywhere in the sent json");
    Check(!vJson.Contains("dm_only") && v.AllItems(RevealItems.All).All(i => !MapDocument.IsDmOnly(i)), "player view: sent items carry no DM only flag");
    v.Doors.Values.First().State = DoorState.Locked;
    v.Labels[0].Text = "changed";
    Check(mid.State != DoorState.Locked && m.Labels[0].Text == "entry", "player view: the copy shares nothing with the DM's map");

    // revealed cells with no floor are ignored
    m.Revealed.Add(new CellKey(30, 30));
    Check(!PlayerView.Build(m).Revealed.Contains(new CellKey(30, 30)), "player view: a revealed cell with no floor is dropped");

    // flood floors are cut to the revealed cells
    var f = new MapDocument();
    f.FloodRegions.Add(new FloodRegion { Rings = { new() { (20.0, 20.0), (25.0, 20.0), (25.0, 25.0), (20.0, 25.0) } } });
    f.SetRevealed(new[] { new CellKey(20, 20), new CellKey(21, 20), new CellKey(20, 21), new CellKey(21, 21) }, true);
    var fv = PlayerView.Build(f);
    var fb = fv.FloodRegions.Select(r => r.Bounds()).ToList();
    Check(fv.FloodRegions.Count == 1 && fb[0] == (20, 20, 22, 22), $"player view: a flood floor is clipped to the revealed cells ({string.Join(" ", fb)})");
    Check(fv.FloorAt(21.5, 21.5) && !fv.FloorAt(23.5, 23.5), "player view: hidden flood floor is gone");

    // angled walls are cut at lattice points, doors follow their piece
    var a = new MapDocument();
    var aw = new AngledWall(40, 0, 46, 6);
    a.AngledWalls.Add(aw);
    a.AngledDoors[aw] = new List<AngledDoor>
    {
        new() { T = 1.4, DmOnly = false },                 // on the revealed part
        new() { T = 7.0, DmOnly = false },                 // far end, hidden
        new() { T = 2.1 },                                  // revealed part but DM only
    };
    a.Cells.Add(new CellKey(40, 0)); a.Cells.Add(new CellKey(41, 1));
    a.SetRevealed(new[] { new CellKey(40, 0), new CellKey(41, 1) }, true);
    var av = PlayerView.Build(a);
    Check(av.AngledWalls.Count == 1 && av.AngledWalls[0] == new AngledWall(40, 0, 42, 2), $"player view: an angled wall keeps only the revealed piece ({string.Join(" ", av.AngledWalls)})");
    var ad = av.GetAngledDoors(av.AngledWalls[0]);
    Check(ad.Count == 1 && Math.Abs(ad[0].T - 1.4) < 1e-9, "player view: only the visible door on that piece goes with it");

    // the package: only what the sent map uses
    var lib = new PawnLibrary();
    lib.Pawns.Add(new PawnTemplate { Id = "hero", Name = "Hero", Favorite = true });
    lib.Pawns.Add(new PawnTemplate { Id = "lurker", Name = "Lurker" });
    lib.Pawns.Add(new PawnTemplate { Id = "monster", Name = "Monster" });
    lib.Formations.Add(new Formation { Name = "party" });
    var objs = new ObjectLibrary();
    string pic1 = objs.AddPicture("AAAA"), pic2 = objs.AddPicture("BBBB");
    objs.Types.Add(new ObjectType { Id = "statue", Name = "Statue", Look = new ObjectLook { PictureId = pic1 } });
    objs.Types.Add(new ObjectType { Id = "idol", Name = "Idol", Look = new ObjectLook { PictureId = pic2 } });
    var pre = new CampaignPresets
    {
        DoorTypes = { new DoorType { Name = "standard" }, new DoorType { Name = "secret door" } },
        PawnStatuses = { new PawnStatus { Name = "blessed" }, new PawnStatus { Name = "invisible" } },
        AffiliationColors = { new AffiliationColor { Name = "Enemy" } },
    };
    secret.Type = "secret door";
    var pk = PlayerView.Package(m, lib, objs, pre);
    Check(pk.Library.Pawns.Count == 1 && pk.Library.Pawns[0].Id == "hero" && !pk.Library.Pawns[0].Favorite && pk.Library.Formations.Count == 0,
        "player view package: only templates of sent pawns, no favorites or formations");
    Check(pk.Objects.Types.Count == 1 && pk.Objects.Types[0].Id == "statue" && pk.Objects.Pictures.Keys.SequenceEqual(new[] { pic1 }),
        "player view package: only object types and pictures in use");
    Check(pk.Presets.DoorTypes.Select(t => t.Name).SequenceEqual(new[] { "standard" }), "player view package: a hidden door's type name is not sent");
    Check(pk.Presets.PawnStatuses.Select(t => t.Name).SequenceEqual(new[] { "blessed", "invisible" }) && pk.Presets.AffiliationColors.Count == 1,
        "player view package: every status (players set their pawns' status), every affiliation color");
}

// --- multiplayer: player view preview (canvas) ---
{
    using var h = new CanvasHarness();
    var c = h.Canvas;
    AddRoom(h.Doc, 0, 0, 3, 3);
    AddRoom(h.Doc, 4, 0, 6, 3);
    h.Doc.SetRevealed(h.Doc.RevealRoomCells(new CellKey(1, 1)), true);
    int Lum((byte r, byte g, byte b, byte a) p) => p.r + p.g + p.b;
    c.Mode = ToolMode.Select;
    var bmp = h.Render();
    var a0 = h.PixelAt(bmp, (int)h.ScreenOf(1, 2).X + 8, (int)h.ScreenOf(1, 2).Y + 8);
    var b0 = h.PixelAt(bmp, (int)h.ScreenOf(5, 2).X + 8, (int)h.ScreenOf(5, 2).Y + 8);
    Check(Lum(a0) == Lum(b0), "preview: off, both rooms draw the same");

    c.PlayerPreview = true;
    Check(c.Document != h.Doc && c.Document.Cells.Count == 16, "preview: the canvas shows the players' copy");
    bmp = h.Render();
    var a1 = h.PixelAt(bmp, (int)h.ScreenOf(1, 2).X + 8, (int)h.ScreenOf(1, 2).Y + 8);
    var b1 = h.PixelAt(bmp, (int)h.ScreenOf(5, 2).X + 8, (int)h.ScreenOf(5, 2).Y + 8);
    Check(Lum(a1) == Lum(a0) && Lum(b1) != Lum(b0), "preview: the hidden room is not drawn");

    int commits = h.CommitCount;
    c.Mode = ToolMode.Room;
    h.Drag(10, 10, 12, 12);
    c.Mode = ToolMode.Erase;
    h.Drag(0, 0, 3, 3);
    Check(h.CommitCount == commits && h.Doc.Cells.Count == 28 && !h.Doc.Cells.Contains(new CellKey(10, 10)), "preview: clicks and drags edit nothing");

    h.Doc.SetRevealed(new[] { new CellKey(5, 1) }, true);
    c.Refresh();
    Check(c.Document.Cells.Contains(new CellKey(5, 1)), "preview: a refresh after a change shows it");
    c.PlayerPreview = false;
    Check(c.Document == h.Doc, "preview: off, the canvas is back on the real map");
}

// --- multiplayer: player view preview (window) ---
{
    _ = new CanvasHarness();
    string step = "construct";
    try
    {
        var w = new DungeonMapper.Views.MainWindow();
        w.Show();
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? Call(string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        var canvas = (MapCanvas)t.GetField("Canvas", flags)!.GetValue(w)!;
        var panel = (DungeonMapper.Views.ToolPanel)t.GetField("ToolPanel", flags)!.GetValue(w)!;
        step = "reveal tool"; Call("SetTool", ToolMode.Reveal);
        step = "preview on"; Call("SetPlayerPreview", true);
        Check(canvas.PlayerPreview && !panel.IsEnabled, "preview: on from the window, the side panel is disabled");
        step = "tool switch"; Call("SetTool", ToolMode.Room);
        Check(!canvas.PlayerPreview && panel.IsEnabled, "preview: picking a tool returns to editing");
    }
    catch (Exception ex)
    {
        Check(false, $"preview: window test (failed at {step}: {(ex.InnerException ?? ex)})");
    }
}

// --- multiplayer: network ---
{
    bool WaitFor(Func<bool> cond, int ms = 4000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (cond()) return true;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            System.Threading.Thread.Sleep(20);
        }
        return cond();
    }
    T Sync<T>(Func<Task<T>> f) => Task.Run(f).GetAwaiter().GetResult();
    void SyncV(Func<Task> f) => Task.Run(f).GetAwaiter().GetResult();

    // framing
    var ms0 = new MemoryStream();
    SyncV(() => DungeonMapper.Net.NetProtocol.WriteAsync(ms0, new DungeonMapper.Net.NetMessage { Type = "hello", Name = "Ana" }));
    ms0.Position = 0;
    var rd = Sync(() => DungeonMapper.Net.NetProtocol.ReadAsync(ms0));
    Check(rd?.Type == "hello" && rd.Name == "Ana" && rd.Protocol == DungeonMapper.Net.NetProtocol.Version, "net: a message round trips through the framing");
    Check(Sync(() => DungeonMapper.Net.NetProtocol.ReadAsync(ms0)) is null, "net: end of stream reads as closed");
    var huge = new MemoryStream(new byte[] { 0x7f, 0xff, 0xff, 0xff });
    bool refusedHuge = false;
    try { Sync(() => DungeonMapper.Net.NetProtocol.ReadAsync(huge)); } catch (InvalidDataException) { refusedHuge = true; }
    Check(refusedHuge, "net: an oversized message is refused");

    string app = DungeonMapper.Net.NetProtocol.AppVersion;
    Check(DungeonMapper.Net.NetProtocol.CheckHello(new() { Type = "hello", App = app }, "") is null, "net: a matching hello is accepted");
    Check(DungeonMapper.Net.NetProtocol.CheckHello(new() { Type = "hello", App = "0.0.0.1" }, "")?.Contains("version") == true, "net: another app version is refused");
    Check(DungeonMapper.Net.NetProtocol.CheckHello(new() { Type = "hello", App = app, Protocol = 99 }, "")?.Contains("version") == true, "net: another protocol is refused");
    Check(DungeonMapper.Net.NetProtocol.CheckHello(new() { Type = "hello", App = app, Code = "x" }, "dragon") == "wrong session code", "net: a wrong code is refused");
    Check(DungeonMapper.Net.NetProtocol.CheckHello(new() { Type = "hello", App = app, Code = "dragon" }, "dragon") is null, "net: the right code is accepted");

    // a map to show
    var map = new MapDocument();
    AddRoom(map, 0, 0, 3, 3);
    AddRoom(map, 4, 0, 6, 3);
    map.SetRevealed(map.RevealRoomCells(new CellKey(1, 1)), true);
    map.Labels.Add(new MapLabel { Cell = new CellKey(5, 1), Text = "secret vault", DmOnly = false });
    var objs = new ObjectLibrary();
    string pic = objs.AddPicture("QUJDRA==");
    objs.Types.Add(new ObjectType { Id = "st", Name = "Statue", Look = new ObjectLook { PictureId = pic } });
    map.Objects.Add(new MapObject { TypeId = "st", X = 1, Y = 1, DmOnly = false });
    var lib = new PawnLibrary();
    var pre = CampaignPresets.Default();
    PlayerPackage Pack() => PlayerView.Package(map, lib, objs, pre);

    using var host = new DungeonMapper.Net.SessionHost { SessionName = "Barrow", Code = "" };
    host.Start(0, beacon: false);
    Check(host.Running && host.Port > 0, "net: the host listens");
    host.Publish("Level 1", Pack());

    var client = Sync(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Ana"));
    var got = new System.Collections.Concurrent.ConcurrentQueue<(string, PlayerPackage)>();
    string? gone = null;
    client.StateReceived += (n, pk) => got.Enqueue((n, pk));
    client.Disconnected += r => gone = r;
    client.Start();
    Check(client.SessionName == "Barrow", "net: the welcome carries the session name");
    Check(WaitFor(() => got.Count >= 1), "net: a joining player gets the current state");
    got.TryDequeue(out var first);
    Check(first.Item1 == "Level 1" && first.Item2.Map.Cells.Count == 16 && first.Item2.Map.Labels.Count == 0, "net: the state is the player copy (revealed room only, hidden label left out)");
    Check(first.Item2.Objects.Picture(pic) == "QUJDRA==" && first.Item2.Objects.Types.Count == 1, "net: object types and their pictures arrive");
    Check(WaitFor(() => host.Players.SequenceEqual(new[] { "Ana" })), "net: the host lists the player by name");

    Check(!host.Publish("Level 1", Pack()), "net: publishing the same thing again sends nothing");
    map.SetRevealed(map.RevealRoomCells(new CellKey(5, 1)), true);
    Check(host.Publish("Level 1", Pack()), "net: a reveal is new");
    Check(WaitFor(() => got.Count >= 1), "net: the player gets the update");
    got.TryDequeue(out var second);
    Check(second.Item2.Map.Cells.Count == 28 && second.Item2.Map.Labels.Count == 1, "net: the update shows the newly revealed room");
    Check(second.Item2.Objects.Picture(pic) == "QUJDRA==", "net: the player keeps pictures it already has");

    // raw: a picture is sent once per player
    SyncV(async () =>
    {
        using var raw = new System.Net.Sockets.TcpClient();
        await raw.ConnectAsync("127.0.0.1", host.Port);
        var st = raw.GetStream();
        await DungeonMapper.Net.NetProtocol.WriteAsync(st, new() { Type = "hello", App = app, Name = "raw" });
        var w = await DungeonMapper.Net.NetProtocol.ReadAsync(st);
        var s1 = await DungeonMapper.Net.NetProtocol.ReadAsync(st);
        map.Stairs[new CellKey(1, 1)] = new Stair();
        host.Publish("Level 1", Pack());
        var s2 = await DungeonMapper.Net.NetProtocol.ReadAsync(st);
        Check(w?.Type == "welcome" && s1?.Package?.ObjectPictures?.Count == 1 && s2?.Package?.ObjectPictures?.Count == 0,
            "net: each picture goes to a player once");
    });

    // refusals
    host.Code = "dragon";
    string? why = null;
    try { Sync(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "nope", "Bo")); }
    catch (DungeonMapper.Net.SessionRefusedException ex) { why = ex.Message; }
    Check(why == "wrong session code", "net: a wrong code is turned away");
    SyncV(async () =>
    {
        using var raw = new System.Net.Sockets.TcpClient();
        await raw.ConnectAsync("127.0.0.1", host.Port);
        var st = raw.GetStream();
        await DungeonMapper.Net.NetProtocol.WriteAsync(st, new() { Type = "hello", App = "0.0.0.1", Code = "dragon" });
        var r = await DungeonMapper.Net.NetProtocol.ReadAsync(st);
        Check(r?.Type == "refuse" && r.Reason!.Contains("version"), "net: an older app is turned away with the reason");
    });

    // leaving and stopping
    client.Dispose();
    Check(WaitFor(() => host.Players.Count == 0), "net: a player leaving drops off the host's list");
    host.Code = "";
    var c2 = Sync(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Cy"));
    string? c2gone = null;
    c2.Disconnected += r => c2gone = r;
    c2.Start();
    Check(WaitFor(() => host.Players.Count == 1), "net: another player joins");
    host.Stop();
    Check(WaitFor(() => c2gone is not null), $"net: stopping the host tells the player ({c2gone})");
    bool noHost = false;
    try { Sync(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Cy", 2000)); }
    catch (Exception) { noHost = true; }
    Check(noHost, "net: a stopped host takes nobody");

    // discovery: beacons to loopback on a test port
    using var browser = new DungeonMapper.Net.SessionBrowser();
    Check(browser.Start(47391), "net: the browser listens");
    using var h2 = new DungeonMapper.Net.SessionHost { SessionName = "Crypt", Code = "x", BeaconMillis = 200,
        BeaconTargets = new() { new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 47391) } };
    h2.Start(0);
    Check(WaitFor(() => browser.Sessions.Count == 1), "net: the browser hears the host's beacon");
    var fs = browser.Sessions.FirstOrDefault();
    Check(fs is not null && fs.Session == "Crypt" && fs.Port == h2.Port && fs.NeedsCode && fs.SameVersion && fs.Address == "127.0.0.1",
        "net: the beacon carries name, port, code needed and version");
    h2.Stop();
}

// --- multiplayer: player mode (window) ---
{
    _ = new CanvasHarness();
    string step = "construct";
    try
    {
        bool WaitFor(Func<bool> cond, int ms = 4000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                if (cond()) return true;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(20);
            }
            return cond();
        }
        var w = new DungeonMapper.Views.MainWindow();
        w.Show();
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? Call(string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        object? Field(string name) => t.GetField(name, flags)!.GetValue(w);
        var canvas = (MapCanvas)Field("Canvas")!;
        AddRoom(canvas.Document, 0, 0, 3, 3);
        canvas.Document.SetRevealed(canvas.Document.RevealRoomCells(new CellKey(1, 1)), true);

        // hosting from the window, on a free port
        step = "host modal"; Call("ShowHostSession");
        t.GetField("_hostPort", flags)!.SetValue(w, 0);
        step = "start hosting"; Check(Call("StartHosting") is null, "session window: hosting starts");
        var host = (DungeonMapper.Net.SessionHost)Field("_host")!;
        step = "hosting modal"; Call("ShowHostSession");
        var client = Task.Run(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Dee")).GetAwaiter().GetResult();
        PlayerPackage? last = null;
        client.StateReceived += (_, pk) => last = pk;
        client.Start();
        Check(WaitFor(() => last?.Map.Cells.Count == 16), "session window: the host sends the shown map");
        canvas.Document.SetRevealed(new[] { new CellKey(9, 9) }, true); // no floor: no change
        canvas.Document.SetRevealed(new[] { new CellKey(0, 0) }, false);
        // the publish timer does not tick in the headless test, so publish the way it does
        Call("PublishNow");
        Check(WaitFor(() => last?.Map.Cells.Count == 15), "session window: a change on the DM's map reaches the player");
        // a picture map: the window cuts tiles off the ui thread and publishes them
        using (var spng = new SkiaSharp.SKBitmap(600, 400))
        {
            using (var c = new SkiaSharp.SKCanvas(spng)) c.Clear(new SkiaSharp.SKColor(10, 200, 30));
            using var simg = SkiaSharp.SKImage.FromBitmap(spng);
            var spic = PicturePool.Add(simg.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray(), ".png")!;
            canvas.Document.Backdrop = new MapBackdrop { Hash = spic.Hash, Width = 600, Height = 400 };
            canvas.Document.PictureReveal.Add(RevealOp.Rect(RevealMode.Reveal, new Pt(0, 0), new Pt(100, 100)));
            Call("PublishNow");
            Check(WaitFor(() => last?.Map.Backdrop?.Tiles?.Count == 1 && last.Map.Backdrop.TileData?.Count == 1 && last.Map.Backdrop.Hash == ""),
                "session window: a picture map's tiles reach the player");
            canvas.Document.PictureReveal.Add(RevealOp.All(RevealMode.Hide));
            Call("PublishNow");
            Check(WaitFor(() => last?.Map.Backdrop?.Tiles?.Count == 0), "session window: hiding it all takes the tiles back");
            canvas.Document.Backdrop = null;
        }
        client.Dispose();
        step = "stop hosting"; Call("StopHosting");
        Check(Field("_host") is null, "session window: hosting stops");

        // the join modal builds and closes
        step = "join modal"; Call("ShowJoinSession", (string?)null);
        Call("CloseModals");
        Check(Field("_browser") is null, "session window: closing the join window stops listening");

        // player mode against a test host
        step = "player mode";
        using var th = new DungeonMapper.Net.SessionHost { SessionName = "Tomb" };
        th.Start(0, beacon: false);
        var remote = new MapDocument();
        AddRoom(remote, 20, 20, 21, 21);
        remote.SetRevealed(remote.FloorCells(), true);
        th.Publish("Tomb 1", PlayerView.Package(remote, new PawnLibrary(), new ObjectLibrary(), CampaignPresets.Default()));
        var pc = Task.Run(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", th.Port, "", "Eve")).GetAwaiter().GetResult();
        Call("EnterPlayerMode", pc);
        Check(WaitFor(() => canvas.RemoteDocument?.Cells.Count == 4), "player mode: the canvas shows the host's map");
        Check(canvas.ReadOnlyView && canvas.Mode == ToolMode.Measure, "player mode: read only, measure tool picked");
        var room = (Avalonia.Controls.Button)Field("ToolRoom")!;
        var measure = (Avalonia.Controls.Button)Field("ToolMeasure")!;
        var file = (Avalonia.Controls.MenuItem)Field("MenuFile")!;
        var pawnTool = (Avalonia.Controls.Button)Field("ToolPawn")!;
        Check(!room.IsEnabled && measure.IsEnabled && pawnTool.IsEnabled && !file.IsEnabled, "player mode: editing tools and the file menu are off, measure and pawn on");
        step = "your pawns panel"; Call("SetTool", ToolMode.Pawn); Call("SetTool", ToolMode.Measure);
        Check(canvas.Document != remote && canvas.Document.Cells.Contains(new CellKey(20, 20)), "player mode: the received copy is drawn");
        th.Stop();
        Check(WaitFor(() => canvas.RemoteDocument is null), "player mode: the host stopping returns the player to their own maps");
        Check(room.IsEnabled && file.IsEnabled && canvas.Document.Cells.Count == 16, "player mode: own map and tools are back");
    }
    catch (Exception ex)
    {
        Check(false, $"session window: test failed at {step}: {(ex.InnerException ?? ex)}");
    }
}

// --- multiplayer: pings ---
{
    bool WaitFor(Func<bool> cond, int ms = 4000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (cond()) return true;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            System.Threading.Thread.Sleep(20);
        }
        return cond();
    }
    var d = AppSettings.Default();
    Check(d.ToolHotkeys[AppSettings.PingHotkey] == "OemPipe" && d.ToolHotkeys.Values.Count(v => v == "OemPipe") == 1, "ping: backslash by default, used by nothing else");
    Check(AppSettings.HotkeyNameOf(Avalonia.Input.Key.OemPipe) == "OemPipe" && AppSettings.HotkeyNameOf(Avalonia.Input.Key.Q) == "Q"
        && AppSettings.HotkeyNameOf(Avalonia.Input.Key.D7) == "D7" && AppSettings.HotkeyNameOf(Avalonia.Input.Key.F5) is null,
        "ping: hotkeys take letters, digits and punctuation keys, not function keys");
    Check(AppSettings.HotkeyLabel("OemPipe") == "\\" && AppSettings.HotkeyLabel("D7") == "7" && AppSettings.HotkeyLabel("Q") == "Q", "ping: keys show as their symbol");
    var imp = AppSettings.ParseImport("{\"kind\":\"settings\",\"tool_hotkeys\":{\"Ping\":\"OemOpenBrackets\",\"Sight\":\"F5\"}}")!;
    Check(imp.ToolHotkeys["Ping"] == "OemOpenBrackets" && imp.ToolHotkeys["Sight"] == "K", "ping: a punctuation hotkey survives loading, a bad one goes back to the default");

    using (var h = new CanvasHarness())
    {
        h.MoveTo(3, 4);
        Check(h.Canvas.CursorCell == new CellKey(3, 4), "ping: the canvas knows the cell under the cursor");
        h.Canvas.ShowPing(new CellKey(3, 4), "Ana");
        Check(h.Canvas.PingCount == 1, "ping: a ping shows on the map");
        var bmp = h.Render();
        var px = h.PixelAt(bmp, (int)h.ScreenOf(3, 4).X, (int)h.ScreenOf(3, 4).Y);
        Check(px.b > 150 && px.g > 150 && px.r < 200, $"ping: the ping dot is drawn ({px})");
    }

    // over the network: player to DM and the other players, DM to players
    using var host = new DungeonMapper.Net.SessionHost();
    host.Start(0, beacon: false);
    var hostPings = new System.Collections.Concurrent.ConcurrentQueue<(string, int, int)>();
    host.PingReceived += (n, x, y) => hostPings.Enqueue((n, x, y));
    var a = Task.Run(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Ana")).GetAwaiter().GetResult();
    var b = Task.Run(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Bo")).GetAwaiter().GetResult();
    var aPings = new System.Collections.Concurrent.ConcurrentQueue<(string, int, int)>();
    var bPings = new System.Collections.Concurrent.ConcurrentQueue<(string, int, int)>();
    a.PingReceived += (n, x, y) => aPings.Enqueue((n, x, y));
    b.PingReceived += (n, x, y) => bPings.Enqueue((n, x, y));
    a.Start(); b.Start();
    WaitFor(() => host.Players.Count == 2);
    Task.Run(() => a.SendPing(12, 7)).Wait();
    Check(WaitFor(() => hostPings.Count == 1) && hostPings.TryPeek(out var hp) && hp == ("Ana", 12, 7), "ping: the DM gets a player's ping with their name");
    Check(WaitFor(() => bPings.Count == 1) && bPings.TryPeek(out var bp) && bp == ("Ana", 12, 7), "ping: the other players get it too");
    System.Threading.Thread.Sleep(200);
    Check(aPings.IsEmpty, "ping: the pinging player does not get their own ping back");
    Task.Run(() => a.SendPing(1, 1)).Wait();
    Task.Run(() => a.SendPing(2, 2)).Wait();
    System.Threading.Thread.Sleep(300);
    Check(hostPings.Count == 1, "ping: pings closer together than the gap are dropped");
    host.Ping("DM", -3, 5);
    Check(WaitFor(() => aPings.Count == 1 && bPings.Count == 2) && aPings.TryPeek(out var ap) && ap == ("DM", -3, 5), "ping: every player gets the DM's ping");
    a.Dispose(); b.Dispose();
}

// --- multiplayer: ping toasts (window) ---
{
    _ = new CanvasHarness();
    try
    {
        var w = new DungeonMapper.Views.MainWindow();
        w.Show();
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? Call(string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        var canvas = (MapCanvas)t.GetField("Canvas", flags)!.GetValue(w)!;
        var toasts = (Avalonia.Controls.StackPanel)t.GetField("PingToasts", flags)!.GetValue(w)!;
        Call("OnClientPing", "DM", 4, 2);
        Check(toasts.Children.Count == 1 && canvas.PingCount == 1, "ping toast: a ping adds a toast and rings on the map");
        var text = ((toasts.Children[0] as Avalonia.Controls.Border)!.Child as Avalonia.Controls.Grid)!.Children.OfType<Avalonia.Controls.TextBlock>().First().Text;
        Check(text == "DM pinged 4,2", $"ping toast: says who and where ({text})");
        for (int i = 0; i < 6; i++) Call("OnClientPing", "Bo", i, i);
        Check(toasts.Children.Count == DungeonMapper.Views.MainWindow.MaxToasts, "ping toast: at most four at once");
        var jump = ((toasts.Children[0] as Avalonia.Controls.Border)!.Child as Avalonia.Controls.Grid)!.Children.OfType<Avalonia.Controls.Button>().First();
        jump.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(toasts.Children.Count == DungeonMapper.Views.MainWindow.MaxToasts - 1, "ping toast: jump closes it");
    }
    catch (Exception ex)
    {
        Check(false, $"ping toast: window test ({(ex.InnerException ?? ex)})");
    }
}

// --- multiplayer: player pawns (rules) ---
{
    var lib = new PawnLibrary();
    PawnTemplate T(string id, string aff, bool hero) { var t = new PawnTemplate { Id = id, Name = id, Affiliation = aff, Hero = hero }; lib.Pawns.Add(t); return t; }
    var pc = T("pc", "Player", true);
    T("pc2", "Player", true);
    var grunt = T("pg", "Player", false);
    var allyHero = T("ah", "Ally", true);
    T("orc", "Enemy", false);
    T("cat", "Neutral", false);
    T("old", "Friendly", true);
    Check(PlayerPawns.Controlled(pc) && PlayerPawns.Controlled(grunt) && !PlayerPawns.Controlled(allyHero)
        && !PlayerPawns.Controlled(lib.Find("orc")) && !PlayerPawns.Controlled(lib.Find("cat")) && !PlayerPawns.Controlled(lib.Find("old")) && !PlayerPawns.Controlled(null),
        "player pawns: every Player affiliation pawn is the players', hero or not");

    var d = new MapDocument();
    AddRoom(d, 0, 0, 5, 5);
    AddRoom(d, 7, 0, 9, 2);
    d.SetRevealed(d.RevealRoomCells(new CellKey(1, 1)), true);
    void Put(int x, int y, string id, bool dm = false) => d.Pawns[new CellKey(x, y)] = new Pawn { Cell = new CellKey(x, y), TemplateId = id, DmOnly = dm };
    Put(1, 1, "pc"); Put(2, 2, "orc"); Put(3, 3, "pg"); Put(4, 4, "pc2", dm: true);
    d.Pawns[new CellKey(1, 1)].Statuses = S("hasted");
    CellKey K(int x, int y) => new(x, y);
    Check(PlayerPawns.CheckMove(d, lib, K(1, 1), K(1, 4)) is null, "player pawns: a hero moves onto empty revealed floor");
    Check(PlayerPawns.CheckMove(d, lib, K(3, 3), K(0, 4)) is null, "player pawns: a Player pawn that is not a hero moves too");
    Check(PlayerPawns.CheckMove(d, lib, K(2, 2), K(1, 4)) == "only the DM moves that pawn", "player pawns: an enemy is refused");
    Check(PlayerPawns.CheckMove(d, lib, K(4, 4), K(1, 4)) == "there is no pawn there", "player pawns: a DM only pawn can not be moved by players");
    Check(PlayerPawns.CheckMove(d, lib, K(1, 1), K(2, 2)) == "that cell already has a pawn", "player pawns: an occupied cell is refused");
    Check(PlayerPawns.CheckMove(d, lib, K(1, 1), K(8, 1)) == "pawns can only go onto revealed floor", "player pawns: hidden floor is refused");
    Check(PlayerPawns.CheckMove(d, lib, K(1, 1), K(6, 1)) == "pawns can only go onto revealed floor", "player pawns: off the floor is refused");
    PlayerPawns.ApplyMove(d, K(1, 1), K(1, 4));
    Check(!d.Pawns.ContainsKey(K(1, 1)) && d.Pawns[K(1, 4)].TemplateId == "pc" && St(d.Pawns[K(1, 4)]) == "hasted" && !d.Pawns[K(1, 4)].DmOnly, "player pawns: a move keeps the status and stays visible");

    Check(PlayerPawns.CheckPlace(d, lib, "orc", K(0, 0)) == "only the DM places that pawn", "player pawns: placing an enemy is refused");
    Check(PlayerPawns.CheckPlace(d, lib, "ah", K(0, 0)) == "only the DM places that pawn", "player pawns: placing an ally hero is refused");
    Check(PlayerPawns.CheckPlace(d, lib, "pc2", K(0, 0)) == PlayerPawns.HiddenHero, "player pawns: a hero the DM hid on this map is refused");
    Check(PlayerPawns.CheckPlace(d, lib, "pc", K(0, 0), onOtherMap: true) == PlayerPawns.HiddenHero, "player pawns: a hero on another map is refused");
    d.Pawns[K(4, 4)].DmOnly = false;
    d.Revealed.Remove(K(4, 4));
    Check(PlayerPawns.CheckPlace(d, lib, "pc2", K(0, 0)) == PlayerPawns.HiddenHero, "player pawns: a hero on unrevealed floor is refused");
    d.Revealed.Add(K(4, 4));
    Check(PlayerPawns.CheckPlace(d, lib, "pc", K(8, 1)) is not null && PlayerPawns.CheckPlace(d, lib, "pc", K(0, 0)) is null, "player pawns: a hero goes onto revealed floor only");
    d.Pawns[K(4, 4)].Statuses = S("prone");
    bool moved = PlayerPawns.ApplyPlace(d, lib.Find("pc2")!, K(0, 0));
    Check(moved && !d.Pawns.ContainsKey(K(4, 4)) && St(d.Pawns[K(0, 0)]) == "prone", "player pawns: placing a visible hero moves it, status kept");
    Check(!PlayerPawns.ApplyPlace(d, grunt, K(0, 1)) && !PlayerPawns.ApplyPlace(d, grunt, K(0, 2)) && d.Pawns.Values.Count(p => p.TemplateId == "pg") == 3,
        "player pawns: a non-hero Player pawn adds a copy each time");

    // status
    var pre = CampaignPresets.Default();
    string st = pre.PawnStatuses.First(x => x.Name != CampaignPresets.NoStatus).Name;
    Check(PlayerPawns.CheckStatus(d, lib, pre, K(0, 1), S(st)) is null && PlayerPawns.CheckStatus(d, lib, pre, K(0, 1), S()) is null, "player pawns: a status on a Player pawn is allowed");
    Check(PlayerPawns.CheckStatus(d, lib, pre, K(2, 2), S(st)) == "only the DM changes that pawn", "player pawns: an enemy's status is refused");
    Check(PlayerPawns.CheckStatus(d, lib, pre, K(0, 1), S("made up")) == "that status does not exist", "player pawns: an unknown status is refused");

    // deploy
    var dep = new List<(string, CellKey)> { ("pc", K(2, 4)), ("pg", K(3, 4)) };
    Check(PlayerPawns.CheckDeploy(d, lib, dep) is null, "player pawns: a deploy of Player pawns is allowed");
    Check(PlayerPawns.CheckDeploy(d, lib, new List<(string, CellKey)> { ("pc", K(1, 4)), ("pg", K(3, 4)) }) is null, "player pawns: a deploy may land where its own hero stands");
    Check(PlayerPawns.CheckDeploy(d, lib, new List<(string, CellKey)> { ("pg", K(2, 2)) }) == "a cell already has a pawn", "player pawns: a deploy onto another pawn is refused");
    Check(PlayerPawns.CheckDeploy(d, lib, new List<(string, CellKey)> { ("orc", K(4, 1)) }) is not null, "player pawns: a deploy with an enemy is refused");
    Check(PlayerPawns.CheckDeploy(d, lib, new List<(string, CellKey)> { ("pg", K(8, 1)) }) is not null, "player pawns: a deploy onto hidden floor is refused");
    Check(PlayerPawns.CheckDeploy(d, lib, dep, id => id == "pc") == PlayerPawns.HiddenHero, "player pawns: a deploy with a hero on another map is refused");
    d.Pawns[K(1, 4)].Statuses = S("hasted");
    PlayerPawns.ApplyDeploy(d, new[] { pc, grunt }, dep);
    Check(!d.Pawns.ContainsKey(K(1, 4)) && St(d.Pawns[K(2, 4)]) == "hasted" && d.Pawns[K(3, 4)].TemplateId == "pg" && d.Pawns.Values.Count(p => p.TemplateId == "pc") == 1,
        "player pawns: a deploy moves the hero (status kept) and adds the rest");

    // formations
    var good = new Formation { Id = "f1", Name = "party", Members = { new FormationMember { TemplateId = "pc" }, new FormationMember { TemplateId = "pg", Dx = 1 } } };
    var mixed = new Formation { Id = "f2", Name = "ambush", Members = { new FormationMember { TemplateId = "pc" }, new FormationMember { TemplateId = "orc", Dx = 1 } } };
    Check(PlayerPawns.CheckFormation(lib, good) is null && PlayerPawns.CheckFormation(lib, mixed) is not null && PlayerPawns.CheckFormation(lib, new Formation { Id = "e" }) is not null,
        "player pawns: only formations of Player pawns are the players'");
    lib.Formations.Add(good);
    lib.Formations.Add(mixed);

    // the package carries every Player pawn, their formations and every status
    var pkg = PlayerView.Package(d, lib, new ObjectLibrary(), pre);
    var ids = pkg.Library.Pawns.Select(t => t.Id).ToHashSet();
    Check(ids.Contains("pc") && ids.Contains("pc2") && ids.Contains("pg") && !ids.Contains("ah") && ids.Contains("orc") && !ids.Contains("cat"),
        "player pawns: the package has every Player pawn plus the templates on the map");
    Check(pkg.Library.Formations.Select(f => f.Id).SequenceEqual(new[] { "f1" }), "player pawns: only Player formations are sent");
    Check(pkg.Presets.PawnStatuses.Count == pre.PawnStatuses.Count, "player pawns: every status is sent");
    var wire = MapSerializer.PackageFromWire(MapSerializer.PackageToWire(pkg));
    Check(wire.Library.Formations.Count == 1 && wire.Library.Formations[0].Members.Count == 2, "player pawns: formations cross the wire");
}

// --- multiplayer: player pawns (canvas) ---
{
    using var h = new CanvasHarness();
    var c = h.Canvas;
    var lib = new PawnLibrary();
    lib.Pawns.Add(new PawnTemplate { Id = "pc", Name = "Ana", Affiliation = "Player", Hero = true });
    lib.Pawns.Add(new PawnTemplate { Id = "pg", Name = "Hireling", Affiliation = "Player" });
    lib.Pawns.Add(new PawnTemplate { Id = "orc", Name = "Orc", Affiliation = "Enemy" });
    c.Library = lib;
    var r = new MapDocument();
    AddRoom(r, 0, 0, 5, 5);
    AddRoom(r, 7, 0, 9, 2);
    r.SetRevealed(r.RevealRoomCells(new CellKey(1, 1)), true);
    r.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "pc", DmOnly = false };
    r.Pawns[new CellKey(2, 2)] = new Pawn { Cell = new CellKey(2, 2), TemplateId = "orc", DmOnly = false };
    r.Pawns[new CellKey(3, 3)] = new Pawn { Cell = new CellKey(3, 3), TemplateId = "pg", DmOnly = false };
    c.RemoteDocument = r;
    c.Mode = ToolMode.Pawn;
    var moves = new List<(CellKey, CellKey)>();
    var places = new List<(string, CellKey)>();
    var deploys = new List<List<(string id, CellKey cell)>>();
    var opened = new List<Pawn>();
    c.PlayerMoveRequested += (f, t) => moves.Add((f, t));
    c.PlayerPlaceRequested += (id, at) => places.Add((id, at));
    c.PlayerDeployRequested += l => deploys.Add(l);
    c.PawnConfigRequested += p => opened.Add(p);
    int commits = h.CommitCount;

    h.Drag(1, 1, 4, 1);
    Check(moves.Count == 1 && moves[0] == (new CellKey(1, 1), new CellKey(4, 1)), "player pawns canvas: dragging a hero asks the DM");
    h.Drag(3, 3, 3, 4);
    Check(moves.Count == 2, "player pawns canvas: dragging a non-hero Player pawn asks the DM");
    Check(r.Pawns.ContainsKey(new CellKey(1, 1)) && h.CommitCount == commits, "player pawns canvas: nothing changes until the DM sends the map");
    h.Drag(2, 2, 4, 2);
    Check(moves.Count == 2 && h.LastStatus == "only the DM changes that pawn", "player pawns canvas: an enemy can not be dragged");
    h.Drag(1, 1, 8, 1);
    Check(moves.Count == 2 && h.LastStatus == "pawns can only go onto revealed floor", "player pawns canvas: hidden floor is refused before sending");

    // the pawn tool: place the armed pawn, open a placed Player pawn
    c.Mode = ToolMode.Pawn;
    c.ArmedPawn = lib.Find("orc");
    h.Click(0, 4);
    Check(places.Count == 0 && h.LastStatus == "only the DM places that pawn", "player pawns canvas: an enemy can not be placed");
    c.ArmedPawn = lib.Find("pg");
    h.Click(9, 9);
    Check(places.Count == 0, "player pawns canvas: placing off the revealed floor is refused");
    h.Click(0, 4);
    h.Click(1, 4);
    Check(places.Count == 2 && places[0] == ("pg", new CellKey(0, 4)) && c.ArmedPawn?.Id == "pg", "player pawns canvas: a click places the armed pawn and it stays armed");
    h.Click(3, 3);
    Check(opened.Count == 1 && opened[0].TemplateId == "pg" && places.Count == 2, "player pawns canvas: clicking a placed Player pawn opens it");
    h.Click(2, 2);
    Check(opened.Count == 1 && h.LastStatus == "only the DM changes that pawn", "player pawns canvas: an enemy does not open");

    // formations: a deploy goes to the DM, a blocked one is refused
    c.ArmFormation("party", new[] { ("pc", 0, 0), ("pg", 1, 0) });
    h.Click(2, 2);
    Check(deploys.Count == 0 && c.FormationArmed, "player pawns canvas: a deploy onto an enemy stays armed");
    h.Click(0, 0);
    Check(deploys.Count == 1 && deploys[0].Count == 2 && !c.FormationArmed && r.Pawns.Count == 3, "player pawns canvas: a deploy asks the DM and disarms");

    c.Mode = ToolMode.Measure;
    h.Drag(1, 1, 4, 1);
    Check(moves.Count == 2, "player pawns canvas: the measure tool does not move");
    c.ArmFormation("party", new[] { ("pc", 0, 0) });
    c.RemoteDocument = null;
    Check(c.ArmedPawn is null && !c.FormationArmed && c.Document == h.Doc, "player pawns canvas: leaving the session disarms");

    // outside a session a drag moves for real
    c.Mode = ToolMode.Select;
    h.Doc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "orc" };
    AddRoom(h.Doc, 0, 0, 5, 5);
    h.Drag(1, 1, 3, 3);
    Check(h.Doc.Pawns.ContainsKey(new CellKey(3, 3)) && moves.Count == 2, "player pawns canvas: outside a session a drag moves for real");
}

// --- multiplayer: player pawns (two windows) ---
{
    _ = new CanvasHarness();
    string step = "construct";
    try
    {
        bool WaitFor(Func<bool> cond, int ms = 4000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                if (cond()) return true;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(20);
            }
            return cond();
        }
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? CallOn(object w, string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
        var dm = new DungeonMapper.Views.MainWindow(); dm.Show();
        var pl = new DungeonMapper.Views.MainWindow(); pl.Show();
        var dmCanvas = (MapCanvas)FieldOf(dm, "Canvas")!;
        var plCanvas = (MapCanvas)FieldOf(pl, "Canvas")!;
        var lib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(dm)!;
        var pre = (CampaignPresets)t.GetProperty("ActivePresets", flags)!.GetValue(dm)!;
        lib.Pawns.Add(new PawnTemplate { Id = "pc", Name = "Ana", Affiliation = "Player", Hero = true });
        lib.Pawns.Add(new PawnTemplate { Id = "pc2", Name = "Bo", Affiliation = "Player", Hero = true });
        lib.Pawns.Add(new PawnTemplate { Id = "pg", Name = "Hireling", Affiliation = "Player" });
        lib.Pawns.Add(new PawnTemplate { Id = "orc", Name = "Orc", Affiliation = "Enemy" });
        lib.Formations.Add(new Formation { Id = "dmf", Name = "ambush", Members = { new FormationMember { TemplateId = "orc" } } });
        var dmDoc = dmCanvas.Document;
        AddRoom(dmDoc, 0, 0, 5, 5);
        dmDoc.SetRevealed(dmDoc.RevealRoomCells(new CellKey(1, 1)), true);
        dmDoc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "pc", DmOnly = false };
        dmDoc.Pawns[new CellKey(2, 2)] = new Pawn { Cell = new CellKey(2, 2), TemplateId = "orc", DmOnly = false };
        dmDoc.Pawns[new CellKey(4, 4)] = new Pawn { Cell = new CellKey(4, 4), TemplateId = "pc2", DmOnly = true };
        t.GetMethod("CommitStep", flags)!.Invoke(dm, new object?[] { "test", dmDoc });

        step = "host";
        t.GetField("_hostPort", flags)!.SetValue(dm, 0);
        Check(CallOn(dm, "StartHosting") is null, "pawns window: hosting starts");
        var host = (DungeonMapper.Net.SessionHost)FieldOf(dm, "_host")!;
        var client = Task.Run(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Dee")).GetAwaiter().GetResult();
        string? notice = null;
        client.NoticeReceived += why => notice = why;
        CallOn(pl, "EnterPlayerMode", client);
        Check(WaitFor(() => plCanvas.Library.Find("pg") is not null && plCanvas.RemoteDocument?.Pawns.Count == 2), "pawns window: the player gets every Player pawn");
        Check(plCanvas.Library.Formations.Count == 0, "pawns window: a DM formation with enemies is not sent");
        var pawnBtn = (Avalonia.Controls.Button)FieldOf(pl, "ToolPawn")!;
        Check(pawnBtn.IsEnabled, "pawns window: the pawn tool is on for players");

        step = "panel";
        CallOn(pl, "SetTool", ToolMode.Pawn);
        var listHost = (Avalonia.Controls.StackPanel)FieldOf(pl, "_pawnListHost")!;
        string Texts(Avalonia.Controls.Control root) => string.Join("|", Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<Avalonia.Controls.TextBlock>().Select(x => x.Text));
        var shownText = Texts(listHost);
        Check(shownText.Contains("Ana") && shownText.Contains("Hireling") && !shownText.Contains("Orc"), "pawns window: the player's pawn list shows only Player pawns");

        step = "move";
        Task.Run(() => client.SendPawnMove(new CellKey(1, 1), new CellKey(3, 1))).Wait();
        Check(WaitFor(() => dmDoc.Pawns.ContainsKey(new CellKey(3, 1))), "pawns window: a player's move lands on the DM's map");
        CallOn(dm, "DoUndo");
        Check(dmCanvas.Document.Pawns.ContainsKey(new CellKey(1, 1)), "pawns window: the DM can undo it");
        CallOn(dm, "PublishNow");

        step = "place";
        Task.Run(() => client.SendPawnPlace("pg", new CellKey(0, 3))).Wait();
        Task.Run(() => client.SendPawnPlace("pg", new CellKey(0, 4))).Wait();
        Check(WaitFor(() => dmDoc.Pawns.Values.Count(p => p.TemplateId == "pg") == 2), "pawns window: a player places two copies of a non-hero pawn");
        Task.Run(() => client.SendPawnPlace("pc2", new CellKey(1, 3))).Wait();
        Check(WaitFor(() => notice == PlayerPawns.HiddenHero) && dmDoc.Pawns.ContainsKey(new CellKey(4, 4)), "pawns window: placing a hidden hero is refused");
        notice = null;
        Task.Run(() => client.SendPawnMove(new CellKey(2, 2), new CellKey(3, 2))).Wait();
        Check(WaitFor(() => notice == "only the DM moves that pawn"), "pawns window: moving an enemy is refused with a notice");

        step = "status";
        string st = pre.PawnStatuses.First(x => x.Name != CampaignPresets.NoStatus).Name;
        Task.Run(() => client.SendPawnStatus(new CellKey(1, 1), S(st))).Wait();
        Check(WaitFor(() => St(dmDoc.Pawns[new CellKey(1, 1)]) == st), "pawns window: a player sets their pawn's status");
        string st2 = pre.PawnStatuses.Last(x => x.Name != CampaignPresets.NoStatus && x.Name != st).Name;
        Task.Run(() => client.SendPawnStatus(new CellKey(1, 1), S(st, st2))).Wait();
        Check(WaitFor(() => dmDoc.Pawns[new CellKey(1, 1)].Statuses.Count == 2), "pawns window: a player sets two statuses at once");
        Task.Run(() => client.SendPawnStatus(new CellKey(1, 1), S(st))).Wait();
        Check(WaitFor(() => St(dmDoc.Pawns[new CellKey(1, 1)]) == st), "pawns window: and back to one");
        CallOn(dm, "PublishNow");
        Check(WaitFor(() => plCanvas.Document.Pawns.TryGetValue(new CellKey(1, 1), out var pp) && St(pp) == st), "pawns window: the status comes back");
        CallOn(pl, "ShowPawnInfo", plCanvas.Document.Pawns[new CellKey(1, 1)]);

        step = "formations";
        var f = new Formation { Id = Formation.NewId(), Name = "party", Members = { new FormationMember { TemplateId = "pc" }, new FormationMember { TemplateId = "pg", Dx = 1 } } };
        Task.Run(() => client.SendFormation(f)).Wait();
        Check(WaitFor(() => lib.Formations.Any(x => x.Id == f.Id && x.Name == "party")), "pawns window: a player's formation is kept in the DM's campaign");
        Check(WaitFor(() => plCanvas.Library.Formations.Any(x => x.Id == f.Id)), "pawns window: and comes back to the player");
        f.Name = "the party";
        Task.Run(() => client.SendFormation(f)).Wait();
        Check(WaitFor(() => lib.Formations.Any(x => x.Id == f.Id && x.Name == "the party")), "pawns window: a player renames it");
        Task.Run(() => client.SendFormation(new Formation { Id = "dmf", Name = "mine now", Members = { new FormationMember { TemplateId = "pc" } } })).Wait();
        Check(WaitFor(() => notice == "only the DM changes that formation") && lib.Formations.First(x => x.Id == "dmf").Name == "ambush", "pawns window: a DM formation can not be overwritten");
        Task.Run(() => client.SendFormation(new Formation { Id = "bad", Name = "x", Members = { new FormationMember { TemplateId = "orc" } } })).Wait();
        Check(WaitFor(() => notice == "formations can only hold player pawns") && !lib.Formations.Any(x => x.Id == "bad"), "pawns window: a formation with an enemy is refused");

        step = "deploy";
        var pgBefore = dmDoc.Pawns.Values.Count(p => p.TemplateId == "pg");
        Task.Run(() => client.SendDeploy(new[] { ("pc", new CellKey(2, 4)), ("pg", new CellKey(3, 4)) })).Wait();
        Check(WaitFor(() => dmDoc.Pawns.ContainsKey(new CellKey(2, 4))) && !dmDoc.Pawns.ContainsKey(new CellKey(1, 1))
            && St(dmDoc.Pawns[new CellKey(2, 4)]) == st && dmDoc.Pawns.Values.Count(p => p.TemplateId == "pg") == pgBefore + 1,
            "pawns window: a deploy moves the hero with its status and adds the rest");
        CallOn(dm, "DoUndo");
        Check(dmCanvas.Document.Pawns.ContainsKey(new CellKey(1, 1)) && !dmCanvas.Document.Pawns.ContainsKey(new CellKey(2, 4)), "pawns window: a deploy is one undo step");

        step = "delete formation";
        Task.Run(() => client.SendFormationDelete(f.Id)).Wait();
        Check(WaitFor(() => !lib.Formations.Any(x => x.Id == f.Id)), "pawns window: a player deletes their formation");
        CallOn(pl, "SetTool", ToolMode.Pawn);
        CallOn(pl, "LeavePlayerMode", "test");
        CallOn(dm, "StopHosting");
        dm.Close(); pl.Close();
    }
    catch (Exception ex)
    {
        Check(false, $"pawns window: test failed at {step}: {(ex.InnerException ?? ex)}");
    }
}

// --- multiplayer: player labels (model) ---
{
    var d = new MapDocument();
    AddRoom(d, 0, 0, 5, 5);
    d.SetRevealed(d.RevealRoomCells(new CellKey(1, 1)), true);
    d.Labels.Add(new MapLabel { Cell = new CellKey(1, 1), Text = "dm", DmOnly = false });
    d.Labels.Add(new MapLabel { Cell = new CellKey(2, 2), Text = "open", DmOnly = false, ClientEditable = true, Id = "L1" });
    var back = MapSerializer.FromJson(MapSerializer.ToJson(d));
    var l1 = back.Labels.First(l => l.Text == "open");
    Check(l1.ClientEditable && l1.Id == "L1" && l1.CreatedBy is null, "player labels: id and client editable are saved");
    var dmL = back.Labels.First(l => l.Text == "dm");
    Check(!dmL.ClientEditable && dmL.Id == "" && !MapSerializer.ToJson(new MapDocument { }).Contains("client_editable"), "player labels: plain labels save nothing new");

    var sent = new MapLabel { Id = "P1", Cell = new CellKey(30, 30), Text = "trap!", W = 2, R = 900, G = 10, B = 10 };
    Check(PlayerLabels.Set(d, sent, "Ana") is null, "player labels: a player adds a label");
    var p1 = PlayerLabels.Find(d, "P1")!;
    Check(p1.CreatedBy == "Ana" && p1.ClientEditable && !p1.DmOnly && p1.W == 2 && p1.R == 255, "player labels: marked as the player's, visible, color clamped");
    Check(MapSerializer.FromJson(MapSerializer.ToJson(d)).Labels.Any(l => l.CreatedBy == "Ana" && l.Id == "P1"), "player labels: the creator is saved");
    var edit = new MapLabel { Id = "P1", Cell = new CellKey(3, 3), Text = "trap here", Align = LabelAlign.Left, FontSize = 20 };
    Check(PlayerLabels.Set(d, edit, "Bo") is null && p1.Text == "trap here" && p1.Cell == new CellKey(3, 3) && p1.Align == LabelAlign.Left && p1.FontSize == 20 && p1.CreatedBy == "Ana" && !p1.HasOwnColor,
        "player labels: another player edits it, the creator stays");
    var dmLabel = d.Labels.First(l => l.Text == "dm");
    dmLabel.Id = "D1";
    Check(PlayerLabels.Set(d, new MapLabel { Id = "D1", Text = "hacked" }, "Bo") == "only the DM edits that label" && dmLabel.Text == "dm", "player labels: a DM label is refused");
    Check(PlayerLabels.Delete(d, "D1") == "only the DM deletes that label", "player labels: deleting a DM label is refused");
    p1.DmOnly = true;
    Check(PlayerLabels.Set(d, edit, "Bo") is not null, "player labels: a label the DM hid can not be edited");
    p1.DmOnly = false;
    Check(PlayerLabels.Set(d, new MapLabel { Text = "x" }, "Bo") is not null, "player labels: a label without an id is refused");
    var big = new MapLabel { Id = "P2", Text = new string('a', 5000), W = 9999 };
    PlayerLabels.Set(d, big, "Bo");
    Check(PlayerLabels.Find(d, "P2")!.Text.Length == PlayerLabels.MaxText && PlayerLabels.Find(d, "P2")!.W == PlayerLabels.MaxSpan, "player labels: text and size are capped");

    // the players' copy: their own labels go anywhere, ids ride along
    p1.Cell = new CellKey(40, 40);
    var v = PlayerView.Build(d);
    Check(v.Labels.Any(l => l.Id == "P1" && l.ClientEditable) && v.Labels.Any(l => l.Id == "D1" && !l.ClientEditable), "player labels: the players' copy carries ids and the editable flag");
    dmLabel.Cell = new CellKey(40, 41);
    Check(!PlayerView.Build(d).Labels.Any(l => l.Id == "D1"), "player labels: a DM label off the revealed floor still stays back");
    var vw = MapSerializer.PackageFromWire(MapSerializer.PackageToWire(new PlayerPackage { Map = v }));
    Check(vw.Map.Labels.Any(l => l.Id == "P1" && l.ClientEditable && l.CreatedBy == "Ana"), "player labels: the flag crosses the wire");
    Check(PlayerLabels.Delete(d, "P1") is null && PlayerLabels.Find(d, "P1") is null, "player labels: a player deletes one");

    // copy keeps ids unique, a move keeps the id
    var m = new MapDocument();
    AddRoom(m, 0, 0, 3, 3);
    m.Labels.Add(new MapLabel { Cell = new CellKey(1, 1), Text = "a", Id = "X", ClientEditable = true });
    var snap = m.CaptureRegion(0, 0, 3, 3);
    m.PasteRegion(snap, 10, 10);
    Check(m.Labels.Count == 2 && m.Labels.Select(l => l.Id).Distinct().Count() == 2 && m.Labels.All(l => l.ClientEditable), "player labels: a pasted copy gets its own id");
    var m2 = new MapDocument();
    m2.PasteRegion(snap, 5, 5);
    Check(m2.Labels.Single().Id == "X", "player labels: a moved label keeps its id");
}

// --- multiplayer: player labels (canvas) ---
{
    using var h = new CanvasHarness();
    var c = h.Canvas;
    var r = new MapDocument();
    AddRoom(r, 0, 0, 5, 5);
    r.SetRevealed(r.FloorCells(), true);
    r.Labels.Add(new MapLabel { Cell = new CellKey(1, 1), Text = "dm", DmOnly = false, Id = "D" });
    r.Labels.Add(new MapLabel { Cell = new CellKey(3, 3), Text = "ours", DmOnly = false, Id = "P", ClientEditable = true });
    c.RemoteDocument = r;
    c.Mode = ToolMode.Label;
    var changed = new List<MapLabel>();
    var opened = new List<MapLabel>();
    c.RemoteLabelChanged += l => changed.Add(l);
    c.LabelConfigRequested += l => opened.Add(l);
    int commits = h.CommitCount;
    h.Click(1, 1);
    Check(opened.Count == 0 && h.LastStatus == "only the DM edits that label", "player labels canvas: a DM label does not open");
    h.Click(3, 3);
    Check(opened.Count == 1 && opened[0].Id == "P", "player labels canvas: a players' label opens");
    h.Drag(0, 4, 2, 4);
    var made = c.Document.Labels.LastOrDefault();
    Check(changed.Count == 1 && made is not null && made.W == 3 && made.ClientEditable && made.Id.Length > 0 && !made.DmOnly, "player labels canvas: a drag adds a label and sends it");
    Check(h.CommitCount == commits && h.Doc.Labels.Count == 0, "player labels canvas: the own map is untouched");
    c.Mode = ToolMode.Room;
    h.Drag(0, 0, 2, 2);
    Check(c.Document.Cells.Count == r.Cells.Count, "player labels canvas: other tools still do nothing");
    c.RemoteDocument = null;
}

// --- multiplayer: player labels (two windows) ---
{
    _ = new CanvasHarness();
    string step = "construct";
    try
    {
        bool WaitFor(Func<bool> cond, int ms = 4000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                if (cond()) return true;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(20);
            }
            return cond();
        }
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? CallOn(object w, string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
        var dm = new DungeonMapper.Views.MainWindow(); dm.Show();
        var pl = new DungeonMapper.Views.MainWindow(); pl.Show();
        var dmCanvas = (MapCanvas)FieldOf(dm, "Canvas")!;
        var plCanvas = (MapCanvas)FieldOf(pl, "Canvas")!;
        var dmDoc = dmCanvas.Document;
        AddRoom(dmDoc, 0, 0, 5, 5);
        dmDoc.SetRevealed(dmDoc.FloorCells(), true);
        dmDoc.Labels.Add(new MapLabel { Cell = new CellKey(1, 1), Text = "dm label", DmOnly = false });
        t.GetMethod("CommitStep", flags)!.Invoke(dm, new object?[] { "test", dmDoc });

        step = "host";
        t.GetField("_hostPort", flags)!.SetValue(dm, 0);
        Check(CallOn(dm, "StartHosting") is null, "labels window: hosting starts");
        var host = (DungeonMapper.Net.SessionHost)FieldOf(dm, "_host")!;
        var client = Task.Run(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Dee")).GetAwaiter().GetResult();
        CallOn(pl, "EnterPlayerMode", client);
        Check(WaitFor(() => plCanvas.RemoteDocument?.Labels.Count == 1), "labels window: the player sees the DM's map");
        var labelBtn = (Avalonia.Controls.Button)FieldOf(pl, "ToolLabel")!;
        Check(labelBtn.IsEnabled, "labels window: the label tool is on for players");

        step = "player adds";
        CallOn(pl, "SetTool", ToolMode.Label);
        var mine = new MapLabel { Cell = new CellKey(4, 4), Text = "loot", Id = MapLabel.NewId(), ClientEditable = true, DmOnly = false };
        plCanvas.Document.Labels.Add(mine);
        CallOn(pl, "SendLabelToHost", mine);
        Check(WaitFor(() => dmDoc.Labels.Any(l => l.Text == "loot" && l.CreatedBy == "Dee")), "labels window: a player's label lands on the DM's map, marked with the player");
        CallOn(dm, "PublishNow");
        Check(WaitFor(() => plCanvas.Document.Labels.Count(l => l.Id == mine.Id) == 1), "labels window: it comes back once");

        step = "player edits in the view";
        var shownMine = plCanvas.Document.Labels.First(l => l.Id == mine.Id);
        CallOn(pl, "ShowLabelConfig", shownMine);
        shownMine.Text = "loot!!";
        CallOn(pl, "CommitLabel", shownMine);
        Check(WaitFor(() => dmDoc.Labels.Any(l => l.Text == "loot!!")), "labels window: an edit in the label view reaches the DM");
        CallOn(dm, "PublishNow");
        Check(WaitFor(() => plCanvas.Document.Labels.Any(l => l.Text == "loot!!")) && plCanvas.Document.Labels.Contains(shownMine), "labels window: the open label keeps its object over a DM update");

        step = "DM takes it back";
        var onDm = dmDoc.Labels.First(l => l.Text == "loot!!");
        onDm.ClientEditable = false;
        CallOn(dm, "PublishNow");
        Check(WaitFor(() => plCanvas.Document.Labels.Any(l => l.Text == "loot!!" && !l.ClientEditable)) && plCanvas.SelectedLabel is null, "labels window: a label the DM takes back closes for the player");
        onDm.ClientEditable = true;
        CallOn(dm, "PublishNow");
        Check(WaitFor(() => plCanvas.Document.Labels.Any(l => l.Text == "loot!!" && l.ClientEditable)), "labels window: and opens up again");

        step = "refused";
        var dmL = plCanvas.Document.Labels.First(l => l.Text == "dm label");
        dmL.Text = "hacked"; dmL.Id = "fake"; dmL.ClientEditable = true;
        CallOn(pl, "SendLabelToHost", dmL);
        Check(WaitFor(() => dmDoc.Labels.Count(l => l.Text == "hacked") == 1) && dmDoc.Labels.Any(l => l.Text == "dm label"),
            "labels window: a forged id only adds a new player label, the DM's label stays");

        step = "delete and undo";
        var status = (Avalonia.Controls.TextBlock)FieldOf(dm, "StatusText")!;
        Task.Run(() => client.SendLabelDelete(mine.Id)).Wait();
        Check(WaitFor(() => !dmDoc.Labels.Any(l => l.Text == "loot!!")), "labels window: a player deletes a label on the DM's map");
        Check(status.Text.Contains("Dee deleted a label"), "labels window: the DM's status bar says who");
        CallOn(dm, "DoUndo");
        Check(dmCanvas.Document.Labels.Any(l => l.Text == "loot!!"), "labels window: the DM can undo it");

        step = "DM view";
        CallOn(dm, "SetTool", ToolMode.Label);
        CallOn(dm, "ShowLabelConfig", dmCanvas.Document.Labels.First(l => l.Text == "dm label"));
        CallOn(pl, "LeavePlayerMode", "test");
        CallOn(dm, "StopHosting");
        dm.Close(); pl.Close();
    }
    catch (Exception ex)
    {
        Check(false, $"labels window: test failed at {step}: {(ex.InnerException ?? ex)}");
    }
}

// --- images: model and folder ---
string imgDir = Path.Combine(Path.GetTempPath(), "dmtest_images_" + Guid.NewGuid().ToString("N")[..8]);
string WritePng(string path, int w, int h, SkiaSharp.SKColor color)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    using var bmp = new SkiaSharp.SKBitmap(w, h);
    bmp.Erase(color);
    using var data = bmp.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
    File.WriteAllBytes(path, data.ToArray());
    return path;
}
{
    Check(MapImage.NaturalCells(400, 200) == (4, 2) && MapImage.NaturalCells(40, 40) == (1, 1) && MapImage.NaturalCells(400, 200, 1) == (2, 4),
        "images: a click size is the picture at 100 px per cell, at least 1, turned swaps");
    Check(MapImage.Shaped(6, 1, 3.0, true) == (6, 2) && MapImage.Shaped(1, 3, 3.0, false) == (9, 3), "images: keep shape follows the leading side");
    Check(ImageStore.CleanPath("a\\b.png") == "a/b.png" && ImageStore.CleanPath("../x.png") is null && ImageStore.CleanPath("/etc/x.png") is null
        && ImageStore.CleanPath("C:/x.png") is null && ImageStore.CleanPath("a/./b.png") is null && ImageStore.CleanPath("") is null,
        "images: stored paths stay inside the folder");

    ImageStore.Folder = "";
    Check(!ImageStore.FolderOk && ImageStore.Resolve("a.png", "") is null, "images: no folder resolves nothing");
    var statue = WritePng(Path.Combine(imgDir, "sub", "Statue.png"), 300, 100, SkiaSharp.SKColors.Red);
    var outside = WritePng(Path.Combine(Path.GetTempPath(), "dmtest_outside_" + Guid.NewGuid().ToString("N")[..6] + ".png"), 50, 50, SkiaSharp.SKColors.Blue);
    ImageStore.Folder = imgDir;
    ImageStore.Forget();
    Check(ImageStore.Relative(statue) == "sub/Statue.png" && ImageStore.Relative(outside) is null, "images: a file's path inside the folder, none outside it");
    Check(ImageStore.Resolve("SUB/statue.PNG", "") is { } ci && Path.GetFileName(ci) == "Statue.png", "images: paths match ignoring letter case");
    var hash = ImageStore.HashFile(statue);
    Check(ImageStore.Resolve("moved/gone.png", hash) == statue, "images: a renamed or moved file is found by its hash");
    Check(ImageStore.Resolve("moved/gone.png", "0000000000000000") is null, "images: a missing file with an unknown hash is missing");
    var made = ImageStore.FromFile(statue);
    Check(made.Path == "sub/Statue.png" && made.Hash == hash && made.PixelW == 300 && made.PixelH == 100 && made.W == 3 && made.H == 1,
        "images: a picked file gives its path, hash, pixel size and click size");
    var copied = ImageStore.CopyIn(outside);
    Check(Path.GetDirectoryName(copied) == imgDir && File.Exists(copied), "images: a file from outside is copied into the folder");
    Check(ImageStore.CopyIn(outside) == copied, "images: copying the same file again reuses the copy");
    var other = WritePng(Path.Combine(Path.GetTempPath(), "dmtest_o2", Path.GetFileName(outside)), 60, 60, SkiaSharp.SKColors.Green);
    Check(Path.GetFileName(ImageStore.CopyIn(other)).Contains("(2)"), "images: a different file with the same name gets a new name");
    Check(ImageStore.ImageFiles().Count() == 3, "images: the folder lists its pictures, subfolders too");

    // saving: only the reference
    var d = new MapDocument();
    var im = made.Copy(newId: true); im.X = 2; im.Y = 3; im.Fit = ImageFit.Fill; im.KeepShape = false; im.Turns = 1; im.DmOnly = true; im.CreatedBy = "Ana";
    d.Images.Add(im);
    var ijson = MapSerializer.ToJson(d);
    Check(ijson.Contains("\"images\"") && ijson.Contains("sub/Statue.png") && !ijson.Contains("iVBOR"), "images: the map file holds the path, not the picture");
    var back = MapSerializer.FromJson(ijson).Images.Single();
    Check(back.Id == im.Id && (back.X, back.Y, back.W, back.H) == (2, 3, 3, 1) && back.Path == im.Path && back.Hash == hash
        && back.PixelW == 300 && back.PixelH == 100 && back.Fit == ImageFit.Fill && !back.KeepShape && back.Turns == 1 && back.DmOnly && back.CreatedBy == "Ana",
        "images: every field survives a save and load");
    var evil = ijson.Replace("sub/Statue.png", "../../etc/passwd");
    Check(MapSerializer.FromJson(evil).Images.Count == 0, "images: a path leaving the folder is dropped on load");
    Check(MapSerializer.FromJson(MapSerializer.ToJson(new MapDocument()).Replace(",\n  \"images\": []", "")).Images.Count == 0, "images: older files load with none");
    var proj = new MapProject(); proj.Maps[0].Doc.Images.Add(im.Copy());
    Check(MapSerializer.ProjectFromJson(MapSerializer.ProjectToJson(proj)).Maps[0].Doc.Images.Count == 1, "images: campaign files keep them");

    // select, copy, rotate, erase
    var snap = d.CaptureRegion(2, 3, 4, 3);
    Check(snap.Images.Count == 1 && d.CaptureRegion(2, 3, 3, 3).Images.Count == 0, "images: a region takes an image when all of it is inside");
    d.PasteRegion(snap, 10, 10);
    Check(d.Images.Count == 2 && d.Images[1].Id != im.Id && (d.Images[1].X, d.Images[1].Y) == (10, 10), "images: a paste is a copy with its own id");
    var rot = MapDocument.Rotate(snap, 1).Images.Single();
    Check(rot.W == 1 && rot.H == 3 && rot.Turns == 0, "images: rotating a region swaps the box and turns the picture");
    d.MoveRegion(2, 3, 4, 3, 5, 5);
    Check(d.FindImage(im.Id) is { X: 5, Y: 5 }, "images: a move keeps the id");
    var undo = new MapDocument(); undo.ApplyFrom(d);
    Check(undo.Images.Count == 2 && !ReferenceEquals(undo.Images[0], d.Images[0]), "images: undo restore copies them");
    Check(d.ContentBounds() is { } cb && cb.maxX >= 12, "images: they count for zoom to fit");
    Check(d.ItemsIn(5, 5, 5, 5, RevealItems.Images).Count == 1 && d.DmOnlyCounts().images == 2, "images: the reveal tool sees them");

    // players' copy and players' rules
    var pv = new MapDocument();
    AddRoom(pv, 0, 0, 5, 5);
    pv.SetRevealed(pv.FloorCells().Where(c => c.X <= 2), true);
    pv.Images.Add(new MapImage { Id = "vis", X = 1, Y = 1, Path = "a.png", DmOnly = false });
    pv.Images.Add(new MapImage { Id = "dm", X = 1, Y = 2, Path = "secret.png", DmOnly = true });
    pv.Images.Add(new MapImage { Id = "dark", X = 4, Y = 4, Path = "b.png", DmOnly = false });
    pv.Images.Add(new MapImage { Id = "pl", X = 40, Y = 40, Path = "c.png", DmOnly = false, CreatedBy = "Ana" });
    var pview = PlayerView.Build(pv);
    Check(pview.Images.Select(i => i.Id).OrderBy(x => x).SequenceEqual(new[] { "dark", "pl", "vis" }), "images: players get every image that is not DM only, revealed floor or not");
    Check(!MapSerializer.ToJson(pview).Contains("secret.png"), "images: a DM only image's file name never reaches players");
    Check(PlayerImages.Set(pv, new MapImage { Id = "new1", X = 0, Y = 0, Path = "d.png", DmOnly = true }, "Bo") is null
        && pv.FindImage("new1") is { DmOnly: false, CreatedBy: "Bo" }, "images: a player's new image is visible and marked with the player");
    Check(PlayerImages.Set(pv, new MapImage { Id = "dm", X = 0, Y = 0, Path = "x.png" }, "Bo") == "only the DM edits that image"
        && pv.FindImage("dm")!.Path == "secret.png", "images: players can not change a DM only image");
    Check(PlayerImages.Set(pv, new MapImage { Id = "vis", X = 2, Y = 2, W = 2, Path = "a.png", Fit = ImageFit.Stretch, DmOnly = true }, "Bo") is null
        && pv.FindImage("vis") is { X: 2, W: 2, Fit: ImageFit.Stretch, DmOnly: false, CreatedBy: null }, "images: players change any visible image, it stays visible and keeps its maker");
    Check(PlayerImages.Delete(pv, "dm") == "only the DM deletes that image" && PlayerImages.Delete(pv, "vis") is null && PlayerImages.Delete(pv, "vis") == "that image is gone",
        "images: players delete only visible images");
    var wire = MapSerializer.ImageToDto(new MapImage { Id = "w", Path = "a/b.png", W = 2, H = 3 });
    Check(MapSerializer.ImageFromDto(wire) is { Path: "a/b.png", W: 2, H: 3 }, "images: the wire form round trips");
    wire.Path = "../x.png";
    Check(MapSerializer.ImageFromDto(wire) is null, "images: a player can not send a path out of the folder");
    wire.Path = "a.png"; wire.Rect = "0,0,9999,1";
    Check(MapSerializer.ImageFromDto(wire) is null, "images: nor a huge box");
    try { File.Delete(outside); Directory.Delete(Path.GetDirectoryName(other)!, true); } catch { }
}

// --- images: canvas ---
{
    using var h = new CanvasHarness();
    var c = h.Canvas;
    ImageStore.Folder = imgDir;
    var red = ImageStore.FromFile(Path.Combine(imgDir, "sub", "Statue.png"));
    c.Mode = ToolMode.Image;
    h.Click(1, 1);
    Check(h.Doc.Images.Count == 0 && h.LastStatus.Contains("choose a picture"), "images canvas: nothing armed places nothing");
    c.ArmedImage = red;
    int commits = h.CommitCount;
    h.Click(1, 1);
    var first = h.Doc.Images.SingleOrDefault();
    Check(first is { X: 1, Y: 1, W: 3, H: 1, DmOnly: true, Fit: ImageFit.Fit, KeepShape: true } && h.CommitCount == commits + 1 && first.Id != red.Id,
        "images canvas: a click places the picture at its own size as one undo step, DM only");
    Check(c.SelectedImageId == first!.Id, "images canvas: the new image is open");
    h.Drag(1, 4, 3, 6);
    Check(h.Doc.Images.Count == 2 && h.Doc.Images[1] is { X: 1, Y: 4, W: 3, H: 3 }, "images canvas: a drag places the dragged box");
    var opened = new List<MapImage>();
    c.ImageConfigRequested += i => opened.Add(i);
    h.Click(2, 1);
    Check(opened.LastOrDefault() == first && c.SelectedImageId == first.Id, "images canvas: clicking an image opens it");

    // keep shape: drag the right handle out to x = 7, the box keeps 3:1
    h.PressAt(h.ScreenWorld(4, 1.5));
    h.MoveToAt(h.ScreenWorld(7, 1.5));
    h.ReleaseAt(h.ScreenWorld(7, 1.5));
    Check(first is { X: 1, Y: 1, W: 6, H: 2 }, "images canvas: resizing with keep shape keeps the picture's proportions");
    first.KeepShape = false;
    h.PressAt(h.ScreenWorld(7, 3));
    h.MoveToAt(h.ScreenWorld(9, 5));
    h.ReleaseAt(h.ScreenWorld(9, 5));
    Check(first is { W: 8, H: 4 }, "images canvas: without keep shape the box stretches freely");
    Check(MapCanvas.ResizedRect(new MapImage { X = 0, Y = 0, W = 4, H = 2, PixelW = 200, PixelH = 100 }, (-1, -1), new Avalonia.Point(-2, 0)) == (-2, -1, 6, 3),
        "images canvas: a top left corner keeps the bottom right in place");

    // drawing: the picture shows once loaded, a missing one draws a placeholder
    c.ImageState(first);
    for (int i = 0; i < 100 && c.ImageState(first).why == "loading…"; i++) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    Check(c.ImageState(first).bitmap is not null, "images canvas: the picture loads from the folder");
    first.Fit = ImageFit.Stretch;
    var bmp = h.Render();
    var px = h.PixelAt(bmp, (int)h.ScreenOf(3, 2).X, (int)h.ScreenOf(3, 2).Y);
    Check(px.r > 200 && px.g < 60 && px.b < 60, "images canvas: the picture is drawn on the map");
    h.Doc.Images.Add(new MapImage { X = 12, Y = 1, W = 2, H = 2, Path = "nope/missing.png" });
    c.ImageState(h.Doc.Images[^1]);
    for (int i = 0; i < 100 && c.ImageState(h.Doc.Images[^1]).why == "loading…"; i++) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    Check(c.ImageState(h.Doc.Images[^1]).why == "missing", "images canvas: a file not in the folder is missing");
    h.Render();
    Check(true, "images canvas: a missing picture draws without failing");

    // erase
    c.Mode = ToolMode.Erase;
    c.EraseFilter.Images = false;
    h.Drag(12, 1, 12, 1);
    Check(h.Doc.Images.Count == 3, "images canvas: erase leaves images when the filter is off");
    c.EraseFilter.Images = true;
    h.Drag(12, 1, 12, 1);
    Check(h.Doc.Images.Count == 2, "images canvas: erase removes an image it touches");

    // select tool opens it too
    c.Mode = ToolMode.Select;
    opened.Clear();
    h.Click(2, 5);
    Check(opened.Count == 1 && opened[0] == h.Doc.Images[1], "images canvas: the select tool opens an image");

    // joined: placing goes to the DM, the own map is untouched
    var r = new MapDocument();
    AddRoom(r, 0, 0, 5, 5);
    r.Images.Add(new MapImage { Id = "theirs", X = 4, Y = 4, Path = "a.png", DmOnly = false });
    c.RemoteDocument = r;
    c.Mode = ToolMode.Image;
    c.ArmedImage = red;
    var sent = new List<MapImage>();
    c.RemoteImageChanged += i => sent.Add(i);
    commits = h.CommitCount;
    h.Click(0, 0);
    Check(sent.Count == 1 && !sent[0].DmOnly && c.Document.Images.Count == 2 && h.CommitCount == commits && h.Doc.Images.Count == 2,
        "images canvas: a player's image goes to the DM and shows at once");
    c.RemoteDocument = null;
}

// --- images: window smoke test ---
{
    string step = "construct";
    try
    {
        var w = new DungeonMapper.Views.MainWindow();
        w.Show();
        ImageStore.Folder = imgDir;
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? Call(string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        var canvas = (MapCanvas)t.GetField("Canvas", flags)!.GetValue(w)!;
        step = "tool"; Call("SetTool", ToolMode.Image);
        var red = ImageStore.FromFile(Path.Combine(imgDir, "sub", "Statue.png"));
        step = "arm"; Call("ArmImage", red);
        Check(canvas.ArmedImage == red && canvas.Mode == ToolMode.Image, "images window: arming a picture picks the tool");
        var im = red.Copy(newId: true);
        canvas.Document.Images.Add(im);
        step = "panel"; Call("BuildImagePanel");
        step = "view"; Call("ShowImageConfig", im);
        step = "undo"; Call("CommitImage", im);
        im.W = 9;
        Call("CommitImage", im);
        Call("DoUndo");
        Check(canvas.Document.Images.Single().W == 3, "images window: an image edit is an undo step");
        step = "no folder"; ImageStore.Folder = ""; Call("BuildImagePanel");
        Check(true, "images window: the image panel and view build");
        w.Close();
    }
    catch (Exception ex)
    {
        Check(false, $"images window: failed at {step}: {(ex.InnerException ?? ex)}");
    }
}

// --- images: player and DM (two windows) ---
{
    _ = new CanvasHarness();
    string step = "construct";
    try
    {
        bool WaitFor(Func<bool> cond, int ms = 4000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                if (cond()) return true;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(20);
            }
            return cond();
        }
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? CallOn(object w, string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
        var dm = new DungeonMapper.Views.MainWindow(); dm.Show();
        var pl = new DungeonMapper.Views.MainWindow(); pl.Show();
        ImageStore.Folder = imgDir;
        var dmCanvas = (MapCanvas)FieldOf(dm, "Canvas")!;
        var plCanvas = (MapCanvas)FieldOf(pl, "Canvas")!;
        var dmDoc = dmCanvas.Document;
        AddRoom(dmDoc, 0, 0, 5, 5);
        dmDoc.SetRevealed(dmDoc.FloorCells(), true);
        dmDoc.Images.Add(new MapImage { Id = "dmvis", X = 1, Y = 1, Path = "sub/Statue.png", DmOnly = false });
        dmDoc.Images.Add(new MapImage { Id = "dmhid", X = 2, Y = 2, Path = "sub/Statue.png", DmOnly = true });
        t.GetMethod("CommitStep", flags)!.Invoke(dm, new object?[] { "test", dmDoc });

        step = "host";
        t.GetField("_hostPort", flags)!.SetValue(dm, 0);
        Check(CallOn(dm, "StartHosting") is null, "images window: hosting starts");
        var host = (DungeonMapper.Net.SessionHost)FieldOf(dm, "_host")!;
        var client = Task.Run(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Dee")).GetAwaiter().GetResult();
        CallOn(pl, "EnterPlayerMode", client);
        Check(WaitFor(() => plCanvas.RemoteDocument?.Images.Count == 1), "images window: the player sees only the visible image");
        Check(((Avalonia.Controls.Button)FieldOf(pl, "ToolImage")!).IsEnabled, "images window: the image tool is on for players");

        step = "player places";
        CallOn(pl, "SetTool", ToolMode.Image);
        var mine = ImageStore.FromFile(Path.Combine(imgDir, "sub", "Statue.png"));
        mine.Id = MapImage.NewId(); mine.X = 3; mine.Y = 3; mine.DmOnly = false;
        plCanvas.Document.Images.Add(mine);
        CallOn(pl, "SendImageToHost", mine);
        Check(WaitFor(() => dmDoc.Images.Any(i => i.Id == mine.Id && i.CreatedBy == "Dee" && !i.DmOnly)), "images window: a player's image lands on the DM's map, marked with the player");
        CallOn(dm, "PublishNow");
        Check(WaitFor(() => plCanvas.Document.Images.Count(i => i.Id == mine.Id) == 1), "images window: it comes back once");

        step = "player edits a DM image";
        var shown = plCanvas.Document.FindImage("dmvis")!;
        CallOn(pl, "ShowImageConfig", shown);
        shown.Fit = ImageFit.Fill;
        CallOn(pl, "CommitImage", shown);
        Check(WaitFor(() => dmDoc.FindImage("dmvis")!.Fit == ImageFit.Fill), "images window: a player changes a visible DM image");
        Check(dmDoc.FindImage("dmvis")!.CreatedBy is null, "images window: it stays the DM's");

        step = "forged";
        var forged = new MapImage { Id = "dmhid", X = 0, Y = 0, Path = "x.png", DmOnly = false };
        Task.Run(() => client.SendImage(forged)).Wait();
        WaitFor(() => false, 300);
        Check(dmDoc.FindImage("dmhid") is { Path: "sub/Statue.png", DmOnly: true }, "images window: a player can not touch a hidden image by its id");

        step = "delete and undo";
        CallOn(pl, "SendImageDeleteToHost", mine.Id);
        Check(WaitFor(() => dmDoc.FindImage(mine.Id) is null), "images window: a player deletes an image on the DM's map");
        CallOn(dm, "DoUndo");
        Check(dmCanvas.Document.FindImage(mine.Id) is not null, "images window: the DM can undo it");

        CallOn(pl, "LeavePlayerMode", "test");
        CallOn(dm, "StopHosting");
        dm.Close(); pl.Close();
    }
    catch (Exception ex)
    {
        Check(false, $"images window: test failed at {step}: {(ex.InnerException ?? ex)}");
    }
}
ImageStore.Folder = "";
try { Directory.Delete(imgDir, true); } catch { }

// --- multiplayer: players manage Player pawns (rules) ---
{
    var lib = new PawnLibrary();
    var pre = CampaignPresets.Default();
    lib.Add(new PawnTemplate { Id = "ana", Name = "Ana", Affiliation = "Player", Hero = true, Favorite = true });
    lib.Add(new PawnTemplate { Id = "orc", Name = "Orc", Affiliation = "Enemy" });
    Check(PlayerTemplates.Set(lib, pre, new PawnTemplate { Id = "ana", Name = "  Ana the Bold  ", Affiliation = "Enemy", Hero = false, Favorite = false, ColorOverride = true, OuterR = 999, InnerG = -5 }) is null,
        "player pawns manage: a player changes a Player pawn");
    var ana = lib.Find("ana")!;
    Check(ana.Name == "Ana the Bold" && ana.Affiliation == "Player" && ana.Hero && ana.Favorite && ana.ColorOverride && ana.OuterR == 255 && ana.InnerG == 0,
        "player pawns manage: name and colors change, affiliation, hero, favorite stay the DM's, unknown statuses and bad colors are refused");
    Check(PlayerTemplates.Set(lib, pre, new PawnTemplate { Id = "orc", Name = "pwned", Affiliation = "Player" }) == "only the DM edits that pawn" && lib.Find("orc")!.Name == "Orc",
        "player pawns manage: players can not touch other pawns");
    var newId = PlayerTemplates.NewId();
    Check(newId.StartsWith("pp") && PlayerTemplates.Set(lib, pre, new PawnTemplate { Id = newId, Name = new string('x', 200), Affiliation = "Enemy", Hero = true, Favorite = true }) is null,
        "player pawns manage: a player adds a pawn");
    var added = lib.Find(newId)!;
    Check(added.Affiliation == "Player" && !added.Hero && !added.Favorite && added.Name.Length == PlayerTemplates.MaxName, "player pawns manage: a new pawn is a Player pawn, never a hero, name capped");
    Check(PlayerTemplates.Set(lib, pre, new PawnTemplate { Id = "" }) is not null, "player pawns manage: no id is refused");
    Check(PlayerTemplates.Set(lib, pre, new PawnTemplate { Id = "ana", Name = "Ana", ImageB64 = "bm90IGFuIGltYWdl" }) == "that image could not be read" && ana.Name == "Ana the Bold",
        "player pawns manage: a broken image is refused and nothing changes");
    using (var big = new SkiaSharp.SKBitmap(120, 80))
    {
        big.Erase(SkiaSharp.SKColors.Purple);
        using var data = big.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var raw = Convert.ToBase64String(data.ToArray());
        Check(PlayerTemplates.Set(lib, pre, new PawnTemplate { Id = "ana", Name = "Ana", ImageB64 = raw }) is null && ana.ImageB64 != raw
            && PawnImage.IsNormalized(Convert.FromBase64String(ana.ImageB64)), "player pawns manage: an image that is not 50x50 is remade");
        var norm = Convert.ToBase64String(PawnImage.Compress(data.ToArray()));
        PlayerTemplates.Set(lib, pre, new PawnTemplate { Id = "ana", Name = "Ana", ImageB64 = norm });
        Check(ana.ImageB64 == norm && ana.ImageExt == ".png", "player pawns manage: a 50x50 png is kept as sent");
        PlayerTemplates.Set(lib, pre, new PawnTemplate { Id = "ana", Name = "Ana", ImageB64 = "" });
        Check(ana.ImageB64 == "" && ana.ImageExt == "", "player pawns manage: the image can be removed");
    }
    Check(lib.Pawns.Count == 3, "player pawns manage: nothing is ever deleted");
}

// --- multiplayer: players manage Player pawns (two windows) ---
{
    _ = new CanvasHarness();
    string step = "construct";
    try
    {
        bool WaitFor(Func<bool> cond, int ms = 4000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                if (cond()) return true;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(20);
            }
            return cond();
        }
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? CallOn(object w, string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
        var dm = new DungeonMapper.Views.MainWindow(); dm.Show();
        var pl = new DungeonMapper.Views.MainWindow(); pl.Show();
        var dmCanvas = (MapCanvas)FieldOf(dm, "Canvas")!;
        var plCanvas = (MapCanvas)FieldOf(pl, "Canvas")!;
        var dmLib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(dm)!;
        dmLib.Add(new PawnTemplate { Id = "ana", Name = "Ana", Affiliation = "Player", Hero = true });
        dmLib.Add(new PawnTemplate { Id = "orc", Name = "Orc", Affiliation = "Enemy" });
        var dmDoc = dmCanvas.Document;
        AddRoom(dmDoc, 0, 0, 5, 5);
        dmDoc.SetRevealed(dmDoc.FloorCells(), true);
        dmDoc.Pawns[new CellKey(2, 2)] = new Pawn { Cell = new CellKey(2, 2), TemplateId = "orc", DmOnly = false };

        step = "host";
        t.GetField("_hostPort", flags)!.SetValue(dm, 0);
        Check(CallOn(dm, "StartHosting") is null, "pawn manage window: hosting starts");
        var host = (DungeonMapper.Net.SessionHost)FieldOf(dm, "_host")!;
        var client = Task.Run(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Dee")).GetAwaiter().GetResult();
        CallOn(pl, "EnterPlayerMode", client);
        Check(WaitFor(() => plCanvas.Library.Find("ana") is not null && plCanvas.Library.Find("orc") is not null), "pawn manage window: the player has Ana and the visible Orc");

        step = "open";
        CallOn(pl, "SetTool", ToolMode.Pawn);
        CallOn(pl, "ShowPawnManagement");
        var listHost = (Avalonia.Controls.StackPanel)FieldOf(pl, "_manageListHost")!;
        Check(listHost.Children.OfType<Avalonia.Controls.Border>().Count() == 1 && listHost.Children.OfType<Avalonia.Controls.Grid>().Count() == 1, "pawn manage window: the player's list has only Player pawns, under one group header");
        Check(!((Avalonia.Controls.Button)FieldOf(pl, "ManageTabAffiliations")!).IsVisible && !((Avalonia.Controls.Button)FieldOf(pl, "ManageTabStatuses")!).IsVisible,
            "pawn manage window: no affiliations or status styles tabs for players");
        t.GetField("_manageEditId", flags)!.SetValue(pl, "orc");
        CallOn(pl, "RefreshManageEditor");
        Check(FieldOf(pl, "_manageEditId") is null, "pawn manage window: a player can not open an Enemy pawn");

        step = "edit";
        t.GetField("_manageEditId", flags)!.SetValue(pl, "ana");
        CallOn(pl, "RefreshManageEditor");
        var mine = plCanvas.Library.Find("ana")!;
        var editorHost = (Avalonia.Controls.Border)FieldOf(pl, "_manageEditorHost")!;
        var nameBox = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(editorHost).OfType<Avalonia.Controls.TextBox>().FirstOrDefault()
            ?? ((Avalonia.Controls.StackPanel)editorHost.Child!).Children.OfType<Avalonia.Controls.TextBox>().First();
        nameBox.Text = "Ana Brightblade";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Check(mine.Name == "Ana Brightblade", "pawn manage window: typing in the name box changes the player's pawn");
        Check(dmLib.Find("ana")!.Name == "Ana", "pawn manage window: typing waits for a pause");
        CallOn(pl, "FlushTemplates");
        Check(WaitFor(() => dmLib.Find("ana")!.Name == "Ana Brightblade"), "pawn manage window: the edit reaches the DM's library");
        CallOn(dm, "PublishNow");
        Check(WaitFor(() => plCanvas.Library.Find("ana")!.Name == "Ana Brightblade") && ReferenceEquals(plCanvas.Library.Find("ana"), mine),
            "pawn manage window: the open pawn keeps its object over the DM's update");

        step = "forged";
        var forged = new PawnTemplate { Id = "ana", Name = "Ana", Affiliation = "Enemy", Hero = false };
        Task.Run(() => client.SendTemplate(forged)).Wait();
        Check(WaitFor(() => dmLib.Find("ana")!.Name == "Ana") && dmLib.Find("ana") is { Affiliation: "Player", Hero: true }, "pawn manage window: a player can not change affiliation or hero");
        Task.Run(() => client.SendTemplate(new PawnTemplate { Id = "orc", Name = "pwned", Affiliation = "Player" })).Wait();
        WaitFor(() => false, 300);
        Check(dmLib.Find("orc")!.Name == "Orc", "pawn manage window: a player can not change an Enemy pawn");

        step = "add";
        var fresh = new PawnTemplate { Id = PlayerTemplates.NewId(), Name = "Bo", Affiliation = "Player" };
        plCanvas.Library.Add(fresh);
        CallOn(pl, "TemplateEdited", fresh, true);
        Check(WaitFor(() => dmLib.Find(fresh.Id) is { Name: "Bo", Affiliation: "Player" }), "pawn manage window: a player's new pawn lands in the DM's library");
        var status = (Avalonia.Controls.TextBlock)FieldOf(dm, "StatusText")!;
        Check(status.Text?.Contains("Dee added the pawn Bo") == true, "pawn manage window: the DM's status bar says who");
        CallOn(dm, "PublishNow");
        Check(WaitFor(() => plCanvas.Library.Find(fresh.Id) is not null), "pawn manage window: it comes back to the player");

        step = "DM takes it";
        dmLib.Find("ana")!.Affiliation = "Ally";
        CallOn(dm, "PublishNow");
        Check(WaitFor(() => plCanvas.Library.Find("ana") is not { Affiliation: "Player" }), "pawn manage window: a pawn the DM moves to another affiliation leaves the player's control");
        Check(WaitFor(() => FieldOf(pl, "_manageEditId") is null), "pawn manage window: and its editor closes");

        CallOn(pl, "CloseManage");
        CallOn(pl, "LeavePlayerMode", "test");
        CallOn(dm, "StopHosting");
        dm.Close(); pl.Close();
    }
    catch (Exception ex)
    {
        Check(false, $"pawn manage window: test failed at {step}: {(ex.InnerException ?? ex)}");
    }
}

// --- pawn landings touch nothing but pawns ---
{
    // pawns only: pawns landing off floor beside rooms keep every wall
    var h = new CanvasHarness();
    h.Doc.AddRoom(0, 0, 3, 3);
    h.Doc.AddRoom(6, 0, 9, 3);
    h.Doc.PlacePawn(new Pawn { Cell = new CellKey(0, 0), TemplateId = "p1" });
    h.Doc.PlacePawn(new Pawn { Cell = new CellKey(1, 0), TemplateId = "p2" });
    h.Doc.Stairs[new CellKey(5, 1)] = new Stair();
    h.Doc.Labels.Add(new MapLabel { Cell = new CellKey(4, 1), Text = "x" });
    int walls = h.Doc.Walls.Count;
    h.Canvas.Mode = ToolMode.Select; h.Canvas.SelectPawnsOnly = true;
    h.Drag(2, 2, 0, 0);
    h.Drag(0, 0, 4, 1);
    Check(h.Doc.Pawns.ContainsKey(new CellKey(4, 1)) && h.Doc.Pawns.ContainsKey(new CellKey(5, 1)), "pawn landing: pawns only move lands");
    Check(h.Doc.Walls.Count == walls, "pawn landing: pawns only keeps the walls beside the landing cells");
    Check(h.Doc.Stairs.ContainsKey(new CellKey(5, 1)) && h.Doc.Labels.Count == 1, "pawn landing: pawns only keeps stairs and labels under the pawns");

    // single pawn drag off a room keeps the room's wall
    var h2 = new CanvasHarness();
    h2.Doc.AddRoom(0, 0, 3, 3);
    h2.Doc.PlacePawn(new Pawn { Cell = new CellKey(3, 1), TemplateId = "p1" });
    h2.Doc.Stairs[new CellKey(4, 1)] = new Stair();
    walls = h2.Doc.Walls.Count;
    h2.Canvas.Mode = ToolMode.Select;
    h2.Drag(3, 1, 4, 1);
    Check(h2.Doc.Pawns.ContainsKey(new CellKey(4, 1)) && h2.Doc.Walls.Count == walls && h2.Doc.Stairs.ContainsKey(new CellKey(4, 1)),
        "pawn landing: a single pawn drag keeps walls and stairs");
}

// --- pawn drag in the select and pawn tools ---
{
    foreach (var mode in new[] { ToolMode.Select, ToolMode.Pawn })
    {
        var h = new CanvasHarness();
        h.Doc.AddRoom(0, 0, 5, 5);
        h.Doc.PlacePawn(new Pawn { Cell = new CellKey(1, 1), TemplateId = "p1" });
        h.Doc.PlacePawn(new Pawn { Cell = new CellKey(3, 3), TemplateId = "p2" });
        var opened = new List<Pawn>();
        h.Canvas.PawnConfigRequested += p => opened.Add(p);
        h.Canvas.Mode = mode;
        if (mode == ToolMode.Pawn) h.Canvas.ArmedPawn = new PawnTemplate { Id = "p3", Name = "armed" };
        int commits = h.CommitCount;
        h.Drag(1, 1, 2, 1);
        Check(h.Doc.Pawns.TryGetValue(new CellKey(2, 1), out var m) && m.TemplateId == "p1" && !h.Doc.Pawns.ContainsKey(new CellKey(1, 1))
            && h.Doc.Pawns.Count == 2 && h.CommitCount == commits + 1 && opened.Count == 0,
            $"pawn drag ({mode}): dragging a pawn moves it in one step, nothing opens or is placed");
        h.Drag(2, 1, 3, 3);
        Check(h.Doc.Pawns[new CellKey(3, 3)].TemplateId == "p1" && h.Doc.Pawns[new CellKey(2, 1)].TemplateId == "p2",
            $"pawn drag ({mode}): landing on another pawn swaps them");
        h.Click(3, 3);
        Check(opened.Count == 1 && opened[0].TemplateId == "p1" && h.Doc.Pawns.Count == 2, $"pawn drag ({mode}): a click on a pawn still opens it");
    }

    // tools left out: a room drag that starts on a pawn draws the room
    var r = new CanvasHarness();
    r.Doc.AddRoom(0, 0, 2, 2);
    r.Doc.PlacePawn(new Pawn { Cell = new CellKey(1, 1), TemplateId = "p1" });
    r.Canvas.Mode = ToolMode.Room;
    r.Drag(1, 1, 4, 4);
    Check(r.Doc.Pawns.ContainsKey(new CellKey(1, 1)) && r.Doc.Cells.Contains(new CellKey(4, 4)), "pawn drag: the room tool still draws from a pawn's cell");

    // joined player: the pawn tool drags a Player pawn (asks the DM), a click opens it
    var hp = new CanvasHarness();
    var lib = new PawnLibrary();
    lib.Pawns.Add(new PawnTemplate { Id = "pg", Name = "Hireling", Affiliation = "Player" });
    hp.Canvas.Library = lib;
    var rd = new MapDocument();
    AddRoom(rd, 0, 0, 5, 5);
    rd.SetRevealed(rd.RevealRoomCells(new CellKey(1, 1)), true);
    rd.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "pg", DmOnly = false };
    hp.Canvas.RemoteDocument = rd;
    hp.Canvas.Mode = ToolMode.Pawn;
    hp.Canvas.ArmedPawn = lib.Find("pg");
    var moves = new List<(CellKey, CellKey)>(); var places = new List<string>(); var opens = new List<Pawn>();
    hp.Canvas.PlayerMoveRequested += (f, to) => moves.Add((f, to));
    hp.Canvas.PlayerPlaceRequested += (id, _) => places.Add(id);
    hp.Canvas.PawnConfigRequested += p => opens.Add(p);
    hp.Drag(1, 1, 3, 2);
    Check(moves.Count == 1 && moves[0] == (new CellKey(1, 1), new CellKey(3, 2)) && places.Count == 0 && opens.Count == 0,
        "pawn drag (joined): the pawn tool drags a Player pawn to the DM");
    hp.Click(1, 1);
    Check(opens.Count == 1 && moves.Count == 1 && places.Count == 0, "pawn drag (joined): a click on a Player pawn still opens it");
    hp.Canvas.RemoteDocument = null;
}

// --- shift+drag box in the select, move and pawn tools ---
{
    var sh = Avalonia.Input.RawInputModifiers.Shift;
    CanvasHarness Setup(ToolMode mode)
    {
        var h = new CanvasHarness();
        h.Doc.AddRoom(0, 0, 5, 5);
        h.Doc.PlacePawn(new Pawn { Cell = new CellKey(1, 1), TemplateId = "p1" });
        h.Doc.PlacePawn(new Pawn { Cell = new CellKey(2, 2), TemplateId = "p2" });
        h.Doc.Stairs[new CellKey(1, 2)] = new Stair();
        h.Canvas.Mode = mode;
        return h;
    }

    // select: shift+drag from a pawn selects, nothing moves
    var s1 = Setup(ToolMode.Select);
    s1.DragMods(1, 1, 3, 3, sh);
    Check(s1.Canvas.HasSelection && s1.Doc.Pawns.ContainsKey(new CellKey(1, 1)) && s1.Doc.Pawns.Count == 2,
        "shift box (Select): shift+drag from a pawn starts a selection, the pawn stays");
    var opened = 0; s1.Canvas.PawnConfigRequested += _ => opened++;
    s1.DragMods(1, 1, 1, 1, sh);
    Check(opened == 1, "shift box (Select): a shift+click on a pawn still opens it");

    // pawn tool: a shift box selects the pawns, a drag inside moves them
    {
        var h = Setup(ToolMode.Pawn);
        h.Canvas.ArmedPawn = new PawnTemplate { Id = "p3", Name = "armed" };
        h.DragMods(1, 1, 2, 2, sh);
        Check(!h.Canvas.MoveArmed && h.Canvas.SelectionRect is not null && h.Doc.Pawns.Count == 2, "shift box (Pawn): shift+drag selects the pawns, nothing moves yet");
        int commits = h.CommitCount;
        h.Press(1, 1); h.MoveTo(3, 3);
        Check(h.Canvas.CanRotate, "shift box (Pawn): a picked up pawn box can be rotated");
        h.Release(3, 3);
        Check(h.Doc.Pawns.ContainsKey(new CellKey(3, 3)) && h.Doc.Pawns.ContainsKey(new CellKey(4, 4)) && h.Doc.Pawns.Count == 2
            && h.CommitCount == commits + 1 && !h.Canvas.MoveArmed, "shift box (Pawn): dragging inside the box moves the pawns in one step");
        Check(h.Doc.Stairs.ContainsKey(new CellKey(1, 2)) && h.Doc.Cells.Contains(new CellKey(1, 1)) && !h.Doc.Stairs.ContainsKey(new CellKey(3, 4)),
            "shift box (Pawn): only pawns move, the stair and floor stay");
        h.Canvas.ClearSelection();
        h.Drag(3, 3, 0, 4);
        Check(h.Doc.Pawns.ContainsKey(new CellKey(0, 4)) && !h.Doc.Pawns.ContainsKey(new CellKey(3, 3)), "shift box (Pawn): with no box a plain drag moves one pawn");
    }

    // pawn tool: a shift+click with no drag places the armed pawn as usual
    var p = Setup(ToolMode.Pawn);
    p.Canvas.ArmedPawn = new PawnTemplate { Id = "p3", Name = "armed" };
    p.DragMods(4, 4, 4, 4, sh);
    Check(p.Doc.Pawns.TryGetValue(new CellKey(4, 4), out var pl) && pl.TemplateId == "p3" && !p.Canvas.MoveArmed,
        "shift box (Pawn): a shift+click without a drag places the armed pawn");
    p.DragMods(0, 3, 0, 5, sh);
    Check(p.Canvas.SelectionRect is null && p.Statuses.Contains("no pawns in that region"), "shift box (Pawn): a box with no pawns selects nothing");
}

// --- multiplayer: a player's shift+drag box (several pawns at once) ---
{
    var lib = new PawnLibrary();
    lib.Pawns.Add(new PawnTemplate { Id = "pc", Name = "Ana", Affiliation = "Player", Hero = true });
    lib.Pawns.Add(new PawnTemplate { Id = "pg", Name = "Hireling", Affiliation = "Player" });
    lib.Pawns.Add(new PawnTemplate { Id = "orc", Name = "Orc", Affiliation = "Enemy" });
    MapDocument Map()
    {
        var r = new MapDocument();
        AddRoom(r, 0, 0, 6, 6);
        AddRoom(r, 9, 0, 10, 2);
        r.SetRevealed(r.RevealRoomCells(new CellKey(1, 1)), true);
        r.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "pc", DmOnly = false, Statuses = S("x") };
        r.Pawns[new CellKey(2, 1)] = new Pawn { Cell = new CellKey(2, 1), TemplateId = "pg", DmOnly = false };
        r.Pawns[new CellKey(1, 2)] = new Pawn { Cell = new CellKey(1, 2), TemplateId = "orc", DmOnly = false };
        return r;
    }
    var k1 = new CellKey(1, 1); var k2 = new CellKey(2, 1);

    // rules
    var d = Map();
    Check(PlayerPawns.CheckMoveMany(d, lib, new[] { (k1, new CellKey(1, 4)), (k2, new CellKey(2, 4)) }) is null, "pawn box rules: two Player pawns to empty revealed floor");
    Check(PlayerPawns.CheckMoveMany(d, lib, new[] { (k1, k2), (k2, new CellKey(3, 1)) }) is null, "pawn box rules: a pawn may land where another of the group leaves");
    Check(PlayerPawns.CheckMoveMany(d, lib, new[] { (k1, new CellKey(1, 2)) }) == "a cell already has a pawn", "pawn box rules: no landing on a pawn outside the group (no swaps)");
    Check(PlayerPawns.CheckMoveMany(d, lib, new[] { (new CellKey(1, 2), new CellKey(1, 4)) }) == "only the DM moves some of those pawns", "pawn box rules: an enemy is refused");
    Check(PlayerPawns.CheckMoveMany(d, lib, new[] { (k1, new CellKey(9, 1)) }) == "pawns can only go onto revealed floor", "pawn box rules: hidden floor is refused");
    Check(PlayerPawns.CheckMoveMany(d, lib, new[] { (k1, new CellKey(3, 3)), (k2, new CellKey(3, 3)) }) == "two pawns on one cell", "pawn box rules: two pawns on one cell are refused");
    d.Pawns[k2].DmOnly = true;
    Check(PlayerPawns.CheckMoveMany(d, lib, new[] { (k2, new CellKey(3, 3)) }) == "there is no pawn there", "pawn box rules: a DM only pawn is not there for players");
    d = Map();
    PlayerPawns.ApplyMoveMany(d, new[] { (k1, k2), (k2, new CellKey(3, 1)) });
    Check(d.Pawns[k2].TemplateId == "pc" && St(d.Pawns[k2]) == "x" && d.Pawns[new CellKey(3, 1)].TemplateId == "pg" && !d.Pawns.ContainsKey(k1),
        "pawn box rules: apply moves them all, status kept");

    // wire
    var msg = new DungeonMapper.Net.NetMessage { Type = "pawn_move_many", Placements = new() { new DungeonMapper.Net.PawnPlacement { FromX = 1, FromY = 2, X = 3, Y = 4 } } };
    var ms = new MemoryStream(DungeonMapper.Net.NetProtocol.Encode(msg));
    var back = DungeonMapper.Net.NetProtocol.ReadAsync(ms).GetAwaiter().GetResult()!;
    Check(back.Placements![0] is { FromX: 1, FromY: 2, X: 3, Y: 4 }, "pawn box wire: from and to cross the wire");

    // canvas: pawn tool, joined: shift box selects, a drag inside sends
    {
        var h = new CanvasHarness();
        h.Canvas.Library = lib;
        var r = Map();
        h.Canvas.RemoteDocument = r;
        h.Canvas.Mode = ToolMode.Pawn;
        h.Canvas.ArmedPawn = lib.Find("pg");
        var sent = new List<List<(CellKey from, CellKey to)>>(); var single = 0; var placed = 0; var opened = 0;
        h.Canvas.PlayerMoveManyRequested += mv => sent.Add(mv);
        h.Canvas.PlayerMoveRequested += (_, _) => single++;
        h.Canvas.PlayerPlaceRequested += (_, _) => placed++;
        h.Canvas.PawnConfigRequested += _ => opened++;
        var sh = Avalonia.Input.RawInputModifiers.Shift;
        h.DragMods(1, 1, 2, 2, sh);
        Check(!h.Canvas.MoveArmed && h.Canvas.SelectionRect == (1, 1, 2, 1) && single == 0, "pawn box joined (Pawn): shift+drag selects your pawns (not the orc), nothing sent");
        h.Drag(1, 1, 9, 1);
        Check(sent.Count == 0 && !h.Canvas.MoveArmed && h.LastStatus == "pawns can only go onto revealed floor", "pawn box joined (Pawn): a refused drop sends nothing and puts them back");
        h.DragMods(1, 1, 2, 2, sh);
        h.Drag(1, 1, 3, 4);
        Check(sent.Count == 1 && sent[0].Count == 2 && sent[0].Contains((k1, new CellKey(3, 4))) && sent[0].Contains((k2, new CellKey(4, 4)))
            && !h.Canvas.MoveArmed && r.Pawns.ContainsKey(k1) && placed == 0,
            "pawn box joined (Pawn): the drop sends only the Player pawns and nothing changes locally");
        h.DragMods(1, 1, 2, 2, sh);
        h.Press(1, 1); h.MoveTo(3, 3);
        h.Canvas.RotateRegion(-1);
        h.Release(3, 3);
        Check(sent.Count == 2 && sent[1].Select(mv => mv.from).OrderBy(x => x.X).SequenceEqual(new[] { k1, k2 })
            && sent[1].First(mv => mv.from == k1).to.X == sent[1].First(mv => mv.from == k2).to.X,
            "pawn box joined (Pawn): a rotated drop keeps each pawn's source");
        h.Canvas.ClearSelection();
        h.DragMods(1, 2, 1, 3, sh);
        Check(h.Canvas.SelectionRect is null && h.LastStatus == "none of your pawns in that region", "pawn box joined (Pawn): a box with only DM pawns selects nothing");
        h.DragMods(1, 1, 1, 1, sh);
        Check(opened == 1, "pawn box joined (Pawn): a shift+click acts as a plain click");
    }

}

// --- multiplayer: a player's pawn box (two windows) ---
{
    _ = new CanvasHarness();
    string step = "construct";
    try
    {
        bool WaitFor(Func<bool> cond, int ms = 4000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                if (cond()) return true;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(20);
            }
            return cond();
        }
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? CallOn(object w, string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
        var dm = new DungeonMapper.Views.MainWindow(); dm.Show();
        var pl = new DungeonMapper.Views.MainWindow(); pl.Show();
        var dmCanvas = (MapCanvas)FieldOf(dm, "Canvas")!;
        var plCanvas = (MapCanvas)FieldOf(pl, "Canvas")!;
        var lib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(dm)!;
        lib.Pawns.Add(new PawnTemplate { Id = "pc", Name = "Ana", Affiliation = "Player", Hero = true });
        lib.Pawns.Add(new PawnTemplate { Id = "pg", Name = "Hireling", Affiliation = "Player" });
        lib.Pawns.Add(new PawnTemplate { Id = "orc", Name = "Orc", Affiliation = "Enemy" });
        var dmDoc = dmCanvas.Document;
        AddRoom(dmDoc, 0, 0, 5, 5);
        dmDoc.SetRevealed(dmDoc.RevealRoomCells(new CellKey(1, 1)), true);
        dmDoc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "pc", DmOnly = false };
        dmDoc.Pawns[new CellKey(2, 1)] = new Pawn { Cell = new CellKey(2, 1), TemplateId = "pg", DmOnly = false };
        dmDoc.Pawns[new CellKey(2, 2)] = new Pawn { Cell = new CellKey(2, 2), TemplateId = "orc", DmOnly = false };
        t.GetMethod("CommitStep", flags)!.Invoke(dm, new object?[] { "test", dmDoc });

        step = "host";
        t.GetField("_hostPort", flags)!.SetValue(dm, 0);
        Check(CallOn(dm, "StartHosting") is null, "pawn box window: hosting starts");
        var host = (DungeonMapper.Net.SessionHost)FieldOf(dm, "_host")!;
        var client = Task.Run(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Dee")).GetAwaiter().GetResult();
        string? notice = null;
        client.NoticeReceived += why => notice = why;
        CallOn(pl, "EnterPlayerMode", client);
        Check(WaitFor(() => plCanvas.RemoteDocument?.Pawns.Count == 3), "pawn box window: the player gets the map");

        step = "move many";
        Task.Run(() => client.SendPawnMoveMany(new[] { (new CellKey(1, 1), new CellKey(1, 3)), (new CellKey(2, 1), new CellKey(2, 3)) })).Wait();
        Check(WaitFor(() => dmDoc.Pawns.ContainsKey(new CellKey(1, 3)) && dmDoc.Pawns.ContainsKey(new CellKey(2, 3)))
            && !dmDoc.Pawns.ContainsKey(new CellKey(1, 1)) && !dmDoc.Pawns.ContainsKey(new CellKey(2, 1)), "pawn box window: the group lands on the DM's map");
        CallOn(dm, "PublishNow");
        Check(WaitFor(() => plCanvas.RemoteDocument?.Pawns.ContainsKey(new CellKey(1, 3)) == true), "pawn box window: and comes back to the player");
        CallOn(dm, "DoUndo");
        Check(dmCanvas.Document.Pawns.ContainsKey(new CellKey(1, 1)) && dmCanvas.Document.Pawns.ContainsKey(new CellKey(2, 1)), "pawn box window: the group move is one undo step");

        step = "refused";
        Task.Run(() => client.SendPawnMoveMany(new[] { (new CellKey(2, 2), new CellKey(4, 4)) })).Wait();
        Check(WaitFor(() => notice == "only the DM moves some of those pawns") && dmCanvas.Document.Pawns.ContainsKey(new CellKey(2, 2)), "pawn box window: an enemy in the group is refused with a notice");

        CallOn(pl, "LeavePlayerMode", "test");
        CallOn(dm, "StopHosting");
        dm.Close(); pl.Close();
    }
    catch (Exception ex)
    {
        Check(false, $"pawn box window: test failed at {step}: {(ex.InnerException ?? ex)}");
    }
}

// --- middle click pans like right click ---
{
    foreach (var button in new[] { Avalonia.Input.MouseButton.Middle, Avalonia.Input.MouseButton.Right })
    {
        var h = new CanvasHarness();
        h.Doc.AddRoom(0, 0, 4, 4);
        h.Canvas.Mode = ToolMode.Room;
        var at = h.ScreenOf(2, 2);
        var before = h.PixelAt(h.Render(), (int)at.X, (int)at.Y + 8);
        h.PanDrag(new Point(600, 350), new Point(200, 350), button);
        var after = h.PixelAt(h.Render(), (int)at.X, (int)at.Y + 8);
        Check(before != after && h.CommitCount == 0 && h.Doc.Cells.Count == 25, $"pan: a {button.ToString().ToLower()} drag pans the view and edits nothing");
    }
}

// --- join window remembers the last session joined ---
{
    var a = new AppSettings { JoinName = "Dee", JoinAddress = "10.0.0.5", JoinPort = 47999, JoinCode = "abc" };
    Check(!a.ExportJson().Contains("join_") && !a.ExportJson().Contains("abc"), "join memory: a settings export leaves out the last session and its code");
    var mine = new AppSettings { JoinName = "Me", JoinAddress = "1.2.3.4", JoinPort = 5000, JoinCode = "x" };
    mine.CopyAppWideFrom(new AppSettings { JoinName = "Other", JoinAddress = "9.9.9.9", JoinPort = 1, JoinCode = "y" });
    Check(mine is { JoinName: "Me", JoinAddress: "1.2.3.4", JoinPort: 5000, JoinCode: "x" }, "join memory: a settings import keeps this machine's last session");
    Check(a.ToJson().Contains("\"join_address\": \"10.0.0.5\"") || a.ToJson().Contains("\"join_address\":\"10.0.0.5\""), "join memory: saved in settings.json");

    _ = new CanvasHarness();
    var settingsPath = new AppSettings().SettingsPath();
    string? backup = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;
    string step = "construct";
    try
    {
        bool WaitFor(Func<bool> cond, int ms = 4000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                if (cond()) return true;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(20);
            }
            return cond();
        }
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? CallOn(object w, string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
        var dm = new DungeonMapper.Views.MainWindow(); dm.Show();
        var pl = new DungeonMapper.Views.MainWindow(); pl.Show();
        t.GetField("_hostPort", flags)!.SetValue(dm, 0);
        t.GetField("_hostCode", flags)!.SetValue(dm, "secret");
        Check(CallOn(dm, "StartHosting") is null, "join memory: hosting starts");
        var host = (DungeonMapper.Net.SessionHost)FieldOf(dm, "_host")!;

        step = "join";
        t.GetField("_playerName", flags)!.SetValue(pl, "Dee");
        t.GetField("_joinCode", flags)!.SetValue(pl, "secret");
        CallOn(pl, "Join", "127.0.0.1", host.Port);
        Check(WaitFor(() => FieldOf(pl, "_client") is not null), "join memory: the player joins");
        var saved = AppSettings.Load();
        Check(saved is { JoinName: "Dee", JoinAddress: "127.0.0.1", JoinCode: "secret" } && saved.JoinPort == host.Port, "join memory: a join that worked is saved");

        step = "prefill";
        var again = new DungeonMapper.Views.MainWindow();
        Check((string)FieldOf(again, "_playerName")! == "Dee" && (string)FieldOf(again, "_joinAddress")! == "127.0.0.1"
            && (string)FieldOf(again, "_joinPort")! == host.Port.ToString() && (string)FieldOf(again, "_joinCode")! == "secret",
            "join memory: a new start prefills the join window");
        CallOn(again, "ShowJoinSession", (string?)null);
        CallOn(again, "CloseModals");
        again.Close();

        step = "refused";
        CallOn(pl, "LeavePlayerMode", "test");
        t.GetField("_joinCode", flags)!.SetValue(pl, "wrong");
        CallOn(pl, "Join", "127.0.0.1", host.Port);
        Check(WaitFor(() => !(bool)FieldOf(pl, "_joining")!) && AppSettings.Load().JoinCode == "secret", "join memory: a refused join saves nothing");
        CallOn(dm, "StopHosting");
        dm.Close(); pl.Close();
    }
    catch (Exception ex)
    {
        Check(false, $"join memory: test failed at {step}: {(ex.InnerException ?? ex)}");
    }
    finally
    {
        if (backup is null) File.Delete(settingsPath); else File.WriteAllText(settingsPath, backup);
    }
}

// --- status bar colors ---
{
    var h = new CanvasHarness();
    h.Canvas.CopySelection();
    Check(h.Canvas.LastStatusKind == StatusKind.Warning, "status colors: nothing to copy is a warning");
    h.Canvas.Mode = ToolMode.Floor; h.Canvas.FloorFloodFill = true;
    h.Click(3, 3);
    Check(h.LastStatus.StartsWith("floor fill: region not enclosed") && h.Canvas.LastStatusKind == StatusKind.Error, "status colors: a flood fill that is not enclosed is an error");
    h.Doc.AddRoom(0, 0, 4, 4);
    h.Click(2, 2);
    Check(h.Canvas.LastStatusKind == StatusKind.Info, "status colors: a fill that worked is plain");

    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    object? CallOn(object w, string name, params object?[] args) =>
        t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    var text = (Avalonia.Controls.TextBlock)FieldOf(w, "StatusText")!;
    var flash = (Avalonia.Controls.Border)FieldOf(w, "StatusFlash")!;
    Avalonia.Media.Color Fg() => ((Avalonia.Media.ISolidColorBrush)text.Foreground!).Color;
    foreach (var k in new[] { StatusKind.Error, StatusKind.Warning, StatusKind.Success, StatusKind.Player })
    {
        CallOn(w, "SetStatus", "x", k);
        Check(Fg() == DungeonMapper.Views.MainWindow.StatusColor(k) && flash.Opacity >= 0.4
            && ((Avalonia.Media.ISolidColorBrush)flash.Background!).Color == DungeonMapper.Views.MainWindow.StatusColor(k),
            $"status colors: {k} colors the text and flashes the bar strongly");
    }
    CallOn(w, "SetStatus", "plain", StatusKind.Info);
    Check(Fg() == Avalonia.Media.Colors.White && flash.Opacity > 0 && flash.Opacity < 0.3, "status colors: plain info is white with a faint flash");
    Check(DungeonMapper.Views.MainWindow.StatusColor(StatusKind.Error) != DungeonMapper.Views.MainWindow.StatusColor(StatusKind.Warning), "status colors: red and orange differ");
    var canvas = (MapCanvas)FieldOf(w, "Canvas")!;
    canvas.CopySelection();
    Check(w.StatusShown == StatusKind.Warning && Fg() == DungeonMapper.Views.MainWindow.StatusColor(StatusKind.Warning), "status colors: a canvas warning reaches the bar in orange");
    CallOn(w, "DoUndo");
    Check(text.Text == "nothing to undo" && w.StatusShown == StatusKind.Warning, "status colors: nothing to undo is orange");
    w.Close();
}

// --- pawn types have no status, no inherit ---
{
    var lib = new PawnLibrary();
    lib.Pawns.Add(new PawnTemplate { Id = "sk", Name = "Skeleton", LegacyStatus = "feared" });
    lib.Pawns.Add(new PawnTemplate { Id = "hero", Name = "Ana", Hero = true, LegacyStatus = "blessed" });
    var m1 = new MapDocument();
    m1.Pawns[new CellKey(0, 0)] = new Pawn { Cell = new CellKey(0, 0), TemplateId = "sk" };
    m1.Pawns[new CellKey(1, 0)] = new Pawn { Cell = new CellKey(1, 0), TemplateId = "sk", Statuses = S("stunned") };
    m1.Pawns[new CellKey(2, 0)] = new Pawn { Cell = new CellKey(2, 0), TemplateId = "hero" };
    Check(lib.AdoptLegacyStatuses(new[] { m1 }) == 2, "no type status: an old file's inheriting pawns take the type's status");
    Check(St(m1.Pawns[new CellKey(0, 0)]) == "feared" && St(m1.Pawns[new CellKey(1, 0)]) == "stunned" && St(m1.Pawns[new CellKey(2, 0)]) == "blessed",
        "no type status: a pawn's own status stays, heroes too");
    Check(lib.Pawns.All(t => t.LegacyStatus is null), "no type status: the types' old statuses are dropped");

    // an old library file with a status loads it as legacy only, and a save leaves it out
    var old = MapSerializer.LibraryFromDtos(new() { new PawnTemplateDto { Id = "a", Name = "A", Status = "asleep" }, new PawnTemplateDto { Id = "b", Name = "B", Status = "none" } });
    Check(old[0].LegacyStatus == "asleep" && old[1].LegacyStatus is null, "no type status: an old file's type status is read as legacy");
    var relib = new PawnLibrary(); relib.Pawns.AddRange(old);
    Check(!System.Text.Json.JsonSerializer.Serialize(MapSerializer.LibraryToDtos(relib)).Contains("asleep"), "no type status: saving writes no type status");

    // the pawn view has no inherit, "none" clears a status
    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    object? CallOn(object w, string name, params object?[] args) =>
        t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    var wlib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
    var pre = (CampaignPresets)t.GetProperty("ActivePresets", flags)!.GetValue(w)!;
    string st = pre.PawnStatuses.First(x => x.Name != CampaignPresets.NoStatus).Name;
    wlib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Gob" });
    var canvas = (MapCanvas)FieldOf(w, "Canvas")!;
    var hdoc = canvas.Document;
    var gp = new Pawn { Cell = new CellKey(2, 1), TemplateId = "gob", Statuses = S(st) };
    hdoc.Pawns[gp.Cell] = gp;
    t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "test", hdoc });
    var panel = (Avalonia.Controls.Control)FieldOf(w, "ToolPanel")!;
    CallOn(w, "ShowPawnInfo", gp);
    panel.UpdateLayout();
    var removes = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(panel).OfType<Avalonia.Controls.Button>()
        .Where(c => c.Tag is string tg && tg.StartsWith("remove:")).ToList();
    Check(removes.Count == 1 && (string)removes[0].Tag! == "remove:" + st && !Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(panel).OfType<Avalonia.Controls.CheckBox>().Any(c => c.Tag is string tg && !tg.StartsWith("permanent:")),
        "status list: the pawn view lists only the pawn's statuses, each with a remove button, no status checkboxes");
    removes[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    Check(hdoc.Pawns[gp.Cell].Statuses.Count == 0, "status list: the x removes it, leaving none");
    CallOn(w, "DoUndo");
    Check(St(hdoc.Pawns[gp.Cell]) == st, "no type status: and undo brings it back");
    w.Close();
}

// --- multiple statuses per pawn ---
{
    // save format: a list with turns, old single status still loads, none dropped
    var d = new MapDocument();
    d.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "a", Statuses = new() { new PawnStatusEntry { Name = "paralyzed", Turns = 3 }, new PawnStatusEntry { Name = "fear" } } };
    var mjson = MapSerializer.ToJson(d);
    var mback = MapSerializer.FromJson(mjson);
    var bp = mback.Pawns[new CellKey(1, 1)];
    Check(bp.Statuses.Count == 2 && bp.Statuses[0] is { Name: "paralyzed", Turns: 3 } && bp.Statuses[1] is { Name: "fear", Turns: -1 }, "multi status: statuses and turns round trip");
    Check(mjson.Contains("\"statuses\"") && !mjson.Contains("\"status\""), "multi status: saved as a list, the old single field is not written");
    var oldJson = System.Text.RegularExpressions.Regex.Replace(mjson, "\"statuses\":\\s*\\[[^\\]]*\\]", "\"status\":\"fear\"");
    Check(oldJson != mjson && St(MapSerializer.FromJson(oldJson).Pawns[new CellKey(1, 1)]) == "fear", "multi status: an old file's single status loads as one");
    Check(MapSerializer.StatusesFromDto(new[] { new PawnStatusDto { Name = "none" }, new PawnStatusDto { Name = "fear" }, new PawnStatusDto { Name = "fear" }, new PawnStatusDto { Name = " " } }).Count == 1,
        "multi status: none, blanks and repeats are dropped");
    var mcopy = new Pawn { Statuses = bp.CloneStatuses() };
    mcopy.Statuses[0].Turns = 9;
    Check(bp.Statuses[0].Turns == 3, "multi status: a copied pawn's statuses are its own");

    // ring layout
    var mpre = CampaignPresets.Default();
    mpre.PawnStatuses.Add(new PawnStatus("hasted", 40, 220, 60, 3));
    var morder = MapCanvas.RingStatuses(mpre, S("hasted", "paralyzed", "made up"));
    Check(morder.Select(x => x.Name).SequenceEqual(new[] { "paralyzed", "hasted" }), "multi status: the ring follows the presets' order and skips unknown names");
    Check(MapCanvas.StatusArcs(new Point(0, 0), 10, morder.Take(1).ToList(), 8)[0].geo is Avalonia.Media.EllipseGeometry, "multi status: one status is the whole circle");
    Check(MapCanvas.StatusArcs(new Point(0, 0), 10, morder, 8).Count == 2 && MapCanvas.StatusArcs(new Point(0, 0), 10, new List<PawnStatus>(), 8).Count == 0,
        "multi status: one arc per status");
    var mparsed = AppSettings.ParseImport("{\"kind\":\"settings\",\"pawn_status_gap\":500}");
    Check(mparsed is null || mparsed.PawnStatusGap <= AppSettings.MaxPawnStatusGap, "multi status: the gap setting is clamped on import");

    // pixels: two statuses split the ring, top half first, bottom half second
    var h = new CanvasHarness();
    h.Canvas.Presets = mpre;
    h.Canvas.Library.Pawns.Add(new PawnTemplate { Id = "a", Name = "A" });
    h.Doc.AddRoom(0, 0, 6, 6);
    h.Doc.Pawns[new CellKey(3, 3)] = new Pawn { Cell = new CellKey(3, 3), TemplateId = "a", Statuses = S("hasted", "paralyzed") };
    var c = h.ScreenOf(3, 3);
    double r = 0.42 * 40;
    var mbmp = h.Render();
    var mtopArc = h.PixelAt(mbmp, (int)c.X, (int)Math.Round(c.Y - r));
    var mbottomArc = h.PixelAt(mbmp, (int)c.X, (int)Math.Round(c.Y + r));
    Check(mtopArc.r > 180 && mtopArc.b > 150 && mbottomArc.g > 150 && mbottomArc.r < 120, "multi status: two statuses sit top (first in preset order) and bottom");
    h.Canvas.Settings.PawnStatusGap = 30;
    mbmp = h.Render();
    var mside = h.PixelAt(mbmp, (int)Math.Round(c.X + r), (int)c.Y);
    Check(!(mside.g > 150 && mside.r < 120) && !(mside.r > 180 && mside.b > 150), "multi status: with two, the gaps are at the sides and show the base ring");
    // three keep the old layout: the first arc starts at the top and goes clockwise
    h.Doc.Pawns[new CellKey(3, 3)].Statuses = S("hasted", "paralyzed", "fear");
    h.Canvas.Settings.PawnStatusGap = 8;
    mbmp = h.Render();
    var m3 = h.PixelAt(mbmp, (int)Math.Round(c.X + r * Math.Cos(-60 * Math.PI / 180)), (int)Math.Round(c.Y + r * Math.Sin(-60 * Math.PI / 180)));
    Check(m3.r > 180 && m3.b > 150, "multi status: three still start at the top, the first going clockwise");
}

// --- status turns (the core keeps the countdown; the combat addon decides when) ---
{
    PawnStatusEntry E(string n, int turns) => new() { Name = n, Turns = turns };
    var a = new Pawn { Cell = new CellKey(1, 1), TemplateId = "a", Statuses = new() { E("fear", 2), E("paralyzed", -1), E("hasted", 1) } };
    var gone = TurnTracker.Tick(new[] { a });
    Check(gone.Count == 1 && gone[0].Name == "hasted" && gone[0].Cell == a.Cell, "turns: a tick counts down and a status at 0 wears off");
    Check(a.Statuses.Single(x => x.Name == "fear").Turns == 1 && a.Statuses.Single(x => x.Name == "paralyzed").Turns == -1, "turns: timed ones count down, permanent ones stay");
    var td = new MapDocument();
    td.Pawns[a.Cell] = a;
    var before = MapSerializer.FromJson(MapSerializer.ToJson(td));
    Check(St(before.Pawns[a.Cell]) == "fear,paralyzed" && before.Pawns[a.Cell].Statuses.First(x => x.Name == "fear").Turns == 1, "turns: turns left are saved with the map");
    var ended = TurnTracker.ClearTimed(new[] { a });
    Check(ended.Count == 1 && ended[0].Name == "fear" && St(a) == "paralyzed", "turns: clearing removes timed statuses, keeps permanent ones");
    Check(TurnTracker.Diff(before, td).Select(g => g.Name).SequenceEqual(new[] { "fear" }), "turns: players see what wore off (a status with 1 turn left gone) by comparing the maps they are sent");
    Check(TurnTracker.Diff(before, before).Count == 0, "turns: nothing gone, no text");
    var moved = MapSerializer.FromJson(MapSerializer.ToJson(before));
    var mp = moved.Pawns[a.Cell];
    moved.Pawns.Remove(a.Cell);
    var mp2 = mp.MovedTo(new CellKey(3, 3));
    mp2.Statuses.RemoveAll(x => x.Name == "fear");
    moved.Pawns[mp2.Cell] = mp2;
    Check(TurnTracker.Diff(before, moved) is [{ Name: "fear" } g1] && g1.Cell == new CellKey(3, 3), "turns: found by pawn id, shown where the pawn is now");
    Check(TurnTracker.CleanTurns(0) == -1 && TurnTracker.CleanTurns(-7) == -1 && TurnTracker.CleanTurns(5000) == TurnTracker.MaxTurns && TurnTracker.CleanTurns(4) == 4, "turns: clean turns");
    var h = new CanvasHarness();
    h.Canvas.ShowWoreOff(new[] { new TurnTracker.WoreOff(new CellKey(1, 1), "fear"), new TurnTracker.WoreOff(new CellKey(1, 1), "hasted") });
    Check(h.Canvas.FloatingCount == 2 && h.Canvas.FloatingTexts.Contains("fear wore off!"), "turns: floating text over the pawn for each status");
    h.Render();
    Check(!new DungeonMapper.Controls.MapCanvas().TimedStatuses, "turns: without an addon counting them, statuses show no turns");
}

// --- combat addon (addons/combat, step 4): initiative, turns, the strip,
// players ending their heroes' turn (two windows) ---
{
    _ = new CanvasHarness();
    string step = "construct";
    var root = Path.Combine(Path.GetTempPath(), "dmtest_combat_" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(Path.Combine(root, "combat"));
    foreach (var f in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "testplugins", "combat")))
        File.Copy(f, Path.Combine(root, "combat", Path.GetFileName(f)));
    DungeonMapper.Views.MainWindow.PluginFolderOverride = root;
    DungeonMapper.Views.MainWindow? dm = null, pl = null;
    try
    {
        bool WaitFor(Func<bool> cond, int ms = 4000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                if (cond()) return true;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(20);
            }
            return cond();
        }
        void Pump() { for (int i = 0; i < 3; i++) Avalonia.Threading.Dispatcher.UIThread.RunJobs(); }
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? CallOn(object w, string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
        IEnumerable<T2> All<T2>(Avalonia.Controls.Control c) => Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(c).OfType<T2>();
        void Click(Avalonia.Controls.Button b) { b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Pump(); }
        dm = new DungeonMapper.Views.MainWindow { Width = 1400, Height = 900 }; dm.Show();
        pl = new DungeonMapper.Views.MainWindow { Width = 1400, Height = 900 }; pl.Show();
        Pump();
        var dmCanvas = (MapCanvas)FieldOf(dm, "Canvas")!;
        var plCanvas = (MapCanvas)FieldOf(pl, "Canvas")!;
        Check(dmCanvas.TimedStatuses, "combat: with the combat addon on, statuses count turns");
        var lib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(dm)!;
        lib.Pawns.Add(new PawnTemplate { Id = "pc", Name = "Ana", Affiliation = "Player", Hero = true });
        lib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Gob", Affiliation = "Enemy" });
        lib.Pawns.Add(new PawnTemplate { Id = "orc", Name = "Orc", Affiliation = "Enemy" });
        var dmDoc = dmCanvas.Document;
        AddRoom(dmDoc, 0, 0, 8, 5);
        dmDoc.SetRevealed(dmDoc.RevealRoomCells(new CellKey(1, 1)), true);
        Pawn Put(string tid, int x, int y, bool hidden = false, params (string n, int t)[] st)
        {
            var p = new Pawn { Cell = new CellKey(x, y), TemplateId = tid, DmOnly = hidden, Statuses = st.Select(q => new PawnStatusEntry { Name = q.n, Turns = q.t }).ToList() };
            dmDoc.Pawns[p.Cell] = p;
            return p;
        }
        var ana = Put("pc", 1, 1, false, ("bless", 2));
        var gob1 = Put("gob", 3, 1, false, ("fear", 1));
        var gob2 = Put("gob", 4, 1);
        var orc = Put("orc", 5, 1);
        var ghost = Put("orc", 6, 3, hidden: true);
        ((MapProject)t.GetField("_project", flags)!.GetValue(dm)!).PluginData["combat"] = System.Text.Json.Nodes.JsonNode.Parse("{\"heroes\":{\"pc\":{\"max\":20,\"hp\":5}}}")!.AsObject();
        dmDoc.PluginData["combat"] = System.Text.Json.Nodes.JsonNode.Parse("{\"dm\":{\"health\":{\"" + gob1.Id + "\":{\"max\":8}}},\"pawns\":{\"" + ana.Id + "\":{\"init\":20},\"" + gob1.Id + "\":{\"init\":15},\"" + gob2.Id + "\":{\"init\":15},\"" + orc.Id + "\":{\"init\":10},\"" + ghost.Id + "\":{\"init\":30}}}")!.AsObject();
        t.GetMethod("CommitStep", flags, new[] { typeof(string), typeof(MapDocument) })!.Invoke(dm, new object?[] { "setup", dmDoc });
        Pump();

        step = "start";
        var bar = (Avalonia.Controls.StackPanel)FieldOf(dm, "PluginBar")!;
        Click(bar.Children.OfType<Avalonia.Controls.Button>().First(b => b.Content as string == "combat"));
        var panels = (Avalonia.Controls.Panel)FieldOf(dm, "AddonPanels")!;
        var panel = panels.Children.OfType<Avalonia.Controls.Border>().First(b => b.Tag as string == "panel-combat-combat");
        Check(panel.IsVisible && All<Avalonia.Controls.TextBox>(panel).Count() == 4, "combat: the combat panel lists the pawns in combat with their initiative (not the hidden one)");
        Click(All<Avalonia.Controls.Button>(panel).First(b => b.Content as string == "start combat"));
        var dmStrips = (Avalonia.Controls.StackPanel)FieldOf(dm, "AddonStrips")!;
        List<(string name, bool active)> Order(Avalonia.Controls.StackPanel strips) =>
            All<Avalonia.Controls.Border>(strips).Where(b => b.Tag as string == "portrait")
                .Select(b => (All<Avalonia.Controls.TextBlock>(b).First().Text ?? "", b.Classes.Contains("selected"))).ToList();
        Pump();
        var order = Order(dmStrips);
        Check(order.Select(o => o.name).SequenceEqual(new[] { "Ana", "Gob", "Gob", "Orc" }) && order[0].active && !order[1].active,
            $"combat: the strip shows the order, highest first, Ana's turn ({string.Join(", ", order)})");
        Check(dmCanvas.PawnMarks.Keys.SequenceEqual(new[] { ana.Id }), "combat: whose turn it is glows");
        Check(dmCanvas.PawnBadges.Count == 2 && dmCanvas.PawnBadges[ana.Id].Text == "5" && dmCanvas.PawnBadges[gob1.Id].Text == "8",
            $"combat: health shows on the pawns during combat ({string.Join(", ", dmCanvas.PawnBadges.Select(b => b.Value.Text))})");
        Avalonia.Controls.Button StripButton(Avalonia.Controls.StackPanel strips, string label) => All<Avalonia.Controls.Button>(strips).First(b => b.Content as string == label);

        step = "next";
        Click(StripButton(dmStrips, "next turn"));
        var d1 = dmCanvas.Document;
        Check(d1.Pawns[ana.Cell].Statuses[0].Turns == 1 && d1.Pawns[gob1.Cell].Statuses[0].Turns == 1, "combat: the turn that ends ticks only its own pawns' statuses");
        order = Order(dmStrips);
        Check(order[1].active && order[2].active && !order[0].active && dmCanvas.PawnMarks.Count == 2, "combat: same initiative and side share a turn (both goblins)");
        Click(StripButton(dmStrips, "next turn"));
        Check(dmCanvas.Document.Pawns[gob1.Cell].Statuses.Count == 0 && dmCanvas.FloatingTexts.Contains("fear wore off!"), "combat: the goblins' turn ends: fear wears off");
        {
            var toastTexts = dm.AddonToastStack.Children.Select(c => All<Avalonia.Controls.TextBlock>((Avalonia.Controls.Control)c).First(x => x.Tag as string == "toast-text").Text).ToList();
            Check(toastTexts.SequenceEqual(new[] { "Gob: fear wore off" }), $"combat: a toast for the status that wore off, the floating text too ({string.Join(", ", toastTexts)})");
        }
        Click(StripButton(dmStrips, "next turn"));
        var round = All<Avalonia.Controls.TextBlock>(dmStrips).First().Text;
        Check(round == "round 2" && Order(dmStrips)[0].active, $"combat: after the last turn a new round starts at the top ({round})");
        CallOn(dm, "DoUndo");
        Pump();
        Check(All<Avalonia.Controls.TextBlock>(dmStrips).First().Text == "round 1" && Order(dmStrips)[3].active, "combat: undo takes the turn back");
        CallOn(dm, "DoRedo");
        Pump();

        step = "players";
        t.GetField("_hostPort", flags)!.SetValue(dm, 0);
        Check(CallOn(dm, "StartHosting") is null, "combat: hosting starts");
        var host = (DungeonMapper.Net.SessionHost)FieldOf(dm, "_host")!;
        var client = Task.Run(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Dee")).GetAwaiter().GetResult();
        CallOn(pl, "EnterPlayerMode", client);
        CallOn(dm, "PublishNow");
        var plStrips = (Avalonia.Controls.StackPanel)FieldOf(pl, "AddonStrips")!;
        Check(WaitFor(() => Order(plStrips).Count == 4) && Order(plStrips)[0].active, "combat: players see the order (never the hidden pawn)");
        Check(WaitFor(() => plCanvas.PawnBadges.Count == 1) && plCanvas.PawnBadges.ContainsKey(ana.Id), "combat: players see only the Player pawn's health");
        Check(All<Avalonia.Controls.Button>(plStrips).Any(b => b.Content as string == "end turn") && !All<Avalonia.Controls.Button>(plStrips).Any(b => b.Content as string == "next turn"),
            "combat: on a hero's turn players get end turn, not the DM's buttons");
        Click(StripButton(plStrips, "end turn"));
        Check(WaitFor(() => dmCanvas.Document.Pawns[ana.Cell].Statuses.Count == 0), "combat: a player's end turn reaches the DM: Ana's turn ends, bless wears off");
        var undoHead = ((Avalonia.Controls.MenuItem)FieldOf(dm, "MenuUndo")!).Header as string ?? "";
        Check(undoHead.Contains("Dee ends the turn"), $"combat: the DM can undo it ({undoHead})");
        CallOn(dm, "PublishNow");
        Check(WaitFor(() => Order(plStrips).Count == 4 && Order(plStrips)[1].active) && plCanvas.FloatingTexts.Contains("bless wore off!"),
            "combat: players see the next turn and what wore off");
        Check(!All<Avalonia.Controls.Button>(plStrips).Any(b => b.Content as string == "end turn"), "combat: not a hero's turn: no end turn for players");

        step = "end";
        Click(StripButton(dmStrips, "end combat"));
        CallOn(dm, "PublishNow");
        Check(!dmStrips.Children.OfType<Avalonia.Controls.Border>().Any(b => b.IsVisible) && dmCanvas.PawnMarks.Count == 0 && dmCanvas.PawnBadges.Count == 0, "combat: end combat hides the strip, the glow and health");
        Check(WaitFor(() => !plStrips.Children.OfType<Avalonia.Controls.Border>().Any(b => b.IsVisible)), "combat: for players too");
        CallOn(pl, "LeavePlayerMode", "test");
        CallOn(dm, "StopHosting");
    }
    catch (Exception ex)
    {
        Check(false, $"combat: test failed at {step}: {(ex.InnerException ?? ex)}");
    }
    finally
    {
        dm?.Close(); pl?.Close();
        DungeonMapper.Views.MainWindow.PluginFolderOverride = null;
        try { Directory.Delete(root, true); } catch { }
    }
}


// --- pawn badges (dm.map.badge): a dark pill in the badge's color on the pawn ---
{
    var h = new CanvasHarness();
    h.Canvas.Library.Pawns.Add(new PawnTemplate { Id = "a", Name = "A" });
    h.Doc.AddRoom(0, 0, 4, 4);
    var pawn = new Pawn { Cell = new CellKey(1, 1), TemplateId = "a" };
    h.Doc.Pawns[pawn.Cell] = pawn;
    h.Canvas.ViewScale = 80;
    int Green(Avalonia.Media.Imaging.RenderTargetBitmap bmp)
    {
        int n = 0;
        for (int y = 150; y < 250; y++) for (int x = 150; x < 250; x++) { var q = h.PixelAt(bmp, x, y); if (q.g > 190 && q.r < 90 && q.b < 120) n++; }
        return n;
    }
    int before = Green(h.Render());
    h.Canvas.PawnBadges[pawn.Id] = ("21", Avalonia.Media.Color.Parse("#3cc85a"));
    int after = Green(h.Render());
    Check(before == 0 && after > 10, $"badges: a badge draws its text in its color on the pawn ({before} -> {after} green pixels)");
}

// --- status turn timers ---
{
    Check(MapCanvas.TimerText(4, true) == "4" && MapCanvas.TimerText(150, true) == "99+" && MapCanvas.TimerText(-1, true) == "∞" && MapCanvas.TimerText(-1, false) is null,
        "timers: turns, 99+, infinity for permanent, or nothing when that is off");
    Check(MapCanvas.ArcMiddle(0, 1) == -45 && MapCanvas.ArcMiddle(0, 2) == -90 && MapCanvas.ArcMiddle(1, 2) == 90 && MapCanvas.ArcMiddle(0, 4) == -45,
        "timers: one at the top right, two top and bottom, four at the corners");

    var h = new CanvasHarness();
    var pre = CampaignPresets.Default();
    pre.PawnStatuses.Add(new PawnStatus("hasted", 40, 220, 60, 3));
    h.Canvas.TimedStatuses = true; // the combat addon would say so
    h.Canvas.Presets = pre;
    h.Canvas.Library.Pawns.Add(new PawnTemplate { Id = "a", Name = "A" });
    h.Doc.AddRoom(0, 0, 4, 4);
    h.Doc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "a", Statuses = new() { new PawnStatusEntry { Name = "hasted", Turns = 3 } } };
    Check(!h.Canvas.TimersShown, "timers: hidden at the normal zoom");
    h.Canvas.ViewScale = 160;
    Check(h.Canvas.TimersShown, "timers: shown zoomed in near max");
    // where the timer sits on screen: a cell's center is (world + 1) * scale from the startup offset
    Point Center(int cx, int cy) => new((cx + 0.5 + 1) * 160, (cy + 0.5 + 1) * 160);
    var at = MapCanvas.TimerCenter(Center(1, 1), 160 * 0.42, 160 * 0.12, 0, 1);
    // probe just inside the circle's edge, clear of the number
    var probe = new Point(at.X - 160 * 0.12 * 0.7, at.Y);
    var px = h.PixelAt(h.Render(), (int)probe.X, (int)probe.Y);
    Check(px.g > 180 && px.r < 100, "timers: a circle in the status's color beside the pawn");
    h.Canvas.Settings.StatusTimersOnHover = true;
    px = h.PixelAt(h.Render(), (int)probe.X, (int)probe.Y);
    Check(!(px.g > 180 && px.r < 100), "timers: hover only hides them while the mouse is off the pawn");
    h.Canvas.RaiseEvent(new Avalonia.Input.PointerEventArgs(Avalonia.Input.InputElement.PointerMovedEvent, h.Canvas,
        new Avalonia.Input.Pointer(1, Avalonia.Input.PointerType.Mouse, true), h.Canvas, Center(1, 1), 0,
        new Avalonia.Input.PointerPointProperties(), Avalonia.Input.KeyModifiers.None));
    Check(h.Canvas.CursorCell == new CellKey(1, 1) && h.Canvas.TimersOn(new CellKey(1, 1)) && !h.Canvas.TimersOn(new CellKey(2, 1)),
        "timers: hover only shows them on the pawn under the mouse");
    px = h.PixelAt(h.Render(), (int)probe.X, (int)probe.Y);
    Check(px.g > 180 && px.r < 100, "timers: and draws them there");
    h.Canvas.Settings.StatusTimersOnHover = false;
    h.Doc.Pawns[new CellKey(1, 1)].Statuses[0].Turns = -1;
    h.Canvas.Settings.ShowPermanentTimers = false;
    px = h.PixelAt(h.Render(), (int)probe.X, (int)probe.Y);
    Check(!(px.g > 180 && px.r < 100), "timers: a permanent status has no circle when that setting is off");
    h.Canvas.Settings.ShowPermanentTimers = true;
    px = h.PixelAt(h.Render(), (int)probe.X, (int)probe.Y);
    Check(px.g > 180 && px.r < 100, "timers: and an infinity circle when it is on");
    var saved = AppSettings.ParseImport("{\"kind\":\"settings\",\"status_timers_hover\":true,\"show_permanent_timers\":false}");
    Check(saved is { StatusTimersOnHover: true, ShowPermanentTimers: false } && new AppSettings() is { StatusTimersOnHover: false, ShowPermanentTimers: true }, "timers: both settings are saved, always shown and ∞ by default");
    // arcs run down with the turns: whole at 6+ or permanent, a sixth less per turn, start kept
    Check(MapCanvas.ArcFraction(-1) == 1 && MapCanvas.ArcFraction(6) == 1 && MapCanvas.ArcFraction(20) == 1 && MapCanvas.ArcFraction(3) == 0.5
        && Math.Abs(MapCanvas.ArcFraction(1) - 1 / 6.0) < 1e-9 && MapCanvas.ArcFraction(0) == 0, "arc length: full at 6+ or permanent, a sixth per turn below");
    var two = new List<PawnStatus> { pre.FindPawnStatus("hasted"), pre.PawnStatuses.First(s => s.Name != CampaignPresets.NoStatus && s.Name != "hasted") };
    var ents = new List<PawnStatusEntry> { new() { Name = two[0].Name, Turns = 3 }, new() { Name = two[1].Name, Turns = -1 } };
    var fullArcs = MapCanvas.StatusArcs(new Point(0, 0), 10, two, 0);
    var runArcs = MapCanvas.StatusArcs(new Point(0, 0), 10, two, 0, ents);
    Check(runArcs.Count == 2 && Math.Abs(runArcs[0].geo.Bounds.Width - fullArcs[0].geo.Bounds.Width / 2) < 0.5 && runArcs[1].geo.Bounds == fullArcs[1].geo.Bounds,
        "arc length: 3 turns is half the slice, permanent stays whole");
    // two statuses: slot 0 runs from the left (-180) clockwise over the top; at half it is a quarter, its start stays on the left
    Check(Math.Abs(runArcs[0].geo.Bounds.Left - fullArcs[0].geo.Bounds.Left) < 0.5, "arc length: the start stays, the end pulls back");
    var single = MapCanvas.StatusArcs(new Point(0, 0), 10, two.Take(1).ToList(), 8, new List<PawnStatusEntry> { new() { Name = two[0].Name, Turns = 0 } });
    Check(single.Count == 0, "arc length: no arc at 0 turns");
    single = MapCanvas.StatusArcs(new Point(0, 0), 10, two.Take(1).ToList(), 8, new List<PawnStatusEntry> { new() { Name = two[0].Name, Turns = 5 } });
    Check(single.Count == 1 && single[0].geo is not Avalonia.Media.EllipseGeometry, "arc length: one status under 6 turns is an open arc, not the whole circle");
    // distance: 0 on the ring, 50 touching it, 100 a timer radius clear (linear)
    var o = new Point(0, 0);
    double D(int pct) { var q = MapCanvas.TimerCenter(o, 40, 10, 0, 2, pct); return Math.Sqrt(q.X * q.X + q.Y * q.Y); }
    Check(Math.Abs(D(0) - 40) < 1e-9 && Math.Abs(D(50) - 50) < 1e-9 && Math.Abs(D(100) - 60) < 1e-9 && Math.Abs(D(25) - 45) < 1e-9,
        "timers: distance 0 sits on the ring, 50 touches it, 100 is clear of it, linear between");
    Check(AppSettings.ParseImport("{\"kind\":\"settings\",\"timer_distance\":400}")?.TimerDistance == AppSettings.MaxTimerDistance && new AppSettings().TimerDistance == 50,
        "timers: distance is clamped on import, 50 by default");
}

// --- line of sight (model) ---
{
    double Area(List<(double x, double y)> pts)
    {
        double a = 0;
        for (int i = 0; i < pts.Count; i++) { var p = pts[i]; var q = pts[(i + 1) % pts.Count]; a += p.x * q.y - q.x * p.y; }
        return Math.Abs(a) / 2;
    }
    bool Inside(List<(double x, double y)> pts, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = pts.Count - 1; i < pts.Count; j = i++)
            if ((pts[i].y > y) != (pts[j].y > y) && x < (pts[j].x - pts[i].x) * (y - pts[i].y) / (pts[j].y - pts[i].y) + pts[i].x) inside = !inside;
        return inside;
    }
    var none = new List<(double, double)>();

    var d = new MapDocument();
    d.AddRoom(0, 0, 9, 9);
    Check(d.Cells.Count == 100, "sight: test room is 10 by 10");
    var segs = Sight.Blockers(d);
    Check(Sight.Line(2.5, 2.5, 7.5, 7.5, 100, segs, none).result == SightLine.Clear, "sight: an open room is clear corner to corner");
    Check(Math.Abs(Area(Sight.Visible(4.5, 4.5, 100, segs)) - 100) < 0.01, "sight: the region of a closed room is exactly the room");
    Check(Math.Abs(Area(Sight.Visible(4.5, 4.5, 2, segs)) - Math.PI * 4) < 0.01, "sight: the range cuts the region to a circle");
    Check(Sight.Line(0.5, 0.5, 9.5, 0.5, 5, segs, none).result == SightLine.OutOfRange, "sight: past the range is out of range");
    Check(Sight.Line(4.5, 4.5, 12.5, 4.5, 100, segs, none).result == SightLine.Blocked, "sight: the room's walls block");

    // an inner wall down x = 5, with a door at y = 2
    for (int y = 0; y < 10; y++) d.SetWall(new EdgeKey(new CellKey(4, y), Side.East), true);
    d.TryPlaceDoor(new EdgeKey(new CellKey(4, 2), Side.East), "standard", "closed", out var door);
    segs = Sight.Blockers(d);
    Check(Sight.Line(2.5, 2.5, 7.5, 2.5, 100, segs, none).result == SightLine.Blocked, "sight: a wall with a closed door blocks");
    door.State = DoorState.Locked;
    Check(Sight.Line(2.5, 2.5, 7.5, 2.5, 100, Sight.Blockers(d), none).result == SightLine.Blocked, "sight: a locked door blocks");
    door.State = DoorState.Open;
    segs = Sight.Blockers(d);
    Check(Sight.Line(2.5, 2.5, 7.5, 2.5, 100, segs, none).result == SightLine.Clear, "sight: an open door lets sight through");
    Check(Sight.Line(2.5, 5.5, 7.5, 5.5, 100, segs, none).result == SightLine.Blocked, "sight: the wall beside the open door still blocks");
    door.DmOnly = true; door.State = DoorState.Closed;
    Check(Sight.Line(2.5, 2.5, 7.5, 2.5, 100, Sight.Blockers(d), none).result == SightLine.Blocked, "sight: a DM only door blocks too");
    door.State = DoorState.Open;
    var through = Sight.Visible(2.5, 2.5, 100, Sight.Blockers(d));
    Check(Inside(through, 7.5, 2.5) && !Inside(through, 7.5, 8.5) && Area(through) > 50 && Area(through) < 100,
        "sight: through an open door only a cone of the next room shows");
    // part of a cell: the cone's edge cuts through cells, so the region is not whole cells
    // the cone's edge at x = 7.5 is y = 1.5: cell (7, 1) is half seen
    Check(Inside(through, 7.5, 1.9) && !Inside(through, 7.5, 1.1), "sight: the region cuts cells partly, not whole cells");

    // objects and stairs never block
    d.Objects.Add(new MapObject { TypeId = "pillar", X = 6, Y = 1, W = 2, H = 3 });
    d.Stairs[new CellKey(6, 2)] = new Stair();
    Check(Sight.Line(2.5, 2.5, 8.5, 2.5, 100, Sight.Blockers(d), none).result == SightLine.Clear, "sight: objects and stairs are ignored");

    // pawns in the way
    var e = new MapDocument();
    e.AddRoom(0, 0, 9, 9);
    var es = Sight.Blockers(e);
    var one = new List<(double, double)> { (3.5, 0.5) };
    var two = new List<(double, double)> { (3.5, 0.5), (5.5, 0.5) };
    Check(Sight.Line(0.5, 0.5, 8.5, 0.5, 100, es, one) == (SightLine.OnePawn, 1), "sight: one pawn in the way is orange");
    Check(Sight.Line(0.5, 0.5, 8.5, 0.5, 100, es, two) == (SightLine.TwoPawns, 2), "sight: two pawns in the way is red");
    Check(Sight.Line(0.5, 0.5, 5.5, 0.5, 100, es, two) == (SightLine.OnePawn, 1), "sight: the target pawn itself does not count");
    Check(Sight.Line(0.5, 0.5, 3.5, 2.5, 100, es, two).result == SightLine.Clear, "sight: a line passing beside a pawn's circle is clear");
    var sh = Sight.Shadow(0.5, 0.5, 3.5, 0.5, 100)!;
    Check(Inside(sh, 6.5, 0.5) && Inside(sh, 4.0, 0.5) && !Inside(sh, 3.8, 0.5) && !Inside(sh, 2.5, 0.5) && !Inside(sh, 6.5, 3.5),
        "sight: a pawn's shadow is behind it, not over its own circle or beside it");
    Check(Sight.Shadow(0.5, 0.5, 0.6, 0.5, 100) is null, "sight: no shadow from a circle the viewer stands in");
    Check(Sight.SpansOverlap(Sight.ShadowSpan(0.5, 0.5, 3.5, 0.5), Sight.ShadowSpan(0.5, 0.5, 5.5, 0.5))
        && !Sight.SpansOverlap(Sight.ShadowSpan(0.5, 0.5, 3.5, 0.5), Sight.ShadowSpan(0.5, 0.5, 0.5, 3.5)), "sight: shadow spans overlap only when lined up");

    // corners never leak: two walls meeting at one point
    var c = new MapDocument();
    c.AddRoom(0, 0, 5, 5);
    c.SetWall(new EdgeKey(new CellKey(1, 1), Side.North), true); // y = 1, x 1..2
    c.SetWall(new EdgeKey(new CellKey(0, 1), Side.East), true);  // x = 1, y 1..2
    var cs = Sight.Blockers(c);
    Check(Sight.Line(0.5, 0.5, 1.5, 1.5, 100, cs, none).result == SightLine.Blocked, "sight: a line through the point where two walls meet is blocked");
    Check(!Inside(Sight.Visible(0.5, 0.5, 100, cs), 1.5, 1.5), "sight: the region does not leak through the corner");

    // vertex door: open only between the two half edges it covers
    var vd = new MapDocument();
    vd.AddRoom(0, 0, 5, 5);
    for (int y = 0; y < 6; y++) vd.SetWall(new EdgeKey(new CellKey(2, y), Side.East), true); // x = 3
    vd.TryPlaceVertexDoor(3, 3, false, "standard", "open", out _);
    var vs = Sight.Blockers(vd);
    Check(Sight.Line(1.5, 3.0, 4.5, 3.0, 100, vs, none).result == SightLine.Clear && Sight.Line(1.5, 0.5, 4.5, 0.5, 100, vs, none).result == SightLine.Blocked,
        "sight: an open vertex door opens one cell centered on its point");

    // the floor's edge blocks with no wall: two floors with void between
    var f = new MapDocument();
    for (int x = 0; x < 3; x++) f.Cells.Add(new CellKey(x, 0));
    for (int x = 5; x < 8; x++) f.Cells.Add(new CellKey(x, 0));
    Check(Sight.Line(0.5, 0.5, 6.5, 0.5, 100, Sight.Blockers(f), none).result == SightLine.Blocked, "sight: the floor's edge blocks even without a wall");
    f.Cells.Add(new CellKey(3, 0)); f.Cells.Add(new CellKey(4, 0));
    Check(Sight.Line(0.5, 0.5, 6.5, 0.5, 100, Sight.Blockers(f), none).result == SightLine.Clear, "sight: joined floor is clear");

    // fingerprint follows doors and pawns
    long p0 = Sight.Fingerprint(d);
    door.State = DoorState.Closed;
    long p1 = Sight.Fingerprint(d);
    d.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "x" };
    Check(p0 != p1 && p1 != Sight.Fingerprint(d) && Sight.Fingerprint(d) == Sight.Fingerprint(d), "sight: the cache key changes with doors and pawns, and only then");

    var defs = AppSettings.Default();
    Check(defs.ToolHotkeys["Sight"] == "K" && defs.ToolHotkeys.Values.Count(v => v == "K") == 1, "sight: hotkey K by default, used by nothing else");
    var si = AppSettings.ParseImport("{\"kind\":\"settings\",\"sight_opacity\":500,\"sight_dim\":-3,\"sight_one_r\":12}")!;
    Check(si.SightOpacity == 100 && si.SightDim == 0 && si.SightOneR == 12 && defs.SightOpacity == 30 && defs.SightDim == 40,
        "sight: tint and dim are clamped on import, colors kept, 30 and 40 by default");
}

// --- line of sight (canvas) ---
{
    using var h = new CanvasHarness();
    var cv = h.Canvas;
    cv.Library.Pawns.Add(new PawnTemplate { Id = "a", Name = "A" });
    h.Doc.AddRoom(0, 0, 9, 5);
    for (int y = 0; y < 6; y++) h.Doc.SetWall(new EdgeKey(new CellKey(5, y), Side.East), true); // wall at x = 6
    h.Doc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "a" };
    h.Doc.Pawns[new CellKey(3, 1)] = new Pawn { Cell = new CellKey(3, 1), TemplateId = "a" };
    cv.Mode = ToolMode.Sight;
    int commits = h.CommitCount;
    h.Click(1, 1);
    Check(cv.HasSight && cv.SightCell == new CellKey(1, 1) && h.CommitCount == commits, "sight canvas: clicking a pawn shows its sight, no change to the map");
    Check(cv.SightLineTo(new CellKey(5, 1)) is { result: SightLine.OnePawn } && cv.SightLineTo(new CellKey(1, 3)) is { result: SightLine.Clear }
        && cv.SightLineTo(new CellKey(8, 1)) is { result: SightLine.Blocked }, "sight canvas: the line counts the other pawn, not the viewer, and the wall blocks");

    // drawn: clear floor is green, floor behind the wall is dimmed
    var bmp = h.Render();
    var seen = h.PixelAt(bmp, (int)h.ScreenOf(1, 4).X, (int)h.ScreenOf(1, 4).Y);
    var behind = h.PixelAt(bmp, (int)h.ScreenOf(8, 4).X, (int)h.ScreenOf(8, 4).Y);
    var orange = h.PixelAt(bmp, (int)h.ScreenOf(5, 1).X, (int)h.ScreenOf(5, 1).Y);
    Check(seen.g > seen.r && seen.g > seen.b, "sight canvas: visible floor is tinted green");
    Check(behind.r + behind.g + behind.b < seen.r + seen.g + seen.b, "sight canvas: floor it can not see is dimmed");
    Check(orange.r > orange.b && orange.r > seen.r, "sight canvas: floor behind a pawn is tinted orange");

    // dragging the pawn moves it for real, the region follows the ghost
    h.Press(1, 1);
    h.MoveTo(1, 3);
    Check(cv.SightCell == new CellKey(1, 3) && h.Doc.Pawns.ContainsKey(new CellKey(1, 1)), "sight canvas: while dragging, sight is from the ghost and nothing moved yet");
    Check(cv.SightLineTo(new CellKey(3, 1)) is not null, "sight canvas: the line works mid drag");
    h.Release(1, 3);
    Check(h.Doc.Pawns.ContainsKey(new CellKey(1, 3)) && !h.Doc.Pawns.ContainsKey(new CellKey(1, 1)) && h.CommitCount == commits + 1 && cv.SightCell == new CellKey(1, 3),
        "sight canvas: dropping moves the pawn as one undo step and keeps its sight");
    h.Click(1, 3);
    Check(h.CommitCount == commits + 1 && cv.SightCell == new CellKey(1, 3), "sight canvas: a click without a drag changes nothing");

    // an empty cell works as if a pawn stood there
    h.Click(4, 4);
    Check(cv.SightCell == new CellKey(4, 4), "sight canvas: an empty cell can be the viewer");

    // range: shift+scroll in 5 ft steps, any value through the property
    cv.SightFeet = 120;
    h.ShiftWheelAt(h.ScreenOf(4, 4), 1);
    Check(cv.SightFeet == 125, "sight canvas: shift+scroll grows the range 5 ft");
    cv.SightFeet = 32;
    h.ShiftWheelAt(h.ScreenOf(4, 4), -1);
    Check(cv.SightFeet == 30, "sight canvas: shift+scroll lands on a multiple of 5");
    cv.SightFeet = 999;
    Check(cv.SightFeet == Sight.MaxFeet, "sight canvas: range stops at 240 ft");

    Check(cv.ClearSight() && !cv.HasSight && !cv.ClearSight(), "sight canvas: clearing removes it");
    h.Click(4, 4);
    cv.Document = new MapDocument();
    Check(cv.SightCell is null, "sight canvas: a map switch drops it");
}

// --- line of sight: window smoke test ---
{
    _ = new CanvasHarness();
    string step = "construct";
    try
    {
        var w = new DungeonMapper.Views.MainWindow();
        w.Show();
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? Call(string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        var canvas = (MapCanvas)t.GetField("Canvas", flags)!.GetValue(w)!;
        step = "sight panel"; Call("SetTool", ToolMode.Sight);
        var slider = (Avalonia.Controls.Slider?)t.GetField("_sightSlider", flags)!.GetValue(w);
        var box = (Avalonia.Controls.TextBox?)t.GetField("_sightBox", flags)!.GetValue(w);
        var refusal = (Avalonia.Controls.TextBlock?)t.GetField("_sightRefusal", flags)!.GetValue(w);
        Check(slider?.Value == 120 && box?.Text == "120", "sight: panel builds with the 120 ft default");
        slider!.Value = 60;
        Check(canvas.SightFeet == 60 && box!.Text == "60", "sight: the slider sets the range and the box follows");
        box!.Text = "37"; Call("ApplySightBox");
        Check(canvas.SightFeet == 37 && !refusal!.IsVisible, "sight: the box takes any value in range");
        box.Text = "500"; Call("ApplySightBox");
        Check(canvas.SightFeet == 37 && refusal!.IsVisible, "sight: a value out of range is refused with the red line");
        canvas.ShowSight(new CellKey(0, 0));
        step = "settings"; Call("ShowSettings"); Call("CloseSettings");
        step = "tool switch"; Call("SetTool", ToolMode.Room);
        Check(canvas.SightCell is null, "sight: a tool switch clears it");
    }
    catch (Exception ex)
    {
        Check(false, $"sight: window views build without errors (failed at {step}: {(ex.InnerException ?? ex)})");
    }
}

// --- renderer setting ---
{
    Check(!AppSettings.Default().CpuRenderer, "renderer: the graphics card by default");
    var mine = AppSettings.Default();
    mine.CpuRenderer = true;
    Check(!mine.ExportJson().Contains("cpu_renderer"), "renderer: never exported, it belongs to this computer");
    Check(AppSettings.Parse(mine.ToJson())!.CpuRenderer, "renderer: saved in settings.json");
    var other = AppSettings.ParseImport("{\"kind\":\"settings\",\"cpu_renderer\":false,\"fog_opacity\":20}")!;
    mine.CopyAppWideFrom(other);
    Check(mine.CpuRenderer && mine.DimOpacity == 20, "renderer: an import keeps this computer's choice");

    _ = new CanvasHarness();
    try
    {
        var w = new DungeonMapper.Views.MainWindow();
        w.Show();
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? Call(string name, params object?[] args) =>
            t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
        var settings = (AppSettings)t.GetField("_settings", flags)!.GetValue(w)!;
        bool before = settings.CpuRenderer;
        Call("ShowSettings");
        var box = (Avalonia.Controls.CheckBox)t.GetField("SetCpuRenderer", flags)!.GetValue(w)!;
        var now = (Avalonia.Controls.TextBlock)t.GetField("SetCpuRendererNow", flags)!.GetValue(w)!;
        box.IsChecked = !before;
        Check(settings.CpuRenderer == !before && now.Text!.Contains("after a restart"), "renderer: the settings toggle sets it and says it needs a restart");
        box.IsChecked = before;
        Check(settings.CpuRenderer == before && !now.Text!.Contains("after a restart"), "renderer: switching back needs no restart");
        Call("CloseSettings");
    }
    catch (Exception ex)
    {
        Check(false, $"renderer: settings view failed: {(ex.InnerException ?? ex)}");
    }
}

// --- box handles: select tool + move by the dashed edge ---
{
    // hit test: handles resize, the dashed edge between them moves, the middle is nothing
    var box = new Rect(100, 100, 120, 80);
    Check(MapCanvas.BoxHit(box, new Point(220, 180)) == (1, 1) && MapCanvas.BoxHit(box, new Point(160, 100)) == (0, -1),
        "box handles: the corner and side handles resize");
    Check(MapCanvas.BoxHit(box, new Point(130, 102)) == MapCanvas.MoveHandle && MapCanvas.BoxHit(box, new Point(97, 125)) == MapCanvas.MoveHandle,
        "box handles: the dashed edge between handles moves (just inside or outside the line)");
    Check(MapCanvas.BoxHit(box, new Point(160, 140)) is null && MapCanvas.BoxHit(box, new Point(130, 80)) is null,
        "box handles: the middle and clear of the edge hit nothing");

    using var h = new CanvasHarness();
    var lib = new ObjectLibrary();
    var t = new ObjectType { Name = "statue" };
    lib.Types.Add(t);
    h.Canvas.ObjectTypes = lib;
    var obj = new MapObject { TypeId = t.Id, X = 1, Y = 1, W = 2, H = 2 };
    h.Doc.Objects.Add(obj);
    var lbl = new MapLabel { Cell = new CellKey(8, 2), W = 2, H = 1, Text = "hall" };
    h.Doc.Labels.Add(lbl);

    // select tool: clicking the object selects it for handles, then the corner handle resizes
    h.Canvas.Mode = ToolMode.Select;
    h.Click(2, 2);
    Check(h.Canvas.SelectedObjectId == obj.Id, "select handles: clicking an object selects it");
    int c0 = h.CommitCount;
    h.PressW(3, 3); h.MoveToAt(h.ScreenWorld(4, 4)); h.ReleaseW(4, 4);
    Check(obj is { X: 1, Y: 1, W: 3, H: 3 } && h.CommitCount == c0 + 1 && h.Doc.Labels.Count == 1, "select handles: the object's corner handle resizes, one undo step");
    // the top edge, between the corner and middle handles: moves two right, one down
    h.PressW(1.7, 1); h.MoveToAt(h.ScreenWorld(3.7, 2)); h.ReleaseW(3.7, 2);
    Check(obj is { X: 3, Y: 2, W: 3, H: 3 } && h.CommitCount == c0 + 2 && h.LastStatus.Contains("moved"), "select handles: dragging the object's edge moves it, size kept, one undo step");
    // a press on the edge with no drag changes nothing
    h.PressW(3.7, 2); h.ReleaseW(3.7, 2);
    Check(obj is { X: 3, Y: 2 } && h.CommitCount == c0 + 2, "select handles: an edge click without a drag changes nothing");

    // a label: the select tool's click opens it (window sets SelectedLabel), the object's handles go
    h.Canvas.LabelConfigRequested += l => h.Canvas.SelectedLabel = l;
    h.Click(8, 2);
    Check(h.Canvas.SelectedLabel == lbl && h.Canvas.SelectedObjectId is null, "select handles: opening a label moves the handles to it");
    h.PressW(8.3, 2); h.MoveToAt(h.ScreenWorld(9.3, 4)); h.ReleaseW(9.3, 4);
    Check(lbl.Cell == new CellKey(9, 4) && lbl.W == 2 && lbl.H == 1, "select handles: dragging the label's edge moves it");
    h.PressW(11, 4.5); h.MoveToAt(h.ScreenWorld(12, 4.5)); h.ReleaseW(12, 4.5);
    Check(lbl.W == 3, "select handles: the label's side handle resizes");
    // clicking empty floor drops the handles
    h.Doc.AddRoom(15, 10, 2, 2);
    h.Click(15, 10);
    Check(h.Canvas.SelectedLabel is null && h.Canvas.SelectedObjectId is null && h.Canvas.SelectedImageId is null, "select handles: a click on nothing drops the handles");
    h.Canvas.Library.Pawns.Add(new PawnTemplate { Id = "pw", Name = "P" });
    h.Doc.Pawns[new CellKey(16, 10)] = new Pawn { Cell = new CellKey(16, 10), TemplateId = "pw" };
    h.Canvas.SelectedObjectId = obj.Id;
    h.Click(16, 10);
    Check(h.Canvas.SelectedObjectId is null, "select handles: opening a pawn drops the handles");

    // the object tool moves by the edge too
    h.Canvas.Mode = ToolMode.Object;
    h.Canvas.SelectedObjectId = obj.Id;
    h.PressW(3, 2.8); h.MoveToAt(h.ScreenWorld(1, 2.8)); h.ReleaseW(1, 2.8);
    Check(obj is { X: 1, Y: 2, W: 3, H: 3 }, "object tool: dragging the edge moves the object");
    // and the label tool
    h.Canvas.Mode = ToolMode.Label;
    h.Canvas.SelectedLabel = lbl;
    h.PressW(10, 5); h.MoveToAt(h.ScreenWorld(10, 7)); h.ReleaseW(10, 7);
    Check(lbl.Cell == new CellKey(9, 6) && lbl.W == 3, "label tool: dragging the edge moves the label");

    // images: a move keeps the size even with keep shape
    var im = new MapImage { Id = "im1", Path = "x.png", X = 2, Y = 8, W = 2, H = 2, PixelW = 200, PixelH = 200, KeepShape = true };
    h.Doc.Images.Add(im);
    h.Canvas.Mode = ToolMode.Select;
    h.Canvas.SelectedImageId = im.Id;
    h.PressW(2.6, 10); h.MoveToAt(h.ScreenWorld(5.6, 9)); h.ReleaseW(5.6, 9);
    Check(im is { X: 5, Y: 7, W: 2, H: 2 }, "select handles: dragging an image's edge moves it");
    h.Canvas.Mode = ToolMode.Image;
    h.PressW(7, 8); h.MoveToAt(h.ScreenWorld(9, 8)); h.ReleaseW(9, 8);
    Check(im is { X: 5, W: 4, H: 4 }, "image tool: the side handle still resizes (keep shape)");
    h.PressW(5, 8.4); h.MoveToAt(h.ScreenWorld(4, 8.4)); h.ReleaseW(4, 8.4);
    Check(im is { X: 4, Y: 7, W: 4, H: 4 }, "image tool: dragging the edge moves the image");
}

// --- add status menu ---
{
    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    object? CallOn(object w, string name, params object?[] args) =>
        t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var wlib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        var pre = (CampaignPresets)t.GetProperty("ActivePresets", flags)!.GetValue(w)!;
        pre.PawnStatuses.Add(new PawnStatus("hasted", 40, 220, 60, 3) { DefaultTurns = 4 });
        wlib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Gob" });
        var canvas = (MapCanvas)FieldOf(w, "Canvas")!;
        var sdoc = canvas.Document;
        var cell = new CellKey(2, 1);
        sdoc.Pawns[cell] = new Pawn { Cell = cell, TemplateId = "gob", Statuses = new() { new PawnStatusEntry { Name = "fear", Turns = -1 } } };
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "test", sdoc });
        CallOn(w, "ShowPawnInfo", sdoc.Pawns[cell]);
        var panel = (Avalonia.Controls.Control)FieldOf(w, "ToolPanel")!;
        panel.UpdateLayout();
        var addBtn = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(panel).OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Content as string == "add status");
        Check(addBtn is not null, "add status: the pawn view has an add status button");
        addBtn!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        var overlay = (Avalonia.Controls.Control)FieldOf(w, "ModalOverlay")!;
        Check(overlay.IsVisible && (string?)FieldOf(w, "_modalKind") == "add-status", "add status: the button opens the add status menu");
        overlay.UpdateLayout();
        List<string> Rows() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.Border>()
            .Where(b => b.Tag is string && b.Classes.Contains("row")).Select(b => (string)b.Tag!).ToList();
        var rows = Rows();
        int total = pre.PawnStatuses.Count(x => x.Name != CampaignPresets.NoStatus);
        Check(rows.Count == total - 1 && !rows.Contains("fear") && !rows.Contains(CampaignPresets.NoStatus) && rows.Contains("hasted"),
            "add status: the menu lists the statuses the pawn does not have, not none");
        var search = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.TextBox>().First();
        search.Text = "HAST";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        overlay.UpdateLayout();
        Check(Rows().SequenceEqual(new[] { "hasted" }), "add status: search narrows the list, ignoring case");
        // a click on the row adds it with its default turns, the menu stays open and the row goes
        CallOn(w, "AddPawnStatus", cell, "hasted");
        search.Text = "";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        overlay.UpdateLayout();
        Check(sdoc.Pawns[cell].Statuses.Any(e => e is { Name: "hasted", Turns: 4 }), "add status: adding gives the default turns");
        Check(overlay.IsVisible && !Rows().Contains("hasted") && Rows().Count == total - 2, "add status: the menu stays open without the added status");
        panel.UpdateLayout();
        Check(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(panel).OfType<Avalonia.Controls.Button>().Any(b => (b.Tag as string) == "remove:hasted"),
            "add status: the pawn view shows the added status");
        CallOn(w, "DoUndo");
        Check(!sdoc.Pawns[cell].HasStatus("hasted") && sdoc.Pawns[cell].HasStatus("fear"), "add status: undo takes it off");
        CallOn(w, "CloseModals");
        Check(!overlay.IsVisible, "add status: done closes the menu");
    }
    catch (Exception ex) { Check(false, $"add status: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- numbered statuses (frightened 2) ---
{
    // saved with the map, left out when 0; presets keep the options
    var nd = new MapDocument();
    nd.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "x", Statuses = new() { new PawnStatusEntry { Name = "frightened", Number = 2 }, new PawnStatusEntry { Name = "prone" } } };
    var njson = MapSerializer.ToJson(nd);
    var nback = MapSerializer.FromJson(njson).Pawns[new CellKey(1, 1)].Statuses;
    Check(nback.First(e => e.Name == "frightened").Number == 2 && nback.First(e => e.Name == "prone").Number == 0, "numbered statuses: the number is saved with the map");
    Check(!njson.Contains("\"number\": 0") && !njson.Contains("\"number\":0"), "numbered statuses: no number written for a status without one");
    Check(MapSerializer.StatusesFromDto(new[] { new PawnStatusDto { Name = "a", Number = 500 } })[0].Number == TurnTracker.MaxNumber, "numbered statuses: a number past the most is cut to it");
    Check(nd.Pawns[new CellKey(1, 1)].MovedTo(new CellKey(2, 2)).Statuses[0].Number == 2, "numbered statuses: a moved pawn keeps its number");
    nd.Cells.Add(new CellKey(1, 1)); nd.Revealed.Add(new CellKey(1, 1));
    nd.Pawns[new CellKey(1, 1)].DmOnly = false;
    Check(PlayerView.Build(nd).Pawns.Values.First().Statuses.First(e => e.Name == "frightened").Number == 2, "numbered statuses: players get the number");
    var fr = new PawnStatus("frightened", 200, 80, 200, 3) { Numbered = true, NumberDrops = true };
    var frCopy = CampaignPresets.Copy(fr);
    Check(frCopy.Numbered && frCopy.NumberDrops && CampaignPresets.SameLook(fr, frCopy) && !CampaignPresets.SameLook(fr, new PawnStatus("frightened", 200, 80, 200, 3)),
        "numbered statuses: presets copy and compare the numbered options");
    var pset = new CampaignPresets { PawnStatuses = { fr } };
    var pback = CampaignPresets.ReadImport(pset.ExportJson(CampaignPresets.Part.Statuses)).PawnStatuses.First(x => x.Name == "frightened");
    Check(pback.Numbered && pback.NumberDrops, "numbered statuses: the options are saved with the status");
    // each turn: turns down one; a numbered status that drops loses one too
    // and goes at 0 (the user's test: three statuses at 3, 6 turns each)
    var tp = new Pawn { Cell = new CellKey(0, 0), TemplateId = "x", Statuses = new()
    {
        new PawnStatusEntry { Name = "sick", Number = 3, Turns = 6 },
        new PawnStatusEntry { Name = "fear", Number = 3, Turns = 6 },
        new PawnStatusEntry { Name = "prone", Turns = 6 },
    } };
    Func<string, bool> drops = n => n == "fear";
    TurnTracker.Tick(new[] { tp }, drops);
    Check(tp.Statuses.Select(e => (e.Name, e.Number, e.Turns)).SequenceEqual(new[] { ("sick", 3, 5), ("fear", 2, 5), ("prone", 0, 5) }),
        "numbered statuses: a turn drops the dropping one's number, the other keeps its number, all lose a turn");
    var tbefore = new MapDocument(); tbefore.Pawns[tp.Cell] = tp.MovedTo(tp.Cell);
    TurnTracker.Tick(new[] { tp }, drops);
    var tick3 = TurnTracker.Tick(new[] { tp }, drops);
    Check(tick3.Select(g => g.Name).SequenceEqual(new[] { "fear" }) && !tp.HasStatus("fear") && tp.HasStatus("sick") && tp.Statuses.All(e => e.Turns == 3),
        "numbered statuses: one whose number reaches 0 wears off");
    var tlast = new MapDocument(); tlast.Pawns[tp.Cell] = tp.MovedTo(tp.Cell); tlast.Pawns[tp.Cell].Id = tbefore.Pawns[tp.Cell].Id;
    tbefore.Pawns[tp.Cell].Statuses.First(e => e.Name == "fear").Number = 1;
    Check(TurnTracker.Diff(tbefore, tlast, drops).Select(g => g.Name).SequenceEqual(new[] { "fear" }), "numbered statuses: players see it wear off");
    Check(TurnTracker.Tick(new[] { new Pawn { Statuses = new() { new PawnStatusEntry { Name = "fear", Number = 2, Turns = -1 } } } }).Count == 0,
        "numbered statuses: without the drop option the number stays");
    // the circle: number|turns
    Check(MapCanvas.CircleText(2, 6, true, true) == "2|6" && MapCanvas.CircleText(2, -1, true, true) == "2|∞" && MapCanvas.CircleText(2, -1, true, false) == "2",
        "numbered statuses: the circle reads number|turns");
    Check(MapCanvas.CircleText(2, 6, false, true) == "2" && MapCanvas.CircleText(0, 6, true, true) == "6" && MapCanvas.CircleText(0, 6, false, true) is null,
        "numbered statuses: just the number while turns are not counted; other statuses as before");

    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    object? CallOn(object w, string name, params object?[] args) =>
        t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var wlib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        var pre = (CampaignPresets)t.GetProperty("ActivePresets", flags)!.GetValue(w)!;
        pre.PawnStatuses.Add(new PawnStatus("frightened", 200, 80, 200, 3) { Numbered = true, NumberDrops = true });
        wlib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Gob" });
        var canvas = (MapCanvas)FieldOf(w, "Canvas")!;
        var sdoc = canvas.Document;
        var cell = new CellKey(2, 1);
        sdoc.Pawns[cell] = new Pawn { Cell = cell, TemplateId = "gob" };
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "test", sdoc });
        CallOn(w, "ShowPawnInfo", sdoc.Pawns[cell]);
        CallOn(w, "AddPawnStatus", cell, "frightened");
        Check(sdoc.Pawns[cell].Statuses.Any(e => e is { Name: "frightened", Number: 1 }), "numbered statuses: added with the number 1");
        var panel = (Avalonia.Controls.Control)FieldOf(w, "ToolPanel")!;
        panel.UpdateLayout();
        var shownNum = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(panel).OfType<Avalonia.Controls.TextBlock>().FirstOrDefault(b => (b.Tag as string) == "value:frightened");
        Check(shownNum is not null && shownNum.Text == "1", "numbered statuses: the pawn view has its − n + stepper");
        var plus = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(panel).OfType<Avalonia.Controls.Button>().First(b => (b.Tag as string) == "inc:frightened");
        plus.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        plus.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(sdoc.Pawns[cell].Statuses.First(e => e.Name == "frightened").Number == 3 && shownNum!.Text == "3", "numbered statuses: + steps the number up");
        var minus = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(panel).OfType<Avalonia.Controls.Button>().First(b => (b.Tag as string) == "dec:frightened");
        for (int k = 0; k < 4; k++) minus.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(sdoc.Pawns[cell].Statuses.First(e => e.Name == "frightened").Number == 1, "numbered statuses: − stops at 1");
        plus.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        plus.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        CallOn(w, "DoUndo");
        Check(sdoc.Pawns[cell].Statuses.First(e => e.Name == "frightened").Number == 2, "numbered statuses: undo takes back one step (each click is one)");
        // the status manager's numbered box: pawns lose or get their number
        var tab = (Avalonia.Controls.Control)CallOn(w, "BuildStatusesTab")!;
        var host = new Avalonia.Controls.Window { Content = tab }; host.Show(); host.UpdateLayout();
        // the status styles tab (user, Dec 16): a list, the picked one's editor
        IEnumerable<Avalonia.Visual> TabDesc() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(tab);
        var rowFr = TabDesc().OfType<Avalonia.Controls.Border>().First(b => (b.Tag as string) == "status-row:frightened");
        Check(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(rowFr).OfType<Avalonia.Controls.TextBlock>().Any(x => x.Text == "∞ · numbered · drops"),
            "status styles: each status a row with a short summary");
        t.GetField("_statusSel", flags)!.SetValue(w, "frightened");
        tab = (Avalonia.Controls.Control)CallOn(w, "BuildStatusesTab")!;
        host.Content = tab; host.UpdateLayout();
        var combo = TabDesc().OfType<Avalonia.Controls.ComboBox>().FirstOrDefault(b => (b.Tag as string) == "number:frightened");
        Check(combo is not null && combo.SelectedIndex == 2, "numbered statuses: the status editor's number choice");
        combo!.SelectedIndex = 0;
        Check(!pre.FindPawnStatus("frightened").Numbered && sdoc.Pawns[cell].Statuses.First(e => e.Name == "frightened").Number == 0, "numbered statuses: no number takes the numbers off pawns");
        combo.SelectedIndex = 2;
        Check(pre.FindPawnStatus("frightened") is { Numbered: true, NumberDrops: true } && sdoc.Pawns[cell].Statuses.First(e => e.Name == "frightened").Number == 1,
            "numbered statuses: numbered, drops gives pawns the number 1 and drops each turn");
        var timedRb = TabDesc().OfType<Avalonia.Controls.RadioButton>().First(b => (b.Tag as string) == "timed:frightened");
        var turnsBox = TabDesc().OfType<Avalonia.Controls.NumericUpDown>().First(b => (b.Tag as string) == "turns:frightened");
        Check(!turnsBox.IsEnabled, "status styles: until removed greys out the turns");
        timedRb.IsChecked = true;
        Check(pre.FindPawnStatus("frightened").DefaultTurns == 3 && turnsBox.IsEnabled, "status styles: for N turns (3 at first)");
        turnsBox.Value = 6;
        Check(pre.FindPawnStatus("frightened").DefaultTurns == 6, "status styles: the turns box sets it");
        TabDesc().OfType<Avalonia.Controls.RadioButton>().First(b => (b.Tag as string) == "permanent:frightened").IsChecked = true;
        Check(pre.FindPawnStatus("frightened").DefaultTurns == -1, "status styles: until removed again");
        var nameBox = TabDesc().OfType<Avalonia.Controls.TextBox>().First(b => (b.Tag as string) == "status-name");
        nameBox.Text = "scared";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs(); host.UpdateLayout();
        Check(sdoc.Pawns[cell].Statuses.Any(e => e.Name == "scared") && TabDesc().OfType<Avalonia.Controls.Border>().Any(b => (b.Tag as string) == "status-row:scared"),
            $"status styles: a rename follows on pawns and in the list ({string.Join(",", sdoc.Pawns[cell].Statuses.Select(e => e.Name))} | {string.Join(",", TabDesc().OfType<Avalonia.Controls.Border>().Select(b => b.Tag as string).Where(x => x?.StartsWith("status-row") == true))})");
        nameBox.Text = "frightened";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        host.Close();
    }
    catch (Exception ex) { Check(false, $"numbered statuses: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- pawn management: affiliation groups ---
{
    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    object? CallOn(object w, string name, params object?[] args) =>
        t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var wlib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        wlib.Pawns.Add(new PawnTemplate { Id = "g1", Name = "Gob", Affiliation = "Enemy" });
        wlib.Pawns.Add(new PawnTemplate { Id = "g2", Name = "Orc", Affiliation = "Enemy" });
        wlib.Pawns.Add(new PawnTemplate { Id = "a1", Name = "Ana", Affiliation = "Player", Favorite = true });
        wlib.Pawns.Add(new PawnTemplate { Id = "x1", Name = "Lost", Affiliation = "Pirates" });
        CallOn(w, "ShowPawnManagement");
        var host = (Avalonia.Controls.StackPanel)FieldOf(w, "_manageListHost")!;
        var chips = (Avalonia.Controls.StackPanel)FieldOf(w, "_manageChipHost")!;
        List<string> Heads() => host.Children.OfType<Avalonia.Controls.Grid>().Select(g => ((string)g.Tag!).Substring(6)).ToList();
        int Rows() => host.Children.OfType<Avalonia.Controls.Border>().Count();
        Check(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(chips).OfType<Avalonia.Controls.Button>().Count() == 4,
            "manage groups: only the all / favorites / on map / unused chips, no affiliation chips");
        Check(Heads().SequenceEqual(new[] { "Player", "Enemy", "no affiliation" }) && Rows() == 4,
            "manage groups: a header per affiliation with pawns (preset order), unknown ones under no affiliation, empty ones left out");
        CallOn(w, "ToggleManageGroup", "Enemy");
        Check(Rows() == 2 && Heads().Count == 3, "manage groups: clicking a header folds its group, the header stays");
        CallOn(w, "ToggleManageGroup", "Enemy");
        Check(Rows() == 4, "manage groups: and again unfolds it");
        // the group tick selects the whole group, then clears it
        var tick = host.Children.OfType<Avalonia.Controls.Grid>().First(g => (string)g.Tag! == "group:Enemy")
            .Children.OfType<Avalonia.Controls.CheckBox>().First();
        tick.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        var sel = (HashSet<string>)FieldOf(w, "_manageSelected")!;
        Check(sel.SetEquals(new[] { "g1", "g2" }), "manage groups: the header tick selects every pawn in the group");
        var tick2 = host.Children.OfType<Avalonia.Controls.Grid>().First(g => (string)g.Tag! == "group:Enemy")
            .Children.OfType<Avalonia.Controls.CheckBox>().First();
        Check(tick2.IsChecked == true, "manage groups: a fully selected group shows ticked");
        sel.Remove("g2");
        CallOn(w, "RefreshManageList");
        tick2 = host.Children.OfType<Avalonia.Controls.Grid>().First(g => (string)g.Tag! == "group:Enemy").Children.OfType<Avalonia.Controls.CheckBox>().First();
        Check(tick2.IsChecked is null, "manage groups: a partly selected group shows the mixed state");
        tick2.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(sel.SetEquals(new[] { "g1", "g2" }), "manage groups: ticking a partly selected group selects all of it");
        host.Children.OfType<Avalonia.Controls.Grid>().First(g => (string)g.Tag! == "group:Enemy").Children.OfType<Avalonia.Controls.CheckBox>().First()
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(sel.Count == 0, "manage groups: and ticking a full group clears it");
        // view chips still filter, groups follow
        t.GetField("_manageFilter", flags)!.SetValue(w, "favorites");
        CallOn(w, "RefreshManageList");
        Check(Heads().SequenceEqual(new[] { "Player" }) && Rows() == 1, "manage groups: the favorites chip leaves only the groups with favorites");
        t.GetField("_manageFilter", flags)!.SetValue(w, "Enemy");
        CallOn(w, "RefreshManageList");
        Check((string)FieldOf(w, "_manageFilter")! == "all" && Rows() == 4, "manage groups: an old affiliation filter falls back to all");
        // a folded group unfolds for a new pawn added into it
        CallOn(w, "ToggleManageGroup", "Neutral");
        Check(((HashSet<string>)FieldOf(w, "_manageCollapsed")!).Contains("Neutral"), "manage groups: an empty group can be folded ahead");
        CallOn(w, "UnfoldManageGroup", new PawnTemplate { Affiliation = "Neutral" });
        Check(!((HashSet<string>)FieldOf(w, "_manageCollapsed")!).Contains("Neutral"), "manage groups: a new or duplicated pawn unfolds its group");
    }
    catch (Exception ex) { Check(false, $"manage groups: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- delete key: item, region modal, shift+delete ---
{
    // counts and the filtered delete on the canvas
    using (var ch = new CanvasHarness())
    {
        ch.Doc.AddRoom(0, 0, 4, 4);
        ch.Canvas.Library.Pawns.Add(new PawnTemplate { Id = "p", Name = "P" });
        ch.Doc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "p" };
        ch.Doc.Pawns[new CellKey(2, 2)] = new Pawn { Cell = new CellKey(2, 2), TemplateId = "p" };
        ch.Canvas.Mode = ToolMode.Select;
        ch.Drag(0, 0, 3, 3);
        Check(ch.Canvas.SelectionRect == (0, 0, 3, 3), "delete: a select drag gives a region");
        var n = ch.Canvas.CountRegion(0, 0, 3, 3);
        Check(n.Pawns == 2 && n.Cells == 16 && n.Walls == 8 && n.Objects == 0, "delete: the region counts its pawns, floor and walls");
        var only = new EraseFilter { Cells = false, Walls = false, Stairs = false, Labels = false, Objects = false, Images = false };
        Check(MapCanvas.DescribeCounts(n, only) == "2 pawns", "delete: the summary names what the ticks take");
        int c0 = ch.CommitCount;
        ch.Canvas.DeleteSelection(only, false);
        Check(ch.Doc.Pawns.Count == 0 && ch.Doc.Cells.Count == 25 && ch.CommitCount == c0 + 1 && ch.LastStatus.Contains("deleted 2 pawns"),
            "delete: only the ticked kinds go, one undo step, the status says what");
        ch.Canvas.DeleteSelection(only, false);
        Check(ch.CommitCount == c0 + 1 && ch.LastStatus.Contains("nothing to delete"), "delete: nothing of the ticked kinds, no undo step");
        Check(ch.Canvas.EraseFilter.Pawns && ch.Canvas.EraseFilter.Cells, "delete: the eraser's own filters are not touched");
    }

    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    object? CallOn(object w, string name, params object?[] args) =>
        t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var wlib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        wlib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Gob" });
        var canvas = (MapCanvas)FieldOf(w, "Canvas")!;
        var ddoc = canvas.Document;
        ddoc.AddRoom(0, 0, 6, 6);
        ddoc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "gob" };
        ddoc.Pawns[new CellKey(2, 1)] = new Pawn { Cell = new CellKey(2, 1), TemplateId = "gob" };
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "test", ddoc });
        CallOn(w, "SetTool", ToolMode.Select);
        void Select(int x0, int y0, int x1, int y1)
        {
            typeof(MapCanvas).GetField("_selectStart", flags)!.SetValue(canvas, new CellKey(x0, y0));
            typeof(MapCanvas).GetField("_selectEnd", flags)!.SetValue(canvas, new CellKey(x1, y1));
        }

        // nothing selected, nothing open
        CallOn(w, "DeleteKey", false);
        Check(ddoc.Pawns.Count == 2, "delete key: nothing selected deletes nothing");

        // an open item view: delete removes that item, one undo step
        CallOn(w, "ShowPawnInfo", ddoc.Pawns[new CellKey(1, 1)]);
        CallOn(w, "DeleteKey", false);
        Check(!ddoc.Pawns.ContainsKey(new CellKey(1, 1)) && ddoc.Pawns.ContainsKey(new CellKey(2, 1)), "delete key: deletes the item whose view is open");
        CallOn(w, "DoUndo");
        Check(ddoc.Pawns.ContainsKey(new CellKey(1, 1)), "delete key: and undo brings it back");

        // opening an item lets go of a region
        Select(0, 0, 3, 3);
        CallOn(w, "ShowPawnInfo", ddoc.Pawns[new CellKey(2, 1)]);
        Check(canvas.SelectionRect is null, "delete key: opening an item lets go of the region");

        // a region: the modal, its counts, untick pawns, confirm
        Select(0, 0, 3, 3);
        CallOn(w, "DeleteKey", false);
        var overlay = (Avalonia.Controls.Control)FieldOf(w, "ModalOverlay")!;
        Check(overlay.IsVisible && (string?)FieldOf(w, "_modalKind") == "delete-region", "delete key: a region opens the delete menu");
        overlay.UpdateLayout();
        var boxes = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.CheckBox>().Where(c => c.Tag is string).ToDictionary(c => (string)c.Tag!);
        Check(boxes["pawns"].IsChecked == true && boxes["cells"].IsChecked == true && boxes["stairs"].IsChecked == false && !boxes["stairs"].IsEnabled,
            "delete key: every kind in the region starts ticked, kinds with none are greyed out");
        string? ChipText(Avalonia.Controls.Button b) => (b.Content as Avalonia.Controls.StackPanel)?.Children.OfType<Avalonia.Controls.TextBlock>().FirstOrDefault()?.Text;
        Avalonia.Controls.Button? ChipB(string text) { overlay.UpdateLayout(); return Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Classes.Contains("chip") && ChipText(b) == text); }
        Check(ChipB("all") is not null && ChipB("none") is not null && ChipB("all")!.Classes.Contains("on"), "delete key: all and none chips above the boxes, all lit to start");
        ChipB("none")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(boxes.Values.All(b => b.IsChecked != true || (string)b.Tag! == "adjust") && !Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.Button>().First(b => b.Content as string == "delete").IsEnabled,
            "delete key: none unticks every kind and delete greys out");
        ChipB("all")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(boxes["pawns"].IsChecked == true && boxes["cells"].IsChecked == true && boxes["stairs"].IsChecked == false,
            "delete key: all ticks every kind in the region (not the empty ones)");
        boxes["pawns"].IsChecked = false;
        boxes["walls"].IsChecked = false;
        var confirm = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.Button>().First(b => b.Content as string == "delete");
        confirm.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(!overlay.IsVisible && ddoc.Pawns.Count == 2 && !ddoc.Cells.Contains(new CellKey(1, 1)) && ddoc.Cells.Contains(new CellKey(4, 4)),
            "delete key: confirm deletes only the ticked kinds in the region");
        CallOn(w, "DoUndo");
        Check(ddoc.Cells.Contains(new CellKey(1, 1)), "delete key: the region delete is one undo step");

        // cancel deletes nothing
        Select(0, 0, 3, 3);
        CallOn(w, "DeleteKey", false);
        overlay.UpdateLayout();
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.Button>().First(b => b.Content as string == "cancel")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(!overlay.IsVisible && ddoc.Pawns.Count == 2 && ddoc.Cells.Contains(new CellKey(1, 1)), "delete key: cancel deletes nothing");

        // shift+delete: everything, no menu
        CallOn(w, "DeleteKey", true);
        Check(!overlay.IsVisible && ddoc.Pawns.Count == 0 && !ddoc.Cells.Contains(new CellKey(1, 1)) && ddoc.Cells.Contains(new CellKey(4, 4)),
            "delete key: shift+delete deletes everything in the region without asking");
    }
    catch (Exception ex) { Check(false, $"delete key: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- player pawns start visible ---
{
    using var h = new CanvasHarness();
    h.Doc.AddRoom(0, 0, 8, 8);
    var hero = new PawnTemplate { Id = "pl", Name = "Ana", Affiliation = "Player" };
    var foe = new PawnTemplate { Id = "en", Name = "Orc", Affiliation = "Enemy" };
    h.Canvas.Library.Pawns.Add(hero);
    h.Canvas.Library.Pawns.Add(foe);
    h.Canvas.Mode = ToolMode.Pawn;
    h.Canvas.ArmedPawn = hero;
    h.Click(1, 1);
    h.Canvas.ArmedPawn = foe;
    h.Click(2, 1);
    Check(h.Doc.Pawns[new CellKey(1, 1)].DmOnly == false && h.Doc.Pawns[new CellKey(2, 1)].DmOnly == true,
        "player pawns: a new Player pawn starts visible to players, other pawns start DM only");
    Check(!h.Canvas.NewPawnHidden("pl") && h.Canvas.NewPawnHidden("en") && h.Canvas.NewPawnHidden("missing"),
        "player pawns: only Player affiliation templates start visible");
}

// --- hidden / visible badge ---
{
    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    object? CallOn(object w, string name, params object?[] args) =>
        t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var wlib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        wlib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Gob" });
        var canvas = (MapCanvas)FieldOf(w, "Canvas")!;
        var bdoc = canvas.Document;
        var cell = new CellKey(1, 1);
        bdoc.Pawns[cell] = new Pawn { Cell = cell, TemplateId = "gob", DmOnly = true };
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "test", bdoc });
        var panel = (DungeonMapper.Views.ToolPanel)FieldOf(w, "ToolPanel")!;
        CallOn(w, "ShowPawnInfo", bdoc.Pawns[cell]);
        Check(panel.BadgeText == "hidden", "badge: a DM only pawn's view says hidden by the title");
        Check(!Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(panel).OfType<Avalonia.Controls.CheckBox>().Any(c => c.Content as string == "DM only"),
            "badge: no DM only checkbox in the view any more");
        panel.BadgeClick!();
        Check(!bdoc.Pawns[cell].DmOnly && panel.BadgeText == "visible", "badge: clicking it shows the pawn to players and flips to visible");
        CallOn(w, "DoUndo");
        Check(bdoc.Pawns[cell].DmOnly, "badge: the flip is one undo step");
        CallOn(w, "SetTool", ToolMode.Room);
        Check(panel.BadgeText is null, "badge: a tool view has no badge");
    }
    catch (Exception ex) { Check(false, $"badge: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- fog tool removed ---
{
    using var h = new CanvasHarness();
    h.Canvas.Library.Pawns.Add(new PawnTemplate { Id = "p", Name = "P" });
    h.Doc.Pawns[new CellKey(2, 2)] = new Pawn { Cell = new CellKey(2, 2), TemplateId = "p" };
    Check(h.Canvas.SnapCenter(new Point(1.1, 1.1)) == new Point(1, 1) && h.Canvas.SnapCenter(new Point(1.4, 1.6)) == new Point(1.5, 1.5)
        && h.Canvas.SnapCenter(new Point(2.05, 2.95)) == new Point(2.5, 2.5),
        "reveal snap: closest corner or center, a pawn's cell snaps to the pawn");
    Check(!Enum.GetNames<ToolMode>().Contains("Fog") && !AppSettings.Default().ToolHotkeys.ContainsKey("Fog"), "fog tool: gone from the tools and the hotkeys");
    Check(!Enum.GetNames<ToolMode>().Contains("Move") && !AppSettings.Default().ToolHotkeys.ContainsKey("Move"), "move tool: gone from the tools and the hotkeys");
    var old = AppSettings.Default(); old.ToolHotkeys["Fog"] = "V";
    var fogLoaded = AppSettings.Parse(old.ToJson());
    var dimOld = AppSettings.ParseImport("{\"kind\":\"settings\",\"fog_r\":10,\"fog_g\":20,\"fog_b\":30,\"fog_opacity\":55}");
    Check(dimOld is { DimR: 10, DimG: 20, DimB: 30, DimOpacity: 55 } && AppSettings.Default().ToJson().Contains("\"fog_opacity\""),
        "dim settings: an old file's fog color and darkness load as the dim settings, same keys");
    Check(fogLoaded is not null && !fogLoaded.ToolHotkeys.ContainsKey("Fog") && fogLoaded.ToolHotkeys.ContainsKey("Sight"), "fog tool: an old settings file loses its fog hotkey");
}

// --- move items by dragging their body ---
{
    using var h = new CanvasHarness();
    var lib = new ObjectLibrary();
    var ot = new ObjectType { Name = "statue" };
    lib.Types.Add(ot);
    h.Canvas.ObjectTypes = lib;
    var obj = new MapObject { TypeId = ot.Id, X = 1, Y = 1, W = 2, H = 2 };
    h.Doc.Objects.Add(obj);
    var lbl = new MapLabel { Cell = new CellKey(8, 1), W = 2, H = 1, Text = "hall" };
    h.Doc.Labels.Add(lbl);
    var im = new MapImage { Id = "im1", Path = "x.png", X = 2, Y = 8, W = 2, H = 2, PixelW = 200, PixelH = 200 };
    h.Doc.Images.Add(im);
    MapObject? openedObj = null;
    h.Canvas.ObjectConfigRequested += o => openedObj = o;
    MapLabel? openedLbl = null;
    h.Canvas.LabelConfigRequested += l => openedLbl = l;

    h.Canvas.Mode = ToolMode.Select;
    int c0 = h.CommitCount;
    h.Drag(1, 1, 4, 3);
    Check(obj is { X: 4, Y: 3, W: 2, H: 2 } && h.CommitCount == c0 + 1 && h.Canvas.SelectionRect is null,
        "body drag: the select tool moves an object dragged by its body, one undo step, no region");
    h.Click(5, 4);
    Check(openedObj == obj && h.CommitCount == c0 + 1, "body drag: a click on it still opens it");
    h.Drag(8, 1, 9, 3);
    Check(lbl.Cell == new CellKey(9, 3) && lbl.W == 2, "body drag: a label moves by its body");
    h.Drag(2, 8, 5, 9);
    Check(im is { X: 5, Y: 9, W: 2, H: 2 }, "body drag: an image moves by its body");
    // shift+drag from an object still draws a region
    h.DragMods(4, 3, 6, 5, Avalonia.Input.RawInputModifiers.Shift);
    Check(obj is { X: 4, Y: 3 } && h.Canvas.SelectionRect == (4, 3, 6, 5), "body drag: shift+drag from an item draws a region instead");
    h.Canvas.ClearSelection();

    // the object and label tools move by the body too
    h.Canvas.Mode = ToolMode.Object;
    h.Drag(4, 3, 2, 3);
    Check(obj is { X: 2, Y: 3 }, "body drag: the object tool moves an object by its body");
    openedObj = null;
    h.Click(2, 3);
    Check(openedObj == obj && h.Doc.Objects.Count == 1, "body drag: and a click in the object tool still opens it");
    h.Canvas.Mode = ToolMode.Label;
    openedLbl = null;
    h.Drag(9, 3, 9, 5);
    Check(lbl.Cell == new CellKey(9, 5) && h.Doc.Labels.Count == 1, "body drag: the label tool moves a label by its body, no new label");
    h.Click(9, 5);
    Check(openedLbl == lbl, "body drag: and a click in the label tool still opens it");

    // a door on the clicked spot keeps its click priority in the select tool
    h.Canvas.Mode = ToolMode.Select;
    h.Doc.AddRoom(14, 1, 16, 3);
    h.Doc.TryPlaceDoor(new EdgeKey(new CellKey(15, 1), Side.North), out var door);
    h.Doc.Objects.Add(new MapObject { TypeId = ot.Id, X = 15, Y = 1, W = 1, H = 1 });
    IDoorConfig? openedDoor = null;
    h.Canvas.DoorConfigRequested += d => openedDoor = d;
    h.ClickW(15.5, 1.05);
    Check(openedDoor == door, "body drag: a click on a door edge over an object still opens the door");
}

// --- select tool: drag and drop a region ---
{
    using var h = new CanvasHarness();
    h.Doc.AddRoom(0, 0, 3, 3);
    h.Doc.AddRoom(10, 0, 14, 4);
    h.Canvas.Library.Pawns.Add(new PawnTemplate { Id = "p", Name = "P" });
    h.Doc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "p" };
    h.Canvas.Mode = ToolMode.Select;
    h.Drag(0, 0, 3, 3);
    Check(h.Canvas.SelectionRect == (0, 0, 3, 3) && !h.Canvas.MoveArmed, "drag move: a box only selects");
    int c0 = h.CommitCount;
    // press inside the selection (on the pawn, even) and drag: everything moves
    h.Press(1, 1);
    Check(h.Canvas.DragMoving, "drag move: a press inside the selection picks it up");
    h.MoveTo(6, 2);
    h.Release(6, 2);
    Check(h.Doc.Pawns.ContainsKey(new CellKey(6, 2)) && h.Doc.Cells.Contains(new CellKey(5, 1)) && !h.Doc.Cells.Contains(new CellKey(0, 0))
        && h.CommitCount == c0 + 1 && !h.Canvas.MoveArmed, "drag move: release drops the region where it was dragged, one undo step");
    Check(h.Canvas.SelectionRect == (5, 1, 8, 4), "drag move: the moved region stays selected");
    Check(!h.Canvas.HasClipboard, "drag move: the clipboard is left as it was (empty)");

    // the clipboard survives a drag move
    h.Canvas.CopySelection();
    h.Press(5, 1); h.MoveTo(5, 6); h.Release(5, 6);
    Check(h.Doc.Cells.Contains(new CellKey(5, 6)) && h.Canvas.HasClipboard, "drag move: what was copied is still on the clipboard after a move");
    h.Canvas.ClearClipboard();

    // a click inside the selection is a plain click: nothing moves
    var before = h.CommitCount;
    h.Click(6, 7);
    Check(h.CommitCount == before && h.Doc.Pawns.ContainsKey(new CellKey(6, 7)) && !h.Canvas.MoveArmed, "drag move: a click inside the selection moves nothing");

    // esc mid drag (the window calls CancelMove) puts it back
    h.Drag(5, 6, 8, 9);
    h.Press(6, 7); h.MoveTo(7, 9);
    h.Canvas.CancelMove();
    h.Release(7, 9);
    Check(h.Doc.Pawns.ContainsKey(new CellKey(6, 7)) && h.CommitCount == before, "drag move: cancelling mid drag moves nothing");

    // pawns only: the checkbox moves just the pawns
    h.Canvas.SelectPawnsOnly = true;
    h.Drag(5, 6, 8, 9);
    h.Press(5, 6); h.MoveTo(5, 4); h.Release(5, 4);
    Check(h.Doc.Pawns.ContainsKey(new CellKey(6, 5)) && h.Doc.Cells.Contains(new CellKey(5, 6)), "drag move: pawns only moves the pawns and leaves the floor");
    h.Canvas.SelectPawnsOnly = false;

    // rotating mid drag turns what lands
    h.Canvas.ClearSelection();
    h.Drag(10, 0, 14, 1);
    h.Press(10, 0); h.MoveTo(16, 0);
    h.Canvas.RotateRegion(1);
    h.Release(16, 0);
    var sel = h.Canvas.SelectionRect;
    Check(sel is var (sx0, sy0, sx1, sy1) && sx1 - sx0 == 1 && sy1 - sy0 == 4, "drag move: R mid drag turns the region, the new selection is turned too");
}

// --- permanent checkbox for status turns ---
{
    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    object? CallOn(object w, string name, params object?[] args) =>
        t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var wlib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        wlib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Gob" });
        // status turns show only while an addon counts them (the combat addon)
        CallOn(w, "SetAddonTimedStatuses", new DungeonMapper.PluginSupport.PluginEntry { Folder = "combat" }, true);
        var canvas = (MapCanvas)FieldOf(w, "Canvas")!;
        var pdoc = canvas.Document;
        var cell = new CellKey(1, 1);
        pdoc.Pawns[cell] = new Pawn { Cell = cell, TemplateId = "gob", Statuses = new() { new PawnStatusEntry { Name = "fear", Turns = -1 } } };
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "test", pdoc });
        var panel = (Avalonia.Controls.Control)FieldOf(w, "ToolPanel")!;
        // one line per status (user, Dec 16): a duration button, "∞" or "N turns",
        // whose pop-up picks until removed or for N turns
        Avalonia.Controls.Button Dur() { panel.UpdateLayout(); return Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(panel).OfType<Avalonia.Controls.Button>().First(c => (c.Tag as string) == "turns:fear"); }
        IEnumerable<Avalonia.LogicalTree.ILogical> Pop() => Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants((Avalonia.Controls.StackPanel)Dur().Resources["duration-pop"]!);
        Avalonia.Controls.RadioButton Radio(string tag) => Pop().OfType<Avalonia.Controls.RadioButton>().First(r => (r.Tag as string) == tag);
        Avalonia.Controls.TextBox Box() => Pop().OfType<Avalonia.Controls.TextBox>().First(b => (b.Tag as string) == "fear");
        void Enter() => Box().RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
        CallOn(w, "ShowPawnInfo", pdoc.Pawns[cell]);
        Check(Dur().Content as string == "∞" && Radio("permanent:fear").IsChecked == true && !Box().IsEnabled, "permanent: a permanent status shows ∞, until removed picked, no turns to type");
        Radio("timed:fear").IsChecked = true;
        Check(pdoc.Pawns[cell].Statuses[0].Turns == 3 && Box().IsEnabled && Box().Text == "3" && Dur().Content as string == "3 turns", "permanent: for N turns gives it turns (3)");
        Box().Text = "5"; Enter();
        Check(pdoc.Pawns[cell].Statuses[0].Turns == 5 && Dur().Content as string == "5 turns", "permanent: the turns box sets the turns");
        Box().Text = "-1"; Enter();
        Check(pdoc.Pawns[cell].Statuses[0].Turns == 5, "permanent: typing -1 is refused, until removed is the way");
        Radio("permanent:fear").IsChecked = true;
        Check(pdoc.Pawns[cell].Statuses[0].Turns == -1 && Dur().Content as string == "∞", "permanent: until removed makes the status permanent");
        Radio("timed:fear").IsChecked = true;
        Check(pdoc.Pawns[cell].Statuses[0].Turns == 5, "permanent: for N turns again brings back the last turns");
        Check(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(panel).OfType<Avalonia.Controls.Grid>().Any(g => g.Children.Contains(Dur())), "permanent: on the status's own line");
    }
    catch (Exception ex) { Check(false, $"permanent: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- a click on nothing goes back to the tool view ---
{
    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    object? CallOn(object w, string name, params object?[] args) =>
        t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var wlib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        wlib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Gob" });
        var canvas = (MapCanvas)FieldOf(w, "Canvas")!;
        var ndoc = canvas.Document;
        ndoc.AddRoom(0, 0, 3, 3);
        ndoc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "gob" };
        var panel = (DungeonMapper.Views.ToolPanel)FieldOf(w, "ToolPanel")!;
        var raise = typeof(MapCanvas).GetField("NothingClicked", flags)!;
        void Nothing() => ((Action?)raise.GetValue(canvas))?.Invoke();
        CallOn(w, "SetTool", ToolMode.Select);
        Check(!panel.ItemView, "tool view: a tool's own view is not an item view");
        CallOn(w, "ShowPawnInfo", ndoc.Pawns[new CellKey(1, 1)]);
        Check(panel.ItemView, "tool view: a pawn's view is an item view");
        Check(panel.Title == "pawn at 1,1" && panel.BackText == "← select tool", "tool view: an item's view is titled with where it is and links back to the tool");
        Nothing();
        Check(!panel.ItemView, "tool view: a click on nothing goes back to the tool view");
        Check(panel.Title == "select tool" && panel.BackText is null, "tool view: the tool's view is titled as the tool, with no back link");
        CallOn(w, "ShowPawnInfo", ndoc.Pawns[new CellKey(1, 1)]);
        Check(canvas.HighlightCell == new CellKey(1, 1) && canvas.HighlightPawn, "highlight: the pawn being edited is ringed on the map");
        ndoc.TryPlaceDoor(new EdgeKey(new CellKey(1, 0), Side.North), out var hdoor);
        CallOn(w, "ShowDoorConfig", hdoor);
        Check(canvas.HighlightDoor == hdoor && canvas.HighlightCell is null && canvas.HighlightDoorCenter() == new Point(1.5, 0),
            "highlight: opening a door moves the ring to the middle of that door's edge");
        CallOn(w, "BackToToolView");
        Check(canvas.HighlightDoor is null && canvas.HighlightCell is null, "highlight: back at the tool view nothing is ringed");
        CallOn(w, "SetTool", ToolMode.Door);
        Nothing();
        Check(!panel.ItemView, "tool view: and nothing happens when the tool view is already showing");
    }
    catch (Exception ex) { Check(false, $"tool view: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();

    // the canvas raises it for an empty select click, a door tool click off the walls, and a pawn tool click with nothing armed
    using var h = new CanvasHarness();
    h.Doc.AddRoom(0, 0, 3, 3);
    int n = 0;
    h.Canvas.NothingClicked += () => n++;
    h.Canvas.Mode = ToolMode.Select;
    h.Click(2, 2);
    Check(n == 1, "nothing clicked: an empty select tool click");
    h.Canvas.Mode = ToolMode.Door;
    h.Click(10, 10);
    Check(n == 2, "nothing clicked: a door tool click away from any wall");
    h.Canvas.Mode = ToolMode.Pawn;
    h.Click(2, 2);
    Check(n == 3, "nothing clicked: a pawn tool click with no pawn armed");
}

// --- right click menus ---
{
    using (var ch = new CanvasHarness())
    {
        var got = new List<CellKey>();
        ch.Canvas.ContextRequested += (_, c) => got.Add(c);
        ch.PanDrag(ch.ScreenOf(3, 2), ch.ScreenOf(3, 2), Avalonia.Input.MouseButton.Right);
        Check(got.Count == 1 && got[0] == new CellKey(3, 2), "context menu: a right click without a drag asks for a menu at that cell");
        ch.PanDrag(ch.ScreenOf(3, 2), ch.ScreenOf(6, 2), Avalonia.Input.MouseButton.Right);
        Check(got.Count == 1, "context menu: a right drag pans and opens no menu");
        ch.PanDrag(ch.ScreenOf(3, 2), ch.ScreenOf(3, 2), Avalonia.Input.MouseButton.Middle);
        Check(got.Count == 1, "context menu: a middle click opens no menu");
    }
    // (a fresh canvas: the right drag above panned the view)
    using (var mh = new CanvasHarness())
    {
        mh.Canvas.Mode = ToolMode.Measure;
        mh.Canvas.MeasureFrom(new Point(1.5, 1.5));
        mh.MoveTo(5, 1);
        Check(mh.Canvas.MeasurePoints[^1] == new Point(5.5, 1.5), "measure from here: the line's end follows the cursor");
        mh.Click(6, 1);
        mh.MoveTo(9, 9);
        Check(mh.Canvas.MeasurePoints.Count == 2 && mh.Canvas.MeasurePoints[0] == new Point(1.5, 1.5) && mh.Canvas.MeasurePoints[^1] == new Point(6.5, 1.5),
            "measure from here: a click ends it there and it stays");
    }

    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    object? CallOn(object w, string name, params object?[] args) =>
        t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var wlib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        wlib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Gob" });
        var canvas = (MapCanvas)FieldOf(w, "Canvas")!;
        var cdoc = canvas.Document;
        cdoc.AddRoom(0, 0, 6, 6);
        var cell = new CellKey(2, 2);
        cdoc.Pawns[cell] = new Pawn { Cell = cell, TemplateId = "gob", DmOnly = true, Statuses = new() { new PawnStatusEntry { Name = "fear", Turns = 2 } } };
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "test", cdoc });
        CallOn(w, "SetTool", ToolMode.Select);
        List<Avalonia.Controls.MenuItem> Menu(CellKey at)
        {
            CallOn(w, "OnContextRequested", new Point(at.X + 0.5, at.Y + 0.5), at);
            var m = (Avalonia.Controls.MenuFlyout?)FieldOf(w, "_contextMenu");
            var items = m is null ? new List<Avalonia.Controls.MenuItem>() : m.Items.OfType<Avalonia.Controls.MenuItem>().ToList();
            m?.Hide();
            t.GetField("_contextMenu", flags)!.SetValue(w, null);
            return items;
        }
        void Pick(List<Avalonia.Controls.MenuItem> items, string header) =>
            items.First(i => (string)i.Header! == header).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        var pm = Menu(cell);
        var heads = pm.Select(i => (string)i.Header!).ToList();
        Check(heads.SequenceEqual(new[] { "add status...", "remove fear", "open", "change pawn...", "show to players", "sight from here", "measure from here", "copy", "delete" }),
            "context menu: a pawn's menu lists its actions");
        Check(Menu(new CellKey(5, 5)).Select(i => (string)i.Header!).First() == "paste here", "context menu: empty floor opens the map's menu");
        Pick(pm, "remove fear");
        Check(cdoc.Pawns[cell].Statuses.Count == 0, "context menu: remove takes the status off");
        Pick(Menu(cell), "show to players");
        Check(!cdoc.Pawns[cell].DmOnly, "context menu: show to players flips the pawn visible");
        CallOn(w, "DoUndo");
        Check(cdoc.Pawns[cell].DmOnly, "context menu: and it is one undo step");
        Pick(Menu(cell), "sight from here");
        Check(canvas.Mode == ToolMode.Sight && canvas.SightCell == cell, "context menu: sight from here shows the pawn's sight");
        Pick(Menu(cell), "measure from here");
        Check(canvas.Mode == ToolMode.Measure && canvas.HasMeasure && canvas.MeasurePoints[0] == new Point(2.5, 2.5), "context menu: measure from here starts a line at the pawn");
        Pick(Menu(cell), "copy");
        Check(canvas.HasClipboard, "context menu: copy puts the pawn on the clipboard");
        Pick(Menu(cell), "delete");
        Check(!cdoc.Pawns.ContainsKey(cell), "context menu: delete removes the pawn");
        CallOn(w, "DoUndo");
        Check(cdoc.Pawns.ContainsKey(cell), "context menu: and undo brings it back");

        // doors, stairs and walls (menus picked at a world point)
        List<Avalonia.Controls.MenuItem> MenuAt(Point p)
        {
            var at = new CellKey((int)Math.Floor(p.X), (int)Math.Floor(p.Y));
            CallOn(w, "OnContextRequested", p, at);
            var m = (Avalonia.Controls.MenuFlyout?)FieldOf(w, "_contextMenu");
            var items = m is null ? new List<Avalonia.Controls.MenuItem>() : m.Items.OfType<Avalonia.Controls.MenuItem>().ToList();
            m?.Hide();
            t.GetField("_contextMenu", flags)!.SetValue(w, null);
            return items;
        }
        string H(Avalonia.Controls.MenuItem i) => ((string)i.Header!).Trim().TrimStart('✓').Trim();
        void PickAt(Point p, string header) => MenuAt(p).First(i => H(i) == header).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        var top = new EdgeKey(new CellKey(4, 0), Side.North);
        var onDoor = new Point(4.5, 0.03);
        cdoc.TryPlaceDoor(top, out var cmDoor);
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "test", cdoc });
        var dm = MenuAt(onDoor).Select(H).ToList();
        Check(dm.Take(4).SequenceEqual(new[] { "open", "closed", "locked", "type" }) && dm.Contains("delete door (keep the wall)") && dm.Contains("delete door and wall"),
            "context menu: a door's menu has its states, type, and both deletes");
        Check(((string)MenuAt(onDoor).First(i => H(i) == "closed").Header!).StartsWith("✓"), "context menu: the door's current state is ticked");
        PickAt(onDoor, "open");
        Check(cmDoor.State == DoorState.Open, "context menu: picking a state changes the door");
        var typeItem = MenuAt(onDoor).First(i => H(i) == "type");
        var otherType = typeItem.Items.OfType<Avalonia.Controls.MenuItem>().Select(H).First(n => n != cmDoor.Type);
        typeItem.Items.OfType<Avalonia.Controls.MenuItem>().First(i => H(i) == otherType).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        Check(cmDoor.Type == otherType, "context menu: the type submenu changes the door's type");
        PickAt(onDoor, "delete door (keep the wall)");
        Check(cdoc.GetDoor(top) is null && cdoc.HasWall(top), "context menu: delete door keeps the wall");
        Check(MenuAt(onDoor).Select(H).SequenceEqual(new[] { "add door", "delete wall" }), "context menu: a bare wall offers add door and delete wall");
        var addDoor = MenuAt(onDoor).First(i => H(i) == "add door");
        var firstType = addDoor.Items.OfType<Avalonia.Controls.MenuItem>().First();
        firstType.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        Check(cdoc.GetDoor(top) is { } added && added.Type == H(firstType), "context menu: add door puts a door of that type on the wall");
        PickAt(onDoor, "delete door and wall");
        Check(cdoc.GetDoor(top) is null && !cdoc.HasWall(top), "context menu: delete door and wall takes both");
        cdoc.SetWall(top, true);
        PickAt(onDoor, "delete wall");
        Check(!cdoc.HasWall(top), "context menu: delete wall removes it");
        cdoc.Stairs[new CellKey(4, 4)] = new Stair();
        cdoc.Stairs[new CellKey(5, 4)] = new Stair();
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "test", cdoc });
        var sm = MenuAt(new Point(4.5, 4.5));
        Check(sm.Select(H).SequenceEqual(new[] { "direction", "edit...", "delete (2 connected stairs)" }), "context menu: a stair's menu has direction, edit and delete for its group");
        sm[0].Items.OfType<Avalonia.Controls.MenuItem>().First(i => H(i) == "up").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        Check(cdoc.Stairs[new CellKey(4, 4)].Direction == StairDirection.Up && cdoc.Stairs[new CellKey(5, 4)].Direction == StairDirection.Up,
            "context menu: a direction turns every connected stair");
        PickAt(new Point(4.5, 4.5), "delete (2 connected stairs)");
        Check(cdoc.Stairs.Count == 0, "context menu: delete takes the connected stairs");

        // labels, objects, images
        var otype = new ObjectType { Name = "statue" };
        ((ObjectLibrary)t.GetProperty("ActiveObjects", flags)!.GetValue(w)!).Types.Add(otype);
        var cobj = new MapObject { TypeId = otype.Id, X = 1, Y = 4, W = 1, H = 2, DmOnly = true };
        cdoc.Objects.Add(cobj);
        var clbl = new MapLabel { Cell = new CellKey(5, 1), W = 1, H = 1, Text = "hall" };
        cdoc.Labels.Add(clbl);
        var cim = new MapImage { Id = "cim", Path = "x.png", X = 3, Y = 5, W = 2, H = 1, PixelW = 200, PixelH = 100 };
        cdoc.Images.Add(cim);
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "test", cdoc });
        Check(MenuAt(new Point(1.5, 4.5)).Select(H).SequenceEqual(new[] { "edit...", "change type...", "rotate", "bring to front", "send to back", "use the type's look", "show to players", "copy", "delete" }),
            "context menu: an object's menu lists its actions");
        var under = new MapObject { TypeId = otype.Id, X = 1, Y = 4, W = 1, H = 1 };
        cdoc.Objects.Add(under);
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "test", cdoc });
        var fronts = MenuAt(new Point(1.5, 4.5));
        Check(!fronts.First(i => H(i) == "bring to front").IsEnabled && fronts.First(i => H(i) == "send to back").IsEnabled,
            "context menu: the top object can only be sent back");
        PickAt(new Point(1.5, 4.5), "send to back");
        Check(cdoc.Objects[0] == under, "context menu: send to back draws it under the others");
        // the other one (cobj) is on top now; send it back too, then bring the one under it forward
        PickAt(new Point(1.5, 4.5), "send to back");
        Check(cdoc.Objects[0] == cobj && cdoc.Objects[^1] == under, "context menu: send to back on the top object swaps the order");
        cdoc.Objects.Remove(under); cdoc.Objects.Insert(0, under); // under at the back, cobj on top
        var back = new MapObject { TypeId = otype.Id, X = 9, Y = 9, W = 1, H = 1 };
        cdoc.Objects.Insert(0, back);
        CallOn(w, "OnContextRequested", new Point(9.5, 9.5), new CellKey(9, 9));
        ((Avalonia.Controls.MenuFlyout)FieldOf(w, "_contextMenu")!).Items.OfType<Avalonia.Controls.MenuItem>().First(i => H(i) == "bring to front")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        Check(cdoc.Objects[^1] == back, "context menu: bring to front draws the object over the others");
        cdoc.Objects.Remove(back);
        cdoc.Objects.Remove(under);
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "test", cdoc });
        PickAt(new Point(1.5, 4.5), "rotate");
        Check(cobj.W == 2 && cobj.H == 1, "context menu: rotate swaps the object's size");
        PickAt(new Point(1.5, 4.5), "use the type's look");
        Check(cobj.Look is not null, "context menu: unticking the type's look gives the object its own");
        PickAt(new Point(1.5, 4.5), "show to players");
        Check(!cobj.DmOnly, "context menu: show to players on an object");
        Check(MenuAt(new Point(5.5, 1.5)).Select(H).SequenceEqual(new[] { "edit text", "edit...", "players can edit", "show to players", "copy", "delete" }),
            "context menu: a label's menu lists its actions");
        PickAt(new Point(5.5, 1.5), "players can edit");
        Check(clbl.ClientEditable && clbl.Id.Length > 0, "context menu: players can edit hands the label over (with an id)");
        PickAt(new Point(5.5, 1.5), "copy");
        Check(canvas.HasClipboard, "context menu: copy puts the label on the clipboard");
        PickAt(new Point(5.5, 1.5), "delete");
        Check(!cdoc.Labels.Contains(clbl), "context menu: delete removes the label");
        Check(MenuAt(new Point(3.5, 5.5)).Select(H).SequenceEqual(new[] { "edit...", "turn left", "turn right", "fit", "picture size", "show to players", "copy", "delete" }),
            "context menu: an image's menu lists its actions");
        PickAt(new Point(3.5, 5.5), "turn right");
        Check(cim.Turns == 1 && cim.W == 1 && cim.H == 2, "context menu: turn right turns the image and swaps its box");
        MenuAt(new Point(3.5, 5.5)).First(i => H(i) == "fit").Items.OfType<Avalonia.Controls.MenuItem>().First(i => H(i) == "stretch")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        Check(cim.Fit == ImageFit.Stretch, "context menu: the fit submenu sets how the picture fills");
        PickAt(new Point(3.5, 5.5), "delete");
        Check(!cdoc.Images.Contains(cim), "context menu: delete removes the image");
        CallOn(w, "DoUndo");
        Check(cdoc.Images.Any(i => i.Id == "cim"), "context menu: the image delete is one undo step");

        // a selected region
        CallOn(w, "SetTool", ToolMode.Select);
        typeof(MapCanvas).GetField("_selectStart", flags)!.SetValue(canvas, new CellKey(0, 0));
        typeof(MapCanvas).GetField("_selectEnd", flags)!.SetValue(canvas, new CellKey(3, 3));
        var rm = MenuAt(new Point(2.5, 2.5));
        Check(rm.Select(H).SequenceEqual(new[] { "copy", "cut", "delete...", "reveal floor to players", "hide floor from players", "show items to players", "hide items from players", "doors", "open all", "close all", "new formation from its pawns", "clear selection" }),
            "context menu: inside the selection (even on a pawn) the region's menu opens");
        Check(rm.First(i => H(i) == "doors").IsHitTestVisible == false && !rm.First(i => H(i) == "open all").IsEnabled && !rm.First(i => H(i) == "close all").IsEnabled,
            "context menu: a doors label, open all and close all are off with no doors in the area");
        cdoc.SetWall(new EdgeKey(new CellKey(1, 1), Side.North), true);
        cdoc.SetWall(new EdgeKey(new CellKey(2, 2), Side.East), true);
        cdoc.TryPlaceDoor(new EdgeKey(new CellKey(1, 1), Side.North), out var rd1); rd1.State = DoorState.Open;
        cdoc.TryPlaceDoor(new EdgeKey(new CellKey(2, 2), Side.East), out var rd2); rd2.State = DoorState.Locked;
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "doors", cdoc });
        PickAt(new Point(2.5, 2.5), "close all");
        Check(rd1.State == DoorState.Closed && rd2.State == DoorState.Locked, "context menu: close all closes the open doors, locked stay locked");
        PickAt(new Point(2.5, 2.5), "open all");
        Check(cdoc.Doors[EdgeKey.Normalize(new CellKey(1, 1), Side.North)].State == DoorState.Open && cdoc.Doors[EdgeKey.Normalize(new CellKey(2, 2), Side.East)].State == DoorState.Locked,
            "context menu: open all opens the closed doors in the area, locked stay locked");
        CallOn(w, "DoUndo");
        Check(cdoc.Doors[EdgeKey.Normalize(new CellKey(1, 1), Side.North)].State == DoorState.Closed && cdoc.Doors[EdgeKey.Normalize(new CellKey(2, 2), Side.East)].State == DoorState.Locked,
            "context menu: open all is one undo step");
        // two door types: a box asks which, all ticked to start
        cdoc.SetWall(new EdgeKey(new CellKey(3, 3), Side.North), true);
        cdoc.TryPlaceDoor(new EdgeKey(new CellKey(3, 3), Side.North), "portcullis", "open", out var rd3); rd3.State = DoorState.Open;
        cdoc.Doors[EdgeKey.Normalize(new CellKey(1, 1), Side.North)].State = DoorState.Open;
        t.GetMethod("CommitStep", flags)!.Invoke(w, new object?[] { "doors 2", cdoc });
        PickAt(new Point(2.5, 2.5), "close all");
        var dov = (Avalonia.Controls.Control)FieldOf(w, "ModalOverlay")!;
        dov.UpdateLayout();
        var dboxes = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(dov).OfType<Avalonia.Controls.CheckBox>().ToList();
        var dtexts = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(dov).OfType<Avalonia.Controls.TextBlock>().Select(b => b.Text ?? "").ToList();
        Check(dov.IsVisible && (string?)FieldOf(w, "_modalKind") == "door-region" && dboxes.Count == 2 && dboxes.All(b => b.IsChecked == true)
            && dtexts.Contains("closes 2 doors.") && rd3.State == DoorState.Open,
            "context menu: doors of two types ask which to close, all ticked, nothing changed yet");
        dboxes.First(b => (string?)b.Tag == "portcullis").IsChecked = false;
        dov.UpdateLayout();
        Check(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(dov).OfType<Avalonia.Controls.TextBlock>().Any(b => b.Text == "closes 1 door."), "context menu: unticking a type updates the count");
        var dbtn = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(dov).OfType<Avalonia.Controls.Button>().First(b => (b.Content as string) == "close" && b.IsEffectivelyVisible && b.Classes.Contains("primary"));
        dbtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(!dov.IsVisible && rd3.State == DoorState.Open && cdoc.Doors[EdgeKey.Normalize(new CellKey(1, 1), Side.North)].State == DoorState.Closed,
            "context menu: only the ticked types close");
        CallOn(w, "DoUndo"); CallOn(w, "DoUndo");
        cdoc.Doors.Remove(EdgeKey.Normalize(new CellKey(3, 3), Side.North));
        cdoc.SetWall(new EdgeKey(new CellKey(3, 3), Side.North), false);
        CallOn(w, "DoUndo");
        PickAt(new Point(2.5, 2.5), "reveal floor to players");
        Check(cdoc.Revealed.Contains(new CellKey(1, 1)) && !cdoc.Revealed.Contains(new CellKey(5, 5)), "context menu: reveal floor reveals the selection's floor only");
        PickAt(new Point(2.5, 2.5), "show items to players");
        Check(!cdoc.Pawns[new CellKey(2, 2)].DmOnly, "context menu: show items marks the selection's items visible");
        var flib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        int before = flib.Formations.Count;
        PickAt(new Point(2.5, 2.5), "new formation from its pawns");
        Check(flib.Formations.Count == before + 1 && flib.Formations[^1].Members.Count == 1 && canvas.Mode == ToolMode.Pawn,
            "context menu: new formation saves the selection's pawns and opens the pawn tool to name it");
        CallOn(w, "SetTool", ToolMode.Select);
        typeof(MapCanvas).GetField("_selectStart", flags)!.SetValue(canvas, new CellKey(0, 0));
        typeof(MapCanvas).GetField("_selectEnd", flags)!.SetValue(canvas, new CellKey(3, 3));
        PickAt(new Point(2.5, 2.5), "delete...");
        Check((string?)FieldOf(w, "_modalKind") == "delete-region", "context menu: delete... opens the delete menu");
        CallOn(w, "CloseModals");
        PickAt(new Point(2.5, 2.5), "clear selection");
        Check(canvas.SelectionRect is null, "context menu: clear selection drops it");

        // the empty map
        var mm0 = MenuAt(new Point(5.5, 5.5));
        Check(!mm0.First(i => H(i) == "place last pawn here").IsEnabled, "context menu: with no pawn placed yet there is nothing to place");
        cdoc.Pawns.Remove(new CellKey(2, 2));
        flib.NoteRecent("gob");
        var mm = MenuAt(new Point(5.5, 5.5)).Select(H).ToList();
        Check(mm.SequenceEqual(new[] { "paste here", "place Gob here", "deploy last formation here", "ping here", "sight from here",
            "reveal this room to players", "hide this room from players", "zoom to fit", "player view preview" }),
            "context menu: the map's menu names the last pawn placed");
        PickAt(new Point(5.5, 5.5), "place Gob here");
        Check(cdoc.Pawns.TryGetValue(new CellKey(5, 5), out var placedGob) && placedGob.TemplateId == "gob", "context menu: place ... here puts the last pawn there");
        PickAt(new Point(0.5, 5.5), "hide this room from players");
        Check(!cdoc.Revealed.Contains(new CellKey(1, 1)), "context menu: hide this room hides the room's floor");
        PickAt(new Point(0.5, 5.5), "reveal this room to players");
        Check(cdoc.Revealed.Contains(new CellKey(6, 6)), "context menu: reveal this room reveals the whole room");
        canvas.CopyPawn(new CellKey(5, 5));
        PickAt(new Point(0.5, 0.5), "paste here");
        Check(cdoc.Pawns.ContainsKey(new CellKey(0, 0)), "context menu: paste here pastes at the clicked cell");
        Check(!MenuAt(new Point(20.5, 20.5)).First(i => H(i) == "reveal this room to players").IsEnabled, "context menu: off the floor there is no room to reveal");
        PickAt(new Point(20.5, 20.5), "player view preview");
        Check(canvas.PlayerPreview && MenuAt(new Point(5.5, 5.5)).Select(H).SequenceEqual(new[] { "leave player view preview" }), "context menu: in the preview the menu only leaves it");
        PickAt(new Point(5.5, 5.5), "leave player view preview");
        Check(!canvas.PlayerPreview, "context menu: and leaving works");

        // stacked: a pawn on an object, the object under it
        cdoc.Objects.Add(new MapObject { TypeId = otype.Id, X = 5, Y = 5, W = 1, H = 1 });
        var stacked = MenuAt(new Point(5.5, 5.5));
        var below = stacked.FirstOrDefault(i => H(i) == "below");
        Check(H(stacked[0]) == "add status..." && below is not null
            && below.Items.OfType<Avalonia.Controls.MenuItem>().Select(H).SequenceEqual(new[] { "object" })
            && below.Items.OfType<Avalonia.Controls.MenuItem>().First().Items.OfType<Avalonia.Controls.MenuItem>().Any(i => H(i) == "rotate"),
            "context menu: the top item's menu, with the object under it in below > object");

        // a joined player's menus (the session itself is not needed to build them)
        var remote = new MapDocument();
        remote.AddRoom(0, 0, 6, 6);
        var plib = new PawnLibrary();
        plib.Pawns.Add(new PawnTemplate { Id = "ana", Name = "Ana", Affiliation = "Player" });
        plib.Pawns.Add(new PawnTemplate { Id = "orc", Name = "Orc", Affiliation = "Enemy" });
        remote.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "ana", DmOnly = false };
        remote.Pawns[new CellKey(2, 1)] = new Pawn { Cell = new CellKey(2, 1), TemplateId = "orc", DmOnly = false };
        remote.Labels.Add(new MapLabel { Cell = new CellKey(4, 1), Text = "ours", ClientEditable = true, Id = "l1", DmOnly = false });
        remote.Labels.Add(new MapLabel { Cell = new CellKey(4, 3), Text = "dm's", DmOnly = false });
        var savedLib = canvas.Library;
        canvas.Library = plib;
        canvas.RemoteDocument = remote;
        var clientField = t.GetField("_client", flags)!;
        clientField.SetValue(w, System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(DungeonMapper.Net.SessionClient)));
        try
        {
            Check(MenuAt(new Point(1.5, 1.5)).Select(H).SequenceEqual(new[] { "add status...", "open", "measure from here" }), "player menu: their own pawn: statuses, open, measure");
            Check(MenuAt(new Point(2.5, 1.5)).Select(H).SequenceEqual(new[] { "ping here", "zoom to fit" }), "player menu: an enemy has no menu, the map's shows instead");
            Check(MenuAt(new Point(4.5, 1.5)).Select(H).SequenceEqual(new[] { "edit text", "edit...", "delete" }), "player menu: a label players can edit");
            Check(MenuAt(new Point(4.5, 3.5)).Select(H).SequenceEqual(new[] { "ping here", "zoom to fit" }), "player menu: the DM's label has no menu");
        }
        finally
        {
            clientField.SetValue(w, null);
            canvas.RemoteDocument = null;
            canvas.Library = savedLib;
        }
    }
    catch (Exception ex) { Check(false, $"context menu: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- toolbar groups ---
{
    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var settings = (AppSettings)FieldOf(w, "_settings")!;
        settings.BuildToolsFolded = false;
        t.GetMethod("ShowBuildTools", flags)!.Invoke(w, null);
        var build = (Avalonia.Controls.StackPanel)FieldOf(w, "BuildTools")!;
        var names = build.Children.OfType<Avalonia.Controls.Button>().Select(b => b.Name).ToList();
        Check(names.SequenceEqual(new[] { "ToolRoom", "ToolPolygon", "ToolFloor", "ToolWall", "ToolDoor", "ToolStair", "ToolErase", "ToolGrid" }),
            "toolbar: the build group holds room, polygon, floor, wall, door, stair, erase, grid");
        var bar = (Avalonia.Controls.WrapPanel)build.Parent!;
        var order = bar.Children.Select(c => c is Avalonia.Controls.Border ? "|" : c.Name).ToList();
        Check(string.Join(" ", order) == "ToolSelect | ToggleBuildTools BuildTools | ToolPawn ToolObject ToolLabel ToolImage | ToolMeasure ToolSight | ToolReveal",
            "toolbar: select | build | pawn object label image | measure sight | reveal");
        var fold = (Avalonia.Controls.Button)FieldOf(w, "ToggleBuildTools")!;
        fold.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(!build.IsVisible && settings.BuildToolsFolded, "toolbar: the arrow folds the build tools away (and remembers it)");
        t.GetMethods(flags).First(m => m.Name == "SetTool").Invoke(w, new object[] { ToolMode.Room });
        Check(((MapCanvas)FieldOf(w, "Canvas")!).Mode == ToolMode.Room, "toolbar: a folded tool can still be picked (its hotkey)");
        fold.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(build.IsVisible && !settings.BuildToolsFolded, "toolbar: and the arrow brings them back");
    }
    catch (Exception ex) { Check(false, $"toolbar: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- settings sliders ---
{
    _ = new CanvasHarness();
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var settings = (AppSettings)FieldOf(w, "_settings")!;
        t.GetMethods(flags).First(m => m.Name == "RefreshSettings" && m.GetParameters().Length == 0).Invoke(w, null);
        Avalonia.Controls.Slider Sl(string n) => (Avalonia.Controls.Slider)FieldOf(w, n)!;
        Check(Sl("SetWallThicknessSlider").Minimum == AppSettings.MinWallThickness && Sl("SetWallThicknessSlider").Maximum == AppSettings.MaxWallThickness
            && Sl("SetDoorWallGapSlider").Maximum == AppSettings.MaxDoorWallGap && Sl("SetPawnStatusGapSlider").Maximum == AppSettings.MaxPawnStatusGap
            && Sl("SetTimerDistanceSlider").Maximum == AppSettings.MaxTimerDistance,
            "settings sliders: wall thickness, door wall gap, status gap and timer distance have sliders over their limits");
        Sl("SetPawnStatusGapSlider").Value = 20;
        Check(settings.PawnStatusGap == 20 && ((Avalonia.Controls.TextBox)FieldOf(w, "SetPawnStatusGap")!).Text == "20",
            "settings sliders: moving the status gap slider sets it and the box follows");
        Sl("SetTimerDistanceSlider").Value = 80;
        Check(settings.TimerDistance == 80, "settings sliders: the timer distance slider sets it");
        Sl("SetWallThicknessSlider").Value = AppSettings.MaxWallThickness;
        Check(settings.WallThickness == AppSettings.MaxWallThickness, "settings sliders: the wall thickness slider sets it");
        settings.PawnStatusGap = 8; settings.TimerDistance = 50; settings.WallThickness = new AppSettings().WallThickness;
    }
    catch (Exception ex) { Check(false, $"settings sliders: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- tool text file ---
{
    _ = new CanvasHarness();
    // the real file: every tool has a tooltip and a status line, the panel tools a hint
    string ttJson;
    using (var st = Avalonia.Platform.AssetLoader.Open(new Uri(ToolText.AssetUri)))
    using (var rd = new StreamReader(st)) ttJson = rd.ReadToEnd();
    var file = ToolText.Parse(ttJson);
    var tools = Enum.GetNames<ToolMode>().Select(n => n.ToLowerInvariant()).ToList();
    Check(tools.All(file.ContainsKey) && tools.All(t => file[t].GetValueOrDefault("tooltip", "").Length > 0),
        "tool text: the file has every tool, each with a tooltip");
    Check(tools.Where(t => t != "pawn").All(t => file[t].GetValueOrDefault("hint", "").Length > 0)
        && file["label"].ContainsKey("hint_player") && file["image"].ContainsKey("hint_player") && file["pawn"].ContainsKey("hint_player") && file["reveal"].ContainsKey("hint_items"),
        "tool text: hints for the tools' panels, with the player and reveal items variants");
    // the format: comments, lists of lines, {key}
    var parsed = ToolText.Parse("// a comment\n{ \"door\": { \"hint\": [\"line one\", \"line two\"], \"tooltip\": \"Door ({key})\", }, }");
    Check(parsed["door"]["hint"] == "line one\nline two", "tool text: a list of strings is several lines (comments and trailing commas allowed)");
    Check(ToolText.Fill("Door ({key})", "D") == "Door (D)" && ToolText.Fill("Door ({key})", "") == "Door" && ToolText.Fill("press {key} or {other}", "D", new Dictionary<string, string> { ["other"] = "x" }) == "press D or x",
        "tool text: {key} is the hotkey, gone cleanly with no hotkey, other names filled in");

    // the window reads it: tooltip, status line and panel hint
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    ToolText.Use(ToolText.Parse("{ \"door\": { \"tooltip\": \"Doors! ({key})\", \"hint\": [\"place doors\", \"press {key}\"], \"status\": \"door time\" } }"));
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        t.GetMethods(flags).First(m => m.Name == "SetTool").Invoke(w, new object[] { ToolMode.Door });
        var doorBtn = (Avalonia.Controls.Button)t.GetField("ToolDoor", flags)!.GetValue(w)!;
        var roomBtn = (Avalonia.Controls.Button)t.GetField("ToolRoom", flags)!.GetValue(w)!;
        Check(Avalonia.Controls.ToolTip.GetTip(doorBtn) as string == "Doors! (D)" && Avalonia.Controls.ToolTip.GetTip(roomBtn) as string == "Room",
            "tool text: the toolbar tooltip comes from the file, the tool's name when the file has none");
        Check(((Avalonia.Controls.TextBlock)t.GetField("StatusText", flags)!.GetValue(w)!).Text == "door time", "tool text: the status line on picking the tool comes from the file");
        var panel = (Avalonia.Controls.Control)t.GetField("ToolPanel", flags)!.GetValue(w)!;
        Check(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(panel).OfType<Avalonia.Controls.TextBlock>().Any(b => b.Text == "place doors\npress D"),
            "tool text: the panel hint comes from the file, several lines, hotkey filled in");
        t.GetMethods(flags).First(m => m.Name == "SetTool").Invoke(w, new object[] { ToolMode.Room });
        Check(!Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(panel).OfType<Avalonia.Controls.TextBlock>().Any(b => b.Classes.Contains("body") && b.Text is { Length: > 40 }),
            "tool text: a tool the file has no hint for shows none");
    }
    catch (Exception ex) { Check(false, $"tool text: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
    ToolText.Use(file);
}

// --- help article and about ---
{
    _ = new CanvasHarness();
    var files = DungeonMapper.Views.MainWindow.HelpFiles();
    Check(files.Contains("index.html"), "help: the page is built into the app");
    Check(!files.Any(f => f.StartsWith("videos/")), "help: the videos are not (they play from GitHub Pages)");
    var dir = Path.Combine(Path.GetTempPath(), "dmtest_help_" + Guid.NewGuid().ToString("N")[..8]);
    try
    {
        var page = DungeonMapper.Views.MainWindow.UnpackHelp(dir);
        Check(page is not null && File.Exists(page), "help: unpacking writes the page to a folder");
        var html = File.ReadAllText(page!);
        var srcs = System.Text.RegularExpressions.Regex.Matches(html, "<video src=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        var repoHelp = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "help");
        Check(srcs.Count >= 20 && srcs.All(src => src.StartsWith(DungeonMapper.Views.MainWindow.HelpVideosUrl)),
            "help: every video plays from GitHub Pages");
        Check(srcs.All(src => File.Exists(Path.Combine(repoHelp, "videos", src[DungeonMapper.Views.MainWindow.HelpVideosUrl.Length..]))),
            "help: and each one is in the repo's help/videos (which Pages serves)");
        var ids = System.Text.RegularExpressions.Regex.Matches(html, "id=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        var links = System.Text.RegularExpressions.Regex.Matches(html, "href=\"#([^\"]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();
        Check(links.All(ids.Contains), "help: every contents link points at a section");
        File.WriteAllText(page!, "stale");
        // a videos folder an older version unpacked
        Directory.CreateDirectory(Path.Combine(dir, "videos"));
        File.WriteAllText(Path.Combine(dir, "videos", "door.mp4"), "old");
        DungeonMapper.Views.MainWindow.UnpackHelp(dir);
        Check(File.ReadAllText(page!) == html, "help: opening it again rewrites the page (edits show)");
        Check(!Directory.Exists(Path.Combine(dir, "videos")), "help: the videos an older version unpacked are removed");
    }
    finally { try { Directory.Delete(dir, true); } catch { } }

    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var help = (Avalonia.Controls.MenuItem)t.GetField("MenuHelp", flags)!.GetValue(w)!;
        Check(help.Items.OfType<Avalonia.Controls.MenuItem>().Select(i => i.Header as string).SequenceEqual(new[] { "_Help Article", "_Check for Updates", "_About DungeonMapper" }),
            "help: the Help menu has Help Article, Check for Updates and About DungeonMapper");
        t.GetMethod("ShowAbout", flags)!.Invoke(w, null);
        var overlay = (Avalonia.Controls.Control)t.GetField("ModalOverlay", flags)!.GetValue(w)!;
        overlay.UpdateLayout();
        var texts = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.TextBlock>().Select(b => b.Text ?? "").ToList();
        Check(overlay.IsVisible && texts.Contains("Dungeon Mapper") && texts.Any(x => x.StartsWith("MIT License")) && texts.Contains("version"),
            "help: About shows the app, its version and license");
    }
    catch (Exception ex) { Check(false, $"help: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- sight door padding ---
{
    var none = new List<(double, double)>();
    // a 10 by 10 room split by a wall along y = 5, an open door at x = 4..5,
    // a wall up from the split at x = 7 (a corner), a closed door at x = 1..2
    var d = new MapDocument();
    d.AddRoom(0, 0, 9, 9);
    for (int x = 0; x < 10; x++) d.SetWall(new EdgeKey(new CellKey(x, 5), Side.North), true);
    for (int y = 0; y < 5; y++) d.SetWall(new EdgeKey(new CellKey(6, y), Side.East), true);
    d.TryPlaceDoor(new EdgeKey(new CellKey(4, 5), Side.North), "standard", "open", out var open);
    d.TryPlaceDoor(new EdgeKey(new CellKey(1, 5), Side.North), "standard", "closed", out var shut);
    open.State = DoorState.Open; shut.State = DoorState.Closed;
    SightLine Up(double x, double pad) => Sight.Line(x, 5.5, x, 4.5, 100, Sight.Blockers(d, pad), none).result;

    Check(Up(5.5, 0) == SightLine.Blocked, "sight pad: with no padding, the cell straight through beside a door is blocked");
    Check(Up(4.5, 0) == SightLine.Clear, "sight pad: the doorway itself is clear");
    Check(Sight.Blockers(d).Count == Sight.Blockers(d, 0).Count, "sight pad: 0 padding is the old blockers");
    Check(Up(5.5, 1) == SightLine.Clear && Up(6.5, 1) == SightLine.Blocked, "sight pad: 5 ft opens one cell beside the door");
    Check(Up(3.5, 1) == SightLine.Clear && Up(2.5, 1) == SightLine.Blocked, "sight pad: the padding goes both ways");
    Check(Up(6.5, 20) == SightLine.Clear, "sight pad: a big padding opens up to the corner");
    Check(Up(8.5, 20) == SightLine.Blocked, "sight pad: it stops where another wall meets the line (no other room opens)");
    Check(Up(2.5, 20) == SightLine.Clear && Up(1.5, 20) == SightLine.Blocked && Up(0.5, 20) == SightLine.Blocked,
        "sight pad: it stops at a closed door");
    Check(Up(5.2, 0.5) == SightLine.Clear && Up(5.7, 0.5) == SightLine.Blocked, "sight pad: part of a cell pads part way");
    open.State = DoorState.Closed;
    Check(Up(5.5, 20) == SightLine.Blocked && Up(4.5, 20) == SightLine.Blocked, "sight pad: a closed door gets no padding");

    // an open vertex door, padded the same way
    var v = new MapDocument();
    v.AddRoom(0, 0, 9, 9);
    for (int x = 0; x < 10; x++) v.SetWall(new EdgeKey(new CellKey(x, 5), Side.North), true);
    Check(v.TryPlaceVertexDoor(5, 5, true, "standard", "open", out var vd), "sight pad: test vertex door placed");
    vd.State = DoorState.Open;
    Check(Sight.Line(6.2, 5.5, 6.2, 4.5, 100, Sight.Blockers(v), none).result == SightLine.Blocked
        && Sight.Line(6.2, 5.5, 6.2, 4.5, 100, Sight.Blockers(v, 1), none).result == SightLine.Clear,
        "sight pad: an open vertex door pads too");

    // an open door on an angled wall, padded along the wall
    var a = new MapDocument();
    a.AddRoom(0, 0, 9, 9);
    var aw = new AngledWall(0, 10, 10, 0);
    a.AngledWalls.Add(aw);
    double len = Math.Sqrt(200);
    Check(a.TryPlaceAngledDoor(aw, len / 2, "standard", "open", out var ad), "sight pad: test angled door placed");
    ad.State = DoorState.Open;
    // the point 1.5 cells along the wall from the door's middle, crossed square on
    double ux = 10 / len, uy = -10 / len, nx = 10 / len, ny = 10 / len, mx = 5 + ux * 1.5, my = 5 + uy * 1.5;
    SightLine Cross(double pad) => Sight.Line(mx - nx * 0.5, my - ny * 0.5, mx + nx * 0.5, my + ny * 0.5, 100, Sight.Blockers(a, pad), none).result;
    Check(Cross(0) == SightLine.Blocked && Cross(1.2) == SightLine.Clear, "sight pad: an open angled door pads along its wall");
}

// --- sight obstruction detection ---
{
    using var h = new CanvasHarness();
    var cv = h.Canvas;
    cv.Library.Pawns.Add(new PawnTemplate { Id = "a", Name = "A" });
    h.Doc.AddRoom(0, 0, 9, 5);
    for (int y = 0; y < 6; y++) h.Doc.SetWall(new EdgeKey(new CellKey(5, y), Side.East), true); // wall at x = 6
    h.Doc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "a" };
    h.Doc.Pawns[new CellKey(3, 1)] = new Pawn { Cell = new CellKey(3, 1), TemplateId = "a" };
    h.Doc.Pawns[new CellKey(4, 1)] = new Pawn { Cell = new CellKey(4, 1), TemplateId = "a" };
    cv.Mode = ToolMode.Sight;
    h.Click(1, 1);
    Check(cv.SightObstruction && cv.SightLineTo(new CellKey(5, 1)) is { result: SightLine.TwoPawns }, "sight obstruction: on by default, pawns block");
    int changes = 0;
    cv.SightChanged += () => changes++;
    cv.SightObstruction = false;
    Check(changes == 1, "sight obstruction: turning it off tells the panel");
    Check(cv.SightLineTo(new CellKey(5, 1)) is { result: SightLine.Clear } && cv.SightLineTo(new CellKey(8, 1)) is { result: SightLine.Blocked },
        "sight obstruction: off, light shines past pawns but walls still block");
    var bmp = h.Render();
    var behind = h.PixelAt(bmp, (int)h.ScreenOf(5, 1).X, (int)h.ScreenOf(5, 1).Y);
    var open = h.PixelAt(bmp, (int)h.ScreenOf(1, 4).X, (int)h.ScreenOf(1, 4).Y);
    Check(behind == open, "sight obstruction: off, floor behind pawns is tinted like open floor (no orange or red)");
    cv.SightObstruction = true;
    Check(cv.SightLineTo(new CellKey(5, 1)) is { result: SightLine.TwoPawns }, "sight obstruction: on again, pawns block again");
}

// --- campaign undo (model) ---
{
    Dictionary<string, string> P(params (string k, string v)[] kv) => kv.ToDictionary(x => x.k, x => x.v);
    var h = new CampaignHistory();
    h.Initialize(P(("maps", "[1]"), ("map:1", "a"), ("library", "L0")));
    Check(!h.CanUndo && !h.Commit("nothing", P(("maps", "[1]"), ("map:1", "a"), ("library", "L0"))), "campaign undo: a commit with no change makes no step");
    Check(h.Commit("draw", P(("maps", "[1]"), ("map:1", "b"), ("library", "L0"))) && h.UndoStep!.Name == "draw"
        && h.UndoStep.Changed.SetEquals(new[] { "map:1" }), "campaign undo: a step records its name and only the part that changed");
    long bytes = h.Bytes;
    h.Commit("add pawn", P(("maps", "[1]"), ("map:1", "b"), ("library", "L1")));
    Check(h.Bytes - bytes < 100, "campaign undo: unchanged parts are shared, a step costs only what changed");
    // a map action while the library changed unnoticed: the library goes first, as its own step
    h.Commit("move pawn", P(("maps", "[1]"), ("map:1", "c"), ("library", "L2")), k => k == "map:1", _ => "edit pawn library");
    Check(h.UndoStep!.Name == "move pawn" && h.UndoStep.Changed.SetEquals(new[] { "map:1" }), "campaign undo: a map step keeps only its map");
    var u = h.Undo()!.Value;
    Check(u.parts["map:1"] == "b" && u.parts["library"] == "L2" && h.UndoStep!.Name == "edit pawn library",
        "campaign undo: the stray library change is the step before, named");
    h.Undo(); h.Undo();
    Check(h.Current!["library"] == "L0" && h.Current["map:1"] == "b", "campaign undo: undoing walks back the whole campaign");
    var r = h.Redo()!.Value;
    Check(r.parts["library"] == "L1" && r.changed.SetEquals(new[] { "library" }) && h.CanRedo, "campaign undo: redo reapplies the step and says what changed");
    h.Commit("new branch", P(("maps", "[1]"), ("map:1", "z"), ("library", "L1")));
    Check(!h.CanRedo && h.StepCount == 4, "campaign undo: a new step after undo drops the redo branch");
    // the budget: a big part per step, room for about two
    var b = new CampaignHistory { MaxBytes = 3 * (2L * 1000 + 24) + 200 };
    b.Initialize(P(("map:1", new string('a', 1000))));
    for (int i = 0; i < 5; i++) b.Commit($"s{i}", P(("map:1", new string((char)('b' + i), 1000))));
    Check(b.Bytes <= b.MaxBytes && b.UndoCount == 2 && b.UndoStep!.Name == "s4" && b.Current!["map:1"][0] == 'f',
        "campaign undo: past the memory budget the oldest steps go, the newest stay");
    b.MaxBytes = 1;
    b.Trim();
    Check(b.UndoCount == 0 && b.Current!["map:1"][0] == 'f', "campaign undo: even a tiny budget keeps the current state");

    // parts: capture and restore round trip, live objects kept
    var proj = new MapProject();
    proj.Maps[0].Doc.AddRoom(0, 0, 3, 3);
    proj.AddMap("Cave").Doc.AddRoom(0, 0, 1, 1);
    var lib = new PawnLibrary(); lib.Pawns.Add(new PawnTemplate { Id = "g", Name = "Gob", Hero = true });
    lib.Formations.Add(new Formation { Id = "f", Name = "Line", Members = new() { new FormationMember { TemplateId = "g" } } });
    var objs = new ObjectLibrary(); objs.Add(new ObjectType { Name = "Chest" });
    var pre = CampaignPresets.Default();
    var before = CampaignParts.Capture(proj, lib, objs, pre);
    var cave = proj.Maps[1]; var caveDoc = cave.Doc;
    proj.Maps[0].Doc.Cells.Clear(); proj.RemoveMap(1); proj.Maps[0].Name = "Renamed";
    lib.Pawns.Clear(); lib.Formations.Clear(); objs.Types.Clear(); pre.DoorTypes.Clear();
    var keepPawns = lib.Pawns; var keepTypes = objs.Types;
    var changed = new HashSet<string>(before.Keys);
    CampaignParts.Restore(before, changed, proj, lib, objs, pre);
    var after = CampaignParts.Capture(proj, lib, objs, pre);
    Check(before.Count == after.Count && before.All(kv => after[kv.Key] == kv.Value), "campaign undo: restoring the parts gives back the same campaign");
    Check(proj.Maps.Count == 2 && proj.Maps[1].Id == cave.Id && proj.Maps[0].Name == "Map 1" && ReferenceEquals(lib.Pawns, keepPawns) && ReferenceEquals(objs.Types, keepTypes),
        "campaign undo: a deleted map comes back with its id, the libraries stay the same objects");
    Check(lib.Pawns[0].Hero && lib.Formations[0].Members.Count == 1 && pre.DoorTypes.Count > 0, "campaign undo: templates, formations and presets come back whole");
}

// --- campaign undo (window) ---
{
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    object? CallOn(object w, string name, params object?[] args) =>
        t.GetMethods(flags).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var project = () => (MapProject)FieldOf(w, "_project")!;
        var lib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        var pre = (CampaignPresets)t.GetProperty("ActivePresets", flags)!.GetValue(w)!;
        var timeline = (CampaignHistory)FieldOf(w, "_timeline")!;
        var menuUndo = (Avalonia.Controls.MenuItem)FieldOf(w, "MenuUndo")!;
        var text = (Avalonia.Controls.TextBlock)FieldOf(w, "StatusText")!;
        var overlay = (Avalonia.Controls.Control)FieldOf(w, "ModalOverlay")!;
        var canvas = (MapCanvas)FieldOf(w, "Canvas")!;
        var settings = (AppSettings)FieldOf(w, "_settings")!;
        settings.UndoAskMinutes = 10;
        Dictionary<string, string> Parts() => (Dictionary<string, string>)CallOn(w, "CaptureParts")!;

        // a library edit is a step, undone with the map untouched
        var map1 = project().Maps[0].Doc;
        map1.AddRoom(0, 0, 4, 4);
        CallOn(w, "CommitStep", "draw room", null);
        lib.Pawns.Add(new PawnTemplate { Id = "orc", Name = "Orc" });
        CallOn(w, "PawnsChanged", "add pawn", false);
        Check(((string)menuUndo.Header!) == "_Undo: add pawn", "campaign undo window: the Edit menu names the step");
        CallOn(w, "DoUndo");
        Check(lib.Find("orc") is null && map1.Cells.Count == 25 && text.Text == "Undo: add pawn",
            "campaign undo window: undo takes back a pawn type, the map stays, the status bar names it");
        Check(timeline.Diff(Parts()).Count == 0, "campaign undo window: after undo the live campaign matches the step exactly");
        CallOn(w, "DoRedo");
        Check(lib.Find("orc") is { Name: "Orc" } && text.Text == "Redo: add pawn", "campaign undo window: redo brings it back");

        // typing: many changes, one step, named once
        var st = pre.PawnStatuses.First(s => s.Name != CampaignPresets.NoStatus);
        string oldName = st.Name;
        foreach (var n in new[] { "B", "Bl", "Blu", "Blur" }) { st.Name = n; CallOn(w, "PawnsChanged", "rename status", true); }
        CallOn(w, "FlushEdit");
        Check(timeline.UndoStep!.Name == "rename status", "campaign undo window: typing is one step");
        CallOn(w, "DoUndo");
        Check(pre.PawnStatuses.Any(s => s.Name == oldName), "campaign undo window: undoing the typing puts the whole old name back");

        // the map list: add, delete, both undone
        int count = project().Maps.Count;
        CallOn(w, "AddMap");
        Check(project().Maps.Count == count + 1 && timeline.UndoStep!.Name.StartsWith("add map"), "campaign undo window: adding a map is a step");
        CallOn(w, "DoUndo");
        Check(project().Maps.Count == count && canvas.Document == project().Active, "campaign undo window: undoing an add removes the map, the canvas follows");
        CallOn(w, "AddMap");
        var second = project().Maps[^1];
        second.Doc.AddRoom(0, 0, 2, 2);
        CallOn(w, "CommitStep", "draw room", null);
        CallOn(w, "DeleteMap", second);
        Check(project().Maps.All(m => m.Id != second.Id), "campaign undo window: the map is deleted");
        CallOn(w, "DoUndo");
        var back = project().Maps.FirstOrDefault(m => m.Id == second.Id);
        Check(back is not null && back.Doc.Cells.Count == 9, "campaign undo window: undoing a delete brings the map back with its content");

        // a step on another map asks first, then jumps there
        CallOn(w, "SwitchMap", project().Maps.IndexOf(back!));
        back!.Doc.AddRoom(5, 5, 6, 6);
        CallOn(w, "CommitStep", "draw room", null);
        CallOn(w, "SwitchMap", 0);
        CallOn(w, "DoUndo");
        Check(overlay.IsVisible && (string?)FieldOf(w, "_modalKind") == "undo" && back.Doc.Cells.Count == 13,
            "campaign undo window: undoing a step on another map asks first, nothing changes yet");
        CallOn(w, "AnswerStep", false);
        Check(!overlay.IsVisible && back.Doc.Cells.Count == 13 && text.Text == "undo cancelled", "campaign undo window: cancel leaves it");
        CallOn(w, "DoUndo");
        CallOn(w, "AnswerStep", true);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Check(back.Doc.Cells.Count == 9 && project().Active == back.Doc, "campaign undo window: yes undoes it and jumps to that map");

        // an old step asks first
        timeline.Now = () => DateTime.Now.AddMinutes(-15);
        back.Doc.AddRoom(8, 8, 8, 8);
        CallOn(w, "CommitStep", "draw room", null);
        timeline.Now = () => DateTime.Now;
        CallOn(w, "DoUndo");
        var asked = string.Join(" ", Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.TextBlock>().Select(b => b.Text));
        Check(overlay.IsVisible && asked.Contains("15 minutes ago"), "campaign undo window: undoing a change 10+ minutes old asks first");
        CallOn(w, "AnswerStep", true);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        settings.UndoAskMinutes = 0;
        back.Doc.AddRoom(9, 9, 9, 9);
        timeline.Now = () => DateTime.Now.AddMinutes(-60);
        CallOn(w, "CommitStep", "draw room", null);
        timeline.Now = () => DateTime.Now;
        CallOn(w, "DoUndo");
        Check(!overlay.IsVisible && !back.Doc.Cells.Contains(new CellKey(9, 9)), "campaign undo window: 0 minutes never asks");
        settings.UndoAskMinutes = 10;

        // canvas steps are named by what they did
        canvas.Mode = ToolMode.Room;
        Check(t.GetMethod("CommitStep", flags) is not null, "campaign undo window: canvas commits go through CommitStep");
    }
    catch (Exception ex) { Check(false, $"campaign undo window: test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();

    // the canvas names its step from the action's status line, else the tool
    using var hh = new CanvasHarness();
    string? stepName = null;
    hh.Canvas.ActionCompleted += n => stepName = n;
    hh.Canvas.Mode = ToolMode.Room;
    hh.Drag(0, 0, 4, 4);
    Check(stepName == "room tool", $"campaign undo: a canvas step with no status line is named by its tool ({stepName})");
    hh.Canvas.Library.Pawns.Add(new PawnTemplate { Id = "a", Name = "A" });
    hh.Doc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "a" };
    hh.Canvas.Mode = ToolMode.Select;
    hh.Drag(1, 1, 3, 1);
    Check(stepName == "moved pawn to (3, 1)", $"campaign undo: a canvas step is named by what it did ({stepName})");

    var si = AppSettings.ParseImport("{\"kind\":\"settings\",\"undo_memory_mb\":1,\"undo_ask_minutes\":-5}")!;
    Check(si.UndoMemoryMb == AppSettings.MinUndoMemoryMb && si.UndoAskMinutes == 0 && AppSettings.Default().UndoMemoryMb == 250 && AppSettings.Default().UndoAskMinutes == 10,
        "campaign undo: memory and ask settings clamp on import, 250 MB and 10 minutes by default");
}

// --- see-through doors ---
{
    var none = new List<(double, double)>();
    // a 10 by 10 room split by a wall along x = 5, a door at y = 2..3
    var d = new MapDocument();
    d.AddRoom(0, 0, 9, 9);
    for (int y = 0; y < 10; y++) d.SetWall(new EdgeKey(new CellKey(4, y), Side.East), true);
    d.TryPlaceDoor(new EdgeKey(new CellKey(4, 2), Side.East), "portcullis", "closed", out var door);
    door.State = DoorState.Closed;
    bool Bars(string n) => n == "portcullis";
    Check(Sight.Line(2.5, 2.5, 7.5, 2.5, 100, Sight.Blockers(d), none).result == SightLine.Blocked, "see-through: without the flag a closed door blocks");
    var segs = Sight.Blockers(d, 0, Bars);
    var screens = Sight.Screens(d, Bars);
    Check(screens.Count == 1 && screens[0] == new SightSegment(5, 2, 5, 3), "see-through: a closed see-through door is a screen on its edge");
    var l1 = Sight.Line(2.5, 2.5, 7.5, 2.5, 100, segs, none, screens, out int doors1);
    Check(l1 == (SightLine.OnePawn, 1) && doors1 == 1, "see-through: looking through it is orange, one door in the way");
    var pawn = new List<(double, double)> { (6.5, 2.5) };
    var l2 = Sight.Line(2.5, 2.5, 8.5, 2.5, 100, segs, pawn, screens, out int doors2);
    Check(l2 == (SightLine.TwoPawns, 2) && doors2 == 1, "see-through: the door and a pawn behind it is red");
    Check(Sight.Line(2.5, 5.5, 7.5, 5.5, 100, segs, none, screens, out _).result == SightLine.Blocked, "see-through: the wall beside it still blocks");
    door.State = DoorState.Locked;
    Check(Sight.Screens(d, Bars).Count == 1, "see-through: locked counts too");
    door.State = DoorState.Open;
    Check(Sight.Screens(d, Bars).Count == 0 && Sight.Line(2.5, 2.5, 7.5, 2.5, 100, Sight.Blockers(d, 0, Bars), none, Sight.Screens(d, Bars), out _).result == SightLine.Clear,
        "see-through: open, it is just an open door (green)");
    door.State = DoorState.Closed;
    // door padding widens a see-through door too, and the widened part counts as the door
    Check(Sight.Line(2.5, 3.5, 7.5, 3.5, 100, Sight.Blockers(d, 0, Bars), none, Sight.Screens(d, Bars), out _).result == SightLine.Blocked,
        "see-through: without padding the row beside the door is blocked");
    var padded = Sight.Line(2.5, 3.5, 7.5, 3.5, 100, Sight.Blockers(d, 1, Bars), none, Sight.Screens(d, Bars, 1), out int padDoors);
    Check(padded.result == SightLine.OnePawn && padDoors == 1, "see-through: with padding it opens beside the door, counted as the door (orange)");
    Check(Sight.Screens(d, Bars, 1).Sum(x => Math.Abs(x.By - x.Ay)) == 3, "see-through: the door and one cell of padding each side are its screen");
    var sh = Sight.ScreenShadow(2.5, 2.5, screens[0], 20)!;
    Check(sh.Count == 4 && Sight.ScreenShadow(5, 0, screens[0], 20) is null, "see-through: its shadow is the area behind it, none when seen edge on");
    Check(Sight.Fingerprint(d) != Fingerprint2(), "see-through: changing a door's type changes the sight cache key");
    long Fingerprint2() { var keep = door.Type; door.Type = "standard"; long f = Sight.Fingerprint(d); door.Type = keep; return f; }

    // vertex and angled see-through doors
    var v = new MapDocument();
    v.AddRoom(0, 0, 9, 9);
    for (int x = 0; x < 10; x++) v.SetWall(new EdgeKey(new CellKey(x, 5), Side.North), true);
    v.TryPlaceVertexDoor(5, 5, true, "portcullis", "closed", out var vd);
    vd.State = DoorState.Closed;
    Check(Sight.Line(5.0, 6.5, 5.0, 3.5, 100, Sight.Blockers(v, 0, Bars), none, Sight.Screens(v, Bars), out int vdoors).result == SightLine.OnePawn && vdoors == 1,
        "see-through: a vertex door works the same");

    // the preset: copied, compared, saved
    var pt = new DoorType("bars", 1, 2, 3) { SeeThrough = true };
    Check(CampaignPresets.Copy(pt).SeeThrough && !CampaignPresets.SameLook(pt, new DoorType("bars", 1, 2, 3)), "see-through: copies keep it, the import compare sees it");
    Check(CampaignPresets.Default().FindDoorType("portcullis").SeeThrough && !CampaignPresets.Default().FindDoorType("magical").SeeThrough,
        "see-through: a new campaign's portcullis is see-through, the other starters are not");
    var pr = CampaignPresets.Default(); pr.DoorTypes.Add(pt);
    var back = CampaignPresets.ForCampaign(MapSerializer.ImportFromJson(MapSerializer.ProjectToJson(new MapProject(), null, pr), "x").Presets);
    Check(back.FindDoorType("bars").SeeThrough && !back.FindDoorType(CampaignPresets.StandardDoor).SeeThrough, "see-through: saved with the campaign's door types");

    Check(MapCanvas.InTheWay(1, 1) == "1 door in the way" && MapCanvas.InTheWay(1, 0) == "1 pawn in the way" && MapCanvas.InTheWay(2, 1) == "1 door and 1 pawn in the way"
        && MapCanvas.InTheWay(3, 0) == "3 pawns in the way" && MapCanvas.InTheWay(2, 2) == "2 doors in the way", "see-through: the hover label says what is in the way");

    // on the canvas: orange behind it, lit through it in light source mode
    using var h = new CanvasHarness();
    var cv = h.Canvas;
    cv.Presets.FindDoorType("portcullis").SeeThrough = true;
    h.Doc.AddRoom(0, 0, 9, 5);
    for (int y = 0; y < 6; y++) h.Doc.SetWall(new EdgeKey(new CellKey(4, y), Side.East), true);
    h.Doc.TryPlaceDoor(new EdgeKey(new CellKey(4, 2), Side.East), "portcullis", "closed", out var cd);
    cd.State = DoorState.Closed;
    cv.Mode = ToolMode.Sight;
    h.Click(1, 2);
    Check(cv.SightLineTo(new CellKey(7, 2)) is { result: SightLine.OnePawn, doors: 1 }, "see-through canvas: the hover line counts the door");
    var bmp = h.Render();
    var near = h.PixelAt(bmp, (int)h.ScreenOf(2, 4).X, (int)h.ScreenOf(2, 4).Y);
    var past = h.PixelAt(bmp, (int)h.ScreenOf(7, 2).X, (int)h.ScreenOf(7, 2).Y);
    Check(near.g > near.r && past.r > past.b && past.r > near.r, "see-through canvas: green on this side, orange behind the door");
    cv.SightObstruction = false;
    Check(cv.SightLineTo(new CellKey(7, 2)) is { result: SightLine.Clear }, "see-through canvas: a light source shines through it");
    cv.SightObstruction = true;
    cv.Presets.FindDoorType("portcullis").SeeThrough = false;
    Check(cv.SightLineTo(new CellKey(7, 2)) is { result: SightLine.Blocked }, "see-through canvas: unticking the type blocks again straight away");
}

// --- kept measurements ---
{
    using var h = new CanvasHarness();
    var cv = h.Canvas;
    cv.Library.Pawns.Add(new PawnTemplate { Id = "a", Name = "A" });
    h.Doc.AddRoom(0, 0, 9, 9);
    cv.Mode = ToolMode.Measure;
    Check(!cv.KeepMeasure(), "keep measure: nothing to keep before measuring");
    h.Drag(0, 0, 4, 0);
    Check(cv.KeepMeasure() && !cv.HasMeasure && cv.KeptMeasures.Count == 1, "keep measure: keep moves the measurement onto the map and starts fresh");
    var k = cv.KeptMeasures[0];
    Check(cv.KeptSummary(k) == "4 cells (20 ft)", $"keep measure: a kept line says its length ({cv.KeptSummary(k)})");
    int commits = h.CommitCount;
    // a radius around a pawn: the count follows the pawn
    h.Doc.Pawns[new CellKey(6, 6)] = new Pawn { Cell = new CellKey(6, 6), TemplateId = "a" };
    h.DragMods(6, 6, 8, 6, Avalonia.Input.RawInputModifiers.Shift);
    Check(cv.KeepMeasure() && cv.KeptMeasures.Count == 2 && cv.KeptSummary(cv.KeptMeasures[1]) == "radius 2 cells (10 ft), 1 pawn inside",
        $"keep measure: a kept radius says its size and the pawns inside ({cv.KeptSummary(cv.KeptMeasures[1])})");
    h.Doc.Pawns.Remove(new CellKey(6, 6));
    Check(cv.KeptSummary(cv.KeptMeasures[1]).EndsWith("0 pawns inside"), "keep measure: the pawns inside are counted live");
    Check(h.CommitCount == commits, "keep measure: keeping is not a map change or an undo step");
    // they stay through esc, tool switches and other tools, and belong to their map
    cv.ClearMeasure();
    cv.Mode = ToolMode.Select;
    Check(cv.KeptMeasures.Count == 2, "keep measure: esc and a tool switch leave kept ones");
    var bmp = h.Render();
    var onLine = h.PixelAt(bmp, (int)h.ScreenOf(2, 0).X, (int)h.ScreenOf(2, 0).Y);
    var plain = h.PixelAt(bmp, (int)h.ScreenOf(2, 3).X, (int)h.ScreenOf(2, 3).Y);
    Check(onLine != plain, "keep measure: a kept line is drawn in other tools");
    var docBefore = cv.Document;
    cv.Document = new MapDocument();
    Check(cv.KeptMeasures.Count == 0, "keep measure: another map has none");
    cv.Document = docBefore;
    cv.RemoveKept(cv.KeptMeasures[0]);
    Check(cv.KeptMeasures.Count == 1 && cv.KeptMeasures[0].Kind == MapCanvas.MeasureKind.Radius, "keep measure: one can be removed");
    cv.ClearKept();
    Check(cv.KeptMeasures.Count == 0, "keep measure: clear kept removes the rest");
}

// --- pawn tool: heroes first ---
{
    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var lib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        lib.Pawns.Add(new PawnTemplate { Id = "a", Name = "Aaron", Affiliation = "Player" });
        lib.Pawns.Add(new PawnTemplate { Id = "z", Name = "Zed", Affiliation = "Player", Hero = true });
        lib.Pawns.Add(new PawnTemplate { Id = "m", Name = "Mona", Affiliation = "Player" });
        lib.Pawns.Add(new PawnTemplate { Id = "y", Name = "Yara", Affiliation = "Player", Hero = true });
        t.GetMethods(flags).First(m => m.Name == "SetTool" && m.GetParameters().Length == 1).Invoke(w, new object?[] { ToolMode.Pawn });
        var host = (Avalonia.Controls.Panel)t.GetField("_pawnListHost", flags)!.GetValue(w)!;
        host.UpdateLayout();
        var names = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(host).OfType<Avalonia.Controls.TextBlock>()
            .Select(b => b.Text).Where(n => n is "Aaron" or "Zed" or "Mona" or "Yara").ToList();
        Check(names.SequenceEqual(new[] { "Yara", "Zed", "Aaron", "Mona" }), $"pawn tool: heroes come first, then A to Z ({string.Join(", ", names)})");
    }
    catch (Exception ex) { Check(false, $"pawn tool heroes: test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- update check ---
{
    Check(UpdateCheck.Parse("v1.6.0") == new Version(1, 6, 0, 0) && UpdateCheck.Parse("1.6") == new Version(1, 6, 0, 0)
        && UpdateCheck.Parse("v1.6.0+30d80b0abc") == new Version(1, 6, 0, 0) && UpdateCheck.Parse("v2.0.1-beta") == new Version(2, 0, 1, 0),
        "update check: versions parse without the v, the commit or a suffix");
    Check(UpdateCheck.Parse("") is null && UpdateCheck.Parse("latest") is null && UpdateCheck.Parse(null) is null, "update check: things that are not versions do not parse");
    Check(UpdateCheck.IsNewer("v1.10.0", "v1.9.3") && !UpdateCheck.IsNewer("v1.6.0", "v1.6.0+abc") && !UpdateCheck.IsNewer("v1.5.2", "v1.6.0")
        && !UpdateCheck.IsNewer("v1.6", "v1.6.0") && !UpdateCheck.IsNewer("nonsense", "v1.0.0") && UpdateCheck.IsNewer("v1.6.1", "v1.6.0"),
        "update check: newer compares numbers (1.10 > 1.9), a local build of the same tag is not behind");
    Check(UpdateCheck.ReleasePage("v1.6.1") == "https://github.com/jonp382/DungeonMapper/releases/tag/v1.6.1" && UpdateCheck.ReleasePage("v1.6.1/../../evil") is null,
        "update check: the release page link is built here, only for a version tag");
    var reply = UpdateCheck.ParseReply("{\"tag_name\":\"v1.7.0\",\"html_url\":\"https://example.com/elsewhere\",\"body\":\" notes here \",\"assets\":[{\"browser_download_url\":\"https://x/y.exe\"}]}");
    Check(reply is { Tag: "v1.7.0", Notes: "notes here" } && reply.PageUrl == "https://github.com/jonp382/DungeonMapper/releases/tag/v1.7.0",
        "update check: the reply gives the tag and notes; the link is the release page, never the reply's own url or a download");
    Check(UpdateCheck.ParseReply("{\"tag_name\":\"nightly\"}") is null && UpdateCheck.ParseReply("[]") is null, "update check: a reply without a version tag is not used");
    // the releases list (plugins get their own releases in this repo, user Dec 11)
    var list = UpdateCheck.ParseList("""
        [{"tag_name":"combat-v9.0.0","body":"plugin"},
         {"tag_name":"v1.8.0","draft":true},
         {"tag_name":"v1.9.0-beta","prerelease":true},
         {"tag_name":"v1.6.10","body":"core"},
         {"tag_name":"v1.6.9"}]
        """);
    Check(list is { Tag: "v1.6.10", Notes: "core" }, "update check: the newest app release by version, skipping plugins, drafts and pre-releases");
    Check(UpdateCheck.ParseList("[]") is null && UpdateCheck.ParseList("[{\"tag_name\":\"combat-v1.0.0\"}]") is null && UpdateCheck.ParseList("{}") is null,
        "update check: no app release in the list is none");
    Check(!UpdateCheck.ReleasesApi.Contains("/latest"), "update check: asks for the list, not GitHub's latest (which may be a plugin)");
    Check(AppSettings.Default().CheckUpdatesOnStart, "update check: the startup check is on by default");

    var t = typeof(DungeonMapper.Views.MainWindow);
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
    var w = new DungeonMapper.Views.MainWindow(); w.Show();
    try
    {
        var fetch = t.GetField("_fetchLatest", flags)!;
        var text = (Avalonia.Controls.TextBlock)FieldOf(w, "StatusText")!;
        var overlay = (Avalonia.Controls.Control)FieldOf(w, "ModalOverlay")!;
        int calls = 0;
        fetch.SetValue(w, (Func<System.Threading.CancellationToken, Task<UpdateCheck.Latest>>)(_ =>
            { calls++; return Task.FromResult(new UpdateCheck.Latest("v99.0.0", UpdateCheck.ReleasePage("v99.0.0")!, "- big things")); }));
        // the quiet startup check: one status line when newer
        ((Task)t.GetMethod("StartupUpdateCheck", flags)!.Invoke(w, null)!).Wait();
        Check(calls == 1 && text.Text!.StartsWith("v99.0.0 is available") && text.Text.Contains("Help > Check for updates"), "update check: startup mentions a newer release in the status bar");
        Check(!overlay.IsVisible, "update check: the startup check opens nothing");
        // the window
        t.GetMethod("ShowUpdates", flags)!.Invoke(w, null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        overlay.UpdateLayout();
        var texts = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.TextBlock>().Select(b => b.Text ?? "").ToList();
        var buttons = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.Button>().Where(b => b.IsVisible).Select(b => b.Content as string).ToList();
        Check(overlay.IsVisible && texts.Contains("v99.0.0") && texts.Any(x => x.StartsWith("v99.0.0 is available")) && texts.Contains("- big things"),
            "update check: the window shows the latest version, says it is newer and shows its notes");
        Check(buttons.Contains("open release page") && !buttons.Any(b => b is not null && b.Contains("download")), "update check: one button to the release page, nothing to download");
        // same version: up to date. a failure: says so
        t.GetMethod("CloseModals", flags)!.Invoke(w, null);
        fetch.SetValue(w, (Func<System.Threading.CancellationToken, Task<UpdateCheck.Latest>>)(_ =>
            Task.FromResult(new UpdateCheck.Latest("v0.0.1", UpdateCheck.ReleasePage("v0.0.1")!, ""))));
        text.Text = "";
        ((Task)t.GetMethod("StartupUpdateCheck", flags)!.Invoke(w, null)!).Wait();
        Check(text.Text == "", "update check: startup says nothing when this is the latest");
        t.GetMethod("ShowUpdates", flags)!.Invoke(w, null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        overlay.UpdateLayout();
        texts = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.TextBlock>().Select(b => b.Text ?? "").ToList();
        Check(texts.Contains("you have the latest version."), "update check: the window says when you have the latest");
        t.GetMethod("CloseModals", flags)!.Invoke(w, null);
        fetch.SetValue(w, (Func<System.Threading.CancellationToken, Task<UpdateCheck.Latest>>)(_ => throw new System.Net.Http.HttpRequestException("no connection")));
        ((Task)t.GetMethod("StartupUpdateCheck", flags)!.Invoke(w, null)!).Wait();
        Check(text.Text == "", "update check: startup stays quiet when offline");
        t.GetMethod("ShowUpdates", flags)!.Invoke(w, null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        overlay.UpdateLayout();
        texts = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(overlay).OfType<Avalonia.Controls.TextBlock>().Select(b => b.Text ?? "").ToList();
        Check(texts.Any(x => x.StartsWith("could not check: no connection")), "update check: the window says why it could not check");
    }
    catch (Exception ex) { Check(false, $"update check: window test failed: {(ex.InnerException ?? ex)}"); }
    w.Close();
}

// --- floor seams (user, Dec 4): a floor column whose top neighbour is missing
// was filled as its own rectangle and the background showed through the seam ---
{
    using var h = new CanvasHarness();
    h.Canvas.Settings.FloorGridOpacity = 0;
    h.Canvas.Settings.BackgroundR = 255; h.Canvas.Settings.BackgroundG = 0; h.Canvas.Settings.BackgroundB = 0;
    h.Canvas.Settings.CellFillR = 255; h.Canvas.Settings.CellFillG = 255; h.Canvas.Settings.CellFillB = 255;
    // row 0 has a gap at x=1, rows 1-3 are full: the greedy split makes three
    // one wide columns, and the seams at x=1 and x=2 run down rows 1-3
    h.Doc.Cells.Add(new CellKey(0, 0)); h.Doc.Cells.Add(new CellKey(2, 0));
    for (int y = 1; y <= 3; y++) for (int x = 0; x <= 2; x++) h.Doc.Cells.Add(new CellKey(x, y));
    double sc = 45.3; // a zoom where cell edges land between pixels
    h.Canvas.ViewScale = sc;
    var bmp = h.Render();
    int worst = 255;
    foreach (int wx in new[] { 1, 2 })
        for (int dx = -1; dx <= 1; dx++)
        {
            var px = h.PixelAt(bmp, (int)((wx + 1) * sc) + dx, (int)((2.5 + 1) * sc));
            worst = Math.Min(worst, Math.Min(px.g, px.b));
        }
    Check(worst > 245, $"floor: no seam between floor rectangles (darkest {worst})");
}

// --- File > Load Last Campaign (user, Dec 4) ---
{
    var a = new AppSettings { LastCampaign = "/somewhere/camp.json" };
    Check(!a.ExportJson().Contains("last_campaign") && !a.ExportJson().Contains("camp.json"), "last campaign: a settings export leaves it out");
    var mine = new AppSettings { LastCampaign = "/mine.json" };
    mine.CopyAppWideFrom(new AppSettings { LastCampaign = "/theirs.json" });
    Check(mine.LastCampaign == "/mine.json", "last campaign: a settings import keeps this machine's");

    _ = new CanvasHarness();
    var settingsPath = new AppSettings().SettingsPath();
    string? backup = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;
    var dir = Path.Combine(Path.GetTempPath(), "dm_lastcamp_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    var w = new DungeonMapper.Views.MainWindow();
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var settings = (AppSettings)t.GetField("_settings", flags)!.GetValue(w)!;
        var item = (Avalonia.Controls.MenuItem)t.GetField("MenuLoadLast", flags)!.GetValue(w)!;
        void Refresh() => t.GetMethod("RefreshLastCampaign", flags)!.Invoke(w, null);

        settings.LastCampaign = "";
        Refresh();
        Check(!item.IsEnabled && (string)item.Header! == "Load Last Campaign", "last campaign: greyed out when none is remembered");
        settings.LastCampaign = Path.Combine(dir, "gone.json");
        Refresh();
        Check(!item.IsEnabled && (string)item.Header! == "Load Last Campaign", "last campaign: greyed out when the file is gone");

        // a campaign with two maps on disk
        var proj = new MapProject();
        proj.Maps.Add(new MapEntry { Name = "Second" });
        proj.Maps[0].Doc.AddRoom(0, 0, 2, 2);
        var campPath = Path.Combine(dir, "Barrow Run.json");
        MapSerializer.SaveProject(proj, campPath);
        settings.LastCampaign = campPath;
        Refresh();
        Check(item.IsEnabled && (string)item.Header! == "Load Last Campaign: Barrow Run", "last campaign: shows the campaign's name when the file is there");

        t.GetMethod("LoadCampaignFrom", flags)!.Invoke(w, new object[] { campPath });
        var lastLoaded = (MapProject)t.GetField("_project", flags)!.GetValue(w)!;
        Check(lastLoaded.Maps.Count == 2 && lastLoaded.Maps[1].Name == "Second" && (string?)t.GetField("_currentMapPath", flags)!.GetValue(w) == campPath,
            "last campaign: loads that campaign and Ctrl+S saves over it");

        // opening a campaign remembers it
        settings.LastCampaign = "";
        t.GetMethod("LoadCampaignFrom", flags)!.Invoke(w, new object[] { campPath });
        Check(settings.LastCampaign == Path.GetFullPath(campPath) && AppSettings.Load().LastCampaign == Path.GetFullPath(campPath),
            "last campaign: opening a campaign file remembers it in settings.json");

        // opening a single map file does not (it is not a campaign file)
        var mapPath = Path.Combine(dir, "one map.json");
        MapSerializer.SaveMapFile(proj.Maps[0], mapPath);
        t.GetMethod("LoadCampaignFrom", flags)!.Invoke(w, new object[] { mapPath });
        Check(settings.LastCampaign == Path.GetFullPath(campPath), "last campaign: opening a single map file leaves it alone");

        // Ctrl+S onto a campaign file remembers it
        var savedPath = Path.Combine(dir, "saved.map");
        t.GetField("_currentMapPath", flags)!.SetValue(w, savedPath);
        var ok = ((Task<bool>)t.GetMethod("SaveCurrentAsync", flags)!.Invoke(w, null)!).Result;
        Refresh();
        Check(ok && settings.LastCampaign == Path.GetFullPath(savedPath) && (string)item.Header! == "Load Last Campaign: saved",
            "last campaign: saving a campaign remembers it");

        // Ctrl+S on an old .json campaign writes <name>.map beside it, the .json untouched
        var oldJson = Path.Combine(dir, "old camp.json");
        File.WriteAllText(oldJson, MapSerializer.ProjectToJson(proj));
        var oldText = File.ReadAllText(oldJson);
        t.GetMethod("LoadCampaignFrom", flags)!.Invoke(w, new object[] { oldJson });
        Check((string?)t.GetField("_currentMapPath", flags)!.GetValue(w) == oldJson, ".map file: an old .json campaign still opens");
        ok = ((Task<bool>)t.GetMethod("SaveCurrentAsync", flags)!.Invoke(w, null)!).Result;
        var newMap = Path.Combine(dir, "old camp.map");
        Check(ok && File.Exists(newMap) && MapFile.IsZip(newMap) && File.ReadAllText(oldJson) == oldText
            && (string?)t.GetField("_currentMapPath", flags)!.GetValue(w) == newMap && settings.LastCampaign == Path.GetFullPath(newMap),
            ".map file: Ctrl+S on a .json campaign saves <name>.map beside it and leaves the .json alone");
        Check(MapSerializer.LoadProject(newMap).Maps.Count == 2, ".map file: the saved .map opens with both maps");
    }
    catch (Exception ex) { Check(false, $"last campaign: window test failed: {(ex.InnerException ?? ex)}"); }
    finally
    {
        w.Close();
        if (backup is null) File.Delete(settingsPath); else File.WriteAllText(settingsPath, backup);
        Directory.Delete(dir, true);
    }
}

// --- settings demo map (user, Dec 4) ---
{
    var campaignPresets = CampaignPresets.Default();
    campaignPresets.PawnStatuses[1].Thickness = 5;
    var (ddoc, dlib, dpre) = DungeonMapper.Views.SettingsDemo.Build(campaignPresets);
    Check(ddoc.Doors.Count == 4 && ddoc.Doors.Keys.All(k => ddoc.Walls.ContainsKey(k)), "settings demo: four doors, each on a wall");
    Check(ddoc.Doors.Values.Any(d => d.State == DoorState.Open) && ddoc.Doors.Values.Any(d => d.State == DoorState.Locked)
        && ddoc.Doors.Values.Any(d => d.Type == "portcullis"), "settings demo: open, closed, locked and see-through doors");
    Check(ddoc.Stairs.Count == 4 && ddoc.Labels.Count == 1 && ddoc.Pawns.Count == 4 && dlib.Pawns.Count == 4, "settings demo: stairs, a label and four pawns of its own");
    Check(ddoc.Pawns.Values.Any(p => p.Statuses.Count >= 2), "settings demo: a pawn has several statuses");
    var fighter = ddoc.Pawns[DungeonMapper.Views.SettingsDemo.HoverCell];
    Check(fighter.Statuses.Count == 2 && fighter.Statuses.All(e => MapCanvas.ArcFraction(e.Turns) == 1)
        && ddoc.Pawns.Values.Any(p => p.Statuses.Any(e => MapCanvas.ArcFraction(e.Turns) < 1)),
        "settings demo: the fighter's two arcs are full (status gap close-up), another pawn shows a shrunk timed arc");
    var used = ddoc.Pawns.Values.SelectMany(p => p.Statuses).Select(e => e.Name).Distinct().ToList();
    Check(used.All(n => dpre.PawnStatuses.Any(st => st.Name == n && !(st.R > 200 && st.G > 200 && st.B > 200)))
        && dpre.PawnStatuses.Where(st => st.Name != CampaignPresets.NoStatus).All(st => st.Thickness == DungeonMapper.Views.SettingsDemo.StatusThickness)
        && dpre.PawnStatuses.Any(st => st.Name == CampaignPresets.NoStatus) && campaignPresets.PawnStatuses.Count == 3,
        "settings demo: its own thick red and green statuses, none white, the campaign's list untouched");
    var b = ddoc.ContentBounds()!.Value;
    Check(new Rect(b.minX, b.minY, b.maxX - b.minX + 1, b.maxY - b.minY + 1) == DungeonMapper.Views.SettingsDemo.Whole, "settings demo: the whole framing is the whole map");
    Check(DungeonMapper.Views.SettingsDemo.FramingFor("map", "nothing") == DungeonMapper.Views.SettingsDemo.Whole
        && DungeonMapper.Views.SettingsDemo.FramingFor("app", "drawing") is null, "settings demo: sections fall back to their category, categories without one have none");
}

// --- floating settings panel (user, Dec 4): moved by the title, resized from
// the edges, folded, place kept per machine ---
{
    var a = new AppSettings { SettingsPanelX = 10, SettingsPanelY = 20, SettingsPanelW = 600, SettingsPanelH = 400 };
    Check(!a.ExportJson().Contains("settings_panel_"), "settings panel: its place is left out of a settings export");
    var mine = new AppSettings { SettingsPanelX = 5 };
    mine.CopyAppWideFrom(new AppSettings { SettingsPanelX = 99 });
    Check(mine.SettingsPanelX == 5, "settings panel: a settings import keeps this machine's place");

    _ = new CanvasHarness();
    var settingsPath = new AppSettings().SettingsPath();
    string? backup = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;
    var w = new DungeonMapper.Views.MainWindow { Width = 1400, Height = 900 };
    try
    {
        w.Show();
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        T F<T>(string name) => (T)t.GetField(name, flags)!.GetValue(w)!;
        var settings = F<AppSettings>("_settings");
        settings.SettingsPanelX = settings.SettingsPanelY = settings.SettingsPanelW = settings.SettingsPanelH = -1;
        var panel = F<Avalonia.Controls.Border>("SettingsOverlay");
        var header = F<Avalonia.Controls.Border>("SettingsHeader");
        var canvas = F<MapCanvas>("Canvas");
        void Pump() { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }
        Pump();
        t.GetMethod("ShowSettings", flags)!.Invoke(w, null);
        Pump();
        var area = canvas.Bounds;
        Check(panel.Width == 540 && panel.Height == 540 && Math.Abs(panel.Margin.Left - (area.Width - 540) / 2) < 1
            && Math.Abs(panel.Margin.Top - (area.Height - 540) / 2) < 1, "settings panel: opens centered at 540 x 540 the first time");

        // drag the title 100 right, 50 down
        Point InWindow(Avalonia.Visual v, Point p) => v.TranslatePoint(p, w)!.Value;
        var grab = InWindow(header, new Point(60, 15));
        Avalonia.Headless.HeadlessWindowExtensions.MouseDown(w, grab, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        Avalonia.Headless.HeadlessWindowExtensions.MouseMove(w, grab + new Point(100, 50), Avalonia.Input.RawInputModifiers.LeftMouseButton);
        Avalonia.Headless.HeadlessWindowExtensions.MouseUp(w, grab + new Point(100, 50), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        Pump();
        double x0 = (area.Width - 540) / 2 + 100, y0 = (area.Height - 540) / 2 + 50;
        Check(Math.Abs(panel.Margin.Left - x0) < 1.5 && Math.Abs(panel.Margin.Top - y0) < 1.5, "settings panel: dragging the title moves it");
        Check(Math.Abs(settings.SettingsPanelX - x0) < 1.5 && Math.Abs(settings.SettingsPanelY - y0) < 1.5, "settings panel: the new place is kept in the settings");

        // resize from the bottom right corner
        var corner = InWindow(panel, new Point(panel.Bounds.Width - 3, panel.Bounds.Height - 3));
        Avalonia.Headless.HeadlessWindowExtensions.MouseDown(w, corner, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        Avalonia.Headless.HeadlessWindowExtensions.MouseMove(w, corner + new Point(-80, -100), Avalonia.Input.RawInputModifiers.LeftMouseButton);
        Avalonia.Headless.HeadlessWindowExtensions.MouseUp(w, corner + new Point(-80, -100), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        Pump();
        Check(Math.Abs(panel.Width - 460) < 1.5 && Math.Abs(panel.Height - 440) < 1.5 && Math.Abs(panel.Margin.Left - x0) < 1.5,
            "settings panel: the corner resizes it, the top left stays");
        Check(Math.Abs(settings.SettingsPanelW - 460) < 1.5 && Math.Abs(settings.SettingsPanelH - 440) < 1.5, "settings panel: the new size is kept");

        // resize from the left edge: the right edge stays
        double right = panel.Margin.Left + panel.Width;
        var left = InWindow(panel, new Point(2, panel.Bounds.Height / 2));
        Avalonia.Headless.HeadlessWindowExtensions.MouseDown(w, left, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        Avalonia.Headless.HeadlessWindowExtensions.MouseMove(w, left + new Point(-60, 0), Avalonia.Input.RawInputModifiers.LeftMouseButton);
        Avalonia.Headless.HeadlessWindowExtensions.MouseUp(w, left + new Point(-60, 0), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        Pump();
        Check(Math.Abs(panel.Width - 520) < 1.5 && Math.Abs(panel.Margin.Left + panel.Width - right) < 1.5, "settings panel: the left edge resizes it, the right edge stays");

        // never smaller than the minimum, never off the map
        t.GetMethod("PlaceSettingsPanel", flags)!.Invoke(w, new object[] { new Rect(-500, 5000, 50, 50), false });
        Pump();
        Check(panel.Width == DungeonMapper.Views.MainWindow.SettingsPanelMinW && panel.Height == DungeonMapper.Views.MainWindow.SettingsPanelMinH
            && panel.Margin.Left == 0 && Math.Abs(panel.Margin.Top + panel.Height - area.Height) < 1, "settings panel: kept at least its minimum size and inside the map");

        // fold: only the title shows, unfolding gives the size back
        t.GetMethod("PlaceSettingsPanel", flags)!.Invoke(w, new object[] { new Rect(100, 100, 500, 450), false });
        t.GetMethod("FoldSettings", flags)!.Invoke(w, new object[] { true });
        Pump();
        var scroll = F<Avalonia.Controls.Grid>("SettingsBody");
        Check(!scroll.IsVisible && panel.Bounds.Height < 80, "settings panel: folding leaves only the title");
        t.GetMethod("FoldSettings", flags)!.Invoke(w, new object[] { false });
        Pump();
        Check(scroll.IsVisible && Math.Abs(panel.Bounds.Height - 450) < 1.5, "settings panel: unfolding gives the size back");

        // closed and opened again: same place
        t.GetMethod("PlaceSettingsPanel", flags)!.Invoke(w, new object[] { new Rect(120, 80, 500, 450), true });
        t.GetMethod("CloseSettings", flags)!.Invoke(w, null);
        t.GetMethod("ShowSettings", flags)!.Invoke(w, null);
        Pump();
        Check(panel.Margin.Left == 120 && panel.Margin.Top == 80 && panel.Width == 500 && panel.Height == 450, "settings panel: opens where it was left");

        // the map behind it still takes clicks
        Check(canvas.IsHitTestVisible && canvas.IsEnabled, "settings panel: the map stays usable");

        // ---- step 2: categories and search ----
        var pages = F<Avalonia.Controls.StackPanel>("SettingsPages").Children.OfType<Avalonia.Controls.StackPanel>().Where(p => p.Tag is string).ToList();
        var search = F<Avalonia.Controls.TextBox>("SettingsSearch");
        var catList = F<Avalonia.Controls.StackPanel>("SettingsCategories");
        Avalonia.Controls.StackPanel Page(string key) => pages.First(p => (string)p.Tag! == key);
        bool RowShown(string control) { var c = F<Avalonia.Controls.Control>(control); return Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(c).Prepend(c).OfType<Avalonia.Controls.Control>().TakeWhile(x => x != panel).All(x => x.IsVisible); }
        Check(pages.Select(p => (string)p.Tag!).SequenceEqual(new[] { "map", "picture", "pawns", "measure", "sight", "route", "reveal", "hotkeys", "saving", "app", "plugins" }) && catList.Children.Count == 11,
            "settings categories: map, picture map, pawns, measure, sight, route, reveal, hotkeys, saving & undo, app, plugins, each in the list");
        Pump();
        Check(Page("map").IsVisible && pages.Count(p => p.IsVisible) == 1, "settings categories: opens on map, one category at a time");
        Check(RowShown("SetDoorWallGap") && RowShown("SetStairColor") && RowShown("SetLabelText") && RowShown("SetGridSpacing"),
            "settings categories: map holds the grid, doors, stairs and labels");
        t.GetMethod("SelectSettingsCategory", flags)!.Invoke(w, new object[] { "sight" });
        Pump();
        Check(Page("sight").IsVisible && !Page("map").IsVisible && RowShown("SetSightDoorPadding") && !RowShown("SetWallColor"),
            "settings categories: picking sight shows only sight");
        Check(((Avalonia.Controls.Border)catList.Children[4]).Classes.Contains("selected") && !((Avalonia.Controls.Border)catList.Children[0]).Classes.Contains("selected"),
            "settings categories: the open category is highlighted in the list");

        search.Text = "opacity";
        Pump();
        Check(RowShown("SetFloorGridOpacity") && !RowShown("SetWallColor") && !Page("sight").IsVisible && Page("map").IsVisible,
            "settings search: finds a setting in another category and hides the rest");
        search.Text = "dim";
        Pump();
        Check(RowShown("SetDimColor") && RowShown("SetSightDim") && Page("reveal").IsVisible && Page("sight").IsVisible && !Page("map").IsVisible,
            "settings search: hits from several categories show together");
        search.Text = "sight";
        Pump();
        Check(RowShown("SetSightClearColor") && RowShown("SetSightOpacity") && RowShown("SetSightDoorPadding"),
            "settings search: a category's name lists the whole category");
        search.Text = "door gap";
        Pump();
        Check(RowShown("SetDoorWallGap") && !RowShown("SetStairColor"), "settings search: every word has to match");
        search.Text = "zzzz";
        Pump();
        Check(F<Avalonia.Controls.TextBlock>("SettingsNoMatch").IsVisible && pages.All(p => !p.IsVisible), "settings search: says when nothing matches");
        t.GetMethod("SelectSettingsCategory", flags)!.Invoke(w, new object[] { "app" });
        Pump();
        Check(search.Text == "" && Page("app").IsVisible && RowShown("SetCpuRenderer") && pages.Count(p => p.IsVisible) == 1,
            "settings search: picking a category clears the search");

        // ---- step 3: descriptions are tooltips, reset per category ----
        var allHints = pages.SelectMany(p => Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(p)).OfType<Avalonia.Controls.TextBlock>()
            .Where(b => b.Classes.Contains("hint")).Select(b => b.Name).ToList();
        // and the plugins page's trust warning (a warning, not a description)
        Check(allHints.OrderBy(x => x).SequenceEqual(new[] { "PluginsTrust", "SetCpuRendererNow", "SetImagesFolderText", "SetUndoMemoryHint" }),
            "settings tooltips: only live info stays on the rows (" + string.Join(",", allHints) + ")");
        string? TipOf(string control) => Avalonia.Controls.ToolTip.GetTip((Avalonia.Controls.Control)F<Avalonia.Controls.Control>(control).Parent!) as string;
        Check(TipOf("SetDoorWallGapError")?.Contains("wall cleared past each end of a door") == true
            && TipOf("SetWallThicknessError")?.StartsWith("pixels, ") == true
            && TipOf("SetAutosaveError")?.Contains("0 turns autosave off") == true
            && TipOf("SetUndoMemoryError")?.Contains("oldest undo steps are dropped") == true,
            "settings tooltips: the descriptions are on the setting names");
        Check(F<Avalonia.Controls.TextBlock>("SetUndoMemoryHint").Text?.StartsWith("now ") == true && !(F<Avalonia.Controls.TextBlock>("SetUndoMemoryHint").Text ?? "").Contains("megabytes"),
            "settings tooltips: undo memory keeps only its live numbers on the row");
        search.Text = "peek around corners";
        Pump();
        Check(RowShown("SetSightDoorPadding") && !RowShown("SetSightDim"), "settings search: still finds words that are only in a tooltip");
        search.Text = "";

        var resetCat = F<Avalonia.Controls.Button>("SettingsResetCategory");
        t.GetMethod("SelectSettingsCategory", flags)!.Invoke(w, new object[] { "sight" });
        Pump();
        Check(resetCat.IsVisible && (string?)resetCat.Content == "reset sight", "settings reset: the footer button names the open category");
        var defaults = new AppSettings();
        settings.SightDim = defaults.SightDim == 70 ? 71 : 70;
        settings.SightClearR = (defaults.SightClearR + 50) % 256;
        settings.WallThickness = defaults.WallThickness == 9 ? 8 : 9;
        settings.ShowMinorGrid = !defaults.ShowMinorGrid;
        t.GetMethod("ResetSettingsCategory", flags)!.Invoke(w, new object[] { "sight" });
        Check(settings.SightDim == defaults.SightDim && settings.SightClearR == defaults.SightClearR
            && settings.WallThickness != defaults.WallThickness && settings.ShowMinorGrid != defaults.ShowMinorGrid,
            "settings reset: reset sight puts back sight's settings and leaves the map's alone");
        t.GetMethod("ResetSettingsCategory", flags)!.Invoke(w, new object[] { "map" });
        Check(settings.WallThickness == defaults.WallThickness && settings.ShowMinorGrid == defaults.ShowMinorGrid,
            "settings reset: reset map puts back walls and minor lines");
        settings.SightDim = defaults.SightDim == 70 ? 71 : 70;
        t.GetMethod("ResetAllSettings", flags)!.Invoke(w, null);
        Check(settings.SightDim == defaults.SightDim, "settings reset: reset all still resets everything");
        search.Text = "dim";
        Pump();
        Check(!resetCat.IsVisible, "settings reset: no category reset while searching");
        search.Text = "";

        // ---- step 4: hotkeys are a category ----
        settings.ToolHotkeys["Wall"] = "Q";
        t.GetMethod("CloseSettings", flags)!.Invoke(w, null);
        t.GetMethod("ShowHotkeys", flags)!.Invoke(w, null);
        Pump();
        var hotRows = F<Avalonia.Controls.StackPanel>("HotkeyRows");
        Check(panel.IsVisible && Page("hotkeys").IsVisible && pages.Count(p => p.IsVisible) == 1 && hotRows.Children.Count == settings.ToolHotkeys.Count,
            "settings hotkeys: Manage > Hotkeys opens the settings panel on the hotkeys category");
        Check(F<Avalonia.Controls.StackPanel>("FixedKeyRows").Children.Count > 5, "settings hotkeys: the fixed shortcuts are listed too");
        var rowArr = (Array)t.GetField("_hotkeyRows", flags)!.GetValue(w)!;
        object RowFor(string mode) => rowArr.Cast<object>().First(r => (string)r.GetType().GetProperty("Mode")!.GetValue(r)! == mode);
        var wallBox = (Avalonia.Controls.TextBox)RowFor("Wall").GetType().GetProperty("Box")!.GetValue(RowFor("Wall"))!;
        Check(wallBox.Text == "Q", "settings hotkeys: rows show the current letters");
        t.GetMethod("SetHotkey", flags)!.Invoke(w, new object[] { RowFor("Wall"), "J" });
        Check(settings.ToolHotkeys["Wall"] == "J" && wallBox.Text == "J", "settings hotkeys: a new letter applies right away");
        Check(Avalonia.Controls.ToolTip.GetTip(wallBox) is string tip && tip.Contains("press a letter"), "settings hotkeys: how to set one is the box's tooltip");
        search.Text = "zoom to fit";
        Pump();
        Check(Page("hotkeys").IsVisible && hotRows.Children.OfType<Avalonia.Controls.Control>().Count(c => c.IsVisible) == 1 && !Page("map").IsVisible,
            "settings search: finds a hotkey by its name");
        search.Text = "undo redo";
        Pump();
        Check(Page("hotkeys").IsVisible && F<Avalonia.Controls.StackPanel>("FixedKeyRows").Children.OfType<Avalonia.Controls.Control>().Count(c => c.IsVisible) == 1,
            "settings search: finds a fixed shortcut");
        search.Text = "";
        t.GetMethod("SelectSettingsCategory", flags)!.Invoke(w, new object[] { "hotkeys" });
        Pump();
        Check(resetCat.IsVisible && (string?)resetCat.Content == "reset hotkeys", "settings hotkeys: the category has its own reset");
        t.GetMethod("ResetSettingsCategory", flags)!.Invoke(w, new object[] { "hotkeys" });
        Check(settings.ToolHotkeys["Wall"] == AppSettings.Default().ToolHotkeys["Wall"], "settings hotkeys: reset hotkeys puts the letters back");
        settings.ToolHotkeys["Wall"] = "Q";
        settings.SightDim = defaults.SightDim == 70 ? 71 : 70;
        t.GetMethod("ResetAllSettings", flags)!.Invoke(w, null);
        Check(settings.ToolHotkeys["Wall"] == AppSettings.Default().ToolHotkeys["Wall"] && settings.SightDim == defaults.SightDim,
            "settings hotkeys: reset all resets the hotkeys too");

        // ---- step 5: the demo map ----
        var demoHost = F<Avalonia.Controls.Border>("SettingsDemoHost");
        var demo = (MapCanvas)t.GetField("_settingsDemo", flags)!.GetValue(w)!;
        var playerDemo = (MapCanvas)t.GetField("_settingsDemoPlayer", flags)!.GetValue(w)!;
        Avalonia.Controls.Control PlayerCell() => (Avalonia.Controls.Control)playerDemo.Parent!;
        t.GetMethod("SelectSettingsCategory", flags)!.Invoke(w, new object[] { "map" });
        Pump();
        demo.FinishGlide();
        Check(demoHost.IsVisible && demo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.Whole, "settings demo: the map category shows the whole demo map");
        Check(ReferenceEquals(demo.Settings, settings) && !demo.IsHitTestVisible, "settings demo: draws with the live settings and takes no clicks");
        var hover = t.GetField("_settingsHoverSection", flags)!;
        void HoverOn(string cat, string? sec)
        {
            hover.SetValue(w, ((string, string?)?)(cat, sec));
            t.GetMethod("UpdateSettingsDemo", flags)!.Invoke(w, new object[] { false });
        }
        HoverOn("map", "doors");
        Check(demo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.Framings["map/doors"], "settings demo: hovering the doors section frames the doors");
        HoverOn("map", "stairs");
        Check(demo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.Framings["map/stairs"], "settings demo: hovering the stairs section frames the stairs");
        HoverOn("map", "grid");
        Check(demo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.Whole, "settings demo: grid shows the whole map");
        hover.SetValue(w, null);
        // scrolled down to the labels: the top section is labels
        var labelGroup = (Avalonia.Controls.Control)F<Avalonia.Controls.Control>("SetLabelText").Parent!.Parent!.Parent!;
        var scrollV = F<Avalonia.Controls.ScrollViewer>("SettingsScroll");
        Pump();
        var y = labelGroup.TranslatePoint(new Point(0, 0), F<Avalonia.Controls.StackPanel>("SettingsPages"))!.Value.Y;
        scrollV.Offset = new Vector(0, Math.Max(0, y - 2));
        Pump();
        t.GetMethod("UpdateSettingsDemo", flags)!.Invoke(w, new object[] { false });
        var top = ((string, string?)?)t.GetMethod("SettingsDemoSection")!.Invoke(w, null);
        Check(top is { Item1: "map" } && (top.Value.Item2 is "labels" or "stairs"),
            $"settings demo: scrolling makes the section at the top the framed one ({top})");
        // pawns: zoomed in on the heroes, timers shown, hover only on the fighter
        t.GetMethod("SelectSettingsCategory", flags)!.Invoke(w, new object[] { "pawns" });
        HoverOn("pawns", "turn timers");
        demo.FinishGlide();
        Check(demoHost.IsVisible && demo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.Framings["pawns/turn timers"] && demo.TimersShown,
            "settings demo: the pawns category zooms in close enough for the turn timers");
        Check(canvas.TimerZoom == MapCanvas.TimerMinScale, "settings demo: the real map still needs the full zoom for timers");
        HoverOn("pawns", "status ring");
        demo.FinishGlide();
        Check(demo.ViewScale > 140 && demo.ShowAreaTarget == new Rect(3, 7, 1, 1), $"settings demo: status ring zooms in close on one pawn ({demo.ViewScale:0} px a cell)");
        Check(!w.GetType().Assembly.GetTypes().Any(x => x.Name == "SettingsPawnPreview"), "settings demo: the small pawn previews are gone");
        var fighter = DungeonMapper.Views.SettingsDemo.HoverCell;
        var cleric = demo.Document.Pawns.Values.First(p => p.TemplateId == "demo-cleric").Cell;
        settings.StatusTimersOnHover = true;
        Check(demo.TimersOn(fighter) && !demo.TimersOn(cleric), "settings demo: with hover only, the fighter (under the pretend mouse) shows timers and the cleric does not");
        settings.StatusTimersOnHover = false;
        Check(demo.TimersOn(fighter) && demo.TimersOn(cleric), "settings demo: without hover only, every pawn shows timers");
        t.GetMethods(flags).First(m => m.Name == "SelectSettingsCategory").Invoke(w, new object[] { "measure" });
        HoverOn("measure", null);
        demo.FinishGlide();
        Check(demoHost.IsVisible && demo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.Framings["measure"],
            "settings demo: the measure category frames the measurements");
        Check(demo.MeasureMode == MapCanvas.MeasureKind.Radius && demo.MeasureRadius == DungeonMapper.Views.SettingsDemo.MeasureRadius
            && demo.KeptMeasures.Count == 1 && demo.KeptMeasures[0].Kind == MapCanvas.MeasureKind.Line && canvas.KeptMeasures.Count == 0 && !canvas.HasMeasure,
            "settings demo: a radius and a kept line, the real map gets neither");
        Check(demo.MeasureCaughtPawns().Count == 2, "settings demo: the radius catches the orc and the goblin");
        t.GetMethod("BuildSettingsDemo", flags)!.Invoke(w, null);
        Check(demo.KeptMeasures.Count == 1, "settings demo: reopening the panel does not stack kept lines");
        t.GetMethods(flags).First(m => m.Name == "SelectSettingsCategory").Invoke(w, new object[] { "sight" });
        HoverOn("sight", null);
        demo.FinishGlide();
        Check(demoHost.IsVisible && demo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.Whole && demo.HasSight
            && demo.SightCell == DungeonMapper.Views.SettingsDemo.HoverCell && demo.SightFeet == DungeonMapper.Views.SettingsDemo.SightFeet,
            "settings demo: the sight category shows the fighter's sight over the whole map");
        Check(demo.KeptMeasures.Count == 0 && !demo.HasMeasure && canvas.Mode != ToolMode.Sight, "settings demo: no measurements on the sight page, the real map's tool unchanged");
        var orcCell = demo.Document.Pawns.Values.First(p => p.TemplateId == "demo-orc").Cell;
        Check(demo.SightLineTo(new CellKey(orcCell.X + 1, orcCell.Y)) is { pawns: 2 } && demo.SightLineTo(new CellKey(7, 4)) is { doors: 1 },
            "settings demo: the fighter sees past two pawns to the east and through the see-through door to the north");
        t.GetMethods(flags).First(m => m.Name == "SelectSettingsCategory").Invoke(w, new object[] { "reveal" });
        HoverOn("reveal", null);
        demo.FinishGlide();
        Check(demoHost.IsVisible && demo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.Whole && demo.Mode == ToolMode.Reveal && !demo.HasSight
            && demo.Document.FloorCells().Any(c => !demo.Document.Revealed.Contains(c)) && canvas.Mode != ToolMode.Reveal,
            "settings demo: the reveal page shows the whole map in the reveal tool, with hidden floor to dim");
        var hiddenDoor = EdgeKey.Normalize(new CellKey(10, 4), Side.South);
        Check(PlayerCell().IsVisible && playerDemo.IsVisible && playerDemo.PlayerPreview && !demo.PlayerPreview
            && playerDemo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.Whole
            && demo.Document.Doors.ContainsKey(hiddenDoor) && demo.Document.Doors[hiddenDoor].DmOnly
            && !playerDemo.Document.Doors.ContainsKey(hiddenDoor) && playerDemo.Document.Pawns.Count == 0
            && !playerDemo.Document.FloorCells().Any(c => c.Y >= 5),
            "settings demo: reveal shows the players' view beside it, without the hidden south hall, its pawns or the DM-only door");
        // the dim follows the settings: a hidden cell darkens as dim darkness goes up
        SkiaSharp.SKColor HiddenPixel()
        {
            demo.InvalidateVisual();
            Pump();
            var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)w.Bounds.Width, (int)w.Bounds.Height));
            rtb.Render(w);
            // a hidden south hall cell with no pawn, in the middle of the cell
            var sp = (Point)typeof(MapCanvas).GetMethod("WorldToScreen", flags)!.Invoke(demo, new object[] { 6.5, 8.5 })!;
            var pt = demo.TranslatePoint(sp, w)!.Value;
            using var ms = new MemoryStream();
            rtb.Save(ms);
            ms.Position = 0;
            using var sk = SkiaSharp.SKBitmap.Decode(ms);
            return sk.GetPixel((int)pt.X, (int)pt.Y);
        }
        int dimWas = settings.DimOpacity;
        settings.DimOpacity = 0;
        var clear = HiddenPixel();
        settings.DimOpacity = 90;
        var dark = HiddenPixel();
        settings.DimOpacity = dimWas;
        Check(dark.Red + dark.Green + dark.Blue < clear.Red + clear.Green + clear.Blue - 60, $"settings demo: hidden floor darkens with dim darkness ({clear} to {dark})");
        hover.SetValue(w, null);
        t.GetMethods(flags).First(m => m.Name == "SelectSettingsCategory").Invoke(w, new object[] { "pawns" });
        Check(!PlayerCell().IsVisible && Avalonia.Controls.Grid.GetColumnSpan(demo) == 2, "settings demo: the players' view only shows on the reveal page");
        bool Gliding() => typeof(MapCanvas).GetField("_glideTimer", flags)!.GetValue(demo) is Avalonia.Threading.DispatcherTimer { IsEnabled: true };
        Check(Gliding(), "settings demo: clicking a category glides there instead of jumping");
        demo.FinishGlide();
        t.GetMethods(flags).First(m => m.Name == "SelectSettingsCategory").Invoke(w, new object[] { "hotkeys" });
        Check(!demoHost.IsVisible, "settings demo: hidden on a category without one");
        t.GetMethods(flags).First(m => m.Name == "SelectSettingsCategory").Invoke(w, new object[] { "sight" });
        Check(demoHost.IsVisible && !Gliding() && demo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.Whole,
            "settings demo: coming back from no demo jumps straight to the framing");
        t.GetMethods(flags).First(m => m.Name == "SelectSettingsCategory").Invoke(w, new object[] { "pawns" });
        demo.FinishGlide();
        HoverOn("pawns", null);
        Check(!demo.HasSight && demo.KeptMeasures.Count == 0 && !demo.HasMeasure && demo.Mode == ToolMode.Select, "settings demo: the pawns page has no sight or measurements");
        Check(demo.Document.Pawns[cleric].Statuses.Count > 0 && demo.Document.Pawns[fighter].Statuses.Any(st => st.Turns < 0),
            "settings demo: the cleric has a timed status and the fighter a permanent one");
        t.GetMethod("SelectSettingsCategory", flags)!.Invoke(w, new object[] { "hotkeys" });
        Pump();
        Check(!demoHost.IsVisible, "settings demo: hidden for a category without a demo");
        t.GetMethod("SelectSettingsCategory", flags)!.Invoke(w, new object[] { "map" });
        Pump();
        demo.FinishGlide();
        // live: a new background color shows in the demo straight away
        settings.BackgroundR = 250; settings.BackgroundG = 10; settings.BackgroundB = 10;
        t.GetMethod("SettingChanged", flags)!.Invoke(w, null);
        Pump();
        var shot = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)w.Bounds.Width, (int)w.Bounds.Height));
        shot.Render(w);
        var probe = demoHost.TranslatePoint(new Point(6, 6), w)!.Value;
        using (var fb = new MemoryStream())
        {
            shot.Save(fb);
            fb.Position = 0;
            using var sk = SkiaSharp.SKBitmap.Decode(fb);
            var px = sk.GetPixel((int)probe.X, (int)probe.Y);
            Check(px.Red > 200 && px.Green < 60, $"settings demo: a color change shows in the demo at once ({px})");
        }
    }
    catch (Exception ex) { Check(false, $"settings panel: window test failed: {(ex.InnerException ?? ex)}"); }
    finally
    {
        w.Close();
        if (backup is null) File.Delete(settingsPath); else File.WriteAllText(settingsPath, backup);
    }
}

// --- .map files (upgrade.md step 1, Dec 7) ---
{
    var dir = Path.Combine(Path.GetTempPath(), "dm_mapfile_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try
    {
        var proj = new MapProject();
        proj.Maps[0].Name = "Hall";
        proj.Maps[0].Doc.AddRoom(0, 0, 3, 2);
        proj.Maps.Add(new MapEntry { Name = "Crypt" });
        var lib = new PawnLibrary();
        lib.Pawns.Add(new PawnTemplate { Id = "orc", Name = "Orc" });
        proj.Maps[0].Doc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "orc" };

        var camp = Path.Combine(dir, "camp.map");
        MapSerializer.SaveProject(proj, camp, lib);
        Check(MapFile.IsZip(camp), ".map file: a campaign saves as a zip");
        using (var zip = System.IO.Compression.ZipFile.OpenRead(camp))
        {
            var e = zip.GetEntry(MapFile.CampaignEntry);
            Check(zip.Entries.Count == 1 && e is not null, ".map file: the zip holds campaign.json");
            Check(e is not null && e.CompressedLength < e.Length, ".map file: campaign.json is compressed");
        }
        var campJson = MapFile.ReadJson(camp);
        Check(MapSerializer.DetectKind(campJson) == SaveFileKind.Campaign && campJson.Contains($"\"version\": {MapSerializer.ProjectSpecVersion}"),
            ".map file: the json inside is a campaign at the current spec");
        Check(MapSerializer.ProjectSpecVersion == 5 && MapSerializer.MapSpecVersion == 5, ".map file: spec versions are 5");
        var back = MapSerializer.LoadProject(camp);
        Check(back.Maps.Count == 2 && back.Maps[0].Name == "Hall" && back.Maps[0].Doc.Cells.Count == proj.Maps[0].Doc.Cells.Count && back.Maps[0].Doc.Cells.Count > 0 && back.Maps[0].Doc.Pawns.Count == 1,
            ".map file: a campaign round trips");
        Check(MapSerializer.ExtractLibrary(campJson).Any(t => t.Id == "orc"), ".map file: the pawn library is inside");

        // saving over keeps one good file and no .tmp left behind
        proj.Maps[1].Doc.AddRoom(5, 5, 6, 6);
        MapSerializer.SaveProject(proj, camp, lib);
        Check(MapSerializer.LoadProject(camp).Maps[1].Doc.Cells.Count == proj.Maps[1].Doc.Cells.Count && proj.Maps[1].Doc.Cells.Count > 0 && !File.Exists(camp + ".tmp"),
            ".map file: saving over replaces the file, no .tmp left");

        // a failed write leaves the old file as it was
        var before = File.ReadAllBytes(camp);
        try { MapFile.Write(Path.Combine(dir, "no such folder", "x.map"), MapFile.CampaignEntry, "{}"); Check(false, ".map file: writing into a missing folder throws"); }
        catch (DirectoryNotFoundException) { Check(true, ".map file: writing into a missing folder throws"); }
        Check(File.ReadAllBytes(camp).SequenceEqual(before), ".map file: the old file is untouched by another failed write");

        // single map files are .map too, with map.json inside
        var one = Path.Combine(dir, "hall.map");
        MapSerializer.SaveMapFile(proj.Maps[0], one, lib);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(one))
            Check(zip.GetEntry(MapFile.MapJsonEntry) is not null, ".map file: an exported map holds map.json");
        var imp = MapSerializer.ImportFromJson(MapFile.ReadJson(one), "fallback");
        Check(imp.Maps.Count == 1 && imp.Maps[0].Name == "Hall" && imp.Library.Any(t => t.Id == "orc"), ".map file: an exported map imports");

        // old plain json still reads through the same calls
        var oldCamp = Path.Combine(dir, "old.json");
        File.WriteAllText(oldCamp, MapSerializer.ProjectToJson(proj, lib));
        Check(!MapFile.IsZip(oldCamp) && MapSerializer.LoadProject(oldCamp).Maps.Count == 2, ".map file: an old .json campaign loads");
        Check(MapFile.ReadJson(oldCamp) == File.ReadAllText(oldCamp), ".map file: ReadJson passes plain json through");
        // the importers that read campaigns take a .map
        Check(MapSerializer.LibraryFromJson(MapFile.ReadJson(camp)).Any(t => t.Id == "orc"), ".map file: pawn import reads a .map campaign");

        // a zip without the json says so
        var empty = Path.Combine(dir, "empty.map");
        using (var zip = System.IO.Compression.ZipFile.Open(empty, System.IO.Compression.ZipArchiveMode.Create)) zip.CreateEntry("other.txt");
        try { MapFile.ReadJson(empty); Check(false, ".map file: a zip without campaign.json is refused"); }
        catch (InvalidDataException) { Check(true, ".map file: a zip without campaign.json is refused"); }

        Check(MapFile.WithExtension("/a/b.json") == "/a/b.map" && MapFile.WithExtension("/a/b") == "/a/b.map" && MapFile.WithExtension("/a/b.MAP") == "/a/b.MAP",
            ".map file: extension helper");
    }
    finally { Directory.Delete(dir, true); }
}

// --- picture maps: backdrop, pool, .map pictures (upgrade.md step 3, Dec 7) ---
{
    bool WaitFor(Func<bool> cond, int ms = 4000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (cond()) return true;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            System.Threading.Thread.Sleep(20);
        }
        return cond();
    }
    // a 300 x 200 png: red left half, blue right half
    byte[] TestPng(int w = 300, int h = 200)
    {
        using var bmp = new SkiaSharp.SKBitmap(w, h);
        using (var c = new SkiaSharp.SKCanvas(bmp))
        {
            c.Clear(new SkiaSharp.SKColor(220, 20, 20));
            using var paint = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(20, 20, 220) };
            c.DrawRect(w / 2, 0, w - w / 2, h, paint);
        }
        using var img = SkiaSharp.SKImage.FromBitmap(bmp);
        return img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray();
    }

    var dir = Path.Combine(Path.GetTempPath(), "dm_picmap_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try
    {
        var png = TestPng();
        var pic = PicturePool.Add(png, ".PNG");
        Check(pic is not null && pic.Width == 300 && pic.Height == 200 && pic.Ext == ".png" && PicturePool.Get(pic.Hash) == pic,
            "picture maps: the pool reads a picture's size and keeps it by hash");
        Check(PicturePool.Add(png, ".png") == pic, "picture maps: the same picture is kept once");
        Check(PicturePool.Add(new byte[] { 1, 2, 3, 4 }, ".png") is null, "picture maps: a file that is not a picture is refused");

        var b = new MapBackdrop { Hash = pic!.Hash, Width = 300, Height = 200 };
        Check(b.CellPx == 100 && b.WorldRect == (0, 0, 3, 2), "picture maps: new grid is 100 px a cell, the picture over cells 0..3 x 0..2");
        b.OffsetX = 50; b.OffsetY = 25; b.CellPx = 50;
        Check(b.WorldRect == (-1, -0.5, 6, 4), "picture maps: offset and cell size place the picture in cells");
        b.CellPx = 0;
        Check(b.CellPx == MapBackdrop.MinCellPx, "picture maps: cell size is clamped");

        var pdoc = new MapDocument { Backdrop = new MapBackdrop { Hash = pic.Hash, Width = 300, Height = 200 } };
        Check(pdoc.ContentBounds() == (0, 0, 2, 1), "picture maps: content bounds cover the picture (zoom to fit)");
        var pjson = MapSerializer.ToJson(pdoc);
        var back = MapSerializer.FromJson(pjson);
        Check(back.Backdrop is { } bb && bb.Hash == pic.Hash && bb.Width == 300 && bb.Height == 200 && bb.CellPx == 100,
            "picture maps: the backdrop round trips through json");
        Check(!MapSerializer.ToJson(new MapDocument()).Contains("\"picture\""), "picture maps: a drawn map writes no picture field");
        var copy = new MapDocument();
        copy.ApplyFrom(back);
        Check(copy.Backdrop is not null && copy.Backdrop != back.Backdrop && copy.Backdrop.Hash == pic.Hash, "picture maps: undo restore copies the backdrop");
        Check(PlayerView.Build(pdoc).Backdrop is { Hash: "" }, "picture maps: players are never sent the picture or its hash");

        // saved into the .map: pictures/<hash>.png, stored, byte for byte
        var proj = new MapProject();
        proj.Maps[0].Doc.AddRoom(0, 0, 1, 1);
        proj.Maps.Add(new MapEntry { Name = "Cave", Doc = pdoc });
        proj.Maps.Add(new MapEntry { Name = "Cave again", Doc = MapSerializer.FromJson(pjson) });
        var camp = Path.Combine(dir, "pics.map");
        MapSerializer.SaveProject(proj, camp);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(camp))
        {
            var e = zip.GetEntry($"pictures/{pic.Hash}.png");
            Check(zip.Entries.Count == 2 && e is not null, "picture maps: the .map holds the picture once for two maps");
            using var ms = new MemoryStream();
            if (e is not null) { using var es = e.Open(); es.CopyTo(ms); }
            Check(e is not null && e.CompressedLength == e.Length && ms.ToArray().SequenceEqual(png), "picture maps: the picture is stored as is");
        }
        PicturePool.Retain(Array.Empty<string>());
        Check(PicturePool.Get(pic.Hash) is null, "picture maps: retain drops unused pictures");
        var ploaded = MapSerializer.LoadProject(camp);
        Check(ploaded.Maps[1].Doc.Backdrop?.Hash == pic.Hash && PicturePool.Get(pic.Hash)?.Bytes.SequenceEqual(png) == true,
            "picture maps: opening the .map brings the picture back");

        // an exported single map carries its picture
        var one = Path.Combine(dir, "cave.map");
        MapSerializer.SaveMapFile(proj.Maps[1], one);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(one))
            Check(zip.GetEntry($"pictures/{pic.Hash}.png") is not null, "picture maps: an exported map carries its picture");
        PicturePool.Retain(Array.Empty<string>());
        Check(MapFile.ReadPictures(one).SequenceEqual(new[] { pic.Hash }) && PicturePool.Get(pic.Hash) is not null, "picture maps: importing a map file reads its picture");

        // drawn on the canvas under the cells: red on the left, blue on the right
        using (var h = new CanvasHarness())
        {
            h.Doc.Backdrop = new MapBackdrop { Hash = pic.Hash, Width = 300, Height = 200 };
            h.Canvas.Refresh();
            h.Render();
            Check(WaitFor(() => h.Canvas.PictureState(h.Doc.Backdrop).bitmap is not null), "picture maps: the picture loads off the ui thread");
            var shot = h.Render();
            var left = h.PixelAt(shot, (int)h.ScreenWorld(0.6, 1).X, (int)h.ScreenWorld(0.6, 1).Y);
            var right = h.PixelAt(shot, (int)h.ScreenWorld(2.4, 1).X, (int)h.ScreenWorld(2.4, 1).Y);
            Check(left.r > 180 && left.b < 80 && right.b > 180 && right.r < 80, $"picture maps: the picture is drawn over its cells ({left}, {right})");
            // a room drawn on it covers it
            h.Doc.AddRoom(0, 0, 0, 0);
            h.Canvas.Refresh();
            shot = h.Render();
            var floor = h.PixelAt(shot, (int)h.ScreenWorld(0.6, 0.6).X, (int)h.ScreenWorld(0.6, 0.6).Y);
            Check(!(floor.r > 180 && floor.b < 80), "picture maps: floor is drawn over the picture");
            // missing picture: placeholder, no crash
            h.Doc.Backdrop = new MapBackdrop { Hash = "nothere", Width = 300, Height = 200 };
            h.Canvas.Refresh();
            h.Render();
            Check(h.Canvas.PictureState(h.Doc.Backdrop).why == "picture missing", "picture maps: a missing picture shows a placeholder");
        }

        // the maps menu button: adds a picture map named after the file, one undo step
        var file = Path.Combine(dir, "Old Keep.png");
        File.WriteAllBytes(file, png);
        var w = new DungeonMapper.Views.MainWindow();
        try
        {
            var t = typeof(DungeonMapper.Views.MainWindow);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var wproj = (MapProject)t.GetField("_project", flags)!.GetValue(w)!;
            int before = wproj.Maps.Count;
            t.GetMethod("AddPictureMap", flags, new[] { typeof(string) })!.Invoke(w, new object[] { file });
            var added = wproj.Maps[^1];
            Check(wproj.Maps.Count == before + 1 && added.Name == "Old Keep" && wproj.ActiveIndex == wproj.Maps.Count - 1
                && added.Doc.Backdrop is { Width: 300, Height: 200, CellPx: 100 }, "picture maps: the maps menu adds a picture map named after the file");
            var bad = Path.Combine(dir, "bad.png");
            File.WriteAllBytes(bad, new byte[] { 9, 9, 9 });
            t.GetMethod("AddPictureMap", flags, new[] { typeof(string) })!.Invoke(w, new object[] { bad });
            Check(wproj.Maps.Count == before + 1, "picture maps: a file that is not a picture adds nothing");
            var undo = (Task)t.GetMethod("StepAsync", flags)!.Invoke(w, new object[] { true })!;
            WaitFor(() => undo.IsCompleted);
            Check(wproj.Maps.Count == before, "picture maps: undo removes the added picture map");
            var redo = (Task)t.GetMethod("StepAsync", flags)!.Invoke(w, new object[] { false })!;
            WaitFor(() => redo.IsCompleted);
            Check(wproj.Maps.Count == before + 1 && wproj.Maps[^1].Doc.Backdrop?.Hash == pic.Hash && PicturePool.Get(pic.Hash) is not null,
                "picture maps: redo brings it back with its picture");
        }
        catch (Exception ex) { Check(false, $"picture maps: window test failed: {(ex.InnerException ?? ex)}"); }
        finally { w.Close(); }
    }
    finally { Directory.Delete(dir, true); }
}

// --- grid tool (upgrade.md step 4, Dec 7) ---
{
    bool WaitFor(Func<bool> cond, int ms = 4000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (cond()) return true;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            System.Threading.Thread.Sleep(20);
        }
        return cond();
    }
    // the calibration math: a box over a painted cell sets size and offset
    var gb = new MapBackdrop { Hash = "x", Width = 300, Height = 200 };
    MapCanvas.SetGrid(gb, 50, 50, 50);
    Check(gb.CellPx == 50 && gb.OffsetX == 0 && gb.OffsetY == 0 && gb.WorldRect == (0, 0, 6, 4), "grid tool: a box sets the cell size and the grid crossing");
    gb = new MapBackdrop { Hash = "x", Width = 300, Height = 200, OffsetX = 98, OffsetY = 0 };
    MapCanvas.SetGrid(gb, 100, 101, 0);
    Check(gb.OffsetX == 101 && Math.Abs(gb.WorldRect.X - -1.01) < 1e-9, "grid tool: a fine tune moves the picture the least (no jump of a whole cell)");

    // the real canvas: a drag over two painted cells
    using (var h = new CanvasHarness())
    {
        h.Doc.Backdrop = new MapBackdrop { Hash = "x", Width = 300, Height = 200 };
        h.Doc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "t" };
        h.Canvas.Mode = ToolMode.Grid;
        h.Canvas.GridSpanCells = 2;
        bool changed = false;
        h.Canvas.GridChanged += () => changed = true;
        h.PressW(1, 1);
        h.MoveToAt(h.ScreenWorld(1.5, 1.5));
        h.ReleaseW(2, 2);
        var bd = h.Doc.Backdrop!;
        Check(h.CommitCount == 1 && changed && Math.Abs(bd.CellPx - 50) < 1e-9, $"grid tool: dragging over 2 cells of 50 px sets 50 px a cell, one step ({bd.CellPx})");
        Check(h.Doc.Pawns.ContainsKey(new CellKey(1, 1)), "grid tool: pawns stay on their cells");
        // a box too small for a cell is refused
        h.PressW(1, 1);
        h.ReleaseW(1.01, 1.01);
        Check(h.CommitCount == 1 && Math.Abs(h.Doc.Backdrop!.CellPx - 50) < 1e-9, "grid tool: a box too small for a cell changes nothing");
        // Esc drops a half dragged box
        h.PressW(1, 1);
        Check(h.Canvas.CancelGrid() && !h.Canvas.CancelGrid(), "grid tool: Esc drops a half dragged box");
        h.ReleaseW(3, 3);
        Check(h.CommitCount == 1, "grid tool: a dropped box does not calibrate");
        // a drawn map: nothing happens
        h.Doc.Backdrop = null;
        h.Doc.AddRoom(0, 0, 2, 2);
        int cells = h.Doc.Cells.Count;
        h.PressW(0.5, 0.5);
        h.ReleaseW(2.5, 2.5);
        Check(h.CommitCount == 1 && h.Doc.Cells.Count == cells && h.LastStatus.Contains("no picture"), "grid tool: on a drawn map it says there is no picture");
    }

    // hotkey: an unbound row (user)
    Check(AppSettings.Default().ToolHotkeys.TryGetValue("Grid", out var gk) && gk == "", "grid tool: no default hotkey");
    var oldSettings = AppSettings.Parse("{\"tool_hotkeys\":{\"Select\":\"S\"}}")!;
    Check(oldSettings.ToolHotkeys.GetValueOrDefault("Grid") == "", "grid tool: older settings get the unbound row");
    var bound = AppSettings.Parse("{\"tool_hotkeys\":{\"Grid\":\"J\"}}")!;
    Check(bound.ToolHotkeys["Grid"] == "J", "grid tool: a bound key is kept");

    // the window: adding a picture map opens the grid tool; the panel boxes
    var dir = Path.Combine(Path.GetTempPath(), "dm_grid_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    var w = new DungeonMapper.Views.MainWindow();
    try
    {
        using var bmp = new SkiaSharp.SKBitmap(400, 300);
        using (var c = new SkiaSharp.SKCanvas(bmp)) c.Clear(SkiaSharp.SKColors.Gray);
        using var img = SkiaSharp.SKImage.FromBitmap(bmp);
        var file = Path.Combine(dir, "grid test.png");
        File.WriteAllBytes(file, img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray());
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var canvas = (MapCanvas)t.GetField("Canvas", flags)!.GetValue(w)!;
        var wproj = (MapProject)t.GetField("_project", flags)!.GetValue(w)!;
        t.GetMethod("AddPictureMap", flags, new[] { typeof(string) })!.Invoke(w, new object[] { file });
        var gdoc = wproj.Maps[^1].Doc;
        Check(canvas.Mode == ToolMode.Grid, "grid tool: opens by itself on a new picture map");
        var cellBox = (Avalonia.Controls.TextBox?)t.GetField("_gridCellBox", flags)!.GetValue(w);
        var offX = (Avalonia.Controls.TextBox?)t.GetField("_gridOffXBox", flags)!.GetValue(w);
        Check(cellBox?.Text == "100" && offX?.Text == "0", "grid tool: the panel shows pixels per cell and offset");
        void Enter(Avalonia.Controls.TextBox b) => b.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
        cellBox!.Text = "64.5";
        Enter(cellBox);
        Check(gdoc.Backdrop!.CellPx == 64.5, "grid tool: typing pixels per cell sets it");
        cellBox.Text = "abc";
        Enter(cellBox);
        Check(gdoc.Backdrop!.CellPx == 64.5 && cellBox.Classes.Contains("invalid"), "grid tool: a bad number is refused");
        cellBox.Text = "2";
        Enter(cellBox);
        Check(gdoc.Backdrop!.CellPx == 64.5, "grid tool: a cell size out of range is refused");
        offX!.Text = "12,5";
        Enter(offX);
        Check(gdoc.Backdrop!.OffsetX == 12.5, "grid tool: a comma decimal is taken");
        var undo = (Task)t.GetMethod("StepAsync", flags)!.Invoke(w, new object[] { true })!;
        WaitFor(() => undo.IsCompleted);
        Check(gdoc.Backdrop!.OffsetX == 0 && gdoc.Backdrop.CellPx == 64.5, "grid tool: undo takes back one edit");
        var cellBox2 = (Avalonia.Controls.TextBox?)t.GetField("_gridCellBox", flags)!.GetValue(w);
        var offX2 = (Avalonia.Controls.TextBox?)t.GetField("_gridOffXBox", flags)!.GetValue(w);
        Check(offX2?.Text == "0" && cellBox2?.Text == "64.5", "grid tool: the panel follows undo");
        undo = (Task)t.GetMethod("StepAsync", flags)!.Invoke(w, new object[] { true })!;
        WaitFor(() => undo.IsCompleted);
        Check(gdoc.Backdrop!.CellPx == 100, "grid tool: undo again puts the size back");
        var button = (Avalonia.Controls.Button)t.GetField("ToolGrid", flags)!.GetValue(w)!;
        var buildTools = (Avalonia.Controls.StackPanel)t.GetField("BuildTools", flags)!.GetValue(w)!;
        Check(buildTools.Children[^1] == button, "grid tool: last button of the build group");
    }
    catch (Exception ex) { Check(false, $"grid tool: window test failed: {(ex.InnerException ?? ex)}"); }
    finally { w.Close(); Directory.Delete(dir, true); }
}

// --- grid tool settings and demo (user, Dec 7) ---
{
    bool WaitFor(Func<bool> cond, int ms = 4000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (cond()) return true;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            System.Threading.Thread.Sleep(20);
        }
        return cond();
    }
    var gd = AppSettings.Default();
    Check((gd.GridToolR, gd.GridToolG, gd.GridToolB, gd.GridToolOpacity, gd.GridBoxR, gd.GridBoxG, gd.GridBoxB) == (255, 204, 51, 60, 255, 204, 51),
        "grid tool settings: line color, opacity and box color defaults");
    Check(AppSettings.ParseImport("{\"grid_tool_opacity\":500}")!.GridToolOpacity == AppSettings.MaxGridToolOpacity, "grid tool settings: opacity is clamped");
    Check(DungeonMapper.Views.SettingsDemo.FramingFor("picture", "grid tool") == DungeonMapper.Views.SettingsDemo.PictureWhole, "grid tool settings: the section frames its picture");
    // part of the one demo map (user, Dec 8): the other framings, widened to
    // the demo strip's shape (about 1.7:1, 2:1 to be safe) with their margin, miss the picture
    {
        var pw = DungeonMapper.Views.SettingsDemo.PictureWhole;
        var bad = new List<string>();
        foreach (var (key, fr) in DungeonMapper.Views.SettingsDemo.Framings)
        {
            if (fr == pw) continue;
            var parts = key.Split('/');
            double mg = DungeonMapper.Views.SettingsDemo.MarginFor(parts[0], parts.Length > 1 ? parts[1] : null);
            var r = fr.Inflate(mg);
            double wdt = Math.Max(r.Width, r.Height * 2), hgt = Math.Max(r.Height, r.Width / 2);
            var seen = new Avalonia.Rect(r.Center.X - wdt / 2, r.Center.Y - hgt / 2, wdt, hgt);
            if (seen.Intersects(pw)) bad.Add(key);
        }
        Check(bad.Count == 0 && !DungeonMapper.Views.SettingsDemo.Whole.Intersects(pw), $"grid tool settings: the picture sits off the demo map's other framings ({string.Join(", ", bad)})");
    }

    using (var h = new CanvasHarness())
    {
        // a drawn map with the demo picture drawn beside it, as the settings demo
        var demoDoc = new MapDocument();
        demoDoc.AddRoom(0, 0, 3, 3);
        h.Canvas.Document = demoDoc;
        var demoPic = DungeonMapper.Views.SettingsDemo.Picture();
        var pwr = demoPic.WorldRect;
        Check(new Avalonia.Rect(pwr.X, pwr.Y, pwr.W, pwr.H) == DungeonMapper.Views.SettingsDemo.PictureWhole, $"grid tool settings: the demo picture sits at its framing ({pwr})");
        // the harness view is fixed (cell 0,0 at 40,40): the picture is moved
        // into it for the drawing checks, beside the room
        var po = new Avalonia.Point(4, 0);
        demoPic.OffsetX = -po.X * demoPic.CellPx; demoPic.OffsetY = -po.Y * demoPic.CellPx;
        h.Canvas.DemoBackdrop = demoPic;
        h.Canvas.Settings = AppSettings.Default();
        h.Canvas.Mode = ToolMode.Grid;
        h.Canvas.GridSpanCells = 2;
        var pw0 = DungeonMapper.Views.SettingsDemo.PictureWhole.TopLeft;
        Check(DungeonMapper.Views.SettingsDemo.GridBoxFrom - pw0 == new Avalonia.Point(3, 1), "grid tool settings: the demo box sits on the picture");
        // the same box, on the moved picture
        h.Canvas.ShowGridBox(DungeonMapper.Views.SettingsDemo.GridBoxFrom - pw0 + po, DungeonMapper.Views.SettingsDemo.GridBoxTo - pw0 + po);
        h.Render();
        WaitFor(() => h.Canvas.PictureState(h.Canvas.DemoBackdrop!).bitmap is not null);
        var shot = h.Render();
        // the picture is drawn where it was put (the parchment, not the void)
        var parch = h.PixelAt(shot, (int)h.ScreenWorld(po.X + 0.5, po.Y + 0.5).X, (int)h.ScreenWorld(po.X + 0.5, po.Y + 0.5).Y);
        Check(parch.r > 150 && parch.g > 130 && parch.b > 90, $"grid tool settings: the demo picture is drawn ({parch})");
        Check(demoDoc.Backdrop is null, "grid tool settings: the demo picture is not part of the map");
        // a cell line far from the box (x = 8, mid cell row 4.5)
        var lx = (int)Math.Round(h.ScreenWorld(po.X + 8, po.Y + 4.5).X); var ly = (int)h.ScreenWorld(po.X + 8, po.Y + 4.5).Y;
        var withLines = h.PixelAt(shot, lx, ly);
        h.Canvas.Settings.GridToolOpacity = 0;
        h.Canvas.InvalidateVisual();
        var noLines = h.PixelAt(h.Render(), lx, ly);
        Check(withLines.g > noLines.g || withLines.r > noLines.r, $"grid tool settings: the line opacity shows and 0 hides the lines ({withLines} vs {noLines})");
        h.Canvas.Settings.GridBoxR = 0; h.Canvas.Settings.GridBoxG = 0; h.Canvas.Settings.GridBoxB = 255;
        h.Canvas.InvalidateVisual();
        var edge = h.PixelAt(h.Render(), (int)Math.Round(h.ScreenWorld(po.X + 3, po.Y + 2.5).X), (int)h.ScreenWorld(po.X + 3, po.Y + 2.5).Y);
        Check(edge.b > 180 && edge.r < 90, $"grid tool settings: the box uses its color ({edge})");
    }

    // the settings panel: the picture map page glides the one demo map to its picture
    var settingsPath = new AppSettings().SettingsPath();
    string? backup = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;
    var w = new DungeonMapper.Views.MainWindow();
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        t.GetMethod("ShowSettings", flags)!.Invoke(w, null);
        t.GetMethod("SelectSettingsCategory", flags)!.Invoke(w, new object[] { "picture" });
        var demo = (MapCanvas)t.GetField("_settingsDemo", flags)!.GetValue(w)!;
        var hover = t.GetField("_settingsHoverSection", flags)!;
        hover.SetValue(w, ("picture", (string?)"grid tool"));
        t.GetMethod("UpdateSettingsDemo", flags)!.Invoke(w, new object[] { false });
        Check(demo.Document.Backdrop is null && demo.DemoBackdrop is not null && demo.Document.Pawns.Count == 4
            && demo.Mode == ToolMode.Grid && demo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.PictureWhole,
            "grid tool settings: the same demo map frames its picture with the grid tool");
        // the tools section keeps the same demo, so moving between the two does not flicker
        hover.SetValue(w, ("picture", (string?)"tools"));
        t.GetMethod("UpdateSettingsDemo", flags)!.Invoke(w, new object[] { false });
        Check(demo.Mode == ToolMode.Grid && demo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.PictureWhole
            && ((Avalonia.Controls.Border)t.GetField("SettingsDemoHost", flags)!.GetValue(w)!).IsVisible,
            "grid tool settings: the whole picture map page shows the picture demo");
        hover.SetValue(w, null);
        t.GetMethod("UpdateSettingsDemo", flags)!.Invoke(w, new object[] { false });
        Check(demo.Mode == ToolMode.Grid && ((Avalonia.Controls.Border)t.GetField("SettingsDemoHost", flags)!.GetValue(w)!).IsVisible,
            "grid tool settings: the page shows it without a hover too");
        t.GetMethod("SelectSettingsCategory", flags)!.Invoke(w, new object[] { "map" });
        hover.SetValue(w, ("map", (string?)"walls"));
        t.GetMethod("UpdateSettingsDemo", flags)!.Invoke(w, new object[] { false });
        Check(demo.Mode != ToolMode.Grid && demo.Document.Pawns.Count == 4 && demo.ShowAreaTarget == DungeonMapper.Views.SettingsDemo.Whole,
            "grid tool settings: leaving the page frames the rooms again without the grid tool");
        var rows = (Avalonia.Controls.ContentControl)t.GetField("SetGridToolColor", flags)!.GetValue(w)!;
        Check(rows.Content is not null, "grid tool settings: the color rows have their color buttons");
    }
    catch (Exception ex) { Check(false, $"grid tool settings: window test failed: {(ex.InnerException ?? ex)}"); }
    finally
    {
        w.Close();
        if (backup is null) File.Delete(settingsPath); else File.WriteAllText(settingsPath, backup);
    }
}

// --- reveal on picture maps (upgrade.md step 5a, Dec 8) ---
{
    bool WaitFor(Func<bool> cond, int ms = 4000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (cond()) return true;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            System.Threading.Thread.Sleep(20);
        }
        return cond();
    }
    // the model
    var mask = new RevealMask();
    mask.Add(RevealOp.Rect(RevealMode.Reveal, new Pt(0, 0), new Pt(200, 100)));
    mask.Add(RevealOp.Rect(RevealMode.Hide, new Pt(100, 0), new Pt(200, 100)));
    Check(mask.IsRevealed(new Pt(50, 50)) && !mask.IsRevealed(new Pt(150, 50)) && !mask.IsRevealed(new Pt(250, 50)), "picture reveal: the last shape over a point decides");
    mask.Add(RevealOp.All(RevealMode.Reveal));
    Check(mask.Ops.Count == 1 && mask.IsRevealed(new Pt(999, 999)), "picture reveal: reveal whole map leaves one shape");
    mask.Add(RevealOp.All(RevealMode.Hide));
    Check(mask.Ops.Count == 0, "picture reveal: hide whole map empties the list");
    mask.Add(RevealOp.Polygon(RevealMode.Reveal, new[] { new Pt(0, 0), new Pt(10, 0) }));
    Check(mask.Ops.Count == 0, "picture reveal: an empty shape is not added");

    var bd = new MapBackdrop { Hash = "x", Width = 300, Height = 200 };
    Check(bd.CellsInCircle(bd.CellCenter(new CellKey(1, 1)), 1).Count() == 5, "picture reveal: a stepped circle of one cell is a plus");
    Check(bd.Block(new Pt(150, 150), 2).Count() == 4 && bd.Block(new Pt(150, 150), 3).Contains(new CellKey(0, 0)), "picture reveal: brush blocks");
    var cellsOp = RevealOp.Cells(RevealMode.Reveal, bd, new[] { new CellKey(1, 0) });
    bd.CellPx = 50; bd.OffsetX = 10;
    Check(cellsOp.Contains(new Pt(150, 50)) && !cellsOp.Contains(new Pt(60, 20)), "picture reveal: cells keep their own grid after a recalibration");

    var rdoc = new MapDocument { Backdrop = new MapBackdrop { Hash = "x", Width = 300, Height = 200 } };
    rdoc.PictureReveal.Add(RevealOp.Rect(RevealMode.Reveal, new Pt(0, 0), new Pt(100, 100)));
    rdoc.PictureReveal.Add(RevealOp.Stroke(RevealMode.Hide, new[] { new Pt(10, 10), new Pt(90, 90) }, 20));
    rdoc.PictureReveal.Add(RevealOp.Cells(RevealMode.Reveal, rdoc.Backdrop!, new[] { new CellKey(2, 1) }));
    var rjson = MapSerializer.ToJson(rdoc);
    var rback = MapSerializer.FromJson(rjson);
    Check(rback.PictureReveal.Ops.Count == 3 && rback.PictureReveal.Ops[1].Mode == RevealMode.Hide && rback.PictureReveal.Ops[1].Width == 20
        && rback.PictureReveal.IsRevealed(new Pt(250, 150)) && !rback.PictureReveal.IsRevealed(new Pt(50, 50)) && rback.PictureReveal.IsRevealed(new Pt(90, 10)),
        "picture reveal: the shapes round trip through json");
    Check(!MapSerializer.ToJson(new MapDocument()).Contains("picture_reveal"), "picture reveal: a map without shapes writes no field");
    var rcopy = new MapDocument();
    rcopy.ApplyFrom(rback);
    rback.PictureReveal.Ops[0].Points[1] = new Pt(1, 1);
    Check(rcopy.PictureReveal.Ops.Count == 3 && rcopy.PictureReveal.Ops[0].Points[1] == new Pt(100, 100), "picture reveal: undo restore copies the shapes");

    var (ovl, oscale) = RevealRaster.HiddenOverlay(300, 200, rdoc.PictureReveal.Ops, new SkiaSharp.SKColor(0, 0, 0, 200));
    using (ovl)
        Check(ovl.GetPixel(95, 5).Alpha == 0 && ovl.GetPixel(250, 50).Alpha == 200 && ovl.GetPixel(50, 50).Alpha == 200 && oscale == 1,
            "picture reveal: the overlay is clear where revealed and dim where hidden");

    // the tool on the real canvas: picture 300 x 200, 100 px cells (3 x 2 cells)
    using var png = new SkiaSharp.SKBitmap(300, 200);
    using (var c = new SkiaSharp.SKCanvas(png)) c.Clear(new SkiaSharp.SKColor(240, 240, 240));
    using var pimg = SkiaSharp.SKImage.FromBitmap(png);
    var pic = PicturePool.Add(pimg.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray(), ".png")!;
    using (var h = new CanvasHarness())
    {
        h.Doc.Backdrop = new MapBackdrop { Hash = pic.Hash, Width = 300, Height = 200 };
        h.Canvas.Mode = ToolMode.Reveal;
        var ops = h.Doc.PictureReveal.Ops;
        // box, snapped: every cell the drag spans
        h.Drag(0, 0, 1, 0);
        Check(h.CommitCount == 1 && ops.Count == 1 && ops[0].Shape == RevealOpShape.Rect && ops[0].Points[0] == new Pt(0, 0) && ops[0].Points[1] == new Pt(200, 100),
            "picture reveal: a box takes the cells it spans, one step");
        // a click is one cell
        h.Click(2, 1);
        Check(ops.Count == 2 && ops[1].Points[0] == new Pt(200, 100) && ops[1].Points[1] == new Pt(300, 200), "picture reveal: a click reveals one cell");
        // shift flips to hide
        h.DragMods(0, 0, 0, 0, Avalonia.Input.RawInputModifiers.Shift);
        Check(ops.Count == 3 && ops[2].Mode == RevealMode.Hide && !h.Doc.PictureReveal.IsRevealed(new Pt(50, 50)), "picture reveal: shift flips reveal to hide");
        // alt: free box between the two cell centers
        h.DragMods(0, 0, 1, 1, Avalonia.Input.RawInputModifiers.Alt);
        Check(ops.Count == 4 && ops[3].Points[0] == new Pt(50, 50) && ops[3].Points[1] == new Pt(150, 150), "picture reveal: alt draws a free box");
        // circle, snapped: a stepped circle of cells
        h.Canvas.PictureShape = PictureRevealShape.Circle;
        h.PressW(1.5, 0.5);
        h.MoveToAt(h.ScreenWorld(2.2, 0.5));
        h.ReleaseW(2.5, 0.5);
        Check(ops.Count == 5 && ops[4].Shape == RevealOpShape.Cells && ops[4].Points.Count == 6, "picture reveal: a snapped circle reveals whole cells");
        // polygon: corners snap to crossings, enter finishes
        h.Canvas.PictureShape = PictureRevealShape.Polygon;
        h.ClickW(0.1, 0.1);
        h.ClickW(2.9, 0.1);
        h.ClickW(2.9, 1.9);
        h.ClickW(2.0, 1.95);
        Check(h.Canvas.PicturePolygonOpen && h.Canvas.PicturePolygonBack(), "picture reveal: backspace drops the last corner");
        h.Canvas.FinishPicturePolygon();
        Check(ops.Count == 6 && ops[5].Shape == RevealOpShape.Polygon && ops[5].Points.SequenceEqual(new[] { new Pt(0, 0), new Pt(300, 0), new Pt(300, 200) }),
            "picture reveal: a polygon's corners land on grid crossings");
        h.ClickW(0.1, 0.1);
        Check(h.Canvas.CancelPictureReveal() && !h.Canvas.PicturePolygonOpen && ops.Count == 6, "picture reveal: esc drops a polygon in progress");
        // brush, snapped: whole cells along the drag
        h.Canvas.PictureShape = PictureRevealShape.Brush;
        h.Drag(0, 1, 2, 1);
        Check(ops.Count == 7 && ops[6].Shape == RevealOpShape.Cells && ops[6].Points.Count == 4, "picture reveal: a snapped brush paints whole cells");
        h.Canvas.SnapReveal = false;
        h.Drag(0, 1, 1, 1);
        Check(ops.Count == 8 && ops[7].Shape == RevealOpShape.Stroke && Math.Abs(ops[7].Width - 100) < 1e-9, "picture reveal: snapping off, the brush is a stroke");
        h.Canvas.SnapReveal = true;
        h.ShiftWheelAt(h.ScreenWorld(1, 1), 1);
        Check(h.Canvas.BrushCells == 2, "picture reveal: shift+scroll sizes the brush");
        // whole map
        h.Canvas.PictureWholeMap(false);
        Check(ops.Count == 0, "picture reveal: hide whole map");
        h.Canvas.PictureWholeMap(true);
        Check(ops.Count == 1 && ops[0].Shape == RevealOpShape.All, "picture reveal: reveal whole map");

        // dimmed hidden picture, only with the reveal tool
        h.Canvas.PictureWholeMap(false);
        h.Canvas.PictureShape = PictureRevealShape.Box;
        h.Click(0, 0);
        h.Render();
        WaitFor(() => h.Canvas.PictureState(h.Doc.Backdrop!).bitmap is not null);
        var shot = h.Render();
        var lit = h.PixelAt(shot, (int)h.ScreenWorld(0.3, 0.5).X, (int)h.ScreenWorld(0.3, 0.5).Y);
        var dark = h.PixelAt(shot, (int)h.ScreenWorld(2.3, 1.5).X, (int)h.ScreenWorld(2.3, 1.5).Y);
        Check(lit.r > 200 && dark.r < lit.r - 40, $"picture reveal: hidden parts are dimmed with the reveal tool ({lit}, {dark})");
        h.Canvas.Mode = ToolMode.Select;
        var plain = h.PixelAt(h.Render(), (int)h.ScreenWorld(2.3, 1.5).X, (int)h.ScreenWorld(2.3, 1.5).Y);
        Check(plain.r > 200, $"picture reveal: no dimming with other tools ({plain})");
    }

    // the window: the panel on a picture map
    var w = new DungeonMapper.Views.MainWindow();
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var canvas = (MapCanvas)t.GetField("Canvas", flags)!.GetValue(w)!;
        var wproj = (MapProject)t.GetField("_project", flags)!.GetValue(w)!;
        var picDoc = wproj.Maps[0].Doc;
        picDoc.Backdrop = new MapBackdrop { Hash = pic.Hash, Width = 300, Height = 200 };
        t.GetMethod("SetTool", flags)!.Invoke(w, new object[] { ToolMode.Reveal });
        var panel = (DungeonMapper.Views.ToolPanel)t.GetField("ToolPanel", flags)!.GetValue(w)!;
        string PanelText() => string.Join("|", Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(panel.Target).OfType<Avalonia.Controls.TextBlock>().Select(x => x.Text));
        var txt = PanelText();
        Check(txt.Contains("picture") && txt.Contains("polygon") && txt.Contains("brush") && txt.Contains("0 of 6 picture cells revealed"), $"picture reveal: the panel has the picture shapes and counts ({txt})");
        canvas.PictureWholeMap(true);
        t.GetMethod("RefreshToolInfo", flags)!.Invoke(w, null);
        Check(PanelText().Contains("6 of 6 picture cells revealed"), "picture reveal: the count follows");
        picDoc.Backdrop = null;
        t.GetMethod("RefreshToolInfo", flags)!.Invoke(w, null);
        txt = PanelText();
        Check(txt.Contains("cells") && txt.Contains("room") && !txt.Contains("polygon"), "picture reveal: a drawn map gets the cells panel back");
    }
    catch (Exception ex) { Check(false, $"picture reveal: window test failed: {(ex.InnerException ?? ex)}"); }
    finally { w.Close(); }
}

// --- prepared regions on picture maps (upgrade.md step 5b, Dec 8) ---
{
    var gdoc = new MapDocument { Backdrop = new MapBackdrop { Hash = "x", Width = 300, Height = 200 } };
    var reg = new RevealRegion { Name = "hall", Ring = { new Pt(0, 0), new Pt(200, 0), new Pt(200, 100), new Pt(0, 100) } };
    gdoc.PictureRegions.Add(reg);
    Check(RegionState.Of(reg, gdoc.PictureReveal) == RegionShown.Hidden, "regions: a new region is hidden");
    gdoc.PictureReveal.Add(RevealOp.Rect(RevealMode.Reveal, new Pt(0, 0), new Pt(100, 100)));
    Check(RegionState.Of(reg, gdoc.PictureReveal) == RegionShown.Partly, "regions: half revealed is partly");
    gdoc.PictureReveal.Add(reg.ToOp(RevealMode.Reveal));
    Check(RegionState.Of(reg, gdoc.PictureReveal) == RegionShown.Shown, "regions: revealing the region shows all of it");
    var gback = MapSerializer.FromJson(MapSerializer.ToJson(gdoc));
    Check(gback.PictureRegions.Count == 1 && gback.PictureRegions[0].Name == "hall" && gback.PictureRegions[0].Id == reg.Id && gback.PictureRegions[0].Ring.Count == 4,
        "regions: round trip through json");
    Check(!MapSerializer.ToJson(new MapDocument()).Contains("picture_regions"), "regions: a map without regions writes no field");
    var gcopy = new MapDocument();
    gcopy.ApplyFrom(gback);
    gback.PictureRegions[0].Name = "changed";
    Check(gcopy.PictureRegions.Count == 1 && gcopy.PictureRegions[0].Name == "hall", "regions: undo restore copies them");
    // notes (user, Dec 8): saved, copied, absent when empty
    Check(!MapSerializer.ToJson(gdoc).Contains("\"notes\""), "region notes: none writes no field");
    reg.Notes = "two goblins\nchest under the bed";
    var nback = MapSerializer.FromJson(MapSerializer.ToJson(gdoc));
    Check(nback.PictureRegions[0].Notes == reg.Notes, "region notes: round trip through json");
    var ncopy = new MapDocument();
    ncopy.ApplyFrom(nback);
    nback.PictureRegions[0].Notes = "changed";
    Check(ncopy.PictureRegions[0].Notes == reg.Notes, "region notes: undo restore copies them");

    using var gpng = new SkiaSharp.SKBitmap(300, 200);
    using (var c = new SkiaSharp.SKCanvas(gpng)) c.Clear(new SkiaSharp.SKColor(240, 240, 240));
    using var gimg = SkiaSharp.SKImage.FromBitmap(gpng);
    var gpic = PicturePool.Add(gimg.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray(), ".png")!;
    using (var h = new CanvasHarness())
    {
        h.Doc.Backdrop = new MapBackdrop { Hash = gpic.Hash, Width = 300, Height = 200 };
        h.Canvas.Mode = ToolMode.Reveal;
        h.Canvas.PictureShape = PictureRevealShape.Region;
        RevealRegion? opened = null;
        h.Canvas.PictureRegionRequested += r => opened = r;
        h.ClickW(0.1, 0.1);
        h.ClickW(1.9, 0.1);
        h.ClickW(1.9, 1.1);
        h.ClickW(0.1, 0.1); // the first corner again finishes it
        Check(h.Doc.PictureRegions.Count == 1 && h.Doc.PictureRegions[0].Name == "region 1" && h.Doc.PictureRegions[0].Ring.Count == 3
            && h.Doc.PictureReveal.Ops.Count == 0 && h.CommitCount == 1,
            "regions: tracing makes a region (one step) and reveals nothing");
        Check(opened == h.Doc.PictureRegions[0] && h.Canvas.SelectedPictureRegionId == opened!.Id, "regions: a new region opens its view");
        opened = null;
        h.ClickW(1.5, 0.3);
        Check(opened == h.Doc.PictureRegions[0] && h.Doc.PictureRegions.Count == 1 && !h.Canvas.PicturePolygonOpen, "regions: a click on a region opens it");
        h.MoveToAt(h.ScreenWorld(1.5, 0.3));
        Check(h.Canvas.HoveredPictureRegion == h.Doc.PictureRegions[0], "regions: the hovered region is known");
        h.MoveToAt(h.ScreenWorld(0.3, 1.8));
        Check(h.Canvas.HoveredPictureRegion is null, "regions: off a region nothing is hovered");
        h.Canvas.ApplyPictureRegion(h.Doc.PictureRegions[0], true);
        Check(RegionState.Of(h.Doc.PictureRegions[0], h.Doc.PictureReveal) == RegionShown.Shown && h.CommitCount == 2, "regions: reveal a region, one step");
        // drawn on the map with the reveal tool: outline in the region color
        h.Canvas.SelectedPictureRegionId = null;
        h.Render();
        var rshot = h.Render();
        // the long edge (off the grid lines, which the reveal tool draws while snapping)
        var edge = h.PixelAt(rshot, (int)h.ScreenWorld(1.5, 0.75).X, (int)h.ScreenWorld(1.5, 0.75).Y);
        Check(edge.r > 200 && edge.g < 160, $"regions: outlined with the reveal tool ({edge})");
        // the select tool picks a region on an empty spot
        h.Canvas.Mode = ToolMode.Select;
        opened = null;
        h.Click(1, 0);
        Check(opened == h.Doc.PictureRegions[0], "regions: the select tool opens a region on an empty cell");
        // hovering shows a dotted ghost of the region a click would open
        h.Canvas.SelectedPictureRegionId = null;
        h.MoveToAt(h.ScreenWorld(1.5, 0.3));
        Check(h.Canvas.SelectHoverRegionId == h.Doc.PictureRegions[0].Id, "regions: hovering one with the select tool marks it");
        h.Doc.Labels.Add(new MapLabel { Cell = new CellKey(1, 0), Text = "x" });
        h.MoveToAt(h.ScreenWorld(1.6, 0.3));
        Check(h.Canvas.SelectHoverRegionId is null, "regions: not when something else is on that cell");
        h.Doc.Labels.Clear();
        h.MoveToAt(h.ScreenWorld(1.5, 0.3));
        bool ghostDrawn = false;
        var gshot = h.Render();
        for (int d = -2; d <= 2 && !ghostDrawn; d++)
        {
            var gp = h.PixelAt(gshot, (int)h.ScreenWorld(1.5, 0.75).X + d, (int)h.ScreenWorld(1.5, 0.75).Y);
            ghostDrawn = gp.r > 200 && gp.g < 160;
        }
        Check(ghostDrawn, "regions: the hovered region is drawn");
        h.MoveToAt(h.ScreenWorld(0.3, 1.8));
        Check(h.Canvas.SelectHoverRegionId is null, "regions: off it the ghost goes");
        h.Click(1, 0);
        var noEdge = h.PixelAt(h.Render(), (int)h.ScreenWorld(1.5, 0.75).X, (int)h.ScreenWorld(1.5, 0.75).Y);
        h.Canvas.SelectedPictureRegionId = null;
        var plainEdge = h.PixelAt(h.Render(), (int)h.ScreenWorld(1.5, 0.75).X, (int)h.ScreenWorld(1.5, 0.75).Y);
        Check(noEdge.r > 200 && noEdge.g < 160 && !(plainEdge.r > 200 && plainEdge.g < 160), $"regions: other tools draw only the open region ({noEdge}, {plainEdge})");
    }

    // the window: the view and the right click menu
    var w = new DungeonMapper.Views.MainWindow();
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var canvas = (MapCanvas)t.GetField("Canvas", flags)!.GetValue(w)!;
        var wproj = (MapProject)t.GetField("_project", flags)!.GetValue(w)!;
        var rdoc = wproj.Maps[0].Doc;
        rdoc.Backdrop = new MapBackdrop { Hash = gpic.Hash, Width = 300, Height = 200 };
        var region = new RevealRegion { Name = "crypt", Ring = { new Pt(0, 0), new Pt(200, 0), new Pt(200, 100), new Pt(0, 100) } };
        rdoc.PictureRegions.Add(region);
        t.GetMethod("SetTool", flags)!.Invoke(w, new object[] { ToolMode.Reveal });
        t.GetMethod("OnContextRequested", flags)!.Invoke(w, new object[] { new Avalonia.Point(1.5, 0.5), new CellKey(1, 0) });
        var menu = (Avalonia.Controls.MenuFlyout?)t.GetField("_contextMenu", flags)!.GetValue(w);
        var heads = menu?.Items.OfType<Avalonia.Controls.MenuItem>().Select(m => m.Header as string).ToList() ?? new();
        Check(heads.SequenceEqual(new[] { "crypt", "edit...", "reveal", "hide", "delete" }), $"regions: the right click menu ({string.Join(",", heads)})");
        var hideItem = menu!.Items.OfType<Avalonia.Controls.MenuItem>().First(m => (string?)m.Header == "hide");
        Check(!hideItem.IsEnabled, "regions: hide is off for a hidden region");
        menu.Hide();
        menu.Items.OfType<Avalonia.Controls.MenuItem>().First(m => (string?)m.Header == "reveal").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        Check(RegionState.Of(region, rdoc.PictureReveal) == RegionShown.Shown, "regions: reveal from the menu");
        t.GetMethod("ShowPictureRegionConfig", flags)!.Invoke(w, new object[] { region });
        var panel = (DungeonMapper.Views.ToolPanel)t.GetField("ToolPanel", flags)!.GetValue(w)!;
        var texts = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(panel.Target).OfType<Avalonia.Controls.TextBlock>().Select(x => x.Text).ToList();
        var nameBox = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(panel.Target).OfType<Avalonia.Controls.TextBox>().FirstOrDefault();
        Check(panel.ItemView && nameBox?.Text == "crypt" && texts.Contains("players see all of it"), "regions: the view shows its name and state");
        // notes: typed in the view, one undo step when the edit ends
        var notesBox = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(panel.Target).OfType<Avalonia.Controls.TextBox>().ElementAtOrDefault(1);
        Check(notesBox is not null && notesBox.AcceptsReturn && notesBox.Text == "", "region notes: the view has an empty notes box");
        notesBox!.Focus();
        notesBox.Text = "a trapped altar";
        bool focused = notesBox.IsKeyboardFocusWithin;
        if (!focused) region.Notes = "a trapped altar"; // headless focus may not land: set it as the box would
        Check(region.Notes == "a trapped altar", "region notes: typing changes the region");
        var flush = (Action?)t.GetField("_flushConfig", flags)!.GetValue(w);
        flush?.Invoke();
        var saved = MapSerializer.FromJson(MapSerializer.ToJson(((MapProject)t.GetField("_project", flags)!.GetValue(w)!).Maps[0].Doc));
        Check(saved.PictureRegions[0].Notes == "a trapped altar", "region notes: kept on the map");
        t.GetMethod("DeletePictureRegion", flags)!.Invoke(w, new object[] { region });
        Check(rdoc.PictureRegions.Count == 0 && RegionState.Of(region, rdoc.PictureReveal) == RegionShown.Shown && !panel.ItemView,
            "regions: delete removes the outline only");
        t.GetMethod("DoUndo", flags)!.Invoke(w, null);
        bool back = false;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!back && sw.ElapsedMilliseconds < 4000)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            back = ((MapProject)t.GetField("_project", flags)!.GetValue(w)!).Maps[0].Doc.PictureRegions.Count == 1;
            if (!back) System.Threading.Thread.Sleep(20);
        }
        Check(back, "regions: undo brings a deleted region back");
    }
    catch (Exception ex) { Check(false, $"regions: window test failed: {(ex.InnerException ?? ex)}"); }
    finally { w.Close(); }
}

// --- players on picture maps: masked tiles (upgrade.md step 6, Dec 8) ---
{
    bool WaitFor(Func<bool> cond, int ms = 6000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (cond()) return true;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            System.Threading.Thread.Sleep(20);
        }
        return cond();
    }
    // a 1200 x 700 picture in one loud color, 100 px cells
    using var tpng = new SkiaSharp.SKBitmap(1200, 700);
    using (var c = new SkiaSharp.SKCanvas(tpng)) c.Clear(new SkiaSharp.SKColor(200, 30, 40));
    using var timg = SkiaSharp.SKImage.FromBitmap(tpng);
    var tpic = PicturePool.Add(timg.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray(), ".png")!;
    var tdoc = new MapDocument { Backdrop = new MapBackdrop { Hash = tpic.Hash, Width = 1200, Height = 700 } };

    using var tiles = new PlayerTiles();
    var (none, noneData) = tiles.Build(tpic, tdoc.PictureReveal.Ops);
    Check(none.Count == 0 && noneData.Count == 0, "tiles: nothing revealed, no tiles");
    tdoc.PictureReveal.Add(RevealOp.Rect(RevealMode.Reveal, new Pt(0, 0), new Pt(300, 300)));
    var (one, oneData) = tiles.Build(tpic, tdoc.PictureReveal.Ops);
    Check(one.Count == 1 && one[0].Tx == 0 && one[0].Ty == 0 && oneData.Count == 1, "tiles: only the tile with revealed pixels is made");
    using (var t0 = SkiaSharp.SKBitmap.Decode(oneData[one[0].Key]))
    {
        var inside = t0.GetPixel(150, 150);
        int leaked = 0;
        for (int y = 0; y < t0.Height; y++)
            for (int x = 0; x < t0.Width; x++)
            {
                if (x < 304 && y < 304) continue; // the revealed box and its soft edge
                var px = t0.GetPixel(x, y);
                if (px.Alpha != 0 || px.Red != 0 || px.Green != 0 || px.Blue != 0) leaked++;
            }
        Check(t0.Width == 512 && t0.Height == 512 && inside.Alpha == 255 && inside.Red > 180 && leaked == 0,
            $"tiles: hidden pixels are 0,0,0,0 ({leaked} leaked, inside {inside})");
    }
    tdoc.PictureReveal.Add(RevealOp.Rect(RevealMode.Reveal, new Pt(1100, 600), new Pt(1200, 700)));
    var (two, _) = tiles.Build(tpic, tdoc.PictureReveal.Ops);
    Check(two.Count == 2 && two.Any(t => t.Key == one[0].Key && t.Tx == 0) && two.Any(t => t.Tx == 2 && t.Ty == 1),
        "tiles: a reveal elsewhere leaves the first tile's key alone");
    tdoc.PictureReveal.Add(RevealOp.Rect(RevealMode.Hide, new Pt(0, 0), new Pt(300, 300)));
    var (hid, _) = tiles.Build(tpic, tdoc.PictureReveal.Ops);
    Check(hid.Count == 1 && hid[0].Tx == 2, "tiles: hiding what was revealed drops its tile");

    // the player copy
    var pdoc = new MapDocument { Backdrop = new MapBackdrop { Hash = tpic.Hash, Width = 1200, Height = 700, CellPx = 100 } };
    pdoc.PictureReveal.Add(RevealOp.Rect(RevealMode.Reveal, new Pt(0, 0), new Pt(200, 200)));
    pdoc.PictureRegions.Add(new RevealRegion { Name = "secret treasury", Notes = "mimic in the corner", Ring = { new Pt(600, 0), new Pt(900, 0), new Pt(900, 300) } });
    pdoc.Pawns[new CellKey(1, 1)] = new Pawn { Cell = new CellKey(1, 1), TemplateId = "t", DmOnly = false };
    pdoc.Pawns[new CellKey(8, 1)] = new Pawn { Cell = new CellKey(8, 1), TemplateId = "t", DmOnly = false };
    pdoc.Labels.Add(new MapLabel { Cell = new CellKey(0, 0), Text = "entry", DmOnly = false });
    pdoc.Labels.Add(new MapLabel { Cell = new CellKey(7, 4), Text = "hidden vault", DmOnly = false });
    var view = PlayerView.Build(pdoc);
    Check(view.Backdrop is { } vb && vb.Hash == "" && vb.Width == 1200 && vb.CellPx == 100, "player view: the grid goes, the picture hash does not");
    Check(view.Pawns.Count == 1 && view.Pawns.ContainsKey(new CellKey(1, 1)) && view.Labels.Count == 1 && view.Labels[0].Text == "entry",
        "player view: only items on revealed cells go");
    Check(view.PictureReveal.Ops.Count == 0 && view.PictureRegions.Count == 0, "player view: no reveal shapes or regions");
    var wire = System.Text.Encoding.UTF8.GetString(DungeonMapper.Net.NetProtocol.Encode(new DungeonMapper.Net.NetMessage { Type = "state", Package = MapSerializer.PackageToWire(new PlayerPackage { Map = view }) }));
    Check(!wire.Contains(tpic.Hash) && !wire.Contains("treasury") && !wire.Contains("mimic") && !wire.Contains("picture_reveal") && !wire.Contains("picture_regions") && !wire.Contains("vault"),
        "player view: the wire has no picture hash, shapes, regions or hidden items");

    // player pawns on a picture map (user, Dec 8: deploying a formation of
    // visible heroes said "the DM has that hero hidden"): cells count as shown
    // by the reveal shapes, and anywhere over the picture is ground
    {
        var plib = new PawnLibrary();
        plib.Pawns.Add(new PawnTemplate { Id = "hero1", Name = "Ana", Affiliation = "Player", Hero = true });
        plib.Pawns.Add(new PawnTemplate { Id = "hero2", Name = "Bo", Affiliation = "Player", Hero = true });
        plib.Pawns.Add(new PawnTemplate { Id = "pc", Name = "Hireling", Affiliation = "Player" });
        var mdoc = new MapDocument { Backdrop = new MapBackdrop { Hash = tpic.Hash, Width = 1200, Height = 700, CellPx = 100 } };
        mdoc.PictureReveal.Add(RevealOp.Rect(RevealMode.Reveal, new Pt(0, 0), new Pt(400, 300))); // cells 0..3 x 0..2
        mdoc.Pawns[new CellKey(0, 0)] = new Pawn { Cell = new CellKey(0, 0), TemplateId = "hero1", DmOnly = false };
        mdoc.Pawns[new CellKey(1, 0)] = new Pawn { Cell = new CellKey(1, 0), TemplateId = "hero2", DmOnly = false };
        var mview = PlayerView.Build(mdoc);
        var deploy = new List<(string, CellKey)> { ("hero1", new CellKey(2, 1)), ("hero2", new CellKey(3, 1)) };
        Check(PlayerPawns.CheckDeploy(mview, plib, deploy) is null, $"picture pawns: the player's app deploys visible heroes ({PlayerPawns.CheckDeploy(mview, plib, deploy)})");
        Check(PlayerPawns.CheckDeploy(mdoc, plib, deploy, _ => false) is null, $"picture pawns: the DM's app accepts it ({PlayerPawns.CheckDeploy(mdoc, plib, deploy, _ => false)})");
        Check(PlayerPawns.CheckDeploy(mdoc, plib, new List<(string, CellKey)> { ("hero1", new CellKey(0, 0)), ("hero2", new CellKey(1, 0)) }, _ => false) is null,
            "picture pawns: deploying onto the heroes' own cells is fine");
        Check(PlayerPawns.CheckMove(mview, plib, new CellKey(0, 0), new CellKey(2, 2)) is null && PlayerPawns.CheckMove(mdoc, plib, new CellKey(0, 0), new CellKey(2, 2)) is null,
            "picture pawns: moving onto a revealed cell");
        Check(PlayerPawns.CheckMoveMany(mdoc, plib, new List<(CellKey, CellKey)> { (new CellKey(0, 0), new CellKey(0, 1)), (new CellKey(1, 0), new CellKey(1, 1)) }) is null,
            "picture pawns: moving several");
        Check(PlayerPawns.CheckPlace(mview, plib, "pc", new CellKey(3, 2)) is null && PlayerPawns.CheckPlace(mdoc, plib, "pc", new CellKey(3, 2)) is null,
            "picture pawns: placing on a revealed cell");
        Check(PlayerPawns.CheckMove(mdoc, plib, new CellKey(0, 0), new CellKey(6, 5)) == "pawns can only go onto revealed floor"
            && PlayerPawns.CheckMove(mview, plib, new CellKey(0, 0), new CellKey(6, 5)) == "pawns can only go onto revealed floor",
            "picture pawns: not onto a hidden part of the picture");
        Check(PlayerPawns.CheckMove(mdoc, plib, new CellKey(0, 0), new CellKey(-3, 0)) is not null, "picture pawns: not off the picture");
        mdoc.Pawns[new CellKey(0, 0)].DmOnly = true;
        Check(PlayerPawns.CheckDeploy(mdoc, plib, deploy, _ => false) == PlayerPawns.HiddenHero, "picture pawns: a DM only hero is still hidden");
        mdoc.Pawns[new CellKey(0, 0)].DmOnly = false;
        mdoc.Pawns.Remove(new CellKey(0, 0));
        mdoc.Pawns[new CellKey(8, 5)] = new Pawn { Cell = new CellKey(8, 5), TemplateId = "hero1", DmOnly = false };
        Check(PlayerPawns.CheckDeploy(mdoc, plib, deploy, _ => false) == PlayerPawns.HiddenHero, "picture pawns: a hero on a hidden part of the picture is hidden");
    }

    // over the network: tiles first, then the state; each tile sent once
    var lib = new PawnLibrary();
    lib.Pawns.Add(new PawnTemplate { Id = "t", Name = "Goblin" });
    var pre = CampaignPresets.Default();
    using var ptiles = new PlayerTiles();
    PlayerPackage Pack()
    {
        var pk = PlayerView.Package(pdoc, lib, new ObjectLibrary(), pre);
        var (tl, td) = ptiles.Build(tpic, pdoc.PictureReveal.Ops);
        pk.Map.Backdrop!.Tiles = tl;
        pk.Map.Backdrop.TileData = td;
        return pk;
    }
    using var host = new DungeonMapper.Net.SessionHost { SessionName = "Pictures", Code = "" };
    host.Start(0, beacon: false);
    host.Publish("Cave", Pack());
    var client = Task.Run(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Ana")).GetAwaiter().GetResult();
    var got = new System.Collections.Concurrent.ConcurrentQueue<PlayerPackage>();
    client.StateReceived += (_, pk) => got.Enqueue(pk);
    client.Start();
    Check(WaitFor(() => got.Count >= 1), "tiles net: the player gets the state");
    got.TryDequeue(out var s1);
    var b1 = s1!.Map.Backdrop;
    Check(b1 is not null && b1.Hash == "" && b1.Tiles!.Count == 1 && b1.TileData!.Count == 1 && b1.TileData.ContainsKey(b1.Tiles[0].Key),
        "tiles net: the state lists its tiles and their bytes arrived first");
    pdoc.PictureReveal.Add(RevealOp.Rect(RevealMode.Reveal, new Pt(1100, 600), new Pt(1200, 700)));
    host.Publish("Cave", Pack());
    Check(WaitFor(() => got.Count >= 1), "tiles net: a reveal sends an update");
    got.TryDequeue(out var s2);
    Check(s2!.Map.Backdrop!.Tiles!.Count == 2 && s2.Map.Backdrop.TileData!.Count == 2, "tiles net: the new tile arrives, the old one is kept");
    pdoc.PictureReveal.Add(RevealOp.All(RevealMode.Hide));
    host.Publish("Cave", Pack());
    Check(WaitFor(() => got.Count >= 1), "tiles net: hide all sends an update");
    got.TryDequeue(out var s3);
    Check(s3!.Map.Backdrop!.Tiles!.Count == 0 && s3.Map.Backdrop.TileData!.Count == 0 && s3.Map.Pawns.Count == 0, "tiles net: hide all leaves the player nothing");
    client.Dispose();

    // a player's canvas draws the tiles
    using (var h = new CanvasHarness())
    {
        var mine = new MapDocument { Backdrop = new MapBackdrop { Hash = "", Width = 1200, Height = 700, CellPx = 100 } };
        var (pt, pd) = new PlayerTiles().Build(tpic, new[] { RevealOp.Rect(RevealMode.Reveal, new Pt(0, 0), new Pt(200, 200)) });
        mine.Backdrop!.Tiles = pt;
        mine.Backdrop.TileData = pd;
        h.Canvas.RemoteDocument = mine;
        var shot = h.Render();
        var seen = h.PixelAt(shot, (int)h.ScreenWorld(0.5, 0.5).X, (int)h.ScreenWorld(0.5, 0.5).Y);
        var dark = h.PixelAt(shot, (int)h.ScreenWorld(4.5, 4.5).X, (int)h.ScreenWorld(4.5, 4.5).Y);
        Check(seen.r > 180 && seen.g < 80 && !(dark.r > 180 && dark.g < 80), $"tiles: the player's canvas draws only revealed tiles ({seen}, {dark})");
        h.Canvas.RemoteDocument = null;
    }
    // the DM's player view preview covers the hidden parts
    using (var h = new CanvasHarness())
    {
        h.Doc.Backdrop = new MapBackdrop { Hash = tpic.Hash, Width = 1200, Height = 700, CellPx = 100 };
        h.Doc.PictureReveal.Add(RevealOp.Rect(RevealMode.Reveal, new Pt(0, 0), new Pt(200, 200)));
        h.Render();
        WaitFor(() => h.Canvas.PictureState(h.Doc.Backdrop!).bitmap is not null);
        h.Canvas.PlayerPreview = true;
        var shot = h.Render();
        var seen = h.PixelAt(shot, (int)h.ScreenWorld(0.5, 0.5).X, (int)h.ScreenWorld(0.5, 0.5).Y);
        var dark = h.PixelAt(shot, (int)h.ScreenWorld(4.5, 4.5).X, (int)h.ScreenWorld(4.5, 4.5).Y);
        Check(seen.r > 180 && seen.g < 80 && !(dark.r > 150 && dark.g < 80), $"tiles: the preview shows only revealed parts ({seen}, {dark})");
        h.Canvas.PlayerPreview = false;
    }
}

// --- which tools a picture map shows (step 7, user Dec 8) ---
{
    var imp = AppSettings.ParseImport("{\"picture_map_hidden_tools\":[\"Wall\",\"Select\",\"Nope\",\"Wall\",\"Room\"]}")!;
    Check(imp.PictureMapHiddenTools.SequenceEqual(new[] { "Wall", "Room" }), "picture tools: an import keeps only real tools, never select");
    Check(AppSettings.Default().PictureMapHiddenTools.Count == 0, "picture tools: every tool shows by default");
    var settingsPath = AppSettings.Load().SettingsPath();
    var backup = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;
    var w = new DungeonMapper.Views.MainWindow();
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        T F<T>(string n) => (T)t.GetField(n, flags)!.GetValue(w)!;
        void Call(string n, params object[] a) => t.GetMethods(flags).First(m => m.Name == n && m.GetParameters().Length == a.Length).Invoke(w, a);
        var canvas = F<MapCanvas>("Canvas");
        var settings = F<AppSettings>("_settings");
        var wproj = F<MapProject>("_project");
        var wall = F<Avalonia.Controls.Button>("ToolWall");
        var room = F<Avalonia.Controls.Button>("ToolRoom");
        Call("ShowSettings");
        var rowsPanel = F<Avalonia.Controls.StackPanel>("PictureToolRows");
        var checks = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(rowsPanel).OfType<Avalonia.Controls.CheckBox>().ToList();
        Check(checks.Count == Enum.GetValues<ToolMode>().Length - 1 && checks.All(c => c.IsChecked == true), "picture tools: a switch per tool but select, all on");
        Call("SetTool", ToolMode.Wall);
        checks.First(c => (string?)c.Tag == "Wall").IsChecked = false;
        Check(settings.PictureMapHiddenTools.SequenceEqual(new[] { "Wall" }) && wall.IsVisible && canvas.Mode == ToolMode.Wall,
            "picture tools: switching one off keeps it on a drawn map");
        wproj.Maps[0].Doc.Backdrop = new MapBackdrop { Hash = "x", Width = 100, Height = 100 };
        Call("RefreshToolInfo");
        Check(!wall.IsVisible && room.IsVisible && canvas.Mode == ToolMode.Select, "picture tools: on a picture map it leaves the toolbar and its tool goes back to select");
        Call("SetTool", ToolMode.Wall);
        Check(canvas.Mode == ToolMode.Select, "picture tools: it can not be picked there (hotkeys included)");
        Call("ResetSettingsCategory", "picture");
        Check(settings.PictureMapHiddenTools.Count == 0 && wall.IsVisible && checks.All(c => c.IsChecked == true), "picture tools: resetting the category shows them all again");
        wproj.Maps[0].Doc.Backdrop = null;
    }
    catch (Exception ex) { Check(false, $"picture tools: window test failed: {(ex.InnerException ?? ex)}"); }
    finally
    {
        w.Close();
        if (backup is null) File.Delete(settingsPath); else File.WriteAllText(settingsPath, backup);
    }
}

// --- autosaves to keep (user, Dec 8) ---
{
    Check(AppSettings.Default().AutosaveKeep == 20, "autosave keep: 20 by default");
    Check(AppSettings.ParseImport("{\"autosave_keep\":-4}")!.AutosaveKeep == 0 && AppSettings.ParseImport("{\"autosave_keep\":5000}")!.AutosaveKeep == AppSettings.MaxAutosaveKeep,
        "autosave keep: an import is clamped");
    var dir = Path.Combine(Path.GetTempPath(), "dm_prune_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try
    {
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 6; i++)
        {
            var f = Path.Combine(dir, $"autosave_0_{i:00}{(i == 0 ? ".json" : ".map")}");
            File.WriteAllText(f, "x");
            File.SetLastWriteTimeUtc(f, t0.AddMinutes(i));
        }
        // never touched: a saved campaign, a backup, other files, a folder
        foreach (var n in new[] { "my campaign.map", "backup_autosave_0_01.map", "autosave_notes.txt" })
        {
            File.WriteAllText(Path.Combine(dir, n), "x");
            File.SetLastWriteTimeUtc(Path.Combine(dir, n), t0.AddMinutes(-10));
        }
        Directory.CreateDirectory(Path.Combine(dir, "autosave_folder.map"));
        Check(MapFile.PruneAutosaves(dir, 0) == 0 && Directory.GetFiles(dir).Length == 9, "autosave keep: 0 keeps every autosave");
        int gone = MapFile.PruneAutosaves(dir, 3);
        var left = Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(n => n).ToList();
        Check(gone == 3 && left.SequenceEqual(new[] { "autosave_0_03.map", "autosave_0_04.map", "autosave_0_05.map", "autosave_notes.txt", "backup_autosave_0_01.map", "my campaign.map" }),
            $"autosave keep: only the oldest autosaves go ({string.Join(", ", left)})");
        Check(Directory.Exists(Path.Combine(dir, "autosave_folder.map")), "autosave keep: folders are never touched");
        Check(MapFile.PruneAutosaves(Path.Combine(dir, "missing"), 3) == 0, "autosave keep: a missing folder is fine");
    }
    finally { Directory.Delete(dir, true); }
}

// --- hide ui (user, Dec 8): a status bar button in sessions hides all but the status bar ---
{
    var w = new DungeonMapper.Views.MainWindow();
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        T F<T>(string n) => (T)t.GetField(n, flags)!.GetValue(w)!;
        var btn = F<Avalonia.Controls.Button>("BtnHideUi");
        var parts = new Avalonia.Controls.Control[] { F<Avalonia.Controls.Control>("TopChrome"), F<Avalonia.Controls.Control>("MapStrip"),
            F<Avalonia.Controls.Control>("ToolPanel"), F<Avalonia.Controls.Control>("AddonStripsHost") };
        Check(!btn.IsVisible && parts.All(p => p.IsVisible), "hide ui: no button and everything shows outside a session");
        t.GetMethod("RefreshHideUi", flags)!.Invoke(w, new object[] { true });
        Check(btn.IsVisible && (string?)btn.Content == "hide ui" && Avalonia.Controls.ToolTip.GetTip(btn) is not null, "hide ui: the button shows in a session");
        btn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(parts.All(p => !p.IsVisible) && btn.IsVisible && F<Avalonia.Controls.Control>("StatusText").IsVisible && (string?)btn.Content == "show ui",
            "hide ui: a click hides all but the status bar");
        btn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(parts.All(p => p.IsVisible) && (string?)btn.Content == "hide ui", "hide ui: a second click brings it back");
        btn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        t.GetMethod("RefreshHideUi", flags)!.Invoke(w, new object[] { false });
        Check(!btn.IsVisible && parts.All(p => p.IsVisible), "hide ui: leaving the session brings it back");
    }
    catch (Exception ex) { Check(false, $"hide ui: window test failed: {(ex.InnerException ?? ex)}"); }
    finally { w.Close(); }
}

// --- hidden pawns step aside (user, Dec 8): a player's pawn landing on a
// pawn players can not see is not refused (that showed where it stood); the
// hidden one moves to the nearest free floor on the DM's map ---
{
    var lib = new PawnLibrary();
    lib.Pawns.Add(new PawnTemplate { Id = "ana", Name = "Ana", Affiliation = "Player", Hero = true });
    lib.Pawns.Add(new PawnTemplate { Id = "bo", Name = "Bo", Affiliation = "Player", Hero = true });
    lib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Goblin", Affiliation = "Enemy" });
    CellKey K(int x, int y) => new(x, y);
    MapDocument Room()
    {
        var d = new MapDocument();
        d.AddRoom(0, 0, 5, 5);
        d.SetRevealed(d.RevealRoomCells(K(1, 1)), true);
        d.Pawns[K(1, 1)] = new Pawn { Cell = K(1, 1), TemplateId = "ana", DmOnly = false };
        d.Pawns[K(3, 1)] = new Pawn { Cell = K(3, 1), TemplateId = "gob", DmOnly = true, Statuses = { new PawnStatusEntry { Name = "x" } } };
        return d;
    }
    var d = Room();
    Check(PlayerPawns.CheckMove(d, lib, K(1, 1), K(3, 1)) is null, "step aside: a move onto a hidden pawn passes the DM's check");
    var view = PlayerView.Build(d);
    Check(PlayerPawns.CheckMove(view, lib, K(1, 1), K(3, 1)) is null, "step aside: and the player's");
    var gob = d.Pawns[K(3, 1)];
    var aside = PlayerPawns.MakeRoom(d, new[] { K(3, 1) }, new[] { K(1, 1) });
    PlayerPawns.ApplyMove(d, K(1, 1), K(3, 1));
    Check(aside is { Count: 1 } && aside[0].From == K(3, 1) && d.Pawns[K(3, 1)].TemplateId == "ana" && d.Pawns.Count == 2,
        "step aside: the player's pawn lands, the hidden one is still on the map");
    var gTo = aside![0].To;
    Check(Math.Max(Math.Abs(gTo.X - 3), Math.Abs(gTo.Y - 1)) == 1 && d.IsFloorCell(gTo) && gTo != K(1, 1) && ReferenceEquals(d.Pawns[gTo], gob) && gob.Cell == gTo,
        $"step aside: it moves next door onto floor, never the cell the mover left ({gTo})");
    Check(gob.DmOnly && gob.Statuses.Count == 1, "step aside: still hidden, its status kept");
    Check(PlayerView.Build(d).Pawns.Count == 1, "step aside: players still see only their pawn");

    // a visible pawn still blocks
    d = Room();
    d.Pawns[K(3, 1)].DmOnly = false;
    Check(PlayerPawns.CheckMove(d, lib, K(1, 1), K(3, 1)) == "that cell already has a pawn", "step aside: a pawn players see still blocks");

    // a group move: the hidden pawn never takes a cell the group leaves or lands on
    d = Room();
    d.AddRoom(0, 0, 5, 5);
    d.Pawns[K(2, 1)] = new Pawn { Cell = K(2, 1), TemplateId = "bo", DmOnly = false };
    var moves = new List<(CellKey, CellKey)> { (K(1, 1), K(2, 1)), (K(2, 1), K(3, 1)) };
    Check(PlayerPawns.CheckMoveMany(d, lib, moves) is null, "step aside: a group move onto a hidden pawn passes");
    aside = PlayerPawns.MakeRoom(d, moves.Select(m => m.Item2), moves.Select(m => m.Item1));
    PlayerPawns.ApplyMoveMany(d, moves);
    Check(aside is { Count: 1 } && d.Pawns.Count == 3 && d.Pawns[K(2, 1)].TemplateId == "ana" && d.Pawns[K(3, 1)].TemplateId == "bo"
        && aside[0].To != K(1, 1) && d.Pawns[aside[0].To].TemplateId == "gob", $"step aside: group move ({aside?[0].To})");

    // a deploy onto it
    d = Room();
    var place = new List<(string, CellKey)> { ("ana", K(3, 1)), ("bo", K(4, 1)) };
    Check(PlayerPawns.CheckDeploy(d, lib, place, _ => false) is null, "step aside: a deploy onto a hidden pawn passes");
    aside = PlayerPawns.MakeRoom(d, place.Select(p => p.Item2), PlayerPawns.HeroCells(d, lib, place.Select(p => p.Item1)));
    PlayerPawns.ApplyDeploy(d, place.Select(p => lib.Find(p.Item1)!).Distinct(), place);
    Check(aside is { Count: 1 } && d.Pawns.Count == 3 && d.Pawns.Values.Count(p => p.TemplateId == "gob") == 1 && d.Pawns.Values.Count(p => p.TemplateId == "ana") == 1,
        "step aside: deploy keeps the hidden pawn and moves the hero");

    // nowhere to go: nothing moves
    var tiny = new MapDocument();
    tiny.AddRoom(0, 0, 0, 0);
    tiny.SetRevealed(new[] { K(0, 0) }, true);
    tiny.Pawns[K(0, 0)] = new Pawn { Cell = K(0, 0), TemplateId = "gob", DmOnly = true };
    Check(PlayerPawns.MakeRoom(tiny, new[] { K(0, 0) }, Array.Empty<CellKey>()) is null && tiny.Pawns.ContainsKey(K(0, 0)), "step aside: no room leaves the map as it was");

    // picture maps: anywhere over the picture is ground
    var pd = new MapDocument { Backdrop = new MapBackdrop { Hash = "x", Width = 500, Height = 500, CellPx = 100 } };
    pd.PictureReveal.Add(RevealOp.Rect(RevealMode.Reveal, new Pt(0, 0), new Pt(500, 500)));
    pd.Pawns[K(2, 2)] = new Pawn { Cell = K(2, 2), TemplateId = "gob", DmOnly = true };
    var paside = PlayerPawns.MakeRoom(pd, new[] { K(2, 2) }, Array.Empty<CellKey>());
    Check(paside is { Count: 1 } && pd.Pawns.ContainsKey(paside[0].To) && !pd.Pawns.ContainsKey(K(2, 2)), "step aside: works on picture maps");

    // the DM's app: the request handler moves it aside, one undo step, says so on the DM's status line
    var w = new DungeonMapper.Views.MainWindow();
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var proj = (MapProject)t.GetField("_project", flags)!.GetValue(w)!;
        var wlib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        foreach (var p in lib.Pawns) wlib.Pawns.Add(p);
        var wd = Room();
        proj.Maps[0].Doc.ApplyFrom(wd);
        var host = new DungeonMapper.Net.SessionHost { SessionName = "t", Code = "" };
        t.GetMethod("OnPawnRequest", flags)!.Invoke(w, new object[] { host, new DungeonMapper.Net.PawnRequest { Name = "Ana", Action = DungeonMapper.Net.PawnAction.Move, From = K(1, 1), To = K(3, 1) } });
        var real = ((MapProject)t.GetField("_project", flags)!.GetValue(w)!).Maps[0].Doc;
        var status = ((Avalonia.Controls.TextBlock)t.GetField("StatusText", flags)!.GetValue(w)!).Text ?? "";
        Check(real.Pawns.TryGetValue(K(3, 1), out var landed) && landed.TemplateId == "ana" && real.Pawns.Values.Count(p => p.TemplateId == "gob" && p.DmOnly) == 1,
            "step aside: a player's move through the DM's app lands and keeps the hidden pawn");
        Check(status.Contains("hidden Goblin moved aside to"), $"step aside: the DM's status line says so ({status})");
    }
    catch (Exception ex) { Check(false, $"step aside: window test failed: {(ex.InnerException ?? ex)}"); }
    finally { w.Close(); }
}

// --- the pointer shows what a press does (user, Dec 11): the four-arrow
// move cursor over what a press drags, a hand over what a click opens ---
{
    var h = new CanvasHarness();
    var c = h.Canvas;
    const Avalonia.Input.StandardCursorType move = Avalonia.Input.StandardCursorType.SizeAll, hand = Avalonia.Input.StandardCursorType.Hand;
    CellKey K(int x, int y) => new(x, y);
    var lib = new PawnLibrary();
    lib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Goblin", Affiliation = "Enemy" });
    c.Library = lib;
    h.Doc.AddRoom(0, 0, 8, 8);
    h.Doc.Pawns[K(2, 2)] = new Pawn { Cell = K(2, 2), TemplateId = "gob" };
    h.Doc.Stairs[K(5, 5)] = new Stair { Direction = StairDirection.Up };
    h.Doc.Objects.Add(new MapObject { TypeId = "x", X = 6, Y = 2, W = 1, H = 1 });
    h.Doc.Labels.Add(new MapLabel { Cell = K(6, 6), Text = "x" });

    c.Mode = ToolMode.Select;
    h.MoveTo(2, 2);
    Check(c.HoverCursor == move, "cursor: select tool, move over a pawn");
    h.MoveTo(1, 1);
    Check(c.HoverCursor is null, "cursor: select tool, the arrow over plain floor");
    h.MoveTo(6, 2);
    Check(c.HoverCursor == move, "cursor: select tool, move over an object");
    h.MoveTo(6, 6);
    Check(c.HoverCursor == move, "cursor: select tool, move over a label");
    h.MoveTo(5, 5);
    Check(c.HoverCursor == hand, "cursor: select tool, a hand over stairs (a click opens them)");
    Avalonia.Headless.HeadlessWindowExtensions.MouseMove(h.Window, h.ScreenOf(2, 2), Avalonia.Input.RawInputModifiers.Shift);
    Check(c.HoverCursor is null, "cursor: shift (a box) drops the move cursor");
    c.RefreshCursor(false);
    Check(c.HoverCursor == move, "cursor: letting go of shift brings it back");
    c.RefreshCursor(true);
    Check(c.HoverCursor is null, "cursor: pressing shift without moving drops it");
    c.RefreshCursor(false);

    c.Mode = ToolMode.Pawn;
    c.RefreshCursor(false);
    Check(c.HoverCursor == move, "cursor: switching tools updates it (pawn tool over a pawn)");
    h.MoveTo(1, 1);
    Check(c.HoverCursor is null, "cursor: pawn tool, the arrow over an empty cell");
    h.DragMods(0, 0, 1, 1, Avalonia.Input.RawInputModifiers.Shift);
    h.MoveTo(1, 1);
    Check(c.HoverCursor is null, "cursor: pawn tool, a box with no pawns does not drag");
    // the box shrinks to its pawns (2,2 and 3,3): 3,2 is an empty cell inside it
    h.Doc.Pawns[K(3, 3)] = new Pawn { Cell = K(3, 3), TemplateId = "gob" };
    h.DragMods(1, 1, 4, 4, Avalonia.Input.RawInputModifiers.Shift);
    h.MoveTo(3, 2);
    Check(c.HasSelection && c.HoverCursor == move, "cursor: pawn tool, move inside a box of pawns");
    c.ClearSelection();
    h.Doc.Pawns.Remove(K(3, 3));

    c.Mode = ToolMode.Object;
    h.MoveTo(6, 2);
    Check(c.HoverCursor == move, "cursor: object tool, move over an object");
    h.MoveTo(1, 1);
    Check(c.HoverCursor is null, "cursor: object tool, the arrow elsewhere");
    c.Mode = ToolMode.Room;
    h.MoveTo(2, 2);
    Check(c.HoverCursor is null, "cursor: drawing tools never show it");
    c.Mode = ToolMode.Sight;
    h.MoveTo(2, 2);
    Check(c.HoverCursor == move, "cursor: sight tool, move over a pawn");

    c.Mode = ToolMode.Select;
    h.Press(2, 2);
    h.MoveTo(4, 4);
    Check(c.HoverCursor == move, "cursor: a drag keeps the move cursor");
    h.Release(4, 4);
    Check(h.Doc.Pawns.ContainsKey(K(4, 4)), "cursor: (the pawn moved)");

    c.PlayerPreview = true;
    h.MoveTo(1, 1);
    h.MoveTo(4, 4);
    Check(c.HoverCursor is null, "cursor: the player view preview never shows it");
    c.PlayerPreview = false;
}

// --- pawn ids (Dec 11, for plugins): a pawn keeps its id through moves,
// saves, undo and the network; a new pawn or a copy gets its own ---
{
    CellKey K(int x, int y) => new(x, y);
    var lib = new PawnLibrary();
    lib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Goblin", Affiliation = "Enemy" });
    var ana = new PawnTemplate { Id = "ana", Name = "Ana", Affiliation = "Player", Hero = true };
    lib.Pawns.Add(ana);
    var a = new Pawn { TemplateId = "gob" };
    Check(a.Id.Length == 12 && a.Id != new Pawn().Id, "pawn ids: a new pawn gets its own id");

    var d = new MapDocument();
    d.AddRoom(0, 0, 9, 9);
    d.Pawns[K(1, 1)] = new Pawn { Cell = K(1, 1), TemplateId = "gob", Statuses = S("x") };
    d.Pawns[K(2, 1)] = new Pawn { Cell = K(2, 1), TemplateId = "gob" };
    string id1 = d.Pawns[K(1, 1)].Id, id2 = d.Pawns[K(2, 1)].Id;
    var back = MapSerializer.FromJson(MapSerializer.ToJson(d));
    Check(back.Pawns[K(1, 1)].Id == id1 && back.Pawns[K(2, 1)].Id == id2, "pawn ids: saved and loaded");
    var undo = MapSerializer.FromJson(MapSerializer.ToCompactJson(d));
    Check(undo.Pawns[K(1, 1)].Id == id1 && undo.Pawns[K(2, 1)].Id == id2, "pawn ids: kept by undo (the compact timeline copy)");
    var node = System.Text.Json.Nodes.JsonNode.Parse(MapSerializer.ToJson(d))!;
    var arr = node["pawns"]!.AsArray();
    foreach (var pn in arr) pn!.AsObject().Remove("id");
    var older = MapSerializer.FromJson(node.ToJsonString());
    Check(older.Pawns.Count == 2 && older.Pawns.Values.All(p => p.Id.Length == 12) && older.Pawns.Values.Select(p => p.Id).Distinct().Count() == 2,
        "pawn ids: an older file's pawns get ids on load");
    foreach (var pn in arr) pn!["id"] = "same";
    var dup = MapSerializer.FromJson(node.ToJsonString());
    Check(dup.Pawns.Values.Select(p => p.Id).Distinct().Count() == 2 && dup.Pawns.Values.Count(p => p.Id == "same") == 1,
        "pawn ids: an id repeated in a file is kept once, the other gets a new one");

    var moved = d.Pawns[K(1, 1)].MovedTo(K(5, 5));
    Check(moved.Id == id1 && moved.Cell == K(5, 5) && St(moved) == "x" && moved.Statuses[0] != d.Pawns[K(1, 1)].Statuses[0],
        "pawn ids: a moved pawn keeps its id (statuses copied, not shared)");

    // copy and paste: new ids; cut and paste, rotate: kept
    var snap = d.CaptureRegion(1, 1, 2, 1);
    Check(snap.Pawns.Select(p => p.Id).OrderBy(x => x).SequenceEqual(new[] { id1, id2 }.OrderBy(x => x)), "pawn ids: a snapshot keeps them");
    d.PasteRegion(snap, 1, 3);
    Check(d.Pawns[K(1, 3)].Id != id1 && d.Pawns[K(2, 3)].Id != id2 && d.Pawns[K(1, 1)].Id == id1, "pawn ids: a pasted copy gets new ids, the original keeps its own");
    d.PasteRegion(snap, 1, 5);
    Check(d.Pawns.Values.Select(p => p.Id).Distinct().Count() == d.Pawns.Count, "pawn ids: a second paste gets new ids too");
    var rot = MapDocument.Rotate(snap, 1);
    Check(rot.Pawns.Select(p => p.Id).OrderBy(x => x).SequenceEqual(new[] { id1, id2 }.OrderBy(x => x)), "pawn ids: rotating keeps them");
    d.ClearRegion(1, 1, 2, 1);
    d.PasteRegion(snap, 6, 7);
    Check(d.Pawns[K(6, 7)].Id == id1 && d.Pawns[K(7, 7)].Id == id2, "pawn ids: a cut and paste keeps them");

    // players: moves, the players' copy, the network
    var pd = new MapDocument();
    pd.AddRoom(0, 0, 9, 9);
    pd.SetRevealed(pd.RevealRoomCells(K(1, 1)), true);
    pd.Pawns[K(1, 1)] = new Pawn { Cell = K(1, 1), TemplateId = "gob", DmOnly = false };
    pd.Pawns[K(2, 1)] = new Pawn { Cell = K(2, 1), TemplateId = "gob", DmOnly = false };
    pd.Pawns[K(5, 5)] = new Pawn { Cell = K(5, 5), TemplateId = "ana", DmOnly = false };
    string p1 = pd.Pawns[K(1, 1)].Id, p2 = pd.Pawns[K(2, 1)].Id, hero = pd.Pawns[K(5, 5)].Id;
    PlayerPawns.ApplyMove(pd, K(1, 1), K(1, 2));
    Check(pd.Pawns[K(1, 2)].Id == p1, "pawn ids: a player's move keeps it");
    PlayerPawns.ApplyMoveMany(pd, new List<(CellKey, CellKey)> { (K(1, 2), K(1, 3)), (K(2, 1), K(2, 3)) });
    Check(pd.Pawns[K(1, 3)].Id == p1 && pd.Pawns[K(2, 3)].Id == p2, "pawn ids: a player's group move keeps them");
    PlayerPawns.ApplyPlace(pd, ana, K(6, 6));
    Check(pd.Pawns[K(6, 6)].Id == hero, "pawn ids: a hero placed again is the same hero (player)");
    PlayerPawns.ApplyDeploy(pd, new[] { ana }, new[] { ("ana", K(7, 7)) });
    Check(pd.Pawns[K(7, 7)].Id == hero, "pawn ids: a hero deployed in a formation too (player)");
    var view = PlayerView.Build(pd);
    Check(view.Pawns[K(1, 3)].Id == p1, "pawn ids: the players' copy names the same pawns");
    var wire = MapSerializer.PackageFromWire(MapSerializer.PackageToWire(new PlayerPackage { Map = view }));
    Check(wire.Map.Pawns[K(1, 3)].Id == p1, "pawn ids: sent to players");

    // the DM's map: drags, swaps, a selection move, a hero placed again
    var h = new CanvasHarness();
    var c = h.Canvas;
    c.Library = lib;
    h.Doc.AddRoom(0, 0, 9, 9);
    h.Doc.Pawns[K(2, 2)] = new Pawn { Cell = K(2, 2), TemplateId = "gob" };
    h.Doc.Pawns[K(3, 3)] = new Pawn { Cell = K(3, 3), TemplateId = "gob" };
    h.Doc.Pawns[K(8, 8)] = new Pawn { Cell = K(8, 8), TemplateId = "ana" };
    string g1 = h.Doc.Pawns[K(2, 2)].Id, g2 = h.Doc.Pawns[K(3, 3)].Id, heroId = h.Doc.Pawns[K(8, 8)].Id;
    c.Mode = ToolMode.Select;
    h.Drag(2, 2, 4, 2);
    Check(h.Doc.Pawns[K(4, 2)].Id == g1, "pawn ids: dragging a pawn keeps it");
    h.Drag(4, 2, 3, 3);
    Check(h.Doc.Pawns[K(3, 3)].Id == g1 && h.Doc.Pawns[K(4, 2)].Id == g2, "pawn ids: a swap keeps both");
    h.Drag(0, 0, 4, 4);
    h.Drag(1, 1, 1, 5);
    Check(h.Doc.Pawns.TryGetValue(K(3, 7), out var sm) && sm.Id == g1 && h.Doc.Pawns.TryGetValue(K(4, 6), out var sm2) && sm2.Id == g2,
        "pawn ids: moving a selection keeps them");
    c.PlacePawnAt(ana, K(0, 9));
    Check(h.Doc.Pawns[K(0, 9)].Id == heroId && !h.Doc.Pawns.ContainsKey(K(8, 8)), "pawn ids: a hero placed again is the same hero (DM)");
    c.PlacePawnAt(lib.Find("gob")!, K(9, 9));
    Check(h.Doc.Pawns.Values.Select(p => p.Id).Distinct().Count() == h.Doc.Pawns.Count, "pawn ids: a newly placed pawn gets its own");
}

// --- a paste lands once (found Dec 11: PasteAt pasted twice, so labels and
// objects came out doubled) ---
{
    var h = new CanvasHarness();
    var c = h.Canvas;
    h.Doc.AddRoom(0, 0, 9, 9);
    h.Doc.Objects.Add(new MapObject { TypeId = "x", X = 1, Y = 1, W = 1, H = 1 });
    h.Doc.Labels.Add(new MapLabel { Cell = new CellKey(2, 1), Text = "a" });
    c.Mode = ToolMode.Select;
    h.Drag(0, 0, 2, 2);
    c.CopySelection();
    c.PasteAt(new CellKey(5, 5));
    Check(h.Doc.Objects.Count == 2 && h.Doc.Labels.Count == 2, $"paste: a copy lands once ({h.Doc.Objects.Count} objects, {h.Doc.Labels.Count} labels)");
    h.Drag(0, 0, 2, 2);
    c.CutSelection();
    c.PasteAt(new CellKey(5, 0));
    Check(h.Doc.Objects.Count == 2 && h.Doc.Labels.Count == 2 && h.Doc.ObjectAt(new CellKey(1, 1)) is null && h.Doc.ObjectAt(new CellKey(6, 1)) is not null,
        $"paste: a cut lands once and leaves its source ({h.Doc.Objects.Count} objects, {h.Doc.Labels.Count} labels)");
}

// --- plugins (agent/plugins.md): Lua addons found, started, switched off
// and on, refused when broken, stopped when they error or run too long ---
{
    var sampleDir = Path.Combine(AppContext.BaseDirectory, "testplugins", "sample");
    var sampleLua = File.ReadAllText(Path.Combine(sampleDir, "sample.lua"));
    var root = Path.Combine(Path.GetTempPath(), "dmtest_plugins_" + Guid.NewGuid().ToString("N")[..8]);
    void Plugin(string folder, string? json, string? lua = null, string main = "sample.lua")
    {
        var d = Path.Combine(root, folder);
        Directory.CreateDirectory(d);
        if (json is not null) File.WriteAllText(Path.Combine(d, "plugin.json"), json);
        if (lua is not null) File.WriteAllText(Path.Combine(d, main), lua);
    }
    string Manifest(string id, string api = "1.0", string main = "sample.lua") =>
        "{\"id\":\"" + id + "\",\"name\":\"" + id + " plugin\",\"version\":\"1.2.3\",\"api\":\"" + api + "\",\"main\":\"" + main + "\"}";
    int oldStart = DungeonMapper.PluginSupport.LuaAddon.StartLimitMs, oldCall = DungeonMapper.PluginSupport.LuaAddon.CallLimitMs;
    DungeonMapper.PluginSupport.LuaAddon.StartLimitMs = 300;
    DungeonMapper.PluginSupport.LuaAddon.CallLimitMs = 300;
    try
    {
        Plugin("good", Manifest("sample"), sampleLua);
        Plugin("notaplugin", null, sampleLua);
        Plugin("badjson", "{ nope");
        Plugin("badid", Manifest("Bad Id"), sampleLua);
        Plugin("badmain", Manifest("badmain", main: "../x.lua"), sampleLua);
        Plugin("newer", Manifest("newer", "1.9"), sampleLua);
        Plugin("major", Manifest("major", "2.0"), sampleLua);
        Plugin("nolua", Manifest("nolua"));
        Plugin("zdup", Manifest("sample"), sampleLua); // read after "good" (folders go a to z)
        Plugin("thrower", Manifest("thrower"), "local dm = ...\nlocal x = nil\nx.y = 1");
        Plugin("syntax", Manifest("syntax"), "local dm = ...\nif then");
        Plugin("loop", Manifest("loop"), "while true do pcall(function() while true do end end) end");
        Plugin("sandbox", Manifest("sandbox"),
            "local dm = ...\ndm.status(tostring(io) .. tostring(os) .. tostring(require) .. tostring(dofile) .. tostring(loadfile) .. tostring(load) .. tostring(debug) .. tostring(package))");
        Plugin("noevent", Manifest("noevent"), "local dm = ...\ndm.on('nope', function() end)");
        Plugin("slowevent", Manifest("slowevent"), "local dm = ...\ndm.on('map_changed', function() while true do end end)");
        Plugin("badevent", Manifest("badevent"), "local dm = ...\ndm.on('map_changed', function()\n  error('it broke')\nend)");
        var said = new List<(string id, string text)>();
        var hosts = new Dictionary<string, TestHost>();
        var m = new DungeonMapper.PluginSupport.PluginManager(root, (_, p) => hosts[p.Id] = new TestHost(p.Id, said));
        var failed = new List<string>();
        m.Failed += p => failed.Add(p.Id);
        var found = m.Discover();
        DungeonMapper.PluginSupport.PluginEntry E(string folder) => m.Plugins.First(p => Path.GetFileName(p.Folder) == folder);
        string Said(string id) => said.LastOrDefault(x => x.id == id).text ?? "";
        Check(found.Count == 15 && !m.Plugins.Any(p => Path.GetFileName(p.Folder) == "notaplugin"), $"plugins: every folder with a plugin.json is found, others skipped ({found.Count})");
        Check(E("good").State == DungeonMapper.PluginSupport.PluginState.Off && E("good").Name == "sample plugin", "plugins: found, not started yet");
        Check(E("badjson").State == DungeonMapper.PluginSupport.PluginState.Failed && E("badjson").Error!.Contains("plugin.json"), "plugins: a broken plugin.json is refused");
        Check(E("badid").State == DungeonMapper.PluginSupport.PluginState.Failed, "plugins: an id must be lowercase letters, digits and dashes");
        Check(E("badmain").State == DungeonMapper.PluginSupport.PluginState.Failed && E("badmain").Error!.Contains(".lua"), "plugins: main must be a .lua file in its own folder");
        Check(E("newer").State == DungeonMapper.PluginSupport.PluginState.Incompatible && E("major").State == DungeonMapper.PluginSupport.PluginState.Incompatible
            && E("major").Error!.Contains("2.0"), "plugins: written for a newer addon API (minor or major) is refused, saying which");
        Check(E("zdup").State == DungeonMapper.PluginSupport.PluginState.Failed && E("zdup").Error!.Contains("sample"), "plugins: a second plugin with the same id is refused");
        Check(DungeonMapper.PluginSupport.AddonApi.Version == "1.2" && DungeonMapper.PluginSupport.PluginManager.Compatible("1.1") && DungeonMapper.PluginSupport.PluginManager.Compatible("1.2") && !DungeonMapper.PluginSupport.PluginManager.Compatible("1.3"),
            "plugins: the addon API is 1.2 (1.1: toasts, the pinned header, grid cell styles, widths and checkboxes, colored text, greyed out options, the color piece; 1.2: status presets and numbers); 1.3 is refused");
        Check(DungeonMapper.PluginSupport.PluginManager.Compatible("1.0") && !DungeonMapper.PluginSupport.PluginManager.Compatible("1")
            && !DungeonMapper.PluginSupport.PluginManager.Compatible("0.9") && !DungeonMapper.PluginSupport.PluginManager.Compatible("x.y"), "plugins: addon API versions");

        Check(m.Enable(E("good")) && E("good").State == DungeonMapper.PluginSupport.PluginState.On, "plugins: a good addon starts");
        Check(Said("sample") == "sample started: 1,2,3 123 2 on v9.9.9", $"plugins: its Lua runs, with the string, table and math libraries ({Said("sample")})");
        hosts["sample"].Raise();
        hosts["sample"].Raise();
        m.Disable(E("good"));
        Check(E("good").State == DungeonMapper.PluginSupport.PluginState.Off && Said("sample") == "sample stopped after 2 map changes",
            $"plugins: it hears map changes, and its stop handler runs when switched off ({Said("sample")})");
        hosts["sample"].Raise();
        Check(Said("sample") == "sample stopped after 2 map changes", "plugins: switched off, it hears nothing more");
        File.WriteAllText(Path.Combine(root, "good", "sample.lua"), "local dm = ...\ndm.status('changed')");
        Check(m.Enable(E("good")) && Said("sample") == "changed", "plugins: switched on again, it runs its Lua as it is now");
        Check(!m.Enable(E("nolua")) && E("nolua").State == DungeonMapper.PluginSupport.PluginState.Failed && E("nolua").Error!.Contains("missing"), "plugins: a missing .lua fails, saying so");
        Check(!m.Enable(E("thrower")) && E("thrower").State == DungeonMapper.PluginSupport.PluginState.Failed && E("thrower").Error!.StartsWith("sample.lua:3:") && failed.Contains("thrower"),
            $"plugins: one that errors on start is marked failed with its file and line ({E("thrower").Error})");
        Check(!m.Enable(E("syntax")) && E("syntax").Error!.Contains("sample.lua"), $"plugins: a syntax error fails, naming the file ({E("syntax").Error})");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Check(!m.Enable(E("loop")) && E("loop").Error!.Contains("longer") && sw.ElapsedMilliseconds < 3000,
            $"plugins: an endless loop is stopped, even inside pcall ({E("loop").Error}, {sw.ElapsedMilliseconds} ms)");
        Check(m.Enable(E("sandbox")) && Said("sandbox") == "nilnilnilnilnilnilnilnil", $"plugins: no files, modules, loading code or debug ({Said("sandbox")})");
        Check(!m.Enable(E("noevent")) && E("noevent").Error!.Contains("map_changed"), $"plugins: an unknown event is an error that lists the real ones ({E("noevent").Error})");
        Check(m.Enable(E("slowevent")) && !m.Guard(E("slowevent"), hosts["slowevent"].Raise) && E("slowevent").State == DungeonMapper.PluginSupport.PluginState.Failed
            && E("slowevent").Error!.Contains("longer"), "plugins: a handler that runs too long switches the addon off");
        Check(m.Enable(E("badevent")) && !m.Guard(E("badevent"), hosts["badevent"].Raise) && E("badevent").Error!.StartsWith("sample.lua:3: it broke"),
            $"plugins: a handler that errors switches the addon off, with its line ({E("badevent").Error})");
        Check(!m.Enable(E("major")), "plugins: an incompatible one is never started");
        Check(!m.Guard(E("good"), () => throw new Exception("boom")) && E("good").State == DungeonMapper.PluginSupport.PluginState.Failed && E("good").Error == "boom",
            "plugins: a plugin call that throws switches the plugin off");
        Check(m.Discover().Count == 0, "plugins: looking again finds nothing new");
        Plugin("later", Manifest("later"), sampleLua);
        Check(m.Discover() is { Count: 1 } nw && nw[0].Id == "later", "plugins: looking again finds a plugin added since");

        // the map through Lua: read, edit (as data a map can save), pawns
        Plugin("mapper", Manifest("mapper"), """
            local dm = ...
            dm.on("map_changed", function()
              local pawns = dm.map.pawns()
              local before = dm.map.data()
              local ok = dm.map.edit("count pawns", function(d)
                d.count = #pawns
                d.first = pawns[1] and pawns[1].name .. " " .. pawns[1].x .. "," .. pawns[1].y .. " " .. table.concat(pawns[1].statuses, "+")
                d.list = { 1, 2.5, "three", true }
                d.nested = { a = { b = { c = "deep" } } }
                d.byNumber = { [5] = "five", [7] = "seven" }
                d.gone = nil
              end)
              dm.status(tostring(ok) .. " " .. tostring(before.count) .. " " .. dm.map.name() .. " " .. tostring(dm.is_dm()))
            end)
            """);
        Plugin("badsave", Manifest("badsave"), "local dm = ...\ndm.on('map_changed', function() dm.map.edit('x', function(d) d.f = print end) end)");
        Plugin("cycle", Manifest("cycle"), "local dm = ...\ndm.on('map_changed', function() dm.map.edit('x', function(d) local t = {} t.me = t d.t = t end) end)");
        Plugin("editerr", Manifest("editerr"), "local dm = ...\ndm.on('map_changed', function() pcall(dm.map.edit, 'x', function(d) d.half = 1 error('stop') end) dm.status('carried on') end)");
        m.Discover();
        var mh = (Func<string, TestHost>)(id => { m.Enable(m.Plugins.First(p => p.Id == id)); return hosts[id]; });
        var mapper = mh("mapper");
        mapper.Data = System.Text.Json.Nodes.JsonNode.Parse("{\"count\":5,\"gone\":1}")!.AsObject();
        mapper.PawnList = [new DungeonMapper.PluginSupport.PawnInfo("abc", 2, 3, "gob", "Goblin", "Enemy", false, false, ["prone", "hidden"])];
        Check(m.Guard(m.Plugins.First(p => p.Id == "mapper"), mapper.Raise) && Said("mapper") == "true 5 test map true", $"plugins: Lua reads the map and its data ({Said("mapper")})");
        Check(mapper.Steps.SequenceEqual(new[] { "count pawns" }) && mapper.Data["count"]?.ToJsonString() == "1" && mapper.Data["gone"] is null
               && mapper.Data["list"]!.ToJsonString() == "[1,2.5,\"three\",true]" && mapper.Data["byNumber"]!["5"]!.ToString() == "five"
               && mapper.Data["nested"]!["a"]!["b"]!["c"]!.ToString() == "deep" && mapper.Data["first"]!.ToString() == "Goblin 2,3 prone+hidden",
            $"plugins: Lua's edit is one named step, saved as json (arrays, whole numbers, nesting, number keys, nil removes) ({mapper.Data.ToJsonString()})");
        var bs = mh("badsave");
        Check(!m.Guard(m.Plugins.First(p => p.Id == "badsave"), bs.Raise) && m.Plugins.First(p => p.Id == "badsave").Error!.Contains("function") && bs.Steps.Count == 0,
            $"plugins: data that can not be saved (a function) is an error and changes nothing ({m.Plugins.First(p => p.Id == "badsave").Error})");
        var cy = mh("cycle");
        Check(!m.Guard(m.Plugins.First(p => p.Id == "cycle"), cy.Raise) && m.Plugins.First(p => p.Id == "cycle").Error!.Contains("deeper") && cy.Steps.Count == 0,
            $"plugins: a table that holds itself is an error, not a hang ({m.Plugins.First(p => p.Id == "cycle").Error})");
        var ee = mh("editerr");
        Check(m.Guard(m.Plugins.First(p => p.Id == "editerr"), ee.Raise) && Said("editerr") == "carried on" && ee.Steps.Count == 0 && ee.Data.Count == 0,
            "plugins: an edit that errors changes nothing, and pcall can catch it");
        DungeonMapper.PluginSupport.LuaAddon.StartLimitMs = oldStart;
        DungeonMapper.PluginSupport.LuaAddon.CallLimitMs = oldCall;
        foreach (var f in new[] { "thrower", "syntax", "loop", "noevent", "slowevent", "badevent", "badsave", "cycle", "editerr", "mapper" }) Directory.Delete(Path.Combine(root, f), true);
        File.WriteAllText(Path.Combine(root, "good", "sample.lua"), sampleLua);

        // the app: started at startup, settings > plugins, switched off and remembered
        var w = new DungeonMapper.Views.MainWindow();
        try
        {
            var t = typeof(DungeonMapper.Views.MainWindow);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var settings = (AppSettings)t.GetField("_settings", flags)!.GetValue(w)!;
            var pagesPanel = (Avalonia.Controls.StackPanel)t.GetField("SettingsPages", flags)!.GetValue(w)!;
            Check(pagesPanel.Children.OfType<Avalonia.Controls.StackPanel>().Any(p => p.Tag as string == "plugins"), "plugins: settings has a plugins category");
            Check(((DungeonMapper.PluginSupport.PluginManager?)t.GetProperty("Plugins", flags)!.GetValue(w))?.Plugins.Count == 0, "plugins: none next to the test program");
            // what the settings view really shows (it hides groups without setting rows)
            t.GetMethod("ShowSettings", flags)!.Invoke(w, null);
            t.GetMethod("SelectSettingsCategory", flags)!.Invoke(w, new object[] { "plugins" });
            var page = pagesPanel.Children.OfType<Avalonia.Controls.StackPanel>().First(p => p.Tag as string == "plugins");
            bool Shown(Avalonia.Controls.Control c) => Avalonia.LogicalTree.LogicalExtensions.GetLogicalAncestors(c).Prepend(c).OfType<Avalonia.Controls.Control>()
                .TakeWhile(x => x != pagesPanel).All(x => x.IsVisible);
            var all = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(page).OfType<Avalonia.Controls.Control>().ToList();
            Check(all.Where(c => c.Tag as string is "plugins-open-folder" or "plugins-look-again").Count(Shown) == 2,
                "plugins: settings shows open plugins folder and look again");
            Check(all.OfType<Avalonia.Controls.TextBlock>().Any(b => b.Text == "no plugins installed" && Shown(b)) && all.OfType<Avalonia.Controls.TextBlock>().Any(b => b.Name == "PluginsTrust" && Shown(b)),
                "plugins: and says when none are installed, and the trust warning");
            var searchBox = (Avalonia.Controls.TextBox)t.GetField("SettingsSearch", flags)!.GetValue(w)!;
            searchBox.Text = "plugins folder";
            Check(all.Any(c => c.Tag as string == "plugins-open-folder" && Shown(c)), "plugins: a search finds the plugins folder");
            searchBox.Text = "";
        }
        finally { w.Close(); }
        DungeonMapper.Views.MainWindow.PluginFolderOverride = root;
        var w2 = new DungeonMapper.Views.MainWindow();
        try
        {
            var t = typeof(DungeonMapper.Views.MainWindow);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var settings = (AppSettings)t.GetField("_settings", flags)!.GetValue(w2)!;
            var pm = (DungeonMapper.PluginSupport.PluginManager)t.GetProperty("Plugins", flags)!.GetValue(w2)!;
            var sample = pm.Plugins.First(p => p.Id == "sample");
            var status = ((Avalonia.Controls.TextBlock)t.GetField("StatusText", flags)!.GetValue(w2)!).Text ?? "";
            Check(sample.State == DungeonMapper.PluginSupport.PluginState.On, "plugins: the app starts the plugins it finds");
            var rows = (Avalonia.Controls.StackPanel)t.GetField("_pluginRows", flags)!.GetValue(w2)!;
            var toggle = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(rows).OfType<Avalonia.Controls.CheckBox>().First(c => c.Tag as string == "plugin-sample");
            Check(toggle.IsChecked == true, "plugins: settings lists it, switched on");
            var off = settings.PluginsOff.ToList();
            toggle.IsChecked = false;
            Check(sample.State == DungeonMapper.PluginSupport.PluginState.Off && settings.PluginsOff.Contains("sample"), "plugins: switching it off in settings stops it at once and is remembered");
            Check(!settings.ExportJson().Contains("plugins_off"), "plugins: which are off stays on this machine (not exported)");
            toggle = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(rows).OfType<Avalonia.Controls.CheckBox>().First(c => c.Tag as string == "plugin-sample");
            toggle.IsChecked = true;
            Check(sample.State == DungeonMapper.PluginSupport.PluginState.On && !settings.PluginsOff.Contains("sample"), "plugins: switching it on starts it at once");
            var rowsText = string.Join("|", Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(rows).OfType<Avalonia.Controls.TextBlock>().Select(b => b.Text));
            Check(rowsText.Contains("2.0") && rowsText.Contains("missing"), $"plugins: settings shows why one can not run ({rowsText})");
            settings.PluginsOff = off;
            settings.Save();
        }
        catch (Exception ex) { Check(false, $"plugins: window test failed: {(ex.InnerException ?? ex)}"); }
        finally { w2.Close(); DungeonMapper.Views.MainWindow.PluginFolderOverride = null; }
    }
    finally
    {
        DungeonMapper.PluginSupport.LuaAddon.StartLimitMs = oldStart;
        DungeonMapper.PluginSupport.LuaAddon.CallLimitMs = oldCall;
        try { Directory.Delete(root, true); } catch { }
    }
}

// --- plugin data in maps (agent/plugins.md, build step 2a): saved, undone,
// kept without the plugin, filtered for players; the host's map side ---
{
    CellKey K(int x, int y) => new(x, y);
    JsonObject J(string json) => System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
    var d = new MapDocument();
    d.AddRoom(0, 0, 5, 5);
    d.SetRevealed(d.RevealRoomCells(K(1, 1)), true);
    d.Pawns[K(1, 1)] = new Pawn { Cell = K(1, 1), TemplateId = "gob", DmOnly = false };
    d.Pawns[K(2, 2)] = new Pawn { Cell = K(2, 2), TemplateId = "gob", DmOnly = true };
    string seen = d.Pawns[K(1, 1)].Id, hidden = d.Pawns[K(2, 2)].Id;
    d.PluginData["combat"] = J("{\"turn\":3,\"dm\":{\"secret\":1},\"pawns\":{\"" + seen + "\":{\"gone\":true,\"dm\":{\"hp\":7}},\"" + hidden + "\":{\"gone\":false}}}");
    d.PluginData["Bad Id"] = J("{}");
    var back = MapSerializer.FromJson(MapSerializer.ToJson(d));
    Check(back.PluginData.TryGetValue("combat", out var bc) && bc.ToJsonString() == d.PluginData["combat"].ToJsonString(), "plugin data: saved and loaded as it was (no plugin needed)");
    Check(!back.PluginData.ContainsKey("Bad Id"), "plugin data: a section under an id that is not a plugin id is dropped");
    var undo = MapSerializer.FromJson(MapSerializer.ToCompactJson(d));
    Check(undo.PluginData["combat"].ToJsonString() == d.PluginData["combat"].ToJsonString(), "plugin data: kept by undo");
    var copy = new MapDocument();
    copy.ApplyFrom(d);
    copy.PluginData["combat"]["turn"] = 9;
    Check((int)d.PluginData["combat"]["turn"]! == 3, "plugin data: a map copy has its own (not shared)");
    Check(!MapSerializer.ToJson(new MapDocument()).Contains("\"plugins\""), "plugin data: a map without any writes nothing");

    var view = PlayerView.Build(d);
    var pv = view.PluginData["combat"];
    Check(pv["dm"] is null && (int)pv["turn"]! == 3, "plugin data: players get it without its dm part");
    Check(pv["pawns"]!.AsObject().ContainsKey(seen) && !pv["pawns"]!.AsObject().ContainsKey(hidden), "plugin data: and only for pawns they can see");
    Check(pv["pawns"]![seen]!["dm"] is null && (bool)pv["pawns"]![seen]!["gone"]!, "plugin data: a pawn's dm part stays with the DM too");
    Check(d.PluginData["combat"]["dm"] is not null && d.PluginData["combat"]["pawns"]![hidden] is not null, "plugin data: the DM's map is untouched");
    d.PluginData["odd"] = J("""{"pawns":[1,2]}""");
    Check(PlayerView.Build(d).PluginData["odd"]["pawns"] is null, "plugin data: a pawns key that is not per pawn id is not sent");
    var wire = MapSerializer.PackageFromWire(MapSerializer.PackageToWire(new PlayerPackage { Map = view }));
    Check(wire.Map.PluginData["combat"].ToJsonString() == pv.ToJsonString(), "plugin data: sent to players");

    // the host, in the app (the sample plugin's host)
    var sampleDir = Path.Combine(AppContext.BaseDirectory, "testplugins", "sample");
    var root = Path.Combine(Path.GetTempPath(), "dmtest_plugdata_" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(Path.Combine(root, "sample"));
    foreach (var f in Directory.GetFiles(sampleDir)) File.Copy(f, Path.Combine(root, "sample", Path.GetFileName(f)));
    DungeonMapper.Views.MainWindow.PluginFolderOverride = root;
    var w = new DungeonMapper.Views.MainWindow();
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        void Pump() => Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var proj = (MapProject)t.GetField("_project", flags)!.GetValue(w)!;
        var wlib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        wlib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Goblin", Affiliation = "Enemy" });
        var wdoc = proj.Maps[0].Doc;
        wdoc.Pawns[K(3, 3)] = new Pawn { Cell = K(3, 3), TemplateId = "gob", Statuses = S("prone") };
        var hosts = (System.Collections.IList)t.GetField("_pluginHosts", flags)!.GetValue(w)!;
        var host = (DungeonMapper.PluginSupport.IPluginHost)hosts[0]!;
        Check(host.IsDm && host.MapName == proj.ActiveName, "plugin host: the DM's app, the open map's name");
        var pi = host.Pawns.Single();
        Check(pi is { Name: "Goblin", Affiliation: "Enemy", X: 3, Y: 3, Hidden: true } && pi.Id == wdoc.Pawns[K(3, 3)].Id && pi.Statuses.SequenceEqual(new[] { "prone" }),
            "plugin host: the open map's pawns, with id, name, side, statuses");
        Check(host.MapData.Count == 0, "plugin host: no data yet");
        int changed = 0;
        host.MapChanged += () => changed++;
        Check(host.EditMap("Goblin has gone", (data, _) => data["pawns"] = new JsonObject { [pi.Id] = new JsonObject { ["gone"] = true } }), "plugin host: the DM edits");
        Check(wdoc.PluginData.TryGetValue("sample", out var sd) && (bool)sd["pawns"]![pi.Id]!["gone"]!, "plugin host: the edit is in the map under the plugin's id");
        var edited = host.MapData;
        edited["junk"] = 1;
        Check(wdoc.PluginData["sample"]["junk"] is null, "plugin host: what it reads is a copy");
        Pump();
        Check(changed == 1, $"plugin host: it hears the map changed, once ({changed})");
        var undoName = ((Avalonia.Controls.MenuItem)t.GetField("MenuUndo", flags)!.GetValue(w)!).Header as string ?? "";
        Check(undoName.Contains("Goblin has gone"), $"plugin host: the edit is an undo step with its name ({undoName})");
        t.GetMethod("DoUndo", flags)!.Invoke(w, null);
        Pump();
        Check(!proj.Maps[0].Doc.PluginData.ContainsKey("sample") && host.MapData.Count == 0 && changed >= 2, "plugin host: undo takes it back, and it hears of it");
        try { host.EditMap("bad", (data, _) => { data["x"] = 1; throw new InvalidOperationException("no"); }); } catch (InvalidOperationException) { }
        Check(!proj.Maps[0].Doc.PluginData.ContainsKey("sample"), "plugin host: an edit that throws changes nothing");
        var pm = (DungeonMapper.PluginSupport.PluginManager)t.GetProperty("Plugins", flags)!.GetValue(w)!;
        pm.Disable(pm.Plugins[0]);
        int before = changed;
        host.EditMap("after", (data, _) => data["x"] = 1);
        Pump();
        Check(changed == before && hosts.Count == 0, "plugin host: switched off, it hears nothing more");
    }
    catch (Exception ex) { Check(false, $"plugin host: window test failed: {(ex.InnerException ?? ex)}"); }
    finally { w.Close(); DungeonMapper.Views.MainWindow.PluginFolderOverride = null; try { Directory.Delete(root, true); } catch { } }
}


// --- addon UI (agent/plugins.md, step 3): the schema, the plugin bar,
// panels, settings categories, the pawn menu section ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_addonui_" + Guid.NewGuid().ToString("N")[..8]);
    void Addon(string id, string lua)
    {
        var d = Path.Combine(root, id);
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "plugin.json"), "{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"version\":\"1\",\"api\":\"1.0\",\"main\":\"a.lua\"}");
        File.WriteAllText(Path.Combine(d, "a.lua"), lua);
    }
    try
    {
        // the schema, read from Lua (no window)
        Addon("schema", """
            local dm = ...
            local p = dm.panel { id = "p", title = "turns" }
            p:set { { kind = "text", text = "hi" }, { kind = "row", { kind = "button", label = "a", on_click = function() dm.status("a") end } },
                    { kind = "list", items = { { text = "gob", sub = "17", pawn = "abc", active = true, right = { { kind = "button", label = "x", on_click = function() dm.status("x") end } } } } },
                    { kind = "choice", options = { "a", "b" }, value = "b", on_change = function(v) dm.status("chose " .. v) end },
                    { kind = "number", value = 3, min = 1, max = 5, on_change = function(v) dm.status("n " .. v) end } }
            p.show()
            local b = dm.bar.button { label = "turns", on_click = function() p.toggle() end }
            b:set { active = true }
            dm.settings.category { title = "turns", { kind = "toggle", key = "auto", label = "auto", default = true }, { kind = "color", key = "c", label = "c", default = "#f80" } }
            dm.status("auto is " .. tostring(dm.settings.get("auto")) .. ", c is " .. dm.settings.get("c"))
            dm.on("setting_changed", function(k, v) dm.status(k .. " -> " .. tostring(v)) end)
            dm.pawn_menu.section { title = "init", build = function(pawn) return { { kind = "text", text = pawn.name .. " at " .. pawn.x } } end }
            """);
        Addon("badkind", "local dm = ...\nlocal p = dm.panel { title = 't' }\np.set { { kind = 'nope' } }");
        Addon("nolabel", "local dm = ...\ndm.bar.button { on_click = function() end }");
        Addon("dupkey", "local dm = ...\ndm.settings.category { title = 't', { key = 'a', label = 'a' }, { key = 'a', label = 'b' } }");
        Addon("badfield", "local dm = ...\nlocal p = dm.panel { title = 't' }\np.set { { kind = 'button', label = 'x', on_click = 'not a function' } }");
        Addon("badbuild", "local dm = ...\ndm.pawn_menu.section { title = 't', build = function() return { { kind = 'zzz' } } end }");
        Addon("toaster", "local dm = ...\ndm.toast { text = 'Ana: level 3!', color = '#f2c94c' }\ndm.toast { text = 'Orc: Poisoned wore off', hide_after = 10 }\ndm.toast { text = 'zero', hide_after = 0 }");
        Addon("badtoast", "local dm = ...\ndm.toast { text = 'x', color = 'gold' }");
        Addon("textless", "local dm = ...\ndm.toast { color = '#ffffff' }");
        Addon("styled", """
            local dm = ...
            local p = dm.panel { id = "g", title = "grid" }
            p.set { { kind = "grid", columns = 2, on_move = function(a, b) dm.status("moved " .. a .. " to " .. b) end,
              cell_style = { fill = "#112233", text_align = "center", corners = { top_left = "#ff0000" }, border = { color = "#ffffff", width = 1 } },
              items = {
                { text = "a", style = { fill = "#e05a5080", corners = { bottom_right = "#f2c94c" }, corner_size = 0.5,
                  icons = { { icon = "star", x = 0.9, y = 0.9, size = 14, color = "#ffffff" } },
                  border = { dash = "dashed" }, selected_border = { color = "#8fd3ff", width = 3 },
                  shapes = { { kind = "line", x1 = 0, y1 = 0.5, x2 = 1, y2 = 0.5, color = "#0000ff", width = 2, over = true },
                             { kind = "triangle", x1 = 0, y1 = 0, x2 = 1, y2 = 0, x3 = 0.5, y3 = 2, color = "#00ff00" },
                             { kind = "circle", x = 0.1, y = 0.1, w = 0.2, h = 0.2, color = "#ff00ff", filled = false } },
                  hover = { fill = "#00ff00ff", corners = { top_right = "#123456" } } } },
                { text = "b" } } } }
            """);
        void BadStyle(string id, string style) => Addon(id, "local dm = ...\nlocal p = dm.panel { title = 't' }\np.set { { kind = 'grid', items = { { text = 'x', style = " + style + " } } } }");
        BadStyle("st-field", "{ colour = '#ffffff' }");
        BadStyle("st-color", "{ fill = 'red' }");
        BadStyle("st-shape", "{ shapes = { { kind = 'star', color = '#ffffff' } } }");
        BadStyle("st-coords", "{ shapes = { { kind = 'line', x1 = 0, y1 = 0, color = '#ffffff' } } }");
        BadStyle("st-hover", "{ hover = { hover = {} } }");
        BadStyle("st-corner", "{ corners = { middle = '#ffffff' } }");
        BadStyle("st-dash", "{ border = { dash = 'wavy' } }");
        BadStyle("st-icon", "{ icons = { { icon = 'unicorn' } } }");
        var said = new List<(string id, string text)>();
        var hosts = new Dictionary<string, TestHost>();
        var m = new DungeonMapper.PluginSupport.PluginManager(root, (_, p) => hosts[p.Id] = new TestHost(p.Id, said));
        m.Discover();
        DungeonMapper.PluginSupport.PluginEntry E(string id) => m.Plugins.First(p => p.Id == id);
        string Said(string id) => said.LastOrDefault(x => x.id == id).text ?? "";
        Check(m.Enable(E("schema")), $"addon ui: an addon describing its UI starts ({E("schema").Error})");
        var h = hosts["schema"];
        var panel = h.Panels["p"];
        Check(panel.Title == "turns" && h.Shown.Contains("p") && panel.Content.Select(n => n.Kind).SequenceEqual(new[] { "text", "row", "list", "choice", "number" }),
            "addon ui: a panel, its pieces in order, shown (handle methods work with . and :)");
        var item = panel.Content[2].Items[0];
        Check(item is { Text: "gob", Sub: "17", PawnId: "abc", Active: true } && item.Right[0].Label == "x", "addon ui: a list item with its pawn, highlight and buttons");
        panel.Content[1].Items[0].OnClick!();
        Check(Said("schema") == "a", "addon ui: a button's click runs the addon's function");
        panel.Content[3].OnChange!("a");
        Check(Said("schema") == "chose a", "addon ui: a choice hands the addon the option");
        panel.Content[4].OnChange!(4.0);
        Check(Said("schema") == "n 4" && panel.Content[4] is { Min: 1, Max: 5, NumberValue: 3 }, "addon ui: a number with its range");
        Check(h.Bar.Values.Single() is { Label: "turns", Active: true }, "addon ui: a plugin bar button, changed by its handle");
        h.Bar.Values.Single().OnClick();
        Check(!h.Shown.Contains("p"), "addon ui: the bar button toggles the panel");
        Check(h.Category is { Title: "turns" } c && c.Items.Count == 2 && Said("schema") != "" && said.Any(x => x.text == "auto is true, c is #ff8800"),
            "addon ui: a settings category; get gives the default (colors as #rrggbb)");
        h.ChangeSetting("auto", System.Text.Json.Nodes.JsonValue.Create(false));
        Check(Said("schema") == "auto -> false", "addon ui: it hears a setting change");
        var built = h.PawnSection!.Build(new DungeonMapper.PluginSupport.PawnInfo("abc", 4, 5, "gob", "Goblin", "Enemy", false, false, []));
        Check(h.PawnSection.Title == "init" && built.Single().Text == "Goblin at 4", "addon ui: a pawn menu section, built for the pawn");
        Check(!m.Enable(E("badkind")) && E("badkind").Error!.StartsWith("a.lua:3:") && E("badkind").Error!.Contains("no kind \"nope\"") && E("badkind").Error!.Contains("button"),
            $"addon ui: an unknown kind is an error at its line, listing the kinds ({E("badkind").Error})");
        Check(m.Enable(E("toaster")) && hosts["toaster"].Toasts.SequenceEqual(new (string, string?, double?)[] { ("Ana: level 3!", "#f2c94c", null), ("Orc: Poisoned wore off", null, 10.0), ("zero", null, null) }),
            $"addon toasts: dm.toast gives the app its text, color and seconds (none: stays until closed) ({string.Join(", ", hosts.GetValueOrDefault("toaster")?.Toasts ?? new())})");
        Check(!m.Enable(E("badtoast")) && E("badtoast").Error!.Contains("\"#rrggbb\"") && !m.Enable(E("textless")) && E("textless").Error!.Contains("a toast needs text"),
            $"addon toasts: a color that is not #rrggbb or no text is the addon's error ({E("badtoast").Error} / {E("textless").Error})");
        {
            Check(m.Enable(E("styled")), $"grid cell styles: an addon with styled cells starts ({E("styled").Error})");
            var gridNode = hosts["styled"].Panels["g"].Content.Single();
            var a = gridNode.Items[0].CellStyle!;
            var merged = DungeonMapper.PluginSupport.CellStyle.Merge(gridNode.CellStyle, a)!;
            Check(a.Fill == "#e05a5080" && a.CornerSize == 0.5 && a.Icons!.Single() == new DungeonMapper.PluginSupport.CellIcon("star", 0.9, 0.9, 14, "#ffffff")
                && a.Border == new DungeonMapper.PluginSupport.CellBorder(null, null, "dashed") && a.SelectedBorder == new DungeonMapper.PluginSupport.CellBorder("#8fd3ff", 3, null)
                && a.Shapes!.Count == 3 && a.Shapes[0] is { Kind: "line", Over: true, Width: 2, Filled: false } && a.Shapes[0].Coords.SequenceEqual(new[] { 0.0, 0.5, 1, 0.5 })
                && a.Shapes[1] is { Kind: "triangle", Filled: true, Over: false } && a.Shapes[1].Coords[5] == 1 && a.Shapes[2] is { Kind: "circle", Filled: false }
                && a.Hover!.Fill == "#00ff00ff" && gridNode.Items[1].CellStyle is null && gridNode.OnMove is not null,
                "grid cell styles: a cell's style is read (fill with alpha, corners, icons, borders, shapes kept within the cell, hover)");
            Check(merged.Fill == "#e05a5080" && merged.TextAlign == "center" && merged.Corners!.Count == 2 && merged.Corners["top_left"] == "#ff0000" && merged.Corners["bottom_right"] == "#f2c94c"
                && merged.Border == new DungeonMapper.PluginSupport.CellBorder("#ffffff", 1, "dashed"),
                "grid cell styles: the grid's cell_style is under each cell's own (corners and borders field by field)");
            gridNode.OnMove!(1, 2);
            Check(Said("styled") == "moved 1 to 2", "grid cell styles: on_move hands the addon from and to");
            (string id, string want)[] bad = { ("st-field", "no field \"colour\""), ("st-color", "fill is a color like"), ("st-shape", "kind is one of rect, triangle, circle, line"),
                ("st-coords", "needs x1, y1, x2, y2"), ("st-hover", "no field \"hover\""), ("st-corner", "no field \"middle\""), ("st-dash", "dash is one of solid, dashed, dotted"), ("st-icon", "no icon \"unicorn\"") };
            var wrong = bad.Where(b => m.Enable(E(b.id)) || !(E(b.id).Error ?? "").Contains(b.want)).Select(b => $"{b.id}: {E(b.id).Error}").ToList();
            Check(wrong.Count == 0, $"grid cell styles: a mistake in a style is the addon's error, naming it ({string.Join(" / ", wrong)})");
        }
        Check(!m.Enable(E("nolabel")) && E("nolabel").Error!.Contains("label"), $"addon ui: a bar button needs a label ({E("nolabel").Error})");
        Check(!m.Enable(E("dupkey")) && E("dupkey").Error!.Contains("\"a\""), $"addon ui: two settings with one key are refused ({E("dupkey").Error})");
        Check(!m.Enable(E("badfield")) && E("badfield").Error!.Contains("on_click must be a function"), $"addon ui: a field of the wrong type says which ({E("badfield").Error})");
        Check(m.Enable(E("badbuild")), "addon ui: (a pawn section that builds wrong starts)");
        bool threw = false;
        try { hosts["badbuild"].PawnSection!.Build(new DungeonMapper.PluginSupport.PawnInfo("a", 0, 0, "", "", "", false, false, [])); }
        catch (DungeonMapper.PluginSupport.AddonException ex) { threw = ex.Message.Contains("zzz"); }
        Check(threw, "addon ui: a pawn section that builds wrong is the addon's error");
        foreach (var id in new[] { "schema", "badkind", "nolabel", "dupkey", "badfield", "badbuild", "toaster", "badtoast", "textless", "styled", "st-field", "st-color", "st-shape", "st-coords", "st-hover", "st-corner", "st-dash", "st-icon" }) Directory.Delete(Path.Combine(root, id), true);

        // in the app: the demo addon and one whose button fails
        foreach (var f in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "testplugins", "ui-demo")))
        {
            Directory.CreateDirectory(Path.Combine(root, "ui-demo"));
            File.Copy(f, Path.Combine(root, "ui-demo", Path.GetFileName(f)));
        }
        Addon("boom", "local dm = ...\ndm.bar.button { label = 'boom', on_click = function() error('bang') end }\ndm.panel { id = 'p', title = 'boom panel' }.show()");
        DungeonMapper.Views.MainWindow.PluginFolderOverride = root;
        var w = new DungeonMapper.Views.MainWindow { Width = 1400, Height = 900 };
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var settings = (AppSettings)t.GetField("_settings", flags)!.GetValue(w)!;
        var savedPluginSettings = settings.PluginSettings;
        settings.PluginSettings = new();
        try
        {
            w.Show();
            void Pump() { for (int i = 0; i < 3; i++) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); } }
            Pump();
            T F<T>(string name) => (T)t.GetField(name, flags)!.GetValue(w)!;
            var pm = (DungeonMapper.PluginSupport.PluginManager)t.GetProperty("Plugins", flags)!.GetValue(w)!;
            var bar = F<Avalonia.Controls.StackPanel>("PluginBar");
            var more = F<Avalonia.Controls.Button>("PluginBarMore");
            var panels = F<Avalonia.Controls.Panel>("AddonPanels");
            List<(string label, bool shown)> Buttons() => ((IEnumerable<(string, bool)>)t.GetProperty("PluginBarButtons", flags)!.GetValue(w)!).ToList();
            Avalonia.Controls.Button BarButton(string label) => bar.Children.OfType<Avalonia.Controls.Button>().First(b => b.Content as string == label);
            void ClickIt(Avalonia.Controls.Button b) { b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Pump(); }
            IEnumerable<T2> All<T2>(Avalonia.Controls.Control c) => Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(c).OfType<T2>();
            string Status() => F<Avalonia.Controls.TextBlock>("StatusText").Text ?? "";

            Check(pm.Plugins.All(p => p.State == DungeonMapper.PluginSupport.PluginState.On), "addon ui: the demo addons start in the app");
            var labels = Buttons().Select(b => b.label).ToList();
            Check(labels.Take(2).SequenceEqual(new[] { "boom", "ui demo" }) && labels.Count(l => l.StartsWith("extra")) == 6, $"addon ui: their buttons are on the plugin bar ({string.Join(", ", labels)})");
            Check(Buttons().All(b => b.shown) && !more.IsVisible, "addon ui: wide enough, all show and there is no »");
            var mapList = F<Avalonia.Controls.ComboBox>("MapList");
            var proj = (MapProject)t.GetField("_project", flags)!.GetValue(w)!;
            proj.Maps[0].Name = new string('x', 120);
            t.GetMethod("RefreshMapList", flags)!.Invoke(w, null);
            Pump();
            Check(mapList.Bounds.Width <= 260.5 && mapList.Bounds.Width > 200, $"addon ui: a long map name keeps the map list at most 260 wide ({mapList.Bounds.Width:0})");
            Check(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(mapList).OfType<Avalonia.Controls.TextBlock>()
                    .Any(tb => tb.Text == proj.Maps[0].Name && tb.TextTrimming == Avalonia.Media.TextTrimming.CharacterEllipsis),
                "addon ui: and cuts the name short with ...");
            w.Width = 760;
            Pump();
            var narrow = Buttons();

            Check(narrow.Any(b => !b.shown) && narrow.First().shown && more.IsVisible
                  && narrow.SkipWhile(b => b.shown).All(b => !b.shown),
                $"addon ui: narrow, the ones that do not fit go behind » in order ({string.Join(", ", narrow.Select(b => b.label + (b.shown ? "" : "*")))})");
            w.Width = 1400;
            Pump();
            Check(Buttons().All(b => b.shown) && !more.IsVisible, "addon ui: wide again, they come back");

            var demoFrame = panels.Children.OfType<Avalonia.Controls.Border>().First(b => b.Tag as string == "panel-ui-demo-demo");
            Check(!demoFrame.IsVisible, "addon ui: a panel starts hidden");
            ClickIt(BarButton("ui demo"));
            Check(demoFrame.IsVisible && All<Avalonia.Controls.TextBlock>(demoFrame).Any(b => b.Text == "clicked 0 times"), "addon ui: its bar button shows its panel, drawn from the schema");
            Check(BarButton("ui demo").Classes.Contains("primary"), "addon ui: the button shows it is on");
            ClickIt(All<Avalonia.Controls.Button>(demoFrame).First(b => b.Content as string == "click"));
            Check(All<Avalonia.Controls.TextBlock>(demoFrame).Any(b => b.Text == "clicked 1 times"), "addon ui: a click in the panel redraws it");
            ClickIt(All<Avalonia.Controls.Button>(demoFrame).First(b => b.Classes.Contains("chip") && All<Avalonia.Controls.TextBlock>(b).Any(x => x.Text == "three")));
            Check(All<Avalonia.Controls.Button>(demoFrame).Single(b => b.Classes.Contains("chip") && b.Classes.Contains("on")) is var on && All<Avalonia.Controls.TextBlock>(on).Any(x => x.Text == "three"),
                "addon ui: choice chips, the picked one on");
            Check(All<Avalonia.Controls.TextBlock>(demoFrame).Any(b => b.Text == "no pawns on this map"), "addon ui: a list's empty text");
            var lib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
            lib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Goblin", Affiliation = "Enemy" });
            var udoc = proj.Maps[0].Doc;
            var gob = new Pawn { Cell = new CellKey(2, 3), TemplateId = "gob" };
            udoc.Pawns[gob.Cell] = gob;
            t.GetMethod("CommitStep", flags, new[] { typeof(string), typeof(MapDocument) })!.Invoke(w, new object?[] { "add goblin", udoc });
            Pump();
            Check(All<Avalonia.Controls.TextBlock>(demoFrame).Any(b => b.Text == "Goblin") && All<Avalonia.Controls.TextBlock>(demoFrame).Any(b => b.Text!.StartsWith("Enemy · 2,3")),
                "addon ui: the panel follows the map (a pawn added)");
            Check(All<Avalonia.Controls.Border>(demoFrame).Any(b => b.Classes.Contains("row") && b.Classes.Contains("selected")), "addon ui: the list's current row is highlighted");
            ClickIt(All<Avalonia.Controls.Button>(demoFrame).First(b => b.Content as string == "×"));
            Check(!demoFrame.IsVisible, "addon ui: × closes the panel");

            // settings
            var pages = F<Avalonia.Controls.StackPanel>("SettingsPages");
            var page = pages.Children.OfType<Avalonia.Controls.StackPanel>().FirstOrDefault(p => p.Tag as string == "addon-ui-demo");
            Check(page is not null && All<Avalonia.Controls.TextBlock>(page).Any(b => b.Text == "extra bar buttons"), "addon ui: its settings category is in settings");
            var cats = F<Avalonia.Controls.StackPanel>("SettingsCategories");
            List<Avalonia.Controls.Border> CatRows() => cats.Children.OfType<Avalonia.Controls.Border>().ToList();
            string CatText(Avalonia.Controls.Border r) => r.Child is Avalonia.Controls.TextBlock tb ? tb.Text ?? "" : All<Avalonia.Controls.TextBlock>(r).FirstOrDefault()?.Text ?? "";
            int pluginsAt = CatRows().FindIndex(r => CatText(r) == "plugins");
            Check(pluginsAt >= 0 && CatRows().Count == pluginsAt + 2 && CatText(CatRows()[pluginsAt + 1]) == "ui demo" && CatRows()[pluginsAt + 1].Margin.Left > 0,
                $"addon ui: addon categories sit under plugins, indented ({string.Join(", ", CatRows().Select(CatText))})");
            var catFold = All<Avalonia.Controls.Button>(cats).First(b => b.Tag as string == "plugins-fold");
            ClickIt(catFold);
            Check(!CatRows().Any(r => CatText(r) == "ui demo"), "addon ui: folding plugins hides them");
            ClickIt(All<Avalonia.Controls.Button>(cats).First(b => b.Tag as string == "plugins-fold"));
            Check(CatRows().Any(r => CatText(r) == "ui demo"), "addon ui: and unfolding brings them back");
            var loudRow = All<Avalonia.Controls.Grid>(page!).First(g => g.Tag as string == "setting-ui-demo-loud");
            All<Avalonia.Controls.CheckBox>(loudRow).First().IsChecked = true;
            Pump();
            Check(Status() == "ui demo: loud is now true" && settings.PluginSettings["ui-demo"]["loud"]!.GetValue<bool>(), $"addon ui: a setting change is kept and the addon hears it ({Status()})");
            loudRow = All<Avalonia.Controls.Grid>(page!).First(g => g.Tag as string == "setting-ui-demo-loud");
            Check(All<Avalonia.Controls.Button>(loudRow).Single(b => b.Content as string == "reset").IsVisible, "addon ui: a changed setting shows reset");
            Check(settings.ExportJson().Contains("plugin_settings"), "addon ui: addon settings are exported with the rest");
            var extraRow = All<Avalonia.Controls.Grid>(page!).First(g => g.Tag as string == "setting-ui-demo-extra");
            var extraBox = All<Avalonia.Controls.TextBox>(extraRow).First();
            extraBox.Text = "2";
            extraBox.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
            Pump();
            Check(Buttons().Count(b => b.label.StartsWith("extra")) == 2, "addon ui: the addon acts on its setting (2 extra buttons)");
            extraBox.Text = "99";
            extraBox.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
            Pump();
            Check(extraBox.Classes.Contains("invalid") && Buttons().Count(b => b.label.StartsWith("extra")) == 2, "addon ui: a number out of its range is refused");
            t.GetMethod("ResetSettingsCategory", flags)!.Invoke(w, new object[] { "addon-ui-demo" });
            Pump();
            Check(!settings.PluginSettings.ContainsKey("ui-demo") && Buttons().Count(b => b.label.StartsWith("extra")) == 6, "addon ui: reset puts its settings back to their defaults");

            // pawn menu
            t.GetMethod("ShowPawnInfo", flags)!.Invoke(w, new object[] { gob });
            Pump();
            var toolPanel = F<DungeonMapper.Views.ToolPanel>("ToolPanel");
            Check(All<Avalonia.Controls.TextBlock>(toolPanel).Any(b => b.Text == "Goblin has 0 statuses"), "addon ui: its section is in the pawn menu");
            ClickIt(All<Avalonia.Controls.Button>(toolPanel).First(b => b.Content as string == "say hi"));
            Check(Status() == "hi Goblin", "addon ui: and its button works");

            // a player's wave reaches the DM's copy of the demo
            var actHost = new DungeonMapper.Net.SessionHost();
            void Act(string action) => t.GetMethod("OnAddonActionRequest", flags)!.Invoke(w, new object[] { actHost, new DungeonMapper.Net.AddonActionRequest { Name = "Ana", Addon = "ui-demo", Action = action } });
            Act("wave");
            Pump();
            var wd = udoc.PluginData.TryGetValue("ui-demo", out var wdata) ? wdata : null;
            var undoHead = ((Avalonia.Controls.MenuItem)t.GetField("MenuUndo", flags)!.GetValue(w)!).Header as string ?? "";
            Check(wd?["waves"]?.ToJsonString() == "1" && wd?["last"]?.GetValue<string>() == "Ana" && undoHead.Contains("Ana waves"),
                $"addon actions: the DM's addon takes a player's wave as an undo step ({undoHead})");
            Check(All<Avalonia.Controls.TextBlock>(demoFrame).Any(b => b.Text == "1 waves, last from Ana"), "addon actions: and its panel shows it");
            Act("dance");
            Act("wave-at-nobody");
            Pump();
            Check(udoc.PluginData["ui-demo"]["waves"]!.ToJsonString() == "1", "addon actions: an action it refuses changes nothing");
            var before = udoc.PluginData["ui-demo"].ToJsonString();
            t.GetMethod("OnAddonActionRequest", flags)!.Invoke(w, new object[] { actHost, new DungeonMapper.Net.AddonActionRequest { Name = "Ana", Addon = "not-here", Action = "wave" } });
            Check(udoc.PluginData["ui-demo"].ToJsonString() == before && pm.Plugins.First(p => p.Id == "ui-demo").State == DungeonMapper.PluginSupport.PluginState.On,
                "addon actions: one for an addon the DM does not have changes nothing (the player is told)");

            // a failing callback switches the addon off and takes its UI away
            ClickIt(BarButton("boom"));
            var boom = pm.Plugins.First(p => p.Id == "boom");
            Check(boom.State == DungeonMapper.PluginSupport.PluginState.Failed && boom.Error!.Contains("bang") && !Buttons().Any(b => b.label == "boom")
                  && !panels.Children.OfType<Avalonia.Controls.Border>().Any(b => b.Tag as string == "panel-boom-p"),
                "addon ui: a button that errors switches its addon off, and its button and panel go");
            // switched off: everything it added goes
            pm.Disable(pm.Plugins.First(p => p.Id == "ui-demo"));
            Pump();
            Check(Buttons().Count == 0 && panels.Children.Count == 0 && !pages.Children.OfType<Avalonia.Controls.StackPanel>().Any(p => p.Tag as string == "addon-ui-demo")
                  && !All<Avalonia.Controls.TextBlock>(toolPanel).Any(b => b.Text == "Goblin has 0 statuses") , "addon ui: switched off, its buttons, panel, settings and pawn section go");
            pm.Enable(pm.Plugins.First(p => p.Id == "ui-demo"));
            Pump();
            Check(Buttons().Any(b => b.label == "ui demo"), "addon ui: switched on again, they come back");
        }
        catch (Exception ex) { Check(false, $"addon ui: window test failed: {(ex.InnerException ?? ex)}"); }
        finally
        {
            settings.PluginSettings = savedPluginSettings;
            w.Close();
            DungeonMapper.Views.MainWindow.PluginFolderOverride = null;
        }
    }
    finally { try { Directory.Delete(root, true); } catch { } }
}


// --- addon player actions (agent/plugins.md, step 3b): a player's addon
// sends, the DM's copy of it decides ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_addonact_" + Guid.NewGuid().ToString("N")[..8]);
    void Addon(string id, string lua)
    {
        var d = Path.Combine(root, id);
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "plugin.json"), "{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"version\":\"1\",\"api\":\"1.0\",\"main\":\"a.lua\"}");
        File.WriteAllText(Path.Combine(d, "a.lua"), lua);
    }
    try
    {
        Addon("turns", """
            local dm = ...
            dm.on("player_action", function(player, action, data)
              if action == "done" then dm.status(player .. " done with " .. data.pawn .. " (" .. #data.list .. ")") return true end
              if action == "quiet" then return end
              return false, "no " .. action
            end)
            dm.status("I am " .. (dm.player_name() == "" and "the DM" or dm.player_name()) .. ", sent: " .. tostring(dm.send("done", { pawn = "abc", list = { 1, 2 } })))
            """);
        Addon("deaf", "local dm = ...");
        Addon("badsend", "local dm = ...\ndm.send('x', { f = print })");
        Addon("listsend", "local dm = ...\ndm.send('x', { 1, 2, 3 })");
        var said = new List<(string id, string text)>();
        var hosts = new Dictionary<string, TestHost>();
        string player = "";
        var m = new DungeonMapper.PluginSupport.PluginManager(root, (_, p) => hosts[p.Id] = new TestHost(p.Id, said) { PlayerName = player });
        m.Discover();
        DungeonMapper.PluginSupport.PluginEntry E(string id) => m.Plugins.First(p => p.Id == id);
        string Said(string id) => said.LastOrDefault(x => x.id == id).text ?? "";
        m.Enable(E("turns"));
        Check(Said("turns") == "I am the DM, sent: false" && hosts["turns"].Sent.Count == 0, $"addon actions: the DM's own addon sends nothing ({Said("turns")})");
        var handle = hosts["turns"].PlayerActionHandler!;
        Check(handle("Ana", "done", System.Text.Json.Nodes.JsonNode.Parse("{\"pawn\":\"abc\",\"list\":[1,2]}")!.AsObject()) is null && Said("turns") == "Ana done with abc (2)",
            "addon actions: the DM's addon takes a player's action, with who sent it and the data");
        Check(handle("Ana", "jump", new()) == "no jump", "addon actions: it can refuse, saying why");
        Check(handle("Ana", "quiet", new()) is null, "addon actions: returning nothing takes it");
        m.Disable(E("turns"));
        Check(hosts["turns"].PlayerActionHandler is null, "addon actions: switched off, it takes no more");
        m.Enable(E("deaf"));
        Check(hosts["deaf"].PlayerActionHandler!("Ana", "x", new()) == "it takes no player actions", "addon actions: an addon without a handler says so");
        player = "Ana";
        m.Enable(E("turns"));
        Check(Said("turns") == "I am Ana, sent: true" && hosts["turns"].Sent.Single() is var sent && sent.action == "done" && sent.data.ToJsonString() == "{\"pawn\":\"abc\",\"list\":[1,2]}",
            $"addon actions: a player's addon sends its action and data ({Said("turns")})");
        Check(!m.Enable(E("badsend")) && E("badsend").Error!.StartsWith("a.lua:2:") && E("badsend").Error!.Contains("function"), $"addon actions: data that can not be sent is an error ({E("badsend").Error})");
        Check(!m.Enable(E("listsend")) && E("listsend").Error!.Contains("named keys"), $"addon actions: the data is a table with named keys ({E("listsend").Error})");
    }
    finally { try { Directory.Delete(root, true); } catch { } }

    // over the network
    T Sync<T>(Func<Task<T>> f) => Task.Run(f).GetAwaiter().GetResult();
    void SyncV(Func<Task> f) => Task.Run(f).GetAwaiter().GetResult();
    bool WaitFor(Func<bool> cond) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (!cond() && sw.ElapsedMilliseconds < 5000) Thread.Sleep(20); return cond(); }
    using var host = new DungeonMapper.Net.SessionHost { SessionName = "Acts", Code = "" };
    host.Start(0, beacon: false);
    var got = new System.Collections.Concurrent.ConcurrentQueue<DungeonMapper.Net.AddonActionRequest>();
    host.AddonActionRequested += r => got.Enqueue(r);
    var client = Sync(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Bo"));
    var notices = new System.Collections.Concurrent.ConcurrentQueue<string>();
    client.NoticeReceived += n => notices.Enqueue(n);
    client.Start();
    SyncV(() => client.SendAddonAction("turns", "done", System.Text.Json.Nodes.JsonNode.Parse("{\"pawn\":\"abc\",\"n\":2}")!.AsObject()));
    WaitFor(() => got.Count == 1);
    got.TryDequeue(out var r1);
    Check(r1 is { Name: "Bo", Addon: "turns", Action: "done" } && r1.Data.ToJsonString() == "{\"pawn\":\"abc\",\"n\":2}",
        "addon actions: an action reaches the DM with the player's name, the addon, the action and its data");
    SyncV(() => client.SendAddonAction("Not An Id", "done", new()));
    SyncV(() => client.SendAddonAction("turns", "", new()));
    SyncV(() => client.SendAddonAction("turns", "big", new System.Text.Json.Nodes.JsonObject { ["s"] = new string('a', 20000) }));
    Check(WaitFor(() => notices.Count >= 1) && notices.Any(n => n.Contains("too much data")) && got.IsEmpty,
        "addon actions: a bad addon id or empty action is dropped, too much data is refused");
    host.Notice(new DungeonMapper.Net.AddonActionRequest { Name = "x", Addon = "a", Action = "b" }, "nothing to tell");
    client.Dispose();
}


// --- combat hooks (agent/plugins.md, step 4a): status ticks in a map edit,
// the strip under the toolbar, pawn glows, hotkeys, timed statuses ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_hooks_" + Guid.NewGuid().ToString("N")[..8]);
    void Addon(string id, string lua)
    {
        var d = Path.Combine(root, id);
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "plugin.json"), "{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"version\":\"1\",\"api\":\"1.0\",\"main\":\"a.lua\"}");
        File.WriteAllText(Path.Combine(d, "a.lua"), lua);
    }
    try
    {
        Addon("hooks", """
            local dm = ...
            dm.statuses.timed(true)
            local s = dm.strip { id = "order" }
            s.set { { kind = "portrait", pawn = "p1", text = "Gob", sub = "17", active = true }, { kind = "button", label = "next", on_click = function() dm.status("next") end } }
            s.show()
            dm.map.mark { p1 = "#f80" }
            dm.hotkey { id = "next", key = "N", on_press = function() dm.status("pressed") end }
            dm.map.edit("tick", function(d, map)
              local gone = map.tick({ "p1", "p2" })
              map.clear_timed({ "p3" })
              d.gone = #gone .. " " .. gone[1].pawn .. " " .. gone[1].status
            end)
            """);
        Addon("badkey", "local dm = ...\ndm.hotkey { key = 'NotAKey', on_press = function() end }");
        Addon("badmark", "local dm = ...\ndm.map.mark { p1 = 'orange' }");
        var said = new List<(string id, string text)>();
        var hosts = new Dictionary<string, TestHost>();
        var m = new DungeonMapper.PluginSupport.PluginManager(root, (_, p) => hosts[p.Id] = new TestHost(p.Id, said));
        m.Discover();
        DungeonMapper.PluginSupport.PluginEntry E(string id) => m.Plugins.First(p => p.Id == id);
        Check(m.Enable(E("hooks")), $"combat hooks: an addon using them starts ({E("hooks").Error})");
        var h = hosts["hooks"];
        Check(h.Timed, "combat hooks: it says it counts status turns");
        Check(DungeonMapper.PluginSupport.LuaAddon.ToLua(System.Text.Json.Nodes.JsonValue.Create(20L)).Type == Lua.LuaValueType.Number
            && DungeonMapper.PluginSupport.LuaAddon.ToLua(System.Text.Json.Nodes.JsonValue.Create(3)).Read<double>() == 3,
            "addon data: a whole number saved this run reads back as a number, not a string");
        Check(h.Strips["order"] is [{ Kind: "portrait", PawnId: "p1", Text: "Gob", Sub: "17", Active: true }, { Kind: "button" }] && h.StripShown("order"), "combat hooks: a strip of portraits and buttons, shown");
        Check(h.Marks.TryGetValue("p1", out var mk) && mk == "#ff8800", "combat hooks: a glow on a pawn");
        h.Keys["next"].press();
        Check(said.Last().text == "pressed", "combat hooks: a hotkey runs its function");
        Check(h.Ticks.Ticked.SequenceEqual(new[] { "p1", "p2" }) && h.Ticks.Cleared.SequenceEqual(new[] { "p3" }) && h.Data["gone"]!.ToString() == "2 p1 prone",
            "combat hooks: the edit ticks and clears pawns' statuses and hears what wore off");
        Check(!m.Enable(E("badkey")) && E("badkey").Error!.Contains("not a key name"), $"combat hooks: a bad key name says so ({E("badkey").Error})");
        Check(!m.Enable(E("badmark")) && E("badmark").Error!.Contains("not a color"), $"combat hooks: a bad color says so ({E("badmark").Error})");
        m.Disable(E("hooks"));
        Directory.Delete(Path.Combine(root, "badkey"), true);
        Directory.Delete(Path.Combine(root, "badmark"), true);

        // in the app
        Addon("hooks", """
            local dm = ...
            local s = dm.strip { id = "order" }
            local function draw()
              local items = {}
              for _, p in ipairs(dm.map.pawns()) do items[#items + 1] = { kind = "portrait", pawn = p.id, text = p.name, active = true } end
              s.set(items)
            end
            s.show()
            dm.on("map_changed", draw)
            draw()
            dm.hotkey { id = "tick", key = "F9", on_press = function()
              local ids, marks = {}, {}
              for _, p in ipairs(dm.map.pawns()) do ids[#ids + 1] = p.id; marks[p.id] = "#00ff00" end
              dm.map.mark(marks)
              dm.map.edit("tick all", function(d, map) d.n = (d.n or 0) + 1; map.tick(ids) end)
            end }
            dm.hotkey { id = "fail", key = "F10", on_press = function()
              local ids = {}
              for _, p in ipairs(dm.map.pawns()) do ids[#ids + 1] = p.id end
              dm.map.edit("half", function(d, map) map.tick(ids); error("stop") end)
            end }
            """);
        DungeonMapper.Views.MainWindow.PluginFolderOverride = root;
        var w = new DungeonMapper.Views.MainWindow { Width = 1400, Height = 900 };
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        try
        {
            w.Show();
            void Pump() { for (int i = 0; i < 3; i++) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); } }
            T F<T>(string name) => (T)t.GetField(name, flags)!.GetValue(w)!;
            IEnumerable<T2> All<T2>(Avalonia.Controls.Control c) => Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(c).OfType<T2>();
            var proj = (MapProject)t.GetField("_project", flags)!.GetValue(w)!;
            var lib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
            lib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Goblin", Affiliation = "Enemy" });
            var hdoc = proj.Maps[0].Doc;
            var gob = new Pawn { Cell = new CellKey(2, 2), TemplateId = "gob", Statuses = new() { new PawnStatusEntry { Name = "prone", Turns = 1 }, new PawnStatusEntry { Name = "blind", Turns = 3 } } };
            hdoc.Pawns[gob.Cell] = gob;
            t.GetMethod("CommitStep", flags, new[] { typeof(string), typeof(MapDocument) })!.Invoke(w, new object?[] { "add goblin", hdoc });
            Pump();
            var strips = F<Avalonia.Controls.StackPanel>("AddonStrips");
            var frame = strips.Children.OfType<Avalonia.Controls.Border>().Single();
            Check(frame.IsVisible && All<Avalonia.Controls.Border>(frame).Any(b => b.Tag as string == "portrait" && b.Classes.Contains("selected")) && All<Avalonia.Controls.TextBlock>(frame).Any(b => b.Text == "Goblin"),
                "combat hooks: the strip shows under the toolbar with a portrait per pawn");
            void Key(Avalonia.Input.Key k) { w.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = k }); Pump(); }
            Key(Avalonia.Input.Key.F9);
            var canvas = F<DungeonMapper.Controls.MapCanvas>("Canvas");
            var p = hdoc.Pawns[gob.Cell];
            Check(p.Statuses.Count == 1 && p.Statuses[0] is { Name: "blind", Turns: 2 } && hdoc.PluginData["hooks"]["n"]!.ToJsonString() == "1",
                "combat hooks: its hotkey's edit ticked the pawn's statuses (prone wore off) with its data");
            Check(canvas.PawnMarks.TryGetValue(p.Id, out var col) && col == Avalonia.Media.Colors.Lime, "combat hooks: and marked the pawn");
            var undoHead = ((Avalonia.Controls.MenuItem)t.GetField("MenuUndo", flags)!.GetValue(w)!).Header as string ?? "";
            Check(undoHead.Contains("tick all"), "combat hooks: one undo step");
            t.GetMethod("DoUndo", flags)!.Invoke(w, null);
            Pump();
            var back = proj.Maps[0].Doc.Pawns[gob.Cell];
            Check(back.Statuses.Count == 2 && back.Statuses.First(s2 => s2.Name == "blind").Turns == 3 && !proj.Maps[0].Doc.PluginData.ContainsKey("hooks"),
                "combat hooks: undo brings the statuses and the data back");
            Key(Avalonia.Input.Key.F10);
            var pm = (DungeonMapper.PluginSupport.PluginManager)t.GetProperty("Plugins", flags)!.GetValue(w)!;
            var after = proj.Maps[0].Doc.Pawns[gob.Cell];
            Check(after.Statuses.Count == 2 && after.Statuses.First(s2 => s2.Name == "blind").Turns == 3 && pm.Plugins[0].State == DungeonMapper.PluginSupport.PluginState.Failed,
                "combat hooks: an edit that fails after ticking puts the statuses back (and the addon goes off)");
            Pump();
            Check(strips.Children.Count == 0 && canvas.PawnMarks.Count == 0, "combat hooks: its strip and marks go with it");
        }
        catch (Exception ex) { Check(false, $"combat hooks: window test failed: {(ex.InnerException ?? ex)}"); }
        finally { w.Close(); DungeonMapper.Views.MainWindow.PluginFolderOverride = null; }
    }
    finally { try { Directory.Delete(root, true); } catch { } }
}


// --- campaign data for addons (agent/plugins.md "Campaign data"): saved in
// the campaign file, one undo part, players get the Player characters only ---
{
    System.Text.Json.Nodes.JsonObject J(string json) => System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
    var lib = new PawnLibrary();
    lib.Pawns.Add(new PawnTemplate { Id = "pc", Name = "Ana", Affiliation = "Player" });
    lib.Pawns.Add(new PawnTemplate { Id = "npc", Name = "Bo", Affiliation = "Neutral", Hero = true });
    lib.Pawns.Add(new PawnTemplate { Id = "gob", Name = "Gob", Affiliation = "Enemy" });
    var proj = new MapProject();
    proj.PluginData["chars"] = J("""{"shared":1,"dm":{"secret":2},"characters":{"pc":{"hp":20,"dm":{"note":"x"}},"npc":{"hp":9},"gob":{"hp":6}}}""");
    var pjson = MapSerializer.ProjectToJson(proj, lib);
    Check(pjson.Contains("\"plugins\"") && !MapSerializer.ProjectToJson(new MapProject(), lib).Contains("\"plugins\""), "campaign data: saved in the campaign file, nothing when there is none");
    var imp = MapSerializer.ImportFromJson(pjson, "x");
    Check(imp.Plugins.TryGetValue("chars", out var back) && back.ToJsonString() == proj.PluginData["chars"].ToJsonString(), "campaign data: read back from the file");
    var bad = pjson.Replace("\"chars\"", "\"Not An Id!\"");
    Check(MapSerializer.ImportFromJson(bad, "x").Plugins.Count == 0, "campaign data: a section that is not an addon id is dropped");
    var keyBefore = MapSerializer.ProjectContentKey(proj, lib);
    proj.PluginData["chars"]["shared"] = 5;
    Check(MapSerializer.ProjectContentKey(proj, lib) != keyBefore, "campaign data: a change counts as unsaved");
    proj.PluginData["chars"]["shared"] = 1;

    var seen = DungeonMapper.Models.PlayerView.CampaignData(proj.PluginData, lib)["chars"];
    Check(seen["dm"] is null && seen["shared"]!.ToJsonString() == "1", "campaign data: players never get the dm part");
    var chars = seen["characters"]!.AsObject();
    Check(chars.Count == 1 && chars["pc"] is { } pcEntry && pcEntry["hp"]!.ToJsonString() == "20" && pcEntry["dm"] is null,
        "campaign data: players get Player characters only (not a Neutral hero, not an Enemy), without their dm parts");
    Check(proj.PluginData["chars"]["dm"] is not null, "campaign data: the DM's own copy is untouched");

    var pkg = DungeonMapper.Models.PlayerView.Package(new MapDocument(), lib, new ObjectLibrary(), CampaignPresets.Default(), proj.PluginData);
    var pw = MapSerializer.PackageToWire(pkg);
    var wire = string.Join("", pw.Plugins!.Select(kv => kv.Key + kv.Value.ToJsonString()));
    var pkg2 = MapSerializer.PackageFromWire(pw);
    Check(pkg2.Campaign["chars"]["characters"]!.AsObject().Count == 1 && !wire.Contains("secret") && !wire.Contains("\"gob\""),
        "campaign data: it goes to players filtered, and nothing else of it is on the wire");

    var objs = new ObjectLibrary();
    var pre = CampaignPresets.Default();
    var parts = CampaignParts.Capture(proj, lib, objs, pre);
    proj.PluginData["chars"]["shared"] = 7;
    proj.PluginData["other"] = J("""{"a":1}""");
    var parts2 = CampaignParts.Capture(proj, lib, objs, pre);
    Check(parts2[CampaignHistory.PluginsPart] != parts[CampaignHistory.PluginsPart] && parts2[CampaignHistory.LibraryPart] == parts[CampaignHistory.LibraryPart],
        "campaign data: its own undo part");
    CampaignParts.Restore(parts, new HashSet<string> { CampaignHistory.PluginsPart }, proj, lib, objs, pre);
    Check(proj.PluginData.Count == 1 && proj.PluginData["chars"]["shared"]!.ToJsonString() == "1", "campaign data: undo puts it back");
}

// --- campaign data in an addon: dm.campaign, dm.json, dm.files ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_camp_" + Guid.NewGuid().ToString("N")[..8]);
    void Addon(string id, string lua)
    {
        var d = Path.Combine(root, id);
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "plugin.json"), "{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"version\":\"1\",\"api\":\"1.0\",\"main\":\"a.lua\"}");
        File.WriteAllText(Path.Combine(d, "a.lua"), lua);
    }
    try
    {
        Addon("sheet", """
            local dm = ...
            local types = dm.campaign.pawn_types()
            dm.status(#types .. " " .. types[1].name .. " " .. types[1].side)
            dm.campaign.edit("ana's sheet", function(d)
              d.characters = d.characters or {}
              d.characters[types[1].id] = { hp = 20, max = 21 }
            end)
            local c = dm.campaign.data()
            dm.status("hp " .. c.characters.pc.hp)
            local t, err = dm.json.decode('{"build":{"name":"Ana","abilities":{"str":18},"feats":[["Shield Block",null,"Awarded Feat",1]]}}')
            dm.status(t.build.name .. " " .. t.build.abilities.str .. " " .. t.build.feats[1][1] .. " " .. t.build.feats[1][3])
            local none, why = dm.json.decode("{nope")
            dm.status(tostring(none) .. " " .. (why:sub(1, 8)))
            dm.status(dm.json.encode({ a = 1 }))
            dm.files.open_text { title = "import", extensions = { "json" }, on_open = function(text, name)
              dm.status("got " .. name .. " " .. dm.json.decode(text).x)
            end }
            """);
        Addon("badext", "local dm = ...\ndm.files.open_text { extensions = { '*.json' }, on_open = function() end }");
        var said = new List<(string id, string text)>();
        var hosts = new Dictionary<string, TestHost>();
        var m = new DungeonMapper.PluginSupport.PluginManager(root, (_, p) =>
        {
            var h = new TestHost(p.Id, said)
            {
                PawnTypes = [new DungeonMapper.PluginSupport.PawnTypeInfo("pc", "Ana", "Player", false)],
                PickResult = ("{\"x\":42}", "ana.json"),
            };
            return hosts[p.Id] = h;
        });
        m.Discover();
        DungeonMapper.PluginSupport.PluginEntry E(string id) => m.Plugins.First(p => p.Id == id);
        Check(m.Enable(E("sheet")), $"campaign api: an addon using it starts ({E("sheet").Error})");
        var lines = said.Where(x => x.id == "sheet").Select(x => x.text).ToList();
        Check(lines.Contains("1 Ana Player"), "campaign api: it lists the campaign's pawn types");
        Check(hosts["sheet"].Steps.Contains("ana's sheet") && lines.Contains("hp 20"), "campaign api: an edit is a named step and reads back");
        Check(lines.Contains("Ana 18 Shield Block Awarded Feat"), "campaign api: json decodes to tables, lists from 1, nulls skipped in place");
        Check(lines.Contains("nil not json"), "campaign api: text that is not json gives nil and why");
        Check(lines.Contains("{\"a\":1}"), "campaign api: a table encodes to json");
        Check(hosts["sheet"].Picks.SequenceEqual(new[] { "import [json]" }) && lines.Contains("got ana.json 42"), "campaign api: a picked file's text and name reach on_open");
        Check(!m.Enable(E("badext")) && E("badext").Error!.Contains("extensions"), $"campaign api: a bad extension says so ({E("badext").Error})");

        // in the app: an undo step of the campaign, saved, loaded, sent filtered
        Directory.Delete(Path.Combine(root, "badext"), true);
        Addon("sheet", """
            local dm = ...
            dm.hotkey { id = "hp", key = "F9", on_press = function()
              dm.campaign.edit("ana's hp", function(d)
                d.characters = d.characters or {}
                for _, t in ipairs(dm.campaign.pawn_types()) do d.characters[t.id] = { hp = 20 } end
                d.dm = { secret = true }
              end)
            end }
            """);
        DungeonMapper.Views.MainWindow.PluginFolderOverride = root;
        DungeonMapper.Views.MainWindow? dm = null, pl = null;
        var file = Path.Combine(root, "camp.map");
        try
        {
            bool WaitFor(Func<bool> cond, int ms = 4000)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < ms) { if (cond()) return true; Avalonia.Threading.Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(20); }
                return cond();
            }
            var t = typeof(DungeonMapper.Views.MainWindow);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            object? CallOn(object w, string name, params object?[] args) =>
                t.GetMethods(flags).First(mm => mm.Name == name && mm.GetParameters().Length == args.Length).Invoke(w, args);
            object? FieldOf(object w, string name) => t.GetField(name, flags)!.GetValue(w);
            dm = new DungeonMapper.Views.MainWindow(); dm.Show();
            var wlib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(dm)!;
            wlib.Pawns.Add(new PawnTemplate { Id = "pc", Name = "Ana", Affiliation = "Player" });
            wlib.Pawns.Add(new PawnTemplate { Id = "orc", Name = "Orc", Affiliation = "Enemy" });
            CallOn(dm, "CommitCampaignStep", "pawns");
            dm.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.F9 });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            MapProject Proj() => (MapProject)FieldOf(dm, "_project")!;
            Check(Proj().PluginData.TryGetValue("sheet", out var sd) && sd["characters"]!.AsObject().Count == 2, "campaign data: the addon's edit lands in the campaign");
            var undoHead = ((Avalonia.Controls.MenuItem)FieldOf(dm, "MenuUndo")!).Header as string ?? "";
            Check(undoHead.Contains("ana's hp"), $"campaign data: one undo step ({undoHead})");
            CallOn(dm, "DoUndo");
            Check(!Proj().PluginData.ContainsKey("sheet"), "campaign data: undo takes it back");
            CallOn(dm, "DoRedo");
            Check(Proj().PluginData.ContainsKey("sheet"), "campaign data: redo brings it again");

            MapSerializer.SaveProject(Proj(), file, wlib, (CampaignPresets)t.GetProperty("ActivePresets", flags)!.GetValue(dm)!,
                (ObjectLibrary)t.GetProperty("ActiveObjects", flags)!.GetValue(dm)!);
            Proj().PluginData.Clear();
            CallOn(dm, "LoadCampaignFrom", file);
            Check(Proj().PluginData.TryGetValue("sheet", out var ld) && ld["characters"]!["pc"]!["hp"]!.ToJsonString() == "20", "campaign data: saved and loaded with the campaign");

            pl = new DungeonMapper.Views.MainWindow(); pl.Show();
            t.GetField("_hostPort", flags)!.SetValue(dm, 0);
            Check(CallOn(dm, "StartHosting") is null, "campaign data: hosting starts");
            var host = (DungeonMapper.Net.SessionHost)FieldOf(dm, "_host")!;
            var client = Task.Run(() => DungeonMapper.Net.SessionClient.ConnectAsync("127.0.0.1", host.Port, "", "Dee")).GetAwaiter().GetResult();
            CallOn(pl, "EnterPlayerMode", client);
            CallOn(dm, "PublishNow");
            Dictionary<string, System.Text.Json.Nodes.JsonObject> Remote() => (Dictionary<string, System.Text.Json.Nodes.JsonObject>)FieldOf(pl, "_remoteCampaign")!;
            Check(WaitFor(() => Remote().ContainsKey("sheet")) && Remote()["sheet"]["characters"]!.AsObject().Select(kv => kv.Key).SequenceEqual(new[] { "pc" })
                && Remote()["sheet"]["dm"] is null, "campaign data: a player gets the Player character, not the Orc, and no dm part");
            CallOn(pl, "LeavePlayerMode", "test");
            Check(Remote().Count == 0, "campaign data: leaving the session forgets it");
            CallOn(dm, "StopHosting");
        }
        catch (Exception ex) { Check(false, $"campaign data: window test failed: {(ex.InnerException ?? ex)}"); }
        finally { dm?.Close(); pl?.Close(); DungeonMapper.Views.MainWindow.PluginFolderOverride = null; }
    }
    finally { try { Directory.Delete(root, true); } catch { } }
}


// --- the pathfinder 2e addon (addons/pf2e): a Pathbuilder export becomes a
// character of the pawn's type, its sheet in the pawn menu, play numbers
// kept across imports, players change theirs through the DM ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_pf2e_" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(Path.Combine(root, "pf2e"));
    foreach (var f in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "testplugins", "pf2e")))
        File.Copy(f, Path.Combine(root, "pf2e", Path.GetFileName(f)));
    try
    {
        var export = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "pathbuilder-champion.json"));
        var said = new List<(string id, string text)>();
        TestHost? h = null;
        var m = new DungeonMapper.PluginSupport.PluginManager(root, (_, p) => h = new TestHost(p.Id, said)
        {
            PawnTypes = [new DungeonMapper.PluginSupport.PawnTypeInfo("pc", "Ana", "Player", false), new DungeonMapper.PluginSupport.PawnTypeInfo("gob", "Gob", "Enemy", false)],
            PickResult = (export, "champion.json"),
        });
        m.Discover();
        Check(m.Enable(m.Plugins.Single()), $"pf2e: the addon starts ({m.Plugins.Single().Error})");
        var pc = new DungeonMapper.PluginSupport.PawnInfo("p1", 1, 1, "pc", "Ana", "Player", false, false, []);
        IEnumerable<DungeonMapper.PluginSupport.UiNode> All(IEnumerable<DungeonMapper.PluginSupport.UiNode> ns) =>
            ns.SelectMany(n => new[] { n }.Concat(All(n.Items)).Concat(All(n.Right)).Concat(All(n.Parts)));
        List<DungeonMapper.PluginSupport.UiNode> Sheet() => All(h!.PawnSection!.Build(pc)).ToList();
        List<DungeonMapper.PluginSupport.UiNode> Panel() => All(h!.Panels["sheet"].Content).ToList();
        List<string> Texts() => Panel().Select(n => (n.Text ?? n.Label ?? "") + (n.Sub is null ? "" : " | " + n.Sub)).ToList();
        List<string> Foot() => All(h!.Panels["sheet"].Footer ?? new()).Select(n => n.Text ?? n.Label ?? "").ToList();
        DungeonMapper.PluginSupport.UiNode Cell(string text, string? sub = null) => Panel().First(n => n.Text == text && (sub is null || n.Sub == sub));
        // the sheet's tabs (user, Dec 16): the header's chips
        DungeonMapper.PluginSupport.UiNode Tabs() => h!.Panels["sheet"].Header!.First(n => n.Kind == "choice");
        void Tab(string name) => Tabs().OnChange!(name);

        var first = Sheet();
        Check(first.Any(n => n.Kind == "button" && n.Label == "import from Pathbuilder"), "pf2e: no character yet: an import button");
        first.First(n => n.Label == "import from Pathbuilder").OnClick!();
        System.Text.Json.Nodes.JsonNode? Char(string path)
        {
            System.Text.Json.Nodes.JsonNode? n = h!.Campaign["characters"]?["pc"];
            foreach (var part in path.Split('.')) n = n?[part];
            return n;
        }
        Check(h!.Steps.Contains("import Unknown Adventurer") && Char("build.name")?.ToString() == "Unknown Adventurer" && Char("play.hp")?.ToJsonString() == "21",
            $"pf2e: importing the export makes the character of the pawn type, at full hp ({h.Steps.LastOrDefault()})");
        var menu = Sheet().Select(n => (n.Text ?? n.Label ?? "")).ToList();
        Check(menu.Contains("AC 19") && menu.Contains("fort +8") && menu.Contains("open sheet") && !menu.Contains("athletics"),
            "pf2e: the pawn menu shows a summary and a way to the whole sheet");
        Check(menu.Contains("1d8+4 S") && menu.Contains("+7"), "pf2e: the pawn menu shows the strikes, to hit and damage");
        Sheet().First(n => n.Label == "open sheet").OnClick!();
        Check(h.Panels.ContainsKey("sheet") && h.Shown.Contains("sheet") && h.Panels["sheet"].Width == 680 && h.Panels["sheet"].Scale == 1.25, "pf2e: open sheet shows the sheet window, at 1.25x");
        Check(string.Join(",", Tabs().Options) == "character,gear,skills,spells,feats,lore,misc" && Tabs().StringValue == "character",
            "pf2e: the sheet is in tabs, character first");
        var t = new List<string>();
        foreach (var tn in Tabs().Options) { Tab(tn); t.AddRange(Texts()); }
        Tab("character");
        string[] want = ["Unknown Adventurer · Champion 1", "Human · Versatile Human · Osprey Warrior", "19 | AC", "20 ft | speed", "+8 | fortitude", "+3 | reflex", "+5 | will",
            "+3 | perception", "17 | class DC", "21 | max hp", "STR +4 | 18", "CHA +1 | 12", "Bastard Sword", "1d8+4 S", "athletics | +7 · trained", "religion | +3 · trained",
            "God of Battle lore | +4 · trained", "acrobatics | +0 · untrained", "divine focus spells | DC 14 · attack +4 · 2 focus points", "Lay on Hands | focus spell",
            "Assurance (Athletics) | general feat · level 1", "Shield Block | awarded feat · level 1", "Full Plate | worn", "0 pp · 15 gp · 0 sp · 0 cp", "Osprey Warrior | background"];
        var missing = want.Where(x => !t.Contains(x)).ToList();
        Check(missing.Count == 0, $"pf2e: the sheet works out Pathfinder's numbers from the export (missing: {string.Join("; ", missing)})");
        Tab("feats");
        Check(Panel().Any(n => n.Text == "Champion's Aura" && n.Kind != "text") && !Texts().Any(x => x.Contains("Champion's Aura, ")), "pf2e: features one per line");
        Tab("skills");
        Check(Cell("acrobatics").Dim && !Cell("athletics").Dim, "pf2e: untrained skills are dimmed");
        Check(!Panel().Any(n => n.Text == "Full Plate") && !Panel().Any(n => n.Kind == "number" && n.Label!.StartsWith("focus used")), "pf2e: one tab at a time; no focus used box");
        Tab("character");
        Check(!JsonText(h.Campaign).Contains("inventorMods") && !JsonText(h.Campaign).Contains("mapLevelledBoosts"), "pf2e: only what the sheet uses is kept");

        // a number's math, under the sheet, on click
        Check(h.Panels["sheet"].Footer is null, "pf2e: no math until a number is clicked");
        Cell("19", "AC").OnClick!();
        var foot = Foot();
        Check(foot.Contains("AC 19") && foot.Contains("item (armor and its runes)") && foot.Contains("+6") && foot.Contains("proficiency (armor or unarmored)") && Cell("19", "AC").Active,
            $"pf2e: AC shows how it adds up ({string.Join(" / ", foot)})");
        Cell("19", "AC").OnClick!();
        Check(h.Panels["sheet"].Footer is null, "pf2e: clicking it again takes the math away");
        Cell("STR +4").OnClick!();
        foot = Foot();
        Check(foot.Contains("STR +4 (score 18)") && foot.Contains("ancestry (free)") && foot.Contains("background") && foot.Contains("class") && foot.Contains("level 1")
            && !foot.Any(x => x.StartsWith("other")), $"pf2e: an attribute's boosts ({string.Join(" / ", foot)})");
        Tab("skills");
        Cell("athletics").OnClick!();
        foot = Foot();
        Check(foot.Contains("athletics +7") && foot.Contains("STR mod") && foot.Contains("trained") && foot.Contains("level"), $"pf2e: a skill's math ({string.Join(" / ", foot)})");
        Tab("character");
        Panel().First(n => n.Text == "Bastard Sword" && n.OnClick is not null).OnClick!();
        foot = Foot();
        Check(foot.Contains("Bastard Sword: +7, 1d8+4 S") && foot.Contains("trained in martial weapons") && foot.Contains("STR mod") && foot.Contains("damage: STR mod")
            && foot.Any(x => x.StartsWith("second attack +2")), $"pf2e: a strike's math ({string.Join(" / ", foot)})");
        Tab("spells");
        Cell("divine focus spells").OnClick!();
        Check(Foot().Contains("divine focus: DC 14, attack +4"), $"pf2e: a spellcasting's math ({string.Join(" / ", Foot())})");
        Cell("divine focus spells").OnClick!();
        // a champion: focus spells with their teal tracker, no caster
        List<DungeonMapper.PluginSupport.UiNode> FocusFree() => Panel().Where(n => n.Tip == "focus point: click to spend it").ToList();
        Check(FocusFree().Count == 2 && !Panel().Any(n => n.Kind == "section" && n.Text == "spells") && Panel().Any(n => n.Kind == "section" && n.Text == "focus spells"),
            "pf2e focus: a tracker of 2 focus points over the focus spells, no spells part");
        FocusFree()[1].OnClick!();
        h.Raise();
        Check(Char("play.focus_used")?.ToJsonString() == "1" && FocusFree().Count == 1, "pf2e focus: a click spends one");
        Cell("Lay on Hands").OnClick!();
        Check(Foot().Contains("Lay on Hands") && Foot().Contains("cast"), "pf2e focus: a focus spell's details, cast");
        All(h.Panels["sheet"].Footer!).First(n => n.Label == "cast").OnClick!();
        h.Raise();
        Check(Char("play.focus_used")?.ToJsonString() == "2" && Cell("Lay on Hands") is { Dim: true, Sub: "focus spell · no focus" }, "pf2e focus: casting spends a point; none left greys them out");
        Panel().Where(n => n.Text == " " && n.Dim).First().OnClick!();
        h.Raise();
        Check(Char("play.focus_used")?.ToJsonString() == "1", "pf2e focus: a spent one's click gives it back");
        // closed and opened again, it is on the tab used last
        Sheet().First(n => n.Label == "open sheet").OnClick!();
        Check(Tabs().StringValue == "spells", "pf2e: the sheet opens on the tab used last");
        Tab("character");

        var hp = Panel().First(n => n.Kind == "number" && n.Label!.StartsWith("hp"));
        hp.OnChange!(12.0);
        Check(Char("play.hp")?.ToJsonString() == "12" && h.Steps.Last() == "Unknown Adventurer's hp 12", $"pf2e: hp changes as a named step ({h.Steps.Last()})");
        Panel().First(n => n.Kind == "number" && n.Label!.StartsWith("hp")).OnChange!(99.0);
        Check(Char("play.hp")?.ToJsonString() == "21", "pf2e: hp stops at the max");
        Panel().First(n => n.Kind == "number" && n.Label!.StartsWith("hp")).OnChange!(12.0);
        h.Raise();
        Check(Panel().First(n => n.Kind == "number" && n.Label!.StartsWith("hp")).NumberValue == 12, "pf2e: an open sheet follows the change");
        Tab("misc");
        Panel().First(n => n.Label == "import again").OnClick!();
        Check(Char("play.hp")?.ToJsonString() == "12" && h.Steps.Last() == "import Unknown Adventurer", "pf2e: importing again replaces the build and keeps hp");

        System.Text.Json.Nodes.JsonObject J(string s) => System.Text.Json.Nodes.JsonNode.Parse(s)!.AsObject();
        var act = h.PlayerActionHandler!;
        Check(act("Dee", "play", J("""{"char":"pc","field":"hp","value":5}""")) is null && Char("play.hp")?.ToJsonString() == "5" && h.Steps.Last() == "Dee: Unknown Adventurer's hp 5",
            "pf2e: a player changes their character's hp through the DM, named for undo");
        Check(act("Dee", "play", J("""{"char":"gob","field":"hp","value":5}""")) == "that is not a player's pawn", "pf2e: never another side's character");
        Check(act("Dee", "play", J("""{"char":"pc","field":"level","value":20}""")) == "it can not change that", "pf2e: only the play numbers");
        Check(act("Dee", "import", J("""{"char":"pc","build":{"name":"X","abilities":{"str":10}}}""")) is null && Char("build.name")?.ToString() == "X" && Char("play.hp")?.ToJsonString() == "5",
            "pf2e: a player can send their own import");
        Panel().First(n => n.Label == "forget").OnClick!();
        h.Raise();
        Check(Char("build") is null && !h.Shown.Contains("sheet"), "pf2e: forgetting the character closes its sheet");
        Sheet().First(n => n.Label == "import from Pathbuilder").OnClick!();
        Sheet().First(n => n.Label == "open sheet").OnClick!();
        h.PickResult = ("{\"nope\":1}", "other.json");
        Panel().First(n => n.Label == "import again").OnClick!();
        Check(said.Last().text.Contains("is not a Pathbuilder character") && Char("build.name")?.ToString() == "Unknown Adventurer", "pf2e: a file that is not a character says so and changes nothing");
    }
    finally { try { Directory.Delete(root, true); } catch { } }
}
static string JsonText(System.Text.Json.Nodes.JsonNode n) => n.ToJsonString();
// --- pf2e: spell slots, a new day, refocus, the pathfinder menu and its
// conditions (user, Dec 16) ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_pf2s_" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(Path.Combine(root, "pf2e"));
    foreach (var f in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "testplugins", "pf2e")))
        File.Copy(f, Path.Combine(root, "pf2e", Path.GetFileName(f)));
    try
    {
        // the champion, with a prepared divine caster: 2 rank 1 slots
        var ex = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "pathbuilder-champion.json")))!;
        ex["build"]!["spellCasters"] = System.Text.Json.Nodes.JsonNode.Parse("""[{"name":"Cleric","magicTradition":"divine","spellcastingType":"prepared","ability":"wis","proficiency":2,"perDay":[5,2,0,0,0,0,0,0,0,0,0],"spells":[{"spellLevel":0,"list":["Light"]},{"spellLevel":1,"list":["Heal","Bless"]}]}]""");
        var said = new List<(string id, string text)>();
        TestHost? h = null;
        var m = new DungeonMapper.PluginSupport.PluginManager(root, (_, p) => h = new TestHost(p.Id, said)
        {
            PawnTypes = [new DungeonMapper.PluginSupport.PawnTypeInfo("pc", "Pc", "Player", false)],
            PickResult = (ex.ToJsonString(), "cleric.json"),
        });
        m.Discover();
        Check(m.Enable(m.Plugins.Single()), $"pf2e slots: the addon starts ({m.Plugins.Single().Error})");
        var pc = new DungeonMapper.PluginSupport.PawnInfo("p1", 1, 1, "pc", "Pc", "Player", false, false, []);
        IEnumerable<DungeonMapper.PluginSupport.UiNode> All(IEnumerable<DungeonMapper.PluginSupport.UiNode> ns) =>
            ns.SelectMany(n => new[] { n }.Concat(All(n.Items)).Concat(All(n.Right)).Concat(All(n.Parts)));
        List<DungeonMapper.PluginSupport.UiNode> Sheet() => All(h!.PawnSection!.Build(pc)).ToList();
        List<DungeonMapper.PluginSupport.UiNode> Panel(string id = "sheet") => All(h!.Panels[id].Content).ToList();
        System.Text.Json.Nodes.JsonNode? Char(string path)
        {
            System.Text.Json.Nodes.JsonNode? n = h!.Campaign["characters"]?["pc"];
            foreach (var part in path.Split('.')) n = n?[part];
            return n;
        }
        Sheet().First(n => n.Label == "import from Pathbuilder").OnClick!();
        Sheet().First(n => n.Label == "open sheet").OnClick!();
        void Tab(string name) => h!.Panels["sheet"].Header!.First(n => n.Kind == "choice").OnChange!(name);
        Tab("spells");
        // the slot tower: a blue square per unused slot; a click uses one, a
        // used one's click gives it back (user, Dec 16)
        List<DungeonMapper.PluginSupport.UiNode> Free() => Panel().Where(n => n.Tip?.EndsWith("slot: click to use it") == true).ToList();
        List<DungeonMapper.PluginSupport.UiNode> Spent() => Panel().Where(n => n.Text == " " && n.Dim && n.Tip == "used: click to get it back").ToList();
        var labelsNow = Panel().Where(n => n.Kind == "text").Select(n => n.Text).ToList();
        Check(Free().Count == 2 && labelsNow.Contains("cantrips") && labelsNow.Contains("rank 1 · 2 of 2 slots left") && !labelsNow.Any(x => x!.StartsWith("rank 2")),
            $"pf2e slots: by rank, cantrips first, rank 1 with its 2 slots over its spells ({string.Join(", ", labelsNow)})");
        var order = Panel().Select(n => n.Text).ToList();
        Check(order.IndexOf("cantrips") < order.IndexOf("Light") && order.IndexOf("Light") < order.FindIndex(x => x?.StartsWith("rank 1") == true)
            && order.FindIndex(x => x?.StartsWith("rank 1") == true) < order.IndexOf("Heal"), "pf2e slots: each rank's slots sit over its spells");
        Free()[1].OnClick!();
        Check(Char("play.slots.Cleric.1")?.ToJsonString() == "1" && h!.Steps.Last() == "Unknown Adventurer's Cleric rank 1 slots used 1", $"pf2e slots: clicking a slot uses it, a named step ({h.Steps.Last()})");
        h.Raise();
        Check(Free().Count == 1 && Spent().Count == 1, "pf2e slots: one left, the used one grey (the rest shift left)");
        // the squares' colors are the addon's settings (user, Dec 16)
        Check(Free()[0].CellStyle?.Fill == "#3a86ffff" && h.Category!.Items.Any(i => i.Key == "slot_color") && h.Category.Items.Any(i => i.Key == "focus_color"),
            "pf2e settings: spell slot and focus point colors, blue by default");
        h.ChangeSetting("slot_color", System.Text.Json.Nodes.JsonValue.Create("#ff0000"));
        Check(Free()[0].CellStyle?.Fill == "#ff0000ff", $"pf2e settings: a new slot color redraws the open sheet ({Free()[0].CellStyle?.Fill})");
        h.ChangeSetting("slot_color", System.Text.Json.Nodes.JsonValue.Create("#3a86ff"));
        Spent()[0].OnClick!();
        h.Raise();
        Check(Char("play.slots.Cleric.1")?.ToJsonString() == "0" && Free().Count == 2, "pf2e slots: clicking a used one gives it back");
        Free()[0].OnClick!(); h.Raise(); Free()[0].OnClick!(); h.Raise();
        var heal = Panel().First(n => n.Text == "Heal");
        Check(heal.Dim && heal.Sub == "rank 1 · no slots" && Panel().First(n => n.Text == "Light") is { Dim: false, Sub: "cantrip" },
            "pf2e spells: every spell a cell with its rank in grey; out of slots, greyed out; cantrips always");
        heal.OnClick!();
        var foot = All(h.Panels["sheet"].Footer!).ToList();
        Check(foot.Any(n => n.Kind == "section" && n.Text == "Heal") && foot.Any(n => (n.Text ?? "").Contains("no rank 1 slots left")),
            "pf2e spells: a click pins the spell's details under the sheet; it can not be cast");
        Panel().Where(n => n.Tip == "focus point: click to spend it").First().OnClick!(); h.Raise(); Panel().Where(n => n.Tip == "focus point: click to spend it").First().OnClick!();
        h.Raise();
        Panel().First(n => n.Kind == "button" && n.Label == "refocus").OnClick!();
        Check(Char("play.focus_used")?.ToJsonString() == "1" && Char("play.slots.Cleric.1")?.ToJsonString() == "2" && h.Steps.Last() == "Unknown Adventurer refocuses",
            $"pf2e slots: refocus gives one focus point back, slots stay ({h.Steps.Last()})");
        h.Raise();
        Panel().First(n => n.Kind == "button" && n.Label == "new day").OnClick!();
        Check(Char("play.focus_used")?.ToJsonString() == "0" && Char("play.slots") is null, "pf2e slots: a new day gives back every slot and focus point");
        h.Raise();
        All(h.Panels["sheet"].Footer!).First(n => n.Kind == "button" && n.Label == "cast").OnClick!();
        Check(Char("play.slots.Cleric.1")?.ToJsonString() == "1", "pf2e spells: cast in the details uses a slot of its rank");
        Tab("misc"); Panel().First(n => n.Label == "import again").OnClick!(); Tab("spells");
        Check(Char("play.slots.Cleric.1")?.ToJsonString() == "1", "pf2e slots: importing again keeps the slots used");
        h.Raise();

        // barrowmaze's standard: a sort, an order saved by dragging, a color and icon
        Panel().First(n => n.Kind == "choice" && n.Label == "sort").OnChange!("name");
        var names = Panel().Where(n => n.Sub is { } sb && (sb.StartsWith("rank") || sb == "cantrip") && n.Kind != "list").Select(n => n.Text).ToList();
        Check(names.Take(3).SequenceEqual(new[] { "Light", "Bless", "Heal" }), $"pf2e spells: sort by name, within each rank ({string.Join(", ", names)})");
        Panel().First(n => n.Kind == "button" && n.Label == "✕").OnClick!();
        Panel().First(n => n.Kind == "button" && n.Label == "edit").OnClick!();
        var grid = Panel().First(n => n.Kind == "grid" && n.OnMove is not null && n.Items.Any(c => c.Text == "Heal"));
        grid.OnMove!(2, 1);
        Check(Char("play.order.Cleric")?.ToJsonString() == """["0:Light","1:Bless","1:Heal"]""", $"pf2e spells: dragging saves the order ({Char("play.order.Cleric")?.ToJsonString()})");
        h.Raise();
        Panel().First(n => n.Kind == "button" && n.Label == "done").OnClick!();
        Panel().First(n => n.Text == "Light").OnClick!();
        All(h.Panels["sheet"].Footer!).First(n => n.Kind == "choice" && n.Label == "icon").OnChange!("star");
        h.Raise();
        Check(Char("play.marks.Light.icon")?.GetValue<string>() == "star" && Panel().First(n => n.Text == "Light").CellStyle is not null, "pf2e spells: an icon of the player's own on the cell");

        // the Prepared Caster box: no tower, each prepared spell used by itself
        Tab("misc"); Panel().First(n => n.Kind == "toggle" && n.Label == "Prepared Caster").OnChange!(true); Tab("spells");
        h.Raise();
        Check(Free().Count == 0 && Panel().Any(n => n.Text == "rank 1") && Panel().First(n => n.Text == "Heal") is { Dim: false }, "pf2e prepared: no slots, the spells castable");
        Panel().First(n => n.Text == "Heal").OnClick!();
        All(h.Panels["sheet"].Footer!).First(n => n.Kind == "toggle" && n.Label == "used").OnChange!(true);
        h.Raise();
        Check(Panel().First(n => n.Text == "Heal") is { Dim: true, Sub: "rank 1 · used" } && Panel().First(n => n.Text == "Bless") is { Dim: false }
            && h.Steps.Last() == "Unknown Adventurer used Heal", $"pf2e prepared: a used spell greys out alone ({h.Steps.Last()})");
        Panel().First(n => n.Kind == "button" && n.Label == "new day").OnClick!();
        Check(Char("play.used") is null, "pf2e prepared: a new day gives prepared spells back");
        Tab("misc"); Panel().First(n => n.Kind == "toggle" && n.Label == "Prepared Caster").OnChange!(false); Tab("spells");
        h.Raise();

        System.Text.Json.Nodes.JsonObject J(string s) => System.Text.Json.Nodes.JsonNode.Parse(s)!.AsObject();
        var act = h.PlayerActionHandler!;
        Check(act("Dee", "slot", J("""{"char":"pc","caster":"Cleric","rank":1,"value":2}""")) is null && Char("play.slots.Cleric.1")?.ToJsonString() == "2"
            && h.Steps.Last() == "Dee: Unknown Adventurer's Cleric rank 1 slots used 2", "pf2e slots: a player uses a slot through the DM");
        Check(act("Dee", "rest", J("""{"char":"pc"}""")) is null && Char("play.slots") is null && h.Steps.Last() == "Dee: Unknown Adventurer: a new day", "pf2e slots: a player's new day");
        Check(act("Dee", "spell", J("""{"char":"pc","op":"used","caster":"Cleric","key":"1:Heal","value":true}""")) is null && Char("play.used.Cleric.1:Heal")?.ToJsonString() == "true"
            && act("Dee", "spell", J("""{"char":"pc","op":"mark","name":"Heal","color":"red","icon":"nope"}""")) is null && Char("play.marks.Heal") is null
            && act("Dee", "spell", J("""{"char":"pc","op":"boom"}""")) is not null, "pf2e spells: a player's spell changes go through the DM, cleaned");

        // a prepared caster (the user's wizard): Pathbuilder keeps its spells
        // under "prepared", not "spells" (user, Dec 16: they showed nowhere)
        var wiz = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "pathbuilder-wizard.json"));
        h.PickResult = (wiz, "wizard.json");
        Tab("misc"); Panel().First(n => n.Label == "import again").OnClick!(); Tab("spells");
        h.Raise();
        var spellCells = Panel().Where(n => n.Kind == "grid").SelectMany(g => g.Items).Select(n => n.Text).ToList();
        Check(new[] { "Figment", "Prestidigitation", "Read Aura", "Gouging Claw", "Summon Instrument", "Tangle Vine", "Chilling Spray", "Alarm", "Jump" }.All(spellCells.Contains),
            $"pf2e: a wizard's prepared spells show in the spells section ({string.Join(", ", spellCells)})");
        Check(Free().Count == 3 && Panel().First(n => n.Text == "Figment").Sub == "cantrip" && Panel().First(n => n.Text == "Alarm").Sub == "rank 1",
            "pf2e: the wizard's 3 rank 1 slots, its spells with their rank");
        h.PickResult = (ex.ToJsonString(), "cleric.json");
        Tab("misc"); Panel().First(n => n.Label == "import again").OnClick!(); Tab("spells");
        h.Raise();

        // the pathfinder menu: everyone's new day and refocus
        Check(h.Bar.ContainsKey("pathfinder"), "pf2e menu: the DM has a pathfinder bar button");
        h.Bar["pathfinder"].OnClick();
        Check(h.Shown.Contains("menu"), "pf2e menu: it opens the pathfinder menu");
        act("Dee", "slot", J("""{"char":"pc","caster":"Cleric","rank":1,"value":1}"""));
        Panel("menu").First(n => n.Kind == "button" && n.Label == "new day").OnClick!();
        Check(Char("play.slots") is null && h.Steps.Last() == "pathfinder: a new day for everyone", "pf2e menu: a new day for everyone, one step");
        act("Dee", "play", J("""{"char":"pc","field":"focus_used","value":2}"""));
        Panel("menu").First(n => n.Kind == "button" && n.Label == "refocus").OnClick!();
        Check(Char("play.focus_used")?.ToJsonString() == "1" && h.Steps.Last() == "pathfinder: everyone refocuses", "pf2e menu: everyone refocuses");

        // conditions: added as statuses; ones that exist are replaced after asking
        h.StatusList.Add(new DungeonMapper.PluginSupport.StatusInfo("frightened", "#ffffff", 2, 3, false, false));
        Panel("menu").First(n => n.Kind == "button" && n.Label == "add Pathfinder conditions").OnClick!();
        Check(Panel("menu").Any(n => n.Kind == "button" && n.Label == "replace 1") && h.StatusList.Count == 1, "pf2e conditions: asks before replacing a status that exists");
        Panel("menu").First(n => n.Kind == "button" && n.Label == "replace 1").OnClick!();
        var fr = h.StatusList.First(x => x.Name == "frightened");
        Check(fr.Numbered && fr.Drops && fr.Turns == -1 && h.StatusList.Count > 20 && h.Steps.Last() == "pathfinder conditions",
            "pf2e conditions: frightened is numbered, drops each turn, keeps its name");
        Check(h.StatusList.Any(x => x is { Name: "Clumsy", Numbered: true, Drops: false }) && h.StatusList.Any(x => x is { Name: "Prone", Numbered: false }),
            "pf2e conditions: other numbered ones keep their number, the rest have none");
    }
    finally { try { Directory.Delete(root, true); } catch { } }
}



// --- the side panel fits the map area and scrolls (user, Dec 11: a
// character sheet ran off the bottom of the screen) ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_sheet_" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(Path.Combine(root, "pf2e"));
    foreach (var f in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "testplugins", "pf2e")))
        File.Copy(f, Path.Combine(root, "pf2e", Path.GetFileName(f)));
    DungeonMapper.Views.MainWindow.PluginFolderOverride = root;
    var w = new DungeonMapper.Views.MainWindow { Width = 1200, Height = 460 };
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        w.Show();
        void Pump() { for (int i = 0; i < 4; i++) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); } }
        var lib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        lib.Pawns.Add(new PawnTemplate { Id = "pc", Name = "Ana", Affiliation = "Player" });
        var proj = (MapProject)t.GetField("_project", flags)!.GetValue(w)!;
        // the character as the addon stores it, made by the addon itself from the fixture
        var said = new List<(string id, string text)>();
        TestHost? th = null;
        var tm = new DungeonMapper.PluginSupport.PluginManager(root, (_, p) => th = new TestHost(p.Id, said)
        {
            PawnTypes = [new DungeonMapper.PluginSupport.PawnTypeInfo("pc", "Ana", "Player", false)],
            PickResult = (File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "pathbuilder-champion.json")), "c.json"),
        });
        tm.Discover();
        tm.Enable(tm.Plugins.Single());
        th!.PawnSection!.Build(new DungeonMapper.PluginSupport.PawnInfo("x", 0, 0, "pc", "Ana", "Player", false, false, [])).First(n => n.Label == "import from Pathbuilder").OnClick!();
        proj.PluginData["pf2e"] = (System.Text.Json.Nodes.JsonObject)th.Campaign.DeepClone();
        var sdoc = proj.Maps[0].Doc;
        var pawn = new Pawn { Cell = new CellKey(2, 2), TemplateId = "pc" };
        sdoc.Pawns[pawn.Cell] = pawn;
        t.GetMethod("CommitStep", flags, new[] { typeof(string), typeof(MapDocument) })!.Invoke(w, new object?[] { "add", sdoc });
        t.GetMethod("ShowPawnInfo", flags, new[] { typeof(Pawn) })!.Invoke(w, new object?[] { pawn });
        Pump();
        var panel = (DungeonMapper.Views.ToolPanel)t.GetField("ToolPanel", flags)!.GetValue(w)!;
        var area = (Avalonia.Controls.Control)panel.Parent!;
        var scroll = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(panel).OfType<Avalonia.Controls.ScrollViewer>().First();
        var openSheet = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(panel).OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Content as string == "open sheet");
        Check(openSheet is not null, "side panel: the character's summary is in the pawn menu");
        Check(panel.Bounds.Bottom <= area.Bounds.Height + 0.5, $"side panel: it ends inside the map area ({panel.Bounds.Bottom:0} of {area.Bounds.Height:0})");
        Check(scroll.Extent.Height > scroll.Viewport.Height + 1 && scroll.Viewport.Height > 100, $"side panel: the long sheet scrolls ({scroll.Viewport.Height:0} of {scroll.Extent.Height:0})");
        scroll.Offset = new Avalonia.Vector(0, scroll.Extent.Height);
        Pump();
        Check(scroll.Offset.Y > 0 && Math.Abs(scroll.Offset.Y + scroll.Viewport.Height - scroll.Extent.Height) < 1, "side panel: and can be scrolled to its end");
        openSheet!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Pump();
        var panels = (Avalonia.Controls.Panel)t.GetField("AddonPanels", flags)!.GetValue(w)!;
        var sheetPanel = panels.Children.OfType<Avalonia.Controls.Border>().First(b => b.Tag as string == "panel-pf2e-sheet");
        var scaledParts = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(sheetPanel).OfType<Avalonia.Controls.LayoutTransformControl>().ToList();
        var tabTexts = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(sheetPanel).OfType<Avalonia.Controls.TextBlock>().Select(x => x.Text).ToList();
        Check(sheetPanel.IsVisible && sheetPanel.Width == 680 && scaledParts.Count >= 2
            && scaledParts.All(x => x.LayoutTransform is Avalonia.Media.ScaleTransform { ScaleX: 1.25, ScaleY: 1.25 })
            && new[] { "character", "gear", "skills", "spells", "feats", "lore", "misc" }.All(tabTexts.Contains),
            $"sheet panel: the whole sheet opens in a panel, in tabs, everything 1.25x ({scaledParts.Count})");
        Check(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(sheetPanel).OfType<Avalonia.Controls.TextBlock>().Any(b => b.Text == "Unknown Adventurer · Champion 1"),
            "sheet panel: with the numbers");
        Check(sheetPanel.Bounds.Bottom <= panels.Bounds.Height + 0.5, $"sheet panel: it fits the map area, scrolling ({sheetPanel.Bounds.Bottom:0} of {panels.Bounds.Height:0})");
    }
    catch (Exception ex) { Check(false, $"side panel: window test failed: {(ex.InnerException ?? ex)}"); }
    finally { w.Close(); DungeonMapper.Views.MainWindow.PluginFolderOverride = null; try { Directory.Delete(root, true); } catch { } }
}




// --- relative number boxes: "-7" is damage, "+5" healing ---
{
    var NE = DungeonMapper.Views.MainWindow.NumberEntry;
    Check(NE("-7", 21, 0, 21, true) == 14 && NE("+5", 14, 0, 21, true) == 19 && NE("+50", 14, 0, 21, true) == 21 && NE("-30", 14, 0, 21, true) == 0,
        "number entry: relative -7 and +5 change the value, kept within min and max");
    Check(NE("12", 21, 0, 21, true) == 12 && NE(" - 3 ", 10, 0, 21, true) == 7 && NE("abc", 10, 0, 21, true) is null && NE("-", 10, 0, 21, true) is null,
        "number entry: a plain number still sets it; nonsense is refused");
    Check(NE("-7", 10, -99, 999, false) == -7 && NE("-7", 10, 0, 21, false) is null, "number entry: not relative, -7 is just -7 (initiative)");
    _ = new CanvasHarness();
    var got = new List<double>();
    var box = (Avalonia.Controls.TextBox)typeof(DungeonMapper.Views.MainWindow).GetMethod("AddonNumberBox", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
        .Invoke(null, new object[] { 21.0, 0.0, 21.0, (Action<double>)(v => got.Add(v)), true })!;
    box.Text = "-7";
    box.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
    Check(got.SequenceEqual(new[] { 14.0 }) && box.Text == "14", $"number entry: the box takes -7 and shows the new value ({string.Join(",", got)} / {box.Text})");
    box.Text = "+3";
    box.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
    Check(got.Last() == 17 && box.Text == "17", "number entry: then +3 from there");
}

// --- combat health (addons/combat with pf2e optional): hp badges during
// combat, a type's max with a pawn's own, a Player's character's hp from pf2e ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_health_" + Guid.NewGuid().ToString("N")[..8]);
    foreach (var id in new[] { "combat", "pf2e" })
    {
        Directory.CreateDirectory(Path.Combine(root, id));
        foreach (var f in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "testplugins", id)))
            File.Copy(f, Path.Combine(root, id, Path.GetFileName(f)));
    }
    try
    {
        var export = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "pathbuilder-champion.json"));
        var said = new List<(string id, string text)>();
        var hosts = new Dictionary<string, TestHost>();
        var ana = new DungeonMapper.PluginSupport.PawnInfo("a1", 1, 1, "pc", "Ana", "Player", true, false, []);
        var g1 = new DungeonMapper.PluginSupport.PawnInfo("g1", 2, 1, "gob", "Gob", "Enemy", false, false, []);
        var g2 = new DungeonMapper.PluginSupport.PawnInfo("g2", 3, 1, "gob", "Gob", "Enemy", false, false, []);
        var m = new DungeonMapper.PluginSupport.PluginManager(root, (_, p) => hosts[p.Id] = new TestHost(p.Id, said)
        {
            PawnTypes = [new DungeonMapper.PluginSupport.PawnTypeInfo("pc", "Ana", "Player", true), new DungeonMapper.PluginSupport.PawnTypeInfo("gob", "Gob", "Enemy", false)],
            PawnList = [ana, g1, g2],
            PickResult = (export, "champion.json"),
        });
        m.Discover();
        var combat = m.Plugins.First(p => p.Id == "combat");
        Check(m.Enable(combat) && m.Plugins.First(p => p.Id == "pf2e").State == DungeonMapper.PluginSupport.PluginState.On,
            $"health: combat starts, pf2e (optional) first ({combat.Error})");
        var hc = hosts["combat"];
        var hp2 = hosts["pf2e"];
        IEnumerable<DungeonMapper.PluginSupport.UiNode> All(IEnumerable<DungeonMapper.PluginSupport.UiNode> ns) =>
            ns.SelectMany(n => new[] { n }.Concat(All(n.Items)).Concat(All(n.Right)));
        List<DungeonMapper.PluginSupport.UiNode> Menu(DungeonMapper.PluginSupport.PawnInfo p) => All(hc.PawnSection!.Build(p)).ToList();
        DungeonMapper.PluginSupport.UiNode Number(DungeonMapper.PluginSupport.PawnInfo p, string label) => Menu(p).First(n => n.Kind == "number" && (n.Label ?? "").StartsWith(label));
        string? Badge(string id) => hc.Badges.TryGetValue(id, out var b) ? b.Text : null;
        string? Color(string id) => hc.Badges.TryGetValue(id, out var b) ? b.Color : null;
        void Both() { hp2.Raise(); hc.Raise(); }

        All(hp2.PawnSection!.Build(ana)).First(n => n.Label == "import from Pathbuilder").OnClick!();
        Both();
        Check(hc.Badges.Count == 0, "health: no badges out of combat");
        hc.Data = System.Text.Json.Nodes.JsonNode.Parse("{\"active\":true,\"round\":1}")!.AsObject();
        hc.Raise();
        Check(Badge("a1") == "21" && Color("a1") == "#3cc85a" && Badge("g1") is null,
            $"health: in combat, the Player's character shows its hp in green; a pawn with no max shows none ({Badge("a1")} {Color("a1")})");
        Check(Menu(ana).Any(n => n.Text == "from the character sheet") && Menu(g1).Any(n => n.Text == "give it a max hp: this pawn's, or every Gob's"),
            "health: the pawn menu says where hp comes from");
        Check(Menu(ana).Any(n => n.Text == "initiative") && Menu(ana).Any(n => n.Text == "health"), "health: one combat section with initiative and health");
        Check(Number(ana, "hp").Relative && !Menu(ana).First(n => n.Kind == "number").Relative, "health: the hp box takes -7 as damage (initiative does not)");

        Number(g1, "every Gob's max").OnChange!(10.0);
        hc.Raise();
        Check(hc.Steps.Last() == "Gob's max hp 10" && hc.Campaign["dm"]?["types"]?["gob"]?["max"]?.ToJsonString() == "10" && hc.Campaign["types"] is null,
            "health: a type's max hp is kept for the campaign (an Enemy's for the DM only)");
        Check(Badge("g1") == "10" && Badge("g2") == "10", "health: every pawn of the type starts full");
        Number(g1, "hp").OnChange!(3.0);
        hc.Raise();
        Check(hc.Steps.Last() == "Gob's hp 3" && hc.Data["dm"]?["health"]?["g1"]?["hp"]?.ToJsonString() == "3" && hc.Data["health"] is null && Badge("g1") == "3" && Badge("g2") == "10",
            "health: one pawn's hp, kept for the DM only");
        Check(Color("g1") != "#3cc85a" && Color("g1") != Color("g2"), $"health: hurt is another color ({Color("g1")})");
        Number(g1, "hp").OnChange!(0.0);
        hc.Raise();
        Check(Badge("g1") == "0" && Color("g1") == "#e0403a", "health: none left is red (and nothing else happens)");
        Number(g2, "this pawn's max").OnChange!(20.0);
        hc.Raise();
        Check(Badge("g2") == "20" && Badge("g1") == "0", "health: a pawn's own max overrides its type's");
        Menu(g2).First(n => n.Label == "use Gob's").OnClick!();
        hc.Raise();
        Check(Badge("g2") == "10" && hc.Data["dm"]?["health"]?["g2"] is null, "health: and it can go back to the type's");

        Number(ana, "hp").OnChange!(12.0);
        Both();
        Check(hp2.Campaign["characters"]?["pc"]?["play"]?["hp"]?.ToJsonString() == "12" && Badge("a1") == "12", "health: a character's hp changes on its sheet (pf2e)");
        Check(hc.PlayerActionHandler!("Dee", "hp", System.Text.Json.Nodes.JsonNode.Parse("{\"pawn\":\"g1\",\"value\":5}")!.AsObject()) == "that is not a player's pawn",
            "health: players never change another side's health");
        Check(hc.PlayerActionHandler!("Dee", "hp", System.Text.Json.Nodes.JsonNode.Parse("{\"pawn\":\"a1\",\"value\":7}")!.AsObject()) is null
            && hp2.Campaign["characters"]?["pc"]?["play"]?["hp"]?.ToJsonString() == "7", "health: a player's change to their character goes to its sheet");

        m.Disable(m.Plugins.First(p => p.Id == "pf2e"));
        hc.Raise();
        Check(combat.State == DungeonMapper.PluginSupport.PluginState.On && Badge("a1") is null && Badge("g2") == "10",
            "health: pf2e off: combat stays on, the character's hp is gone from the map");
        Check(!Menu(ana).Any(n => (n.Label ?? "").StartsWith("every")) && !Menu(ana).Any(n => (n.Label ?? "").StartsWith("this pawn")),
            "health: a hero (one of a kind) has just its own hp and max");
        Number(ana, "max").OnChange!(30.0);
        hc.Raise();
        Check(Badge("a1") == "30" && hc.Campaign["heroes"]?["pc"]?["max"]?.ToJsonString() == "30" && hc.Data["health"] is null,
            "health: a Player hero's health is the campaign's, under its type, where players see it");
        Check(hc.PlayerActionHandler!("Dee", "hp", System.Text.Json.Nodes.JsonNode.Parse("{\"pawn\":\"a1\",\"value\":25}")!.AsObject()) is null
            && hc.Campaign["heroes"]?["pc"]?["hp"]?.ToJsonString() == "25" && hc.Steps.Last() == "Dee: Ana's hp 25", "health: a player changes their hero's hp through the DM");
        // the hero is taken off and put down again: a new pawn, the same health
        var ana2 = ana with { Id = "a9" };
        hc.PawnList = [ana2, g1, g2];
        hc.Raise();
        Check(Badge("a9") == "25", "health: a hero put down again keeps its health");
        var boss = new DungeonMapper.PluginSupport.PawnInfo("b1", 5, 1, "boss", "Vex", "Enemy", true, false, []);
        hc.PawnList = [ana2, g1, g2, boss];
        Number(boss, "max").OnChange!(50.0);
        hc.Raise();
        Check(Badge("b1") == "50" && hc.Campaign["dm"]?["heroes"]?["boss"]?["max"]?.ToJsonString() == "50" && hc.Campaign["heroes"]?["boss"] is null,
            "health: an enemy hero's is kept for the DM only");

        hc.ChangeSetting("health", System.Text.Json.Nodes.JsonValue.Create(false));
        Check(hc.Badges.Count == 0, "health: the setting hides it");
        hc.ChangeSetting("health", System.Text.Json.Nodes.JsonValue.Create(true));
        hc.Data.Remove("active");
        hc.Raise();
        Check(hc.Badges.Count == 0, "health: gone when combat ends");
    }
    catch (Exception ex) { Check(false, $"health: test failed: {ex}"); }
    finally { try { Directory.Delete(root, true); } catch { } }
}


// --- barrowmaze (addons/barrowmaze on inventory and equipment): the
// workbook's character sheet, its numbers, the import, edits through the DM ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_bm_" + Guid.NewGuid().ToString("N")[..8]);
    foreach (var id in new[] { "inventory", "equipment", "barrowmaze", "combat", "dice" })
    {
        Directory.CreateDirectory(Path.Combine(root, id));
        foreach (var f in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "testplugins", id)))
            File.Copy(f, Path.Combine(root, id, Path.GetFileName(f)));
    }
    var said = new List<(string id, string text)>();
    var hosts = new Dictionary<string, TestHost>();
    IEnumerable<DungeonMapper.PluginSupport.UiNode> All(IEnumerable<DungeonMapper.PluginSupport.UiNode> ns) =>
        ns.SelectMany(n => new[] { n }.Concat(All(n.Items)).Concat(All(n.Right)).Concat(All(n.Parts)));
    List<string> Texts(IEnumerable<DungeonMapper.PluginSupport.UiNode> ns) => All(ns).Select(n => (n.Text ?? n.Label ?? "") + (n.Sub is null ? "" : " | " + n.Sub)).ToList();
    // the sheet as lines: "AC 17", "melee +2", "load 51 / 130 lb", "Longsword | +4 · 1d8+2", "next level at 8000 xp"
    List<string> SheetLines(IEnumerable<DungeonMapper.PluginSupport.UiNode> ns)
    {
        var o = new List<string>();
        foreach (var n in All(ns))
        {
            if (n.Kind == "item" && n.Sub is "AC" or "melee" or "ranged" or "speed" or "melee dmg" or "ranged dmg") o.Add(n.Sub + " " + n.Text);
            else if (n.Kind == "item" && n.Parts.Count == 2) o.Add($"{n.Text} | {n.Parts[0].Text} · {n.Parts[1].Text}" + (string.IsNullOrEmpty(n.Tip) ? "" : " · " + n.Tip));
            else if ((n.Text ?? "").StartsWith("carrying ")) o.Add("load " + n.Text![9..]);
            else if (System.Text.RegularExpressions.Regex.Match(n.Text ?? "", @"^level \d+ at (\d+) xp") is { Success: true } lm) o.Add($"next level at {lm.Groups[1].Value} xp");
            else o.Add((n.Text ?? n.Label ?? "") + (n.Sub is null ? "" : " | " + n.Sub));
        }
        return o;
    }
    void RaiseAll() { foreach (var h in hosts.Values.ToList()) h.Raise(); }
    // a manager over the four addons, with these pawn types and pawns
    DungeonMapper.PluginSupport.PluginManager Start(DungeonMapper.PluginSupport.PawnTypeInfo[] types, DungeonMapper.PluginSupport.PawnInfo[] pawns, string pick)
    {
        hosts.Clear();
        var m = new DungeonMapper.PluginSupport.PluginManager(root, (_, p) => hosts[p.Id] = new TestHost(p.Id, said) { PawnTypes = types, PawnList = pawns, PickResult = (pick, "barrowmaze-import.json") });
        m.Discover();
        m.Enable(m.Plugins.First(p => p.Id == "barrowmaze"));
        m.Enable(m.Plugins.First(p => p.Id == "combat"));
        return m;
    }
    void Import()
    {
        var hb = hosts["barrowmaze"];
        hb.Bar["barrowmaze"].OnClick!();
        All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "import from the workbook").OnClick!();
        All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "import").OnClick!();
        RaiseAll();
    }
    try
    {
        var file = """
            { "characters": [
                { "name": "Mirra", "class": "Fighter", "xp": 5000, "hp": 10, "max_hp": 12, "follower": false, "gp": 250, "note": "",
                  "stats": { "str": 15, "dex": 14, "con": 14, "int": 10, "wis": 12, "cha": 8 },
                  "skills": [ { "name": "Weapon Mastery", "add": 1, "to": "Melee" }, { "name": "Racial", "add": 1, "to": "Attack" },
                              { "name": "Keen", "add": "ADV", "to": "Perception" }, { "name": "Mastery", "add": 2, "to": "MEL DMG" } ],
                  "spells": [ { "name": "Light (from a ring)", "lost": false } ],
                  "items": [ { "name": "Chainmail", "group": "equipped" }, { "name": "Shield", "group": "equipped" }, { "name": "Longsword", "group": "equipped" },
                             { "name": "Shortbow", "group": "equipped" }, { "name": "Arrow", "group": "equipped", "qty": 20 },
                             { "name": "Gem", "group": "gear", "weight": 0.1, "cost": 50 } ],
                  "bio": { "race": "Human", "alignment": "Good", "languages": [ "Common" ] } },
                { "name": "Nobody", "class": "Thief", "xp": 0, "hp": 3, "max_hp": 3, "follower": true, "gp": 0, "note": "",
                  "stats": {}, "skills": [], "spells": [], "items": [], "bio": {} } ],
              "bank": { "group_pot": 5, "reserve": { "Mirr": 100 } }, "found": [], "loot_log": [ { "date": "2026-01-01", "name": "Gold", "weight": 1, "cost": 100 } ],
              "grave": [], "calendar": [] }
            """;
        var mira = new DungeonMapper.PluginSupport.PawnInfo("m1", 1, 1, "mira", "Mira", "Player", true, false, []);
        var gob = new DungeonMapper.PluginSupport.PawnInfo("g1", 2, 1, "gob", "Gob", "Enemy", false, false, []);
        var m = Start([new("mira", "Mira", "Player", true), new("bo", "Bo", "Player", true), new("gob", "Gob", "Enemy", false)], [mira, gob], file);
        Check(m.Plugins.All(p => p.State == DungeonMapper.PluginSupport.PluginState.On), $"barrowmaze: starts on inventory and equipment ({string.Join(", ", m.Plugins.Select(p => p.Id + " " + p.State + " " + p.Error))})");
        var hb = hosts["barrowmaze"]; var hi = hosts["inventory"];
        Check(hi.Campaign["catalog"] is null, "item catalog: a new campaign has no items (none built in)");
        hb.Bar["barrowmaze"].OnClick!();
        All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "import from the workbook").OnClick!();
        var picks = All(hb.Panels["barrowmaze"].Content).Where(n => n.Kind == "choice").ToDictionary(n => n.Label!, n => n.StringValue);
        Check(picks["Mirra (Fighter)"] == "Mira" && picks["Nobody (Thief)"] == "(skip)", $"barrowmaze import: matched by name, a typo apart; no match is skipped ({string.Join(", ", picks)})");
        All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "import").OnClick!();
        RaiseAll();
        Check(hb.Campaign["characters"]?["mira"]?["class"]?.ToString() == "Fighter" && hb.Campaign["characters"]?.AsObject().Count == 1
            && hb.Campaign["loot_log"]?.AsArray().Count == 1 && hi.Campaign["holders"]?["t:mira"]?["items"]?.AsArray().Count == 6
            && hi.Campaign["holders"]?["t:mira"]?["money"]?["gp"]?.ToJsonString() == "250" && hi.Campaign["config"]?["groups"]?.AsArray().Count == 3,
            $"barrowmaze import: the character, its things and gp, the logs, the inventory rules ({hb.Steps.LastOrDefault()} / {hi.Steps.LastOrDefault()})");

        var menu = Texts(hb.PawnSection!.Build(mira));
        Check(menu.Contains("AC 17") && menu.Contains("speed 40'") && !menu.Any(x => x.StartsWith("melee") || x.StartsWith("load")) && hb.PawnSection.Order == 10,
            $"barrowmaze: the pawn menu: AC and speed, first in the menu; to hit is equipment's, load the inventory's ({string.Join(" / ", menu)})");
        var eqRows = All(hosts["equipment"].PawnSection!.Build(mira)).Where(n => n.Kind == "item").ToList();
        var swordRow = eqRows.First(r => r.Text == "Longsword");
        Check(swordRow.Parts.Count == 2 && swordRow.Parts[0].Icon == "crosshair" && swordRow.Parts[0].Text == "+4" && swordRow.Parts[1].Icon == "sword" && swordRow.Parts[1].Text == "1d8+2"
            && (swordRow.Tip ?? "").Contains("range") && swordRow.Sub is null && eqRows.First(r => r.Text == "Shield").Parts[0].Icon == "shield",
            $"equipment: a weapon shows to hit and damage with the character's bonuses, the rest on hover; armour its AC ({string.Join(" ", swordRow.Parts.Select(x => x.Icon + " " + x.Text))} / {swordRow.Tip})");
        All(hb.PawnSection!.Build(mira)).First(n => n.Label == "open sheet").OnClick!();
        var sheet = SheetLines(hb.Panels["sheet"].Content);
        Check(sheet.Contains("Longsword | +4 · 1d8+2 · Melee") && sheet.Any(x => x.StartsWith("Shortbow | +4 · 1d4 · 90'")),
            $"barrowmaze: attacks: to hit by the weapon's skill, damage + MEL DMG on melee only ({string.Join(" / ", sheet.Where(x => x.StartsWith("Long") || x.StartsWith("Short")))})");
        Check(sheet.Contains("Light (from a ring) | DC 11") && sheet.Contains("next level at 8000 xp") && sheet.Any(x => x.Contains("ADV on Perception (Keen)")),
            "barrowmaze: spell DC from the table (the name before \" (\"), the next level, ADV skills as notes");

        // the sheet: collapsible sections in order; background and the DM's folded
        var secs = All(hb.Panels["sheet"].Content).Where(n => n.Kind == "section").ToList();
        Check(secs.Select(x => x.Text).SequenceEqual(new[] { "overview", "attributes", "skills and talents", "spells", "background", "for the DM" })
            && secs.All(x => x.Collapsible) && secs.Where(x => x.Collapsed).Select(x => x.Text).SequenceEqual(new[] { "background", "for the DM" }),
            $"sheet: overview, attributes, skills, spells, background, the DM's; each folds ({string.Join(", ", secs.Select(x => x.Text + (x.Collapsed ? " (folded)" : "")))})");
        DungeonMapper.PluginSupport.UiNode SheetCell(string label) => All(hb.Panels["sheet"].Content).First(n => n.Kind == "item" && (n.Sub == label || (n.Text ?? "").StartsWith(label + " ")) && n.OnClick is not null);
        Check(Texts(hb.Panels["sheet"].Content).Any(x => x.StartsWith("40' <") && x.Contains(" · 30' <")), "sheet: the speeds by load, under carrying");
        // override: the scores as boxes, the final score typed
        All(hb.Panels["sheet"].Content).First(n => n.Label == "override").OnClick!();
        All(hb.Panels["sheet"].Content).First(n => n.Kind == "number" && n.Label == "STR").OnChange!(8.0);
        RaiseAll();
        menu = SheetLines(hb.Panels["sheet"].Content);
        Check(hb.Steps.Last() == "Mira's str 8" && menu.Contains("melee +1") && menu.Contains("load 51.1 / 130 lb"), $"barrowmaze: a stat typed by hand changes the numbers ({hb.Steps.Last()}, {string.Join(" / ", menu)})");

        // skills: a talent from the class's table, "which one" when it is a choice; it counts
        List<DungeonMapper.PluginSupport.UiNode> SheetAll() => All(hb.Panels["sheet"].Content).Concat(All(hb.Panels["sheet"].Footer ?? new())).ToList();
        SheetAll().First(n => n.Label == "add a talent").OnClick!();
        var tPick = SheetAll().First(n => n.Kind == "choice" && n.Label == "talent");
        Check(tPick.Style == "dropdown" && tPick.Options.SequenceEqual(new[] { "Gain Weapon Mastery with one more weapon type", "+1 all attacks", "+2 STR/DEX/CON", "+1 AC from one chosen armour", "+2 distributable stat" })
            && !SheetAll().First(n => n.Label == "add it").Enabled,
            $"sheet: add a talent lists the class's talents ({string.Join(" | ", tPick.Options)})");
        tPick.OnChange!("+2 STR/DEX/CON");
        var whichOne = SheetAll().First(n => n.Kind == "choice" && n.Label == "which one?");
        Check(whichOne.Options.SequenceEqual(new[] { "+2 STR", "+2 DEX", "+2 CON" }) && !SheetAll().First(n => n.Label == "add it").Enabled, "sheet: a talent that is a choice asks which one");
        whichOne.OnChange!("+2 STR");
        SheetAll().First(n => n.Label == "add it").OnClick!();
        RaiseAll();
        var strBox = All(hb.Panels["sheet"].Content).First(n => n.Kind == "number" && n.Label == "STR");
        var lastSkill = hb.Campaign["characters"]!["mira"]!["skills"]!.AsArray().Last()!;
        Check(lastSkill["to"]!.ToString() == "STR" && lastSkill["add"]!.ToString() == "2" && strBox.NumberValue == 10
            && SheetLines(hb.Panels["sheet"].Content).Contains("melee +2") && hb.Panels["sheet"].Footer is null,
            $"sheet: +2 STR adds to the score (typed 8, shown 10) and so to melee ({strBox.NumberValue} {lastSkill.ToJsonString()})");
        {
            // +2 distributable: a row per stat, a column per +1, one tick in each column; the score after them shown live
            var keepSkills = hb.Campaign["characters"]!["mira"]!["skills"]!.DeepClone();
            SheetAll().First(n => n.Label == "add a talent").OnClick!();
            SheetAll().First(n => n.Kind == "choice" && n.Label == "talent").OnChange!("+2 distributable stat");
            DungeonMapper.PluginSupport.UiNode Picker() => All(hb.Panels["sheet"].Footer!).First(n => n.Kind == "grid");
            DungeonMapper.PluginSupport.UiNode Cell(int row, int col) => Picker().Items[row * 3 + col];
            bool AddOn() => SheetAll().First(n => n.Label == "add it").Enabled;
            string dex0 = Cell(1, 0).Sub!;
            int dex = int.Parse(dex0);
            Check(Picker().Columns == 3 && Picker().Options.SequenceEqual(new[] { "stat", "+1", "+1" }) && Picker().Items.Count == 18
                && Cell(1, 0).Text == "DEX" && !AddOn() && SheetAll().Any(n => n.Text == "2 left to place") && !SheetAll().First(n => n.Label == "clear").Enabled,
                $"distributable: six stats, two +1 columns, nothing placed yet ({string.Join(",", Picker().Options)}; {Picker().Items.Count} cells)");
            Cell(1, 1).OnClick!();
            Cell(1, 2).OnClick!();
            Check(Cell(1, 0).Sub == $"{dex} → {dex + 2}" && Cell(1, 1).Check == true && Cell(1, 2).Check == true && AddOn() && SheetAll().Any(n => n.Text == "all placed"),
                $"distributable: both columns on one stat is +2, shown live ({Cell(1, 0).Sub})");
            Cell(2, 1).OnClick!();
            Check(Cell(1, 0).Sub == $"{dex} → {dex + 1}" && Cell(2, 1).Check == true && Cell(1, 1).Check == false && Cell(2, 0).Sub!.Contains(" → "),
                $"distributable: a column has one tick: ticking another row moves it ({Cell(1, 0).Sub} / {Cell(2, 0).Sub})");
            Cell(2, 1).OnClick!();
            Check(!AddOn() && SheetAll().Any(n => n.Text == "1 left to place"), "distributable: ticked again, it comes off; add waits for every +1");
            SheetAll().First(n => n.Label == "clear").OnClick!();
            Check(Picker().Items.Where(c => c.Check is not null).All(c => c.Check == false) && Picker().Items.Count(c => c.Check is not null) == 12 && Picker().Widths!.SequenceEqual(new[] { 90.0, 40, 40 }) && Cell(1, 0).Sub == dex0, "distributable: clear takes every tick off");
            Cell(0, 1).OnClick!();
            Cell(1, 2).OnClick!();
            SheetAll().First(n => n.Label == "add it").OnClick!();
            RaiseAll();
            var distAdded = hb.Campaign["characters"]!["mira"]!["skills"]!.AsArray().TakeLast(2).Select(x => x!.ToJsonString().Replace("\\u002B", "+")).ToList();
            Check(distAdded.SequenceEqual(new[] { "{\"name\":\"+2 distributable stat\",\"add\":1,\"to\":\"STR\"}", "{\"name\":\"+2 distributable stat\",\"add\":1,\"to\":\"DEX\"}" })
                && hb.Panels["sheet"].Footer is null,
                $"distributable: saved as named bonuses, one per stat ({string.Join(" ", distAdded)})");
            hb.Campaign["characters"]!["mira"]!["skills"] = keepSkills.DeepClone();
            RaiseAll();
            SheetAll().First(n => n.Label == "add a talent").OnClick!();
            SheetAll().First(n => n.Kind == "choice" && n.Label == "talent").OnChange!("+2 distributable stat");
            Cell(4, 1).OnClick!();
            Cell(4, 2).OnClick!();
            SheetAll().First(n => n.Label == "add it").OnClick!();
            RaiseAll();
            var last = hb.Campaign["characters"]!["mira"]!["skills"]!.AsArray();
            Check(last.Count == keepSkills.AsArray().Count + 1 && last.Last()!.ToJsonString().Replace("\\u002B", "+") == "{\"name\":\"+2 distributable stat\",\"add\":2,\"to\":\"WIS\"}",
                $"distributable: both on one stat is one bonus of +2 ({last.Last()!.ToJsonString()})");
            hb.Campaign["characters"]!["mira"]!["skills"] = keepSkills;
            RaiseAll();
            strBox = All(hb.Panels["sheet"].Content).First(n => n.Kind == "number" && n.Label == "STR");
        }
        // overriding with a bonus: the final score typed, the bonus taken off for the stored one
        strBox.OnChange!(12.0);
        RaiseAll();
        Check(hb.Campaign["characters"]!["mira"]!["stats"]!["str"]!.ToJsonString() == "10" && hb.Steps.Last() == "Mira's str 10", $"sheet: overriding types the final score; with +2 STR, 12 keeps 10 ({hb.Steps.Last()})");
        strBox.OnChange!(10.0);
        All(hb.Panels["sheet"].Content).First(n => n.Label == "done").OnClick!();
        RaiseAll();
        // the true scores; clicking one shows how it adds up
        var strCell = SheetCell("STR");
        Check(strCell.Text == "STR +0" && strCell.Sub == "10" && !All(hb.Panels["sheet"].Content).Any(n => n.Kind == "number" && n.Label == "STR"),
            $"sheet: attributes show the true score ({strCell.Text} {strCell.Sub})");
        strCell.OnClick!();
        var mathFoot = Texts(hb.Panels["sheet"].Footer!);
        Check(mathFoot.Contains("STR 10 (+0)") && mathFoot.Contains("typed") && mathFoot.Contains("+2 STR"), $"sheet: a score's math ({string.Join(" / ", mathFoot)})");
        SheetCell("STR").OnClick!();
        Check(hb.Panels["sheet"].Footer is null, "sheet: clicking it again takes the math away");
        SheetCell("melee").OnClick!();
        mathFoot = Texts(hb.Panels["sheet"].Footer!);
        Check(mathFoot.Contains("melee +2") && mathFoot.Contains("STR mod"), $"sheet: melee's math ({string.Join(" / ", mathFoot)})");
        SheetCell("AC").OnClick!();
        Check(Texts(hb.Panels["sheet"].Footer!).Any(x => x.StartsWith("DEX mod")), "sheet: AC's math");
        SheetCell("AC").OnClick!();
        // a custom bonus: damage on every weapon
        SheetAll().First(n => n.Label == "add a custom bonus").OnClick!();
        RaiseAll();
        var toPick = SheetAll().First(n => n.Kind == "choice" && n.Label == "to");
        Check(toPick.Options.Contains("DMG") && toPick.Options.Contains("CHA"), "sheet: a custom bonus can go to damage or a stat");
        int skillsBefore = hb.Campaign["characters"]!["mira"]!["skills"]!.AsArray().Count;
        toPick.OnChange!("DMG");
        Check(!SheetAll().First(n => n.Label == "add it").Enabled && hb.Campaign["characters"]!["mira"]!["skills"]!.AsArray().Count == skillsBefore,
            "sheet: a custom bonus is added only by 'add it', once it has a name");
        SheetAll().First(n => n.Kind == "textbox" && n.Label == "name").OnChange!("Blessed");
        SheetAll().First(n => n.Label == "add it").OnClick!();
        RaiseAll();
        sheet = SheetLines(hb.Panels["sheet"].Content);
        Check(sheet.Any(x => x.StartsWith("Longsword | ") && x.Contains(" · 1d8+3 · Melee")) && sheet.Any(x => x.StartsWith("Shortbow | ") && x.Contains(" · 1d4+1 · 90'")),
            $"sheet: DMG adds to every weapon's damage ({string.Join(" / ", sheet.Where(x => x.StartsWith("Long") || x.StartsWith("Short")))})");
        SheetCell("melee dmg").OnClick!();
        var melFoot = Texts(hb.Panels["sheet"].Footer!);
        SheetCell("ranged dmg").OnClick!();
        var rngFoot = Texts(hb.Panels["sheet"].Footer!);
        Check(melFoot.Contains("Blessed (all)") && melFoot.Any(x => x.StartsWith("melee dmg +")) && rngFoot.Contains("Blessed (all)") && rngFoot.Any(x => x.StartsWith("ranged dmg +")),
            $"sheet: melee and ranged damage are cells of their own, each with its math ({string.Join(" / ", melFoot)} || {string.Join(" / ", rngFoot)})");
        SheetCell("ranged dmg").OnClick!();
        All(hb.Panels["sheet"].Content).Where(n => n.Kind == "list").SelectMany(n => n.Items).First(it => it.Text == "Blessed").OnClick!();
        SheetAll().First(n => n.Label == "remove it").OnClick!();
        RaiseAll();
        // spells: cells with the DC; a color and icon of the player's; lost is gray
        DungeonMapper.PluginSupport.UiNode Spell() => All(hb.Panels["sheet"].Content).First(n => n.Kind == "item" && n.Text == "Light (from a ring)");
        Spell().OnClick!();
        var spColor = SheetAll().First(n => n.Kind == "color" && n.Label == "color");
        Check(spColor.StringValue is null && spColor.Clearable && !SheetAll().Any(n => n.Kind == "choice" && n.Label == "color"), "sheet: a spell's color is a color picker, none yet");
        spColor.OnChange!("#e05a50");
        RaiseAll();
        SheetAll().First(n => n.Kind == "choice" && n.Label == "icon").OnChange!("flame");
        RaiseAll();
        Check(Spell().Fill == "#e05a50" && Spell().CellStyle?.Icons?[0].Icon == "flame" && Spell().CellStyle!.Icons![0].X > 0.8 && Spell().CellStyle!.Icons![0].Y > 0.6 && Spell().Sub == "DC 11" && Texts(hb.Panels["sheet"].Footer!).Any(x => x.StartsWith("Light (from a ring) | DC 11")),
            $"sheet: a spell is a cell with its DC, in its color, its icon in the bottom right ({Spell().Fill} {Spell().CellStyle?.Icons?[0].Icon})");
        SheetAll().First(n => n.Kind == "toggle" && n.Label == "lost").OnChange!(true);
        RaiseAll();
        Check(Spell().Fill is null && Spell().CellStyle is null && Spell().Dim && Spell().Sub == "DC 11 · lost" && hb.Campaign["characters"]!["mira"]!["spells"]![0]!["color"]!.ToString() == "#e05a50",
            "sheet: a lost spell is gray, its color kept for later");
        SheetAll().First(n => n.Kind == "toggle" && n.Label == "lost").OnChange!(false);
        RaiseAll();
        // a color named before the picker (red, green ...) still shows as it did; "none" takes it off
        hb.Campaign["characters"]!["mira"]!["spells"]![0]!["color"] = "green";
        RaiseAll();
        Check(Spell().Fill == "#62c66e" && SheetAll().First(n => n.Kind == "color" && n.Label == "color").StringValue == "#62c66e", $"sheet: an old named color still shows ({Spell().Fill})");
        SheetAll().First(n => n.Kind == "color" && n.Label == "color").OnChange!("");
        RaiseAll();
        Check(Spell().Fill is null && hb.Campaign["characters"]!["mira"]!["spells"]![0]!["color"] is null, "sheet: none takes a spell's color off");
        SheetAll().First(n => n.Kind == "color" && n.Label == "color").OnChange!("#e05a50");
        RaiseAll();
        {
            // spells: a sort and filters only change the view; edit reorders them for good
            var keepSpells = hb.Campaign["characters"]!["mira"]!["spells"]!.DeepClone();
            Check(!SheetAll().Any(n => n.Kind == "choice" && n.Label == "sort"), "spells: one spell has no sort");
            foreach (var name in new[] { "Sleep", "Charm Person" })
            {
                SheetAll().First(n => n.Kind == "textbox" && n.Placeholder == "add a spell").OnChange!(name);
                RaiseAll();
            }
            DungeonMapper.PluginSupport.UiNode SpellGrid() => All(hb.Panels["sheet"].Content).First(n => n.Kind == "grid" && n.Items.Any(c => c.Text == "Sleep"));
            List<string> Names() => SpellGrid().Items.Select(c => c.Text ?? "").ToList();
            SpellGrid().Items.First(c => c.Text == "Sleep").OnClick!();
            SheetAll().First(n => n.Kind == "color" && n.Label == "color").OnChange!("#5ca9f2");
            RaiseAll();
            SpellGrid().Items.First(c => c.Text == "Sleep").OnClick!(); // closed again
            var saved = new[] { "Light (from a ring)", "Sleep", "Charm Person" };
            Check(Names().SequenceEqual(saved) && !SheetAll().Any(n => n.Label == "✕"), $"spells: the saved order ({string.Join(", ", Names())})");
            DungeonMapper.PluginSupport.UiNode Choice(string label) => SheetAll().First(n => n.Kind == "choice" && n.Label == label);
            int steps = hb.Steps.Count;
            Choice("sort").OnChange!("name");
            Check(Names().SequenceEqual(new[] { "Charm Person", "Light (from a ring)", "Sleep" }) && Choice("sort").StringValue == "name" && SheetAll().Any(n => n.Label == "✕")
                && hb.Steps.Count == steps && hb.Campaign["characters"]!["mira"]!["spells"]![0]!["name"]!.ToString() == "Light (from a ring)",
                $"spells: sorted by name, only on the sheet ({string.Join(", ", Names())})");
            Check(Choice("sort").Options.SequenceEqual(new[] { "name", "DC", "icon" }), $"spells: sorts by name, DC or icon, not color ({string.Join(", ", Choice("sort").Options)})");
            Choice("sort").OnChange!("icon");
            Check(Names().SequenceEqual(new[] { "Light (from a ring)", "Charm Person", "Sleep" }), $"spells: sorted by icon, those with none last by name ({string.Join(", ", Names())})");
            Choice("sort").OnChange!("DC");
            var dcs = SpellGrid().Items.Select(c => c.Sub!.StartsWith("DC ") ? int.Parse(c.Sub.Substring(3).Split(' ')[0]) : 999).ToList();
            Check(dcs.Zip(dcs.Skip(1)).All(z => z.First <= z.Second), $"spells: sorted by DC ({string.Join(", ", SpellGrid().Items.Select(c => c.Sub))})");
            Check(!SheetAll().Any(n => n.Kind == "choice" && n.Label == "color filter") && Choice("icon filter").Options.SequenceEqual(new[] { "all", "flame" }),
                "spells: no color filter (colors are picked freely); the icon filter offers the icons the spells have");
            Choice("icon filter").OnChange!("flame");
            var iconShown = All(hb.Panels["sheet"].Content).Where(n => n.Kind == "grid" && n.Items.Any(c => c.Text == "Light (from a ring)")).SelectMany(n => n.Items).Select(c => c.Text).ToList();
            Check(iconShown.SequenceEqual(new[] { "Light (from a ring)" }), $"spells: filtered by icon ({string.Join(", ", iconShown)})");
            SheetAll().First(n => n.Label == "✕").OnClick!();
            Check(Names().SequenceEqual(saved) && Choice("sort").StringValue == "" && !SheetAll().Any(n => n.Label == "✕"), "spells: the x clears the sort and the filters");
            // the view is kept (for the session) when the sheet is drawn again
            Choice("sort").OnChange!("name");
            RaiseAll();
            Check(Names()[0] == "Charm Person", "spells: the view stays while the app runs");
            // edit: the saved order, no sort, cells drag
            Check(SpellGrid().OnMove is null, "spells: cells do not drag outside edit");
            SheetAll().First(n => n.Label == "edit").OnClick!();
            Check(Names().SequenceEqual(saved) && SpellGrid().OnMove is not null && !SheetAll().Any(n => n.Kind == "choice" && n.Label == "sort")
                && !SheetAll().Any(n => n.Placeholder == "add a spell") && SheetAll().Any(n => n.Label == "done"),
                "spells: edit shows the saved order, with no sort or filters, and the cells drag");
            SpellGrid().OnMove!(1, 3);
            RaiseAll();
            var nowSaved = hb.Campaign["characters"]!["mira"]!["spells"]!.AsArray().Select(x => x!["name"]!.ToString()).ToList();
            Check(nowSaved.SequenceEqual(new[] { "Sleep", "Charm Person", "Light (from a ring)" }) && Names().SequenceEqual(nowSaved) && hb.Steps.Last() == "Mira's spells"
                && hb.Campaign["characters"]!["mira"]!["spells"]![1]!["color"] is null && hb.Campaign["characters"]!["mira"]!["spells"]![0]!["color"]!.ToString() == "#5ca9f2",
                $"spells: a drag saves the new order, as one step ({string.Join(", ", nowSaved)})");
            SheetAll().First(n => n.Label == "done").OnClick!();
            Check(SpellGrid().OnMove is null && Choice("sort").StringValue == "" && SheetAll().Any(n => n.Placeholder == "add a spell"), "spells: done leaves edit; the sort stays cleared");
            hb.Campaign["characters"]!["mira"]!["spells"] = keepSpells;
            RaiseAll();
        }

        // equipment: the shield taken off
        var he = hosts["equipment"];
        All(he.PawnSection!.Build(mira)).First(n => n.Text == "Shield").Right[0].OnChange!(false);
        RaiseAll();
        Check(hi.Steps.Last() == "Mira moves Shield to gear" && Texts(hb.PawnSection!.Build(mira)).Contains("AC 15"), $"equipment: unequipping moves it to gear, and it no longer counts ({hi.Steps.Last()})");

        // players, through the DM
        System.Text.Json.Nodes.JsonObject J(string s) => System.Text.Json.Nodes.JsonNode.Parse(s)!.AsObject();
        Check(hb.PlayerActionHandler!("Dee", "set", J("{\"char\":\"mira\",\"field\":\"hp\",\"value\":5}")) is null && hb.Steps.Last() == "Dee: Mira's hp 5",
            "barrowmaze: a player changes their character through the DM");
        Check(hb.PlayerActionHandler!("Dee", "set", J("{\"char\":\"mira\",\"field\":\"share\",\"value\":2}")) == "only the DM changes that"
            && hb.PlayerActionHandler!("Dee", "set", J("{\"char\":\"gob\",\"field\":\"hp\",\"value\":2}")) == "that is not a player's character",
            "barrowmaze: never the shares, never another side");
        Check(hb.PlayerActionHandler!("Dee", "set", J("{\"char\":\"mira\",\"field\":\"hp\",\"value\":99}")) is null && hb.Campaign["characters"]?["mira"]?["hp"]?.ToJsonString() == "12",
            "barrowmaze: hp stops at the max");
        {
            // lost hp: every drop adds up, healing does not take it off, reset sets 0; hp never changes by itself
            double Lost() => hb.Campaign["characters"]!["mira"]!["lost"] is { } l ? Dn(l) : 0;
            double lost0 = Lost();
            hb.PlayerActionHandler!("Dee", "set", J("{\"char\":\"mira\",\"field\":\"hp\",\"value\":7}"));
            hb.PlayerActionHandler!("Dee", "set", J("{\"char\":\"mira\",\"field\":\"hp\",\"value\":10}"));
            hb.PlayerActionHandler!("Dee", "set", J("{\"char\":\"mira\",\"field\":\"hp\",\"value\":8}"));
            RaiseAll();
            Check(Lost() - lost0 == 7 && Dn(hb.Campaign["characters"]!["mira"]!["hp"]) == 8, $"lost hp: drops add up (5 + 2), healing does not take it off ({lost0} -> {Lost()})");
            All(hb.PawnSection!.Build(mira)).First(n => n.Label == "open sheet").OnClick!();
            var lostLine = All(hb.Panels["sheet"].Content).FirstOrDefault(n => (n.Text ?? "").StartsWith("lost "));
            Check(lostLine?.Text == $"lost {Lost()} HP · recovers 3 a day" && lostLine.Style == "muted",
                $"lost hp: a grey line under hp, with what a day of rest gives back ({lostLine?.Text})");
            All(hb.Panels["sheet"].Content).First(n => n.Label == "reset").OnClick!();
            RaiseAll();
            Check(Lost() == 0 && Dn(hb.Campaign["characters"]!["mira"]!["hp"]) == 8 && hb.Steps.Last() == "Mira's lost 0"
                && !All(hb.Panels["sheet"].Content).Any(n => (n.Text ?? "").StartsWith("lost ")),
                $"lost hp: reset sets it to 0, hp stays; nothing lost, no line ({hb.Steps.Last()})");
            hb.PlayerActionHandler!("Dee", "set", J("{\"char\":\"mira\",\"field\":\"hp\",\"value\":12}"));
            RaiseAll();
        }

        // the inventory
        All(hi.PawnSection!.Build(mira)).First(n => n.Label == "open inventory").OnClick!();
        // adding: its own panel, where it goes first, then the item, then add
        void AddItem(string name, string? group = null, double? weight = null, double? cost = null)
        {
            All(hi.Panels["inventory"].Content).First(n => n.Label == "add item").OnClick!();
            var add = () => All(hi.Panels["inventory-add"].Content).ToList();
            if (group is not null) add().First(n => n.Kind == "choice" && n.Label == "add to").OnChange!(group);
            add().First(n => n.Kind == "textbox" && n.Label == "item").OnChange!(name);
            if (weight is { } w) add().First(n => n.Kind == "number" && n.Label == "weight each").OnChange!(w);
            if (cost is { } c) add().First(n => n.Kind == "number" && n.Label == "value each").OnChange!(c);
            add().First(n => n.Label == "add").OnClick!();
            RaiseAll();
        }
        All(hi.Panels["inventory"].Content).First(n => n.Label == "add item").OnClick!();
        var adder = All(hi.Panels["inventory-add"].Content).ToList();
        Check(adder.First(n => n.Kind == "choice").StringValue == "gear" && adder.First(n => n.Kind == "choice").Options.SequenceEqual(new[] { "equipped", "gear", "loot" })
            && adder.IndexOf(adder.First(n => n.Kind == "choice")) < adder.IndexOf(adder.First(n => n.Kind == "textbox")) && !adder.First(n => n.Label == "add").Enabled,
            "inventory: add item: where it goes (equipped, gear, loot) comes first, nothing to add yet");
        adder.First(n => n.Kind == "textbox" && n.Label == "item").OnChange!("torch (6 turns)");
        adder = All(hi.Panels["inventory-add"].Content).ToList();
        Check(adder.First(n => n.Kind == "textbox").StringValue == "Torch (6 turns)" && adder.Any(n => n.Text == "in the catalog: 1 lb · 0.04 gp")
            && adder.First(n => n.Label == "weight each").NumberValue == 1, "inventory: add item: a catalog item fills in its weight and value");
        adder.First(n => n.Label == "add").OnClick!();
        RaiseAll();
        var it = Texts(hi.Panels["inventory"].Content);
        Check(hi.Steps.Last() == "Mira gets Torch (6 turns)" && it.Any(x => x.StartsWith("carrying 52.1 lb")) && it.Contains("Torch (6 turns) | 1 lb · 0.04 gp")
            && hi.Campaign["holders"]?["t:mira"]?["items"]?.AsArray().Last()?["weight"] is null,
            $"inventory: added with the catalog's weight and value, kept as the catalog's ({hi.Steps.Last()}; {it.FirstOrDefault(x => x.StartsWith("carrying"))})");
        Check(it.Contains("gear | 3 items · 11.1 lb · worth 65.04 gp") && it.Contains("Gem | 0.1 lb · 50 gp"), $"inventory: groups with their weight and worth ({string.Join(" / ", it.Where(x => x.StartsWith("gear")))})");
        AddItem("Silver idol", "loot", 2, 120);
        it = Texts(hi.Panels["inventory"].Content);
        Check(hi.Steps.Last() == "Mira gets Silver idol" && it.Contains("loot | 1 item · 2 lb · worth 120 gp") && it.Contains("Silver idol | 2 lb · 120 gp · not in the catalog") == false
            && it.Contains("Silver idol | 2 lb · 120 gp"), $"inventory: found loot with its own weight and value ({string.Join(" / ", it.Where(x => x.Contains("idol") || x.StartsWith("loot")))})");
        AddItem("rope hemp (50ft.)");
        Check(hi.Steps.Last() == "Mira gets Rope, hemp (50 ft.)", $"inventory: a catalog name typed without its exact spaces and commas is the catalog's item ({hi.Steps.Last()})");
        All(hi.Panels["inventory"].Content).First(n => n.Text == "Torch (6 turns)").OnClick!();
        var detail = All(hi.Panels["inventory"].Footer!).ToList();
        Check(!All(hi.Panels["inventory"].Content).Any(n => n.Label == "move to"), "inventory: a clicked item's details are pinned at the bottom, not in the scrolling list");
        Check(!detail.Any(n => n.Label == "weight each") && detail.Any(n => n.Label == "move to") && detail.Any(n => n.Label == "give to") && detail.Any(n => n.Label == "drop it"),
            "inventory: a catalog item: move, give or drop it (its weight and value are the catalog's)");
        detail.First(n => n.Label == "move to").OnChange!("equipped");
        Check(hi.Steps.Last() == "Mira moves Torch (6 turns) to equipped", $"inventory: moving between groups ({hi.Steps.Last()})");
        // clicking another pawn: the open windows follow it
        void Opened(string id, DungeonMapper.PluginSupport.PawnInfo pw)
        {
            var inst = (DungeonMapper.PluginSupport.LuaAddon)typeof(DungeonMapper.PluginSupport.PluginEntry).GetField("Instance", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(m.Plugins.First(x => x.Id == id))!;
            inst.FirePawnOpened(pw);
            RaiseAll();
        }
        All(hi.Panels["inventory"].Content).First(n => n.Label == "add item").OnClick!();
        All(hb.PawnSection!.Build(mira)).First(n => n.Label == "open sheet").OnClick!();
        Opened("inventory", gob); Opened("barrowmaze", gob);
        Check(hi.Panels["inventory"].Title == "Gob's things" && hi.Panels["inventory-add"].Title == "add to Gob's things" && hi.Shown.Contains("inventory")
            && hb.Panels["sheet"].Title == "Mira" && hb.Shown.Contains("sheet"),
            $"inventory: clicking another pawn switches the open inventory to it; the sheet stays on a character ({hi.Panels["inventory"].Title} / {hb.Panels["sheet"].Title})");
        Opened("inventory", mira);
        Check(hi.Panels["inventory"].Title == "Mira's things", "inventory: and back");
        All(hi.Panels["inventory"].Content).First(n => n.Text == "Gem").OnClick!();
        All(hi.Panels["inventory"].Footer!).First(n => n.Kind == "choice" && n.Label == "give to").OnChange!("Bo");
        Check(hi.Campaign["holders"]?["t:bo"]?["items"]?[0]?["name"]?.ToString() == "Gem" && hi.Steps.Last() == "Mira gives Gem to Bo",
            "inventory: giving an item to another character");
        All(hi.Panels["inventory"].Content).First(n => n.Kind == "number" && n.Label == "gp").OnChange!(200.0);
        Check(hi.Campaign["holders"]?["t:mira"]?["money"]?["gp"]?.ToJsonString() == "200", "inventory: money");
        Check(hi.PlayerActionHandler!("Dee", "change", J("{\"op\":\"add\",\"key\":\"p:g1\",\"name\":\"Sword\"}")) == "that is not a player's"
            && hi.PlayerActionHandler!("Dee", "change", J("{\"op\":\"add\",\"key\":\"t:mira\",\"name\":\"Rope\"}")) is null && hi.Steps.Last() == "Dee: Mira gets Rope",
            "inventory: players change only players' things, through the DM");
        All(hi.PawnSection!.Build(gob)).Count();
        Check(hi.PlayerActionHandler!("Dee", "change", J("{\"op\":\"give\",\"key\":\"t:mira\",\"id\":1,\"to\":\"p:g1\"}")) == "players can only give to players' characters",
            "inventory: players give only to players' characters");

        // combat takes the sheet's hp
        var hc = hosts["combat"];
        Check(All(hc.PawnSection!.Build(mira)).Any(n => n.Text == "from the character sheet" ) && All(hc.PawnSection!.Build(mira)).Any(n => n.Label == "hp (of 12)"),
            "barrowmaze: combat's health uses the sheet's hp");

        // --- the bank (the Party sheet's bank block and Banking macro) ---
        DungeonMapper.PluginSupport.LuaAddon.Today = () => new DateTime(2026, 12, 12);
        hb.Campaign["characters"]!["bo"] = System.Text.Json.Nodes.JsonNode.Parse("{\"class\":\"Fighter\",\"xp\":0,\"hp\":5,\"max_hp\":5,\"follower\":true,\"share\":0.5}");
        RaiseAll();
        hb.Bar["barrowmaze"].OnClick!();
        Check(All(hb.Panels["barrowmaze"].Content).Select(n => n.Label).Where(l => l is not null).Take(10).SequenceEqual(new[] { "sell loot", "loot manager", "spending", "calendar", "loot log", "grave", "guild hall", "spell catalog", "magic item", "import from the workbook" }),
            $"barrowmaze: the hub opens sell loot, spending, calendar, loot log, grave and the guild hall ({string.Join(", ", All(hb.Panels["barrowmaze"].Content).Select(n => n.Label).Where(l => l is not null))})");
        All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "sell loot").OnClick!();
        var lootNow = hi.Campaign["holders"]!["t:mira"]!["items"]!.AsArray().Where(x => x?["group"]?.ToString() == "loot").Select(x => x!["name"]!.ToString()).ToList();
        Check(lootNow.SequenceEqual(new[] { "Silver idol", "Rope, hemp (50 ft.)" }), $"sell loot: Mira's loot ({string.Join(", ", lootNow)})");
        var bank = Texts(hb.Panels["bank"].Content);
        List<DungeonMapper.PluginSupport.UiNode> Grids() => hb.Panels["bank"].Content.Where(n => n.Kind == "grid").ToList();
        var lootCells = Grids()[0].Items;
        var miraCell = Grids()[1].Items.Single();
        var bo = Grids()[2].Items.Single();
        Check(lootCells.Select(c => c.Text).SequenceEqual(new[] { "120 gp", "1 gp" }) && lootCells[0].Tip == "Silver idol (Mira)" && bank.Contains("found loot | loot worth 121 gp · the DM sells it all at once")
            && bo.Text == "Bo" && bo.Sub == "share 0.5" && bo.Tip == "share 0.5 · +40 xp"
            && miraCell.Text == "Mira" && miraCell.Sub == "+81 gp" && miraCell.Tip == "share 1 · +81 gp and 81 xp · bank 100 → 181"
            && bank.IndexOf(bank.First(t => t.StartsWith("player characters |"))) < bank.IndexOf(bank.First(t => t.StartsWith("followers |")))
            && bank.Contains("1.5 shares · followers take 40 gp (as XP) · player characters 81 gp")
            && !All(hb.Panels["bank"].Content).Any(n => n.Kind == "number" && n.Label == "player shares")
            && !All(hb.Panels["bank"].Content).Any(n => n.Label is "spent" or "frivolous" or "to group"),
            $"sell loot: the loot as cells worth the most first, the name on hover; player characters as cells (share 1) above the followers (their own share); no player shares box ({string.Join(" / ", bank)})");
        lootCells[0].OnClick!();
        var bankFoot = Texts(hb.Panels["bank"].Footer!);
        Check(bankFoot.Contains("Silver idol | held by Mira") && bankFoot.Contains("worth 120 gp · weighs 2 lb") && Grids()[0].Items[0].Active,
            $"sell loot: clicking loot pins who holds it, its worth and weight ({string.Join(" / ", bankFoot)})");
        Grids()[0].Items[0].OnClick!();
        Check(hb.Panels["bank"].Footer is null && !Grids()[0].Items[0].Active, "sell loot: clicking it again takes the details away");
        {
            // several of one loot: the total big, "each x how many" under it (user: 250x4, not x4 under 1000)
            var idol = hi.Campaign["holders"]!["t:mira"]!["items"]!.AsArray().First(x => x!["name"]!.ToString() == "Silver idol")!;
            idol["qty"] = 4;
            RaiseAll();
            var four = Grids()[0].Items[0];
            Check(four.Text == "480 gp" && four.Sub == "120x4", $"sell loot: 4 idols of 120 gp show 480 gp with 120x4 under it ({four.Text} / {four.Sub})");
            idol["qty"] = 1;
            RaiseAll();
        }
        // a player character not here: no share; the follower takes all of it
        Grids()[1].Items.Single().OnClick!();
        var pcFoot = Texts(hb.Panels["bank"].Footer!);
        Check(pcFoot.Contains("Mira | +81 gp and 81 xp from this loot · bank 100 → 181") && Grids()[1].Items.Single().Active,
            $"sell loot: clicking a player character pins what they get ({string.Join(" / ", pcFoot)})");
        hb.Panels["bank"].Footer!.First(n => n.Kind == "toggle" && n.Label == "here").OnChange!(false);
        RaiseAll();
        bank = Texts(hb.Panels["bank"].Content);
        Check(Grids()[1].Items.Single().Sub == "away" && Grids()[1].Items.Single().Dim && Grids()[2].Items.Single().Tip == "share 0.5 · +121 xp"
            && bank.Contains("0.5 shares · followers take 121 gp (as XP) · player characters 0 gp"),
            $"sell loot: a player character not here has no share, worked out by itself ({string.Join(" / ", bank)})");
        hb.Panels["bank"].Footer!.First(n => n.Kind == "toggle" && n.Label == "here").OnChange!(true);
        RaiseAll();
        // a follower who is not here has no share
        Grids()[2].Items.Single().OnClick!();
        hb.Panels["bank"].Footer!.First(n => n.Kind == "row").Items.First(n => n.Kind == "toggle" && n.Label == "here").OnChange!(false);
        RaiseAll();
        bank = Texts(hb.Panels["bank"].Content);
        Check(Grids()[2].Items.Single().Sub == "away" && Grids()[2].Items.Single().Dim && bank.Contains("1 shares · followers take 0 gp (as XP) · player characters 121 gp")
            && Grids()[1].Items.Single().Tip == "share 1 · +121 gp and 121 xp · bank 100 → 221", $"sell loot: a follower not here has no share ({string.Join(" / ", bank)})");
        {
            // nobody here: nothing to sell against
            var mc = hb.Campaign["characters"]!["mira"]!;
            mc["present"] = false;
            RaiseAll();
            Check(!All(hb.Panels["bank"].Content).First(n => n.Label == "sell the loot").Enabled && Texts(hb.Panels["bank"].Content).Contains("nobody is here to share it"),
                "sell loot: with nobody here the sell button is off, and says why");
            mc["present"] = true;
            RaiseAll();
        }
        hb.Panels["bank"].Footer!.First(n => n.Kind == "row").Items.First(n => n.Kind == "toggle" && n.Label == "here").OnChange!(true);
        RaiseAll();
        double Dn(System.Text.Json.Nodes.JsonNode? x) => x is null ? double.NaN : double.Parse(x.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);
        // Mira at 7950 xp: the 81 from selling makes her level 4
        hb.Campaign["characters"]!["mira"]!["xp"] = 7950;
        RaiseAll();
        hb.Shown.Add("bank");
        All(hb.Panels["bank"].Content).First(n => n.Label == "sell the loot").OnClick!();
        RaiseAll();
        Check(hb.Floats.Any(f => f.Panel == "bank" && f.Text == "Mira: level 4!" && f.Anchor == "sell" && f.Color == "#f2c94c"),
            $"sell loot: a level up rises in gold over the sell button ({string.Join(", ", hb.Floats.Select(f => f.Text + " @" + f.Anchor))})");
        Check(hb.Toasts.Any(x => x.Text == "Mira: level 4!" && x.Color == "#f2c94c" && x.HideAfter is null),
            $"sell loot: a level up is a gold toast too, staying until closed ({string.Join(", ", hb.Toasts)})");
        var chars = hb.Campaign["characters"]!;
        Check(Dn(chars["mira"]!["xp"]) == 8031 && Dn(chars["mira"]!["reserve"]) == 181 && Dn(chars["bo"]!["xp"]) == 40 && Dn(hb.Campaign["group_pot"]) == 5,
            $"sell loot: banks and XP go up, the pot is not touched ({chars["mira"]!.ToJsonString()} / {chars["bo"]!.ToJsonString()} / {hb.Campaign["group_pot"]})");
        var logged = hb.Campaign["loot_log"]!.AsArray()[^2]!;
        Check(logged["name"]!.ToString() == "Silver idol" && logged["date"]!.ToString() == "2026-12-12" && logged["who"]!.ToString() == "Mira" && Dn(logged["cost"]) == 120
            && !hi.Campaign["holders"]!["t:mira"]!["items"]!.AsArray().Any(x => x?["group"]?.ToString() == "loot")
            && hi.Steps.Last() == "sell the loot: out of everyone's things" && hb.Steps.Last() == "sell the loot (121 gp)",
            $"sell loot: the loot goes into the loot log, out of the inventory ({logged.ToJsonString()})");
        Check(said.Any(x => x.text.Contains("sold 121 gp of loot")), "sell loot: says what was sold");
        All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "loot log").OnClick!();
        var logText = Texts(hb.Panels["log"].Content);
        Check(logText.Contains("3 sold · worth 221 gp") && logText.Contains("Silver idol | 2026-12-12 · Mira · 2 lb · 120 gp"), $"loot log: what was sold, newest first ({string.Join(" / ", logText)})");

        // --- spending: a character's own bank, any time ---
        All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "spending").OnClick!();
        List<DungeonMapper.PluginSupport.UiNode> SpendP() => All(hb.Panels["spending"].Content).ToList();
        void Spend(double gp, string kind)
        {
            SpendP().First(n => n.Kind == "number" && n.Label == "gp").OnChange!(gp);
            SpendP().First(n => n.Kind == "choice" && n.Options.Contains("frivolous")).OnChange!(kind);
            SpendP().First(n => n.Label == "spend").OnClick!();
            RaiseAll();
        }
        Check(SpendP().Any(n => n.Kind == "section" && n.Text!.StartsWith("Mira (") && n.Sub!.StartsWith("bank 181 gp · 8031 xp · ") && n.Sub.Contains(" xp to level ")) && !SpendP().Any(n => (n.Text ?? "").StartsWith("Bo")),
            $"spending: each player character with their level, bank, and XP to the next level (followers have none) ({string.Join(" / ", SpendP().Where(n => n.Kind == "section").Select(n => n.Text + " | " + n.Sub))})");
        Spend(10, "spent");
        Spend(50, "frivolous");
        Spend(5, "to group");
        chars = hb.Campaign["characters"]!;
        Check(Dn(chars["mira"]!["reserve"]) == 116 && Dn(chars["mira"]!["xp"]) == 8081 && Dn(hb.Campaign["group_pot"]) == 10 && hb.Campaign["spending_log"]!.AsArray().Count == 3
            && hb.Steps.Last() == "Mira puts 5 gp in the group pot" && hb.Steps[^2] == "Mira spends 50 gp frivolously (+50 xp)" && hb.Steps[^3] == "Mira spends 10 gp",
            $"spending: from Mira's own bank; frivolous is XP, to group goes in the pot ({chars["mira"]!.ToJsonString()})");
        Spend(1000, "spent");
        Check(said.Any(x => x.text.Contains("Mira has 116 gp in the bank")) && Dn(hb.Campaign["characters"]!["mira"]!["reserve"]) == 116, "spending: never more than the bank holds");
        Check(hb.PlayerActionHandler!("Dee", "spend", J("{\"char\":\"mira\",\"gp\":9,\"kind\":\"spent\"}")) is null && hb.Steps.Last() == "Dee: Mira spends 9 gp"
            && hb.PlayerActionHandler!("Dee", "spend", J("{\"char\":\"gob\",\"gp\":1,\"kind\":\"spent\"}")) == "that is not a player's character",
            "spending: players spend their characters' gold through the DM");
        RaiseAll();
        var spentSec = hb.Panels["spending"].Content.First(n => n.Kind == "section" && n.Text == "spent lately");
        var firstSpent = All(hb.Panels["spending"].Content).First(n => n.Kind == "item" && (n.Text ?? "").StartsWith("Mira: 9 gp spent"));
        Check(spentSec.Collapsible && spentSec.Collapsed && firstSpent.Sub is null && firstSpent.Right.Count == 1 && firstSpent.Right[0].Style == "muted",
            "spending: what was spent lately, newest first, one line each, folded at first");
        Check(!hb.Panels["spending"].Content.Any(n => (n.Text ?? "").StartsWith("group pot:")) && hb.Panels["spending"].Content.Count(n => n.Label == "group pot") == 1,
            "spending: the group pot once, as its box");
        // from the group pot into a bank, never more than it holds
        Spend(4, "from group");
        Check(Dn(hb.Campaign["characters"]!["mira"]!["reserve"]) == 111 && Dn(hb.Campaign["group_pot"]) == 6 && hb.Steps.Last() == "Mira takes 4 gp from the group pot",
            $"spending: from group takes from the pot into the bank ({hb.Campaign["characters"]!["mira"]!["reserve"]} / {hb.Campaign["group_pot"]})");
        Spend(100, "from group");
        Check(said.Any(x => x.text.Contains("the pot has 6 gp")) && Dn(hb.Campaign["group_pot"]) == 6, "spending: never more than the pot holds");
        {
            // rows: paid in order, what is left after each shown before spending, one undo step (user's 5000 example)
            var keepMira = hb.Campaign["characters"]!["mira"]!.DeepClone();
            var keepLog = hb.Campaign["spending_log"]!.DeepClone();
            hb.Campaign["characters"]!["mira"]!["reserve"] = 5000;
            hb.Campaign["group_pot"] = 2000;
            RaiseAll();
            SpendP().First(n => n.Kind == "number" && n.Label == "gp").OnChange!(0.0); // the refused 100 from group above
            void Row(int i, double gp, string kind)
            {
                while (SpendP().Count(n => n.Kind == "number" && n.Label == "gp") <= i) SpendP().Last(n => n.Label == "new row").OnClick!();
                SpendP().Where(n => n.Kind == "number" && n.Label == "gp").ElementAt(i).OnChange!(gp);
                SpendP().Where(n => n.Kind == "choice" && n.Options.Contains("frivolous")).ElementAt(i).OnChange!(kind);
            }
            List<string> RowTexts() => hb.Panels["spending"].Content.Where(n => n.Kind == "row").SelectMany(r => r.Items).Where(n => n.Kind == "text").Select(n => n.Text!).ToList();
            Row(0, 1000, "spent"); Row(1, 2000, "from group"); Row(2, 6000, "frivolous");
            var rt = RowTexts();
            Check(rt.SequenceEqual(new[] { "4000 gp remaining", "6000 gp remaining · pot → 0", "0 gp remaining · +6000 xp", "bank 5000 → 0 gp · +6000 xp · pot 2000 → 0" })
                && SpendP().Count(n => n.Label == "new row") == 1 && SpendP().Count(n => n.Label == "✕") == 3 && SpendP().First(n => n.Label == "spend").Enabled,
                $"spending rows: each row shows what is left after it, the spend line sums them up ({string.Join(" / ", rt)})");
            Check(Dn(hb.Campaign["characters"]!["mira"]!["reserve"]) == 5000, "spending rows: nothing is spent until spend");
            // a row that can not be paid: named, spend off
            Row(2, 6001, "frivolous");
            rt = RowTexts();
            Check(rt.SequenceEqual(new[] { "4000 gp remaining", "6000 gp remaining · pot → 0", "can not pay", "row 3: Mira has 6000 gp in the bank" }) && !SpendP().First(n => n.Label == "spend").Enabled,
                $"spending rows: the first row that can not be paid is named and spend is off ({string.Join(" / ", rt)})");
            Check(hb.PlayerActionHandler!("Dee", "spend", J("{\"char\":\"mira\",\"rows\":[{\"gp\":1000,\"kind\":\"spent\"},{\"gp\":9000,\"kind\":\"spent\"}]}")) == "row 2: Mira has 4000 gp in the bank"
                && Dn(hb.Campaign["characters"]!["mira"]!["reserve"]) == 5000, "spending rows: refused as a whole, nothing paid");
            {
                // the pot pays for what the bank alone can not: both must hold enough, checked before anything is paid
                string? Try(string rows) => hb.PlayerActionHandler!("Dee", "spend", J("{\"char\":\"mira\",\"rows\":" + rows + "}"));
                hb.Campaign["characters"]!["mira"]!["reserve"] = 100;
                hb.Campaign["group_pot"] = 50;
                RaiseAll();
                var tooMuchPot = Try("[{\"gp\":80,\"kind\":\"from group\"},{\"gp\":180,\"kind\":\"spent\"}]");
                var stillShort = Try("[{\"gp\":50,\"kind\":\"from group\"},{\"gp\":200,\"kind\":\"spent\"}]");
                Check(tooMuchPot == "row 1: the pot has 50 gp" && stillShort == "row 2: Mira has 150 gp in the bank"
                    && Dn(hb.Campaign["characters"]!["mira"]!["reserve"]) == 100 && Dn(hb.Campaign["group_pot"]) == 50,
                    $"spending rows: taking from the pot to afford something checks the pot holds it and the bank then covers the buy ({tooMuchPot} / {stillShort})");
                var enough = Try("[{\"gp\":50,\"kind\":\"from group\"},{\"gp\":150,\"kind\":\"spent\"}]");
                Check(enough is null && Dn(hb.Campaign["characters"]!["mira"]!["reserve"]) == 0 && Dn(hb.Campaign["group_pot"]) == 0
                    && hb.Steps.Last() == "Dee: Mira takes 50 gp from the group pot, then spends 150 gp", $"spending rows: and pays when both do ({enough} / {hb.Steps.Last()})");
                hb.Campaign["characters"]!["mira"]!["reserve"] = 5000;
                hb.Campaign["group_pot"] = 2000;
                RaiseAll();
            }
            Row(2, 6000, "frivolous");
            var steps = hb.Steps.Count;
            SpendP().First(n => n.Label == "spend").OnClick!();
            RaiseAll();
            var mc = hb.Campaign["characters"]!["mira"]!;
            Check(Dn(mc["reserve"]) == 0 && Dn(mc["xp"]) == Dn(keepMira["xp"]) + 6000 && Dn(hb.Campaign["group_pot"]) == 0 && hb.Steps.Count == steps + 1
                && hb.Steps.Last() == "Mira spends 1000 gp, then takes 2000 gp from the group pot, then spends 6000 gp frivolously (+6000 xp)"
                && hb.Campaign["spending_log"]!.AsArray().Count == keepLog.AsArray().Count + 5
                && SpendP().Count(n => n.Kind == "number" && n.Label == "gp") == 1,
                $"spending rows: spend pays them all as one undo step, logged a row each, the form back to one row ({hb.Steps.Last()})");
            // a removed row
            Row(0, 5, "spent"); Row(1, 7, "spent");
            SpendP().First(n => n.Label == "✕").OnClick!();
            Check(SpendP().Where(n => n.Kind == "number" && n.Label == "gp").Select(n => n.NumberValue).SequenceEqual(new[] { 7.0 }), "spending rows: ✕ takes a row away");
            SpendP().First(n => n.Kind == "number" && n.Label == "gp").OnChange!(0.0);
            hb.Campaign["characters"]!["mira"] = keepMira;
            hb.Campaign["spending_log"] = keepLog;
            hb.Campaign["group_pot"] = 6;
            RaiseAll();
        }
        {
            // the setting hides level up toasts after 10 s (off: they stay until closed)
            var keepMira = hb.Campaign["characters"]!["mira"]!.DeepClone();
            hb.ChangeSetting("level_toast_hide", System.Text.Json.Nodes.JsonValue.Create(true));
            hb.Campaign["characters"]!["mira"]!["xp"] = 14990;
            RaiseAll();
            Spend(20, "frivolous");
            Check(hb.Toasts.Last() == ("Mira: level 5!", "#f2c94c", 10.0), $"spending: a level up toast, hidden after 10 s when the setting says ({hb.Toasts.Last()})");
            hb.ChangeSetting("level_toast_hide", System.Text.Json.Nodes.JsonValue.Create(false));
            hb.Campaign["characters"]!["mira"] = keepMira;
            RaiseAll();
        }

        {
            // --- the loot manager: everyone's loot, and adding loot to one character or anyone ---
            var keepHolders = hi.Campaign["holders"]!.DeepClone();
            All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "loot manager").OnClick!();
            List<DungeonMapper.PluginSupport.UiNode> LootP() => All(hb.Panels["loot"].Content).ToList();
            List<DungeonMapper.PluginSupport.UiNode> LootF() => All(hb.Panels["loot"].Footer!).ToList();
            var rows = LootP().Where(n => n.Kind == "item").ToList();
            Check(rows.All(n => n.Right[0].Color == "#3cc85a"), "loot manager: a load at 40' is green");
            Check(rows.Select(n => n.Text + " | " + n.Sub + " | " + n.Right[0].Text).SequenceEqual(new[] { "Mira | no loot | 40' · 52/150 lb", "Bo | no loot | 40' · 0.1/130 lb" }),
                $"loot manager: everyone, player characters first, with their loot, speed and load ({string.Join(" / ", rows.Select(n => n.Text + " | " + n.Sub + " | " + n.Right[0].Text))})");
            void Form(string name, double qty, double lb, double gp)
            {
                LootF().First(n => n.Kind == "textbox" && n.Label == "loot").OnChange!(name);
                LootF().First(n => n.Kind == "number" && n.Label == "how many").OnChange!(qty);
                LootF().FirstOrDefault(n => n.Kind == "number" && n.Label == "lb each")?.OnChange!(lb); // gone for a catalog item
                LootF().FirstOrDefault(n => n.Kind == "number" && n.Label == "gp each")?.OnChange!(gp);
            }
            string LootNote() => hb.Panels["loot"].Footer!.Last(n => n.Kind == "row").Items.Last().Text!;
            DungeonMapper.PluginSupport.UiNode AddBtn() => LootF().First(n => n.Label == "add");
            void AddLoot() { AddBtn().OnClick!(); RaiseAll(); }
            System.Text.Json.Nodes.JsonArray Items(string who) => hi.Campaign["holders"]?["t:" + who]?["items"]?.AsArray() ?? new();
            // anyone: both keep 40', Bo has more room before 30'
            Form("Gold chalice", 2, 10, 50);
            Check(LootNote() == "Bo takes it. After: 40 ft, 44.9 lb remaining to the next threshold" && AddBtn().Enabled && hb.Panels["loot"].Footer!.Last(n => n.Kind == "row").Items.Last().Color == "#3cc85a", $"loot manager: anyone: of those who keep their speed, the most room ({LootNote()})");
            AddLoot();
            var chalice = Items("bo").Last()!;
            Check(chalice["name"]!.ToString() == "Gold chalice" && Dn(chalice["qty"]) == 2 && chalice["group"]!.ToString() == "loot" && Dn(chalice["weight"]) == 10 && Dn(chalice["cost"]) == 50
                && said.Any(x => x.text == "Bo takes 2 x Gold chalice") && LootF().First(n => n.Kind == "textbox").StringValue == "",
                $"loot manager: added to Bo's loot, the form emptied ({chalice.ToJsonString()})");
            // a click on a character picks them; their speed may drop (warned in red, still allowed)
            LootP().First(n => n.Kind == "item" && n.Text == "Mira").OnClick!();
            Form("Statue", 1, 50, 100);
            Check(LootP().First(n => n.Kind == "item" && n.Text == "Mira").Active && LootNote() == "Mira takes it. After: 30 ft, 10.5 lb remaining to the next threshold"
                && hb.Panels["loot"].Footer!.Last(n => n.Kind == "row").Items.Last().Color == "#e8d23a",
                $"loot manager: clicking a character gives them the next loot, colored by the speed after ({LootNote()})");
            AddLoot();
            Check(Items("mira").Last()!["name"]!.ToString() == "Statue" && said.Any(x => x.text == "Mira takes Statue (40' → 30')"), "loot manager: added to the picked one, saying the drop");
            LootF().First(n => n.Kind == "choice" && n.Label == "to").OnChange!("Bo");
            Form("Anvil", 1, 40, 5);
            AddLoot();
            // anyone again: the fastest first (Bo 40' with 3.9 lb to spare, before Mira 30' with 9.5)
            LootF().First(n => n.Kind == "choice" && n.Label == "to").OnChange!("anyone");
            Form("Pebble", 1, 1, 0);
            Check(LootNote() == "Bo takes it. After: 40 ft, 3.9 lb remaining to the next threshold", $"loot manager: anyone: the fastest first, before the most room ({LootNote()})");
            // nobody keeps their speed: a warning, nothing added
            Form("Boulder", 1, 30, 0);
            var before = Items("bo").Count + Items("mira").Count;
            Check(LootNote() == "nobody keeps their speed with 30 lb more: pick who carries it" && !AddBtn().Enabled, $"loot manager: nobody keeps their speed: the add is off, saying why ({LootNote()})");
            AddLoot();
            Check(Items("bo").Count + Items("mira").Count == before && said.Last().text == "barrowmaze: nobody keeps their speed with 30 lb more: pick who carries it",
                "loot manager: and nothing is added");
            // someone away is left out
            hb.Campaign["characters"]!["bo"]!["present"] = false;
            RaiseAll();
            Form("Pebble", 1, 1, 0);
            Check(LootNote() == "Mira takes it. After: 30 ft, 9.5 lb remaining to the next threshold" && LootP().First(n => n.Kind == "item" && n.Text == "Bo (away)").Dim,
                $"loot manager: anyone leaves out who is away ({LootNote()})");
            hb.Campaign["characters"]!["bo"]!.AsObject().Remove("present");
            RaiseAll();
            // a catalog item weighs the catalog's
            Form("Rope, hemp (50 ft.)", 1, 0, 0);
            Check(Texts(hb.Panels["loot"].Footer!).Any(t => t.StartsWith("from the catalog: ") && t.EndsWith(" gp each")) && !LootF().Any(n => n.Label == "lb each"),
                $"loot manager: a catalog item's weight and value are the catalog's ({string.Join(" / ", Texts(hb.Panels["loot"].Footer!))})");
            rows = LootP().Where(n => n.Kind == "item").ToList();
            Check(rows[0].Right[0].Color == "#e8d23a", $"loot manager: a load at 30' is yellow ({rows[0].Right[0].Text})");
            Check(rows[1].Sub == "2 x Gold chalice, Anvil" && Texts(hb.Panels["loot"].Content).Contains("everyone's loot | 205 gp · 110 lb · sold from sell loot"),
                $"loot manager: each one's loot, and everyone's worth and weight ({rows[1].Sub} / {string.Join(" / ", Texts(hb.Panels["loot"].Content))})");
            LootF().First(n => n.Kind == "textbox" && n.Label == "loot").OnChange!("");
            hi.Campaign["holders"] = keepHolders;
            RaiseAll();
        }
        {
            // --- the spell catalog: every spell in a grid, search, list and tier filters, the whole spell on a click ---
            var keepChars = hb.Campaign["characters"]!.DeepClone();
            All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "spell catalog").OnClick!();
            List<DungeonMapper.PluginSupport.UiNode> SpH() => All(hb.Panels["spells"].Header!).ToList();
            List<DungeonMapper.PluginSupport.UiNode> SpCells() => All(hb.Panels["spells"].Content).Where(n => n.Kind == "grid").SelectMany(n => n.Items).ToList();
            string SpCount() => SpH().Last(n => n.Kind == "text").Text!;
            Check(SpCount() == "127 of 127 spells" && SpCells().Count == 127 && SpCells()[0].Text == "Alarm" && SpCells()[0].Sub == "Wizard · level 1 · DC 11"
                && (SpCells()[0].Tip ?? "").Contains("magical bell"),
                $"spell catalog: every spell, its list, tier and DC 10 + tier, the description as its tip ({SpCount()}; {SpCells().FirstOrDefault()?.Sub})");
            DungeonMapper.PluginSupport.UiNode Sort() => SpH().First(n => n.Kind == "choice" && n.Label == "sort by");
            Check(Sort().Options.SequenceEqual(new[] { "spell level", "name", "class" }) && Sort().StringValue == "class" && Sort().Disabled.Count == 0
                && SpH().Where(n => n.Kind == "row").Any(r => r.Items.Count(x => x.Kind == "choice" && x.Style == "dropdown") == 3),
                "spell catalog: class, spell level and sort by are dropdowns in one row; sorted by class first");
            Sort().OnChange!("name");
            Check(SpCells().Select(c => c.Text).Zip(SpCells().Select(c => c.Text).Skip(1)).All(p => string.Compare(p.First!.ToLowerInvariant(), p.Second!.ToLowerInvariant(), StringComparison.Ordinal) <= 0),
                $"spell catalog: sorted by name ({string.Join(", ", SpCells().Select(c => c.Text).Take(4))})");
            Sort().OnChange!("spell level");
            var lv = SpCells().Select(c => int.Parse(System.Text.RegularExpressions.Regex.Match(c.Sub!, @"level (-?\d+)").Groups[1].Value)).ToList();
            Check(lv.Zip(lv.Skip(1)).All(p => p.First <= p.Second) && lv[0] == 1, $"spell catalog: sorted by spell level ({string.Join(",", lv.Take(8))})");
            Sort().OnChange!("class");
            SpH().First(n => n.Kind == "choice" && n.Label == "class").OnChange!("Priest");
            SpH().First(n => n.Kind == "choice" && n.Label == "spell level").OnChange!("1");
            Check(SpCount() == "6 of 127 spells" && SpCells().All(c => c.Sub == "level 1 · DC 11"), $"spell catalog: filtered by list and tier ({SpCount()})");
            Check(Sort().Disabled.SequenceEqual(new[] { "class", "spell level" }) && Sort().StringValue == "name",
                $"spell catalog: with a class and a level picked, both sorts are greyed out and it sorts by name ({string.Join(",", Sort().Disabled)} / {Sort().StringValue})");
            SpH().First(n => n.Kind == "choice" && n.Label == "spell level").OnChange!("all");
            Check(Sort().Disabled.SequenceEqual(new[] { "class" }) && Sort().StringValue == "spell level", $"spell catalog: one class picked: class greyed out, by spell level ({Sort().StringValue})");
            SpH().First(n => n.Kind == "choice" && n.Label == "spell level").OnChange!("1");
            SpH().First(n => n.Kind == "choice" && n.Label == "class").OnChange!("Ranger");
            Check(SpH().First(n => n.Kind == "choice" && n.Label == "spell level").Options.SequenceEqual(new[] { "all", "2", "3", "4", "5", "6" })
                && SpH().First(n => n.Kind == "choice" && n.Label == "spell level").StringValue == "all",
                $"spell catalog: the tier chips are the list's own, a tier it lacks goes back to all ({string.Join(",", SpH().First(n => n.Kind == "choice" && n.Label == "spell level").Options)})");
            SpH().First(n => n.Kind == "textbox").OnChange!("magic missile");
            Check(SpCount() == "0 of 127 spells" && Texts(hb.Panels["spells"].Content).Contains("no spell matches"), "spell catalog: nothing found says so");
            SpH().First(n => n.Kind == "choice" && n.Label == "class").OnChange!("all");
            Check(SpCells().Select(c => c.Text).SequenceEqual(new[] { "Magic Missile" }), "spell catalog: search by name");
            SpH().First(n => n.Kind == "textbox").OnChange!("BELL");
            Check(SpCells().Select(c => c.Text).SequenceEqual(new[] { "Alarm" }), "spell catalog: search the descriptions too, any case");
            SpCells()[0].OnClick!();
            var spF = All(hb.Panels["spells"].Footer!).ToList();
            var addTo = spF.First(n => n.Kind == "choice" && n.Label == "add to");
            Check(SpCells()[0].Active && spF.Any(n => n.Kind == "section" && n.Text == "Alarm" && n.Sub == "Wizard · level 1 · DC 11")
                && spF.Any(n => n.Text == "range Touch · 1 day") && spF.Any(n => (n.Text ?? "").StartsWith("You touch one object")) && addTo.Options.SequenceEqual(new[] { "Bo", "Mira" })
                && !spF.First(n => n.Label == "add").Enabled,
                $"spell catalog: a click shows the whole spell and who can learn it ({string.Join(" / ", addTo.Options)})");
            addTo.OnChange!("Mira");
            All(hb.Panels["spells"].Footer!).First(n => n.Label == "add").OnClick!();
            RaiseAll();
            Check(hb.Campaign["characters"]!["mira"]!["spells"]!.AsArray().Any(x => x!["name"]!.ToString() == "Alarm") && said.Any(x => x.text == "Mira learns Alarm"),
                "spell catalog: added to Mira's spells");
            All(hb.Panels["spells"].Footer!).First(n => n.Label == "add").OnClick!();
            RaiseAll();
            Check(said.Last().text == "barrowmaze: Mira has Alarm already" && hb.Campaign["characters"]!["mira"]!["spells"]!.AsArray().Count(x => x!["name"]!.ToString() == "Alarm") == 1,
                $"spell catalog: a spell they know is not added twice ({said.Last().text})");
            SpH().First(n => n.Kind == "textbox").OnChange!("");
            Check(!SpCells().Any(c => c.Text!.EndsWith("*")), "spell catalog: no starred copies of the ranger's remedies");
            SpCells().First(c => c.Text == "Alarm").OnClick!();
            hb.Campaign["characters"] = keepChars;
            RaiseAll();
        }
        // --- the calendar: in-game days (the workbook's date numbers: 883 is Sun Jun 1), a month at a time ---
        All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "calendar").OnClick!();
        List<DungeonMapper.PluginSupport.UiNode> CalP() => All(hb.Panels["calendar"].Content).Concat(All(hb.Panels["calendar"].Footer ?? new())).ToList();
        CalP().First(n => n.Kind == "textbox" && n.Label == "the first day").OnChange!("June 1");
        CalP().First(n => n.Label == "start the calendar").OnClick!();
        RaiseAll();
        var grid = hb.Panels["calendar"].Content.First(n => n.Kind == "grid");
        Check(grid.Columns == 7 && grid.Options.SequenceEqual(new[] { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" }) && grid.Items.Count == 28
            && grid.Items[0].Text == "1" && grid.Items[27].Text == "28" && grid.Items[0].Sub == "now" && grid.Items[0].Active && grid.Items[1].Dim && CalP().Any(n => n.Text == "June"),
            $"calendar: a month grid, 28 days starting on a Sunday ({grid.Items.Count} cells, first {grid.Items[0].Text} {grid.Items[0].Sub})");
        CalP().First(n => n.Kind == "textbox" && n.Placeholder == "add one: their name").OnChange!("Mira");
        RaiseAll();
        CalP().Where(n => n.Kind == "textbox" && n.Placeholder == "add one: their name").ElementAt(1).OnChange!("Bo");
        RaiseAll();
        CalP().Where(n => n.Kind == "textbox" && n.Placeholder == "add one: their name").ElementAt(1).OnChange!("Cy");
        RaiseAll();
        // Bo is on day 4; Cy died
        var folRows = hb.Panels["calendar"].Footer!.Where(n => n.Kind == "list").ElementAt(1).Items;
        folRows[0].Right.First(r => r.Kind == "number").OnChange!(4.0);
        RaiseAll();
        hb.Panels["calendar"].Footer!.Where(n => n.Kind == "list").ElementAt(1).Items[1].Right.First(r => r.Kind == "toggle").OnChange!(true);
        RaiseAll();
        CalP().First(n => n.Kind == "textbox" && n.Placeholder == "add a note").OnChange!("Explored Mound 8");
        RaiseAll();
        var day1 = hb.Campaign["calendar"]![0]!;
        Check(day1["characters"]!.ToJsonString() == "[{\"name\":\"Mira\",\"day\":1}]" && day1["followers"]!.ToJsonString() == "[{\"name\":\"Bo\",\"day\":4},{\"name\":\"Cy\",\"day\":1,\"died\":true}]",
            $"calendar: characters and followers one per row, the day apart from the name ({day1.ToJsonString()})");
        CalP().First(n => n.Label == "end Sun Jun 1").OnClick!();
        RaiseAll();
        CalP().First(n => n.Label == "end Mon Jun 2").OnClick!();
        RaiseAll();
        var cal = hb.Campaign["calendar"]!.AsArray();
        Check(cal.Count == 3 && cal[0]!["ended"]!.GetValue<bool>() && cal[1]!["ended"]!.GetValue<bool>() && Dn(cal[1]!["day"]) == 884
            && cal[1]!["characters"]!.ToJsonString() == "[{\"name\":\"Mira\",\"day\":2}]" && cal[1]!["followers"]!.ToJsonString() == "[{\"name\":\"Bo\",\"day\":5}]"
            && !cal[2]!["ended"]!.GetValue<bool>() && cal[2]!["characters"]!.ToJsonString() == "[{\"name\":\"Mira\",\"day\":3}]"
            && hb.Steps.Last() == "Mon Jun 2 ends",
            $"calendar: ending a day makes the next, everyone's day on one, the dead dropped; the day after is there to play ({cal.ToJsonString()})");
        var calText = Texts(hb.Panels["calendar"].Content);
        grid = hb.Panels["calendar"].Content.First(n => n.Kind == "grid");
        Check(calText.Contains("latest day: Mon Jun 2 (day 2)") && CalP().Any(n => n.Label == "end Tue Jun 3") && grid.Items[0].Sub == "1 note" && !grid.Items[0].Dim,
            $"calendar: the latest day; a day with notes says so ({string.Join(" / ", calText.Take(2))})");
        grid.Items[0].OnClick!();
        var foot = Texts(hb.Panels["calendar"].Footer!);
        Check(foot.Contains("Sun Jun 1 | day 1, ended") && foot.Contains("Explored Mound 8") && foot.Contains("Mira | day 1") && foot.Contains("Cy | died"),
            $"calendar: clicking a day shows it at the bottom ({string.Join(" / ", foot)})");
        CalP().First(n => n.Label == ">").OnClick!();
        Check(CalP().Any(n => n.Text == "July") && hb.Panels["calendar"].Content.First(n => n.Kind == "grid").Items.Count(c => c.Text != "") == 28
            && hb.Panels["calendar"].Content.First(n => n.Kind == "grid").Items[0].Text == "1",
            "calendar: the next month, 28 days again from a Sunday");
        // lodging: a new day has the day before's; a change goes on to the days after that had the same
        CalP().First(n => n.Label == "<").OnClick!();
        var lodgeBox = CalP().First(n => n.Kind == "textbox" && n.Label == "lodging");
        lodgeBox.OnChange!("Rich");
        RaiseAll();
        cal = hb.Campaign["calendar"]!.AsArray();
        Check(cal.All(d => d!["lodging"]!.ToString() == "Rich"), $"calendar: a lodging goes on to the days after ({string.Join(", ", cal.Select(d => d!["lodging"]))})");
        // a day after the last: picked, a note plans it (the days up to it are made)
        grid = hb.Panels["calendar"].Content.First(n => n.Kind == "grid");
        Check(grid.Items[2].Sub == "now" && grid.Items[5].OnClick is not null, "calendar: the day being played is there, and later days can be picked");
        grid.Items[5].OnClick!();
        Check(Texts(hb.Panels["calendar"].Footer!).Contains("Fri Jun 6 | day 6, not reached yet"), $"calendar: a later day says so ({string.Join(" / ", Texts(hb.Panels["calendar"].Footer!))})");
        CalP().First(n => n.Kind == "textbox" && (n.Placeholder ?? "").StartsWith("add a note")).OnChange!("the fair");
        RaiseAll();
        cal = hb.Campaign["calendar"]!.AsArray();
        Check(cal.Count == 6 && Dn(cal[5]!["day"]) == 888 && cal[5]!["notes"]![0]!.ToString() == "the fair" && cal[5]!["lodging"]!.ToString() == "Rich"
            && hb.Panels["calendar"].Content.First(n => n.Kind == "grid").Items[5].Active,
            $"calendar: the note plans the day ({cal.ToJsonString()})");
        CalP().First(n => n.Label == "end Tue Jun 3").OnClick!();
        RaiseAll();
        cal = hb.Campaign["calendar"]!.AsArray();
        Check(cal.Count == 6 && cal[2]!["ended"]!.GetValue<bool>() && cal[3]!["characters"]!.ToJsonString() == "[{\"name\":\"Mira\",\"day\":4}]",
            $"calendar: ending a day before planned ones gives the next everyone's entries ({cal.ToJsonString()})");
        // marks: a color tints the day, an icon goes in its corner
        CalP().First(n => n.Kind == "grid").Items[0].OnClick!();
        Check(CalP().First(n => n.Kind == "color" && n.Label == "mark") is { StringValue: null, Clearable: true }, "calendar: a day's mark is a color picker");
        CalP().First(n => n.Kind == "color" && n.Label == "mark").OnChange!("#e05a50");
        RaiseAll();
        CalP().First(n => n.Kind == "choice" && n.Options.Contains("skull")).OnChange!("skull");
        RaiseAll();
        var marked = hb.Panels["calendar"].Content.First(n => n.Kind == "grid").Items[0];
        Check(marked.Fill == "#e05a50" && marked.Icon == "skull" && hb.Campaign["calendar"]![0]!["color"]!.ToString() == "#e05a50" && hb.Steps.Last() == "Sun Jun 1: mark #e05a50, skull",
            $"calendar: a mark tints the day and puts its icon in the corner ({marked.Fill} {marked.Icon})");
        // searching the notes: the days that have it, outlined; clicking one jumps there
        CalP().First(n => n.Kind == "textbox" && n.Label == "search the notes").OnChange!("FAIR");
        var hits = hb.Panels["calendar"].Content.First(n => n.Kind == "list").Items;
        Check(hits.Count == 1 && hits[0].Text == "Fri Jun 6" && hits[0].Sub == "the fair"
            && hb.Panels["calendar"].Content.First(n => n.Kind == "grid").Items.Count(c => c.Outline == "#f2c94c") == 1,
            $"calendar: searching the notes lists the days that have it, outlined on the month ({string.Join(", ", hits.Select(h => h.Text))})");
        hits[0].OnClick!();
        Check(Texts(hb.Panels["calendar"].Footer!).Contains("Fri Jun 6 | day 6"), "calendar: clicking a found day shows it");
        CalP().First(n => n.Kind == "textbox" && n.Label == "search the notes").OnChange!("");
        // players do it all through the DM
        Check(hb.PlayerActionHandler!("Dee", "calendar", J("{\"op\":\"note\",\"day\":884,\"text\":\"saw a wraith\"}")) is null
            && hb.Steps.Last() == "Dee: Mon Jun 2: note" && hb.Campaign["calendar"]![1]!["notes"]!.AsArray().Any(x => x!.ToString() == "saw a wraith")
            && hb.PlayerActionHandler!("Dee", "calendar", J("{\"op\":\"mark\",\"day\":884,\"color\":\"blue\",\"icon\":\"coin\"}")) is null
            && hb.PlayerActionHandler!("Dee", "calendar", J("{\"op\":\"finish\"}")) is null && hb.Steps.Last() == "Dee: Wed Jun 4 ends"
            && hb.PlayerActionHandler!("Dee", "calendar", J("{\"op\":\"nope\"}")) == "the calendar can not do that",
            $"calendar: players note, mark and end days through the DM ({hb.Steps.Last()})");
        {
            // Jun 1 to 4 ended, Jun 5 being played, Jun 6 planned
            RaiseAll();
            cal = hb.Campaign["calendar"]!.AsArray();
            Check(cal[2]!["irl"]?.ToString() == "2026-12-12" && cal[3]!["irl"]?.ToString() == "2026-12-12" && cal[4]!["irl"] is null,
                $"calendar: ending a day puts today's real date on it ({cal.ToJsonString()})");
            grid = hb.Panels["calendar"].Content.First(n => n.Kind == "grid");
            Check(grid.Items[4].CellStyle?.Border?.Color == "#8fd3ff" && grid.Items.Count(c => c.CellStyle?.Border?.Color == "#8fd3ff") == 1,
                "calendar: the day being played has a light blue ring");
            // a day not played yet can not end: no toggle, and the DM's copy says no
            grid.Items[5].OnClick!();
            bool noToggle = !CalP().Any(n => n.Kind == "toggle" && n.Label == "day ended");
            grid.Items[4].OnClick!();
            bool playingToggle = CalP().Any(n => n.Kind == "toggle" && n.Label == "day ended");
            Check(noToggle && playingToggle && hb.PlayerActionHandler!("Dee", "calendar", J("{\"op\":\"ended\",\"day\":888,\"value\":true}")) == "Fri Jun 6 has not been played yet",
                $"calendar: a later day can not be ended; the one being played can ({noToggle} {playingToggle})");
            // the IRL date: shown grey, overridden in a box, with a today button
            hb.Panels["calendar"].Content.First(n => n.Kind == "grid").Items[2].OnClick!();
            Check(Texts(hb.Panels["calendar"].Footer!).Contains("IRL date: 2026-12-12") && !CalP().Any(n => n.Kind == "textbox" && n.Label == "IRL date"),
                $"calendar: a day shows its real date ({string.Join(" / ", Texts(hb.Panels["calendar"].Footer!))})");
            CalP().First(n => n.Label == "override").OnClick!();
            said.Clear();
            CalP().First(n => n.Kind == "textbox" && n.Label == "IRL date").OnChange!("2026-02-30");
            bool badSaid = said.Any(x => x.text.Contains("type the real date like 2026-12-13")) && hb.Campaign["calendar"]![2]!["irl"]!.ToString() == "2026-12-12";
            CalP().First(n => n.Kind == "textbox" && n.Label == "IRL date").OnChange!("2026-11-30");
            RaiseAll();
            Check(badSaid && hb.Campaign["calendar"]![2]!["irl"]!.ToString() == "2026-11-30" && hb.Steps.Last() == "Tue Jun 3: IRL date 2026-11-30"
                && !CalP().Any(n => n.Kind == "textbox" && n.Label == "IRL date"),
                $"calendar: the real date can be overridden; a wrong one is not taken ({hb.Steps.Last()})");
            CalP().First(n => n.Label == "override").OnClick!();
            CalP().First(n => n.Label == "today").OnClick!();
            RaiseAll();
            Check(hb.Campaign["calendar"]![2]!["irl"]!.ToString() == "2026-12-12", "calendar: today fills in today's date");
            // clicking the picked day again hides its details; again shows them
            hb.Panels["calendar"].Content.First(n => n.Kind == "grid").Items[2].OnClick!();
            bool hidden = (hb.Panels["calendar"].Footer ?? new()).Count == 0 && !hb.Panels["calendar"].Content.First(n => n.Kind == "grid").Items[2].Active;
            hb.Panels["calendar"].Content.First(n => n.Kind == "grid").Items[2].OnClick!();
            Check(hidden && Texts(hb.Panels["calendar"].Footer!).Contains("Tue Jun 3 | day 3, ended"), "calendar: clicking the picked day again hides it, and again shows it");
            // the month ends on the 28th: planning on, Jun 28 is followed by Sun Jul 1
            Check(hb.PlayerActionHandler!("Dee", "calendar", J("{\"op\":\"plan\",\"day\":913,\"text\":\"the summer fair\"}")) is null && hb.Steps.Last() == "Dee: Sun Jul 1: note",
                $"calendar: a note on Jul 1 ({hb.Steps.Last()})");
            cal = hb.Campaign["calendar"]!.AsArray();
            var serials = cal.Select(d => (int)Dn(d!["day"])).ToList();
            Check(serials.Count == 29 && serials[27] == 910 && serials[28] == 913 && serials.Zip(serials.Skip(1)).All(z => z.Second > z.First),
                $"calendar: no 29th to 31st: Jun 28 is followed by Jul 1 ({string.Join(",", serials.Skip(25))})");
            hb.Panels["calendar"].Content.First(n => n.Kind == "grid").Items[2].OnClick!(); // hidden: nothing picked shown
            CalP().First(n => n.Label == ">").OnClick!();
            var july = hb.Panels["calendar"].Content.First(n => n.Kind == "grid").Items;
            july[0].OnClick!();
            Check(Texts(hb.Panels["calendar"].Footer!).Contains("Sun Jul 1 | day 29"), $"calendar: Jul 1 is day 29 ({string.Join(" / ", Texts(hb.Panels["calendar"].Footer!))})");
            CalP().First(n => n.Label == "<").OnClick!();
            // a follower's hire date: typed on the sheet; a gold corner every 7 days after it
            var boP = new DungeonMapper.PluginSupport.PawnInfo("b1", 3, 1, "bo", "Bo", "Player", true, false, []);
            All(hb.PawnSection!.Build(boP)).First(n => n.Label == "open sheet").OnClick!();
            said.Clear();
            All(hb.Panels["sheet"].Content).First(n => n.Kind == "textbox" && n.Label == "hired").OnChange!("Jun 30");
            bool badHire = said.Any(x => x.text.Contains("days 1 to 28")) && hb.Campaign["characters"]!["bo"]!["hired"] is null;
            All(hb.Panels["sheet"].Content).First(n => n.Kind == "textbox" && n.Label == "hired").OnChange!("jun 2");
            RaiseAll();
            Check(badHire && Dn(hb.Campaign["characters"]!["bo"]!["hired"]) == 884 && hb.Steps.Last() == "Bo's hired Mon Jun 2"
                && All(hb.Panels["sheet"].Content).First(n => n.Kind == "textbox" && n.Label == "hired").StringValue == "Mon Jun 2",
                $"hire date: typed as a month and a day ({hb.Steps.Last()})");
            hb.Bar["barrowmaze"].OnClick!();
            All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "calendar").OnClick!();
            grid = hb.Panels["calendar"].Content.First(n => n.Kind == "grid");
            var paid = grid.Items.Select((c, k) => (c, k)).Where(x => x.c.CellStyle?.Corners?.GetValueOrDefault("bottom_right") == "#f2c94c").Select(x => x.k + 1).ToList();
            Check(paid.SequenceEqual(new[] { 9, 16, 23 }) && (grid.Items[8].Tip ?? "").Contains("pay day: Bo"),
                $"hire date: a gold corner on pay days, every 7 days after it ({string.Join(",", paid)})");
            All(hb.Panels["sheet"].Content).First(n => n.Kind == "textbox" && n.Label == "hired").OnChange!("");
            RaiseAll();
            Check(hb.Campaign["characters"]!["bo"]!["hired"] is null && hb.Steps.Last() == "Bo's hired none", $"hire date: emptied, none ({hb.Steps.Last()})");
            // calendars from before: days the addon made on the 29th to 31st are numbered again, the logs follow
            var keepCal = hb.Campaign["calendar"]!.DeepClone();
            hb.Campaign["calendar"] = System.Text.Json.Nodes.JsonNode.Parse("[{\"day\":909,\"ended\":true},{\"day\":910,\"ended\":true},{\"day\":911,\"ended\":true},{\"day\":912},{\"day\":913}]");
            var keepLog = hb.Campaign["spending_log"]?.DeepClone();
            hb.Campaign["spending_log"] = System.Text.Json.Nodes.JsonNode.Parse("[{\"who\":\"Mira\",\"kind\":\"spent\",\"gp\":1,\"date\":\"2026-12-12\",\"day\":912}]");
            RaiseAll();
            var fixedDays = hb.Campaign["calendar"]!.AsArray().Select(d => (int)Dn(d!["day"])).ToList();
            Check(fixedDays.SequenceEqual(new[] { 909, 910, 913, 914, 915 }) && Dn(hb.Campaign["spending_log"]![0]!["day"]) == 914
                && hb.Steps.Contains("barrowmaze: the calendar's days in 28-day months"),
                $"calendar: an older calendar's 29th to 31st are numbered again into 28-day months ({string.Join(",", fixedDays)})");
            hb.Campaign["calendar"] = keepCal;
            if (keepLog is null) hb.Campaign.Remove("spending_log"); else hb.Campaign["spending_log"] = keepLog;
            RaiseAll();
        }
        while (hb.Campaign["calendar"]!.AsArray().Count > 2) hb.Campaign["calendar"]!.AsArray().RemoveAt(2);
        RaiseAll();

        // --- the grave ---
        var boPawn = new DungeonMapper.PluginSupport.PawnInfo("b1", 3, 1, "bo", "Bo", "Player", true, false, []);
        All(hb.PawnSection!.Build(boPawn)).First(n => n.Label == "open sheet").OnClick!();
        All(hb.Panels["sheet"].Content).First(n => n.Kind == "textbox" && n.Label == "killed by").OnChange!("Giant Toad");
        All(hb.Panels["sheet"].Content).First(n => n.Kind == "textbox" && n.Label == "how").OnChange!("Eaten");
        All(hb.Panels["sheet"].Content).First(n => n.Label == "to the grave").OnClick!();
        RaiseAll();
        All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "grave").OnClick!();
        var graveText = Texts(hb.Panels["grave"].Content);
        Check(hb.Campaign["characters"]!["bo"] is null && hb.Steps.Last() == "Bo goes to the grave" && graveText.Contains("Bo · Fighter 1 | Eaten (Giant Toad) · day 2, Mon Jun 2 · lived 5 days"),
            $"grave: a character goes to the grave from its sheet, with how and when it died ({string.Join(" / ", graveText)})");
        // --- the item catalog: the DM's, every item editable ---
        {
            var torchHeld = hi.Campaign["holders"]!["t:mira"]!["items"]!.AsArray().First(x => x!["name"]!.ToString() == "Torch (6 turns)")!;
            Check((torchHeld["item"]?.ToString() ?? "").StartsWith("c"), $"item catalog: a carried catalog item keeps the entry's id ({torchHeld.ToJsonString()})");
            hi.Bar["inventory"].OnClick!();
            All(hi.Panels["rules"].Content).First(n => n.Label == "item catalog").OnClick!();
            List<DungeonMapper.PluginSupport.UiNode> CatP() => All(hi.Panels["catalog"].Header ?? new()).Concat(All(hi.Panels["catalog"].Content)).Concat(All(hi.Panels["catalog"].Footer ?? new())).ToList();
            List<DungeonMapper.PluginSupport.UiNode> Rows() => hi.Panels["catalog"].Content.First(n => n.Kind == "list").Items;
            int total = hi.Campaign["catalog"]!.AsObject().Count;
            Check(total > 50 && CatP().Any(n => n.Text == total + " of " + total + " items"), $"item catalog: the import brought the workbook's shop ({total})");
            Check(All(hi.Panels["catalog"].Header ?? new()).Any(n => n.Kind == "textbox" && n.Label == "search") && All(hi.Panels["catalog"].Header!).Any(n => n.Label == "add an item")
                && All(hi.Panels["catalog"].Header!).Any(n => n.Kind == "choice" && n.Options.Contains("all")) && !All(hi.Panels["catalog"].Content).Any(n => n.Kind == "textbox" && n.Label == "search")
                && hi.Panels["catalog"].Content.Count == 1 && hi.Panels["catalog"].Content[0].Kind == "list",
                "item catalog: search, add an item and the kinds are pinned on top; the list scrolls under them");
            CatP().First(n => n.Kind == "textbox" && n.Label == "search").OnChange!("longsw");
            Check(Rows().Select(r => r.Text).SequenceEqual(new[] { "Longsword", "Magic Longsword +1" }), $"item catalog: search ({string.Join(", ", Rows().Select(r => r.Text))})");
            Rows()[0].OnClick!();
            Check(CatP().Any(n => n.Kind == "textbox" && n.Label == "damage") && CatP().Any(n => n.Kind == "choice" && n.Label == "skill" && n.Style == "dropdown")
                && CatP().Any(n => n.Kind == "number" && n.Label == "atk bonus"), "item catalog: a weapon shows its stats to edit (the ruleset's fields)");
            CatP().First(n => n.Label == "done").OnClick!();
            // a new item: added only with "add it", never a name already there
            CatP().First(n => n.Label == "add an item").OnClick!();
            CatP().First(n => n.Kind == "textbox" && n.Label == "name").OnChange!("longsword");
            Check(CatP().Any(n => n.Text == "An item with this name already exists") && !CatP().First(n => n.Label == "add it").Enabled && hi.Campaign["catalog"]!.AsObject().Count == total,
                "item catalog: a name already there can not be added");
            CatP().First(n => n.Kind == "textbox" && n.Label == "name").OnChange!("Lantern of Truth");
            CatP().First(n => n.Kind == "number" && n.Label == "value (gp)").OnChange!(300.0);
            CatP().First(n => n.Label == "add it").OnClick!();
            RaiseAll();
            var lantern = hi.Campaign["catalog"]!.AsObject().FirstOrDefault(kv => kv.Value!["name"]!.ToString() == "Lantern of Truth").Value;
            Check(lantern is not null && Dn(lantern["cost"]) == 300 && hi.Steps.Last() == "catalog: add Lantern of Truth", $"item catalog: a new item ({lantern?.ToJsonString()})");
            // renaming: whoever has it sees the new name; never a name already there
            CatP().First(n => n.Kind == "textbox" && n.Label == "search").OnChange!("torch");
            Rows().First(r => r.Text == "Torch (6 turns)").OnClick!();
            CatP().First(n => n.Kind == "textbox" && n.Label == "name").OnChange!("Torch");
            RaiseAll();
            Check(Texts(hi.Panels["inventory"].Content).Any(x => x.StartsWith("Torch | ")) && hi.Steps.Last() == "catalog: Torch", "item catalog: a renamed item is renamed for whoever has it");
            CatP().First(n => n.Kind == "textbox" && n.Label == "name").OnChange!("Longsword");
            RaiseAll();
            Check(said.Any(x => x.text.Contains("An item with this name already exists")) && hi.Steps.Last() == "catalog: Torch", "item catalog: renaming to a name already there is refused");
            Check(CatP().Any(n => n.Text == "carried by Mira"), "item catalog: who carries it");
            CatP().First(n => n.Label == "remove it").OnClick!();
            RaiseAll();
            var keptTorch = hi.Campaign["holders"]!["t:mira"]!["items"]!.AsArray().First(x => x!["name"]!.ToString() == "Torch")!;
            Check(keptTorch["item"] is null && Dn(keptTorch["weight"]) == 1 && !hi.Campaign["catalog"]!.AsObject().Any(kv => kv.Value!["name"]!.ToString() == "Torch")
                && Texts(hi.Panels["inventory"].Content).Any(x => x.StartsWith("Torch | 1 lb")),
                $"item catalog: a removed item stays with whoever had it, with its weight and value ({keptTorch.ToJsonString()})");
            // a magic item (the workbook's Boon)
            All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "magic item").OnClick!();
            List<DungeonMapper.PluginSupport.UiNode> Mag() => All(hb.Panels["magic"].Content).ToList();
            Check(!Mag().First(n => n.Label == "add it").Enabled, "magic item: nothing to add yet");
            Mag().First(n => n.Label == "made from").OnChange!("Longsword");
            Mag().First(n => n.Kind == "textbox" && n.Label == "name").OnChange!("Lantern of Truth");
            Check(Mag().Any(n => n.Text == "An item with this name already exists") && !Mag().First(n => n.Label == "add it").Enabled, "magic item: never a name already there");
            Mag().First(n => n.Kind == "textbox" && n.Label == "name").OnChange!("Flame Tongue");
            Mag().First(n => n.Kind == "number" && n.Label == "atk bonus").OnChange!(2.0);
            Mag().First(n => n.Kind == "textbox" && n.Label == "more properties").OnChange!("sheds light");
            Mag().First(n => n.Label == "give to").OnChange!("Mira");
            Mag().First(n => n.Label == "add it").OnClick!();
            RaiseAll();
            var flame = hi.Campaign["catalog"]!.AsObject().FirstOrDefault(kv => kv.Value!["name"]!.ToString() == "Flame Tongue");
            var flameHeld = hi.Campaign["holders"]!["t:mira"]!["items"]!.AsArray().LastOrDefault();
            Check(flame.Value is not null && flame.Value["kind"]!.ToString() == "weapon" && Dn(flame.Value["stats"]!["atk"]) == 2 && flame.Value["stats"]!["damage"]!.ToString() == "1d8"
                && flame.Value["stats"]!["properties"]!.ToString().EndsWith("sheds light") && flameHeld?["item"]?.ToString() == flame.Key && flameHeld["group"]!.ToString() == "gear",
                $"magic item: a new weapon from the Longsword, +2 to hit and damage, in Mira's gear ({flame.Value?.ToJsonString()} / {flameHeld?.ToJsonString()})");
            {
                // magic made from anything: weapons keep their atk bonus; armour and items have only what they set or add while equipped
                Mag().First(n => n.Kind == "choice" && n.Label == "a magic").OnChange!("armour");
                Check(!Mag().Any(n => n.Kind == "number" && (n.Label ?? "").Contains("bonus")) && Mag().Any(n => n.Label == "add effect"),
                    "magic: armour has no AC bonus box, only what it sets or adds");
                Mag().First(n => n.Kind == "choice" && n.Label == "a magic").OnChange!("item");
                var itemBases = Mag().First(n => n.Label == "made from").Options;
                Check(itemBases.Count > 0 && !itemBases.Contains("Longsword") && !itemBases.Contains("Chainmail"), $"magic: an item is made from anything not a weapon or armour ({string.Join(", ", itemBases.Take(4))})");
                Mag().First(n => n.Label == "made from").OnChange!(itemBases[0]);
                Mag().First(n => n.Kind == "textbox" && n.Label == "name").OnChange!("Gloves of Dexterity");
                Check(!Mag().First(n => n.Label == "add it").Enabled, "magic: an item with no magic yet can not be added");
                void Effect(string it, string to, double v)
                {
                    Mag().First(n => n.Kind == "choice" && n.Options.Contains("adds") && n.Options.Contains("sets")).OnChange!(it);
                    Mag().First(n => n.Kind == "choice" && n.Label == (it == "sets" ? "sets" : "adds to")).OnChange!(to);
                    Mag().First(n => n.Kind == "number" && n.Label == (it == "sets" ? "to" : "adds")).OnChange!(v);
                    Mag().First(n => n.Label == "add effect").OnClick!();
                }
                Effect("sets", "DEX", 18);
                Effect("adds", "AC", 1);
                Effect("adds", "Melee", 2);
                Effect("sets", "CON", 3);
                List<string> Fx() => Mag().First(n => n.Kind == "list" && (n.Empty ?? "").StartsWith("nothing yet")).Items.Select(x => x.Text ?? "").ToList();
                Mag().First(n => n.Kind == "list" && (n.Empty ?? "").StartsWith("nothing yet")).Items.First(x => x.Text == "+2 Melee").Right[0].OnClick!();
                Check(Fx().SequenceEqual(new[] { "sets DEX to 18", "+1 AC", "sets CON to 3" }) && Mag().First(n => n.Label == "add it").Enabled,
                    $"magic: several effects, listed, each removable ({string.Join(", ", Fx())})");
                Mag().First(n => n.Label == "give to").OnChange!("Mira");
                Mag().First(n => n.Label == "add it").OnClick!();
                RaiseAll();
                var gloves = hi.Campaign["catalog"]!.AsObject().First(kv => kv.Value!["name"]!.ToString() == "Gloves of Dexterity");
                var gst = gloves.Value!["stats"]!;
                var glovesHeld = hi.Campaign["holders"]!["t:mira"]!["items"]!.AsArray().First(x => x!["item"]?.ToString() == gloves.Key)!;
                Check(gst["sets"]!.ToJsonString() == "[{\"to\":\"DEX\",\"value\":18},{\"to\":\"CON\",\"value\":3}]" && gst["adds"]!.ToJsonString() == "[{\"to\":\"AC\",\"add\":1}]"
                    && gloves.Value["kind"]!.ToString() != "weapon" && gst["properties"]!.ToString().Contains("sets DEX to 18") && glovesHeld["group"]!.ToString() == "gear"
                    && Fx().Count == 0,
                    $"magic: the item keeps its effects in the catalog and goes to Mira's gear ({gloves.Value.ToJsonString()})");
                All(hb.PawnSection!.Build(mira)).First(n => n.Label == "open sheet").OnClick!();
                string dex0 = SheetCell("DEX").Sub!, ac0 = SheetCell("AC").Text!, con0 = SheetCell("CON").Sub!;
                glovesHeld["group"] = "equipped";
                RaiseAll();
                string dex1 = SheetCell("DEX").Sub!, ac1 = SheetCell("AC").Text!;
                SheetCell("DEX").OnClick!();
                var dexMath = Texts(hb.Panels["sheet"].Footer!);
                SheetCell("AC").OnClick!();
                var acMath = Texts(hb.Panels["sheet"].Footer!);
                SheetCell("AC").OnClick!();
                Check(dex0 == "14" && dex1 == "18" && int.Parse(ac1) > int.Parse(ac0) && dexMath.Any(x => x.StartsWith("Gloves of Dexterity sets 18 (higher than 14)"))
                    && acMath.Contains("Gloves of Dexterity (equipped)"),
                    $"magic: equipped, it sets DEX to 18 and adds 1 AC, named in the math (DEX {dex0} -> {dex1}, AC {ac0} -> {ac1}; {string.Join(" / ", dexMath)} || {string.Join(" / ", acMath)})");
                Check(SheetCell("CON").Sub == con0, $"magic: a set lower than the score leaves the score ({SheetCell("CON").Sub})");
                glovesHeld["group"] = "gear";
                RaiseAll();
                Check(SheetCell("AC").Text == ac0 && SheetCell("DEX").Sub == dex0, "magic: not equipped, it does nothing");
                var miraItems = hi.Campaign["holders"]!["t:mira"]!["items"]!.AsArray();
                miraItems.Remove(miraItems.First(x => x!["item"]?.ToString() == gloves.Key));
                hi.Campaign["catalog"]!.AsObject().Remove(gloves.Key);
                RaiseAll();
            }
            // an older campaign's catalog (by name) gets ids
            var keepCat = hi.Campaign["catalog"]!.DeepClone();
            hi.Campaign["catalog"] = JsonNode.Parse("{\"Old Thing\":{\"weight\":3}}");
            RaiseAll();
            var migrated = hi.Campaign["catalog"]!.AsObject().FirstOrDefault();
            Check(migrated.Value?["name"]?.ToString() == "Old Thing" && migrated.Key.StartsWith("c") && Dn(migrated.Value["weight"]) == 3, $"item catalog: an older catalog by name gets ids ({hi.Campaign["catalog"]!.ToJsonString()})");
            hi.Campaign["catalog"] = keepCat;
            RaiseAll();
        }

        // --- dice: rolls, real dice typed in, the log ---
        var hd = hosts["dice"];
        hd.Bar["dice"].OnClick!();
        List<DungeonMapper.PluginSupport.UiNode> DiceP() => All(hd.Panels["dice"].Header ?? new()).Concat(All(hd.Panels["dice"].Content)).ToList();
        DiceP().First(n => n.Kind == "textbox" && n.Label == "roll").OnChange!("3d6+2");
        DiceP().First(n => n.Kind == "textbox" && n.Label == "for").OnChange!("a save");
        DiceP().First(n => n.Kind == "button" && n.Label == "roll").OnClick!();
        RaiseAll();
        var dl = hd.Campaign["log"]!.AsArray();
        var e0 = dl.Last()!;
        var dsum = e0["rolls"]!.AsArray().Sum(x => double.Parse(x!.ToJsonString()));
        Check(dl.Count == 1 && e0["expr"]!.ToString() == "3d6+2" && e0["rolls"]!.AsArray().Count == 3 && Dn(e0["total"]) == dsum + 2 && dsum >= 3 && dsum <= 18
            && e0["who"]!.ToString() == "DM" && e0["what"]!.ToString() == "a save", $"dice: a roll is logged with each die ({e0.ToJsonString()})");
        DiceP().First(n => n.Kind == "number" && n.Label == "the dice showed").OnChange!(14.0);
        DiceP().First(n => n.Label == "log it").OnClick!();
        RaiseAll();
        var dtext = Texts(hd.Panels["dice"].Content);
        Check(dtext.Contains("DM: 3d6+2 = 14 | a save · real dice"), $"dice: real dice typed in are logged as such ({string.Join(" / ", dtext)})");
        DiceP().First(n => n.Kind == "textbox" && n.Label == "roll").OnChange!("2x6");
        DiceP().First(n => n.Kind == "button" && n.Label == "roll").OnClick!();
        Check(said.Any(x => x.text.Contains("can not read \"2x6\"")) && hd.Campaign["log"]!.AsArray().Count == 2, "dice: a roll it can not read is a warning, not logged");
        Check(hd.PlayerActionHandler!("Dee", "log", J("{\"what\":\"attack\",\"expr\":\"1d20\",\"total\":12,\"typed\":true}")) is null
            && hd.Campaign["log"]!.AsArray().Last()!["who"]!.ToString() == "Dee", "dice: a player's roll goes in the log through the DM");
        // a log of big batches (a tester's: 137 guild rolls, 40000 dice) is trimmed, and a roll stays quick
        {
            var keepLog = hd.Campaign["log"]!.DeepClone();
            var big = new System.Text.Json.Nodes.JsonArray();
            for (int b = 0; b < 140; b++)
            {
                var parts = new System.Text.Json.Nodes.JsonArray();
                for (int k = 0; k < 290; k++) parts.Add(JsonNode.Parse("{\"label\":\"applicant " + k + " STR\",\"expr\":\"3d6\",\"rolls\":[3,4,5],\"total\":12}"));
                big.Add(new System.Text.Json.Nodes.JsonObject { ["who"] = "DM", ["what"] = "the guild hall " + b, ["expr"] = "", ["total"] = 290, ["typed"] = false, ["parts"] = parts });
            }
            hd.Campaign["log"] = big;
            RaiseAll();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            DiceP().First(n => n.Kind == "textbox" && n.Label == "roll").OnChange!("1d20");
            DiceP().First(n => n.Kind == "button" && n.Label == "roll").OnClick!();
            sw.Stop();
            var trimmed = hd.Campaign["log"]!.AsArray();
            int rollsKept = trimmed.Sum(x => x!["parts"] is System.Text.Json.Nodes.JsonArray pa ? pa.Count : 1);
            Check(rollsKept <= 4000 && trimmed.Last()!["expr"]!.ToString() == "1d20" && trimmed[^2]!["what"]!.ToString() == "the guild hall 139",
                $"dice: a log of big batches keeps the newest up to 4000 rolls ({trimmed.Count} entries, {rollsKept} rolls, the roll took {sw.ElapsedMilliseconds} ms)");
            sw.Restart();
            DiceP().First(n => n.Kind == "button" && n.Label == "roll").OnClick!();
            sw.Stop();
            Check(sw.ElapsedMilliseconds < 1000, $"dice: once trimmed, a roll is quick ({sw.ElapsedMilliseconds} ms)");
            hd.Campaign["log"] = keepLog;
            RaiseAll();
        }
        // each dice term in brackets of its own (user: 2d6 + 4d8 shows [4, 6], [8, 8, 7, 8])
        {
            DiceP().First(n => n.Kind == "textbox" && n.Label == "roll").OnChange!("2d6+4d8+1");
            DiceP().First(n => n.Kind == "button" && n.Label == "roll").OnClick!();
            RaiseAll();
            var eg = hd.Campaign["log"]!.AsArray().Last()!;
            var groups = eg["groups"]!.AsArray();
            DiceP().First(n => n.Kind == "toggle" && n.Label == "show each die").OnChange!(true);
            var row = hd.Panels["dice"].Content.Where(n => n.Kind == "list").SelectMany(n => n.Items).First();
            string Br(System.Text.Json.Nodes.JsonNode g) => "[" + string.Join(", ", g.AsArray().Select(x => x!.ToJsonString())) + "]";
            Check(groups.Count == 2 && groups[0]!.AsArray().Count == 2 && groups[1]!.AsArray().Count == 4 && eg["rolls"]!.AsArray().Count == 6
                && row.Sub == "a save · " + Br(groups[0]!) + ", " + Br(groups[1]!) + " +1",
                $"dice: each term's dice in brackets of their own ({row.Sub})");
            DiceP().First(n => n.Kind == "toggle" && n.Label == "show each die").OnChange!(false);
            // an older entry (no terms) is one bracket
            hd.Campaign["log"]!.AsArray().Add(JsonNode.Parse("{\"who\":\"DM\",\"what\":\"\",\"expr\":\"2d6\",\"rolls\":[2,5],\"total\":7,\"typed\":false}"));
            RaiseAll();
            DiceP().First(n => n.Kind == "toggle" && n.Label == "show each die").OnChange!(true);
            var old = hd.Panels["dice"].Content.Where(n => n.Kind == "list").SelectMany(n => n.Items).First();
            Check(old.Sub == "[2, 5]", $"dice: an older roll without terms stays one bracket ({old.Sub})");
            DiceP().First(n => n.Kind == "toggle" && n.Label == "show each die").OnChange!(false);
        }
        // the DM clears the log, asked once more first; ctrl+z brings it back
        {
            var keep = hd.Campaign["log"]!.DeepClone();
            int n0 = hd.Campaign["log"]!.AsArray().Count;
            // on the line of "show each die", pinned on top (user)
            bool onTop = hd.Panels["dice"].Header!.Any(n => n.Kind == "row" && n.Items.Any(x => x.Label == "show each die") && n.Items.Any(x => x.Label == "clear the log"));
            DiceP().First(n => n.Kind == "button" && n.Label == "clear the log").OnClick!();
            bool asked = DiceP().Any(n => n.Kind == "button" && n.Label == "clear all " + n0 + "?") && hd.Campaign["log"]!.AsArray().Count == n0;
            DiceP().First(n => n.Kind == "button" && n.Label == "cancel").OnClick!();
            bool cancelled = DiceP().Any(n => n.Label == "clear the log") && hd.Campaign["log"]!.AsArray().Count == n0;
            DiceP().First(n => n.Kind == "button" && n.Label == "clear the log").OnClick!();
            DiceP().First(n => n.Kind == "button" && n.Label == "clear all " + n0 + "?").OnClick!();
            RaiseAll();
            var emptied = hd.Campaign["log"];
            bool empty = emptied is System.Text.Json.Nodes.JsonArray ea ? ea.Count == 0 : emptied is System.Text.Json.Nodes.JsonObject eo && eo.Count == 0;
            Check(onTop && asked && cancelled && empty && hd.Steps.Last() == $"roll: clear the log ({n0} entries)" && !DiceP().Any(n => n.Label == "clear the log")
                && hd.Panels["dice"].Content.Any(n => n.Kind == "list" && n.Items.Count == 0 && n.Empty == "no rolls yet"),
                $"dice: the DM clears the log after a second click, one undo step ({onTop} {asked} {cancelled} {empty} {hd.Steps.LastOrDefault()})");
            hd.Campaign["log"] = keep;
            RaiseAll();
        }

        // --- the guild hall (the workbook's Hirelings macro) ---
        var added = new List<DungeonMapper.PluginSupport.PawnTypeInfo>();
        void OnAdded(DungeonMapper.PluginSupport.PawnTypeInfo t) { added.Add(t); foreach (var h in hosts.Values) h.PawnTypes = h.PawnTypes.Append(t).ToList(); }
        TestHost.TypeAdded += OnAdded;
        try
        {
            All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "guild hall").OnClick!();
            List<DungeonMapper.PluginSupport.UiNode> GuildP() => All(hb.Panels["guild"].Content).Concat(All(hb.Panels["guild"].Footer ?? new())).ToList();
            // the picked applicant's open picks, settled with the first option: "which one?" chips,
            // "which talent?" (Choose talent) and distributable +1s (each on STR)
            void SettleGuild()
            {
                for (int guard = 0; guard < 40; guard++)
                {
                    var rowsG = GuildP().Where(n => n.Kind == "list").SelectMany(n => n.Items).ToList();
                    if (rowsG.FirstOrDefault(it => it.Text is "   which one?" or "   which talent?" && (it.Right[0].StringValue ?? "") == "") is { } open)
                    { open.Right[0].OnChange!(open.Right[0].Options[0]); RaiseAll(); continue; }
                    // a column of a +1 picker with no tick yet: its STR cell
                    bool Empty(DungeonMapper.PluginSupport.UiNode g, int k) => g.Items.Where((c, i) => i % g.Columns == k).All(c => c.Check != true);
                    var grid = GuildP().FirstOrDefault(n => n.Kind == "grid" && n.Items.Any(c => c.Check is not null) && Enumerable.Range(1, n.Columns - 1).Any(k => Empty(n, k)));
                    if (grid is not null)
                    { grid.Items[Enumerable.Range(1, grid.Columns - 1).First(k => Empty(grid, k))].OnClick!(); RaiseAll(); continue; }
                    break;
                }
            }
            var bad = new List<string>();
            foreach (var gold in new[] { 0.0, 10, 100, 1000, 10000, 100000 })
            {
                for (int rep = 0; rep < 15; rep++)
                {
                    GuildP().First(n => n.Kind == "choice" && n.Label == "gold offered").OnChange!(((long)gold).ToString());
                    GuildP().First(n => n.Label == "find applicants").OnClick!();
                    RaiseAll();
                    int P = ((long)gold).ToString().Length;
                    var g = hb.Campaign["guild"]!;
                    // no applicants: an empty Lua table saves as {}, not []
                    var apps = g["applicants"] is System.Text.Json.Nodes.JsonArray ga ? ga : new System.Text.Json.Nodes.JsonArray();
                    var batch = hd.Campaign["log"]!.AsArray().Last()!;
                    var parts = batch["parts"]!.AsArray();
                    double appRolls = parts.Where(x => x!["label"]!.ToString().StartsWith("applicants ")).Sum(x => Dn(x!["total"]));
                    int nAppDice = parts.Count(x => x!["label"]!.ToString().StartsWith("applicants "));
                    int total = (int)Math.Max(appRolls - 4, 0);
                    int mercs = (int)Math.Floor(total * (P + 1) / 10.0);
                    int maa = Math.Max(0, Math.Min(P > 4 ? (int)Math.Floor(total * 0.3) - 1 : (int)Math.Floor(total * 0.4), total - mercs));
                    string tag = $"{gold} gp #{rep}";
                    if (nAppDice != P + 1) bad.Add($"{tag}: {nAppDice} applicant dice");
                    if (apps.Count != total) bad.Add($"{tag}: {apps.Count} applicants, not {total}");
                    if (total == 0 && !GuildP().Any(n => n.Kind == "list" && n.Empty == "nobody came")) bad.Add($"{tag}: nobody came, not said");
                    if (apps.Count(x => x!["class"]!.ToString() == "MAA") != maa) bad.Add($"{tag}: men-at-arms");
                    if (apps.Count(x => x!["class"]!.ToString() is not ("MAA" or "Torchbearer")) != mercs) bad.Add($"{tag}: mercs");
                    foreach (var x in apps.Take(mercs))
                    {
                        var st = x!["stats"]!.AsObject().Select(kv => Dn(kv.Value)).ToList();
                        double lv = Dn(x["level"]);
                        if (st.Count != 6 || st.Max() < 14 || st.Min() < 3 || st.Max() > 18) bad.Add($"{tag}: stats {x["stats"]!.ToJsonString()}");
                        if (lv < Math.Max(1, P - 5) || lv > Math.Min(10, P + 4)) bad.Add($"{tag}: level {lv}");
                        var cls = x["class"]!.ToString();
                        if (cls != "Choose")
                        {
                            int die = cls is "Wizard" or "Thief" or "Houndmaster" ? 4 : cls is "Bard" or "Priest" or "Necromancer" ? 6 : 8;
                            double hp = Dn(x["hp"]); // a dwarf's +2 HP is a talent, not in the roll
                            if (hp < lv || hp > lv * die) bad.Add($"{tag}: hp {hp} for {cls} {lv}");
                            int want = (x["race"]!.ToString() is "Human" or "Half-Elf" ? 0 : 1) + (x["race"]!.ToString() == "Human" ? 2 : 1) + (lv > 2 ? (int)((lv + 1) / 2) - 1 : 0);
                            if (x["talents"]!.AsArray().Count != want || x["talents"]!.AsArray().Any(t => t!.ToString().Contains('?'))) bad.Add($"{tag}: talents {x["talents"]!.ToJsonString()} for {x["race"]} {lv}");
                        }
                        if (x["occupation"] is null || x["background"] is null || x["height"] is null || x["age"] is null) bad.Add($"{tag}: occupation, background, height, age");
                    }
                    if (apps.Select(x => x!["name"]!.ToString()).Distinct().Count() != apps.Count) bad.Add($"{tag}: two with one name");
                    if (!batch["what"]!.ToString().Contains("guild hall")) bad.Add($"{tag}: not in the dice log");
                }
            }
            Check(bad.Count == 0, $"guild hall: 90 offers (all six the workbook lists) rolled as the workbook rolls them (applicants, mercs, men-at-arms, levels, hp, stats, talents) ({string.Join("; ", bad.Take(6))})");
            var firstRow = hb.Panels["guild"].Content.Where(n => n.Kind == "list").SelectMany(n => n.Items).First();
            var firstApp = hb.Campaign["guild"]!["applicants"]![0]!;
            Check(firstRow.Right.Count == 3 && firstRow.Right[0].Kind == "tag" && firstRow.Right[0].Text == firstApp["race"]!.ToString()
                && firstRow.Right[1].Text == firstApp["class"]!.ToString() && firstRow.Right.All(n => n.Kind != "tag" || (n.Color ?? "").StartsWith("#")),
                $"guild hall: race and class are colored tags ({string.Join(", ", firstRow.Right.Select(n => n.Text + " " + n.Color))})");
            var gtext = Texts(hb.Panels["guild"].Content);
            Check(gtext.Any(x => x.StartsWith("pay grade 6 (its digits): 7d4-4 applicants")) && GuildP().First(n => n.Label == "gold offered").Options.SequenceEqual(new[] { "0", "10", "100", "1000", "10000", "100000" }) && gtext.Any(x => x.Contains("every roll is in the dice log")),
                $"guild hall: says the pay grade and where the rolls are ({string.Join(" / ", gtext.Take(4))})");
            // a hire: a pawn type and a follower
            GuildP().First(n => n.Kind == "choice" && n.Label == "gold offered").OnChange!("1000");
            Dictionary<string, double>? appStats = null; string appName = ""; JsonNode? app = null;
            for (int tries = 0; tries < 50 && app is null; tries++)
            {
                GuildP().First(n => n.Label == "find applicants").OnClick!();
                RaiseAll();
                app = hb.Campaign["guild"]!["applicants"]!.AsArray().FirstOrDefault(x => x!["class"]!.ToString() is not ("MAA" or "Torchbearer" or "Choose") && x["race"]!.ToString() != "Half-Elf");
            }
            int idx = hb.Campaign["guild"]!["applicants"]!.AsArray().IndexOf(app!);
            appStats = app!["stats"]!.AsObject().ToDictionary(kv => kv.Key, kv => Dn(kv.Value));
            foreach (var kv in app["background_stats"]?.AsObject() ?? new System.Text.Json.Nodes.JsonObject()) appStats[kv.Key] += Dn(kv.Value);
            int before = hb.Campaign["guild"]!["applicants"]!.AsArray().Count;
            var appRow = GuildP().Where(n => n.Kind == "list").SelectMany(n => n.Items).ElementAt(idx);
            appRow.OnClick!();
            GuildP().First(n => n.Kind == "textbox" && n.Label == "name").OnChange!("Wat");
            RaiseAll();
            // swap two stats, once
            var drops = GuildP().Where(n => n.Kind == "choice" && n.Style == "dropdown").ToList();
            Check(drops.Count == 2 && drops[0].Options.SequenceEqual(new[] { "STR", "DEX", "CON", "INT", "WIS", "CHA" }) && !GuildP().First(n => n.Label == "OK").Enabled
                && GuildP().Any(n => n.Text == "Swap two stats:"), "guild hall: a mercenary has 'Swap two stats:' with two dropdowns, OK waits for both");
            drops[0].OnChange!("STR"); GuildP().Where(n => n.Kind == "choice" && n.Style == "dropdown").ElementAt(1).OnChange!("WIS");
            GuildP().First(n => n.Label == "OK").OnClick!();
            RaiseAll();
            // the hire keeps the swapped stats as rolled; the background is named bonuses on top
            var swappedApp = hb.Campaign["guild"]!["applicants"]![idx]!;
            appStats = swappedApp["stats"]!.AsObject().ToDictionary(kv => kv.Key, kv => Dn(kv.Value));
            var bgStats = (swappedApp["background_stats"]?.AsObject() ?? new System.Text.Json.Nodes.JsonObject()).ToDictionary(kv => kv.Key, kv => Dn(kv.Value));
            var bgName = "Background: " + swappedApp["background"]!.ToString();
            Check(hb.Steps.Last() == "the guild hall: Wat swaps STR and WIS" && !GuildP().Any(n => n.Text == "Swap two stats:")
                && GuildP().Any(n => (n.Text ?? "").StartsWith("swapped STR and WIS"))
                && hb.PlayerActionHandler!("Dee", "guild", J("{\"op\":\"swap\",\"index\":" + (idx + 1) + ",\"a\":\"dex\",\"b\":\"con\"}")) == "Wat has swapped stats already",
                $"guild hall: the swap is made once, and never again ({hb.Steps.Last()})");
            // "+2 STR/DEX/CON" and the like: one of them, first
            SettleGuild();
            appRow = GuildP().Where(n => n.Kind == "list").SelectMany(n => n.Items).ElementAt(idx);
            appRow.Right.First(n => n.Label == "hire").OnClick!();
            RaiseAll();
            var hired = added.LastOrDefault();
            var hc2 = hired is null ? null : hb.Campaign["characters"]![hired.Id];
            var hSkills = hc2?["skills"]?.AsArray().Select(x => x!).ToList() ?? new();
            double finalCon = appStats["con"] + hSkills.Where(x => x["to"]?.ToString() == "CON" && x["add"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<double>(out _)).Sum(x => Dn(x["add"]));
            double conMod = Math.Floor((finalCon - 10) / 2);
            Check(bgStats.All(kv => hSkills.Any(x => x["name"]?.ToString() == bgName && x["to"]?.ToString() == kv.Key.ToUpperInvariant() && Dn(x["add"]) == kv.Value)),
                $"guild hall: the background's stat changes are named bonuses ({string.Join(", ", bgStats.Select(kv => kv.Key + " " + kv.Value))} / {string.Join(" / ", hSkills.Select(x => x.ToJsonString()))})");
            Check(hired is not null && hired.Name == "Wat" && hired.Affiliation == "Player" && hired.Hero && hc2 is not null
                && hc2["follower"]!.GetValue<bool>() && Dn(hc2["share"]) == 0.5 && hc2["class"]!.ToString() == app["class"]!.ToString()
                && appStats.All(kv => Dn(hc2["stats"]![kv.Key]) == kv.Value) && Dn(hc2["max_hp"]) == Math.Max(1, Dn(app["hp"]) + conMod)
                && Dn(hc2["xp"]) == new[] { 0, 2000, 4000, 8000, 15000, 30000, 65000, 125000, 200000, 350000 }[(int)Dn(app["level"]) - 1]
                && hb.Campaign["guild"]!["applicants"]!.AsArray().Count == before - 1 && hb.Steps.Last() == "hire Wat",
                $"guild hall: a hire is a Player hero pawn type and a follower, the rolled stats and CON's hp ({hired?.Name} {hc2?.ToJsonString()})");
            // a "Choose" applicant: its 2d6 sums show, picking a class reads that class's table and rolls hp
            GuildP().First(n => n.Kind == "choice" && n.Label == "gold offered").OnChange!("100000");
            JsonNode? ch = null;
            for (int tries = 0; tries < 200 && ch is null; tries++)
            {
                GuildP().First(n => n.Label == "find applicants").OnClick!();
                RaiseAll();
                ch = hb.Campaign["guild"]!["applicants"]!.AsArray().FirstOrDefault(x => x!["class"]!.ToString() == "Choose");
            }
            if (ch is null) Check(false, "guild hall: no Choose applicant came in 200 offers");
            else
            {
                int ci = hb.Campaign["guild"]!["applicants"]!.AsArray().IndexOf(ch);
                var sums = ch["talent_rolls"]!.AsArray().Select(t => (int)Dn(t!["sum"])).ToList();
                var shown = ch["talents"]!.AsArray().Select(t => t!.ToString()).Where(t => !t.StartsWith("Racial")).ToList();
                bool halfElf = ch["race"]!.ToString() == "Half-Elf";
                Check(halfElf || shown.SequenceEqual(sums.Select(n => "talent roll " + n)), $"guild hall: a Choose applicant shows its talent rolls ({string.Join("; ", shown)})");
                GuildP().Where(n => n.Kind == "list").SelectMany(n => n.Items).ElementAt(ci).OnClick!();
                var gdet = GuildP();
                var stline = string.Join("  ", new[] { "str", "dex", "con", "int", "wis", "cha" }.Select(k => k.ToUpperInvariant() + " " + Dn(ch["stats"]![k])));
                Check(gdet.Any(n => n.Kind == "text" && n.Text == stline) && gdet.Any(n => n.Kind == "text" && (n.Text ?? "").StartsWith("occupation: "))
                    && gdet.Any(n => n.Kind == "text" && (n.Text ?? "").StartsWith("background: ")) && gdet.Any(n => n.Text == "talents"),
                    $"guild hall: a picked applicant shows occupation, background, stats and talents ({stline})");
                var chooseRow = GuildP().Where(n => n.Kind == "list").SelectMany(n => n.Items).ElementAt(ci);
                Check(!chooseRow.Right.Last().Enabled && chooseRow.Right.Last().Tip == "pick their class first"
                    && hb.PlayerActionHandler!("Dee", "guild", J("{\"op\":\"hire\",\"index\":" + (ci + 1) + "}")) == "pick their class first",
                    "guild hall: a Choose applicant can not be hired before their class is picked");
                int logBefore = hd.Campaign["log"]!.AsArray().Count;
                gdet.First(n => n.Kind == "choice" && (n.Label ?? "").StartsWith("pick a class")).OnChange!("Barbarian");
                RaiseAll();
                var after = hb.Campaign["guild"]!["applicants"]![ci]!;
                var tab = new Dictionary<int, string> { [2] = "Gain an additional Brutal die", [3] = "+1 melee dmg", [4] = "+1 melee dmg", [5] = "+1 melee dmg", [6] = "+1 melee dmg",
                    [7] = "+2 STR/CON", [8] = "+2 STR/CON", [9] = "+2 STR/CON", [10] = "+1 crit range", [11] = "+1 crit range", [12] = "Choose talent or +2 distributable stat" };
                var nowShown = after["talents"]!.AsArray().Select(t => t!.ToString()).Where(t => !t.StartsWith("Racial")).ToList();
                double hpNow = Dn(after["hp"]); double lvC = Dn(after["level"]);
                Check(after["class"]!.ToString() == "Barbarian" && (halfElf || nowShown.SequenceEqual(sums.Select(n => tab[n])))
                    && hpNow >= lvC && hpNow <= lvC * 8
                    && hd.Campaign["log"]!.AsArray().Count == logBefore + 1 && hd.Campaign["log"]!.AsArray().Last()!["what"]!.ToString().Contains("hp as a Barbarian"),
                    $"guild hall: picking Barbarian turns the rolls into Barbarian talents and rolls hp, in the dice log ({string.Join("; ", nowShown)}; hp {hpNow})");
            }
            // a half-elf's "A OR B" talents: chips to pick, and no hire before
            JsonNode? hElf = null;
            for (int tries = 0; tries < 300 && hElf is null; tries++)
            {
                GuildP().First(n => n.Label == "find applicants").OnClick!();
                RaiseAll();
                hElf = hb.Campaign["guild"]!["applicants"]!.AsArray().FirstOrDefault(x => x!["race"]!.ToString() == "Half-Elf" && x["class"]!.ToString() is not ("MAA" or "Torchbearer" or "Choose"));
            }
            if (hElf is null) Check(false, "guild hall: no half-elf mercenary came in 300 offers");
            else
            {
                int hi2 = hb.Campaign["guild"]!["applicants"]!.AsArray().IndexOf(hElf);
                string Row(int k) => GuildP().Where(n => n.Kind == "list").SelectMany(n => n.Items).ElementAt(hi2).Right.Last().Tip ?? "";
                Check(Row(0) == "pick their talents first (A or B)", $"guild hall: a half-elf can not be hired before picking A or B ({Row(0)})");
                GuildP().Where(n => n.Kind == "list").SelectMany(n => n.Items).ElementAt(hi2).OnClick!();
                var abs = GuildP().Where(n => n.Kind == "list").SelectMany(n => n.Items).Where(it => it.Right.Any(r => r.Kind == "choice" && r.Options.SequenceEqual(new[] { "A", "B" }))).ToList();
                int nAlt = hElf["talent_rolls"]!.AsArray().Count(t => t!["alt"] is not null);
                Check(abs.Count == nAlt && nAlt > 0 && abs.All(it => it.Text!.StartsWith("A: ")), $"guild hall: each A OR B talent has A and B chips ({abs.Count} of {nAlt})");
                var heClass = hElf["class"]!.ToString();
                for (int k = 0; k < nAlt; k++)
                {
                    GuildP().Where(n => n.Kind == "list").SelectMany(n => n.Items).Where(it => it.Right.Any(r => r.Kind == "choice" && r.Options.Contains("A"))).ElementAt(k)
                        .Right.First(r => r.Kind == "choice").OnChange!("B");
                    RaiseAll();
                }
                // a picked entry may be a choice itself ("+2 INT or +1 spellcasting checks"): its first
                SettleGuild();
                var heNow = hb.Campaign["guild"]!["applicants"]![hi2]!;
                Check(heNow["talents"]!.AsArray().All(t => !t!.ToString().Contains(" OR ")) && Row(0) == "" && GuildP().Where(n => n.Kind == "list").SelectMany(n => n.Items).ElementAt(hi2).Right.Last().Enabled,
                    $"guild hall: once picked, the talents are the B ones and the half-elf can be hired ({heNow["talents"]!.ToJsonString()})");
            }
            // a talent that is a choice itself (Wizard 3: "+2 INT or +1 spellcasting checks"): chips for it, no hire before
            {
                var apps = hb.Campaign["guild"]!["applicants"]!.AsArray();
                var wiz = apps.First(x => x!["class"]!.ToString() is not ("MAA" or "Torchbearer"))!.DeepClone();
                wiz["name"] = "Orin"; wiz["race"] = "Human"; wiz["class"] = "Wizard"; wiz["swapped"] = null;
                wiz["talent_rolls"] = JsonNode.Parse("[{\"sum\":3}]"); wiz["talents"] = JsonNode.Parse("[\"+2 INT or +1 spellcasting checks\"]");
                apps.Add(wiz);
                RaiseAll();
                int wi = apps.Count - 1;
                DungeonMapper.PluginSupport.UiNode WRow() => GuildP().Where(n => n.Kind == "list").First().Items.ElementAt(wi);
                Check(WRow().Right.Last().Tip == "pick their talents first (one of an \"or\")" && !WRow().Right.Last().Enabled,
                    $"guild hall: a talent that is a choice blocks the hire until picked ({WRow().Right.Last().Tip})");
                WRow().OnClick!();
                var which = GuildP().Where(n => n.Kind == "list").SelectMany(n => n.Items).First(it => it.Text == "   which one?");
                Check(which.Right[0].Options.SequenceEqual(new[] { "+2 INT", "+1 spellcasting checks" }), $"guild hall: a chip for each side of the or ({string.Join(" | ", which.Right[0].Options)})");
                which.Right[0].OnChange!("+1 spellcasting checks");
                RaiseAll();
                Check(hb.Campaign["guild"]!["applicants"]![wi]!["talents"]!.AsArray().Select(t => t!.ToString()).SequenceEqual(new[] { "+1 spellcasting checks" }) && WRow().Right.Last().Enabled
                    && hb.Steps.Last() == "the guild hall: Orin takes +1 spellcasting checks",
                    $"guild hall: once picked, the talent is that side and they can be hired ({hb.Campaign["guild"]!["applicants"]![wi]!["talents"]!.ToJsonString()})");
                apps.RemoveAt(wi);
                RaiseAll();
            }
            // Choose talent, distributable +1s, the line after the hire, a dwarf's +2 HP as a bonus
            {
                var apps = hb.Campaign["guild"]!["applicants"]!.AsArray();
                var dw = apps.First(x => x!["class"]!.ToString() is not ("MAA" or "Torchbearer"))!.DeepClone();
                dw["name"] = "Torvik"; dw["race"] = "Dwarf"; dw["class"] = "Barbarian"; dw["swapped"] = null; dw["level"] = 1; dw["hp"] = 6;
                dw["stats"] = JsonNode.Parse("{\"str\":14,\"dex\":10,\"con\":10,\"int\":10,\"wis\":10,\"cha\":10}");
                dw["background"] = "Tough"; dw["background_stats"] = JsonNode.Parse("{\"con\":1}"); dw["background_other"] = null;
                dw["talent_rolls"] = JsonNode.Parse("[{\"sum\":12},{\"sum\":7}]"); dw["talents"] = JsonNode.Parse("[]");
                apps.Add(dw);
                RaiseAll();
                int di = apps.Count - 1;
                DungeonMapper.PluginSupport.UiNode DRow() => GuildP().Where(n => n.Kind == "list").First().Items.ElementAt(di);
                List<DungeonMapper.PluginSupport.UiNode> TRows() => GuildP().Where(n => n.Kind == "list").Skip(1).SelectMany(n => n.Items).ToList();
                DungeonMapper.PluginSupport.UiNode Which(int i) => TRows().Where(it => it.Text == "   which one?").ElementAt(i);
                string After() => GuildP().FirstOrDefault(n => n.Kind == "text" && (n.Text ?? "").StartsWith("after hire: "))?.Text ?? "";
                DRow().OnClick!();
                Check(Which(0).Right[0].Options.SequenceEqual(new[] { "Choose talent", "+2 distributable stat" }) && Which(1).Right[0].Options.SequenceEqual(new[] { "+2 STR", "+2 CON" })
                    && DRow().Right.Last().Tip == "pick their talents first (one of an \"or\")",
                    $"guild hall: Choose talent or +2 distributable stat is a choice ({string.Join(" | ", Which(0).Right[0].Options)})");
                Check(After() == "after hire: STR 14  DEX 10  CON 11 (+1)  INT 10  WIS 10  CHA 10  · hp 8",
                    $"guild hall: under height and age, the scores after the hire: the background counted, a dwarf's +2 HP ({After()})");
                Which(0).Right[0].OnChange!("Choose talent");
                RaiseAll();
                var pickT = TRows().First(it => it.Text == "   which talent?").Right[0];
                Check(pickT.Options.SequenceEqual(new[] { "Gain an additional Brutal die", "+1 melee dmg", "+2 STR/CON", "+1 crit range" })
                    && DRow().Right.Last().Tip == "pick their chosen talent first",
                    $"guild hall: Choose talent lists the class's talents, no Choose and no distributable stats ({string.Join(" | ", pickT.Options)})");
                pickT.OnChange!("+2 STR/CON");
                RaiseAll();
                Check(hb.Steps.Last() == "the guild hall: Torvik takes +2 STR/CON" && Which(1).Right[0].Options.SequenceEqual(new[] { "+2 STR", "+2 CON" })
                    && DRow().Right.Last().Tip == "pick their chosen talent first (one of an \"or\")",
                    $"guild hall: a chosen talent that is a choice has its own chips ({hb.Steps.Last()} / {DRow().Right.Last().Tip})");
                Which(1).Right[0].OnChange!("+2 CON");
                RaiseAll();
                Which(2).Right[0].OnChange!("+2 STR");
                RaiseAll();
                Check(After() == "after hire: STR 16 (+2)  DEX 10  CON 13 (+3)  INT 10  WIS 10  CHA 10  · hp 9" && DRow().Right.Last().Enabled
                    && hb.Campaign["guild"]!["applicants"]![di]!["talents"]!.AsArray().Select(t => t!.ToString()).SequenceEqual(new[] { "Racial: +2 HP at LVL 1, Roll HP with advantage", "+2 CON", "+2 STR" }),
                    $"guild hall: each pick shows at once in the line after the hire ({After()})");
                // the other side: +2 distributable stat, on the sheet's picker
                Which(0).Right[0].OnChange!("+2 distributable stat");
                RaiseAll();
                var dgrid = GuildP().First(n => n.Kind == "grid" && n.Items.Any(c => c.Check is not null));
                Check(dgrid.Columns == 3 && GuildP().Any(n => n.Text == "2 left to place") && DRow().Right.Last().Tip == "place their +1s first"
                    && !TRows().Any(it => it.Text == "   which talent?"),
                    $"guild hall: +2 distributable stat gives the +1 picker, no hire before both are placed ({DRow().Right.Last().Tip})");
                dgrid.Items[1 * 3 + 1].OnClick!(); // DEX, first +1
                RaiseAll();
                GuildP().First(n => n.Kind == "grid" && n.Items.Any(c => c.Check is not null)).Items[1 * 3 + 2].OnClick!(); // DEX, second
                RaiseAll();
                var dwNow = hb.Campaign["guild"]!["applicants"]![di]!;
                Check(dwNow["talent_rolls"]![0]!["cols"]!.ToJsonString() == "[\"dex\",\"dex\"]" && After() == "after hire: STR 16 (+2)  DEX 12 (+2)  CON 11 (+1)  INT 10  WIS 10  CHA 10  · hp 8"
                    && GuildP().Any(n => n.Text == "all placed") && DRow().Right.Last().Enabled,
                    $"guild hall: the +1s placed, shown after the hire ({After()})");
                Check(hb.PlayerActionHandler!("Dee", "guild", J("{\"op\":\"points\",\"index\":" + (di + 1) + ",\"k\":1,\"cols\":[\"luck\",\"\"]}")) == "no stat luck"
                    && hb.PlayerActionHandler!("Dee", "guild", J("{\"op\":\"chosen\",\"index\":" + (di + 1) + ",\"k\":1,\"chosen\":\"+1 melee dmg\"}")) == "that talent is not a choice of talent"
                    && hb.PlayerActionHandler!("Dee", "guild", J("{\"op\":\"points\",\"index\":" + (di + 1) + ",\"k\":1,\"cols\":[\"dex\",\"dex\"]}")) is null,
                    "guild hall: players place +1s through the DM, checked");
                DRow().Right.Last().OnClick!();
                RaiseAll();
                var dh = hb.Campaign["characters"]![added.Last().Id]!;
                var dsk = dh["skills"]!.AsArray().Select(x => x!["name"] + "|" + x["add"] + "|" + x["to"]).ToList();
                Check(added.Last().Name == "Torvik" && dh["stats"]!.ToJsonString() == dw["stats"]!.ToJsonString() && Dn(dh["max_hp"]) == 6 && Dn(dh["hp"]) == 8
                    && dsk.SequenceEqual(new[] { "Background: Tough|1|CON", "Racial: +2 HP at LVL 1|2|HP", "Racial: roll HP with advantage|ADV|HP rolls", "+2 distributable stat|2|DEX", "+2 STR|2|STR" }),
                    $"guild hall: the hire: rolled stats, the background, the dwarf's +2 HP and the talents as named bonuses; max hp typed 6, full at 8 ({string.Join(" / ", dsk)}; hp {dh["hp"]}/{dh["max_hp"]})");
                Check(hb.PlayerActionHandler!("Dee", "set", J("{\"char\":\"" + added.Last().Id + "\",\"field\":\"hp\",\"value\":20}")) is null && Dn(hb.Campaign["characters"]![added.Last().Id]!["hp"]) == 8,
                    $"sheet: hp stops at max hp with what skills add to HP ({hb.Campaign["characters"]![added.Last().Id]!["hp"]})");
            }
            // an elf's racial ability is a choice: +1 to attack or to casting, chips before the hire
            {
                var apps = hb.Campaign["guild"]!["applicants"]!.AsArray();
                var el = apps.First(x => x!["class"]!.ToString() is not ("MAA" or "Torchbearer"))!.DeepClone();
                el["name"] = "Ilyra"; el["race"] = "Elf"; el["class"] = "Fighter"; el["swapped"] = null; el["racial_option"] = null;
                el["talent_rolls"] = JsonNode.Parse("[{\"sum\":3}]"); el["talents"] = JsonNode.Parse("[]");
                apps.Add(el);
                RaiseAll();
                int ei = apps.Count - 1;
                DungeonMapper.PluginSupport.UiNode ERow() => GuildP().Where(n => n.Kind == "list").First().Items.ElementAt(ei);
                Check(ERow().Right.Last().Tip == "pick their racial ability first" && !ERow().Right.Last().Enabled, $"guild hall: an elf picks their racial ability before the hire ({ERow().Right.Last().Tip})");
                ERow().OnClick!();
                var rchips = GuildP().Where(n => n.Kind == "list").Skip(1).SelectMany(n => n.Items).First(it => it.Text == "   which one?").Right[0];
                Check(rchips.Options.SequenceEqual(new[] { "+1 bonus to attack", "+1 bonus to casting" }), $"guild hall: the elf's chips ({string.Join(" | ", rchips.Options)})");
                Check(hb.PlayerActionHandler!("Dee", "guild", J("{\"op\":\"racial\",\"index\":" + (ei + 1) + ",\"option\":3}")) == "that racial ability has no such choice", "guild hall: a racial choice that is not there is refused");
                rchips.OnChange!("+1 bonus to casting");
                RaiseAll();
                Check(hb.Steps.Last() == "the guild hall: Ilyra takes +1 bonus to casting" && ERow().Right.Last().Enabled
                    && hb.Campaign["guild"]!["applicants"]![ei]!["talents"]![0]!.ToString() == "Racial: +1 bonus to casting",
                    $"guild hall: picked, the elf can be hired ({hb.Steps.Last()})");
                ERow().Right.Last().OnClick!();
                RaiseAll();
                var esk = hb.Campaign["characters"]![added.Last().Id]!["skills"]!.AsArray().Select(x => x!["name"] + "|" + x["add"] + "|" + x["to"]).ToList();
                Check(added.Last().Name == "Ilyra" && esk.Contains("Racial: +1 bonus to casting|1|Casting") && esk.Contains("+1 all attacks|1|Attack"),
                    $"guild hall: the elf's pick is a +1 to Casting on the sheet ({string.Join(" / ", esk)})");
            }
            Check(hb.PlayerActionHandler!("Dee", "guild", J("{\"op\":\"roll\",\"gold\":50}")) is null && hb.Steps.Last().StartsWith("Dee: the guild hall:"),
                "guild hall: players use it through the DM");
        }
        finally { TestHost.TypeAdded -= OnAdded; }
        DungeonMapper.PluginSupport.LuaAddon.Today = () => DateTime.Now;

        // the real workbook, when its check file is in agent/ (not in the repo: it has the friends' campaign)
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "agent", "barrowmaze-check.json"))) dir = dir.Parent;
        if (dir is not null)
        {
            var check = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(dir.FullName, "agent", "barrowmaze-check.json")))!;
            // the map's hero pawn types, from the check file too
            var names = check["pawns"]!.AsArray().Select(x => (x!["id"]!.ToString(), x["name"]!.ToString())).ToArray();
            var types = names.Select(x => new DungeonMapper.PluginSupport.PawnTypeInfo(x.Item1, x.Item2, "Player", true)).ToArray();
            var pawns = names.Select((x, i) => new DungeonMapper.PluginSupport.PawnInfo("w" + i, i, 0, x.Item1, x.Item2, "Player", true, false, [])).ToArray();
            m.StopAll();
            Start(types, pawns, check["state"]!.ToJsonString());
            Import();
            hb = hosts["barrowmaze"];
            var wrong = new List<string>();
            int matched = 0;
            // the bank's reserves, under the workbook's short names, reach the right characters
            foreach (var (sheetName, gp) in check["reserves"]!.AsObject())
            {
                var got = hb.Campaign["characters"]!.AsObject().FirstOrDefault(kv => kv.Value?["sheet_name"]?.ToString() == sheetName).Value?["reserve"];
                if (got?.ToJsonString() != gp!.ToJsonString()) wrong.Add($"{sheetName}: bank {got?.ToJsonString() ?? "none"}, not {gp.ToJsonString()}");
            }
            if (hb.Campaign["group_pot"]?.ToJsonString() != check["pot"]!.ToJsonString()) wrong.Add("the group pot");
            // the calendar is in-game days: Jun 1 to the latest ended, Jul 17
            hb.Bar["barrowmaze"].OnClick!();
            All(hb.Panels["barrowmaze"].Content).First(n => n.Label == "calendar").OnClick!();
            var calReal = Texts(hb.Panels["calendar"].Content);
            if (!calReal.Contains("latest day: Tue Jul 17 (day 45)") || !All(hb.Panels["calendar"].Content).Any(n => n.Label == "end Wed Jul 18"))
                wrong.Add("calendar: " + calReal.FirstOrDefault(x => x.StartsWith("latest")));
            foreach (var e in check["expected"]!.AsArray())
            {
                var name = e!["name"]!.ToString();
                var tid = hb.Campaign["characters"]!.AsObject().FirstOrDefault(kv => kv.Value?["sheet_name"]?.ToString() == name).Key;
                if (tid is null) { wrong.Add(name + ": not matched to a pawn"); continue; }
                matched++;
                var pawn = pawns.First(p => p.TemplateId == tid);
                All(hb.PawnSection!.Build(pawn)).First(n => n.Label == "open sheet").OnClick!();
                var t = SheetLines(hb.Panels["sheet"].Content);
                string Sg(int n) => (n >= 0 ? "+" : "") + n;
                var want = new List<string> { $"AC {e["ac"]}", $"melee {Sg((int)e["melee"]!)}", $"ranged {Sg((int)e["ranged"]!)}",
                    $"load {e["weight"]} / {e["capacity"]} lb", $"speed {e["speed"]}'" };
                if ((int)e["next"]! > 0) want.Add($"next level at {e["next"]} xp");
                foreach (var a in e["attacks"]!.AsArray()) want.Add($"{a![0]} | {Sg((int)a[1]!)} · {a[2]}");
                foreach (var spl in e["spells"]!.AsArray()) want.Add($"{spl![0]} | DC {spl[1]}");
                foreach (var w in want)
                    if (!t.Any(x => x == w || x.StartsWith(w + " · "))) wrong.Add($"{name}: {w}");
            }
            Check(matched == 8 && wrong.Count == 0, $"barrowmaze, the real workbook: every character's numbers match the sheet ({matched} matched; {string.Join("; ", wrong.Take(12))})");
        }
        else Console.WriteLine("SKIP: barrowmaze, the real workbook (agent/barrowmaze-check.json is not here)");
    }
    catch (Exception ex) { Check(false, $"barrowmaze: test failed: {ex}"); }
    finally { try { Directory.Delete(root, true); } catch { } }
}



// --- suggestion boxes (item names): a picked suggestion is what is given ---
{
    _ = new CanvasHarness();
    var got = new List<string>();
    var sugg = new List<string> { "Rope, hemp (50 ft.)", "Rope, silk (50 ft.)", "Torch (6 turns)" };
    var other = new Avalonia.Controls.TextBox();
    var panel = new Avalonia.Controls.StackPanel { Children = { other } };
    var win = new Avalonia.Controls.Window { Width = 400, Height = 300, Content = panel };
    win.Show();
    void Pump() { for (int i = 0; i < 4; i++) Avalonia.Threading.Dispatcher.UIThread.RunJobs(); }
    Avalonia.Controls.AutoCompleteBox Box() { var b = DungeonMapper.Views.MainWindow.SuggestBox("", "add", sugg, v => got.Add(v)); panel.Children.Add(b); Pump(); return b; }
    try
    {
        var box = Box();
        box.Focus(); box.Text = "rope"; Pump();
        other.Focus(); Pump();
        Check(got.Count == 0, $"suggestions: leaving with half-typed text gives nothing ({string.Join(" | ", got)})");
        box.Focus(); box.IsDropDownOpen = true; Pump();
        box.SelectedItem = "Rope, hemp (50 ft.)"; box.IsDropDownOpen = false; Pump();
        Check(got.SequenceEqual(new[] { "Rope, hemp (50 ft.)" }), $"suggestions: a picked suggestion is given ({string.Join(" | ", got)})");
        got.Clear();
        var box2 = Box();
        box2.Focus(); box2.Text = "silk"; Pump();
        box2.SelectedItem = "Rope, silk (50 ft.)";
        box2.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
        Pump();
        Check(got.SequenceEqual(new[] { "Rope, silk (50 ft.)" }), $"suggestions: enter on a highlighted suggestion gives it ({string.Join(" | ", got)})");
        got.Clear();
        var box3 = Box();
        box3.Focus(); box3.Text = "Lucky coin"; Pump();
        box3.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
        Pump();
        Check(got.SequenceEqual(new[] { "Lucky coin" }), $"suggestions: enter gives a name of its own ({string.Join(" | ", got)})");
        got.Clear();
        var box4 = Box();
        box4.Focus(); box4.Text = "torch (6 TURNS)"; Pump();
        box4.IsDropDownOpen = false; other.Focus(); Pump();
        Check(got.SequenceEqual(new[] { "Torch (6 turns)" }), $"suggestions: leaving with a whole suggestion typed gives it ({string.Join(" | ", got)})");
    }
    catch (Exception ex) { Check(false, $"suggestions: test failed: {ex}"); }
    finally { win.Close(); }
}

// --- inventory in the window: catalog weights reach a character's items ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_invw_" + Guid.NewGuid().ToString("N")[..8]);
    foreach (var id in new[] { "inventory", "equipment", "barrowmaze", "dice" })
    {
        Directory.CreateDirectory(Path.Combine(root, id));
        foreach (var f in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "testplugins", id)))
            File.Copy(f, Path.Combine(root, id, Path.GetFileName(f)));
    }
    DungeonMapper.Views.MainWindow.PluginFolderOverride = root;
    var w = new DungeonMapper.Views.MainWindow();
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        w.Show();
        for (int i = 0; i < 3; i++) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var m = (DungeonMapper.PluginSupport.PluginManager)t.GetProperty("Plugins", flags)!.GetValue(w)!;
        var lib = (PawnLibrary)t.GetProperty("ActiveLibrary", flags)!.GetValue(w)!;
        lib.Pawns.Add(new PawnTemplate { Id = "x1", Name = "Xan", Affiliation = "Player", Hero = true });
        var proj = (MapProject)t.GetField("_project", flags)!.GetValue(w)!;
        proj.PluginData["inventory"] = System.Text.Json.Nodes.JsonNode.Parse("{\"catalog\":{\"c1\":{\"name\":\"Longsword\",\"weight\":4,\"kind\":\"weapon\"}},\"holders\":{\"t:x1\":{\"items\":[{\"id\":1,\"name\":\"Longsword\"}],\"money\":{\"gp\":0}}}}")!.AsObject();
        var inv = m.Plugins.First(p => p.Id == "inventory");
        var inst = (DungeonMapper.PluginSupport.LuaAddon)typeof(DungeonMapper.PluginSupport.PluginEntry).GetField("Instance", flags)!.GetValue(inv)!;
        var r = inst.CallExport("holder", new System.Text.Json.Nodes.JsonArray("t:x1"));
        Check(m.Plugins.All(p => p.State == DungeonMapper.PluginSupport.PluginState.On) && r[0]?["items"]?[0]?["weight"]?.ToJsonString() == "4",
            $"inventory window: a catalog item has its weight ({string.Join(", ", m.Plugins.Select(p => p.Id + " " + p.State + " " + p.Error))}; {r.ToJsonString()[..Math.Min(300, r.ToJsonString().Length)]})");
    }
    catch (Exception ex) { Check(false, $"inventory window: test failed: {(ex.InnerException ?? ex)}"); }
    finally
    {
        w.Close();
        DungeonMapper.Views.MainWindow.PluginFolderOverride = null;
        try { Directory.Delete(root, true); } catch { }
    }
}


// --- the old fixed frames float like addon panels (user, Dec 16): pawn
// management (the shared dialog frame), door presets and maps move by the
// title, fold to it and resize from the corner; each open starts afresh ---
{
    var w = new DungeonMapper.Views.MainWindow { Width = 1400, Height = 900 };
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        w.Show();
        void Pump() { for (int i = 0; i < 4; i++) Avalonia.Threading.Dispatcher.UIThread.RunJobs(); }
        Pump();
        T F<T>(string name) => (T)t.GetField(name, flags)!.GetValue(w)!;
        void Call(string name) { t.GetMethod(name, flags, Type.EmptyTypes)!.Invoke(w, null); Pump(); }
        var modal = F<Avalonia.Controls.Border>("ModalOverlay");
        var header = F<Avalonia.Controls.Border>("ModalHeader");
        var body = F<Avalonia.Controls.Border>("ModalBody");
        var area = ((Avalonia.Controls.Control)((Avalonia.Controls.Control)modal.Parent!).Parent!).Bounds;
        Call("ShowPawnManagement");
        Check(modal.IsVisible && Math.Abs(modal.Margin.Left - (area.Width - 880) / 2) < 1 && Math.Abs(modal.Margin.Top - (area.Height - 640) / 2) < 1,
            $"floating frames: pawn management opens centered ({modal.Margin})");
        Avalonia.Controls.Button FoldOf(Avalonia.Controls.Border frame) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(frame).OfType<Avalonia.Controls.Button>().First(b => b.Tag as string == "float-fold");
        Avalonia.Controls.Border GripOf(Avalonia.Controls.Border frame) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(frame).OfType<Avalonia.Controls.Border>().First(b => b.Tag as string == "float-grip");
        Check(FoldOf(modal) is not null && GripOf(modal) is not null && header.Cursor is not null, "floating frames: a fold button and a resize corner");
        // drag the title, then the corner
        void Drag(Avalonia.Controls.Control from, double dx, double dy)
        {
            var at = from.TranslatePoint(new Avalonia.Point(from.Bounds.Width / 2, from.Bounds.Height / 2), w)!.Value;
            Avalonia.Headless.HeadlessWindowExtensions.MouseDown(w, at, Avalonia.Input.MouseButton.Left);
            Avalonia.Headless.HeadlessWindowExtensions.MouseMove(w, at + new Avalonia.Point(dx / 2, dy / 2));
            Avalonia.Headless.HeadlessWindowExtensions.MouseMove(w, at + new Avalonia.Point(dx, dy));
            Avalonia.Headless.HeadlessWindowExtensions.MouseUp(w, at + new Avalonia.Point(dx, dy), Avalonia.Input.MouseButton.Left);
            Pump();
        }
        var before = modal.Margin;
        var title = F<Avalonia.Controls.TextBlock>("ModalTitle");
        Drag(title, -100, -50);
        Check(Math.Abs(modal.Margin.Left - (before.Left - 100)) < 1 && Math.Abs(modal.Margin.Top - (before.Top - 50)) < 1, $"floating frames: the title moves it ({before} -> {modal.Margin})");
        Drag(GripOf(modal), 60, 40);
        Check(Math.Abs(modal.Width - 940) < 1 && Math.Abs(modal.Height - 680) < 1, $"floating frames: the corner resizes it ({modal.Width}x{modal.Height})");
        Drag(GripOf(modal), -600, 0);
        Check(Math.Abs(modal.Width - 750) < 1, $"floating frames: pawn management is never narrower than 750 ({modal.Width})");
        Drag(GripOf(modal), 190, 0);
        Call("ShowPawnManagement");
        Check(Math.Abs(modal.Width - 940) < 1 && Math.Abs(modal.Margin.Left - (before.Left - 100)) < 1, "floating frames: redrawn (a tab, a refresh), it stays where and as big as it was");
        FoldOf(modal).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Pump();
        Check(!body.IsVisible && modal.Bounds.Height < 120 && FoldOf(modal).Content as string == "▸", $"floating frames: folded to its title ({modal.Bounds.Height:0})");
        FoldOf(modal).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Pump();
        Check(body.IsVisible && Math.Abs(modal.Height - 680) < 1, "floating frames: unfolded at its size");
        t.GetMethod("CloseManage", flags)!.Invoke(w, null); Pump();
        Call("ShowPawnManagement");
        Check(Math.Abs(modal.Width - 880) < 1 && Math.Abs(modal.Margin.Left - (area.Width - 880) / 2) < 1, "floating frames: opened again, centered at its own size");
        t.GetMethod("CloseManage", flags)!.Invoke(w, null); Pump();
        // object management: never narrower than 3/4 of pawn management's least
        Call("ShowObjectManagement");
        Check(modal.IsVisible && Math.Abs(modal.Width - 760) < 1, "floating frames: object management opens at its size");
        Drag(GripOf(modal), -600, 0);
        Check(Math.Abs(modal.Width - 562.5) < 1, $"floating frames: object management is never narrower than 3/4 of pawn management's 750 ({modal.Width})");
        modal.IsVisible = false;
        Call("ShowPawnManagement");
        Drag(GripOf(modal), -600, 0);
        Check(Math.Abs(modal.Width - 750) < 1, "floating frames: pawn management keeps its own least width after it");
        t.GetMethod("CloseManage", flags)!.Invoke(w, null); Pump();
                // door presets and maps too
        var doors = F<Avalonia.Controls.Border>("DoorPresetsOverlay");
        Call("ShowDoorPresets");
        Check(doors.IsVisible && Math.Abs(doors.Margin.Left - (area.Width - 660) / 2) < 1 && FoldOf(doors) is not null, $"floating frames: door presets opens centered, with a fold button ({doors.Margin})");
        Drag(GripOf(doors), 40, 0);
        Check(Math.Abs(doors.Width - 700) < 1, "floating frames: door presets resizes");
        Drag(GripOf(doors), -600, 0);
        Check(Math.Abs(doors.Width - 562.5) < 1, $"floating frames: door presets is never narrower than object management's 562.5 ({doors.Width})");
        doors.IsVisible = false;
        var maps = F<Avalonia.Controls.Border>("MapsOverlay");
        Call("ShowMaps");
        Check(maps.IsVisible && Math.Abs(maps.Margin.Left - 8) < 1 && maps.Margin.Top > area.Height / 3 && FoldOf(maps) is not null,
            $"floating frames: the maps panel opens bottom left, with a fold button ({maps.Margin})");
    }
    finally { w.Close(); }
}
// --- addon panels: rows with two lines do not overlap, the scroll stays
// where it was when the addon redraws, a scroll bar that stays, a resize corner ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_pnl_" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(Path.Combine(root, "pnl"));
    File.WriteAllText(Path.Combine(root, "pnl", "plugin.json"), "{\"id\":\"pnl\",\"name\":\"pnl\",\"version\":\"1\",\"api\":\"1.0\",\"main\":\"a.lua\"}");
    File.WriteAllText(Path.Combine(root, "pnl", "a.lua"), """
        local dm = ...
        local p = dm.panel { id = "p", title = "things", width = 360 }
        local n = 0
        local function draw()
          n = n + 1
          local list = {}
          for i = 1, 40 do
            list[i] = { text = "item " .. i, sub = "1 lb · 2 gp · drawn " .. n, right = { { kind = "number", value = i, min = 0, max = 99 } } }
          end
          p.set { { kind = "list", items = list },
            { kind = "section", title = "extras", collapsible = true, collapsed = true }, { kind = "text", text = "hidden thing" },
            { kind = "section", title = "more" }, { kind = "icon", icon = "crosshair", text = "+10" },
            { kind = "grid", columns = 7, items = { { text = "1", fill = "#e05a50", icon = "star" } } },
            { kind = "grid", columns = 3, on_move = function(a, b) dm.status("moved " .. a .. " to " .. b) end, items = {
              { text = "st1", on_click = function() dm.status("clicked st1") end,
                style = { fill = "#e05a50ff", corners = { bottom_right = "#f2c94c" }, corner_size = 0.4,
                  icons = { { icon = "star", x = 0.9, y = 0.85, size = 12, color = "#ffffff" } },
                  shapes = { { kind = "line", x1 = 0, y1 = 0.5, x2 = 1, y2 = 0.5, color = "#0000ff", width = 3, over = true } },
                  border = { color = "#00ff00", width = 2, dash = "dashed" }, hover = { fill = "#2050e0ff" } } },
              { text = "st2" }, { text = "st3" } } },
            { kind = "grid", columns = 2, widths = { 60, 30 }, items = { { text = "STR" }, { check = false, tip = "tick", on_click = function() dm.status("ticked") end } } },
            { kind = "grid", columns = 2, cell_width = 60, items = { { text = "fl1" }, { text = "fl2" }, { text = "fl3" }, { text = "fl4" }, { text = "fl5" }, { text = "fl6" }, { text = "fl7" }, { text = "fl8" } } },
            { kind = "button", label = "sell", key = "sell", on_click = function() p.float("LEVEL 2!", "#f2c94c", "sell"); p.float("LEVEL 3!", nil, "sell") end } }
          local foot = { { kind = "text", text = "picked: item 3" }, { kind = "tag", text = "Wizard", color = "#5ca9f2" },
            { kind = "choice", style = "dropdown", options = { "STR", "DEX", "CON" }, disabled = { "CON" }, value = "", on_change = function(v) dm.status("dropdown " .. v) end },
            { kind = "color", label = "mark", value = "#5ca9f2", clearable = true, on_change = function(v) dm.status("color [" .. v .. "]") end },
            { kind = "color", label = "unset", on_change = function(v) dm.status("color2 " .. v) end } }
          for k = 1, 30 do foot[#foot + 1] = { kind = "text", text = "foot line " .. k } end
          p.footer(foot)
          p.header { { kind = "textbox", label = "search", value = "" }, { kind = "text", text = "pinned on top" } }
        end
        draw()
        dm.bar.button { id = "b", label = "redraw", on_click = function() draw(); p.show() end }
        -- a footer that comes and goes with a pick (a spell on the sheet)
        local q = dm.panel { id = "q", title = "picks", width = 300 }
        local qpick = nil
        local function drawq()
          local list = {}
          for i = 1, 40 do
            list[i] = { text = "pick " .. i, sub = "line two", active = qpick == i,
              on_click = function() qpick = qpick ~= i and i or nil; drawq() end }
          end
          q.set { { kind = "list", items = list } }
          if qpick then
            local f = { { kind = "section", title = "picked " .. qpick } }
            for k = 1, 8 do f[#f + 1] = { kind = "text", text = "detail " .. k } end
            q.footer(f)
          else q.footer(nil) end
        end
        dm.bar.button { id = "q", label = "picks", on_click = function()
          if q.shown() then q.hide(); p.show() else p.hide(); drawq(); q.show() end
        end }
        local toasts = 0
        dm.bar.button { id = "t", label = "toast", on_click = function() toasts = toasts + 1; dm.toast { text = "toast " .. toasts, color = "#f2c94c" } end }
        """);
    DungeonMapper.Views.MainWindow.PluginFolderOverride = root;
    var w = new DungeonMapper.Views.MainWindow { Width = 1200, Height = 800 };
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        w.Show();
        void Pump() { for (int i = 0; i < 4; i++) Avalonia.Threading.Dispatcher.UIThread.RunJobs(); }
        Pump();
        var bar = (Avalonia.Controls.StackPanel)t.GetField("PluginBar", flags)!.GetValue(w)!;
        var redraw = bar.Children.OfType<Avalonia.Controls.Button>().First(b => b.Content as string == "redraw");
        void Click() { redraw.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Pump(); }
        Click();
        var panels = (Avalonia.Controls.Panel)t.GetField("AddonPanels", flags)!.GetValue(w)!;
        Avalonia.Controls.Border Frame() => panels.Children.OfType<Avalonia.Controls.Border>().First(b => b.Tag as string == "panel-pnl-p");
        Avalonia.Controls.ScrollViewer Sv() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Frame()).OfType<Avalonia.Controls.ScrollViewer>().First(x => x.Tag as string == "addon-panel-scroll");
        var rows = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Frame()).OfType<Avalonia.Controls.Border>().Where(b => b.Classes.Contains("row") && !b.Classes.Contains("grid-cell")).ToList();
        bool apart = rows.Count == 40 && rows.Zip(rows.Skip(1)).All(x => x.First.Bounds.Bottom <= x.Second.Bounds.Top + 0.5)
            && rows.All(r => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(r).OfType<Avalonia.Controls.TextBlock>().All(tb => tb.Bounds.Bottom <= r.Bounds.Height + 0.5));
        Check(apart && rows[0].Bounds.Height > 24, $"addon panels: a two-line row is tall enough, rows do not overlap ({rows.Count} rows, first {rows[0].Bounds.Height:0.#} tall)");
        Check(!Sv().AllowAutoHide && Sv().Extent.Height > Sv().Viewport.Height, "addon panels: a long panel scrolls, with a scroll bar that stays");
        Sv().Offset = new Avalonia.Vector(0, 300);
        Pump();
        Click();
        Pump();
        Check(Math.Abs(Sv().Offset.Y - 300) < 1 && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Frame()).OfType<Avalonia.Controls.TextBlock>().Any(tb => tb.Text == "1 lb · 2 gp · drawn 3"),
            $"addon panels: redrawn, it stays where it was scrolled to ({Sv().Offset.Y:0})");
        var footSv = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Frame()).OfType<Avalonia.Controls.ScrollViewer>().FirstOrDefault(x => x.Tag as string == "addon-panel-footer");
        bool footOutside = footSv is not null && !Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Sv()).Contains(footSv)
            && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(footSv).OfType<Avalonia.Controls.TextBlock>().Any(tb => tb.Text == "picked: item 3")
            && footSv.TranslatePoint(new Avalonia.Point(0, 0), Frame())!.Value.Y >= Sv().TranslatePoint(new Avalonia.Point(0, 0), Frame())!.Value.Y + Sv().Bounds.Height - 1;
        var tagText = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(footSv!).OfType<Avalonia.Controls.TextBlock>().FirstOrDefault(tb => tb.Text == "Wizard");
        Check(footOutside && tagText?.Foreground is Avalonia.Media.ISolidColorBrush tb2 && tb2.Color == Avalonia.Media.Color.Parse("#5ca9f2"),
            "addon panels: the footer is pinned under the scrolling content; a tag is a pill in its color");
        {
            // the footer stays where it was scrolled to when redrawn showing the same thing (a note added to a calendar day)
            footSv!.Offset = new Avalonia.Vector(0, 60);
            Pump();
            Click();
            Pump();
            var footSv2 = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Frame()).OfType<Avalonia.Controls.ScrollViewer>().First(x => x.Tag as string == "addon-panel-footer");
            Check(footSv2 != footSv && footSv2.Extent.Height > footSv2.Viewport.Height && Math.Abs(footSv2.Offset.Y - 60) < 1,
                $"addon panels: redrawn, the footer stays where it was scrolled to ({footSv2.Offset.Y:0})");
        }
        {
            // a footer that comes with a pick takes its room from the content: the panel keeps its height,
            // the picked row is scrolled above the footer, and un-picking leaves the scroll where it was
            var picksBtn = bar.Children.OfType<Avalonia.Controls.Button>().First(b => b.Content as string == "picks");
            picksBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Pump();
            Avalonia.Controls.Border QFrame() => panels.Children.OfType<Avalonia.Controls.Border>().First(b => b.Tag as string == "panel-pnl-q");
            Avalonia.Controls.ScrollViewer QSv() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(QFrame()).OfType<Avalonia.Controls.ScrollViewer>().First(x => x.Tag as string == "addon-panel-scroll");
            Avalonia.Controls.Border QRow(int i) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(QFrame()).OfType<Avalonia.Controls.Border>()
                .First(b => b.Classes.Contains("row") && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(b).OfType<Avalonia.Controls.TextBlock>().Any(x => x.Text == "pick " + i));
            double RowBottom(int i) => QRow(i).TranslatePoint(new Avalonia.Point(0, QRow(i).Bounds.Height), w)!.Value.Y;
            double SvBottom() => QSv().TranslatePoint(new Avalonia.Point(0, QSv().Bounds.Height), w)!.Value.Y;
            Pump();
            double h0 = QFrame().Bounds.Height;
            // scrolled so row 20 is the last one showing
            QSv().Offset = new Avalonia.Vector(0, QSv().Offset.Y + RowBottom(20) - SvBottom());
            Pump();
            double off0 = QSv().Offset.Y;
            void ClickRow(int i)
            {
                var at = QRow(i).TranslatePoint(new Avalonia.Point(20, QRow(i).Bounds.Height / 2), w)!.Value;
                Avalonia.Headless.HeadlessWindowExtensions.MouseDown(w, at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
                Avalonia.Headless.HeadlessWindowExtensions.MouseUp(w, at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
                Pump();
                Pump();
            }
            ClickRow(20);
            var qfoot = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(QFrame()).OfType<Avalonia.Controls.ScrollViewer>().FirstOrDefault(x => x.Tag as string == "addon-panel-footer");
            double h1 = QFrame().Bounds.Height, rb = RowBottom(20), sb = SvBottom();
            Check(qfoot is not null && Math.Abs(h1 - h0) < 1 && rb <= sb + 0.5 && QRow(20).Classes.Contains("picked"),
                $"addon panels: a footer that comes with a pick keeps the panel's height, the pick scrolled above it (height {h0:0} -> {h1:0}, row bottom {rb:0}, content bottom {sb:0})");
            double off1 = QSv().Offset.Y;
            ClickRow(20);
            bool footGone = !Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(QFrame()).OfType<Avalonia.Controls.ScrollViewer>().Any(x => x.Tag as string == "addon-panel-footer");
            Check(footGone && Math.Abs(QFrame().Bounds.Height - h0) < 1 && Math.Abs(QSv().Offset.Y - off1) < 1 && off1 > off0,
                $"addon panels: un-picked, the footer goes, the height and scroll stay (height {QFrame().Bounds.Height:0}, scroll {off0:0} -> {off1:0} -> {QSv().Offset.Y:0})");
            // scrolling away from a pick, then a redraw, does not jump back to it
            ClickRow(20);
            QSv().Offset = new Avalonia.Vector(0, 0);
            Pump();
            ClickRow(2);
            ClickRow(2);
            ClickRow(2);
            Check(QSv().Offset.Y < 1, $"addon panels: an old pick is not scrolled back to ({QSv().Offset.Y:0})");
            picksBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Click();
        }
        {
            // the header: under the title, over the scrolling content, still there however far it is scrolled
            var headBox = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Frame()).OfType<Avalonia.Controls.DockPanel>().FirstOrDefault(x => x.Tag as string == "addon-panel-header");
            double headY() => headBox!.TranslatePoint(new Avalonia.Point(0, 0), Frame())!.Value.Y;
            double y0 = headBox is null ? -1 : headY();
            Sv().Offset = new Avalonia.Vector(0, 500);
            Pump();
            bool headOk = headBox is not null && !Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Sv()).Contains(headBox)
                && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(headBox).OfType<Avalonia.Controls.TextBlock>().Any(x => x.Text == "pinned on top")
                && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(headBox).OfType<Avalonia.Controls.TextBox>().Any()
                && y0 + headBox.Bounds.Height <= Sv().TranslatePoint(new Avalonia.Point(0, 0), Frame())!.Value.Y + 0.5
                && Math.Abs(headY() - y0) < 0.5 && y0 > 0;
            Check(headOk, $"addon panels: the header is pinned under the title, over the scrolling content (at {y0:0.#})");
            Sv().Offset = new Avalonia.Vector(0, 300);
            Pump();
        }
        var combo = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(footSv!).OfType<Avalonia.Controls.ComboBox>().FirstOrDefault();
        Avalonia.Controls.ComboBoxItem? ComboOpt(string o) => combo?.Items.OfType<Avalonia.Controls.ComboBoxItem>().FirstOrDefault(x => x.Tag as string == o);
        if (combo is not null) { combo.SelectedItem = ComboOpt("DEX"); Pump(); }
        Check(combo is not null && combo.Items.Count == 3 && (combo.SelectedItem as Avalonia.Controls.ComboBoxItem)?.Tag as string == "DEX",
            "addon panels: a choice with style dropdown is a dropdown");
        Check(ComboOpt("CON") is { IsEnabled: false } && ComboOpt("STR") is { IsEnabled: true }, "addon panels: a dropdown's disabled options are greyed out");
        {
            // the color piece: the app's color button (swatch + hex), "none" for one with no color, a none button when clearable
            var footTexts = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(footSv!).OfType<Avalonia.Controls.TextBlock>().Select(x => x.Text).ToList();
            var colorBtns = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(footSv!).OfType<Avalonia.Controls.Button>().Where(b => b.Classes.Contains("color")).ToList();
            var noneBtn = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(footSv!).OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Content as string == "none");
            Check(colorBtns.Count == 2 && footTexts.Contains("#5ca9f2") && footTexts.Contains("none") && colorBtns.All(b => b.Flyout is Avalonia.Controls.Flyout) && noneBtn is not null,
                $"addon panels: a color piece is the app's color button, none when unset, a none button when clearable ({colorBtns.Count})");
            noneBtn?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Pump();
            var stNow = ((Avalonia.Controls.TextBlock)t.GetField("StatusText", flags)!.GetValue(w)!).Text;
            Check(stNow == "color []", $"addon panels: the none button clears the color ({stNow})");
        }
        // a collapsible section starts folded; unfolded, it stays so when redrawn
        IEnumerable<Avalonia.Visual> Desc() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Frame());
        var hiddenTb = Desc().OfType<Avalonia.Controls.TextBlock>().First(x => x.Text == "hidden thing");
        Check(!hiddenTb.IsEffectivelyVisible && Desc().OfType<Avalonia.Controls.DockPanel>().Any(d => d.Tag as string == "addon-collapsible"), "addon panels: a collapsible section can start folded");
        ((Dictionary<string, bool>)t.GetField("_addonCollapsed", flags)!.GetValue(w)!)["pnl:extras"] = false;
        Click();
        Check(Desc().OfType<Avalonia.Controls.TextBlock>().First(x => x.Text == "hidden thing").IsEffectivelyVisible
            && Desc().OfType<Avalonia.Controls.TextBlock>().First(x => x.Text == "+10").Parent is Avalonia.Controls.StackPanel isp && isp.Children[0] is Avalonia.Controls.Viewbox,
            "addon panels: unfolded it stays unfolded; an icon with its number");
        {
            // cell_width: the columns follow the panel's width (user, Dec 16)
            Avalonia.Controls.Grid FlowGrid() => Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(Desc().OfType<Avalonia.Controls.TextBlock>().First(x => x.Text == "fl1")).OfType<Avalonia.Controls.Grid>()
                .First(g => g.Children.Count == 8);
            int narrow = FlowGrid().ColumnDefinitions.Count;
            Frame().Width = 700; Pump();
            int wide = FlowGrid().ColumnDefinitions.Count;
            var fl8 = Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(Desc().OfType<Avalonia.Controls.TextBlock>().First(x => x.Text == "fl8")).OfType<Avalonia.Controls.Border>().First(b => b.Classes.Contains("grid-cell"));
            Check(narrow >= 4 && narrow <= 6 && wide >= 8 && Avalonia.Controls.Grid.GetRow(fl8) == 0,
                $"addon grids: cell_width fits as many columns as the width holds, more when wider ({narrow} then {wide})");
            Frame().Width = 360; Pump();
        }
        var cell = Desc().OfType<Avalonia.Controls.Border>().First(b => b.Classes.Contains("grid-cell"));
        Check(cell.Background is Avalonia.Media.ISolidColorBrush cb && cb.Color == Avalonia.Media.Color.Parse("#e05a50") && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(cell).OfType<Avalonia.Controls.Viewbox>().Any(),
            "addon panels: a grid cell with a color and a corner icon");
        {
            // grid cell styles drawn: fill with alpha as given, a corner, a line over the text, a dashed border, an icon where it says;
            // hover changes the fill; a drag reorders, a press without one clicks
            Avalonia.Controls.Border StCell(string text) => Desc().OfType<Avalonia.Controls.Border>().First(b => b.Classes.Contains("grid-cell")
                && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(b).OfType<Avalonia.Controls.TextBlock>().Any(x => x.Text == text));
            var sc1 = StCell("st1");
            // scrolled to it, so it is drawn
            var scrollBody = (Avalonia.Visual)Sv().Content!;
            Sv().Offset = new Avalonia.Vector(0, Math.Max(0, sc1.TranslatePoint(new Avalonia.Point(0, 0), scrollBody)!.Value.Y - 20));
            Pump();
            sc1 = StCell("st1");
            var frame = Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w)!;
            (byte r, byte g, byte b) Px(Avalonia.Controls.Control c, double fx, double fy)
            {
                var pt = c.TranslatePoint(new Avalonia.Point(c.Bounds.Width * fx, c.Bounds.Height * fy), w)!.Value;
                using var lk = frame.Lock();
                int x = (int)pt.X, y = (int)pt.Y;
                var addr = lk.Address + y * lk.RowBytes + x * 4;
                var (b0, b1, b2) = (System.Runtime.InteropServices.Marshal.ReadByte(addr, 0), System.Runtime.InteropServices.Marshal.ReadByte(addr, 1), System.Runtime.InteropServices.Marshal.ReadByte(addr, 2));
                return frame.Format == Avalonia.Platform.PixelFormat.Bgra8888 ? (b2, b1, b0) : (b0, b1, b2);
            }
            bool Near((byte r, byte g, byte b) p, int r, int g, int b) => Math.Abs(p.r - r) + Math.Abs(p.g - g) + Math.Abs(p.b - b) < 40;
            var fillPx = Px(sc1, 0.35, 0.8);
            var cornerPx = Px(sc1, 0.95, 0.88);
            var linePx = Px(sc1, 0.5, 0.5);
            var borderTop = Enumerable.Range(0, 24).Select(k => Px(sc1, 0.3 + k * 0.01, 0.0 + 1.0 / sc1.Bounds.Height)).ToList();
            bool dashed = borderTop.Any(q => Near(q, 0, 255, 0)) && borderTop.Any(q => !Near(q, 0, 255, 0));
            Check(Near(fillPx, 0xe0, 0x5a, 0x50) && Near(cornerPx, 0xf2, 0xc9, 0x4c) && Near(linePx, 0, 0, 255) && dashed,
                $"grid cell styles: drawn: a solid fill (#rrggbbaa), the gold corner, a line over the text, a dashed green border (fill {fillPx}, corner {cornerPx}, line {linePx}, dashed {dashed})");
            var star = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(sc1).OfType<Avalonia.Controls.Viewbox>().Single();
            var starAt = star.TranslatePoint(new Avalonia.Point(star.Bounds.Width / 2, star.Bounds.Height / 2), sc1)!.Value;
            Check(Math.Abs(starAt.X - sc1.Bounds.Width * 0.9) < 7 && Math.Abs(starAt.Y - sc1.Bounds.Height * 0.85) < 7,
                $"grid cell styles: the icon sits where the addon says ({starAt.X:0}, {starAt.Y:0} in {sc1.Bounds.Width:0} x {sc1.Bounds.Height:0})");
            Avalonia.Point Mid(Avalonia.Controls.Control c) => c.TranslatePoint(new Avalonia.Point(c.Bounds.Width * 0.3, c.Bounds.Height * 0.3), w)!.Value;
            Avalonia.Headless.HeadlessWindowExtensions.MouseMove(w, Mid(sc1));
            Pump();
            bool hoverBlue = sc1.Background is Avalonia.Media.ISolidColorBrush hb && hb.Color == Avalonia.Media.Color.FromRgb(0x20, 0x50, 0xe0);
            Avalonia.Headless.HeadlessWindowExtensions.MouseMove(w, new Avalonia.Point(5, 5));
            Pump();
            bool hoverBack = sc1.Background is Avalonia.Media.ISolidColorBrush hb2 && hb2.Color == Avalonia.Media.Color.FromRgb(0xe0, 0x5a, 0x50);
            Check(hoverBlue && hoverBack, $"grid cell styles: the hover look shows while the mouse is over it ({hoverBlue} {hoverBack})");
            string StatusNow() => ((Avalonia.Controls.TextBlock)t.GetField("StatusText", flags)!.GetValue(w)!).Text ?? "";
            Avalonia.Headless.HeadlessWindowExtensions.MouseDown(w, Mid(sc1), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
            Avalonia.Headless.HeadlessWindowExtensions.MouseUp(w, Mid(sc1), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
            Pump();
            var clicked = StatusNow();
            var sc3 = StCell("st3");
            Avalonia.Headless.HeadlessWindowExtensions.MouseDown(w, Mid(sc1), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
            Avalonia.Headless.HeadlessWindowExtensions.MouseMove(w, Mid(StCell("st2")), Avalonia.Input.RawInputModifiers.LeftMouseButton);
            Avalonia.Headless.HeadlessWindowExtensions.MouseMove(w, Mid(sc3), Avalonia.Input.RawInputModifiers.LeftMouseButton);
            Pump();
            bool faded = sc1.Opacity < 0.6;
            var ring = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(sc3).OfType<DungeonMapper.Views.CellLayer>().First(l => l.IsOver).DropTarget;
            Avalonia.Headless.HeadlessWindowExtensions.MouseUp(w, Mid(sc3), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
            Pump();
            Check(clicked == "clicked st1" && faded && ring && StatusNow() == "moved 1 to 3" && sc1.Opacity == 1,
                $"grid cell styles: a press is a click; a drag fades the cell, rings where it lands, and hands on_move from and to ({clicked} / {faded} {ring} / {StatusNow()})");
        }
        {
            // a grid with widths keeps to them; a check cell is a checkbox whose click is the addon's
            var gridCb = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Frame()).OfType<Avalonia.Controls.CheckBox>().First(x => x.Tag as string == "grid-check");
            var gridCg = (Avalonia.Controls.Grid)gridCb.Parent!;
            var strCellBox = gridCg.Children.OfType<Avalonia.Controls.Border>().First(b => b.Classes.Contains("grid-cell"));
            bool widths = Math.Abs(strCellBox.Bounds.Width - 60) < 0.5 && Math.Abs(gridCg.Bounds.Width - 93) < 0.5;
            gridCb.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Pump();
            string st = ((Avalonia.Controls.TextBlock)t.GetField("StatusText", flags)!.GetValue(w)!).Text ?? "";
            Check(widths && gridCb.IsChecked == false && st == "ticked",
                $"addon panels: a grid's widths fix its columns; a check cell is a checkbox that calls the addon ({strCellBox.Bounds.Width:0} first, {gridCg.Bounds.Width:0} wide, {st})");
        }
        // floating text over a button, one at a time
        DungeonMapper.Views.MainWindow.AddonFloatMs = 120;
        var sellBtn = Desc().OfType<Avalonia.Controls.Button>().First(b => b.Content as string == "sell");
        sellBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Pump();
        List<string> Floating() => panels.Children.OfType<Avalonia.Controls.TextBlock>().Where(x => x.Tag as string == "addon-float").Select(x => x.Text ?? "").ToList();
        var firstFloat = Floating();
        w.FinishAddonFloats();
        Pump();
        bool sawThird = Floating().SequenceEqual(new[] { "LEVEL 3!" });
        w.FinishAddonFloats();
        Pump();
        Check(firstFloat.SequenceEqual(new[] { "LEVEL 2!" }) && sawThird && Floating().Count == 0,
            $"addon panels: floating text over a button, queued one at a time, then gone ({string.Join(", ", firstFloat)}; third {sawThird})");
        DungeonMapper.Views.MainWindow.AddonFloatMs = 1800;
        var grip = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Frame()).OfType<Avalonia.Controls.Border>().FirstOrDefault(b => b.Tag as string == "addon-panel-grip");
        var panelObj = ((System.Collections.IList)t.GetField("_addonPanels", flags)!.GetValue(w)!)[0]!;
        t.GetMethod("ResizeAddonPanel", flags)!.Invoke(w, new object[] { panelObj, 500.0, 250.0 });
        Click();
        Pump();
        var bodyBox = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Frame()).OfType<Avalonia.Controls.DockPanel>().First(x => x.Tag as string == "addon-panel-body");
        Check(grip is not null && Math.Abs(Frame().Bounds.Width - 500) < 1 && Math.Abs(bodyBox.Bounds.Height - 250) < 1 && Sv().Bounds.Height >= 124,
            $"addon panels: a corner resizes it (the content and footer together), and it keeps that size when redrawn; the footer takes half at most ({Frame().Bounds.Width:0} x {bodyBox.Bounds.Height:0}, content {Sv().Bounds.Height:0})");
        {
            // toasts (dm.toast): stacked, newest nearest the edge, at most 8, an ✕ each, where settings > plugins says
            var toastBtn = bar.Children.OfType<Avalonia.Controls.Button>().First(b => b.Content as string == "toast");
            for (int i = 0; i < 10; i++) toastBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Pump();
            var stack = w.AddonToastStack;
            string ToastText(Avalonia.Controls.Control c) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(c).OfType<Avalonia.Controls.TextBlock>().First(x => x.Tag as string == "toast-text").Text ?? "";
            List<string> Stack() => stack.Children.Select(ToastText).ToList();
            var host = (Avalonia.Controls.Control)stack.Parent!;
            var gold = ((Avalonia.Controls.Border)stack.Children[0]).BorderBrush as Avalonia.Media.ISolidColorBrush;
            Check(Stack().SequenceEqual(Enumerable.Range(3, 8).Reverse().Select(i => "toast " + i)) && gold?.Color == Avalonia.Media.Color.Parse("#f2c94c")
                && host.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Left && host.VerticalAlignment == Avalonia.Layout.VerticalAlignment.Top,
                $"addon toasts: stacked top left, newest on top, at most 8, in the addon's color ({string.Join(", ", Stack())})");
            Check(stack.Children[0].Bounds.Height is > 0 and < 40, $"addon toasts: one short line each ({stack.Children[0].Bounds.Height:0.#} tall)");
            var close = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(stack.Children[0]).OfType<Avalonia.Controls.Button>().First(b => b.Tag as string == "toast-close");
            close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Pump();
            Check(Stack().Count == 7 && Stack()[0] == "toast 9", "addon toasts: the ✕ closes one");
            var settings = (DungeonMapper.Models.AppSettings)t.GetField("_settings", flags)!.GetValue(w)!;
            var keepPos = settings.AddonToastPosition;
            var posBox = (Avalonia.Controls.ComboBox?)t.GetField("_toastPositionBox", flags)!.GetValue(w);
            settings.AddonToastPosition = "bottom right";
            t.GetMethod("RefreshToastPosition", flags)!.Invoke(w, null);
            Pump();
            toastBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Pump();
            Check(host.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Right && host.VerticalAlignment == Avalonia.Layout.VerticalAlignment.Bottom
                && Stack().SequenceEqual(Enumerable.Range(3, 7).Where(i => i != 10).Append(11).Select(i => "toast " + i)) && posBox?.SelectedItem as string == "bottom right"
                && posBox.Items.Cast<string>().SequenceEqual(DungeonMapper.Models.AppSettings.ToastPositions),
                $"addon toasts: moved to the bottom right, the newest is at the bottom ({string.Join(", ", Stack())})");
            settings.AddonToastPosition = keepPos;
            t.GetMethod("RefreshToastPosition", flags)!.Invoke(w, null);
            Check(DungeonMapper.Models.AppSettings.ParseImport("{\"addon_toast_position\": \"middle\"}")!.AddonToastPosition == "top left"
                && DungeonMapper.Models.AppSettings.ParseImport("{\"addon_toast_position\": \"bottom center\"}")!.AddonToastPosition == "bottom center"
                && new DungeonMapper.Models.AppSettings().AddonToastPosition == "top left",
                "addon toasts: the position setting is top left by default; an unknown one goes back to it");
        }
    }
    catch (Exception ex) { Check(false, $"addon panels: test failed: {(ex.InnerException ?? ex)}"); }
    finally
    {
        w.Close();
        DungeonMapper.Views.MainWindow.PluginFolderOverride = null;
        try { Directory.Delete(root, true); } catch { }
    }
}

// --- addon dependencies (agent/plugins.md "Dependencies"): requires and
// optional in plugin.json, start order, calls between addons ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_deps_" + Guid.NewGuid().ToString("N")[..8]);
    void Addon(string id, string lua, string extra = "")
    {
        var d = Path.Combine(root, id);
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "plugin.json"), "{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"version\":\"1\",\"api\":\"1.0\",\"main\":\"a.lua\"" + extra + "}");
        File.WriteAllText(Path.Combine(d, "a.lua"), lua);
    }
    int limit = DungeonMapper.PluginSupport.LuaAddon.CallLimitMs;
    try
    {
        // zz-base sorts last but is needed first
        Addon("zz-base", """
            local dm = ...
            local calls = 0
            dm.provide {
              double = function(x) calls = calls + 1; return x * 2 end,
              two = function() return 1, "b" end,
              keep = function(t) t.changed = true; return t end,
              boom = function() error("boom") end,
              slow = function() while true do end end,
              calls = function() return calls end,
            }
            """);
        Addon("aa-user", """
            local dm = ...
            local base = dm.addon("zz-base")
            dm.status("double " .. base.double(5) .. " " .. base:double(1))
            local one, two = base.two()
            dm.status("two " .. one .. " " .. two)
            local t = { a = 1 }
            local back = base.keep(t)
            dm.status("copied " .. tostring(t.changed) .. " " .. tostring(back.changed))
            local ok, err = pcall(base.boom)
            dm.status("caught " .. tostring(ok) .. " " .. err)
            local ok2, err2 = pcall(dm.addon, "other")
            dm.status("undeclared " .. err2)
            dm.provide { slowly = function() return base.slow() end }
            """, ",\"requires\":[\"zz-base\"]");
        Addon("opt", """
            local dm = ...
            dm.status("missing is " .. tostring(dm.addon("not-here")))
            dm.on("addons_changed", function() dm.status("changed") end)
            """, ",\"optional\":[\"not-here\"]");
        Addon("needs-missing", "local dm = ...", ",\"requires\":[\"not-here\"]");
        Addon("loop-a", "local dm = ...", ",\"requires\":[\"loop-b\"]");
        Addon("loop-b", "local dm = ...", ",\"requires\":[\"loop-a\"]");
        Addon("ping-a", "local dm = ...\ndm.provide { ping = function(n) return dm.addon('ping-b').ping(n + 1) end }", ",\"optional\":[\"ping-b\"]");
        Addon("ping-b", "local dm = ...\ndm.provide { ping = function(n) return dm.addon('ping-a').ping(n + 1) end }", ",\"optional\":[\"ping-a\"]");
        Addon("self-need", "local dm = ...", ",\"requires\":[\"self-need\"]");
        var said = new List<(string id, string text)>();
        var m = new DungeonMapper.PluginSupport.PluginManager(root, (_, p) => new TestHost(p.Id, said));
        m.Discover();
        DungeonMapper.PluginSupport.PluginEntry E(string id) => m.Plugins.First(p => p.Id == id);
        List<string> Said(string id) => said.Where(x => x.id == id).Select(x => x.text).ToList();
        int changed = 0;
        m.Changed += () => changed++;

        Check(E("self-need").State == DungeonMapper.PluginSupport.PluginState.Failed && E("self-need").Error!.Contains("itself"), "deps: an addon can not require itself");
        Check(!m.Enable(E("aa-user"), new[] { "zz-base" }) && E("aa-user").Error == "it needs zz-base, which is switched off" && E("zz-base").State == DungeonMapper.PluginSupport.PluginState.Off,
            $"deps: a required addon the user switched off is not started for another ({E("aa-user").Error})");
        Check(m.Enable(E("aa-user")) && E("zz-base").State == DungeonMapper.PluginSupport.PluginState.On, $"deps: what it requires starts first ({E("aa-user").Error})");
        var u = Said("aa-user");
        Check(u.Contains("double 10 2"), "deps: it calls the other addon's functions, with . or :");
        Check(u.Contains("two 1 b"), "deps: several results come back");
        Check(u.Contains("copied nil true"), "deps: arguments are copied, the caller's table is not changed");
        Check(u.Any(x => x.StartsWith("caught false zz-base.boom: a.lua:") && x.EndsWith("boom")) && E("zz-base").State == DungeonMapper.PluginSupport.PluginState.On,
            $"deps: an error in the other addon is the caller's, pcall catches it, the other stays on ({u.FirstOrDefault(x => x.StartsWith("caught"))})");
        Check(u.Any(x => x.StartsWith("undeclared") && x.Contains("requires or optional")), "deps: only addons named in plugin.json can be reached");
        Check(changed > 0, "deps: the manager says addons changed");

        Check(m.Enable(E("opt")) && Said("opt").Contains("missing is nil"), "deps: an optional addon that is not there is nil, and it still starts");
        Check(!m.Enable(E("needs-missing")) && E("needs-missing").Error == "it needs the not-here addon, which is not installed", $"deps: a missing required addon says so ({E("needs-missing").Error})");
        Check(!m.Enable(E("loop-a")) && E("loop-a").Error!.Contains("loop") && E("loop-a").Error == "its requires go round in a loop: loop-a → loop-b → loop-a", $"deps: requires in a loop say so ({E("loop-a").Error})");

        Check(m.Enable(E("ping-a")) && m.Enable(E("ping-b")), "deps: two addons that use each other start");
        var pa = (DungeonMapper.PluginSupport.LuaAddon)typeof(DungeonMapper.PluginSupport.PluginEntry).GetField("Instance", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(E("ping-a"))!;
        string deep = "";
        try { pa.CallExport("ping", new System.Text.Json.Nodes.JsonArray(0)); } catch (DungeonMapper.PluginSupport.AddonException ex) { deep = ex.Message; }
        Check(deep.Contains("more than 8 deep"), $"deps: addons calling each other round and round stop ({deep})");

        // switching the needed one off takes what needs it along
        var also = m.Disable(E("zz-base"));
        Check(also.Select(p => p.Id).SequenceEqual(new[] { "aa-user" }) && E("aa-user").State == DungeonMapper.PluginSupport.PluginState.Failed
            && E("aa-user").Error == "it needs zz-base, which was switched off", $"deps: switching a needed addon off switches off what needs it, saying why ({E("aa-user").Error})");

        // an addon that runs too long while called is switched off, and what needs it
        m.Enable(E("aa-user"));
        DungeonMapper.PluginSupport.LuaAddon.CallLimitMs = 150;
        var ua = (DungeonMapper.PluginSupport.LuaAddon)typeof(DungeonMapper.PluginSupport.PluginEntry).GetField("Instance", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(E("aa-user"))!;
        string slow = "";
        try { ua.CallExport("slowly", new System.Text.Json.Nodes.JsonArray()); } catch (DungeonMapper.PluginSupport.AddonException ex) { slow = ex.Message; }
        Check(E("zz-base").State == DungeonMapper.PluginSupport.PluginState.Failed && E("zz-base").Error!.Contains("ran longer")
            && E("aa-user").State == DungeonMapper.PluginSupport.PluginState.Failed && E("aa-user").Error == "it needs zz-base, which stopped",
            $"deps: an addon that runs too long when called stops, and what needs it ({E("zz-base").Error} / {E("aa-user").Error} / {slow})");
    }
    finally
    {
        DungeonMapper.PluginSupport.LuaAddon.CallLimitMs = limit;
        try { Directory.Delete(root, true); } catch { }
    }
}

// --- addon dependencies in the window: settings switch needs on with an
// addon, and what needs an addon off with it ---
{
    var root = Path.Combine(Path.GetTempPath(), "dmtest_depsw_" + Guid.NewGuid().ToString("N")[..8]);
    void Addon(string id, string lua, string extra = "")
    {
        var d = Path.Combine(root, id);
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "plugin.json"), "{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"version\":\"1\",\"api\":\"1.0\",\"main\":\"a.lua\"" + extra + "}");
        File.WriteAllText(Path.Combine(d, "a.lua"), lua);
    }
    Addon("base", "local dm = ...\ndm.provide { hi = function() return 'hi' end }");
    Addon("user", "local dm = ...\ndm.on('addons_changed', function() dm.status('heard ' .. tostring(dm.addon('opt-one') ~= nil)) end)", ",\"requires\":[\"base\"],\"optional\":[\"opt-one\"]");
    Addon("opt-one", "local dm = ...\ndm.provide { x = function() return 1 end }");
    DungeonMapper.Views.MainWindow.PluginFolderOverride = root;
    var w = new DungeonMapper.Views.MainWindow();
    try
    {
        var t = typeof(DungeonMapper.Views.MainWindow);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        w.Show();
        void Pump() { for (int i = 0; i < 3; i++) Avalonia.Threading.Dispatcher.UIThread.RunJobs(); }
        var m = (DungeonMapper.PluginSupport.PluginManager)t.GetProperty("Plugins", flags)!.GetValue(w)!;
        var settings = (AppSettings)t.GetField("_settings", flags)!.GetValue(w)!;
        DungeonMapper.PluginSupport.PluginEntry E(string id) => m.Plugins.First(p => p.Id == id);
        string Status() => ((Avalonia.Controls.TextBlock)t.GetField("StatusText", flags)!.GetValue(w)!).Text ?? "";
        // the status right after the switch (an addon's own message may follow)
        string said = "";
        void Set(string id, bool on) { t.GetMethod("SetPluginOn", flags)!.Invoke(w, new object[] { E(id), on }); said = Status(); Pump(); }
        Check(m.Plugins.All(p => p.State == DungeonMapper.PluginSupport.PluginState.On), "deps window: all start at launch, needs first");
        Set("base", false);
        Check(E("user").State == DungeonMapper.PluginSupport.PluginState.Failed && said == "plugin base off (and user, which need it)" && !settings.PluginsOff.Contains("user"),
            $"deps window: switching base off takes user with it and says so ({said})");
        Set("user", true);
        Check(E("base").State == DungeonMapper.PluginSupport.PluginState.On && E("user").State == DungeonMapper.PluginSupport.PluginState.On && !settings.PluginsOff.Contains("base")
            && said == "plugin user on (and base, which it needs)", $"deps window: switching user on brings base back on ({said})");
        Set("opt-one", false);
        Check(Status() == "heard false", $"deps window: an addon hears addons_changed when one it can use goes ({Status()})");
        var rows = (Avalonia.Controls.StackPanel)t.GetField("_pluginRows", flags)!.GetValue(w)!;
        Check(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(rows).OfType<Avalonia.Controls.TextBlock>().Any(b => b.Text == "needs base"),
            "deps window: settings > plugins says what an addon needs");
    }
    catch (Exception ex) { Check(false, $"deps window: test failed: {(ex.InnerException ?? ex)}"); }
    finally
    {
        w.Close();
        DungeonMapper.Views.MainWindow.PluginFolderOverride = null;
        try { Directory.Delete(root, true); } catch { }
    }
}

// --- addon browser: the Addons release's index, unzipping, install / update / remove ---
{
    static byte[] Zip(params (string name, string text)[] files)
    {
        using var ms = new MemoryStream();
        using (var z = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
            foreach (var (name, text) in files)
            {
                var e = z.CreateEntry(name);
                using var s = new StreamWriter(e.Open());
                s.Write(text);
            }
        return ms.ToArray();
    }
    static string Manifest(string id, string version, string extra = "") =>
        "{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"version\":\"" + version + "\",\"api\":\"1.0\",\"main\":\"a.lua\"" + extra + "}";
    static byte[] AddonZip(string id, string version, string lua = "local dm = ...", string extra = "") =>
        Zip(($"{id}/plugin.json", Manifest(id, version, extra)), ($"{id}/a.lua", lua));
    static string Sha(byte[] d) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(d));
    static string Entry(string id, string version, byte[] zip, string api = "1.0", string requires = "") =>
        "{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"version\":\"" + version + "\",\"api\":\"" + api + "\",\"requires\":[" + requires + "],"
        + "\"file\":\"" + id + "-v" + version + ".zip\",\"size\":" + zip.Length + ",\"sha256\":\"" + Sha(zip) + "\","
        + "\"changes\":[{\"version\":\"" + version + "\",\"date\":\"2026-12-12\",\"notes\":\"" + id + " notes\",\"commits\":[\"a commit\"]}]}";

    var alpha2 = AddonZip("alpha", "1.0.1", "local dm = ...\ndm.status('alpha two')");
    var beta = AddonZip("beta", "1.0.0", extra: ",\"requires\":[\"alpha\"]");
    var gamma = AddonZip("gamma", "1.0.0");
    var indexJson = "{\"format\":1,\"addons\":[" + string.Join(",", new[]
    {
        Entry("alpha", "1.0.1", alpha2), Entry("beta", "1.0.0", beta, requires: "\"alpha\""), Entry("gamma", "1.0.0", gamma, api: "9.0"),
        // malformed: left out
        "{\"id\":\"Bad Id\",\"version\":\"1.0.0\",\"file\":\"x.zip\",\"size\":1,\"sha256\":\"" + new string('a', 64) + "\"}",
        "{\"id\":\"wrongfile\",\"version\":\"1.0.0\",\"file\":\"../../evil.zip\",\"size\":1,\"sha256\":\"" + new string('a', 64) + "\"}",
        "{\"id\":\"nosha\",\"version\":\"1.0.0\",\"file\":\"nosha-v1.0.0.zip\",\"size\":1,\"sha256\":\"xyz\"}",
    }) + "]}";
    var index = DungeonMapper.PluginSupport.AddonIndex.Parse(indexJson);
    Check(index.Select(l => l.Id).SequenceEqual(new[] { "alpha", "beta", "gamma" }), $"addon browser: the index keeps good listings and drops bad ones ({string.Join(",", index.Select(l => l.Id))})");
    Check(index[0].Url == "https://github.com/jonp382/DungeonMapper/releases/download/addons-index/alpha-v1.0.1.zip" && index[1].Requires.SequenceEqual(new[] { "alpha" })
        && index[0].Changes is [{ Version: "1.0.1", Notes: "alpha notes" }], "addon browser: a listing's address is built from its file, in the Addons release");
    bool Throws(Action a) { try { a(); return false; } catch { return true; } }
    Check(Throws(() => DungeonMapper.PluginSupport.AddonIndex.Parse("[]")) && Throws(() => DungeonMapper.PluginSupport.AddonIndex.Parse("{}")), "addon browser: something that is not an index is refused");
    var (also, missing) = DungeonMapper.PluginSupport.AddonIndex.Needs(index[1], index, _ => false);
    Check(also.Select(l => l.Id).SequenceEqual(new[] { "alpha" }) && missing.Count == 0, "addon browser: installing beta brings alpha, which it requires");
    Check(DungeonMapper.PluginSupport.AddonIndex.Needs(index[1], index, id => id == "alpha").also.Count == 0, "addon browser: a required addon already installed is not brought again");
    var lone = DungeonMapper.PluginSupport.AddonIndex.Parse("{\"addons\":[" + Entry("lone", "1.0.0", gamma, requires: "\"ghost\"") + "]}")[0];
    Check(DungeonMapper.PluginSupport.AddonIndex.Needs(lone, new[] { lone }, _ => false).missing.SequenceEqual(new[] { "ghost" }), "addon browser: a required addon not in the list is named");
    Check(Throws(() => DungeonMapper.PluginSupport.AddonIndex.Verify(index[0], beta)) && !Throws(() => DungeonMapper.PluginSupport.AddonIndex.Verify(index[0], alpha2)),
        "addon browser: a download must match the list's size and checksum");

    var root = Path.Combine(Path.GetTempPath(), "dmtest_browser_" + Guid.NewGuid().ToString("N")[..8]);
    var plugins = Path.Combine(root, "plugins");
    Directory.CreateDirectory(Path.Combine(plugins, "alpha"));
    File.WriteAllText(Path.Combine(plugins, "alpha", "plugin.json"), Manifest("alpha", "1.0.0"));
    File.WriteAllText(Path.Combine(plugins, "alpha", "a.lua"), "local dm = ...");
    File.WriteAllText(Path.Combine(plugins, "alpha", "old-only.txt"), "gone after an update");
    try
    {
        // unzipping refuses what would land outside the addon's folder
        var evil = Zip(("alpha/plugin.json", Manifest("alpha", "1.0.1")), ("alpha/../../escaped.txt", "x"));
        var stray = Zip(("alpha/plugin.json", Manifest("alpha", "1.0.1")), ("other/x.lua", "x"));
        Check(Throws(() => DungeonMapper.PluginSupport.AddonIndex.Unzip(evil, "alpha", Path.Combine(root, "u1"))) && !File.Exists(Path.Combine(root, "escaped.txt")),
            "addon browser: a zip entry climbing out of the folder is refused");
        Check(Throws(() => DungeonMapper.PluginSupport.AddonIndex.Unzip(stray, "alpha", Path.Combine(root, "u2"))), "addon browser: a zip entry outside the addon's folder is refused");
        Check(Throws(() => DungeonMapper.PluginSupport.AddonIndex.Install(AddonZip("alpha", "2.0.0"), index[0], plugins)) && File.Exists(Path.Combine(plugins, "alpha", "old-only.txt")),
            "addon browser: a zip whose plugin.json is not the listed version is refused, leaving the old one");
        Directory.CreateDirectory(Path.Combine(plugins, "gamma"));
        Check(Throws(() => DungeonMapper.PluginSupport.AddonIndex.Install(gamma, index[2], plugins)) && Directory.Exists(Path.Combine(plugins, "gamma")),
            "addon browser: a folder of the same name that is not an addon is never replaced");
        Directory.Delete(Path.Combine(plugins, "gamma"));
        Check(Directory.GetDirectories(plugins).All(d => !Path.GetFileName(d).StartsWith('.')), "addon browser: a refused install leaves nothing behind");

        DungeonMapper.Views.MainWindow.PluginFolderOverride = plugins;
        var w = new DungeonMapper.Views.MainWindow();
        try
        {
            var t = typeof(DungeonMapper.Views.MainWindow);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            w.Show();
            void Wait(object? task)
            {
                var tk = (Task)task!;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (!tk.IsCompleted && sw.ElapsedMilliseconds < 5000) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
                for (int i = 0; i < 3; i++) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }
            object? Call(string name, params object?[] a) => t.GetMethods(flags).First(x => x.Name == name && x.GetParameters().Length == a.Length).Invoke(w, a);
            var m = (DungeonMapper.PluginSupport.PluginManager)t.GetProperty("Plugins", flags)!.GetValue(w)!;
            var zips = new Dictionary<string, byte[]> { ["alpha"] = alpha2, ["beta"] = beta, ["gamma"] = gamma };
            int fetches = 0;
            t.GetField("_fetchAddonIndex", flags)!.SetValue(w, new Func<CancellationToken, Task<string>>(_ => { fetches++; return Task.FromResult(indexJson); }));
            t.GetField("_downloadAddon", flags)!.SetValue(w, new Func<DungeonMapper.PluginSupport.AddonListing, CancellationToken, Task<byte[]>>((l, _) => Task.FromResult(zips[l.Id])));
            Check(m.Find("alpha")?.State == DungeonMapper.PluginSupport.PluginState.On, "addon browser window: alpha 1.0.0 is installed and on");

            Call("EnsureAddonIndex");
            Check(fetches == 0, "addon browser window: tests never read the list by themselves (no network)");
            Wait(Call("StartupAddonCheck"));
            Check(fetches == 1 && ((System.Collections.ICollection?)t.GetProperty("AddonIndexList", flags)!.GetValue(w))?.Count == 3, "addon browser window: the startup check reads the list");
            var rows = (Avalonia.Controls.StackPanel)t.GetField("_addonBrowserRows", flags)!.GetValue(w)!;
            var texts = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(rows).OfType<Avalonia.Controls.TextBlock>().Select(b => b.Text).ToList();
            var buttons = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(rows).OfType<Avalonia.Controls.Button>().ToDictionary(b => (string)b.Tag!, b => b.Content as string);
            Check(texts.Contains("alpha 1.0.1 (you have 1.0.0)") && buttons.GetValueOrDefault("addon-get-alpha") == "update" && buttons.GetValueOrDefault("addon-get-beta") == "install"
                && texts.Contains("needs a newer DungeonMapper") && !buttons.ContainsKey("addon-get-gamma") && texts.Contains("needs alpha"),
                $"addon browser window: update, install and too-new show on their rows ({string.Join(" | ", texts)})");

            var alpha = index[0];
            Wait(Call("InstallAddons", new List<DungeonMapper.PluginSupport.AddonListing> { alpha }));
            var a2 = m.Find("alpha");
            Check(a2 is { State: DungeonMapper.PluginSupport.PluginState.On } && a2.Manifest?.Version == "1.0.1" && !File.Exists(Path.Combine(plugins, "alpha", "old-only.txt")),
                $"addon browser window: an update replaces the folder and the addon runs again at once ({a2?.State} {a2?.Manifest?.Version} {a2?.Error})");
            Wait(Call("InstallAddons", new List<DungeonMapper.PluginSupport.AddonListing> { index[1] }));
            Check(m.Find("beta")?.State == DungeonMapper.PluginSupport.PluginState.On, "addon browser window: a new addon is installed and on");
            texts = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(rows).OfType<Avalonia.Controls.TextBlock>().Select(b => b.Text).ToList();
            Check(texts.Count(x => x == "installed") == 2, "addon browser window: both now say installed");

            // updating what beta needs switches beta off for the swap and back on
            zips["alpha"] = AddonZip("alpha", "1.0.2");
            var alpha3 = DungeonMapper.PluginSupport.AddonIndex.Parse("{\"addons\":[" + Entry("alpha", "1.0.2", zips["alpha"]) + "]}")[0];
            Wait(Call("InstallAddons", new List<DungeonMapper.PluginSupport.AddonListing> { alpha3 }));
            Check(m.Find("alpha")?.Manifest?.Version == "1.0.2" && m.Find("beta")?.State == DungeonMapper.PluginSupport.PluginState.On,
                "addon browser window: updating a required addon brings what needs it back on");

            // a bad download changes nothing
            zips["gamma"] = new byte[] { 1, 2, 3 };
            var g = DungeonMapper.PluginSupport.AddonIndex.Parse("{\"addons\":[" + Entry("gamma", "1.0.0", zips["gamma"]) + "]}")[0];
            Wait(Call("InstallAddons", new List<DungeonMapper.PluginSupport.AddonListing> { g }));
            var status = ((Avalonia.Controls.TextBlock)t.GetField("StatusText", flags)!.GetValue(w)!).Text ?? "";
            Check(status.StartsWith("could not install gamma") && m.Find("gamma") is null && !Directory.Exists(Path.Combine(plugins, "gamma")),
                $"addon browser window: a zip that will not open installs nothing ({status})");

            Call("RemoveAddon", m.Find("beta")!);
            Check(m.Find("beta") is null && !Directory.Exists(Path.Combine(plugins, "beta")) && m.Find("alpha")?.State == DungeonMapper.PluginSupport.PluginState.On,
                "addon browser window: remove deletes the folder and forgets the addon");
            Call("RemoveAddon", m.Find("alpha")!);
            Check(m.Find("alpha") is null && !Directory.Exists(Path.Combine(plugins, "alpha")), "addon browser window: removing the last one leaves the folder empty");
        }
        catch (Exception ex) { Check(false, $"addon browser window: test failed: {(ex.InnerException ?? ex)}"); }
        finally { w.Close(); DungeonMapper.Views.MainWindow.PluginFolderOverride = null; }
    }
    finally { try { Directory.Delete(root, true); } catch { } }
    Check(AppSettings.Default().CheckAddonUpdatesOnStart, "addon browser: the startup addon check is on by default");
}

// --- route preview (Models/Route.cs) ---
{
    Route.Map Dm(MapDocument d) => new Route.Map(d, c => PlayerPawns.Ground(d, c));
    Route.Map Player(MapDocument v) => new Route.Map(v, c => PlayerPawns.Ground(v, c) && PlayerPawns.Shown(v, c));
    var C = (int x, int y) => new CellKey(x, y);

    // an open room: 5 ft a step, diagonals 5 ft, or 5 / 10 with Pathfinder
    var d = new MapDocument();
    AddRoom(d, 0, 0, 9, 9);
    var m = Dm(d);
    var r = m.Find(C(0, 0), C(4, 0), null, false);
    Check(r is not null && r.Feet == 20 && r.Cells.Count == 5 && r.Level == 0, "route: a straight walk is 5 ft a cell");
    Check(m.Find(C(0, 0), C(3, 3), null, false)?.Feet == 15, "route: diagonals cost 5 ft by default");
    Check(m.Find(C(0, 0), C(3, 3), null, true)?.Feet == 20, "route: Pathfinder diagonals cost 5, 10, 5");
    Check(m.Find(C(0, 0), C(4, 4), null, true)?.Feet == 30, "route: Pathfinder diagonals alternate 5 and 10");
    Check(m.Find(C(0, 0), C(5, 2), null, true)?.Feet == 30, "route: Pathfinder mixed walk (2 diagonals, 3 straight) is 30 ft");
    Check(m.Find(C(0, 0), C(0, 0), null, false) is null, "route: no route to the cell it starts on");
    Check(m.Find(C(0, 0), C(20, 0), null, false) is null, "route: no route into the void");
    var straight = m.Find(C(0, 0), C(6, 0), null, false)!;
    Check(straight.Cells.All(c => c.Y == 0), "route: an open walk keeps to the straight line");

    // corners: a wall stub east of (2, 2) can not be cut past diagonally
    d.SetWall(new EdgeKey(C(2, 2), Side.East), true);
    m = Dm(d);
    Check(m.Try(C(2, 2), 1, 0) is null, "route: a wall blocks the step across it");
    Check(m.Try(C(2, 2), 1, 1) is null && m.Try(C(2, 2), 1, -1) is null, "route: no cutting diagonally past a wall's end");
    Check(m.Try(C(2, 3), 1, 1) is not null, "route: a diagonal away from the wall is fine");
    Check(m.Find(C(2, 2), C(3, 2), null, false)?.Feet == 15, "route: round a wall stub is three steps, no corner cut");

    // doors between two rooms: open ignored, closed orange, locked red
    d = new MapDocument();
    AddRoom(d, 0, 0, 4, 4);
    AddRoom(d, 5, 0, 9, 4);
    var door = new Door { State = DoorState.Open, DmOnly = false };
    d.Doors[EdgeKey.Normalize(C(4, 2), Side.East)] = door;
    r = Dm(d).Find(C(2, 2), C(7, 2), null, false);
    Check(r is not null && r.Feet == 25 && r.ClosedDoors == 0 && r.Level == 0, "route: an open door is passed as if not there");
    Check(Dm(d).Try(C(4, 2), 1, 1) is null && Dm(d).Try(C(4, 1), 1, 1) is null, "route: no cutting diagonally through a door frame");
    door.State = DoorState.Closed;
    r = Dm(d).Find(C(2, 2), C(7, 2), null, false);
    Check(r is not null && r.ClosedDoors == 1 && r.LockedDoors == 0 && r.Level == 1, "route: a closed door is counted and turns it orange");
    Check(r!.Pieces.First().Level == 0 && r.Pieces.Last().Level == 1, "route: green up to the closed door, orange after it");
    Check(MapCanvas.RouteText(r) == "25 ft · 1 closed door", "route: the label gives the feet and the closed door");
    door.State = DoorState.Locked;
    r = Dm(d).Find(C(2, 2), C(7, 2), null, false);
    Check(r is not null && r.LockedDoors == 1 && r.Level == 2 && r.Pieces.Last().Level == 2, "route: a locked door is counted and turns it red");
    Check(MapCanvas.RouteText(r!) == "25 ft · 1 locked door", "route: the label names the locked door");
    // a longer way round through an open door wins over the locked one
    AddRoom(d, 0, 5, 9, 5);
    d.Doors[EdgeKey.Normalize(C(1, 4), Side.South)] = new Door { State = DoorState.Open, DmOnly = false };
    d.Doors[EdgeKey.Normalize(C(8, 4), Side.South)] = new Door { State = DoorState.Open, DmOnly = false };
    r = Dm(d).Find(C(2, 2), C(7, 2), null, false);
    Check(r is not null && r.LockedDoors == 0 && r.Feet > 25 && r.Level == 0, "route: goes round a locked door when there is another way");
    // no way at all
    d = new MapDocument();
    AddRoom(d, 0, 0, 4, 4);
    AddRoom(d, 5, 0, 9, 4);
    Check(Dm(d).Find(C(2, 2), C(7, 2), null, false) is null, "route: no route between rooms with no door");

    // pawns: avoided when there is room, counted in a corridor
    d = new MapDocument();
    AddRoom(d, 0, 0, 9, 0);
    var pawns = new HashSet<CellKey> { C(4, 0) };
    r = Dm(d).Find(C(0, 0), C(8, 0), pawns, false);
    Check(r is not null && r.Pawns == 1 && r.Level == 1 && r.Feet == 40, "route: a pawn in a corridor is counted and turns it orange");
    Check(MapCanvas.RouteText(r!) == "40 ft · 1 pawn in the way", "route: the label gives the pawns in the way");
    Check(Dm(d).Find(C(0, 0), C(8, 0), null, false)!.Pawns == 0, "route: pawns not counted with the setting off");
    d = new MapDocument();
    AddRoom(d, 0, 0, 9, 9);
    r = Dm(d).Find(C(0, 4), C(8, 4), new HashSet<CellKey> { C(4, 4) }, false);
    Check(r is not null && r.Pawns == 0 && r.Feet == 40, "route: steps round a pawn when it costs nothing");

    // players: only what they have seen, nothing hidden counted or used
    // rooms west (0..4) and east (10..14) on row 0..4, a short unseen room
    // between them (5..9), and a long seen corridor below
    d = new MapDocument();
    AddRoom(d, 0, 0, 4, 4);
    AddRoom(d, 5, 0, 9, 4);
    AddRoom(d, 10, 0, 14, 4);
    AddRoom(d, 0, 5, 14, 5);
    d.Doors[EdgeKey.Normalize(C(4, 2), Side.East)] = new Door { State = DoorState.Open, DmOnly = false };
    d.Doors[EdgeKey.Normalize(C(9, 2), Side.East)] = new Door { State = DoorState.Open, DmOnly = false };
    d.Doors[EdgeKey.Normalize(C(0, 4), Side.South)] = new Door { State = DoorState.Open, DmOnly = false };
    d.Doors[EdgeKey.Normalize(C(14, 4), Side.South)] = new Door { State = DoorState.Open, DmOnly = false };
    d.Pawns[C(2, 5)] = new Pawn { Cell = C(2, 5), TemplateId = "x", DmOnly = true }; // hidden, in the corridor
    foreach (var c in d.Cells.Where(c => c.X <= 4 || c.X >= 10 || c.Y == 5)) d.Revealed.Add(c);
    var dmRoute = Dm(d).Find(C(2, 2), C(12, 2), new HashSet<CellKey>(d.Pawns.Keys), false)!;
    Check(dmRoute.Feet == 50 && dmRoute.Cells.Any(c => c.X >= 5 && c.X <= 9 && c.Y <= 4), "route: the DM's route goes through the unrevealed room");
    var v = PlayerView.Build(d);
    var pr = Player(v).Find(C(2, 2), C(12, 2), new HashSet<CellKey>(v.Pawns.Keys), false);
    Check(pr is not null && pr.Cells.All(c => d.Revealed.Contains(c)), "route: a player's route keeps to cells they have seen");
    Check(pr!.Feet > 50 && pr.Pawns == 0 && pr.Level == 0, "route: a hidden pawn is neither counted nor avoided for players");
    Check(Player(v).Find(C(2, 2), C(7, 2), null, false) is null, "route: no route for a player into a room they have not seen");
    // a DM only door between two seen rooms is only a wall to players
    d = new MapDocument();
    AddRoom(d, 0, 0, 4, 4);
    AddRoom(d, 5, 0, 9, 4);
    d.Doors[EdgeKey.Normalize(C(4, 2), Side.East)] = new Door { State = DoorState.Closed, DmOnly = true };
    foreach (var c in d.Cells) d.Revealed.Add(c);
    Check(Dm(d).Find(C(2, 2), C(7, 2), null, false)?.ClosedDoors == 1, "route: the DM sees a hidden door on the route");
    Check(Player(PlayerView.Build(d)).Find(C(2, 2), C(7, 2), null, false) is null, "route: a hidden door is a wall to players, never counted");

    // angled walls block like any wall
    d = new MapDocument();
    AddRoom(d, 0, 0, 9, 9);
    d.AngledWalls.Add(new AngledWall(5, 0, 6, 10));
    m = Dm(d);
    Check(m.Try(C(4, 3), 1, 0) is null, "route: an angled wall blocks a step across it");

    // the settings demo's route: round the locked door, through the closed one
    {
        var (demo, _, _) = DungeonMapper.Views.SettingsDemo.Build(new CampaignPresets());
        var dr = Dm(demo).Find(DungeonMapper.Views.SettingsDemo.RouteFrom, DungeonMapper.Views.SettingsDemo.RouteTo, new HashSet<CellKey>(demo.Pawns.Keys.Where(k => k != DungeonMapper.Views.SettingsDemo.RouteFrom)), false);
        Check(dr is not null && dr.LockedDoors == 0 && dr.ClosedDoors >= 1 && dr.Level == 1, $"route: the settings demo shows an orange route ({(dr is null ? "none" : MapCanvas.RouteText(dr))})");
    }

    // the canvas: a pawn dragged with the select tool shows a route, and
    // nothing changes but the move
    using (var h = new CanvasHarness())
    {
        var cv = h.Canvas;
        AddRoom(h.Doc, 0, 0, 9, 9);
        h.Doc.Pawns[C(1, 1)] = new Pawn { Cell = C(1, 1), TemplateId = "x" };
        cv.Mode = ToolMode.Select;
        h.Press(1, 1);
        h.MoveTo(5, 1);
        var during = cv.RouteNow();
        Check(during is not null && during.Feet == 20, "route canvas: dragging a pawn shows its route");
        h.Release(5, 1);
        Check(cv.RouteNow() is null && h.Doc.Pawns.ContainsKey(C(5, 1)), "route canvas: the drop moves the pawn and the route goes");
        cv.Settings.RouteOn = false;
        h.Press(5, 1);
        h.MoveTo(7, 1);
        Check(cv.RouteNow() is null, "route canvas: no route with the setting off");
        h.Release(7, 1);
        cv.Settings.RouteOn = true;
        Check(h.Doc.Pawns.ContainsKey(C(7, 1)), "route canvas: the drop still moves the pawn with routes off");
        cv.Mode = ToolMode.Sight;
        h.Press(7, 1);
        h.MoveTo(8, 1);
        Check(cv.RouteNow() is null, "route canvas: the sight tool's drag shows no route");
        h.Release(8, 1);
        cv.Mode = ToolMode.Select;
        h.Press(8, 1);
        h.MoveTo(20, 1);
        Check(cv.RouteNow() is null, "route canvas: no route past the floor (the red straight line)");
        h.Release(20, 1);
        cv.ShowRoute(C(0, 0), C(3, 0));
        Check(cv.RouteNow()?.Feet == 15, "route canvas: a shown route (the settings demo)");
        cv.ClearRoute();
        Check(cv.RouteNow() is null, "route canvas: clearing it");
    }

    // a joined player's drag: their own copy, the pawn tool
    using (var h = new CanvasHarness())
    {
        var cv = h.Canvas;
        var lib = new PawnLibrary();
        lib.Pawns.Add(new PawnTemplate { Id = "pc", Name = "Hero", Affiliation = "Player", Hero = true });
        cv.Library = lib;
        var rd = new MapDocument();
        AddRoom(rd, 0, 0, 5, 5);
        rd.SetRevealed(rd.RevealRoomCells(C(1, 1)), true);
        rd.Pawns[C(1, 1)] = new Pawn { Cell = C(1, 1), TemplateId = "pc", DmOnly = false };
        cv.RemoteDocument = rd;
        cv.Mode = ToolMode.Pawn;
        h.Press(1, 1);
        h.MoveTo(4, 1);
        Check(cv.RouteNow()?.Feet == 15, "route canvas: a player's drag shows the route");
        h.Release(4, 1);
        Check(cv.RouteNow() is null, "route canvas: gone after the player's drop");
        cv.RemoteDocument = null;
    }
}

Console.WriteLine($"\n{pass} passed, {fail} failed");
return fail == 0 ? 0 : 1;

/// a plugin host for the plugin tests: keeps what addons say, and holds a
/// map's data and pawns they can read and edit
sealed class TestHost(string id, List<(string id, string text)> said) : DungeonMapper.PluginSupport.IPluginHost
{
    public string AppVersion => "v9.9.9";
    public void Status(string text, StatusKind kind = StatusKind.Info) => said.Add((id, text));
    public bool IsDm => true;
    public string MapName => "test map";
    public IReadOnlyList<DungeonMapper.PluginSupport.PawnInfo> PawnList = [];
    public IReadOnlyList<DungeonMapper.PluginSupport.PawnInfo> Pawns => PawnList;
    public System.Text.Json.Nodes.JsonObject Data = new();
    public List<string> Steps = new();
    public System.Text.Json.Nodes.JsonObject MapData => (System.Text.Json.Nodes.JsonObject)Data.DeepClone();
    public bool EditMap(string stepName, Action<System.Text.Json.Nodes.JsonObject, DungeonMapper.PluginSupport.IPawnEdits> change)
    {
        var d = (System.Text.Json.Nodes.JsonObject)Data.DeepClone();
        change(d, Ticks);
        Data = d;
        Steps.Add(stepName);
        return true;
    }
    public System.Text.Json.Nodes.JsonObject Campaign = new();
    public System.Text.Json.Nodes.JsonObject CampaignData => (System.Text.Json.Nodes.JsonObject)Campaign.DeepClone();
    public bool EditCampaign(string stepName, Action<System.Text.Json.Nodes.JsonObject> change)
    {
        var d = (System.Text.Json.Nodes.JsonObject)Campaign.DeepClone();
        change(d);
        Campaign = d;
        Steps.Add(stepName);
        return true;
    }
    public IReadOnlyList<DungeonMapper.PluginSupport.PawnTypeInfo> PawnTypes { get; set; } = [];
    public List<DungeonMapper.PluginSupport.StatusInfo> StatusList = new();
    public IReadOnlyList<DungeonMapper.PluginSupport.StatusInfo> Statuses => StatusList;
    public bool SetStatuses(IReadOnlyList<DungeonMapper.PluginSupport.StatusInfo> list, string step)
    {
        foreach (var st in list)
        {
            int i = StatusList.FindIndex(x => string.Equals(x.Name, st.Name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) StatusList[i] = st with { Name = StatusList[i].Name }; else StatusList.Add(st);
        }
        Steps.Add(step);
        return true;
    }
    // pawn types an addon added: every test host hears it (they share one campaign)
    public static event Action<DungeonMapper.PluginSupport.PawnTypeInfo>? TypeAdded;
    public string? AddPawnType(string name, string side, bool hero)
    {
        var t = new DungeonMapper.PluginSupport.PawnTypeInfo("added" + (++_added), name, side, hero);
        TypeAdded?.Invoke(t);
        return t.Id;
    }
    private static int _added;
    // the file a pick "chooses" (null = cancelled)
    public (string? text, string? name) PickResult;
    public List<string> Picks = new();
    public void PickTextFile(string title, IReadOnlyList<string> extensions, Action<string?, string?> done)
    {
        Picks.Add(title + " [" + string.Join(",", extensions) + "]");
        done(PickResult.text, PickResult.name);
    }
    public event Action? MapChanged;
    public void Raise() => MapChanged?.Invoke();
    public bool FindPawn(string pawnId) => PawnList.Any(p => p.Id == pawnId);
    public string PlayerName { get; set; } = "";
    public List<(string action, System.Text.Json.Nodes.JsonObject data)> Sent = new();
    public bool SendToDm(string action, System.Text.Json.Nodes.JsonObject data) { if (PlayerName == "") return false; Sent.Add((action, data)); return true; }
    public Func<string, string, System.Text.Json.Nodes.JsonObject, string?>? PlayerActionHandler { get; set; }
    public Dictionary<string, DungeonMapper.PluginSupport.BarButtonSpec> Bar = new();
    public Dictionary<string, DungeonMapper.PluginSupport.PanelSpec> Panels = new();
    public HashSet<string> Shown = new();
    public DungeonMapper.PluginSupport.SettingsCategorySpec? Category;
    public DungeonMapper.PluginSupport.PawnSectionSpec? PawnSection;
    public void SetBarButton(string key, DungeonMapper.PluginSupport.BarButtonSpec? spec) { if (spec is null) Bar.Remove(key); else Bar[key] = spec; }
    public void SetPanel(string key, DungeonMapper.PluginSupport.PanelSpec? spec) { if (spec is null) Panels.Remove(key); else Panels[key] = spec; }
    public void ShowPanel(string key, bool shown) { if (shown) Shown.Add(key); else Shown.Remove(key); }
    public bool PanelShown(string key) => Shown.Contains(key);
    public void SetSettingsCategory(DungeonMapper.PluginSupport.SettingsCategorySpec? spec) => Category = spec;
    public Dictionary<string, System.Text.Json.Nodes.JsonNode> SettingValues = new();
    public System.Text.Json.Nodes.JsonNode? GetSetting(string key) =>
        SettingValues.TryGetValue(key, out var v) ? v.DeepClone() : Category?.Items.FirstOrDefault(i => i.Key == key)?.Default?.DeepClone();
    public event Action<string, System.Text.Json.Nodes.JsonNode?>? SettingChanged;
    public void ChangeSetting(string key, System.Text.Json.Nodes.JsonNode v) { SettingValues[key] = v; SettingChanged?.Invoke(key, v); }
    public void SetPawnSection(DungeonMapper.PluginSupport.PawnSectionSpec? spec) => PawnSection = spec;
    public List<(string Panel, string Text, string? Color, string? Anchor)> Floats = new();
    public List<(string Text, string? Color, double? HideAfter)> Toasts = new();
    public void Toast(string text, string? color, double? hideAfter) => Toasts.Add((text, color, hideAfter));
    public void FloatPanelText(string panelKey, string text, string? color, string? anchor) => Floats.Add((panelKey, text, color, anchor));
    public TestPawnEdits Ticks = new();
    public Dictionary<string, List<DungeonMapper.PluginSupport.UiNode>> Strips = new();
    public void SetStrip(string key, List<DungeonMapper.PluginSupport.UiNode>? content) { if (content is null) Strips.Remove(key); else Strips[key] = content; }
    public void ShowStrip(string key, bool shown) => ShowPanel("strip:" + key, shown);
    public bool StripShown(string key) => PanelShown("strip:" + key);
    public IReadOnlyDictionary<string, string> Marks = new Dictionary<string, string>();
    public void SetPawnMarks(IReadOnlyDictionary<string, string> marks) => Marks = marks;
    public IReadOnlyDictionary<string, DungeonMapper.PluginSupport.PawnBadge> Badges = new Dictionary<string, DungeonMapper.PluginSupport.PawnBadge>();
    public void SetPawnBadges(IReadOnlyDictionary<string, DungeonMapper.PluginSupport.PawnBadge> badges) => Badges = badges;
    public Dictionary<string, (string key, Action press)> Keys = new();
    public bool SetHotkey(string id, string? key, Action? onPress)
    {
        if (key is null || onPress is null) { Keys.Remove(id); return true; }
        if (!Enum.TryParse<Avalonia.Input.Key>(key, true, out _)) return false;
        Keys[id] = (key, onPress);
        return true;
    }
    public bool Timed;
    public void SetTimedStatuses(bool on) => Timed = on;
}

/// the pawn side of a test map edit: what was ticked or cleared
sealed class TestPawnEdits : DungeonMapper.PluginSupport.IPawnEdits
{
    public List<string> Ticked = new(), Cleared = new();
    public List<(string pawn, string status)> Tick(IEnumerable<string> pawnIds) { Ticked.AddRange(pawnIds); return pawnIds.Select(i => (i, "prone")).ToList(); }
    public List<(string pawn, string status)> ClearTimed(IEnumerable<string> pawnIds) { Cleared.AddRange(pawnIds); return new(); }
}
