using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// RPU acklint.int map_enter_p_proc, after Klint's team and packet: once the Temple trial is passed (GVAR 10 != 0) the Skull
/// Pole beside him (PID 0x020003AE) goes from the pass at 21303 to the Temple's yard at 19698, both on elevation 0:
/// <code>if (tile_contains_obj_pid(21303, 0, 33555374) and global_var(10) != 0)
///     move_to(tile_contains_pid_obj(21303, 0, 33555374), 19698, 0);</code>
/// GVAR 10 only changes inside the Temple (arcaves), so on artemple the pole stands moved exactly while the trial is passed.
/// </summary>
public static class KlintTotemProfile
{
    public const int Map = ArroyoSceneryCatalog.TempleMapId, Pid = 33555374, From = 21303, To = 19698, TrialGlobal = 10;
    // map_enter_p_proc @8198 (after the two critter_add_trait).
    private static readonly (ushort, int?)[] Move =
    {
        (0xC001,8296),(0xC001,From),(0xC001,0),(0xC001,Pid),(0x80BB,null),(0xC001,TrialGlobal),(0x80C5,null),(0xC001,0),(0x8034,null),(0x803E,null),
        (0x802F,null),(0xC001,From),(0xC001,0),(0xC001,Pid),(0x80A7,null),(0xC001,0),(0x8031,null),(0xC001,0),(0x8032,null),(0xC001,To),
        (0xC001,0),(0x80B6,null),(0x801A,null),
    };

    /// <summary>True when acklint.int's map_enter_p_proc holds the audited move.</summary>
    public static bool Verify(IntProgram klint) =>
        klint.Procedures.FirstOrDefault(p => p.Name == "map_enter_p_proc") is { BodyOffset: 8128 }
        && ArroyoHostilityProfile.Match(klint, 8198, Move) != null;

    /// <summary>The pole where map_enter_p_proc leaves it: moved when it stands on 21303 (elevation 0) and the trial is passed.</summary>
    public static MapObject Project(MapObject source, int trialGlobal) =>
        trialGlobal != 0 && source.Header is { Pid: Pid, Tile: From, Elevation: 0 }
            ? source with { Header = source.Header with { Tile = To } } : source;
}

public sealed partial class WorldSession
{
    /// <summary>GVAR 10 as the Temple scripts leave it: 2 after the Speech trial, 1 after the duel (Cameron yielded or killed).</summary>
    private int TempleTrialGlobal => _templeProgress?.Path == TempleTrialPath.Speech ? 2
        : _templeProgress != null || _duelOutcome == TempleDuelOutcome.Killed ? 1 : 0;

    /// <summary>Klint's map_enter_p_proc moved his Skull Pole (RPU acklint.int, verified; artemple with his script bound).</summary>
    public bool KlintTotemMoved(int map) => map == KlintTotemProfile.Map && TempleTrialGlobal != 0
        && ScriptProfile() is { KlintTotemVerified: true }
        && _areas.TryGetValue(map, out WorldArea? area)
        && area.Map.ScriptBindings.Any(b => b.Program.Path == ScriptDialogueProfile.KlintProgram);

    private MapObject ProjectKlintTotem(int map, MapObject source) =>
        source.Header.Pid == KlintTotemProfile.Pid && KlintTotemMoved(map) ? KlintTotemProfile.Project(source, TempleTrialGlobal) : source;
}
