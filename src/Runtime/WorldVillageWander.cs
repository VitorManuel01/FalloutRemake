using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// One critter script's wander: <see cref="RollMax"/> per critter_p_proc call (null: a timer chain that map_enter_p_proc
/// starts with <see cref="FirstDelayMin"/>-<see cref="FirstDelayMax"/> s), a timer of <see cref="DelayMin"/>-<see cref="DelayMax"/> s,
/// then a walk (flag 0) to tile_num_in_direction(random(0,5), <see cref="StepsMin"/>-<see cref="StepsMax"/> hexes), around
/// home when <see cref="Home"/> and the critter strayed 30 hexes.
/// </summary>
public sealed record WanderRule(string Program, int? RollMax, int DelayMin, int DelayMax, int StepsMin, int StepsMax, bool Home,
    int FirstDelayMin = 0, int FirstDelayMax = 0);

/// <summary>
/// acvillgr's stroll (Vanilla master.dat and RPU rpu.dat, same code at other offsets). The tail of critter_p_proc, run on
/// every call:
/// <code>
/// if (random(0,100) == 1 and pending == 0) { pending = 1; add_timer_event(self_obj, game_ticks(random(5,9)), 1); }
/// </code>
/// and timed_event_p_proc (fixed_param 1): within 30 hexes of home (LVAR 7, which start sets to the map hex) the villager
/// walks (flag 0) to a hex random(3,7) away in direction random(0,5); farther off it walks to such a hex around home;
/// then pending = 0. acwarior strolls the same way (1 in 201, 3–7 s, no home) and acbrahmn on a timer chain
/// (<see cref="Warrior"/>, <see cref="Brahmin"/>). Every span is matched before a critter strolls.
/// </summary>
public static class VillageWanderProfile
{
    public const string Program = "scripts/acvillgr.int";
    public const int HomeVariable = 7, HomeRange = 30, StepsMin = 3, StepsMax = 7, DelayMin = 5, DelayMax = 9, RollMax = 100;
    private const int Any = ArroyoHostilityProfile.Any;
    private static readonly (ushort, int?)[] Roll =
    {
        (0xC001, Any), (0xC001, 0), (0xC001, RollMax), (0x80B4, null), (0xC001, 1), (0x8033, null), (0xC001, Any), (0x8012, null), (0xC001, 0),
        (0x8033, null), (0x803E, null), (0x802F, null), (0xC001, 1), (0xC001, Any), (0x8013, null), (0x80BC, null), (0xC001, DelayMin),
        (0xC001, DelayMax), (0x80B4, null), (0x80F2, null), (0xC001, 1), (0x80F0, null),
    };
    private static readonly (ushort, int?)[] Stroll =
    {
        (0xC001, Any), (0x80F7, null), (0xC001, 1), (0x8033, null), (0x802F, null), (0xC001, Any), (0x80BC, null), (0x80D4, null),
        (0xC001, HomeVariable), (0x80C1, null), (0x80D2, null), (0xC001, HomeRange), (0x8037, null), (0x802F, null),
        (0x80BC, null), (0x80BC, null), (0x80D4, null), (0xC001, 0), (0xC001, 5), (0x80B4, null), (0xC001, StepsMin), (0xC001, StepsMax),
        (0x80B4, null), (0x80D5, null), (0xC001, 0), (0x80CE, null), (0xC001, Any), (0x8004, null),
        (0x80BC, null), (0xC001, HomeVariable), (0x80C1, null), (0xC001, 0), (0xC001, 5), (0x80B4, null), (0xC001, StepsMin), (0xC001, StepsMax),
        (0x80B4, null), (0x80D5, null), (0xC001, 0), (0x80CE, null), (0xC001, 0), (0xC001, Any), (0x8013, null),
    };

    public const string WarriorProgram = "scripts/acwarior.int", BrahminProgram = "scripts/acbrahmn.int";
    /// <summary>acvillgr: 1 in 101 per critter_p_proc, a 5-9 s timer, 3-7 hexes, anchored 30 hexes around home.</summary>
    public static readonly WanderRule Villager = new(Program, RollMax, DelayMin, DelayMax, StepsMin, StepsMax, true);
    /// <summary>acwarior: 1 in 201 per critter_p_proc, a 3-7 s timer, 3-7 hexes from where he stands (no home).</summary>
    public static readonly WanderRule Warrior = new(WarriorProgram, 200, 3, 7, 3, 7, false);
    /// <summary>acbrahmn: no roll; map_enter_p_proc's 1-5 s timer, then each timed_event_p_proc walks 3 hexes and sets 3-5 s.</summary>
    public static readonly WanderRule Brahmin = new(BrahminProgram, null, 3, 5, 3, 3, false, 1, 5);

    // acwarior (Vanilla and RPU, the pending flag at another program variable):
    // critter_p_proc tail: if (random(0,200) == 1 and pending == 0) { pending = 1; add_timer_event(self, game_ticks(random(3,7)), 1); }
    // timed_event_p_proc: if (fixed_param == 1) { animate_move_obj_to_tile(self, tile_num_in_direction(self tile, random(0,5), random(3,7)), 0); pending = 0; }
    private static (ushort, int?)[] RollFor(int max, int delayMin, int delayMax) => new (ushort, int?)[]
    {
        (0xC001, Any), (0xC001, 0), (0xC001, max), (0x80B4, null), (0xC001, 1), (0x8033, null), (0xC001, Any), (0x8012, null), (0xC001, 0),
        (0x8033, null), (0x803E, null), (0x802F, null), (0xC001, 1), (0xC001, Any), (0x8013, null), (0x80BC, null), (0xC001, delayMin),
        (0xC001, delayMax), (0x80B4, null), (0x80F2, null), (0xC001, 1), (0x80F0, null),
    };
    private static readonly (ushort, int?)[] WarriorStroll =
    {
        (0xC001, Any), (0x80F7, null), (0xC001, 1), (0x8033, null), (0x802F, null), (0x80BC, null), (0x80BC, null), (0x80D4, null), (0xC001, 0),
        (0xC001, 5), (0x80B4, null), (0xC001, 3), (0xC001, 7), (0x80B4, null), (0x80D5, null), (0xC001, 0), (0x80CE, null), (0xC001, 0),
        (0xC001, Any), (0x8013, null),
    };
    // acbrahmn timed_event_p_proc: if (not (critter_state(self) bwand 2) and not combat_is_initialized) { reg_anim_clear(self);
    // reg_anim_begin; animate_move_obj_to_tile(self, tile_num_in_direction(self tile, random(0,5), 3), 0); reg_anim_end; }
    // [RPU: metarule3(100, self, 1, 0), its fixed-1 timers cleared;] add_timer_event(self, game_ticks(random(3,5)), 1).
    private static readonly (ushort, int?)[] BrahminStroll =
    {
        (0xC001, Any), (0x80BC, null), (0x80FB, null), (0xC001, 2), (0x8040, null), (0xC001, 0), (0x8033, null), (0x8128, null), (0x8045, null),
        (0x803E, null), (0x802F, null), (0xC001, 2), (0x80BC, null), (0x810E, null), (0xC001, 1), (0xC001, 1), (0x810E, null), (0x80BC, null),
        (0x80BC, null), (0x80D4, null), (0xC001, 0), (0xC001, 5), (0x80B4, null), (0xC001, 3), (0x80D5, null), (0xC001, 0), (0x80CE, null),
        (0xC001, 3), (0xC001, 0), (0x810E, null),
    };
    private static readonly (ushort, int?)[] ClearTimers = { (0xC001, 100), (0x80BC, null), (0xC001, 1), (0xC001, 0), (0x80E1, null), (0x801A, null) };
    private static (ushort, int?)[] TimerFor(int min, int max) => new (ushort, int?)[]
        { (0x80BC, null), (0xC001, min), (0xC001, max), (0x80B4, null), (0x80F2, null), (0xC001, 1), (0x80F0, null) };

    /// <summary>The verified wander of a villager, warrior or brahmin program, or null when its spans differ.</summary>
    public static WanderRule? Rule(IntProgram program)
    {
        if (program.Source.Path == Program) return Verify(program) ? Villager : null;
        if (program.Source.Path == WarriorProgram) return VerifyWarrior(program) ? Warrior : null;
        if (program.Source.Path == BrahminProgram) return VerifyBrahmin(program) ? Brahmin : null;
        return null;
    }

    private static (int Body, int Next)? Span(IntProgram program, string name)
    {
        var proc = program.Procedures.FirstOrDefault(p => p.Name == name);
        if (proc == null) return null;
        return (proc.BodyOffset, program.Procedures.Where(p => p.BodyOffset > proc.BodyOffset).Select(p => p.BodyOffset).DefaultIfEmpty(int.MaxValue).Min());
    }
    private static IntInstruction[]? Find(IntProgram program, (int Body, int Next) span, (ushort, int?)[] pattern) =>
        program.Instructions.Where(i => i.Offset >= span.Body && i.Offset < span.Next)
            .Select(i => ArroyoHostilityProfile.Match(program, i.Offset, pattern)).FirstOrDefault(m => m != null);
    private static int End(IntInstruction[] found) => found[^1].Offset + found[^1].Length;

    private static bool VerifyWarrior(IntProgram program)
    {
        if (Span(program, "critter_p_proc") is not { } critter || Span(program, "timed_event_p_proc") is not { } timed) return false;
        IntInstruction[]? roll = Find(program, critter, RollFor(Warrior.RollMax!.Value, Warrior.DelayMin, Warrior.DelayMax));
        IntInstruction[]? stroll = ArroyoHostilityProfile.Match(program, timed.Body + 2, WarriorStroll);
        if (roll == null || stroll == null) return false;
        // The roll's if skips the timer; the stroll's if skips past the pending reset; one pending flag throughout.
        return roll[0].OperandBits == End(roll) && roll[6].OperandBits == roll[13].OperandBits
            && stroll[0].OperandBits == End(stroll) && stroll[^2].OperandBits == roll[13].OperandBits;
    }

    private static bool VerifyBrahmin(IntProgram program)
    {
        if (Span(program, "map_enter_p_proc") is not { } enter || Span(program, "timed_event_p_proc") is not { } timed) return false;
        IntInstruction[]? stroll = ArroyoHostilityProfile.Match(program, timed.Body + 2, BrahminStroll);
        if (stroll == null || Find(program, enter, TimerFor(Brahmin.FirstDelayMin, Brahmin.FirstDelayMax)) == null) return false;
        int after = End(stroll);
        if (stroll[0].OperandBits != after) return false;
        if (ArroyoHostilityProfile.Match(program, after, ClearTimers) is { } clear) after = End(clear);
        return ArroyoHostilityProfile.Match(program, after, TimerFor(Brahmin.DelayMin, Brahmin.DelayMax)) != null;
    }

    /// <summary>True when critter_p_proc holds the roll and timed_event_p_proc the stroll, with their jumps landing past them.</summary>
    public static bool Verify(IntProgram program)
    {
        if (program.Source.Path != Program) return false;
        var critter = program.Procedures.FirstOrDefault(p => p.Name == "critter_p_proc");
        var timed = program.Procedures.FirstOrDefault(p => p.Name == "timed_event_p_proc");
        if (critter == null || timed == null) return false;
        int next = program.Procedures.Where(p => p.BodyOffset > critter.BodyOffset).Select(p => p.BodyOffset).DefaultIfEmpty(int.MaxValue).Min();
        IntInstruction[]? roll = program.Instructions.Where(i => i.Offset >= critter.BodyOffset && i.Offset < next)
            .Select(i => ArroyoHostilityProfile.Match(program, i.Offset, Roll)).FirstOrDefault(m => m != null);
        IntInstruction[]? stroll = ArroyoHostilityProfile.Match(program, timed.BodyOffset + 2, Stroll);
        if (roll == null || stroll == null) return false;
        int rollEnd = roll[^1].Offset + roll[^1].Length;
        // The roll's if skips the timer; the stroll's first branch jumps over the home one, which ends at the pending reset.
        return roll[0].OperandBits == rollEnd && roll[6].OperandBits == roll[13].OperandBits && stroll[5].OperandBits == stroll[28].Offset
            && stroll[26].OperandBits == stroll[^3].Offset && stroll[^2].OperandBits == roll[13].OperandBits;
    }
}

public sealed partial class WorldSession
{
    // acvillgr timers that are due (key → ticks left). A villager with one waits for it (the script's pending flag).
    // Like the flag, they are not saved: a reload drops a stroll that had not started; where villagers stand is saved.
    private readonly Dictionary<string, int> _strollTimers = new(StringComparer.Ordinal);
    private int _strollMap = -1, _critterProcTicks, _strollScriptCount;
    private (MapObject Source, WanderRule Rule)[]? _strollSources;
    private readonly Dictionary<string, WanderRule?> _strollVerified = new(StringComparer.Ordinal);
    // acbrahmn's chain: the critters whose map_enter_p_proc timer was set on this visit (a reload starts it again).
    private readonly HashSet<string> _strollChains = new(StringComparer.Ordinal);
    // CE runs one critter script per background tick (_script_chk_critters), at most 60 per second (its frame limiter):
    // with N critter scripts on the map each critter_p_proc runs once per N/60 s, N/6 game ticks (inference on the cadence).
    private const int BackgroundTicksPerGameTick = 6;

    private void EnsureStrollCache()
    {
        if (_strollMap == CurrentMap && _strollSources != null) return;
        _strollTimers.Clear(); _strollChains.Clear();
        _critterProcTicks = 0;
        _strollMap = CurrentMap;

        var critterSids = new HashSet<int>();
        foreach (MapObject o in Current.Map.AllObjects)
            if (o.Header.Pid >> 24 == 1 && o.Header.Sid != -1) critterSids.Add(o.Header.Sid);
        int scripts = 0;
        foreach (ScriptBinding b in Current.Map.ScriptBindings)
            if (critterSids.Contains(b.Sid)) scripts++;
        _strollScriptCount = Math.Max(1, scripts);

        var sources = new List<(MapObject, WanderRule)>();
        if (ScriptProfile() is { } profile)
        {
            var strollSids = new Dictionary<int, WanderRule>();
            foreach (ScriptBinding binding in Current.Map.ScriptBindings)
            {
                if (binding.Program.Path is not (VillageWanderProfile.Program or VillageWanderProfile.WarriorProgram or VillageWanderProfile.BrahminProgram)) continue;
                if (profile.SkillProgram(binding.Program.Path) is not { } program || program.Source.Sha256 != binding.Program.Sha256) continue;
                if (!_strollVerified.TryGetValue(program.Source.Sha256, out WanderRule? rule))
                    _strollVerified[program.Source.Sha256] = rule = VillageWanderProfile.Rule(program);
                if (rule != null) strollSids[binding.Sid] = rule;
            }
            if (strollSids.Count > 0)
            {
                foreach (ObjectLayer layer in Current.Map.ObjectLayers)
                    foreach (MapObject source in layer.Objects)
                        if (source.Header.Pid >> 24 == 1 && strollSids.TryGetValue(source.Header.Sid, out WanderRule? rule))
                            sources.Add((source, rule));
            }
        }
        _strollSources = sources.ToArray();
    }

    /// <summary>A villager, warrior or brahmin of <paramref name="map"/> whose verified script makes it stroll.</summary>
    private bool VillageWalker(int map, MapObject source)
    {
        if (source.Header.Pid >> 24 != 1 || !_areas.TryGetValue(map, out WorldArea? area) || ScriptProfile() is not { } profile
            || area.Map.ScriptBindings.FirstOrDefault(b => b.Sid == source.Header.Sid) is not { } binding
            || binding.Program.Path is not (VillageWanderProfile.Program or VillageWanderProfile.WarriorProgram or VillageWanderProfile.BrahminProgram)
            || profile.SkillProgram(binding.Program.Path) is not { } program || program.Source.Sha256 != binding.Program.Sha256) return false;
        if (!_strollVerified.TryGetValue(program.Source.Sha256, out WanderRule? rule)) _strollVerified[program.Source.Sha256] = rule = VillageWanderProfile.Rule(program);
        return rule != null;
    }

    /// <summary>The villagers, warriors and brahmins of the current map that stroll (verified script, living, drawn).</summary>
    private IEnumerable<(MapObject Critter, WanderRule Rule)> StrollingVillagers()
    {
        EnsureStrollCache();
        foreach (var (source, rule) in _strollSources!)
        {
            if (IsDefeated(CurrentMap, source.Key)) continue;
            MapObject villager = EffectiveObject(CurrentMap, source);
            if (HexNavigation.Valid(villager.Header.Tile) && (villager.Header.Flags & HexNavigation.Hidden) == 0)
                yield return (villager, rule);
        }
    }

    /// <summary>
    /// Game time for acvillgr's critter_p_proc roll and its timed_event_p_proc stroll (<see cref="VillageWanderProfile"/>),
    /// out of combat and dialogue. A stroll moves the villager where the world keeps it (a survivor, saved) and hands the
    /// walk to the presentation (<see cref="TakeCritterRuns"/>). Returns the villagers that moved.
    /// </summary>
    private string[] AdvanceVillageStrolls(int ticks, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        if (_strollMap != CurrentMap) { _strollTimers.Clear(); _strollChains.Clear(); _critterProcTicks = 0; _strollSources = null; _strollMap = CurrentMap; }
        if (InCombat || _talk != null || ticks <= 0) return Array.Empty<string>();
        EnsureStrollCache();
        if (_strollSources!.Length == 0) return Array.Empty<string>();
        var villagers = new List<(MapObject Critter, WanderRule Rule)>(_strollSources.Length);
        foreach (var v in StrollingVillagers()) villagers.Add(v);
        if (villagers.Count == 0) return Array.Empty<string>();
        var moved = new List<string>();
        // acbrahmn map_enter_p_proc: the first timer of the chain, once per visit.
        foreach (var (critter, rule) in villagers)
            if (rule.RollMax == null && _strollChains.Add(critter.Key))
                _strollTimers[critter.Key] = random.Between(rule.FirstDelayMin, rule.FirstDelayMax) * PoisonRules.TicksPerSecond;
        int scripts = _strollScriptCount;
        _critterProcTicks += ticks * BackgroundTicksPerGameTick;
        int rounds = Math.Min(_critterProcTicks / scripts, 600);
        _critterProcTicks %= scripts;
        for (int round = 0; round < rounds; round++)
            foreach (var (villager, rule) in villagers)
                if (rule.RollMax is int max && !_strollTimers.ContainsKey(villager.Key) && random.Between(0, max) == 1)
                    _strollTimers[villager.Key] = random.Between(rule.DelayMin, rule.DelayMax) * PoisonRules.TicksPerSecond;
        if (_strollTimers.Count > 0)
        {
            foreach (string key in _strollTimers.Keys.ToArray())
            {
                if ((_strollTimers[key] -= ticks) > 0) continue;
                _strollTimers.Remove(key);
                if (villagers.FirstOrDefault(v => v.Critter.Key == key) is not { Critter: not null } entry) continue;
                if (Stroll(entry.Critter, entry.Rule, random, reserved)) moved.Add(key);
                // acbrahmn: every timed_event_p_proc sets the next timer, whether or not the walk went anywhere.
                if (entry.Rule.RollMax == null)
                    _strollTimers[key] = random.Between(entry.Rule.DelayMin, entry.Rule.DelayMax) * PoisonRules.TicksPerSecond;
            }
        }
        return moved.Count == 0 ? Array.Empty<string>() : moved.ToArray();
    }

    private bool Stroll(MapObject villager, WanderRule rule, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        // acbrahmn timed_event_p_proc: not (critter_state(self) bwand 2) — a brahmin lying after its drink stays down.
        if (rule == VillageWanderProfile.Brahmin && BrahminLying(villager.Key)) return false;
        int from = villager.Header.Tile, center = from;
        if (rule.Home)
        {
            int home = LocalBlock(CurrentMap, villager.Header.Sid)?.ElementAtOrDefault(VillageWanderProfile.HomeVariable) is > 0 and var saved ? saved
                : Current.Map.AllObjects.First(o => o.Key == villager.Key).Header.Tile;
            if (FalloutGrid.Distance(from, home) >= VillageWanderProfile.HomeRange) center = home;
        }
        // random(0,5) first, then the distance (acbrahmn pushes a constant 3: no roll).
        int direction = random.Between(0, 5);
        int steps = rule.StepsMin == rule.StepsMax ? rule.StepsMin : random.Between(rule.StepsMin, rule.StepsMax);
        return WalkCritterTo(villager, OriginalPathfinder.TileInDirection(center, direction, steps), running: false, reserved);
    }

    /// <summary>animate_move_obj_to_tile for a map critter out of combat: it walks (or runs) as far as its path goes and
    /// stays there as a saved survivor.</summary>
    private bool WalkCritterTo(MapObject villager, int target, bool running, IReadOnlyCollection<int>? reserved)
    {
        int from = villager.Header.Tile;
        var doors = new List<(int Step, string Door)>();
        if (CritterMovePath(villager.Key, from, target, reserved, doors) is not { } steps
            || Current.Map.Prototypes.FirstOrDefault(p => p.Pid == villager.Header.Pid) is not { } prototype) return false;
        // CE _obj_use_door on the way: the doors open as the critter walks into them and stay open.
        foreach ((_, string door) in doors) Current.Doors.OpenForCritter(door);
        int end = new CritterRun(CurrentMap, villager.Key, from, steps, running, false).Tiles()[^1];
        int hp = villager.State.TryGetValue("hp", out int stored) ? stored : DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototype)).MaxHitPoints;
        DamageFlags crippled = _survivors.TryGetValue((CurrentMap, villager.Key), out SurvivingCritter? before) ? before.Crippled : DamageFlags.None;
        _survivors[(CurrentMap, villager.Key)] = new SurvivingCritter(CurrentMap, villager.Key, villager.Header.Pid, villager.Header.Elevation, end, hp, steps[^1], crippled);
        RecordCritterRun(villager.Key, from, steps, running, leavesAtEnd: false, doors);
        TempleRevision++;
        return true;
    }
}
