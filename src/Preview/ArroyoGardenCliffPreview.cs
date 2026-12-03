using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Dedicated 3D presentation layer for Arroyo Wilderness (<c>maps/argarden.map</c>, Map 35):
/// <list type="bullet">
///   <item>Continuous high-relief NW canyon cliff escarpment (<c>mount01..06.frm</c>) composed strictly from real
///   Fallout 4 &amp; Project Mojave sculpted 3D cliff assets (<c>PM_CliffCanyon01..03</c>, <c>PM_CliffVertA/B/C</c>,
///   <c>FO4_RockCliff01/02</c>) interlocked in two tiers to recreate Fallout 2's stratified canyon wall, shadowed
///   upper-left ravine crevice, overhanging right rock spur, matte boulder talus mounds and upper rim grass.</item>
///   <item>Authentic Fallout 4 Glowing Sea &amp; Plasma Goo radioactive pools (<c>slimpol1..3.frm</c>, <c>GOOP03/04.FRM</c>)
///   using real extracted FO4 textures (<c>gs_water</c>, <c>gs_topmuck</c>, <c>gs_mud</c>, <c>goopuddle</c>) and
///   <c>ArroyoRadGooSplat.glb</c> frothy cores with recessed corroded wet-mud rims and animated bubbling liquid.</item>
/// </list>
/// Strictly visual: zero collision bodies added; all Fallout 2 hex picking, navigation and blockers stay intact.
/// </summary>
public partial class TemplePreview
{
    private const string RadPoolTexDir = "res://Assets/Arroyo/Overhaul/RadPool/";
    private const string GardenCliffDir = "res://Assets/Arroyo/Overhaul/GardenCliff/";

    private const string Fo4RadioactivePoolShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;

// Real Fallout 4 Glowing Sea & Plasma Goo textures extracted from Fallout4 & F34 BA2 archives:
uniform sampler2D gs_water_d : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gs_water_n : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gs_topmuck_d : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gs_mud_d : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gs_mud_n : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D goopuddle_d : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D goopuddle_n : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;

varying vec3 v_world_pos;
varying vec2 v_local_uv;

float hash21(vec2 p) {
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 34.5);
    return fract(p.x * p.y);
}

float vnoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x),
        mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x),
        f.y
    );
}

float fbm2(vec2 p) {
    float v = 0.0;
    float a = 0.55;
    mat2 rot = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
    for (int i = 0; i < 3; i++) {
        v += a * vnoise(p);
        p = rot * p * 2.03 + vec2(5.7, 9.2);
        a *= 0.45;
    }
    return v;
}

// Animated rising & bursting radioactive gas bubble rings across the pool surface
float rad_bubbles(vec2 wp, float t) {
    vec2 g = floor(wp * 2.6);
    vec2 f = fract(wp * 2.6);
    float acc = 0.0;
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            vec2 o = vec2(float(x), float(y));
            vec2 c = g + o;
            float seed = hash21(c);
            float phase = fract(t * (0.38 + seed * 0.34) + seed * 7.3);
            vec2 center = o + vec2(hash21(c + 13.1), hash21(c + 47.7)) * 0.72 + 0.14;
            float d = length(f - center);
            float rad = mix(0.04, 0.24, phase);
            float ring = smoothstep(0.045, 0.0, abs(d - rad));
            float dome = smoothstep(rad, 0.0, d) * (1.0 - phase) * 0.65;
            float life = smoothstep(0.0, 0.14, phase) * smoothstep(1.0, 0.62, phase);
            acc = max(acc, (ring * 0.95 + dome) * life);
        }
    }
    return clamp(acc, 0.0, 1.0);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_local_uv = UV;
}

void fragment() {
    vec2 p = v_local_uv * 2.0 - 1.0;
    float r = length(p);
    // Multi-frequency organic shoreline warp keyed in world space -> every pool has a unique natural ragged silhouette!
    float warp1 = (fbm2(v_world_pos.xz * 1.15 + vec2(2.3, -4.1)) - 0.5) * 0.42;
    float warp2 = (vnoise(v_world_pos.xz * 3.10 + vec2(-7.2, 5.4)) - 0.5) * 0.15;
    float rw = r + warp1 + warp2;

    // Outer alpha feather blends FO4 corroded wet-mud bank seamlessly into Arroyo's desert dirt (ZERO hard pancake rim!)
    float outer_alpha = smoothstep(0.96, 0.68, rw);
    if (outer_alpha < 0.02) discard;

    // Inner liquid mask transitions cleanly from dark damp corroded FO4 mud shore -> recessed bubbling radioactive liquid
    float liquid_mask = smoothstep(0.67, 0.49, rw);
    float deep_core = smoothstep(0.52, 0.08, rw);
    float shore_rim = smoothstep(0.68, 0.56, rw) * (1.0 - smoothstep(0.54, 0.42, rw));

    // World-space UVs for FO4 mud bank & dual-scrolling viscous glowing sea liquid
    vec2 uv_mud = v_world_pos.xz * 0.44;
    vec2 uv_liq1 = v_world_pos.xz * 0.46 + vec2(TIME * 0.024, -TIME * 0.017);
    vec2 uv_liq2 = v_world_pos.xz * 0.74 + vec2(-TIME * 0.016, TIME * 0.022);
    vec2 uv_muck = v_world_pos.xz * 0.58 + vec2(TIME * 0.009, TIME * 0.007);

    // Sample authentic Fallout 4 Glowing Sea & Plasma Goo diffuse + normal maps
    vec3 mud_col = texture(gs_mud_d, uv_mud).rgb * vec3(0.42, 0.36, 0.29);
    float wet_shore = smoothstep(0.88, 0.54, rw);
    mud_col *= mix(1.0, 0.42, wet_shore);

    vec3 w1 = texture(gs_water_d, uv_liq1).rgb;
    vec3 goo = texture(goopuddle_d, uv_liq2).rgb;
    vec3 muck = texture(gs_topmuck_d, uv_muck).rgb;

    // Deep saturated Fallout 4 Glowing Sea radioactive emerald liquid (ACES Filmic calibrated, ZERO white blow-out!)
    float w_detail = dot(w1, vec3(0.25, 0.65, 0.10));
    float g_detail = dot(goo, vec3(0.25, 0.65, 0.10));
    float swirl = fbm2(v_world_pos.xz * 1.85 + vec2(TIME * 0.09, -TIME * 0.07));
    float liq_pattern = clamp(w_detail * 0.52 + g_detail * 0.38 + swirl * 0.42, 0.0, 1.0);

    vec3 deep_toxic = vec3(0.014, 0.088, 0.007);
    vec3 mid_toxic = vec3(0.042, 0.215, 0.014);
    vec3 rim_toxic = vec3(0.085, 0.280, 0.022);
    vec3 liq_col = mix(deep_toxic, mid_toxic, liq_pattern);
    liq_col = mix(liq_col, rim_toxic, shore_rim * 0.65);

    // Organic FO4 Glowing Sea crusted olive-brown scum/sludge islands drifting near pool margins
    float muck_density = dot(muck, vec3(0.40, 0.45, 0.15));
    float muck_mask = smoothstep(0.38, 0.72, muck_density + (1.0 - deep_core) * 0.34);
    vec3 muck_col = mix(vec3(0.055, 0.095, 0.020), muck * vec3(0.22, 0.28, 0.09), 0.75);
    liq_col = mix(liq_col, muck_col, muck_mask * 0.58);

    // Animated rising radioactive gas bubble rings (crisp emerald highlights, never blown out!)
    float bubbles = liquid_mask > 0.005 ? rad_bubbles(v_world_pos.xz, TIME) * liquid_mask : 0.0;
    liq_col = mix(liq_col, vec3(0.16, 0.44, 0.05), bubbles * 0.72);

    vec3 albedo = mix(mud_col, liq_col, liquid_mask);

    vec3 nm_mud = texture(gs_mud_n, uv_mud).rgb * 2.0 - 1.0;
    vec3 nm_w = texture(gs_water_n, uv_liq1).rgb * 2.0 - 1.0;
    vec3 nm_g = texture(goopuddle_n, uv_liq2).rgb * 2.0 - 1.0;
    vec3 nm_liq = normalize(nm_w * 0.55 + nm_g * 0.45 + vec3(bubbles * 0.40, -bubbles * 0.40, 0.0));
    vec3 norm_final = normalize(mix(nm_mud, nm_liq, liquid_mask));

    float pulse = 0.88 + 0.12 * sin(TIME * 2.1 + v_world_pos.x * 0.7 + v_world_pos.z * 0.5);
    float emit_mask = (0.38 + 0.52 * liq_pattern + 0.28 * deep_core + 0.75 * bubbles) * (1.0 - muck_mask * 0.48);
    vec3 rad_emit = vec3(0.022, 0.260, 0.010) * emit_mask * pulse * liquid_mask;

    ALBEDO = albedo;
    NORMAL_MAP = norm_final * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = mix(1.18, 0.92, liquid_mask);
    ROUGHNESS = mix(mix(0.88, 0.46, wet_shore), mix(0.28, 0.56, muck_mask), liquid_mask);
    SPECULAR = mix(0.24, 0.36, liquid_mask);
    METALLIC = 0.0;
    EMISSION = rad_emit;
    ALPHA = outer_alpha;
}
";

    private Shader? _fo4RadPoolShader;
    private ArrayMesh? _cachedRadPoolMesh;
    private ShaderMaterial? _cachedFo4RadPoolMaterial;
    private readonly Dictionary<string, Texture2D?> _radPoolTextures = new(StringComparer.OrdinalIgnoreCase);

    private Texture2D? LoadRadPoolTexture(string filename)
    {
        if (_radPoolTextures.TryGetValue(filename, out Texture2D? cached)) return cached;
        string path = RadPoolTexDir + filename;
        Texture2D? tex = ResourceLoader.Exists(path) ? _resources.Own(ResourceLoader.Load<Texture2D>(path)) : null;
        if (tex == null) GD.Print($"RADPOOL_TEXTURE_MISSING: {path}");
        return _radPoolTextures[filename] = tex;
    }

    private static double GardenCliffFootScreenY(double sx)
    {
        // Trace Fallout 2 original argarden.map's diagonal NW mountain cliff foot line across mount02..mount01:
        //   sx=2850 -> sy=344 | sx=3200 -> sy=248 | sx=3460 -> sy=178 | sx=3760 -> sy=100 | sx=4080 -> sy=24
        double t = Math.Clamp((sx - 2850.0) / (4120.0 - 2850.0), 0.0, 1.0);
        return 346.0 - t * 324.0;
    }

    /// <summary>
    /// Builds the continuous NW mountain canyon escarpment for <c>argarden.map</c> (Map 35) strictly from real
    /// sculpted Fallout 4 &amp; Project Mojave 3D cliff assets (<c>PM_CliffCanyon01..03</c>, <c>PM_CliffVertA/B/C</c>,
    /// <c>FO4_RockCliff01/02</c>) interlocked seamlessly in two tiers (front sheer stratified wall + taller rear rim
    /// ridge forming the shadowed upper canyon crevice, right-hand rock overhang spur, dark boulder talus &amp; rim grass).
    /// </summary>
    private void BuildGardenCliffWallAssembly(Node3D container, ResourceScope resources)
    {
        if (_layout == null) return;

        ArroyoAsset? cliffVertA = LoadArroyoAsset(GardenCliffDir + "PM_CliffVertA.glb");
        ArroyoAsset? cliffVertB = LoadArroyoAsset(GardenCliffDir + "PM_CliffVertB.glb");
        ArroyoAsset? cliffVertC = LoadArroyoAsset(GardenCliffDir + "PM_CliffVertC.glb");
        ArroyoAsset? cliffCanyon01 = LoadArroyoAsset(GardenCliffDir + "PM_CliffCanyon01.glb");
        ArroyoAsset? cliffCanyon02 = LoadArroyoAsset(GardenCliffDir + "PM_CliffCanyon02.glb");
        ArroyoAsset? cliffCanyon03 = LoadArroyoAsset(GardenCliffDir + "PM_CliffCanyon03.glb");

        ArroyoAsset? fallback = cliffCanyon01 ?? cliffVertA ?? LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder04.glb");
        if (fallback == null) return;

        // Compute exact world-space azimuth aligning local +X along argarden.map's NW cliff diagonal (screen SW -> NE)
        GroundPoint pLeft = MapScrollBounds.FromOriginalScreen(2900.0, GardenCliffFootScreenY(2900.0));
        GroundPoint pRight = MapScrollBounds.FromOriginalScreen(3950.0, GardenCliffFootScreenY(3950.0));
        float dx = (float)(pRight.X - pLeft.X);
        float dz = (float)(pRight.Z - pLeft.Z);
        float cliffBaseYaw = MathF.Atan2(-dz, dx);

        void PlaceCliff(
            string name,
            ArroyoAsset? asset,
            double sx,
            double dyPx,
            float targetLenX,
            float targetHeightY,
            float targetDepthZ,
            float yawOffsetDeg,
            float sinkY = 0.85f)
        {
            asset ??= fallback;
            GroundPoint abs = MapScrollBounds.FromOriginalScreen(sx, GardenCliffFootScreenY(sx) + dyPx);
            var local = new GroundPoint(abs.X - _layout.Origin.X, abs.Z - _layout.Origin.Z);
            float sxAsset = Math.Max(0.01f, asset.Bounds.Size.X);
            float syAsset = Math.Max(0.01f, asset.Bounds.Size.Y);
            float szAsset = Math.Max(0.01f, asset.Bounds.Size.Z);
            // Align the asset's longest horizontal axis with local +X along the cliff line
            bool swapXZ = szAsset > sxAsset;
            float baseLen = swapXZ ? szAsset : sxAsset;
            float baseDep = swapXZ ? sxAsset : szAsset;
            float scaleLen = targetLenX / baseLen;
            float scaleH = targetHeightY / syAsset;
            float scaleDep = targetDepthZ / baseDep;
            float yaw = cliffBaseYaw + Mathf.DegToRad(yawOffsetDeg) + (swapXZ ? Mathf.Pi * 0.5f : 0f);
            Vector3 scaleVec = swapXZ
                ? new Vector3(scaleDep, scaleH, scaleLen)
                : new Vector3(scaleLen, scaleH, scaleDep);
            Vector3 anchor = asset.Bounds.Position + new Vector3(asset.Bounds.Size.X * 0.5f, 0f, asset.Bounds.Size.Z * 0.5f);
            var basis = new Basis(Vector3.Up, yaw).Scaled(scaleVec);

            var node = asset.Scene.Instantiate<Node3D>();
            node.Name = name;
            node.Transform = new Transform3D(basis, Point(local, -sinkY) - basis * anchor);
            TintCanyonCliffHierarchy(node, resources, new Color(0.68f, 0.67f, 0.58f));
            container.AddChild(node);
        }

        // === TIER 1: CONTINUOUS INTERLOCKING FRONT STRATIFIED CLIFF WALL (REAL PROJECT MOJAVE ASSETS!) ===
        // Heavy 35-45% horizontal overlap fuses the sculpted dark-umber rock faces into ONE unbroken Mojave canyon escarpment
        // running from off-screen far-left (sx=2680) across behind the grove to far-right (sx=4180) with cohesive warm rock tone!
        PlaceCliff("GardenCliff_Front0_FarLeft",   cliffVertC,    2740, -48, 16.8f, 8.2f, 10.6f,  4f, sinkY: 0.95f);
        PlaceCliff("GardenCliff_Front1_Left",      cliffCanyon01, 2975, -52, 16.5f, 8.1f, 10.0f, -5f, sinkY: 0.92f);
        PlaceCliff("GardenCliff_Front2_LeftMid",   cliffVertA,    3215, -42, 16.4f, 8.5f, 10.2f,  6f, sinkY: 0.95f);
        PlaceCliff("GardenCliff_Front3_Center",    cliffCanyon01, 3445, -48, 16.6f, 8.4f, 10.2f, -4f, sinkY: 0.92f);
        // Protruding overhanging rock nose jutting above the dense dark trees (matching User Image 1's iconic overhang!)
        PlaceCliff("GardenCliff_Front4_Overhang",  cliffCanyon02, 3695, -48, 17.4f, 8.9f, 10.8f,  3f, sinkY: 0.95f);
        PlaceCliff("GardenCliff_Front5_RightSpur", cliffCanyon03, 3915, -44, 15.6f, 8.6f, 10.4f, -10f, sinkY: 0.92f);
        PlaceCliff("GardenCliff_Front6_FarRight",  cliffVertA,    4135, -60, 16.2f, 8.4f, 10.0f,  6f, sinkY: 0.95f);

        // Matching dark-umber canyon rock buttresses seamlessly bridging lower cliff seams (zero mismatched grey limestone!)
        PlaceCliff("GardenCliff_ButtressL", cliffCanyon03, 3095, -24, 9.6f, 4.9f, 6.2f, -12f, sinkY: 0.85f);
        PlaceCliff("GardenCliff_ButtressR", cliffCanyon03, 3550, -24, 9.4f, 4.8f, 6.0f,  14f, sinkY: 0.85f);

        // === TIER 2: TOWERING REAR CANYON CREST BEHIND THE SHADOWED UPPER-LEFT RAVINE CREVICE (USER IMAGE 1!) ===
        // Leaves a dramatic ~3.5m shadowed canyon cleft along the upper-left (sx = 2700..3440) between the sunlit front
        // cliff lip and a higher craggy Mojave ridge wall rising behind it, closing solidly across the top of the frame!
        PlaceCliff("GardenCliff_Rear0_FarLeft",   cliffVertB,    2740, -235, 19.5f, 11.4f, 13.0f, -6f, sinkY: 0.80f);
        PlaceCliff("GardenCliff_Rear1_LeftMid",   cliffCanyon02, 3060, -242, 20.5f, 11.8f, 13.5f,  5f, sinkY: 0.80f);
        PlaceCliff("GardenCliff_Rear2_Center",    cliffVertB,    3390, -238, 19.8f, 11.6f, 13.2f, -4f, sinkY: 0.80f);
        PlaceCliff("GardenCliff_Rear3_Right",     cliffVertA,    3740, -220, 21.0f, 11.2f, 13.5f,  8f, sinkY: 0.80f);
        PlaceCliff("GardenCliff_Rear4_FarRight",  cliffCanyon01, 4080, -215, 20.0f, 10.8f, 13.0f, -5f, sinkY: 0.80f);

        // Deep dark recessed rock shadow bed nestled inside the canyon cleft between Tier 1 & Tier 2
        // (ensures the upper-left crevice reads as a deep dark stone chasm — never flat sunlit sand!)
        var creviceMat = resources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("15100c"),
            Roughness = 0.98f,
            Metallic = 0.0f
        });
        GroundPoint creviceMidAbs = MapScrollBounds.FromOriginalScreen(3100.0, GardenCliffFootScreenY(3100.0) - 140.0);
        var creviceMidLocal = new GroundPoint(creviceMidAbs.X - _layout.Origin.X, creviceMidAbs.Z - _layout.Origin.Z);
        container.AddChild(new MeshInstance3D
        {
            Name = "GardenCliffCreviceFloor",
            Mesh = resources.Own(new BoxMesh { Size = new Vector3(44.0f, 3.2f, 9.5f) }),
            MaterialOverride = creviceMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = new Transform3D(new Basis(Vector3.Up, cliffBaseYaw), Point(creviceMidLocal, 1.5f))
        });

        // === GROUNDING BOULDER TALUS MOUNDS (REAL MATTE DARK BOULDERS ALONG CLIFF BASE!) ===
        ArroyoAsset? darkRockA = LoadArroyoAsset(ArroyoBridgeDir + "BridgeDarkRock01.glb") ?? LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder04.glb");
        ArroyoAsset? darkRockB = LoadArroyoAsset(ArroyoBridgeDir + "BridgeDarkRock02.glb") ?? LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder04.glb");
        ArroyoAsset? boulder = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder04.glb");
        ArroyoAsset?[] rockPool = { darkRockA, darkRockB, boulder };

        (double Sx, double DyPx, float Width, float ScaleY, int AssetIdx, float Yaw)[] talusRocks =
        {
            (2880,   4, 3.6f, 0.82f, 0, 0.4f),
            (2990,  14, 2.8f, 0.72f, 1, 1.8f),
            (3115,  10, 3.3f, 0.78f, 2, 2.5f),
            (3225,  18, 3.8f, 0.90f, 0, 0.9f),
            (3265,  26, 2.5f, 0.70f, 1, 3.7f),
            (3375,   8, 3.1f, 0.75f, 1, 1.2f),
            (3495,  12, 3.4f, 0.78f, 0, 4.3f),
            (3620,   6, 2.9f, 0.68f, 2, 2.1f),
            (3770,   4, 3.4f, 0.80f, 0, 5.1f),
            (3910,  10, 3.0f, 0.74f, 1, 0.7f),
        };
        for (int r = 0; r < talusRocks.Length; r++)
        {
            var tr = talusRocks[r];
            ArroyoAsset? asset = rockPool[tr.AssetIdx % rockPool.Length];
            if (asset == null) continue;
            GroundPoint abs = MapScrollBounds.FromOriginalScreen(tr.Sx, GardenCliffFootScreenY(tr.Sx) + tr.DyPx);
            var local = new GroundPoint(abs.X - _layout.Origin.X, abs.Z - _layout.Origin.Z);
            var rockNode = asset.Scene.Instantiate<Node3D>();
            rockNode.Name = $"GardenCliffTalus_{r}";
            rockNode.Transform = GroundedTransform(asset, Point(local, 0f), tr.Width, tr.Yaw, sinkY: 0.28f, scaleYMult: tr.ScaleY);
            container.AddChild(rockNode);
        }

        // Perched dry Oregon desert grass tufts tucked cleanly on the upper front cliff ridge lip beside the canyon crevice (User Image 1!)
        ArrayMesh rimGrass = BuildArroyoDryGrassMesh(resources, variant: 0);
        var rimTransforms = new List<Transform3D>();
        for (double sx = 2860; sx <= 3460; sx += 48.0)
        {
            double sy = GardenCliffFootScreenY(sx) - 74.0;
            GroundPoint abs = MapScrollBounds.FromOriginalScreen(sx, sy);
            Vector3 pos = Point(new GroundPoint(abs.X - _layout.Origin.X, abs.Z - _layout.Origin.Z), 7.25f);
            float w = 0.90f + HashFloat((int)sx, 19) * 0.40f;
            float yaw = HashFloat((int)sx, 37) * Mathf.Tau;
            rimTransforms.Add(GoldenGrassTransform(pos, w, 0.95f, yaw, sinkY: 0.10f));
        }
        if (rimTransforms.Count > 0)
        {
            var multi = resources.Own(new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = rimGrass,
                InstanceCount = rimTransforms.Count,
                VisibleInstanceCount = rimTransforms.Count
            });
            for (int i = 0; i < rimTransforms.Count; i++)
                SetMultiMeshInstanceTransform(multi, i, rimTransforms[i]);
            container.AddChild(new MultiMeshInstance3D
            {
                Name = "GardenCliffRimGrass",
                Multimesh = multi,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                LodBias = 1.0f
            });
        }
    }

    /// <summary>
    /// Creates a gently sculpted recessed puddle basin mesh (32 angular × 6 radial rings) so FO4 Glowing Sea
    /// radioactive pools nest organically into Arroyo's desert ground instead of sitting like flat cylinder pancakes.
    /// </summary>
    private ArrayMesh BuildRadioactivePoolMesh(ResourceScope resources)
    {
        if (_cachedRadPoolMesh != null && IsInstanceValid(_cachedRadPoolMesh))
            return _cachedRadPoolMesh;
        const int segs = 32;
        const int rings = 6;
        float[] radii = { 0.0f, 0.25f, 0.50f, 0.66f, 0.82f, 1.00f };
        float[] heights = { 0.020f, 0.022f, 0.026f, 0.044f, 0.024f, -0.018f };

        var verts = new List<Vector3>(1 + segs * (rings - 1));
        var norms = new List<Vector3>(1 + segs * (rings - 1));
        var uvs = new List<Vector2>(1 + segs * (rings - 1));
        var indices = new List<int>(segs * (rings - 1) * 6);

        verts.Add(new Vector3(0f, heights[0], 0f));
        norms.Add(Vector3.Up);
        uvs.Add(new Vector2(0.5f, 0.5f));

        for (int r = 1; r < rings; r++)
        {
            float rad = radii[r];
            float y = heights[r];
            for (int s = 0; s < segs; s++)
            {
                float a = s * (Mathf.Tau / segs);
                float cx = MathF.Cos(a) * rad;
                float cz = MathF.Sin(a) * rad;
                verts.Add(new Vector3(cx, y, cz));
                norms.Add(Vector3.Up);
                uvs.Add(new Vector2(0.5f + cx * 0.5f, 0.5f + cz * 0.5f));
            }
        }

        // Inner fan around center vertex 0 (Godot CW winding -> upward +Y normals)
        for (int s = 0; s < segs; s++)
        {
            int next = (s + 1) % segs;
            indices.Add(0);
            indices.Add(1 + s);
            indices.Add(1 + next);
        }
        // Concentric quads (Godot CW winding -> upward +Y normals)
        for (int r = 1; r < rings - 1; r++)
        {
            int ringStart = 1 + (r - 1) * segs;
            int nextRingStart = 1 + r * segs;
            for (int s = 0; s < segs; s++)
            {
                int next = (s + 1) % segs;
                int a = ringStart + s, b = ringStart + next;
                int c = nextRingStart + s, d = nextRingStart + next;
                indices.Add(a); indices.Add(c); indices.Add(d);
                indices.Add(a); indices.Add(d); indices.Add(b);
            }
        }

        var accN = new Vector3[verts.Count];
        for (int i = 0; i < indices.Count; i += 3)
        {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            Vector3 n = (verts[c] - verts[a]).Cross(verts[b] - verts[a]);
            accN[a] += n; accN[b] += n; accN[c] += n;
        }
        var tangents = new float[verts.Count * 4];
        for (int i = 0; i < verts.Count; i++)
        {
            Vector3 n = accN[i].LengthSquared() > 1e-8f ? accN[i].Normalized() : Vector3.Up;
            norms[i] = n;
            Vector3 t = new Vector3(1f - n.X * n.X, -n.Y * n.X, -n.Z * n.X);
            t = t.LengthSquared() > 1e-8f ? t.Normalized() : Vector3.Right;
            tangents[i * 4] = t.X; tangents[i * 4 + 1] = t.Y; tangents[i * 4 + 2] = t.Z; tangents[i * 4 + 3] = 1f;
        }

        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = norms.ToArray();
        arrays[(int)Mesh.ArrayType.Tangent] = tangents;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();

        var mesh = _resources.Own(new ArrayMesh());
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _cachedRadPoolMesh = mesh;
        return mesh;
    }

    private ShaderMaterial? CreateFo4RadioactivePoolMaterial(ResourceScope resources)
    {
        if (_cachedFo4RadPoolMaterial != null && IsInstanceValid(_cachedFo4RadPoolMaterial))
            return _cachedFo4RadPoolMaterial;
        Texture2D? gsWaterD = LoadRadPoolTexture("gs_water_d.png");
        Texture2D? gsWaterN = LoadRadPoolTexture("gs_water_n.png");
        Texture2D? gsMuckD = LoadRadPoolTexture("gs_topmuck_d.png");
        Texture2D? gsMudD = LoadRadPoolTexture("gs_mud_d.png");
        Texture2D? gsMudN = LoadRadPoolTexture("gs_mud_n.png");
        Texture2D? gooD = LoadRadPoolTexture("goopuddle_d.png");
        Texture2D? gooN = LoadRadPoolTexture("goopuddle_n.png");
        if (gsWaterD == null || gsWaterN == null || gsMuckD == null || gsMudD == null || gsMudN == null || gooD == null || gooN == null)
            return null;

        _fo4RadPoolShader ??= _resources.Own(new Shader { Code = Fo4RadioactivePoolShaderCode });
        var mat = _resources.Own(new ShaderMaterial { Shader = _fo4RadPoolShader });
        mat.SetShaderParameter("gs_water_d", gsWaterD);
        mat.SetShaderParameter("gs_water_n", gsWaterN);
        mat.SetShaderParameter("gs_topmuck_d", gsMuckD);
        mat.SetShaderParameter("gs_mud_d", gsMudD);
        mat.SetShaderParameter("gs_mud_n", gsMudN);
        mat.SetShaderParameter("goopuddle_d", gooD);
        mat.SetShaderParameter("goopuddle_n", gooN);
        _cachedFo4RadPoolMaterial = mat;
        return mat;
    }
}
