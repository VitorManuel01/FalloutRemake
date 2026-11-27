using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

public enum ArroyoSceneryCategory
{
    Yurt,
    Bridge,
    Well,
    Campfire,
    Fence,
    FenceGate,
    Tree,
    Crop,
    Plant,
    Cactus,
    Rock,
    Cliff,
    TribalProp,
    ToxicPool,
    WaterPool
}

/// <summary>Single-object 3D presentation mapping for Arroyo exterior maps (Maps 4, 5 and 35).</summary>
public sealed record ArroyoPropSpec(
    string AssetPath,
    float TargetWidth,
    ArroyoSceneryCategory Category,
    string DisplayLabel,
    float ExtraYawRadians = 0f,
    bool AlignToNeighbors = false,
    bool EmitWarmLight = false,
    string? MetaPropOverride = null);

/// <summary>Multi-hex architectural assembly (tribal lodge, monument or suspension bridge span) grouped from original MAP walls/scenery.</summary>
public sealed record ArroyoStructureCluster(
    string Id,
    ArroyoSceneryCategory Category,
    string AssetPath,
    string DisplayLabel,
    GroundPoint Center,
    float Width,
    float Length,
    float YawRadians,
    int RepeatSegments,
    string[] MemberKeys);

/// <summary>
/// Pure .NET catalog mapping verified Fallout 2 PIDs/FIDs in Arroyo exterior maps (<c>maps/arvillag.map</c> Map 4,
/// <c>maps/arbridge.map</c> Map 5, <c>maps/argarden.map</c> Map 35 and <c>maps/artemple.map</c> Map 126) to curated
/// FO4 / Fallout34 / FalloutNV34 / NukaWorld &amp; custom 3D GLB assets in <c>Assets/Arroyo/Overhaul/</c> without
/// touching <see cref="NaturePresentation"/> (Maps 4/126 rocks &amp; Temple exterior burnt trees) or original MAP records.
/// </summary>
public static class ArroyoSceneryCatalog
{
    public const int VillageMapId = 4;
    public const int BridgeMapId = 5;
    public const int GardenMapId = 35;
    public const int TempleMapId = 126;

    private const string OverhaulDir = "res://Assets/Arroyo/Overhaul/";
    private const string RevampDir = "res://Assets/Arroyo/Revamp/";
    private const string BridgeDir = "res://Assets/Arroyo/Bridge/";
    private const string Vault13Dir = "res://Assets/Arroyo/Vault13/";
    private const string ArroyoDir = "res://Assets/Arroyo/";
    private const string NatureDir = "res://Assets/Nature/";
    private const string ContainersDir = "res://Assets/Containers/";

    private static readonly string[] BridgeGroveTrees =
    {
        BridgeDir + "BridgeDeadScrub03.glb",
        BridgeDir + "BridgeDeadScrub04.glb",
        OverhaulDir + "ArroyoTreeCanyonB.glb",
        BridgeDir + "BridgeDeadScrub01.glb",
        BridgeDir + "BridgeDeadScrub02.glb",
        OverhaulDir + "ArroyoTreeDeadA.glb"
    };

    private static readonly string[] BridgeDryGrassTufts =
    {
        BridgeDir + "BridgeDryGrass01.glb",
        BridgeDir + "BridgeDryGrass02.glb",
        OverhaulDir + "ArroyoGrassCluster01.glb",
        OverhaulDir + "ArroyoGrassCluster02.glb"
    };

    private static readonly string[] BridgeGreenBushes =
    {
        BridgeDir + "BridgeGreenBush01.glb",
        BridgeDir + "BridgeGreenBush02.glb"
    };

    private static readonly string[] BridgeSaguaros =
    {
        BridgeDir + "BridgeSaguaro01.glb",
        BridgeDir + "BridgeSaguaro02.glb"
    };

    private static readonly string[] BridgeDarkRocks =
    {
        BridgeDir + "BridgeDarkRock02.glb",
        BridgeDir + "BridgeDarkRock01.glb",
        OverhaulDir + "ArroyoBoulder04.glb"
    };

    private static readonly string[] CorralRails =
    {
        OverhaulDir + "ArroyoCorralRail01.glb",
        OverhaulDir + "ArroyoCorralRail02.glb",
        OverhaulDir + "ArroyoCorralRail03.glb"
    };

    private static readonly string[] CanyonTreesLive =
    {
        OverhaulDir + "ArroyoTreeCedarA.glb",
        OverhaulDir + "ArroyoTreeCanyonA.glb",
        OverhaulDir + "ArroyoTreeCanyonB.glb"
    };

    private static readonly string[] CanyonTreesDry =
    {
        OverhaulDir + "ArroyoTreeDeadA.glb",
        OverhaulDir + "ArroyoTreeCanyonB.glb",
        Vault13Dir + "V13_JoshuaTree01.glb",
        Vault13Dir + "V13_JoshuaTree02.glb",
        OverhaulDir + "ArroyoTreeYuccaA.glb",
        OverhaulDir + "ArroyoTreeCedarA.glb"
    };

    private static readonly string[] DesertScrub =
    {
        Vault13Dir + "V13_CreosoteBush01.glb",
        Vault13Dir + "V13_CreosoteBush02.glb",
        Vault13Dir + "V13_Agave01.glb",
        Vault13Dir + "V13_Agave02.glb",
        OverhaulDir + "ArroyoCreosoteSm.glb",
        OverhaulDir + "ArroyoSagebrush.glb",
        OverhaulDir + "ArroyoTumbleweed.glb"
    };

    private static readonly string[] DesertCactiTall =
    {
        Vault13Dir + "V13_SaguaroCactus01.glb",
        Vault13Dir + "V13_SaguaroCactus02.glb",
        Vault13Dir + "V13_SaguaroCactus03.glb",
        Vault13Dir + "V13_OrganPipeCactus01.glb",
        Vault13Dir + "V13_OrganPipeCactus02.glb",
        Vault13Dir + "V13_OpuntiaCactus01.glb",
        Vault13Dir + "V13_OpuntiaCactus02.glb"
    };

    private static readonly string[] CanyonBoulders =
    {
        OverhaulDir + "ArroyoBoulder01.glb",
        OverhaulDir + "ArroyoBoulder02.glb",
        OverhaulDir + "ArroyoBoulder03.glb",
        OverhaulDir + "ArroyoBoulder04.glb",
        Vault13Dir + "V13_WCRockBoulder01.glb",
        Vault13Dir + "V13_WCRockBoulder02.glb"
    };

    private static readonly string[] ClayPots =
    {
        Vault13Dir + "V13_ClayBucket.glb",
        Vault13Dir + "V13_VaseShort.glb",
        Vault13Dir + "V13_VaseTall.glb",
        OverhaulDir + "ArroyoClayPot01.glb",
        OverhaulDir + "ArroyoClayPot02.glb"
    };

    public static bool IsArroyoExteriorMap(int mapId) => mapId is VillageMapId or BridgeMapId or GardenMapId or TempleMapId;

    private static int ObjectTypeOf(MapObject obj) => (obj.Header.Pid >> 24) & 0xFF;
    private static double Hypot(double dx, double dz) => Math.Sqrt(dx * dx + dz * dz);

    private static int DeterministicIndex(MapObject obj, int count)
    {
        unchecked
        {
            uint h = (uint)obj.Header.Tile * 2654435761u ^ (uint)obj.Offset * 2246822519u ^ (uint)obj.Header.Pid;
            return (int)(h % (uint)count);
        }
    }

    /// <summary>True for the Fallout 2 wall FIDs that compose Arroyo's circular tribal lodges (<c>ybk1*</c>, <c>yar1*</c>, <c>yar2*</c>).</summary>
    public static bool IsYurtWall(MapObject obj)
    {
        if (ObjectTypeOf(obj) != 3) return false; // Wall
        int idx = obj.Header.Fid & 0xFFF;
        return idx is (>= 965 and <= 997) or (>= 1219 and <= 1242);
    }

    /// <summary>True for Arroyo yurt support poles/ropes/symbols that belong visually to the tent structure.</summary>
    public static bool IsYurtAccessory(MapObject obj)
    {
        if (ObjectTypeOf(obj) != 2) return false; // Scenery
        int idx = obj.Header.Fid & 0xFFF;
        return idx is (>= 920 and <= 933) or 386 or 387 or 388; // arwlsc01..14, ypole1..3
    }

    /// <summary>True for wooden fence wall segments (<c>fen1000..fen9001</c>) around Arroyo's Brahmin pen and gardens.</summary>
    public static bool IsWoodenFenceWall(MapObject obj)
    {
        if (ObjectTypeOf(obj) != 3) return false;
        int idx = obj.Header.Fid & 0xFFF;
        return idx is >= 319 and <= 332;
    }

    /// <summary>True for the Arroyo Great Bridge railing wall pieces (<c>arail00..25.frm</c>).</summary>
    public static bool IsBridgeRailing(MapObject obj)
    {
        if (ObjectTypeOf(obj) != 3) return false;
        int idx = obj.Header.Fid & 0xFFF;
        return idx is >= 1243 and <= 1268;
    }

    /// <summary>True for the Arroyo Great Bridge canyon scenery frames (<c>aybridg1..8.frm</c>).</summary>
    public static bool IsBridgeCanyon(MapObject obj)
    {
        if (ObjectTypeOf(obj) != 2) return false;
        int idx = obj.Header.Fid & 0xFFF;
        return idx is >= 934 and <= 941;
    }

    /// <summary>True for the three carved Vault Dweller Stone Head pieces (<c>head1..3.frm</c>) in Arroyo Village.</summary>
    public static bool IsVaultDwellerMonument(MapObject obj) =>
        ObjectTypeOf(obj) == 2 && obj.Header.Pid is 33555369 or 33555370 or 33555371;

    /// <summary>True for the Temple of Trials exit cave &amp; mountain cliff wall pieces (<c>mount01/02/07/08</c>) on Arroyo Village (Map 4).</summary>
    public static bool IsVillageTempleExitCliff(int mapId, MapObject obj) =>
        mapId == VillageMapId && ObjectTypeOf(obj) == 2 && obj.Header.Pid is 33555123 or 33555124 or 33555802 or 33555803;

    /// <summary>True for the Arroyo Wilderness NW canyon escarpment cliff pieces (<c>mount01..06</c>) on <c>argarden.map</c> (Map 35).</summary>
    public static bool IsGardenMountainCliff(int mapId, MapObject obj) =>
        mapId == GardenMapId && ObjectTypeOf(obj) == 2 && obj.Header.Pid is 33555123 or 33555124 or 33555125 or 33555126 or 33555127 or 33555128;

    /// <summary>True for the two animated stone braziers (<c>Firepit</c> PIDs 33555797/33555798) flanking the Temple of Trials stairs on <c>artemple.map</c>.</summary>
    public static bool IsTempleEntranceBrazier(MapObject obj) =>
        ObjectTypeOf(obj) == 2 && obj.Header.Pid is 33555797 or 33555798;

    /// <summary>
    /// True for all architectural Temple of Trials facade sprites (<c>PID 33555791..33555796, 33555800..33555801</c>),
    /// flanking stone braziers (<c>33555797..33555798</c>) and RPU mountain cliff walls (<c>33555123..33555128,
    /// 33556511..33556512</c>) owned by the unified 3D <c>ArroyoTempleEntrance</c> structure assembly on <c>artemple.map</c> (Map 126).
    /// </summary>
    public static bool IsTempleEntranceFacade(int mapId, MapObject obj) =>
        mapId == TempleMapId && ObjectTypeOf(obj) == 2 && obj.Header.Pid is
            33555791 or 33555792 or 33555793 or 33555794 or 33555795 or 33555796 or 33555800 or 33555801
            or 33555797 or 33555798
            or 33555123 or 33555124 or 33555125 or 33555126 or 33555127 or 33555128 or 33556511 or 33556512;

    /// <summary>
    /// Resolves authentic Arroyo canyon/desert grove 3D trees for <c>artemple.map</c>'s <c>tree7/8/9</c>
    /// (<c>PID 33555377..33555379</c>) during live Arroyo 3D exterior rendering, while keeping
    /// <see cref="NaturePresentation"/> and <c>--nature-test</c> completely untouched.
    /// </summary>
    public static ArroyoPropSpec? ResolveTempleEntranceTree(MapObject obj)
    {
        if (ObjectTypeOf(obj) != 2) return null;
        int pid = obj.Header.Pid;
        if (pid is 33555377 or 33555378)
        {
            string tree = CanyonTreesLive[DeterministicIndex(obj, CanyonTreesLive.Length)];
            float tw = tree.EndsWith("CedarA.glb", StringComparison.Ordinal) ? 2.55f : 2.30f;
            return new(tree, tw, ArroyoSceneryCategory.Tree, "Árvore do bosque do Templo");
        }
        if (pid == 33555379)
        {
            string tree = BridgeGroveTrees[DeterministicIndex(obj, BridgeGroveTrees.Length)];
            float tw = tree.Contains("DeadScrub01", StringComparison.Ordinal) ? 1.42f
                : tree.Contains("DeadScrub02", StringComparison.Ordinal) ? 1.52f
                : tree.Contains("DeadScrub03", StringComparison.Ordinal) ? 3.15f
                : tree.Contains("DeadScrub04", StringComparison.Ordinal) ? 3.25f
                : tree.Contains("TreeCanyonB", StringComparison.Ordinal) ? 2.45f
                : 2.95f;
            return new(tree, tw, ArroyoSceneryCategory.Tree, "Árvore seca do Templo");
        }
        return null;
    }

    /// <summary>True for the Arroyo Village well (Vanilla <c>well1.frm</c> 0x0200017F or RPU <c>well2.frm</c> 0x020001C2).</summary>
    public static bool IsVillageWell(MapObject obj) =>
        ObjectTypeOf(obj) == 2
        && ((obj.Header.Pid == 33554815 && (obj.Header.Fid & 0xFFF) == 385)
            || (obj.Header.Pid == 33554882 && (obj.Header.Fid & 0xFFF) == 460));

    /// <summary>True for the loose ground wooden shovel (<c>PID 289</c>, <c>shovel1.frm</c>) beside the handcart in Arroyo.</summary>
    public static bool IsArroyoGroundShovel(MapObject obj) =>
        ObjectTypeOf(obj) == 0 && obj.Header.Pid == 289;

    /// <summary>True for the loose collectible desert throwing rock (<c>PID 19</c>) on <c>artemple.map</c> beside Klint.</summary>
    public static bool IsArroyoGroundRock(MapObject obj) =>
        ObjectTypeOf(obj) == 0 && obj.Header.Pid == 19;

    /// <summary>
    /// Resolves weathered Mojave boulders for <c>artemple.map</c>'s 23 <see cref="NaturePresentation"/> rocks
    /// (<c>PID 33554522..33554525</c>) during live Arroyo 3D exterior rendering so Klint's clearing matches
    /// the surrounding dark Arroyo rock formations while keeping <c>--nature-test</c> untouched.
    /// </summary>
    public static ArroyoPropSpec? ResolveTempleEntranceRock(MapObject obj)
    {
        if (ObjectTypeOf(obj) != 2) return null;
        int pid = obj.Header.Pid;
        if (pid is 33554522 or 33554523)
            return new(BridgeDarkRocks[DeterministicIndex(obj, BridgeDarkRocks.Length)], 1.18f, ArroyoSceneryCategory.Rock, "Formação rochosa de Arroyo");
        if (pid is 33554524 or 33554525)
            return new(BridgeDarkRocks[DeterministicIndex(obj, BridgeDarkRocks.Length)], 0.96f, ArroyoSceneryCategory.Rock, "Pedra do deserto");
        return null;
    }

    /// <summary>True for radioactive goo / toxic slime pools in Arroyo Wilderness (<c>argarden.map</c> Map 35).</summary>
    public static bool IsToxicPool(MapObject obj) =>
        ObjectTypeOf(obj) == 2 && obj.Header.Pid is 33555033 or 33555034 or 33555035 or 33555419 or 33555420;

    /// <summary>True for desert spring water puddles (<c>cavwater.frm</c>).</summary>
    public static bool IsWaterPool(MapObject obj) =>
        ObjectTypeOf(obj) == 2 && obj.Header.Pid == 33555624;

    /// <summary>
    /// True for Fallout 2 technical border masks (<c>BLACK002/003.frm</c>), flat scattered-gravel decals
    /// (<c>eggs5/6/7.frm</c>), FX-only emitters (<c>smoke01/flies01/atorch5</c>) and flat Brahmin dung decals
    /// (<c>mstr33..52</c>) whose provisional placeholder cylinders must stay hidden in 3D Arroyo exterior maps.
    /// </summary>
    public static bool IsHiddenTechnicalScenery(MapObject obj) =>
        ObjectTypeOf(obj) == 2
        && obj.Header.Pid is 33556728 or 33556729
            or 33555314 or 33555315 or 33555316
            or 33556733 or 33556761 or 33555807
            or (>= 33555161 and <= 33555180);

    /// <summary>
    /// Resolves a single-object Arroyo 3D model for <paramref name="obj"/> on Maps 4, 5 or 35.
    /// Returns <see langword="null"/> for objects owned by <see cref="NaturePresentation"/> or by multi-hex clusters.
    /// </summary>
    public static ArroyoPropSpec? ResolveSingle(int mapId, MapObject obj)
    {
        if (!IsArroyoExteriorMap(mapId)) return null;
        if (NaturePresentation.Resolve(mapId, obj) != null) return null;
        if (IsYurtWall(obj) || IsYurtAccessory(obj) || IsBridgeRailing(obj) || IsBridgeCanyon(obj)
            || IsVaultDwellerMonument(obj) || IsVillageTempleExitCliff(mapId, obj)
            || IsGardenMountainCliff(mapId, obj) || IsTempleEntranceFacade(mapId, obj)) return null;

        int type = ObjectTypeOf(obj);
        int pid = obj.Header.Pid;
        int idx = obj.Header.Fid & 0xFFF;

        // Rustic weathered dark-timber ranch corral fence (arvillag.map Brahmin pen & perimeter; replaces white pickets!)
        if (type == 3 && IsWoodenFenceWall(obj))
        {
            bool isPost = idx is 319 or 324 or 327 or 330; // fen1000, fen4000, fen6000, fen8000 corner/end posts
            return isPost
                ? new(OverhaulDir + "ArroyoCorralPost.glb", 0.16f, ArroyoSceneryCategory.Fence, "Poste de madeira do curral")
                : new(CorralRails[DeterministicIndex(obj, CorralRails.Length)], 1.24f, ArroyoSceneryCategory.Fence, "Cerca rústica de madeira", AlignToNeighbors: true);
        }

        if (type != 2) return null; // Scenery only below

        // Wooden gate on the Brahmin corral
        if (pid == 33554519 && idx == 125)
            return new(OverhaulDir + "ArroyoCorralRail02.glb", 1.75f, ArroyoSceneryCategory.FenceGate, "Portão de madeira do curral", AlignToNeighbors: true);

        // Arroyo Village Well (Fallout: Vault 13 ShadyS_Well — matches both Vanilla well1.frm 0x0200017F and RPU well2.frm 0x020001C2; retains "ArroyoWell" metadata key)
        if (IsVillageWell(obj))
            return new(Vault13Dir + "V13_ArroyoWell.glb", 2.75f, ArroyoSceneryCategory.Well, "Poço da aldeia", ExtraYawRadians: MathF.PI * 1.35f, MetaPropOverride: "ArroyoWell");

        // Fire pits (arvillag / argarden / arbridge) -> authentic low stone ring + charred sticks & glowing coals (matching woodfire.frm!)
        if (pid == 33555044 && idx == 622)
            return new(RevampDir + "ArroyoStoneFirepit.glb", 1.14f, ArroyoSceneryCategory.Campfire, "Fogueira tribal", EmitWarmLight: true);

        // Agricultural wooden wheelbarrow (PID 0x02000170 / FID 0x02000171 -> FarmersWoodenWheelBarrow from High Fidelity Classic Fallout Prop Pack across all maps!)
        if (pid == 33554800 && idx == 369)
            return new("res://Assets/Klamath/Downtown/Props/Kla_Classic_WheelBarrow.glb", 1.42f, ArroyoSceneryCategory.TribalProp, "Carrinho de mão de madeira", ExtraYawRadians: MathF.PI * 0.18f);

        // Skull poles / tribal totems (sklpole1..3.frm -> authentic bleached bone & Brahmin skull tripod pole, zero blue Khan rag!)
        if (pid is 33555372 or 33555373 or 33555374)
            return new(RevampDir + "ArroyoSkullTotem.glb", 0.70f, ArroyoSceneryCategory.TribalProp, "Totem tribal de crânios", ExtraYawRadians: -0.25f);

        // Tribal woven rugs (rug1..3.frm & arcanm01/02.frm)
        if (pid is 33554808 or 33554809 or 33554810)
        {
            string rug = (pid == 33554809) ? OverhaulDir + "ArroyoRug02.glb" : OverhaulDir + "ArroyoRug01.glb";
            return new(rug, 1.95f, ArroyoSceneryCategory.TribalProp, "Tapete tribal tecido");
        }
        if (pid == 33556479) // arcanm01.frm (NW-SE woven lodge rug)
            return new(OverhaulDir + "ArroyoRug01.glb", 2.15f, ArroyoSceneryCategory.TribalProp, "Tapete tribal tecido", ExtraYawRadians: MathF.PI * 0.5f);
        if (pid == 33556480) // arcanm02.frm (NE-SW woven lodge rug)
            return new(OverhaulDir + "ArroyoRug02.glb", 2.15f, ArroyoSceneryCategory.TribalProp, "Tapete tribal tecido");

        // Raised tribal wooden beds (aybed1/2.frm -> perpendicular wall orientations!) & outdoor wasteland bedrolls (bed3/4.frm)
        if (pid == 33555380) // aybed1.frm (aligned along X / North wall)
            return new(RevampDir + "ArroyoTribalBed.glb", 2.00f, ArroyoSceneryCategory.TribalProp, "Cama tribal de madeira", ExtraYawRadians: 0f);
        if (pid == 33555381) // aybed2.frm (aligned along Z / East wall)
            return new(RevampDir + "ArroyoTribalBed.glb", 2.00f, ArroyoSceneryCategory.TribalProp, "Cama tribal de madeira", ExtraYawRadians: MathF.PI * 0.5f);
        if (pid == 33554640) // bed3.frm (ground bedroll outside SE village)
            return new(RevampDir + "ArroyoGroundBedroll.glb", 1.85f, ArroyoSceneryCategory.TribalProp, "Colchonete de acampamento", ExtraYawRadians: 0f);
        if (pid == 33554641) // bed4.frm (ground bedroll in Wilderness camp)
            return new(RevampDir + "ArroyoGroundBedroll.glb", 1.85f, ArroyoSceneryCategory.TribalProp, "Colchonete de acampamento", ExtraYawRadians: MathF.PI * 0.5f);

        // Authentic Fallout 4 long weathered timber planks laid lengthwise across the radioactive pools (gbridge1/gbridge2 -> ArroyoGardenPlanks!)
        if ((pid == 33554977 && idx == 555) || (pid == 33554976 && idx == 554))
            return new(OverhaulDir + "ArroyoGardenPlanks.glb", pid == 33554976 ? 3.20f : 5.80f, ArroyoSceneryCategory.Bridge, "Tábuas de madeira", ExtraYawRadians: pid == 33554976 ? 0.10f : 1.66f);

        // Global High Fidelity Classic Fallout Prop Pack mappings shared across all maps (streetlights, concrete chairs, tire couches, mailbox)
        if (pid is 0x02000124 or 0x02000125 or 0x02000126 or 0x02000128 or 0x02000129)
            return new("res://Assets/Klamath/Downtown/Props/Kla_Classic_StreetLightV1.glb", 1.55f, ArroyoSceneryCategory.TribalProp, "Poste de rua", EmitWarmLight: true);
        if (pid == 0x020000F8)
            return new("res://Assets/Klamath/Downtown/Props/Kla_Classic_LampPostV1.glb", 0.72f, ArroyoSceneryCategory.TribalProp, "Poste luminária", EmitWarmLight: true);
        if (pid is 0x02000061 or 0x02000062)
            return new("res://Assets/Klamath/Downtown/Props/Kla_Classic_ChairMetal.glb", 0.78f, ArroyoSceneryCategory.TribalProp, "Cadeira");
        if (pid is 0x02000063 or 0x02000064)
            return new("res://Assets/Klamath/Downtown/Props/Kla_Classic_TireCouch.glb", 1.68f, ArroyoSceneryCategory.TribalProp, "Sofá");
        if (pid == 0x02000101)
            return new("res://Assets/Klamath/Downtown/Props/Kla_Classic_Mailbox.glb", 0.65f, ArroyoSceneryCategory.TribalProp, "Caixa de correio");

        // Bowls, mortar & pestle, tall vases, clay pots, corral hay bedding, and desert bones (matched 1:1 to original FRMs!)
        if (pid == 33554795) // bowl1.frm -> shallow basin with wooden pestle
            return new(Vault13Dir + "V13_MortarPestle.glb", 0.62f, ArroyoSceneryCategory.TribalProp, "Almofariz e pilão tribal");
        if (pid == 33554796) // bowl2.frm -> wide shallow basin without pestle
            return new(RevampDir + "ArroyoShallowBowl.glb", 0.58f, ArroyoSceneryCategory.TribalProp, "Bacia de barro tribal");
        if (pid == 33554804) // pot1.frm -> small dark round clay pot
            return new(Vault13Dir + "V13_VaseShort.glb", 0.42f, ArroyoSceneryCategory.TribalProp, "Pote de barro tribal");
        if (pid == 33554814) // vase1.frm -> tall narrow banded ceremonial vase
            return new(Vault13Dir + "V13_VaseTall.glb", 0.34f, ArroyoSceneryCategory.TribalProp, "Vaso alto tribal");
        if (pid is 33556493 or 33556481) // pot001.frm, arcanm03.frm -> tall terracotta clay jars
            return new(RevampDir + "ArroyoTallClayJar.glb", 0.44f, ArroyoSceneryCategory.TribalProp, "Vaso de barro tribal");
        if (pid is 33556494 or 33556484) // pot002.frm, arcanm06.frm -> sturdy bulbous red-brown pots
            return new(ContainersDir + "MS09AncientPot.glb", 0.48f, ArroyoSceneryCategory.TribalProp, "Vaso de barro tribal");
        if (pid is 33556495 or 33556482) // pot003.frm, arcanm04.frm -> painted/wide tribal clay pots
            return new(OverhaulDir + "ArroyoClayPot01.glb", 0.44f, ArroyoSceneryCategory.TribalProp, "Vaso de barro tribal");
        if (pid is 33556496 or 33556483) // pot004.frm, arcanm05.frm -> small ochre/olive tribal pots
            return new(OverhaulDir + "ArroyoClayPot02.glb", 0.40f, ArroyoSceneryCategory.TribalProp, "Vaso de barro tribal");
        if (pid is >= 33555680 and <= 33555685) // haybed01..06.frm -> dry corral straw bedding
            return new(RevampDir + "ArroyoHayPile.glb", 1.38f, ArroyoSceneryCategory.Plant, "Palha do curral");
        if (pid == 33554516 && idx == 34) // bone03.frm
            return new(ContainersDir + "BonesRibCagePelvis.glb", 0.78f, ArroyoSceneryCategory.TribalProp, "Ossos do deserto");
        if (pid is 33554517 or 33554518 && idx is 35 or 36)
            return new(ContainersDir + "BonesRibCagePelvis.glb", 0.98f, ArroyoSceneryCategory.TribalProp, "Ossos do deserto");

        // Authentic Mutated Maize, Desert Gourds, Hakunin's Garden rows (gar001..2, GAR2001..3, corn1..9) & Sacred Datura herbs
        if (pid is 33554801 or 33554802 or 33554803 or 33555395 or 33555396 or 33555397 or 33555398 or 33555399 or 33555400 or 33556295 or 33556296 or 33556297 or 33556316 or 33556317)
        {
            string maize = (pid is 33554803 or 33555397 || DeterministicIndex(obj, 3) == 0)
                ? OverhaulDir + "ArroyoMaizeWithered.glb"
                : OverhaulDir + "ArroyoMaizeHealthy.glb";
            return new(maize, 1.32f, ArroyoSceneryCategory.Crop, "Milho mutante");
        }
        if (pid == 33554495) // tum1000.frm tumbleweed
            return new(OverhaulDir + "ArroyoTumbleweed.glb", 0.95f, ArroyoSceneryCategory.Plant, "Arbusto seco rolante");
        if (pid is 33554798 or 33554799)
            return new(OverhaulDir + "ArroyoGourd.glb", 1.15f, ArroyoSceneryCategory.Crop, "Abóbora / repolho mutante");
        if (pid is 33555375 or 33555376)
        {
            string herb = mapId == BridgeMapId
                ? BridgeGreenBushes[DeterministicIndex(obj, BridgeGreenBushes.Length)]
                : (pid == 33555376 ? OverhaulDir + "ArroyoDaturaBig.glb" : OverhaulDir + "ArroyoDatura.glb");
            return new(herb, mapId == BridgeMapId ? 1.55f : 1.05f, ArroyoSceneryCategory.Plant, "Erva silvestre de Arroyo");
        }

        // Classic West Coast desert cacti:
        //   cac1000.frm (PID 33554496, idx 49) -> Tall Saguaro Cactus (West upper plateau & East mid-cliff ledge on arbridge.map!)
        //   cac2000.frm (PID 33554497, idx 50) -> Round Barrel Cactus (East plateau, cliff ledges & South canyon base!)
        if (pid == 33554496 && idx == 49)
        {
            string cactus = mapId == BridgeMapId
                ? BridgeSaguaros[DeterministicIndex(obj, BridgeSaguaros.Length)]
                : DesertCactiTall[DeterministicIndex(obj, DesertCactiTall.Length)];
            float cw = cactus.Contains("Saguaro", StringComparison.Ordinal) ? 1.18f
                : cactus.Contains("OrganPipe", StringComparison.Ordinal) ? 1.35f
                : 1.08f;
            return new(cactus, cw, ArroyoSceneryCategory.Cactus, "Cacto saguaro do deserto");
        }
        if (pid == 33554497 && idx == 50)
            return new(BridgeDir + "BridgeBarrelCactus.glb",
                mapId == BridgeMapId ? 1.08f : 1.02f, ArroyoSceneryCategory.Cactus, "Cacto-barril");

        // Dark green round desert bushes (bush3.frm, 27x on arbridge.map)
        if (pid == 33555007)
            return new(BridgeGreenBushes[DeterministicIndex(obj, BridgeGreenBushes.Length)], 1.48f, ArroyoSceneryCategory.Plant, "Arbusto do deserto");

        // Varied desert scrub & golden-tan dry desert grass tufts (weed01..07, weed24)
        if (pid is 33554534 or 33554535 or 33554536 or 33554537 or 33554539 or 33554540 or 33554557 or 33554558 or 33554559)
        {
            if (mapId == BridgeMapId)
            {
                string tuft = BridgeDryGrassTufts[DeterministicIndex(obj, BridgeDryGrassTufts.Length)];
                float gw = tuft.Contains("BridgeDryGrass", StringComparison.Ordinal) ? 1.25f : 1.10f;
                return new(tuft, gw, ArroyoSceneryCategory.Plant, "Capim seco do deserto");
            }
            int si = DeterministicIndex(obj, DesertScrub.Length);
            string scrub = DesertScrub[si];
            float w = scrub.Contains("Agave", StringComparison.Ordinal) ? 0.95f
                : scrub.Contains("Tumbleweed", StringComparison.Ordinal) ? 0.85f
                : 1.12f;
            return new(scrub, w, ArroyoSceneryCategory.Plant, "Arbusto do deserto");
        }

        // Varied Desert Canyon Trees:
        // On arbridge.map (Map 5), match Fallout 2's iconic dark leafless/sparse desert scrub groves, gnarled rim dead bush
        // (tree1.frm), clothesline pole trees (tiles 19285 & 20685) and solitary bare dead south-plateau tree (tre1000.frm)!
        if (pid == 33554749) // tree2.frm stump
            return new(NatureDir + "BlastedForestBurntTreeStump01.glb", 1.15f, ArroyoSceneryCategory.Tree, "Toco de árvore");
        if (mapId == BridgeMapId && pid == 33554748) // tree1.frm perched right on North canyon rim lip east of Mynoc
            return new(BridgeDir + "BridgeRimDeadScrub01.glb", 1.85f, ArroyoSceneryCategory.Tree, "Árvore seca da borda do cânion");
        if (mapId == BridgeMapId && pid == 33554498) // tre1000.frm solitary bare dead tree on South desert plateau
            return new(BridgeDir + "BridgeDeadScrub01.glb", 1.50f, ArroyoSceneryCategory.Tree, "Árvore morta do deserto");
        if (mapId == BridgeMapId && obj.Header.Tile is 19285 or 20685) // Exact twin dead trees anchoring the hanging clothesline rope!
            return new(obj.Header.Tile == 19285 ? BridgeDir + "BridgeDeadScrub01.glb" : BridgeDir + "BridgeDeadScrub02.glb",
                1.35f, ArroyoSceneryCategory.Tree, "Árvore seca de Arroyo");
        if (mapId == BridgeMapId && pid is 33555377 or 33555378 or 33555379 or 33554750 or 33554751 or 33554752 or 33554753)
        {
            string tree = BridgeGroveTrees[DeterministicIndex(obj, BridgeGroveTrees.Length)];
            // Calibrate targetWidth to each tree's height/width proportion so groves stand ~3.4..4.6m tall!
            float tw = tree.Contains("DeadScrub01", StringComparison.Ordinal) ? 1.38f
                : tree.Contains("DeadScrub02", StringComparison.Ordinal) ? 1.50f
                : tree.Contains("DeadScrub03", StringComparison.Ordinal) ? 3.25f
                : tree.Contains("DeadScrub04", StringComparison.Ordinal) ? 3.35f
                : tree.Contains("TreeCanyonB", StringComparison.Ordinal) ? 2.55f
                : 3.05f;
            return new(tree, tw, ArroyoSceneryCategory.Tree, "Árvore seca de Arroyo");
        }
        if (pid is 33555377 or 33555378 or 33554752) // tree7, tree8, tree5 -> sparse live canyon/cedar trees
        {
            string tree = CanyonTreesLive[DeterministicIndex(obj, CanyonTreesLive.Length)];
            float tw = tree.EndsWith("CedarA.glb", StringComparison.Ordinal) ? 2.65f : 2.35f;
            return new(tree, tw, ArroyoSceneryCategory.Tree, "Árvore do cânion de Arroyo");
        }
        if (pid is 33555379 or 33554748 or 33554750 or 33554751 or 33554753 or 33554498) // tree9, tree1/3/4/6, tre1000
        {
            string tree = CanyonTreesDry[DeterministicIndex(obj, CanyonTreesDry.Length)];
            float tw = tree.EndsWith("DeadA.glb", StringComparison.Ordinal) ? 2.85f
                : tree.EndsWith("YuccaA.glb", StringComparison.Ordinal) ? 1.85f
                : 2.45f;
            return new(tree, tw, ArroyoSceneryCategory.Tree, "Árvore seca de Arroyo");
        }

        // Desert rubble / trash piles in Wilderness (trash2/3.frm) & weed09 / ROCKMB01 rocks
        if (pid is 33554744 or 33554745)
            return new(OverhaulDir + "ArroyoRubblePile02.glb", 1.65f, ArroyoSceneryCategory.Rock, "Entulho do deserto");
        bool useDarkRocks = mapId is BridgeMapId or GardenMapId or TempleMapId;
        if (pid is 33554542 or 33556235)
            return new(useDarkRocks ? BridgeDir + "BridgeDarkRock02.glb" : OverhaulDir + "ArroyoBoulder04.glb", 1.05f, ArroyoSceneryCategory.Rock, "Pedras do deserto");

        // Varied Zion Canyon boulders, desert rocks & mountain walls (Maps 4/5/35/126 non-NaturePresentation PIDs)
        if (pid is 33554506 or 33554507 or 33554511 or 33554512 or 33554524 or 33554525 or 33554862 or 33554863 or 33554864 or 33554866 or 33554867)
            return new(useDarkRocks ? BridgeDarkRocks[DeterministicIndex(obj, BridgeDarkRocks.Length)] : CanyonBoulders[DeterministicIndex(obj, CanyonBoulders.Length)],
                mapId == BridgeMapId ? 0.85f : 1.05f, ArroyoSceneryCategory.Rock, "Pedra do deserto");
        if (pid is 33554510 or 33554522 or 33554523 or 33554710 or 33554711 or 33554712 or 33554860 or 33554861 or 33554893 or 33554894 or 33554896 or 33555120)
            return new(useDarkRocks ? BridgeDarkRocks[DeterministicIndex(obj, BridgeDarkRocks.Length)] : CanyonBoulders[DeterministicIndex(obj, 2)],
                mapId == BridgeMapId ? 0.92f : mapId == TempleMapId ? 1.28f : 1.48f, ArroyoSceneryCategory.Rock, "Formação rochosa");
        if (pid is 33555123 or 33555124 or 33555125 or 33555126 or 33555127 or 33555128 or 33555802 or 33555803)
        {
            string cliff = (DeterministicIndex(obj, 2) == 0) ? OverhaulDir + "ArroyoCanyonWall01.glb" : OverhaulDir + "ArroyoCanyonWall02.glb";
            return new(cliff, 6.40f, ArroyoSceneryCategory.Cliff, "Parede de desfiladeiro");
        }

        // Radioactive goo / toxic slime pools (Map 35 Smoke wilderness) & desert spring puddle
        if (IsToxicPool(obj))
            return new("", 2.25f, ArroyoSceneryCategory.ToxicPool, "Poça radioativa");
        if (IsWaterPool(obj))
            return new("", 2.10f, ArroyoSceneryCategory.WaterPool, "Nascente do deserto");

        return null;
    }

    /// <summary>
    /// Groups multi-hex Arroyo structures (tribal hide lodges, Vault Dweller monument, Great Bridge suspension span
    /// and layered Zion canyon cliff formations) from live <see cref="PreviewLayout"/> objects.
    /// </summary>
    public static ArroyoStructureCluster[] BuildStructures(int mapId, IReadOnlyList<PreviewObject> objects)
    {
        if (!IsArroyoExteriorMap(mapId) || objects.Count == 0) return Array.Empty<ArroyoStructureCluster>();
        var result = new List<ArroyoStructureCluster>();

        // 1) Tribal Hide Lodges: cluster contiguous yurt walls (ybk1* + yar1* + yar2*) into one weathered tribal lodge per cluster.
        var yurtWalls = objects.Where(o => !o.Hidden && IsYurtWall(o.Source)).ToArray();
        var yurtClusters = ClusterByDistance(yurtWalls, maxDistance: 5.8);
        var accessories = objects.Where(o => !o.Hidden && IsYurtAccessory(o.Source)).ToArray();
        var claimedAccessories = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < yurtClusters.Count; i++)
        {
            List<PreviewObject> group = yurtClusters[i];
            if (group.Count < 4) continue; // ignore stray wall pieces
            double minX = group.Min(o => o.Position.X), maxX = group.Max(o => o.Position.X);
            double minZ = group.Min(o => o.Position.Z), maxZ = group.Max(o => o.Position.Z);
            var center = new GroundPoint((minX + maxX) * 0.5, (minZ + maxZ) * 0.5);
            float spanX = (float)Math.Max(2.8, maxX - minX + 1.25);
            float spanZ = (float)Math.Max(2.8, maxZ - minZ + 1.25);

            var memberKeys = group.Select(o => o.Source.Key).ToList();
            double radius = Math.Max(spanX, spanZ) * 0.65 + 1.2;
            foreach (PreviewObject acc in accessories)
            {
                if (claimedAccessories.Contains(acc.Source.Key)) continue;
                double d = Hypot(acc.Position.X - center.X, acc.Position.Z - center.Z);
                if (d <= radius)
                {
                    claimedAccessories.Add(acc.Source.Key);
                    memberKeys.Add(acc.Source.Key);
                }
            }

            // Open-awning stitched-hide tribal lodges ONLY (zero wooden doors!).
            // Original Fallout 2 wall art defines exact doorway orientation:
            //   yar1* (FID idx 1219..1230) -> exception opening front-left (-X / SW, e.g., right of Vault Dweller Head & south Village)
            //   yar2* (FID idx 1231..1242) -> standard opening front-right (+Z / SE, facing the player's fixed isometric camera)
            bool opensFrontLeft = group.Any(o => (o.Source.Header.Fid & 0xFFF) is >= 1219 and <= 1230);
            string asset = opensFrontLeft
                ? OverhaulDir + "ArroyoLodgeOpenSide.glb"
                : (i % 2 == 0 ? OverhaulDir + "ArroyoLodgeOpenEnd.glb" : OverhaulDir + "ArroyoLodgeOpenEndB.glb");

            result.Add(new ArroyoStructureCluster(
                Id: $"ArroyoYurt_{mapId}_{i + 1}",
                Category: ArroyoSceneryCategory.Yurt,
                AssetPath: asset,
                DisplayLabel: "Tenda tribal de Arroyo",
                Center: center,
                Width: spanX,
                Length: spanZ,
                YawRadians: 0f, // Exact world-aligned 6.06 x 9.00 wall footprint & doorway gap pre-oriented in GLB
                RepeatSegments: 1,
                MemberKeys: memberKeys.ToArray()));
        }

        // 1a) Arroyo Village NW Temple of Trials Exit Mountain Cliff Wall & Cave Arch (mount01/02/07/08)
        if (mapId == VillageMapId)
        {
            var cliffPieces = objects.Where(o => !o.Hidden && IsVillageTempleExitCliff(mapId, o.Source)).ToArray();
            if (cliffPieces.Length > 0)
            {
                // Anchor directly on the Temple of Trials exit cave mouth (destMap=3 exit grid hexes 8094/8096/8295 at ~19.05, -61.25).
                var templeExitHexes = objects
                    .Where(o => o.Kind == PreviewKind.Exit && o.Source.State.TryGetValue("destinationMap", out int dm) && dm == 3)
                    .ToArray();
                GroundPoint caveAnchor = templeExitHexes.Length > 0
                    ? new GroundPoint(templeExitHexes.Average(o => o.Position.X), templeExitHexes.Average(o => o.Position.Z))
                    : new GroundPoint(19.05, -61.25);
                result.Add(new ArroyoStructureCluster(
                    Id: "ArroyoTempleExitCliff",
                    Category: ArroyoSceneryCategory.Cliff,
                    AssetPath: OverhaulDir + "ArroyoCaveEntrance.glb",
                    DisplayLabel: "Paredão e caverna do Templo dos Ensaios",
                    Center: caveAnchor,
                    Width: 16.5f,
                    Length: 11.5f,
                    YawRadians: 0.06f,
                    RepeatSegments: 1,
                    MemberKeys: cliffPieces.Select(o => o.Source.Key).ToArray()));
            }
        }

        // 1b) Arroyo Village central Vault Dweller carved stone head monument (head1..3.frm)
        if (mapId == VillageMapId)
        {
            var heads = objects.Where(o => !o.Hidden && IsVaultDwellerMonument(o.Source)).ToArray();
            if (heads.Length > 0)
            {
                // Anchor head at head1.frm (PID 33555369) if present, else average of the monument pieces.
                PreviewObject? mainHead = heads.FirstOrDefault(o => o.Source.Header.Pid == 33555369);
                var center = mainHead != null
                    ? mainHead.Position
                    : new GroundPoint(heads.Average(o => o.Position.X), heads.Average(o => o.Position.Z));
                result.Add(new ArroyoStructureCluster(
                    Id: "ArroyoVaultDwellerMonument",
                    Category: ArroyoSceneryCategory.TribalProp,
                    AssetPath: OverhaulDir + "ArroyoChosenOneShrine.glb",
                    DisplayLabel: "Santuário do Vault Dweller",
                    Center: center,
                    Width: 7.45f,
                    Length: 7.45f,
                    YawRadians: 0.08f, // Angled ~34 deg toward SE/bottom-right matching original Fallout 2 head1..3.frm
                    RepeatSegments: 1,
                    MemberKeys: heads.Select(o => o.Source.Key).ToArray()));
            }
        }

        // 1c) Arroyo Village Brahmin Corral: unified, razor-straight 4-sided rustic timber ranch pen with closed corners
        // and flush South gate (replaces overlapping per-tile hex-staggered rail segments and missing NW/SE corner tiles).
        if (mapId == VillageMapId)
        {
            var corralPieces = objects.Where(o => !o.Hidden
                && (IsWoodenFenceWall(o.Source) || (ObjectTypeOf(o.Source) == 2 && o.Source.Header.Pid == 33554519))).ToArray();
            if (corralPieces.Length >= 12)
            {
                double minX = corralPieces.Min(o => o.Position.X), maxX = corralPieces.Max(o => o.Position.X);
                double minZ = corralPieces.Min(o => o.Position.Z + FenceVisualZOffset(o.Source));
                double maxZ = corralPieces.Max(o => o.Position.Z + FenceVisualZOffset(o.Source));
                result.Add(new ArroyoStructureCluster(
                    Id: "ArroyoBrahminCorral",
                    Category: ArroyoSceneryCategory.Fence,
                    AssetPath: OverhaulDir + "ArroyoCorralRail01.glb",
                    DisplayLabel: "Cerca rústica do curral de Brahmin",
                    Center: new GroundPoint((minX + maxX) * 0.5, (minZ + maxZ) * 0.5),
                    Width: (float)(maxX - minX),
                    Length: (float)(maxZ - minZ),
                    YawRadians: 0f,
                    RepeatSegments: 1,
                    MemberKeys: corralPieces.Select(o => o.Source.Key).ToArray()));
            }
        }

        // 1d) Arroyo Wilderness (argarden.map) continuous NW mountain canyon escarpment (mount01..06)
        if (mapId == GardenMapId)
        {
            var gardenCliffs = objects.Where(o => !o.Hidden && IsGardenMountainCliff(mapId, o.Source)).ToArray();
            if (gardenCliffs.Length > 0)
            {
                double minX = gardenCliffs.Min(o => o.Position.X), maxX = gardenCliffs.Max(o => o.Position.X);
                double minZ = gardenCliffs.Min(o => o.Position.Z), maxZ = gardenCliffs.Max(o => o.Position.Z);
                result.Add(new ArroyoStructureCluster(
                    Id: "ArroyoGardenCliffWall",
                    Category: ArroyoSceneryCategory.Cliff,
                    AssetPath: OverhaulDir + "ArroyoBoulder04.glb",
                    DisplayLabel: "Paredão rochoso de Arroyo",
                    Center: new GroundPoint((minX + maxX) * 0.5, (minZ + maxZ) * 0.5),
                    Width: (float)Math.Max(18.0, maxX - minX + 12.0),
                    Length: (float)Math.Max(10.0, maxZ - minZ + 8.0),
                    YawRadians: 0f,
                    RepeatSegments: 1,
                    MemberKeys: gardenCliffs.Select(o => o.Source.Key).ToArray()));
            }
        }

        // 1e) Temple of Trials Exterior Entrance (artemple.map, Map 126): custom monumental Temple Entrance facade
        // carved into the Arroyo canyon cliff face, two burning stone braziers (tiles 17294/17278), walkable central
        // staircase up to hex 16486 / doorway exits (15686/15885/15887) and continuous flanking Mojave cliff walls.
        if (mapId == TempleMapId)
        {
            var templePieces = objects.Where(o => !o.Hidden && IsTempleEntranceFacade(mapId, o.Source)).ToArray();
            if (templePieces.Length > 0)
            {
                var braziers = templePieces.Where(o => IsTempleEntranceBrazier(o.Source)).ToArray();
                GroundPoint anchor = braziers.Length >= 2
                    ? new GroundPoint(
                        braziers.Average(o => o.Position.X) + ArroyoTempleEntrance.AnchorXOffsetFromFirepits,
                        braziers.Average(o => o.Position.Z) + ArroyoTempleEntrance.AnchorZOffsetFromFirepits)
                    : ArroyoTempleEntrance.DefaultAnchor;
                result.Add(new ArroyoStructureCluster(
                    Id: "ArroyoTempleEntrance",
                    Category: ArroyoSceneryCategory.Cliff,
                    AssetPath: OverhaulDir + "ArroyoTempleEntrance.glb",
                    DisplayLabel: "Entrada do Templo dos Ensaios",
                    Center: anchor,
                    Width: 26.5f,
                    Length: 13.5f,
                    YawRadians: 0f,
                    RepeatSegments: 1,
                    MemberKeys: templePieces.Select(o => o.Source.Key).ToArray()));
            }
        }

        // 2) Great Suspension Bridge (arbridge.map): bespoke 25.9m x 2.6m weathered timber & braided-rope hero bridge
        // centered strictly on the walkable 2-hex bridge deck (col 105..106, X = rails + 1.30m) spanning Z = 99.1..125.0!
        // Canyon walls, ledges, petroglyphs, dark crags, pale anchor rocks & clothesline are built by ArroyoBridgeCanyonPreview.
        if (mapId == BridgeMapId)
        {
            var rails = objects.Where(o => !o.Hidden && IsBridgeRailing(o.Source)).ToArray();
            var canyons = objects.Where(o => !o.Hidden && IsBridgeCanyon(o.Source)).ToArray();
            var clothesline = objects.Where(o => !o.Hidden && o.Source.Header.Pid == 33555354).ToArray();
            if (rails.Length > 0)
            {
                double minZ = rails.Min(o => o.Position.Z), maxZ = rails.Max(o => o.Position.Z);
                // arail00..25 sit along the West (left) railing (col 107, absX=79.75); walkable bridge centerline is +1.30m East (absX=81.05)!
                double centerX = rails.Average(o => o.Position.X) + 1.30;
                double centerZ = (minZ + maxZ) * 0.5 + 0.17;
                var center = new GroundPoint(centerX, centerZ);
                float length = MathF.Max(ArroyoBridgeCanyon.BridgeLengthMeters, (float)(maxZ - minZ) + 0.90f);

                var members = rails.Concat(canyons).Concat(clothesline).Select(o => o.Source.Key).Distinct().ToArray();
                result.Add(new ArroyoStructureCluster(
                    Id: "ArroyoGreatBridge_Span",
                    Category: ArroyoSceneryCategory.Bridge,
                    AssetPath: BridgeDir + "ArroyoGreatBridge.glb",
                    DisplayLabel: "Grande Ponte de Arroyo",
                    Center: center,
                    Width: ArroyoBridgeCanyon.BridgeWidthMeters,
                    Length: length,
                    YawRadians: 0f,
                    RepeatSegments: 2,
                    MemberKeys: members));
            }
        }

        return result.ToArray();
    }

    /// <summary>
    /// Computes an exact orthogonal yaw (along world +Z or world +X) for Fallout 2 wooden fence segments, avoiding
    /// 30-degree hex-row sawtooth artifacts on North/South fences (<c>fen3*</c>, <c>fen7*</c>, <c>fen9*</c>).
    /// </summary>
    public static float ComputeFenceYaw(PreviewObject fence, IReadOnlyList<PreviewObject> allFences)
    {
        int type = ObjectTypeOf(fence.Source);
        int idx = fence.Source.Header.Fid & 0xFFF;
        if (type == 3)
        {
            if (idx is 320 or 321 or 325 or 326) return 0f;
            if (idx is 322 or 323 or 328 or 329 or 331 or 332) return MathF.PI * 0.5f;
        }
        if (fence.Source.Header.Pid == 33554519) return MathF.PI * 0.5f;

        PreviewObject? closest = null;
        double bestDist = 3.2;
        foreach (PreviewObject other in allFences)
        {
            if (other.Source.Key == fence.Source.Key) continue;
            double d = Hypot(other.Position.X - fence.Position.X, other.Position.Z - fence.Position.Z);
            if (d > 0.1 && d < bestDist) { bestDist = d; closest = other; }
        }
        if (closest != null)
            return MathF.Atan2((float)(closest.Position.X - fence.Position.X), (float)(closest.Position.Z - fence.Position.Z));
        return MathF.PI * 0.5f;
    }

    /// <summary>
    /// Small visual-only Z offset (±0.25 hex) that aligns odd/even hex-staggered North/South fence sprites onto a
    /// seamless straight corral rail without moving any original <c>StaticBody3D</c> collider.
    /// </summary>
    public static float FenceVisualZOffset(MapObject obj)
    {
        if (ObjectTypeOf(obj) == 3)
        {
            int idx = obj.Header.Fid & 0xFFF;
            if (idx is 323 or 329) return 0.25f;
            if (idx is 319 or 322 or 324 or 327 or 328 or 330 or 331 or 332) return -0.25f;
        }
        if (obj.Header.Pid == 33554519) return 0.25f;
        return 0f;
    }

    /// <summary>
    /// Computes a subtle presentation-only XZ adjustment so interior and exterior props around Arroyo's squircle
    /// tribal lodges (<c>ArroyoLodgeOpenEnd/Side.glb</c>) never clip into <c>TentWalls</c>, while keeping every
    /// original <c>StaticBody3D</c> hex, collision shape and picking identity completely unchanged.
    /// </summary>
    public static GroundPoint ComputeYurtClearancePosition(
        GroundPoint worldPos,
        float halfExtentX,
        float halfExtentZ,
        IReadOnlyList<ArroyoStructureCluster> yurts)
    {
        if (yurts.Count == 0) return worldPos;
        ArroyoStructureCluster? nearest = null;
        double bestDistSq = double.PositiveInfinity;
        for (int i = 0; i < yurts.Count; i++)
        {
            ArroyoStructureCluster y = yurts[i];
            if (y.Category != ArroyoSceneryCategory.Yurt) continue;
            double dx0 = worldPos.X - y.Center.X;
            double dz0 = worldPos.Z - y.Center.Z;
            if (Math.Abs(dx0) > 6.2 || Math.Abs(dz0) > 7.2) continue;
            double d2 = dx0 * dx0 + dz0 * dz0;
            if (d2 < bestDistSq) { bestDistSq = d2; nearest = y; }
        }
        if (nearest == null) return worldPos;

        bool isSide = nearest.AssetPath.EndsWith("ArroyoLodgeOpenSide.glb", StringComparison.OrdinalIgnoreCase);
        double dx = worldPos.X - nearest.Center.X;
        double dz = worldPos.Z - nearest.Center.Z;

        // Classify whether this prop lives INSIDE the lodge or OUTSIDE beside its exterior wall.
        // Original interior hexes satisfy (|dx|/3.00)^4.2 + (|dz|/4.45)^4.2 < 0.90 (all rel X in [-2.17..+2.17], Z in [-3.50..+3.50]).
        double wallMetric = Math.Pow(Math.Abs(dx) / 3.00, 4.2) + Math.Pow(Math.Abs(dz) / 4.45, 4.2);
        bool isInside = wallMetric < 0.90;

        if (isInside)
        {
            // Safe inner squircle strictly inside TentWalls (accounting for canvas wall thickness & corner bevels).
            double rxIn = isSide ? 2.66 : 2.74;
            double rzIn = 3.96;
            double hx = Math.Max(0.18, halfExtentX);
            double hz = Math.Max(0.18, halfExtentZ);

            for (int iter = 0; iter < 12; iter++)
            {
                double worstVal = 0.0;
                double worstCx = 0.0, worstCz = 0.0;
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        double cx = dx + sx * hx;
                        double cz = dz + sz * hz;
                        double v = Math.Pow(Math.Abs(cx) / rxIn, 4.0) + Math.Pow(Math.Abs(cz) / rzIn, 4.0);
                        if (v > worstVal) { worstVal = v; worstCx = cx; worstCz = cz; }
                    }
                }
                if (worstVal <= 1.0) break;
                // Push inward along the inward squircle gradient at the worst-violating footprint corner.
                double gx = 4.0 * Math.Sign(worstCx) * Math.Pow(Math.Abs(worstCx) / rxIn, 3.0) / rxIn;
                double gz = 4.0 * Math.Sign(worstCz) * Math.Pow(Math.Abs(worstCz) / rzIn, 3.0) / rzIn;
                double gLen = Math.Sqrt(gx * gx + gz * gz);
                if (gLen < 1e-6) break;
                double step = Math.Min(0.16, (worstVal - 0.985) / gLen);
                dx -= (gx / gLen) * step;
                dz -= (gz / gLen) * step;
            }
            return new GroundPoint(nearest.Center.X + dx, nearest.Center.Z + dz);
        }
        else
        {
            // Exterior props (pots beside outer hide walls, firepits in front of awning): keep clear of outer canvas skirt & stakes!
            double marginX = Math.Max(0.22, halfExtentX) + 0.24;
            double marginZ = Math.Max(0.22, halfExtentZ) + 0.24;
            double minX = (isSide ? -4.04 : -3.40) - marginX;
            double maxX = (isSide ? 3.45 : 3.40) + marginX;
            double minZ = (isSide ? -5.12 : -4.85) - marginZ;
            double maxZ = (isSide ? 5.20 : 4.92) + marginZ;
            // End-opening lodges project an entrance awning canopy toward +Z around dx in [-1.5..+1.5].
            if (!isSide && dz > 4.2 && dx > -1.6 && dx < 1.8)
                maxZ = Math.Max(maxZ, 5.78 + marginZ);

            // Only push out if the exterior prop actually intrudes into the tent's outer wall/awning zone.
            if (dx > minX && dx < maxX && dz > minZ && dz < maxZ)
            {
                double penLeft = dx - minX;
                double penRight = maxX - dx;
                double penNorth = dz - minZ;
                double penSouth = maxZ - dz;
                double minPen = Math.Min(Math.Min(penLeft, penRight), Math.Min(penNorth, penSouth));
                if (minPen == penLeft) dx = minX;
                else if (minPen == penRight) dx = maxX;
                else if (minPen == penNorth) dz = minZ;
                else dz = maxZ;
            }
            return new GroundPoint(nearest.Center.X + dx, nearest.Center.Z + dz);
        }
    }

    /// <summary>
    /// Separates visual placement when a shallow bowl shares the exact same hex with a tall clay pot/container
    /// (e.g. Arroyo Village East tent hexes 22284 &amp; 22286, cave-foot hex 9092) so they sit cleanly side-by-side.
    /// </summary>
    public static GroundPoint ComputeSharedHexSeparation(
        PreviewObject obj,
        IReadOnlyList<PreviewObject> allObjects,
        IReadOnlyList<ArroyoStructureCluster> yurts)
    {
        if (obj.Source.Header.Pid is not (33554795 or 33554796)) return obj.Position; // bowl1 / bowl2 only
        bool hasSiblingPot = allObjects.Any(other =>
            !other.Hidden
            && other.Source.Key != obj.Source.Key
            && other.Source.Header.Tile == obj.Source.Header.Tile
            && ((ObjectTypeOf(other.Source) == 0 && other.Source.Subtype == 1)
                || other.Source.Header.Pid is 33554804 or 33554814 or 33556481 or 33556482 or 33556483 or 33556484
                    or 33556493 or 33556494 or 33556495 or 33556496));
        if (!hasSiblingPot) return obj.Position;

        // Nudge the shallow bowl ~0.48m toward the nearest yurt center (or SW outdoors) so it rests neatly beside the jar.
        ArroyoStructureCluster? yurt = yurts
            .Where(y => y.Category == ArroyoSceneryCategory.Yurt)
            .OrderBy(y => Hypot(obj.Position.X - y.Center.X, obj.Position.Z - y.Center.Z))
            .FirstOrDefault();
        if (yurt != null && Hypot(obj.Position.X - yurt.Center.X, obj.Position.Z - yurt.Center.Z) < 6.5)
        {
            double vx = yurt.Center.X - obj.Position.X;
            double vz = yurt.Center.Z - obj.Position.Z;
            double len = Hypot(vx, vz);
            if (len > 0.1)
                return new GroundPoint(obj.Position.X + (vx / len) * 0.50, obj.Position.Z + (vz / len) * 0.50);
        }
        return new GroundPoint(obj.Position.X - 0.42, obj.Position.Z + 0.28);
    }

    /// <summary>
    /// Canonical interior placement for the Brahmin Corral watering trough &amp; companion water barrel in <c>arvillag.map</c>:
    /// cleanly inside the North fence rail with &gt;0.55m separation between barrel and trough and clear of all Brahmins &amp; hay piles.
    /// </summary>
    public static (GroundPoint TroughPos, float TroughWidth, GroundPoint BarrelPos, float BarrelWidth) BrahminCorralTroughAndBarrel() =>
        (new GroundPoint(44.15, -36.35), 1.92f, new GroundPoint(42.20, -36.35), 0.74f);

    private static List<List<PreviewObject>> ClusterByDistance(PreviewObject[] items, double maxDistance)
    {
        var clusters = new List<List<PreviewObject>>();
        bool[] visited = new bool[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            if (visited[i]) continue;
            var group = new List<PreviewObject>();
            var queue = new Queue<int>();
            visited[i] = true;
            queue.Enqueue(i);
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                group.Add(items[cur]);
                for (int j = 0; j < items.Length; j++)
                {
                    if (visited[j]) continue;
                    double d = Hypot(items[cur].Position.X - items[j].Position.X, items[cur].Position.Z - items[j].Position.Z);
                    if (d <= maxDistance)
                    {
                        visited[j] = true;
                        queue.Enqueue(j);
                    }
                }
            }
            clusters.Add(group);
        }
        return clusters;
    }
}
