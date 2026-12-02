using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>Torr's guard job and the Duntons' rustling job in the verified RPU Grazing scripts.</summary>
internal static class KlamathGrazing
{
    internal const int Map = KlamathMerchants.GrazingMap;
    internal const int GuardStatus = 182, Active = 1, Success = 2, Failure = 3;
    internal const int TorrPresent = 4, ScorpionsKilled = 5, DudeKilledBrahmin = 18, ScorpionTotal = 19;
    internal const int BrahminKilled = 74, Enemy = 76, Rustling = 179;
    internal const int ScorpionCount = 7, Reward = 250, MessageList = 306;
    internal const int TorrMissing = 71, HerdStatus = 77, RustleQuest = 102, RustlersLeaving = 184;
    internal const int HerdRustled = 1, HerdInDowntown = 2;
    internal const int ScamperDelay = 10, ScamperRun = 3, ScamperHide = 4;
    // KLA-001 slice 25: kladwtwn @9738 creates the rustled herd in Downtown's pen: create_object_sid(0x100000A, 0, 0,
    // 1389 = kcdunbra), team 6, critter_attempt_placement at 12093, then at 11700, 12483 and 13100 while 4 - GVAR 74
    // (the herd less the brahmin that died) exceeds 1, 2 and 3. The first is created whatever GVAR 74 holds.
    internal const int RustledBrahminPid = 0x100000A, RustledBrahminTeam = 6, HerdSize = 4;
    internal static readonly int[] RustledPens = { 12093, 11700, 12483, 13100 };
    internal const int DuntonJob = 180, Paid = 181;

    internal static bool Verified(MapDocument map) => map.Source is
        { Path: "maps/klagraz.map", Sha256: "FA1068AED475025ECA0B81CE4CEFD18BD2D11D186A6E95B758ED5BDD564728B4" }
        && map.MapProgram is { Path: KlamathMerchants.GrazingProgram, Sha256: KlamathMerchants.GrazingProgramSha256 };

    internal enum Actor { Other, Scorpion, Brahmin, Torr, Dunton }

    internal static Actor Role(MapDocument map, MapObject actor)
    {
        if (!Verified(map) || actor.Header.Pid >> 24 != 1 || actor.Header.Sid == -1
            || map.ScriptBindings.FirstOrDefault(b => b.Sid == actor.Header.Sid) is not { Program: var program }) return Actor.Other;
        return program switch
        {
            { Path: "scripts/kcscorpa.int", Sha256: "F1F8F1366B87C079B467BCA25C3A7A50B10F3422AA1D9AE3D1471E193D6F9DD1" }
                or { Path: "scripts/kcscorp.int", Sha256: "EF6EDF940DE60901DDABEEE1659FA6A9DBA9C2BA8798EB86B9255C1F2D80380D" }
                when actor.Header.Pid == WorldSession.RadscorpionPid => Actor.Scorpion,
            { Path: "scripts/kcbrahmn.int", Sha256: "1EC9A3A4CC48045548062DDF4BCE9B586A7DDF1E029AC86910CCCC6AE4C773E4" } => Actor.Brahmin,
            { Path: "scripts/kctorr.int" } when program.Sha256 == KlamathMerchants.RpuPrograms[program.Path].Sha256 => Actor.Torr,
            { Path: "scripts/kcdunton.int" } when program.Sha256 == KlamathMerchants.RpuPrograms[program.Path].Sha256 => Actor.Dunton,
            _ => Actor.Other,
        };
    }
}

/// <summary>The next fixed_param event queued for the single verified Torr on the Grazing map.</summary>
public sealed record SavedTorrTimer([property: JsonRequired] long Due, [property: JsonRequired] int Parameter);

public sealed partial class WorldSession
{
    private readonly List<string> _grazingLines = new();
    private SavedTorrTimer? _grazingTorrTimer;

    public string[] TakeGrazingLines()
    {
        var lines = _grazingLines.ToArray();
        _grazingLines.Clear();
        return lines;
    }

    private KlamathGrazing.Actor GrazingActor(int map, MapObject actor) => map == KlamathGrazing.Map
        && _areas.TryGetValue(map, out var area) && ScriptProfile()?.GrazingStart != null
        ? KlamathGrazing.Role(area.Map, actor) : KlamathGrazing.Actor.Other;

    private int GrazingVariable(int index) => ScriptVariable(IntVariableScope.Map, index, KlamathGrazing.Map);

    private bool GrazingDutyRequested() => GlobalValue(KlamathGrazing.GuardStatus) == KlamathGrazing.Active
        || GlobalValue(KlamathGrazing.Rustling) == 1;

    private bool GrazingTorrOnDuty() => GrazingDutyRequested()
        && GlobalValue(KlamathGrazing.HerdStatus) != KlamathGrazing.HerdRustled
        && GlobalValue(KlamathGrazing.Enemy) != 1 && GlobalValue(KlamathGrazing.RustlersLeaving) != 1;

    // kcbrahmn checks the herd flag on map entry. Keep the herd visible in the instance where Torr was just diverted.
    private bool GrazingHerdMoved() => GlobalValue(KlamathGrazing.HerdStatus) != 0
        && !(GlobalValue(KlamathGrazing.HerdStatus) == KlamathGrazing.HerdRustled
            && GlobalValue(KlamathGrazing.RustleQuest) == KlamathGrazing.Success);

    // kcdunton.map_enter_p_proc: rustle_status (@12328) sets var 16 when GVAR 179, 180 or 182 is 1 and clears it when
    // GVAR 77, 76, 70, 188 or 184 is 1; should_i_be_here (@12658) shows or hides the brother by it. While the map stays
    // loaded only scamper runs it again (their critter_p_proc's timer, WorldKlamathGrazingDuntons), which GVAR 77 = 1 keeps
    // from starting, so the brothers who saw Torr diverted stay until the dude leaves: their talk (var 10 = 3 on map 14)
    // then reaches Node008 and pays the cut there.
    private bool GrazingDuntonsAtEntry() =>
        (GlobalValue(KlamathGrazing.Rustling) == 1 || GlobalValue(KlamathGrazing.DuntonJob) == 1 || GlobalValue(KlamathGrazing.GuardStatus) == KlamathGrazing.Active)
        && GlobalValue(KlamathGrazing.HerdStatus) != KlamathGrazing.HerdRustled && GlobalValue(KlamathGrazing.Enemy) != 1
        && GlobalValue(70) != 1 && GlobalValue(188) != 1 && GlobalValue(KlamathGrazing.RustlersLeaving) != 1;

    // Torr's Node930 set GVAR 77 = 1 and GVAR 102 = 2 in this visit; the only way out of the Grazing is Downtown, whose
    // kladwtwn turns GVAR 77 into 2, so the pair holds only until the dude leaves.
    private bool GrazingJustRustled() => GlobalValue(KlamathGrazing.HerdStatus) == KlamathGrazing.HerdRustled
        && GlobalValue(KlamathGrazing.RustleQuest) == KlamathGrazing.Success;

    private MapObject ProjectGrazing(int map, MapObject actor)
    {
        var role = GrazingActor(map, actor);
        if (role == KlamathGrazing.Actor.Other || IsDefeated(map, actor.Key)) return actor;
        bool hidden = role switch
        {
            KlamathGrazing.Actor.Brahmin => GrazingHerdMoved(),
            KlamathGrazing.Actor.Torr => !GrazingDutyRequested() || GrazingVariable(KlamathGrazing.TorrPresent) != 1,
            // A Dunton running to 13915 stays drawn until its scamper timer hides it.
            KlamathGrazing.Actor.Dunton => !GrazingDuntonsAtEntry() && !GrazingJustRustled() && !GrazingDuntonScampering(actor.Key),
            _ => false,
        };
        if (hidden) return actor with { Header = actor.Header with { Flags = actor.Header.Flags | HexNavigation.Hidden } };
        return role == KlamathGrazing.Actor.Torr ? actor with
        {
            Header = actor.Header with { Tile = 17701, Rotation = 3, Flags = actor.Header.Flags & ~HexNavigation.Hidden },
        } : actor;
    }

    private bool CanStartTorrDiversion(MapObject torr) => _grazingTorrTimer == null
        && GrazingActor(CurrentMap, torr) == KlamathGrazing.Actor.Torr && !IsDefeated(CurrentMap, torr.Key)
        && GrazingVariable(KlamathGrazing.TorrPresent) == 1 && GlobalValue(KlamathGrazing.Rustling) == 1
        && GlobalValue(KlamathGrazing.RustleQuest) == KlamathGrazing.Active && GlobalValue(KlamathGrazing.Enemy) != 1;

    private MapObject? GrazingTorr() => CurrentMap == KlamathGrazing.Map
        ? Current.Map.AllObjects.FirstOrDefault(o => GrazingActor(CurrentMap, o) == KlamathGrazing.Actor.Torr) : null;

    private string? AdvanceTorrDiversion(IReadOnlyCollection<int>? reserved = null)
    {
        if (_grazingTorrTimer is not { } timer || timer.Due > GameTime) return null;
        if (GrazingTorr() is not { } torr || IsDefeated(CurrentMap, torr.Key)) { _grazingTorrTimer = null; return null; }

        // kctorr.timed_event_p_proc: param 3 runs scamperb, which queues param 4 even if no path exists.
        bool moved = timer.Parameter == KlamathGrazing.ScamperRun && RunTorrScamper(torr, reserved);
        if (timer.Parameter == KlamathGrazing.ScamperRun)
            timer = new(timer.Due + KlamathGrazing.ScamperDelay, KlamathGrazing.ScamperHide);
        _grazingTorrTimer = timer;
        if (timer.Due <= GameTime)
        {
            // scamperc disables klagraz's failure check and hides Torr, even when his run was obstructed.
            _scriptMapVars[(CurrentMap, KlamathGrazing.TorrPresent)] = 0;
            _grazingTorrTimer = null;
            moved = true;
        }
        TempleRevision++;
        return moved ? torr.Key : null;
    }

    private bool RunTorrScamper(MapObject source, IReadOnlyCollection<int>? reserved)
    {
        MapObject torr = EffectiveObject(CurrentMap, source);
        int from = torr.Header.Tile;
        int target = OriginalPathfinder.TileInDirection(from, 3, 12);
        if (!HexNavigation.Valid(target) || CritterMovePath(torr, from, target, reserved) is not { Length: > 0 } steps
            || Current.Map.Prototypes.FirstOrDefault(p => p.Pid == torr.Header.Pid) is not { } prototype) return false;
        int end = from;
        foreach (int direction in steps) end = OriginalPathfinder.TileInDirection(end, direction, 1);
        if (Current.Doors.Navigation(torr.Header.Elevation).IsExit(end)) return false;

        var key = (CurrentMap, torr.Key);
        int hp = DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototype)).MaxHitPoints;
        _survivors[key] = _survivors.TryGetValue(key, out var survivor) ? survivor with { Hex = end, Rotation = steps[^1] }
            : new SurvivingCritter(CurrentMap, torr.Key, torr.Header.Pid, torr.Header.Elevation, end, hp, steps[^1], DamageFlags.None);
        RecordCritterRun(torr.Key, from, steps, running: true, leavesAtEnd: false);
        return true;
    }

    private void RunRustledHerdArrival()
    {
        // kladwtwn.map_enter_p_proc at 9738 promotes the stolen herd's state before Dunton's Downtown payout dialogue.
        if (CurrentMap != PrologueWorldMap.Downtown || GlobalValue(KlamathGrazing.HerdStatus) != KlamathGrazing.HerdRustled
            || Current.Map.MapProgram is not { Path: "scripts/kladwtwn.int", Size: 11982,
                Sha256: "5A27DC451C7AA62E6F295E579472BD4ADB951C16E5A912B085E912B8E168835C" }) return;
        _scriptGlobals[KlamathGrazing.HerdStatus] = KlamathGrazing.HerdInDowntown;
        int herd = KlamathGrazing.HerdSize - GlobalValue(KlamathGrazing.BrahminKilled);
        for (int i = 0; i < KlamathGrazing.RustledPens.Length; i++)
            if (i == 0 || herd > i)
                PlaceSpawnedCritter(PrologueWorldMap.Downtown, KlamathGrazing.RustledBrahminPid, KlamathGrazing.RustledPens[i], scripted: false);
        TempleRevision++;
    }

    /// <summary>A brahmin kladwtwn created in Downtown's pen (kcdunbra; its dung timer and moos are not run).</summary>
    private static bool RustledBrahmin(SavedSpawnedCritter critter) => critter.Map == PrologueWorldMap.Downtown
        && critter.Unscripted && critter.Pid == KlamathGrazing.RustledBrahminPid;

    /// <summary>The checkpoint's Downtown pen: up to four brahmin, created once GVAR 77 reached 2 by the verified kladwtwn.</summary>
    private void ValidateRustledHerd(SavedSpawnedCritter[] rows)
    {
        if (rows.Length is < 1 or > KlamathGrazing.HerdSize || GlobalValue(KlamathGrazing.HerdStatus) != KlamathGrazing.HerdInDowntown
            || !_areas.TryGetValue(PrologueWorldMap.Downtown, out var area) || (_unspawnedMaps.TryGetValue(PrologueWorldMap.Downtown, out var original) ? original : area.Map).MapProgram
                is not { Path: "scripts/kladwtwn.int", Size: 11982, Sha256: "5A27DC451C7AA62E6F295E579472BD4ADB951C16E5A912B085E912B8E168835C" })
            throw new InvalidDataException("Checkpoint Downtown brahmin need the rustled herd of the verified kladwtwn.");
        for (int i = 0; i < rows.Length; i++)
            if (rows[i].Key != SpawnedKeyPrefix(PrologueWorldMap.Downtown) + (i + 1) || !RustledBrahmin(rows[i]) || rows[i].Rotation != 0
                || rows[i].Items != null || rows[i].Provoked || !HexNavigation.Valid(rows[i].Tile)
                || rows[i].Locals != null && rows[i].Locals!.Length != SpawnedLocals(rows[i] with { Locals = null })?.Length
                || CritterPrototype(PrologueWorldMap.Downtown, rows[i].Pid) == null)
                throw new InvalidDataException("Checkpoint Downtown brahmin is invalid.");
    }

    private void RunGrazingEnter(bool firstVisit)
    {
        const int map = KlamathGrazing.Map;
        if (CurrentMap != map || !KlamathGrazing.Verified(Current.Map) || ScriptProfile() is not { GrazingStart: not null } profile) return;
        if (firstVisit) _grazingLines.Add(profile.Message(KlamathGrazing.MessageList, 100));
        _scriptGlobals[KlamathMerchants.LoadMapIndexGlobal] = 0;
        if (GrazingTorrOnDuty()) _scriptMapVars[(map, KlamathGrazing.TorrPresent)] = 1;
        if (_scriptMapVars.ContainsKey((map, KlamathGrazing.ScorpionTotal))) return;

        int scorpions = 0, killed = 0;
        foreach (MapObject actor in Current.Map.ObjectLayers.SelectMany(l => l.Objects))
        {
            if (KlamathGrazing.Role(Current.Map, actor) != KlamathGrazing.Actor.Scorpion || LocalBlock(map, actor.Header.Sid) is not { Length: > 0 } locals) continue;
            locals = locals.ToArray();
            locals[0] = 1;
            _scriptLocals[(map, actor.Header.Sid)] = locals;
            scorpions++;
            if (IsDefeated(map, actor.Key)) killed++;
        }
        _scriptMapVars[(map, KlamathGrazing.ScorpionTotal)] = scorpions;
        _scriptMapVars[(map, KlamathGrazing.ScorpionsKilled)] = killed;
        TempleRevision++;
    }

    private void RunGrazingDeath(int map, string key, bool sourceIsDude)
    {
        if (map != KlamathGrazing.Map || !_scriptMapVars.ContainsKey((map, KlamathGrazing.ScorpionTotal))
            || !_areas.TryGetValue(map, out var area) || area.Map.AllObjects.FirstOrDefault(o => o.Key == key) is not { } actor) return;
        switch (GrazingActor(map, actor))
        {
            case KlamathGrazing.Actor.Torr:
                _grazingTorrTimer = null;
                break;
            case KlamathGrazing.Actor.Scorpion:
                // KLA-001 slice 33: destroy_p_proc puts the tail in the corpse before counting the kill.
                InstallScorpionTail(map, actor);
                int killed = GrazingVariable(KlamathGrazing.ScorpionsKilled) + 1;
                _scriptMapVars[(map, KlamathGrazing.ScorpionsKilled)] = killed;
                if (killed >= GrazingVariable(KlamathGrazing.ScorpionTotal)) _deathLines.Add(ScriptProfile()!.Message(20, 500));
                break;
            case KlamathGrazing.Actor.Brahmin:
                _scriptGlobals[KlamathGrazing.BrahminKilled] = GlobalValue(KlamathGrazing.BrahminKilled) + 1;
                if (sourceIsDude)
                {
                    _scriptGlobals[KlamathGrazing.Enemy] = 1;
                    _scriptMapVars[(map, KlamathGrazing.DudeKilledBrahmin)] = 1;
                }
                break;
            default: return;
        }
        TempleRevision++;
    }

    private void RunGrazingExit(int previousMap)
    {
        const int map = KlamathGrazing.Map;
        if (previousMap != map || CurrentMap == map) return;
        _grazingTorrTimer = null;
        if (!_scriptMapVars.ContainsKey((map, KlamathGrazing.ScorpionTotal))
            || GrazingVariable(KlamathGrazing.TorrPresent) != 1) return;
        if (GlobalValue(KlamathGrazing.Rustling) == 1)
        {
            _scriptGlobals[KlamathGrazing.Enemy] = 1;
            _scriptGlobals[KlamathGrazing.RustleQuest] = KlamathGrazing.Failure;
        }
        if (GlobalValue(KlamathGrazing.GuardStatus) != KlamathGrazing.Active) return;
        if (GlobalValue(KlamathGrazing.BrahminKilled) > 4) _scriptGlobals[KlamathGrazing.BrahminKilled] = 0;
        int total = GrazingVariable(KlamathGrazing.ScorpionTotal);
        bool won = total == KlamathGrazing.ScorpionCount && GrazingVariable(KlamathGrazing.ScorpionsKilled) >= total
            && GlobalValue(KlamathGrazing.BrahminKilled) <= 0 && GlobalValue(70) != 1 && GlobalValue(203) != 1;
        _grazingLines.Add(ScriptProfile()!.Message(KlamathGrazing.MessageList, won ? 200 : 202));
        _scriptGlobals[KlamathGrazing.GuardStatus] = won ? KlamathGrazing.Success : KlamathGrazing.Failure;
        if (won)
        {
            _scriptGlobals[48] = GlobalValue(48) + 3;
            int karma = _scriptGlobals[0] = GlobalValue(0) + 50;
            long effective = (long)karma * (Character.Perks.Rank(Perk.KarmaBeacon) > 0 ? 2 : 1);
            int tier = effective switch
            {
                >= 1000 => 37, >= 750 => 38, >= 500 => 39, >= 250 => 40, > -250 => 41,
                > -500 => 42, > -750 => 43, > -1000 => 44, _ => 45,
            };
            for (int flag = 37; flag <= 45; flag++) _scriptGlobals[flag] = flag == tier ? 1 : 0;
            _scriptExperience += KlamathGrazing.Reward;
            GainExperience(KlamathGrazing.Reward);
        }
        TempleRevision++;
    }

    private void RestoreGrazing(SavedTorrTimer? timer)
    {
        const int map = KlamathGrazing.Map;
        if (timer != null)
        {
            if (GrazingTorr() is not { } torr || IsDefeated(map, torr.Key) || GrazingVariable(KlamathGrazing.TorrPresent) != 1
                || timer.Parameter is not (KlamathGrazing.ScamperRun or KlamathGrazing.ScamperHide)
                || timer.Due <= GameTime || timer.Due - GameTime > KlamathGrazing.ScamperDelay || timer.Due >= CriticalRules.GameEndTicks
                || GlobalValue(KlamathGrazing.Rustling) != 1 || GlobalValue(KlamathGrazing.RustleQuest) != KlamathGrazing.Success
                || GlobalValue(KlamathGrazing.HerdStatus) != KlamathGrazing.HerdRustled || GlobalValue(KlamathGrazing.TorrMissing) != 1
                || GlobalValue(KlamathGrazing.RustlersLeaving) != 1)
                throw new InvalidDataException("Checkpoint Torr timer does not match an active Grazing diversion.");
            _grazingTorrTimer = timer;
        }
        // Saves from slice 4 could already be in Grazing. Recover the native counter from actual bodies on that map.
        if (CurrentMap == map && !_scriptMapVars.ContainsKey((map, KlamathGrazing.ScorpionTotal))) RunGrazingEnter(firstVisit: false);
        if (!_scriptMapVars.ContainsKey((map, KlamathGrazing.ScorpionTotal))) return;
        var scorpions = _areas[map].Map.ObjectLayers.SelectMany(l => l.Objects)
            .Where(actor => GrazingActor(map, actor) == KlamathGrazing.Actor.Scorpion).ToArray();
        int killed = GrazingVariable(KlamathGrazing.ScorpionsKilled);
        if (scorpions.Length != KlamathGrazing.ScorpionCount || GrazingVariable(KlamathGrazing.ScorpionTotal) != scorpions.Length
            || killed != scorpions.Count(actor => IsDefeated(map, actor.Key))
            || GlobalValue(KlamathGrazing.GuardStatus) == KlamathGrazing.Success && killed != scorpions.Length)
            throw new InvalidDataException("Checkpoint Grazing counts differ from the verified scorpion roster and bodies.");
    }
}
