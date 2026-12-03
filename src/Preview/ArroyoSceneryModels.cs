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
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_schlick_ggx;

// Natural desert mountain spring water trickling DOWNWARD over real matte grey stones:
// Uses local +Y height (v_local_y * freq + TIME * speed) so flow is 100% guaranteed downward toward the ground
// regardless of UV orientation, with translucent glistening specular ripples and subtle fine foam (ZERO neon glow!).
uniform vec3 water_tint : source_color = vec3(0.36, 0.44, 0.48);
uniform vec3 foam_color : source_color = vec3(0.84, 0.88, 0.90);

varying float v_local_y;
varying vec3 v_local_pos;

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

void vertex() {
    v_local_y = VERTEX.y;
    v_local_pos = VERTEX;
}

void fragment() {
    // Downward coordinate: 0.0 at top spring cleft (~1.62m), 1.0 at rock base (~0.04m)
    float down_t = clamp((1.62 - v_local_y) / 1.58, 0.0, 1.0);

    // Organic feathered rivulet edges breaking softly against stone facets
    float edge_jitter = (vnoise(vec2(v_local_y * 4.5 + TIME * 1.6, UV.x * 5.0)) - 0.5) * 0.22;
    float dist_x = abs(UV.x - 0.5) + edge_jitter;
    float half_w = mix(0.36, 0.46, down_t);
    float edge = smoothstep(half_w, half_w * 0.18, dist_x);

    // Soft emergence from inside the top rock cleft and soft merge into base cobbles
    float top_fade = smoothstep(0.0, 0.16, down_t);
    float bot_fade = smoothstep(1.0, 0.88, down_t);

    // Downward-scrolling multi-octave water threads (v_local_y + TIME moves crests toward LOWER y = DOWNWARD!)
    float n1 = vnoise(vec2(UV.x * 9.5 + v_local_pos.x * 3.0,  v_local_y * 4.2 + TIME * 2.4));
    float n2 = vnoise(vec2(UV.x * 19.0 - 3.7,                  v_local_y * 9.5 + TIME * 4.1));
    float n3 = vnoise(vec2(UV.x * 31.0 + 1.9,                  v_local_y * 16.0 + TIME * 5.8));
    float thread = n1 * 0.48 + n2 * 0.34 + n3 * 0.18;

    // Subtle aerated foam ONLY along narrow fast crests & natural rock-step/base splashes (NEVER solid opaque white!)
    float crest_foam = smoothstep(0.56, 0.86, thread);
    float step_foam = smoothstep(0.62, 0.92, sin(down_t * 9.5 - TIME * 0.5) * 0.5 + 0.5) * 0.22 * n2;
    float base_splash = smoothstep(0.76, 0.96, down_t) * (0.28 + 0.34 * n2);
    float foam = clamp(crest_foam * 0.58 + step_foam + base_splash, 0.0, 0.85);

    // Animated water-surface normal perturbation so desert sunlight glints naturally off downward ripples
    float dnx = (vnoise(vec2(UV.x * 16.0 + 0.25, v_local_y * 9.0 + TIME * 3.8)) - n2) * 1.4;
    float dny = (vnoise(vec2(UV.x * 16.0,        v_local_y * 9.0 + 0.25 + TIME * 3.8)) - n2) * 1.4;
    NORMAL_MAP = normalize(vec3(dnx, dny, 1.0)) * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = 0.65;

    ALBEDO = mix(water_tint, foam_color, smoothstep(0.18, 0.82, foam));
    ROUGHNESS = mix(0.08, 0.32, foam);
    SPECULAR = 0.78;
    // Zero artificial self-glow — responds purely to real sun/sky/shadow lighting!
    EMISSION = vec3(0.0);
    ALPHA = clamp(edge * top_fade * bot_fade * (0.22 + 0.50 * foam + 0.14 * n1), 0.0, 0.74);
}
";

    private const string WaterfallSeepageShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_schlick_ggx;

float hash21(vec2 p) {
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 19.19);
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
    float n_edge = vnoise(UV * 6.5 + vec2(0.3, TIME * 0.25)) * 0.34;
    float mask = smoothstep(0.95, 0.24, r + n_edge);
    if (mask < 0.02) discard;
    // Outward-expanding ripples from where the spring trickle lands on the wet cobbles
    float ripples = sin(r * 18.0 - TIME * 4.2) * 0.5 + 0.5;
    float mist = smoothstep(0.58, 0.90, vnoise(UV * 13.0 + vec2(0.0, TIME * 1.4)));
    float impact = smoothstep(0.42, 0.05, r) * (0.35 + 0.45 * ripples);
    float foam = clamp(impact * 0.55 + mist * 0.25 * smoothstep(0.65, 0.1, r), 0.0, 0.68);
    // Damp darkened wet-stone seepage film with subtle frothy impact rings (zero glow, natural sunlit sheen!)
    ALBEDO = mix(vec3(0.14, 0.16, 0.16), vec3(0.76, 0.81, 0.84), foam);
    ROUGHNESS = mix(0.12, 0.34, foam);
    SPECULAR = 0.72;
    EMISSION = vec3(0.0);
    ALPHA = clamp(mask * (0.28 + 0.36 * foam), 0.0, 0.60);
}
";

    private const string CaveThresholdShadowShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded;

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float d = length(vec2(p.x * 0.95, p.y * 1.15));
    float fade = smoothstep(1.0, 0.20, d);
    // Gentle soft cast shadow at cave entrance threshold (NEVER opaque #000000 black!)
    ALBEDO = vec3(0.06, 0.045, 0.032);
    ALPHA = fade * 0.44;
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
    private Shader? _waterfallSeepageShader;
    private Shader? _caveThresholdShadowShader;
    private ArrayMesh? _goldenGrassMesh0, _goldenGrassMesh1;
    private StandardMaterial3D? _goldenGrassMaterial;
    private ArrayMesh? _arroyoDryGrassMesh0, _arroyoDryGrassMesh1;
    private StandardMaterial3D? _arroyoDryGrassMaterial;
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
        _arroyoTempleEntranceAnchor = null;
        _arroyoPropCount = _arroyoStructureCount = _arroyoMissingCount = 0;
        if (_layout == null || _campaign == null || !ArroyoSceneryCatalog.IsArroyoExteriorMap(_campaign.CurrentMap)) return;

        int mapId = _campaign.CurrentMap;
        using var resources = new ResourceScope();

        _campfireFlameShader ??= _resources.Own(new Shader { Code = CampfireFlameShaderCode });
        _campfireSmokeShader ??= _resources.Own(new Shader { Code = CampfireSmokeShaderCode });
        _toxicGooShader ??= _resources.Own(new Shader { Code = ToxicGooShaderCode });
        _waterfallStreamShader ??= _resources.Own(new Shader { Code = WaterfallStreamShaderCode });
        _waterfallSeepageShader ??= _resources.Own(new Shader { Code = WaterfallSeepageShaderCode });
        _caveThresholdShadowShader ??= _resources.Own(new Shader { Code = CaveThresholdShadowShaderCode });

        // 1) Multi-hex structures (weathered tribal hide lodges, Vault Dweller monument, Great Bridge & Zion canyon walls).
        ArroyoStructureCluster[] structures = ArroyoSceneryCatalog.BuildStructures(mapId, _layout.Objects);
        ArroyoStructureCluster[] yurtClusters = structures.Where(c => c.Category == ArroyoSceneryCategory.Yurt).ToArray();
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
            else if (cluster.Id == "ArroyoGardenCliffWall")
            {
                BuildGardenCliffWallAssembly(container, resources);
            }
            else if (cluster.Id == "ArroyoBrahminCorral")
            {
                BuildBrahminCorralAssembly(container, cluster, resources);
            }
            else if (cluster.Id == "ArroyoTempleEntrance")
            {
                BuildTempleEntranceAssembly(container, asset, cluster.Center, resources);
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
            if (cluster.Id != "ArroyoTempleEntrance"
                && cluster.Category is ArroyoSceneryCategory.Yurt or ArroyoSceneryCategory.Cliff or ArroyoSceneryCategory.TribalProp or ArroyoSceneryCategory.Fence)
                ApplyWallCutoutToNode(container);
            _arroyoStructureCount++;
        }

        // 2) Single-object Arroyo props (well, campfires, rustic corral fences, gate, crops, cacti, varied trees, boulders, totems, cart, goo/water).
        // On Map 126 (artemple.map) outside --nature-test / tall-cover audit, visually upgrade NaturePresentation's
        // 138 tree7/8/9 trees (burnt stumps) and 23 pale Commonwealth rocks to Arroyo's cohesive desert canyon grove
        // & dark Mojave boulders while keeping NatureModels counts, picking, descriptions and --nature-test completely intact.
        bool upgradeTempleGrove = mapId == ArroyoSceneryCatalog.TempleMapId && !_natureTest && !_coverTallAuditTest;
        var fences = _layout.Objects.Where(o => !o.Hidden && ArroyoSceneryCatalog.IsWoodenFenceWall(o.Source)).ToArray();
        var allResolved = _layout.Objects
            .Where(o => !o.Hidden && !structureMembers.Contains(o.Source.Key))
            .Select(o => (Object: o, Spec: ArroyoSceneryCatalog.ResolveSingle(mapId, o.Source)
                ?? (upgradeTempleGrove ? ArroyoSceneryCatalog.ResolveTempleEntranceTree(o.Source) ?? ArroyoSceneryCatalog.ResolveTempleEntranceRock(o.Source) : null)))
            .Where(p => p.Spec != null)
            .ToArray();

        // 2a) Custom-shaded puddles (Map 35 Fallout 4 Glowing Sea radioactive pools & Map 4 desert spring cascade)
        ArrayMesh radPoolMesh = BuildRadioactivePoolMesh(resources);
        ShaderMaterial? fo4GooMat = CreateFo4RadioactivePoolMaterial(resources);
        ShaderMaterial fallbackGooMat = resources.Own(new ShaderMaterial { Shader = _toxicGooShader });
        ArroyoAsset? radGooSplat = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoRadGooSplat.glb");
        StandardMaterial3D? fo4CrustMat = null;
        if (radGooSplat != null)
        {
            fo4CrustMat = resources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.16f, 0.42f, 0.08f, 0.88f),
                AlbedoTexture = LoadRadPoolTexture("goopuddle_d.png"),
                NormalEnabled = LoadRadPoolTexture("goopuddle_n.png") != null,
                NormalTexture = LoadRadPoolTexture("goopuddle_n.png"),
                NormalScale = 1.15f,
                Roughness = 0.34f,
                Metallic = 0.0f,
                EmissionEnabled = true,
                Emission = new Color(0.04f, 0.24f, 0.02f),
                EmissionEnergyMultiplier = 0.42f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            });
        }
        var waterMesh = resources.Own(new CylinderMesh { TopRadius = 1.0f, BottomRadius = 1.0f, Height = 0.04f, RadialSegments = 20 });
        var waterMat = resources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("1b2b2e"),
            Roughness = 0.14f,
            Metallic = 0.15f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha
        });
        var toxicPairs = allResolved
            .Where(p => p.Spec!.Category == ArroyoSceneryCategory.ToxicPool)
            .ToArray();
        int toxicGlowLights = 0;
        foreach (var pair in allResolved.Where(p => p.Spec!.Category is ArroyoSceneryCategory.ToxicPool or ArroyoSceneryCategory.WaterPool))
        {
            PreviewObject obj = pair.Object;
            ArroyoPropSpec spec = pair.Spec!;
            if (!_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body)) continue;
            foreach (Node child in body.GetChildren())
                if (child is VisualInstance3D visual && !_arroyoOriginals.ContainsKey(visual))
                    _arroyoOriginals.Add(visual, visual.Visible);

            bool isToxic = spec.Category == ArroyoSceneryCategory.ToxicPool;
            if (!isToxic && mapId == ArroyoSceneryCatalog.VillageMapId)
            {
                BuildCliffWaterfallAssembly(obj.Position, resources);
            }
            else if (isToxic)
            {
                // Guarantee distinct, non-overlapping radioactive puddles by bounding each pool's outer radius
                // strictly below half the distance to its nearest neighboring pool (matching original FO2 argarden.map!).
                double nearestPoolDist = 99.0;
                foreach (var other in toxicPairs)
                {
                    if (other.Object.Source.Key == obj.Source.Key) continue;
                    double dx = other.Object.Position.X - obj.Position.X;
                    double dz = other.Object.Position.Z - obj.Position.Z;
                    double d = Math.Sqrt(dx * dx + dz * dz);
                    if (d > 0.05 && d < nearestPoolDist) nearestPoolDist = d;
                }
                bool isLargeSlime = obj.Source.Header.Pid is 33555033 or 33555034 or 33555035;
                float maxSafeR = (float)Math.Clamp(nearestPoolDist * 0.44, 0.56, isLargeSlime ? 1.06 : 0.80);
                float baseR = MathF.Min(isLargeSlime ? 1.04f : 0.78f, maxSafeR);
                float rx = baseR * (0.88f + HashFloat(obj.Source.Header.Tile, 11) * 0.18f);
                float rz = baseR * (0.82f + HashFloat(obj.Source.Header.Tile, 29) * 0.18f);
                float yaw = HashFloat(obj.Source.Header.Tile, 7) * Mathf.Tau;
                var poolRoot = new Node3D { Name = $"ArroyoToxicPool_{obj.Source.Offset}", Position = Point(obj.Position, 0.004f) };
                poolRoot.AddChild(new MeshInstance3D
                {
                    Name = "Fo4RadBasin",
                    Mesh = radPoolMesh,
                    MaterialOverride = fo4GooMat ?? fallbackGooMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Transform = new Transform3D(new Basis(Vector3.Up, yaw).Scaled(new Vector3(rx, 1f, rz)), Vector3.Zero)
                });
                // Subtle FO4 frothy plasma goo 3D texture relief (ashpileplasmagoo.nif) kept strictly inside each non-overlapping core
                if (isLargeSlime && radGooSplat != null && baseR >= 0.80f && (ArroyoHash(obj.Source.Header.Tile, 53) % 2u) == 0u)
                {
                    var splatNode = radGooSplat.Scene.Instantiate<Node3D>();
                    splatNode.Name = "Fo4GooCrust";
                    float splatW = MathF.Min(rx, rz) * 0.72f;
                    splatNode.Transform = GroundedTransform(radGooSplat, new Vector3(0f, 0.012f, 0f), splatW, yaw + 0.85f, sinkY: 0.020f, scaleYMult: 0.22f);
                    foreach (Node ch in splatNode.FindChildren("*", nameof(MeshInstance3D), true, false))
                    {
                        if (ch is not MeshInstance3D mi) continue;
                        mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                        if (fo4CrustMat != null) mi.MaterialOverride = fo4CrustMat;
                    }
                    poolRoot.AddChild(splatNode);
                }
                _world.AddChild(poolRoot);
                _arroyoDressingNodes.Add(poolRoot);
                if (isLargeSlime && toxicGlowLights < 2 && obj.Position.Z is >= -31.5 and <= -26.5)
                {
                    toxicGlowLights++;
                    var radLight = new OmniLight3D
                    {
                        Name = $"RadPoolGlow_{obj.Source.Offset}",
                        Position = Point(obj.Position, 0.50f),
                        LightColor = new Color("2cc41c"),
                        LightEnergy = 0.28f,
                        OmniRange = 4.2f,
                        OmniAttenuation = 1.9f,
                        ShadowEnabled = false
                    };
                    _world.AddChild(radLight);
                    _arroyoLights.Add(radLight);
                }
            }
            else
            {
                float rx = spec.TargetWidth * (0.46f + HashFloat(obj.Source.Header.Tile, 11) * 0.18f);
                float rz = spec.TargetWidth * (0.42f + HashFloat(obj.Source.Header.Tile, 29) * 0.18f);
                var puddle = new MeshInstance3D
                {
                    Name = $"ArroyoSpringPool_{obj.Source.Offset}",
                    Mesh = waterMesh,
                    MaterialOverride = waterMat,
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
            string batchBase = Path.GetFileNameWithoutExtension(group.Key);
            bool isGrassBatch = batchBase.Contains("Grass", StringComparison.OrdinalIgnoreCase);
            ArroyoAsset? asset = isGrassBatch ? null : LoadArroyoAsset(group.Key);
            if (!isGrassBatch && asset == null)
            {
                _arroyoMissingCount += group.Count();
                continue;
            }
            var placements = new List<ArroyoInstance>();
            float maxHoriz = asset != null ? Math.Max(0.01f, Math.Max(asset.Bounds.Size.X, asset.Bounds.Size.Z)) : 1.0f;
            bool runsAlongX = asset != null && asset.Bounds.Size.X > asset.Bounds.Size.Z;
            float flatLift = asset != null && asset.Bounds.Size.Y < 0.02f ? 0.025f : 0f;
            Vector3 anchor = asset != null
                ? asset.Bounds.Position + new Vector3(asset.Bounds.Size.X * 0.5f, 0f, asset.Bounds.Size.Z * 0.5f)
                : Vector3.Zero;

            foreach (var pair in group)
            {
                PreviewObject obj = pair.Object;
                ArroyoPropSpec spec = pair.Spec!;
                if (!_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body)) continue;

                foreach (Node child in body.GetChildren())
                    if (child is VisualInstance3D visual && !_natureOriginals.ContainsKey(visual) && !_arroyoOriginals.ContainsKey(visual))
                        _arroyoOriginals.Add(visual, visual.Visible);

                // Full organic 0..2pi rotation on natural flora/boulders so groves never look like cloned stamps!
                bool isOrganic = spec.Category is ArroyoSceneryCategory.Tree or ArroyoSceneryCategory.Crop
                    or ArroyoSceneryCategory.Plant or ArroyoSceneryCategory.Cactus or ArroyoSceneryCategory.Rock;
                float yaw = spec.AlignToNeighbors
                    ? ArroyoSceneryCatalog.ComputeFenceYaw(obj, fences) + (runsAlongX ? -Mathf.Pi * 0.5f : 0f) + spec.ExtraYawRadians
                    : isOrganic
                        ? HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 5) * Mathf.Tau + spec.ExtraYawRadians
                        : obj.Source.Header.Rotation * (Mathf.Pi / 3f) + spec.ExtraYawRadians;

                bool isCanyonTree = spec.AssetPath.Contains("Kla_Canyon_Tree_", StringComparison.OrdinalIgnoreCase);
                float variation = isCanyonTree
                    ? 0.88f + HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 17) * 0.24f
                    : isOrganic
                        ? 0.80f + HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 17) * 0.44f
                        : 1.0f;
                float scale = (spec.TargetWidth * variation) / maxHoriz;
                // ArroyoGardenPlanks.glb is authored 1:1 in world meters (5.8m long × 1.08m narrow × 0.14m flat) -> uniform scale!
                float scaleY = spec.Category == ArroyoSceneryCategory.Fence && !spec.AlignToNeighbors ? scale * 1.05f : scale;
                Basis basis = isCanyonTree
                    ? (new Basis(Vector3.Up, yaw)
                        * new Basis(Vector3.Right, (HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 71) - 0.5f) * 0.09f)
                        * new Basis(Vector3.Back, (HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 83) - 0.5f) * 0.09f))
                        .Scaled(new Vector3(scale, scaleY, scale))
                    : new Basis(Vector3.Up, yaw).Scaled(new Vector3(scale, scaleY, scale));
                GroundPoint visualPos = spec.Category is ArroyoSceneryCategory.Fence or ArroyoSceneryCategory.FenceGate
                    ? new GroundPoint(obj.Position.X, obj.Position.Z + ArroyoSceneryCatalog.FenceVisualZOffset(obj.Source))
                    : obj.Position;

                // Presentation-only anti-clipping: separate bowls sharing a hex with a tall jar, and keep lodge
                // interior/exterior pots, bowls, beds and firepits cleanly clear of TentWalls without moving colliders.
                bool isFlatRug = spec.AssetPath.Contains("ArroyoRug", StringComparison.OrdinalIgnoreCase);
                if (yurtClusters.Length > 0
                    && !isFlatRug
                    && spec.Category is ArroyoSceneryCategory.TribalProp or ArroyoSceneryCategory.Campfire)
                {
                    visualPos = ArroyoSceneryCatalog.ComputeSharedHexSeparation(obj, _layout.Objects, yurtClusters);
                    if (asset != null)
                    {
                        float sx = asset.Bounds.Size.X * scale;
                        float sz = asset.Bounds.Size.Z * scale;
                        float c = MathF.Abs(MathF.Cos(yaw));
                        float s = MathF.Abs(MathF.Sin(yaw));
                        float hx = 0.5f * (sx * c + sz * s);
                        float hz = 0.5f * (sx * s + sz * c);
                        visualPos = ArroyoSceneryCatalog.ComputeYurtClearancePosition(visualPos, hx, hz, yurtClusters);
                    }
                }
                else if (spec.Category == ArroyoSceneryCategory.TribalProp && !isFlatRug)
                {
                    visualPos = ArroyoSceneryCatalog.ComputeSharedHexSeparation(obj, _layout.Objects, yurtClusters);
                }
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
                else if (isCanyonTree) groundY -= 0.08f;
                else if (spec.AssetPath.Contains("BridgeDeadScrub01", StringComparison.OrdinalIgnoreCase)
                    || spec.AssetPath.Contains("BridgeDeadScrub02", StringComparison.OrdinalIgnoreCase)) groundY -= 0.24f;
                else if (obj.Source.Header.Pid == 33554977) groundY += 0.055f;
                else if (isGrassBatch) groundY -= 0.03f;
                // FO4 rests its campfire on an ash mound 13.7 units up; without the mound the logs' feet go under.
                if (spec.AssetPath == KlamathSceneryCatalog.Fo4CampfireAsset)
                    groundY -= (KlamathSceneryCatalog.Fo4CampfireGroundUnits - KlamathSceneryCatalog.Fo4CampfireBottomUnits) * 0.0128f;

                Transform3D placement = isGrassBatch
                    ? GoldenGrassTransform(Point(visualPos, groundY), spec.TargetWidth * variation * 0.88f, 0.92f + HashFloat(obj.Source.Header.Tile, 73) * 0.24f, yaw, sinkY: 0.02f)
                    : new Transform3D(basis, Point(visualPos, groundY) - basis * anchor);

                if (!isGrassBatch && asset != null)
                {
                    string effAssetPath = spec.AssetPath;
                    ArroyoAsset effAsset = asset;
                    bool effSolid = false;
                    float effShrink = 0.16f;
                    bool effCastShadow = spec.Category is not (ArroyoSceneryCategory.Plant or ArroyoSceneryCategory.Crop);
                    bool effWallCutout = spec.Category is ArroyoSceneryCategory.Tree or ArroyoSceneryCategory.Cliff
                        or ArroyoSceneryCategory.Fence or ArroyoSceneryCategory.FenceGate or ArroyoSceneryCategory.Rock
                        or ArroyoSceneryCategory.Well or ArroyoSceneryCategory.TribalProp or ArroyoSceneryCategory.Cactus
                        or ArroyoSceneryCategory.Plant or ArroyoSceneryCategory.Crop;

                    bool emitBatch = ResolveAuthoredPropPlacement(
                        obj.Source.Key,
                        "map_object",
                        $"{spec.DisplayLabel}_{obj.Source.Offset}",
                        ref effAssetPath,
                        ref effAsset,
                        ref placement,
                        ref effSolid,
                        ref effShrink,
                        ref effCastShadow,
                        ref effWallCutout,
                        out bool hiddenByOverride,
                        sourceObject: obj);

                    if (hiddenByOverride)
                        continue;

                    if (emitBatch)
                    {
                        if (string.Equals(effAssetPath, group.Key, StringComparison.OrdinalIgnoreCase))
                        {
                            placements.Add(new ArroyoInstance(obj.Source.Key, placement, obj.Kind));
                        }
                        else
                        {
                            PivotFromTransform(effAsset, placement, out Vector3 spPos, out Vector3 spRot, out Vector3 spScl);
                            SpawnBottomCenteredAssetNode(
                                _world, $"ArroyoOverride_{obj.Source.Offset}", effAsset, spPos, spRot, spScl,
                                castShadow: effCastShadow, wallCutout: effWallCutout);
                        }
                    }
                }
                else
                {
                    placements.Add(new ArroyoInstance(obj.Source.Key, placement, obj.Kind));
                }
                _arroyoLabels[obj.Source.Key] = spec.DisplayLabel;
                body.SetMeta("arroyo_prop", spec.MetaPropOverride ?? Path.GetFileNameWithoutExtension(spec.AssetPath));
                _arroyoPropCount++;

                if (spec.EmitWarmLight)
                {
                    campfirePositions.Add(visualPos);
                    AddLivingCampfireFx(obj, visualPos, resources);
                }
            }

            if (placements.Count == 0) continue;
            if (isGrassBatch)
            {
                int variant = batchBase.EndsWith("02", StringComparison.Ordinal) ? 1 : 0;
                ArrayMesh grassMesh = BuildArroyoDryGrassMesh(resources, variant);
                ArroyoInstance[] partInstances = placements.ToArray();
                var multi = resources.Own(new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = grassMesh,
                    InstanceCount = partInstances.Length,
                    VisibleInstanceCount = partInstances.Length
                });
                for (int i = 0; i < partInstances.Length; i++)
                    SetMultiMeshInstanceTransform(multi, i, partInstances[i].Transform);
                var node = new MultiMeshInstance3D
                {
                    Name = "Arroyo_" + batchBase,
                    Multimesh = multi,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    LodBias = 1.0f
                };
                _world.AddChild(node);
                _arroyoBatches.Add(new ArroyoBatch(node, partInstances));
                continue;
            }
            bool castPropShadows = group.Any(p => p.Spec!.Category is not (ArroyoSceneryCategory.Plant or ArroyoSceneryCategory.Crop));
            bool applyCutout = group.Any(p => p.Spec!.Category is ArroyoSceneryCategory.Tree or ArroyoSceneryCategory.Cliff or ArroyoSceneryCategory.Fence or ArroyoSceneryCategory.FenceGate or ArroyoSceneryCategory.Rock or ArroyoSceneryCategory.Well or ArroyoSceneryCategory.TribalProp or ArroyoSceneryCategory.Cactus or ArroyoSceneryCategory.Plant or ArroyoSceneryCategory.Crop);
            foreach (ArroyoPart part in asset!.Parts)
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
                    SetMultiMeshInstanceTransform(multi, i, partInstances[i].Transform);
                var node = new MultiMeshInstance3D
                {
                    Name = "Arroyo_" + batchBase,
                    Multimesh = multi,
                    MaterialOverride = part.Material,
                    CastShadow = castPropShadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                    LodBias = 0.75f
                };
                if (applyCutout)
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
                    if (child is VisualInstance3D visual && !_natureOriginals.ContainsKey(visual) && !_arroyoOriginals.ContainsKey(visual))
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

        // 2d) Replace loose collectible desert throwing rock (PID 19 beside Klint on artemple.map) inside its StaticBody3D
        // so picking up the stone cleanly hides its 3D mesh instead of showing a bright white provisional box!
        ArroyoAsset? groundRockAsset = LoadArroyoAsset(ArroyoBridgeDir + "BridgeDarkRock02.glb") ?? LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder04.glb");
        if (groundRockAsset != null)
        {
            foreach (PreviewObject rockObj in _layout.Objects.Where(o => !o.Hidden && ArroyoSceneryCatalog.IsArroyoGroundRock(o.Source)))
            {
                if (!_bodies.TryGetValue(rockObj.Source.Key, out StaticBody3D? body)) continue;
                foreach (Node child in body.GetChildren())
                    if (child is VisualInstance3D visual && !_arroyoOriginals.ContainsKey(visual))
                        _arroyoOriginals.Add(visual, visual.Visible);
                var rockNode = groundRockAsset.Scene.Instantiate<Node3D>();
                rockNode.Name = "ArroyoGroundRock";
                float bodyHalfY = Dimensions(PreviewKind.Item).Y * 0.5f;
                rockNode.Transform = GroundedTransform(groundRockAsset, new Vector3(0f, -bodyHalfY + 0.01f, 0f), 0.36f, 0.72f, sinkY: 0.02f, scaleYMult: 0.76f);
                body.AddChild(rockNode);
                _arroyoLabels[rockObj.Source.Key] = "Pedra do deserto";
                body.SetMeta("arroyo_prop", "ArroyoGroundRock");
                _arroyoPropCount++;
            }
        }

        // 3) Hide technical blocking boxes (block*.frm walls & scenery), border masks (BLACK002/003.frm) and flat pebble
        // decals (eggs5/6/7.frm) in Arroyo exterior maps when 3D scenery is active, keeping colliders intact.
        foreach (PreviewObject obj in _layout.Objects.Where(o =>
                     !o.Hidden && (IsWallFiller(o)
                                   || (o.Kind is PreviewKind.Wall or PreviewKind.Scenery && (o.Source.Header.Fid & 0xFFF) == 21)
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
        Color villageCliffTint = new(0.60f, 0.64f, 0.62f);
        TintCanyonCliffHierarchy(caveNode, resources, villageCliffTint);
        container.AddChild(caveNode);

        // Real 3D receding rocky cave tunnel interior with natural depth shadow falloff & soft desert bounce light
        // (replaces the flat unshaded pitch-black cylinder plug — matches User Screenshot 3's ribbed shadowed cavern throat!)
        ArroyoAsset? caveInterior = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoCaveInterior.glb");
        if (caveInterior != null)
        {
            var interiorNode = caveInterior.Scene.Instantiate<Node3D>();
            interiorNode.Name = "TempleExitCaveInterior";
            // Tuck cleanly behind ArroyoCaveEntrance's natural jagged sandstone arch so the arch frames the opening.
            interiorNode.Transform = new Transform3D(
                new Basis(Vector3.Up, caveFacingYaw).Scaled(new Vector3(1.12f, 1.12f, 1.16f)),
                cavePos + new Vector3(-0.32f, -0.04f, -1.25f));
            var tunnelDepthShader = resources.Own(new Shader
            {
                Code = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform float has_albedo = 0.0;
uniform float has_normal = 0.0;
uniform vec3 base_tint : source_color = vec3(0.38, 0.29, 0.22);
uniform float is_floor = 0.0;

varying float v_depth;

void vertex() {
    // Blender +Y tunnel depth exports to Godot -Z (0 at mouth, ~7.4 at rear wall)
    v_depth = clamp(-VERTEX.z / 7.2, 0.0, 1.0);
}

void fragment() {
    vec3 tex_col = has_albedo > 0.5 ? texture(albedo_tex, UV).rgb : base_tint;
    // Smooth natural cave depth shadow gradient: shaded sandstone mouth -> moody twilight ribs -> deep dark cavern
    float mouth_shade = mix(0.36, 0.50, is_floor);
    float falloff = mix(mouth_shade, 0.018, pow(v_depth, 0.85));
    // Subtle dark crevice contrast inside rock ribs so wall relief reads cleanly under dim bounce light
    vec3 shaded = tex_col * vec3(0.86, 0.78, 0.70) * falloff;
    ALBEDO = shaded;
    if (has_normal > 0.5) {
        NORMAL_MAP = texture(normal_tex, UV).rgb;
        NORMAL_MAP_DEPTH = mix(1.15, 0.85, is_floor);
    }
    ROUGHNESS = 0.95;
    SPECULAR = 0.12;
    METALLIC = 0.0;
    // Ambient occlusion suppresses outdoor directional skylight inside the deep cave throat
    AO = clamp(mix(0.62, 0.06, pow(v_depth, 0.72)), 0.05, 0.75);
}
"
            });
            foreach (Node ch in interiorNode.FindChildren("*", nameof(MeshInstance3D), true, false))
            {
                if (ch is not MeshInstance3D mi || mi.Mesh == null) continue;
                bool isFloor = mi.Name.ToString().Contains("Floor", StringComparison.OrdinalIgnoreCase);
                // Walls cast real shadow over the cave floor to block outdoor directional sun inside the cavern!
                mi.CastShadow = isFloor
                    ? GeometryInstance3D.ShadowCastingSetting.Off
                    : GeometryInstance3D.ShadowCastingSetting.DoubleSided;
                Material? srcMat = mi.GetActiveMaterial(0);
                var depthMat = resources.Own(new ShaderMaterial { Shader = tunnelDepthShader });
                depthMat.SetShaderParameter("is_floor", isFloor ? 1.0f : 0.0f);
                if (srcMat is StandardMaterial3D std)
                {
                    if (std.AlbedoTexture != null)
                    {
                        depthMat.SetShaderParameter("albedo_tex", std.AlbedoTexture);
                        depthMat.SetShaderParameter("has_albedo", 1.0f);
                    }
                    if (std.NormalTexture != null)
                    {
                        depthMat.SetShaderParameter("normal_tex", std.NormalTexture);
                        depthMat.SetShaderParameter("has_normal", 1.0f);
                    }
                }
                mi.MaterialOverride = depthMat;
            }
            container.AddChild(interiorNode);
        }
        // Subtle moody desert daylight bounce just inside the cave mouth + faint deep rock relief fill
        var caveMouthBounce = new OmniLight3D
        {
            Name = "TempleCaveMouthBounceLight",
            Position = cavePos + new Vector3(-0.30f, 1.35f, -1.75f),
            LightColor = new Color("c9986b"),
            LightEnergy = 0.42f,
            OmniRange = 5.2f,
            OmniAttenuation = 1.65f,
            ShadowEnabled = false
        };
        _world.AddChild(caveMouthBounce);
        _arroyoLights.Add(caveMouthBounce);
        var caveDeepFill = new OmniLight3D
        {
            Name = "TempleCaveDeepFillLight",
            Position = cavePos + new Vector3(-0.85f, 1.15f, -4.60f),
            LightColor = new Color("785e48"),
            LightEnergy = 0.18f,
            OmniRange = 4.8f,
            OmniAttenuation = 2.0f,
            ShadowEnabled = false
        };
        _world.AddChild(caveDeepFill);
        _arroyoLights.Add(caveDeepFill);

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
            TintCanyonCliffHierarchy(leftWall, resources, villageCliffTint);
            container.AddChild(leftWall);
        }
        if (wallB != null)
        {
            // Right cliff wall extending behind the dry Arroyo grove toward mount01 (32.91, -64.0)
            var rightWall = wallB.Scene.Instantiate<Node3D>();
            rightWall.Name = "TempleCliffWallRight";
            rightWall.Transform = GroundedTransform(wallB, cavePos + new Vector3(11.8f, 0f, -4.8f), 18.0f, -0.18f, sinkY: 1.1f, scaleYMult: 0.74f);
            TintCanyonCliffHierarchy(rightWall, resources, villageCliffTint);
            container.AddChild(rightWall);
        }
        // Solid sandstone boulders grounding the cliff flanks & upper rim smoothly into desert earth
        if (b1 != null)
        {
            var flankL = b1.Scene.Instantiate<Node3D>();
            flankL.Name = "TempleCliffButtressL";
            flankL.Transform = GroundedTransform(b1, cavePos + new Vector3(-12.4f, 0f, 0.2f), 5.8f, 0.9f, sinkY: 0.45f, scaleYMult: 0.85f);
            TintCanyonCliffHierarchy(flankL, resources, villageCliffTint);
            container.AddChild(flankL);
            var flankR = b1.Scene.Instantiate<Node3D>();
            flankR.Name = "TempleCliffButtressR";
            flankR.Transform = GroundedTransform(b1, cavePos + new Vector3(7.6f, 0f, -2.6f), 5.6f, -0.8f, sinkY: 0.45f, scaleYMult: 0.82f);
            TintCanyonCliffHierarchy(flankR, resources, villageCliffTint);
            container.AddChild(flankR);
        }
        if (b2 != null)
        {
            var topCap = b2.Scene.Instantiate<Node3D>();
            topCap.Name = "TempleCliffRidgeLeft";
            topCap.Transform = GroundedTransform(b2, cavePos + new Vector3(-6.8f, 0f, -3.8f), 7.6f, 1.4f, sinkY: 0.35f, scaleYMult: 0.95f);
            TintCanyonCliffHierarchy(topCap, resources, villageCliffTint);
            container.AddChild(topCap);
        }
        if (b3 != null)
        {
            var footR = b3.Scene.Instantiate<Node3D>();
            footR.Name = "TempleCliffFootRockR";
            footR.Transform = GroundedTransform(b3, cavePos + new Vector3(4.3f, 0f, -0.8f), 2.6f, 0.5f, sinkY: 0.18f, scaleYMult: 0.70f);
            TintCanyonCliffHierarchy(footR, resources, villageCliffTint);
            container.AddChild(footR);
        }

        // Authentic desert clay water jug & scattered cliff-foot gravel/pebbles right beside the cave entrance (User Screenshot 3!)
        ArroyoAsset? cavePot = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoClayPot02.glb")
            ?? LoadArroyoAsset(ArroyoVault13Dir + "V13_VaseWide.glb");
        if (cavePot != null)
        {
            var jug = cavePot.Scene.Instantiate<Node3D>();
            jug.Name = "TempleCaveWaterJug";
            jug.Transform = GroundedTransform(cavePot, cavePos + new Vector3(2.62f, 0f, 0.92f), 0.62f, 0.42f, sinkY: 0.03f);
            container.AddChild(jug);
        }
        ArroyoAsset? rubble = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoRubblePile01.glb");
        if (rubble != null)
        {
            var gravelL = rubble.Scene.Instantiate<Node3D>();
            gravelL.Name = "TempleCaveGravelLeft";
            gravelL.Transform = GroundedTransform(rubble, cavePos + new Vector3(-4.1f, 0f, 0.65f), 3.4f, 0.35f, sinkY: 0.10f, scaleYMult: 0.38f);
            container.AddChild(gravelL);
            var gravelR = rubble.Scene.Instantiate<Node3D>();
            gravelR.Name = "TempleCaveGravelRight";
            gravelR.Transform = GroundedTransform(rubble, cavePos + new Vector3(5.2f, 0f, -0.35f), 3.8f, -0.55f, sinkY: 0.10f, scaleYMult: 0.36f);
            container.AddChild(gravelR);
        }
    }

    private void BuildCliffWaterfallAssembly(GroundPoint waterPos, ResourceScope resources)
    {
        // Real sculpted wet-boulder mountain spring cascade on the left cliff beside the cave exit (cavwater.frm, User Screenshot 3):
        // Uses 11 real darkened wet FO4 boulders with a physically conforming narrow translucent frothy water stream (NO generic blue slab/disc!).
        Vector3 basePos = Point(waterPos, 0f);
        var root = new Node3D { Name = "ArroyoCliffWaterfall", Position = basePos };

        ArroyoAsset? wfAsset = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoCaveWaterfall.glb");
        var streamMat = resources.Own(new ShaderMaterial { Shader = _waterfallStreamShader });
        var seepageMat = resources.Own(new ShaderMaterial { Shader = _waterfallSeepageShader });

        if (wfAsset != null)
        {
            var wfNode = wfAsset.Scene.Instantiate<Node3D>();
            wfNode.Name = "WaterfallSculptedOutcrop";
            // Orient the rock cascade front (-Y in Blender -> +Z in Godot Y-up) cleanly toward the fixed isometric camera (-30° yaw).
            wfNode.Transform = new Transform3D(
                new Basis(Vector3.Up, -0.34f).Scaled(new Vector3(1.16f, 1.12f, 1.16f)),
                new Vector3(0.08f, -0.05f, -0.78f));
            foreach (Node child in wfNode.FindChildren("*", nameof(MeshInstance3D), true, false))
            {
                if (child is not MeshInstance3D mi) continue;
                string nm = mi.Name.ToString();
                if (nm.Contains("WaterfallStream", StringComparison.OrdinalIgnoreCase))
                {
                    mi.MaterialOverride = streamMat;
                    mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                }
                else if (nm.Contains("WaterfallSeepage", StringComparison.OrdinalIgnoreCase))
                {
                    mi.MaterialOverride = seepageMat;
                    mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                }
            }
            root.AddChild(wfNode);
        }
        else
        {
            // Graceful fallback if ArroyoCaveWaterfall.glb is unavailable
            ArroyoAsset? b3 = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder03.glb");
            if (b3 != null)
            {
                var rockBack = b3.Scene.Instantiate<Node3D>();
                rockBack.Name = "WaterfallRockBack";
                rockBack.Transform = GroundedTransform(b3, new Vector3(-0.65f, 0f, -2.05f), 4.8f, 0.35f, sinkY: 0.2f, scaleYMult: 1.42f);
                root.AddChild(rockBack);
            }
            root.AddChild(new MeshInstance3D
            {
                Name = "WaterfallRibbon",
                Mesh = resources.Own(new QuadMesh { Size = new Vector2(0.85f, 2.85f), SubdivideWidth = 4, SubdivideDepth = 8 }),
                MaterialOverride = streamMat,
                Position = new Vector3(-0.32f, 1.38f, -0.72f),
                Rotation = new Vector3(-0.28f, -0.45f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        _world.AddChild(root);
        _arroyoDressingNodes.Add(root);
    }

    private void DressVaultDwellerMonument(Node3D container, GroundPoint center, float headYaw)
    {
        // The custom ArroyoChosenOneShrine.glb already integrates the carved Vault Dweller head, rear crag spire,
        // flanking totemic stone pillars and braided ropes — keep the silhouette 100% faithful to the original without extra props.
    }

    /// <summary>
    /// Builds a clean, razor-straight 4-sided rustic timber ranch corral for Arroyo Village's Brahmin pen
    /// (<c>arvillag.map</c>) aligned flush to the exact wall perimeter, closing Fallout 2's NW/SE corner gaps and
    /// aligning the South wooden gate cleanly inline with the South fence run (zero crooked or overlapping segments!).
    /// </summary>
    private void BuildBrahminCorralAssembly(Node3D container, ArroyoStructureCluster cluster, ResourceScope resources)
    {
        if (_layout == null) return;
        var memberSet = new HashSet<string>(cluster.MemberKeys, StringComparer.Ordinal);
        PreviewObject[] members = _layout.Objects.Where(o => memberSet.Contains(o.Source.Key)).ToArray();
        if (members.Length == 0) return;

        // Measure exact orthogonal rectangle from original wall tiles (accounting for hex-stagger visual Z offset)
        PreviewObject[] walls = members.Where(o => ArroyoSceneryCatalog.IsWoodenFenceWall(o.Source)).ToArray();
        if (walls.Length == 0) walls = members;
        float minX = (float)walls.Min(o => o.Position.X);
        float maxX = (float)walls.Max(o => o.Position.X);
        float minZ = (float)walls.Min(o => o.Position.Z + ArroyoSceneryCatalog.FenceVisualZOffset(o.Source));
        float maxZ = (float)walls.Max(o => o.Position.Z + ArroyoSceneryCatalog.FenceVisualZOffset(o.Source));

        PreviewObject? gateObj = members.FirstOrDefault(o => o.Source.Header.Pid == 33554519);
        float gateX = gateObj != null ? (float)gateObj.Position.X : (minX + maxX) * 0.5f;
        const float gateHalfWidth = 0.96f;
        float gateLeft = Math.Clamp(gateX - gateHalfWidth, minX + 1.5f, maxX - 3.5f);
        float gateRight = Math.Clamp(gateX + gateHalfWidth, gateLeft + 1.4f, maxX - 1.5f);

        ArroyoAsset? railA = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoCorralRail01.glb");
        ArroyoAsset? railB = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoCorralRail02.glb") ?? railA;
        ArroyoAsset? railC = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoCorralRail03.glb") ?? railA;
        ArroyoAsset? postAsset = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoCorralPost.glb");
        if (railA == null) return;

        ArroyoAsset[] rails = { railA, railB!, railC! };
        const float targetRailHeight = 1.18f;
        const float targetPostHeight = 1.32f;
        const float targetGatePostHeight = 1.48f;
        int bayIdx = 0;

        void AddPost(string name, float x, float z, float height, float widthScale = 1.0f, float yaw = 0f)
        {
            if (postAsset == null) return;
            float assetH = Math.Max(0.01f, postAsset.Bounds.Size.Y);
            float sy = height / assetH;
            float sxz = Math.Clamp(sy * 1.15f * widthScale, 0.14f / Math.Max(0.01f, postAsset.Bounds.Size.X), 0.30f / Math.Max(0.01f, postAsset.Bounds.Size.X));
            Vector3 anchor = postAsset.Bounds.Position + new Vector3(postAsset.Bounds.Size.X * 0.5f, 0f, postAsset.Bounds.Size.Z * 0.5f);
            var basis = new Basis(Vector3.Up, yaw).Scaled(new Vector3(sxz, sy, sxz));
            var node = postAsset.Scene.Instantiate<Node3D>();
            node.Name = name;
            node.Transform = new Transform3D(basis, new Vector3(x, -0.05f, z) - basis * anchor);
            container.AddChild(node);
        }

        void AddRailBay(string name, float x0, float z0, float x1, float z1, ArroyoAsset rail, float height, bool slightThick = false)
        {
            float dx = x1 - x0, dz = z1 - z0;
            float span = MathF.Sqrt(dx * dx + dz * dz);
            if (span < 0.25f) return;
            float dirYaw = MathF.Atan2(dx, dz); // direction vector along local +Z
            bool runsAlongX = rail.Bounds.Size.X > rail.Bounds.Size.Z;
            float assetLen = runsAlongX ? rail.Bounds.Size.X : rail.Bounds.Size.Z;
            float assetH = Math.Max(0.01f, rail.Bounds.Size.Y);
            float scaleLong = (span + 0.08f) / Math.Max(0.01f, assetLen);
            float scaleH = height / assetH;
            float scaleThick = Math.Clamp(scaleH * (slightThick ? 1.25f : 1.05f), 0.35f, 0.95f);
            float yaw = dirYaw + (runsAlongX ? -Mathf.Pi * 0.5f : 0f);
            Vector3 scaleVec = runsAlongX
                ? new Vector3(scaleLong, scaleH, scaleThick)
                : new Vector3(scaleThick, scaleH, scaleLong);
            Vector3 anchor = rail.Bounds.Position + new Vector3(rail.Bounds.Size.X * 0.5f, 0f, rail.Bounds.Size.Z * 0.5f);
            var basis = new Basis(Vector3.Up, yaw).Scaled(scaleVec);
            Vector3 mid = new((x0 + x1) * 0.5f, -0.02f, (z0 + z1) * 0.5f);
            var node = rail.Scene.Instantiate<Node3D>();
            node.Name = name;
            node.Transform = new Transform3D(basis, mid - basis * anchor);
            container.AddChild(node);
        }

        void AddFenceRun(string side, float x0, float z0, float x1, float z1, bool includeStartPost, bool includeEndPost)
        {
            float len = MathF.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
            int bays = Math.Max(1, (int)MathF.Round(len / 2.65f));
            for (int b = 0; b < bays; b++)
            {
                float t0 = b / (float)bays;
                float t1 = (b + 1) / (float)bays;
                float bx0 = Mathf.Lerp(x0, x1, t0), bz0 = Mathf.Lerp(z0, z1, t0);
                float bx1 = Mathf.Lerp(x0, x1, t1), bz1 = Mathf.Lerp(z0, z1, t1);
                AddRailBay($"Corral_{side}_Bay{b}", bx0, bz0, bx1, bz1, rails[bayIdx++ % rails.Length], targetRailHeight);
                if (b > 0)
                    AddPost($"Corral_{side}_Post{b}", bx0, bz0, targetPostHeight * 0.96f, 0.92f, yaw: b * 0.7f);
            }
            if (includeStartPost) AddPost($"Corral_{side}_StartPost", x0, z0, targetPostHeight, 1.08f);
            if (includeEndPost) AddPost($"Corral_{side}_EndPost", x1, z1, targetPostHeight, 1.08f);
        }

        // 1) All 4 sturdy corner anchor posts (strictly orthogonal rectangle, closing NW r=65 and SE r=77 gaps!)
        AddPost("Corral_CornerNW", minX, minZ, targetPostHeight * 1.04f, 1.15f);
        AddPost("Corral_CornerNE", maxX, minZ, targetPostHeight * 1.04f, 1.15f);
        AddPost("Corral_CornerSW", minX, maxZ, targetPostHeight * 1.04f, 1.15f);
        AddPost("Corral_CornerSE", maxX, maxZ, targetPostHeight * 1.04f, 1.15f);

        // 2) North, West & East straight continuous fence runs
        AddFenceRun("North", minX, minZ, maxX, minZ, includeStartPost: false, includeEndPost: false);
        AddFenceRun("West", minX, minZ, minX, maxZ, includeStartPost: false, includeEndPost: false);
        AddFenceRun("East", maxX, minZ, maxX, maxZ, includeStartPost: false, includeEndPost: false);

        // 3) South fence run split cleanly around the flush South wooden corral gate (Z = maxZ!)
        AddFenceRun("SouthW", minX, maxZ, gateLeft, maxZ, includeStartPost: false, includeEndPost: false);
        AddFenceRun("SouthE", gateRight, maxZ, maxX, maxZ, includeStartPost: false, includeEndPost: false);

        // 4) Flush South Gate flanked by tall sturdy gate posts + slightly distinct raised timber gate rails
        AddPost("Corral_GatePostL", gateLeft, maxZ, targetGatePostHeight, 1.25f);
        AddPost("Corral_GatePostR", gateRight, maxZ, targetGatePostHeight, 1.25f);
        AddRailBay("Corral_SouthGatePanel", gateLeft + 0.04f, maxZ, gateRight - 0.04f, maxZ, railB!, targetRailHeight * 1.06f, slightThick: true);
    }

    private void AddLivingCampfireFx(PreviewObject obj, GroundPoint visualPos, ResourceScope resources)
    {
        Vector3 firePos = Point(visualPos, 0f);

        // Warm flickering firelight, the FO4 campfire fire (Fo4FirePreview) and its crackling loop.
        var fireLight = new OmniLight3D
        {
            Name = $"CampfireLight_{obj.Source.Offset}",
            Position = firePos + new Vector3(0f, 0.65f, 0f),
            LightColor = new Color("ff8c34"),
            LightEnergy = 2.35f,
            OmniRange = 7.4f,
            OmniAttenuation = 1.4f,
            ShadowEnabled = false
        };
        _world.AddChild(fireLight);
        _arroyoLights.Add(fireLight);
        RegisterTempleFlickerLight(fireLight, TempleFireKind.Campfire, obj.Source.Offset);

        var fxRoot = new Node3D { Name = $"CampfireFx_{obj.Source.Offset}", Position = firePos };
        _world.AddChild(fxRoot);
        _arroyoDressingNodes.Add(fxRoot);
        // FO4's fire on the logs, 15 units over the campfire's origin, the ground being its ash mound's top.
        Vector3 fireAt = new(0f, (15f - KlamathSceneryCatalog.Fo4CampfireGroundUnits) * 0.0128f, 0f);
        AttachTempleHdFire(fxRoot, fireAt, firePos + fireAt,
            TempleFireKind.Campfire, obj.Source.Offset, resources);
    }

    private void BuildArroyoEnvironmentalDressing(
        int mapId,
        List<(GroundPoint Center, float Radius, float Yaw)> yurtCenters,
        List<GroundPoint> campfirePositions,
        ResourceScope resources)
    {
        if (_layout == null) return;

        // Keep Arroyo Village & Bridge faithful to the original Fallout 2 layouts:
        // NO invented exterior tent clutter (hide racks, buckets, crates, barrels) or firewood/geckos cutting through
        // stone firepits. Retain only the clean Brahmin Corral watering trough + companion water barrel with generous
        // non-overlapping spacing strictly along the North corral rail away from Brahmins and hay piles.
        var dressingRoot = new Node3D { Name = "ArroyoStorytellingDressing" };
        var batchedProps = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        void QueueProp(string authKey, string file, Vector3 pos, float targetWidth, float yaw, float sinkY = 0f, float scaleYMult = 1f)
        {
            string full = file.StartsWith("res://", StringComparison.OrdinalIgnoreCase) ? file : ArroyoOverhaulDir + file;
            ArroyoAsset? a = LoadArroyoAsset(full);
            if (a == null) return;
            Transform3D tf = GroundedTransform(a, pos, targetWidth, yaw, sinkY, scaleYMult);
            string effPath = full;
            ArroyoAsset effAsset = a;
            bool effSolid = false, effShadow = true, effCutout = true;
            float effShrink = 0.14f;
            bool emit = ResolveAuthoredPropPlacement(
                authKey, "dressing", Path.GetFileNameWithoutExtension(full),
                ref effPath, ref effAsset, ref tf,
                ref effSolid, ref effShrink, ref effShadow, ref effCutout, out bool hidden);
            if (hidden || !emit) return;
            if (!batchedProps.TryGetValue(effPath, out var list))
                batchedProps[effPath] = list = new List<Transform3D>();
            list.Add(tf);
        }

        if (mapId == ArroyoSceneryCatalog.VillageMapId)
        {
            var (troughPos, troughWidth, barrelPos, barrelWidth) = ArroyoSceneryCatalog.BrahminCorralTroughAndBarrel();
            QueueProp("dress:arvillag:corral_trough", "ArroyoWaterTrough.glb", Point(troughPos, 0f), troughWidth, 0.0f);
            QueueProp("dress:arvillag:corral_barrel", "ArroyoWoodBarrel.glb", Point(barrelPos, 0f), barrelWidth, 0.5f);
        }

        // Emit one MultiMesh per unique storytelling asset for crisp batched Forward+ rendering
        foreach (var (assetPath, transforms) in batchedProps)
        {
            if (transforms.Count == 0) continue;
            ArroyoAsset? asset = LoadArroyoAsset(assetPath);
            if (asset == null) continue;
            string stem = Path.GetFileNameWithoutExtension(assetPath);
            bool isLargeDressing = stem.Contains("Rack", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("Crate", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("Barrel", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("Boulder", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("Trough", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("Spitted", StringComparison.OrdinalIgnoreCase);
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
                    SetMultiMeshInstanceTransform(multi, i, transforms[i] * part.Transform);
                var dressNode = new MultiMeshInstance3D
                {
                    Name = "ArroyoDress_" + stem,
                    Multimesh = multi,
                    MaterialOverride = part.Material,
                    CastShadow = isLargeDressing ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                    LodBias = 0.7f
                };
                if (isLargeDressing && !stem.Contains("Spitted", StringComparison.OrdinalIgnoreCase))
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

    /// <summary>
    /// Builds a 100% solid 3D geometric golden-ochre desert bunchgrass tuft (<see cref="ArrayMesh"/>) with
    /// ~24 tapered curved stalks, sRGB-accurate warm toasted wheat/gold vertex coloring, upward-biased AAA foliage
    /// normals, and ZERO alpha-scissor cutout. Never bleaches white and never collapses into dark sticks at max zoom-out!
    /// Canonical unit footprint: ~0.72m diameter, ~0.58m tall, base flush at Y = 0.
    /// </summary>
    private ArrayMesh BuildGoldenDesertGrassMesh(ResourceScope resources, int variant)
    {
        if (variant == 0 && _goldenGrassMesh0 != null && IsInstanceValid(_goldenGrassMesh0))
            return _goldenGrassMesh0;
        if (variant != 0 && _goldenGrassMesh1 != null && IsInstanceValid(_goldenGrassMesh1))
            return _goldenGrassMesh1;
        int bladeCount = variant == 0 ? 22 : 26;
        var verts = new List<Vector3>(bladeCount * 7);
        var norms = new List<Vector3>(bladeCount * 7);
        var colors = new List<Color>(bladeCount * 7);
        var indices = new List<int>(bladeCount * 15);

        // Rich toasted Fallout 2 Arroyo dry desert straw palette (sRGB, converted to linear by VertexColorIsSrgb = true!):
        // Deep earth-shadow root -> warm toasted straw -> golden desert ochre -> muted sunlit wheat tips (ZERO white bleach!).
        Color colRoot = new Color("2f2314");
        Color colLow  = new Color("6b532c");
        Color colHigh = new Color("a9884a");
        Color colTip  = new Color("c8a964");

        int seedBase = 7919 + variant * 104729;
        const float goldenAngle = 2.3999632f;

        for (int b = 0; b < bladeCount; b++)
        {
            bool isInner = b < bladeCount / 3;
            float frac = (b + 0.5f) / bladeCount;
            float az = b * goldenAngle + (HashFloat(seedBase, b, 3) - 0.5f) * 0.52f;
            float radial = isInner
                ? 0.02f + HashFloat(seedBase, b, 7) * 0.13f
                : 0.11f + MathF.Sqrt(frac) * 0.22f;

            float bx = MathF.Cos(az) * radial;
            float bz = MathF.Sin(az) * radial;

            // Knee-to-mid-thigh desert bunchgrass height (~0.44..0.68m) matching FO2 Arroyo tufts (never chest-high hedges!)
            float height = (isInner ? 0.50f : 0.38f) + HashFloat(seedBase, b, 11) * (isInner ? 0.20f : 0.22f);
            float baseW = (isInner ? 0.052f : 0.046f) + HashFloat(seedBase, b, 17) * 0.016f;
            float splay = (isInner ? 0.06f : 0.14f) + HashFloat(seedBase, b, 23) * (isInner ? 0.09f : 0.16f);
            float arch = splay * (1.26f + HashFloat(seedBase, b, 29) * 0.34f);

            float bladeYaw = az + (HashFloat(seedBase, b, 31) - 0.5f) * 1.15f;
            Vector3 outDir = new(MathF.Cos(az), 0f, MathF.Sin(az));
            Vector3 sideDir = new(-MathF.Sin(bladeYaw), 0f, MathF.Cos(bladeYaw));

            // Per-blade warm ochre / dry stalk brightness variation so individual stalks read crisply at every zoom!
            float shade = 0.80f + HashFloat(seedBase, b, 41) * 0.30f;
            float warmShift = (HashFloat(seedBase, b, 43) - 0.5f) * 0.06f;
            Color Tint(Color c) => new(
                Math.Clamp(c.R * shade + warmShift, 0f, 1f),
                Math.Clamp(c.G * shade + warmShift * 0.55f, 0f, 1f),
                Math.Clamp(c.B * shade - warmShift * 0.35f, 0f, 1f));

            Vector3 nBase = (outDir * 0.34f + Vector3.Up * 0.94f).Normalized();
            Vector3 nMid = (outDir * 0.45f + Vector3.Up * 0.89f).Normalized();
            Vector3 nTip = (outDir * 0.26f + Vector3.Up * 0.96f).Normalized();

            Vector3 p0 = new(bx, -0.02f, bz);
            Vector3 p1 = new(bx + outDir.X * splay * 0.34f, height * 0.38f, bz + outDir.Z * splay * 0.34f);
            Vector3 p2 = new(bx + outDir.X * splay * 0.78f, height * 0.74f, bz + outDir.Z * splay * 0.78f);
            Vector3 p3 = new(bx + outDir.X * arch, height, bz + outDir.Z * arch);

            float w0 = baseW * 0.5f;
            float w1 = baseW * 0.42f;
            float w2 = baseW * 0.25f;

            int v = verts.Count;
            verts.Add(p0 - sideDir * w0); norms.Add(nBase); colors.Add(Tint(colRoot));
            verts.Add(p0 + sideDir * w0); norms.Add(nBase); colors.Add(Tint(colRoot));
            verts.Add(p1 - sideDir * w1); norms.Add(nMid);  colors.Add(Tint(colLow));
            verts.Add(p1 + sideDir * w1); norms.Add(nMid);  colors.Add(Tint(colLow));
            verts.Add(p2 - sideDir * w2); norms.Add(nMid);  colors.Add(Tint(colHigh));
            verts.Add(p2 + sideDir * w2); norms.Add(nMid);  colors.Add(Tint(colHigh));
            verts.Add(p3);                norms.Add(nTip);  colors.Add(Tint(colTip));

            indices.Add(v + 0); indices.Add(v + 1); indices.Add(v + 3);
            indices.Add(v + 0); indices.Add(v + 3); indices.Add(v + 2);
            indices.Add(v + 2); indices.Add(v + 3); indices.Add(v + 5);
            indices.Add(v + 2); indices.Add(v + 5); indices.Add(v + 4);
            indices.Add(v + 4); indices.Add(v + 5); indices.Add(v + 6);

            // Emit reversed-winding back faces sharing the SAME upward-biased normals with CullMode = Back so
            // Godot never negates normals downward into the ground / SSAO on blades viewed from behind!
            indices.Add(v + 0); indices.Add(v + 3); indices.Add(v + 1);
            indices.Add(v + 0); indices.Add(v + 2); indices.Add(v + 3);
            indices.Add(v + 2); indices.Add(v + 5); indices.Add(v + 3);
            indices.Add(v + 2); indices.Add(v + 4); indices.Add(v + 5);
            indices.Add(v + 4); indices.Add(v + 6); indices.Add(v + 5);
        }

        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = norms.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();

        var mesh = _resources.Own(new ArrayMesh());
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

        _goldenGrassMaterial ??= _resources.Own(new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            AlbedoColor = Colors.White,
            Roughness = 0.94f,
            Metallic = 0f,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
            BacklightEnabled = true,
            Backlight = new Color(0.22f, 0.17f, 0.08f, 1f)
        });
        mesh.SurfaceSetMaterial(0, _goldenGrassMaterial);
        if (variant == 0) _goldenGrassMesh0 = mesh;
        else _goldenGrassMesh1 = mesh;
        return mesh;
    }

    /// <summary>
    /// Returns a muted dry Oregon straw-ochre variant of the 3D bunchgrass tuft matching Klamath Canyon's
    /// subdued wasteland palette (without mutating <see cref="_goldenGrassMesh0"/> used by Klamath Canyon).
    /// </summary>
    private ArrayMesh BuildArroyoDryGrassMesh(ResourceScope resources, int variant)
    {
        if (variant == 0 && _arroyoDryGrassMesh0 != null && IsInstanceValid(_arroyoDryGrassMesh0))
            return _arroyoDryGrassMesh0;
        if (variant != 0 && _arroyoDryGrassMesh1 != null && IsInstanceValid(_arroyoDryGrassMesh1))
            return _arroyoDryGrassMesh1;

        ArrayMesh baseMesh = BuildGoldenDesertGrassMesh(resources, variant);
        var mesh = _resources.Own((ArrayMesh)baseMesh.Duplicate(false));
        _arroyoDryGrassMaterial ??= _resources.Own(new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            AlbedoColor = new Color(0.76f, 0.72f, 0.63f, 1f),
            Roughness = 0.95f,
            Metallic = 0f,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
            BacklightEnabled = true,
            Backlight = new Color(0.16f, 0.13f, 0.07f, 1f)
        });
        mesh.SurfaceSetMaterial(0, _arroyoDryGrassMaterial);
        if (variant == 0) _arroyoDryGrassMesh0 = mesh;
        else _arroyoDryGrassMesh1 = mesh;
        return mesh;
    }

    private static Transform3D GoldenGrassTransform(Vector3 worldPos, float width, float heightMult, float yawRadians, float sinkY = 0.02f)
    {
        var basis = new Basis(Vector3.Up, yawRadians).Scaled(new Vector3(width, width * heightMult, width));
        return new Transform3D(basis, worldPos + new Vector3(0f, -sinkY, 0f));
    }

    private void BuildArroyoMicroFoliage(
        int mapId,
        List<(GroundPoint Center, float Radius, float Yaw)> yurtCenters,
        ResourceScope resources)
    {
        if (_layout == null) return;
        ArrayMesh grassMeshA = BuildArroyoDryGrassMesh(resources, 0);
        ArrayMesh grassMeshB = BuildArroyoDryGrassMesh(resources, 1);
        ArroyoAsset? barrelCactusAsset = LoadArroyoAsset(ArroyoBridgeDir + "BridgeBarrelCactus.glb");

        var tuftsA = new List<Transform3D>(512);
        var tuftsB = new List<Transform3D>(512);
        var extraCacti = new List<Transform3D>(64);
        var placedCactiPos = new List<GroundPoint>(64);

        // Pre-collect NPCs, campfires, and existing cacti so decorative barrel cacti & tall grass NEVER collide with them!
        var avoidPoints = new List<(GroundPoint Pos, float Radius)>();
        foreach (var (yc, rad, _) in yurtCenters)
            avoidPoints.Add((yc, rad + 1.45f));
        foreach (PreviewObject o in _layout.Objects)
        {
            if (o.Hidden) continue;
            if (o.Kind == PreviewKind.Critter) avoidPoints.Add((o.Position, 1.95f));
            else if (o.Source.Header.Pid == 33555044) avoidPoints.Add((o.Position, 2.85f)); // campfires
            else if (o.Source.Header.Pid is 33554496 or 33554497) placedCactiPos.Add(o.Position);
            else if (ArroyoSceneryCatalog.IsVillageWell(o.Source)) avoidPoints.Add((o.Position, 2.4f));
        }

        bool IsClearForCactus(GroundPoint gp)
        {
            foreach (var (ap, rad) in avoidPoints)
            {
                double dx = gp.X - ap.X, dz = gp.Z - ap.Z;
                if (dx * dx + dz * dz < rad * rad) return false;
            }
            foreach (GroundPoint cp in placedCactiPos)
            {
                double dx = gp.X - cp.X, dz = gp.Z - cp.Z;
                if (dx * dx + dz * dz < 4.6 * 4.6) return false;
            }
            var absPt = new GroundPoint(gp.X + _layout.Origin.X, gp.Z + _layout.Origin.Z);
            int? hex = FalloutGrid.HexAt(absPt);
            if (hex.HasValue && _exitZoneMap != null && _exitZoneMap.ContainsHex(hex.Value)) return false;
            if (mapId == ArroyoSceneryCatalog.BridgeMapId)
            {
                var (sx, sy) = FalloutGrid.OriginalScreen(absPt);
                if (ArroyoBridgeCanyon.IsInsideCanyonBand(sx, sy, rimMarginPx: -12.0)) return false;
                if (sx >= 3775.0 && sx <= 4335.0 && sy >= 245.0 && sy <= 665.0) return false; // keep central bridge camp clear
            }
            if (mapId == ArroyoSceneryCatalog.TempleMapId && _arroyoTempleEntranceAnchor.HasValue
                && ArroyoTempleEntrance.IsInsideTempleFootprint(gp, _arroyoTempleEntranceAnchor.Value))
                return false;
            return true;
        }

        void AddGoldenTuft(GroundPoint gp, float width, float heightMult, float yaw, uint hash)
        {
            if (mapId == ArroyoSceneryCatalog.BridgeMapId)
            {
                var (sx, sy) = FalloutGrid.OriginalScreen(new GroundPoint(gp.X + _layout.Origin.X, gp.Z + _layout.Origin.Z));
                if (ArroyoBridgeCanyon.IsInsideCanyonBand(sx, sy, rimMarginPx: -8.0)) return;
            }
            if (mapId == ArroyoSceneryCatalog.TempleMapId && _arroyoTempleEntranceAnchor.HasValue
                && ArroyoTempleEntrance.IsInsideTempleFootprint(gp, _arroyoTempleEntranceAnchor.Value))
                return;
            // Keep tufts out of tent interiors & firepits
            foreach (var (yc, rad, _) in yurtCenters)
            {
                double dx = gp.X - yc.X, dz = gp.Z - yc.Z;
                if (dx * dx + dz * dz < (rad - 0.15) * (rad - 0.15)) return;
            }
            float gy = _arroyoTerrainPlan?.SampleHeight(gp) ?? 0f;
            if (gy < -0.35f) return;
            Transform3D tf = GoldenGrassTransform(Point(gp, gy), width, heightMult, yaw, sinkY: 0.02f);
            if ((hash & 1u) == 0u) tuftsA.Add(tf);
            else tuftsB.Add(tf);
        }

        // Scatter lush tall golden-straw desert grass ribbons & nestled round barrel cacti around EVERY tree grove,
        // rock outcrop, bush, cactus, fence & cliff across ALL Arroyo maps (Map 4, Map 5, Map 35) — matching original FO2!
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Hidden || obj.Kind is not (PreviewKind.Scenery or PreviewKind.Wall)) continue;
            int pid = obj.Source.Header.Pid;
            bool isTree = pid is 33555377 or 33555378 or 33555379 or 33554748 or 33554749 or 33554750 or 33554751 or 33554752 or 33554753 or 33554498;
            bool isCactus = pid is 33554496 or 33554497;
            bool isBushOrScrub = pid is 33555007 or 33555375 or 33555376
                or 33554534 or 33554535 or 33554536 or 33554537 or 33554539 or 33554540 or 33554557 or 33554558 or 33554559;
            bool isRock = pid is 33554506 or 33554507 or 33554510 or 33554511 or 33554512 or 33554522 or 33554523
                or 33554524 or 33554525 or 33554710 or 33554711 or 33554712 or 33554860 or 33554861 or 33554862
                or 33554863 or 33554864 or 33554866 or 33554867 or 33554542 or 33556235
                || NaturePresentation.Resolve(mapId, obj.Source) != null;
            bool isFence = ArroyoSceneryCatalog.IsWoodenFenceWall(obj.Source);
            bool isWaterSpring = ArroyoSceneryCatalog.IsWaterPool(obj.Source);
            if (!isTree && !isCactus && !isBushOrScrub && !isRock && !isFence && !isWaterSpring) continue;

            uint h = ArroyoHash(obj.Source.Header.Tile, obj.Source.Offset, 307);
            if (isFence && (h % 3u) != 0u) continue;
            if (mapId == ArroyoSceneryCatalog.GardenMapId && isRock && (h % 2u) != 0u) continue;

            // Distinct golden-ochre bunchgrass clumps hugging trees, rocks & cacti (leaving dark pebbly soil & waterfall visible!)
            int tuftCount = isTree ? (mapId == ArroyoSceneryCatalog.GardenMapId ? 2 : 3)
                : isWaterSpring ? 3
                : (isCactus || isBushOrScrub) ? 2
                : isRock ? 2
                : 1;

            for (int k = 0; k < tuftCount; k++)
            {
                uint kh = ArroyoHash(obj.Source.Header.Tile, obj.Source.Offset + k * 53, 401);
                float angle = (kh & 0xFFFF) / 65535f * Mathf.Tau;
                // Keep tufts flanking the sides/back of the cave waterfall (never blocking the front falling water stream!)
                if (isWaterSpring && MathF.Cos(angle) > 0.35f) angle += Mathf.Pi * 0.7f;
                float minDist = isWaterSpring ? 1.55f : isTree ? 0.45f : 0.38f;
                float maxDist = isWaterSpring ? 2.55f : isTree ? 1.55f : 1.18f;
                float dist = minDist + HashFloat(obj.Source.Header.Tile, k * 19, 409) * (maxDist - minDist);
                var gp = new GroundPoint(obj.Position.X + MathF.Sin(angle) * dist, obj.Position.Z + MathF.Cos(angle) * dist);
                float width = (isTree || isCactus ? 0.86f : 0.74f) + HashFloat(obj.Source.Header.Tile, k * 29, 419) * 0.38f;
                float heightMult = 0.84f + HashFloat(obj.Source.Header.Tile, k * 37, 421) * 0.34f;
                float yaw = HashFloat(obj.Source.Header.Tile, k * 41, 431) * Mathf.Tau;
                AddGoldenTuft(gp, width, heightMult, yaw, kh);
            }

            // Iconic prominent round green barrel cactus beside the cave waterfall rocks (matching FO2 User Ref Image!)
            if (barrelCactusAsset != null && isWaterSpring && mapId == ArroyoSceneryCatalog.VillageMapId)
            {
                var wfCactusPos = new GroundPoint(obj.Position.X - 1.15f, obj.Position.Z + 1.05f);
                float cy = _arroyoTerrainPlan?.SampleHeight(wfCactusPos) ?? 0f;
                extraCacti.Add(GroundedTransform(barrelCactusAsset, Point(wfCactusPos, cy), 1.16f, 0.45f, sinkY: 0.05f, scaleYMult: 1.06f));
                placedCactiPos.Add(wfCactusPos);
            }

            // Nestle prominent round ribbed green barrel cacti beside ~1 in 3 tree/rock groves across ALL Arroyo maps!
            if (barrelCactusAsset != null && (isTree || isRock) && (h % 3u) == 0u)
            {
                // Bias slightly toward camera-facing front-south (+Z / -X) edge of groves so barrel cacti shine cleanly!
                float ca = -0.35f + (HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 521) - 0.5f) * 2.2f;
                float cd = 0.96f + HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 541) * 0.52f;
                var cgp = new GroundPoint(obj.Position.X + MathF.Sin(ca) * cd, obj.Position.Z + MathF.Cos(ca) * cd);
                int? cHex = FalloutGrid.HexAt(new GroundPoint(cgp.X + _layout.Origin.X, cgp.Z + _layout.Origin.Z));
                bool nearEdge = _navigation == null || !cHex.HasValue || !_navigation.Walkable(cHex.Value) || isTree;
                if (nearEdge && IsClearForCactus(cgp))
                {
                    float cy = _arroyoTerrainPlan?.SampleHeight(cgp) ?? 0f;
                    if (cy >= -0.25f)
                    {
                        float cw = 1.04f + HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 557) * 0.28f;
                        float cyaw = HashFloat(obj.Source.Header.Tile, obj.Source.Offset, 569) * Mathf.Tau;
                        extraCacti.Add(GroundedTransform(barrelCactusAsset, Point(cgp, cy), cw, cyaw, sinkY: 0.05f, scaleYMult: 1.05f));
                        placedCactiPos.Add(cgp);
                        // Frame each barrel cactus with 2 crisp knee-high golden tufts behind/beside it!
                        for (int g = 0; g < 2; g++)
                        {
                            float ga = cyaw + g * 2.5f + 0.6f;
                            var ggp = new GroundPoint(cgp.X + MathF.Sin(ga) * 0.62f, cgp.Z + MathF.Cos(ga) * 0.62f);
                            AddGoldenTuft(ggp, 0.80f + g * 0.14f, 0.88f, ga, h + (uint)g);
                        }
                    }
                }
            }
        }

        // Also scatter subtle golden grass tufts hugging yurt skirt outer corners (avoiding front doorways)
        for (int i = 0; i < yurtCenters.Count; i++)
        {
            var (yc, rad, _) = yurtCenters[i];
            for (int k = 0; k < 5; k++)
            {
                float a = k * (Mathf.Tau / 5f) + 0.42f + i * 0.35f;
                var gp = new GroundPoint(yc.X + MathF.Sin(a) * (rad + 0.35f), yc.Z + MathF.Cos(a) * (rad + 0.35f));
                AddGoldenTuft(gp, 0.95f + (k % 2) * 0.22f, 0.88f, a, (uint)(i * 11 + k));
            }
        }

        var grassRoot = new Node3D { Name = "ArroyoMicroFoliage" };
        void EmitGoldenGrassBatch(string name, ArrayMesh mesh, List<Transform3D> list)
        {
            if (list.Count == 0) return;
            var multi = resources.Own(new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = mesh,
                InstanceCount = list.Count,
                VisibleInstanceCount = list.Count
            });
            for (int i = 0; i < list.Count; i++)
                SetMultiMeshInstanceTransform(multi, i, list[i]);
            grassRoot.AddChild(new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = multi,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                LodBias = 1.0f
            });
        }
        EmitGoldenGrassBatch("ArroyoGrassA", grassMeshA, tuftsA);
        EmitGoldenGrassBatch("ArroyoGrassB", grassMeshB, tuftsB);

        if (barrelCactusAsset != null && extraCacti.Count > 0)
        {
            foreach (ArroyoPart part in barrelCactusAsset.Parts)
            {
                var multi = resources.Own(new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = part.Mesh,
                    InstanceCount = extraCacti.Count,
                    VisibleInstanceCount = extraCacti.Count
                });
                for (int i = 0; i < extraCacti.Count; i++)
                    SetMultiMeshInstanceTransform(multi, i, extraCacti[i] * part.Transform);
                var cactusNode = new MultiMeshInstance3D
                {
                    Name = "ArroyoExtraBarrelCacti",
                    Multimesh = multi,
                    MaterialOverride = part.Material,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                    LodBias = 0.85f
                };
                ApplyWallCutoutToMultiMesh(cactusNode);
                grassRoot.AddChild(cactusNode);
            }
        }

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
                    SetMultiMeshInstanceTransform(batch.Node.Multimesh, idx++, inst.Transform);
            }
            SetMultiMeshVisibleCount(batch.Node.Multimesh, idx);
            batch.Node.Visible = idx > 0;
        }

        // On artemple.map (Map 126) during live Arroyo 3D presentation (outside --nature-test & tall-cover audit),
        // suppress the legacy Nature burnt-tree-stump & pale rock MultiMesh batches since cohesive Arroyo desert
        // grove trees & dark Mojave boulders cover those objects cleanly.
        bool hideLegacyTempleNature = active
            && !_natureTest
            && !_coverTallAuditTest
            && _campaign?.CurrentMap == ArroyoSceneryCatalog.TempleMapId;
        if (hideLegacyTempleNature)
        {
            foreach (NatureBatch nb in _natureBatches)
            {
                if (IsInstanceValid(nb.Node)
                    && (nb.Node.Name == "Nature_BlastedForestBurntTreeStump01"
                        || nb.Node.Name == "Nature_RockS01"
                        || nb.Node.Name == "Nature_RiverRock1"))
                    nb.Node.Visible = false;
            }
        }
        SyncTempleExitZonesElevation();
        if (_walkerNode != null && _walker != null && _layout != null)
        {
            GroundPoint wLocal = _walker.Position - _layout.Origin;
            _walkerNode.Position = Point(wLocal, SampleWalkableGroundY(wLocal));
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
