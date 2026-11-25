using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

internal static class KlamathSentry
{
    internal const int Team = 154;
    private const int Pid = 0x0100004E, Sid = 0x04000010;

    // kcwupass attacks the player on sight and when damaged. map_enter only changes the team.
    internal static bool Matches(MapDocument map, MapObject actor) => map.Prefix.Header.MapIndex == PrologueWorldMap.ToxicCaves
        && actor.Offset == 411364 && actor.Header is { Pid: Pid, Sid: Sid, Elevation: 2 }
        && KlamathGeckos.VerifiedMap(map)
        && map.ScriptBindings.Any(binding => binding.Sid == Sid && binding.Index == 1235 && binding.Program is
            { Path: "scripts/kcwupass.int", Size: 832, Sha256: "D02351D83953808B0740EDD69131D0A1557AACC8295169C24C06D6740EFC7CDD" })
        && map.Prototypes.Any(proto => proto.Pid == Pid && proto.Resource.Sha256 == "7ED08F5FD7B592BA668F66D284582554774BBAEEBF3313F3634746F9F4B13DE4");
}

public sealed partial class WorldSession
{
    private bool IsKlamathSentry(int map, MapObject source) => map == PrologueWorldMap.ToxicCaves
        && _areas.TryGetValue(map, out var area) && KlamathSentry.Matches(area.Map, source);
}
