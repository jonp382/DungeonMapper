using System;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DungeonMapper.Models;

/// what the latest release on GitHub is (Help > Check for updates and the
/// quiet check on startup). it only reads: it never downloads or installs
/// anything, and the link it gives is the release page, never a file (user,
/// Dec 3). see Agent.md "Update Check Design".
public static class UpdateCheck
{
    public const string Owner = "jonp382", Repo = "DungeonMapper";
    public const string LatestApi = $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest";

    /// what the latest release says, or why it could not be read
    public sealed record Latest(string Tag, string PageUrl, string Notes);

    // a release tag: v1.6.0, 1.6, v2.0.1.3
    private static readonly Regex TagShape = new(@"^v?\d+(\.\d+){0,3}$", RegexOptions.CultureInvariant);

    /// "v1.6.0", "v1.6.0+abc123", "1.6.0-beta" -> 1.6.0. null when it is not
    /// a version (a build without a tag says 1.0.0, which still parses)
    public static Version? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        int cut = s.IndexOfAny(['+', '-', ' ']);
        if (cut >= 0) s = s[..cut];
        if (!Version.TryParse(s.Contains('.') ? s : s + ".0", out var v)) return null;
        // 1.6 and 1.6.0 are the same release
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
    }

    /// true only when both parse and the release is newer than this app
    public static bool IsNewer(string? release, string? current) =>
        Parse(release) is { } r && Parse(current) is { } c && r > c;

    /// the release page for a tag, built here (not taken from the reply) so
    /// the button can only ever open this repo's release page. null for a tag
    /// that does not look like a version
    public static string? ReleasePage(string tag) =>
        TagShape.IsMatch(tag) ? $"https://github.com/{Owner}/{Repo}/releases/tag/{Uri.EscapeDataString(tag)}" : null;

    /// reads the API's reply. null when it has no usable tag
    public static Latest? ParseReply(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (!root.TryGetProperty("tag_name", out var t) || t.ValueKind != JsonValueKind.String) return null;
        var tag = t.GetString() ?? "";
        if (ReleasePage(tag) is not { } page) return null;
        string notes = root.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? "" : "";
        return new Latest(tag, page, notes.Trim());
    }

    /// asks GitHub for the latest release (not drafts or pre-releases). the
    /// request carries a generic user agent and nothing about the user or
    /// their campaign. throws on no connection, a timeout or a bad reply
    public static async Task<Latest> FetchAsync(CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        using var req = new HttpRequestMessage(HttpMethod.Get, LatestApi);
        req.Headers.UserAgent.ParseAdd("DungeonMapper-update-check");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var res = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.NotFound) throw new InvalidOperationException("no releases found");
        if ((int)res.StatusCode == 403 || (int)res.StatusCode == 429) throw new InvalidOperationException("GitHub is limiting checks right now, try again later");
        res.EnsureSuccessStatusCode();
        var json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseReply(json) ?? throw new InvalidOperationException("the latest release has no version tag");
    }
}
