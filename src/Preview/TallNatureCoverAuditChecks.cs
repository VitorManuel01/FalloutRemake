using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _coverTallAuditTest;
    private const int TallAuditSearchRadius = 8;
    private sealed record TallAuditLoadout(DerivedCombatStats Stats, CombatWeapon Weapon);
    private sealed record TallAuditSource(CoverSurface Surface, int Id, int Pid, int Fid, int Offset,
        int Rotation, string Flags, string Model, string ModelSha256, int TriangleCount);
    private sealed record TallAuditWitness(string SourceKey, int FromHex, int TargetHex, string AabbKind,
        bool MeshAimHit, bool MeshLeftHit, bool MeshRightHit, string ClassicStatus, string ExperimentalStatus,
        int ActionPoints, int Rounds, int RandomCalls);

    // Audit only. These candidates never enter MeasuredCoverProfile or the campaign's cover registry.
    private void CheckTallNatureCoverAudit()
    {
        if (_campaign == null || _mapCatalog == null || _directory == null)
            throw new InvalidDataException("Tall cover audit requires original game data.");
        var baseline = _campaign;
        byte[] initial = CheckpointFile.Encode(baseline.Capture(_mapCatalog.Source.Sha256));
        bool natureEnabled = _natureEnabled;
        try
        {
            var data = new GameData(_directory);
            _campaign = new WorldSession(map => _mapCatalog.Load(data, map), new[] { 3, 4, 126 }, initialMap: 126);
            BindCurrentArea(); ChangeElevation(0);
            byte[] before = CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256));
            var nav = _campaign.Current.Doors.Navigation(0);
            var sources = new List<TallAuditSource>();
            var geometry = new Dictionary<string, Vector3[]>(StringComparer.Ordinal);
            var facesByMesh = new Dictionary<Mesh, Vector3[]>();
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
            var origin = new Vector3((float)_layout!.Origin.X, 0, (float)_layout.Origin.Z);
            foreach (var obj in _layout.Objects)
            {
                var source = obj.Source;
                var model = NaturePresentation.Resolve(126, source);
                if (model is not { Tree: true } || source.Header.Elevation != 0
                    || (source.Header.Flags & (HexNavigation.Hidden | HexNavigation.Multihex)) != 0
                    || !nav.ShotBlockersAt(source.Header.Tile).Any(b => b.Key == source.Key && b.FidType == 2 && !b.IsDoor)) continue;
                var vertices = new List<Vector3>();
                Vector3 min = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity), max = -min;
                // Read the actual submitted MultiMesh part transforms, including scale/rotation/normalization once.
                foreach (var batch in _natureBatches)
                {
                    var instance = batch.Instances.SingleOrDefault(i => i.Key == source.Key);
                    if (instance == null) continue;
                    Mesh mesh = batch.Node.Multimesh.Mesh;
                    Aabb box = mesh.GetAabb();
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 point = instance.Transform * box.GetEndpoint(i) + origin;
                        min = min.Min(point); max = max.Max(point);
                    }
                    if (!facesByMesh.TryGetValue(mesh, out var faces))
                        facesByMesh.Add(mesh, faces = mesh.GetFaces());
                    vertices.AddRange(faces.Select(v => instance.Transform * v + origin));
                }
                if (!min.IsFinite() || !max.IsFinite() || max.Y < CombatCoverProfile.EyeHeight
                    || min.Y > CombatCoverProfile.LowerHeight || vertices.Count == 0 || vertices.Count % 3 != 0)
                    throw new InvalidDataException("Mapped tall Nature model is missing finite, ground-bound triangle geometry.");
                if (!hashes.TryGetValue(model.Name, out string? hash))
                    hashes.Add(model.Name, hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(ProjectSettings.GlobalizePath(NaturePath(model.Name))))));
                var surface = new CoverSurface(source.Key, source.Header.Tile, 0, CoverHeight.Tall,
                    new(((double)min.X + max.X) / 2, ((double)min.Y + max.Y) / 2, ((double)min.Z + max.Z) / 2),
                    new(((double)max.X - min.X) / 2, ((double)max.Y - min.Y) / 2, ((double)max.Z - min.Z) / 2));
                sources.Add(new(surface, source.Header.Id, source.Header.Pid, source.Header.Fid, source.Offset,
                    source.Header.Rotation, $"0x{source.Header.Flags:X8}", model.Name, hash, vertices.Count / 3));
                geometry.Add(source.Key, vertices.ToArray());
            }
            int expected = data.ResolvedProfile == DataProfile.RestorationProject ? 138 : 88;
            if (sources.Count != expected || _measuredNatureCover.Any(s => s.Surface.Height == CoverHeight.Tall)
                || _campaign.DirectionalCoverEnabled)
                throw new InvalidDataException($"Tall audit lost original tree bindings or activated production geometry: {sources.Count}/{expected}.");

            var loadout = ReadTallAuditLoadout(data);
            var (stats, weapon) = loadout;
            var witnesses = new Dictionary<CoverKind, TallAuditWitness>();
            TallAuditWitness? disagreement = null;
            TallAuditWitness? meshHitWitness = null;
            foreach (var row in sources)
            {
                // Single original source in the probe profile; unrelated trees remain CE shot blockers.
                var profile = new CombatCoverProfile(new[] { row.Surface });
                foreach (var (from, target) in TallAuditPositions(nav, row.Surface.Hex, weapon.Range))
                {
                    CoverKind kind = profile.Evaluate(from, target, 0).Kind;
                    if (kind is not (CoverKind.Full or CoverKind.Corner)) continue;
                    if (witnesses.ContainsKey(kind) && disagreement != null && meshHitWitness != null) continue;
                    var (center, left, right) = TallAuditBodyIntersections(from, target, new[] { geometry[row.Surface.SourceKey] });
                    CoverKind meshKind = center ? CoverKind.Full : left || right ? CoverKind.Corner : CoverKind.None;
                    var witness = ProbeTallAudit(row.Surface.SourceKey, from, target, kind,
                        center, left, right, profile, nav, stats, weapon);
                    witnesses.TryAdd(kind, witness);
                    if (kind != meshKind) disagreement ??= witness;
                    if (center || left || right) meshHitWitness ??= witness;
                }
                if (witnesses.Count == 2 && disagreement != null && meshHitWitness != null) break;
            }
            if (witnesses.Count != 2) throw new InvalidDataException("Tall audit did not find walkable Full and Corner AABB witnesses.");
            if (meshHitWitness == null) throw new InvalidDataException("Tall audit did not verify any body-height triangle intersection.");
            object trunkDraft = CheckTrunkProxyDraft(sources, geometry, loadout);
            if (!before.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))))
                throw new InvalidDataException("Tall audit changed the isolated campaign checkpoint.");
            MapLayoutWriter.Verify(_map!);
            var report = new
            {
                Schema = 6, Map = 126, MapHash = _campaign.Current.Map.Source.Sha256, Profile = data.ResolvedProfile.ToString(),
                Measurement = "Rendered mesh-part AABBs with actual MultiMesh transforms in HexCenter coordinates",
                MeshComparison = "Double-sided segment/triangle intersections; three fixed reference-body samples; not material opacity or perception",
                ActivatedInWorldSession = false, CheckpointUnchanged = true, WeaponSuppliedOnlyToProbe = true,
                ProductionTallSources = 0, Sources = sources, Witnesses = witnesses.Values.ToArray(),
                AabbMeshDisagreement = disagreement, MeshHitWitness = meshHitWitness, SearchRadius = TallAuditSearchRadius,
                TrunkProxyDraft = trunkDraft
            };
            string path = ProjectSettings.GlobalizePath("res://.local/cov001-tall-audit-" + _campaign.Current.Map.Source.Sha256[..12] + ".json");
            File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            GD.Print($"COV_TALL_AUDIT_OK: {sources.Count} original trees; measured tall geometry, Full/Corner probes, read-only preview/refusal, unchanged checkpoint; AABB/mesh disagreement={disagreement != null}; runtime Tall disabled; report {path}.");
        }
        finally
        {
            _campaign = baseline; _natureEnabled = natureEnabled; BindCurrentArea(); ChangeElevation(baseline.Location.Elevation);
            if (!initial.SequenceEqual(CheckpointFile.Encode(baseline.Capture(_mapCatalog.Source.Sha256))))
                throw new InvalidDataException("Tall audit changed the original campaign.");
        }
    }

    private static TallAuditLoadout ReadTallAuditLoadout(GameData data)
    {
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var gun = WeaponPrototypeData.Read(prototypes.Get(8));
        var ammo = AmmoPrototypeData.Read(prototypes.Get(29));
        var weapon = CombatWeapon.Primary("10mm pistol [isolated tall audit]", gun, ammo, gun.AmmoCapacity);
        var stats = DerivedCombatStats.ForCharacter(Special.Neutral) with
            { MaxHitPoints = 500, CombatSkills = Enumerable.Repeat(80, 6).ToArray() };
        return new(stats, weapon);
    }

    private static IEnumerable<(int From, int Target)> TallAuditPositions(HexNavigation navigation, int anchor, int range)
    {
        int x = anchor % 200, y = anchor / 200;
        for (int direction = 0; direction < 6; direction++)
        {
            if (FalloutGrid.Neighbor(anchor, direction) is not int target || !navigation.Walkable(target) || navigation.IsExit(target)) continue;
            for (int row = Math.Max(0, y - TallAuditSearchRadius); row <= Math.Min(199, y + TallAuditSearchRadius); row++)
            for (int col = Math.Max(0, x - TallAuditSearchRadius); col <= Math.Min(199, x + TallAuditSearchRadius); col++)
            {
                int from = row * 200 + col;
                if (from != target && navigation.Walkable(from) && !navigation.IsExit(from) && FalloutGrid.Distance(from, target) <= range)
                    yield return (from, target);
            }
        }
    }

    private static (bool Center, bool Left, bool Right) TallAuditBodyIntersections(int from, int target, Vector3[][] meshes)
    {
        var (eye, aim, left, right) = TallAuditBodyRays(from, target);
        bool Hit(Vector3 end) => meshes.Any(faces => SegmentHitsMesh(eye, end, faces));
        return (Hit(aim), Hit(left), Hit(right));
    }

    private static (Vector3 Eye, Vector3 Aim, Vector3 Left, Vector3 Right) TallAuditBodyRays(int from, int target)
    {
        GroundPoint a = FalloutGrid.HexCenter(from), b = FalloutGrid.HexCenter(target);
        double vx = a.X - b.X, vz = a.Z - b.Z, length = Math.Sqrt(vx * vx + vz * vz);
        var eye = new Vector3((float)a.X, (float)CombatCoverProfile.EyeHeight, (float)a.Z);
        var aim = new Vector3((float)b.X, (float)CombatCoverProfile.AimHeight, (float)b.Z);
        double sideX = -vz / length * CombatCoverProfile.BodyRadius, sideZ = vx / length * CombatCoverProfile.BodyRadius;
        var left = new Vector3((float)(b.X + sideX), aim.Y, (float)(b.Z + sideZ));
        var right = new Vector3((float)(b.X - sideX), aim.Y, (float)(b.Z - sideZ));
        return (eye, aim, left, right);
    }

    private static TallAuditWitness ProbeTallAudit(string sourceKey, int from, int targetHex, CoverKind kind,
        bool center, bool left, bool right, CombatCoverProfile profile, HexNavigation nav, DerivedCombatStats stats, CombatWeapon weapon)
    {
        (string Status, int Ap, int Rounds, int Calls) Probe(CombatCoverProfile? geometry)
        {
            var actor = new CombatantState("tall-audit-actor", "probe", null, 0, true, from, 0, stats, weapon, 500);
            var target = new CombatantState("tall-audit-target", "probe target", null, 1, false, targetHex, 0, stats, CombatWeapon.Unarmed(), 500);
            var random = new CoverProbeRandom();
            var fight = new CombatSession(new[] { actor, target }, nav, random, actor.Id, cover: geometry);
            int ap = actor.ActionPoints, rounds = actor.Weapon.Rounds;
            var action = CombatActionProposal.Attack(actor.Id, target.Id);
            var preview = fight.Preview(action);
            var cover = fight.CoverAt(actor, target);
            if (geometry != null && (cover.Kind != kind || !cover.Sources.Contains(sourceKey)
                || preview.ToHit?.Cover != kind || kind == CoverKind.Full && preview.Status != CombatActionStatus.AimBlocked))
                throw new InvalidDataException("Tall probe lost the original source binding.");
            if (preview.Status is not (CombatActionStatus.Ready or CombatActionStatus.AimBlocked))
                throw new InvalidDataException("Tall audit witness is unusable for reasons other than line of fire.");
            if (preview.Status != CombatActionStatus.Ready)
            {
                var refused = fight.Execute(action);
                if (refused.Status != preview.Status || refused.Events.Length != 0)
                    throw new InvalidDataException("Refused tall audit attack generated effects.");
            }
            // Ready previews are never executed. This is not an acquired weapon or a campaign encounter.
            if (random.Calls != 0 || actor.ActionPoints != ap || actor.Weapon.Rounds != rounds)
                throw new InvalidDataException("Tall audit preview/refusal spent RNG, AP or ammunition.");
            return (preview.Status.ToString(), actor.ActionPoints, actor.Weapon.Rounds, random.Calls);
        }
        var classic = Probe(null); var experimental = Probe(profile);
        return new(sourceKey, from, targetHex, kind.ToString(), center, left, right, classic.Status, experimental.Status,
            experimental.Ap, experimental.Rounds, experimental.Calls);
    }
}
