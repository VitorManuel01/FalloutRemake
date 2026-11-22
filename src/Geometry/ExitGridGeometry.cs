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
    /// Resolves a walk target when the player clicks or hovers any hex inside a multi-row exit grid band.
    /// If <paramref name="clickedHex"/> is directly reachable, returns it unchanged; if it lies behind the
    /// front line of an exit band (blocked by <see cref="ExitTraversalPolicy.StopAtExits"/>), resolves the
    /// closest reachable front-row exit hex sharing the same destination so the character walks straight in
    /// and triggers the exit immediately upon stepping onto the band.
    /// </summary>
    public int? ResolveWalkableExitTarget(int clickedHex, HexNavigation navigation, HexReachability reach)
    {
        if (reach.Distance(clickedHex) >= 0) return clickedHex;
        if (!_hexEntries.TryGetValue(clickedHex, out ExitZoneEntry zone)) return null;

        // Collect all reachable walkable hexes belonging to this same exit destination group (anchors AND interior strip hexes).
        int bestHex = -1;
        int bestToClick = int.MaxValue;
        int bestFromPlayer = int.MaxValue;
        foreach (KeyValuePair<int, ExitZoneEntry> kv in _hexEntries)
        {
            if (kv.Value.DestinationMap != zone.DestinationMap) continue;
            int h = kv.Key;
            if (!navigation.Walkable(h)) continue;
            int distFromPlayer = reach.Distance(h);
            if (distFromPlayer < 0) continue;
            int distToClick = FalloutGrid.Distance(h, clickedHex);
            if (distToClick < bestToClick || (distToClick == bestToClick && distFromPlayer < bestFromPlayer))
            {
                bestHex = h;
                bestToClick = distToClick;
                bestFromPlayer = distFromPlayer;
            }
        }
        return bestHex >= 0 ? bestHex : null;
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
