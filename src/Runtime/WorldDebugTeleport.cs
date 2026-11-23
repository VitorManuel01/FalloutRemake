using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed partial class WorldSession
{
    /// <summary>
    /// Development/QA map teleportation isolated from normal exit-grid progression.
    /// Loads any map available in the game data (expanding the session's loaded area cache on demand),
    /// snaps to a valid walkable landing hex if the requested or default entering tile is obstructed,
    /// clears World Map / Sneak state and runs Arroyo entry hooks when applicable.
    /// </summary>
    public ActorLocation? DebugTeleport(int mapId, int? elevation = null, int? hex = null, int? rotation = null)
    {
        if (InCombat) return null;
        bool wasAllowed = _allowed.Contains(mapId);
        if (!wasAllowed) _allowed.Add(mapId);
        WorldArea target;
        try
        {
            target = EnsureArea(mapId);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or KeyNotFoundException or ArgumentException)
        {
            if (!wasAllowed) _allowed.Remove(mapId);
            return null;
        }

        MapHeader header = target.Map.Prefix.Header;
        int targetElevation = elevation.HasValue && target.Map.Prefix.Layers.Any(l => l.Elevation == elevation.Value)
            ? elevation.Value
            : target.Map.Prefix.Layers.Any(l => l.Elevation == header.EnteringElevation)
                ? header.EnteringElevation
                : target.Map.Prefix.Layers[0].Elevation;

        int desiredHex = hex.HasValue && HexNavigation.Valid(hex.Value) && hex.Value != 0
            ? hex.Value
            : header.EnteringTile;
        int targetRotation = rotation.HasValue ? Math.Clamp(rotation.Value, 0, 5) : Math.Clamp(header.EnteringRotation, 0, 5);

        HexNavigation nav = target.Doors.Navigation(targetElevation);
        int landingHex = ResolveDebugLandingHex(nav, desiredHex);
        if (!HexNavigation.Valid(landingHex) || landingHex == 0) return null;

        var destination = new ActorLocation(mapId, targetElevation, landingHex, targetRotation);
        if (!target.Travel.CanArrive(destination)) return null;

        target.Travel.Arrive(destination);
        if (CurrentMap != mapId) _grazingTorrTimer = null;
        CurrentMap = mapId;
        ResetSneak();
        _programGlobals.Clear();
        RestoreWorldMap(null);
        _enteredMaps.Add(mapId);
        RunArgardenEnter();
        RunSmokeEnter();
        RunKlamathRestock();
        RunGrazingEnter(firstVisit: false);
        return destination;
    }

    private static int ResolveDebugLandingHex(HexNavigation nav, int preferredHex)
    {
        if (HexNavigation.Valid(preferredHex) && preferredHex != 0 && nav.Walkable(preferredHex))
            return preferredHex;

        int seed = HexNavigation.Valid(preferredHex) && preferredHex != 0 ? preferredHex : 20100;
        var visited = new HashSet<int> { seed };
        var queue = new Queue<int>();
        queue.Enqueue(seed);
        int steps = 0;
        while (queue.TryDequeue(out int cur) && steps++ < 4000)
        {
            if (cur != 0 && nav.Walkable(cur) && !nav.IsExit(cur)) return cur;
            for (int d = 0; d < 6; d++)
            {
                if (FalloutGrid.Neighbor(cur, d) is int n && visited.Add(n))
                    queue.Enqueue(n);
            }
        }
        for (int h = 1; h < 40000; h++)
            if (nav.Walkable(h) && !nav.IsExit(h)) return h;
        return -1;
    }
}
