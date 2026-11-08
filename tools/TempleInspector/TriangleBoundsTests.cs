using FalloutRemake.Geometry;

internal static class TriangleBoundsTests
{
    private static readonly SightPoint Zero = new(0, 0, 0), Unit = new(1, 1, 1);
    private static void Assert(bool value, string message) { if (!value) throw new InvalidDataException(message); }
    public static void Run(Action<string, Action> check)
    {
        check("triangle box overlap detects crossings with no enclosed vertex and treats face contact conservatively", () =>
        {
            Assert(TriangleBounds.Intersects(new(-3, 0, -3), new(3, 0, -3), new(0, 0, 3), Zero, Unit), "Crossing plane lost.");
            Assert(TriangleBounds.Intersects(new(-3, 1, -3), new(3, 1, -3), new(0, 1, 3), Zero, Unit), "Touching face lost.");
            Assert(!TriangleBounds.Intersects(new(-3, 1.001, -3), new(3, 1.001, -3), new(0, 1.001, 3), Zero, Unit), "Gap erased.");
        });
        check("triangle box overlap refuses bounding-box false positives and preserves winding and axis symmetry", () =>
        {
            SightPoint[] miss = { new(4, 0, 0), new(0, 4, 0), new(0, 0, 4) };
            for (int axis = 0; axis < 3; axis++)
            {
                SightPoint Rotate(SightPoint p) => axis switch { 0 => p, 1 => new(p.Y, p.Z, p.X), _ => new(p.Z, p.X, p.Y) };
                var a = Rotate(miss[0]); var b = Rotate(miss[1]); var c = Rotate(miss[2]);
                Assert(!TriangleBounds.Intersects(a, b, c, Zero, Unit) && !TriangleBounds.Intersects(c, b, a, Zero, Unit), "Triangle bounds alone claimed overlap.");
            }
            Assert(!TriangleBounds.Intersects(new(2, 2, -4), new(2, 2, 4), new(.9, 3, 0), Zero, Unit), "Edge-axis separation missed.");
        });
        check("triangle box overlap preserves tiny translated geometry and handles degenerate faces as points or segments", () =>
        {
            Assert(TriangleBounds.Intersects(new(100, .85, 80), new(100.001, .85, 80), new(100, .86, 80), new(100, .85, 80), new(.01, .65, .01)), "Narrow trunk geometry lost.");
            Assert(TriangleBounds.Intersects(Zero, Zero, Zero, Zero, Unit), "Interior point lost.");
            Assert(!TriangleBounds.Intersects(new(2, 2, 0), new(3, 2, 0), new(4, 2, 0), Zero, Unit), "Exterior degenerate segment accepted.");
        });
        check("triangle box overlap rejects nonfinite geometry and invalid extents", () =>
        {
            foreach (var half in new[] { new SightPoint(0, 1, 1), new(-1, 1, 1), new(double.NaN, 1, 1) })
            {
                try { TriangleBounds.Intersects(Zero, Unit, new(0, 1, 0), Zero, half); }
                catch (ArgumentOutOfRangeException) { continue; }
                throw new InvalidDataException("Invalid box accepted.");
            }
            try { TriangleBounds.Intersects(new(double.PositiveInfinity, 0, 0), Unit, Zero, Zero, Unit); }
            catch (ArgumentOutOfRangeException) { return; }
            throw new InvalidDataException("Nonfinite triangle accepted.");
        });
    }
}
