using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public sealed record WorldMapEntranceEntry(
    int Index,
    string MapLookupName,
    int MapId,
    Vector2 TownMapPos,
    bool Enabled);

public sealed record WorldMapAreaEntry(
    int AreaId,
    string Name,
    Vector2 WorldPos,
    float Radius,
    int TownMapArtIndex,
    int LabelArtIndex,
    bool Discovered,
    bool Visited,
    IReadOnlyList<WorldMapEntranceEntry> Entrances);

public sealed record WorldMapStepResult(
    Vector2 NewPosition,
    double HoursElapsed,
    int TicksElapsed,
    int QuadrantsRevealed,
    WorldMapTerrain Terrain,
    WorldMapAreaEntry? ArrivedArea,
    bool ArrivedAtTarget, bool Died = false);

/// <summary>
/// UI-facing World Map contract so <see cref="WorldMapWindow"/> renders real Fallout 2 tiles, clock,
/// fog-of-war quadrants and marching held by <see cref="WorldSession"/>.
/// </summary>
public interface IWorldMapUiSession
{
    Vector2 PlayerPosition { get; }
    Vector2? TargetPosition { get; }
    bool IsMarching { get; }
    long GameTimeTicks { get; }
    double TotalHoursMarched { get; }
    IReadOnlyList<WorldMapAreaEntry> Areas { get; }
    IReadOnlyCollection<(int Col, int Row)> ExploredQuadrants { get; }
    WorldMapAreaEntry? CurrentArea { get; }

    void SetTarget(Vector2 worldPos);
    void SetTargetArea(int areaId);
    void StopMarch();
    WorldMapStepResult AdvanceMarch(double realDeltaSeconds);
    WorldMapStepResult AdvanceToTargetImmediate();
    WorldMapTerrain TerrainAt(Vector2 worldPos);
}

/// <summary>
/// Parses canonical Fallout 2 <c>data/city.txt</c> coordinates (Arroyo at 184,133; Klamath at 373,122) and
/// drives the PRL-05 prologue World Map skeleton: Arroyo discovered, Klamath as initial destination,
/// 50×50 px explored quadrant grid, proportional game-clock advancement (36,000 ticks/hour) feeding
/// <c>WorldSession.AdvanceTime</c> for timed drugs/poison/natural healing.
/// </summary>
public sealed class PreviewWorldMapSession : IWorldMapUiSession
{
    public const int WorldWidth = PrologueWorldMap.Width;
    public const int WorldHeight = PrologueWorldMap.Height;
    public const int QuadrantSize = PrologueWorldMap.Quadrant;
    public const int TicksPerHour = PrologueWorldMap.TicksPerHour;

    public static readonly DateTime ClassicEpoch = new(2241, 7, 25, 0, 0, 0, DateTimeKind.Utc);
    private const double VisualPixelsPerSecond = 88;
    private readonly List<WorldMapAreaEntry> _areas;
    private readonly WorldSession _world;
    private double _movementBudget;

    public Vector2 PlayerPosition => ToView(_world.WorldMapPosition);
    public Vector2? TargetPosition => _world.WorldMapTarget is { } target ? ToView(target) : null;
    public bool IsMarching => TargetPosition.HasValue;
    public double TotalHoursMarched => _world.WorldMapTravelTicks / (double)TicksPerHour;
    public long GameTimeTicks => _world.GameTime;
    public IReadOnlyList<WorldMapAreaEntry> Areas => _areas;
    public IReadOnlyCollection<(int Col, int Row)> ExploredQuadrants =>
        _world.WorldMapExplored.Select(key => (key % (WorldWidth / QuadrantSize), key / (WorldWidth / QuadrantSize))).ToArray();
    public WorldMapAreaEntry? CurrentArea => _areas.FirstOrDefault(area => area.AreaId == _world.WorldMapAreaAtPosition);

    public PreviewWorldMapSession(WorldSession world, GameData? data, MapCatalog? catalog)
    {
        _world = world;
        _areas = ParsePrologueAreas(data, catalog, _world.WorldMapAreaKnown(PrologueWorldMap.ToxicCavesArea));
        int klamath = _areas.FindIndex(area => area.AreaId == PrologueWorldMap.KlamathArea);
        if (klamath >= 0)
        {
            // KLA-001: a Klamath entrance lights up once its map was entered (CE wmMapMarkMapEntranceState), not only when city.txt starts it On.
            var area = _areas[klamath];
            _areas[klamath] = area with
            {
                Visited = area.Visited || _world.EnteredMaps.Contains(PrologueWorldMap.Downtown),
                Entrances = area.Entrances.Select(e => e with { Enabled = _world.KlamathEntranceOpen(e.MapId) }).ToArray(),
            };
        }
        int caves = _areas.FindIndex(area => area.AreaId == PrologueWorldMap.ToxicCavesArea);
        if (caves >= 0)
            _areas[caves] = _areas[caves] with { Visited = _world.EnteredMaps.Contains(PrologueWorldMap.ToxicCaves) };
    }

    private static Vector2 ToView(WorldMapPoint point) => new((float)point.X, (float)point.Y);
    public void SetTarget(Vector2 position) => _world.SetWorldMapTarget(new(
        Math.Clamp(position.X, 8, WorldWidth - 8), Math.Clamp(position.Y, 8, WorldHeight - 8)));
    public void SetTargetArea(int areaId)
    {
        if (_areas.FirstOrDefault(area => area.AreaId == areaId && area.Discovered) is { } area) SetTarget(area.WorldPos);
    }
    public void StopMarch() { _movementBudget = 0; _world.StopWorldMapTravel(); }
    public WorldMapTerrain TerrainAt(Vector2 position) => PrologueWorldMap.TerrainAt(new(position.X, position.Y));

    public WorldMapStepResult AdvanceMarch(double realDeltaSeconds)
    {
        WorldMapPoint? target = _world.WorldMapTarget;
        int alreadyRevealed = _world.WorldMapExplored.Length;
        (int ticks, bool died) = (0, false);
        if (target.HasValue && double.IsFinite(realDeltaSeconds) && realDeltaSeconds > 0)
        {
            _movementBudget += VisualPixelsPerSecond * Math.Min(realDeltaSeconds, 0.25);
            int pixels = (int)_movementBudget;
            _movementBudget -= pixels;
            (ticks, died) = _world.MarchWorldMap(pixels);
        }
        return new(PlayerPosition, ticks / (double)TicksPerHour, ticks,
            _world.WorldMapExplored.Length - alreadyRevealed, TerrainAt(PlayerPosition), CurrentArea, target == _world.WorldMapPosition && !died, died);
    }
    public WorldMapStepResult AdvanceToTargetImmediate()
    {
        double totalHours = 0;
        int totalTicks = 0, totalRevealed = 0;
        WorldMapTerrain lastTerrain = TerrainAt(PlayerPosition);
        WorldMapAreaEntry? arrived = CurrentArea;
        bool reachedTarget = false;
        for (int guard = 0; guard < 200 && IsMarching; guard++)
        {
            WorldMapStepResult step = AdvanceMarch(0.25);
            totalHours += step.HoursElapsed;
            totalTicks += step.TicksElapsed;
            totalRevealed += step.QuadrantsRevealed;
            lastTerrain = step.Terrain;
            arrived = step.ArrivedArea;
            reachedTarget = step.ArrivedAtTarget;
            if (step.Died) return step with { HoursElapsed = totalHours, TicksElapsed = totalTicks, QuadrantsRevealed = totalRevealed };
        }
        return new(PlayerPosition, totalHours, totalTicks, totalRevealed, lastTerrain, arrived, reachedTarget);
    }

    public static DateTime GameDateTime(long ticks)
    {
        double seconds = Math.Max(0, ticks) / 10.0;
        return ClassicEpoch.AddSeconds(seconds);
    }

    public static int DialFrameForTime(long ticks)
    {
        // wmdial.frm has 24 frames (0..23), representing the 24 hours of the day/night cycle.
        DateTime dt = GameDateTime(ticks);
        return Math.Clamp(dt.Hour, 0, 23);
    }

    private static List<WorldMapAreaEntry> ParsePrologueAreas(GameData? data, MapCatalog? mapCatalog, bool toxicCavesKnown)
    {
        if (data != null)
        {
            try
            {
                string text = Encoding.Latin1.GetString(data.Read("data/city.txt").Bytes);
                List<WorldMapAreaEntry> all = ParseCityTxt(text, mapCatalog);
                var prologue = new List<WorldMapAreaEntry>();
                foreach (WorldMapAreaEntry a in all)
                {
                    if (a.AreaId == 0) prologue.Add(a with { WorldPos = ToView(PrologueWorldMap.Arroyo), Discovered = true, Visited = true });
                    else if (a.AreaId == 2) prologue.Add(a with { WorldPos = ToView(PrologueWorldMap.Klamath), Discovered = true, Visited = false });
                    else if (a.AreaId == PrologueWorldMap.ToxicCavesArea && toxicCavesKnown
                        && a.Entrances.Any(e => e.MapId == PrologueWorldMap.ToxicCaves && e.Enabled))
                        prologue.Add(a with { WorldPos = ToView(PrologueWorldMap.ToxicCavesPosition), Discovered = true });
                }
                if (prologue.Count == (toxicCavesKnown ? 3 : 2)) return prologue;
            }
            catch (Exception) { }
        }

        var areas = new List<WorldMapAreaEntry>
        {
            new(0, "Arroyo", new Vector2(184, 133), 24f, 156, 370, Discovered: true, Visited: true, DefaultArroyoEntrances()),
            new(2, "Klamath", new Vector2(373, 122), 28f, 158, 377, Discovered: true, Visited: false, new[]
            {
                new WorldMapEntranceEntry(0, "Klamath Downtown", 9, new Vector2(309, 203), true)
            })
        };
        if (toxicCavesKnown)
            areas.Add(new(PrologueWorldMap.ToxicCavesArea, "Toxic Caves", ToView(PrologueWorldMap.ToxicCavesPosition),
                PrologueWorldMap.ToxicCavesRadius, -1, -1, Discovered: true, Visited: false, new[]
                {
                    new WorldMapEntranceEntry(0, "Klamath Toxic Caves", PrologueWorldMap.ToxicCaves, new Vector2(345, 230), true)
                }));
        return areas;
    }

    private static WorldMapEntranceEntry[] DefaultArroyoEntrances() => new[]
    {
        new WorldMapEntranceEntry(0, "Arroyo Bridge", 5, new Vector2(350, 275), true),
        new WorldMapEntranceEntry(1, "Arroyo Village", 4, new Vector2(280, 175), true),
        new WorldMapEntranceEntry(2, "Arroyo Temple", 126, new Vector2(200, 90), true),
        new WorldMapEntranceEntry(3, "Arroyo Wilderness", 35, new Vector2(100, 150), false)
    };

    private static List<WorldMapAreaEntry> ParseCityTxt(string text, MapCatalog? mapCatalog)
    {
        var mapLookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (mapCatalog != null)
        {
            foreach (MapCatalogEntry e in mapCatalog.Entries)
                mapLookup[e.Name] = e.Id;
        }
        else
        {
            mapLookup["Arroyo Bridge"] = 5;
            mapLookup["Arroyo Village"] = 4;
            mapLookup["Arroyo Temple"] = 126;
            mapLookup["Arroyo Wilderness"] = 35;
            mapLookup["Arroyo Caves"] = 3;
            mapLookup["Klamath Downtown"] = 9;
            mapLookup["Klamath Toxic Caves"] = PrologueWorldMap.ToxicCaves;
        }

        var result = new List<WorldMapAreaEntry>();
        int? curId = null;
        string name = "";
        Vector2 pos = Vector2.Zero;
        float radius = 24f;
        int townArt = 156, labelArt = 370;
        var entrances = new List<WorldMapEntranceEntry>();

        void Flush()
        {
            if (!curId.HasValue) return;
            result.Add(new WorldMapAreaEntry(curId.Value, name, pos, radius, townArt, labelArt,
                Discovered: curId.Value == 0, Visited: curId.Value == 0, entrances.ToArray()));
        }

        using var sr = new StringReader(text);
        while (sr.ReadLine() is { } raw)
        {
            string line = raw.Split(';')[0].Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('['))
            {
                Flush();
                Match m = Regex.Match(line, @"^\[Area\s+([0-9]{1,3})\]$", RegexOptions.IgnoreCase);
                if (!m.Success) { curId = null; continue; }
                curId = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                name = $"Area {curId.Value}";
                pos = Vector2.Zero;
                radius = 24f;
                townArt = 156;
                labelArt = 370;
                entrances.Clear();
            }
            else if (curId.HasValue && line.IndexOf('=') is int eq && eq > 0)
            {
                string key = line[..eq].Trim().ToLowerInvariant();
                string val = line[(eq + 1)..].Trim();
                if (key == "area_name") name = val;
                else if (key == "world_pos")
                {
                    string[] xy = val.Split(',');
                    if (xy.Length >= 2 && float.TryParse(xy[0].Trim(), out float x) && float.TryParse(xy[1].Trim(), out float y))
                        pos = new Vector2(x, y);
                }
                else if (key == "size")
                {
                    radius = val.Equals("Large", StringComparison.OrdinalIgnoreCase) ? 28f
                        : val.Equals("Small", StringComparison.OrdinalIgnoreCase) ? 18f : 24f;
                }
                else if (key == "townmap_art_idx" && int.TryParse(val, out int ta)) townArt = ta;
                else if (key == "townmap_label_art_idx" && int.TryParse(val, out int la)) labelArt = la;
                else if (key.StartsWith("entrance_", StringComparison.Ordinal))
                {
                    string[] parts = val.Split(',');
                    if (parts.Length >= 4
                        && int.TryParse(key["entrance_".Length..], out int idx)
                        && float.TryParse(parts[1].Trim(), out float ex)
                        && float.TryParse(parts[2].Trim(), out float ey))
                    {
                        bool on = parts[0].Trim().Equals("On", StringComparison.OrdinalIgnoreCase);
                        string lookup = parts[3].Trim();
                        int mapId = mapLookup.TryGetValue(lookup, out int mid) ? mid : -1;
                        if (ex >= 0 && ey >= 0 && mapId >= 0)
                            entrances.Add(new WorldMapEntranceEntry(idx, lookup, mapId, new Vector2(ex, ey), on));
                    }
                }
            }
        }
        Flush();
        return result;
    }
}
