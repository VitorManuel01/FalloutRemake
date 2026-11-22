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
    public ActorLocation Location { get; private set; }
    public TempleTravel(MapDocument map, DoorSession doors)
    {
        _map = map; _doors = doors; _roots = map.ObjectLayers.SelectMany(l => l.Objects).ToArray();
        Location = Entry();
    }
    internal ActorLocation Entry() => new(_map.Prefix.Header.MapIndex, _map.Prefix.Header.EnteringElevation,
        _map.Prefix.Header.EnteringTile, _map.Prefix.Header.EnteringRotation);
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
    public void MoveTo(int hex)
    {
        if (hex == Location.Hex) return;
        HexRoute route = _doors.Navigation(Location.Elevation).FindRoute(Location.Hex, hex);
        if (route.Status != RouteStatus.Ready) throw new InvalidOperationException("Actor movement must follow a valid route on its current elevation.");
        int previous = route.Tiles[^2];
        int rotation = Enumerable.Range(0, 6).Single(d => FalloutGrid.Neighbor(previous, d) == hex);
        Location = Location with { Hex = hex, Rotation = rotation };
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
        MapObject[] exits = _roots.Where(o => o.Header.Elevation == elevation && o.Header.Tile == hex
            && o.Header.Pid is >= 0x05000010 and <= 0x05000017 && (o.Header.Flags & HexNavigation.Hidden) == 0).ToArray();
        if (exits.Length == 0) return new(ExitStatus.NoExit);
        if (!_doors.Navigation(elevation).Walkable(hex)) return new(ExitStatus.Invalid);
        // CE exit grids with destination map -1 or -2 leave for the world/town map (arbridge's full south edge); tile is -1.
        int[] worldExits = exits.Select(e => e.State.TryGetValue("destinationMap", out int m) ? m : 0).ToArray();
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
}
