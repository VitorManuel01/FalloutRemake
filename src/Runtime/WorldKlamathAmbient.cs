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
/// girl (LVAR 4 == 2 or LVAR 5 == 1; the girls: GVAR 68, GVAR 603 or LVAR 0 == 1) and Yellow's attack (LVAR 5 == 2).
/// While those hold the critter is left where it is. Yellow's following once fed (LVAR 7 == 1, his Node002) is the
/// roll's else (<see cref="KlamathFollowers"/>).
/// Slice 24 adds:
/// <list type="bullet">
/// <item>kchild (@1104): the same roll as Yellow (random(0,100), random(6,21)) and a timer that counts down its rest
/// (var 11) and, while var 7 (1 at start) holds, runs 3..7 hexes off. Then, by the town's opinion of the dude (GVAR 48,
/// its absolute value under perk 39): below 6 the child keeps away, otherwise it tags along.
/// <list type="bullet">
/// <item>Wary: when the dude has moved (var 13) to within 2 hexes and the child sees him, it marks itself (var 8); the
/// next call it picks a tile random(0,5)/random(3,7) off and runs there only when that is farther from the dude; on
/// reaching it, Node901 floats (msgs 150..168).</item>
/// <item>Tagging along: within 5 hexes the child counts random(3,6) approaches (var 10); each time it is within 6 it
/// floats Node903 (msgs 190..223) once, and when the dude gets farther than 5 it runs next to him; at the last approach
/// it rests for 3 timers (var 11) and goes back to its runs.</item>
/// </list></item>
/// <item>kcjenny (@1976): if (map_var(16) == 1 and tile_distance(self, dude) &lt; 3) dialogue_system_enter; her talk
/// (@4734) clears MVAR 16 and opens Node001.. (Sally's Node018..020 set it).</item>
/// </list>
/// The script variables (fetch_global/store_global) live in the program, as CE's do, and start over with the map; they
/// are not saved. kchild has no pickpocketing (only pickup_p_proc, which marks LVAR 4 = 2 when the dude takes from it);
/// its push_p_proc (a push restarts the count) is not covered and its talk (Node901/Node902) runs as a dialogue.
/// kctrapr and the named townsfolk other than Jenny (only their fight or flight) are not covered.
/// </summary>
internal static class KlamathAmbient
{
    internal sealed record Rule(int RollMax, int DelayMin, int DelayMax, bool Strolls, bool Runs, string? Remark,
        int SignalVariable, int SignalDistance, string? SignalProcedure, Func<Func<int, int>, Func<int, int>, bool> Busy,
        bool SignalTalks = false, bool Child = false, int FollowVariable = -1, int FollowDistance = 0,
        int RollMin = 0, int Anchor = -1, int OnlyMap = -1, bool RollsWhilePending = false);

    internal const int StepsMin = 3, StepsMax = 7, RemarkDistance = 3, NoDistance = int.MaxValue, NoRoll = -1, TorrAnchor = 23893;
    // KLA-001 slice 32: zcgecko @554 random(0, 200), zclgecko @514 random(0, 2000).
    internal const int GeckoRoll = 200, LittleGeckoRoll = 2000;
    // kchild: its program variables (14, var 7 starting at 1), the town reputation and the perk that takes its absolute value.
    internal const int ChildVariables = 14, ChildStrolls = 7, ReputationGlobal = 48, ReputationPerk = 39, Liked = 6,
        WaryDistance = 2, NearDistance = 5, FollowMin = 3, FollowMax = 6, Rest = 3;

    private static bool Hurt(Func<int, int> local, Func<int, int> _) => local(4) == 2 || local(5) == 1;

    internal static readonly IReadOnlyDictionary<string, Rule> Rules = new Dictionary<string, Rule>(StringComparer.OrdinalIgnoreCase)
    {
        [KlamathTownsfolk.Citizen] = new(100, 17, 37, true, false, null, -1, 0, null, Hurt),
        // AI audit priority 8: kctorr @2946 (RPU, pinned in KlamathMerchants): else if (LVAR 10 == 0) if (cur_map_index == 9)
        // if (random(1,100) == 1 and var 9 == 0) { var 9 = 1; add_timer_event(self, game_ticks(random(17,37)), 5) };
        // timed_event_p_proc @8468 (fixed_param 5): walk to tile_num_in_direction(23893, random(0,5), random(3,7)); var 9 = 0.
        // Its earlier branches (MVAR 18, the caught thief LVAR 5 == 2, the Canyon escort LVAR 10 == 1) hold him.
        [KlamathMerchants.TorrProgram] = new(100, 17, 37, true, false, null, -1, 0, null, (local, _) => local(5) == 2 || local(10) != 0,
            RollMin: 1, Anchor: TorrAnchor, OnlyMap: PrologueWorldMap.Downtown, RollsWhilePending: true),
        // AI audit priority 5: fed (LVAR 7 == 1), the roll's else runs Yellow after the dude (KlamathFollowers).
        [KlamathTownsfolk.Yellow] = new(100, 6, 21, true, true, null, -1, 0, null, (local, _) => local(5) == 2,
            FollowVariable: KlamathFollowers.YellowFed, FollowDistance: KlamathFollowers.YellowFollowDistance),
        [KlamathTownsfolk.BarGirl] = new(200, 17, 37, false, false, "saysomething", 16, RemarkDistance, "rate_dude",
            (local, global) => global(68) == 1 || global(603) == 1 || local(0) == 1),
        [KlamathTownsfolk.BuckhornCustomer] = new(200, 17, 37, false, false, "saysomething", 6, NoDistance, "thanks", Hurt),
        [KlamathTownsfolk.GoldenGeckoCustomer] = new(200, 17, 37, false, false, "saysomething", 6, NoDistance, "thanks", Hurt),
        [KlamathTownsfolk.Child] = new(100, 6, 21, true, true, null, -1, 0, null, Hurt, Child: true),
        [KlamathTownsfolk.Jenny] = new(NoRoll, 0, 0, false, false, null, 16, RemarkDistance, null,
            (local, global) => global(68) == 1 || global(603) == 1 || local(5) == 1, SignalTalks: true),
    };
}

public sealed partial class WorldSession
{
    // Pending timers of the townsfolk (key → ticks left), like acvillgr's: not saved, so a reload drops a stroll or a
    // remark that had not happened; where the townsfolk stand is saved (survivors).
    private readonly Dictionary<string, int> _ambientTimers = new(StringComparer.Ordinal);
    private int _ambientMap = -1, _ambientProcTicks;
    private readonly List<(string Speaker, string Line)> _townsfolkLines = new();
    private readonly Dictionary<string, int[]> _childVariables = new(StringComparer.Ordinal);
    private string? _townsfolkTalkRequest;

    /// <summary>Lines the townsfolk floated on their own since the last call (the HUD log shows them).</summary>
    public string[] TakeTownsfolkLines() => TakeTownsfolkRemarks().Select(r => r.Line).ToArray();

    /// <summary>The same lines with the key of the critter that floated each one.</summary>
    public (string Speaker, string Line)[] TakeTownsfolkRemarks()
    {
        var lines = _townsfolkLines.ToArray();
        _townsfolkLines.Clear();
        return lines;
    }

    /// <summary>A townsperson's dialogue_system_enter (Jenny after Sally's talk): the key whose talk should open now. The
    /// townsfolk wait while it is pending.</summary>
    public string? TownsfolkTalkRequest => _townsfolkTalkRequest is { } key && _ambientMap == CurrentMap && !IsDefeated(CurrentMap, key) ? key : null;

    public string? TakeTownsfolkTalkRequest()
    {
        string? key = TownsfolkTalkRequest;
        _townsfolkTalkRequest = null;
        return key;
    }

    /// <summary>The townsfolk of the current map that run a covered routine (pinned copy, living, drawn).</summary>
    private IEnumerable<(MapObject Source, MapObject Npc, IntProgram Program, KlamathAmbient.Rule Rule)> AmbientTownsfolk()
    {
        if (ScriptProfile() is not { } profile) yield break;
        foreach (ScriptBinding binding in Current.Map.ScriptBindings)
        {
            if (!KlamathAmbient.Rules.TryGetValue(binding.Program.Path, out var rule) || rule.OnlyMap >= 0 && rule.OnlyMap != CurrentMap
                || profile.Program(binding.Program.Path) is not { } program || program.Source.Sha256 != binding.Program.Sha256) continue;
            foreach (MapObject source in Current.Map.ObjectLayers.SelectMany(l => l.Objects).Where(o => o.Header.Sid == binding.Sid && o.Header.Pid >> 24 == 1))
            {
                MapObject npc = EffectiveObject(CurrentMap, source);
                if (HexNavigation.Valid(npc.Header.Tile) && (npc.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(CurrentMap, npc.Key))
                    yield return (source, npc, program, rule);
            }
        }
    }

    /// <summary>
    /// Game time for the townsfolk's critter_p_proc and timed_event_p_proc (<see cref="KlamathAmbient"/>), out of combat
    /// and dialogue, at the cadence of <see cref="AdvanceVillageStrolls"/>. Returns the townsfolk that moved.
    /// </summary>
    private string[] AdvanceKlamathAmbient(int ticks, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        // The scripts of this stretch of time run first (the Duntons see MVAR 17), then trespass's timers fire.
        try
        {
            UpdateGrazingTorrAnger();
            AdvanceBrahminDung(ticks, random);
            string[] fled = ticks > 0 ? AdvanceGrazingDuntons(reserved) : Array.Empty<string>();
            string[] moved = AdvanceKlamathAmbientScripts(ticks, random, reserved);
            return fled.Length == 0 ? moved : moved.Concat(fled).Distinct(StringComparer.Ordinal).ToArray();
        }
        finally { AdvanceTrespassTimers(ticks); }
    }

    private string[] AdvanceKlamathAmbientScripts(int ticks, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        if (_ambientMap != CurrentMap)
        {
            _ambientTimers.Clear(); _childVariables.Clear(); _duntonVariables.Clear(); _townsfolkTalkRequest = null; _ambientProcTicks = 0; _ambientMap = CurrentMap;
        }
        if (InCombat || _talk != null || ticks <= 0 || _townsfolkTalkRequest != null || !PrologueWorldMap.KlamathMaps.Contains(CurrentMap))
            return Array.Empty<string>();
        var townsfolk = AmbientTownsfolk().ToArray();
        var geckos = AmbientGeckos().ToArray();
        var duntons = DowntownDuntons().ToArray();
        if (townsfolk.Length == 0 && geckos.Length == 0 && duntons.Length == 0 && (CurrentMap != KlamathCanyon.Map || CanyonTorr() == null)) return Array.Empty<string>();
        var moved = new List<string>();
        int scripts = Math.Max(1, Current.Map.ScriptBindings.Count(b => Current.Map.AllObjects.Any(o => o.Header.Sid == b.Sid && o.Header.Pid >> 24 == 1)));
        _ambientProcTicks += ticks * BackgroundTicksPerGameTick;
        int rounds = Math.Min(_ambientProcTicks / scripts, 600);
        _ambientProcTicks %= scripts;
        for (int round = 0; round < rounds; round++)
        {
            foreach (var (source, snapshot, program, rule) in townsfolk)
            {
                MapObject npc = rule.Child ? EffectiveObject(CurrentMap, source) : snapshot;
                int[] locals = LocalBlock(CurrentMap, npc.Header.Sid) ?? Array.Empty<int>();
                if (rule.Busy(i => locals.ElementAtOrDefault(i), GlobalValue)) continue;
                if (rule.Child)
                {
                    if (ChildRound(npc, program, random, reserved)) moved.Add(npc.Key);
                    continue;
                }
                if ((rule.SignalProcedure != null || rule.SignalTalks) && ScriptVariable(IntVariableScope.Map, rule.SignalVariable, CurrentMap) == 1)
                {
                    if (FalloutGrid.Distance(npc.Header.Tile, Location.Hex) < rule.SignalDistance)
                    {
                        // dialogue_system_enter: the talk opens once this script returns; every script waits for it.
                        if (rule.SignalTalks) { _townsfolkTalkRequest = npc.Key; return moved.Distinct().ToArray(); }
                        _scriptMapVars[(CurrentMap, rule.SignalVariable)] = 0;
                        TempleRevision++;
                        RunTownsfolkRemark(npc, program, rule.SignalProcedure!);
                    }
                    continue;
                }
                if (rule.RollsWhilePending && rule.RollMax != KlamathAmbient.NoRoll)
                {
                    // Both operands of the and are evaluated: the roll happens with the timer pending too.
                    if (random.Between(rule.RollMin, rule.RollMax) == 1 && !_ambientTimers.ContainsKey(npc.Key))
                        _ambientTimers[npc.Key] = random.Between(rule.DelayMin, rule.DelayMax) * PoisonRules.TicksPerSecond;
                }
                else if (rule.RollMax != KlamathAmbient.NoRoll && !_ambientTimers.ContainsKey(npc.Key) && random.Between(rule.RollMin, rule.RollMax) == 1)
                    _ambientTimers[npc.Key] = random.Between(rule.DelayMin, rule.DelayMax) * PoisonRules.TicksPerSecond;
                // kcyellow @1776: else if (LVAR 7 == 1 and tile_distance(self, dude) > 6) run to tile_num_in_direction(dude, random(0,5), 1).
                else if (rule.FollowVariable >= 0 && locals.ElementAtOrDefault(rule.FollowVariable) == 1)
                {
                    MapObject follower = EffectiveObject(CurrentMap, source);
                    if (follower.Header.Elevation == Location.Elevation
                        && FalloutGrid.Distance(follower.Header.Tile, Location.Hex) > rule.FollowDistance
                        && WalkCritterTo(follower, OriginalPathfinder.TileInDirection(Location.Hex, random.Between(0, 5), 1), running: true, reserved))
                        moved.Add(follower.Key);
                }
            }
            if (CanyonTorrRound(random, reserved) && CanyonTorr() is { } torr) moved.Add(torr.Key);
            foreach (var (dunton, program) in duntons)
                if (DuntonRound(EffectiveObject(CurrentMap, dunton), program, random, reserved)) moved.Add(dunton.Key);
            // KLA-001 slice 32: the caves' geckos (zcgecko / zclgecko critter_p_proc).
            foreach (var (source, rollMax) in geckos)
            {
                MapObject gecko = EffectiveObject(CurrentMap, source);
                if (IsDefeated(CurrentMap, gecko.Key) || CritterSeesDude(gecko)) continue;
                if (random.Between(0, rollMax) != 1) continue;
                int target = OriginalPathfinder.TileInDirection(gecko.Header.Tile, random.Between(0, 5), random.Between(KlamathAmbient.StepsMin, KlamathAmbient.StepsMax));
                if (WalkCritterTo(gecko, target, running: false, reserved)) moved.Add(gecko.Key);
            }
        }
        foreach (string key in _ambientTimers.Keys.ToArray())
        {
            if ((_ambientTimers[key] -= ticks) > 0) continue;
            _ambientTimers.Remove(key);
            if (duntons.FirstOrDefault(d => d.Source.Key == key) is { Source: not null } idle)
            {
                if (DuntonStroll(EffectiveObject(CurrentMap, idle.Source), random, reserved)) moved.Add(key);
                continue;
            }
            if (townsfolk.FirstOrDefault(t => t.Npc.Key == key) is not { Npc: not null } due) continue;
            var (source, snapshot, program, rule) = due;
            MapObject npc = rule.Child ? EffectiveObject(CurrentMap, source) : snapshot;
            if (rule.Child)
            {
                // timed_event_p_proc (fixed_param 1): if (var 11 > 0) var 11 -= 1; if (var 7) run off; var 3 (pending) = 0.
                int[] v = ChildVariables(npc.Key);
                if (v[11] > 0) v[11]--;
                if (v[KlamathAmbient.ChildStrolls] != 0)
                {
                    int target = OriginalPathfinder.TileInDirection(npc.Header.Tile, random.Between(0, 5), random.Between(KlamathAmbient.StepsMin, KlamathAmbient.StepsMax));
                    if (WalkCritterTo(npc, target, running: true, reserved)) moved.Add(key);
                }
                v[3] = 0;
            }
            else if (rule.Strolls)
            {
                int target = OriginalPathfinder.TileInDirection(rule.Anchor >= 0 ? rule.Anchor : npc.Header.Tile, random.Between(0, 5), random.Between(KlamathAmbient.StepsMin, KlamathAmbient.StepsMax));
                if (WalkCritterTo(npc, target, rule.Runs, reserved)) moved.Add(key);
            }
            else if (rule.Remark != null && FalloutGrid.Distance(Location.Hex, npc.Header.Tile) < KlamathAmbient.RemarkDistance)
                RunTownsfolkRemark(npc, program, rule.Remark);
        }
        return moved.Distinct().ToArray();
    }

    private int[] ChildVariables(string key)
    {
        if (!_childVariables.TryGetValue(key, out int[]? v))
        {
            _childVariables[key] = v = new int[KlamathAmbient.ChildVariables];
            v[KlamathAmbient.ChildStrolls] = 1;
        }
        return v;
    }

    /// <summary>One call of kchild's critter_p_proc past its flight (<see cref="KlamathAmbient"/>). True when it ran.</summary>
    private bool ChildRound(MapObject child, IntProgram program, ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        int[] v = ChildVariables(child.Key);
        // if (random(0,100) == 1 and var 3 == 0): both operands are evaluated.
        if (random.Between(0, 100) == 1 && v[3] == 0)
        {
            v[3] = 1;
            _ambientTimers[child.Key] = random.Between(6, 21) * PoisonRules.TicksPerSecond;
        }
        int reputation = GlobalValue(KlamathAmbient.ReputationGlobal);
        bool wary = Perks.Rank(KlamathAmbient.ReputationPerk) != 0 ? Math.Abs(reputation) < KlamathAmbient.Liked : reputation < KlamathAmbient.Liked;
        static int Distance(int a, int b) => FalloutGrid.Distance(a, b);
        if (wary)
        {
            v[4] = Location.Hex; v[5] = child.Header.Tile;
            if (v[8] == 0)
            {
                if (v[13] != v[4] && Distance(v[5], v[4]) < KlamathAmbient.WaryDistance && ChildSeesDude(child)) { v[7] = 0; v[8] = 1; v[13] = v[4]; }
                if (v[5] == v[9]) { v[9] = 0; RunTownsfolkRemark(child, program, "Node901"); }
                return false;
            }
            v[9] = OriginalPathfinder.TileInDirection(v[5], random.Between(0, 5), random.Between(KlamathAmbient.StepsMin, KlamathAmbient.StepsMax));
            if (Distance(v[9], v[4]) <= Distance(v[5], v[4])) return false;
            v[8] = 0; v[7] = 1;
            return WalkCritterTo(child, v[9], running: true, reserved);
        }
        if (v[11] < 1)
        {
            v[6] = Location.Hex; v[5] = child.Header.Tile;
            if (Distance(v[5], v[6]) < KlamathAmbient.NearDistance)
            {
                v[7] = 0;
                if (v[10] < 1) v[10] = random.Between(KlamathAmbient.FollowMin, KlamathAmbient.FollowMax);
            }
        }
        if (v[10] > 1)
        {
            if (Distance(v[5], v[6]) < KlamathAmbient.NearDistance + 1 && v[12] == 0) { v[12] = 1; v[10]--; RunTownsfolkRemark(child, program, "Node903"); }
            else if (Distance(v[5], v[6]) > KlamathAmbient.NearDistance)
            {
                v[12] = 0;
                v[9] = OriginalPathfinder.TileInDirection(v[6], random.Between(0, 5), 1);
                return WalkCritterTo(child, v[9], running: true, reserved);
            }
        }
        else if (v[10] == 1) { v[10] = 0; v[11] = KlamathAmbient.Rest; v[7] = 1; }
        return false;
    }

    /// <summary>obj_can_see_obj(self, dude) for a child on the dude's elevation (CE's perception cone and line).</summary>
    private bool ChildSeesDude(MapObject child) => CritterSeesDude(child);
    private bool CritterSeesDude(MapObject critter) => critter.Header.Elevation == Location.Elevation
        && Current.Map.Prototypes.FirstOrDefault(p => p.Pid == critter.Header.Pid) is { } prototype
        && CritterSight.Sees(critter, CritterSight.Perception(CritterPrototypeData.Read(prototype)), Location.Hex, Current.Doors.Navigation(Location.Elevation), Sneak);

    /// <summary>
    /// KLA-001 slice 32: the Toxic and Trapping Caves' geckos bound to the pinned RPU zcgecko / zclgecko. Their critter_p_proc
    /// attacks the dude they see (the encounter check opens that fight); otherwise random(0, 200) == 1 (zclgecko:
    /// random(0, 2000) == 1) walks them to tile_num_in_direction(tile, random(0, 5), random(3, 7)) (flag 0, walking).
    /// </summary>
    private IEnumerable<(MapObject Source, int RollMax)> AmbientGeckos()
    {
        if (!_areas.TryGetValue(CurrentMap, out WorldArea? area) || !KlamathGeckos.VerifiedMap(area.Map)) yield break;
        foreach (MapObject source in Current.Map.ObjectLayers.SelectMany(l => l.Objects))
        {
            var role = KlamathGeckos.Role(area.Map, source);
            if (role == KlamathGeckos.Script.Other) continue;
            MapObject gecko = EffectiveObject(CurrentMap, source);
            if (HexNavigation.Valid(gecko.Header.Tile) && (gecko.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(CurrentMap, gecko.Key))
                yield return (source, role == KlamathGeckos.Script.Gecko ? KlamathAmbient.GeckoRoll : KlamathAmbient.LittleGeckoRoll);
        }
    }

    /// <summary>A Klamath citizen or Yellow whose pinned copy strolls: a checkpoint may keep it where its walk ended.</summary>
    private bool AmbientWalker(int map, MapObject source) => PrologueWorldMap.KlamathMaps.Contains(map) && source.Header.Pid >> 24 == 1
        && _areas.TryGetValue(map, out WorldArea? area) && area.Map.ScriptBindings.FirstOrDefault(b => b.Sid == source.Header.Sid) is { } binding
        && KlamathAmbient.Rules.TryGetValue(binding.Program.Path, out var rule) && rule.Strolls
        && ScriptProfile()?.Program(binding.Program.Path)?.Source.Sha256 == binding.Program.Sha256;

    /// <summary>One of the townsfolk's float procedures, run by the audited interpreter; its float_msg lines go to the log
    /// and, as balloons, to <see cref="TakeScriptFloats"/>.</summary>
    private void RunTownsfolkRemark(MapObject npc, IntProgram program, string procedure)
    {
        var talk = new ScriptTalk(this, ScriptProfile()!, npc, program);
        talk.Machine.Start(procedure);
        if (talk.Machine.Stop != IntDialogueStop.Halted || talk.Commit() != null) return;
        ScriptTalkView view = talk.View();
        _townsfolkLines.AddRange(view.Lines.Select(line => (npc.Key, line)));
        QueueScriptFloats(npc.Key, view.Floats);
    }
}
