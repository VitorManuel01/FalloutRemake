using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _coverWallCornerTest;

    private sealed record WallCornerShot(int Raw, int Chance, int Penalty, int ApBefore, int ApAfter, int AmmoBefore, int AmmoAfter, int RandomCalls);

    private void CheckTempleWallCorner()
    {
        if (_campaign is not { CurrentMap: 3 } original || _layout == null || _mapCatalog == null || _directory == null || !ArchitectureActive)
            throw new InvalidDataException("Wall corner audit requires the loaded Temple kit.");
        var data = new GameData(_directory);
        if (data.ResolvedProfile != DataProfile.RestorationProject)
        {
            CheckTempleWallCornerAtElevation(original, data, useJoint: false);
            return;
        }

        string catalogHash = _mapCatalog.Source.Sha256;
        byte[] before = CheckpointFile.Encode(original.Capture(catalogHash));
        try
        {
            // The RPU joint is on level 1. Position only the isolated audit world there.
            var audit = new WorldSession(_ => original.Current.Map, new[] { 3 });
            audit.Current.Travel.Arrive(new ActorLocation(3, 1, 17310, 0));
            _campaign = audit;
            BindCurrentArea();
            ChangeElevation(audit.Location.Elevation);
            CheckTempleWallCornerAtElevation(audit, data, useJoint: true);
        }
        finally
        {
            _campaign = original;
            BindCurrentArea();
            ChangeElevation(original.Location.Elevation);
            if (!before.SequenceEqual(CheckpointFile.Encode(original.Capture(catalogHash))))
                throw new InvalidDataException("Wall corner audit mutated the original world checkpoint.");
        }
    }

    private void CheckTempleWallCornerAtElevation(WorldSession world, GameData data, bool useJoint)
    {
        if (_layout == null || _layout.Elevation != world.Location.Elevation || _mapCatalog == null)
            throw new InvalidDataException("Placed wall geometry and original navigation must share the same elevation.");
        int elevation = _layout.Elevation;
        string mapHash = world.Current.Map.Source.Sha256;
        string catalogHash = _mapCatalog.Source.Sha256;
        byte[] checkpoint = CheckpointFile.Encode(world.Capture(catalogHash));
        bool legacyEnabled = world.DirectionalCoverEnabled;
        int legacySources = world.CombatCoverSourceCount;
        var loadout = ReadTallAuditLoadout(data);
        var nav = world.Current.Doors.Navigation(elevation);
        var walkableFloor = _layout.Floors.Where(f => IsTempleFloor(f) && !_propSunkSquares.Contains(f.Square)).Select(f => f.Square).ToHashSet();
        bool OnTempleFloor(int hex) => FalloutGrid.SquareAt(FalloutGrid.HexCenter(hex)) is int square && walkableFloor.Contains(square);
        var walls = _layout.Objects.Where(IsArchitectureWall).Select(obj => obj.Source).ToDictionary(obj => obj.Key, StringComparer.Ordinal);
        var origin = new Vector3((float)_layout.Origin.X, 0, (float)_layout.Origin.Z);
        var parts = _architectureParts.Where(part => part.Piece != null && part.Node is MeshInstance3D { Mesh: not null })
            .Select(part => MeasureWallPart(part, origin)).ToArray();
        var facesByMesh = new Dictionary<Mesh, Vector3[]>();
        var actor = TallAuditFighter(true, world.Location.Hex, elevation, loadout);
        var target = TallAuditFighter(false, world.Location.Hex, elevation, loadout);
        var classicLine = new CombatLineOfFire(nav, new[] { actor, target });
        int anchoredParts = 0, freeLinePairs = 0;

        // An entire part can be adapted for this witness only when exactly one original wall owns it.
        var candidates = parts.Where(part => useJoint
            ? part.Piece.Module is ArchitectureModule.Corner1 or ArchitectureModule.Corner2
            : part.Piece.Module is ArchitectureModule.End1 or ArchitectureModule.End2);
        foreach (var part in candidates)
        {
            if (part.Keys is not [string key] || !walls.TryGetValue(key, out var wall)
                || !nav.ShotBlockersAt(wall.Header.Tile).Any(b => b.Key == key && b.FidType == 3 && !b.IsDoor)) continue;
            var shape = new CompoundCoverSource(key, wall.Header.Tile, elevation, CoverHeight.Tall, new[] { part.Bounds });
            var profile = new CompoundCoverProfile(new[] { shape });
            anchoredParts++;
            var positions = TallAuditPositions(nav, wall.Header.Tile, loadout.Weapon.Range)
                .Where(pair => OnTempleFloor(pair.From) && OnTempleFloor(pair.Target));
            foreach (var (from, to) in positions)
            {
                if (profile.Evaluate(from, to, elevation).Kind != CoverKind.Corner) continue;
                actor.Hex = from;
                target.Hex = to;
                if (classicLine.Blocked(actor, target, out int crowd)) continue;
                freeLinePairs++;
                var (eye, aim, left, right) = TallAuditBodyRays(from, to);
                bool leftHit = HitsPart(part, eye, left, facesByMesh), rightHit = HitsPart(part, eye, right, facesByMesh);
                if (leftHit == rightHit) continue;
                if (parts.Any(p => HitsPart(p, eye, aim, facesByMesh) || HitsPart(p, eye, leftHit ? right : left, facesByMesh))) continue;
                var binding = WorldCompoundCoverBinding.Create(world, 3, mapHash, elevation, profile);
                var refinedShape = RefineWallSource(shape, part.ToLocal, facesByMesh[part.Mesh]);
                var refinedBinding = WorldCompoundCoverBinding.Create(world, 3, mapHash, elevation, new(new[] { refinedShape }));
                var classic = FireWallCornerProbe(world, nav, null, loadout, from, to, crowd, CoverResult.None);
                var corner = FireWallCornerProbe(world, nav, refinedBinding, loadout, from, to, crowd,
                    profile.Evaluate(from, to, elevation));
                if (corner.Penalty != 40 || corner.Raw != classic.Raw - 40 || corner.Chance >= classic.Chance)
                    throw new InvalidDataException("Measured wall corner did not reduce the raw aim by 40 points.");
                var angleSweep = CheckWallAngleSweep(world, binding, refinedBinding, loadout, part, parts, facesByMesh, positions, (from, to));
                var perception = CheckMeasuredWallPerception(world, refinedBinding, catalogHash, part, facesByMesh, positions);
                if (world.DirectionalCoverEnabled != legacyEnabled || world.CombatCoverSourceCount != legacySources
                    || !checkpoint.SequenceEqual(CheckpointFile.Encode(world.Capture(catalogHash))))
                    throw new InvalidDataException("Wall corner audit mutated the campaign.");
                MapLayoutWriter.Verify(world.Current.Map);
                string meshPath = KitDirectory + KitMesh(part.Piece.Module, false) + ".gltf";
                string reportPath = ProjectSettings.GlobalizePath($"res://.local/cov001-wall-corner-{mapHash[..12]}.json");
                var report = new { Schema = 4, Map = world.CurrentMap, MapHash = mapHash, Profile = data.ResolvedProfile.ToString(), Elevation = elevation,
                    SourceKey = key, SourceTile = wall.Header.Tile, SourceOffset = wall.Offset, wall.Header.Pid, wall.Header.Fid,
                    MapWallKeys = part.Keys, Mesh = meshPath, Module = part.Piece.Module.ToString(), MeshTriangleCount = facesByMesh[part.Mesh].Length / 3,
                    MeshFacesHash = MeshFacesHash(facesByMesh[part.Mesh]),
                    PieceDirection = part.Piece.Direction, PieceLength = part.Piece.Length,
                    BoundsCenter = part.Bounds.Center, BoundsHalfSize = part.Bounds.HalfSize, AngleSweep = angleSweep, Perception = perception,
                    From = from, Target = to, CeLineClear = true, CrittersOnLine = crowd, MeshAimHit = false, MeshLeftHit = leftHit, MeshRightHit = rightHit,
                    ExaminedStoneParts = parts.Length, Classic = classic, Corner = corner, CheckpointUnchanged = true, RuntimeEligible = false };
                File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                GD.Print($"COV_WALL_CORNER_OK: {data.ResolvedProfile}; {part.Piece.Module} MAP root {key} at {wall.Header.Tile}; {from}->{to}; CE clear, one body-edge ray hits placed stone; raw {classic.Raw}->{corner.Raw}, preview matches execution at {corner.Chance}%, {corner.ApBefore - corner.ApAfter} AP/1 round; checkpoint unchanged; {reportPath}.");
                return;
            }
        }
        throw new InvalidDataException($"No source-bound wall corner witness: {parts.Length} stone parts, {anchoredParts} exactly anchored, {freeLinePairs} CE-clear bounds candidates.");
    }

    private static bool HitsPart(MeasuredWallPart part, Vector3 from, Vector3 to, IDictionary<Mesh, Vector3[]> facesByMesh)
    {
        if (!part.Bounds.Intersects(new(from.X, from.Y, from.Z), new(to.X, to.Y, to.Z))) return false;
        if (!facesByMesh.TryGetValue(part.Mesh, out var faces))
        {
            faces = part.Mesh.GetFaces();
            if (faces.Length == 0 || faces.Length % 3 != 0) throw new InvalidDataException("Expected triangle stone mesh for wall audit.");
            facesByMesh.Add(part.Mesh, faces);
        }
        return SegmentHitsMesh(part.ToLocal * from, part.ToLocal * to, faces);
    }

    private static WallCornerShot FireWallCornerProbe(WorldSession world, HexNavigation nav, WorldCompoundCoverBinding? binding,
        TallAuditLoadout loadout, int from, int targetHex, int expectedCrowd, CoverResult expectedCover)
    {
        var actor = TallAuditFighter(true, from, nav.Elevation, loadout);
        var target = TallAuditFighter(false, targetHex, nav.Elevation, loadout);
        var fighters = new[] { actor, target };
        var random = new CoverProbeRandom();
        var fight = binding == null ? new CombatSession(fighters, nav, random, actor.Id, world.GameTime)
            : CombatSession.StartWithExperimentalCompoundCover(world, binding, fighters, random, actor.Id);
        int ap = actor.ActionPoints, ammo = actor.Weapon.Rounds;
        var attack = CombatActionProposal.Attack(actor.Id, target.Id);
        var preview = fight.Preview(attack);
        var cover = fight.CoverAt(actor, target);
        if (fight.LineOfFire.Blocked(actor, target, out int crowd) || crowd != expectedCrowd
            || cover.Kind != expectedCover.Kind || !cover.Sources.SequenceEqual(expectedCover.Sources)
            || preview.Status != CombatActionStatus.Ready || preview.ToHit is not { } hit || hit.Cover != expectedCover.Kind
            || actor.ActionPoints != ap || actor.Weapon.Rounds != ammo || random.Calls != 0)
            throw new InvalidDataException("Wall corner preview changed CE line, source identity, or resources.");
        var executed = fight.Execute(attack);
        var resolution = executed.Events.OfType<AttackResolved>().SingleOrDefault();
        if (executed.Status != CombatActionStatus.Ready || resolution?.Chance != hit.Chance
            || actor.ActionPoints != preview.ActionPointsAfter || actor.Weapon.Rounds != ammo - 1 || random.Calls == 0)
            throw new InvalidDataException("Wall corner shot disagreed with the preview or did not spend normal shot resources.");
        return new(hit.Raw, hit.Chance, hit.CoverPenalty, ap, actor.ActionPoints, ammo, actor.Weapon.Rounds, random.Calls);
    }
}
