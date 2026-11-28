using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Runtime;

/// <summary>
/// KLA-001 slice 26: what the Klamath map scripts (RPU rpu.dat copies, pinned here by size and hash) do on entry,
/// besides the seasonal light. Each map_enter_p_proc opens with
/// <code>if (metarule(14, 0)) display_msg(message_str(LIST, 100));</code> ("You have entered ..."; list N is scripts.lst
/// line N - 1). kladwtwn @980 adds, in the same first run, the dude's Charisma over 5 to Klamath's reputation:
/// <code>var 6 = get_critter_stat(dude, 3); if (var 6 &gt; 5) { var 6 -= 5; GVAR 48 += var 6; }</code>
/// and klaratcv clears GVAR_LOAD_MAP_INDEX (27) on every entry. klagraz has its own entry (<see cref="KlamathGrazing"/>).
/// </summary>
internal static class KlamathEntry
{
    internal sealed record MapScript(string Program, int Size, string Sha256, int MessageList);

    internal const int EnteredMessage = 100, CharismaStat = 3, CharismaBase = 5, ReputationGlobal = 48;

    internal static readonly IReadOnlyDictionary<int, MapScript> Maps = new Dictionary<int, MapScript>
    {
        [PrologueWorldMap.Downtown] = new("scripts/kladwtwn.int", 11982, "5A27DC451C7AA62E6F295E579472BD4ADB951C16E5A912B085E912B8E168835C", 219),
        [PrologueWorldMap.Mall] = new("scripts/klamall.int", 2066, "3F2883BE25E8DE53A678EA0186501A57794ED2F2CE0662250A554AAC04E56F11", 963),
        [11] = new("scripts/klaratcv.int", 616, "B34D6D6F2897D5ED43D2C00482906884458D41B0203FFB51DBE75CE4FC52C0E9", 1486),
        [PrologueWorldMap.ToxicCaves] = new("scripts/klatoxcv.int", 6582, "E148431AC0163EFB92436B84385444A443CD1CA5D910BFCC581EDD6BF8E90184", 311),
        [13] = new("scripts/klatrap.int", 1994, "8E46C921913E32011673A1325E7E031B8EECB38F638D8DAAAFF5FEB05178C87B", 964),
        [48] = new("scripts/klacanyn.int", 1960, "58FB45369A59E1D6D228FC5F7216941B7F4CF13CE5D71CAEA9D8A735BCF4B3F3", 342),
    };
}

public sealed partial class WorldSession
{
    private readonly List<string> _mapEntryLines = new();

    /// <summary>The "You have entered ..." lines of the Klamath maps entered since the last call (the HUD log shows them).</summary>
    public string[] TakeMapEntryLines()
    {
        string[] lines = _mapEntryLines.ToArray();
        _mapEntryLines.Clear();
        return lines;
    }

    /// <summary>The current map's map_enter_p_proc subset (<see cref="KlamathEntry"/>); firstVisit is metarule(14, 0).</summary>
    private void RunKlamathEntry(bool firstVisit)
    {
        // KLA-001 slice 36: the Mall's Nuka-Cola machine restocks in its own map_enter_p_proc, at every entry.
        RunNukaRestock();
        // KLA-001 slice 38: Vic's door's start locks it at every load of Downtown.
        LoadVicDoor();
        // zswsign's map_enter_p_proc: the Wanted Signs show by karma and the childkiller reputation.
        RunWantedSigns();
        if (!KlamathEntry.Maps.TryGetValue(CurrentMap, out var script) || ScriptProfile() is not { } profile
            || Current.Map.MapProgram is not { } program || program.Path != script.Program || program.Size != script.Size || program.Sha256 != script.Sha256)
            return;
        if (firstVisit)
        {
            _mapEntryLines.Add(profile.Message(script.MessageList, KlamathEntry.EnteredMessage));
            if (CurrentMap == PrologueWorldMap.Downtown && Sheet.Effective.ToArray()[KlamathEntry.CharismaStat] is var charisma && charisma > KlamathEntry.CharismaBase)
                _scriptGlobals[KlamathEntry.ReputationGlobal] = GlobalValue(KlamathEntry.ReputationGlobal) + charisma - KlamathEntry.CharismaBase;
        }
        if (CurrentMap == 11) _scriptGlobals[KlamathMerchants.LoadMapIndexGlobal] = 0;
        TempleRevision++;
    }
}
