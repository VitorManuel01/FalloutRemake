using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

public sealed record HexBlocker(string Key, int Id, int Hex, int FidType, bool IsDoor, bool Multihex);
public enum RouteStatus { Ready, AlreadyThere, OutsideGrid, Blocked, Unreachable, Busy }
public enum ExitTraversalPolicy { StopAtExits, ContinueAcrossExits }
public sealed record HexRoute(RouteStatus Status, int[] Tiles);
public readonly record struct ObjectTraversalState(int Flags, int? DoorOpenFlags);

/// <summary>Single-hex movement using source geometry and optional session flags; no scripts or automatic door use.</summary>
public sealed class HexNavigation
{
    public const int Hidden = 0x1, NoBlock = 0x10, Multihex = 0x800, ShootThru = unchecked((int)0x80000000);
    private readonly Dictionary<int, List<HexBlocker>> _blockers = new();
    private readonly Dictionary<int, List<HexBlocker>> _shotBlockers = new();
    private readonly HashSet<int> _exits = new();
    private readonly HashSet<int> _hazards = new();
    public int Elevation { get; }
    public int BlockedHexCount => _blockers.Count;
    public int ExitHexCount => _exits.Count;
    public int HazardHexCount => _hazards.Count;
    public int DoorFlagDisagreements { get; private set; }
    public ExitTraversalPolicy ExitPolicy { get; }

    public static HexNavigation FromMap(MapDocument map, int elevation) =>
        new(map.ObjectLayers.SelectMany(layer => layer.Objects), elevation);

    // Accept roots only. Inventory records are never placed in the world.
    public HexNavigation(IEnumerable<MapObject> roots, int elevation, Func<MapObject, ObjectTraversalState>? stateFor = null,
        ExitTraversalPolicy exitPolicy = ExitTraversalPolicy.StopAtExits, IEnumerable<int>? hazardHexes = null,
        IEnumerable<int>? extraBlockedHexes = null)
    {
        if (elevation is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(elevation));
        if (!Enum.IsDefined(exitPolicy)) throw new ArgumentOutOfRangeException(nameof(exitPolicy));
        ExitPolicy = exitPolicy;
        Elevation = elevation;
        if (hazardHexes != null)
            foreach (int hex in hazardHexes)
                if (Valid(hex)) _hazards.Add(hex);
        foreach (MapObject obj in roots)
        {
            ObjectHeader h = obj.Header;
            if (h.Elevation != elevation || !Valid(h.Tile)) continue;
            ObjectTraversalState state = stateFor?.Invoke(obj) ?? new ObjectTraversalState(h.Flags,
                obj.State.TryGetValue("openFlags", out int sourceOpen) ? sourceOpen : null);
            int flags = state.Flags;
            bool door = (h.Pid >> 24) == 2 && obj.Subtype == 0;
            if (door && state.DoorOpenFlags is int open
                && ((open & 1) != 0) != ((flags & NoBlock) != 0)) DoorFlagDisagreements++;
            if ((flags & Hidden) == 0 && h.Pid is >= 0x05000010 and <= 0x05000017) _exits.Add(h.Tile);
            // CE _obj_blocking_at uses the FID nibble, not the PID or the preview shape.
            int type = (h.Fid >> 24) & 0xF;
            // CE _obj_shoot_blocking_at: a visible critter, scenery or wall stops a shot unless it both lets walkers through
            // and is shoot-through; a multihex one also covers its neighbors while it blocks walkers.
            if ((flags & Hidden) == 0 && type is >= 1 and <= 3 && ((flags & NoBlock) == 0 || (flags & ShootThru) == 0))
            {
                var shot = new HexBlocker(obj.Key, h.Id, h.Tile, type, door, (flags & Multihex) != 0);
                AddTo(_shotBlockers, h.Tile, shot);
                if (shot.Multihex && (flags & NoBlock) == 0)
                    for (int direction = 0; direction < 6; direction++)
                        if (FalloutGrid.Neighbor(h.Tile, direction) is int neighbor) AddTo(_shotBlockers, neighbor, shot);
            }
            if ((flags & (Hidden | NoBlock)) != 0 || type is < 1 or > 3) continue;
            var blocker = new HexBlocker(obj.Key, h.Id, h.Tile, type, door, (flags & Multihex) != 0);
            Add(h.Tile, blocker);
            if (blocker.Multihex)
                for (int direction = 0; direction < 6; direction++)
                    if (FalloutGrid.Neighbor(h.Tile, direction) is int neighbor) Add(neighbor, blocker);
        }
        if (extraBlockedHexes != null)
        {
            foreach (int hex in extraBlockedHexes)
                if (Valid(hex) && !_exits.Contains(hex) && !_blockers.ContainsKey(hex))
                    Add(hex, new HexBlocker($"3d:{hex}", -1, hex, 2, false, false));
        }
    }

    private void Add(int tile, HexBlocker blocker) => AddTo(_blockers, tile, blocker);
    private static void AddTo(Dictionary<int, List<HexBlocker>> index, int tile, HexBlocker blocker)
    {
        if (!index.TryGetValue(tile, out List<HexBlocker>? list)) index[tile] = list = new();
        list.Add(blocker);
    }
    /// <summary>Source objects that stop a shot or a throw on the hex (CE _obj_shoot_blocking_at).</summary>
    public IReadOnlyList<HexBlocker> ShotBlockersAt(int tile) =>
        _shotBlockers.TryGetValue(tile, out List<HexBlocker>? list) ? list.AsReadOnly() : Array.Empty<HexBlocker>();
    public static bool Valid(int tile) => tile is >= 0 and < 40000;
    public bool Walkable(int tile) => Valid(tile) && !_blockers.ContainsKey(tile);
    public bool IsExit(int tile) => _exits.Contains(tile);
    public bool IsHazard(int tile) => _hazards.Contains(tile);
    public IReadOnlyList<HexBlocker> BlockersAt(int tile) =>
        _blockers.TryGetValue(tile, out List<HexBlocker>? list) ? list.AsReadOnly() : Array.Empty<HexBlocker>();

    private bool CanExpandFrom(int current, int start)
    {
        if (ExitPolicy == ExitTraversalPolicy.StopAtExits && IsExit(current)) return false;
        if (current != start && IsHazard(current)) return false;
        return true;
    }

    public HexReachability ReachableFrom(int start) => ReachableFrom(start, null);

    public HexReachability ReachableFrom(int start, Func<int, bool>? extraBlocked)
    {
        var distance = new int[40000]; Array.Fill(distance, -1);
        if (!Walkable(start)) return new HexReachability(this, start, distance);
        var queue = new Queue<int>(); queue.Enqueue(start); distance[start] = 0;
        while (queue.TryDequeue(out int current))
        {
            if (!CanExpandFrom(current, start)) continue;
            int nextDist = distance[current] + 1;
            for (int direction = 0; direction < 6; direction++)
            {
                if (FalloutGrid.Neighbor(current, direction) is not int next || distance[next] != -1 || !Walkable(next)
                    || (extraBlocked != null && extraBlocked(next))) continue;
                distance[next] = nextDist; queue.Enqueue(next);
            }
        }
        return new HexReachability(this, start, distance);
    }

    public HexRoute FindRoute(int from, int to) => FindRoute(from, to, null);

    public HexRoute FindRoute(int from, int to, Func<int, bool>? extraBlocked)
    {
        if (!Valid(from) || !Valid(to)) return new(RouteStatus.OutsideGrid, Array.Empty<int>());
        if (!Walkable(from) || !Walkable(to) || (from != to && extraBlocked != null && extraBlocked(to)))
            return new(RouteStatus.Blocked, Array.Empty<int>());
        if (from == to) return new(RouteStatus.AlreadyThere, new[] { from });
        if (!CanExpandFrom(from, from)) return new(RouteStatus.Unreachable, Array.Empty<int>());
        // O(1) fast-path for 1-hex moves (avoids full-map BFS on single-step runtime validation).
        if (FalloutGrid.Distance(from, to) == 1)
            return new(RouteStatus.Ready, new[] { from, to });

        // Early-exit BFS: stops once all layers up to targetDist have exact distances,
        // producing the exact same shortest-path DAG as ReachableFrom(from, extraBlocked).
        var dist = new Dictionary<int, int>(256) { [from] = 0 };
        var queue = new Queue<int>(256);
        queue.Enqueue(from);
        int targetDist = int.MaxValue;
        while (queue.TryDequeue(out int current))
        {
            int curDist = dist[current];
            if (curDist >= targetDist) break;
            if (!CanExpandFrom(current, from)) continue;
            int nextDist = curDist + 1;
            for (int direction = 0; direction < 6; direction++)
            {
                if (FalloutGrid.Neighbor(current, direction) is not int next || dist.ContainsKey(next) || !Walkable(next)
                    || (extraBlocked != null && extraBlocked(next))) continue;
                dist[next] = nextDist;
                if (next == to) targetDist = nextDist;
                else if (nextDist < targetDist) queue.Enqueue(next);
            }
        }
        if (targetDist == int.MaxValue) return new(RouteStatus.Unreachable, Array.Empty<int>());
        int[] route = ReconstructStraightestPath(from, to, targetDist, t => dist.GetValueOrDefault(t, -1), t => CanExpandFrom(t, from));
        return new(RouteStatus.Ready, route);
    }

    internal int[] ReconstructStraightestPath(int start, int target, int steps, Func<int, int> getDistance) =>
        ReconstructStraightestPath(start, target, steps, getDistance, t => CanExpandFrom(t, start));

    /// <summary>
    /// Selects the globally straightest, smoothest optimal-length path through the shortest-path DAG
    /// (minimizing squared perpendicular deviation from the straight start->target segment plus a tiny turn penalty
    /// to prevent unnecessary zigzags while strictly preserving exact shortest step count).
    /// </summary>
    public static int[] ReconstructStraightestPath(int start, int target, int steps, Func<int, int> getDistance, Func<int, bool> canExpandFrom)
    {
        if (steps <= 0) return new[] { start };
        if (steps == 1) return new[] { start, target };

        // 1. Backward pass from target to collect only tiles belonging to at least one shortest path.
        var layers = new List<int>[steps + 1];
        for (int i = 0; i <= steps; i++) layers[i] = new List<int>();
        var inDag = new HashSet<int> { target };
        layers[steps].Add(target);
        for (int d = steps; d >= 1; d--)
        {
            foreach (int node in layers[d])
            {
                for (int dir = 0; dir < 6; dir++)
                {
                    if (FalloutGrid.Neighbor(node, dir) is not int prev) continue;
                    if (getDistance(prev) != d - 1 || !canExpandFrom(prev)) continue;
                    if (inDag.Add(prev)) layers[d - 1].Add(prev);
                }
            }
        }
        for (int d = 0; d <= steps; d++) layers[d].Sort();

        // 2. Precompute straight-line geometry from start to target.
        GroundPoint a = FalloutGrid.HexCenter(start), b = FalloutGrid.HexCenter(target);
        double dx = b.X - a.X, dz = b.Z - a.Z;
        double lenSq = dx * dx + dz * dz;
        if (lenSq < 1e-9) lenSq = 1.0;

        double PerpPenalty(int tile)
        {
            GroundPoint p = FalloutGrid.HexCenter(tile);
            double cross = (p.X - a.X) * dz - (p.Z - a.Z) * dx;
            return (cross * cross) / lenSq;
        }

        // 3. Forward DP over (tile, incomingDir) along the shortest-path DAG.
        // Turn penalty (0.04) is much smaller than 1-hex off-line deviation (~0.75), so paths hug the
        // straight line first and avoid unnecessary micro-zigzags on equal-deviation ties.
        const double TurnPenalty = 0.04;
        var bestCost = new Dictionary<(int Tile, int Dir), double>(inDag.Count * 2);
        var bestPrev = new Dictionary<(int Tile, int Dir), (int Tile, int Dir)>(inDag.Count * 2);
        bestCost[(start, -1)] = 0.0;

        for (int d = 0; d < steps; d++)
        {
            foreach (int u in layers[d])
            {
                if (!canExpandFrom(u)) continue;
                for (int dir = 0; dir < 6; dir++)
                {
                    if (FalloutGrid.Neighbor(u, dir) is not int v || !inDag.Contains(v) || getDistance(v) != d + 1) continue;
                    double perp = d + 1 == steps ? 0.0 : PerpPenalty(v);
                    int minPrevDir = d == 0 ? -1 : 0;
                    int maxPrevDir = d == 0 ? -1 : 5;
                    for (int prevDir = minPrevDir; prevDir <= maxPrevDir; prevDir++)
                    {
                        if (!bestCost.TryGetValue((u, prevDir), out double uCost)) continue;
                        double turn = d > 0 && prevDir != dir ? TurnPenalty : 0.0;
                        double candidate = uCost + perp + turn;
                        var key = (v, dir);
                        if (!bestCost.TryGetValue(key, out double cur) || candidate + 1e-9 < cur)
                        {
                            bestCost[key] = candidate;
                            bestPrev[key] = (u, prevDir);
                        }
                    }
                }
            }
        }

        // 4. Backtrack optimal path from target.
        int chosenDir = -1;
        double minEndCost = double.PositiveInfinity;
        for (int dir = 0; dir < 6; dir++)
        {
            if (bestCost.TryGetValue((target, dir), out double c) && c + 1e-9 < minEndCost)
            {
                minEndCost = c;
                chosenDir = dir;
            }
        }
        var route = new int[steps + 1];
        int curTile = target, curDir = chosenDir;
        for (int i = steps; i >= 0; i--)
        {
            route[i] = curTile;
            if (i > 0) (curTile, curDir) = bestPrev[(curTile, curDir)];
        }
        return route;
    }
}

public sealed class HexReachability
{
    private readonly HexNavigation _navigation;
    private readonly int[] _distance;
    public int Start { get; }
    public int Count => _distance.Count(d => d >= 0);
    internal HexReachability(HexNavigation navigation, int start, int[] distance) { _navigation = navigation; Start = start; _distance = distance; }
    public int Distance(int tile) => HexNavigation.Valid(tile) ? _distance[tile] : -1;
    public int[] PathTo(int tile)
    {
        int steps = Distance(tile);
        if (steps < 0) return Array.Empty<int>();
        if (steps == 0) return new[] { Start };
        return _navigation.ReconstructStraightestPath(Start, tile, steps, Distance);
    }
}

/// <summary>Visual marker with continuous interpolation and discrete, validated hex steps.</summary>
public sealed class HexWalker
{
    private HexNavigation _navigation;
    private Func<int, bool>? _extraBlocked;
    private int[] _route = Array.Empty<int>();
    private int _index;
    public int CurrentHex { get; private set; }
    public bool Moving => _index + 1 < _route.Length;
    public bool StopRequested { get; private set; }
    public double Progress { get; private set; }
    public int NextHex => Moving ? _route[_index + 1] : CurrentHex;
    /// <summary>Hexes still ahead on the route, next first; empty when standing.</summary>
    public int[] RemainingRoute => Moving ? _route[(_index + 1)..] : Array.Empty<int>();
    private readonly List<int> _entered = new();
    /// <summary>The hexes entered since the last call, in order (each one runs the spatial scripts there).</summary>
    public int[] TakeEntered() { int[] entered = _entered.ToArray(); _entered.Clear(); return entered; }
    /// <summary>Ends the walk at once on a hex it entered (CE reg_anim_clear when a trap is noticed), even mid-step.</summary>
    public void Halt(int hex)
    {
        if (hex != CurrentHex && !_route.Take(_index + 1).Contains(hex)) throw new ArgumentException("The walk never entered that hex.", nameof(hex));
        CurrentHex = hex; _route = Array.Empty<int>(); _index = 0; Progress = 0; StopRequested = false; _entered.Clear();
    }
    public HexWalker(HexNavigation navigation, int start)
    {
        if (!navigation.Walkable(start)) throw new ArgumentException("Marker start is blocked or outside the grid.", nameof(start));
        _navigation = navigation; CurrentHex = start;
    }
    public void UpdateNavigation(HexNavigation navigation)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        _navigation = navigation;
        if (!Moving) return;
        if (!_navigation.Walkable(NextHex))
        {
            Halt(CurrentHex);
            return;
        }
        int dest = _route[^1];
        if (RemainingRoute.Skip(1).Any(h => !_navigation.Walkable(h)))
        {
            if (Progress > 0)
            {
                HexRoute reroute = _navigation.FindRoute(NextHex, dest, _extraBlocked);
                if (reroute.Status == RouteStatus.Ready) { _route = new[] { CurrentHex }.Concat(reroute.Tiles).ToArray(); _index = 0; }
                else RequestStop();
            }
            else
            {
                HexRoute reroute = _navigation.FindRoute(CurrentHex, dest, _extraBlocked);
                if (reroute.Status == RouteStatus.Ready) { _route = (int[])reroute.Tiles.Clone(); _index = 0; }
                else _route = Array.Empty<int>();
            }
        }
    }

    public HexRoute WalkTo(int target, Func<int, bool>? extraBlocked = null)
    {
        if (Moving) return new(RouteStatus.Busy, Array.Empty<int>());
        HexRoute result = _navigation.FindRoute(CurrentHex, target, extraBlocked);
        if (result.Status == RouteStatus.Ready) { _extraBlocked = extraBlocked; _route = (int[])result.Tiles.Clone(); _index = 0; Progress = 0; StopRequested = false; }
        return result;
    }

    public HexRoute RedirectTo(int target, Func<int, bool>? extraBlocked = null)
    {
        if (!Moving) return WalkTo(target, extraBlocked);
        if (Progress > 0)
        {
            if (target == NextHex)
            {
                _extraBlocked = extraBlocked;
                _route = new[] { CurrentHex, NextHex };
                _index = 0;
                StopRequested = false;
                return new(RouteStatus.Ready, (int[])_route.Clone());
            }
            HexRoute tail = _navigation.FindRoute(NextHex, target, extraBlocked);
            if (tail.Status != RouteStatus.Ready) return tail;
            _extraBlocked = extraBlocked;
            _route = new[] { CurrentHex }.Concat(tail.Tiles).ToArray();
            _index = 0;
            StopRequested = false;
            return new(RouteStatus.Ready, (int[])_route.Clone());
        }
        HexRoute direct = _navigation.FindRoute(CurrentHex, target, extraBlocked);
        if (direct.Status == RouteStatus.AlreadyThere)
        {
            _extraBlocked = extraBlocked;
            _route = Array.Empty<int>();
            _index = 0;
            Progress = 0;
            StopRequested = false;
            return direct;
        }
        if (direct.Status == RouteStatus.Ready)
        {
            _extraBlocked = extraBlocked;
            _route = (int[])direct.Tiles.Clone();
            _index = 0;
            Progress = 0;
            StopRequested = false;
        }
        return direct;
    }
    public bool RequestStop()
    {
        if (!Moving) return false;
        if (StopRequested) return true;
        // Complete a step already in progress; never jump backwards or save a fractional hex.
        if (Progress > 0)
        { _route = new[] { CurrentHex, NextHex }; StopRequested = true; }
        else _route = Array.Empty<int>();
        _index = 0;
        return true;
    }
    public void Advance(double seconds)
    {
        if (seconds < 0 || !double.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!Moving) return;
        Progress += seconds * 5;
        while (Moving && Progress >= 1)
        {
            if (!_navigation.Walkable(NextHex)) throw new InvalidOperationException("Route entered a blocked hex.");
            CurrentHex = NextHex; _index++; Progress -= 1; _entered.Add(CurrentHex);
        }
        if (!Moving) { Progress = 0; StopRequested = false; }
    }
    public GroundPoint Position
    {
        get
        {
            GroundPoint a = FalloutGrid.HexCenter(CurrentHex), b = FalloutGrid.HexCenter(NextHex);
            return new GroundPoint(a.X + (b.X - a.X) * Progress, a.Z + (b.Z - a.Z) * Progress);
        }
    }
}
