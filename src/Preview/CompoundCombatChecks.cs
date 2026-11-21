using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private sealed record TallCombatProbe(string Status, string Cover, int CoverPenalty, int Raw, int Chance,
        int ActionPoints, int Rounds, int RandomCalls);

    private static object CheckMeasuredCompoundCombat(WorldSession world, WorldCompoundCoverBinding binding,
        IReadOnlyDictionary<string, Vector3[]> worldFaces, TallAuditLoadout loadout)
    {
        var (profile, nav) = binding.CaptureForExperimentalCombat(world);
        var probeActor = TallAuditFighter(true, profile.Sources[0].Hex, nav.Elevation, loadout);
        var probeTarget = TallAuditFighter(false, profile.Sources[0].Hex, nav.Elevation, loadout);
        var lineOfFire = new CombatLineOfFire(nav, new[] { probeActor, probeTarget });
        var pairs = profile.Sources.SelectMany(s => TallAuditPositions(nav, s.Hex, loadout.Weapon.Range)).Distinct();
        var outcomes = new Dictionary<(CoverKind Kind, bool CeBlocked), int>();
        var witnesses = new List<object>();
        bool verifiedTreeVeto = false;
        foreach (var (from, target) in pairs)
        {
            probeActor.Hex = from;
            probeTarget.Hex = target;
            CoverResult cover = profile.Evaluate(from, target, nav.Elevation);
            bool blocked = lineOfFire.Blocked(probeActor, probeTarget, out int crowd);
            var outcome = (cover.Kind, blocked);
            bool firstOutcome = outcomes.TryAdd(outcome, 1);
            if (!firstOutcome)
            {
                outcomes[outcome]++;
                if (verifiedTreeVeto || cover.Kind != CoverKind.None || !blocked) continue;
            }

            var firstObstacle = lineOfFire.First(from, target, probeActor, probeActor)?.Source;
            bool treeVeto = cover.Kind == CoverKind.None && blocked && firstObstacle != null
                && worldFaces.ContainsKey(firstObstacle.Key) && nav.BlockersAt(firstObstacle.Hex).Any(b => b.Key == firstObstacle.Key);
            if (!firstOutcome && !treeVeto) continue;
            var examinedSources = treeVeto ? new[] { firstObstacle!.Key } : cover.Sources.ToArray();
            var (center, left, right) = TallAuditBodyIntersections(from, target, examinedSources.Select(key => worldFaces[key]).ToArray());
            var classic = ProbeCompoundCombat(world, nav, null, loadout, from, target, CoverResult.None, blocked, crowd, null);
            var experimental = ProbeCompoundCombat(world, nav, binding, loadout, from, target, cover, blocked, crowd,
                treeVeto ? firstObstacle!.Hex : null);
            if (cover.Kind == CoverKind.Corner && experimental.Raw != classic.Raw - experimental.CoverPenalty)
                throw new InvalidDataException("Measured corner changed the wrong part of the hit calculation.");
            verifiedTreeVeto |= treeVeto;
            witnesses.Add(new { FromHex = from, TargetHex = target, CeBlocked = blocked, CrittersOnLine = crowd,
                FirstSource = firstObstacle?.Key, FirstSourceHex = firstObstacle?.Hex, CoverSources = cover.Sources, ExaminedMeshSources = examinedSources,
                MeshAimHit = center, MeshLeftHit = left, MeshRightHit = right, Classic = classic, Experimental = experimental, CeOnlyTreeVeto = treeVeto });
        }

        if (!verifiedTreeVeto || !outcomes.Keys.Any(outcome => outcome.Kind == CoverKind.Full)
            || !outcomes.Keys.Any(outcome => outcome.Kind == CoverKind.Corner))
            throw new InvalidDataException("Compound combat audit needs measured Full, Corner and CE-only tree veto witnesses.");
        int fullClear = outcomes.GetValueOrDefault((CoverKind.Full, false));
        int cornerClear = outcomes.GetValueOrDefault((CoverKind.Corner, false));
        int pairCount = outcomes.Values.Sum();
        GD.Print($"COV_COMPOUND_COMBAT_OK: {pairCount} walkable pairs; Full CE clear={fullClear}, vetoed={outcomes.GetValueOrDefault((CoverKind.Full, true))}; Corner CE clear={cornerClear}, vetoed={outcomes.GetValueOrDefault((CoverKind.Corner, true))}; verified original CE shot/walk veto across absent compound coverage; no AP, ammunition or RNG spent in probes.");
        return new { Verified = true, PairCount = pairCount, SearchRadius = TallAuditSearchRadius, WeaponRange = loadout.Weapon.Range,
            Outcomes = outcomes.OrderBy(pair => pair.Key.Kind).ThenBy(pair => pair.Key.CeBlocked)
                .Select(pair => new { Cover = pair.Key.Kind.ToString(), pair.Key.CeBlocked, Pairs = pair.Value }),
            FullWithCeLineClear = fullClear, CornerWithCeLineClear = cornerClear, CeOnlyTreeVetoVerified = verifiedTreeVeto,
            Witnesses = witnesses, RuntimeEligible = false, ActivatedInWorldSession = false };
    }

    private static CombatantState TallAuditFighter(bool player, int hex, int elevation, TallAuditLoadout loadout) =>
        new(player ? "tall-audit-actor" : "tall-audit-target", "probe", null, player ? 0 : 1, player, hex, elevation,
            loadout.Stats, player ? loadout.Weapon : CombatWeapon.Unarmed(), loadout.Stats.MaxHitPoints);

    private static TallCombatProbe ProbeCompoundCombat(WorldSession world, HexNavigation navigation, WorldCompoundCoverBinding? binding,
        TallAuditLoadout loadout, int from, int targetHex, CoverResult expected, bool ceBlocked, int expectedCrowd, int? blockedWalkHex)
    {
        var actor = TallAuditFighter(true, from, navigation.Elevation, loadout);
        var target = TallAuditFighter(false, targetHex, navigation.Elevation, loadout);
        var fighters = new[] { actor, target };
        var random = new CoverProbeRandom();
        var fight = binding == null ? new CombatSession(fighters, navigation, random, actor.Id, world.GameTime)
            : CombatSession.StartWithExperimentalCompoundCover(world, binding, fighters, random, actor.Id);
        int ap = actor.ActionPoints, rounds = actor.Weapon.Rounds;
        var action = CombatActionProposal.Attack(actor.Id, target.Id);
        bool blocked = fight.LineOfFire.Blocked(actor, target, out int crowd);
        var cover = fight.CoverAt(actor, target);
        var preview = fight.Preview(action);
        var expectedStatus = ceBlocked || expected.Kind == CoverKind.Full ? CombatActionStatus.AimBlocked : CombatActionStatus.Ready;
        if (blocked != ceBlocked || crowd != expectedCrowd || cover.Kind != expected.Kind || !cover.Sources.SequenceEqual(expected.Sources)
            || preview.Status != expectedStatus || preview.ToHit is not { } hit || hit.Cover != expected.Kind
            || expected.Kind == CoverKind.Corner && hit.CoverPenalty != 40)
            throw new InvalidDataException($"Compound attack preview diverged at {from}->{targetHex} (expected {expected.Kind}/{expectedStatus}).");
        if (expectedStatus == CombatActionStatus.AimBlocked)
        {
            var refused = fight.Execute(action);
            if (refused.Status != expectedStatus || refused.Events.Length != 0)
                throw new InvalidDataException("Refused compound audit attack generated effects.");
        }
        if (blockedWalkHex is int tile && fight.Preview(CombatActionProposal.Move(actor.Id, tile)).Status != CombatActionStatus.Unreachable)
            throw new InvalidDataException("The original tree stopped blocking movement in the compound audit.");
        if (actor.ActionPoints != ap || actor.Weapon.Rounds != rounds || random.Calls != 0)
            throw new InvalidDataException("Compound combat audit spent AP, ammunition or RNG in preview or refusal.");
        return new(preview.Status.ToString(), cover.Kind.ToString(), hit.CoverPenalty, hit.Raw, hit.Chance, ap, rounds, random.Calls);
    }
}
