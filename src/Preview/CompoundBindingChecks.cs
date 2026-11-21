using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private object CheckCompoundBinding(CompoundCoverProfile profile, IReadOnlyDictionary<string, Vector3[]> worldFaces, TallAuditLoadout loadout)
    {
        if (_campaign == null || _mapCatalog == null) throw new InvalidDataException("Compound binding audit needs a world.");
        var world = _campaign; int map = world.CurrentMap; string hash = world.Current.Map.Source.Sha256;
        int elevation = world.Location.Elevation;
        byte[] before = CheckpointFile.Encode(world.Capture(_mapCatalog.Source.Sha256));
        bool enabled = world.DirectionalCoverEnabled; int registered = world.CombatCoverSourceCount;
        var binding = WorldCompoundCoverBinding.Create(world, map, hash, elevation, profile);
        var first = profile.Sources[0];
        int neighbor = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(first.Hex, d)).First(h => h.HasValue)!.Value;
        if (binding.CapturedSourceCount != profile.Sources.Count || binding.CapturedVolumeCount != profile.VolumeCount
            || binding.InactiveSourceKeys.Count != 0 || !binding.IsCurrent(world)
            || !binding.TryEvaluate(world, first.Hex, neighbor, out _))
            throw new InvalidDataException("Measured compound geometry did not bind to the live source snapshot.");
        int rejected = 0;
        void Reject(Action attempt)
        {
            try { attempt(); }
            catch (Exception e) when (e is ArgumentException or InvalidDataException) { rejected++; return; }
            throw new InvalidDataException("Foreign compound binding metadata was accepted.");
        }
        Reject(() => WorldCompoundCoverBinding.Create(world, map == 0 ? 1 : 0, hash, elevation, profile));
        Reject(() => WorldCompoundCoverBinding.Create(world, map, hash + "-foreign", elevation, profile));
        Reject(() => WorldCompoundCoverBinding.Create(world, map, hash, (elevation + 1) % 3, profile));
        Reject(() => WorldCompoundCoverBinding.Create(world, map, hash, elevation, new(new[] {
            new CompoundCoverSource("audit:unknown-compound-source", first.Hex, elevation, first.Height, first.Volumes) })));
        Reject(() => WorldCompoundCoverBinding.Create(world, map, hash, elevation, new(new[] {
            new CompoundCoverSource(first.SourceKey, neighbor, elevation, first.Height, first.Volumes) })));
        Reject(() => WorldCompoundCoverBinding.Create(world, map, hash, elevation, new(new[] {
            new CompoundCoverSource(first.SourceKey, first.Hex, (elevation + 1) % 3, first.Height, first.Volumes) })));
        object experimentalCombat = CheckMeasuredCompoundCombat(world, binding, worldFaces, loadout);
        if (!before.SequenceEqual(CheckpointFile.Encode(world.Capture(_mapCatalog.Source.Sha256)))
            || enabled != world.DirectionalCoverEnabled || registered != world.CombatCoverSourceCount || !binding.IsCurrent(world))
            throw new InvalidDataException("Binding audit mutated the campaign, cover choice or registered geometry.");
        GD.Print($"COV_COMPOUND_BINDING_OK: {binding.CapturedSourceCount} original sources/{binding.CapturedVolumeCount} volumes, fresh owning-world navigation; {rejected} forged context/source cases refused; checkpoint and legacy registration unchanged; no combat policy installed.");
        return new { Verified = true, Map = map, MapHash = hash, Elevation = elevation,
            Sources = binding.CapturedSourceCount, Volumes = binding.CapturedVolumeCount, Inactive = binding.InactiveSourceKeys.Count,
            RejectedPlans = rejected, CheckpointUnchanged = true, RuntimeIntegrated = false,
            Scope = "Read-only binding to the owning world's current roots and shot/walk blocker stamps",
            ExperimentalCombat = experimentalCombat };
    }
}
