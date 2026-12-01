using System;
using System.Collections.Generic;
using System.Linq;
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
    bool PreserveNativeScale = false,
    bool FaceNearestStreet = false,
    bool SnapBackToWall = false,
    bool SnapHeadboardToWall = false,
    bool PlaceAtSidewalkCurb = false,
    bool AvoidWallClip = false,
    bool SuppressOnAsphaltOrInterior = false,
    float TiltRollRadians = 0f,
    string? GoreSet = null,
    bool LayFlatOnBack = false);

/// <summary>
/// Pure .NET planned prop placement produced after multi-tile furniture/wreck pair fusion
/// (<c>ss122</c>, <c>ss123</c>, <c>ltable3+4</c>, <c>ltable5+6</c>, <c>mdesk1+2</c>, <c>bkshlf3+4</c>, <c>bkshlf5+6</c>, <c>car5</c>)
/// and same-tile clutter deduplication.
/// </summary>
public sealed record KlamathPlannedProp(
    PreviewObject Primary,
    string ArtStem,
    GroundPoint Position,
    KlamathPropSpec Spec,
    string[] CoveredKeys);

/// <summary>
/// Pure .NET catalog mapping every verified Fallout 2 FRM/PID in Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9)
/// to authentic Fallout 4 / FO3 / FNV / Classic Fallout 3D prop, corral, cinderblock, and classic slaughterhouse gore GLBs.
/// </summary>
public static class KlamathSceneryCatalog
{
    public const int DowntownMapId = 9;
    public const int MallMapId = 10;
    public const int PigRatPid = 0x01000070;

    public const string ArchDir = "res://Assets/Klamath/Downtown/Architecture/";
    public const string KitV2Dir = "res://Assets/Klamath/Downtown/Architecture/KitV2/";
    public const string PropsDir = "res://Assets/Klamath/Downtown/Props/";
    public const string MallDir = "res://Assets/Klamath/Mall/";
    public const string SignDir = "res://Assets/Klamath/Downtown/Signage/";
    public const string CreaturesDir = "res://Assets/Klamath/Downtown/Creatures/";

    private const string ArroyoOverhaulDir = "res://Assets/Arroyo/Overhaul/";
    private const string ArroyoRevampDir = "res://Assets/Arroyo/Revamp/";
    private const string ContainersDir = "res://Assets/Containers/";
    private const string TempleTorchAsset = "res://Assets/TempleOfTrials/Godot_Cega_Inca_glTF/Tocha_Parede_atorch4.gltf";

    private const float HalfPi = MathF.PI * 0.5f;

    public static bool IsKlamathDowntownMap(int mapId) => mapId == DowntownMapId;
    public static bool IsKlamathMallMap(int mapId) => mapId == MallMapId;
    public static bool IsKlamathUrbanMap(int mapId) => mapId is DowntownMapId or MallMapId;

    public static string? CornerModuleAsset(KlamathCornerKind kind) => kind switch
    {
        // V3/V4/V6 corners rebuilt from the upscaled Fallout 2 ornaments; the V2 sources stay next to them.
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
        KlamathOpeningKind.WarehouseWindow => MallDir + "Kla_Mall_WarehouseWindow.glb",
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

    // FO4 campfire (the slaughterhouse gore is in Fo4GoreCatalog)
    public const string Fo4CampfireAsset = "res://Assets/Props/Fo4Campfire/CampFireMed01_Off_NoSkirt.glb";
    /// <summary>CampFireMed01_Off_NoSkirt bounds (FO4 units, Y up): widest 100.94 across, lowest point 3.71 (the logs);
    /// the ash mound of the full model, left out, tops out at 13.66.</summary>
    public const float Fo4CampfireWidthUnits = 100.9375f, Fo4CampfireBottomUnits = 3.71484375f, Fo4CampfireGroundUnits = 13.6640625f;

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

    /// <summary>Resolves authentic square-timber corral posts/rails, FO4 chain-link security fences, alternating concrete cinderblock column, and ruins.</summary>
    public static string WallModuleAsset(KlamathWallStyle style, KlamathWallPieceKind kind, int seed)
    {
        if (kind == KlamathWallPieceKind.ChainlinkPanel)
            return MallDir + "Kla_Mall_Chainlink_Straight.glb";
        if (kind == KlamathWallPieceKind.ChainlinkDamaged)
            return MallDir + "Kla_Mall_Chainlink_Damaged.glb";
        if (kind == KlamathWallPieceKind.ChainlinkPost)
            return MallDir + "Kla_Mall_Chainlink_Post.glb";
        if (kind == KlamathWallPieceKind.FenceRail)
            return ArchDir + "Kla_Corral_Rail.glb";
        if (kind == KlamathWallPieceKind.FencePost)
            return ArchDir + "Kla_Corral_Post.glb";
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
        KlamathRoofStyle.WarehouseMetal => ArchDir + "Kla_Roof_FlatWoodMetal.glb",
        _ => ArchDir + "Kla_Roof_FlatWoodMetal.glb"
    };

    public static string DoorAsset(string artName, bool isFenceGate)
    {
        if (isFenceGate) return ArchDir + "Kla_Corral_Gate.glb";
        string s = (artName ?? "").ToLowerInvariant();
        if (s.StartsWith("wdoor", StringComparison.Ordinal) || s.StartsWith("door1", StringComparison.Ordinal))
            return s.EndsWith("1", StringComparison.Ordinal) || s.EndsWith("3", StringComparison.Ordinal) || s.EndsWith("4", StringComparison.Ordinal)
                ? ArchDir + "Kla_Door_HotelWood.glb"
                : ArchDir + "Kla_Door_WoodInterior.glb";
        if (s.StartsWith("wareh13", StringComparison.Ordinal))
            return MallDir + "Kla_Mall_GarageDoor.glb";
        if (s.StartsWith("necdoor", StringComparison.Ordinal) || s.StartsWith("doorb06", StringComparison.Ordinal)
            || s.StartsWith("doorb07", StringComparison.Ordinal) || s.StartsWith("wareh11", StringComparison.Ordinal)
            || s.StartsWith("wareh12", StringComparison.Ordinal))
            return ArchDir + "Kla_Door_CommercialMetal.glb";
        return ArchDir + "Kla_Door_Metal01.glb";
    }

    /// <summary>Resolves a Klamath Downtown scenery, container, or ground-item FRM to its verified 3D prop spec.</summary>
    public static KlamathPropSpec? TryResolveProp(string artName, int tileSeed)
    {
        if (string.IsNullOrWhiteSpace(artName)) return null;
        string s = StripFrm(artName);
        if (s == "block" || s.StartsWith("block", StringComparison.Ordinal)) return null;

        int v = Math.Abs(tileSeed);

        // --- 1. Exclusive Klamath Downtown 3D Signage, Posters & Velvet Elvis (Verified vs GECKO RPU!) ---
        switch (s)
        {
            case "klasign1":
                return new(SignDir + "Kla_Sign_TrapperTown.glb", 1.88f, 1.06f, KlamathPropCategory.Signage, "Trapper Town Sign", YawRadians: 0f, HeightOffset: 0.98f, WallMounted: true, PreserveNativeScale: false);
            case "sign04":
                return new(SignDir + "Kla_Sign_Guns.glb", 1.38f, 0.92f, KlamathPropCategory.Signage, "Guns Sign", YawRadians: 0f, HeightOffset: 0.88f, WallMounted: true, PreserveNativeScale: true);
            case "sign08":
                return new(SignDir + "Kla_Sign_CrimsonCaravan.glb", 2.38f, 0.84f, KlamathPropCategory.Signage, "Crimson Caravan Sign", YawRadians: 0f, HeightOffset: 1.02f, WallMounted: true, PreserveNativeScale: true);
            case "bucksign":
                return new(SignDir + "Kla_Sign_BucknerHouse.glb", 1.72f, 1.05f, KlamathPropCategory.Signage, "Buckner House Sign", YawRadians: -HalfPi, HeightOffset: 1.24f, WallMounted: true, PreserveNativeScale: true);
            case "klasign2":
                return new(SignDir + "Kla_Sign_GoldenGecko.glb", 1.95f, 1.20f, KlamathPropCategory.Signage, "Golden Gecko Sign", YawRadians: 0f, HeightOffset: 0.92f, WallMounted: true, PreserveNativeScale: true);
            case "klasign3":
                return new(SignDir + "Kla_Sign_Bathhouse.glb", 1.48f, 0.56f, KlamathPropCategory.Signage, "Bathhouse Sign", YawRadians: 0f, HeightOffset: 1.06f, WallMounted: true, PreserveNativeScale: true);
            case "vicsign":
                return new(SignDir + "Kla_Sign_Vics.glb", 0.86f, 0.82f, KlamathPropCategory.Signage, "Vic's Traders Sign", YawRadians: -HalfPi, HeightOffset: 0.94f, WallMounted: true, PreserveNativeScale: true);
            case "bladsign":
                return new(SignDir + "Kla_Sign_BladesRazors.glb", 2.55f, 1.64f, KlamathPropCategory.Signage, "Blades Razors Billboard", YawRadians: 0f, HeightOffset: 0.40f, WallMounted: true, PreserveNativeScale: true);
            case "posts":
                return new(SignDir + "Kla_Sign_BulletinBoard.glb", 0.78f, 1.24f, KlamathPropCategory.Signage, "Klamath Bulletin Board", YawRadians: -MathF.PI * 0.22f, HeightOffset: 0f, PreserveNativeScale: true);
            case "wantsign":
                return new(SignDir + "Kla_Sign_Wanted.glb", 0.82f, 1.14f, KlamathPropCategory.Signage, "Wanted Poster", YawRadians: 0f, HeightOffset: 1.00f, WallMounted: true, PreserveNativeScale: false);
            case "girlp005":
                return new(SignDir + "Kla_Poster_Pinup01.glb", 1.12f, 1.52f, KlamathPropCategory.Signage, "Pin-up Poster", YawRadians: 0f, HeightOffset: 0.72f, WallMounted: true, PreserveNativeScale: false);
            case "girlp011":
                return new(SignDir + "Kla_Poster_Pinup02.glb", 1.08f, 1.52f, KlamathPropCategory.Signage, "Pin-up Poster", YawRadians: 0f, HeightOffset: 0.72f, WallMounted: true, PreserveNativeScale: false);
            case "girlp017":
                return new(SignDir + "Kla_Poster_Pinup03.glb", 1.12f, 1.50f, KlamathPropCategory.Signage, "Pin-up Poster", YawRadians: 0f, HeightOffset: 0.72f, WallMounted: true, PreserveNativeScale: false);
            case "ripsign2":
                return new(SignDir + "Kla_Poster_Ripper.glb", 1.12f, 1.58f, KlamathPropCategory.Signage, "Ripper Poster", YawRadians: 0f, HeightOffset: 0.70f, WallMounted: true, PreserveNativeScale: false);
            case "elvis":
                return new(SignDir + "Kla_Item_ElvisPainting.glb", 0.68f, 0.05f, KlamathPropCategory.Signage, "Velvet Elvis Painting", YawRadians: -MathF.PI * 0.18f, HeightOffset: 0.025f, PreserveNativeScale: true, AvoidWallClip: true);
        }

        // --- 2. Authentic Fallout 2 Beds, Real FO4 Dirty Floor Mattress & Bedrolls (Reviews 4, 6 & 10) ---
        if (s is "bed1" or "bed2")
            return new(PropsDir + "Kla_Prop_FloorDoubleBed.glb", 1.94f, 0.30f, KlamathPropCategory.Furniture, "Dirty Floor Mattress", YawRadians: s == "bed2" ? -HalfPi : 0f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s is "bed3" or "bed4")
            return new(PropsDir + "Kla_Prop_SleepingBag.glb", 1.48f, 0.20f, KlamathPropCategory.Furniture, "Bedroll", YawRadians: s == "bed4" ? 0f : HalfPi, AvoidWallClip: true);
        // Exact FO2 FRM headboard walls: bed5/bed7/aybed1/ss122/ss123 -> North Wall(X) (Yaw 0, facing +Z); bed6/bed8/ss120 -> East Wall(Z) (Yaw -HalfPi, facing -X)!
        if (s is "bed5" or "bed6" or "bed7" or "bed8" or "aybed1")
            return new(PropsDir + "Kla_Classic_BedWood.glb", 1.96f, 0.72f, KlamathPropCategory.Furniture, "Bed", YawRadians: (s is "bed6" or "bed8") ? -HalfPi : 0f, PreserveNativeScale: true, SnapHeadboardToWall: true);
        if (s == "ss120")
            return new(PropsDir + "Kla_Classic_BedWood.glb", 2.02f, 0.72f, KlamathPropCategory.Furniture, "Double Bed", YawRadians: -HalfPi, PreserveNativeScale: true, SnapHeadboardToWall: true);
        if (s == "ss122")
            return new(PropsDir + "Kla_Classic_BedWood.glb", 2.02f, 0.72f, KlamathPropCategory.Furniture, "Double Bed", YawRadians: 0f, PreserveNativeScale: true, SnapHeadboardToWall: true);
        if (s == "ss123")
            return new(PropsDir + "Kla_Classic_BedStone.glb", 2.15f, 0.80f, KlamathPropCategory.Furniture, "Double Bed", YawRadians: 0f, PreserveNativeScale: true, SnapHeadboardToWall: true);

        // --- 3. Authentic Fallout 2 Tables, Pool Table, Home Office Desk, Corner Computer Desk & Tabletop Container (Reviews 11, 21, 22, 23, 24, 25) ---
        // FO4 gore sets (Fo4GoreCatalog): the asset is the set's main piece, at its FO4 scale (width = its widest side).
        if (s == "table7")
            return new(Fo4GoreCatalog.Asset("IndustrialMetalTableLarge01"), 131.1f * 0.0128f, 10f, KlamathPropCategory.Furniture, "Butcher's Table", YawRadians: 0f, AvoidWallClip: true, GoreSet: Fo4GoreCatalog.ButcherTable.Name);
        if (s == "tbl1000")
            return new(PropsDir + "Kla_Classic_TableRound.glb", 1.02f, 0.74f, KlamathPropCategory.Furniture, "Round Table", AvoidWallClip: true);
        if (s == "tbl2000")
            return new(PropsDir + "Kla_Prop_CableSpool.glb", 0.80f, 0.68f, KlamathPropCategory.Furniture, "Spool Table", AvoidWallClip: true);
        if (s == "tbl3000")
            return new(PropsDir + "Kla_Prop_LargeMetalTable.glb", 2.36f, 0.82f, KlamathPropCategory.Furniture, "Metal Table", YawRadians: 0f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s is "ss101" or "bvs26" or "bvs28" or "tblmetl2" or "tblrust4")
            return new(PropsDir + "Kla_Prop_WoodDiningTable.glb", 1.46f, 0.76f, KlamathPropCategory.Furniture, "Wooden Table", YawRadians: (s is "bvs26" or "bvs28" or "tblrust4") ? HalfPi : 0f, AvoidWallClip: true);
        if (s is "ltable3" or "ltable4" or "ltable5" or "ltable6")
            return new(PropsDir + "Kla_Prop_LongTable.glb", 2.52f, 0.78f, KlamathPropCategory.Furniture, "Long Table", YawRadians: HalfPi, PreserveNativeScale: true, AvoidWallClip: true);
        if (s is "table1" or "table2")
            return new(PropsDir + "Kla_Classic_TableRound.glb", 0.98f, 0.72f, KlamathPropCategory.Furniture, "Table", AvoidWallClip: true);
        if (s == "table3")
            return new(PropsDir + "Kla_Prop_FallenPedestalTable.glb", 0.96f, 0.95f, KlamathPropCategory.Clutter, "Fallen Pedestal Table", YawRadians: 0.35f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s is "table4" or "table5")
            return new(PropsDir + "Kla_Prop_TableBrokenHalf.glb", 1.52f, 0.47f, KlamathPropCategory.Clutter, "Broken Table", YawRadians: s == "table4" ? 0.25f : -0.35f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "table6")
            return new(PropsDir + "Kla_Prop_LargeMetalTable.glb", 2.15f, 0.78f, KlamathPropCategory.Furniture, "Table", YawRadians: 0f, AvoidWallClip: true);
        if (s == "desk1")
            return new(PropsDir + "Kla_Prop_HomeOfficeDesk.glb", 1.56f, 0.80f, KlamathPropCategory.Container, "Office Desk", YawRadians: 0f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s is "desk2" or "desk2_b")
            return new(PropsDir + "Kla_Prop_HomeOfficeDesk.glb", 1.72f, 0.80f, KlamathPropCategory.Container, "Wooden Desk", YawRadians: HalfPi, PreserveNativeScale: true, AvoidWallClip: true);
        if (s is "mdesk1" or "mdesk2")
            return new(PropsDir + "Kla_Prop_CornerComputerDesk.glb", 2.08f, 1.32f, KlamathPropCategory.Container, "Computer Corner Desk", YawRadians: -HalfPi, PreserveNativeScale: true, SnapBackToWall: true);
        if (s is "tbltop11" or "tbltop03")
            return new(PropsDir + "Kla_Prop_TabletopContainer.glb", s == "tbltop03" ? 1.05f : 0.86f, 0.36f, KlamathPropCategory.Container, "Tabletop Supplies", YawRadians: s == "tbltop03" ? 0f : HalfPi, HeightOffset: 0.77f, PreserveNativeScale: true);

        // --- 4. Authentic Fallout 2 Wooden Chairs, Ruined Armchairs, Concrete Chairs & Tire Couches (Items 8, 15, 26, 37, 38, 39) ---
        if (s is "ss104" or "ss105" or "ss108" or "ss109" or "ss110" or "ss112" or "ss114" or "ss118")
        {
            // Verified mathematically against every table in SE House, Blades, Golden Gecko, Buckner & Bathhouse:
            // ss108/ss109 sit North of tables -> face South (+Z -> Yaw 0)
            // ss118 sits South of tables -> faces North (-Z -> Yaw PI)
            // ss104/ss105/ss110 sit West of tables -> face East (+X -> Yaw +PI/2)
            // ss112/ss114 sit East of tables -> face West (-X -> Yaw -PI/2)
            float chairYaw = s switch
            {
                "ss104" or "ss105" or "ss110" => HalfPi,
                "ss112" or "ss114" => -HalfPi,
                "ss118" => MathF.PI,
                _ => 0f
            };
            return new(PropsDir + "Kla_Prop_WoodChair.glb", 0.56f, 0.90f, KlamathPropCategory.Furniture, "Wooden Chair", YawRadians: chairYaw, AvoidWallClip: true);
        }
        if (s is "char05" or "char06")
            return new(PropsDir + "Kla_Classic_TireCouch.glb", 1.68f, 0.99f, KlamathPropCategory.Furniture, "Tire Couch", YawRadians: s == "char05" ? -HalfPi : 0f, PreserveNativeScale: true, SnapBackToWall: true);
        if (s is "chair1" or "chair2" or "chair3" or "chair4")
            return new(PropsDir + "Kla_Prop_RuinArmchair.glb", 0.98f, 0.77f, KlamathPropCategory.Furniture, "Old Armchair", YawRadians: s == "chair3" ? -HalfPi : 0f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "chair8")
            return new(PropsDir + "Kla_Prop_WoodDebrisTrash.glb", 0.85f, 0.38f, KlamathPropCategory.Clutter, "Broken Chair", YawRadians: (v % 4) * HalfPi, PreserveNativeScale: true, AvoidWallClip: true);
        if (s is "char02" or "char03" or "char04")
        {
            // char02 faces SE (+Z), char03 faces NE (+X), char04 faces NW (-Z) — verified against GECKO parking lot (IDs 194, 218, 216) & Bathhouse!
            float cYaw = s == "char03" ? HalfPi : (s == "char02" ? 0f : MathF.PI);
            return new(PropsDir + "Kla_Classic_ChairMetal.glb", 0.80f, 0.90f, KlamathPropCategory.Furniture, "Chair", YawRadians: cYaw, PreserveNativeScale: true, AvoidWallClip: true);
        }
        if (s == "necpew2")
            return new(MallDir + "Kla_Mall_ChurchPew.glb", 2.06f, 0.90f, KlamathPropCategory.Furniture, "Wooden Pew", YawRadians: -HalfPi, PreserveNativeScale: true, SnapBackToWall: true);
        if (s == "necpew3")
            return new(MallDir + "Kla_Mall_ChurchPewBroken.glb", 1.86f, 0.88f, KlamathPropCategory.Furniture, "Broken Wooden Pew", YawRadians: -HalfPi, PreserveNativeScale: true, SnapBackToWall: true);
        if (s is "chair9" or "bvs03" or "char01")
        {
            float oYaw = s == "char01" ? -HalfPi : 0f;
            return new(PropsDir + "Kla_Prop_OfficeChair.glb", 0.58f, 0.86f, KlamathPropCategory.Furniture, "Chair", YawRadians: oYaw, AvoidWallClip: true);
        }

        // --- 5. Alembic Still Table, Appliances, Bathhouse & Stoves (Items 10, 12, 15, 16) ---
        if (s == "bar01")
            return new(PropsDir + "Kla_Prop_StillTable.glb", 3.12f, 1.79f, KlamathPropCategory.Furniture, "Distillery Still Table", YawRadians: MathF.PI, PreserveNativeScale: true, SnapBackToWall: true);
        if (s == "fridge")
            return new(PropsDir + "Kla_Prop_Fridge.glb", 0.88f, 1.72f, KlamathPropCategory.Container, "Refrigerator", YawRadians: 0f, SnapBackToWall: true);
        if (s is "tub1" or "tub2")
            return new(s == "tub1" ? PropsDir + "Kla_Prop_BathtubBroken.glb" : PropsDir + "Kla_Prop_Bathtub.glb", s == "tub1" ? 1.84f : 1.68f, s == "tub1" ? 0.80f : 0.74f, KlamathPropCategory.Furniture, "Bathtub", YawRadians: s == "tub1" ? HalfPi : 0f, AvoidWallClip: true);
        if (s is "toilet1" or "toilet2" or "toilet5")
            return new(PropsDir + "Kla_Prop_Toilet.glb", 0.68f, 0.88f, KlamathPropCategory.Furniture, "Toilet", YawRadians: s == "toilet5" ? -HalfPi : 0f, PreserveNativeScale: true, SnapBackToWall: true);
        // bath01 (Buckner office East WallAxis.Z -> faces West -X = -HalfPi); bath02 (Bathhouse North WallAxis.X -> faces South +Z = 0)
        if (s is "bath01" or "bath02")
            return new(PropsDir + "Kla_Prop_CrackedMirror.glb", 0.69f, 0.75f, KlamathPropCategory.Furniture, "Mirror", YawRadians: s == "bath01" ? -HalfPi : 0f, HeightOffset: 1.32f, WallMounted: true, PreserveNativeScale: true);
        if (s == "sstove1")
            return new(PropsDir + "Kla_V13_Stove01.glb", 1.18f, 1.92f, KlamathPropCategory.Furniture, "Wood Stove", EmitWarmLight: true, AvoidWallClip: true);
        if (s == "sstove2")
            return new(PropsDir + "Kla_V13_Stove02.glb", 1.18f, 1.92f, KlamathPropCategory.Furniture, "Wood Stove", EmitWarmLight: true, AvoidWallClip: true);
        if (s == "sstove3")
            return new(PropsDir + "Kla_V13_Stove01.glb", 1.08f, 1.85f, KlamathPropCategory.Furniture, "Wood Stove", EmitWarmLight: true, AvoidWallClip: true);
        if (s == "cola")
            return new(MallDir + "Kla_Mall_NukaColaMachine.glb", 1.18f, 1.88f, KlamathPropCategory.Container, "Nuka-Cola Machine", YawRadians: 0f, SnapBackToWall: true);

        // --- 6. Classic Streetlamps, Curbside Hydrants, Mailbox, LampPost, Newsstand, Portals & Campfire (Items 5, 6, 11, 12, 13, 42) ---
        if (s is "wlamp3" or "wlamp7")
            return new(PropsDir + "Kla_Classic_WallLamp.glb", 0.52f, 0.72f, KlamathPropCategory.StreetFixture, "Wall Lamp", YawRadians: s == "wlamp3" ? -HalfPi : 0f, HeightOffset: 1.72f, EmitWarmLight: true, WallMounted: true);
        if (s == "atorch4")
            return new(TempleTorchAsset, 0.44f, 0.82f, KlamathPropCategory.StreetFixture, "Wall Torch", YawRadians: 0f, HeightOffset: 1.56f, EmitWarmLight: true, WallMounted: true);
        if (s == "traphol")
            return new(MallDir + "Kla_Mall_ManholeOpen.glb", 1.72f, 0.18f, KlamathPropCategory.StreetFixture, "Manhole", YawRadians: 0f, PreserveNativeScale: true);
        if (s == "hole2")
            return new(MallDir + "Kla_Mall_FloorHatchLadder.glb", 1.44f, 0.20f, KlamathPropCategory.StreetFixture, "Ladder", YawRadians: 0f, PreserveNativeScale: true);
        if (s == "mailbx")
            return new(PropsDir + "Kla_Classic_Mailbox.glb", 0.74f, 1.08f, KlamathPropCategory.StreetFixture, "Mailbox", YawRadians: 0f, PreserveNativeScale: true, SnapBackToWall: true);
        if (s == "firehy")
            return new(PropsDir + "Kla_Classic_FireHydrant.glb", 0.46f, 0.80f, KlamathPropCategory.StreetFixture, "Fire Hydrant", PlaceAtSidewalkCurb: true);
        // FO4's own campfire (Landscape\CampFireMed01_Off_NoSkirt.nif: the stone ring and logs, without the Commonwealth
        // ground disc around them) at the FO4 human's 0.0128 m per unit: 100.94 units across, the height left free so the
        // width sets that scale. FO4 rests it on its ash mound, whose top is 13.7 units up: the logs' feet (3.7) go under.
        if (s == "woodfire")
            return new(Fo4CampfireAsset, Fo4CampfireWidthUnits * 0.0128f, 10f, KlamathPropCategory.StreetFixture, "Campfire",
                HeightOffset: -(Fo4CampfireGroundUnits - Fo4CampfireBottomUnits) * 0.0128f, EmitWarmLight: true, AnimatedFlame: true);
        if (s is "strlit2" or "strlit3" or "strlit4" or "strlit6" or "strlit7")
            return new(PropsDir + "Kla_Classic_StreetLightV1.glb", 1.57f, 3.25f, KlamathPropCategory.StreetFixture, "Street Lamp", EmitWarmLight: true, PreserveNativeScale: true, FaceNearestStreet: true, PlaceAtSidewalkCurb: true);
        if (s == "junklit1")
            return new(PropsDir + "Kla_Classic_StreetLightV2.glb", 1.15f, 2.75f, KlamathPropCategory.StreetFixture, "Lamp Post", YawRadians: 0f, EmitWarmLight: true, AvoidWallClip: true);
        if (s == "strlit5")
            return new(PropsDir + "Kla_Prop_StreetLamp_BrokenStub.glb", 0.30f, 1.06f, KlamathPropCategory.StreetFixture, "Broken Lamp Post", EmitWarmLight: false, PreserveNativeScale: true, PlaceAtSidewalkCurb: true);
        if (s == "flamp5")
            return new(PropsDir + "Kla_Classic_LampPostV1.glb", 0.69f, 2.25f, KlamathPropCategory.Furniture, "Street Lamp Post", EmitWarmLight: true, PreserveNativeScale: true, AvoidWallClip: true);
        if (s is "strsign1" or "arrow1" or "arrow2" or "arrow3" or "arrow5")
        {
            bool mallArrow = s is "arrow1" or "arrow2" or "arrow3";
            return new(PropsDir + "Kla_Classic_StreetSignPost.glb", mallArrow ? 0.94f : 0.62f, mallArrow ? 2.65f : 2.48f, KlamathPropCategory.StreetFixture, "Signpost", YawRadians: s == "arrow1" ? -HalfPi : 0f);
        }
        if (s is "stop1" or "stop2")
            return new(PropsDir + "Kla_Prop_StopSign.glb", 0.65f, 2.10f, KlamathPropCategory.StreetFixture, "Stop Sign", YawRadians: s == "stop2" ? -HalfPi : 0f, PlaceAtSidewalkCurb: true);
        if (s is "newsp1" or "newsp3" or "newsp4" or "newsp5" or "newsp6")
        {
            float nYaw = s switch { "newsp3" or "newsp4" or "newsp5" => -HalfPi, "newsp6" => 0.15f, _ => -0.25f };
            return new(PropsDir + "Kla_Prop_NewsDispenser.glb", 0.66f, 1.18f, KlamathPropCategory.StreetFixture, "Newspaper Box", YawRadians: nYaw, PreserveNativeScale: true, AvoidWallClip: true);
        }
        if (s == "trashcn")
            return new(PropsDir + "Kla_Prop_TrashCan.glb", 0.62f, 0.98f, KlamathPropCategory.StreetFixture, "Trash Can", AvoidWallClip: true);

        // --- 7. Vehicles, Wrecked Cars, Highwayman & Farmers Wooden Wheelbarrow (Items 1, 18, 19) ---
        if (s == "carspec2")
            return new(MallDir + "Kla_Mall_Highwayman.glb", 5.05f, 1.56f, KlamathPropCategory.Vehicle, "Chrysalis Motors Highwayman", YawRadians: 0f, AvoidWallClip: true);
        if (s == "car1")
            return new(MallDir + "Kla_Mall_Car1_Sedan.glb", 4.25f, 1.65f, KlamathPropCategory.Vehicle, "Wrecked Sedan", YawRadians: 0f, AvoidWallClip: true);
        if (s == "car2b")
            return new(MallDir + "Kla_Mall_Car2b_Fastback.glb", 4.35f, 1.38f, KlamathPropCategory.Vehicle, "Wrecked Coupe", YawRadians: HalfPi, AvoidWallClip: true);
        if (s == "car4")
            return new(MallDir + "Kla_Mall_Car4_Roadster.glb", 4.05f, 1.32f, KlamathPropCategory.Vehicle, "Wrecked Roadster", YawRadians: HalfPi, AvoidWallClip: true);
        if (s == "truck2")
            return new(MallDir + "Kla_Mall_Truck2_Tanker.glb", 4.75f, 2.05f, KlamathPropCategory.Vehicle, "Wrecked Tanker Truck", YawRadians: HalfPi, AvoidWallClip: true);
        if (s == "car5")
            return new(PropsDir + "Kla_Prop_CarWreckHalf.glb", 3.15f, 1.05f, KlamathPropCategory.Vehicle, "Wrecked Car", YawRadians: 0.42f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "junk2")
            return new(PropsDir + "Kla_Prop_CarWreckBurnt.glb", 3.45f, 1.18f, KlamathPropCategory.Vehicle, "Burned Car Wreck", YawRadians: (v % 3) * 0.55f - 0.3f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "cart1")
            return new(PropsDir + "Kla_Classic_WheelBarrow.glb", 1.42f, 0.75f, KlamathPropCategory.Vehicle, "Wooden Wheelbarrow", YawRadians: 0f, PreserveNativeScale: true, AvoidWallClip: true);

        // --- 7b. Warehouse Scenery Windows & Roll-up Garage Doors (wareh01..13) ---
        if (s is "wareh01" or "wareh02" or "wareh03" or "wareh04")
            return new("", 0f, 0f, KlamathPropCategory.SuppressOnly, "Warehouse Window");
        if (s is "wareh05" or "wareh06" or "wareh13")
            return new(MallDir + (s == "wareh06" ? "Kla_Mall_GarageDoorDmg.glb" : "Kla_Mall_GarageDoor.glb"), 3.18f, 2.42f, KlamathPropCategory.StreetFixture, "Warehouse Roll-Up Door", YawRadians: 0f, HeightOffset: 0f, WallMounted: true);
        if (s is "wareh11" or "wareh12")
            return new(ArchDir + "Kla_Door_CommercialMetal.glb", 1.18f, 2.16f, KlamathPropCategory.StreetFixture, "Warehouse Door", YawRadians: s == "wareh12" ? -HalfPi : 0f, HeightOffset: 0f, WallMounted: true);

        // --- 8. Containers, FO4 Footlocker, Broken Dresser, Bookcases, Warehouse Metal Shelves, Lockers & Food Box ---
        if (s is "footlkr1" or "footlkr2")
            return new(PropsDir + "Kla_Prop_Footlocker.glb", 0.94f, 0.39f, KlamathPropCategory.Container, "Footlocker", YawRadians: s == "footlkr2" ? HalfPi : 0f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "dresr3")
            return new(PropsDir + "Kla_Prop_BrokenDresser.glb", 1.24f, 0.75f, KlamathPropCategory.Container, "Broken Dresser", PreserveNativeScale: true, SnapBackToWall: true);
        if (s == "bigbox2")
            return new(PropsDir + "Kla_Prop_FoodBoxSquare.glb", 0.38f, 0.24f, KlamathPropCategory.Clutter, "Food Box", YawRadians: (v % 4) * 0.42f, PreserveNativeScale: true);
        if (s is "bokcas2" or "bokcas3" or "bokcas5" or "bokcas6" or "bokcas7" or "bkshlf3" or "bkshlf4" or "bkshlf5" or "bkshlf6")
        {
            float bcYaw = (s is "bokcas6" or "bokcas7" or "bkshlf3" or "bkshlf4" or "bkshlf5" or "bkshlf6") ? -HalfPi : 0f;
            string asset = (s is "bokcas2" or "bokcas6") ? PropsDir + "Kla_Prop_BookcaseBroken.glb" : PropsDir + "Kla_Prop_Bookcase.glb";
            return new(asset, 1.22f, 1.72f, KlamathPropCategory.Container, "Bookcase", YawRadians: bcYaw, SnapBackToWall: true);
        }
        if (s == "bigshlf1")
            return new(MallDir + "Kla_Mall_MetalShelf02.glb", 2.25f, 2.02f, KlamathPropCategory.Furniture, "Warehouse Shelves", YawRadians: 0f, SnapBackToWall: true);
        if (s == "bigshlf4")
            return new(MallDir + "Kla_Mall_MetalShelf01.glb", 2.25f, 2.02f, KlamathPropCategory.Furniture, "Warehouse Shelves", YawRadians: HalfPi, AvoidWallClip: true);
        if (s is "locker5" or "locker6")
            return new(PropsDir + "Kla_Prop_Locker.glb", 0.58f, 1.98f, KlamathPropCategory.Container, "Metal Locker", YawRadians: s == "locker6" ? -HalfPi : 0f, SnapBackToWall: true);
        if (s == "walllkr2")
            return new(MallDir + "Kla_Mall_WallLocker.glb", 0.68f, 0.58f, KlamathPropCategory.Container, "Wall Locker", YawRadians: -HalfPi, HeightOffset: 1.25f, WallMounted: true);
        if (s == "wshelv1")
            return new(PropsDir + "Kla_Prop_Bookcase.glb", 1.58f, 1.75f, KlamathPropCategory.Container, "Wood Shelves", YawRadians: 0f, SnapBackToWall: true);
        if (s == "sttools")
            return new("", 0f, 0f, KlamathPropCategory.SuppressOnly, "Wall Tools");

        // --- 9. Rusted Metal Oil Drums, Burning Metal Barrel (PID 0x02000001), 2/3-Drum Stacks, Steel Barrels (brl1000/2000) & Slaughterhouse Blood Drums ---
        if (s is "barrel04" or "barrel05")
            return new(Fo4GoreCatalog.Asset("MetalBarrel01"), 53.2f * 0.0128f, 10f, KlamathPropCategory.Clutter, "Blood Barrel", YawRadians: (v % 6) * 1.04f, AvoidWallClip: true, GoreSet: Fo4GoreCatalog.BloodBarrel.Name);
        if (s == "barrel")
            return new(PropsDir + "Kla_Prop_OilDrum01.glb", 0.62f, 0.90f, KlamathPropCategory.Clutter, "Metal Drum", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "barrel4")
            return new(PropsDir + "Kla_Prop_OilDrumStack2.glb", 0.79f, 1.74f, KlamathPropCategory.Clutter, "Stacked Oil Drums", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "barrel5")
            return new(MallDir + "Kla_Mall_OilDrumStack3.glb", 0.88f, 2.67f, KlamathPropCategory.Clutter, "Stacked Oil Drums", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s is "brl1000" or "brl2000")
            return new((v & 1) == 0 ? PropsDir + "Kla_Prop_OilDrum01.glb" : PropsDir + "Kla_Prop_OilDrum02.glb", 0.62f, 0.90f, KlamathPropCategory.Clutter, "Metal Barrel", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s.StartsWith("barrel", StringComparison.Ordinal) || s.StartsWith("brl", StringComparison.Ordinal))
            return new((v & 1) == 0 ? PropsDir + "Kla_Prop_OilDrum01.glb" : PropsDir + "Kla_Prop_OilDrum02.glb", 0.62f, 0.90f, KlamathPropCategory.Clutter, "Oil Drum", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);

        // --- 10. Tires, Broken Crates, Cardboard Piles, Dirt/Trash Mounds, Big Junk, Car Parts & Pipe/Wood Scraps ---
        if (s == "tire003")
            return new(PropsDir + "Kla_Prop_TireSingle.glb", 0.74f, 0.22f, KlamathPropCategory.Clutter, "Tire", YawRadians: (v % 6) * 0.5f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "tirs002")
            return new(PropsDir + "Kla_Prop_TireGrass.glb", 1.22f, 0.52f, KlamathPropCategory.Clutter, "Tire in Grass", YawRadians: (v % 6) * 0.6f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s is "tire002" or "tire004")
            return new(PropsDir + "Kla_Prop_TireStack2.glb", 1.28f, 0.51f, KlamathPropCategory.Clutter, "Stacked Tires (2)", YawRadians: (v % 4) * HalfPi, PreserveNativeScale: true, AvoidWallClip: true);
        if (s is "tire001" or "tire006")
            return new(PropsDir + "Kla_Prop_TireStack3.glb", 1.21f, 0.67f, KlamathPropCategory.Clutter, "Stacked Tires (3)", YawRadians: (v % 4) * HalfPi, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "tirs000")
            return new(PropsDir + "Kla_Prop_TireStack3.glb", 1.24f, 0.92f, KlamathPropCategory.Clutter, "Stack of Tires", YawRadians: (v % 4) * HalfPi, AvoidWallClip: true);

        if (s == "weed07")
            return new(KlamathCanyonCatalog.DryScrubMoundAsset, 1.08f, 0.34f, KlamathPropCategory.Flora, "Dead Scrub", YawRadians: (v % 6) * 1.04f, AvoidWallClip: true);
        if (s == "weed08")
            return new(PropsDir + "Kla_Prop_DirtMoundTire.glb", 1.88f, 0.68f, KlamathPropCategory.Clutter, "Dirt Mound with Tire", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "weed05")
            return new(PropsDir + "Kla_Prop_DirtMoundBarrelDoor.glb", 2.15f, 0.92f, KlamathPropCategory.Clutter, "Debris Mound", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "weed09")
            return new(KlamathCanyonCatalog.PetrifiedWoodAsset, 1.25f, 0.28f, KlamathPropCategory.Clutter, "Petrified Wood", YawRadians: (v % 6) * 1.04f, AvoidWallClip: true);
        if (s == "weed15")
            return new(PropsDir + "Kla_Prop_MetalScrap_Med.glb", 1.24f, 0.34f, KlamathPropCategory.Clutter, "Scrap Metal", YawRadians: (v % 6) * 1.04f, AvoidWallClip: true);
        if (s is "weed11" or "weed12" or "weed13")
            return new(PropsDir + "Kla_Prop_DirtPlantMound.glb", 1.15f, 0.36f, KlamathPropCategory.Clutter, "Rubble & Dirt Pile", YawRadians: (v % 6) * 1.04f, AvoidWallClip: true, SuppressOnAsphaltOrInterior: true);
        if (s is "weed18" or "weed19" or "weed20" or "weed21" or "weed22" or "weed23")
            return new((v & 1) == 0 ? PropsDir + "Kla_Prop_TrashPile_A.glb" : PropsDir + "Kla_Prop_CobbleRubble.glb", 1.22f, 0.38f, KlamathPropCategory.Clutter, "Rubble Mound", YawRadians: (v % 6) * 1.04f, AvoidWallClip: true, SuppressOnAsphaltOrInterior: true);

        if (s == "boxes1")
            return new(PropsDir + "Kla_Prop_BrokenCrates_Lg.glb", 1.32f, 0.98f, KlamathPropCategory.Clutter, "Large Broken Crates", YawRadians: (v % 4) * HalfPi + 0.10f, PreserveNativeScale: false, AvoidWallClip: true);
        if (s is "boxes2" or "boxes4")
            return new(PropsDir + "Kla_Prop_BrokenCrates_Sm.glb", s == "boxes2" ? 1.06f : 0.96f, 0.48f, KlamathPropCategory.Clutter, "Broken Crates", YawRadians: (v % 4) * HalfPi + (s == "boxes4" ? HalfPi : 0f), PreserveNativeScale: false, AvoidWallClip: true);
        if (s == "boxes3")
            return new(PropsDir + "Kla_Prop_BrokenCrates_Sm.glb", 0.94f, 0.44f, KlamathPropCategory.Clutter, "Small Broken Crates", YawRadians: (v % 4) * HalfPi - 0.12f, PreserveNativeScale: false, AvoidWallClip: true);
        if (s == "njunk5")
            return new(PropsDir + "Kla_Prop_CardboardPileA.glb", 1.34f, 1.29f, KlamathPropCategory.Clutter, "Cardboard Boxes", YawRadians: (v % 4) * HalfPi, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "njunk6")
            return new(PropsDir + "Kla_Prop_CardboardPileB.glb", 1.24f, 1.22f, KlamathPropCategory.Clutter, "Cardboard Boxes", YawRadians: (v % 4) * HalfPi + 0.25f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "crate3")
            return new(PropsDir + "Kla_Prop_BrokenCrates_Sm.glb", 0.96f, 0.42f, KlamathPropCategory.Clutter, "Broken Crate", YawRadians: (v % 4) * 0.4f, AvoidWallClip: true);
        if (s.StartsWith("crate", StringComparison.Ordinal))
            return new(ArroyoOverhaulDir + "ArroyoWoodCrate.glb", 0.72f, 0.64f, KlamathPropCategory.Clutter, "Crate", YawRadians: (v % 4) * 0.4f, AvoidWallClip: true);

        // Leaning ruined bed mattresses (PID 0x0200010F/110/115) & paired leaning old wood boards (PID 0x02000111/112)
        if (s == "njunk1")
            return new(MallDir + "Kla_Mall_MattressLean_Wide.glb", 1.34f, 1.42f, KlamathPropCategory.Clutter, "Ruined Mattress", YawRadians: 0f, PreserveNativeScale: true, SnapBackToWall: true);
        if (s == "njunk2")
            return new(MallDir + "Kla_Mall_MattressLean_Twin.glb", 0.84f, 1.54f, KlamathPropCategory.Clutter, "Ruined Twin Mattress", YawRadians: -HalfPi, PreserveNativeScale: true, SnapBackToWall: true);
        if (s == "njunk3")
            return new(PropsDir + "Kla_Prop_FO4_WoodPlankPile.glb", 1.32f, 1.36f, KlamathPropCategory.Clutter, "Old Wood Boards", YawRadians: -HalfPi, PreserveNativeScale: true, SnapBackToWall: true);
        if (s == "njunk4")
            return new(PropsDir + "Kla_Prop_FO4_WoodPlankPile.glb", 1.32f, 1.36f, KlamathPropCategory.Clutter, "Old Wood Boards", YawRadians: 0f, PreserveNativeScale: true, SnapBackToWall: true);
        if (s == "njunk7")
            return new(MallDir + "Kla_Mall_MattressLean_Destroyed.glb", 0.96f, 1.58f, KlamathPropCategory.Clutter, "Destroyed Mattress", YawRadians: 0f, PreserveNativeScale: true, SnapBackToWall: true);
        if (s == "junk5")
            return new(PropsDir + "Kla_Prop_CarPartsA.glb", 1.65f, 0.80f, KlamathPropCategory.Clutter, "Car Scrap Parts", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "junk3")
            return new(PropsDir + "Kla_Prop_CarPartsB.glb", 1.36f, 0.48f, KlamathPropCategory.Clutter, "Car Scrap Parts", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "junk1")
            return new((v & 1) == 0 ? PropsDir + "Kla_Prop_JunkPile_LgA.glb" : PropsDir + "Kla_Prop_JunkPile_LgB.glb", 2.60f, 0.65f, KlamathPropCategory.Clutter, "Junk Pile", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "trash1")
            return new(PropsDir + "Kla_Prop_JunkPile_Med.glb", 2.15f, 0.68f, KlamathPropCategory.Clutter, "Trash Pile", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "trash3")
            return new(KlamathGrazingCatalog.EmptyNukaBottleAsset, 0.72f, 0.36f, KlamathPropCategory.Clutter, "Bottles and Cans", YawRadians: (v % 6) * 1.04f, AvoidWallClip: true);
        if (s == "trash2")
            return new(PropsDir + "Kla_Prop_SmallTrashA.glb", 0.66f, 0.14f, KlamathPropCategory.Clutter, "Broken Glass & Trash", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "trash4")
            return new(PropsDir + "Kla_Prop_SnappedPipe.glb", 0.62f, 0.08f, KlamathPropCategory.Clutter, "Snapped Rusted Pipe", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "weed17")
            return new(PropsDir + "Kla_Prop_SmallTrashB.glb", 0.66f, 0.12f, KlamathPropCategory.Clutter, "Broken Wood Scraps", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, AvoidWallClip: true);

        // --- 11. Crops, Flora, Trees, Hay, Dark Cobble Rubble & Subtle Urban Pebbles (Unified with Arroyo & klacanyn!) ---
        if (s.StartsWith("corn", StringComparison.Ordinal))
            return new((v % 3) == 0 ? ArroyoOverhaulDir + "ArroyoMaizeWithered.glb" : ArroyoOverhaulDir + "ArroyoMaizeHealthy.glb", 0.85f, 1.55f, KlamathPropCategory.Flora, "Corn", YawRadians: (v % 6) * 1.04f);
        if (s is "cab1" or "cab2")
            return new(MallDir + "Kla_Mall_Cabbage.glb", 0.86f, 0.52f, KlamathPropCategory.Flora, "Cabbage", YawRadians: (v % 6) * 1.04f);
        if (s == "tum1000")
            return new(ArroyoOverhaulDir + "ArroyoTumbleweed.glb", 0.96f, 0.78f, KlamathPropCategory.Flora, "Tumbleweed", YawRadians: (v % 6) * 1.04f);
        if (s == "maryj01")
            return new(KlamathCanyonCatalog.GreenShrubAAsset, 1.24f, 0.92f, KlamathPropCategory.Flora, "Wild Plant", YawRadians: (v % 6) * 1.04f);
        if (s.StartsWith("maryj", StringComparison.Ordinal))
            return new(KlamathCanyonCatalog.GreenShrubBAsset, 1.36f, 0.94f, KlamathPropCategory.Flora, "Wild Plant", YawRadians: (v % 6) * 1.04f);
        if (s == "bush1")
            return new(KlamathCanyonCatalog.GreenShrubAAsset, 1.05f, 0.78f, KlamathPropCategory.Flora, "Bush", YawRadians: (v % 6) * 1.04f);
        if (s == "bush3")
            return new((v & 1) == 0 ? ArroyoOverhaulDir + "ArroyoCreosoteSm.glb" : ArroyoOverhaulDir + "ArroyoSagebrush.glb", 0.92f, 0.66f, KlamathPropCategory.Flora, "Bush", YawRadians: (v % 6) * 1.04f);
        if (s == "tree7")
            return new(KlamathCanyonCatalog.TreeAAsset, 2.70f, 4.95f, KlamathPropCategory.Flora, "Tree", YawRadians: (v % 6) * 1.04f);
        if (s == "tree8")
            return new(KlamathCanyonCatalog.TreeBAsset, 2.45f, 5.20f, KlamathPropCategory.Flora, "Tree", YawRadians: (v % 6) * 1.04f);
        if (s == "tree9")
            return new(KlamathCanyonCatalog.TreeCAsset, 2.55f, 4.75f, KlamathPropCategory.Flora, "Tree", YawRadians: (v % 6) * 1.04f);
        if (s == "tree1")
            return new(KlamathGrazingCatalog.DeadTreeAAsset, 2.65f, 3.95f, KlamathPropCategory.Flora, "Tree", YawRadians: (v % 6) * 1.04f);
        if (s == "tree4")
            return new(KlamathGrazingCatalog.DeadScrub02Asset, 1.85f, 3.75f, KlamathPropCategory.Flora, "Tree", YawRadians: (v % 6) * 1.04f);
        if (s == "tree5")
            return new(KlamathGrazingCatalog.DeadScrub01Asset, 1.70f, 3.55f, KlamathPropCategory.Flora, "Tree", YawRadians: (v % 6) * 1.04f);
        if (s == "tree6")
            return new(KlamathCanyonCatalog.TreeCAsset, 2.30f, 4.45f, KlamathPropCategory.Flora, "Tree", YawRadians: (v % 6) * 1.04f);
        if (s.StartsWith("tree", StringComparison.Ordinal))
            return new((v % 3) switch
            {
                0 => KlamathCanyonCatalog.TreeAAsset,
                1 => KlamathCanyonCatalog.TreeBAsset,
                _ => KlamathCanyonCatalog.TreeCAsset
            }, 2.55f, 4.75f, KlamathPropCategory.Flora, "Tree", YawRadians: (v % 6) * 1.04f);
        if (s.StartsWith("haybed", StringComparison.Ordinal))
            return new(ArroyoRevampDir + "ArroyoHayPile.glb", 1.18f, 0.28f, KlamathPropCategory.Clutter, "Haybed", YawRadians: (v % 6) * 1.04f);
        if (s is "weed01" or "weed02" or "weed03" or "weed04" or "weed14" or "weed24" or "weed25" or "weed26")
            return new((v & 1) == 0 ? ArroyoOverhaulDir + "ArroyoGrassCluster01.glb" : ArroyoOverhaulDir + "ArroyoGrassCluster02.glb", 0.62f, 0.38f, KlamathPropCategory.Flora, "Dry Grass", YawRadians: (v % 6) * 1.04f);
        if (s is "eggs5" or "eggs6" or "eggs7" or "roks" or "roks2" or "roks3" or "drock7")
            return new(PropsDir + "Kla_Prop_SmallPebbles.glb", 0.18f, 0.045f, KlamathPropCategory.Clutter, "Pebbles", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: true, SuppressOnAsphaltOrInterior: true);
        if (s is "rock07" or "rock09" or "rock10" or "drock2" or "drock3" or "drock4" or "drock5" or "drock6" or "drock8" || s.StartsWith("rock", StringComparison.Ordinal))
            return new(PropsDir + "Kla_Prop_CobbleRubble.glb", s == "rock07" ? 1.32f : 1.12f, s == "rock07" ? 0.62f : 0.52f, KlamathPropCategory.Clutter, "Rubble Rocks", YawRadians: (v % 6) * 1.04f, PreserveNativeScale: s != "rock07");

        // --- 12. Dark Unpainted Rustic Pots, Tubs, Pedestals, Pans, Gore Carcasses, Bones & Wall Braces (Items 2 & 9) ---
        if (s is "pot001" or "pot002" or "pot003" or "pot004" or "pot1")
        {
            float pw = s == "pot002" ? 0.42f : (s == "pot001" ? 0.34f : 0.28f);
            float ph = s == "pot002" ? 0.50f : (s == "pot001" ? 0.44f : 0.34f);
            return new(PropsDir + "Kla_Prop_RusticPotA.glb", pw, ph, KlamathPropCategory.Clutter, "Clay Pot", YawRadians: (v % 6) * 1.04f, AvoidWallClip: true);
        }
        if (s is "arcanm04" or "arcanm05" or "arcanm06")
        {
            float pw = s == "arcanm04" ? 0.42f : (s == "arcanm06" ? 0.36f : 0.28f);
            float ph = s == "arcanm06" ? 0.44f : 0.34f;
            return new(PropsDir + "Kla_Prop_RusticPotB.glb", pw, ph, KlamathPropCategory.Clutter, "Stoneware Pot", YawRadians: (v % 6) * 1.04f, AvoidWallClip: true);
        }
        if (s == "bucket1")
            return new(PropsDir + "Kla_Prop_RusticTub.glb", 0.44f, 0.42f, KlamathPropCategory.Clutter, "Clay Tub", AvoidWallClip: true);
        if (s == "vase1")
            return new(PropsDir + "Kla_Prop_FloorPedestal.glb", 0.30f, 0.88f, KlamathPropCategory.Furniture, "Pedestal", PreserveNativeScale: true, AvoidWallClip: true);
        if (s is "bowl1" or "bowl2")
            return new(PropsDir + "Kla_Prop_ShallowPan.glb", 0.42f, 0.11f, KlamathPropCategory.Clutter, "Pan", PreserveNativeScale: true);
        if (s is "dedbrom1" or "dedbrom2" or "dedbrom3")
            return new(Fo4GoreCatalog.Asset("BrahminTorsoChunk"), 1.95f, 0.52f, KlamathPropCategory.Clutter, "Butchered Brahmin Remains", YawRadians: (v % 6) * 1.04f, GoreSet: Fo4GoreCatalog.BrahminTornParts.Name);
        if (s == "dedbrom4")
            return new(Fo4GoreCatalog.Asset("BrahminLegSevered"), 0.85f, 0.36f, KlamathPropCategory.Clutter, "Severed Brahmin Leg", YawRadians: (v % 6) * 1.04f, GoreSet: Fo4GoreCatalog.BrahminLegOnly.Name);
        if (s == "dedbrom5")
            return new(Fo4GoreCatalog.Asset("BrahminHeadSeveredL"), 0.85f, 0.42f, KlamathPropCategory.Clutter, "Severed Brahmin Head", YawRadians: (v % 6) * 1.04f, GoreSet: Fo4GoreCatalog.BrahminHeadOnlyAlt.Name);
        if (s == "dedbrom6" || s.StartsWith("dedbrom", StringComparison.Ordinal))
            return new(Fo4GoreCatalog.Asset("BrahminHeadSeveredR"), 0.85f, 0.42f, KlamathPropCategory.Clutter, "Severed Brahmin Head", YawRadians: (v % 6) * 1.04f, GoreSet: Fo4GoreCatalog.BrahminHeadOnly.Name);
        if (s is "blood07" or "blood09")
            return new(Fo4GoreCatalog.Asset("BonesForBlood01"), 1.25f, 0.32f, KlamathPropCategory.Clutter, "Blood with Bones", YawRadians: (v % 6) * 1.04f, GoreSet: Fo4GoreCatalog.BloodWithBones.Name);
        if (s == "bone03")
            return new(Fo4GoreCatalog.Asset("BonePile03"), 1.60f, 0.43f, KlamathPropCategory.Clutter, "Bones", YawRadians: (v % 6) * 1.04f);
        if (s == "bone05")
            return new(Fo4GoreCatalog.Asset("DeadBrahmin01"), 2.28f, 0.65f, KlamathPropCategory.Clutter, "Dead Brahmin Carcass", YawRadians: 0.35f, GoreSet: Fo4GoreCatalog.BoneHeap.Name);
        if (s == "arbones")
            return new(ContainersDir + "SkeletonBareBody01.glb", 1.58f, 0.44f, KlamathPropCategory.Clutter, "Bones", YawRadians: 0.12f, AvoidWallClip: true, LayFlatOnBack: true);
        if (s is "pelt2itm" or "pelt1itm")
            return new(PropsDir + "Kla_Item_GoldenGeckoPelt.glb", 0.78f, 0.06f, KlamathPropCategory.Clutter,
                s == "pelt2itm" ? "Golden Gecko Pelt" : "Gecko Pelt",
                YawRadians: 0.25f, HeightOffset: 0.006f, PreserveNativeScale: true, AvoidWallClip: true);

        if (s == "rug2")
            return new(ArroyoOverhaulDir + "ArroyoRug01.glb", 1.75f, 0.025f, KlamathPropCategory.Clutter, "Rug", HeightOffset: 0.018f, AvoidWallClip: true);
        if (s is "brace1" or "brace2")
            return new(PropsDir + "Kla_Prop_WallBrace.glb", 1.24f, 1.16f, KlamathPropCategory.Clutter, "Wall Brace", YawRadians: s == "brace1" ? HalfPi : -HalfPi, PreserveNativeScale: true);
        if (s == "gbridge1")
            return new(ArroyoOverhaulDir + "ArroyoGardenPlanks.glb", 2.85f, 0.16f, KlamathPropCategory.Clutter, "Bundled Planks", YawRadians: 0.12f);
        if (s is "rake1" or "rake3")
            return new(MallDir + "Kla_Mall_Rake.glb", 1.42f, 0.14f, KlamathPropCategory.Clutter, "Rake", YawRadians: -0.25f, PreserveNativeScale: true, AvoidWallClip: true);
        if (s == "book")
            return new(PropsDir + "Kla_Item_FO4_Magazine.glb", 0.56f, 0.06f, KlamathPropCategory.Clutter, "Cat's Paw Magazine", YawRadians: 0.45f, HeightOffset: 0.045f, AvoidWallClip: true);
        if (s == "sledge")
            return new(PropsDir + "Kla_Item_FO4_Sledgehammer.glb", 1.18f, 0.26f, KlamathPropCategory.Clutter, "Sledgehammer", YawRadians: 0.75f, HeightOffset: 0.028f, AvoidWallClip: true);
        if (s == "beer")
            return new(MallDir + "Kla_Mall_NukaColaBottle.glb", 0.15f, 0.34f, KlamathPropCategory.Clutter, "Nuka-Cola", YawRadians: 0.30f, HeightOffset: 0.005f, AvoidWallClip: true);

        // Biological goo / Brahmin dung (reusing approved klagraz FO4 Mirelurk bio-goo!)
        if (s.StartsWith("mstr", StringComparison.Ordinal))
            return new((v % 3) switch
            {
                0 => KlamathGrazingCatalog.BioGooPile01Asset,
                1 => KlamathGrazingCatalog.BioGooPileSM01Asset,
                _ => KlamathGrazingCatalog.BioGooPileSM02Asset
            }, 0.86f, 0.24f, KlamathPropCategory.Clutter, "Biological Goo", YawRadians: (v % 6) * 1.04f);

        // Decals, ambient insects/smoke, flat dirt spots -> suppress cylinder stand-ins cleanly
        if (s.StartsWith("weed", StringComparison.Ordinal) || s.StartsWith("flies", StringComparison.Ordinal)
            || s.StartsWith("smoke", StringComparison.Ordinal) || s.StartsWith("graf", StringComparison.Ordinal)
            || s.StartsWith("arwlsc", StringComparison.Ordinal))
            return new("", 0f, 0f, KlamathPropCategory.SuppressOnly, "Ground Detail");

        return null;
    }

    /// <summary>
    /// Pure .NET multi-tile pair fusion &amp; same-tile deduplication planner for Klamath Downtown (Items 6 &amp; 12).
    /// Fuses 2-half beds (<c>ss122/ss123 rot=0+1</c>), long tables (<c>ltable3+4</c>, <c>ltable5+6</c>),
    /// reception counters (<c>mdesk1+2</c>), wide bookcases (<c>bkshlf3+4</c>, <c>bkshlf5+6</c>), and the
    /// overlapping dual <c>car5</c> wreck pair into single cleanly centered 3D placements, while resolving
    /// exact-tile collisions (<c>flamp5+char04</c>, <c>trash*+trashcn/njunk5</c>, duplicate <c>haybed*/eggs7</c>).
    /// </summary>
    public static KlamathPlannedProp[] PlanProps(
        IEnumerable<PreviewObject> objects,
        Func<PreviewObject, string> sceneryArt,
        Func<PreviewObject, string> itemArt,
        int mapId = DowntownMapId)
    {
        var entries = new List<(PreviewObject Obj, string Stem, KlamathPropSpec Spec)>();
        foreach (PreviewObject obj in objects)
        {
            if (obj.Hidden) continue;
            if (obj.Kind is not (PreviewKind.Scenery or PreviewKind.Item)) continue;
            string art = obj.Kind == PreviewKind.Item ? itemArt(obj) : sceneryArt(obj);
            if (string.IsNullOrWhiteSpace(art)) continue;
            string stem = StripFrm(art);
            if (stem == "block" || stem.StartsWith("block", StringComparison.Ordinal)) continue;
            KlamathPropSpec? spec = TryResolveProp(stem, obj.Source.Header.Tile);
            if (spec == null) continue;
            entries.Add((obj, stem, spec));
        }

        var consumed = new HashSet<string>(StringComparer.Ordinal);
        var planned = new List<KlamathPlannedProp>(entries.Count);

        void FusePair(
            string firstStem,
            string secondStem,
            double maxDist,
            Func<PreviewObject, PreviewObject, bool>? predicate,
            Func<PreviewObject, PreviewObject, KlamathPropSpec, KlamathPropSpec> buildSpec)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                var a = entries[i];
                if (consumed.Contains(a.Obj.Source.Key) || a.Stem != firstStem) continue;
                int bestIdx = -1;
                double bestD = maxDist;
                for (int j = 0; j < entries.Count; j++)
                {
                    if (j == i) continue;
                    var b = entries[j];
                    if (consumed.Contains(b.Obj.Source.Key) || b.Stem != secondStem) continue;
                    if (predicate != null && !predicate(a.Obj, b.Obj)) continue;
                    double dx = a.Obj.Position.X - b.Obj.Position.X;
                    double dz = a.Obj.Position.Z - b.Obj.Position.Z;
                    double d = Math.Sqrt(dx * dx + dz * dz);
                    if (d <= bestD)
                    {
                        bestD = d;
                        bestIdx = j;
                    }
                }
                if (bestIdx >= 0)
                {
                    var b = entries[bestIdx];
                    consumed.Add(a.Obj.Source.Key);
                    consumed.Add(b.Obj.Source.Key);
                    var mid = new GroundPoint(0.5 * (a.Obj.Position.X + b.Obj.Position.X), 0.5 * (a.Obj.Position.Z + b.Obj.Position.Z));
                    KlamathPropSpec fusedSpec = buildSpec(a.Obj, b.Obj, a.Spec);
                    planned.Add(new KlamathPlannedProp(a.Obj, firstStem, mid, fusedSpec, new[] { a.Obj.Source.Key, b.Obj.Source.Key }));
                }
            }
        }

        // 1. Fuse 2-half double beds: ss122 (rot=0 + rot=1) and ss123 (rot=0 + rot=1) with headboard snapped flush to wall!
        FusePair("ss122", "ss122", 2.45,
            (a, b) => a.Source.Header.Rotation == 0 && b.Source.Header.Rotation == 1,
            (_, _, sp) => sp with { TargetWidth = 2.02f, TargetHeight = 0.72f, YawRadians = 0f, PreserveNativeScale = true, SnapHeadboardToWall = true });
        FusePair("ss123", "ss123", 2.45,
            (a, b) => a.Source.Header.Rotation == 0 && b.Source.Header.Rotation == 1,
            (_, _, sp) => sp with { TargetWidth = 2.15f, TargetHeight = 0.80f, YawRadians = 0f, PreserveNativeScale = true, SnapHeadboardToWall = true });

        // 2. Fuse 2-half long wooden dining/bar tables: ltable3+ltable4 & ltable5+ltable6 (Review 25: sturdy LongTable!)
        var fusedLongTableMid = new Dictionary<int, GroundPoint>();
        FusePair("ltable3", "ltable4", 2.45, null,
            (a, b, sp) =>
            {
                var mid = new GroundPoint(0.5 * (a.Position.X + b.Position.X), 0.5 * (a.Position.Z + b.Position.Z));
                fusedLongTableMid[a.Source.Header.Tile] = mid;
                fusedLongTableMid[b.Source.Header.Tile] = mid;
                return sp with { AssetPath = PropsDir + "Kla_Prop_LongTable.glb", TargetWidth = 2.52f, TargetHeight = 0.78f, YawRadians = HalfPi, PreserveNativeScale = true, AvoidWallClip = true };
            });
        FusePair("ltable5", "ltable6", 2.45, null,
            (a, b, sp) =>
            {
                var mid = new GroundPoint(0.5 * (a.Position.X + b.Position.X), 0.5 * (a.Position.Z + b.Position.Z));
                fusedLongTableMid[a.Source.Header.Tile] = mid;
                fusedLongTableMid[b.Source.Header.Tile] = mid;
                return sp with { AssetPath = PropsDir + "Kla_Prop_LongTable.glb", TargetWidth = 2.52f, TargetHeight = 0.78f, YawRadians = HalfPi, PreserveNativeScale = true, AvoidWallClip = true };
            });

        // 3. Fuse Buckner House 2-half slim corner computer desk: mdesk1+mdesk2 (Review 23 & V5 #6!)
        FusePair("mdesk1", "mdesk2", 2.45, null,
            (_, _, sp) => sp with { AssetPath = PropsDir + "Kla_Prop_CornerComputerDesk.glb", TargetWidth = 2.08f, TargetHeight = 1.32f, YawRadians = -HalfPi, PreserveNativeScale = true, SnapBackToWall = true, DisplayLabel = "Computer Corner Desk" });

        // 4. Fuse 2-section wide bookcases: bkshlf3+bkshlf4 & bkshlf5+bkshlf6
        FusePair("bkshlf3", "bkshlf4", 2.45, null,
            (_, _, sp) => sp with { TargetWidth = 2.05f, TargetHeight = 1.76f, YawRadians = -HalfPi, SnapBackToWall = true });
        FusePair("bkshlf5", "bkshlf6", 2.45, null,
            (_, _, sp) => sp with { TargetWidth = 2.05f, TargetHeight = 1.76f, YawRadians = -HalfPi, SnapBackToWall = true });

        // 5. Fuse overlapping adjacent multi-tile vehicle wrecks & Mall 2-part desk!
        FusePair("car5", "car5", 2.60, null,
            (_, _, sp) => sp with
            {
                AssetPath = PropsDir + "Kla_Prop_CarWreckHalf.glb",
                TargetWidth = mapId == MallMapId ? 3.85f : 3.15f,
                TargetHeight = mapId == MallMapId ? 1.38f : 1.05f,
                YawRadians = mapId == MallMapId ? HalfPi : 0.42f,
                PreserveNativeScale = mapId != MallMapId,
                AvoidWallClip = true
            });
        FusePair("car1", "car1", 4.20,
            (a, b) => a.Source.Header.Rotation == 0 && b.Source.Header.Rotation == 1,
            (_, _, sp) => sp with { AssetPath = MallDir + "Kla_Mall_Car1_Sedan.glb", TargetWidth = 4.25f, TargetHeight = 1.65f, YawRadians = 0f, AvoidWallClip = true });
        FusePair("car2b", "car2b", 4.20,
            (a, b) => a.Source.Header.Rotation == 0 && b.Source.Header.Rotation == 4,
            (_, _, sp) => sp with { AssetPath = MallDir + "Kla_Mall_Car2b_Fastback.glb", TargetWidth = 4.35f, TargetHeight = 1.38f, YawRadians = HalfPi, AvoidWallClip = true });
        FusePair("truck2", "truck2", 4.20,
            (a, b) => a.Source.Header.Rotation == 0 && b.Source.Header.Rotation == 1,
            (_, _, sp) => sp with { AssetPath = MallDir + "Kla_Mall_Truck2_Tanker.glb", TargetWidth = 4.75f, TargetHeight = 2.05f, YawRadians = HalfPi, AvoidWallClip = true });
        FusePair("desk2", "desk2_b", 3.00, null,
            (_, _, sp) => sp with { AssetPath = PropsDir + "Kla_Prop_HomeOfficeDesk.glb", TargetWidth = 1.72f, TargetHeight = 0.80f, YawRadians = HalfPi, PreserveNativeScale = true, AvoidWallClip = true, DisplayLabel = "Wooden Desk" });

        // 6. Emit remaining non-fused objects with same-tile collision & duplicate pebble/haybed cleanup
        var seenPebbleTiles = new HashSet<int>();
        var seenHaybedTiles = new HashSet<int>();
        var tileOccupants = new Dictionary<int, List<string>>();

        foreach (var (obj, stem, spec) in entries)
        {
            if (consumed.Contains(obj.Source.Key)) continue;

            if (spec.Category == KlamathPropCategory.SuppressOnly)
            {
                planned.Add(new KlamathPlannedProp(obj, stem, obj.Position, spec, new[] { obj.Source.Key }));
                continue;
            }

            int tile = obj.Source.Header.Tile;
            // Deduplicate stacked tiny pebble/grass scatter on the exact same tile
            if (stem is "eggs5" or "eggs6" or "eggs7" or "roks" or "roks2" or "roks3" or "drock7")
            {
                if (!seenPebbleTiles.Add(tile))
                {
                    planned.Add(new KlamathPlannedProp(obj, stem, obj.Position, spec with { Category = KlamathPropCategory.SuppressOnly }, new[] { obj.Source.Key }));
                    continue;
                }
            }
            if (stem.StartsWith("haybed", StringComparison.Ordinal))
            {
                if (!seenHaybedTiles.Add(tile))
                {
                    planned.Add(new KlamathPlannedProp(obj, stem, obj.Position, spec with { Category = KlamathPropCategory.SuppressOnly }, new[] { obj.Source.Key }));
                    continue;
                }
            }

            GroundPoint pos = obj.Position;
            KlamathPropSpec propSpec = spec;
            // Review 25: Keep tbltop11 / tbltop03 centered cleanly ON TOP OF the fused long table!
            if (stem is "tbltop11" or "tbltop03" && fusedLongTableMid.TryGetValue(tile, out GroundPoint tableCenter))
                pos = tableCenter;

            if (!tileOccupants.TryGetValue(tile, out var occ))
                tileOccupants[tile] = occ = new List<string>();

            // Review 24: In Downtown Bathhouse, position ClassicPoolTable (ID 302, tile 18476), flamp5 (tile 18874) & the 3 char04 chairs (18874, 18876, 18878) cleanly clear of South wall & East couches!
            if (mapId == DowntownMapId && stem == "tbl3000" && tile == 18476)
            {
                pos = new GroundPoint(-1.05, -32.90);
            }
            else if (mapId == DowntownMapId && stem == "flamp5" && tile == 18874)
            {
                pos = new GroundPoint(0.92, -30.78);
            }
            else if (mapId == DowntownMapId && stem == "char04" && tile is 18874 or 18876 or 18878)
            {
                double xSlot = tile switch { 18878 => -2.10, 18876 => -1.05, _ => 0.00 };
                pos = new GroundPoint(xSlot, -30.78);
                propSpec = propSpec with { YawRadians = MathF.PI };
            }
            // Review 26: Keep Downtown Bathhouse storage room ruined mattresses njunk1 (16479) & njunk2 (16478) neatly leaned clear of doors
            else if (mapId == DowntownMapId && stem == "njunk1" && tile == 16479)
            {
                pos = new GroundPoint(-4.15, -41.75);
                propSpec = propSpec with { PreserveNativeScale = true, SnapBackToWall = true };
            }
            else if (mapId == DowntownMapId && stem == "njunk2" && tile == 16478)
            {
                pos = new GroundPoint(-2.35, -41.65);
                propSpec = propSpec with { PreserveNativeScale = true, SnapBackToWall = true };
            }
            // Keep Downtown Outhouse Cat's Paw Magazine (13709) cleanly in front of the toilet bowl & Slaughterhouse Sledgehammer (14088) clear of table
            else if (mapId == DowntownMapId && stem == "book" && tile == 13709)
            {
                pos = new GroundPoint(pos.X - 0.14, pos.Z + 0.12);
            }
            else if (mapId == DowntownMapId && stem == "sledge" && tile == 14088)
            {
                pos = new GroundPoint(pos.X + 0.72, pos.Z + 1.42);
            }
            // Klamath Mall exact GECKO RPU overrides (matching z1..z8 & per-object PRO audits):
            else if (mapId == MallMapId && stem == "barrel" && obj.Source.Header.Pid == 0x02000001)
            {
                // Burning Metal Barrel (PID 0x02000001: "The barrel contains burning paper and other flaming refuse.")
                propSpec = propSpec with { DisplayLabel = "Burning Metal Barrel", EmitWarmLight = true, AnimatedFlame = true };
            }
            else if (mapId == MallMapId && stem is "table6" or "table7")
            {
                // Mall table6 & table7 are low wooden coffee tables (NOT the Downtown Slaughterhouse Butcher's Table gore set!)
                propSpec = new(PropsDir + "Kla_Prop_WoodDiningTable.glb", 1.18f, 0.48f, KlamathPropCategory.Furniture, "Coffee Table",
                    YawRadians: stem == "table7" ? HalfPi : 0f, PreserveNativeScale: false, AvoidWallClip: true, GoreSet: null);
            }
            else if (mapId == MallMapId && stem == "njunk1" && tile == 19936)
            {
                // ID 632: Ruined mattress leans directly against the chain-link fence beneath Crimson Caravan sign (19534), matching GECKO!
                GroundPoint shift = FalloutGrid.HexCenter(19534) - FalloutGrid.HexCenter(19936);
                pos = new GroundPoint(pos.X + shift.X - 0.48, pos.Z + shift.Z + 0.32);
                propSpec = propSpec with { YawRadians = 0f, SnapBackToWall = true };
            }
            else if (mapId == MallMapId && stem == "njunk1" && tile == 21887)
            {
                // Secondary mattress beside ID 376 (21686): lean flush side-by-side along the SAME North wall (never freestanding in mid-room!)
                pos = new GroundPoint(pos.X - 0.82, pos.Z - 0.55);
                propSpec = propSpec with { YawRadians = 0f, SnapBackToWall = true };
            }
            else if (mapId == MallMapId && stem == "njunk2" && tile == 21684)
            {
                // ID 370: Twin mattress leans against the interior North Axis-X wall beside ID 376, matching GECKO!
                propSpec = propSpec with { YawRadians = 0f, SnapBackToWall = true };
            }
            else if (mapId == MallMapId && stem == "njunk2" && tile == 14514)
            {
                // ID 248: Twin mattress leans against the interior West Axis-Z wall facing East (+X), matching GECKO!
                propSpec = propSpec with { YawRadians = HalfPi, SnapBackToWall = true };
            }
            else if (mapId == MallMapId && stem == "njunk3" && tile == 20901)
            {
                // ID 514: Old wood boards lean against the interior North Axis-X wall behind trapper NPC, matching GECKO!
                propSpec = propSpec with { YawRadians = 0f, SnapBackToWall = true };
            }
            else if (mapId == MallMapId && stem == "njunk4" && tile == 21329)
            {
                // ID 626: Old wood boards lean flush against the interior North Axis-X wall (21130..21131) clear of doorway 21329!
                pos = new GroundPoint(pos.X - 0.52, pos.Z - 0.48);
                propSpec = propSpec with { YawRadians = 0f, SnapBackToWall = true };
            }
            else if (mapId == MallMapId && stem == "njunk7" && tile == 21925)
            {
                // ID 540: Destroyed mattress leans flush against the interior East Axis-Z wall in the tire room, matching GECKO!
                propSpec = propSpec with { YawRadians = -HalfPi, SnapBackToWall = true };
            }
            else if (mapId == MallMapId && stem == "sign08" && tile == 19738)
            {
                // Crimson Caravan sign hangs on the chain-link fence (19534) beside the West Warehouse, matching GECKO z1!
                GroundPoint shift = FalloutGrid.HexCenter(19534) - FalloutGrid.HexCenter(19738);
                pos = new GroundPoint(pos.X + shift.X, pos.Z + shift.Z);
            }
            else if (mapId == MallMapId && stem == "toilet5" && tile == 20135)
            {
                // ID 498: Official FO4 Far Harbor crude weathered wooden outhouse toilet seat box with round hole, matching toilet5.frm!
                propSpec = propSpec with
                {
                    AssetPath = MallDir + "Kla_Mall_OuthouseToilet.glb",
                    TargetWidth = 0.92f,
                    TargetHeight = 0.48f,
                    YawRadians = 0f,
                    PreserveNativeScale = true,
                    SnapBackToWall = false,
                    AvoidWallClip = true
                };
            }
            else if (mapId == MallMapId && stem == "footlkr2" && tile == 20946)
            {
                // ID 65: SW Shack storage room footlocker sits in front of cardboard boxes facing SE (+Z), matching GECKO!
                pos = new GroundPoint(pos.X - 0.08, pos.Z + 0.24);
                propSpec = propSpec with { YawRadians = 0f, AvoidWallClip = true };
            }
            else if (mapId == MallMapId && stem == "tub1" && tile == 20950)
            {
                // ID 684: Broken bathtub sits directly against the exterior West corrugated wall of SW Shack, matching GECKO!
                propSpec = propSpec with { YawRadians = -HalfPi, SnapBackToWall = true, AvoidWallClip = false };
            }
            else if (mapId == MallMapId && stem == "sstove3" && tile == 24138)
            {
                // ID 452: SW Shack wood stove sits cleanly INSIDE the SE interior corner against the East wall (zero South wall bleed)!
                GroundPoint shift = FalloutGrid.HexCenter(23739) - FalloutGrid.HexCenter(24138);
                pos = new GroundPoint(pos.X + shift.X, pos.Z + shift.Z);
                propSpec = propSpec with { YawRadians = -HalfPi, SnapBackToWall = true, AvoidWallClip = false };
            }
            else if (mapId == MallMapId && stem == "fridge" && tile == 13449)
            {
                // ID 950: NE Diner fridge tucks flush against the West wall in the NW interior corner facing East (+X), matching GECKO!
                propSpec = propSpec with { SnapBackToWall = true, AvoidWallClip = false, YawRadians = HalfPi };
            }
            else if (occ.Count > 0)
            {
                if (stem == "flamp5")
                {
                    pos = new GroundPoint(pos.X + 0.54, pos.Z - 0.36);
                }
                else if (stem.StartsWith("trash", StringComparison.Ordinal) && stem != "trashcn")
                {
                    int idx = occ.Count;
                    double ang = idx * 2.1 + (tile % 7) * 0.4;
                    pos = new GroundPoint(pos.X + Math.Cos(ang) * 0.46, pos.Z + Math.Sin(ang) * 0.46);
                }
                else if (occ.Any(o => o == "flamp5") && stem == "char04")
                {
                    pos = new GroundPoint(pos.X - 0.20, pos.Z + 0.14);
                }
            }
            occ.Add(stem);

            planned.Add(new KlamathPlannedProp(obj, stem, pos, propSpec, new[] { obj.Source.Key }));
        }

        return planned.ToArray();
    }

    private static string StripFrm(string artName)
    {
        string s = artName.Trim().ToLowerInvariant();
        return s.EndsWith(".frm", StringComparison.Ordinal) ? s[..^4] : s;
    }
}
