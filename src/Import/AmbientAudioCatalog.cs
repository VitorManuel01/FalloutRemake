using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Import;

/// <summary>Ground material categories used for outdoor/indoor footstep pitch and SFX selection.</summary>
public enum TerrainAudioSurface
{
    Stone,
    Dirt,
    WoodBridge,
    Grass
}

/// <summary>
/// Pure .NET resolver for Fallout 2 classic ambient music (<c>sound/music/*.acm</c>), weighted map ambient
/// effects (<c>ambient_sfx</c> in <c>data/maps.txt</c>), outdoor terrain footsteps and UI button SFX.
/// </summary>
public static class AmbientAudioCatalog
{
    public const string ArroyoMusic = "17arroyo";
    public const string CavesMusic = "13carvrn";
    public const string WorldMapMusic = "03wrldmp";
    public const string DesertWindFallback = "wind1";

    public const string UiButtonPress = "sound/sfx/ib1p1xx1.acm";
    public const string UiButtonRelease = "sound/sfx/ib1lu1x1.acm";
    public const string UiBarterConfirm = "sound/sfx/ib2p1xx1.acm";
    public const string UiWorldMapClick = "sound/sfx/ib3p1xx1.acm";

    private static readonly MapAmbientSfx[] ArroyoExteriorDefaultAmbient =
    {
        new("gntlwin1", 25),
        new("gntlwind", 25),
        new("dogbark", 20),
        new("dogbark1", 20),
        new("gustwind", 5),
        new("gustwin1", 5)
    };

    private static readonly MapAmbientSfx[] CavesDefaultAmbient =
    {
        new("water", 40),
        new("water1", 25),
        new("animal", 25),
        new("pebble", 5),
        new("pebble1", 5)
    };

    /// <summary>Resolves the canonical music track name for a map ID, preferring <c>data/maps.txt</c>.</summary>
    public static string MusicTrackForMap(int mapId, MapCatalog? catalog = null)
    {
        if (catalog != null)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(catalog.Get(mapId).Music))
                    return catalog.Get(mapId).Music!;
            }
            catch (System.IO.InvalidDataException) { }
        }
        return mapId switch
        {
            3 => CavesMusic,
            4 or 5 or 35 or 126 => ArroyoMusic,
            _ => DesertWindFallback
        };
    }

    /// <summary>Resolves the weighted ambient SFX pool for a map ID, preferring <c>data/maps.txt</c>.</summary>
    public static IReadOnlyList<MapAmbientSfx> AmbientPoolForMap(int mapId, MapCatalog? catalog = null)
    {
        if (catalog != null)
        {
            try
            {
                var fromCatalog = catalog.Get(mapId).AmbientSfx;
                if (fromCatalog is { Count: > 0 }) return fromCatalog;
            }
            catch (System.IO.InvalidDataException) { }
        }
        return mapId switch
        {
            3 => CavesDefaultAmbient,
            4 or 5 or 35 or 126 => ArroyoExteriorDefaultAmbient,
            _ => Array.Empty<MapAmbientSfx>()
        };
    }

    /// <summary>Selects a weighted ambient SFX path (<c>sound/sfx/&lt;name&gt;.acm</c>) using <paramref name="roll01"/> in [0, 1).</summary>
    public static string? PickAmbientSfx(IReadOnlyList<MapAmbientSfx>? pool, double roll01, Func<string, bool>? exists = null)
    {
        if (pool == null || pool.Count == 0) return null;
        var candidates = new List<(string Path, int Weight)>(pool.Count);
        int totalWeight = 0;
        foreach (MapAmbientSfx entry in pool)
        {
            if (entry.Weight <= 0 || string.IsNullOrWhiteSpace(entry.Name)) continue;
            string path = $"sound/sfx/{entry.Name.Trim().ToLowerInvariant()}.acm";
            if (exists != null && !exists(path)) continue;
            candidates.Add((path, entry.Weight));
            totalWeight += entry.Weight;
        }
        if (totalWeight <= 0) return null;
        double clamped = Math.Clamp(roll01, 0.0, 0.999999);
        int threshold = (int)(clamped * totalWeight);
        int cursor = 0;
        foreach (var (path, weight) in candidates)
        {
            cursor += weight;
            if (threshold < cursor) return path;
        }
        return candidates[^1].Path;
    }

    /// <summary>Maps map ID (and optional bridge deck flag) to its default terrain footstep surface.</summary>
    public static TerrainAudioSurface SurfaceForMap(int mapId, bool onBridgeDeck = false)
    {
        if (onBridgeDeck) return TerrainAudioSurface.WoodBridge;
        return mapId switch
        {
            3 => TerrainAudioSurface.Stone,
            35 => TerrainAudioSurface.Grass,
            4 or 5 or 126 => TerrainAudioSurface.Dirt,
            _ => TerrainAudioSurface.Dirt
        };
    }

    /// <summary>Resolves classic footstep ACM path and pitch scale for a terrain surface and locomotion gait.</summary>
    public static (string? Path, float PitchScale, float VolumeDb) Footstep(
        TerrainAudioSurface surface, int stepIndex, Func<string, bool> exists, bool running = false, bool sneaking = false)
    {
        ArgumentNullException.ThrowIfNull(exists);
        string primary = (stepIndex & 1) == 0 ? "sound/sfx/footstep.acm" : "sound/sfx/footste1.acm";
        string fallback = (stepIndex & 1) == 0 ? "sound/sfx/footste1.acm" : "sound/sfx/footstep.acm";
        string? path = exists(primary) ? primary : exists(fallback) ? fallback : null;
        float gaitPitch = running ? 1.07f : sneaking ? 0.88f : 1.0f;
        float gaitVol = running ? 2.4f : sneaking ? -6.5f : 0.0f;
        float jitter = ((stepIndex % 3) - 1) * 0.025f;
        return surface switch
        {
            TerrainAudioSurface.WoodBridge => (path, (0.83f + jitter) * gaitPitch, -9.0f + gaitVol),
            TerrainAudioSurface.Grass => (path, (0.93f + jitter) * gaitPitch, -11.5f + gaitVol),
            TerrainAudioSurface.Dirt => (path, (0.90f + jitter) * gaitPitch, -10.5f + gaitVol),
            _ => (path, (1.03f + jitter) * gaitPitch, -11.0f + gaitVol)
        };
    }
}
