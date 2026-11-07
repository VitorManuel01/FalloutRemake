using FalloutRemake.Import;
using FalloutRemake.Runtime;

internal static class TempleTrapCompatibilityTests
{
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static MapDocument KnownMetadata() => WorldCombatTests.Map() with
    {
        Source = new ResourceIdentity("maps/arcaves.map", "synthetic-metadata-only", 548548,
            "8c2eedf9d72ccfb0909e6de23d18bea8ae9bb0a456a40936ad4272cd64f6b9b5")
    };

    public static void Run(Action<string, Action> check)
    {
        check("unsupported RPU trap recognition rejects foreign map metadata without dependency reads", () =>
        {
            MapDocument known = KnownMetadata();
            var foreign = new[]
            {
                WorldCombatTests.Map(),
                known with { Source = known.Source with { Sha256 = new string('0', 64) } },
                known with { Source = known.Source with { Path = "maps/arvillag.map" } },
                known with { Source = known.Source with { Size = known.Source.Size + 1 } },
                known with { Prefix = known.Prefix with { Header = known.Prefix.Header with { MapIndex = 126 } } }
            };
            foreach (MapDocument map in foreign)
                Assert(!TempleTrapDataCompatibility.IsKnownUnsupportedRpu(map,
                    _ => throw new Exception("A foreign map must not read dependencies.")), "Foreign metadata matched RPU.");
        });
        check("unsupported RPU trap recognition verifies actual map bytes instead of trusting source metadata", () =>
        {
            int reads = 0;
            bool known = TempleTrapDataCompatibility.IsKnownUnsupportedRpu(KnownMetadata(), path =>
            {
                reads++;
                Assert(path == "maps/arcaves.map", "The map must be verified before scripts.");
                return new GameResource(path, "synthetic-tampered", new byte[] { 1, 2, 3 });
            });
            Assert(!known && reads == 1, "Forged metadata or changed map bytes were accepted.");
        });
        check("unsupported RPU trap recognition propagates missing resource failures", () =>
        {
            var failure = new IOException("Synthetic unavailable map data.");
            try { TempleTrapDataCompatibility.IsKnownUnsupportedRpu(KnownMetadata(), _ => throw failure); }
            catch (IOException observed) when (ReferenceEquals(observed, failure)) { return; }
            throw new Exception("A read failure was swallowed as a capability result.");
        });
    }
}
