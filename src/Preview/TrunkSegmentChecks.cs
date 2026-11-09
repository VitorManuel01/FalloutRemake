using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private sealed record TrunkSegment(string Label, SightPoint Center, SightPoint HalfSize);
    private sealed record TrunkSegmentRotation(int Rotation, int BoundaryIntersections, int Samples,
        int PrincipalConsistentSamples, int WholeMeshConsistentSamples);

    private object CheckTrunkSegments(Vector3[] normalized, IReadOnlyList<TallAuditSource> sources,
        IReadOnlyDictionary<string, Vector3[]> worldFaces)
    {
        var components = TriangleComponents.Split(normalized.Select(v => new SightPoint(v.X, v.Y, v.Z)).ToArray());
        int[] expected = { 922, 35, 30, 30, 29, 29, 15, 11, 10, 8, 8, 5, 4 };
        if (!components.Select(c => c.TriangleIndices.Count).SequenceEqual(expected)
            || components[0].BoundaryEdges != 6 || components[0].NonManifoldEdges != 0)
            throw new InvalidDataException("Imported trunk component topology differs from the audited model.");
        var principal = components[0].TriangleIndices.SelectMany(i => normalized.Skip(i * 3).Take(3)).ToArray();
        var segments = new[]
        {
            new TrunkSegment("A", new(.02, .35, .13), new(.03, .15, .03)),
            new TrunkSegment("B", new(0, .675, 0), new(.05, .175, .05)),
            new TrunkSegment("C", new(-.01, 1.025, -.01), new(.05, .175, .05)),
            new TrunkSegment("D", new(.06, 1.35, -.04), new(.04, .15, .04))
        };
        var comparison = Enumerable.Range(0, 6).Select(rotation =>
        {
            var basis = new Basis(Vector3.Up, rotation * Mathf.Pi / 3);
            var whole = normalized.Select(v => basis * v).ToArray();
            var main = principal.Select(v => basis * v).ToArray();
            var (center, half) = RotateBounds(new(-.14, .85, -.08), new(.01, .65, .01), rotation);
            return SampleBox(rotation, center, half, 14, whole, main);
        }).ToArray();
        if (comparison.Any(c => c.PrincipalConsistentSamples != 70 || c.BoundaryIntersections != 0))
            throw new InvalidDataException("Principal-component samples of the original narrow candidate differ.");

        var drafts = segments.Select(segment => new
        {
            segment.Label, LocalCenter = segment.Center, LocalHalfSize = segment.HalfSize,
            Rotations = Enumerable.Range(0, 6).Select(rotation =>
            {
                var basis = new Basis(Vector3.Up, rotation * Mathf.Pi / 3);
                var (center, half) = RotateBounds(segment.Center, segment.HalfSize, rotation);
                return SampleBox(rotation, center, half, 5, normalized.Select(v => basis * v).ToArray(), principal.Select(v => basis * v).ToArray());
            }).ToArray()
        }).ToArray();
        if (drafts.Any(s => s.Rotations.Any(r => r.BoundaryIntersections != 0 || r.PrincipalConsistentSamples != 25)))
            throw new InvalidDataException("A segmented candidate intersects the whole mesh or fails principal-component sampling.");

        // Negative control: the enclosing union is not an equivalent shape. Do not send these parts to CoverSurface.
        var unionMin = new SightPoint(segments.Min(s => s.Center.X - s.HalfSize.X), .2, segments.Min(s => s.Center.Z - s.HalfSize.Z));
        var unionMax = new SightPoint(segments.Max(s => s.Center.X + s.HalfSize.X), 1.5, segments.Max(s => s.Center.Z + s.HalfSize.Z));
        var unionCenter = new SightPoint((unionMin.X + unionMax.X) / 2, .85, (unionMin.Z + unionMax.Z) / 2);
        var unionHalf = new SightPoint((unionMax.X - unionMin.X) / 2, .65, (unionMax.Z - unionMin.Z) / 2);
        var unionHits = Enumerable.Range(0, 6).Select(rotation =>
        {
            var basis = new Basis(Vector3.Up, rotation * Mathf.Pi / 3);
            var (center, half) = RotateBounds(unionCenter, unionHalf, rotation);
            return BoundaryIntersections(normalized.Select(v => basis * v).ToArray(), center, half);
        }).ToArray();
        if (unionHits.Any(count => count == 0)) throw new InvalidDataException("Collapsed union negative control no longer intersects the mesh.");

        var bindings = sources.Select(source =>
        {
            var obj = _layout!.Objects.Single(o => o.Source.Key == source.Surface.SourceKey);
            var parts = segments.Select(segment =>
            {
                var (center, half) = RotateBounds(segment.Center, segment.HalfSize, source.Rotation);
                center = center with { X = center.X + (float)obj.Position.X + (float)_layout.Origin.X,
                    Z = center.Z + (float)obj.Position.Z + (float)_layout.Origin.Z };
                int hits = BoundaryIntersections(worldFaces[source.Surface.SourceKey], center, half);
                if (hits != 0) throw new InvalidDataException("A placed segment intersects the rendered whole-mesh boundary.");
                return new { segment.Label, Center = center, HalfSize = half, BoundaryIntersections = hits };
            }).ToArray();
            return new { SourceKey = source.Surface.SourceKey, source.Id, source.Pid, source.Fid, source.Offset,
                source.Surface.Hex, source.Surface.Elevation, source.Rotation, Parts = parts };
        }).ToArray();
        var compound = new CompoundCoverProfile(bindings.Select(source => new CompoundCoverSource(source.SourceKey,
            source.Hex, source.Elevation, CoverHeight.Tall, source.Parts.Select(part => new CoverVolume(part.Center, part.HalfSize)))));
        object activeBinding = CheckCompoundBinding(compound);
        if (compound.Sources.Count != bindings.Length || compound.VolumeCount != bindings.Length * 4)
            throw new InvalidDataException("Compound contract confused original source count with volume count.");
        int gapWitnesses = 0;
        foreach (var shape in compound.Sources)
        {
            var obj = _layout!.Objects.Single(o => o.Source.Key == shape.SourceKey);
            var basis = new Basis(Vector3.Up, obj.Source.Header.Rotation * Mathf.Pi / 3);
            SightPoint Placed(double x, double y, double z)
            {
                var p = basis * new Vector3((float)x, 0, (float)z);
                return new(p.X + (float)obj.Position.X + (float)_layout.Origin.X, y,
                    p.Z + (float)obj.Position.Z + (float)_layout.Origin.Z);
            }
            var from = Placed(.02, .5, .06); var to = Placed(.02, .5, .09);
            var (union, extent) = RotateBounds(unionCenter, unionHalf, obj.Source.Header.Rotation);
            union = union with { X = union.X + (float)obj.Position.X + (float)_layout.Origin.X,
                Z = union.Z + (float)obj.Position.Z + (float)_layout.Origin.Z };
            if (shape.Intersects(from, to) || !new CoverVolume(union, extent).Intersects(from, to)
                || !shape.Intersects(Placed(.02, .35, .11), Placed(.02, .35, .15))
                || !shape.Intersects(Placed(-.02, .675, 0), Placed(.02, .675, 0)))
                throw new InvalidDataException("Compound contract filled a real A/B gap or lost an actual part intersection.");
            gapWitnesses++;
        }
        bool FootprintsOverlap(TrunkSegment a, TrunkSegment b) => Math.Abs(a.Center.X - b.Center.X) <= a.HalfSize.X + b.HalfSize.X
            && Math.Abs(a.Center.Z - b.Center.Z) <= a.HalfSize.Z + b.HalfSize.Z;
        var interfaces = Enumerable.Range(0, segments.Length - 1).Select(i => new
            { From = segments[i].Label, To = segments[i + 1].Label, FootprintsOverlap = FootprintsOverlap(segments[i], segments[i + 1]) }).ToArray();
        GD.Print($"COV_TRUNK_COMPONENTS_OK: {components.Count} exact-edge components, principal 922 faces with 6 boundary edges; original narrow box principal samples 70/70 in 6 rotations; whole-mesh diagnostic retained.");
        GD.Print($"COV_TRUNK_SEGMENTS_OK: 4 source-grouped candidate parts, 25/25 principal samples per rotation, zero whole-mesh boundary hits; {bindings.Length} original sources; enclosing union rejected; not solid-certified or runtime eligible.");
        GD.Print($"COV_COMPOUND_CONTRACT_OK: {compound.Sources.Count} original sources, {compound.VolumeCount} volumes; {gapWitnesses} source-bound gap/positive witnesses; isolated geometry contract only, no runtime registration.");
        return new
        {
            State = "ProposedSegments", RuntimeEligible = false, SolidCertified = false,
            Connectivity = "Undirected shared edges by exact imported positions; no tolerance welding or repair",
            Components = components.Select(c => new { Triangles = c.TriangleIndices.Count, c.BoundaryEdges, c.NonManifoldEdges, FirstTriangleIndex = c.TriangleIndices[0] }),
            NarrowCandidateComparison = comparison, Segments = drafts, Interfaces = interfaces,
            InterfaceCoordinates = "Unrotated normalized boxes; current source rotations are zero. Rotated enclosing AABBs can overlap differently.",
            CollapsedUnionBoundaryHits = unionHits,
            SourceBindings = bindings, ExistingCoverContractCompatible = false,
            CompoundContract = new { Sources = compound.Sources.Count, Volumes = compound.VolumeCount, GapWitnesses = gapWitnesses,
                Verified = true, RuntimeIntegrated = false, SolidCertified = false, OriginalSourceKeys = compound.Sources.Select(s => s.SourceKey).ToArray() },
            ActiveSourceBinding = activeBinding,
            Limitations = "Principal samples are not a closed-solid proof; local A/B footprints are separated at their interface. No part alone spans the existing Tall body interval. No campaign attack or HUD integration.",
            NextStep = "Design a separate experimental combat adapter with explicit opt-in and preserved CE line blockers; no live Tall producer yet."
        };
    }

    private static TrunkSegmentRotation SampleBox(int rotation, SightPoint center, SightPoint half, int levels, Vector3[] whole, Vector3[] principal)
    {
        int tested = 0, mainPass = 0, wholePass = 0;
        for (int level = 0; level < levels; level++)
        {
            float y = (float)(center.Y - half.Y + 2 * half.Y * level / (levels - 1));
            foreach (var offset in new[] { (0d, 0d), (-half.X, -half.Z), (-half.X, half.Z), (half.X, -half.Z), (half.X, half.Z) })
            {
                var point = new Vector3((float)(center.X + offset.Item1), y, (float)(center.Z + offset.Item2));
                tested++;
                if (TrunkParityInside(point, principal)) mainPass++;
                if (TrunkParityInside(point, whole)) wholePass++;
            }
        }
        return new(rotation, BoundaryIntersections(whole, center, half), tested, mainPass, wholePass);
    }
}
