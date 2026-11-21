using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// One animate_move_obj_to_tile a verified script started: the critter goes from <paramref name="From"/> through
/// <paramref name="Steps"/> (rotations). <paramref name="Running"/> is the opcode's flag (1 = run). With
/// <paramref name="LeavesAtEnd"/> the script takes the critter off the map once it arrives (Nagor). The world state
/// already stands where the run ends; the run is what the presentation plays to get there.
/// </summary>
public sealed record CritterRun(int Map, string Key, int From, int[] Steps, bool Running, bool LeavesAtEnd)
{
    /// <summary>The hexes of the run, <see cref="From"/> first.</summary>
    public int[] Tiles()
    {
        var tiles = new int[Steps.Length + 1];
        tiles[0] = From;
        for (int i = 0; i < Steps.Length; i++) tiles[i + 1] = OriginalPathfinder.TileInDirection(tiles[i], Steps[i], 1);
        return tiles;
    }
}

public sealed partial class WorldSession
{
    // The runs started since the presentation last took them (the latest per critter); presentation only, never saved.
    private readonly Dictionary<(int Map, string Key), CritterRun> _critterRuns = new();

    private void RecordCritterRun(string key, int from, int[]? steps, bool running, bool leavesAtEnd)
    {
        if (steps is { Length: > 0 }) _critterRuns[(CurrentMap, key)] = new CritterRun(CurrentMap, key, from, steps, running, leavesAtEnd);
    }

    /// <summary>The runs of the current map started since the last call (Nagor leaving, acvillgr's flight).</summary>
    public CritterRun[] TakeCritterRuns()
    {
        CritterRun[] runs = _critterRuns.Values.Where(r => r.Map == CurrentMap).OrderBy(r => r.Key, StringComparer.Ordinal).ToArray();
        _critterRuns.Clear();
        return runs;
    }

    /// <summary>
    /// CE animateMoveObjectToTile for a critter of the current map standing at <paramref name="from"/> (its drawn hex,
    /// which may differ from its map hex while presentation moves it): the pathfinder with a5 = 0, so a blocked end hex
    /// is not refused but not entered either (the run stops next to it). The dude's hex and the hexes other critters stand on
    /// (where the world keeps them) block, and so do <paramref name="reserved"/> ones (the walker's route). Null when CE finds
    /// no path, or when the path walks into a closed door (opening it is not modelled, <see cref="CritterRoute"/>).
    /// </summary>
    public int[]? CritterMovePath(string key, int from, int to, IReadOnlyCollection<int>? reserved = null)
    {
        if (Current.Map.AllObjects.FirstOrDefault(o => o.Key == key && o.Header.Pid >> 24 == 1) is not { } source) return null;
        return CritterMovePath(EffectiveObject(CurrentMap, source), from, to, reserved);
    }

    /// <summary>The same move for a critter drawn on the current map whose record is elsewhere (Smoke at home in arvillag).</summary>
    public int[]? CritterMovePath(MapObject critter, int from, int to, IReadOnlyCollection<int>? reserved = null)
    {
        string key = critter.Key;
        HexNavigation navigation = Current.Doors.NavigationForNpc(critter.Header.Elevation, critter.Key);
        Func<int, bool> path = CritterPathBlocked(navigation, critter);
        bool sameLevel = critter.Header.Elevation == Location.Elevation;
        var occupied = Current.Map.AllObjects.Where(o => o.Key != key && o.Header.Pid >> 24 == 1).Select(o => EffectiveObject(CurrentMap, o))
            .Where(o => o.Header.Elevation == critter.Header.Elevation && (o.Header.Flags & (HexNavigation.Hidden | HexNavigation.NoBlock)) == 0
                && !IsDefeated(CurrentMap, o.Key) && HexNavigation.Valid(o.Header.Tile)).Select(o => o.Header.Tile).ToHashSet();
        bool Blocked(int tile) => sameLevel && (tile == Location.Hex || reserved?.Contains(tile) == true) || occupied.Contains(tile) || path(tile);
        if (from == to || OriginalPathfinder.FindPath(from, to, Blocked, checkDestination: false) is not { Length: > 0 } steps) return null;
        if (Blocked(to)) steps = steps[..^1];
        return steps.Length == 0 || DoorsOnRun(navigation, from, steps).Length != 0 ? null : steps;
    }
}
