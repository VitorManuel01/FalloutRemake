using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Presentation layer for Arroyo exterior 3D scenery across <c>arvillag.map</c> (Map 4), <c>arbridge.map</c> (Map 5)
/// and <c>argarden.map</c> (Map 35): weathered tribal hide lodges, stone &amp; timber village well, animated campfires
/// with flames/embers/smoke &amp; flickering firelight, rustic ranch corral fences &amp; trough, Vault Dweller monument
/// with sandstone rubble &amp; flanking steles, Great Bridge with timber abutments &amp; layered Zion canyon cliffs,
/// authentic maize/gourd/datura crops, varied desert canyon trees &amp; boulders, radioactive goo puddles, tribal
/// village storytelling clutter, and instanced dry desert grass micro-foliage.
/// Keeps <see cref="NatureModels"/> (Maps 4/126 rocks &amp; Temple burnt trees), original <see cref="StaticBody3D"/>
/// picking IDs, collisions, navigation blockers and checkpoints completely untouched.
/// </summary>
public partial class TemplePreview
{
    private sealed record ArroyoPart(Mesh Mesh, Material? Material, Transform3D Transform);
    private sealed record ArroyoAsset(PackedScene Scene, ArroyoPart[] Parts, Aabb Bounds);
    private sealed record ArroyoInstance(string Key, Transform3D Transform, PreviewKind Kind);
    private sealed record ArroyoBatch(MultiMeshInstance3D Node, ArroyoInstance[] Instances);

    private const string ArroyoOverhaulDir = "res://Assets/Arroyo/Overhaul/";
    private const string ArroyoVault13Dir = "res://Assets/Arroyo/Vault13/";

    private const string CampfireFlameShaderCode = @"
shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded;

uniform vec3 core_color : source_color = vec3(1.0, 0.88, 0.35);
uniform vec3 outer_color : source_color = vec3(1.0, 0.32, 0.04);
uniform float phase_offset = 0.0;

void vertex() {
    float h = clamp(VERTEX.y * 1.4, 0.0, 1.0);
    float sway = sin(TIME * 7.5 + phase_offset + VERTEX.y * 5.0) * 0.065 * h;
    float sway_z = cos(TIME * 6.2 + phase_offset * 1.7 + VERTEX.y * 4.2) * 0.055 * h;
    float pulse = 0.92 + 0.14 * sin(TIME * 11.0 + phase_offset);
    VERTEX.x = VERTEX.x * pulse + sway;
    VERTEX.z = VERTEX.z * pulse + sway_z;
}

void fragment() {
    float v = clamp(UV.y, 0.0, 1.0);
    float flick = 0.82 + 0.25 * sin(TIME * 13.0 + phase_offset + UV.x * 12.56);
    float tip_fade = smoothstep(0.0, 0.32, v) * smoothstep(1.0, 0.15, v);
    vec3 col = mix(core_color, outer_color, smoothstep(0.15, 0.85, 1.0 - v));
    ALBEDO = col * 2.4 * flick;
    ALPHA = clamp(tip_fade * 0.88, 0.0, 1.0);
}
";

    private const string CampfireSmokeShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded;

uniform float phase_offset = 0.0;

void vertex() {
    // Billboard smoke softly toward isometric camera while drifting gently upward in desert breeze.
    float t = fract(TIME * 0.18 + phase_offset);
    float drift_x = sin(TIME * 0.8 + phase_offset * 6.28) * 0.35 * t + 0.45 * t;
    float drift_z = cos(TIME * 0.65 + phase_offset * 4.1) * 0.22 * t;
    float scale_f = mix(0.55, 1.85, t);
    VERTEX = VERTEX * scale_f + vec3(drift_x, t * 2.65, drift_z);
}

void fragment() {
    vec2 c = UV * 2.0 - 1.0;
    float r = length(c);
    float soft = smoothstep(1.0, 0.18, r);
    float t = fract(TIME * 0.18 + phase_offset);
    float life_alpha = smoothstep(0.0, 0.2, t) * smoothstep(1.0, 0.35, t);
    ALBEDO = vec3(0.56, 0.48, 0.41);
    ALPHA = soft * life_alpha * 0.24;
}
";

    private const string ToxicGooShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back;

uniform vec3 base_color : source_color = vec3(0.13, 0.21, 0.04);
uniform vec3 glow_color : source_color = vec3(0.32, 0.56, 0.07);

float hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

float vnoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x),
               mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
}

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float r = length(p);
    float edge = smoothstep(0.98, 0.62, r + (vnoise(UV * 6.0) - 0.5) * 0.28);
    if (edge < 0.08) discard;
    float swirl = vnoise(UV * 5.5 + vec2(TIME * 0.18, -TIME * 0.14));
    float bubble = smoothstep(0.72, 0.90, vnoise(UV * 11.0 + vec2(-TIME * 0.25, TIME * 0.22)));
    vec3 col = mix(base_color, glow_color, swirl * 0.65 + bubble * 0.35);
    ALBEDO = col;
    ROUGHNESS = 0.18;
    SPECULAR = 0.75;
    EMISSION = glow_color * (0.45 + 0.55 * swirl + 0.75 * bubble) * edge;
}
";

    private const string WaterfallStreamShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled;

uniform vec3 water_color : source_color = vec3(0.42, 0.62, 0.72);
uniform vec3 foam_color : source_color = vec3(0.88, 0.94, 0.96);

float hash21(vec2 p) {
    p = fract(p * vec2(234.34, 435.345));
    p += dot(p, p + 34.23);
    return fract(p.x * p.y);
}

float vnoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x),
               mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
}

void fragment() {
    float taper = mix(0.26, 0.48, UV.y);
    float dist_x = abs(UV.x - 0.5);
    float edge = smoothstep(taper, taper * 0.35, dist_x);
    float top_fade = smoothstep(0.0, 0.28, UV.y);
    float bot_fade = smoothstep(1.0, 0.88, UV.y);
    float flow1 = vnoise(vec2(UV.x * 8.0, UV.y * 5.5 - TIME * 2.4));
    float flow2 = vnoise(vec2(UV.x * 15.0 + 3.1, UV.y * 10.0 - TIME * 3.8));
    float streak = smoothstep(0.30, 0.80, flow1 * 0.6 + flow2 * 0.4);
    float splash = smoothstep(0.68, 0.95, UV.y);
    vec3 col = mix(water_color, foam_color, clamp(streak * 0.68 + splash * 0.55, 0.0, 1.0));
    ALBEDO = col;
    ROUGHNESS = 0.16;
    SPECULAR = 0.72;
    EMISSION = foam_color * (0.06 + 0.14 * splash);
    ALPHA = clamp(edge * top_fade * bot_fade * (0.52 + 0.38 * streak + 0.25 * splash), 0.0, 0.90);
}
";

    private const string CaveThresholdShadowShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded;

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float d = length(vec2(p.x * 0.95, p.y * 1.1));
    float fade = smoothstep(1.0, 0.18, d);
    ALBEDO = vec3(0.012, 0.010, 0.008);
    ALPHA = fade * 0.92;
}
";

    private sealed record ArroyoYurtRegion(Node3D Container, Node3D? RoofNode, GroundPoint Center, float HalfX, float HalfZ);

    private readonly Dictionary<string, ArroyoAsset?> _arroyoAssets = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ArroyoBatch> _arroyoBatches = new();
    private readonly List<Node3D> _arroyoStructureNodes = new();
    private readonly List<ArroyoYurtRegion> _arroyoYurtRegions = new();
    private readonly List<Node3D> _arroyoDressingNodes = new();
    private readonly List<OmniLight3D> _arroyoLights = new();
    private readonly Dictionary<Node3D, bool> _arroyoOriginals = new();
    private readonly Dictionary<string, string> _arroyoLabels = new(StringComparer.Ordinal);
    private Shader? _campfireFlameShader;
    private Shader? _campfireSmokeShader;
    private Shader? _toxicGooShader;
    private Shader? _waterfallStreamShader;
    private Shader? _caveThresholdShadowShader;
    private float _arroyoFlickerTime;
    private int _arroyoPropCount, _arroyoStructureCount, _arroyoMissingCount;

    private void UpdateArroyoCampfireFlicker(double delta)
    {
        if (_arroyoLights.Count == 0) return;
        _arroyoFlickerTime += (float)delta;
        for (int i = 0; i < _arroyoLights.Count; i++)
        {
            OmniLight3D light = _arroyoLights[i];
            if (!IsInstanceValid(light) || !light.Visible) continue;
            float p = _arroyoFlickerTime * 6.5f + i * 2.13f;
            float flick = 1f + 0.14f * MathF.Sin(p) + 0.08f * MathF.Sin(p * 2.37f + 0.9f);
            light.LightEnergy = 2.65f * flick;
        }
    }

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
        if (string.IsNullOrEmpty(path)) return null;
        if (_arroyoAssets.TryGetValue(path, out ArroyoAsset? existing)) return existing;
        PackedScene? scene = LoadPackedSceneFast(path);
        if (scene == null)
        {
            _arroyoAssets[path] = null;
            GD.Print($"ARROYO_ASSET_UNAVAILABLE: {path}");
            return null;
        }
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

    private static uint ArroyoHash(int a, int b, int c = 0)
    {
        unchecked
        {
            uint h = (uint)a * 2654435761u ^ (uint)b * 2246822519u ^ (uint)c * 3266489917u;
            h ^= h >> 15;
            h *= 2246822519u;
            h ^= h >> 13;
            return h;
        }
    }

    private static float HashFloat(int a, int b, int c = 0) => (ArroyoHash(a, b, c) & 0xFFFF) / 65535f;

    private Transform3D GroundedTransform(ArroyoAsset asset, Vector3 worldPos, float targetWidth, float yawRadians, float sinkY = 0f, float scaleYMult = 1f)
    {
        float maxHoriz = Math.Max(0.01f, Math.Max(asset.Bounds.Size.X, asset.Bounds.Size.Z));
        float scale = targetWidth / maxHoriz;
        Vector3 anchor = asset.Bounds.Position + new Vector3(asset.Bounds.Size.X * 0.5f, 0f, asset.Bounds.Size.Z * 0.5f);
        var basis = new Basis(Vector3.Up, yawRadians).Scaled(new Vector3(scale, scale * scaleYMult, scale));
        return new Transform3D(basis, worldPos + new Vector3(0f, -sinkY, 0f) - basis * anchor);
    }

    private void BuildArroyoScenery()
    {
        _arroyoBatches.Clear();
        _arroyoStructureNodes.Clear();
        _arroyoYurtRegions.Clear();
        _arroyoDressingNodes.Clear();
        _arroyoLights.Clear();
        _arroyoOriginals.Clear();
        _arroyoLabels.Clear();
        _arroyoPropCount = _arroyoStructureCount = _arroyoMissingCount = 0;
        if (_layout == null || _campaign == null || !ArroyoSceneryCatalog.IsArroyoExteriorMap(_campaign.CurrentMap)) return;

        int mapId = _campaign.CurrentMap;
        using var resources = new ResourceScope();

        _campfireFlameShader ??= _resources.Own(new Shader { Code = CampfireFlameShaderCode });
        _campfireSmokeShader ??= _resources.Own(new Shader { Code = CampfireSmokeShaderCode });
        _toxicGooShader ??= _resources.Own(new Shader { Code = ToxicGooShaderCode });
        _waterfallStreamShader ??= _resources.Own(new Shader { Code = WaterfallStreamShaderCode });
        _caveThresholdShadowShader ??= _resources.Own(new Shader { Code = CaveThresholdShadowShaderCode });

        // 1) Multi-hex structures (weathered tribal hide lodges, Vault Dweller monument, Great Bridge & Zion canyon walls).
        ArroyoStructureCluster[] structures = ArroyoSceneryCatalog.BuildStructures(mapId, _layout.Objects);
        var structureMembers = new HashSet<string>(StringComparer.Ordinal);
        var yurtCenters = new List<(GroundPoint Center, float Radius, float Yaw)>();
        var campfirePositions = new List<GroundPoint>();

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

            if (cluster.Category == ArroyoSceneryCategory.Bridge
                && cluster.AssetPath.EndsWith("ArroyoGreatBridge.glb", StringComparison.OrdinalIgnoreCase))
            {
                // Hero bespoke 25.9m x 2.6m Arroyo Great Suspension Bridge built 1:1 in world meters:
                // planks flush at Y=0.00m, span aligned along +Z from North abutment beside Mynoc to South rim!
                var bridgeModel = asset.Scene.Instantiate<Node3D>();
                bridgeModel.Name = "BridgeHeroSpan";
                Vector3 centerWorld = Point(cluster.Center, 0f);
                bridgeModel.Transform = new Transform3D(new Basis(Vector3.Up, cluster.YawRadians), centerWorld);
                container.AddChild(bridgeModel);
            }
            else if (cluster.Category == ArroyoSceneryCategory.Bridge && cluster.RepeatSegments > 1)
            {
                // Heroic suspension bridge span with sturdy wide planks/ropes + timber anchor posts & flank boulders at BOTH ends!
                float segLength = cluster.Length / cluster.RepeatSegments;
                bool assetRunsAlongX = sizeX > sizeZ;
                float alignYaw = assetRunsAlongX ? Mathf.Pi * 0.5f : 0f;
                float scaleLong = segLength / maxHoriz;
                float scaleCross = Math.Clamp((cluster.Width * 1.18f) / Math.Min(sizeX, sizeZ), scaleLong * 1.25f, scaleLong * 4.2f);
                float scaleY = Math.Clamp((scaleLong + scaleCross) * 0.50f, scaleLong * 1.25f, scaleLong * 2.5f);
                Vector3 spanDir = new(MathF.Sin(cluster.YawRadians), 0f, MathF.Cos(cluster.YawRadians));
                Vector3 spanRight = new(spanDir.Z, 0f, -spanDir.X);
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

                // Anchor BOTH bridge ends cleanly into the desert cliff rim with heavy timber mooring posts & weathered anchor boulders!
                ArroyoAsset? postAsset = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoCorralPost.glb");
                ArroyoAsset? anchorRock = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder02.glb");
                for (int endIdx = 0; endIdx < 2; endIdx++)
                {
                    float sign = endIdx == 0 ? -1f : 1f;
                    Vector3 endCenter = centerWorld + spanDir * (sign * (cluster.Length * 0.5f - 0.15f));
                    foreach (float side in new[] { -1f, 1f })
                    {
                        if (postAsset != null)
                        {
                            var postNode = postAsset.Scene.Instantiate<Node3D>();
                            postNode.Name = $"BridgeAnchorPost_{endIdx}_{(side < 0 ? "L" : "R")}";
                            Vector3 pPos = endCenter + spanRight * (side * 1.55f);
                            postNode.Transform = GroundedTransform(postAsset, pPos, 0.34f, cluster.YawRadians, sinkY: 0.12f, scaleYMult: 0.92f);
                            ApplyWallCutoutToNode(postNode);
                            container.AddChild(postNode);
                        }
                        if (anchorRock != null)
                        {
                            var rockNode = anchorRock.Scene.Instantiate<Node3D>();
                            rockNode.Name = $"BridgeAnchorRock_{endIdx}_{(side < 0 ? "L" : "R")}";
                            Vector3 rPos = endCenter + spanRight * (side * 2.95f) + spanDir * (sign * 0.45f);
                            rockNode.Transform = GroundedTransform(anchorRock, rPos, 2.85f, cluster.YawRadians + side * 0.9f, sinkY: 0.35f, scaleYMult: 0.65f);
                            ApplyWallCutoutToNode(rockNode);
                            container.AddChild(rockNode);
                        }
                    }
                }
            }
            else if (cluster.Category == ArroyoSceneryCategory.Yurt)
            {
                // Pre-oriented & squircle-fitted 1:1 to Arroyo's exact 6.06 x 9.00 blocked wall ring & open doorway gap
                // (origin is centered on the conical roof peak at ground Y=0, so no AABB center shift from the awning!).
                var model = asset.Scene.Instantiate<Node3D>();
                model.Name = "StructureMesh";
                model.Transform = new Transform3D(new Basis(Vector3.Up, cluster.YawRadians), Point(cluster.Center, 0f));
                container.AddChild(model);

                bool opensSide = cluster.AssetPath.EndsWith("ArroyoLodgeOpenSide.glb", StringComparison.OrdinalIgnoreCase);
                Node3D? roofNode = model.FindChild("TentRoof", true, false) as Node3D;
                float innerHalfX = MathF.Max(2.5f, (cluster.Width - 1.25f) * 0.5f + 0.16f);
                float innerHalfZ = MathF.Max(3.5f, (cluster.Length - 1.25f) * 0.5f + 0.16f);
                yurtCenters.Add((cluster.Center, Math.Max(cluster.Width, cluster.Length) * 0.5f, opensSide ? -Mathf.Pi * 0.5f : 0f));
                _arroyoYurtRegions.Add(new ArroyoYurtRegion(container, roofNode, cluster.Center, innerHalfX, innerHalfZ));
            }
            else if (cluster.Id == "ArroyoTempleExitCliff")
            {
                BuildTempleExitCliffAssembly(container, asset, cluster.Center, cluster.YawRadians, resources);
            }
            else
            {
                float targetSpan = Math.Max(cluster.Width, cluster.Length);
                float scale = targetSpan / maxHoriz;
                var basis = new Basis(Vector3.Up, cluster.YawRadians).Scaled(Vector3.One * scale);
                var model = asset.Scene.Instantiate<Node3D>();
                model.Name = "StructureMesh";
                float groundY = cluster.Category == ArroyoSceneryCategory.Cliff
                    ? (_arroyoTerrainPlan?.SampleHeight(cluster.Center) ?? 0f) - 0.65f
                    : (cluster.Id == "ArroyoVaultDwellerMonument" ? -0.06f : 0f);
                model.Transform = new Transform3D(basis, Point(cluster.Center, groundY) - basis * anchor);
                container.AddChild(model);

                if (cluster.Id == "ArroyoVaultDwellerMonument")
                {
                    DressVaultDwellerMonument(container, cluster.Center, cluster.YawRadians);
                }
            }
            if (cluster.Category is ArroyoSceneryCategory.Yurt or ArroyoSceneryCategory.Cliff or ArroyoSceneryCategory.TribalProp)
                ApplyWallCutoutToNode(container);
            _arroyoStructureCount++;
        }

        // 2) Single-object Arroyo props (well, campfires, rustic corral fences, gate, crops, cacti, varied trees, boulders, totems, cart, goo/water).
        var fences = _layout.Objects.Where(o => !o.Hidden && ArroyoSceneryCatalog.IsWoodenFenceWall(o.Source)).ToArray();
        var allResolved = _layout.Objects
            .Where(o => !o.Hidden && !structureMembers.Contains(o.Source.Key))
            .Select(o => (Object: o, Spec: ArroyoSceneryCatalog.ResolveSingle(mapId, o.Source)))
            .Where(p => p.Spec != null)
            .ToArray();

        // 2a) Custom-shaded puddles (Map 35 glowing radioactive goo & desert spring water pools)
        var poolMesh = resources.Own(new CylinderMesh { TopRadius = 1.0f, BottomRadius = 1.0f, Height = 0.04f, RadialSegments = 20 });
        var gooMat = resources.Own(new ShaderMaterial { Shader = _toxicGooShader });
        var waterMat = resources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("1b2b2e"),
            Roughness = 0.14f,
            Metallic = 0.15f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha
        });
        foreach (var pair in allResolved.Where(p => p.Spec!.Category is ArroyoSceneryCategory.ToxicPool or ArroyoSceneryCategory.WaterPool))
        {
            PreviewObject obj = pair.Object;
            ArroyoPropSpec spec = pair.Spec!;
            if (!_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body)) continue;
            foreach (Node child in body.GetChildren())
                if (child is VisualInstance3D visual && !_arroyoOriginals.ContainsKey(visual))
                    _arroyoOriginals.Add(visual, visual.Visible);

            bool isToxic = spec.Category == ArroyoSceneryCategory.ToxicPool;
            float rx = spec.TargetWidth * (0.46f + HashFloat(obj.Source.Header.Tile, 11) * 0.18f);
            float rz = spec.TargetWidth * (0.42f + HashFloat(obj.Source.Header.Tile, 29) * 0.18f);
            if (!isToxic && mapId == ArroyoSceneryCatalog.VillageMapId)
            {
                BuildCliffWaterfallAssembly(obj.Position, resources);
            }
            else
            {
                var puddle = new MeshInstance3D
                {
                    Name = isToxic ? $"ArroyoToxicPool_{obj.Source.Offset}" : $"ArroyoSpringPool_{obj.Source.Offset}",
                    Mesh = poolMesh,
                    MaterialOverride = isToxic ? gooMat : waterMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Transform = new Transform3D(
                        new Basis(Vector3.Up, HashFloat(obj.Source.Header.Tile, 7) * Mathf.Tau).Scaled(new Vector3(rx, 1f, rz)),
                        Point(obj.Position, 0.015f))
                };
                _world.AddChild(puddle);
                _arroyoDressingNodes.Add(puddle);
            }
            _arroyoLabels[obj.Source.Key] = spec.DisplayLabel;
            body.SetMeta("arroyo_prop", isToxic ? "ArroyoToxicPool" : "ArroyoWaterPool");
            _arroyoPropCount++;
        }

        // 2b) Batched GLB props
        var singleGroups = allResolved
            .Where(p => !string.IsNullOrEmpty(p.Spec!.AssetPath))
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
            float flatLift = asset.Bounds.Size.Y < 0.02f ? 0.025f : 0f;
            Vector3 anchor = asset.Bounds.Position + new Vector3(asset.Bounds.Size.X * 0.5f, 0f, asset.Bounds.Size.Z * 0.5f);

            foreach (var pair in group)
            {
                PreviewObject obj = pair.Object;
                ArroyoPropSpec spec = pair.Spec!;
                if (!_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body)) continue;

                foreach (Node child in body.GetChildren())
                    if (child is VisualInstance3D visual && !_arroyoOriginals.ContainsKey(visual))
                        _arroyoOriginals.Add(visual, visual.Visible);

                // Full organic 0..2pi rotation on natural flora/boulders so groves never look like cloned stamps!
                bool isOrganic = spec.Category is ArroyoSceneryCategory.Tree or ArroyoSceneryCategory.Crop
                    or ArroyoSceneryCategory.Plant or ArroyoSceneryCategory.Cactus or ArroyoSceneryCategory.Rock;
                float yaw = spec.AlignToNeighbors
                    ? ArroyoSceneryCatalog.ComputeFenceYaw(obj, fences) + (runsAlongX ? -Mathf.Pi * 0.5f : 0f) + spec.ExtraYawRadians
                    : isOrganic
                        ? HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 5) * Mathf.Tau + spec.ExtraYawRadians
                        : obj.Source.Header.Rotation * (Mathf.Pi / 3f) + spec.ExtraYawRadians;

                float variation = isOrganic
                    ? 0.80f + HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 17) * 0.44f
                    : 1.0f;
                float scale = (spec.TargetWidth * variation) / maxHoriz;
                // Keep rustic corral posts tall enough to anchor ranch rails cleanly
                float scaleY = spec.Category == ArroyoSceneryCategory.Fence && !spec.AlignToNeighbors ? scale * 1.05f : scale;
                var basis = new Basis(Vector3.Up, yaw).Scaled(new Vector3(scale, scaleY, scale));
                GroundPoint visualPos = spec.Category is ArroyoSceneryCategory.Fence or ArroyoSceneryCategory.FenceGate
                    ? new GroundPoint(obj.Position.X, obj.Position.Z + ArroyoSceneryCatalog.FenceVisualZOffset(obj.Source))
                    : obj.Position;
                float groundY;
                if (mapId == ArroyoSceneryCatalog.BridgeMapId
                    && spec.Category is ArroyoSceneryCategory.Tree or ArroyoSceneryCategory.Cactus
                        or ArroyoSceneryCategory.Plant or ArroyoSceneryCategory.Rock or ArroyoSceneryCategory.TribalProp)
                {
                    var projected = ArroyoBridgeCanyon.ProjectPropToCanyonLedge(visualPos, _layout.Origin, obj.Source.Header.Pid);
                    if (projected.HasValue)
                    {
                        visualPos = projected.Value.ShiftedLocalPos;
                        groundY = flatLift + projected.Value.TargetY - 0.08f;
                    }
                    else
                    {
                        groundY = flatLift;
                    }
                }
                else
                {
                    groundY = flatLift + (spec.Category is ArroyoSceneryCategory.Tree or ArroyoSceneryCategory.Cactus
                        or ArroyoSceneryCategory.Plant or ArroyoSceneryCategory.Rock or ArroyoSceneryCategory.Cliff
                        ? (_arroyoTerrainPlan?.SampleHeight(visualPos) ?? 0f)
                        : 0f);
                }
                // Sink cliff walls slightly so rocky bases embed solidly into sloped desert earth;
                // embed V13_ArroyoWell timber crank post cleanly so the stone basin sits flush on village dirt.
                if (spec.Category == ArroyoSceneryCategory.Cliff) groundY -= 0.85f;
                else if (spec.Category == ArroyoSceneryCategory.Rock) groundY -= 0.08f;
                else if (spec.Category == ArroyoSceneryCategory.Well) groundY -= 0.16f;
                else if (spec.AssetPath.Contains("BridgeDeadScrub01", StringComparison.OrdinalIgnoreCase)
                    || spec.AssetPath.Contains("BridgeDeadScrub02", StringComparison.OrdinalIgnoreCase)) groundY -= 0.24f;
                else if (spec.AssetPath.Contains("Grass", StringComparison.OrdinalIgnoreCase)) groundY -= 0.03f;

                var placement = new Transform3D(basis, Point(visualPos, groundY) - basis * anchor);
                placements.Add(new ArroyoInstance(obj.Source.Key, placement, obj.Kind));
                _arroyoLabels[obj.Source.Key] = spec.DisplayLabel;
                body.SetMeta("arroyo_prop", spec.MetaPropOverride ?? Path.GetFileNameWithoutExtension(spec.AssetPath));
                _arroyoPropCount++;

                if (spec.EmitWarmLight)
                {
                    campfirePositions.Add(obj.Position);
                    AddLivingCampfireFx(obj, resources);
                }
            }

            if (placements.Count == 0) continue;
            string batchBase = Path.GetFileNameWithoutExtension(group.Key);
            bool isGrassBatch = batchBase.Contains("Grass", StringComparison.OrdinalIgnoreCase);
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
                    CastShadow = isGrassBatch ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
                    LodBias = 0.75f
                };
                if (!isGrassBatch && group.Any(p => p.Spec!.Category is ArroyoSceneryCategory.Tree or ArroyoSceneryCategory.Cliff or ArroyoSceneryCategory.Fence or ArroyoSceneryCategory.FenceGate or ArroyoSceneryCategory.Rock or ArroyoSceneryCategory.Well or ArroyoSceneryCategory.TribalProp or ArroyoSceneryCategory.Cactus))
                    ApplyWallCutoutToMultiMesh(node);
                _world.AddChild(node);
                _arroyoBatches.Add(new ArroyoBatch(node, partInstances));
            }
        }

        // 2c) Replace stray loose wooden shovel prototype box (PID 289 beside the Village cart) as child of its StaticBody3D
        // so picking up the shovel automatically hides the 3D mesh cleanly!
        ArroyoAsset? shovelAsset = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoShovel.glb");
        if (shovelAsset != null)
        {
            foreach (PreviewObject shovelObj in _layout.Objects.Where(o => !o.Hidden && ArroyoSceneryCatalog.IsArroyoGroundShovel(o.Source)))
            {
                if (!_bodies.TryGetValue(shovelObj.Source.Key, out StaticBody3D? body)) continue;
                foreach (Node child in body.GetChildren())
                    if (child is VisualInstance3D visual && !_arroyoOriginals.ContainsKey(visual))
                        _arroyoOriginals.Add(visual, visual.Visible);
                var shovelNode = shovelAsset.Scene.Instantiate<Node3D>();
                shovelNode.Name = "ArroyoGroundShovel";
                // StaticBody3D for Item sits at y = Dimensions(Item).Y / 2 = 0.125m; offset down so shovel rests cleanly on dirt!
                float bodyHalfY = Dimensions(PreviewKind.Item).Y * 0.5f;
                shovelNode.Transform = GroundedTransform(shovelAsset, new Vector3(0f, -bodyHalfY + 0.015f, 0f), 1.42f, 0.42f);
                body.AddChild(shovelNode);
                _arroyoLabels[shovelObj.Source.Key] = "Pá de madeira";
                body.SetMeta("arroyo_prop", "ArroyoShovel");
                _arroyoPropCount++;
            }
        }

        // 3) Hide technical blocking boxes (block.frm, FID idx 21), border masks (BLACK002/003.frm) and flat pebble
        // decals (eggs5/6/7.frm) in Arroyo exterior maps when 3D scenery is active, keeping colliders intact.
        foreach (PreviewObject obj in _layout.Objects.Where(o =>
                     !o.Hidden && ((o.Kind is PreviewKind.Wall or PreviewKind.Scenery && (o.Source.Header.Fid & 0xFFF) == 21)
                                   || ArroyoSceneryCatalog.IsHiddenTechnicalScenery(o.Source))))
        {
            if (!_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body)) continue;
            foreach (Node child in body.GetChildren())
                if (child is VisualInstance3D visual && !_arroyoOriginals.ContainsKey(visual))
                    _arroyoOriginals.Add(visual, visual.Visible);
        }

        // 3b) Map 5 (arbridge.map): build the sculpted 14m-deep 3D canyon gorge, petroglyphs, dark crags,
        // pale sandstone south anchor boulders, overhanging cliff roots, rim/ledge grass & east clothesline!
        if (mapId == ArroyoSceneryCatalog.BridgeMapId)
            BuildArroyoBridgeCanyonAssembly(yurtCenters, resources);

        // 4) Purely visual Wasteland 2/3 environmental storytelling vignettes + instanced dry desert grass micro-foliage
        // (Zero collision bodies, strictly keeping walkable center lanes clean!).
        BuildArroyoEnvironmentalDressing(mapId, yurtCenters, campfirePositions, resources);
        BuildArroyoMicroFoliage(mapId, yurtCenters, resources);

        ApplyArroyoScenery();
        GD.Print($"ARROYO_SCENERY_READY: map {mapId}; {_arroyoStructureCount} structures, {_arroyoPropCount} props, {_arroyoLights.Count} living campfires, {_arroyoDressingNodes.Count} storytelling/foliage layers, {_arroyoBatches.Count} shared batches ({_arroyoMissingCount} missing).");
    }

    private void BuildTempleExitCliffAssembly(
        Node3D container,
        ArroyoAsset caveAsset,
        GroundPoint caveAnchor,
        float cliffYaw,
        ResourceScope resources)
    {
        // Compose the iconic NW Temple of Trials exit mountain cliff wall (mount01/02/07/08 in arvillag.map)
        // framed cleanly for the fixed isometric player perspective (Item #4 & #8):
        //   - Center: sculpted sandstone cave archway opening directly onto the Temple exit hexes (19.05, -61.25)
        //   - Left & Right: continuous layered canyon cliff walls & solid boulders running from X=7 to X=34 behind the trees
        //   - Cave Torch: warm flickering iron torch mounted on the right stone jamb of the cave arch!
        Vector3 cavePos = Point(caveAnchor, 0f);
        // Orient the sculpted cave arch toward the fixed isometric camera (-30 deg yaw -> ~ -0.34 rad)
        // so the dark cave mouth reads bold & recessed straight behind the Chosen One (User Screenshot 3!).
        float caveFacingYaw = -0.34f;
        float targetCaveWidth = 19.2f;
        float caveScale = targetCaveWidth / Math.Max(0.01f, caveAsset.Bounds.Size.X);
        Vector3 caveAnchorLocal = caveAsset.Bounds.Position + new Vector3(caveAsset.Bounds.Size.X * 0.5f, 0f, caveAsset.Bounds.Size.Z * 0.5f);
        var caveBasis = new Basis(Vector3.Up, caveFacingYaw).Scaled(new Vector3(caveScale, caveScale * 0.88f, caveScale * 0.84f));
        var caveNode = caveAsset.Scene.Instantiate<Node3D>();
        caveNode.Name = "TempleExitCaveMouth";
        Vector3 caveCenterWorld = cavePos + new Vector3(0.45f, -0.40f, -4.55f);
        caveNode.Transform = new Transform3D(caveBasis, caveCenterWorld - caveBasis * caveAnchorLocal);
        container.AddChild(caveNode);

        // Deep matte pitch-black arched cavern recess right behind the exit hexes so the dark Temple cave mouth is unmistakable!
        var darkCaveMat = resources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color(0.012f, 0.010f, 0.008f),
            Roughness = 1.0f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        });
        var cavePortal = new MeshInstance3D
        {
            Name = "TempleExitCaveDarkness",
            Mesh = resources.Own(new CylinderMesh { TopRadius = 2.45f, BottomRadius = 2.65f, Height = 0.55f, RadialSegments = 20 }),
            MaterialOverride = darkCaveMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = new Transform3D(
                new Basis(Vector3.Up, caveFacingYaw) * new Basis(Vector3.Right, Mathf.Pi * 0.5f) * Basis.FromScale(new Vector3(1.15f, 1.0f, 0.74f)),
                cavePos + new Vector3(-0.35f, 1.15f, -2.05f))
        };
        container.AddChild(cavePortal);

        // Soft feathered shadow pooling naturally out of the dark cave entrance onto the dirt floor (matching User Screenshot 3!)
        var thresholdMat = resources.Own(new ShaderMaterial { Shader = _caveThresholdShadowShader });
        container.AddChild(new MeshInstance3D
        {
            Name = "TempleExitCaveThresholdShadow",
            Mesh = resources.Own(new QuadMesh { Size = new Vector2(6.4f, 4.2f) }),
            MaterialOverride = thresholdMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = new Transform3D(
                new Basis(Vector3.Up, caveFacingYaw) * new Basis(Vector3.Right, -Mathf.Pi * 0.5f),
                cavePos + new Vector3(-0.25f, 0.035f, -0.75f))
        });

        // Continuous left & right mountain cliff walls (weathered desert sandstone)
        ArroyoAsset? wallA = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoCanyonWall01.glb");
        ArroyoAsset? wallB = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoCanyonWall02.glb");
        ArroyoAsset? b1 = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder01.glb");
        ArroyoAsset? b2 = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder02.glb");
        ArroyoAsset? b3 = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder03.glb");

        if (wallA != null)
        {
            // Left cliff wall curving behind the waterfall & barrel cactus (staying clear of waterfall & Wilderness exit path!)
            var leftWall = wallA.Scene.Instantiate<Node3D>();
            leftWall.Name = "TempleCliffWallLeft";
            leftWall.Transform = GroundedTransform(wallA, cavePos + new Vector3(-10.4f, 0f, -2.1f), 15.8f, 0.25f, sinkY: 1.1f, scaleYMult: 0.78f);
            container.AddChild(leftWall);
        }
        if (wallB != null)
        {
            // Right cliff wall extending behind the dry Arroyo grove toward mount01 (32.91, -64.0)
            var rightWall = wallB.Scene.Instantiate<Node3D>();
            rightWall.Name = "TempleCliffWallRight";
            rightWall.Transform = GroundedTransform(wallB, cavePos + new Vector3(11.8f, 0f, -4.8f), 18.0f, -0.18f, sinkY: 1.1f, scaleYMult: 0.74f);
            container.AddChild(rightWall);
        }
        // Solid sandstone boulders grounding the cliff flanks & upper rim smoothly into desert earth
        if (b1 != null)
        {
            var flankL = b1.Scene.Instantiate<Node3D>();
            flankL.Name = "TempleCliffButtressL";
            flankL.Transform = GroundedTransform(b1, cavePos + new Vector3(-12.4f, 0f, 0.2f), 5.8f, 0.9f, sinkY: 0.45f, scaleYMult: 0.85f);
            container.AddChild(flankL);
            var flankR = b1.Scene.Instantiate<Node3D>();
            flankR.Name = "TempleCliffButtressR";
            flankR.Transform = GroundedTransform(b1, cavePos + new Vector3(7.6f, 0f, -2.6f), 5.6f, -0.8f, sinkY: 0.45f, scaleYMult: 0.82f);
            container.AddChild(flankR);
        }
        if (b2 != null)
        {
            var topCap = b2.Scene.Instantiate<Node3D>();
            topCap.Name = "TempleCliffRidgeLeft";
            topCap.Transform = GroundedTransform(b2, cavePos + new Vector3(-6.8f, 0f, -3.8f), 7.6f, 1.4f, sinkY: 0.35f, scaleYMult: 0.95f);
            container.AddChild(topCap);
        }
        if (b3 != null)
        {
            var footR = b3.Scene.Instantiate<Node3D>();
            footR.Name = "TempleCliffFootRockR";
            footR.Transform = GroundedTransform(b3, cavePos + new Vector3(4.3f, 0f, -0.8f), 2.6f, 0.5f, sinkY: 0.18f, scaleYMult: 0.70f);
            container.AddChild(footR);
        }

        // Burning iron wall torch mounted cleanly outside the right stone jamb of the cave arch (matching User Screenshot 3!)
        Vector3 torchPos = cavePos + new Vector3(2.85f, 2.30f, -0.75f);
        var torchRoot = new Node3D { Name = "TempleCaveTorch", Position = torchPos };
        var ironMat = resources.Own(new StandardMaterial3D { AlbedoColor = new Color("2a231e"), Metallic = 0.55f, Roughness = 0.6f });
        torchRoot.AddChild(new MeshInstance3D
        {
            Name = "TorchShaft",
            Mesh = resources.Own(new CylinderMesh { TopRadius = 0.08f, BottomRadius = 0.045f, Height = 0.72f, RadialSegments = 8 }),
            MaterialOverride = ironMat,
            Position = new Vector3(0f, -0.18f, 0.14f),
            Rotation = new Vector3(0.32f, 0f, 0f)
        });
        var flameMat = resources.Own(new ShaderMaterial { Shader = _campfireFlameShader });
        flameMat.SetShaderParameter("phase_offset", 1.7f);
        torchRoot.AddChild(new MeshInstance3D
        {
            Name = "TorchFlame",
            Mesh = resources.Own(new CylinderMesh { TopRadius = 0.01f, BottomRadius = 0.14f, Height = 0.44f, RadialSegments = 7, Rings = 2 }),
            MaterialOverride = flameMat,
            Position = new Vector3(0f, 0.32f, 0.28f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
        var torchLight = new OmniLight3D
        {
            Name = "TempleCaveTorchLight",
            Position = torchPos + new Vector3(0.15f, 0.35f, 0.55f),
            LightColor = new Color("ff923a"),
            LightEnergy = 1.25f,
            OmniRange = 4.8f,
            OmniAttenuation = 1.5f,
            ShadowEnabled = false
        };
        container.AddChild(torchRoot);
        _world.AddChild(torchLight);
        _arroyoLights.Add(torchLight);
    }

    private void BuildCliffWaterfallAssembly(GroundPoint waterPos, ResourceScope resources)
    {
        // Cascading mountain spring waterfall & rocky pool on the left cliff beside the cave exit (cavwater.frm, Screenshot 3)
        Vector3 basePos = Point(waterPos, 0f);
        var root = new Node3D { Name = "ArroyoCliffWaterfall", Position = basePos };

        ArroyoAsset? b3 = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder03.glb");
        ArroyoAsset? b4 = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder04.glb");
        if (b3 != null)
        {
            var rockBack = b3.Scene.Instantiate<Node3D>();
            rockBack.Name = "WaterfallRockBack";
            rockBack.Transform = GroundedTransform(b3, new Vector3(-0.65f, 0f, -2.05f), 4.8f, 0.35f, sinkY: 0.2f, scaleYMult: 1.42f);
            root.AddChild(rockBack);
            var rockSideL = b3.Scene.Instantiate<Node3D>();
            rockSideL.Name = "WaterfallRockL";
            rockSideL.Transform = GroundedTransform(b3, new Vector3(-1.95f, 0f, -0.65f), 2.6f, 1.5f, sinkY: 0.18f, scaleYMult: 0.85f);
            root.AddChild(rockSideL);
        }
        if (b4 != null)
        {
            var rockSideR = b4.Scene.Instantiate<Node3D>();
            rockSideR.Name = "WaterfallRockR";
            rockSideR.Transform = GroundedTransform(b4, new Vector3(1.35f, 0f, -0.75f), 2.3f, -0.9f, sinkY: 0.14f, scaleYMult: 0.75f);
            root.AddChild(rockSideR);
        }

        // Sloped animated waterfall ribbon emerging organically from the mossy rock cleft into the spring pool
        var streamMat = resources.Own(new ShaderMaterial { Shader = _waterfallStreamShader });
        var ribbon = new MeshInstance3D
        {
            Name = "WaterfallRibbon",
            Mesh = resources.Own(new QuadMesh { Size = new Vector2(1.05f, 3.15f), SubdivideWidth = 4, SubdivideDepth = 8 }),
            MaterialOverride = streamMat,
            Position = new Vector3(-0.32f, 1.48f, -0.72f),
            Rotation = new Vector3(-0.28f, -0.45f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        root.AddChild(ribbon);

        // Wet spring splash pool nestled at the waterfall's foot
        var poolMat = resources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("2e4b54"),
            Roughness = 0.10f,
            Metallic = 0.18f,
            EmissionEnabled = true,
            Emission = new Color("1b353e"),
            EmissionEnergyMultiplier = 0.35f
        });
        root.AddChild(new MeshInstance3D
        {
            Name = "WaterfallBasinPool",
            Mesh = resources.Own(new CylinderMesh { TopRadius = 1.25f, BottomRadius = 1.35f, Height = 0.045f, RadialSegments = 18 }),
            MaterialOverride = poolMat,
            Position = new Vector3(0.05f, 0.02f, 0.15f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });

        _world.AddChild(root);
        _arroyoDressingNodes.Add(root);
    }

    private void DressVaultDwellerMonument(Node3D container, GroundPoint center, float headYaw)
    {
        // The custom ArroyoChosenOneShrine.glb already integrates the carved Vault Dweller head, rear crag spire,
        // flanking totemic stone pillars and braided ropes — keep the silhouette unobstructed with only subtle clay pots.
        Vector3 cWorld = Point(center, 0f);
        Vector3 right = new(MathF.Cos(headYaw), 0f, -MathF.Sin(headYaw));
        Vector3 fwd = new(MathF.Sin(headYaw), 0f, MathF.Cos(headYaw));
        ArroyoAsset? pot = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoClayPot02.glb");
        if (pot != null)
        {
            var p = pot.Scene.Instantiate<Node3D>();
            p.Name = "MonumentOfferingPot";
            p.Transform = GroundedTransform(pot, cWorld + right * 2.15f + fwd * 2.35f, 0.52f, 0.7f);
            container.AddChild(p);
        }
    }

    private void AddLivingCampfireFx(PreviewObject obj, ResourceScope resources)
    {
        Vector3 firePos = Point(obj.Position, 0f);
        float phase = HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 91) * Mathf.Tau;

        // Warm orange flickering firelight illuminating nearby hides, logs and villagers
        var fireLight = new OmniLight3D
        {
            Name = $"CampfireLight_{obj.Source.Offset}",
            Position = firePos + new Vector3(0f, 0.85f, 0f),
            LightColor = new Color("ff8c34"),
            LightEnergy = 2.65f,
            OmniRange = 7.8f,
            OmniAttenuation = 1.35f,
            ShadowEnabled = false
        };
        _world.AddChild(fireLight);
        _arroyoLights.Add(fireLight);

        var fxRoot = new Node3D { Name = $"CampfireFx_{obj.Source.Offset}", Position = firePos };

        // Glowing hot ember coal bed nestled inside the stone ring
        var emberMat = resources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("2a1106"),
            EmissionEnabled = true,
            Emission = new Color("ff4c0a"),
            EmissionEnergyMultiplier = 3.2f,
            Roughness = 0.9f
        });
        var emberMesh = resources.Own(new CylinderMesh { TopRadius = 0.34f, BottomRadius = 0.44f, Height = 0.08f, RadialSegments = 12 });
        fxRoot.AddChild(new MeshInstance3D
        {
            Name = "EmberBed",
            Mesh = emberMesh,
            MaterialOverride = emberMat,
            Position = new Vector3(0f, 0.06f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });

        // Layered dancing flame cones (golden core + orange flame tongues)
        var flameMat = resources.Own(new ShaderMaterial { Shader = _campfireFlameShader });
        flameMat.SetShaderParameter("phase_offset", phase);
        var flameMeshA = resources.Own(new CylinderMesh { TopRadius = 0.01f, BottomRadius = 0.24f, Height = 0.68f, RadialSegments = 7, Rings = 3 });
        var flameMeshB = resources.Own(new CylinderMesh { TopRadius = 0.01f, BottomRadius = 0.16f, Height = 0.52f, RadialSegments = 6, Rings = 2 });
        fxRoot.AddChild(new MeshInstance3D
        {
            Name = "FlameCore",
            Mesh = flameMeshA,
            MaterialOverride = flameMat,
            Position = new Vector3(0f, 0.38f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
        fxRoot.AddChild(new MeshInstance3D
        {
            Name = "FlameTongue",
            Mesh = flameMeshB,
            MaterialOverride = flameMat,
            Position = new Vector3(0.08f, 0.30f, -0.05f),
            RotationDegrees = new Vector3(6f, 40f, -8f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });

        // Soft drifting campfire smoke puffs rising gently into the desert air
        var smokeQuad = resources.Own(new QuadMesh { Size = new Vector2(0.85f, 0.85f) });
        for (int s = 0; s < 3; s++)
        {
            var smokeMat = resources.Own(new ShaderMaterial { Shader = _campfireSmokeShader });
            smokeMat.SetShaderParameter("phase_offset", phase + s * 0.333f);
            fxRoot.AddChild(new MeshInstance3D
            {
                Name = $"SmokeWisp_{s}",
                Mesh = smokeQuad,
                MaterialOverride = smokeMat,
                Position = new Vector3(0f, 0.62f, 0f),
                RotationDegrees = new Vector3(-28f, -45f + s * 35f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        _world.AddChild(fxRoot);
        _arroyoDressingNodes.Add(fxRoot);
    }

    private void BuildArroyoEnvironmentalDressing(
        int mapId,
        List<(GroundPoint Center, float Radius, float Yaw)> yurtCenters,
        List<GroundPoint> campfirePositions,
        ResourceScope resources)
    {
        if (_layout == null) return;

        // Build fast lookup of occupied/walkable context so storytelling props hug tent walls & firepits without cluttering paths!
        var dressingRoot = new Node3D { Name = "ArroyoStorytellingDressing" };
        var batchedProps = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        void QueueProp(string file, Vector3 pos, float targetWidth, float yaw, float sinkY = 0f, float scaleYMult = 1f)
        {
            string full = file.StartsWith("res://", StringComparison.OrdinalIgnoreCase) ? file : ArroyoOverhaulDir + file;
            ArroyoAsset? a = LoadArroyoAsset(full);
            if (a == null) return;
            if (!batchedProps.TryGetValue(full, out var list))
                batchedProps[full] = list = new List<Transform3D>();
            list.Add(GroundedTransform(a, pos, targetWidth, yaw, sinkY, scaleYMult));
        }

        // 1) Lived-in tribal vignettes hugging ONLY the solid back-east (+X) or back-north (-Z) walls of each lodge
        // (keeping EVERY front-right +Z and front-left -X tent doorway 100% clear and unobstructed!)
        for (int i = 0; i < yurtCenters.Count; i++)
        {
            var (yc, _, doorAngle) = yurtCenters[i];
            bool opensFrontLeft = MathF.Abs(doorAngle) > 0.5f;
            Vector3 cWorld = Point(yc, 0f);

            if (mapId == ArroyoSceneryCatalog.VillageMapId)
            {
                // Always place hide racks on the solid +X (east/back-right) wall away from BOTH +Z and -X doorways!
                Vector3 rackPos = cWorld + new Vector3(3.85f, 0f, -1.65f);
                QueueProp(i % 2 == 0 ? "ArroyoHideRackBighorn.glb" : "ArroyoHideRackGecko.glb", rackPos, 1.75f, 0.12f);

                // Vault 13 pottery, woven baskets & herbalist mortar hugging the solid wall away from the entrance
                Vector3 basketPos = opensFrontLeft
                    ? cWorld + new Vector3(1.65f, 0f, 5.05f)   // solid +Z wall on yar1* tents
                    : cWorld + new Vector3(-3.65f, 0f, 2.15f); // solid -X wall on yar2* tents
                QueueProp(i % 2 == 0 ? ArroyoVault13Dir + "V13_ClayBucket.glb" : ArroyoVault13Dir + "V13_VaseShort.glb", basketPos, 0.54f, 0.6f);
                QueueProp(i == 0 ? ArroyoVault13Dir + "V13_MortarPestle.glb" : ArroyoVault13Dir + "V13_VaseTall.glb",
                    basketPos + new Vector3(0.45f, 0f, 0.25f), i == 0 ? 0.56f : 0.42f, 1.4f);

                if (i % 2 == 1)
                {
                    Vector3 cratePos = cWorld + new Vector3(3.75f, 0f, 1.85f);
                    QueueProp("ArroyoWoodCrate.glb", cratePos, 0.84f, 0.25f);
                    QueueProp("ArroyoWoodBarrel.glb", cratePos + new Vector3(0.55f, 0f, -0.45f), 0.70f, 0.9f);
                }
            }
            else if (mapId == ArroyoSceneryCatalog.BridgeMapId)
            {
                // Keep Arroyo Bridge camp silhouettes faithful & uncluttered (subtle clay pot tucked behind back wall only)
                Vector3 potPos = cWorld + new Vector3(3.65f, 0f, -1.55f);
                QueueProp(i == 0 ? ArroyoVault13Dir + "V13_ClayBucket.glb" : ArroyoVault13Dir + "V13_VaseShort.glb", potPos, 0.54f, 0.45f);
            }
        }

        // 2) Campfire firewood stacks & roasting spitted gecko
        for (int i = 0; i < campfirePositions.Count; i++)
        {
            Vector3 fp = Point(campfirePositions[i], 0f);
            float a = i * 1.9f + 0.6f;
            QueueProp("ArroyoFirewood.glb", fp + new Vector3(MathF.Sin(a) * 1.18f, 0f, MathF.Cos(a) * 1.18f), 0.95f, a + 0.8f);
            if (mapId == ArroyoSceneryCatalog.VillageMapId && i % 3 == 0)
                QueueProp("ArroyoSpittedGecko.glb", fp + new Vector3(0f, 0f, 0f), 1.38f, a);
        }

        // 3) Brahmin Corral wooden watering trough (Map 4) placed cleanly beside the first Brahmin pen interior
        if (mapId == ArroyoSceneryCatalog.VillageMapId)
        {
            PreviewObject? firstBrahmin = _layout.Objects.FirstOrDefault(o => !o.Hidden && o.Source.Header.Pid == CombatSfxResolver.BrahminPid);
            if (firstBrahmin != null)
            {
                Vector3 bp = Point(firstBrahmin.Position, 0f);
                QueueProp("ArroyoWaterTrough.glb", bp + new Vector3(-1.85f, 0f, -1.65f), 1.95f, 0.08f);
                QueueProp("ArroyoWoodBarrel.glb", bp + new Vector3(-2.95f, 0f, -1.65f), 0.76f, 0.5f);
            }
        }

        // Emit one MultiMesh per unique storytelling asset for crisp batched Forward+ rendering
        foreach (var (assetPath, transforms) in batchedProps)
        {
            if (transforms.Count == 0) continue;
            ArroyoAsset? asset = LoadArroyoAsset(assetPath);
            if (asset == null) continue;
            string stem = Path.GetFileNameWithoutExtension(assetPath);
            foreach (ArroyoPart part in asset.Parts)
            {
                var multi = resources.Own(new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = part.Mesh,
                    InstanceCount = transforms.Count,
                    VisibleInstanceCount = transforms.Count
                });
                for (int i = 0; i < transforms.Count; i++)
                    multi.SetInstanceTransform(i, transforms[i] * part.Transform);
                var dressNode = new MultiMeshInstance3D
                {
                    Name = "ArroyoDress_" + stem,
                    Multimesh = multi,
                    MaterialOverride = part.Material,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                    LodBias = 0.7f
                };
                if (stem.Contains("Rack", StringComparison.OrdinalIgnoreCase)
                    || stem.Contains("Crate", StringComparison.OrdinalIgnoreCase)
                    || stem.Contains("Barrel", StringComparison.OrdinalIgnoreCase)
                    || stem.Contains("Boulder", StringComparison.OrdinalIgnoreCase)
                    || stem.Contains("Trough", StringComparison.OrdinalIgnoreCase))
                    ApplyWallCutoutToMultiMesh(dressNode);
                dressingRoot.AddChild(dressNode);
            }
        }

        if (dressingRoot.GetChildCount() > 0)
        {
            _world.AddChild(dressingRoot);
            _arroyoDressingNodes.Add(dressingRoot);
        }
        else
        {
            dressingRoot.Free();
        }
    }

    private void BuildArroyoMicroFoliage(
        int mapId,
        List<(GroundPoint Center, float Radius, float Yaw)> yurtCenters,
        ResourceScope resources)
    {
        if (_layout == null) return;
        ArroyoAsset? grassA = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoGrassCluster01.glb");
        ArroyoAsset? grassB = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoGrassCluster02.glb");
        if (grassA == null && grassB == null) return;

        var tuftsA = new List<Transform3D>(256);
        var tuftsB = new List<Transform3D>(256);

        // Scatter organic ankle/knee-high dry desert grass tufts around trees, boulders, fences, scrub & desert fringe tiles
        // — giving Arroyo that signature Wasteland 2/3 grounded soil-to-prop transition while keeping packed village paths crisp!
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Hidden || obj.Kind is not (PreviewKind.Scenery or PreviewKind.Wall)) continue;
            int pid = obj.Source.Header.Pid;
            bool isAnchor = ArroyoSceneryCatalog.IsWoodenFenceWall(obj.Source)
                || pid is 33555377 or 33555378 or 33555379 or 33554751 or 33554752 or 33554753 // trees
                or 33554524 or 33554525 or 33554510 or 33554522 or 33554710 or 33554711 or 33554860 or 33554862 // rocks
                or 33554496 or 33554497 // cacti
                or 33554534 or 33554535 or 33554537; // desert scrub
            if (!isAnchor) continue;

            // Throttle density nicely on huge forest map 35 while keeping Map 4 & 5 lush around props
            uint h = ArroyoHash(obj.Source.Header.Tile, obj.Source.Offset, 307);
            if (mapId == ArroyoSceneryCatalog.GardenMapId && (h % 3u) != 0u) continue;
            if (mapId == ArroyoSceneryCatalog.VillageMapId && ArroyoSceneryCatalog.IsWoodenFenceWall(obj.Source) && (h % 2u) != 0u) continue;

            float angle = HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 401) * Mathf.Tau;
            float dist = 0.45f + HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 409) * 0.65f;
            var gp = new GroundPoint(obj.Position.X + MathF.Sin(angle) * dist, obj.Position.Z + MathF.Cos(angle) * dist);
            if (mapId == ArroyoSceneryCatalog.BridgeMapId)
            {
                var (sx, sy) = FalloutGrid.OriginalScreen(new GroundPoint(gp.X + _layout.Origin.X, gp.Z + _layout.Origin.Z));
                if (ArroyoBridgeCanyon.IsInsideCanyonBand(sx, sy, rimMarginPx: -8.0)) continue;
            }
            float gy = _arroyoTerrainPlan?.SampleHeight(gp) ?? 0f;
            if (gy < -0.35f) continue; // Keep dry grass on desert/rim ledges, not floating in deep chasm

            float width = 1.25f + HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 419) * 0.95f;
            float yaw = HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 431) * Mathf.Tau;
            if ((h & 1u) == 0u && grassA != null)
                tuftsA.Add(GroundedTransform(grassA, Point(gp, gy), width, yaw, sinkY: 0.04f, scaleYMult: 0.85f));
            else if (grassB != null)
                tuftsB.Add(GroundedTransform(grassB, Point(gp, gy), width * 0.92f, yaw, sinkY: 0.04f, scaleYMult: 0.85f));
        }

        // Also scatter subtle grass tufts hugging yurt skirt edges & monument rubble
        for (int i = 0; i < yurtCenters.Count; i++)
        {
            var (yc, rad, _) = yurtCenters[i];
            for (int k = 0; k < 4; k++)
            {
                float a = k * (Mathf.Pi * 0.5f) + 0.42f + i * 0.3f;
                var gp = new GroundPoint(yc.X + MathF.Sin(a) * (rad + 0.25f), yc.Z + MathF.Cos(a) * (rad + 0.25f));
                if (grassB != null)
                    tuftsB.Add(GroundedTransform(grassB, Point(gp, 0f), 1.35f, a, sinkY: 0.05f, scaleYMult: 0.8f));
            }
        }

        var grassRoot = new Node3D { Name = "ArroyoMicroFoliage" };
        void EmitGrassBatch(string name, ArroyoAsset? asset, List<Transform3D> list)
        {
            if (asset == null || list.Count == 0) return;
            foreach (ArroyoPart part in asset.Parts)
            {
                var multi = resources.Own(new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = part.Mesh,
                    InstanceCount = list.Count,
                    VisibleInstanceCount = list.Count
                });
                for (int i = 0; i < list.Count; i++)
                    multi.SetInstanceTransform(i, list[i] * part.Transform);
                grassRoot.AddChild(new MultiMeshInstance3D
                {
                    Name = name,
                    Multimesh = multi,
                    MaterialOverride = part.Material,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, // Grass tufts receive shadows & SSAO without noisy shadow acne
                    LodBias = 0.6f
                });
            }
        }
        EmitGrassBatch("ArroyoGrassA", grassA, tuftsA);
        EmitGrassBatch("ArroyoGrassB", grassB, tuftsB);

        if (grassRoot.GetChildCount() > 0)
        {
            _world.AddChild(grassRoot);
            _arroyoDressingNodes.Add(grassRoot);
        }
        else
        {
            grassRoot.Free();
        }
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
        UpdateArroyoYurtOcclusion();
        foreach (Node3D dress in _arroyoDressingNodes)
            if (IsInstanceValid(dress))
                dress.Visible = active && showScenery;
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

    /// <summary>
    /// Hides ONLY the conical <c>TentRoof</c> node when the player enters a tribal tent (keeping <c>TentWalls</c> standing,
    /// matching original Fallout 2's automatic roof fade so Hakunin, the Elder, beds, rugs and containers stay clearly visible).
    /// </summary>
    private void UpdateArroyoYurtOcclusion()
    {
        if (_arroyoYurtRegions.Count == 0) return;
        bool baseVisible = _natureEnabled && ArchitectureActive
            && (_hud.Filters.GetValueOrDefault("wall", true) || _hud.Filters.GetValueOrDefault("scenery", true));
        bool canCut = baseVisible && _walkerNode != null && _elevation == _travel?.Location.Elevation;
        Vector3 player = _walkerNode?.Position ?? Vector3.Zero;
        foreach (ArroyoYurtRegion yurt in _arroyoYurtRegions)
        {
            if (!IsInstanceValid(yurt.Container)) continue;
            bool inside = canCut
                && Math.Abs(player.X - yurt.Center.X) <= yurt.HalfX
                && Math.Abs(player.Z - yurt.Center.Z) <= yurt.HalfZ;
            if (yurt.RoofNode != null && IsInstanceValid(yurt.RoofNode))
            {
                yurt.Container.Visible = baseVisible;
                yurt.RoofNode.Visible = baseVisible && !inside;
            }
            else
            {
                yurt.Container.Visible = baseVisible && !inside;
            }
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
