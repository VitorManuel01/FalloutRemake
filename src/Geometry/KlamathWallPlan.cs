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
    CorralFence = 11       // fen*: rustic wooden Brahmin corral fence
}

public enum KlamathOpeningKind : byte
{
    Door = 0,
    Window = 1,
    ShackWindow = 2,
    ArtDecoDoor = 3,
    VicBulkheadDoor = 4,
    VicShutterHatch = 5,
    InteriorWallHole = 6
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
    CinderColumn = 3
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
    BrickSpall = 2      // nec115..124 & RedBrick interiors: Broken dark plaster exposing recessed masonry brick courses
}

public sealed record KlamathInteriorDecayPlacement(
    KlamathInteriorDecayKind Kind,
    WallAxis Axis,
    GroundPoint WallFacePos,
    float YawRadians,
    int VariantSeed);

/// <summary>Localized 2K Fallout 4 exterior facade wear module placed cleanly inside sunken Art-Deco coffer panels &amp; brick bays.</summary>
public sealed record KlamathExteriorWearPlacement(
    WallAxis Axis,
    GroundPoint WallFacePos,
    float YawRadians,
    int VariantSeed);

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
    public const double InteriorWallHeight = 2.38;
    public const double ShackWallHeight = 2.42;
    public const double RuinWallHeight = 2.52;
    public const double FenceHeight = 1.15;
    public const double UrbanWallThickness = 0.34;
    public const double InteriorWallThickness = 0.28;
    public const double ShackWallThickness = 0.055;

    public const double DoorOpeningWidth = 1.24;
    public const double DoorOpeningHeight = 2.18;
    public const double NarrowWindowWidth = 0.58;
    public const double NarrowWindowBottomY = 0.62;
    public const double NarrowWindowTopY = 2.28;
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

    private static readonly HashSet<int> WindowNecNumbers = new()
    {
        28, 125, 126, 144, 145, 146, 147, 148, 149, 150, 151, 162, 163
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
        if (s is "dorfrm1" or "dorfrm2" or "inside1" or "inside2"
            or "jcd1000" or "jcd1002" or "jdd1003" or "jdd1004" or "jdd1005"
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
        if (s.StartsWith("fen", StringComparison.Ordinal)) return KlamathWallStyle.CorralFence;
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
            if (WindowNecNumbers.Contains(num))
                return KlamathWallStyle.DarkWindow;
            if (num >= 71 && num <= 124)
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
            return WindowNecNumbers.Contains(ParseLeadingDigits(s.AsSpan(3)));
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
                if (sArt is "bucksign" or "klasign2" or "klasign3" or "vicsign" or "bladsign")
                    wallMountedAvoid.Add((obj.Position, 1.45));
                else if (sArt.StartsWith("girlp", StringComparison.Ordinal) || sArt is "wantsign" or "bath01" or "bath02")
                    wallMountedAvoid.Add((obj.Position, 0.78));
                else if (sArt is "wlamp3" or "wlamp7")
                    wallMountedAvoid.Add((obj.Position, 0.46));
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

            // Record exact Fallout 2 nec071..089 (exposed wood-lath, pass-through hole & broken plaster!) and nec115..124 (spalled stucco) coordinates!
            if (style == KlamathWallStyle.InteriorPlaster && stripped.StartsWith("nec", StringComparison.Ordinal))
            {
                int inum = ParseLeadingDigits(stripped.AsSpan(3));
                if (inum == 74)
                    interiorWallHoleAnchors.Add(obj.Position);
                else if (inum is 75 or 76 or 77)
                    rawInteriorDecayAnchors.Add((obj.Position, KlamathInteriorDecayKind.WoodLathHeavy, inum));
                else if (inum is >= 71 and <= 89)
                    rawInteriorDecayAnchors.Add((obj.Position, KlamathInteriorDecayKind.WoodLathSpall, inum));
                else if (inum is >= 115 and <= 124)
                    rawInteriorDecayAnchors.Add((obj.Position, KlamathInteriorDecayKind.BrickSpall, inum));
            }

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

            WallSegment[] segs = footprintResolver(obj);
            if (segs.Length == 0)
            {
                segs = new[] { new WallSegment(WallAxis.X, new GroundPoint(obj.Position.X - 0.55, obj.Position.Z), new GroundPoint(obj.Position.X + 0.55, obj.Position.Z)) };
            }

            // Enforce strict single-axis alignment on crumbled DarkRuin FRMs (nec129..140) so jagged rubble pixels
            // NEVER spawn fake perpendicular sideways ruin walls ("escombros laterais errados")!
            if (style == KlamathWallStyle.DarkRuin && stripped.StartsWith("nec", StringComparison.Ordinal))
            {
                int rnum = ParseLeadingDigits(stripped.AsSpan(3));
                WallAxis reqAxis = RuinAxisXNecNumbers.Contains(rnum) ? WallAxis.X : WallAxis.Z;
                var matching = segs.Where(s => s.Axis == reqAxis).ToArray();
                segs = matching.Length > 0
                    ? new[] { matching.OrderByDescending(s => s.To - s.From).First() }
                    : new[]
                    {
                        reqAxis == WallAxis.X
                            ? new WallSegment(WallAxis.X, new GroundPoint(obj.Position.X - 0.60, obj.Position.Z), new GroundPoint(obj.Position.X + 0.60, obj.Position.Z))
                            : new WallSegment(WallAxis.Z, new GroundPoint(obj.Position.X, obj.Position.Z - 0.60), new GroundPoint(obj.Position.X, obj.Position.Z + 0.60))
                    };
            }
            else if (segs.Length > 1 && !stripped.StartsWith("cni", StringComparison.Ordinal) && !stripped.StartsWith("corn", StringComparison.Ordinal)
                     && stripped is not ("nec117" or "nec121" or "nec020" or "cath20"))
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
            double perpTol = group.Key.Domain == 1 ? 0.52 : ChainPerpTolerance;
            double gapTol = group.Key.Domain == 1 ? 1.18 : ChainGapTolerance;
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
                if (a.Domain is not (0 or 1)) continue;
                for (int j = i + 1; j < chains.Count && !bridged; j++)
                {
                    Chain b = chains[j];
                    if (b.Axis != a.Axis || b.Domain != a.Domain) continue;
                    if (Math.Abs(a.Perp - b.Perp) > 0.52) continue;
                    double gapStart, gapEnd;
                    if (a.To < b.From) { gapStart = a.To; gapEnd = b.From; }
                    else if (b.To < a.From) { gapStart = b.To; gapEnd = a.From; }
                    else continue;
                    if (gapEnd - gapStart > 4.15) continue;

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
                if (ch.Domain == 2) continue;
                double along = ch.Axis == WallAxis.X ? obj.Position.X : obj.Position.Z;
                double perp = ch.Axis == WallAxis.X ? obj.Position.Z : obj.Position.X;
                double dp = Math.Abs(perp - ch.Perp);
                if (dp > 1.30) continue;
                double da = along < ch.From ? ch.From - along : along > ch.To ? along - ch.To : 0.0;
                if (da > 1.45) continue;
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
            return false;
        }

        // 3a. Pass 1 (x2 iterations): Extend corner gaps so L/T/interior corners close 100% watertight on BOTH axes!
        var buildingChains = chains.Where(c => c.Domain is 0 or 1).ToList();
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
                    if (!hasSamplesBeyond)
                        ch.From = target;
                }
                if (ch.To > target && ch.To - target <= 1.15 && target >= maxProtected && !HasPerpCrossingIn(ch, target + 0.25, ch.To + 0.45, buildingChains))
                {
                    bool hasSamplesBeyond = ch.StyleSamples.Any(s => s.Mid > target + 0.65);
                    if (!hasSamplesBeyond)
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

            bool negInside = negHits * 2 >= samples;
            bool posInside = posHits * 2 >= samples;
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
                // Open/unroofed ruin wall or outdoor wall (e.g. WANTED poster ruin, NE ruin, SW firepit ruin):
                // Camera-facing outside face is ALWAYS exterior DarkArtDeco/RedBrick, NEVER interior plaster!
                if (hasExplicitExteriorArt || hasRedBrick)
                {
                    if (ch.Axis == WallAxis.X) { negStyle = KlamathWallStyle.InteriorPlaster; posStyle = extStyle; }
                    else { negStyle = extStyle; posStyle = KlamathWallStyle.InteriorPlaster; }
                    isInterior = false;
                }
                else
                {
                    // Back wall of an open ruin (using nec082..109 sprites): DarkArtDeco on hidden back, dirty plaster on visible inner face
                    if (ch.Axis == WallAxis.X) { negStyle = KlamathWallStyle.DarkArtDeco; posStyle = KlamathWallStyle.InteriorPlaster; }
                    else { negStyle = KlamathWallStyle.InteriorPlaster; posStyle = KlamathWallStyle.DarkArtDeco; }
                    isInterior = false;
                }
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
                        double minAlong = sr.A0 + DoorOpeningWidth * 0.5 + 0.08;
                        double maxAlong = sr.A1 - DoorOpeningWidth * 0.5 - 0.08;
                        double along = minAlong < maxAlong ? Math.Clamp(rawAlong, minAlong, maxAlong) : (sr.A0 + sr.A1) * 0.5;
                        GroundPoint syncedCenter = ch.Axis == WallAxis.X ? new GroundPoint(along, ch.Perp) : new GroundPoint(ch.Perp, along);

                        bool isVicBulkhead = ch.Domain == 1 && vicBulkheadAnchors.Any(p =>
                            (p.X - syncedCenter.X) * (p.X - syncedCenter.X) + (p.Z - syncedCenter.Z) * (p.Z - syncedCenter.Z) <= 2.4 * 2.4);
                        bool isArtDecoDoor = ch.Domain == 0 && !sr.IsInterior && artDecoDoorAnchors.Any(p =>
                            (p.X - syncedCenter.X) * (p.X - syncedCenter.X) + (p.Z - syncedCenter.Z) * (p.Z - syncedCenter.Z) <= 2.4 * 2.4);

                        KlamathOpeningKind dKind = isVicBulkhead ? KlamathOpeningKind.VicBulkheadDoor
                            : isArtDecoDoor ? KlamathOpeningKind.ArtDecoDoor
                            : KlamathOpeningKind.Door;

                        openings.Add(new KlamathWallOpening(dKind, along, DoorOpeningWidth, 0.0, DoorOpeningHeight));

                        if (doorIndexByKey.TryGetValue(d.SourceKey, out int di))
                        {
                            doorPlacements[di] = doorPlacements[di] with { Center = syncedCenter, Axis = ch.Axis };
                        }
                    }
                }

                // Carve framed open doorways for doorless overhead lintels (Bathhouse hallway & storage room passages, open outhouse doors!)
                foreach (GroundPoint op in openPassageCenters)
                {
                    double pAlong = ch.Axis == WallAxis.X ? op.X : op.Z;
                    double pPerp = ch.Axis == WallAxis.X ? op.Z : op.X;
                    if (Math.Abs(pPerp - ch.Perp) > 0.95) continue;
                    if (pAlong < sr.A0 + 0.55 || pAlong > sr.A1 - 0.55) continue;
                    if (openings.Any(o => Math.Abs(o.CenterAlong - pAlong) < DoorOpeningWidth + 0.40)) continue;
                    openings.Add(new KlamathWallOpening(KlamathOpeningKind.Door, pAlong, DoorOpeningWidth, 0.0, DoorOpeningHeight));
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

        var urbanRuns = runs.Where(r => !IsShackStyle(r.PosFaceStyle) && !IsShackStyle(r.NegFaceStyle)).ToList();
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

        // True ONLY when the outward ornament quadrant is genuinely OUTSIDE all roofed interiors and not blocked by an interior room wall!
        bool IsTrueExteriorConvexCorner(GroundPoint pt, float cYaw)
        {
            var (ox, oz) = OutwardDiagonalFromYaw(cYaw);
            double sx = ox >= 0 ? 1.0 : -1.0;
            double sz = oz >= 0 ? 1.0 : -1.0;
            if (roofClusters is { Count: > 0 } && PointUnderRoof(new GroundPoint(pt.X + sx * 0.95, pt.Z + sz * 0.95), 0.15))
                return false;
            // Also reject if an interior divider run extends from pt into the outward half-space!
            foreach (KlamathWallRun ir in runs)
            {
                if (!ir.IsInteriorDivider) continue;
                if (ir.Axis == WallAxis.X && Math.Abs(ir.Perp - pt.Z) <= 0.45 && ir.From <= pt.X + 0.45 && ir.To >= pt.X - 0.45)
                {
                    if ((sx > 0 && ir.To - pt.X > 0.65) || (sx < 0 && pt.X - ir.From > 0.65)) return false;
                }
                else if (ir.Axis == WallAxis.Z && Math.Abs(ir.Perp - pt.X) <= 0.45 && ir.From <= pt.Z + 0.45 && ir.To >= pt.Z - 0.45)
                {
                    if ((sz > 0 && ir.To - pt.Z > 0.65) || (sz < 0 && pt.Z - ir.From > 0.65)) return false;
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
                bool bothExterior = !xr.IsInteriorDivider && !zr.IsInteriorDivider;
                bool bothInterior = xr.IsInteriorDivider && zr.IsInteriorDivider;

                // Interior urban divider T-junctioning into middle of exterior wall embeds cleanly inside exterior wall thickness!
                if (!isShack && !bothExterior && !bothInterior) continue;

                seenCorners.Add(pt);

                int bldgId = -1;
                if (!isShack && (bldgIdByRun.TryGetValue(xr, out bldgId) || bldgIdByRun.TryGetValue(zr, out bldgId))) { }

                bool isBrick = (!isShack && bldgId >= 0 && bldgIsBrick.TryGetValue(bldgId, out bool bb) && bb)
                    || xr.PosFaceStyle == KlamathWallStyle.RedBrick || xr.NegFaceStyle == KlamathWallStyle.RedBrick
                    || zr.PosFaceStyle == KlamathWallStyle.RedBrick || zr.NegFaceStyle == KlamathWallStyle.RedBrick;

                float cYaw = ResolveCornerYaw(pt, xr, zr, isShack);
                bool isConvexExterior = bothExterior && IsTrueExteriorConvexCorner(pt, cYaw);

                KlamathWallStyle cStyle = isShack
                    ? (IsShackStyle(xr.PosFaceStyle) ? xr.PosFaceStyle : zr.PosFaceStyle)
                    : bothInterior ? KlamathWallStyle.InteriorPlaster
                    : isBrick ? KlamathWallStyle.RedBrick
                    : KlamathWallStyle.DarkArtDeco;

                double h = isShack
                    ? ShackWallHeight + 0.01
                    : bothInterior ? Math.Max(xr.Height, zr.Height) + 0.004
                    : Math.Max(xr.Height, zr.Height) + (isBrick ? 0.006 : (isConvexExterior ? 0.04 : 0.01));
                double sz = isShack
                    ? ShackWallThickness + 0.04
                    : bothInterior ? Math.Max(xr.Thickness, zr.Thickness) + 0.008
                    : Math.Max(xr.Thickness, zr.Thickness) + (isBrick ? 0.02 : (isConvexExterior ? 0.12 : 0.02));

                bool isExtArtDeco = isConvexExterior && !isShack && !isBrick;
                KlamathCornerKind cKind = isShack && isConvexExterior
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
                snapped, KlamathWallStyle.DarkArtDeco, UrbanWallThickness + 0.14, ExteriorWallHeight + 0.04,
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

        // 7. Emit Corral Fences (fen*) — cnx1002 cinderblock corner is handled directly via KlamathCornerKind.StackedQuoin!

        foreach (Chain ch in chains.Where(c => c.Domain == 3))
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
                int segs = Math.Max(1, (int)Math.Round(len / 2.25));
                double step = len / segs;
                for (int k = 0; k < segs; k++)
                {
                    double mid = s0 + (k + 0.5) * step;
                    GroundPoint pt = ch.Axis == WallAxis.X ? new GroundPoint(mid, ch.Perp) : new GroundPoint(ch.Perp, mid);
                    pieces.Add(new KlamathWallPiece(KlamathWallStyle.CorralFence, KlamathWallPieceKind.FenceRail, ch.Axis, pt, step, FenceHeight, 0.14, seedCounter++, keys));
                }
                for (int endIdx = 0; endIdx <= segs; endIdx++)
                {
                    double pos = s0 + endIdx * step;
                    GroundPoint pt = ch.Axis == WallAxis.X ? new GroundPoint(pos, ch.Perp) : new GroundPoint(ch.Perp, pos);
                    pieces.Add(new KlamathWallPiece(KlamathWallStyle.CorralFence, KlamathWallPieceKind.FencePost, ch.Axis, pt, 0.18, FenceHeight + 0.10, 0.18, seedCounter++, keys));
                }
            }
        }

        // 8. Emit data-driven 3D Interior Wood-Lath & Brick-Under-Plaster Decay Placements (nec071..089, nec115..124 + long room accents)
        var interiorDecays = new List<KlamathInteriorDecayPlacement>();
        int decaySeed = 17;
        foreach (KlamathWallRun run in runs)
        {
            bool negPlaster = run.NegFaceStyle == KlamathWallStyle.InteriorPlaster && run.NegIsInside;
            bool posPlaster = run.PosFaceStyle == KlamathWallStyle.InteriorPlaster && run.PosIsInside;
            if (!negPlaster && !posPlaster) continue;

            bool isBrickBldg = run.NegFaceStyle == KlamathWallStyle.RedBrick || run.PosFaceStyle == KlamathWallStyle.RedBrick;
            double ht = run.Thickness * 0.5;

            var opCuts = run.Openings
                .Select(o => (o.CenterAlong - o.Width * 0.5 - 0.62, o.CenterAlong + o.Width * 0.5 + 0.62))
                .ToList();

            // Also avoid 32mm structural interior plaster piers (placed on solid spans >= 5.2m) & wall-mounted posters/mirrors/lamps!
            var rawSolidSpans = SubtractIntervals(run.From, run.To,
                run.Openings.Select(o => (o.CenterAlong - o.Width * 0.5, o.CenterAlong + o.Width * 0.5)).OrderBy(x => x.Item1).ToList());
            foreach (var (s0, s1) in rawSolidSpans)
            {
                double sLen = s1 - s0;
                if (sLen < 5.2) continue;
                int piers = Math.Max(1, (int)Math.Floor(sLen / 3.8));
                double pStep = sLen / (piers + 1);
                for (int pk = 1; pk <= piers; pk++)
                {
                    double px = s0 + pk * pStep;
                    opCuts.Add((px - 0.16, px + 0.16));
                }
            }
            foreach (var (wPos, clearH) in wallMountedAvoid)
            {
                double wPerp = run.Axis == WallAxis.X ? wPos.Z : wPos.X;
                double wAlong = run.Axis == WallAxis.X ? wPos.X : wPos.Z;
                if (Math.Abs(wPerp - run.Perp) <= 0.95 && wAlong >= run.From - 0.5 && wAlong <= run.To + 0.5)
                    opCuts.Add((wAlong - clearH, wAlong + clearH));
            }
            opCuts = opCuts.OrderBy(c => c.Item1).ToList();

            var clearBays = SubtractIntervals(run.From + 0.52, run.To - 0.52, opCuts)
                .Where(b => b.To - b.From >= 1.18)
                .ToList();
            if (clearBays.Count == 0) continue;

            void EmitOnInteriorFaces(double along, KlamathInteriorDecayKind kind, bool bothSidesIfDivider, int baseVariant)
            {
                // Face orientations so Blender -Y (+Z in Godot at Yaw=0) points strictly INTO the room!
                if (posPlaster && (!negPlaster || bothSidesIfDivider || run.Axis == WallAxis.X))
                {
                    GroundPoint fp = run.Axis == WallAxis.X
                        ? new GroundPoint(along, run.Perp + ht)
                        : new GroundPoint(run.Perp + ht, along);
                    float yaw = run.Axis == WallAxis.X ? 0f : MathF.PI * 0.5f;
                    interiorDecays.Add(new KlamathInteriorDecayPlacement(kind, run.Axis, fp, yaw, baseVariant + (decaySeed++ % 3)));
                }
                if (negPlaster && (!posPlaster || (bothSidesIfDivider && run.Axis == WallAxis.Z)))
                {
                    GroundPoint fp = run.Axis == WallAxis.X
                        ? new GroundPoint(along, run.Perp - ht)
                        : new GroundPoint(run.Perp - ht, along);
                    float yaw = run.Axis == WallAxis.X ? MathF.PI : -MathF.PI * 0.5f;
                    interiorDecays.Add(new KlamathInteriorDecayPlacement(kind, run.Axis, fp, yaw, baseVariant + (decaySeed++ % 3) + 2));
                }
            }

            // Match map-authored nec071..089 & nec115..124 anchors along this run
            var matchedAlong = new List<double>();
            var runAnchors = rawInteriorDecayAnchors
                .Where(a =>
                {
                    double aPerp = run.Axis == WallAxis.X ? a.Pos.Z : a.Pos.X;
                    double aAlong = run.Axis == WallAxis.X ? a.Pos.X : a.Pos.Z;
                    return Math.Abs(aPerp - run.Perp) <= 1.25 && aAlong >= run.From - 0.25 && aAlong <= run.To + 0.25;
                })
                .OrderBy(a => a.Kind == KlamathInteriorDecayKind.WoodLathHeavy ? 0 : 1)
                .ToList();

            foreach (var anc in runAnchors)
            {
                double rawA = run.Axis == WallAxis.X ? anc.Pos.X : anc.Pos.Z;
                double reqHalf = anc.Kind == KlamathInteriorDecayKind.WoodLathHeavy ? 0.86 : 0.62;
                foreach (var (b0, b1) in clearBays)
                {
                    if (b1 - b0 < reqHalf * 2.0) continue;
                    if (rawA < b0 - 0.45 || rawA > b1 + 0.45) continue;
                    double snappedA = Math.Clamp(rawA, b0 + reqHalf, b1 - reqHalf);
                    double minSpacing = anc.Kind == KlamathInteriorDecayKind.WoodLathHeavy ? 1.85 : 1.55;
                    if (matchedAlong.Any(m => Math.Abs(m - snappedA) < minSpacing)) break;
                    matchedAlong.Add(snappedA);
                    int vHint = Math.Abs(anc.Num * 7 + (int)Math.Round(snappedA * 3.0));
                    EmitOnInteriorFaces(snappedA, anc.Kind, bothSidesIfDivider: true, vHint);
                    break;
                }
            }

            // On long plain nec094..109 interior bays (>= 4.2m) with no explicit anchor yet, add subtle non-repetitive
            // structural wear accents across all 8 atlas variants (abraded fibers, bottom splinters, water-seepage, muted brick)
            foreach (var (b0, b1) in clearBays)
            {
                double span = b1 - b0;
                if (span < 4.20) continue;
                int slots = Math.Max(1, (int)Math.Floor(span / 5.2));
                for (int s = 0; s < slots; s++)
                {
                    int hVal = Math.Abs((int)Math.Round((b0 * 7.3 + run.Perp * 11.7) * 10.0) + s * 31);
                    if ((hVal % 4) == 0) continue;
                    double candA = b0 + (s + 0.35 + ((hVal % 7) / 20.0)) * (span / slots);
                    candA = Math.Clamp(candA, b0 + 0.68, b1 - 0.68);
                    if (matchedAlong.Any(m => Math.Abs(m - candA) < 3.10)) continue;
                    matchedAlong.Add(candA);
                    KlamathInteriorDecayKind accentKind = (isBrickBldg && (hVal & 1) == 0)
                        ? KlamathInteriorDecayKind.BrickSpall
                        : KlamathInteriorDecayKind.WoodLathSpall;
                    EmitOnInteriorFaces(candA, accentKind, bothSidesIfDivider: true, hVal);
                }
            }
        }

        // 8b. Emit sparse, architectural-panel-aligned 2K Fallout 4 Exterior Facade Wear Placements
        var exteriorWears = new List<KlamathExteriorWearPlacement>();
        int extSeed = 41;
        foreach (KlamathWallRun run in runs)
        {
            if (run.IsInteriorDivider || IsShackStyle(run.PosFaceStyle) || IsShackStyle(run.NegFaceStyle)) continue;
            bool posExt = !run.PosIsInside && run.PosFaceStyle is KlamathWallStyle.DarkArtDeco or KlamathWallStyle.RedBrick;
            bool negExt = !run.NegIsInside && run.NegFaceStyle is KlamathWallStyle.DarkArtDeco or KlamathWallStyle.RedBrick;
            if (!posExt && !negExt) continue;

            double ht = run.Thickness * 0.5;
            var rawOpCuts = run.Openings
                .Select(o => (o.CenterAlong - o.Width * 0.5, o.CenterAlong + o.Width * 0.5))
                .OrderBy(c => c.Item1)
                .ToList();
            var solidSpans = SubtractIntervals(run.From, run.To, rawOpCuts);

            bool OverlapsWallProp(double along) => wallMountedAvoid.Any(w =>
            {
                double wp = run.Axis == WallAxis.X ? w.Pos.Z : w.Pos.X;
                double wa = run.Axis == WallAxis.X ? w.Pos.X : w.Pos.Z;
                return Math.Abs(wp - run.Perp) <= 1.25 && Math.Abs(wa - along) < w.ClearHalf + 0.42;
            });

            void EmitExtAt(double along, bool onPosFace, int vSeed)
            {
                if (onPosFace)
                {
                    GroundPoint fp = run.Axis == WallAxis.X ? new GroundPoint(along, run.Perp + ht) : new GroundPoint(run.Perp + ht, along);
                    float yaw = run.Axis == WallAxis.X ? 0f : MathF.PI * 0.5f;
                    exteriorWears.Add(new KlamathExteriorWearPlacement(run.Axis, fp, yaw, vSeed));
                }
                else
                {
                    GroundPoint fp = run.Axis == WallAxis.X ? new GroundPoint(along, run.Perp - ht) : new GroundPoint(run.Perp - ht, along);
                    float yaw = run.Axis == WallAxis.X ? MathF.PI : -MathF.PI * 0.5f;
                    exteriorWears.Add(new KlamathExteriorWearPlacement(run.Axis, fp, yaw, vSeed));
                }
            }

            foreach (bool sidePos in new[] { true, false })
            {
                if (sidePos && !posExt) continue;
                if (!sidePos && !negExt) continue;
                KlamathWallStyle fStyle = sidePos ? run.PosFaceStyle : run.NegFaceStyle;
                double lastEmitted = -9999.0;

                foreach (var (s0, s1) in solidSpans)
                {
                    double span = s1 - s0;
                    if (span < 1.65) continue;

                    if (fStyle == KlamathWallStyle.DarkArtDeco)
                    {
                        // Align strictly to the exact midpoint between 8.2cm Art-Deco vertical pilasters!
                        int pCount = Math.Max(1, (int)Math.Floor(span / 0.98));
                        double pStep = span / (pCount + 1);
                        if (pStep < 0.88) continue;
                        for (int bIdx = 0; bIdx <= pCount; bIdx++)
                        {
                            double mid = s0 + (bIdx + 0.5) * pStep;
                            if (mid - run.From < 0.72 || run.To - mid < 0.72) continue;
                            if (mid - lastEmitted < 2.95 || OverlapsWallProp(mid)) continue;
                            int hVal = Math.Abs((int)Math.Round((mid * 11.3 + run.Perp * 7.9) * 10.0) + extSeed++);
                            if ((hVal % 3) != 0) continue;
                            lastEmitted = mid;
                            EmitExtAt(mid, sidePos, hVal);
                        }
                    }
                    else
                    {
                        int slots = Math.Max(1, (int)Math.Floor(span / 3.2));
                        for (int k = 0; k < slots; k++)
                        {
                            double mid = s0 + (k + 0.5) * (span / slots);
                            if (mid - run.From < 0.75 || run.To - mid < 0.75) continue;
                            if (mid - lastEmitted < 3.10 || OverlapsWallProp(mid)) continue;
                            int hVal = Math.Abs((int)Math.Round((mid * 9.7 + run.Perp * 13.1) * 10.0) + extSeed++);
                            if ((hVal % 5) >= 3) continue;
                            lastEmitted = mid;
                            EmitExtAt(mid, sidePos, hVal);
                        }
                    }
                }
            }
        }

        return new KlamathWallPlan(runs.ToArray(), corners.ToArray(), ruins.ToArray(), pieces.ToArray(), doorPlacements.ToArray(), covered, interiorDecays.ToArray(), exteriorWears.ToArray());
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
            || s.StartsWith("wdoor6", StringComparison.Ordinal) || s.StartsWith("door1", StringComparison.Ordinal))
            return WallAxis.Z;
        return WallAxis.X;
    }
}
