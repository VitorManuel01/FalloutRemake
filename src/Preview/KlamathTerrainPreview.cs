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

uniform sampler2D asphalt_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D asphalt_dmg_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_dmg_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_dmg_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D sidewalk_crk_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D sidewalk_crk_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D sidewalk_crk_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform float world_uv_scale = 0.24;

varying vec3 v_world_pos;

float k_hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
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

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    vec2 wp = v_world_pos.xz;
    float n1 = k_vnoise(wp * 0.85) - 0.5;
    float n2 = k_vnoise(wp * 2.10 + 9.2) - 0.5;
    float macro = k_fbm(wp * 0.13);
    float mid_n = k_fbm(wp * 0.48 + vec2(4.1, 7.3));

    vec4 raw_splat = texture(splat_map, clamp(UV, vec2(0.0005), vec2(0.9995)));
    vec4 jit_splat = texture(splat_map, clamp(UV + vec2(n1, n2) * 0.0024, vec2(0.0005), vec2(0.9995)));
    vec4 det = texture(detail_map, clamp(UV, vec2(0.0005), vec2(0.9995)));

    // Anti-tiled dual-scale UVs for genuine Fallout 4 2K Asphalt & Cracked Concrete
    mat2 rot_uv = mat2(vec2(0.866, 0.500), vec2(-0.500, 0.866));
    vec2 uv_a1 = wp * 0.26;
    vec2 uv_a2 = (rot_uv * wp) * 0.17 + vec2(3.71, 6.13);
    float a_mix = smoothstep(0.26, 0.74, macro * 0.62 + mid_n * 0.38);

    vec3 a_intact_col = mix(texture(asphalt_albedo, uv_a1).rgb, texture(asphalt_albedo, uv_a2).rgb, a_mix * 0.58);
    vec3 a_intact_nrm = normalize(mix(texture(asphalt_normal, uv_a1).rgb * 2.0 - 1.0, texture(asphalt_normal, uv_a2).rgb * 2.0 - 1.0, a_mix * 0.55));
    vec3 a_intact_orm = mix(texture(asphalt_orm, uv_a1).rgb, texture(asphalt_orm, uv_a2).rgb, a_mix * 0.58);

    vec2 uv_ad1 = wp * 0.31 + vec2(1.13, 2.41);
    vec2 uv_ad2 = (rot_uv * wp) * 0.21 + vec2(5.19, 0.87);
    vec3 a_dmg_col = mix(texture(asphalt_dmg_albedo, uv_ad1).rgb, texture(asphalt_dmg_albedo, uv_ad2).rgb, a_mix * 0.55);
    vec3 a_dmg_nrm = normalize(mix(texture(asphalt_dmg_normal, uv_ad1).rgb * 2.0 - 1.0, texture(asphalt_dmg_normal, uv_ad2).rgb * 2.0 - 1.0, a_mix * 0.52));
    vec3 a_dmg_orm = mix(texture(asphalt_dmg_orm, uv_ad1).rgb, texture(asphalt_dmg_orm, uv_ad2).rgb, a_mix * 0.55);

    // Height-modulated organic fracture transition between asphalt/cracked concrete and frontier dirt!
    float height_edge = (a_dmg_orm.r - 0.5) * 0.34 + (mid_n - 0.5) * 0.26;
    float w_wood = smoothstep(0.35, 0.72, raw_splat.a);
    float w_sw_raw = clamp(jit_splat.g + height_edge * 0.55, 0.0, 1.0);
    float w_sidewalk = smoothstep(0.34, 0.62, w_sw_raw) * (1.0 - w_wood);
    float w_asph_raw = clamp(jit_splat.r + height_edge * 0.72, 0.0, 1.0);
    float w_asphalt = smoothstep(0.28, 0.56, w_asph_raw) * (1.0 - w_wood) * (1.0 - w_sidewalk);
    float w_garden = smoothstep(0.24, 0.62, jit_splat.b) * (1.0 - w_wood) * (1.0 - w_sidewalk) * (1.0 - w_asphalt);
    float w_dirt = max(0.0, 1.0 - (w_wood + w_sidewalk + w_asphalt + w_garden));

    // Base Oregon frontier dirt & tilled garden soil from Arroyo seamless 1024px layers
    vec2 uv = wp * world_uv_scale;
    vec3 dirt_tex = texture(albedo_layers, vec3(uv, 0.0)).rgb;
    vec3 path_tex = texture(albedo_layers, vec3(uv * 1.25, 1.0)).rgb;
    vec3 gard_tex = texture(albedo_layers, vec3(uv * 1.15, 2.0)).rgb;
    vec3 n_dirt = texture(normal_layers, vec3(uv, 0.0)).rgb * 2.0 - 1.0;
    vec3 n_gard = texture(normal_layers, vec3(uv * 1.15, 2.0)).rgb * 2.0 - 1.0;

    // 0. Oregon Frontier Dirt (gritty desaturated dusty taupe-gravel matching FO2 Klamath edg1000..edgs004: L~74..82, R/B~1.36!)
    vec3 dirt_raw = mix(dirt_tex, path_tex, 0.38);
    float dirt_luma = dot(dirt_raw, vec3(0.2126, 0.7152, 0.0722));
    vec3 dirt_desat = mix(dirt_raw, vec3(dirt_luma), 0.54);
    float pebble_grit = (k_vnoise(wp * 5.8) - 0.5) * 0.16 + (k_vnoise(wp * 13.5 + 3.1) - 0.5) * 0.09;
    vec3 dirt_col = dirt_desat * vec3(0.41, 0.39, 0.37) * mix(0.84, 1.12, macro) * (1.0 + pebble_grit);

    // 1. Genuine Fallout 4 2K Cracked Asphalt Road (deep charcoal-black L~29..34, R/B~1.01 with organic damage & gutter line)
    float dmg_w = clamp(det.r * 0.85 + smoothstep(0.52, 0.86, mid_n) * 0.30, 0.0, 1.0);
    vec3 asphalt_col = mix(a_intact_col, a_dmg_col, dmg_w) * vec3(1.10, 1.06, 0.99) * mix(0.86, 1.14, macro);
    vec3 asphalt_nrm = normalize(mix(a_intact_nrm, a_dmg_nrm, dmg_w));
    vec3 asph_orm = mix(a_intact_orm, a_dmg_orm, dmg_w);

    // Dusty gravel creeping into damaged asphalt edges & subtle weathered FO2 gutter edge stripe
    float edge_dust = smoothstep(0.45, 0.92, det.r) * smoothstep(0.42, 0.78, mid_n) * 0.28;
    float gutter_line = det.g * smoothstep(0.28, 0.72, mid_n * 0.7 + a_intact_orm.r * 0.3) * 0.26;
    float curb_ao = det.b;
    asphalt_col = mix(asphalt_col, dirt_col * 0.58, edge_dust + curb_ao * 0.12);
    asphalt_col = mix(asphalt_col, vec3(0.068, 0.068, 0.068), gutter_line);
    asphalt_col *= (1.0 - curb_ao * 0.44);
    // Crisp dark fractured asphalt lip right where asphalt dissolves into dirt
    float asph_fracture_rim = smoothstep(0.18, 0.48, w_asph_raw) * (1.0 - smoothstep(0.48, 0.72, w_asph_raw)) * (1.0 - w_sidewalk);
    asphalt_col *= (1.0 - asph_fracture_rim * 0.34);

    // 2. Crumbling Ground-Level Concrete Edge (curb20..35 transitions) using FO4 KlaStreet_FO4SidewalkCracked
    vec2 uv_sw1 = wp * 0.32;
    vec2 uv_sw2 = (rot_uv * wp) * 0.22 + vec2(2.3, 4.7);
    vec3 sw_col = mix(texture(sidewalk_crk_albedo, uv_sw1).rgb, texture(sidewalk_crk_albedo, uv_sw2).rgb, a_mix * 0.45);
    vec3 sw_nrm = normalize(mix(texture(sidewalk_crk_normal, uv_sw1).rgb * 2.0 - 1.0, texture(sidewalk_crk_normal, uv_sw2).rgb * 2.0 - 1.0, a_mix * 0.45));
    vec3 sw_orm = mix(texture(sidewalk_crk_orm, uv_sw1).rgb, texture(sidewalk_crk_orm, uv_sw2).rgb, a_mix * 0.45);
    sw_col *= vec3(1.03, 1.00, 0.94) * mix(0.86, 1.08, macro);
    sw_col = mix(sw_col, dirt_col * 0.72, smoothstep(0.46, 0.84, mid_n) * 0.26);

    // 3. Tilled Dark Garden Soil
    float furrow = sin(wp.x * 8.5 + k_vnoise(wp * 1.4) * 1.8) * 0.5 + 0.5;
    vec3 garden_col = gard_tex * vec3(0.42, 0.37, 0.31) * mix(0.74, 1.14, furrow);

    // 4. Interior wood fallback (covered by KlamathFloor_DarkWood2K deck at Y=+0.0045m)
    vec3 wood_col = vec3(0.018, 0.015, 0.013);

    vec3 albedo = dirt_col * w_dirt
        + asphalt_col * w_asphalt
        + sw_col * w_sidewalk
        + garden_col * w_garden
        + wood_col * w_wood;

    vec3 norm = normalize(
        n_dirt * (w_dirt + w_wood)
        + asphalt_nrm * w_asphalt
        + sw_nrm * w_sidewalk
        + n_gard * w_garden);

    float rough = 0.93 * w_dirt
        + clamp(asph_orm.g, 0.78, 0.98) * w_asphalt
        + clamp(sw_orm.g, 0.84, 0.98) * w_sidewalk
        + 0.94 * w_garden
        + 0.84 * w_wood;

    float ao = 1.0 * w_dirt
        + clamp(asph_orm.r * (1.0 - curb_ao * 0.36) * (1.0 - asph_fracture_rim * 0.25), 0.28, 1.0) * w_asphalt
        + clamp(sw_orm.r, 0.36, 1.0) * w_sidewalk
        + 0.90 * w_garden
        + 0.85 * w_wood;

    ALBEDO = albedo;
    NORMAL_MAP = norm * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = mix(1.16, 1.32, w_asphalt + w_sidewalk);
    ROUGHNESS = clamp(rough, 0.76, 0.99);
    AO = clamp(ao, 0.28, 1.0);
    AO_LIGHT_AFFECT = 0.62;
    METALLIC = 0.0;
    SPECULAR = mix(0.09, 0.13, w_asphalt);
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

varying vec3 v_world_pos;
varying vec2 v_splat_uv;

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
}

void fragment() {
    vec2 wp = v_world_pos.xz;
    // Keep narrow strip spacing crisp along X while jittering longitudinal board phase & blending non-periodic wear!
    float cell_rnd = flHash(floor(wp * vec2(0.44, 0.30)));
    vec2 uv1 = wp * uv_world_scale + vec2(0.0, cell_rnd * 0.67);
    vec2 uv2 = wp * uv_world_scale + vec2(0.5, 0.37 + cell_rnd * 0.29);

    float n_macro = flNoise(wp * 0.14);
    float n_wear = flNoise(wp * 0.42 + vec2(4.7, 9.1));
    float blend = smoothstep(0.32, 0.68, n_wear);

    vec3 col = mix(texture(albedo_tex, uv1).rgb, texture(albedo_tex, uv2).rgb, blend * 0.48) * albedo_tint.rgb;
    vec3 nrm = normalize(mix(texture(normal_tex, uv1).rgb * 2.0 - 1.0, texture(normal_tex, uv2).rgb * 2.0 - 1.0, blend * 0.45));
    vec3 orm = mix(texture(orm_tex, uv1).rgb, texture(orm_tex, uv2).rgb, blend * 0.48);

    // Localized dusty footpath scuffing + dark soot/oil puddles in post-war rooms
    float dust_path = smoothstep(0.56, 0.85, n_macro);
    float soot_spot = smoothstep(0.64, 0.88, flNoise(wp * 0.26 + vec2(12.4, 3.3)));
    col = mix(col, col * vec3(1.22, 1.18, 1.14) + vec3(0.008, 0.007, 0.006), dust_path * 0.36);
    col *= (1.0 - soot_spot * 0.38);

    float edge_ao = 1.0;
    if (use_perimeter_ao > 0.5) {
        float w_in = texture(splat_map, clamp(v_splat_uv, vec2(0.0005), vec2(0.9995))).a;
        edge_ao = mix(0.52, 1.0, smoothstep(0.35, 0.92, w_in));
        col *= edge_ao;
    }

    ALBEDO = col;
    NORMAL_MAP = nrm * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = normal_strength;
    AO = orm.r * edge_ao * (1.0 - soot_spot * 0.22);
    AO_LIGHT_AFFECT = 0.62;
    ROUGHNESS = clamp(orm.g * roughness_scale + dust_path * 0.06, 0.62, 0.98);
    METALLIC = orm.b * metallic_scale;
    SPECULAR = specular_val;
}
";

    private Shader? _klamathTerrainShader;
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
        if (_layout == null || _campaign == null || _map == null || !KlamathSceneryCatalog.IsKlamathDowntownMap(_campaign.CurrentMap))
            return;
        if (!EnsureArroyoTerrainTextures())
            return;

        MapLayer? layer = _map.Prefix.Layers.FirstOrDefault(l => l.Elevation == _layout.Elevation);
        _klamathTerrainPlan = KlamathTerrainBuilder.Build(
            _campaign.CurrentMap,
            layer,
            _layout.Floors,
            _layout.Origin,
            id => ArtName("art/tiles/tiles.lst", id));

        if (_klamathTerrainPlan.Indices.Length == 0)
            return;

        _klamathTerrainShader ??= _resources.Own(new Shader { Code = KlamathTerrainShaderCode });

        // Build main seamless ground ArrayMesh
        int vCount = _klamathTerrainPlan.Positions.Length / 3;
        var verts = new Vector3[vCount];
        var norms = new Vector3[vCount];
        var uvs = new Vector2[vCount];
        for (int i = 0; i < vCount; i++)
        {
            verts[i] = new Vector3(_klamathTerrainPlan.Positions[i * 3], _klamathTerrainPlan.Positions[i * 3 + 1], _klamathTerrainPlan.Positions[i * 3 + 2]);
            norms[i] = new Vector3(_klamathTerrainPlan.Normals[i * 3], _klamathTerrainPlan.Normals[i * 3 + 1], _klamathTerrainPlan.Normals[i * 3 + 2]);
            uvs[i] = new Vector2(_klamathTerrainPlan.SplatUvs[i * 2], _klamathTerrainPlan.SplatUvs[i * 2 + 1]);
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Tangent] = _klamathTerrainPlan.Tangents;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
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

        BindKlamathStreetPbr(mat, "asphalt", "KlaStreet_FO4Asphalt");
        BindKlamathStreetPbr(mat, "asphalt_dmg", "KlaStreet_FO4AsphaltDamaged");
        BindKlamathStreetPbr(mat, "sidewalk_crk", "KlaStreet_FO4SidewalkCracked");

        _klamathTerrain = new MeshInstance3D
        {
            Name = "KlamathShadedTerrain",
            Mesh = mainMesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        _world.AddChild(_klamathTerrain);

        // Wide outer frontier dirt skirt below Y=-0.04 so edges outside tile bounds never show void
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
            Position = new Vector3(-20f, -0.045f, -25f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        _klamathTerrain.AddChild(skirt);

        // Build raised 3D Fallout 4 concrete sidewalks, sculpted beveled curbs, quarter-ellipse rounded corners & street details
        // strictly as children of _klamathTerrain so [O] Original Floor toggle hides/restores them atomically!
        if (streetPlan != null)
            BuildKlamathSidewalkAndCurbKit(_klamathTerrain, streetPlan, detailTex);

        // Emit precision 2K PBR Interior Floor Decks (tp153..164 DarkWoodPlanks & cmt1000..8000 ShackIronPlates)
        BuildKlamathInteriorFloorDecks(_klamathTerrain, _layout.Floors, _layout.Origin, splatTex);

        GD.Print($"KLAMATH_TERRAIN_OK: {_klamathTerrainPlan.TileCount} floor tiles, {_klamathTerrainPlan.RoofTileCount} roof tiles across {_klamathTerrainPlan.RoofClusters.Length} buildings.");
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

    private void BuildKlamathSidewalkAndCurbKit(Node3D terrainParent, KlamathStreetPlan streetPlan, ImageTexture? detailTex)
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
            curbAccum.AddChamferedBox(x0, x1, -0.005f, curbTopY, z0, z1, bevel: bevel, uvScale: curbUv, emitBottom: false);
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
                    Vector3 cGutt0 = new(pivX + c0 * rx, -0.005f, pivZ + s0 * rz);
                    Vector3 cGutt1 = new(pivX + c1 * rx, -0.005f, pivZ + s1 * rz);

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

            // Emit clean vertical bevel skirts on exposed outer edges (where no adjacent raised sidewalk tile sits)
            if (!HasRaisedAt(tile.Gx, tile.Gz - 1))
                DeckQuad(new(x1, 0f, z0), new(x0, 0f, z0), new(x0, deckY, z0), new(x1, deckY, z0), Vector3.Forward);
            if (!HasRaisedAt(tile.Gx, tile.Gz + 1))
                DeckQuad(new(x0, 0f, z1), new(x1, 0f, z1), new(x1, deckY, z1), new(x0, deckY, z1), Vector3.Back);
            if (!HasRaisedAt(tile.Gx - 1, tile.Gz))
                DeckQuad(new(x0, 0f, z0), new(x0, 0f, z1), new(x0, deckY, z1), new(x0, deckY, z0), Vector3.Left);
            if (!HasRaisedAt(tile.Gx + 1, tile.Gz))
                DeckQuad(new(x1, 0f, z1), new(x1, 0f, z0), new(x1, deckY, z0), new(x1, deckY, z1), Vector3.Right);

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
                list.Add(new Transform3D(basis, Point(sp.Position, 0f)));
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
                    mm.SetInstanceTransform(i, transforms[i] * part.Transform);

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

    private void BuildKlamathInteriorFloorDecks(Node3D terrainParent, IReadOnlyList<PreviewFloor> floors, GroundPoint origin, Texture2D splatTex)
    {
        const string texDir = "res://Assets/Klamath/Downtown/Textures/";
        if (!ResourceLoader.Exists(texDir + "KlaFloor_DarkWoodPlanks_albedo.png")) return;

        _klamathInteriorFloorShader ??= _resources.Own(new Shader { Code = KlamathInteriorFloorShaderCode });
        float halfW = (float)(FalloutGrid.FloorWidth * 0.5);
        float halfD = (float)(FalloutGrid.FloorDepth * 0.5);

        void EmitDeck(string nodeName, List<PreviewFloor> tiles, string texPrefix, Color tint, float uvScale, float rough, float metal, float spec, bool perimAo)
        {
            if (tiles.Count == 0) return;
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            const float y = 0.0045f;
            foreach (PreviewFloor f in tiles)
            {
                int gx = 99 - (f.Square % 100);
                int gz = f.Square / 100;
                if ((uint)gx >= KlamathTerrainBuilder.GridSize || (uint)gz >= KlamathTerrainBuilder.GridSize) continue;
                GroundPoint c = FalloutGrid.SquareCenter(f.Square) - origin;
                float x0 = (float)c.X - halfW, x1 = (float)c.X + halfW;
                float z0 = (float)c.Z - halfD, z1 = (float)c.Z + halfD;
                float u0 = gx / (float)KlamathTerrainBuilder.GridSize, u1 = (gx + 1) / (float)KlamathTerrainBuilder.GridSize;
                float v0 = gz / (float)KlamathTerrainBuilder.GridSize, v1 = (gz + 1) / (float)KlamathTerrainBuilder.GridSize;

                void V(float px, float pz, float su, float sv)
                {
                    st.SetNormal(Vector3.Up);
                    st.SetUV(new Vector2(px * uvScale, pz * uvScale));
                    st.SetUV2(new Vector2(su, sv));
                    st.AddVertex(new Vector3(px, y, pz));
                }
                V(x0, z0, u0, v0); V(x1, z0, u1, v0); V(x1, z1, u1, v1);
                V(x0, z0, u0, v0); V(x1, z1, u1, v1); V(x0, z1, u0, v1);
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

        var woodTiles = new List<PreviewFloor>();
        var ironTiles = new List<PreviewFloor>();
        for (int i = 0; i < floors.Count; i++)
        {
            string art = ArtName("art/tiles/tiles.lst", (int)(floors[i].Raw & 0xFFF));
            if (art.StartsWith("tp", StringComparison.OrdinalIgnoreCase)
                || art.StartsWith("capb", StringComparison.OrdinalIgnoreCase)
                || art.StartsWith("carpt3", StringComparison.OrdinalIgnoreCase))
                woodTiles.Add(floors[i]);
            else if (art.StartsWith("cmt", StringComparison.OrdinalIgnoreCase))
                ironTiles.Add(floors[i]);
        }

        EmitDeck("KlamathFloor_DarkWood2K", woodTiles, "KlaFloor_DarkWoodPlanks",
            new Color(0.80f, 0.80f, 0.80f), uvScale: 0.44f, rough: 0.94f, metal: 0.0f, spec: 0.10f, perimAo: true);
        EmitDeck("KlamathFloor_ShackIron2K", ironTiles, "KlaFloor_ShackIronPlates",
            new Color(0.92f, 0.90f, 0.88f), uvScale: 0.48f, rough: 0.88f, metal: 0.62f, spec: 0.28f, perimAo: false);
    }
}
