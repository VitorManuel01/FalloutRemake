using System;

namespace FalloutRemake.Geometry;

public enum KlamathTrappingPropCategory : byte
{
    Tree = 0,
    DeadTree = 1,
    BoulderMound = 2,
    Cobbles = 3,
    Pebbles = 4,
    GreenShrub = 5,
    DryBush = 6,
    GoldenGrass = 7,
    Clutter = 8,
    Furniture = 9,
    Still = 10,
    BonePile = 11,
    BottlesAndCans = 12,
    LightSourceOnly = 13,
    SuppressOnly = 14
}

/// <summary>Deterministic 3D presentation mapping for a single Klamath Trapping Grounds (<c>klatrap.map</c>, Map 13) scenery object.</summary>
public sealed record KlamathTrappingPropSpec(
    string AssetPath,
    float TargetWidth,
    float TargetHeight,
    KlamathTrappingPropCategory Category,
    string DisplayLabel,
    float YawRadians = 0f,
    float SinkY = 0.04f,
    bool PreserveNativeScale = false,
    bool UseGoldenGrass = false,
    int GrassTuftCount = 1,
    float GrassSpread = 0.28f,
    float ScaleYMult = 1f,
    bool CastShadow = true,
    bool SolidBlocker = false,
    float BlockerShrink = 0.16f);

/// <summary>
/// Pure .NET catalog mapping every verified Fallout 2 scenery/item FRM &amp; PID on Klamath Trapping Grounds
/// (<c>maps/klatrap.map</c>, Map 13 — Gecko Hunting Grounds &amp; Whiskey Bob's Moonshine Still Shack)
/// to authentic Fallout 4 / DLC / Klamath / Arroyo 3D assets. Pure .NET (no Godot dependency).
/// </summary>
public static class KlamathTrappingCatalog
{
    public const int TrappingMapId = 13;

    // Canonical klatrap.map landmarks & runtime hexes (RPU verified)
    public const int DefaultEnteringTile = 14289;
    public const int StillTile = 20131;             // still.frm PID 0x020003E8 (kstill.int)
    public const int ShackDoorTile = 20528;         // wdoor5.frm PID 0x02000351 (ziwoddor.int)
    public const int ShackDoorwayTile = 20728;      // jdd1005.frm East doorway
    public const int ShackLightTile = 20531;        // block.frm PID 0x0200008D Light Source
    public const int ShackBedTile = 20334;          // bed4.frm PID 0x020000D1 makeshift bedroll
    public const int ShackBoxesTile = 19935;        // boxes4.frm NW interior corner
    public const int NorthBookcaseTile = 19732;     // bokcas2.frm PID 0x0000003D (North wall)
    public const int EastBookcaseTile = 21329;      // bokcas7.frm PID 0x00000041 (East wall)
    public const int FirewoodTileA = 19932;         // firewood.frm PID 0x0000011E
    public const int FirewoodTileB = 20732;         // firewood.frm PID 0x0000011E
    public const int BoozeTileA = 20133;            // beer.frm PID 0x0000007D
    public const int BoozeTileB = 21135;            // beer.frm PID 0x0000007D

    // Verified RPU PIDs
    public const int StillPid = 0x020003E8;
    public const int ShackDoorPid = 0x02000351;
    public const int ShackLightSourcePid = 0x0200008D;
    public const int ShackBedPid = 0x020000D1;
    public const int BottlesTrashPid = 0x02000139;  // trash3.frm
    public const int NorthBookcasePid = 0x0000003D; // bokcas2.frm
    public const int EastBookcasePid = 0x00000041;  // bokcas7.frm
    public const int FirewoodPid = 0x0000011E;      // firewood.frm (PID 286)
    public const int BoozePid = 0x0000007D;         // beer.frm (PID 125)

    // Critter PIDs on klatrap.map (13 Geckos total: 7 Little, 2 Tough Lil, 4 Golden)
    public const int LittleGeckoPid = 0x01000050;
    public const int ToughLilGeckoPid = 0x01000051;
    public const int GoldenGeckoPid = 0x01000053;

    public const string TrappingDir = "res://Assets/Klamath/Trapping/";
    public const string PropsDir = KlamathCanyonCatalog.KlamathPropsDir;
    public const string ArroyoBridgeDir = KlamathCanyonCatalog.ArroyoBridgeDir;
    public const string ArroyoOverhaulDir = KlamathCanyonCatalog.ArroyoOverhaulDir;
    public const string ArroyoRevampDir = "res://Assets/Arroyo/Revamp/";
    public const string GoreDir = Fo4GoreCatalog.GoreDir;

    // Authentic Fallout 4 / DLC / Repository 3D assets (Rules 1, 2 & §12: zero invented/procedural meshes!)
    public const string MoonshineStillAsset = TrappingDir + "Kla_Trap_MoonshineStill.glb";  // FO4 Nuka-World DLC04_ShineStill.nif
    public const string BoozeBottleAsset = TrappingDir + "Kla_Trap_BoozeBottle.glb";        // FO4 Base BottleWhiskey01.nif
    public const string FirewoodAsset = ArroyoOverhaulDir + "ArroyoFirewood.glb";           // Split firewood stack
    public const string GroundBedrollAsset = ArroyoRevampDir + "ArroyoGroundBedroll.glb";   // Grey quilted makeshift bedroll (bed4.frm)
    public const string BookcaseBrokenAsset = PropsDir + "Kla_Prop_BookcaseBroken.glb";     // bokcas2.frm
    public const string BookcaseAsset = PropsDir + "Kla_Prop_Bookcase.glb";                 // bokcas7.frm
    public const string OilDrum01Asset = PropsDir + "Kla_Prop_OilDrum01.glb";               // barrel/barrel2/barrel3
    public const string OilDrum02Asset = PropsDir + "Kla_Prop_OilDrum02.glb";               // barrel2/barrel3
    public const string OilDrumStack2Asset = PropsDir + "Kla_Prop_OilDrumStack2.glb";       // barrel4.frm (2 stacked steel drums)
    public const string BrokenCratesSmAsset = PropsDir + "Kla_Prop_BrokenCrates_Sm.glb";    // boxes4.frm (grounded crates)
    public const string TireGrassAsset = PropsDir + "Kla_Prop_TireGrass.glb";               // tirs002.frm
    public const string DirtMoundBarrelDoorAsset = PropsDir + "Kla_Prop_DirtMoundBarrelDoor.glb"; // weed05.frm (car door on barrel)
    public const string DirtMoundTireAsset = PropsDir + "Kla_Prop_DirtMoundTire.glb";       // weed08.frm (buried tire + wood)
    public const string SnappedPipeAsset = PropsDir + "Kla_Prop_SnappedPipe.glb";           // trash4.frm
    public const string WoodDebrisTrashAsset = PropsDir + "Kla_Prop_WoodDebrisTrash.glb";   // weed16.frm (broken wood pieces)
    public const string SmallTrashBAsset = PropsDir + "Kla_Prop_SmallTrashB.glb";           // weed17.frm (random junk pile)
    public const string BonesForBloodAsset = GoreDir + "BonesForBlood01.glb";               // Bleached splintered bones (zero blood)
    public const string BonesRibCageAsset = GoreDir + "BonesRibCagePelvis.glb";             // Bleached ribcage & pelvis (bone03.frm)
    public const string BonesSpineAsset = GoreDir + "BonesSpine.glb";                       // Bleached spine

    public static bool IsKlamathTrappingMap(int mapId) => mapId == TrappingMapId;

    private static uint HashSeed(int tile, int offset)
    {
        unchecked
        {
            uint h = (uint)tile * 2654435761u ^ (uint)offset * 2246822519u ^ 0x9E3779B9u;
            h ^= h >> 15;
            h *= 2246822519u;
            h ^= h >> 13;
            return h;
        }
    }

    /// <summary>
    /// Resolves every verified Fallout 2 scenery FRM/PID on <c>maps/klatrap.map</c> into its 3D presentation spec.
    /// Every single one of the 54 distinct non-door scenery FRMs in <c>KLATRAP.MAP</c> is mapped explicitly.
    /// </summary>
    public static KlamathTrappingPropSpec? TryResolveScenery(string artName, int pid, int tile, int offset)
    {
        string s = KlamathCanyonCatalog.NormalizeStem(artName);
        if (string.IsNullOrEmpty(s)) return null;

        // Interior shack light emitter (PID 0x0200008D at hex 20531)
        if (pid == ShackLightSourcePid)
            return new("", 0f, 0f, KlamathTrappingPropCategory.LightSourceOnly, "Shack Interior Light", CastShadow: false);

        // Technical invisible blockers, exit markers, and subtle flat dirt scatter overlays
        if (s == "block" || s.StartsWith("black", StringComparison.Ordinal)
            || s is "weed10" or "weed12" or "weed13" or "weed18" or "weed19" or "weed20" or "weed21")
            return new("", 0f, 0f, KlamathTrappingPropCategory.SuppressOnly, "Technical / Dirt", CastShadow: false);

        uint h = HashSeed(tile, offset);
        float yaw = (h & 255u) * (MathF.Tau / 256f);
        float scaleJitter = 0.88f + (((h >> 8) & 31u) / 31f) * 0.24f; // 0.88..1.12 organic variation

        // --- 1. Hero Landmark: Whiskey Bob's Wood-Burning Alcohol Still (still.frm @ 20131, kstill.int) ---
        // Verified against GECKO RPU render: firebox grate faces South (+Z/viewer), copper coil top, drip jug on right (+X) -> YawRadians=0f!
        if (s == "still" || pid == StillPid)
            return new(MoonshineStillAsset, 1.24f, 1.98f, KlamathTrappingPropCategory.Still,
                "Wood-Burning Alcohol Still", YawRadians: 0f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.14f);

        // --- 2. Dense Slender Dark Oregon Woodland Forest (Unified with Arroyo, klacanyn, klagraz, klamall!) ---
        if (s == "tree7")
            return new(KlamathCanyonCatalog.TreeAAsset, 2.70f * scaleJitter, 4.95f * scaleJitter,
                KlamathTrappingPropCategory.Tree, "Klamath Pine", yaw, SinkY: 0.08f, SolidBlocker: true);
        if (s == "tree8")
            return new(KlamathCanyonCatalog.TreeBAsset, 2.45f * scaleJitter, 5.20f * scaleJitter,
                KlamathTrappingPropCategory.Tree, "Klamath Pine", yaw, SinkY: 0.08f, SolidBlocker: true);
        if (s == "tree9")
            return new(KlamathCanyonCatalog.TreeCAsset, 2.55f * scaleJitter, 4.75f * scaleJitter,
                KlamathTrappingPropCategory.Tree, "Klamath Pine", yaw, SinkY: 0.08f, SolidBlocker: true);

        // --- 3. Gnarled Dead Trees (tree1 @ 22106, tree3 @ 20076/21744) & Bare Saplings (tree4/5/6) ---
        if (s is "tree1" or "tree3")
            return new(KlamathGrazingCatalog.DeadTreeAAsset, (s == "tree3" ? 2.50f : 2.35f) * scaleJitter, 3.85f * scaleJitter,
                KlamathTrappingPropCategory.DeadTree, "Dead Tree", yaw, SinkY: 0.12f, SolidBlocker: true);
        if (s == "tree4")
            return new(KlamathGrazingCatalog.DeadScrub02Asset, 1.85f * scaleJitter, 3.75f * scaleJitter,
                KlamathTrappingPropCategory.DeadTree, "Dead Tree", yaw, SinkY: 0.08f, SolidBlocker: true);
        if (s == "tree5")
            return new(KlamathGrazingCatalog.DeadScrub01Asset, 1.70f * scaleJitter, 3.55f * scaleJitter,
                KlamathTrappingPropCategory.DeadTree, "Dead Tree", yaw, SinkY: 0.08f, SolidBlocker: true);
        if (s == "tree6")
            return new(KlamathCanyonCatalog.TreeCAsset, 2.30f * scaleJitter, 4.45f * scaleJitter,
                KlamathTrappingPropCategory.DeadTree, "Dead Tree", yaw, SinkY: 0.09f, SolidBlocker: true);

        // --- 4. Stacked Granite Boulder Ridges & Outcrops (rock07..10, drock1/2/3/8) ---
        if (s == "rock07")
            return new(KlamathCanyonCatalog.BoulderMoundAAsset, 2.75f * scaleJitter, 2.05f * scaleJitter,
                KlamathTrappingPropCategory.BoulderMound, "Large Rock Pile", yaw, SinkY: 0.08f, SolidBlocker: true, BlockerShrink: 0.22f);
        if (s == "rock08")
            return new(KlamathCanyonCatalog.BoulderMoundBAsset, 2.95f * scaleJitter, 2.20f * scaleJitter,
                KlamathTrappingPropCategory.BoulderMound, "Large Rock Pile", yaw, SinkY: 0.08f, SolidBlocker: true, BlockerShrink: 0.22f);
        if (s == "rock09")
            return new(KlamathCanyonCatalog.BoulderMoundCAsset, 2.25f * scaleJitter, 1.28f * scaleJitter,
                KlamathTrappingPropCategory.BoulderMound, "Rocks", yaw, SinkY: 0.06f, SolidBlocker: true, BlockerShrink: 0.20f);
        if (s == "rock10")
            return new(KlamathCanyonCatalog.BoulderMoundDAsset, 1.95f * scaleJitter, 1.12f * scaleJitter,
                KlamathTrappingPropCategory.BoulderMound, "Small Rock Pile", yaw, SinkY: 0.06f, SolidBlocker: true, BlockerShrink: 0.20f);
        if (s is "drock1" or "drock2")
            return new(s == "drock1" ? KlamathCanyonCatalog.BoulderMoundAAsset : KlamathCanyonCatalog.BoulderMoundCAsset,
                2.05f * scaleJitter, 1.20f * scaleJitter, KlamathTrappingPropCategory.BoulderMound, "Boulder Outcrop",
                yaw, SinkY: 0.06f, SolidBlocker: true, BlockerShrink: 0.22f);
        if (s is "drock3" or "drock8")
            return new(s == "drock3" ? KlamathCanyonCatalog.BoulderMoundDAsset : KlamathCanyonCatalog.BoulderMoundBAsset,
                1.85f * scaleJitter, 1.05f * scaleJitter, KlamathTrappingPropCategory.BoulderMound, "Rocks",
                yaw, SinkY: 0.06f, SolidBlocker: true, BlockerShrink: 0.22f);

        // --- 5. Non-Blocking Ground Cobbles, Pebbles & Woodland Rocks (drock4..7, roks*, eggs5..7, slimeis4) ---
        if (s is "drock4" or "drock5" or "drock6" or "drock7")
        {
            string cob = (h & 1u) == 0u ? KlamathCanyonCatalog.CobblesAAsset : KlamathCanyonCatalog.CobblesBAsset;
            float cw = (s == "drock7" ? 0.92f : 1.16f) * scaleJitter;
            return new(cob, cw, 0.26f * scaleJitter, KlamathTrappingPropCategory.Cobbles, "Rocks",
                yaw, SinkY: 0.02f, CastShadow: false);
        }
        if (s is "roks" or "roks2" or "roks3")
        {
            string cob = (h & 1u) == 0u ? KlamathCanyonCatalog.CobblesAAsset : KlamathCanyonCatalog.CobblesBAsset;
            float cw = (s == "roks2" ? 1.18f : 1.02f) * scaleJitter;
            return new(cob, cw, 0.25f * scaleJitter, KlamathTrappingPropCategory.Cobbles, "Rocks",
                yaw, SinkY: 0.02f, CastShadow: false);
        }
        if (s is "eggs5" or "eggs6" or "eggs7")
        {
            string peb = (h & 1u) == 0u ? KlamathCanyonCatalog.PebblesAAsset : KlamathCanyonCatalog.PebblesBAsset;
            float pw = (s == "eggs7" ? 0.66f : 0.56f) * scaleJitter;
            return new(peb, pw, 0.09f * scaleJitter, KlamathTrappingPropCategory.Pebbles, "Small Rocks",
                yaw, SinkY: 0.015f, CastShadow: false);
        }
        if (s == "slimeis4")
            return new(KlamathCanyonCatalog.CobblesBAsset, 0.96f * scaleJitter, 0.30f * scaleJitter,
                KlamathTrappingPropCategory.Cobbles, "Woodland Rock", yaw, SinkY: 0.02f, CastShadow: false);

        // --- 6. Lush Green Shrubs (MARYJ01/02, bush1) & Dry Desert Bushes (bush3, weed07, weed09) ---
        if (s is "maryj01" or "maryj02")
        {
            string bushAsset = s == "maryj01" ? KlamathCanyonCatalog.GreenShrubAAsset : KlamathCanyonCatalog.GreenShrubBAsset;
            float bw = (s == "maryj02" ? 1.36f : 1.22f) * scaleJitter;
            return new(bushAsset, bw, 0.92f * scaleJitter, KlamathTrappingPropCategory.GreenShrub, "Wild Plant",
                yaw, SinkY: 0.02f);
        }
        if (s == "bush1")
            return new(KlamathCanyonCatalog.GreenShrubAAsset, 1.05f * scaleJitter, 0.78f * scaleJitter,
                KlamathTrappingPropCategory.GreenShrub, "Bush", yaw, SinkY: 0.03f);
        if (s == "bush3")
        {
            string dryAsset = (h & 1u) == 0u ? ArroyoOverhaulDir + "ArroyoCreosoteSm.glb" : ArroyoOverhaulDir + "ArroyoSagebrush.glb";
            return new(dryAsset, 0.92f * scaleJitter, 0.66f * scaleJitter, KlamathTrappingPropCategory.DryBush, "Bush",
                yaw, SinkY: 0.04f);
        }
        if (s == "weed07")
            return new(KlamathCanyonCatalog.DryScrubMoundAsset, 1.08f * scaleJitter, 0.34f * scaleJitter,
                KlamathTrappingPropCategory.Clutter, "Dead Scrub", yaw, SinkY: 0.03f, CastShadow: false);
        if (s == "weed09")
            return new(KlamathCanyonCatalog.PetrifiedWoodAsset, 1.18f, 0.28f,
                KlamathTrappingPropCategory.Clutter, "Petrified Wood", YawRadians: 0.42f, SinkY: 0.03f, CastShadow: false);

        // --- 7. Tall Golden Oregon Woodland Bunchgrass (weed01..04, weed24..26) ---
        if (s == "weed01")
            return new("", 0.72f * scaleJitter, 0.86f, KlamathTrappingPropCategory.GoldenGrass, "Dry Woodland Grass",
                yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 1, GrassSpread: 0.0f, CastShadow: false);
        if (s == "weed02")
            return new("", 0.82f * scaleJitter, 0.94f, KlamathTrappingPropCategory.GoldenGrass, "Dry Grass Patch",
                yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 3, GrassSpread: 0.44f, CastShadow: false);
        if (s == "weed03")
            return new("", 0.86f * scaleJitter, 1.02f, KlamathTrappingPropCategory.GoldenGrass, "Tall Dry Grass",
                yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 2, GrassSpread: 0.26f, CastShadow: false);
        if (s == "weed04")
            return new("", 0.78f * scaleJitter, 0.92f, KlamathTrappingPropCategory.GoldenGrass, "Dry Grass Clump",
                yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 2, GrassSpread: 0.30f, CastShadow: false);
        if (s is "weed24" or "weed25" or "weed26")
            return new("", 0.62f * scaleJitter, 0.80f, KlamathTrappingPropCategory.GoldenGrass, "Wild Grass",
                yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 1, GrassSpread: 0.0f, CastShadow: false);

        // --- 8. Shack Interior Makeshift Bedroll (bed4.frm @ 20334) ---
        // Verified against GECKO RPU --no-walls render: long axis runs E-W (along X, parallel to North wall), pillow at +X!
        if (s == "bed4" || pid == ShackBedPid)
            return new(GroundBedrollAsset, 1.88f, 0.22f, KlamathTrappingPropCategory.Furniture, "Makeshift Bed",
                YawRadians: MathF.PI, SinkY: 0.005f, PreserveNativeScale: true, SolidBlocker: false);

        // --- 9. Weathered Wooden Crates (boxes4.frm @ 19935 inside NW corner, @ 19542 outside West) ---
        // Reuses grounded Kla_Prop_BrokenCrates_Sm.glb (fixed in 389fc01 to eliminate hovering tilted crates).
        if (s == "boxes4")
            return new(BrokenCratesSmAsset, 1.12f, 0.76f, KlamathTrappingPropCategory.Clutter, "Broken Wooden Boxes",
                YawRadians: tile == ShackBoxesTile ? 0.12f : 1.72f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.12f);

        // --- 10. Rusted Steel Oil Drums (barrel @ 19721, barrel2/3, stacked barrel4 @ 21732) ---
        // Note: barrel.frm (PID 0x02000001) is 1-frame unlit rusted trash drum in RPU (matches Downtown & GECKO).
        if (s == "barrel")
            return new(OilDrum01Asset, 0.64f, 0.92f, KlamathTrappingPropCategory.Clutter, "Metal Barrel",
                YawRadians: 0.45f, SinkY: 0.01f, PreserveNativeScale: true, SolidBlocker: true, BlockerShrink: 0.10f);
        if (s == "barrel2")
            return new(OilDrum01Asset, 0.64f, 0.92f, KlamathTrappingPropCategory.Clutter, "Metal Barrel",
                YawRadians: (h % 6u) * 1.04f, SinkY: 0.01f, PreserveNativeScale: true, SolidBlocker: true, BlockerShrink: 0.10f);
        if (s == "barrel3")
            return new(OilDrum02Asset, 0.64f, 0.92f, KlamathTrappingPropCategory.Clutter, "Metal Barrel",
                YawRadians: (h % 6u) * 1.04f + 0.35f, SinkY: 0.01f, PreserveNativeScale: true, SolidBlocker: true, BlockerShrink: 0.10f);
        if (s == "barrel4")
            return new(OilDrumStack2Asset, 0.79f, 1.74f, KlamathTrappingPropCategory.Clutter, "Stacked Metal Barrels",
                YawRadians: 0.25f, SinkY: 0.01f, PreserveNativeScale: true, SolidBlocker: true, BlockerShrink: 0.12f);

        // --- 11. Authentic Junk, Tires, Car Door on Barrel, Snapped Pipe & Bottles/Cans (Rules 1 & 2!) ---
        if (s == "weed05")
            return new(DirtMoundBarrelDoorAsset, 1.92f, 0.88f, KlamathTrappingPropCategory.Clutter, "Rusted Barrel & Car Door",
                YawRadians: (h % 4u) * 0.75f + 0.35f, SinkY: 0.03f, PreserveNativeScale: true, SolidBlocker: true, BlockerShrink: 0.25f);
        if (s == "weed08")
            return new(DirtMoundTireAsset, 1.78f, 0.72f, KlamathTrappingPropCategory.Clutter, "Buried Tire & Wood",
                YawRadians: (h % 6u) * 1.04f, SinkY: 0.03f, PreserveNativeScale: true, SolidBlocker: false);
        if (s == "tirs002")
            return new(TireGrassAsset, 1.18f, 0.48f, KlamathTrappingPropCategory.Clutter, "Old Tire in Weeds",
                YawRadians: (h % 6u) * 0.6f, SinkY: 0.02f, PreserveNativeScale: true, SolidBlocker: false);
        if (s == "weed16")
            return new(WoodDebrisTrashAsset, 0.78f, 0.18f, KlamathTrappingPropCategory.Clutter, "Broken Wood Pieces",
                YawRadians: yaw, SinkY: 0.01f, CastShadow: false);
        if (s == "weed17")
            return new(SmallTrashBAsset, 0.72f, 0.16f, KlamathTrappingPropCategory.Clutter, "Random Junk",
                YawRadians: yaw, SinkY: 0.01f, PreserveNativeScale: true, CastShadow: false);
        if (s == "trash3" || pid == BottlesTrashPid)
            return new(KlamathGrazingCatalog.EmptyBeerBottleAsset, 0.68f, 0.32f, KlamathTrappingPropCategory.BottlesAndCans,
                "Bottles & Cans Trash", yaw, SinkY: 0.0f, CastShadow: true);
        if (s == "trash4")
            return new(SnappedPipeAsset, 0.68f, 0.10f, KlamathTrappingPropCategory.Clutter, "Snapped Rusted Pipe",
                YawRadians: 0.65f, SinkY: 0.005f, PreserveNativeScale: true, CastShadow: false);

        // --- 12. Bleached Critter Bone Piles (bone03.frm x14, ZERO blood — gecko hunting ground kills!) ---
        if (s == "bone03")
            return new(BonesForBloodAsset, 1.48f * scaleJitter, 0.34f, KlamathTrappingPropCategory.BonePile,
                "Bleached Bones", yaw, SinkY: 0.01f, CastShadow: true);

        return null;
    }
}
