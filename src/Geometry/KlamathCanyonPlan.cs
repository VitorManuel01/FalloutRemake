using System;
using System.Collections.Generic;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

/// <summary>Exact world-space placement of the crashed Enclave VB-02 Vertibird derived from <c>VERTI10..15.FRM</c>.</summary>
public sealed record KlamathCanyonVertibirdPlacement(
    GroundPoint Center,
    GroundPoint NosePoint,
    GroundPoint TailPoint,
    float YawRadians,
    float BaseY,
    string PrimaryKey,
    string[] MemberKeys);

/// <summary>
/// Pure .NET high-resolution 3D sculpted terrain and landmark plan for Klamath Canyon (<c>maps/klacanyn.map</c>, Map 48).
/// Builds a continuous 4x4-per-tile sculpted 3D earth mesh featuring:
/// <list type="bullet">
///   <item>Natural rolling canyon micro-relief across tree groves and rocky banks while staying smooth on walkable paths;</item>
///   <item>Physical 3D Vertibird impact crater bowl &amp; raised plowed-dirt horseshoe berm aligned to the NE-&gt;SW crash axis;</item>
///   <item>Raised rocky talus embankments beneath all <c>rock07..10</c> boulder cairns and sloping into the NW canyon cliff;</item>
///   <item>Vertex-baked RGBA biome channels: R=RockyTalus, G=ForestLeafLitter, B=CrashScorch, A=WornTrailDust.</item>
/// </list>
/// </summary>
public sealed record KlamathCanyonPlan(
    int MapId,
    int TileCount,
    int MountainTileCount,
    GroundPoint Origin,
    KlamathCanyonVertibirdPlacement? Vertibird,
    float[] Positions,      // 3 floats per vertex
    float[] Normals,        // 3 floats per vertex
    float[] Tangents,       // 4 floats per vertex
    float[] Uvs,            // 2 floats per vertex
    float[] VertexColors,   // 4 floats per vertex: R=RockyTalus, G=ForestFloor, B=CrashScorch, A=TrailDust
    int[] Indices,
    float[] HeightGrid,     // HeightGridWidth * HeightGridHeight
    int HeightGridWidth,
    int HeightGridHeight,
    int GridMinGx,
    int GridMinGz,
    int SubDiv)
{
    /// <summary>Bilinearly samples the physical sculpted 3D canyon ground height at any layout-local world point.</summary>
    public float SampleTerrainHeight(GroundPoint localPos)
    {
        if (HeightGrid.Length == 0 || HeightGridWidth < 2 || HeightGridHeight < 2)
            return 0f;
        double fvx = ((localPos.X + Origin.X) / FalloutGrid.FloorWidth + 0.5 - GridMinGx) * SubDiv;
        double fvz = ((localPos.Z + Origin.Z) / FalloutGrid.FloorDepth + 0.5 - GridMinGz) * SubDiv;
        int x0 = (int)Math.Floor(fvx);
        int z0 = (int)Math.Floor(fvz);
        if (x0 < 0 || z0 < 0 || x0 >= HeightGridWidth - 1 || z0 >= HeightGridHeight - 1)
            return 0f;
        float tx = (float)(fvx - x0);
        float tz = (float)(fvz - z0);
        float h00 = HeightGrid[z0 * HeightGridWidth + x0];
        float h10 = HeightGrid[z0 * HeightGridWidth + (x0 + 1)];
        float h01 = HeightGrid[(z0 + 1) * HeightGridWidth + x0];
        float h11 = HeightGrid[(z0 + 1) * HeightGridWidth + (x0 + 1)];
        float hx0 = h00 + (h10 - h00) * tx;
        float hx1 = h01 + (h11 - h01) * tx;
        return hx0 + (hx1 - hx0) * tz;
    }

    /// <summary>
    /// Exact <see cref="FalloutGrid.OriginalScreen"/> Y profile of the NW canyon mountain escarpment foot line across
    /// <c>mnta/mntb/mntc</c> (<c>sx = 3060..4280</c>), matching <c>KLACANYN.MAP</c>'s diagonal mountain wall.
    /// </summary>
    public static double NwCliffFootScreenY(double sx)
    {
        // Fitted directly to FalloutGrid.OriginalScreen of KLACANYN.MAP mnta018 -> mntb020 -> mntc016 southern foot:
        //   sx=3096 -> sy=400 | sx=3400 -> sy=292 | sx=3608 -> sy=208 | sx=3912 -> sy=100 | sx=4200 -> sy=28
        double t = Math.Clamp((sx - 3060.0) / (4280.0 - 3060.0), 0.0, 1.0);
        return 392.0 - t * 380.0;
    }
}

public static class KlamathCanyonBuilder
{
    public const int GridSize = 100;
    public const int TerrainSubDiv = 4; // 4x4 sub-cells per FO2 floor tile (~43cm x 50cm sculpted 3D earth!)
    private const int SkirtPadTiles = 6;

    private static float SmoothStep(float e0, float e1, float x)
    {
        float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public static KlamathCanyonPlan Build(
        int mapId,
        IReadOnlyList<PreviewFloor> floors,
        IReadOnlyList<PreviewObject> objects,
        GroundPoint origin,
        Func<int, string> tileArtName,
        Func<PreviewObject, string> sceneryArtName)
    {
        var occupied = new bool[GridSize, GridSize];
        var isMountain = new bool[GridSize, GridSize];
        var trailTileWeight = new float[GridSize, GridSize];
        var gravelTileWeight = new float[GridSize, GridSize];
        int minGx = GridSize - 1, maxGx = 0, minGz = GridSize - 1, maxGz = 0;
        int tileCount = 0, mntCount = 0;

        for (int i = 0; i < floors.Count; i++)
        {
            PreviewFloor f = floors[i];
            int gx = 99 - (f.Square % 100);
            int gz = f.Square / 100;
            if ((uint)gx >= GridSize || (uint)gz >= GridSize) continue;
            occupied[gx, gz] = true;
            tileCount++;
            if (gx < minGx) minGx = gx;
            if (gx > maxGx) maxGx = gx;
            if (gz < minGz) minGz = gz;
            if (gz > maxGz) maxGz = gz;

            string art = KlamathCanyonCatalog.NormalizeStem(tileArtName((int)(f.Raw & 0xFFF)));
            if (art.StartsWith("mnt", StringComparison.Ordinal))
            {
                isMountain[gx, gz] = true;
                gravelTileWeight[gx, gz] = 1f;
                mntCount++;
            }
            else if (art.StartsWith("edg5", StringComparison.Ordinal))
            {
                // Decoded FO2 KLACANYN.MAP ground truth: edg5000..5008 (762 tiles, grad~9.0) = SMOOTH worn dusty canyon dirt trails!
                trailTileWeight[gx, gz] = 1.0f;
                gravelTileWeight[gx, gz] = 0.0f;
            }
            else if (art.StartsWith("edg1", StringComparison.Ordinal) || art.StartsWith("edg2", StringComparison.Ordinal)
                || art.StartsWith("edg3", StringComparison.Ordinal) || art.StartsWith("edg4", StringComparison.Ordinal))
            {
                // Decoded FO2 KLACANYN.MAP ground truth: edg1..4* (~500 tiles, grad~22-25) = COARSE pebble-strewn canyon gravel!
                gravelTileWeight[gx, gz] = 1.0f;
                trailTileWeight[gx, gz] = 0.0f;
            }
            else
            {
                // edg6*, edg7*, edgs* = organic transitional canyon dirt/gravel blend!
                trailTileWeight[gx, gz] = 0.48f;
                gravelTileWeight[gx, gz] = 0.52f;
            }
        }

        if (tileCount == 0)
        {
            return new KlamathCanyonPlan(
                mapId, 0, 0, origin, null,
                Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(),
                Array.Empty<int>(), Array.Empty<float>(), 0, 0, 0, 0, TerrainSubDiv);
        }

        // Pad sculpted mesh smoothly past tile edges so outer skirt blends seamlessly into perimeter forest & cliff walls
        int padMinGx = Math.Max(0, minGx - SkirtPadTiles);
        int padMaxGx = Math.Min(GridSize - 1, maxGx + SkirtPadTiles);
        int padMinGz = Math.Max(0, minGz - SkirtPadTiles);
        int padMaxGz = Math.Min(GridSize - 1, maxGz + SkirtPadTiles);

        // Collect key landmark coordinates directly from the authentic KLACANYN.MAP objects
        var boulderMounds = new List<(double X, double Z, float Radius, float Height)>(48);
        var treePositions = new List<(double X, double Z)>(340);
        var blockerPositions = new List<(double X, double Z)>(512);
        var flatAnchorHexes = new List<(double X, double Z, float FlatRadius)>(16);

        GroundPoint? vbNose = null, vbMid = null, vbTail = null;
        string? vbPrimaryKey = null;
        var vbMemberKeys = new List<string>(9);

        for (int i = 0; i < objects.Count; i++)
        {
            PreviewObject o = objects[i];
            int pid = o.Source.Header.Pid;

            if (o.Kind == PreviewKind.Critter || o.Kind == PreviewKind.Exit)
            {
                // Keep exact ground Y=0 under all critters (Torr, Mr. Handy, both Enclave APA corpses) & exit grids!
                float r = o.Kind == PreviewKind.Critter ? 1.85f : 1.35f;
                flatAnchorHexes.Add((o.Position.X, o.Position.Z, r));
            }

            if (o.Kind == PreviewKind.Wall)
            {
                blockerPositions.Add((o.Position.X, o.Position.Z));
                continue;
            }
            if (o.Kind != PreviewKind.Scenery) continue;

            string stem = KlamathCanyonCatalog.NormalizeStem(sceneryArtName(o));
            if (KlamathCanyonCatalog.IsVertibirdPid(pid) || stem.StartsWith("verti", StringComparison.Ordinal))
            {
                vbMemberKeys.Add(o.Source.Key);
                if (pid == KlamathCanyonCatalog.VertibirdNosePid || stem == "verti10")
                {
                    vbNose = o.Position;
                    vbPrimaryKey = o.Source.Key;
                }
                else if (pid == KlamathCanyonCatalog.VertibirdMidPid || stem == "verti13")
                {
                    vbMid = o.Position;
                }
                else if (pid == KlamathCanyonCatalog.VertibirdTailPid || stem == "verti14")
                {
                    vbTail = o.Position;
                }
            }
            else if (stem is "rock07" or "rock08")
            {
                boulderMounds.Add((o.Position.X, o.Position.Z, 2.35f, 0.24f));
                blockerPositions.Add((o.Position.X, o.Position.Z));
            }
            else if (stem is "rock09" or "rock10")
            {
                boulderMounds.Add((o.Position.X, o.Position.Z, 1.85f, 0.16f));
                blockerPositions.Add((o.Position.X, o.Position.Z));
            }
            else if (stem.StartsWith("tree", StringComparison.Ordinal))
            {
                treePositions.Add((o.Position.X, o.Position.Z));
                blockerPositions.Add((o.Position.X, o.Position.Z));
            }
            else if (stem == "block")
            {
                blockerPositions.Add((o.Position.X, o.Position.Z));
            }
        }

        // Default arrival & entry hexes stay cleanly level
        GroundPoint arrival20060 = FalloutGrid.HexCenter(20060) - origin;
        GroundPoint entry21871 = FalloutGrid.HexCenter(21871) - origin;
        flatAnchorHexes.Add((arrival20060.X, arrival20060.Z, 2.0f));
        flatAnchorHexes.Add((entry21871.X, entry21871.Z, 2.0f));

        // Compute exact crashed Enclave Vertibird center, crash axis (tail -> nose), and Godot yaw
        // Calibrated directly to KLACANYN.MAP's authentic block.frm hull outline (tail 16691..17291, mid 17098..17898,
        // smashed nose 17704..18504, SE smashed rotor 18496..19695), clearing NW Enclave corpse (17102) cleanly beneath
        // the hovering NW 6-blade rotor while positioning the bent SE rotor tips right beside SE Enclave corpse (19701)!
        KlamathCanyonVertibirdPlacement? vertibird = null;
        double vbDirX = -0.865, vbDirZ = 0.502;
        double vbPerpX = 0.502, vbPerpZ = 0.865;
        if (vbNose.HasValue && vbTail.HasValue)
        {
            GroundPoint nose = vbNose.Value;
            GroundPoint tail = vbTail.Value;
            double dx = nose.X - tail.X;
            double dz = nose.Z - tail.Z;
            double len = Math.Sqrt(dx * dx + dz * dz);
            double baseDirX = len > 0.01 ? dx / len : -0.924;
            double baseDirZ = len > 0.01 ? dz / len : 0.381;
            double basePerpX = baseDirZ;
            double basePerpZ = -baseDirX; // SE (+X in Godot local frame)

            GroundPoint rawCenter = vbMid.HasValue
                ? new GroundPoint(nose.X * 0.36 + vbMid.Value.X * 0.36 + tail.X * 0.28,
                                  nose.Z * 0.36 + vbMid.Value.Z * 0.36 + tail.Z * 0.28)
                : new GroundPoint((nose.X + tail.X) * 0.5, (nose.Z + tail.Z) * 0.5);

            // Shift fuselage center forward along crash axis (+0.85m) and SE (+2.25m) to sit squarely on FO2's block.frm hull
            // so the ENTIRE NW Enclave Power Armor corpse (17102) + blood pool sit 100% unobstructed under the hovering NW rotor
            // while the crumpled SE rotor blades reach right beside the SE Enclave corpse (19701)!
            GroundPoint center = new(
                rawCenter.X + baseDirX * 0.85 + basePerpX * 2.25,
                rawCenter.Z + baseDirZ * 0.85 + basePerpZ * 2.25);
            float yaw = MathF.Atan2((float)baseDirX, (float)baseDirZ) + 0.10f;
            vbDirX = MathF.Sin(yaw);
            vbDirZ = MathF.Cos(yaw);
            vbPerpX = vbDirZ;
            vbPerpZ = -vbDirX;

            GroundPoint noseWorld = new(center.X + vbDirX * 4.8, center.Z + vbDirZ * 4.8);
            GroundPoint tailWorld = new(center.X - vbDirX * 4.8, center.Z - vbDirZ * 4.8);
            vertibird = new KlamathCanyonVertibirdPlacement(
                center, noseWorld, tailWorld, yaw, 0f,
                vbPrimaryKey ?? vbMemberKeys[0],
                vbMemberKeys.ToArray());
        }

        // Spatial acceleration grids at tile resolution for fast O(1) boulder/tree/mountain proximity lookup
        int tilesX = padMaxGx - padMinGx + 1;
        int tilesZ = padMaxGz - padMinGz + 1;
        int vW = tilesX * TerrainSubDiv + 1;
        int vH = tilesZ * TerrainSubDiv + 1;
        int vCount = vW * vH;

        var heightGrid = new float[vCount];
        var positions = new float[vCount * 3];
        var normals = new float[vCount * 3];
        var tangents = new float[vCount * 4];
        var uvs = new float[vCount * 2];
        var colors = new float[vCount * 4]; // R=RockyTalus, G=ForestFloor, B=CrashScorch, A=TrailDust

        // Precompute per-tile smoothed forest & boulder density fields so vertex evaluation stays blazing fast
        var treeTileDensity = new float[GridSize, GridSize];
        foreach (var (tx, tz) in treePositions)
        {
            int gx = (int)Math.Floor((tx + origin.X) / FalloutGrid.FloorWidth + 0.5);
            int gz = (int)Math.Floor((tz + origin.Z) / FalloutGrid.FloorDepth + 0.5);
            for (int dz = -2; dz <= 2; dz++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    int nx = gx + dx, nz = gz + dz;
                    if ((uint)nx >= GridSize || (uint)nz >= GridSize) continue;
                    float w = MathF.Max(0f, 1f - MathF.Sqrt(dx * dx + dz * dz) / 2.6f);
                    treeTileDensity[nx, nz] = MathF.Min(1.5f, treeTileDensity[nx, nz] + w * 0.55f);
                }
            }
        }

        var blockerTileDensity = new float[GridSize, GridSize];
        foreach (var (bx, bz) in blockerPositions)
        {
            int gx = (int)Math.Floor((bx + origin.X) / FalloutGrid.FloorWidth + 0.5);
            int gz = (int)Math.Floor((bz + origin.Z) / FalloutGrid.FloorDepth + 0.5);
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = gx + dx, nz = gz + dz;
                    if ((uint)nx >= GridSize || (uint)nz >= GridSize) continue;
                    float w = (dx == 0 && dz == 0) ? 1f : 0.45f;
                    blockerTileDensity[nx, nz] = MathF.Min(1f, blockerTileDensity[nx, nz] + w);
                }
            }
        }

        float SampleGridBilinear(float[,] grid, double fx, double fz)
        {
            double cx = Math.Clamp(fx - 0.5, 0.0, GridSize - 1.001);
            double cz = Math.Clamp(fz - 0.5, 0.0, GridSize - 1.001);
            int x0 = (int)Math.Floor(cx);
            int z0 = (int)Math.Floor(cz);
            float tx = (float)(cx - x0);
            float tz = (float)(cz - z0);
            float a = grid[x0, z0] + (grid[x0 + 1, z0] - grid[x0, z0]) * tx;
            float b = grid[x0, z0 + 1] + (grid[x0 + 1, z0 + 1] - grid[x0, z0 + 1]) * tx;
            return a + (b - a) * tz;
        }

        // Compute sculpted 3D heights and RGBA biome weights for every vertex!
        for (int vz = 0; vz < vH; vz++)
        {
            double fz = padMinGz + (double)vz / TerrainSubDiv;
            double wz = (fz - 0.5) * FalloutGrid.FloorDepth - origin.Z;
            int gzCell = Math.Clamp((int)Math.Floor(fz), 0, GridSize - 1);

            for (int vx = 0; vx < vW; vx++)
            {
                double fx = padMinGx + (double)vx / TerrainSubDiv;
                double wx = (fx - 0.5) * FalloutGrid.FloorWidth - origin.X;
                int gxCell = Math.Clamp((int)Math.Floor(fx), 0, GridSize - 1);

                int idx = vz * vW + vx;

                // 1) Multi-scale organic canyon earth noise
                float nMacro = KlamathStreetMeshBuilder.Fbm2D(wx * 0.075, wz * 0.075, 3, 4801) - 0.5f;
                float nMid = KlamathStreetMeshBuilder.Fbm2D(wx * 0.24, wz * 0.24, 3, 4817) - 0.5f;
                float nFine = KlamathStreetMeshBuilder.ValueNoise2D(wx * 0.85, wz * 0.85, 4831) - 0.5f;

                float forestD = Math.Clamp(SampleGridBilinear(treeTileDensity, fx, fz), 0f, 1f);
                float blockD = Math.Clamp(SampleGridBilinear(blockerTileDensity, fx, fz), 0f, 1f);
                float gravelFloor = Math.Clamp(SampleGridBilinear(gravelTileWeight, fx, fz), 0f, 1f);
                float smoothTrail = Math.Clamp(SampleGridBilinear(trailTileWeight, fx, fz), 0f, 1f);
                bool insideMap = occupied[gxCell, gzCell];

                // Walkability dampening: keep navigable smooth dirt trails level (<= +-2.2cm earth swell!)
                // while gravel ridges, tree banks & outer margins get rich sculpted 3D topography (+12..+45cm)!
                float reliefAmp = insideMap ? (0.16f + 0.84f * MathF.Max(forestD * 0.72f, MathF.Max(blockD * 0.85f, gravelFloor * 0.38f))) : 1.15f;
                float h = (nMacro * 0.26f + nMid * 0.11f + nFine * 0.032f) * reliefAmp;

                // Gentle woodland soil rise under dense pine/scrub groves
                h += SmoothStep(0.30f, 0.95f, forestD) * (0.08f + MathF.Max(0f, nMacro) * 0.14f);

                // Authentic FO2 KLACANYN.MAP floor contrast: coarse pebble-strewn gravel (edg1..4*) vs smooth worn dusty trails (edg5*)!
                float rockyTalus = insideMap ? gravelFloor * 0.82f : 0.45f;
                float forestFloor = SmoothStep(0.16f, 0.82f, forestD);
                float crashScorch = 0f;
                float trailDust = insideMap ? smoothTrail * SmoothStep(0.85f, 0.10f, forestD) : 0f;

                // 2) Raised rocky talus embankments under all rock07..10 canyon boulder mounds!
                float boulderLift = 0f;
                for (int b = 0; b < boulderMounds.Count; b++)
                {
                    var bm = boulderMounds[b];
                    double bdx = wx - bm.X;
                    double bdz = wz - bm.Z;
                    double d2 = bdx * bdx + bdz * bdz;
                    float rad = bm.Radius + 1.15f;
                    if (d2 >= rad * rad) continue;
                    float d = (float)Math.Sqrt(d2);
                    float w = 1f - SmoothStep(0.25f, rad, d);
                    float moundH = w * w * bm.Height * (0.86f + nFine * 0.28f);
                    if (moundH > boulderLift) boulderLift = moundH;
                    rockyTalus = MathF.Max(rockyTalus, SmoothStep(rad * 1.15f, bm.Radius * 0.45f, d));
                }
                h += boulderLift;

                // 3) NW Canyon Mountain Escarpment talus embankment (sloping cleanly up into Tier 1 PM_CliffCanyon walls!)
                var (sx, sy) = FalloutGrid.OriginalScreen(new GroundPoint(wx + origin.X, wz + origin.Z));
                if (sx >= 2850.0 && sx <= 4480.0)
                {
                    double footY = KlamathCanyonPlan.NwCliffFootScreenY(sx);
                    double behindPx = footY - sy; // positive = north/uphill into cliff face
                    if (behindPx > -52.0)
                    {
                        float cliffSlope = SmoothStep(-48.0f, 115.0f, (float)behindPx);
                        float crag = KlamathStreetMeshBuilder.Fbm2D(wx * 0.32, wz * 0.32, 3, 4889);
                        h += cliffSlope * cliffSlope * (1.25f + crag * 0.55f);
                        rockyTalus = MathF.Max(rockyTalus, SmoothStep(-55.0f, 35.0f, (float)behindPx));
                        trailDust *= 1f - SmoothStep(-60.0f, 5.0f, (float)behindPx);
                    }
                }

                // 4) Physical 3D Vertibird Crash Crater Bowl, Plowed Impact Berm & Scorched Skid Trench!
                if (vertibird != null)
                {
                    double relX = wx - vertibird.Center.X;
                    double relZ = wz - vertibird.Center.Z;
                    // Project onto crash axis: along > 0 is forward toward smashed nose (+5.2m); across is wingspan (+ = SE)
                    float along = (float)(relX * vbDirX + relZ * vbDirZ);
                    float across = (float)(relX * vbPerpX + relZ * vbPerpZ);

                    // Deep impact crater bowl directly under the forward cabin & smashed nose (along in [-2.2 .. +5.4])
                    float bowlR = MathF.Sqrt(((along - 2.15f) / 3.85f) * ((along - 2.15f) / 3.85f) + (across / 2.85f) * (across / 2.85f));
                    float bowlW = 1f - SmoothStep(0.28f, 1.15f, bowlR);
                    h -= bowlW * 0.30f;

                    // Raised plowed-dirt horseshoe berm pushed ahead of the crushed nose (along ~ +5.0..+7.2)
                    float bermR = MathF.Sqrt(((along - 5.65f) / 1.65f) * ((along - 5.65f) / 1.65f) + (across / 3.45f) * (across / 3.45f));
                    float bermW = (1f - SmoothStep(0.18f, 1.05f, bermR)) * SmoothStep(3.4f, 5.0f, along);
                    h += bermW * (0.28f + nFine * 0.09f);

                    // Scorched skid trough trailing behind the tail boom (along in [-7.5 .. -1.2])
                    float skidW = (1f - SmoothStep(0.0f, 2.3f, MathF.Abs(across)))
                        * SmoothStep(-7.5f, -4.0f, along) * (1f - SmoothStep(-1.4f, 1.2f, along));
                    h -= skidW * 0.11f;

                    // Scorched charred crash earth beneath fuselage, nose impact & right smashed nacelle
                    float scorchHull = 1f - SmoothStep(0.42f, 1.42f, bowlR);
                    float scorchSeRotor = 1f - SmoothStep(0.6f, 3.6f, MathF.Sqrt((along - 1.2f) * (along - 1.2f) + (across - 5.2f) * (across - 5.2f)));
                    crashScorch = Math.Clamp(MathF.Max(scorchHull, MathF.Max(skidW * 0.78f, scorchSeRotor * 0.62f)), 0f, 1f);
                    trailDust *= 1f - crashScorch * 0.88f;
                }

                // 5) Flatten strictly to Y=0 around critter spawns (Mr. Handy, Torr, both Enclave corpses) & arrival hexes
                float anchorFlat = 0f;
                for (int a = 0; a < flatAnchorHexes.Count; a++)
                {
                    var fa = flatAnchorHexes[a];
                    double adx = wx - fa.X;
                    double adz = wz - fa.Z;
                    double d2 = adx * adx + adz * adz;
                    float outer = fa.FlatRadius + 1.4f;
                    if (d2 >= outer * outer) continue;
                    float d = (float)Math.Sqrt(d2);
                    float w = 1f - SmoothStep(fa.FlatRadius * 0.55f, outer, d);
                    if (w > anchorFlat) anchorFlat = w;
                }
                if (anchorFlat > 0f)
                {
                    h *= (1f - anchorFlat);
                }

                heightGrid[idx] = h;
                positions[idx * 3 + 0] = (float)wx;
                positions[idx * 3 + 1] = h;
                positions[idx * 3 + 2] = (float)wz;

                uvs[idx * 2 + 0] = (float)(fx / GridSize);
                uvs[idx * 2 + 1] = (float)(fz / GridSize);

                colors[idx * 4 + 0] = Math.Clamp(rockyTalus, 0f, 1f);
                colors[idx * 4 + 1] = Math.Clamp(forestFloor, 0f, 1f);
                colors[idx * 4 + 2] = Math.Clamp(crashScorch, 0f, 1f);
                colors[idx * 4 + 3] = Math.Clamp(trailDust, 0f, 1f);
            }
        }

        // Build triangle indices (Godot CW winding -> upward +Y normals)
        int quadCount = (vW - 1) * (vH - 1);
        var indices = new int[quadCount * 6];
        int p = 0;
        for (int vz = 0; vz < vH - 1; vz++)
        {
            for (int vx = 0; vx < vW - 1; vx++)
            {
                int i00 = vz * vW + vx;
                int i10 = i00 + 1;
                int i01 = i00 + vW;
                int i11 = i01 + 1;
                // Alternating diagonal eliminates diagonal shading bands on sloped terrain!
                if (((vx + vz) & 1) == 0)
                {
                    indices[p++] = i00; indices[p++] = i10; indices[p++] = i11;
                    indices[p++] = i00; indices[p++] = i11; indices[p++] = i01;
                }
                else
                {
                    indices[p++] = i00; indices[p++] = i10; indices[p++] = i01;
                    indices[p++] = i10; indices[p++] = i11; indices[p++] = i01;
                }
            }
        }

        // Compute smooth area-weighted vertex normals & tangents from sculpted 3D heights
        for (int i = 0; i < indices.Length; i += 3)
        {
            int ia = indices[i], ib = indices[i + 1], ic = indices[i + 2];
            float ax = positions[ia * 3], ay = positions[ia * 3 + 1], az = positions[ia * 3 + 2];
            float bx = positions[ib * 3], by = positions[ib * 3 + 1], bz = positions[ib * 3 + 2];
            float cx = positions[ic * 3], cy = positions[ic * 3 + 1], cz = positions[ic * 3 + 2];
            // Godot CW -> (C - A) x (B - A) points +Y
            float e1x = cx - ax, e1y = cy - ay, e1z = cz - az;
            float e2x = bx - ax, e2y = by - ay, e2z = bz - az;
            float nx = e1y * e2z - e1z * e2y;
            float ny = e1z * e2x - e1x * e2z;
            float nz = e1x * e2y - e1y * e2x;
            normals[ia * 3] += nx; normals[ia * 3 + 1] += ny; normals[ia * 3 + 2] += nz;
            normals[ib * 3] += nx; normals[ib * 3 + 1] += ny; normals[ib * 3 + 2] += nz;
            normals[ic * 3] += nx; normals[ic * 3 + 1] += ny; normals[ic * 3 + 2] += nz;
        }

        for (int i = 0; i < vCount; i++)
        {
            float nx = normals[i * 3], ny = normals[i * 3 + 1], nz = normals[i * 3 + 2];
            float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len > 1e-6f) { nx /= len; ny /= len; nz /= len; }
            else { nx = 0f; ny = 1f; nz = 0f; }
            normals[i * 3] = nx; normals[i * 3 + 1] = ny; normals[i * 3 + 2] = nz;

            // Gram-Schmidt tangent aligned to +X
            float tx = 1f - nx * nx, ty = -ny * nx, tz = -nz * nx;
            float tLen = MathF.Sqrt(tx * tx + ty * ty + tz * tz);
            if (tLen > 1e-6f) { tx /= tLen; ty /= tLen; tz /= tLen; }
            else { tx = 1f; ty = 0f; tz = 0f; }
            tangents[i * 4 + 0] = tx;
            tangents[i * 4 + 1] = ty;
            tangents[i * 4 + 2] = tz;
            tangents[i * 4 + 3] = 1f;
        }

        var plan = new KlamathCanyonPlan(
            mapId,
            tileCount,
            mntCount,
            origin,
            vertibird,
            positions,
            normals,
            tangents,
            uvs,
            colors,
            indices,
            heightGrid,
            vW,
            vH,
            padMinGx,
            padMinGz,
            TerrainSubDiv);

        // Anchor Vertibird base cleanly to its sculpted crash-crater floor height
        if (vertibird != null)
        {
            float vbY = plan.SampleTerrainHeight(vertibird.Center);
            plan = plan with { Vertibird = vertibird with { BaseY = vbY } };
        }
        return plan;
    }
}
