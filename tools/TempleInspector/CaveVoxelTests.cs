using System;
using System.Collections.Generic;
using System.IO;
using FalloutRemake.Geometry;

internal static class CaveVoxelTests
{
    public static void Run(Action<string, Action> check, string tempRoot)
    {
        check("CaveVoxelVolume FVOX ZLib binary format round-trips with millimeter precision", () =>
        {
            var vol = new CaveVoxelVolume(0.20f, -4f, -0.30f, -4f, 41, 16, 41, 2.42f);
            vol.ApplyBrush(CaveBrushKind.CarveSphere, 0f, 1.2f, 0f, 1.6f, 0.9f);
            string path = Path.Combine(tempRoot, "cave-fvox", "cave_walls.fvox");
            vol.Save(path);

            CaveVoxelVolume? loaded = CaveVoxelVolume.TryLoad(path);
            Assert(loaded != null);
            Assert(loaded!.SizeX == 41 && loaded.SizeY == 16 && loaded.SizeZ == 41);
            Assert(MathF.Abs(loaded.CeilingY - 2.42f) < 0.0001f);
            Assert(MathF.Abs(loaded.SampleSdf(0f, 1.2f, 0f) - vol.SampleSdf(0f, 1.2f, 0f)) < 0.002f);
            Assert(MathF.Abs(loaded.SampleSdf(3.0f, 1.0f, 3.0f) - vol.SampleSdf(3.0f, 1.0f, 3.0f)) < 0.002f);
        });

        check("CaveVoxelVolume CarveConcaveTunnel sculpts C-profile overhang with flat top and flared floor base", () =>
        {
            var vol = new CaveVoxelVolume(0.20f, -4f, -0.30f, -4f, 41, 16, 41, 2.42f);
            // Carve multiple strokes along X=0, Z=0 with radius 1.5m
            List<(int Cx, int Cy, int Cz)> dirty = new();
            for (int pass = 0; pass < 4; pass++)
                dirty = vol.ApplyBrush(CaveBrushKind.CarveConcaveTunnel, 0f, 1.2f, 0f, 1.5f, 0.85f);

            Assert(dirty.Count > 0 && dirty.Count <= vol.ChunkCountX * vol.ChunkCountY * vol.ChunkCountZ);
            // Center of tunnel is open air all the way up through the top (no floating ceiling cap blocking isometric view!)
            Assert(vol.SampleSdf(0f, 1.25f, 0f) > 0.25f);
            Assert(vol.SampleSdf(0f, 2.34f, 0f) > 0.15f);
            // At radial distance 1.52m (> 1.5*0.78 top overhang & > 1.5*0.80 floor foot, < 1.5*1.20 mid concave cavity):
            // mid-wall is hollowed out (air), while top overhang lip (Y=2.34) and floor foot (Y=0.10) stay solid rock!
            Assert(vol.SampleSdf(1.52f, 1.25f, 0f) > 0.0f);
            Assert(vol.SampleSdf(1.52f, 2.34f, 0f) < 0.0f);
            Assert(vol.SampleSdf(1.52f, 0.10f, 0f) < 0.0f);
            // Above CeilingY stays open air
            Assert(vol.SampleSdf(2.5f, 2.65f, 0f) > 0.0f);

            var chunks = vol.BuildAllNonEmptyChunks();
            Assert(chunks.Count > 0);
            int totalTris = 0;
            foreach (var ch in chunks)
            {
                totalTris += ch.Indices.Length / 3;
                Assert(ch.Positions.Length == ch.Normals.Length);
                Assert((ch.Positions.Length / 3) * 4 == ch.Colors.Length);
            }
            Assert(totalTris > 200);
        });

        check("CaveVoxelVolume supports all 6 brushes (CarveSphere, AddRock, Smooth, Roughen, FlattenTop) with chunk locality", () =>
        {
            var vol = new CaveVoxelVolume(0.20f, -6f, -0.30f, -6f, 61, 16, 61, 2.42f);
            var d1 = vol.ApplyBrush(CaveBrushKind.CarveSphere, 0f, 1.1f, 0f, 2.2f, 1.0f);
            Assert(d1.Count > 0 && d1.Count < vol.ChunkCountX * vol.ChunkCountZ); // localized dirty chunks!
            float carvedSdf = vol.SampleSdf(0f, 1.1f, 0f);
            Assert(carvedSdf > 0.2f);

            // Add a rock pillar in the center of the carved chamber
            vol.ApplyBrush(CaveBrushKind.AddRock, 0f, 1.1f, 0f, 1.1f, 1.0f);
            vol.ApplyBrush(CaveBrushKind.AddRock, 0f, 1.1f, 0f, 1.1f, 1.0f);
            vol.ApplyBrush(CaveBrushKind.AddRock, 0f, 1.1f, 0f, 1.1f, 1.0f);
            Assert(vol.SampleSdf(0f, 1.1f, 0f) < carvedSdf);

            // Smooth, Roughen, FlattenTop execute cleanly without NaNs
            vol.ApplyBrush(CaveBrushKind.Smooth, 0f, 1.1f, 0f, 1.8f, 0.5f);
            vol.ApplyBrush(CaveBrushKind.Roughen, 0f, 1.1f, 0f, 1.8f, 0.6f);
            vol.ApplyBrush(CaveBrushKind.FlattenTop, 0f, 2.42f, 0f, 2.5f, 0.9f);
            foreach (float v in vol.Sdf) Assert(float.IsFinite(v));
        });

        check("CaveVoxelVolume FromTriangleMesh bakes exact inside/outside SDF from a 3D wall mesh", () =>
        {
            // Closed 2x2x2 box centered at (0, 1, 0): X in [-1..1], Y in [0..2], Z in [-1..1]
            float[] verts =
            {
                -1, 0, -1,  1, 0, -1,  1, 2, -1, -1, 2, -1,
                -1, 0,  1,  1, 0,  1,  1, 2,  1, -1, 2,  1
            };
            int[] tris =
            {
                0,2,1, 0,3,2, // -Z
                4,5,6, 4,6,7, // +Z
                0,1,5, 0,5,4, // -Y
                3,7,6, 3,6,2, // +Y
                0,4,7, 0,7,3, // -X
                1,2,6, 1,6,5  // +X
            };
            CaveVoxelVolume baked = CaveVoxelVolume.FromTriangleMesh(verts, tris, voxelSize: 0.20f, minY: -0.30f, sizeY: 16, ceilingY: 2.42f);
            // Center of box must be strictly negative (~ -1.0m inside rock)
            Assert(baked.SampleSdf(0f, 1.0f, 0f) < -0.75f);
            // Point 0.6m outside box must be strictly positive (~ +0.6m open air)
            Assert(baked.SampleSdf(1.6f, 1.0f, 0f) > 0.45f);
            Assert(baked.BuildAllNonEmptyChunks().Count > 0);
        });

        check("CaveVoxelVolume ComputeInvadedWalkableHexes blocks rock columns while keeping open corridors and high overhangs walkable", () =>
        {
            GroundPoint origin = FalloutGrid.HexCenter(20100);
            var vol = new CaveVoxelVolume(0.20f, -4f, -0.30f, -4f, 41, 16, 41, 2.42f);
            // Carve an open C-tunnel around local (0, 0) = hex 20100
            for (int p = 0; p < 6; p++)
                vol.ApplyBrush(CaveBrushKind.CarveConcaveTunnel, 0f, 1.2f, 0f, 2.0f, 1.0f);

            HashSet<int> invaded = vol.ComputeInvadedWalkableHexes(origin);
            // Center hex 20100 is carved open -> NOT blocked
            Assert(!invaded.Contains(20100));
            // Solid wall 3m away IS blocked
            int? wallHex = FalloutGrid.HexAt(new GroundPoint(origin.X + 3.2, origin.Z));
            Assert(wallHex.HasValue && invaded.Contains(wallHex.Value));
        });

        check("CaveVoxelVolume supports independent X width, Y height, and Z depth brush axes", () =>
        {
            var vol = new CaveVoxelVolume(0.20f, -4f, -0.30f, -4f, 41, 16, 41, 2.42f);
            // Wide in X (2.2m), short in Y (0.55m), narrow in Z (0.70m) at Y=1.0m
            for (int pass = 0; pass < 3; pass++)
                vol.ApplyBrush(CaveBrushKind.CarveSphere, 0f, 1.0f, 0f, radius: 2.2f, strength: 1.0f, radiusY: 0.55f, radiusZ: 0.70f);
            // Point far along X (1.5m) inside Y/Z is carved open (> 0)
            Assert(vol.SampleSdf(1.5f, 1.0f, 0f) > 0.05f);
            // Point above Y=1.85m remains solid rock (< 0) — did NOT breach ceiling!
            Assert(vol.SampleSdf(0f, 1.85f, 0f) < -0.1f);
            // Point outside narrow Z (1.2m) remains solid rock (< 0)
            Assert(vol.SampleSdf(0f, 1.0f, 1.2f) < -0.1f);
        });

        check("CaveVoxelVolume supports rotated AddWallColumn 90-degree vertical wall fill from floor to flat ceiling", () =>
        {
            var vol = new CaveVoxelVolume(0.20f, -4f, -0.30f, -4f, 41, 16, 41, 2.42f);
            // Carve open chamber first
            for (int p = 0; p < 5; p++)
                vol.ApplyBrush(CaveBrushKind.CarveConcaveTunnel, 0f, 1.2f, 0f, 3.0f, 1.0f);
            Assert(vol.SampleSdf(0f, 0.2f, 0f) > 0.2f && vol.SampleSdf(0f, 2.1f, 0f) > 0.1f);

            // Fill a rotated 90-degree vertical wall blade (wide X=2.2m, thin Z=0.6m, rotated 90 deg -> runs along Z!)
            for (int p = 0; p < 4; p++)
                vol.ApplyBrush(CaveBrushKind.AddWallColumn, 0f, 1.2f, 0f, radius: 2.2f, strength: 1.0f, radiusY: 1.21f, radiusZ: 0.60f, yawDeg: 90f);

            // Solid from floor (Y=0.1) to near flat ceiling (Y=2.25) along rotated Z axis (Z=1.4m), open air above ceiling (Y=2.65)
            Assert(vol.SampleSdf(0f, 0.10f, 1.4f) < -0.05f);
            Assert(vol.SampleSdf(0f, 2.20f, 1.4f) < -0.05f);
            Assert(vol.SampleSdf(0f, 2.65f, 1.4f) > 0.10f);
            // Still open air off to X=1.4m because the blade was rotated 90 deg!
            Assert(vol.SampleSdf(1.4f, 1.20f, 0f) > 0.10f);
        });
    }

    private static void Assert(bool cond)
    {
        if (!cond) throw new InvalidOperationException("CaveVoxelTests assertion failed.");
    }
}
