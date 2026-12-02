using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

/// <summary>3D vector serialized cleanly as a 3-element JSON array <c>[x, y, z]</c> for C# and GDScript interop.</summary>
[JsonConverter(typeof(Vec3DataJsonConverter))]
public readonly record struct Vec3Data(float X, float Y, float Z)
{
    public bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z);
}

public sealed class Vec3DataJsonConverter : JsonConverter<Vec3Data>
{
    public override Vec3Data Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException("Expected 3-element array [x, y, z] for Vec3Data.");
        float[] values = new float[3];
        for (int i = 0; i < 3; i++)
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.Number)
                throw new JsonException("Expected numeric element in Vec3Data array.");
            values[i] = reader.GetSingle();
            if (!float.IsFinite(values[i]))
                throw new JsonException("Non-finite float in Vec3Data array.");
        }
        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray)
            throw new JsonException("Vec3Data array must contain exactly 3 numbers.");
        return new Vec3Data(values[0], values[1], values[2]);
    }

    public override void Write(Utf8JsonWriter writer, Vec3Data value, JsonSerializerOptions options)
    {
        if (!value.IsFinite)
            throw new InvalidDataException("Cannot serialize non-finite Vec3Data.");
        writer.WriteStartArray();
        writer.WriteNumberValue(MathF.Round(value.X, 4));
        writer.WriteNumberValue(MathF.Round(value.Y, 4));
        writer.WriteNumberValue(MathF.Round(value.Z, 4));
        writer.WriteEndArray();
    }
}

/// <summary>Visual/physical presentation override for an existing Fallout 2 <c>.map</c> object keyed by <see cref="MapObject.Key"/>.</summary>
public sealed record ObjectOverride(
    [property: JsonPropertyName("authored_by")] string AuthoredBy = "human",
    [property: JsonPropertyName("hidden")] bool Hidden = false,
    [property: JsonPropertyName("asset_path")] string? AssetPath = null,
    [property: JsonPropertyName("position")] Vec3Data? Position = null,
    [property: JsonPropertyName("rotation_deg")] Vec3Data? RotationDeg = null,
    [property: JsonPropertyName("scale")] Vec3Data? Scale = null,
    [property: JsonPropertyName("solid_blocker")] bool? SolidBlocker = null,
    [property: JsonPropertyName("blocker_shrink")] float? BlockerShrink = null,
    [property: JsonPropertyName("wall_cutout")] bool? WallCutout = null,
    [property: JsonPropertyName("cast_shadow")] bool? CastShadow = null,
    [property: JsonPropertyName("layer")] string? Layer = null);

/// <summary>Additional purely authored 3D prop placed visually in the Godot Editor on top of the base map.</summary>
public sealed record ExtraPropPlacement(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("authored_by")] string AuthoredBy,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("asset_path")] string AssetPath,
    [property: JsonPropertyName("position")] Vec3Data Position,
    [property: JsonPropertyName("rotation_deg")] Vec3Data RotationDeg,
    [property: JsonPropertyName("scale")] Vec3Data Scale,
    [property: JsonPropertyName("solid_blocker")] bool SolidBlocker = true,
    [property: JsonPropertyName("blocker_shrink")] float BlockerShrink = 0.16f,
    [property: JsonPropertyName("wall_cutout")] bool WallCutout = false,
    [property: JsonPropertyName("cast_shadow")] bool CastShadow = true,
    [property: JsonPropertyName("layer")] string Layer = "scenery");

/// <summary>Additional authored point light placed visually in the Godot Editor.</summary>
public sealed record ExtraLightPlacement(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("authored_by")] string AuthoredBy,
    [property: JsonPropertyName("position")] Vec3Data Position,
    [property: JsonPropertyName("color")] string ColorHex = "#ffbb66",
    [property: JsonPropertyName("energy")] float Energy = 1.4f,
    [property: JsonPropertyName("range")] float Range = 6.5f,
    [property: JsonPropertyName("cast_shadow")] bool CastShadow = false);

/// <summary>Hex-snapped initial spawn/facing override for an existing <c>.map</c> critter keyed by <see cref="MapObject.Key"/>.</summary>
public sealed record CritterOverride(
    [property: JsonPropertyName("authored_by")] string AuthoredBy = "human",
    [property: JsonPropertyName("spawn_hex")] int? SpawnHex = null,
    [property: JsonPropertyName("facing")] int? Facing = null,
    [property: JsonPropertyName("hidden")] bool Hidden = false);

/// <summary>Manual per-hex navigation block/unblock overrides painted in the Godot Editor.</summary>
public sealed record HexBlockOverrides(
    [property: JsonPropertyName("block")] int[] Block,
    [property: JsonPropertyName("unblock")] int[] Unblock)
{
    public static readonly HexBlockOverrides Empty = new(Array.Empty<int>(), Array.Empty<int>());
}

/// <summary>
/// Canonical Layer-2 authored map override document (<c>maps_authored/&lt;map&gt;_e&lt;elev&gt;/overrides.json</c>).
/// Pure .NET 8 (zero Godot dependency), shared cleanly by AI agents, the Godot Editor plugin, and runtime builders.
/// </summary>
public sealed record MapAuthoringDocument(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("map_name")] string MapName,
    [property: JsonPropertyName("map_id")] int MapId,
    [property: JsonPropertyName("elevation")] int Elevation,
    [property: JsonPropertyName("objects")] Dictionary<string, ObjectOverride> Objects,
    [property: JsonPropertyName("extra_props")] ExtraPropPlacement[] ExtraProps,
    [property: JsonPropertyName("extra_lights")] ExtraLightPlacement[] ExtraLights,
    [property: JsonPropertyName("critter_overrides")] Dictionary<string, CritterOverride> CritterOverrides,
    [property: JsonPropertyName("hex_blocks")] HexBlockOverrides HexBlocks,
    [property: JsonPropertyName("sync_cave_voxel_blockers")] bool SyncCaveVoxelBlockers = true)
{
    public const int CurrentSchemaVersion = 1;

    public bool IsEmpty =>
        Objects.Count == 0
        && ExtraProps.Length == 0
        && ExtraLights.Length == 0
        && CritterOverrides.Count == 0
        && HexBlocks.Block.Length == 0
        && HexBlocks.Unblock.Length == 0;

    public static MapAuthoringDocument CreateEmpty(string mapName, int mapId, int elevation) => new(
        CurrentSchemaVersion,
        MapAuthoringStore.NormalizeMapStem(mapName),
        mapId,
        elevation,
        new Dictionary<string, ObjectOverride>(StringComparer.Ordinal),
        Array.Empty<ExtraPropPlacement>(),
        Array.Empty<ExtraLightPlacement>(),
        new Dictionary<string, CritterOverride>(StringComparer.Ordinal),
        HexBlockOverrides.Empty);
}

/// <summary>
/// Lossless float32 terrain height delta grid (<c>terrain_height_delta.fhd</c>, magic <c>FHD1</c>) readable and writable
/// identically in Pure .NET 8 (<c>src/Geometry</c>) and Godot GDScript (<c>addons/fallout_map_editor</c>).
/// Stores height deltas in meters added on top of a map's procedural base terrain height.
/// </summary>
public sealed class TerrainHeightDeltaGrid
{
    public const int MaxDimension = 1024;
    public const float MaxAbsDeltaMeters = 50f;
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("FHD1");

    public int Width { get; }
    public int Height { get; }
    public float MinX { get; }
    public float MinZ { get; }
    public float MaxX { get; }
    public float MaxZ { get; }
    public float[] Deltas { get; }
    public bool HasNonZeroDelta { get; }

    public TerrainHeightDeltaGrid(int width, int height, float minX, float minZ, float maxX, float maxZ, float[] deltas)
    {
        if (width < 2 || width > MaxDimension || height < 2 || height > MaxDimension)
            throw new InvalidDataException($"TerrainHeightDeltaGrid dimensions out of bounds: {width}x{height}.");
        if (!float.IsFinite(minX) || !float.IsFinite(minZ) || !float.IsFinite(maxX) || !float.IsFinite(maxZ)
            || maxX <= minX || maxZ <= minZ)
            throw new InvalidDataException("TerrainHeightDeltaGrid bounds must be finite with max > min.");
        if (deltas == null || deltas.Length != width * height)
            throw new InvalidDataException("TerrainHeightDeltaGrid data length does not match width * height.");

        bool nonZero = false;
        for (int i = 0; i < deltas.Length; i++)
        {
            float d = deltas[i];
            if (!float.IsFinite(d) || MathF.Abs(d) > MaxAbsDeltaMeters)
                throw new InvalidDataException($"TerrainHeightDeltaGrid sample {i} is invalid ({d}).");
            if (MathF.Abs(d) > 1e-5f) nonZero = true;
        }

        Width = width;
        Height = height;
        MinX = minX;
        MinZ = minZ;
        MaxX = maxX;
        MaxZ = maxZ;
        Deltas = (float[])deltas.Clone();
        HasNonZeroDelta = nonZero;
    }

    /// <summary>Bilinearly samples the height delta in meters at layout-local XZ coordinates (returns 0 outside bounds).</summary>
    public float SampleDelta(double localX, double localZ)
    {
        if (!HasNonZeroDelta) return 0f;
        if (localX < MinX || localX > MaxX || localZ < MinZ || localZ > MaxZ) return 0f;

        double u = (localX - MinX) / (MaxX - MinX) * (Width - 1);
        double v = (localZ - MinZ) / (MaxZ - MinZ) * (Height - 1);
        int x0 = Math.Clamp((int)Math.Floor(u), 0, Width - 2);
        int z0 = Math.Clamp((int)Math.Floor(v), 0, Height - 2);
        float tx = (float)Math.Clamp(u - x0, 0.0, 1.0);
        float tz = (float)Math.Clamp(v - z0, 0.0, 1.0);

        int row0 = z0 * Width;
        int row1 = (z0 + 1) * Width;
        float h00 = Deltas[row0 + x0];
        float h10 = Deltas[row0 + x0 + 1];
        float h01 = Deltas[row1 + x0];
        float h11 = Deltas[row1 + x0 + 1];
        float hx0 = h00 + (h10 - h00) * tx;
        float hx1 = h01 + (h11 - h01) * tx;
        return hx0 + (hx1 - hx0) * tz;
    }

    public byte[] ToBytes()
    {
        int totalBytes = 4 + 2 * 4 + 4 * 4 + Deltas.Length * 4;
        byte[] buffer = new byte[totalBytes];
        Span<byte> span = buffer;
        Magic.CopyTo(span);
        int offset = 4;
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(offset, 4), Width); offset += 4;
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(offset, 4), Height); offset += 4;
        BinaryPrimitives.WriteSingleLittleEndian(span.Slice(offset, 4), MinX); offset += 4;
        BinaryPrimitives.WriteSingleLittleEndian(span.Slice(offset, 4), MinZ); offset += 4;
        BinaryPrimitives.WriteSingleLittleEndian(span.Slice(offset, 4), MaxX); offset += 4;
        BinaryPrimitives.WriteSingleLittleEndian(span.Slice(offset, 4), MaxZ); offset += 4;
        for (int i = 0; i < Deltas.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(span.Slice(offset, 4), Deltas[i]);
            offset += 4;
        }
        return buffer;
    }

    public static TerrainHeightDeltaGrid FromBytes(ReadOnlySpan<byte> bytes)
    {
        const int headerSize = 4 + 2 * 4 + 4 * 4;
        if (bytes.Length < headerSize)
            throw new InvalidDataException("Terrain height delta file is truncated.");
        if (!bytes.Slice(0, 4).SequenceEqual(Magic))
            throw new InvalidDataException("Invalid terrain height delta magic header (expected FHD1).");

        int offset = 4;
        int width = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(offset, 4)); offset += 4;
        int height = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(offset, 4)); offset += 4;
        float minX = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(offset, 4)); offset += 4;
        float minZ = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(offset, 4)); offset += 4;
        float maxX = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(offset, 4)); offset += 4;
        float maxZ = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(offset, 4)); offset += 4;

        if (width < 2 || width > MaxDimension || height < 2 || height > MaxDimension)
            throw new InvalidDataException($"TerrainHeightDeltaGrid dimensions out of bounds: {width}x{height}.");
        long expectedLength = headerSize + (long)width * height * 4L;
        if (bytes.Length != expectedLength)
            throw new InvalidDataException($"Terrain height delta length mismatch: got {bytes.Length}, expected {expectedLength}.");

        float[] deltas = new float[width * height];
        for (int i = 0; i < deltas.Length; i++)
        {
            deltas[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(offset, 4));
            offset += 4;
        }
        return new TerrainHeightDeltaGrid(width, height, minX, minZ, maxX, maxZ, deltas);
    }

    public static TerrainHeightDeltaGrid? TryLoad(string path)
    {
        if (!File.Exists(path)) return null;
        return FromBytes(File.ReadAllBytes(path));
    }

    public void Save(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, ToBytes());
    }
}

/// <summary>Projected logical spawn pose of an existing <c>.map</c> critter after applying optional Layer-2 overrides.</summary>
public readonly record struct ProjectedCritterSpawn(int SpawnHex, int Facing, bool Hidden, bool Overridden);

/// <summary>
/// Pure .NET store, validator, and projection helpers for Layer-2 authored map overrides under <c>maps_authored/</c>.
/// </summary>
public static class MapAuthoringStore
{
    public const string DefaultFolderName = "maps_authored";
    public const string OverridesFileName = "overrides.json";
    public const string TerrainHeightDeltaFileName = "terrain_height_delta.fhd";
    public const string TerrainSplatFileName = "terrain_splat.png";
    public const string FoliageMaskFileName = "foliage_mask.png";
    public const string CaveWallsVoxelFileName = "cave_walls.fvox";

    private static readonly Regex SafeStemRegex = new(@"^[a-z0-9_]{1,32}$", RegexOptions.Compiled);
    private static readonly Regex SafeIdRegex = new(@"^[A-Za-z0-9_\-]{1,64}$", RegexOptions.Compiled);
    private static readonly Regex SafeColorRegex = new(@"^#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false
    };

    /// <summary>Canonical campaign map stems indexed by Fallout 2 map ID.</summary>
    public static readonly IReadOnlyDictionary<int, string> KnownCampaignMapStems =
        new Dictionary<int, string>
        {
            [3] = "arcaves",
            [4] = "arvillag",
            [5] = "arbridge",
            [9] = "kladtwn",
            [10] = "klamall",
            [11] = "klaratcv",
            [12] = "klatoxcv",
            [13] = "klatrap",
            [14] = "klagraz",
            [35] = "argarden",
            [48] = "klacanyn",
            [126] = "artemple"
        };

    public static string NormalizeMapStem(string mapNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(mapNameOrPath))
            throw new InvalidDataException("Map name cannot be empty.");
        string trimmed = mapNameOrPath.Trim().Replace('\\', '/');
        if (trimmed.Contains("..", StringComparison.Ordinal) || trimmed.Contains(':'))
            throw new InvalidDataException($"Invalid map path '{mapNameOrPath}'.");
        int slash = trimmed.LastIndexOf('/');
        string file = slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
        if (file.EndsWith(".map", StringComparison.OrdinalIgnoreCase))
            file = file[..^4];
        string stem = file.ToLowerInvariant();
        if (!SafeStemRegex.IsMatch(stem))
            throw new InvalidDataException($"Invalid map stem '{mapNameOrPath}'.");
        return stem;
    }

    public static string MapFolderName(string mapNameOrPath, int elevation)
    {
        if (elevation < 0 || elevation > 2)
            throw new InvalidDataException($"Map elevation must be 0, 1, or 2 (got {elevation}).");
        return $"{NormalizeMapStem(mapNameOrPath)}_e{elevation}";
    }

    public static string MapDirectory(string authoredRoot, string mapNameOrPath, int elevation) =>
        Path.Combine(authoredRoot, MapFolderName(mapNameOrPath, elevation));

    public static string OverridesFilePath(string authoredRoot, string mapNameOrPath, int elevation) =>
        Path.Combine(MapDirectory(authoredRoot, mapNameOrPath, elevation), OverridesFileName);

    public static string TerrainHeightDeltaPath(string authoredRoot, string mapNameOrPath, int elevation) =>
        Path.Combine(MapDirectory(authoredRoot, mapNameOrPath, elevation), TerrainHeightDeltaFileName);

    public static string TerrainSplatPath(string authoredRoot, string mapNameOrPath, int elevation) =>
        Path.Combine(MapDirectory(authoredRoot, mapNameOrPath, elevation), TerrainSplatFileName);

    public static string FoliageMaskPath(string authoredRoot, string mapNameOrPath, int elevation) =>
        Path.Combine(MapDirectory(authoredRoot, mapNameOrPath, elevation), FoliageMaskFileName);

    public static string CaveWallsVoxelPath(string authoredRoot, string mapNameOrPath, int elevation) =>
        Path.Combine(MapDirectory(authoredRoot, mapNameOrPath, elevation), CaveWallsVoxelFileName);

    public static MapAuthoringDocument? TryLoadDocument(string authoredRoot, string mapNameOrPath, int elevation)
    {
        string path = OverridesFilePath(authoredRoot, mapNameOrPath, elevation);
        if (!File.Exists(path)) return null;
        string json = File.ReadAllText(path, Encoding.UTF8);
        MapAuthoringDocument doc = ParseDocument(json);
        string expectedStem = NormalizeMapStem(mapNameOrPath);
        if (!string.Equals(doc.MapName, expectedStem, StringComparison.Ordinal))
            throw new InvalidDataException($"Override file map_name '{doc.MapName}' does not match '{expectedStem}'.");
        if (doc.Elevation != elevation)
            throw new InvalidDataException($"Override file elevation {doc.Elevation} does not match {elevation}.");
        return doc;
    }

    public static TerrainHeightDeltaGrid? TryLoadTerrainHeightDelta(string authoredRoot, string mapNameOrPath, int elevation) =>
        TerrainHeightDeltaGrid.TryLoad(TerrainHeightDeltaPath(authoredRoot, mapNameOrPath, elevation));

    public static MapAuthoringDocument ParseDocument(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("Override document JSON cannot be empty.");
        MapAuthoringDocument? raw;
        try
        {
            raw = JsonSerializer.Deserialize<MapAuthoringDocument>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid map override JSON: {ex.Message}", ex);
        }
        if (raw == null)
            throw new InvalidDataException("Override document deserialized to null.");

        return ValidateAndNormalize(raw);
    }

    public static string SerializeDocument(MapAuthoringDocument doc)
    {
        MapAuthoringDocument clean = ValidateAndNormalize(doc);
        return JsonSerializer.Serialize(clean, JsonOptions);
    }

    public static void SaveDocument(string authoredRoot, MapAuthoringDocument doc)
    {
        MapAuthoringDocument clean = ValidateAndNormalize(doc);
        string path = OverridesFilePath(authoredRoot, clean.MapName, clean.Elevation);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, SerializeDocument(clean), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static MapAuthoringDocument ValidateAndNormalize(MapAuthoringDocument doc)
    {
        if (doc.SchemaVersion != MapAuthoringDocument.CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported map override schema_version {doc.SchemaVersion}.");
        string stem = NormalizeMapStem(doc.MapName);
        if (doc.MapId < 0 || doc.MapId > 1023)
            throw new InvalidDataException($"Invalid map_id {doc.MapId}.");
        if (doc.Elevation < 0 || doc.Elevation > 2)
            throw new InvalidDataException($"Invalid elevation {doc.Elevation}.");

        var objects = new Dictionary<string, ObjectOverride>(StringComparer.Ordinal);
        if (doc.Objects != null)
        {
            foreach (var (key, ov) in doc.Objects.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(key))
                    throw new InvalidDataException("Object override key cannot be empty.");
                if (ov == null)
                    throw new InvalidDataException($"Object override '{key}' cannot be null.");
                ValidateAuthoredBy(ov.AuthoredBy);
                if (ov.AssetPath != null) ValidateAssetPath(ov.AssetPath);
                if (ov.Position is { IsFinite: false }) throw new InvalidDataException($"Non-finite position in object '{key}'.");
                if (ov.RotationDeg is { IsFinite: false }) throw new InvalidDataException($"Non-finite rotation in object '{key}'.");
                if (ov.Scale is { } sc && (!sc.IsFinite || sc.X <= 0.0001f || sc.Y <= 0.0001f || sc.Z <= 0.0001f || sc.X > 100f || sc.Y > 100f || sc.Z > 100f))
                    throw new InvalidDataException($"Out-of-range scale in object '{key}'.");
                if (ov.BlockerShrink is { } sh && (!float.IsFinite(sh) || sh < -2f || sh > 2f))
                    throw new InvalidDataException($"Invalid blocker_shrink in object '{key}'.");
                objects[key] = ov;
            }
        }

        var seenPropIds = new HashSet<string>(StringComparer.Ordinal);
        var extraProps = new List<ExtraPropPlacement>();
        if (doc.ExtraProps != null)
        {
            foreach (ExtraPropPlacement prop in doc.ExtraProps)
            {
                if (prop == null) throw new InvalidDataException("ExtraProp entry cannot be null.");
                if (string.IsNullOrWhiteSpace(prop.Id) || !SafeIdRegex.IsMatch(prop.Id))
                    throw new InvalidDataException($"Invalid extra_prop id '{prop.Id}'.");
                if (!seenPropIds.Add(prop.Id))
                    throw new InvalidDataException($"Duplicate extra_prop id '{prop.Id}'.");
                ValidateAuthoredBy(prop.AuthoredBy);
                ValidateAssetPath(prop.AssetPath);
                if (!prop.Position.IsFinite || !prop.RotationDeg.IsFinite || !prop.Scale.IsFinite)
                    throw new InvalidDataException($"Non-finite transform in extra_prop '{prop.Id}'.");
                if (prop.Scale.X <= 0.0001f || prop.Scale.Y <= 0.0001f || prop.Scale.Z <= 0.0001f
                    || prop.Scale.X > 100f || prop.Scale.Y > 100f || prop.Scale.Z > 100f)
                    throw new InvalidDataException($"Out-of-range scale in extra_prop '{prop.Id}'.");
                if (!float.IsFinite(prop.BlockerShrink) || prop.BlockerShrink < -2f || prop.BlockerShrink > 2f)
                    throw new InvalidDataException($"Invalid blocker_shrink in extra_prop '{prop.Id}'.");
                extraProps.Add(prop);
            }
        }

        var seenLightIds = new HashSet<string>(StringComparer.Ordinal);
        var extraLights = new List<ExtraLightPlacement>();
        if (doc.ExtraLights != null)
        {
            foreach (ExtraLightPlacement light in doc.ExtraLights)
            {
                if (light == null) throw new InvalidDataException("ExtraLight entry cannot be null.");
                if (string.IsNullOrWhiteSpace(light.Id) || !SafeIdRegex.IsMatch(light.Id))
                    throw new InvalidDataException($"Invalid extra_light id '{light.Id}'.");
                if (!seenLightIds.Add(light.Id))
                    throw new InvalidDataException($"Duplicate extra_light id '{light.Id}'.");
                ValidateAuthoredBy(light.AuthoredBy);
                if (!light.Position.IsFinite)
                    throw new InvalidDataException($"Non-finite position in extra_light '{light.Id}'.");
                if (string.IsNullOrWhiteSpace(light.ColorHex) || !SafeColorRegex.IsMatch(light.ColorHex))
                    throw new InvalidDataException($"Invalid color '{light.ColorHex}' in extra_light '{light.Id}'.");
                if (!float.IsFinite(light.Energy) || light.Energy < 0f || light.Energy > 32f)
                    throw new InvalidDataException($"Invalid energy {light.Energy} in extra_light '{light.Id}'.");
                if (!float.IsFinite(light.Range) || light.Range <= 0.05f || light.Range > 100f)
                    throw new InvalidDataException($"Invalid range {light.Range} in extra_light '{light.Id}'.");
                extraLights.Add(light);
            }
        }

        var critters = new Dictionary<string, CritterOverride>(StringComparer.Ordinal);
        if (doc.CritterOverrides != null)
        {
            foreach (var (key, ov) in doc.CritterOverrides.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(key))
                    throw new InvalidDataException("Critter override key cannot be empty.");
                if (ov == null)
                    throw new InvalidDataException($"Critter override '{key}' cannot be null.");
                ValidateAuthoredBy(ov.AuthoredBy);
                if (ov.SpawnHex is int hex && !HexNavigation.Valid(hex))
                    throw new InvalidDataException($"Invalid spawn_hex {hex} in critter override '{key}'.");
                if (ov.Facing is int rot && (rot < 0 || rot > 5))
                    throw new InvalidDataException($"Invalid facing {rot} in critter override '{key}' (must be 0..5).");
                critters[key] = ov;
            }
        }

        int[] block = ValidateHexArray(doc.HexBlocks?.Block, "hex_blocks.block");
        int[] unblock = ValidateHexArray(doc.HexBlocks?.Unblock, "hex_blocks.unblock");
        var hexBlocks = new HexBlockOverrides(block, unblock);

        return new MapAuthoringDocument(
            doc.SchemaVersion,
            stem,
            doc.MapId,
            doc.Elevation,
            objects,
            extraProps.OrderBy(p => p.Id, StringComparer.Ordinal).ToArray(),
            extraLights.OrderBy(l => l.Id, StringComparer.Ordinal).ToArray(),
            critters,
            hexBlocks,
            doc.SyncCaveVoxelBlockers);
    }

    /// <summary>
    /// Merges procedural/3D extra blocked hexes with manual <see cref="HexBlockOverrides"/> while strictly preserving
    /// protected doorways, exits, and arrival hexes (unblock takes precedence over block for the same hex).
    /// </summary>
    public static HashSet<int> MergeHexBlocks(
        IEnumerable<int> baseExtraBlocked,
        HexBlockOverrides? overrides,
        IReadOnlySet<int>? protectedHexes = null)
    {
        var result = new HashSet<int>();
        if (baseExtraBlocked != null)
        {
            foreach (int hex in baseExtraBlocked)
            {
                if (HexNavigation.Valid(hex) && (protectedHexes == null || !protectedHexes.Contains(hex)))
                    result.Add(hex);
            }
        }

        if (overrides != null)
        {
            foreach (int hex in overrides.Block)
            {
                if (HexNavigation.Valid(hex) && (protectedHexes == null || !protectedHexes.Contains(hex)))
                    result.Add(hex);
            }
            foreach (int hex in overrides.Unblock)
                result.Remove(hex);
        }
        return result;
    }

    /// <summary>Projects a critter's initial spawn hex/facing from a source <see cref="MapObject"/> + optional Layer-2 override.</summary>
    public static ProjectedCritterSpawn ProjectCritterSpawn(MapObject source, MapAuthoringDocument? document)
    {
        if (document == null || !document.CritterOverrides.TryGetValue(source.Key, out CritterOverride? ov))
            return new ProjectedCritterSpawn(source.Header.Tile, NormalizeFacing(source.Header.Rotation), false, false);

        int spawnHex = ov.SpawnHex ?? source.Header.Tile;
        int facing = ov.Facing ?? NormalizeFacing(source.Header.Rotation);
        return new ProjectedCritterSpawn(spawnHex, facing, ov.Hidden, true);
    }

    /// <summary>Converts a continuous yaw angle in radians (Godot +Y rotation) to the nearest Fallout 2 hex direction (0..5).</summary>
    public static int YawRadiansToHexFacing(double yawRadians)
    {
        // Match FalloutGrid hex direction convention: 6 directions separated by 60 deg.
        double bestDot = double.NegativeInfinity;
        int bestDir = 0;
        double fx = Math.Sin(yawRadians);
        double fz = Math.Cos(yawRadians);
        const int centerHex = 20100; // interior reference hex
        GroundPoint c = FalloutGrid.HexCenter(centerHex);
        for (int dir = 0; dir < 6; dir++)
        {
            if (FalloutGrid.Neighbor(centerHex, dir) is not int n) continue;
            GroundPoint np = FalloutGrid.HexCenter(n);
            double dx = np.X - c.X;
            double dz = np.Z - c.Z;
            double len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-6) continue;
            double dot = (dx * fx + dz * fz) / len;
            if (dot > bestDot) { bestDot = dot; bestDir = dir; }
        }
        return bestDir;
    }

    /// <summary>Converts a Fallout 2 hex direction (0..5) to a Godot Y-axis yaw angle in radians.</summary>
    public static float HexFacingToYawRadians(int facing)
    {
        int dir = NormalizeFacing(facing);
        const int centerHex = 20100;
        if (FalloutGrid.Neighbor(centerHex, dir) is not int n) return 0f;
        GroundPoint c = FalloutGrid.HexCenter(centerHex);
        GroundPoint np = FalloutGrid.HexCenter(n);
        return (float)Math.Atan2(np.X - c.X, np.Z - c.Z);
    }

    private static int NormalizeFacing(int rot) => ((rot % 6) + 6) % 6;

    private static int[] ValidateHexArray(int[]? values, string field)
    {
        if (values == null || values.Length == 0) return Array.Empty<int>();
        var set = new SortedSet<int>();
        foreach (int hex in values)
        {
            if (!HexNavigation.Valid(hex))
                throw new InvalidDataException($"Invalid hex {hex} in {field}.");
            set.Add(hex);
        }
        return set.ToArray();
    }

    private static void ValidateAuthoredBy(string? authoredBy)
    {
        if (authoredBy is not ("human" or "agent"))
            throw new InvalidDataException($"authored_by must be 'human' or 'agent' (got '{authoredBy}').");
    }

    private static void ValidateAssetPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)
            || !path.StartsWith("res://", StringComparison.Ordinal)
            || path.Contains("..", StringComparison.Ordinal)
            || path.Contains('\\', StringComparison.Ordinal))
            throw new InvalidDataException($"Invalid asset_path '{path}': must start with 'res://' and contain no '..' or backslashes.");
    }
}
