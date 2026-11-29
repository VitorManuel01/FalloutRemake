using System;
using System.Collections.Generic;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

/// <summary>Exact world-space bounds of the Dunton / Bugmen corrugated shack derived from <c>klagraz.map</c> roof clusters.</summary>
public sealed record KlamathGrazingShackBounds(
    double MinX,
    double MaxX,
    double MinZ,
    double MaxZ)
{
    public double CenterX => (MinX + MaxX) * 0.5;
    public double CenterZ => (MinZ + MaxZ) * 0.5;

    public bool Contains(GroundPoint p, double margin = 0.0) =>
        p.X >= MinX - margin && p.X <= MaxX + margin && p.Z >= MinZ - margin && p.Z <= MaxZ + margin;
}

/// <summary>
/// Pure .NET high-resolution 3D sculpted terrain plan for Klamath Grazing Area (<c>maps/klagraz.map</c>, Map 14).
/// Builds a continuous 4x4-per-tile sculpted 3D Oregon woodland pasture earth mesh featuring:
/// <list type="bullet">
///   <item>Smooth worn dirt clearings across the North Brahmin pasture, Torr/Dunton NW clearing, SW trail, and East scorpion clearing;</item>
///   <item>Coarse pebble-strewn woodland soil and raised rocky talus banks beneath dense pine groves &amp; boulder flanks;</item>
///   <item>Strictly flat <c>Y = 0</c> architectural pad across the entire Dunton/Bugmen Shack footprint + doorway apron,
///   all critter spawns, items, campfires, gore clearings, and SW exit grids;</item>
///   <item>Vertex-baked RGBA biome channels matching <c>KlamathCanyonTerrainShaderCode</c>:
///   R=RockyTalus, G=ForestFloor, B=CampfireScorch/ShackShade, A=WornPastureTrail.</item>
/// </list>
/// Pure .NET (no Godot dependency).
/// </summary>
public sealed record KlamathGrazingPlan(
    int MapId,
    int TileCount,
    GroundPoint Origin,
    KlamathGrazingShackBounds? Shack,
    float[] Positions,      // 3 floats per vertex
    float[] Normals,        // 3 floats per vertex
    float[] Tangents,       // 4 floats per vertex
    float[] Uvs,            // 2 floats per vertex
    float[] VertexColors,   // 4 floats per vertex: R=RockyTalus, G=ForestFloor, B=Scorch/ShackFloor, A=TrailDust
    int[] Indices,
    float[] HeightGrid,     // HeightGridWidth * HeightGridHeight
    int HeightGridWidth,
    int HeightGridHeight,
    int GridMinGx,
    int GridMinGz,
    int SubDiv)
{
    /// <summary>Bilinearly samples the physical sculpted 3D pasture ground height at any layout-local world point.</summary>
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
}

public static class KlamathGrazingBuilder
{
    public const int GridSize = 100;
    public const int TerrainSubDiv = 4; // 4x4 sub-cells per FO2 floor tile (~43cm x 50cm sculpted 3D earth)
    private const int SkirtPadTiles = 6;

    private static float SmoothStep(float e0, float e1, float x)
    {
        float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public static KlamathGrazingPlan Build(
        int mapId,
        IReadOnlyList<PreviewFloor> floors,
        IReadOnlyList<PreviewObject> objects,
        IReadOnlyList<KlamathRoofCluster>? roofClusters,
        GroundPoint origin,
        Func<int, string> tileArtName,
        Func<PreviewObject, string> sceneryArtName)
    {
        var occupied = new bool[GridSize, GridSize];
        var trailTileWeight = new float[GridSize, GridSize];
        var gravelTileWeight = new float[GridSize, GridSize];
        int minGx = GridSize - 1, maxGx = 0, minGz = GridSize - 1, maxGz = 0;
        int tileCount = 0;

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
            if (art.StartsWith("edg5", StringComparison.Ordinal))
            {
                trailTileWeight[gx, gz] = 1.0f;
                gravelTileWeight[gx, gz] = 0.0f;
            }
            else if (art.StartsWith("edg1", StringComparison.Ordinal) || art.StartsWith("edg2", StringComparison.Ordinal)
                || art.StartsWith("edg3", StringComparison.Ordinal) || art.StartsWith("edg4", StringComparison.Ordinal))
            {
                gravelTileWeight[gx, gz] = 1.0f;
                trailTileWeight[gx, gz] = 0.0f;
            }
            else
            {
                trailTileWeight[gx, gz] = 0.50f;
                gravelTileWeight[gx, gz] = 0.50f;
            }
        }

        KlamathGrazingShackBounds? shack = null;
        if (roofClusters != null && roofClusters.Count > 0)
        {
            KlamathRoofCluster main = roofClusters[0];
            shack = new KlamathGrazingShackBounds(main.MinX, main.MaxX, main.MinZ, main.MaxZ);
        }

        if (tileCount == 0)
        {
            return new KlamathGrazingPlan(
                mapId, 0, origin, shack,
                Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(),
                Array.Empty<int>(), Array.Empty<float>(), 0, 0, 0, 0, TerrainSubDiv);
        }

        int padMinGx = Math.Max(0, minGx - SkirtPadTiles);
        int padMaxGx = Math.Min(GridSize - 1, maxGx + SkirtPadTiles);
        int padMinGz = Math.Max(0, minGz - SkirtPadTiles);
        int padMaxGz = Math.Min(GridSize - 1, maxGz + SkirtPadTiles);

        var boulderMounds = new List<(double X, double Z, float Radius, float Height)>(96);
        var treePositions = new List<(double X, double Z)>(600);
        var blockerPositions = new List<(double X, double Z)>(700);
        var campfirePositions = new List<(double X, double Z)>(4);
        var flatAnchorHexes = new List<(double X, double Z, float FlatRadius)>(64);

        for (int i = 0; i < objects.Count; i++)
        {
            PreviewObject o = objects[i];

            if (o.Kind is PreviewKind.Critter or PreviewKind.Exit or PreviewKind.Item)
            {
                float r = o.Kind == PreviewKind.Critter ? 1.95f : 1.45f;
                flatAnchorHexes.Add((o.Position.X, o.Position.Z, r));
            }
            if (o.Kind == PreviewKind.Wall)
            {
                flatAnchorHexes.Add((o.Position.X, o.Position.Z, 1.50f));
                blockerPositions.Add((o.Position.X, o.Position.Z));
                continue;
            }
            if (o.Kind != PreviewKind.Scenery) continue;

            string stem = KlamathCanyonCatalog.NormalizeStem(sceneryArtName(o));
            if (stem is "rock07" or "rock08")
            {
                boulderMounds.Add((o.Position.X, o.Position.Z, 2.25f, 0.22f));
                blockerPositions.Add((o.Position.X, o.Position.Z));
            }
            else if (stem is "rock09" or "rock10" or "drock1" or "drock2" or "drock3" or "drock8")
            {
                boulderMounds.Add((o.Position.X, o.Position.Z, 1.75f, 0.14f));
                blockerPositions.Add((o.Position.X, o.Position.Z));
            }
            else if (stem.StartsWith("tree", StringComparison.Ordinal))
            {
                treePositions.Add((o.Position.X, o.Position.Z));
                blockerPositions.Add((o.Position.X, o.Position.Z));
            }
            else if (stem == "woodfire")
            {
                campfirePositions.Add((o.Position.X, o.Position.Z));
                flatAnchorHexes.Add((o.Position.X, o.Position.Z, 1.45f));
            }
            else if (stem.StartsWith("dedbrom", StringComparison.Ordinal) || stem.StartsWith("blood", StringComparison.Ordinal)
                || stem.StartsWith("mstr", StringComparison.Ordinal) || stem == "bed2" || stem == "table2")
            {
                flatAnchorHexes.Add((o.Position.X, o.Position.Z, 1.35f));
            }
            else if (stem == "block")
            {
                blockerPositions.Add((o.Position.X, o.Position.Z));
            }
        }

        // Canonical klagraz arrival, guard, and doorway hexes stay strictly flat
        foreach (int anchorTile in new[]
        {
            KlamathGrazingCatalog.DefaultEnteringTile,
            KlamathGrazingCatalog.ScriptedArrivalTile,
            KlamathGrazingCatalog.TorrGuardTile,
            KlamathGrazingCatalog.CentralDeadTreeTile,
            KlamathGrazingCatalog.ShackDoorwayTile,
            KlamathGrazingCatalog.ShackCampfireTile
        })
        {
            GroundPoint gp = FalloutGrid.HexCenter(anchorTile) - origin;
            flatAnchorHexes.Add((gp.X, gp.Z, 2.20f));
        }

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
        var colors = new float[vCount * 4]; // R=RockyTalus, G=ForestFloor, B=CampfireScorch/ShackShade, A=TrailDust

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

                float nMacro = KlamathStreetMeshBuilder.Fbm2D(wx * 0.075, wz * 0.075, 3, 1409) - 0.5f;
                float nMid = KlamathStreetMeshBuilder.Fbm2D(wx * 0.24, wz * 0.24, 3, 1427) - 0.5f;
                float nFine = KlamathStreetMeshBuilder.ValueNoise2D(wx * 0.85, wz * 0.85, 1447) - 0.5f;

                float forestD = Math.Clamp(SampleGridBilinear(treeTileDensity, fx, fz), 0f, 1f);
                float blockD = Math.Clamp(SampleGridBilinear(blockerTileDensity, fx, fz), 0f, 1f);
                float gravelFloor = Math.Clamp(SampleGridBilinear(gravelTileWeight, fx, fz), 0f, 1f);
                float smoothTrail = Math.Clamp(SampleGridBilinear(trailTileWeight, fx, fz), 0f, 1f);
                bool insideMap = occupied[gxCell, gzCell];

                // Gentle woodland topography: open grazing pasture stays nearly level, forest edges & rock banks swell naturally
                float reliefAmp = insideMap
                    ? (0.14f + 0.78f * MathF.Max(forestD * 0.70f, MathF.Max(blockD * 0.80f, gravelFloor * 0.34f)))
                    : 1.05f;
                float h = (nMacro * 0.24f + nMid * 0.10f + nFine * 0.028f) * reliefAmp;
                h += SmoothStep(0.32f, 0.95f, forestD) * (0.07f + MathF.Max(0f, nMacro) * 0.12f);

                float rockyTalus = insideMap ? gravelFloor * 0.82f : 0.48f;
                float forestFloor = SmoothStep(0.16f, 0.82f, forestD);
                float scorch = 0f;
                float trailDust = insideMap ? smoothTrail * SmoothStep(0.85f, 0.10f, forestD) : 0f;

                // Subtle rocky talus lift under boulder outcrops (rock07..10, drock1/2/3/8)
                float boulderLift = 0f;
                for (int b = 0; b < boulderMounds.Count; b++)
                {
                    var bm = boulderMounds[b];
                    double bdx = wx - bm.X;
                    double bdz = wz - bm.Z;
                    double d2 = bdx * bdx + bdz * bdz;
                    float rad = bm.Radius + 1.05f;
                    if (d2 >= rad * rad) continue;
                    float d = (float)Math.Sqrt(d2);
                    float w = 1f - SmoothStep(0.25f, rad, d);
                    float moundH = w * w * bm.Height * (0.86f + nFine * 0.26f);
                    if (moundH > boulderLift) boulderLift = moundH;
                    rockyTalus = MathF.Max(rockyTalus, SmoothStep(rad * 1.12f, bm.Radius * 0.45f, d));
                }
                h += boulderLift;

                // Campfire char & ash scorch directly beneath the 3 woodfire.frm fire pits
                for (int f = 0; f < campfirePositions.Count; f++)
                {
                    var cf = campfirePositions[f];
                    double fdx = wx - cf.X;
                    double fdz = wz - cf.Z;
                    double d2 = fdx * fdx + fdz * fdz;
                    if (d2 >= 2.25 * 2.25) continue;
                    float d = (float)Math.Sqrt(d2);
                    float sw = 1f - SmoothStep(0.30f, 1.85f, d);
                    if (sw > scorch) scorch = sw;
                    trailDust *= 1f - sw * 0.85f;
                }

                // Architectural flat pad across the entire Dunton/Bugmen Shack footprint + doorway apron!
                float shackFlat = 0f;
                if (shack != null)
                {
                    double dxOut = wx < shack.MinX ? (shack.MinX - wx) : (wx > shack.MaxX ? (wx - shack.MaxX) : 0.0);
                    double dzOut = wz < shack.MinZ ? (shack.MinZ - wz) : (wz > shack.MaxZ ? (wz - shack.MaxZ) : 0.0);
                    float distOut = (float)Math.Sqrt(dxOut * dxOut + dzOut * dzOut);
                    shackFlat = 1f - SmoothStep(1.15f, 2.75f, distOut);

                    // Inside the corrugated shack: compacted dark dirt floor (no bright pebble gravel, subtle interior shadow)
                    if (distOut <= 0.25f)
                    {
                        float inner = 1f - SmoothStep(0.0f, 0.25f, distOut);
                        rockyTalus *= 1f - inner * 0.65f;
                        forestFloor = MathF.Max(forestFloor, inner * 0.55f);
                        trailDust = MathF.Max(trailDust, inner * 0.42f);
                    }
                }

                // Flatten strictly to Y=0 around shack pad, critters, items, exits, fire pits & arrival hexes
                float anchorFlat = shackFlat;
                for (int a = 0; a < flatAnchorHexes.Count; a++)
                {
                    var fa = flatAnchorHexes[a];
                    double adx = wx - fa.X;
                    double adz = wz - fa.Z;
                    double d2 = adx * adx + adz * adz;
                    float outer = fa.FlatRadius + 1.35f;
                    if (d2 >= outer * outer) continue;
                    float d = (float)Math.Sqrt(d2);
                    float w = 1f - SmoothStep(fa.FlatRadius * 0.55f, outer, d);
                    if (w > anchorFlat) anchorFlat = w;
                }
                if (anchorFlat > 0f)
                    h *= (1f - anchorFlat);

                heightGrid[idx] = h;
                positions[idx * 3 + 0] = (float)wx;
                positions[idx * 3 + 1] = h;
                positions[idx * 3 + 2] = (float)wz;

                uvs[idx * 2 + 0] = (float)(fx / GridSize);
                uvs[idx * 2 + 1] = (float)(fz / GridSize);

                colors[idx * 4 + 0] = Math.Clamp(rockyTalus, 0f, 1f);
                colors[idx * 4 + 1] = Math.Clamp(forestFloor, 0f, 1f);
                colors[idx * 4 + 2] = Math.Clamp(scorch, 0f, 1f);
                colors[idx * 4 + 3] = Math.Clamp(trailDust, 0f, 1f);
            }
        }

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

        for (int i = 0; i < indices.Length; i += 3)
        {
            int ia = indices[i], ib = indices[i + 1], ic = indices[i + 2];
            float ax = positions[ia * 3], ay = positions[ia * 3 + 1], az = positions[ia * 3 + 2];
            float bx = positions[ib * 3], by = positions[ib * 3 + 1], bz = positions[ib * 3 + 2];
            float cx = positions[ic * 3], cy = positions[ic * 3 + 1], cz = positions[ic * 3 + 2];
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

            float tx = 1f - nx * nx, ty = -ny * nx, tz = -nz * nx;
            float tLen = MathF.Sqrt(tx * tx + ty * ty + tz * tz);
            if (tLen > 1e-6f) { tx /= tLen; ty /= tLen; tz /= tLen; }
            else { tx = 1f; ty = 0f; tz = 0f; }
            tangents[i * 4 + 0] = tx;
            tangents[i * 4 + 1] = ty;
            tangents[i * 4 + 2] = tz;
            tangents[i * 4 + 3] = 1f;
        }

        return new KlamathGrazingPlan(
            mapId,
            tileCount,
            origin,
            shack,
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
    }
}
