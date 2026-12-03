using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

internal static class KlamathCanyon
{
    internal const int Map = PrologueWorldMap.Canyon, RobotSid = 0x04000002, Team = 80, Packet = 145;
    internal const string RobotProgram = "scripts/kcrob.int";
    internal const string RobotHash = "0767B9883236484DC7145337A8FBE1399F66DC93F37B546FF00F70C08D0FBCC9";
    private const int RobotPid = 0x010000AC;

    internal static bool VerifiedMap(MapDocument map) => map.Prefix.Header.MapIndex == Map && map.Source is
        { Path: "maps/klacanyn.map", Size: 227476, Sha256: "8B588AC5C5C03485E053321E29F937D8304CC45C9683869647EBA7D2FDF0F08D" };

    internal static bool Robot(MapDocument map, MapObject actor) => actor.Offset == 143532
        && actor.Header is { Pid: RobotPid, Sid: RobotSid, Elevation: 0 } && VerifiedMap(map)
        && map.ScriptBindings.Any(binding => binding.Sid == RobotSid && binding.Index == 960
            && binding.Program is { Path: RobotProgram, Size: 2836, Sha256: RobotHash })
        && map.Prototypes.Any(proto => proto.Pid == RobotPid && proto.Resource.Sha256 == "BB250E4E55D85308025AA7F8AA997537B04AA1EB9AFF4A361A6BBAF8B5C54F68");

    internal static bool Corpse(MapObject actor) => actor.Header is { Elevation: 0, Sid: -1 }
        && (actor.Header.Pid, actor.Header.Tile) is (0x01000123, 17102) or (0x01000124, 19701)
        && actor.State.GetValueOrDefault("hp", -1) == 0 && (actor.State.GetValueOrDefault("results") & (int)DamageFlags.Dead) != 0;
}

public sealed partial class WorldSession
{
    private Dictionary<string, int>? _canyonCorpses;
    private Dictionary<string, int>? _downtownCorpses;
    private Dictionary<string, int>? _mallCorpses;

    private void BindCanyonCorpses(MapDocument map) => _canyonCorpses = KlamathCanyon.VerifiedMap(map)
        ? map.ObjectLayers.SelectMany(layer => layer.Objects).Where(KlamathCanyon.Corpse)
            .ToDictionary(actor => actor.Key, actor => actor.Header.Tile, StringComparer.Ordinal)
        : null;

    /// <summary>
    /// Detects already-dead critters authored on Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9) — specifically
    /// the 7 butchered slaughterhouse carcasses inside Dunton's shed (<c>hp == 0</c>, <c>DamageFlags.Dead</c>, dead FID anim).
    /// </summary>
    private void BindDowntownCorpses(MapDocument map) => _downtownCorpses = map.Prefix.Header.MapIndex == PrologueWorldMap.Downtown
        ? map.ObjectLayers.SelectMany(layer => layer.Objects)
            .Where(actor => actor.Header.Pid >> 24 == 1
                && actor.Header.Elevation == 0
                && actor.State.GetValueOrDefault("hp", -1) == 0
                && (actor.State.GetValueOrDefault("results") & (int)DamageFlags.Dead) != 0)
            .ToDictionary(actor => actor.Key, actor => actor.Header.Tile, StringComparer.Ordinal)
        : null;

    /// <summary>
    /// Detects already-dead critters authored on Klamath Trapper Town / Mall (<c>maps/klamall.map</c>, Map 10) —
    /// specifically the dead Strong Peasant (<c>FID 0x013F0028</c>) lying beside the NW rat-cave manhole (<c>10894</c>).
    /// </summary>
    private void BindMallCorpses(MapDocument map) => _mallCorpses = map.Prefix.Header.MapIndex == PrologueWorldMap.Mall
        ? map.ObjectLayers.SelectMany(layer => layer.Objects)
            .Where(actor => actor.Header.Pid >> 24 == 1
                && actor.Header.Elevation == 0
                && ((actor.State.GetValueOrDefault("hp", -1) == 0 && (actor.State.GetValueOrDefault("results") & (int)DamageFlags.Dead) != 0)
                    || (((actor.Header.Fid >> 16) & 0xFF) is >= 0x30 and <= 0x3F)))
            .ToDictionary(actor => actor.Key, actor => actor.Header.Tile, StringComparer.Ordinal)
        : null;

    private int? CanyonCorpseHex(int map, string key) =>
        map == KlamathCanyon.Map && _canyonCorpses?.TryGetValue(key, out int hex) == true ? hex
        : map == PrologueWorldMap.Downtown && _downtownCorpses?.TryGetValue(key, out int dHex) == true ? dHex
        : map == PrologueWorldMap.Mall && _mallCorpses?.TryGetValue(key, out int mHex) == true ? mHex
        : null;

    /// <summary>A corpse from a settled fight or an already-dead actor authored on Klamath Canyon or Downtown MAPs.</summary>
    public bool IsCorpse(int map, string key) => IsDefeated(map, key) || CanyonCorpseHex(map, key).HasValue;

    private bool IsCanyonRobot(int map, MapObject actor) => map == KlamathCanyon.Map && _areas.TryGetValue(map, out var area)
        && KlamathCanyon.Robot(area.Map, actor) && ScriptProfile()?.CanyonRobotProgram != null;

    private void EnterKlamathCanyon()
    {
        if (CurrentMap != KlamathCanyon.Map || Current.Map.AllObjects.FirstOrDefault(actor => IsCanyonRobot(CurrentMap, actor)) is not { } robot
            || IsDefeated(CurrentMap, robot.Key)) return;
        SetCanyonRobotState(2);
    }

    private void SetCanyonRobotState(int state)
    {
        if (LocalBlock(KlamathCanyon.Map, KlamathCanyon.RobotSid)?.ToArray() is not { Length: 2 } locals) return;
        locals[0] = state;
        _scriptLocals[(KlamathCanyon.Map, KlamathCanyon.RobotSid)] = locals;
    }

    // Old saves can have the original zero local before the first implemented map_enter. Those start armed as on entry.
    private bool CanyonRobotArmed => LocalBlock(KlamathCanyon.Map, KlamathCanyon.RobotSid)?.ElementAtOrDefault(0) != 1;
}
