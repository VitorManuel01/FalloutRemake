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
    private sealed record WallAngleDisagreement(int From, int Target, string Volume, string Mesh,
        bool MeshAimHit, bool MeshLeftHit, bool MeshRightHit);

    private sealed record WallAngleAttackProbe(int From, int Target, TallCombatProbe Classic, TallCombatProbe VolumeOnly,
        TallCombatProbe TriangleConfirmed, WallCornerShot? ConfirmedShot);

    private static object CheckWallAngleSweep(WorldSession world, WorldCompoundCoverBinding binding,
        WorldCompoundCoverBinding refinedBinding, TallAuditLoadout loadout,
        MeasuredWallPart wall, IReadOnlyList<MeasuredWallPart> scene, IDictionary<Mesh, Vector3[]> facesByMesh,
        IEnumerable<(int From, int Target)> positions, (int From, int Target) verifiedCorner)
    {
        var (profile, navigation) = binding.CaptureForExperimentalCombat(world);
        var source = profile.Sources.Single();
        var actor = TallAuditFighter(true, world.Location.Hex, navigation.Elevation, loadout);
        var target = TallAuditFighter(false, world.Location.Hex, navigation.Elevation, loadout);
        var classicLine = new CombatLineOfFire(navigation, new[] { actor, target });
        var outcomes = new Dictionary<(CoverKind Volume, CoverKind Mesh), int>();
        var disagreements = new Dictionary<(CoverKind Volume, CoverKind Mesh), WallAngleDisagreement>();
        var attackProbes = new Dictionary<CoverKind, WallAngleAttackProbe>();
        int blockedByCe = 0, falseBlocks = 0, falseCorners = 0, confirmedCorners = 0;
        bool verifiedCornerIncluded = false;
        foreach (var (from, to) in positions)
        {
            actor.Hex = from;
            target.Hex = to;
            if (classicLine.Blocked(actor, target, out int crowd))
            {
                blockedByCe++;
                continue;
            }
            var cover = profile.Evaluate(from, to, navigation.Elevation);
            var (eye, aim, left, right) = TallAuditBodyRays(from, to);
            bool centerHit = HitsPart(wall, eye, aim, facesByMesh);
            bool leftHit = HitsPart(wall, eye, left, facesByMesh);
            bool rightHit = HitsPart(wall, eye, right, facesByMesh);
            CoverKind exact = centerHit ? CoverKind.Full : leftHit || rightHit ? CoverKind.Corner : CoverKind.None;
            CoverResult expected = exact == CoverKind.None ? CoverResult.None : new(exact, new[] { source.SourceKey });
            var confirmed = ProbeCompoundCombat(world, navigation, refinedBinding, loadout, from, to, expected, false, crowd, null);
            if (exact == CoverKind.Corner) confirmedCorners++;
            var outcome = (cover.Kind, exact);
            outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
            if ((from, to) == verifiedCorner) verifiedCornerIncluded = cover.Kind == CoverKind.Corner && exact == CoverKind.Corner;
            if (cover.Kind == exact) continue;
            if (!disagreements.ContainsKey(outcome))
                disagreements.Add(outcome, new(from, to, cover.Kind.ToString(), exact.ToString(), centerHit, leftHit, rightHit));

            // Count an erroneous combat modifier only when the other measured stone also leaves these rays free.
            bool falseBlock = cover.Kind == CoverKind.Full && !centerHit && !scene.Any(part => HitsPart(part, eye, aim, facesByMesh));
            bool falseCorner = cover.Kind == CoverKind.Corner && exact == CoverKind.None && !scene.Any(part =>
                HitsPart(part, eye, aim, facesByMesh) || HitsPart(part, eye, left, facesByMesh) || HitsPart(part, eye, right, facesByMesh));
            if (falseBlock) falseBlocks++;
            if (falseCorner) falseCorners++;
            if (!falseBlock && !falseCorner) continue;
            var classic = ProbeCompoundCombat(world, navigation, null, loadout, from, to, CoverResult.None, false, crowd, null);
            var volumeOnly = ProbeCompoundCombat(world, navigation, binding, loadout, from, to, cover, false, crowd, null);
            WallCornerShot? confirmedShot = null;
            if (falseCorner)
            {
                confirmedShot = FireWallCornerProbe(world, navigation, refinedBinding, loadout, from, to, crowd, CoverResult.None);
                if (confirmedShot.Penalty != 0 || confirmedShot.Raw != classic.Raw || confirmedShot.Chance != classic.Chance)
                    throw new InvalidDataException($"Refinement did not restore the classic shot at {from}->{to}.");
            }
            attackProbes.TryAdd(cover.Kind, new(from, to, classic, volumeOnly, confirmed, confirmedShot));
        }

        int ceClear = outcomes.Values.Sum();
        if (!verifiedCornerIncluded || ceClear <= 1)
            throw new InvalidDataException("Wall angle sweep lost the verified corner or failed to compare additional angles.");
        int mismatches = outcomes.Where(pair => pair.Key.Volume != pair.Key.Mesh).Sum(pair => pair.Value);
        GD.Print($"COV_WALL_SWEEP_OK: {ceClear} CE-clear pairs, {blockedByCe} skipped by CE; {mismatches} volume/triangle disagreements; {falseBlocks} false shot blocks and {falseCorners} false corner penalties against the measured stone scene.");
        GD.Print($"COV_WALL_TRIANGLES_OK: {ceClear} combat previews matched the measured triangles; {confirmedCorners} corners confirmed, {falseCorners} false corner penalties removed and verified by executing the corrected shots.");
        return new { CeClearPairs = ceClear, CeBlockedPairs = blockedByCe, SearchRadius = TallAuditSearchRadius, WeaponRange = loadout.Weapon.Range,
            VolumeMatchesMesh = mismatches == 0, VolumeMeshDisagreements = mismatches, FalseShotBlocks = falseBlocks, FalseCornerPenalties = falseCorners,
            TriangleConfirmed = new { MatchedCombatPreviews = ceClear, Corners = confirmedCorners, FalseCornerPenaltiesRemoved = falseCorners },
            Classifications = outcomes.OrderBy(pair => pair.Key.Volume).ThenBy(pair => pair.Key.Mesh)
                .Select(pair => new { Volume = pair.Key.Volume.ToString(), Mesh = pair.Key.Mesh.ToString(), Pairs = pair.Value }),
            FirstDisagreements = disagreements.Values, CombatProbes = attackProbes.Values };
    }
}
