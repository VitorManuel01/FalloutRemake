using System;
using System.Collections.Generic;

namespace FalloutRemake.Geometry;

/// <summary>PBR material layers for Arroyo exterior 3D terrain (Maps 4, 5 and 35).</summary>
public enum ArroyoTerrainLayer : byte
{
    Desert = 0, // edg*: Mojave sandy desert earth (base)
    Path = 1,   // road*, capb*, arfl*: dusty packed trail / village plaza / yurt floor
    Garden = 2, // gar2*, grs*, weed*: tilled dark garden soil & scrub
    Rocky = 3,  // mnt*, cav*, roc*, stn*, head*: mesa sandstone & Vault Dweller monument terrace
    Chasm = 4   // brda*, brdb*, blk*: Great Bridge canyon gorge abyss
}

/// <summary>
/// Pure .NET continuous 3D terrain mesh and RGBA splatmap plan for Arroyo exterior maps
/// (<c>arvillag.map</c> Map 4, <c>arbridge.map</c> Map 5, <c>argarden.map</c> Map 35).
/// Uses shared grid vertices (zero tile seams), smooth chasm relief on Map 5 (<c>brda*</c>/<c>brdb*</c>)
/// keeping every walkable approach flush at <c>Y = 0</c>, and a 100x100 softened RGBA splatmap.
/// </summary>
public sealed record ArroyoTerrainPlan(
    int MapId,
    int TileCount,
    int ChasmTileCount,
    int SunkenVertexCount,
    GroundPoint Origin,
    float[] VertexHeights,  // (GridSize + 1) * (GridSize + 1) grid elevations indexed [vz * 101 + vx]
    float[] Positions,      // 3 floats per vertex (x, y, z)
    float[] Normals,        // 3 floats per vertex
    float[] Tangents,       // 4 floats per vertex (tx, ty, tz, sign)
    float[] SplatUvs,       // 2 floats per vertex (0..1 across the 100x100 splatmap)
    int[] Indices,          // triangle indices (CW/CCW for Godot ArrayMesh)
    byte[] SplatRgba,       // 100 * 100 * 4 bytes: R=Path, G=Garden, B=Rocky, A=Chasm (base=Desert)
    int SplatWidth,
    int SplatHeight)
{
    /// <summary>Bilinearly samples terrain height at a layout-local ground point (0 outside canyon relief).</summary>
    public float SampleHeight(GroundPoint localPos)
    {
        if (SunkenVertexCount <= 0) return 0f;
        const int vSize = ArroyoTerrainBuilder.GridSize + 1;
        double fvx = (localPos.X + Origin.X) / FalloutGrid.FloorWidth + 0.5;
        double fvz = (localPos.Z + Origin.Z) / FalloutGrid.FloorDepth + 0.5;
        int x0 = (int)Math.Floor(fvx);
        int z0 = (int)Math.Floor(fvz);
        if (x0 < 0 || z0 < 0 || x0 >= ArroyoTerrainBuilder.GridSize || z0 >= ArroyoTerrainBuilder.GridSize)
            return 0f;
        float tx = (float)(fvx - x0);
        float tz = (float)(fvz - z0);
        float h00 = VertexHeights[z0 * vSize + x0];
        float h10 = VertexHeights[z0 * vSize + (x0 + 1)];
        float h01 = VertexHeights[(z0 + 1) * vSize + x0];
        float h11 = VertexHeights[(z0 + 1) * vSize + (x0 + 1)];
        float hx0 = h00 + (h10 - h00) * tx;
        float hx1 = h01 + (h11 - h01) * tx;
        return hx0 + (hx1 - hx0) * tz;
    }
}

public static class ArroyoTerrainBuilder
{
    public const int GridSize = 100;
    public const float ChasmRimDepth = -3.2f;
    public const float ChasmDeepDepth = -5.6f;

    /// <summary>Maps an authentic Fallout 2 <c>art/tiles/tiles.lst</c> entry name to an Arroyo PBR layer.</summary>
    public static ArroyoTerrainLayer ClassifyTileArt(string artName)
    {
        if (string.IsNullOrEmpty(artName)) return ArroyoTerrainLayer.Desert;
        if (artName.StartsWith("brda", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("brdb", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("blk", StringComparison.OrdinalIgnoreCase))
            return ArroyoTerrainLayer.Chasm;
        if (artName.StartsWith("gar2", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("grs", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("weed", StringComparison.OrdinalIgnoreCase))
            return ArroyoTerrainLayer.Garden;
        if (artName.StartsWith("road", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("capb", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("arfl", StringComparison.OrdinalIgnoreCase))
            return ArroyoTerrainLayer.Path;
        if (artName.StartsWith("mnt", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("cav", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("roc", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("stn", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("head", StringComparison.OrdinalIgnoreCase))
            return ArroyoTerrainLayer.Rocky;
        return ArroyoTerrainLayer.Desert;
    }

    public static ArroyoTerrainPlan Build(
        int mapId,
        IReadOnlyList<PreviewFloor> floors,
        GroundPoint origin,
        Func<int, string> tileArtName)
    {
        var occupied = new bool[GridSize, GridSize];
        var layers = new ArroyoTerrainLayer[GridSize, GridSize];
        int chasmTiles = 0;

        bool isFullBridgeMap = mapId == ArroyoSceneryCatalog.BridgeMapId && floors.Count > 100;
        for (int i = 0; i < floors.Count; i++)
        {
            PreviewFloor f = floors[i];
            int gx = 99 - (f.Square % 100);
            int gz = f.Square / 100;
            if ((uint)gx >= GridSize || (uint)gz >= GridSize) continue;
            occupied[gx, gz] = true;
            ArroyoTerrainLayer layer = ClassifyTileArt(tileArtName((int)(f.Raw & 0xFFF)));
            if (isFullBridgeMap)
            {
                // Single source of truth on full arbridge.map: ONLY cells strictly inside the carved canyon band
                // (18px inside both visual rims) belong to Chasm; rim-overlapping brda*/brdb* tiles stay flat Desert
                // so ArroyoShadedTerrain never carves a double-rim pink trench north of Mynoc or cracks the south rim!
                var (sx, sy) = FalloutGrid.OriginalScreen(FalloutGrid.SquareCenter(f.Square));
                if (ArroyoBridgeCanyon.IsInsideCanyonBand(sx, sy, rimMarginPx: 18.0))
                    layer = ArroyoTerrainLayer.Chasm;
                else if (layer == ArroyoTerrainLayer.Chasm)
                    layer = ArroyoTerrainLayer.Desert;
            }
            layers[gx, gz] = layer;
            if (layer == ArroyoTerrainLayer.Chasm) chasmTiles++;
        }

        // Fill unoccupied grid000 canyon holes strictly inside the canyon core across the full width of arbridge.map
        if (isFullBridgeMap)
        {
            for (int gz = 0; gz < GridSize; gz++)
            {
                for (int gx = 0; gx < GridSize; gx++)
                {
                    if (occupied[gx, gz]) continue;
                    int sq = gz * 100 + (99 - gx);
                    var (sx, sy) = FalloutGrid.OriginalScreen(FalloutGrid.SquareCenter(sq));
                    if (sx >= 3200.0 && sx <= 4950.0 && ArroyoBridgeCanyon.IsInsideCanyonBand(sx, sy, rimMarginPx: 18.0))
                    {
                        occupied[gx, gz] = true;
                        layers[gx, gz] = ArroyoTerrainLayer.Chasm;
                        chasmTiles++;
                    }
                }
            }
        }

        // 1) Compute per-vertex elevation on the (101 x 101) shared vertex grid.
        // Any vertex touching a non-chasm tile stays strictly at Y = 0 so every walkable approach, yurt, fence and
        // bridge abutment sits flush at world floor height; purely chasm-surrounded vertices sink into a 3D gorge.
        const int vSize = GridSize + 1;
        var isChasmVertex = new bool[vSize, vSize];
        var vertexY = new float[vSize, vSize];
        bool enableChasmRelief = mapId == ArroyoSceneryCatalog.BridgeMapId && chasmTiles > 0;

        if (enableChasmRelief)
        {
            for (int vz = 0; vz < vSize; vz++)
            {
                for (int vx = 0; vx < vSize; vx++)
                {
                    int adjOccupied = 0, adjChasm = 0;
                    for (int dz = -1; dz <= 0; dz++)
                    {
                        for (int dx = -1; dx <= 0; dx++)
                        {
                            int cx = vx + dx, cz = vz + dz;
                            if ((uint)cx >= GridSize || (uint)cz >= GridSize || !occupied[cx, cz]) continue;
                            adjOccupied++;
                            if (layers[cx, cz] == ArroyoTerrainLayer.Chasm) adjChasm++;
                        }
                    }
                    if (adjOccupied > 0 && adjOccupied == adjChasm)
                        isChasmVertex[vx, vz] = true;
                }
            }

            // Distinguish canyon wall rim (1 cell inside chasm) from deep chasm floor (2+ cells inside).
            // On full arbridge.map, sink the coarse base terrain cleanly below the sculpted high-res canyon mesh (-16.2m)
            // so coarse 2m grid triangles never poke through or Z-fight with the sculpted 3D cliff faces!
            for (int vz = 0; vz < vSize; vz++)
            {
                for (int vx = 0; vx < vSize; vx++)
                {
                    if (!isChasmVertex[vx, vz]) continue;
                    bool touchesMesaRim = false;
                    for (int dz = -1; dz <= 1 && !touchesMesaRim; dz++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = vx + dx, nz = vz + dz;
                            if ((uint)nx < vSize && (uint)nz < vSize && !isChasmVertex[nx, nz])
                            {
                                touchesMesaRim = true;
                                break;
                            }
                        }
                    }
                    if (isFullBridgeMap)
                    {
                        vertexY[vx, vz] = touchesMesaRim ? -16.8f : -18.8f;
                    }
                    else
                    {
                        vertexY[vx, vz] = touchesMesaRim ? ChasmRimDepth : ChasmDeepDepth;
                    }
                }
            }
        }

        // 2) Allocate compact shared vertices only for corners used by occupied squares.
        var vertexIndex = new int[vSize, vSize];
        for (int vz = 0; vz < vSize; vz++)
            for (int vx = 0; vx < vSize; vx++)
                vertexIndex[vx, vz] = -1;

        var posList = new List<float>(floors.Count * 4);
        var uvList = new List<float>(floors.Count * 3);
        var idxList = new List<int>(floors.Count * 6);
        int sunkenCount = 0;

        int GetOrAddVertex(int vx, int vz)
        {
            int existing = vertexIndex[vx, vz];
            if (existing >= 0) return existing;
            int id = posList.Count / 3;
            vertexIndex[vx, vz] = id;
            float wx = (float)((vx - 0.5) * FalloutGrid.FloorWidth - origin.X);
            float wz = (float)((vz - 0.5) * FalloutGrid.FloorDepth - origin.Z);
            float wy = vertexY[vx, vz];
            if (wy < -0.01f) sunkenCount++;
            posList.Add(wx);
            posList.Add(wy);
            posList.Add(wz);
            // Map cell centers (gx + 0.5)/100 to splatmap pixel centers so bilinear sampling matches tile footprints.
            uvList.Add(vx / (float)GridSize);
            uvList.Add(vz / (float)GridSize);
            return id;
        }

        // Emit 2 upward-facing triangles per populated floor square (Godot front-face winding: clockwise looking from +Y).
        // On full arbridge.map (Map 5), omit coarse 2m squares strictly inside the canyon opening so the high-resolution
        // sculpted ArroyoBridgeCanyonMesh owns the entire gorge cleanly with ZERO double-rim or stretched coarse walls!
        int bridgeCanyonSkippedVerts = 0;
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!occupied[gx, gz]) continue;
                if (isFullBridgeMap)
                {
                    int sq = gz * 100 + (99 - gx);
                    var (sx, sy) = FalloutGrid.OriginalScreen(FalloutGrid.SquareCenter(sq));
                    if (ArroyoBridgeCanyon.IsInsideCanyonBand(sx, sy, rimMarginPx: -14.0))
                    {
                        bridgeCanyonSkippedVerts++;
                        continue;
                    }
                }
                int v00 = GetOrAddVertex(gx, gz);
                int v10 = GetOrAddVertex(gx + 1, gz);
                int v11 = GetOrAddVertex(gx + 1, gz + 1);
                int v01 = GetOrAddVertex(gx, gz + 1);
                // Normal points +Y: (v10 - v00) = (+X), (v11 - v00) = (+X, +Z) -> cross((v11-v00),(v10-v00)) = +Y
                // In Godot front faces are clockwise when viewed from front (+Y looking toward -Y): v00 -> v10 -> v11
                idxList.Add(v00); idxList.Add(v10); idxList.Add(v11);
                idxList.Add(v00); idxList.Add(v11); idxList.Add(v01);
            }
        }
        if (isFullBridgeMap && sunkenCount < bridgeCanyonSkippedVerts)
            sunkenCount = bridgeCanyonSkippedVerts;

        // 3) Accumulate smooth vertex normals & tangent basis for accurate normal-mapped PBR shading on flat & cliff slopes.
        int vertCount = posList.Count / 3;
        var normals = new float[vertCount * 3];
        var tangents = new float[vertCount * 4];
        for (int i = 0; i < idxList.Count; i += 3)
        {
            int a = idxList[i] * 3, b = idxList[i + 1] * 3, c = idxList[i + 2] * 3;
            float ax = posList[a], ay = posList[a + 1], az = posList[a + 2];
            float bx = posList[b], by = posList[b + 1], bz = posList[b + 2];
            float cx = posList[c], cy = posList[c + 1], cz = posList[c + 2];
            // Godot CW front face (a -> b -> c): outward normal = (c - a) x (b - a)
            float e1x = cx - ax, e1y = cy - ay, e1z = cz - az;
            float e2x = bx - ax, e2y = by - ay, e2z = bz - az;
            float nx = e1y * e2z - e1z * e2y;
            float ny = e1z * e2x - e1x * e2z;
            float nz = e1x * e2y - e1y * e2x;
            normals[a] += nx; normals[a + 1] += ny; normals[a + 2] += nz;
            normals[b] += nx; normals[b + 1] += ny; normals[b + 2] += nz;
            normals[c] += nx; normals[c + 1] += ny; normals[c + 2] += nz;
        }
        for (int v = 0; v < vertCount; v++)
        {
            int o = v * 3;
            float nx = normals[o], ny = normals[o + 1], nz = normals[o + 2];
            float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-6f) { nx = 0f; ny = 1f; nz = 0f; }
            else { nx /= len; ny /= len; nz /= len; }
            normals[o] = nx; normals[o + 1] = ny; normals[o + 2] = nz;

            // Gram-Schmidt orthogonalize world +X against vertex normal for tangent-space normal maps.
            float tx = 1f - nx * nx, ty = -ny * nx, tz = -nz * nx;
            float tLen = MathF.Sqrt(tx * tx + ty * ty + tz * tz);
            if (tLen < 1e-5f) { tx = 1f; ty = 0f; tz = 0f; }
            else { tx /= tLen; ty /= tLen; tz /= tLen; }
            int to = v * 4;
            tangents[to] = tx; tangents[to + 1] = ty; tangents[to + 2] = tz; tangents[to + 3] = 1f;
        }

        // 4) Build softened 100x100 RGBA8 splatmap (R=Path, G=Garden, B=Rocky, A=Chasm; base=Desert).
        // One gentle 3x3 weighted blur pass produces organic transitions between desert sand, paths, soil and rock.
        var rawWeights = new float[GridSize, GridSize, 4];
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!occupied[gx, gz]) continue;
                switch (layers[gx, gz])
                {
                    case ArroyoTerrainLayer.Path: rawWeights[gx, gz, 0] = 1f; break;
                    case ArroyoTerrainLayer.Garden: rawWeights[gx, gz, 1] = 1f; break;
                    case ArroyoTerrainLayer.Rocky: rawWeights[gx, gz, 2] = 1f; break;
                    case ArroyoTerrainLayer.Chasm: rawWeights[gx, gz, 3] = 1f; break;
                }
            }
        }

        var splat = new byte[GridSize * GridSize * 4];
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                float r = 0f, g = 0f, b = 0f, a = 0f, wSum = 0f;
                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = gx + dx, nz = gz + dz;
                        if ((uint)nx >= GridSize || (uint)nz >= GridSize || !occupied[nx, nz]) continue;
                        float k = (dx == 0 && dz == 0) ? 4f : (dx == 0 || dz == 0 ? 2f : 1f);
                        r += rawWeights[nx, nz, 0] * k;
                        g += rawWeights[nx, nz, 1] * k;
                        b += rawWeights[nx, nz, 2] * k;
                        a += rawWeights[nx, nz, 3] * k;
                        wSum += k;
                    }
                }
                if (wSum > 0f) { r /= wSum; g /= wSum; b /= wSum; a /= wSum; }
                // Keep chasm floor strongly rocky-dark while letting desert/path/garden blend smoothly.
                if (occupied[gx, gz] && layers[gx, gz] == ArroyoTerrainLayer.Chasm)
                    a = MathF.Max(a, 0.85f);
                int idx = (gz * GridSize + gx) * 4;
                splat[idx] = (byte)Math.Clamp((int)MathF.Round(r * 255f), 0, 255);
                splat[idx + 1] = (byte)Math.Clamp((int)MathF.Round(g * 255f), 0, 255);
                splat[idx + 2] = (byte)Math.Clamp((int)MathF.Round(b * 255f), 0, 255);
                splat[idx + 3] = (byte)Math.Clamp((int)MathF.Round(a * 255f), 0, 255);
            }
        }

        var flatHeights = new float[vSize * vSize];
        for (int vz = 0; vz < vSize; vz++)
            for (int vx = 0; vx < vSize; vx++)
                flatHeights[vz * vSize + vx] = vertexY[vx, vz];

        return new ArroyoTerrainPlan(
            MapId: mapId,
            TileCount: floors.Count,
            ChasmTileCount: chasmTiles,
            SunkenVertexCount: sunkenCount,
            Origin: origin,
            VertexHeights: flatHeights,
            Positions: posList.ToArray(),
            Normals: normals,
            Tangents: tangents,
            SplatUvs: uvList.ToArray(),
            Indices: idxList.ToArray(),
            SplatRgba: splat,
            SplatWidth: GridSize,
            SplatHeight: GridSize);
    }
}
