using System;
using System.IO;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

internal static class KlamathRats
{
    internal const string KeengProgram = "scripts/kcratgod.int";
    internal const string KeengHash = "F33B642F4976C5BF1212B8A8DA86E56E78443C7554233B1E85AFE05C0021CF65";
    internal const int KeengPid = 0x01000135, KeengSid = 0x04000029;
    internal const int Quest = 390, Resolved = 2, ScriptExperience = 300;
    internal const int Team = 3, RatPacket = 7, KeengPacket = 146;

    internal enum Actor { Other, Rat, Keeng }

    internal static bool VerifiedMap(MapDocument map) => map.Source is
        { Path: "maps/klaratcv.map", Sha256: "164137B6CE2644C8B60F68E3D2625D280C9752FC4434604C91ADE9627A8DD522" }
        or { Path: "maps/klamall.map", Sha256: "25F8E261EAB3F22BB0D08F62F44DA82C714FABB84EB769B4D31640474BD6F56D" };

    internal static Actor Role(MapDocument map, MapObject actor)
    {
        if (!VerifiedMap(map) || actor.Header.Pid >> 24 != 1 || actor.Header.Sid == -1) return Actor.Other;
        return map.ScriptBindings.FirstOrDefault(binding => binding.Sid == actor.Header.Sid)?.Program switch
        {
            { Path: KeengProgram, Sha256: KeengHash, Size: 2108 }
                when actor.Header is { Pid: KeengPid, Sid: KeengSid } => Actor.Keeng,
            { Path: "scripts/zclrat.int", Sha256: "96D8BEA9875AF856DAD911471BB5AE6BE4C9F788F537C917B5042F4638DB7184", Size: 1286 } => Actor.Rat,
            _ => Actor.Other,
        };
    }
}

public sealed partial class WorldSession
{
    private KlamathRats.Actor KlamathRat(int map, MapObject actor) => map is PrologueWorldMap.Mall or PrologueWorldMap.RatCaves
        && _areas.TryGetValue(map, out var area) && ScriptProfile()?.KeengDeathProgram != null
        ? KlamathRats.Role(area.Map, actor) : KlamathRats.Actor.Other;

    // Older checkpoints were capped at 64 without scripted rats. Admit the additional source-verified roster.
    private int CombatRecordLimit() => 64 + _areas.Values.Where(a => KlamathRats.VerifiedMap(a.Map))
        .Sum(a => a.Map.AllObjects.Count(o => KlamathRat(a.Map.Prefix.Header.MapIndex, o) != KlamathRats.Actor.Other));

    private void RunKeengDeath(int map, string key)
    {
        if (map != PrologueWorldMap.RatCaves || GlobalValue(KlamathRats.Quest) >= KlamathRats.Resolved
            || !_areas.TryGetValue(map, out var area) || area.Map.AllObjects.FirstOrDefault(o => o.Key == key) is not { } actor
            || KlamathRat(map, actor) != KlamathRats.Actor.Keeng || ScriptProfile()?.KeengDeathProgram is not { } program) return;
        RunCritterProc(actor, program, "destroy_p_proc", map: map);
    }

    private void ValidateKeengDeath()
    {
        bool dead = _areas.TryGetValue(PrologueWorldMap.RatCaves, out var area)
            && area.Map.AllObjects.Any(o => KlamathRat(PrologueWorldMap.RatCaves, o) == KlamathRats.Actor.Keeng
                && IsDefeated(PrologueWorldMap.RatCaves, o.Key));
        bool caveIn = _ratCollapse is { Won: true };
        if ((dead || caveIn) != (GlobalValue(KlamathRats.Quest) == KlamathRats.Resolved)
            || dead && !caveIn && ScriptExperience < KlamathRats.ScriptExperience)
            throw new InvalidDataException("Checkpoint rat quest state differs from Keeng Ra'at's combat outcome.");
    }
}
