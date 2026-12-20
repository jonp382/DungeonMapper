using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using DungeonMapper.Models;

namespace DungeonMapper.PluginSupport;

/// the addon API's version (agent/plugins.md). an addon names the one it
/// was written for in its plugin.json ("api": "1.0"). the app runs addons
/// written for the same major and a minor up to its own: a new minor only
/// adds things
public static class AddonApi
{
    public const int Major = 1, Minor = 3;
    public static string Version => $"{Major}.{Minor}";
}

/// a pawn type of the campaign (the pawn library) as an addon sees it
/// a badge on a pawn: its text and "#rrggbb" color
public sealed record PawnBadge(string Text, string Color);

/// a map of the campaign as an addon sees it: its saved key, name, "drawn" or
/// "picture", and whether it is the open one
public sealed record MapInfo(string Id, string Name, string Kind, bool Open);

/// a door type of the campaign: its name, "#rrggbb" color, see through
public sealed record DoorTypeInfo(string Name, string Color, bool SeeThrough);

/// an object type of the campaign (the object library): its id and name
public sealed record ObjectTypeInfo(string Id, string Name);

public sealed record PawnTypeInfo(string Id, string Name, string Affiliation, bool Hero, string? PlayedBy = null);

/// a status preset as an addon sees and sets it: color "#rrggbb", ring
/// thickness, default turns (-1 permanent), numbered, number drops each turn
public sealed record StatusInfo(string Name, string Color, int Thickness, int Turns, bool Numbered, bool Drops);

/// a pawn on the open map as an addon sees it (a copy). Id stays the same
/// while the pawn is moved, swapped, rotated or undone; a copy gets a new one
public sealed record PawnInfo(
    string Id, int X, int Y, string TemplateId, string Name, string Affiliation,
    bool Hero, bool Hidden, IReadOnlyList<string> Statuses, IReadOnlyDictionary<string, int>? Numbers = null);

/// the pawn side of an addon's map edit: status turns, as part of the edit's
/// undo step (the combat addon ticks them on each pawn's turn)
public interface IPawnEdits
{
    /// counts the timed statuses of these pawns (by id) down by one; the ones
    /// reaching 0 wear off (floating text). returns (pawn id, status) gone
    List<(string pawn, string status)> Tick(IEnumerable<string> pawnIds);

    /// removes the timed statuses of these pawns (combat over)
    List<(string pawn, string status)> ClearTimed(IEnumerable<string> pawnIds);
}

/// what the app gives one addon. the Lua side (LuaAddon) is built on it; the
/// window implements it (MainWindow.Plugins.cs), tests and --check-plugins
/// have their own
public interface IPluginHost
{
    string AppVersion { get; }

    /// a line in the status bar
    void Status(string text, StatusKind kind = StatusKind.Info);

    /// false while joined as a player: the open map is the players' copy and
    /// EditMap does nothing
    bool IsDm { get; }

    string MapName { get; }

    /// the pawns on the open map (a player: the ones they can see)
    IReadOnlyList<PawnInfo> Pawns { get; }

    /// the open map to read (dm.map.read and its helpers), never changed
    /// through this: a player gets the players' copy the DM sent. null when none
    MapDocument? Map => null;
    /// the campaign's see-through door types and the sight door padding (cells)
    Func<string, bool>? SeeThrough => null;
    double DoorPad => 0;

    /// the campaign's maps in list order (a player: only the map they are shown)
    IReadOnlyList<MapInfo> Maps => Map is { } m ? [new MapInfo(m.Key, MapName, m.Backdrop is null ? "drawn" : "picture", true)] : [];

    /// a map by its key, to read (a player: only the shown map). null when none
    MapDocument? MapByKey(string key) => Map is { } m && m.Key == key ? m : null;

    /// the pawns on any of the campaign's maps, like Pawns
    IReadOnlyList<PawnInfo> PawnsOn(MapDocument doc) => ReferenceEquals(doc, Map) ? Pawns : [];

    /// BuildMap on the map with that key, open or not. false for a player or
    /// when there is no such map
    bool BuildOn(string key, string stepName, Action<MapBuilder> build) => false;

    /// adds an empty drawn map named name (made unique) as one undo step, without
    /// opening it: its key, or null for a player
    string? CreateMap(string name) => null;

    /// opens the map with that key, as picking it in the map list does. false
    /// for a player or when there is no such map
    bool OpenMap(string key) => false;

    /// a copy of this addon's data in the open map (empty when none). "pawns"
    /// holds data per pawn id, players only get entries for pawns they see;
    /// "dm" (in the data or a pawn's entry) never reaches players
    JsonObject MapData { get; }

    /// changes this addon's data in the open map as one undo step. change
    /// edits it in place, and may count down pawns' statuses through the
    /// IPawnEdits (same step); if it throws nothing changes. false for a player
    bool EditMap(string stepName, Action<JsonObject, IPawnEdits> change);

    /// builds on the open map as one undo step named stepName (dm.map.build):
    /// build changes it through the MapBuilder. if build throws, the map is
    /// put back as it was and nothing is recorded. false for a player
    bool BuildMap(string stepName, Action<MapBuilder> build) => false;

    /// a copy of this addon's data for the whole campaign (empty when none),
    /// saved in the campaign file. "characters" holds data per pawn type id;
    /// players only get the Player types' entries, and never "dm" (in the
    /// data or a character's entry)
    JsonObject CampaignData { get; }

    /// changes this addon's campaign data as one undo step, like EditMap.
    /// false for a player
    bool EditCampaign(string stepName, Action<JsonObject> change);

    /// the campaign's pawn types (a player: the ones they were sent)
    IReadOnlyList<PawnTypeInfo> PawnTypes { get; }

    /// the campaign's door types (a player: the ones they were sent)
    IReadOnlyList<DoorTypeInfo> DoorTypes => [];

    /// the campaign's object types (a player: the ones they were sent)
    IReadOnlyList<ObjectTypeInfo> ObjectTypes => [];

    /// adds a pawn type to the campaign as one undo step (a hired follower):
    /// its id, or null for a player
    string? AddPawnType(string name, string side, bool hero) => null;
    /// the DM gives a Player pawn type to a player (or the host: HostName, or
    /// nobody: null), one undo step. false for a player or no such type
    bool SetPlayedBy(string typeId, string? player) => false;

    // ---- host modes (the DM's app): the host plays their heroes, seeing the
    // map as a player, or is the DM ----
    /// the host's play view is on
    bool HostPlays => false;
    /// turns it on or off; false for a player
    bool SetHostPlays(bool on) => false;
    /// a new object type (the DM's), one undo step: its id, null for players
    string? AddObjectType(string name, string color, string border, bool caption) => null;
    /// the campaign's status presets (not "none")
    IReadOnlyList<StatusInfo> Statuses => Array.Empty<StatusInfo>();
    /// adds statuses or replaces the ones with the same name (capitals aside;
    /// the old name is kept, pawns refer to it), as one undo step. false for a player
    bool SetStatuses(IReadOnlyList<StatusInfo> list, string step) => false;
    /// floating text over a panel's piece with that key (or its title), queued
    void FloatPanelText(string panelKey, string text, string? color, string? anchor) { }
    /// combat text rising over a pawn on the open map; false when it is not there
    bool FloatPawnText(string pawnId, string text, string? color, double? seconds = null) => false;
    /// combat text rising over a cell of the open map
    bool FloatCellText(int x, int y, string text, string? color, double? seconds = null) => false;
    /// a toast in the stack over the map (settings > plugins says where): text
    /// in a box of that color with an ✕; it goes by itself after hideAfter
    /// seconds, or stays until closed when null
    void Toast(string text, string? color, double? hideAfter) { }

    /// asks the user for a text file (an open dialog with title and
    /// extensions like "json"); done gets its text and file name, or nulls
    /// when cancelled. the addon never sees the path
    void PickTextFile(string title, IReadOnlyList<string> extensions, Action<string?, string?> done);

    /// the open map changed (switched, loaded, edited, undone, a new copy from
    /// the DM). can come more often than the map really changes
    event Action? MapChanged;
    /// a pawn on the open map stands somewhere else than before (any move:
    /// a drag, a player, an addon, an undo): the pawn and where it came from
    event Action<PawnInfo, int, int>? PawnMoved { add { } remove { } }

    /// centers the map on a pawn (by id); false when it is not on the open map
    bool FindPawn(string pawnId);

    // ---- player -> DM: a player's addon sends an action, the DM's copy of
    // the same addon decides (agent/plugins.md) ----

    /// the player's name while joined, else ""
    string PlayerName { get; }

    /// a player: sends an action to the DM's copy of this addon. false when
    /// not joined (the DM's own addon just does it)
    bool SendToDm(string action, JsonObject data);

    /// the DM's side: set by the addon. (player, action, data) -> null when
    /// taken, else why not (told to that player)
    Func<string, string, JsonObject, string?>? PlayerActionHandler { get; set; }

    // ---- the schema UI (AddonUi.cs). everything an addon adds goes when it
    // is switched off ----

    /// adds, changes (same key) or with null removes a plugin bar button
    void SetBarButton(string key, BarButtonSpec? spec);

    /// adds, changes (same key) or with null removes a panel. a new panel is hidden
    void SetPanel(string key, PanelSpec? spec);
    void ShowPanel(string key, bool shown);
    bool PanelShown(string key);

    /// the addon's settings category (null removes it)
    void SetSettingsCategory(SettingsCategorySpec? spec);
    /// a setting's value, or its default
    JsonNode? GetSetting(string key);
    /// a setting changed in settings (key, new value)
    event Action<string, JsonNode?>? SettingChanged;

    /// the addon's section in the pawn menu (null removes it)
    void SetPawnSection(PawnSectionSpec? spec);

    /// a strip anchored under the toolbar (an initiative order). null removes
    void SetStrip(string key, List<UiNode>? content);
    void ShowStrip(string key, bool shown);
    bool StripShown(string key);

    /// glows behind pawns on this app's map (pawn id -> "#rrggbb"); replaces
    /// what this addon marked before. never saved or sent
    void SetPawnMarks(IReadOnlyDictionary<string, string> marks);

    /// a short text in a dark pill on the middle of pawns, in a color (the
    /// combat addon's health); replaces this addon's badges. never saved or sent
    void SetPawnBadges(IReadOnlyDictionary<string, PawnBadge> badges);

    /// a key (Avalonia key name: "N", "Space", "F5") pressed over the map runs
    /// it; null removes. false when it is not a key name
    bool SetHotkey(string id, string? key, Action? onPress);

    /// this addon counts status turns down: the app shows turns on statuses
    /// and their timers while one addon does
    void SetTimedStatuses(bool on);
}
