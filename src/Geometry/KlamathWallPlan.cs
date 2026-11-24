using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Geometry;

/// <summary>Architectural wall material/kit family in Klamath Downtown (Map 9).</summary>
public enum KlamathWallStyle : byte
{
    Ignore = 0,
    DarkArtDeco = 1,       // nec001..049, nec094..154: dark brushed metal/concrete exterior
    DarkWindow = 2,        // nec144..151, nec072, nec085: barred vertical window wall
    InteriorPlaster = 3,   // nec073..093, inside*: dirty grey plaster interior divider
    DarkRuin = 4,          // nec070/088/090/108/129..140/161..171, cath*: collapsed concrete w/ rebar
    RedBrick = 5,          // nec050..071, nec155..160: Buckner House dark red brick
    ShackCorrugated = 6,   // jas*, jbs*, jcs*, jad*, jcd*, jaw*, jcw*: rusted corrugated tin
    ShackMetal = 7,        // jds*, cni*, cnx*, jdd*: scrap riveted metal (Vic's Shack)
    Cinderblock = 8,       // gizw*: stacked concrete cinderblock wall
    CinderColumn = 9,      // corn*: stacked cinderblock corner post
    DarkCorner = 10,       // necrn*: Art-Deco square corner pilaster
    CorralFence = 11       // fen*: rustic wooden Brahmin corral fence
}

public enum KlamathWallPieceKind : byte
{
    Straight = 0,
    Window = 1,
    Doorway = 2,
    Corner = 3,
    FenceRail = 4,
    FencePost = 5
}

/// <summary>Single modular 3D wall/fence piece placed along world X or Z in Klamath Downtown.</summary>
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

/// <summary>Snapped 3D door leaf alignment derived from its surrounding wall run and Fallout 2 art.</summary>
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
    KlamathWallPiece[] Pieces,
    KlamathDoorPlacement[] Doors,
    HashSet<string> CoveredWallKeys);

/// <summary>
/// Pure .NET modular wall &amp; fence planner for Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9).
/// Projects original Fallout 2 wall sprites onto world X/Z runs via <see cref="WallFootprint"/>,
/// classifies every <c>nec*</c>/<c>jas*</c>/<c>jds*</c>/<c>fen*</c> art family, carves doorway
/// openings around every <see cref="PreviewKind.Door"/>, and emits clean metric wall modules.
/// </summary>
public static class KlamathWallBuilder
{
    public const double ExteriorWallHeight = 2.62;
    public const double InteriorWallHeight = 2.48;
    public const double RuinWallHeight = 2.42;
    public const double FenceHeight = 1.15;
    public const double WallThickness = 0.34;
    public const double DoorOpeningWidth = 1.32;
    public const double ChainPerpTolerance = 0.48;
    public const double ChainGapTolerance = 0.96;

    private static readonly HashSet<int> RuinNecNumbers = new()
    {
        129, 130, 131, 132, 137, 138, 139, 140, 161, 168, 169, 170, 171
    };

    private static readonly HashSet<int> WindowNecNumbers = new()
    {
        72, 85, 144, 145, 146, 147, 148, 149, 150, 151
    };

    public static KlamathWallStyle ClassifyWallArt(string artName)
    {
        if (string.IsNullOrWhiteSpace(artName)) return KlamathWallStyle.Ignore;
        string s = artName.Trim().ToLowerInvariant();
        if (s.EndsWith(".frm", StringComparison.Ordinal)) s = s[..^4];
        if (s == "block" || s.StartsWith("block", StringComparison.Ordinal)) return KlamathWallStyle.Ignore;
        if (s.StartsWith("fen", StringComparison.Ordinal)) return KlamathWallStyle.CorralFence;
        if (s.StartsWith("necrn", StringComparison.Ordinal)) return KlamathWallStyle.DarkCorner;
        if (s.StartsWith("corn", StringComparison.Ordinal)) return KlamathWallStyle.CinderColumn;
        if (s.StartsWith("gizw", StringComparison.Ordinal)) return KlamathWallStyle.Cinderblock;
        if (s.StartsWith("cath", StringComparison.Ordinal)) return KlamathWallStyle.DarkRuin;
        if (s.StartsWith("inside", StringComparison.Ordinal)) return KlamathWallStyle.InteriorPlaster;
        if (s.StartsWith("dorfrm", StringComparison.Ordinal)) return KlamathWallStyle.DarkArtDeco;
        if (s.StartsWith("jas", StringComparison.Ordinal) || s.StartsWith("jbs", StringComparison.Ordinal)
            || s.StartsWith("jcs", StringComparison.Ordinal) || s.StartsWith("jad", StringComparison.Ordinal)
            || s.StartsWith("jcd", StringComparison.Ordinal) || s.StartsWith("jaw", StringComparison.Ordinal)
            || s.StartsWith("jcw", StringComparison.Ordinal))
            return KlamathWallStyle.ShackCorrugated;
        if (s.StartsWith("jds", StringComparison.Ordinal) || s.StartsWith("cni", StringComparison.Ordinal)
            || s.StartsWith("cnx", StringComparison.Ordinal) || s.StartsWith("jdd", StringComparison.Ordinal))
            return KlamathWallStyle.ShackMetal;

        if (s.StartsWith("nec", StringComparison.Ordinal))
        {
            int num = ParseLeadingDigits(s.AsSpan(3));
            if ((num >= 50 && num <= 71 && num != 70) || (num >= 155 && num <= 160))
                return KlamathWallStyle.RedBrick;
            if (RuinNecNumbers.Contains(num))
                return KlamathWallStyle.DarkRuin;
            if (WindowNecNumbers.Contains(num))
                return KlamathWallStyle.DarkWindow;
            if (num >= 73 && num <= 93)
                return KlamathWallStyle.InteriorPlaster;
            return KlamathWallStyle.DarkArtDeco;
        }
        return KlamathWallStyle.DarkArtDeco;
    }

    public static bool IsWindowArt(string artName)
    {
        if (string.IsNullOrWhiteSpace(artName)) return false;
        string s = artName.Trim().ToLowerInvariant();
        if (s.StartsWith("jcw", StringComparison.Ordinal) || s.StartsWith("jaw", StringComparison.Ordinal)) return true;
        return ClassifyWallArt(artName) == KlamathWallStyle.DarkWindow;
    }

    public static bool IsDoorwayArt(string artName)
    {
        if (string.IsNullOrWhiteSpace(artName)) return false;
        string s = artName.Trim().ToLowerInvariant();
        return s.StartsWith("jdd", StringComparison.Ordinal) || s.StartsWith("jcd", StringComparison.Ordinal)
            || s.StartsWith("jad", StringComparison.Ordinal) || s.StartsWith("dorfrm", StringComparison.Ordinal);
    }

    private static int ParseLeadingDigits(ReadOnlySpan<char> span)
    {
        int val = 0;
        for (int i = 0; i < span.Length && char.IsDigit(span[i]); i++)
            val = val * 10 + (span[i] - '0');
        return val;
    }

    private static KlamathWallStyle BaseChainStyle(KlamathWallStyle style) => style switch
    {
        KlamathWallStyle.DarkWindow => KlamathWallStyle.DarkArtDeco,
        KlamathWallStyle.RedBrick => KlamathWallStyle.DarkArtDeco, // chain Buckner brick + trim continuously, then promote brick spans
        _ => style
    };

    private sealed class Chain
    {
        public WallAxis Axis;
        public KlamathWallStyle Style;
        public double PerpSum;
        public double Weight;
        public double From;
        public double To;
        public readonly List<string> Keys = new();
        public readonly List<(double From, double To, KlamathWallStyle Style, bool IsWindow, bool IsDoorway)> Spans = new();
        public double Perp => Weight > 0 ? PerpSum / Weight : 0;

        public void Add(WallSegment seg, KlamathWallStyle style, bool isWin, bool isDoorway, string key)
        {
            double len = Math.Max(0.25, seg.To - seg.From);
            PerpSum += seg.Perp * len;
            Weight += len;
            From = Keys.Count == 0 ? seg.From : Math.Min(From, seg.From);
            To = Keys.Count == 0 ? seg.To : Math.Max(To, seg.To);
            Keys.Add(key);
            Spans.Add((seg.From, seg.To, style, isWin, isDoorway));
        }
    }

    public static KlamathWallPlan Build(
        IReadOnlyList<PreviewObject> objects,
        Func<PreviewObject, string> wallArtName,
        Func<PreviewObject, string> doorArtName,
        Func<PreviewObject, WallSegment[]> footprintResolver)
    {
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var pieces = new List<KlamathWallPiece>();
        var rawSegs = new List<(WallSegment Seg, KlamathWallStyle Style, bool IsWin, bool IsDoorway, string Key)>();
        var pillarObjects = new List<(PreviewObject Obj, KlamathWallStyle Style)>();

        foreach (PreviewObject obj in objects)
        {
            if (obj.Hidden || obj.Kind != PreviewKind.Wall) continue;
            string art = wallArtName(obj);
            KlamathWallStyle style = ClassifyWallArt(art);
            if (style == KlamathWallStyle.Ignore) continue;
            covered.Add(obj.Source.Key);

            if (style is KlamathWallStyle.DarkCorner or KlamathWallStyle.CinderColumn)
            {
                pillarObjects.Add((obj, style));
                // Also extract any wall footprint segments so corners connect cleanly
                WallSegment[] cSegs = footprintResolver(obj);
                foreach (WallSegment s in cSegs)
                    if (s.To - s.From >= 0.45)
                        rawSegs.Add((s, style == KlamathWallStyle.CinderColumn ? KlamathWallStyle.Cinderblock : KlamathWallStyle.DarkArtDeco, false, false, obj.Source.Key));
                continue;
            }

            WallSegment[] segs = footprintResolver(obj);
            if (segs.Length == 0)
            {
                // Fallback synthetic segment along X when sprite data is absent
                segs = new[] { new WallSegment(WallAxis.X, new GroundPoint(obj.Position.X - 0.55, obj.Position.Z), new GroundPoint(obj.Position.X + 0.55, obj.Position.Z)) };
            }
            bool isWin = IsWindowArt(art);
            bool isDoorway = IsDoorwayArt(art);
            foreach (WallSegment s in segs)
            {
                if (s.To - s.From < 0.15) continue;
                rawSegs.Add((s, style, isWin, isDoorway, obj.Source.Key));
            }
        }

        // Chain collinear wall segments by (Axis, BaseChainStyle)
        var chains = new List<Chain>();
        foreach (var group in rawSegs.GroupBy(r => (r.Seg.Axis, Base: BaseChainStyle(r.Style))))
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
                    best = new Chain { Axis = group.Key.Axis, Style = group.Key.Base };
                    groupChains.Add(best);
                }
                best.Add(item.Seg, item.Style, item.IsWin, item.IsDoorway, item.Key);
            }
            // Merge any chains that overlapped after perp drift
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
                        a.Keys.AddRange(b.Keys); a.Spans.AddRange(b.Spans);
                        groupChains.RemoveAt(j);
                        merged = true;
                    }
                }
            } while (merged);
            chains.AddRange(groupChains);
        }

        // Promote exterior chains containing RedBrick (Buckner House) so solid brick facades stay cohesive
        foreach (Chain ch in chains)
        {
            if (ch.Style == KlamathWallStyle.DarkArtDeco && ch.Spans.Any(sp => sp.Style == KlamathWallStyle.RedBrick))
                ch.Style = KlamathWallStyle.RedBrick;
        }

        // Snap perpendicular T-joints & L-corners tightly within 0.72 m so buildings have watertight corners
        foreach (Chain ch in chains)
        {
            if (ch.Style == KlamathWallStyle.CorralFence) continue;
            foreach (Chain other in chains)
            {
                if (other.Axis == ch.Axis || other.Style == KlamathWallStyle.CorralFence) continue;
                if (ch.Perp < other.From - 0.85 || ch.Perp > other.To + 0.85) continue;
                if (Math.Abs(ch.From - other.Perp) <= 0.72) ch.From = other.Perp;
                if (Math.Abs(ch.To - other.Perp) <= 0.72) ch.To = other.Perp;
            }
        }

        // Match every Door to its nearest wall/fence chain and collect doorway cutouts per chain
        var doorCutouts = new Dictionary<Chain, List<(double CenterAlong, KlamathDoorPlacement Door)>>();
        var doorPlacements = new List<KlamathDoorPlacement>();

        foreach (PreviewObject obj in objects)
        {
            if (obj.Hidden || obj.Kind != PreviewKind.Door) continue;
            string dArt = doorArtName(obj);
            bool isGate = dArt.StartsWith("gate", StringComparison.OrdinalIgnoreCase);

            Chain? matchedChain = null;
            double bestScore = double.MaxValue;
            foreach (Chain ch in chains)
            {
                if (isGate != (ch.Style == KlamathWallStyle.CorralFence)) continue;
                double along = ch.Axis == WallAxis.X ? obj.Position.X : obj.Position.Z;
                double perp = ch.Axis == WallAxis.X ? obj.Position.Z : obj.Position.X;
                double dp = Math.Abs(perp - ch.Perp);
                if (dp > 1.25) continue;
                double da = along < ch.From ? ch.From - along : along > ch.To ? along - ch.To : 0.0;
                if (da > 1.05) continue;
                double score = dp + da * 0.75;
                if (score < bestScore) { bestScore = score; matchedChain = ch; }
            }

            WallAxis axis;
            GroundPoint center;
            if (matchedChain != null)
            {
                axis = matchedChain.Axis;
                double along = axis == WallAxis.X ? obj.Position.X : obj.Position.Z;
                center = axis == WallAxis.X ? new GroundPoint(along, matchedChain.Perp) : new GroundPoint(matchedChain.Perp, along);
            }
            else
            {
                // Fallback orientation from door sprite footprint or Fallout 2 naming heuristic
                WallSegment[] dSegs = footprintResolver(obj);
                axis = dSegs.Length > 0 ? dSegs[0].Axis : GuessDoorAxisFromArt(dArt);
                center = obj.Position;
            }

            var placement = new KlamathDoorPlacement(
                obj.Source.Key,
                obj.Source.Header.Tile,
                axis,
                center,
                isGate ? 1.42 : 1.26,
                isGate ? FenceHeight : 2.26,
                dArt,
                isGate);
            doorPlacements.Add(placement);

            if (matchedChain != null)
            {
                if (!doorCutouts.TryGetValue(matchedChain, out var list))
                    doorCutouts[matchedChain] = list = new List<(double, KlamathDoorPlacement)>();
                double along = matchedChain.Axis == WallAxis.X ? center.X : center.Z;
                list.Add((along, placement));
            }
        }

        // Emit modular 3D pieces for each chain, carving openings for doors
        int seedCounter = 1;
        foreach (Chain ch in chains)
        {
            double totalLen = ch.To - ch.From;
            if (totalLen < 0.25) continue;
            string[] keys = ch.Keys.Distinct().ToArray();

            // Fence chains -> wooden corral rails + posts
            if (ch.Style == KlamathWallStyle.CorralFence)
            {
                var cuts = doorCutouts.TryGetValue(ch, out var dc)
                    ? dc.Select(d => (d.CenterAlong - 0.72, d.CenterAlong + 0.72)).OrderBy(c => c.Item1).ToList()
                    : new List<(double, double)>();
                foreach (var (s0, s1) in SubtractIntervals(ch.From, ch.To, cuts))
                {
                    double len = s1 - s0;
                    if (len < 0.30) continue;
                    int segs = Math.Max(1, (int)Math.Round(len / 2.25));
                    double step = len / segs;
                    for (int k = 0; k < segs; k++)
                    {
                        double a = s0 + k * step;
                        double b = a + step;
                        double mid = (a + b) * 0.5;
                        GroundPoint pt = ch.Axis == WallAxis.X ? new GroundPoint(mid, ch.Perp) : new GroundPoint(ch.Perp, mid);
                        pieces.Add(new KlamathWallPiece(ch.Style, KlamathWallPieceKind.FenceRail, ch.Axis, pt, step, FenceHeight, 0.14, seedCounter++, keys));
                    }
                    // End posts
                    for (int endIdx = 0; endIdx <= segs; endIdx++)
                    {
                        double pos = s0 + endIdx * step;
                        GroundPoint pt = ch.Axis == WallAxis.X ? new GroundPoint(pos, ch.Perp) : new GroundPoint(ch.Perp, pos);
                        pieces.Add(new KlamathWallPiece(ch.Style, KlamathWallPieceKind.FencePost, ch.Axis, pt, 0.18, FenceHeight + 0.10, 0.18, seedCounter++, keys));
                    }
                }
                continue;
            }

            double wallH = ch.Style switch
            {
                KlamathWallStyle.InteriorPlaster => InteriorWallHeight,
                KlamathWallStyle.DarkRuin => RuinWallHeight,
                _ => ExteriorWallHeight
            };

            var doorIntervals = new List<(double From, double To)>();
            if (doorCutouts.TryGetValue(ch, out var doorsOnChain))
            {
                foreach (var (dAlong, _) in doorsOnChain)
                {
                    double halfOpen = Math.Min(DoorOpeningWidth * 0.5, 0.78);
                    double d0 = Math.Max(ch.From, dAlong - halfOpen);
                    double d1 = Math.Min(ch.To, dAlong + halfOpen);
                    double dLen = Math.Max(1.30, d1 - d0);
                    double dMid = dAlong;
                    doorIntervals.Add((dMid - dLen * 0.5, dMid + dLen * 0.5));
                    GroundPoint pt = ch.Axis == WallAxis.X ? new GroundPoint(dMid, ch.Perp) : new GroundPoint(ch.Perp, dMid);
                    pieces.Add(new KlamathWallPiece(ch.Style, KlamathWallPieceKind.Doorway, ch.Axis, pt, dLen, wallH, WallThickness, seedCounter++, keys));
                }
            }

            // Subdivide remaining solid wall runs into crisp ~2.8m modular segments
            double targetMod = ch.Style == KlamathWallStyle.DarkRuin ? 3.8 : 2.85;
            foreach (var (s0, s1) in SubtractIntervals(ch.From, ch.To, doorIntervals))
            {
                double segLen = s1 - s0;
                if (segLen < 0.28) continue;
                int count = Math.Max(1, (int)Math.Round(segLen / targetMod));
                double step = segLen / count;
                for (int k = 0; k < count; k++)
                {
                    double a = s0 + k * step;
                    double b = a + step;
                    double mid = (a + b) * 0.5;
                    bool hasWin = ch.Spans.Any(sp => sp.IsWindow && sp.To > a + 0.35 && sp.From < b - 0.35);
                    KlamathWallPieceKind kind = hasWin ? KlamathWallPieceKind.Window : KlamathWallPieceKind.Straight;
                    // Short ruin fragments (<1.8m) render as clean dark wall half-segments instead of oversized FO3 ruin slabs
                    KlamathWallStyle pieceStyle = (ch.Style == KlamathWallStyle.DarkRuin && step < 1.80) ? KlamathWallStyle.DarkArtDeco : ch.Style;
                    GroundPoint pt = ch.Axis == WallAxis.X ? new GroundPoint(mid, ch.Perp) : new GroundPoint(ch.Perp, mid);
                    pieces.Add(new KlamathWallPiece(pieceStyle, kind, ch.Axis, pt, step, wallH, WallThickness, seedCounter++, keys));
                }
            }
        }

        // Emit explicit corner pilasters (`necrn*` Art-Deco dark pillars & `corn*` cinderblock columns)
        foreach (var (obj, style) in pillarObjects)
        {
            double h = style == KlamathWallStyle.CinderColumn ? ExteriorWallHeight + 0.08 : ExteriorWallHeight + 0.04;
            double w = style == KlamathWallStyle.CinderColumn ? 0.56 : 0.44;
            pieces.Add(new KlamathWallPiece(style, KlamathWallPieceKind.Corner, WallAxis.X, obj.Position, w, h, w, seedCounter++, new[] { obj.Source.Key }));
        }

        return new KlamathWallPlan(pieces.ToArray(), doorPlacements.ToArray(), covered);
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
        // Measured from kladwtwn.map FRM widths: narrow doors (21-30px) sit along SE/Z; wide doors (35-67px) sit along SW/X
        if (s.StartsWith("doorb06", StringComparison.Ordinal) || s.StartsWith("doorb08", StringComparison.Ordinal)
            || s.StartsWith("wdoor2", StringComparison.Ordinal) || s.StartsWith("wdoor5", StringComparison.Ordinal)
            || s.StartsWith("wdoor6", StringComparison.Ordinal) || s.StartsWith("door1", StringComparison.Ordinal))
            return WallAxis.Z;
        return WallAxis.X;
    }
}
