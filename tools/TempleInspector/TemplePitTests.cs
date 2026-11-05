using FalloutRemake.Geometry;
using FalloutRemake.Import;

internal static class TemplePitTests
{
    const int Anchor = 22118, Elevation = 1;

    static MapObject Scenery(string key, int offset, int tile, int pid, int flags) => new(key, offset, 0, 0, 0,
        new ObjectHeader(44, tile, 0, 0, 0, 0, 0, 0, 2 << 24, flags, Elevation, pid, -1, 0, 0, 0, -1, -1),
        0, 0, 0, null, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());

    public static void Run(Action<string, Action> check)
    {
        check("temple pit is found by arhole PIDs and tile, closed by its blocker ring and cut out of the floor by the anchor square's art", () =>
        {
            int flagged = TemplePit.Flat | HexNavigation.NoBlock;
            // Record offsets differ between Vanilla and RPU; RPU adds a lighting bit to some of the four.
            var holes = Enumerable.Range(0, 4).Select(i => Scenery($"hole{i}", 365808 + i * 88, Anchor, TemplePit.FirstPid + i, i == 2 ? flagged : flagged | 0x20)).ToArray();
            int[] ring = Enumerable.Range(0, 40000).Where(t => FalloutGrid.Distance(Anchor, t) == 2).ToArray();
            var blockers = ring.Select(t => Scenery($"block{t}", 0, t, 0x02000158, 0)).ToArray();
            int s0 = FalloutGrid.SquareAt(FalloutGrid.HexCenter(Anchor))!.Value;
            PreviewFloor Floor(int square, uint art) => new(square, art, FalloutGrid.SquareCenter(square));
            var floors = new[] { Floor(s0, 43), Floor(s0 - 1, 43), Floor(s0 + 100, 43), Floor(s0 + 1, 7), Floor(s0 - 100, 7), Floor(s0 + 200, 7), Floor(s0 + 300, 43) };
            MapObject[] roots = holes.Concat(blockers).ToArray();
            TemplePitPlan pit = TemplePit.Find(roots, Elevation, new HexNavigation(roots, Elevation), floors) ?? throw new Exception("Pit not found.");
            if (pit.Anchor != Anchor || !pit.Keys.SequenceEqual(holes.Select(h => h.Key))) throw new Exception("Pit anchor or objects mismatch.");
            if (pit.Pocket.Length != 7 || pit.Pocket.Any(t => FalloutGrid.Distance(Anchor, t) > 1)) throw new Exception("Pocket mismatch.");
            if (!pit.Ring.SequenceEqual(ring.OrderBy(t => t))) throw new Exception("Blocker ring mismatch.");
            if (!pit.CutSquares.SequenceEqual(new[] { s0 - 1, s0, s0 + 100 })) throw new Exception("Floor cut-out mismatch.");

            // A gap in the ring, a missing arhole, a solid one or another elevation: no pit.
            MapObject[] leaking = holes.Concat(blockers.Skip(1)).ToArray();
            if (TemplePit.Find(leaking, Elevation, new HexNavigation(leaking, Elevation), floors) != null) throw new Exception("Open pocket accepted.");
            MapObject[] partial = holes.Skip(1).Concat(blockers).ToArray();
            if (TemplePit.Find(partial, Elevation, new HexNavigation(partial, Elevation), floors) != null) throw new Exception("Three arholes accepted.");
            MapObject[] solid = holes.Select((h, i) => i == 0 ? h with { Header = h.Header with { Flags = HexNavigation.NoBlock } } : h).Concat(blockers).ToArray();
            if (TemplePit.Find(solid, Elevation, new HexNavigation(solid, Elevation), floors) != null) throw new Exception("Non-flat arhole accepted.");
            if (TemplePit.Find(roots, 0, new HexNavigation(roots, 0), floors) != null) throw new Exception("Pit found on another elevation.");
        });
    }
}
