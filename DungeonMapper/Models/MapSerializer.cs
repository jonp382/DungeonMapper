using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DungeonMapper.Models;

/// Wire format for MapDocument. Keys are "x,y" strings so the JSON stays
/// lightweight and hand-editable when shared between players.
/// Version field allows future format changes (e.g. multi-map stairs).

public sealed class MapFileDto
{
    [JsonPropertyName("version")] public int Version { get; set; } = 1;
    [JsonPropertyName("key")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Key { get; set; }
    [JsonPropertyName("cells")] public List<string> Cells { get; set; } = new();
    [JsonPropertyName("walls")] public List<string> Walls { get; set; } = new();
    [JsonPropertyName("doors")] public List<DoorDto> Doors { get; set; } = new();
    [JsonPropertyName("stairs")] public List<StairDto> Stairs { get; set; } = new();
    [JsonPropertyName("labels")] public List<LabelDto> Labels { get; set; } = new();
    [JsonPropertyName("pawns")] public List<PawnDto> Pawns { get; set; } = new();
    [JsonPropertyName("angled_walls")] public List<string> AngledWalls { get; set; } = new();
    [JsonPropertyName("angled_doors")] public List<AngledDoorDto> AngledDoors { get; set; } = new();
    // v3 only: polygons became plain walls plus a flood region in v4, so this
    // is read for old files and never written
    [JsonPropertyName("polygons")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<PolygonDto>? Polygons { get; set; }
    [JsonPropertyName("flood_regions")] public List<FloodRegionDto> FloodRegions { get; set; } = new();
    [JsonPropertyName("vertex_doors")] public List<VertexDoorDto> VertexDoors { get; set; } = new();
    // placed objects, in placement order (Models/MapObjects.cs). older files
    // have none, which loads as no objects
    [JsonPropertyName("objects")] public List<ObjectDto> Objects { get; set; } = new();
    // placed images (Models/MapImages.cs): references into the images
    // folder, never the picture. older files have none
    [JsonPropertyName("images")] public List<ImageDto> Images { get; set; } = new();
    // multiplayer: cells the DM has revealed to players. older files have
    // none, which loads as nothing revealed
    [JsonPropertyName("revealed")] public List<string> Revealed { get; set; } = new();
    // sight fog: { "radius": feet }; absent = off
    [JsonPropertyName("sight_fog")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SightFogDto? Fog { get; set; }
    // the players' copy: the cells their heroes see now; absent = no sight fog
    [JsonPropertyName("lit")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Lit { get; set; }
    // sight fog, each player their own view: what each player has seen, by name; absent = none
    [JsonPropertyName("seen_by")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, List<string>>? SeenBy { get; set; }
    // plugins' data, by plugin id (MapDocument.PluginData). absent = none
    [JsonPropertyName("plugins")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, System.Text.Json.Nodes.JsonObject>? Plugins { get; set; }
    // a picture map's picture and grid (Models/MapPicture.cs). absent = a drawn map
    [JsonPropertyName("picture")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PictureDto? Picture { get; set; }
    // a picture map's reveal shapes, in order (Models/PictureReveal.cs). absent = nothing revealed
    [JsonPropertyName("picture_reveal")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<RevealOpDto>? PictureReveal { get; set; }
    // a picture map's prepared regions. absent = none
    [JsonPropertyName("picture_regions")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<RevealRegionDto>? PictureRegions { get; set; }
}

/// a prepared region: id, name, outline as a flat x,y list in picture pixels
public sealed class RevealRegionDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("points")] public List<double> Points { get; set; } = new();
    // the DM's notes. absent = none
    [JsonPropertyName("notes")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Notes { get; set; }
}

/// one reveal shape: mode "reveal" / "hide", shape name, points as a flat
/// x,y list in picture pixels, width (brush size or cell size)
public sealed class RevealOpDto
{
    [JsonPropertyName("mode")] public string Mode { get; set; } = "reveal";
    [JsonPropertyName("shape")] public string Shape { get; set; } = "";
    [JsonPropertyName("points")] public List<double> Points { get; set; } = new();
    [JsonPropertyName("width")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Width { get; set; }
}

/// a picture map's backdrop: the picture (by hash, the bytes are in the
/// .map's pictures/ folder), its size and the grid calibration
public sealed class PictureDto
{
    [JsonPropertyName("hash")] public string Hash { get; set; } = "";
    [JsonPropertyName("width")] public int Width { get; set; }
    [JsonPropertyName("height")] public int Height { get; set; }
    [JsonPropertyName("cell_px")] public double CellPx { get; set; } = MapBackdrop.DefaultCellPx;
    [JsonPropertyName("offset_x")] public double OffsetX { get; set; }
    [JsonPropertyName("offset_y")] public double OffsetY { get; set; }
}

/// what a player is sent: the cut down map and what it uses (multiplayer)
public sealed class PackageWire
{
    [JsonPropertyName("map")] public MapFileDto? Map { get; set; }
    [JsonPropertyName("pawn_library")] public List<PawnTemplateDto>? PawnLibrary { get; set; }
    [JsonPropertyName("object_types")] public List<ObjectType>? ObjectTypes { get; set; }
    [JsonPropertyName("object_pictures")] public Dictionary<string, string>? ObjectPictures { get; set; }
    [JsonPropertyName("presets")] public PresetsWire? Presets { get; set; }
    // the players' formations (only Player pawns in them)
    [JsonPropertyName("formations")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Formation>? Formations { get; set; }
    // a picture map: the masked tiles players may draw (their bytes come in
    // "tiles" messages before the state), and the tile size in picture pixels
    [JsonPropertyName("tiles")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<TileWire>? Tiles { get; set; }
    [JsonPropertyName("tile_size")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int TileSize { get; set; }
    // addons' campaign data as players may see it (PlayerView.CampaignData)
    [JsonPropertyName("plugins")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, System.Text.Json.Nodes.JsonObject>? Plugins { get; set; }
}

public sealed class TileWire
{
    [JsonPropertyName("tx")] public int Tx { get; set; }
    [JsonPropertyName("ty")] public int Ty { get; set; }
    [JsonPropertyName("key")] public string Key { get; set; } = "";
}

public sealed class ObjectDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("type_id")] public string TypeId { get; set; } = "";
    // "x,y,w,h" in cells
    [JsonPropertyName("rect")] public string Rect { get; set; } = "";
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
    // the object's own look, absent when it uses its type's
    [JsonPropertyName("look")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ObjectLook? Look { get; set; }
    // multiplayer: hidden from players. absent (older files) = visible
    [JsonPropertyName("dm_only")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DmOnly { get; set; }
}

public sealed class ImageDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    // "x,y,w,h" in cells
    [JsonPropertyName("rect")] public string Rect { get; set; } = "";
    // path inside the images folder (forward slashes) and content hash
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("hash")] public string Hash { get; set; } = "";
    // the picture's pixel size when picked
    [JsonPropertyName("px")] public string Pixels { get; set; } = "";
    [JsonPropertyName("fit")] public string Fit { get; set; } = "fit";
    [JsonPropertyName("keep_shape")] public bool KeepShape { get; set; } = true;
    [JsonPropertyName("turns")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Turns { get; set; }
    [JsonPropertyName("dm_only")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DmOnly { get; set; }
    [JsonPropertyName("created_by")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CreatedBy { get; set; }
}

public sealed class PolygonDto
{
    // closed vertex loop of LATTICE points "x,y" (cell corners); the exact
    // polygon floor shape. v1 files have no polygons field.
    [JsonPropertyName("verts")] public List<string> Verts { get; set; } = new();
}

public sealed class FloodRegionDto
{
    // closed rings of world points "x,y" (cell corners and diagonal cut
    // points): ring 0 outer, rings 1+ holes. The exact flood floor geometry.
    // v2 files have no flood_regions field.
    [JsonPropertyName("rings")] public List<List<string>> Rings { get; set; } = new();
}

public sealed class AngledDoorDto
{
    [JsonPropertyName("wall")] public string Wall { get; set; } = "";
    [JsonPropertyName("t")] public double T { get; set; } = 0.5;
    [JsonPropertyName("type")] public string Type { get; set; } = "standard";
    [JsonPropertyName("state")] public string State { get; set; } = "closed";
    // multiplayer: hidden from players. absent (older files) = visible
    [JsonPropertyName("dm_only")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DmOnly { get; set; }
}

public sealed class VertexDoorDto
{
    // lattice vertex "x,y" (cell corner) + orientation; the door is centered on
    // the vertex, straddling the two collinear unit edges (2.5ft each side).
    [JsonPropertyName("vertex")] public string Vertex { get; set; } = "";
    [JsonPropertyName("orientation")] public string Orientation { get; set; } = "horizontal";
    [JsonPropertyName("type")] public string Type { get; set; } = "standard";
    [JsonPropertyName("state")] public string State { get; set; } = "closed";
    // multiplayer: hidden from players. absent (older files) = visible
    [JsonPropertyName("dm_only")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DmOnly { get; set; }
}

public sealed class DoorDto
{
    [JsonPropertyName("edge")] public string Edge { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "standard";
    [JsonPropertyName("state")] public string State { get; set; } = "closed";
    // multiplayer: hidden from players. absent (older files) = visible
    [JsonPropertyName("dm_only")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DmOnly { get; set; }
}

public sealed class StairDto
{
    [JsonPropertyName("cell")] public string Cell { get; set; } = "";
    [JsonPropertyName("direction")] public string Direction { get; set; } = "down";
    [JsonPropertyName("targetMap")] public string? TargetMap { get; set; }
}

public sealed class LabelDto
{
    [JsonPropertyName("cell")] public string Cell { get; set; } = "";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    // per-label overrides; 0/-1 = inherit (auto font size / settings label color).
    [JsonPropertyName("font_size")] public int FontSize { get; set; } = 0;
    [JsonPropertyName("r")] public int R { get; set; } = -1;
    [JsonPropertyName("g")] public int G { get; set; } = -1;
    [JsonPropertyName("b")] public int B { get; set; } = -1;
    // range in cells from the top-left cell, and text alignment across it
    [JsonPropertyName("w")] public int W { get; set; } = 1;
    [JsonPropertyName("h")] public int H { get; set; } = 1;
    [JsonPropertyName("align")] public string Align { get; set; } = "center";
    // multiplayer: hidden from players. absent (older files) = visible
    [JsonPropertyName("dm_only")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DmOnly { get; set; }
    // multiplayer: players may edit it, who made it, its id
    [JsonPropertyName("client_editable")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ClientEditable { get; set; }
    [JsonPropertyName("created_by")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CreatedBy { get; set; }
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }
}

public sealed class PawnTemplateDto
{
    // a library template embedded in a project file (or in a library export
    // file). image_b64 carries the pawn image bytes so shared files are
    // complete; image_ext is the original extension (".png"/".jpg").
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
    // read from older files only (PawnTemplate.LegacyStatus), never written
    [JsonPropertyName("status")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Status { get; set; }
    [JsonPropertyName("image_b64")] public string ImageB64 { get; set; } = "";
    [JsonPropertyName("image_ext")] public string ImageExt { get; set; } = "";
    [JsonPropertyName("favorite")] public bool Favorite { get; set; }
    [JsonPropertyName("hero")] public bool Hero { get; set; }
    [JsonPropertyName("played_by")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PlayedBy { get; set; }
}

/// one status on a placed pawn (also sent by players: pawn_status)
public sealed class PawnStatusDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    // turns left, -1 = permanent
    [JsonPropertyName("turns")] public int Turns { get; set; } = -1;
    // a numbered status's number (frightened 2); left out when 0
    [JsonPropertyName("number")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Number { get; set; }
}

public sealed class PawnDto
{
    // the pawn's id (Dec 11, additive): files from before it get new ids on load
    [JsonPropertyName("id")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Id { get; set; }
    [JsonPropertyName("cell")] public string Cell { get; set; } = "";
    [JsonPropertyName("template_id")] public string TemplateId { get; set; } = "";
    // legacy fields (pre-hard-reference map files); ignored on load
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("class")] public string Class { get; set; } = "";
    [JsonPropertyName("inner")] public string Inner { get; set; } = "";
    [JsonPropertyName("outer")] public string Outer { get; set; } = "";
    // one status, older files (read only); "statuses" replaces it
    [JsonPropertyName("status")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Status { get; set; }
    [JsonPropertyName("statuses")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<PawnStatusDto>? Statuses { get; set; }
    // multiplayer: hidden from players. absent (older files) = visible
    [JsonPropertyName("dm_only")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DmOnly { get; set; }
}

/// Wire format for a campaign (full save): a list of named maps plus the
/// active index and the pawn library. "kind" marks it as a campaign; files
/// written before the field existed are told apart by their "maps" list.
public sealed class ProjectFileDto
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = MapSerializer.KindCampaign;
    [JsonPropertyName("version")] public int Version { get; set; } = 3;
    [JsonPropertyName("active")] public int Active { get; set; } = 0;
    [JsonPropertyName("maps")] public List<NamedMapDto> Maps { get; set; } = new();
    // saved pawn formations (Models/Formations.cs). older files have none
    [JsonPropertyName("formations")] public List<Formation> Formations { get; set; } = new();
    // the pawn library travels with the project file (v3). older project files
    // have no field and load with an empty embedded library.
    [JsonPropertyName("pawn_library")] public List<PawnTemplateDto> PawnLibrary { get; set; } = new();
    // the campaign's object types (a map file: the ones its objects use)
    [JsonPropertyName("object_library")] public List<ObjectType> ObjectLibrary { get; set; } = new();
    // each object picture once, by key (ObjectLook.PictureId)
    [JsonPropertyName("object_pictures")] public Dictionary<string, string> ObjectPictures { get; set; } = new();
    // the campaign's door presets, pawn statuses and affiliation colors. a
    // campaign file holds all of them, a map file the ones its map uses.
    // older files have none and get the built-in starters on load.
    [JsonPropertyName("door_types")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DoorType>? DoorTypes { get; set; }
    [JsonPropertyName("pawn_statuses")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<PawnStatus>? PawnStatuses { get; set; }
    [JsonPropertyName("affiliation_colors")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<AffiliationColor>? AffiliationColors { get; set; }
    // addons' campaign data, by addon id (MapProject.PluginData). absent = none
    [JsonPropertyName("plugins")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, System.Text.Json.Nodes.JsonObject>? Plugins { get; set; }
}

/// Wire format for one exported map: the map, its name and the pawn
/// templates its pawns point at, so the file opens complete in any campaign.
public sealed class MapExportDto
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = MapSerializer.KindMap;
    [JsonPropertyName("version")] public int Version { get; set; } = MapSerializer.MapSpecVersion;
    [JsonPropertyName("name")] public string Name { get; set; } = "Map 1";
    [JsonPropertyName("map")] public MapFileDto Map { get; set; } = new();
    [JsonPropertyName("pawn_library")] public List<PawnTemplateDto> PawnLibrary { get; set; } = new();
    // the campaign's object types (a map file: the ones its objects use)
    [JsonPropertyName("object_library")] public List<ObjectType> ObjectLibrary { get; set; } = new();
    // each object picture once, by key (ObjectLook.PictureId)
    [JsonPropertyName("object_pictures")] public Dictionary<string, string> ObjectPictures { get; set; } = new();
    // the campaign's door presets, pawn statuses and affiliation colors. a
    // campaign file holds all of them, a map file the ones its map uses.
    // older files have none and get the built-in starters on load.
    [JsonPropertyName("door_types")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DoorType>? DoorTypes { get; set; }
    [JsonPropertyName("pawn_statuses")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<PawnStatus>? PawnStatuses { get; set; }
    [JsonPropertyName("affiliation_colors")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<AffiliationColor>? AffiliationColors { get; set; }
}

/// What a file holds, read from its "kind" field or, for older files, its shape.
public enum SaveFileKind { Unknown, Campaign, Map, BareMap }

/// Maps read from a campaign or map file for import, plus the pawn templates
/// they reference (merged into the live library by the caller).
public sealed class ImportedMaps
{
    public List<MapEntry> Maps { get; } = new();
    public int Active { get; set; }
    public List<PawnTemplateDto> Library { get; set; } = new();
    public List<ObjectType> ObjectTypes { get; set; } = new();
    public List<Formation> Formations { get; set; } = new();
    public Dictionary<string, string> ObjectPictures { get; set; } = new();
    // the presets the file carries, each list null when it has none
    public PresetsWire Presets { get; set; } = new();
    // a campaign's addon data (MapProject.PluginData), checked ids only
    public Dictionary<string, System.Text.Json.Nodes.JsonObject> Plugins { get; } = new();
}

public sealed class NamedMapDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "Map 1";
    [JsonPropertyName("map")] public MapFileDto Map { get; set; } = new();
}

public static class MapSerializer
{
    // JSON spec versions. Tracked inside every saved file and here in the app.
    // Increment ONLY when the wire format changes in a way old maps cannot load
    // as-is; app-only additive changes with backwards-compatible defaults do NOT
    // increment (the map porter app ports old files to the latest spec).
    // v2 adds the "polygons" field (polygon rooms stored as vertex loops).
    // v4 drops it: a polygon is saved as walls, cells and a flood region.
    // v5: files are .map zips (MapFile) holding the json; picture maps follow.
    public const int MapSpecVersion = 5;
    // v3 adds the "pawn_library" field: the project's pawn library travels
    // inside the project file. v2 files load with an empty embedded library.
    // v4: the maps inside follow map spec v4 (no "polygons" field).
    // v5: saved as a .map zip (campaign.json inside), see MapFile.
    public const int ProjectSpecVersion = 5;

    // "kind" values. a campaign is a full save (every map, the pawn library,
    // the active map); a map file is one exported map with the templates its
    // pawns use. older files have no kind and are told apart by shape.
    public const string KindCampaign = "campaign";
    public const string KindMap = "map";

    // "x,y" <-> CellKey
    private static string Key(CellKey c) => $"{c.X},{c.Y}";
    private static string Key(EdgeKey e) => $"{e.Cell.X},{e.Cell.Y},{e.Side.ToString().ToLowerInvariant()}";

    // "ax,ay,bx,by" <-> AngledWall
    private static string Key(AngledWall w) => $"{w.Ax},{w.Ay},{w.Bx},{w.By}";
    private static bool TryParseAngled(string s, out AngledWall w)
    {
        w = default;
        var parts = s.Split(',');
        if (parts.Length != 4) return false;
        if (!int.TryParse(parts[0], out int ax) || !int.TryParse(parts[1], out int ay)
            || !int.TryParse(parts[2], out int bx) || !int.TryParse(parts[3], out int by)) return false;
        w = new AngledWall(ax, ay, bx, by);
        return true;
    }

    // shared loader for angled walls + doors. Walls keep their stored orientation;
    // a door matches its wall in either endpoint order, and doors whose wall is
    // absent are dropped (door implies wall).
    private static void AddAngled(MapFileDto dto, MapDocument doc)
    {
        foreach (var s in dto.AngledWalls)
            if (TryParseAngled(s, out var w)) doc.AngledWalls.Add(w);
        foreach (var d in dto.AngledDoors)
        {
            if (!TryParseAngled(d.Wall, out var w)) continue;
            var wall = doc.AngledWalls.FirstOrDefault(x =>
                (x.Ax == w.Ax && x.Ay == w.Ay && x.Bx == w.Bx && x.By == w.By) ||
                (x.Ax == w.Bx && x.Ay == w.By && x.Bx == w.Ax && x.By == w.Ay));
            if (wall == default) continue; // door implies wall
            var list = doc.AngledDoors.TryGetValue(wall, out var l) ? l : (doc.AngledDoors[wall] = new List<AngledDoor>());
            var door = new AngledDoor { T = d.T, Type = string.IsNullOrWhiteSpace(d.Type) ? "standard" : d.Type, DmOnly = d.DmOnly };
            if (Enum.TryParse<DoorState>(d.State, ignoreCase: true, out var st)) door.State = st;
            list.Add(door);
        }
    }

    // legacy loader for v3 polygon rooms. each loop becomes a flood region
    // floor and its cut cells leave Cells, see MapDocument.AddLegacyPolygon.
    private static void AddPolygons(MapFileDto dto, MapDocument doc)
    {
        if (dto.Polygons is null) return;
        foreach (var d in dto.Polygons)
        {
            var loop = new List<(int x, int y)>();
            foreach (var s in d.Verts)
                if (TryParseCell(s, out var c)) loop.Add((c.X, c.Y));
            doc.AddLegacyPolygon(loop);
        }
    }

    // shared loader for flood region floors. v2 files have no flood_regions
    // field, so they load with none. Rings are world points (doubles, diagonal
    // cut points included); rings with fewer than 3 points are dropped.
    private static void AddFloodRegions(MapFileDto dto, MapDocument doc)
    {
        foreach (var d in dto.FloodRegions)
        {
            var rings = new List<List<(double x, double y)>>();
            foreach (var ring in d.Rings)
            {
                var r = new List<(double, double)>();
                foreach (var s in ring)
                {
                    var parts = s.Split(',');
                    if (parts.Length != 2) continue;
                    if (!double.TryParse(parts[0], out double vx) || !double.TryParse(parts[1], out double vy)) continue;
                    r.Add((vx, vy));
                }
                if (r.Count >= 3) rings.Add(r);
            }
            if (rings.Count >= 1) doc.FloodRegions.Add(new FloodRegion { Rings = rings });
        }
    }

    // shared loader for vertex doors. Door implies walls: a vertex door whose
    // straddled walls are missing is dropped, same rule as edge doors. Old
    // files have no vertex_doors field, so they load with none.
    private static void AddVertexDoors(MapFileDto dto, MapDocument doc)
    {
        foreach (var d in dto.VertexDoors)
        {
            if (!TryParseCell(d.Vertex, out var c)) continue;
            bool horizontal = !string.Equals(d.Orientation, "vertical", StringComparison.OrdinalIgnoreCase);
            var key = new VertexDoorKey(c.X, c.Y, horizontal);
            var straddles = MapDocument.VertexStraddles(key);
            if (!doc.HasWall(straddles[0]) || !doc.HasWall(straddles[1])) continue; // door implies walls
            var door = new VertexDoor { Type = string.IsNullOrWhiteSpace(d.Type) ? "standard" : d.Type, DmOnly = d.DmOnly };
            if (Enum.TryParse<DoorState>(d.State, ignoreCase: true, out var st)) door.State = st;
            doc.VertexDoors[key] = door;
        }
    }

    private static bool TryParseCell(string s, out CellKey cell)
    {
        cell = default;
        var parts = s.Split(',');
        if (parts.Length != 2) return false;
        if (!int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int y)) return false;
        cell = new CellKey(x, y);
        return true;
    }

    private static bool TryParseEdge(string s, out EdgeKey edge)
    {
        edge = default;
        var parts = s.Split(',');
        if (parts.Length != 3) return false;
        if (!int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int y)) return false;
        if (!Enum.TryParse<Side>(parts[2], ignoreCase: true, out var side)) return false;
        edge = EdgeKey.Normalize(new CellKey(x, y), side);
        return true;
    }

    // "r,g,b" <-> (r,g,b)
    private static string Color(int r, int g, int b) => $"{r},{g},{b}";
    private static bool TryParseColor(string s, out (int r, int g, int b) c)
    {
        c = default;
        var parts = s.Split(',');
        if (parts.Length != 3) return false;
        if (!int.TryParse(parts[0], out int r) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int b)) return false;
        c = (r, g, b);
        return true;
    }

    public static string ToJson(MapDocument doc)
        => JsonSerializer.Serialize(ToDto(doc), DmJson.Default.MapFileDto);

    /// unindented, for the undo timeline (less memory). FromJson reads it
    public static string ToCompactJson(MapDocument doc)
        => JsonSerializer.Serialize(ToDto(doc), DmJsonCompact.Default.MapFileDto);

    private static PawnDto PawnToDto(CellKey c, Pawn p) => new PawnDto
    {
        Id = p.Id,
        Cell = Key(c),
        TemplateId = p.TemplateId,
        Statuses = p.Statuses.Count == 0 ? null : StatusesToDto(p.Statuses),
        DmOnly = p.DmOnly,
    };

    public static List<PawnStatusDto> StatusesToDto(IEnumerable<PawnStatusEntry> list) =>
        list.Select(s => new PawnStatusDto { Name = s.Name, Turns = s.Turns, Number = s.Number }).ToList();

    /// statuses from the wire or a file: blank names, none and repeats dropped
    public static List<PawnStatusEntry> StatusesFromDto(IEnumerable<PawnStatusDto>? list)
    {
        var res = new List<PawnStatusEntry>();
        foreach (var d in list ?? Enumerable.Empty<PawnStatusDto>())
            if (!string.IsNullOrWhiteSpace(d.Name) && d.Name != CampaignPresets.NoStatus && !res.Any(r => r.Name == d.Name))
                res.Add(new PawnStatusEntry { Name = d.Name, Turns = TurnTracker.CleanTurns(d.Turns), Number = TurnTracker.CleanNumber(d.Number) });
        return res;
    }

    private static void AddPawns(MapFileDto dto, MapDocument doc)
    {
        var seen = new HashSet<string>();
        foreach (var d in dto.Pawns)
        {
            if (!TryParseCell(d.Cell, out var c)) continue;
            var statuses = d.Statuses is not null ? StatusesFromDto(d.Statuses)
                : StatusesFromDto(string.IsNullOrEmpty(d.Status) ? null : new[] { new PawnStatusDto { Name = d.Status } });
            var p = new Pawn { Cell = c, TemplateId = d.TemplateId, Statuses = statuses, DmOnly = d.DmOnly };
            // no id (an older file) or one already used on this map: a new one
            if (!string.IsNullOrWhiteSpace(d.Id) && d.Id.Length <= 64) p.Id = d.Id;
            if (!seen.Add(p.Id)) { p.Id = Pawn.NewId(); seen.Add(p.Id); }
            doc.Pawns[c] = p;
        }
    }

    public static MapDocument FromJson(string json)
        => FromDto(JsonSerializer.Deserialize(json, DmJson.Default.MapFileDto)
            ?? throw new InvalidDataException("map file is empty or not a map object"));

    // map porter helper: a map with a "polygons" field goes through the
    // document once so its polygons come out as walls, cells and flood
    // regions. a map without one is returned unchanged.
    public static MapFileDto PortPolygons(MapFileDto dto)
    {
        if (dto.Polygons is null) return dto;
        return ToDto(FromDto(dto));
    }

    public static void Save(MapDocument doc, string path) => File.WriteAllText(path, ToJson(doc));

    public static MapDocument Load(string path) => FromJson(MapFile.ReadJson(path));

    // what a campaign save would hold, in a form that only changes when the
    // content does: the active map is left out (switching maps is not a
    // change) and each map's lists are sorted, since cells, walls, doors and
    // the rest come out of hash sets in whatever order they were added. used
    // for the autosave skip and the save prompt on exit (MainWindow.SaveState.cs)
    public static string ProjectContentKey(MapProject project, PawnLibrary? library = null, CampaignPresets? presets = null, ObjectLibrary? objects = null)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(ProjectToJson(project, library, presets, objects, ignoreActive: true))!;
        if (root["maps"] is System.Text.Json.Nodes.JsonArray maps)
            foreach (var m in maps)
                if (m?["map"] is System.Text.Json.Nodes.JsonObject map)
                    foreach (var name in map.Select(p => p.Key).ToList())
                        if (map[name] is System.Text.Json.Nodes.JsonArray arr)
                        {
                            var items = arr.Select(n => n?.ToJsonString() ?? "null").OrderBy(s => s, StringComparer.Ordinal).ToList();
                            map[name] = new System.Text.Json.Nodes.JsonArray(items.Select(s => System.Text.Json.Nodes.JsonNode.Parse(s)).ToArray());
                        }
        return root.ToJsonString();
    }

    // ignoreActive writes 0 as the active map (ProjectContentKey)
    public static string ProjectToJson(MapProject project, PawnLibrary? library = null, CampaignPresets? presets = null, ObjectLibrary? objects = null, bool ignoreActive = false)
    {
        var dto = new ProjectFileDto { Version = ProjectSpecVersion, Active = ignoreActive ? 0 : project.ActiveIndex };
        foreach (var m in project.Maps)
            dto.Maps.Add(new NamedMapDto { Name = m.Name, Map = ToDto(m.Doc) });
        if (library is not null)
        {
            dto.PawnLibrary = LibraryToDtos(library);
            dto.Formations = library.Formations;
        }
        if (objects is not null)
        {
            dto.ObjectLibrary = objects.Types;
            dto.ObjectPictures = objects.UsedPictures(project.Maps.Select(m => m.Doc));
        }
        if (presets is not null)
        {
            var w = presets.ToWire();
            dto.DoorTypes = w.DoorTypes; dto.PawnStatuses = w.PawnStatuses; dto.AffiliationColors = w.AffiliationColors;
        }
        if (project.PluginData.Count > 0)
            dto.Plugins = project.PluginData.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .ToDictionary(kv => kv.Key, kv => (System.Text.Json.Nodes.JsonObject)kv.Value.DeepClone());
        return JsonSerializer.Serialize(dto, DmJson.Default.ProjectFileDto);
    }

    /// Embedded library DTOs of a project file (empty for v2 files). The caller
    /// merges them into the live library and remaps the loaded pawns' ids.
    public static List<PawnTemplateDto> ExtractLibrary(string json)
    {
        var dto = JsonSerializer.Deserialize(json, DmJson.Default.ProjectFileDto);
        return dto?.PawnLibrary ?? new List<PawnTemplateDto>();
    }

    public static MapProject ProjectFromJson(string json)
    {
        var dto = JsonSerializer.Deserialize(json, DmJson.Default.ProjectFileDto)
            ?? throw new InvalidDataException("project file is empty or not a project object");
        var project = new MapProject();
        project.Maps.Clear();
        foreach (var m in dto.Maps)
            project.Maps.Add(new MapEntry { Name = string.IsNullOrWhiteSpace(m.Name) ? "Map" : m.Name, Doc = FromDto(m.Map) });
        if (project.Maps.Count == 0) project.Maps.Add(new MapEntry { Name = "Map 1" });
        project.ActiveIndex = (dto.Active >= 0 && dto.Active < project.Maps.Count) ? dto.Active : 0;
        project.EnsureUniqueKeys();
        return project;
    }

    /// Reads what a file holds. "kind" wins when present; otherwise a "maps"
    /// list means a campaign, a "map" object a map file and a "cells" list a
    /// bare map from before campaigns existed.
    public static SaveFileKind DetectKind(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return SaveFileKind.Unknown;
            if (root.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String)
            {
                var kind = k.GetString();
                if (string.Equals(kind, KindCampaign, StringComparison.OrdinalIgnoreCase)) return SaveFileKind.Campaign;
                if (string.Equals(kind, KindMap, StringComparison.OrdinalIgnoreCase)) return SaveFileKind.Map;
                return SaveFileKind.Unknown;
            }
            if (root.TryGetProperty("maps", out var ms) && ms.ValueKind == JsonValueKind.Array) return SaveFileKind.Campaign;
            if (root.TryGetProperty("map", out var m) && m.ValueKind == JsonValueKind.Object) return SaveFileKind.Map;
            if (root.TryGetProperty("cells", out var c) && c.ValueKind == JsonValueKind.Array) return SaveFileKind.BareMap;
            return SaveFileKind.Unknown;
        }
        catch (JsonException) { return SaveFileKind.Unknown; }
    }

    /// One map as a map file. Only the templates its pawns point at are
    /// embedded, so the file is complete without dragging the whole library.
    public static string MapToJson(MapEntry entry, PawnLibrary? library = null, CampaignPresets? presets = null, ObjectLibrary? objects = null)
    {
        var dto = new MapExportDto { Name = entry.Name, Map = ToDto(entry.Doc) };
        if (objects is not null)
        {
            var usedTypes = new HashSet<string>(entry.Doc.Objects.Select(o => o.TypeId));
            dto.ObjectLibrary = objects.Types.Where(t => usedTypes.Contains(t.Id)).ToList();
            dto.ObjectPictures = objects.UsedPictures([entry.Doc], dto.ObjectLibrary);
        }
        if (presets is not null)
        {
            var w = presets.UsedBy([entry.Doc], library).ToWire();
            dto.DoorTypes = w.DoorTypes; dto.PawnStatuses = w.PawnStatuses; dto.AffiliationColors = w.AffiliationColors;
        }
        if (library is not null)
        {
            var used = new HashSet<string>(entry.Doc.Pawns.Values.Select(p => p.TemplateId));
            var lib = new PawnLibrary();
            foreach (var t in library.Pawns)
                if (used.Contains(t.Id)) lib.Pawns.Add(t);
            dto.PawnLibrary = LibraryToDtos(lib);
        }
        return JsonSerializer.Serialize(dto, DmJson.Default.MapExportDto);
    }

    /// Reads every map a file holds: all maps of a campaign, the one map of a
    /// map file, or a bare map (named after fallbackName). Unknown files throw.
    public static ImportedMaps ImportFromJson(string json, string fallbackName)
    {
        var result = new ImportedMaps();
        switch (DetectKind(json))
        {
            case SaveFileKind.Campaign:
            {
                var project = ProjectFromJson(json);
                result.Maps.AddRange(project.Maps);
                result.Active = project.ActiveIndex;
                result.Library = ExtractLibrary(json);
                var pdto = JsonSerializer.Deserialize(json, DmJson.Default.ProjectFileDto);
                result.ObjectTypes = pdto?.ObjectLibrary ?? new();
                result.ObjectPictures = pdto?.ObjectPictures ?? new();
                result.Formations = (pdto?.Formations ?? new()).Where(f => f is not null).Select(f => f.Tidy()).ToList();
                result.Presets = CampaignPresets.ReadWire(json);
                result.Presets.Kind = null;
                foreach (var (id, data) in pdto?.Plugins ?? new())
                    if (data is not null && PluginSupport.PluginManager.ValidId(id)) result.Plugins[id] = data;
                break;
            }
            case SaveFileKind.Map:
            {
                var dto = JsonSerializer.Deserialize(json, DmJson.Default.MapExportDto)
                    ?? throw new InvalidDataException("map file is empty");
                var name = string.IsNullOrWhiteSpace(dto.Name) ? fallbackName : dto.Name;
                result.Maps.Add(new MapEntry { Name = name, Doc = FromDto(dto.Map) });
                result.Library = dto.PawnLibrary ?? new List<PawnTemplateDto>();
                result.ObjectTypes = dto.ObjectLibrary ?? new();
                result.ObjectPictures = dto.ObjectPictures ?? new();
                result.Presets = new PresetsWire { DoorTypes = dto.DoorTypes, PawnStatuses = dto.PawnStatuses, AffiliationColors = dto.AffiliationColors };
                break;
            }
            case SaveFileKind.BareMap:
                result.Maps.Add(new MapEntry { Name = fallbackName, Doc = FromJson(json) });
                break;
            default:
                throw new InvalidDataException("not a campaign or map file");
        }
        return result;
    }

    /// one map as a .map zip (map.json inside)
    public static void SaveMapFile(MapEntry entry, string path, PawnLibrary? library = null, CampaignPresets? presets = null, ObjectLibrary? objects = null)
        => MapFile.Write(path, MapFile.MapJsonEntry, MapToJson(entry, library, presets, objects), PicturePool.UsedBy([entry.Doc]));

    // ---- pawn library wire format (shared by project embedding and import/export files) ----

    public static List<PawnTemplateDto> LibraryToDtos(PawnLibrary lib)
    {
        var list = new List<PawnTemplateDto>();
        foreach (var t in lib.Pawns)
            list.Add(new PawnTemplateDto
            {
                Id = t.Id, Name = t.Name, Affiliation = t.Affiliation,
                ColorOverride = t.ColorOverride,
                InnerR = t.InnerR, InnerG = t.InnerG, InnerB = t.InnerB,
                OuterR = t.OuterR, OuterG = t.OuterG, OuterB = t.OuterB,
                ImageB64 = t.ImageB64, ImageExt = t.ImageExt,
                Favorite = t.Favorite,
                Hero = t.Hero,
                PlayedBy = t.PlayedBy,
            });
        return list;
    }

    public static List<PawnTemplate> LibraryFromDtos(List<PawnTemplateDto> dtos)
    {
        var list = new List<PawnTemplate>();
        foreach (var d in dtos)
        {
            if (string.IsNullOrEmpty(d.Id) && string.IsNullOrEmpty(d.Name)) continue;
            list.Add(new PawnTemplate
            {
                Id = d.Id, Name = d.Name, Affiliation = d.Affiliation,
                ColorOverride = d.ColorOverride,
                InnerR = d.InnerR, InnerG = d.InnerG, InnerB = d.InnerB,
                OuterR = d.OuterR, OuterG = d.OuterG, OuterB = d.OuterB,
                LegacyStatus = string.IsNullOrEmpty(d.Status) || d.Status == CampaignPresets.NoStatus ? null : d.Status,
                ImageB64 = d.ImageB64, ImageExt = d.ImageExt,
                Favorite = d.Favorite,
                Hero = d.Hero,
                PlayedBy = string.IsNullOrWhiteSpace(d.PlayedBy) ? null : d.PlayedBy.Trim(),
            });
        }
        return list;
    }

    public static string LibraryToJson(PawnLibrary lib)
        => JsonSerializer.Serialize(new LibraryWire { pawn_library = LibraryToDtos(lib) }, DmJson.Default.LibraryWire);

    public static List<PawnTemplateDto> LibraryFromJson(string json)
    {
        var dto = JsonSerializer.Deserialize(json, DmJson.Default.ProjectFileDto);
        if (dto is not null && dto.PawnLibrary.Count > 0) return dto.PawnLibrary;
        var w = JsonSerializer.Deserialize(json, DmJson.Default.LibraryWire);
        return w?.pawn_library ?? new List<PawnTemplateDto>();
    }

    // an object types export file: {"kind":"object_types","object_library":[...]}.
    // import also reads the object_library of campaign and map files
    public const string KindObjectTypes = "object_types";
    internal sealed class ObjectTypesWire
    {
        [JsonPropertyName("kind")] public string Kind { get; set; } = KindObjectTypes;
        [JsonPropertyName("object_library")] public List<ObjectType> ObjectLibrary { get; set; } = new();
        [JsonPropertyName("object_pictures")] public Dictionary<string, string> ObjectPictures { get; set; } = new();
    }

    /// a player package on the wire (multiplayer)
    public static PackageWire PackageToWire(PlayerPackage p) => new()
    {
        Map = ToDto(p.Map),
        Tiles = p.Map.Backdrop?.Tiles?.Select(t => new TileWire { Tx = t.Tx, Ty = t.Ty, Key = t.Key }).ToList(),
        TileSize = p.Map.Backdrop?.Tiles is null ? 0 : p.Map.Backdrop.TileSize,
        PawnLibrary = LibraryToDtos(p.Library),
        ObjectTypes = p.Objects.Types,
        ObjectPictures = new Dictionary<string, string>(p.Objects.Pictures),
        Presets = p.Presets.ToWire(),
        Formations = p.Library.Formations.Count > 0 ? p.Library.Formations : null,
        Plugins = p.Campaign.Count > 0 ? p.Campaign : null,
    };

    /// a received player package. pictures are added by the caller from its
    /// own pool, since the host sends each picture once
    public static PlayerPackage PackageFromWire(PackageWire w)
    {
        var lib = new PawnLibrary { Pawns = LibraryFromDtos(w.PawnLibrary ?? new()) };
        foreach (var f in w.Formations ?? new()) if (f is not null) lib.Formations.Add(f.Tidy());
        var objs = new ObjectLibrary { Types = TidyObjectTypes(w.ObjectTypes) };
        objs.AddPictures(w.ObjectPictures);
        var presets = CampaignPresets.FromWire(w.Presets ?? new PresetsWire());
        presets.MergeMissing(CampaignPresets.Default());
        var map = FromDto(w.Map ?? new MapFileDto());
        // the tile list; the client adds the bytes from the "tiles" it got
        if (map.Backdrop is { } b)
        {
            b.Tiles = (w.Tiles ?? new())
                .Where(t => t is not null && t.Tx >= 0 && t.Ty >= 0 && !string.IsNullOrEmpty(t.Key))
                .Select(t => new TileRef(t.Tx, t.Ty, t.Key)).ToList();
            b.TileSize = w.TileSize is >= 16 and <= 4096 ? w.TileSize : PlayerTiles.DefaultTileSize;
        }
        var pkg = new PlayerPackage { Map = map, Library = lib, Objects = objs, Presets = presets };
        foreach (var (id, data) in w.Plugins ?? new())
            if (data is not null && PluginSupport.PluginManager.ValidId(id)) pkg.Campaign[id] = data;
        return pkg;
    }

    public static string ObjectTypesToJson(ObjectLibrary lib)
        => JsonSerializer.Serialize(new ObjectTypesWire { ObjectLibrary = lib.Types, ObjectPictures = lib.UsedPictures([]) }, DmJson.Default.ObjectTypesWire);

    internal sealed class LibraryWire
    {
        [JsonPropertyName("pawn_library")] public List<PawnTemplateDto> pawn_library { get; set; } = new();
    }

    /// a campaign as a .map zip (campaign.json inside)
    public static void SaveProject(MapProject project, string path, PawnLibrary? library = null, CampaignPresets? presets = null, ObjectLibrary? objects = null)
        => MapFile.Write(path, MapFile.CampaignEntry, ProjectToJson(project, library, presets, objects), PicturePool.UsedBy(project.Maps.Select(m => m.Doc)));

    /// reads a .map or an old plain json campaign (its pictures go to the PicturePool)
    public static MapProject LoadProject(string path)
    {
        MapFile.ReadPictures(path);
        return ProjectFromJson(MapFile.ReadJson(path));
    }

    public static LabelDto LabelToDto(MapLabel l) => new()
    {
        Cell = Key(l.Cell), Text = l.Text, FontSize = l.FontSize, R = l.R, G = l.G, B = l.B,
        W = l.W, H = l.H, Align = l.Align.ToString().ToLowerInvariant(), DmOnly = l.DmOnly,
        ClientEditable = l.ClientEditable, CreatedBy = l.CreatedBy, Id = l.Id.Length > 0 ? l.Id : null,
    };

    /// null when the cell does not parse
    public static MapLabel? LabelFromDto(LabelDto l)
    {
        if (!TryParseCell(l.Cell, out var c)) return null;
        return new MapLabel
        {
            Cell = c, Text = l.Text ?? "", FontSize = l.FontSize, R = l.R, G = l.G, B = l.B,
            W = Math.Max(1, l.W), H = Math.Max(1, l.H),
            Align = Enum.TryParse<LabelAlign>(l.Align, ignoreCase: true, out var al) ? al : LabelAlign.Center,
            DmOnly = l.DmOnly, ClientEditable = l.ClientEditable, CreatedBy = l.CreatedBy, Id = l.Id ?? "",
        };
    }

    // build a MapFileDto from a document (shared by ToJson and ProjectToJson)
    private static MapFileDto ToDto(MapDocument doc)
    {
        var dto = new MapFileDto { Version = MapSpecVersion, Key = doc.Key };
        foreach (var c in doc.Cells) dto.Cells.Add(Key(c));
        foreach (var (e, w) in doc.Walls) if (w) dto.Walls.Add(Key(e));
        foreach (var (e, d) in doc.Doors)
            dto.Doors.Add(new DoorDto { Edge = Key(e), Type = d.Type, State = d.State.ToString().ToLowerInvariant(), DmOnly = d.DmOnly });
        foreach (var (c, s) in doc.Stairs)
            dto.Stairs.Add(new StairDto { Cell = Key(c), Direction = s.Direction.ToString().ToLowerInvariant(), TargetMap = s.TargetMap });
        foreach (var l in doc.Labels) dto.Labels.Add(LabelToDto(l));
        foreach (var (c, p) in doc.Pawns)
            dto.Pawns.Add(PawnToDto(c, p));
        foreach (var w in doc.AngledWalls)
        {
            dto.AngledWalls.Add(Key(w));
            foreach (var d in doc.GetAngledDoors(w))
                dto.AngledDoors.Add(new AngledDoorDto { Wall = Key(w), T = d.T, Type = d.Type, State = d.State.ToString().ToLowerInvariant(), DmOnly = d.DmOnly });
        }
        foreach (var fr in doc.FloodRegions)
        {
            var fd = new FloodRegionDto();
            foreach (var ring in fr.Rings)
            {
                var r = new List<string>();
                foreach (var (vx, vy) in ring) r.Add($"{vx},{vy}");
                fd.Rings.Add(r);
            }
            dto.FloodRegions.Add(fd);
        }
        foreach (var (k, d) in doc.VertexDoors)
            dto.VertexDoors.Add(new VertexDoorDto { Vertex = $"{k.X},{k.Y}", Orientation = k.Horizontal ? "horizontal" : "vertical", Type = d.Type, State = d.State.ToString().ToLowerInvariant(), DmOnly = d.DmOnly });
        foreach (var o in doc.Objects)
            dto.Objects.Add(new ObjectDto
            {
                Id = o.Id, TypeId = o.TypeId, Rect = $"{o.X},{o.Y},{o.W},{o.H}",
                Name = string.IsNullOrWhiteSpace(o.Name) ? null : o.Name, Look = o.Look?.Clone(), DmOnly = o.DmOnly,
            });
        foreach (var im in doc.Images) dto.Images.Add(ImageToDto(im));
        foreach (var c in doc.Revealed) dto.Revealed.Add(Key(c));
        if (doc.Fog is { } fog) dto.Fog = new SightFogDto { Radius = fog.RadiusFeet, Own = !fog.Shared };
        if (doc.SeenBy.Count > 0)
            dto.SeenBy = doc.SeenBy.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value.Select(Key).OrderBy(x => x, StringComparer.Ordinal).ToList());
        if (doc.Lit is { } lit) dto.Lit = lit.Select(Key).ToList();
        if (doc.PluginData.Count > 0)
            dto.Plugins = doc.PluginData.ToDictionary(kv => kv.Key, kv => (System.Text.Json.Nodes.JsonObject)kv.Value.DeepClone());
        if (doc.PictureRegions.Count > 0)
            dto.PictureRegions = doc.PictureRegions.Select(r => new RevealRegionDto
            {
                Id = r.Id,
                Name = r.Name,
                Notes = r.Notes.Length > 0 ? r.Notes : null,
                Points = r.Ring.SelectMany(p => new[] { p.X, p.Y }).ToList(),
            }).ToList();
        if (doc.PictureReveal.Ops.Count > 0)
            dto.PictureReveal = doc.PictureReveal.Ops.Select(o => new RevealOpDto
            {
                Mode = o.Mode == RevealMode.Hide ? "hide" : "reveal",
                Shape = o.Shape.ToString().ToLowerInvariant(),
                Points = o.Points.SelectMany(p => new[] { p.X, p.Y }).ToList(),
                Width = o.Width,
            }).ToList();
        if (doc.Backdrop is { } b)
            dto.Picture = new PictureDto { Hash = b.Hash, Width = b.Width, Height = b.Height, CellPx = b.CellPx, OffsetX = b.OffsetX, OffsetY = b.OffsetY };
        return dto;
    }

    private static MapDocument FromDto(MapFileDto dto)
    {
        var doc = new MapDocument();
        if (dto.Key is { Length: > 0 and <= 64 } key) doc.Key = key;
        foreach (var s in dto.Cells)
            if (TryParseCell(s, out var c)) doc.Cells.Add(c);
        foreach (var s in dto.Walls)
            if (TryParseEdge(s, out var e)) doc.SetWall(e, true);
        foreach (var d in dto.Doors)
        {
            if (!TryParseEdge(d.Edge, out var e)) continue;
            if (!doc.HasWall(e)) continue;
            var door = new Door { Type = string.IsNullOrWhiteSpace(d.Type) ? "standard" : d.Type, DmOnly = d.DmOnly };
            door.State = Enum.TryParse<DoorState>(d.State, ignoreCase: true, out var st) ? st : DoorState.Closed;
            doc.Doors[EdgeKey.Normalize(e.Cell, e.Side)] = door;
        }
        foreach (var s in dto.Stairs)
        {
            if (!TryParseCell(s.Cell, out var c)) continue;
            var stair = new Stair
            {
                Direction = Enum.TryParse<StairDirection>(s.Direction, ignoreCase: true, out var dir) ? dir : StairDirection.Down,
                TargetMap = s.TargetMap,
            };
            doc.Stairs[c] = stair;
        }
        foreach (var l in dto.Labels)
            if (LabelFromDto(l) is { } ml) doc.Labels.Add(ml);
        AddPawns(dto, doc);
        AddAngled(dto, doc);
        AddPolygons(dto, doc);
        AddFloodRegions(dto, doc);
        AddVertexDoors(dto, doc);
        AddObjects(dto, doc);
        var imageIds = new HashSet<string>();
        foreach (var d in dto.Images ?? new())
            if (ImageFromDto(d) is { } im)
            {
                if (!imageIds.Add(im.Id)) { im.Id = MapImage.NewId(); imageIds.Add(im.Id); }
                doc.Images.Add(im);
            }
        foreach (var s in dto.Revealed ?? new())
            if (TryParseCell(s, out var c)) doc.Revealed.Add(c);
        if (dto.Fog is { } fog) doc.Fog = new SightFogSettings { RadiusFeet = Math.Clamp(fog.Radius, 0, SightFogSettings.MaxFeet), Shared = !fog.Own };
        foreach (var (who, cells) in dto.SeenBy ?? new())
        {
            if (string.IsNullOrWhiteSpace(who)) continue;
            var set = new HashSet<CellKey>();
            foreach (var s in cells ?? new()) if (TryParseCell(s, out var c)) set.Add(c);
            doc.SeenBy[who] = set;
        }
        if (dto.Lit is { } lit)
        {
            doc.Lit = new HashSet<CellKey>();
            foreach (var s in lit) if (TryParseCell(s, out var c)) doc.Lit.Add(c);
        }
        foreach (var (id, data) in dto.Plugins ?? new())
            if (data is not null && PluginSupport.PluginManager.ValidId(id)) doc.PluginData[id] = (System.Text.Json.Nodes.JsonObject)data.DeepClone();
        foreach (var rd in dto.PictureRegions ?? new())
        {
            var reg = new RevealRegion { Name = rd.Name ?? "", Notes = rd.Notes ?? "" };
            if (!string.IsNullOrWhiteSpace(rd.Id)) reg.Id = rd.Id;
            var pts = rd.Points ?? new();
            for (int i = 0; i + 1 < pts.Count; i += 2)
                if (double.IsFinite(pts[i]) && double.IsFinite(pts[i + 1])) reg.Ring.Add(new Pt(pts[i], pts[i + 1]));
            if (reg.Ring.Count >= 3 && doc.PictureRegions.All(r => r.Id != reg.Id)) doc.PictureRegions.Add(reg);
        }
        foreach (var o in dto.PictureReveal ?? new())
        {
            if (!Enum.TryParse<RevealOpShape>(o.Shape, ignoreCase: true, out var shape)) continue;
            var op = new RevealOp { Mode = o.Mode == "hide" ? RevealMode.Hide : RevealMode.Reveal, Shape = shape, Width = double.IsFinite(o.Width) ? o.Width : 0 };
            var pts = o.Points ?? new();
            for (int i = 0; i + 1 < pts.Count; i += 2)
                if (double.IsFinite(pts[i]) && double.IsFinite(pts[i + 1])) op.Points.Add(new Pt(pts[i], pts[i + 1]));
            if (!op.IsEmpty) doc.PictureReveal.Ops.Add(op);
        }
        // a player's copy has no hash (players get tiles, never the picture)
        if (dto.Picture is { } pic && pic.Width > 0 && pic.Height > 0)
            doc.Backdrop = new MapBackdrop
            {
                Hash = pic.Hash ?? "", Width = pic.Width, Height = pic.Height, CellPx = pic.CellPx,
                OffsetX = double.IsFinite(pic.OffsetX) ? pic.OffsetX : 0, OffsetY = double.IsFinite(pic.OffsetY) ? pic.OffsetY : 0,
            };
        return doc;
    }

    public static ImageDto ImageToDto(MapImage im) => new()
    {
        Id = im.Id, Rect = $"{im.X},{im.Y},{im.W},{im.H}", Path = im.Path, Hash = im.Hash,
        Pixels = $"{im.PixelW},{im.PixelH}", Fit = im.Fit.ToString().ToLowerInvariant(), KeepShape = im.KeepShape,
        Turns = im.Turns, DmOnly = im.DmOnly, CreatedBy = im.CreatedBy,
    };

    /// null when the rect does not parse, has no size or the path is unsafe
    /// (it may come from a player). a missing id gets a fresh one
    public static MapImage? ImageFromDto(ImageDto d)
    {
        var parts = (d.Rect ?? "").Split(',');
        if (parts.Length != 4 || !int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int y)
            || !int.TryParse(parts[2], out int w) || !int.TryParse(parts[3], out int h)
            || w < 1 || h < 1 || w > MapImage.MaxCells || h > MapImage.MaxCells) return null;
        var path = ImageStore.CleanPath(d.Path);
        if (path is null) return null;
        int pw = 0, ph = 0;
        var px = (d.Pixels ?? "").Split(',');
        if (px.Length == 2 && int.TryParse(px[0], out int a) && int.TryParse(px[1], out int b) && a > 0 && b > 0) (pw, ph) = (a, b);
        var hash = d.Hash ?? "";
        if (hash.Length > 64 || !hash.All(Uri.IsHexDigit)) hash = "";
        var im = new MapImage
        {
            X = x, Y = y, W = w, H = h, Path = path, Hash = hash, PixelW = pw, PixelH = ph,
            Fit = Enum.TryParse<ImageFit>(d.Fit, ignoreCase: true, out var f) ? f : ImageFit.Fit,
            KeepShape = d.KeepShape, Turns = d.Turns, DmOnly = d.DmOnly,
            CreatedBy = string.IsNullOrWhiteSpace(d.CreatedBy) ? null : d.CreatedBy,
        };
        if (!string.IsNullOrEmpty(d.Id) && d.Id.Length <= 40) im.Id = d.Id;
        return im;
    }

    // a rect that does not parse or has no size is dropped. ids are kept so
    // undo and redo find the same object again, a missing or repeated id gets
    // a fresh one.
    private static void AddObjects(MapFileDto dto, MapDocument doc)
    {
        var ids = new HashSet<string>();
        foreach (var d in dto.Objects ?? new())
        {
            var parts = (d.Rect ?? "").Split(',');
            if (parts.Length != 4 || !int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int y)
                || !int.TryParse(parts[2], out int w) || !int.TryParse(parts[3], out int h) || w < 1 || h < 1) continue;
            var o = new MapObject
            {
                TypeId = d.TypeId ?? "", X = x, Y = y, W = w, H = h,
                Name = string.IsNullOrWhiteSpace(d.Name) ? null : d.Name,
                Look = d.Look?.Tidy(),
                DmOnly = d.DmOnly,
            };
            if (!string.IsNullOrEmpty(d.Id) && ids.Add(d.Id)) o.Id = d.Id; else ids.Add(o.Id);
            doc.Objects.Add(o);
        }
    }

    /// the object types of a campaign or map file, tidied, for MergeAppend
    public static List<ObjectType> TidyObjectTypes(IEnumerable<ObjectType>? types)
    {
        var list = new List<ObjectType>();
        foreach (var t in types ?? [])
        {
            if (t is null || string.IsNullOrEmpty(t.Id)) continue;
            t.Name ??= "";
            t.Look = (t.Look ?? new ObjectLook()).Tidy();
            list.Add(t);
        }
        return list;
    }
}

public sealed class SightFogDto
{
    [JsonPropertyName("radius")] public int Radius { get; set; }
    // each player their own view; absent = the party shares one
    [JsonPropertyName("own_view")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Own { get; set; }
}
