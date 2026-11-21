using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime.Combat;

public sealed partial class CombatSession
{
    private const int ReactionPenalty = 15;
    private sealed record Watch(OverwatchArc Arc, CombatWeapon Weapon, int OriginHex, int ReservedPoints);
    private readonly Dictionary<string, Watch> _overwatch = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reactedThisRound = new(StringComparer.Ordinal);

    private static bool CanWatch(CombatantState actor) => actor.InFight && !actor.Prone
        && (actor.Conditions & DamageFlags.LoseTurn) == 0;

    public int? ReservedOverwatchActionPoints(CombatantState actor) => WatchOf(actor)?.ReservedPoints;

    private Watch? WatchOf(CombatantState actor) =>
        CanWatch(actor) && _overwatch.TryGetValue(actor.Id, out Watch? watch) && actor.Weapon == watch.Weapon
        && actor.Hex == watch.OriginHex && !WeaponBlockedByArms(actor) ? watch : null;

    private static CombatActionPreview PreviewOverwatch(CombatantState actor, OverwatchArc? arc)
    {
        int ap = actor.ActionPoints;
        if (arc is not { Direction: >= 0 and <= 5, AngleDegrees: >= 60 and <= 180 })
            return CombatActionPreview.Refused(CombatActionStatus.InvalidTarget, ap);
        if (!CanWatch(actor) || actor.Weapon.AttackType != WeaponAttackType.Ranged || actor.Weapon.Burst)
            return CombatActionPreview.Refused(CombatActionStatus.OverwatchUnavailable, ap);
        if (WeaponBlockedByArms(actor)) return CombatActionPreview.Refused(CombatActionStatus.ArmCrippled, ap);
        if (actor.Weapon.UsesAmmo && actor.Weapon.Rounds <= 0) return CombatActionPreview.Refused(CombatActionStatus.NoAmmo, ap);
        int cost = AttackCost(actor, HitLocation.Uncalled);
        return new(cost > ap ? CombatActionStatus.NotEnoughActionPoints : CombatActionStatus.Ready,
            cost, ap - cost, Array.Empty<int>(), null, null);
    }

    private void ArmOverwatch(CombatantState actor, OverwatchArc arc, CombatActionPreview preview)
    {
        actor.Rotation = arc.Direction;
        // Reserved AP leave the actor's pool now so only unreserved AP grant armor class at turn end.
        actor.ActionPoints = preview.ActionPointsAfter;
        _overwatch[actor.Id] = new(arc, actor.Weapon, actor.Hex, preview.ActionPointCost);
        _log.Add(new OverwatchArmed(actor.Id, arc, preview.ActionPointCost));
    }

    private static bool InWatchArc(int from, int to, OverwatchArc arc)
    {
        if (from == to) return false;
        GroundPoint offset = FalloutGrid.HexCenter(to) - FalloutGrid.HexCenter(from);
        GroundPoint facing = FalloutGrid.Facing(arc.Direction);
        double projection = offset.X * facing.X + offset.Z * facing.Z;
        double length = Math.Sqrt(offset.X * offset.X + offset.Z * offset.Z);
        return projection / length >= Math.Cos(arc.AngleDegrees * Math.PI / 360) - 1e-9;
    }

    private void ReactToStep(CombatantState target, Action reportWalk)
    {
        if (_overwatch.Count == 0) return;
        int enteredHex = target.Hex;
        string[] order = CombatInitiative.Order(_combatants.Where(c => c.Team != target.Team && c.Elevation == target.Elevation
            && _overwatch.ContainsKey(c.Id) && !_reactedThisRound.Contains(c.Id)));
        foreach (string id in order)
        {
            if (_over || !target.InFight || target.Hex != enteredHex) break;
            CombatantState shooter = Get(id);
            if (WatchOf(shooter) is not { } watch
                || !InWatchArc(shooter.Hex, target.Hex, watch.Arc)
                || !CritterSight.WithinPerception(shooter.Hex, watch.Arc.Direction, false, shooter.Perception,
                    target.Hex, inCombat: true, SneakOf(target))
                || !HasClassicAndMeasuredSight(shooter, shooter.Hex, target)) continue;
            var shot = PreviewAttack(shooter, target, HitLocation.Uncalled, watch.ReservedPoints);
            if (shot.Status != CombatActionStatus.Ready) continue;

            reportWalk();
            _overwatch.Remove(id);
            _reactedThisRound.Add(id);
            if (target.PlayerControlled) InvalidateMovementUndo();
            _log.Add(new OverwatchTriggered(id, target.Id, enteredHex));
            var odds = shot.ToHit!;
            ResolveAttack(shooter, target, shot with
            {
                ToHit = odds with { Chance = Math.Max(CombatResolver.MinimumChance, odds.Chance - ReactionPenalty) }
            }, HitLocation.Uncalled);
        }
    }
}
