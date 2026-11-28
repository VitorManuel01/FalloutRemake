using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// KLA-001: <c>zswsign.int</c> (RPU, 1378 bytes), the Wanted Signs of Downtown. Read by instructions:
/// <code>
/// beacon_rep: var 0 = GVAR 0; if (has_trait(TRAIT_PERK, dude, 95)) var 0 *= 2; return var 0;
/// map_enter_p_proc: if (metarule(22, 0) == 0) {
///     if (GVAR 1 &gt;= 2 || beacon_rep() &lt;= -500) set_obj_visibility(self, 0); else set_obj_visibility(self, 1); }
/// </code>
/// GVAR 0 is GVAR_PLAYER_REPUTATION (karma), GVAR 1 GVAR_CHILDKILLER_REPUTATION and perk 95 Karma Beacon. Only an entry
/// that is not a game load re-evaluates the sign.
/// </summary>
internal static class KlamathSign
{
    internal const string Program = "scripts/zswsign.int";
    internal const int Size = 1378, KarmaGlobal = 0, ChildkillerGlobal = 1, ChildkillerShown = 2, KarmaShown = -500;
    internal const string Sha256 = "851AF3B8BEE9476ECFCB0181C34EF791620646B53EB1F0D300B6F22728E6F7BE";
}

public sealed partial class WorldSession
{
    // The visibility the last map entry gave each sign. A load does not run map_enter_p_proc (metarule 22), and the checkpoint
    // keeps no field for scenery visibility: after a load the first query evaluates it from the restored variables, which is
    // what the entry would have set unless karma or GVAR 1 changed while the dude stood on the map.
    private readonly Dictionary<(int Map, string Key), bool> _signShown = new();

    private bool IsWantedSign(int map, MapObject source) => source.Header.Pid >> 24 == 2 && _areas.TryGetValue(map, out WorldArea? area)
        && area.Map.FindScriptBinding(source.Header.Sid)?.Program is { Path: KlamathSign.Program, Size: KlamathSign.Size, Sha256: KlamathSign.Sha256 };

    private bool WantedSignShown()
    {
        int karma = GlobalValue(KlamathSign.KarmaGlobal);
        if (Perks.Has(Perk.KarmaBeacon)) karma *= 2;
        return GlobalValue(KlamathSign.ChildkillerGlobal) >= KlamathSign.ChildkillerShown || karma <= KlamathSign.KarmaShown;
    }

    /// <summary>map_enter_p_proc of the current map's Wanted Signs.</summary>
    private void RunWantedSigns()
    {
        bool shown = WantedSignShown();
        foreach (MapObject sign in Current.Map.AllObjects.Where(o => IsWantedSign(CurrentMap, o)))
            _signShown[(CurrentMap, sign.Key)] = shown;
    }

    /// <summary>A Wanted Sign that its script set invisible at the last entry is projected hidden.</summary>
    private MapObject SignVisibility(int map, MapObject projected)
    {
        if (!PrologueWorldMap.KlamathMaps.Contains(map) || !IsWantedSign(map, projected)) return projected;
        if (!_signShown.TryGetValue((map, projected.Key), out bool shown)) _signShown[(map, projected.Key)] = shown = WantedSignShown();
        return shown ? projected : projected with { Header = projected.Header with { Flags = projected.Header.Flags | HexNavigation.Hidden } };
    }
}
