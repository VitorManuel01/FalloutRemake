using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Geometry;

public enum KlamathToxicWallStyle : byte
{
    Ignore = 0,
    CaveRock = 1,       // ca001..ca080: subterranean cave cliff walls (FO4 CaveRmWall01 PBR + WallCutout)
    MilitaryBunker = 2, // dv1000..dv1058, velvdr03/04: pre-war concrete/steel military bunker (FO4 HitSmRmWall01 PBR + WallCutout)
    MineCorrugated = 3  // MINEDOR1..4: Elev 0 alcove corrugated metal mine bulkhead (KlaWall_ShackCorrugated PBR + WallCutout)
}

public sealed record KlamathToxicDoorOpening(
    string SourceKey,
    string ArtName,
    int Tile,
    WallAxis Axis,
    GroundPoint Center,
    double Width,
    double Height);

public sealed record KlamathToxicWallRun(
    WallAxis Axis,
    double Perp,
    double From,
    double To,
    KlamathToxicWallStyle Style,
    double Height,
    double Thickness,
    KlamathToxicDoorOpening[] Openings,
    string[] SourceKeys)
{
    public double Length => To - From;
    public GroundPoint PointAt(double along) => Axis == WallAxis.X ? new GroundPoint(along, Perp) : new GroundPoint(Perp, along);
}

public sealed record KlamathToxicCornerJoint(
    GroundPoint Center,
    KlamathToxicWallStyle Style,
    double Size,
    double Height);

public sealed record KlamathToxicTerrainPlan(
    int Elevation,
    int TileCount,
    int PlayableTileCount,
    float[] Positions,
    float[] Normals,
    float[] Tangents,
    float[] Uvs,
    float[] VertexColors,
    int[] Indices,
    KlamathToxicWallRun[] WallRuns,
    KlamathToxicCornerJoint[] Corners,
    KlamathToxicDoorOpening[] Doors);

/// <summary>
/// Pure .NET 3D geometry &amp; multi-style wall planner for all 3 elevations of Klamath Toxic Caves
/// (<c>maps/klatoxcv.map</c>, Map 12):
/// <list type="bullet">
///   <item>2x2-subdivided seamless terrain mesh classifying rocky cave dirt (<c>cav*</c>), subterranean stone/brick
///   paving (<c>brick*</c>), pre-war bunker concrete tiles (<c>brn1000/1001</c>), recessed rusted floor grates
///   (<c>vtgst*</c>, <c>grt2001</c>), and dark outer bedrock surrounding the tunnels (<c>cav4009/4010</c>) while keeping
///   every playable floor cell strictly flat at <c>Y = 0</c>;</item>
///   <item>Continuous watertight dual-sided wall runs for <c>CaveRock</c> (<c>ca*</c>), <c>MilitaryBunker</c>
///   (<c>dv1*</c>, <c>velvdr*</c>), and <c>MineCorrugated</c> (<c>MINEDOR*</c>) with carved doorway openings and
///   watertight corner pilasters.</item>
/// </list>
/// </summary>
public static class KlamathToxicCavesBuilder
{
    private const int Subdiv = 2;

    public static KlamathToxicWallStyle ClassifyWall(string artName)
    {
        string s = KlamathCanyonCatalog.NormalizeStem(artName);
        if (s.Length == 0 || s == "block") return KlamathToxicWallStyle.Ignore;
        if (s.StartsWith("ca", StringComparison.Ordinal)) return KlamathToxicWallStyle.CaveRock;
        if (s.StartsWith("dv1", StringComparison.Ordinal) || s.StartsWith("velvdr", StringComparison.Ordinal))
            return KlamathToxicWallStyle.MilitaryBunker;
        if (s.StartsWith("minedor", StringComparison.Ordinal)) return KlamathToxicWallStyle.MineCorrugated;
        return KlamathToxicWallStyle.Ignore;
    }

    public static bool IsOverheadDoorwayLintel(string artName)
    {
        string s = KlamathCanyonCatalog.NormalizeStem(artName);
        // Verified via FRM inspection: dv1035/1041 (56x125 X-arch) & dv1037/1043 (39x133 Z-arch) & velvdr03 (100x134)
        // span directly over brndor01/brndor02/velev08 doorways; solid runs carve the doorway automatically!
        return s is "dv1035" or "dv1041" or "dv1037" or "dv1043" or "velvdr03";
    }

    /// <summary>
    /// Classifies a floor tile art name into terrain weights:
    /// R = Brick Sewer floor (<c>brick*</c>), G = Bunker Concrete tile (<c>brn1000/1001</c>),
    /// B = Bunker Metal Grate (<c>vtgst*</c>, <c>grt2001</c>), A = Dark outer bedrock (<c>cav4009/4010</c>).
    /// When R=G=B=A=0, base layer = rocky cave dirt (<c>cav1000..4008</c>, <c>edg*</c>, <c>extra008</c>).
    /// </summary>
    public static (float R, float G, float B, float A) ClassifyFloorTile(string artName)
    {
        string s = KlamathCanyonCatalog.NormalizeStem(artName);
        if (s is "cav4009" or "cav4010" or "")
            return (0f, 0f, 0f, 1f);
        if (s.StartsWith("brick", StringComparison.Ordinal))
            return (1f, 0f, 0f, 0f);
        if (s.StartsWith("brn", StringComparison.Ordinal))
            return (0f, 1f, 0f, 0f);
        if (s.StartsWith("vtgst", StringComparison.Ordinal) || s.StartsWith("grt", StringComparison.Ordinal))
            return (0f, 0f, 1f, 0f);
        return (0f, 0f, 0f, 0f);
    }

    public static KlamathToxicTerrainPlan Build(
        int mapId,
        int elevation,
        IReadOnlyList<PreviewFloor> floors,
        IReadOnlyList<PreviewObject> objects,
        GroundPoint origin,
        Func<int, string> tileArt,
        Func<PreviewObject, string> wallArt,
        Func<PreviewObject, string> sceneryArt,
        Func<PreviewObject, WallSegment[]> resolveFootprint)
    {
        if (!KlamathToxicCavesCatalog.IsKlamathToxicCavesMap(mapId) || floors.Count == 0)
        {
            return new KlamathToxicTerrainPlan(
                elevation, 0, 0,
                Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(),
                Array.Empty<float>(), Array.Empty<float>(), Array.Empty<int>(),
                Array.Empty<KlamathToxicWallRun>(), Array.Empty<KlamathToxicCornerJoint>(),
                Array.Empty<KlamathToxicDoorOpening>());
        }

        // 1. Build 2x2-subdivided terrain mesh across all non-empty floor tiles on this elevation
        var tileWeights = new Dictionary<(int Col, int Row), (float R, float G, float B, float A)>(floors.Count);
        int minCol = int.MaxValue, maxCol = int.MinValue, minRow = int.MaxValue, maxRow = int.MinValue;
        int playableCount = 0;

        foreach (PreviewFloor fl in floors)
        {
            int col = fl.Square % 100;
            int row = fl.Square / 100;
            string art = tileArt((int)(fl.Raw & 0xFFF));
            var w = ClassifyFloorTile(art);
            tileWeights[(col, row)] = w;
            if (w.A < 0.5f) playableCount++;
            if (col < minCol) minCol = col;
            if (col > maxCol) maxCol = col;
            if (row < minRow) minRow = row;
            if (row > maxRow) maxRow = row;
        }

        int gridCols = (maxCol - minCol + 1) * Subdiv + 1;
        int gridRows = (maxRow - minRow + 1) * Subdiv + 1;
        var vertIndex = new Dictionary<(int GX, int GZ), int>(floors.Count * 5);
        var posList = new List<float>(floors.Count * 15);
        var normList = new List<float>(floors.Count * 15);
        var tanList = new List<float>(floors.Count * 20);
        var uvList = new List<float>(floors.Count * 10);
        var colList = new List<float>(floors.Count * 20);
        var idxList = new List<int>(floors.Count * 24);

        (float R, float G, float B, float A) SampleWeightsAt(int gx, int gz)
        {
            double tc = minCol + (double)gx / Subdiv;
            double tr = minRow + (double)gz / Subdiv;
            // Sample the 1..4 touching floor tiles and average smoothly, keeping bunker/grate/bedrock transitions crisp
            int c0 = (int)Math.Floor(tc - 0.0001);
            int c1 = (int)Math.Floor(tc + 0.0001);
            int r0 = (int)Math.Floor(tr - 0.0001);
            int r1 = (int)Math.Floor(tr + 0.0001);
            float sr = 0f, sg = 0f, sb = 0f, sa = 0f;
            int cnt = 0;
            for (int r = r0; r <= r1; r++)
            {
                for (int c = c0; c <= c1; c++)
                {
                    if (tileWeights.TryGetValue((c, r), out var tw))
                    {
                        sr += tw.R; sg += tw.G; sb += tw.B; sa += tw.A;
                        cnt++;
                    }
                }
            }
            if (cnt == 0) return (0f, 0f, 0f, 1f);
            float inv = 1f / cnt;
            return (sr * inv, sg * inv, sb * inv, sa * inv);
        }

        // Convert floor square (col, row) sub-vertex (gx, gz) directly to local meters using FalloutGrid.SquareCenter!
        // SquareCenter(row * 100 + col): X decreases with col (West = -X), Z increases with row (South = +Z).
        GroundPoint c00 = FalloutGrid.SquareCenter(minRow * 100 + minCol) - origin;
        double stepX = -FalloutGrid.FloorWidth / Subdiv;
        double stepZ = FalloutGrid.FloorDepth / Subdiv;
        // Corner (0,0) of tile (minCol, minRow) sits half a tile (-0.5) before SquareCenter(minRow*100+minCol)
        double baseX = c00.X + FalloutGrid.FloorWidth * 0.5;
        double baseZ = c00.Z - FalloutGrid.FloorDepth * 0.5;

        int GetOrAddVertex(int gx, int gz)
        {
            if (vertIndex.TryGetValue((gx, gz), out int existing))
                return existing;
            int id = vertIndex.Count;
            vertIndex[(gx, gz)] = id;

            float wx = (float)(baseX + gx * stepX);
            float wz = (float)(baseZ + gz * stepZ);
            var (r, g, b, a) = SampleWeightsAt(gx, gz);
            // Keep ALL playable tiles strictly at Y = 0; tiny 3cm natural relief only deep inside outer dark bedrock
            float wy = 0f;
            if (a > 0.99f)
            {
                float n = MathF.Sin(wx * 0.45f + wz * 0.31f) * MathF.Cos(wz * 0.52f - wx * 0.27f);
                wy = n * 0.04f;
            }

            posList.Add(wx); posList.Add(wy); posList.Add(wz);
            normList.Add(0f); normList.Add(1f); normList.Add(0f);
            tanList.Add(1f); tanList.Add(0f); tanList.Add(0f); tanList.Add(1f);
            uvList.Add(wx * 0.35f); uvList.Add(wz * 0.35f);
            colList.Add(r); colList.Add(g); colList.Add(b); colList.Add(a);
            return id;
        }

        // Godot front faces are CW viewed from +Y, so (c - a) x (b - a) must point +Y!
        // With stepX < 0 and stepZ > 0, (i00, i01, i11) + (i00, i11, i10) yields +Y normal.
        bool cwNegativeX = (stepX * stepZ) < 0.0;
        foreach (var (col, row) in tileWeights.Keys)
        {
            int gx0 = (col - minCol) * Subdiv;
            int gz0 = (row - minRow) * Subdiv;
            for (int dz = 0; dz < Subdiv; dz++)
            {
                for (int dx = 0; dx < Subdiv; dx++)
                {
                    int i00 = GetOrAddVertex(gx0 + dx, gz0 + dz);
                    int i10 = GetOrAddVertex(gx0 + dx + 1, gz0 + dz);
                    int i01 = GetOrAddVertex(gx0 + dx, gz0 + dz + 1);
                    int i11 = GetOrAddVertex(gx0 + dx + 1, gz0 + dz + 1);
                    if (cwNegativeX)
                    {
                        idxList.Add(i00); idxList.Add(i01); idxList.Add(i11);
                        idxList.Add(i00); idxList.Add(i11); idxList.Add(i10);
                    }
                    else
                    {
                        idxList.Add(i00); idxList.Add(i10); idxList.Add(i11);
                        idxList.Add(i00); idxList.Add(i11); idxList.Add(i01);
                    }
                }
            }
        }

        // 2. Build continuous dual-sided wall runs + doorway openings + corner pilasters for this elevation
        var (runs, corners, doors) = BuildWalls(objects, origin, wallArt, sceneryArt, resolveFootprint);

        return new KlamathToxicTerrainPlan(
            elevation,
            floors.Count,
            playableCount,
            posList.ToArray(),
            normList.ToArray(),
            tanList.ToArray(),
            uvList.ToArray(),
            colList.ToArray(),
            idxList.ToArray(),
            runs,
            corners,
            doors);
    }

    private sealed record RawWallSeg(
        WallAxis Axis,
        double Perp,
        double From,
        double To,
        KlamathToxicWallStyle Style,
        string SourceKey);

    private static (KlamathToxicWallRun[] Runs, KlamathToxicCornerJoint[] Corners, KlamathToxicDoorOpening[] Doors) BuildWalls(
        IReadOnlyList<PreviewObject> objects,
        GroundPoint origin,
        Func<PreviewObject, string> wallArt,
        Func<PreviewObject, string> sceneryArt,
        Func<PreviewObject, WallSegment[]> resolveFootprint)
    {
        var rawSegs = new List<RawWallSeg>();
        var doors = new List<KlamathToxicDoorOpening>();

        // Collect interactive doors (wdoor3, brndor01, brndor02, velev08)
        foreach (PreviewObject obj in objects)
        {
            if (obj.Kind != PreviewKind.Door) continue;
            string art = sceneryArt(obj);
            string stem = KlamathCanyonCatalog.NormalizeStem(art);
            WallSegment[] fp = resolveFootprint(obj);

            WallAxis axis;
            GroundPoint center = obj.Position;
            double width;
            double height;
            if (stem == "velev08")
            {
                axis = WallAxis.X;
                width = 1.84;
                height = 2.38;
            }
            else if (stem == "brndor01")
            {
                axis = WallAxis.Z;
                width = 1.46;
                height = 2.32;
            }
            else if (stem == "brndor02")
            {
                axis = WallAxis.X;
                width = 1.46;
                height = 2.32;
            }
            else // wdoor3 (Elev 0 alcove wooden door in MINEDOR1..4 wall)
            {
                axis = WallAxis.X;
                width = 1.24;
                height = 2.24;
            }

            if (fp.Length > 0)
            {
                // Preserve canonical door axis (brndor01=Z, brndor02=X, velev08=X, wdoor3=X) and snap center only on matching axis!
                WallSegment? matching = fp.Where(s => s.Axis == axis)
                    .OrderByDescending(s => Math.Abs(s.To - s.From))
                    .Cast<WallSegment?>()
                    .FirstOrDefault();
                if (matching is { } best)
                {
                    double mid = (best.From + best.To) * 0.5;
                    center = best.Axis == WallAxis.X
                        ? new GroundPoint(mid, best.Perp)
                        : new GroundPoint(best.Perp, mid);
                }
            }

            doors.Add(new KlamathToxicDoorOpening(obj.Source.Key, art, obj.Source.Header.Tile, axis, center, width, height));
        }

        // Collect wall segments from real Wall objects
        foreach (PreviewObject obj in objects)
        {
            if (obj.Kind != PreviewKind.Wall) continue;
            string art = wallArt(obj);
            KlamathToxicWallStyle style = ClassifyWall(art);
            if (style == KlamathToxicWallStyle.Ignore) continue;
            if (IsOverheadDoorwayLintel(art)) continue;

            WallSegment[] segs = resolveFootprint(obj);
            foreach (WallSegment seg in segs)
            {
                if (style == KlamathToxicWallStyle.MineCorrugated && seg.Axis != WallAxis.X) continue;
                double lo = Math.Min(seg.From, seg.To);
                double hi = Math.Max(seg.From, seg.To);
                if (hi - lo < 0.08) continue;
                rawSegs.Add(new RawWallSeg(seg.Axis, seg.Perp, lo, hi, style, obj.Source.Key));
            }
        }

        // Cluster segments by (Axis, Style) and perpendicular band, then merge collinear gaps
        var runs = new List<KlamathToxicWallRun>();
        foreach (var group in rawSegs.GroupBy(s => (s.Axis, s.Style)))
        {
            WallAxis axis = group.Key.Axis;
            KlamathToxicWallStyle style = group.Key.Style;
            double perpTol = style == KlamathToxicWallStyle.CaveRock ? 0.62 : 0.44;
            double gapTol = style == KlamathToxicWallStyle.CaveRock ? 1.05 : 0.72;
            // Allow merging across known doorway spans along the same wall line so the doorway carves a clean arch!
            double doorGapTol = 2.45;

            var sorted = group.OrderBy(s => s.Perp).ToList();
            var bands = new List<List<RawWallSeg>>();
            foreach (RawWallSeg seg in sorted)
            {
                var band = bands.LastOrDefault();
                if (band != null && Math.Abs(seg.Perp - band.Average(x => x.Perp)) <= perpTol)
                    band.Add(seg);
                else
                    bands.Add(new List<RawWallSeg> { seg });
            }

            foreach (var band in bands)
            {
                double meanPerp = band.Average(s => s.Perp);
                var byAlong = band.OrderBy(s => s.From).ToList();
                var merged = new List<(double From, double To, List<string> Keys)>();

                foreach (RawWallSeg seg in byAlong)
                {
                    if (merged.Count == 0)
                    {
                        merged.Add((seg.From, seg.To, new List<string> { seg.SourceKey }));
                        continue;
                    }
                    var last = merged[^1];
                    double gap = seg.From - last.To;
                    bool doorBridgesGap = gap > gapTol && gap <= doorGapTol && doors.Any(d =>
                        d.Axis == axis
                        && Math.Abs((axis == WallAxis.X ? d.Center.Z : d.Center.X) - meanPerp) <= 0.95
                        && (axis == WallAxis.X ? d.Center.X : d.Center.Z) >= last.To - 0.65
                        && (axis == WallAxis.X ? d.Center.X : d.Center.Z) <= seg.From + 0.65);

                    if (gap <= gapTol || doorBridgesGap)
                    {
                        last.To = Math.Max(last.To, seg.To);
                        if (!last.Keys.Contains(seg.SourceKey)) last.Keys.Add(seg.SourceKey);
                        merged[^1] = last;
                    }
                    else
                    {
                        merged.Add((seg.From, seg.To, new List<string> { seg.SourceKey }));
                    }
                }

                double height = style switch
                {
                    KlamathToxicWallStyle.MilitaryBunker => 2.78,
                    KlamathToxicWallStyle.MineCorrugated => 2.66,
                    _ => 2.68
                };
                double thick = style switch
                {
                    KlamathToxicWallStyle.MilitaryBunker => 0.36,
                    KlamathToxicWallStyle.MineCorrugated => 0.24,
                    _ => 0.44
                };

                foreach (var (from, to, keys) in merged)
                {
                    if (to - from < 0.28) continue;
                    // Find any doors intersecting this run and snap door center perpendicularly onto meanPerp!
                    var runDoors = new List<KlamathToxicDoorOpening>();
                    for (int di = 0; di < doors.Count; di++)
                    {
                        KlamathToxicDoorOpening d = doors[di];
                        if (d.Axis != axis) continue;
                        double dPerp = axis == WallAxis.X ? d.Center.Z : d.Center.X;
                        double dAlong = axis == WallAxis.X ? d.Center.X : d.Center.Z;
                        if (Math.Abs(dPerp - meanPerp) <= 0.95 && dAlong >= from - 0.65 && dAlong <= to + 0.65)
                        {
                            GroundPoint snappedCenter = axis == WallAxis.X
                                ? new GroundPoint(dAlong, meanPerp)
                                : new GroundPoint(meanPerp, dAlong);
                            var snapped = d with { Center = snappedCenter };
                            doors[di] = snapped;
                            runDoors.Add(snapped);
                        }
                    }

                    // Ensure wall spans slightly beyond any door right at its end
                    double rFrom = from;
                    double rTo = to;
                    foreach (var d in runDoors)
                    {
                        double dAlong = axis == WallAxis.X ? d.Center.X : d.Center.Z;
                        rFrom = Math.Min(rFrom, dAlong - d.Width * 0.5 - 0.20);
                        rTo = Math.Max(rTo, dAlong + d.Width * 0.5 + 0.20);
                    }

                    runs.Add(new KlamathToxicWallRun(
                        axis, meanPerp, rFrom, rTo, style, height, thick,
                        runDoors.OrderBy(d => axis == WallAxis.X ? d.Center.X : d.Center.Z).ToArray(),
                        keys.ToArray()));
                }
            }
        }

        // Compute watertight corner & T-junction pilasters wherever perpendicular runs meet!
        var corners = new List<KlamathToxicCornerJoint>();
        var xRuns = runs.Where(r => r.Axis == WallAxis.X).ToList();
        var zRuns = runs.Where(r => r.Axis == WallAxis.Z).ToList();
        foreach (var xr in xRuns)
        {
            foreach (var zr in zRuns)
            {
                if (zr.Perp >= xr.From - 0.55 && zr.Perp <= xr.To + 0.55
                    && xr.Perp >= zr.From - 0.55 && xr.Perp <= zr.To + 0.55)
                {
                    var pt = new GroundPoint(zr.Perp, xr.Perp);
                    if (corners.Any(c => Math.Abs(c.Center.X - pt.X) < 0.45 && Math.Abs(c.Center.Z - pt.Z) < 0.45))
                        continue;
                    KlamathToxicWallStyle cStyle = (xr.Style == KlamathToxicWallStyle.MilitaryBunker || zr.Style == KlamathToxicWallStyle.MilitaryBunker)
                        ? KlamathToxicWallStyle.MilitaryBunker
                        : xr.Style;
                    double size = Math.Max(xr.Thickness, zr.Thickness) + 0.08;
                    double h = Math.Max(xr.Height, zr.Height);
                    corners.Add(new KlamathToxicCornerJoint(pt, cStyle, size, h));
                }
            }
        }

        return (runs.ToArray(), corners.ToArray(), doors.ToArray());
    }
}
