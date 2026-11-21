using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private sealed record WallSightWitness(int ObserverHex, int PlayerHex, int Rotation, bool CenterBlocked, bool LeftBlocked,
        bool RightBlocked, bool ClassicDetects, bool ExperimentalDetects, bool ClassicAware, bool ExperimentalAware);

    private static object CheckMeasuredWallPerception(WorldSession world, WorldCompoundCoverBinding binding, string catalogHash,
        MeasuredWallPart wall, IDictionary<Mesh, Vector3[]> facesByMesh, IEnumerable<(int From, int Target)> positions)
    {
        var (profile, nav) = binding.CaptureForExperimentalCombat(world);
        var map = world.Current.Map;
        int observerOffset = map.Source.Sha256 == TempleBarrierEffectProposal.RpuMapHash ? 337612 : 154736;
        var observer = map.ObjectLayers.Single(layer => layer.Elevation == nav.Elevation).Objects.Single(obj => obj.Offset == observerOffset);
        var prototype = CritterPrototypeData.Read(map.Prototypes.Single(pro => pro.Pid == observer.Header.Pid));
        int perception = CritterSight.Perception(prototype);
        var baseline = world.Capture(catalogHash);
        WallSightWitness? hidden = null, partial = null;

        foreach (var (from, to) in positions)
        {
            int rotation = OriginalStraightPath.RotationTo(from, to);
            if (!CritterSight.WithinPerception(from, rotation, false, perception, to, inCombat: false)) continue;
            var projected = observer with { Header = observer.Header with { Tile = from, Rotation = rotation } };
            bool classicLine = CritterSight.Sees(projected, perception, to, nav);
            if (!classicLine && hidden != null) continue;
            var (eye, center, left, right) = TallAuditBodyRays(from, to);
            bool centerBlocked = HitsPart(wall, eye, center, facesByMesh);
            bool leftBlocked = HitsPart(wall, eye, left, facesByMesh);
            bool rightBlocked = HitsPart(wall, eye, right, facesByMesh);
            bool fullyHidden = centerBlocked && leftBlocked && rightBlocked;
            bool exposedEdge = leftBlocked != rightBlocked && classicLine;
            bool needed = fullyHidden ? hidden?.ClassicDetects != true : partial == null && exposedEdge;
            if (!needed) continue;
            if (profile.FullyOccludesBody(from, to, nav.Elevation) != fullyHidden)
                throw new InvalidDataException("Measured sight disagreed with the independently sampled wall triangles.");

            var location = new ActorLocation(3, nav.Elevation, to, 0);
            var staged = baseline with
            {
                Areas = baseline.Areas.Select(area => area.Map == 3 ? area with { Location = location } : area).ToArray(),
                Combat = (baseline.Combat ?? new SavedCombat(Array.Empty<DefeatedCritter>(), 0, null)) with
                {
                    Survivors = new[] { new SurvivingCritter(3, observer.Key, observer.Header.Pid, nav.Elevation, from, 1, rotation) }
                }
            };
            var trial = WorldSession.Restore(_ => map, new[] { 3 }, staged, catalogHash);
            bool Detects() => trial.FindEncounter(location)?.FoeKeys.Contains(observer.Key) == true;
            bool Aware() => trial.FindManualEncounter(location) is { } encounter
                && encounter.FoeKeys.Contains(observer.Key) && encounter.UnawareKeys?.Contains(observer.Key) != true;
            bool classicDetects = Detects(), classicAware = Aware();
            if (!fullyHidden && (!classicDetects || !classicAware)) continue;

            var confirmed = WorldCompoundCoverBinding.Create(trial, 3, map.Source.Sha256, nav.Elevation, profile);
            if (!trial.ConfigureCombatCover(true, 3, map.Source.Sha256, nav.Elevation, null, confirmed))
                throw new InvalidDataException("Wall sight witness failed to apply the campaign opt-in.");
            bool experimentalDetects = Detects(), experimentalAware = Aware();
            if (experimentalDetects != (classicDetects && !fullyHidden) || experimentalAware != (classicAware && !fullyHidden))
                throw new InvalidDataException("World encounter visibility disagreed with the classic veto or measured body samples.");
            var witness = new WallSightWitness(from, to, rotation, centerBlocked, leftBlocked, rightBlocked,
                classicDetects, experimentalDetects, classicAware, experimentalAware);
            if (fullyHidden) hidden = witness;
            else partial = witness;
            if (hidden?.ClassicDetects == true && partial != null) break;
        }

        if (hidden == null || partial == null) throw new InvalidDataException($"Missing wall perception witness: hidden={hidden != null}, exposed edge={partial != null}.");
        GD.Print($"COV_WALL_PERCEPTION_OK: hidden {hidden.ObserverHex}->{hidden.PlayerHex} (classic detects={hidden.ClassicDetects}, opt-in detects={hidden.ExperimentalDetects}); exposed edge {partial.ObserverHex}->{partial.PlayerHex} (opt-in detects={partial.ExperimentalDetects}); original MAP and critter PRO, isolated encounter poses.");
        return new { ObserverKey = observer.Key, Perception = perception, FullyHidden = hidden, ExposedEdge = partial };
    }
}
