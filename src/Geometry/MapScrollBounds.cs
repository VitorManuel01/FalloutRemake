using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

/// <summary>
/// Original Fallout 2 camera-scroll and playable-area bounds derived from <c>Scroll Blocker</c>
/// (<c>PID 0x0500000C</c>) markers on a map elevation, matching original <c>tile_scroll_to</c> and
/// Mash's High-Resolution Patch viewport-edge clamping without altering any MAP data.
/// </summary>
public sealed record MapScrollBounds(
    double ScrollMinX,
    double ScrollMaxX,
    double ScrollMinY,
    double ScrollMaxY,
    int BlockerCount)
{
    /// <summary>Fallout 2 Misc Scroll Blocker PID (<c>0x0500000C</c>, decimal <c>83886092</c>).</summary>
    public const int ScrollBlockerPid = 0x0500000C;

    /// <summary>Half-width of classic 640×480 Fallout 2 viewport in original screen pixels.</summary>
    public const double ClassicHalfWidthPx = 320.0;

    /// <summary>Half-height of classic 640×380 playable viewport (above the 100px HUD bar) in original screen pixels.</summary>
    public const double ClassicHalfHeightPx = 190.0;

    /// <summary>
    /// Exact original Fallout 2 screen pixels per 1.0 Godot orthographic camera unit at canonical yaw (-30°)
    /// and pitch (<c>atan(0.4804)</c>): hex rows step (16, 12) px = (0.5, 0.375) ortho units => 32 px/unit.
    /// </summary>
    public const double PixelsPerOrthoUnit = 32.0;

    public double VisibleMinX => ScrollMinX - ClassicHalfWidthPx;
    public double VisibleMaxX => ScrollMaxX + ClassicHalfWidthPx;
    public double VisibleMinY => ScrollMinY - ClassicHalfHeightPx;
    public double VisibleMaxY => ScrollMaxY + ClassicHalfHeightPx;

    public static MapScrollBounds? FromMap(MapDocument map, int elevation)
    {
        ObjectLayer? layer = map.ObjectLayers.FirstOrDefault(l => l.Elevation == elevation);
        return layer == null ? null : FromObjects(layer.Objects);
    }

    public static MapScrollBounds? FromObjects(IEnumerable<MapObject> objects)
    {
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        int count = 0;
        foreach (MapObject obj in objects)
        {
            if (obj.Header.Pid != ScrollBlockerPid || !HexNavigation.Valid(obj.Header.Tile)) continue;
            var (sx, sy) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(obj.Header.Tile));
            if (sx < minX) minX = sx;
            if (sx > maxX) maxX = sx;
            if (sy < minY) minY = sy;
            if (sy > maxY) maxY = sy;
            count++;
        }
        return count >= 4 ? new MapScrollBounds(minX, maxX, minY, maxY, count) : null;
    }

    /// <summary>Exact inverse of <see cref="FalloutGrid.OriginalScreen"/>: screen pixels back to absolute ground coordinates.</summary>
    public static GroundPoint FromOriginalScreen(double sx, double sy)
    {
        double u = sx - 24.0;
        double v = sy - 16.0;
        double col = u / 64.0 - v / 48.0;
        double row = v / 24.0 + col * 0.5;
        return new GroundPoint(col * FalloutGrid.FloorWidth, row * FalloutGrid.FloorDepth);
    }

    /// <summary>
    /// Clamps a camera focus point (relative to <paramref name="mapOrigin"/>) so the orthographic viewport
    /// stays inside the original Fallout 2 visible bounds <c>[VisibleMin..VisibleMax]</c> at any zoom level.
    /// Narrow maps whose visible width/height is smaller than the current viewport center cleanly on the map axis.
    /// </summary>
    public GroundPoint ClampCameraFocus(
        GroundPoint focusRelativeToOrigin,
        GroundPoint mapOrigin,
        double cameraSize,
        double aspectRatio,
        double bottomHudFraction = 0.0)
    {
        double absX = focusRelativeToOrigin.X + mapOrigin.X;
        double absZ = focusRelativeToOrigin.Z + mapOrigin.Z;
        var (sx, sy) = FalloutGrid.OriginalScreen(new GroundPoint(absX, absZ));

        double safeAspect = Math.Clamp(double.IsFinite(aspectRatio) ? aspectRatio : 16.0 / 9.0, 0.5, 4.0);
        double safeSize = Math.Clamp(double.IsFinite(cameraSize) ? cameraSize : 23.0, 4.0, 220.0);
        double halfH = safeSize * PixelsPerOrthoUnit * 0.5;
        double halfW = halfH * safeAspect;
        // Account for the bottom HUD bar slightly reducing playable height so bottom edges match classic FO2.
        double bottomExtra = halfH * 2.0 * Math.Clamp(bottomHudFraction, 0.0, 0.35);

        double minCenterX = VisibleMinX + halfW;
        double maxCenterX = VisibleMaxX - halfW;
        double clampedX = minCenterX > maxCenterX
            ? (VisibleMinX + VisibleMaxX) * 0.5
            : Math.Clamp(sx, minCenterX, maxCenterX);

        double minCenterY = VisibleMinY + halfH;
        double maxCenterY = VisibleMaxY - halfH + bottomExtra;
        double clampedY = minCenterY > maxCenterY
            ? (VisibleMinY + VisibleMaxY) * 0.5
            : Math.Clamp(sy, minCenterY, maxCenterY);

        GroundPoint clampedAbs = FromOriginalScreen(clampedX, clampedY);
        return clampedAbs - mapOrigin;
    }

    /// <summary>
    /// True when <paramref name="tile"/> lies inside the playable map area framed by the Scroll Blockers
    /// (matching Fallout 2's limit preventing the player from walking off into outer void tiles).
    /// </summary>
    public bool ContainsPlayableHex(int tile, double edgeMarginPx = 32.0)
    {
        if (!HexNavigation.Valid(tile)) return false;
        var (sx, sy) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(tile));
        return sx >= VisibleMinX - edgeMarginPx && sx <= VisibleMaxX + edgeMarginPx
            && sy >= VisibleMinY - edgeMarginPx && sy <= VisibleMaxY + edgeMarginPx;
    }
}
