using FalloutRemake.Geometry;

internal static class TriangleComponentTests
{
    static readonly SightPoint A = new(0, 0, 0), B = new(1, 0, 0), C = new(0, 1, 0), D = new(0, 0, 1);
    static void Assert(bool value, string message) { if (!value) throw new InvalidDataException(message); }
    public static void Run(Action<string, Action> check)
    {
        check("triangle components join exact shared edges across duplicated positions and opposite winding", () =>
        {
            var parts = TriangleComponents.Split(new[] { A, B, C, B, A, D });
            Assert(parts.Count == 1 && parts[0].TriangleIndices.SequenceEqual(new[] { 0, 1 })
                && parts[0].BoundaryEdges == 4 && parts[0].NonManifoldEdges == 0, "Shared-edge component lost.");
        });
        check("triangle components keep vertex-only contacts and nearly equal edges separate without tolerance welding", () =>
        {
            var parts = TriangleComponents.Split(new[] { A, B, C, A, D, new SightPoint(-1, 0, 0) });
            Assert(parts.Count == 2 && parts.All(p => p.BoundaryEdges == 3), "Single vertex merged islands.");
            parts = TriangleComponents.Split(new[] { A, B, C, new SightPoint(0, 0, 1e-9), new(1, 0, 1e-9), D });
            Assert(parts.Count == 2, "Near positions were welded.");
        });
        check("triangle components retain original face indices and distinguish closed edge incidence from an open island", () =>
        {
            var parts = TriangleComponents.Split(new[] { new SightPoint(10, 0, 0), new(11, 0, 0), new(10, 1, 0),
                A, B, C, A, D, B, A, C, D, B, D, C });
            Assert(parts.Count == 2 && parts[0].TriangleIndices.SequenceEqual(new[] { 1, 2, 3, 4 })
                && parts[0].BoundaryEdges == 0 && parts[0].NonManifoldEdges == 0
                && parts[1].TriangleIndices.Single() == 0 && parts[1].BoundaryEdges == 3, "Incidence or original indices changed.");
        });
        check("triangle components report nonmanifold shared edges rather than claiming a repaired closed mesh", () =>
        {
            var parts = TriangleComponents.Split(new[] { A, B, C, B, A, D, A, B, new SightPoint(0, -1, 0) });
            Assert(parts.Count == 1 && parts[0].NonManifoldEdges == 1 && parts[0].BoundaryEdges == 6, "Nonmanifold fan hidden.");
        });
        check("triangle component results own their immutable indices and deterministic tie order", () =>
        {
            var input = new[] { A, B, C, new SightPoint(10, 0, 0), new(11, 0, 0), new(10, 1, 0) };
            var parts = TriangleComponents.Split(input); input[0] = new(99, 99, 99);
            Assert(parts[0].TriangleIndices.Single() == 0 && parts[1].TriangleIndices.Single() == 1, "Tie order or snapshot changed.");
            try { ((IList<int>)parts[0].TriangleIndices)[0] = 12; }
            catch (NotSupportedException) { return; }
            throw new InvalidDataException("Component indices are mutable.");
        });
        check("triangle components reject malformed nonfinite and repeated-position faces while accepting an empty set", () =>
        {
            Assert(TriangleComponents.Split(Array.Empty<SightPoint>()).Count == 0, "Empty mesh not empty.");
            foreach (var input in new[] { new[] { A }, new[] { A, A, B }, new[] { A, B, new SightPoint(double.NaN, 0, 0) } })
            {
                try { TriangleComponents.Split(input); } catch (ArgumentException) { continue; }
                throw new InvalidDataException("Malformed geometry accepted.");
            }
        });
    }
}
