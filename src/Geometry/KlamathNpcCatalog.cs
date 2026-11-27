using System;
using System.Collections.Generic;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

/// <summary>A Klamath human's 3D casting: an FO4 preset body, its outfit and whether it is female.</summary>
public sealed record KlamathNpcSpec(string Name, string ModelPath, bool IsFemale, NpcGarmentKind Garment);

/// <summary>
/// 3D casting of the Klamath humans in the KLA-001 maps (presentation only: PIDs, FIDs, scripts and dialogue stay as
/// they are). The outfit follows the critter's art in <c>art/critters/critters.lst</c> (RPU protos), and the named
/// NPCs keep one face each; the other townsfolk vary by their object offset. The children (<c>nachld</c>) are cast by PID
/// in <see cref="KlamathCreatureCatalog"/>; the power armor body in the Canyon (<c>hanpwr</c>) has no model yet.
/// </summary>
public static class KlamathNpcCatalog
{
    private const string PresetDir = "res://Assets/Characters/ChosenOne/";

    public static bool IsKlamathMap(int mapId) => mapId is 9 or 10 or 11 or 12 or 13 or 14 or 48;

    // Named NPCs: script -> name, preset. None of these presets is cast in Arroyo (ArroyoNpcCatalog).
    private static readonly Dictionary<string, (string Name, string Preset)> Named = new(StringComparer.Ordinal)
    {
        ["kcsulik"] = ("Sulik", "PresetMale12"),
        ["kctorr"] = ("Torr", "PresetMale9"),
        ["kcsmiley"] = ("Smiley", "PresetMale13"),
        ["kcmaida"] = ("Maida Buckner", "PresetFemale5"),
        ["kcardin"] = ("Ardin Buckner", "PresetFemale14"),
        ["kcjenny"] = ("Jenny", "PresetFemale3"),
        ["kcsally"] = ("Sally", "PresetFemale16"),
        ["kcsajag"] = ("Sajag", "PresetMale15"),
        ["kcbob"] = ("Whiskey Bob", "PresetMale16"),
        ["kcslim"] = ("Slim Picket", "PresetMale7"),
        ["kcaldo"] = ("Aldo", "PresetMale11"),
    };

    private static readonly string[] MalePool = { "PresetMale2", "PresetMale4", "PresetMale8", "PresetMale10", "PresetMale9", "PresetMale15", "PresetMale11" };
    private static readonly string[] FemalePool = { "PresetFemale2", "PresetFemale4", "PresetFemale7", "PresetFemale8", "PresetFemale9", "PresetFemale11", "PresetFemale15", "PresetFemale17" };

    /// <summary>The art name without its list suffix and extension (<c>nmwarr,11</c> -> <c>nmwarr</c>).</summary>
    public static string NormalizeArt(string? art)
    {
        if (string.IsNullOrWhiteSpace(art)) return "";
        string s = art.Trim();
        int comma = s.IndexOf(',');
        if (comma >= 0) s = s[..comma];
        int dot = s.LastIndexOf('.');
        if (dot > 0) s = s[..dot];
        return s.Trim().ToLowerInvariant();
    }

    /// <summary>Female art: <c>hf*</c> (hero female) and <c>nf*</c> (non-hero female).</summary>
    public static bool IsFemaleArt(string art) => art.Length > 1 && art[0] is 'h' or 'n' && art[1] == 'f';

    /// <summary>The outfit for a critter's art; <see langword="null"/> for art without a 3D model (children, power armor, creatures).</summary>
    public static NpcGarmentKind? GarmentForArt(string art) => art switch
    {
        // Tribals: the hero's primitive look and the tribal warrior (Sulik, Torr, the Grazing slave).
        "hfprim" => NpcGarmentKind.ArroyoCameronFemaleTopPants,
        "nmwarr" => NpcGarmentKind.ArroyoCameronMale,
        // Leather and metal armor (trappers, guards, the bathhouse's combat slave) and the townsfolk in leather pants and vests.
        "hflthr" or "hmlthr" or "nmlthr" or "nfmetl" or "nmbsnp" or "nfbrlp" or "nmbrlp" => NpcGarmentKind.StreetWarrior,
        // Peasants, tramps and the loser: the long cloth robe.
        "nmpeas" or "nfpeas" or "nmbpea" or "nftrmp" or "nmlosr" => NpcGarmentKind.MonkRobe,
        _ => null
    };

    /// <summary>The 3D casting of a Klamath human, or <see langword="null"/> off Klamath and for art without a model.</summary>
    public static KlamathNpcSpec? Resolve(int mapId, MapObject obj, string? scriptName, string? critterArt)
    {
        if (!IsKlamathMap(mapId) || (obj.Header.Pid >> 24) != 1) return null;
        string art = NormalizeArt(critterArt);
        if (GarmentForArt(art) is not { } garment) return null;
        bool female = IsFemaleArt(art);
        string script = ArroyoNpcCatalog.NormalizeScript(scriptName);
        if (Named.TryGetValue(script, out var named))
            return new(named.Name, PresetDir + named.Preset + ".glb", female, garment);
        string[] pool = female ? FemalePool : MalePool;
        string preset = pool[(int)((uint)obj.Offset % (uint)pool.Length)];
        return new(female ? "Moradora de Klamath" : "Morador de Klamath", PresetDir + preset + ".glb", female, garment);
    }
}
