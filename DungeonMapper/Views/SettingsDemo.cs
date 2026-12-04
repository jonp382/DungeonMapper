using System.Collections.Generic;
using System.Linq;
using Avalonia;
using DungeonMapper.Models;

namespace DungeonMapper.Views;

// the settings panel's demo map (user, Dec 4): one built-in map holding every
// feature the settings change, drawn by a real MapCanvas with the live
// settings. each settings section has a framing; the demo glides to it.
//
//   x: 0 . . . . . . 7 | 8 . . . . . 13
//   y0..4  hall: label, stairs | east room, doors between (open, closed)
//   ----- door (see-through) at x6 ----- door (locked) at x10 -----
//   y5..9  south hall: pawns
public static class SettingsDemo
{
    // the whole demo map, in cells
    public static readonly Rect Whole = new(0, 0, 14, 10);

    // framings per "category/section" (or just "category"); a category with
    // no entry has no demo. the demo strip is about twice as wide as tall, so
    // framings are wide and short to zoom in properly
    public static readonly Dictionary<string, Rect> Framings = new()
    {
        ["map"] = Whole,
        ["map/colors"] = Whole,
        ["map/walls"] = Whole,
        ["map/grid"] = Whole,
        ["map/doors"] = new Rect(5, 1, 7, 4.5),
        ["map/stairs"] = new Rect(0, 1.5, 4, 3),
        ["map/labels"] = new Rect(0, 0, 7, 2),
    };

    /// the framing for a section, falling back to its category's; null = no demo
    public static Rect? FramingFor(string category, string? section)
    {
        if (section is not null && Framings.TryGetValue($"{category}/{section}", out var r)) return r;
        return Framings.TryGetValue(category, out var c) ? c : null;
    }

    /// builds the demo map. door types and statuses come from the campaign's
    /// presets so the demo looks like the user's maps; the pawns are the
    /// demo's own (returned library), never the campaign's.
    public static (MapDocument doc, PawnLibrary library) Build(CampaignPresets presets)
    {
        var doc = new MapDocument();
        doc.AddRoom(0, 0, 7, 4);   // hall
        doc.AddRoom(8, 0, 13, 4);  // east room
        doc.AddRoom(0, 5, 13, 9);  // south hall, sharing the wall below both rooms

        string standard = presets.DoorTypes.FirstOrDefault()?.Name ?? CampaignPresets.StandardDoor;
        string seeThrough = presets.DoorTypes.FirstOrDefault(t => t.SeeThrough)?.Name ?? standard;
        void DoorAt(int x, int y, Side side, string type, DoorState state) =>
            doc.Doors[EdgeKey.Normalize(new CellKey(x, y), side)] = new Door { Type = type, State = state, DmOnly = false };
        DoorAt(7, 1, Side.East, standard, DoorState.Open);
        DoorAt(7, 3, Side.East, standard, DoorState.Closed);
        DoorAt(6, 4, Side.South, seeThrough, DoorState.Closed);
        DoorAt(10, 4, Side.South, standard, DoorState.Locked);

        foreach (var c in new[] { (1, 2), (2, 2), (1, 3), (2, 3) })
            doc.Stairs[new CellKey(c.Item1, c.Item2)] = new Stair { Direction = StairDirection.Down };

        doc.Labels.Add(new MapLabel { Cell = new CellKey(1, 0), W = 5, H = 1, Text = "guard room", DmOnly = false });

        // pawns: two heroes and two foes, with the campaign's first statuses
        var library = new PawnLibrary();
        var statuses = presets.PawnStatuses.Where(s => s.Name != CampaignPresets.NoStatus).ToList();
        PawnStatusEntry? St(int i, int turns) => i < statuses.Count ? new PawnStatusEntry { Name = statuses[i].Name, Turns = turns } : null;
        void Pawn(string id, string name, string affiliation, int x, int y, params PawnStatusEntry?[] st)
        {
            library.Pawns.Add(new PawnTemplate { Id = id, Name = name, Affiliation = affiliation });
            doc.Pawns[new CellKey(x, y)] = new Pawn
            {
                Cell = new CellKey(x, y), TemplateId = id, DmOnly = false,
                Statuses = st.Where(s => s is not null).Select(s => s!).ToList(),
            };
        }
        Pawn("demo-fighter", "Fighter", "Player", 3, 7, St(0, 3), St(1, -1));
        Pawn("demo-cleric", "Cleric", "Player", 4, 7, St(2, 1));
        Pawn("demo-orc", "Orc", "Enemy", 9, 7, St(1, 2));
        Pawn("demo-goblin", "Goblin", "Enemy", 10, 6);

        // the hall and east room are revealed, the south hall is not
        foreach (var c in doc.Cells.Where(c => c.Y <= 4)) doc.Revealed.Add(c);
        return (doc, library);
    }
}
