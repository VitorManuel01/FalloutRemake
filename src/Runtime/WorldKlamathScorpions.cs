using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// KLA-001 slice 33: the Grazing's radscorpions (pinned RPU kcscorp / kcscorpa, <see cref="KlamathGrazing"/>).
/// <list type="bullet">
/// <item>destroy_p_proc (kcscorp @812, kcscorpa @690): create_object(pid 0x1000005 or 0x1000163 ? 591 Small Scorpion
/// Tail : 92 Scorpion Tail) into the corpse, then MVAR 5 += 1 (message 500 when it reaches MVAR 19). The tail is always
/// made, so a load rebuilds it from the corpse: no receipt is saved.</item>
/// <item>kcscorp's timed_event_p_proc (@1420) is zclrat's walk (first event 1..5 s after map_enter, then 1..3 hexes every
/// 3..5 s) while its var 0 is 0: critter_p_proc sets it to 1 when it sees the dude (and attacks), 0 when it does not.
/// kcscorpa has no timed event: it stays until it sees the dude.</item>
/// </list>
/// AI audit priority 8: zclscorp's destroy_p_proc does the same for the Temple's radscorpions (and any critter it runs on).
/// RPU (@786): pid 0x1000005 or 0x1000163 ? 591 : 92; Vanilla (@2748): always 92. Both pinned by hash in
/// <see cref="ScorpionTails"/>; the tail is rebuilt from the corpse on load, as the Grazing's.
/// </summary>
internal static class ScorpionTails
{
    internal const string Program = "scripts/zclscorp.int";
    internal const string RpuHash = "2DAF8666D27EB8593D1C0F5583009D863FA582461B23C4D589CF5A3451A2C77A";
    internal const string VanillaHash = "D215E4A5DA87CCBC901CFE078560832B337D4AD71EE1C4991BBEBA7412D0ECD0";
    internal const int RpuSize = 1616, VanillaSize = 3482;

    /// <summary>The tail zclscorp's destroy_p_proc creates in this critter's corpse, or null when it does not run it.</summary>
    internal static int? Pid(MapDocument map, MapObject critter)
    {
        if (critter.Header.Pid >> 24 != 1 || critter.Header.Sid == -1) return null;
        return map.ScriptBindings.FirstOrDefault(b => b.Sid == critter.Header.Sid)?.Program switch
        {
            { Path: Program, Sha256: RpuHash, Size: RpuSize } => critter.Header.Pid is WorldSession.RadscorpionPid or WorldSession.SmallRadscorpionPid
                ? WorldSession.SmallScorpionTailPid : WorldSession.ScorpionTailPid,
            { Path: Program, Sha256: VanillaHash, Size: VanillaSize } => WorldSession.ScorpionTailPid,
            _ => null,
        };
    }
}

public sealed partial class WorldSession
{
    internal const int SmallScorpionTailPid = 591, ScorpionTailPid = 92, SmallRadscorpionPid = 0x01000163;
    private const string WanderingScorpionProgram = "scripts/kcscorp.int";
    private readonly HashSet<(int Map, string Key)> _scorpionTails = new();

    private bool GrazingWanderer(MapObject critter) => CurrentMap == KlamathGrazing.Map
        && GrazingActor(CurrentMap, critter) == KlamathGrazing.Actor.Scorpion
        && Current.Map.FindScriptBinding(critter.Header.Sid)?.Program.Path == WanderingScorpionProgram;

    // kcscorpa's scorpions share the Temple radscorpion's PID (an encounter PID) but run no timed event: they never walk.
    private bool GrazingStill(MapObject critter) => CurrentMap == KlamathGrazing.Map
        && GrazingActor(CurrentMap, critter) == KlamathGrazing.Actor.Scorpion
        && Current.Map.FindScriptBinding(critter.Header.Sid)?.Program.Path != WanderingScorpionProgram;

    /// <summary>The tail a destroy_p_proc puts in this critter's corpse: the Grazing's kcscorp/kcscorpa or a verified zclscorp.</summary>
    private int? CorpseTailPid(int map, MapObject critter) =>
        map == KlamathGrazing.Map && GrazingActor(map, critter) == KlamathGrazing.Actor.Scorpion
            ? critter.Header.Pid is RadscorpionPid or SmallRadscorpionPid ? SmallScorpionTailPid : ScorpionTailPid
            : _areas.TryGetValue(map, out WorldArea? area) ? ScorpionTails.Pid(area.Map, critter) : null;

    // A scorpion of the restored area (its tail is installed with the combat outcome, so taking it waits for that).
    private MapObject? ScorpionTailSource(int map, string key) => _areas.TryGetValue(map, out WorldArea? area)
        ? area.Map.AllObjects.FirstOrDefault(o => o.Key == key && CorpseTailPid(map, o) != null) : null;

    private bool InstallScorpionTail(int map, MapObject body)
    {
        if (CorpseTailPid(map, body) is not { } pid || ItemPrototype(map, pid) is not { Type: 0 } proto || !_scorpionTails.Add((map, body.Key))) return false;
        _areas[map].Items.InstallCorpseItem(body, SpawnedItem($"{body.Key}:tail", map, proto), proto);
        return true;
    }

    /// <summary>zclscorp's destroy_p_proc (the Grazing's kcscorp runs its own in <see cref="RunGrazingDeath"/>).</summary>
    private void RunScorpionTailDeath(int map, string key)
    {
        if (map != KlamathGrazing.Map && IsDefeated(map, key) && ScorpionTailSource(map, key) is { } body) InstallScorpionTail(map, body);
    }

    /// <summary>Every scorpion corpse holds its tail again (before the body loot ledger is restored).</summary>
    private void RestoreScorpionTails()
    {
        foreach (var (map, area) in _areas.ToArray())
        {
            foreach (MapObject body in area.Map.AllObjects.Where(o => IsDefeated(map, o.Key) && CorpseTailPid(map, o) != null).ToArray())
                InstallScorpionTail(map, body);
        }
    }

    private void ResetScorpionTails()
    {
        foreach (var (map, key) in _scorpionTails) _areas[map].Items.RemoveCorpseItemOwner(key);
        _scorpionTails.Clear();
    }
}
