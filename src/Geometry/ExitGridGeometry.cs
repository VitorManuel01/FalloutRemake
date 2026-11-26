using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

/// <summary>
/// Canonical Fallout 2 screen-space footprint for an exit grid prototype (<c>PID 0x05000010..0x05000017</c>),
/// derived directly from <c>art/misc/exitgrd1.frm..exitgrd8.frm</c> dimensions and frame shifts.
/// Maps each exit marker to its true multi-hex ground polygon (3×2, 1×8, and diagonal bands) without
/// altering any MAP records or <see cref="HexNavigation"/> contracts.
/// </summary>
public sealed record ExitGridPolygon(
    string SourceKey,
    int Offset,
    int AnchorHex,
    int Pid,
    int DestinationMap,
    bool IsWorldMap,
    GroundPoint[] GroundCorners,
    (double X, double Y)[] ScreenCorners);

/// <summary>
/// Precomputed elevation-level index of all multi-hex Fallout 2 exit zones, mapping every hex covered by
/// an exit strip (front row and interior/back rows alike) back to its destination group so hovering, clicking,
/// and <c>Alt</c> highlighting cover the entire exit band just like original Fallout 2.
/// </summary>
public sealed class ExitZoneMap
{
    public IReadOnlyList<ExitGridPolygon> Polygons { get; }
    private readonly Dictionary<int, ExitZoneEntry> _hexEntries;

    public readonly record struct ExitZoneEntry(int AnchorHex, int DestinationMap, bool IsWorldMap);

    private ExitZoneMap(IReadOnlyList<ExitGridPolygon> polygons, Dictionary<int, ExitZoneEntry> hexEntries)
    {
        Polygons = polygons;
        _hexEntries = hexEntries;
    }

    public bool ContainsHex(int hex) => _hexEntries.ContainsKey(hex);

    public bool TryGetZone(int hex, out ExitZoneEntry entry) => _hexEntries.TryGetValue(hex, out entry);

    public IEnumerable<int> AllZoneHexes => _hexEntries.Keys;

    /// <summary>
    /// Fast O(zoneSize) check for whether any walkable hex belonging to the exit zone at <paramref name="hex"/>
    /// is reachable under <paramref name="reach"/>.
    /// </summary>
    public bool HasReachableExitFor(int hex, HexNavigation navigation, HexReachability reach)
    {
        if (!_hexEntries.TryGetValue(hex, out ExitZoneEntry zone)) return false;
        foreach (KeyValuePair<int, ExitZoneEntry> kv in _hexEntries)
        {
            if (kv.Value.DestinationMap != zone.DestinationMap) continue;
            int h = kv.Key;
            if (navigation.Walkable(h) && reach.Distance(h) >= 0) return true;
        }
        return false;
    }

    /// <summary>
    /// Resolves a straight-line walk target when the player clicks or hovers any hex inside a multi-row exit grid band.
    /// Computes the globally straightest shortest path from the actor toward <paramref name="clickedHex"/> while
    /// allowing traversal across exit markers belonging to the same exit destination (never crossing other maps' exits
    /// or discovered hazards), then truncates at the first hex of that exit zone. This prevents <see cref="ExitTraversalPolicy.StopAtExits"/>
    /// from turning the front row of an exit band into a wall that forces huge detours around open-sided or wide exit strips,
    /// while preserving exact <see cref="ExitTraversalPolicy.StopAtExits"/> legality on the returned target.
    /// </summary>
    public int? ResolveWalkableExitTarget(
        int clickedHex,
        HexNavigation navigation,
        HexReachability reach,
        Func<int, bool>? extraBlocked = null,
        int? originHex = null)
    {
        if (!_hexEntries.TryGetValue(clickedHex, out ExitZoneEntry zone))
            return originHex == null && reach.Distance(clickedHex) >= 0 ? clickedHex : null;

        int start = originHex ?? reach.Start;
        if (!HexNavigation.Valid(start) || !navigation.Walkable(start)) return null;
        if (start == clickedHex) return start;

        bool IsSameZone(int h) => _hexEntries.TryGetValue(h, out ExitZoneEntry e) && e.DestinationMap == zone.DestinationMap;

        if (navigation.ExitPolicy == ExitTraversalPolicy.StopAtExits && navigation.IsExit(start))
            return IsSameZone(start) ? start : null;

        HexReachability activeReach = originHex == null || originHex.Value == reach.Start
            ? reach
            : navigation.ReachableFrom(start, extraBlocked);

        var reachableZoneHexes = new List<(int Hex, int Dist)>();
        var seedExits = new List<(int Hex, int Dist)>();
        foreach (KeyValuePair<int, ExitZoneEntry> kv in _hexEntries)
        {
            if (kv.Value.DestinationMap != zone.DestinationMap) continue;
            int h = kv.Key;
            if (!navigation.Walkable(h)) continue;
            int d = activeReach.Distance(h);
            if (d < 0) continue;
            reachableZoneHexes.Add((h, d));
            if (navigation.ExitPolicy == ExitTraversalPolicy.StopAtExits && navigation.IsExit(h))
                seedExits.Add((h, d));
        }
        if (reachableZoneHexes.Count == 0) return null;

        bool CanExpand(int h)
        {
            if (navigation.ExitPolicy == ExitTraversalPolicy.StopAtExits && navigation.IsExit(h) && !IsSameZone(h)) return false;
            if (h != start && _hexEntries.TryGetValue(h, out ExitZoneEntry ze) && ze.DestinationMap != zone.DestinationMap) return false;
            if (h != start && navigation.IsHazard(h)) return false;
            return true;
        }

        int? StraightTruncatedTo(int goal)
        {
            if (goal == start) return start;
            if (!navigation.Walkable(goal) || (extraBlocked != null && extraBlocked(goal))) return null;
            if (FalloutGrid.Distance(start, goal) == 1) return IsSameZone(goal) ? goal : null;

            int baseGoalDist = activeReach.Distance(goal);
            var improved = new Dictionary<int, int>(64);
            int GetDist(int t) => improved.TryGetValue(t, out int d) ? d : activeReach.Distance(t);

            int targetDist = baseGoalDist >= 0 ? baseGoalDist : int.MaxValue;
            if (seedExits.Count > 0)
            {
                var pq = new PriorityQueue<int, int>();
                foreach (var (eh, ed) in seedExits)
                {
                    if (ed < targetDist) pq.Enqueue(eh, ed);
                }
                while (pq.TryDequeue(out int current, out int curDist))
                {
                    if (curDist >= targetDist) break;
                    if (curDist != GetDist(current)) continue;
                    if (!CanExpand(current)) continue;
                    int nextDist = curDist + 1;
                    for (int dir = 0; dir < 6; dir++)
                    {
                        if (FalloutGrid.Neighbor(current, dir) is not int next
                            || !navigation.Walkable(next)
                            || (extraBlocked != null && extraBlocked(next))) continue;
                        int prevDist = GetDist(next);
                        if (prevDist >= 0 && prevDist <= nextDist) continue;
                        improved[next] = nextDist;
                        if (next == goal) targetDist = nextDist;
                        else if (nextDist < targetDist) pq.Enqueue(next, nextDist);
                    }
                }
            }
            if (targetDist == int.MaxValue) return null;

            int[] route = HexNavigation.ReconstructStraightestPath(start, goal, targetDist, GetDist, CanExpand);
            for (int i = 1; i < route.Length; i++)
            {
                if (IsSameZone(route[i])) return route[i];
            }
            return route[^1];
        }

        // Primary path: walk dead-straight toward clickedHex, stopping at the very first hex of this exit zone.
        if (StraightTruncatedTo(clickedHex) is int directFront)
            return directFront;

        // Fallback when clickedHex itself is unwalkable (e.g. cliff/wall edge inside the painted exit quad):
        // minimize A* total cost (steps from player + hex distance to click), breaking ties by alignment to start -> clickedHex.
        GroundPoint a = FalloutGrid.HexCenter(start), b = FalloutGrid.HexCenter(clickedHex);
        double dx = b.X - a.X, dz = b.Z - a.Z;
        double lenSq = dx * dx + dz * dz;

        int bestHex = -1;
        int bestTotal = int.MaxValue;
        double bestPerp = double.PositiveInfinity;
        int bestFromPlayer = int.MaxValue;
        int bestToClick = int.MaxValue;
        foreach (var (h, dPlayer) in reachableZoneHexes)
        {
            int dClick = FalloutGrid.Distance(h, clickedHex);
            int total = dPlayer + dClick;
            double perp = 0;
            if (lenSq > 1e-9)
            {
                GroundPoint p = FalloutGrid.HexCenter(h);
                double cross = (p.X - a.X) * dz - (p.Z - a.Z) * dx;
                perp = (cross * cross) / lenSq;
            }
            if (total < bestTotal
                || (total == bestTotal && perp + 1e-6 < bestPerp)
                || (total == bestTotal && Math.Abs(perp - bestPerp) <= 1e-6 && dPlayer < bestFromPlayer)
                || (total == bestTotal && Math.Abs(perp - bestPerp) <= 1e-6 && dPlayer == bestFromPlayer && dClick < bestToClick))
            {
                bestHex = h;
                bestTotal = total;
                bestPerp = perp;
                bestFromPlayer = dPlayer;
                bestToClick = dClick;
            }
        }
        if (bestHex < 0) return null;
        return StraightTruncatedTo(bestHex) ?? bestHex;
    }

    public static ExitZoneMap Build(
        PreviewLayout layout,
        HexNavigation navigation,
        Func<PreviewObject, bool> isValidExit)
    {
        var polygons = new List<ExitGridPolygon>();
        var hexEntries = new Dictionary<int, ExitZoneEntry>();

        foreach (PreviewObject obj in layout.Objects)
        {
            if (obj.Kind != PreviewKind.Exit || obj.Hidden) continue;
            int tile = obj.Source.Header.Tile;
            if (!HexNavigation.Valid(tile) || !isValidExit(obj)) continue;

            int pid = obj.Source.Header.Pid;
            bool hasDestMap = obj.Source.State.TryGetValue("destinationMap", out int rawDestMap);
            bool isWorldMap = hasDestMap && rawDestMap is 0 or -1 or -2;
            int destMap = isWorldMap ? -2 : (hasDestMap ? rawDestMap : int.MinValue);

            var (ax, ay) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(tile));
            (double Dx, double Dy)[] rel = ScreenOffsetsForPid(pid);
            var screenCorners = new (double X, double Y)[rel.Length];
            var groundCorners = new GroundPoint[rel.Length];
            double minSx = double.PositiveInfinity, maxSx = double.NegativeInfinity;
            double minSy = double.PositiveInfinity, maxSy = double.NegativeInfinity;
            for (int i = 0; i < rel.Length; i++)
            {
                double sx = ax + rel[i].Dx;
                double sy = ay + rel[i].Dy;
                screenCorners[i] = (sx, sy);
                if (sx < minSx) minSx = sx;
                if (sx > maxSx) maxSx = sx;
                if (sy < minSy) minSy = sy;
                if (sy > maxSy) maxSy = sy;
                groundCorners[i] = MapScrollBounds.FromOriginalScreen(sx, sy) - layout.Origin;
            }

            polygons.Add(new ExitGridPolygon(obj.Source.Key, obj.Source.Offset, tile, pid, destMap, isWorldMap, groundCorners, screenCorners));

            var entry = new ExitZoneEntry(tile, destMap, isWorldMap);
            hexEntries[tile] = entry;

            // Scan local hex neighborhood covering the screen-space bounding box of this exit grid sprite.
            int anchorCol = tile % 200;
            int anchorRow = tile / 200;
            int minCol = Math.Max(0, anchorCol - 10);
            int maxCol = Math.Min(199, anchorCol + 10);
            int minRow = Math.Max(0, anchorRow - 10);
            int maxRow = Math.Min(199, anchorRow + 10);
            for (int r = minRow; r <= maxRow; r++)
            {
                for (int c = minCol; c <= maxCol; c++)
                {
                    int h = r * 200 + c;
                    var (hx, hy) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(h));
                    if (hx < minSx || hx > maxSx || hy < minSy || hy > maxSy) continue;
                    // ScreenCorners traces the outer pixel silhouette of the exitgrd1..8.frm sprite (~8px beyond
                    // boundary hex centers since each FO2 hex is 32x16px). Inset by 5.0px so ONLY hex centers truly
                    // inside the painted grey/brown strip are indexed (never dry-dirt rows outside the strip!).
                    if (PointInExpandedConvexQuad(hx, hy, screenCorners, marginPx: -5.0))
                    {
                        if (!hexEntries.ContainsKey(h) || navigation.IsExit(h))
                            hexEntries[h] = entry;
                    }
                }
            }
        }

        return new ExitZoneMap(polygons, hexEntries);
    }

    /// <summary>
    /// Exact screen-space polygon offsets (pixels relative to hex center) measured from Fallout 2's
    /// <c>art/misc/exitgrd1.frm</c> through <c>exitgrd8.frm</c>, ordered clockwise in screen space.
    /// </summary>
    public static (double Dx, double Dy)[] ScreenOffsetsForPid(int pid) => pid switch
    {
        // exitgrd1.frm (96x24, shift -32, 11): horizontal 3-hex band extending left
        0x05000010 => new[] { (-80.0, -13.0), (16.0, -13.0), (16.0, 11.0), (-80.0, 11.0) },
        // exitgrd2.frm (96x24, shift +32, 11): horizontal 3-hex band extending right
        0x05000011 => new[] { (-16.0, -13.0), (80.0, -13.0), (80.0, 11.0), (-16.0, 11.0) },
        // exitgrd3.frm (32x96, shift 0, +83): vertical 8-row band extending downward (e.g. arbridge south)
        0x05000012 => new[] { (-16.0, -13.0), (16.0, -13.0), (16.0, 83.0), (-16.0, 83.0) },
        // exitgrd4.frm (32x96, shift 0, +11): vertical 8-row band extending upward (e.g. arbridge north)
        0x05000013 => new[] { (-16.0, -85.0), (16.0, -85.0), (16.0, 11.0), (-16.0, 11.0) },
        // exitgrd5.frm (127x48, shift -32, 24): diagonal SW band
        0x05000014 => new[] { (-2.0, -24.0), (30.0, 0.0), (-63.0, 24.0), (-95.0, 0.0) },
        // exitgrd6.frm (127x48, shift +16, 12): diagonal NE band
        0x05000015 => new[] { (46.0, -36.0), (78.0, -12.0), (-15.0, 12.0), (-47.0, -12.0) },
        // exitgrd7.frm (111x60, shift +24, 48): diagonal SE band
        0x05000016 => new[] { (14.0, -12.0), (78.0, 34.0), (34.0, 48.0), (-26.0, 3.0) },
        // exitgrd8.frm (111x60, shift -24, 12): diagonal NW band
        0x05000017 => new[] { (-34.0, -48.0), (30.0, -3.0), (-15.0, 11.0), (-74.0, -33.0) },
        // Fallback 1-hex pad
        _ => new[] { (-16.0, -12.0), (16.0, -12.0), (16.0, 12.0), (-16.0, 12.0) }
    };

    private static bool PointInExpandedConvexQuad(double px, double py, (double X, double Y)[] quad, double marginPx)
    {
        // Quad corners are clockwise in screen space (+X right, +Y down), so interior points have cross >= 0.
        // Allow small outward tolerance along edge normals so boundary hex centers are cleanly captured.
        int n = quad.Length;
        for (int i = 0; i < n; i++)
        {
            var a = quad[i];
            var b = quad[(i + 1) % n];
            double ex = b.X - a.X;
            double ey = b.Y - a.Y;
            double len = Math.Sqrt(ex * ex + ey * ey);
            if (len < 1e-6) continue;
            // Clockwise in screen Y-down: interior is on the right of a->b -> ex*(py-ay) - ey*(px-ax) >= 0
            double signedDist = (ex * (py - a.Y) - ey * (px - a.X)) / len;
            if (signedDist < -marginPx) return false;
        }
        return true;
    }
}
