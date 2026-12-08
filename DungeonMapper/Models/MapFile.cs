using System;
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

    /// writes a .map: to path.tmp first, then replaces path, so a failed
    /// save never leaves a broken file behind
    public static void Write(string path, string entryName, string json)
    {
        var tmp = path + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                w.Write(json);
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
