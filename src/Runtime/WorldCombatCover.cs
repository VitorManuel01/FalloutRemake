using System;
using System.Linq;
using FalloutRemake.Geometry;

namespace FalloutRemake.Runtime;

public sealed partial class WorldSession
{
    private CombatCoverProfile? _combatCover;
    private int _coverMap, _coverElevation;
    private string? _coverSourceHash;
    public bool DirectionalCoverEnabled { get; private set; }
    public int CombatCoverSourceCount => CoverForCombat()?.Surfaces.Count ?? 0;

    /// <summary>Registers measured geometry for the actor's current source map and elevation, between fights only.
    /// This local experimental preference is not part of a campaign checkpoint.</summary>
    public bool ConfigureCombatCover(bool enabled, int map, string sourceHash, int elevation, CombatCoverProfile? profile)
    {
        if (_activeFight != null || _duelFight != null || map != CurrentMap || elevation != Location.Elevation
            || !string.Equals(sourceHash, Current.Map.Source.Sha256, StringComparison.Ordinal)) return false;
        if (profile != null)
        {
            var originals = Current.Map.ObjectLayers.SelectMany(l => l.Objects).ToDictionary(o => o.Key, StringComparer.Ordinal);
            if (profile.Surfaces.Any(s => s.Elevation != elevation || !originals.TryGetValue(s.SourceKey, out var source)
                || source.Header.Tile != s.Hex || source.Header.Elevation != elevation)) return false;
        }
        DirectionalCoverEnabled = enabled;
        _combatCover = profile; _coverMap = map; _coverElevation = elevation; _coverSourceHash = sourceHash;
        return true;
    }

    private CombatCoverProfile? CoverForCombat() => DirectionalCoverEnabled && _coverMap == CurrentMap
        && _coverElevation == Location.Elevation && _coverSourceHash == Current.Map.Source.Sha256 ? _combatCover : null;
    private void ResetCombatCover() { _combatCover = null; _coverSourceHash = null; }
}
