using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// The Temple creatures' wandering, from zclrat and zclscorp. map_enter_p_proc queues the first timed event
/// random(1, 5) seconds ahead; timed_event_p_proc, when no fight is open and the critter stands (critter_state & 1 == 0),
/// walks it to tile_num_in_direction(tile, random(0, 5), random(1, 3)) and always queues the next event random(3, 5)
/// seconds ahead. zclscorp skips the walk on map 3 while the dude stands on another elevation. The walk follows CE
/// pathfinderFindPath (OriginalPathfinder) around blockers and the dude; the critter ends facing along its last step.
/// KLA-001 slice 27: the Mall's and Rat Caves' rodents bound to the verified RPU zclrat.int (KlamathRats.Actor.Rat) run the
/// same timers; Keeng Ra'at (kcratgod.int) queues none.
/// </summary>
public sealed partial class WorldSession
{
    public const int WanderFirstMin = 1, WanderFirstMax = 5, WanderNextMin = 3, WanderNextMax = 5, WanderStepsMin = 1, WanderStepsMax = 3;
    private readonly Dictionary<string, int> _wanderTimers = new(StringComparer.Ordinal);
    private int _wanderMap = -1;
    private (string Key, MapObject Source)[] _wanderOrder = Array.Empty<(string, MapObject)>();

    /// <summary>Ticks until each wandering critter's next timed event on the current map (empty until time first runs there).</summary>
    public IReadOnlyDictionary<string, int> WanderTimers => _wanderTimers;
    private void ResetWandering() { _wanderTimers.Clear(); _wanderMap = -1; _wanderOrder = Array.Empty<(string, MapObject)>(); }

    // Backlog #30: the queued wander events are part of the save, so a load resumes them instead of rolling new first timers.
    private SavedWander? CaptureWander() => _wanderMap != CurrentMap || _wanderMap < 0 ? null
        : new SavedWander(_wanderMap, _wanderTimers.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new SavedWanderTimer(p.Key, p.Value)).ToArray());
    private void RestoreWander(SavedWander? saved)
    {
        ResetWandering();
        if (saved == null) return;
        int longest = Math.Max(WanderFirstMax, WanderNextMax) * PoisonRules.TicksPerSecond;
        var wanderers = WanderingCritters().Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
        if (saved.Map != CurrentMap || saved.Timers == null || saved.Timers.Any(t => t == null || t.Key == null || !wanderers.Contains(t.Key) || t.Ticks < 1 || t.Ticks > longest)
            || saved.Timers.Select(t => t.Key).Distinct(StringComparer.Ordinal).Count() != saved.Timers.Length)
            throw new InvalidDataException("Checkpoint wander events do not match the current map's wandering critters.");
        _wanderMap = saved.Map;
        foreach (SavedWanderTimer timer in saved.Timers) _wanderTimers[timer.Key] = timer.Ticks;
    }

    private IEnumerable<MapObject> WanderingCritters() => Current.Map.ObjectLayers.SelectMany(l => l.Objects)
        .Where(o => (EncounterPids.Contains(o.Header.Pid) && !GrazingStill(o) || KlamathRat(CurrentMap, o) == KlamathRats.Actor.Rat || GrazingWanderer(o))
            && !ImmobilePids.Contains(o.Header.Pid)
            && !CombatantState.IsImmobile(o.Header.Pid, o.Header.Fid)
            && HexNavigation.Valid(o.Header.Tile) && (o.Header.Flags & HexNavigation.Hidden) == 0
            && !IsDefeated(CurrentMap, o.Key));

    /// <summary>
    /// Backlog #19 (modern rule): while set, a fight hands its game time to the world as turns pass (CombatSession.WorldElapsed),
    /// so the creatures outside it keep wandering and may join it when they perceive it. Null keeps the original behavior, where
    /// zclrat and zclscorp skip their walk while combat_is_initialized. A preference of the run, not saved.
    /// </summary>
    public ICombatRandom? LiveWorldRandom { get; set; }

    // The open fight's share of game time: the creatures outside it walk (the fighters and the hexes they hold stay off-limits),
    // and the fight learns where each one now stands.
    private IReadOnlyDictionary<string, int[]> AdvanceWorldDuringCombat(CombatSession session, int ticks)
    {
        _wanderTrapEvents.Clear();
        var walked = new Dictionary<string, int[]>(StringComparer.Ordinal);
        if (LiveWorldRandom == null || ticks <= 0 || !ReferenceEquals(session, _activeFight) || CurrentMap != _activeFightMap) return walked;
        var fighters = session.Combatants.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var reserved = session.Combatants.Where(c => c.Alive).Select(c => c.Hex).ToHashSet();
        var roots = Current.Map.ObjectLayers.SelectMany(l => l.Objects).ToDictionary(o => o.Key, StringComparer.Ordinal);
        var before = WanderingCritters().Where(o => !fighters.Contains(o.Key))
            .ToDictionary(o => o.Key, o => EffectiveObject(CurrentMap, o).Header.Tile, StringComparer.Ordinal);
        string[] moved = Wander(ticks, LiveWorldRandom, reserved, fighters);
        foreach (string key in moved)
            session.RelocateBystander(key, before.GetValueOrDefault(key, -1),
                IsDefeated(CurrentMap, key) ? -1 : EffectiveObject(CurrentMap, roots[key]).Header.Tile);
        foreach (string key in moved) walked[key] = _wanderPaths.TryGetValue(key, out List<int>? path) ? path.ToArray() : Array.Empty<int>();
        return walked;
    }

    // The hexes each wanderer walked during the last Wander call, in order (all its walks in that span, traps' stops included).
    private readonly Dictionary<string, List<int>> _wanderPaths = new(StringComparer.Ordinal);

    // Ticks one at a time, firing due events in MAP order, as the CE queue runs them one tick apart.
    private string[] Wander(int ticks, ICombatRandom random, IReadOnlyCollection<int>? reserved, IReadOnlySet<string>? fighters = null)
    {
        if (_wanderMap != CurrentMap)
        {
            _wanderTimers.Clear(); _wanderMap = CurrentMap;
            var order = new List<(string, MapObject)>();
            foreach (MapObject critter in WanderingCritters())
            {
                _wanderTimers[critter.Key] = random.Between(WanderFirstMin, WanderFirstMax) * PoisonRules.TicksPerSecond;
                order.Add((critter.Key, critter));
            }
            _wanderOrder = order.ToArray();
        }
        else if (_wanderOrder.Length == 0 && _wanderTimers.Count > 0)
        {
            _wanderOrder = Current.Map.ObjectLayers.SelectMany(l => l.Objects)
                .Where(o => _wanderTimers.ContainsKey(o.Key))
                .Select(o => (o.Key, o))
                .ToArray();
        }
        _wanderPaths.Clear();
        if (_wanderTimers.Count == 0 || ticks <= 0) return Array.Empty<string>();
        var moved = new List<string>();
        for (int tick = 0; tick < ticks; tick++)
        {
            for (int i = 0; i < _wanderOrder.Length; i++)
            {
                var (key, root) = _wanderOrder[i];
                if (!_wanderTimers.TryGetValue(key, out int rem) || fighters?.Contains(key) == true) continue;
                if (IsDefeated(CurrentMap, key)) { _wanderTimers.Remove(key); continue; }
                if (--rem > 0) { _wanderTimers[key] = rem; continue; }
                _wanderTimers[key] = 0;
                if (WanderStep(EffectiveObject(CurrentMap, root), random, reserved)) moved.Add(key);
                // A spear trap killed it on its walk: its timed events end with it.
                if (IsDefeated(CurrentMap, key)) { _wanderTimers.Remove(key); continue; }
                _wanderTimers[key] = random.Between(WanderNextMin, WanderNextMax) * PoisonRules.TicksPerSecond;
            }
        }
        return moved.Count == 0 ? Array.Empty<string>() : moved.Distinct().ToArray();
    }

    private bool WanderStep(MapObject critter, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        if (ImmobilePids.Contains(critter.Header.Pid) || CombatantState.IsImmobile(critter.Header.Pid, critter.Header.Fid)) return false;
        if (critter.Header.Pid == RadscorpionPid && CurrentMap == 3 && Location.Elevation != critter.Header.Elevation) return false;
        // KLA-001 slice 33: kcscorp walks only while its var 0 is 0, i.e. while it does not see the dude.
        if (GrazingWanderer(critter) && CritterSeesDude(critter)) return false;
        int rotation = random.Between(0, 5), distance = random.Between(WanderStepsMin, WanderStepsMax);
        int target = OriginalPathfinder.TileInDirection(critter.Header.Tile, rotation, distance);
        HexNavigation navigation = Current.Doors.NavigationForNpc(critter.Header.Elevation, critter.Key);
        bool sameLevel = Location.Elevation == critter.Header.Elevation;
        int[]? steps = OriginalPathfinder.FindPath(critter.Header.Tile, target, t => !navigation.Walkable(t)
            || navigation.IsHazard(t) || sameLevel && (t == Location.Hex || reserved?.Contains(t) == true));
        if (steps == null) return false;
        Prototype? prototype = Current.Map.Prototypes.FirstOrDefault(p => p.Pid == critter.Header.Pid);
        if (prototype == null || CombatantState.IsImmobile(prototype.Pid, prototype.Fid)) return false;
        int hp = critter.State.TryGetValue("hp", out int stored) ? stored : DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototype)).MaxHitPoints;
        DamageFlags crippled = _survivors.TryGetValue((CurrentMap, critter.Key), out SurvivingCritter? before) ? before.Crippled : DamageFlags.None;
        // The walk runs the spatial scripts of each hex it enters: a noticed trap stops it, a spear hurts or kills the critter.
        int[] path = new int[steps.Length];
        for (int i = 0, at = critter.Header.Tile; i < steps.Length; i++) path[i] = at = FalloutGrid.Neighbor(at, steps[i])!.Value;
        var (stopAt, damage, events) = WanderTraps(path, critter.Header.Elevation, CritterPrototypeData.Read(prototype), hp, random);
        foreach (TrapEvent trapEvent in events) _wanderTrapEvents.Add((critter.Key, trapEvent));
        int end = path[stopAt], facing = steps[stopAt];
        if (!_wanderPaths.TryGetValue(critter.Key, out List<int>? walked)) _wanderPaths[critter.Key] = walked = new List<int>();
        walked.AddRange(path.Take(stopAt + 1));
        hp -= damage;
        if (hp <= 0)
        {
            _survivors.Remove((CurrentMap, critter.Key)); _wanderTimers.Remove(critter.Key);
            _defeated[(CurrentMap, critter.Key)] = new DefeatedCritter(CurrentMap, critter.Key, critter.Header.Pid, critter.Header.Elevation, end, Trapped: true);
            return true;
        }
        _survivors[(CurrentMap, critter.Key)] = new SurvivingCritter(CurrentMap, critter.Key, critter.Header.Pid, critter.Header.Elevation, end, hp, facing, crippled);
        return true;
    }
}
