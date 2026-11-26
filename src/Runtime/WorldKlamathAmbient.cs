using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// KLA-001 slice 23: what Klamath's townsfolk do between talks, read from their pinned RPU copies (rpu.dat, the hashes in
/// <see cref="KlamathTownsfolk"/>), critter_p_proc and timed_event_p_proc:
/// <list type="bullet">
/// <item>kcitizen @1306 and kcyellow @1680: if (random(0,100) == 1 and pending == 0) { pending = 1;
/// add_timer_event(self, game_ticks(random(17,37)), 1) } (Yellow: random(6,21)); timed_event_p_proc (fixed_param 1)
/// moves to tile_num_in_direction(self tile, random(0,5), random(3,7)), the citizen walking (flag 0), Yellow running
/// (flag 1), then pending = 0.</item>
/// <item>kcbgirl @1340 / kcbhcust and kcggcust @1496: first if (map_var(16) == 1 and tile_distance(self, dude) &lt; 3)
/// { set_map_var(16, 0); rate_dude } (the customers: if (map_var(6) == 1) { set_map_var(6, 0); thanks }), else the
/// same roll with random(0,200) and random(17,37); the timer runs saysomething when the dude is within 3 hexes.</item>
/// </list>
/// Each critter_p_proc opens with a branch this subset does not run: the flight of a hurt citizen, customer or bath
/// girl (LVAR 4 == 2 or LVAR 5 == 1; the girls: GVAR 68, GVAR 603 or LVAR 0 == 1) and Yellow's attack (LVAR 5 == 2)
/// or his following (LVAR 7 == 1, which no audited script sets). While those hold the critter is left where it is.
/// kchild (following and pickpocketing), kctrapr and the named townsfolk (only their fight or flight) are not covered.
/// </summary>
internal static class KlamathAmbient
{
    internal sealed record Rule(int RollMax, int DelayMin, int DelayMax, bool Strolls, bool Runs, string? Remark,
        int SignalVariable, int SignalDistance, string? SignalProcedure, Func<Func<int, int>, Func<int, int>, bool> Busy);

    internal const int StepsMin = 3, StepsMax = 7, RemarkDistance = 3, NoDistance = int.MaxValue;

    private static bool Hurt(Func<int, int> local, Func<int, int> _) => local(4) == 2 || local(5) == 1;

    internal static readonly IReadOnlyDictionary<string, Rule> Rules = new Dictionary<string, Rule>(StringComparer.OrdinalIgnoreCase)
    {
        [KlamathTownsfolk.Citizen] = new(100, 17, 37, true, false, null, -1, 0, null, Hurt),
        [KlamathTownsfolk.Yellow] = new(100, 6, 21, true, true, null, -1, 0, null, (local, _) => local(5) == 2 || local(7) == 1),
        [KlamathTownsfolk.BarGirl] = new(200, 17, 37, false, false, "saysomething", 16, RemarkDistance, "rate_dude",
            (local, global) => global(68) == 1 || global(603) == 1 || local(0) == 1),
        [KlamathTownsfolk.BuckhornCustomer] = new(200, 17, 37, false, false, "saysomething", 6, NoDistance, "thanks", Hurt),
        [KlamathTownsfolk.GoldenGeckoCustomer] = new(200, 17, 37, false, false, "saysomething", 6, NoDistance, "thanks", Hurt),
    };
}

public sealed partial class WorldSession
{
    // Pending timers of the townsfolk (key → ticks left), like acvillgr's: not saved, so a reload drops a stroll or a
    // remark that had not happened; where the townsfolk stand is saved (survivors).
    private readonly Dictionary<string, int> _ambientTimers = new(StringComparer.Ordinal);
    private int _ambientMap = -1, _ambientProcTicks;
    private readonly List<string> _townsfolkLines = new();

    /// <summary>Lines the townsfolk floated on their own since the last call (the HUD log shows them).</summary>
    public string[] TakeTownsfolkLines()
    {
        string[] lines = _townsfolkLines.ToArray();
        _townsfolkLines.Clear();
        return lines;
    }

    /// <summary>The townsfolk of the current map that run a covered routine (pinned copy, living, drawn).</summary>
    private IEnumerable<(MapObject Npc, IntProgram Program, KlamathAmbient.Rule Rule)> AmbientTownsfolk()
    {
        if (ScriptProfile() is not { } profile) yield break;
        foreach (ScriptBinding binding in Current.Map.ScriptBindings)
        {
            if (!KlamathAmbient.Rules.TryGetValue(binding.Program.Path, out var rule)
                || profile.Program(binding.Program.Path) is not { } program || program.Source.Sha256 != binding.Program.Sha256) continue;
            foreach (MapObject source in Current.Map.ObjectLayers.SelectMany(l => l.Objects).Where(o => o.Header.Sid == binding.Sid && o.Header.Pid >> 24 == 1))
            {
                MapObject npc = EffectiveObject(CurrentMap, source);
                if (HexNavigation.Valid(npc.Header.Tile) && (npc.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(CurrentMap, npc.Key))
                    yield return (npc, program, rule);
            }
        }
    }

    /// <summary>
    /// Game time for the townsfolk's critter_p_proc and timed_event_p_proc (<see cref="KlamathAmbient"/>), out of combat
    /// and dialogue, at the cadence of <see cref="AdvanceVillageStrolls"/>. Returns the townsfolk that moved.
    /// </summary>
    private string[] AdvanceKlamathAmbient(int ticks, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        if (_ambientMap != CurrentMap) { _ambientTimers.Clear(); _ambientProcTicks = 0; _ambientMap = CurrentMap; }
        if (InCombat || _talk != null || ticks <= 0 || !PrologueWorldMap.KlamathMaps.Contains(CurrentMap)) return Array.Empty<string>();
        var townsfolk = AmbientTownsfolk().ToArray();
        if (townsfolk.Length == 0) return Array.Empty<string>();
        var moved = new List<string>();
        int scripts = Math.Max(1, Current.Map.ScriptBindings.Count(b => Current.Map.AllObjects.Any(o => o.Header.Sid == b.Sid && o.Header.Pid >> 24 == 1)));
        _ambientProcTicks += ticks * BackgroundTicksPerGameTick;
        int rounds = Math.Min(_ambientProcTicks / scripts, 600);
        _ambientProcTicks %= scripts;
        for (int round = 0; round < rounds; round++)
            foreach (var (npc, program, rule) in townsfolk)
            {
                int[] locals = LocalBlock(CurrentMap, npc.Header.Sid) ?? Array.Empty<int>();
                if (rule.Busy(i => locals.ElementAtOrDefault(i), GlobalValue)) continue;
                if (rule.SignalProcedure != null && ScriptVariable(IntVariableScope.Map, rule.SignalVariable, CurrentMap) == 1)
                {
                    if (FalloutGrid.Distance(npc.Header.Tile, Location.Hex) < rule.SignalDistance)
                    {
                        _scriptMapVars[(CurrentMap, rule.SignalVariable)] = 0;
                        TempleRevision++;
                        RunTownsfolkRemark(npc, program, rule.SignalProcedure);
                    }
                    continue;
                }
                if (!_ambientTimers.ContainsKey(npc.Key) && random.Between(0, rule.RollMax) == 1)
                    _ambientTimers[npc.Key] = random.Between(rule.DelayMin, rule.DelayMax) * PoisonRules.TicksPerSecond;
            }
        foreach (string key in _ambientTimers.Keys.ToArray())
        {
            if ((_ambientTimers[key] -= ticks) > 0) continue;
            _ambientTimers.Remove(key);
            if (townsfolk.FirstOrDefault(t => t.Npc.Key == key) is not { Npc: not null } due) continue;
            var (npc, program, rule) = due;
            if (rule.Strolls)
            {
                int target = OriginalPathfinder.TileInDirection(npc.Header.Tile, random.Between(0, 5), random.Between(KlamathAmbient.StepsMin, KlamathAmbient.StepsMax));
                if (WalkCritterTo(npc, target, rule.Runs, reserved)) moved.Add(key);
            }
            else if (rule.Remark != null && FalloutGrid.Distance(Location.Hex, npc.Header.Tile) < KlamathAmbient.RemarkDistance)
                RunTownsfolkRemark(npc, program, rule.Remark);
        }
        return moved.ToArray();
    }

    /// <summary>A Klamath citizen or Yellow whose pinned copy strolls: a checkpoint may keep it where its walk ended.</summary>
    private bool AmbientWalker(int map, MapObject source) => PrologueWorldMap.KlamathMaps.Contains(map) && source.Header.Pid >> 24 == 1
        && _areas.TryGetValue(map, out WorldArea? area) && area.Map.ScriptBindings.FirstOrDefault(b => b.Sid == source.Header.Sid) is { } binding
        && KlamathAmbient.Rules.TryGetValue(binding.Program.Path, out var rule) && rule.Strolls
        && ScriptProfile()?.Program(binding.Program.Path)?.Source.Sha256 == binding.Program.Sha256;

    /// <summary>One of the townsfolk's float procedures, run by the audited interpreter; its float_msg lines go to the log.</summary>
    private void RunTownsfolkRemark(MapObject npc, IntProgram program, string procedure)
    {
        var talk = new ScriptTalk(this, ScriptProfile()!, npc, program);
        talk.Machine.Start(procedure);
        if (talk.Machine.Stop != IntDialogueStop.Halted || talk.Commit() != null) return;
        _townsfolkLines.AddRange(talk.View().Lines);
    }
}
