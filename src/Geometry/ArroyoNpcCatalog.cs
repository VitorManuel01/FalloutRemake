using System;
using System.Collections.Generic;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

public enum ArroyoNpcRole
{
    Elder,
    Hakunin,
    Mynoc,
    Nagor,
    Morlis,
    Jordan,
    Lucas,
    Feargus,
    Klint,
    CameronVillage,
    Warrior,
    Villager
}

/// <summary>
/// Presentation, 3D character casting, Talking Head metadata and classic dialogue resource mapping for
/// Arroyo human NPCs across Maps 4 (<c>arvillag.map</c>), 5 (<c>arbridge.map</c>) and 126 (<c>artemple.map</c>).
/// Keeps all original PIDs, FIDs, scripts and runtime state completely untouched.
/// </summary>
public sealed record ArroyoNpcSpec(
    ArroyoNpcRole Role,
    string DisplayName,
    string Subtitle,
    string ModelPath,
    bool IsFemale,
    bool CarriesSpear,
    string DialogMsgFile,
    string? TalkingHeadPrefix = null,
    string? TalkingHeadBackground = null,
    string? SpeechFolder = null,
    bool SupportsBarter = true);

public static class ArroyoNpcCatalog
{
    public const int VillagerMalePid = 0x01000003;   // 16777219 (nmwarr)
    public const int VillagerFemalePid = 0x01000004; // 16777220 (nfprim)
    public const int ElderPid = 0x0100000D;          // 16777229 (ahelder.int)
    public const int HakuninPid = 0x0100000E;        // 16777230 (ahhakun.int)
    public const int MynocPid = 0x0100000F;          // 16777231 (acmynoc.int)

    private const string CharDir = "res://Assets/Characters/";
    private const string PresetDir = CharDir + "ChosenOne/";
    private const string TentBg = "art/backgrnd/tent.frm";

    // Curated pool of 6 visually distinct already-imported FO4 tribal models (fast load, low VRAM, strong visual variety)
    public const string ElderModel = PresetDir + "PresetFemale13.glb";      // Silver/platinum-haired tribal matriarch
    public const string HakuninModel = PresetDir + "PresetMale17.glb";      // Silver-haired village shaman
    public const string MynocModel = PresetDir + "PresetMale14.glb";        // Seasoned graying bridge warrior
    public const string CameronModel = CharDir + "Cameron.glb";             // Temple warrior / Klint / village Cameron
    public const string MaleVillagerA = PresetDir + "PresetMale1.glb";      // Warm black hair tribal male
    public const string MaleVillagerB = PresetDir + "PresetMale6.glb";      // Dark brown hair tribal male
    public const string FemaleVillagerA = PresetDir + "PresetFemale1.glb";  // Cool brown hair tribal female
    public const string FemaleVillagerB = PresetDir + "PresetFemale10.glb"; // Chestnut-haired tribal female

    public static bool IsArroyoHumanPid(int pid) =>
        pid is VillagerMalePid or VillagerFemalePid or ElderPid or HakuninPid or MynocPid;

    public static bool IsArroyoNpcMap(int mapId) =>
        mapId is ArroyoSceneryCatalog.VillageMapId or ArroyoSceneryCatalog.BridgeMapId or 126;

    /// <summary>
    /// Resolves the 3D tribal character model and dialogue/Talking Head specification for an Arroyo human critter.
    /// Returns <see langword="null"/> for non-Arroyo-human critters (e.g. Brahmin, Dog, Spore Plant, Giant Ant, Cameron in Temple).
    /// </summary>
    public static ArroyoNpcSpec? Resolve(int mapId, MapObject obj, string? scriptName)
    {
        if (!IsArroyoNpcMap(mapId)) return null;
        int pid = obj.Header.Pid;
        if (!IsArroyoHumanPid(pid)) return null;

        string script = NormalizeScript(scriptName);
        bool isFemale = pid is VillagerFemalePid or ElderPid;

        if (pid == ElderPid || script == "ahelder")
            return new(ArroyoNpcRole.Elder, "Anciã de Arroyo", "Líder da Tribo", ElderModel, true, false,
                "ahelder.msg", TalkingHeadPrefix: "elder", TalkingHeadBackground: TentBg, SpeechFolder: "elder", SupportsBarter: true);

        if (pid == HakuninPid || script == "ahhakun")
            return new(ArroyoNpcRole.Hakunin, "Hakunin", "Xamã da Aldeia", HakuninModel, false, false,
                "ahhakun.msg", TalkingHeadPrefix: "hakun", TalkingHeadBackground: TentBg, SpeechFolder: "hakun", SupportsBarter: true);

        if (pid == MynocPid || script == "acmynoc")
            return new(ArroyoNpcRole.Mynoc, "Mynoc", "Guardião da Grande Ponte", MynocModel, false, true,
                "acmynoc.msg", SupportsBarter: true);

        if (script == "acnagor")
            return new(ArroyoNpcRole.Nagor, "Nagor", "Primo do Escolhido", MaleVillagerA, false, false,
                "acnagor.msg", SupportsBarter: true);

        if (script == "acmorlis")
            return new(ArroyoNpcRole.Morlis, "Morlis", "Tia do Escolhido", FemaleVillagerB, true, false,
                "acmorlis.msg", SupportsBarter: true);

        if (script == "acjordan")
            return new(ArroyoNpcRole.Jordan, "Jordan", "Instrutor de Lança", MaleVillagerB, false, true,
                "acjordan.msg", SupportsBarter: false);

        if (script == "acfist")
            return new(ArroyoNpcRole.Lucas, "Lucas", "Guerreiro-Chefe", MynocModel, false, false,
                "acfist.msg", SupportsBarter: false);

        if (script == "aceric")
            return new(ArroyoNpcRole.Feargus, "Feargus", "Aldeão de Arroyo", MaleVillagerA, false, false,
                "aceric.msg", SupportsBarter: true);

        if (script == "acklint")
            return new(ArroyoNpcRole.Klint, "Klint", "Guarda do Templo", CameronModel, false, true,
                "acklint.msg", SupportsBarter: false);

        if (script == "actemvil")
            return new(ArroyoNpcRole.CameronVillage, "Cameron", "Guerreiro de Arroyo", CameronModel, false, false,
                "acvillgr.msg", SupportsBarter: false);

        if (script == "acwarior")
        {
            string model = isFemale ? FemaleVillagerA : ((obj.Offset & 1) == 0 ? MaleVillagerB : CameronModel);
            return new(ArroyoNpcRole.Warrior, isFemale ? "Guerreira de Arroyo" : "Guerreiro de Arroyo",
                "Patrulha Tribal", model, isFemale, true, "acwarior.msg", SupportsBarter: false);
        }

        // Generic Arroyo villagers: deterministic variety based on source offset
        string villagerModel = isFemale
            ? ((obj.Offset % 2 == 0) ? FemaleVillagerA : FemaleVillagerB)
            : ((obj.Offset % 2 == 0) ? MaleVillagerA : MaleVillagerB);
        return new(ArroyoNpcRole.Villager, isFemale ? "Aldeã de Arroyo" : "Aldeão de Arroyo",
            "Membro da Tribo", villagerModel, isFemale, false, "acvillgr.msg", SupportsBarter: true);
    }

    public static string NormalizeScript(string? scriptName)
    {
        if (string.IsNullOrWhiteSpace(scriptName)) return "";
        string s = scriptName.Trim();
        int slash = s.LastIndexOfAny(new[] { '/', '\\' });
        if (slash >= 0) s = s[(slash + 1)..];
        int dot = s.LastIndexOf('.');
        if (dot > 0) s = s[..dot];
        return s.ToLowerInvariant();
    }
}
