using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;

namespace FalloutRemake.Geometry;

/// <summary>3D cave wall sculpting brush modes operating on <see cref="CaveVoxelVolume"/>.</summary>
public enum CaveBrushKind : byte
{
    CarveSphere = 0,        // Spherical 3D excavation (deep niches, alcoves, through-holes, arches)
    CarveConcaveTunnel = 1, // C-shaped concave tunnel profile (flat ceiling overhang + wide hollow mid-wall + flared base)
    AddRock = 2,            // Adds solid 3D rock protrusions, pillars, overhangs and bridges (clamped to ceiling)
    Smooth = 3,             // 3D Laplacian smoothing on local SDF neighborhood
    Roughen = 4,            // Multi-octave 3D rock surface chiseling noise near isosurface
    FlattenTop = 5,         // Flattens upper wall rim cleanly to CeilingY
    AddWallColumn = 6       // Vertical 90-degree wall fill from floor to flat CeilingY (or custom column height)
}

/// <summary>Generated Surface Nets triangle mesh for a single 16x16x16 chunk of <see cref="CaveVoxelVolume"/>.</summary>
public sealed record CaveVoxelChunkMesh(
    int ChunkX,
    int ChunkY,
    int ChunkZ,
    float[] Positions,
    float[] Normals,
    float[] Colors,
    int[] Indices)
{
    public bool IsEmpty => Indices.Length == 0;
}

/// <summary>
/// Pure .NET 8 continuous 3D Voxel / Signed Distance Field (SDF) volume for organic cave walls
/// (<c>maps_authored/&lt;map&gt;_e&lt;elev&gt;/cave_walls.fvox</c>, magic <c>FVOX</c>).
/// <list type="bullet">
///   <item>Convention: <c>sdf &lt; 0</c> = inside solid rock, <c>sdf &gt; 0</c> = open air, <c>sdf == 0</c> = cave surface.</item>
///   <item>Chunked <c>16x16x16</c> Surface Nets mesher with seamless chunk boundaries, smooth SDF-gradient normals,
///   and guaranteed outward clockwise winding for Godot 4 (zero external GDExtension dependencies).</item>
///   <item>Supports C-profile concave overhangs, deep niches, rock protrusions, arches, through-holes,
///   initialization from existing 3D triangle meshes, ZLib-compressed millimeter persistence (<c>FVOX</c>),
///   and optional hex-grid blocker synchronization.</item>
/// </list>
/// </summary>
public sealed class CaveVoxelVolume
{
    public const int ChunkSize = 16;
    public const int FormatVersion = 1;
    public const float DefaultVoxelSize = 0.20f;
    public const float DefaultMinY = -0.30f;
    public const int DefaultSizeY = 16;
    public const float DefaultCeilingY = 2.42f;
    public const int MaxAxisDimension = 512;
    public const long MaxTotalVoxels = 4_000_000L;

    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("FVOX");

    // 12 edges of a unit cube indexed by corners [0..7] where corner bit0=x, bit1=y, bit2=z.
    private static readonly int[,] CubeEdges =
    {
        { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 },
        { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 },
        { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 }
    };

    public float VoxelSize { get; }
    public float MinX { get; }
    public float MinY { get; }
    public float MinZ { get; }
    public int SizeX { get; }
    public int SizeY { get; }
    public int SizeZ { get; }
    public float CeilingY { get; }
    public float[] Sdf { get; }

    public float MaxX => MinX + (SizeX - 1) * VoxelSize;
    public float MaxY => MinY + (SizeY - 1) * VoxelSize;
    public float MaxZ => MinZ + (SizeZ - 1) * VoxelSize;

    public int ChunkCountX => Math.Max(1, (SizeX - 1 + ChunkSize - 1) / ChunkSize);
    public int ChunkCountY => Math.Max(1, (SizeY - 1 + ChunkSize - 1) / ChunkSize);
    public int ChunkCountZ => Math.Max(1, (SizeZ - 1 + ChunkSize - 1) / ChunkSize);

    public CaveVoxelVolume(
        float voxelSize,
        float minX, float minY, float minZ,
        int sizeX, int sizeY, int sizeZ,
        float ceilingY,
        float[]? initialSdf = null)
    {
        if (!float.IsFinite(voxelSize) || voxelSize < 0.08f || voxelSize > 1.0f)
            throw new InvalidDataException($"CaveVoxelVolume voxelSize out of range: {voxelSize}.");
        if (!float.IsFinite(minX) || !float.IsFinite(minY) || !float.IsFinite(minZ) || !float.IsFinite(ceilingY))
            throw new InvalidDataException("CaveVoxelVolume origin/ceiling must be finite.");
        if (sizeX < 3 || sizeY < 3 || sizeZ < 3 || sizeX > MaxAxisDimension || sizeY > MaxAxisDimension || sizeZ > MaxAxisDimension)
            throw new InvalidDataException($"CaveVoxelVolume dimensions out of range: {sizeX}x{sizeY}x{sizeZ}.");
        long total = (long)sizeX * sizeY * sizeZ;
        if (total > MaxTotalVoxels)
            throw new InvalidDataException($"CaveVoxelVolume exceeds maximum voxel budget ({total} > {MaxTotalVoxels}).");

        VoxelSize = voxelSize;
        MinX = minX;
        MinY = minY;
        MinZ = minZ;
        SizeX = sizeX;
        SizeY = sizeY;
        SizeZ = sizeZ;
        CeilingY = ceilingY;

        if (initialSdf != null)
        {
            if (initialSdf.Length != total)
                throw new InvalidDataException($"CaveVoxelVolume SDF length mismatch: got {initialSdf.Length}, expected {total}.");
            Sdf = (float[])initialSdf.Clone();
        }
        else
        {
            Sdf = new float[total];
            // Default: solid rock slab below CeilingY, open air above CeilingY.
            for (int z = 0; z < sizeZ; z++)
                for (int y = 0; y < sizeY; y++)
                {
                    float wy = MinY + y * VoxelSize;
                    float d = wy - CeilingY;
                    int row = (z * sizeY + y) * sizeX;
                    for (int x = 0; x < sizeX; x++)
                        Sdf[row + x] = d;
                }
        }
    }

    public int Index(int x, int y, int z) => (z * SizeY + y) * SizeX + x;

    public float GetVoxel(int x, int y, int z)
    {
        int cx = Math.Clamp(x, 0, SizeX - 1);
        int cy = Math.Clamp(y, 0, SizeY - 1);
        int cz = Math.Clamp(z, 0, SizeZ - 1);
        return Sdf[(cz * SizeY + cy) * SizeX + cx];
    }

    /// <summary>Continuous trilinear SDF sample at world/layout-local coordinates (<c>&lt; 0</c> rock, <c>&gt; 0</c> air).</summary>
    public float SampleSdf(float wx, float wy, float wz)
    {
        float gx = (wx - MinX) / VoxelSize;
        float gy = (wy - MinY) / VoxelSize;
        float gz = (wz - MinZ) / VoxelSize;
        if (gx < 0f || gy < 0f || gz < 0f || gx > SizeX - 1 || gy > SizeY - 1 || gz > SizeZ - 1)
            return wy - CeilingY;

        int x0 = Math.Clamp((int)MathF.Floor(gx), 0, SizeX - 2);
        int y0 = Math.Clamp((int)MathF.Floor(gy), 0, SizeY - 2);
        int z0 = Math.Clamp((int)MathF.Floor(gz), 0, SizeZ - 2);
        float tx = Math.Clamp(gx - x0, 0f, 1f);
        float ty = Math.Clamp(gy - y0, 0f, 1f);
        float tz = Math.Clamp(gz - z0, 0f, 1f);

        float c000 = GetVoxel(x0, y0, z0);
        float c100 = GetVoxel(x0 + 1, y0, z0);
        float c010 = GetVoxel(x0, y0 + 1, z0);
        float c110 = GetVoxel(x0 + 1, y0 + 1, z0);
        float c001 = GetVoxel(x0, y0, z0 + 1);
        float c101 = GetVoxel(x0 + 1, y0, z0 + 1);
        float c011 = GetVoxel(x0, y0 + 1, z0 + 1);
        float c111 = GetVoxel(x0 + 1, y0 + 1, z0 + 1);

        float c00 = c000 + (c100 - c000) * tx;
        float c10 = c010 + (c110 - c010) * tx;
        float c01 = c001 + (c101 - c001) * tx;
        float c11 = c011 + (c111 - c011) * tx;

        float c0 = c00 + (c10 - c00) * ty;
        float c1 = c01 + (c11 - c01) * ty;
        return c0 + (c1 - c0) * tz;
    }

    /// <summary>Smooth outward normal computed from central-difference SDF gradient (pointing from rock into air).</summary>
    public (float Nx, float Ny, float Nz) SampleNormal(float wx, float wy, float wz)
    {
        float h = VoxelSize * 0.55f;
        float dx = SampleSdf(wx + h, wy, wz) - SampleSdf(wx - h, wy, wz);
        float dy = SampleSdf(wx, wy + h, wz) - SampleSdf(wx, wy - h, wz);
        float dz = SampleSdf(wx, wy, wz + h) - SampleSdf(wx, wy, wz - h);
        float len = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        if (len < 1e-6f) return (0f, 1f, 0f);
        float inv = 1f / len;
        return (dx * inv, dy * inv, dz * inv);
    }

    /// <summary>
    /// Applies one of the 6 3D cave sculpting brushes (supporting optional independent <paramref name="radiusY"/>
    /// and <paramref name="radiusZ"/> semi-axes for ellipsoidal/ovoid control) and returns the exact list of dirty
    /// <c>16x16x16</c> chunks requiring remeshing.
    /// </summary>
    public List<(int Cx, int Cy, int Cz)> ApplyBrush(
        CaveBrushKind kind,
        float cx, float cy, float cz,
        float radius,
        float strength,
        float radiusY = -1f,
        float radiusZ = -1f,
        float yawDeg = 0f)
    {
        float rx = Math.Clamp(radius, 0.25f, 12.0f);
        float ry = radiusY > 0f ? Math.Clamp(radiusY, 0.20f, 6.0f) : rx;
        float rz = radiusZ > 0f ? Math.Clamp(radiusZ, 0.25f, 12.0f) : rx;
        strength = Math.Clamp(strength, 0.02f, 1.0f);

        float yawRad = yawDeg * (MathF.PI / 180f);
        float cosY = MathF.Cos(yawRad);
        float sinY = MathF.Sin(yawRad);

        float effRadiusX = kind == CaveBrushKind.CarveConcaveTunnel ? rx * 1.25f : rx;
        float effRadiusZ = kind == CaveBrushKind.CarveConcaveTunnel ? rz * 1.25f : rz;
        float halfX = MathF.Abs(cosY) * effRadiusX + MathF.Abs(sinY) * effRadiusZ;
        float halfZ = MathF.Abs(sinY) * effRadiusX + MathF.Abs(cosY) * effRadiusZ;
        float colH = radiusY > 0f ? Math.Clamp(ry * 2.0f, 0.70f, CeilingY) : CeilingY;
        float minR3 = MathF.Min(rx, MathF.Min(ry, rz));

        float minBx = cx - halfX - VoxelSize;
        float maxBx = cx + halfX + VoxelSize;
        float minBz = cz - halfZ - VoxelSize;
        float maxBz = cz + halfZ + VoxelSize;
        bool isCol = kind is CaveBrushKind.CarveConcaveTunnel or CaveBrushKind.FlattenTop or CaveBrushKind.AddWallColumn;
        float minBy = isCol ? MinY : cy - ry - VoxelSize;
        float maxBy = isCol ? MaxY : cy + ry + VoxelSize;

        int gx0 = Math.Clamp((int)MathF.Floor((minBx - MinX) / VoxelSize), 1, SizeX - 2);
        int gx1 = Math.Clamp((int)MathF.Ceiling((maxBx - MinX) / VoxelSize), 1, SizeX - 2);
        int gy0 = Math.Clamp((int)MathF.Floor((minBy - MinY) / VoxelSize), 0, SizeY - 1);
        int gy1 = Math.Clamp((int)MathF.Ceiling((maxBy - MinY) / VoxelSize), 0, SizeY - 1);
        int gz0 = Math.Clamp((int)MathF.Floor((minBz - MinZ) / VoxelSize), 1, SizeZ - 2);
        int gz1 = Math.Clamp((int)MathF.Ceiling((maxBz - MinZ) / VoxelSize), 1, SizeZ - 2);

        float[]? snapshot = kind == CaveBrushKind.Smooth ? (float[])Sdf.Clone() : null;
        var dirtySet = new HashSet<(int, int, int)>();

        void MarkDirty(int x, int y, int z)
        {
            // Mark chunk and immediate neighbor chunks if on a 1-voxel boundary so Surface Nets seams stay watertight.
            for (int dz = -1; dz <= 1; dz++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = Math.Clamp(x + dx, 0, SizeX - 2);
                        int ny = Math.Clamp(y + dy, 0, SizeY - 2);
                        int nz = Math.Clamp(z + dz, 0, SizeZ - 2);
                        dirtySet.Add((nx / ChunkSize, ny / ChunkSize, nz / ChunkSize));
                    }
        }

        static float SmoothFalloff(float t)
        {
            if (t >= 1f) return 0f;
            if (t <= 0f) return 1f;
            return 0.5f * (1f + MathF.Cos(t * MathF.PI));
        }

        for (int z = gz0; z <= gz1; z++)
        {
            float wz = MinZ + z * VoxelSize;
            float dz = wz - cz;
            for (int y = gy0; y <= gy1; y++)
            {
                float wy = MinY + y * VoxelSize;
                float dy = wy - cy;
                float nyR = dy / ry;
                float nyR2 = nyR / ry;
                int row = (z * SizeY + y) * SizeX;
                for (int x = gx0; x <= gx1; x++)
                {
                    float wx = MinX + x * VoxelSize;
                    float dx = wx - cx;
                    float lx = dx * cosY - dz * sinY;
                    float lz = dx * sinY + dz * cosY;
                    int idx = row + x;
                    float cur = Sdf[idx];
                    float next = cur;

                    switch (kind)
                    {
                        case CaveBrushKind.CarveSphere:
                        {
                            float nxR = lx / rx;
                            float nzR = lz / rz;
                            float k0 = MathF.Sqrt(nxR * nxR + nyR * nyR + nzR * nzR);
                            if (k0 >= 1f) continue;
                            float w = SmoothFalloff(k0);
                            float target = minR3;
                            if (k0 > 1e-5f)
                            {
                                float nxR2 = nxR / rx;
                                float nzR2 = nzR / rz;
                                float k1 = MathF.Sqrt(nxR2 * nxR2 + nyR2 * nyR2 + nzR2 * nzR2);
                                target = k0 * (1f - k0) / MathF.Max(k1, 1e-6f);
                            }
                            float blend = Math.Clamp(strength * (0.35f + 0.65f * w), 0f, 1f);
                            float desired = MathF.Max(cur, target);
                            next = cur + (desired - cur) * blend;
                            break;
                        }
                        case CaveBrushKind.CarveConcaveTunnel:
                        {
                            if (wy > colH)
                            {
                                if (colH >= CeilingY - 0.02f)
                                {
                                    float cx0 = lx / effRadiusX;
                                    float cz0 = lz / effRadiusZ;
                                    if (cx0 * cx0 + cz0 * cz0 < 1f && cur < wy - CeilingY)
                                        next = MathF.Max(cur, wy - CeilingY);
                                }
                                break;
                            }
                            float profileMult = ConcaveProfileRadiusMultiplier(wy, colH, CeilingY);
                            if (profileMult <= 0.01f) continue;
                            float erx = rx * profileMult;
                            float erz = rz * profileMult;
                            float ux = lx / erx;
                            float uz = lz / erz;
                            float k0 = MathF.Sqrt(ux * ux + uz * uz);
                            if (k0 >= 1f) continue;
                            float w = SmoothFalloff(k0);
                            float target = MathF.Min(erx, erz);
                            if (k0 > 1e-5f)
                            {
                                float k1 = MathF.Sqrt((ux / erx) * (ux / erx) + (uz / erz) * (uz / erz));
                                target = k0 * (1f - k0) / MathF.Max(k1, 1e-6f);
                            }
                            float blend = Math.Clamp(strength * (0.40f + 0.60f * w), 0f, 1f);
                            float desired = MathF.Max(cur, target);
                            next = cur + (desired - cur) * blend;
                            break;
                        }
                        case CaveBrushKind.AddRock:
                        {
                            float nxR = lx / rx;
                            float nzR = lz / rz;
                            float k0 = MathF.Sqrt(nxR * nxR + nyR * nyR + nzR * nzR);
                            if (k0 >= 1f) continue;
                            float w = SmoothFalloff(k0);
                            float sdRock = -minR3;
                            if (k0 > 1e-5f)
                            {
                                float nxR2 = nxR / rx;
                                float nzR2 = nzR / rz;
                                float k1 = MathF.Sqrt(nxR2 * nxR2 + nyR2 * nyR2 + nzR2 * nzR2);
                                sdRock = k0 * (k0 - 1f) / MathF.Max(k1, 1e-6f);
                            }
                            float clampedTarget = MathF.Max(sdRock, wy - CeilingY);
                            float blend = Math.Clamp(strength * (0.35f + 0.65f * w), 0f, 1f);
                            float desired = MathF.Min(cur, clampedTarget);
                            next = cur + (desired - cur) * blend;
                            if (wy > CeilingY) next = MathF.Max(next, wy - CeilingY);
                            break;
                        }
                        case CaveBrushKind.AddWallColumn:
                        {
                            float ux = lx / rx;
                            float uz = lz / rz;
                            float k0 = MathF.Sqrt(ux * ux + uz * uz);
                            if (k0 >= 1f) continue;
                            if (wy > CeilingY)
                            {
                                if (cur < wy - CeilingY) next = MathF.Max(cur, wy - CeilingY);
                                break;
                            }
                            float w = SmoothFalloff(k0);
                            float sd2D = -MathF.Min(rx, rz);
                            if (k0 > 1e-5f)
                            {
                                float k1 = MathF.Sqrt((ux / rx) * (ux / rx) + (uz / rz) * (uz / rz));
                                sd2D = k0 * (k0 - 1f) / MathF.Max(k1, 1e-6f);
                            }
                            float sdCol = MathF.Max(sd2D, wy - colH);
                            float blend = Math.Clamp(strength * (0.45f + 0.55f * w), 0f, 1f);
                            if (wy <= colH)
                                next = cur + (MathF.Min(cur, sdCol) - cur) * blend;
                            else if (cur < wy - colH)
                                next = cur + (MathF.Max(cur, wy - colH) - cur) * (blend * 0.5f);
                            break;
                        }
                        case CaveBrushKind.Smooth:
                        {
                            if (y <= 0 || y >= SizeY - 1) continue;
                            float nxR = lx / rx;
                            float nzR = lz / rz;
                            float k0 = MathF.Sqrt(nxR * nxR + nyR * nyR + nzR * nzR);
                            if (k0 >= 1f) continue;
                            float w = SmoothFalloff(k0);
                            float avg = (
                                snapshot![Index(x - 1, y, z)] + snapshot[Index(x + 1, y, z)] +
                                snapshot[Index(x, y - 1, z)] + snapshot[Index(x, y + 1, z)] +
                                snapshot[Index(x, y, z - 1)] + snapshot[Index(x, y, z + 1)] +
                                snapshot[idx] * 2f) / 8f;
                            next = cur + (avg - cur) * Math.Clamp(strength * 0.65f * w, 0f, 1f);
                            break;
                        }
                        case CaveBrushKind.Roughen:
                        {
                            if (MathF.Abs(cur) > VoxelSize * 3.8f || wy > CeilingY - 0.12f) continue;
                            float nxR = lx / rx;
                            float nzR = lz / rz;
                            float k0 = MathF.Sqrt(nxR * nxR + nyR * nyR + nzR * nzR);
                            if (k0 >= 1f) continue;
                            float w = SmoothFalloff(k0);
                            float n = RockNoise3D(wx, wy, wz);
                            next = cur + n * (0.26f * strength * w);
                            break;
                        }
                        case CaveBrushKind.FlattenTop:
                        {
                            if (wy < CeilingY - 0.80f) continue;
                            float ux = lx / rx;
                            float uz = lz / rz;
                            float k0 = MathF.Sqrt(ux * ux + uz * uz);
                            if (k0 >= 1f) continue;
                            float w = SmoothFalloff(k0);
                            float planeSdf = wy - CeilingY;
                            if (wy > CeilingY)
                                next = MathF.Max(cur, cur + (planeSdf - cur) * Math.Clamp(strength * 0.8f * w, 0f, 1f));
                            else if (cur < 0.35f)
                                next = cur + (MathF.Min(cur, planeSdf) - cur) * Math.Clamp(strength * 0.65f * w, 0f, 1f);
                            break;
                        }
                    }

                    next = Math.Clamp(next, -8.0f, 8.0f);
                    if (MathF.Abs(next - cur) > 1e-5f)
                    {
                        Sdf[idx] = next;
                        MarkDirty(x, y, z);
                    }
                }
            }
        }

        return new List<(int Cx, int Cy, int Cz)>(dirtySet);
    }

    /// <summary>
    /// Returns the horizontal carve radius multiplier at height <paramref name="wy"/> producing an organic
    /// C-shaped concave cave wall: open corridor center with overhanging flat top rim (<c>0.78x</c>),
    /// recessed concave middle (<c>1.18x</c>), and flared floor base (<c>0.80x</c>).
    /// When <paramref name="tunnelH"/> is intentionally lower than <paramref name="ceilingY"/>, closes the arch roof
    /// above <c>tunnelH - 0.14</c> so users can carve covered arches and low passages.
    /// </summary>
    public static float ConcaveProfileRadiusMultiplier(float wy, float tunnelH, float ceilingY = DefaultCeilingY)
    {
        float h = Math.Clamp(wy / MathF.Max(0.5f, tunnelH), 0f, 1.2f);
        bool openTop = tunnelH >= ceilingY - 0.05f;
        if (wy >= tunnelH - 0.16f)
            return openTop ? 0.78f : 0f; // open corridor center with solid 0.40x overhang lip along the wall rim!
        // Upper overhang transition: h in [0.74..0.94] -> taper from 1.08 down to 0.78 (or 0.56 for covered arch)
        if (h > 0.74f)
        {
            float t = Math.Clamp((h - 0.74f) / 0.20f, 0f, 1f);
            float topR = openTop ? 0.78f : 0.56f;
            return 1.08f * (1f - t) + topR * t;
        }
        // Mid concave belly: h in [0.24..0.74] -> arch outward up to 1.20x!
        if (h >= 0.24f)
        {
            float u = (h - 0.24f) / 0.50f; // 0..1
            float arch = MathF.Sin(u * MathF.PI);
            return 1.04f + 0.16f * arch;
        }
        // Lower flared rock foot: h in [0.0..0.24] -> narrow down toward 0.80x at floor
        float f = Math.Clamp(h / 0.24f, 0f, 1f);
        return 0.80f + 0.24f * f;
    }

    private static float RockNoise3D(float x, float y, float z)
    {
        float a = MathF.Sin(x * 1.9f + z * 1.3f + y * 2.1f) * MathF.Cos(z * 2.3f - x * 1.1f);
        float b = MathF.Sin(x * 4.3f - y * 3.7f + z * 3.9f) * 0.5f;
        float c = MathF.Cos(x * 7.1f + z * 6.7f - y * 5.3f) * 0.25f;
        return (a + b + c) / 1.75f;
    }

    /// <summary>Builds a watertight Surface Nets mesh for chunk <c>(chunkX, chunkY, chunkZ)</c>.</summary>
    public CaveVoxelChunkMesh BuildChunkMesh(int chunkX, int chunkY, int chunkZ)
    {
        int x0 = chunkX * ChunkSize;
        int y0 = chunkY * ChunkSize;
        int z0 = chunkZ * ChunkSize;
        int x1 = Math.Min(x0 + ChunkSize, SizeX - 1);
        int y1 = Math.Min(y0 + ChunkSize, SizeY - 1);
        int z1 = Math.Min(z0 + ChunkSize, SizeZ - 1);

        if (x0 >= x1 || y0 >= y1 || z0 >= z1)
        {
            return new CaveVoxelChunkMesh(chunkX, chunkY, chunkZ,
                Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(), Array.Empty<int>());
        }

        // Compute cell vertices in a 1-cell negative halo [hx0..x1) so quads spanning chunk edges match neighbors identically!
        int hx0 = Math.Max(0, x0 - 1);
        int hy0 = Math.Max(0, y0 - 1);
        int hz0 = Math.Max(0, z0 - 1);
        int dimX = x1 - hx0;
        int dimY = y1 - hy0;
        int dimZ = z1 - hz0;

        int[] cellToVert = new int[dimX * dimY * dimZ];
        Array.Fill(cellToVert, -1);

        var positions = new List<float>(1024);
        var normals = new List<float>(1024);
        var colors = new List<float>(1024);
        var indices = new List<int>(2048);

        int CellSlot(int cx, int cy, int cz) => ((cz - hz0) * dimY + (cy - hy0)) * dimX + (cx - hx0);

        Span<float> cVal = stackalloc float[8];
        for (int cz = hz0; cz < z1; cz++)
        {
            for (int cy = hy0; cy < y1; cy++)
            {
                for (int cx = hx0; cx < x1; cx++)
                {
                    int mask = 0;
                    for (int i = 0; i < 8; i++)
                    {
                        float v = GetVoxel(cx + (i & 1), cy + ((i >> 1) & 1), cz + ((i >> 2) & 1));
                        cVal[i] = v;
                        if (v < 0f) mask |= (1 << i);
                    }
                    if (mask == 0 || mask == 255) continue;

                    float sumX = 0f, sumY = 0f, sumZ = 0f;
                    int crossings = 0;
                    for (int e = 0; e < 12; e++)
                    {
                        int a = CubeEdges[e, 0];
                        int b = CubeEdges[e, 1];
                        float va = cVal[a];
                        float vb = cVal[b];
                        if ((va < 0f) == (vb < 0f)) continue;
                        float denom = va - vb;
                        float t = MathF.Abs(denom) > 1e-7f ? Math.Clamp(va / denom, 0f, 1f) : 0.5f;
                        float ax = a & 1, ay = (a >> 1) & 1, az = (a >> 2) & 1;
                        float bx = b & 1, by = (b >> 1) & 1, bz = (b >> 2) & 1;
                        sumX += ax + (bx - ax) * t;
                        sumY += ay + (by - ay) * t;
                        sumZ += az + (bz - az) * t;
                        crossings++;
                    }
                    if (crossings == 0) continue;

                    float invC = 1f / crossings;
                    float wx = MinX + (cx + sumX * invC) * VoxelSize;
                    float wy = MinY + (cy + sumY * invC) * VoxelSize;
                    float wz = MinZ + (cz + sumZ * invC) * VoxelSize;
                    var (nx, ny, nz) = SampleNormal(wx, wy, wz);

                    // Vertex colors aligned with KlamathToxicE0CavernShaderCode:
                    // R = exposed limestone rock accent (stronger on overhangs/ledges), G = damp base moss near floor
                    float overhangAccent = Math.Clamp(-ny * 0.75f + (1f - MathF.Abs(ny)) * 0.22f, 0f, 1f);
                    float dampBase = Math.Clamp((0.55f - wy) / 0.55f, 0f, 1f) * 0.55f;

                    int vIdx = positions.Count / 3;
                    cellToVert[CellSlot(cx, cy, cz)] = vIdx;
                    positions.Add(wx); positions.Add(wy); positions.Add(wz);
                    normals.Add(nx); normals.Add(ny); normals.Add(nz);
                    colors.Add(overhangAccent); colors.Add(dampBase); colors.Add(0f); colors.Add(1f);
                }
            }
        }

        if (positions.Count == 0)
        {
            return new CaveVoxelChunkMesh(chunkX, chunkY, chunkZ,
                Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(), Array.Empty<int>());
        }

        void EmitQuad(int v0, int v1, int v2, int v3, float outX, float outY, float outZ)
        {
            if (v0 < 0 || v1 < 0 || v2 < 0 || v3 < 0) return;
            float p0x = positions[v0 * 3], p0y = positions[v0 * 3 + 1], p0z = positions[v0 * 3 + 2];
            float p1x = positions[v1 * 3], p1y = positions[v1 * 3 + 1], p1z = positions[v1 * 3 + 2];
            float p2x = positions[v2 * 3], p2y = positions[v2 * 3 + 1], p2z = positions[v2 * 3 + 2];

            // Godot 4 CW front-face normal is Cross(p2 - p0, p1 - p0). Orient strictly toward outDir (rock -> air).
            float ux = p2x - p0x, uy = p2y - p0y, uz = p2z - p0z;
            float vx = p1x - p0x, vy = p1y - p0y, vz = p1z - p0z;
            float cxn = uy * vz - uz * vy;
            float cyn = uz * vx - ux * vz;
            float czn = ux * vy - uy * vx;
            float dot = cxn * outX + cyn * outY + czn * outZ;

            if (dot >= 0f)
            {
                indices.Add(v0); indices.Add(v1); indices.Add(v2);
                indices.Add(v0); indices.Add(v2); indices.Add(v3);
            }
            else
            {
                indices.Add(v0); indices.Add(v3); indices.Add(v2);
                indices.Add(v0); indices.Add(v2); indices.Add(v1);
            }
        }

        for (int z = z0; z < z1; z++)
        {
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    float s0 = GetVoxel(x, y, z);

                    // X-edge: (x,y,z) -> (x+1,y,z), shared by 4 cells around y/z
                    if (y > 0 && z > 0)
                    {
                        float sx = GetVoxel(x + 1, y, z);
                        if ((s0 < 0f) != (sx < 0f))
                        {
                            float outX = s0 < 0f ? 1f : -1f;
                            EmitQuad(
                                cellToVert[CellSlot(x, y, z)],
                                cellToVert[CellSlot(x, y - 1, z)],
                                cellToVert[CellSlot(x, y - 1, z - 1)],
                                cellToVert[CellSlot(x, y, z - 1)],
                                outX, 0f, 0f);
                        }
                    }

                    // Y-edge: (x,y,z) -> (x,y+1,z), shared by 4 cells around x/z
                    if (x > 0 && z > 0)
                    {
                        float sy = GetVoxel(x, y + 1, z);
                        if ((s0 < 0f) != (sy < 0f))
                        {
                            float outY = s0 < 0f ? 1f : -1f;
                            EmitQuad(
                                cellToVert[CellSlot(x, y, z)],
                                cellToVert[CellSlot(x, y, z - 1)],
                                cellToVert[CellSlot(x - 1, y, z - 1)],
                                cellToVert[CellSlot(x - 1, y, z)],
                                0f, outY, 0f);
                        }
                    }

                    // Z-edge: (x,y,z) -> (x,y,z+1), shared by 4 cells around x/y
                    if (x > 0 && y > 0)
                    {
                        float sz = GetVoxel(x, y, z + 1);
                        if ((s0 < 0f) != (sz < 0f))
                        {
                            float outZ = s0 < 0f ? 1f : -1f;
                            EmitQuad(
                                cellToVert[CellSlot(x, y, z)],
                                cellToVert[CellSlot(x - 1, y, z)],
                                cellToVert[CellSlot(x - 1, y - 1, z)],
                                cellToVert[CellSlot(x, y - 1, z)],
                                0f, 0f, outZ);
                        }
                    }
                }
            }
        }

        return new CaveVoxelChunkMesh(
            chunkX, chunkY, chunkZ,
            positions.ToArray(), normals.ToArray(), colors.ToArray(), indices.ToArray());
    }

    public List<CaveVoxelChunkMesh> BuildAllNonEmptyChunks()
    {
        var list = new List<CaveVoxelChunkMesh>();
        for (int cz = 0; cz < ChunkCountZ; cz++)
            for (int cy = 0; cy < ChunkCountY; cy++)
                for (int cx = 0; cx < ChunkCountX; cx++)
                {
                    CaveVoxelChunkMesh mesh = BuildChunkMesh(cx, cy, cz);
                    if (!mesh.IsEmpty) list.Add(mesh);
                }
        return list;
    }

    /// <summary>
    /// Finds all Fallout 2 hexes whose walkable column at character torso height (<paramref name="torsoYLow"/>..<paramref name="torsoYHigh"/>)
    /// is invaded by solid sculpted rock (<c>sdf &lt; solidThreshold</c>), so navigation blocks carved/added rock walls
    /// while leaving high cave overhangs above head height walkable!
    /// </summary>
    public HashSet<int> ComputeInvadedWalkableHexes(
        GroundPoint layoutOrigin,
        float torsoYLow = 0.55f,
        float torsoYHigh = 1.15f,
        float solidThreshold = -0.10f)
    {
        var blocked = new HashSet<int>();
        // Restrict scan strictly to the XZ bounding box of this voxel volume.
        float step = 0.65f;
        for (float wx = MinX; wx <= MaxX; wx += step)
        {
            for (float wz = MinZ; wz <= MaxZ; wz += step)
            {
                int? hexOpt = FalloutGrid.HexAt(new GroundPoint(wx + layoutOrigin.X, wz + layoutOrigin.Z));
                if (hexOpt is not int hex || !HexNavigation.Valid(hex) || blocked.Contains(hex)) continue;
                GroundPoint local = FalloutGrid.HexCenter(hex) - layoutOrigin;
                float lx = (float)local.X;
                float lz = (float)local.Z;
                if (lx < MinX || lx > MaxX || lz < MinZ || lz > MaxZ) continue;
                float sLow = SampleSdf(lx, torsoYLow, lz);
                float sHigh = SampleSdf(lx, torsoYHigh, lz);
                if (sLow < solidThreshold || sHigh < solidThreshold)
                    blocked.Add(hex);
            }
        }
        return blocked;
    }

    /// <summary>
    /// Converts a 3D cavern triangle mesh (such as <c>CaveE0_SculptedCavern.glb</c>) into a continuous SDF
    /// <see cref="CaveVoxelVolume"/> using triangle-scattered vertical ray-parity sign classification,
    /// parallel Z-slab narrow-band exact point-to-triangle distance, and 26-connected 3D fast sweeping.
    /// </summary>
    public static CaveVoxelVolume FromTriangleMesh(
        float[] positions,
        int[] indices,
        float voxelSize = DefaultVoxelSize,
        float minY = DefaultMinY,
        int sizeY = DefaultSizeY,
        float ceilingY = DefaultCeilingY,
        float padXZ = 0.8f)
    {
        if (positions == null || indices == null || positions.Length < 9 || indices.Length < 3)
            throw new InvalidDataException("Source triangle mesh is empty.");

        float meshMinX = float.MaxValue, meshMaxX = float.MinValue;
        float meshMinZ = float.MaxValue, meshMaxZ = float.MinValue;
        for (int i = 0; i + 2 < positions.Length; i += 3)
        {
            float x = positions[i], z = positions[i + 2];
            if (x < meshMinX) meshMinX = x;
            if (x > meshMaxX) meshMaxX = x;
            if (z < meshMinZ) meshMinZ = z;
            if (z > meshMaxZ) meshMaxZ = z;
        }

        float spanX = (meshMaxX - meshMinX) + padXZ * 2f;
        float spanZ = (meshMaxZ - meshMinZ) + padXZ * 2f;
        float maxSpan = MathF.Max(spanX, spanZ);
        if (maxSpan / voxelSize + 2f > MaxAxisDimension)
            voxelSize = MathF.Min(0.50f, (maxSpan / (MaxAxisDimension - 2)) * 1.02f);

        float minX = MathF.Floor((meshMinX - padXZ) / voxelSize) * voxelSize;
        float minZ = MathF.Floor((meshMinZ - padXZ) / voxelSize) * voxelSize;
        int sizeX = Math.Clamp((int)MathF.Ceiling((meshMaxX + padXZ - minX) / voxelSize) + 1, 4, MaxAxisDimension);
        int sizeZ = Math.Clamp((int)MathF.Ceiling((meshMaxZ + padXZ - minZ) / voxelSize) + 1, 4, MaxAxisDimension);

        long total = (long)sizeX * sizeY * sizeZ;
        if (total > MaxTotalVoxels)
        {
            float scaleUp = MathF.Sqrt((float)total / MaxTotalVoxels) * 1.05f;
            voxelSize = MathF.Min(0.50f, voxelSize * scaleUp);
            minX = MathF.Floor((meshMinX - padXZ) / voxelSize) * voxelSize;
            minZ = MathF.Floor((meshMinZ - padXZ) / voxelSize) * voxelSize;
            sizeX = Math.Clamp((int)MathF.Ceiling((meshMaxX + padXZ - minX) / voxelSize) + 1, 4, MaxAxisDimension);
            sizeZ = Math.Clamp((int)MathF.Ceiling((meshMaxZ + padXZ - minZ) / voxelSize) + 1, 4, MaxAxisDimension);
            total = (long)sizeX * sizeY * sizeZ;
        }

        int triCount = indices.Length / 3;
        float invVoxel = 1f / voxelSize;
        float maxY = minY + (sizeY - 1) * voxelSize;
        float narrowBand = MathF.Max(voxelSize * 2.5f, 0.55f);
        const float maxDist = 1.4f;
        float maxDistSq = maxDist * maxDist;

        // Pass 1: Triangle-scattered vertical ray parity per (gx, gz) column + Z-slab triangle bucketing
        var colHits = new List<float>?[sizeX * sizeZ];
        var zSlabs = new List<int>?[sizeZ];
        var triBounds = new float[triCount * 6]; // [minX, maxX, minY, maxY, minZ, maxZ]
        var triPlane = new float[triCount * 4];  // [nx, ny, nz, d]

        for (int t = 0; t < triCount; t++)
        {
            int i0 = indices[t * 3] * 3, i1 = indices[t * 3 + 1] * 3, i2 = indices[t * 3 + 2] * 3;
            float ax = positions[i0], ay = positions[i0 + 1], az = positions[i0 + 2];
            float bx = positions[i1], by = positions[i1 + 1], bz = positions[i1 + 2];
            float cx = positions[i2], cy = positions[i2 + 1], cz = positions[i2 + 2];

            float tMinX = MathF.Min(ax, MathF.Min(bx, cx));
            float tMaxX = MathF.Max(ax, MathF.Max(bx, cx));
            float tMinY = MathF.Min(ay, MathF.Min(by, cy));
            float tMaxY = MathF.Max(ay, MathF.Max(by, cy));
            float tMinZ = MathF.Min(az, MathF.Min(bz, cz));
            float tMaxZ = MathF.Max(az, MathF.Max(bz, cz));

            int bOff = t * 6;
            triBounds[bOff] = tMinX; triBounds[bOff + 1] = tMaxX;
            triBounds[bOff + 2] = tMinY; triBounds[bOff + 3] = tMaxY;
            triBounds[bOff + 4] = tMinZ; triBounds[bOff + 5] = tMaxZ;

            // Precompute unit plane equation for ultra-fast early rejection in Pass 2
            float abx = bx - ax, aby = by - ay, abz = bz - az;
            float acx = cx - ax, acy = cy - ay, acz = cz - az;
            float nx = aby * acz - abz * acy;
            float ny = abz * acx - abx * acz;
            float nz = abx * acy - aby * acx;
            float nLen = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (nLen > 1e-8f)
            {
                float invN = 1f / nLen;
                nx *= invN; ny *= invN; nz *= invN;
                int pOff = t * 4;
                triPlane[pOff] = nx; triPlane[pOff + 1] = ny; triPlane[pOff + 2] = nz;
                triPlane[pOff + 3] = -(nx * ax + ny * ay + nz * az);
            }

            // Scatter upward vertical ray intersections for non-vertical triangles onto overlapping (gx, gz) columns
            float v0x = cx - ax, v0z = cz - az;
            float v1x = bx - ax, v1z = bz - az;
            float denom = v0x * v1z - v0z * v1x;
            if (MathF.Abs(denom) >= 1e-8f)
            {
                float invD = 1f / denom;
                int rgx0 = Math.Clamp((int)MathF.Floor((tMinX - minX - 1e-3f) * invVoxel), 0, sizeX - 1);
                int rgx1 = Math.Clamp((int)MathF.Ceiling((tMaxX - minX + 1e-3f) * invVoxel), 0, sizeX - 1);
                int rgz0 = Math.Clamp((int)MathF.Floor((tMinZ - minZ - 1e-3f) * invVoxel), 0, sizeZ - 1);
                int rgz1 = Math.Clamp((int)MathF.Ceiling((tMaxZ - minZ + 1e-3f) * invVoxel), 0, sizeZ - 1);
                for (int gz = rgz0; gz <= rgz1; gz++)
                {
                    float rz = minZ + gz * voxelSize + 2.91e-4f;
                    float v2z = rz - az;
                    int colRow = gz * sizeX;
                    for (int gx = rgx0; gx <= rgx1; gx++)
                    {
                        float rx = minX + gx * voxelSize + 1.37e-4f;
                        float v2x = rx - ax;
                        float u = (v2x * v1z - v2z * v1x) * invD;
                        if (u < 0f || u > 1f) continue;
                        float v = (v0x * v2z - v0z * v2x) * invD;
                        if (v < 0f || u + v > 1f) continue;
                        float hitY = ay + u * (cy - ay) + v * (by - ay);
                        (colHits[colRow + gx] ??= new List<float>(4)).Add(hitY);
                    }
                }
            }

            // Bucket into narrow-band Z slabs if triangle overlaps the volume's Y range (+ narrowBand)
            if (tMaxY + narrowBand >= minY && tMinY - narrowBand <= maxY)
            {
                int z0 = Math.Clamp((int)MathF.Floor((tMinZ - narrowBand - minZ) * invVoxel), 0, sizeZ - 1);
                int z1 = Math.Clamp((int)MathF.Ceiling((tMaxZ + narrowBand - minZ) * invVoxel), 0, sizeZ - 1);
                for (int gz = z0; gz <= z1; gz++)
                    (zSlabs[gz] ??= new List<int>(64)).Add(t);
            }
        }

        // Pass 2: Parallel exact narrow-band unsigned distance per Z-slab (zero contention across threads!)
        float[] distSq = new float[total];
        Array.Fill(distSq, maxDistSq);

        Parallel.For(0, sizeZ, gz =>
        {
            List<int>? slabTris = zSlabs[gz];
            if (slabTris == null || slabTris.Count == 0) return;

            float wz = minZ + gz * voxelSize;
            int zBase = gz * sizeY * sizeX;

            for (int ti = 0; ti < slabTris.Count; ti++)
            {
                int t = slabTris[ti];
                int bOff = t * 6;
                float tMinX = triBounds[bOff], tMaxX = triBounds[bOff + 1];
                float tMinY = triBounds[bOff + 2], tMaxY = triBounds[bOff + 3];
                float tMinZ = triBounds[bOff + 4], tMaxZ = triBounds[bOff + 5];

                float dzBox = wz < tMinZ ? tMinZ - wz : (wz > tMaxZ ? wz - tMaxZ : 0f);
                float dzBoxSq = dzBox * dzBox;
                if (dzBoxSq >= maxDistSq) continue;

                int gx0 = Math.Clamp((int)MathF.Floor((tMinX - narrowBand - minX) * invVoxel), 0, sizeX - 1);
                int gx1 = Math.Clamp((int)MathF.Ceiling((tMaxX + narrowBand - minX) * invVoxel), 0, sizeX - 1);
                int gy0 = Math.Clamp((int)MathF.Floor((tMinY - narrowBand - minY) * invVoxel), 0, sizeY - 1);
                int gy1 = Math.Clamp((int)MathF.Ceiling((tMaxY + narrowBand - minY) * invVoxel), 0, sizeY - 1);

                int pOff = t * 4;
                float pnx = triPlane[pOff], pny = triPlane[pOff + 1], pnz = triPlane[pOff + 2], pd = triPlane[pOff + 3];
                float zPlaneTerm = pnz * wz + pd;

                int i0 = indices[t * 3] * 3, i1 = indices[t * 3 + 1] * 3, i2 = indices[t * 3 + 2] * 3;
                float ax = positions[i0], ay = positions[i0 + 1], az = positions[i0 + 2];
                float bx = positions[i1], by = positions[i1 + 1], bz = positions[i1 + 2];
                float cx = positions[i2], cy = positions[i2 + 1], cz = positions[i2 + 2];

                for (int gy = gy0; gy <= gy1; gy++)
                {
                    float wy = minY + gy * voxelSize;
                    float dyBox = wy < tMinY ? tMinY - wy : (wy > tMaxY ? wy - tMaxY : 0f);
                    float dyzBoxSq = dzBoxSq + dyBox * dyBox;
                    if (dyzBoxSq >= maxDistSq) continue;

                    float yzPlaneTerm = pny * wy + zPlaneTerm;
                    int rowBase = zBase + gy * sizeX;

                    for (int gx = gx0; gx <= gx1; gx++)
                    {
                        int idx = rowBase + gx;
                        float curBest = distSq[idx];
                        if (dyzBoxSq >= curBest) continue;

                        float wx = minX + gx * voxelSize;
                        float dxBox = wx < tMinX ? tMinX - wx : (wx > tMaxX ? wx - tMaxX : 0f);
                        if (dyzBoxSq + dxBox * dxBox >= curBest) continue;

                        float pDist = pnx * wx + yzPlaneTerm;
                        if (pDist * pDist >= curBest) continue;

                        float d2 = PointTriangleDistSq(wx, wy, wz, ax, ay, az, bx, by, bz, cx, cy, cz);
                        if (d2 < curBest) distSq[idx] = d2;
                    }
                }
            }
        });

        // Pass 3: Convert narrow-band distSq -> dist and run 26-connected 3D fast sweep (forward + backward)
        // so voxels outside the exact 0.55m band obtain smooth monotonic Euclidean distances up to maxDist.
        float[] dist = new float[total];
        for (int i = 0; i < dist.Length; i++)
            dist[i] = MathF.Sqrt(distSq[i]);

        float step1 = voxelSize;
        float step2 = voxelSize * 1.41421356f;
        float step3 = voxelSize * 1.73205081f;
        int strideY = sizeX;
        int strideZ = sizeX * sizeY;

        // Forward sweep (13 backward half-space neighbors)
        for (int z = 0; z < sizeZ; z++)
        {
            for (int y = 0; y < sizeY; y++)
            {
                int row = z * strideZ + y * strideY;
                for (int x = 0; x < sizeX; x++)
                {
                    int idx = row + x;
                    float best = dist[idx];
                    if (x > 0) best = MathF.Min(best, dist[idx - 1] + step1);
                    if (y > 0)
                    {
                        int ym = idx - strideY;
                        best = MathF.Min(best, dist[ym] + step1);
                        if (x > 0) best = MathF.Min(best, dist[ym - 1] + step2);
                        if (x + 1 < sizeX) best = MathF.Min(best, dist[ym + 1] + step2);
                    }
                    if (z > 0)
                    {
                        int zm = idx - strideZ;
                        best = MathF.Min(best, dist[zm] + step1);
                        if (x > 0) best = MathF.Min(best, dist[zm - 1] + step2);
                        if (x + 1 < sizeX) best = MathF.Min(best, dist[zm + 1] + step2);
                        if (y > 0)
                        {
                            int zym = zm - strideY;
                            best = MathF.Min(best, dist[zym] + step2);
                            if (x > 0) best = MathF.Min(best, dist[zym - 1] + step3);
                            if (x + 1 < sizeX) best = MathF.Min(best, dist[zym + 1] + step3);
                        }
                        if (y + 1 < sizeY)
                        {
                            int zyp = zm + strideY;
                            best = MathF.Min(best, dist[zyp] + step2);
                            if (x > 0) best = MathF.Min(best, dist[zyp - 1] + step3);
                            if (x + 1 < sizeX) best = MathF.Min(best, dist[zyp + 1] + step3);
                        }
                    }
                    dist[idx] = best;
                }
            }
        }

        // Backward sweep (13 forward half-space neighbors)
        for (int z = sizeZ - 1; z >= 0; z--)
        {
            for (int y = sizeY - 1; y >= 0; y--)
            {
                int row = z * strideZ + y * strideY;
                for (int x = sizeX - 1; x >= 0; x--)
                {
                    int idx = row + x;
                    float best = dist[idx];
                    if (x + 1 < sizeX) best = MathF.Min(best, dist[idx + 1] + step1);
                    if (y + 1 < sizeY)
                    {
                        int yp = idx + strideY;
                        best = MathF.Min(best, dist[yp] + step1);
                        if (x > 0) best = MathF.Min(best, dist[yp - 1] + step2);
                        if (x + 1 < sizeX) best = MathF.Min(best, dist[yp + 1] + step2);
                    }
                    if (z + 1 < sizeZ)
                    {
                        int zp = idx + strideZ;
                        best = MathF.Min(best, dist[zp] + step1);
                        if (x > 0) best = MathF.Min(best, dist[zp - 1] + step2);
                        if (x + 1 < sizeX) best = MathF.Min(best, dist[zp + 1] + step2);
                        if (y > 0)
                        {
                            int zym = zp - strideY;
                            best = MathF.Min(best, dist[zym] + step2);
                            if (x > 0) best = MathF.Min(best, dist[zym - 1] + step3);
                            if (x + 1 < sizeX) best = MathF.Min(best, dist[zym + 1] + step3);
                        }
                        if (y + 1 < sizeY)
                        {
                            int zyp = zp + strideY;
                            best = MathF.Min(best, dist[zyp] + step2);
                            if (x > 0) best = MathF.Min(best, dist[zyp - 1] + step3);
                            if (x + 1 < sizeX) best = MathF.Min(best, dist[zyp + 1] + step3);
                        }
                    }
                    dist[idx] = best;
                }
            }
        }

        // Pass 4: Apply vertical ray-parity inside/outside sign
        float[] sdf = new float[total];
        Parallel.For(0, sizeZ, gz =>
        {
            int colRow = gz * sizeX;
            int zBase = gz * strideZ;
            for (int gx = 0; gx < sizeX; gx++)
            {
                List<float>? hits = colHits[colRow + gx];
                if (hits == null || hits.Count == 0)
                {
                    for (int gy = 0; gy < sizeY; gy++)
                    {
                        int idx = zBase + gy * strideY + gx;
                        sdf[idx] = dist[idx];
                    }
                    continue;
                }

                for (int gy = 0; gy < sizeY; gy++)
                {
                    float wy = minY + gy * voxelSize;
                    int aboveCount = 0;
                    for (int h = 0; h < hits.Count; h++)
                        if (hits[h] > wy) aboveCount++;
                    int idx = zBase + gy * strideY + gx;
                    sdf[idx] = (aboveCount & 1) == 1 ? -dist[idx] : dist[idx];
                }
            }
        });

        return new CaveVoxelVolume(voxelSize, minX, minY, minZ, sizeX, sizeY, sizeZ, ceilingY, sdf);
    }

    private static float PointTriangleDistSq(
        float px, float py, float pz,
        float ax, float ay, float az,
        float bx, float by, float bz,
        float cx, float cy, float cz)
    {
        // Ericson "Real-Time Collision Detection" ClosestPtPointTriangle
        float abx = bx - ax, aby = by - ay, abz = bz - az;
        float acx = cx - ax, acy = cy - ay, acz = cz - az;
        float apx = px - ax, apy = py - ay, apz = pz - az;

        float d1 = abx * apx + aby * apy + abz * apz;
        float d2 = acx * apx + acy * apy + acz * apz;
        if (d1 <= 0f && d2 <= 0f) return apx * apx + apy * apy + apz * apz;

        float bpx = px - bx, bpy = py - by, bpz = pz - bz;
        float d3 = abx * bpx + aby * bpy + abz * bpz;
        float d4 = acx * bpx + acy * bpy + acz * bpz;
        if (d3 >= 0f && d4 <= d3) return bpx * bpx + bpy * bpy + bpz * bpz;

        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
        {
            float v = d1 / (d1 - d3);
            float qx = ax + v * abx - px, qy = ay + v * aby - py, qz = az + v * abz - pz;
            return qx * qx + qy * qy + qz * qz;
        }

        float cpx = px - cx, cpy = py - cy, cpz = pz - cz;
        float d5 = abx * cpx + aby * cpy + abz * cpz;
        float d6 = acx * cpx + acy * cpy + acz * cpz;
        if (d6 >= 0f && d5 <= d6) return cpx * cpx + cpy * cpy + cpz * cpz;

        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
        {
            float w = d2 / (d2 - d6);
            float qx = ax + w * acx - px, qy = ay + w * acy - py, qz = az + w * acz - pz;
            return qx * qx + qy * qy + qz * qz;
        }

        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
        {
            float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            float qx = bx + w * (cx - bx) - px, qy = by + w * (cy - by) - py, qz = bz + w * (cz - bz) - pz;
            return qx * qx + qy * qy + qz * qz;
        }

        float denom = 1f / (va + vb + vc);
        float vf = vb * denom;
        float wf = vc * denom;
        float fx = ax + abx * vf + acx * wf - px;
        float fy = ay + aby * vf + acy * wf - py;
        float fz = az + abz * vf + acz * wf - pz;
        return fx * fx + fy * fy + fz * fz;
    }

    /// <summary>Serializes the volume into compact ZLib-compressed <c>FVOX</c> v1 bytes (millimeter int16 precision).</summary>
    public byte[] ToBytes()
    {
        byte[] rawPayload = new byte[Sdf.Length * 2];
        Span<byte> rawSpan = rawPayload;
        for (int i = 0; i < Sdf.Length; i++)
        {
            short q = (short)Math.Clamp((int)MathF.Round(Sdf[i] * 1000f), -32767, 32767);
            BinaryPrimitives.WriteInt16LittleEndian(rawSpan.Slice(i * 2, 2), q);
        }

        byte[] compressed;
        using (var ms = new MemoryStream())
        {
            using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(rawPayload, 0, rawPayload.Length);
            compressed = ms.ToArray();
        }

        const int headerSize = 44;
        byte[] outBytes = new byte[headerSize + compressed.Length];
        Span<byte> h = outBytes;
        Magic.CopyTo(h);
        int o = 4;
        BinaryPrimitives.WriteInt32LittleEndian(h.Slice(o, 4), FormatVersion); o += 4;
        BinaryPrimitives.WriteSingleLittleEndian(h.Slice(o, 4), VoxelSize); o += 4;
        BinaryPrimitives.WriteSingleLittleEndian(h.Slice(o, 4), MinX); o += 4;
        BinaryPrimitives.WriteSingleLittleEndian(h.Slice(o, 4), MinY); o += 4;
        BinaryPrimitives.WriteSingleLittleEndian(h.Slice(o, 4), MinZ); o += 4;
        BinaryPrimitives.WriteInt32LittleEndian(h.Slice(o, 4), SizeX); o += 4;
        BinaryPrimitives.WriteInt32LittleEndian(h.Slice(o, 4), SizeY); o += 4;
        BinaryPrimitives.WriteInt32LittleEndian(h.Slice(o, 4), SizeZ); o += 4;
        BinaryPrimitives.WriteSingleLittleEndian(h.Slice(o, 4), CeilingY); o += 4;
        BinaryPrimitives.WriteInt32LittleEndian(h.Slice(o, 4), rawPayload.Length); o += 4;
        Buffer.BlockCopy(compressed, 0, outBytes, headerSize, compressed.Length);
        return outBytes;
    }

    public static CaveVoxelVolume FromBytes(ReadOnlySpan<byte> bytes)
    {
        const int headerSize = 44;
        if (bytes.Length < headerSize)
            throw new InvalidDataException("FVOX file is truncated.");
        if (!bytes.Slice(0, 4).SequenceEqual(Magic))
            throw new InvalidDataException("Invalid FVOX magic header.");

        int o = 4;
        int version = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(o, 4)); o += 4;
        if (version != FormatVersion)
            throw new InvalidDataException($"Unsupported FVOX version {version}.");
        float voxelSize = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(o, 4)); o += 4;
        float minX = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(o, 4)); o += 4;
        float minY = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(o, 4)); o += 4;
        float minZ = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(o, 4)); o += 4;
        int sizeX = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(o, 4)); o += 4;
        int sizeY = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(o, 4)); o += 4;
        int sizeZ = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(o, 4)); o += 4;
        float ceilingY = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(o, 4)); o += 4;
        int uncompressedLen = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(o, 4)); o += 4;

        long expectedSamples = (long)sizeX * sizeY * sizeZ;
        if (sizeX < 3 || sizeY < 3 || sizeZ < 3 || expectedSamples > MaxTotalVoxels || uncompressedLen != expectedSamples * 2)
            throw new InvalidDataException("Invalid FVOX dimensions or payload size.");

        byte[] raw = new byte[uncompressedLen];
        using (var src = new MemoryStream(bytes.Slice(headerSize).ToArray()))
        using (var zlib = new ZLibStream(src, CompressionMode.Decompress))
        {
            int readTotal = 0;
            while (readTotal < raw.Length)
            {
                int n = zlib.Read(raw, readTotal, raw.Length - readTotal);
                if (n <= 0) throw new InvalidDataException("FVOX ZLib payload ended prematurely.");
                readTotal += n;
            }
        }

        float[] sdf = new float[expectedSamples];
        ReadOnlySpan<byte> rawSpan = raw;
        for (int i = 0; i < sdf.Length; i++)
            sdf[i] = BinaryPrimitives.ReadInt16LittleEndian(rawSpan.Slice(i * 2, 2)) * 0.001f;

        return new CaveVoxelVolume(voxelSize, minX, minY, minZ, sizeX, sizeY, sizeZ, ceilingY, sdf);
    }

    public void Save(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, ToBytes());
    }

    public static CaveVoxelVolume? TryLoad(string path)
    {
        if (!File.Exists(path)) return null;
        return FromBytes(File.ReadAllBytes(path));
    }
}
