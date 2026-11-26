using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// acvillgr's stroll (Vanilla master.dat and RPU rpu.dat, same code at other offsets). The tail of critter_p_proc, run on
/// every call:
/// <code>
/// if (random(0,100) == 1 and pending == 0) { pending = 1; add_timer_event(self_obj, game_ticks(random(5,9)), 1); }
/// </code>
/// and timed_event_p_proc (fixed_param 1): within 30 hexes of home (LVAR 7, which start sets to the map hex) the villager
/// walks (flag 0) to a hex random(3,7) away in direction random(0,5); farther off it walks to such a hex around home;
/// then pending = 0. Both spans are matched before a villager strolls.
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
    private MapObject[]? _strollSources;
    private readonly Dictionary<string, bool> _strollVerified = new(StringComparer.Ordinal);
    // CE runs one critter script per background tick (_script_chk_critters), at most 60 per second (its frame limiter):
    // with N critter scripts on the map each critter_p_proc runs once per N/60 s, N/6 game ticks (inference on the cadence).
    private const int BackgroundTicksPerGameTick = 6;

    private void EnsureStrollCache()
    {
        if (_strollMap == CurrentMap && _strollSources != null) return;
        _strollTimers.Clear();
        _critterProcTicks = 0;
        _strollMap = CurrentMap;

        var critterSids = new HashSet<int>();
        foreach (MapObject o in Current.Map.AllObjects)
            if (o.Header.Pid >> 24 == 1 && o.Header.Sid != -1) critterSids.Add(o.Header.Sid);
        int scripts = 0;
        foreach (ScriptBinding b in Current.Map.ScriptBindings)
            if (critterSids.Contains(b.Sid)) scripts++;
        _strollScriptCount = Math.Max(1, scripts);

        var sources = new List<MapObject>();
        if (ScriptProfile() is { } profile)
        {
            var strollSids = new HashSet<int>();
            foreach (ScriptBinding binding in Current.Map.ScriptBindings)
            {
                if (binding.Program.Path != VillageWanderProfile.Program) continue;
                if (profile.SkillProgram(binding.Program.Path) is not { } program || program.Source.Sha256 != binding.Program.Sha256) continue;
                if (!_strollVerified.TryGetValue(program.Source.Sha256, out bool verified))
                    _strollVerified[program.Source.Sha256] = verified = VillageWanderProfile.Verify(program);
                if (verified) strollSids.Add(binding.Sid);
            }
            if (strollSids.Count > 0)
            {
                foreach (ObjectLayer layer in Current.Map.ObjectLayers)
                    foreach (MapObject source in layer.Objects)
                        if (source.Header.Pid >> 24 == 1 && strollSids.Contains(source.Header.Sid))
                            sources.Add(source);
            }
        }
        _strollSources = sources.ToArray();
    }

    /// <summary>The acvillgr villagers of the current map that stroll (verified script, living, drawn, not hostile).</summary>
    private IEnumerable<MapObject> StrollingVillagers()
    {
        EnsureStrollCache();
        foreach (MapObject source in _strollSources!)
        {
            if (IsDefeated(CurrentMap, source.Key)) continue;
            MapObject villager = EffectiveObject(CurrentMap, source);
            if (HexNavigation.Valid(villager.Header.Tile) && (villager.Header.Flags & HexNavigation.Hidden) == 0)
                yield return villager;
        }
    }

    /// <summary>
    /// Game time for acvillgr's critter_p_proc roll and its timed_event_p_proc stroll (<see cref="VillageWanderProfile"/>),
    /// out of combat and dialogue. A stroll moves the villager where the world keeps it (a survivor, saved) and hands the
    /// walk to the presentation (<see cref="TakeCritterRuns"/>). Returns the villagers that moved.
    /// </summary>
    private string[] AdvanceVillageStrolls(int ticks, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        if (_strollMap != CurrentMap) { _strollTimers.Clear(); _critterProcTicks = 0; _strollSources = null; _strollMap = CurrentMap; }
        if (InCombat || _talk != null || ticks <= 0) return Array.Empty<string>();
        EnsureStrollCache();
        if (_strollSources!.Length == 0) return Array.Empty<string>();
        var villagers = new List<MapObject>(_strollSources.Length);
        foreach (MapObject v in StrollingVillagers()) villagers.Add(v);
        if (villagers.Count == 0) return Array.Empty<string>();
        var moved = new List<string>();
        int scripts = _strollScriptCount;
        _critterProcTicks += ticks * BackgroundTicksPerGameTick;
        int rounds = Math.Min(_critterProcTicks / scripts, 600);
        _critterProcTicks %= scripts;
        for (int round = 0; round < rounds; round++)
            foreach (MapObject villager in villagers)
                if (!_strollTimers.ContainsKey(villager.Key) && random.Between(0, VillageWanderProfile.RollMax) == 1)
                    _strollTimers[villager.Key] = random.Between(VillageWanderProfile.DelayMin, VillageWanderProfile.DelayMax) * PoisonRules.TicksPerSecond;
        if (_strollTimers.Count > 0)
        {
            foreach (string key in _strollTimers.Keys.ToArray())
            {
                if ((_strollTimers[key] -= ticks) > 0) continue;
                _strollTimers.Remove(key);
                if (villagers.FirstOrDefault(v => v.Key == key) is { } villager && Stroll(villager, random, reserved)) moved.Add(key);
            }
        }
        return moved.Count == 0 ? Array.Empty<string>() : moved.ToArray();
    }

    private bool Stroll(MapObject villager, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        int home = LocalBlock(CurrentMap, villager.Header.Sid)?.ElementAtOrDefault(VillageWanderProfile.HomeVariable) is > 0 and var saved ? saved
            : Current.Map.AllObjects.First(o => o.Key == villager.Key).Header.Tile;
        int from = villager.Header.Tile;
        int center = FalloutGrid.Distance(from, home) < VillageWanderProfile.HomeRange ? from : home;
        int target = OriginalPathfinder.TileInDirection(center, random.Between(0, 5), random.Between(VillageWanderProfile.StepsMin, VillageWanderProfile.StepsMax));
        return WalkCritterTo(villager, target, running: false, reserved);
    }

    /// <summary>animate_move_obj_to_tile for a map critter out of combat: it walks (or runs) as far as its path goes and
    /// stays there as a saved survivor.</summary>
    private bool WalkCritterTo(MapObject villager, int target, bool running, IReadOnlyCollection<int>? reserved)
    {
        int from = villager.Header.Tile;
        if (CritterMovePath(villager.Key, from, target, reserved) is not { } steps
            || Current.Map.Prototypes.FirstOrDefault(p => p.Pid == villager.Header.Pid) is not { } prototype) return false;
        int end = new CritterRun(CurrentMap, villager.Key, from, steps, running, false).Tiles()[^1];
        int hp = villager.State.TryGetValue("hp", out int stored) ? stored : DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototype)).MaxHitPoints;
        DamageFlags crippled = _survivors.TryGetValue((CurrentMap, villager.Key), out SurvivingCritter? before) ? before.Crippled : DamageFlags.None;
        _survivors[(CurrentMap, villager.Key)] = new SurvivingCritter(CurrentMap, villager.Key, villager.Header.Pid, villager.Header.Elevation, end, hp, steps[^1], crippled);
        RecordCritterRun(villager.Key, from, steps, running, leavesAtEnd: false);
        TempleRevision++;
        return true;
    }
}
