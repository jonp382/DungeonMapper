using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DungeonMapper.Models;

/// A configurable door category: a name shown in the dropdown and an RGB color.
public sealed class DoorType
{
    [JsonPropertyName("name")] public string Name { get; set; } = "standard";
    [JsonPropertyName("r")] public int R { get; set; } = 245;
    [JsonPropertyName("g")] public int G { get; set; } = 220;
    [JsonPropertyName("b")] public int B { get; set; } = 60;
    /// sight passes a closed door of this type (a portcullis, bars). the sight
    /// tool counts it as one thing in the way, like a pawn. additive
    [JsonPropertyName("see_through")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SeeThrough { get; set; }

    public DoorType() { }
    public DoorType(string name, int r, int g, int b) { Name = name; R = r; G = g; B = b; }
}

/// A pawn status style: a name shown in the dropdown, an outer-border RGB color,
/// and a border thickness. "none" = no status border. Statuses are addable via the
/// UI like door types, so new effects (paralyzed, fear, ...) can be created.
public sealed class PawnStatus
{
    [JsonPropertyName("name")] public string Name { get; set; } = "none";
    [JsonPropertyName("r")] public int R { get; set; } = 255;
    [JsonPropertyName("g")] public int G { get; set; } = 255;
    [JsonPropertyName("b")] public int B { get; set; } = 255;
    [JsonPropertyName("thickness")] public int Thickness { get; set; } = 0;
    // turn tracking: the turns this status lasts when ticked on a pawn, -1 =
    // permanent (the turns box in the pawn view starts at this)
    [JsonPropertyName("turns")] public int DefaultTurns { get; set; } = -1;
    // numbered (user, Dec 16): on a pawn it has a number too, like
    // "frightened 2". NumberDrops: the number goes down by one at the end of
    // each of the pawn's turns (the turn counting addon), the status goes at 0
    [JsonPropertyName("numbered")] public bool Numbered { get; set; }
    [JsonPropertyName("number_drops")] public bool NumberDrops { get; set; }

    public PawnStatus() { }
    public PawnStatus(string name, int r, int g, int b, int thickness)
    { Name = name; R = r; G = g; B = b; Thickness = thickness; }
}

/// A reusable pawn template in the project's library. Identified by a
/// stable Id; map pawns reference it by Id (hard reference). Colors inherit from
/// the affiliation unless ColorOverride is on. Extra fields can be added over time.
public sealed class PawnTemplate
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("affiliation")] public string Affiliation { get; set; } = "Neutral";
    [JsonPropertyName("color_override")] public bool ColorOverride { get; set; } = false;
    [JsonPropertyName("inner_r")] public int InnerR { get; set; }
    [JsonPropertyName("inner_g")] public int InnerG { get; set; }
    [JsonPropertyName("inner_b")] public int InnerB { get; set; }
    [JsonPropertyName("outer_r")] public int OuterR { get; set; }
    [JsonPropertyName("outer_g")] public int OuterG { get; set; }
    [JsonPropertyName("outer_b")] public int OuterB { get; set; }
    // pawn types have no status (Nov 26): each placed pawn has its own. older
    // files carried a default status here that placed pawns inherited; it is
    // read only to hand it to those pawns (PawnLibrary.AdoptLegacyStatuses),
    // never written
    [JsonPropertyName("status")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LegacyStatus { get; set; }
    // optional image for unique pawns: base64 bytes carried on the template, so
    // the image travels inside the project file and import/export files. When
    // set, the image replaces the two-tone circles entirely, drawn square
    // (center-cropped) to fit the cell. ImageExt is the original extension
    // (".png"/".jpg"), kept for decoding and re-export.
    [JsonPropertyName("image_b64")] public string ImageB64 { get; set; } = "";
    [JsonPropertyName("image_ext")] public string ImageExt { get; set; } = "";
    // starred in the pawn panel: favorites get their own group at the top
    [JsonPropertyName("favorite")] public bool Favorite { get; set; }
    // a hero is one of a kind across the campaign: placing it again moves the
    // existing copy instead of adding a second one
    [JsonPropertyName("hero")] public bool Hero { get; set; }
    // the player who plays this Player pawn (the name they joined with):
    // they claim it when they join, the DM can change it. null = nobody yet
    [JsonPropertyName("played_by")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PlayedBy { get; set; }

    /// Affiliation default colors: outer bright, inner dark accent.
    public static ((int r, int g, int b) outer, (int r, int g, int b) inner) AffiliationColors(string aff) => aff switch
    {
        "Player"  => ((60, 120, 220), (30, 60, 160)),   // blue outer, dark blue inner
        "Ally"    => ((120, 220, 120), (30, 120, 40)),  // light green outer, dark green inner
        "Enemy"   => ((220, 120, 120), (120, 30, 30)),  // light red outer, dark red inner
        _ => ((230, 190, 90), (150, 110, 40)),          // yellow/orange outer, darker inner
    };

    /// Normalizes legacy affiliation names (Friendly->Ally, Hostile->Enemy).
    public static string NormalizeAffiliation(string a) => a switch
    {
        "Friendly" => "Ally",
        "Hostile" => "Enemy",
        _ => a,
    };

    public void ApplyAffiliationDefaults()
    {
        var (o, i) = AffiliationColors(NormalizeAffiliation(Affiliation));
        OuterR = o.r; OuterG = o.g; OuterB = o.b;
        InnerR = i.r; InnerG = i.g; InnerB = i.b;
    }

    /// Effective colors for rendering: when ColorOverride is off, resolve from the
    /// campaign's affiliation color table so editing an affiliation propagates to
    /// every inheriting template at render time. When on, use the template's own
    /// stored colors.
    public ((int r, int g, int b) outer, (int r, int g, int b) inner) Effective(CampaignPresets s)
    {
        if (!ColorOverride)
        {
            var ac = s.FindAffiliationColor(Affiliation);
            return ((ac.OuterR, ac.OuterG, ac.OuterB), (ac.InnerR, ac.InnerG, ac.InnerB));
        }
        return ((OuterR, OuterG, OuterB), (InnerR, InnerG, InnerB));
    }
}

/// Affiliation coloring of a campaign: outer + inner color per affiliation name.
/// Configurable in the pawn management menu; templates inherit these unless
/// they have ColorOverride on.
public sealed class AffiliationColor
{
    [JsonPropertyName("name")] public string Name { get; set; } = "Neutral";
    [JsonPropertyName("outer_r")] public int OuterR { get; set; }
    [JsonPropertyName("outer_g")] public int OuterG { get; set; }
    [JsonPropertyName("outer_b")] public int OuterB { get; set; }
    [JsonPropertyName("inner_r")] public int InnerR { get; set; }
    [JsonPropertyName("inner_g")] public int InnerG { get; set; }
    [JsonPropertyName("inner_b")] public int InnerB { get; set; }

    public AffiliationColor() { }
    public AffiliationColor(string name, (int r, int g, int b) outer, (int r, int g, int b) inner)
    {
        Name = name; OuterR = outer.r; OuterG = outer.g; OuterB = outer.b;
        InnerR = inner.r; InnerG = inner.g; InnerB = inner.b;
    }
}

/// App-wide settings: grid draw spacing, colors, tool hotkeys, default label
/// text. Persisted to settings.json next to the app. Door presets, pawn
/// statuses and affiliation colors belong to the campaign (CampaignPresets).
public sealed class AppSettings
{
    // Grid is always 5ft (1 cell). This is how many cells between drawn grid
    // lines: 1 = every 5ft, 2 = every 10ft, etc. This is the MAJOR spacing.
    [JsonPropertyName("grid_draw_spacing")] public int GridDrawSpacing { get; set; } = 1;

    // Gridline colors. Major lines sit at the GridDrawSpacing boundaries; minor
    // lines sit at every 5ft cell edge (system default). At 1x spacing (sp==1)
    // major and minor coincide, so only major is drawn. Defaults: major dark grey,
    // minor lighter grey, both visible against the flooring fill.
    [JsonPropertyName("major_grid_r")] public int MajorGridR { get; set; } = 30;
    [JsonPropertyName("major_grid_g")] public int MajorGridG { get; set; } = 30;
    [JsonPropertyName("major_grid_b")] public int MajorGridB { get; set; } = 35;
    [JsonPropertyName("minor_grid_r")] public int MinorGridR { get; set; } = 90;
    [JsonPropertyName("minor_grid_g")] public int MinorGridG { get; set; } = 90;
    [JsonPropertyName("minor_grid_b")] public int MinorGridB { get; set; } = 100;
    // Toggle: when false, minor gridlines (every 5ft edge) are not drawn at all,
    // so at spacing 2 you can show only the 10ft major lines.
    [JsonPropertyName("show_minor_grid")] public bool ShowMinorGrid { get; set; } = true;
    // the tool bar along the top (user, Dec 5): button size (icons scale
    // with it) and the bar's height, which grows to fit the buttons
    [JsonPropertyName("toolbar_button_size")] public int ToolbarButtonSize { get; set; } = 38;
    public const int MinToolbarButtonSize = 24, MaxToolbarButtonSize = 64;
    [JsonPropertyName("toolbar_height")] public int ToolbarHeight { get; set; } = 48;
    public const int MinToolbarHeight = 24, MaxToolbarHeight = 120;
    // during combat, a glow behind each pawn not ticked as gone this round
    // (user, Dec 5). DM only
    // the toolbar's map building tools folded away (during play)
    [JsonPropertyName("build_tools_folded")] public bool BuildToolsFolded { get; set; }
    // opacity of the major and minor lines drawn inside floored regions, in
    // percent. 0 hides them, 100 is the full line color.
    [JsonPropertyName("floor_grid_opacity")] public int FloorGridOpacity { get; set; } = 100;
    // empty space outside rooms shows a dot on each grid vertex instead of
    // lines. one color for both, major dots are drawn a little bigger.
    // the dots can be switched off (user, Dec 18): empty space is then plain
    [JsonPropertyName("show_grid_dots")] public bool ShowGridDots { get; set; } = true;
    [JsonPropertyName("grid_dot_r")] public int GridDotR { get; set; } = 105;
    [JsonPropertyName("grid_dot_g")] public int GridDotG { get; set; } = 105;
    [JsonPropertyName("grid_dot_b")] public int GridDotB { get; set; } = 115;

    // Canvas element colors (settings menu). Defaults match the original hardcoded
    // brushes in MapCanvas. The old static GridLine/FaintGridLine brushes were dead
    // code (grid rendering uses the MajorGrid/MinorGrid settings colors), removed.
    [JsonPropertyName("background_r")] public int BackgroundR { get; set; } = 20;
    [JsonPropertyName("background_g")] public int BackgroundG { get; set; } = 20;
    [JsonPropertyName("background_b")] public int BackgroundB { get; set; } = 25;
    [JsonPropertyName("cell_fill_r")] public int CellFillR { get; set; } = 60;
    [JsonPropertyName("cell_fill_g")] public int CellFillG { get; set; } = 75;
    [JsonPropertyName("cell_fill_b")] public int CellFillB { get; set; } = 105;
    [JsonPropertyName("wall_r")] public int WallR { get; set; } = 235;
    [JsonPropertyName("wall_g")] public int WallG { get; set; } = 235;
    [JsonPropertyName("wall_b")] public int WallB { get; set; } = 240;
    // wall line thickness in screen pixels, the same for every wall. render only,
    // walls do not store it.
    [JsonPropertyName("wall_thickness")] public int WallThickness { get; set; } = 3;
    public const int MinWallThickness = 1, MaxWallThickness = 20;
    // a soft shadow on the floor along every wall, so rooms read as sunk
    // below the walls (user, Dec 5). percent 0 to 100, 0 is off
    [JsonPropertyName("wall_shadow")] public int WallShadow { get; set; } = 30;
    public const int MaxWallShadow = 100;
    // extra wall cleared past each end of a door glyph, in percent of a cell
    // edge (0 to 50, 50 = half a wall length). shows floor color so rooms read
    // as connected. 0 = the gap is just the glyph.
    [JsonPropertyName("door_wall_gap")] public int DoorWallGap { get; set; } = 0;
    public const int MaxDoorWallGap = 50;
    // gap between the status arcs on a pawn's ring, degrees (0 to 30). shrunk
    // when there are too many statuses for it to fit
    [JsonPropertyName("pawn_status_gap")] public int PawnStatusGap { get; set; } = 8;
    public const int MaxPawnStatusGap = 30;
    // status turn timers: a circle with the turns left beside each status on
    // a pawn (zoomed in near max only), on every pawn or only the one under
    // the cursor (user: hover replaced the old on/off). permanent ones show ∞
    // or nothing
    [JsonPropertyName("status_timers_hover")] public bool StatusTimersOnHover { get; set; }
    [JsonPropertyName("show_permanent_timers")] public bool ShowPermanentTimers { get; set; } = true;
    // how far out a timer sits, percent: 0 = centered on the ring, 50 = just
    // touching it from outside, 100 = a timer's radius clear of it (linear)
    [JsonPropertyName("timer_distance")] public int TimerDistance { get; set; } = 50;
    public const int MaxTimerDistance = 100;
    public const int MaxGridSpacing = 100, MaxAutosaveMinutes = 999, MaxFloorGridOpacity = 100;
    // single stair color: all stairs (up/down/left/right) render in this color.
    // directional coloring was removed; default is the old down-stair orange.
    [JsonPropertyName("stair_color_r")] public int StairColorR { get; set; } = 230;
    [JsonPropertyName("stair_color_g")] public int StairColorG { get; set; } = 160;
    [JsonPropertyName("stair_color_b")] public int StairColorB { get; set; } = 80;
    [JsonPropertyName("label_r")] public int LabelR { get; set; } = 250;
    [JsonPropertyName("label_g")] public int LabelG { get; set; } = 250;
    [JsonPropertyName("label_b")] public int LabelB { get; set; } = 250;
    // measure tool (range finder): line, circle and readout color, and how
    // strongly the cells caught by a radius are shaded (percent, 0 to 100)
    [JsonPropertyName("measure_r")] public int MeasureR { get; set; } = 255;
    [JsonPropertyName("measure_g")] public int MeasureG { get; set; } = 200;
    [JsonPropertyName("measure_b")] public int MeasureB { get; set; } = 40;
    [JsonPropertyName("measure_shade_opacity")] public int MeasureShadeOpacity { get; set; } = 35;
    public const int MaxMeasureShadeOpacity = 100;

    // grid tool (picture maps): the cell lines over the picture and the
    // calibration box (user, Dec 7)
    [JsonPropertyName("grid_tool_r")] public int GridToolR { get; set; } = 255;
    [JsonPropertyName("grid_tool_g")] public int GridToolG { get; set; } = 204;
    [JsonPropertyName("grid_tool_b")] public int GridToolB { get; set; } = 51;
    [JsonPropertyName("grid_tool_opacity")] public int GridToolOpacity { get; set; } = 60;
    public const int MaxGridToolOpacity = 100;
    [JsonPropertyName("grid_box_r")] public int GridBoxR { get; set; } = 255;
    [JsonPropertyName("grid_box_g")] public int GridBoxG { get; set; } = 204;
    [JsonPropertyName("grid_box_b")] public int GridBoxB { get; set; } = 51;
    // the dim over hidden floor in the reveal tool (percent, 0 to 100), and the
    // dim color, which the sight tool uses too. json keys kept from the fog tool
    [JsonPropertyName("fog_r")] public int DimR { get; set; } = 0;
    [JsonPropertyName("fog_g")] public int DimG { get; set; } = 0;
    [JsonPropertyName("fog_b")] public int DimB { get; set; } = 0;
    [JsonPropertyName("fog_opacity")] public int DimOpacity { get; set; } = 30;
    public const int MaxDimOpacity = 100;
    // fade in (MapCanvas.Fade): newly revealed cells in the players' view and
    // doors changing state fade instead of popping, over this many milliseconds
    [JsonPropertyName("reveal_fade")] public bool RevealFade { get; set; } = true;
    [JsonPropertyName("reveal_fade_ms")] public int RevealFadeMs { get; set; } = 400;
    public const int MinRevealFadeMs = 50, MaxRevealFadeMs = 3000;
    // the items of an area the reveal tool reveals or hides (reveal overhaul):
    // ask with the item picker, always change them too, or leave them
    public const string RevealItemsAsk = "ask", RevealItemsAlways = "always", RevealItemsNever = "never";
    [JsonPropertyName("reveal_items_with_area")] public string RevealItemsWithArea { get; set; } = RevealItemsAsk;
    // sight tool: the tint colors (clear, behind one pawn, behind two or
    // more), how see-through the tint is and how dim everything outside the
    // visible region is (percent, 0 to 100; the dim uses the dim color)
    [JsonPropertyName("sight_clear_r")] public int SightClearR { get; set; } = 60;
    [JsonPropertyName("sight_clear_g")] public int SightClearG { get; set; } = 200;
    [JsonPropertyName("sight_clear_b")] public int SightClearB { get; set; } = 90;
    [JsonPropertyName("sight_one_r")] public int SightOneR { get; set; } = 255;
    [JsonPropertyName("sight_one_g")] public int SightOneG { get; set; } = 150;
    [JsonPropertyName("sight_one_b")] public int SightOneB { get; set; } = 40;
    [JsonPropertyName("sight_two_r")] public int SightTwoR { get; set; } = 230;
    [JsonPropertyName("sight_two_g")] public int SightTwoG { get; set; } = 50;
    [JsonPropertyName("sight_two_b")] public int SightTwoB { get; set; } = 50;
    [JsonPropertyName("sight_opacity")] public int SightOpacity { get; set; } = 30;
    public const int MaxSightOpacity = 100;
    [JsonPropertyName("sight_dim")] public int SightDim { get; set; } = 40;
    public const int MaxSightDim = 100;
    // inches of wall removed on each side of an open door for the sight tool,
    // so pawns can peek around corners. stops at the wall's end
    [JsonPropertyName("sight_door_padding_in")] public int SightDoorPadding { get; set; } = 0;
    public const int MaxSightDoorPadding = 100;
    // route preview while dragging a pawn (Agent.md "Route Design"): on or
    // off, whether pawns passed turn it orange, Pathfinder's 5 / 10
    // diagonals (off: every diagonal 5 ft), and its colors (clear, past a
    // closed door or pawn, past a locked door; the sight tool's colors)
    [JsonPropertyName("route_on")] public bool RouteOn { get; set; } = true;
    [JsonPropertyName("route_pawns")] public bool RoutePawns { get; set; } = true;
    [JsonPropertyName("route_pathfinder_diagonals")] public bool RoutePathfinderDiagonals { get; set; }
    [JsonPropertyName("route_clear_r")] public int RouteClearR { get; set; } = 60;
    [JsonPropertyName("route_clear_g")] public int RouteClearG { get; set; } = 200;
    [JsonPropertyName("route_clear_b")] public int RouteClearB { get; set; } = 90;
    [JsonPropertyName("route_closed_r")] public int RouteClosedR { get; set; } = 255;
    [JsonPropertyName("route_closed_g")] public int RouteClosedG { get; set; } = 150;
    [JsonPropertyName("route_closed_b")] public int RouteClosedB { get; set; } = 40;
    [JsonPropertyName("route_locked_r")] public int RouteLockedR { get; set; } = 230;
    [JsonPropertyName("route_locked_g")] public int RouteLockedG { get; set; } = 50;
    [JsonPropertyName("route_locked_b")] public int RouteLockedB { get; set; } = 50;

    // Autosave interval in minutes; 0 = autosave off. Writes to
    // maps/autosaves/ with a standardized name (index + datetime stamp).
    [JsonPropertyName("autosave_minutes")] public int AutosaveMinutes { get; set; } = 0;
    // how many autosaves to keep; older ones are deleted after each autosave
    // and at start (user, Dec 8: each holds a full copy of the campaign's
    // pictures). 0 = keep them all. Only ever touches maps/autosaves/autosave_*
    [JsonPropertyName("autosave_keep")] public int AutosaveKeep { get; set; } = 20;
    public const int MaxAutosaveKeep = 999;
    // campaign undo: how much memory the timeline may hold (oldest steps go
    // first), and how old a step is before undo or redo asks (0 = never)
    [JsonPropertyName("undo_memory_mb")] public int UndoMemoryMb { get; set; } = 250;
    public const int MinUndoMemoryMb = 10, MaxUndoMemoryMb = 4000;
    [JsonPropertyName("undo_ask_minutes")] public int UndoAskMinutes { get; set; } = 10;
    public const int MaxUndoAskMinutes = 999;

    // the image tool's folder (Models/MapImages.cs), usually a shared drive.
    // per machine: a settings import keeps this machine's folder
    [JsonPropertyName("images_folder")] public string ImagesFolder { get; set; } = "";

    // the last session this machine joined, prefilled in the join window.
    // per machine like the images folder: a settings import keeps these
    // draw with the CPU instead of the graphics card, for a machine where the
    // GPU renderer fails (the map going blank when other programs fill its
    // memory). read once at startup (Program.Main), so a change needs a
    // restart. belongs to this machine: not exported, kept on import
    [JsonPropertyName("cpu_renderer")] public bool CpuRenderer { get; set; } = false;
    // ask GitHub for the latest release on startup (Views/MainWindow.Updates.cs)
    [JsonPropertyName("check_updates_on_start")] public bool CheckUpdatesOnStart { get; set; } = true;
    // read the addon list on startup and mention updates for installed addons
    // (Views/MainWindow.AddonBrowser.cs); nothing is installed without a click
    [JsonPropertyName("check_addon_updates_on_start")] public bool CheckAddonUpdatesOnStart { get; set; } = true;
    // where addons' toasts stack over the map (settings > plugins; user: top
    // left, top center has the initiative strip). one of ToastPositions
    [JsonPropertyName("addon_toast_position")] public string AddonToastPosition { get; set; } = "top left";
    public static readonly string[] ToastPositions = { "top left", "top center", "top right", "bottom left", "bottom center", "bottom right" };
    [JsonPropertyName("join_name")] public string JoinName { get; set; } = "";
    [JsonPropertyName("join_address")] public string JoinAddress { get; set; } = "";
    [JsonPropertyName("join_port")] public int JoinPort { get; set; } = 0;
    [JsonPropertyName("join_code")] public string JoinCode { get; set; } = "";
    // File > Load Last Campaign: the campaign file last opened or saved. not
    // in the settings menu. belongs to this machine: not exported, kept on import
    [JsonPropertyName("last_campaign")] public string LastCampaign { get; set; } = "";
    // plugins switched off in settings > plugins, by id (a plugin found is on
    // unless listed). this machine only, like last_campaign
    [JsonPropertyName("plugins_off")] public List<string> PluginsOff { get; set; } = new();
    // each addon's own settings (its settings category), by plugin id, only
    // those changed from the addon's default. exported with the rest
    [JsonPropertyName("plugin_settings")] public Dictionary<string, System.Text.Json.Nodes.JsonObject> PluginSettings { get; set; } = new();
    // the floating settings panel's place and size over the map, -1 = not
    // moved yet (centered, 540 x 540). this machine only, like last_campaign
    [JsonPropertyName("settings_panel_x")] public double SettingsPanelX { get; set; } = -1;
    [JsonPropertyName("settings_panel_y")] public double SettingsPanelY { get; set; } = -1;
    [JsonPropertyName("settings_panel_w")] public double SettingsPanelW { get; set; } = -1;
    [JsonPropertyName("settings_panel_h")] public double SettingsPanelH { get; set; } = -1;

    // Tool hotkeys, keyed by ToolMode name, value = Key enum name (e.g. "R").
    // FitHotkey is the one non tool entry (zoom to fit).
    public const string FitHotkey = "Fit";
    // also not a tool: deploys the last formation used (Models/Formations.cs)
    public const string FormationHotkey = "Formation";
    // not a tool: ping the cell under the cursor (multiplayer). backslash by default
    public const string PingHotkey = "Ping";

    /// keys a hotkey may use besides the letters a to z, with how they show
    /// (one name per key: some Avalonia keys have alias names)
    public static readonly (string name, string label)[] ExtraHotkeys =
    [
        ("OemPipe", "\\"), ("OemBackslash", "\\ (iso)"), ("OemOpenBrackets", "["), ("OemCloseBrackets", "]"),
        ("OemSemicolon", ";"), ("OemQuotes", "'"), ("OemComma", ","), ("OemPeriod", "."), ("OemQuestion", "/"),
        ("OemTilde", "`"), ("OemMinus", "-"), ("OemPlus", "="),
        ("D0", "0"), ("D1", "1"), ("D2", "2"), ("D3", "3"), ("D4", "4"), ("D5", "5"), ("D6", "6"), ("D7", "7"), ("D8", "8"), ("D9", "9"),
    ];

    /// the stored name for a pressed key, null when it can not be a hotkey
    public static string? HotkeyNameOf(Avalonia.Input.Key k)
    {
        if (k is >= Avalonia.Input.Key.A and <= Avalonia.Input.Key.Z) return k.ToString();
        foreach (var (name, _) in ExtraHotkeys)
            if (Enum.TryParse<Avalonia.Input.Key>(name, out var e) && e == k) return name;
        return null;
    }

    /// a stored hotkey as it shows in menus and tooltips
    public static string HotkeyLabel(string stored)
    {
        foreach (var (name, label) in ExtraHotkeys) if (name == stored) return label;
        return stored;
    }

    public static bool HotkeyValid(string v) =>
        (v.Length == 1 && char.IsAsciiLetter(v[0])) || ExtraHotkeys.Any(x => x.name == v);
    [JsonPropertyName("tool_hotkeys")] public Dictionary<string, string> ToolHotkeys { get; set; } = new();
    /// tools (ToolMode names) left out of the toolbar while a picture map is
    /// open (user, Dec 8). empty = every tool. Select can not be left out
    [JsonPropertyName("picture_map_hidden_tools")] public List<string> PictureMapHiddenTools { get; set; } = new();

    // New labels start with this text so a placed label is visible (item 1).
    [JsonPropertyName("default_label_text")] public string DefaultLabelText { get; set; } = "label";

    // pawn panel: draw each pawn's name in a pill under it on the map
    [JsonPropertyName("show_pawn_names")] public bool ShowPawnNames { get; set; } = false;

    public static AppSettings Default()
    {
        var s = new AppSettings();
        s.ToolHotkeys = new Dictionary<string, string>
        {
            ["Select"] = "S",
            ["Room"] = "R",
            ["Floor"] = "F",
            ["Wall"] = "W",
            ["Door"] = "D",
            ["Stair"] = "T",
            ["Label"] = "L",
            ["Erase"] = "E",
            ["Pawn"] = "P",
            ["Polygon"] = "N",
            ["Object"] = "O",
            ["Image"] = "B",
            // not a tool: zoom to fit. same table so it gets the hotkeys menu row
            ["Measure"] = "G",
            ["Sight"] = "K",
            ["Reveal"] = "H",
            // used once or twice per picture map: no default (user, Dec 7)
            ["Grid"] = "",
            [FitHotkey] = "Z",
            [FormationHotkey] = "I",
            [PingHotkey] = "OemPipe",
        };
        return s;
    }

    public string SettingsPath()
    {
        // settings live in a settings/ subfolder next to the exe.
        var dir = System.IO.Path.Combine(AppContext.BaseDirectory, "settings");
        return System.IO.Path.Combine(dir, "settings.json");
    }

    public void Save()
    {
        var path = SettingsPath();
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, ToJson());
    }

    public string ToJson() => JsonSerializer.Serialize(this, DmJson.Default.AppSettings);

    public static AppSettings Load()
    {
        var path = new AppSettings().SettingsPath();
        // one-time migration: a settings.json at the exe root (pre-subfolder
        // layout) is moved into settings/ so existing settings survive.
        var legacy = System.IO.Path.Combine(AppContext.BaseDirectory, "settings.json");
        if (!System.IO.File.Exists(path) && System.IO.File.Exists(legacy))
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            System.IO.File.Move(legacy, path);
        }
        if (!System.IO.File.Exists(path)) return Default();
        try { return Parse(System.IO.File.ReadAllText(path)) ?? Default(); }
        catch { return Default(); }
    }

    // the door presets, pawn statuses and affiliation colors an older
    // settings.json still holds, from before they moved into the campaign.
    // null when it has none of them.
    public static PresetsWire? LegacyPresets()
    {
        try
        {
            var path = new AppSettings().SettingsPath();
            if (!System.IO.File.Exists(path)) return null;
            var w = CampaignPresets.ReadWire(System.IO.File.ReadAllText(path));
            if (w.DoorTypes is null && w.PawnStatuses is null && w.AffiliationColors is null) return null;
            w.Kind = null;
            return w;
        }
        catch { return null; }
    }

    // reads settings json and fills in anything an older or hand edited file
    // is missing. returns null when the json is not a settings file at all
    // (no settings keys at its top level), so a map or campaign file picked
    // by mistake is refused instead of loading as all defaults. throws on
    // json that does not parse.
    public static AppSettings? Parse(string json)
    {
        using (var doc = JsonDocument.Parse(json))
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var known = JsonKeys().ToHashSet();
            if (!doc.RootElement.EnumerateObject().Any(p => known.Contains(p.Name))) return null;
        }
        var s = JsonSerializer.Deserialize(json, DmJson.Default.AppSettings);
        if (s is null) return null;
        if (s.ToolHotkeys.Count == 0) s.ToolHotkeys = Default().ToolHotkeys;
        // settings.json written before a hotkey existed: fill in missing keys
        foreach (var (k, v) in Default().ToolHotkeys)
            if (!s.ToolHotkeys.ContainsKey(k)) s.ToolHotkeys[k] = v;
        // and drop hotkeys of tools that are gone (the fog tool)
        var tools = Default().ToolHotkeys;
        foreach (var k in s.ToolHotkeys.Keys.Where(k => !tools.ContainsKey(k)).ToList()) s.ToolHotkeys.Remove(k);
        return s;
    }

    // ---- settings import/export ----
    // settings files are app wide. door presets, pawn statuses and affiliation
    // colors belong to the campaign, so they never go into or come out of one.
    // an older settings file still holding them is read, the lists ignored.
    public const string KindSettings = "settings";

    // every json key AppSettings writes, from the source generated metadata
    // (no reflection, survives trimming)
    private static IEnumerable<string> JsonKeys()
        => DmJson.Default.AppSettings.Properties.Select(p => p.Name);

    public string ExportJson()
    {
        var node = JsonSerializer.SerializeToNode(this, DmJson.Default.AppSettings)!.AsObject();
        var outNode = new System.Text.Json.Nodes.JsonObject { ["kind"] = KindSettings };
        foreach (var (k, v) in node.ToList())
        {
            node.Remove(k);
            // the last joined session (with its code) stays on this machine
            if (k.StartsWith("join_") || k == "cpu_renderer" || k == "last_campaign" || k == "plugins_off" || k.StartsWith("settings_panel_")) continue;
            outNode[k] = v;
        }
        return outNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    // reads a settings export. returns null when the file is not one: a
    // "kind" other than settings (campaign, map, ...), or no app wide setting
    // at its top level. throws on json that does not parse. numbers and
    // hotkeys a hand edited file could break are put back in range.
    public static AppSettings? ParseImport(string json)
    {
        using (var doc = JsonDocument.Parse(json))
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("kind", out var k)
                && !(k.ValueKind == JsonValueKind.String && string.Equals(k.GetString(), KindSettings, StringComparison.OrdinalIgnoreCase)))
                return null;
            var appWide = JsonKeys().ToHashSet();
            if (!root.EnumerateObject().Any(p => appWide.Contains(p.Name))) return null;
        }
        var s = Parse(json);
        if (s is null) return null;
        var defaults = Default();
        s.GridDrawSpacing = Math.Clamp(s.GridDrawSpacing, 1, MaxGridSpacing);
        s.WallThickness = Math.Clamp(s.WallThickness, MinWallThickness, MaxWallThickness);
        s.WallShadow = Math.Clamp(s.WallShadow, 0, MaxWallShadow);
        s.ToolbarButtonSize = Math.Clamp(s.ToolbarButtonSize, MinToolbarButtonSize, MaxToolbarButtonSize);
        s.ToolbarHeight = Math.Clamp(s.ToolbarHeight, MinToolbarHeight, MaxToolbarHeight);
        s.AutosaveMinutes = Math.Clamp(s.AutosaveMinutes, 0, MaxAutosaveMinutes);
        s.AutosaveKeep = Math.Clamp(s.AutosaveKeep, 0, MaxAutosaveKeep);
        s.UndoMemoryMb = Math.Clamp(s.UndoMemoryMb, MinUndoMemoryMb, MaxUndoMemoryMb);
        s.UndoAskMinutes = Math.Clamp(s.UndoAskMinutes, 0, MaxUndoAskMinutes);
        s.FloorGridOpacity = Math.Clamp(s.FloorGridOpacity, 0, MaxFloorGridOpacity);
        s.DoorWallGap = Math.Clamp(s.DoorWallGap, 0, MaxDoorWallGap);
        s.PawnStatusGap = Math.Clamp(s.PawnStatusGap, 0, MaxPawnStatusGap);
        s.TimerDistance = Math.Clamp(s.TimerDistance, 0, MaxTimerDistance);
        s.MeasureShadeOpacity = Math.Clamp(s.MeasureShadeOpacity, 0, MaxMeasureShadeOpacity);
        s.GridToolOpacity = Math.Clamp(s.GridToolOpacity, 0, MaxGridToolOpacity);
        s.DimOpacity = Math.Clamp(s.DimOpacity, 0, MaxDimOpacity);
        s.RevealFadeMs = Math.Clamp(s.RevealFadeMs, MinRevealFadeMs, MaxRevealFadeMs);
        if (s.RevealItemsWithArea is not (RevealItemsAsk or RevealItemsAlways or RevealItemsNever)) s.RevealItemsWithArea = RevealItemsAsk;
        s.SightOpacity = Math.Clamp(s.SightOpacity, 0, MaxSightOpacity);
        s.SightDim = Math.Clamp(s.SightDim, 0, MaxSightDim);
        s.SightDoorPadding = Math.Clamp(s.SightDoorPadding, 0, MaxSightDoorPadding);
        if (string.IsNullOrWhiteSpace(s.DefaultLabelText)) s.DefaultLabelText = defaults.DefaultLabelText;
        if (!ToastPositions.Contains(s.AddonToastPosition)) s.AddonToastPosition = defaults.AddonToastPosition;
        // hotkeys: only known tools, each a letter a to z or one of the
        // ExtraHotkeys (what the hotkeys menu allows); anything else falls
        // back to the default
        var keys = new Dictionary<string, string>();
        foreach (var (tool, def) in defaults.ToolHotkeys)
        {
            var v = s.ToolHotkeys.GetValueOrDefault(tool, "");
            keys[tool] = v.Length == 1 && char.IsAsciiLetter(v[0]) ? v.ToUpperInvariant() : HotkeyValid(v) ? v : def;
        }
        s.ToolHotkeys = keys;
        s.PictureMapHiddenTools = (s.PictureMapHiddenTools ?? new()).Where(t => t is not null && t != "Select" && Enum.TryParse<DungeonMapper.Controls.ToolMode>(t, out _)).Distinct().ToList();
        return s;
    }

    // takes the app wide values from an imported settings object. the app
    // keeps one AppSettings that the canvas and panels hold on to, so an
    // import copies into it instead of swapping it out.
    public void CopyAppWideFrom(AppSettings other)
    {
        var folder = ImagesFolder;
        var (jn, ja, jp, jc) = (JoinName, JoinAddress, JoinPort, JoinCode);
        var cpu = CpuRenderer;
        var last = LastCampaign;
        var pluginsOff = PluginsOff.ToList();
        var panel = (SettingsPanelX, SettingsPanelY, SettingsPanelW, SettingsPanelH);
        foreach (var p in DmJson.Default.AppSettings.Properties)
            if (p.Get is not null && p.Set is not null)
                p.Set(this, p.Get(other));
        ImagesFolder = folder;
        (JoinName, JoinAddress, JoinPort, JoinCode) = (jn, ja, jp, jc);
        CpuRenderer = cpu;
        LastCampaign = last;
        PluginsOff = pluginsOff;
        (SettingsPanelX, SettingsPanelY, SettingsPanelW, SettingsPanelH) = panel;
        ToolHotkeys = new Dictionary<string, string>(other.ToolHotkeys);
        PictureMapHiddenTools = other.PictureMapHiddenTools.ToList();
    }
}

/// The per-project pawn database, embedded in each project file.
/// A list of PawnTemplate entries. There is no global library: each project
/// file embeds its own library, and template edits persist with the project
/// file (Ctrl+S / autosave). Import/export files move libraries between projects.
public sealed class PawnLibrary
{
    [JsonPropertyName("pawns")] public List<PawnTemplate> Pawns { get; set; } = new();
    // saved formations of this campaign's pawns (Models/Formations.cs). they
    // travel in the campaign file, not in pawn library export files
    [JsonIgnore] public List<Formation> Formations { get; set; } = new();

    public PawnTemplate? Find(string id) => Pawns.Find(p => p.Id == id);

    /// Older files gave pawn types a default status that placed pawns without
    /// their own inherited. Each such pawn takes it as its own (the map looks
    /// the same), then every type's old status is dropped. Returns how many
    /// pawns took one.
    public int AdoptLegacyStatuses(IEnumerable<MapDocument> maps)
    {
        int n = 0;
        foreach (var doc in maps)
            foreach (var p in doc.Pawns.Values)
                if (p.Statuses.Count == 0 && Find(p.TemplateId)?.LegacyStatus is { Length: > 0 } st && st != CampaignPresets.NoStatus)
                {
                    p.Statuses.Add(new PawnStatusEntry { Name = st });
                    n++;
                }
        foreach (var t in Pawns) t.LegacyStatus = null;
        return n;
    }

    /// Adds a template, assigning a fresh Id if it has none, and replacing any
    /// existing entry with the same Id.
    public void Add(PawnTemplate t)
    {
        if (string.IsNullOrEmpty(t.Id)) t.Id = NewId();
        var existing = Pawns.Find(p => p.Id == t.Id);
        if (existing is not null) Pawns[Pawns.IndexOf(existing)] = t;
        else Pawns.Add(t);
    }

    public void Remove(string id) => Pawns.RemoveAll(p => p.Id == id);

    /// Appends imported templates: entries whose id is free keep their id,
    /// entries colliding with the live library get a fresh id (the import
    /// becomes a new entry; existing references are untouched). Returns the
    /// id remap (old id -> new id) so the caller can re-point pawn references.
    public Dictionary<string, string> MergeAppend(List<PawnTemplate> templates)
    {
        var map = new Dictionary<string, string>();
        foreach (var t in templates)
        {
            string oldId = t.Id;
            string newId = (!string.IsNullOrEmpty(oldId) && Find(oldId) is null) ? oldId : NewId();
            t.Id = newId;
            Pawns.Add(t);
            if (!string.IsNullOrEmpty(oldId)) map[oldId] = newId;
        }
        BumpNextId();
        return map;
    }

    /// Map import: a template identical to one already in the library (same
    /// name, look, status and image) is reused instead of copied, so exporting
    /// a map and importing it back does not duplicate its pawns. Anything else
    /// is appended like MergeAppend. Returns the id remap.
    public Dictionary<string, string> MergeImport(List<PawnTemplate> templates)
    {
        var map = new Dictionary<string, string>();
        var fresh = new List<PawnTemplate>();
        foreach (var t in templates)
        {
            var same = Pawns.Find(p => SameLook(p, t));
            if (same is not null) { if (!string.IsNullOrEmpty(t.Id)) map[t.Id] = same.Id; }
            else fresh.Add(t);
        }
        foreach (var (k, v) in MergeAppend(fresh)) map[k] = v;
        return map;
    }

    /// How an incoming template compares to the library, for the import picker.
    public enum ImportKind { New, Have, NewLook }

    public ImportKind Classify(PawnTemplate t)
    {
        if (Pawns.Exists(p => SameLook(p, t))) return ImportKind.Have;
        if (Pawns.Exists(p => string.Equals(p.Name, t.Name, StringComparison.OrdinalIgnoreCase))) return ImportKind.NewLook;
        return ImportKind.New;
    }

    /// A copy of the chosen templates as their own library, for exporting a
    /// selection. Keeps library order.
    public PawnLibrary Subset(IEnumerable<string> ids)
    {
        var set = new HashSet<string>(ids);
        var lib = new PawnLibrary();
        foreach (var p in Pawns) if (set.Contains(p.Id)) lib.Pawns.Add(p);
        lib.BumpNextId();
        return lib;
    }

    /// Recently placed template ids, newest first. Session only, not saved.
    [JsonIgnore] public List<string> Recent { get; } = new();
    public const int RecentMax = 5;

    public void NoteRecent(string id)
    {
        Recent.Remove(id);
        Recent.Insert(0, id);
        if (Recent.Count > RecentMax) Recent.RemoveRange(RecentMax, Recent.Count - RecentMax);
    }

    private static bool SameLook(PawnTemplate a, PawnTemplate b) =>
        a.Name == b.Name && a.Affiliation == b.Affiliation && a.ColorOverride == b.ColorOverride
        && a.InnerR == b.InnerR && a.InnerG == b.InnerG && a.InnerB == b.InnerB
        && a.OuterR == b.OuterR && a.OuterG == b.OuterG && a.OuterB == b.OuterB
        && a.ImageB64 == b.ImageB64 && a.ImageExt == b.ImageExt;

    /// Overwrites: deletes every current template, then appends the imported
    /// ones (fresh ids for collisions, same rule as append). Pawns pointing at
    /// deleted templates become broken references (X render) - the user accepted
    /// this for overwrite mode.
    public Dictionary<string, string> MergeOverwrite(List<PawnTemplate> templates)
    {
        Pawns.Clear();
        return MergeAppend(templates);
    }

    /// Id counter for fresh ids. Not persisted to disk (the project file stores
    /// template DTOs, not the counter); BumpNextId keeps it ahead of embedded ids.
    [JsonPropertyName("next_id")] public int NextId { get; private set; } = 1;
    // New ids skip ids already in use: a library whose counter lags behind its
    // live ids (legacy file, manual adds) must never re-issue a live id.
    public string NewId()
    {
        string id;
        do { id = $"p{NextId++}"; } while (Find(id) is not null);
        return id;
    }

    /// Keeps the id counter ahead of every existing template id, so a
    /// legacy library (ids p1..pN, no counter field) never re-issues a live id.
    public void BumpNextId()
    {
        foreach (var p in Pawns)
            if (p.Id.StartsWith("p") && int.TryParse(p.Id[1..], out int n) && n >= NextId) NextId = n + 1;
    }
}
