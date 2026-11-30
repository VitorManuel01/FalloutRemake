using System;

namespace FalloutRemake.Geometry;

public enum KlamathGrazingPropCategory : byte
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
    Campfire = 10,
    WallTorch = 11,
    SmokePlume = 12,
    BrahminDung = 13,
    Flies = 14,
    GoreCarcass = 15,
    BloodPool = 16,
    Bones = 17,
    LightSourceOnly = 18,
    SuppressOnly = 19,
    BottlesAndCans = 20
}

/// <summary>Deterministic 3D presentation mapping for a single Klamath Grazing (<c>klagraz.map</c>, Map 14) scenery object.</summary>
public sealed record KlamathGrazingPropSpec(
    string AssetPath,
    float TargetWidth,
    float TargetHeight,
    KlamathGrazingPropCategory Category,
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
    float BlockerShrink = 0.16f,
    string? GoreSet = null);

/// <summary>
/// Pure .NET catalog mapping every verified Fallout 2 scenery FRM/PID on Klamath Grazing Area
/// (<c>maps/klagraz.map</c>, Map 14 — Torr's Brahmin Pasture &amp; Dunton/Bugmen Hideout Shack)
/// to authentic 3D Klamath/Arroyo assets. Pure .NET (no Godot dependency).
/// </summary>
public static class KlamathGrazingCatalog
{
    public const int GrazingMapId = 14;

    // Canonical klagraz.map landmarks & runtime hexes (RPU verified)
    public const int DefaultEnteringTile = 21937;
    public const int ScriptedArrivalTile = 17704; // klagraz.int / kctorr.int override
    public const int TorrGuardTile = 17701;       // kctorr.int guard post beside central dead tree
    public const int CentralDeadTreeTile = 17502; // tree1.frm focal charred tree in North Brahmin pasture
    public const int ShackDoorwayTile = 24732;    // Open SW doorway into Dunton/Bugmen corrugated shack
    public const int ShackCampfireTile = 24735;   // woodfire.frm outside SW shack entrance
    public const int ShackSmokeTile = 24935;      // SMOKE01.frm rising smoke plume over shack fire pit
    public const int ShackWallTorchTile = 23526;  // atorch3.frm on inside of North corrugated wall
    public const int ShackLightTile = 24126;      // block.frm PID 0x0200008D Light Source + bed2.frm
    public const int ShackBookcaseTile = 24323;   // bokcas6.frm PID 0x00000040 container (Meat Jerky)
    public const int RadscorpionLimbsTile = 23923;// RADSLIMB.FRM PID 0x0000011D floor item (Bugmen costume)
    public const int ShackBookcasePid = 0x00000040;
    public const int RadscorpionLimbsPid = 0x0000011D;
    public const int ShackLightSourcePid = 0x0200008D;
    public const int BottlesTrashPid = 0x02000139; // trash3.frm (FID 0x02000102) — empty bottles & tin cans

    public const string CanyonDir = KlamathCanyonCatalog.CanyonDir;
    public const string GrazingDir = "res://Assets/Klamath/Grazing/";
    public const string PropsDir = KlamathCanyonCatalog.KlamathPropsDir;
    public const string ArroyoBridgeDir = KlamathCanyonCatalog.ArroyoBridgeDir;
    public const string ArroyoOverhaulDir = KlamathCanyonCatalog.ArroyoOverhaulDir;
    public const string ContainersDir = "res://Assets/Containers/";

    // Real extracted Fallout 4 / Fallout34 / Repository 3D assets (zero procedural/invented models!)
    public const string BookcaseAsset = PropsDir + "Kla_Prop_Bookcase.glb";
    public const string OldDoubleBedAsset = GrazingDir + "Kla_Prop_FO4_OldDoubleBed.glb";
    public const string SquarePedestalTableAsset = GrazingDir + "Kla_Prop_F3DinerTable04.glb";
    public const string WallTorchAsset = "res://Assets/TempleOfTrials/Godot_Cega_Inca_glTF/Tocha_Parede_atorch4.gltf";
    public const string RadscorpionLimbsAsset = GrazingDir + "Kla_Item_RadscorpionClaw.glb";
    public const string BioGooPile01Asset = GrazingDir + "Kla_BioGoo_MirelurkPile01.glb";
    public const string BioGooPileSM01Asset = GrazingDir + "Kla_BioGoo_MirelurkPileSM01.glb";
    public const string BioGooPileSM02Asset = GrazingDir + "Kla_BioGoo_MirelurkPileSM02.glb";
    public const string EmptyTinCan01Asset = GrazingDir + "Kla_Prop_FO4_TinCan01.glb";
    public const string EmptyTinCan02Asset = GrazingDir + "Kla_Prop_FO4_TinCan02.glb";
    public const string EmptyBeerBottleAsset = GrazingDir + "Kla_Prop_FO4_BeerBottleEmpty.glb";
    public const string EmptyNukaBottleAsset = GrazingDir + "Kla_Prop_FO4_NukaBottleEmpty.glb";
    public const string FliesAnimTextureAsset = GrazingDir + "Kla_FX_FO4_GnatsAnim.png";
    public const string RusticPotAAsset = PropsDir + "Kla_Prop_RusticPotA.glb";
    public const string RusticPotBAsset = PropsDir + "Kla_Prop_RusticPotB.glb";
    public const string SimpleCampfireAsset = PropsDir + "Kla_Prop_SimpleCampfire.glb";
    public const string DeadTreeAAsset = ArroyoOverhaulDir + "ArroyoTreeDeadA.glb";
    public const string DeadScrub01Asset = ArroyoBridgeDir + "BridgeRimDeadScrub01.glb";
    public const string DeadScrub02Asset = ArroyoBridgeDir + "BridgeRimDeadScrub02.glb";
    public const string TumbleweedAsset = ArroyoOverhaulDir + "ArroyoTumbleweed.glb";
    public const string SmallTrashAAsset = PropsDir + "Kla_Prop_SmallTrashA.glb";
    public const string SmallTrashBAsset = PropsDir + "Kla_Prop_SmallTrashB.glb";
    public const string TrashPileAAsset = PropsDir + "Kla_Prop_TrashPile_A.glb";
    public const string TireSingleAsset = PropsDir + "Kla_Prop_TireSingle.glb";
    public const string MetalScrapMedAsset = PropsDir + "Kla_Prop_MetalScrap_Med.glb";

    public static bool IsKlamathGrazingMap(int mapId) => mapId == GrazingMapId;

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
    /// Resolves every verified Fallout 2 scenery FRM/PID on <c>maps/klagraz.map</c> into its 3D presentation spec.
    /// All 58 distinct scenery FRM entries in <c>KLAGRAZ.MAP</c> are covered explicitly.
    /// </summary>
    public static KlamathGrazingPropSpec? TryResolveScenery(string artName, int pid, int tile, int offset)
    {
        string s = KlamathCanyonCatalog.NormalizeStem(artName);
        if (string.IsNullOrEmpty(s)) return null;

        // Interior light emitter (PID 0x0200008D at hex 24126 inside the shack)
        if (pid == ShackLightSourcePid)
            return new("", 0f, 0f, KlamathGrazingPropCategory.LightSourceOnly, "Shack Interior Light", CastShadow: false);

        // Technical invisible blockers, exit markers, and flat dirt scatter overlays
        if (s == "block" || s.StartsWith("black", StringComparison.Ordinal)
            || s is "weed10" or "weed13" or "weed23")
            return new("", 0f, 0f, KlamathGrazingPropCategory.SuppressOnly, "Technical / Dirt", CastShadow: false);

        uint h = HashSeed(tile, offset);
        float yaw = (h & 255u) * (MathF.Tau / 256f);
        float scaleJitter = 0.88f + (((h >> 8) & 31u) / 31f) * 0.24f; // 0.88..1.12 organic variation

        // --- 1. Dense Slender Dark Oregon Woodland Forest (TREE7 x124, TREE8 x219, TREE9 x167) ---
        if (s == "tree7")
            return new(KlamathCanyonCatalog.TreeAAsset, 2.70f * scaleJitter, 4.95f * scaleJitter,
                KlamathGrazingPropCategory.Tree, "Klamath Pine", yaw, SinkY: 0.08f, SolidBlocker: true);
        if (s == "tree8")
            return new(KlamathCanyonCatalog.TreeBAsset, 2.45f * scaleJitter, 5.20f * scaleJitter,
                KlamathGrazingPropCategory.Tree, "Klamath Pine", yaw, SinkY: 0.08f, SolidBlocker: true);
        if (s == "tree9")
            return new(KlamathCanyonCatalog.TreeCAsset, 2.55f * scaleJitter, 4.75f * scaleJitter,
                KlamathGrazingPropCategory.Tree, "Klamath Pine", yaw, SinkY: 0.08f, SolidBlocker: true);

        // --- 2. Central Charred Dead Pasture Tree (tree1 x1 @ 17502) & Bare Woodland Dead Trees (tree4/5/6 x52) ---
        if (s == "tree1")
            return new(DeadTreeAAsset, 2.65f, 3.95f, KlamathGrazingPropCategory.DeadTree,
                "Charred Pasture Tree", YawRadians: 0.55f, SinkY: 0.12f, SolidBlocker: true);
        if (s == "tree4")
            return new(DeadScrub02Asset, 1.85f * scaleJitter, 3.75f * scaleJitter,
                KlamathGrazingPropCategory.DeadTree, "Dead Tree", yaw, SinkY: 0.08f, SolidBlocker: true);
        if (s == "tree5")
            return new(DeadScrub01Asset, 1.70f * scaleJitter, 3.55f * scaleJitter,
                KlamathGrazingPropCategory.DeadTree, "Dead Tree", yaw, SinkY: 0.08f, SolidBlocker: true);
        if (s == "tree6")
            return new(KlamathCanyonCatalog.TreeCAsset, 2.30f * scaleJitter, 4.45f * scaleJitter,
                KlamathGrazingPropCategory.DeadTree, "Dead Tree", yaw, SinkY: 0.09f, SolidBlocker: true);

        // --- 3. Stacked Boulder Outcrops & Shack Flank Rock Embankments (rock07..10, drock1/2/3/8) ---
        if (s == "rock07")
            return new(KlamathCanyonCatalog.BoulderMoundAAsset, 2.75f * scaleJitter, 2.05f * scaleJitter,
                KlamathGrazingPropCategory.BoulderMound, "Large Rock Pile", yaw, SinkY: 0.08f, SolidBlocker: true, BlockerShrink: 0.22f);
        if (s == "rock08")
            return new(KlamathCanyonCatalog.BoulderMoundBAsset, 2.95f * scaleJitter, 2.20f * scaleJitter,
                KlamathGrazingPropCategory.BoulderMound, "Large Rock Pile", yaw, SinkY: 0.08f, SolidBlocker: true, BlockerShrink: 0.22f);
        if (s == "rock09")
            return new(KlamathCanyonCatalog.BoulderMoundCAsset, 2.25f * scaleJitter, 1.28f * scaleJitter,
                KlamathGrazingPropCategory.BoulderMound, "Rocks", yaw, SinkY: 0.06f, SolidBlocker: true, BlockerShrink: 0.20f);
        if (s == "rock10")
            return new(KlamathCanyonCatalog.BoulderMoundDAsset, 1.95f * scaleJitter, 1.12f * scaleJitter,
                KlamathGrazingPropCategory.BoulderMound, "Small Rock Pile", yaw, SinkY: 0.06f, SolidBlocker: true, BlockerShrink: 0.20f);
        if (s is "drock1" or "drock2")
            return new(s == "drock1" ? KlamathCanyonCatalog.BoulderMoundAAsset : KlamathCanyonCatalog.BoulderMoundCAsset,
                2.05f * scaleJitter, 1.20f * scaleJitter, KlamathGrazingPropCategory.BoulderMound, "Boulder Outcrop",
                yaw, SinkY: 0.06f, SolidBlocker: true, BlockerShrink: 0.22f);
        if (s is "drock3" or "drock8")
            return new(s == "drock3" ? KlamathCanyonCatalog.BoulderMoundDAsset : KlamathCanyonCatalog.BoulderMoundBAsset,
                1.85f * scaleJitter, 1.05f * scaleJitter, KlamathGrazingPropCategory.BoulderMound, "Rocks",
                yaw, SinkY: 0.06f, SolidBlocker: true, BlockerShrink: 0.22f);

        // --- 4. Non-Blocking Ground Cobbles, Pebbles & Woodland Rocks (drock4..7, roks*, eggs*, slimeis1..4) ---
        if (s is "drock4" or "drock5" or "drock6" or "drock7")
        {
            string cob = (h & 1u) == 0u ? KlamathCanyonCatalog.CobblesAAsset : KlamathCanyonCatalog.CobblesBAsset;
            float cw = (s == "drock7" ? 0.92f : 1.16f) * scaleJitter;
            return new(cob, cw, 0.26f * scaleJitter, KlamathGrazingPropCategory.Cobbles, "Rocks",
                yaw, SinkY: 0.02f, CastShadow: false);
        }
        if (s is "roks" or "roks2" or "roks3")
        {
            string cob = (h & 1u) == 0u ? KlamathCanyonCatalog.CobblesAAsset : KlamathCanyonCatalog.CobblesBAsset;
            float cw = (s == "roks2" ? 1.18f : 1.02f) * scaleJitter;
            return new(cob, cw, 0.25f * scaleJitter, KlamathGrazingPropCategory.Cobbles, "Rocks",
                yaw, SinkY: 0.02f, CastShadow: false);
        }
        if (s is "eggs5" or "eggs6" or "eggs7")
        {
            string peb = (h & 1u) == 0u ? KlamathCanyonCatalog.PebblesAAsset : KlamathCanyonCatalog.PebblesBAsset;
            float pw = (s == "eggs7" ? 0.66f : 0.56f) * scaleJitter;
            return new(peb, pw, 0.09f * scaleJitter, KlamathGrazingPropCategory.Pebbles, "Small Rocks",
                yaw, SinkY: 0.015f, CastShadow: false);
        }
        if (s is "slimeis1" or "slimeis2" or "slimeis3" or "slimeis4")
        {
            // Verified in pro_scen.msg: slimeis1..4 are "Rock" (small low woodland rock outcrops, non-blocking).
            string asset = (s is "slimeis1" or "slimeis3") ? KlamathCanyonCatalog.CobblesAAsset : KlamathCanyonCatalog.CobblesBAsset;
            return new(asset, 0.96f * scaleJitter, 0.30f * scaleJitter, KlamathGrazingPropCategory.Cobbles, "Woodland Rock",
                yaw, SinkY: 0.02f, CastShadow: false);
        }

        // --- 5. Leafy Deep-Green Shrubs (MARYJ01/02, bush1) & Dry Scrub Bushes (bush3, weed07, weed09) ---
        if (s is "maryj01" or "maryj02")
        {
            string bushAsset = s == "maryj01" ? KlamathCanyonCatalog.GreenShrubAAsset : KlamathCanyonCatalog.GreenShrubBAsset;
            float bw = (s == "maryj02" ? 1.36f : 1.22f) * scaleJitter;
            return new(bushAsset, bw, 0.92f * scaleJitter, KlamathGrazingPropCategory.GreenShrub, "Wild Plant",
                yaw, SinkY: 0.02f);
        }
        if (s == "bush1")
            return new(KlamathCanyonCatalog.GreenShrubAAsset, 1.05f * scaleJitter, 0.78f * scaleJitter,
                KlamathGrazingPropCategory.GreenShrub, "Bush", yaw, SinkY: 0.03f);
        if (s == "bush3")
        {
            string dryAsset = (h & 1u) == 0u ? ArroyoOverhaulDir + "ArroyoCreosoteSm.glb" : ArroyoOverhaulDir + "ArroyoSagebrush.glb";
            return new(dryAsset, 0.92f * scaleJitter, 0.66f * scaleJitter, KlamathGrazingPropCategory.DryBush, "Bush",
                yaw, SinkY: 0.04f);
        }
        if (s == "weed07")
            return new(KlamathCanyonCatalog.DryScrubMoundAsset, 1.08f * scaleJitter, 0.34f * scaleJitter,
                KlamathGrazingPropCategory.Clutter, "Dead Scrub", yaw, SinkY: 0.03f, CastShadow: false);
        if (s == "weed09")
            return new(KlamathCanyonCatalog.PetrifiedWoodAsset, 1.18f, 0.28f,
                KlamathGrazingPropCategory.Clutter, "Rocks", YawRadians: 0.42f, SinkY: 0.03f, CastShadow: false);

        // --- 6. Tall Golden Oregon Pasture Bunchgrass (weed01..04, weed14, weed24..26) ---
        if (s == "weed01")
            return new("", 0.72f * scaleJitter, 0.86f, KlamathGrazingPropCategory.GoldenGrass, "Dry Pasture Grass",
                yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 1, GrassSpread: 0.0f, CastShadow: false);
        if (s == "weed02")
            return new("", 0.82f * scaleJitter, 0.94f, KlamathGrazingPropCategory.GoldenGrass, "Dry Grass Patch",
                yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 3, GrassSpread: 0.44f, CastShadow: false);
        if (s == "weed03")
            return new("", 0.86f * scaleJitter, 1.02f, KlamathGrazingPropCategory.GoldenGrass, "Tall Dry Grass",
                yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 2, GrassSpread: 0.26f, CastShadow: false);
        if (s == "weed04")
            return new("", 0.78f * scaleJitter, 0.92f, KlamathGrazingPropCategory.GoldenGrass, "Dry Grass Clump",
                yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 2, GrassSpread: 0.30f, CastShadow: false);
        if (s is "weed14" or "weed24" or "weed25" or "weed26")
            return new("", 0.62f * scaleJitter, 0.80f, KlamathGrazingPropCategory.GoldenGrass, "Wild Grass",
                yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 1, GrassSpread: 0.0f, CastShadow: false);

        // --- 7. Dunton / Bugmen Shack Interior & Exterior Props ---
        // Verified against GECKO RPU --no-walls render of klagraz.map: bed2 long axis runs N-S (along Z, YawRadians=0f, headboard -Z).
        // Authentic FO4 Base Game BedWood01.nif (old weathered wooden double bed with stained mattresses & ZERO pillows!).
        if (s == "bed2")
            return new(OldDoubleBedAsset, 2.18f, 0.92f, KlamathGrazingPropCategory.Furniture, "Old Double Bed",
                YawRadians: 0f, SinkY: 0.01f, SolidBlocker: false);
        if (s == "table2")
            return new(SquarePedestalTableAsset, 0.96f, 0.80f, KlamathGrazingPropCategory.Furniture, "Table",
                YawRadians: 0f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.12f);
        if (s is "pot001" or "pot003" or "pot004")
        {
            float pw = s == "pot001" ? 0.46f : 0.38f;
            float ph = s == "pot001" ? 0.56f : 0.46f;
            return new(RusticPotAAsset, pw, ph, KlamathGrazingPropCategory.Clutter, "Clay Pot",
                yaw, SinkY: 0.01f, SolidBlocker: false);
        }
        if (s is "arcanm03" or "arcanm05" or "arcanm06")
        {
            float pw = s == "arcanm05" ? 0.52f : 0.42f;
            float ph = s == "arcanm05" ? 0.60f : 0.48f;
            return new(RusticPotBAsset, pw, ph, KlamathGrazingPropCategory.Clutter, "Stoneware Pot",
                yaw, SinkY: 0.01f, SolidBlocker: false);
        }
        if (s == "woodfire")
            return new(SimpleCampfireAsset, 0.94f, 0.30f, KlamathGrazingPropCategory.Campfire, "Fire Pit",
                yaw, SinkY: 0.02f, SolidBlocker: true, BlockerShrink: 0.14f);
        if (s == "atorch3")
            return new(WallTorchAsset, 0.26f, 0.78f, KlamathGrazingPropCategory.WallTorch, "Wall Torch",
                YawRadians: 0f, SinkY: 0f, CastShadow: false);
        if (s == "smoke01")
            return new("", 0.90f, 1.80f, KlamathGrazingPropCategory.SmokePlume, "Campfire Smoke",
                CastShadow: false);
        if (s == "tum1000")
            return new(TumbleweedAsset, 0.74f, 0.66f, KlamathGrazingPropCategory.Clutter, "Tumbleweed",
                yaw, SinkY: 0.02f);
        if (s == "trash3" || pid == BottlesTrashPid)
            return new(EmptyBeerBottleAsset, 0.68f, 0.32f,
                KlamathGrazingPropCategory.BottlesAndCans, "Trash", yaw, SinkY: 0.0f, CastShadow: true);
        if (s == "trash2")
            return new(SmallTrashAAsset, 0.68f * scaleJitter, 0.18f,
                KlamathGrazingPropCategory.Clutter, "Trash", yaw, SinkY: 0.01f, CastShadow: false);
        if (s is "weed05" or "weed06" or "weed08" or "weed16")
        {
            // Verified in pro_scen.msg: weed05/06/08/16 are "Junk" (scattered low rusted tires/cans/debris SE of shack)
            string junkAsset = s switch
            {
                "weed05" => TireSingleAsset,
                "weed06" => SmallTrashBAsset,
                "weed08" => TrashPileAAsset,
                _ => SmallTrashAAsset
            };
            float jw = s == "weed05" ? 0.78f : 0.84f;
            float jh = s == "weed05" ? 0.32f : 0.24f;
            return new(junkAsset, jw, jh, KlamathGrazingPropCategory.Clutter, "Junk",
                yaw, SinkY: 0.02f);
        }

        // --- 8. North Brahmin Pasture Noxious Biological Goo (mstr42..51 -> real FO4 Mirelurk_NestPile01/SM01/SM02) & Flies ---
        if (s.StartsWith("mstr", StringComparison.Ordinal))
        {
            string gooAsset = (h % 3u) switch
            {
                0u => BioGooPile01Asset,
                1u => BioGooPileSM01Asset,
                _ => BioGooPileSM02Asset
            };
            float gw = (s is "mstr42" or "mstr43" or "mstr45" ? 1.24f : 1.06f) * scaleJitter;
            float gh = (s is "mstr42" or "mstr43" or "mstr45" ? 0.30f : 0.24f) * scaleJitter;
            return new(gooAsset, gw, gh, KlamathGrazingPropCategory.BrahminDung,
                "Noxious Biological Goo", yaw, SinkY: 0.015f, ScaleYMult: 1.0f, CastShadow: true);
        }
        if (s.StartsWith("flies", StringComparison.Ordinal))
            return new(FliesAnimTextureAsset, 0.65f, 0.65f, KlamathGrazingPropCategory.Flies, "Flies", CastShadow: false);

        // --- 9. East Radscorpion Carnage Clearing (DEDBROM1/3/4/5/6, BLOOD02/03/05/07/09, bone05) ---
        // Uses our modular butchered Brahmin kit, DeadBrahmin01, BonesForBlood01 & rich layered FO4 blood decals!
        if (s is "dedbrom1" or "dedbrom2" or "dedbrom3")
            return new(Fo4GoreCatalog.Asset("BrahminTorsoChunk"), 1.95f, 0.52f, KlamathGrazingPropCategory.GoreCarcass, "Butchered Brahmin Remains",
                YawRadians: s == "dedbrom1" ? 0.35f : (s == "dedbrom3" ? 2.15f : 1.05f), SinkY: 0.01f, GoreSet: Fo4GoreCatalog.BrahminTornParts.Name);
        if (s == "dedbrom4")
            return new(Fo4GoreCatalog.Asset("BrahminLegSevered"), 0.85f, 0.36f, KlamathGrazingPropCategory.GoreCarcass, "Severed Brahmin Leg",
                YawRadians: 0.75f, SinkY: 0.01f, GoreSet: Fo4GoreCatalog.BrahminLegOnly.Name);
        if (s == "dedbrom5")
            return new(Fo4GoreCatalog.Asset("BrahminHeadSeveredL"), 0.85f, 0.42f, KlamathGrazingPropCategory.GoreCarcass, "Severed Brahmin Head",
                YawRadians: 3.90f, SinkY: 0.01f, GoreSet: Fo4GoreCatalog.BrahminHeadOnlyAlt.Name);
        if (s == "dedbrom6")
            return new(Fo4GoreCatalog.Asset("BrahminHeadSeveredR"), 0.85f, 0.42f, KlamathGrazingPropCategory.GoreCarcass, "Severed Brahmin Head",
                YawRadians: 0.85f, SinkY: 0.01f, GoreSet: Fo4GoreCatalog.BrahminHeadOnly.Name);
        if (s is "blood02" or "blood03" or "blood05" or "blood07" or "blood09")
        {
            bool withBones = s is "blood07" or "blood09";
            float bw = (withBones ? 2.55f : (s == "blood05" ? 2.65f : 2.35f)) * scaleJitter;
            return new(withBones ? Fo4GoreCatalog.Asset("BonesForBlood01") : "", bw, 0.05f, KlamathGrazingPropCategory.BloodPool,
                withBones ? "Blood with Bones" : "Blood Pool",
                yaw, SinkY: 0.0f, CastShadow: withBones, GoreSet: withBones ? Fo4GoreCatalog.BloodWithBones.Name : null);
        }
        if (s == "bone05")
            return new(Fo4GoreCatalog.Asset("DeadBrahmin01"), 2.28f, 0.65f, KlamathGrazingPropCategory.Bones, "Dead Brahmin Carcass",
                YawRadians: 0.55f, SinkY: 0.01f, GoreSet: Fo4GoreCatalog.BoneHeap.Name);

        return null;
    }
}
