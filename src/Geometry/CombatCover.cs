using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Geometry;

public enum CoverHeight { Low, Tall }
public enum CoverKind { None, Half, Full, Corner }

/// <summary>Explicit authored bounds in HexCenter world units, not height inferred from MAP elevation, FID or flags.</summary>
public sealed record CoverSurface(string SourceKey, int Hex, int Elevation, CoverHeight Height, SightPoint Center, SightPoint HalfSize);
public sealed record CoverResult(CoverKind Kind, IReadOnlyList<string> Sources)
{
    public static readonly CoverResult None = new(CoverKind.None, Array.Empty<string>());
}

/// <summary>
/// Directional protection by sources adjacent to the defender. These reference-body samples describe the optional
/// modern rule, independently of CE's tile-level shot blockers and its existing prone modifiers.
/// </summary>
public sealed class CombatCoverProfile
{
    public const int MaxSurfaces = 4096;
    public const double EyeHeight = 1.5, AimHeight = 1.0, LowerHeight = .2, BodyRadius = .25;
    private readonly Dictionary<(int Elevation, int Hex), CoverSurface[]> _byHex;
    public IReadOnlyList<CoverSurface> Surfaces { get; }

    public CombatCoverProfile(IEnumerable<CoverSurface> surfaces)
    {
        ArgumentNullException.ThrowIfNull(surfaces);
        var rows = surfaces.Take(MaxSurfaces + 1).ToArray();
        if (rows.Length > MaxSurfaces) throw new ArgumentException("Cover profile exceeds its surface limit.", nameof(surfaces));
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var surface in rows)
        {
            if (surface == null || string.IsNullOrWhiteSpace(surface.SourceKey) || !keys.Add(surface.SourceKey)
                || !HexNavigation.Valid(surface.Hex) || surface.Elevation is < 0 or > 2
                || surface.Height is < CoverHeight.Low or > CoverHeight.Tall)
                throw new ArgumentException("Invalid or duplicate cover source.", nameof(surfaces));
            // Reuse the finite AABB validator; positive extent is required for an obstacle.
            _ = SightOcclusion.Intersects(surface.Center, surface.Center, surface.Center, surface.HalfSize);
            bool FiniteEnds(double center, double half) => double.IsFinite(center - half) && double.IsFinite(center + half);
            if (surface.HalfSize.X <= 0 || surface.HalfSize.Y <= 0 || surface.HalfSize.Z <= 0
                || !FiniteEnds(surface.Center.X, surface.HalfSize.X) || !FiniteEnds(surface.Center.Y, surface.HalfSize.Y)
                || !FiniteEnds(surface.Center.Z, surface.HalfSize.Z)
                || surface.Center.Y - surface.HalfSize.Y > LowerHeight
                || surface.Height == CoverHeight.Low && (surface.Center.Y + surface.HalfSize.Y > AimHeight
                    || surface.Center.Y + surface.HalfSize.Y <= LowerHeight)
                || surface.Height == CoverHeight.Tall && surface.Center.Y + surface.HalfSize.Y < EyeHeight)
                throw new ArgumentException("Cover bounds do not match their declared reference-body height.", nameof(surfaces));
        }
        Surfaces = Array.AsReadOnly(rows);
        _byHex = rows.GroupBy(s => (s.Elevation, s.Hex)).ToDictionary(g => g.Key,
            g => g.OrderBy(s => s.SourceKey, StringComparer.Ordinal).ToArray());
    }

    public CoverResult Evaluate(int attackerHex, int targetHex, int elevation)
    {
        if (!HexNavigation.Valid(attackerHex) || !HexNavigation.Valid(targetHex) || elevation is < 0 or > 2)
            throw new ArgumentOutOfRangeException(nameof(attackerHex));
        if (attackerHex == targetHex) return CoverResult.None;
        GroundPoint from = FalloutGrid.HexCenter(attackerHex), target = FalloutGrid.HexCenter(targetHex);
        double dx = from.X - target.X, dz = from.Z - target.Z, length = Math.Sqrt(dx * dx + dz * dz);
        var eye = new SightPoint(from.X, EyeHeight, from.Z);
        var aim = new SightPoint(target.X, AimHeight, target.Z);
        var lower = new SightPoint(target.X, LowerHeight, target.Z);
        double sideX = -dz / length * BodyRadius, sideZ = dx / length * BodyRadius;
        var left = new SightPoint(target.X + sideX, AimHeight, target.Z + sideZ);
        var right = new SightPoint(target.X - sideX, AimHeight, target.Z - sideZ);
        CoverKind best = CoverKind.None;
        var sources = new SortedSet<string>(StringComparer.Ordinal);
        int Rank(CoverKind kind) => kind switch { CoverKind.Full => 3, CoverKind.Corner => 2, CoverKind.Half => 1, _ => 0 };
        for (int direction = 0; direction < 6; direction++)
        {
            int? hex = FalloutGrid.Neighbor(targetHex, direction);
            if (hex == null || hex == attackerHex || !_byHex.TryGetValue((elevation, hex.Value), out var surfaces)) continue;
            GroundPoint anchor = FalloutGrid.HexCenter(hex.Value);
            // Behind the defender is not protection from this attacker, even if an oversized box extends forward.
            if ((anchor.X - target.X) * dx + (anchor.Z - target.Z) * dz <= 1e-10) continue;
            foreach (CoverSurface surface in surfaces)
            {
                bool Intersects(SightPoint end) => SightOcclusion.Intersects(eye, end, surface.Center, surface.HalfSize);
                CoverKind kind = surface.Height == CoverHeight.Low
                    ? Intersects(lower) ? CoverKind.Half : CoverKind.None
                    : Intersects(aim) ? CoverKind.Full : Intersects(left) || Intersects(right) ? CoverKind.Corner : CoverKind.None;
                if (kind == CoverKind.None || Rank(kind) < Rank(best)) continue;
                if (Rank(kind) > Rank(best)) { best = kind; sources.Clear(); }
                sources.Add(surface.SourceKey);
            }
        }
        return best == CoverKind.None ? CoverResult.None : new(best, Array.AsReadOnly(sources.ToArray()));
    }
}
