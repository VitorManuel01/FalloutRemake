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
/// </summary>
public sealed partial class WorldSession
{
    internal const int SmallScorpionTailPid = 591, ScorpionTailPid = 92, SmallRadscorpionPid = 0x01000163;
    private const string WanderingScorpionProgram = "scripts/kcscorp.int";
    private readonly HashSet<string> _scorpionTails = new(StringComparer.Ordinal);

    private bool GrazingWanderer(MapObject critter) => CurrentMap == KlamathGrazing.Map
        && GrazingActor(CurrentMap, critter) == KlamathGrazing.Actor.Scorpion
        && Current.Map.FindScriptBinding(critter.Header.Sid)?.Program.Path == WanderingScorpionProgram;

    // kcscorpa's scorpions share the Temple radscorpion's PID (an encounter PID) but run no timed event: they never walk.
    private bool GrazingStill(MapObject critter) => CurrentMap == KlamathGrazing.Map
        && GrazingActor(CurrentMap, critter) == KlamathGrazing.Actor.Scorpion
        && Current.Map.FindScriptBinding(critter.Header.Sid)?.Program.Path != WanderingScorpionProgram;

    // A Grazing scorpion of the restored area (its tail is installed with the combat outcome, so taking it waits for that).
    private MapObject? GrazingScorpionSource(int map, string key) => map == KlamathGrazing.Map && _areas.TryGetValue(map, out WorldArea? area)
        ? area.Map.AllObjects.FirstOrDefault(o => o.Key == key && GrazingActor(map, o) == KlamathGrazing.Actor.Scorpion) : null;

    private bool InstallScorpionTail(MapObject body)
    {
        int pid = body.Header.Pid is RadscorpionPid or SmallRadscorpionPid ? SmallScorpionTailPid : ScorpionTailPid;
        if (ItemPrototype(KlamathGrazing.Map, pid) is not { Type: 0 } proto || !_scorpionTails.Add(body.Key)) return false;
        _areas[KlamathGrazing.Map].Items.InstallCorpseItem(body, SpawnedItem($"{body.Key}:tail", KlamathGrazing.Map, proto), proto);
        return true;
    }

    /// <summary>Every Grazing scorpion corpse holds its tail again (before the body loot ledger is restored).</summary>
    private void RestoreScorpionTails()
    {
        if (!_areas.TryGetValue(KlamathGrazing.Map, out WorldArea? area)) return;
        foreach (MapObject body in area.Map.AllObjects.Where(o => IsDefeated(KlamathGrazing.Map, o.Key)
            && GrazingActor(KlamathGrazing.Map, o) == KlamathGrazing.Actor.Scorpion).ToArray())
            InstallScorpionTail(body);
    }

    private void ResetScorpionTails()
    {
        foreach (string key in _scorpionTails) _areas[KlamathGrazing.Map].Items.RemoveCorpseItemOwner(key);
        _scorpionTails.Clear();
    }
}
