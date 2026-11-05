using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Geometry;

public enum WallAxis { X, Z }
public enum ArchitectureModule
{
    Wall1, Wall2, Wall4, Pillar, DoorArch, PassageArch, TorchWall, PipeWall, PipePairWall,
    // Joints centered on the crossing of the center lines, arms 1 m or 2 m long; End pieces finish a free line end.
    Corner1, Corner2, Tee1, Tee2, Cross1, Cross2, End1, End2
}
/// <summary>What a wall sprite is, read from its art: a plain wall, a pilaster or column, or half of an iron arch along X or Z.</summary>
public enum WallArtShape { Line, Pillar, ArchHalfX, ArchHalfZ }
public enum WallMountKind { Torch, Pipe }

/// <summary>One source wall object with the ground footprint of its sprite (empty when the sprite draws nothing).</summary>
public sealed record WallSource(int Tile, WallArtShape Shape, WallSegment[] Segments);
/// <summary>Something the original hangs on a wall (torch, pipe outlet): At is on the wall, Toward on the side it faces.</summary>
public sealed record WallMount(int Tile, WallMountKind Kind, GroundPoint At, GroundPoint Toward);

/// <summary>Kit wall line: Start/End are its ends along the axis, on the wall's center line (origin-relative).</summary>
public sealed record WallRun(WallAxis Axis, GroundPoint Start, GroundPoint End, int[] Tiles)
{
    public double Length => Axis == WallAxis.X ? End.X - Start.X : End.Z - Start.Z;
}

/// <summary>
/// One kit module. Walls, arches and mounted walls start at Origin and extend Length along Direction, their front
/// (pilaster, pipe outlet) on the left normal (-Direction.Z, Direction.X); an End piece's finished face is at Origin.
/// Pillars are centered on Origin. Joints sit on the crossing at Origin with arms of Length: a corner along Direction
/// and its right normal (Direction.Z, -Direction.X), a T along both ways of Direction and the right normal, a cross
/// all four ways (the kit's L, T and Cruz with their +X and +Y arms).
/// Tiles are the source hexes the module stands for, so presentation can follow their filters and cutaway.
/// </summary>
public sealed record ArchitecturePiece(ArchitectureModule Module, GroundPoint Origin, GroundPoint Direction,
    double Length, double ThicknessScale, bool Vines, int[] Tiles)
{
    public GroundPoint Front => new(-Direction.Z, Direction.X);
    public bool Joint => Module is ArchitectureModule.Corner1 or ArchitectureModule.Corner2 or ArchitectureModule.Tee1
        or ArchitectureModule.Tee2 or ArchitectureModule.Cross1 or ArchitectureModule.Cross2;
    /// <summary>Arm directions of a joint.</summary>
    public GroundPoint[] Arms
    {
        get
        {
            GroundPoint d = Direction, r = new(Direction.Z, -Direction.X), back = new(-d.X, -d.Z), left = new(-r.X, -r.Z);
            return Module switch
            {
                ArchitectureModule.Corner1 or ArchitectureModule.Corner2 => new[] { d, r },
                ArchitectureModule.Tee1 or ArchitectureModule.Tee2 => new[] { d, back, r },
                ArchitectureModule.Cross1 or ArchitectureModule.Cross2 => new[] { d, back, r, left },
                _ => Array.Empty<GroundPoint>()
            };
        }
    }
    public GroundPoint At(double along) => new(Origin.X + Direction.X * along, Origin.Z + Direction.Z * along);

    public bool Contains(GroundPoint point, double margin)
    {
        double dx = point.X - Origin.X, dz = point.Z - Origin.Z;
        if (Module == ArchitectureModule.Pillar)
            return Math.Abs(dx) <= TempleArchitecture.PillarHalfSize + margin && Math.Abs(dz) <= TempleArchitecture.PillarHalfSize + margin;
        if (Joint)
            return Arms.Any(a => (dx * a.X + dz * a.Z) is var on && on >= -TempleArchitecture.WallHalfThickness - margin && on <= Length + margin
                && Math.Abs(-dx * a.Z + dz * a.X) <= TempleArchitecture.WallHalfThickness + margin);
        double along = dx * Direction.X + dz * Direction.Z, across = -dx * Direction.Z + dz * Direction.X;
        if (Math.Abs(across) > TempleArchitecture.WallHalfThickness * ThicknessScale + margin || along < -margin || along > Length + margin) return false;
        if (Module is not (ArchitectureModule.DoorArch or ArchitectureModule.PassageArch)) return true;
        // An archway opening stays clear down to the floor: only the jambs (scaled with the arch) stand on it.
        double jamb = TempleArchitecture.ArchJamb * Length / TempleArchitecture.ArchLength;
        return along <= jamb + margin || along >= Length - jamb - margin;
    }
}

/// <summary>Unplaced: source walls whose sprite has no footprint (nothing drawn), so no module stands for them.</summary>
public sealed record WallPlan(WallRun[] Runs, ArchitecturePiece[] Pieces, int[] Unplaced)
{
    public bool Covers(int tile) => Pieces.Any(p => p.Tiles.Contains(tile));
    public bool Draws(GroundPoint point, double margin = 0) => Pieces.Any(p => p.Contains(point, margin));
}

/// <summary>
/// Lays the Temple kit (metres) where the original wall sprites stand, independent of Godot. Each sprite's base
/// (<see cref="WallFootprint"/>) is a short line along world X or Z; touching collinear lines chain into one thin wall
/// whose front face is the sprite base, as the original draws it. Invisible blockers (block.frm) are never stone:
/// they only extend a sprite's footprint into its hexes. The source hexes keep deciding traversal.
/// </summary>
public static class TempleArchitecture
{
    // Kit metres per hex unit: the 2.99 m kit wall stands 2.2 units, twice the provisional 1.1-unit actor,
    // close to the original wall/critter sprite ratio. Stone proportions are kept by scaling uniformly.
    public const double KitScale = .75;
    // Cega inca kit: 0.45 m walls, 1 m pillars.
    public const double WallHalfThickness = .45 * KitScale / 2;
    public const double PillarHalfSize = 1.0 * KitScale / 2;
    public const double WallHeight = 2.99 * KitScale;
    // Arco_Vao_4m / Arco_Completo_4m: 4 m archways (3.2 m opening); only their jambs reach the floor.
    public const double ArchLength = 4 * KitScale;
    public const double ArchJamb = .4 * KitScale;
    // Pilar_Tocha and the pipe walls are 2 m modules.
    public const double MountLength = 2 * KitScale;
    // Sprite bases of one wall line agree within this across the line, and leave at most this gap along it.
    public const double LineTolerance = .15, JoinGap = .35;
    // Widest opening between the two halves of an iron arch (outer ends), and between two pipes made one double outlet.
    public const double ArchMaxSpan = 6, PipePairSpan = 2.1;
    // Stone keeps this clear of walkable hex centers; a walkable hex this close to a line's end trims the end.
    public const double ClearMargin = .12, EndReach = .3;
    // Half the opening a line leaves around a walkable hex standing on it (a hex is one unit across).
    public const double OpeningHalf = .5;
    // Collinear lines this close across share one axis; ends this close along close up; a line ending this close to a
    // line of the other axis meets it at its far face. A doorway (one walkable hex) is wider, and stays open.
    public const double AlignTolerance = .2, GapClose = .8, CornerReach = 1;

    /// <summary>
    /// Art table from the Temple walls (walls.lst): temple26-32 and temple90-98 are pilasters and columns,
    /// temple33-36 the two halves of the iron arch along X (33, 34) and Z (35, 36); the acavedr4 door frames are such arches.
    /// </summary>
    public static WallArtShape ArtShape(string art)
    {
        string name = art.ToLowerInvariant();
        if (!name.StartsWith("temple", StringComparison.Ordinal) || !int.TryParse(name.AsSpan(6, Math.Max(0, name.IndexOf('.') - 6)), out int number)) return WallArtShape.Line;
        return number switch { 33 or 34 => WallArtShape.ArchHalfX, 35 or 36 => WallArtShape.ArchHalfZ, >= 26 and <= 32 or >= 90 and <= 98 => WallArtShape.Pillar, _ => WallArtShape.Line };
    }

    sealed class Chain
    {
        public WallAxis Axis; public double Perp, From, To, Weight;
        public readonly List<(int Tile, double Along)> Items = new();
        public double Center => Perp - WallHalfThickness;
        public void Add(int tile, WallSegment s)
        {
            double length = Math.Max(s.To - s.From, 1e-3);
            Perp = (Perp * Weight + s.Perp * length) / (Weight + length); Weight += length;
            From = Math.Min(From, s.From); To = Math.Max(To, s.To);
            Items.Add((tile, (s.From + s.To) / 2));
        }
    }

    /// <param name="keepClear">Centers of the hexes the source leaves walkable (origin-relative): no stone reaches them.</param>
    public static WallPlan PlanWalls(IEnumerable<WallSource> walls, GroundPoint origin, IEnumerable<int>? doorways = null, IEnumerable<WallMount>? mounts = null,
        IEnumerable<GroundPoint>? keepClear = null)
    {
        WallSource[] sources = walls.Where(w => HexNavigation.Valid(w.Tile)).OrderBy(w => w.Tile).ToArray();
        var pieces = new List<ArchitecturePiece>();

        // Iron arches: two facing halves on one line, read along the arch's own axis (the jamb bases also show the other
        // face). Around a door the pair is its frame: plain wall from end to end, cut by the door archway below; a half
        // without a partner is plain wall too.
        static bool Half(WallSource s) => s.Shape is WallArtShape.ArchHalfX or WallArtShape.ArchHalfZ;
        var halves = sources.Where(s => Half(s) && s.Segments.Length > 0).Select(s =>
        {
            WallAxis axis = s.Shape == WallArtShape.ArchHalfX ? WallAxis.X : WallAxis.Z;
            WallSegment[] own = s.Segments.Where(g => g.Axis == axis).ToArray();
            if (own.Length == 0) own = s.Segments;
            return (Source: s, Axis: axis, Perp: own.Average(g => g.Perp), From: own.Min(g => g.From), To: own.Max(g => g.To));
        }).ToList();
        int[] doorTiles = (doorways ?? Array.Empty<int>()).Where(HexNavigation.Valid).Distinct().OrderBy(t => t).ToArray();
        var arches = new List<(WallAxis Axis, double Perp, double From, double To, int[] Tiles)>();
        var frames = new List<(int Tile, WallSegment Segment)>();
        var paired = new HashSet<int>();
        foreach (var half in halves.OrderBy(h => h.Axis).ThenBy(h => h.From).ThenBy(h => h.Source.Tile))
        {
            if (paired.Contains(half.Source.Tile)) continue;
            var other = halves.Where(h => !paired.Contains(h.Source.Tile) && h.Source != half.Source && h.Axis == half.Axis
                    && Math.Abs(h.Perp - half.Perp) <= .5 && h.From > half.From && h.To - half.From <= ArchMaxSpan)
                .OrderBy(h => h.From).FirstOrDefault();
            if (other.Source == null) continue;
            paired.Add(half.Source.Tile); paired.Add(other.Source.Tile);
            double perp = (half.Perp + other.Perp) / 2;
            bool door = doorTiles.Any(d => FalloutGrid.HexCenter(d) - origin is var hex
                && (half.Axis == WallAxis.X ? hex.X : hex.Z) is var along && along > half.From && along < other.To
                && Math.Abs((half.Axis == WallAxis.X ? hex.Z : hex.X) - perp) <= 1.2);
            if (!door) { arches.Add((half.Axis, perp, half.From, other.To, new[] { half.Source.Tile, other.Source.Tile })); continue; }
            // The jamb plinths stand in front of the wall: the frame takes the base line of the walls beside it.
            double[] beside = sources.Where(w => w.Shape == WallArtShape.Line).SelectMany(w => w.Segments)
                .Where(g => g.Axis == half.Axis && Math.Abs(g.Perp - perp) <= .5 && g.To >= half.From - 2 && g.From <= other.To + 2).Select(g => g.Perp).OrderBy(v => v).ToArray();
            if (beside.Length > 0) perp = beside[beside.Length / 2];
            WallSegment frame = half.Axis == WallAxis.X ? new(WallAxis.X, new(half.From, perp), new(other.To, perp)) : new(WallAxis.Z, new(perp, half.From), new(perp, other.To));
            frames.Add((half.Source.Tile, frame)); frames.Add((other.Source.Tile, frame));
        }

        // Walls: every segment of plain walls (and unpaired arch halves), chained along each line.
        var segments = sources.Where(s => s.Shape == WallArtShape.Line || Half(s) && !paired.Contains(s.Tile))
            .SelectMany(s => s.Segments.Select(g => (s.Tile, Segment: g))).Concat(frames)
            .OrderBy(x => x.Segment.Axis).ThenBy(x => x.Segment.From).ThenBy(x => x.Segment.Perp).ThenBy(x => x.Tile).ToArray();
        var chains = new List<Chain>();
        foreach (var (tile, segment) in segments)
        {
            Chain? chain = chains.Where(c => c.Axis == segment.Axis && Math.Abs(c.Perp - segment.Perp) <= LineTolerance
                    && segment.From <= c.To + JoinGap && segment.To >= c.From - JoinGap)
                .MinBy(c => Math.Abs(c.Perp - segment.Perp));
            if (chain == null) { chain = new Chain { Axis = segment.Axis, Perp = segment.Perp, From = segment.From, To = segment.To }; chains.Add(chain); }
            chain.Add(tile, segment);
        }
        var runs = chains.Select(c => (c.Axis, c.Center, c.From, c.To, Items: c.Items.ToList())).ToList();

        // One wall, one axis: collinear lines that continue each other (sprite bases differ by a few centimetres
        // from art to art) take their length-weighted mean line.
        var group = Enumerable.Range(0, runs.Count).ToArray();
        int Root(int i) => group[i] == i ? i : group[i] = Root(group[i]);
        for (int i = 0; i < runs.Count; i++)
            for (int j = i + 1; j < runs.Count; j++)
                if (runs[i].Axis == runs[j].Axis && Math.Abs(runs[i].Center - runs[j].Center) <= AlignTolerance
                    && runs[j].From <= runs[i].To + GapClose && runs[i].From <= runs[j].To + GapClose) group[Root(i)] = Root(j);
        foreach (var members in Enumerable.Range(0, runs.Count).GroupBy(Root).Where(g => g.Count() > 1))
        {
            double weight = members.Sum(i => runs[i].To - runs[i].From), center = members.Sum(i => runs[i].Center * (runs[i].To - runs[i].From)) / weight;
            foreach (int i in members) runs[i] = runs[i] with { Center = center };
        }
        // Corners: a line ending at a line of the other axis ends exactly on that line's far face, so the corner closes
        // instead of notching, and a corner sprite whose base runs past the other wall leaves no stub outside it. A free
        // end stops at its last sprite.
        var lines = runs.ToArray();
        for (int i = 0; i < runs.Count; i++)
        {
            var r = runs[i];
            double Join(double end, double other, int outward)
            {
                var corner = lines.Where(o => o.Axis != r.Axis && Math.Abs(o.Center - end) <= CornerReach && Math.Abs(o.Center - end) < Math.Abs(o.Center - other)
                        && r.Center >= o.From - CornerReach && r.Center <= o.To + CornerReach)
                    .OrderBy(o => Math.Abs(o.Center - end)).Select(o => (double?)o.Center).FirstOrDefault();
                return corner is double c ? c + outward * WallHalfThickness : end;
            }
            runs[i] = r with { From = Join(r.From, r.To, -1), To = Join(r.To, r.From, 1) };
        }

        // Walkable hexes stay clear (irregular cave-rock bases can reach them): an end that reaches one stops short of
        // it, and a line whose stone reaches one on a single side moves off it.
        GroundPoint[] clear = (keepClear ?? Array.Empty<GroundPoint>()).ToArray();
        double reach = WallHalfThickness + ClearMargin;
        for (int i = 0; i < runs.Count; i++)
        {
            var r = runs[i];
            var hits = clear.Select(p => (Along: r.Axis == WallAxis.X ? p.X : p.Z, Across: (r.Axis == WallAxis.X ? p.Z : p.X) - r.Center))
                .Where(h => Math.Abs(h.Across) < reach && h.Along > r.From - ClearMargin && h.Along < r.To + ClearMargin).ToList();
            if (hits.Count == 0) continue;
            double from = r.From, to = r.To, center = r.Center;
            foreach (var h in hits.OrderBy(h => h.Along))
                if (h.Along - r.From < EndReach) from = Math.Max(from, h.Along + ClearMargin);
                else if (r.To - h.Along < EndReach) to = Math.Min(to, h.Along - ClearMargin);
            var inner = hits.Where(h => h.Along > from - ClearMargin && h.Along < to + ClearMargin).ToList();
            if (inner.Count > 0 && inner.All(h => h.Across > 0)) center = r.Center + inner.Min(h => h.Across) - reach;
            else if (inner.Count > 0 && inner.All(h => h.Across < 0)) center = r.Center + inner.Max(h => h.Across) + reach;
            // Moving off one walkable hex must not land on another: then the line opens around the hexes it stands on.
            bool Blocked(double c) => clear.Any(p => Math.Abs((r.Axis == WallAxis.X ? p.Z : p.X) - c) < reach
                && (r.Axis == WallAxis.X ? p.X : p.Z) is var a && a > from - ClearMargin && a < to + ClearMargin);
            if (inner.Count > 0 && Blocked(center))
            {
                runs.RemoveAt(i);
                double at = from;
                foreach (var h in inner.OrderBy(h => h.Along))
                {
                    double stop = h.Along - OpeningHalf;
                    if (stop - at > .05) runs.Insert(i++, (r.Axis, r.Center, at, stop, r.Items));
                    at = Math.Max(at, h.Along + OpeningHalf);
                }
                if (to - at > .05) runs.Insert(i++, (r.Axis, r.Center, at, to, r.Items));
                i--;
                continue;
            }
            runs[i] = (r.Axis, center, from, to, r.Items);
        }

        // Openings cut out of the lines: archways (door, passage) and mounted 2 m walls (torch, pipes).
        List<(int Tile, double Along)> Cut(WallAxis axis, double center, double from, double to)
        {
            var inside = new List<(int, double)>();
            for (int i = 0; i < runs.Count; i++)
            {
                var r = runs[i];
                if (r.Axis != axis || Math.Abs(r.Center - center) > .5 || r.To <= from || r.From >= to) continue;
                inside.AddRange(r.Items.Where(x => x.Along >= from && x.Along <= to));
                // What is left on each side stays wall; with no source of its own it stands for the nearest one.
                List<(int Tile, double Along)> Side(Func<double, bool> on, double at)
                {
                    var side = r.Items.Where(x => on(x.Along)).ToList();
                    if (side.Count == 0) side.Add(r.Items.MinBy(x => Math.Abs(x.Along - at)));
                    return side;
                }
                runs.RemoveAt(i--);
                if (from - r.From > .05) runs.Insert(++i, (r.Axis, r.Center, r.From, from, Side(a => a < from, from)));
                if (r.To - to > .05) runs.Insert(++i, (r.Axis, r.Center, to, r.To, Side(a => a > to, to)));
            }
            return inside;
        }
        GroundPoint Point(WallAxis axis, double center, double along) => axis == WallAxis.X ? new(along, center) : new(center, along);
        GroundPoint Direction(WallAxis axis) => axis == WallAxis.X ? new(1, 0) : new(0, 1);

        foreach (var found in arches)
        {
            // An arch end that stops short of a wall of the other axis spans on to that wall's near face.
            var arch = found;
            double Reach(double end, int outward) => lines.Where(o => o.Axis != arch.Axis && (o.Center - end) * outward > 0 && Math.Abs(o.Center - end) <= CornerReach
                    && arch.Perp >= o.From - .5 && arch.Perp <= o.To + .5)
                .Select(o => (double?)(o.Center - outward * WallHalfThickness)).OrderBy(c => Math.Abs(c!.Value - end)).FirstOrDefault() is double c && (c - end) * outward > 0 ? c : end;
            arch = arch with { From = Reach(arch.From, -1), To = Reach(arch.To, 1) };
            // The arch stands in the wall line it interrupts (its jamb plinths stick out in front of that line).
            double center = runs.Where(r => r.Axis == arch.Axis && Math.Abs(r.Center - (arch.Perp - WallHalfThickness)) <= .5
                    && r.From <= arch.To + 1 && r.To >= arch.From - 1)
                .Select(r => (double?)r.Center).OrderBy(c => Math.Abs(c!.Value - (arch.Perp - WallHalfThickness))).FirstOrDefault() ?? arch.Perp - WallHalfThickness;
            var inside = Cut(arch.Axis, center, arch.From, arch.To);
            pieces.Add(new ArchitecturePiece(ArchitectureModule.PassageArch, Point(arch.Axis, center, arch.From), Direction(arch.Axis), arch.To - arch.From, 1, false,
                arch.Tiles.Concat(inside.Select(x => x.Tile)).Distinct().ToArray()));
        }
        // Door archways (acavedr4): centered on the door hex, on the wall line beside it.
        foreach (int door in doorTiles)
        {
            GroundPoint hex = FalloutGrid.HexCenter(door) - origin;
            var line = runs.Select(r => (r.Axis, r.Center, Along: r.Axis == WallAxis.X ? hex.X : hex.Z, Across: Math.Abs((r.Axis == WallAxis.X ? hex.Z : hex.X) - r.Center), r.From, r.To))
                .Where(r => r.Across <= 1 && r.Along >= r.From - ArchLength && r.Along <= r.To + ArchLength)
                .OrderBy(r => r.Across).Cast<(WallAxis Axis, double Center, double Along, double Across, double From, double To)?>().FirstOrDefault();
            WallAxis axis = line?.Axis ?? WallAxis.X;
            double c = line?.Center ?? (axis == WallAxis.X ? hex.Z : hex.X), a = axis == WallAxis.X ? hex.X : hex.Z;
            var inside = Cut(axis, c, a - ArchLength / 2, a + ArchLength / 2);
            pieces.Add(new ArchitecturePiece(ArchitectureModule.DoorArch, Point(axis, c, a - ArchLength / 2), Direction(axis), ArchLength, 1, false,
                inside.Select(x => x.Tile).Prepend(door).Distinct().ToArray()));
        }
        // Mounted walls: the 2 m Pilar_Tocha / pipe module replaces the stretch of line under the torch or outlet,
        // turned so its pilaster or outlet faces the mount's side; two outlets close together are one double module.
        var placed = new List<(WallMountKind Kind, int[] Tiles, GroundPoint At, GroundPoint Toward, bool Pair)>();
        WallMount[] all = (mounts ?? Array.Empty<WallMount>()).OrderBy(m => m.Kind).ThenBy(m => m.Tile).ToArray();
        foreach (WallMount m in all)
        {
            if (placed.Any(p => p.Tiles.Contains(m.Tile))) continue;
            WallMount? mate = m.Kind == WallMountKind.Pipe ? all.FirstOrDefault(p => p != m && p.Kind == WallMountKind.Pipe && !placed.Any(x => x.Tiles.Contains(p.Tile))
                && Math.Sqrt(Math.Pow(p.At.X - m.At.X, 2) + Math.Pow(p.At.Z - m.At.Z, 2)) <= PipePairSpan) : null;
            GroundPoint at = mate == null ? m.At : new((m.At.X + mate.At.X) / 2, (m.At.Z + mate.At.Z) / 2);
            placed.Add((m.Kind, mate == null ? new[] { m.Tile } : new[] { m.Tile, mate.Tile }, at, m.Toward, mate != null));
        }
        foreach (var mount in placed)
        {
            var line = runs.Select(r => (r.Axis, r.Center, r.From, r.To, Along: r.Axis == WallAxis.X ? mount.At.X : mount.At.Z,
                    Across: Math.Abs((r.Axis == WallAxis.X ? mount.At.Z : mount.At.X) - r.Center)))
                .Where(r => r.Across <= 1.2 && r.Along >= r.From - .2 && r.Along <= r.To + .2).OrderBy(r => r.Across)
                .Cast<(WallAxis Axis, double Center, double From, double To, double Along, double Across)?>().FirstOrDefault();
            if (line is not { } l) continue;
            double length = Math.Min(MountLength, l.To - l.From), from = Math.Clamp(l.Along - length / 2, l.From, l.To - length);
            var inside = Cut(l.Axis, l.Center, from, from + length);
            // Front = left normal of the direction: point it at the mount's side of the line.
            double side = (l.Axis == WallAxis.X ? mount.Toward.Z : mount.Toward.X) - l.Center;
            GroundPoint direction = l.Axis == WallAxis.X ? new(side >= 0 ? 1 : -1, 0) : new(0, side >= 0 ? -1 : 1);
            bool forward = direction.X + direction.Z > 0;
            ArchitectureModule module = mount.Kind == WallMountKind.Torch ? ArchitectureModule.TorchWall : mount.Pair ? ArchitectureModule.PipePairWall : ArchitectureModule.PipeWall;
            pieces.Add(new ArchitecturePiece(module, Point(l.Axis, l.Center, forward ? from : from + length), direction, length, 1, false,
                mount.Tiles.Concat(inside.Select(x => x.Tile)).Distinct().ToArray()));
        }

        // Short collinear gaps close: a line end stops short of the next line, arch or mounted wall on its axis; the
        // closing stretch never reaches a walkable hex (a doorway stays open).
        bool Free(WallAxis axis, double center, double from, double to) => !clear.Any(p => Math.Abs((axis == WallAxis.X ? p.Z : p.X) - center) < reach
            && (axis == WallAxis.X ? p.X : p.Z) is var a && a > from - ClearMargin && a < to + ClearMargin);
        var stops = runs.Select(r => (r.Axis, r.Center, r.From, r.To))
            .Concat(pieces.Where(p => p.Module != ArchitectureModule.Pillar).Select(p =>
            {
                WallAxis axis = Math.Abs(p.Direction.X) > .5 ? WallAxis.X : WallAxis.Z;
                double a = axis == WallAxis.X ? p.Origin.X : p.Origin.Z, b = axis == WallAxis.X ? p.At(p.Length).X : p.At(p.Length).Z;
                return (Axis: axis, Center: axis == WallAxis.X ? p.Origin.Z : p.Origin.X, From: Math.Min(a, b), To: Math.Max(a, b));
            })).ToArray();
        for (int i = 0; i < runs.Count; i++)
        {
            var r = runs[i];
            var aligned = stops.Where(o => o.Axis == r.Axis && Math.Abs(o.Center - r.Center) <= AlignTolerance && !(o.From == r.From && o.To == r.To)).ToArray();
            double? next = aligned.Where(o => o.From >= r.To && o.From - r.To <= GapClose).Select(o => (double?)o.From).Min();
            double? previous = aligned.Where(o => o.To <= r.From && r.From - o.To <= GapClose).Select(o => (double?)o.To).Max();
            double from = previous is double pv && Free(r.Axis, r.Center, pv, r.From) ? pv : r.From;
            double to = next is double nx && Free(r.Axis, r.Center, r.To, nx) ? nx : r.To;
            runs[i] = r with { From = from, To = to };
        }

        // One line per wall: collinear lines that now touch or overlap (a spine broken by the cross sprite of each
        // partition, both halves run to the partition's far face) merge before their joints are read.
        for (bool merged = true; merged;)
        {
            merged = false;
            for (int i = 0; i < runs.Count && !merged; i++)
                for (int j = i + 1; j < runs.Count && !merged; j++)
                {
                    var (a, b) = (runs[i], runs[j]);
                    if (a.Axis != b.Axis || Math.Abs(a.Center - b.Center) > .01 || b.From > a.To + .02 || a.From > b.To + .02) continue;
                    runs[i] = a with { From = Math.Min(a.From, b.From), To = Math.Max(a.To, b.To), Items = a.Items.Concat(b.Items).ToList() };
                    runs.RemoveAt(j);
                    merged = true;
                }
        }
        // Joints: where lines of both axes meet, the kit's L (both end there), T (one ends on the other) or cross (both
        // pass) takes the crossing, its arms cut out of the lines; 2 m arms where every arm has room, else 1 m.
        double near = WallHalfThickness + .05;
        var nodes = new List<(GroundPoint At, List<GroundPoint> Arms)>();
        // A line's part in a crossing at `at` along it: passing through, or ending there (on the other line's far face).
        (bool Through, int Out)? Role(double from, double to, double at)
        {
            if (at > from + near && at < to - near) return (true, 0);
            if (Math.Abs(to - WallHalfThickness - at) <= near) return (false, -1);
            if (Math.Abs(from + WallHalfThickness - at) <= near) return (false, 1);
            return null;
        }
        foreach (var x in runs.Where(r => r.Axis == WallAxis.X).ToArray())
            foreach (var z in runs.Where(r => r.Axis == WallAxis.Z).ToArray())
            {
                if (Role(x.From, x.To, z.Center) is not { } rx || Role(z.From, z.To, x.Center) is not { } rz) continue;
                var arms = new List<GroundPoint>();
                if (rx.Through) { arms.Add(new(1, 0)); arms.Add(new(-1, 0)); } else arms.Add(new(rx.Out, 0));
                if (rz.Through) { arms.Add(new(0, 1)); arms.Add(new(0, -1)); } else arms.Add(new(0, rz.Out));
                GroundPoint at = new(z.Center, x.Center);
                if (!nodes.Any(n => Math.Abs(n.At.X - at.X) < .05 && Math.Abs(n.At.Z - at.Z) < .05)) nodes.Add((at, arms));
            }
        GroundPoint[] axes = { new(1, 0), new(0, 1), new(-1, 0), new(0, -1) };
        foreach (var (at, arms) in nodes.OrderBy(n => n.At.Z).ThenBy(n => n.At.X))
        {
            // Room along each arm: the line carrying it must still run that far from the crossing.
            double Room(GroundPoint arm)
            {
                WallAxis axis = arm.X != 0 ? WallAxis.X : WallAxis.Z;
                double center = axis == WallAxis.X ? at.Z : at.X, c = axis == WallAxis.X ? at.X : at.Z, sign = arm.X + arm.Z;
                return runs.Where(r => r.Axis == axis && Math.Abs(r.Center - center) < .01 && r.From <= c + near && r.To >= c - near)
                    .Select(r => sign > 0 ? r.To - c : c - r.From).DefaultIfEmpty(0).Max();
            }
            double room = arms.Min(Room);
            double armLength = room >= 2 * KitScale - .02 ? 2 * KitScale : room >= KitScale - .02 ? KitScale : 0;
            if (armLength == 0) continue;
            bool big = armLength > KitScale + .01;
            ArchitectureModule module = arms.Count switch
            {
                2 => big ? ArchitectureModule.Corner2 : ArchitectureModule.Corner1,
                3 => big ? ArchitectureModule.Tee2 : ArchitectureModule.Tee1,
                _ => big ? ArchitectureModule.Cross2 : ArchitectureModule.Cross1
            };
            // The direction whose arm set (ArchitecturePiece.Arms) is the crossing's.
            GroundPoint direction = axes.First(d => new ArchitecturePiece(module, at, d, armLength, 1, false, Array.Empty<int>()).Arms
                .All(a => arms.Any(b => Math.Abs(a.X - b.X) < 1e-9 && Math.Abs(a.Z - b.Z) < 1e-9)));
            var tiles = new List<int>();
            foreach (WallAxis axis in new[] { WallAxis.X, WallAxis.Z })
            {
                double center = axis == WallAxis.X ? at.Z : at.X, c = axis == WallAxis.X ? at.X : at.Z;
                bool plus = arms.Any(a => (axis == WallAxis.X ? a.X : a.Z) > 0), minus = arms.Any(a => (axis == WallAxis.X ? a.X : a.Z) < 0);
                tiles.AddRange(Cut(axis, center, c - (minus ? armLength : WallHalfThickness), c + (plus ? armLength : WallHalfThickness)).Select(t => t.Tile));
            }
            pieces.Add(new ArchitecturePiece(module, at, direction, armLength, 1, false, tiles.Distinct().ToArray()));
        }

        var kept = runs.Where(r => r.To - r.From > 1e-6 && r.Items.Count > 0).ToArray();
        var wallRuns = kept.Select(r => new WallRun(r.Axis, Point(r.Axis, r.Center, r.From), Point(r.Axis, r.Center, r.To),
            r.Items.Select(x => x.Tile).Distinct().ToArray())).ToArray();
        // A line end that touches no other stone is free: the kit's end piece finishes it.
        var fixedPieces = pieces.ToArray();
        bool Touches(WallAxis axis, double center, double end, int outward)
        {
            GroundPoint beyond = Point(axis, center, end + outward * .05);
            return fixedPieces.Any(p => p.Contains(beyond, .02)) || kept.Any(o => !(o.Axis == axis && o.Center == center && (o.From == end || o.To == end))
                && (o.Axis == WallAxis.X ? beyond.X : beyond.Z) is var a && a >= o.From - .02 && a <= o.To + .02
                && Math.Abs((o.Axis == WallAxis.X ? beyond.Z : beyond.X) - o.Center) <= WallHalfThickness + .02);
        }
        foreach (var r in kept)
            pieces.AddRange(Modules(r.Axis, r.Center, r.From, r.To, r.Items, !Touches(r.Axis, r.Center, r.From, -1), !Touches(r.Axis, r.Center, r.To, 1)));


        // Pilasters and columns: a kit pillar on the sprite's footprint (behind its front corner).
        foreach (WallSource pillar in sources.Where(s => s.Shape == WallArtShape.Pillar))
            pieces.Add(new ArchitecturePiece(ArchitectureModule.Pillar, PillarCenter(pillar, origin), new(1, 0), 0, 1, false, new[] { pillar.Tile }));

        var placedTiles = pieces.SelectMany(p => p.Tiles).ToHashSet();
        int[] unplaced = sources.Where(s => !placedTiles.Contains(s.Tile)).Select(s => s.Tile).ToArray();
        return new WallPlan(wallRuns, pieces.ToArray(), unplaced);
    }

    static GroundPoint PillarCenter(WallSource pillar, GroundPoint origin)
    {
        WallSegment[] s = pillar.Segments;
        if (s.Length == 2 && s[0].Axis != s[1].Axis)
        {
            // Two faces from the front corner: the box's center is midway between their far ends.
            GroundPoint[] a = { s[0].A, s[0].B }, b = { s[1].A, s[1].B };
            var corner = a.SelectMany(p => b.Select(q => (P: p, Q: q, D: Math.Pow(p.X - q.X, 2) + Math.Pow(p.Z - q.Z, 2)))).MinBy(x => x.D);
            GroundPoint farA = a.First(p => p != corner.P), farB = b.First(q => q != corner.Q);
            return new((farA.X + farB.X) / 2, (farA.Z + farB.Z) / 2);
        }
        if (s.Length > 0)
        {
            WallSegment face = s.MaxBy(g => g.To - g.From);
            double mid = (face.From + face.To) / 2, back = face.Perp - PillarHalfSize;
            return face.Axis == WallAxis.X ? new(mid, back) : new(back, mid);
        }
        return FalloutGrid.HexCenter(pillar.Tile) - origin;
    }

    static IEnumerable<ArchitecturePiece> Modules(WallAxis axis, double center, double from, double to, List<(int Tile, double Along)> items,
        bool freeFrom = false, bool freeTo = false)
    {
        GroundPoint direction = axis == WallAxis.X ? new(1, 0) : new(0, 1);
        double length = to - from;
        int metres = Math.Max(1, (int)Math.Round(length / KitScale));
        int[] tiles = items.Select(x => x.Tile).Distinct().ToArray();
        // Deterministic variety per wall: module order and which face shows depend only on the source hexes.
        uint seed = (uint)tiles.Min() * 2654435761u ^ (uint)tiles.Length * 40503u;
        var sizes = new List<int>();
        for (int left = metres; left > 0;)
        {
            int size = left >= 4 && (seed >> sizes.Count) % 3 != 0 ? 4 : left >= 2 ? 2 : 1;
            sizes.Add(size); left -= size;
        }
        if (sizes.Count > 1 && (seed & 8) != 0) sizes.Reverse();
        // End pieces come in 1 m and 2 m: a free end on a 4 m module splits it.
        if (freeFrom && sizes[0] == 4) { sizes[0] = 2; sizes.Insert(0, 2); }
        if (freeTo && sizes[^1] == 4) { sizes[^1] = 2; sizes.Add(2); }
        double scale = length / metres, at = from;
        for (int i = 0; i < sizes.Count; i++)
        {
            double size = sizes[i] * scale, start = at, end = at + size;
            bool first = i == 0, last = i == sizes.Count - 1;
            // Each source stands with the module over its footprint; the end modules take any beyond the line.
            int[] stands = items.Where(x => x.Along >= start - 1e-6 && x.Along < end - 1e-6 || last && x.Along >= end - 1e-6 || first && x.Along < start)
                .Select(x => x.Tile).Distinct().ToArray();
            if (stands.Length == 0) stands = new[] { items.MinBy(x => Math.Abs(x.Along - (start + end) / 2)).Tile };
            GroundPoint origin = axis == WallAxis.X ? new(start, center) : new(center, start), facing = direction;
            // An end piece's finished face is at its origin, turned to the free end; other modules turn end for end at
            // random to show their other face (both faces are finished masonry).
            bool endFrom = first && freeFrom, endTo = last && freeTo && !endFrom;
            if (endTo || !endFrom && ((seed >> (i + 1)) & 1) != 0)
            {
                origin = axis == WallAxis.X ? new(end, center) : new(center, end);
                facing = new GroundPoint(-direction.X, -direction.Z);
            }
            bool vines = !endFrom && !endTo && ((seed >> (i + 3)) * 2246822519u >> 28) % 7 == 0;
            ArchitectureModule module = endFrom || endTo ? (sizes[i] == 1 ? ArchitectureModule.End1 : ArchitectureModule.End2)
                : sizes[i] switch { 4 => ArchitectureModule.Wall4, 2 => ArchitectureModule.Wall2, _ => ArchitectureModule.Wall1 };
            yield return new ArchitecturePiece(module, origin, facing, size, 1, vines, stands);
            at = end;
        }
    }
}
