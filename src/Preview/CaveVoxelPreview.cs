using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Runtime &amp; headless baker integration for Layer-2 continuous 3D Voxel / SDF cave walls
/// (<c>maps_authored/&lt;map&gt;_e&lt;elev&gt;/cave_walls.fvox</c>).
/// <list type="bullet">
///   <item>When <c>cave_walls.fvox</c> is absent, maps retain 100% of their procedural/GLB base walls untouched.</item>
///   <item>When present, builds chunked <c>16x16x16</c> Surface Nets meshes under the map's <c>wall</c> layer node
///   using the existing FO4 triplanar cavern shader (registered in <c>_cutoutMaterials</c> for automatic player
///   <c>WallCutout</c> even under C-profile overhangs).</item>
///   <item>Optionally synchronizes rock-invaded walkable hexes with <see cref="HexNavigation"/> while strictly
///   protecting doorways, exits, and entry hexes.</item>
/// </list>
/// </summary>
public partial class TemplePreview
{
    private bool _initCaveVoxelsMode;
    private bool _caveVoxelTest;
    private CaveVoxelVolume? _activeCaveVoxelWalls;
    private Node3D? _activeCaveVoxelNode;
    private HashSet<int>? _activeCaveVoxelBlockedHexes;

    private void ClearActiveCaveVoxels()
    {
        _activeCaveVoxelWalls = null;
        _activeCaveVoxelNode = null;
        _activeCaveVoxelBlockedHexes = null;
    }

    private void LoadActiveCaveVoxels(string root, string mapStem, int elevation)
    {
        ClearActiveCaveVoxels();
        string fvoxPath = MapAuthoringStore.CaveWallsVoxelPath(root, mapStem, elevation);
        if (!File.Exists(fvoxPath)) return;

        try
        {
            _activeCaveVoxelWalls = CaveVoxelVolume.TryLoad(fvoxPath);
            if (_activeCaveVoxelWalls != null)
            {
                GD.Print($"CAVE_VOXEL_LOADED: map={mapStem}, elev={elevation}, " +
                    $"size={_activeCaveVoxelWalls.SizeX}x{_activeCaveVoxelWalls.SizeY}x{_activeCaveVoxelWalls.SizeZ}, " +
                    $"voxelSize={_activeCaveVoxelWalls.VoxelSize:F2}m, ceilingY={_activeCaveVoxelWalls.CeilingY:F2}m.");
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            GD.PushWarning($"CAVE_VOXEL_LOAD_ERROR ({fvoxPath}): {ex.Message}");
            _activeCaveVoxelWalls = null;
        }
    }

    private ShaderMaterial CreateToxicE0CavernTriplanarMaterial()
    {
        _klamathToxicE0CavernShader ??= _resources.Own(new Shader { Code = KlamathToxicE0CavernShaderCode });
        var cavernMat = _worldResources.Own(new ShaderMaterial { Shader = _klamathToxicE0CavernShader });
        Texture2D? LoadTex(string p) => ResourceLoader.Exists(p) ? ResourceLoader.Load<Texture2D>(p) : null;
        string td = KlamathToxicCavesCatalog.ToxicTexDir;
        if (LoadTex(td + "KlaTox_FO4CaveWall_albedo.png") is { } wa) cavernMat.SetShaderParameter("wall_albedo", wa);
        if (LoadTex(td + "KlaTox_FO4CaveWall_normal.png") is { } wn) cavernMat.SetShaderParameter("wall_normal", wn);
        if (LoadTex(td + "KlaTox_FO4RockSlab01_albedo.png") is { } ra) cavernMat.SetShaderParameter("rock_albedo", ra);
        if (LoadTex(td + "KlaTox_FO4RockSlab01_normal.png") is { } rn) cavernMat.SetShaderParameter("rock_normal", rn);
        if (LoadTex(td + "KlaTox_FO4CaveMud_albedo.png") is { } ma) cavernMat.SetShaderParameter("mud_albedo", ma);
        _cutoutMaterials.Add(cavernMat);
        return cavernMat;
    }

    private ArrayMesh BuildGodotMeshFromCaveChunk(CaveVoxelChunkMesh chunk)
    {
        int vCount = chunk.Positions.Length / 3;
        var verts = new Vector3[vCount];
        var norms = new Vector3[vCount];
        var cols = new Color[vCount];
        for (int i = 0; i < vCount; i++)
        {
            verts[i] = new Vector3(chunk.Positions[i * 3], chunk.Positions[i * 3 + 1], chunk.Positions[i * 3 + 2]);
            norms[i] = new Vector3(chunk.Normals[i * 3], chunk.Normals[i * 3 + 1], chunk.Normals[i * 3 + 2]);
            cols[i] = new Color(chunk.Colors[i * 4], chunk.Colors[i * 4 + 1], chunk.Colors[i * 4 + 2], chunk.Colors[i * 4 + 3]);
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Color] = cols;
        arrays[(int)Mesh.ArrayType.Index] = chunk.Indices;

        var mesh = _worldResources.Own(new ArrayMesh());
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>
    /// Instantiates the chunked 3D Voxel/SDF cave walls under <paramref name="wallsParent"/> (keeping the <c>wall</c>
    /// layer completely independent of the floor layer) using the FO4 triplanar cavern shader with <c>WallCutout</c>.
    /// </summary>
    private bool TryBuildAuthoredCaveVoxelWalls(Node3D wallsParent, ShaderMaterial triplanarCavernMat)
    {
        if (_activeCaveVoxelWalls == null || _layout == null) return false;

        var voxelRoot = new Node3D { Name = "CaveE0_VoxelWalls" };
        voxelRoot.SetMeta("fo_kind", "cave_voxels");
        voxelRoot.SetMeta("fo_voxel_size", _activeCaveVoxelWalls.VoxelSize);
        voxelRoot.SetMeta("fo_ceiling_y", _activeCaveVoxelWalls.CeilingY);
        voxelRoot.SetMeta("fo_voxel_min", new Vector3(_activeCaveVoxelWalls.MinX, _activeCaveVoxelWalls.MinY, _activeCaveVoxelWalls.MinZ));
        voxelRoot.SetMeta("fo_voxel_dims", new Vector3I(_activeCaveVoxelWalls.SizeX, _activeCaveVoxelWalls.SizeY, _activeCaveVoxelWalls.SizeZ));
        wallsParent.AddChild(voxelRoot);
        _activeCaveVoxelNode = voxelRoot;

        List<CaveVoxelChunkMesh> chunks = _activeCaveVoxelWalls.BuildAllNonEmptyChunks();
        int totalTris = 0;
        foreach (CaveVoxelChunkMesh ch in chunks)
        {
            ArrayMesh mesh = BuildGodotMeshFromCaveChunk(ch);
            totalTris += ch.Indices.Length / 3;
            var mi = new MeshInstance3D
            {
                Name = $"VoxelChunk_{ch.ChunkX}_{ch.ChunkY}_{ch.ChunkZ}",
                Mesh = mesh,
                MaterialOverride = triplanarCavernMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            };
            mi.SetMeta("fo_chunk", new Vector3I(ch.ChunkX, ch.ChunkY, ch.ChunkZ));
            voxelRoot.AddChild(mi);
        }

        bool syncBlockers = _activeAuthoringDoc?.SyncCaveVoxelBlockers ?? true;
        _activeCaveVoxelBlockedHexes = syncBlockers
            ? _activeCaveVoxelWalls.ComputeInvadedWalkableHexes(_layout.Origin)
            : null;

        GD.Print($"CAVE_VOXEL_MESH_OK: chunks={chunks.Count}, tris={totalTris}, syncBlockers={syncBlockers}, invadedHexes={_activeCaveVoxelBlockedHexes?.Count ?? 0}.");
        return true;
    }

    /// <summary>
    /// Extracts all world-space triangles from <c>CaveE0_SculptedCavern.glb</c> (positioned at anchor 20100) and
    /// bakes an initial continuous SDF <see cref="CaveVoxelVolume"/> (<c>cave_walls.fvox</c>) ready for live 3D sculpting.
    /// </summary>
    private CaveVoxelVolume BakeToxicE0CavernToVoxelVolume(float voxelSize = CaveVoxelVolume.DefaultVoxelSize)
    {
        if (_layout == null)
            throw new InvalidOperationException("Layout must be initialized before baking cave voxels.");

        Vector3 anchor20100 = Point(FalloutGrid.HexCenter(20100) - _layout.Origin, 0f);
        ArroyoAsset cavernShell = LoadArroyoAsset(KlamathToxicCavesCatalog.CaveE0SculptedCavernAsset)
            ?? throw new FileNotFoundException($"Missing cavern GLB: {KlamathToxicCavesCatalog.CaveE0SculptedCavernAsset}");

        var allPos = new List<float>(65536);
        var allIdx = new List<int>(65536);
        Transform3D rootTf = new(Basis.Identity, anchor20100);

        foreach (ArroyoPart part in cavernShell.Parts)
        {
            if (part.Mesh == null) continue;
            Transform3D partTf = rootTf * part.Transform;
            int surfCount = part.Mesh.GetSurfaceCount();
            for (int s = 0; s < surfCount; s++)
            {
                Godot.Collections.Array arrays = part.Mesh.SurfaceGetArrays(s);
                if (arrays.Count <= (int)Mesh.ArrayType.Vertex) continue;
                Vector3[]? verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                if (verts == null || verts.Length < 3) continue;
                int baseVert = allPos.Count / 3;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 wp = partTf * verts[i];
                    allPos.Add(wp.X);
                    allPos.Add(wp.Y);
                    allPos.Add(wp.Z);
                }

                int[]? idx = arrays.Count > (int)Mesh.ArrayType.Index
                    ? arrays[(int)Mesh.ArrayType.Index].AsInt32Array()
                    : null;
                if (idx != null && idx.Length >= 3)
                {
                    for (int i = 0; i < idx.Length; i++)
                        allIdx.Add(baseVert + idx[i]);
                }
                else
                {
                    for (int i = 0; i < verts.Length; i++)
                        allIdx.Add(baseVert + i);
                }
            }
        }

        return CaveVoxelVolume.FromTriangleMesh(
            allPos.ToArray(),
            allIdx.ToArray(),
            voxelSize: voxelSize,
            minY: CaveVoxelVolume.DefaultMinY,
            sizeY: CaveVoxelVolume.DefaultSizeY,
            ceilingY: CaveVoxelVolume.DefaultCeilingY,
            padXZ: 1.0f);
    }

    /// <summary>Headless command <c>--init-cave-voxels</c>: initializes <c>cave_walls.fvox</c> for the current map/elevation.</summary>
    private async Task InitCaveVoxelsForCurrentMap()
    {
        if (_layout == null || _campaign == null)
            throw new InvalidOperationException("Cannot initialize cave voxels before map is loaded.");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        string stem = _activeMapStem ?? ResolveCurrentMapStem();
        string fvoxPath = MapAuthoringStore.CaveWallsVoxelPath(AuthoredRootPath, stem, _elevation);
        CaveVoxelVolume vol;
        if (KlamathToxicCavesCatalog.IsKlamathToxicCavesMap(_campaign.CurrentMap) && _elevation == 0)
        {
            vol = BakeToxicE0CavernToVoxelVolume(CaveVoxelVolume.DefaultVoxelSize);
        }
        else
        {
            // Generic blank cavern slab matching the active map's floor bounds so any map can be sculpted in 3D!
            float minX = -32f, maxX = 32f, minZ = -32f, maxZ = 32f;
            if (_layout.Floors.Length > 0)
            {
                minX = float.MaxValue; maxX = float.MinValue; minZ = float.MaxValue; maxZ = float.MinValue;
                foreach (PreviewFloor fl in _layout.Floors)
                {
                    float x = (float)fl.Position.X, z = (float)fl.Position.Z;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (z < minZ) minZ = z;
                    if (z > maxZ) maxZ = z;
                }
                minX -= 2f; maxX += 2f; minZ -= 2f; maxZ += 2f;
            }
            float vs = CaveVoxelVolume.DefaultVoxelSize;
            int sx = Math.Clamp((int)MathF.Ceiling((maxX - minX) / vs) + 1, 16, CaveVoxelVolume.MaxAxisDimension);
            int sz = Math.Clamp((int)MathF.Ceiling((maxZ - minZ) / vs) + 1, 16, CaveVoxelVolume.MaxAxisDimension);
            vol = new CaveVoxelVolume(vs, minX, CaveVoxelVolume.DefaultMinY, minZ, sx, CaveVoxelVolume.DefaultSizeY, sz, CaveVoxelVolume.DefaultCeilingY);
        }

        byte[] data = vol.ToBytes();
        string? dir = Path.GetDirectoryName(fvoxPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(fvoxPath, data);
        List<CaveVoxelChunkMesh> chunks = vol.BuildAllNonEmptyChunks();
        int tris = chunks.Sum(c => c.Indices.Length / 3);
        GD.Print($"CAVE_VOXEL_INIT_OK: path={fvoxPath}, map={stem}, elev={_elevation}, size={vol.SizeX}x{vol.SizeY}x{vol.SizeZ}, chunks={chunks.Count}, tris={tris}, bytes={data.Length}.");
    }

    private static void AttachEditorCaveVoxelColliders(Node3D voxelRoot)
    {
        foreach (Node ch in voxelRoot.GetChildren())
        {
            if (ch is not MeshInstance3D mi || mi.Mesh == null) continue;
            Shape3D? trimesh = mi.Mesh.CreateTrimeshShape();
            if (trimesh == null) continue;
            var body = new StaticBody3D
            {
                Name = "EditorCaveVoxelCollider",
                CollisionLayer = 1u << 20, // Dedicated editor cave voxel brush raycast layer (layer 21)
                CollisionMask = 0
            };
            body.AddChild(new CollisionShape3D { Name = "VoxelShape", Shape = trimesh });
            mi.AddChild(body);
        }
    }

    /// <summary>
    /// End-to-end headless verification (<c>--cave-voxel-test</c>) on real RPU Toxic Caves E0:
    /// bakes <c>CaveE0_SculptedCavern.glb</c> to <c>cave_walls.fvox</c>, sculpts a C-profile concave niche + rock pillar,
    /// verifies triplanar cutout shader registration, independent <c>wall</c> layer On/Off toggle vs floor,
    /// hex-blocker synchronization, and clean fallback when disabled.
    /// </summary>
    private async Task CheckCaveVoxelWalls()
    {
        async Task Frames(int count)
        {
            for (int i = 0; i < count; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("CaveVoxel check failed: " + msg);
        }

        Assert(_campaign != null && _campaign.CurrentMap == PrologueWorldMap.ToxicCaves && _elevation == 0,
            $"Expected Toxic Caves E0, got map {_campaign?.CurrentMap} elev {_elevation}.");

        string tempAuthored = ProjectSettings.GlobalizePath("res://.local/cave_voxel_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            // 1. Bake real CaveE0_SculptedCavern.glb into continuous SDF volume
            CaveVoxelVolume vol = BakeToxicE0CavernToVoxelVolume(0.20f);
            Assert(vol.SizeX > 100 && vol.SizeZ > 60 && vol.SizeY == 16,
                $"Unexpected baked Toxic Caves voxel dimensions: {vol.SizeX}x{vol.SizeY}x{vol.SizeZ}.");

            Vector3 entryPt = Point(FalloutGrid.HexCenter(_map!.Prefix.Header.EnteringTile) - _layout!.Origin, 1.2f);
            int pillarHex = 19312;
            Vector3 pillarPt = Point(FalloutGrid.HexCenter(pillarHex) - _layout.Origin, 0.9f);

            float entrySdfBefore = vol.SampleSdf(entryPt.X, 1.2f, entryPt.Z);
            float pillarSdfBefore = vol.SampleSdf(pillarPt.X, 0.9f, pillarPt.Z);
            int crittersTotal = 0, crittersOpen = 0;
            foreach (PreviewObject po in _layout.Objects)
            {
                if (po.Kind != PreviewKind.Critter || po.Source.Header.Tile < 0) continue;
                crittersTotal++;
                Vector3 cp = Point(FalloutGrid.HexCenter(po.Source.Header.Tile) - _layout.Origin, 0.9f);
                if (vol.SampleSdf(cp.X, 0.9f, cp.Z) > 0f) crittersOpen++;
            }
            GD.Print($"CAVE_VOXEL_BAKE_DIAG: entrySdf={entrySdfBefore:F3}, pillarBefore={pillarSdfBefore:F3}, crittersOpen={crittersOpen}/{crittersTotal}, voxelSize={vol.VoxelSize:F3}m.");
            Assert(entrySdfBefore > 0.05f, $"Baked entry hex should be open air (sdf > 0.05), got {entrySdfBefore:F3}.");
            Assert(pillarSdfBefore > 0.05f, $"Baked interior pillar hex {pillarHex} should start as open air, got {pillarSdfBefore:F3}.");
            Assert(crittersTotal == 0 || crittersOpen == crittersTotal,
                $"Expected all {crittersTotal} Toxic Caves E0 critters in open air after bake, got {crittersOpen}/{crittersTotal}.");

            // 2. Carve a C-profile concave alcove & add a small rock pillar, then save FVOX
            vol.ApplyBrush(CaveBrushKind.CarveConcaveTunnel, entryPt.X, 1.2f, entryPt.Z - 2.4f, 1.8f, 0.9f);
            // Pick a clearly walkable interior hex away from entry/doors to test rock-pillar hex blocker sync
            for (int i = 0; i < 4; i++)
                vol.ApplyBrush(CaveBrushKind.AddRock, pillarPt.X, 0.9f, pillarPt.Z, 1.1f, 1.0f);
            float pillarSdfAfter = vol.SampleSdf(pillarPt.X, 0.9f, pillarPt.Z);
            Assert(pillarSdfAfter < -0.15f, $"Added rock pillar at hex {pillarHex} should be solid rock (< -0.15), got {pillarSdfAfter:F3}.");

            string fvoxPath = MapAuthoringStore.CaveWallsVoxelPath(tempAuthored, "klatoxcv", 0);
            vol.Save(fvoxPath);
            long fileBytes = new FileInfo(fvoxPath).Length;
            Assert(fileBytes > 1024 && fileBytes < 4_000_000, $"Unexpected compressed FVOX size: {fileBytes} bytes.");

            // 3. Rebuild Toxic Caves E0 with cave_walls.fvox active
            _authoredRootOverride = tempAuthored;
            BuildWorld();
            await Frames(2);

            Assert(_activeCaveVoxelNode != null && IsInstanceValid(_activeCaveVoxelNode),
                "CaveE0_VoxelWalls node was not created under _klamathToxicWallsNode.");
            Assert(_klamathToxicWallsNode != null && _klamathToxicWallsNode.IsAncestorOf(_activeCaveVoxelNode),
                "CaveE0_VoxelWalls must live inside _klamathToxicWallsNode for independent wall layer On/Off.");
            Assert(_activeCaveVoxelNode!.GetChildCount() > 4,
                $"Expected multiple 16x16x16 voxel chunks, got {_activeCaveVoxelNode.GetChildCount()}.");

            // Verify triplanar shader registered in _cutoutMaterials (WallCutout works automatically under overhangs!)
            MeshInstance3D firstChunk = _activeCaveVoxelNode.GetChildren().OfType<MeshInstance3D>().First();
            Assert(firstChunk.MaterialOverride is ShaderMaterial sm && _cutoutMaterials.Contains(sm),
                "Voxel wall chunks must share the triplanar FO4 ShaderMaterial registered in _cutoutMaterials.");

            // Verify independent wall layer On/Off toggle vs floor layer!
            _hud.Filters["wall"] = false;
            ApplyKlamathToxicFilterVisibility();
            Assert(!_klamathToxicWallsNode!.Visible && _klamathToxicFloorNode!.Visible,
                "Turning off wall layer must hide voxel cave walls while keeping floor visible.");
            _hud.Filters["wall"] = true;
            ApplyKlamathToxicFilterVisibility();
            Assert(_klamathToxicWallsNode.Visible, "Turning wall layer back on must restore voxel cave walls.");

            // Verify hex blocker synchronization blocked the added rock pillar while keeping entry walkable!
            Assert(_navigation != null && !_navigation.Walkable(pillarHex),
                $"Added rock pillar at hex {pillarHex} should be blocked by synced cave voxel blockers.");
            Assert(_navigation!.Walkable(_map.Prefix.Header.EnteringTile),
                "Protected entering tile must remain walkable even with cave voxel blocker sync.");

            // 4. Verify --no-authored-overrides cleanly falls back to original CaveE0_SculptedCavern.glb
            _disableAuthoredOverrides = true;
            BuildWorld();
            await Frames(1);
            Assert(_activeCaveVoxelNode == null, "Voxel cave walls should not load when overrides are disabled.");
            Assert(_klamathToxicWallsNode!.GetNodeOrNull("CaveE0_OrganicCavernShell") != null,
                "Original CaveE0_SculptedCavern.glb shell must load when cave_walls.fvox is disabled/absent.");

            GD.Print($"CAVE_VOXEL_TEST_OK: map=klatoxcv, chunks={vol.BuildAllNonEmptyChunks().Count}, fvoxBytes={fileBytes}, pillarHexBlocked={pillarHex}.");
        }
        finally
        {
            _authoredRootOverride = null;
            _disableAuthoredOverrides = false;
            if (Directory.Exists(tempAuthored))
                Directory.Delete(tempAuthored, recursive: true);
        }
    }
}
