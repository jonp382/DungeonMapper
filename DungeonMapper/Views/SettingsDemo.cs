using System.Collections.Generic;
using System.Linq;
using Avalonia;
using DungeonMapper.Controls;
using DungeonMapper.Models;

namespace DungeonMapper.Views;

// the settings panel's demo map (user, Dec 4): one built-in map holding every
// feature the settings change, drawn by a real MapCanvas with the live
// settings. each settings section has a framing; the demo glides to it.
//
//   x: 0 . . . . . . 7 | 8 . . . . . 13
//   y0..4  hall: label, stairs | east room, doors between (open, closed)
//   ----- door (see-through) at x6 ----- door (locked, DM only) at x10 -----
//   y5..9  south hall: pawns, a kept measure line, a radius by the orc
//   x2..11, y14..19: a painted picture with its own grid (the grid tool
//   section; drawn by the canvas's DemoBackdrop, not part of the map). below
//   the rooms, far enough that the wide demo strip's other framings miss it
public static class SettingsDemo
{
    /// the timers show from this zoom in the demo (the map needs 120)
    public const double TimerZoom = 60;
    /// the demo has no mouse: it acts as if the mouse is on the fighter, so
    /// "hover only" timers show on that pawn
    public static readonly CellKey HoverCell = new(3, 7);

    // the whole demo map, in cells
    public static readonly Rect Whole = new(0, 0, 14, 10);
    // the grid tool section's painted picture, in cells, below the rooms
    // (declared before Framings uses it)
    public static readonly Rect PictureWhole = new(2, 14, 10, 6);

    // framings per "category/section" (or just "category"); a category with
    // no entry has no demo. the demo strip is about 1.7 times as wide as tall, so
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
        ["pawns"] = new Rect(2, 6, 10, 2),
        ["pawns/status ring"] = new Rect(3, 7, 1, 1), // the fighter alone, close: the gaps must be easy to see
        ["pawns/turn timers"] = new Rect(2.8, 7.1, 1.4, 0.8),
        ["sight"] = Whole,
        ["route"] = Whole,
        ["reveal"] = Whole,
        ["measure"] = new Rect(0.5, 5, 13.5, 6), // the south hall and the void below it, for the radius readout
        [GridSection] = PictureWhole, // the painted picture below the rooms
        // the whole picture map page shows it, so moving between its sections
        // does not show and hide the demo (that moved the list under the mouse: flicker)
        [PictureCategory] = PictureWhole,
    };

    // ---- the grid tool section (user, Dec 7; part of the one demo map since
    // Dec 8): a small painted picture below the rooms, shown with the grid
    // tool's cell lines and a calibration box as if one were being dragged
    // over 2 x 2 painted cells. the demo glides to it like any section
    public const string GridSection = "picture/grid tool";
    public const string PictureCategory = "picture";
    public const int PictureCellPx = 40;
    public const int GridBoxCells = 2;
    public static readonly Point GridBoxFrom = new(PictureWhole.X + 3, PictureWhole.Y + 1), GridBoxTo = new(PictureWhole.X + 5, PictureWhole.Y + 3);
    private static byte[]? _pictureBytes;

    /// the demo's painted picture, placed at PictureWhole (the canvas's
    /// DemoBackdrop). the picture goes (back) into the PicturePool each
    /// time: opening a campaign drops pictures it does not use
    public static MapBackdrop Picture()
    {
        _pictureBytes ??= PaintPicture();
        var pic = PicturePool.Add(_pictureBytes, ".png")!;
        return new MapBackdrop
        {
            Hash = pic.Hash, Width = pic.Width, Height = pic.Height, CellPx = PictureCellPx,
            OffsetX = -PictureWhole.X * PictureCellPx, OffsetY = -PictureWhole.Y * PictureCellPx,
        };
    }

    /// a parchment map: painted grid, two rooms joined by a corridor
    private static byte[] PaintPicture()
    {
        int w = (int)PictureWhole.Width * PictureCellPx, h = (int)PictureWhole.Height * PictureCellPx;
        using var bmp = new SkiaSharp.SKBitmap(w, h);
        using (var c = new SkiaSharp.SKCanvas(bmp))
        {
            c.Clear(new SkiaSharp.SKColor(196, 172, 128));
            using var room = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(226, 208, 170), IsAntialias = true };
            using var wall = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(70, 52, 34), IsStroke = true, StrokeWidth = 5, IsAntialias = true };
            using var line = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(105, 84, 56), IsStroke = true, StrokeWidth = 1.5f };
            var rooms = new[] { new SkiaSharp.SKRect(40, 40, 200, 200), new SkiaSharp.SKRect(280, 40, 360, 160), new SkiaSharp.SKRect(200, 80, 280, 120) };
            foreach (var r in rooms) c.DrawRect(r, room);
            for (int x = 0; x <= w; x += PictureCellPx) c.DrawLine(x, 0, x, h, line);
            for (int y = 0; y <= h; y += PictureCellPx) c.DrawLine(0, y, w, y, line);
            c.DrawRect(rooms[0], wall);
            c.DrawRect(rooms[1], wall);
            using var gap = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(226, 208, 170) };
            c.DrawRect(new SkiaSharp.SKRect(197, 83, 283, 117), gap); // the corridor opens into both rooms
            c.DrawLine(200, 80, 280, 80, wall);
            c.DrawLine(200, 120, 280, 120, wall);
        }
        using var img = SkiaSharp.SKImage.FromBitmap(bmp);
        return img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray();
    }

    // framings that need a tighter margin than the usual cell
    public static readonly Dictionary<string, double> Margins = new()
    {
        ["pawns/status ring"] = 0.4, // just room for the timers above and below the ring
    };

    public static double MarginFor(string category, string? section) =>
        Margins.TryGetValue($"{category}/{section}", out var m) ? m : 1;

    /// the framing for a section, falling back to its category's; null = no demo
    public static Rect? FramingFor(string category, string? section)
    {
        if (section is not null && Framings.TryGetValue($"{category}/{section}", out var r)) return r;
        return Framings.TryGetValue(category, out var c) ? c : null;
    }

    // the demo's own status colors (user, Dec 4): the campaign's may be white
    // or match the floor, and then the status ring and its gaps can't be seen
    public const int StatusThickness = 8;
    public static readonly PawnStatus Red = new("demo red", 220, 50, 50, 3);
    public static readonly PawnStatus Green = new("demo green", 60, 190, 80, 3);

    // measurements (in cells), laid out so their readouts miss the pawns: a
    // kept line from the fighter up the west side (readout above the pawns),
    // and the current radius below the orc and goblin, catching both
    // (readout below them)
    public static readonly Point[] MeasureLine = [new(3.5, 7.5), new(1.5, 7.5), new(1.5, 5.5)];
    public static readonly Point MeasureCenter = new(10.5, 8.5);
    public const int MeasureRadius = 2;
    /// the readouts are sized for a whole map view; the demo is small
    public const double MeasureLabelScale = 0.75;

    /// sight: the fighter looks east past the cleric and the orc (one and
    /// two pawns in the way) and north through the see-through door
    public const int SightFeet = 60;

    /// route: the fighter dragged into the east room. the locked door is
    /// avoided, so the route goes up through the closed see-through door
    /// (orange) and round through the hall
    public static readonly CellKey RouteFrom = HoverCell, RouteTo = new(11, 2);

    /// what the demo shows on top of the map for a category: measurements
    /// only on measure, sight only on sight, the reveal tool's dim only on
    /// reveal, so the others stay clean
    public static void ShowFor(MapCanvas canvas, string? category)
    {
        if (category == "measure") AddMeasures(canvas);
        else { canvas.ClearKept(); canvas.ClearMeasure(); }
        if (category == "route") canvas.ShowRoute(RouteFrom, RouteTo);
        else canvas.ClearRoute();
        if (category == "sight")
        {
            canvas.Mode = ToolMode.Sight;
            canvas.SightFeet = SightFeet;
            canvas.ShowSight(HoverCell);
        }
        else
        {
            canvas.ClearSight();
            // reveal: the reveal tool dims the hidden south hall (the panel
            // puts the players' view beside it)
            canvas.Mode = category == "reveal" ? ToolMode.Reveal : ToolMode.Select;
        }
        canvas.InvalidateVisual();
    }

    /// puts the demo measurements on the demo canvas
    public static void AddMeasures(MapCanvas canvas)
    {
        canvas.MeasureLabelScale = MeasureLabelScale;
        canvas.ClearKept();
        canvas.ShowMeasure(MapCanvas.MeasureKind.Line, MeasureLine, default, 0);
        canvas.KeepMeasure();
        canvas.ShowMeasure(MapCanvas.MeasureKind.Radius, [], MeasureCenter, MeasureRadius);
    }

    /// builds the demo map. door types, affiliations and the plain ring come
    /// from the campaign's presets so the demo looks like the user's maps;
    /// the statuses (red, green, thick) and pawns are the demo's own, never the
    /// campaign's (returned presets and library).
    public static (MapDocument doc, PawnLibrary library, CampaignPresets presets) Build(CampaignPresets campaign)
    {
        // thick rings (user, Dec 4): the demo zooms in close, where the
        // campaign's few pixels are hard to see
        const int thick = StatusThickness;
        var presets = new CampaignPresets
        {
            DoorTypes = campaign.DoorTypes,
            AffiliationColors = campaign.AffiliationColors,
            PawnStatuses = campaign.PawnStatuses.Where(s => s.Name == CampaignPresets.NoStatus)
                .Append(new PawnStatus(Red.Name, Red.R, Red.G, Red.B, thick))
                .Append(new PawnStatus(Green.Name, Green.R, Green.G, Green.B, thick)).ToList(),
        };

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
        // a hidden door into the hidden south hall: players never see it (reveal page)
        doc.Doors[EdgeKey.Normalize(new CellKey(10, 4), Side.South)].DmOnly = true;

        foreach (var c in new[] { (1, 2), (2, 2), (1, 3), (2, 3) })
            doc.Stairs[new CellKey(c.Item1, c.Item2)] = new Stair { Direction = StairDirection.Down };

        doc.Labels.Add(new MapLabel { Cell = new CellKey(1, 0), W = 5, H = 1, Text = "guard room", DmOnly = false });

        // pawns: two heroes and two foes, red and green statuses
        var library = new PawnLibrary();
        PawnStatusEntry St(PawnStatus st, int turns) => new() { Name = st.Name, Turns = turns };
        void Pawn(string id, string name, string affiliation, int x, int y, params PawnStatusEntry[] st)
        {
            library.Pawns.Add(new PawnTemplate { Id = id, Name = name, Affiliation = affiliation });
            doc.Pawns[new CellKey(x, y)] = new Pawn
            {
                Cell = new CellKey(x, y), TemplateId = id, DmOnly = false,
                Statuses = st.ToList(),
            };
        }
        // the fighter's arcs are full (6 turns, permanent) so the status gap close-up shows even halves (user)
        Pawn("demo-fighter", "Fighter", "Player", 3, 7, St(Red, MapCanvas.ArcFullTurns), St(Green, -1));
        // the cleric has a short timed status: "hover only" visibly hides its timer, and its arc shows the shrink
        Pawn("demo-cleric", "Cleric", "Player", 4, 7, St(Green, 1));
        Pawn("demo-orc", "Orc", "Enemy", 9, 7, St(Green, 2)); // green: red would vanish on a red pawn
        Pawn("demo-goblin", "Goblin", "Enemy", 10, 6);

        // the hall and east room are revealed, the south hall is not
        foreach (var c in doc.Cells.Where(c => c.Y <= 4)) doc.Revealed.Add(c);
        return (doc, library, presets);
    }
}
