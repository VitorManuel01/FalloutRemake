using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Next-gen shaded continuous 3D PBR terrain for Arroyo exterior maps (<c>arvillag.map</c> Map 4,
/// <c>arbridge.map</c> Map 5, <c>argarden.map</c> Map 35) built from <see cref="ArroyoTerrainPlan"/> + 5 seamless
/// 1024px FO4/NukaWorld/Zion PBR+Height texture layers packed into <see cref="Texture2DArray"/>s.
/// Features height-based biome blending, triplanar cliff strata projection on steep canyon walls, hand-hoed garden
/// soil furrows, landmark contact-AO &amp; campfire scorch vertex shading, and a seamless outer desert/canyon rim skirt
/// eliminating sawtooth map edges. Cleanly yields to <c>[O]</c> original floor tiles and <c>[P]</c> provisional mode.
/// </summary>
public partial class TemplePreview
{
    private const string ArroyoTerrainV2Dir = "res://Assets/Arroyo/Overhaul/TerrainV2/";
    private static readonly string[] ArroyoTerrainV2Stems =
    {
        "ArroyoV2_Desert",
        "ArroyoV2_Path",
        "ArroyoV2_Garden",
        "ArroyoV2_Rocky",
        "ArroyoV2_Chasm"
    };

    private const string ArroyoTerrainOverhaulDir = "res://Assets/Arroyo/Overhaul/Terrain/";
    private static readonly string[] ArroyoTerrainOverhaulStems =
    {
        "ArroyoPbr_Desert",
        "ArroyoPbr_Path",
        "ArroyoPbr_Garden",
        "ArroyoPbr_Rocky",
        "ArroyoPbr_Chasm"
    };

    private const string ArroyoTerrainFallbackDir = "res://Assets/Arroyo/Terrain/";
    private static readonly string[] ArroyoTerrainFallbackStems =
    {
        "ArroyoTerrain_Desert",
        "ArroyoTerrain_Path",
        "ArroyoTerrain_Garden",
        "ArroyoTerrain_Rocky",
        "ArroyoTerrain_Chasm"
    };

    private const string ArroyoTerrainShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D splat_map : filter_linear, repeat_disable;
uniform sampler2DArray albedo_layers : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray normal_layers : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray orm_layers : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_orm : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float world_uv_scale = 0.25;
uniform float normal_strength = 1.05;
uniform float v2_palette = 0.0;
uniform sampler2D authored_splat_map : filter_linear, repeat_disable;
uniform vec4 authored_splat_bounds = vec4(-50.0, -50.0, 50.0, 50.0);
uniform float use_authored_splat = 0.0;

varying vec3 v_world_pos;
varying vec3 v_world_normal;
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
    float a = hash21(i);
    float b = hash21(i + vec2(1.0, 0.0));
    float c = hash21(i + vec2(0.0, 1.0));
    float d = hash21(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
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

// Domain-warped jagged cellular gravel/clod field returning (clod_ridge 0..1, dark_crevice 0..1, normal_dx, normal_dz)
// for authentic Fallout 2 churned gravelly desert soil (terra mexida e com vida) with ZERO polka-dot artifacts!
vec4 desert_pebble_field(vec2 p) {
    // Organic domain warp turns circular cells into jagged fractured dry clods & irregular desert gravel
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

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    v_vert_col = COLOR;
}

void fragment() {
    // Multi-scale organic edge perturbation breaks up Fallout 2's square tile boundaries naturally.
    float edge_n1 = value_noise(v_world_pos.xz * 0.42) - 0.5;
    float edge_n2 = value_noise(v_world_pos.xz * 1.18 + 17.3) - 0.5;
    vec2 jitter_uv = UV + vec2(edge_n1, edge_n2) * 0.0052;
    vec4 splat = texture(splat_map, clamp(jitter_uv, vec2(0.001), vec2(0.999)));

    // Steep canyon slopes & deep chasm floor automatically transition into stratified canyon rock.
    float slope_rock = smoothstep(0.91, 0.52, v_world_normal.y);
    float depth_chasm = smoothstep(-0.22, -3.0, v_world_pos.y);
    float raw_chasm = clamp(max(splat.a, max(slope_rock * 0.92, depth_chasm)), 0.0, 1.0);
    float rem = max(0.0, 1.0 - raw_chasm);

    float raw_path = splat.r * rem;
    float raw_garden = splat.g * rem;
    float raw_rocky = splat.b * rem;
    float sum_rgb = raw_path + raw_garden + raw_rocky;
    if (sum_rgb > rem && sum_rgb > 0.0001) {
        float norm_f = rem / sum_rgb;
        raw_path *= norm_f;
        raw_garden *= norm_f;
        raw_rocky *= norm_f;
    }
    float raw_desert = max(0.0, rem - (raw_path + raw_garden + raw_rocky));

    if (use_authored_splat > 0.5) {
        vec2 sp_span = max(authored_splat_bounds.zw - authored_splat_bounds.xy, vec2(0.001));
        vec2 sp_uv = (v_world_pos.xz - authored_splat_bounds.xy) / sp_span;
        if (sp_uv.x >= 0.0 && sp_uv.x <= 1.0 && sp_uv.y >= 0.0 && sp_uv.y <= 1.0) {
            vec4 asp = texture(authored_splat_map, sp_uv);
            float amask = clamp(asp.a, 0.0, 1.0);
            if (amask > 0.002) {
                float ap = clamp(asp.r, 0.0, 1.0) * rem;
                float ag = clamp(asp.g, 0.0, 1.0) * rem;
                float ar = clamp(asp.b, 0.0, 1.0) * rem;
                float asum = ap + ag + ar;
                if (asum > rem && asum > 0.0001) {
                    float anf = rem / asum;
                    ap *= anf; ag *= anf; ar *= anf;
                }
                float ad = max(0.0, rem - (ap + ag + ar));
                raw_path = mix(raw_path, ap, amask);
                raw_garden = mix(raw_garden, ag, amask);
                raw_rocky = mix(raw_rocky, ar, amask);
                raw_desert = mix(raw_desert, ad, amask);
            }
        }
    }

    vec2 uv = v_world_pos.xz * world_uv_scale;
    // Secondary rotated macro UV eliminates distant tiling repetition completely.
    vec2 uv_macro = mat2(vec2(0.866, -0.5), vec2(0.5, 0.866)) * (v_world_pos.xz * 0.082);

    vec3 a0 = mix(texture(albedo_layers, vec3(uv, 0.0)).rgb, texture(albedo_layers, vec3(uv_macro, 0.0)).rgb, 0.34);
    vec3 a1 = mix(texture(albedo_layers, vec3(uv * 1.08, 1.0)).rgb, texture(albedo_layers, vec3(uv_macro * 1.1, 1.0)).rgb, 0.22);
    vec3 a2 = texture(albedo_layers, vec3(uv * 1.15, 2.0)).rgb;
    vec3 a3 = mix(texture(albedo_layers, vec3(uv * 0.92, 3.0)).rgb, texture(albedo_layers, vec3(uv_macro, 3.0)).rgb, 0.25);
    // Use triplanar sampling on steep chasm walls so sandstone strata wrap horizontally with zero UV stretch!
    vec3 a4_flat = texture(albedo_layers, vec3(uv * 0.78, 4.0)).rgb;
    vec3 a4 = slope_rock > 0.001
        ? mix(a4_flat, sample_triplanar_albedo(v_world_pos, v_world_normal, 4.0, 0.20), clamp(slope_rock * 1.15, 0.0, 1.0))
        : a4_flat;

    // Authentic Fallout 2 Oregon wasteland earth color grading calibrated to Klamath Canyon's rich dusty umber-brown palette
    // (eliminating the overly bright/yellow cast while preserving trails, garden furrows & rocky canyon contrast!).
    vec3 g0 = mix(vec3(0.76, 0.66, 0.56), vec3(0.48, 0.42, 0.36), v2_palette);
    vec3 g1 = mix(vec3(0.84, 0.72, 0.60), vec3(0.54, 0.46, 0.37), v2_palette);
    vec3 g2 = mix(vec3(0.46, 0.37, 0.29), vec3(0.42, 0.36, 0.30), v2_palette);
    vec3 g3 = mix(vec3(0.68, 0.59, 0.50), vec3(0.46, 0.40, 0.33), v2_palette);
    if (v2_palette > 0.5) {
        float l0 = dot(a0, vec3(0.2126, 0.7152, 0.0722));
        float l1 = dot(a1, vec3(0.2126, 0.7152, 0.0722));
        float l2 = dot(a2, vec3(0.2126, 0.7152, 0.0722));
        float l3 = dot(a3, vec3(0.2126, 0.7152, 0.0722));
        a0 = mix(vec3(l0), a0, 0.54);
        a1 = mix(vec3(l1), a1, 0.55);
        a2 = mix(vec3(l2), a2, 0.58);
        a3 = mix(vec3(l3), a3, 0.50);
    }
    a0 *= g0;
    a1 *= g1;
    a2 *= g2;
    a3 *= g3;
    float a4_luma = dot(a4, vec3(0.2126, 0.7152, 0.0722));
    a4 = mix(mix(vec3(a4_luma), a4, 0.38) * vec3(0.54, 0.45, 0.37), mix(vec3(a4_luma), a4, 0.42) * vec3(0.46, 0.40, 0.34), v2_palette);

    vec3 orm0 = texture(orm_layers, vec3(uv, 0.0)).rgb;
    vec3 orm1 = texture(orm_layers, vec3(uv * 1.08, 1.0)).rgb;
    vec3 orm2 = texture(orm_layers, vec3(uv * 1.15, 2.0)).rgb;
    vec3 orm3 = texture(orm_layers, vec3(uv * 0.92, 3.0)).rgb;
    vec3 orm4 = texture(orm_layers, vec3(uv * 0.78, 4.0)).rgb;

    // Height-based splat blending using baked micro-height in ORM.B -> crisp interlocking pebbles, rocks & soil edges!
    const float h_depth = 0.20;
    float h0 = orm0.b + raw_desert;
    float h1 = orm1.b + raw_path;
    float h2 = orm2.b + raw_garden;
    float h3 = orm3.b + raw_rocky;
    float h4 = orm4.b + raw_chasm;
    float h_max = max(max(max(h0, h1), max(h2, h3)), h4) - h_depth;
    float w0 = max(h0 - h_max, 0.0) * step(0.001, raw_desert);
    float w1 = max(h1 - h_max, 0.0) * step(0.001, raw_path);
    float w2 = max(h2 - h_max, 0.0) * step(0.001, raw_garden);
    float w3 = max(h3 - h_max, 0.0) * step(0.001, raw_rocky);
    float w4 = max(h4 - h_max, 0.0) * step(0.001, raw_chasm);
    float w_sum = max(0.0001, w0 + w1 + w2 + w3 + w4);
    w0 /= w_sum; w1 /= w_sum; w2 /= w_sum; w3 /= w_sum; w4 /= w_sum;

    vec3 albedo = a0 * w0 + a1 * w1 + a2 * w2 + a3 * w3 + a4 * w4;

    // Living disturbed Oregon canyon woodland & vegetation soil under trees, grass, cacti, bushes, rocks & canyon rims:
    // matches Klamath Canyon's gravelly FO4 rubble + dark pebble-flecked umber earth contrasting cleanly against open paths!
    float veg_soil = clamp(v_vert_col.a, 0.0, 1.0);
    float veg_n = fbm2(v_world_pos.xz * 0.52 + vec2(4.7, -3.2));
    float veg_pebble_h = orm3.b;
    float veg_blend = clamp(smoothstep(0.10, 0.62, veg_soil + (veg_n - 0.5) * 0.42 + (veg_pebble_h - 0.5) * 0.24), 0.0, 1.0);
    veg_blend *= (1.0 - w4) * (1.0 - w2 * 0.72);
    float soil_crevice = 0.0;
    vec2 peb_norm_off = vec2(0.0);
    vec3 rub_norm_sample = vec3(0.0, 0.0, 1.0);
    float rub_ao_sample = 1.0;
    if (veg_blend > 0.001 || w3 > 0.001) {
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

        if (w3 > 0.001) {
            float micro_peb = value_noise(v_world_pos.xz * 7.8) * 0.6 + value_noise(v_world_pos.xz * 16.4 + 3.1) * 0.4;
            float peb_contrast = mix(0.76, 1.24, smoothstep(0.26, 0.74, micro_peb));
            vec3 gravel_rocky = mix(a3, warm_rub, 0.58) * peb_contrast;
            albedo = mix(albedo, gravel_rocky, w3 * 0.82);
        }

        if (veg_blend > 0.001) {
            float veg_clod = fbm2(v_world_pos.xz * 2.35 + vec2(-2.1, 8.4));
            vec4 peb_coarse = desert_pebble_field(v_world_pos.xz * 3.40 + vec2(1.7, -4.3));
            vec4 peb_fine = desert_pebble_field(v_world_pos.xz * 7.80 + vec2(-6.1, 2.9));
            float clod_top = clamp(peb_coarse.x * 0.62 + peb_fine.x * 0.48, 0.0, 1.0);
            soil_crevice = clamp(peb_coarse.y * 0.64 + peb_fine.y * 0.48, 0.0, 1.0);
            peb_norm_off = peb_coarse.zw * 0.65 + peb_fine.zw * 0.35;
            vec3 churned_earth = mix(mix(a3, warm_rub, 0.56) * vec3(0.84, 0.80, 0.75), a2 * vec3(0.78, 0.74, 0.69), 0.34);
            churned_earth *= mix(0.78, 1.08, veg_clod);
            vec3 clod_stone = mix(warm_rub * vec3(0.94, 0.90, 0.85), a0 * vec3(0.98, 0.94, 0.89), 0.38);
            vec3 veg_earth_col = mix(churned_earth, clod_stone, clod_top * 0.46);
            veg_earth_col *= mix(1.0, 0.54, soil_crevice * 0.72);
            albedo = mix(albedo, veg_earth_col, veg_blend * 0.88);
        }
    }

    // Hand-hoed agricultural furrow shading in Hakunin's Garden beds (w2):
    float furrow_phase = v_world_pos.x * 4.6 + value_noise(v_world_pos.xz * 0.8) * 1.1;
    float furrow = sin(furrow_phase);
    albedo *= mix(1.0, 0.86 + 0.18 * (furrow * 0.5 + 0.5), w2 * 0.78);

    // Multi-octave Klamath Canyon natural earth tone variation (neutral macro depth + subtle micro pebble grit — ZERO yellow cast!).
    float macro_f = fbm2(v_world_pos.xz * 0.085);
    float fine_f = value_noise(v_world_pos.xz * 0.42 + 3.1);
    float grit_n = value_noise(v_world_pos.xz * 7.8) * 0.6 + value_noise(v_world_pos.xz * 16.4 + 3.1) * 0.4;
    float macro_tone = mix(0.85, 1.14, macro_f) * mix(0.95, 1.05, fine_f) * (1.0 + (grit_n - 0.5) * 0.12);

    // Vertex-baked grounding signals: R=Contact AO around structures, G=Brahmin corral trampled mud, B=Campfire soot/ash, A=Living vegetation soil
    float contact_ao = clamp(v_vert_col.r, 0.45, 1.0);
    float corral_mud = clamp(v_vert_col.g, 0.0, 1.0);
    float ash_scorch = clamp(v_vert_col.b, 0.0, 1.0);
    float chasm_ao = mix(1.0, 0.28, smoothstep(-0.35, -5.4, v_world_pos.y));

    albedo *= macro_tone * chasm_ao;
    // Blend Brahmin corral trampled dark earth
    albedo = mix(albedo, albedo * vec3(0.66, 0.59, 0.51), corral_mud * 0.70);
    // Blend charred campfire ash & soot ring
    albedo = mix(albedo, vec3(0.055, 0.048, 0.042), ash_scorch * 0.80);
    // Apply soft structure footprint grounding AO
    albedo *= mix(1.0, contact_ao, 0.65);
    // Atmospheric dusty canyon mist pooling naturally inside Map 5's deep gorge (world-Y based, crisp on playable surface!)
    float gorge_mist = smoothstep(-1.4, -6.2, v_world_pos.y);
    albedo = mix(albedo, vec3(0.18, 0.14, 0.11), gorge_mist * 0.58);

    vec3 n0 = texture(normal_layers, vec3(uv, 0.0)).rgb;
    vec3 n1 = texture(normal_layers, vec3(uv * 1.08, 1.0)).rgb;
    vec3 n2 = texture(normal_layers, vec3(uv * 1.15, 2.0)).rgb;
    vec3 n3 = texture(normal_layers, vec3(uv * 0.92, 3.0)).rgb;
    vec3 n4 = texture(normal_layers, vec3(uv * 0.78, 4.0)).rgb;
    vec3 norm_t = (n0 * w0 + n1 * w1 + n2 * w2 + n3 * w3 + n4 * w4) * 2.0 - 1.0;
    if (veg_blend > 0.001 || w3 > 0.001) {
        vec3 n3_det = texture(normal_layers, vec3(uv * 2.15 + vec2(0.37, 0.19), 3.0)).rgb;
        vec3 veg_norm = mix(((n3 * 0.50 + n3_det * 0.50) * 2.0 - 1.0) * vec3(1.45, 1.45, 1.0), rub_norm_sample, 0.52);
        veg_norm.xy += peb_norm_off * 0.85;
        veg_norm = normalize(veg_norm);
        norm_t = mix(norm_t, veg_norm, max(veg_blend * 0.86, w3 * 0.65));
    }
    // Add subtle furrow ridge tilt into garden soil normals
    norm_t.x += cos(furrow_phase) * 0.28 * w2;
    norm_t = normalize(norm_t);

    vec3 orm = orm0 * w0 + orm1 * w1 + orm2 * w2 + orm3 * w3 + orm4 * w4;

    ALBEDO = albedo;
    NORMAL_MAP = norm_t * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = normal_strength * mix(1.0, 1.48, max(veg_blend, w3 * 0.6));
    AO = clamp(mix(orm.r, orm.r * rub_ao_sample, max(veg_blend, w3) * 0.55) * chasm_ao * contact_ao * mix(1.0, 0.76 + 0.24 * (1.0 - soil_crevice), veg_blend), 0.22, 1.0);
    AO_LIGHT_AFFECT = 0.64;
    ROUGHNESS = clamp(mix(orm.g * 0.90 + 0.14, 0.96, max(ash_scorch * 0.6, veg_blend * 0.45)) - corral_mud * 0.05, 0.82, 0.98);
    SPECULAR = 0.09;
    METALLIC = 0.0;
}
";

    private sealed record CachedArroyoTerrain(
        ArroyoTerrainPlan Plan,
        ArrayMesh MainMesh,
        ArrayMesh? SkirtMesh,
        ShaderMaterial Material);

    private Shader? _arroyoTerrainShader;
    private Texture2DArray? _arroyoTerrainAlbedoArray;
    private Texture2DArray? _arroyoTerrainNormalArray;
    private Texture2DArray? _arroyoTerrainOrmArray;
    private string? _arroyoTerrainLayerDir;
    private string[] _arroyoTerrainLayerStems = Array.Empty<string>();
    private int _arroyoTerrainLayerSize;
    private bool _arroyoTerrainTexturesTried;
    private bool _arroyoTerrainUsingV2;
    private MeshInstance3D? _arroyoTerrain;
    private ArroyoTerrainPlan? _arroyoTerrainPlan;
    private readonly Dictionary<(int MapId, string Sha256, int Elevation, bool V2), CachedArroyoTerrain> _cachedArroyoTerrains = new();

    private bool EnsureArroyoTerrainTextures()
    {
        if (_arroyoTerrainTexturesTried)
            return _arroyoTerrainAlbedoArray != null && _arroyoTerrainNormalArray != null && _arroyoTerrainOrmArray != null;
        _arroyoTerrainTexturesTried = true;

        // Prefer Vault 13 4K->1024px California desert PBR+Height layers (TerrainV2), falling back to Overhaul/Terrain.
        bool hasV2 = ResourceLoader.Exists(ArroyoTerrainV2Dir + ArroyoTerrainV2Stems[0] + "_albedo.png");
        bool hasOverhaul = !hasV2 && ResourceLoader.Exists(ArroyoTerrainOverhaulDir + ArroyoTerrainOverhaulStems[0] + "_albedo.png");
        _arroyoTerrainUsingV2 = hasV2;
        string dir = hasV2 ? ArroyoTerrainV2Dir : hasOverhaul ? ArroyoTerrainOverhaulDir : ArroyoTerrainFallbackDir;
        string[] stems = hasV2 ? ArroyoTerrainV2Stems : hasOverhaul ? ArroyoTerrainOverhaulStems : ArroyoTerrainFallbackStems;
        int targetSize = (hasV2 || hasOverhaul) ? 1024 : 512;
        _arroyoTerrainLayerDir = dir;
        _arroyoTerrainLayerStems = stems;
        _arroyoTerrainLayerSize = targetSize;

        _arroyoTerrainAlbedoArray = LoadTerrainLayerArray(dir, stems, targetSize, "_albedo.png", "albedo");
        _arroyoTerrainNormalArray = LoadTerrainLayerArray(dir, stems, targetSize, "_normal.png", "normal");
        _arroyoTerrainOrmArray = LoadTerrainLayerArray(dir, stems, targetSize, "_orm.png", "orm");
        if (_arroyoTerrainAlbedoArray == null || _arroyoTerrainNormalArray == null || _arroyoTerrainOrmArray == null)
        {
            GD.Print("ARROYO_TERRAIN_TEXTURES_UNAVAILABLE: falling back to shaded tile floor.");
            return false;
        }
        _arroyoTerrainShader = _resources.Own(new Shader { Code = ArroyoTerrainShaderCode });
        GD.Print($"ARROYO_TERRAIN_PBR_READY: {stems.Length} seamless {targetSize}px PBR+Height layers loaded from {dir}.");
        return true;
    }

    private Texture2DArray? LoadTerrainLayerArray(string dir, string[] stems, int targetSize, string suffix, string label)
    {
        var slices = new Godot.Collections.Array<Image>();
        var owned = new List<Image>();
        try
        {
            foreach (string stem in stems)
            {
                string path = dir + stem + suffix;
                if (!ResourceLoader.Exists(path))
                {
                    GD.Print($"ARROYO_TERRAIN_TEXTURE_MISSING: {path}");
                    return null;
                }
                var tex = ResourceLoader.Load<Texture2D>(path);
                Image? img = tex?.GetImage();
                if (img == null || img.IsEmpty())
                {
                    GD.Print($"ARROYO_TERRAIN_IMAGE_EMPTY: {path}");
                    return null;
                }
                if (img.IsCompressed()) img.Decompress();
                if (img.GetFormat() != Image.Format.Rgb8) img.Convert(Image.Format.Rgb8);
                if (img.GetWidth() != targetSize || img.GetHeight() != targetSize)
                    img.Resize(targetSize, targetSize, Image.Interpolation.Bilinear);
                img.GenerateMipmaps();
                slices.Add(img);
                owned.Add(img);
            }
            var array = new Texture2DArray();
            Error err = array.CreateFromImages(slices);
            if (err != Error.Ok)
            {
                array.Dispose();
                GD.Print($"ARROYO_TERRAIN_ARRAY_ERROR ({label}): {err}");
                return null;
            }
            return _resources.Own(array);
        }
        finally
        {
            foreach (Image img in owned) img.Dispose();
        }
    }

    private void BuildArroyoTerrain()
    {
        _arroyoTerrain = null;
        _arroyoTerrainPlan = null;
        if (_layout == null || _campaign == null || _map == null || !ArroyoSceneryCatalog.IsArroyoExteriorMap(_campaign.CurrentMap))
            return;
        if (!EnsureArroyoTerrainTextures() || _arroyoTerrainShader == null)
            return;

        int currentMapId = _campaign.CurrentMap;
        bool hasAuthoredTerrain = _editorExportMode
            || (_activeTerrainHeightDelta?.HasNonZeroDelta == true)
            || _activeTerrainSplatTexture != null;
        var cacheKey = (currentMapId, _map.Source.Sha256, _elevation, _arroyoTerrainUsingV2);
        if (!hasAuthoredTerrain
            && _cachedArroyoTerrains.TryGetValue(cacheKey, out CachedArroyoTerrain? cached)
            && IsInstanceValid(cached.MainMesh) && IsInstanceValid(cached.Material))
        {
            var cachedNode = new MeshInstance3D
            {
                Name = "ArroyoShadedTerrain",
                Mesh = cached.MainMesh,
                MaterialOverride = cached.Material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(0f, -0.025f, 0f)
            };
            cachedNode.SetMeta("arroyo_terrain_map", cached.Plan.MapId);
            cachedNode.SetMeta("arroyo_terrain_chasm_tiles", cached.Plan.ChasmTileCount);
            cachedNode.SetMeta("arroyo_terrain_sunken_vertices", cached.Plan.SunkenVertexCount);
            if (cached.SkirtMesh != null && IsInstanceValid(cached.SkirtMesh))
            {
                cachedNode.AddChild(new MeshInstance3D
                {
                    Name = "ArroyoTerrainSkirt",
                    Mesh = cached.SkirtMesh,
                    MaterialOverride = cached.Material,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                });
            }
            _world.AddChild(cachedNode);
            _arroyoTerrain = cachedNode;
            _arroyoTerrainPlan = cached.Plan;
            ApplyFloorVisibility();
            int cachedVertCount = cached.Plan.Positions.Length / 3;
            GD.Print($"ARROYO_TERRAIN_READY: map {cached.Plan.MapId}; {cached.Plan.TileCount} floor cells stitched into {cachedVertCount} shared vertices ({cached.Plan.ChasmTileCount} chasm tiles, {cached.Plan.SunkenVertexCount} sunken gorge vertices, seamless outer rim active).");
            return;
        }

        ArroyoTerrainPlan plan = ArroyoTerrainBuilder.Build(
            currentMapId,
            _layout.Floors,
            _layout.Origin,
            tileId => ArtName("art/tiles/tiles.lst", tileId));
        if (plan.Indices.Length == 0) return;

        // Collect grounding anchors for vertex-baked contact AO, Brahmin corral mud wear, campfire soot rings,
        // and living disturbed desert vegetation soil ("terra mexida e com vida") under trees/cacti/grass/rocks across ALL Arroyo maps.
        var aoAnchors = new List<(float X, float Z, float Radius, float MinAo)>();
        var mudAnchors = new List<(float X, float Z, float Radius)>();
        var ashAnchors = new List<(float X, float Z, float Radius)>();
        var vegAnchors = new List<(float X, float Z, float Radius, float Strength)>();
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Hidden) continue;
            float ox = (float)obj.Position.X, oz = (float)obj.Position.Z;
            int pid = obj.Source.Header.Pid;
            if (ArroyoSceneryCatalog.IsYurtWall(obj.Source))
                aoAnchors.Add((ox, oz, 2.35f, 0.56f));
            else if (ArroyoSceneryCatalog.IsVaultDwellerMonument(obj.Source))
            {
                aoAnchors.Add((ox, oz, 3.2f, 0.54f));
                vegAnchors.Add((ox, oz, 3.6f, 0.72f));
            }
            else if (ArroyoSceneryCatalog.IsVillageWell(obj.Source)) // Village Well (Vanilla 0x0200017F / RPU 0x020001C2)
                aoAnchors.Add((ox, oz, 2.5f, 0.58f));
            else if (pid == 33555044) // Fire Pit
                ashAnchors.Add((ox, oz, 1.55f));
            else if (pid == CombatSfxResolver.BrahminPid)
                mudAnchors.Add((ox, oz, 4.2f));
            else if (ArroyoSceneryCatalog.IsWoodenFenceWall(obj.Source))
            {
                aoAnchors.Add((ox, oz, 1.05f, 0.76f));
                vegAnchors.Add((ox, oz, 1.85f, 0.58f));
            }
            else if (ArroyoSceneryCatalog.IsVillageTempleExitCliff(currentMapId, obj.Source)
                || ArroyoSceneryCatalog.IsGardenMountainCliff(currentMapId, obj.Source)
                || ArroyoSceneryCatalog.IsWaterPool(obj.Source))
            {
                vegAnchors.Add((ox, oz, 4.8f, 0.94f));
            }
            else if (ArroyoSceneryCatalog.IsTempleEntranceFacade(currentMapId, obj.Source))
            {
                aoAnchors.Add((ox, oz, 4.2f, 0.56f));
                vegAnchors.Add((ox, oz, 5.2f, 0.88f));
            }
            else if (ArroyoSceneryCatalog.IsToxicPool(obj.Source))
            {
                vegAnchors.Add((ox, oz, 2.85f, 0.88f));
            }
            else if (obj.Kind == PreviewKind.Scenery)
            {
                // Paint rough pebbly living desert earth beneath every tree, cactus, bush, grass scrub, boulder, and cliff!
                ArroyoPropSpec? spec = ArroyoSceneryCatalog.ResolveSingle(currentMapId, obj.Source);
                if (spec != null)
                {
                    switch (spec.Category)
                    {
                        case ArroyoSceneryCategory.Tree:
                            vegAnchors.Add((ox, oz, 3.65f, 1.00f));
                            break;
                        case ArroyoSceneryCategory.Cactus:
                            vegAnchors.Add((ox, oz, 2.80f, 0.96f));
                            break;
                        case ArroyoSceneryCategory.Plant:
                            vegAnchors.Add((ox, oz, 2.60f, 0.92f));
                            break;
                        case ArroyoSceneryCategory.Rock:
                            vegAnchors.Add((ox, oz, 2.75f, 0.86f));
                            break;
                        case ArroyoSceneryCategory.Cliff:
                            vegAnchors.Add((ox, oz, 4.20f, 0.90f));
                            break;
                    }
                }
                else if (NaturePresentation.Resolve(currentMapId, obj.Source) != null)
                {
                    vegAnchors.Add((ox, oz, 3.10f, 0.90f));
                }
            }
        }

        int vertCount = plan.Positions.Length / 3;
        var verts = new Vector3[vertCount];
        var norms = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var cols = new Color[vertCount];
        for (int i = 0; i < vertCount; i++)
        {
            float vx = plan.Positions[i * 3];
            float vy = plan.Positions[i * 3 + 1];
            float vz = plan.Positions[i * 3 + 2];
            verts[i] = new Vector3(vx, vy, vz);
            norms[i] = new Vector3(plan.Normals[i * 3], plan.Normals[i * 3 + 1], plan.Normals[i * 3 + 2]);
            uvs[i] = new Vector2(plan.SplatUvs[i * 2], plan.SplatUvs[i * 2 + 1]);

            float ao = 1f;
            for (int a = 0; a < aoAnchors.Count; a++)
            {
                var anc = aoAnchors[a];
                float dx = vx - anc.X;
                if (dx <= -anc.Radius || dx >= anc.Radius) continue;
                float dz = vz - anc.Z;
                if (dz <= -anc.Radius || dz >= anc.Radius) continue;
                float d2 = dx * dx + dz * dz;
                if (d2 >= anc.Radius * anc.Radius) continue;
                float t = 1f - MathF.Sqrt(d2) / anc.Radius;
                float s = t * t * (3f - 2f * t);
                ao = MathF.Min(ao, 1f - s * (1f - anc.MinAo));
            }
            float mud = 0f;
            for (int m = 0; m < mudAnchors.Count; m++)
            {
                var anc = mudAnchors[m];
                float dx = vx - anc.X;
                if (dx <= -anc.Radius || dx >= anc.Radius) continue;
                float dz = vz - anc.Z;
                if (dz <= -anc.Radius || dz >= anc.Radius) continue;
                float d2 = dx * dx + dz * dz;
                if (d2 >= anc.Radius * anc.Radius) continue;
                float t = 1f - MathF.Sqrt(d2) / anc.Radius;
                mud = MathF.Max(mud, t * t * (3f - 2f * t));
            }
            float ash = 0f;
            for (int f = 0; f < ashAnchors.Count; f++)
            {
                var anc = ashAnchors[f];
                float dx = vx - anc.X;
                if (dx <= -anc.Radius || dx >= anc.Radius) continue;
                float dz = vz - anc.Z;
                if (dz <= -anc.Radius || dz >= anc.Radius) continue;
                float d2 = dx * dx + dz * dz;
                if (d2 >= anc.Radius * anc.Radius) continue;
                float t = 1f - MathF.Sqrt(d2) / anc.Radius;
                ash = MathF.Max(ash, t * t);
            }
            float veg = SampleArroyoVegSoil(vx, vz, plan.Origin, currentMapId, vegAnchors);
            cols[i] = new Color(ao, mud, ash, veg);
        }

        ApplyAuthoredTerrainDeltaToMesh(verts, norms, plan.Indices);

        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Tangent] = plan.Tangents;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Color] = cols;
        arrays[(int)Mesh.ArrayType.Index] = plan.Indices;

        ResourceScope terrainScope = hasAuthoredTerrain ? _worldResources : _resources;
        var mesh = terrainScope.Own(new ArrayMesh());
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

        using var splatImg = Image.CreateFromData(plan.SplatWidth, plan.SplatHeight, false, Image.Format.Rgba8, plan.SplatRgba);
        var splatTex = terrainScope.Own(ImageTexture.CreateFromImage(splatImg));

        var mat = terrainScope.Own(new ShaderMaterial { Shader = _arroyoTerrainShader });
        mat.SetShaderParameter("splat_map", splatTex);
        mat.SetShaderParameter("albedo_layers", _arroyoTerrainAlbedoArray!);
        mat.SetShaderParameter("normal_layers", _arroyoTerrainNormalArray!);
        mat.SetShaderParameter("orm_layers", _arroyoTerrainOrmArray!);
        BindKlamathStreetPbr(mat, "rubble", "KlaStreet_FO4Rubble");
        mat.SetShaderParameter("v2_palette", _arroyoTerrainUsingV2 ? 1.0f : 0.0f);
        mat.SetShaderParameter("world_uv_scale", _arroyoTerrainUsingV2 ? 0.22f : 0.25f);
        mat.SetShaderParameter("normal_strength", _arroyoTerrainUsingV2 ? 1.18f : 1.05f);

        var node = new MeshInstance3D
        {
            Name = "ArroyoShadedTerrain",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(0f, -0.025f, 0f)
        };
        node.SetMeta("arroyo_terrain_map", plan.MapId);
        node.SetMeta("arroyo_terrain_chasm_tiles", plan.ChasmTileCount);
        node.SetMeta("arroyo_terrain_sunken_vertices", plan.SunkenVertexCount);

        // Seamless outer desert/canyon skirt fills unoccupied grid gaps & extends 36m beyond map bounds
        // so sawtooth black void edges (especially along Map 5's gorge perimeter) never appear on camera.
        MeshInstance3D? skirt = BuildArroyoTerrainSkirt(plan, mat, vegAnchors, terrainScope);
        if (skirt != null)
            node.AddChild(skirt);

        if (!hasAuthoredTerrain)
            _cachedArroyoTerrains[cacheKey] = new CachedArroyoTerrain(plan, mesh, skirt?.Mesh as ArrayMesh, mat);

        RegisterAuthoredTerrainMesh(
            node, mat, ComputeVertexAabb(verts),
            new[] { "Desert Dirt (Base)", "Packed Path (R)", "Garden Soil (G)", "Rocky Gravel (B)" });

        _world.AddChild(node);
        _arroyoTerrain = node;
        _arroyoTerrainPlan = plan;
        ApplyFloorVisibility();
        GD.Print($"ARROYO_TERRAIN_READY: map {plan.MapId}; {plan.TileCount} floor cells stitched into {vertCount} shared vertices ({plan.ChasmTileCount} chasm tiles, {plan.SunkenVertexCount} sunken gorge vertices, seamless outer rim active).");
    }

    private static float SampleArroyoVegSoil(
        float wx,
        float wz,
        GroundPoint origin,
        int mapId,
        List<(float X, float Z, float Radius, float Strength)> vegAnchors)
    {
        float veg = 0f;
        for (int v = 0; v < vegAnchors.Count; v++)
        {
            var anc = vegAnchors[v];
            float dx = wx - anc.X;
            if (dx <= -anc.Radius || dx >= anc.Radius) continue;
            float dz = wz - anc.Z;
            if (dz <= -anc.Radius || dz >= anc.Radius) continue;
            float d2 = dx * dx + dz * dz;
            if (d2 >= anc.Radius * anc.Radius) continue;
            float t = 1f - MathF.Sqrt(d2) / anc.Radius;
            float s = t * t * (3f - 2f * t);
            veg = MathF.Max(veg, s * anc.Strength);
        }
        if (mapId == ArroyoSceneryCatalog.BridgeMapId)
        {
            // Paint continuous living pebbly desert soil beneath Map 5's dense yurt-flanking forests and canyon rim grass fringes
            // while keeping the central camp dirt square, village arrival trail, bridge landing paths & open south desert plateau
            // (including its left/right outer skirt aprons!) smoothly dusty with ZERO square/zig-zag seam edges!
            var (sx, sy) = FalloutGrid.OriginalScreen(new GroundPoint(wx + origin.X, wz + origin.Z));
            double ny = ArroyoBridgeCanyon.NorthRimScreenY(sx);
            double syRim = ArroyoBridgeCanyon.SouthRimScreenY(sx);
            if (sy <= ny + 18.0)
            {
                float rimN = Math.Clamp((float)((sy - (ny - 62.0)) / 52.0), 0f, 1f);
                float bridgeEntryGap = 1f - Math.Clamp((float)((sx - 3832.0) / 18.0), 0f, 1f) * (1f - Math.Clamp((float)((sx - 3910.0) / 18.0), 0f, 1f));
                veg = MathF.Max(veg, rimN * bridgeEntryGap * 0.94f);
                float westWood = 1f - Math.Clamp((float)((sx - 3690.0) / 115.0), 0f, 1f);
                float eastWood = Math.Clamp((float)((sx - 4315.0) / 115.0), 0f, 1f);
                float northWood = 1f - Math.Clamp((float)((sy - 115.0) / 85.0), 0f, 1f);
                float trailGap = 1f - Math.Clamp((float)((sx - 3930.0) / 35.0), 0f, 1f) * (1f - Math.Clamp((float)((sx - 4185.0) / 35.0), 0f, 1f));
                veg = MathF.Max(veg, MathF.Max(MathF.Max(westWood, eastWood), northWood * trailGap) * 0.92f);
            }
            else if (sy >= syRim - 18.0)
            {
                float rimS = 1f - Math.Clamp((float)((sy - (syRim + 12.0)) / 62.0), 0f, 1f);
                float southGap = 1f - Math.Clamp((float)((sx - 4225.0) / 22.0), 0f, 1f) * (1f - Math.Clamp((float)((sx - 4320.0) / 22.0), 0f, 1f));
                veg = MathF.Max(veg, rimS * southGap * 0.92f);
            }
        }
        else if (mapId == ArroyoSceneryCatalog.TempleMapId)
        {
            // Paint continuous living churned desert soil across the entire surrounding Arroyo canyon woodland
            // (west, east, cliff-foot & south forest bands) while keeping the open central Temple sandy plaza,
            // Klint's clearing path & SW Arroyo Village exit smoothly dusty with organic soft edges!
            var (sx, sy) = FalloutGrid.OriginalScreen(new GroundPoint(wx + origin.X, wz + origin.Z));
            if (ArroyoTempleEntrance.IsPerimeterForestZone(sx, sy))
                veg = MathF.Max(veg, 0.90f);
            else if (sy <= ArroyoTempleEntrance.CliffFootScreenY(sx) + 42.0 && (sx < 3780.0 || sx > 4430.0))
                veg = MathF.Max(veg, 0.84f);
        }
        return veg;
    }

    private MeshInstance3D? BuildArroyoTerrainSkirt(
        ArroyoTerrainPlan plan,
        ShaderMaterial mat,
        List<(float X, float Z, float Radius, float Strength)> vegAnchors,
        ResourceScope resources)
    {
        if (_layout == null) return null;
        const int gSize = ArroyoTerrainBuilder.GridSize;
        const int vSize = gSize + 1;
        bool isTemple = plan.MapId == ArroyoSceneryCatalog.TempleMapId;
        int pad = isTemple ? 24 : 18; // Generous continuous desert apron (48m on artemple for ultrawide 21:9 framing!)
        int extGrid = gSize + pad * 2;
        int extVert = extGrid + 1;

        var occupied = new bool[gSize, gSize];
        var isChasmCell = new bool[gSize, gSize];
        int minGx = gSize, maxGx = 0, minGz = gSize, maxGz = 0;
        foreach (PreviewFloor f in _layout.Floors)
        {
            int gx = 99 - (f.Square % 100);
            int gz = f.Square / 100;
            if ((uint)gx >= gSize || (uint)gz >= gSize) continue;
            occupied[gx, gz] = true;
            if (gx < minGx) minGx = gx;
            if (gx > maxGx) maxGx = gx;
            if (gz < minGz) minGz = gz;
            if (gz > maxGz) maxGz = gz;
            if (ArroyoTerrainBuilder.ClassifyTileArt(ArtName("art/tiles/tiles.lst", (int)(f.Raw & 0xFFF))) == ArroyoTerrainLayer.Chasm)
                isChasmCell[gx, gz] = true;
        }
        if (minGx > maxGx) return null;

        // Track which vertices belong to the main playable terrain so border vertices match exact elevation (zero cracks).
        var touchesPlayable = new bool[vSize, vSize];
        for (int gz = 0; gz < gSize; gz++)
        {
            for (int gx = 0; gx < gSize; gx++)
            {
                if (!occupied[gx, gz]) continue;
                touchesPlayable[gx, gz] = true;
                touchesPlayable[gx + 1, gz] = true;
                touchesPlayable[gx, gz + 1] = true;
                touchesPlayable[gx + 1, gz + 1] = true;
            }
        }

        // Compute distance to nearest occupied cell + propagate chasm continuity on Map 5 via simple multi-pass chamfer.
        var dist = new int[extVert, extVert];
        var nearChasm = new bool[extVert, extVert];
        const int inf = 9999;
        for (int ez = 0; ez < extVert; ez++)
        {
            for (int ex = 0; ex < extVert; ex++)
            {
                int vx = ex - pad, vz = ez - pad;
                if ((uint)vx < vSize && (uint)vz < vSize && touchesPlayable[vx, vz])
                {
                    dist[ex, ez] = 0;
                    nearChasm[ex, ez] = plan.VertexHeights[vz * vSize + vx] < -0.5f;
                }
                else
                {
                    dist[ex, ez] = inf;
                }
            }
        }
        // Two-pass Manhattan distance transform
        for (int ez = 0; ez < extVert; ez++)
        {
            for (int ex = 0; ex < extVert; ex++)
            {
                if (ex > 0 && dist[ex - 1, ez] + 1 < dist[ex, ez])
                {
                    dist[ex, ez] = dist[ex - 1, ez] + 1;
                    nearChasm[ex, ez] = nearChasm[ex - 1, ez];
                }
                if (ez > 0 && dist[ex, ez - 1] + 1 < dist[ex, ez])
                {
                    dist[ex, ez] = dist[ex, ez - 1] + 1;
                    nearChasm[ex, ez] = nearChasm[ex, ez - 1];
                }
            }
        }
        for (int ez = extVert - 1; ez >= 0; ez--)
        {
            for (int ex = extVert - 1; ex >= 0; ex--)
            {
                if (ex + 1 < extVert && dist[ex + 1, ez] + 1 < dist[ex, ez])
                {
                    dist[ex, ez] = dist[ex + 1, ez] + 1;
                    nearChasm[ex, ez] = nearChasm[ex + 1, ez];
                }
                if (ez + 1 < extVert && dist[ex, ez + 1] + 1 < dist[ex, ez])
                {
                    dist[ex, ez] = dist[ex, ez + 1] + 1;
                    nearChasm[ex, ez] = nearChasm[ex, ez + 1];
                }
            }
        }

        // Only cover a generous bounding band around the populated area (keeps mesh compact and fast!)
        int padBand = isTemple ? 22 : 16;
        int loX = Math.Max(0, minGx + pad - padBand), hiX = Math.Min(extGrid, maxGx + pad + padBand + 1);
        int loZ = Math.Max(0, minGz + pad - padBand), hiZ = Math.Min(extGrid, maxGz + pad + padBand + 1);
        var vIdx = new int[extVert, extVert];
        for (int z = 0; z < extVert; z++)
            for (int x = 0; x < extVert; x++)
                vIdx[x, z] = -1;

        var verts = new List<Vector3>(4096);
        var uvs = new List<Vector2>(4096);
        var cols = new List<Color>(4096);
        var indices = new List<int>(16384);
        bool isBridge = plan.MapId == ArroyoSceneryCatalog.BridgeMapId;

        int GetVert(int ex, int ez)
        {
            int existing = vIdx[ex, ez];
            if (existing >= 0) return existing;
            int id = verts.Count;
            vIdx[ex, ez] = id;
            int vx = ex - pad, vz = ez - pad;
            float wx = (float)((vx - 0.5) * FalloutGrid.FloorWidth - plan.Origin.X);
            float wz = (float)((vz - 0.5) * FalloutGrid.FloorDepth - plan.Origin.Z);
            float wy;
            if ((uint)vx < vSize && (uint)vz < vSize && touchesPlayable[vx, vz])
            {
                wy = plan.VertexHeights[vz * vSize + vx];
            }
            else if (isBridge)
            {
                var (sx, sy) = FalloutGrid.OriginalScreen(new GroundPoint(wx + plan.Origin.X, wz + plan.Origin.Z));
                if (ArroyoBridgeCanyon.IsInsideCanyonBand(sx, sy, rimMarginPx: 18.0))
                {
                    // Continue the 14m+ canyon gorge seamlessly past BOTH West and East scroll edges!
                    wy = -18.8f;
                }
                else
                {
                    // Flat-to-gentle Mojave desert rim beyond North/South edges (never rising near canyon lips)
                    float d = MathF.Max(0f, dist[ex, ez] - 4.0f);
                    float hill = MathF.Min(1.6f, d * 0.12f) * (0.65f + 0.35f * MathF.Sin(wx * 0.08f + wz * 0.06f));
                    wy = hill;
                }
            }
            else if (isTemple)
            {
                // Keep outer forest floor flush at Y = 0 so ultrawide perimeter woodland trees, saguaros & rocks stand cleanly grounded!
                wy = 0f;
            }
            else
            {
                // Gentle rolling desert foothills rising subtly far outside the playable rim
                float d = MathF.Max(0f, dist[ex, ez] - 2.5f);
                float hill = MathF.Min(2.8f, d * 0.22f) * (0.65f + 0.35f * MathF.Sin(wx * 0.09f + wz * 0.07f) * MathF.Cos(wz * 0.11f - wx * 0.05f));
                wy = hill;
            }
            verts.Add(new Vector3(wx, wy, wz));
            // Clamp UVs strictly to border desert/chasm pixels so outer apron never samples garden/path strips
            float ux = Math.Clamp(vx / (float)gSize, 0.004f, 0.996f);
            float uz = Math.Clamp(vz / (float)gSize, 0.004f, 0.996f);
            uvs.Add(new Vector2(ux, uz));
            // Slightly darker ambient horizon fade on very far outer vertices; sample the EXACT same continuous
            // vegSoil field as the playable terrain mesh so the playable/skirt seam is 100% invisible (zero sawtooth!).
            float farFade = Math.Clamp(1f - MathF.Max(0f, dist[ex, ez] - 6f) * 0.032f, 0.62f, 1f);
            float skirtVeg = SampleArroyoVegSoil(wx, wz, plan.Origin, plan.MapId, vegAnchors);
            if (!isBridge && !isTemple)
                skirtVeg = MathF.Max(skirtVeg, Math.Clamp((dist[ex, ez] - 2.0f) * 0.085f, 0f, 0.34f));
            cols.Add(new Color(farFade, 0f, 0f, skirtVeg));
            return id;
        }

        for (int ez = loZ; ez < hiZ; ez++)
        {
            int gz = ez - pad;
            for (int ex = loX; ex < hiX; ex++)
            {
                int gx = ex - pad;
                if ((uint)gx < gSize && (uint)gz < gSize && occupied[gx, gz])
                    continue; // Already drawn by primary playable terrain mesh
                if (isBridge)
                {
                    double cxAbs = (gx * FalloutGrid.FloorWidth);
                    double czAbs = (gz * FalloutGrid.FloorDepth);
                    var (sx, sy) = FalloutGrid.OriginalScreen(new GroundPoint(cxAbs, czAbs));
                    if (sx >= 2720.0 && sx <= 5400.0 && ArroyoBridgeCanyon.IsInsideCanyonBand(sx, sy, rimMarginPx: -14.0))
                        continue; // Cleanly owned by high-res sculpted ArroyoBridgeCanyonMesh!
                }
                int v00 = GetVert(ex, ez);
                int v10 = GetVert(ex + 1, ez);
                int v11 = GetVert(ex + 1, ez + 1);
                int v01 = GetVert(ex, ez + 1);
                indices.Add(v00); indices.Add(v10); indices.Add(v11);
                indices.Add(v00); indices.Add(v11); indices.Add(v01);
            }
        }
        if (indices.Count == 0) return null;

        int vc = verts.Count;
        var norms = new Vector3[vc];
        for (int i = 0; i < indices.Count; i += 3)
        {
            Vector3 a = verts[indices[i]], b = verts[indices[i + 1]], c = verts[indices[i + 2]];
            Vector3 n = (c - a).Cross(b - a);
            norms[indices[i]] += n;
            norms[indices[i + 1]] += n;
            norms[indices[i + 2]] += n;
        }
        var tangents = new float[vc * 4];
        for (int i = 0; i < vc; i++)
        {
            Vector3 n = norms[i].LengthSquared() > 1e-8f ? norms[i].Normalized() : Vector3.Up;
            norms[i] = n;
            Vector3 t = new Vector3(1f - n.X * n.X, -n.Y * n.X, -n.Z * n.X);
            t = t.LengthSquared() > 1e-8f ? t.Normalized() : Vector3.Right;
            tangents[i * 4] = t.X; tangents[i * 4 + 1] = t.Y; tangents[i * 4 + 2] = t.Z; tangents[i * 4 + 3] = 1f;
        }

        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Tangent] = tangents;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = cols.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();

        var mesh = resources.Own(new ArrayMesh());
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return new MeshInstance3D
        {
            Name = "ArroyoTerrainSkirt",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
    }

    private bool ArroyoTerrainActive => _arroyoTerrain != null && IsInstanceValid(_arroyoTerrain) && ArchitectureActive && !_useOriginalFloor;
}
