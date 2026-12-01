using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Geometry;

/// <summary>Architectural wall material/kit family in Klamath Downtown (Map 9).</summary>
public enum KlamathWallStyle : byte
{
    Ignore = 0,
    DarkArtDeco = 1,       // nec001..044, cath20/24/25: dark charcoal Art-Deco exterior
    DarkWindow = 2,        // nec028/125/126/144..151: narrow vertical barred window
    InteriorPlaster = 3,   // nec071..124 (non-lintel): dirty dark grey plaster interior divider
    DarkRuin = 4,          // nec129..140: crumbled Art-Deco ruined walls w/ exposed rebar
    RedBrick = 5,          // nec050..068, 155, 156, 160..163: Buckner House red brick
    ShackCorrugated = 6,   // jas*, jbs*, jcs*, jcd*, jaw*, jcw*, corn000/001: rusted corrugated tin
    ShackMetal = 7,        // jds*, jdd*, cni*, cnx* (except cnx1002), gizw*: riveted sheet metal (Vic's Shack)
    Cinderblock = 8,       // reserved for concrete block wall segments
    CinderColumn = 9,      // cnx1002: stacked concrete cinderblock corner (Dunton's Brahmin shed)
    DarkCorner = 10,       // necrn*, nec001/002/012/040/043/044: Art-Deco corner pilaster
    CorralFence = 11,      // fen*: rustic wooden Brahmin corral fence
    ChainlinkFence = 12,   // fence00..23: tall industrial chain-link security fence w/ barbed wire (Mall)
    WarehouseMetal = 13    // ware001..020: dark rust-red vertical ribbed corrugated industrial warehouse wall (Mall)
}

public enum KlamathOpeningKind : byte
{
    Door = 0,
    Window = 1,
    ShackWindow = 2,
    ArtDecoDoor = 3,
    VicBulkheadDoor = 4,
    VicShutterHatch = 5,
    InteriorWallHole = 6,
    WarehouseWindow = 7,
    WarehouseGarageDoor = 8
}

public enum KlamathCornerKind : byte
{
    Plain = 0,
    Boss = 1,          // nec040/043/044: Circular oxidized-bronze turbine boss + wing ears + bullet domes
    Fins = 2,          // necrn05..08/19: 3 deep sunken fluted bronze chambers + 4 streamline stone hoods
    BrassSlot = 3,     // necrn17..20: Fluted spine + 4 deep sunken stacked warm-brass coffers on both faces
    StoneBeetle = 4,   // nec001/002: Dunton's Shop cylindrical basalt column w/ scarab medallion
    StackedQuoin = 5,  // nec012/020/cnx1002: Alternating rounded dark stone quoin blocks w/ iron hoops
    BrickQuoin = 6,    // nec050/067/068: Buckner House terracotta brick quoins over dark stone dado
    ShackBolted = 7,   // corn000/001, cni*, cnx2000: Corrugated tin corner w/ 2 heavy 4-bolt iron straps
    RingCage = 8,      // necrn13..16: 5 circular rusted-bronze collar discs clamping 7 vertical cage bars
    AtlasGlobe = 9,    // necrn01..04: Stylized Art-Deco Atlas figure supporting weathered bronze globe
    TubeReactor = 10   // necrn09..12: Industrial reactor tube w/ stone clamp collars, copper rods & vent
}

/// <summary>A cleanly carved opening (doorway, narrow FO2 urban window, or compact shack window/hatch) along a wall run.</summary>
public sealed record KlamathWallOpening(
    KlamathOpeningKind Kind,
    double CenterAlong,
    double Width,
    double BottomY,
    double TopY);

/// <summary>
/// One continuous straight dual-sided architectural wall line along world X or Z.
/// NegFace faces -Z (for Axis.X) or -X (for Axis.Z); PosFace faces +Z (for Axis.X) or +X (for Axis.Z).
/// </summary>
public sealed record KlamathWallRun(
    WallAxis Axis,
    double Perp,
    double From,
    double To,
    KlamathWallStyle NegFaceStyle,
    KlamathWallStyle PosFaceStyle,
    double Height,
    double Thickness,
    bool IsInteriorDivider,
    KlamathWallOpening[] Openings,
    string[] SourceKeys,
    bool NegIsInside = false,
    bool PosIsInside = false)
{
    public double Length => To - From;
    public GroundPoint PointAt(double along) => Axis == WallAxis.X ? new GroundPoint(along, Perp) : new GroundPoint(Perp, along);
}

/// <summary>
/// Procedural crumbled Dark Art-Deco masonry ruin segment (<c>nec129..140</c>) welded seamlessly onto adjacent
/// intact urban walls with jagged stepped concrete edges, dark rubble debris, and exposed rusty rebar.
/// </summary>
public sealed record KlamathRuinRun(
    WallAxis Axis,
    double Perp,
    double From,
    double To,
    double Height,
    double Thickness,
    bool ConnectsAtFrom,
    bool ConnectsAtTo,
    int VariantSeed,
    string[] SourceKeys);

/// <summary>Explicit watertight corner / T-junction / cross pilaster closing the intersection of wall runs.</summary>
public sealed record KlamathCornerJoint(
    GroundPoint Center,
    KlamathWallStyle Style,
    double Size,
    double Height,
    bool IsExteriorArtDecoCorner,
    bool IsShackCorner = false,
    KlamathCornerKind Kind = KlamathCornerKind.Plain,
    float YawRadians = 0f);

/// <summary>Standalone fence rail/post or concrete cinderblock column rendered via GLB.</summary>
public enum KlamathWallPieceKind : byte
{
    Ruin = 0,
    FenceRail = 1,
    FencePost = 2,
    CinderColumn = 3,
    ChainlinkPanel = 4,
    ChainlinkDamaged = 5,
    ChainlinkPost = 6
}

public sealed record KlamathWallPiece(
    KlamathWallStyle Style,
    KlamathWallPieceKind Kind,
    WallAxis Axis,
    GroundPoint Center,
    double Length,
    double Height,
    double Thickness,
    int VariantSeed,
    string[] SourceKeys);

/// <summary>Snapped 3D door leaf alignment derived from its parent wall run and Fallout 2 art.</summary>
public sealed record KlamathDoorPlacement(
    string SourceKey,
    int Tile,
    WallAxis Axis,
    GroundPoint Center,
    double Width,
    double Height,
    string ArtName,
    bool IsFenceGate);

/// <summary>Data-driven interior post-war decay module derived from Fallout 2 <c>nec071..089</c> &amp; <c>nec115..124</c> walls.</summary>
public enum KlamathInteriorDecayKind : byte
{
    WoodLathSpall = 0,  // nec071..089: Crumbled dark plaster exposing 3D vertical wooden lath slats & hollow cavity
    WoodLathHeavy = 1,  // nec074..077: Full-height torn plaster bay exposing structural timber studs & broken lath (Blades NE!)
    BrickSpall = 2,     // nec115..124 & RedBrick interiors: Broken dark plaster exposing recessed masonry brick courses
    CeilingSoot = 3,    // Leaky-roof black soot & water-seepage curtains hanging from ceiling line (z = 0.98..2.24m)
    BaseRot = 4         // Rising damp, baseboard plaster rot, cracks & 3D fallen floor rubble crumbs (z = 0.18..1.26m)
}

public sealed record KlamathInteriorDecayPlacement(
    KlamathInteriorDecayKind Kind,
    WallAxis Axis,
    GroundPoint WallFacePos,
    float YawRadians,
    int VariantSeed);

/// <summary>Localized 2K Fallout 4 exterior facade wear or heavy nuclear breach module placed cleanly inside Art-Deco coffer panels &amp; brick bays.</summary>
public sealed record KlamathExteriorWearPlacement(
    WallAxis Axis,
    GroundPoint WallFacePos,
    float YawRadians,
    int VariantSeed,
    bool HeavyDamage = false);

public sealed record KlamathWallPlan(
    KlamathWallRun[] Runs,
    KlamathCornerJoint[] Corners,
    KlamathRuinRun[] Ruins,
    KlamathWallPiece[] Pieces,
    KlamathDoorPlacement[] Doors,
    HashSet<string> CoveredWallKeys,
    KlamathInteriorDecayPlacement[]? InteriorDecays = null,
    KlamathExteriorWearPlacement[]? ExteriorWears = null);

/// <summary>
/// Pure .NET continuous architectural wall, corner, crumbled-ruin, narrow-window, shack-window, doorway,
/// and corral-fence planner for Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9).
/// </summary>
public static class KlamathWallBuilder
{
    public const double ExteriorWallHeight = 2.60;
    public const double InteriorWallHeight = 2.60;
    public const double ShackWallHeight = 2.42;
    public const double RuinWallHeight = 2.52;
    public const double FenceHeight = 1.15;
    public const double UrbanWallThickness = 0.34;
    public const double InteriorWallThickness = 0.34;
    public const double ShackWallThickness = 0.055;

    public const double DoorOpeningWidth = 1.24;
    public const double DoorOpeningHeight = 2.18;
    public const double NarrowWindowWidth = 0.56;
    public const double NarrowWindowBottomY = 0.56;
    public const double NarrowWindowTopY = 2.34;
    public const double ShackWindowWidth = 1.04;
    public const double ShackWindowBottomY = 1.22;
    public const double ShackWindowTopY = 2.04;

    public const double ChainPerpTolerance = 0.38;
    public const double ChainGapTolerance = 0.96;
    public const double MaxSegmentHexOffset = 2.15;

    private static readonly HashSet<int> RuinNecNumbers = new()
    {
        129, 130, 131, 132, 137, 138, 139, 140
    };

    private static readonly HashSet<int> RuinAxisXNecNumbers = new()
    {
        129, 130, 137, 138
    };

    private static readonly HashSet<int> LintelNecNumbers = new()
    {
        70, 88, 90, 91, 107, 108, 168, 169, 170, 171
    };

    public static KlamathCornerKind ClassifyCornerKind(string artName)
    {
        string s = StripFrm(artName);
        if (s is "nec040" or "nec043" or "nec044") return KlamathCornerKind.Boss;
        if (s is "necrn05" or "necrn06" or "necrn07" or "necrn08") return KlamathCornerKind.Fins;
        if (s is "necrn17" or "necrn18" or "necrn19" or "necrn20") return KlamathCornerKind.BrassSlot;
        if (s is "necrn13" or "necrn14" or "necrn15" or "necrn16") return KlamathCornerKind.RingCage;
        if (s is "necrn01" or "necrn02" or "necrn03" or "necrn04") return KlamathCornerKind.AtlasGlobe;
        if (s is "necrn09" or "necrn10" or "necrn11" or "necrn12") return KlamathCornerKind.TubeReactor;
        if (s is "nec001" or "nec002") return KlamathCornerKind.StoneBeetle;
        if (s is "nec012" or "nec020" or "cnx1002") return KlamathCornerKind.StackedQuoin;
        return KlamathCornerKind.Boss;
    }

    // Exterior camera-facing windows (DarkArtDeco / RedBrick facade facing camera: +Z on X, -X on Z).
    private static readonly HashSet<int> ExteriorWindowNecNumbers = new()
    {
        28, 144, 145, 146, 147, 162, 163
    };

    // Interior camera-facing windows (cracked plaster back walls facing camera: +Z on X, -X on Z).
    // Still carved as narrow windows, but NEVER treated as exterior facade art so unroofed ruins never flip!
    private static readonly HashSet<int> InteriorWindowNecNumbers = new()
    {
        125, 126, 148, 149, 150, 151
    };

    private static readonly HashSet<int> CornerNecNumbers = new()
    {
        1, 2, 12, 40, 43, 44
    };

    /// <summary>
    /// True for overhead doorway lintel sprites whose pixels hover high above the floor.
    /// Excluded from <see cref="WallFootprint"/> so they never project 2-4m off-building;
    /// used instead as doorway bridge anchors between adjacent wall runs.
    /// </summary>
    public static bool IsOverheadLintelArt(string artName)
    {
        if (string.IsNullOrWhiteSpace(artName)) return false;
        string s = StripFrm(artName);
        // Note: jdd1004.frm is a full-height solid corrugated wall jamb (29x118, used North of wdoor5 in kladwtwn/klamall/klatrap),
        // NOT an overhead doorway lintel; only jdd1003 and jdd1005 are overhead doorway lintels.
        if (s is "dorfrm1" or "dorfrm2" or "inside1" or "inside2" or "inside3"
            or "ware016" or "ware018" or "ware020"
            or "jcd1000" or "jcd1002" or "jdd1003" or "jdd1005"
            or "jad1000" or "jad1001" or "gizw003")
            return true;
        if (s.StartsWith("nec", StringComparison.Ordinal) && !s.StartsWith("necrn", StringComparison.Ordinal))
            return LintelNecNumbers.Contains(ParseLeadingDigits(s.AsSpan(3)));
        return false;
    }

    /// <summary>
    /// True ONLY for half-jamb doorway arch sprites that stand on one jamb while curving overhead.
    /// Only these pass <c>baseBand = 14</c> to <see cref="WallFootprint"/>; normal walls MUST use
    /// <c>baseBand = 0</c> so Axis-Z walls (SlopeZ = 0.75, 36px vertical span) are never chopped!
    /// </summary>
    public static bool IsDoorJambArchArt(string artName)
    {
        if (string.IsNullOrWhiteSpace(artName)) return false;
        string s = StripFrm(artName);
        return s is "nec072" or "nec073" or "nec087" or "nec160" or "nec161"
            or "jdd1002" or "jcd1001" or "jcd1003";
    }

    public static KlamathWallStyle ClassifyWallArt(string artName)
    {
        if (string.IsNullOrWhiteSpace(artName)) return KlamathWallStyle.Ignore;
        string s = StripFrm(artName);
        if (s == "block" || s.StartsWith("block", StringComparison.Ordinal)) return KlamathWallStyle.Ignore;
        if (IsOverheadLintelArt(s)) return KlamathWallStyle.Ignore;
        // CRITICAL: check "fence*" (tall industrial chain-link security fence in Mall) BEFORE "fen*" (wooden Brahmin corral in Downtown)!
        if (s.StartsWith("fence", StringComparison.Ordinal)) return KlamathWallStyle.ChainlinkFence;
        if (s.StartsWith("fen", StringComparison.Ordinal)) return KlamathWallStyle.CorralFence;
        if (s.StartsWith("ware", StringComparison.Ordinal)) return KlamathWallStyle.WarehouseMetal;
        if (s.StartsWith("inside", StringComparison.Ordinal)) return KlamathWallStyle.InteriorPlaster;
        if (s.StartsWith("necrn", StringComparison.Ordinal)) return KlamathWallStyle.DarkCorner;
        // ONLY cnx1002 is the stacked concrete cinderblock corner (Dunton's Brahmin shed).
        // corn000 & corn001 are corrugated tin shack corners (Vic's Shack & Outhouses)!
        if (s == "cnx1002") return KlamathWallStyle.CinderColumn;
        if (s.StartsWith("corn", StringComparison.Ordinal)) return KlamathWallStyle.ShackCorrugated;
        // gizw000 is a curved vent pipe decoration overlapping jds3001 at tile 17658 (NOT a wall or doorway!).
        if (s == "gizw000") return KlamathWallStyle.Ignore;
        // gizw001..005 are Vic's Shack riveted industrial metal wall plates.
        if (s.StartsWith("gizw", StringComparison.Ordinal)) return KlamathWallStyle.ShackMetal;
        if (s.StartsWith("cath", StringComparison.Ordinal)) return KlamathWallStyle.DarkArtDeco;

        if (s.StartsWith("jas", StringComparison.Ordinal) || s.StartsWith("jbs", StringComparison.Ordinal)
            || s.StartsWith("jcs", StringComparison.Ordinal) || s.StartsWith("jcd", StringComparison.Ordinal)
            || s.StartsWith("jaw", StringComparison.Ordinal) || s.StartsWith("jcw", StringComparison.Ordinal))
            return KlamathWallStyle.ShackCorrugated;

        if (s.StartsWith("jds", StringComparison.Ordinal) || s.StartsWith("cni", StringComparison.Ordinal)
            || s.StartsWith("cnx", StringComparison.Ordinal) || s.StartsWith("jdd", StringComparison.Ordinal))
            return KlamathWallStyle.ShackMetal;

        if (s.StartsWith("nec", StringComparison.Ordinal))
        {
            int num = ParseLeadingDigits(s.AsSpan(3));
            if (CornerNecNumbers.Contains(num)) return KlamathWallStyle.DarkCorner;
            if ((num >= 50 && num <= 68) || num is 155 or 156 or 160 or 161 or 162 or 163)
                return KlamathWallStyle.RedBrick;
            if (RuinNecNumbers.Contains(num))
                return KlamathWallStyle.DarkRuin;
            if (ExteriorWindowNecNumbers.Contains(num))
                return KlamathWallStyle.DarkWindow;
            if (InteriorWindowNecNumbers.Contains(num) || (num >= 71 && num <= 124))
                return KlamathWallStyle.InteriorPlaster;
            return KlamathWallStyle.DarkArtDeco;
        }
        return KlamathWallStyle.DarkArtDeco;
    }

    public static bool IsWindowArt(string artName)
    {
        if (string.IsNullOrWhiteSpace(artName)) return false;
        string s = StripFrm(artName);
        if (s.StartsWith("jcw", StringComparison.Ordinal) || s.StartsWith("jaw", StringComparison.Ordinal)) return true;
        if (s.StartsWith("nec", StringComparison.Ordinal) && !s.StartsWith("necrn", StringComparison.Ordinal))
        {
            int num = ParseLeadingDigits(s.AsSpan(3));
            return ExteriorWindowNecNumbers.Contains(num) || InteriorWindowNecNumbers.Contains(num);
        }
        return false;
    }

    public static bool IsShackWindowArt(string artName)
    {
        if (string.IsNullOrWhiteSpace(artName)) return false;
        string s = StripFrm(artName);
        return s.StartsWith("jcw", StringComparison.Ordinal) || s.StartsWith("jaw", StringComparison.Ordinal);
    }

    private static string StripFrm(string artName)
    {
        string s = artName.Trim().ToLowerInvariant();
        return s.EndsWith(".frm", StringComparison.Ordinal) ? s[..^4] : s;
    }

    private static int ParseLeadingDigits(ReadOnlySpan<char> span)
    {
        int val = 0;
        for (int i = 0; i < span.Length && char.IsDigit(span[i]); i++)
            val = val * 10 + (span[i] - '0');
        return val;
    }

    private static int StructuralDomain(KlamathWallStyle style) => style switch
    {
        KlamathWallStyle.WarehouseMetal => 5,
        KlamathWallStyle.ChainlinkFence => 4,
        KlamathWallStyle.CorralFence => 3,
        KlamathWallStyle.DarkRuin => 2,
        KlamathWallStyle.ShackCorrugated or KlamathWallStyle.ShackMetal or KlamathWallStyle.Cinderblock => 1,
        _ => 0
    };

    private sealed class Chain
    {
        public WallAxis Axis;
        public int Domain;
        public double PerpSum;
        public double Weight;
        public double From;
        public double To;
        public readonly List<string> Keys = new();
        public readonly List<(double Mid, KlamathWallStyle Style)> StyleSamples = new();
        public readonly List<(double Center, bool IsShackWin, bool IsVicShutter)> WindowCenters = new();
        public double Perp => Weight > 0 ? PerpSum / Weight : 0;

        public void Add(WallSegment seg, KlamathWallStyle style, bool isWin, bool isShackWin, bool isVicShutter, string key)
        {
            double len = Math.Max(0.25, seg.To - seg.From);
            double mid = (seg.From + seg.To) * 0.5;
            PerpSum += seg.Perp * len;
            Weight += len;
            From = Keys.Count == 0 ? seg.From : Math.Min(From, seg.From);
            To = Keys.Count == 0 ? seg.To : Math.Max(To, seg.To);
            Keys.Add(key);
            StyleSamples.Add((mid, style));
            if (isWin) WindowCenters.Add((mid, isShackWin, isVicShutter));
        }

        public void Absorb(Chain b)
        {
            PerpSum += b.PerpSum;
            Weight += b.Weight;
            From = Math.Min(From, b.From);
            To = Math.Max(To, b.To);
            Keys.AddRange(b.Keys);
            StyleSamples.AddRange(b.StyleSamples);
            WindowCenters.AddRange(b.WindowCenters);
        }
    }

    public static KlamathWallPlan Build(
        IReadOnlyList<PreviewObject> objects,
        Func<PreviewObject, string> wallArtName,
        Func<PreviewObject, string> doorArtName,
        Func<PreviewObject, WallSegment[]> footprintResolver,
        IReadOnlyList<KlamathRoofCluster>? roofClusters = null,
        GroundPoint origin = default)
    {
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var rawSegs = new List<(WallSegment Seg, KlamathWallStyle Style, bool IsWin, bool IsShackWin, bool IsVicShutter, string Key)>();
        var explicitCorners = new List<(GroundPoint Pos, KlamathCornerKind Kind, string Art, string Key)>();
        var fenceCorners = new List<GroundPoint>();
        var chainlinkCorners = new List<GroundPoint>();
        var chainlinkDamagedPts = new List<GroundPoint>();
        var warehouseCorners = new List<GroundPoint>();
        var warehouseWinAnchors = new List<(GroundPoint Pos, WallAxis Axis)>();
        var warehouseGarageAnchors = new List<(GroundPoint Pos, WallAxis Axis)>();
        var cinderColumns = new List<(GroundPoint Pos, string Key)>();
        var doorPositions = new List<GroundPoint>();
        var lintelPositions = new List<GroundPoint>();
        var artDecoDoorAnchors = new List<GroundPoint>();
        var vicBulkheadAnchors = new List<GroundPoint>();
        var interiorWallHoleAnchors = new List<GroundPoint>();
        var rawInteriorDecayAnchors = new List<(GroundPoint Pos, KlamathInteriorDecayKind Kind, int Num)>();
        var wallMountedAvoid = new List<(GroundPoint Pos, double ClearHalf)>();

        foreach (PreviewObject obj in objects)
        {
            if (obj.Hidden) continue;
            if (obj.Kind == PreviewKind.Door)
            {
                doorPositions.Add(obj.Position);
                continue;
            }
            if (obj.Kind == PreviewKind.Scenery)
            {
                string sArt = StripFrm(doorArtName(obj) ?? "");
                if (sArt is "bucksign" or "klasign1" or "klasign2" or "klasign3" or "vicsign" or "bladsign" or "sign04" or "sign08")
                    wallMountedAvoid.Add((obj.Position, 1.45));
                else if (sArt.StartsWith("girlp", StringComparison.Ordinal) || sArt is "ripsign2" or "wantsign" or "bath01" or "bath02")
                    wallMountedAvoid.Add((obj.Position, 0.85));
                else if (sArt is "wlamp3" or "wlamp7")
                    wallMountedAvoid.Add((obj.Position, 0.46));
                else if (sArt is "wareh01" or "wareh03")
                    warehouseWinAnchors.Add((obj.Position, WallAxis.Z));
                else if (sArt is "wareh02" or "wareh04")
                    warehouseWinAnchors.Add((obj.Position, WallAxis.X));
                else if (sArt is "wareh05" or "wareh06" or "wareh13")
                    warehouseGarageAnchors.Add((obj.Position, WallAxis.X));
                continue;
            }
            if (obj.Kind != PreviewKind.Wall) continue;
            string art = wallArtName(obj);
            if (string.IsNullOrWhiteSpace(art)) continue;
            string stripped = StripFrm(art);
            if (stripped == "block" || stripped.StartsWith("block", StringComparison.Ordinal))
            {
                covered.Add(obj.Source.Key);
                continue;
            }
            covered.Add(obj.Source.Key);

            if (stripped is "cath24" or "cath25" or "dorfrm1" or "dorfrm2")
                artDecoDoorAnchors.Add(obj.Position);
            if (stripped.StartsWith("gizw", StringComparison.Ordinal))
                vicBulkheadAnchors.Add(obj.Position);

            // Overhead lintels (and nec087 Z-jamb arches) are recorded as covered + doorway bridge anchors, NEVER spawning perpendicular stubs!
            if (IsOverheadLintelArt(stripped) || stripped == "nec087")
            {
                lintelPositions.Add(obj.Position);
                continue;
            }

            KlamathWallStyle style = ClassifyWallArt(stripped);
            if (style == KlamathWallStyle.Ignore) continue;

            // Note: nec074 is a solid grey plaster wall in Fallout 2 (NEVER an arbitrary square hole!).
            // Surface aging on nec071..124 is integrated directly into KlaWall_InteriorPlaster + vertical segmentation.

            if (style == KlamathWallStyle.CinderColumn)
            {
                cinderColumns.Add((obj.Position, obj.Source.Key));
                continue;
            }
            if (style == KlamathWallStyle.DarkCorner)
            {
                explicitCorners.Add((obj.Position, ClassifyCornerKind(stripped), stripped, obj.Source.Key));
                continue;
            }

            // Deterministic Industrial Chain-Link Security Fence (fence00..23 in klamall.map, verified 100% against GECKO!):
            // fence00/13/22 = L-corners; fence01..12 = Axis.X (07..10 damaged); fence14..21/23 = Axis.Z (20..21 damaged).
            if (style == KlamathWallStyle.ChainlinkFence)
            {
                int fNum = ParseLeadingDigits(stripped.AsSpan(5));
                if (fNum is 0 or 13 or 22)
                {
                    chainlinkCorners.Add(obj.Position);
                    continue;
                }
                if (fNum is 7 or 8 or 9 or 10 or 20 or 21)
                    chainlinkDamagedPts.Add(obj.Position);
                bool isZ = fNum >= 14;
                WallSegment clSeg = isZ
                    ? new WallSegment(WallAxis.Z, new GroundPoint(obj.Position.X, obj.Position.Z - 0.62), new GroundPoint(obj.Position.X, obj.Position.Z + 0.62))
                    : new WallSegment(WallAxis.X, new GroundPoint(obj.Position.X - 0.68, obj.Position.Z), new GroundPoint(obj.Position.X + 0.68, obj.Position.Z));
                rawSegs.Add((clSeg, style, false, false, false, obj.Source.Key));
                continue;
            }

            // Deterministic Industrial Warehouse Metal Walls (ware001..020 in klamall.map, verified 100% against GECKO!):
            // ware001..004 = warehouse corners; ware005..008/019 = Axis.Z; ware009..012/015/017 = Axis.X.
            if (style == KlamathWallStyle.WarehouseMetal)
            {
                int wNum = ParseLeadingDigits(stripped.AsSpan(4));
                if (wNum is 1 or 2 or 3 or 4)
                {
                    warehouseCorners.Add(obj.Position);
                    continue;
                }
                bool isZ = wNum is 5 or 6 or 7 or 8 or 19;
                WallSegment wSeg = isZ
                    ? new WallSegment(WallAxis.Z, new GroundPoint(obj.Position.X, obj.Position.Z - 0.68), new GroundPoint(obj.Position.X, obj.Position.Z + 0.68))
                    : new WallSegment(WallAxis.X, new GroundPoint(obj.Position.X - 0.72, obj.Position.Z), new GroundPoint(obj.Position.X + 0.72, obj.Position.Z));
                rawSegs.Add((wSeg, style, false, false, false, obj.Source.Key));
                continue;
            }

            // Deterministic Brahmin corral fence axes (Review 18!):
            // fen2*/fen5* = West/East straight runs (Axis.Z); fen3*/fen7*/fen9* = South/North straight runs (Axis.X);
            // fen1000/4000/6000/8000 = corner post anchors closing all 4 corners of BOTH North & South corrals!
            if (style == KlamathWallStyle.CorralFence)
            {
                if (stripped is "fen1000" or "fen4000" or "fen6000" or "fen8000")
                {
                    fenceCorners.Add(obj.Position);
                    continue;
                }
                bool isZ = stripped.StartsWith("fen2", StringComparison.Ordinal) || stripped.StartsWith("fen5", StringComparison.Ordinal);
                WallSegment fSeg = isZ
                    ? new WallSegment(WallAxis.Z, new GroundPoint(obj.Position.X, obj.Position.Z - 0.65), new GroundPoint(obj.Position.X, obj.Position.Z + 0.65))
                    : new WallSegment(WallAxis.X, new GroundPoint(obj.Position.X - 0.95, obj.Position.Z), new GroundPoint(obj.Position.X + 0.95, obj.Position.Z));
                rawSegs.Add((fSeg, style, false, false, false, obj.Source.Key));
                continue;
            }

            WallSegment[] segs = footprintResolver(obj);
            if (segs.Length == 0)
            {
                segs = new[] { new WallSegment(WallAxis.X, new GroundPoint(obj.Position.X - 0.55, obj.Position.Z), new GroundPoint(obj.Position.X + 0.55, obj.Position.Z)) };
            }

            // Enforce strict single-axis alignment AND true single-hex footprint on crumbled DarkRuin FRMs (nec129..140)
            // so wide jagged rubble pixels NEVER spawn fake sideways walls OR bridge/fuse across an open walkable breach (e.g. Blades hex 20931)!
            if (style == KlamathWallStyle.DarkRuin && stripped.StartsWith("nec", StringComparison.Ordinal))
            {
                int rnum = ParseLeadingDigits(stripped.AsSpan(3));
                WallAxis reqAxis = RuinAxisXNecNumbers.Contains(rnum) ? WallAxis.X : WallAxis.Z;
                var matching = segs.Where(s => s.Axis == reqAxis).ToArray();
                double perpPos = reqAxis == WallAxis.X ? obj.Position.Z : obj.Position.X;
                if (matching.Length > 0)
                {
                    WallSegment bestSeg = matching.OrderByDescending(s => s.To - s.From).First();
                    if (Math.Abs(bestSeg.Perp - perpPos) <= 0.55)
                        perpPos = bestSeg.Perp;
                }
                double alongCenter = reqAxis == WallAxis.X ? obj.Position.X : obj.Position.Z;
                const double ruinHalfHex = 0.48;
                segs = new[]
                {
                    reqAxis == WallAxis.X
                        ? new WallSegment(WallAxis.X, new GroundPoint(alongCenter - ruinHalfHex, perpPos), new GroundPoint(alongCenter + ruinHalfHex, perpPos))
                        : new WallSegment(WallAxis.Z, new GroundPoint(perpPos, alongCenter - ruinHalfHex), new GroundPoint(perpPos, alongCenter + ruinHalfHex))
                };
            }
            else if (stripped == "nec124")
            {
                // nec124.frm is a 4-way interior plaster cross (+): guarantee both Axis-X & Axis-Z arms extend across the intersection
                // (WallFootprint only captures the visible south-facing Z arm [-61.10..-60.29], missing the north arm back to hex 15716!)
                WallSegment[] xSegs = segs.Where(s => s.Axis == WallAxis.X && s.To - s.From >= 0.40).OrderByDescending(s => s.To - s.From).ToArray();
                WallSegment[] zSegs = segs.Where(s => s.Axis == WallAxis.Z && s.To - s.From >= 0.40).OrderByDescending(s => s.To - s.From).ToArray();
                double xPerp = xSegs.Length > 0 ? xSegs[0].Perp : obj.Position.Z;
                double zPerp = zSegs.Length > 0 ? zSegs[0].Perp : obj.Position.X;
                double xFrom = xSegs.Length > 0 ? Math.Min(xSegs[0].From, zPerp - 0.85) : zPerp - 0.85;
                double xTo = xSegs.Length > 0 ? Math.Max(xSegs[0].To, zPerp + 0.85) : zPerp + 0.85;
                double zFrom = zSegs.Length > 0 ? Math.Min(zSegs[0].From, xPerp - 1.25) : xPerp - 1.25;
                double zTo = zSegs.Length > 0 ? Math.Max(zSegs[0].To, xPerp + 0.98) : xPerp + 0.98;
                segs = new[]
                {
                    new WallSegment(WallAxis.X, new GroundPoint(xFrom, xPerp), new GroundPoint(xTo, xPerp)),
                    new WallSegment(WallAxis.Z, new GroundPoint(zPerp, zFrom), new GroundPoint(zPerp, zTo))
                };
            }
            else if (segs.Length > 1 && !stripped.StartsWith("cni", StringComparison.Ordinal) && !stripped.StartsWith("corn", StringComparison.Ordinal)
                     && stripped is not ("nec117" or "nec121" or "nec124" or "nec020" or "cath20"))
            {
                // Straight wall sprites (e.g. jcw1003 shutter, jds2001, jcs2000, cnx1000/1004) must NEVER emit secondary perpendicular stub walls!
                segs = new[] { segs.OrderByDescending(s => s.To - s.From).First() };
            }

            bool isWin = IsWindowArt(stripped);
            bool isShackWin = IsShackWindowArt(stripped);
            bool isVicShutter = stripped.StartsWith("jcw", StringComparison.Ordinal);
            foreach (WallSegment s in segs)
            {
                if (s.To - s.From < 0.18) continue;
                GroundPoint mid = new((s.A.X + s.B.X) * 0.5, (s.A.Z + s.B.Z) * 0.5);
                double dx = mid.X - obj.Position.X, dz = mid.Z - obj.Position.Z;
                if (Math.Sqrt(dx * dx + dz * dz) > MaxSegmentHexOffset) continue;
                rawSegs.Add((s, style, isWin, isShackWin, isVicShutter, obj.Source.Key));
            }
        }

        var doorOrLintelBridges = new List<GroundPoint>(doorPositions.Count + lintelPositions.Count);
        doorOrLintelBridges.AddRange(doorPositions);
        doorOrLintelBridges.AddRange(lintelPositions);

        // 1. Chain collinear wall segments per (Axis, StructuralDomain)
        var chains = new List<Chain>();
        foreach (var group in rawSegs.GroupBy(r => (r.Seg.Axis, Domain: StructuralDomain(r.Style))))
        {
            double perpTol = group.Key.Domain == 3 ? 0.68 : (group.Key.Domain is 4 or 5 ? 0.62 : (group.Key.Domain == 1 ? 0.52 : ChainPerpTolerance));
            // Keep DarkRuin gapTol tight (0.55m) so two separate ruin end-caps across an open breach (e.g. nec138 & nec137 around hex 20931) NEVER fuse!
            // Chain-link security fences (Domain 4) keep gapTol tight (1.05m) so open road entrances stay 100% passable!
            // Corral fences (Domain 3) bridge odd/even hex stagger (0.50m) and gate.frm openings (~1.75m) cleanly!
            double gapTol = group.Key.Domain == 3 ? 2.15
                : group.Key.Domain == 4 ? 1.05
                : group.Key.Domain == 5 ? 1.35
                : group.Key.Domain == 2 ? 0.55
                : group.Key.Domain == 1 ? 1.18
                : ChainGapTolerance;
            var ordered = group.OrderBy(r => r.Seg.Perp).ThenBy(r => r.Seg.From).ToList();
            var groupChains = new List<Chain>();
            foreach (var item in ordered)
            {
                Chain? best = null;
                double bestDist = double.MaxValue;
                foreach (Chain ch in groupChains)
                {
                    double dp = Math.Abs(ch.Perp - item.Seg.Perp);
                    if (dp > perpTol) continue;
                    double gap = item.Seg.From > ch.To ? item.Seg.From - ch.To
                        : ch.From > item.Seg.To ? ch.From - item.Seg.To : 0.0;
                    if (gap <= gapTol && dp < bestDist)
                    {
                        bestDist = dp;
                        best = ch;
                    }
                }
                if (best == null)
                {
                    best = new Chain { Axis = group.Key.Axis, Domain = group.Key.Domain };
                    groupChains.Add(best);
                }
                best.Add(item.Seg, item.Style, item.IsWin, item.IsShackWin, item.IsVicShutter, item.Key);
            }

            bool merged;
            do
            {
                merged = false;
                for (int i = 0; i < groupChains.Count && !merged; i++)
                {
                    for (int j = i + 1; j < groupChains.Count && !merged; j++)
                    {
                        Chain a = groupChains[i], b = groupChains[j];
                        if (Math.Abs(a.Perp - b.Perp) > perpTol) continue;
                        double gap = a.From > b.To ? a.From - b.To : b.From > a.To ? b.From - a.To : 0.0;
                        if (gap > gapTol) continue;
                        a.Absorb(b);
                        groupChains.RemoveAt(j);
                        merged = true;
                    }
                }
            } while (merged);
            chains.AddRange(groupChains);
        }

        // 1.5. Bridge collinear building chains separated by a Door or skipped overhead Lintel (<= 4.15m doorway gap
        // covering 3-hex Axis-Z doorways like nec107 + DOOR + nec108 in Buckner House & Bathhouse!).
        bool bridged;
        do
        {
            bridged = false;
            for (int i = 0; i < chains.Count && !bridged; i++)
            {
                Chain a = chains[i];
                if (a.Domain is not (0 or 1 or 5)) continue;
                for (int j = i + 1; j < chains.Count && !bridged; j++)
                {
                    Chain b = chains[j];
                    if (b.Axis != a.Axis || b.Domain != a.Domain) continue;
                    if (Math.Abs(a.Perp - b.Perp) > 0.52) continue;
                    double gapStart, gapEnd;
                    if (a.To < b.From) { gapStart = a.To; gapEnd = b.From; }
                    else if (b.To < a.From) { gapStart = b.To; gapEnd = a.From; }
                    else continue;
                    if (gapEnd - gapStart > (a.Domain == 5 ? 5.20 : 4.15)) continue;

                    double midPerp = 0.5 * (a.Perp + b.Perp);
                    bool hasBridge = false;
                    foreach (GroundPoint bp in doorOrLintelBridges)
                    {
                        double bAlong = a.Axis == WallAxis.X ? bp.X : bp.Z;
                        double bPerp = a.Axis == WallAxis.X ? bp.Z : bp.X;
                        if (Math.Abs(bPerp - midPerp) <= 1.35 && bAlong >= gapStart - 1.15 && bAlong <= gapEnd + 1.15)
                        {
                            hasBridge = true;
                            break;
                        }
                    }
                    if (!hasBridge) continue;

                    a.Absorb(b);
                    chains.RemoveAt(j);
                    bridged = true;
                }
            }
        } while (bridged);

        // 1.6. Bridge doorless overhead lintel spans (e.g., Bathhouse storage/annex room nec107+nec108 at X=-0.97, Z in [-43.24..-39.23])
        // directly into perpendicular T-walls when the other side of the doorway terminates on a perpendicular run!
        foreach (Chain ch in chains)
        {
            if (ch.Domain != 0) continue;
            foreach (Chain tWall in chains)
            {
                if (tWall.Domain != 0 || tWall.Axis == ch.Axis) continue;
                if (ch.Perp < tWall.From - 0.55 || ch.Perp > tWall.To + 0.55) continue;
                double target = tWall.Perp;

                if (target > ch.To + 1.85 && target - ch.To <= 4.35 && !HasPerpCrossingIn(ch, ch.To + 0.25, target - 0.25, chains))
                {
                    bool hasLintelSpan = lintelPositions.Any(lp =>
                    {
                        double lpPerp = ch.Axis == WallAxis.X ? lp.Z : lp.X;
                        double lpAlong = ch.Axis == WallAxis.X ? lp.X : lp.Z;
                        return Math.Abs(lpPerp - ch.Perp) <= 0.65 && lpAlong >= ch.To - 0.95 && lpAlong <= target - 0.25;
                    });
                    if (hasLintelSpan)
                    {
                        double prevTo = ch.To;
                        ch.To = target;
                        ch.StyleSamples.Add((0.5 * (prevTo + target), KlamathWallStyle.InteriorPlaster));
                        ch.StyleSamples.Add((target - 0.40, KlamathWallStyle.InteriorPlaster));
                    }
                }
                else if (target < ch.From - 1.85 && ch.From - target <= 4.35 && !HasPerpCrossingIn(ch, target + 0.25, ch.From - 0.25, chains))
                {
                    bool hasLintelSpan = lintelPositions.Any(lp =>
                    {
                        double lpPerp = ch.Axis == WallAxis.X ? lp.Z : lp.X;
                        double lpAlong = ch.Axis == WallAxis.X ? lp.X : lp.Z;
                        return Math.Abs(lpPerp - ch.Perp) <= 0.65 && lpAlong <= ch.From + 0.95 && lpAlong >= target + 0.25;
                    });
                    if (hasLintelSpan)
                    {
                        double prevFrom = ch.From;
                        ch.From = target;
                        ch.StyleSamples.Add((0.5 * (target + prevFrom), KlamathWallStyle.InteriorPlaster));
                        ch.StyleSamples.Add((target + 0.40, KlamathWallStyle.InteriorPlaster));
                    }
                }
            }
        }

        // 1.65. Bridge doorless overhead lintel spans (e.g., Klamath Mall hex 22532 nec168 + 22932 nec169 at 22732)
        // when one side of the doorway is an intact Domain 0 urban wall and the opposite side is a collinear Domain 2 DarkRuin!
        // Never bridge across another collinear DarkRuin or match lintels outside the open gap (keeps Mall breach hex 22132 100% open & walkable!).
        static bool HasCollinearRuinIn(Chain ch, double a0, double a1, List<Chain> allChains) =>
            allChains.Any(o => o.Domain == 2 && o.Axis == ch.Axis && Math.Abs(o.Perp - ch.Perp) <= 0.68
                && o.To > a0 && o.From < a1);

        foreach (Chain ch in chains)
        {
            if (ch.Domain != 0) continue;
            KlamathWallStyle domStyle = DominantStyle(ch.StyleSamples.Select(s => s.Style).ToList(), KlamathWallStyle.DarkArtDeco);
            foreach (Chain ruinCh in chains)
            {
                if (ruinCh.Domain != 2 || ruinCh.Axis != ch.Axis) continue;
                if (Math.Abs(ruinCh.Perp - ch.Perp) > 0.68) continue;

                if (ch.From > ruinCh.To + 0.65 && ch.From - ruinCh.To <= 4.35
                    && !HasPerpCrossingIn(ch, ruinCh.To + 0.25, ch.From - 0.25, chains)
                    && !HasCollinearRuinIn(ch, ruinCh.To + 0.15, ch.From - 0.15, chains))
                {
                    bool hasLintelSpan = lintelPositions.Any(lp =>
                    {
                        double lpPerp = ch.Axis == WallAxis.X ? lp.Z : lp.X;
                        double lpAlong = ch.Axis == WallAxis.X ? lp.X : lp.Z;
                        return Math.Abs(lpPerp - ch.Perp) <= 0.85 && lpAlong >= ruinCh.To + 0.15 && lpAlong <= ch.From - 0.15;
                    });
                    if (hasLintelSpan)
                    {
                        double prevFrom = ch.From;
                        ch.From = ruinCh.To + 0.04;
                        ch.StyleSamples.Add((0.5 * (ch.From + prevFrom), domStyle));
                        ch.StyleSamples.Add((ch.From + 0.35, domStyle));
                    }
                }
                else if (ruinCh.From > ch.To + 0.65 && ruinCh.From - ch.To <= 4.35
                    && !HasPerpCrossingIn(ch, ch.To + 0.25, ruinCh.From - 0.25, chains)
                    && !HasCollinearRuinIn(ch, ch.To + 0.15, ruinCh.From - 0.15, chains))
                {
                    bool hasLintelSpan = lintelPositions.Any(lp =>
                    {
                        double lpPerp = ch.Axis == WallAxis.X ? lp.Z : lp.X;
                        double lpAlong = ch.Axis == WallAxis.X ? lp.X : lp.Z;
                        return Math.Abs(lpPerp - ch.Perp) <= 0.85 && lpAlong >= ch.To + 0.15 && lpAlong <= ruinCh.From - 0.15;
                    });
                    if (hasLintelSpan)
                    {
                        double prevTo = ch.To;
                        ch.To = ruinCh.From - 0.04;
                        ch.StyleSamples.Add((0.5 * (prevTo + ch.To), domStyle));
                        ch.StyleSamples.Add((ch.To - 0.35, domStyle));
                    }
                }
            }
        }

        // 2. Match every Door to its parent chain BEFORE snapping/trimming
        var doorPlacements = new List<KlamathDoorPlacement>();
        var doorsByChain = new Dictionary<Chain, List<KlamathDoorPlacement>>();

        foreach (PreviewObject obj in objects)
        {
            if (obj.Hidden || obj.Kind != PreviewKind.Door) continue;
            string dArt = doorArtName(obj);
            bool isGate = dArt.StartsWith("gate", StringComparison.OrdinalIgnoreCase);

            WallSegment[] dSegs = footprintResolver(obj);
            WallAxis? spriteAxis = dSegs.Length > 0 ? dSegs[0].Axis : GuessDoorAxisFromArt(dArt);

            Chain? matchedChain = null;
            double bestScore = double.MaxValue;
            foreach (Chain ch in chains)
            {
                if (isGate != (ch.Domain == 3)) continue;
                if (ch.Domain is 2 or 4) continue;
                double along = ch.Axis == WallAxis.X ? obj.Position.X : obj.Position.Z;
                double perp = ch.Axis == WallAxis.X ? obj.Position.Z : obj.Position.X;
                double dp = Math.Abs(perp - ch.Perp);
                if (dp > 1.35) continue;
                double da = along < ch.From ? ch.From - along : along > ch.To ? along - ch.To : 0.0;
                if (da > (isGate ? 2.45 : 1.45)) continue;
                double axisPenalty = (spriteAxis.HasValue && spriteAxis.Value != ch.Axis) ? 0.85 : 0.0;
                double score = dp + da * 0.85 + axisPenalty;
                if (score < bestScore) { bestScore = score; matchedChain = ch; }
            }

            WallAxis axis = matchedChain?.Axis ?? spriteAxis ?? WallAxis.X;
            GroundPoint center;
            if (matchedChain != null)
            {
                double along = axis == WallAxis.X ? obj.Position.X : obj.Position.Z;
                matchedChain.From = Math.Min(matchedChain.From, along - DoorOpeningWidth * 0.55);
                matchedChain.To = Math.Max(matchedChain.To, along + DoorOpeningWidth * 0.55);
                center = axis == WallAxis.X ? new GroundPoint(along, matchedChain.Perp) : new GroundPoint(matchedChain.Perp, along);
            }
            else
            {
                center = obj.Position;
            }

            var placement = new KlamathDoorPlacement(
                obj.Source.Key,
                obj.Source.Header.Tile,
                axis,
                center,
                isGate ? 1.40 : 1.18,
                isGate ? FenceHeight : DoorOpeningHeight - 0.03,
                dArt,
                isGate);
            doorPlacements.Add(placement);

            if (matchedChain != null)
            {
                if (!doorsByChain.TryGetValue(matchedChain, out var list))
                    doorsByChain[matchedChain] = list = new List<KlamathDoorPlacement>();
                list.Add(placement);
            }
        }

        // Exact roof containment helper (margin = 0.0 so roofs never bleed across exterior walls onto sidewalks!)
        bool PointUnderRoof(GroundPoint pt, double margin = 0.0)
        {
            if (roofClusters == null || roofClusters.Count == 0) return false;
            foreach (KlamathRoofCluster rc in roofClusters)
                if (rc.ContainsPoint(pt, origin, margin: margin)) return true;
            return false;
        }

        bool HasCornerAnchorNear(GroundPoint pt, double radius)
        {
            double r2 = radius * radius;
            foreach (var (pos, _, _, _) in explicitCorners)
            {
                double dx = pos.X - pt.X, dz = pos.Z - pt.Z;
                if (dx * dx + dz * dz <= r2) return true;
            }
            foreach (var (pos, _) in cinderColumns)
            {
                double dx = pos.X - pt.X, dz = pos.Z - pt.Z;
                if (dx * dx + dz * dz <= r2) return true;
            }
            foreach (GroundPoint bp in doorOrLintelBridges)
            {
                double dx = bp.X - pt.X, dz = bp.Z - pt.Z;
                if (dx * dx + dz * dz <= r2) return true;
            }
            foreach (GroundPoint wc in warehouseCorners)
            {
                double dx = wc.X - pt.X, dz = wc.Z - pt.Z;
                if (dx * dx + dz * dz <= r2) return true;
            }
            return false;
        }

        // 3a. Pass 1 (x2 iterations): Extend corner gaps so L/T/interior corners close 100% watertight on BOTH axes!
        var buildingChains = chains.Where(c => c.Domain is 0 or 1 or 5).ToList();
        for (int iter = 0; iter < 2; iter++)
        {
            foreach (Chain ch in buildingChains)
            {
                double maxSnap = ch.Domain == 1 ? 1.52 : 1.85;
                foreach (Chain other in buildingChains)
                {
                    if (other.Axis == ch.Axis || other.Domain != ch.Domain) continue;
                    if (ch.Perp < other.From - maxSnap || ch.Perp > other.To + maxSnap) continue;
                    double target = other.Perp;
                    GroundPoint cornerPt = ch.Axis == WallAxis.X ? new GroundPoint(target, ch.Perp) : new GroundPoint(ch.Perp, target);

                    if (ch.From > target)
                    {
                        double gap = ch.From - target;
                        if (gap <= maxSnap && !HasPerpCrossingIn(ch, target + 0.25, ch.From - 0.15, buildingChains))
                        {
                            double midA = 0.5 * (target + ch.From);
                            GroundPoint pNeg = ch.Axis == WallAxis.X ? new GroundPoint(midA, ch.Perp - 0.90) : new GroundPoint(ch.Perp - 0.90, midA);
                            GroundPoint pPos = ch.Axis == WallAxis.X ? new GroundPoint(midA, ch.Perp + 0.90) : new GroundPoint(ch.Perp + 0.90, midA);
                            if (gap <= 1.10 || HasCornerAnchorNear(cornerPt, 1.70) || PointUnderRoof(pNeg, 0.15) || PointUnderRoof(pPos, 0.15))
                                ch.From = target;
                        }
                    }
                    if (ch.To < target)
                    {
                        double gap = target - ch.To;
                        if (gap <= maxSnap && !HasPerpCrossingIn(ch, ch.To + 0.15, target - 0.25, buildingChains))
                        {
                            double midA = 0.5 * (ch.To + target);
                            GroundPoint pNeg = ch.Axis == WallAxis.X ? new GroundPoint(midA, ch.Perp - 0.90) : new GroundPoint(ch.Perp - 0.90, midA);
                            GroundPoint pPos = ch.Axis == WallAxis.X ? new GroundPoint(midA, ch.Perp + 0.90) : new GroundPoint(ch.Perp + 0.90, midA);
                            if (gap <= 1.10 || HasCornerAnchorNear(cornerPt, 1.70) || PointUnderRoof(pNeg, 0.15) || PointUnderRoof(pPos, 0.15))
                                ch.To = target;
                        }
                    }
                }
            }
        }

        // 3b. Pass 2 (Corner tail trim): Trim single-sprite overshoot tails (<= 1.15m) poking past a perpendicular corner
        // wall of the same building (e.g. Buckner NW 0.98m & SE 0.76m, Bathhouse 0.88m, Blades 1.04m) when no wall or door continues beyond!
        foreach (Chain ch in buildingChains)
        {
            double minProtected = double.MaxValue, maxProtected = double.MinValue;
            if (doorsByChain.TryGetValue(ch, out var cDoors))
            {
                foreach (var d in cDoors)
                {
                    double a = ch.Axis == WallAxis.X ? d.Center.X : d.Center.Z;
                    minProtected = Math.Min(minProtected, a - 0.85);
                    maxProtected = Math.Max(maxProtected, a + 0.85);
                }
            }

            foreach (Chain other in buildingChains)
            {
                if (other.Axis == ch.Axis || other.Domain != ch.Domain) continue;
                if (ch.Perp < other.From - 0.55 || ch.Perp > other.To + 0.55) continue;
                double target = other.Perp;
                if (ch.From < target && target - ch.From <= 1.15 && target <= minProtected && !HasPerpCrossingIn(ch, ch.From - 0.45, target - 0.25, buildingChains))
                {
                    bool hasSamplesBeyond = ch.StyleSamples.Any(s => s.Mid < target - 0.65);
                    bool hasRuinBeyond = chains.Any(rc => rc.Domain == 2 && rc.Axis == ch.Axis
                        && Math.Abs(rc.Perp - ch.Perp) <= 0.65 && rc.To <= target + 0.35 && target - rc.To <= 1.65);
                    if (!hasSamplesBeyond && !hasRuinBeyond)
                        ch.From = target;
                }
                if (ch.To > target && ch.To - target <= 1.15 && target >= maxProtected && !HasPerpCrossingIn(ch, target + 0.25, ch.To + 0.45, buildingChains))
                {
                    bool hasSamplesBeyond = ch.StyleSamples.Any(s => s.Mid > target + 0.65);
                    bool hasRuinBeyond = chains.Any(rc => rc.Domain == 2 && rc.Axis == ch.Axis
                        && Math.Abs(rc.Perp - ch.Perp) <= 0.65 && rc.From >= target - 0.35 && rc.From - target <= 1.65);
                    if (!hasSamplesBeyond && !hasRuinBeyond)
                        ch.To = target;
                }
            }
        }

        // 4. Split urban chains at perpendicular crossings whenever interior/exterior state changes (e.g., L-shaped
        // Blades/Gecko/Bathhouse wings where an interior room divider aligns collinearly with an exterior facade!),
        // classify dual-sided PBR materials, carve doorways (including doorless open lintel archways!), and windows.
        var runs = new List<KlamathWallRun>();
        var corners = new List<KlamathCornerJoint>();
        var ruins = new List<KlamathRuinRun>();
        var pieces = new List<KlamathWallPiece>();
        int seedCounter = 1;

        var doorIndexByKey = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < doorPlacements.Count; i++)
            doorIndexByKey[doorPlacements[i].SourceKey] = i;

        // Deduplicate doorless overhead lintels (e.g., Bathhouse open hallway passage nec107+nec108) into open doorways!
        var openPassageCenters = new List<GroundPoint>();
        var unownedLintels = lintelPositions.Where(lp => !doorPositions.Any(dp =>
        {
            double dx = dp.X - lp.X, dz = dp.Z - lp.Z;
            return dx * dx + dz * dz <= 1.65 * 1.65;
        })).ToList();
        var usedLintel = new bool[unownedLintels.Count];
        for (int i = 0; i < unownedLintels.Count; i++)
        {
            if (usedLintel[i]) continue;
            usedLintel[i] = true;
            double sx = unownedLintels[i].X, sz = unownedLintels[i].Z;
            int cnt = 1;
            for (int j = i + 1; j < unownedLintels.Count; j++)
            {
                if (usedLintel[j]) continue;
                double dx = unownedLintels[j].X - unownedLintels[i].X, dz = unownedLintels[j].Z - unownedLintels[i].Z;
                if (dx * dx + dz * dz <= 2.25 * 2.25)
                {
                    usedLintel[j] = true;
                    sx += unownedLintels[j].X; sz += unownedLintels[j].Z;
                    cnt++;
                }
            }
            openPassageCenters.Add(new GroundPoint(sx / cnt, sz / cnt));
        }

        // Pre-compute per-shack building bounding boxes from connected Domain==1 chains so every corrugated
        // tin shack wall knows its EXACT interior vs exterior side without being fooled by overhanging roof eaves!
        var shackChains = buildingChains.Where(c => c.Domain == 1).ToList();
        var shackBoundsByChain = new Dictionary<Chain, (double MinX, double MaxX, double MinZ, double MaxZ)>();
        var shackVisited = new bool[shackChains.Count];
        static (double MinX, double MaxX, double MinZ, double MaxZ) ChainAabb(Chain c) => c.Axis == WallAxis.X
            ? (c.From, c.To, c.Perp - 0.15, c.Perp + 0.15)
            : (c.Perp - 0.15, c.Perp + 0.15, c.From, c.To);
        for (int i = 0; i < shackChains.Count; i++)
        {
            if (shackVisited[i]) continue;
            var q = new Queue<int>();
            var comp = new List<Chain>();
            shackVisited[i] = true;
            q.Enqueue(i);
            while (q.Count > 0)
            {
                int u = q.Dequeue();
                comp.Add(shackChains[u]);
                var bu = ChainAabb(shackChains[u]);
                for (int v = 0; v < shackChains.Count; v++)
                {
                    if (shackVisited[v]) continue;
                    var bv = ChainAabb(shackChains[v]);
                    if (bu.MaxX + 2.4 >= bv.MinX && bv.MaxX + 2.4 >= bu.MinX
                        && bu.MaxZ + 2.4 >= bv.MinZ && bv.MaxZ + 2.4 >= bu.MinZ)
                    {
                        shackVisited[v] = true;
                        q.Enqueue(v);
                    }
                }
            }
            double minX = double.MaxValue, maxX = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
            foreach (Chain c in comp)
            {
                var b = ChainAabb(c);
                minX = Math.Min(minX, b.MinX); maxX = Math.Max(maxX, b.MaxX);
                minZ = Math.Min(minZ, b.MinZ); maxZ = Math.Max(maxZ, b.MaxZ);
            }
            foreach (Chain c in comp)
                shackBoundsByChain[c] = (minX, maxX, minZ, maxZ);
        }

        (KlamathWallStyle Neg, KlamathWallStyle Pos, bool IsInterior, double Height, double Thick, bool NegIn, bool PosIn) ClassifyInterval(
            Chain ch, double a0, double a1)
        {
            var localStyles = ch.StyleSamples
                .Where(s => s.Mid >= a0 - 0.65 && s.Mid <= a1 + 0.65)
                .Select(s => s.Style)
                .ToList();
            if (localStyles.Count == 0)
                localStyles = ch.StyleSamples.Select(s => s.Style).ToList();

            int samples = Math.Max(2, Math.Min(7, (int)Math.Ceiling((a1 - a0) / 1.8)));
            int negHits = 0, posHits = 0;
            for (int i = 0; i < samples; i++)
            {
                double t = (i + 0.5) / samples;
                double along = a0 + (a1 - a0) * t;
                GroundPoint pNeg = ch.Axis == WallAxis.X ? new GroundPoint(along, ch.Perp - 1.05) : new GroundPoint(ch.Perp - 1.05, along);
                GroundPoint pPos = ch.Axis == WallAxis.X ? new GroundPoint(along, ch.Perp + 1.05) : new GroundPoint(ch.Perp + 1.05, along);
                if (PointUnderRoof(pNeg, 0.0)) negHits++;
                if (PointUnderRoof(pPos, 0.0)) posHits++;
            }

            if (ch.Domain == 1)
            {
                KlamathWallStyle dom = DominantStyle(localStyles, KlamathWallStyle.ShackCorrugated);
                bool sNegIn = false, sPosIn = false, shackInterior = false;
                if (roofClusters != null && roofClusters.Count > 0)
                {
                    sNegIn = negHits * 2 >= samples;
                    sPosIn = posHits * 2 >= samples;
                    shackInterior = sNegIn && sPosIn;
                }
                else if (shackBoundsByChain.TryGetValue(ch, out var sb))
                {
                    if (ch.Axis == WallAxis.X)
                    {
                        double dNorth = ch.Perp - sb.MinZ, dSouth = sb.MaxZ - ch.Perp;
                        if (dNorth <= 1.25 && dNorth < dSouth) { sNegIn = false; sPosIn = true; }
                        else if (dSouth <= 1.25) { sNegIn = true; sPosIn = false; }
                        else { sNegIn = true; sPosIn = true; shackInterior = true; }
                    }
                    else
                    {
                        double dWest = ch.Perp - sb.MinX, dEast = sb.MaxX - ch.Perp;
                        if (dWest <= 1.25 && dWest < dEast) { sNegIn = false; sPosIn = true; }
                        else if (dEast <= 1.25) { sNegIn = true; sPosIn = false; }
                        else { sNegIn = true; sPosIn = true; shackInterior = true; }
                    }
                }
                return (dom, dom, shackInterior, ShackWallHeight, ShackWallThickness, sNegIn, sPosIn);
            }

            if (ch.Domain == 5)
            {
                bool wNegIn = negHits * 2 >= samples || (negHits > 0 && posHits == 0);
                bool wPosIn = posHits * 2 >= samples || (posHits > 0 && negHits == 0);
                return (KlamathWallStyle.WarehouseMetal, KlamathWallStyle.WarehouseMetal, false, ExteriorWallHeight, 0.24, wNegIn, wPosIn);
            }

            bool negInside = negHits * 2 >= samples || (negHits > 0 && posHits == 0);
            bool posInside = posHits * 2 >= samples || (posHits > 0 && negHits == 0);
            if (!negInside && !posInside && roofClusters != null && roofClusters.Count > 0)
            {
                // Unroofed continuation of a partially-roofed ruined building (e.g., SW ruin Run[0] extending into KlaRoof_12):
                // match a roof cluster whose bounding edge aligns collinearly with ch.Perp and overlaps/abuts [a0 - 2.0, a1 + 2.0].
                int extNeg = 0, extPos = 0;
                foreach (KlamathRoofCluster rc in roofClusters)
                {
                    if (ch.Axis == WallAxis.X)
                    {
                        if (rc.MaxX < a0 - 2.0 || rc.MinX > a1 + 2.0) continue;
                        if (Math.Abs(ch.Perp - rc.MinZ) <= 0.65) extPos++;
                        else if (Math.Abs(ch.Perp - rc.MaxZ) <= 0.65) extNeg++;
                    }
                    else
                    {
                        if (rc.MaxZ < a0 - 2.0 || rc.MinZ > a1 + 2.0) continue;
                        if (Math.Abs(ch.Perp - rc.MinX) <= 0.65) extPos++;
                        else if (Math.Abs(ch.Perp - rc.MaxX) <= 0.65) extNeg++;
                    }
                }
                if (extNeg > 0 && extPos == 0) negInside = true;
                else if (extPos > 0 && extNeg == 0) posInside = true;
            }
            bool hasRedBrick = localStyles.Contains(KlamathWallStyle.RedBrick);
            bool hasExplicitExteriorArt = localStyles.Any(s => s is KlamathWallStyle.DarkArtDeco or KlamathWallStyle.RedBrick or KlamathWallStyle.DarkWindow);

            KlamathWallStyle extStyle = hasRedBrick ? KlamathWallStyle.RedBrick : KlamathWallStyle.DarkArtDeco;
            KlamathWallStyle negStyle, posStyle;
            bool isInterior;

            bool bothFullyUnderRoof = negHits == samples && posHits == samples;
            if (bothFullyUnderRoof || (negInside && posInside && !hasExplicitExteriorArt))
            {
                negStyle = KlamathWallStyle.InteriorPlaster;
                posStyle = KlamathWallStyle.InteriorPlaster;
                isInterior = true;
            }
            else if (negInside && !posInside)
            {
                negStyle = KlamathWallStyle.InteriorPlaster;
                posStyle = extStyle;
                isInterior = false;
            }
            else if (!negInside && posInside)
            {
                negStyle = extStyle;
                posStyle = KlamathWallStyle.InteriorPlaster;
                isInterior = false;
            }
            else if (negInside && posInside && hasExplicitExteriorArt)
            {
                // Roof overhang edge over an explicit Art-Deco/RedBrick street facade: keep camera-facing face exterior!
                if (ch.Axis == WallAxis.X) { negStyle = KlamathWallStyle.InteriorPlaster; posStyle = extStyle; }
                else { negStyle = extStyle; posStyle = KlamathWallStyle.InteriorPlaster; }
                isInterior = false;
            }
            else
            {
                // Open/unroofed ruin wall or outdoor wall (e.g. WANTED poster ruin, NE ruin, SW/SE ruins):
                // Camera-facing outside face is exterior ONLY when the FO2 wall sprites are exterior-facing;
                // interior-facing plaster walls/windows (nec071..126, nec148..151) keep interior plaster facing camera!
                if (hasExplicitExteriorArt || hasRedBrick)
                {
                    if (ch.Axis == WallAxis.X) { negStyle = KlamathWallStyle.InteriorPlaster; posStyle = extStyle; }
                    else { negStyle = extStyle; posStyle = KlamathWallStyle.InteriorPlaster; }
                    isInterior = false;
                }
                else
                {
                    // Back wall of an open ruin (using nec071..126 / nec148..151 sprites): DarkArtDeco on outside, dirty plaster on inner face
                    if (ch.Axis == WallAxis.X) { negStyle = KlamathWallStyle.DarkArtDeco; posStyle = KlamathWallStyle.InteriorPlaster; }
                    else { negStyle = KlamathWallStyle.InteriorPlaster; posStyle = KlamathWallStyle.DarkArtDeco; }
                    isInterior = false;
                }
                negInside = negStyle == KlamathWallStyle.InteriorPlaster;
                posInside = posStyle == KlamathWallStyle.InteriorPlaster;
            }

            double h = isInterior ? InteriorWallHeight : ExteriorWallHeight;
            double thick = isInterior ? InteriorWallThickness : UrbanWallThickness;
            return (negStyle, posStyle, isInterior, h, thick, negInside, posInside);
        }

        foreach (Chain ch in buildingChains)
        {
            if (ch.To - ch.From < 0.30) continue;

            // Find perpendicular crossing coordinates to split collinear interior+exterior segments (e.g. Blades r=111 & Dunton's L-shack X=-16.54!)
            var splitPts = new List<double> { ch.From, ch.To };
            if (ch.Domain is 0 or 1)
            {
                foreach (Chain other in buildingChains)
                {
                    if (other.Axis == ch.Axis || other.Domain != ch.Domain) continue;
                    if (ch.Perp < other.From - 0.55 || ch.Perp > other.To + 0.55) continue;
                    if (other.Perp > ch.From + 0.55 && other.Perp < ch.To - 0.55)
                        splitPts.Add(other.Perp);
                }
            }
            splitPts.Sort();

            // Deduplicate close split points
            var cleanSplits = new List<double> { splitPts[0] };
            for (int i = 1; i < splitPts.Count; i++)
                if (splitPts[i] - cleanSplits[^1] > 0.45) cleanSplits.Add(splitPts[i]);
            cleanSplits[^1] = ch.To;

            // Classify each sub-span and merge consecutive spans with identical face styles
            var subRuns = new List<(double A0, double A1, KlamathWallStyle Neg, KlamathWallStyle Pos, bool IsInterior, double Height, double Thick, bool NegIn, bool PosIn)>();
            for (int i = 0; i < cleanSplits.Count - 1; i++)
            {
                double a0 = cleanSplits[i], a1 = cleanSplits[i + 1];
                if (a1 - a0 < 0.25) continue;
                var m = ClassifyInterval(ch, a0, a1);
                if (subRuns.Count > 0 && subRuns[^1].Neg == m.Neg && subRuns[^1].Pos == m.Pos && subRuns[^1].IsInterior == m.IsInterior && subRuns[^1].NegIn == m.NegIn && subRuns[^1].PosIn == m.PosIn)
                    subRuns[^1] = subRuns[^1] with { A1 = a1 };
                else
                    subRuns.Add((a0, a1, m.Neg, m.Pos, m.IsInterior, m.Height, m.Thick, m.NegIn, m.PosIn));
            }

            string[] keys = ch.Keys.Distinct().ToArray();
            doorsByChain.TryGetValue(ch, out var chainDoors);

            foreach (var sr in subRuns)
            {
                var openings = new List<KlamathWallOpening>();

                if (chainDoors != null)
                {
                    foreach (var d in chainDoors)
                    {
                        double rawAlong = ch.Axis == WallAxis.X ? d.Center.X : d.Center.Z;
                        if (rawAlong < sr.A0 - 0.35 || rawAlong > sr.A1 + 0.35) continue;
                        bool isWarehouseGarage = ch.Domain == 5 && StripFrm(d.ArtName) == "wareh13";
                        double opWidth = isWarehouseGarage ? 3.16 : DoorOpeningWidth;
                        double opHeight = isWarehouseGarage ? 2.40 : DoorOpeningHeight;
                        double minAlong = sr.A0 + opWidth * 0.5 + 0.08;
                        double maxAlong = sr.A1 - opWidth * 0.5 - 0.08;
                        double along = minAlong < maxAlong ? Math.Clamp(rawAlong, minAlong, maxAlong) : (sr.A0 + sr.A1) * 0.5;
                        GroundPoint syncedCenter = ch.Axis == WallAxis.X ? new GroundPoint(along, ch.Perp) : new GroundPoint(ch.Perp, along);

                        bool isVicBulkhead = ch.Domain == 1 && vicBulkheadAnchors.Any(p =>
                            (p.X - syncedCenter.X) * (p.X - syncedCenter.X) + (p.Z - syncedCenter.Z) * (p.Z - syncedCenter.Z) <= 2.4 * 2.4);
                        bool isArtDecoDoor = ch.Domain == 0 && !sr.IsInterior && artDecoDoorAnchors.Any(p =>
                            (p.X - syncedCenter.X) * (p.X - syncedCenter.X) + (p.Z - syncedCenter.Z) * (p.Z - syncedCenter.Z) <= 2.4 * 2.4);

                        KlamathOpeningKind dKind = isWarehouseGarage ? KlamathOpeningKind.WarehouseGarageDoor
                            : isVicBulkhead ? KlamathOpeningKind.VicBulkheadDoor
                            : isArtDecoDoor ? KlamathOpeningKind.ArtDecoDoor
                            : KlamathOpeningKind.Door;

                        openings.Add(new KlamathWallOpening(dKind, along, opWidth, 0.0, opHeight));

                        if (doorIndexByKey.TryGetValue(d.SourceKey, out int di))
                        {
                            doorPlacements[di] = doorPlacements[di] with { Center = syncedCenter, Axis = ch.Axis, Width = opWidth, Height = opHeight };
                        }
                    }
                }

                // Carve framed open doorways for doorless overhead lintels (Bathhouse hallway & storage room passages, open outhouse doors!)
                // Skip Domain 5 warehouses where ware016/018/020 lintels frame explicit wareh05/06/11/12/13 roll-up & steel doors!
                if (ch.Domain != 5)
                {
                    foreach (GroundPoint op in openPassageCenters)
                    {
                        double pAlong = ch.Axis == WallAxis.X ? op.X : op.Z;
                        double pPerp = ch.Axis == WallAxis.X ? op.Z : op.X;
                        if (Math.Abs(pPerp - ch.Perp) > 0.95) continue;
                        if (pAlong < sr.A0 + 0.55 || pAlong > sr.A1 - 0.55) continue;
                        if (openings.Any(o => Math.Abs(o.CenterAlong - pAlong) < DoorOpeningWidth + 0.40)) continue;
                        openings.Add(new KlamathWallOpening(KlamathOpeningKind.Door, pAlong, DoorOpeningWidth, 0.0, DoorOpeningHeight));
                    }
                }
                else
                {
                    // Carve horizontal industrial steel sash windows (wareh01..04) & wide roll-up garage shutter bays (wareh05/06/13) on WarehouseMetal walls!
                    // Clamp window centers strictly inside [sr.A0 + 0.97, sr.A1 - 0.97] so no window frame ever protrudes past a wall corner (e.g. hex 15678)!
                    const double wareWinW = 1.62;
                    const double wareWinEndPad = wareWinW * 0.5 + 0.16;
                    foreach (var (wPos, wAxis) in warehouseWinAnchors)
                    {
                        if (wAxis != ch.Axis) continue;
                        if (sr.A1 - sr.A0 < wareWinEndPad * 2.0 + 0.04) continue;
                        double wAlong = ch.Axis == WallAxis.X ? wPos.X : wPos.Z;
                        double wPerp = ch.Axis == WallAxis.X ? wPos.Z : wPos.X;
                        if (Math.Abs(wPerp - ch.Perp) > 1.25) continue;
                        if (wAlong < sr.A0 + 0.25 || wAlong > sr.A1 - 0.25) continue;
                        wAlong = Math.Clamp(wAlong, sr.A0 + wareWinEndPad, sr.A1 - wareWinEndPad);
                        if (openings.Any(o => Math.Abs(o.CenterAlong - wAlong) < o.Width * 0.5 + wareWinW * 0.5 + 0.18)) continue;
                        openings.Add(new KlamathWallOpening(KlamathOpeningKind.WarehouseWindow, wAlong, wareWinW, 1.44, 2.38));
                    }
                    foreach (var (gPos, gAxis) in warehouseGarageAnchors)
                    {
                        if (gAxis != ch.Axis) continue;
                        double gAlong = ch.Axis == WallAxis.X ? gPos.X : gPos.Z;
                        double gPerp = ch.Axis == WallAxis.X ? gPos.Z : gPos.X;
                        if (Math.Abs(gPerp - ch.Perp) > 1.45) continue;
                        if (gAlong < sr.A0 + 1.15 || gAlong > sr.A1 - 1.15) continue;
                        if (openings.Any(o => Math.Abs(o.CenterAlong - gAlong) < o.Width * 0.5 + 1.60)) continue;
                        openings.Add(new KlamathWallOpening(KlamathOpeningKind.WarehouseGarageDoor, gAlong, 3.16, 0.0, 2.40));
                    }
                }

                // Carve authentic Fallout 2 see-through square interior wall breaches (nec074, Image 3!) on interior room dividers!
                if (ch.Domain == 0 && sr.IsInterior)
                {
                    foreach (GroundPoint hp in interiorWallHoleAnchors)
                    {
                        double hAlong = ch.Axis == WallAxis.X ? hp.X : hp.Z;
                        double hPerp = ch.Axis == WallAxis.X ? hp.Z : hp.X;
                        if (Math.Abs(hPerp - ch.Perp) > 0.85) continue;
                        if (hAlong < sr.A0 + 0.78 || hAlong > sr.A1 - 0.78) continue;
                        if (openings.Any(o => Math.Abs(o.CenterAlong - hAlong) < (o.Kind == KlamathOpeningKind.InteriorWallHole ? 3.20 : o.Width * 0.5 + 0.76)))
                            continue;
                        openings.Add(new KlamathWallOpening(KlamathOpeningKind.InteriorWallHole, hAlong, 0.72, 0.86, 1.66));
                    }
                }

                // Carve Vic's SE shutter hatch (jcw*), compact shack wire-mesh windows (jaw*), and narrow urban 2x6 windows!
                foreach (var (wc, isShackWin, isVicShutter) in ch.WindowCenters.OrderBy(w => w.Center))
                {
                    if (isVicShutter)
                    {
                        if (wc < sr.A0 + 0.85 || wc > sr.A1 - 0.85) continue;
                        if (openings.Any(o => Math.Abs(o.CenterAlong - wc) < (o.Kind == KlamathOpeningKind.VicShutterHatch ? 3.40 : o.Width * 0.5 + 1.40)))
                            continue;
                        // Vic's armored shutter bay spans 2.55m centered over jcw1000..1003!
                        openings.Add(new KlamathWallOpening(KlamathOpeningKind.VicShutterHatch, wc + 0.35, 2.55, 0.0, ShackWallHeight));
                    }
                    else if (isShackWin)
                    {
                        if (wc < sr.A0 + 0.70 || wc > sr.A1 - 0.70) continue;
                        if (openings.Any(o => Math.Abs(o.CenterAlong - wc) < (o.Kind == KlamathOpeningKind.ShackWindow ? 3.20 : o.Width * 0.5 + ShackWindowWidth * 0.5 + 0.45)))
                            continue;
                        openings.Add(new KlamathWallOpening(KlamathOpeningKind.ShackWindow, wc, ShackWindowWidth, ShackWindowBottomY, ShackWindowTopY));
                    }
                    else if (!sr.IsInterior)
                    {
                        if (wc < sr.A0 + 0.58 || wc > sr.A1 - 0.58) continue;
                        if (openings.Any(o => Math.Abs(o.CenterAlong - wc) < (o.Width * 0.5 + NarrowWindowWidth * 0.5 + 0.36)))
                            continue;
                        openings.Add(new KlamathWallOpening(KlamathOpeningKind.Window, wc, NarrowWindowWidth, NarrowWindowBottomY, NarrowWindowTopY));
                    }
                }

                openings.Sort((a, b) => a.CenterAlong.CompareTo(b.CenterAlong));
                runs.Add(new KlamathWallRun(
                    ch.Axis,
                    ch.Perp,
                    sr.A0,
                    sr.A1,
                    sr.Neg,
                    sr.Pos,
                    sr.Height,
                    sr.Thick,
                    sr.IsInterior,
                    openings.ToArray(),
                    keys,
                    sr.NegIn,
                    sr.PosIn));
            }
        }

        // Pre-compute connected urban building components so EVERY building enforces strict "1 Building = 1 Corner Type"!
        // (e.g., Blades = 100% BrassSlot, Bathhouse = 100% Fins, Golden Gecko = 100% Boss, Buckner = 100% BrickQuoin, Dunton's Shop = 100% StoneBeetle)
        static (double MinX, double MaxX, double MinZ, double MaxZ) RunAabb(KlamathWallRun r) => r.Axis == WallAxis.X
            ? (r.From, r.To, r.Perp - r.Thickness * 0.5, r.Perp + r.Thickness * 0.5)
            : (r.Perp - r.Thickness * 0.5, r.Perp + r.Thickness * 0.5, r.From, r.To);

        var urbanRuns = runs.Where(r => !IsShackStyle(r.PosFaceStyle) && !IsShackStyle(r.NegFaceStyle)
            && r.PosFaceStyle != KlamathWallStyle.WarehouseMetal && r.NegFaceStyle != KlamathWallStyle.WarehouseMetal).ToList();
        var bldgIdByRun = new Dictionary<KlamathWallRun, int>();
        var bldgIsBrick = new Dictionary<int, bool>();
        var bldgCornerKind = new Dictionary<int, KlamathCornerKind>();
        var uVisited = new bool[urbanRuns.Count];
        int nextBldgId = 0;

        static int CornerPriorityTier(string art, KlamathCornerKind kind)
        {
            if (art == "nec020") return 0; // wall-end jamb cap, only fallback if nothing else exists on a ruin
            if (art.StartsWith("necrn", StringComparison.Ordinal)) return 4;
            return kind switch
            {
                KlamathCornerKind.StoneBeetle => 3,
                KlamathCornerKind.Boss => 2,
                _ => 1
            };
        }

        for (int i = 0; i < urbanRuns.Count; i++)
        {
            if (uVisited[i]) continue;
            int bid = nextBldgId++;
            var compRuns = new List<KlamathWallRun>();
            var q = new Queue<int>();
            uVisited[i] = true;
            q.Enqueue(i);
            while (q.Count > 0)
            {
                int u = q.Dequeue();
                compRuns.Add(urbanRuns[u]);
                bldgIdByRun[urbanRuns[u]] = bid;
                var bu = RunAabb(urbanRuns[u]);
                for (int v = 0; v < urbanRuns.Count; v++)
                {
                    if (uVisited[v]) continue;
                    var bv = RunAabb(urbanRuns[v]);
                    if (bu.MaxX + 0.68 >= bv.MinX && bv.MaxX + 0.68 >= bu.MinX
                        && bu.MaxZ + 0.68 >= bv.MinZ && bv.MaxZ + 0.68 >= bu.MinZ)
                    {
                        uVisited[v] = true;
                        q.Enqueue(v);
                    }
                }
            }

            bool compBrick = compRuns.Any(r => r.PosFaceStyle == KlamathWallStyle.RedBrick || r.NegFaceStyle == KlamathWallStyle.RedBrick);
            bldgIsBrick[bid] = compBrick;
            if (compBrick)
            {
                bldgCornerKind[bid] = KlamathCornerKind.BrickQuoin;
                // Item 11: Propagate Buckner House's RedBrick exterior across ALL 4 exterior facades (including North/back & East walls
                // whose FO2 back-facing sprites used nec096..109 plaster FRMs) so every exterior Buckner wall & window uses RedBrick!
                for (int ri = 0; ri < runs.Count; ri++)
                {
                    if (!bldgIdByRun.TryGetValue(runs[ri], out int rbid) || rbid != bid) continue;
                    KlamathWallRun r = runs[ri];
                    if (r.IsInteriorDivider) continue;
                    KlamathWallStyle newNeg = r.NegFaceStyle == KlamathWallStyle.DarkArtDeco ? KlamathWallStyle.RedBrick : r.NegFaceStyle;
                    KlamathWallStyle newPos = r.PosFaceStyle == KlamathWallStyle.DarkArtDeco ? KlamathWallStyle.RedBrick : r.PosFaceStyle;
                    if (newNeg != r.NegFaceStyle || newPos != r.PosFaceStyle)
                    {
                        KlamathWallRun updated = r with { NegFaceStyle = newNeg, PosFaceStyle = newPos };
                        runs[ri] = updated;
                        bldgIdByRun[updated] = bid;
                    }
                }
                continue;
            }

            var matchedExplicit = explicitCorners.Where(ec => compRuns.Any(r =>
            {
                var b = RunAabb(r);
                return ec.Pos.X >= b.MinX - 1.95 && ec.Pos.X <= b.MaxX + 1.95
                    && ec.Pos.Z >= b.MinZ - 1.95 && ec.Pos.Z <= b.MaxZ + 1.95;
            })).ToList();

            if (matchedExplicit.Count > 0)
            {
                var nonJamb = matchedExplicit.Where(e => e.Art != "nec020").ToList();
                var pool = nonJamb.Count > 0 ? nonJamb : matchedExplicit;
                bldgCornerKind[bid] = pool
                    .GroupBy(e => e.Kind)
                    .OrderByDescending(g => g.Max(x => CornerPriorityTier(x.Art, x.Kind)))
                    .ThenByDescending(g => g.Count())
                    .First().Key;
            }
            else
            {
                bldgCornerKind[bid] = KlamathCornerKind.Boss;
            }
        }

        static (double Sx, double Sz) OutwardDiagonalFromYaw(float yaw)
        {
            // At Yaw=0, KitV2 corner outer ornament points (-X, +Z); +PI/2 -> (+X, +Z); PI -> (+X, -Z); -PI/2 -> (-X, -Z)
            float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
            // Godot rotation around +Y by yaw maps (x, z) -> (x*cos + z*sin, -x*sin + z*cos) for (-1, +1):
            return (-c + s, s + c);
        }

        float ResolveCornerYaw(GroundPoint pt, KlamathWallRun? xr, KlamathWallRun? zr, bool isShack)
        {
            if (xr != null && zr != null)
            {
                bool extPosX = xr.To - pt.X > 0.55;
                bool extNegX = pt.X - xr.From > 0.55;
                bool extPosZ = zr.To - pt.Z > 0.55;
                bool extNegZ = pt.Z - zr.From > 0.55;

                // Simple L-corner: walls extend into one X direction and one Z direction; outer corner points opposite!
                if (extPosX && !extNegX && extNegZ && !extPosZ) return 0f;                 // SW corner (-X, +Z)
                if (extNegX && !extPosX && extNegZ && !extPosZ) return MathF.PI * 0.5f;    // SE corner (+X, +Z)
                if (extNegX && !extPosX && extPosZ && !extNegZ) return MathF.PI;           // NE corner (+X, -Z)
                if (extPosX && !extNegX && extPosZ && !extNegZ) return -MathF.PI * 0.5f;   // NW corner (-X, -Z)
            }

            // T-junction: pick quadrant strictly outside roof!
            if (!isShack && roofClusters != null && roofClusters.Count > 0)
            {
                (int sx, int sz, float yaw)[] quads =
                {
                    (-1, +1, 0f),
                    (+1, +1, MathF.PI * 0.5f),
                    (-1, -1, -MathF.PI * 0.5f),
                    (+1, -1, MathF.PI)
                };
                foreach (var (sx, sz, yaw) in quads)
                {
                    if (!PointUnderRoof(new GroundPoint(pt.X + sx * 1.15, pt.Z + sz * 1.15), 0.0))
                        return yaw;
                }
            }
            return 0f;
        }

        // True ONLY when the outward ornament quadrant is genuinely OUTSIDE all roofed interiors and not blocked by ANY wall arm (rejects 4-way crosses like 15916 & T-junctions)!
        bool IsTrueExteriorConvexCorner(GroundPoint pt, float cYaw)
        {
            var (ox, oz) = OutwardDiagonalFromYaw(cYaw);
            double sx = ox >= 0 ? 1.0 : -1.0;
            double sz = oz >= 0 ? 1.0 : -1.0;
            if (roofClusters is { Count: > 0 } && PointUnderRoof(new GroundPoint(pt.X + sx * 0.95, pt.Z + sz * 0.95), 0.15))
                return false;
            // Reject ANY 4-way cross or T-junction where ANY wall run (exterior OR interior!) extends from pt into the outward half-space!
            foreach (KlamathWallRun wr in runs)
            {
                if (wr.Axis == WallAxis.X && Math.Abs(wr.Perp - pt.Z) <= 0.58 && wr.From <= pt.X + 0.58 && wr.To >= pt.X - 0.58)
                {
                    if ((sx > 0 && wr.To - pt.X > 0.45) || (sx < 0 && pt.X - wr.From > 0.45)) return false;
                }
                else if (wr.Axis == WallAxis.Z && Math.Abs(wr.Perp - pt.X) <= 0.58 && wr.From <= pt.Z + 0.58 && wr.To >= pt.Z - 0.58)
                {
                    if ((sz > 0 && wr.To - pt.Z > 0.45) || (sz < 0 && pt.Z - wr.From > 0.45)) return false;
                }
            }
            // Also reject if a crumbled DarkRuin wall arm continues from pt into the outward half-space (e.g. hex 15516 above 15716->15916!)
            foreach (Chain rc in chains)
            {
                if (rc.Domain != 2) continue;
                if (rc.Axis == WallAxis.X && Math.Abs(rc.Perp - pt.Z) <= 0.65 && rc.From <= pt.X + 1.45 && rc.To >= pt.X - 1.45)
                {
                    if ((sx > 0 && rc.To - pt.X > 0.45) || (sx < 0 && pt.X - rc.From > 0.45)) return false;
                }
                else if (rc.Axis == WallAxis.Z && Math.Abs(rc.Perp - pt.X) <= 0.65 && rc.From <= pt.Z + 1.45 && rc.To >= pt.Z - 1.45)
                {
                    if ((sz > 0 && rc.To - pt.Z > 0.45) || (sz < 0 && pt.Z - rc.From > 0.45)) return false;
                }
            }
            return true;
        }

        // 5. Emit watertight Corner Joints at perpendicular intersections of X and Z runs!
        var seenCorners = new List<GroundPoint>();
        bool HasCornerNear(GroundPoint p, double rad) => seenCorners.Any(c => Math.Abs(c.X - p.X) < rad && Math.Abs(c.Z - p.Z) < rad);

        var xRuns = runs.Where(r => r.Axis == WallAxis.X).ToList();
        var zRuns = runs.Where(r => r.Axis == WallAxis.Z).ToList();
        foreach (KlamathWallRun xr in xRuns)
        {
            foreach (KlamathWallRun zr in zRuns)
            {
                if (zr.Perp < xr.From - 0.45 || zr.Perp > xr.To + 0.45) continue;
                if (xr.Perp < zr.From - 0.45 || xr.Perp > zr.To + 0.45) continue;

                var pt = new GroundPoint(zr.Perp, xr.Perp);
                if (HasCornerNear(pt, 0.45)) continue;

                bool isShack = IsShackStyle(xr.PosFaceStyle) || IsShackStyle(zr.PosFaceStyle);
                bool isWarehouse = xr.PosFaceStyle == KlamathWallStyle.WarehouseMetal || zr.PosFaceStyle == KlamathWallStyle.WarehouseMetal;
                bool bothExterior = !xr.IsInteriorDivider && !zr.IsInteriorDivider;
                bool bothInterior = xr.IsInteriorDivider && zr.IsInteriorDivider;

                // Interior urban divider T-junctioning into middle of exterior wall embeds cleanly inside exterior wall thickness!
                if (!isShack && !isWarehouse && !bothExterior && !bothInterior) continue;

                seenCorners.Add(pt);

                int bldgId = -1;
                if (!isShack && !isWarehouse && (bldgIdByRun.TryGetValue(xr, out bldgId) || bldgIdByRun.TryGetValue(zr, out bldgId))) { }

                bool isBrick = (!isShack && !isWarehouse && bldgId >= 0 && bldgIsBrick.TryGetValue(bldgId, out bool bb) && bb)
                    || xr.PosFaceStyle == KlamathWallStyle.RedBrick || xr.NegFaceStyle == KlamathWallStyle.RedBrick
                    || zr.PosFaceStyle == KlamathWallStyle.RedBrick || zr.NegFaceStyle == KlamathWallStyle.RedBrick;

                float cYaw = ResolveCornerYaw(pt, xr, zr, isShack || isWarehouse);
                bool isConvexExterior = bothExterior && IsTrueExteriorConvexCorner(pt, cYaw);

                KlamathWallStyle cStyle = isWarehouse
                    ? KlamathWallStyle.WarehouseMetal
                    : isShack
                    ? (IsShackStyle(xr.PosFaceStyle) ? xr.PosFaceStyle : zr.PosFaceStyle)
                    : bothInterior ? KlamathWallStyle.InteriorPlaster
                    : isBrick ? KlamathWallStyle.RedBrick
                    : KlamathWallStyle.DarkArtDeco;

                double h = isShack
                    ? ShackWallHeight + 0.01
                    : Math.Max(xr.Height, zr.Height);
                double sz = isShack
                    ? ShackWallThickness + 0.04
                    : Math.Max(xr.Thickness, zr.Thickness);

                bool isExtArtDeco = isConvexExterior && !isShack && !isWarehouse && !isBrick;
                bool coveredByCinderColumn = isShack && cinderColumns.Any(cc =>
                    Math.Abs(cc.Pos.X - pt.X) <= 0.95 && Math.Abs(cc.Pos.Z - pt.Z) <= 0.95);
                KlamathCornerKind cKind = coveredByCinderColumn || isWarehouse
                    ? KlamathCornerKind.Plain // cnx1002 cinderblock stack & industrial steel warehouses use plain corners!
                    : isShack && isConvexExterior
                    ? KlamathCornerKind.ShackBolted // NEVER stone quoins on corrugated shacks!
                    : isBrick && isConvexExterior ? KlamathCornerKind.BrickQuoin
                    : isExtArtDeco ? (bldgId >= 0 && bldgCornerKind.TryGetValue(bldgId, out var uKind) ? uKind : KlamathCornerKind.Boss)
                    : KlamathCornerKind.Plain;

                corners.Add(new KlamathCornerJoint(
                    pt, cStyle, sz, h,
                    IsExteriorArtDecoCorner: isExtArtDeco,
                    IsShackCorner: isShack,
                    Kind: cKind,
                    YawRadians: cYaw));
            }
        }

        // Explicit Art-Deco corners on open wall ends (e.g., ruin end-posts) ONLY if strictly exterior & using the building's single corner kind!
        foreach (var (pos, rawKind, art, _) in explicitCorners)
        {
            if (art == "nec020") continue;
            if (HasCornerNear(pos, 1.85)) continue;
            KlamathWallRun? nearRun = runs.FirstOrDefault(r =>
            {
                if (IsShackStyle(r.PosFaceStyle) || r.IsInteriorDivider) return false;
                double along = r.Axis == WallAxis.X ? pos.X : pos.Z;
                double perp = r.Axis == WallAxis.X ? pos.Z : pos.X;
                return Math.Abs(perp - r.Perp) <= 0.95 && along >= r.From - 0.95 && along <= r.To + 0.95;
            });
            if (nearRun == null) continue;
            GroundPoint snapped = nearRun.Axis == WallAxis.X ? new GroundPoint(pos.X, nearRun.Perp) : new GroundPoint(nearRun.Perp, pos.Z);
            float yaw = nearRun.Axis == WallAxis.X
                ? (Math.Abs(pos.X - nearRun.From) < Math.Abs(pos.X - nearRun.To) ? 0f : MathF.PI * 0.5f)
                : (Math.Abs(pos.Z - nearRun.To) < Math.Abs(pos.Z - nearRun.From) ? 0f : -MathF.PI * 0.5f);
            if (!IsTrueExteriorConvexCorner(snapped, yaw)) continue;
            seenCorners.Add(snapped);
            KlamathCornerKind unifiedKind = bldgIdByRun.TryGetValue(nearRun, out int bid) && bldgCornerKind.TryGetValue(bid, out var uk)
                ? uk : rawKind;
            corners.Add(new KlamathCornerJoint(
                snapped, KlamathWallStyle.DarkArtDeco, UrbanWallThickness, ExteriorWallHeight,
                IsExteriorArtDecoCorner: true, IsShackCorner: false, Kind: unifiedKind, YawRadians: yaw));
        }

        // 6. Emit procedural crumbled Dark Art-Deco Ruin Runs (nec129..140) welded seamlessly onto adjacent intact walls!
        foreach (Chain ch in chains.Where(c => c.Domain == 2))
        {
            double from = ch.From, to = ch.To;
            if (to - from < 0.25) continue;

            // Snap each ruin end onto any collinear intact urban run within 1.45m so the crumbled concrete welds cleanly!
            double perp = ch.Perp;
            bool connFrom = false, connTo = false;
            foreach (KlamathWallRun r in runs)
            {
                if (r.Axis != ch.Axis || IsShackStyle(r.PosFaceStyle)) continue;
                if (Math.Abs(r.Perp - ch.Perp) > 0.65) continue;

                if (r.To <= from + 0.45 && from - r.To <= 1.45)
                {
                    from = Math.Min(from, r.To - 0.04);
                    perp = r.Perp;
                    connFrom = true;
                }
                if (r.From >= to - 0.45 && r.From - to <= 1.45)
                {
                    to = Math.Max(to, r.From + 0.04);
                    perp = r.Perp;
                    connTo = true;
                }
            }
            // Also weld ruin ends that terminate T-style against a perpendicular intact urban wall (e.g. Mall hex 15710 nec140 -> 15910 cath24)!
            if (!connFrom || !connTo)
            {
                foreach (KlamathWallRun r in runs)
                {
                    if (r.Axis == ch.Axis || IsShackStyle(r.PosFaceStyle) || r.PosFaceStyle == KlamathWallStyle.WarehouseMetal) continue;
                    if (perp < r.From - 0.55 || perp > r.To + 0.55) continue;
                    double rHalf = r.Thickness * 0.5;
                    if (!connFrom && r.Perp <= from + 0.45 && from - r.Perp <= 1.45)
                    {
                        from = Math.Min(from, r.Perp + rHalf - 0.06);
                        connFrom = true;
                    }
                    if (!connTo && r.Perp >= to - 0.45 && r.Perp - to <= 1.45)
                    {
                        to = Math.Max(to, r.Perp - rHalf + 0.06);
                        connTo = true;
                    }
                }
            }
            // Guarantee minimum visible broken masonry width (>= 0.95m)
            if (to - from < 0.95)
            {
                if (connFrom && !connTo) to = from + 1.05;
                else if (connTo && !connFrom) from = to - 1.05;
                else { double m = 0.5 * (from + to); from = m - 0.55; to = m + 0.55; }
            }

            ruins.Add(new KlamathRuinRun(
                ch.Axis, perp, from, to, RuinWallHeight, UrbanWallThickness,
                connFrom, connTo, seedCounter++, ch.Keys.Distinct().ToArray()));
        }

        // 7. Emit Dunton's Slaughterhouse alternating concrete cinderblock corner stack (cnx1002) & Corral Fences (fen*)
        foreach (var (cPos, cKey) in cinderColumns)
        {
            // Place strictly OUTSIDE the exterior SW corner (-X, +Z) of Dunton's corrugated metal butchery shack (Review 13!)
            KlamathCornerJoint? nearShackCorner = corners
                .Where(c => c.IsShackCorner && Math.Abs(c.Center.X - cPos.X) <= 1.65 && Math.Abs(c.Center.Z - cPos.Z) <= 1.65)
                .OrderBy(c => (c.Center.X - cPos.X) * (c.Center.X - cPos.X) + (c.Center.Z - cPos.Z) * (c.Center.Z - cPos.Z))
                .FirstOrDefault();
            GroundPoint proudPos = nearShackCorner != null
                ? new GroundPoint(nearShackCorner.Center.X - 0.39, nearShackCorner.Center.Z + 0.39)
                : new GroundPoint(cPos.X - 0.39, cPos.Z + 0.39);
            pieces.Add(new KlamathWallPiece(
                KlamathWallStyle.CinderColumn,
                KlamathWallPieceKind.CinderColumn,
                WallAxis.X,
                proudPos,
                Length: 0.68,
                Height: 1.48,
                Thickness: 0.68,
                VariantSeed: seedCounter++,
                SourceKeys: new[] { cKey }));
        }

        // Snap perpendicular corral fence chains at all 4 corners AND onto adjacent shack walls (Dunton's North corral!) so BOTH corrals close 100% watertight (Review 18!)
        var fenceChains = chains.Where(c => c.Domain == 3).ToList();
        for (int iter = 0; iter < 2; iter++)
        {
            foreach (Chain ch in fenceChains)
            {
                // Snap to explicit corner anchors (fen1000/4000/6000/8000)
                foreach (GroundPoint fc in fenceCorners)
                {
                    double fPerp = ch.Axis == WallAxis.X ? fc.Z : fc.X;
                    double fAlong = ch.Axis == WallAxis.X ? fc.X : fc.Z;
                    if (Math.Abs(fPerp - ch.Perp) > 0.95) continue;
                    if (fAlong < ch.From && ch.From - fAlong <= 2.45) ch.From = fAlong;
                    if (fAlong > ch.To && fAlong - ch.To <= 2.45) ch.To = fAlong;
                }
                // Snap to perpendicular fence chains
                foreach (Chain other in fenceChains)
                {
                    if (other.Axis == ch.Axis) continue;
                    if (ch.Perp < other.From - 2.45 || ch.Perp > other.To + 2.45) continue;
                    if (Math.Abs(ch.From - other.Perp) <= 2.45) ch.From = other.Perp;
                    if (Math.Abs(ch.To - other.Perp) <= 2.45) ch.To = other.Perp;
                }
                // Snap North corral fence ends cleanly into Dunton's corrugated shack walls (Domain == 1)
                foreach (KlamathWallRun shackRun in runs)
                {
                    if (!IsShackStyle(shackRun.PosFaceStyle) || shackRun.Axis == ch.Axis) continue;
                    if (ch.Perp < shackRun.From - 1.20 || ch.Perp > shackRun.To + 1.20) continue;
                    if (ch.From > shackRun.Perp && ch.From - shackRun.Perp <= 2.45) ch.From = shackRun.Perp;
                    if (ch.To < shackRun.Perp && shackRun.Perp - ch.To <= 2.45) ch.To = shackRun.Perp;
                }
            }
        }

        var placedFencePosts = new List<GroundPoint>();
        bool HasFencePostNear(GroundPoint p) =>
            placedFencePosts.Any(q => Math.Abs(q.X - p.X) < 0.55 && Math.Abs(q.Z - p.Z) < 0.55);

        foreach (Chain ch in fenceChains)
        {
            double totalLen = ch.To - ch.From;
            if (totalLen < 0.30) continue;
            string[] keys = ch.Keys.Distinct().ToArray();
            var cuts = doorsByChain.TryGetValue(ch, out var dc)
                ? dc.Select(d =>
                {
                    double a = ch.Axis == WallAxis.X ? d.Center.X : d.Center.Z;
                    return (a - 0.72, a + 0.72);
                }).OrderBy(c => c.Item1).ToList()
                : new List<(double, double)>();

            foreach (var (s0, s1) in SubtractIntervals(ch.From, ch.To, cuts))
            {
                double len = s1 - s0;
                if (len < 0.30) continue;
                int segs = Math.Max(1, (int)Math.Round(len / 1.85));
                double step = len / segs;
                for (int k = 0; k < segs; k++)
                {
                    double mid = s0 + (k + 0.5) * step;
                    GroundPoint pt = ch.Axis == WallAxis.X ? new GroundPoint(mid, ch.Perp) : new GroundPoint(ch.Perp, mid);
                    pieces.Add(new KlamathWallPiece(KlamathWallStyle.CorralFence, KlamathWallPieceKind.FenceRail, ch.Axis, pt, step, 1.12, 0.08, seedCounter++, keys));
                }
                for (int endIdx = 0; endIdx <= segs; endIdx++)
                {
                    double pos = s0 + endIdx * step;
                    GroundPoint pt = ch.Axis == WallAxis.X ? new GroundPoint(pos, ch.Perp) : new GroundPoint(ch.Perp, pos);
                    if (HasFencePostNear(pt)) continue;
                    placedFencePosts.Add(pt);
                    pieces.Add(new KlamathWallPiece(KlamathWallStyle.CorralFence, KlamathWallPieceKind.FencePost, ch.Axis, pt, 0.15, 1.18, 0.15, seedCounter++, keys));
                }
            }
        }

        // 7b. Emit Industrial Chain-Link Security Fences (fence00..23 in klamall.map) with exact L-corner snapping & open road entrances!
        var chainlinkChains = chains.Where(c => c.Domain == 4).ToList();
        for (int iter = 0; iter < 2; iter++)
        {
            foreach (Chain ch in chainlinkChains)
            {
                foreach (GroundPoint cc in chainlinkCorners)
                {
                    double cPerp = ch.Axis == WallAxis.X ? cc.Z : cc.X;
                    double cAlong = ch.Axis == WallAxis.X ? cc.X : cc.Z;
                    if (Math.Abs(cPerp - ch.Perp) > 0.95) continue;
                    if (cAlong < ch.From && ch.From - cAlong <= 1.75) ch.From = cAlong;
                    if (cAlong > ch.To && cAlong - ch.To <= 1.75) ch.To = cAlong;
                }
                foreach (Chain other in chainlinkChains)
                {
                    if (other.Axis == ch.Axis) continue;
                    if (ch.Perp < other.From - 1.75 || ch.Perp > other.To + 1.75) continue;
                    if (Math.Abs(ch.From - other.Perp) <= 1.75) ch.From = other.Perp;
                    if (Math.Abs(ch.To - other.Perp) <= 1.75) ch.To = other.Perp;
                }
            }
        }

        var placedClPosts = new List<GroundPoint>();
        bool HasClPostNear(GroundPoint p) =>
            placedClPosts.Any(q => Math.Abs(q.X - p.X) < 0.50 && Math.Abs(q.Z - p.Z) < 0.50);

        foreach (Chain ch in chainlinkChains)
        {
            double len = ch.To - ch.From;
            if (len < 0.35) continue;
            string[] keys = ch.Keys.Distinct().ToArray();
            int segs = Math.Max(1, (int)Math.Round(len / 2.35));
            double step = len / segs;
            for (int k = 0; k < segs; k++)
            {
                double mid = ch.From + (k + 0.5) * step;
                GroundPoint pt = ch.Axis == WallAxis.X ? new GroundPoint(mid, ch.Perp) : new GroundPoint(ch.Perp, mid);
                bool isDmg = chainlinkDamagedPts.Any(dp =>
                {
                    double dx = dp.X - pt.X, dz = dp.Z - pt.Z;
                    return dx * dx + dz * dz <= 1.45 * 1.45;
                });
                pieces.Add(new KlamathWallPiece(
                    KlamathWallStyle.ChainlinkFence,
                    isDmg ? KlamathWallPieceKind.ChainlinkDamaged : KlamathWallPieceKind.ChainlinkPanel,
                    ch.Axis, pt, step, 2.38, 0.14, seedCounter++, keys));
            }
            for (int endIdx = 0; endIdx <= segs; endIdx++)
            {
                double pos = ch.From + endIdx * step;
                GroundPoint pt = ch.Axis == WallAxis.X ? new GroundPoint(pos, ch.Perp) : new GroundPoint(ch.Perp, pos);
                if (HasClPostNear(pt)) continue;
                placedClPosts.Add(pt);
                pieces.Add(new KlamathWallPiece(
                    KlamathWallStyle.ChainlinkFence,
                    KlamathWallPieceKind.ChainlinkPost,
                    ch.Axis, pt, 0.11, 2.46, 0.11, seedCounter++, keys));
            }
        }

        // 8. Surface wear on interior plaster & exterior masonry is integrated directly into the 2K PBR wall surfaces,
        // vertical structural panel segmentation, and world-space vertical aging shader (zero repetitive pasted decals!).
        var interiorDecays = Array.Empty<KlamathInteriorDecayPlacement>();
        var exteriorWears = Array.Empty<KlamathExteriorWearPlacement>();

        return new KlamathWallPlan(runs.ToArray(), corners.ToArray(), ruins.ToArray(), pieces.ToArray(), doorPlacements.ToArray(), covered, interiorDecays, exteriorWears);
    }

    private static bool IsShackStyle(KlamathWallStyle style) =>
        style is KlamathWallStyle.ShackCorrugated or KlamathWallStyle.ShackMetal or KlamathWallStyle.Cinderblock;

    private static bool HasPerpCrossingIn(Chain ch, double a, double b, List<Chain> all)
    {
        if (b <= a) return false;
        foreach (Chain o in all)
        {
            if (o.Axis == ch.Axis || o.Domain != ch.Domain) continue;
            if (ch.Perp < o.From - 0.65 || ch.Perp > o.To + 0.65) continue;
            if (o.Perp >= a && o.Perp <= b) return true;
        }
        return false;
    }

    private static KlamathWallStyle DominantStyle(List<KlamathWallStyle> styles, KlamathWallStyle fallback)
    {
        if (styles.Count == 0) return fallback;
        return styles.GroupBy(s => s).OrderByDescending(g => g.Count()).First().Key;
    }

    private static List<(double From, double To)> SubtractIntervals(double start, double end, List<(double From, double To)> cuts)
    {
        var result = new List<(double, double)>();
        if (cuts.Count == 0) { result.Add((start, end)); return result; }
        double cur = start;
        foreach (var (c0, c1) in cuts.OrderBy(c => c.From))
        {
            if (c0 > cur + 0.05) result.Add((cur, Math.Min(end, c0)));
            cur = Math.Max(cur, c1);
        }
        if (cur < end - 0.05) result.Add((cur, end));
        return result;
    }

    private static WallAxis GuessDoorAxisFromArt(string artName)
    {
        string s = artName.ToLowerInvariant();
        if (s.StartsWith("doorb06", StringComparison.Ordinal) || s.StartsWith("doorb08", StringComparison.Ordinal)
            || s.StartsWith("wdoor2", StringComparison.Ordinal) || s.StartsWith("wdoor5", StringComparison.Ordinal)
            || s.StartsWith("wdoor6", StringComparison.Ordinal) || s.StartsWith("door1", StringComparison.Ordinal)
            || s.StartsWith("wareh12", StringComparison.Ordinal))
            return WallAxis.Z;
        return WallAxis.X;
    }
}
