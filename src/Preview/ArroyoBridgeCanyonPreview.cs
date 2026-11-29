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
uniform sampler2D rubble_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_orm : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D petroglyph_atlas : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform float world_uv_scale = 0.25;
uniform float normal_strength = 1.15;
uniform float v2_palette = 0.0;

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

vec4 desert_pebble_field(vec2 p) {
    vec2 warp = vec2(value_noise(p * 1.35 + vec2(3.1, 7.4)), value_noise(p * 1.35 + vec2(19.7, 2.3))) - 0.5;
    p += warp * 0.55;
    vec2 cell = floor(p);
    vec2 f = fract(p);
    float d1 = 8.0;
    float d2 = 8.0;
    vec2 best_off = vec2(0.0);
    float best_id = 0.0;
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            vec2 g = vec2(float(x), float(y));
            vec2 c = cell + g;
            vec2 rnd = vec2(hash21(c), hash21(c + vec2(37.2, 91.7)));
            vec2 o = g + (0.12 + 0.76 * rnd) - f;
            float d = dot(o, o);
            if (d < d1) {
                d2 = d1;
                d1 = d;
                best_off = o;
                best_id = rnd.x;
            } else if (d < d2) {
                d2 = d;
            }
        }
    }
    float dist = sqrt(d1);
    float edge = sqrt(d2) - dist;
    float clod = smoothstep(0.04, 0.24, edge) * (0.45 + 0.55 * best_id);
    float crevice = smoothstep(0.18, 0.01, edge);
    vec2 n_off = -best_off * clod * 2.1;
    return vec4(clod, crevice, n_off.x, n_off.y);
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

    // STRICT SLOPE-BASED BLEND:
    // Only genuinely flat horizontal surfaces (normal.y > 0.94, < 20 deg slope: plateaus & flat shelf tops)
    // get sunlit dusty gravelly dirt; every steep rocky lip bevel & sheer cliff wall (normal.y < 0.78)
    // immediately transitions to dark stratified cliff rock — zero glowing orange bevel triangles!
    float slope_rock = smoothstep(0.94, 0.78, v_world_normal.y);
    float deep_floor_rock = smoothstep(-7.6, -9.8, v_world_pos.y);
    float rock_weight = clamp(max(slope_rock, deep_floor_rock), 0.0, 1.0);
    rock_weight *= smoothstep(-0.04, -0.35, v_world_pos.y);

    // 1) Sunlit desert plateau & flat protruding cliff-shelf dirt/gravel:
    // Matches ArroyoShadedTerrain's EXACT Klamath-calibrated TerrainV2 desaturation, color grading & gravelly woodland soil
    // so the canyon rim apron merges 100% seamlessly into ArroyoShadedTerrain with ZERO color seam!
    vec3 a_desert = mix(
        texture(albedo_layers, vec3(uv_ground, 0.0)).rgb,
        texture(albedo_layers, vec3(uv_macro, 0.0)).rgb,
        0.34
    );
    vec3 g0 = mix(vec3(0.76, 0.66, 0.56), vec3(0.48, 0.42, 0.36), v2_palette);
    vec3 g2 = mix(vec3(0.46, 0.37, 0.29), vec3(0.42, 0.36, 0.30), v2_palette);
    vec3 g3 = mix(vec3(0.68, 0.59, 0.50), vec3(0.46, 0.40, 0.33), v2_palette);
    if (v2_palette > 0.5) {
        float l0 = dot(a_desert, vec3(0.2126, 0.7152, 0.0722));
        a_desert = mix(vec3(l0), a_desert, 0.54);
    }
    a_desert *= g0;

    // Living pebbly disturbed canyon vegetation soil along North/South rims (EXACTLY matching ArroyoShadedTerrain's
    // vertex-baked veg_soil in v_vert_col.r on flat plateau aprons!) & sunlit mid-cliff shelves!
    vec3 orm_d = texture(orm_layers, vec3(uv_ground, 0.0)).rgb;
    vec3 orm_3 = texture(orm_layers, vec3(uv_ground * 0.92, 3.0)).rgb;
    float veg_pebble_h = orm_3.b;
    float veg_n = fbm2(v_world_pos.xz * 0.52 + vec2(4.7, -3.2));
    float in_canyon_flat = smoothstep(-0.4, -1.8, v_world_pos.y);
    float apron_veg = clamp(v_vert_col.r, 0.0, 1.0) * (1.0 - in_canyon_flat);
    float veg_soil = max(apron_veg, in_canyon_flat * 0.96);
    float veg_blend = clamp(smoothstep(0.10, 0.62, veg_soil + (veg_n - 0.5) * 0.42 + (veg_pebble_h - 0.5) * 0.24), 0.0, 1.0);
    float soil_crevice = 0.0;
    vec2 peb_norm_off = vec2(0.0);
    vec3 rub_norm_sample = vec3(0.0, 0.0, 1.0);
    float rub_ao_sample = 1.0;
    vec3 base_plateau = a_desert;
    if (rock_weight < 0.999 && veg_blend > 0.001) {
        vec3 a2 = texture(albedo_layers, vec3(uv_ground * 1.15, 2.0)).rgb;
        vec3 a3 = mix(
            texture(albedo_layers, vec3(uv_ground * 0.92, 3.0)).rgb,
            texture(albedo_layers, vec3(uv_macro, 3.0)).rgb,
            0.25
        );
        if (v2_palette > 0.5) {
            float l2 = dot(a2, vec3(0.2126, 0.7152, 0.0722));
            float l3 = dot(a3, vec3(0.2126, 0.7152, 0.0722));
            a2 = mix(vec3(l2), a2, 0.58);
            a3 = mix(vec3(l3), a3, 0.50);
        }
        a2 *= g2;
        a3 *= g3;
        mat2 rot_rub = mat2(vec2(0.866, 0.500), vec2(-0.500, 0.866));
        vec3 a_rub = mix(
            texture(rubble_albedo, v_world_pos.xz * 0.64).rgb,
            texture(rubble_albedo, (rot_rub * v_world_pos.xz) * 0.36).rgb,
            0.38
        );
        float rub_luma = dot(a_rub, vec3(0.2126, 0.7152, 0.0722));
        vec3 warm_rub = mix(a_rub, vec3(rub_luma), 0.56) * vec3(0.67, 0.58, 0.47);
        rub_norm_sample = texture(rubble_normal, v_world_pos.xz * 0.64).rgb * 2.0 - 1.0;
        rub_ao_sample = texture(rubble_orm, v_world_pos.xz * 0.64).r;

        float veg_clod = fbm2(v_world_pos.xz * 2.35 + vec2(-2.1, 8.4));
        vec4 peb_coarse = desert_pebble_field(v_world_pos.xz * 3.40 + vec2(1.7, -4.3));
        vec4 peb_fine = desert_pebble_field(v_world_pos.xz * 7.80 + vec2(-6.1, 2.9));
        float clod_top = clamp(peb_coarse.x * 0.62 + peb_fine.x * 0.48, 0.0, 1.0);
        soil_crevice = clamp(peb_coarse.y * 0.64 + peb_fine.y * 0.48, 0.0, 1.0);
        peb_norm_off = peb_coarse.zw * 0.65 + peb_fine.zw * 0.35;
        vec3 churned_earth = mix(mix(a3, warm_rub, 0.56) * vec3(0.84, 0.80, 0.75), a2 * vec3(0.78, 0.74, 0.69), 0.34);
        churned_earth *= mix(0.78, 1.08, veg_clod);
        vec3 clod_stone = mix(warm_rub * vec3(0.94, 0.90, 0.85), a_desert * vec3(0.98, 0.94, 0.89), 0.38);
        vec3 veg_earth_col = mix(churned_earth, clod_stone, clod_top * 0.46);
        veg_earth_col *= mix(1.0, 0.54, soil_crevice * 0.72);
        base_plateau = mix(a_desert, veg_earth_col, veg_blend * 0.88);
    }

    float macro_f = fbm2(v_world_pos.xz * 0.085);
    float fine_f = value_noise(v_world_pos.xz * 0.42 + 3.1);
    float grit_n = value_noise(v_world_pos.xz * 7.8) * 0.6 + value_noise(v_world_pos.xz * 16.4 + 3.1) * 0.4;
    float macro_tone = mix(0.85, 1.14, macro_f) * mix(0.95, 1.05, fine_f) * (1.0 + (grit_n - 0.5) * 0.12);
    vec3 desert_col = base_plateau * macro_tone;

    float back_crease_ao = clamp(v_vert_col.r, 0.0, 1.0) * in_canyon_flat;
    vec3 flat_col = mix(desert_col, desert_col * vec3(0.90, 0.88, 0.86), in_canyon_flat);
    flat_col *= mix(1.0, 0.56, back_crease_ao);

    // 2) Sheer vertical dark-umber & charcoal stratified Arroyo canyon cliff rock!
    // Sharp vertical basalt/sandstone fissure columns & horizontal geological strata!
    float strata_wobble = fbm2(vec2(v_screen_xy.x * 0.018, v_world_pos.y * 0.38)) * 2.5;
    float vert_col1 = sin(v_screen_xy.x * 0.14 + strata_wobble * 2.2) * 0.5 + 0.5;
    float vert_col2 = sin(v_screen_xy.x * 0.37 - strata_wobble * 1.4) * 0.5 + 0.5;
    float vert_cracks = smoothstep(0.10, 0.55, vert_col1) * mix(0.68, 1.16, vert_col2);
    float vert_fine = value_noise(vec2(v_screen_xy.x * 0.16, v_world_pos.y * 0.65));
    float horiz_band = sin(v_world_pos.y * 2.9 + strata_wobble * 1.4) * 0.5 + 0.5;
    float rock_relief = mix(0.44, 1.34, vert_cracks * 0.56 + vert_fine * 0.26 + horiz_band * 0.18);

    vec3 cliff_col = vec3(0.0);
    if (rock_weight > 0.001) {
        vec3 rock_tri = sample_triplanar_albedo(v_world_pos, v_world_normal, 4.0, 0.21);
        vec3 rock_det = sample_triplanar_albedo(v_world_pos, v_world_normal, 3.0, 0.42);
        vec3 rock_mix = mix(rock_tri, rock_det, 0.36);
        float luma = dot(rock_mix, vec3(0.2126, 0.7152, 0.0722));
        cliff_col = mix(vec3(luma), rock_mix, 0.26) * vec3(0.37, 0.31, 0.25);
        cliff_col *= rock_relief;

        // Dark overhang contact shadow hugging the top rim lip AND immediately beneath every protruding shelf lip!
        float rim_overhang_ao = mix(0.56, 1.0, smoothstep(-0.12, -1.15, v_world_pos.y));
        float ledge_under_shadow = clamp(v_vert_col.a, 0.0, 1.0);
        cliff_col *= rim_overhang_ao * mix(1.0, 0.32, ledge_under_shadow);

        // Iconic cool weathered charcoal-slate alcove wash right behind the north half of the bridge (User Image 1!)
        float cool_alcove = clamp(v_vert_col.g, 0.0, 1.0);
        vec3 slate_tint = vec3(luma * 0.62 + 0.05) * vec3(0.76, 0.79, 0.82) * mix(0.62, 1.24, vert_cracks);
        cliff_col = mix(cliff_col, slate_tint, cool_alcove * 0.50);
    }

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
        petro_col = g.rgb * vec3(0.72, 0.66, 0.57) * mix(0.55, 1.02, rock_relief);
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
    albedo = mix(albedo, vec3(0.050, 0.040, 0.034), deep_haze * 0.72);

    vec3 n_desert = texture(normal_layers, vec3(uv_ground, 0.0)).rgb;
    vec3 n_flat_t = n_desert * 2.0 - 1.0;
    if (rock_weight < 0.999 && veg_blend > 0.001) {
        vec3 n_veg_a = texture(normal_layers, vec3(uv_ground * 0.92, 3.0)).rgb;
        vec3 n_veg_b = texture(normal_layers, vec3(uv_ground * 2.15 + vec2(0.37, 0.19), 3.0)).rgb;
        vec3 n_veg_t = mix(((n_veg_a * 0.50 + n_veg_b * 0.50) * 2.0 - 1.0) * vec3(1.45, 1.45, 1.0), rub_norm_sample, 0.52);
        n_veg_t.xy += peb_norm_off * 0.85;
        n_veg_t = normalize(n_veg_t);
        n_flat_t = mix(n_flat_t, n_veg_t, veg_blend * 0.86);
    }
    vec3 n_rock_t = rock_weight > 0.001
        ? sample_triplanar_normal(v_world_pos, v_world_normal, 4.0, 0.24) * 2.0 - 1.0
        : n_flat_t;
    vec3 norm_t = mix(n_flat_t, n_rock_t, rock_weight);
    norm_t.x += (vert_col1 - 0.5) * 0.58 * rock_weight;
    norm_t.y += (horiz_band - 0.5) * 0.26 * rock_weight;
    norm_t = normalize(norm_t);

    vec3 orm_r = texture(orm_layers, vec3(uv_ground * 0.82, 4.0)).rgb;
    vec3 orm = mix(mix(orm_d, orm_3, veg_blend * 0.80), orm_r, rock_weight);

    ALBEDO = albedo;
    NORMAL_MAP = norm_t * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = normal_strength * mix(mix(1.0, 1.48, veg_blend), 1.0, rock_weight);
    AO = clamp(mix(orm.r, orm.r * rub_ao_sample, veg_blend * (1.0 - rock_weight) * 0.55) * effective_dark * mix(1.0, 0.76 + 0.24 * (1.0 - soil_crevice), veg_blend * (1.0 - rock_weight)), 0.18, 1.0);
    AO_LIGHT_AFFECT = 0.64;
    ROUGHNESS = clamp(mix(orm.g * 0.90 + 0.14, 0.96, petro_mask * 0.5 + rock_weight * 0.25 + veg_blend * (1.0 - rock_weight) * 0.45), 0.82, 0.98);
    SPECULAR = 0.09;
    METALLIC = 0.0;
}
";

    private Shader? _arroyoBridgeCanyonShader;
    private Texture2D? _arroyoBridgePetroTex;
    private (GroundPoint Origin, bool V2, ArrayMesh Mesh, ShaderMaterial Material)? _cachedBridgeCanyonMesh;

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
            _arroyoBridgePetroTex = _resources.Own(ResourceLoader.Load<Texture2D>(ArroyoBridgeDir + "ArroyoBridgePetroglyphs.png"));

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

        // 2c) Zoom-Invariant Solid 3D Golden-Straw Desert Bunchgrass outlining North Rim, South Rim, ALL 4 Ledges & Woodland Floor!
        // Uses pure 3D geometric stalks (ZERO alpha-scissor mipmap collapse!) so grass stays lush & golden even at max zoom-out!
        var rimGrassA = new List<Transform3D>(768);
        var rimGrassB = new List<Transform3D>(768);
        void QueueGoldenGrass(Vector3 localPos, float width, float heightMult, float yaw, int seed, float sinkY = 0.02f)
        {
            Transform3D tf = GoldenGrassTransform(localPos, width, heightMult, yaw, sinkY);
            if ((seed & 1) == 0) rimGrassA.Add(tf);
            else rimGrassB.Add(tf);
        }

        // North Rim organic golden-ochre bunchgrass clumps (natural gaps letting dark pebbly soil peek through!)
        for (double sx = 3380; sx <= 4760; sx += 26.0)
        {
            if (sx is >= 3826 and <= 3922) continue;
            int seed = (int)sx;
            // Natural organic gaps along the canyon lip so it reads as desert bunchgrass tufts, never a solid hedge!
            if ((ArroyoHash(seed, 91) % 7u) == 0u) continue;
            int clumpCount = (ArroyoHash(seed, 97) % 3u) == 0u ? 1 : 2;
            for (int r = 0; r < clumpCount; r++)
            {
                double jx = (HashFloat(seed, 11 + r * 7) - 0.5f) * 18.0;
                double jy = r == 0
                    ? (-4.0 - HashFloat(seed, 23) * 12.0)
                    : (-14.0 - HashFloat(seed, 29) * 18.0);
                double px = sx + jx;
                if (px is >= 3826 and <= 3922) continue;
                double ny = ArroyoBridgeCanyon.NorthRimScreenY(px);
                float gw = (r == 0 ? 0.92f : 0.78f) + HashFloat(seed + r * 13, 37) * 0.36f;
                float hm = 0.88f + HashFloat(seed + r * 19, 43) * 0.32f;
                QueueGoldenGrass(LocalFromScreen(px, ny + jy, 0f), gw, hm, HashFloat(seed + r * 5, 53) * Mathf.Tau, seed + r);
            }
        }
        // South Rim organic golden-ochre bunchgrass clumps (skipping South bridge landing sx 4225..4325!)
        for (double sx = 3380; sx <= 4760; sx += 26.0)
        {
            if (sx is >= 4225 and <= 4325) continue;
            int seed = (int)sx + 701;
            if ((ArroyoHash(seed, 91) % 7u) == 0u) continue;
            int clumpCount = (ArroyoHash(seed, 97) % 3u) == 0u ? 1 : 2;
            for (int r = 0; r < clumpCount; r++)
            {
                double jx = (HashFloat(seed, 13 + r * 9) - 0.5f) * 18.0;
                double jy = r == 0
                    ? (5.0 + HashFloat(seed, 29) * 12.0)
                    : (16.0 + HashFloat(seed, 31) * 18.0);
                double px = sx + jx;
                if (px is >= 4225 and <= 4325) continue;
                double sy = ArroyoBridgeCanyon.SouthRimScreenY(px);
                float gw = (r == 0 ? 0.94f : 0.80f) + HashFloat(seed + r * 11, 41) * 0.36f;
                float hm = 0.90f + HashFloat(seed + r * 17, 47) * 0.32f;
                QueueGoldenGrass(LocalFromScreen(px, sy + jy, 0f), gw, hm, HashFloat(seed + r * 7, 61) * Mathf.Tau, seed + r);
            }
        }
        // Golden-ochre bunchgrass tufts crowning ALL FOUR protruding cliff shelves (leaving room for cacti & bushes to shine!)
        (double StartSx, double EndSx, double StepSx)[] ledgeGrassBands =
        {
            (3420, 3668, 22.0), // West Mid-Cliff Ledge
            (4156, 4348, 22.0), // East Saguaro & Green Bush Ledge
            (4380, 4492, 22.0), // East Stepped-Up Barrel Cactus Ledge
            (4566, 4720, 22.0), // Far-East Ledge
        };
        foreach (var band in ledgeGrassBands)
        {
            for (double sx = band.StartSx; sx <= band.EndSx; sx += band.StepSx)
            {
                int seed = (int)sx + 1301;
                double ny = ArroyoBridgeCanyon.NorthRimScreenY(sx);
                var (lw, _, startDn, lipDn) = ArroyoBridgeCanyon.SampleNorthLedgeProfile(sx);
                if (lw < 0.85) continue;
                for (int rowIdx = 0; rowIdx < 2; rowIdx++)
                {
                    double frac = rowIdx == 0 ? (0.32 + HashFloat(seed, 17) * 0.22) : (0.64 + HashFloat(seed, 29) * 0.18);
                    double gx = sx + (HashFloat(seed, 7 + rowIdx) - 0.5f) * 8.0;
                    double sy = ny + startDn + (lipDn - startDn) * frac;
                    float ly = ArroyoBridgeCanyon.EvaluateCanyonElevation(gx, sy);
                    float gw = (rowIdx == 1 ? 0.88f : 0.76f) + HashFloat(seed + rowIdx * 9, 43) * 0.32f;
                    float hm = 0.88f + HashFloat(seed + rowIdx * 11, 59) * 0.28f;
                    QueueGoldenGrass(LocalFromScreen(gx, sy, ly), gw, hm, HashFloat(seed + rowIdx * 5, 67) * Mathf.Tau, seed + rowIdx, sinkY: 0.04f);
                }
            }
        }

        // 2d) Populate FULL Arroyo Bridge Forest flanking BOTH yurts, Upper Northern Horizon, South Flanks,
        // round barrel cacti & lush golden grass carpets (matching original FO2 arbridge.map density!)
        QueueUpperWoodlandPerimeter(yurtCenters, QueueBridgeProp, QueueGoldenGrass, LocalFromScreen);

        // Emit zoom-invariant solid 3D golden-straw desert bunchgrass MultiMeshes (LodBias = 1.0, zero mipmap collapse!)
        void EmitSolidGrassBatch(string batchName, int variant, List<Transform3D> list)
        {
            if (list.Count == 0) return;
            ArrayMesh grassMesh = BuildArroyoDryGrassMesh(resources, variant);
            var multi = resources.Own(new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = grassMesh,
                InstanceCount = list.Count,
                VisibleInstanceCount = list.Count
            });
            for (int i = 0; i < list.Count; i++)
                multi.SetInstanceTransform(i, list[i]);
            canyonRoot.AddChild(new MultiMeshInstance3D
            {
                Name = batchName,
                Multimesh = multi,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                LodBias = 1.0f
            });
        }
        EmitSolidGrassBatch("BridgeCanyon_GoldenGrassA", 0, rimGrassA);
        EmitSolidGrassBatch("BridgeCanyon_GoldenGrassB", 1, rimGrassB);

        // Emit batched MultiMeshes cleanly inside canyonRoot
        foreach (var (assetPath, transforms) in batched)
        {
            if (transforms.Count == 0) continue;
            ArroyoAsset? asset = LoadArroyoAsset(assetPath);
            if (asset == null) continue;
            string stem = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            bool isTree = stem.Contains("Tree", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("Scrub", StringComparison.OrdinalIgnoreCase);
            bool isCactus = stem.Contains("Cactus", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("Saguaro", StringComparison.OrdinalIgnoreCase);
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

                var mmNode = new MultiMeshInstance3D
                {
                    Name = "BridgeCanyon_" + stem,
                    Multimesh = multi,
                    MaterialOverride = part.Material,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                    LodBias = 0.85f
                };
                if (isTree || isCactus || stem.Contains("AnchorRock", StringComparison.OrdinalIgnoreCase))
                    ApplyWallCutoutToMultiMesh(mmNode, disableFoliageNormalGuard: stem.StartsWith("Kla_Canyon_Tree_", StringComparison.OrdinalIgnoreCase));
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
    /// Populates the FULL Arroyo Bridge forest surrounding both guard yurts (dense West &amp; East inner woodland flanks,
    /// northern horizon, and south plateau flanks) with slender dark desert trees, green bushes, round barrel cacti,
    /// and thick carpets of zoom-invariant golden-straw grass — matching original Fallout 2's <c>arbridge.map</c> density
    /// while strictly keeping EVERY yurt doorway, campfire plaza, NPC, clothesline, exit strip, and walkway 100% clear!
    /// </summary>
    private void QueueUpperWoodlandPerimeter(
        List<(GroundPoint Center, float Radius, float Yaw)> yurtCenters,
        Action<string, Vector3, float, float, float, float, float, float> queueProp,
        Action<Vector3, float, float, float, int, float> queueGrass,
        Func<double, double, float, Vector3> localFromScreen)
    {
        (string Path, float BaseWidth, float SinkY)[] treePalette =
        {
            (KlamathCanyonCatalog.TreeAAsset, 2.70f, 0.08f),
            (KlamathCanyonCatalog.TreeBAsset, 2.45f, 0.08f),
            (KlamathCanyonCatalog.TreeCAsset, 2.55f, 0.08f),
        };
        string[] bushPalette = { ArroyoBridgeDir + "BridgeGreenBush01.glb", ArroyoBridgeDir + "BridgeGreenBush02.glb" };
        string barrelCactusPath = ArroyoBridgeDir + "BridgeBarrelCactus.glb";

        // Collect existing map structures, NPCs, campfires, trees & cacti so extra forest props NEVER overlap them!
        var occupiedProps = new List<(GroundPoint Pos, float MinDist)>();
        foreach (var (yc, rad, _) in yurtCenters)
            occupiedProps.Add((yc, rad + 1.95f));
        // Protect east clothesline anchor trees (98.80, 95.38) and (98.80, 102.38) & rope span between them
        if (_layout != null)
        {
            occupiedProps.Add((new GroundPoint(98.80 - _layout.Origin.X, 98.88 - _layout.Origin.Z), 3.6f));
            foreach (PreviewObject o in _layout.Objects)
            {
                if (o.Hidden) continue;
                if (o.Kind == PreviewKind.Critter) occupiedProps.Add((o.Position, 2.3f));
                else if (o.Source.Header.Pid == 33555044) occupiedProps.Add((o.Position, 3.4f));
                else if (o.Kind == PreviewKind.Scenery)
                {
                    int pid = o.Source.Header.Pid;
                    if (pid is 33555377 or 33555378 or 33555379 or 33554748 or 33554749 or 33554750 or 33554751 or 33554752 or 33554753 or 33554498 or 33554496 or 33554497)
                        occupiedProps.Add((o.Position, 1.85f));
                }
            }
        }

        bool IsSpotClearForTree(double sx, double sy, bool checkExitZone = true)
        {
            if (_layout == null) return true;
            GroundPoint abs = MapScrollBounds.FromOriginalScreen(sx, sy);
            GroundPoint loc = abs - _layout.Origin;
            foreach (var (pos, minD) in occupiedProps)
            {
                double dx = loc.X - pos.X, dz = loc.Z - pos.Z;
                if (dx * dx + dz * dz < minD * minD) return false;
            }
            if (checkExitZone && _exitZoneMap != null)
            {
                int? hex = FalloutGrid.HexAt(abs);
                if (hex.HasValue && _exitZoneMap.ContainsHex(hex.Value)) return false;
            }
            return true;
        }

        void PlaceGroveTree(double sx, double sy, int seed, float sizeMult = 1.0f, bool checkClear = false, bool allowCactus = false)
        {
            if (checkClear && !IsSpotClearForTree(sx, sy)) return;
            if (_layout != null)
                occupiedProps.Add((MapScrollBounds.FromOriginalScreen(sx, sy) - _layout.Origin, 1.55f));

            var t = treePalette[(int)(ArroyoHash(seed, 19) % (uint)treePalette.Length)];
            float scaleVar = (0.86f + HashFloat(seed, 31) * 0.34f) * sizeMult;
            float yaw = HashFloat(seed, 47) * Mathf.Tau;
            queueProp(t.Path, localFromScreen(sx, sy, 0f), t.BaseWidth * scaleVar, yaw, t.SinkY, 1.0f, 0f, 0f);

            // Companion toasted golden-straw bunchgrass clump at tree foot (natural clump scale!)
            for (int g = 0; g < 2; g++)
            {
                if (g == 1 && (seed % 3) != 0) continue;
                float ga = HashFloat(seed + g * 17, 61) * Mathf.Tau;
                double gx = sx + MathF.Cos(ga) * (16f + g * 14f);
                double gy = sy + MathF.Sin(ga) * (11f + g * 9f);
                if (gy < ArroyoBridgeCanyon.NorthRimScreenY(gx) - 8.0 || gy > ArroyoBridgeCanyon.SouthRimScreenY(gx) + 12.0)
                {
                    queueGrass(localFromScreen(gx, gy, 0f),
                        0.82f + HashFloat(seed + g * 9, 71) * 0.34f,
                        0.86f + HashFloat(seed + g * 13, 73) * 0.32f,
                        ga, seed + g, 0.02f);
                }
            }
            if ((seed % 3) == 0)
            {
                float ba = HashFloat(seed, 79) * Mathf.Tau;
                queueProp(bushPalette[seed & 1], localFromScreen(sx - MathF.Cos(ba) * 24f, sy + 10f, 0f),
                    1.38f + HashFloat(seed, 83) * 0.35f, yaw + 1.1f, 0.04f, 1.0f, 0f, 0f);
            }
            else if (allowCactus && (seed % 4) == 0)
            {
                float ca = HashFloat(seed, 89) * Mathf.Tau;
                double cx = sx + MathF.Cos(ca) * 26.0;
                double cy = sy + MathF.Sin(ca) * 16.0;
                if (IsSpotClearForTree(cx, cy))
                {
                    queueProp(barrelCactusPath, localFromScreen(cx, cy, 0f), 1.12f + HashFloat(seed, 97) * 0.24f, yaw, 0.05f, 1.04f, 0f, 0f);
                    queueGrass(localFromScreen(cx + 12.0, cy + 5.0, 0f), 0.85f, 0.88f, yaw, seed + 3, 0.02f);
                }
            }
        }

        // 1) Northern Woodland Horizon (sy = -155 .. 65 across full top width sx = 3040 .. 5080)
        int idx = 100;
        for (double sy = -155.0; sy <= 65.0; sy += 48.0)
        {
            for (double sx = 3040.0; sx <= 5080.0; sx += 70.0)
            {
                idx++;
                double jx = (HashFloat(idx, 13) - 0.5f) * 40.0;
                double jy = (HashFloat(idx, 29) - 0.5f) * 24.0;
                double px = sx + jx, py = sy + jy;
                // Keep a natural sunlit trail opening in the center arrival lane (sx 3955..4175, sy > -30)
                if (py > -30.0 && px >= 3955.0 && px <= 4175.0) continue;
                PlaceGroveTree(px, py, idx, 1.06f, checkClear: false);
            }
        }

        // 2) Dense INNER WEST & EAST Forest Flanks hugging BOTH yurts all the way down to the North canyon rim!
        // Directly mirrors original FO2 arbridge.map (User Reference Image) where rich slender trees, green bushes,
        // round barrel cacti & golden grass beds frame both sides of the two tents right down to the gorge edge!
        // 2a) Inner West Flank (sx = 3425 .. 3745, sy = 95 .. NorthRim - 26)
        for (double sy = 95.0; sy <= 665.0; sy += 56.0)
        {
            for (double sx = 3430.0; sx <= 3735.0; sx += 64.0)
            {
                idx++;
                double px = sx + (HashFloat(idx, 17) - 0.5f) * 34.0;
                double py = sy + (HashFloat(idx, 31) - 0.5f) * 28.0;
                if (py >= ArroyoBridgeCanyon.NorthRimScreenY(px) - 26.0) continue;
                // Leave a natural footpath clearing right beside Mynoc (sx > 3680 && sy > 515)
                if (px > 3680.0 && py > 515.0) continue;
                PlaceGroveTree(px, py, idx, 0.98f, checkClear: true, allowCactus: true);
            }
        }
        // 2b) Inner East Flank (sx = 4350 .. 4660, sy = 90 .. NorthRim - 24)
        for (double sy = 90.0; sy <= 585.0; sy += 54.0)
        {
            for (double sx = 4355.0; sx <= 4655.0; sx += 64.0)
            {
                idx++;
                double px = sx + (HashFloat(idx, 23) - 0.5f) * 34.0;
                double py = sy + (HashFloat(idx, 37) - 0.5f) * 26.0;
                if (py >= ArroyoBridgeCanyon.NorthRimScreenY(px) - 24.0) continue;
                PlaceGroveTree(px, py, idx, 1.00f, checkClear: true, allowCactus: true);
            }
        }

        // 2c) Upper-North Inner Fringe behind both tents flanking the arrival path (sy = 80 .. 275)
        (double Sx, double Sy, float Scale)[] upperFlankTrees =
        {
            // NW behind & left of the SW tent
            (3765, 118, 0.98f), (3825, 102, 0.96f), (3885, 114, 0.92f), (3915, 84, 0.90f),
            (3790, 178, 0.95f), (3860, 198, 0.88f), (3755, 232, 0.94f),
            // NE behind & right of the NE tent
            (4255, 84, 0.92f), (4325, 102, 0.98f), (4305, 152, 0.94f), (4345, 192, 0.96f),
            (4360, 260, 0.92f),
        };
        for (int i = 0; i < upperFlankTrees.Length; i++)
        {
            var u = upperFlankTrees[i];
            PlaceGroveTree(u.Sx, u.Sy, 500 + i * 7, u.Scale, checkClear: true);
        }

        // 2d) Iconic prominent round ribbed barrel cacti framing the East & West forest edges (exact spots in FO2 arbridge.map!)
        (double Sx, double Sy, float Width)[] heroFlankCacti =
        {
            (4515, 410, 1.24f), // Prominent East-grove barrel cactus beside NE tent/clothesline (exact FO2 ref spot!)
            (3635, 485, 1.18f), // Prominent West-grove barrel cactus down-left of SW tent!
            (4415, 295, 1.12f), // Upper-East grove barrel cactus beside NE tent!
        };
        for (int i = 0; i < heroFlankCacti.Length; i++)
        {
            var hc = heroFlankCacti[i];
            if (IsSpotClearForTree(hc.Sx, hc.Sy))
            {
                queueProp(barrelCactusPath, localFromScreen(hc.Sx, hc.Sy, 0f), hc.Width, i * 1.7f, 0.05f, 1.05f, 0f, 0f);
                queueGrass(localFromScreen(hc.Sx + 14.0, hc.Sy + 6.0, 0f), 0.84f, 0.88f, i * 1.3f, 820 + i, 0.02f);
                queueGrass(localFromScreen(hc.Sx - 14.0, hc.Sy - 4.0, 0f), 0.78f, 0.84f, i * 2.1f, 821 + i, 0.02f);
            }
        }

        // 2e) Additional golden-ochre bunchgrass clumps across the North edge & West/East grove clearings (matching FO2!)
        for (double sx = 3440.0; sx <= 4680.0; sx += 46.0)
        {
            int seed = (int)sx + 2203;
            double gy = 105.0 + HashFloat(seed, 19) * 52.0;
            if (sx >= 3985.0 && sx <= 4145.0) continue; // keep center arrival dirt lane clear
            if (IsSpotClearForTree(sx, gy, checkExitZone: false))
                queueGrass(localFromScreen(sx, gy, 0f), 0.84f + HashFloat(seed, 31) * 0.30f, 0.88f, HashFloat(seed, 43) * Mathf.Tau, seed, 0.02f);
        }
        // Scatter golden grass clumps between the SW tent edge & West forest / East forest & NE tent edge
        for (double sy = 260.0; sy <= 620.0; sy += 58.0)
        {
            int sW = (int)sy + 3109;
            double wx = 3685.0 + (HashFloat(sW, 13) - 0.5f) * 85.0;
            if (sy < ArroyoBridgeCanyon.NorthRimScreenY(wx) - 24.0 && IsSpotClearForTree(wx, sy, checkExitZone: false))
                queueGrass(localFromScreen(wx, sy, 0f), 0.86f + HashFloat(sW, 29) * 0.28f, 0.88f, HashFloat(sW, 41) * Mathf.Tau, sW, 0.02f);

            int sE = (int)sy + 4127;
            double ex = 4395.0 + (HashFloat(sE, 17) - 0.5f) * 85.0;
            if (sy < ArroyoBridgeCanyon.NorthRimScreenY(ex) - 24.0 && IsSpotClearForTree(ex, sy, checkExitZone: false))
                queueGrass(localFromScreen(ex, sy, 0f), 0.86f + HashFloat(sE, 31) * 0.28f, 0.88f, HashFloat(sE, 47) * Mathf.Tau, sE, 0.02f);
        }

        // 3) Outer West & East Forest Extensions (sx = 3040..3440 and sx = 4655..5070, sy = 75..645)
        // Ensures widescreen 16:9 / max zoom-out framing never reveals bald desert edges beside original scroll bounds!
        for (double sy = 75.0; sy <= 635.0; sy += 66.0)
        {
            for (double sx = 3060.0; sx <= 3420.0; sx += 84.0)
            {
                idx++;
                double px = sx + (HashFloat(idx, 17) - 0.5f) * 42.0;
                double py = sy + (HashFloat(idx, 37) - 0.5f) * 34.0;
                if (py >= ArroyoBridgeCanyon.NorthRimScreenY(px) - 24.0) continue;
                PlaceGroveTree(px, py, idx, 1.02f, checkClear: false, allowCactus: true);
            }
            for (double sx = 4660.0; sx <= 5040.0; sx += 84.0)
            {
                idx++;
                double px = sx + (HashFloat(idx, 23) - 0.5f) * 42.0;
                double py = sy + (HashFloat(idx, 41) - 0.5f) * 34.0;
                if (py >= ArroyoBridgeCanyon.NorthRimScreenY(px) - 24.0) continue;
                PlaceGroveTree(px, py, idx, 1.02f, checkClear: false, allowCactus: true);
            }
        }

        // 4) South Plateau Natural Desert Flanks (sparse scrub trees, barrel cacti & golden grass framing South rim!)
        // Keeps the central south road & World Map exit corridor (sx 3920..4430) 100% open & readable!
        (double Sx, double SyOff, bool CactusOnly)[] southAccentSpots =
        {
            (3545, 58, false), (3660, 92, true), (3765, 52, false), (3840, 128, true),
            (4480, 56, false), (4570, 96, true), (4655, 62, false), (4525, 145, true),
        };
        for (int i = 0; i < southAccentSpots.Length; i++)
        {
            var sp = southAccentSpots[i];
            double py = ArroyoBridgeCanyon.SouthRimScreenY(sp.Sx) + sp.SyOff;
            if (!IsSpotClearForTree(sp.Sx, py)) continue;
            if (sp.CactusOnly)
            {
                queueProp(barrelCactusPath, localFromScreen(sp.Sx, py, 0f), 1.02f + (i % 2) * 0.14f, i * 1.4f, 0.05f, 1.02f, 0f, 0f);
                queueGrass(localFromScreen(sp.Sx + 14.0, py + 6.0, 0f), 1.12f, 0.98f, i * 1.9f, 900 + i, 0.02f);
                queueGrass(localFromScreen(sp.Sx - 12.0, py - 4.0, 0f), 0.98f, 0.92f, i * 2.5f, 901 + i, 0.02f);
            }
            else
            {
                PlaceGroveTree(sp.Sx, py, 950 + i * 11, 0.94f, checkClear: true, allowCactus: false);
            }
        }
    }

    private MeshInstance3D BuildSculptedBridgeCanyonMesh(ResourceScope resources)
    {
        GroundPoint origin = _layout!.Origin;
        if (_cachedBridgeCanyonMesh is { } cached
            && cached.Origin == origin
            && cached.V2 == _arroyoTerrainUsingV2
            && IsInstanceValid(cached.Mesh)
            && IsInstanceValid(cached.Material))
        {
            return new MeshInstance3D
            {
                Name = "ArroyoBridgeCanyonMesh",
                Mesh = cached.Mesh,
                MaterialOverride = cached.Material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            };
        }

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
                //   R = on plateau apron (wy > -0.35): exact ArroyoShadedTerrain veg_soil match (zero rim seam!);
                //       inside canyon (wy < -0.35): back-crease AO where flat shelf top meets upper petroglyph wall
                //   G = cool slate alcove behind bridge
                //   B = canyon depth AO (with extra darkness inside East vertical slot chimney sx≈4520)
                //   A = deep overhanging undercut shadow directly beneath each protruding shelf front lip!
                float rChan;
                if (wy > -0.35f)
                {
                    if (u <= 0.5)
                    {
                        float rimN = Math.Clamp((float)((sy - (ny - 62.0)) / 52.0), 0f, 1f);
                        float bridgeEntryGap = 1f - Math.Clamp((float)((sx - 3832.0) / 18.0), 0f, 1f) * (1f - Math.Clamp((float)((sx - 3910.0) / 18.0), 0f, 1f));
                        float westWood = 1f - Math.Clamp((float)((sx - 3690.0) / 115.0), 0f, 1f);
                        float eastWood = Math.Clamp((float)((sx - 4315.0) / 115.0), 0f, 1f);
                        rChan = MathF.Max(rimN * bridgeEntryGap * 0.94f, MathF.Max(westWood, eastWood) * 0.92f);
                    }
                    else
                    {
                        float rimS = 1f - Math.Clamp((float)((sy - (syRim + 12.0)) / 62.0), 0f, 1f);
                        float southGap = 1f - Math.Clamp((float)((sx - 4225.0) / 22.0), 0f, 1f) * (1f - Math.Clamp((float)((sx - 4320.0) / 22.0), 0f, 1f));
                        rChan = rimS * southGap * 0.92f;
                    }
                }
                else
                {
                    rChan = (float)(ledgeW
                        * Math.Clamp((dn - (startDn - 3.0)) / 4.0, 0.0, 1.0)
                        * (1.0 - Math.Clamp((dn - (startDn + 3.0)) / 10.0, 0.0, 1.0)));
                }
                float underShelfShadow = (float)(ledgeW
                    * Math.Clamp((dn - (lipDn - 1.0)) / 4.5, 0.0, 1.0)
                    * (1.0 - Math.Clamp((dn - (lipDn + 14.0)) / 16.0, 0.0, 1.0)));
                float alcoveG = coolAlcove * (wy < -0.35f && wy > -9.2f ? 1f : 0.25f);
                float depthAo = Math.Clamp(1.0f - MathF.Max(0f, -wy - 1.0f) / 14.5f, 0.16f, 1.0f);
                float slotDark = MathF.Exp(-MathF.Pow((float)(sx - 4520.0) / 22.0f, 2f)) * (wy < -1.0f ? 0.62f : 0f);
                depthAo = MathF.Max(0.14f, depthAo - slotDark);
                colsArr[idx] = new Color(rChan, alcoveG, depthAo, underShelfShadow);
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

        var mesh = _resources.Own(new ArrayMesh());
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

        var mat = _resources.Own(new ShaderMaterial { Shader = _arroyoBridgeCanyonShader });
        mat.SetShaderParameter("albedo_layers", _arroyoTerrainAlbedoArray!);
        mat.SetShaderParameter("normal_layers", _arroyoTerrainNormalArray!);
        mat.SetShaderParameter("orm_layers", _arroyoTerrainOrmArray!);
        BindKlamathStreetPbr(mat, "rubble", "KlaStreet_FO4Rubble");
        mat.SetShaderParameter("v2_palette", _arroyoTerrainUsingV2 ? 1.0f : 0.0f);
        mat.SetShaderParameter("world_uv_scale", _arroyoTerrainUsingV2 ? 0.22f : 0.25f);
        mat.SetShaderParameter("normal_strength", _arroyoTerrainUsingV2 ? 1.18f : 1.05f);
        if (_arroyoBridgePetroTex != null)
            mat.SetShaderParameter("petroglyph_atlas", _arroyoBridgePetroTex);

        _cachedBridgeCanyonMesh = (origin, _arroyoTerrainUsingV2, mesh, mat);

        return new MeshInstance3D
        {
            Name = "ArroyoBridgeCanyonMesh",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On
        };
    }
}
