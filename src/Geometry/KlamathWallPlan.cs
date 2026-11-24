using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Geometry;

/// <summary>Architectural wall material/kit family in Klamath Downtown (Map 9).</summary>
public enum KlamathWallStyle : byte
{
    Ignore = 0,
    DarkArtDeco = 1,       // nec001..044, cath20: dark charcoal Art-Deco exterior
    DarkWindow = 2,        // nec028/125/126/144..151/162/163: narrow vertical barred window
    InteriorPlaster = 3,   // nec072..124 (non-lintel): dirty dark grey plaster interior divider
    DarkRuin = 4,          // nec129..140: truly collapsed ruined walls w/ rebar
    RedBrick = 5,          // nec050..068, 071, 155, 156, 160, 161: Buckner House red brick
    ShackCorrugated = 6,   // jas*, jbs*, jcs*, jaw*, jcw*: rusted corrugated tin
    ShackMetal = 7,        // jds*, cni*, cnx*: scrap riveted metal (Vic's Shack)
    Cinderblock = 8,       // gizw*: stacked concrete cinderblock wall
    CinderColumn = 9,      // corn*: stacked cinderblock corner post
    DarkCorner = 10,       // necrn*, nec001/002/012/040/043/044: Art-Deco corner pilaster
    CorralFence = 11       // fen*: rustic wooden Brahmin corral fence
}

public enum KlamathOpeningKind : byte
{
    Door = 0,
    Window = 1
}

/// <summary>A cleanly carved opening (doorway or narrow vertical FO2 window) along a continuous wall run.</summary>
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
    string[] SourceKeys)
{
    public double Length => To - From;
    public GroundPoint PointAt(double along) => Axis == WallAxis.X ? new GroundPoint(along, Perp) : new GroundPoint(Perp, along);
}

/// <summary>Explicit watertight corner / T-junction / cross pilaster closing the intersection of wall runs.</summary>
public sealed record KlamathCornerJoint(
    GroundPoint Center,
    KlamathWallStyle Style,
    double Size,
    double Height,
    bool IsExteriorArtDecoCorner);

/// <summary>Standalone fence rail/post or collapsed exterior ruin piece rendered via GLB.</summary>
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

public sealed record KlamathWallPlan(
    KlamathWallRun[] Runs,
    KlamathCornerJoint[] Corners,
    KlamathWallPiece[] Pieces,
    KlamathDoorPlacement[] Doors,
    HashSet<string> CoveredWallKeys);

/// <summary>
/// Pure .NET continuous architectural wall, corner, narrow-window, doorway, and corral-fence planner
/// for Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9).
/// Excludes overhead lintel sprites (which project far off-floor in <see cref="WallFootprint"/>),
/// chains continuous orthogonal building walls, trims stray corner overshoots, seals every L/T/Cross joint,
/// assigns dual-sided exterior/interior materials from <see cref="KlamathRoofCluster"/>, and carves
/// exact narrow FO2 vertical windows (0.58m x 1.66m) and snug doorways (1.24m x 2.18m).
/// </summary>
public static class KlamathWallBuilder
{
    public const double ExteriorWallHeight = 2.60;
    public const double InteriorWallHeight = 2.48;
    public const double ShackWallHeight = 2.46;
    public const double RuinWallHeight = 2.35;
    public const double FenceHeight = 1.15;
    public const double UrbanWallThickness = 0.34;
    public const double InteriorWallThickness = 0.28;
    public const double ShackWallThickness = 0.24;

    public const double DoorOpeningWidth = 1.24;
    public const double DoorOpeningHeight = 2.18;
    public const double NarrowWindowWidth = 0.58;
    public const double NarrowWindowBottomY = 0.62;
    public const double NarrowWindowTopY = 2.28;

    public const double ChainPerpTolerance = 0.36;
    public const double ChainGapTolerance = 0.92;
    public const double MaxSegmentHexOffset = 1.25;

    // Verified visually against kladwtwn_all_wall_frms.png:
    // ONLY nec129..140 are genuinely collapsed ruined walls.
    private static readonly HashSet<int> RuinNecNumbers = new()
    {
        129, 130, 131, 132, 137, 138, 139, 140
    };

    // Overhead doorway lintel/header sprites ("┌" / "∩" shapes floating high above ground).
    // Never passed to WallFootprint (their top pixels project 2-4m north/west off the building!).
    private static readonly HashSet<int> LintelNecNumbers = new()
    {
        70, 88, 90, 107, 108, 168, 169, 170, 171
    };

    // Narrow vertical glass-block / barred urban windows (nec162/163 are RedBrick windows).
    private static readonly HashSet<int> WindowNecNumbers = new()
    {
        28, 125, 126, 144, 145, 146, 147, 148, 149, 150, 151, 162, 163
    };

    // Explicit Art-Deco exterior corner pilasters in nec*.
    private static readonly HashSet<int> CornerNecNumbers = new()
    {
        1, 2, 12, 40, 43, 44
    };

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

    public static KlamathWallStyle ClassifyWallArt(string artName)
    {
        if (string.IsNullOrWhiteSpace(artName)) return KlamathWallStyle.Ignore;
        string s = StripFrm(artName);
        if (s == "block" || s.StartsWith("block", StringComparison.Ordinal)) return KlamathWallStyle.Ignore;
        if (IsOverheadLintelArt(s)) return KlamathWallStyle.Ignore;
        if (s.StartsWith("fen", StringComparison.Ordinal)) return KlamathWallStyle.CorralFence;
        if (s.StartsWith("necrn", StringComparison.Ordinal)) return KlamathWallStyle.DarkCorner;
        if (s.StartsWith("corn", StringComparison.Ordinal)) return KlamathWallStyle.CinderColumn;
        if (s.StartsWith("gizw", StringComparison.Ordinal)) return KlamathWallStyle.Cinderblock;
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
            if ((num >= 50 && num <= 68) || num is 71 or 155 or 156 or 160 or 161 or 162 or 163)
                return KlamathWallStyle.RedBrick;
            if (RuinNecNumbers.Contains(num))
                return KlamathWallStyle.DarkRuin;
            if (WindowNecNumbers.Contains(num))
                return KlamathWallStyle.DarkWindow;
            // Visually verified on kladwtwn_all_wall_frms.png: nec072..124 are ALL grey interior plaster walls!
            if (num >= 72 && num <= 124)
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

    // Group walls into 4 structural domains so adjacent panels of the same building chain cleanly with zero breaks:
    //   0 = Urban continuous building walls (DarkArtDeco / RedBrick / InteriorPlaster / DarkWindow)
    //   1 = Shack walls (ShackCorrugated / ShackMetal / Cinderblock)
    //   2 = Collapsed exterior ruins (DarkRuin)
    //   3 = Corral fences (CorralFence)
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
        public readonly List<KlamathWallStyle> Styles = new();
        public readonly List<double> WindowCenters = new();
        public readonly List<KlamathWallOpening> Openings = new();
        public double Perp => Weight > 0 ? PerpSum / Weight : 0;

        public void Add(WallSegment seg, KlamathWallStyle style, bool isWin, string key)
        {
            double len = Math.Max(0.25, seg.To - seg.From);
            PerpSum += seg.Perp * len;
            Weight += len;
            From = Keys.Count == 0 ? seg.From : Math.Min(From, seg.From);
            To = Keys.Count == 0 ? seg.To : Math.Max(To, seg.To);
            Keys.Add(key);
            Styles.Add(style);
            if (isWin) WindowCenters.Add((seg.From + seg.To) * 0.5);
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
        var rawSegs = new List<(WallSegment Seg, KlamathWallStyle Style, bool IsWin, string Key)>();
        var explicitCorners = new List<(GroundPoint Pos, KlamathWallStyle Style, string Key)>();
        var cinderColumns = new List<(GroundPoint Pos, string Key)>();
        var doorOrLintelBridges = new List<GroundPoint>();

        foreach (PreviewObject obj in objects)
        {
            if (obj.Hidden) continue;
            if (obj.Kind == PreviewKind.Door)
            {
                doorOrLintelBridges.Add(obj.Position);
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

            // Overhead lintels are recorded as covered (hiding provisional boxes) AND as doorway bridge anchors,
            // but NEVER projected through WallFootprint (their top pixels project 2-4m off-floor!).
            if (IsOverheadLintelArt(stripped))
            {
                doorOrLintelBridges.Add(obj.Position);
                continue;
            }

            KlamathWallStyle style = ClassifyWallArt(stripped);
            if (style == KlamathWallStyle.Ignore) continue;

            if (style == KlamathWallStyle.CinderColumn)
            {
                cinderColumns.Add((obj.Position, obj.Source.Key));
                continue;
            }
            if (style == KlamathWallStyle.DarkCorner)
            {
                explicitCorners.Add((obj.Position, style, obj.Source.Key));
                continue;
            }

            WallSegment[] segs = footprintResolver(obj);
            if (segs.Length == 0)
            {
                segs = new[] { new WallSegment(WallAxis.X, new GroundPoint(obj.Position.X - 0.55, obj.Position.Z), new GroundPoint(obj.Position.X + 0.55, obj.Position.Z)) };
            }

            bool isWin = IsWindowArt(stripped);
            foreach (WallSegment s in segs)
            {
                if (s.To - s.From < 0.20) continue;
                // Proximity guard: reject hallucinated off-floor projections that drifted >1.25m from their own hex!
                GroundPoint mid = new((s.A.X + s.B.X) * 0.5, (s.A.Z + s.B.Z) * 0.5);
                double dx = mid.X - obj.Position.X, dz = mid.Z - obj.Position.Z;
                if (Math.Sqrt(dx * dx + dz * dz) > MaxSegmentHexOffset) continue;
                rawSegs.Add((s, style, isWin, obj.Source.Key));
            }
        }

        // 1. Chain collinear wall segments per (Axis, StructuralDomain)
        var chains = new List<Chain>();
        foreach (var group in rawSegs.GroupBy(r => (r.Seg.Axis, Domain: StructuralDomain(r.Style))))
        {
            var ordered = group.OrderBy(r => r.Seg.Perp).ThenBy(r => r.Seg.From).ToList();
            var groupChains = new List<Chain>();
            foreach (var item in ordered)
            {
                Chain? best = null;
                double bestDist = double.MaxValue;
                foreach (Chain ch in groupChains)
                {
                    double dp = Math.Abs(ch.Perp - item.Seg.Perp);
                    if (dp > ChainPerpTolerance) continue;
                    double gap = item.Seg.From > ch.To ? item.Seg.From - ch.To
                        : ch.From > item.Seg.To ? ch.From - item.Seg.To : 0.0;
                    if (gap <= ChainGapTolerance && dp < bestDist)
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
                best.Add(item.Seg, item.Style, item.IsWin, item.Key);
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
                        if (Math.Abs(a.Perp - b.Perp) > ChainPerpTolerance) continue;
                        double gap = a.From > b.To ? a.From - b.To : b.From > a.To ? b.From - a.To : 0.0;
                        if (gap > ChainGapTolerance) continue;
                        a.PerpSum += b.PerpSum; a.Weight += b.Weight;
                        a.From = Math.Min(a.From, b.From); a.To = Math.Max(a.To, b.To);
                        a.Keys.AddRange(b.Keys); a.Styles.AddRange(b.Styles); a.WindowCenters.AddRange(b.WindowCenters);
                        groupChains.RemoveAt(j);
                        merged = true;
                    }
                }
            } while (merged);
            chains.AddRange(groupChains);
        }

        // 1.5. Bridge collinear building chains separated by a Door or skipped overhead Lintel (1.0..2.65m doorway gap)!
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
                    if (Math.Abs(a.Perp - b.Perp) > 0.44) continue;
                    double gapStart, gapEnd;
                    if (a.To < b.From) { gapStart = a.To; gapEnd = b.From; }
                    else if (b.To < a.From) { gapStart = b.To; gapEnd = a.From; }
                    else continue;
                    double gap = gapEnd - gapStart;
                    if (gap > 2.65) continue;

                    double midPerp = 0.5 * (a.Perp + b.Perp);
                    bool hasBridge = false;
                    foreach (GroundPoint bp in doorOrLintelBridges)
                    {
                        double bAlong = a.Axis == WallAxis.X ? bp.X : bp.Z;
                        double bPerp = a.Axis == WallAxis.X ? bp.Z : bp.X;
                        if (Math.Abs(bPerp - midPerp) <= 1.25 && bAlong >= gapStart - 0.85 && bAlong <= gapEnd + 0.85)
                        {
                            hasBridge = true;
                            break;
                        }
                    }
                    if (!hasBridge) continue;

                    a.PerpSum += b.PerpSum; a.Weight += b.Weight;
                    a.From = Math.Min(a.From, b.From); a.To = Math.Max(a.To, b.To);
                    a.Keys.AddRange(b.Keys); a.Styles.AddRange(b.Styles); a.WindowCenters.AddRange(b.WindowCenters);
                    chains.RemoveAt(j);
                    bridged = true;
                }
            }
        } while (bridged);

        // 2. Match every Door to its parent chain BEFORE snapping/trimming so we never trim past a door!
        var doorPlacements = new List<KlamathDoorPlacement>();
        var doorsByChain = new Dictionary<Chain, List<KlamathDoorPlacement>>();

        foreach (PreviewObject obj in objects)
        {
            if (obj.Hidden || obj.Kind != PreviewKind.Door) continue;
            string dArt = doorArtName(obj);
            bool isGate = dArt.StartsWith("gate", StringComparison.OrdinalIgnoreCase);

            // Detect door sprite axis first as strong tie-breaker when a door sits near a corner!
            WallSegment[] dSegs = footprintResolver(obj);
            WallAxis? spriteAxis = dSegs.Length > 0 ? dSegs[0].Axis : GuessDoorAxisFromArt(dArt);

            Chain? matchedChain = null;
            double bestScore = double.MaxValue;
            foreach (Chain ch in chains)
            {
                if (isGate != (ch.Domain == 3)) continue;
                if (ch.Domain == 2) continue; // doors don't sit on collapsed ruin chains
                double along = ch.Axis == WallAxis.X ? obj.Position.X : obj.Position.Z;
                double perp = ch.Axis == WallAxis.X ? obj.Position.Z : obj.Position.X;
                double dp = Math.Abs(perp - ch.Perp);
                if (dp > 1.25) continue;
                double da = along < ch.From ? ch.From - along : along > ch.To ? along - ch.To : 0.0;
                if (da > 1.25) continue;
                double axisPenalty = (spriteAxis.HasValue && spriteAxis.Value != ch.Axis) ? 0.85 : 0.0;
                double score = dp + da * 0.85 + axisPenalty;
                if (score < bestScore) { bestScore = score; matchedChain = ch; }
            }

            WallAxis axis = matchedChain?.Axis ?? spriteAxis ?? WallAxis.X;
            GroundPoint center;
            if (matchedChain != null)
            {
                double along = axis == WallAxis.X ? obj.Position.X : obj.Position.Z;
                // Ensure chain spans across the door opening cleanly
                matchedChain.From = Math.Min(matchedChain.From, along - DoorOpeningWidth * 0.52);
                matchedChain.To = Math.Max(matchedChain.To, along + DoorOpeningWidth * 0.52);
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

        bool PointUnderRoof(GroundPoint pt)
        {
            if (roofClusters == null || roofClusters.Count == 0) return false;
            foreach (KlamathRoofCluster rc in roofClusters)
                if (rc.ContainsPoint(pt, origin, margin: 0.20)) return true;
            return false;
        }

        bool HasCornerAnchorNear(GroundPoint pt, double radius)
        {
            double r2 = radius * radius;
            foreach (var (pos, _, _) in explicitCorners)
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

        // 3a. Pass 1 (x2 iterations): Extend corner gaps (up to 1.05m always, or up to 1.80m when a corner pilaster,
        // doorway/lintel, or building roof confirms the corner) so L/T corners close 100% watertight on BOTH axes!
        var buildingChains = chains.Where(c => c.Domain is 0 or 1).ToList();
        for (int iter = 0; iter < 2; iter++)
        {
            foreach (Chain ch in buildingChains)
            {
                foreach (Chain other in buildingChains)
                {
                    if (other.Axis == ch.Axis || other.Domain != ch.Domain) continue;
                    if (ch.Perp < other.From - 1.80 || ch.Perp > other.To + 1.80) continue;
                    double target = other.Perp;
                    GroundPoint cornerPt = ch.Axis == WallAxis.X ? new GroundPoint(target, ch.Perp) : new GroundPoint(ch.Perp, target);

                    if (ch.From > target)
                    {
                        double gap = ch.From - target;
                        if (gap <= 1.80 && !HasPerpCrossingIn(ch, target + 0.25, ch.From - 0.15, buildingChains))
                        {
                            double midA = 0.5 * (target + ch.From);
                            GroundPoint pNeg = ch.Axis == WallAxis.X ? new GroundPoint(midA, ch.Perp - 0.85) : new GroundPoint(ch.Perp - 0.85, midA);
                            GroundPoint pPos = ch.Axis == WallAxis.X ? new GroundPoint(midA, ch.Perp + 0.85) : new GroundPoint(ch.Perp + 0.85, midA);
                            if (gap <= 1.05 || HasCornerAnchorNear(cornerPt, 1.65) || PointUnderRoof(pNeg) || PointUnderRoof(pPos))
                                ch.From = target;
                        }
                    }
                    if (ch.To < target)
                    {
                        double gap = target - ch.To;
                        if (gap <= 1.80 && !HasPerpCrossingIn(ch, ch.To + 0.15, target - 0.25, buildingChains))
                        {
                            double midA = 0.5 * (ch.To + target);
                            GroundPoint pNeg = ch.Axis == WallAxis.X ? new GroundPoint(midA, ch.Perp - 0.85) : new GroundPoint(ch.Perp - 0.85, midA);
                            GroundPoint pPos = ch.Axis == WallAxis.X ? new GroundPoint(midA, ch.Perp + 0.85) : new GroundPoint(ch.Perp + 0.85, midA);
                            if (gap <= 1.05 || HasCornerAnchorNear(cornerPt, 1.65) || PointUnderRoof(pNeg) || PointUnderRoof(pPos))
                                ch.To = target;
                        }
                    }
                }
            }
        }

        // 3b. Pass 2: Trim stray corner overhangs (<= 1.15m tails sticking outside an L-corner with no doors and no perpendicular wall).
        foreach (Chain ch in buildingChains)
        {
            double minProtected = double.MaxValue, maxProtected = double.MinValue;
            if (doorsByChain.TryGetValue(ch, out var cDoors))
            {
                foreach (var d in cDoors)
                {
                    double a = ch.Axis == WallAxis.X ? d.Center.X : d.Center.Z;
                    minProtected = Math.Min(minProtected, a - 0.72);
                    maxProtected = Math.Max(maxProtected, a + 0.72);
                }
            }

            foreach (Chain other in buildingChains)
            {
                if (other.Axis == ch.Axis || other.Domain != ch.Domain) continue;
                if (ch.Perp < other.From - 0.65 || ch.Perp > other.To + 0.65) continue;
                double target = other.Perp;
                if (ch.From < target && target - ch.From <= 1.15 && target <= minProtected && !HasPerpCrossingIn(ch, ch.From - 0.45, target - 0.25, buildingChains))
                    ch.From = target;
                if (ch.To > target && ch.To - target <= 1.15 && target >= maxProtected && !HasPerpCrossingIn(ch, target + 0.25, ch.To + 0.45, buildingChains))
                    ch.To = target;
            }
        }

        // 4. Determine dual-sided exterior/interior styles for every continuous building wall run + emit watertight corners!
        var runs = new List<KlamathWallRun>();
        var corners = new List<KlamathCornerJoint>();
        var pieces = new List<KlamathWallPiece>();
        int seedCounter = 1;

        // First classify each building chain's dual-sided face styles
        var chainMeta = new Dictionary<Chain, (KlamathWallStyle Neg, KlamathWallStyle Pos, bool IsInterior, double Height, double Thick)>();
        foreach (Chain ch in buildingChains)
        {
            if (ch.To - ch.From < 0.35) continue;
            if (ch.Domain == 1)
            {
                // Shack chain: single cohesive shack material across whole wall
                KlamathWallStyle dom = DominantStyle(ch.Styles, KlamathWallStyle.ShackCorrugated);
                chainMeta[ch] = (dom, dom, false, ShackWallHeight, ShackWallThickness);
                continue;
            }

            // Urban chain: sample multiple points on -Perp and +Perp sides (0.95m off wall) against roof clusters
            int samples = Math.Max(2, Math.Min(7, (int)Math.Ceiling((ch.To - ch.From) / 2.2)));
            int negHits = 0, posHits = 0;
            for (int i = 0; i < samples; i++)
            {
                double t = (i + 0.5) / samples;
                double along = ch.From + (ch.To - ch.From) * t;
                GroundPoint pNeg = ch.Axis == WallAxis.X ? new GroundPoint(along, ch.Perp - 0.95) : new GroundPoint(ch.Perp - 0.95, along);
                GroundPoint pPos = ch.Axis == WallAxis.X ? new GroundPoint(along, ch.Perp + 0.95) : new GroundPoint(ch.Perp + 0.95, along);
                if (PointUnderRoof(pNeg)) negHits++;
                if (PointUnderRoof(pPos)) posHits++;
            }

            bool negInside = negHits * 2 >= samples;
            bool posInside = posHits * 2 >= samples;
            bool hasRedBrick = ch.Styles.Contains(KlamathWallStyle.RedBrick);
            bool mostlyPlaster = ch.Styles.Count(s => s == KlamathWallStyle.InteriorPlaster) > ch.Styles.Count / 2;

            KlamathWallStyle extStyle = hasRedBrick ? KlamathWallStyle.RedBrick : KlamathWallStyle.DarkArtDeco;
            KlamathWallStyle negStyle, posStyle;
            bool isInterior;

            if (negInside && posInside)
            {
                // True interior room divider: uniform dirty grey plaster on BOTH sides!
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
            else
            {
                // Standalone exterior wall (or roofClusters omitted in unit test)
                KlamathWallStyle fallback = hasRedBrick ? KlamathWallStyle.RedBrick : (mostlyPlaster ? KlamathWallStyle.InteriorPlaster : KlamathWallStyle.DarkArtDeco);
                negStyle = fallback;
                posStyle = fallback;
                isInterior = fallback == KlamathWallStyle.InteriorPlaster;
            }

            double h = isInterior ? InteriorWallHeight : ExteriorWallHeight;
            double thick = isInterior ? InteriorWallThickness : UrbanWallThickness;
            chainMeta[ch] = (negStyle, posStyle, isInterior, h, thick);
        }

        // Build openings (doors + deduplicated narrow vertical windows) and emit continuous KlamathWallRuns
        var doorIndexByKey = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < doorPlacements.Count; i++)
            doorIndexByKey[doorPlacements[i].SourceKey] = i;

        foreach (Chain ch in buildingChains)
        {
            if (!chainMeta.TryGetValue(ch, out var meta)) continue;
            var openings = new List<KlamathWallOpening>();

            if (doorsByChain.TryGetValue(ch, out var cDoors))
            {
                foreach (var d in cDoors)
                {
                    double rawAlong = ch.Axis == WallAxis.X ? d.Center.X : d.Center.Z;
                    double minAlong = ch.From + DoorOpeningWidth * 0.5 + 0.08;
                    double maxAlong = ch.To - DoorOpeningWidth * 0.5 - 0.08;
                    double along = minAlong < maxAlong ? Math.Clamp(rawAlong, minAlong, maxAlong) : (ch.From + ch.To) * 0.5;
                    openings.Add(new KlamathWallOpening(KlamathOpeningKind.Door, along, DoorOpeningWidth, 0.0, DoorOpeningHeight));

                    // Keep the 3D door leaf 100% locked to the exact carved wall opening center!
                    if (doorIndexByKey.TryGetValue(d.SourceKey, out int di))
                    {
                        GroundPoint syncedCenter = ch.Axis == WallAxis.X ? new GroundPoint(along, ch.Perp) : new GroundPoint(ch.Perp, along);
                        doorPlacements[di] = doorPlacements[di] with { Center = syncedCenter, Axis = ch.Axis };
                    }
                }
            }

            // Add narrow vertical FO2 windows ONLY on exterior walls (never inside solid room dividers!)
            // and never overlapping a door or within 0.65m of a wall corner!
            if (!meta.IsInterior)
            {
                foreach (double wc in ch.WindowCenters.OrderBy(v => v))
                {
                    if (wc < ch.From + 0.58 || wc > ch.To - 0.58) continue;
                    bool overlapsExisting = openings.Any(o => Math.Abs(o.CenterAlong - wc) < (o.Width * 0.5 + NarrowWindowWidth * 0.5 + 0.36));
                    if (overlapsExisting) continue;
                    openings.Add(new KlamathWallOpening(KlamathOpeningKind.Window, wc, NarrowWindowWidth, NarrowWindowBottomY, NarrowWindowTopY));
                }
            }

            openings.Sort((a, b) => a.CenterAlong.CompareTo(b.CenterAlong));
            runs.Add(new KlamathWallRun(
                ch.Axis,
                ch.Perp,
                ch.From,
                ch.To,
                meta.Neg,
                meta.Pos,
                meta.Height,
                meta.Thick,
                meta.IsInterior,
                openings.ToArray(),
                ch.Keys.Distinct().ToArray()));
        }

        // 5. Emit watertight Corner Joints at EVERY intersection between perpendicular X and Z wall runs!
        var seenCorners = new List<GroundPoint>();
        bool HasCornerNear(GroundPoint p, double rad) => seenCorners.Any(c => Math.Abs(c.X - p.X) < rad && Math.Abs(c.Z - p.Z) < rad);

        var xRuns = runs.Where(r => r.Axis == WallAxis.X).ToList();
        var zRuns = runs.Where(r => r.Axis == WallAxis.Z).ToList();
        foreach (KlamathWallRun xr in xRuns)
        {
            foreach (KlamathWallRun zr in zRuns)
            {
                // Do their spans meet or cross?
                if (zr.Perp < xr.From - 0.45 || zr.Perp > xr.To + 0.45) continue;
                if (xr.Perp < zr.From - 0.45 || xr.Perp > zr.To + 0.45) continue;

                var pt = new GroundPoint(zr.Perp, xr.Perp);
                if (HasCornerNear(pt, 0.45)) continue;
                seenCorners.Add(pt);

                bool bothExterior = !xr.IsInteriorDivider && !zr.IsInteriorDivider;
                bool bothInterior = xr.IsInteriorDivider && zr.IsInteriorDivider;
                // An interior room divider T-junctioning into the middle of an exterior wall already embeds cleanly inside
                // the exterior wall's thickness — never protrude an exterior corner pilaster out of the street facade!
                if (!bothExterior && !bothInterior) continue;

                bool isShack = xr.PosFaceStyle is KlamathWallStyle.ShackCorrugated or KlamathWallStyle.ShackMetal or KlamathWallStyle.Cinderblock
                    || zr.PosFaceStyle is KlamathWallStyle.ShackCorrugated or KlamathWallStyle.ShackMetal or KlamathWallStyle.Cinderblock;
                bool isBrick = xr.PosFaceStyle == KlamathWallStyle.RedBrick || xr.NegFaceStyle == KlamathWallStyle.RedBrick
                    || zr.PosFaceStyle == KlamathWallStyle.RedBrick || zr.NegFaceStyle == KlamathWallStyle.RedBrick;

                KlamathWallStyle cStyle = isShack
                    ? (xr.PosFaceStyle is KlamathWallStyle.ShackCorrugated or KlamathWallStyle.ShackMetal ? xr.PosFaceStyle : zr.PosFaceStyle)
                    : bothInterior ? KlamathWallStyle.InteriorPlaster
                    : isBrick ? KlamathWallStyle.RedBrick
                    : KlamathWallStyle.DarkArtDeco;

                double h = bothInterior
                    ? Math.Max(xr.Height, zr.Height) + 0.004
                    : Math.Max(xr.Height, zr.Height) + (isShack ? 0.01 : isBrick ? 0.006 : 0.04);
                double sz = bothInterior
                    ? Math.Max(xr.Thickness, zr.Thickness) + 0.008
                    : Math.Max(xr.Thickness, zr.Thickness) + (isShack ? 0.04 : isBrick ? 0.02 : 0.12);
                corners.Add(new KlamathCornerJoint(pt, cStyle, sz, h, IsExteriorArtDecoCorner: bothExterior && !isShack && !isBrick));
            }
        }

        // Also add any explicit necrn* Art-Deco corner ONLY if no X/Z corner is already within 1.85m AND it borders a wall run
        foreach (var (pos, style, _) in explicitCorners)
        {
            if (HasCornerNear(pos, 1.85)) continue;
            bool touchesWall = runs.Any(r =>
            {
                double along = r.Axis == WallAxis.X ? pos.X : pos.Z;
                double perp = r.Axis == WallAxis.X ? pos.Z : pos.X;
                return Math.Abs(perp - r.Perp) <= 0.95 && along >= r.From - 0.95 && along <= r.To + 0.95;
            });
            if (!touchesWall) continue;
            seenCorners.Add(pos);
            corners.Add(new KlamathCornerJoint(pos, KlamathWallStyle.DarkArtDeco, UrbanWallThickness + 0.14, ExteriorWallHeight + 0.04, IsExteriorArtDecoCorner: true));
        }

        // 6. Emit Cinderblock columns, Collapsed Exterior Ruins (nec129..140), and Corral Fences (fen*)
        foreach (var (pos, key) in cinderColumns)
            pieces.Add(new KlamathWallPiece(KlamathWallStyle.CinderColumn, KlamathWallPieceKind.CinderColumn, WallAxis.X, pos, 0.54, ShackWallHeight + 0.12, 0.54, seedCounter++, new[] { key }));

        foreach (Chain ch in chains.Where(c => c.Domain == 2))
        {
            double len = ch.To - ch.From;
            if (len < 0.45) continue;
            // Skip any stray ruin fragment that accidentally falls inside an intact building roof
            GroundPoint mid = ch.Axis == WallAxis.X ? new GroundPoint((ch.From + ch.To) * 0.5, ch.Perp) : new GroundPoint(ch.Perp, (ch.From + ch.To) * 0.5);
            if (PointUnderRoof(mid)) continue;
            int cnt = Math.Max(1, (int)Math.Round(len / 3.8));
            double step = len / cnt;
            string[] keys = ch.Keys.Distinct().ToArray();
            for (int k = 0; k < cnt; k++)
            {
                double m = ch.From + (k + 0.5) * step;
                GroundPoint pt = ch.Axis == WallAxis.X ? new GroundPoint(m, ch.Perp) : new GroundPoint(ch.Perp, m);
                pieces.Add(new KlamathWallPiece(KlamathWallStyle.DarkRuin, KlamathWallPieceKind.Ruin, ch.Axis, pt, step, RuinWallHeight, 0.65, seedCounter++, keys));
            }
        }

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

        return new KlamathWallPlan(runs.ToArray(), corners.ToArray(), pieces.ToArray(), doorPlacements.ToArray(), covered);
    }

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
