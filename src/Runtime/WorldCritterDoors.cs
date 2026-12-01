using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed partial class WorldSession
{
    /// <summary>
    /// The hexes CE's pathfinderFindPath refuses for <paramref name="critter"/> (callback _obj_blocking_at, then canUseDoor):
    /// a hex whose only blockers are unlocked doors stays open to a biped or robotic critter that is not a gecko, which
    /// opens them as it walks; any other blocker stops it.
    /// </summary>
    private Func<int, bool> CritterPathBlocked(HexNavigation navigation, MapObject critter)
    {
        Prototype? prototype = Current.Map.Prototypes.FirstOrDefault(p => p.Pid == critter.Header.Pid);
        CritterPrototypeData? data = prototype == null ? null : CritterPrototypeData.Read(prototype);
        // BODY_TYPE_BIPED 0, BODY_TYPE_ROBOTIC 2; KILL_TYPE_GECKO 15.
        bool usesDoors = data is { BodyType: 0 or 2 } && data.KillType != 15;
        return tile => !navigation.Walkable(tile) && !(usesDoors && UsableDoorsOnly(navigation, tile));
    }

    private bool UsableDoorsOnly(HexNavigation navigation, int tile) => navigation.BlockersAt(tile) is { Count: > 0 } blockers
        && blockers.All(b => b.IsDoor && b.FidType == 2 && Current.Doors.Get(b.Key) is { IsLocked: false });

    /// <summary>CE's route for a critter of the current map to <paramref name="to"/> and the closed doors it opens on the way; null when none.</summary>
    public int[]? CritterRoute(string key, int to, out string[] doors)
    {
        doors = Array.Empty<string>();
        if (Current.Map.AllObjects.FirstOrDefault(o => o.Key == key && o.Header.Pid >> 24 == 1) is not { } source) return null;
        MapObject critter = EffectiveObject(CurrentMap, source);
        HexNavigation navigation = Current.Doors.NavigationForNpc(critter.Header.Elevation, critter.Key);
        int[]? steps = critter.Header.Tile == to ? Array.Empty<int>() : OriginalPathfinder.FindPath(critter.Header.Tile, to, CritterPathBlocked(navigation, critter));
        doors = DoorsOnRun(navigation, critter.Header.Tile, steps);
        return steps;
    }

    /// <summary>The closed doors a run through <paramref name="steps"/> from <paramref name="start"/> walks into (CE _obj_use_door on the way).</summary>
    private string[] DoorsOnRun(HexNavigation navigation, int start, int[]? steps)
        => steps == null ? Array.Empty<string>() : DoorStepsOnRun(navigation, start, steps).Select(d => d.Door).ToArray();

    /// <summary>The closed doors of <see cref="DoorsOnRun"/>, each with the index of the step that walks into its hex.</summary>
    private List<(int Step, string Door)> DoorStepsOnRun(HexNavigation navigation, int start, int[] steps)
    {
        var doors = new List<(int Step, string Door)>();
        int hex = start;
        for (int i = 0; i < steps.Length; i++)
        {
            hex = OriginalPathfinder.TileInDirection(hex, steps[i], 1);
            if (!navigation.Walkable(hex) && UsableDoorsOnly(navigation, hex))
                doors.AddRange(navigation.BlockersAt(hex).Select(b => b.Key).Where(k => !doors.Any(d => d.Door == k)).Select(k => (i, k)));
        }
        return doors;
    }
}
