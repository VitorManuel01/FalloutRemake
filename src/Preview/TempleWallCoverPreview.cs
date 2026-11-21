using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private sealed record ValidatedTempleWall(int Elevation, int Tile, int Offset, ArchitectureModule Module, double Length,
        SightPoint Center, SightPoint HalfSize, string MeshHash);

    private static readonly ValidatedTempleWall RpuWallCorner = new(1, 17110, 333476, ArchitectureModule.Corner1, .75,
        new(77.1802063, 1.125, 84.6226807), new(.46169281, 1.12497163, .46247482),
        "0728120D5E82A0A7E9DD2ECFCFF58987D26EE41FA57466040F7BF2BEFC2720DE");
    private static readonly ValidatedTempleWall VanillaWallEnd = new(0, 12670, 152360, ArchitectureModule.End1, .4216894944,
        new(111.5526428, 1.12502074, 62.9159317), new(.20894241, 1.12497926, .17288971),
        "E263A1CBF0DAD756A8708886B9D41F8C4383CBAC10E467907B2E6022DAF6B9DD");

    private sealed record MeasuredWallPart(ArchitecturePiece Piece, Mesh Mesh, string[] Keys, Transform3D ToLocal, CoverVolume Bounds);

    private CompoundCoverSource? _validatedTempleWallSource;

    private static ValidatedTempleWall? ValidatedWallFor(string mapHash) => mapHash switch
    {
        TempleBarrierEffectProposal.RpuMapHash => RpuWallCorner,
        TempleBarrierEffectProposal.MapHash => VanillaWallEnd,
        _ => null
    };

    private WorldCompoundCoverBinding? BindValidatedTempleWall(WorldSession world)
    {
        if (world.CurrentMap != 3 || _layout == null || !ArchitectureActive) return null;
        string hash = world.Current.Map.Source.Sha256;
        var expected = ValidatedWallFor(hash);
        if (expected == null || _layout.Elevation != expected.Elevation) return null;

        try
        {
            _validatedTempleWallSource ??= MeasureValidatedTempleWall(expected, hash, _layout.Origin);
            if (_validatedTempleWallSource == null) return null;
            var binding = WorldCompoundCoverBinding.Create(world, 3, hash, expected.Elevation, new(new[] { _validatedTempleWallSource }));
            return binding.CapturedSourceCount == 1 ? binding : null;
        }
        catch (Exception error) when (error is ArgumentException or InvalidDataException)
        {
            GD.Print("TEMPLE_WALL_COVER_UNAVAILABLE: " + error.Message);
            return null;
        }
    }

    private CompoundCoverSource? MeasureValidatedTempleWall(ValidatedTempleWall expected, string mapHash, GroundPoint origin)
    {
        string source = FormattableString.Invariant($"{mapHash}:{expected.Offset}");
        // Both audited modules run along X. The Vanilla wall root also owns a separate Z-running module.
        var candidates = _architectureParts.Where(part => part.Piece is { } piece && piece.Module == expected.Module
            && piece.Direction == new GroundPoint(1, 0) && Math.Abs(piece.Length - expected.Length) <= .0001
            && part.Keys.Contains(source, StringComparer.Ordinal) && part.Keys.All(key => key == source)
            && part.Node is MeshInstance3D { Mesh: not null }).Take(2).ToArray();
        if (candidates.Length != 1) return null;

        var measured = MeasureWallPart(candidates[0], new((float)origin.X, 0, (float)origin.Z));
        static bool Near(SightPoint a, SightPoint b) => Math.Abs(a.X - b.X) <= .0001 && Math.Abs(a.Y - b.Y) <= .0001 && Math.Abs(a.Z - b.Z) <= .0001;
        if (!Near(measured.Bounds.Center, expected.Center) || !Near(measured.Bounds.HalfSize, expected.HalfSize)) return null;
        var faces = measured.Mesh.GetFaces();
        if (MeshFacesHash(faces) != expected.MeshHash) return null;
        var shape = new CompoundCoverSource(source, expected.Tile, expected.Elevation, CoverHeight.Tall, new[] { measured.Bounds });
        return RefineWallSource(shape, measured.ToLocal, faces);
    }

    private static MeasuredWallPart MeasureWallPart(ArchitecturePart part, Vector3 origin)
    {
        var node = (MeshInstance3D)part.Node;
        var mesh = node.Mesh!;
        var transform = node.GlobalTransform;
        transform.Origin += origin;
        var box = mesh.GetAabb();
        Vector3 min = transform * box.GetEndpoint(0), max = min;
        for (int i = 1; i < 8; i++)
        {
            Vector3 point = transform * box.GetEndpoint(i);
            min = min.Min(point);
            max = max.Max(point);
        }
        Vector3 center = (min + max) * .5f, half = (max - min) * .5f;
        var volume = new CoverVolume(new(center.X, center.Y, center.Z), new(half.X, half.Y, half.Z));
        return new(part.Piece!, mesh, part.Keys.Distinct(StringComparer.Ordinal).ToArray(), transform.AffineInverse(), volume);
    }

    private static CompoundCoverSource RefineWallSource(CompoundCoverSource source, Transform3D toLocal, Vector3[] faces)
    {
        var capturedFaces = (Vector3[])faces.Clone();
        bool Confirm(SightPoint from, SightPoint to) => SegmentHitsMesh(
            toLocal * new Vector3((float)from.X, (float)from.Y, (float)from.Z),
            toLocal * new Vector3((float)to.X, (float)to.Y, (float)to.Z), capturedFaces);
        return new(source.SourceKey, source.Hex, source.Elevation, source.Height, source.Volumes, Confirm);
    }

    private static bool SegmentHitsMesh(Vector3 from, Vector3 to, Vector3[] faces)
    {
        for (int i = 0; i < faces.Length; i += 3)
            if (Geometry3D.SegmentIntersectsTriangle(from, to, faces[i], faces[i + 1], faces[i + 2]).VariantType != Variant.Type.Nil
                || Geometry3D.SegmentIntersectsTriangle(from, to, faces[i + 2], faces[i + 1], faces[i]).VariantType != Variant.Type.Nil) return true;
        return false;
    }

    private static string MeshFacesHash(Vector3[] faces) => Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(faces.AsSpan())));
}
