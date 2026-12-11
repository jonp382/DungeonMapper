using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DungeonMapper.Models;

/// the campaign split into the undo timeline's parts (Models/CampaignHistory.cs)
/// and put back from them. each part is unindented json. restoring changes the
/// live objects in place where they are shared (map documents, the pawn
/// library, object library and presets), so the canvas and the views keep
/// their references.
public static class CampaignParts
{
    public sealed class MapListItem
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; } = "";
    }

    public sealed class LibraryWire
    {
        [JsonPropertyName("pawns")] public List<PawnTemplate> Pawns { get; set; } = new();
        [JsonPropertyName("formations")] public List<Formation> Formations { get; set; } = new();
    }

    public sealed class ObjectsWire
    {
        [JsonPropertyName("types")] public List<ObjectType> Types { get; set; } = new();
        [JsonPropertyName("pictures")] public Dictionary<string, string> Pictures { get; set; } = new();
    }

    public sealed class PresetsWire
    {
        [JsonPropertyName("door_types")] public List<DoorType> DoorTypes { get; set; } = new();
        [JsonPropertyName("pawn_statuses")] public List<PawnStatus> PawnStatuses { get; set; } = new();
        [JsonPropertyName("affiliation_colors")] public List<AffiliationColor> AffiliationColors { get; set; } = new();
    }

    /// every part of the campaign as it is now
    public static Dictionary<string, string> Capture(MapProject project, PawnLibrary library, ObjectLibrary objects, CampaignPresets presets)
    {
        var parts = new Dictionary<string, string>();
        var list = project.Maps.Select(m => new MapListItem { Id = m.Id, Name = m.Name }).ToList();
        parts[CampaignHistory.MapListPart] = JsonSerializer.Serialize(list, DmJsonCompact.Default.ListMapListItem);
        foreach (var m in project.Maps) parts[CampaignHistory.MapPart(m.Id)] = MapSerializer.ToCompactJson(m.Doc);
        parts[CampaignHistory.LibraryPart] = JsonSerializer.Serialize(
            new LibraryWire { Pawns = library.Pawns, Formations = library.Formations }, DmJsonCompact.Default.LibraryWire);
        parts[CampaignHistory.ObjectsPart] = JsonSerializer.Serialize(
            new ObjectsWire { Types = objects.Types, Pictures = objects.Pictures }, DmJsonCompact.Default.ObjectsWire);
        parts[CampaignHistory.PresetsPart] = JsonSerializer.Serialize(
            new PresetsWire { DoorTypes = presets.DoorTypes, PawnStatuses = presets.PawnStatuses, AffiliationColors = presets.AffiliationColors },
            DmJsonCompact.Default.PresetsWire);
        // addons' campaign data, in id order so equal data is equal text
        var plugins = new System.Text.Json.Nodes.JsonObject();
        foreach (var (id, data) in project.PluginData.OrderBy(kv => kv.Key, System.StringComparer.Ordinal)) plugins[id] = data.DeepClone();
        parts[CampaignHistory.PluginsPart] = plugins.ToJsonString();
        return parts;
    }

    /// puts the changed parts back. the map list first (maps come back,
    /// go, get renamed or move), then each changed map. the active map stays
    /// active when it still exists
    public static void Restore(IReadOnlyDictionary<string, string> parts, IReadOnlySet<string> changed,
        MapProject project, PawnLibrary library, ObjectLibrary objects, CampaignPresets presets)
    {
        var created = new HashSet<int>();
        if (changed.Contains(CampaignHistory.MapListPart) && parts.TryGetValue(CampaignHistory.MapListPart, out var listJson))
        {
            var list = JsonSerializer.Deserialize(listJson, DmJsonCompact.Default.ListMapListItem) ?? new();
            var active = project.Maps[project.ActiveIndex];
            int activeAt = project.ActiveIndex;
            var byId = project.Maps.ToDictionary(m => m.Id);
            var maps = new List<MapEntry>();
            foreach (var item in list)
            {
                if (!byId.TryGetValue(item.Id, out var e))
                {
                    e = new MapEntry { Id = item.Id };
                    if (parts.TryGetValue(CampaignHistory.MapPart(item.Id), out var mj)) e.Doc = MapSerializer.FromJson(mj);
                    created.Add(item.Id);
                }
                e.Name = item.Name;
                maps.Add(e);
            }
            if (maps.Count > 0)
            {
                project.Maps.Clear();
                project.Maps.AddRange(maps);
                int at = project.Maps.IndexOf(active);
                project.ActiveIndex = at >= 0 ? at : System.Math.Clamp(activeAt, 0, project.Maps.Count - 1);
            }
        }
        foreach (var key in changed)
        {
            if (!CampaignHistory.IsMapPart(key, out int id) || created.Contains(id)) continue;
            var entry = project.Maps.FirstOrDefault(m => m.Id == id);
            if (entry is null || !parts.TryGetValue(key, out var json)) continue;
            entry.Doc.ApplyFrom(MapSerializer.FromJson(json));
        }
        if (changed.Contains(CampaignHistory.LibraryPart) && parts.TryGetValue(CampaignHistory.LibraryPart, out var lj))
        {
            var w = JsonSerializer.Deserialize(lj, DmJsonCompact.Default.LibraryWire) ?? new();
            library.Pawns.Clear(); library.Pawns.AddRange(w.Pawns);
            library.Formations.Clear(); library.Formations.AddRange(w.Formations);
        }
        if (changed.Contains(CampaignHistory.ObjectsPart) && parts.TryGetValue(CampaignHistory.ObjectsPart, out var oj))
        {
            var w = JsonSerializer.Deserialize(oj, DmJsonCompact.Default.ObjectsWire) ?? new();
            objects.Types.Clear(); objects.Types.AddRange(w.Types);
            objects.Pictures.Clear();
            foreach (var (k, v) in w.Pictures) objects.Pictures[k] = v;
        }
        if (changed.Contains(CampaignHistory.PresetsPart) && parts.TryGetValue(CampaignHistory.PresetsPart, out var pj))
        {
            var w = JsonSerializer.Deserialize(pj, DmJsonCompact.Default.PresetsWire) ?? new();
            presets.DoorTypes.Clear(); presets.DoorTypes.AddRange(w.DoorTypes);
            presets.PawnStatuses.Clear(); presets.PawnStatuses.AddRange(w.PawnStatuses);
            presets.AffiliationColors.Clear(); presets.AffiliationColors.AddRange(w.AffiliationColors);
        }
        if (changed.Contains(CampaignHistory.PluginsPart) && parts.TryGetValue(CampaignHistory.PluginsPart, out var plj))
        {
            project.PluginData.Clear();
            if (System.Text.Json.Nodes.JsonNode.Parse(plj) is System.Text.Json.Nodes.JsonObject all)
                foreach (var (id, data) in all)
                    if (data is System.Text.Json.Nodes.JsonObject o) project.PluginData[id] = (System.Text.Json.Nodes.JsonObject)o.DeepClone();
        }
    }
}
