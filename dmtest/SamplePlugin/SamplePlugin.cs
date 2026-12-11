using System.Text.Json.Nodes;
using DungeonMapper.Plugins;

namespace SamplePlugin;

/// starts with a status line built from .NET and Avalonia code the app itself
/// may never call (json nodes, regex, a colour parse), so a trimmed release
/// that dropped them fails to start it. throws on start when a throw-on-start
/// file is in its folder (tests)
public sealed class Sample : IPlugin
{
    public static int Starts, Stops;

    public void Start(IPluginHost host)
    {
        Starts++;
        // the tests check a plugin that throws: a throw-on-start file next to it
        var dir = Path.GetDirectoryName(typeof(Sample).Assembly.Location)!;
        if (File.Exists(Path.Combine(dir, "throw-on-start"))) throw new InvalidOperationException("sample was told to fail");
        var node = new JsonObject { ["n"] = new JsonArray(3, 1, 2) };
        var sorted = string.Join(",", node["n"]!.AsArray().Select(v => (int)v!).Order());
        var word = System.Text.RegularExpressions.Regex.Match("abc123", @"\d+").Value;
        var colour = Avalonia.Media.Color.Parse("#ff8000");
        host.Status($"sample started: {sorted} {word} {colour.R},{colour.G},{colour.B} on {host.AppVersion}");
    }

    public void Stop() => Stops++;
}
