using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;

namespace FalloutRemake.Runtime.Combat;

/// <summary>Opt-in binding of authored geometry to active scenery/wall sources. Unknown/hidden/open sources add no cover.</summary>
internal sealed class CombatCoverPolicy
{
    private readonly CombatCoverProfile? _legacy;
    private readonly CompoundCoverProfile? _compound;
    internal CompoundCoverProfile? SightWalls => _compound;
    private readonly HashSet<string> _low = new(StringComparer.Ordinal);
    public CombatCoverPolicy(CombatCoverProfile? profile, HexNavigation navigation, CompoundCoverProfile? compound = null)
    {
        _compound = compound;
        if (profile == null) return;
        var active = new List<CoverSurface>();
        foreach (CoverSurface surface in profile.Surfaces.Where(s => s.Elevation == navigation.Elevation))
        {
            var source = navigation.ShotBlockersAt(surface.Hex).SingleOrDefault(b => b.Key == surface.SourceKey && b.Hex == surface.Hex);
            if (source == null) continue;
            if (source.FidType is not (2 or 3) || surface.Height == CoverHeight.Low && (source.FidType != 2 || source.IsDoor || source.Multihex))
                throw new InvalidDataException("Only an explicitly authored single-hex scenery source may become low cover.");
            if (source.IsDoor && !navigation.BlockersAt(surface.Hex).Any(b => b.Key == surface.SourceKey)) continue;
            active.Add(surface);
            if (surface.Height == CoverHeight.Low) _low.Add(surface.SourceKey);
        }
        _legacy = new(active);
    }

    public bool BlocksShot(HexBlocker source) => !_low.Contains(source.Key);
    public CoverResult Evaluate(int fromHex, int targetHex, int elevation)
    {
        var legacy = _legacy?.Evaluate(fromHex, targetHex, elevation) ?? CoverResult.None;
        var walls = _compound?.Evaluate(fromHex, targetHex, elevation) ?? CoverResult.None;
        if (legacy.Kind == CoverKind.None) return walls;
        if (walls.Kind == CoverKind.None) return legacy;
        if (walls.Kind == legacy.Kind)
            return new(walls.Kind, Array.AsReadOnly(walls.Sources.Union(legacy.Sources, StringComparer.Ordinal)
                .Order(StringComparer.Ordinal).ToArray()));
        static int Priority(CoverKind kind) => kind switch { CoverKind.Full => 3, CoverKind.Corner => 2, CoverKind.Half => 1, _ => 0 };
        return Priority(walls.Kind) > Priority(legacy.Kind) ? walls : legacy;
    }

    public int SourceHex(string key) => _compound?.Sources.FirstOrDefault(s => s.SourceKey == key)?.Hex
        ?? _legacy!.Surfaces.First(s => s.SourceKey == key).Hex;
}

public sealed partial class CombatSession
{
    private readonly CombatCoverPolicy? _cover;
    public bool CoverEnabled => _cover != null;
    internal CompoundCoverProfile? SightWalls => _cover?.SightWalls;

    private bool HasClassicAndMeasuredSight(CombatantState viewer, int viewerHex, CombatantState target)
    {
        var obstruction = LineOfFire.First(viewerHex, target.Hex, viewer, viewer, applyCover: false);
        return (obstruction == null || obstruction.Combatant == target)
            && SightWalls?.FullyOccludesBody(viewerHex, target.Hex, viewer.Elevation) != true;
    }

    public CoverResult CoverAt(CombatantState attacker, CombatantState target, int? fromHex = null) =>
        _cover == null || !attacker.Weapon.IsRanged || attacker.Elevation != target.Elevation ? CoverResult.None
            : _cover.Evaluate(fromHex ?? attacker.Hex, target.Hex, attacker.Elevation);

    internal CoverResult EvaluateCoverBetween(int attackerHex, int targetHex, int elevation) =>
        _cover == null ? CoverResult.None : _cover.Evaluate(attackerHex, targetHex, elevation);

    internal ToHitBreakdown DetermineToHit(CombatantState attacker, CombatantState target, HitLocation location = HitLocation.Uncalled,
        int? fromHex = null, bool useDistance = true, int crittersOnLine = 0) =>
        CombatResolver.ToHit(attacker, target, location, fromHex, useDistance, crittersOnLine, CoverAt(attacker, target, fromHex).Kind);

    internal int AiHitChance(CombatantState attacker, CombatantState target, HitLocation location = HitLocation.Uncalled,
        int? fromHex = null, bool useDistance = true)
    {
        var hit = DetermineToHit(attacker, target, location, fromHex, useDistance);
        return hit.CoverBlocksShot ? 0 : Math.Min(CombatResolver.MaximumChance, hit.Raw);
    }
}
