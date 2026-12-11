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

/// how a status line reads (colour)
public enum StatusKind { Info, Success, Warning, Error }

/// what the app gives a plugin. grows with the contract's minor version
public interface IPluginHost
{
    /// the app's version (v1.6.4)
    string AppVersion { get; }

    /// a line in the status bar
    void Status(string text, StatusKind kind = StatusKind.Info);
}
