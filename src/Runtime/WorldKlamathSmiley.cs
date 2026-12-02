using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

internal static class KlamathSmiley
{
    internal const string Program = "scripts/kcsmiley.int";
    internal const string ProgramHash = "7A2A45D3D91CEE9DB59DAACC3C84384B5F284301B06BD706BC48A6DA514F75FF";
    internal const int ProgramSize = 12060, LocalCount = 18;
    internal const int Pid = 0x0100005F, CaveSid = 0x04000002, TownSid = 0x04FFFFFE;
    internal const string TownKey = "script:kladwtwn:smiley";
    internal const int Status = 197, Following = 10, Rescued = 2, InTown = 3, Dead = 4;
    /// <summary>GVAR 205: the dude hurt Smiley (damage_p_proc); combat_p_proc then no longer puts him on the dude's team.</summary>
    internal const int HurtByDude = 205;
    /// <summary>map_enter_p_proc: critter_add_trait team 43 and AI packet 24; combat_p_proc: team 0 within 7 hexes of the dude.</summary>
    internal const int Team = 43, Packet = 24, JoinDistance = 7;
    internal const int RescueHex = 18335, RescueDistance = 7, FollowDistance = 5, TownHex = 23686;
    internal const string CaveHash = "233118CB446DB13340ED3C421EE908FE6E639CF5985A5ED682C606F99C795D5C";
    internal const string DowntownProgramHash = "5A27DC451C7AA62E6F295E579472BD4ADB951C16E5A912B085E912B8E168835C";
}

public sealed partial class WorldSession
{
    private ActorLocation? _smileyPosition;
    private bool _smileySkinning;
    private readonly List<string> _smileyLines = new();

    public ActorLocation? SmileyEscort => SmileyRescued || SmileyDead ? null : _smileyPosition;
    public bool SmileyDead => GlobalValue(KlamathSmiley.Status) == KlamathSmiley.Dead;

    /// <summary>The cave Smiley fighting as the dude's escort (or lying where that fight left him).</summary>
    public bool IsSmileyCombatant(int map, string key) => map == PrologueWorldMap.ToxicCaves && _smileyPosition != null
        && SmileyCaveActor()?.Key == key;

    private IntProgram? SmileyProgram(int map, MapObject critter) => IsCaveSmiley(map, critter) && _smileyPosition != null
        ? ScriptProfile()?.Program(KlamathSmiley.Program) : null;

    /// <summary>
    /// The escort in the dude's fight (CE puts every critter of the elevation in it): map_enter_p_proc's team 43 and AI
    /// packet 24, and combat_p_proc's team 0 on map 12 while he is not rescued (GVAR 197 &lt; 2), the dude never hurt him
    /// (GVAR 205 == 0) and he stands within 7 hexes. On team 0 he plays his own turns; on 43 he stands passive until hit.
    /// The team is taken when the fight opens and again at each of his turns (<see cref="RunSmileyCombatTurn"/>).
    /// </summary>
    private CombatantState? SmileyCombatant(ISet<int> occupied)
    {
        if (CurrentMap != PrologueWorldMap.ToxicCaves || SmileyEscort is not { } position || position.Elevation != Location.Elevation
            || SmileyCaveActor() is not { } source || IsDefeated(CurrentMap, source.Key) || occupied.Contains(position.Hex)
            || Current.Map.Prototypes.FirstOrDefault(p => p.Pid == source.Header.Pid) is not { } prototype) return null;
        occupied.Add(position.Hex);
        var actual = EffectiveObject(CurrentMap, source);
        var data = CritterPrototypeData.Read(prototype);
        string name = $"PID {source.Header.Pid:X8}";
        bool joins = GlobalValue(KlamathSmiley.Status) < KlamathSmiley.Rescued && GlobalValue(KlamathSmiley.HurtByDude) == 0
            && FalloutGrid.Distance(position.Hex, Location.Hex) < KlamathSmiley.JoinDistance;
        CombatantState smiley = joins
            ? CombatantState.FromEscort(actual, data, name, position.Hex, position.Elevation, Packet(KlamathSmiley.Packet))
            : CombatantState.FromMapCritter(actual with { State = new Dictionary<string, int>(actual.State) { ["team"] = KlamathSmiley.Team } },
                data, name, ai: Packet(KlamathSmiley.Packet));
        smiley.Rotation = position.Rotation;
        smiley.Passive = !joins;
        if (_survivors.TryGetValue((CurrentMap, source.Key), out SurvivingCritter? hurt)) smiley.SetConditions(hurt.Crippled);
        return smiley;
    }

    /// <summary>
    /// kcsmiley combat_p_proc (RPU @7612), run at the start of his turns and, while he stands out of the fight, at each round's
    /// _combatai_want_to_join (CE runs it then too): on map 12, not rescued (GVAR 197 &lt; 2),
    /// never hurt by the dude (GVAR 205 == 0, nor in this fight) and within 7 hexes of him, critter_add_trait puts him on
    /// team 0, so a Smiley who stood apart when the fight opened joins the dude once he comes near.
    /// </summary>
    private void RunSmileyCombatTurn(CombatantState actor)
    {
        if (CurrentMap != PrologueWorldMap.ToxicCaves || actor.Team == 0 || !IsSmileyCombatant(CurrentMap, actor.Id)
            || _activeFight?.Combatants.FirstOrDefault(c => c.IsPlayer && c.Alive) is not { } dude || actor.WhoHitMe == dude.Id
            || GlobalValue(KlamathSmiley.Status) >= KlamathSmiley.Rescued || GlobalValue(KlamathSmiley.HurtByDude) != 0
            || FalloutGrid.Distance(actor.Hex, dude.Hex) >= KlamathSmiley.JoinDistance) return;
        actor.Team = 0;
        actor.Passive = false;
        actor.Engaging = true;
    }

    /// <summary>The escort after a fight: he walks on from where he stood, or lies there (his destroy_p_proc set GVAR 197 = 4).</summary>
    private void SettleSmileyAfterCombat(IEnumerable<DefeatedCritter> dead, IEnumerable<SurvivingCritter> standing)
    {
        if (CurrentMap != PrologueWorldMap.ToxicCaves || SmileyCaveActor() is not { } source) return;
        var end = standing.FirstOrDefault(s => s.Key == source.Key) is { } alive ? (alive.Elevation, alive.Hex, alive.Rotation)
            : dead.FirstOrDefault(d => d.Key == source.Key) is { } fallen ? (fallen.Elevation, fallen.Hex, _smileyPosition?.Rotation ?? 0) : default((int, int, int)?);
        if (end is not var (elevation, hex, rotation)) return;
        _smileyPosition = new(PrologueWorldMap.ToxicCaves, elevation, hex, rotation);
        TempleRevision++;
    }

    /// <summary>Smiley's saved survivor row stands where the escort is (it moves with him).</summary>
    private void MoveSmileySurvivor(ActorLocation position)
    {
        if (SmileyCaveActor() is { } source && _survivors.TryGetValue((PrologueWorldMap.ToxicCaves, source.Key), out var hurt))
            _survivors[(PrologueWorldMap.ToxicCaves, source.Key)] = hurt with { Elevation = position.Elevation, Hex = position.Hex, Rotation = position.Rotation };
    }
    public bool SmileyRescued => GlobalValue(KlamathSmiley.Status) is KlamathSmiley.Rescued or KlamathSmiley.InTown;

    public string[] TakeSmileyLines()
    {
        string[] lines = _smileyLines.ToArray();
        _smileyLines.Clear();
        return lines;
    }

    private MapObject? SmileyCaveActor()
    {
        if (!_areas.TryGetValue(PrologueWorldMap.ToxicCaves, out var area)
            || area.Map.Source.Sha256 != KlamathSmiley.CaveHash
            || ScriptProfile()?.Program(KlamathSmiley.Program)?.Source.Sha256 != KlamathSmiley.ProgramHash) return null;
        return area.Map.AllObjects.FirstOrDefault(o => o.Header is { Pid: KlamathSmiley.Pid, Sid: KlamathSmiley.CaveSid });
    }

    public MapObject? SmileyTownActor(int map)
    {
        if (map != PrologueWorldMap.Downtown || GlobalValue(KlamathSmiley.Status) != KlamathSmiley.InTown
            || !_areas.TryGetValue(map, out var town) || town.Map.MapProgram?.Sha256 != KlamathSmiley.DowntownProgramHash
            || SmileyCaveActor() is not { } source) return null;
        return source with
        {
            Key = KlamathSmiley.TownKey,
            ContainerElevation = 0,
            Header = source.Header with { Sid = KlamathSmiley.TownSid, Tile = KlamathSmiley.TownHex, Elevation = 0, Rotation = 0 },
        };
    }

    private bool IsCaveSmiley(int map, MapObject actor) => map == PrologueWorldMap.ToxicCaves
        && actor.Header is { Pid: KlamathSmiley.Pid, Sid: KlamathSmiley.CaveSid } && SmileyCaveActor()?.Key == actor.Key;

    private MapObject ProjectSmiley(int map, MapObject source)
    {
        if (!IsCaveSmiley(map, source)) return source;
        if (_smileyPosition is { } position)
            return source with { Header = source.Header with { Tile = position.Hex, Elevation = position.Elevation, Rotation = position.Rotation } };
        return SmileyRescued ? source with { Header = source.Header with { Flags = source.Header.Flags | HexNavigation.Hidden } } : source;
    }

    /// <summary>The temporary escort uses the original cave actor and stays outside the party roster.</summary>
    public MapObject? WalkingEscortActor(string key) => CurrentMap == PrologueWorldMap.ToxicCaves && _smileyPosition != null
        && SmileyCaveActor() is { } source && source.Key == key ? ProjectSmiley(CurrentMap, source) : null;

    private void BeginSmileyEscort(MapObject npc)
    {
        _smileyPosition ??= new(PrologueWorldMap.ToxicCaves, npc.Header.Elevation, npc.Header.Tile, npc.Header.Rotation);
    }

    private void StepSmiley(ActorLocation player, IEnumerable<int> routeAhead)
    {
        if (CurrentMap != PrologueWorldMap.ToxicCaves || player.Map != CurrentMap || InCombat || HitPoints <= 0
            || SmileyEscort is not { } position || SmileyCaveActor() is not { } source || IsDefeated(CurrentMap, source.Key)) return;
        try { StepSmileyCore(player, routeAhead, position, source); }
        finally { if (_smileyPosition is { } moved) MoveSmileySurvivor(moved); }
    }

    private void StepSmileyCore(ActorLocation player, IEnumerable<int> routeAhead, ActorLocation position, MapObject source)
    {
        if (CompleteSmileyAtExit(source, position)) return;
        bool changeElevation = position.Elevation != player.Elevation;
        if (!changeElevation && FalloutGrid.Distance(position.Hex, player.Hex) is > 0 and <= KlamathSmiley.FollowDistance) return;

        var navigation = Current.Doors.NavigationForNpc(player.Elevation, source.Key);
        var reserved = routeAhead.ToHashSet();
        int direction = ScriptRandom(0, 5);
        for (int offset = 0; offset < 6; offset++)
        {
            if (FalloutGrid.Neighbor(player.Hex, (direction + offset) % 6) is not int target
                || target == position.Hex && !changeElevation || !navigation.Walkable(target)
                || navigation.IsExit(target) || navigation.IsHazard(target) || reserved.Contains(target)) continue;
            if (changeElevation)
            {
                _smileyPosition = player with { Hex = target, Rotation = position.Rotation };
                _critterRuns.Remove((CurrentMap, source.Key));
            }
            else
            {
                var actual = ProjectSmiley(CurrentMap, source);
                if (CritterMovePath(actual, position.Hex, target) is not { Length: > 0 } steps) continue;
                var run = new CritterRun(CurrentMap, source.Key, position.Hex, steps, true, false);
                int endpoint = run.Tiles()[^1];
                if (endpoint != target) continue;
                _smileyPosition = position with { Hex = endpoint, Rotation = steps[^1] };
                RecordCritterRun(source.Key, position.Hex, steps, running: true, leavesAtEnd: false);
            }
            TempleRevision++;
            CompleteSmileyAtExit(source, _smileyPosition);
            return;
        }
    }

    private bool CompleteSmileyAtExit(MapObject source, ActorLocation position)
    {
        if (position.Elevation != 0 || FalloutGrid.Distance(position.Hex, KlamathSmiley.RescueHex) >= KlamathSmiley.RescueDistance)
            return false;
        var profile = ScriptProfile()!;
        var talk = new ScriptTalk(this, profile, source, profile.Program(KlamathSmiley.Program)!);
        talk.Machine.Start("leave_player");
        if (talk.Machine.Stop != IntDialogueStop.Halted || talk.Commit() != null || !SmileyRescued) return false;
        ScriptTalkView view = talk.View();
        _smileyLines.AddRange(view.Lines);
        QueueScriptFloats(source.Key, view.Floats);
        return true;
    }

    private void LeaveSmileyCave(int map)
    {
        if (map == PrologueWorldMap.ToxicCaves && SmileyRescued) _smileyPosition = null;
    }

    private void RunSmileyTownArrival()
    {
        if (CurrentMap != PrologueWorldMap.Downtown || GlobalValue(KlamathSmiley.Status) != KlamathSmiley.Rescued
            || Current.Map.MapProgram?.Sha256 != KlamathSmiley.DowntownProgramHash || SmileyCaveActor() == null) return;
        _scriptGlobals[KlamathSmiley.Status] = KlamathSmiley.InTown;
        TempleRevision++;
    }

    private void RestoreSmiley(ActorLocation? position, bool onWorldMap)
    {
        var source = SmileyCaveActor();
        bool following = source != null && LocalBlock(PrologueWorldMap.ToxicCaves, KlamathSmiley.CaveSid)?
            .ElementAtOrDefault(KlamathSmiley.Following) == 1;
        if (following && (position == null || SmileyRescued)
            || position != null && (source == null || !WorldMapAreaKnown(PrologueWorldMap.ToxicCavesArea)
                || !_enteredMaps.Contains(PrologueWorldMap.ToxicCaves) || position.Map != PrologueWorldMap.ToxicCaves
                || position.Elevation is < 0 or > 2 || position.Rotation is < 0 or > 5
                || !_areas[position.Map].Doors.NavigationForNpc(position.Elevation, source.Key).Walkable(position.Hex)
                || !following && (GlobalValue(KlamathSmiley.Status) != KlamathSmiley.Rescued
                    || CurrentMap != PrologueWorldMap.ToxicCaves || onWorldMap || position.Elevation != 0
                    || FalloutGrid.Distance(position.Hex, KlamathSmiley.RescueHex) >= KlamathSmiley.RescueDistance)))
            throw new InvalidDataException("Checkpoint Smiley escort position is invalid.");
        _smileyPosition = position;
        // His fight outcome follows the escort: a survivor row stands where he is; a corpse lies where he walks no more.
        if (source != null && position != null && _survivors.TryGetValue((PrologueWorldMap.ToxicCaves, source.Key), out var hurt)
            && (hurt.Elevation != position.Elevation || hurt.Hex != position.Hex || hurt.Rotation != position.Rotation))
            throw new InvalidDataException("Checkpoint Smiley survivor stands apart from his escort.");
        bool fallen = source != null && IsDefeated(PrologueWorldMap.ToxicCaves, source.Key);
        if (source != null && fallen != SmileyDead
            || fallen && (position == null || _defeated[(PrologueWorldMap.ToxicCaves, source!.Key)] is var corpse
                && (corpse.Elevation != position.Elevation || corpse.Hex != position.Hex)))
            throw new InvalidDataException("Checkpoint Smiley death does not match his escort.");
    }
}
