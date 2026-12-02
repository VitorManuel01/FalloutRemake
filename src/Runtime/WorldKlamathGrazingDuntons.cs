using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// AI audit: the Duntons' critter_p_proc on the Grazing, from their pinned RPU kcdunton.int (<see cref="KlamathMerchants"/>):
/// <list type="bullet">
/// <item>@5220, out of map 9 (after GVAR 204's attack, which the merchants' hostility runs): when GVAR 76 (RUSTLE_FAIL) or
/// GVAR 75 (RUSTLE_FAIL_VIOLENT) is 1, or MVAR 5 (Scorps_Killed) &gt;= MVAR 19 (Total_Scorps) with GVAR 77 (RUSTLE_SUCCESS)
/// not 1, GVAR 184 (RUSTLE_OVER) = 1; then with MVAR 3 (Duntons_Off_Map) 0 and the Dunton not busy, it runs (flag 1) to
/// 13915 and add_timer_event(self, game_ticks(2), 1).</item>
/// <item>timed_event_p_proc fixed_param 1 → scamper (@12800): with MVAR 3 0, rustle_status, gfade_out, (GVAR 184 on map 14)
/// reg_anim_clear and move_to(self, 0, 0), MVAR 3 = 1, should_i_be_here (var 16 is 0 once GVAR 184 is 1: the Dunton is
/// hidden), gfade_in; with MVAR 3 set, rustle_status and should_i_be_here only (hidden as well).</item>
/// </list>
/// The remake queues one run and one timer per Dunton (CE re-registers them on every idle critter_p_proc; the first timer
/// scampers). The pending timer is not saved: after a load, kcdunton's map_enter_p_proc has already hidden the brothers
/// (rustle_status sees GVAR 184), which is what the projection shows.
/// </summary>
internal static class KlamathGrazingDuntons
{
    internal const int RustleFailViolent = 75, RustleFail = 76, RustleSuccess = 77, RustleOver = KlamathGrazing.RustlersLeaving;
    internal const int OffMap = 3, Exit = 13915, ScamperTicks = 2 * PoisonRules.TicksPerSecond;
}

public sealed partial class WorldSession
{
    // Each fleeing Dunton's pending fixed_param 1 timer (due tick), for the Grazing instance only.
    private readonly Dictionary<string, long> _grazingDuntonScampers = new(StringComparer.Ordinal);

    private bool GrazingDuntonScampering(string key) => _grazingDuntonScampers.ContainsKey(key);

    /// <summary>The Duntons drawn on the Grazing: verified kcdunton, living, not hidden.</summary>
    private IEnumerable<MapObject> GrazingDuntons() => CurrentMap != KlamathGrazing.Map ? Enumerable.Empty<MapObject>()
        : Current.Map.AllObjects.Where(o => GrazingActor(CurrentMap, o) == KlamathGrazing.Actor.Dunton && !IsDefeated(CurrentMap, o.Key))
            .Select(o => EffectiveObject(CurrentMap, o))
            .Where(o => HexNavigation.Valid(o.Header.Tile) && (o.Header.Flags & HexNavigation.Hidden) == 0);

    /// <summary>The Grazing Duntons' critter_p_proc and scamper (<see cref="KlamathGrazingDuntons"/>). Returns those that ran.</summary>
    private string[] AdvanceGrazingDuntons(IReadOnlyCollection<int>? reserved)
    {
        if (CurrentMap != KlamathGrazing.Map) { _grazingDuntonScampers.Clear(); return Array.Empty<string>(); }
        if (InCombat || _talk != null) return Array.Empty<string>();
        var moved = new List<string>();
        foreach (MapObject dunton in GrazingDuntons().ToArray())
        {
            if (GrazingDuntonScampering(dunton.Key)) continue;
            // if (GVAR 204 == 1 and obj_can_see_obj(self, dude)) attack: the merchants' hostility runs that fight.
            if (GlobalValue(KlamathDuntons.HostileGlobal) == 1 && CritterSeesDude(dunton)) continue;
            if (!(GlobalValue(KlamathGrazingDuntons.RustleFail) == 1 || GlobalValue(KlamathGrazingDuntons.RustleFailViolent) == 1
                || GrazingVariable(KlamathGrazing.ScorpionsKilled) >= GrazingVariable(KlamathGrazing.ScorpionTotal)
                    && GlobalValue(KlamathGrazingDuntons.RustleSuccess) != 1)) continue;
            _scriptGlobals[KlamathGrazingDuntons.RustleOver] = 1;
            TempleRevision++;
            if (GrazingVariable(KlamathGrazingDuntons.OffMap) != 0) continue;
            if (WalkCritterTo(dunton, KlamathGrazingDuntons.Exit, running: true, reserved)) moved.Add(dunton.Key);
            _grazingDuntonScampers[dunton.Key] = GameTime + KlamathGrazingDuntons.ScamperTicks;
        }
        foreach (var (key, due) in _grazingDuntonScampers.ToArray())
        {
            if (due > GameTime) continue;
            // scamper: the first one moves its brother's map flag; either way should_i_be_here hides the Dunton.
            _grazingDuntonScampers.Remove(key);
            _scriptMapVars[(CurrentMap, KlamathGrazingDuntons.OffMap)] = 1;
            _critterRuns.Remove((CurrentMap, key));
            moved.Add(key);
            TempleRevision++;
        }
        return moved.ToArray();
    }
}
