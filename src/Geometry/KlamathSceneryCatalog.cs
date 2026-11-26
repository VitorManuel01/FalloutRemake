using System;
using System.Collections.Generic;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

public enum KlamathPropCategory : byte
{
    Signage = 0,
    Furniture = 1,
    StreetFixture = 2,
    Vehicle = 3,
    Container = 4,
    Flora = 5,
    Clutter = 6,
    SuppressOnly = 7 // decals / flies / smoke / ground dirt sprites cleanly replaced by 3D terrain & atmosphere
}

/// <summary>Deterministic 3D asset mapping for a single Klamath Downtown scenery/container/item object.</summary>
public sealed record KlamathPropSpec(
    string AssetPath,
    float TargetWidth,
    float TargetHeight,
    KlamathPropCategory Category,
    string DisplayLabel,
    float YawRadians = 0f,
    float HeightOffset = 0f,
    bool EmitWarmLight = false,
    bool AnimatedFlame = false,
    bool TintEarthBrown = false,
    bool WallMounted = false,
    bool PreserveNativeScale = false);

/// <summary>
/// Pure .NET catalog mapping every verified Fallout 2 FRM/PID in Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9)
/// to our curated 103 Klamath Downtown GLBs (<c>Assets/Klamath/Downtown/</c>) plus shared wasteland flora/containers
/// in <c>Assets/Arroyo/</c> and <c>Assets/Containers/</c>.
/// </summary>
public static class KlamathSceneryCatalog
{
    public const int DowntownMapId = 9;
    public const int PigRatPid = 0x01000070;

    public const string ArchDir = "res://Assets/Klamath/Downtown/Architecture/";
    public const string KitV2Dir = "res://Assets/Klamath/Downtown/Architecture/KitV2/";
    public const string PropsDir = "res://Assets/Klamath/Downtown/Props/";
    public const string SignDir = "res://Assets/Klamath/Downtown/Signage/";
    public const string CreaturesDir = "res://Assets/Klamath/Downtown/Creatures/";

    private const string ArroyoOverhaulDir = "res://Assets/Arroyo/Overhaul/";
    private const string ArroyoRevampDir = "res://Assets/Arroyo/Revamp/";
    private const string ContainersDir = "res://Assets/Containers/";

    private const float HalfPi = MathF.PI * 0.5f;

    public static bool IsKlamathDowntownMap(int mapId) => mapId == DowntownMapId;

    public static string? CornerModuleAsset(KlamathCornerKind kind) => kind switch
    {
        // V3 corners rebuilt from the upscaled Fallout 2 ornaments; the V2 sources stay next to them.
        KlamathCornerKind.Boss => KitV2Dir + "Kla_V4_Corner_Boss.glb",
        KlamathCornerKind.Fins => KitV2Dir + "Kla_V4_Corner_Fins.glb",
        KlamathCornerKind.BrassSlot => KitV2Dir + "Kla_V2_Corner_BrassSlot.glb",
        KlamathCornerKind.StoneBeetle => KitV2Dir + "Kla_V6_Corner_StoneBeetle.glb",
        // nec012/020 have no stacked-quoin corner in the game: they use the round column with quoins.
        KlamathCornerKind.StackedQuoin => KitV2Dir + "Kla_V6_Corner_StoneBeetle.glb",
        KlamathCornerKind.BrickQuoin => KitV2Dir + "Kla_V2_Corner_BrickQuoin.glb",
        KlamathCornerKind.ShackBolted => KitV2Dir + "Kla_V2_Corner_ShackBolted.glb",
        KlamathCornerKind.RingCage => KitV2Dir + "Kla_V2_Corner_RingCage.glb",
        KlamathCornerKind.AtlasGlobe => KitV2Dir + "Kla_V2_Corner_AtlasGlobe.glb",
        KlamathCornerKind.TubeReactor => KitV2Dir + "Kla_V2_Corner_TubeReactor.glb",
        _ => null
    };

    public static string RuinSlopeAsset(bool connectsAtFrom, bool connectsAtTo) =>
        RuinSlopeAsset(connectsAtFrom, connectsAtTo, 0, useLegacyAlias: true);

    public static string RuinSlopeAsset(bool connectsAtFrom, bool connectsAtTo, int variantSeed, bool useLegacyAlias = false)
    {
        string sfx = useLegacyAlias ? "" : ((Math.Abs(variantSeed) & 1) == 0 ? "_A" : "_B");
        if (connectsAtFrom && !connectsAtTo) return KitV2Dir + $"Kla_V2_Ruin_SlopeRight{sfx}.glb";
        if (connectsAtTo && !connectsAtFrom) return KitV2Dir + $"Kla_V2_Ruin_SlopeLeft{sfx}.glb";
        return KitV2Dir + $"Kla_V2_Ruin_Standalone{sfx}.glb";
    }

    public static string? OpeningModuleAsset(KlamathOpeningKind kind, bool isBrick) =>
        OpeningModuleAsset(kind, isBrick, 0, useLegacyAlias: true);

    public static string? OpeningModuleAsset(KlamathOpeningKind kind, bool isBrick, int variantSeed, bool useLegacyAlias = false) => kind switch
    {
        KlamathOpeningKind.Window => KitV2Dir + (isBrick ? "Kla_V2_Window_Brick2x6" : "Kla_V2_Window_ArtDeco2x6")
            + (useLegacyAlias ? ".glb" : (Math.Abs(variantSeed) % 3) switch { 0 => "_A.glb", 1 => "_B.glb", _ => "_C.glb" }),
        KlamathOpeningKind.ShackWindow => KitV2Dir + "Kla_V2_Shack_MeshWindow.glb",
        KlamathOpeningKind.ArtDecoDoor => KitV2Dir + "Kla_V2_Doorway_ArtDeco.glb",
        KlamathOpeningKind.VicBulkheadDoor => KitV2Dir + "Kla_V2_Vic_BulkheadDoorway.glb",
        KlamathOpeningKind.VicShutterHatch => KitV2Dir + "Kla_V2_Vic_ShutterWall.glb",
        KlamathOpeningKind.InteriorWallHole => KitV2Dir + "Kla_V2_Interior_WallHole.glb",
        _ => null
    };

    public static string UpperBlastParapetVariantAsset(int variantSeed) => (Math.Abs(variantSeed) & 3) switch
    {
        0 => KitV2Dir + "Kla_V2_UpperBlastParapet_A.glb",
        1 => KitV2Dir + "Kla_V2_UpperBlastParapet_B.glb",
        2 => KitV2Dir + "Kla_V2_UpperBlastParapet_C.glb",
        _ => KitV2Dir + "Kla_V2_UpperBlastParapet_D.glb"
    };

    public const string PilasterBronzeCofferAsset = KitV2Dir + "Kla_V2_Pilaster_BronzeCoffer.glb";
    public const string VicIndustrialDoorAsset = KitV2Dir + "Kla_V2_Door_VicIndustrial.glb";
    public const string DoorwayInteriorAsset = KitV2Dir + "Kla_V2_Doorway_Interior.glb";
    public const string UpperBlastParapetAsset = KitV2Dir + "Kla_V2_UpperBlastParapet_2m.glb";
    public const string RuinedRoofCraterRimAsset = KitV2Dir + "Kla_V2_RuinedRoof_CraterRim_2m.glb";

    /// <summary>Resolves genuine Fallout 4 sculpted 3D street, broken curb, storm drain, manhole, and asphalt rubble KitV2 GLBs.</summary>
    public static string StreetPropAsset(KlamathStreetPropKind kind, int variantSeed) => kind switch
    {
        KlamathStreetPropKind.StormDrain => KitV2Dir + "Kla_V2_Street_StormDrain.glb",
        KlamathStreetPropKind.Manhole => KitV2Dir + "Kla_V2_Street_Manhole.glb",
        KlamathStreetPropKind.BrokenCurb => KitV2Dir + ((Math.Abs(variantSeed) & 1) == 0
            ? "Kla_V2_Street_BrokenCurb_A.glb"
            : "Kla_V2_Street_BrokenCurb_B.glb"),
        KlamathStreetPropKind.AsphaltChunk => KitV2Dir + ((Math.Abs(variantSeed) & 1) == 0
            ? "Kla_V2_Street_AsphaltChunk_A.glb"
            : "Kla_V2_Street_AsphaltChunk_B.glb"),
        KlamathStreetPropKind.ConcreteChunk => KitV2Dir + ((Math.Abs(variantSeed) & 1) == 0
            ? "Kla_V2_Street_ConcreteChunk_A.glb"
            : "Kla_V2_Street_ConcreteChunk_B.glb"),
        KlamathStreetPropKind.PotholeDecal => KitV2Dir + ((Math.Abs(variantSeed) & 1) == 0
            ? "Kla_V2_Street_Pothole_A.glb"
            : "Kla_V2_Street_Pothole_B.glb"),
        _ => KitV2Dir + "Kla_V2_Street_AsphaltChunk_A.glb"
    };

    public static string InteriorDecayAsset(KlamathInteriorDecayKind kind, int variantSeed) => kind switch
    {
        KlamathInteriorDecayKind.WoodLathHeavy => KitV2Dir + "Kla_V2_Interior_LathWall_Heavy.glb",
        KlamathInteriorDecayKind.BrickSpall => KitV2Dir + ((Math.Abs(variantSeed) & 1) == 0
            ? "Kla_V2_Interior_BrickSpall.glb"
            : "Kla_V2_Interior_BrickSpall_B.glb"),
        KlamathInteriorDecayKind.CeilingSoot => KitV2Dir + "Kla_V2_Interior_CeilingSoot_2m.glb",
        KlamathInteriorDecayKind.BaseRot => KitV2Dir + "Kla_V2_Interior_BaseRot_2m.glb",
        _ => KitV2Dir + (Math.Abs(variantSeed) % 7) switch
        {
            0 => "Kla_V2_Interior_LathSpall_A.glb",
            1 => "Kla_V2_Interior_LathSpall_B.glb",
            2 => "Kla_V2_Interior_LathSpall_C.glb",
            3 => "Kla_V2_Interior_LathSpall_D.glb",
            4 => "Kla_V2_Interior_LathSpall_E.glb",
            5 => "Kla_V2_Interior_LathSpall_F.glb",
            _ => "Kla_V2_Interior_LathSpall_G.glb"
        }
    };

    public static string ExteriorWearAsset(int variantSeed, bool heavyDamage = false)
    {
        string prefix = heavyDamage ? "Kla_V2_Exterior_HeavyDmg_" : "Kla_V2_Exterior_Wear_";
        return KitV2Dir + prefix + (Math.Abs(variantSeed) & 3) switch
        {
            0 => "A.glb",
            1 => "B.glb",
            2 => "C.glb",
            _ => "D.glb"
        };
    }

    /// <summary>Resolves the 3D GLB path for standalone ruins, cinderblock columns, and corral fence pieces.</summary>
    public static string WallModuleAsset(KlamathWallStyle style, KlamathWallPieceKind kind, int seed)
    {
        if (kind == KlamathWallPieceKind.FenceRail)
        {
            return (seed % 3) switch
            {
                0 => ArroyoOverhaulDir + "ArroyoCorralRail01.glb",
                1 => ArroyoOverhaulDir + "ArroyoCorralRail02.glb",
                _ => ArroyoOverhaulDir + "ArroyoCorralRail03.glb"
            };
        }
        if (kind == KlamathWallPieceKind.FencePost)
            return ArroyoOverhaulDir + "ArroyoCorralPost.glb";
        if (kind == KlamathWallPieceKind.CinderColumn || style == KlamathWallStyle.CinderColumn)
            return ArchDir + "Kla_Shack_CinderColumn.glb";

        return (seed % 3) switch
        {
            0 => ArchDir + "Kla_RuinWall_Straight01.glb",
            1 => ArchDir + "Kla_RuinWall_Straight02.glb",
            _ => ArchDir + "Kla_RuinWall_LowTop.glb"
        };
    }

    public static string RoofModuleAsset(KlamathRoofStyle style) => style switch
    {
        KlamathRoofStyle.CorrugatedShack => ArchDir + "Kla_Shack_CorrugatedRoof.glb",
        KlamathRoofStyle.FlatTar => ArchDir + "Kla_Roof_FlatTar.glb",
        KlamathRoofStyle.RuinedRoof => ArchDir + "Kla_Roof_FlatTar.glb",
        _ => ArchDir + "Kla_Roof_FlatWoodMetal.glb"
    };

    public static string DoorAsset(string artName, bool isFenceGate)
    {
        if (isFenceGate) return ArroyoOverhaulDir + "ArroyoCorralRail02.glb";
        string s = (artName ?? "").ToLowerInvariant();
        if (s.StartsWith("wdoor", StringComparison.Ordinal) || s.StartsWith("door1", StringComparison.Ordinal))
            return s.EndsWith("1", StringComparison.Ordinal) || s.EndsWith("3", StringComparison.Ordinal) || s.EndsWith("4", StringComparison.Ordinal)
                ? ArchDir + "Kla_Door_HotelWood.glb"
                : ArchDir + "Kla_Door_WoodInterior.glb";
        if (s.StartsWith("necdoor", StringComparison.Ordinal) || s.StartsWith("doorb06", StringComparison.Ordinal) || s.StartsWith("doorb07", StringComparison.Ordinal))
            return ArchDir + "Kla_Door_CommercialMetal.glb";
        return ArchDir + "Kla_Door_Metal01.glb";
    }

    /// <summary>Resolves a Klamath Downtown scenery, container, or ground-item FRM to its 3D prop spec.</summary>
    public static KlamathPropSpec? TryResolveProp(string artName, int tileSeed)
    {
        if (string.IsNullOrWhiteSpace(artName)) return null;
        string s = artName.Trim().ToLowerInvariant();
        if (s.EndsWith(".frm", StringComparison.Ordinal)) s = s[..^4];
        if (s == "block" || s.StartsWith("block", StringComparison.Ordinal)) return null;

        int v = Math.Abs(tileSeed);

        // --- 1. Exclusive Klamath Downtown 3D Signage, Posters & Velvet Elvis ---
        // Note: In Godot, Signage GLB front faces +Z at Yaw=0 (SW wall / WallAxis.X).
        // Rotating Yaw=-PI/2 faces -X (SE wall / WallAxis.Z).
        switch (s)
        {
            case "bucksign":
                return new(SignDir + "Kla_Sign_BucknerHouse.glb", 1.72f, 1.05f, KlamathPropCategory.Signage, "Buckner House Sign", YawRadians: -HalfPi, HeightOffset: 1.24f, WallMounted: true, PreserveNativeScale: true);
            case "klasign2":
                return new(SignDir + "Kla_Sign_GoldenGecko.glb", 1.95f, 1.20f, KlamathPropCategory.Signage, "Golden Gecko Sign", YawRadians: 0f, HeightOffset: 0.92f, WallMounted: true, PreserveNativeScale: true);
            case "klasign3":
                return new(SignDir + "Kla_Sign_Bathhouse.glb", 1.48f, 0.56f, KlamathPropCategory.Signage, "Bathhouse Sign", YawRadians: 0f, HeightOffset: 1.56f, WallMounted: true, PreserveNativeScale: true);
            case "vicsign":
                return new(SignDir + "Kla_Sign_Vics.glb", 0.86f, 0.82f, KlamathPropCategory.Signage, "Vic's Traders Sign", YawRadians: -HalfPi, HeightOffset: 1.38f, WallMounted: true, PreserveNativeScale: true);
            case "bladsign":
                return new(SignDir + "Kla_Sign_BladesRazors.glb", 2.55f, 1.64f, KlamathPropCategory.Signage, "Blades Razors Billboard", YawRadians: 0f, HeightOffset: 0.92f, WallMounted: true, PreserveNativeScale: true);
            case "posts":
                return new(SignDir + "Kla_Sign_BulletinBoard.glb", 0.78f, 1.24f, KlamathPropCategory.Signage, "Klamath Bulletin Board", YawRadians: -MathF.PI * 0.22f, HeightOffset: 0f, PreserveNativeScale: true);
            case "wantsign":
                return new(SignDir + "Kla_Sign_Wanted.glb", 0.44f, 0.62f, KlamathPropCategory.Signage, "Wanted Poster", YawRadians: 0f, HeightOffset: 1.45f, WallMounted: true, PreserveNativeScale: true);
            case "girlp005":
                return new(SignDir + "Kla_Poster_Pinup01.glb", 0.52f, 0.69f, KlamathPropCategory.Signage, "Pin-up Poster", YawRadians: 0f, HeightOffset: 1.42f, WallMounted: true, PreserveNativeScale: true);
            case "girlp011":
                return new(SignDir + "Kla_Poster_Pinup02.glb", 0.48f, 0.67f, KlamathPropCategory.Signage, "Pin-up Poster", YawRadians: 0f, HeightOffset: 1.42f, WallMounted: true, PreserveNativeScale: true);
            case "girlp017":
                return new(SignDir + "Kla_Poster_Pinup03.glb", 0.52f, 0.66f, KlamathPropCategory.Signage, "Pin-up Poster", YawRadians: 0f, HeightOffset: 1.42f, WallMounted: true, PreserveNativeScale: true);
            case "elvis":
                return new(SignDir + "Kla_Item_ElvisPainting.glb", 0.48f, 0.61f, KlamathPropCategory.Signage, "Velvet Elvis Painting", YawRadians: -MathF.PI * 0.25f, HeightOffset: 0.02f, PreserveNativeScale: true);
        }

        // --- 2. High Fidelity Classic Fallout Prop Pack + Vault 13 Props ---
        if (s is "bed3" or "bed4" or "bed5" or "bed6" or "bed7" or "bed8" or "aybed1")
            return new(PropsDir + "Kla_Classic_BedWood.glb", 1.75f, 0.78f, KlamathPropCategory.Furniture, "Bed", YawRadians: (s is "bed3" or "bed6") ? HalfPi : 0f);
        if (s is "ss120" or "ss122" or "ss123")
            return new(PropsDir + "Kla_Classic_BedStone.glb", 1.85f, 0.92f, KlamathPropCategory.Furniture, "Bed", YawRadians: s == "ss123" ? HalfPi : 0f);
        if (s is "bed1" or "bed2")
            return new(PropsDir + "Kla_Prop_OldMattress.glb", 1.55f, 0.24f, KlamathPropCategory.Furniture, "Old Mattress", YawRadians: s == "bed2" ? HalfPi : 0f);

        if (s is "table1" or "table2" or "table3" or "table4" or "table5" or "table7")
            return new(PropsDir + "Kla_Classic_TableRound.glb", 1.10f, 0.74f, KlamathPropCategory.Furniture, "Round Table");
        if (s is "ltable3" or "ltable4" or "ltable5" or "ltable6" or "bvs26" or "bvs28" or "tblmetl2" or "tblrust4" or "tbl1000" or "tbl2000" or "tbl3000")
            return new(PropsDir + "Kla_Prop_OfficeDesk.glb", 1.45f, 0.76f, KlamathPropCategory.Furniture, "Table", YawRadians: (s is "ltable4" or "ltable6" or "tbl2000") ? HalfPi : 0f);
        if (s is "desk1" or "mdesk1" or "mdesk2")
            return new(PropsDir + "Kla_Prop_OfficeDesk.glb", 1.60f, 0.78f, KlamathPropCategory.Container, "Office Desk", YawRadians: s == "mdesk2" ? HalfPi : 0f);

        if (s is "char05" or "char06")
            return new(PropsDir + "Kla_Classic_TireCouch.glb", 1.75f, 1.05f, KlamathPropCategory.Furniture, "Couch", YawRadians: s == "char05" ? HalfPi : 0f);
        if (s is "chair1" or "chair2" or "chair3" or "chair9" or "char01" or "char03" or "char04" or "bvs03"
            or "ss104" or "ss105" or "ss108" or "ss109" or "ss110" or "ss112" or "ss114" or "ss118")
            return new(PropsDir + "Kla_Classic_ChairMetal.glb", 0.65f, 0.88f, KlamathPropCategory.Furniture, "Chair", YawRadians: (v % 4) * HalfPi);
        if (s == "ss101")
            return new(PropsDir + "Kla_Classic_StoneBench.glb", 1.35f, 0.45f, KlamathPropCategory.Furniture, "Bench");

        if (s == "bar01")
            return new(PropsDir + "Kla_Prop_BarCounter.glb", 3.40f, 1.05f, KlamathPropCategory.Furniture, "Bar Counter", YawRadians: HalfPi);
        if (s == "fridge")
            return new(PropsDir + "Kla_Prop_Fridge.glb", 0.90f, 1.75f, KlamathPropCategory.Container, "Refrigerator");
        if (s is "tub1" or "tub2")
            return new(s == "tub1" ? PropsDir + "Kla_Prop_BathtubBroken.glb" : PropsDir + "Kla_Prop_Bathtub.glb", 1.75f, 0.78f, KlamathPropCategory.Furniture, "Bathtub", YawRadians: s == "tub1" ? HalfPi : 0f);
        if (s is "toilet1" or "toilet2" or "toilet5")
            return new(PropsDir + "Kla_Prop_Toilet.glb", 0.72f, 1.15f, KlamathPropCategory.Furniture, "Toilet", YawRadians: s == "toilet2" ? HalfPi : 0f);
        if (s is "bath01" or "bath02")
            return new(PropsDir + "Kla_Prop_CrackedMirror.glb", 0.68f, 0.75f, KlamathPropCategory.Furniture, "Mirror", YawRadians: s == "bath02" ? -HalfPi : 0f, HeightOffset: 1.32f, WallMounted: true);

        if (s == "sstove1")
            return new(PropsDir + "Kla_V13_Stove01.glb", 1.25f, 2.05f, KlamathPropCategory.Furniture, "Wood Stove", EmitWarmLight: true);
        if (s == "sstove2")
            return new(PropsDir + "Kla_V13_Stove02.glb", 1.25f, 2.05f, KlamathPropCategory.Furniture, "Wood Stove", EmitWarmLight: true);

        // Street fixtures & lighting
        if (s is "wlamp3" or "wlamp7")
            return new(PropsDir + "Kla_Classic_WallLamp.glb", 0.55f, 0.75f, KlamathPropCategory.StreetFixture, "Wall Lamp", YawRadians: s == "wlamp3" ? -HalfPi : 0f, HeightOffset: 1.72f, EmitWarmLight: true, WallMounted: true);
        if (s == "mailbx")
            return new(PropsDir + "Kla_Classic_Mailbox.glb", 0.65f, 1.05f, KlamathPropCategory.StreetFixture, "Mailbox", YawRadians: -HalfPi);
        if (s == "firehy")
            return new(PropsDir + "Kla_Classic_FireHydrant.glb", 0.48f, 0.82f, KlamathPropCategory.StreetFixture, "Fire Hydrant");
        if (s == "woodfire")
            return new(PropsDir + "Kla_Classic_FirePit.glb", 1.45f, 0.34f, KlamathPropCategory.StreetFixture, "Fire Pit", EmitWarmLight: true, AnimatedFlame: true);
        if (s is "strlit4" or "strlit5")
            return new(PropsDir + "Kla_Classic_StreetLightV1.glb", 1.25f, 2.95f, KlamathPropCategory.StreetFixture, "Street Light", YawRadians: s == "strlit5" ? MathF.PI : 0f, EmitWarmLight: true);
        if (s is "strlit6" or "strlit7")
            return new(PropsDir + "Kla_Classic_StreetLightV2.glb", 0.65f, 2.90f, KlamathPropCategory.StreetFixture, "Street Light", EmitWarmLight: true);
        if (s is "strlit2" or "strlit3")
            return new(PropsDir + "Kla_Classic_StreetLightV4.glb", 0.65f, 2.75f, KlamathPropCategory.StreetFixture, "Street Light", EmitWarmLight: true);
        if (s == "flamp5")
            return new(PropsDir + "Kla_Classic_LampPostV1.glb", 0.72f, 2.65f, KlamathPropCategory.StreetFixture, "Lamp Post", EmitWarmLight: true);
        if (s is "strsign1" or "arrow5")
            return new(PropsDir + "Kla_Classic_StreetSignPost.glb", 0.65f, 2.60f, KlamathPropCategory.StreetFixture, "Signpost");
        if (s is "stop1" or "stop2")
            return new(PropsDir + "Kla_Prop_StopSign.glb", 0.68f, 2.15f, KlamathPropCategory.StreetFixture, "Stop Sign", YawRadians: s == "stop2" ? -HalfPi : 0f);
        if (s is "newsp1" or "newsp6")
            return new(PropsDir + "Kla_Classic_Mailbox.glb", 0.62f, 1.04f, KlamathPropCategory.StreetFixture, "Newspaper Dispenser", YawRadians: s == "newsp6" ? -HalfPi : 0f);
        if (s == "trashcn")
            return new(PropsDir + "Kla_Prop_TrashCan.glb", 0.68f, 1.10f, KlamathPropCategory.StreetFixture, "Trash Can");

        // Vehicles & carts
        if (s == "car5")
            return new((v & 1) == 0 ? PropsDir + "Kla_V13_CarWreck01.glb" : PropsDir + "Kla_V13_CoupeWreck.glb", 4.60f, 1.55f, KlamathPropCategory.Vehicle, "Car Wreck", YawRadians: (v & 1) == 0 ? 0.35f : -0.45f);
        if (s == "cart1")
            return new((v & 1) == 0 ? PropsDir + "Kla_Classic_BrahminCart.glb" : PropsDir + "Kla_Classic_WheelBarrow.glb", (v & 1) == 0 ? 3.20f : 1.55f, 1.20f, KlamathPropCategory.Vehicle, "Cart", YawRadians: 0.4f);

        // Containers & Shelves
        if (s == "footlkr1")
            return new(PropsDir + "Kla_Classic_MilitaryBox.glb", 0.90f, 0.72f, KlamathPropCategory.Container, "Footlocker");
        if (s == "dresr3")
            return new(PropsDir + "Kla_Prop_Dresser.glb", 1.35f, 0.95f, KlamathPropCategory.Container, "Dresser");
        if (s is "bokcas2" or "bokcas3" or "bokcas5" or "bokcas6" or "bokcas7" or "bkshlf3" or "bkshlf4" or "bkshlf5" or "bkshlf6")
            return new((v & 1) == 0 ? PropsDir + "Kla_Prop_Bookcase.glb" : PropsDir + "Kla_Prop_BookcaseBroken.glb", 1.25f, 1.72f, KlamathPropCategory.Container, "Bookcase", YawRadians: (s is "bokcas2" or "bokcas5" or "bkshlf3") ? MathF.PI : -HalfPi);
        if (s == "locker5")
            return new(PropsDir + "Kla_Prop_Locker.glb", 0.56f, 2.00f, KlamathPropCategory.Container, "Metal Locker", YawRadians: -HalfPi);
        if (s is "wshelv1" or "sttools" or "tbltop11")
            return new(PropsDir + "Kla_Prop_CounterCabinet.glb", 0.95f, 0.85f, KlamathPropCategory.Container, "Shelves");

        // Tires, Barrels, Crates, Junk
        if (s is "tirs002" or "tire003")
            return new(PropsDir + "Kla_Prop_TireSingle.glb", 0.68f, 0.24f, KlamathPropCategory.Clutter, "Tire", YawRadians: (v % 6) * 0.5f);
        if (s is "tire004" or "tire006")
            return new(PropsDir + "Kla_Prop_TirePile.glb", 1.55f, 0.95f, KlamathPropCategory.Clutter, "Tire Pile", YawRadians: (v % 4) * HalfPi);
        if (s == "barrel")
            return new(ArroyoOverhaulDir + "ArroyoWoodBarrel.glb", 0.66f, 0.94f, KlamathPropCategory.StreetFixture, "Burning Barrel", EmitWarmLight: true, AnimatedFlame: true);
        if (s.StartsWith("barrel", StringComparison.Ordinal) || s.StartsWith("brl", StringComparison.Ordinal))
            return new(ArroyoOverhaulDir + "ArroyoWoodBarrel.glb", 0.64f, 0.90f, KlamathPropCategory.Clutter, "Barrel");
        if (s.StartsWith("boxes", StringComparison.Ordinal) || s.StartsWith("crate", StringComparison.Ordinal))
            return new(ArroyoOverhaulDir + "ArroyoWoodCrate.glb", 0.88f, 0.80f, KlamathPropCategory.Clutter, "Crate", YawRadians: (v % 4) * 0.4f);
        if (s is "junk5" or "njunk4")
            return new((v & 1) == 0 ? ArroyoOverhaulDir + "ArroyoRubblePile01.glb" : ArroyoOverhaulDir + "ArroyoRubblePile02.glb", 1.75f, 0.72f, KlamathPropCategory.Clutter, "Junk Pile", YawRadians: (v & 1) == 0 ? 0.3f : -0.5f);
        if (s.StartsWith("junk", StringComparison.Ordinal) || s.StartsWith("njunk", StringComparison.Ordinal) || s.StartsWith("trash", StringComparison.Ordinal))
            return new((v & 1) == 0 ? ArroyoOverhaulDir + "ArroyoRubblePile01.glb" : ArroyoOverhaulDir + "ArroyoRubblePile02.glb", 1.05f, 0.45f, KlamathPropCategory.Clutter, "Junk", YawRadians: (v % 6) * 1.04f);

        // Crops, Flora, Trees, Hay & Small Rocks
        if (s.StartsWith("corn", StringComparison.Ordinal))
            return new((v % 3) == 0 ? ArroyoOverhaulDir + "ArroyoMaizeWithered.glb" : ArroyoOverhaulDir + "ArroyoMaizeHealthy.glb", 0.85f, 1.55f, KlamathPropCategory.Flora, "Corn", YawRadians: (v % 6) * 1.04f);
        if (s is "cab1" or "cab2")
            return new(ArroyoOverhaulDir + "ArroyoGourd.glb", 0.62f, 0.36f, KlamathPropCategory.Flora, "Cabbage", YawRadians: (v % 6) * 1.04f);
        if (s.StartsWith("maryj", StringComparison.Ordinal))
            return new((v & 1) == 0 ? ArroyoOverhaulDir + "ArroyoDatura.glb" : ArroyoOverhaulDir + "ArroyoDaturaBig.glb", 0.72f, 0.78f, KlamathPropCategory.Flora, "Wild Plant", YawRadians: (v % 6) * 1.04f);
        if (s == "bush3")
            return new((v & 1) == 0 ? ArroyoOverhaulDir + "ArroyoCreosoteSm.glb" : ArroyoOverhaulDir + "ArroyoSagebrush.glb", 0.95f, 0.75f, KlamathPropCategory.Flora, "Bush", YawRadians: (v % 6) * 1.04f);
        if (s.StartsWith("tree", StringComparison.Ordinal))
            return new((v % 3) switch
            {
                0 => ArroyoOverhaulDir + "ArroyoTreeDeadA.glb",
                1 => ArroyoOverhaulDir + "ArroyoTreeCanyonB.glb",
                _ => ArroyoOverhaulDir + "ArroyoTreeCedarA.glb"
            }, 2.40f, 3.60f, KlamathPropCategory.Flora, "Tree", YawRadians: (v % 6) * 1.04f);
        if (s.StartsWith("haybed", StringComparison.Ordinal))
            return new(ArroyoRevampDir + "ArroyoHayPile.glb", 1.20f, 0.32f, KlamathPropCategory.Clutter, "Haybed", YawRadians: (v % 6) * 1.04f);
        if (s is "weed01" or "weed02" or "weed03" or "weed04" or "weed07" or "weed14" or "weed24" or "weed25" or "weed26")
            return new((v & 1) == 0 ? ArroyoOverhaulDir + "ArroyoGrassCluster01.glb" : ArroyoOverhaulDir + "ArroyoGrassCluster02.glb", 0.68f, 0.42f, KlamathPropCategory.Flora, "Dry Grass", YawRadians: (v % 6) * 1.04f);
        if (s is "eggs5" or "eggs6" or "eggs7" or "roks" or "roks2" or "roks3")
            return new((v % 4) switch
            {
                0 => ArroyoOverhaulDir + "ArroyoBoulder01.glb",
                1 => ArroyoOverhaulDir + "ArroyoBoulder02.glb",
                2 => ArroyoOverhaulDir + "ArroyoBoulder03.glb",
                _ => ArroyoOverhaulDir + "ArroyoBoulder04.glb"
            }, 0.34f, 0.16f, KlamathPropCategory.Clutter, "Small Rocks", YawRadians: (v % 6) * 1.04f);
        if (s.StartsWith("rock", StringComparison.Ordinal) || s.StartsWith("drock", StringComparison.Ordinal) || s == "weed09")
            return new((v & 1) == 0 ? ArroyoOverhaulDir + "ArroyoBoulder01.glb" : ArroyoOverhaulDir + "ArroyoBoulder03.glb", 0.85f, 0.42f, KlamathPropCategory.Clutter, "Rocks", YawRadians: (v % 6) * 1.04f);
        if (s is "weed05" or "weed08" or "weed17")
            return new(ArroyoOverhaulDir + "ArroyoRubblePile01.glb", 0.82f, 0.30f, KlamathPropCategory.Clutter, "Debris", YawRadians: (v % 6) * 1.04f);

        // Interior pottery, bones, rugs, tools
        if (s.StartsWith("pot", StringComparison.Ordinal) || s.StartsWith("arcanm", StringComparison.Ordinal) || s == "bucket1")
            return new((v & 1) == 0 ? ArroyoOverhaulDir + "ArroyoClayPot01.glb" : ArroyoOverhaulDir + "ArroyoClayPot02.glb", 0.46f, 0.52f, KlamathPropCategory.Clutter, "Pot");
        if (s == "vase1")
            return new(ArroyoRevampDir + "ArroyoTallClayJar.glb", 0.38f, 0.62f, KlamathPropCategory.Clutter, "Vase");
        if (s is "bowl1" or "bowl2")
            return new(ArroyoRevampDir + "ArroyoShallowBowl.glb", 0.38f, 0.16f, KlamathPropCategory.Clutter, "Bowl");
        if (s is "arbones" or "bone05")
            return new(ContainersDir + "BonesRibCagePelvis.glb", 0.85f, 0.32f, KlamathPropCategory.Clutter, "Bones");
        if (s == "rug2")
            return new(ArroyoOverhaulDir + "ArroyoRug01.glb", 1.75f, 0.025f, KlamathPropCategory.Clutter, "Rug", TintEarthBrown: true);
        if (s is "gbridge1" or "brace1" or "brace2")
            return new(ArroyoOverhaulDir + "ArroyoGardenPlanks.glb", 1.60f, 0.18f, KlamathPropCategory.Clutter, "Wood Planks");
        if (s is "rake1" or "rake3")
            return new(ArroyoOverhaulDir + "ArroyoShovel.glb", 0.32f, 1.25f, KlamathPropCategory.Clutter, "Tool");

        // Brahmin pen dung / organic mire (earth-brown tinted, never neon toxic green)
        if (s.StartsWith("mstr", StringComparison.Ordinal))
            return new(ArroyoOverhaulDir + "ArroyoRadGooSplat.glb", 0.85f, 0.05f, KlamathPropCategory.Clutter, "Mire", TintEarthBrown: true);

        // Decals, ambient insects/smoke, flat dirt spots -> suppress cylinder stand-ins cleanly
        if (s.StartsWith("weed", StringComparison.Ordinal) || s.StartsWith("flies", StringComparison.Ordinal)
            || s.StartsWith("smoke", StringComparison.Ordinal) || s.StartsWith("graf", StringComparison.Ordinal)
            || s.StartsWith("arwlsc", StringComparison.Ordinal) || s.StartsWith("ripsign", StringComparison.Ordinal)
            || s.StartsWith("dedbrom", StringComparison.Ordinal))
            return new("", 0f, 0f, KlamathPropCategory.SuppressOnly, "Ground Detail");

        return null;
    }
}
