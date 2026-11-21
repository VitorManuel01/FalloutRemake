using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Dedicated 3D presentation layer for the Arroyo Great Bridge canyon (<c>maps/arbridge.map</c>, Map 5):
/// high-resolution screen-aligned sculpted 14.2m-deep gorge mesh with sheer stratified basalt/sandstone walls,
/// four bold sunlit flat-topped protruding cliff shelves (saliências) with overhanging undercut shadows,
/// authentic carved Arroyo tribal petroglyphs (sun spirals &amp; hunters), rocky shelf corbels &amp; pale south bridge
/// anchor boulders, dense golden-tan dry rim/ledge grass fringes, rich upper northern &amp; flank woodland trees,
/// the east camp hanging rope clothesline (<c>arwlsc14.frm</c>), and the painted tribal cross on the NE guard tent.
/// Strictly visual: zero collision bodies added; all Fallout 2 hex picking, navigation and blockers stay intact.
/// </summary>
public partial class TemplePreview
{
    private const string ArroyoBridgeDir = "res://Assets/Arroyo/Bridge/";

    private const string ArroyoBridgeCanyonShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2DArray albedo_layers : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray normal_layers : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray orm_layers : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D petroglyph_atlas : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform float world_uv_scale = 0.25;
uniform float normal_strength = 1.15;

varying vec3 v_world_pos;
varying vec3 v_world_normal;
varying vec2 v_screen_xy;
varying vec4 v_vert_col;

float hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

float value_noise(vec2 p) {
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
        v += a * value_noise(p);
        p = rot * p * 2.07 + vec2(11.3, 7.9);
        a *= 0.45;
    }
    return v;
}

vec3 sample_triplanar_albedo(vec3 wp, vec3 wn, float layer_idx, float scale) {
    vec3 blend = pow(abs(wn), vec3(4.0));
    blend /= max(0.0001, blend.x + blend.y + blend.z);
    vec3 cx = texture(albedo_layers, vec3(wp.zy * scale, layer_idx)).rgb;
    vec3 cy = texture(albedo_layers, vec3(wp.xz * scale, layer_idx)).rgb;
    vec3 cz = texture(albedo_layers, vec3(wp.xy * scale, layer_idx)).rgb;
    return cx * blend.x + cy * blend.y + cz * blend.z;
}

vec3 sample_triplanar_normal(vec3 wp, vec3 wn, float layer_idx, float scale) {
    vec3 blend = pow(abs(wn), vec3(4.0));
    blend /= max(0.0001, blend.x + blend.y + blend.z);
    vec3 nx = texture(normal_layers, vec3(wp.zy * scale, layer_idx)).rgb;
    vec3 ny = texture(normal_layers, vec3(wp.xz * scale, layer_idx)).rgb;
    vec3 nz = texture(normal_layers, vec3(wp.xy * scale, layer_idx)).rgb;
    return nx * blend.x + ny * blend.y + nz * blend.z;
}

vec4 sample_petro_quad(vec2 sx_y, vec2 min_b, vec2 max_b, vec2 q_offset) {
    vec2 u = (sx_y - min_b) / (max_b - min_b);
    if (u.x <= 0.0 || u.x >= 1.0 || u.y <= 0.0 || u.y >= 1.0) return vec4(0.0);
    vec2 uv = q_offset + vec2(u.x, 1.0 - u.y) * 0.5;
    return texture(petroglyph_atlas, uv);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    v_screen_xy = UV;
    v_vert_col = COLOR;
}

void fragment() {
    vec2 uv_ground = v_world_pos.xz * world_uv_scale;
    vec2 uv_macro = mat2(vec2(0.866, -0.5), vec2(0.5, 0.866)) * (v_world_pos.xz * 0.082);

    // 1) Sunlit desert plateau & flat protruding cliff-shelf dirt/gravel (matches ArroyoShadedTerrain desert layer a0!)
    vec3 a_desert = mix(
        texture(albedo_layers, vec3(uv_ground, 0.0)).rgb,
        texture(albedo_layers, vec3(uv_macro, 0.0)).rgb,
        0.34
    );
    a_desert *= vec3(1.10, 0.95, 0.79);
    float macro_f = fbm2(v_world_pos.xz * 0.065);
    float fine_f = value_noise(v_world_pos.xz * 0.34 + 3.1);
    float macro_tone = mix(0.84, 1.14, macro_f) * mix(0.95, 1.05, fine_f);
    vec3 dry_scrub_tint = mix(vec3(1.04, 0.98, 0.90), vec3(0.91, 0.95, 0.83), smoothstep(0.56, 0.82, macro_f) * 0.45);
    vec3 desert_col = a_desert * dry_scrub_tint * macro_tone;

    // Gravelly weathered rocky-earth dust for sunlit protruding cliff-ledge tops (matches desert plateau & FO2 ledges!)
    vec3 a_gravel = texture(albedo_layers, vec3(uv_ground * 1.18, 3.0)).rgb;
    float g_luma = dot(a_gravel, vec3(0.299, 0.587, 0.114));
    vec3 weathered_gravel = mix(vec3(g_luma), a_gravel, 0.45) * vec3(0.86, 0.77, 0.67);
    float in_canyon_flat = smoothstep(-0.4, -1.8, v_world_pos.y);
    float back_crease_ao = clamp(v_vert_col.r, 0.0, 1.0);
    vec3 flat_col = mix(desert_col, mix(desert_col * vec3(0.85, 0.84, 0.83), weathered_gravel, 0.46), in_canyon_flat);
    flat_col *= mix(1.0, 0.56, back_crease_ao);

    // 2) Sheer vertical dark-umber & charcoal stratified Arroyo canyon cliff rock!
    vec3 rock_tri = sample_triplanar_albedo(v_world_pos, v_world_normal, 4.0, 0.21);
    vec3 rock_det = sample_triplanar_albedo(v_world_pos, v_world_normal, 3.0, 0.42);
    vec3 rock_mix = mix(rock_tri, rock_det, 0.36);
    float luma = dot(rock_mix, vec3(0.299, 0.587, 0.114));
    vec3 cliff_col = mix(vec3(luma), rock_mix, 0.28) * vec3(0.39, 0.29, 0.22);

    // Sharp vertical basalt/sandstone fissure columns & horizontal geological strata!
    float strata_wobble = fbm2(vec2(v_screen_xy.x * 0.018, v_world_pos.y * 0.38)) * 2.5;
    float vert_col1 = sin(v_screen_xy.x * 0.14 + strata_wobble * 2.2) * 0.5 + 0.5;
    float vert_col2 = sin(v_screen_xy.x * 0.37 - strata_wobble * 1.4) * 0.5 + 0.5;
    float vert_cracks = smoothstep(0.10, 0.55, vert_col1) * mix(0.68, 1.16, vert_col2);
    float vert_fine = value_noise(vec2(v_screen_xy.x * 0.16, v_world_pos.y * 0.65));
    float horiz_band = sin(v_world_pos.y * 2.9 + strata_wobble * 1.4) * 0.5 + 0.5;
    float rock_relief = mix(0.44, 1.34, vert_cracks * 0.56 + vert_fine * 0.26 + horiz_band * 0.18);
    cliff_col *= rock_relief;

    // Dark overhang contact shadow hugging the top rim lip AND immediately beneath every protruding shelf lip!
    float rim_overhang_ao = mix(0.56, 1.0, smoothstep(-0.12, -1.15, v_world_pos.y));
    float ledge_under_shadow = clamp(v_vert_col.a, 0.0, 1.0);
    cliff_col *= rim_overhang_ao * mix(1.0, 0.32, ledge_under_shadow);

    // Iconic cool weathered charcoal-slate alcove wash right behind the north half of the bridge (User Image 1!)
    float cool_alcove = clamp(v_vert_col.g, 0.0, 1.0);
    vec3 slate_tint = vec3(luma * 0.62 + 0.05) * vec3(0.76, 0.79, 0.82) * mix(0.62, 1.24, vert_cracks);
    cliff_col = mix(cliff_col, slate_tint, cool_alcove * 0.50);

    // STRICT SLOPE-BASED BLEND:
    // Only genuinely flat horizontal surfaces (normal.y > 0.94, < 20 deg slope: plateaus & flat shelf tops)
    // get sunlit dusty gravelly dirt; every steep rocky lip bevel & sheer cliff wall (normal.y < 0.78)
    // immediately transitions to dark stratified cliff rock — zero glowing orange bevel triangles!
    float slope_rock = smoothstep(0.94, 0.78, v_world_normal.y);
    float deep_floor_rock = smoothstep(-7.6, -9.8, v_world_pos.y);
    float rock_weight = clamp(max(slope_rock, deep_floor_rock), 0.0, 1.0);
    rock_weight *= smoothstep(-0.04, -0.35, v_world_pos.y);

    vec3 albedo = mix(flat_col, cliff_col, rock_weight);

    // 3) Ancient Carved Arroyo Tribal Petroglyphs (projected ONLY onto camera-facing sheer North Cliff faces!)
    float faces_south = smoothstep(0.18, 0.58, dot(v_world_normal, vec3(-0.5, 0.0, 0.866)));
    float is_vertical_face = (1.0 - smoothstep(0.32, 0.66, v_world_normal.y)) * faces_south;
    float petro_mask = 0.0;
    vec3 petro_col = vec3(0.62, 0.52, 0.41);
    if (is_vertical_face > 0.02) {
        vec2 p_xy = vec2(v_screen_xy.x, v_world_pos.y);
        vec4 g0 = sample_petro_quad(p_xy, vec2(3640.0, -3.5), vec2(3815.0, -0.3), vec2(0.0, 0.0));
        vec4 g1 = sample_petro_quad(p_xy, vec2(3700.0, -9.2), vec2(3875.0, -3.5), vec2(0.0, 0.5));
        vec4 g2 = sample_petro_quad(p_xy, vec2(3420.0, -8.8), vec2(3580.0, -4.4), vec2(0.5, 0.0));
        vec4 g3 = sample_petro_quad(p_xy, vec2(4120.0, -6.0), vec2(4285.0, -1.2), vec2(0.5, 0.0));
        vec4 g4 = sample_petro_quad(p_xy, vec2(4310.0, -4.8), vec2(4465.0, -0.8), vec2(0.5, 0.5));
        vec4 g5 = sample_petro_quad(p_xy, vec2(4565.0, -5.0), vec2(4705.0, -0.9), vec2(0.5, 0.0));

        vec4 g = g0;
        if (g1.a > g.a) g = g1;
        if (g2.a > g.a) g = g2;
        if (g3.a > g.a) g = g3;
        if (g4.a > g.a) g = g4;
        if (g5.a > g.a) g = g5;

        float rock_wear = smoothstep(0.18, 0.78, vert_cracks * 0.65 + vert_fine * 0.35);
        petro_mask = g.a * is_vertical_face * mix(0.45, 1.0, rock_wear) * 0.44;
        petro_col = g.rgb * vec3(0.76, 0.68, 0.56) * mix(0.55, 1.02, rock_relief);
    }
    albedo = mix(albedo, petro_col, petro_mask);

    // 4) Deep Gorge AO & Shadowing (keep truly flat sunlit mid-cliff shelves evenly lit like the plateau!)
    float depth_ao = clamp(v_vert_col.b, 0.14, 1.0);
    float chasm_dark = mix(1.0, 0.18, smoothstep(-2.4, -13.4, v_world_pos.y));
    float sunlit_shelf = smoothstep(0.84, 0.96, v_world_normal.y) * smoothstep(-7.6, -6.2, v_world_pos.y);
    float effective_dark = mix(chasm_dark * mix(0.54, 1.0, depth_ao), mix(0.86, 0.96, depth_ao), sunlit_shelf);
    albedo *= effective_dark;

    // Deep dark ravine shadow pooling far below the bridge (> 7.2m below ground)
    float deep_haze = smoothstep(-7.2, -13.8, v_world_pos.y);
    albedo = mix(albedo, vec3(0.055, 0.042, 0.036), deep_haze * 0.72);

    vec3 n_desert = texture(normal_layers, vec3(uv_ground, 0.0)).rgb;
    vec3 n_rock = sample_triplanar_normal(v_world_pos, v_world_normal, 4.0, 0.24);
    vec3 norm_t = mix(n_desert, n_rock, rock_weight) * 2.0 - 1.0;
    norm_t.x += (vert_col1 - 0.5) * 0.58 * rock_weight;
    norm_t.y += (horiz_band - 0.5) * 0.26 * rock_weight;
    norm_t = normalize(norm_t);

    vec3 orm_d = texture(orm_layers, vec3(uv_ground, 0.0)).rgb;
    vec3 orm_r = texture(orm_layers, vec3(uv_ground * 0.82, 4.0)).rgb;
    vec3 orm = mix(orm_d, orm_r, rock_weight);

    ALBEDO = albedo;
    NORMAL_MAP = norm_t * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = normal_strength;
    AO = clamp(orm.r * effective_dark, 0.16, 1.0);
    ROUGHNESS = clamp(mix(orm.g, 0.94, petro_mask * 0.5 + rock_weight * 0.25), 0.72, 0.98);
    METALLIC = 0.0;
}
";

    private Shader? _arroyoBridgeCanyonShader;
    private Texture2D? _arroyoBridgePetroTex;

    /// <summary>
    /// Builds the complete Map 5 (<c>arbridge.map</c>) sculpted 3D canyon gorge, sunlit protruding cliff shelves
    /// (saliências) with rocky corbels &amp; golden grass rings, pale sandstone south bridge anchor rocks,
    /// dense upper northern &amp; perimeter desert woodland trees, east camp clothesline, and NE tent tribal cross.
    /// </summary>
    private void BuildArroyoBridgeCanyonAssembly(
        List<(GroundPoint Center, float Radius, float Yaw)> yurtCenters,
        ResourceScope resources)
    {
        if (_layout == null || _campaign == null || _campaign.CurrentMap != ArroyoSceneryCatalog.BridgeMapId)
            return;
        if (!EnsureArroyoTerrainTextures())
            return;

        _arroyoBridgeCanyonShader ??= _resources.Own(new Shader { Code = ArroyoBridgeCanyonShaderCode });
        if (_arroyoBridgePetroTex == null && ResourceLoader.Exists(ArroyoBridgeDir + "ArroyoBridgePetroglyphs.png"))
            _arroyoBridgePetroTex = ResourceLoader.Load<Texture2D>(ArroyoBridgeDir + "ArroyoBridgePetroglyphs.png");

        var canyonRoot = new Node3D { Name = "ArroyoBridgeCanyonAssembly" };
        canyonRoot.SetMeta("arroyo_category", ArroyoSceneryCategory.Cliff.ToString());
        canyonRoot.SetMeta("arroyo_asset", ArroyoBridgeDir + "ArroyoGreatBridge.glb");

        // 1) High-resolution screen-aligned sculpted 3D canyon mesh with 4 bold protruding shelves (saliências) & petroglyphs!
        MeshInstance3D canyonMesh = BuildSculptedBridgeCanyonMesh(resources);
        canyonRoot.AddChild(canyonMesh);

        // 2) Batched 3D Canyon Outcrops, Pale South Anchor Boulders, Rim/Ledge Golden Grass & Upper Northern Woodland!
        var batched = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        void QueueBridgeProp(string fullPath, Vector3 localPos, float width, float yaw, float sinkY = 0f, float scaleYMult = 1f, float pitch = 0f, float roll = 0f)
        {
            ArroyoAsset? a = LoadArroyoAsset(fullPath);
            if (a == null) return;
            if (!batched.TryGetValue(fullPath, out var list))
                batched[fullPath] = list = new List<Transform3D>();
            float maxHoriz = Math.Max(0.01f, Math.Max(a.Bounds.Size.X, a.Bounds.Size.Z));
            float scale = width / maxHoriz;
            Vector3 anchor = a.Bounds.Position + new Vector3(a.Bounds.Size.X * 0.5f, 0f, a.Bounds.Size.Z * 0.5f);
            Basis basis = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch) * new Basis(Vector3.Forward, roll);
            basis = basis.Scaled(new Vector3(scale, scale * scaleYMult, scale));
            list.Add(new Transform3D(basis, localPos + new Vector3(0f, -sinkY, 0f) - basis * anchor));
        }

        Vector3 LocalFromScreen(double sx, double sy, float y)
        {
            GroundPoint abs = MapScrollBounds.FromOriginalScreen(sx, sy);
            return Point(abs - _layout.Origin, y);
        }

        Vector3 LocalFromAbs(double absX, double absZ, float y) =>
            Point(new GroundPoint(absX - _layout.Origin.X, absZ - _layout.Origin.Z), y);

        // 2a) Vault 13 Pale Sandstone Anchor Boulders solidly grounded on the flat South plateau lip flanking the Great Bridge (User Image 2!)
        QueueBridgeProp(ArroyoBridgeDir + "BridgePaleAnchorRock02.glb", LocalFromAbs(78.75, 125.70, 0f), 2.35f, 0.55f, sinkY: 0.22f, scaleYMult: 1.05f);
        QueueBridgeProp(ArroyoBridgeDir + "BridgePaleAnchorRock02.glb", LocalFromAbs(77.55, 125.15, 0f), 1.55f, 2.05f, sinkY: 0.20f, scaleYMult: 0.85f);
        QueueBridgeProp(ArroyoBridgeDir + "BridgePaleAnchorRock02.glb", LocalFromAbs(83.40, 125.55, 0f), 2.25f, -0.85f, sinkY: 0.22f, scaleYMult: 1.02f);
        QueueBridgeProp(ArroyoBridgeDir + "BridgePaleAnchorRock02.glb", LocalFromAbs(84.45, 124.95, 0f), 1.50f, 1.40f, sinkY: 0.18f, scaleYMult: 0.80f);

        // 2b) Deep ravine floor rubble beneath the bridge (subtle dark rock outcrops around the bone04 skeleton — ZERO ledge-blocking rocks!)
        (double Sx, double SyOffFromNorth, float Y, float Width, float ScaleY, float Yaw)[] floorRocks =
        {
            (3955, 168, -14.2f, 3.2f, 0.52f, 0.80f),
            (4042, 188, -14.2f, 2.8f, 0.48f, 2.15f),
            (3892, 202, -14.3f, 2.8f, 0.46f, -1.10f),
        };
        foreach (var r in floorRocks)
        {
            double sy = ArroyoBridgeCanyon.NorthRimScreenY(r.Sx) + r.SyOffFromNorth;
            QueueBridgeProp(ArroyoBridgeDir + "BridgeDarkRock02.glb", LocalFromScreen(r.Sx, sy, r.Y), r.Width, r.Yaw, sinkY: 0.45f, scaleYMult: r.ScaleY);
        }

        // 2c) Dense Sun-Bleached Dusty Straw Dry Desert Grass Fringe outlining North Rim, South Rim & ALL FOUR Protruding Ledges!
        string[] grassAssets = { ArroyoBridgeDir + "BridgeDryGrass01.glb", ArroyoBridgeDir + "BridgeDryGrass02.glb", ArroyoOverhaulDir + "ArroyoGrassCluster01.glb" };
        // North Rim grass tufts (skipping the bridge entrance corridor sx 3825..3915!)
        for (double sx = 3420; sx <= 4720; sx += 24.0)
        {
            if (sx is >= 3825 and <= 3915) continue;
            int seed = (int)sx;
            double jx = (HashFloat(seed, 11) - 0.5f) * 14.0;
            double jy = -5.0 - HashFloat(seed, 23) * 14.0;
            double ny = ArroyoBridgeCanyon.NorthRimScreenY(sx + jx);
            float gw = 1.85f + HashFloat(seed, 37) * 0.70f;
            string ga = grassAssets[seed % 3];
            float yMult = ga.Contains("02", StringComparison.Ordinal) ? 1.95f : 1.58f;
            QueueBridgeProp(ga, LocalFromScreen(sx + jx, ny + jy, 0f), gw, HashFloat(seed, 53) * Mathf.Tau, sinkY: 0.05f, scaleYMult: yMult);
        }
        // South Rim grass tufts (skipping the South bridge landing sx 4225..4325!)
        for (double sx = 3420; sx <= 4720; sx += 22.0)
        {
            if (sx is >= 4225 and <= 4325) continue;
            int seed = (int)sx + 701;
            double jx = (HashFloat(seed, 13) - 0.5f) * 14.0;
            double jy = 6.0 + HashFloat(seed, 29) * 16.0;
            double sy = ArroyoBridgeCanyon.SouthRimScreenY(sx + jx);
            float gw = 1.90f + HashFloat(seed, 41) * 0.75f;
            string ga = grassAssets[seed % 3];
            float yMult = ga.Contains("02", StringComparison.Ordinal) ? 1.95f : 1.58f;
            QueueBridgeProp(ga, LocalFromScreen(sx + jx, sy + jy, 0f), gw, HashFloat(seed, 61) * Mathf.Tau, sinkY: 0.05f, scaleYMult: yMult);
        }
        // Dusty sun-bleached straw grass bands crowning ALL FOUR protruding cliff shelves (strictly inside solid shelf tops!)
        (double StartSx, double EndSx, double StepSx)[] ledgeGrassBands =
        {
            (3425, 3662, 22.0), // West Mid-Cliff Ledge
            (4160, 4346, 20.0), // East Saguaro & Green Bush Ledge
            (4384, 4488, 20.0), // East Stepped-Up Barrel Cactus Ledge
            (4570, 4715, 22.0), // Far-East Ledge
        };
        foreach (var band in ledgeGrassBands)
        {
            for (double sx = band.StartSx; sx <= band.EndSx; sx += band.StepSx)
            {
                int seed = (int)sx + 1301;
                double ny = ArroyoBridgeCanyon.NorthRimScreenY(sx);
                var (lw, _, startDn, lipDn) = ArroyoBridgeCanyon.SampleNorthLedgeProfile(sx);
                if (lw < 0.85) continue;
                // Place TWO staggered tufts per step (one mid-shelf flanking cacti/bushes, one crowning the protruding lip!)
                for (int rowIdx = 0; rowIdx < 2; rowIdx++)
                {
                    double frac = rowIdx == 0 ? (0.34 + HashFloat(seed, 17) * 0.22) : (0.64 + HashFloat(seed, 29) * 0.18);
                    double gx = sx + (HashFloat(seed, 7 + rowIdx) - 0.5f) * 8.0;
                    double sy = ny + startDn + (lipDn - startDn) * frac;
                    float ly = ArroyoBridgeCanyon.EvaluateCanyonElevation(gx, sy);
                    float gw = (rowIdx == 1 ? 1.92f : 1.62f) + HashFloat(seed + rowIdx * 9, 43) * 0.55f;
                    string ga = grassAssets[(seed + rowIdx) % grassAssets.Length];
                    float yMult = ga.Contains("02", StringComparison.Ordinal) ? 2.00f : 1.62f;
                    QueueBridgeProp(
                        ga,
                        LocalFromScreen(gx, sy, ly),
                        gw,
                        HashFloat(seed + rowIdx * 5, 67) * Mathf.Tau,
                        sinkY: 0.06f,
                        scaleYMult: yMult);
                }
            }
        }

        // 2d) Populate Upper Northern Woodland & West/East Outer Forest Flanks!
        // Frames the entire upper half of arbridge.map (north behind the tents & exit strip, plus wide 16:9 side flanks)
        // with dense Arroyo desert scrub trees, bushes, boulders & dry grass while keeping EVERY walkable camp/exit lane clear!
        QueueUpperWoodlandPerimeter(QueueBridgeProp, LocalFromScreen);

        // Emit batched MultiMeshes cleanly inside canyonRoot
        foreach (var (assetPath, transforms) in batched)
        {
            if (transforms.Count == 0) continue;
            ArroyoAsset? asset = LoadArroyoAsset(assetPath);
            if (asset == null) continue;
            string stem = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            bool isGrass = stem.Contains("Grass", StringComparison.OrdinalIgnoreCase);
            bool isTree = stem.Contains("Tree", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("Scrub", StringComparison.OrdinalIgnoreCase);
            foreach (ArroyoPart part in asset.Parts)
            {
                // Clone mesh surface materials for dry desert grass with natural sun-bleached dusty wheat-straw toning
                // and soft daylight translucency (matching Fallout 2's pale dry canyon bunchgrass, zero orange glare!)
                Mesh meshToUse = part.Mesh;
                if (isGrass)
                {
                    var clonedMesh = resources.Own((Mesh)part.Mesh.Duplicate());
                    for (int s = 0; s < clonedMesh.GetSurfaceCount(); s++)
                    {
                        if (clonedMesh.SurfaceGetMaterial(s) is StandardMaterial3D grassBase)
                        {
                            var dryStraw = resources.Own((StandardMaterial3D)grassBase.Duplicate());
                            dryStraw.AlbedoColor = new Color(1.36f, 1.32f, 1.16f, 1f);
                            dryStraw.BacklightEnabled = true;
                            dryStraw.Backlight = new Color(0.32f, 0.30f, 0.24f, 1f);
                            dryStraw.Roughness = 0.96f;
                            clonedMesh.SurfaceSetMaterial(s, dryStraw);
                        }
                    }
                    meshToUse = clonedMesh;
                }

                var multi = resources.Own(new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = meshToUse,
                    InstanceCount = transforms.Count,
                    VisibleInstanceCount = transforms.Count
                });
                for (int i = 0; i < transforms.Count; i++)
                    multi.SetInstanceTransform(i, transforms[i] * part.Transform);

                var mmNode = new MultiMeshInstance3D
                {
                    Name = "BridgeCanyon_" + stem,
                    Multimesh = multi,
                    MaterialOverride = part.Material,
                    CastShadow = isGrass ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
                    LodBias = 0.75f
                };
                if (isTree || stem.Contains("AnchorRock", StringComparison.OrdinalIgnoreCase))
                    ApplyWallCutoutToMultiMesh(mmNode);
                canyonRoot.AddChild(mmNode);
            }
        }

        // 3) East Camp Hanging Rope / Clothesline (arwlsc14.frm) connecting tree4 (98.80, 95.38) & tree6 (98.80, 102.38)!
        ArroyoAsset? ropeAsset = LoadArroyoAsset(ArroyoBridgeDir + "BridgeClotheslineRope.glb");
        if (ropeAsset != null)
        {
            var ropeNode = ropeAsset.Scene.Instantiate<Node3D>();
            ropeNode.Name = "ArroyoBridgeClothesline";
            ropeNode.Transform = new Transform3D(Basis.Identity, LocalFromAbs(98.80, 98.88, 0f));
            ApplyWallCutoutToNode(ropeNode);
            canyonRoot.AddChild(ropeNode);
        }

        // 4) Iconic painted rusty-red tribal cross emblem on the SE exterior wall of the NE guard tent (User Image 1!)
        foreach (var (yc, _, doorAngle) in yurtCenters)
        {
            bool opensFrontLeft = MathF.Abs(doorAngle) > 0.5f;
            if (!opensFrontLeft) continue;
            var crossMat = resources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color("6e281a"),
                Roughness = 0.94f,
                Metallic = 0f
            });
            var crossRoot = new Node3D
            {
                Name = "BridgeTentTribalCross",
                Position = Point(yc, 1.24f) + new Vector3(0.35f, 0f, 4.46f),
                Rotation = new Vector3(0.18f, 0f, 0f)
            };
            crossRoot.AddChild(new MeshInstance3D
            {
                Name = "CrossVert",
                Mesh = resources.Own(new BoxMesh { Size = new Vector3(0.24f, 0.96f, 0.04f) }),
                MaterialOverride = crossMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            crossRoot.AddChild(new MeshInstance3D
            {
                Name = "CrossHoriz",
                Mesh = resources.Own(new BoxMesh { Size = new Vector3(0.84f, 0.24f, 0.04f) }),
                MaterialOverride = crossMat,
                Position = new Vector3(0f, 0.08f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            ApplyWallCutoutToNode(crossRoot);
            canyonRoot.AddChild(crossRoot);
        }

        _world.AddChild(canyonRoot);
        _arroyoStructureNodes.Add(canyonRoot);
        _arroyoStructureCount++;
        GD.Print($"ARROYO_BRIDGE_CANYON_READY: sculpted 3D gorge + 4 sunlit cliff shelves, petroglyphs={_arroyoBridgePetroTex != null}, {batched.Count} woodland/crag/grass batches & clothesline built.");
    }

    /// <summary>
    /// Populates the upper northern woodland horizon (north of the tents &amp; Village exit strip) and West/East
    /// outer forest flanks of <c>arbridge.map</c> with sparse Arroyo desert scrub trees, bushes and dry grass
    /// without blocking any walkable path, exit grid, tent doorway or campfire plaza.
    /// </summary>
    private void QueueUpperWoodlandPerimeter(
        Action<string, Vector3, float, float, float, float, float, float> queueProp,
        Func<double, double, float, Vector3> localFromScreen)
    {
        (string Path, float BaseWidth, float SinkY)[] treePalette =
        {
            (ArroyoOverhaulDir + "ArroyoTreeCanyonB.glb", 2.85f, 0.06f),
            (ArroyoBridgeDir + "BridgeDeadScrub03.glb",   3.45f, 0.08f),
            (ArroyoBridgeDir + "BridgeDeadScrub04.glb",   3.55f, 0.08f),
            (ArroyoBridgeDir + "BridgeDeadScrub01.glb",   1.52f, 0.26f),
            (ArroyoBridgeDir + "BridgeDeadScrub02.glb",   1.62f, 0.26f),
            (ArroyoOverhaulDir + "ArroyoTreeDeadA.glb",   3.15f, 0.08f),
        };
        string[] bushPalette = { ArroyoBridgeDir + "BridgeGreenBush01.glb", ArroyoBridgeDir + "BridgeGreenBush02.glb" };
        string[] grassPalette = { ArroyoBridgeDir + "BridgeDryGrass01.glb", ArroyoBridgeDir + "BridgeDryGrass02.glb" };

        void PlaceGroveTree(double sx, double sy, int seed, float sizeMult = 1.0f)
        {
            var t = treePalette[(int)(ArroyoHash(seed, 19) % (uint)treePalette.Length)];
            float scaleVar = (0.86f + HashFloat(seed, 31) * 0.34f) * sizeMult;
            float yaw = HashFloat(seed, 47) * Mathf.Tau;
            queueProp(t.Path, localFromScreen(sx, sy, 0f), t.BaseWidth * scaleVar, yaw, t.SinkY, 1.0f, 0f, 0f);
            // Companion golden dry grass tuft + occasional green desert bush at tree foot
            float ga = HashFloat(seed, 61) * Mathf.Tau;
            string gPath = grassPalette[seed & 1];
            queueProp(gPath, localFromScreen(sx + MathF.Cos(ga) * 20f, sy + MathF.Sin(ga) * 14f, 0f),
                1.65f + HashFloat(seed, 71) * 0.50f, ga, 0.04f, gPath.Contains("02", StringComparison.Ordinal) ? 1.85f : 1.50f, 0f, 0f);
            if ((seed % 3) == 0)
            {
                queueProp(bushPalette[seed & 1], localFromScreen(sx - MathF.Cos(ga) * 26f, sy + 10f, 0f),
                    1.38f + HashFloat(seed, 83) * 0.35f, yaw + 1.1f, 0.04f, 1.0f, 0f, 0f);
            }
        }

        // 1) Northern Woodland Horizon (sy = -160 .. 68 across the entire top width sx = 3040 .. 5080!)
        // Frames the entire top of the screen seamlessly beyond the Arroyo Village exit strip while keeping a clear dirt arrival lane.
        int idx = 100;
        for (double sy = -155.0; sy <= 65.0; sy += 54.0)
        {
            for (double sx = 3040.0; sx <= 5080.0; sx += 78.0)
            {
                idx++;
                double jx = (HashFloat(idx, 13) - 0.5f) * 44.0;
                double jy = (HashFloat(idx, 29) - 0.5f) * 28.0;
                double px = sx + jx, py = sy + jy;
                // Keep a natural sunlit trail opening in the center arrival lane (sx 3955..4175, sy > -30)
                if (py > -30.0 && px >= 3955.0 && px <= 4175.0) continue;
                PlaceGroveTree(px, py, idx, 1.06f);
            }
        }

        // 2) Upper-North Inner Fringe flanking the arrival trail & framing the area behind the two tents (sy = 75 .. 285)
        // Keeps the central Village arrival corridor (sx 3915..4225) and both tent footprints 100% open & walkable!
        (double Sx, double Sy, float Scale)[] upperFlankTrees =
        {
            // NW upper woodland behind & left of the SW tent
            (3535, 160, 1.05f), (3645, 145, 1.02f), (3735, 130, 0.98f), (3795, 102, 0.96f),
            (3865, 118, 0.94f), (3905, 86, 0.90f), (3825, 178, 0.95f), (3880, 208, 0.88f),
            (3695, 195, 1.04f), (3765, 225, 0.95f), (3645, 285, 1.02f), (3715, 290, 0.92f),
            // NE upper woodland behind & right of the NE tent
            (4255, 84, 0.92f), (4325, 102, 0.98f), (4410, 135, 1.04f), (4555, 118, 1.06f),
            (4645, 145, 1.05f), (4305, 152, 0.94f), (4380, 185, 0.98f), (4455, 180, 1.02f),
            (4640, 215, 1.04f), (4385, 265, 0.92f),
        };
        for (int i = 0; i < upperFlankTrees.Length; i++)
        {
            var u = upperFlankTrees[i];
            PlaceGroveTree(u.Sx, u.Sy, 500 + i * 7, u.Scale);
        }

        // 3) Outer West & East Forest Extensions (sx = 3040..3475 and sx = 4635..5070, sy = 70..645)
        // Ensures widescreen 16:9 framing never reveals bald desert edges beside the original 4:3 scroll bounds!
        for (double sy = 80.0; sy <= 635.0; sy += 76.0)
        {
            // Far-West outer grove columns
            for (double sx = 3060.0; sx <= 3440.0; sx += 95.0)
            {
                idx++;
                double px = sx + (HashFloat(idx, 17) - 0.5f) * 48.0;
                double py = sy + (HashFloat(idx, 37) - 0.5f) * 40.0;
                if (py >= ArroyoBridgeCanyon.NorthRimScreenY(px) - 24.0) continue;
                PlaceGroveTree(px, py, idx, 1.02f);
            }
            // Far-East outer grove columns
            for (double sx = 4655.0; sx <= 5040.0; sx += 95.0)
            {
                idx++;
                double px = sx + (HashFloat(idx, 23) - 0.5f) * 48.0;
                double py = sy + (HashFloat(idx, 41) - 0.5f) * 40.0;
                if (py >= ArroyoBridgeCanyon.NorthRimScreenY(px) - 24.0) continue;
                PlaceGroveTree(px, py, idx, 1.02f);
            }
        }
    }

    private MeshInstance3D BuildSculptedBridgeCanyonMesh(ResourceScope resources)
    {
        const double sxMin = 2680.0;
        const double sxMax = 5440.0;
        const int cols = 280; // Δsx = 9.85px (~0.30m horizontal detail!)

        // Non-uniform normalized row coordinates u in [-0.18 .. 1.18] packing 56 ultra-fine rows directly onto
        // the upper North cliff wall (u=0..0.055), flat sunlit protruding shelves & crisp chiseled lips
        // (u=0.055..0.185), and the physical overhanging undercut cliff plunge right below each shelf (u=0.185..0.265)!
        var uSamples = new List<double>(104);
        void AddBand(double a, double b, int steps)
        {
            for (int i = 0; i < steps; i++)
                uSamples.Add(a + (b - a) * (i / (double)steps));
        }
        AddBand(-0.18, 0.00, 5);    // North plateau seamless apron
        AddBand(0.00, 0.055, 16);   // Sheer upper North cliff wall & shelf back crease!
        AddBand(0.055, 0.185, 24);  // Flat sunlit protruding mid-cliff shelves & chiseled rocky front lips!
        AddBand(0.185, 0.265, 16);  // Physical overhanging undercut rock drop immediately beneath shelf lips!
        AddBand(0.265, 0.88, 16);   // Deep canyon chasm walls & central ravine skeleton terrace
        AddBand(0.88, 1.00, 14);    // Sheer South cliff wall ascent
        AddBand(1.00, 1.18, 5);     // South plateau seamless apron
        uSamples.Add(1.18);
        int rows = uSamples.Count;

        int vertCount = (cols + 1) * rows;
        var verts = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var colsArr = new Color[vertCount];

        for (int ix = 0; ix <= cols; ix++)
        {
            double sx = sxMin + (sxMax - sxMin) * (ix / (double)cols);
            double ny = ArroyoBridgeCanyon.NorthRimScreenY(sx);
            double syRim = ArroyoBridgeCanyon.SouthRimScreenY(sx);
            double span = Math.Max(40.0, syRim - ny);
            var (ledgeW, _, startDn, lipDn) = ArroyoBridgeCanyon.SampleNorthLedgeProfile(sx);

            // Cool slate-grey alcove wash factor right behind the bridge's north half (sx 3875..4085, matching User Image 1!)
            float coolAlcove = (float)(
                Math.Clamp((sx - 3865.0) / 45.0, 0.0, 1.0)
                * (1.0 - Math.Clamp((sx - 4045.0) / 70.0, 0.0, 1.0)));

            for (int iy = 0; iy < rows; iy++)
            {
                double u = uSamples[iy];
                double sy = ny + u * span;
                double dn = sy - ny;
                float wy;
                double overhangPx = 0.0;
                if (u < 0.0)
                {
                    double edgeT = Math.Clamp(-u / 0.18, 0.0, 1.0);
                    wy = -0.021f - (float)(edgeT * edgeT * edgeT) * 0.032f;
                }
                else if (u > 1.0)
                {
                    double edgeT = Math.Clamp((u - 1.0) / 0.18, 0.0, 1.0);
                    wy = -0.021f - (float)(edgeT * edgeT * edgeT) * 0.032f;
                }
                else
                {
                    wy = ArroyoBridgeCanyon.EvaluateCanyonElevation(sx, sy) - 0.021f;
                    // True physical 3D rocky overhang undercut directly beneath each protruding shelf front lip!
                    // Leaves flat shelf top (dn <= lipDn) 100% untouched so camera-ray prop grounding stays 0.000m exact,
                    // while tucking the plunging lower cliff wall inward by ~0.62m under the lip so sunlight casts real depth!
                    if (ledgeW > 0.05 && dn > lipDn)
                    {
                        double tuckIn = Math.Clamp((dn - lipDn) / 6.0, 0.0, 1.0);
                        double tuckOut = 1.0 - Math.Clamp((dn - (lipDn + 14.0)) / 24.0, 0.0, 1.0);
                        overhangPx = 8.5 * ledgeW * tuckIn * tuckOut;
                    }
                }

                GroundPoint abs = MapScrollBounds.FromOriginalScreen(sx, sy - overhangPx);
                int idx = iy * (cols + 1) + ix;
                verts[idx] = Point(abs - _layout!.Origin, wy);
                uvs[idx] = new Vector2((float)sx, (float)sy);

                // Vertex color channels:
                //   R = back-crease AO hugging where the flat shelf top meets the sheer vertical upper petroglyph wall
                //   G = cool slate alcove behind bridge
                //   B = canyon depth AO (with extra darkness inside East vertical slot chimney sx≈4520)
                //   A = deep overhanging undercut shadow directly beneath each protruding shelf front lip!
                float backCreaseAo = (float)(ledgeW
                    * Math.Clamp((dn - (startDn - 3.0)) / 4.0, 0.0, 1.0)
                    * (1.0 - Math.Clamp((dn - (startDn + 3.0)) / 10.0, 0.0, 1.0)));
                float underShelfShadow = (float)(ledgeW
                    * Math.Clamp((dn - (lipDn - 1.0)) / 4.5, 0.0, 1.0)
                    * (1.0 - Math.Clamp((dn - (lipDn + 14.0)) / 16.0, 0.0, 1.0)));
                float alcoveG = coolAlcove * (wy < -0.35f && wy > -9.2f ? 1f : 0.25f);
                float depthAo = Math.Clamp(1.0f - MathF.Max(0f, -wy - 1.0f) / 14.5f, 0.16f, 1.0f);
                float slotDark = MathF.Exp(-MathF.Pow((float)(sx - 4520.0) / 22.0f, 2f)) * (wy < -1.0f ? 0.62f : 0f);
                depthAo = MathF.Max(0.14f, depthAo - slotDark);
                colsArr[idx] = new Color(backCreaseAo, alcoveG, depthAo, underShelfShadow);
            }
        }

        int quadCount = cols * (rows - 1);
        var indices = new int[quadCount * 6];
        int p = 0;
        int stride = cols + 1;
        for (int iy = 0; iy < rows - 1; iy++)
        {
            for (int ix = 0; ix < cols; ix++)
            {
                int v00 = iy * stride + ix;
                int v10 = v00 + 1;
                int v01 = v00 + stride;
                int v11 = v01 + 1;
                indices[p++] = v00; indices[p++] = v10; indices[p++] = v11;
                indices[p++] = v00; indices[p++] = v11; indices[p++] = v01;
            }
        }

        var norms = new Vector3[vertCount];
        for (int i = 0; i < indices.Length; i += 3)
        {
            Vector3 a = verts[indices[i]], b = verts[indices[i + 1]], c = verts[indices[i + 2]];
            Vector3 n = (c - a).Cross(b - a);
            norms[indices[i]] += n;
            norms[indices[i + 1]] += n;
            norms[indices[i + 2]] += n;
        }
        var tangents = new float[vertCount * 4];
        for (int i = 0; i < vertCount; i++)
        {
            Vector3 n = norms[i].LengthSquared() > 1e-8f ? norms[i].Normalized() : Vector3.Up;
            norms[i] = n;
            Vector3 t = new Vector3(1f - n.X * n.X, -n.Y * n.X, -n.Z * n.X);
            t = t.LengthSquared() > 1e-8f ? t.Normalized() : Vector3.Right;
            tangents[i * 4] = t.X; tangents[i * 4 + 1] = t.Y; tangents[i * 4 + 2] = t.Z; tangents[i * 4 + 3] = 1f;
        }

        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Tangent] = tangents;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Color] = colsArr;
        arrays[(int)Mesh.ArrayType.Index] = indices;

        var mesh = resources.Own(new ArrayMesh());
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

        var mat = resources.Own(new ShaderMaterial { Shader = _arroyoBridgeCanyonShader });
        mat.SetShaderParameter("albedo_layers", _arroyoTerrainAlbedoArray!);
        mat.SetShaderParameter("normal_layers", _arroyoTerrainNormalArray!);
        mat.SetShaderParameter("orm_layers", _arroyoTerrainOrmArray!);
        if (_arroyoBridgePetroTex != null)
            mat.SetShaderParameter("petroglyph_atlas", _arroyoBridgePetroTex);

        return new MeshInstance3D
        {
            Name = "ArroyoBridgeCanyonMesh",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On
        };
    }
}
