using System;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

public enum KlamathCanyonPropCategory : byte
{
    Tree = 0,
    BoulderMound = 1,
    Cobbles = 2,
    Pebbles = 3,
    GreenShrub = 4,
    DryBush = 5,
    GoldenGrass = 6,
    Crop = 7,
    Clutter = 8,
    SuppressOnly = 9 // Vertibird pieces (unified), NW cliff mounts (unified), BLACK002/003 masks, invisible blockers
}

/// <summary>Deterministic 3D presentation mapping for a single Klamath Canyon (<c>klacanyn.map</c>, Map 48) scenery object.</summary>
public sealed record KlamathCanyonPropSpec(
    string AssetPath,
    float TargetWidth,
    float TargetHeight,
    KlamathCanyonPropCategory Category,
    string DisplayLabel,
    float YawRadians = 0f,
    float SinkY = 0.04f,
    bool PreserveNativeScale = true,
    bool UseGoldenGrass = false,
    int GrassTuftCount = 1,
    float GrassSpread = 0.28f);

/// <summary>
/// Pure .NET catalog mapping every verified Fallout 2 scenery FRM/PID on Klamath Canyon (<c>maps/klacanyn.map</c>, Map 48)
/// to dedicated Klamath Canyon 3D assets (Crashed Enclave VB-02 Vertibird, stacked river-boulder mounds, dark Oregon
/// canyon trees, cobbles, pebbles, petrified wood, golden bunchgrass, lush green shrubs, and classic blood gore pools).
/// </summary>
public static class KlamathCanyonCatalog
{
    public const int CanyonMapId = 48;

    // Hero Vertibird scenery PIDs (VERTI10..15 crashed machine + VERTI16..18 flat shadow pieces)
    public const int VertibirdFirstPid = 0x020006A1;
    public const int VertibirdLastMeshPid = 0x020006A6;
    public const int VertibirdLastShadowPid = 0x020006A9;
    public const int VertibirdNosePid = 0x020006A1;    // VERTI10.FRM (tile 17699)
    public const int VertibirdMidPid = 0x020006A4;     // VERTI13.FRM (tile 17096)
    public const int VertibirdTailPid = 0x020006A5;    // VERTI14.FRM (tile 17092)
    public const int VertibirdNwRotorPid = 0x020006A2; // VERTI11.FRM (tile 16901)
    public const int VertibirdSeRotorPid = 0x020006A3; // VERTI12.FRM (tile 18896)

    // Dead Enclave Advanced Power Armor soldier hexes (for classic Fallout visceral blood pools beneath Claude's APA corpses)
    public const int EnclaveWestCorpseTile = 17102; // PID 0x01000123 (hanpwrrp.frm — vivid blood pool under NW wing!)
    public const int EnclaveSeCorpseTile = 19701;   // PID 0x01000124 (hanpwrrd.frm — carrying Yellow Reactor Keycard)

    public const string CanyonDir = "res://Assets/Klamath/Canyon/";
    public const string KlamathPropsDir = "res://Assets/Klamath/Downtown/Props/";
    public const string GardenCliffDir = "res://Assets/Arroyo/Overhaul/GardenCliff/";
    public const string ArroyoBridgeDir = "res://Assets/Arroyo/Bridge/";
    public const string ArroyoOverhaulDir = "res://Assets/Arroyo/Overhaul/";

    // Dedicated Klamath Canyon 3D hero & environment GLBs (built by tools/klamath/build_klamath_canyon_assets.py)
    public const string VertibirdCrashedAsset = CanyonDir + "Kla_Canyon_VertibirdCrashed.glb";
    public const string BoulderMoundAAsset = CanyonDir + "Kla_Canyon_BoulderMound_A.glb";
    public const string BoulderMoundBAsset = CanyonDir + "Kla_Canyon_BoulderMound_B.glb";
    public const string BoulderMoundCAsset = CanyonDir + "Kla_Canyon_BoulderMound_C.glb";
    public const string BoulderMoundDAsset = CanyonDir + "Kla_Canyon_BoulderMound_D.glb";
    public const string CobblesAAsset = CanyonDir + "Kla_Canyon_Cobbles_A.glb";
    public const string CobblesBAsset = CanyonDir + "Kla_Canyon_Cobbles_B.glb";
    public const string PebblesAAsset = CanyonDir + "Kla_Canyon_Pebbles_A.glb";
    public const string PebblesBAsset = CanyonDir + "Kla_Canyon_Pebbles_B.glb";
    public const string PetrifiedWoodAsset = CanyonDir + "Kla_Canyon_PetrifiedWood.glb";
    public const string DryScrubMoundAsset = CanyonDir + "Kla_Canyon_DryScrubMound.glb";
    public const string TreeAAsset = CanyonDir + "Kla_Canyon_Tree_A.glb";
    public const string TreeBAsset = CanyonDir + "Kla_Canyon_Tree_B.glb";
    public const string TreeCAsset = CanyonDir + "Kla_Canyon_Tree_C.glb";
    public const string GreenShrubAAsset = CanyonDir + "Kla_Canyon_GreenShrub_A.glb";
    public const string GreenShrubBAsset = CanyonDir + "Kla_Canyon_GreenShrub_B.glb";

    // Classic Fallout blood pools under the two dead Enclave Power Armor soldiers
    public const string BloodPoolLargeAsset = KlamathPropsDir + "Kla_Gore_BloodPool_Lg.glb";
    public const string BloodPoolMediumAsset = KlamathPropsDir + "Kla_Gore_BloodPool_Md.glb";

    public static bool IsKlamathCanyonMap(int mapId) => mapId == CanyonMapId;

    public static bool IsVertibirdPid(int pid) => pid is >= VertibirdFirstPid and <= VertibirdLastShadowPid;

    public static bool IsMountainCliffArt(string artName) =>
        NormalizeStem(artName).StartsWith("mount", StringComparison.Ordinal);

    public static string NormalizeStem(string? artName)
    {
        if (string.IsNullOrWhiteSpace(artName)) return "";
        string s = artName.Trim();
        int slash = s.LastIndexOfAny(new[] { '/', '\\' });
        if (slash >= 0) s = s[(slash + 1)..];
        int dot = s.LastIndexOf('.');
        if (dot > 0) s = s[..dot];
        return s.ToLowerInvariant();
    }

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
    /// Resolves any Klamath Canyon scenery FRM into its authentic 3D presentation spec.
    /// Every single one of the 48 distinct scenery entries in <c>KLACANYN.MAP</c> is mapped explicitly.
    /// </summary>
    public static KlamathCanyonPropSpec? TryResolveScenery(string artName, int pid, int tile, int offset)
    {
        string s = NormalizeStem(artName);
        if (string.IsNullOrEmpty(s)) return null;

        // Technical invisible blockers, map-edge black border masks, unified Vertibird pieces & unified NW mountain cliffs
        if (s == "block"
            || s.StartsWith("black", StringComparison.Ordinal)
            || s.StartsWith("verti", StringComparison.Ordinal)
            || s.StartsWith("mount", StringComparison.Ordinal)
            || IsVertibirdPid(pid))
        {
            return new("", 0f, 0f, KlamathCanyonPropCategory.SuppressOnly, "Unified / Technical");
        }

        uint h = HashSeed(tile, offset);
        float yaw = (h & 255u) * (MathF.Tau / 256f);
        float scaleJitter = 0.88f + (((h >> 8) & 31u) / 31f) * 0.24f; // 0.88..1.12 organic variation

        // --- 1. Dense Slender Dark Oregon Canyon Forest (TREE7 x101, TREE8 x140, TREE9 x81, tree1 x1, tree5 x2) ---
        if (s == "tree7")
            return new(TreeAAsset, 2.70f * scaleJitter, 4.95f * scaleJitter, KlamathCanyonPropCategory.Tree, "Canyon Tree", yaw, SinkY: 0.08f, PreserveNativeScale: false);
        if (s == "tree8")
            return new(TreeBAsset, 2.45f * scaleJitter, 5.20f * scaleJitter, KlamathCanyonPropCategory.Tree, "Canyon Tree", yaw, SinkY: 0.08f, PreserveNativeScale: false);
        if (s == "tree9")
            return new(TreeCAsset, 2.55f * scaleJitter, 4.75f * scaleJitter, KlamathCanyonPropCategory.Tree, "Canyon Tree", yaw, SinkY: 0.08f, PreserveNativeScale: false);
        if (s == "tree1")
            return new(TreeCAsset, 2.75f, 4.35f, KlamathCanyonPropCategory.Tree, "Dead Tree", yaw, SinkY: 0.10f, PreserveNativeScale: false);
        if (s == "tree5")
            return new(ArroyoBridgeDir + "BridgeRimDeadScrub01.glb", 1.70f, 3.65f, KlamathCanyonPropCategory.Tree, "Dead Sapling", yaw, SinkY: 0.08f, PreserveNativeScale: false);

        // --- 2. Stacked Canyon Boulder Cairns & Outcrops (rock07 x9, rock08 x9, rock09 x15, rock10 x12) ---
        if (s == "rock07")
            return new(BoulderMoundAAsset, 2.85f * scaleJitter, 2.15f * scaleJitter, KlamathCanyonPropCategory.BoulderMound, "Large Rock Pile", yaw, SinkY: 0.08f, PreserveNativeScale: false);
        if (s == "rock08")
            return new(BoulderMoundBAsset, 3.05f * scaleJitter, 2.30f * scaleJitter, KlamathCanyonPropCategory.BoulderMound, "Large Rock Pile", yaw, SinkY: 0.08f, PreserveNativeScale: false);
        if (s == "rock09")
            return new(BoulderMoundCAsset, 2.35f * scaleJitter, 1.32f * scaleJitter, KlamathCanyonPropCategory.BoulderMound, "Rocks", yaw, SinkY: 0.06f, PreserveNativeScale: false);
        if (s == "rock10")
            return new(BoulderMoundDAsset, 2.00f * scaleJitter, 1.15f * scaleJitter, KlamathCanyonPropCategory.BoulderMound, "Small Rock Pile", yaw, SinkY: 0.06f, PreserveNativeScale: false);

        // --- 3. Ground Scatter Cobbles (roks x9, roks2 x51, roks3 x14) ---
        if (s is "roks" or "roks2" or "roks3")
        {
            string cobAsset = (h & 1u) == 0u ? CobblesAAsset : CobblesBAsset;
            float cw = (s == "roks2" ? 1.18f : 1.02f) * scaleJitter;
            return new(cobAsset, cw, 0.25f * scaleJitter, KlamathCanyonPropCategory.Cobbles, "Rocks", yaw, SinkY: 0.02f, PreserveNativeScale: false);
        }

        // --- 4. Small Scattered Canyon Pebbles (eggs5 x5, eggs6 x7, eggs7 x270) ---
        if (s is "eggs5" or "eggs6" or "eggs7")
        {
            string pebAsset = (h & 1u) == 0u ? PebblesAAsset : PebblesBAsset;
            float pw = (s == "eggs7" ? 0.66f : 0.56f) * scaleJitter;
            return new(pebAsset, pw, 0.09f * scaleJitter, KlamathCanyonPropCategory.Pebbles, "Small Rocks", yaw, SinkY: 0.015f, PreserveNativeScale: false);
        }

        // --- 5. Vivid Deep-Green Leafy Canyon Shrubs (MARYJ01 x13, MARYJ02 x22) ---
        if (s is "maryj01" or "maryj02")
        {
            string bushAsset = s == "maryj01" ? GreenShrubAAsset : GreenShrubBAsset;
            float bw = (s == "maryj02" ? 1.38f : 1.24f) * scaleJitter;
            return new(bushAsset, bw, 0.94f * scaleJitter, KlamathCanyonPropCategory.GreenShrub, "Wild Plant", yaw, SinkY: 0.02f, PreserveNativeScale: false);
        }

        // --- 6. Dry Desert Scrub Bushes (bush3 x30) & Dead Scrub Mound (weed07 x10) & Petrified Wood (weed09 x1) ---
        if (s == "bush3")
        {
            string dryAsset = (h & 1u) == 0u ? ArroyoOverhaulDir + "ArroyoCreosoteSm.glb" : ArroyoOverhaulDir + "ArroyoSagebrush.glb";
            return new(dryAsset, 0.92f * scaleJitter, 0.66f * scaleJitter, KlamathCanyonPropCategory.DryBush, "Bush", yaw, SinkY: 0.04f, PreserveNativeScale: false);
        }
        if (s == "weed07")
            return new(DryScrubMoundAsset, 1.08f * scaleJitter, 0.34f * scaleJitter, KlamathCanyonPropCategory.Clutter, "Dead Scrub", yaw, SinkY: 0.03f, PreserveNativeScale: false);
        if (s == "weed09")
            return new(PetrifiedWoodAsset, 1.25f, 0.28f, KlamathCanyonPropCategory.Clutter, "Petrified Wood", YawRadians: 0.42f, SinkY: 0.03f, PreserveNativeScale: false);

        // --- 7. Sick Wild Mutated Cornstalk (CORN6 x4) ---
        if (s.StartsWith("corn", StringComparison.Ordinal))
            return new(ArroyoOverhaulDir + "ArroyoMaizeWithered.glb", 0.88f * scaleJitter, 1.65f * scaleJitter, KlamathCanyonPropCategory.Crop, "Mutated Cornstalk", yaw, SinkY: 0.04f, PreserveNativeScale: false);

        // --- 8. Tall Golden Dry Canyon Bunchgrass (weed01 x377, weed02 x34, weed04 x27, weed03 x11, weed24/25/26 x4) ---
        if (s == "weed01")
            return new("", 0.72f * scaleJitter, 0.88f, KlamathCanyonPropCategory.GoldenGrass, "Dry Canyon Grass", yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 1, GrassSpread: 0.0f);
        if (s == "weed02")
            return new("", 0.82f * scaleJitter, 0.96f, KlamathCanyonPropCategory.GoldenGrass, "Dry Grass Patch", yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 3, GrassSpread: 0.44f);
        if (s == "weed03")
            return new("", 0.88f * scaleJitter, 1.04f, KlamathCanyonPropCategory.GoldenGrass, "Tall Dry Grass", yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 2, GrassSpread: 0.26f);
        if (s == "weed04")
            return new("", 0.78f * scaleJitter, 0.94f, KlamathCanyonPropCategory.GoldenGrass, "Dry Grass Clump", yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 2, GrassSpread: 0.30f);
        if (s is "weed24" or "weed25" or "weed26")
            return new("", 0.62f * scaleJitter, 0.82f, KlamathCanyonPropCategory.GoldenGrass, "Desert Weed", yaw, SinkY: 0.02f, UseGoldenGrass: true, GrassTuftCount: 1, GrassSpread: 0.0f);

        return null;
    }
}
