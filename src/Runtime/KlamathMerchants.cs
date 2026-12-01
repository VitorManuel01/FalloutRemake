using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// KLA-001 slice 4: the Klamath conversations that run on their RPU INT (Maida, Sajag, Slim, the Duntons, Torr) and the
/// map facts they rely on. Verified on the RPU bytecode (mods/rpu.dat):
/// <list type="bullet">
/// <item>Maida, Sajag and the Duntons keep their goods in a box: talk_p_proc runs move_obj_inven_to_obj(box, self_obj)
/// before start_gdialog and move_obj_inven_to_obj(self_obj, box) after end_dialogue. The box is the variable kladwtwn.int
/// exports and the box's own script (kibbox, kisbox, kidbox) sets to self_obj in start and map_enter_p_proc.</item>
/// <item>The boxes' map_enter_p_proc restocks them (days elapsed, sfall arrays): the barter screen stays closed until
/// that restock runs here, so gdialog_barter only marks the request.</item>
/// <item>The Duntons' Node975 and Torr's Node020 call load_map(14, 13): the Grazing map script reads GVAR_LOAD_MAP_INDEX
/// (27) and, at 13, calls override_map_start(17704 % 200, 88, 0, 1).</item>
/// </list>
/// </summary>
public static class KlamathMerchants
{
    internal sealed record CombatRule(int Team, int Packet, int WeaponPid = 0, int HostilityGlobal = -1);

    // The pinned RPU procedures set these teams/packets on map entry. Only the Duntons share a theft/damage flag.
    // Maida's turn procedure adds the knife from private VAR 8, Sajag's adds the club from VAR 7, and the Duntons
    // can create PID 234 once (LVAR 11). Slim and Torr have no combat_p_proc.
    internal static CombatRule? Combat(IntProgram program, int map)
    {
        if (!PrologueWorldMap.KlamathMaps.Contains(map)
            || !RpuPrograms.TryGetValue(program.Source.Path, out var source)
            || program.Source.Size != source.Size || program.Source.Sha256 != source.Sha256) return null;
        return program.Source.Path switch
        {
            "scripts/kcmaida.int" => new(Team: 43, Packet: 17, WeaponPid: 4),
            "scripts/kcsajag.int" => new(Team: 50, Packet: 13, WeaponPid: 5),
            "scripts/kcdunton.int" => new(Team: map == GrazingMap ? 35 : 50, Packet: 126, WeaponPid: 234, HostilityGlobal: 204),
            "scripts/kcslim.int" => new(Team: 43, Packet: 24),
            "scripts/kctorr.int" => new(Team: map == GrazingMap ? 2 : 43, Packet: 34),
            _ => null
        };
    }
    /// <summary>CE game_vars.h: GVAR_LOAD_MAP_INDEX, which opLoadMap sets to its second argument.</summary>
    public const int LoadMapIndexGlobal = 27;
    public const int GrazingMap = 14, GrazingStartParam = 13;

    public static readonly IReadOnlyDictionary<string, (int Size, string Sha256)> RpuPrograms = new Dictionary<string, (int, string)>
    {
        ["scripts/kcmaida.int"] = (24866, "A8301771166F4C77658E50868310CA5961437F4F3AF6C5F20D30C2A6FA2089B1"),
        ["scripts/kcsajag.int"] = (15242, "5322836122546CD440D00EBA5FBD2334A6F47AEFBEE4BA4CF7DBBD149BB78A98"),
        ["scripts/kcslim.int"] = (13788, "B5A7ADF01E1E4994ECA397756F4CD7ECCBB95873867A70B7176909C2C097F219"),
        ["scripts/kcdunton.int"] = (39416, "1F65B2D3D96C473DC1EB70C2FBB657FD215A6FAA94514CD0F6BC009339C7FDB4"),
        ["scripts/kctorr.int"] = (15116, "81895D1F2B9AF2E8DE08F7C4349F95E433D3A39D08F0258D3BDBE8C051F6ADE7"),
    };

    /// <summary>The exported box variables and the box scripts that set them.</summary>
    public static readonly IReadOnlyDictionary<string, string> BoxPrograms = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["klam_bucknr_box_obj"] = "scripts/kibbox.int",
        ["klam_sajag_box_obj"] = "scripts/kisbox.int",
        ["klam_dunton_box_obj"] = "scripts/kidbox.int",
    };

    /// <summary>Which box each merchant's talk swaps its goods with (the variable its talk_p_proc fetches). Slim has none.</summary>
    public static readonly IReadOnlyDictionary<string, string> MerchantBoxes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["scripts/kcmaida.int"] = "klam_bucknr_box_obj",
        ["scripts/kcsajag.int"] = "klam_sajag_box_obj",
        ["scripts/kcdunton.int"] = "klam_dunton_box_obj",
    };

    /// <summary>The single object on the MAP bound to the box script that sets <paramref name="variable"/>; null otherwise.</summary>
    public static MapObject? Box(MapDocument map, string variable)
    {
        if (!BoxPrograms.TryGetValue(variable, out string? program)) return null;
        var sids = map.ScriptBindings.Where(b => string.Equals(b.Program.Path, program, StringComparison.OrdinalIgnoreCase)).Select(b => b.Sid).ToHashSet();
        var boxes = map.AllObjects.Where(o => o.Header.Sid != -1 && sids.Contains(o.Header.Sid)).Take(2).ToArray();
        return boxes.Length == 1 ? boxes[0] : null;
    }

    public const string GrazingProgram = "scripts/klagraz.int";
    public const string DuntonProgram = "scripts/kcdunton.int", TorrProgram = "scripts/kctorr.int";
    public const int GrazingProgramSize = 3250;
    public const string GrazingProgramSha256 = "1AA8B101024CC4CBECB93CC5458E8B7C9EC2E950FA37EFC5E5D1DB337A1DB402";
    // if (global_var(GVAR_LOAD_MAP_INDEX) == 13) override_map_start(17704 % 200, 88, 0, 1); J = the if's jump target.
    private static readonly string[] GrazingStartTokens = "#27 80C5 #13 8033 802F #17704 #200 803D #88 #0 #1 80A9".Split(' ');

    /// <summary>
    /// The Grazing start the RPU klagraz.int map_enter_p_proc sets for load_map(14, 13): hex 104 + 88 * 200 = 17704,
    /// elevation 0, rotation 1 (CE opOverrideMapStart: tile = 200 * y + x). Null for another copy of the script.
    /// </summary>
    public static ActorLocation? GrazingStart(IntProgram program)
    {
        if (program.Source.Size != GrazingProgramSize || program.Source.Sha256 != GrazingProgramSha256) return null;
        IntProcedure? enter = program.Procedures.FirstOrDefault(p => p.Name == "map_enter_p_proc");
        if (enter == null) return null;
        IntInstruction[] code = program.ProcedureInstructions(enter.Index).ToArray();
        int found = 0;
        for (int start = 0; start + GrazingStartTokens.Length <= code.Length; start++)
            if (GrazingStartTokens.Select((token, k) => Same(code[start + k], token)).All(ok => ok)) found++;
        if (found != 1) return null;
        return new(GrazingMap, 0, 17704, 1);
    }

    private static bool Same(IntInstruction ins, string token) => token[0] == '#'
        ? ins.Opcode == 0xC001 && ins.OperandBits == int.Parse(token[1..])
        : ins.Opcode == Convert.ToUInt16(token, 16) && ins.OperandBits == null;
}
