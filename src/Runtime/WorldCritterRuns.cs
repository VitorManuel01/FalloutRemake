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
/// already stands where the run ends; the run is what the presentation plays to get there. <see cref="Doors"/> are the closed
/// doors it opened on the way (already open in the world), each with the index of the step that walks into its hex.
/// </summary>
public sealed record CritterRun(int Map, string Key, int From, int[] Steps, bool Running, bool LeavesAtEnd)
{
    public IReadOnlyList<(int Step, string Door)> Doors { get; init; } = Array.Empty<(int, string)>();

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

    private void RecordCritterRun(string key, int from, int[]? steps, bool running, bool leavesAtEnd,
        IReadOnlyList<(int Step, string Door)>? doors = null)
    {
        if (steps is { Length: > 0 }) _critterRuns[(CurrentMap, key)] = new CritterRun(CurrentMap, key, from, steps, running, leavesAtEnd)
            { Doors = doors ?? Array.Empty<(int, string)>() };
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
    /// no path, or when the path walks into a closed door, unless <paramref name="opens"/> is given and the critter can open
    /// every such door (<see cref="DoorSession.CritterCanOpen"/>): those doors, with the step that enters each, are added to it
    /// for the caller to open (<see cref="WalkCritterTo"/>). Without it nothing on the way is opened (<see cref="CritterRoute"/>).
    /// </summary>
    public int[]? CritterMovePath(string key, int from, int to, IReadOnlyCollection<int>? reserved = null)
        => CritterMovePath(key, from, to, reserved, opens: null);

    private int[]? CritterMovePath(string key, int from, int to, IReadOnlyCollection<int>? reserved, List<(int Step, string Door)>? opens)
    {
        if (Current.Map.AllObjects.FirstOrDefault(o => o.Key == key && o.Header.Pid >> 24 == 1) is not { } source) return null;
        return CritterMovePath(EffectiveObject(CurrentMap, source), from, to, reserved, opens);
    }

    /// <summary>The same move for a critter drawn on the current map whose record is elsewhere (Smoke at home in arvillag).</summary>
    public int[]? CritterMovePath(MapObject critter, int from, int to, IReadOnlyCollection<int>? reserved = null)
        => CritterMovePath(critter, from, to, reserved, opens: null);

    private int[]? CritterMovePath(MapObject critter, int from, int to, IReadOnlyCollection<int>? reserved, List<(int Step, string Door)>? opens)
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
        if (steps.Length == 0) return null;
        var doors = DoorStepsOnRun(navigation, from, steps);
        if (doors.Count == 0) return steps;
        if (opens == null || doors.Any(d => !Current.Doors.CritterCanOpen(d.Door))) return null;
        opens.AddRange(doors);
        return steps;
    }
}
