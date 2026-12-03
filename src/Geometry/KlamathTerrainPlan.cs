using System;
using System.Collections.Generic;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

/// <summary>PBR material layers for Klamath Downtown (Map 9) continuous 3D ground.</summary>
public enum KlamathTerrainLayer : byte
{
    Dirt = 0,         // edg*, edgs*: dry Oregon frontier dirt/earth (base)
    Asphalt = 1,      // road*, epagh*: cracked weathered pre-war street asphalt & gutter edges (R)
    Sidewalk = 2,     // curb*, rndcrn*, cmt*: pre-war concrete sidewalk slabs & curbs (G)
    Garden = 3,       // gar*: tilled dark garden & cornfield soil (B)
    WoodInterior = 4  // tp*, capb*: dark interior wood plank floors (A)
}

/// <summary>Architectural roof type inferred from Fallout 2 roof tile art prefixes.</summary>
public enum KlamathRoofStyle : byte
{
    FlatWoodMetal = 0,  // grof*: Buckner House, Golden Gecko, Bathhouse flat roofs
    FlatTar = 1,        // enfl*, rofgy*: Dunton's Shop, SW flat concrete/tar roofs
    CorrugatedShack = 2,// plk*, jrt*, ruf*: Dunton's Slaughterhouse, Vic's Shack, Outhouses, Mall SW Shack
    RuinedRoof = 3,     // tp*, fom*: Blades Razors building, Mall strip mall & ruined buildings
    WarehouseMetal = 4  // wroof*, extra004: Mall West Warehouse & North Garage flat industrial roofs w/ skylights
}

/// <summary>Cardinal direction facing the street/gutter for straight curbs and storm drains.</summary>
public enum KlamathCurbDir : byte
{
    None = 0,
    North = 1, // -Z (gz - 1)
    South = 2, // +Z (gz + 1)
    West = 3,  // -X (gx - 1)
    East = 4   // +X (gx + 1)
}

/// <summary>Quarter-ellipse rounded intersection sidewalk corner quadrant (rndcrn05..08).</summary>
public enum KlamathRoundedCornerKind : byte
{
    None = 0,
    SouthWest = 1, // rndcrn05: concrete in NE, curves smoothly around SW road corner
    NorthWest = 2, // rndcrn06: concrete in SE, curves smoothly around NW road corner
    NorthEast = 3, // rndcrn07: concrete in SW, curves smoothly around NE road corner
    SouthEast = 4  // rndcrn08: concrete in NW, curves smoothly around SE road corner
}

/// <summary>3D Fallout 4 street/sidewalk KitV2 asset placement derived deterministically from FO2 floor tiles.</summary>
public enum KlamathStreetPropKind : byte
{
    StormDrain = 0,     // curb09 / curb12: recessed cast-iron gutter storm drain grate
    Manhole = 1,        // road35 / road39: cast-iron street manhole cover
    BrokenCurb = 2,     // curb36..43b: shattered FO4 concrete curb block + gutter rubble
    AsphaltChunk = 3,   // road10..33, epagh021..052: broken FO4 jagged asphalt chunks along crumbling road edges
    ConcreteChunk = 4,  // curb20..35: broken FO4 concrete sidewalk chunks along ragged dirt transitions
    PotholeDecal = 5    // epagh053..072, road10..19: feathered 2K FO4 dirt-filled asphalt crater decal
}

public sealed record KlamathSidewalkTile(
    int Gx,
    int Gz,
    GroundPoint Center,
    bool IsCracked,
    bool IsBrokenCurbTile,
    KlamathCurbDir CurbDir,
    bool HasStormDrain,
    KlamathRoundedCornerKind RoundedCorner);

public sealed record KlamathStreetPropPlacement(
    KlamathStreetPropKind Kind,
    GroundPoint Position,
    float YawRadians,
    float Scale,
    int VariantSeed);

/// <summary>
/// Pure .NET 3D street, thick fractured 3D asphalt pavement, crumbling 3D concrete yard slabs, raised concrete
/// sidewalks, beveled curbs, rounded intersection corners, carved 3D pothole craters, and Fallout 4 street prop/rubble
/// layout extracted directly from Fallout 2 <c>road*</c>, <c>epagh*</c>, <c>curb*</c> and <c>rndcrn*</c> tiles.
/// </summary>
public sealed record KlamathStreetPlan(
    KlamathSidewalkTile[] SidewalkTiles,
    KlamathStreetPropPlacement[] StreetProps,
    byte[] RaisedSidewalkMask,
    byte[] DetailRgba,
    int DetailWidth,
    int DetailHeight,
    KlamathSculptedMeshData? AsphaltMesh = null,
    KlamathSculptedMeshData? BrokenConcreteMesh = null,
    KlamathPotholeCrater[]? PotholeCraters = null,
    KlamathCropMoundSegment[]? CropMounds = null)
{
    public const float SidewalkDeckY = 0.045f;
    public const float CurbTopY = 0.062f;

    /// <summary>Returns <see cref="SidewalkDeckY"/> when <paramref name="localPos"/> lies on an intact raised concrete sidewalk, else 0.</summary>
    public float SampleSidewalkElevation(GroundPoint localPos, GroundPoint origin)
    {
        int? sq = FalloutGrid.SquareAt(new GroundPoint(localPos.X + origin.X, localPos.Z + origin.Z));
        if (!sq.HasValue) return 0f;
        int gx = 99 - (sq.Value % 100);
        int gz = sq.Value / 100;
        if ((uint)gx >= KlamathTerrainBuilder.GridSize || (uint)gz >= KlamathTerrainBuilder.GridSize) return 0f;
        byte m = RaisedSidewalkMask[gz * KlamathTerrainBuilder.GridSize + gx];
        if (m == 0) return 0f;
        if (m == 1) return SidewalkDeckY;

        // Rounded corner quarter-ellipse elevation check (m = 2..5 encodes KlamathRoundedCornerKind + 1)
        GroundPoint c = FalloutGrid.SquareCenter(sq.Value) - origin;
        double halfW = FalloutGrid.FloorWidth * 0.5;
        double halfD = FalloutGrid.FloorDepth * 0.5;
        double lx = Math.Clamp((localPos.X - (c.X - halfW)) / FalloutGrid.FloorWidth, 0.0, 1.0);
        double lz = Math.Clamp((localPos.Z - (c.Z - halfD)) / FalloutGrid.FloorDepth, 0.0, 1.0);
        return IsInsideRoundedCorner((KlamathRoundedCornerKind)(m - 1), lx, lz) ? SidewalkDeckY : 0f;
    }

    public static bool IsInsideRoundedCorner(KlamathRoundedCornerKind kind, double u, double v)
    {
        // Pivot sits at the inner sidewalk vertex; curve has radius 1.0 in tile UV so it joins adjacent curbs C1-tangentially!
        (double cx, double cz) = kind switch
        {
            KlamathRoundedCornerKind.SouthWest => (1.0, 0.0), // NE inner vertex -> road on SW
            KlamathRoundedCornerKind.NorthWest => (1.0, 1.0), // SE inner vertex -> road on NW
            KlamathRoundedCornerKind.NorthEast => (0.0, 1.0), // SW inner vertex -> road on NE
            KlamathRoundedCornerKind.SouthEast => (0.0, 0.0), // NW inner vertex -> road on SE
            _ => (0.5, 0.5)
        };
        double dx = u - cx;
        double dz = v - cz;
        return dx * dx + dz * dz <= 1.0;
    }
}

/// <summary>Connected cluster of roof tiles representing one distinct Klamath building roof for interior reveal.</summary>
public sealed record KlamathRoofCluster(
    string Id,
    KlamathRoofStyle Style,
    int[] Squares,
    HashSet<int> SquareSet,
    double MinX,
    double MaxX,
    double MinZ,
    double MaxZ,
    GroundPoint Center,
    int[]? SkylightSquares = null)
{
    public bool ContainsPoint(GroundPoint localPos, GroundPoint origin, double margin = 0.55)
    {
        if (localPos.X < MinX - margin || localPos.X > MaxX + margin
            || localPos.Z < MinZ - margin || localPos.Z > MaxZ + margin)
            return false;
        int? sq = FalloutGrid.SquareAt(new GroundPoint(localPos.X + origin.X, localPos.Z + origin.Z));
        if (sq.HasValue && SquareSet.Contains(sq.Value)) return true;
        // Also match a small halo inside building doorways/interior edge hexes so roof stays hidden cleanly
        foreach (var (dx, dz) in new[] { (margin, 0.0), (-margin, 0.0), (0.0, margin), (0.0, -margin) })
        {
            int? nsq = FalloutGrid.SquareAt(new GroundPoint(localPos.X + dx + origin.X, localPos.Z + dz + origin.Z));
            if (nsq.HasValue && SquareSet.Contains(nsq.Value)) return true;
        }
        return false;
    }
}

/// <summary>
/// Per-tile interior dark wood plank floor coverage (0..255 per corner: NW, NE, SW, SE) plus optional
/// center erosion hole ("broca" on <c>carpt29</c>), derived directly from FO2 <c>tp*</c>, <c>capb*</c>,
/// and <c>carpt01..32</c> floor tiles so wood floors erode organically into Klamath desert dirt.
/// </summary>
public readonly record struct KlamathWoodFloorTile(
    int Square,
    byte Nw,
    byte Ne,
    byte Sw,
    byte Se,
    byte CenterHole);

/// <summary>
/// Pure .NET high-resolution sculpted 3D terrain mesh, heightfield, sub-tile 400x400 RGBA splatmap, per-building
/// roof cluster plan, and thick 3D fractured Fallout 4 street/sidewalk/curb plan for Klamath Downtown (Map 9).
/// </summary>
public sealed record KlamathTerrainPlan(
    int MapId,
    int TileCount,
    int RoofTileCount,
    GroundPoint Origin,
    float[] Positions,
    float[] Normals,
    float[] Tangents,
    float[] SplatUvs,
    int[] Indices,
    byte[] SplatRgba,
    int SplatWidth,
    int SplatHeight,
    KlamathRoofCluster[] RoofClusters,
    KlamathStreetPlan? StreetPlan = null,
    float[]? TerrainHeights = null,
    float[]? SurfaceHeights = null,
    int HeightGridWidth = 0,
    int HeightGridHeight = 0,
    float[]? VertexColors = null,
    KlamathWoodFloorTile[]? WoodFloorTiles = null)
{
    /// <summary>Bilinearly samples the raw sculpted 3D terrain earth elevation at layout-local coordinates.</summary>
    public float SampleTerrainHeight(GroundPoint localPos) =>
        TerrainHeights != null && HeightGridWidth > 1 && HeightGridHeight > 1
            ? KlamathStreetMeshBuilder.SampleHeightGrid(TerrainHeights, HeightGridWidth, HeightGridHeight, KlamathStreetMeshBuilder.TerrainSubDiv, localPos, Origin)
            : 0f;

    /// <summary>
    /// Samples the exact walkable 3D ground elevation across sculpted earth, thick 3D crowned asphalt,
    /// carved 3D pothole bowls, crumbling 3D concrete slabs, and raised 3D sidewalks.
    /// </summary>
    public float SampleSurfaceHeight(GroundPoint localPos)
    {
        float swY = StreetPlan?.SampleSidewalkElevation(localPos, Origin) ?? 0f;
        if (swY > 0.001f) return swY;
        if (SurfaceHeights != null && HeightGridWidth > 1 && HeightGridHeight > 1)
            return KlamathStreetMeshBuilder.SampleHeightGrid(SurfaceHeights, HeightGridWidth, HeightGridHeight, KlamathStreetMeshBuilder.TerrainSubDiv, localPos, Origin);
        return SampleTerrainHeight(localPos);
    }
}

public static class KlamathTerrainBuilder
{
    public const int GridSize = 100;
    public const int SubRes = 4; // 4x4 sub-texels per FO2 tile -> 400x400 crisp organic street/curb/dirt transitions!

    private static string CleanArt(string? artName)
    {
        if (string.IsNullOrWhiteSpace(artName)) return "";
        string s = artName.Trim().ToLowerInvariant();
        return s.EndsWith(".frm", StringComparison.Ordinal) ? s[..^4] : s;
    }

    private static int TrailingNumber(string s, int prefixLen)
    {
        int n = 0;
        for (int i = prefixLen; i < s.Length && char.IsDigit(s[i]); i++)
            n = n * 10 + (s[i] - '0');
        return n;
    }

    /// <summary>
    /// Returns per-corner wood floor coverage (Nw, Ne, Sw, Se in 0..255) plus optional center erosion hole
    /// ("broca" on <c>carpt29</c>) directly measured from Fallout 2's authentic <c>tp*</c>, <c>capb*</c>, and
    /// <c>carpt01..32</c> floor FRM sprites so every wood floor erodes organically into Klamath desert dirt!
    /// </summary>
    private static (byte Nw, byte Ne, byte Sw, byte Se, byte Hole)? ClassifyWoodDeckCoverage(string s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        if (s.StartsWith("tp", StringComparison.Ordinal) || s.StartsWith("capb", StringComparison.Ordinal))
            return (255, 255, 255, 255, 0);
        if (!s.StartsWith("carpt", StringComparison.Ordinal))
            return null;
        int n = TrailingNumber(s, 5);
        return n switch
        {
            >= 30 => (255, 255, 255, 255, 0),
            29 => (255, 255, 255, 255, 240), // Buckner NE storage room: wood floorboard with organic dirt hole ("broca")!
            1 => (255, 255, 255, 195, 0),
            2 => (255, 250, 250, 82, 0),
            3 => (255, 250, 115, 138, 0),
            4 => (255, 255, 165, 155, 0),
            5 or 6 => (255, 255, 86, 250, 0),
            7 or 8 => (158, 255, 172, 255, 0),
            9 or 10 => (102, 245, 235, 255, 0),
            11 => (122, 142, 255, 255, 0),
            12 or 13 => (118, 128, 255, 250, 0),
            14 => (250, 98, 255, 245, 0),
            15 or 16 => (255, 122, 250, 185, 0),
            17 => (12, 32, 48, 198, 0),
            18 => (52, 52, 232, 246, 0),
            19 => (88, 68, 246, 236, 0),
            20 => (68, 32, 238, 82, 0),
            21 => (250, 88, 240, 88, 0),
            22 => (246, 92, 246, 92, 0),
            23 => (228, 62, 58, 18, 0),
            24 => (250, 246, 78, 82, 0),
            25 => (246, 250, 82, 62, 0),
            26 => (78, 238, 28, 82, 0),
            27 => (134, 255, 138, 255, 0),
            28 => (88, 250, 122, 250, 0),
            _ => (255, 255, 255, 255, 0)
        };
    }

    public static KlamathTerrainLayer ClassifyFloorArt(string artName)
    {
        if (string.IsNullOrEmpty(artName)) return KlamathTerrainLayer.Dirt;
        if (artName.StartsWith("road", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("epagh", StringComparison.OrdinalIgnoreCase))
            return KlamathTerrainLayer.Asphalt;
        if (artName.StartsWith("curb", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("rndcrn", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("cmt", StringComparison.OrdinalIgnoreCase))
            return KlamathTerrainLayer.Sidewalk;
        if (artName.StartsWith("gar", StringComparison.OrdinalIgnoreCase))
            return KlamathTerrainLayer.Garden;
        if (artName.StartsWith("tp", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("capb", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("carpt3", StringComparison.OrdinalIgnoreCase)
            || artName.Equals("carpt29", StringComparison.OrdinalIgnoreCase))
            return KlamathTerrainLayer.WoodInterior;
        return KlamathTerrainLayer.Dirt;
    }

    /// <summary>
    /// True for transparent roof-hole tiles (<c>fom1000</c>), Mapper2 bottom-edge scratchpad tiles (<c>reserved*</c>, <c>road*</c>),
    /// thin shack eave fascia strips (<c>jrt*</c>, <c>plk5000..7000</c>, <c>ruf3000..4000</c>), and thin broken ruin/parapet
    /// edge-trim strips (<c>tp001..tp076</c>, <c>tp084/092/100/108/116/118/126/141/143/144</c>) that must NOT generate full
    /// 1.73m x 2.0m solid roof slabs overflowing 1.7-2.2m beyond building walls.
    /// </summary>
    public static bool IsEmptyOrRuinTrimRoofArt(string artName)
    {
        if (string.IsNullOrWhiteSpace(artName)) return true;
        string s = CleanArt(artName);
        if (s.StartsWith("fom", StringComparison.Ordinal)
            || s.StartsWith("reserved", StringComparison.Ordinal)
            || s.StartsWith("road", StringComparison.Ordinal)
            || s.StartsWith("jrt", StringComparison.Ordinal))
            return true;
        if (s is "plk5000" or "plk6000" or "plk7000" or "ruf3000" or "ruf3001" or "ruf4000")
            return true;
        if (s.StartsWith("tp", StringComparison.Ordinal))
        {
            int num = TrailingNumber(s, 2);
            if (num > 0 && (num <= 76 || num is 84 or 92 or 100 or 108 or 116 or 118 or 126 or 141 or 143 or 144))
                return true;
        }
        return false;
    }

    public static KlamathRoofStyle ClassifyRoofArt(string artName)
    {
        if (string.IsNullOrEmpty(artName)) return KlamathRoofStyle.FlatWoodMetal;
        if (artName.StartsWith("wroof", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("extra", StringComparison.OrdinalIgnoreCase))
            return KlamathRoofStyle.WarehouseMetal;
        if (artName.StartsWith("plk", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("jrt", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("ruf", StringComparison.OrdinalIgnoreCase))
            return KlamathRoofStyle.CorrugatedShack;
        if (artName.StartsWith("enfl", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("rofgy", StringComparison.OrdinalIgnoreCase))
            return KlamathRoofStyle.FlatTar;
        if (artName.StartsWith("tp", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("fom", StringComparison.OrdinalIgnoreCase))
            return KlamathRoofStyle.RuinedRoof;
        return KlamathRoofStyle.FlatWoodMetal;
    }

    private static uint StreetHash(int gx, int gz, int salt)
    {
        uint h = (uint)(gx * 73856093 ^ gz * 19349663 ^ salt * 83492791);
        h ^= h >> 16;
        h *= 0x85EBCA6Bu;
        h ^= h >> 13;
        return h;
    }

    private static (bool Raised, bool Cracked, bool BrokenCurb, KlamathCurbDir CurbDir, bool StormDrain, KlamathRoundedCornerKind RoundKind) ClassifySidewalkTile(string s)
    {
        if (s.StartsWith("rndcrn", StringComparison.Ordinal))
        {
            KlamathRoundedCornerKind rk = TrailingNumber(s, 6) switch
            {
                5 => KlamathRoundedCornerKind.SouthWest,
                6 => KlamathRoundedCornerKind.NorthWest,
                7 => KlamathRoundedCornerKind.NorthEast,
                8 => KlamathRoundedCornerKind.SouthEast,
                _ => KlamathRoundedCornerKind.None
            };
            return (rk != KlamathRoundedCornerKind.None, false, false, KlamathCurbDir.None, false, rk);
        }
        if (!s.StartsWith("curb", StringComparison.Ordinal))
            return (false, false, false, KlamathCurbDir.None, false, KlamathRoundedCornerKind.None);

        int n = TrailingNumber(s, 4);
        // curb20..35 are crumbling concrete-to-dirt yard borders (NOT elevated street sidewalks!)
        if (n is >= 20 and <= 35)
            return (false, true, false, KlamathCurbDir.None, false, KlamathRoundedCornerKind.None);

        // Straight raised curbs facing each cardinal direction (verified against kladwtwn.map neighbor topology!)
        return n switch
        {
            2 or 5 or 6 => (true, false, false, KlamathCurbDir.South, false, KlamathRoundedCornerKind.None),
            7 => (true, true, false, KlamathCurbDir.South, false, KlamathRoundedCornerKind.None),
            8 or 44 => (true, false, false, KlamathCurbDir.West, false, KlamathRoundedCornerKind.None),
            9 => (true, false, false, KlamathCurbDir.West, true, KlamathRoundedCornerKind.None),
            11 => (true, false, false, KlamathCurbDir.East, false, KlamathRoundedCornerKind.None),
            12 => (true, false, false, KlamathCurbDir.East, true, KlamathRoundedCornerKind.None),
            13 or 48 => (true, false, false, KlamathCurbDir.North, false, KlamathRoundedCornerKind.None),
            16 or 17 or 54 => (true, false, false, KlamathCurbDir.None, false, KlamathRoundedCornerKind.None),
            18 or 19 => (true, true, false, KlamathCurbDir.None, false, KlamathRoundedCornerKind.None),
            36 or 38 => (true, true, true, KlamathCurbDir.South, false, KlamathRoundedCornerKind.None),
            37 or 39 => (true, true, true, KlamathCurbDir.West, false, KlamathRoundedCornerKind.None),
            40 or 41 => (true, true, true, KlamathCurbDir.East, false, KlamathRoundedCornerKind.None),
            42 or 43 => (true, true, true, KlamathCurbDir.North, false, KlamathRoundedCornerKind.None),
            _ => (true, false, false, KlamathCurbDir.None, false, KlamathRoundedCornerKind.None)
        };
    }

    /// <summary>
    /// Evaluates topology-exact concrete-vs-dirt weight at sub-tile UV (<paramref name="u"/>,<paramref name="v"/> in [0..1])
    /// for FO2 <c>curb20..35</c> crumbling concrete-to-dirt edge tiles directly from neighboring raised concrete slabs
    /// so broken concrete ALWAYS fuses onto its parent sidewalk/island and crumbles outward into dirt (ZERO floating rings or moats!).
    /// </summary>
    private static float BrokenSidewalkSubMask(
        string s, double u, double v,
        bool rN, bool rS, bool rW, bool rE,
        bool rNW, bool rNE, bool rSW, bool rSE)
    {
        if (!s.StartsWith("curb", StringComparison.Ordinal)) return 0f;
        int n = TrailingNumber(s, 4);

        // 1) Cardinal attachment to adjacent intact raised concrete sidewalk/island -> full concrete at shared edge, crumbling outward!
        double d = 0.0;
        if (rW) d = Math.Max(d, 1.0 - u);
        if (rE) d = Math.Max(d, u);
        if (rN) d = Math.Max(d, 1.0 - v);
        if (rS) d = Math.Max(d, v);

        // 2) Diagonal-only outer corner tile (e.g. the 4 corners around the center concrete island in the garden):
        //    rounded crumbling lobe tightly anchored to the touching corner vertex, tapering smoothly into bare dirt!
        if (d <= 0.0)
        {
            double diag = 0.0;
            if (rNW) diag = Math.Max(diag, 1.0 - Math.Sqrt(u * u + v * v));
            if (rNE) diag = Math.Max(diag, 1.0 - Math.Sqrt((1.0 - u) * (1.0 - u) + v * v));
            if (rSW) diag = Math.Max(diag, 1.0 - Math.Sqrt(u * u + (1.0 - v) * (1.0 - v)));
            if (rSE) diag = Math.Max(diag, 1.0 - Math.Sqrt((1.0 - u) * (1.0 - u) + (1.0 - v) * (1.0 - v)));
            if (diag > 0.0)
                return (float)Math.Clamp((diag - 0.18) / 0.42, 0.0, 1.0);
        }

        if (d > 0.0)
        {
            // curb20..23 are fuller worn concrete slabs; curb24..35 taper more aggressively into dirt
            double thresh = n <= 23 ? 0.22 : 0.34;
            return (float)Math.Clamp((d - thresh) / 0.32, 0.0, 1.0);
        }

        // 3) Standalone crumbling concrete patch with no raised neighbor (synthetic tests or isolated debris slabs):
        //    organic centered broken concrete fragment tapering cleanly on all sides!
        double cx = u - 0.5, cz = v - 0.5;
        double rad = 1.0 - Math.Sqrt(cx * cx + cz * cz) * 1.65;
        return (float)Math.Clamp((rad - 0.12) / 0.36, 0.0, 1.0);
    }

    /// <summary>Returns (asphaltWeight [0..1], damageWeight [0..1], hasGutterStripe, hasPothole, hasManhole) for road*/epagh* tiles.</summary>
    private static (float Asphalt, float Damage, bool GutterStripe, bool Pothole, bool Manhole) ClassifyAsphaltTile(string s)
    {
        if (s.StartsWith("road", StringComparison.Ordinal))
        {
            int n = TrailingNumber(s, 4);
            if (n is 35 or 39) return (0.95f, 0.55f, false, false, true);
            if (n <= 9) return (1.00f, 0.14f, n is 1 or 2 or 3 or 5 or 9, false, false);
            if (n <= 18) return (0.82f, 0.62f, false, n is 10 or 13 or 16, false);
            if (n <= 28) return (0.52f, 0.85f, false, false, false);
            return (0.34f, 0.92f, false, false, false);
        }
        if (s.StartsWith("epagh", StringComparison.Ordinal))
        {
            int n = TrailingNumber(s, 5);
            if (n >= 77) return (1.00f, 0.12f, true, false, false);         // pure intersection asphalt next to rndcrn*!
            if (n is >= 61 and <= 64) return (0.96f, 0.38f, true, true, false);
            if (n is >= 53 and <= 72) return (0.84f, 0.65f, true, n is 53 or 54 or 56 or 57 or 65 or 67, false);
            if (n <= 20) return (0.72f, 0.52f, true, false, false);         // dark asphalt along curb w/ light dirt edge
            if (n <= 44) return (0.48f, 0.82f, true, false, false);         // half-asphalt / half-dirt crumbling road
            return (0.24f, 0.90f, false, false, false);                     // epagh045..052: mostly dirt w/ broken asphalt rim
        }
        return (0f, 0f, false, false, false);
    }

    public static KlamathTerrainPlan Build(
        int mapId,
        MapLayer? layer,
        IReadOnlyList<PreviewFloor> floors,
        GroundPoint origin,
        Func<int, string> tileArtName,
        IReadOnlyList<GroundPoint>? cropPositions = null)
    {
        var occupied = new bool[GridSize, GridSize];
        var floorLayers = new KlamathTerrainLayer[GridSize, GridSize];
        var floorArts = new string[GridSize, GridSize];
        var raisedMask = new byte[GridSize * GridSize];

        for (int i = 0; i < floors.Count; i++)
        {
            PreviewFloor f = floors[i];
            int gx = 99 - (f.Square % 100);
            int gz = f.Square / 100;
            if ((uint)gx >= GridSize || (uint)gz >= GridSize) continue;
            string art = CleanArt(tileArtName((int)(f.Raw & 0xFFF)));
            occupied[gx, gz] = true;
            floorArts[gx, gz] = art;
            floorLayers[gx, gz] = ClassifyFloorArt(art);
        }

        // Demote stray 1x1 orphan WoodInterior tiles sitting isolated in bare wasteland dirt (e.g. capb000 at gx=4,gz=67)
        // so they never paint a pitch-black 1x1 square stain on open dirt outside ruins!
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!occupied[gx, gz] || floorLayers[gx, gz] != KlamathTerrainLayer.WoodInterior) continue;
                bool hasAdjInterior =
                    (gx > 0 && occupied[gx - 1, gz] && floorLayers[gx - 1, gz] == KlamathTerrainLayer.WoodInterior)
                    || (gx + 1 < GridSize && occupied[gx + 1, gz] && floorLayers[gx + 1, gz] == KlamathTerrainLayer.WoodInterior)
                    || (gz > 0 && occupied[gx, gz - 1] && floorLayers[gx, gz - 1] == KlamathTerrainLayer.WoodInterior)
                    || (gz + 1 < GridSize && occupied[gx, gz + 1] && floorLayers[gx, gz + 1] == KlamathTerrainLayer.WoodInterior);
                if (!hasAdjInterior)
                    floorLayers[gx, gz] = KlamathTerrainLayer.Dirt;
            }
        }

        // Extract connected roof tile clusters FIRST so interior floor cleanup knows every roofed building interior (Review 2!)
        var roofClusters = new List<KlamathRoofCluster>();
        int totalRoofTiles = 0;
        var urbanWoodRoofSquares = new HashSet<int>();
        if (layer != null)
        {
            var roofArts = new Dictionary<int, string>();
            for (int sq = 0; sq < layer.Tiles.Length; sq++)
            {
                SquareTile t = layer.Tiles[sq];
                if (t.RoofId == 1 || (t.RoofFlags & 1) != 0) continue;
                string rArt = tileArtName(t.RoofId);
                if (IsEmptyOrRuinTrimRoofArt(rArt)) continue;
                roofArts[sq] = rArt;
            }
            totalRoofTiles = roofArts.Count;

            var visited = new HashSet<int>();
            var queue = new Queue<int>();
            int clusterIdx = 0;
            foreach (int startSq in roofArts.Keys)
            {
                if (!visited.Add(startSq)) continue;
                var comp = new List<int>();
                queue.Enqueue(startSq);
                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    comp.Add(cur);
                    int rGz = cur / 100;
                    int rGx = 99 - (cur % 100);
                    foreach (var (dx, dz) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                    {
                        int nx = rGx + dx, nz = rGz + dz;
                        if ((uint)nx >= GridSize || (uint)nz >= GridSize) continue;
                        int nsq = nz * 100 + (99 - nx);
                        if (roofArts.ContainsKey(nsq) && visited.Add(nsq))
                            queue.Enqueue(nsq);
                    }
                }

                double minX = double.MaxValue, maxX = double.MinValue;
                double minZ = double.MaxValue, maxZ = double.MinValue;
                var styleCounts = new int[5];
                var skylightSqs = new List<int>();
                int woodCount = 0;
                foreach (int sq in comp)
                {
                    GroundPoint c = FalloutGrid.SquareCenter(sq) - origin;
                    minX = Math.Min(minX, c.X - FalloutGrid.FloorWidth * 0.5);
                    maxX = Math.Max(maxX, c.X + FalloutGrid.FloorWidth * 0.5);
                    minZ = Math.Min(minZ, c.Z - FalloutGrid.FloorDepth * 0.5);
                    maxZ = Math.Max(maxZ, c.Z + FalloutGrid.FloorDepth * 0.5);
                    string rArtName = roofArts[sq];
                    styleCounts[(int)ClassifyRoofArt(rArtName)]++;
                    if (CleanArt(rArtName).StartsWith("extra", StringComparison.Ordinal))
                        skylightSqs.Add(sq);
                    int cGx = 99 - (sq % 100), cGz = sq / 100;
                    if ((uint)cGx < GridSize && (uint)cGz < GridSize && floorLayers[cGx, cGz] == KlamathTerrainLayer.WoodInterior)
                        woodCount++;
                }

                int bestStyle = 0;
                for (int s = 1; s < styleCounts.Length; s++)
                    if (styleCounts[s] > styleCounts[bestStyle]) bestStyle = s;

                // Prune tiny 1-4 tile orphan floating ruin roof fragments (e.g. lone tp126 hovering over WANTED/NE ruins)
                if ((KlamathRoofStyle)bestStyle == KlamathRoofStyle.RuinedRoof && comp.Count <= 4)
                    continue;

                var rc = new KlamathRoofCluster(
                    $"KlaRoof_{clusterIdx++:D2}",
                    (KlamathRoofStyle)bestStyle,
                    comp.ToArray(),
                    new HashSet<int>(comp),
                    minX, maxX, minZ, maxZ,
                    new GroundPoint((minX + maxX) * 0.5, (minZ + maxZ) * 0.5),
                    skylightSqs.Count > 0 ? skylightSqs.ToArray() : null);
                roofClusters.Add(rc);

                if (rc.Style != KlamathRoofStyle.CorrugatedShack && woodCount >= 4)
                    foreach (int sq in comp) urbanWoodRoofSquares.Add(sq);
            }
        }

        // Demote isolated crumbling road20..33 tiles sitting inside ruined wood-floored buildings (e.g. road28 inside Door 54's
        // SE ruined house surrounded by carpt02/06/17/20/25/26) to bare Dirt so NO stray asphalt chunk spawns inside wooden ruins (Item 1)!
        for (int gz = 1; gz < GridSize - 1; gz++)
        {
            for (int gx = 1; gx < GridSize - 1; gx++)
            {
                if (!occupied[gx, gz] || floorLayers[gx, gz] != KlamathTerrainLayer.Asphalt) continue;
                string art = floorArts[gx, gz] ?? "";
                if (!art.StartsWith("road", StringComparison.Ordinal) || TrailingNumber(art, 4) < 20) continue;
                int woodOrCarptNbr = 0;
                bool touchesRoad = false;
                foreach (var (dx, dz) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                {
                    string na = floorArts[gx + dx, gz + dz] ?? "";
                    if (na.StartsWith("carpt", StringComparison.Ordinal) || na.StartsWith("tp", StringComparison.Ordinal))
                        woodOrCarptNbr++;
                    if (na.StartsWith("road", StringComparison.Ordinal) || na.StartsWith("epagh", StringComparison.Ordinal))
                        touchesRoad = true;
                }
                if (woodOrCarptNbr >= 2 && !touchesRoad)
                {
                    floorLayers[gx, gz] = KlamathTerrainLayer.Dirt;
                    floorArts[gx, gz] = "edg4007";
                }
            }
        }

        // Review 2 & V5 Items 1/18/20: Promote ONLY bare interior dirt patches boxed inside intact wood rooms to WoodInterior,
        // NEVER overwriting carpt01..29 organic wood-to-dirt erosion tiles or carpt29 floor holes!
        for (int pass = 0; pass < 2; pass++)
        {
            var toPromote = new List<(int Gx, int Gz)>();
            for (int gz = 1; gz < GridSize - 1; gz++)
            {
                for (int gx = 1; gx < GridSize - 1; gx++)
                {
                    if (!occupied[gx, gz] || floorLayers[gx, gz] == KlamathTerrainLayer.WoodInterior) continue;
                    string art = floorArts[gx, gz] ?? "";
                    // Preserve EVERY authentic FO2 eroded wood-to-dirt transition (carpt01..29)!
                    if (art.StartsWith("carpt", StringComparison.Ordinal)) continue;
                    var sw = ClassifySidewalkTile(art);
                    // Never turn exterior raised street sidewalks or pure intact asphalt streets into interior wood!
                    if (sw.Raised || (art.StartsWith("road", StringComparison.Ordinal) && TrailingNumber(art, 4) <= 9) || art.StartsWith("epagh", StringComparison.Ordinal))
                        continue;

                    bool wW = occupied[gx - 1, gz] && floorLayers[gx - 1, gz] == KlamathTerrainLayer.WoodInterior;
                    bool wE = occupied[gx + 1, gz] && floorLayers[gx + 1, gz] == KlamathTerrainLayer.WoodInterior;
                    bool wN = occupied[gx, gz - 1] && floorLayers[gx, gz - 1] == KlamathTerrainLayer.WoodInterior;
                    bool wS = occupied[gx, gz + 1] && floorLayers[gx, gz + 1] == KlamathTerrainLayer.WoodInterior;
                    int wCnt = (wW ? 1 : 0) + (wE ? 1 : 0) + (wN ? 1 : 0) + (wS ? 1 : 0);

                    int sq = gz * 100 + (99 - gx);
                    bool underWoodRoof = urbanWoodRoofSquares.Contains(sq);
                    int rNbrs = 0;
                    if (underWoodRoof)
                    {
                        foreach (var (dx, dz) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                            if (urbanWoodRoofSquares.Contains((gz + dz) * 100 + (99 - (gx + dx)))) rNbrs++;
                    }

                    if (wCnt >= 3 || (wW && wE) || (wN && wS) || (underWoodRoof && wCnt >= 2 && rNbrs >= 3))
                        toPromote.Add((gx, gz));
                }
            }
            foreach (var (gx, gz) in toPromote)
            {
                floorLayers[gx, gz] = KlamathTerrainLayer.WoodInterior;
                floorArts[gx, gz] = "tp159";
            }
        }

        // Build complete per-tile interior wood deck plan directly from finalized floorArts so EVERY intact wood tile,
        // promoted interior tile, eroded carpt01..28 ruin edge, and carpt29 floor hole ("broca") receives real 2K wood planks!
        var intactRoofSquares = new HashSet<int>();
        foreach (KlamathRoofCluster rc in roofClusters)
        {
            if (rc.Style == KlamathRoofStyle.RuinedRoof) continue;
            foreach (int sq in rc.Squares) intactRoofSquares.Add(sq);
        }

        var rawWoodCov = new (byte Nw, byte Ne, byte Sw, byte Se, byte Hole)?[GridSize, GridSize];
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!occupied[gx, gz]) continue;
                string art = floorArts[gx, gz] ?? "";
                var cov = ClassifyWoodDeckCoverage(art);
                if (!cov.HasValue) continue;
                // Skip isolated 1x1 orphan capb/tp tiles sitting alone in open dirt outside ruins
                if (!art.StartsWith("carpt", StringComparison.Ordinal))
                {
                    bool hasWoodNbr =
                        (gx > 0 && occupied[gx - 1, gz] && ClassifyWoodDeckCoverage(floorArts[gx - 1, gz] ?? "").HasValue)
                        || (gx + 1 < GridSize && occupied[gx + 1, gz] && ClassifyWoodDeckCoverage(floorArts[gx + 1, gz] ?? "").HasValue)
                        || (gz > 0 && occupied[gx, gz - 1] && ClassifyWoodDeckCoverage(floorArts[gx, gz - 1] ?? "").HasValue)
                        || (gz + 1 < GridSize && occupied[gx, gz + 1] && ClassifyWoodDeckCoverage(floorArts[gx, gz + 1] ?? "").HasValue);
                    if (!hasWoodNbr) continue;
                }
                rawWoodCov[gx, gz] = cov.Value;
            }
        }

        bool IsOpenBareDirt(int tx, int tz)
        {
            if ((uint)tx >= GridSize || (uint)tz >= GridSize || !occupied[tx, tz]) return true;
            if (rawWoodCov[tx, tz].HasValue) return false;
            KlamathTerrainLayer lyr = floorLayers[tx, tz];
            if (lyr is KlamathTerrainLayer.Sidewalk or KlamathTerrainLayer.Asphalt or KlamathTerrainLayer.WoodInterior)
                return false;
            int nsq = tz * 100 + (99 - tx);
            return !intactRoofSquares.Contains(nsq);
        }

        byte TaperRuinCorner(byte val, int gx, int gz, int dx, int dz)
        {
            bool dX = IsOpenBareDirt(gx + dx, gz);
            bool dZ = IsOpenBareDirt(gx, gz + dz);
            bool dDiag = IsOpenBareDirt(gx + dx, gz + dz);
            if (dX && dZ) return Math.Min(val, (byte)24);
            if (dX || dZ) return Math.Min(val, (byte)108);
            if (dDiag) return Math.Min(val, (byte)185);
            return val;
        }

        var woodFloorTiles = new List<KlamathWoodFloorTile>(512);
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (rawWoodCov[gx, gz] is not { } c) continue;
                int sq = gz * 100 + (99 - gx);
                string art = floorArts[gx, gz] ?? "";
                bool isErodedRuinTile = (art.StartsWith("carpt", StringComparison.Ordinal) && TrailingNumber(art, 5) < 29)
                    || !intactRoofSquares.Contains(sq);

                byte nw = c.Nw, ne = c.Ne, sw = c.Sw, se = c.Se;
                if (isErodedRuinTile)
                {
                    nw = TaperRuinCorner(nw, gx, gz, -1, -1);
                    ne = TaperRuinCorner(ne, gx, gz, +1, -1);
                    sw = TaperRuinCorner(sw, gx, gz, -1, +1);
                    se = TaperRuinCorner(se, gx, gz, +1, +1);
                }
                woodFloorTiles.Add(new KlamathWoodFloorTile(sq, nw, ne, sw, se, c.Hole));
            }
        }

        // First pass: extract raised concrete sidewalk tiles, curbs, rounded corners & street prop placements
        var sidewalkTiles = new List<KlamathSidewalkTile>(512);
        var streetProps = new List<KlamathStreetPropPlacement>(256);

        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!occupied[gx, gz]) continue;
                string art = floorArts[gx, gz] ?? "";
                int sq = gz * 100 + (99 - gx);
                GroundPoint center = FalloutGrid.SquareCenter(sq) - origin;
                var sw = ClassifySidewalkTile(art);

                if (sw.Raised)
                {
                    raisedMask[gz * GridSize + gx] = sw.RoundKind != KlamathRoundedCornerKind.None
                        ? (byte)((byte)sw.RoundKind + 1)
                        : (byte)1;

                    sidewalkTiles.Add(new KlamathSidewalkTile(
                        gx, gz, center, sw.Cracked, sw.BrokenCurb, sw.CurbDir, sw.StormDrain, sw.RoundKind));

                    // Place 3D FO4 recessed storm drain grate on exact FO2 curb09 / curb12 tiles!
                    if (sw.StormDrain && sw.CurbDir != KlamathCurbDir.None)
                    {
                        (GroundPoint edgePos, float yaw) = CurbEdgeAnchor(center, sw.CurbDir);
                        streetProps.Add(new KlamathStreetPropPlacement(KlamathStreetPropKind.StormDrain, edgePos, yaw, 1.0f, gx * 31 + gz));
                    }
                    // Place 3D FO4 shattered concrete curb blocks on exact FO2 curb36..43b tiles!
                    else if (sw.BrokenCurb && sw.CurbDir != KlamathCurbDir.None)
                    {
                        (GroundPoint edgePos, float yaw) = CurbEdgeAnchor(center, sw.CurbDir);
                        uint h = StreetHash(gx, gz, 11);
                        streetProps.Add(new KlamathStreetPropPlacement(KlamathStreetPropKind.BrokenCurb, edgePos, yaw, 0.96f, (int)(h & 0x7FFF)));
                    }
                }
                else if (art.StartsWith("curb", StringComparison.Ordinal))
                {
                    // Crumbling concrete-to-dirt edge (curb20..35): scatter FO4 broken concrete chunks on ~50% of tiles!
                    uint h = StreetHash(gx, gz, 23);
                    if ((h % 2u) == 0u)
                    {
                        double jx = (((h >> 4) & 31u) / 31.0 - 0.5) * 0.90;
                        double jz = (((h >> 9) & 31u) / 31.0 - 0.5) * 1.00;
                        float yaw = ((h >> 14) & 63u) * (MathF.Tau / 64f);
                        float sc = 0.65f + (((h >> 20) & 15u) / 15f) * 0.40f;
                        streetProps.Add(new KlamathStreetPropPlacement(
                            KlamathStreetPropKind.ConcreteChunk,
                            new GroundPoint(center.X + jx, center.Z + jz),
                            yaw, sc, (int)(h & 0x7FFF)));
                    }
                }
                else if (floorLayers[gx, gz] == KlamathTerrainLayer.Asphalt)
                {
                    var asph = ClassifyAsphaltTile(art);
                    uint h = StreetHash(gx, gz, 37);
                    if (asph.Manhole)
                    {
                        streetProps.Add(new KlamathStreetPropPlacement(KlamathStreetPropKind.Manhole, center, 0f, 1.0f, (int)(h & 0x7FFF)));
                    }
                    else if (asph.Asphalt is > 0.18f and < 0.68f && (h % 4u) == 0u)
                    {
                        // Additional FO4 jagged asphalt chunks scattered slightly into eroded dirt margins
                        double jx = (((h >> 4) & 31u) / 31.0 - 0.5) * 1.05;
                        double jz = (((h >> 9) & 31u) / 31.0 - 0.5) * 1.15;
                        float yaw = ((h >> 14) & 63u) * (MathF.Tau / 64f);
                        float sc = 0.62f + (((h >> 20) & 15u) / 15f) * 0.42f;
                        streetProps.Add(new KlamathStreetPropPlacement(
                            KlamathStreetPropKind.AsphaltChunk,
                            new GroundPoint(center.X + jx, center.Z + jz),
                            yaw, sc, (int)(h & 0x7FFF)));
                    }
                }
            }
        }

        // Build individual narrow 3D hand-hoed crop soil beds BEFORE filling splatmap B channel
        // so splat.B marks ONLY the lumpy raised crop rows (leaving clean dry frontier earth walkways between rows!)
        KlamathCropMoundSegment[] cropMounds = KlamathStreetMeshBuilder.BuildCropMoundSegments(
            cropPositions, occupied, floorLayers, origin);

        // Build high-precision 400x400 sub-tile splatmap (R=Asphalt, G=Sidewalk, B=CropRowTilledSoil, A=WoodInterior, Base=Dirt)
        // AND 400x400 detail map (R=AsphaltDamage, G=PreWarGutterLine, B=CurbContactAO, A=CrackedSidewalk)
        const int sW = GridSize * SubRes;
        const int sH = GridSize * SubRes;
        var rawSplat = new float[sW * sH * 4];
        var rawDetail = new float[sW * sH * 4];

        bool HasRaised(int tx, int tz) => (uint)tx < GridSize && (uint)tz < GridSize && raisedMask[tz * GridSize + tx] != 0;

        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!occupied[gx, gz]) continue;
                string art = floorArts[gx, gz] ?? "";
                KlamathTerrainLayer layerKind = floorLayers[gx, gz];
                var sw = ClassifySidewalkTile(art);
                var asph = layerKind == KlamathTerrainLayer.Asphalt ? ClassifyAsphaltTile(art) : default;

                // Neighboring raised curbs around an asphalt tile -> crisp gutter contact AO & subtle faded edge stripe!
                bool curbN = HasRaised(gx, gz - 1);
                bool curbS = HasRaised(gx, gz + 1);
                bool curbW = HasRaised(gx - 1, gz);
                bool curbE = HasRaised(gx + 1, gz);

                for (int sz = 0; sz < SubRes; sz++)
                {
                    double v = (sz + 0.5) / SubRes;
                    int py = gz * SubRes + sz;
                    double fz = gz + v;
                    double wz = (fz - 0.5) * FalloutGrid.FloorDepth - origin.Z;
                    for (int sx = 0; sx < SubRes; sx++)
                    {
                        double u = (sx + 0.5) / SubRes;
                        int px = gx * SubRes + sx;
                        int idx = (py * sW + px) * 4;
                        double fx = gx + u;
                        double wx = (fx - 0.5) * FalloutGrid.FloorWidth - origin.X;

                        if (layerKind == KlamathTerrainLayer.WoodInterior)
                        {
                            rawSplat[idx + 3] = 1f;
                        }
                        else if (layerKind == KlamathTerrainLayer.Garden)
                        {
                            // Narrow organic tilled soil row ONLY under the actual crop rows (ZERO square dark mud carpets!)
                            var (moundSoilW, _, _) = KlamathStreetMeshBuilder.EvalCropMound(wx, wz, cropMounds);
                            rawSplat[idx + 2] = moundSoilW;
                        }
                        else if (layerKind == KlamathTerrainLayer.Dirt && cropMounds.Length > 0)
                        {
                            // Allow crop row tapered pillow ends to feather seamlessly onto adjacent dirt tiles
                            var (moundSoilW, _, _) = KlamathStreetMeshBuilder.EvalCropMound(wx, wz, cropMounds);
                            if (moundSoilW > 0.01f) rawSplat[idx + 2] = moundSoilW;
                        }
                        else if (layerKind == KlamathTerrainLayer.Sidewalk)
                        {
                            if (sw.RoundKind != KlamathRoundedCornerKind.None)
                            {
                                // Rounded intersection corner: concrete inside quarter-ellipse, pure dark asphalt outside!
                                bool inside = KlamathStreetPlan.IsInsideRoundedCorner(sw.RoundKind, u, v);
                                if (inside)
                                    rawSplat[idx + 1] = 1f;
                                else
                                {
                                    rawSplat[idx + 0] = 1f; // dark FO4 asphalt in outer corner spandrel!
                                    rawDetail[idx + 2] = 0.72f; // crisp curved curb shadow right along the arc!
                                }
                            }
                            else if (sw.Raised)
                            {
                                rawSplat[idx + 1] = 1f;
                                if (sw.Cracked) rawDetail[idx + 3] = 1f;
                            }
                            else if (art.StartsWith("cmt", StringComparison.Ordinal))
                            {
                                rawSplat[idx + 1] = 0.85f;
                            }
                            else
                            {
                                // curb20..35: topology-exact broken concrete anchored to neighboring raised slabs, tapering into dirt!
                                float cw = BrokenSidewalkSubMask(
                                    art, u, v,
                                    curbN, curbS, curbW, curbE,
                                    HasRaised(gx - 1, gz - 1), HasRaised(gx + 1, gz - 1),
                                    HasRaised(gx - 1, gz + 1), HasRaised(gx + 1, gz + 1));
                                rawSplat[idx + 1] = cw;
                                rawDetail[idx + 3] = cw > 0.05f ? 1f : 0f;
                            }
                        }
                        else if (layerKind == KlamathTerrainLayer.Asphalt)
                        {
                            // For partial crumbling asphalt tiles (asph.Asphalt < 0.85), bias asphalt toward adjacent curbs/intact road
                            float aw = asph.Asphalt;
                            if (aw < 0.85f)
                            {
                                float dirBias = 0f;
                                if (curbN) dirBias += (float)(1.0 - v) * 0.45f;
                                if (curbS) dirBias += (float)v * 0.45f;
                                if (curbW) dirBias += (float)(1.0 - u) * 0.45f;
                                if (curbE) dirBias += (float)u * 0.45f;
                                aw = Math.Clamp(aw + dirBias - 0.14f, 0f, 1f);
                            }
                            rawSplat[idx + 0] = aw;
                            rawDetail[idx + 0] = asph.Damage;

                            // Compute curb gutter contact AO (0..0.38 tile inward from curb) & faded FO2 gutter edge stripe!
                            float distCurb = 1f;
                            if (curbN) distCurb = MathF.Min(distCurb, (float)v);
                            if (curbS) distCurb = MathF.Min(distCurb, (float)(1.0 - v));
                            if (curbW) distCurb = MathF.Min(distCurb, (float)u);
                            if (curbE) distCurb = MathF.Min(distCurb, (float)(1.0 - u));

                            if (distCurb < 0.45f)
                            {
                                rawDetail[idx + 2] = Math.Clamp((0.42f - distCurb) / 0.42f, 0f, 1f);
                                // Subtle weathered pre-war gutter edge band (like FO2 road01/02/05/09 & epagh077..084!)
                                if (asph.GutterStripe && distCurb is >= 0.08f and <= 0.28f)
                                    rawDetail[idx + 1] = 0.85f;
                            }
                        }
                    }
                }
            }
        }

        // Single-pass organic smoothing on 400x400 splat (keep raised sidewalks & interiors sharp, soften dirt/asphalt edges!)
        var splat = new byte[sW * sH * 4];
        var detail = new byte[sW * sH * 4];
        for (int py = 0; py < sH; py++)
        {
            int gz = py / SubRes;
            for (int px = 0; px < sW; px++)
            {
                int gx = px / SubRes;
                int dst = (py * sW + px) * 4;
                bool crisp = raisedMask[gz * GridSize + gx] != 0 || floorLayers[gx, gz] == KlamathTerrainLayer.WoodInterior;
                float cW = crisp ? 0.88f : 0.56f;
                float nW = (1f - cW) * 0.25f;

                for (int ch = 0; ch < 4; ch++)
                {
                    float sSum = rawSplat[dst + ch] * cW;
                    float dSum = rawDetail[dst + ch] * 0.64f;
                    float wS = cW, wD = 0.64f;
                    void Acc(int nx, int ny)
                    {
                        if ((uint)nx >= sW || (uint)ny >= sH) return;
                        int ni = (ny * sW + nx) * 4;
                        sSum += rawSplat[ni + ch] * nW;
                        wS += nW;
                        dSum += rawDetail[ni + ch] * 0.09f;
                        wD += 0.09f;
                    }
                    Acc(px - 1, py); Acc(px + 1, py); Acc(px, py - 1); Acc(px, py + 1);
                    splat[dst + ch] = (byte)Math.Clamp((int)MathF.Round((sSum / wS) * 255f), 0, 255);
                    detail[dst + ch] = (byte)Math.Clamp((int)MathF.Round((dSum / wD) * 255f), 0, 255);
                }
            }
        }

        // Extract 400x400 single-channel scalar fields for physical 3D terrain sculpting & thick 3D fractured pavement slabs!
        var subAsphalt = new float[sW * sH];
        var subAsphaltDmg = new float[sW * sH];
        var subCurbAo = new float[sW * sH];
        var subCrumbleConc = new float[sW * sH];
        for (int py = 0; py < sH; py++)
        {
            int gz = py / SubRes;
            for (int px = 0; px < sW; px++)
            {
                int gx = px / SubRes;
                int sIdx = py * sW + px;
                int rawIdx = sIdx * 4;
                subAsphalt[sIdx] = rawSplat[rawIdx + 0];
                subAsphaltDmg[sIdx] = rawDetail[rawIdx + 0];
                subCurbAo[sIdx] = rawDetail[rawIdx + 2];
                // Crumbling yard concrete = sidewalk weight on NON-raised, NON-cmt tiles (curb20..35)
                if (raisedMask[gz * GridSize + gx] == 0 && !(floorArts[gx, gz] ?? "").StartsWith("cmt", StringComparison.Ordinal))
                    subCrumbleConc[sIdx] = rawSplat[rawIdx + 1];
            }
        }

        // 1) Extract organic jagged 3D pothole craters directly from FO2 road/epagh tiles (replacing flat alpha decals!)
        KlamathPotholeCrater[] potholeCraters = KlamathStreetMeshBuilder.BuildPotholeCraters(
            occupied, floorLayers, floorArts, raisedMask, origin, ClassifyAsphaltTile);

        // 2) Build high-resolution 6x6-per-tile sculpted 3D terrain mesh (hills, gullies, crop mounds, sediment drifts, crater bowls!)
        KlamathStreetMeshBuilder.SculptedTerrainResult sculptedTerrain = KlamathStreetMeshBuilder.BuildSculptedTerrainMesh(
            occupied, floorLayers, floorArts, raisedMask, subAsphalt, subAsphaltDmg, subCrumbleConc, potholeCraters, cropMounds, origin);

        var surfaceHeights = (float[])sculptedTerrain.HeightGrid.Clone();

        // 3) Build thick 3D fractured asphalt pavement slab (8x8 sub-cells/tile, physical thickness, V-cracks, holes & vertical lips!)
        KlamathStreetMeshBuilder.FracturedSlabResult asphalt3D = KlamathStreetMeshBuilder.BuildThickFracturedAsphaltMesh(
            occupied, raisedMask, subAsphalt, subAsphaltDmg, subCurbAo,
            sculptedTerrain.HeightGrid, surfaceHeights,
            sculptedTerrain.HeightGridWidth, sculptedTerrain.HeightGridHeight,
            potholeCraters, origin);
        streetProps.AddRange(asphalt3D.EdgeRubbleProps);

        // 4) Build thick 3D fractured crumbling concrete yard slabs (curb20..35, 6x6 sub-cells/tile, physical thickness & cracks!)
        KlamathStreetMeshBuilder.FracturedSlabResult concrete3D = KlamathStreetMeshBuilder.BuildThickCrumblingConcreteMesh(
            occupied, raisedMask, subCrumbleConc,
            sculptedTerrain.HeightGrid, surfaceHeights,
            sculptedTerrain.HeightGridWidth, sculptedTerrain.HeightGridHeight,
            origin);
        streetProps.AddRange(concrete3D.EdgeRubbleProps);

        int tileCount = 0;
        for (int gz = 0; gz < GridSize; gz++)
            for (int gx = 0; gx < GridSize; gx++)
                if (occupied[gx, gz]) tileCount++;

        var streetPlan = new KlamathStreetPlan(
            sidewalkTiles.ToArray(),
            streetProps.ToArray(),
            raisedMask,
            detail,
            sW,
            sH,
            asphalt3D.Mesh,
            concrete3D.Mesh,
            potholeCraters,
            cropMounds);

        return new KlamathTerrainPlan(
            mapId,
            tileCount,
            totalRoofTiles,
            origin,
            sculptedTerrain.Positions,
            sculptedTerrain.Normals,
            sculptedTerrain.Tangents,
            sculptedTerrain.SplatUvs,
            sculptedTerrain.Indices,
            splat,
            sW,
            sH,
            roofClusters.ToArray(),
            streetPlan,
            sculptedTerrain.HeightGrid,
            surfaceHeights,
            sculptedTerrain.HeightGridWidth,
            sculptedTerrain.HeightGridHeight,
            sculptedTerrain.VertexColors,
            woodFloorTiles.ToArray());
    }

    private static (GroundPoint Pos, float Yaw) CurbEdgeAnchor(GroundPoint tileCenter, KlamathCurbDir dir)
    {
        // GLB local convention (Blender -Y exported to Godot +Z): Yaw=0 faces +Z (South); Yaw=PI faces -Z (North);
        // Yaw=-PI/2 faces -X (West); Yaw=+PI/2 faces +X (East).
        double halfW = FalloutGrid.FloorWidth * 0.5;
        double halfD = FalloutGrid.FloorDepth * 0.5;
        return dir switch
        {
            KlamathCurbDir.South => (new GroundPoint(tileCenter.X, tileCenter.Z + halfD - 0.08), 0f),
            KlamathCurbDir.North => (new GroundPoint(tileCenter.X, tileCenter.Z - halfD + 0.08), MathF.PI),
            KlamathCurbDir.West => (new GroundPoint(tileCenter.X - halfW + 0.08, tileCenter.Z), -MathF.PI * 0.5f),
            KlamathCurbDir.East => (new GroundPoint(tileCenter.X + halfW - 0.08, tileCenter.Z), MathF.PI * 0.5f),
            _ => (tileCenter, 0f)
        };
    }
}
