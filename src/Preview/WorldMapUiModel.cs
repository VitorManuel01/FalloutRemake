using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

public enum WorldMapTerrain
{
    Desert,
    Mountain,
    City
}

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
    bool ArrivedAtTarget);

/// <summary>
/// UI-facing World Map contract so <see cref="WorldMapWindow"/> renders real Fallout 2 tiles, clock,
/// fog-of-war quadrants and marching now, and plugs directly into <c>Runtime/WorldMap*</c> when merged.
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
    public const int WorldWidth = 1400;
    public const int WorldHeight = 1500;
    public const int QuadrantSize = 50;
    public const int TicksPerHour = 36000;
    // Fallout 2 default start date: July 25, 2241 08:00 (offset relative to GameTime ticks).
    public static readonly DateTime ClassicEpoch = new(2241, 7, 25, 8, 0, 0, DateTimeKind.Utc);

    // Classic march speed on the visual canvas (world pixels per real second) and hours per 50px quadrant.
    private const float VisualPixelsPerSecond = 88f;
    private const double DesertHoursPerQuadrant = 2.5;
    private const double MountainHoursPerQuadrant = 4.5;

    private readonly List<WorldMapAreaEntry> _areas;
    private readonly HashSet<(int Col, int Row)> _explored = new();
    private readonly Func<long> _readGameTime;
    private readonly Action<int>? _advanceGameTicks;
    private long _localFallbackTicks;

    public Vector2 PlayerPosition { get; private set; }
    public Vector2? TargetPosition { get; private set; }
    public bool IsMarching => TargetPosition.HasValue;
    public double TotalHoursMarched { get; private set; }
    public long GameTimeTicks => _readGameTime();
    public IReadOnlyList<WorldMapAreaEntry> Areas => _areas;
    public IReadOnlyCollection<(int Col, int Row)> ExploredQuadrants => _explored;

    public WorldMapAreaEntry? CurrentArea => _areas
        .Where(a => a.Discovered && a.WorldPos.DistanceTo(PlayerPosition) <= a.Radius + 10f)
        .OrderBy(a => a.WorldPos.DistanceTo(PlayerPosition))
        .FirstOrDefault();

    public PreviewWorldMapSession(
        IEnumerable<WorldMapAreaEntry> areas,
        Vector2 startPosition,
        Func<long>? readGameTime = null,
        Action<int>? advanceGameTicks = null)
    {
        _areas = areas.ToList();
        PlayerPosition = ClampWorld(startPosition);
        _readGameTime = readGameTime ?? (() => _localFallbackTicks);
        _advanceGameTicks = advanceGameTicks;
        RevealAround(PlayerPosition, radiusQuadrants: 1);
    }

    public static PreviewWorldMapSession CreateForPrologue(
        GameData? data,
        MapCatalog? mapCatalog,
        Func<long>? readGameTime = null,
        Action<int>? advanceGameTicks = null)
    {
        List<WorldMapAreaEntry> parsed = ParsePrologueAreas(data, mapCatalog);
        WorldMapAreaEntry arroyo = parsed.FirstOrDefault(a => a.AreaId == 0)
            ?? new WorldMapAreaEntry(0, "Arroyo", new Vector2(184, 133), 24f, 156, 370, true, true, DefaultArroyoEntrances());
        return new PreviewWorldMapSession(parsed, arroyo.WorldPos, readGameTime, advanceGameTicks);
    }

    public void SetTarget(Vector2 worldPos)
    {
        Vector2 clamped = ClampWorld(worldPos);
        if (clamped.DistanceTo(PlayerPosition) < 2f)
        {
            TargetPosition = null;
            return;
        }
        TargetPosition = clamped;
    }

    public void SetTargetArea(int areaId)
    {
        WorldMapAreaEntry? area = _areas.FirstOrDefault(a => a.AreaId == areaId && a.Discovered);
        if (area != null) SetTarget(area.WorldPos);
    }

    public void StopMarch() => TargetPosition = null;

    public WorldMapTerrain TerrainAt(Vector2 worldPos)
    {
        // Northern mountain range lies around the upper coastal belt and northeast pass between Arroyo and Klamath.
        if (worldPos.Y < 95f || (worldPos.X is > 250f and < 325f && worldPos.Y < 150f))
            return WorldMapTerrain.Mountain;
        if (_areas.Any(a => a.Discovered && a.WorldPos.DistanceTo(worldPos) <= a.Radius))
            return WorldMapTerrain.City;
        return WorldMapTerrain.Desert;
    }

    public WorldMapStepResult AdvanceMarch(double realDeltaSeconds)
    {
        if (!TargetPosition.HasValue || realDeltaSeconds <= 0)
            return new(PlayerPosition, 0, 0, 0, TerrainAt(PlayerPosition), CurrentArea, false);

        Vector2 target = TargetPosition.Value;
        Vector2 delta = target - PlayerPosition;
        float dist = delta.Length();
        float stepPx = Math.Min(dist, (float)(VisualPixelsPerSecond * realDeltaSeconds));
        bool arrived = stepPx >= dist - 0.5f;
        Vector2 next = arrived ? target : PlayerPosition + delta.Normalized() * stepPx;

        WorldMapTerrain terrain = TerrainAt(next);
        double hoursPerQuad = terrain == WorldMapTerrain.Mountain ? MountainHoursPerQuadrant : DesertHoursPerQuadrant;
        double hours = (stepPx / QuadrantSize) * hoursPerQuad;
        int ticks = Math.Max(1, (int)Math.Round(hours * TicksPerHour));

        PlayerPosition = ClampWorld(next);
        if (arrived) TargetPosition = null;

        int newlyRevealed = RevealAround(PlayerPosition, radiusQuadrants: 1);
        TotalHoursMarched += hours;
        if (_advanceGameTicks != null) _advanceGameTicks(ticks);
        else _localFallbackTicks += ticks;

        // Mark visited if arriving inside a discovered area circle
        WorldMapAreaEntry? hitArea = CurrentArea;
        if (hitArea != null && !hitArea.Visited)
        {
            int idx = _areas.FindIndex(a => a.AreaId == hitArea.AreaId);
            if (idx >= 0)
            {
                hitArea = hitArea with { Visited = true };
                _areas[idx] = hitArea;
            }
        }
        return new(PlayerPosition, hours, ticks, newlyRevealed, terrain, hitArea, arrived);
    }

    public WorldMapStepResult AdvanceToTargetImmediate()
    {
        double totalHours = 0;
        int totalTicks = 0, totalRevealed = 0;
        WorldMapTerrain lastTerrain = TerrainAt(PlayerPosition);
        WorldMapAreaEntry? arrived = CurrentArea;
        for (int guard = 0; guard < 200 && IsMarching; guard++)
        {
            WorldMapStepResult step = AdvanceMarch(0.25);
            totalHours += step.HoursElapsed;
            totalTicks += step.TicksElapsed;
            totalRevealed += step.QuadrantsRevealed;
            lastTerrain = step.Terrain;
            arrived = step.ArrivedArea;
        }
        return new(PlayerPosition, totalHours, totalTicks, totalRevealed, lastTerrain, arrived, !IsMarching);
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

    private int RevealAround(Vector2 pos, int radiusQuadrants)
    {
        int cx = Math.Clamp((int)(pos.X / QuadrantSize), 0, WorldWidth / QuadrantSize - 1);
        int cy = Math.Clamp((int)(pos.Y / QuadrantSize), 0, WorldHeight / QuadrantSize - 1);
        int added = 0;
        for (int dy = -radiusQuadrants; dy <= radiusQuadrants; dy++)
        {
            for (int dx = -radiusQuadrants; dx <= radiusQuadrants; dx++)
            {
                int qx = cx + dx, qy = cy + dy;
                if (qx is < 0 or >= WorldWidth / QuadrantSize || qy is < 0 or >= WorldHeight / QuadrantSize) continue;
                if (_explored.Add((qx, qy))) added++;
            }
        }
        return added;
    }

    private static Vector2 ClampWorld(Vector2 p) => new(Math.Clamp(p.X, 8f, WorldWidth - 8f), Math.Clamp(p.Y, 8f, WorldHeight - 8f));

    private static List<WorldMapAreaEntry> ParsePrologueAreas(GameData? data, MapCatalog? mapCatalog)
    {
        if (data != null)
        {
            try
            {
                string text = Encoding.Latin1.GetString(data.Read("data/city.txt").Bytes);
                List<WorldMapAreaEntry> all = ParseCityTxt(text, mapCatalog);
                // PRL-05 prologue scope: Arroyo discovered/visited + Klamath as initial destination.
                var prologue = new List<WorldMapAreaEntry>();
                foreach (WorldMapAreaEntry a in all)
                {
                    if (a.AreaId == 0) prologue.Add(a with { Discovered = true, Visited = true });
                    else if (a.AreaId == 2) prologue.Add(a with { Discovered = true, Visited = false });
                }
                if (prologue.Count >= 2) return prologue;
            }
            catch (Exception) { }
        }

        return new List<WorldMapAreaEntry>
        {
            new(0, "Arroyo", new Vector2(184, 133), 24f, 156, 370, Discovered: true, Visited: true, DefaultArroyoEntrances()),
            new(2, "Klamath", new Vector2(373, 122), 28f, 158, 377, Discovered: true, Visited: false, new[]
            {
                new WorldMapEntranceEntry(0, "Klamath Downtown", 9, new Vector2(309, 203), true)
            })
        };
    }

    private static WorldMapEntranceEntry[] DefaultArroyoEntrances() => new[]
    {
        new WorldMapEntranceEntry(0, "Arroyo Bridge", 5, new Vector2(350, 275), true),
        new WorldMapEntranceEntry(1, "Arroyo Village", 4, new Vector2(280, 175), true),
        new WorldMapEntranceEntry(2, "Arroyo Temple", 126, new Vector2(200, 90), true),
        new WorldMapEntranceEntry(3, "Arroyo Wilderness", 35, new Vector2(100, 150), true)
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
                            entrances.Add(new WorldMapEntranceEntry(idx, lookup, mapId, new Vector2(ex, ey), on || curId == 0 && mapId == 35));
                    }
                }
            }
        }
        Flush();
        return result;
    }
}
