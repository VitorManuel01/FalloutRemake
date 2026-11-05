using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

/// <summary>Ground line under a wall sprite's base, along one world axis. A is the low end along the axis; origin-relative.</summary>
public readonly record struct WallSegment(WallAxis Axis, GroundPoint A, GroundPoint B)
{
    public double From => Axis == WallAxis.X ? A.X : A.Z;
    public double To => Axis == WallAxis.X ? B.X : B.Z;
    public double Perp => Axis == WallAxis.X ? A.Z : A.X;
}

/// <summary>
/// Where an original wall sprite stands on the ground: its base silhouette (lowest opaque pixel per column), placed
/// as CE draws it, projected back through the original screen formula at floor height. In that projection a world-X
/// line climbs a quarter pixel per pixel and a world-Z line drops three quarters, so the base is fitted with those
/// two slopes: one line for a wall, two for a corner or a pilaster.
/// </summary>
public static class WallFootprint
{
    public const double SlopeX = -.25, SlopeZ = .75;
    // Jamb band of the iron arch halves (temple33-36), in pixels above their lowest column.
    public const int ArchJambBand = 14;
    // Splitting the base into two lines must beat one line by this much squared error per column.
    const double CornerPenalty = 2;

    /// <param name="baseBand">When positive, only columns whose base is within this many pixels of the lowest one count:
    /// an iron arch half stands on its jamb, while the rest of its columns end at the arch's underside.</param>
    public static WallSegment[] Of(SpriteSilhouette sprite, int tile, int offsetX, int offsetY, GroundPoint origin, int baseBand = 0)
    {
        var (hx, hy) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(tile));
        // CE object placement: the frame's bottom center sits on the hex center, moved by the shifts and the object offset.
        var (left, top) = sprite.Placement(hx, hy, offsetX, offsetY);
        int lowest = sprite.Bottom.Max();
        var points = Enumerable.Range(0, sprite.Width).Where(x => sprite.Bottom[x] >= 0 && (baseBand <= 0 || sprite.Bottom[x] >= lowest - baseBand)).Select(x => (X: left + x + .5, Y: top + sprite.Bottom[x] + 1.0)).ToArray();
        if (points.Length < 2) return Array.Empty<WallSegment>();
        var best = new List<(double Error, (double Slope, (double X, double Y)[] Points, double B)[] Lines)>();
        foreach (double slope in new[] { SlopeX, SlopeZ })
        {
            var (b, error) = Fit(points, slope);
            best.Add((error, new[] { (slope, points, b) }));
        }
        for (int k = 2; k <= points.Length - 2; k++)
            foreach (var (first, second) in new[] { (SlopeX, SlopeZ), (SlopeZ, SlopeX) })
            {
                var (b1, e1) = Fit(points[..k], first);
                var (b2, e2) = Fit(points[k..], second);
                best.Add((e1 + e2 + CornerPenalty * points.Length, new[] { (first, points[..k], b1), (second, points[k..], b2) }));
            }
        return best.MinBy(b => b.Error).Lines.Select(line =>
        {
            // The base is sampled at pixel centers, from the first to the last column of the line.
            double x0 = line.Points[0].X, x1 = line.Points[^1].X;
            GroundPoint a = Ground(x0, line.Slope * x0 + line.B) - origin, c = Ground(x1, line.Slope * x1 + line.B) - origin;
            WallAxis axis = line.Slope == SlopeX ? WallAxis.X : WallAxis.Z;
            // A fixed slope is exactly one world axis: keep the line straight and ordered along it.
            bool forward = axis == WallAxis.X ? a.X <= c.X : a.Z <= c.Z;
            (a, c) = forward ? (a, c) : (c, a);
            return axis == WallAxis.X ? new WallSegment(axis, a, new GroundPoint(c.X, a.Z)) : new WallSegment(axis, a, new GroundPoint(a.X, c.Z));
        }).ToArray();
    }

    static (double B, double Error) Fit((double X, double Y)[] points, double slope)
    {
        double b = points.Average(p => p.Y - slope * p.X);
        return (b, points.Sum(p => Math.Pow(p.Y - slope * p.X - b, 2)));
    }

    /// <summary>Inverse of <see cref="FalloutGrid.OriginalScreen"/> at floor height.</summary>
    public static GroundPoint Ground(double screenX, double screenY)
    {
        double dx = screenX - 24, dy = screenY - 16;
        double column = (24 * dx - 32 * dy) / 1536, row = (12 * dx + 48 * dy) / 1536;
        return new GroundPoint(column * FalloutGrid.FloorWidth, row * FalloutGrid.FloorDepth);
    }
}
