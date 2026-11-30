using System;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed record ArroyoElderRoute(TempleWorldStatus Status,string? ActorKey=null,int? TargetHex=null,int[]? Tiles=null);

/// <summary>Original village NPC identity. Header Id alone is not unique in this MAP.</summary>
public static class ArroyoElderSource
{
    public const string ProgramHash="7B33E32FF41BC24504658C300D3ED8C068D6F1621CAC02F697321EE204A8D27F";
    public const string RpuProgramHash="D2018BBDA091F36D9EC9433771AFF32C8A85D5E299C0D7824FAE639B5527EA9B";
    public static MapObject? Match(MapDocument map)
    {
        if (map.Source.Path != "maps/arvillag.map" || map.Prefix.Header.MapIndex != 4) return null;
        bool isVanilla = map.Source.Size == 216200 && map.Source.Sha256 == ArroyoRewardProfile.MapHash;
        bool isRpu = map.Source.Size == 410628 && map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash;
        if (!isVanilla && !isRpu) return null;
        int expectedOffset = isRpu ? 232808 : 126588;
        var actors = map.ObjectLayers.SelectMany(l => l.Objects)
            .Where(o => o.Offset == expectedOffset || (o.Header.Elevation == 0 && (o.Header.Tile == 18915 || o.Header.Tile == 18916) && o.Header.Pid == 16777229))
            .ToArray();
        if (actors.Length != 1 || actors[0].Key != map.Source.Sha256 + ":" + actors[0].Offset) return null;
        var actor = actors[0];
        if (actor.Header.Pid != 16777229 || actor.Header.Fid != 16777247 || actor.Header.Elevation != 0 || actor.Header.ScriptIndex != 10
            || (actor.Header.Flags & HexNavigation.Hidden) != 0) return null;
        var bindings = map.ScriptBindings.Where(b => b.Sid == actor.Header.Sid).ToArray();
        string expectedProgHash = isRpu ? RpuProgramHash : ProgramHash;
        int expectedProgSize = isRpu ? 19156 : 20658;
        return bindings.Length == 1 && bindings[0].Index == 10
            && bindings[0].Program is { Path: "scripts/ahelder.int" } prog
            && prog.Size == expectedProgSize && prog.Sha256 == expectedProgHash ? actor : null;
    }
}

public sealed partial class WorldSession
{
    // Reads only the current area's source and navigation. Does not load, talk, travel or grant rewards.
    public ArroyoElderRoute InspectArroyoElderApproach(bool moving)
    {
        if (CurrentMap!=4 || Location.Elevation!=0 || ArroyoElderSource.Match(Current.Map) is not { } actor || _defeated.ContainsKey((4,actor.Key)))
            return new(TempleWorldStatus.Unavailable);
        if (moving) return new(TempleWorldStatus.Busy,actor.Key);
        var navigation=Current.Doors.Navigation(0);
        if (FalloutGrid.Distance(Location.Hex,actor.Header.Tile)==1 && !navigation.IsExit(Location.Hex))
            return new(TempleWorldStatus.Ready,actor.Key,Location.Hex,new[] {Location.Hex});
        var reach=navigation.ReachableFrom(Location.Hex);
        int? target=Enumerable.Range(0,6).Select(d=>FalloutGrid.Neighbor(actor.Header.Tile,d))
            .Where(h=>h.HasValue && reach.Distance(h.Value)>=0 && !navigation.IsExit(h.Value))
            .OrderBy(h=>reach.Distance(h!.Value)).ThenBy(h=>h).FirstOrDefault();
        return target.HasValue ? new(TempleWorldStatus.Ready,actor.Key,target,reach.PathTo(target.Value))
            : new(TempleWorldStatus.Blocked,actor.Key);
    }
}
