using System;
using System.Linq;
using FalloutRemake.Geometry;

namespace FalloutRemake.Runtime;

public sealed partial class WorldSession
{
    private CombatCoverProfile? _combatCover;
    private WorldCompoundCoverBinding? _wallCombatCover;
    private int _coverMap, _coverElevation;
    private string? _coverSourceHash;
    public bool DirectionalCoverEnabled { get; private set; }
    public int CombatCoverSourceCount => (CoverForCombat()?.Surfaces.Count ?? 0)
        + (CoverContextCurrent ? _wallCombatCover?.TryCaptureForCombat(this)?.Profile.Sources.Count ?? 0 : 0);

    /// <summary>Registers measured geometry for the actor's current source map and elevation, between fights only.
    /// This local experimental preference is not part of a campaign checkpoint.</summary>
    public bool ConfigureCombatCover(bool enabled, int map, string sourceHash, int elevation, CombatCoverProfile? profile) =>
        ConfigureCombatCover(enabled, map, sourceHash, elevation, profile, walls: null);

    internal bool ConfigureCombatCover(bool enabled, int map, string sourceHash, int elevation, CombatCoverProfile? profile,
        WorldCompoundCoverBinding? walls)
    {
        if (_activeFight != null || _duelFight != null || map != CurrentMap || elevation != Location.Elevation
            || !string.Equals(sourceHash, Current.Map.Source.Sha256, StringComparison.Ordinal)) return false;
        if (profile != null)
        {
            var originals = Current.Map.ObjectLayers.SelectMany(l => l.Objects).ToDictionary(o => o.Key, StringComparer.Ordinal);
            if (profile.Surfaces.Any(s => s.Elevation != elevation || !originals.TryGetValue(s.SourceKey, out var source)
                || source.Header.Tile != s.Hex || source.Header.Elevation != elevation)) return false;
        }
        if (walls != null)
        {
            if (walls.TryCaptureForCombat(this) is not { } validated || validated.Profile.Sources.Count == 0) return false;
            if (profile != null)
            {
                var refinedKeys = validated.Profile.Sources.Select(source => source.SourceKey).ToHashSet(StringComparer.Ordinal);
                profile = new CombatCoverProfile(profile.Surfaces.Where(surface => !refinedKeys.Contains(surface.SourceKey)));
            }
        }
        DirectionalCoverEnabled = enabled;
        _combatCover = profile; _wallCombatCover = walls; _coverMap = map; _coverElevation = elevation; _coverSourceHash = sourceHash;
        return true;
    }

    private bool CoverContextCurrent => DirectionalCoverEnabled && _coverMap == CurrentMap
        && _coverElevation == Location.Elevation && _coverSourceHash == Current.Map.Source.Sha256;

    private CombatCoverProfile? CoverForCombat() => CoverContextCurrent ? _combatCover : null;

    private (HexNavigation Navigation, CompoundCoverProfile? Walls) CaptureCombatCoverNavigation(int elevation)
    {
        if (CoverContextCurrent && elevation == _coverElevation && _wallCombatCover?.TryCaptureForCombat(this) is { } snapshot)
            return (snapshot.Navigation, snapshot.Profile);
        return (Current.Doors.Navigation(elevation), null);
    }

    private void ResetCombatCover() { _combatCover = null; _wallCombatCover = null; _coverSourceHash = null; }
}
