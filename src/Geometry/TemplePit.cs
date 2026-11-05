using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

/// <summary>
/// The pit on the second Temple elevation: arhole1-4 sceneries stacked on one hex (the anchor), a sealed pocket of free
/// hexes around it, the blocker ring that closes the pocket, and the floor squares cut out under it.
/// </summary>
public sealed record TemplePitPlan(int Anchor, string[] Keys, int[] Pocket, int[] Ring, int[] CutSquares);

/// <summary>
/// Finds the pit by prototype and tile, never by record offset (arhole1 sits at different offsets in Vanilla and RPU).
/// Only the Flat and NoBlock bits are checked: RPU sets an extra lighting bit on some of the four objects.
/// </summary>
public static class TemplePit
{
    public const int FirstPid = 0x020005BD, LastPid = 0x020005C0;
    public const int Flat = 0x8;
    // A sealed pocket is small; a flood that runs past this reached the rest of the map.
    public const int PocketLimit = 600;

    public static TemplePitPlan? Find(IEnumerable<MapObject> roots, int elevation, HexNavigation navigation, IEnumerable<PreviewFloor> floors)
    {
        var holes = roots.Where(o => o.Header.Elevation == elevation && o.Header.Pid is >= FirstPid and <= LastPid
                && (o.Header.Flags & (Flat | HexNavigation.NoBlock)) == (Flat | HexNavigation.NoBlock) && HexNavigation.Valid(o.Header.Tile))
            .GroupBy(o => o.Header.Tile)
            .Where(g => g.Select(o => o.Header.Pid).Distinct().Count() == LastPid - FirstPid + 1)
            .OrderBy(g => g.Key).FirstOrDefault();
        if (holes == null || !navigation.Walkable(holes.Key)) return null;
        int anchor = holes.Key;

        var pocket = new HashSet<int> { anchor };
        var ring = new HashSet<int>();
        var queue = new Queue<int>(pocket);
        while (queue.Count > 0)
        {
            int tile = queue.Dequeue();
            for (int d = 0; d < 6; d++)
            {
                if (FalloutGrid.Neighbor(tile, d) is not int next || pocket.Contains(next)) continue;
                if (!navigation.Walkable(next)) { ring.Add(next); continue; }
                if (pocket.Count >= PocketLimit) return null;
                pocket.Add(next); queue.Enqueue(next);
            }
        }

        // The cut-out is the patch of squares sharing the art of the square under the anchor.
        var art = floors.ToDictionary(f => f.Square, f => f.Raw & 0xFFF);
        var cut = new HashSet<int>();
        if (FalloutGrid.SquareAt(FalloutGrid.HexCenter(anchor)) is int first && art.TryGetValue(first, out uint pitArt))
        {
            cut.Add(first);
            var squares = new Queue<int>(cut);
            while (squares.Count > 0)
            {
                int square = squares.Dequeue();
                foreach (int next in new[] { square % 100 > 0 ? square - 1 : -1, square % 100 < 99 ? square + 1 : -1, square - 100, square + 100 })
                    if (next is >= 0 and < 10000 && !cut.Contains(next) && art.TryGetValue(next, out uint a) && a == pitArt) { cut.Add(next); squares.Enqueue(next); }
            }
        }
        return new TemplePitPlan(anchor, holes.OrderBy(o => o.Header.Pid).Select(o => o.Key).ToArray(),
            pocket.OrderBy(t => t).ToArray(), ring.OrderBy(t => t).ToArray(), cut.OrderBy(s => s).ToArray());
    }
}
