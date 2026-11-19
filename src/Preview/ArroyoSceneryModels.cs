using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Presentation layer for Arroyo exterior 3D scenery across <c>arvillag.map</c> (Map 4), <c>arbridge.map</c> (Map 5)
/// and <c>argarden.map</c> (Map 35): tribal yurts, village well, campfires with warm lighting, wooden corral fences,
/// Great Bridge suspension spans, mutated crops, cacti, desert trees, skull poles, carts and canyon cliffs.
/// Keeps <see cref="NatureModels"/> (Maps 4/126 rocks &amp; Temple burnt trees), original <see cref="StaticBody3D"/>
/// picking IDs, collisions, navigation blockers and checkpoints completely untouched.
/// </summary>
public partial class TemplePreview
{
    private sealed record ArroyoPart(Mesh Mesh, Material? Material, Transform3D Transform);
    private sealed record ArroyoAsset(PackedScene Scene, ArroyoPart[] Parts, Aabb Bounds);
    private sealed record ArroyoInstance(string Key, Transform3D Transform, PreviewKind Kind);
    private sealed record ArroyoBatch(MultiMeshInstance3D Node, ArroyoInstance[] Instances);

    private readonly Dictionary<string, ArroyoAsset?> _arroyoAssets = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ArroyoBatch> _arroyoBatches = new();
    private readonly List<Node3D> _arroyoStructureNodes = new();
    private readonly List<OmniLight3D> _arroyoLights = new();
    private readonly Dictionary<Node3D, bool> _arroyoOriginals = new();
    private readonly Dictionary<string, string> _arroyoLabels = new(StringComparer.Ordinal);
    private int _arroyoPropCount, _arroyoStructureCount, _arroyoMissingCount;

    private void CleanupWorldBeforeRebuild()
    {
        if (!IsInstanceValid(_world)) return;
        // Godot 4.7.x Forward+ can fail to unpair MultiMeshInstance3D geometries from OmniLight3D lights when a parent
        // subtree holding both is removed in one RemoveChild(_world) call (renderer_scene_cull.cpp:844 / :616 -> SIGSEGV).
        // Detach geometries first (post-order) and lights afterwards so every light->geometries set is empty before exit.
        var geometries = new List<GeometryInstance3D>();
        var lights = new List<Light3D>();
        void Collect(Node node)
        {
            foreach (Node child in node.GetChildren())
            {
                Collect(child);
                if (child is GeometryInstance3D geo) geometries.Add(geo);
                else if (child is Light3D light) lights.Add(light);
            }
        }
        Collect(_world);
        foreach (GeometryInstance3D geo in geometries)
        {
            if (!IsInstanceValid(geo)) continue;
            geo.Visible = false;
            geo.GetParent()?.RemoveChild(geo);
            geo.QueueFree();
        }
        foreach (Light3D light in lights)
        {
            if (!IsInstanceValid(light)) continue;
            light.Visible = false;
            light.GetParent()?.RemoveChild(light);
            light.QueueFree();
        }
    }

    private ArroyoAsset? LoadArroyoAsset(string path)
    {
        if (_arroyoAssets.TryGetValue(path, out ArroyoAsset? existing)) return existing;
        if (!ResourceLoader.Exists(path))
        {
            _arroyoAssets[path] = null;
            GD.Print($"ARROYO_ASSET_UNAVAILABLE: {path}");
            return null;
        }
        var scene = _resources.Own(ResourceLoader.Load<PackedScene>(path));
        Node root = scene.Instantiate();
        var parts = new List<ArroyoPart>();
        Vector3 min = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity), max = -min;
        try
        {
            void Visit(Node node, Transform3D parent)
            {
                Transform3D tf = node is Node3D n ? parent * n.Transform : parent;
                if (node is MeshInstance3D { Mesh: { } mesh } inst)
                {
                    parts.Add(new(mesh, inst.MaterialOverride, tf));
                    Aabb bounds = mesh.GetAabb();
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 pt = tf * bounds.GetEndpoint(i);
                        min = min.Min(pt);
                        max = max.Max(pt);
                    }
                }
                foreach (Node child in node.GetChildren()) Visit(child, tf);
            }
            Visit(root, Transform3D.Identity);
            if (parts.Count == 0 || !min.IsFinite() || !max.IsFinite() || (max - min).Length() <= 1e-4f)
            {
                _arroyoAssets[path] = null;
                GD.Print($"ARROYO_ASSET_EMPTY: {path}");
                return null;
            }
        }
        finally { root.Free(); }
        var asset = new ArroyoAsset(scene, parts.ToArray(), new Aabb(min, max - min));
        _arroyoAssets[path] = asset;
        return asset;
    }

    private void BuildArroyoScenery()
    {
        _arroyoBatches.Clear();
        _arroyoStructureNodes.Clear();
        _arroyoLights.Clear();
        _arroyoOriginals.Clear();
        _arroyoLabels.Clear();
        _arroyoPropCount = _arroyoStructureCount = _arroyoMissingCount = 0;
        if (_layout == null || _campaign == null || !ArroyoSceneryCatalog.IsArroyoExteriorMap(_campaign.CurrentMap)) return;

        int mapId = _campaign.CurrentMap;
        using var resources = new ResourceScope();

        // 1) Multi-hex structures (tribal yurts, Great Bridge suspension span, canyon walls).
        ArroyoStructureCluster[] structures = ArroyoSceneryCatalog.BuildStructures(mapId, _layout.Objects);
        var structureMembers = new HashSet<string>(StringComparer.Ordinal);
        foreach (ArroyoStructureCluster cluster in structures)
        {
            ArroyoAsset? asset = LoadArroyoAsset(cluster.AssetPath);
            if (asset == null)
            {
                _arroyoMissingCount++;
                continue;
            }
            foreach (string key in cluster.MemberKeys)
            {
                structureMembers.Add(key);
                _arroyoLabels[key] = cluster.DisplayLabel;
                if (_bodies.TryGetValue(key, out StaticBody3D? body))
                {
                    foreach (Node child in body.GetChildren())
                        if (child is VisualInstance3D visual && !_arroyoOriginals.ContainsKey(visual))
                            _arroyoOriginals.Add(visual, visual.Visible);
                }
            }

            var container = new Node3D { Name = cluster.Id };
            container.SetMeta("arroyo_category", cluster.Category.ToString());
            container.SetMeta("arroyo_asset", cluster.AssetPath);
            _world.AddChild(container);
            _arroyoStructureNodes.Add(container);

            float sizeX = Math.Max(0.01f, asset.Bounds.Size.X);
            float sizeZ = Math.Max(0.01f, asset.Bounds.Size.Z);
            float maxHoriz = Math.Max(sizeX, sizeZ);
            Vector3 anchor = asset.Bounds.Position + new Vector3(asset.Bounds.Size.X * 0.5f, 0f, asset.Bounds.Size.Z * 0.5f);

            if (cluster.Category == ArroyoSceneryCategory.Bridge && cluster.RepeatSegments > 1)
            {
                // Tile suspension bridge segments smoothly along the exact canyon span vector.
                float segLength = cluster.Length / cluster.RepeatSegments;
                // Align the asset's longest horizontal axis along the bridge length (local +Z after yaw).
                bool assetRunsAlongX = sizeX > sizeZ;
                float alignYaw = assetRunsAlongX ? Mathf.Pi * 0.5f : 0f;
                float scaleLong = segLength / maxHoriz;
                float scaleCross = Math.Clamp(cluster.Width / Math.Min(sizeX, sizeZ), scaleLong * 0.85f, scaleLong * 3.6f);
                float scaleY = Math.Clamp((scaleLong + scaleCross) * 0.5f, scaleLong, scaleLong * 2.2f);
                Vector3 spanDir = new(MathF.Sin(cluster.YawRadians), 0f, MathF.Cos(cluster.YawRadians));
                Vector3 centerWorld = Point(cluster.Center, 0f);

                for (int s = 0; s < cluster.RepeatSegments; s++)
                {
                    float offset = -cluster.Length * 0.5f + segLength * (s + 0.5f);
                    Vector3 segPos = centerWorld + spanDir * offset;
                    var segModel = asset.Scene.Instantiate<Node3D>();
                    segModel.Name = $"BridgeSegment_{s}";
                    var basis = new Basis(Vector3.Up, cluster.YawRadians + alignYaw)
                        .Scaled(new Vector3(assetRunsAlongX ? scaleLong : scaleCross, scaleY, assetRunsAlongX ? scaleCross : scaleLong));
                    segModel.Transform = new Transform3D(basis, segPos - basis * anchor);
                    container.AddChild(segModel);
                }
            }
            else
            {
                float targetSpan = Math.Max(cluster.Width, cluster.Length);
                float scale = targetSpan / maxHoriz;
                var basis = new Basis(Vector3.Up, cluster.YawRadians).Scaled(Vector3.One * scale);
                var model = asset.Scene.Instantiate<Node3D>();
                model.Name = "StructureMesh";
                float groundY = cluster.Category == ArroyoSceneryCategory.Cliff
                    ? (_arroyoTerrainPlan?.SampleHeight(cluster.Center) ?? 0f) - 0.35f
                    : 0f;
                model.Transform = new Transform3D(basis, Point(cluster.Center, groundY) - basis * anchor);
                container.AddChild(model);
            }
            _arroyoStructureCount++;
        }

        // 2) Single-object Arroyo props (well, campfires, wooden fences, gate, crops, cacti, desert trees, rocks, totems, cart).
        var fences = _layout.Objects.Where(o => !o.Hidden && ArroyoSceneryCatalog.IsWoodenFenceWall(o.Source)).ToArray();
        var singleGroups = _layout.Objects
            .Where(o => !o.Hidden && !structureMembers.Contains(o.Source.Key))
            .Select(o => (Object: o, Spec: ArroyoSceneryCatalog.ResolveSingle(mapId, o.Source)))
            .Where(p => p.Spec != null)
            .GroupBy(p => p.Spec!.AssetPath, StringComparer.OrdinalIgnoreCase);

        foreach (var group in singleGroups)
        {
            ArroyoAsset? asset = LoadArroyoAsset(group.Key);
            if (asset == null)
            {
                _arroyoMissingCount += group.Count();
                continue;
            }
            var placements = new List<ArroyoInstance>();
            float maxHoriz = Math.Max(0.01f, Math.Max(asset.Bounds.Size.X, asset.Bounds.Size.Z));
            bool runsAlongX = asset.Bounds.Size.X > asset.Bounds.Size.Z;
            float flatLift = asset.Bounds.Size.Y < 0.01f ? 0.02f : 0f;
            Vector3 anchor = asset.Bounds.Position + new Vector3(asset.Bounds.Size.X * 0.5f, 0f, asset.Bounds.Size.Z * 0.5f);

            foreach (var pair in group)
            {
                PreviewObject obj = pair.Object;
                ArroyoPropSpec spec = pair.Spec!;
                if (!_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body)) continue;

                foreach (Node child in body.GetChildren())
                    if (child is VisualInstance3D visual && !_arroyoOriginals.ContainsKey(visual))
                        _arroyoOriginals.Add(visual, visual.Visible);

                float yaw = spec.AlignToNeighbors
                    ? ArroyoSceneryCatalog.ComputeFenceYaw(obj, fences) + (runsAlongX ? -Mathf.Pi * 0.5f : 0f) + spec.ExtraYawRadians
                    : obj.Source.Header.Rotation * (Mathf.Pi / 3f) + spec.ExtraYawRadians;
                // Deterministic subtle scale variation for organic flora (trees, crops, plants, rocks) so groves look natural.
                float variation = spec.Category is ArroyoSceneryCategory.Tree or ArroyoSceneryCategory.Crop or ArroyoSceneryCategory.Plant or ArroyoSceneryCategory.Rock
                    ? 0.90f + (Math.Abs(obj.Source.Header.Tile * 31 + obj.Source.Offset) % 21) * 0.01f
                    : 1.0f;
                float scale = (spec.TargetWidth * variation) / maxHoriz;
                var basis = new Basis(Vector3.Up, yaw).Scaled(Vector3.One * scale);
                GroundPoint visualPos = spec.Category is ArroyoSceneryCategory.Fence or ArroyoSceneryCategory.FenceGate
                    ? new GroundPoint(obj.Position.X, obj.Position.Z + ArroyoSceneryCatalog.FenceVisualZOffset(obj.Source))
                    : obj.Position;
                float groundY = flatLift + (spec.Category is ArroyoSceneryCategory.Tree or ArroyoSceneryCategory.Cactus
                    or ArroyoSceneryCategory.Plant or ArroyoSceneryCategory.Rock or ArroyoSceneryCategory.Cliff
                    ? (_arroyoTerrainPlan?.SampleHeight(visualPos) ?? 0f)
                    : 0f);
                var placement = new Transform3D(basis, Point(visualPos, groundY) - basis * anchor);
                placements.Add(new ArroyoInstance(obj.Source.Key, placement, obj.Kind));
                _arroyoLabels[obj.Source.Key] = spec.DisplayLabel;
                body.SetMeta("arroyo_prop", Path.GetFileNameWithoutExtension(spec.AssetPath));
                _arroyoPropCount++;

                if (spec.EmitWarmLight)
                {
                    var fireLight = new OmniLight3D
                    {
                        Name = $"CampfireLight_{obj.Source.Offset}",
                        Position = Point(obj.Position, 0.72f),
                        LightColor = new Color("ff9f4a"),
                        LightEnergy = 1.65f,
                        OmniRange = 6.2f,
                        OmniAttenuation = 1.4f,
                        ShadowEnabled = false
                    };
                    _world.AddChild(fireLight);
                    _arroyoLights.Add(fireLight);
                }
            }

            if (placements.Count == 0) continue;
            string batchBase = Path.GetFileNameWithoutExtension(group.Key);
            foreach (ArroyoPart part in asset.Parts)
            {
                ArroyoInstance[] partInstances = placements.Select(p => p with { Transform = p.Transform * part.Transform }).ToArray();
                var multi = resources.Own(new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = part.Mesh,
                    InstanceCount = partInstances.Length,
                    VisibleInstanceCount = partInstances.Length
                });
                for (int i = 0; i < partInstances.Length; i++)
                    multi.SetInstanceTransform(i, partInstances[i].Transform);
                var node = new MultiMeshInstance3D
                {
                    Name = "Arroyo_" + batchBase,
                    Multimesh = multi,
                    MaterialOverride = part.Material,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                    LodBias = 0.75f
                };
                _world.AddChild(node);
                _arroyoBatches.Add(new ArroyoBatch(node, partInstances));
            }
        }

        // 3) Hide technical blocking wall/scenery boxes (block.frm, FID idx 21: Secret Blocking Hex, Block Hex Auto Inviso,
        // Exit Grid Map Marker, Light Source stand) in Arroyo exterior maps when 3D scenery is active, keeping their
        // StaticBody3D colliders, navigation blocking and picking metadata intact (mirrors TempleProps on Map 3).
        foreach (PreviewObject obj in _layout.Objects.Where(o =>
                     !o.Hidden && o.Kind is PreviewKind.Wall or PreviewKind.Scenery && (o.Source.Header.Fid & 0xFFF) == 21))
        {
            if (!_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body)) continue;
            foreach (Node child in body.GetChildren())
                if (child is VisualInstance3D visual && !_arroyoOriginals.ContainsKey(visual))
                    _arroyoOriginals.Add(visual, visual.Visible);
        }

        ApplyArroyoScenery();
        GD.Print($"ARROYO_SCENERY_READY: map {mapId}; {_arroyoStructureCount} structures, {_arroyoPropCount} props, {_arroyoLights.Count} campfire lights, {_arroyoBatches.Count} shared batches ({_arroyoMissingCount} missing).");
    }

    private void ApplyArroyoScenery()
    {
        bool active = _natureEnabled && ArchitectureActive;
        foreach (var pair in _arroyoOriginals)
            if (IsInstanceValid(pair.Key))
                pair.Key.Visible = !active && pair.Value;

        bool showScenery = _hud.Filters.GetValueOrDefault("scenery", true);
        bool showWalls = _hud.Filters.GetValueOrDefault("wall", true);
        foreach (Node3D structure in _arroyoStructureNodes)
            if (IsInstanceValid(structure))
                structure.Visible = active && (showWalls || showScenery);
        foreach (OmniLight3D light in _arroyoLights)
            if (IsInstanceValid(light))
                light.Visible = active && showScenery;

        foreach (ArroyoBatch batch in _arroyoBatches)
        {
            if (!IsInstanceValid(batch.Node)) continue;
            int idx = 0;
            foreach (ArroyoInstance inst in batch.Instances)
            {
                if (active && _bodies.TryGetValue(inst.Key, out StaticBody3D? body) && body.Visible)
                    batch.Node.Multimesh.SetInstanceTransform(idx++, inst.Transform);
            }
            batch.Node.Multimesh.VisibleInstanceCount = idx;
            batch.Node.Visible = idx > 0;
        }
    }

    private string? ArroyoSceneryDescription(PreviewObject obj)
    {
        if (!_natureEnabled || !ArchitectureActive || !_arroyoLabels.TryGetValue(obj.Source.Key, out string? label))
            return null;
        return $"{label} · cenário 3D de Arroyo. "
            + (EntityPresentation.Blocks(obj.Source) ? "Mantém o bloqueio original da passagem." : "Decorativo no mapa original.");
    }
}
