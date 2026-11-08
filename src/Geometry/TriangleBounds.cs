using System;

namespace FalloutRemake.Geometry;

/// <summary>Triangle/AABB overlap only. A clear box does not establish that its interior is solid material.</summary>
public static class TriangleBounds
{
    public static bool Intersects(SightPoint a, SightPoint b, SightPoint c, SightPoint center, SightPoint half)
    {
        static bool Finite(SightPoint p) => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z);
        if (!Finite(a) || !Finite(b) || !Finite(c) || !Finite(center) || !Finite(half)
            || half.X <= 0 || half.Y <= 0 || half.Z <= 0
            || !Finite(new(center.X + half.X, center.Y + half.Y, center.Z + half.Z))
            || !Finite(new(center.X - half.X, center.Y - half.Y, center.Z - half.Z)))
            throw new ArgumentOutOfRangeException(nameof(half));
        static SightPoint Minus(SightPoint p, SightPoint q) => new(p.X - q.X, p.Y - q.Y, p.Z - q.Z);
        static SightPoint Cross(SightPoint p, SightPoint q) => new(p.Y * q.Z - p.Z * q.Y, p.Z * q.X - p.X * q.Z, p.X * q.Y - p.Y * q.X);
        static double Dot(SightPoint p, SightPoint q) => p.X * q.X + p.Y * q.Y + p.Z * q.Z;
        a = Minus(a, center); b = Minus(b, center); c = Minus(c, center);
        SightPoint ab = Minus(b, a), bc = Minus(c, b), ca = Minus(a, c);
        bool Separated(SightPoint axis)
        {
            // Normalization avoids products of squared coordinate magnitudes. Degenerate axes add no separation.
            double scale = Math.Max(Math.Abs(axis.X), Math.Max(Math.Abs(axis.Y), Math.Abs(axis.Z)));
            if (scale == 0) return false;
            if (!double.IsFinite(scale)) throw new ArgumentOutOfRangeException(nameof(a));
            axis = new(axis.X / scale, axis.Y / scale, axis.Z / scale);
            double pa = Dot(a, axis), pb = Dot(b, axis), pc = Dot(c, axis);
            double radius = half.X * Math.Abs(axis.X) + half.Y * Math.Abs(axis.Y) + half.Z * Math.Abs(axis.Z);
            if (!double.IsFinite(pa) || !double.IsFinite(pb) || !double.IsFinite(pc) || !double.IsFinite(radius))
                throw new ArgumentOutOfRangeException(nameof(a));
            return Math.Min(pa, Math.Min(pb, pc)) > radius || Math.Max(pa, Math.Max(pb, pc)) < -radius;
        }
        var axes = new[] { new SightPoint(1, 0, 0), new SightPoint(0, 1, 0), new SightPoint(0, 0, 1) };
        foreach (var axis in axes) if (Separated(axis)) return false;
        if (Separated(Cross(ab, bc))) return false;
        foreach (var edge in new[] { ab, bc, ca })
            foreach (var axis in axes) if (Separated(Cross(edge, axis))) return false;
        return true;
    }
}
