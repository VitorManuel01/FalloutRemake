using System;
using System.Collections.Generic;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

/// <summary>
/// Pure .NET indexed 3D surface mesh with per-vertex positions, area-weighted normals, tangents, splat UVs,
/// and RGBA vertex attributes (R=FracturedEdgeLip, G=PhysicalCrackDepth, B=SoilBurialDust, A=CurbContactAO).
/// Used for thick 3D fractured asphalt pavement slabs and crumbling concrete yard slabs.
/// </summary>
public sealed record KlamathSculptedMeshData(
    float[] Positions,
    float[] Normals,
    float[] Tangents,
    float[] Uvs,
    float[] Colors,
    int[] Indices,
    int TriangleCount,
    int FracturedEdgeCount);

/// <summary>Physical 3D pothole crater carved directly through the asphalt slab down into the sculpted dirt sub-base.</summary>
public sealed record KlamathPotholeCrater(
    double Cx,
    double Cz,
    float RadiusX,
    float RadiusZ,
    float Yaw,
    float Depth,
    int Seed);

/// <summary>Individual hand-hoed 3D raised tilled soil bed directly beneath one row of plantation crops (corn, cabbages, bushes).</summary>
public sealed record KlamathCropMoundSegment(
    double Ax,
    double Az,
    double Bx,
    double Bz,
    float HalfWidth,
    float Height);

/// <summary>
/// Pure .NET high-resolution 3D sculpted terrain, Marching-Squares thick fractured 3D asphalt pavement slab,
/// and thick 3D crumbling concrete slab builder for Fallout 2 urban maps (<c>maps/kladwtwn.map</c> and future urban maps).
/// Eliminates flat textured ground planes and axis-aligned grid staircases by extracting exact angled polygonal
/// fracture contours with real 3D slab thickness, physical V-cracks, buckled Voronoi plates, carved 3D potholes,
/// undulating earth relief, eroded ruts, tilled garden ridges, and wind-drifted sediment banks burying broken edges.
/// </summary>
public static class KlamathStreetMeshBuilder
{
    public const int TerrainSubDiv = 6;   // 6x6 sub-cells per FO2 tile (~28.9cm x 33.3cm sculpted 3D earth vertices!)
    public const int AsphaltSubDiv = 8;   // 8x8 sub-cells per FO2 tile (~21.6cm x 25.0cm Marching-Squares fractured asphalt!)
    public const int ConcreteSubDiv = 6;  // 6x6 sub-cells per FO2 tile (~28.9cm x 33.3cm Marching-Squares crumbling concrete!)

    private const int GridSize = KlamathTerrainBuilder.GridSize;

    // -------------------------------------------------------------------------
    // Deterministic Pure .NET 2D Noise, Rotated fBM & Dual-Scale Voronoi Cracks
    // -------------------------------------------------------------------------

    private static float Hash21(int ix, int iz, int seed)
    {
        uint h = (uint)(ix * 374761393 ^ iz * 668265263 ^ seed * 1442695041);
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return (h & 0x00FFFFFFu) * (1f / 16777216f);
    }

    public static float ValueNoise2D(double x, double z, int seed)
    {
        int ix = (int)Math.Floor(x);
        int iz = (int)Math.Floor(z);
        float fx = (float)(x - ix);
        float fz = (float)(z - iz);
        float ux = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
        float uz = fz * fz * fz * (fz * (fz * 6f - 15f) + 10f);
        float a = Hash21(ix, iz, seed);
        float b = Hash21(ix + 1, iz, seed);
        float c = Hash21(ix, iz + 1, seed);
        float d = Hash21(ix + 1, iz + 1, seed);
        float ab = a + (b - a) * ux;
        float cd = c + (d - c) * ux;
        return ab + (cd - ab) * uz;
    }

    public static float Fbm2D(double x, double z, int octaves, int seed)
    {
        float sum = 0f;
        float amp = 0.52f;
        float norm = 0f;
        double px = x, pz = z;
        for (int i = 0; i < octaves; i++)
        {
            sum += amp * ValueNoise2D(px, pz, seed + i * 97);
            norm += amp;
            double nx = (0.8 * px + 0.6 * pz) * 2.04 + 13.7;
            double nz = (-0.6 * px + 0.8 * pz) * 2.04 + 5.1;
            px = nx;
            pz = nz;
            amp *= 0.48f;
        }
        return norm > 0f ? sum / norm : 0.5f;
    }

    private readonly struct VoronoiSample
    {
        public readonly float EdgeDist;
        public readonly float CellHash;
        public readonly float TiltX;
        public readonly float TiltZ;

        public VoronoiSample(float edgeDist, float cellHash, float tiltX, float tiltZ)
        {
            EdgeDist = edgeDist;
            CellHash = cellHash;
            TiltX = tiltX;
            TiltZ = tiltZ;
        }
    }

    private static VoronoiSample Voronoi2D(double x, double z, int seed)
    {
        int gx = (int)Math.Floor(x);
        int gz = (int)Math.Floor(z);
        double fx = x - gx;
        double fz = z - gz;

        double d1 = 1e9, d2 = 1e9;
        float bestHash = 0.5f;
        float bestTx = 0f, bestTz = 0f;

        for (int oz = -1; oz <= 1; oz++)
        {
            for (int ox = -1; ox <= 1; ox++)
            {
                int cx = gx + ox;
                int cz = gz + oz;
                float rx = Hash21(cx, cz, seed);
                float rz = Hash21(cx, cz, seed + 413);
                double px = ox + 0.14 + 0.72 * rx - fx;
                double pz = oz + 0.14 + 0.72 * rz - fz;
                double d = px * px + pz * pz;
                if (d < d1)
                {
                    d2 = d1;
                    d1 = d;
                    bestHash = rx;
                    float ang = rz * MathF.Tau;
                    bestTx = MathF.Cos(ang) * (float)(-px);
                    bestTz = MathF.Sin(ang) * (float)(-pz);
                }
                else if (d < d2)
                {
                    d2 = d;
                }
            }
        }
        float edge = (float)(Math.Sqrt(d2) - Math.Sqrt(d1));
        return new VoronoiSample(edge, bestHash, bestTx, bestTz);
    }

    private static float SmoothStep(float e0, float e1, float x)
    {
        float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float SampleFieldBilinear(float[] field, int w, int h, double fx, double fz)
    {
        double px = fx * (w / (double)GridSize) - 0.5;
        double pz = fz * (h / (double)GridSize) - 0.5;
        int x0 = Math.Clamp((int)Math.Floor(px), 0, w - 1);
        int z0 = Math.Clamp((int)Math.Floor(pz), 0, h - 1);
        int x1 = Math.Min(x0 + 1, w - 1);
        int z1 = Math.Min(z0 + 1, h - 1);
        float tx = Math.Clamp((float)(px - x0), 0f, 1f);
        float tz = Math.Clamp((float)(pz - z0), 0f, 1f);
        float v00 = field[z0 * w + x0];
        float v10 = field[z0 * w + x1];
        float v01 = field[z1 * w + x0];
        float v11 = field[z1 * w + x1];
        return Lerp(Lerp(v00, v10, tx), Lerp(v01, v11, tx), tz);
    }

    // -------------------------------------------------------------------------
    // Organic Jagged 3D Pothole Crater Extraction & Evaluation
    // -------------------------------------------------------------------------

    public static KlamathPotholeCrater[] BuildPotholeCraters(
        bool[,] occupied,
        KlamathTerrainLayer[,] floorLayers,
        string[,] floorArts,
        byte[] raisedMask,
        GroundPoint origin,
        Func<string, (float Asphalt, float Damage, bool GutterStripe, bool Pothole, bool Manhole)> classifyAsphalt)
    {
        var craters = new List<KlamathPotholeCrater>(56);
        var manholes = new List<GroundPoint>(4);

        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!occupied[gx, gz] || floorLayers[gx, gz] != KlamathTerrainLayer.Asphalt) continue;
                var info = classifyAsphalt(floorArts[gx, gz] ?? "");
                if (info.Manhole)
                {
                    int sq = gz * 100 + (99 - gx);
                    manholes.Add(FalloutGrid.SquareCenter(sq) - origin);
                }
            }
        }

        bool HasRaised(int tx, int tz) => (uint)tx < GridSize && (uint)tz < GridSize && raisedMask[tz * GridSize + tx] != 0;

        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!occupied[gx, gz] || floorLayers[gx, gz] != KlamathTerrainLayer.Asphalt) continue;
                string art = floorArts[gx, gz] ?? "";
                var info = classifyAsphalt(art);
                if (info.Manhole || info.Asphalt < 0.50f) continue;

                uint h = (uint)(gx * 73856093 ^ gz * 19349663 ^ 42197);
                h ^= h >> 16; h *= 0x85EBCA6Bu; h ^= h >> 13;

                bool spawn = (info.Pothole && (h % 3u) != 2u) || (info.Damage >= 0.42f && (h % 5u) == 0u);
                if (!spawn) continue;

                int sq = gz * 100 + (99 - gx);
                GroundPoint c = FalloutGrid.SquareCenter(sq) - origin;
                double jx = (((h >> 4) & 15u) / 15.0 - 0.5) * 0.48;
                double jz = (((h >> 8) & 15u) / 15.0 - 0.5) * 0.56;
                double cx = c.X + jx;
                double cz = c.Z + jz;

                if (HasRaised(gx - 1, gz)) cx = Math.Max(cx, c.X + 0.08);
                if (HasRaised(gx + 1, gz)) cx = Math.Min(cx, c.X - 0.08);
                if (HasRaised(gx, gz - 1)) cz = Math.Max(cz, c.Z + 0.08);
                if (HasRaised(gx, gz + 1)) cz = Math.Min(cz, c.Z - 0.08);

                bool tooClose = false;
                for (int m = 0; m < manholes.Count; m++)
                {
                    double dx = cx - manholes[m].X, dz = cz - manholes[m].Z;
                    if (dx * dx + dz * dz < 1.85 * 1.85) { tooClose = true; break; }
                }
                if (tooClose) continue;
                for (int k = 0; k < craters.Count; k++)
                {
                    double dx = cx - craters[k].Cx, dz = cz - craters[k].Cz;
                    if (dx * dx + dz * dz < 1.65 * 1.65) { tooClose = true; break; }
                }
                if (tooClose) continue;

                float rx = 0.48f + (((h >> 12) & 15u) / 15f) * 0.44f; // 0.48m..0.92m half-width
                float rz = 0.42f + (((h >> 16) & 15u) / 15f) * 0.36f; // 0.42m..0.78m half-depth
                float yaw = (((h >> 20) & 31u) / 32f) * MathF.Tau;
                float depth = 0.072f + (((h >> 25) & 7u) / 7f) * 0.028f; // 7.2..10.0 cm real carved 3D pothole depth!
                craters.Add(new KlamathPotholeCrater(cx, cz, rx, rz, yaw, depth, (int)(h & 0xFFFF)));
            }
        }
        return craters.ToArray();
    }

    private static (float MinDist, float Depth) EvalCrater(double wx, double wz, KlamathPotholeCrater[] craters)
    {
        float bestD = 10f;
        float bestDepth = 0f;
        for (int i = 0; i < craters.Length; i++)
        {
            KlamathPotholeCrater cr = craters[i];
            double dx = wx - cr.Cx;
            double dz = wz - cr.Cz;
            double maxR = Math.Max(cr.RadiusX, cr.RadiusZ) * 1.60;
            if (Math.Abs(dx) > maxR || Math.Abs(dz) > maxR) continue;

            float ca = MathF.Cos(cr.Yaw), sa = MathF.Sin(cr.Yaw);
            double lx = (dx * ca + dz * sa) / cr.RadiusX;
            double lz = (-dx * sa + dz * ca) / cr.RadiusZ;
            float baseD = (float)Math.Sqrt(lx * lx + lz * lz);
            if (baseD > 1.60f) continue;

            float ang = MathF.Atan2((float)lz, (float)lx);
            float warp = 1f
                + 0.18f * MathF.Sin(ang * 3f + cr.Seed * 0.17f)
                + 0.12f * MathF.Cos(ang * 5f - cr.Seed * 0.31f)
                + (ValueNoise2D(wx * 2.5, wz * 2.5, cr.Seed + 71) - 0.5f) * 0.30f;
            float d = baseD / MathF.Max(0.60f, warp);
            if (d < bestD)
            {
                bestD = d;
                bestDepth = cr.Depth;
            }
        }
        return (bestD, bestDepth);
    }

    // -------------------------------------------------------------------------
    // Physical Dual-Scale Voronoi Asphalt Fracture Network
    // -------------------------------------------------------------------------

    private static (float CrackGroove, float OpenSplit, float PlateOffsetY, float PlateTiltY) EvalAsphaltFractures(
        double wx, double wz, float damage, float integrity)
    {
        double warpX = (Fbm2D(wx * 0.55, wz * 0.55, 2, 811) - 0.5) * 0.44;
        double warpZ = (Fbm2D(wx * 0.55 + 7.3, wz * 0.55 - 4.1, 2, 823) - 0.5) * 0.44;
        VoronoiSample vPrimary = Voronoi2D((wx + warpX) * 0.44, (wz + warpZ) * 0.44, 907);
        VoronoiSample vSecondary = Voronoi2D((wx - warpZ * 0.6) * 0.92, (wz + warpX * 0.6) * 0.92, 953);

        float edgeWear = SmoothStep(0.95f, 0.38f, integrity);
        float crackFactor = Math.Clamp(0.36f + damage * 0.66f + edgeWear * 0.48f, 0.25f, 1.25f);
        float w1 = 0.095f + crackFactor * 0.085f;
        float w2 = 0.062f + damage * 0.068f;
        float g1 = 1f - SmoothStep(0.015f, w1, vPrimary.EdgeDist);
        float g2 = (1f - SmoothStep(0.010f, w2, vSecondary.EdgeDist)) * (0.48f + damage * 0.52f);
        float crackGroove = Math.Clamp(MathF.Max(g1, g2 * 0.88f), 0f, 1f);

        float splitMask = SmoothStep(0.28f, 0.76f, damage + edgeWear * 0.58f)
            * SmoothStep(0.36f, 0.70f, Fbm2D(wx * 0.25, wz * 0.25, 2, 977));
        float openSplit = (1f - SmoothStep(0.008f, 0.056f + splitMask * 0.042f, vPrimary.EdgeDist)) * splitMask;

        // Distinct physical frost-heave buckling & gentle slab tilt (±1.2..2.2 cm across neighboring fractured slabs!)
        float heaveAmp = 0.009f + damage * 0.014f + edgeWear * 0.010f;
        float plateOffsetY = (vPrimary.CellHash - 0.5f) * 2f * heaveAmp;
        float plateTiltY = (vPrimary.TiltX + vPrimary.TiltZ) * (0.007f + damage * 0.012f);
        return (crackGroove, openSplit, plateOffsetY, plateTiltY);
    }

    // -------------------------------------------------------------------------
    // Organic Hand-Hoed 3D Plantation Crop Row Mounds (FO2 Klamath Gardens!)
    // -------------------------------------------------------------------------

    /// <summary>
    /// Groups plantation crop objects into individual narrow raised 3D tilled soil beds (<see cref="KlamathCropMoundSegment"/>),
    /// preserving clean dry dusty walkways between rows instead of flooding whole square <c>gar*</c> tiles with mud.
    /// </summary>
    public static KlamathCropMoundSegment[] BuildCropMoundSegments(
        IReadOnlyList<GroundPoint>? cropPositions,
        bool[,] occupied,
        KlamathTerrainLayer[,] floorLayers,
        GroundPoint origin)
    {
        bool NearGarden(GroundPoint localPos)
        {
            double fx = (localPos.X + origin.X) / FalloutGrid.FloorWidth + 0.5;
            double fz = (localPos.Z + origin.Z) / FalloutGrid.FloorDepth + 0.5;
            int gx = (int)Math.Floor(fx);
            int gz = (int)Math.Floor(fz);
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = gx + dx, nz = gz + dz;
                    if ((uint)nx < GridSize && (uint)nz < GridSize && occupied[nx, nz] && floorLayers[nx, nz] == KlamathTerrainLayer.Garden)
                        return true;
                }
            return false;
        }

        var gardenCrops = new List<GroundPoint>();
        if (cropPositions != null)
        {
            for (int i = 0; i < cropPositions.Count; i++)
                if (NearGarden(cropPositions[i]))
                    gardenCrops.Add(cropPositions[i]);
        }

        var segments = new List<KlamathCropMoundSegment>(64);

        if (gardenCrops.Count > 0)
        {
            // Cluster crops aligned along the same agricultural row (narrow lateral tolerance 0.42m, longitudinal bridge <= 2.35m)
            // so missing plants inside a row bridge smoothly while parallel rows (~1.45-1.85m apart) stay cleanly separated!
            var visited = new bool[gardenCrops.Count];
            for (int i = 0; i < gardenCrops.Count; i++)
            {
                if (visited[i]) continue;

                // Determine whether this plant has stronger Z-axis neighbors or X-axis neighbors
                int zNeighbors = 0, xNeighbors = 0;
                for (int j = 0; j < gardenCrops.Count; j++)
                {
                    if (i == j) continue;
                    double dx = Math.Abs(gardenCrops[j].X - gardenCrops[i].X);
                    double dz = Math.Abs(gardenCrops[j].Z - gardenCrops[i].Z);
                    if (dx < 0.46 && dz > 0.25 && dz <= 2.90) zNeighbors++;
                    if (dz < 0.46 && dx > 0.25 && dx <= 2.90) xNeighbors++;
                }
                bool alongZ = zNeighbors >= xNeighbors;

                var chain = new List<GroundPoint> { gardenCrops[i] };
                visited[i] = true;
                var queue = new Queue<int>();
                queue.Enqueue(i);
                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    GroundPoint cp = gardenCrops[cur];
                    for (int j = 0; j < gardenCrops.Count; j++)
                    {
                        if (visited[j]) continue;
                        double dx = Math.Abs(gardenCrops[j].X - cp.X);
                        double dz = Math.Abs(gardenCrops[j].Z - cp.Z);
                        bool aligned = alongZ
                            ? (dx < 0.46 && dz <= 2.95)
                            : (dz < 0.46 && dx <= 2.95);
                        if (aligned)
                        {
                            visited[j] = true;
                            chain.Add(gardenCrops[j]);
                            queue.Enqueue(j);
                        }
                    }
                }

                if (chain.Count == 1)
                {
                    GroundPoint p = chain[0];
                    segments.Add(new KlamathCropMoundSegment(p.X, p.Z - 0.14, p.X, p.Z + 0.14, 0.45f, 0.155f));
                }
                else if (alongZ)
                {
                    double meanX = 0.0, minZ = double.MaxValue, maxZ = double.MinValue;
                    for (int k = 0; k < chain.Count; k++)
                    {
                        meanX += chain[k].X;
                        if (chain[k].Z < minZ) minZ = chain[k].Z;
                        if (chain[k].Z > maxZ) maxZ = chain[k].Z;
                    }
                    meanX /= chain.Count;
                    segments.Add(new KlamathCropMoundSegment(meanX, minZ - 0.40, meanX, maxZ + 0.40, 0.47f, 0.175f));
                }
                else
                {
                    double meanZ = 0.0, minX = double.MaxValue, maxX = double.MinValue;
                    for (int k = 0; k < chain.Count; k++)
                    {
                        meanZ += chain[k].Z;
                        if (chain[k].X < minX) minX = chain[k].X;
                        if (chain[k].X > maxX) maxX = chain[k].X;
                    }
                    meanZ /= chain.Count;
                    segments.Add(new KlamathCropMoundSegment(minX - 0.40, meanZ, maxX + 0.40, meanZ, 0.47f, 0.175f));
                }
            }
            return segments.ToArray();
        }

        // Fallback for synthetic test maps with gar* tiles and no crop object list: emit narrow spaced Z-rows inside gar* tiles!
        for (int gx = 0; gx < GridSize; gx++)
        {
            int gz = 0;
            while (gz < GridSize)
            {
                if (!occupied[gx, gz] || floorLayers[gx, gz] != KlamathTerrainLayer.Garden) { gz++; continue; }
                int zStart = gz;
                while (gz < GridSize && occupied[gx, gz] && floorLayers[gx, gz] == KlamathTerrainLayer.Garden) gz++;
                int zEnd = gz - 1;
                double cx = (gx + 0.5 - 0.5) * FalloutGrid.FloorWidth - origin.X;
                double z0 = (zStart + 0.25 - 0.5) * FalloutGrid.FloorDepth - origin.Z;
                double z1 = (zEnd + 0.75 - 0.5) * FalloutGrid.FloorDepth - origin.Z;
                segments.Add(new KlamathCropMoundSegment(cx, z0, cx, z1, 0.46f, 0.170f));
            }
        }
        return segments.ToArray();
    }

    /// <summary>
    /// Evaluates distance to the nearest hand-hoed 3D crop soil row.
    /// Returns (moundSoilWeight [0..1], moundElevationDeltaMeters, furrowToe [0..1]) with lumpy organic clod edges &amp; dry walkways between rows!
    /// </summary>
    public static (float SoilWeight, float HeightDelta, float FurrowToe) EvalCropMound(double wx, double wz, KlamathCropMoundSegment[] mounds)
    {
        if (mounds.Length == 0) return (0f, 0f, 0f);
        float bestNormD = 10f;
        float bestH = 0f;
        for (int i = 0; i < mounds.Length; i++)
        {
            KlamathCropMoundSegment m = mounds[i];
            double minX = Math.Min(m.Ax, m.Bx) - m.HalfWidth * 1.9;
            double maxX = Math.Max(m.Ax, m.Bx) + m.HalfWidth * 1.9;
            double minZ = Math.Min(m.Az, m.Bz) - m.HalfWidth * 1.9;
            double maxZ = Math.Max(m.Az, m.Bz) + m.HalfWidth * 1.9;
            if (wx < minX || wx > maxX || wz < minZ || wz > maxZ) continue;

            double abx = m.Bx - m.Ax, abz = m.Bz - m.Az;
            double apx = wx - m.Ax, apz = wz - m.Az;
            double abLenSq = abx * abx + abz * abz;
            double t = abLenSq > 1e-6 ? Math.Clamp((apx * abx + apz * abz) / abLenSq, 0.0, 1.0) : 0.0;
            double cx = m.Ax + abx * t;
            double cz = m.Az + abz * t;
            double dist = Math.Sqrt((wx - cx) * (wx - cx) + (wz - cz) * (wz - cz));

            // Organic lumpy hand-hoed clod width variation (ZERO rigid straight rectangles!)
            float edgeWarp = (Fbm2D(wx * 2.5, wz * 2.5, 2, 641 + (i & 31)) - 0.5f) * 0.16f;
            float normD = (float)dist / MathF.Max(0.24f, m.HalfWidth + edgeWarp);
            if (normD < bestNormD)
            {
                bestNormD = normD;
                bestH = m.Height;
            }
        }

        if (bestNormD >= 1.44f) return (0f, 0f, 0f);

        float soilWeight = SmoothStep(1.10f, 0.24f, bestNormD);
        float ridge = bestNormD < 1.02f ? MathF.Pow(SmoothStep(1.02f, 0.0f, bestNormD), 1.18f) * bestH : 0f;
        float clods = bestNormD < 1.08f
            ? ((ValueNoise2D(wx * 3.4, wz * 3.4, 653) - 0.45f) * 0.048f
                + (ValueNoise2D(wx * 6.4 + 3.1, wz * 6.4 - 2.7, 673) - 0.5f) * 0.020f)
                * SmoothStep(1.08f, 0.18f, bestNormD)
            : 0f;
        // Shallow hand-hoed furrow groove & shadow rim right along the mound toe!
        float furrowToe = bestNormD is > 0.86f and < 1.38f
            ? MathF.Sin(MathF.PI * (bestNormD - 0.86f) / 0.52f)
            : 0f;
        float shoulderDip = -furrowToe * 0.028f;
        return (soilWeight, ridge + clods + shoulderDip, furrowToe);
    }

    // -------------------------------------------------------------------------
    // 1. High-Resolution 6x6 Sculpted 3D Terrain Mesh + Continuous Heightfield
    // -------------------------------------------------------------------------

    public sealed record SculptedTerrainResult(
        float[] Positions,
        float[] Normals,
        float[] Tangents,
        float[] SplatUvs,
        float[] VertexColors,
        int[] Indices,
        float[] HeightGrid,
        int HeightGridWidth,
        int HeightGridHeight);

    public static SculptedTerrainResult BuildSculptedTerrainMesh(
        bool[,] occupied,
        KlamathTerrainLayer[,] floorLayers,
        string[,] floorArts,
        byte[] raisedMask,
        float[] subAsphalt,
        float[] subAsphaltDmg,
        float[] subCrumbleConc,
        KlamathPotholeCrater[] craters,
        KlamathCropMoundSegment[] cropMounds,
        GroundPoint origin)
    {
        const int sub = TerrainSubDiv;
        const int vW = GridSize * sub + 1;
        const int vH = GridSize * sub + 1;
        const int sRes = GridSize * KlamathTerrainBuilder.SubRes;

        // Expand rendered terrain seamlessly by +10 wasteland margin tiles around full maps so NO sawtooth/zigzag
        // drop-off edge ever appears at the map perimeter! (Keep exact small footprint on synthetic unit-test maps.)
        int occupiedCount = 0;
        for (int gz = 0; gz < GridSize; gz++)
            for (int gx = 0; gx < GridSize; gx++)
                if (occupied[gx, gz]) occupiedCount++;

        var renderOccupied = (bool[,])occupied.Clone();
        if (occupiedCount > 200)
        {
            const int margin = 10;
            for (int gz = 0; gz < GridSize; gz++)
            {
                for (int gx = 0; gx < GridSize; gx++)
                {
                    if (!occupied[gx, gz]) continue;
                    int z0 = Math.Max(0, gz - margin), z1 = Math.Min(GridSize - 1, gz + margin);
                    int x0 = Math.Max(0, gx - margin), x1 = Math.Min(GridSize - 1, gx + margin);
                    for (int nz = z0; nz <= z1; nz++)
                        for (int nx = x0; nx <= x1; nx++)
                            renderOccupied[nx, nz] = true;
                }
            }
        }

        var isInteriorTile = new float[GridSize * GridSize];
        var isNearBuilding = new float[GridSize * GridSize];
        var isRaisedTile = new float[GridSize * GridSize];

        bool RawBuildingFloor(int gx, int gz)
        {
            if ((uint)gx >= GridSize || (uint)gz >= GridSize || !occupied[gx, gz]) return false;
            string a = floorArts[gx, gz] ?? "";
            return floorLayers[gx, gz] == KlamathTerrainLayer.WoodInterior
                || a.StartsWith("carpt3", StringComparison.Ordinal)
                || a.StartsWith("cmt", StringComparison.Ordinal);
        }

        bool IsRuinFloor(int gx, int gz)
        {
            if ((uint)gx >= GridSize || (uint)gz >= GridSize || !occupied[gx, gz]) return false;
            return (floorArts[gx, gz] ?? "").StartsWith("carpt", StringComparison.Ordinal);
        }

        // Ignore stray 1x1 orphan interior tiles sitting isolated in bare dirt so they never carve a square sunken pit!
        bool IsBuildingFloor(int gx, int gz)
        {
            if (!RawBuildingFloor(gx, gz)) return false;
            return RawBuildingFloor(gx - 1, gz) || RawBuildingFloor(gx + 1, gz)
                || RawBuildingFloor(gx, gz - 1) || RawBuildingFloor(gx, gz + 1)
                || IsRuinFloor(gx - 1, gz) || IsRuinFloor(gx + 1, gz)
                || IsRuinFloor(gx, gz - 1) || IsRuinFloor(gx, gz + 1);
        }

        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                int i = gz * GridSize + gx;
                if (!occupied[gx, gz]) continue;
                bool bldg = IsBuildingFloor(gx, gz);
                isInteriorTile[i] = bldg ? 1f : 0f;
                isRaisedTile[i] = raisedMask[i] != 0 ? 1f : 0f;

                bool near = bldg || IsRuinFloor(gx, gz);
                if (!near)
                {
                    for (int dz = -1; dz <= 1 && !near; dz++)
                        for (int dx = -1; dx <= 1 && !near; dx++)
                            if (IsBuildingFloor(gx + dx, gz + dz) || IsRuinFloor(gx + dx, gz + dz)) near = true;
                }
                isNearBuilding[i] = near ? 1f : 0f;
            }
        }

        var vertUsed = new bool[vW * vH];
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!renderOccupied[gx, gz]) continue;
                for (int sz = 0; sz <= sub; sz++)
                {
                    int row = (gz * sub + sz) * vW + gx * sub;
                    for (int sx = 0; sx <= sub; sx++)
                        vertUsed[row + sx] = true;
                }
            }
        }

        var heightGrid = new float[vW * vH];
        var vertMap = new int[vW * vH];
        Array.Fill(vertMap, -1);

        var positions = new List<float>(165000 * 3);
        var uvs = new List<float>(165000 * 2);
        var vColors = new List<float>(165000 * 4);

        for (int vz = 0; vz < vH; vz++)
        {
            double fz = vz / (double)sub;
            double wz = (fz - 0.5) * FalloutGrid.FloorDepth - origin.Z;
            int tgz = Math.Clamp((int)Math.Floor(fz), 0, GridSize - 1);

            for (int vx = 0; vx < vW; vx++)
            {
                int key = vz * vW + vx;
                if (!vertUsed[key]) continue;

                double fx = vx / (double)sub;
                double wx = (fx - 0.5) * FalloutGrid.FloorWidth - origin.X;
                int tgx = Math.Clamp((int)Math.Floor(fx), 0, GridSize - 1);

                float intMask = SampleFieldBilinear(isInteriorTile, GridSize, GridSize, fx, fz);
                float nearBldg = SampleFieldBilinear(isNearBuilding, GridSize, GridSize, fx, fz);
                float raisedW = SampleFieldBilinear(isRaisedTile, GridSize, GridSize, fx, fz);
                float asphW = SampleFieldBilinear(subAsphalt, sRes, sRes, fx, fz);
                float asphDmg = SampleFieldBilinear(subAsphaltDmg, sRes, sRes, fx, fz);
                float crumbleW = SampleFieldBilinear(subCrumbleConc, sRes, sRes, fx, fz);

                bool touchInterior = false;
                for (int dz = -1; dz <= 0 && !touchInterior; dz++)
                    for (int dx = -1; dx <= 0 && !touchInterior; dx++)
                        if (IsBuildingFloor(tgx + dx, tgz + dz))
                        {
                            double cx = tgx + dx, cz = tgz + dz;
                            if (fx >= cx - 0.001 && fx <= cx + 1.001 && fz >= cz - 0.001 && fz <= cz + 1.001)
                                touchInterior = true;
                        }

                // 1) Expressive multi-scale 3D sculpted frontier earth relief (~28cm relief range catching isometric light!)
                float broadUndul = (Fbm2D(wx * 0.080, wz * 0.080, 3, 101) - 0.44f) * 0.27f;
                float midMounds = (Fbm2D(wx * 0.22, wz * 0.22, 3, 211) - 0.48f) * 0.145f;
                double gwX = (Fbm2D(wx * 0.11, wz * 0.11, 2, 307) - 0.5) * 2.4;
                double gwZ = (Fbm2D(wx * 0.11 + 8.1, wz * 0.11 - 5.4, 2, 313) - 0.5) * 2.4;
                float gullyRaw = 1f - MathF.Abs(2f * Fbm2D((wx + gwX) * 0.15, (wz + gwZ) * 0.15, 2, 331) - 1f);
                float gullyCut = -MathF.Pow(gullyRaw, 2.7f) * 0.105f;
                float fineClods = (ValueNoise2D(wx * 1.25, wz * 1.25, 409) - 0.5f) * 0.044f;

                float dirtY = 0.022f + broadUndul + midMounds + gullyCut + fineClods;

                // 2) Windblown sediment drifts piling organically OVER broken road margins, crumbling concrete tips & exposed bare-dirt sidewalk flanks!
                float roadMargin = SmoothStep(0.08f, 0.45f, asphW) * (1f - SmoothStep(0.60f, 0.94f, asphW));
                float concOuterTip = SmoothStep(0.10f, 0.52f, crumbleW) * (1f - SmoothStep(0.55f, 0.86f, crumbleW))
                    * (1f - SmoothStep(0.02f, 0.22f, raisedW));
                float exposedSwFlank = SmoothStep(0.02f, 0.35f, raisedW) * (1f - SmoothStep(0.35f, 0.65f, raisedW))
                    * (1f - SmoothStep(0.08f, 0.28f, asphW))
                    * (1f - SmoothStep(0.04f, 0.22f, crumbleW));
                float driftNoise = SmoothStep(0.46f, 0.82f, Fbm2D(wx * 0.26 + 2.1, wz * 0.26 - 3.7, 3, 503));
                float driftBank = (roadMargin * 0.088f + concOuterTip * 0.055f) * driftNoise + exposedSwFlank * (0.036f + driftNoise * 0.030f);
                float erosionScour = roadMargin * (1f - driftNoise) * -0.026f;
                dirtY += driftBank + erosionScour;

                // 3) Individual narrow raised 3D hand-hoed plantation soil beds ONLY directly under crop rows!
                //    Dry walkways between rows stay natural undulating frontier dirt (matching FO2 reference 1:1!)
                var (moundW, moundDeltaY, furrowToe) = EvalCropMound(wx, wz, cropMounds);
                float y = dirtY;
                if (moundW > 0.001f || MathF.Abs(moundDeltaY) > 0.0005f)
                {
                    // Dampen deep gullies slightly right under hand-hoed garden beds so crop rows sit evenly
                    float baseGarden = Lerp(dirtY, 0.024f + broadUndul * 0.45f + fineClods * 0.5f, SmoothStep(0f, 0.45f, moundW));
                    y = baseGarden + moundDeltaY;
                }

                // 4) Recessed roadbed sub-base beneath asphalt, deep concave pothole bowls & soil emerging up through fissures!
                float roadSubBaseY = -0.032f + fineClods * 0.45f;
                var (crDist, crDepth) = EvalCrater(wx, wz, craters);
                if (crDist < 1.20f)
                {
                    float bowl = SmoothStep(1.20f, 0.26f, crDist);
                    float gravelLump = (ValueNoise2D(wx * 2.9, wz * 2.9, 709) - 0.5f) * 0.022f;
                    roadSubBaseY -= bowl * crDepth + gravelLump * bowl;
                }
                else if (asphW > 0.42f)
                {
                    var (_, openSplit, _, _) = EvalAsphaltFractures(wx, wz, asphDmg, asphW);
                    if (openSplit > 0.22f)
                        roadSubBaseY += SmoothStep(0.22f, 0.82f, openSplit) * 0.048f;
                }

                // Organic noise-modulated roadbed & concrete recess ONLY where an actual thick 3D slab sits (ZERO square bare-dirt pits!)
                float slabWarp = (Fbm2D(wx * 0.45, wz * 0.45, 2, 733) - 0.5f) * 0.24f;
                float roadCore = SmoothStep(0.50f, 0.90f, asphW + slabWarp * (1f - asphW))
                    * (1f - driftNoise * 0.62f * (1f - SmoothStep(0.72f, 0.96f, asphW)));
                if (crDist < 1.18f)
                    roadCore = MathF.Max(roadCore, SmoothStep(1.18f, 0.72f, crDist));
                y = Lerp(y, roadSubBaseY, roadCore);

                // Tuck terrain cleanly beneath crumbling concrete slabs (and especially along raised-sidewalk seams so dirt NEVER pokes a moat ring through!)
                // while still allowing soft windblown dust drifts over ragged outer crumbling tips!
                float concInner = SmoothStep(0.16f, 0.48f, crumbleW);
                float concDriftAllow = driftNoise * 0.55f * (1f - SmoothStep(0.45f, 0.82f, crumbleW)) * (1f - SmoothStep(0.01f, 0.15f, raisedW));
                float concSub = SmoothStep(0.28f, 0.72f, crumbleW + slabWarp * 0.48f) * (1f - concDriftAllow);
                float concSuppress = MathF.Max(concSub * 0.96f, concInner * SmoothStep(0.01f, 0.16f, raisedW));
                y = Lerp(y, MathF.Min(y, -0.020f), concSuppress);

                // Under intact raised concrete sidewalks, tuck cleanly below deck (while keeping exposed flank drifts!)
                if (raisedW > 0.45f)
                    y = Lerp(y, -0.020f, SmoothStep(0.45f, 0.80f, raisedW));

                // Building & ruin foundation safety: zero bottom wall gaps, strictly flat interior wood/iron floors,
                // and SMOOTH continuous elevation taper around exterior building/ruin aprons (ZERO hard 1-tile staircase cliffs or 1x1 pits!).
                if (touchInterior)
                {
                    y = 0f;
                    moundW = 0f;
                    furrowToe = 0f;
                }
                else
                {
                    if (intMask > 0.01f)
                        y *= (1f - SmoothStep(0f, 0.55f, intMask));

                    float bldgClampW = SmoothStep(0.04f, 0.85f, nearBldg)
                        * (1f - SmoothStep(0.18f, 0.58f, asphW))
                        * (1f - SmoothStep(0.18f, 0.58f, raisedW));
                    if (bldgClampW > 0.001f)
                        y = Lerp(y, Math.Clamp(y, 0.004f, 0.095f), bldgClampW);
                }

                heightGrid[key] = y;
                int vIdx = positions.Count / 3;
                vertMap[key] = vIdx;
                positions.Add((float)wx);
                positions.Add(y);
                positions.Add((float)wz);
                uvs.Add((float)(fx / GridSize));
                uvs.Add((float)(fz / GridSize));
                // High-res per-vertex plantation mask (R=moundSoilWeight, G=hoedFurrowToe, B=moundCrest) -> zero 400x400 splat blur!
                vColors.Add(moundW);
                vColors.Add(furrowToe);
                vColors.Add(Math.Clamp(moundDeltaY / 0.175f, 0f, 1f));
                vColors.Add(1f);
            }
        }

        var indices = new List<int>(4500 * sub * sub * 6);
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!renderOccupied[gx, gz]) continue;
                for (int sz = 0; sz < sub; sz++)
                {
                    int vz0 = gz * sub + sz;
                    int vz1 = vz0 + 1;
                    for (int sx = 0; sx < sub; sx++)
                    {
                        int vx0 = gx * sub + sx;
                        int vx1 = vx0 + 1;
                        int i00 = vertMap[vz0 * vW + vx0];
                        int i10 = vertMap[vz0 * vW + vx1];
                        int i01 = vertMap[vz1 * vW + vx0];
                        int i11 = vertMap[vz1 * vW + vx1];
                        if (((vx0 + vz0) & 1) == 0)
                        {
                            indices.Add(i00); indices.Add(i10); indices.Add(i11);
                            indices.Add(i00); indices.Add(i11); indices.Add(i01);
                        }
                        else
                        {
                            indices.Add(i00); indices.Add(i10); indices.Add(i01);
                            indices.Add(i10); indices.Add(i11); indices.Add(i01);
                        }
                    }
                }
            }
        }

        float[] posArr = positions.ToArray();
        int[] idxArr = indices.ToArray();
        (float[] nrmArr, float[] tanArr) = ComputeSmoothNormalsAndTangents(posArr, idxArr);

        return new SculptedTerrainResult(
            posArr,
            nrmArr,
            tanArr,
            uvs.ToArray(),
            vColors.ToArray(),
            idxArr,
            heightGrid,
            vW,
            vH);
    }

    public static float SampleHeightGrid(float[] heightGrid, int gridW, int gridH, int subDiv, GroundPoint localPos, GroundPoint origin)
    {
        if (heightGrid.Length == 0) return 0f;
        double fvx = ((localPos.X + origin.X) / FalloutGrid.FloorWidth + 0.5) * subDiv;
        double fvz = ((localPos.Z + origin.Z) / FalloutGrid.FloorDepth + 0.5) * subDiv;
        int x0 = (int)Math.Floor(fvx);
        int z0 = (int)Math.Floor(fvz);
        if (x0 < 0 || z0 < 0 || x0 >= gridW - 1 || z0 >= gridH - 1) return 0f;
        float tx = (float)(fvx - x0);
        float tz = (float)(fvz - z0);
        float h00 = heightGrid[z0 * gridW + x0];
        float h10 = heightGrid[z0 * gridW + (x0 + 1)];
        float h01 = heightGrid[(z0 + 1) * gridW + x0];
        float h11 = heightGrid[(z0 + 1) * gridW + (x0 + 1)];
        return Lerp(Lerp(h00, h10, tx), Lerp(h01, h11, tx), tz);
    }

    // -------------------------------------------------------------------------
    // Shared Marching-Squares Exact Polygonal Thick Fractured 3D Slab Engine!
    // Eliminates ALL 90-degree staircase artifacts along craters, eroded borders & cracks!
    // -------------------------------------------------------------------------

    public sealed record FracturedSlabResult(
        KlamathSculptedMeshData Mesh,
        List<KlamathStreetPropPlacement> EdgeRubbleProps);

    private readonly struct SlabVertexEval
    {
        public readonly float Phi;       // >= 0 solid slab, < 0 empty/eroded/crater/open fissure
        public readonly float TopY;
        public readonly float CrackDepth;
        public readonly float DustBurial;
        public readonly float CurbAo;
        public readonly float RimFactor;
        public readonly bool SuppressSkirt; // true when clipped against a raised sidewalk/curb (tucks cleanly inside curb!)

        public SlabVertexEval(float phi, float topY, float crackDepth, float dustBurial, float curbAo, float rimFactor, bool suppressSkirt)
        {
            Phi = phi;
            TopY = topY;
            CrackDepth = crackDepth;
            DustBurial = dustBurial;
            CurbAo = curbAo;
            RimFactor = rimFactor;
            SuppressSkirt = suppressSkirt;
        }
    }

    private static FracturedSlabResult BuildMarchingSquaresSlab(
        int sub,
        int minGx, int maxGx, int minGz, int maxGz,
        Func<double, double, double, double, SlabVertexEval> evalVertex,
        float[] terrainHeights,
        float[]? surfaceHeights,
        int terrainGridW,
        int terrainGridH,
        GroundPoint origin,
        KlamathStreetPropKind rubbleKind,
        float bevOut,
        float bevDrop,
        uint rubbleModulo)
    {
        int bx0 = minGx * sub, bx1 = (maxGx + 1) * sub;
        int bz0 = minGz * sub, bz1 = (maxGz + 1) * sub;
        int bw = bx1 - bx0, bh = bz1 - bz0;
        int vw = bw + 1, vh = bh + 1;

        var evals = new SlabVertexEval[vw * vh];
        for (int vz = 0; vz < vh; vz++)
        {
            double fz = (bz0 + vz) / (double)sub;
            double wz = (fz - 0.5) * FalloutGrid.FloorDepth - origin.Z;
            for (int vx = 0; vx < vw; vx++)
            {
                double fx = (bx0 + vx) / (double)sub;
                double wx = (fx - 0.5) * FalloutGrid.FloorWidth - origin.X;
                evals[vz * vw + vx] = evalVertex(fx, fz, wx, wz);
            }
        }

        // Top surface vertex lists + shared vertex caches (grid vertices, horizontal edge crossings, vertical edge crossings)
        var topPos = new List<float>(bw * bh * 4);
        var topUvs = new List<float>(bw * bh * 3);
        var topCol = new List<float>(bw * bh * 5);
        var topIdx = new List<int>(bw * bh * 6);

        var gridVertCache = new int[vw * vh];
        var hEdgeCache = new int[bw * vh]; // horizontal edge (vx, vz) -> (vx+1, vz)
        var vEdgeCache = new int[vw * bh]; // vertical edge (vx, vz) -> (vx, vz+1)
        Array.Fill(gridVertCache, -1);
        Array.Fill(hEdgeCache, -1);
        Array.Fill(vEdgeCache, -1);

        int AddTopVertex(double fx, double fz, float topY, float rim, float crack, float dust, float curbAo)
        {
            int id = topPos.Count / 3;
            float wx = (float)((fx - 0.5) * FalloutGrid.FloorWidth - origin.X);
            float wz = (float)((fz - 0.5) * FalloutGrid.FloorDepth - origin.Z);
            topPos.Add(wx); topPos.Add(topY); topPos.Add(wz);
            topUvs.Add((float)(fx / GridSize)); topUvs.Add((float)(fz / GridSize));
            topCol.Add(rim); topCol.Add(crack); topCol.Add(dust); topCol.Add(curbAo);
            return id;
        }

        int GetGridVert(int vx, int vz)
        {
            int k = vz * vw + vx;
            int id = gridVertCache[k];
            if (id >= 0) return id;
            SlabVertexEval e = evals[k];
            id = AddTopVertex((bx0 + vx) / (double)sub, (bz0 + vz) / (double)sub, e.TopY, e.RimFactor, e.CrackDepth, e.DustBurial, e.CurbAo);
            gridVertCache[k] = id;
            return id;
        }

        int GetHorizEdgeVert(int lx, int vz)
        {
            int k = vz * bw + lx;
            int id = hEdgeCache[k];
            if (id >= 0) return id;
            SlabVertexEval a = evals[vz * vw + lx];
            SlabVertexEval b = evals[vz * vw + (lx + 1)];
            float denom = a.Phi - b.Phi;
            float t = Math.Abs(denom) > 1e-5f ? Math.Clamp(a.Phi / denom, 0.06f, 0.94f) : 0.5f;
            double fx = (bx0 + lx + t) / (double)sub;
            double fz = (bz0 + vz) / (double)sub;
            bool suppress = a.SuppressSkirt || b.SuppressSkirt;
            float topY = Lerp(a.TopY, b.TopY, t) - (suppress ? 0f : 0.009f);
            id = AddTopVertex(fx, fz, topY, suppress ? 0f : 0.44f, Lerp(a.CrackDepth, b.CrackDepth, t),
                MathF.Max(Lerp(a.DustBurial, b.DustBurial, t), 0.25f), Lerp(a.CurbAo, b.CurbAo, t));
            hEdgeCache[k] = id;
            return id;
        }

        int GetVertEdgeVert(int vx, int lz)
        {
            int k = lz * vw + vx;
            int id = vEdgeCache[k];
            if (id >= 0) return id;
            SlabVertexEval a = evals[lz * vw + vx];
            SlabVertexEval b = evals[(lz + 1) * vw + vx];
            float denom = a.Phi - b.Phi;
            float t = Math.Abs(denom) > 1e-5f ? Math.Clamp(a.Phi / denom, 0.06f, 0.94f) : 0.5f;
            double fx = (bx0 + vx) / (double)sub;
            double fz = (bz0 + lz + t) / (double)sub;
            bool suppress = a.SuppressSkirt || b.SuppressSkirt;
            float topY = Lerp(a.TopY, b.TopY, t) - (suppress ? 0f : 0.009f);
            id = AddTopVertex(fx, fz, topY, suppress ? 0f : 0.44f, Lerp(a.CrackDepth, b.CrackDepth, t),
                MathF.Max(Lerp(a.DustBurial, b.DustBurial, t), 0.25f), Lerp(a.CurbAo, b.CurbAo, t));
            vEdgeCache[k] = id;
            return id;
        }

        // Collect angled Marching-Squares boundary contour segments (A -> B) where solid is on LEFT of A->B in (+X,+Z)
        // so outward normal into empty/hole is (+dz, -dx) normalized!
        var contourSegs = new List<(int Ia, int Ib, int CellX, int CellZ)>(8192);

        void EmitPoly(ReadOnlySpan<int> poly)
        {
            // Polygon vertices are ordered CW in (+X, +Z) screen-down = Godot CW front-face UP!
            for (int i = 1; i + 1 < poly.Length; i++)
            {
                topIdx.Add(poly[0]);
                topIdx.Add(poly[i]);
                topIdx.Add(poly[i + 1]);
            }
        }

        // Standard CW cell corner order in (+X, +Z): 0=(0,0) NW, 1=(1,0) NE, 2=(1,1) SE, 3=(0,1) SW
        // Edges CW: top(0->1)=eT, right(1->2)=eR, bottom(2->3)=eB, left(3->0)=eL
        Span<int> polyBuf = stackalloc int[6];
        for (int lz = 0; lz < bh; lz++)
        {
            for (int lx = 0; lx < bw; lx++)
            {
                SlabVertexEval e0 = evals[lz * vw + lx];
                SlabVertexEval e1 = evals[lz * vw + (lx + 1)];
                SlabVertexEval e2 = evals[(lz + 1) * vw + (lx + 1)];
                SlabVertexEval e3 = evals[(lz + 1) * vw + lx];

                int mask = (e0.Phi >= 0f ? 1 : 0)
                         | (e1.Phi >= 0f ? 2 : 0)
                         | (e2.Phi >= 0f ? 4 : 0)
                         | (e3.Phi >= 0f ? 8 : 0);
                if (mask == 0) continue;

                if (mask == 15)
                {
                    int i0 = GetGridVert(lx, lz);
                    int i1 = GetGridVert(lx + 1, lz);
                    int i2 = GetGridVert(lx + 1, lz + 1);
                    int i3 = GetGridVert(lx, lz + 1);
                    if (((lx + lz) & 1) == 0)
                    {
                        topIdx.Add(i0); topIdx.Add(i1); topIdx.Add(i2);
                        topIdx.Add(i0); topIdx.Add(i2); topIdx.Add(i3);
                    }
                    else
                    {
                        topIdx.Add(i0); topIdx.Add(i1); topIdx.Add(i3);
                        topIdx.Add(i1); topIdx.Add(i2); topIdx.Add(i3);
                    }
                    continue;
                }

                // Suppress fracture cliff walls whenever the crossing is clipped against a raised curbstone!
                bool suppress = (e0.SuppressSkirt && e0.Phi < 0f) || (e1.SuppressSkirt && e1.Phi < 0f)
                             || (e2.SuppressSkirt && e2.Phi < 0f) || (e3.SuppressSkirt && e3.Phi < 0f);

                int c0() => GetGridVert(lx, lz);
                int c1() => GetGridVert(lx + 1, lz);
                int c2() => GetGridVert(lx + 1, lz + 1);
                int c3() => GetGridVert(lx, lz + 1);
                int eT() => GetHorizEdgeVert(lx, lz);
                int eR() => GetVertEdgeVert(lx + 1, lz);
                int eB() => GetHorizEdgeVert(lx, lz + 1);
                int eL() => GetVertEdgeVert(lx, lz);

                void Seg(int a, int b)
                {
                    if (!suppress) contourSegs.Add((a, b, bx0 + lx, bz0 + lz));
                }

                // Exact 14 Marching-Squares cases (solid polygons ordered CW; contour segment A->B keeps solid on LEFT in +X,+Z)
                switch (mask)
                {
                    case 1:  { int v0 = c0(), t = eT(), l = eL(); polyBuf[0] = v0; polyBuf[1] = t; polyBuf[2] = l; EmitPoly(polyBuf[..3]); Seg(t, l); break; }
                    case 2:  { int v1 = c1(), r = eR(), t = eT(); polyBuf[0] = t; polyBuf[1] = v1; polyBuf[2] = r; EmitPoly(polyBuf[..3]); Seg(r, t); break; }
                    case 4:  { int v2 = c2(), b = eB(), r = eR(); polyBuf[0] = r; polyBuf[1] = v2; polyBuf[2] = b; EmitPoly(polyBuf[..3]); Seg(b, r); break; }
                    case 8:  { int v3 = c3(), l = eL(), b = eB(); polyBuf[0] = l; polyBuf[1] = b; polyBuf[2] = v3; EmitPoly(polyBuf[..3]); Seg(l, b); break; }

                    case 3:  { int v0 = c0(), v1 = c1(), r = eR(), l = eL(); polyBuf[0] = v0; polyBuf[1] = v1; polyBuf[2] = r; polyBuf[3] = l; EmitPoly(polyBuf[..4]); Seg(r, l); break; }
                    case 6:  { int v1 = c1(), v2 = c2(), b = eB(), t = eT(); polyBuf[0] = t; polyBuf[1] = v1; polyBuf[2] = v2; polyBuf[3] = b; EmitPoly(polyBuf[..4]); Seg(b, t); break; }
                    case 12: { int v2 = c2(), v3 = c3(), l = eL(), r = eR(); polyBuf[0] = l; polyBuf[1] = r; polyBuf[2] = v2; polyBuf[3] = v3; EmitPoly(polyBuf[..4]); Seg(l, r); break; }
                    case 9:  { int v0 = c0(), v3 = c3(), t = eT(), b = eB(); polyBuf[0] = v0; polyBuf[1] = t; polyBuf[2] = b; polyBuf[3] = v3; EmitPoly(polyBuf[..4]); Seg(t, b); break; }

                    case 7:  { int v0 = c0(), v1 = c1(), v2 = c2(), b = eB(), l = eL(); polyBuf[0] = v0; polyBuf[1] = v1; polyBuf[2] = v2; polyBuf[3] = b; polyBuf[4] = l; EmitPoly(polyBuf[..5]); Seg(b, l); break; }
                    case 14: { int v1 = c1(), v2 = c2(), v3 = c3(), l = eL(), t = eT(); polyBuf[0] = t; polyBuf[1] = v1; polyBuf[2] = v2; polyBuf[3] = v3; polyBuf[4] = l; EmitPoly(polyBuf[..5]); Seg(l, t); break; }
                    case 13: { int v0 = c0(), v2 = c2(), v3 = c3(), t = eT(), r = eR(); polyBuf[0] = v0; polyBuf[1] = t; polyBuf[2] = r; polyBuf[3] = v2; polyBuf[4] = v3; EmitPoly(polyBuf[..5]); Seg(t, r); break; }
                    case 11: { int v0 = c0(), v1 = c1(), v3 = c3(), r = eR(), b = eB(); polyBuf[0] = v0; polyBuf[1] = v1; polyBuf[2] = r; polyBuf[3] = b; polyBuf[4] = v3; EmitPoly(polyBuf[..5]); Seg(r, b); break; }

                    case 5: // Saddle: corners 0 & 2 solid
                    {
                        float center = 0.25f * (e0.Phi + e1.Phi + e2.Phi + e3.Phi);
                        int v0 = c0(), v2 = c2(), t = eT(), r = eR(), b = eB(), l = eL();
                        if (center >= 0f)
                        {
                            polyBuf[0] = v0; polyBuf[1] = t; polyBuf[2] = r; polyBuf[3] = v2; polyBuf[4] = b; polyBuf[5] = l;
                            EmitPoly(polyBuf[..6]);
                            Seg(t, r); Seg(b, l);
                        }
                        else
                        {
                            polyBuf[0] = v0; polyBuf[1] = t; polyBuf[2] = l; EmitPoly(polyBuf[..3]); Seg(t, l);
                            polyBuf[0] = r; polyBuf[1] = v2; polyBuf[2] = b; EmitPoly(polyBuf[..3]); Seg(b, r);
                        }
                        break;
                    }
                    case 10: // Saddle: corners 1 & 3 solid
                    {
                        float center = 0.25f * (e0.Phi + e1.Phi + e2.Phi + e3.Phi);
                        int v1 = c1(), v3 = c3(), t = eT(), r = eR(), b = eB(), l = eL();
                        if (center >= 0f)
                        {
                            polyBuf[0] = t; polyBuf[1] = v1; polyBuf[2] = r; polyBuf[3] = b; polyBuf[4] = v3; polyBuf[5] = l;
                            EmitPoly(polyBuf[..6]);
                            Seg(r, b); Seg(l, t);
                        }
                        else
                        {
                            polyBuf[0] = t; polyBuf[1] = v1; polyBuf[2] = r; EmitPoly(polyBuf[..3]); Seg(r, t);
                            polyBuf[0] = l; polyBuf[1] = b; polyBuf[2] = v3; EmitPoly(polyBuf[..3]); Seg(l, b);
                        }
                        break;
                    }
                }
            }
        }

        int topVertCount = topPos.Count / 3;
        float[] topPosArr = topPos.ToArray();
        int[] topIdxArr = topIdx.ToArray();
        (float[] topNrmArr, float[] topTanArr) = ComputeSmoothNormalsAndTangents(topPosArr, topIdxArr);

        StampSlabHeights(topPosArr, topVertCount, surfaceHeights, terrainGridW, terrainGridH, origin);

        var allPos = new List<float>(topPosArr.Length + contourSegs.Count * 24);
        var allNrm = new List<float>(topNrmArr.Length + contourSegs.Count * 24);
        var allTan = new List<float>(topTanArr.Length + contourSegs.Count * 32);
        var allUvs = new List<float>(topUvs.Count + contourSegs.Count * 16);
        var allCol = new List<float>(topCol.Count + contourSegs.Count * 32);
        var allIdx = new List<int>(topIdxArr.Length + contourSegs.Count * 12);

        allPos.AddRange(topPosArr);
        allNrm.AddRange(topNrmArr);
        allTan.AddRange(topTanArr);
        allUvs.AddRange(topUvs);
        allCol.AddRange(topCol);
        allIdx.AddRange(topIdxArr);

        var rubbleProps = new List<KlamathStreetPropPlacement>(180);
        int fracturedEdges = 0;

        for (int si = 0; si < contourSegs.Count; si++)
        {
            var (ia, ib, cellX, cellZ) = contourSegs[si];
            float ax = topPosArr[ia * 3], ay = topPosArr[ia * 3 + 1], az = topPosArr[ia * 3 + 2];
            float bx = topPosArr[ib * 3], by = topPosArr[ib * 3 + 1], bz = topPosArr[ib * 3 + 2];
            float dx = bx - ax, dz = bz - az;
            float segLen = MathF.Sqrt(dx * dx + dz * dz);
            if (segLen < 0.012f) continue;

            // Solid lies on the RIGHT of CW polygon boundary -> outward normal into empty/hole is (-dz, +dx) normalized!
            // Verify: Case 1 (corner 0 NW solid): Seg(t=(0.5,0) -> l=(0,0.5)) -> dx=-0.5, dz=+0.5 -> (-dz,+dx) = (-0.5,-0.5) = NW (solid!) -> wait!
            // Check Case 1 carefully: corner 0 is (0,0) NW. t=(0.5,0), l=(0,0.5). Vector t->l is (-0.5, +0.5).
            // Empty side is SE (+0.5, +0.5)! Notice (+dz, -dx) = (+0.5, +0.5) = SE (EMPTY!!).
            float outNx = dz / segLen;
            float outNz = -dx / segLen;
            float tanX = dx / segLen;
            float tanZ = dz / segLen;

            float ua = topUvs[ia * 2], va = topUvs[ia * 2 + 1];
            float ub = topUvs[ib * 2], vb = topUvs[ib * 2 + 1];

            float terrA = SampleHeightGrid(terrainHeights, terrainGridW, terrainGridH, TerrainSubDiv, new GroundPoint(ax, az), origin);
            float terrB = SampleHeightGrid(terrainHeights, terrainGridW, terrainGridH, TerrainSubDiv, new GroundPoint(bx, bz), origin);

            float sax = ax + outNx * bevOut, say = ay - bevDrop, saz = az + outNz * bevOut;
            float sbx = bx + outNx * bevOut, sby = by - bevDrop, sbz = bz + outNz * bevOut;

            float botA = MathF.Min(terrA - 0.060f, -0.095f);
            float botB = MathF.Min(terrB - 0.060f, -0.095f);
            float bax = ax + outNx * (bevOut + 0.015f), baz = az + outNz * (bevOut + 0.015f);
            float bbx = bx + outNx * (bevOut + 0.015f), bbz = bz + outNz * (bevOut + 0.015f);

            float bnLen = MathF.Sqrt(outNx * outNx + 0.68f * 0.68f + outNz * outNz);
            float bnx = outNx / bnLen, bny = 0.68f / bnLen, bnz = outNz / bnLen;

            void AddWallQuad(
                float x0, float y0, float z0, float u0, float v0, float cr0, float cb0,
                float x1, float y1, float z1, float u1, float v1, float cr1, float cb1,
                float x2, float y2, float z2, float u2, float v2, float cr2, float cb2,
                float x3, float y3, float z3, float u3, float v3, float cr3, float cb3,
                float nx, float ny, float nz)
            {
                int baseV = allPos.Count / 3;
                void PushV(float px, float py, float pz, float pu, float pv, float r, float b)
                {
                    allPos.Add(px); allPos.Add(py); allPos.Add(pz);
                    allNrm.Add(nx); allNrm.Add(ny); allNrm.Add(nz);
                    allTan.Add(tanX); allTan.Add(0f); allTan.Add(tanZ); allTan.Add(1f);
                    allUvs.Add(pu); allUvs.Add(pv);
                    allCol.Add(r); allCol.Add(0.55f); allCol.Add(b); allCol.Add(0.15f);
                }
                PushV(x0, y0, z0, u0, v0, cr0, cb0);
                PushV(x1, y1, z1, u1, v1, cr1, cb1);
                PushV(x2, y2, z2, u2, v2, cr2, cb2);
                PushV(x3, y3, z3, u3, v3, cr3, cb3);

                float e1x = x1 - x0, e1y = y1 - y0, e1z = z1 - z0;
                float e2x = x2 - x0, e2y = y2 - y0, e2z = z2 - z0;
                float cxp = e1y * e2z - e1z * e2y;
                float cyp = e1z * e2x - e1x * e2z;
                float czp = e1x * e2y - e1y * e2x;
                if (cxp * nx + cyp * ny + czp * nz < 0f)
                {
                    allIdx.Add(baseV); allIdx.Add(baseV + 1); allIdx.Add(baseV + 2);
                    allIdx.Add(baseV); allIdx.Add(baseV + 2); allIdx.Add(baseV + 3);
                }
                else
                {
                    allIdx.Add(baseV); allIdx.Add(baseV + 2); allIdx.Add(baseV + 1);
                    allIdx.Add(baseV); allIdx.Add(baseV + 3); allIdx.Add(baseV + 2);
                }
            }

            // Tier 1: Angled chipped bevel shoulder catching sunlight
            AddWallQuad(
                ax, ay, az, ua, va, 0.50f, 0.24f,
                bx, by, bz, ub, vb, 0.50f, 0.24f,
                sbx, sby, sbz, ub, vb, 0.86f, 0.45f,
                sax, say, saz, ua, va, 0.86f, 0.45f,
                bnx, bny, bnz);

            // Tier 2: Rough vertical fractured cross-section plunging deep into sculpted soil
            AddWallQuad(
                sax, say, saz, ua, va, 0.96f, 0.52f,
                sbx, sby, sbz, ub, vb, 0.96f, 0.52f,
                bbx, botB, bbz, ub, vb, 1.00f, 0.96f,
                bax, botA, baz, ua, va, 1.00f, 0.96f,
                outNx, -0.08f, outNz);

            fracturedEdges++;

            // Nestle real FO4 3D broken asphalt/concrete rubble fragments organically along fractured edges & craters!
            uint eh = (uint)(cellX * 73856093 ^ cellZ * 19349663 ^ fracturedEdges * 2654435761u);
            eh ^= eh >> 16; eh *= 0x85EBCA6Bu; eh ^= eh >> 13;
            float midY = 0.5f * (ay + by);
            float midTerr = 0.5f * (terrA + terrB);
            if ((eh % rubbleModulo) == 0u && midY > midTerr - 0.015f)
            {
                double mx = 0.5 * (ax + bx) + outNx * (0.14 + ((eh >> 5) & 7u) * 0.036);
                double mz = 0.5 * (az + bz) + outNz * (0.14 + ((eh >> 8) & 7u) * 0.036);
                float yaw = ((eh >> 12) & 63u) * (MathF.Tau / 64f);
                float sc = 0.44f + (((eh >> 18) & 15u) / 15f) * 0.46f;
                rubbleProps.Add(new KlamathStreetPropPlacement(
                    rubbleKind,
                    new GroundPoint(mx, mz),
                    yaw, sc, (int)(eh & 0x7FFF)));
            }
        }

        var mesh = new KlamathSculptedMeshData(
            allPos.ToArray(),
            allNrm.ToArray(),
            allTan.ToArray(),
            allUvs.ToArray(),
            allCol.ToArray(),
            allIdx.ToArray(),
            allIdx.Count / 3,
            fracturedEdges);

        return new FracturedSlabResult(mesh, rubbleProps);
    }

    // -------------------------------------------------------------------------
    // 2. Thick 3D Fractured Asphalt Pavement Slab (Marching Squares, ZERO Staircases!)
    // -------------------------------------------------------------------------

    public static FracturedSlabResult BuildThickFracturedAsphaltMesh(
        bool[,] occupied,
        byte[] raisedMask,
        float[] subAsphalt,
        float[] subAsphaltDmg,
        float[] subCurbAo,
        float[] terrainHeights,
        float[]? surfaceHeights,
        int terrainGridW,
        int terrainGridH,
        KlamathPotholeCrater[] craters,
        GroundPoint origin)
    {
        const int sRes = GridSize * KlamathTerrainBuilder.SubRes;

        int minGx = GridSize, maxGx = -1, minGz = GridSize, maxGz = -1;
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!occupied[gx, gz]) continue;
                bool hasAsph = raisedMask[gz * GridSize + gx] >= 2;
                if (!hasAsph)
                {
                    for (int sz = 0; sz < KlamathTerrainBuilder.SubRes && !hasAsph; sz++)
                        for (int sx = 0; sx < KlamathTerrainBuilder.SubRes && !hasAsph; sx++)
                            if (subAsphalt[(gz * KlamathTerrainBuilder.SubRes + sz) * sRes + (gx * KlamathTerrainBuilder.SubRes + sx)] > 0.05f)
                                hasAsph = true;
                }
                if (hasAsph)
                {
                    if (gx < minGx) minGx = gx;
                    if (gx > maxGx) maxGx = gx;
                    if (gz < minGz) minGz = gz;
                    if (gz > maxGz) maxGz = gz;
                }
            }
        }

        if (maxGx < minGx)
        {
            var empty = new KlamathSculptedMeshData(Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(),
                Array.Empty<float>(), Array.Empty<float>(), Array.Empty<int>(), 0, 0);
            return new FracturedSlabResult(empty, new List<KlamathStreetPropPlacement>());
        }

        minGx = Math.Max(0, minGx - 1);
        maxGx = Math.Min(GridSize - 1, maxGx + 1);
        minGz = Math.Max(0, minGz - 1);
        maxGz = Math.Min(GridSize - 1, maxGz + 1);

        bool IsInsideRaisedSidewalk(double fx, double fz)
        {
            int gx = (int)Math.Floor(fx);
            int gz = (int)Math.Floor(fz);
            if ((uint)gx >= GridSize || (uint)gz >= GridSize) return false;
            byte m = raisedMask[gz * GridSize + gx];
            if (m == 0) return false;
            if (m == 1) return true;
            return KlamathStreetPlan.IsInsideRoundedCorner((KlamathRoundedCornerKind)(m - 1), fx - gx, fz - gz);
        }

        SlabVertexEval EvalAsphaltVertex(double fx, double fz, double wx, double wz)
        {
            int tgx = Math.Clamp((int)Math.Floor(fx), 0, GridSize - 1);
            int tgz = Math.Clamp((int)Math.Floor(fz), 0, GridSize - 1);
            if (!occupied[tgx, tgz])
                return new SlabVertexEval(-1f, 0f, 0f, 1f, 0f, 0f, false);

            // Slightly tuck asphalt edge ~2cm under raised sidewalks/curbs while suppressing broken-cliff skirts inside curbs
            bool inRaised = IsInsideRaisedSidewalk(fx, fz);
            float baseAsph = SampleFieldBilinear(subAsphalt, sRes, sRes, fx, fz);
            float dmg = SampleFieldBilinear(subAsphaltDmg, sRes, sRes, fx, fz);
            float curbAo = SampleFieldBilinear(subCurbAo, sRes, sRes, fx, fz);
            float terrY = SampleHeightGrid(terrainHeights, terrainGridW, terrainGridH, TerrainSubDiv, new GroundPoint(wx, wz), origin);

            var (crDist, _) = EvalCrater(wx, wz, craters);
            var (crackGroove, openSplit, plateOffsetY, plateTiltY) = EvalAsphaltFractures(wx, wz, dmg, baseAsph);

            // Organic domain-warped fBM + Voronoi polygonal contour field (phi >= 0 solid, phi < 0 eroded/hole/crater!)
            double wpx = (Fbm2D(wx * 0.44, wz * 0.44, 2, 1201) - 0.5) * 0.58;
            double wpz = (Fbm2D(wx * 0.44 + 4.9, wz * 0.44 - 6.3, 2, 1217) - 0.5) * 0.58;
            VoronoiSample edgePlate = Voronoi2D((wx + wpx) * 0.56, (wz + wpz) * 0.56, 1231);
            float edgeNoise = (Fbm2D(wx * 0.40, wz * 0.40, 3, 1249) - 0.5f) * 0.36f
                + (edgePlate.CellHash - 0.5f) * 0.28f;

            float phiBase = (baseAsph + edgeNoise * (1f - SmoothStep(0.76f, 0.96f, baseAsph))) - 0.43f;
            float phiCrater = (crDist - 1.0f) * 0.62f;
            float phi = MathF.Min(phiBase, phiCrater);

            // Wide structural fissures physically split degraded asphalt exposing sculpted soil underneath!
            if (baseAsph < 0.90f && openSplit > 0.30f)
                phi = MathF.Min(phi, 0.66f - openSplit);

            bool suppressSkirt = false;
            if (inRaised)
            {
                suppressSkirt = true;
                // Keep asphalt SOLID 1 sub-cell (~22cm) cleanly tucked UNDER straight curbstones & rounded corner arcs (ZERO curb-edge dirt sliver!)
                float nearAsph = MathF.Max(baseAsph, MathF.Max(
                    MathF.Max(SampleFieldBilinear(subAsphalt, sRes, sRes, fx - 0.22, fz), SampleFieldBilinear(subAsphalt, sRes, sRes, fx + 0.22, fz)),
                    MathF.Max(SampleFieldBilinear(subAsphalt, sRes, sRes, fx, fz - 0.22), SampleFieldBilinear(subAsphalt, sRes, sRes, fx, fz + 0.22))));
                phi = nearAsph > 0.24f ? 0.55f : -0.35f;
            }

            // Real 3D asphalt elevation: crowned +4.2cm road center sloping to +1.4cm curb gutter + wheel ruts + plate buckling + deep V-cracks!
            float crown = Lerp(0.042f, 0.014f, SmoothStep(0.04f, 0.85f, curbAo));
            float settle = (Fbm2D(wx * 0.16, wz * 0.16, 3, 1301) - 0.5f) * 0.024f;
            float wheelRut = -SmoothStep(0.45f, 0.85f, MathF.Sin((float)(wx * 1.65 + wz * 0.25)) * 0.5f + 0.5f) * 0.011f * (1f - curbAo);
            float crackDrop = -(crackGroove * (0.020f + dmg * 0.022f) + openSplit * 0.026f);
            float craterSag = crDist < 1.40f ? -SmoothStep(1.40f, 0.98f, crDist) * 0.020f : 0f;

            float topY = crown + settle + wheelRut + plateOffsetY + plateTiltY + crackDrop + craterSag;
            if (inRaised) topY = 0.014f;
            else if (curbAo > 0.70f) topY = Math.Clamp(topY, 0.010f, 0.024f);

            float soilDust = SmoothStep(-0.028f, 0.014f, terrY - topY);
            float rimFactor = crDist < 1.28f ? SmoothStep(1.28f, 1.00f, crDist) * 0.30f : (phi < 0.14f ? SmoothStep(0.14f, 0f, phi) * 0.26f : 0f);

            return new SlabVertexEval(
                phi,
                topY,
                Math.Clamp(crackGroove * 0.90f + openSplit * 0.55f, 0f, 1f),
                Math.Clamp(soilDust + dmg * 0.14f, 0f, 1f),
                curbAo,
                rimFactor,
                suppressSkirt);
        }

        FracturedSlabResult res = BuildMarchingSquaresSlab(
            AsphaltSubDiv,
            minGx, maxGx, minGz, maxGz,
            EvalAsphaltVertex,
            terrainHeights,
            surfaceHeights,
            terrainGridW,
            terrainGridH,
            origin,
            KlamathStreetPropKind.AsphaltChunk,
            bevOut: 0.028f,
            bevDrop: 0.016f,
            rubbleModulo: 21u);

        // Also place 1-2 real FO4 shattered asphalt chunks inside/around every carved 3D pothole crater!
        for (int ci = 0; ci < craters.Length; ci++)
        {
            KlamathPotholeCrater cr = craters[ci];
            uint ch = (uint)(cr.Seed * 2654435761u ^ ci * 73856093);
            ch ^= ch >> 16;
            for (int k = 0; k < 2; k++)
            {
                float ang = cr.Yaw + k * 2.4f + ((ch >> (k * 6)) & 31u) * 0.12f;
                float dist = (k == 0 ? 0.55f : 1.05f);
                double rx = cr.Cx + MathF.Cos(ang) * cr.RadiusX * dist;
                double rz = cr.Cz + MathF.Sin(ang) * cr.RadiusZ * dist;
                float sc = k == 0 ? 0.42f + ((ch >> 14) & 7u) * 0.03f : 0.48f + ((ch >> 18) & 7u) * 0.04f;
                res.EdgeRubbleProps.Add(new KlamathStreetPropPlacement(
                    KlamathStreetPropKind.AsphaltChunk,
                    new GroundPoint(rx, rz),
                    ang + 0.8f, sc, (int)((ch + k * 97) & 0x7FFF)));
            }
        }

        return res;
    }

    // -------------------------------------------------------------------------
    // 3. Thick 3D Fractured Crumbling Concrete Yard Slabs (curb20..35, Marching Squares!)
    // -------------------------------------------------------------------------

    public static FracturedSlabResult BuildThickCrumblingConcreteMesh(
        bool[,] occupied,
        byte[] raisedMask,
        float[] subCrumbleConc,
        float[] terrainHeights,
        float[]? surfaceHeights,
        int terrainGridW,
        int terrainGridH,
        GroundPoint origin)
    {
        const int sRes = GridSize * KlamathTerrainBuilder.SubRes;

        int minGx = GridSize, maxGx = -1, minGz = GridSize, maxGz = -1;
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!occupied[gx, gz]) continue;
                bool hasC = false;
                for (int sz = 0; sz < KlamathTerrainBuilder.SubRes && !hasC; sz++)
                    for (int sx = 0; sx < KlamathTerrainBuilder.SubRes && !hasC; sx++)
                        if (subCrumbleConc[(gz * KlamathTerrainBuilder.SubRes + sz) * sRes + (gx * KlamathTerrainBuilder.SubRes + sx)] > 0.08f)
                            hasC = true;
                if (hasC)
                {
                    if (gx < minGx) minGx = gx;
                    if (gx > maxGx) maxGx = gx;
                    if (gz < minGz) minGz = gz;
                    if (gz > maxGz) maxGz = gz;
                }
            }
        }

        if (maxGx < minGx)
        {
            var empty = new KlamathSculptedMeshData(Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(),
                Array.Empty<float>(), Array.Empty<float>(), Array.Empty<int>(), 0, 0);
            return new FracturedSlabResult(empty, new List<KlamathStreetPropPlacement>());
        }

        minGx = Math.Max(0, minGx - 1);
        maxGx = Math.Min(GridSize - 1, maxGx + 1);
        minGz = Math.Max(0, minGz - 1);
        maxGz = Math.Min(GridSize - 1, maxGz + 1);

        SlabVertexEval EvalConcreteVertex(double fx, double fz, double wx, double wz)
        {
            int tgx = Math.Clamp((int)Math.Floor(fx), 0, GridSize - 1);
            int tgz = Math.Clamp((int)Math.Floor(fz), 0, GridSize - 1);
            if (!occupied[tgx, tgz])
                return new SlabVertexEval(-1f, 0f, 0f, 1f, 0f, 0f, false);

            bool inRaised = raisedMask[tgz * GridSize + tgx] != 0;
            float baseC = SampleFieldBilinear(subCrumbleConc, sRes, sRes, fx, fz);
            float terrY = SampleHeightGrid(terrainHeights, terrainGridW, terrainGridH, TerrainSubDiv, new GroundPoint(wx, wz), origin);

            double wpx = (Fbm2D(wx * 0.50, wz * 0.50, 2, 1601) - 0.5) * 0.46;
            double wpz = (Fbm2D(wx * 0.50 + 3.7, wz * 0.50 - 5.1, 2, 1607) - 0.5) * 0.46;
            VoronoiSample vp = Voronoi2D((wx + wpx) * 0.70, (wz + wpz) * 0.70, 1609);
            float edgePert = (Fbm2D(wx * 0.46, wz * 0.46, 2, 1621) - 0.5f) * 0.34f + (vp.CellHash - 0.5f) * 0.28f;

            float phi = (baseC + edgePert) - 0.44f;
            if (baseC < 0.78f)
                phi = MathF.Min(phi, (vp.EdgeDist - 0.044f) * 3.8f);

            bool suppressSkirt = false;
            bool HasRaisedNear(double qx, double qz)
            {
                int nx = (int)Math.Floor(qx), nz = (int)Math.Floor(qz);
                return (uint)nx < GridSize && (uint)nz < GridSize && raisedMask[nz * GridSize + nx] != 0;
            }
            bool adjRaised = !inRaised && (
                HasRaisedNear(fx - 0.26, fz) || HasRaisedNear(fx + 0.26, fz)
                || HasRaisedNear(fx, fz - 0.26) || HasRaisedNear(fx, fz + 0.26));

            if (inRaised)
            {
                suppressSkirt = true;
                // Keep broken concrete SOLID 1 sub-cell cleanly tucked UNDER adjacent raised concrete slabs (ZERO dark moat/trench ring!)
                float nearConc = MathF.Max(baseC, MathF.Max(
                    MathF.Max(SampleFieldBilinear(subCrumbleConc, sRes, sRes, fx - 0.28, fz), SampleFieldBilinear(subCrumbleConc, sRes, sRes, fx + 0.28, fz)),
                    MathF.Max(SampleFieldBilinear(subCrumbleConc, sRes, sRes, fx, fz - 0.28), SampleFieldBilinear(subCrumbleConc, sRes, sRes, fx, fz + 0.28))));
                phi = nearConc > 0.14f ? 0.55f : -0.35f;
            }
            else if (adjRaised && baseC > 0.10f)
            {
                // Seamless flush concrete bond right along the raised sidewalk perimeter so center island & edges fuse into ONE slab!
                phi = MathF.Max(phi, baseC - 0.18f);
            }

            float crack = 1f - SmoothStep(0.015f, 0.12f, vp.EdgeDist);
            float slabTilt = (vp.CellHash - 0.5f) * 0.022f + (vp.TiltX + vp.TiltZ) * 0.012f;
            float topY = inRaised
                ? 0.043f
                : (adjRaised
                    ? Lerp(0.043f, Lerp(0.032f, 0.045f, SmoothStep(0.22f, 0.88f, baseC)) + slabTilt * 0.4f - crack * 0.010f, 0.35f)
                    : Lerp(0.028f, 0.045f, SmoothStep(0.22f, 0.88f, baseC)) + slabTilt - crack * 0.018f);
            topY = inRaised ? 0.043f : MathF.Max(topY, MathF.Min(terrY + 0.018f, 0.056f));

            float dustBurial = SmoothStep(-0.024f, 0.012f, terrY - topY);
            float rimFactor = phi < 0.14f ? SmoothStep(0.14f, 0f, phi) * 0.32f : 0f;

            return new SlabVertexEval(phi, topY, crack, dustBurial, 0f, rimFactor, suppressSkirt);
        }

        return BuildMarchingSquaresSlab(
            ConcreteSubDiv,
            minGx, maxGx, minGz, maxGz,
            EvalConcreteVertex,
            terrainHeights,
            surfaceHeights,
            terrainGridW,
            terrainGridH,
            origin,
            KlamathStreetPropKind.ConcreteChunk,
            bevOut: 0.024f,
            bevDrop: 0.013f,
            rubbleModulo: 19u);
    }

    private static void StampSlabHeights(float[] topPos, int topVertCount, float[]? surfaceHeights, int gridW, int gridH, GroundPoint origin)
    {
        if (surfaceHeights == null || surfaceHeights.Length == 0) return;
        for (int i = 0; i < topVertCount; i++)
        {
            float wx = topPos[i * 3];
            float wy = topPos[i * 3 + 1];
            float wz = topPos[i * 3 + 2];
            int vx = (int)Math.Round(((wx + origin.X) / FalloutGrid.FloorWidth + 0.5) * TerrainSubDiv);
            int vz = (int)Math.Round(((wz + origin.Z) / FalloutGrid.FloorDepth + 0.5) * TerrainSubDiv);
            if ((uint)vx < (uint)gridW && (uint)vz < (uint)gridH)
            {
                int idx = vz * gridW + vx;
                if (wy > surfaceHeights[idx])
                    surfaceHeights[idx] = wy;
            }
        }
    }

    // -------------------------------------------------------------------------
    // Shared Smooth Area-Weighted Normal & Tangent Solver (Godot CW Winding)
    // -------------------------------------------------------------------------

    private static (float[] Normals, float[] Tangents) ComputeSmoothNormalsAndTangents(float[] pos, int[] idx)
    {
        int vCount = pos.Length / 3;
        var nrm = new float[vCount * 3];
        var tan = new float[vCount * 4];

        for (int t = 0; t + 2 < idx.Length; t += 3)
        {
            int i0 = idx[t], i1 = idx[t + 1], i2 = idx[t + 2];
            float p0x = pos[i0 * 3], p0y = pos[i0 * 3 + 1], p0z = pos[i0 * 3 + 2];
            float p1x = pos[i1 * 3], p1y = pos[i1 * 3 + 1], p1z = pos[i1 * 3 + 2];
            float p2x = pos[i2 * 3], p2y = pos[i2 * 3 + 1], p2z = pos[i2 * 3 + 2];

            float ax = p2x - p0x, ay = p2y - p0y, az = p2z - p0z;
            float bx = p1x - p0x, by = p1y - p0y, bz = p1z - p0z;
            float nx = ay * bz - az * by;
            float ny = az * bx - ax * bz;
            float nz = ax * by - ay * bx;

            nrm[i0 * 3] += nx; nrm[i0 * 3 + 1] += ny; nrm[i0 * 3 + 2] += nz;
            nrm[i1 * 3] += nx; nrm[i1 * 3 + 1] += ny; nrm[i1 * 3 + 2] += nz;
            nrm[i2 * 3] += nx; nrm[i2 * 3 + 1] += ny; nrm[i2 * 3 + 2] += nz;
        }

        for (int i = 0; i < vCount; i++)
        {
            float nx = nrm[i * 3], ny = nrm[i * 3 + 1], nz = nrm[i * 3 + 2];
            float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-6f) { nx = 0f; ny = 1f; nz = 0f; }
            else { nx /= len; ny /= len; nz /= len; }
            nrm[i * 3] = nx; nrm[i * 3 + 1] = ny; nrm[i * 3 + 2] = nz;

            float tx = 1f - nx * nx;
            float ty = -nx * ny;
            float tz = -nx * nz;
            float tLen = MathF.Sqrt(tx * tx + ty * ty + tz * tz);
            if (tLen < 1e-5f) { tx = 1f; ty = 0f; tz = 0f; }
            else { tx /= tLen; ty /= tLen; tz /= tLen; }
            tan[i * 4] = tx; tan[i * 4 + 1] = ty; tan[i * 4 + 2] = tz; tan[i * 4 + 3] = 1f;
        }

        return (nrm, tan);
    }
}
