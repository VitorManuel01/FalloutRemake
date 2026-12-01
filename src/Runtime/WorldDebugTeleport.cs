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

        var (canonicalHex, canonicalRot) = ResolveCanonicalElevationEntry(target.Map, mapId, targetElevation);
        int desiredHex = hex.HasValue && HexNavigation.Valid(hex.Value) && hex.Value != 0
            ? hex.Value
            : canonicalHex;
        int targetRotation = rotation.HasValue ? Math.Clamp(rotation.Value, 0, 5) : Math.Clamp(canonicalRot, 0, 5);

        HexNavigation nav = target.Doors.Navigation(targetElevation);
        int landingHex = ResolveDebugLandingHex(target.Map, targetElevation, nav, desiredHex, explicitHex: hex.HasValue && HexNavigation.Valid(hex.Value) && hex.Value != 0);
        if (!HexNavigation.Valid(landingHex) || landingHex == 0) return null;

        var destination = new ActorLocation(mapId, targetElevation, landingHex, targetRotation);
        if (!target.Travel.CanArrive(destination)) return null;

        target.Travel.Arrive(destination);
        if (CurrentMap != mapId) _grazingTorrTimer = null;
        int previousMap = CurrentMap;
        CurrentMap = mapId;
        ResetSneak();
        _programGlobals.Clear();
        RestoreWorldMap(null);
        _enteredMaps.Add(mapId);
        RunArgardenEnter();
        RunSmokeEnter();
        RunKlamathRestock();
        RunGrazingEnter(firstVisit: false);
        EnterKlamathBrahmins(previousMap);
        return destination;
    }

    private static (int Hex, int Rotation) ResolveCanonicalElevationEntry(MapDocument map, int mapId, int targetElevation)
    {
        MapHeader header = map.Prefix.Header;
        if (targetElevation == header.EnteringElevation && HexNavigation.Valid(header.EnteringTile) && header.EnteringTile != 0)
            return (header.EnteringTile, header.EnteringRotation);

        // On non-default elevations (e.g. Temple of Trials Elev 1 & Elev 2), header.EnteringTile belongs to
        // EnteringElevation (often outside the playable walls in the void on other floors!). Prefer the actual
        // intra-map exit-grid destination leading into targetElevation (prioritizing targetElevation - 1 / default floor).
        int bestHex = 0;
        int bestRot = header.EnteringRotation;
        int bestScore = int.MaxValue;
        foreach (ObjectLayer layer in map.ObjectLayers)
        {
            if (layer.Elevation == targetElevation) continue;
            foreach (MapObject obj in layer.Objects)
            {
                if (((obj.Header.Fid >> 24) & 0xF) != 5) continue;
                if (!obj.State.TryGetValue("destinationMap", out int destMap) || destMap != mapId) continue;
                if (obj.State.GetValueOrDefault("destinationElevation") != targetElevation) continue;
                if (!obj.State.TryGetValue("destinationTile", out int destTile) || !HexNavigation.Valid(destTile) || destTile == 0) continue;

                int score = layer.Elevation == targetElevation - 1 ? 0
                    : layer.Elevation == header.EnteringElevation ? 1
                    : 2 + Math.Abs(layer.Elevation - targetElevation);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestHex = destTile;
                    bestRot = obj.State.GetValueOrDefault("destinationRotation");
                }
            }
        }
        if (bestHex != 0)
            return (bestHex, bestRot);

        // Fallback: look for any non-exit walkable tile adjacent to an exit grid on targetElevation itself.
        ObjectLayer? targetLayer = map.ObjectLayers.FirstOrDefault(l => l.Elevation == targetElevation);
        if (targetLayer != null)
        {
            MapObject? exit = targetLayer.Objects.FirstOrDefault(o =>
                ((o.Header.Fid >> 24) & 0xF) == 5 && o.State.ContainsKey("destinationMap") && HexNavigation.Valid(o.Header.Tile) && o.Header.Tile != 0);
            if (exit != null)
                return (exit.Header.Tile, header.EnteringRotation);
        }
        return (header.EnteringTile, header.EnteringRotation);
    }

    private static int ResolveDebugLandingHex(MapDocument map, int elevation, HexNavigation nav, int preferredHex, bool explicitHex)
    {
        MapScrollBounds? bounds = MapScrollBounds.FromMap(map, elevation);
        bool InsideBounds(int h) => bounds == null || bounds.ContainsPlayableHex(h);

        // Collect interior anchors (exits and non-hidden critters) so we detect void hexes trapped outside map walls.
        ObjectLayer? layer = map.ObjectLayers.FirstOrDefault(l => l.Elevation == elevation);
        var anchors = new List<int>();
        if (layer != null)
        {
            foreach (MapObject o in layer.Objects)
            {
                int type = (o.Header.Fid >> 24) & 0xF;
                bool isExit = type == 5 && o.State.ContainsKey("destinationMap");
                bool isVisibleCritter = type == 1 && (o.Header.Flags & 0x00000001) == 0;
                if ((isExit || isVisibleCritter) && HexNavigation.Valid(o.Header.Tile) && o.Header.Tile != 0)
                    anchors.Add(o.Header.Tile);
            }
        }

        bool IsInsidePlayableArea(int h)
        {
            if (!HexNavigation.Valid(h) || h == 0 || !nav.Walkable(h)) return false;
            if (!explicitHex && !InsideBounds(h)) return false;
            if (explicitHex || anchors.Count == 0) return true;
            // Verify the candidate isn't stranded in the unblocked exterior void outside sealed room walls:
            // at least one map exit or critter must lie in the same walkable connected component (or within 2 hexes).
            var reach = nav.ReachableFrom(h);
            for (int i = 0; i < anchors.Count; i++)
            {
                int a = anchors[i];
                if (reach.Distance(a) >= 0) return true;
                for (int d = 0; d < 6; d++)
                    if (FalloutGrid.Neighbor(a, d) is int nb && reach.Distance(nb) >= 0) return true;
            }
            return false;
        }

        if (IsInsidePlayableArea(preferredHex) && (explicitHex || !nav.IsExit(preferredHex)))
            return preferredHex;

        int SearchNear(int seed, bool requireConnected)
        {
            var visited = new HashSet<int> { seed };
            var queue = new Queue<int>();
            queue.Enqueue(seed);
            int steps = 0;
            while (queue.TryDequeue(out int cur) && steps++ < 4000)
            {
                if (cur != 0 && nav.Walkable(cur) && !nav.IsExit(cur) && (!requireConnected || IsInsidePlayableArea(cur)))
                    return cur;
                for (int d = 0; d < 6; d++)
                {
                    if (FalloutGrid.Neighbor(cur, d) is int n && visited.Add(n))
                        queue.Enqueue(n);
                }
            }
            return -1;
        }

        if (HexNavigation.Valid(preferredHex) && preferredHex != 0)
        {
            int nearPreferred = SearchNear(preferredHex, requireConnected: !explicitHex);
            if (nearPreferred > 0) return nearPreferred;
        }

        // Fallback to a valid walkable hex right beside an interior exit or critter anchor (never outside the map!).
        foreach (int anchor in anchors)
        {
            int nearAnchor = SearchNear(anchor, requireConnected: false);
            if (nearAnchor > 0) return nearAnchor;
        }

        int fallback = SearchNear(HexNavigation.Valid(preferredHex) && preferredHex != 0 ? preferredHex : 20100, requireConnected: false);
        if (fallback > 0) return fallback;
        for (int h = 1; h < 40000; h++)
            if (nav.Walkable(h) && !nav.IsExit(h)) return h;
        return -1;
    }
}
