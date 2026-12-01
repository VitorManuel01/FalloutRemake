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
/// Full 3D presentation layer for Klamath Trapping Grounds (<c>maps/klatrap.map</c>, Map 13 — Gecko Hunting Grounds &amp;
/// Whiskey Bob's Moonshine Still Shack):
/// <list type="bullet">
///   <item>High-resolution 4x4-per-tile sculpted 3D Oregon forest &amp; gecko hunting ground mesh (<c>KlamathTrappingBuilder</c>)
///   reusing <c>KlamathCanyonTerrainShaderCode</c> with strictly flat <c>Y = 0</c> architectural shack pad (<c>aft1004..1010</c>),
///   worn dirt trails, rocky boulder ridge talus, and dark woodland floor;</item>
///   <item>Hero Whiskey Bob's Corrugated Still Shack built via <c>KlamathWallBuilder</c> + <c>BuildKlamathWallMeshes</c> +
///   <c>BuildKlamathFittedRoof</c> (4 bolted corrugated corners, dual-sided corrugated/timber walls with <c>WallCutout</c>,
///   hinge-animated interactive wooden door <c>wdoor5.frm</c> at hex <c>20528</c>, auto-hiding corrugated metal roof,
///   authentic FO4 Nuka-World Moonshine Still <c>still.frm</c> at <c>20131</c>, wall-snapped North &amp; East bookcases,
///   quilted makeshift bedroll <c>bed4.frm</c>, grounded NW crates, pickupable Firewood logs &amp; FO4 Booze bottles);</item>
///   <item>GPU-instanced Klamath pine forest (<c>TREE7/8/9</c>) &amp; deadwood (<c>tree1/3/4/5/6</c>) with double-sided normal guard,
///   granite boulder ridges (<c>rock07..10</c>, <c>drock1..3/8</c>), cobbles, pebbles, green shrubs (<c>MARYJ01/02</c>), dry bushes,
///   golden woodland grass, bleached critter bone piles (<c>bone03.frm</c>, zero blood), rusted steel oil drums &amp; 2-drum stack,
///   car door leaning on barrel (<c>weed05</c>), buried tires (<c>weed08</c>/<c>tirs002</c>), snapped pipe (<c>trash4</c>), and FO4 bottles/cans;</item>
///   <item>Full Layer-4 3D mesh picking (Rule §13) and synchronized 3D footprint navigation blockers.</item>
/// </list>
/// </summary>
public partial class TemplePreview
{
    private bool _klamathTrappingTest;
    private MeshInstance3D? _klamathTrappingTerrain;
    private Node3D? _klamathTrappingRoot;
    private Node3D? _klamathTrappingWallsNode;
    private Node3D? _klamathTrappingPropsNode;
    private KlamathTrappingPlan? _klamathTrappingPlan;
    private KlamathWallPlan? _klamathTrappingWallPlan;
    private int _trappingPropCount, _trappingTreeCount, _trappingMissingCount;

    private bool KlamathTrappingTerrainActive => ArchitectureActive && !_useOriginalFloor
        && _klamathTrappingTerrain != null && IsInstanceValid(_klamathTrappingTerrain);

    private bool KlamathTrappingActive => ArchitectureActive && _klamathTrappingRoot != null && IsInstanceValid(_klamathTrappingRoot);

    private void ClearKlamathTrappingState()
    {
        _klamathTrappingTerrain = null;
        _klamathTrappingRoot = null;
        _klamathTrappingWallsNode = null;
        _klamathTrappingPropsNode = null;
        _klamathTrappingPlan = null;
        _klamathTrappingWallPlan = null;
        _trappingPropCount = _trappingTreeCount = _trappingMissingCount = 0;
    }

    private void BuildKlamathTrapping()
    {
        ClearKlamathTrappingState();
        if (_layout == null || _campaign == null || _map == null || !ArchitectureActive
            || !KlamathTrappingCatalog.IsKlamathTrappingMap(_campaign.CurrentMap))
            return;
        if (!EnsureArroyoTerrainTextures())
            return;

        string TileArt(int id) => ArtName("art/tiles/tiles.lst", id);
        string WallArt(PreviewObject o) => ArtName("art/walls/walls.lst", o.Source.Header.Fid & 0xFFF);
        string SceneryArt(PreviewObject o) => ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF);
        string ItemArt(PreviewObject o) => ArtName("art/items/items.lst", o.Source.Header.Fid & 0xFFF);

        // 1. Extract Whiskey Bob's Shack roof cluster from original KLATRAP.MAP roof tiles (ruf1000..2008; fom1000/jrt* filtered out!)
        MapLayer? elevLayer = _map.Prefix.Layers.FirstOrDefault(l => l.Elevation == _elevation);
        KlamathTerrainPlan roofQueryPlan = KlamathTerrainBuilder.Build(
            _campaign.CurrentMap,
            elevLayer,
            _layout.Floors,
            _layout.Origin,
            TileArt);

        // 2. Build Pure .NET sculpted 3D woodland terrain mesh (with strictly flat Y=0 shack pad!)
        _klamathTrappingPlan = KlamathTrappingBuilder.Build(
            _campaign.CurrentMap,
            _layout.Floors,
            _layout.Objects,
            roofQueryPlan.RoofClusters,
            _layout.Origin,
            TileArt,
            SceneryArt);

        if (_klamathTrappingPlan.Indices.Length > 0)
            BuildKlamathTrappingTerrainMesh(_klamathTrappingPlan);

        _klamathTrappingRoot = new Node3D { Name = "KlamathTrapping3D" };
        _world.AddChild(_klamathTrappingRoot);

        // 3. Build Hero Whiskey Bob's Corrugated Still Shack (walls, 4 bolted corners, hinged wooden door wdoor5, auto-hiding corrugated roof!)
        BuildKlamathTrappingShack(_klamathTrappingRoot, roofQueryPlan.RoofClusters, WallArt, SceneryArt);

        // 4. Build GPU-instanced Oregon pine forest, boulder ridges, Whiskey Bob's Moonshine Still, bleached bone piles, junk & interior items!
        _klamathTrappingPropsNode = new Node3D { Name = "KlamathTrappingProps" };
        _klamathTrappingRoot.AddChild(_klamathTrappingPropsNode);

        var trappingSolidBounds = new List<(Aabb Bounds, float ShrinkMargin)>();
        var pickShapeCache = new Dictionary<Mesh, Shape3D>();
        BuildKlamathTrappingSceneryBatches(_klamathTrappingPropsNode, SceneryArt, trappingSolidBounds, pickShapeCache);
        BuildKlamathTrappingItems(_klamathTrappingPropsNode, ItemArt, trappingSolidBounds, pickShapeCache);

        // 5. Seamless outer perimeter woodland beyond klatrap.map scroll borders (keeping North exit corridor open!)
        BuildKlamathTrappingPerimeterWoodland(_klamathTrappingPropsNode);

        UpdateKlamathRoofOcclusion();
        RegisterKlamath3DFootprintBlockers(PrologueWorldMap.TrappingCaves, trappingSolidBounds);

        GD.Print($"KLAMATH_TRAPPING_3D_OK: tiles={_klamathTrappingPlan.TileCount} ({_klamathTrappingPlan.Indices.Length / 3} sculpted terrain tris), walls={_klamathTrappingWallPlan?.Runs.Length ?? 0}, doors={_klamathDoors.Count}, roofs={_klamathRoofs.Count}, trees={_trappingTreeCount}, props={_trappingPropCount}, missing={_trappingMissingCount}.");
    }

    private void BuildKlamathTrappingTerrainMesh(KlamathTrappingPlan plan)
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

        _klamathTrappingTerrain = new MeshInstance3D
        {
            Name = "KlamathTrappingShadedTerrain",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On
        };
        _world.AddChild(_klamathTrappingTerrain);

        // Seamless wide outer earth skirt below Y=-0.38 so inspector zoom/pan never reveals void
        var skirtMesh = _worldResources.Own(new PlaneMesh { Size = new Vector2(280f, 280f) });
        var skirtMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("4c4237"),
            Roughness = 0.96f,
            Metallic = 0f
        });
        _klamathTrappingTerrain.AddChild(new MeshInstance3D
        {
            Name = "KlamathTrappingOuterSkirt",
            Mesh = skirtMesh,
            MaterialOverride = skirtMat,
            Position = new Vector3(0f, -0.38f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }

    private void BuildKlamathTrappingShack(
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

        _klamathTrappingWallPlan = KlamathWallBuilder.Build(
            _layout.Objects,
            wallArt,
            sceneryArt,
            ResolveFootprint,
            roofClusters,
            _layout.Origin);

        var wallsNode = new Node3D { Name = "KlamathTrappingShackWalls" };
        _klamathTrappingWallsNode = wallsNode;
        root.AddChild(wallsNode);

        // Emit dual-sided sinusoidal corrugated metal/wood shack walls (with WallCutout shader!)
        BuildKlamathWallMeshes(wallsNode, _klamathTrappingWallPlan);

        // Emit all 4 bolted corrugated shack corners (Kla_V2_Corner_ShackBolted.glb)
        var cornerBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        foreach (KlamathCornerJoint corner in _klamathTrappingWallPlan.Corners)
        {
            string? cAsset = KlamathSceneryCatalog.CornerModuleAsset(corner.Kind);
            if (cAsset == null || LoadArroyoAsset(cAsset) == null) continue;
            if (!cornerBatches.TryGetValue(cAsset, out var list))
                cornerBatches[cAsset] = list = new List<Transform3D>();
            list.Add(new Transform3D(new Basis(Vector3.Up, corner.YawRadians), Point(corner.Center, 0f)));
        }
        EmitKlamathMultiMeshBatches(wallsNode, cornerBatches, applyWallCutout: true, castShadow: true);

        // Build hinge-animated interactive wooden shack door (wdoor5.frm @ 20528, ziwoddor.int)
        var doorsNode = new Node3D { Name = "KlamathTrappingDoors" };
        _klamathDoorsNode = doorsNode;
        root.AddChild(doorsNode);
        var doorsByKey = _layout.Objects.Where(o => o.Kind == PreviewKind.Door).ToDictionary(o => o.Source.Key);
        foreach (KlamathDoorPlacement dp in _klamathTrappingWallPlan.Doors)
        {
            if (!doorsByKey.TryGetValue(dp.SourceKey, out PreviewObject? doorObj)) continue;
            string doorPath = KlamathSceneryCatalog.DoorAsset(dp.ArtName, dp.IsFenceGate);
            ArroyoAsset? asset = LoadArroyoAsset(doorPath);
            if (asset == null) { _trappingMissingCount++; continue; }

            var pivot = new Node3D { Name = $"KlaTrapDoor_{doorObj.Source.Offset}" };
            doorsNode.AddChild(pivot);

            float baseYaw = dp.Axis == WallAxis.X ? 0f : -Mathf.Pi * 0.5f;
            Vector3 hingeOffset = dp.Axis == WallAxis.X
                ? new Vector3(-(float)(dp.Width * 0.5), 0f, 0f)
                : new Vector3(0f, 0f, -(float)(dp.Width * 0.5));
            pivot.Position = Point(dp.Center, 0f) + hingeOffset;

            Vector3 sz = asset.Bounds.Size;
            bool meshLongZ = sz.Z > sz.X;
            float meshWidth = MathF.Max(0.05f, meshLongZ ? sz.Z : sz.X);
            float meshThick = MathF.Max(0.02f, meshLongZ ? sz.X : sz.Z);
            float meshHeight = MathF.Max(0.05f, sz.Y);

            float sx = (float)dp.Width / meshWidth;
            float sy = (float)dp.Height / meshHeight;
            float st = Math.Clamp(0.14f / meshThick, 0.45f, 1.45f);

            var leaf = new Node3D { Name = "Leaf" };
            pivot.AddChild(leaf);
            leaf.Position = new Vector3((float)(dp.Width * 0.5), 0f, 0f);

            float meshRot = meshLongZ ? Mathf.Pi * 0.5f : 0f;
            Vector3 scaleVec = meshLongZ ? new Vector3(st, sy, sx) : new Vector3(sx, sy, st);
            Vector3 centerOff = new(
                -(asset.Bounds.Position.X + sz.X * 0.5f),
                -asset.Bounds.Position.Y,
                -(asset.Bounds.Position.Z + sz.Z * 0.5f));
            Basis meshBasis = new Basis(Vector3.Up, meshRot) * Basis.FromScale(scaleVec);
            var meshRootTf = new Transform3D(meshBasis, Vector3.Zero)
                * new Transform3D(Basis.Identity, centerOff);

            foreach (ArroyoPart part in asset.Parts)
            {
                Material? rawDoorMat = part.Material ?? (part.Mesh.GetSurfaceCount() > 0 ? part.Mesh.SurfaceGetMaterial(0) : null);
                Material? doorMat = part.Material;
                if (rawDoorMat is BaseMaterial3D srcDoorMat)
                {
                    var dMat = _worldResources.Own((BaseMaterial3D)srcDoorMat.Duplicate());
                    float avgRgb = (srcDoorMat.AlbedoColor.R + srcDoorMat.AlbedoColor.G + srcDoorMat.AlbedoColor.B) / 3f;
                    dMat.AlbedoColor = new Color(avgRgb * 0.22f, avgRgb * 0.18f, avgRgb * 0.145f);
                    dMat.Roughness = MathF.Max(srcDoorMat.Roughness, 0.90f);
                    doorMat = dMat;
                }
                leaf.AddChild(new MeshInstance3D
                {
                    Mesh = part.Mesh,
                    MaterialOverride = doorMat,
                    Transform = meshRootTf * part.Transform,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On
                });
            }

            pivot.Rotation = new Vector3(0f, baseYaw, 0f);
            _klamathDoors[dp.SourceKey] = new KlamathDoorVisual(doorObj, pivot, baseYaw, dp.IsFenceGate);

            float halfW = (float)(dp.Width * 0.5);
            Vector3 dHalf = dp.Axis == WallAxis.X ? new Vector3(halfW, (float)(dp.Height * 0.5), 0.16f) : new Vector3(0.16f, (float)(dp.Height * 0.5), halfW);
            Vector3 dCenter = Point(dp.Center, (float)(dp.Height * 0.5));
            var doorPick = new KlamathInspectorProp(doorObj, new Aabb(dCenter - dHalf, dHalf * 2f), Point(dp.Center, 0f), baseYaw, MathF.Max(0.55f, halfW), "exit");
            _klamathInspectorPose[dp.SourceKey] = doorPick;
            _klamathInspectorPicks.Add(doorPick);
            if (_bodies.TryGetValue(dp.SourceKey, out StaticBody3D? dBody))
                SuppressAllKlamathBodyVisuals(dBody);
        }

        // Hide ALL provisional wall stand-in boxes on klatrap.map
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind == PreviewKind.Wall && _bodies.TryGetValue(obj.Source.Key, out StaticBody3D? wBody))
                SuppressAllKlamathBodyVisuals(wBody);
        }

        // Build warm packed-earth interior floor slab inside the shack matching aft1004..1010.frm
        if (_klamathTrappingPlan?.Shack is { } shackBounds)
        {
            BuildKlamathTrappingShackFloor(root, shackBounds);
        }

        // Build fitted corrugated sheet shack roof & register in _klamathRoofs for automatic interior roof-hide!
        var roofsRoot = new Node3D { Name = "KlamathTrappingRoofs" };
        _klamathRoofsNode = roofsRoot;
        root.AddChild(roofsRoot);
        foreach (KlamathRoofCluster cluster in roofClusters)
        {
            var bldgNode = new Node3D { Name = cluster.Id };
            roofsRoot.AddChild(bldgNode);
            BuildKlamathFittedRoof(bldgNode, cluster, _klamathTrappingWallPlan, _layout.Origin);
            _klamathRoofs.Add(new KlamathRoofRegion(cluster, bldgNode));
        }
    }

    private void BuildKlamathTrappingShackFloor(Node3D root, KlamathTrappingShackBounds shack)
    {
        // Subtle warm ochre-brown packed earth / wood-shaving floor pad inside Whiskey Bob's Shack matching aft1004..1010.frm!
        // Uses authentic Klamath terrain dirt PBR textures tinted cleanly to aft1005's warm amber-brown earth without z-fighting.
        float inset = 0.08f;
        float w = MathF.Max(0.5f, (float)(shack.MaxX - shack.MinX) - inset * 2f);
        float d = MathF.Max(0.5f, (float)(shack.MaxZ - shack.MinZ) - inset * 2f);
        var plane = _worldResources.Own(new PlaneMesh { Size = new Vector2(w, d) });
        var mat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color(0.60f, 0.48f, 0.32f),
            Roughness = 0.94f,
            Metallic = 0f,
            Uv1Scale = new Vector3(w * 0.48f, d * 0.48f, 1f)
        });
        Texture2D? dirtAlb = ResourceLoader.Load<Texture2D>("res://Assets/Arroyo/Overhaul/TerrainV2/ArroyoV2_Path_albedo.png");
        Texture2D? dirtNrm = ResourceLoader.Load<Texture2D>("res://Assets/Arroyo/Overhaul/TerrainV2/ArroyoV2_Path_normal.png");
        if (dirtAlb != null) mat.AlbedoTexture = dirtAlb;
        if (dirtNrm != null) { mat.NormalEnabled = true; mat.NormalTexture = dirtNrm; mat.NormalScale = 0.72f; }

        root.AddChild(new MeshInstance3D
        {
            Name = "WhiskeyBobShackFloorPad",
            Mesh = plane,
            MaterialOverride = mat,
            Position = new Vector3((float)shack.CenterX, 0.012f, (float)shack.CenterZ),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }

    private void BuildKlamathTrappingSceneryBatches(
        Node3D parent,
        Func<PreviewObject, string> sceneryArt,
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null || _klamathTrappingPlan == null) return;

        var batchesShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var batchesNoShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var foliageBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var grassA = new List<Transform3D>(768);
        var grassB = new List<Transform3D>(768);

        KlamathTrappingShackBounds? shack = _klamathTrappingPlan.Shack;

        GroundPoint ClampInsideShack(GroundPoint pos, float wallMarginX, float wallMarginZ = -1f)
        {
            if (shack == null || !shack.Contains(pos, margin: 0.35))
                return pos;
            float mz = wallMarginZ > 0f ? wallMarginZ : wallMarginX;
            double x = Math.Clamp(pos.X, shack.MinX + wallMarginX, shack.MaxX - wallMarginX);
            double z = Math.Clamp(pos.Z, shack.MinZ + mz, shack.MaxZ - mz);
            return new GroundPoint(x, z);
        }

        // Keep exterior barrels/crates/junk/trees cleanly outside the corrugated shack shell (Rule 4 & 5: zero wall clipping!)
        GroundPoint PushClearOfShackExterior(GroundPoint pos, float minClearance)
        {
            if (shack == null || shack.Contains(pos, margin: -0.15))
                return pos;
            if (!shack.Contains(pos, margin: minClearance))
                return pos;
            double dMinX = Math.Abs(pos.X - shack.MinX);
            double dMaxX = Math.Abs(pos.X - shack.MaxX);
            double dMinZ = Math.Abs(pos.Z - shack.MinZ);
            double dMaxZ = Math.Abs(pos.Z - shack.MaxZ);
            double best = Math.Min(Math.Min(dMinX, dMaxX), Math.Min(dMinZ, dMaxZ));
            if (best == dMinX) return new GroundPoint(shack.MinX - minClearance, pos.Z);
            if (best == dMaxX) return new GroundPoint(shack.MaxX + minClearance, pos.Z);
            if (best == dMinZ) return new GroundPoint(pos.X, shack.MinZ - minClearance);
            return new GroundPoint(pos.X, shack.MaxZ + minClearance);
        }

        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind != PreviewKind.Scenery) continue;
            string art = sceneryArt(obj);
            KlamathTrappingPropSpec? spec = KlamathTrappingCatalog.TryResolveScenery(
                art, obj.Source.Header.Pid, obj.Source.Header.Tile, obj.Source.Offset);
            if (spec == null) continue;

            if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                SuppressAllKlamathBodyVisuals(body);

            if (spec.Category == KlamathTrappingPropCategory.SuppressOnly)
                continue;

            GroundPoint placePos = obj.Position;
            float groundY = _klamathTrappingPlan.SampleTerrainHeight(placePos);

            // Interior shack light emitter (PID 0x0200008D at hex 20531)
            if (spec.Category == KlamathTrappingPropCategory.LightSourceOnly)
            {
                var interiorLight = new OmniLight3D
                {
                    Name = $"TrappingShackLight_{obj.Source.Offset}",
                    Position = Point(placePos, groundY + 2.35f),
                    LightColor = new Color("ffd49e"),
                    LightEnergy = 0.62f,
                    OmniRange = 8.4f,
                    OmniAttenuation = 1.45f,
                    ShadowEnabled = false
                };
                parent.AddChild(interiorLight);
                _klamathLights.Add(interiorLight);
                _trappingPropCount++;
                continue;
            }

            // Empty bottles & tin cans clutter (trash3.frm, PID 0x02000139): exact FO4 bottles & cans scatter per Rule 2!
            if (spec.Category == KlamathTrappingPropCategory.BottlesAndCans)
            {
                BuildKlamathTrappingBottlesAndCans(parent, obj, placePos, spec.YawRadians, batchesShadow, pickShapeCache);
                _trappingPropCount++;
                continue;
            }

            // Bleached critter bone piles (bone03.frm x14, ZERO blood — gecko hunting ground kills!)
            if (spec.Category == KlamathTrappingPropCategory.BonePile)
            {
                BuildKlamathTrappingBonePile(parent, obj, placePos, spec.YawRadians, spec.TargetWidth, batchesShadow, pickShapeCache);
                _trappingPropCount++;
                continue;
            }

            // GPU-instanced tall golden Oregon woodland bunchgrass (weed01..04, 24..26)
            if (spec.UseGoldenGrass)
            {
                int count = Math.Max(1, spec.GrassTuftCount);
                for (int g = 0; g < count; g++)
                {
                    float ang = spec.YawRadians + g * (Mathf.Tau / count) + HashFloat(obj.Source.Offset + g * 17, 11) * 0.45f;
                    float rad = count == 1 ? 0f : spec.GrassSpread * (0.55f + HashFloat(obj.Source.Offset + g * 31, 29) * 0.45f);
                    var gp = new GroundPoint(placePos.X + MathF.Cos(ang) * rad, placePos.Z + MathF.Sin(ang) * rad);
                    if (shack != null && shack.Contains(gp, margin: -0.08)) continue;
                    float gy = _klamathTrappingPlan.SampleTerrainHeight(gp);
                    float tw = spec.TargetWidth * (0.86f + HashFloat(obj.Source.Offset + g * 13, 41) * 0.28f);
                    float thMult = spec.TargetHeight * (0.90f + HashFloat(obj.Source.Offset + g * 23, 53) * 0.24f);
                    Transform3D gtf = GoldenGrassTransform(Point(gp, gy), tw, thMult, ang, sinkY: spec.SinkY);
                    if (((obj.Source.Header.Tile + g) & 1) == 0) grassA.Add(gtf);
                    else grassB.Add(gtf);
                }
                _trappingPropCount++;
                continue;
            }

            string stem = KlamathCanyonCatalog.NormalizeStem(art);

            // Coherent 3D shack interior & exterior seating (Rules 3, 4 & 5!)
            if (shack != null)
            {
                bool inside = shack.Contains(placePos, margin: 0.15);
                if (inside)
                {
                    if (spec.Category == KlamathTrappingPropCategory.Still)
                    {
                        // Whiskey Bob's Moonshine Still (hex 20131): sits cleanly inside north-center, right of North bookcase (19732)
                        placePos = ClampInsideShack(placePos, 0.72f, 0.78f);
                    }
                    else if (stem == "bed4")
                    {
                        // Makeshift ground bedroll (hex 20334): clear of West wall, NW crates, and central floor aisle
                        placePos = ClampInsideShack(placePos, 1.05f, 0.65f);
                    }
                    else if (stem == "boxes4")
                    {
                        // NW corner stacked wooden crates (hex 19935): tucked cleanly inside NW shack corner clear of North bookcase!
                        placePos = new GroundPoint(
                            Math.Max(placePos.X, shack.MinX + 0.66),
                            Math.Max(placePos.Z, shack.MinZ + 0.68));
                    }
                    // Seat strictly on top of WhiskeyBobShackFloorPad (Y = +0.012f) so bed4/still/crates never sink into the pad!
                    groundY = _klamathTrappingPlan.SampleTerrainHeight(placePos) + 0.012f;
                }
                else if (spec.Category is KlamathTrappingPropCategory.Clutter or KlamathTrappingPropCategory.Tree or KlamathTrappingPropCategory.DeadTree)
                {
                    float extClear = stem is "barrel" or "barrel2" or "barrel3" or "barrel4" ? 0.44f
                        : (stem is "weed05" or "weed08" ? 0.68f
                        : (spec.Category is KlamathTrappingPropCategory.Tree or KlamathTrappingPropCategory.DeadTree ? 0.62f : 0.48f));
                    placePos = PushClearOfShackExterior(placePos, extClear);
                    groundY = _klamathTrappingPlan.SampleTerrainHeight(placePos);
                }
            }

            ArroyoAsset? asset = LoadArroyoAsset(spec.AssetPath);
            if (asset == null)
            {
                _trappingMissingCount++;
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

            bool isTree = spec.Category is KlamathTrappingPropCategory.Tree or KlamathTrappingPropCategory.DeadTree;
            bool isFoliageCard = isTree || spec.Category is KlamathTrappingPropCategory.GreenShrub or KlamathTrappingPropCategory.DryBush;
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

            Aabb wb = TransformAabb(asset.Bounds, tf);

            if (spec.Category == KlamathTrappingPropCategory.Still)
            {
                // Hero Whiskey Bob's Moonshine Still (FO4 Nuka-World DLC04_ShineStill.nif): dedicated named node + subtle warm firebox ember glow!
                string stillName = $"WhiskeyBobStill_{obj.Source.Offset}";
                SpawnKlamathSingleNode(parent, stillName, asset, tf, castShadow: true);
                var emberLight = new OmniLight3D
                {
                    Name = $"StillFireboxGlow_{obj.Source.Offset}",
                    Position = Point(placePos, groundY + 0.45f) + new Vector3(0.05f, 0f, 0.42f),
                    LightColor = new Color("ff7e28"),
                    LightEnergy = 0.55f,
                    OmniRange = 3.4f,
                    OmniAttenuation = 1.85f,
                    ShadowEnabled = false
                };
                parent.AddChild(emberLight);
                _klamathLights.Add(emberLight);
                RegisterTempleFlickerLight(emberLight, TempleFireKind.Campfire, obj.Source.Offset);
            }
            else if (stem is "tree1" or "tree3")
            {
                string treeName = $"DeadWoodTree_{obj.Source.Offset}";
                SpawnKlamathSingleNode(parent, treeName, asset, tf, castShadow: true);
                if (parent.GetNodeOrNull<Node3D>(treeName) is { } deadTree)
                {
                    TintCanyonCliffHierarchy(deadTree, _worldResources, new Color(0.40f, 0.34f, 0.28f));
                    ApplyWallCutoutToNode(deadTree);
                }
            }
            else
            {
                // Double-sided trees/shrubs/bushes route through foliageBatches (applyWallCutout: true) for normal hemisphere guard!
                var dict = isFoliageCard ? foliageBatches : (spec.CastShadow ? batchesShadow : batchesNoShadow);
                if (!dict.TryGetValue(spec.AssetPath, out var list))
                    dict[spec.AssetPath] = list = new List<Transform3D>();
                list.Add(tf);
            }

            if (isTree) _trappingTreeCount++;
            else _trappingPropCount++;

            // Rule §13: pixel-accurate Layer-4 3D mesh picking & Inspector pose on EVERY placed 3D object!
            RegisterKlamath3DPickForAsset(parent, obj, "scenery", asset, tf, pickShapeCache);
            Vector3 pickCenter = new(wb.Position.X + wb.Size.X * 0.5f, groundY, wb.Position.Z + wb.Size.Z * 0.5f);
            float pickRad = Math.Clamp(MathF.Max(wb.Size.X, wb.Size.Z) * 0.45f, 0.38f, 1.45f);
            var inspRec = new KlamathInspectorProp(obj, wb, pickCenter, spec.YawRadians, pickRad, "scenery");
            _klamathInspectorPose[obj.Source.Key] = inspRec;
            _klamathInspectorPicks.Add(inspRec);

            if (spec.SolidBlocker)
            {
                if (isTree)
                    solidBounds.Add((new Aabb(new Vector3(pickCenter.X - 0.27f, groundY, pickCenter.Z - 0.27f), new Vector3(0.54f, 2.2f, 0.54f)), 0.02f));
                else
                    solidBounds.Add((wb, spec.BlockerShrink));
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
                multi.SetInstanceTransform(i, transforms[i]);
            parent.AddChild(new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = multi,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        EmitGrassBatch("TrappingGoldenGrass_A", 0, grassA);
        EmitGrassBatch("TrappingGoldenGrass_B", 1, grassB);
    }

    private void BuildKlamathTrappingBonePile(
        Node3D parent,
        PreviewObject obj,
        GroundPoint centerPos,
        float pileYaw,
        float targetWidth,
        Dictionary<string, List<Transform3D>> batchesShadow,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_klamathTrappingPlan == null) return;

        // Authentic bleached critter bone pile matching bone03.frm (ZERO blood decals — old sun-bleached gecko kills!):
        // composes BonesForBlood01.glb (scattered splintered bones/ribs) + BonesRibCagePelvis.glb + BonesSpine.glb.
        float scaleRef = Math.Clamp(targetWidth / 1.48f, 0.80f, 1.25f);
        (string Path, float Dx, float Dz, float Width, float LocalYaw)[] pieces =
        {
            (KlamathTrappingCatalog.BonesForBloodAsset,  0.00f,  0.00f, 1.18f * scaleRef, 0.00f),
            (KlamathTrappingCatalog.BonesRibCageAsset,   0.26f * scaleRef, -0.18f * scaleRef, 0.72f * scaleRef, 1.35f),
            (KlamathTrappingCatalog.BonesSpineAsset,    -0.28f * scaleRef,  0.22f * scaleRef, 0.58f * scaleRef, 2.70f),
        };

        float cosY = MathF.Cos(pileYaw);
        float sinY = MathF.Sin(pileYaw);
        Aabb clusterBounds = default;
        bool hasBounds = false;

        foreach (var p in pieces)
        {
            ArroyoAsset? boneAsset = LoadArroyoAsset(p.Path);
            if (boneAsset == null)
            {
                _trappingMissingCount++;
                continue;
            }

            float wx = (float)centerPos.X + p.Dx * cosY - p.Dz * sinY;
            float wz = (float)centerPos.Z + p.Dx * sinY + p.Dz * cosY;
            float gy = _klamathTrappingPlan.SampleTerrainHeight(new GroundPoint(wx, wz));
            Transform3D tf = GroundedTransform(boneAsset, new Vector3(wx, gy, wz), p.Width, pileYaw + p.LocalYaw, sinkY: 0.012f);

            if (!batchesShadow.TryGetValue(p.Path, out var list))
                batchesShadow[p.Path] = list = new List<Transform3D>();
            list.Add(tf);

            RegisterKlamath3DPickForAsset(parent, obj, "scenery", boneAsset, tf, pickShapeCache);
            Aabb wb = TransformAabb(boneAsset.Bounds, tf);
            clusterBounds = hasBounds ? clusterBounds.Merge(wb) : wb;
            hasBounds = true;
        }

        if (hasBounds)
        {
            float baseGroundY = _klamathTrappingPlan.SampleTerrainHeight(centerPos);
            Vector3 pickCenter = new(
                clusterBounds.Position.X + clusterBounds.Size.X * 0.5f,
                baseGroundY,
                clusterBounds.Position.Z + clusterBounds.Size.Z * 0.5f);
            float pickRad = Math.Clamp(MathF.Max(clusterBounds.Size.X, clusterBounds.Size.Z) * 0.50f, 0.42f, 1.15f);
            var inspRec = new KlamathInspectorProp(obj, clusterBounds, pickCenter, pileYaw, pickRad, "scenery");
            _klamathInspectorPose[obj.Source.Key] = inspRec;
            _klamathInspectorPicks.Add(inspRec);
        }
    }

    private void BuildKlamathTrappingBottlesAndCans(
        Node3D parent,
        PreviewObject obj,
        GroundPoint centerPos,
        float clusterYaw,
        Dictionary<string, List<Transform3D>> batchesShadow,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_klamathTrappingPlan == null) return;

        // Exact Rule 2 reuse of klagraz's 5 unmodified FO4 empty bottles & tin cans for trash3.frm (PID 0x02000139)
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
                _trappingMissingCount++;
                continue;
            }

            float wx = (float)centerPos.X + p.Dx * cosY - p.Dz * sinY;
            float wz = (float)centerPos.Z + p.Dx * sinY + p.Dz * cosY;
            float gy = _klamathTrappingPlan.SampleTerrainHeight(new GroundPoint(wx, wz));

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

            RegisterKlamath3DPickForAsset(parent, obj, "scenery", pieceAsset, tf, pickShapeCache);
            Aabb wb = TransformAabb(pieceAsset.Bounds, tf);
            clusterBounds = hasBounds ? clusterBounds.Merge(wb) : wb;
            hasBounds = true;
        }

        if (hasBounds)
        {
            float baseGroundY = _klamathTrappingPlan.SampleTerrainHeight(centerPos);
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

    private void BuildKlamathTrappingItems(
        Node3D parent,
        Func<PreviewObject, string> itemArt,
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null || _klamathTrappingPlan == null) return;
        KlamathTrappingShackBounds? shack = _klamathTrappingPlan.Shack;

        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind != PreviewKind.Item) continue;
            int pid = obj.Source.Header.Pid;
            string stem = KlamathCanyonCatalog.NormalizeStem(itemArt(obj));

            // 1. North wall wooden bookcase container (bokcas2.frm, PID 0x0000003D @ hex 19732 -> faces South +Z!)
            if (pid == KlamathTrappingCatalog.NorthBookcasePid || stem == "bokcas2")
            {
                ArroyoAsset? bcAsset = LoadArroyoAsset(KlamathTrappingCatalog.BookcaseBrokenAsset);
                if (bcAsset == null) { _trappingMissingCount++; continue; }

                GroundPoint bcPos = shack != null
                    ? new GroundPoint(Math.Clamp(obj.Position.X, shack.MinX + 1.35, shack.MaxX - 1.05), shack.MinZ + 0.34)
                    : obj.Position;
                float gy = _klamathTrappingPlan.SampleTerrainHeight(bcPos);
                const float yaw = 0f;
                Transform3D tf = GroundedTransform(bcAsset, Point(bcPos, gy + 0.012f), 1.36f, yaw, sinkY: 0.01f);
                SpawnKlamathSingleNode(parent, $"ShackNorthBookcase_{obj.Source.Offset}", bcAsset, tf, castShadow: true);
                _trappingPropCount++;

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                {
                    SuppressAllKlamathBodyVisuals(body);
                    body.SetMeta("prop_model", true);
                }

                RegisterKlamath3DPickForAsset(parent, obj, "item", bcAsset, tf, pickShapeCache);
                Aabb wb = TransformAabb(bcAsset.Bounds, tf);
                Vector3 pickCenter = new(wb.Position.X + wb.Size.X * 0.5f, gy, wb.Position.Z + wb.Size.Z * 0.5f);
                var inspRec = new KlamathInspectorProp(obj, wb, pickCenter, yaw, 0.70f, "item");
                _klamathInspectorPose[obj.Source.Key] = inspRec;
                _klamathInspectorPicks.Add(inspRec);
                solidBounds.Add((wb, 0.12f));
            }
            // 2. East wall wooden bookcase container (bokcas7.frm, PID 0x00000041 @ hex 21329 -> faces West -X!)
            else if (pid == KlamathTrappingCatalog.EastBookcasePid || stem == "bokcas7")
            {
                ArroyoAsset? bcAsset = LoadArroyoAsset(KlamathTrappingCatalog.BookcaseAsset);
                if (bcAsset == null) { _trappingMissingCount++; continue; }

                GroundPoint bcPos = shack != null
                    ? new GroundPoint(shack.MaxX - 0.34, Math.Clamp(obj.Position.Z, shack.MinZ + 0.90, shack.MaxZ - 0.90))
                    : obj.Position;
                float gy = _klamathTrappingPlan.SampleTerrainHeight(bcPos);
                const float yaw = -Mathf.Pi * 0.5f;
                Transform3D tf = GroundedTransform(bcAsset, Point(bcPos, gy + 0.012f), 1.36f, yaw, sinkY: 0.01f);
                SpawnKlamathSingleNode(parent, $"ShackEastBookcase_{obj.Source.Offset}", bcAsset, tf, castShadow: true);
                _trappingPropCount++;

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                {
                    SuppressAllKlamathBodyVisuals(body);
                    body.SetMeta("prop_model", true);
                }

                RegisterKlamath3DPickForAsset(parent, obj, "item", bcAsset, tf, pickShapeCache);
                Aabb wb = TransformAabb(bcAsset.Bounds, tf);
                Vector3 pickCenter = new(wb.Position.X + wb.Size.X * 0.5f, gy, wb.Position.Z + wb.Size.Z * 0.5f);
                var inspRec = new KlamathInspectorProp(obj, wb, pickCenter, yaw, 0.70f, "item");
                _klamathInspectorPose[obj.Source.Key] = inspRec;
                _klamathInspectorPicks.Add(inspRec);
                solidBounds.Add((wb, 0.12f));
            }
            // 3. Pickupable Firewood piles (firewood.frm, PID 0x0000011E @ 19932 & 20732 -> ArroyoFirewood.glb!)
            else if (pid == KlamathTrappingCatalog.FirewoodPid || stem == "firewood")
            {
                ArroyoAsset? woodAsset = LoadArroyoAsset(KlamathTrappingCatalog.FirewoodAsset);
                if (woodAsset == null) { _trappingMissingCount++; continue; }

                GroundPoint woodPos = shack != null
                    ? new GroundPoint(
                        Math.Clamp(obj.Position.X, shack.MinX + 0.55, shack.MaxX - 0.55),
                        Math.Clamp(obj.Position.Z, shack.MinZ + 0.65, shack.MaxZ - 0.55))
                    : obj.Position;
                float gy = _klamathTrappingPlan.SampleTerrainHeight(woodPos);
                float woodYaw = obj.Source.Header.Tile == KlamathTrappingCatalog.FirewoodTileA ? 0.52f : -0.44f;
                Transform3D worldTf = GroundedTransform(woodAsset, Point(woodPos, gy + 0.012f), 0.54f, woodYaw, sinkY: 0.008f, scaleYMult: 0.72f);

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                {
                    SuppressAllKlamathBodyVisuals(body);
                    body.SetMeta("prop_model", true);
                    Transform3D localTf = body.Transform.AffineInverse() * worldTf;
                    SpawnKlamathSingleNode(body, $"ShackFirewood_{obj.Source.Offset}", woodAsset, localTf, castShadow: true);
                }
                else
                {
                    SpawnKlamathSingleNode(parent, $"ShackFirewood_{obj.Source.Offset}", woodAsset, worldTf, castShadow: true);
                }
                _trappingPropCount++;

                RegisterKlamath3DPickForAsset(parent, obj, "item", woodAsset, worldTf, pickShapeCache);
                Aabb wb = TransformAabb(woodAsset.Bounds, worldTf);
                Vector3 pickCenter = new(wb.Position.X + wb.Size.X * 0.5f, gy, wb.Position.Z + wb.Size.Z * 0.5f);
                var inspRec = new KlamathInspectorProp(obj, wb, pickCenter, woodYaw, 0.42f, "item");
                _klamathInspectorPose[obj.Source.Key] = inspRec;
                _klamathInspectorPicks.Add(inspRec);
            }
            // 4. Pickupable Pre-War Booze bottles (beer.frm, PID 0x0000007D @ 20133 & 21135 -> FO4 BottleWhiskey01.nif!)
            else if (pid == KlamathTrappingCatalog.BoozePid || stem == "beer")
            {
                ArroyoAsset? bottleAsset = LoadArroyoAsset(KlamathTrappingCatalog.BoozeBottleAsset);
                if (bottleAsset == null) { _trappingMissingCount++; continue; }

                GroundPoint bottlePos = shack != null
                    ? new GroundPoint(
                        Math.Clamp(obj.Position.X, shack.MinX + 0.50, shack.MaxX - 0.50),
                        Math.Clamp(obj.Position.Z, shack.MinZ + 0.55, shack.MaxZ - 0.50))
                    : obj.Position;
                float gy = _klamathTrappingPlan.SampleTerrainHeight(bottlePos);
                float bottleYaw = obj.Source.Header.Tile == KlamathTrappingCatalog.BoozeTileA ? 0.38f : 1.85f;
                float scale = 0.36f / Math.Max(0.01f, bottleAsset.Bounds.Size.Y);
                Basis basis = new Basis(Vector3.Up, bottleYaw).Scaled(Vector3.One * scale);
                Vector3 anchor = new(
                    bottleAsset.Bounds.Position.X + bottleAsset.Bounds.Size.X * 0.5f,
                    bottleAsset.Bounds.Position.Y,
                    bottleAsset.Bounds.Position.Z + bottleAsset.Bounds.Size.Z * 0.5f);
                Transform3D worldTf = new(basis, Point(bottlePos, gy + 0.012f) - basis * anchor);

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                {
                    SuppressAllKlamathBodyVisuals(body);
                    body.SetMeta("prop_model", true);
                    Transform3D localTf = body.Transform.AffineInverse() * worldTf;
                    SpawnKlamathSingleNode(body, $"ShackBooze_{obj.Source.Offset}", bottleAsset, localTf, castShadow: true);
                }
                else
                {
                    SpawnKlamathSingleNode(parent, $"ShackBooze_{obj.Source.Offset}", bottleAsset, worldTf, castShadow: true);
                }
                _trappingPropCount++;

                RegisterKlamath3DPickForAsset(parent, obj, "item", bottleAsset, worldTf, pickShapeCache);
                Aabb wb = TransformAabb(bottleAsset.Bounds, worldTf);
                Vector3 pickCenter = new(wb.Position.X + wb.Size.X * 0.5f, gy, wb.Position.Z + wb.Size.Z * 0.5f);
                var inspRec = new KlamathInspectorProp(obj, wb, pickCenter, bottleYaw, 0.32f, "item");
                _klamathInspectorPose[obj.Source.Key] = inspRec;
                _klamathInspectorPicks.Add(inspRec);
            }
        }
    }

    private void BuildKlamathTrappingPerimeterWoodland(Node3D parent)
    {
        if (_layout == null || _klamathTrappingPlan == null) return;

        // Extend the dark Oregon woodland seamlessly outside KLATRAP.MAP's Scroll Blocker rectangle
        // (OriginalScreen ScrMinX=3168..ScrMaxX=4592, ScrMinY=44..ScrMaxY=1088) while keeping the North exit grid clear!
        string[] treePaths =
        {
            KlamathCanyonCatalog.TreeAAsset,
            KlamathCanyonCatalog.TreeBAsset,
            KlamathCanyonCatalog.TreeCAsset
        };
        var extraTrees = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        void AddBorderTree(double sx, double sy, int seed)
        {
            // Never place extra trees inside the authored KLATRAP map content rectangle
            if (sx > 2980.0 && sx < 4760.0 && sy > -90.0 && sy < 1230.0) return;
            // Keep North exit grid corridor (top center) open so exit to Downtown reads cleanly
            if (sy < 120.0 && sx > 3520.0 && sx < 4240.0) return;

            GroundPoint abs = MapScrollBounds.FromOriginalScreen(sx, sy);
            var local = new GroundPoint(abs.X - _layout.Origin.X, abs.Z - _layout.Origin.Z);
            float gy = _klamathTrappingPlan.SampleTerrainHeight(local);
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

        int s = 13101;
        for (double sx = 2720; sx <= 5060; sx += 64.0)
        {
            AddBorderTree(sx + (HashFloat(s++, 3) - 0.5) * 34.0, -110.0 - HashFloat(s++, 5) * 140.0, s);
            AddBorderTree(sx + (HashFloat(s++, 7) - 0.5) * 38.0, 1255.0 + HashFloat(s++, 9) * 150.0, s);
        }
        for (double sy = -110; sy <= 1260; sy += 56.0)
        {
            AddBorderTree(2945.0 - HashFloat(s++, 19) * 195.0, sy + (HashFloat(s++, 21) - 0.5) * 28.0, s);
            AddBorderTree(4790.0 + HashFloat(s++, 23) * 115.0, sy + (HashFloat(s++, 29) - 0.5) * 28.0, s);
            AddBorderTree(4920.0 + HashFloat(s++, 31) * 165.0, sy + (HashFloat(s++, 37) - 0.5) * 28.0, s);
        }

        EmitKlamathMultiMeshBatches(parent, extraTrees, applyWallCutout: true, castShadow: true);
    }

    private void ApplyKlamathTrappingFilterVisibility()
    {
        if (_klamathTrappingRoot == null || !IsInstanceValid(_klamathTrappingRoot)) return;
        _klamathTrappingRoot.Visible = ArchitectureActive;
        if (_klamathTrappingWallsNode != null && IsInstanceValid(_klamathTrappingWallsNode))
            _klamathTrappingWallsNode.Visible = ArchitectureActive && _hud.Filters["wall"];
        if (_klamathTrappingPropsNode != null && IsInstanceValid(_klamathTrappingPropsNode))
            _klamathTrappingPropsNode.Visible = ArchitectureActive && _hud.Filters["scenery"];
        if (_klamathDoorsNode != null && IsInstanceValid(_klamathDoorsNode))
            _klamathDoorsNode.Visible = ArchitectureActive && _hud.Filters["exit"];
        UpdateKlamathRoofOcclusion();
    }

    /// <summary>
    /// End-to-end Godot presentation &amp; visual capture verification for Klamath Trapping Grounds 3D (--klamath-trapping-test).
    /// Launches directly into <c>KLATRAP.MAP</c> (Map 13), verifies sculpted Oregon woodland terrain, Whiskey Bob's Still Shack
    /// (corrugated walls, 4 bolted corners, hinged interactive wooden door <c>wdoor5.frm</c>, auto-hiding roof), authentic FO4
    /// Nuka-World Moonshine Still, interior bookcases/Firewood/Booze/bedroll, all 13 rigged 3D Geckos, zero unmapped FRMs,
    /// Rule §13 Layer-4 3D picking, and captures multi-angle QA screenshots for side-by-side GECKO verification.
    /// </summary>
    private async Task CheckKlamathTrappingScene()
    {
        async Task Frames(int count = 4)
        {
            for (int i = 0; i < count; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        try
        {
            Assert(_campaign != null && _campaign.CurrentMap == PrologueWorldMap.TrappingCaves,
                $"Klamath Trapping check did not start on Map 13 (got {_campaign?.CurrentMap}).");
            Assert(ArchitectureActive, "Klamath Trapping check requires ArchitectureActive (3D kit).");
            Assert(_klamathTrappingPlan != null && _klamathTrappingPlan.TileCount >= 2400 && _klamathTrappingPlan.Shack != null,
                $"Klamath Trapping plan incomplete: tiles={_klamathTrappingPlan?.TileCount}, shack={_klamathTrappingPlan?.Shack != null}.");
            KlamathTrappingPlan trappingPlan = _klamathTrappingPlan!;
            Assert(_trappingMissingCount == 0, $"Klamath Trapping missing {_trappingMissingCount} 3D assets.");
            Assert(_trappingTreeCount >= 150, $"Klamath Trapping tree count too low: {_trappingTreeCount}.");
            Assert(_klamathTrappingWallPlan != null && _klamathTrappingWallPlan.Runs.Length >= 4 && _klamathTrappingWallPlan.Corners.Length == 4,
                $"Klamath Trapping shack wall plan unexpected: runs={_klamathTrappingWallPlan?.Runs.Length}, corners={_klamathTrappingWallPlan?.Corners.Length}.");
            Assert(_klamathDoors.Count == 1, $"Expected 1 hinged wooden door (wdoor5) on Whiskey Bob's Shack, got {_klamathDoors.Count}.");
            Assert(_klamathRoofs.Count == 1, $"Expected 1 corrugated shack roof cluster, got {_klamathRoofs.Count}.");

            // Verify zero unmapped non-block scenery FRMs on KLATRAP.MAP
            var unmappedFrms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PreviewObject obj in _layout!.Objects)
            {
                if (obj.Kind != PreviewKind.Scenery) continue;
                string art = ArtName("art/scenery/scenery.lst", obj.Source.Header.Fid & 0xFFF);
                if (KlamathTrappingCatalog.TryResolveScenery(art, obj.Source.Header.Pid, obj.Source.Header.Tile, obj.Source.Offset) == null)
                    unmappedFrms.Add(art);
            }
            Assert(unmappedFrms.Count == 0, $"Klamath Trapping has {unmappedFrms.Count} unmapped scenery FRMs: {string.Join(", ", unmappedFrms)}");

            // Verify all 13 Geckos (7 Little, 2 Tough Lil, 4 Golden) have real rigged 3D models attached
            int littleGeckos = _layout.Objects.Count(o => o.Kind == PreviewKind.Critter
                && (o.Source.Header.Pid == KlamathTrappingCatalog.LittleGeckoPid || o.Source.Header.Pid == KlamathTrappingCatalog.ToughLilGeckoPid)
                && _creatureModels.ContainsKey(o.Source.Key));
            int goldenGeckos = _layout.Objects.Count(o => o.Kind == PreviewKind.Critter
                && o.Source.Header.Pid == KlamathTrappingCatalog.GoldenGeckoPid
                && _creatureModels.ContainsKey(o.Source.Key));
            Assert(littleGeckos == 9 && goldenGeckos == 4,
                $"Expected 9 Little/Tough Geckos & 4 Golden Geckos with 3D rigs, got little={littleGeckos}, golden={goldenGeckos}.");

            // Verify [O] Original Floor toggle yields cleanly and restores sculpted 3D woodland terrain
            SetOriginalFloor(true);
            await Frames(2);
            Assert(!KlamathTrappingTerrainActive && _klamathTrappingTerrain?.Visible == false,
                "Klamath Trapping 3D terrain did not yield to [O] original floor tiles.");
            SetOriginalFloor(false);
            await Frames(3);
            Assert(KlamathTrappingTerrainActive && _klamathTrappingTerrain?.Visible == true,
                "Klamath Trapping 3D terrain did not restore after [O] toggle.");

            // Open the interactive shack wooden door (wdoor5 @ 20528) and walk inside so the shack roof auto-hides!
            if (!_walkMode) ToggleWalkMode();
            await Frames(2);
            Assert(_klamathRoofs[0].Node.Visible, "Shack roof should be visible while player stands outside.");

            PreviewObject shackDoor = _layout.Objects.First(o => o.Kind == PreviewKind.Door && o.Source.Header.Tile == KlamathTrappingCatalog.ShackDoorTile);
            // Walk up to the East side of the shack door (hex 20527), open the hinged wooden door via UseDoor, then walk inside!
            var routeToDoor = RequestWalk(20527);
            Assert(routeToDoor.Status == RouteStatus.Ready, $"Expected walkable route to East shack door (hex 20527), got {routeToDoor.Status}.");
            _walker!.Advance(12000);
            UpdateWalkerPosition();
            await Frames(3);
            Assert(_klamathRoofs[0].Node.Visible, "Shack roof should remain visible outside the shack doorway.");

            DoorUseStatus doorStatus = UseDoor(shackDoor.Source.Key);
            Assert(doorStatus == DoorUseStatus.Ready && _doors!.Get(shackDoor.Source.Key)?.IsOpen == true,
                $"Expected shack wooden door (wdoor5) to open via UseDoor, got status={doorStatus}, isOpen={_doors?.Get(shackDoor.Source.Key)?.IsOpen}.");
            await Frames(3);
            Assert(_navigation != null && _navigation.Walkable(KlamathTrappingCatalog.ShackDoorTile),
                $"Opened shack door hex {KlamathTrappingCatalog.ShackDoorTile} must be walkable.");

            // Walk just inside the East doorway of Whiskey Bob's Shack (hex 20531) so roof auto-hides!
            var routeIn = RequestWalk(20531);
            Assert(routeIn.Status == RouteStatus.Ready, $"Expected walkable route into shack (hex 20531), got {routeIn.Status}.");
            _walker!.Advance(5000);
            UpdateWalkerPosition();
            await Frames(3);
            Assert(!_klamathRoofs[0].Node.Visible, "Shack roof did not auto-hide when player walked inside Whiskey Bob's Shack!");

            // Rule §13 automated 3D picking verification in BOTH Inspector Mode and Gameplay Mode!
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

            await AssertPick3D("WhiskeyBobStill (still.frm)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Pid == KlamathTrappingCatalog.StillPid, DefaultIsometricYaw);
            await AssertPick3D("NorthBookcase (bokcas2)", o => o.Kind == PreviewKind.Item && o.Source.Header.Pid == KlamathTrappingCatalog.NorthBookcasePid, DefaultIsometricYaw);
            await AssertPick3D("EastBookcase (bokcas7)", o => o.Kind == PreviewKind.Item && o.Source.Header.Pid == KlamathTrappingCatalog.EastBookcasePid, DefaultIsometricYaw);
            await AssertPick3D("FirewoodA (19932)", o => o.Kind == PreviewKind.Item && o.Source.Header.Pid == KlamathTrappingCatalog.FirewoodPid && o.Source.Header.Tile == KlamathTrappingCatalog.FirewoodTileA, DefaultIsometricYaw, 9.5f);
            await AssertPick3D("FirewoodB (20732)", o => o.Kind == PreviewKind.Item && o.Source.Header.Pid == KlamathTrappingCatalog.FirewoodPid && o.Source.Header.Tile == KlamathTrappingCatalog.FirewoodTileB, DefaultIsometricYaw, 9.5f);
            await AssertPick3D("BoozeA (20133)", o => o.Kind == PreviewKind.Item && o.Source.Header.Pid == KlamathTrappingCatalog.BoozePid && o.Source.Header.Tile == KlamathTrappingCatalog.BoozeTileA, DefaultIsometricYaw, 9.0f);
            await AssertPick3D("MakeshiftBed (bed4)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Pid == KlamathTrappingCatalog.ShackBedPid, DefaultIsometricYaw);
            await AssertPick3D("InteriorCrates (boxes4 @ 19935)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == KlamathTrappingCatalog.ShackBoxesTile && o.Source.Header.Pid == 0x020000DF, DefaultIsometricYaw);
            await AssertPick3D("MetalBarrel (barrel @ 19721)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 19721 && o.Source.Header.Pid == 0x02000001, DefaultIsometricYaw);
            await AssertPick3D("StackedBarrels (barrel4 @ 21732)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 21732 && o.Source.Header.Pid == 0x0200018E, DefaultIsometricYaw + Mathf.Pi * 0.45f);
            await AssertPick3D("BarrelCarDoor (weed05 @ 20542)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 20542 && o.Source.Header.Pid == 0x0200006A, DefaultIsometricYaw);
            await AssertPick3D("SnappedPipe (trash4 @ 19921)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 19921 && o.Source.Header.Pid == 0x0200013A, DefaultIsometricYaw, 9.5f);
            await AssertPick3D("BleachedBonePile (bone03 @ 20890)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 20890 && o.Source.Header.Pid == 0x02000054, DefaultIsometricYaw, 10.5f);

            _yaw = DefaultIsometricYaw;
            await Frames(2);

            if (_capture != null)
            {
                SetNavigationGrid(false);
                _hud.SetInspectionVisible(false);
                if (_hud.Modular != null) _hud.Modular.Visible = false;

                KlamathTrappingShackBounds shack = trappingPlan.Shack!;
                GroundPoint shackCenter = new(shack.CenterX, shack.CenterZ);

                // 1. Shack interior closeup (matches GECKO walls: Moonshine Still, North & East bookcases, bed4, crates, firewood, booze!)
                _yaw = DefaultIsometricYaw;
                _camera.Size = 11.8f;
                _focus = Point(shackCenter, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "shack-interior.png"));

                // 1a. Unobstructed GECKO --no-walls 1:1 comparison shot (hides shack walls temporarily so EVERY interior object
                // including NW corner boxes4 @ 19935, bed4 @ 20334, boozeB @ 21135, firewoodA/B, bokcas2/7 & still can be audited 1:1!)
                if (_klamathTrappingWallsNode != null) _klamathTrappingWallsNode.Visible = false;
                _camera.Size = 12.2f;
                _focus = Point(shackCenter, 0f);
                await Frames(4);
                await Capture(Path.ChangeExtension(_capture, "shack-interior-nowalls.png"));
                if (_klamathTrappingWallsNode != null) _klamathTrappingWallsNode.Visible = true;

                // 1b. Shack interior reverse view (inspect interior South/West walls, East bookcase, bed4 & doorway from opposite angle!)
                _yaw = DefaultIsometricYaw + Mathf.Pi;
                _camera.Size = 11.8f;
                _focus = Point(shackCenter, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "shack-interior-rev.png"));
                _yaw = DefaultIsometricYaw;

                // 1c. Tight closeup on Whiskey Bob's Moonshine Still + North Bookcase + Firewood + Booze
                GroundPoint stillC = FalloutGrid.HexCenter(KlamathTrappingCatalog.StillTile) - _layout.Origin;
                _camera.Size = 6.8f;
                _focus = Point(stillC, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "still-closeup.png"));

                // Walk player back outside East doorway & close the wooden door cleanly so corrugated roof restores for exterior captures!
                var routeOutDoor = RequestWalk(20527);
                Assert(routeOutDoor.Status == RouteStatus.Ready, $"Expected walkable route to East door exterior (hex 20527), got {routeOutDoor.Status}.");
                _walker.Advance(2000);
                UpdateWalkerPosition();
                await Frames(3);
                DoorUseStatus closeStatus = UseDoor(shackDoor.Source.Key);
                Assert(closeStatus == DoorUseStatus.Ready && _doors!.Get(shackDoor.Source.Key)?.IsOpen == false,
                    $"Expected shack wooden door to close cleanly via UseDoor, got status={closeStatus}.");
                var routeOut = RequestWalk(20524);
                Assert(routeOut.Status == RouteStatus.Ready, $"Expected walkable route out of shack (hex 20524), got {routeOut.Status}.");
                _walker.Advance(2000);
                UpdateWalkerPosition();
                await Frames(3);
                Assert(_klamathRoofs[0].Node.Visible, "Shack roof did not restore when player stepped back outside.");

                // 2. Hero Shack Exterior (matches gecko_shack_roof.png: corrugated roof, East wooden door, barrels, weed05, crates, trees!)
                _camera.Size = 16.5f;
                _focus = Point(new GroundPoint(shackCenter.X - 0.3, shackCenter.Z + 0.3), 0f);
                await Frames(5);
                await Capture(_capture);

                // 3. Side/Reverse exterior angle of Shack (East doorway, South stacked barrels, West weed05/tires)
                _yaw = DefaultIsometricYaw + Mathf.Pi * 0.5f;
                _camera.Size = 16.0f;
                _focus = Point(shackCenter, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "shack-side3d.png"));
                _yaw = DefaultIsometricYaw;

                // 4. Arrival & North Exit Grid (hex 14289 + North exit clearing + central rock ridge + geckos!)
                GroundPoint arrC = FalloutGrid.HexCenter(KlamathTrappingCatalog.DefaultEnteringTile) - _layout.Origin;
                _camera.Size = 21.0f;
                _focus = Point(arrC, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "arrival-north.png"));

                // 5. NE Granite Boulder Ridge & Pine Grove (matches gecko_ne_rocks.png!)
                GroundPoint neC = FalloutGrid.HexCenter(14860) - _layout.Origin;
                _camera.Size = 20.0f;
                _focus = Point(neC, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "ne-rocks.png"));

                // 6. Bleached Bone Pile & Gecko closeup (bone03 @ 20888/20890)
                GroundPoint boneC = FalloutGrid.HexCenter(20889) - _layout.Origin;
                _camera.Size = 8.5f;
                _focus = Point(boneC, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "bones-closeup.png"));

                // 7. Full Panoramic Overview of entire Klamath Trapping Grounds!
                GroundPoint midAbs = MapScrollBounds.FromOriginalScreen(3880.0, 566.0);
                _camera.Size = 42.0f;
                _focus = Point(new GroundPoint(midAbs.X - _layout.Origin.X, midAbs.Z - _layout.Origin.Z), 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "overview.png"));
            }

            GD.Print($"KLAMATH_TRAPPING_TEST_OK: tiles={_klamathTrappingPlan!.TileCount}, trees={_trappingTreeCount}, props={_trappingPropCount}, doors={_klamathDoors.Count}, shack_roof_autohide=true, little_geckos={littleGeckos}, golden_geckos={goldenGeckos}, missing={_trappingMissingCount}.");
        }
        catch (Exception ex)
        {
            GD.PushError($"KLAMATH_TRAPPING_TEST_FAIL: {ex}");
            throw;
        }
    }
}
