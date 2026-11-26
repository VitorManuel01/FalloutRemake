using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed record ActorLocation([property: JsonRequired] int Map, [property: JsonRequired] int Elevation, [property: JsonRequired] int Hex, [property: JsonRequired] int Rotation);
public enum ExitStatus { Ready, NoExit, Busy, Invalid, Ambiguous, ExternalMap, ReloadRequired, BlockedDestination, UnavailableMap, WorldMap }
public sealed record ExitOption(ExitStatus Status, ActorLocation? Destination = null, IReadOnlyList<string>? SourceKeys = null);

/// <summary>Explicit same-MAP elevation travel, separate from the inspection camera and immutable source.</summary>
public sealed class TempleTravel
{
    public const int WorldMapDestination = -2;
    /// <summary>Fallout 2 CE maps both -2 (World Map) and -1 (Town/World Map on arbridge.map flanks) to World Map travel.</summary>
    public static bool IsWorldMapDestination(int destinationMap) => destinationMap is -1 or -2;
    private readonly MapDocument _map;
    private readonly DoorSession _doors;
    private readonly MapObject[] _roots;
    private readonly Dictionary<int, Prototype> _prototypes;
    private readonly IReadOnlyList<MapObject>[] _laddersByElevation = new IReadOnlyList<MapObject>[3];
    private readonly HashSet<string>[] _ladderKeysByElevation = new HashSet<string>[3];
    private readonly Dictionary<string, MapObject> _laddersByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<(int Elevation, int Tile), MapObject[]> _exitsByElevationAndTile = new();
    public ActorLocation Location { get; private set; }
    internal Action<ActorLocation, IEnumerable<int>>? Walked { get; set; }
    public TempleTravel(MapDocument map, DoorSession doors)
    {
        _map = map; _doors = doors; _roots = map.ObjectLayers.SelectMany(l => l.Objects).ToArray();
        _prototypes = map.Prototypes.ToDictionary(p => p.Pid);
        var laddersByElev = new List<MapObject>[] { new(), new(), new() };
        var exitsByKey = new Dictionary<(int Elevation, int Tile), List<MapObject>>();
        for (int i = 0; i < _roots.Length; i++)
        {
            MapObject o = _roots[i];
            int elev = o.Header.Elevation;
            if ((o.Header.Flags & HexNavigation.Hidden) == 0)
            {
                if (elev is >= 0 and <= 2 && LadderKind(o) != null)
                {
                    laddersByElev[elev].Add(o);
                    _laddersByKey[o.Key] = o;
                }
                if (o.Header.Pid is >= 0x05000010 and <= 0x05000017)
                {
                    var k = (elev, o.Header.Tile);
                    if (!exitsByKey.TryGetValue(k, out List<MapObject>? list))
                        exitsByKey[k] = list = new List<MapObject>(2);
                    list.Add(o);
                }
            }
        }
        for (int e = 0; e < 3; e++)
        {
            _laddersByElevation[e] = Array.AsReadOnly(laddersByElev[e].ToArray());
            var keys = new HashSet<string>(laddersByElev[e].Count, StringComparer.Ordinal);
            foreach (MapObject lad in laddersByElev[e]) keys.Add(lad.Key);
            _ladderKeysByElevation[e] = keys;
        }
        foreach (var pair in exitsByKey)
            _exitsByElevationAndTile[pair.Key] = pair.Value.ToArray();
        Location = Entry();
    }
    internal ActorLocation Entry()
    {
        // Authentic Fallout 2 scripts/artemple.int map_enter_p_proc executes override_map_start(17488 % 200, 87, 0, 5),
        // placing the Chosen One squarely on the central Temple of Trials staircase facing NW (rot 5) toward the doorway.
        if (_map.Prefix.Header.MapIndex == ArroyoSceneryCatalog.TempleMapId
            && _map.Prefix.Header.ScriptIndex == WorldSession.ArTempleMapScriptIndex
            && _map.Prefix.Layers.Any(l => l.Elevation == 0)
            && _doors.Navigation(0).Walkable(ArroyoTempleEntrance.CanonicalStartHex))
            return new(ArroyoSceneryCatalog.TempleMapId, 0, ArroyoTempleEntrance.CanonicalStartHex, ArroyoTempleEntrance.CanonicalStartRotation);
        return new(_map.Prefix.Header.MapIndex, _map.Prefix.Header.EnteringElevation,
            _map.Prefix.Header.EnteringTile, _map.Prefix.Header.EnteringRotation);
    }
    public void Reset() => Location = Entry();
    public bool CanArrive(ActorLocation destination) => destination.Map == _map.Prefix.Header.MapIndex
        && destination.Elevation is >= 0 and <= 2 && destination.Rotation is >= 0 and <= 5
        && HexNavigation.Valid(destination.Hex) && destination.Hex != 0
        && _map.Prefix.Layers.Any(l => l.Elevation == destination.Elevation)
        && _doors.Navigation(destination.Elevation).Walkable(destination.Hex);
    public void Arrive(ActorLocation destination)
    {
        if (!CanArrive(destination)) throw new InvalidDataException("Arrival must target a present, walkable position on this map.");
        Location = destination;
    }
    public void MoveTo(int hex) => MoveTo(hex, Array.Empty<int>());

    internal void MoveTo(int hex, IEnumerable<int> routeAhead)
    {
        if (hex == Location.Hex) return;
        HexRoute route = _doors.Navigation(Location.Elevation).FindRoute(Location.Hex, hex);
        if (route.Status != RouteStatus.Ready) throw new InvalidOperationException("Actor movement must follow a valid route on its current elevation.");
        for (int i = Walked == null ? route.Tiles.Length - 1 : 1; i < route.Tiles.Length; i++)
        {
            int previous = route.Tiles[i - 1], next = route.Tiles[i];
            int rotation = Enumerable.Range(0, 6).Single(d => FalloutGrid.Neighbor(previous, d) == next);
            Location = Location with { Hex = next, Rotation = rotation };
            Walked?.Invoke(Location, route.Tiles.Skip(i + 1).Concat(routeAhead));
        }
    }
    public ExitOption InspectExit(bool moving)
    {
        if (moving) return new(ExitStatus.Busy);
        return InspectExitAt(Location.Elevation, Location.Hex);
    }
    public ExitOption InspectExitAt(int elevation, int hex)
    {
        if (elevation is < 0 or > 2 || !HexNavigation.Valid(hex) || !_map.Prefix.Layers.Any(l => l.Elevation == elevation))
            return new(ExitStatus.Invalid);
        if (!_exitsByElevationAndTile.TryGetValue((elevation, hex), out MapObject[]? exits) || exits.Length == 0)
            return new(ExitStatus.NoExit);
        if (!_doors.Navigation(elevation).Walkable(hex)) return new(ExitStatus.Invalid);
        // CE exit grids with destination map -1 or -2 leave for the world/town map (arbridge's full south edge); tile is -1.
        // CE mapSetTransition rewrites map 0 to -2, so exit grids aimed at map 0 (kladwtwn's west edge) also open the world map.
        // The world map itself is PRL-05: this only reports the exit, it never moves the actor.
        int[] worldExits = exits.Select(e => !e.State.TryGetValue("destinationMap", out int m) ? int.MinValue
            : m == 0 ? WorldMapDestination : m).ToArray();
        if (worldExits.All(IsWorldMapDestination) && exits.All(e => ((e.Header.Fid >> 24) & 15) == 5))
            return new(ExitStatus.WorldMap, null, Array.AsReadOnly(exits.Select(o => o.Key).ToArray()));
        if (worldExits.Any(IsWorldMapDestination)) return new(ExitStatus.Ambiguous);
        var destinations = new List<ActorLocation>();
        foreach (MapObject exit in exits)
        {
            if (((exit.Header.Fid >> 24) & 15) != 5
                || !exit.State.TryGetValue("destinationMap", out int map)
                || !exit.State.TryGetValue("destinationElevation", out int destinationElevation)
                || !exit.State.TryGetValue("destinationTile", out int destinationHex)
                || !exit.State.TryGetValue("destinationRotation", out int rotation)
                || destinationElevation is < 0 or > 2 || !HexNavigation.Valid(destinationHex) || destinationHex == 0 || rotation is < 0 or > 5)
                return new(ExitStatus.Invalid);
            destinations.Add(new ActorLocation(map, destinationElevation, destinationHex, rotation));
        }
        if (destinations.Distinct().Count() != 1) return new(ExitStatus.Ambiguous);
        ActorLocation destination = destinations[0];
        var keys = Array.AsReadOnly(exits.Select(o => o.Key).ToArray());
        if (destination.Map != _map.Prefix.Header.MapIndex) return new(ExitStatus.ExternalMap, destination, keys);
        // CE reloads the MAP for a transition to the same elevation. That lifecycle is outside this subset.
        if (destination.Elevation == elevation) return new(ExitStatus.ReloadRequired, destination, keys);
        if (!_map.Prefix.Layers.Any(l => l.Elevation == destination.Elevation)
            || !_doors.Navigation(destination.Elevation).Walkable(destination.Hex))
            return new(ExitStatus.BlockedDestination, destination, keys);
        return new(ExitStatus.Ready, destination, keys);
    }
    public ExitOption UseExit(bool moving)
    {
        ExitOption option = InspectExit(moving);
        if (option.Status == ExitStatus.Ready) Location = option.Destination!;
        return option;
    }

    /// <summary>The unscripted stairs and ladders of this elevation (KLA-001): their keys, for presentation and reports.</summary>
    public IReadOnlyList<MapObject> Ladders(int elevation) =>
        elevation is >= 0 and <= 2 ? _laddersByElevation[elevation] : Array.Empty<MapObject>();

    /// <summary>O(1) lookup for whether <paramref name="key"/> is an unscripted stair/ladder on <paramref name="elevation"/>.</summary>
    public bool IsLadder(int elevation, string key) =>
        elevation is >= 0 and <= 2 && _ladderKeysByElevation[elevation].Contains(key);

    private int? LadderKind(MapObject o) => o.Header.Pid >> 24 == 2 && _prototypes.TryGetValue(o.Header.Pid, out Prototype? p)
        && p.Type == 2 && p.Subtype is 1 or 3 or 4 ? p.Subtype : null;

    /// <summary>
    /// CE _obj_use on scenery stairs (subtype 1) and ladders (3 up, 4 down) without a use_p_proc: the built tile packs
    /// tile (bits 0-25), rotation (26-28) and elevation (29-31); -1 means no destination. A ladder whose map is not 0, or
    /// stairs whose map is positive, set a map transition (with the packed rotation); otherwise the actor moves on this map
    /// and keeps its rotation. The actor must stand next to the object, on its elevation.
    /// </summary>
    public ExitOption InspectLadder(string key, bool moving)
    {
        if (moving) return new(ExitStatus.Busy);
        if (!_laddersByKey.TryGetValue(key, out MapObject? ladder) || LadderKind(ladder) is not int kind
            || (ladder.Header.Flags & HexNavigation.Hidden) != 0
            || ladder.Header.Elevation != Location.Elevation) return new(ExitStatus.NoExit);
        var keys = Array.AsReadOnly(new[] { ladder.Key });
        // A script's use_p_proc may override the default use (CE scriptOverrides); scripted ladders are outside this subset.
        if (ladder.Header.Sid != -1 || !ladder.State.TryGetValue("destinationBuiltTile", out int built) || built == -1
            || !ladder.State.TryGetValue("destinationMap", out int map)) return new(ExitStatus.Invalid, null, keys);
        if (FalloutGrid.Distance(Location.Hex, ladder.Header.Tile) > 1) return new(ExitStatus.NoExit, null, keys);
        int hex = built & 0x3FFFFFF, rotation = (built >> 26) & 7, elevation = (built >> 29) & 7;
        if (elevation > 2 || !HexNavigation.Valid(hex) || hex == 0) return new(ExitStatus.Invalid, null, keys);
        bool transition = kind == 1 ? map > 0 : map != 0;
        if (transition)
        {
            // Negative maps (-1 town map, -2 world map) from a ladder are not modeled.
            if (map < 0 || rotation > 5) return new(ExitStatus.Invalid, null, keys);
            var external = new ActorLocation(map, elevation, hex, rotation);
            return map != _map.Prefix.Header.MapIndex ? new(ExitStatus.ExternalMap, external, keys)
                : CanArrive(external) && elevation != Location.Elevation ? new(ExitStatus.Ready, external, keys) : new(ExitStatus.ReloadRequired, external, keys);
        }
        var destination = new ActorLocation(_map.Prefix.Header.MapIndex, elevation, hex, Location.Rotation);
        return CanArrive(destination) ? new(ExitStatus.Ready, destination, keys) : new(ExitStatus.BlockedDestination, destination, keys);
    }

    public ExitOption UseLadder(string key, bool moving)
    {
        ExitOption option = InspectLadder(key, moving);
        if (option.Status == ExitStatus.Ready) Location = option.Destination!;
        return option;
    }
}
