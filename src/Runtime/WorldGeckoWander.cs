using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// Authentic RPU/Vanilla <c>acgecko.int</c> exploration patrol/wandering:
/// <list type="bullet">
/// <item><c>critter_p_proc</c>: <c>if (random(0, 20) == 1 &amp;&amp; pending == 0) { pending = 1; add_timer_event(self_obj, game_ticks(5), 1); }</c></item>
/// <item><c>timed_event_p_proc</c> (<c>fixed_param == 1</c>): <c>pending = 0; animate_move_obj_to_tile(self_obj, tile_num_in_direction(tile_num(self_obj), random(0, 5), random(3, 6)), 0);</c></item>
/// </list>
/// Updates each patrolling gecko's surviving position &amp; facing and emits a smooth <see cref="CritterRun"/> so the 3D gecko
/// walks hex by hex using <c>WalkForward</c> and naturally turns to scan all 6 directions for the player.
/// </summary>
public sealed partial class WorldSession
{
    private const int GeckoWanderRollMax = 20;
    private const int GeckoWanderDelaySeconds = 5;
    private const int GeckoWanderStepsMin = 3;
    private const int GeckoWanderStepsMax = 6;
    private readonly Dictionary<string, int> _geckoPatrolTimers = new(StringComparer.Ordinal);
    private int _geckoPatrolMap = -1;
    private int _geckoProcTicks;

    private IEnumerable<MapObject> PatrollingGeckos()
    {
        if (_spawnedCritters.Count == 0 || !_areas.TryGetValue(CurrentMap, out var area)) yield break;
        var roots = area.Map.ObjectLayers.SelectMany(l => l.Objects).ToDictionary(o => o.Key, StringComparer.Ordinal);
        foreach (SavedSpawnedCritter spawn in _spawnedCritters)
        {
            if (spawn.Map != CurrentMap || spawn.Unscripted) continue;
            if (spawn.Pid is not (ArroyoGeckoProfile.LittlePid or ArroyoGeckoProfile.ToughPid)) continue;
            if (IsDefeated(CurrentMap, spawn.Key) || !roots.TryGetValue(spawn.Key, out MapObject? raw)) continue;
            MapObject effective = EffectiveObject(CurrentMap, raw);
            if (!HexNavigation.Valid(effective.Header.Tile) || (effective.Header.Flags & HexNavigation.Hidden) != 0) continue;
            yield return effective;
        }
    }

    private string[] AdvanceGeckoPatrols(int ticks, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        if (_geckoPatrolMap != CurrentMap) { _geckoPatrolTimers.Clear(); _geckoProcTicks = 0; _geckoPatrolMap = CurrentMap; }
        if (InCombat || _talk != null || ticks <= 0) return Array.Empty<string>();
        MapObject[] geckos = PatrollingGeckos().ToArray();
        if (geckos.Length == 0) return Array.Empty<string>();

        var moved = new List<string>();
        // Match Fallout 2 background critter script cadence (~1-2 critter_p_proc ticks per second per gecko on argarden).
        int scripts = Math.Max(1, geckos.Length + 1);
        _geckoProcTicks += ticks * BackgroundTicksPerGameTick;
        int rounds = Math.Min(_geckoProcTicks / scripts, 300);
        _geckoProcTicks %= scripts;

        for (int round = 0; round < rounds; round++)
        {
            foreach (MapObject gecko in geckos)
            {
                if (!_geckoPatrolTimers.ContainsKey(gecko.Key) && random.Between(0, GeckoWanderRollMax) == 1)
                    _geckoPatrolTimers[gecko.Key] = GeckoWanderDelaySeconds * PoisonRules.TicksPerSecond;
            }
        }

        foreach (string key in _geckoPatrolTimers.Keys.ToArray())
        {
            if ((_geckoPatrolTimers[key] -= ticks) > 0) continue;
            _geckoPatrolTimers.Remove(key);
            if (geckos.FirstOrDefault(g => g.Key == key) is { } gecko && StepGeckoPatrol(gecko, random, reserved))
                moved.Add(key);
        }
        return moved.ToArray();
    }

    private bool StepGeckoPatrol(MapObject gecko, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        int from = gecko.Header.Tile;
        int dir = random.Between(0, 5);
        int dist = random.Between(GeckoWanderStepsMin, GeckoWanderStepsMax);
        int target = OriginalPathfinder.TileInDirection(from, dir, dist);
        if (target == from || CritterMovePath(gecko.Key, from, target, reserved) is not { Length: > 0 } steps)
            return false;
        Prototype? prototype = Current.Map.Prototypes.FirstOrDefault(p => p.Pid == gecko.Header.Pid);
        if (prototype == null) return false;
        int end = new CritterRun(CurrentMap, gecko.Key, from, steps, false, false).Tiles()[^1];
        int hp = gecko.State.TryGetValue("hp", out int stored)
            ? stored
            : DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototype)).MaxHitPoints;
        DamageFlags crippled = _survivors.TryGetValue((CurrentMap, gecko.Key), out SurvivingCritter? before) ? before.Crippled : DamageFlags.None;
        _survivors[(CurrentMap, gecko.Key)] = new SurvivingCritter(CurrentMap, gecko.Key, gecko.Header.Pid, gecko.Header.Elevation, end, hp, steps[^1], crippled);
        RecordCritterRun(gecko.Key, from, steps, running: false, leavesAtEnd: false);
        TempleRevision++;
        return true;
    }
}
