using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private const string TrunkDraftModel = "BlastedForestBurntTreeStump01";
    private const string TrunkDraftHash = "C3D428A26912E27FA780E273DAC4A3F27899D40996706BBD16C5404196503FDF";
    private sealed record TrunkDraftRotation(int Rotation, SightPoint Center, SightPoint HalfSize,
        int BoundaryIntersections, int Samples, int ConsistentParitySamples);

    // An authored approximation for review, never an automatic proof of solid wood or a runtime producer.
    private object CheckTrunkProxyDraft(IReadOnlyList<TallAuditSource> sources, IReadOnlyDictionary<string, Vector3[]> worldFaces, TallAuditLoadout loadout)
    {
        if (sources.Count == 0 || sources.Any(s => s.Model != TrunkDraftModel || s.ModelSha256 != TrunkDraftHash)
            || !_natureAssets.TryGetValue(TrunkDraftModel, out var asset) || asset == null)
            throw new InvalidDataException("Trunk draft requires the specifically audited local Nature model.");
        float scale = 1.25f / Math.Max(asset.Bounds.Size.X, asset.Bounds.Size.Z);
        var anchor = asset.Bounds.Position + new Vector3(asset.Bounds.Size.X / 2, 0, asset.Bounds.Size.Z / 2);
        var normalized = asset.Parts.SelectMany(p => p.Mesh.GetFaces().Select(v => (p.Transform * v - anchor) * scale)).ToArray();
        var localCenter = new SightPoint(-.14, .85, -.08);
        var localHalf = new SightPoint(.01, .65, .01);
        var proposed = CheckRotations(localHalf, samples: true);
        var widened = CheckRotations(new(.02, .65, .02), samples: false);
        var extended = CheckRotations(new(.01, .66, .01), samples: false);
        File.WriteAllText(ProjectSettings.GlobalizePath("res://.local/trunk-proxy-draft-diagnostics.json"),
            System.Text.Json.JsonSerializer.Serialize(new { Proposed = proposed, Wider = widened, Extended = extended }));
        if (proposed.Any(r => r.BoundaryIntersections != 0)
            || widened.Count(r => r.BoundaryIntersections > 0) != 4
            || extended.Any(r => r.BoundaryIntersections == 0))
            throw new InvalidDataException("Trunk proposal or its wider/extended negative controls differ from the audited model.");
        bool samplesConsistent = proposed.All(r => r.ConsistentParitySamples == r.Samples);
        string state = samplesConsistent ? "Proposed" : "Rejected";

        var bound = new List<CoverSurface>();
        foreach (var source in sources)
        {
            var obj = _layout!.Objects.Single(o => o.Source.Key == source.Surface.SourceKey);
            var (center, half) = RotateBounds(localCenter, localHalf, source.Rotation);
            // Actual scene anchor, including original pixel offsets and the layout origin; not an assumed tile center.
            center = center with { X = center.X + (float)obj.Position.X + (float)_layout.Origin.X,
                Z = center.Z + (float)obj.Position.Z + (float)_layout.Origin.Z };
            if (BoundaryIntersections(worldFaces[source.Surface.SourceKey], center, half) != 0)
                throw new InvalidDataException("Placed trunk draft intersects rendered boundary triangles.");
            bound.Add(new(source.Surface.SourceKey, source.Surface.Hex, source.Surface.Elevation, CoverHeight.Tall, center, half));
        }
        _ = new CombatCoverProfile(bound); // Validate the existing body/identity contract without registering it anywhere.
        object segmentedAudit = CheckTrunkSegments(normalized, sources, worldFaces, loadout);
        GD.Print($"COV_TRUNK_PROXY_DRAFT_OK: {bound.Count} source-bound draft boxes; state={state}; 6 rotations, 70 four-direction parity samples each, wider/extended controls rejected; not solid-certified, not runtime eligible.");
        return new
        {
            State = state, Reason = samplesConsistent ? "SamplingOnly" : "SamplesInconsistent", SolidCertified = false,
            RuntimeEligible = false, Model = TrunkDraftModel, ModelSha256 = TrunkDraftHash,
            LocalCenter = localCenter, LocalHalfSize = localHalf, WidthFraction = .02 / 1.25,
            Measurement = "Authored normalized-model box, rotated enclosing AABB, complete triangle/AABB SAT and finite slice parity samples",
            Limitation = "Open details and T-junctions prevent a solid-volume claim; parity samples do not certify the space between samples. Very narrow: no gameplay usefulness or HUD attack established.",
            ModeledRotations = proposed, RejectedWiderVariant = widened, RejectedExtendedVariant = extended, SourceBoundDrafts = bound,
            SegmentedAudit = segmentedAudit,
            NextStep = "Define a source-grouped multi-volume contract and gameplay usefulness before any opt-in Tall producer."
        };

        TrunkDraftRotation[] CheckRotations(SightPoint half, bool samples)
        {
            return Enumerable.Range(0, 6).Select(rotation =>
            {
                var basis = new Basis(Vector3.Up, rotation * Mathf.Pi / 3);
                var faces = normalized.Select(v => basis * v).ToArray();
                var (center, extent) = RotateBounds(localCenter, half, rotation);
                int tested = 0, inside = 0;
                if (samples)
                    for (int level = 0; level < 14; level++)
                    {
                        double y = .2 + level * .1;
                        foreach (var offset in new[] { (0d, 0d), (-extent.X, -extent.Z), (-extent.X, extent.Z), (extent.X, -extent.Z), (extent.X, extent.Z) })
                        {
                            tested++;
                            if (TrunkParityInside(new((float)(center.X + offset.Item1), (float)y, (float)(center.Z + offset.Item2)), faces)) inside++;
                        }
                    }
                return new TrunkDraftRotation(rotation, center, extent, BoundaryIntersections(faces, center, extent), tested, inside);
            }).ToArray();
        }
    }

    private static (SightPoint Center, SightPoint Half) RotateBounds(SightPoint center, SightPoint half, int rotation)
    {
        // Use the renderer's yaw convention. The enclosing AABB expands at 60/120 degrees, so each is audited separately.
        var basis = new Basis(Vector3.Up, rotation * Mathf.Pi / 3);
        var point = basis * new Vector3((float)center.X, 0, (float)center.Z);
        return (new(point.X, center.Y, point.Z),
            new(Math.Abs(basis.X.X) * half.X + Math.Abs(basis.Z.X) * half.Z, half.Y,
                Math.Abs(basis.X.Z) * half.X + Math.Abs(basis.Z.Z) * half.Z));
    }

    private static int BoundaryIntersections(Vector3[] faces, SightPoint center, SightPoint half)
    {
        int hits = 0;
        static SightPoint Point(Vector3 v) => new(v.X, v.Y, v.Z);
        for (int i = 0; i < faces.Length; i += 3)
            if (TriangleBounds.Intersects(Point(faces[i]), Point(faces[i + 1]), Point(faces[i + 2]), center, half)) hits++;
        return hits;
    }

    private static bool TrunkParityInside(Vector3 point, Vector3[] faces)
    {
        // Consistency on four horizontal rays is a sampled diagnostic, not a watertight-mesh/volume certificate.
        foreach (var direction in new[] { Vector3.Right, Vector3.Left, Vector3.Forward, Vector3.Back })
        {
            var hits = new List<Vector3>();
            Vector3 end = point + direction * 4;
            for (int i = 0; i < faces.Length; i += 3)
            {
                var hit = Geometry3D.SegmentIntersectsTriangle(point, end, faces[i], faces[i + 1], faces[i + 2]);
                if (hit.VariantType == Variant.Type.Nil)
                    hit = Geometry3D.SegmentIntersectsTriangle(point, end, faces[i + 2], faces[i + 1], faces[i]);
                if (hit.VariantType != Variant.Type.Nil && !hits.Any(p => p.DistanceSquaredTo(hit.AsVector3()) <= 1e-10f)) hits.Add(hit.AsVector3());
            }
            if (hits.Count % 2 == 0) return false;
        }
        return true;
    }
}
