using System;
using System.Collections.Generic;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

/// <summary>PBR material layers for Klamath Downtown (Map 9) continuous 3D ground.</summary>
public enum KlamathTerrainLayer : byte
{
    Dirt = 0,         // edg*, edgs*, epagh*: dry Oregon frontier dirt/earth (base)
    Asphalt = 1,      // road*: cracked weathered pre-war street asphalt (R)
    Sidewalk = 2,     // curb*, rndcrn*, cmt*: pre-war concrete sidewalk slabs & curbs (G)
    Garden = 3,       // gar*: tilled dark garden & cornfield soil (B)
    WoodInterior = 4  // tp*, carpt*: dark interior wood plank floors (A)
}

/// <summary>Architectural roof type inferred from Fallout 2 roof tile art prefixes.</summary>
public enum KlamathRoofStyle : byte
{
    FlatWoodMetal = 0,  // grof*: Buckner House, Golden Gecko, Bathhouse flat roofs
    FlatTar = 1,        // enfl*, rofgy*: Dunton's Shop, SW flat concrete/tar roofs
    CorrugatedShack = 2,// plk*, jrt*, ruf*: Dunton's Slaughterhouse, Vic's Shack, Outhouses
    RuinedRoof = 3      // tp*, fom*: Blades Razors building & ruined SE/NW buildings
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
    GroundPoint Center)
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
/// Pure .NET continuous 3D terrain mesh, 5-layer RGBA splatmap, and per-building roof cluster plan
/// for Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9).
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
    KlamathRoofCluster[] RoofClusters);

public static class KlamathTerrainBuilder
{
    public const int GridSize = 100;

    public static KlamathTerrainLayer ClassifyFloorArt(string artName)
    {
        if (string.IsNullOrEmpty(artName)) return KlamathTerrainLayer.Dirt;
        if (artName.StartsWith("road", StringComparison.OrdinalIgnoreCase))
            return KlamathTerrainLayer.Asphalt;
        if (artName.StartsWith("curb", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("rndcrn", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("cmt", StringComparison.OrdinalIgnoreCase))
            return KlamathTerrainLayer.Sidewalk;
        if (artName.StartsWith("gar", StringComparison.OrdinalIgnoreCase))
            return KlamathTerrainLayer.Garden;
        if (artName.StartsWith("tp", StringComparison.OrdinalIgnoreCase)
            || artName.StartsWith("capb", StringComparison.OrdinalIgnoreCase))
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
        string s = artName.Trim().ToLowerInvariant();
        if (s.EndsWith(".frm", StringComparison.Ordinal)) s = s[..^4];
        if (s.StartsWith("fom", StringComparison.Ordinal)
            || s.StartsWith("reserved", StringComparison.Ordinal)
            || s.StartsWith("road", StringComparison.Ordinal)
            || s.StartsWith("jrt", StringComparison.Ordinal))
            return true;
        if (s is "plk5000" or "plk6000" or "plk7000" or "ruf3000" or "ruf3001" or "ruf4000")
            return true;
        if (s.StartsWith("tp", StringComparison.Ordinal))
        {
            int num = 0;
            for (int i = 2; i < s.Length && char.IsDigit(s[i]); i++)
                num = num * 10 + (s[i] - '0');
            if (num > 0 && (num <= 76 || num is 84 or 92 or 100 or 108 or 116 or 118 or 126 or 141 or 143 or 144))
                return true;
        }
        return false;
    }

    public static KlamathRoofStyle ClassifyRoofArt(string artName)
    {
        if (string.IsNullOrEmpty(artName)) return KlamathRoofStyle.FlatWoodMetal;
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

    public static KlamathTerrainPlan Build(
        int mapId,
        MapLayer? layer,
        IReadOnlyList<PreviewFloor> floors,
        GroundPoint origin,
        Func<int, string> tileArtName)
    {
        var occupied = new bool[GridSize, GridSize];
        var floorLayers = new KlamathTerrainLayer[GridSize, GridSize];

        for (int i = 0; i < floors.Count; i++)
        {
            PreviewFloor f = floors[i];
            int gx = 99 - (f.Square % 100);
            int gz = f.Square / 100;
            if ((uint)gx >= GridSize || (uint)gz >= GridSize) continue;
            occupied[gx, gz] = true;
            floorLayers[gx, gz] = ClassifyFloorArt(tileArtName((int)(f.Raw & 0xFFF)));
        }

        // Build softened 100x100 RGBA splatmap: R=Asphalt, G=Sidewalk, B=Garden, A=WoodInterior (base=Dirt)
        var raw = new float[GridSize * GridSize * 4];
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!occupied[gx, gz]) continue;
                int baseIdx = (gz * GridSize + gx) * 4;
                switch (floorLayers[gx, gz])
                {
                    case KlamathTerrainLayer.Asphalt: raw[baseIdx + 0] = 1f; break;
                    case KlamathTerrainLayer.Sidewalk: raw[baseIdx + 1] = 1f; break;
                    case KlamathTerrainLayer.Garden: raw[baseIdx + 2] = 1f; break;
                    case KlamathTerrainLayer.WoodInterior: raw[baseIdx + 3] = 1f; break;
                }
            }
        }

        // Crisp blur for urban architecture: keep sidewalks & interior wood sharp (center weight 0.72),
        // soften dirt-to-asphalt / dirt-to-garden transitions organically.
        var splat = new byte[GridSize * GridSize * 4];
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                int dst = (gz * GridSize + gx) * 4;
                KlamathTerrainLayer centerLayer = floorLayers[gx, gz];
                bool keepCrisp = centerLayer is KlamathTerrainLayer.WoodInterior or KlamathTerrainLayer.Sidewalk;
                float cWeight = keepCrisp ? 0.84f : 0.62f;
                float nWeight = (1f - cWeight) * 0.25f;

                for (int ch = 0; ch < 4; ch++)
                {
                    float sum = raw[dst + ch] * cWeight;
                    float wSum = cWeight;
                    void AddN(int nx, int nz)
                    {
                        if ((uint)nx >= GridSize || (uint)nz >= GridSize || !occupied[nx, nz]) return;
                        sum += raw[(nz * GridSize + nx) * 4 + ch] * nWeight;
                        wSum += nWeight;
                    }
                    AddN(gx - 1, gz); AddN(gx + 1, gz); AddN(gx, gz - 1); AddN(gx, gz + 1);
                    float v = wSum > 0f ? sum / wSum : 0f;
                    splat[dst + ch] = (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
                }
            }
        }

        // Shared-vertex flat mesh over all occupied squares (zero seams)
        const int vSize = GridSize + 1;
        var vertMap = new int[vSize * vSize];
        Array.Fill(vertMap, -1);
        var positions = new List<float>(floors.Count * 6);
        var normals = new List<float>(floors.Count * 6);
        var tangents = new List<float>(floors.Count * 8);
        var uvs = new List<float>(floors.Count * 4);
        var indices = new List<int>(floors.Count * 6);

        int GetVert(int vx, int vz)
        {
            int key = vz * vSize + vx;
            int idx = vertMap[key];
            if (idx >= 0) return idx;
            idx = positions.Count / 3;
            vertMap[key] = idx;
            float wx = (float)((vx - 0.5) * FalloutGrid.FloorWidth - origin.X);
            float wz = (float)((vz - 0.5) * FalloutGrid.FloorDepth - origin.Z);
            positions.Add(wx); positions.Add(0f); positions.Add(wz);
            normals.Add(0f); normals.Add(1f); normals.Add(0f);
            tangents.Add(1f); tangents.Add(0f); tangents.Add(0f); tangents.Add(1f);
            uvs.Add(vx / (float)GridSize); uvs.Add(vz / (float)GridSize);
            return idx;
        }

        int tileCount = 0;
        for (int gz = 0; gz < GridSize; gz++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                if (!occupied[gx, gz]) continue;
                tileCount++;
                int i00 = GetVert(gx, gz);
                int i10 = GetVert(gx + 1, gz);
                int i01 = GetVert(gx, gz + 1);
                int i11 = GetVert(gx + 1, gz + 1);
                indices.Add(i00); indices.Add(i10); indices.Add(i11);
                indices.Add(i00); indices.Add(i11); indices.Add(i01);
            }
        }

        // Extract connected roof tile clusters directly from the MAP roof layer
        var roofClusters = new List<KlamathRoofCluster>();
        int totalRoofTiles = 0;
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
                    int gz = cur / 100;
                    int gx = 99 - (cur % 100);
                    foreach (var (dx, dz) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                    {
                        int nx = gx + dx, nz = gz + dz;
                        if ((uint)nx >= GridSize || (uint)nz >= GridSize) continue;
                        int nsq = nz * 100 + (99 - nx);
                        if (roofArts.ContainsKey(nsq) && visited.Add(nsq))
                            queue.Enqueue(nsq);
                    }
                }

                double minX = double.MaxValue, maxX = double.MinValue;
                double minZ = double.MaxValue, maxZ = double.MinValue;
                var styleCounts = new int[4];
                foreach (int sq in comp)
                {
                    GroundPoint c = FalloutGrid.SquareCenter(sq) - origin;
                    minX = Math.Min(minX, c.X - FalloutGrid.FloorWidth * 0.5);
                    maxX = Math.Max(maxX, c.X + FalloutGrid.FloorWidth * 0.5);
                    minZ = Math.Min(minZ, c.Z - FalloutGrid.FloorDepth * 0.5);
                    maxZ = Math.Max(maxZ, c.Z + FalloutGrid.FloorDepth * 0.5);
                    styleCounts[(int)ClassifyRoofArt(roofArts[sq])]++;
                }

                int bestStyle = 0;
                for (int s = 1; s < styleCounts.Length; s++)
                    if (styleCounts[s] > styleCounts[bestStyle]) bestStyle = s;

                // Prune tiny 1-4 tile orphan floating ruin roof fragments (e.g. lone tp126 hovering over WANTED/NE ruins)
                if ((KlamathRoofStyle)bestStyle == KlamathRoofStyle.RuinedRoof && comp.Count <= 4)
                    continue;

                roofClusters.Add(new KlamathRoofCluster(
                    $"KlaRoof_{clusterIdx++:D2}",
                    (KlamathRoofStyle)bestStyle,
                    comp.ToArray(),
                    new HashSet<int>(comp),
                    minX, maxX, minZ, maxZ,
                    new GroundPoint((minX + maxX) * 0.5, (minZ + maxZ) * 0.5)));
            }
        }

        return new KlamathTerrainPlan(
            mapId,
            tileCount,
            totalRoofTiles,
            origin,
            positions.ToArray(),
            normals.ToArray(),
            tangents.ToArray(),
            uvs.ToArray(),
            indices.ToArray(),
            splat,
            GridSize,
            GridSize,
            roofClusters.ToArray());
    }
}
