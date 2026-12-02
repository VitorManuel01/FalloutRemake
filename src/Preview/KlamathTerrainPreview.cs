using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Seamless Fallout 4 2K PBR urban streets, raised 3D beveled concrete sidewalks, quarter-ellipse rounded corners,
/// sculpted curbs, storm drains, manholes, pothole decals, and broken asphalt/concrete rubble for Klamath Downtown
/// (<c>maps/kladwtwn.map</c>, Map 9). Cleanly yields to [O] original floor tiles and [P] provisional mode.
/// </summary>
public partial class TemplePreview
{
    private const string KlamathStreetTexDir = "res://Assets/Klamath/Downtown/Textures/";

    private const string KlamathTerrainShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D splat_map : filter_linear, repeat_disable;
uniform sampler2D detail_map : filter_linear, repeat_disable;
uniform sampler2DArray albedo_layers : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray normal_layers : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray orm_layers : filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D asphalt_dmg_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_dmg_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_dmg_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D rubble_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform float world_uv_scale = 0.24;
uniform vec4 shaft_hole_0 = vec4(0.0, 0.0, 0.0, 0.0);
uniform vec4 shaft_hole_1 = vec4(0.0, 0.0, 0.0, 0.0);
uniform sampler2D authored_splat_map : filter_linear, repeat_disable;
uniform vec4 authored_splat_bounds = vec4(-50.0, -50.0, 50.0, 50.0);
uniform float use_authored_splat = 0.0;

varying vec3 v_world_pos;
varying vec3 v_world_nrm;
varying vec4 v_vcol;

float k_hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

vec2 k_hash22(vec2 p) {
    float n = sin(dot(p, vec2(41.0, 289.0)));
    return fract(vec2(262144.0, 32768.0) * n);
}

float k_vnoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(k_hash21(i), k_hash21(i + vec2(1.0, 0.0)), f.x),
        mix(k_hash21(i + vec2(0.0, 1.0)), k_hash21(i + vec2(1.0, 1.0)), f.x),
        f.y);
}

float k_fbm(vec2 p) {
    float v = 0.0;
    float a = 0.52;
    mat2 rot = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
    for (int i = 0; i < 3; i++) {
        v += a * k_vnoise(p);
        p = rot * p * 2.05 + vec2(13.7, 5.1);
        a *= 0.48;
    }
    return v;
}

// Procedural overturned hand-hoed soil clods (chunky cellular earth lumps + shaded crevices!)
float k_clod_cell(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    float md = 4.0;
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            vec2 o = vec2(float(x), float(y));
            vec2 r = o + 0.14 + 0.72 * k_hash22(i + o) - f;
            float d = dot(r, r);
            if (d < md) md = d;
        }
    }
    return clamp(1.0 - sqrt(md) * 1.42, 0.0, 1.0);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_nrm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    v_vcol = COLOR;
}

void fragment() {
    vec2 wp = v_world_pos.xz;
    if (shaft_hole_0.w > 0.5 && distance(wp, shaft_hole_0.xy) < shaft_hole_0.z) discard;
    if (shaft_hole_1.w > 0.5 && distance(wp, shaft_hole_1.xy) < shaft_hole_1.z) discard;
    float wy = v_world_pos.y;
    float n1 = k_vnoise(wp * 0.85) - 0.5;
    float n2 = k_vnoise(wp * 2.10 + 9.2) - 0.5;
    float macro = k_fbm(wp * 0.13);
    float mid_n = k_fbm(wp * 0.48 + vec2(4.1, 7.3));

    vec4 raw_splat = texture(splat_map, clamp(UV, vec2(0.0005), vec2(0.9995)));
    // Multi-scale domain-warped UV jitter eliminates ANY faint rectangular splat tile borders on bare dirt!
    vec2 fbm_jit = vec2(k_fbm(wp * 0.34) - 0.5, k_fbm(wp * 0.34 + vec2(11.3, 5.7)) - 0.5);
    vec4 jit_splat = texture(splat_map, clamp(UV + fbm_jit * 0.0095 + vec2(n1, n2) * 0.0030, vec2(0.0005), vec2(0.9995)));

    float w_wood = smoothstep(0.35, 0.72, raw_splat.a);
    // Razor-crisp high-res per-vertex crop mound mask (v_vcol.r at 6x6 mesh resolution, zero 400x400 splat blur!)
    // modulated by organic clod-edge lumpiness so beds read as lumpy hand-hoed rows with crisp dry walkways between!
    float edge_clod = (k_vnoise(wp * 4.4 + vec2(3.1, 1.7)) - 0.5) * 0.24;
    float mound_raw = max(v_vcol.r, raw_splat.b * 0.20) + edge_clod * smoothstep(0.02, 0.22, v_vcol.r);
    float w_garden = smoothstep(0.16, 0.56, mound_raw) * (1.0 - w_wood);
    float furrow_toe = v_vcol.g * (1.0 - w_garden) * (1.0 - w_wood);

    // Roadbed / sub-base gravel weight ONLY where actual fractured 3D slabs sit (thresholded so stray low-weight tiles leave zero square stains!)
    float rb_raw = jit_splat.r * 0.92 + jit_splat.g * 0.34 + (mid_n - 0.5) * 0.24;
    float w_roadbed = smoothstep(0.28, 0.76, rb_raw) * (1.0 - w_wood) * (1.0 - w_garden);
    float w_dirt = max(0.0, 1.0 - (w_wood + w_garden));

    vec2 uv = wp * world_uv_scale;
    vec3 dirt_tex = texture(albedo_layers, vec3(uv, 0.0)).rgb;
    vec3 path_tex = texture(albedo_layers, vec3(uv * 1.25, 1.0)).rgb;
    vec3 gard_tex = texture(albedo_layers, vec3(uv * 1.15, 2.0)).rgb;
    vec3 n_dirt = texture(normal_layers, vec3(uv, 0.0)).rgb * 2.0 - 1.0;
    vec3 n_path = texture(normal_layers, vec3(uv * 1.25, 1.0)).rgb * 2.0 - 1.0;
    vec3 n_gard = texture(normal_layers, vec3(uv * 1.15, 2.0)).rgb * 2.0 - 1.0;

    // 0. Sculpted Oregon Frontier Dirt (height-driven dust ridges, eroded rut darkening & slope gravel exposure!)
    vec3 dirt_raw = mix(dirt_tex, path_tex, 0.38);
    float dirt_luma = dot(dirt_raw, vec3(0.2126, 0.7152, 0.0722));
    vec3 dirt_desat = mix(dirt_raw, vec3(dirt_luma), 0.54);
    float pebble_grit = (k_vnoise(wp * 5.8) - 0.5) * 0.16 + (k_vnoise(wp * 13.5 + 3.1) - 0.5) * 0.09;
    float slope_steep = clamp(1.0 - v_world_nrm.y, 0.0, 1.0);
    float low_pit = smoothstep(0.010, -0.075, wy);
    float high_crest = smoothstep(0.055, 0.175, wy);

    vec3 dirt_col = dirt_desat * vec3(0.41, 0.39, 0.37) * mix(0.84, 1.12, macro) * (1.0 + pebble_grit);
    // Darker compacted soil inside eroded gullies & depressions; subtle dry windblown dust on raised mounds/drifts!
    dirt_col *= mix(1.0, 0.72, low_pit * 0.90);
    dirt_col *= mix(1.0, 1.13, high_crest * 0.80);
    dirt_col *= mix(1.0, 0.82, smoothstep(0.010, 0.11, slope_steep));
    // Subtle dark hoed furrow toe shadow grounding each raised plantation ridge cleanly into the dry walkway!
    dirt_col *= (1.0 - furrow_toe * 0.24);

    // 1. Crushed-Stone Gravel Sub-Base & Crumbled Tar Grit exposed inside carved 3D potholes & beneath broken 3D asphalt!
    mat2 rot_uv = mat2(vec2(0.866, 0.500), vec2(-0.500, 0.866));
    vec2 uv_r1 = wp * 0.42;
    vec2 uv_r2 = (rot_uv * wp) * 0.31 + vec2(4.1, 2.7);
    vec3 rub_col = mix(texture(rubble_albedo, uv_r1).rgb, texture(asphalt_dmg_albedo, uv_r2).rgb, 0.40);
    vec3 rub_nrm = normalize(mix(texture(rubble_normal, uv_r1).rgb * 2.0 - 1.0, texture(asphalt_dmg_normal, uv_r2).rgb * 2.0 - 1.0, 0.40));
    vec3 rub_orm = mix(texture(rubble_orm, uv_r1).rgb, texture(asphalt_dmg_orm, uv_r2).rgb, 0.40);

    float subbase_mix = w_roadbed * clamp(0.32 + low_pit * 0.52 + smoothstep(0.32, 0.78, mid_n) * 0.24, 0.0, 0.86);
    vec3 subbase_col = mix(dirt_col * 0.72, rub_col * vec3(1.12, 1.05, 0.96), 0.58) * mix(1.0, 0.70, low_pit);
    vec3 earth_col = mix(dirt_col, subbase_col, subbase_mix);
    vec3 earth_nrm = normalize(mix(mix(n_dirt, n_path, 0.35), rub_nrm, subbase_mix * 0.72));

    // 2. Authentic Fallout 2 Sculpted 3D Hand-Hoed Plantation Soil Beds!
    // Chunky cellular overturned earth clods (~15cm clods + ~6cm soil crumbs) in warm dusty brown-taupe (matching FO2 Klamath gardens 1:1!)
    float c0 = k_clod_cell(wp * 6.2 + vec2(1.3, 4.7));
    float cx = k_clod_cell((wp + vec2(0.028, 0.0)) * 6.2 + vec2(1.3, 4.7));
    float cz = k_clod_cell((wp + vec2(0.0, 0.028)) * 6.2 + vec2(1.3, 4.7));
    float clod_fine = k_vnoise(wp * 16.5 + vec2(9.2, 3.6));
    float clod_dome = clamp(c0 * 0.74 + clod_fine * 0.26, 0.0, 1.0);
    float mound_crest = clamp(v_vcol.b, 0.0, 1.0);

    // Warm crumbly brown-umber crevices + sunlit dusty-taupe earth clod crowns (ZERO charred-black/wet-mud look!)
    vec3 hoed_base = mix(dirt_col * 0.72, gard_tex * vec3(0.62, 0.50, 0.38), 0.44);
    vec3 clod_dust_top = dirt_col * vec3(1.06, 0.99, 0.90);
    vec3 garden_col = hoed_base * mix(0.54, 1.38, clod_dome) * mix(0.84, 1.14, mound_crest);
    garden_col = mix(garden_col, clod_dust_top, smoothstep(0.54, 0.92, clod_dome) * 0.56);
    // Perturb tangent-space normal with real cellular clod slopes so directional sunlight lights each individual soil clod!
    vec3 clod_nrm = normalize(vec3((c0 - cx) * 3.6, (c0 - cz) * 3.6, 1.0));
    vec3 garden_nrm = normalize(mix(normalize(mix(n_gard, n_dirt, 0.40)), clod_nrm, 0.62));

    // 3. Sub-floor terrain under interior wood decks & floor holes (broca carpt29, eroded carpt01..28):
    // ALWAYS render authentic sculpted Klamath desert dirt underneath (NEVER flat pitch-black void!) so holes &
    // eroded floorboards reveal real Klamath frontier soil seamlessly!
    vec3 wood_col = dirt_col * 0.90;

    vec3 albedo = earth_col * w_dirt
        + garden_col * w_garden
        + wood_col * w_wood;

    vec3 norm = normalize(
        earth_nrm * (w_dirt + w_wood)
        + garden_nrm * w_garden);

    float rough = mix(0.93, clamp(rub_orm.g, 0.86, 0.99), subbase_mix) * w_dirt
        + mix(0.98, 0.91, clod_dome) * w_garden
        + 0.84 * w_wood;

    float ao = mix(1.0, rub_orm.r, subbase_mix * 0.65) * mix(1.0, 0.62, low_pit) * (1.0 - furrow_toe * 0.18) * w_dirt
        + mix(0.52, 1.0, clod_dome) * w_garden
        + 0.85 * w_wood;

    if (use_authored_splat > 0.5) {
        vec2 sp_span = max(authored_splat_bounds.zw - authored_splat_bounds.xy, vec2(0.001));
        vec2 sp_uv = (wp - authored_splat_bounds.xy) / sp_span;
        if (sp_uv.x >= 0.0 && sp_uv.x <= 1.0 && sp_uv.y >= 0.0 && sp_uv.y <= 1.0) {
            vec4 asp = texture(authored_splat_map, sp_uv);
            float amask = clamp(asp.a, 0.0, 1.0);
            if (amask > 0.002) {
                vec3 p_col = dirt_col;
                vec3 p_nrm = n_dirt;
                float p_rough = 0.93;
                float r_w = clamp(asp.r, 0.0, 1.0);
                float g_w = clamp(asp.g, 0.0, 1.0);
                float b_w = clamp(asp.b, 0.0, 1.0);
                p_col = mix(p_col, dirt_col * vec3(1.12, 1.05, 0.94), r_w);
                p_nrm = normalize(mix(p_nrm, n_path, r_w));
                p_col = mix(p_col, garden_col, g_w);
                p_nrm = normalize(mix(p_nrm, garden_nrm, g_w));
                p_rough = mix(p_rough, 0.95, g_w);
                p_col = mix(p_col, subbase_col, b_w);
                p_nrm = normalize(mix(p_nrm, rub_nrm, b_w));
                p_rough = mix(p_rough, 0.92, b_w);
                albedo = mix(albedo, p_col, amask);
                norm = normalize(mix(norm, p_nrm, amask));
                rough = mix(rough, p_rough, amask);
            }
        }
    }

    ALBEDO = albedo;
    NORMAL_MAP = norm * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = mix(1.18, 1.62, max(subbase_mix * 0.85, w_garden));
    ROUGHNESS = clamp(rough, 0.78, 0.99);
    AO = clamp(ao, 0.26, 1.0);
    AO_LIGHT_AFFECT = 0.70;
    METALLIC = 0.0;
    SPECULAR = mix(0.08, 0.12, subbase_mix);
}
";

    private const string KlamathAsphalt3DShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D asphalt_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D asphalt_dmg_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_dmg_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_dmg_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D rubble_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D detail_map : filter_linear, repeat_disable;

varying vec3 v_world_pos;
varying vec3 v_world_nrm;
varying vec4 v_vcol;

float a_hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

float a_vnoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(a_hash21(i), a_hash21(i + vec2(1.0, 0.0)), f.x),
        mix(a_hash21(i + vec2(0.0, 1.0)), a_hash21(i + vec2(1.0, 1.0)), f.x),
        f.y);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_nrm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    v_vcol = COLOR;
}

void fragment() {
    vec2 wp = v_world_pos.xz;
    vec4 det = texture(detail_map, clamp(UV, vec2(0.0005), vec2(0.9995)));

    float edge_frac = v_vcol.r; // 0 = top asphalt, 0.45..0.80 = beveled chipped lip, 0.90..1.0 = vertical broken tar wall
    float crack_dep = v_vcol.g; // physical 3D V-crack depth
    float dust_bury = v_vcol.b; // organic soil-burial proximity where dirt banks over broken asphalt
    float curb_ao = v_vcol.a;   // gutter contact AO

    float macro = a_vnoise(wp * 0.16) * 0.65 + a_vnoise(wp * 0.44 + 4.3) * 0.35;
    float grit = a_vnoise(wp * 3.8 + 1.9);

    mat2 rot_uv = mat2(vec2(0.866, 0.500), vec2(-0.500, 0.866));
    vec2 uv_a1 = wp * 0.27;
    vec2 uv_a2 = (rot_uv * wp) * 0.18 + vec2(3.71, 6.13);
    float amix = smoothstep(0.26, 0.74, macro);

    vec3 a_intact_col = mix(texture(asphalt_albedo, uv_a1).rgb, texture(asphalt_albedo, uv_a2).rgb, amix * 0.56);
    vec3 a_intact_nrm = normalize(mix(texture(asphalt_normal, uv_a1).rgb * 2.0 - 1.0, texture(asphalt_normal, uv_a2).rgb * 2.0 - 1.0, amix * 0.52));
    vec3 a_intact_orm = mix(texture(asphalt_orm, uv_a1).rgb, texture(asphalt_orm, uv_a2).rgb, amix * 0.56);

    vec2 uv_ad1 = wp * 0.32 + vec2(1.13, 2.41);
    vec2 uv_ad2 = (rot_uv * wp) * 0.22 + vec2(5.19, 0.87);
    vec3 a_dmg_col = mix(texture(asphalt_dmg_albedo, uv_ad1).rgb, texture(asphalt_dmg_albedo, uv_ad2).rgb, amix * 0.54);
    vec3 a_dmg_nrm = normalize(mix(texture(asphalt_dmg_normal, uv_ad1).rgb * 2.0 - 1.0, texture(asphalt_dmg_normal, uv_ad2).rgb * 2.0 - 1.0, amix * 0.50));
    vec3 a_dmg_orm = mix(texture(asphalt_dmg_orm, uv_ad1).rgb, texture(asphalt_dmg_orm, uv_ad2).rgb, amix * 0.54);

    float dmg_w = clamp(det.r * 0.80 + crack_dep * 0.65 + edge_frac * 0.50, 0.0, 1.0);
    vec3 top_col = mix(a_intact_col, a_dmg_col, dmg_w) * vec3(1.10, 1.06, 0.99) * mix(0.86, 1.14, macro);
    vec3 top_nrm = normalize(mix(a_intact_nrm, a_dmg_nrm, dmg_w));
    vec3 top_orm = mix(a_intact_orm, a_dmg_orm, dmg_w);

    // Triplanar side texture for physical 4..6cm vertical broken asphalt cross-sections (zero UV stretch!)
    vec2 side_uv = vec2((wp.x + wp.y) * 1.45, v_world_pos.y * 5.2);
    vec3 side_col = texture(rubble_albedo, side_uv).rgb * vec3(0.72, 0.70, 0.68);
    vec3 side_nrm = texture(rubble_normal, side_uv).rgb * 2.0 - 1.0;
    vec3 side_orm = texture(rubble_orm, side_uv).rgb;

    float wall_w = smoothstep(0.42, 0.88, edge_frac);
    vec3 col = mix(top_col, side_col, wall_w * 0.78);
    vec3 nrm = normalize(mix(top_nrm, side_nrm, wall_w * 0.80));
    vec3 orm = mix(top_orm, side_orm, wall_w * 0.75);

    // Subtle chipped stone aggregate highlight right on the 3D fractured bevel shoulder!
    float shoulder_rim = smoothstep(0.25, 0.55, edge_frac) * (1.0 - smoothstep(0.65, 0.92, edge_frac));
    col *= (1.0 + shoulder_rim * 0.32 * (0.6 + grit * 0.8));

    // Subtle weathered FO2 gutter edge stripe on intact top road next to curbs
    float gutter_line = det.g * (1.0 - wall_w) * smoothstep(0.28, 0.72, macro * 0.7 + a_intact_orm.r * 0.3) * 0.24;
    col = mix(col, vec3(0.068, 0.068, 0.068), gutter_line);

    // Dusty frontier earth accumulating inside deep 3D V-cracks AND along lower edges buried by terrain drifts!
    vec3 dust_earth = vec3(0.118, 0.098, 0.078) * mix(0.84, 1.12, grit);
    float crack_dirt = smoothstep(0.38, 0.90, crack_dep) * (1.0 - wall_w) * 0.54;
    float burial_dust = smoothstep(0.14, 0.86, dust_bury) * (0.38 + wall_w * 0.42);
    col = mix(col, dust_earth, clamp(crack_dirt + burial_dust, 0.0, 0.82));

    // Deep physical cavity AO inside 3D cracks, at curb gutter foot, and at vertical fracture base
    float crack_ao = 1.0 - smoothstep(0.12, 0.82, crack_dep) * 0.54;
    float base_ao = 1.0 - wall_w * smoothstep(0.42, 0.92, dust_bury) * 0.46;
    col *= (1.0 - curb_ao * 0.42) * mix(1.0, crack_ao, 0.68);

    ALBEDO = col;
    NORMAL_MAP = nrm * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = mix(1.30, 1.55, max(wall_w, crack_dep));
    ROUGHNESS = clamp(orm.g + (crack_dirt + burial_dust) * 0.08, 0.80, 0.99);
    AO = clamp(orm.r * crack_ao * base_ao * (1.0 - curb_ao * 0.35), 0.24, 1.0);
    AO_LIGHT_AFFECT = 0.68;
    METALLIC = 0.0;
    SPECULAR = mix(0.13, 0.08, max(wall_w, burial_dust));
}
";

    private const string KlamathBrokenConcrete3DShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D cracked_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D cracked_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D cracked_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D rubble_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec4 shaft_hole_0 = vec4(0.0, 0.0, 0.0, 0.0);
uniform vec4 shaft_hole_1 = vec4(0.0, 0.0, 0.0, 0.0);

varying vec3 v_world_pos;
varying vec4 v_vcol;

float c_hash21(vec2 p) {
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 34.23);
    return fract(p.x * p.y);
}

float c_vnoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(c_hash21(i), c_hash21(i + vec2(1.0, 0.0)), f.x),
        mix(c_hash21(i + vec2(0.0, 1.0)), c_hash21(i + vec2(1.0, 1.0)), f.x),
        f.y);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_vcol = COLOR;
}

void fragment() {
    vec2 wp = v_world_pos.xz;
    if (shaft_hole_0.w > 0.5 && distance(wp, shaft_hole_0.xy) < shaft_hole_0.z) discard;
    if (shaft_hole_1.w > 0.5 && distance(wp, shaft_hole_1.xy) < shaft_hole_1.z) discard;
    float edge_frac = v_vcol.r;
    float crack_dep = v_vcol.g;
    float dust_bury = v_vcol.b;

    float macro = c_vnoise(wp * 0.20) * 0.6 + c_vnoise(wp * 0.58 + 5.1) * 0.4;
    float grit = c_vnoise(wp * 4.2 + 2.3);

    mat2 rot_uv = mat2(vec2(0.866, 0.500), vec2(-0.500, 0.866));
    vec2 uv1 = wp * 0.33;
    vec2 uv2 = (rot_uv * wp) * 0.24 + vec2(2.3, 4.7);
    vec3 top_col = mix(texture(cracked_albedo, uv1).rgb, texture(cracked_albedo, uv2).rgb, macro * 0.46) * vec3(1.04, 1.01, 0.94);
    vec3 top_nrm = normalize(mix(texture(cracked_normal, uv1).rgb * 2.0 - 1.0, texture(cracked_normal, uv2).rgb * 2.0 - 1.0, macro * 0.46));
    vec3 top_orm = mix(texture(cracked_orm, uv1).rgb, texture(cracked_orm, uv2).rgb, macro * 0.46);

    vec2 side_uv = vec2((wp.x + wp.y) * 1.4, v_world_pos.y * 5.2);
    vec3 side_col = texture(rubble_albedo, side_uv).rgb * vec3(1.16, 1.13, 1.08);
    vec3 side_nrm = texture(rubble_normal, side_uv).rgb * 2.0 - 1.0;
    vec3 side_orm = texture(rubble_orm, side_uv).rgb;

    float wall_w = smoothstep(0.45, 0.90, edge_frac);
    vec3 col = mix(top_col, side_col, wall_w * 0.80) * mix(0.86, 1.08, macro);
    vec3 nrm = normalize(mix(top_nrm, side_nrm, wall_w * 0.80));
    vec3 orm = mix(top_orm, side_orm, wall_w * 0.78);

    // Chipped concrete fracture highlight on broken shoulder
    float lip = smoothstep(0.28, 0.60, edge_frac) * (1.0 - smoothstep(0.68, 0.92, edge_frac));
    col *= (1.0 + lip * 0.18);

    // Frontier earth emerging in concrete cracks and dusting soil-buried edges
    vec3 dust_earth = vec3(0.118, 0.098, 0.080) * mix(0.86, 1.12, grit);
    float dust_w = clamp(smoothstep(0.42, 0.90, crack_dep) * 0.36 + smoothstep(0.16, 0.86, dust_bury) * (0.36 + wall_w * 0.36), 0.0, 0.78);
    col = mix(col, dust_earth, dust_w);

    float crack_ao = 1.0 - smoothstep(0.15, 0.85, crack_dep) * 0.42;
    col *= mix(1.0, crack_ao, 0.55);

    ALBEDO = col;
    NORMAL_MAP = nrm * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = mix(1.26, 1.48, max(wall_w, crack_dep));
    ROUGHNESS = clamp(orm.g + dust_w * 0.06, 0.84, 0.99);
    AO = clamp(orm.r * crack_ao * (1.0 - wall_w * dust_bury * 0.35), 0.28, 1.0);
    AO_LIGHT_AFFECT = 0.66;
    METALLIC = 0.0;
    SPECULAR = 0.09;
}
";

    private const string KlamathSidewalkDeckShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D intact_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D intact_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D intact_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D cracked_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D cracked_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D cracked_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D detail_map : filter_linear, repeat_disable;
uniform vec4 shaft_hole_0 = vec4(0.0, 0.0, 0.0, 0.0);
uniform vec4 shaft_hole_1 = vec4(0.0, 0.0, 0.0, 0.0);

varying vec3 v_world_pos;
varying vec2 v_splat_uv;

float swHash(vec2 p) {
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 34.23);
    return fract(p.x * p.y);
}

float swNoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(swHash(i), swHash(i + vec2(1.0, 0.0)), f.x),
        mix(swHash(i + vec2(0.0, 1.0)), swHash(i + vec2(1.0, 1.0)), f.x),
        f.y);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_splat_uv = UV2;
}

void fragment() {
    vec2 wp = v_world_pos.xz;
    if (shaft_hole_0.w > 0.5 && distance(wp, shaft_hole_0.xy) < shaft_hole_0.z) discard;
    if (shaft_hole_1.w > 0.5 && distance(wp, shaft_hole_1.xy) < shaft_hole_1.z) discard;
    // Exact FO2 tile grid (gx, gz) directly from v_splat_uv * 100.0 so concrete flagstone joints align 1:1 to FO2!
    vec2 tc = clamp(v_splat_uv, vec2(0.0005), vec2(0.9995)) * 100.0;
    vec2 cell_id = floor(tc);
    vec2 cell_f = fract(tc);
    float cell_rnd = swHash(cell_id);

    // Anti-tiled FO4 2x2 concrete sidewalk slab UVs with textureGrad (zero mip-seam artifacts!)
    vec2 slab_uv = tc * 0.5;
    vec2 shift = vec2(floor(cell_rnd * 2.0) * 0.5, floor(fract(cell_rnd * 7.3) * 2.0) * 0.5);
    vec2 uv_main = slab_uv + shift;

    float n_macro = swNoise(wp * 0.16);
    float n_grime = swNoise(wp * 0.52 + vec2(6.4, 2.9));
    float cracked_w = clamp(texture(detail_map, clamp(v_splat_uv, vec2(0.0005), vec2(0.9995))).a * 0.90
        + smoothstep(0.70, 0.92, n_grime) * 0.35, 0.0, 1.0);

    vec2 slab_ddx = dFdx(slab_uv);
    vec2 slab_ddy = dFdy(slab_uv);
    vec3 c_intact = textureGrad(intact_albedo, uv_main, slab_ddx, slab_ddy).rgb;
    vec3 n_intact = textureGrad(intact_normal, uv_main, slab_ddx, slab_ddy).rgb * 2.0 - 1.0;
    vec3 o_intact = textureGrad(intact_orm, uv_main, slab_ddx, slab_ddy).rgb;

    vec3 c_crack = textureGrad(cracked_albedo, uv_main + vec2(0.25, 0.25), slab_ddx, slab_ddy).rgb;
    vec3 n_crack = textureGrad(cracked_normal, uv_main + vec2(0.25, 0.25), slab_ddx, slab_ddy).rgb * 2.0 - 1.0;
    vec3 o_crack = textureGrad(cracked_orm, uv_main + vec2(0.25, 0.25), slab_ddx, slab_ddy).rgb;

    vec3 col = mix(c_intact, c_crack, cracked_w);
    vec3 nrm = normalize(mix(n_intact, n_crack, cracked_w));
    vec3 orm = mix(o_intact, o_crack, cracked_w);

    // Subtle weathered Fallout 2 recessed concrete expansion joints along exact tile flagstone seams!
    float j_wob = (swNoise(wp * 4.4) - 0.5) * 0.008;
    float jx = min(cell_f.x, 1.0 - cell_f.x) + j_wob;
    float jz = min(cell_f.y, 1.0 - cell_f.y) + j_wob;
    float joint_x = 1.0 - smoothstep(0.005, 0.023, jx);
    float joint_z = 1.0 - smoothstep(0.005, 0.023, jz);
    float joint = max(joint_x, joint_z) * smoothstep(0.036, 0.044, v_world_pos.y);

    // Pure neutral FO2 slate concrete grading (L~50..56, R/B~1.01) + natural slab weathering & frontier dust
    col *= vec3(1.04, 1.01, 0.94) * mix(0.88, 1.08, cell_rnd * 0.45 + n_macro * 0.55);
    col *= (1.0 - joint * 0.34);
    float dust = smoothstep(0.56, 0.88, n_macro * 0.55 + n_grime * 0.45) * 0.14;
    col = mix(col, vec3(0.072, 0.065, 0.056), dust);

    // Subtle dark vertical bevel shading on sidewalk skirt sides
    float side_shade = smoothstep(0.005, 0.042, v_world_pos.y);
    col *= mix(0.68, 1.0, side_shade);

    ALBEDO = col;
    NORMAL_MAP = nrm * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = 1.24;
    AO = clamp(orm.r * mix(0.65, 1.0, side_shade) * (1.0 - joint * 0.38), 0.32, 1.0);
    AO_LIGHT_AFFECT = 0.65;
    ROUGHNESS = clamp(orm.g + dust * 0.06, 0.82, 0.98);
    METALLIC = 0.0;
    SPECULAR = 0.09;
}
";

    private const string KlamathInteriorFloorShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec4 albedo_tint : source_color = vec4(1.0);
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D orm_tex : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D splat_map : filter_linear, repeat_disable;
uniform float uv_world_scale = 0.44;
uniform float normal_strength = 1.15;
uniform float roughness_scale = 0.90;
uniform float metallic_scale = 0.0;
uniform float specular_val = 0.14;
uniform float use_perimeter_ao = 1.0;
uniform vec4 shaft_hole_0 = vec4(0.0, 0.0, 0.0, 0.0);
uniform vec4 shaft_hole_1 = vec4(0.0, 0.0, 0.0, 0.0);

varying vec3 v_world_pos;
varying vec2 v_splat_uv;
varying vec4 v_vcol;

float flHash(vec2 p) {
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 34.23);
    return fract(p.x * p.y);
}

float flNoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(flHash(i), flHash(i + vec2(1.0, 0.0)), f.x),
        mix(flHash(i + vec2(0.0, 1.0)), flHash(i + vec2(1.0, 1.0)), f.x),
        f.y);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_splat_uv = UV2;
    v_vcol = COLOR;
}

void fragment() {
    vec2 wp = v_world_pos.xz;
    if (shaft_hole_0.w > 0.5 && distance(wp, shaft_hole_0.xy) < shaft_hole_0.z) discard;
    if (shaft_hole_1.w > 0.5 && distance(wp, shaft_hole_1.xy) < shaft_hole_1.z) discard;
    // Keep narrow strip spacing crisp along X while jittering longitudinal board phase & blending non-periodic wear!
    float cell_rnd = flHash(floor(wp * vec2(0.44, 0.30)));
    vec2 uv1 = wp * uv_world_scale + vec2(0.0, cell_rnd * 0.67);
    vec2 uv2 = wp * uv_world_scale + vec2(0.5, 0.37 + cell_rnd * 0.29);

    float n_macro = flNoise(wp * 0.14);
    float n_wear = flNoise(wp * 0.42 + vec2(4.7, 9.1));
    float blend = smoothstep(0.32, 0.68, n_wear);

    // Organic broken floorboard erosion & splintered dirt hole (broca carpt29 & carpt01..28 ruined wood edges!):
    // Each individual wood board snaps off at its OWN jagged longitudinal splinter length over real Klamath desert dirt!
    float wood_cov = v_vcol.r;
    float hole_w = v_vcol.g;
    float edge_erode = 0.0;
    if (wood_cov < 0.995 || hole_w > 0.005) {
        float board_id = floor(wp.x * 5.2);
        float board_snap = (flHash(vec2(board_id, floor(wp.y * 0.45 + board_id * 0.19))) - 0.5) * 0.26;
        float splinter = (flNoise(wp * vec2(2.2, 6.4) + vec2(3.1, 7.7)) - 0.5) * 0.28
                       + (flNoise(wp * 6.8 + vec2(11.3, 4.9)) - 0.5) * 0.16;
        float effective = wood_cov - hole_w * 0.78 + board_snap + splinter;
        if (effective < 0.44) discard;
        // Feathered dusty/rotted splinter rim right along broken plank ends!
        edge_erode = 1.0 - smoothstep(0.44, 0.66, effective);
    }

    vec3 col = mix(texture(albedo_tex, uv1).rgb, texture(albedo_tex, uv2).rgb, blend * 0.48) * albedo_tint.rgb;
    vec3 nrm = normalize(mix(texture(normal_tex, uv1).rgb * 2.0 - 1.0, texture(normal_tex, uv2).rgb * 2.0 - 1.0, blend * 0.45));
    vec3 orm = mix(texture(orm_tex, uv1).rgb, texture(orm_tex, uv2).rgb, blend * 0.48);

    // Localized dusty footpath scuffing + dark soot/oil puddles in post-war rooms (gentler on sunlit eroded outdoor ruins!)
    float ruin_open = clamp((0.995 - wood_cov) * 1.4, 0.0, 1.0);
    float dust_path = smoothstep(0.56, 0.85, n_macro);
    float soot_spot = smoothstep(0.64, 0.88, flNoise(wp * 0.26 + vec2(12.4, 3.3)));
    col = mix(col, col * vec3(1.26, 1.20, 1.14) + vec3(0.012, 0.010, 0.008), max(dust_path * 0.36, ruin_open * 0.42));
    col *= (1.0 - soot_spot * mix(0.34, 0.12, ruin_open));

    // Blend windblown Klamath frontier dust & gentle splinter-break bevel along broken plank edges!
    if (edge_erode > 0.001) {
        float break_lip = smoothstep(0.62, 1.0, edge_erode);
        col = mix(col, vec3(0.145, 0.122, 0.098), edge_erode * 0.52);
        col *= (1.0 - break_lip * 0.14);
    }

    float edge_ao = 1.0;
    if (use_perimeter_ao > 0.5 && edge_erode < 0.05 && ruin_open < 0.08) {
        float w_in = texture(splat_map, clamp(v_splat_uv, vec2(0.0005), vec2(0.9995))).a;
        edge_ao = mix(0.68, 1.0, smoothstep(0.35, 0.92, w_in));
        col *= edge_ao;
    }

    ALBEDO = col;
    NORMAL_MAP = nrm * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = normal_strength;
    AO = orm.r * edge_ao * (1.0 - soot_spot * 0.22) * (1.0 - edge_erode * 0.20);
    AO_LIGHT_AFFECT = 0.62;
    ROUGHNESS = clamp(orm.g * roughness_scale + dust_path * 0.06 + edge_erode * 0.12, 0.62, 0.99);
    METALLIC = orm.b * metallic_scale;
    SPECULAR = specular_val;
}
";

    private Shader? _klamathTerrainShader;
    private Shader? _klamathAsphalt3DShader;
    private Shader? _klamathBrokenConcrete3DShader;
    private Shader? _klamathSidewalkDeckShader;
    private Shader? _klamathInteriorFloorShader;
    private MeshInstance3D? _klamathTerrain;
    private KlamathTerrainPlan? _klamathTerrainPlan;

    private bool KlamathTerrainActive => ArchitectureActive && !_useOriginalFloor
        && _klamathTerrain != null && IsInstanceValid(_klamathTerrain);

    private void BuildKlamathTerrain()
    {
        _klamathTerrain = null;
        _klamathTerrainPlan = null;
        if (_layout == null || _campaign == null || _map == null || !KlamathSceneryCatalog.IsKlamathUrbanMap(_campaign.CurrentMap))
            return;
        if (!EnsureArroyoTerrainTextures())
            return;

        // Collect ALL non-tree flora positions (corn, green bushes, cabbages, garden plants) so 3D hoed soil rows align 1:1 to every crop row!
        // Also collect open Rat Caves vertical sewer shaft cutouts (traphol, hole2) so floors open cleanly down into the 3D shaft + ladder!
        var cropPositions = new List<GroundPoint>(64);
        Vector4 shaftHole0 = Vector4.Zero;
        Vector4 shaftHole1 = Vector4.Zero;
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Hidden || obj.Kind != PreviewKind.Scenery) continue;
            string sArt = ArtName("art/scenery/scenery.lst", obj.Source.Header.Fid & 0xFFF);
            if (string.IsNullOrEmpty(sArt)) continue;
            string clean = sArt.EndsWith(".frm", StringComparison.OrdinalIgnoreCase) ? sArt[..^4] : sArt;
            if (clean.Equals("traphol", StringComparison.OrdinalIgnoreCase) || clean.Equals("hole2", StringComparison.OrdinalIgnoreCase))
            {
                Vector3 sp = Point(obj.Position, 0f);
                var disc = new Vector4(sp.X, sp.Z, 0.49f, 1.0f);
                if (shaftHole0.W < 0.5f) shaftHole0 = disc;
                else if (shaftHole1.W < 0.5f) shaftHole1 = disc;
            }
            if (clean.StartsWith("tree", StringComparison.OrdinalIgnoreCase)) continue;
            KlamathPropSpec? pSpec = KlamathSceneryCatalog.TryResolveProp(sArt, obj.Source.Header.Tile);
            if (pSpec?.Category == KlamathPropCategory.Flora
                || clean.StartsWith("corn", StringComparison.OrdinalIgnoreCase)
                || clean.StartsWith("cab", StringComparison.OrdinalIgnoreCase)
                || clean.StartsWith("maryj", StringComparison.OrdinalIgnoreCase)
                || clean.StartsWith("bush", StringComparison.OrdinalIgnoreCase))
            {
                cropPositions.Add(obj.Position);
            }
        }

        MapLayer? layer = _map.Prefix.Layers.FirstOrDefault(l => l.Elevation == _layout.Elevation);
        _klamathTerrainPlan = KlamathTerrainBuilder.Build(
            _campaign.CurrentMap,
            layer,
            _layout.Floors,
            _layout.Origin,
            id => ArtName("art/tiles/tiles.lst", id),
            cropPositions);

        if (_klamathTerrainPlan.Indices.Length == 0)
            return;

        _klamathTerrainShader ??= _resources.Own(new Shader { Code = KlamathTerrainShaderCode });

        // Build main seamless ground ArrayMesh (with high-res per-vertex COLOR carrying exact 6x6 crop-row mound masks!)
        int vCount = _klamathTerrainPlan.Positions.Length / 3;
        var verts = new Vector3[vCount];
        var norms = new Vector3[vCount];
        var uvs = new Vector2[vCount];
        var cols = new Color[vCount];
        float[]? vCols = _klamathTerrainPlan.VertexColors;
        for (int i = 0; i < vCount; i++)
        {
            verts[i] = new Vector3(_klamathTerrainPlan.Positions[i * 3], _klamathTerrainPlan.Positions[i * 3 + 1], _klamathTerrainPlan.Positions[i * 3 + 2]);
            norms[i] = new Vector3(_klamathTerrainPlan.Normals[i * 3], _klamathTerrainPlan.Normals[i * 3 + 1], _klamathTerrainPlan.Normals[i * 3 + 2]);
            uvs[i] = new Vector2(_klamathTerrainPlan.SplatUvs[i * 2], _klamathTerrainPlan.SplatUvs[i * 2 + 1]);
            cols[i] = vCols != null && i * 4 + 3 < vCols.Length
                ? new Color(vCols[i * 4], vCols[i * 4 + 1], vCols[i * 4 + 2], vCols[i * 4 + 3])
                : new Color(0f, 0f, 0f, 1f);
        }

        ApplyAuthoredTerrainDeltaToMesh(verts, norms, _klamathTerrainPlan.Indices);

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Tangent] = _klamathTerrainPlan.Tangents;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Color] = cols;
        arrays[(int)Mesh.ArrayType.Index] = _klamathTerrainPlan.Indices;

        var mainMesh = _worldResources.Own(new ArrayMesh());
        mainMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

        using Image splatImg = Image.CreateFromData(
            _klamathTerrainPlan.SplatWidth,
            _klamathTerrainPlan.SplatHeight,
            false,
            Image.Format.Rgba8,
            _klamathTerrainPlan.SplatRgba);
        var splatTex = _worldResources.Own(ImageTexture.CreateFromImage(splatImg));

        KlamathStreetPlan? streetPlan = _klamathTerrainPlan.StreetPlan;
        ImageTexture? detailTex = null;
        if (streetPlan != null)
        {
            using Image detImg = Image.CreateFromData(
                streetPlan.DetailWidth,
                streetPlan.DetailHeight,
                false,
                Image.Format.Rgba8,
                streetPlan.DetailRgba);
            detailTex = _worldResources.Own(ImageTexture.CreateFromImage(detImg));
        }

        var mat = _worldResources.Own(new ShaderMaterial { Shader = _klamathTerrainShader });
        mat.SetShaderParameter("splat_map", splatTex);
        if (detailTex != null)
            mat.SetShaderParameter("detail_map", detailTex);
        mat.SetShaderParameter("albedo_layers", _arroyoTerrainAlbedoArray!);
        mat.SetShaderParameter("normal_layers", _arroyoTerrainNormalArray!);
        mat.SetShaderParameter("orm_layers", _arroyoTerrainOrmArray!);
        mat.SetShaderParameter("world_uv_scale", 0.24f);
        mat.SetShaderParameter("shaft_hole_0", shaftHole0);
        mat.SetShaderParameter("shaft_hole_1", shaftHole1);

        BindKlamathStreetPbr(mat, "asphalt_dmg", "KlaStreet_FO4AsphaltDamaged");
        BindKlamathStreetPbr(mat, "rubble", "KlaStreet_FO4Rubble");

        _klamathTerrain = new MeshInstance3D
        {
            Name = "KlamathShadedTerrain",
            Mesh = mainMesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On
        };
        RegisterAuthoredTerrainMesh(
            _klamathTerrain, mat, ComputeVertexAabb(verts),
            new[] { "Frontier Dirt (Base)", "Packed Trail (R)", "Garden Soil (G)", "Rubble Gravel (B)" });
        _world.AddChild(_klamathTerrain);

        // Wide outer frontier dirt skirt below terrain (dropped to -2.20m when open manhole shafts exist so subterranean shafts stay clear!)
        var skirtMesh = _worldResources.Own(new PlaneMesh { Size = new Vector2(260f, 260f) });
        var skirtMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("473e34"),
            Roughness = 0.96f,
            Metallic = 0f
        });
        var skirt = new MeshInstance3D
        {
            Name = "KlamathOuterSkirt",
            Mesh = skirtMesh,
            MaterialOverride = skirtMat,
            Position = new Vector3(-20f, shaftHole0.W > 0.5f ? -2.20f : -0.22f, -25f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        _klamathTerrain.AddChild(skirt);

        // Build thick 3D fractured Fallout 4 asphalt slab + thick 3D crumbling concrete yard slabs + raised sidewalks/curbs/props
        // strictly as children of _klamathTerrain so [O] Original Floor toggle hides/restores them atomically!
        if (streetPlan != null)
        {
            BuildKlamathSculptedPavementMeshes(_klamathTerrain, streetPlan, detailTex, shaftHole0, shaftHole1);
            BuildKlamathSidewalkAndCurbKit(_klamathTerrain, streetPlan, detailTex, shaftHole0, shaftHole1);
        }

        // Emit precision 2K PBR Interior Floor Decks (tp153..164 DarkWoodPlanks & cmt1000..8000 ShackIronPlates)
        BuildKlamathInteriorFloorDecks(_klamathTerrain, _layout.Floors, _layout.Origin, splatTex, shaftHole0, shaftHole1);

        int asphTris = streetPlan?.AsphaltMesh?.TriangleCount ?? 0;
        int concTris = streetPlan?.BrokenConcreteMesh?.TriangleCount ?? 0;
        int crCount = streetPlan?.PotholeCraters?.Length ?? 0;
        GD.Print($"KLAMATH_TERRAIN_OK: {_klamathTerrainPlan.TileCount} floor tiles ({_klamathTerrainPlan.Indices.Length / 3} sculpted terrain tris), {asphTris} 3D asphalt tris ({crCount} carved craters), {concTris} 3D broken-concrete tris, {_klamathTerrainPlan.RoofTileCount} roof tiles across {_klamathTerrainPlan.RoofClusters.Length} buildings.");
    }

    private ArrayMesh CommitSculptedMesh(KlamathSculptedMeshData data)
    {
        int vCount = data.Positions.Length / 3;
        var verts = new Vector3[vCount];
        var norms = new Vector3[vCount];
        var uvs = new Vector2[vCount];
        var cols = new Color[vCount];
        for (int i = 0; i < vCount; i++)
        {
            verts[i] = new Vector3(data.Positions[i * 3], data.Positions[i * 3 + 1], data.Positions[i * 3 + 2]);
            norms[i] = new Vector3(data.Normals[i * 3], data.Normals[i * 3 + 1], data.Normals[i * 3 + 2]);
            uvs[i] = new Vector2(data.Uvs[i * 2], data.Uvs[i * 2 + 1]);
            cols[i] = new Color(data.Colors[i * 4], data.Colors[i * 4 + 1], data.Colors[i * 4 + 2], data.Colors[i * 4 + 3]);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Tangent] = data.Tangents;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Color] = cols;
        arrays[(int)Mesh.ArrayType.Index] = data.Indices;
        var mesh = _worldResources.Own(new ArrayMesh());
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private void BuildKlamathSculptedPavementMeshes(Node3D terrainParent, KlamathStreetPlan streetPlan, ImageTexture? detailTex, Vector4 shaftHole0, Vector4 shaftHole1)
    {
        if (streetPlan.AsphaltMesh is { TriangleCount: > 0 } asphData)
        {
            _klamathAsphalt3DShader ??= _resources.Own(new Shader { Code = KlamathAsphalt3DShaderCode });
            var asphMat = _worldResources.Own(new ShaderMaterial { Shader = _klamathAsphalt3DShader });
            BindKlamathStreetPbr(asphMat, "asphalt", "KlaStreet_FO4Asphalt");
            BindKlamathStreetPbr(asphMat, "asphalt_dmg", "KlaStreet_FO4AsphaltDamaged");
            BindKlamathStreetPbr(asphMat, "rubble", "KlaStreet_FO4Rubble");
            if (detailTex != null)
                asphMat.SetShaderParameter("detail_map", detailTex);

            terrainParent.AddChild(new MeshInstance3D
            {
                Name = "KlamathAsphalt_3DSlab",
                Mesh = CommitSculptedMesh(asphData),
                MaterialOverride = asphMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
        }

        if (streetPlan.BrokenConcreteMesh is { TriangleCount: > 0 } concData)
        {
            _klamathBrokenConcrete3DShader ??= _resources.Own(new Shader { Code = KlamathBrokenConcrete3DShaderCode });
            var concMat = _worldResources.Own(new ShaderMaterial { Shader = _klamathBrokenConcrete3DShader });
            BindKlamathStreetPbr(concMat, "cracked", "KlaStreet_FO4SidewalkCracked");
            BindKlamathStreetPbr(concMat, "rubble", "KlaStreet_FO4Rubble");
            concMat.SetShaderParameter("shaft_hole_0", shaftHole0);
            concMat.SetShaderParameter("shaft_hole_1", shaftHole1);

            terrainParent.AddChild(new MeshInstance3D
            {
                Name = "KlamathBrokenConcrete_3DSlab",
                Mesh = CommitSculptedMesh(concData),
                MaterialOverride = concMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
        }
    }

    private static void BindKlamathStreetPbr(ShaderMaterial mat, string paramPrefix, string texPrefix)
    {
        string alb = $"{KlamathStreetTexDir}{texPrefix}_albedo.png";
        string nrm = $"{KlamathStreetTexDir}{texPrefix}_normal.png";
        string orm = $"{KlamathStreetTexDir}{texPrefix}_orm.png";
        if (ResourceLoader.Exists(alb)) mat.SetShaderParameter($"{paramPrefix}_albedo", ResourceLoader.Load<Texture2D>(alb));
        if (ResourceLoader.Exists(nrm)) mat.SetShaderParameter($"{paramPrefix}_normal", ResourceLoader.Load<Texture2D>(nrm));
        if (ResourceLoader.Exists(orm)) mat.SetShaderParameter($"{paramPrefix}_orm", ResourceLoader.Load<Texture2D>(orm));
    }

    private void BuildKlamathSidewalkAndCurbKit(Node3D terrainParent, KlamathStreetPlan streetPlan, ImageTexture? detailTex, Vector4 shaftHole0, Vector4 shaftHole1)
    {
        if (streetPlan.SidewalkTiles.Length == 0) return;

        float halfW = (float)(FalloutGrid.FloorWidth * 0.5);
        float halfD = (float)(FalloutGrid.FloorDepth * 0.5);
        const float deckY = KlamathStreetPlan.SidewalkDeckY;
        const float curbTopY = KlamathStreetPlan.CurbTopY;
        const float curbW = 0.21f;
        const float bevel = 0.016f;

        bool HasRaisedAt(int gx, int gz) =>
            (uint)gx < KlamathTerrainBuilder.GridSize
            && (uint)gz < KlamathTerrainBuilder.GridSize
            && streetPlan.RaisedSidewalkMask[gz * KlamathTerrainBuilder.GridSize + gx] != 0;

        // 1. Raised 3D Concrete Sidewalk Slabs + Quarter-Ellipse Rounded Corners
        var deckSt = new SurfaceTool();
        deckSt.Begin(Mesh.PrimitiveType.Triangles);
        bool hasDeck = false;

        Vector2 SplatUvOf(float wx, float wz)
        {
            float gx = (float)((wx + _klamathTerrainPlan!.Origin.X) / FalloutGrid.FloorWidth + 0.5);
            float gz = (float)((wz + _klamathTerrainPlan.Origin.Z) / FalloutGrid.FloorDepth + 0.5);
            return new Vector2(gx / KlamathTerrainBuilder.GridSize, gz / KlamathTerrainBuilder.GridSize);
        }

        void DeckVert(float px, float py, float pz, Vector3 normal)
        {
            deckSt.SetNormal(normal);
            deckSt.SetUV(new Vector2(px / 3.4641f, pz / 4.0f));
            deckSt.SetUV2(SplatUvOf(px, pz));
            deckSt.AddVertex(new Vector3(px, py, pz));
        }

        void DeckTri(Vector3 a, Vector3 b, Vector3 c, Vector3 n)
        {
            hasDeck = true;
            Vector3 cr = (b - a).Cross(c - a);
            if (cr.Dot(n) < 0f)
            {
                DeckVert(a.X, a.Y, a.Z, n); DeckVert(b.X, b.Y, b.Z, n); DeckVert(c.X, c.Y, c.Z, n);
            }
            else
            {
                DeckVert(a.X, a.Y, a.Z, n); DeckVert(c.X, c.Y, c.Z, n); DeckVert(b.X, b.Y, b.Z, n);
            }
        }

        void DeckQuad(Vector3 p00, Vector3 p10, Vector3 p11, Vector3 p01, Vector3 n)
        {
            DeckTri(p00, p10, p11, n);
            DeckTri(p00, p11, p01, n);
        }

        // 2. Sculpted 3D Beveled Concrete Curb Stones (KlaStreet_FO4Curb)
        var curbAccum = new WallMeshAccum();
        const float curbUv = 1.65f;

        void EmitCurbSegment(float x0, float x1, float z0, float z1)
        {
            if (x1 - x0 < 0.02f || z1 - z0 < 0.02f) return;
            curbAccum.AddChamferedBox(x0, x1, -0.065f, curbTopY, z0, z1, bevel: bevel, uvScale: curbUv, emitBottom: false);
        }

        foreach (KlamathSidewalkTile tile in streetPlan.SidewalkTiles)
        {
            float cx = (float)tile.Center.X;
            float cz = (float)tile.Center.Z;
            float x0 = cx - halfW, x1 = cx + halfW;
            float z0 = cz - halfD, z1 = cz + halfD;

            if (tile.RoundedCorner != KlamathRoundedCornerKind.None)
            {
                // Smooth 10-segment quarter-ellipse concrete sidewalk fan + matching beveled curved curb!
                const int segs = 10;
                (float pivX, float pivZ, float aStart, float aEnd) = tile.RoundedCorner switch
                {
                    KlamathRoundedCornerKind.SouthWest => (x1, z0, MathF.PI * 0.5f, MathF.PI),
                    KlamathRoundedCornerKind.NorthWest => (x1, z1, MathF.PI, MathF.PI * 1.5f),
                    KlamathRoundedCornerKind.NorthEast => (x0, z1, MathF.PI * 1.5f, MathF.Tau),
                    KlamathRoundedCornerKind.SouthEast => (x0, z0, 0f, MathF.PI * 0.5f),
                    _ => (cx, cz, 0f, MathF.PI * 0.5f)
                };

                float rx = (float)FalloutGrid.FloorWidth;
                float rz = (float)FalloutGrid.FloorDepth;
                float rxIn = MathF.Max(0.25f, rx - curbW);
                float rzIn = MathF.Max(0.25f, rz - curbW);
                float rxBev = rx - bevel;
                float rzBev = rz - bevel;

                Vector3 pivTop = new(pivX, deckY, pivZ);
                for (int i = 0; i < segs; i++)
                {
                    float t0 = i / (float)segs;
                    float t1 = (i + 1) / (float)segs;
                    float ang0 = aStart + (aEnd - aStart) * t0;
                    float ang1 = aStart + (aEnd - aStart) * t1;
                    float c0 = MathF.Cos(ang0), s0 = MathF.Sin(ang0);
                    float c1 = MathF.Cos(ang1), s1 = MathF.Sin(ang1);

                    // Top concrete sidewalk slab sector inside the curved curb lip
                    Vector3 pIn0 = new(pivX + c0 * (rxIn + 0.02f), deckY, pivZ + s0 * (rzIn + 0.02f));
                    Vector3 pIn1 = new(pivX + c1 * (rxIn + 0.02f), deckY, pivZ + s1 * (rzIn + 0.02f));
                    DeckTri(pivTop, pIn0, pIn1, Vector3.Up);

                    // Curved beveled 3D concrete curb stone ring: inner lip -> top crown -> outer bevel -> vertical riser into asphalt gutter!
                    Vector3 cInB0 = new(pivX + c0 * rxIn, deckY - 0.005f, pivZ + s0 * rzIn);
                    Vector3 cInB1 = new(pivX + c1 * rxIn, deckY - 0.005f, pivZ + s1 * rzIn);
                    Vector3 cInT0 = new(pivX + c0 * rxIn, curbTopY, pivZ + s0 * rzIn);
                    Vector3 cInT1 = new(pivX + c1 * rxIn, curbTopY, pivZ + s1 * rzIn);
                    Vector3 cOutT0 = new(pivX + c0 * rxBev, curbTopY, pivZ + s0 * rzBev);
                    Vector3 cOutT1 = new(pivX + c1 * rxBev, curbTopY, pivZ + s1 * rzBev);
                    Vector3 cOutB0 = new(pivX + c0 * rx, curbTopY - bevel, pivZ + s0 * rz);
                    Vector3 cOutB1 = new(pivX + c1 * rx, curbTopY - bevel, pivZ + s1 * rz);
                    Vector3 cGutt0 = new(pivX + c0 * rx, -0.065f, pivZ + s0 * rz);
                    Vector3 cGutt1 = new(pivX + c1 * rx, -0.065f, pivZ + s1 * rz);

                    Vector3 outN0 = new Vector3(c0 / rx, 0f, s0 / rz).Normalized();
                    Vector3 outN1 = new Vector3(c1 / rx, 0f, s1 / rz).Normalized();
                    Vector3 bevN0 = (outN0 + Vector3.Up).Normalized();
                    Vector3 bevN1 = (outN1 + Vector3.Up).Normalized();

                    float u0 = t0 * 1.8f, u1 = t1 * 1.8f;
                    // Top crown
                    curbAccum.AddQuad(cInT0, cInT1, cOutT1, cOutT0, new(u0, 0.25f), new(u1, 0.25f), new(u1, 0.55f), new(u0, 0.55f), Vector3.Up);
                    // Inner curb step lip down to sidewalk deck
                    curbAccum.AddQuadSmooth(cInB0, cInB1, cInT1, cInT0, new(u0, 0.15f), new(u1, 0.15f), new(u1, 0.25f), new(u0, 0.25f), -outN0, -outN1, -outN1, -outN0);
                    // Outer chamfered curb nose catching sunlight
                    curbAccum.AddQuadSmooth(cOutT0, cOutT1, cOutB1, cOutB0, new(u0, 0.55f), new(u1, 0.55f), new(u1, 0.65f), new(u0, 0.65f), bevN0, bevN1, bevN1, bevN0);
                    // Vertical street riser into asphalt gutter
                    curbAccum.AddQuadSmooth(cOutB0, cOutB1, cGutt1, cGutt0, new(u0, 0.65f), new(u1, 0.65f), new(u1, 0.95f), new(u0, 0.95f), outN0, outN1, outN1, outN0);
                }
                continue;
            }

            // Standard rectangular raised sidewalk deck slab (Y = +0.045m)
            DeckQuad(new(x0, deckY, z0), new(x1, deckY, z0), new(x1, deckY, z1), new(x0, deckY, z1), Vector3.Up);

            // Emit watertight vertical bevel skirts plunging to -0.065m so sculpted earth never exposes a gap under slabs!
            if (!HasRaisedAt(tile.Gx, tile.Gz - 1))
                DeckQuad(new(x1, -0.065f, z0), new(x0, -0.065f, z0), new(x0, deckY, z0), new(x1, deckY, z0), Vector3.Forward);
            if (!HasRaisedAt(tile.Gx, tile.Gz + 1))
                DeckQuad(new(x0, -0.065f, z1), new(x1, -0.065f, z1), new(x1, deckY, z1), new(x0, deckY, z1), Vector3.Back);
            if (!HasRaisedAt(tile.Gx - 1, tile.Gz))
                DeckQuad(new(x0, -0.065f, z0), new(x0, -0.065f, z1), new(x0, deckY, z1), new(x0, deckY, z0), Vector3.Left);
            if (!HasRaisedAt(tile.Gx + 1, tile.Gz))
                DeckQuad(new(x1, -0.065f, z1), new(x1, -0.065f, z0), new(x1, deckY, z0), new(x1, deckY, z1), Vector3.Right);

            // Emit sculpted 3D concrete curb stones on straight street edges (leave clean opening for StormDrain & BrokenCurb!)
            if (tile.CurbDir != KlamathCurbDir.None && !tile.IsBrokenCurbTile)
            {
                const float drainHalf = 0.54f;
                switch (tile.CurbDir)
                {
                    case KlamathCurbDir.South:
                        if (tile.HasStormDrain)
                        {
                            EmitCurbSegment(x0, cx - drainHalf, z1 - curbW, z1);
                            EmitCurbSegment(cx + drainHalf, x1, z1 - curbW, z1);
                        }
                        else EmitCurbSegment(x0, x1, z1 - curbW, z1);
                        break;
                    case KlamathCurbDir.North:
                        if (tile.HasStormDrain)
                        {
                            EmitCurbSegment(x0, cx - drainHalf, z0, z0 + curbW);
                            EmitCurbSegment(cx + drainHalf, x1, z0, z0 + curbW);
                        }
                        else EmitCurbSegment(x0, x1, z0, z0 + curbW);
                        break;
                    case KlamathCurbDir.West:
                        if (tile.HasStormDrain)
                        {
                            EmitCurbSegment(x0, x0 + curbW, z0, cz - drainHalf);
                            EmitCurbSegment(x0, x0 + curbW, cz + drainHalf, z1);
                        }
                        else EmitCurbSegment(x0, x0 + curbW, z0, z1);
                        break;
                    case KlamathCurbDir.East:
                        if (tile.HasStormDrain)
                        {
                            EmitCurbSegment(x1 - curbW, x1, z0, cz - drainHalf);
                            EmitCurbSegment(x1 - curbW, x1, cz + drainHalf, z1);
                        }
                        else EmitCurbSegment(x1 - curbW, x1, z0, z1);
                        break;
                }
            }
        }

        if (hasDeck)
        {
            deckSt.Index();
            deckSt.GenerateTangents();
            ArrayMesh deckMesh = _worldResources.Own(deckSt.Commit());

            _klamathSidewalkDeckShader ??= _resources.Own(new Shader { Code = KlamathSidewalkDeckShaderCode });
            var deckMat = _worldResources.Own(new ShaderMaterial { Shader = _klamathSidewalkDeckShader });
            BindKlamathStreetPbr(deckMat, "intact", "KlaStreet_FO4Sidewalk");
            BindKlamathStreetPbr(deckMat, "cracked", "KlaStreet_FO4SidewalkCracked");
            if (detailTex != null)
                deckMat.SetShaderParameter("detail_map", detailTex);
            deckMat.SetShaderParameter("shaft_hole_0", shaftHole0);
            deckMat.SetShaderParameter("shaft_hole_1", shaftHole1);

            terrainParent.AddChild(new MeshInstance3D
            {
                Name = "KlamathSidewalk_Deck2K",
                Mesh = deckMesh,
                MaterialOverride = deckMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
        }

        if (curbAccum.HasGeometry)
        {
            ArrayMesh curbMesh = _worldResources.Own(curbAccum.Commit(generateTangents: true));
            StandardMaterial3D curbMat = LoadKlamathWallPbrMaterial(
                "KlaStreet_FO4Curb",
                new Color(1.02f, 0.99f, 0.93f),
                roughnessScale: 0.94f,
                metallic: 0.0f,
                normalScale: 1.30f,
                useMetallicMap: false,
                specular: 0.09f,
                weatheringMode: 0f);

            terrainParent.AddChild(new MeshInstance3D
            {
                Name = "KlamathSidewalk_Curbs2K",
                Mesh = curbMesh,
                MaterialOverride = curbMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
        }

        // 3. Genuine Fallout 4 Sculpted 3D Street Kit MultiMesh Batches (Storm Drains, Manholes, Broken Curbs, Potholes, Rubble)
        if (streetPlan.StreetProps.Length > 0)
        {
            var solidBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
            var decalBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

            foreach (KlamathStreetPropPlacement sp in streetPlan.StreetProps)
            {
                string path = KlamathSceneryCatalog.StreetPropAsset(sp.Kind, sp.VariantSeed);
                if (LoadArroyoAsset(path) == null) continue;
                var dict = sp.Kind == KlamathStreetPropKind.PotholeDecal ? decalBatches : solidBatches;
                if (!dict.TryGetValue(path, out var list))
                    dict[path] = list = new List<Transform3D>();
                var basis = new Basis(Vector3.Up, sp.YawRadians).Scaled(Vector3.One * sp.Scale);
                float propY = sp.Kind switch
                {
                    KlamathStreetPropKind.Manhole => _klamathTerrainPlan!.SampleSurfaceHeight(sp.Position),
                    KlamathStreetPropKind.AsphaltChunk or KlamathStreetPropKind.ConcreteChunk =>
                        _klamathTerrainPlan!.SampleTerrainHeight(sp.Position) - 0.008f,
                    _ => 0f
                };
                list.Add(new Transform3D(basis, Point(sp.Position, propY)));
            }

            EmitKlamathStreetPropBatches(terrainParent, solidBatches, castShadow: true);
            EmitKlamathStreetPropBatches(terrainParent, decalBatches, castShadow: false);
        }
    }

    private void EmitKlamathStreetPropBatches(Node3D parent, Dictionary<string, List<Transform3D>> batches, bool castShadow)
    {
        foreach (var (assetPath, transforms) in batches)
        {
            if (transforms.Count == 0) continue;
            ArroyoAsset? asset = LoadArroyoAsset(assetPath);
            if (asset == null) continue;

            for (int pi = 0; pi < asset.Parts.Length; pi++)
            {
                ArroyoPart part = asset.Parts[pi];
                Mesh mesh = part.Mesh;
                // Clamp specular glare on imported glTF stone/asphalt meshes so rubble & broken curbs match terrain lighting
                if (mesh is ArrayMesh)
                {
                    Mesh? dup = null;
                    for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                    {
                        if (mesh.SurfaceGetMaterial(s) is BaseMaterial3D bm && bm.MetallicSpecular > 0.14f && bm.Metallic < 0.25f)
                        {
                            dup ??= _worldResources.Own((Mesh)mesh.Duplicate(false));
                            var matCopy = _worldResources.Own((BaseMaterial3D)bm.Duplicate());
                            matCopy.MetallicSpecular = 0.12f;
                            dup.SurfaceSetMaterial(s, matCopy);
                        }
                    }
                    if (dup != null) mesh = dup;
                }

                var mm = _worldResources.Own(new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = mesh,
                    InstanceCount = transforms.Count
                });
                for (int i = 0; i < transforms.Count; i++)
                    SetMultiMeshInstanceTransform(mm, i, transforms[i] * part.Transform);

                parent.AddChild(new MultiMeshInstance3D
                {
                    Name = $"{Path.GetFileNameWithoutExtension(assetPath)}_p{pi}",
                    Multimesh = mm,
                    MaterialOverride = part.Material,
                    CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off
                });
            }
        }
    }

    private void BuildKlamathInteriorFloorDecks(Node3D terrainParent, IReadOnlyList<PreviewFloor> floors, GroundPoint origin, Texture2D splatTex, Vector4 shaftHole0, Vector4 shaftHole1)
    {
        const string texDir = "res://Assets/Klamath/Downtown/Textures/";
        if (!ResourceLoader.Exists(texDir + "KlaFloor_DarkWoodPlanks_albedo.png")) return;

        _klamathInteriorFloorShader ??= _resources.Own(new Shader { Code = KlamathInteriorFloorShaderCode });
        float halfW = (float)(FalloutGrid.FloorWidth * 0.5);
        float halfD = (float)(FalloutGrid.FloorDepth * 0.5);

        void EmitDeck(string nodeName, IReadOnlyList<KlamathWoodFloorTile> tiles, string texPrefix, Color tint, float uvScale, float rough, float metal, float spec, bool perimAo)
        {
            if (tiles.Count == 0) return;
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            // Lookup neighbor hole flags so adjacent carpt29 tiles (e.g. Buckner NE under Golden Gecko Pelt ID 28!) merge cleanly into one organic floor crater!
            var holeSet = new HashSet<int>();
            foreach (KlamathWoodFloorTile wt in tiles)
                if (wt.CenterHole > 0) holeSet.Add(wt.Square);

            const int sub = 4;
            foreach (KlamathWoodFloorTile wt in tiles)
            {
                int gx = 99 - (wt.Square % 100);
                int gz = wt.Square / 100;
                if ((uint)gx >= KlamathTerrainBuilder.GridSize || (uint)gz >= KlamathTerrainBuilder.GridSize) continue;
                GroundPoint c = FalloutGrid.SquareCenter(wt.Square) - origin;
                float x0 = (float)c.X - halfW, x1 = (float)c.X + halfW;
                float z0 = (float)c.Z - halfD, z1 = (float)c.Z + halfD;
                float u0 = gx / (float)KlamathTerrainBuilder.GridSize, u1 = (gx + 1) / (float)KlamathTerrainBuilder.GridSize;
                float v0 = gz / (float)KlamathTerrainBuilder.GridSize, v1 = (gz + 1) / (float)KlamathTerrainBuilder.GridSize;

                float wNw = wt.Nw / 255f, wNe = wt.Ne / 255f, wSw = wt.Sw / 255f, wSe = wt.Se / 255f;
                float holeAmp = wt.CenterHole / 255f;
                bool isFullSolid = wt.Nw == 255 && wt.Ne == 255 && wt.Sw == 255 && wt.Se == 255 && wt.CenterHole == 0;
                int steps = isFullSolid ? 1 : sub;

                bool holeN = holeAmp > 0f && gz > 0 && holeSet.Contains((gz - 1) * 100 + (99 - gx));
                bool holeS = holeAmp > 0f && gz + 1 < KlamathTerrainBuilder.GridSize && holeSet.Contains((gz + 1) * 100 + (99 - gx));
                bool holeW = holeAmp > 0f && gx > 0 && holeSet.Contains(gz * 100 + (99 - (gx - 1)));
                bool holeE = holeAmp > 0f && gx + 1 < KlamathTerrainBuilder.GridSize && holeSet.Contains(gz * 100 + (99 - (gx + 1)));

                void V(float fx, float fz)
                {
                    float px = Mathf.Lerp(x0, x1, fx);
                    float pz = Mathf.Lerp(z0, z1, fz);
                    float su = Mathf.Lerp(u0, u1, fx);
                    float sv = Mathf.Lerp(v0, v1, fz);
                    float cov = Mathf.Lerp(Mathf.Lerp(wNw, wNe, fx), Mathf.Lerp(wSw, wSe, fx), fz);

                    float hole = 0f;
                    if (holeAmp > 0.01f)
                    {
                        // Organic elliptical floorboard breach ("broca") opening cleanly onto real Klamath desert dirt!
                        float dx = (fx - 0.5f) * (holeW && fx < 0.5f ? 0.55f : holeE && fx > 0.5f ? 0.55f : 1.0f);
                        float dz = (fz - 0.5f) * (holeN && fz < 0.5f ? 0.45f : holeS && fz > 0.5f ? 0.45f : 1.0f);
                        float dist = MathF.Sqrt(dx * dx + dz * dz) * 2.0f;
                        hole = Math.Clamp(1.0f - Math.Clamp((dist - 0.18f) / 0.68f, 0f, 1f), 0f, 1f) * holeAmp;
                    }

                    float baseTerrY = _klamathTerrainPlan?.SampleTerrainHeight(new GroundPoint(px, pz)) ?? 0f;
                    float y = isFullSolid ? MathF.Max(0.0055f, baseTerrY + 0.0055f) : MathF.Max(0.0045f, baseTerrY + 0.0055f);

                    st.SetNormal(Vector3.Up);
                    st.SetUV(new Vector2(px * uvScale, pz * uvScale));
                    st.SetUV2(new Vector2(su, sv));
                    st.SetColor(new Color(cov, hole, 0f, 1f));
                    st.AddVertex(new Vector3(px, y, pz));
                }

                for (int iz = 0; iz < steps; iz++)
                {
                    float fz0 = iz / (float)steps, fz1 = (iz + 1) / (float)steps;
                    for (int ix = 0; ix < steps; ix++)
                    {
                        float fx0 = ix / (float)steps, fx1 = (ix + 1) / (float)steps;
                        V(fx0, fz0); V(fx1, fz0); V(fx1, fz1);
                        V(fx0, fz0); V(fx1, fz1); V(fx0, fz1);
                    }
                }
            }
            st.Index();
            st.GenerateTangents();
            ArrayMesh mesh = _worldResources.Own(st.Commit());

            var mat = _worldResources.Own(new ShaderMaterial { Shader = _klamathInteriorFloorShader });
            mat.SetShaderParameter("albedo_tint", tint);
            mat.SetShaderParameter("uv_world_scale", uvScale);
            mat.SetShaderParameter("roughness_scale", rough);
            mat.SetShaderParameter("metallic_scale", metal);
            mat.SetShaderParameter("specular_val", spec);
            mat.SetShaderParameter("use_perimeter_ao", perimAo ? 1f : 0f);
            mat.SetShaderParameter("splat_map", splatTex);
            mat.SetShaderParameter("shaft_hole_0", shaftHole0);
            mat.SetShaderParameter("shaft_hole_1", shaftHole1);
            if (ResourceLoader.Exists($"{texDir}{texPrefix}_albedo.png"))
                mat.SetShaderParameter("albedo_tex", ResourceLoader.Load<Texture2D>($"{texDir}{texPrefix}_albedo.png"));
            if (ResourceLoader.Exists($"{texDir}{texPrefix}_normal.png"))
                mat.SetShaderParameter("normal_tex", ResourceLoader.Load<Texture2D>($"{texDir}{texPrefix}_normal.png"));
            if (ResourceLoader.Exists($"{texDir}{texPrefix}_orm.png"))
                mat.SetShaderParameter("orm_tex", ResourceLoader.Load<Texture2D>($"{texDir}{texPrefix}_orm.png"));

            terrainParent.AddChild(new MeshInstance3D
            {
                Name = nodeName,
                Mesh = mesh,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        var ironTiles = new List<KlamathWoodFloorTile>();
        for (int i = 0; i < floors.Count; i++)
        {
            string art = ArtName("art/tiles/tiles.lst", (int)(floors[i].Raw & 0xFFF));
            if (art.StartsWith("cmt", StringComparison.OrdinalIgnoreCase))
                ironTiles.Add(new KlamathWoodFloorTile(floors[i].Square, 255, 255, 255, 255, 0));
        }

        IReadOnlyList<KlamathWoodFloorTile> woodTiles = _klamathTerrainPlan?.WoodFloorTiles ?? Array.Empty<KlamathWoodFloorTile>();
        EmitDeck("KlamathFloor_DarkWood2K", woodTiles, "KlaFloor_DarkWoodPlanks",
            new Color(0.80f, 0.80f, 0.80f), uvScale: 0.44f, rough: 0.94f, metal: 0.0f, spec: 0.10f, perimAo: true);
        EmitDeck("KlamathFloor_ShackIron2K", ironTiles, "KlaFloor_ShackIronPlates",
            new Color(0.92f, 0.90f, 0.88f), uvScale: 0.48f, rough: 0.88f, metal: 0.62f, spec: 0.28f, perimAo: false);
    }
}
