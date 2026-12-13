using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using DungeonMapper.Models;

namespace DungeonMapper.PluginSupport;

/// one version's changes, as the addon release workflow wrote them
public sealed record AddonChange(string Version, string Date, string Notes, IReadOnlyList<string> Commits);

/// one addon in the index: its newest released version
public sealed record AddonListing(
    string Id, string Name, string Version, string Description, string Author, string Api,
    IReadOnlyList<string> Requires, IReadOnlyList<string> Optional,
    string File, long Size, string Sha256, IReadOnlyList<AddonChange> Changes)
{
    /// the zip's address, built here from the file name (never taken from
    /// the index), so a download can only come from this repo's Addons release
    public string Url => AddonIndex.ReleaseBase + Uri.EscapeDataString(File);
}

/// the addon browser's side of the Addons release (tag addons-index, built
/// by .github/workflows/addon-release.yml): reading addons.json, downloading
/// a zip and putting it in the plugins folder. nothing here runs an addon
public static class AddonIndex
{
    public const string ReleaseBase = $"https://github.com/{UpdateCheck.Owner}/{UpdateCheck.Repo}/releases/download/addons-index/";
    public const string IndexUrl = ReleaseBase + "addons.json";

    /// the biggest index, zip and unzipped addon taken
    public const long MaxIndexBytes = 2 << 20, MaxZipBytes = 20 << 20, MaxUnzippedBytes = 50 << 20;
    public const int MaxZipEntries = 2000;

    // combat-v1.0.0.zip
    private static readonly Regex FileShape = new(@"^[a-z0-9][a-z0-9-]{0,39}-v[0-9][0-9A-Za-z.+-]{0,30}\.zip$", RegexOptions.CultureInvariant);
    private static readonly Regex Sha = new("^[0-9a-f]{64}$", RegexOptions.CultureInvariant);

    /// reads addons.json. listings that are malformed are left out, never
    /// guessed at. throws when the file is not an index at all
    public static List<AddonListing> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("addons", out var arr) || arr.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("not an addon index");
        var list = new List<AddonListing>();
        foreach (var e in arr.EnumerateArray())
            if (Listing(e) is { } l && !list.Any(x => x.Id == l.Id)) list.Add(l);
        return list.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static List<string> Strs(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : new();

    private static AddonListing? Listing(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        string id = Str(e, "id"), version = Str(e, "version"), file = Str(e, "file"), sha = Str(e, "sha256");
        if (!PluginManager.ValidId(id) || UpdateCheck.Parse(version) is null) return null;
        if (file != $"{id}-v{version}.zip" || !FileShape.IsMatch(file) || !Sha.IsMatch(sha)) return null;
        if (!e.TryGetProperty("size", out var s) || !s.TryGetInt64(out long size) || size <= 0 || size > MaxZipBytes) return null;
        var requires = Strs(e, "requires");
        var optional = Strs(e, "optional");
        if (requires.Concat(optional).Any(r => !PluginManager.ValidId(r) || r == id)) return null;
        var changes = new List<AddonChange>();
        if (e.TryGetProperty("changes", out var ch) && ch.ValueKind == JsonValueKind.Array)
            foreach (var c in ch.EnumerateArray())
                if (c.ValueKind == JsonValueKind.Object)
                    changes.Add(new AddonChange(Str(c, "version"), Str(c, "date"), Str(c, "notes").Trim(), Strs(c, "commits")));
        var name = Str(e, "name");
        return new AddonListing(id, name.Length > 0 ? name : id, version, Str(e, "description").Trim(), Str(e, "author"), Str(e, "api"),
            requires, optional, file, size, sha, changes);
    }

    /// true when the listing is newer than the version installed
    public static bool IsNewer(AddonListing l, string? installed) => UpdateCheck.IsNewer(l.Version, installed);

    /// what installing l also brings in: the addons it requires (and theirs)
    /// that are not installed, nearest first. missing: required ones the
    /// index does not have either
    public static (List<AddonListing> also, List<string> missing) Needs(AddonListing l, IReadOnlyList<AddonListing> index, Func<string, bool> installed)
    {
        var also = new List<AddonListing>();
        var missing = new List<string>();
        var seen = new HashSet<string> { l.Id };
        var todo = new Queue<string>(l.Requires);
        while (todo.Count > 0)
        {
            var id = todo.Dequeue();
            if (!seen.Add(id) || installed(id)) continue;
            if (index.FirstOrDefault(x => x.Id == id) is not { } d) { missing.Add(id); continue; }
            also.Add(d);
            foreach (var r in d.Requires) todo.Enqueue(r);
        }
        return (also, missing);
    }

    // ---- network ----

    private static HttpClient Client(int seconds)
    {
        // GitHub sends release files on from its own storage: redirects are followed
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(seconds) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DungeonMapper-addons");
        return http;
    }

    private static async Task<byte[]> Get(string url, long max, int seconds, CancellationToken ct)
    {
        using var http = Client(seconds);
        using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.NotFound) throw new InvalidOperationException("not found on GitHub");
        if ((int)res.StatusCode == 403 || (int)res.StatusCode == 429) throw new InvalidOperationException("GitHub is limiting downloads right now, try again later");
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength is long len && len > max) throw new InvalidDataException("the download is too big");
        await using var s = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > max) throw new InvalidDataException("the download is too big");
        }
        return ms.ToArray();
    }

    /// the index, as text. throws on no connection, a timeout or a bad reply
    public static async Task<string> FetchAsync(CancellationToken ct = default) =>
        System.Text.Encoding.UTF8.GetString(await Get(IndexUrl, MaxIndexBytes, 10, ct).ConfigureAwait(false));

    /// an addon's zip, checked against the index's size and checksum
    public static async Task<byte[]> DownloadAsync(AddonListing l, CancellationToken ct = default)
    {
        var data = await Get(l.Url, MaxZipBytes, 60, ct).ConfigureAwait(false);
        Verify(l, data);
        return data;
    }

    public static void Verify(AddonListing l, byte[] data)
    {
        if (data.LongLength != l.Size || Convert.ToHexStringLower(SHA256.HashData(data)) != l.Sha256)
            throw new InvalidDataException("the download does not match the addon list (try again)");
    }

    // ---- the plugins folder ----

    /// unzips an addon into the plugins folder: into target (its folder now,
    /// for an update) or plugins/<id>. everything is unpacked and checked in
    /// a folder of its own first; only then is the old folder swapped out, so
    /// a bad zip leaves what was there. returns the addon's folder
    public static string Install(byte[] zip, AddonListing l, string pluginsFolder, string? target = null)
    {
        Directory.CreateDirectory(pluginsFolder);
        target ??= Path.Combine(pluginsFolder, l.Id);
        if (target is null || Path.GetFullPath(Path.GetDirectoryName(target)!) != Path.GetFullPath(pluginsFolder))
            throw new InvalidOperationException("an addon goes straight into the plugins folder");
        if (Directory.Exists(target) && !File.Exists(Path.Combine(target, "plugin.json")))
            throw new InvalidOperationException($"the plugins folder has a {Path.GetFileName(target)} folder that is not an addon: move it first");
        string tag = Guid.NewGuid().ToString("N")[..8];
        string staging = Path.Combine(pluginsFolder, $".install-{l.Id}-{tag}");
        string old = Path.Combine(pluginsFolder, $".old-{l.Id}-{tag}");
        try
        {
            Unzip(zip, l.Id, staging);
            var unpacked = Path.Combine(staging, l.Id);
            CheckManifest(unpacked, l);
            if (Directory.Exists(target)) Directory.Move(target, old);
            try { Directory.Move(unpacked, target); }
            catch
            {
                if (Directory.Exists(old) && !Directory.Exists(target)) Directory.Move(old, target);
                throw;
            }
            return target;
        }
        finally
        {
            TryDelete(staging);
            TryDelete(old);
        }
    }

    /// unpacks only <id>/... entries, never outside dest, within the limits
    public static void Unzip(byte[] zip, string id, string dest)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        if (archive.Entries.Count > MaxZipEntries) throw new InvalidDataException("the zip has too many files");
        var root = Path.GetFullPath(Path.Combine(dest, id)) + Path.DirectorySeparatorChar;
        long total = 0;
        Directory.CreateDirectory(root);
        foreach (var e in archive.Entries)
        {
            var name = e.FullName.Replace('\\', '/');
            if (!name.StartsWith(id + "/", StringComparison.Ordinal)) throw new InvalidDataException($"the zip has {e.FullName} outside the {id} folder");
            var path = Path.GetFullPath(Path.Combine(dest, name));
            if (!path.StartsWith(root, StringComparison.Ordinal) && path + Path.DirectorySeparatorChar != root)
                throw new InvalidDataException($"the zip has {e.FullName}, which points outside the addon's folder");
            if (name.EndsWith('/')) { Directory.CreateDirectory(path); continue; }
            total += e.Length;
            if (total > MaxUnzippedBytes) throw new InvalidDataException("the addon is too big unzipped");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var from = e.Open();
            using var to = File.Create(path);
            // copied in pieces and counted, not trusting the entry's stated size
            var buf = new byte[81920];
            long written = 0;
            int n;
            while ((n = from.Read(buf, 0, buf.Length)) > 0)
            {
                written += n;
                if (written > e.Length || total - e.Length + written > MaxUnzippedBytes) throw new InvalidDataException("the addon is too big unzipped");
                to.Write(buf, 0, n);
            }
        }
    }

    private static void CheckManifest(string folder, AddonListing l)
    {
        var file = Path.Combine(folder, "plugin.json");
        if (!File.Exists(file)) throw new InvalidDataException("the zip has no plugin.json");
        PluginManifest? m;
        try { m = JsonSerializer.Deserialize(File.ReadAllText(file), PluginJson.Default.PluginManifest); }
        catch (Exception ex) { throw new InvalidDataException($"its plugin.json can not be read: {ex.Message}"); }
        if (m is null || m.Id != l.Id || m.Version != l.Version)
            throw new InvalidDataException($"its plugin.json says {m?.Id} {m?.Version}, the addon list says {l.Id} {l.Version}");
    }

    /// deletes an addon's folder (it must be one: it has a plugin.json and
    /// sits straight in the plugins folder)
    public static void Uninstall(string folder, string pluginsFolder)
    {
        if (Path.GetFullPath(Path.GetDirectoryName(folder)!) != Path.GetFullPath(pluginsFolder) || !File.Exists(Path.Combine(folder, "plugin.json")))
            throw new InvalidOperationException("that is not an addon folder in the plugins folder");
        Directory.Delete(folder, true);
    }

    private static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }
}
