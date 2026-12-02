using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// AI audit priority 5: Klamath critters that follow the dude on their own map, from their pinned RPU copies.
/// <list type="bullet">
/// <item>kctorr (<see cref="KlamathMerchants.RpuPrograms"/>) on the Canyon (map 48). set_critter (@8986, run by
/// map_enter_p_proc, which CE also runs on a load) shows him there only while GVAR 391 (QUEST_RESCUE_TORR) == 1, which
/// Maida's Node991 and Ardin's Node950 write, and then sets MVAR 4 = 1; otherwise set_obj_visibility(self, 1) hides him.
/// His Canyon talk is Node002/Node003 → Node940 (LVAR 10 = 1). critter_p_proc (@2500), past its attack branch (LVAR 5 == 2
/// and he sees the dude): while LVAR 10 == 1, if tile_distance(dude tile, 19450) &lt; 14 he runs leave_player (@9350:
/// float 600, GVAR 71 = 0, GVAR 391 = 2, LVAR 10 = 0, 200 XP, +5 Klamath reputation, +50 karma), else when he stands more
/// than 5 hexes off he runs (flag 1) to tile_num_in_direction(dude tile, random(0,5), 1).</item>
/// <item>kcyellow (<see cref="KlamathTownsfolk.Yellow"/>): Node920 takes a dried meat (PID 284) and calls Node002
/// (@6964: LVAR 7 = 1, +3 reputation, critter_add_trait(self, 1, 6, 0), a gift for the dude). While LVAR 7 == 1 and the
/// stroll roll did not fire, critter_p_proc (@1798) runs him to tile_num_in_direction(dude tile, random(0,5), 1) when he
/// stands more than 6 hexes off. The team 0 lasts the visit: his map_enter_p_proc writes team 51 back on every entry and
/// load.</item>
/// </list>
/// Both run at the townsfolk's critter_p_proc cadence (<see cref="WorldSession"/> AdvanceKlamathAmbient) and stand where the
/// run ends as saved survivors. On team 0 Yellow fights beside the dude (<see cref="WorldSession"/> YellowCombatant): CE's
/// _combatai_notify_friends engages a teammate who perceives the dude, and _combatai_want_to_join takes him in. Not
/// covered: Torr's first branch (LVAR 5 == 0, MVAR 18 &gt; 0: Node021 and LVAR 5 = 2; no Canyon script writes MVAR 18) and
/// following across maps (neither script does).
/// </summary>
internal static class KlamathFollowers
{
    internal const string TorrProgram = "scripts/kctorr.int";
    internal const int RescueQuest = 391, RescueAsked = 1, RescueDone = 2;
    internal const int TorrCaught = 5, TorrEscorting = 10, TorrPresent = 4;
    internal const int TorrHomeHex = 19450, TorrHomeDistance = 14, TorrFollowDistance = 5;
    internal const int YellowFed = 7, YellowFollowDistance = 6;
    // The RPU kcyellow (rpu.dat, 7896 bytes) whose Node002 and critter_p_proc this reads.
    internal const string YellowHash = "51A98E68CE04A7797FFE38EE8985262370DCA54B9432A68965E2A06C7B37639C";

    internal static bool IsVerifiedYellow(IntProgram program) => program.Source.Path == KlamathTownsfolk.Yellow
        && program.Source.Sha256 == YellowHash;
}

public sealed partial class WorldSession
{
    // set_critter's verdict at this entry or load (map_enter_p_proc); leave_player's GVAR 391 = 2 does not hide him until
    // the next one.
    private bool _canyonTorrShown;
    // Yellow's critter_add_trait team 0 (Node002) for this visit of Downtown.
    private string? _yellowTeamZero;

    // The Canyon area and the Torr found on it (the area is loaded once; the projection asks on every object).
    private WorldArea? _canyonTorrArea;
    private MapObject? _canyonTorr;

    /// <summary>The verified RPU Torr bound on the verified Canyon MAP.</summary>
    private MapObject? CanyonTorr()
    {
        if (!_areas.TryGetValue(KlamathCanyon.Map, out WorldArea? area)) return null;
        if (ReferenceEquals(area, _canyonTorrArea)) return _canyonTorr;
        _canyonTorrArea = area;
        _canyonTorr = null;
        if (!KlamathCanyon.VerifiedMap(area.Map) || ScriptProfile()?.Program(KlamathFollowers.TorrProgram) is not { } program
            || program.Source.Sha256 != KlamathMerchants.RpuPrograms[KlamathFollowers.TorrProgram].Sha256) return null;
        var sids = area.Map.ScriptBindings.Where(b => b.Program.Path == KlamathFollowers.TorrProgram && b.Program.Sha256 == program.Source.Sha256)
            .Select(b => b.Sid).ToHashSet();
        return _canyonTorr = area.Map.ObjectLayers.SelectMany(l => l.Objects).FirstOrDefault(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid));
    }

    private bool IsCanyonTorr(int map, MapObject actor) => map == KlamathCanyon.Map && actor.Header.Pid >> 24 == 1
        && CanyonTorr()?.Key == actor.Key;

    private bool CanyonTorrShown => CurrentMap == KlamathCanyon.Map ? _canyonTorrShown
        : GlobalValue(KlamathFollowers.RescueQuest) == KlamathFollowers.RescueAsked;

    /// <summary>A living Canyon Torr that set_critter hid (GVAR 391 was not 1 at the entry): no talk, sight or fight.</summary>
    private bool CanyonTorrHidden(int map, MapObject actor) => IsCanyonTorr(map, actor) && !CanyonTorrShown && !IsDefeated(map, actor.Key);

    private bool IsYellowOnDudeTeam(int map, MapObject actor) => _yellowTeamZero == actor.Key && map == CurrentMap
        && map == PrologueWorldMap.Downtown;

    private MapObject ProjectKlamathFollower(int map, MapObject source)
    {
        if (CanyonTorrHidden(map, source))
            return source with { Header = source.Header with { Flags = source.Header.Flags | HexNavigation.Hidden } };
        if (IsYellowOnDudeTeam(map, source))
            return source with { State = new Dictionary<string, int>(source.State) { ["team"] = 0 } };
        return source;
    }

    /// <summary>map_enter_p_proc of the followers (also on a load): Yellow's team 51 again and Torr's set_critter on the Canyon.</summary>
    private void EnterKlamathFollowers()
    {
        _yellowTeamZero = null;
        _canyonTorrShown = GlobalValue(KlamathFollowers.RescueQuest) == KlamathFollowers.RescueAsked;
        if (CurrentMap != KlamathCanyon.Map || !_canyonTorrShown || CanyonTorr() == null) return;
        if (ScriptVariable(IntVariableScope.Map, KlamathFollowers.TorrPresent, CurrentMap) == 1) return;
        _scriptMapVars[(CurrentMap, KlamathFollowers.TorrPresent)] = 1;
        TempleRevision++;
    }

    /// <summary>
    /// Yellow on the dude's team (Node002) in a fight on his elevation, on team 0 with his script's packet: within his
    /// perception of the dude he engages at once (CE _combatai_notify_friends) and plays his own turns; otherwise he waits
    /// out of the fight and joins at a round's sequence once he perceives the dude (<see cref="JoinYellowAtRound"/>).
    /// </summary>
    private CombatantState? YellowCombatant(ISet<int> occupied)
    {
        if (_yellowTeamZero is not { } key || CurrentMap != PrologueWorldMap.Downtown || IsDefeated(CurrentMap, key)
            || Current.Map.AllObjects.FirstOrDefault(o => o.Key == key) is not { } source) return null;
        MapObject yellow = EffectiveObject(CurrentMap, source);
        if (yellow.Header.Elevation != Location.Elevation || !HexNavigation.Valid(yellow.Header.Tile) || occupied.Contains(yellow.Header.Tile)
            || (yellow.Header.Flags & HexNavigation.Hidden) != 0
            || Current.Map.Prototypes.FirstOrDefault(p => p.Pid == yellow.Header.Pid) is not { } prototype) return null;
        var data = CritterPrototypeData.Read(prototype);
        bool perceives = CritterSight.WithinPerception(yellow.Header.Tile, yellow.Header.Rotation, (yellow.Header.Flags & HexNavigation.Multihex) != 0,
            CritterSight.Perception(data), Location.Hex, inCombat: true, Sneak);
        occupied.Add(yellow.Header.Tile);
        AiPacket? packet = TownsfolkRule(CurrentMap, source) is { Rule: var rule } ? Packet(rule.Packet) : CritterPacket(yellow, null);
        CombatantState ally = CombatantState.FromEscort(yellow, data, $"PID {yellow.Header.Pid:X8}", yellow.Header.Tile, yellow.Header.Elevation, packet);
        ally.Engaging = perceives;
        ally.Passive = !perceives;
        if (_survivors.TryGetValue((CurrentMap, key), out SurvivingCritter? hurt)) ally.SetConditions(hurt.Crippled);
        return ally;
    }

    /// <summary>
    /// _combat_add_noncoms: _combatai_notify_friends(dude) engages a teammate out of the fight who perceives the dude, and
    /// _combatai_want_to_join takes him in.
    /// </summary>
    private void JoinYellowAtRound(CombatantState actor)
    {
        if (!actor.Passive || actor.Team != 0 || !IsYellowAlly(CurrentMap, actor.Id)
            || _activeFight?.Combatants.FirstOrDefault(c => c.IsPlayer && c.Alive) is not { } dude
            || !CritterSight.WithinPerception(actor.Hex, actor.Rotation, false, actor.Perception, dude.Hex, inCombat: true, Sneak)) return;
        actor.Passive = false;
        actor.Engaging = true;
    }

    /// <summary>Yellow fights for the dude this visit: the commit keeps him as it keeps Smiley (standing or fallen).</summary>
    private bool IsYellowAlly(int map, string key) => _yellowTeamZero == key && map == CurrentMap && map == PrologueWorldMap.Downtown;

    /// <summary>Yellow's Node002 put him on the dude's team (critter_add_trait OBJECT_TEAM_NUM 0).</summary>
    private void JoinYellowToDudeTeam(MapObject yellow)
    {
        if (CurrentMap == PrologueWorldMap.Downtown) _yellowTeamZero = yellow.Key;
    }


    /// <summary>
    /// One call of Torr's critter_p_proc on the Canyon past its first branch (<see cref="KlamathFollowers"/>). True when he
    /// ran after the dude.
    /// </summary>
    private bool CanyonTorrRound(ICombatRandom random, IReadOnlyCollection<int>? reserved)
    {
        if (CurrentMap != KlamathCanyon.Map || CanyonTorr() is not { } source || IsDefeated(CurrentMap, source.Key)) return false;
        MapObject torr = EffectiveObject(CurrentMap, source);
        if ((torr.Header.Flags & HexNavigation.Hidden) != 0 || !HexNavigation.Valid(torr.Header.Tile)) return false;
        int[] locals = LocalBlock(CurrentMap, torr.Header.Sid) ?? Array.Empty<int>();
        // if (LVAR 5 == 2 and obj_can_see_obj(self, dude)) attack: the hostility check opens that fight.
        if (locals.ElementAtOrDefault(KlamathFollowers.TorrCaught) == 2 && CritterSeesDude(torr)) return false;
        if (locals.ElementAtOrDefault(KlamathFollowers.TorrEscorting) != 1) return false;
        if (FalloutGrid.Distance(Location.Hex, KlamathFollowers.TorrHomeHex) < KlamathFollowers.TorrHomeDistance)
        {
            RunTownsfolkRemark(torr, ScriptProfile()!.Program(KlamathFollowers.TorrProgram)!, "leave_player");
            return false;
        }
        if (torr.Header.Elevation != Location.Elevation
            || FalloutGrid.Distance(torr.Header.Tile, Location.Hex) <= KlamathFollowers.TorrFollowDistance) return false;
        int target = OriginalPathfinder.TileInDirection(Location.Hex, random.Between(0, 5), 1);
        return WalkCritterTo(torr, target, running: true, reserved);
    }
}
