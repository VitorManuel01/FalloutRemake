using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>The RPU Grazing scripts as bound on the original map. The guard contract is Torr's Node020 (GVAR182).</summary>
internal static class KlamathGrazing
{
    internal const int Map = KlamathMerchants.GrazingMap;
    internal const int GuardStatus = 182, Active = 1, Success = 2, Failure = 3;
    internal const int TorrPresent = 4, ScorpionsKilled = 5, DudeKilledBrahmin = 18, ScorpionTotal = 19;
    internal const int BrahminKilled = 74, Enemy = 76, Rustling = 179;
    internal const int ScorpionCount = 7, Reward = 250, MessageList = 306;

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

public sealed partial class WorldSession
{
    private readonly List<string> _grazingLines = new();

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
        && GlobalValue(77) != 1 && GlobalValue(KlamathGrazing.Enemy) != 1 && GlobalValue(184) != 1;

    private MapObject ProjectGrazing(int map, MapObject actor)
    {
        var role = GrazingActor(map, actor);
        if (role == KlamathGrazing.Actor.Other || IsDefeated(map, actor.Key)) return actor;
        bool hidden = role switch
        {
            KlamathGrazing.Actor.Brahmin => GlobalValue(77) != 0,
            KlamathGrazing.Actor.Torr => !GrazingDutyRequested() || GrazingVariable(KlamathGrazing.TorrPresent) != 1,
            KlamathGrazing.Actor.Dunton => !GrazingTorrOnDuty() || GlobalValue(70) == 1 || GlobalValue(188) == 1,
            _ => false,
        };
        if (hidden) return actor with { Header = actor.Header with { Flags = actor.Header.Flags | HexNavigation.Hidden } };
        return role == KlamathGrazing.Actor.Torr ? actor with
        {
            Header = actor.Header with { Tile = 17701, Rotation = 3, Flags = actor.Header.Flags & ~HexNavigation.Hidden },
        } : actor;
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
            case KlamathGrazing.Actor.Scorpion:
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
        if (previousMap != map || CurrentMap == map || !_scriptMapVars.ContainsKey((map, KlamathGrazing.ScorpionTotal))
            || GrazingVariable(KlamathGrazing.TorrPresent) != 1) return;
        if (GlobalValue(KlamathGrazing.Rustling) == 1)
        {
            _scriptGlobals[KlamathGrazing.Enemy] = 1;
            _scriptGlobals[102] = 3;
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

    private void RestoreGrazing()
    {
        const int map = KlamathGrazing.Map;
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
