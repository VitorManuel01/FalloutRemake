using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Full 3D presentation layer for Klamath Grazing Area (<c>maps/klagraz.map</c>, Map 14 — Torr's Brahmin Pasture &amp;
/// Dunton/Bugmen Hideout Shack):
/// <list type="bullet">
///   <item>High-resolution 4x4-per-tile sculpted 3D Oregon woodland pasture mesh (<c>KlamathGrazingBuilder</c>) reusing
///   <c>KlamathCanyonTerrainShaderCode</c> with flat <c>Y = 0</c> architectural shack pad, worn pasture clearings,
///   rocky boulder talus, dark woodland floor, and scorched campfire ash rings;</item>
///   <item>Hero Dunton / Bugmen Corrugated Metal Shack built via <c>KlamathWallBuilder</c> + <c>BuildKlamathWallMeshes</c>
///   + <c>BuildKlamathFittedRoof</c> (4 bolted corners, continuous dual-sided corrugated walls with <c>WallCutout</c>,
///   weathered SW doorway lintel &amp; jambs, auto-hiding corrugated sheet roof on interior entry, interior hide bed,
///   wall-snapped bookcase container, 3D Bugmen Radscorpion Limbs floor item, stoneware pots, table, wall torch,
///   warm interior light, and smoking entrance campfire);</item>
///   <item>GPU-instanced Klamath pine forest (<c>TREE7/8/9</c>), central charred pasture tree (<c>tree1</c>) &amp; bare
///   dead trees (<c>tree4/5/6</c>), flanking boulder outcrops (<c>rock07..10</c>, <c>drock1..3/8</c>), cobbles, pebbles,
///   woodland rocks (<c>slimeis1..4</c>), lush green shrubs (<c>MARYJ01/02</c>), golden pasture bunchgrass, Brahmin dung
///   mounds (<c>mstr42..51</c>) with hovering flies (<c>FLIES01</c>), and East Radscorpion carnage clearing
///   (<c>DEDBROM*</c>, <c>BLOOD*</c>, <c>bone05</c>);</item>
///   <item>Full 3D collision footprint synchronization via <c>RegisterKlamath3DFootprintBlockers</c> keeping the shack
///   doorway, interior aisle, items, critters, and exits 100% walkable while preventing clip-through on boulders/trunks.</item>
/// </list>
/// </summary>
public partial class TemplePreview
{
    private bool _klamathGrazingTest;
    private MeshInstance3D? _klamathGrazingTerrain;
    private Node3D? _klamathGrazingRoot;
    private Node3D? _klamathGrazingWallsNode;
    private Node3D? _klamathGrazingPropsNode;
    private KlamathGrazingPlan? _klamathGrazingPlan;
    private KlamathWallPlan? _klamathGrazingWallPlan;
    private int _grazingPropCount, _grazingTreeCount, _grazingMissingCount;

    private bool KlamathGrazingTerrainActive => ArchitectureActive && !_useOriginalFloor
        && _klamathGrazingTerrain != null && IsInstanceValid(_klamathGrazingTerrain);

    private bool KlamathGrazingActive => ArchitectureActive && _klamathGrazingRoot != null && IsInstanceValid(_klamathGrazingRoot);

    private void ClearKlamathGrazingState()
    {
        _klamathGrazingTerrain = null;
        _klamathGrazingRoot = null;
        _klamathGrazingWallsNode = null;
        _klamathGrazingPropsNode = null;
        _klamathGrazingPlan = null;
        _klamathGrazingWallPlan = null;
        _grazingPropCount = _grazingTreeCount = _grazingMissingCount = 0;
    }

    private void BuildKlamathGrazing()
    {
        ClearKlamathGrazingState();
        if (_layout == null || _campaign == null || _map == null || !ArchitectureActive
            || !KlamathGrazingCatalog.IsKlamathGrazingMap(_campaign.CurrentMap))
            return;
        if (!EnsureArroyoTerrainTextures())
            return;

        string TileArt(int id) => ArtName("art/tiles/tiles.lst", id);
        string WallArt(PreviewObject o) => ArtName("art/walls/walls.lst", o.Source.Header.Fid & 0xFFF);
        string SceneryArt(PreviewObject o) => ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF);
        string ItemArt(PreviewObject o) => ArtName("art/items/items.lst", o.Source.Header.Fid & 0xFFF);

        // 1. Extract shack roof cluster from original KLAGRAZ.MAP roof tiles (plk*/jrt*) via KlamathTerrainBuilder
        MapLayer? elevLayer = _map.Prefix.Layers.FirstOrDefault(l => l.Elevation == _elevation);
        KlamathTerrainPlan roofQueryPlan = KlamathTerrainBuilder.Build(
            _campaign.CurrentMap,
            elevLayer,
            _layout.Floors,
            _layout.Origin,
            TileArt);

        // 2. Build Pure .NET sculpted 3D woodland pasture terrain mesh (with strictly flat Y=0 shack pad!)
        _klamathGrazingPlan = KlamathGrazingBuilder.Build(
            _campaign.CurrentMap,
            _layout.Floors,
            _layout.Objects,
            roofQueryPlan.RoofClusters,
            _layout.Origin,
            TileArt,
            SceneryArt);

        if (_klamathGrazingPlan.Indices.Length > 0)
            BuildKlamathGrazingTerrainMesh(_klamathGrazingPlan);

        _klamathGrazingRoot = new Node3D { Name = "KlamathGrazing3D" };
        _world.AddChild(_klamathGrazingRoot);

        // 3. Build Hero Dunton / Bugmen Corrugated Shack (walls, bolted corners, doorway lintel, auto-hiding corrugated roof!)
        BuildKlamathGrazingShack(_klamathGrazingRoot, roofQueryPlan.RoofClusters, WallArt, SceneryArt);

        // 4. Build GPU-instanced woodland forest, boulder flanks, FO4 biological goo & flies, shack interior props, campfires & gore!
        _klamathGrazingPropsNode = new Node3D { Name = "KlamathGrazingProps" };
        _klamathGrazingRoot.AddChild(_klamathGrazingPropsNode);

        var grazingSolidBounds = new List<(Aabb Bounds, float ShrinkMargin)>();
        var pickShapeCache = new Dictionary<Mesh, Shape3D>();
        BuildKlamathGrazingSceneryBatches(_klamathGrazingPropsNode, SceneryArt, grazingSolidBounds, pickShapeCache);
        BuildKlamathGrazingItems(_klamathGrazingPropsNode, ItemArt, grazingSolidBounds, pickShapeCache);

        // 5. Seamless outer perimeter woodland beyond klagraz.map scroll borders (zero void edges!)
        BuildKlamathGrazingPerimeterWoodland(_klamathGrazingPropsNode);

        UpdateKlamathRoofOcclusion();
        RegisterKlamath3DFootprintBlockers(PrologueWorldMap.Grazing, grazingSolidBounds);

        GD.Print($"KLAMATH_GRAZING_3D_OK: tiles={_klamathGrazingPlan.TileCount} ({_klamathGrazingPlan.Indices.Length / 3} sculpted terrain tris), walls={_klamathGrazingWallPlan?.Runs.Length ?? 0}, roofs={_klamathRoofs.Count}, trees={_grazingTreeCount}, props={_grazingPropCount}, missing={_grazingMissingCount}.");
    }

    private void BuildKlamathGrazingTerrainMesh(KlamathGrazingPlan plan)
    {
        _klamathCanyonTerrainShader ??= _resources.Own(new Shader { Code = KlamathCanyonTerrainShaderCode });

        int vCount = plan.Positions.Length / 3;
        var verts = new Vector3[vCount];
        var norms = new Vector3[vCount];
        var uvs = new Vector2[vCount];
        var cols = new Color[vCount];
        for (int i = 0; i < vCount; i++)
        {
            verts[i] = new Vector3(plan.Positions[i * 3], plan.Positions[i * 3 + 1], plan.Positions[i * 3 + 2]);
            norms[i] = new Vector3(plan.Normals[i * 3], plan.Normals[i * 3 + 1], plan.Normals[i * 3 + 2]);
            uvs[i] = new Vector2(plan.Uvs[i * 2], plan.Uvs[i * 2 + 1]);
            cols[i] = new Color(
                plan.VertexColors[i * 4 + 0],
                plan.VertexColors[i * 4 + 1],
                plan.VertexColors[i * 4 + 2],
                plan.VertexColors[i * 4 + 3]);
        }

        ApplyAuthoredTerrainDeltaToMesh(verts, norms, plan.Indices);

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Tangent] = plan.Tangents;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Color] = cols;
        arrays[(int)Mesh.ArrayType.Index] = plan.Indices;

        var mesh = _worldResources.Own(new ArrayMesh());
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

        var mat = _worldResources.Own(new ShaderMaterial { Shader = _klamathCanyonTerrainShader });
        mat.SetShaderParameter("albedo_layers", _arroyoTerrainAlbedoArray!);
        mat.SetShaderParameter("normal_layers", _arroyoTerrainNormalArray!);
        mat.SetShaderParameter("orm_layers", _arroyoTerrainOrmArray!);
        mat.SetShaderParameter("world_uv_scale", 0.34f);
        BindKlamathStreetPbr(mat, "rubble", "KlaStreet_FO4Rubble");

        _klamathGrazingTerrain = new MeshInstance3D
        {
            Name = "KlamathGrazingShadedTerrain",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On
        };
        RegisterAuthoredTerrainMesh(
            _klamathGrazingTerrain, mat, ComputeVertexAabb(verts),
            new[] { "Pasture Dirt (Base)", "Rocky Gravel (R)", "Woodland Soil (G)", "Dark Mud/Scorch (B)" });
        _world.AddChild(_klamathGrazingTerrain);

        // Seamless wide outer earth skirt below Y=-0.38 so inspector zoom/pan never reveals void
        var skirtMesh = _worldResources.Own(new PlaneMesh { Size = new Vector2(280f, 280f) });
        var skirtMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("4c4237"),
            Roughness = 0.96f,
            Metallic = 0f
        });
        _klamathGrazingTerrain.AddChild(new MeshInstance3D
        {
            Name = "KlamathGrazingOuterSkirt",
            Mesh = skirtMesh,
            MaterialOverride = skirtMat,
            Position = new Vector3(0f, -0.38f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }

    private void BuildKlamathGrazingShack(
        Node3D root,
        IReadOnlyList<KlamathRoofCluster> roofClusters,
        Func<PreviewObject, string> wallArt,
        Func<PreviewObject, string> sceneryArt)
    {
        if (_layout == null) return;

        var spriteCache = new Dictionary<(string List, int Fid, int Rot), SpriteSilhouette?>();
        WallSegment[] ResolveFootprint(PreviewObject obj)
        {
            string list = obj.Kind == PreviewKind.Wall ? "art/walls/walls.lst" : "art/scenery/scenery.lst";
            string folder = obj.Kind == PreviewKind.Wall ? "art/walls/" : "art/scenery/";
            ObjectHeader h = obj.Source.Header;
            string art = ArtName(list, h.Fid & 0xFFF);
            var key = (list, h.Fid, h.Rotation);
            if (!spriteCache.TryGetValue(key, out SpriteSilhouette? sprite))
            {
                try { sprite = art.Length == 0 ? null : SpriteSilhouette.Decode(_artLists!.Read(folder + art), h.Rotation); }
                catch (Exception e) when (e is InvalidDataException or FileNotFoundException or KeyNotFoundException) { sprite = null; }
                spriteCache[key] = sprite;
            }
            int band = (obj.Kind == PreviewKind.Wall && KlamathWallBuilder.IsDoorJambArchArt(art)) ? 14 : 0;
            return sprite == null ? Array.Empty<WallSegment>() : WallFootprint.Of(sprite, h.Tile, h.X, h.Y, _layout.Origin, baseBand: band);
        }

        _klamathGrazingWallPlan = KlamathWallBuilder.Build(
            _layout.Objects,
            wallArt,
            sceneryArt,
            ResolveFootprint,
            roofClusters,
            _layout.Origin);

        var wallsNode = new Node3D { Name = "KlamathGrazingShackWalls" };
        _klamathGrazingWallsNode = wallsNode;
        root.AddChild(wallsNode);

        // Emit dual-sided sinusoidal corrugated metal/wood shack walls (includes WallCutout shader!)
        BuildKlamathWallMeshes(wallsNode, _klamathGrazingWallPlan);

        // Emit all 4 bolted corrugated shack corners (Kla_V2_Corner_ShackBolted.glb)
        var cornerBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        foreach (KlamathCornerJoint corner in _klamathGrazingWallPlan.Corners)
        {
            string? cAsset = KlamathSceneryCatalog.CornerModuleAsset(corner.Kind);
            if (cAsset == null || LoadArroyoAsset(cAsset) == null) continue;
            if (!cornerBatches.TryGetValue(cAsset, out var list))
                cornerBatches[cAsset] = list = new List<Transform3D>();
            list.Add(new Transform3D(new Basis(Vector3.Up, corner.YawRadians), Point(corner.Center, 0f)));
        }
        EmitKlamathMultiMeshBatches(wallsNode, cornerBatches, applyWallCutout: true, castShadow: true);

        // Bridge the open SW shack doorway (jdd1000/jdd1001 gap along West wall X=4.25, Z=13.41..15.65)
        // with weathered timber jamb posts + corrugated metal header lintel matching original FO2 klagraz.map!
        BuildKlamathGrazingDoorwayHeader(wallsNode, _klamathGrazingWallPlan);

        // Hide ALL provisional wall stand-in boxes on klagraz.map
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind == PreviewKind.Wall && _bodies.TryGetValue(obj.Source.Key, out StaticBody3D? wBody))
                SuppressAllKlamathBodyVisuals(wBody);
        }

        // Build fitted corrugated sheet shack roof & register in _klamathRoofs for automatic interior roof-hide!
        var roofsRoot = new Node3D { Name = "KlamathGrazingRoofs" };
        _klamathRoofsNode = roofsRoot;
        root.AddChild(roofsRoot);
        foreach (KlamathRoofCluster cluster in roofClusters)
        {
            var bldgNode = new Node3D { Name = cluster.Id };
            roofsRoot.AddChild(bldgNode);
            BuildKlamathFittedRoof(bldgNode, cluster, _klamathGrazingWallPlan, _layout.Origin);
            _klamathRoofs.Add(new KlamathRoofRegion(cluster, bldgNode));
        }
    }

    private void BuildKlamathGrazingDoorwayHeader(Node3D wallsNode, KlamathWallPlan wallPlan)
    {
        // Locate the collinear West-wall shack segments flanking the SW open doorway (Axis=Z, same Perp ~4.25m)
        KlamathWallRun[] westRuns = wallPlan.Runs
            .Where(r => r.Axis == WallAxis.Z && Math.Abs(r.Perp - (_klamathGrazingPlan?.Shack?.MinX ?? 4.25)) < 0.75)
            .OrderBy(r => r.From)
            .ToArray();
        if (westRuns.Length < 2) return;

        float wallH = (float)KlamathWallBuilder.ShackWallHeight;
        float lintelBottom = 2.18f;

        // Reuse the EXACT Klamath corrugated shack sheet PBR material & sinusoidal wall geometry for seamless walls!
        Material? corrMat = GetOrCreateWallCutoutMaterial(LoadKlamathWallPbrMaterial(
            "KlaWall_ShackCorrugated", new Color(0.95f, 0.93f, 0.91f),
            roughnessScale: 0.92f, metallic: 0.82f, normalScale: 1.10f, useMetallicMap: true, specular: 0.42f));
        Material? timberMat = GetOrCreateWallCutoutMaterial(_worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color(0.32f, 0.23f, 0.16f),
            Roughness = 0.94f,
            Metallic = 0.0f
        }));

        var sheetAccum = new WallMeshAccum();
        var frameAccum = new WallMeshAccum();

        for (int i = 0; i < westRuns.Length - 1; i++)
        {
            double gapStart = westRuns[i].To;
            double gapEnd = westRuns[i + 1].From;
            double gapLen = gapEnd - gapStart;
            if (gapLen < 1.10 || gapLen > 3.20) continue;

            float x = (float)((westRuns[i].Perp + westRuns[i + 1].Perp) * 0.5);
            float z0 = (float)gapStart - 0.06f;
            float z1 = (float)gapEnd + 0.06f;

            // Real 3D sinusoidal corrugated sheet header above doorway matching the flanking wall runs
            sheetAccum.AddSinusoidalCorrugatedWall(
                axisX: false, perp: x, a0: z0, a1: z1, y0: lintelBottom + 0.06f, y1: wallH,
                halfThick: 0.015f, waveAmp: 0.025f, wavePitch: 0.15f);

            // Weathered dark timber lintel beam across doorway top + flanking timber door jamb posts
            frameAccum.AddChamferedBox(x - 0.12f, x + 0.12f, lintelBottom - 0.02f, lintelBottom + 0.12f, z0 - 0.04f, z1 + 0.04f, bevel: 0.012f, emitBottom: true);
            frameAccum.AddChamferedBox(x - 0.11f, x + 0.11f, 0f, lintelBottom + 0.08f, (float)gapStart - 0.04f, (float)gapStart + 0.10f, bevel: 0.012f, emitBottom: false);
            frameAccum.AddChamferedBox(x - 0.11f, x + 0.11f, 0f, lintelBottom + 0.08f, (float)gapEnd - 0.10f, (float)gapEnd + 0.04f, bevel: 0.012f, emitBottom: false);
        }

        if (sheetAccum.HasGeometry)
        {
            wallsNode.AddChild(new MeshInstance3D
            {
                Name = "ShackDoorwayCorrugatedHeader",
                Mesh = _worldResources.Own(sheetAccum.Commit(generateTangents: true)),
                MaterialOverride = corrMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
        }
        if (frameAccum.HasGeometry)
        {
            wallsNode.AddChild(new MeshInstance3D
            {
                Name = "ShackDoorwayTimberFrame",
                Mesh = _worldResources.Own(frameAccum.Commit(generateTangents: true)),
                MaterialOverride = timberMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
        }
    }

    private ArrayMesh BuildKlamathGrazingGrassMesh(ResourceScope resources, int variant)
    {
        // Duplicate cleanly so Klamath Canyon's cached _goldenGrassMesh0/1 is NEVER double-mutated!
        ArrayMesh src = BuildGoldenDesertGrassMesh(resources, variant);
        var dupMesh = resources.Own((ArrayMesh)src.Duplicate());
        if (dupMesh.GetSurfaceCount() > 0 && dupMesh.SurfaceGetMaterial(0) is StandardMaterial3D std)
        {
            var muted = resources.Own((StandardMaterial3D)std.Duplicate());
            muted.AlbedoColor = new Color(
                std.AlbedoColor.R * 0.82f,
                std.AlbedoColor.G * 0.77f,
                std.AlbedoColor.B * 0.66f,
                std.AlbedoColor.A);
            dupMesh.SurfaceSetMaterial(0, muted);
        }
        return dupMesh;
    }

    private void BuildKlamathGrazingSceneryBatches(
        Node3D parent,
        Func<PreviewObject, string> sceneryArt,
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null || _klamathGrazingPlan == null) return;

        var batchesShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var batchesNoShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var foliageBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var grassA = new List<Transform3D>(768);
        var grassB = new List<Transform3D>(768);

        KlamathGrazingShackBounds? shack = _klamathGrazingPlan.Shack;

        GroundPoint ClampInsideShack(GroundPoint pos, float wallMarginX, float wallMarginZ = -1f)
        {
            if (shack == null || !shack.Contains(pos, margin: 0.45))
                return pos;
            float mz = wallMarginZ > 0f ? wallMarginZ : wallMarginX;
            double x = Math.Clamp(pos.X, shack.MinX + wallMarginX, shack.MaxX - wallMarginX);
            double z = Math.Clamp(pos.Z, shack.MinZ + mz, shack.MaxZ - mz);
            return new GroundPoint(x, z);
        }

        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind != PreviewKind.Scenery) continue;
            string art = sceneryArt(obj);
            KlamathGrazingPropSpec? spec = KlamathGrazingCatalog.TryResolveScenery(
                art, obj.Source.Header.Pid, obj.Source.Header.Tile, obj.Source.Offset);
            if (spec == null) continue;

            if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                SuppressAllKlamathBodyVisuals(body);

            if (spec.Category == KlamathGrazingPropCategory.SuppressOnly)
                continue;

            GroundPoint placePos = obj.Position;
            float groundY = _klamathGrazingPlan.SampleTerrainHeight(placePos);

            // Interior shack light emitter (PID 0x0200008D at hex 24126)
            if (spec.Category == KlamathGrazingPropCategory.LightSourceOnly)
            {
                var interiorLight = new OmniLight3D
                {
                    Name = $"GrazingShackLight_{obj.Source.Offset}",
                    Position = Point(placePos, groundY + 2.15f),
                    LightColor = new Color("ffbe78"),
                    LightEnergy = 0.52f,
                    OmniRange = 6.2f,
                    OmniAttenuation = 1.65f,
                    ShadowEnabled = false
                };
                parent.AddChild(interiorLight);
                _klamathLights.Add(interiorLight);
                _grazingPropCount++;
                continue;
            }

            // Wall-mounted torch inside the North corrugated shack wall (atorch3.frm @ 23526 -> real Tocha_Parede_atorch4.gltf!)
            if (spec.Category == KlamathGrazingPropCategory.WallTorch)
            {
                BuildKlamathGrazingWallTorch(parent, obj, placePos, shack, pickShapeCache);
                _grazingPropCount++;
                continue;
            }

            // Thick dark rising smoke column over the shack SW entrance fire pit (SMOKE01.frm @ 24935)
            if (spec.Category == KlamathGrazingPropCategory.SmokePlume)
            {
                GroundPoint firePos = FalloutGrid.HexCenter(KlamathGrazingCatalog.ShackCampfireTile) - _layout.Origin;
                float fy = _klamathGrazingPlan.SampleTerrainHeight(firePos);
                BuildKlamathGrazingSmokePlume(parent, Point(firePos, fy + 0.34f));
                _grazingPropCount++;
                continue;
            }

            // Hovering buzzing flies above Biological Goo (16501, 16694, 17300) & butchered Brahmin (23500)
            if (spec.Category == KlamathGrazingPropCategory.Flies)
            {
                BuildKlamathGrazingFlies(parent, Point(placePos, groundY + 0.58f), obj.Source.Offset);
                _grazingPropCount++;
                continue;
            }

            // Empty bottles & tin cans clutter (trash3.frm, PID 0x02000139 · FID 0x02000102):
            // authentic unmodified Fallout 4 empty beer/Nuka bottles & tin cans with full Layer 4 3D picking!
            if (spec.Category == KlamathGrazingPropCategory.BottlesAndCans)
            {
                if (shack != null && shack.Contains(placePos, margin: 0.20))
                {
                    placePos = ClampInsideShack(placePos, 0.42f);
                    groundY = _klamathGrazingPlan.SampleTerrainHeight(placePos);
                }
                BuildKlamathGrazingBottlesAndCans(parent, obj, placePos, spec.YawRadians, batchesShadow, pickShapeCache);
                _grazingPropCount++;
                continue;
            }

            // GPU-instanced tall golden Oregon pasture bunchgrass (weed01..04, 14, 24..26)
            if (spec.UseGoldenGrass)
            {
                int count = Math.Max(1, spec.GrassTuftCount);
                for (int g = 0; g < count; g++)
                {
                    float ang = spec.YawRadians + g * (Mathf.Tau / count) + HashFloat(obj.Source.Offset + g * 17, 11) * 0.45f;
                    float rad = count == 1 ? 0f : spec.GrassSpread * (0.55f + HashFloat(obj.Source.Offset + g * 31, 29) * 0.45f);
                    var gp = new GroundPoint(placePos.X + MathF.Cos(ang) * rad, placePos.Z + MathF.Sin(ang) * rad);
                    // Keep grass out of the corrugated shack interior floor
                    if (shack != null && shack.Contains(gp, margin: -0.10)) continue;
                    float gy = _klamathGrazingPlan.SampleTerrainHeight(gp);
                    float tw = spec.TargetWidth * (0.86f + HashFloat(obj.Source.Offset + g * 13, 41) * 0.28f);
                    float thMult = spec.TargetHeight * (0.90f + HashFloat(obj.Source.Offset + g * 23, 53) * 0.24f);
                    Transform3D gtf = GoldenGrassTransform(Point(gp, gy), tw, thMult, ang, sinkY: spec.SinkY);
                    if (((obj.Source.Header.Tile + g) & 1) == 0) grassA.Add(gtf);
                    else grassB.Add(gtf);
                }
                _grazingPropCount++;
                continue;
            }

            string stem = KlamathCanyonCatalog.NormalizeStem(art);

            // Authentic Fallout 4 Brahmin carcasses, exploded remains, bones & projected FO4 blood decals (Fo4GoreCatalog)!
            if (spec.GoreSet != null || spec.Category == KlamathGrazingPropCategory.BloodPool)
            {
                Fo4GoreSet goreSet = Fo4GoreCatalog.ByName(spec.GoreSet)
                    ?? Fo4GoreCatalog.BloodOnly(obj.Source.Header.Tile, spec.TargetWidth);
                Vector3 goreGround = Point(placePos, groundY);
                Aabb? goreBounds = null;
                Aabb? primaryPartBounds = null;
                bool ok = PlaceFo4GoreSet(goreSet, goreGround, spec.YawRadians, parent, batchesShadow, (partAsset, partTf) =>
                {
                    RegisterKlamath3DPickForAsset(parent, obj, "scenery", partAsset, partTf, pickShapeCache);
                    Aabb pb = TransformAabb(partAsset.Bounds, partTf);
                    primaryPartBounds ??= pb;
                    goreBounds = goreBounds.HasValue ? goreBounds.Value.Merge(pb) : pb;
                });
                if (!ok) _grazingMissingCount++;

                // BLOOD07 / BLOOD09 ("Blood with Bones"): add one extra wide spread pool around BonesForBlood01 so the clearing is soaked in blood!
                if (stem is "blood07" or "blood09")
                {
                    if (!PlaceFo4GoreSet(Fo4GoreCatalog.BloodOnly(obj.Source.Header.Tile + 7, spec.TargetWidth * 0.92f), goreGround, spec.YawRadians + 0.65f, parent, null))
                        _grazingMissingCount++;
                }

                // Pure FO4 blood decals have no 3D mesh parts: add a compact ground pick collider on Layer 4 for Rule 13!
                Aabb wbGore;
                if (primaryPartBounds.HasValue)
                {
                    wbGore = primaryPartBounds.Value;
                }
                else
                {
                    float bw = Math.Clamp(spec.TargetWidth * 0.65f, 0.75f, 1.85f);
                    var pickBody = new StaticBody3D
                    {
                        Name = $"Pick3DBlood_{obj.Source.Offset}",
                        CollisionLayer = KlamathPick3DLayer,
                        CollisionMask = 0,
                        Position = goreGround + new Vector3(0f, 0.07f, 0f)
                    };
                    pickBody.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(bw, 0.14f, bw) } });
                    parent.AddChild(pickBody);
                    _klamath3DPickBodies[pickBody.GetInstanceId()] = (obj, "scenery");
                    wbGore = new Aabb(goreGround - new Vector3(bw * 0.5f, 0f, bw * 0.5f), new Vector3(bw, 0.14f, bw));
                }

                _grazingPropCount++;
                Vector3 gPickCenter = new(wbGore.Position.X + wbGore.Size.X * 0.5f, groundY, wbGore.Position.Z + wbGore.Size.Z * 0.5f);
                float gPickRad = Math.Clamp(MathF.Max(wbGore.Size.X, wbGore.Size.Z) * 0.45f, 0.42f, 1.45f);
                var gInspRec = new KlamathInspectorProp(obj, wbGore, gPickCenter, spec.YawRadians, gPickRad, "scenery");
                _klamathInspectorPose[obj.Source.Key] = gInspRec;
                _klamathInspectorPicks.Add(gInspRec);
                continue;
            }

            // Coherent 3D shack interior placement: keep furniture & stoneware pots cleanly clear of corrugated walls!
            if (shack != null && shack.Contains(placePos, margin: 0.20)
                && spec.Category is KlamathGrazingPropCategory.Furniture or KlamathGrazingPropCategory.Clutter)
            {
                if (stem == "bed2")
                    placePos = ClampInsideShack(placePos, 0.88f, 1.15f);
                else
                {
                    float margin = stem == "table2" ? 0.56f : (spec.Category == KlamathGrazingPropCategory.Furniture ? 0.65f : 0.36f);
                    placePos = ClampInsideShack(placePos, margin);
                }
                groundY = _klamathGrazingPlan.SampleTerrainHeight(placePos);
            }

            ArroyoAsset? asset = LoadArroyoAsset(spec.AssetPath);
            if (asset == null)
            {
                _grazingMissingCount++;
                continue;
            }

            float scaleYMult = spec.ScaleYMult;
            float maxHoriz = Math.Max(0.01f, Math.Max(asset.Bounds.Size.X, asset.Bounds.Size.Z));
            float uniformScale = spec.PreserveNativeScale ? 1f : (spec.TargetWidth / maxHoriz);
            if (!spec.PreserveNativeScale && MathF.Abs(scaleYMult - 1f) < 0.001f
                && spec.TargetHeight > 0.01f && asset.Bounds.Size.Y > 0.01f)
            {
                float naturalH = asset.Bounds.Size.Y * uniformScale;
                scaleYMult = Math.Clamp(spec.TargetHeight / naturalH, 0.50f, 1.65f);
            }

            bool isTree = spec.Category is KlamathGrazingPropCategory.Tree or KlamathGrazingPropCategory.DeadTree;
            bool isFoliageCard = isTree || spec.Category is KlamathGrazingPropCategory.GreenShrub or KlamathGrazingPropCategory.DryBush;
            float tiltX = isTree ? (HashFloat(obj.Source.Offset, 71) - 0.5f) * 0.08f : 0f;
            float tiltZ = isTree ? (HashFloat(obj.Source.Offset, 83) - 0.5f) * 0.08f : 0f;

            var basis = new Basis(Vector3.Up, spec.YawRadians)
                * new Basis(Vector3.Right, tiltX)
                * new Basis(Vector3.Back, tiltZ);
            basis = basis.Scaled(new Vector3(uniformScale, uniformScale * scaleYMult, uniformScale));
            Vector3 anchor = new(
                asset.Bounds.Position.X + asset.Bounds.Size.X * 0.5f,
                asset.Bounds.Position.Y,
                asset.Bounds.Position.Z + asset.Bounds.Size.Z * 0.5f);
            float yOff = -spec.SinkY;
            var tf = new Transform3D(basis, Point(placePos, groundY + yOff) - basis * anchor);

            string effAssetPath = spec.AssetPath;
            ArroyoAsset effAsset = asset;
            bool effSolid = spec.SolidBlocker;
            float effShrink = isTree ? 0.02f : spec.BlockerShrink;
            bool effCastShadow = spec.CastShadow;
            bool effWallCutout = isFoliageCard;

            bool emitBatch = ResolveAuthoredPropPlacement(
                obj.Source.Key,
                "map_object",
                $"{spec.Category}_{obj.Source.Offset}",
                ref effAssetPath,
                ref effAsset,
                ref tf,
                ref effSolid,
                ref effShrink,
                ref effCastShadow,
                ref effWallCutout,
                out bool hiddenByOverride,
                sourceObject: obj);

            if (hiddenByOverride) continue;

            Aabb wb = TransformAabb(effAsset.Bounds, tf);

            if (emitBatch)
            {
                // Hero charred pasture tree (tree1 @ 17502): tint via TintCanyonCliffHierarchy + apply double-sided normal guard!
                if (stem == "tree1" && string.Equals(effAssetPath, spec.AssetPath, StringComparison.OrdinalIgnoreCase))
                {
                    string treeName = $"CharredPastureTree_{obj.Source.Offset}";
                    SpawnKlamathSingleNode(parent, treeName, effAsset, tf, castShadow: effCastShadow);
                    if (parent.GetNodeOrNull<Node3D>(treeName) is { } charredTree)
                    {
                        TintCanyonCliffHierarchy(charredTree, _worldResources, new Color(0.36f, 0.30f, 0.25f));
                        ApplyWallCutoutToNode(charredTree);
                    }
                }
                else
                {
                    // All authentic PBR assets (FO4 OldDoubleBed, F3 DinerTable04, Mirelurk_NestPile goo, dark Oregon trees) render with native textures!
                    // Double-sided foliage/trees go into foliageBatches (applyWallCutout: true) for normal hemisphere guard, specular cap & player cutout!
                    var dict = effWallCutout ? foliageBatches : (effCastShadow ? batchesShadow : batchesNoShadow);
                    if (!dict.TryGetValue(effAssetPath, out var list))
                        dict[effAssetPath] = list = new List<Transform3D>();
                    list.Add(tf);
                }
            }

            // Live HD flames & flickering warm firelight for the 3 woodfire.frm campfires (17304, 17903, 24735)!
            if (spec.Category == KlamathGrazingPropCategory.Campfire)
            {
                Vector3 fireWorld = Point(placePos, groundY + 0.14f);
                AttachTempleHdFire(parent, fireWorld, fireWorld, TempleFireKind.Campfire, obj.Source.Offset, _worldResources);
                var light = new OmniLight3D
                {
                    Name = $"GrazingFireLight_{obj.Source.Offset}",
                    Position = Point(placePos, groundY + 0.65f),
                    LightColor = new Color("ff8c38"),
                    LightEnergy = 1.95f,
                    OmniRange = 7.4f,
                    OmniAttenuation = 1.45f,
                    ShadowEnabled = false
                };
                parent.AddChild(light);
                _klamathLights.Add(light);
                RegisterTempleFlickerLight(light, TempleFireKind.Campfire, obj.Source.Offset);
            }

            if (isTree) _grazingTreeCount++;
            else _grazingPropCount++;

            // Rule 13: EVERY placed 3D object gets pixel-accurate Layer 4 3D mesh picking & Inspector pose at its REAL 3D bounds!
            RegisterKlamath3DPickForAsset(parent, obj, "scenery", effAsset, tf, pickShapeCache);
            Vector3 pickCenter = new(wb.Position.X + wb.Size.X * 0.5f, groundY, wb.Position.Z + wb.Size.Z * 0.5f);
            float pickRad = Math.Clamp(MathF.Max(wb.Size.X, wb.Size.Z) * 0.45f, 0.38f, 1.45f);
            var inspRec = new KlamathInspectorProp(obj, wb, pickCenter, spec.YawRadians, pickRad, "scenery");
            _klamathInspectorPose[obj.Source.Key] = inspRec;
            _klamathInspectorPicks.Add(inspRec);

            if (effSolid)
            {
                if (isTree && string.Equals(effAssetPath, spec.AssetPath, StringComparison.OrdinalIgnoreCase))
                    solidBounds.Add((new Aabb(new Vector3(pickCenter.X - 0.27f, groundY, pickCenter.Z - 0.27f), new Vector3(0.54f, 2.2f, 0.54f)), effShrink));
                else
                    solidBounds.Add((wb, effShrink));
            }
        }

        EmitKlamathMultiMeshBatches(parent, foliageBatches, applyWallCutout: true, castShadow: true);
        EmitKlamathMultiMeshBatches(parent, batchesShadow, applyWallCutout: false, castShadow: true);
        EmitKlamathMultiMeshBatches(parent, batchesNoShadow, applyWallCutout: false, castShadow: false);

        void EmitGrassBatch(string name, int variant, List<Transform3D> transforms)
        {
            if (transforms.Count == 0) return;
            ArrayMesh mesh = BuildKlamathGrazingGrassMesh(_worldResources, variant);
            var multi = _worldResources.Own(new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = mesh,
                InstanceCount = transforms.Count,
                VisibleInstanceCount = transforms.Count
            });
            for (int i = 0; i < transforms.Count; i++)
                SetMultiMeshInstanceTransform(multi, i, transforms[i]);
            parent.AddChild(new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = multi,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        EmitGrassBatch("GrazingGoldenGrass_A", 0, grassA);
        EmitGrassBatch("GrazingGoldenGrass_B", 1, grassB);
    }

    private void BuildKlamathGrazingItems(
        Node3D parent,
        Func<PreviewObject, string> itemArt,
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null || _klamathGrazingPlan == null) return;
        KlamathGrazingShackBounds? shack = _klamathGrazingPlan.Shack;

        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind != PreviewKind.Item) continue;
            int pid = obj.Source.Header.Pid;
            string stem = KlamathCanyonCatalog.NormalizeStem(itemArt(obj));

            // 1. Shack interior wooden bookcase container (bokcas6.frm, PID 0x00000040 @ hex 24323 — holds Meat Jerky)
            if (pid == KlamathGrazingCatalog.ShackBookcasePid || stem == "bokcas6")
            {
                ArroyoAsset? bcAsset = LoadArroyoAsset(KlamathGrazingCatalog.BookcaseAsset);
                if (bcAsset == null) { _grazingMissingCount++; continue; }

                // Snap flush against the East interior corrugated wall, facing West (-X) into the shack room
                GroundPoint bcPos = shack != null
                    ? new GroundPoint(shack.MaxX - 0.36, Math.Clamp(obj.Position.Z, shack.MinZ + 0.90, shack.MaxZ - 0.90))
                    : obj.Position;
                float gy = _klamathGrazingPlan.SampleTerrainHeight(bcPos);
                float yaw = -Mathf.Pi * 0.5f;
                Transform3D tf = GroundedTransform(bcAsset, Point(bcPos, gy), 1.48f, yaw, sinkY: 0.01f);
                SpawnKlamathSingleNode(parent, $"ShackBookcase_{obj.Source.Offset}", bcAsset, tf, castShadow: true);
                _grazingPropCount++;

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                {
                    SuppressAllKlamathBodyVisuals(body);
                    body.SetMeta("prop_model", true);
                }

                RegisterKlamath3DPickForAsset(parent, obj, "scenery", bcAsset, tf, pickShapeCache);
                Aabb wb = TransformAabb(bcAsset.Bounds, tf);
                Vector3 pickCenter = new(wb.Position.X + wb.Size.X * 0.5f, gy, wb.Position.Z + wb.Size.Z * 0.5f);
                var inspRec = new KlamathInspectorProp(obj, wb, pickCenter, yaw, 0.72f, "scenery");
                _klamathInspectorPose[obj.Source.Key] = inspRec;
                _klamathInspectorPicks.Add(inspRec);
                solidBounds.Add((wb, 0.12f));
            }
            // 2. Floor item RADSLIMB.FRM (PID 0x0000011D @ hex 23923 -> real FO4 RadscorpionReplaceClaw.glb!)
            // Placed coherently on the flat dirt floor inside the shack and attached inside _bodies[key] so picking it
            // up hides the 3D prop automatically via ShowWanderers while Layer 4 trimesh picking hits any part of the 3D claw!
            else if (pid == KlamathGrazingCatalog.RadscorpionLimbsPid || stem == "radslimb")
            {
                ArroyoAsset? clawAsset = LoadArroyoAsset(KlamathGrazingCatalog.RadscorpionLimbsAsset);
                if (clawAsset == null) { _grazingMissingCount++; continue; }

                GroundPoint limbsPos = shack != null
                    ? new GroundPoint(
                        Math.Clamp(obj.Position.X, shack.MinX + 0.55, shack.MaxX - 0.65),
                        Math.Clamp(obj.Position.Z, shack.MinZ + 0.55, shack.MaxZ - 0.55))
                    : obj.Position;
                float gy = _klamathGrazingPlan.SampleTerrainHeight(limbsPos);
                const float limbsYaw = 0.52f;
                Transform3D worldTf = GroundedTransform(clawAsset, Point(limbsPos, gy), 0.76f, limbsYaw, sinkY: 0.005f);

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                {
                    SuppressAllKlamathBodyVisuals(body);
                    body.SetMeta("prop_model", true);
                    Transform3D localTf = body.Transform.AffineInverse() * worldTf;
                    SpawnKlamathSingleNode(body, $"RadscorpionLimbs_{obj.Source.Offset}", clawAsset, localTf, castShadow: true);
                }
                else
                {
                    SpawnKlamathSingleNode(parent, $"RadscorpionLimbs_{obj.Source.Offset}", clawAsset, worldTf, castShadow: true);
                }
                _grazingPropCount++;

                RegisterKlamath3DPickForAsset(parent, obj, "scenery", clawAsset, worldTf, pickShapeCache);
                Aabb wb = TransformAabb(clawAsset.Bounds, worldTf);
                Vector3 pickCenter = new(wb.Position.X + wb.Size.X * 0.5f, gy, wb.Position.Z + wb.Size.Z * 0.5f);
                var inspRec = new KlamathInspectorProp(obj, wb, pickCenter, limbsYaw, 0.46f, "scenery");
                _klamathInspectorPose[obj.Source.Key] = inspRec;
                _klamathInspectorPicks.Add(inspRec);
            }
        }
    }

    private void BuildKlamathGrazingWallTorch(
        Node3D parent,
        PreviewObject obj,
        GroundPoint rawPos,
        KlamathGrazingShackBounds? shack,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        // Mount the real repository wall torch asset (Tocha_Parede_atorch4.gltf) flush on the interior face of the
        // North corrugated shack wall (hex 23526), protruding into the shack along +Z. Zero procedural geometry!
        double x = rawPos.X;
        double z = shack != null ? shack.MinZ + 0.08 : rawPos.Z;
        Vector3 wallPos = Point(new GroundPoint(x, z), 1.24f);

        var holder = new Node3D { Name = $"ShackWallTorch_{obj.Source.Offset}", Position = wallPos };
        parent.AddChild(holder);

        const float torchScale = 0.68f;
        Vector3 localFlamePos = new(0f, 0.93f * torchScale, 0.46f * torchScale);

        if (PropScene(KitTorch) is { } torchScene)
        {
            var model = torchScene.Instantiate<Node3D>();
            model.Scale = Vector3.One * torchScale;
            holder.AddChild(model);
            IgniteKitCoalBed(model, 3.8f, _worldResources);
            Vector3 chama = model.GetNodeOrNull<Node3D>("Tocha_Chama")?.Position ?? new Vector3(0f, 0.93f, 0.46f);
            localFlamePos = chama * torchScale;
        }
        else
        {
            _grazingMissingCount++;
        }

        Vector3 flameWorld = holder.Transform * localFlamePos;
        AttachTempleHdFire(holder, localFlamePos, flameWorld, TempleFireKind.Torch, obj.Source.Offset, _worldResources);

        var torchLight = new OmniLight3D
        {
            Name = $"ShackTorchLight_{obj.Source.Offset}",
            Position = flameWorld + new Vector3(0f, 0.12f, 0.18f),
            LightColor = new Color("ff9a44"),
            LightEnergy = 0.92f,
            OmniRange = 5.2f,
            OmniAttenuation = 1.60f,
            ShadowEnabled = false
        };
        parent.AddChild(torchLight);
        _klamathLights.Add(torchLight);
        RegisterTempleFlickerLight(torchLight, TempleFireKind.Torch, obj.Source.Offset);

        // Rule 13: register exact 3D mesh trimesh pick collider + Inspector pose right on the wall-mounted 3D torch!
        Aabb torchBounds = RegisterKlamath3DPickForNodeHierarchy(parent, obj, "scenery", holder, holder.Transform, pickShapeCache);
        if (torchBounds.Size.LengthSquared() < 0.0001f)
            torchBounds = new Aabb(wallPos + new Vector3(-0.18f, -0.22f, -0.08f), new Vector3(0.36f, 0.92f, 0.46f));
        Vector3 pickCenter = torchBounds.GetCenter();
        var inspRec = new KlamathInspectorProp(obj, torchBounds, pickCenter, 0f, 0.45f, "scenery");
        _klamathInspectorPose[obj.Source.Key] = inspRec;
        _klamathInspectorPicks.Add(inspRec);
    }

    private void BuildKlamathGrazingBottlesAndCans(
        Node3D parent,
        PreviewObject obj,
        GroundPoint centerPos,
        float clusterYaw,
        Dictionary<string, List<Transform3D>> batchesShadow,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_klamathGrazingPlan == null) return;

        // 5 real unmodified Fallout 4 empty bottles & tin cans matching trash3.frm (PID 0x02000139 · FID 0x02000102):
        // central upright Nuka bottle + upright tin can + 2 lying beer bottles + lying tin can, grounded cleanly on terrain.
        (string Path, float Dx, float Dz, float Height, bool Lying, float LocalYaw)[] pieces =
        {
            (KlamathGrazingCatalog.EmptyNukaBottleAsset,  0.00f,  0.00f, 0.34f, false, 0.35f),
            (KlamathGrazingCatalog.EmptyBeerBottleAsset,  0.16f, -0.10f, 0.36f, true,  0.72f),
            (KlamathGrazingCatalog.EmptyTinCan01Asset,   -0.17f,  0.09f, 0.19f, false, 1.45f),
            (KlamathGrazingCatalog.EmptyTinCan02Asset,    0.15f,  0.14f, 0.19f, true,  2.35f),
            (KlamathGrazingCatalog.EmptyBeerBottleAsset, -0.12f, -0.16f, 0.34f, true,  4.10f),
        };

        float cosY = MathF.Cos(clusterYaw);
        float sinY = MathF.Sin(clusterYaw);
        Aabb clusterBounds = default;
        bool hasBounds = false;

        foreach (var p in pieces)
        {
            ArroyoAsset? pieceAsset = LoadArroyoAsset(p.Path);
            if (pieceAsset == null)
            {
                _grazingMissingCount++;
                continue;
            }

            float wx = (float)centerPos.X + p.Dx * cosY - p.Dz * sinY;
            float wz = (float)centerPos.Z + p.Dx * sinY + p.Dz * cosY;
            float gy = _klamathGrazingPlan.SampleTerrainHeight(new GroundPoint(wx, wz));

            float scale = p.Height / Math.Max(0.01f, pieceAsset.Bounds.Size.Y);
            Basis basis = new Basis(Vector3.Up, clusterYaw + p.LocalYaw);
            if (p.Lying)
                basis *= new Basis(Vector3.Right, Mathf.Pi * 0.5f);
            basis = basis.Scaled(Vector3.One * scale);

            Aabb rotLocal = TransformAabb(pieceAsset.Bounds, new Transform3D(basis, Vector3.Zero));
            Vector3 origin = new(
                wx - (rotLocal.Position.X + rotLocal.Size.X * 0.5f),
                (gy - 0.004f) - rotLocal.Position.Y,
                wz - (rotLocal.Position.Z + rotLocal.Size.Z * 0.5f));
            var tf = new Transform3D(basis, origin);

            if (!batchesShadow.TryGetValue(p.Path, out var list))
                batchesShadow[p.Path] = list = new List<Transform3D>();
            list.Add(tf);

            // Rule 13: EVERY individual bottle and tin can registers its exact Layer 4 3D trimesh collider!
            RegisterKlamath3DPickForAsset(parent, obj, "scenery", pieceAsset, tf, pickShapeCache);
            Aabb wb = TransformAabb(pieceAsset.Bounds, tf);
            clusterBounds = hasBounds ? clusterBounds.Merge(wb) : wb;
            hasBounds = true;
        }

        if (hasBounds)
        {
            float baseGroundY = _klamathGrazingPlan.SampleTerrainHeight(centerPos);
            Vector3 pickCenter = new(
                clusterBounds.Position.X + clusterBounds.Size.X * 0.5f,
                baseGroundY,
                clusterBounds.Position.Z + clusterBounds.Size.Z * 0.5f);
            float pickRad = Math.Clamp(MathF.Max(clusterBounds.Size.X, clusterBounds.Size.Z) * 0.55f, 0.36f, 0.90f);
            var inspRec = new KlamathInspectorProp(obj, clusterBounds, pickCenter, clusterYaw, pickRad, "scenery");
            _klamathInspectorPose[obj.Source.Key] = inspRec;
            _klamathInspectorPicks.Add(inspRec);
        }
    }

    private void BuildKlamathGrazingSmokePlume(Node3D parent, Vector3 emitterPos)
    {
        // Procedural soft circular smoke cloud texture (smooth radial alpha falloff + wispy lobes, zero hard square edges!)
        const int sz = 64;
        var bytes = new byte[sz * sz * 4];
        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                float nx = (x + 0.5f) / sz * 2f - 1f;
                float ny = (y + 0.5f) / sz * 2f - 1f;
                float r = MathF.Sqrt(nx * nx + ny * ny);
                float puff = 1f - Math.Clamp((r - 0.12f) / 0.84f, 0f, 1f);
                puff = puff * puff * (3f - 2f * puff);
                float wisp = 0.78f + 0.22f * MathF.Sin(nx * 5.2f + ny * 3.7f) * MathF.Cos(ny * 4.8f - nx * 2.9f);
                float a = Math.Clamp(puff * wisp * 0.72f, 0f, 1f);
                int idx = (y * sz + x) * 4;
                bytes[idx + 0] = 34;
                bytes[idx + 1] = 31;
                bytes[idx + 2] = 29;
                bytes[idx + 3] = (byte)(a * 255f);
            }
        }
        using var img = Image.CreateFromData(sz, sz, false, Image.Format.Rgba8, bytes);
        var smokeTex = _worldResources.Own(ImageTexture.CreateFromImage(img));

        var colorRamp = _worldResources.Own(new Gradient());
        colorRamp.Offsets = new[] { 0.0f, 0.22f, 0.70f, 1.0f };
        colorRamp.Colors = new[]
        {
            new Color(0.14f, 0.13f, 0.12f, 0.0f),
            new Color(0.16f, 0.15f, 0.14f, 0.78f),
            new Color(0.22f, 0.20f, 0.19f, 0.45f),
            new Color(0.28f, 0.26f, 0.24f, 0.0f)
        };
        var rampTex = _worldResources.Own(new GradientTexture1D { Gradient = colorRamp });

        var procMat = _worldResources.Own(new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = 0.18f,
            Direction = new Vector3(0.06f, 1.0f, -0.04f),
            Spread = 14f,
            InitialVelocityMin = 0.44f,
            InitialVelocityMax = 0.76f,
            Gravity = new Vector3(0.04f, 0.12f, -0.03f),
            ScaleMin = 0.75f,
            ScaleMax = 1.45f,
            ColorRamp = rampTex
        });
        var puffMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoTexture = smokeTex,
            AlbedoColor = Colors.White,
            VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled
        });
        var quad = _worldResources.Own(new QuadMesh { Size = new Vector2(0.86f, 0.86f), Material = puffMat });

        parent.AddChild(new GpuParticles3D
        {
            Name = "ShackCampfireSmokePlume",
            Position = emitterPos,
            Amount = 26,
            Lifetime = 2.6,
            Preprocess = 2.6,
            ProcessMaterial = procMat,
            DrawPass1 = quad,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }

    private void BuildKlamathGrazingFlies(Node3D parent, Vector3 centerPos, int seed)
    {
        // Authentic Fallout 4 Base Game fly swarm flipbook (Meshes\Critters\Gnat\GnatSwarm01.nif -> Textures\Critters\GnatsAnim_d.dds):
        // 512x1024 8x8 (64-frame) animated sprite sheet of real buzzing flies with motion-blurred wings!
        Texture2D? flyTex = ResourceLoader.Load<Texture2D>(KlamathGrazingCatalog.FliesAnimTextureAsset);
        if (flyTex == null)
        {
            _grazingMissingCount++;
            return;
        }

        var alphaRamp = _worldResources.Own(new Gradient());
        alphaRamp.Offsets = new[] { 0.0f, 0.12f, 0.82f, 1.0f };
        alphaRamp.Colors = new[]
        {
            new Color(1f, 1f, 1f, 0.0f),
            new Color(1f, 1f, 1f, 1.0f),
            new Color(1f, 1f, 1f, 1.0f),
            new Color(1f, 1f, 1f, 0.0f)
        };
        var rampTex = _worldResources.Own(new GradientTexture1D { Gradient = alphaRamp });

        var procMat = _worldResources.Own(new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = 0.44f,
            Direction = new Vector3(0f, 1f, 0f),
            Spread = 180f,
            InitialVelocityMin = 0.14f,
            InitialVelocityMax = 0.34f,
            Gravity = Vector3.Zero,
            AngleMin = -180f,
            AngleMax = 180f,
            ScaleMin = 0.72f,
            ScaleMax = 1.15f,
            AnimSpeedMin = 1.8f,
            AnimSpeedMax = 2.8f,
            AnimOffsetMin = 0.0f,
            AnimOffsetMax = 1.0f,
            ColorRamp = rampTex,
            TurbulenceEnabled = true,
            TurbulenceNoiseStrength = 1.25f,
            TurbulenceNoiseScale = 3.8f,
            TurbulenceNoiseSpeedRandom = 0.5f
        });
        var flyMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoTexture = flyTex,
            AlbedoColor = Colors.White,
            VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            ParticlesAnimHFrames = 8,
            ParticlesAnimVFrames = 8,
            ParticlesAnimLoop = true,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled
        });
        // Each 64x128 cell of GnatsAnim_d.dds has a 1:2 aspect ratio (body + flapping wings blur)
        var quad = _worldResources.Own(new QuadMesh { Size = new Vector2(0.085f, 0.17f), Material = flyMat });
        parent.AddChild(new GpuParticles3D
        {
            Name = $"GrazingFlies_{seed}",
            Position = centerPos,
            Amount = 14,
            Lifetime = 1.6,
            Preprocess = 1.6,
            ProcessMaterial = procMat,
            DrawPass1 = quad,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }

    private void BuildKlamathGrazingPerimeterWoodland(Node3D parent)
    {
        if (_layout == null || _klamathGrazingPlan == null) return;

        // Extend the dark Oregon woodland seamlessly outside KLAGRAZ.MAP's Scroll Blocker rectangle
        // (OriginalScreen ScrMinX=3056..ScrMaxX=4352, ScrMinY=344..ScrMaxY=1184) while keeping SW exit trail clear!
        string[] treePaths =
        {
            KlamathCanyonCatalog.TreeAAsset,
            KlamathCanyonCatalog.TreeBAsset,
            KlamathCanyonCatalog.TreeCAsset
        };
        var extraTrees = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        void AddBorderTree(double sx, double sy, int seed)
        {
            // Never place extra trees inside the authored KLAGRAZ map content rectangle
            if (sx > 2880.0 && sx < 4415.0 && sy > 180.0 && sy < 1340.0) return;
            // Keep SW exit trail corridor clear
            if (sx < 3180.0 && sy > 1100.0 && sy < 1420.0) return;

            GroundPoint abs = MapScrollBounds.FromOriginalScreen(sx, sy);
            var local = new GroundPoint(abs.X - _layout.Origin.X, abs.Z - _layout.Origin.Z);
            float gy = _klamathGrazingPlan.SampleTerrainHeight(local);
            string path = treePaths[Math.Abs(seed) % treePaths.Length];
            ArroyoAsset? asset = LoadArroyoAsset(path);
            if (asset == null) return;
            float w = 2.55f + HashFloat(seed, 17) * 0.72f;
            float yaw = HashFloat(seed, 43) * Mathf.Tau;
            Transform3D tf = GroundedTransform(asset, Point(local, gy), w, yaw, sinkY: 0.14f, scaleYMult: 0.96f + HashFloat(seed, 59) * 0.22f);
            if (!extraTrees.TryGetValue(path, out var list))
                extraTrees[path] = list = new List<Transform3D>();
            list.Add(tf);
        }

        int s = 14101;
        for (double sx = 2620; sx <= 4880; sx += 64.0)
        {
            AddBorderTree(sx + (HashFloat(s++, 3) - 0.5) * 34.0, 150.0 - HashFloat(s++, 5) * 140.0, s);
            AddBorderTree(sx + (HashFloat(s++, 7) - 0.5) * 38.0, 1365.0 + HashFloat(s++, 9) * 150.0, s);
        }
        for (double sy = 140; sy <= 1380; sy += 54.0)
        {
            AddBorderTree(2845.0 - HashFloat(s++, 19) * 195.0, sy + (HashFloat(s++, 21) - 0.5) * 28.0, s);
            AddBorderTree(4435.0 + HashFloat(s++, 23) * 115.0, sy + (HashFloat(s++, 29) - 0.5) * 28.0, s);
            AddBorderTree(4565.0 + HashFloat(s++, 31) * 165.0, sy + (HashFloat(s++, 37) - 0.5) * 28.0, s);
        }

        EmitKlamathMultiMeshBatches(parent, extraTrees, applyWallCutout: true, castShadow: true);
    }

    private void ApplyKlamathGrazingFilterVisibility()
    {
        if (_klamathGrazingRoot == null || !IsInstanceValid(_klamathGrazingRoot)) return;
        _klamathGrazingRoot.Visible = ArchitectureActive;
        if (_klamathGrazingWallsNode != null && IsInstanceValid(_klamathGrazingWallsNode))
            _klamathGrazingWallsNode.Visible = ArchitectureActive && _hud.Filters["wall"];
        if (_klamathGrazingPropsNode != null && IsInstanceValid(_klamathGrazingPropsNode))
            _klamathGrazingPropsNode.Visible = ArchitectureActive && _hud.Filters["scenery"];
        UpdateKlamathRoofOcclusion();
    }

    /// <summary>
    /// End-to-end Godot presentation &amp; visual capture verification for Klamath Grazing Area 3D (--klamath-grazing-test).
    /// Launches directly into <c>KLAGRAZ.MAP</c> (Map 14), verifies sculpted woodland pasture terrain, corrugated Dunton
    /// shack + wall-snapped auto-hiding roof, 3D footprint collision blockers, interior items (bookcase &amp; Radscorpion
    /// Limbs), Torr/Duntons/Brahmin/Radscorpions, and captures multi-angle QA screenshots.
    /// </summary>
    private async Task CheckKlamathGrazingScene()
    {
        async Task Frames(int count = 4)
        {
            for (int i = 0; i < count; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        try
        {
            Assert(_campaign != null && _campaign.CurrentMap == PrologueWorldMap.Grazing,
                $"Klamath Grazing check did not start on Map 14 (got {_campaign?.CurrentMap}).");
            Assert(ArchitectureActive, "Klamath Grazing check requires ArchitectureActive (3D kit).");
            Assert(_klamathGrazingPlan != null && _klamathGrazingPlan.TileCount >= 2000 && _klamathGrazingPlan.Shack != null,
                $"Klamath Grazing plan incomplete: tiles={_klamathGrazingPlan?.TileCount}, shack={_klamathGrazingPlan?.Shack != null}.");
            KlamathGrazingPlan grazingPlan = _klamathGrazingPlan!;
            Assert(_grazingMissingCount == 0, $"Klamath Grazing missing {_grazingMissingCount} 3D assets.");
            Assert(_grazingTreeCount >= 500, $"Klamath Grazing tree count too low: {_grazingTreeCount}.");
            Assert(_klamathGrazingWallPlan != null && _klamathGrazingWallPlan.Runs.Length >= 5 && _klamathGrazingWallPlan.Corners.Length == 4,
                $"Klamath Grazing shack wall plan unexpected: runs={_klamathGrazingWallPlan?.Runs.Length}, corners={_klamathGrazingWallPlan?.Corners.Length}.");
            Assert(_klamathRoofs.Count == 1, $"Expected 1 corrugated shack roof cluster, got {_klamathRoofs.Count}.");

            // Verify critters (Brahmin, Radscorpions, Duntons) have real 3D models attached
            int brahminCount = _layout!.Objects.Count(o => o.Kind == PreviewKind.Critter
                && o.Source.Header.Pid == KlamathCreatureCatalog.WeakBrahminPid
                && _creatureModels.ContainsKey(o.Source.Key));
            int scorpCount = _layout.Objects.Count(o => o.Kind == PreviewKind.Critter
                && o.Source.Header.Pid == 0x01000005
                && _creatureModels.ContainsKey(o.Source.Key));
            Assert(brahminCount == 4 && scorpCount == 7,
                $"Expected 4 3D Brahmin & 7 3D Radscorpions on Grazing, got brahmin={brahminCount}, scorpions={scorpCount}.");

            // Verify shack interior doorway & item hexes remain walkable while solid boulders block!
            Assert(_navigation != null && _navigation.Walkable(KlamathGrazingCatalog.ShackDoorwayTile),
                $"Shack SW doorway hex {KlamathGrazingCatalog.ShackDoorwayTile} must remain walkable.");
            Assert(_navigation!.Walkable(KlamathGrazingCatalog.RadscorpionLimbsTile),
                $"Radscorpion Limbs hex {KlamathGrazingCatalog.RadscorpionLimbsTile} must remain walkable.");

            // Verify [O] Original Floor toggle yields cleanly and restores sculpted 3D pasture terrain
            SetOriginalFloor(true);
            await Frames(2);
            Assert(!KlamathGrazingTerrainActive && _klamathGrazingTerrain?.Visible == false,
                "Klamath Grazing 3D terrain did not yield to [O] original floor tiles.");
            SetOriginalFloor(false);
            await Frames(3);
            Assert(KlamathGrazingTerrainActive && _klamathGrazingTerrain?.Visible == true,
                "Klamath Grazing 3D terrain did not restore after [O] toggle.");

            // Verify walking into the corrugated shack automatically hides the shack roof!
            if (!_walkMode) ToggleWalkMode();
            await Frames(2);
            Assert(_klamathRoofs[0].Node.Visible, "Shack roof should be visible while player stands outside.");

            // Walk just inside the SW doorway of the shack (hex 24530) so roof auto-hides while bed & trash3 remain unobstructed!
            var routeIn = RequestWalk(24530);
            Assert(routeIn.Status == RouteStatus.Ready, $"Expected walkable route into shack (hex 24530), got {routeIn.Status}.");
            _walker!.Advance(2000);
            UpdateWalkerPosition();
            await Frames(3);
            Assert(!_klamathRoofs[0].Node.Visible, "Shack roof did not auto-hide when player walked inside the shack!");

            // Rule 13 automated 3D picking verification: clicking directly on the 3D meshes of shack wall torch,
            // Radscorpion Limbs, bookcase, square pedestal table, rotated bed, empty bottles/cans trash3, and biological goo
            // MUST pick each exact object in BOTH Inspector Mode and Normal Gameplay Mode without turning off 3D architecture!
            async Task AssertPick3D(string label, Func<PreviewObject, bool> match, float yawForView, float zoom = 11.5f)
            {
                PreviewObject target = _layout!.Objects.First(match);
                Assert(_klamathInspectorPose.TryGetValue(target.Source.Key, out KlamathInspectorProp? prop),
                    $"Missing 3D picking registration for {label} ({target.Source.Key}).");
                Vector3 center3D = prop!.WorldBounds.GetCenter();
                _yaw = yawForView;
                _camera.Size = zoom;
                _focus = new Vector3(center3D.X, 0f, center3D.Z);
                await Frames(4);
                Vector2 screenPt = _camera.UnprojectPosition(center3D);
                PreviewObject? inspHit = InspectorObjectAtScreen(screenPt);
                PreviewObject? gameHit = InteractionObjectAtScreen(screenPt);
                Assert(inspHit?.Source.Key == target.Source.Key,
                    $"3D Inspector pick failed for {label}: expected {target.Source.Key}, got {inspHit?.Source.Key ?? "null"}.");
                Assert(gameHit?.Source.Key == target.Source.Key,
                    $"3D Gameplay pick failed for {label}: expected {target.Source.Key}, got {gameHit?.Source.Key ?? "null"}.");
            }

            await AssertPick3D("ShackWallTorch (atorch3)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == KlamathGrazingCatalog.ShackWallTorchTile && o.Source.Header.Pid == 0x0200055D, DefaultIsometricYaw);
            await AssertPick3D("RadscorpionLimbs (item 62)", o => o.Kind == PreviewKind.Item && o.Source.Header.Pid == KlamathGrazingCatalog.RadscorpionLimbsPid, DefaultIsometricYaw);
            await AssertPick3D("ShackBookcase (bokcas6)", o => o.Kind == PreviewKind.Item && o.Source.Header.Pid == KlamathGrazingCatalog.ShackBookcasePid, DefaultIsometricYaw);
            await AssertPick3D("SquarePedestalTable (table2)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Pid == 0x0200012D, DefaultIsometricYaw + Mathf.Pi);
            await AssertPick3D("ShackBed (bed2)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Pid == 0x020000CF, DefaultIsometricYaw);
            await AssertPick3D("ShackTrashBottlesAndCans (trash3)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Pid == KlamathGrazingCatalog.BottlesTrashPid && o.Source.Header.Tile == 24328, DefaultIsometricYaw);
            await AssertPick3D("BiologicalGoo (mstr42)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Pid == 0x020002E2, DefaultIsometricYaw);
            await AssertPick3D("Fo4BrahminCarcass (dedbrom1)", o => o.Kind == PreviewKind.Scenery && KlamathCanyonCatalog.NormalizeStem(ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF)) == "dedbrom1", DefaultIsometricYaw, 13.0f);
            await AssertPick3D("Fo4BloodPool (blood02)", o => o.Kind == PreviewKind.Scenery && KlamathCanyonCatalog.NormalizeStem(ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF)) == "blood02", DefaultIsometricYaw, 11.5f);
            _yaw = DefaultIsometricYaw;
            await Frames(2);

            if (_capture != null)
            {
                SetNavigationGrid(false);
                _hud.SetInspectionVisible(false);
                if (_hud.Modular != null) _hud.Modular.Visible = false;

                KlamathGrazingShackBounds shack = grazingPlan.Shack!;
                GroundPoint shackCenter = new(shack.CenterX, shack.CenterZ);

                // 1. Shack interior closeup (NE view: torch, bed, bookcase, real FO4 RadscorpionClaw, pots)
                _yaw = DefaultIsometricYaw;
                _camera.Size = 11.5f;
                _focus = Point(shackCenter, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "shack-interior.png"));

                // 1b. Shack interior reverse view (SW corner closeup showing F3_DinerTable04 square 1-pedestal table!)
                _yaw = DefaultIsometricYaw + Mathf.Pi;
                _camera.Size = 11.5f;
                _focus = Point(shackCenter, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "shack-interior-sw.png"));
                _yaw = DefaultIsometricYaw;

                // Walk player back outside doorway so roof restores for exterior captures!
                var routeOut = RequestWalk(24737);
                Assert(routeOut.Status == RouteStatus.Ready, $"Expected walkable route out of shack (hex 24737), got {routeOut.Status}.");
                _walker.Advance(2000);
                UpdateWalkerPosition();
                await Frames(3);
                Assert(_klamathRoofs[0].Node.Visible, "Shack roof did not restore when player stepped back outside.");

                // 2. Hero Shack Exterior with corrugated roof, SW doorway lintel, smoking campfire & boulder flanks!
                _camera.Size = 16.5f;
                _focus = Point(new GroundPoint(shackCenter.X - 0.8, shackCenter.Z + 0.5), 0f);
                await Frames(5);
                await Capture(_capture);

                // 3. North Brahmin Pasture: 4 Brahmin, central charred dead tree (17502), 2 fire pits, pot, dung mounds & FO4 flies!
                GroundPoint pastureC = FalloutGrid.HexCenter(17100) - _layout.Origin;
                _camera.Size = 19.5f;
                _focus = Point(pastureC, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "pasture-north.png"));

                // 3b. Closeup of Biological Goo + Fallout 4 GnatsAnim buzzing flies (hex 16694)
                GroundPoint gooFliesC = FalloutGrid.HexCenter(16694) - _layout.Origin;
                _camera.Size = 8.0f;
                _focus = Point(gooFliesC, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "goo-flies-closeup.png"));

                // 4. NW Clearing: Chuck & Buck Dunton (16315/16517), rock outcrops & pine grove!
                GroundPoint nwC = FalloutGrid.HexCenter(16516) - _layout.Origin;
                _camera.Size = 16.5f;
                _focus = Point(nwC, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "torr-duntons-nw.png"));

                // 5. East Radscorpion Carnage Clearing: 7 Radscorpions, modular butchered Brahmin, BonesForBlood01 & heavy crimson blood!
                GroundPoint eastC = FalloutGrid.HexCenter(24302) - _layout.Origin;
                _camera.Size = 18.0f;
                _focus = Point(eastC, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "scorpions-east.png"));

                // 5b. Tight closeup of North carnage cluster (dedbrom1 torso+leg, dedbrom4 leg, dedbrom6 head, blood09 BonesForBlood01)
                GroundPoint carn1 = FalloutGrid.HexCenter(23501) - _layout.Origin;
                _camera.Size = 8.2f;
                _focus = Point(carn1, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "carnage-north-close.png"));

                // 5c. Tight closeup of South carnage cluster (blood07 BonesForBlood01 + dedbrom5 head) & DeadBrahmin01 (bone05 @ 27708)
                GroundPoint carn2 = FalloutGrid.HexCenter(25305) - _layout.Origin;
                _camera.Size = 6.5f;
                _focus = Point(carn2, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "carnage-south-close.png"));

                GroundPoint bone5C = FalloutGrid.HexCenter(27708) - _layout.Origin;
                _camera.Size = 5.2f;
                _focus = Point(bone5C, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "dead-brahmin1-close.png"));

                // 6. Full Panoramic Overview of entire Klamath Grazing Area!
                GroundPoint midAbs = MapScrollBounds.FromOriginalScreen(3704.0, 764.0);
                _camera.Size = 40.0f;
                _focus = Point(new GroundPoint(midAbs.X - _layout.Origin.X, midAbs.Z - _layout.Origin.Z), 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "overview.png"));

                // 7. Reverse / Side 3D Angle of Shack & East wall to verify zero backwards walls or floating geometry!
                _yaw = DefaultIsometricYaw + Mathf.Pi * 0.5f;
                _camera.Size = 16.0f;
                _focus = Point(shackCenter, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "shack-side3d.png"));

                _yaw = DefaultIsometricYaw;
            }

            GD.Print($"KLAMATH_GRAZING_TEST_OK: tiles={_klamathGrazingPlan!.TileCount}, trees={_grazingTreeCount}, props={_grazingPropCount}, shack_roof_autohide=true, brahmin={brahminCount}, scorpions={scorpCount}, missing={_grazingMissingCount}.");
        }
        catch (Exception ex)
        {
            GD.PushError($"KLAMATH_GRAZING_TEST_FAIL: {ex}");
            throw;
        }
    }
}
