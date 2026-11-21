using FalloutRemake.Geometry;

internal static class CompoundCoverTests
{
    const int Target = 20100;
    static void Assert(bool value, string message) { if (!value) throw new InvalidDataException(message); }
    static void Reject(Action action)
    { try { action(); } catch (ArgumentException) { return; } throw new InvalidDataException("Invalid compound geometry accepted."); }
    static int Step(int hex, int direction, int count = 1)
    { for (int i = 0; i < count; i++) hex = FalloutGrid.Neighbor(hex, direction)!.Value; return hex; }
    static CoverSurface Surface(int hex, CoverHeight height, string key = "original", int elevation = 0)
    {
        var p = FalloutGrid.HexCenter(hex);
        return new(key, hex, elevation, height, new(p.X, height == CoverHeight.Low ? .4 : 1, p.Z), new(.22, height == CoverHeight.Low ? .4 : 1, .22));
    }
    static CoverVolume LowBox() => new(new(0, .4, 0), new(.2, .4, .2));
    static IEnumerable<T> Guarded<T>(T value, int count)
    { for (int i = 0; i < count; i++) yield return value; throw new InvalidOperationException("Enumerable was read beyond its bound."); }
    public static void Run(Action<string, Action> check)
    {
        check("compound sources own immutable volume and source collections without part identities", () =>
        {
            var volumes = new[] { LowBox(), LowBox() };
            var source = new CompoundCoverSource("original", Target, 0, CoverHeight.Low, volumes);
            var sources = new[] { source }; var profile = new CompoundCoverProfile(sources);
            volumes[0] = new(new(99, .4, 99), new(.2, .4, .2)); sources[0] = new("other", Target, 0, CoverHeight.Low, volumes);
            Assert(profile.Sources.Single().SourceKey == "original" && profile.VolumeCount == 2 && source.Volumes[0].Center.X == 0, "Input collection escaped.");
            try { ((IList<CoverVolume>)source.Volumes)[0] = volumes[0]; }
            catch (NotSupportedException) { return; }
            throw new InvalidDataException("Published volume collection is mutable.");
        });
        check("compound geometry refuses nonfinite zero overflowing bounds and invalid aggregate height declarations", () =>
        {
            foreach (var half in new[] { new SightPoint(0, 1, 1), new(-1, 1, 1), new(double.NaN, 1, 1) }) Reject(() => new CoverVolume(new(0, 0, 0), half));
            Reject(() => new CoverVolume(new(double.MaxValue, 0, 0), new(double.MaxValue, 1, 1)));
            Reject(() => new CoverVolume(new(0, double.PositiveInfinity, 0), new(1, 1, 1)));
            Reject(() => new CompoundCoverSource("x", Target, 0, CoverHeight.Tall, new[] { LowBox() }));
            Reject(() => new CompoundCoverSource("x", Target, 0, CoverHeight.Low, new[] { new CoverVolume(new(0, 1, 0), new(1, 1, 1)) }));
            Reject(() => new CompoundCoverSource("x", Target, 0, CoverHeight.Low, new[] { new CoverVolume(new(0, .6, 0), new(.1, .1, .1)) }));
        });
        check("compound profiles reject invalid metadata null and duplicate sources and bounded enumerable excess", () =>
        {
            Reject(() => new CompoundCoverSource(" ", Target, 0, CoverHeight.Low, new[] { LowBox() }));
            Reject(() => new CompoundCoverSource("x", -1, 0, CoverHeight.Low, new[] { LowBox() }));
            Reject(() => new CompoundCoverSource("x", Target, 3, CoverHeight.Low, new[] { LowBox() }));
            Reject(() => new CompoundCoverSource("x", Target, 0, (CoverHeight)9, new[] { LowBox() }));
            Reject(() => new CompoundCoverSource("x", Target, 0, CoverHeight.Low, Array.Empty<CoverVolume>()));
            Reject(() => new CompoundCoverSource("x", Target, 0, CoverHeight.Low, new CoverVolume[] { null! }));
            Reject(() => new CompoundCoverSource("x", Target, 0, CoverHeight.Low, null!));
            var source = new CompoundCoverSource("x", Target, 0, CoverHeight.Low, new[] { LowBox() });
            Reject(() => new CompoundCoverProfile(new[] { source, source }));
            Reject(() => new CompoundCoverProfile(new CompoundCoverSource[] { null! }));
            Reject(() => new CompoundCoverProfile(null!));
            Reject(() => new CompoundCoverSource("x", Target, 0, CoverHeight.Low, Guarded(LowBox(), CompoundCoverSource.MaxVolumes + 1)));
            Reject(() => new CompoundCoverProfile(Guarded(source, CompoundCoverProfile.MaxSources + 1)));
        });
        check("compound total volume budget counts parts independently of original source count", () =>
        {
            var full = Enumerable.Repeat(LowBox(), CompoundCoverSource.MaxVolumes).ToArray();
            var rows = Enumerable.Range(0, CompoundCoverProfile.MaxVolumes / CompoundCoverSource.MaxVolumes)
                .Select(i => new CompoundCoverSource("source:" + i, Target, 0, CoverHeight.Low, full)).ToArray();
            var profile = new CompoundCoverProfile(rows);
            Assert(profile.VolumeCount == CompoundCoverProfile.MaxVolumes && profile.Sources.Count == rows.Length, "Counts conflated.");
            Reject(() => new CompoundCoverProfile(rows.Append(new("extra", Target, 0, CoverHeight.Low, new[] { LowBox() }))));
        });
        check("compound directional evaluation preserves a vertical gap which a single enclosing AABB fills", () =>
        {
            int hex = Step(Target, 0), from = Step(Target, 0, 5); var p = FalloutGrid.HexCenter(hex);
            var source = new CompoundCoverSource("original", hex, 0, CoverHeight.Tall, new[] {
                new CoverVolume(new(p.X, .25, p.Z), new(.4, .25, .4)), new CoverVolume(new(p.X, 1.8, p.Z), new(.4, .2, .4)) });
            var profile = new CompoundCoverProfile(new[] { source });
            var enclosing = new CombatCoverProfile(new[] { new CoverSurface("original", hex, 0, CoverHeight.Tall, new(p.X, 1, p.Z), new(.4, 1, .4)) });
            Assert(profile.Evaluate(from, Target, 0).Kind == CoverKind.None && enclosing.Evaluate(from, Target, 0).Kind == CoverKind.Full, "Gap became implicit protection.");
            Assert(!source.Intersects(new(p.X, .9, p.Z), new(p.X, 1.2, p.Z))
                && source.Intersects(new(p.X, .1, p.Z), new(p.X, .4, p.Z)), "Part OR lost empty space or real contact.");
        });
        check("compound ray refinement rejects broad-phase misses and can downgrade full cover to a corner", () =>
        {
            int anchor = Step(Target, 0), from = Step(Target, 0, 5);
            var p = FalloutGrid.HexCenter(anchor);
            var end = FalloutGrid.HexCenter(Target);
            var volumes = new[] { new CoverVolume(new(p.X, 1, p.Z), new(.5, 1, .5)) };
            int confirmations = 0;
            var exact = new CompoundCoverSource("wall", anchor, 0, CoverHeight.Tall, volumes, (_, rayEnd) =>
            {
                confirmations++;
                return rayEnd.X != end.X || rayEnd.Z != end.Z;
            });
            Assert(!exact.Intersects(new(p.X, 3, p.Z), new(end.X, 3, end.Z)) && confirmations == 0,
                "Triangle confirmation should be skipped outside the bounds.");
            var bounds = new CompoundCoverSource("wall", anchor, 0, CoverHeight.Tall, volumes);
            var bounded = new CompoundCoverProfile(new[] { bounds }).Evaluate(from, Target, 0);
            var refined = new CompoundCoverProfile(new[] { exact }).Evaluate(from, Target, 0);
            Assert(bounded.Kind == CoverKind.Full && refined.Kind == CoverKind.Corner
                && refined.Sources.SequenceEqual(new[] { "wall" }) && confirmations >= 2,
                "Rejecting the center ray must still evaluate the body edges and preserve source identity.");
        });
        check("3D sight combines exact walls across each body ray beyond the cover adjacency ring", () =>
        {
            int anchor = Step(Target, 0, 3), from = Step(Target, 0, 5);
            var p = FalloutGrid.HexCenter(anchor);
            var target = FalloutGrid.HexCenter(Target);
            var volumes = new[] { new CoverVolume(new(p.X, 1, p.Z), new(.5, 1, .5)) };
            bool Center(SightPoint end) => end.X == target.X && end.Z == target.Z;
            var center = new CompoundCoverSource("center-wall", anchor, 0, CoverHeight.Tall, volumes, (_, end) => Center(end));
            var edges = new CompoundCoverSource("edge-wall", anchor, 0, CoverHeight.Tall, volumes, (_, end) => !Center(end));
            var nominal = new CompoundCoverSource("box", anchor, 0, CoverHeight.Tall, volumes);
            var together = new CompoundCoverProfile(new[] { center, edges });
            Assert(!new CompoundCoverProfile(new[] { center, nominal }).FullyOccludesBody(from, Target, 0),
                "One hidden body sample or a nominal bounds-only wall must not hide the target.");
            Assert(together.Evaluate(from, Target, 0).Kind == CoverKind.None && together.FullyOccludesBody(from, Target, 0)
                && !together.FullyOccludesBody(from, Target, 1), "Exact walls can hide each ray across the segment on their own elevation.");
        });
        check("compound multi-part and multi-source results retain original distinct sorted provenance without stacking", () =>
        {
            int hex = Step(Target, 0), from = Step(Target, 0, 5); var s = Surface(hex, CoverHeight.Tall);
            var box = new CoverVolume(s.Center, s.HalfSize);
            var a = new CompoundCoverSource("a", hex, 0, CoverHeight.Tall, new[] { box, box });
            var z = new CompoundCoverSource("z", hex, 0, CoverHeight.Tall, new[] { box });
            var low = CompoundCoverSource.FromLegacy(Surface(hex, CoverHeight.Low, "low"));
            var result = new CompoundCoverProfile(new[] { z, low, a }).Evaluate(from, Target, 0);
            Assert(result.Kind == CoverKind.Full && result.Sources.SequenceEqual(new[] { "a", "z" }), "Parts stacked or lower rank leaked.");
            var reversed = new CompoundCoverProfile(new[] { a, low, z }).Evaluate(from, Target, 0);
            Assert(reversed.Sources.SequenceEqual(result.Sources), "Order changed provenance.");
        });
        check("compound legacy adapter matches kind and source keys across directions boundaries elevations and behind cases", () =>
        {
            foreach (int target in new[] { 0, 199, 20100, 20101, 39999 })
                for (int direction = 0; direction < 6; direction++)
                {
                    int? hex = FalloutGrid.Neighbor(target, direction); if (hex == null) continue;
                    int? from = hex;
                    for (int i = 0; i < 4 && from != null; i++) from = FalloutGrid.Neighbor(from.Value, direction);
                    if (from == null) continue;
                    foreach (var height in new[] { CoverHeight.Low, CoverHeight.Tall })
                    {
                        var legacy = new CombatCoverProfile(new[] { Surface(hex.Value, height, "z", 2), Surface(hex.Value, height, "a", 2) });
                        var compound = CompoundCoverProfile.FromLegacy(legacy);
                        foreach (var pair in new[] { (from.Value, target), (target, from.Value), (hex.Value, target), (target, target) })
                            foreach (int elevation in new[] { 0, 2 })
                            {
                                var expected = legacy.Evaluate(pair.Item1, pair.Item2, elevation); var actual = compound.Evaluate(pair.Item1, pair.Item2, elevation);
                                Assert(actual.Kind == expected.Kind && actual.Sources.SequenceEqual(expected.Sources), "Legacy compatibility changed.");
                            }
                    }
                }
        });
        check("compound legacy corner adapter preserves side sampling and refuses malformed legacy surfaces", () =>
        {
            for (int direction = 0; direction < 6; direction++)
            {
                int from = Step(Target, direction, 5), hex = Step(Target, direction);
                var a = FalloutGrid.HexCenter(from); var b = FalloutGrid.HexCenter(Target);
                double dx = a.X - b.X, dz = a.Z - b.Z, length = Math.Sqrt(dx * dx + dz * dz);
                var surface = Surface(hex, CoverHeight.Tall) with { Center = new(b.X + .6 * dx / length - .25 * dz / length, 1, b.Z + .6 * dz / length + .25 * dx / length), HalfSize = new(.06, 1, .06) };
                var legacy = new CombatCoverProfile(new[] { surface }); var actual = CompoundCoverProfile.FromLegacy(legacy).Evaluate(from, Target, 0);
                Assert(legacy.Evaluate(from, Target, 0).Kind == CoverKind.Corner && actual.Kind == CoverKind.Corner && actual.Sources.Single() == surface.SourceKey, "Corner adapter changed.");
            }
            Reject(() => CompoundCoverSource.FromLegacy(Surface(Target, CoverHeight.Low) with { HalfSize = new(1, 1, 1) }));
            Reject(() => new CompoundCoverProfile(Array.Empty<CompoundCoverSource>()).Evaluate(-1, Target, 0));
        });
    }
}
