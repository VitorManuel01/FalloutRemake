using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Geometry;

public enum KlamathToxicWallStyle : byte
{
    Ignore = 0,
    CaveRock = 1,       // ca001..ca052: tall sculpted 3D back cave cliff walls (CaveKit_CliffWall_A/B/C + WallCutout)
    MilitaryBunker = 2, // dv1000..dv1058, velvdr03/04: pre-war concrete/steel military bunker
    MineCorrugated = 3, // MINEDOR1..4: Elev 0 alcove corrugated steel & heavy timber mine bulkhead
    CaveRim = 4         // ca053..ca080: solid sculpted 3D foreground cutaway cave rim (never invisible, never occludes!)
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
    private const int Subdiv = 4;

    public static KlamathToxicWallStyle ClassifyWall(string artName)
    {
        string s = KlamathCanyonCatalog.NormalizeStem(artName);
        if (s.Length == 0 || s == "block") return KlamathToxicWallStyle.Ignore;
        if (s.StartsWith("ca", StringComparison.Ordinal))
        {
            if (s.Length > 2 && int.TryParse(s.AsSpan(2), out int caNum) && caNum >= 53)
                return KlamathToxicWallStyle.CaveRim;
            return KlamathToxicWallStyle.CaveRock;
        }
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

        // 1. Build 4x4 floor classification first so BuildWalls can orient & offset cave cliffs outward into dark bedrock!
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

        // Helper: test whether a local world point lies inside dark outer solid bedrock (cav4009/4010)
        bool IsOuterBedrock(double wx, double wz)
        {
            int? sq = FalloutGrid.SquareAt(new GroundPoint(wx + origin.X, wz + origin.Z));
            if (sq is not int s) return true;
            return !tileWeights.TryGetValue((s % 100, s / 100), out var tw) || tw.A > 0.5f;
        }

        // 2. Build continuous dual-sided wall runs + doorway openings + corner buttresses (shifted cleanly outward into rock!)
        var (runs, corners, doors) = BuildWalls(objects, origin, wallArt, sceneryArt, resolveFootprint, IsOuterBedrock);

        var gooCenters = new List<GroundPoint>();
        if (elevation == 0)
        {
            foreach (PreviewObject obj in objects)
            {
                if (obj.Kind != PreviewKind.Scenery) continue;
                string stem = KlamathCanyonCatalog.NormalizeStem(sceneryArt(obj));
                if (stem is "goop01" or "goop02" or "goop03" or "goop04")
                    gooCenters.Add(obj.Position);
            }
        }

        var vertIndex = new Dictionary<(int GX, int GZ), int>(floors.Count * 17);
        var posList = new List<float>(floors.Count * 51);
        var normList = new List<float>(floors.Count * 51);
        var tanList = new List<float>(floors.Count * 68);
        var uvList = new List<float>(floors.Count * 34);
        var colList = new List<float>(floors.Count * 68);
        var idxList = new List<int>(floors.Count * 96);

        (float R, float G, float B, float A) SampleWeightsAt(int gx, int gz)
        {
            double tc = minCol + (double)gx / Subdiv;
            double tr = minRow + (double)gz / Subdiv;
            // Smooth 3-tap kernel across touching tiles so cave-mouth sand & bedrock transitions have zero jagged grid steps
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
        GroundPoint c00 = FalloutGrid.SquareCenter(minRow * 100 + minCol) - origin;
        double stepX = -FalloutGrid.FloorWidth / Subdiv;
        double stepZ = FalloutGrid.FloorDepth / Subdiv;
        double baseX = c00.X + FalloutGrid.FloorWidth * 0.5;
        double baseZ = c00.Z - FalloutGrid.FloorDepth * 0.5;

        // Level anchor zones on Elevation 0 so Alcove furniture, Door 23107, Ladder Pit 20879 & Forklift sit 100% flush!
        GroundPoint entryCenter = FalloutGrid.HexCenter(KlamathToxicCavesCatalog.Elev0EntryTile) - origin;
        GroundPoint alcoveCenter = FalloutGrid.HexCenter(23908) - origin;
        GroundPoint ladderCenter = FalloutGrid.HexCenter(KlamathToxicCavesCatalog.Elev0LadderDownTile) - origin;
        GroundPoint doorCenter = FalloutGrid.HexCenter(KlamathToxicCavesCatalog.Elev0AlcoveDoorTile) - origin;
        GroundPoint forkliftCenter = FalloutGrid.HexCenter(19721) - origin;

        static float E0Hash2(int ix, int iz)
        {
            uint n = (uint)(ix * 374761393 + iz * 668265263);
            n = (n ^ (n >> 13)) * 1274126177u;
            n ^= n >> 16;
            return (n & 0xFFFFFFu) / 16777216f;
        }

        static float E0Noise2(float x, float z)
        {
            int ix = (int)MathF.Floor(x);
            int iz = (int)MathF.Floor(z);
            float fx = x - ix;
            float fz = z - iz;
            float ux = fx * fx * (3f - 2f * fx);
            float uz = fz * fz * (3f - 2f * fz);
            float a = E0Hash2(ix, iz);
            float b = E0Hash2(ix + 1, iz);
            float c = E0Hash2(ix, iz + 1);
            float d = E0Hash2(ix + 1, iz + 1);
            return a + (b - a) * ux + (c - a) * uz + (a - b - c + d) * ux * uz;
        }

        float SampleE0FloorHeight(float wx, float wz)
        {
            if (elevation != 0) return 0f;
            // Authentic 3D cave dirt & bedrock floor relief (+-0.075m rolling ridges & depressions) + sunken wet goo basins!
            float broad = (E0Noise2(wx * 0.25f + 7.3f, wz * 0.25f - 4.1f) - 0.5f) * 0.135f;
            float med = (E0Noise2(wx * 0.72f - 12.1f, wz * 0.72f + 9.4f) - 0.5f) * 0.068f;
            float fine = (E0Noise2(wx * 1.65f + 3.7f, wz * 1.65f + 2.2f) - 0.5f) * 0.028f;
            float h = broad + med + fine;

            // Recess smooth flat-bottomed wet muddy basins (-0.056m inside r<=1.20m) beneath every Radioactive Goo pool!
            float minGooD2 = float.MaxValue;
            for (int gi = 0; gi < gooCenters.Count; gi++)
            {
                float dx = wx - (float)gooCenters[gi].X;
                float dz = wz - (float)gooCenters[gi].Z;
                float d2 = dx * dx + dz * dz;
                if (d2 < minGooD2) minGooD2 = d2;
            }
            if (minGooD2 < 2.35f * 2.35f)
            {
                float gd = MathF.Sqrt(minGooD2);
                float t = Math.Clamp((2.35f - gd) / (2.35f - 1.15f), 0f, 1f);
                float basin = t * t * (3f - 2f * t);
                h = h * (1f - basin * 0.88f) - basin * 0.056f;
            }

            // Smoothly level key architectural & furniture pads (Alcove, Door 23107, Ladder Collar 20879, Forklift)
            static float FlattenFactor(float px, float pz, GroundPoint c, float innerR, float outerR)
            {
                float dx = px - (float)c.X, dz = pz - (float)c.Z;
                float d = MathF.Sqrt(dx * dx + dz * dz);
                if (d <= innerR) return 0f;
                if (d >= outerR) return 1f;
                float t = (d - innerR) / (outerR - innerR);
                return t * t * (3f - 2f * t);
            }
            float keep = 1f;
            keep = MathF.Min(keep, FlattenFactor(wx, wz, alcoveCenter, 4.4f, 6.2f));
            keep = MathF.Min(keep, FlattenFactor(wx, wz, doorCenter, 1.8f, 3.0f));
            keep = MathF.Min(keep, FlattenFactor(wx, wz, ladderCenter, 1.9f, 3.2f));
            keep = MathF.Min(keep, FlattenFactor(wx, wz, forkliftCenter, 2.0f, 3.4f));
            return h * keep;
        }

        int GetOrAddVertex(int gx, int gz)
        {
            if (vertIndex.TryGetValue((gx, gz), out int existing))
                return existing;
            int id = vertIndex.Count;
            vertIndex[(gx, gz)] = id;

            float wx = (float)(baseX + gx * stepX);
            float wz = (float)(baseZ + gz * stepZ);
            var (r, g, b, a) = SampleWeightsAt(gx, gz);

            if (elevation == 0)
            {
                // On Elevation 0, NEVER bake per-tile square R/G/B/A weights (eliminates 100% of square floor seams!):
                // R = smooth continuous radial cave-mouth sunlit gravel near entry 18542;
                // G = smooth continuous radial wet muddy basin halo around Radioactive Goo pools;
                // B = 0, A = 0.
                float edx = wx - (float)entryCenter.X;
                float edz = wz - (float)entryCenter.Z;
                float ed = MathF.Sqrt(edx * edx + edz * edz);
                float mouthT = Math.Clamp(1f - ed / 9.2f, 0f, 1f);
                r = mouthT * mouthT * (3f - 2f * mouthT);
                g = 0f;
                b = 0f;
                a = 0f;

                // Paint smooth wet muddy slime halo (G) around every Radioactive Goo hex
                float minGooD2 = float.MaxValue;
                for (int gi = 0; gi < gooCenters.Count; gi++)
                {
                    double dx = wx - gooCenters[gi].X;
                    double dz = wz - gooCenters[gi].Z;
                    float d2 = (float)(dx * dx + dz * dz);
                    if (d2 < minGooD2) minGooD2 = d2;
                }
                if (minGooD2 < 2.35f * 2.35f)
                {
                    float t = 1f - MathF.Sqrt(minGooD2) / 2.35f;
                    g = Math.Clamp(t * t * (3f - 2f * t), 0f, 1f);
                }
            }

            float wy = SampleE0FloorHeight(wx, wz);
            float nx = 0f, ny = 1f, nz = 0f;
            if (elevation == 0)
            {
                const float eps = 0.25f;
                float dhdx = (SampleE0FloorHeight(wx + eps, wz) - SampleE0FloorHeight(wx - eps, wz)) / (2f * eps);
                float dhdz = (SampleE0FloorHeight(wx, wz + eps) - SampleE0FloorHeight(wx, wz - eps)) / (2f * eps);
                float invLen = 1f / MathF.Sqrt(dhdx * dhdx + 1f + dhdz * dhdz);
                nx = -dhdx * invLen;
                ny = invLen;
                nz = -dhdz * invLen;
            }

            posList.Add(wx); posList.Add(wy); posList.Add(wz);
            normList.Add(nx); normList.Add(ny); normList.Add(nz);
            tanList.Add(1f); tanList.Add(0f); tanList.Add(0f); tanList.Add(1f);
            uvList.Add(wx * 0.35f); uvList.Add(wz * 0.35f);
            colList.Add(r); colList.Add(g); colList.Add(b); colList.Add(a);
            return id;
        }

        // Godot front faces are CW viewed from +Y, so (c - a) x (b - a) must point +Y!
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
        Func<PreviewObject, WallSegment[]> resolveFootprint,
        Func<double, double, bool> isOuterBedrock)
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
            double perpTol = style switch
            {
                KlamathToxicWallStyle.CaveRock => 0.68,
                KlamathToxicWallStyle.CaveRim => 0.78,
                _ => 0.44
            };
            double gapTol = style is KlamathToxicWallStyle.CaveRock or KlamathToxicWallStyle.CaveRim ? 1.55 : 0.72;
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
                    KlamathToxicWallStyle.MineCorrugated => 2.72,
                    KlamathToxicWallStyle.CaveRim => 0.86,
                    _ => 2.76
                };
                double thick = style switch
                {
                    KlamathToxicWallStyle.MilitaryBunker => 0.36,
                    KlamathToxicWallStyle.MineCorrugated => 0.26,
                    KlamathToxicWallStyle.CaveRim => 1.12,
                    _ => 1.44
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

                    // Offset thick sculpted CaveRock / CaveRim walls cleanly OUTWARD into the dark outer bedrock
                    // by ~half their physical thickness so inner rock faces sit flush on the FO2 wall boundary
                    // and NEVER swallow playable hexes (e.g. 20100), barrels (19689/19911), or alcove furniture!
                    double placedPerp = meanPerp;
                    if (style is KlamathToxicWallStyle.CaveRock or KlamathToxicWallStyle.CaveRim)
                    {
                        int plusOuter = 0, minusOuter = 0;
                        int samples = Math.Max(4, (int)Math.Ceiling((rTo - rFrom) / 0.85));
                        for (int si = 0; si < samples; si++)
                        {
                            double along = rFrom + (rTo - rFrom) * ((si + 0.5) / samples);
                            foreach (var (dist, weight) in new[] { (0.85, 2), (1.65, 1) })
                            {
                                double pPlusX = axis == WallAxis.X ? along : meanPerp + dist;
                                double pPlusZ = axis == WallAxis.X ? meanPerp + dist : along;
                                double pMinusX = axis == WallAxis.X ? along : meanPerp - dist;
                                double pMinusZ = axis == WallAxis.X ? meanPerp - dist : along;
                                if (isOuterBedrock(pPlusX, pPlusZ)) plusOuter += weight;
                                if (isOuterBedrock(pMinusX, pMinusZ)) minusOuter += weight;
                            }
                        }
                        if (plusOuter != minusOuter)
                        {
                            double outDir = plusOuter > minusOuter ? 1.0 : -1.0;
                            double shift = style == KlamathToxicWallStyle.CaveRock ? 0.58 : 0.40;
                            placedPerp = meanPerp + outDir * shift;
                        }
                    }

                    runs.Add(new KlamathToxicWallRun(
                        axis, placedPerp, rFrom, rTo, style, height, thick,
                        runDoors.OrderBy(d => axis == WallAxis.X ? d.Center.X : d.Center.Z).ToArray(),
                        keys.ToArray()));
                }
            }
        }

        // Trim any CaveRock or CaveRim run that intrudes directly across the MineCorrugated bulkhead wings so the entire
        // corrugated steel & timber bulkhead (MINEDOR1..4) and alcove props stay 100% cleanly framed without rock jutting in front!
        var mineRuns = runs.Where(r => r.Style == KlamathToxicWallStyle.MineCorrugated).ToList();
        if (mineRuns.Count > 0)
        {
            for (int ri = 0; ri < runs.Count; ri++)
            {
                var r = runs[ri];
                if (r.Style is not (KlamathToxicWallStyle.CaveRock or KlamathToxicWallStyle.CaveRim)) continue;
                foreach (var mr in mineRuns)
                {
                    if (r.Style == KlamathToxicWallStyle.CaveRock && r.Axis == WallAxis.X && Math.Abs(r.Perp - mr.Perp) < 2.2)
                    {
                        // Trim overlapping X end back clear of bulkhead span [mr.From..mr.To]
                        if (r.From < mr.From && r.To > mr.From - 0.15)
                            r = r with { To = Math.Max(r.From + 0.4, mr.From - 0.15) };
                        else if (r.To > mr.To && r.From < mr.To + 0.15)
                            r = r with { From = Math.Min(r.To - 0.4, mr.To + 0.15) };
                    }
                    else if (r.Axis == WallAxis.Z && r.Perp >= mr.From - 1.45 && r.Perp <= mr.To + 1.45)
                    {
                        // Trim Z cave wall/rim ending near bulkhead so it meets the bulkhead cleanly without jutting over alcove props
                        if (r.Style == KlamathToxicWallStyle.CaveRock && r.From < mr.Perp && r.To > mr.Perp - 0.25 && r.To < mr.Perp + 1.8)
                            r = r with { To = mr.Perp - 0.25 };
                        else if (r.Style == KlamathToxicWallStyle.CaveRim && r.From < mr.Perp && r.To > mr.Perp + 0.45 && r.To < mr.Perp + 2.45)
                            r = r with { To = mr.Perp + 0.45 };
                    }
                }
                runs[ri] = r;
            }
        }

        // Weld perpendicular CaveRock x CaveRock and CaveRim x CaveRim corners cleanly (extending shifted run endpoints
        // right to their outer intersection point so NW/NE peak corners & stepped cliffs NEVER show thin vertical slits!)
        bool TooCloseToMineBulkhead(GroundPoint pt) => mineRuns.Any(mr =>
            Math.Abs(pt.Z - mr.Perp) < 2.05 && pt.X >= mr.From - 1.40 && pt.X <= mr.To + 1.40);

        bool CrossesDoor(WallAxis axis, double perp, double a, double b)
        {
            double lo = Math.Min(a, b), hi = Math.Max(a, b);
            return doors.Any(d =>
                Math.Abs((axis == WallAxis.X ? d.Center.Z : d.Center.X) - perp) < 1.15
                && (axis == WallAxis.X ? d.Center.X : d.Center.Z) >= lo - 0.55
                && (axis == WallAxis.X ? d.Center.X : d.Center.Z) <= hi + 0.55);
        }

        var corners = new List<KlamathToxicCornerJoint>();
        for (int xi = 0; xi < runs.Count; xi++)
        {
            if (runs[xi].Axis != WallAxis.X) continue;
            for (int zi = 0; zi < runs.Count; zi++)
            {
                if (runs[zi].Axis != WallAxis.Z) continue;
                var xr = runs[xi];
                var zr = runs[zi];
                bool bothRock = xr.Style == KlamathToxicWallStyle.CaveRock && zr.Style == KlamathToxicWallStyle.CaveRock;
                bool bothRim = xr.Style == KlamathToxicWallStyle.CaveRim && zr.Style == KlamathToxicWallStyle.CaveRim;
                bool rockMeetsRim = (xr.Style == KlamathToxicWallStyle.CaveRock && zr.Style == KlamathToxicWallStyle.CaveRim)
                    || (xr.Style == KlamathToxicWallStyle.CaveRim && zr.Style == KlamathToxicWallStyle.CaveRock);

                double joinTol = bothRock ? 2.35 : (bothRim ? 1.65 : (rockMeetsRim ? 1.25 : 0.55));
                if (zr.Perp < xr.From - joinTol || zr.Perp > xr.To + joinTol
                    || xr.Perp < zr.From - joinTol || xr.Perp > zr.To + joinTol)
                    continue;

                var pt = new GroundPoint(zr.Perp, xr.Perp);
                if (TooCloseToMineBulkhead(pt)) continue;

                // For wider cave corner welds (> 1.15m gap), require the corner intersection to sit on or right beside outer bedrock
                // so we NEVER bridge across an open walkable tunnel!
                double xGap = zr.Perp < xr.From ? xr.From - zr.Perp : (zr.Perp > xr.To ? zr.Perp - xr.To : 0.0);
                double zGap = xr.Perp < zr.From ? zr.From - xr.Perp : (xr.Perp > zr.To ? xr.Perp - zr.To : 0.0);
                if ((bothRock || bothRim) && Math.Max(xGap, zGap) > 1.05)
                {
                    bool nearBedrock = isOuterBedrock(pt.X, pt.Z)
                        || isOuterBedrock(pt.X + 0.55, pt.Z) || isOuterBedrock(pt.X - 0.55, pt.Z)
                        || isOuterBedrock(pt.X, pt.Z + 0.55) || isOuterBedrock(pt.X, pt.Z - 0.55);
                    if (!nearBedrock) continue;
                }

                // Extend matching endpoints cleanly right into the welded corner!
                if (bothRock || bothRim)
                {
                    if (zr.Perp < xr.From && xGap <= joinTol && !CrossesDoor(WallAxis.X, xr.Perp, zr.Perp, xr.From))
                        runs[xi] = xr = xr with { From = zr.Perp };
                    else if (zr.Perp > xr.To && xGap <= joinTol && !CrossesDoor(WallAxis.X, xr.Perp, xr.To, zr.Perp))
                        runs[xi] = xr = xr with { To = zr.Perp };

                    if (xr.Perp < zr.From && zGap <= joinTol && !CrossesDoor(WallAxis.Z, zr.Perp, xr.Perp, zr.From))
                        runs[zi] = zr = zr with { From = xr.Perp };
                    else if (xr.Perp > zr.To && zGap <= joinTol && !CrossesDoor(WallAxis.Z, zr.Perp, zr.To, xr.Perp))
                        runs[zi] = zr = zr with { To = xr.Perp };
                }

                if (corners.Any(c => Math.Abs(c.Center.X - pt.X) < 1.20 && Math.Abs(c.Center.Z - pt.Z) < 1.20))
                    continue;

                KlamathToxicWallStyle cStyle;
                if (xr.Style == KlamathToxicWallStyle.MilitaryBunker || zr.Style == KlamathToxicWallStyle.MilitaryBunker)
                    cStyle = KlamathToxicWallStyle.MilitaryBunker;
                else if (bothRock)
                    cStyle = KlamathToxicWallStyle.CaveRock;
                else if (bothRim || rockMeetsRim)
                    cStyle = KlamathToxicWallStyle.CaveRim; // Never drop a tall boulder lump onto a low cutaway rim!
                else
                    cStyle = xr.Style;

                double size = Math.Max(xr.Thickness, zr.Thickness) + 0.08;
                double h = cStyle == KlamathToxicWallStyle.CaveRim ? 0.86 : Math.Max(xr.Height, zr.Height);
                corners.Add(new KlamathToxicCornerJoint(pt, cStyle, size, h));
            }
        }

        return (runs.ToArray(), corners.ToArray(), doors.ToArray());
    }
}
