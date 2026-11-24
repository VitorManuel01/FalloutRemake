using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

internal static class KlamathSmiley
{
    internal const string Program = "scripts/kcsmiley.int";
    internal const string ProgramHash = "7A2A45D3D91CEE9DB59DAACC3C84384B5F284301B06BD706BC48A6DA514F75FF";
    internal const int ProgramSize = 12060, LocalCount = 18;
    internal const int Pid = 0x0100005F, CaveSid = 0x04000002, TownSid = 0x04FFFFFE;
    internal const string TownKey = "script:kladwtwn:smiley";
    internal const int Status = 197, Following = 10, Rescued = 2, InTown = 3;
    internal const int RescueHex = 18335, RescueDistance = 7, FollowDistance = 5, TownHex = 23686;
    internal const string CaveHash = "233118CB446DB13340ED3C421EE908FE6E639CF5985A5ED682C606F99C795D5C";
    internal const string DowntownProgramHash = "5A27DC451C7AA62E6F295E579472BD4ADB951C16E5A912B085E912B8E168835C";
}

public sealed partial class WorldSession
{
    private ActorLocation? _smileyPosition;
    private bool _smileySkinning;
    private readonly List<string> _smileyLines = new();

    public ActorLocation? SmileyEscort => SmileyRescued ? null : _smileyPosition;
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
        _smileyLines.AddRange(talk.View().Lines);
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
    }
}
