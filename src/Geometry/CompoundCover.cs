using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Geometry;

/// <summary>An authored box, without a separate map identity. Valid bounds do not certify solid material.</summary>
public sealed class CoverVolume
{
    public SightPoint Center { get; }
    public SightPoint HalfSize { get; }
    public CoverVolume(SightPoint center, SightPoint halfSize)
    {
        _ = SightOcclusion.Intersects(center, center, center, halfSize);
        static bool Ends(double c, double h) => double.IsFinite(c - h) && double.IsFinite(c + h);
        if (halfSize.X <= 0 || halfSize.Y <= 0 || halfSize.Z <= 0
            || !Ends(center.X, halfSize.X) || !Ends(center.Y, halfSize.Y) || !Ends(center.Z, halfSize.Z))
            throw new ArgumentOutOfRangeException(nameof(halfSize));
        Center = center; HalfSize = halfSize;
    }
    public bool Intersects(SightPoint from, SightPoint to) => SightOcclusion.Intersects(from, to, Center, HalfSize);
}

/// <summary>One original source with several boxes. Aggregate height validates the label, never continuity or solidity.</summary>
public sealed class CompoundCoverSource
{
    public const int MaxVolumes = 32;
    public string SourceKey { get; }
    public int Hex { get; }
    public int Elevation { get; }
    public CoverHeight Height { get; }
    public IReadOnlyList<CoverVolume> Volumes { get; }

    public CompoundCoverSource(string sourceKey, int hex, int elevation, CoverHeight height, IEnumerable<CoverVolume> volumes)
    {
        ArgumentNullException.ThrowIfNull(volumes);
        if (string.IsNullOrWhiteSpace(sourceKey) || !HexNavigation.Valid(hex) || elevation is < 0 or > 2
            || height is < CoverHeight.Low or > CoverHeight.Tall) throw new ArgumentException("Invalid compound cover source.");
        var rows = volumes.Take(MaxVolumes + 1).ToArray();
        if (rows.Length is 0 or > MaxVolumes || rows.Any(v => v == null)) throw new ArgumentException("Invalid volume count or null volume.", nameof(volumes));
        double min = rows.Min(v => v.Center.Y - v.HalfSize.Y), max = rows.Max(v => v.Center.Y + v.HalfSize.Y);
        if (min > CombatCoverProfile.LowerHeight
            || height == CoverHeight.Low && (max <= CombatCoverProfile.LowerHeight || max > CombatCoverProfile.AimHeight)
            || height == CoverHeight.Tall && max < CombatCoverProfile.EyeHeight)
            throw new ArgumentException("Aggregate bounds do not match the declared reference-body height.", nameof(volumes));
        SourceKey = sourceKey; Hex = hex; Elevation = elevation; Height = height; Volumes = Array.AsReadOnly(rows);
    }

    public bool Intersects(SightPoint from, SightPoint to) => Volumes.Any(volume => volume.Intersects(from, to));
    public static CompoundCoverSource FromLegacy(CoverSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        _ = new CombatCoverProfile(new[] { surface }); // Keep the established legacy validator authoritative.
        return new(surface.SourceKey, surface.Hex, surface.Elevation, surface.Height, new[] { new CoverVolume(surface.Center, surface.HalfSize) });
    }
}

/// <summary>Isolated compound-geometry contract. Not accepted by WorldSession or CombatSession's current cover policy.</summary>
public sealed class CompoundCoverProfile
{
    public const int MaxSources = CombatCoverProfile.MaxSurfaces, MaxVolumes = 8192;
    private readonly Dictionary<(int Elevation, int Hex), CompoundCoverSource[]> _byHex;
    public IReadOnlyList<CompoundCoverSource> Sources { get; }
    public int VolumeCount { get; }

    public CompoundCoverProfile(IEnumerable<CompoundCoverSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var rows = sources.Take(MaxSources + 1).ToArray();
        if (rows.Length > MaxSources || rows.Any(s => s == null)) throw new ArgumentException("Invalid compound source count or null source.", nameof(sources));
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (rows.Any(s => !keys.Add(s.SourceKey))) throw new ArgumentException("Duplicate compound source key.", nameof(sources));
        VolumeCount = rows.Sum(s => s.Volumes.Count);
        if (VolumeCount > MaxVolumes) throw new ArgumentException("Compound profile exceeds its total volume limit.", nameof(sources));
        Sources = Array.AsReadOnly(rows);
        _byHex = rows.GroupBy(s => (s.Elevation, s.Hex)).ToDictionary(g => g.Key,
            g => g.OrderBy(s => s.SourceKey, StringComparer.Ordinal).ToArray());
    }

    public static CompoundCoverProfile FromLegacy(CombatCoverProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new(profile.Surfaces.Select(CompoundCoverSource.FromLegacy));
    }

    public CoverResult Evaluate(int attackerHex, int targetHex, int elevation)
    {
        if (!HexNavigation.Valid(attackerHex) || !HexNavigation.Valid(targetHex) || elevation is < 0 or > 2)
            throw new ArgumentOutOfRangeException(nameof(attackerHex));
        if (attackerHex == targetHex) return CoverResult.None;
        GroundPoint from = FalloutGrid.HexCenter(attackerHex), target = FalloutGrid.HexCenter(targetHex);
        double dx = from.X - target.X, dz = from.Z - target.Z, length = Math.Sqrt(dx * dx + dz * dz);
        var eye = new SightPoint(from.X, CombatCoverProfile.EyeHeight, from.Z);
        var aim = new SightPoint(target.X, CombatCoverProfile.AimHeight, target.Z);
        var lower = new SightPoint(target.X, CombatCoverProfile.LowerHeight, target.Z);
        double sideX = -dz / length * CombatCoverProfile.BodyRadius, sideZ = dx / length * CombatCoverProfile.BodyRadius;
        var left = new SightPoint(target.X + sideX, CombatCoverProfile.AimHeight, target.Z + sideZ);
        var right = new SightPoint(target.X - sideX, CombatCoverProfile.AimHeight, target.Z - sideZ);
        CoverKind best = CoverKind.None;
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        static int Rank(CoverKind kind) => kind switch { CoverKind.Full => 3, CoverKind.Corner => 2, CoverKind.Half => 1, _ => 0 };
        for (int direction = 0; direction < 6; direction++)
        {
            int? hex = FalloutGrid.Neighbor(targetHex, direction);
            if (hex == null || hex == attackerHex || !_byHex.TryGetValue((elevation, hex.Value), out var rows)) continue;
            GroundPoint anchor = FalloutGrid.HexCenter(hex.Value);
            if ((anchor.X - target.X) * dx + (anchor.Z - target.Z) * dz <= 1e-10) continue;
            foreach (var source in rows)
            {
                CoverKind kind = source.Height == CoverHeight.Low
                    ? source.Intersects(eye, lower) ? CoverKind.Half : CoverKind.None
                    : source.Intersects(eye, aim) ? CoverKind.Full : source.Intersects(eye, left) || source.Intersects(eye, right) ? CoverKind.Corner : CoverKind.None;
                if (kind == CoverKind.None || Rank(kind) < Rank(best)) continue;
                if (Rank(kind) > Rank(best)) { best = kind; keys.Clear(); }
                keys.Add(source.SourceKey);
            }
        }
        return best == CoverKind.None ? CoverResult.None : new(best, Array.AsReadOnly(keys.ToArray()));
    }
}
