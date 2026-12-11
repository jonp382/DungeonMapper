using System.Text.Json.Nodes;

namespace DungeonMapper.Plugins;

/// the contract's version. a plugin names the one it was built for in its
/// plugin.json ("contract": "1.0"). the app loads plugins built for the same
/// major and a minor up to its own: a new minor only adds things
public static class Contract
{
    public const int Major = 1, Minor = 0;
    public static string Version => $"{Major}.{Minor}";
}

/// a plugin's entry point: one public class with a parameterless constructor
public interface IPlugin
{
    /// the plugin was switched on (at startup or from settings): register
    /// what it adds through host. everything registered there is removed by
    /// the app when the plugin is switched off
    void Start(IPluginHost host);

    /// the plugin is being switched off or the app is closing: let go of
    /// anything it holds outside the host (timers, files)
    void Stop();
}

/// a pawn on the open map, as a plugin sees it (a copy: changing it changes
/// nothing). Id stays the same while the pawn is moved, swapped, rotated or
/// undone; a copy of a pawn gets a new one
public sealed record PawnInfo(
    string Id, int X, int Y, string TemplateId, string Name, string Affiliation,
    bool Hero, bool Hidden, IReadOnlyList<string> Statuses);

/// how a status line reads (colour)
public enum StatusKind { Info, Success, Warning, Error }

/// what the app gives a plugin. grows with the contract's minor version
public interface IPluginHost
{
    /// the app's version (v1.6.4)
    string AppVersion { get; }

    /// a line in the status bar
    void Status(string text, StatusKind kind = StatusKind.Info);

    /// false while joined to a session as a player: the open map is then the
    /// players' copy the DM sends, and EditMap does nothing
    bool IsDm { get; }

    /// the open map's name
    string MapName { get; }

    /// the pawns on the open map (a player: the ones they can see)
    IReadOnlyList<PawnInfo> Pawns { get; }

    /// a copy of this plugin's data in the open map (empty when it has none).
    /// it is saved with the map and undone with it. two keys are special:
    /// "pawns" holds data per pawn id ({"a1b2...": {...}}), and players only
    /// get the entries of pawns they can see; "dm" (in the data, or in a
    /// pawn's entry) never reaches players
    JsonObject MapData { get; }

    /// changes this plugin's data in the open map as one undo step, named
    /// like the app's own steps ("Orc has gone"). change gets the data to
    /// edit in place. false (nothing changed) for a player
    bool EditMap(string stepName, Action<JsonObject> change);

    /// the open map changed: switched, loaded, edited, undone or redone, or
    /// (a player) a new copy came from the DM. it can come more often than
    /// the map really changes; read what you need again
    event Action? MapChanged;
}
