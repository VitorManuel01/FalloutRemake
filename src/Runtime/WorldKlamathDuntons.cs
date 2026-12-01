using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// AI audit priority 8: the Duntons' day in Downtown, from their pinned RPU kcdunton.int (<see cref="KlamathMerchants"/>):
/// <list type="bullet">
/// <item>critter_p_proc @4750, on map 9 (after GVAR 204's attack, which the merchants' hostility runs): checkarea (@11654)
/// sets var 10 to 1 within 5 hexes of 17926, else 2 within 4 of 18100, else 0. In area 2, with MVAR 17 &gt; 0 and the dude
/// in sight: MVAR 17 = 0, float_msg(self, message_str(87, 600), 2), GVAR 204 = 1 and the attack. Otherwise gettarget
/// (@12002): before 16:01 out of area 2 the target is tile_num_in_direction(18100, random(0,5), random(1,2)), after 16:00
/// out of area 1 the same around 17926; LVAR 5 takes it and the Dunton runs (flag 1) there. In its area, with no timer
/// pending (var 15), var 15 = 1 and add_timer_event(self, game_ticks(random(10,15)), 0).</item>
/// <item>timed_event_p_proc @5410 (fixed_param 0): var 15 = 0; the target tile_num_in_direction(self tile, random(0,5),
/// random(1,3)) is walked to (flag 0) only when checktile (@11846) finds it within one of the two areas.</item>
/// </list>
/// The program variables (10, 12, 13, 14, 15) live in the program, as CE's do, and start over with the map; LVAR 5 is
/// written to the map's script locals, as the script does. game_time_hour is CE's (100 * hour + minute of the tick count).
/// </summary>
internal static class KlamathDuntons
{
    internal const int Map = PrologueWorldMap.Downtown, Evening = 17926, Day = 18100, EveningRange = 5, DayRange = 4,
        Hour = 1600, AlarmVariable = 17, HostileGlobal = 204, AlarmList = 87, AlarmMessage = 600, AlarmColor = 2,
        TargetVariable = 5, DelayMin = 10, DelayMax = 15, RunMin = 1, RunMax = 2, StepMin = 1, StepMax = 3;

    /// <summary>checkarea / checktile: 1 within 5 hexes of 17926, else 2 within 4 of 18100, else 0.</summary>
    internal static int Area(int tile) =>
        FalloutGrid.Distance(tile, Evening) < EveningRange ? 1 : FalloutGrid.Distance(tile, Day) < DayRange ? 2 : 0;

    /// <summary>CE gameTimeGetHour: 100 * ((ticks / 600) / 60 % 24) + (ticks / 600) % 60.</summary>
    internal static int ClockHour(long ticks) { uint minutes = (uint)ticks / 600; return (int)(100 * (minutes / 60 % 24) + minutes % 60); }
}

public sealed partial class WorldSession
{
    // Each Dunton's pending idle timer (var 15); the timers themselves share the townsfolk's clock.
    private readonly HashSet<string> _duntonVariables = new(StringComparer.Ordinal);

    /// <summary>The Duntons of Downtown that run their day (pinned RPU program, living, drawn).</summary>
    private IEnumerable<(MapObject Source, IntProgram Program)> DowntownDuntons()
    {
        if (CurrentMap != KlamathDuntons.Map || ScriptProfile() is not { } profile) yield break;
        foreach (ScriptBinding binding in Current.Map.ScriptBindings)
        {
            if (binding.Program.Path != KlamathMerchants.DuntonProgram || profile.Program(binding.Program.Path) is not { } program
                || program.Source.Sha256 != binding.Program.Sha256 || program.Source.Sha256 != KlamathMerchants.RpuPrograms[KlamathMerchants.DuntonProgram].Sha256) continue;
            foreach (MapObject source in Current.Map.ObjectLayers.SelectMany(l => l.Objects).Where(o => o.Header.Sid == binding.Sid && o.Header.Pid >> 24 == 1))
            {
                MapObject npc = EffectiveObject(CurrentMap, source);
                if (HexNavigation.Valid(npc.Header.Tile) && (npc.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(CurrentMap, npc.Key))
                    yield return (source, program);
            }
        }
    }

    /// <summary>One call of a Dunton's critter_p_proc in Downtown (<see cref="KlamathDuntons"/>). True when it moved.</summary>
    private bool DuntonRound(MapObject dunton, IntProgram program, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        // if (GVAR 204 == 1 and obj_can_see_obj(self, dude)) attack: the merchants' hostility runs that fight.
        if (GlobalValue(KlamathDuntons.HostileGlobal) == 1) return false;
        int area = KlamathDuntons.Area(dunton.Header.Tile);
        if (area == 2 && ScriptVariable(IntVariableScope.Map, KlamathDuntons.AlarmVariable, CurrentMap) > 0 && CritterSeesDude(dunton))
        {
            _scriptMapVars[(CurrentMap, KlamathDuntons.AlarmVariable)] = 0;
            _scriptGlobals[KlamathDuntons.HostileGlobal] = 1;
            TempleRevision++;
            string text = ScriptProfile()!.Message(KlamathDuntons.AlarmList, KlamathDuntons.AlarmMessage);
            _townsfolkLines.Add((dunton.Key, text));
            _scriptFloats.Add(new(dunton.Key, text, KlamathDuntons.AlarmColor));
            return false;
        }
        // gettarget: by the hour, toward the area the Dunton is not in.
        int hour = KlamathDuntons.ClockHour(_gameTime);
        int anchor = hour < KlamathDuntons.Hour + 1 && area != 2 ? KlamathDuntons.Day : hour > KlamathDuntons.Hour && area != 1 ? KlamathDuntons.Evening : -1;
        if (anchor >= 0)
        {
            int target = OriginalPathfinder.TileInDirection(anchor, random.Between(0, 5), random.Between(KlamathDuntons.RunMin, KlamathDuntons.RunMax));
            if (LocalBlock(CurrentMap, dunton.Header.Sid)?.ToArray() is { Length: > KlamathDuntons.TargetVariable } locals)
            {
                locals[KlamathDuntons.TargetVariable] = target;
                _scriptLocals[(CurrentMap, dunton.Header.Sid)] = locals;
            }
            return target > 0 && WalkCritterTo(dunton, target, running: true, reserved);
        }
        if (_duntonVariables.Add(dunton.Key))
            _ambientTimers[dunton.Key] = random.Between(KlamathDuntons.DelayMin, KlamathDuntons.DelayMax) * PoisonRules.TicksPerSecond;
        return false;
    }

    /// <summary>A Dunton's timed_event_p_proc (fixed_param 0): a step of 1–3 hexes, walked only when it lands in an area.</summary>
    private bool DuntonStroll(MapObject dunton, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        _duntonVariables.Remove(dunton.Key);
        int target = OriginalPathfinder.TileInDirection(dunton.Header.Tile, random.Between(0, 5), random.Between(KlamathDuntons.StepMin, KlamathDuntons.StepMax));
        return KlamathDuntons.Area(target) != 0 && WalkCritterTo(dunton, target, running: false, reserved);
    }
}
