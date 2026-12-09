using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace DungeonMapper.Models;

/// The .map file: a zip holding the campaign (or single map) json, deflated,
/// and later a pictures/ folder for picture maps (stored, not compressed).
/// Readers sniff the content, not the extension, so old plain .json files
/// still open through the same calls. See agent/upgrade.md.
public static class MapFile
{
    public const string Extension = ".map";
    public const string CampaignEntry = "campaign.json";
    public const string MapJsonEntry = "map.json";
    public const string PicturesFolder = "pictures/";

    /// the first spec version (map and project) saved as a .map zip
    public const int ZipSince = 5;

    /// file picker patterns for anything that opens as a campaign or map
    public static readonly string[] OpenPatterns = { "*.map", "*.json" };

    /// true when the file starts with a zip header
    /// the autosave folder's own files: "autosave_" names, .map or old .json
    public static bool IsAutosaveName(string fileName) =>
        fileName.StartsWith("autosave_", StringComparison.OrdinalIgnoreCase)
        && (fileName.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

    /// Deletes the oldest autosaves past the newest `keep` (0 = keep all).
    /// Only files directly in `dir` with an autosave name: never backups,
    /// saved maps or campaigns, never subfolders. Returns how many went
    public static int PruneAutosaves(string dir, int keep)
    {
        if (keep <= 0 || !Directory.Exists(dir)) return 0;
        var files = new DirectoryInfo(dir).GetFiles()
            .Where(f => IsAutosaveName(f.Name) && !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name, StringComparer.Ordinal)
            .ToList();
        int gone = 0;
        foreach (var f in files.Skip(keep))
            try { f.Delete(); gone++; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return gone;
    }

    public static bool IsZip(string path)
    {
        using var fs = File.OpenRead(path);
        Span<byte> head = stackalloc byte[4];
        return fs.Read(head) == 4 && head[0] == 0x50 && head[1] == 0x4B && head[2] == 0x03 && head[3] == 0x04;
    }

    /// the json of a .map file (campaign.json, else map.json), or the whole
    /// text of a plain json file
    public static string ReadJson(string path)
    {
        if (!IsZip(path)) return File.ReadAllText(path);
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry(CampaignEntry) ?? zip.GetEntry(MapJsonEntry)
            ?? throw new InvalidDataException($"no {CampaignEntry} or {MapJsonEntry} inside");
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// adds every picture in a .map's pictures/ folder to the PicturePool and
    /// returns their hashes (computed from the bytes). nothing for plain json
    public static List<string> ReadPictures(string path)
    {
        var hashes = new List<string>();
        if (!IsZip(path)) return hashes;
        using var zip = ZipFile.OpenRead(path);
        foreach (var e in zip.Entries)
        {
            if (!e.FullName.StartsWith(PicturesFolder, StringComparison.Ordinal) || e.Length == 0) continue;
            using var ms = new MemoryStream();
            using (var s = e.Open()) s.CopyTo(ms);
            if (PicturePool.Add(ms.ToArray(), Path.GetExtension(e.Name)) is { } p) hashes.Add(p.Hash);
        }
        return hashes;
    }

    /// writes a .map: to path.tmp first, then replaces path, so a failed
    /// save never leaves a broken file behind
    public static void Write(string path, string entryName, string json, IEnumerable<PictureData>? pictures = null)
    {
        var tmp = path + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                using (var w = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                    w.Write(json);
                // pictures are already compressed: stored as is
                foreach (var p in pictures ?? Enumerable.Empty<PictureData>())
                {
                    using var ps = zip.CreateEntry(p.EntryName, CompressionLevel.NoCompression).Open();
                    ps.Write(p.Bytes);
                }
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            throw;
        }
    }

    /// path with the .map extension (foo.json -> foo.map, foo -> foo.map)
    public static string WithExtension(string path) =>
        string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase)
            ? path : Path.ChangeExtension(path, Extension);

    public static bool HasExtension(string path) =>
        string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase);
}
