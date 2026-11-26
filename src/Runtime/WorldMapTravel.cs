using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

public enum WorldMapTerrain { Desert, Mountain, City }

public readonly record struct WorldMapPoint([property: JsonRequired] double X, [property: JsonRequired] double Y)
{
    public double DistanceTo(WorldMapPoint other) => Math.Sqrt(Math.Pow(other.X - X, 2) + Math.Pow(other.Y - Y, 2));
    internal bool Valid => X is >= 8 and <= PrologueWorldMap.Width - 8 && Y is >= 8 and <= PrologueWorldMap.Height - 8;
}

public sealed record SavedWorldMap([property: JsonRequired] WorldMapPoint Position, [property: JsonRequired] bool Active,
    [property: JsonRequired] long TravelTicks, [property: JsonRequired] int[] Explored, WorldMapPoint? Target = null);

public static class PrologueWorldMap
{
    public const int Width = 1400, Height = 1500, Quadrant = 50, TicksPerHour = 36000;
    public const int ArroyoArea = 0, KlamathArea = 2, ToxicCavesArea = 23, Bridge = 5;
    public const int Downtown = 9, Mall = 10, RatCaves = 11, ToxicCaves = 12, TrappingCaves = 13, Grazing = 14, Canyon = 48;
    public static readonly WorldMapPoint Arroyo = new(184, 133), Klamath = new(373, 122);
    public static readonly WorldMapPoint ToxicCavesPosition = new(330, 107);
    /// <summary>Every kla* map of maps.txt (KLA-001); the Toxic Caves are area 23 of city.txt, reached from the world map.</summary>
    public static readonly IReadOnlyList<int> KlamathMaps = Array.AsReadOnly(new[] { Downtown, Mall, RatCaves, ToxicCaves, TrappingCaves, Grazing, Canyon });
    public static readonly IReadOnlyList<int> CampaignMaps = Array.AsReadOnly(ArroyoPrologue.Maps.Concat(KlamathMaps).ToArray());
    private const double ArroyoRadius = 34, KlamathRadius = 38;
    public const float ToxicCavesRadius = 18;

    /// <summary>
    /// city.txt [Area 02] entrance_0..5 (RPU and Vanilla): every entrance has elevation and tile -1, so CE uses the map's
    /// own entering location. Only Downtown starts On; x/y -1 entrances (Rat Caves, Grazing, Canyon) have no town-map button.
    /// </summary>
    public sealed record TownEntrance(int Index, int Map, bool InitiallyOn, bool OnTownMap);
    public static readonly IReadOnlyList<TownEntrance> KlamathEntrances = Array.AsReadOnly(new TownEntrance[]
    {
        new(0, Downtown, true, true), new(1, Mall, false, true), new(2, RatCaves, false, false),
        new(3, TrappingCaves, false, true), new(4, Grazing, false, false), new(5, Canyon, false, false),
    });

    public static int? AreaAt(WorldMapPoint point, bool toxicCavesKnown = false)
    {
        if (point.DistanceTo(Arroyo) <= ArroyoRadius) return ArroyoArea;
        if (toxicCavesKnown && point.DistanceTo(ToxicCavesPosition) <= ToxicCavesRadius) return ToxicCavesArea;
        return point.DistanceTo(Klamath) <= KlamathRadius ? KlamathArea : null;
    }

    internal static bool SupportsEntry(int area, int map) =>
        area == ArroyoArea && map is 4 or Bridge or 126 || area == KlamathArea && KlamathEntrances.Any(e => e.Map == map && e.OnTownMap)
        || area == ToxicCavesArea && map == ToxicCaves;

    /// <summary>The town (city.txt area) whose world map a map's exit grids open, when that area is modeled.</summary>
    internal static int? WorldAreaOf(int map) => map == Bridge ? ArroyoArea
        : map == ToxicCaves ? ToxicCavesArea : KlamathMaps.Contains(map) ? KlamathArea : null;

    public static WorldMapTerrain TerrainAt(WorldMapPoint point)
    {
        // Original Arroyo–Klamath corridor in worldmap.txt, row 2 of the first two 350-pixel tiles.
        if (point.Y is >= 100 and < 150 && point.X is >= 150 and < 400)
            return point.X is >= 250 and < 300 ? WorldMapTerrain.Desert : WorldMapTerrain.Mountain;
        return AreaAt(point) != null ? WorldMapTerrain.City : WorldMapTerrain.Desert;
    }
}

public sealed partial class WorldSession
{
    private SavedWorldMap? _worldMap;
    private readonly HashSet<int> _worldMapExplored = new();

    public bool OnWorldMap => _worldMap?.Active == true;
    public WorldMapPoint WorldMapPosition => _worldMap?.Position ?? PrologueWorldMap.Arroyo;
    public WorldMapPoint? WorldMapTarget => _worldMap?.Target;
    public long WorldMapTravelTicks => _worldMap?.TravelTicks ?? 0;
    public int[] WorldMapExplored => _worldMapExplored.OrderBy(value => value).ToArray();
    public bool WorldMapAreaKnown(int areaId) => areaId is PrologueWorldMap.ArroyoArea or PrologueWorldMap.KlamathArea
        || areaId == PrologueWorldMap.ToxicCavesArea && _knownAreas.Contains(areaId);
    public int? WorldMapAreaAtPosition => PrologueWorldMap.AreaAt(WorldMapPosition, WorldMapAreaKnown(PrologueWorldMap.ToxicCavesArea));

    public bool OpenWorldMap(bool moving)
    {
        if (moving || InCombat || HitPoints <= 0) return false;
        if (OnWorldMap) return true;
        if (!WorldMapExit()) return false;
        BeginWorldMapTravel();
        return true;
    }

    /// <summary>
    /// Opens the World Map from any interior hex of a multi-row Fallout 2 exit grid strip by anchoring onto
    /// the verified <paramref name="anchorHex"/> exit marker so mid-march saves remain canonically valid.
    /// </summary>
    public bool OpenWorldMapAt(int elevation, int anchorHex, bool moving)
    {
        if (moving || InCombat || HitPoints <= 0) return false;
        if (OnWorldMap) return true;
        if (PrologueWorldMap.WorldAreaOf(CurrentMap) is not int area || !WorldMapAreaKnown(area)) return false;
        if (Current.Travel.InspectExitAt(elevation, anchorHex).Status != ExitStatus.WorldMap) return false;
        if (Current.Travel.Location.Elevation != elevation || Current.Travel.Location.Hex != anchorHex)
            Current.Travel.Arrive(new(CurrentMap, elevation, anchorHex, Current.Travel.Location.Rotation));
        BeginWorldMapTravel();
        return true;
    }

    private void BeginWorldMapTravel()
    {
        LeaveSmileyCave(CurrentMap);
        var position = WorldMapEntryPoint();
        _worldMap = new(position, true, WorldMapTravelTicks, Array.Empty<int>());
        ResetSneak();
        RevealWorldMap(position);
        if (WorldMapAreaKnown(PrologueWorldMap.ToxicCavesArea))
            RevealWorldMap(PrologueWorldMap.ToxicCavesPosition);
    }

    public bool SetWorldMapTarget(WorldMapPoint point)
    {
        if (_worldMap is not { Active: true } route || !point.Valid || InCombat || HitPoints <= 0) return false;
        _worldMap = route with { Target = point.DistanceTo(route.Position) >= 2 ? point : null };
        return true;
    }

    public void StopWorldMapTravel()
    {
        if (_worldMap is { Active: true } route) _worldMap = route with { Target = null };
    }

    // A one-pixel subdivision keeps terrain and rounding independent of the window's frame timing.
    public (int Ticks, bool Died) MarchWorldMap(int pixels)
    {
        if (pixels <= 0 || pixels > 100 || InCombat || _worldMap is not { Active: true, Target: { } target } route || HitPoints <= 0) return (0, false);
        int elapsed = 0;
        while (pixels-- > 0 && route.Target != null)
        {
            double distance = route.Position.DistanceTo(target);
            double step = Math.Min(1, distance);
            var next = distance <= 1 ? target : new WorldMapPoint(
                route.Position.X + (target.X - route.Position.X) / distance,
                route.Position.Y + (target.Y - route.Position.Y) / distance);
            double hours = PrologueWorldMap.TerrainAt(next) == WorldMapTerrain.Mountain ? 5.0 : 2.5;
            int ticks = Math.Max(1, (int)Math.Round(step * hours * PrologueWorldMap.TicksPerHour / PrologueWorldMap.Quadrant));
            if (GameTime + ticks >= CriticalRules.GameEndTicks) { StopWorldMapTravel(); break; }
            const int healingPeriod = 3 * PrologueWorldMap.TicksPerHour;
            int untilHeal = healingPeriod - (int)(route.TravelTicks % healingPeriod);
            int beforeHeal = Math.Min(ticks, untilHeal);
            if (AdvanceTime(beforeHeal).Died) { StopWorldMapTravel(); return (elapsed, true); }
            elapsed += beforeHeal;
            route = route with { TravelTicks = route.TravelTicks + beforeHeal };
            _worldMap = route;
            if (beforeHeal == untilHeal)
                _playerDamage = Math.Max(0, _playerDamage - Sheet.HealingRate);
            int remaining = ticks - beforeHeal;
            if (remaining > 0 && AdvanceTime(remaining).Died) { StopWorldMapTravel(); return (elapsed, true); }
            elapsed += remaining;
            route = route with { Position = next, TravelTicks = route.TravelTicks + remaining, Target = distance <= 1 ? null : target };
            _worldMap = route;
            RevealWorldMap(next);
        }
        return (elapsed, false);
    }

    public ActorLocation? EnterWorldMapArea(int areaId, int mapId)
    {
        if (_worldMap is not { Active: true, Target: null } route || InCombat || HitPoints <= 0
            || WorldMapAreaAtPosition != areaId || !PrologueWorldMap.SupportsEntry(areaId, mapId)
            || !_allowed.Contains(mapId)) return null;

        WorldArea area;
        try { area = EnsureArea(mapId); }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or KeyNotFoundException)
        { return null; }
        if (mapId == PrologueWorldMap.Downtown && area.Map.Source.Path != "maps/kladwtwn.map"
            || mapId == PrologueWorldMap.ToxicCaves && area.Map.Source.Path != "maps/klatoxcv.map"
            || areaId == PrologueWorldMap.KlamathArea && !KlamathEntranceOpen(mapId)) return null;
        var entry = area.Travel.Entry();
        if (!area.Travel.CanArrive(entry)) return null;
        area.Travel.Arrive(entry);
        CurrentMap = mapId;
        bool firstVisit = _enteredMaps.Add(mapId);
        _worldMap = route with { Active = false };
        ResetSneak();
        RunKlamathEntry(firstVisit);
        RunRustledHerdArrival();
        RunSmileyTownArrival();
        RunKlamathRestock();
        return entry;
    }

    /// <summary>
    /// A Klamath town-map entrance can be entered when it starts On or its map was entered: CE marks the entrance on every
    /// exit-grid and ladder transition (wmMapMarkMapEntranceState; elevation -1 matches any). load_map does not mark it, but
    /// the only Klamath load_map targets the Grazing Area, which has no town-map button.
    /// </summary>
    public bool KlamathEntranceOpen(int mapId) => PrologueWorldMap.KlamathEntrances.FirstOrDefault(e => e.Map == mapId) is { OnTownMap: true } entrance
        && (entrance.InitiallyOn || _enteredMaps.Contains(mapId));

    private bool WorldMapExit() => PrologueWorldMap.WorldAreaOf(CurrentMap) is int area && WorldMapAreaKnown(area)
        && Current.Travel.InspectExit(false).Status == ExitStatus.WorldMap;

    private WorldMapPoint WorldMapEntryPoint() => PrologueWorldMap.WorldAreaOf(CurrentMap) switch
    {
        PrologueWorldMap.ArroyoArea => PrologueWorldMap.Arroyo,
        PrologueWorldMap.ToxicCavesArea => PrologueWorldMap.ToxicCavesPosition,
        _ => PrologueWorldMap.Klamath,
    };

    private void RevealWorldMap(WorldMapPoint position) => _worldMapExplored.UnionWith(WorldMapVisibleTiles(position));

    private static IEnumerable<int> WorldMapVisibleTiles(WorldMapPoint position)
    {
        int col = (int)position.X / PrologueWorldMap.Quadrant, row = (int)position.Y / PrologueWorldMap.Quadrant;
        const int cols = PrologueWorldMap.Width / PrologueWorldMap.Quadrant;
        const int rows = PrologueWorldMap.Height / PrologueWorldMap.Quadrant;
        for (int y = Math.Max(0, row - 1); y <= Math.Min(rows - 1, row + 1); y++)
            for (int x = Math.Max(0, col - 1); x <= Math.Min(cols - 1, col + 1); x++)
                yield return y * cols + x;
    }

    private SavedWorldMap? CaptureWorldMap() => _worldMap == null ? null : _worldMap with { Explored = WorldMapExplored };

    private void RestoreWorldMap(SavedWorldMap? saved)
    {
        _worldMap = null;
        _worldMapExplored.Clear();
        if (saved == null) return;
        const int size = (PrologueWorldMap.Width / PrologueWorldMap.Quadrant) * (PrologueWorldMap.Height / PrologueWorldMap.Quadrant);
        if (!saved.Position.Valid || saved.Target is { Valid: false } || saved.Target == saved.Position || !saved.Active && saved.Target != null
            || saved.Active && !WorldMapExit() || saved.TravelTicks < 0 || saved.TravelTicks > GameTime - CriticalRules.GameStartTicks
            || saved.Explored is not { Length: > 0 and <= size } || saved.Explored.Any(value => value is < 0 or >= size)
            || saved.TravelTicks == 0 && (saved.Active ? saved.Position != WorldMapEntryPoint()
                : saved.Position != PrologueWorldMap.Arroyo && saved.Position != PrologueWorldMap.Klamath
                    && (saved.Position != PrologueWorldMap.ToxicCavesPosition || !WorldMapAreaKnown(PrologueWorldMap.ToxicCavesArea)))
            || saved.Explored.Distinct().Count() != saved.Explored.Length
            || !WorldMapVisibleTiles(saved.Position).All(saved.Explored.Contains))
            throw new InvalidDataException("Invalid world map travel state.");
        _worldMap = saved with { Explored = Array.Empty<int>() };
        _worldMapExplored.UnionWith(saved.Explored);
    }
}
