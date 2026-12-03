using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Full 3-elevation 3D presentation for Klamath Toxic Caves (<c>maps/klatoxcv.map</c>, Map 12):
/// <list type="bullet">
///   <item><b>Elevation 0 (Sculpted 3D Cave Remake Architecture):</b> single continuous strictly-flat (<c>Y = 0</c>)
///   4x4-subdivided PBR cave floor mesh (zero overlapping floor decals or white jagged fringes), reusable
///   Blender-sculpted 100% solid double-sided 3D rock cliffs (<c>CaveKit_CliffWall_A/B/C</c>, <c>CaveKit_CliffCorner_A/B</c>)
///   and foreground cutaway rims (<c>CaveKit_CliffRim_A/B</c>, <c>CaveKit_CliffRimCorner</c>) aligned physically 1:1
///   to <c>klatoxcv.map</c> wall boundaries (zero invisible walls, zero pass-through walls), sculpted 3D ribbed
///   corrugated steel &amp; timber mine bulkhead (<c>CaveKit_MineBulkhead</c>) with gooseneck lamp and animated wooden
///   door, wall-hugging FO4 cave depth props, seamless glowing radioactive goo pools, and 100% physical FO4 3D props
///   with pixel-accurate Layer-4 mesh picking (<c>RegisterKlamath3DPickForAsset</c>) and synchronized 3D navigation
///   footprint blockers (<c>RegisterKlamath3DFootprintBlockers</c>);</item>
///   <item><b>Elevations 1 &amp; 2:</b> preserved cleanly until their dedicated elevation passes.</item>
/// </list>
/// </summary>
public partial class TemplePreview
{
    private const string KlamathToxicE0FloorShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D cave_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D cave_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D cave_orm : filter_linear_mipmap, repeat_enable;

uniform sampler2D mouth_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D mouth_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D mouth_orm : filter_linear_mipmap, repeat_enable;

uniform sampler2D rock_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D rock_normal : hint_normal, filter_linear_mipmap, repeat_enable;

uniform float use_authored_splat = 0.0;
uniform sampler2D authored_splat_map : filter_linear, repeat_disable;
uniform vec4 authored_splat_bounds = vec4(-50.0, -50.0, 50.0, 50.0);

varying vec3 v_world_pos;
varying vec4 v_vcol;

// Purely continuous C-infinity multi-directional wave fields (ZERO floor/fract grid cells, ZERO square seams!)
float ktx_wave_macro(vec2 p) {
    float a = sin(p.x * 0.31 + p.y * 0.19 + 0.8) * cos(p.y * 0.27 - p.x * 0.14 + 1.4);
    float b = sin(p.x * 0.59 - p.y * 0.43 + 2.1) * cos(p.x * 0.23 + p.y * 0.53 - 0.6);
    float c = sin(p.x * 1.07 + p.y * 0.89 - 1.3) * 0.45;
    return clamp(0.5 + a * 0.28 + b * 0.20 + c * 0.11, 0.0, 1.0);
}

float ktx_wave_stone(vec2 p) {
    // Domain-warped continuous organic stone strata (guaranteed smooth curved patches, never rectangular!)
    vec2 w = vec2(
        sin(p.x * 0.24 + p.y * 0.37 + 1.1) + 0.5 * cos(p.y * 0.51 - p.x * 0.18 + 2.3),
        cos(p.x * 0.33 - p.y * 0.26 - 0.7) + 0.5 * sin(p.x * 0.47 + p.y * 0.21 + 0.4));
    vec2 q = p + w * 1.45;
    float s1 = sin(q.x * 0.29 + q.y * 0.17 + 0.5) * cos(q.y * 0.31 - q.x * 0.22 + 1.8);
    float s2 = sin(q.x * 0.63 - q.y * 0.52 + 2.7) * cos(q.x * 0.38 + q.y * 0.61 - 1.2);
    float s3 = sin(q.x * 1.31 + q.y * 1.13 + 0.3) * 0.35;
    return clamp(0.5 + s1 * 0.34 + s2 * 0.24 + s3 * 0.12, 0.0, 1.0);
}

float ktx_wave_grit(vec2 p) {
    float g1 = sin(p.x * 3.1 + p.y * 2.3) * cos(p.y * 2.9 - p.x * 1.7);
    float g2 = sin(p.x * 6.7 - p.y * 5.4 + 1.1) * 0.5;
    return clamp(0.5 + g1 * 0.32 + g2 * 0.18, 0.0, 1.0);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_vcol = COLOR;
}

void fragment() {
    vec2 wp = v_world_pos.xz;
    mat2 rot_uv = mat2(vec2(0.866, 0.500), vec2(-0.500, 0.866));
    vec2 uv1 = wp * 0.42;
    vec2 uv2 = (rot_uv * wp) * 0.23 + vec2(3.7, 1.9);

    float macro = ktx_wave_macro(wp);
    float grit = ktx_wave_grit(wp);

    // 1. Base subterranean damp rocky cave floor: dusty Fallout wasteland ochre-taupe earth (FO4 cavefloormud01)
    vec3 cave_a = mix(texture(cave_albedo, uv1).rgb, texture(cave_albedo, uv2).rgb, 0.38);
    float cave_luma = dot(cave_a, vec3(0.299, 0.587, 0.114));
    vec3 cave_dusty = mix(vec3(cave_luma), cave_a, 0.66);
    vec3 cave_n = normalize(mix(
        texture(cave_normal, uv1).rgb * 2.0 - 1.0,
        texture(cave_normal, uv2).rgb * 2.0 - 1.0,
        0.36));
    vec3 cave_o = texture(cave_orm, uv1).rgb;

    vec3 col = cave_dusty * vec3(1.10, 1.02, 0.90) * mix(0.85, 1.15, macro) * mix(0.92, 1.08, grit);
    vec3 nrm = cave_n;
    float rough = clamp(cave_o.g * 0.86 + 0.14, 0.78, 0.95);
    float ao = clamp(cave_o.r, 0.62, 1.0);

    // 1b. Branchless organic FO4 limestone bedrock patches blended smoothly into cave dirt (ZERO square tile cutoffs!)
    float stone_field = ktx_wave_stone(wp) * 0.82 + grit * 0.18;
    float w_stone = smoothstep(0.46, 0.74, stone_field) * (1.0 - v_vcol.g * 0.55);
    vec3 st_a = mix(texture(rock_albedo, wp * 0.38).rgb, texture(rock_albedo, (rot_uv * wp) * 0.23 + vec2(1.4, 5.2)).rgb, 0.40);
    vec3 st_n = normalize(mix(
        texture(rock_normal, wp * 0.38).rgb * 2.0 - 1.0,
        texture(rock_normal, (rot_uv * wp) * 0.23 + vec2(1.4, 5.2)).rgb * 2.0 - 1.0,
        0.36));
    vec3 stone_col = st_a * vec3(1.02, 1.01, 0.98) * mix(0.88, 1.14, grit);
    col = mix(col, stone_col, w_stone * 0.84);
    nrm = normalize(mix(nrm, st_n, w_stone * 0.90));
    rough = mix(rough, 0.74, w_stone * 0.80);

    // 2. West cave mouth sunlit sandy gravel transition (branchless smooth radial COLOR.r — ZERO square seams!)
    float w_mouth = smoothstep(0.06, 0.90, v_vcol.r + (macro - 0.5) * 0.38);
    vec3 m_a = mix(texture(mouth_albedo, wp * 0.44).rgb, cave_dusty, 0.52);
    vec3 m_n = normalize(mix(texture(mouth_normal, wp * 0.44).rgb * 2.0 - 1.0, cave_n, 0.48));
    vec3 sand_col = m_a * vec3(1.16, 1.04, 0.84) * mix(0.88, 1.12, macro);
    col = mix(col, sand_col, w_mouth * 0.85);
    nrm = normalize(mix(nrm, m_n, w_mouth));
    rough = mix(rough, 0.90, w_mouth);

    // 3. Slick wet dark mud & toxic green residue halo inside sunken Radioactive Goo basins (COLOR.g)
    float w_wet = clamp(v_vcol.g * (0.78 + 0.36 * grit), 0.0, 1.0);
    vec3 wet_col = col * vec3(0.46, 0.60, 0.40) + vec3(0.015, 0.055, 0.010) * w_wet;
    col = mix(col, wet_col, w_wet * 0.86);
    rough = mix(rough, 0.22, w_wet * 0.85);

    // 4. Optional Layer-2 authored splatmap brush overlay (A = authored mask, R = sand, G = wet mud, B = limestone rock, RGB=0 = pure cave dirt)
    if (use_authored_splat > 0.5) {
        vec2 span = max(authored_splat_bounds.zw - authored_splat_bounds.xy, vec2(0.001));
        vec2 sp_uv = (wp - authored_splat_bounds.xy) / span;
        if (sp_uv.x >= 0.0 && sp_uv.x <= 1.0 && sp_uv.y >= 0.0 && sp_uv.y <= 1.0) {
            vec4 sp = texture(authored_splat_map, sp_uv);
            float mask = clamp(sp.a, 0.0, 1.0);
            if (mask > 0.002) {
                vec3 dirt_col = cave_dusty * vec3(1.10, 1.02, 0.90) * mix(0.85, 1.15, macro) * mix(0.92, 1.08, grit);
                float dirt_rough = clamp(cave_o.g * 0.86 + 0.14, 0.78, 0.95);
                vec3 p_col = dirt_col;
                vec3 p_nrm = cave_n;
                float p_rough = dirt_rough;
                float p_wet = 0.0;

                float r_w = clamp(sp.r, 0.0, 1.0);
                float g_w = clamp(sp.g, 0.0, 1.0);
                float b_w = clamp(sp.b, 0.0, 1.0);

                p_col = mix(p_col, stone_col, b_w);
                p_nrm = normalize(mix(p_nrm, st_n, b_w));
                p_rough = mix(p_rough, 0.74, b_w);

                p_col = mix(p_col, sand_col, r_w);
                p_nrm = normalize(mix(p_nrm, m_n, r_w));
                p_rough = mix(p_rough, 0.90, r_w);

                vec3 painted_wet = p_col * vec3(0.46, 0.60, 0.40) + vec3(0.015, 0.055, 0.010) * g_w;
                p_col = mix(p_col, painted_wet, g_w * 0.90);
                p_rough = mix(p_rough, 0.22, g_w * 0.90);
                p_wet = g_w;

                col = mix(col, p_col, mask);
                nrm = normalize(mix(nrm, p_nrm, mask));
                rough = mix(rough, p_rough, mask);
                w_wet = mix(w_wet, p_wet, mask);
            }
        }
    }

    ALBEDO = col;
    NORMAL_MAP = nrm * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = 1.90;
    ROUGHNESS = rough;
    METALLIC = 0.0;
    SPECULAR = mix(0.36, 0.76, w_wet);
    AO = ao;
}
";

    /// <summary>
    /// Triplanar world-space PBR shader for the continuous Blender-sculpted Elevation 0 organic cavern volume
    /// (<c>CaveE0_SculptedCavern.glb</c>): uses the exact Fallout 4 Toxic Caves mod <c>cavewall01</c>,
    /// <c>commonwealthrockslab01cave</c>, and <c>cavefloormud01</c> albedo + true Whiteout triplanar normal maps
    /// on steep near-90° excavated curved walls, damp toxic moss near goo pools, seamless continuous subterranean
    /// exterior roof texture (zero black top strip!), and integrated Fallout 2 egg-shaped player <c>WallCutout</c>.
    /// </summary>
    private const string KlamathToxicE0CavernShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D wall_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D wall_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D rock_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D rock_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D mud_albedo : source_color, filter_linear_mipmap, repeat_enable;

uniform float cutout_active = 0.0;
uniform vec3 cutout_player_pos = vec3(0.0);
uniform vec3 cutout_cam_dir = vec3(0.0, 0.7, 0.7);
uniform vec3 cutout_cam_right = vec3(1.0, 0.0, 0.0);
uniform vec3 cutout_cam_up = vec3(0.0, 0.7, -0.7);

varying vec3 v_world_pos;
varying vec3 v_world_nrm;
varying vec4 v_vcol;

float c_bayer8x8(vec2 p) {
    int x = int(floor(p.x)) & 7;
    int y = int(floor(p.y)) & 7;
    int z = x ^ y;
    int b = ((((y & 1) << 1) | (z & 1)) << 4)
          | (((y & 2) | ((z & 2) >> 1)) << 2)
          | (((y & 4) >> 1) | ((z & 4) >> 2));
    return (float(b) + 0.5) / 64.0;
}

float c_hash(vec2 p) {
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 34.23);
    return fract(p.x * p.y);
}

float c_noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(c_hash(i), c_hash(i + vec2(1.0, 0.0)), f.x),
        mix(c_hash(i + vec2(0.0, 1.0)), c_hash(i + vec2(1.0, 1.0)), f.x),
        f.y);
}

vec3 sample_triplanar_col(sampler2D tex, vec3 wp, vec3 w, vec2 scale_hv) {
    vec3 cx = texture(tex, vec2(wp.z * scale_hv.x, wp.y * scale_hv.y)).rgb;
    vec3 cy = texture(tex, wp.xz * scale_hv.x).rgb;
    vec3 cz = texture(tex, vec2(wp.x * scale_hv.x, wp.y * scale_hv.y)).rgb;
    return cx * w.x + cy * w.y + cz * w.z;
}

vec3 sample_triplanar_nrm(sampler2D ntex, vec3 wp, vec3 wn, vec3 w, vec2 scale_hv, float strength) {
    vec3 tx = (texture(ntex, vec2(wp.z * scale_hv.x, wp.y * scale_hv.y)).xyz * 2.0 - 1.0) * vec3(strength, strength, 1.0);
    vec3 ty = (texture(ntex, wp.xz * scale_hv.x).xyz * 2.0 - 1.0) * vec3(strength, strength, 1.0);
    vec3 tz = (texture(ntex, vec2(wp.x * scale_hv.x, wp.y * scale_hv.y)).xyz * 2.0 - 1.0) * vec3(strength, strength, 1.0);
    vec3 wnx = normalize(vec3(wn.x, wn.y + tx.y, wn.z + tx.x));
    vec3 wny = normalize(vec3(wn.x + ty.x, wn.y, wn.z + ty.y));
    vec3 wnz = normalize(vec3(wn.x + tz.x, wn.y + tz.y, wn.z));
    return normalize(wnx * w.x + wny * w.y + wnz * w.z);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_nrm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    v_vcol = COLOR;
}

void fragment() {
    // Integrated Fallout 2 circular/egg visibility cutout ONLY when foreground steep cave wall occludes the player
    if (cutout_active > 0.5) {
        vec3 pass_cam_dir = normalize(INV_VIEW_MATRIX[2].xyz);
        if (dot(pass_cam_dir, cutout_cam_dir) > 0.985) {
            float body_y = clamp(v_world_pos.y, cutout_player_pos.y - 0.95, cutout_player_pos.y + 0.95);
            vec3 closest_body_pt = vec3(cutout_player_pos.x, body_y, cutout_player_pos.z);
            float depth = dot(v_world_pos - closest_body_pt, cutout_cam_dir);
            if (depth > 0.06) {
                vec3 rel = v_world_pos - cutout_player_pos;
                float dx = dot(rel, cutout_cam_right);
                float dy = dot(rel, cutout_cam_up);
                float egg_y = dy / 1.75;
                float egg_w = 1.48 * (1.0 - 0.12 * clamp(egg_y, -0.4, 1.0));
                float oval = length(vec2(dx / egg_w, egg_y));
                if (oval < 1.12) {
                    float depth_fade = smoothstep(0.06, 0.20, depth);
                    float hole = (1.0 - smoothstep(0.84, 1.10, oval)) * depth_fade;
                    if (hole > 0.98 || hole > c_bayer8x8(FRAGCOORD.xy)) {
                        discard;
                    }
                }
            }
        }
    }

    vec3 wn = normalize(v_world_nrm);
    vec3 tw = pow(abs(wn), vec3(4.0));
    tw /= max(tw.x + tw.y + tw.z, 0.0001);

    float macro = c_noise(v_world_pos.xz * 0.20) * 0.62 + c_noise(v_world_pos.xz * 0.52 + 3.1) * 0.38;
    // Vertical carved excavation striations along steep walls (enhances dug-earth depth from FO2 reference!)
    float carve_v = c_noise(vec2((v_world_pos.x + v_world_pos.z) * 1.85, v_world_pos.y * 0.42));
    float micro = c_noise(v_world_pos.xz * 2.9 + v_world_pos.y * 1.7);

    // 1. Authentic FO4 Toxic Caves mod excavated wasteland khaki-ochre cave earth (cavewall01_d + cavewall01_n!)
    //    Mildly desaturated from dark reddish-chocolate mud into natural dusty Fallout 2/4 subterranean earth!
    vec2 wall_scale = vec2(0.52, 0.42);
    vec3 wall_raw = sample_triplanar_col(wall_albedo, v_world_pos, tw, wall_scale);
    float wall_luma = dot(wall_raw, vec3(0.299, 0.587, 0.114));
    vec3 wall_tex = mix(vec3(wall_luma), wall_raw, 0.64);
    vec3 wall_wn  = sample_triplanar_nrm(wall_normal, v_world_pos, wn, tw, wall_scale, 1.65);
    vec3 wall_col = wall_tex * vec3(1.80, 1.66, 1.44) * mix(0.80, 1.20, carve_v) * mix(0.86, 1.14, macro);

    // 2. Authentic FO4 commonwealthrockslab01cave weathered limestone rock strata protruding from carved earth!
    vec2 rock_scale = vec2(0.36, 0.36);
    vec3 rock_tex = sample_triplanar_col(rock_albedo, v_world_pos, tw, rock_scale);
    vec3 rock_wn  = sample_triplanar_nrm(rock_normal, v_world_pos, wn, tw, rock_scale, 1.70);
    vec3 rock_col = rock_tex * vec3(1.18, 1.15, 1.10) * mix(0.84, 1.16, micro);

    // Blend BOTH sculpted vertex rock protrusions (COLOR.r) AND natural horizontal/diagonal limestone strata bands!
    float strata = c_noise(vec2((v_world_pos.x - v_world_pos.z) * 0.46, v_world_pos.y * 1.15)) * 0.62
                 + c_noise(vec2(v_world_pos.x * 0.95 + v_world_pos.z * 0.72, v_world_pos.y * 2.1)) * 0.38;
    float wall_steep = 1.0 - smoothstep(0.35, 0.78, abs(wn.y));
    float rock_w = clamp(max(v_vcol.r * (0.78 + 0.42 * micro), smoothstep(0.46, 0.74, strata) * wall_steep * 0.85), 0.0, 1.0);
    vec3 col = mix(wall_col, rock_col, rock_w * 0.82);
    vec3 final_wn = normalize(mix(wall_wn, rock_wn, rock_w * 0.84));
    float rough = mix(0.90, 0.78, rock_w);

    // 3. Soft wall-foot earth transition so steep walls seat organically into the FO4 cavefloormud01 floor!
    float foot_blend = 1.0 - smoothstep(0.0, 0.42, v_world_pos.y);
    vec3 mud_raw = sample_triplanar_col(mud_albedo, v_world_pos, tw, vec2(0.42, 0.42));
    float mud_luma = dot(mud_raw, vec3(0.299, 0.587, 0.114));
    vec3 mud_tex = mix(vec3(mud_luma), mud_raw, 0.66);
    col = mix(col, mud_tex * vec3(1.10, 1.02, 0.90), foot_blend * 0.56);

    // 4. Damp dark moss & toxic moisture stain on steep walls near Radioactive Goo pools (COLOR.g)
    float moss_w = clamp(v_vcol.g * (0.68 + 0.55 * micro), 0.0, 1.0);
    if (moss_w > 0.001) {
        vec3 moss_col = col * vec3(0.56, 0.86, 0.46) + vec3(0.015, 0.055, 0.012) * moss_w;
        col = mix(col, moss_col, moss_w * 0.76);
        rough = mix(rough, 0.38, moss_w * 0.72);
    }

    // 5. Balanced carved furrow & wall-foot crevice AO (COLOR.b — preserves crisp FO4 rock & excavated clay detail!)
    float geom_ao = clamp(v_vcol.b, 0.54, 1.0);
    col *= mix(0.74, 1.10, geom_ao);

    // 6. SEAMLESS CONTINUOUS EXTERIOR ROOF / SUBTERRANEAN EARTH CONTINUITY (COLOR.a -> ZERO pitch-black top!)
    // Uses dusty desaturated FO4 cavewall01 + rockslab + cavefloormud01 darkened cleanly into the surrounding earth mass!
    float roof_w = smoothstep(0.08, 0.90, v_vcol.a);
    if (roof_w > 0.001) {
        vec3 roof_tex = mix(mix(wall_tex, mud_tex, 0.40), rock_tex, 0.24);
        vec3 roof_col = roof_tex * vec3(0.58, 0.54, 0.48) * mix(0.84, 1.16, macro) * mix(0.90, 1.10, micro);
        col = mix(col, roof_col, roof_w);
        final_wn = normalize(mix(final_wn, mix(wn, wall_wn, 0.62), roof_w));
        rough = mix(rough, 0.94, roof_w);
    }

    NORMAL = normalize((VIEW_MATRIX * vec4(final_wn, 0.0)).xyz);
    ALBEDO = col;
    ROUGHNESS = rough;
    METALLIC = 0.0;
    SPECULAR = mix(0.28, 0.54, moss_w);
    AO = mix(geom_ao, 0.60, roof_w * 0.60);
}
";

    private const string KlamathToxicGooRiverShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec3 deep_color : source_color = vec3(0.05, 0.26, 0.03);
uniform vec3 slime_color : source_color = vec3(0.20, 0.74, 0.09);
uniform vec3 bubble_color : source_color = vec3(0.56, 1.00, 0.18);

varying vec3 v_world_pos;

float g_hash(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

float g_noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(g_hash(i), g_hash(i + vec2(1.0, 0.0)), f.x),
        mix(g_hash(i + vec2(0.0, 1.0)), g_hash(i + vec2(1.0, 1.0)), f.x),
        f.y);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float dist_raw = length(p);
    // Strict pre-warp radial boundary guard guarantees ALPHA == 0 before ANY quad edge (ZERO square seams!)
    float radial_guard = smoothstep(0.95, 0.56, dist_raw);
    if (radial_guard < 0.01) discard;

    vec2 wp = v_world_pos.xz;
    vec2 warp = vec2(
        g_noise(wp * 1.45 + vec2(TIME * 0.10, -TIME * 0.08)) - 0.5,
        g_noise(wp * 1.45 + vec2(5.7 - TIME * 0.09, 3.1 + TIME * 0.11)) - 0.5);
    float edge_warp = (g_noise(wp * 1.8 + warp * 0.9) - 0.5) * 0.34;
    float r = dist_raw + edge_warp;
    float mask = smoothstep(0.92, 0.24, r) * radial_guard;
    if (mask < 0.025) discard;

    vec2 swp = wp + warp * 0.72;
    float flow1 = g_noise(swp * 1.35 + vec2(TIME * 0.11, -TIME * 0.08));
    float flow2 = g_noise(swp * 2.40 + vec2(-TIME * 0.13, TIME * 0.11) + flow1 * 0.65);
    float swirl = 0.5 + 0.5 * sin(swp.x * 3.8 + flow2 * 4.5 + TIME * 0.55) * cos(swp.y * 3.8 - flow1 * 4.2 - TIME * 0.48);
    float bubbles = smoothstep(0.84, 0.97, swirl * flow2 * 1.25);
    float froth = smoothstep(0.55, 0.86, flow2);

    vec3 col = mix(deep_color, slime_color, flow1 * 0.52 + froth * 0.48);
    col = mix(col, bubble_color, bubbles * 0.65);

    ALBEDO = col;
    ROUGHNESS = 0.36;
    SPECULAR = 0.18;
    EMISSION = (slime_color * (0.48 + 0.36 * flow2) + bubble_color * bubbles * 0.80) * mask;
    ALPHA = clamp(mask * 0.88, 0.0, 0.88);
}
";

    private const string KlamathToxicSteamShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded;

uniform vec3 steam_color : source_color = vec3(0.32, 0.46, 0.26);

float s_hash(vec2 p) {
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 34.23);
    return fract(p.x * p.y);
}

float s_noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(s_hash(i), s_hash(i + vec2(1.0, 0.0)), f.x),
        mix(s_hash(i + vec2(0.0, 1.0)), s_hash(i + vec2(1.0, 1.0)), f.x),
        f.y);
}

void fragment() {
    float x = abs(UV.x * 2.0 - 1.0);
    float y = 1.0 - UV.y;
    float n1 = s_noise(vec2(UV.x * 3.5, y * 3.2 - TIME * 0.55));
    float n2 = s_noise(vec2(UV.x * 6.5 + 2.1, y * 5.8 - TIME * 0.85));
    float puff = n1 * 0.62 + n2 * 0.38;
    float horiz = smoothstep(0.95, 0.18, x + (puff - 0.5) * 0.45);
    float vert = smoothstep(0.0, 0.22, y) * smoothstep(1.0, 0.25, y);
    float alpha = horiz * vert * smoothstep(0.30, 0.78, puff) * 0.32;
    if (alpha < 0.02) discard;
    ALBEDO = steam_color * mix(0.72, 1.15, puff);
    ALPHA = alpha;
}
";

    private const string KlamathToxicE1FloorShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D brick_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D brick_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D brick_orm : filter_linear_mipmap, repeat_enable;

uniform sampler2D bunker_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D bunker_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D bunker_orm : filter_linear_mipmap, repeat_enable;

uniform sampler2D grate_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D grate_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D grate_orm : filter_linear_mipmap, repeat_enable;

uniform sampler2D mud_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D mud_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D mud_orm : filter_linear_mipmap, repeat_enable;

uniform float use_authored_splat = 0.0;
uniform sampler2D authored_splat_map : filter_linear, repeat_disable;
uniform vec4 authored_splat_bounds = vec4(-50.0, -50.0, 50.0, 50.0);

varying vec3 v_world_pos;
varying vec4 v_vcol;

float ktx1_wave(vec2 p) {
    float a = sin(p.x * 0.37 + p.y * 0.23 + 0.6) * cos(p.y * 0.31 - p.x * 0.17 + 1.5);
    float b = sin(p.x * 0.97 - p.y * 0.79 + 2.2) * 0.42;
    return clamp(0.5 + a * 0.32 + b * 0.18, 0.0, 1.0);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_vcol = COLOR;
}

void fragment() {
    vec2 wp = v_world_pos.xz;
    float wear = ktx1_wave(wp);
    float damp = ktx1_wave(wp * 0.55 + vec2(3.1, -2.7));
    float fine = ktx1_wave(wp * 2.9 + vec2(-1.4, 5.3));

    // 1. Subterranean weathered dark damp sewer stone/brick slab paving (COLOR.r = brick*)
    vec2 s_uv = wp * 0.44;
    vec3 s_a = texture(brick_albedo, s_uv).rgb;
    vec3 s_n = normalize(texture(brick_normal, s_uv).rgb * 2.0 - 1.0);
    vec3 s_o = texture(brick_orm, s_uv).rgb;
    float s_luma = dot(s_a, vec3(0.299, 0.587, 0.114));
    vec3 sewer_col = mix(vec3(s_luma), s_a, 0.76) * vec3(0.56, 0.57, 0.50) * mix(0.80, 1.14, wear) * mix(0.90, 1.10, fine);
    // Wet mossy toxic dampness & puddle sheen across the dark subterranean sewer flagstones
    float wet_sewer = smoothstep(0.52, 0.86, damp);
    sewer_col = mix(sewer_col, sewer_col * vec3(0.56, 0.68, 0.50), wet_sewer * 0.58);
    float sewer_rough = mix(clamp(s_o.g * 0.72 + 0.12, 0.54, 0.82), 0.24, wet_sewer * 0.72);

    // 2. Pre-War Military Bunker concrete floor tiles (COLOR.g = brn*)
    vec2 b_uv = wp * 0.44;
    vec3 b_a = texture(bunker_albedo, b_uv).rgb;
    vec3 b_n = normalize(texture(bunker_normal, b_uv).rgb * 2.0 - 1.0);
    vec3 b_o = texture(bunker_orm, b_uv).rgb;
    vec3 bunker_col = b_a * vec3(0.92, 0.88, 0.79) * mix(0.88, 1.10, wear) * mix(0.95, 1.05, fine);
    float bunker_rough = clamp(b_o.g * 0.78 + 0.16, 0.56, 0.86);
    float bunker_metal = clamp(b_o.b * 0.24, 0.0, 0.20);

    // 3. Rusted industrial steel floor grates at bunker entrance & sewer drains (COLOR.b = vtgst* / grt*)
    vec2 g_uv = wp * 0.72;
    vec3 g_a = texture(grate_albedo, g_uv).rgb;
    vec3 g_n = normalize(texture(grate_normal, g_uv).rgb * 2.0 - 1.0);
    vec3 g_o = texture(grate_orm, g_uv).rgb;
    vec3 grate_col = (g_a * vec3(1.58, 1.28, 1.06) + vec3(0.050, 0.038, 0.030)) * mix(0.86, 1.12, fine);
    float grate_rough = clamp(g_o.g * 0.68 + 0.14, 0.36, 0.72);
    float grate_metal = 0.58;

    // 4. Damp subterranean cave earth / dark outer bedrock surround (Base & COLOR.a = cav4009/4010)
    vec2 m_uv = wp * 0.42;
    vec3 m_a = texture(mud_albedo, m_uv).rgb;
    vec3 m_n = normalize(texture(mud_normal, m_uv).rgb * 2.0 - 1.0);
    vec3 m_o = texture(mud_orm, m_uv).rgb;
    vec3 mud_col = m_a * vec3(0.76, 0.72, 0.62) * mix(0.82, 1.16, wear);
    vec3 outer_col = m_a * vec3(0.28, 0.25, 0.21) * mix(0.80, 1.18, wear);

    // Combine procedural map-classified channels smoothly
    vec3 col = mud_col;
    vec3 nrm = m_n;
    float rough = clamp(m_o.g * 0.88 + 0.12, 0.76, 0.94);
    float metal = 0.0;
    float ao = clamp(m_o.r, 0.62, 1.0);

    float w_sewer = smoothstep(0.18, 0.62, v_vcol.r);
    col = mix(col, sewer_col, w_sewer);
    nrm = normalize(mix(nrm, s_n, w_sewer));
    rough = mix(rough, sewer_rough, w_sewer);
    ao = mix(ao, clamp(s_o.r, 0.62, 1.0), w_sewer);

    float w_bunker = smoothstep(0.18, 0.62, v_vcol.g);
    col = mix(col, bunker_col, w_bunker);
    nrm = normalize(mix(nrm, b_n, w_bunker));
    rough = mix(rough, bunker_rough, w_bunker);
    metal = mix(metal, bunker_metal, w_bunker);
    ao = mix(ao, clamp(b_o.r, 0.64, 1.0), w_bunker);

    float w_grate = smoothstep(0.20, 0.62, v_vcol.b);
    col = mix(col, grate_col, w_grate);
    nrm = normalize(mix(nrm, g_n, w_grate));
    rough = mix(rough, grate_rough, w_grate);
    metal = mix(metal, grate_metal, w_grate);
    ao = mix(ao, clamp(g_o.r * 0.82, 0.45, 0.95), w_grate);

    float w_outer = smoothstep(0.26, 0.76, v_vcol.a);
    col = mix(col, outer_col, w_outer);
    nrm = normalize(mix(nrm, m_n, w_outer));
    rough = mix(rough, 0.95, w_outer);
    metal = mix(metal, 0.0, w_outer);
    ao = mix(ao, 0.52, w_outer);

    // 5. Layer-2 authored splatmap brush overlay (Base = Sewer Brick, R = Bunker Concrete, G = Steel Grate, B = Cave Earth)
    if (use_authored_splat > 0.5) {
        vec2 span = max(authored_splat_bounds.zw - authored_splat_bounds.xy, vec2(0.001));
        vec2 sp_uv = (wp - authored_splat_bounds.xy) / span;
        if (sp_uv.x >= 0.0 && sp_uv.x <= 1.0 && sp_uv.y >= 0.0 && sp_uv.y <= 1.0) {
            vec4 sp = texture(authored_splat_map, sp_uv);
            float mask = clamp(sp.a, 0.0, 1.0);
            if (mask > 0.002) {
                vec3 p_col = sewer_col;
                vec3 p_nrm = s_n;
                float p_rough = sewer_rough;
                float p_metal = 0.0;

                float r_w = clamp(sp.r, 0.0, 1.0);
                float g_w = clamp(sp.g, 0.0, 1.0);
                float b_w = clamp(sp.b, 0.0, 1.0);

                p_col = mix(p_col, bunker_col, r_w);
                p_nrm = normalize(mix(p_nrm, b_n, r_w));
                p_rough = mix(p_rough, bunker_rough, r_w);
                p_metal = mix(p_metal, bunker_metal, r_w);

                p_col = mix(p_col, grate_col, g_w);
                p_nrm = normalize(mix(p_nrm, g_n, g_w));
                p_rough = mix(p_rough, grate_rough, g_w);
                p_metal = mix(p_metal, grate_metal, g_w);

                p_col = mix(p_col, mud_col, b_w);
                p_nrm = normalize(mix(p_nrm, m_n, b_w));
                p_rough = mix(p_rough, 0.88, b_w);
                p_metal = mix(p_metal, 0.0, b_w);

                col = mix(col, p_col, mask);
                nrm = normalize(mix(nrm, p_nrm, mask));
                rough = mix(rough, p_rough, mask);
                metal = mix(metal, p_metal, mask);
            }
        }
    }

    ALBEDO = col;
    NORMAL_MAP = nrm * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = 1.75;
    ROUGHNESS = rough;
    METALLIC = metal;
    SPECULAR = mix(0.42, 0.68, max(w_grate, wet_sewer * w_sewer * 0.65));
    AO = ao;
}
";

    private const string KlamathToxicE2FloorShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D bunker_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D bunker_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D bunker_orm : filter_linear_mipmap, repeat_enable;

uniform sampler2D grate_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D grate_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D grate_orm : filter_linear_mipmap, repeat_enable;

uniform sampler2D outer_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D outer_normal : hint_normal, filter_linear_mipmap, repeat_enable;

uniform float use_authored_splat = 0.0;
uniform sampler2D authored_splat_map : filter_linear, repeat_disable;
uniform vec4 authored_splat_bounds = vec4(-50.0, -50.0, 50.0, 50.0);

varying vec3 v_world_pos;
varying vec4 v_vcol;

float ktx2_wave(vec2 p) {
    float a = sin(p.x * 0.41 + p.y * 0.27 + 0.9) * cos(p.y * 0.35 - p.x * 0.19 + 1.7);
    float b = sin(p.x * 1.13 - p.y * 0.87 + 2.4) * 0.45;
    return clamp(0.5 + a * 0.32 + b * 0.16, 0.0, 1.0);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_vcol = COLOR;
}

void fragment() {
    vec2 wp = v_world_pos.xz;
    float wear = ktx2_wave(wp);
    float fine = ktx2_wave(wp * 3.1 + vec2(4.2, -1.9));

    // 1. Base Pre-War Military Bunker concrete/steel tile floor (FO4 HitFloorSolidTop01a)
    vec2 b_uv = wp * 0.44;
    vec3 b_a = texture(bunker_albedo, b_uv).rgb;
    vec3 b_n = normalize(texture(bunker_normal, b_uv).rgb * 2.0 - 1.0);
    vec3 b_o = texture(bunker_orm, b_uv).rgb;
    vec3 concrete_col = b_a * vec3(0.92, 0.87, 0.78) * mix(0.86, 1.10, wear) * mix(0.94, 1.06, fine);
    float concrete_rough = clamp(b_o.g * 0.78 + 0.16, 0.56, 0.88);
    float concrete_metal = clamp(b_o.b * 0.28, 0.0, 0.22);

    // 2. Recessed industrial rusted steel floor grates (vtgst* / grt2001 -> FO4 GrateIron)
    vec2 g_uv = wp * 0.72;
    vec3 g_a = texture(grate_albedo, g_uv).rgb;
    vec3 g_n = normalize(texture(grate_normal, g_uv).rgb * 2.0 - 1.0);
    vec3 g_o = texture(grate_orm, g_uv).rgb;
    vec3 grate_col = g_a * vec3(1.62, 1.32, 1.10) + vec3(0.052, 0.040, 0.032);
    grate_col *= mix(0.86, 1.12, fine);
    float grate_rough = clamp(g_o.g * 0.68 + 0.14, 0.36, 0.72);
    float grate_metal = 0.58;

    // 3. Dark subterranean excavated earth/rock surround outside concrete bunker walls (cav4009)
    vec2 o_uv = wp * 0.40;
    vec3 o_a = texture(outer_albedo, o_uv).rgb;
    vec3 o_n = normalize(texture(outer_normal, o_uv).rgb * 2.0 - 1.0);
    vec3 outer_col = o_a * vec3(0.24, 0.21, 0.18) * mix(0.82, 1.18, wear);

    vec3 col = concrete_col;
    vec3 nrm = b_n;
    float rough = concrete_rough;
    float metal = concrete_metal;
    float ao = clamp(b_o.r, 0.65, 1.0);

    float w_grate = smoothstep(0.22, 0.62, v_vcol.b);
    col = mix(col, grate_col, w_grate);
    nrm = normalize(mix(nrm, g_n, w_grate));
    rough = mix(rough, grate_rough, w_grate);
    metal = mix(metal, grate_metal, w_grate);
    ao = mix(ao, clamp(g_o.r * 0.82, 0.45, 0.95), w_grate);

    float w_outer = smoothstep(0.28, 0.78, v_vcol.a);
    col = mix(col, outer_col, w_outer);
    nrm = normalize(mix(nrm, o_n, w_outer));
    rough = mix(rough, 0.95, w_outer);
    metal = mix(metal, 0.0, w_outer);
    ao = mix(ao, 0.52, w_outer);

    // 4. Layer-2 authored splatmap brush overlay (Base = Bunker Concrete, R = Steel Grate, G = Oil & Grime, B = Outer Bedrock)
    if (use_authored_splat > 0.5) {
        vec2 span = max(authored_splat_bounds.zw - authored_splat_bounds.xy, vec2(0.001));
        vec2 sp_uv = (wp - authored_splat_bounds.xy) / span;
        if (sp_uv.x >= 0.0 && sp_uv.x <= 1.0 && sp_uv.y >= 0.0 && sp_uv.y <= 1.0) {
            vec4 sp = texture(authored_splat_map, sp_uv);
            float mask = clamp(sp.a, 0.0, 1.0);
            if (mask > 0.002) {
                vec3 p_col = concrete_col;
                vec3 p_nrm = b_n;
                float p_rough = concrete_rough;
                float p_metal = concrete_metal;

                float r_w = clamp(sp.r, 0.0, 1.0);
                float g_w = clamp(sp.g, 0.0, 1.0);
                float b_w = clamp(sp.b, 0.0, 1.0);

                p_col = mix(p_col, grate_col, r_w);
                p_nrm = normalize(mix(p_nrm, g_n, r_w));
                p_rough = mix(p_rough, grate_rough, r_w);
                p_metal = mix(p_metal, grate_metal, r_w);

                vec3 grime_col = p_col * vec3(0.46, 0.42, 0.36);
                p_col = mix(p_col, grime_col, g_w * 0.88);
                p_rough = mix(p_rough, 0.30, g_w * 0.80);

                p_col = mix(p_col, outer_col, b_w);
                p_nrm = normalize(mix(p_nrm, o_n, b_w));
                p_rough = mix(p_rough, 0.95, b_w);
                p_metal = mix(p_metal, 0.0, b_w);

                col = mix(col, p_col, mask);
                nrm = normalize(mix(nrm, p_nrm, mask));
                rough = mix(rough, p_rough, mask);
                metal = mix(metal, p_metal, mask);
            }
        }
    }

    ALBEDO = col;
    NORMAL_MAP = nrm * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = 1.65;
    ROUGHNESS = rough;
    METALLIC = metal;
    SPECULAR = mix(0.42, 0.65, w_grate);
    AO = ao;
}
";

    private bool _klamathToxicCavesTest;
    private Shader? _klamathToxicE0FloorShader;
    private Shader? _klamathToxicE0CavernShader;
    private Shader? _klamathToxicE1FloorShader;
    private Shader? _klamathToxicE2FloorShader;
    private Shader? _klamathToxicGooShader;
    private Shader? _klamathToxicSteamShader;
    private Node3D? _klamathToxicRoot;
    private Node3D? _klamathToxicFloorNode;
    private Node3D? _klamathToxicWallsNode;
    private Node3D? _klamathToxicPropsNode;
    private Node3D? _klamathToxicFxNode;
    private KlamathToxicTerrainPlan? _klamathToxicPlan;
    private int _toxicPropCount, _toxicGooCount, _toxicMissingCount;

    private bool KlamathToxicTerrainActive => ArchitectureActive && !_useOriginalFloor
        && _klamathToxicFloorNode != null && IsInstanceValid(_klamathToxicFloorNode);

    private bool KlamathToxicActive => ArchitectureActive && _klamathToxicRoot != null && IsInstanceValid(_klamathToxicRoot);

    private void ClearKlamathToxicCavesState()
    {
        _klamathToxicRoot = null;
        _klamathToxicFloorNode = null;
        _klamathToxicWallsNode = null;
        _klamathToxicPropsNode = null;
        _klamathToxicFxNode = null;
        _klamathToxicPlan = null;
        _toxicPropCount = _toxicGooCount = _toxicMissingCount = 0;
    }

    private void BuildKlamathToxicCaves()
    {
        ClearKlamathToxicCavesState();
        if (_layout == null || _campaign == null || _map == null || !ArchitectureActive
            || !KlamathToxicCavesCatalog.IsKlamathToxicCavesMap(_campaign.CurrentMap))
            return;

        string TileArt(int id) => ArtName("art/tiles/tiles.lst", id);
        string WallArt(PreviewObject o) => ArtName("art/walls/walls.lst", o.Source.Header.Fid & 0xFFF);
        string SceneryArt(PreviewObject o) => ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF);
        string ItemArt(PreviewObject o) => ArtName("art/items/items.lst", o.Source.Header.Fid & 0xFFF);

        if (_elevation == 0)
        {
            BuildKlamathToxicElevation0(TileArt, WallArt, SceneryArt, ItemArt);
            return;
        }
        if (_elevation == 1)
        {
            BuildKlamathToxicElevation1(TileArt, WallArt, SceneryArt, ItemArt);
            return;
        }
        BuildKlamathToxicElevation2(TileArt, WallArt, SceneryArt, ItemArt);
    }

    /// <summary>
    /// Builds Elevation 0 using our true AAA sculpted 3D Cave Remake Architecture:
    /// strictly-flat seamless 4x4 PBR cave floor + solid double-sided Blender-sculpted rock cliffs, corners &amp;
    /// foreground cutaway rims aligned 1:1 to real blocked wall boundaries + sculpted corrugated mine bulkhead &amp;
    /// gooseneck lamp + 100% physical FO4 props with Layer-4 mesh picking and synchronized navigation blockers.
    /// </summary>
    private void BuildKlamathToxicElevation0(
        Func<int, string> tileArt,
        Func<PreviewObject, string> wallArt,
        Func<PreviewObject, string> sceneryArt,
        Func<PreviewObject, string> itemArt)
    {
        if (_layout == null || _campaign == null) return;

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
            return sprite == null ? Array.Empty<WallSegment>() : WallFootprint.Of(sprite, h.Tile, h.X, h.Y, _layout.Origin, baseBand: 0);
        }

        _klamathToxicPlan = KlamathToxicCavesBuilder.Build(
            _campaign.CurrentMap,
            0,
            _layout.Floors,
            _layout.Objects,
            _layout.Origin,
            tileArt,
            wallArt,
            sceneryArt,
            ResolveFootprint);

        _klamathToxicRoot = new Node3D { Name = "KlamathToxicCaves_E0_Sculpted" };
        _world.AddChild(_klamathToxicRoot);

        // 1. Strictly-flat (Y=0) seamless 4x4-subdivided PBR Cave Floor + subterranean outer skirt
        _klamathToxicFloorNode = new Node3D { Name = "KlamathToxicE0_FlatFloor" };
        _klamathToxicRoot.AddChild(_klamathToxicFloorNode);
        BuildKlamathToxicE0FloorMesh(_klamathToxicFloorNode, _klamathToxicPlan);

        // 2. Continuous organic Blender-sculpted 3D Cavern Shell (uniform 2.38m height, curved excavated earth & boulders,
        //    seamless continuous subterranean roof texture, zero gaps, WallCutout) + Corrugated Mine Bulkhead & Timber Shoring!
        _klamathToxicWallsNode = new Node3D { Name = "KlamathToxicE0_SculptedWalls" };
        _klamathToxicRoot.AddChild(_klamathToxicWallsNode);
        var pickShapeCache = new Dictionary<Mesh, Shape3D>();
        var solidBounds = new List<(Aabb Bounds, float ShrinkMargin)>();
        var orientedBounds = new List<OrientedSolidFootprint>();
        BuildKlamathToxicE0SculptedWalls(_klamathToxicWallsNode, _klamathToxicPlan, orientedBounds);

        // 3. Animated interactive wooden door snapped dead-center inside the sculpted Mine Bulkhead doorway (23107)
        BuildKlamathToxicE0Doors(_klamathToxicRoot, _klamathToxicPlan, sceneryArt, pickShapeCache);

        // 4. 100% physical FO4 3D props (barrels, glowing goo inside open barrels, locker, tables, crates, ladder pit,
        //    cave rocks, pebbles, cave-mouth scrub) with exact Layer-4 3D mesh picking & footprint blockers!
        _klamathToxicPropsNode = new Node3D { Name = "KlamathToxicE0_PhysicalProps" };
        _klamathToxicRoot.AddChild(_klamathToxicPropsNode);
        _klamathToxicFxNode = new Node3D { Name = "KlamathToxicE0_GooSteamLights" };
        _klamathToxicRoot.AddChild(_klamathToxicFxNode);
        BuildKlamathToxicE0PropsAndFx(_klamathToxicPropsNode, _klamathToxicFxNode, sceneryArt, itemArt, solidBounds, pickShapeCache);

        // 5. Hide ALL provisional 2D/cube wall visuals on E0 (physical blocking stays 100% active on HexNavigation!)
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind == PreviewKind.Wall && _bodies.TryGetValue(obj.Source.Key, out StaticBody3D? wBody))
                SuppressAllKlamathBodyVisuals(wBody);
        }

        // 6. Synchronize 3D solid prop footprints (barrels, locker, tables, crates) + optional sculpted cave voxel walls with HexNavigation!
        RegisterKlamath3DFootprintBlockers(PrologueWorldMap.ToxicCaves, solidBounds, _activeCaveVoxelBlockedHexes, orientedBounds: orientedBounds);

        GD.Print($"KLAMATH_TOXIC_3D_OK: mode=SCULPTED_CAVE_KIT, elev=0, tiles={_klamathToxicPlan.TileCount}, wallRuns={_klamathToxicPlan.WallRuns.Length}, corners={_klamathToxicPlan.Corners.Length}, doors={_klamathDoors.Count}, goo={_toxicGooCount}, props={_toxicPropCount}, blockers={solidBounds.Count + orientedBounds.Count}, lights={_klamathLights.Count}, missing={_toxicMissingCount}.");
    }

    private void BuildKlamathToxicE0FloorMesh(Node3D parent, KlamathToxicTerrainPlan plan)
    {
        if (plan.Indices.Length == 0) return;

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
            cols[i] = new Color(plan.VertexColors[i * 4], plan.VertexColors[i * 4 + 1], plan.VertexColors[i * 4 + 2], plan.VertexColors[i * 4 + 3]);
        }

        ApplyAuthoredTerrainDeltaToMesh(verts, norms, plan.Indices);
        Aabb terrainBounds = ComputeVertexAabb(verts);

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

        _klamathToxicE0FloorShader ??= _resources.Own(new Shader { Code = KlamathToxicE0FloorShaderCode });
        var mat = _worldResources.Own(new ShaderMaterial { Shader = _klamathToxicE0FloorShader });

        Texture2D? LoadTex(string path) => ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
        string td = KlamathToxicCavesCatalog.ToxicTexDir;
        const string dt = "res://Assets/Klamath/Downtown/Textures/";

        if (LoadTex(td + "KlaTox_FO4CaveMud_albedo.png") is { } ca) mat.SetShaderParameter("cave_albedo", ca);
        if (LoadTex(td + "KlaTox_FO4CaveMud_normal.png") is { } cn) mat.SetShaderParameter("cave_normal", cn);
        if (LoadTex(td + "KlaTox_FO4CaveMud_orm.png") is { } co) mat.SetShaderParameter("cave_orm", co);

        if (LoadTex(dt + "KlaStreet_FO4Rubble_albedo.png") is { } ma) mat.SetShaderParameter("mouth_albedo", ma);
        if (LoadTex(dt + "KlaStreet_FO4Rubble_normal.png") is { } mn) mat.SetShaderParameter("mouth_normal", mn);
        if (LoadTex(dt + "KlaStreet_FO4Rubble_orm.png") is { } mo) mat.SetShaderParameter("mouth_orm", mo);

        if (LoadTex(td + "KlaTox_FO4RockSlab02_albedo.png") is { } ra) mat.SetShaderParameter("rock_albedo", ra);
        if (LoadTex(td + "KlaTox_FO4RockSlab02_normal.png") is { } rn) mat.SetShaderParameter("rock_normal", rn);

        var terrainMeshNode = new MeshInstance3D
        {
            Name = "KlamathToxicE0_TerrainMesh",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        parent.AddChild(terrainMeshNode);
        RegisterAuthoredTerrainMesh(
            terrainMeshNode,
            mat,
            terrainBounds,
            new[] { "Cave Dirt (Base)", "Sandy Gravel (R)", "Wet Toxic Mud (G)", "Limestone Rock (B)" });

        // Seamless dark subterranean outer rock skirt extending far below sunken 3D floor basins (Y = -0.85m!)
        var skirtMesh = _worldResources.Own(new PlaneMesh { Size = new Vector2(360f, 360f) });
        var skirtMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("0f0e0d"),
            Roughness = 0.98f,
            Metallic = 0f
        });
        Vector3 midPt = _layout != null
            ? Point(FalloutGrid.HexCenter(19510) - _layout.Origin, -0.85f)
            : new Vector3(0f, -0.85f, 0f);
        parent.AddChild(new MeshInstance3D
        {
            Name = "KlamathToxicOuterSkirt",
            Mesh = skirtMesh,
            MaterialOverride = skirtMat,
            Position = midPt,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }

    private void BuildKlamathToxicE0SculptedWalls(
        Node3D parent,
        KlamathToxicTerrainPlan plan,
        List<OrientedSolidFootprint> orientedBounds)
    {
        if (_layout == null) return;

        // 1. CONTINUOUS 3D CAVERN VOLUME:
        //    If Layer-2 sculpted Voxel/SDF cave walls (maps_authored/klatoxcv_e0/cave_walls.fvox) exist, build the chunked
        //    Surface Nets volume under _klamathToxicWallsNode using the exact FO4 triplanar shader + WallCutout.
        //    Otherwise keep 100% of the base CaveE0_SculptedCavern.glb shell untouched!
        Vector3 anchor20100 = Point(FalloutGrid.HexCenter(20100) - _layout.Origin, 0f);
        ShaderMaterial cavernMat = CreateToxicE0CavernTriplanarMaterial();
        if (!TryBuildAuthoredCaveVoxelWalls(parent, cavernMat))
        {
            ArroyoAsset? cavernShell = LoadArroyoAsset(KlamathToxicCavesCatalog.CaveE0SculptedCavernAsset);
            if (cavernShell != null)
            {
                var shellRoot = new Node3D
                {
                    Name = "CaveE0_OrganicCavernShell",
                    Position = anchor20100
                };
                parent.AddChild(shellRoot);
                foreach (ArroyoPart part in cavernShell.Parts)
                {
                    shellRoot.AddChild(new MeshInstance3D
                    {
                        Mesh = part.Mesh,
                        MaterialOverride = cavernMat,
                        Transform = part.Transform,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.On
                    });
                }
            }
            else
            {
                _toxicMissingCount++;
            }
        }

        // NOTE: ZERO homemade Blender rock-pile potatoes or homemade wooden boxes/pillars!
        // Every rock mound, wall boulder, floor rubble, timber shoring panel, wooden post, and floor pallet below
        // comes 100% directly from authentic Fallout 4 / Toxic Cave v1.esp mod assets, with strict hex blocking!

        var tallCutoutBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var solidBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var flatWalkwayBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        static void AddBatch(Dictionary<string, List<Transform3D>> dict, string assetPath, Transform3D tf)
        {
            if (!dict.TryGetValue(assetPath, out var list))
                dict[assetPath] = list = new List<Transform3D>();
            list.Add(tf);
        }

        Vector3 TilePt(int tile, float y = 0f) => Point(FalloutGrid.HexCenter(tile) - _layout.Origin, y);
        Vector3 Anchor20100Pt(float dx, float dz, float y = 0f) =>
            Point(FalloutGrid.HexCenter(20100) - _layout.Origin, y) + new Vector3(dx, 0f, dz);

        // Helper: gently weather pale FO4 timber shoring/posts into authentic damp subterranean mine timber
        Material? WeatheredTimberMat(string assetPath, Color tint)
        {
            if (LoadArroyoAsset(assetPath) is { Parts.Length: > 0 } a && a.Parts[0].Material is BaseMaterial3D bm)
            {
                var copy = _worldResources.Own((BaseMaterial3D)bm.Duplicate());
                copy.AlbedoColor = tint;
                copy.Roughness = MathF.Max(copy.Roughness, 0.92f);
                return copy;
            }
            return null;
        }

        Material? shoringPanelMat = WeatheredTimberMat(KlamathToxicCavesCatalog.TimberShoringAsset, new Color(0.42f, 0.34f, 0.27f));
        Material? shoringPostMat = WeatheredTimberMat(KlamathToxicCavesCatalog.TimberPostAsset, new Color(0.35f, 0.28f, 0.21f));

        void PlaceGrounded(
            string authKey,
            Dictionary<string, List<Transform3D>> batch,
            string assetPath,
            Vector3 pos,
            float targetW,
            float yaw,
            float sinkY = 0.02f,
            float scaleYMult = 1f,
            bool solidBlocker = false,
            float blockerShrink = 0.12f,
            bool castShadow = true,
            bool wallCutout = false,
            Material? materialOverride = null)
        {
            ArroyoAsset? a = LoadArroyoAsset(assetPath);
            if (a == null) { _toxicMissingCount++; return; }
            Transform3D tf = GroundedTransform(a, pos, targetW, yaw, sinkY: sinkY, scaleYMult: scaleYMult);
            string effPath = assetPath;
            ArroyoAsset effAsset = a;
            bool effSolid = solidBlocker;
            float effShrink = blockerShrink;
            bool effShadow = castShadow;
            bool effCutout = wallCutout;
            bool emitBatch = ResolveAuthoredPropPlacement(
                authKey, "dressing", authKey,
                ref effPath, ref effAsset, ref tf,
                ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                out bool hidden, materialOverride: materialOverride);
            if (hidden) return;
            if (emitBatch)
            {
                Dictionary<string, List<Transform3D>> targetBatch = effCutout
                    ? tallCutoutBatches
                    : (effShadow ? (batch == flatWalkwayBatches ? solidBatches : batch) : flatWalkwayBatches);
                AddBatch(targetBatch, effPath, tf);
            }
            if (effSolid)
                orientedBounds.Add(new OrientedSolidFootprint(effAsset.Bounds, tf, effShrink));
        }

        void PlaceNative(
            string authKey,
            Dictionary<string, List<Transform3D>> batch,
            string assetPath,
            Vector3 pos,
            float yaw,
            float uniformScale = 1f,
            float sinkY = 0.02f,
            bool solidBlocker = false,
            float blockerShrink = -0.04f,
            bool castShadow = true,
            bool wallCutout = true,
            Material? materialOverride = null)
        {
            ArroyoAsset? a = LoadArroyoAsset(assetPath);
            if (a == null) { _toxicMissingCount++; return; }
            Vector3 sz = a.Bounds.Size;
            float baseW = MathF.Max(0.05f, MathF.Max(sz.X, sz.Z)) * uniformScale;
            Transform3D tf = GroundedTransform(a, pos, baseW, yaw, sinkY: sinkY, scaleYMult: 1f);
            string effPath = assetPath;
            ArroyoAsset effAsset = a;
            bool effSolid = solidBlocker;
            float effShrink = blockerShrink;
            bool effShadow = castShadow;
            bool effCutout = wallCutout;
            bool emitBatch = ResolveAuthoredPropPlacement(
                authKey, "dressing", authKey,
                ref effPath, ref effAsset, ref tf,
                ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                out bool hidden, materialOverride: materialOverride);
            if (hidden) return;
            if (emitBatch)
                AddBatch(batch, effPath, tf);
            if (effSolid)
                orientedBounds.Add(new OrientedSolidFootprint(effAsset.Bounds, tf, effShrink));
        }

        // 2. Corrugated Steel & Heavy Timber Mine Bulkhead (MINEDOR1..4) framed solidly into curved Alcove cheeks!
        KlamathToxicWallRun? mineRun = plan.WallRuns.FirstOrDefault(r => r.Style == KlamathToxicWallStyle.MineCorrugated);
        KlamathToxicDoorOpening? alcoveDoor = mineRun?.Openings.FirstOrDefault()
            ?? plan.Doors.FirstOrDefault(d => d.Tile == KlamathToxicCavesCatalog.Elev0AlcoveDoorTile);
        if (alcoveDoor != null)
        {
            GroundPoint center = alcoveDoor.Center;
            float bulkheadScaleX = 1.20f;
            float bulkheadScaleY = 0.885f;
            var tf = new Transform3D(
                Basis.FromScale(new Vector3(bulkheadScaleX, bulkheadScaleY, 1.0f)),
                Point(center, 0f));
            string bulkheadPath = KlamathToxicCavesCatalog.CaveMineBulkheadAsset;
            ArroyoAsset? bulkheadAsset = LoadArroyoAsset(bulkheadPath);
            bool bSolid = false, bShadow = true, bCutout = true;
            float bShrink = 0.12f;
            if (bulkheadAsset != null)
            {
                if (ResolveAuthoredPropPlacement("dress:e0:mine_bulkhead", "dressing", "MineBulkhead",
                        ref bulkheadPath, ref bulkheadAsset, ref tf, ref bSolid, ref bShrink, ref bShadow, ref bCutout, out bool bHidden)
                    && !bHidden)
                {
                    AddBatch(tallCutoutBatches, bulkheadPath, tf);
                }
            }
            else
            {
                AddBatch(tallCutoutBatches, bulkheadPath, tf);
            }

            Vector3 lampPos = Point(center, 2.08f) + new Vector3(0f, 0f, 0.42f);
            var bulbMesh = _worldResources.Own(new SphereMesh { Radius = 0.055f, Height = 0.11f });
            var bulbMat = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color("ffd89a"),
                EmissionEnabled = true,
                Emission = new Color("ffab45"),
                EmissionEnergyMultiplier = 3.2f,
                Roughness = 0.3f
            });
            parent.AddChild(new MeshInstance3D
            {
                Name = "MineBulkheadLampBulb",
                Mesh = bulbMesh,
                MaterialOverride = bulbMat,
                Position = lampPos + new Vector3(0.04f, -0.02f, -0.06f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            var lampLight = new OmniLight3D
            {
                Name = "MineBulkheadLampLight",
                Position = lampPos + new Vector3(0f, -0.16f, 0.25f),
                LightColor = new Color("ffbb6e"),
                LightEnergy = 1.85f,
                OmniRange = 9.0f,
                OmniAttenuation = 1.32f,
                ShadowEnabled = false,
                DistanceFadeEnabled = false
            };
            parent.AddChild(lampLight);
            _klamathLights.Add(lampLight);
        }

        // 3. FO4 TOXIC CAVES HERO — RUSTED INDUSTRIAL EXCAVATOR / FORKLIFT (Forklift.nif) IN CARVED WEST MINING BAY!
        //    Clean open mining alcove with solid physical hex blocking on vehicle & crates (ZERO clipping walls!)
        Vector3 forkliftPos = Anchor20100Pt(-18.19f, -2.50f, 0f);
        PlaceGrounded("dress:e0:forklift", solidBatches, KlamathToxicCavesCatalog.ForkliftAsset, forkliftPos,
            targetW: 2.85f, yaw: 0.38f, sinkY: 0.02f, scaleYMult: 1.0f, solidBlocker: true, blockerShrink: 0.15f);
        PlaceGrounded("dress:e0:forklift_crate_0", solidBatches, KlamathToxicCavesCatalog.OrangeCrateAsset, forkliftPos + new Vector3(-1.80f, 0f, 0.85f),
            targetW: 1.22f, yaw: 0.25f, sinkY: 0.02f, solidBlocker: true, blockerShrink: 0.08f);
        PlaceGrounded("dress:e0:forklift_crate_1", solidBatches, KlamathToxicCavesCatalog.WoodCrate02Asset, forkliftPos + new Vector3(1.55f, 0f, 1.05f),
            targetW: 0.82f, yaw: -0.40f, sinkY: 0.02f, solidBlocker: true, blockerShrink: 0.05f);

        // 4. AUTHENTIC FO4 WOOD PALLET WALKWAYS (WoodPallet01 / WoodPallet02) — USED SPARINGLY ONLY WHERE COHERENT!
        //    (1) Short makeshift pallet bridge strictly across the muddy radioactive goo crossing (like toxic.e0-01!)
        //    (2) Single weathered pallet at the muddy West rocky entry & Alcove doorway threshold (NOT spammed across dry cave!)
        (Vector3 Pos, float Yaw, float Width, bool Alt)[] fo4Pallets =
        {
            // Muddy West Cave Mouth rocky threshold
            (TilePt(18538, 0f),  0.06f, 1.75f, false),
            // Makeshift Wooden Bridge crossing ONLY the muddy toxic goo neck (20114 -> 20511 -> 20908)!
            (TilePt(20114, 0f),  0.46f, 1.82f, true),
            (TilePt(20511, 0f),  0.40f, 1.85f, false),
            (TilePt(20908, 0f),  0.30f, 1.80f, true),
            // Alcove muddy doorway threshold (centered squarely in front of Door 23107!) & interior pallet pad
            (Anchor20100Pt(-6.06f, 12.95f, 0f),  0.02f, 1.75f, false),
            (TilePt(23908, 0f),                 -0.06f, 1.72f, true),
        };
        for (int pi = 0; pi < fo4Pallets.Length; pi++)
        {
            var (pPos, pYaw, pW, pAlt) = fo4Pallets[pi];
            string pPath = pAlt ? KlamathToxicCavesCatalog.WoodWalkway02Asset : KlamathToxicCavesCatalog.WoodWalkway01Asset;
            PlaceGrounded($"dress:e0:pallet_{pi}", flatWalkwayBatches, pPath, pPos, targetW: pW, yaw: pYaw, sinkY: 0.11f, scaleYMult: 0.72f, castShadow: false);
        }

        // 5. AUTHENTIC FO4 TIMBER SHORING PANELS (WrhsWoodPalette01 upright!) & WOOD POSTS (FenceWoodPost01 2.22m!)
        //    Verified exact wall-toe raycast coordinates on CaveE0_SculptedCavern.glb:
        //    - Kla_Tox_TimberShoring.glb local width runs along Z (1.63m), so yaw = faceYaw + PI/2 aligns flush parallel!
        //    - Weathered into damp aged mine timber (eliminates pale white fence-post glare under lamps!)
        //    - 100% PHYSICAL HEX BLOCKED (solidBlocker: true, blockerShrink: -0.06f -> NEVER pass-through!)
        var shoringPanelBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var shoringPostBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        (Vector3 Pos, float FaceYaw, bool IsPanel)[] fo4Shoring =
        {
            // A. West Entrance North Bank (wall toe Z = -12.94, facing South -> faceYaw = 0.0, flush at Z = -12.64!)
            (Anchor20100Pt(-34.65f, -12.64f, 0f),  0.00f, true),
            (Anchor20100Pt(-32.90f, -12.64f, 0f),  0.00f, true),
            (Anchor20100Pt(-35.52f, -12.54f, 0f),  0.00f, false),
            (Anchor20100Pt(-33.77f, -12.54f, 0f),  0.00f, false),
            (Anchor20100Pt(-32.02f, -12.54f, 0f),  0.00f, false),

            // B. Forklift Mining Bay Back Wall (angled wall toe (-16.44, -5.02), normal (-0.80, 0.55) -> faceYaw = -0.96!)
            (Anchor20100Pt(-16.65f,  -4.88f, 0f), -0.96f, true),
            (Anchor20100Pt(-17.12f,  -5.57f, 0f), -0.96f, false),
            (Anchor20100Pt(-16.18f,  -4.19f, 0f), -0.96f, false),

            // C. East Ladder Pit North Bank (wall toe (16.7, 0.85)..(19.4, 1.58), normal (-0.31, 0.94) -> faceYaw = -0.32!)
            (Anchor20100Pt( 16.75f,   1.12f, 0f), -0.32f, true),
            (Anchor20100Pt( 18.42f,   1.68f, 0f), -0.32f, true),
            (Anchor20100Pt( 15.92f,   0.94f, 0f), -0.32f, false),
            (Anchor20100Pt( 17.58f,   1.49f, 0f), -0.32f, false),
            (Anchor20100Pt( 19.25f,   2.04f, 0f), -0.32f, false),
        };
        for (int si = 0; si < fo4Shoring.Length; si++)
        {
            var (sPos, faceYaw, isPanel) = fo4Shoring[si];
            if (isPanel)
            {
                PlaceNative($"dress:e0:shoring_panel_{si}", shoringPanelBatches, KlamathToxicCavesCatalog.TimberShoringAsset, sPos,
                    yaw: faceYaw + Mathf.Pi * 0.5f, uniformScale: 1.0f, sinkY: 0.04f, solidBlocker: true, blockerShrink: -0.06f,
                    materialOverride: shoringPanelMat);
            }
            else
            {
                PlaceNative($"dress:e0:shoring_post_{si}", shoringPostBatches, KlamathToxicCavesCatalog.TimberPostAsset, sPos,
                    yaw: faceYaw, uniformScale: 1.0f, sinkY: 0.04f, solidBlocker: true, blockerShrink: -0.06f,
                    materialOverride: shoringPostMat);
            }
        }

        // 6. AUTHENTIC FO4 HOODED MINING WORK-LAMPS (HoodedLamp02) MOUNTED DIRECTLY ON REAL TIMBER POSTS!
        void AddMineWorkLamp(string authKey, string name, Vector3 postPos, float faceYaw, float energy, float range)
        {
            Vector3 fwd = new(MathF.Sin(faceYaw), 0f, MathF.Cos(faceYaw));
            PlaceGrounded(authKey, tallCutoutBatches, KlamathToxicCavesCatalog.HoodedLampAsset, postPos + new Vector3(0f, 1.86f, 0f) + fwd * 0.14f,
                targetW: 0.54f, yaw: faceYaw, sinkY: 0f, wallCutout: true);
            var l = new OmniLight3D
            {
                Name = name,
                Position = postPos + new Vector3(0f, 1.68f, 0f) + fwd * 0.42f,
                LightColor = new Color("ffc67c"),
                LightEnergy = energy,
                OmniRange = range,
                OmniAttenuation = 1.36f,
                ShadowEnabled = false,
                DistanceFadeEnabled = false
            };
            parent.AddChild(l);
            _klamathLights.Add(l);
        }
        AddMineWorkLamp("dress:e0:lamp_west",     "MineLamp_WestEntry",   Anchor20100Pt(-33.77f, -12.54f, 0f),  0.00f, 1.05f, 9.5f);
        AddMineWorkLamp("dress:e0:lamp_forklift", "MineLamp_ForkliftBay", Anchor20100Pt(-16.18f,  -4.19f, 0f), -0.96f, 1.35f, 10.5f);
        AddMineWorkLamp("dress:e0:lamp_ladder",   "MineLamp_LadderShaft", Anchor20100Pt( 17.58f,   1.49f, 0f), -0.32f, 1.45f, 11.0f);

        // 7. 100% AUTHENTIC FALLOUT 4 BETHESDA CAVE ROCK MOUNDS, BOULDERS & WALL-FOOT RUBBLE!
        //    Snugly nestled directly into exact raycasted curved wall-toe contours of CaveE0_SculptedCavern.glb
        //    (matching FO2 & FO4 wall-base talus piles; zero chalk-white boulders, zero overlap with timber shoring,
        //    and strict physical hex blocking on every tall mound/boulder!)
        (string Path, Vector3 Pos, float Width, float Yaw, float SinkY, float ScaleY, bool Blocker)[] fo4Rocks =
        {
            // West Tunnel North & South wall-foot rock mounds (strictly East/South of timber shoring -> zero overlap!)
            (KlamathToxicCavesCatalog.CaveMoundRocks02Asset, Anchor20100Pt(-27.55f, -11.20f, 0f), 3.30f, 0.35f, 0.24f, 0.80f, true),
            (KlamathToxicCavesCatalog.BlastedRubble01Asset,  Anchor20100Pt(-25.10f, -10.45f, 0f), 2.55f, 1.40f, 0.16f, 0.65f, false),
            (KlamathToxicCavesCatalog.CaveMoundMud04Asset,   Anchor20100Pt(-22.80f, -10.15f, 0f), 3.10f, 2.15f, 0.22f, 0.72f, true),
            (KlamathToxicCavesCatalog.FloorRockSlab01Asset,  Anchor20100Pt(-31.00f,  -2.95f, 0f), 3.05f, 3.05f, 0.20f, 0.62f, false),
            (KlamathToxicCavesCatalog.CaveMoundRocks04Asset, Anchor20100Pt(-25.20f,  -1.80f, 0f), 3.25f, 2.55f, 0.24f, 0.78f, true),
            (KlamathToxicCavesCatalog.BlastedRubble03Asset,  Anchor20100Pt(-18.60f,   4.45f, 0f), 2.75f, 0.85f, 0.16f, 0.64f, false),

            // NW Gecko Chamber natural curved rock outcrops & wall-foot rubble
            (KlamathToxicCavesCatalog.CaveMoundRocks02Asset, Anchor20100Pt(-10.05f, -11.40f, 0f), 3.45f, 1.15f, 0.24f, 0.82f, true),
            (KlamathToxicCavesCatalog.CaveMoundRocks04Asset, Anchor20100Pt( -7.45f, -12.00f, 0f), 3.35f, 0.25f, 0.24f, 0.78f, true),
            (KlamathToxicCavesCatalog.BlastedRubble03Asset,  Anchor20100Pt( -4.65f,  -8.95f, 0f), 2.50f, 2.40f, 0.16f, 0.64f, false),

            // Central Peninsula rock crags & wall-foot talus (cleanly spaced away from goo bridge & Vault Dweller 20100!)
            (KlamathToxicCavesCatalog.CaveMoundRocks02Asset, Anchor20100Pt( -3.15f,  -2.65f, 0f), 3.25f, 3.85f, 0.24f, 0.80f, true),
            (KlamathToxicCavesCatalog.CaveRockM02Asset,      Anchor20100Pt(  3.25f,  -3.45f, 0f), 2.30f, 1.35f, 0.24f, 0.84f, true),
            (KlamathToxicCavesCatalog.BlastedRubble01Asset,  Anchor20100Pt(  3.45f,  -1.45f, 0f), 2.45f, 0.60f, 0.15f, 0.62f, false),

            // NE Goo Bay rugged limestone outcrops & wall-foot rubble
            (KlamathToxicCavesCatalog.CaveMoundRocks04Asset, Anchor20100Pt(  4.55f, -10.05f, 0f), 3.40f, 0.90f, 0.24f, 0.80f, true),
            (KlamathToxicCavesCatalog.FloorRockSlab02Asset,  Anchor20100Pt(  8.40f,  -8.85f, 0f), 3.20f, 2.75f, 0.22f, 0.74f, true),
            (KlamathToxicCavesCatalog.BlastedRubble03Asset,  Anchor20100Pt( 10.55f,  -4.45f, 0f), 2.55f, 4.10f, 0.16f, 0.62f, false),

            // South Corridor & East Ladder Chamber wall-foot boulders & low 3D stone slabs (zero overlap with shoring or ladder!)
            (KlamathToxicCavesCatalog.FloorRockSlab02Asset,  Anchor20100Pt(-11.45f,   5.25f, 0f), 3.15f, 2.40f, 0.22f, 0.72f, true),
            (KlamathToxicCavesCatalog.CaveMoundMud04Asset,   Anchor20100Pt( 12.15f,  -1.30f, 0f), 3.00f, 1.95f, 0.22f, 0.72f, true),
            (KlamathToxicCavesCatalog.FloorRockSlab01Asset,  Anchor20100Pt( 13.20f,   5.60f, 0f), 3.10f, 2.25f, 0.20f, 0.64f, false),
            (KlamathToxicCavesCatalog.BlastedRubble01Asset,  Anchor20100Pt( 15.95f,  12.35f, 0f), 2.75f, 0.45f, 0.16f, 0.64f, false),
            (KlamathToxicCavesCatalog.CaveRockM03Asset,      Anchor20100Pt( 20.15f,  12.40f, 0f), 2.35f, 3.10f, 0.24f, 0.84f, true),
        };
        for (int ri = 0; ri < fo4Rocks.Length; ri++)
        {
            var (rPath, rPos, rW, rYaw, rSink, rSy, rBlock) = fo4Rocks[ri];
            PlaceGrounded($"dress:e0:rock_{ri}", solidBatches, rPath, rPos, targetW: rW, yaw: rYaw, sinkY: rSink, scaleYMult: rSy,
                solidBlocker: rBlock, blockerShrink: 0.22f);
        }

        // 8. DRAMATIC FO4 COLLAPSED ROCK & RUSTED STEEL GIRDER CAVE-IN BEHIND EAST LADDER CHAMBER (toxic.e0-03!)
        Vector3 collapsePos = Anchor20100Pt(22.04f, 4.85f, 0f);
        PlaceGrounded("dress:e0:collapse_0", solidBatches, KlamathToxicCavesCatalog.CollapseDebris01Asset, collapsePos,
            targetW: 4.85f, yaw: -0.55f, sinkY: 0.12f, scaleYMult: 0.92f, solidBlocker: true, blockerShrink: 0.25f);
        PlaceGrounded("dress:e0:collapse_1", solidBatches, KlamathToxicCavesCatalog.CaveMoundRocks02Asset, collapsePos + new Vector3(-1.30f, 0f, -1.00f),
            targetW: 3.15f, yaw: 1.25f, sinkY: 0.22f, scaleYMult: 0.92f, solidBlocker: true, blockerShrink: 0.20f);
        PlaceGrounded("dress:e0:collapse_2", solidBatches, KlamathToxicCavesCatalog.FloorRockSlab02Asset, collapsePos + new Vector3(-1.80f, 0f, 1.35f),
            targetW: 2.80f, yaw: 2.35f, sinkY: 0.18f, scaleYMult: 0.76f, solidBlocker: true, blockerShrink: 0.20f);

        // 9. Bioluminescent FO4 cave fungus tucked naturally along damp wall footings near the goo pools
        int[] fungusHexes = { 18105, 19713, 19895, 20080 };
        for (int fi = 0; fi < fungusHexes.Length; fi++)
        {
            int fh = fungusHexes[fi];
            float fyaw = HashFloat(fh, 79) * Mathf.Tau;
            PlaceGrounded($"dress:e0:fungus_{fi}", solidBatches, KlamathToxicCavesCatalog.GlowingFungusAsset,
                TilePt(fh, 0f) + new Vector3(0f, 0f, 0.30f), targetW: 0.44f, yaw: fyaw, sinkY: 0.02f);
        }

        // Emit batches cleanly!
        EmitKlamathMultiMeshBatches(parent, shoringPanelBatches, applyWallCutout: true, castShadow: true,
            materialOverride: shoringPanelMat);
        EmitKlamathMultiMeshBatches(parent, shoringPostBatches, applyWallCutout: true, castShadow: true,
            materialOverride: shoringPostMat);
        EmitKlamathMultiMeshBatches(parent, tallCutoutBatches, applyWallCutout: true, castShadow: true);
        EmitKlamathMultiMeshBatches(parent, solidBatches, applyWallCutout: false, castShadow: true);
        EmitKlamathMultiMeshBatches(parent, flatWalkwayBatches, applyWallCutout: false, castShadow: false);
    }

    private void BuildKlamathToxicE0Doors(
        Node3D root,
        KlamathToxicTerrainPlan plan,
        Func<PreviewObject, string> sceneryArt,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null) return;
        var doorsNode = new Node3D { Name = "KlamathToxicE0_Doors" };
        _klamathDoorsNode = doorsNode;
        root.AddChild(doorsNode);

        foreach (PreviewObject doorObj in _layout.Objects)
        {
            if (doorObj.Kind != PreviewKind.Door) continue;
            string art = sceneryArt(doorObj);
            string doorPath = KlamathToxicCavesCatalog.DoorAsset(art);
            ArroyoAsset? asset = LoadArroyoAsset(doorPath);
            if (asset == null) { _toxicMissingCount++; continue; }

            KlamathToxicDoorOpening? opening = plan.Doors.FirstOrDefault(d => d.SourceKey == doorObj.Source.Key);
            WallAxis axis = opening?.Axis ?? WallAxis.X;
            GroundPoint center = opening?.Center ?? doorObj.Position;
            double width = opening?.Width ?? 1.24;
            double height = (opening?.Height ?? 2.24) * 0.885; // Matches bulkheadScaleY = 0.875 flush into 2.38m roof!

            EmitKlamathToxicDoorInstance(doorsNode, doorObj, asset, axis, center, width, height, isElevatorDoor: false, isBunkerDoor: false, pickShapeCache);
        }
    }

    private void EmitKlamathToxicDoorInstance(
        Node3D doorsNode,
        PreviewObject doorObj,
        ArroyoAsset asset,
        WallAxis axis,
        GroundPoint center,
        double width,
        double height,
        bool isElevatorDoor,
        bool isBunkerDoor,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        var pivot = new Node3D { Name = $"KlaToxDoor_{doorObj.Source.Offset}" };
        doorsNode.AddChild(pivot);

        float baseYaw = axis == WallAxis.X ? 0f : -Mathf.Pi * 0.5f;
        Vector3 hingeOffset = axis == WallAxis.X
            ? new Vector3(-(float)(width * 0.5), 0f, 0f)
            : new Vector3(0f, 0f, -(float)(width * 0.5));
        pivot.Position = Point(center, 0f) + hingeOffset;

        Vector3 sz = asset.Bounds.Size;
        bool meshLongZ = sz.Z > sz.X;
        float meshWidth = MathF.Max(0.05f, meshLongZ ? sz.Z : sz.X);
        float meshThick = MathF.Max(0.02f, meshLongZ ? sz.X : sz.Z);
        float meshHeight = MathF.Max(0.05f, sz.Y);

        float sx = (float)width / meshWidth;
        float sy = (float)height / meshHeight;
        float targetThick = isElevatorDoor ? 0.22f : (isBunkerDoor ? 0.18f : 0.10f);
        float st = Math.Clamp(targetThick / meshThick, sx * 0.35f, sx * 2.40f);

        var leaf = new Node3D { Name = "Leaf" };
        pivot.AddChild(leaf);
        leaf.Position = new Vector3((float)(width * 0.5), 0f, 0f);

        float meshRot = meshLongZ ? Mathf.Pi * 0.5f : 0f;
        Vector3 scaleVec = meshLongZ ? new Vector3(st, sy, sx) : new Vector3(sx, sy, st);
        Vector3 centerOff = new(
            -(asset.Bounds.Position.X + sz.X * 0.5f),
            -asset.Bounds.Position.Y,
            -(asset.Bounds.Position.Z + sz.Z * 0.5f));
        Basis meshBasis = new Basis(Vector3.Up, meshRot) * Basis.FromScale(scaleVec);
        var meshRootTf = new Transform3D(meshBasis, Vector3.Zero) * new Transform3D(Basis.Identity, centerOff);

        foreach (ArroyoPart part in asset.Parts)
        {
            Material? doorMat = part.Material;
            Material? baseDoorMat = part.Material ?? (part.Mesh.GetSurfaceCount() > 0 ? part.Mesh.SurfaceGetMaterial(0) : null);
            if (!isElevatorDoor && !isBunkerDoor && baseDoorMat is BaseMaterial3D baseMat)
            {
                // Weather wdoor3.frm into dark rustic industrial wood matching MINEDOR corrugated bulkhead (gecko_e0_alcove_walls.png)
                var weathered = _worldResources.Own((BaseMaterial3D)baseMat.Duplicate());
                weathered.AlbedoColor = new Color(0.52f, 0.42f, 0.34f);
                weathered.Roughness = MathF.Max(weathered.Roughness, 0.88f);
                doorMat = weathered;
            }
            else if (isElevatorDoor && baseDoorMat is BaseMaterial3D elevBaseMat)
            {
                // Patinate bright white elevator steel panels into weathered pre-war gunmetal steel
                var weathered = _worldResources.Own((BaseMaterial3D)elevBaseMat.Duplicate());
                weathered.AlbedoColor = new Color(0.54f, 0.53f, 0.50f);
                weathered.Roughness = MathF.Max(weathered.Roughness, 0.80f);
                doorMat = weathered;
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
        bool alreadyOpen = _doors?.Get(doorObj.Source.Key)?.IsOpen == true;
        var doorVisual = new KlamathDoorVisual(doorObj, pivot, baseYaw, IsFenceGate: false);
        _klamathDoors[doorObj.Source.Key] = doorVisual;
        if (alreadyOpen) PoseKlamathDoor(doorVisual, open: true);

        Transform3D worldDoorTf = new Transform3D(new Basis(Vector3.Up, baseYaw), pivot.Position)
            * new Transform3D(Basis.Identity, leaf.Position)
            * meshRootTf;
        RegisterKlamath3DPickForAsset(doorsNode, doorObj, "exit", asset, worldDoorTf, pickShapeCache);

        float halfW = (float)(width * 0.5);
        Vector3 dHalf = axis == WallAxis.X ? new Vector3(halfW, (float)(height * 0.5), 0.22f) : new Vector3(0.22f, (float)(height * 0.5), halfW);
        Vector3 dCenter = Point(center, (float)(height * 0.5));
        var doorPick = new KlamathInspectorProp(doorObj, new Aabb(dCenter - dHalf, dHalf * 2f), Point(center, 0f), baseYaw, MathF.Max(0.65f, halfW), "exit");
        _klamathInspectorPose[doorObj.Source.Key] = doorPick;
        _klamathInspectorPicks.Add(doorPick);

        if (_bodies.TryGetValue(doorObj.Source.Key, out StaticBody3D? dBody))
            SuppressAllKlamathBodyVisuals(dBody);
    }

    private void BuildKlamathToxicE0PropsAndFx(
        Node3D propsNode,
        Node3D fxNode,
        Func<PreviewObject, string> sceneryArt,
        Func<PreviewObject, string> itemArt,
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null) return;

        _klamathToxicGooShader ??= _resources.Own(new Shader { Code = KlamathToxicGooRiverShaderCode });
        _klamathToxicSteamShader ??= _resources.Own(new Shader { Code = KlamathToxicSteamShaderCode });

        var gooMat = _worldResources.Own(new ShaderMaterial { Shader = _klamathToxicGooShader });
        var gooPlane = _worldResources.Own(new PlaneMesh { Size = new Vector2(2.08f, 2.08f) });
        var steamMat = _worldResources.Own(new ShaderMaterial { Shader = _klamathToxicSteamShader });
        var steamQuad = _worldResources.Own(new QuadMesh { Size = new Vector2(1.05f, 1.85f) });

        // Glowing green goo cap disc seated inside the open top of every barrel7 (RadBarrelGoo)
        var barrelGooDisk = _worldResources.Own(new CylinderMesh { TopRadius = 0.27f, BottomRadius = 0.27f, Height = 0.04f, RadialSegments = 16 });
        var barrelGooMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("4eff26"),
            EmissionEnabled = true,
            Emission = new Color("48ff22"),
            EmissionEnergyMultiplier = 2.4f,
            Roughness = 0.14f,
            Metallic = 0f
        });

        var batchesShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var batchesNoShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var gooPositions = new List<Vector3>();
        var gooLightClusters = new List<Vector3>();

        static void AddBatch(Dictionary<string, List<Transform3D>> dict, string path, Transform3D tf)
        {
            if (!dict.TryGetValue(path, out var list))
                dict[path] = list = new List<Transform3D>();
            list.Add(tf);
        }

        void RegisterPlacedProp(PreviewObject obj, string filterKey, ArroyoAsset asset, Transform3D tf, float yaw, bool solidBlocker, float shrink)
        {
            RegisterKlamath3DPickForAsset(propsNode, obj, filterKey, asset, tf, pickShapeCache);
            Aabb wb = TransformAabb(asset.Bounds, tf);
            Vector3 c = new(wb.Position.X + wb.Size.X * 0.5f, MathF.Max(0f, wb.Position.Y), wb.Position.Z + wb.Size.Z * 0.5f);
            float rad = Math.Clamp(MathF.Max(wb.Size.X, wb.Size.Z) * 0.48f, 0.42f, 1.45f);
            var rec = new KlamathInspectorProp(obj, wb, c, yaw, rad, filterKey);
            _klamathInspectorPose[obj.Source.Key] = rec;
            _klamathInspectorPicks.Add(rec);
            if (solidBlocker)
                solidBounds.Add((wb, shrink));
        }

        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind == PreviewKind.Scenery)
            {
                string art = sceneryArt(obj);
                KlamathToxicPropSpec? spec = KlamathToxicCavesCatalog.TryResolveScenery(
                    art, obj.Source.Header.Pid, obj.Source.Header.Tile, obj.Source.Offset, 0);

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                    SuppressAllKlamathBodyVisuals(body);

                if (spec == null || spec.Category == KlamathToxicPropCategory.SuppressOnly)
                    continue;

                if (spec.Category == KlamathToxicPropCategory.LightSourceOnly)
                {
                    // Warm sunlit daylight streaming into the West Cave Mouth (cols >= 125) vs subtle cave fill deeper inside
                    int col = obj.Source.Header.Tile % 200;
                    bool isEntranceLight = col >= 128;
                    var light = new OmniLight3D
                    {
                        Name = $"ToxicE0Light_{obj.Source.Offset}",
                        Position = Point(obj.Position, isEntranceLight ? 3.2f : 2.65f),
                        LightColor = isEntranceLight ? new Color("ffe1b8") : new Color("c8bda8"),
                        LightEnergy = isEntranceLight ? 1.55f : 0.72f,
                        OmniRange = isEntranceLight ? 13.5f : 10.0f,
                        OmniAttenuation = 1.35f,
                        ShadowEnabled = false,
                        DistanceFadeEnabled = false
                    };
                    fxNode.AddChild(light);
                    _klamathLights.Add(light);
                    _toxicPropCount++;
                    continue;
                }

                if (spec.Category == KlamathToxicPropCategory.RadioactiveGoo)
                {
                    // Rest liquid glowing goo cleanly inside the flat-bottomed -0.056m wet mud floor basins!
                    float yLift = -0.022f + (obj.Source.Offset % 7) * 0.0005f;
                    Vector3 wp = Point(obj.Position, yLift);
                    gooPositions.Add(wp);
                    _toxicGooCount++;

                    if (!gooLightClusters.Any(c => c.DistanceSquaredTo(wp) < 3.6f * 3.6f))
                    {
                        gooLightClusters.Add(wp);
                        var gooLight = new OmniLight3D
                        {
                            Name = $"ToxicGooGlow_{obj.Source.Offset}",
                            Position = wp + new Vector3(0f, 0.72f, 0f),
                            LightColor = new Color("56ff3a"),
                            LightEnergy = 1.15f,
                            OmniRange = 6.4f,
                            OmniAttenuation = 1.48f,
                            ShadowEnabled = false,
                            DistanceFadeEnabled = false
                        };
                        fxNode.AddChild(gooLight);
                        _klamathLights.Add(gooLight);
                    }

                    var gooBounds = new Aabb(wp - new Vector3(0.62f, 0.04f, 0.62f), new Vector3(1.24f, 0.14f, 1.24f));
                    var gooRec = new KlamathInspectorProp(obj, gooBounds, wp, 0f, 0.62f, "scenery");
                    _klamathInspectorPose[obj.Source.Key] = gooRec;
                    _klamathInspectorPicks.Add(gooRec);
                    continue;
                }

                if (spec.Category == KlamathToxicPropCategory.ToxicSteam)
                {
                    Vector3 wp = Point(obj.Position, 0.94f);
                    var steamRoot = new Node3D { Name = $"ToxicSteam_{obj.Source.Offset}", Position = wp };
                    steamRoot.AddChild(new MeshInstance3D { Mesh = steamQuad, MaterialOverride = steamMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
                    steamRoot.AddChild(new MeshInstance3D { Mesh = steamQuad, MaterialOverride = steamMat, Rotation = new Vector3(0f, Mathf.Pi * 0.5f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
                    fxNode.AddChild(steamRoot);
                    _toxicPropCount++;
                    continue;
                }

                if (spec.Category == KlamathToxicPropCategory.LadderDown)
                {
                    // Authentic FO4 Toxic Caves concrete bunker shaft collar (BldConcSmFlrPlatHolePipe01) + dark inner pit + metal ladder!
                    Vector3 wp = Point(obj.Position, 0f);
                    var pitRoot = new Node3D { Name = $"ToxicE0_LadderDown_{obj.Source.Offset}", Position = wp };
                    propsNode.AddChild(pitRoot);

                    // Centered circular subterranean shaft interior disc strictly INSIDE the concrete collar opening (zero outer bleed!)
                    var holeMesh = _worldResources.Own(new CylinderMesh { TopRadius = 0.56f, BottomRadius = 0.56f, Height = 0.02f, RadialSegments = 28 });
                    var holeMat = _worldResources.Own(new StandardMaterial3D { AlbedoColor = new Color("040404"), Roughness = 1.0f, Metallic = 0f });
                    pitRoot.AddChild(new MeshInstance3D
                    {
                        Mesh = holeMesh,
                        MaterialOverride = holeMat,
                        Position = new Vector3(0f, 0.014f, 0f),
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                    });

                    // Authentic FO4 Toxic Caves weathered concrete circular shaft collar seated deeply into the cave earth!
                    string collarPath = KlamathToxicCavesCatalog.LadderPitCollarAsset;
                    ArroyoAsset? collarAsset = LoadArroyoAsset(collarPath);
                    if (collarAsset != null)
                    {
                        Transform3D collarTf = GroundedTransform(collarAsset, wp, 2.08f, 0.35f, sinkY: 0.08f, scaleYMult: 0.90f);
                        bool cSolid = false, cShadow = true, cCutout = false;
                        float cShrink = 0.12f;
                        if (ResolveAuthoredPropPlacement(
                            $"dress:e0:ladder_collar_{obj.Source.Offset}", "dressing", "LadderPitCollar",
                            ref collarPath, ref collarAsset, ref collarTf,
                            ref cSolid, ref cShrink, ref cShadow, ref cCutout, out bool cHidden) && !cHidden)
                        {
                            AddBatch(cShadow ? batchesShadow : batchesNoShadow, collarPath, collarTf);
                        }
                        if (!cHidden)
                            RegisterKlamath3DPickForAsset(propsNode, obj, "scenery", collarAsset, collarTf, pickShapeCache);
                    }
                    else
                    {
                        _toxicMissingCount++;
                    }

                    // Real FO4 metal ladder descending cleanly down inside the open concrete shaft (top rails rise ~0.50m above collar!)
                    string ladderPath = KlamathToxicCavesCatalog.MetalLadderAsset;
                    ArroyoAsset? ladderAsset = LoadArroyoAsset(ladderPath);
                    if (ladderAsset != null)
                    {
                        float ladScale = 0.56f / MathF.Max(0.05f, MathF.Max(ladderAsset.Bounds.Size.X, ladderAsset.Bounds.Size.Z));
                        float ladTotalH = ladderAsset.Bounds.Size.Y * ladScale;
                        float ladSink = MathF.Max(0f, ladTotalH - 0.52f);
                        Transform3D ladTf = GroundedTransform(ladderAsset, wp + new Vector3(0.22f, 0f, -0.22f), 0.56f, -Mathf.Pi * 0.25f, sinkY: ladSink, scaleYMult: 1.0f);
                        bool lSolid = false, lShadow = true, lCutout = false;
                        float lShrink = 0.12f;
                        if (ResolveAuthoredPropPlacement(
                            $"dress:e0:metal_ladder_{obj.Source.Offset}", "dressing", "MetalLadder",
                            ref ladderPath, ref ladderAsset, ref ladTf,
                            ref lSolid, ref lShrink, ref lShadow, ref lCutout, out bool lHidden) && !lHidden)
                        {
                            AddBatch(lShadow ? batchesShadow : batchesNoShadow, ladderPath, ladTf);
                        }
                        if (!lHidden)
                            RegisterKlamath3DPickForAsset(propsNode, obj, "scenery", ladderAsset, ladTf, pickShapeCache);
                    }

                    var pitBounds = new Aabb(wp - new Vector3(0.95f, 0.05f, 0.95f), new Vector3(1.90f, 0.95f, 1.90f));
                    var pitRec = new KlamathInspectorProp(obj, pitBounds, wp, 0f, 0.92f, "scenery");
                    _klamathInspectorPose[obj.Source.Key] = pitRec;
                    _klamathInspectorPicks.Add(pitRec);
                    _toxicPropCount++;
                    continue;
                }

                if (string.IsNullOrEmpty(spec.AssetPath))
                    continue;

                ArroyoAsset? asset = LoadArroyoAsset(spec.AssetPath);
                if (asset == null)
                {
                    _toxicMissingCount++;
                    continue;
                }

                // Clean open-floor positioning for Elevation 0 Alcove furniture (CaveE0_SculptedCavern carves >=1.5m clearance around every item!)
                Vector3 pos = Point(obj.Position, spec.MountHeightY);
                float yaw = spec.YawRadians;
                float targetW = spec.TargetWidth;
                float scaleY = spec.ScaleYMult;

                if (obj.Source.Header.Tile == 24305) // tblrust3.frm — Rusted Metal Table in SE alcove corner
                {
                    pos += new Vector3(-0.32f, 0f, -0.10f);
                    yaw = 0.0f;
                    targetW = 1.56f;
                }
                else if (obj.Source.Header.Tile == 23710) // table3.frm — Broken Wooden Table beside Locker
                {
                    pos += new Vector3(0.18f, 0f, 0.34f);
                    yaw = 0.52f;
                    targetW = 1.02f;
                }
                else if (obj.Source.Header.Tile == 23705) // boxes2.frm — Stacked Wooden Crates in NE alcove corner
                {
                    pos += new Vector3(-0.24f, 0f, 0.24f);
                    yaw = -0.30f;
                    targetW = 0.96f;
                }

                // Compute scale matching TargetHeight when explicitly specified for upright furniture/barrels
                if (spec.TargetHeight > 0.1f && asset.Bounds.Size.Y > 0.01f)
                {
                    float wMax = MathF.Max(0.05f, MathF.Max(asset.Bounds.Size.X, asset.Bounds.Size.Z));
                    float uniformScale = targetW / wMax;
                    float curH = asset.Bounds.Size.Y * uniformScale;
                    if (curH > 0.01f)
                        scaleY = Math.Clamp(spec.TargetHeight / curH, 0.55f, 1.65f);
                }

                Transform3D tf = GroundedTransform(asset, pos, targetW, yaw, sinkY: spec.SinkY, scaleYMult: scaleY);
                string effPath = spec.AssetPath;
                ArroyoAsset effAsset = asset;
                bool effSolid = spec.SolidBlocker;
                float effShrink = spec.BlockerShrink;
                bool effShadow = spec.CastShadow;
                bool effCutout = false;
                bool emitBatch = ResolveAuthoredPropPlacement(
                    obj.Source.Key, "map_object", $"{spec.DisplayLabel}_{obj.Source.Offset}",
                    ref effPath, ref effAsset, ref tf,
                    ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                    out bool hidden, sourceObject: obj, filterKey: "scenery");
                if (hidden) continue;
                if (emitBatch)
                    AddBatch(effShadow ? batchesShadow : batchesNoShadow, effPath, tf);

                // Open Radioactive Goo Barrels (barrel7): add glowing green goo liquid inside the open rim!
                if (spec.Category == KlamathToxicPropCategory.RadBarrelGoo)
                {
                    Aabb bWb = TransformAabb(effAsset.Bounds, tf);
                    Vector3 topCenter = new(bWb.Position.X + bWb.Size.X * 0.5f, bWb.End.Y - 0.07f, bWb.Position.Z + bWb.Size.Z * 0.5f);
                    fxNode.AddChild(new MeshInstance3D
                    {
                        Name = $"RadBarrelGooTop_{obj.Source.Offset}",
                        Mesh = barrelGooDisk,
                        MaterialOverride = barrelGooMat,
                        Position = topCenter,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                    });
                }

                // Pixel-accurate Layer-4 3D mesh picking on every interactive / inspectable prop & rock!
                bool registerPick = spec.Category is KlamathToxicPropCategory.RadBarrelClosed
                    or KlamathToxicPropCategory.RadBarrelGoo
                    or KlamathToxicPropCategory.Furniture
                    or KlamathToxicPropCategory.Clutter
                    or KlamathToxicPropCategory.CaveRock;
                if (registerPick)
                    RegisterPlacedProp(obj, "scenery", effAsset, tf, yaw, effSolid, effShrink);

                _toxicPropCount++;
            }
            else if (obj.Kind == PreviewKind.Item)
            {
                int pid = obj.Source.Header.Pid;
                string stem = KlamathCanyonCatalog.NormalizeStem(itemArt(obj));
                bool isLocker = pid == KlamathToxicCavesCatalog.Locker5Pid || stem == "locker5";
                if (!isLocker) continue;

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                {
                    SuppressAllKlamathBodyVisuals(body);
                    body.SetMeta("prop_model", true);
                }

                const string rustyLockerPath = "res://Assets/Klamath/ToxicCaves/Kla_Tox_MilitaryLocker.glb";
                string lockerPath = ResourceLoader.Exists(rustyLockerPath) ? rustyLockerPath : KlamathToxicCavesCatalog.MilitaryLockerAsset;
                ArroyoAsset? lockerAsset = LoadArroyoAsset(lockerPath);
                if (lockerAsset == null) { _toxicMissingCount++; continue; }

                // GECKO verified (gecko_e0_alcove_nowalls.png): upright tall rusted metal locker at 23712 against NW/SW alcove wall,
                // louvered front door facing SE (+Z/+X into the alcove)!
                Vector3 pos = Point(obj.Position, 0f) + new Vector3(0.18f, 0f, 0.22f);
                float yaw = 0.22f; // Kla_Tox_MilitaryLocker front louvers face +Z -> slightly angled SE into alcove
                float wMax = MathF.Max(0.05f, MathF.Max(lockerAsset.Bounds.Size.X, lockerAsset.Bounds.Size.Z));
                float scaleY = Math.Clamp(1.88f / MathF.Max(0.05f, lockerAsset.Bounds.Size.Y * (0.76f / wMax)), 0.70f, 1.45f);
                Transform3D tf = GroundedTransform(lockerAsset, pos, 0.76f, yaw, sinkY: 0.01f, scaleYMult: scaleY);
                bool effSolid = true, effShadow = true, effCutout = false;
                float effShrink = 0.12f;
                bool emitLocker = ResolveAuthoredPropPlacement(
                    obj.Source.Key, "map_object", $"MilitaryLocker_{obj.Source.Offset}",
                    ref lockerPath, ref lockerAsset, ref tf,
                    ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                    out bool hiddenLocker, sourceObject: obj, filterKey: "item");
                if (hiddenLocker) continue;
                if (emitLocker)
                    AddBatch(effShadow ? batchesShadow : batchesNoShadow, lockerPath, tf);
                RegisterPlacedProp(obj, "item", lockerAsset, tf, yaw, solidBlocker: effSolid, shrink: effShrink);
                _toxicPropCount++;
            }
        }

        // Emit all physical E0 3D props cleanly via GPU MultiMesh batches!
        EmitKlamathMultiMeshBatches(propsNode, batchesShadow, applyWallCutout: false, castShadow: true);
        EmitKlamathMultiMeshBatches(propsNode, batchesNoShadow, applyWallCutout: false, castShadow: false);

        // Emit seamless glowing radioactive goo pools!
        if (gooPositions.Count > 0)
        {
            var gooMulti = _worldResources.Own(new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = gooPlane,
                InstanceCount = gooPositions.Count,
                VisibleInstanceCount = gooPositions.Count
            });
            for (int i = 0; i < gooPositions.Count; i++)
                SetMultiMeshInstanceTransform(gooMulti, i, new Transform3D(Basis.Identity, gooPositions[i]));
            fxNode.AddChild(new MultiMeshInstance3D
            {
                Name = "ToxicGooRiverBatch",
                Multimesh = gooMulti,
                MaterialOverride = gooMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        // Dedicated subtle cavern ambient fill lights in East Ladder Chamber & South Alcove so sculpted rock strata shine!
        void AddCaveFill(string name, int tile, float y, Color col, float energy, float range)
        {
            var l = new OmniLight3D
            {
                Name = name,
                Position = Point(FalloutGrid.HexCenter(tile) - _layout.Origin, y),
                LightColor = col,
                LightEnergy = energy,
                OmniRange = range,
                OmniAttenuation = 1.42f,
                ShadowEnabled = false,
                DistanceFadeEnabled = false
            };
            fxNode.AddChild(l);
            _klamathLights.Add(l);
        }

        AddCaveFill("CaveFill_WestTunnel", 18527, 2.8f, new Color("d8c3a2"), 0.85f, 11.5f);
        AddCaveFill("CaveFill_NorthWestBay", 18109, 2.6f, new Color("9ab886"), 0.72f, 9.5f);
        AddCaveFill("CaveFill_AlcoveInterior", 23908, 2.4f, new Color("e8bf8a"), 0.95f, 8.5f);
        AddCaveFill("CaveFill_EastLadder", 20681, 2.7f, new Color("cbb89c"), 0.92f, 11.5f);
    }

    // -------------------------------------------------------------------------------------------------------------
    // Elevation 2: Modular Individual-Asset Pre-War Military Bunker & Sentry Bot Level (AGENTS.md §§12, 13, 15, 16)
    // Zero monolithic merged GLBs — every wall module, doorway arch, corner column, console, server tower, armory
    // shelf, desk, locker, table, chair, and FO4 dressing prop is placed individually via ResolveAuthoredPropPlacement
    // so the user can inspect, move, rotate, hide, swap, or extend every piece freely in the Godot Map Editor!
    // -------------------------------------------------------------------------------------------------------------

    private void BuildKlamathToxicElevation2(
        Func<int, string> tileArt,
        Func<PreviewObject, string> wallArt,
        Func<PreviewObject, string> sceneryArt,
        Func<PreviewObject, string> itemArt)
    {
        if (_layout == null || _campaign == null) return;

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
            return sprite == null ? Array.Empty<WallSegment>() : WallFootprint.Of(sprite, h.Tile, h.X, h.Y, _layout.Origin, baseBand: 0);
        }

        _klamathToxicPlan = KlamathToxicCavesBuilder.Build(
            _campaign.CurrentMap,
            2,
            _layout.Floors,
            _layout.Objects,
            _layout.Origin,
            tileArt,
            wallArt,
            sceneryArt,
            ResolveFootprint);

        _klamathToxicRoot = new Node3D { Name = "KlamathToxicCaves_E2_Modular" };
        _world.AddChild(_klamathToxicRoot);

        // 1. Editable PBR Pre-War Military Bunker Floor (concrete tiles + rusted FO4 steel grates + outer dark bedrock)
        _klamathToxicFloorNode = new Node3D { Name = "KlamathToxicE2_BunkerFloor" };
        _klamathToxicRoot.AddChild(_klamathToxicFloorNode);
        BuildKlamathToxicE2FloorMesh(_klamathToxicFloorNode, _klamathToxicPlan);

        // 2. Solid Double-Sided Modular Fallout 4 HighTech Military Bunker Walls, Doorway Arches, Porthole Window & Corner Columns
        _klamathToxicWallsNode = new Node3D { Name = "KlamathToxicE2_ModularWalls" };
        _klamathToxicRoot.AddChild(_klamathToxicWallsNode);
        var pickShapeCache = new Dictionary<Mesh, Shape3D>();
        var solidBounds = new List<(Aabb Bounds, float ShrinkMargin)>();
        var (snappedWindowPos, snappedDoors) = BuildKlamathToxicE2ModularWalls(_klamathToxicWallsNode, _klamathToxicPlan, sceneryArt);

        // 3. All 11 Animated Bunker & Elevator Doors snapped dead-center into modular doorway arches
        BuildKlamathToxicE2Doors(_klamathToxicRoot, snappedDoors, sceneryArt, pickShapeCache);

        // 4. Every .map Scenery Object, Container Item & Individual FO4 Mod Bunker Dressing Prop (100% ResolveAuthoredPropPlacement!)
        _klamathToxicPropsNode = new Node3D { Name = "KlamathToxicE2_PhysicalProps" };
        _klamathToxicRoot.AddChild(_klamathToxicPropsNode);
        _klamathToxicFxNode = new Node3D { Name = "KlamathToxicE2_GlassAndLights" };
        _klamathToxicRoot.AddChild(_klamathToxicFxNode);
        BuildKlamathToxicE2PropsAndFx(_klamathToxicPropsNode, _klamathToxicFxNode, sceneryArt, itemArt, snappedWindowPos, solidBounds, pickShapeCache);
        BuildKlamathToxicE2Dressing(_klamathToxicPropsNode, _klamathToxicFxNode, solidBounds);

        // 5. Suppress ALL provisional 2D/cube wall visuals on E2 (HexNavigation wall blocking remains 100% active!)
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind == PreviewKind.Wall && _bodies.TryGetValue(obj.Source.Key, out StaticBody3D? wBody))
                SuppressAllKlamathBodyVisuals(wBody);
        }

        // 6. Synchronize 3D physical prop footprints (shelves, consoles, servers, desks, lockers, tables, crates) with HexNavigation!
        RegisterKlamath3DFootprintBlockers(PrologueWorldMap.ToxicCaves, solidBounds, _activeCaveVoxelBlockedHexes);

        GD.Print($"KLAMATH_TOXIC_3D_OK: mode=MODULAR_BUNKER_E2, elev=2, tiles={_klamathToxicPlan.TileCount}, wallRuns={_klamathToxicPlan.WallRuns.Length}, corners={_klamathToxicPlan.Corners.Length}, doors={_klamathDoors.Count}, props={_toxicPropCount}, blockers={solidBounds.Count}, lights={_klamathLights.Count}, missing={_toxicMissingCount}.");
    }

    private void BuildKlamathToxicE2FloorMesh(Node3D parent, KlamathToxicTerrainPlan plan)
    {
        if (plan.Indices.Length == 0) return;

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
            cols[i] = new Color(plan.VertexColors[i * 4], plan.VertexColors[i * 4 + 1], plan.VertexColors[i * 4 + 2], plan.VertexColors[i * 4 + 3]);
        }

        ApplyAuthoredTerrainDeltaToMesh(verts, norms, plan.Indices);
        Aabb terrainBounds = ComputeVertexAabb(verts);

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

        _klamathToxicE2FloorShader ??= _resources.Own(new Shader { Code = KlamathToxicE2FloorShaderCode });
        var mat = _worldResources.Own(new ShaderMaterial { Shader = _klamathToxicE2FloorShader });

        Texture2D? LoadTex(string path) => ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
        string td = KlamathToxicCavesCatalog.ToxicTexDir;
        const string dt = "res://Assets/Klamath/Downtown/Textures/";

        if (LoadTex(td + "KlaTox_BunkerFloor_albedo.png") is { } ba) mat.SetShaderParameter("bunker_albedo", ba);
        if (LoadTex(td + "KlaTox_BunkerFloor_normal.png") is { } bn) mat.SetShaderParameter("bunker_normal", bn);
        if (LoadTex(td + "KlaTox_BunkerFloor_orm.png") is { } bo) mat.SetShaderParameter("bunker_orm", bo);

        // Authentic FO4 dark rusted industrial steel floor grating (replaces duplicate BunkerGrate texture!)
        if (LoadTex(dt + "KlaStreet_FO4GrateIron_albedo.png") is { } ga) mat.SetShaderParameter("grate_albedo", ga);
        if (LoadTex(dt + "KlaStreet_FO4GrateIron_normal.png") is { } gn) mat.SetShaderParameter("grate_normal", gn);
        if (LoadTex(dt + "KlaStreet_FO4GrateIron_orm.png") is { } go) mat.SetShaderParameter("grate_orm", go);

        if (LoadTex(td + "KlaTox_FO4CaveMud_albedo.png") is { } oa) mat.SetShaderParameter("outer_albedo", oa);
        if (LoadTex(td + "KlaTox_FO4CaveMud_normal.png") is { } on) mat.SetShaderParameter("outer_normal", on);

        var terrainMeshNode = new MeshInstance3D
        {
            Name = "KlamathToxicE2_TerrainMesh",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        parent.AddChild(terrainMeshNode);
        RegisterAuthoredTerrainMesh(
            terrainMeshNode,
            mat,
            terrainBounds,
            new[] { "Bunker Concrete (Base)", "Steel Floor Grate (R)", "Oil & Grime (G)", "Subterranean Bedrock (B)" });

        var skirtMesh = _worldResources.Own(new PlaneMesh { Size = new Vector2(360f, 360f) });
        var skirtMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("0b0a09"),
            Roughness = 0.98f,
            Metallic = 0f
        });
        Vector3 midPt = _layout != null
            ? Point(FalloutGrid.HexCenter(17882) - _layout.Origin, -0.85f)
            : new Vector3(0f, -0.85f, 0f);
        parent.AddChild(new MeshInstance3D
        {
            Name = "KlamathToxicOuterSkirt",
            Mesh = skirtMesh,
            MaterialOverride = skirtMat,
            Position = midPt,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }

    private sealed record ModularWallKitSpec(
        string KeyPrefix,
        string LabelPrefix,
        string FullPrimaryAsset,
        string HalfAsset,
        string QuarterAsset,
        string ShortAsset,
        string EndCapAsset,
        string CornerLAsset,
        string CornerTightAsset,
        string JunctionTAsset,
        string JunctionXAsset,
        float ScaleY,
        Func<int, int, int, double, double, (string AssetPath, float ExtraYaw, bool IsBroken, uint Seed)>? ChooseFullPanel = null,
        Func<int, int, int, double, double, (string AssetPath, float ExtraYaw, bool IsBroken, uint Seed)>? ChooseHalfPanel = null,
        Action<KlamathToxicWallRun, double, double, uint>? OnBrokenPanelPlaced = null,
        Action<GroundPoint>? OnMidBayColumn = null);

    /// <summary>
    /// Emits a watertight, zero-overlap modular wall network (SewerKit or BunkerKit) from welded orthogonal runs:
    /// detects every L-Corner, Tight L-Corner, 3-way T-Junction, and 4-way Cross (+) Junction, reserves each junction's
    /// exact arm footprint out of the crossing runs (zero walls stabbing through each other!), and tiles the remaining
    /// unobstructed straight spans with proportional un-stretched modular lengths (<c>3.2m</c>, <c>1.6m</c>, <c>0.8m</c>, <c>0.4m</c>).
    /// </summary>
    private void EmitModularWallNetwork(
        KlamathToxicWallRun[] runs,
        List<(double From, double To, string AssetPath, string Key, string Label)>[] preCarvedPerRun,
        ModularWallKitSpec kit,
        Dictionary<string, List<Transform3D>> wallCutoutBatches)
    {
        static void AddBatch(Dictionary<string, List<Transform3D>> dict, string assetPath, Transform3D tf)
        {
            if (!dict.TryGetValue(assetPath, out var list))
                dict[assetPath] = list = new List<Transform3D>();
            list.Add(tf);
        }

        void PlaceStraightModule(string authKey, string label, string assetPath, Vector3 centerPos, float targetLenX, float yaw)
        {
            ArroyoAsset? asset = LoadArroyoAsset(assetPath);
            if (asset == null) { _toxicMissingCount++; return; }
            Vector3 sz = asset.Bounds.Size;
            float sx = targetLenX / MathF.Max(0.05f, sz.X);
            Basis rot = new(Vector3.Up, yaw);
            Basis basis = rot * Basis.FromScale(new Vector3(sx, kit.ScaleY, 1.0f));
            Vector3 anchor = asset.Bounds.Position + new Vector3(sz.X * 0.5f, 0f, sz.Z * 0.5f);
            var tf = new Transform3D(basis, centerPos - basis * anchor);

            string effPath = assetPath;
            ArroyoAsset effAsset = asset;
            bool effSolid = false, effShadow = true, effCutout = true;
            float effShrink = 0.08f;
            bool emit = ResolveAuthoredPropPlacement(
                authKey, "dressing", label,
                ref effPath, ref effAsset, ref tf,
                ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                out bool hidden, filterKey: "wall");
            if (!hidden && emit)
                AddBatch(wallCutoutBatches, effPath, tf);
        }

        // Junction pieces (Corner_L, Corner_Tight, Junction_T, Junction_X, EndCap) have their exact centerline
        // intersection at local (0, 0, 0) in Blender -> pivot directly on worldCenterPos (NEVER Bounds.Center)!
        void PlaceJunctionModule(string authKey, string label, string assetPath, Vector3 worldCenterPos, float yaw)
        {
            ArroyoAsset? asset = LoadArroyoAsset(assetPath);
            if (asset == null) { _toxicMissingCount++; return; }
            Basis basis = new Basis(Vector3.Up, yaw) * Basis.FromScale(new Vector3(1.0f, kit.ScaleY, 1.0f));
            Vector3 anchor = new(0f, asset.Bounds.Position.Y, 0f);
            var tf = new Transform3D(basis, worldCenterPos - basis * anchor);

            string effPath = assetPath;
            ArroyoAsset effAsset = asset;
            bool effSolid = false, effShadow = true, effCutout = true;
            float effShrink = 0.08f;
            bool emit = ResolveAuthoredPropPlacement(
                authKey, "dressing", label,
                ref effPath, ref effAsset, ref tf,
                ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                out bool hidden, filterKey: "wall");
            if (!hidden && emit)
                AddBatch(wallCutoutBatches, effPath, tf);
        }

        // 1. Collect all unique X x Z intersection joints (excluding any point falling inside a doorway/window span)
        var rawJoints = new List<(int Xi, int Zi, GroundPoint Pt)>();
        bool InsidePreCarved(int ri, double along) => preCarvedPerRun[ri].Any(c => along >= c.From - 0.14 && along <= c.To + 0.14);

        for (int xi = 0; xi < runs.Length; xi++)
        {
            if (runs[xi].Axis != WallAxis.X) continue;
            for (int zi = 0; zi < runs.Length; zi++)
            {
                if (runs[zi].Axis != WallAxis.Z) continue;
                var xr = runs[xi];
                var zr = runs[zi];
                if (zr.Perp < xr.From - 0.28 || zr.Perp > xr.To + 0.28
                    || xr.Perp < zr.From - 0.28 || xr.Perp > zr.To + 0.28)
                    continue;
                if (InsidePreCarved(xi, zr.Perp) || InsidePreCarved(zi, xr.Perp))
                    continue;

                var pt = new GroundPoint(zr.Perp, xr.Perp);
                if (rawJoints.Any(j => Math.Abs(j.Pt.X - pt.X) < 0.36 && Math.Abs(j.Pt.Z - pt.Z) < 0.36))
                    continue;
                rawJoints.Add((xi, zi, pt));
            }
        }

        // 2. For every joint, measure clearance along each active arm (W, E, N, S) to endpoints, doorways & neighboring joints,
        //    select the exact watertight L / Tight-L / T / X / EndCap piece, and reserve its exact arm intervals!
        var reservedPerRun = Enumerable.Range(0, runs.Length)
            .Select(ri => preCarvedPerRun[ri].Select(c => (c.From, c.To)).ToList())
            .ToArray();

        double MeasureArmClearance(int ri, double along, int dirSign)
        {
            var r = runs[ri];
            double best = dirSign > 0 ? (r.To - along) : (along - r.From);
            foreach (var c in preCarvedPerRun[ri])
            {
                if (dirSign > 0 && c.From >= along - 0.05)
                    best = Math.Min(best, Math.Max(0.0, c.From - along));
                else if (dirSign < 0 && c.To <= along + 0.05)
                    best = Math.Min(best, Math.Max(0.0, along - c.To));
            }
            foreach (var oj in rawJoints)
            {
                double oAlong;
                if (r.Axis == WallAxis.X && oj.Xi == ri) oAlong = oj.Pt.X;
                else if (r.Axis == WallAxis.Z && oj.Zi == ri) oAlong = oj.Pt.Z;
                else continue;
                double delta = (oAlong - along) * dirSign;
                if (delta > 0.05)
                    best = Math.Min(best, delta * 0.5 - 0.01);
            }
            return Math.Max(0.0, best);
        }

        for (int ji = 0; ji < rawJoints.Count; ji++)
        {
            var (xi, zi, pt) = rawJoints[ji];
            double clearW = MeasureArmClearance(xi, pt.X, -1);
            double clearE = MeasureArmClearance(xi, pt.X, +1);
            double clearN = MeasureArmClearance(zi, pt.Z, -1);
            double clearS = MeasureArmClearance(zi, pt.Z, +1);

            bool hasW = clearW > 0.42;
            bool hasE = clearE > 0.42;
            bool hasN = clearN > 0.42;
            bool hasS = clearS > 0.42;
            int arms = (hasW ? 1 : 0) + (hasE ? 1 : 0) + (hasN ? 1 : 0) + (hasS ? 1 : 0);

            double minActiveClear = double.MaxValue;
            if (hasW) minActiveClear = Math.Min(minActiveClear, clearW);
            if (hasE) minActiveClear = Math.Min(minActiveClear, clearE);
            if (hasN) minActiveClear = Math.Min(minActiveClear, clearN);
            if (hasS) minActiveClear = Math.Min(minActiveClear, clearS);
            if (arms == 0) minActiveClear = 0.0;

            string jAsset = kit.EndCapAsset;
            string jKind = "JointCap";
            float jYaw = 0f;
            double armReach = 0.19;

            if (arms == 4 && minActiveClear >= 0.78)
            {
                jAsset = kit.JunctionXAsset;
                jKind = "JunctionX";
                jYaw = 0f;
                armReach = 0.80;
            }
            else if (arms == 3 && minActiveClear >= 0.78)
            {
                jAsset = kit.JunctionTAsset;
                jKind = "JunctionT";
                armReach = 0.80;
                // Junction_T at yaw=0 has crossbar (-X,+X) + stem (+Z) -> missing North (-Z)
                if (!hasN) jYaw = 0f;
                else if (!hasW) jYaw = Mathf.Pi * 0.5f;
                else if (!hasS) jYaw = Mathf.Pi;
                else jYaw = -Mathf.Pi * 0.5f;
            }
            else if (arms == 2 && (hasW ^ hasE) && (hasN ^ hasS))
            {
                // Corner_L / Corner_Tight at yaw=0 has arms (+X, +Z) -> East & South
                if (hasE && hasS) jYaw = 0f;
                else if (hasE && hasN) jYaw = Mathf.Pi * 0.5f;
                else if (hasW && hasN) jYaw = Mathf.Pi;
                else jYaw = -Mathf.Pi * 0.5f;

                if (minActiveClear >= 0.78)
                {
                    jAsset = kit.CornerLAsset;
                    jKind = "CornerL";
                    armReach = 0.80;
                }
                else if (minActiveClear >= 0.38)
                {
                    jAsset = kit.CornerTightAsset;
                    jKind = "CornerTight";
                    armReach = 0.40;
                }
            }

            PlaceJunctionModule(
                $"{kit.KeyPrefix}_j{ji}_{jKind}",
                $"{kit.LabelPrefix}_{jKind}_{ji}",
                jAsset,
                Point(pt, 0f),
                jYaw);

            // Reserve exact arm footprints on BOTH crossing runs so straight panels NEVER stab into the junction!
            double resX0 = pt.X - (hasW ? armReach : 0.19);
            double resX1 = pt.X + (hasE ? armReach : 0.19);
            double resZ0 = pt.Z - (hasN ? armReach : 0.19);
            double resZ1 = pt.Z + (hasS ? armReach : 0.19);
            reservedPerRun[xi].Add((resX0, resX1));
            reservedPerRun[zi].Add((resZ0, resZ1));
        }

        // 3. Emit pre-carved doorway/window panels and tile every unobstructed straight span with modular un-stretched pieces!
        for (int ri = 0; ri < runs.Length; ri++)
        {
            KlamathToxicWallRun run = runs[ri];
            float runYaw = run.Axis == WallAxis.X ? 0f : -Mathf.Pi * 0.5f;

            // Emit pre-carved doorways & windows
            foreach (var c in preCarvedPerRun[ri])
            {
                double mid = (c.From + c.To) * 0.5;
                float len = (float)Math.Max(0.45, c.To - c.From);
                PlaceStraightModule(c.Key, c.Label, c.AssetPath, Point(run.PointAt(mid), 0f), len, runYaw);
            }

            // Merge & sort all reserved intervals (doorways + windows + L/T/X junction arms)
            var res = reservedPerRun[ri];
            res.Sort((a, b) => a.From.CompareTo(b.From));
            var solidSpans = new List<(double From, double To)>();
            double cursor = run.From;
            foreach (var rSpan in res)
            {
                if (rSpan.From - cursor >= 0.12)
                    solidSpans.Add((cursor, rSpan.From));
                cursor = Math.Max(cursor, rSpan.To);
            }
            if (run.To - cursor >= 0.12)
                solidSpans.Add((cursor, run.To));

            // Tile each solid span using modular lengths (3.20m, 1.60m, 0.80m, 0.40m) keeping scale distortion near 1.0!
            for (int si = 0; si < solidSpans.Count; si++)
            {
                var (sFrom, sTo) = solidSpans[si];
                double spanLen = sTo - sFrom;
                var pieceNominals = new List<double>();
                if (spanLen < 0.58)
                {
                    pieceNominals.Add(0.40);
                }
                else if (spanLen < 1.18)
                {
                    pieceNominals.Add(0.80);
                }
                else if (spanLen < 2.28)
                {
                    pieceNominals.Add(1.60);
                }
                else
                {
                    int fullCount = (int)Math.Floor(spanLen / 3.20);
                    double rem = spanLen - fullCount * 3.20;
                    for (int k = 0; k < fullCount; k++)
                        pieceNominals.Add(3.20);
                    if (rem >= 2.28)
                        pieceNominals.Add(3.20);
                    else if (rem >= 1.18)
                        pieceNominals.Add(1.60);
                    else if (rem >= 0.56)
                        pieceNominals.Add(0.80);
                    else if (rem >= 0.28 && fullCount == 0)
                        pieceNominals.Add(0.40);
                    // Small remainder < 0.56m distributes seamlessly across existing pieces (max ~5-8% stretch!)
                }

                double nomSum = pieceNominals.Sum();
                double scaleFactor = spanLen / Math.Max(0.10, nomSum);
                double pCursor = sFrom;

                for (int pi = 0; pi < pieceNominals.Count; pi++)
                {
                    double nom = pieceNominals[pi];
                    double actualLen = nom * scaleFactor;
                    double pMid = pCursor + actualLen * 0.5;
                    string assetPath;
                    float extraYaw = 0f;
                    bool isBroken = false;
                    uint seed = 0u;

                    if (nom >= 2.8)
                    {
                        if (kit.ChooseFullPanel != null)
                            (assetPath, extraYaw, isBroken, seed) = kit.ChooseFullPanel(ri, si, pi, pMid, actualLen);
                        else
                            assetPath = kit.FullPrimaryAsset;
                    }
                    else if (nom >= 1.4)
                    {
                        if (kit.ChooseHalfPanel != null)
                            (assetPath, extraYaw, isBroken, seed) = kit.ChooseHalfPanel(ri, si, pi, pMid, actualLen);
                        else
                            assetPath = kit.HalfAsset;
                    }
                    else if (nom >= 0.65)
                    {
                        assetPath = kit.QuarterAsset;
                    }
                    else
                    {
                        assetPath = kit.ShortAsset;
                    }

                    PlaceStraightModule(
                        $"{kit.KeyPrefix}_r{ri}_s{si}_p{pi}",
                        $"{kit.LabelPrefix}_r{ri}_{si}_{pi}",
                        assetPath,
                        Point(run.PointAt(pMid), 0f),
                        (float)actualLen + 0.008f,
                        runYaw + extraYaw);

                    if (isBroken)
                        kit.OnBrokenPanelPlaced?.Invoke(run, pMid, actualLen, seed);

                    // Optional decorative structural bay column strictly between adjacent full straight bays (never on junctions!)
                    if (pi > 0 && nom >= 2.8 && pieceNominals[pi - 1] >= 2.8 && pi % 2 == 0)
                        kit.OnMidBayColumn?.Invoke(run.PointAt(pCursor));

                    pCursor += actualLen;
                }
            }
        }
    }

    private (Vector3? SnappedWindowPos, Dictionary<string, KlamathToxicDoorOpening> SnappedDoors) BuildKlamathToxicE2ModularWalls(
        Node3D parent,
        KlamathToxicTerrainPlan plan,
        Func<PreviewObject, string> sceneryArt)
    {
        var snappedDoors = new Dictionary<string, KlamathToxicDoorOpening>(StringComparer.Ordinal);
        if (_layout == null) return (null, snappedDoors);

        const float E2WallScaleY = 0.90f; // 2.70m crisp cutaway bunker height (1.89m arch clearance, reveals desks & shelves!)

        var wallCutoutBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        // 1. Build canonical E2 doors directly from exact map hex centers (prevents 2D sprite WallFootprint shifts
        //    from hijacking partition doors like 14300 onto the back server wall!).
        var canonicalDoors = new List<KlamathToxicDoorOpening>();
        foreach (PreviewObject doorObj in _layout.Objects)
        {
            if (doorObj.Kind != PreviewKind.Door) continue;
            string art = sceneryArt(doorObj);
            string stem = KlamathCanyonCatalog.NormalizeStem(art);
            bool isElev = stem == "velev08";
            WallAxis axis = stem == "brndor01" ? WallAxis.Z : WallAxis.X;
            double width = isElev ? 1.88 : 1.46;
            double height = isElev ? 1.92 : 1.88;
            canonicalDoors.Add(new KlamathToxicDoorOpening(doorObj.Source.Key, art, doorObj.Source.Header.Tile, axis, doorObj.Position, width, height));
        }

        // 2. Re-cluster MilitaryBunker runs by (Axis, Perp) and bridge gaps up to 5.2m whenever a canonical door sits in between!
        var bridgedRuns = new List<KlamathToxicWallRun>();
        foreach (WallAxis axis in new[] { WallAxis.X, WallAxis.Z })
        {
            var axisRuns = plan.WallRuns
                .Where(r => r.Style == KlamathToxicWallStyle.MilitaryBunker && r.Axis == axis)
                .OrderBy(r => r.Perp)
                .ToList();
            var bands = new List<List<KlamathToxicWallRun>>();
            foreach (var r in axisRuns)
            {
                var b = bands.LastOrDefault();
                if (b != null && Math.Abs(r.Perp - b.Average(x => x.Perp)) <= 0.55)
                    b.Add(r);
                else
                    bands.Add(new List<KlamathToxicWallRun> { r });
            }
            foreach (var band in bands)
            {
                double meanPerp = band.Average(r => r.Perp);
                var sorted = band.OrderBy(r => r.From).ToList();
                var merged = new List<(double From, double To)>();
                foreach (var r in sorted)
                {
                    if (merged.Count == 0) { merged.Add((r.From, r.To)); continue; }
                    var last = merged[^1];
                    double gap = r.From - last.To;
                    bool doorBridges = gap > 0.75 && gap <= 5.20 && canonicalDoors.Any(d =>
                        d.Axis == axis
                        && Math.Abs((axis == WallAxis.X ? d.Center.Z : d.Center.X) - meanPerp) <= 1.05
                        && (axis == WallAxis.X ? d.Center.X : d.Center.Z) >= last.To - 1.50
                        && (axis == WallAxis.X ? d.Center.X : d.Center.Z) <= r.From + 1.50);
                    if (gap <= 0.75 || doorBridges)
                        merged[^1] = (last.From, Math.Max(last.To, r.To));
                    else
                        merged.Add((r.From, r.To));
                }
                foreach (var (f, t) in merged)
                {
                    bridgedRuns.Add(new KlamathToxicWallRun(
                        axis, meanPerp, f, t, KlamathToxicWallStyle.MilitaryBunker,
                        2.70, 0.38, Array.Empty<KlamathToxicDoorOpening>(), Array.Empty<string>()));
                }
            }
        }

        // 3. Assign EVERY canonical door to its single nearest matching-axis wall run (or synthesize one for isolated corridor doors like 15880!)
        var runOpenings = bridgedRuns.Select(_ => new List<KlamathToxicDoorOpening>()).ToList();
        foreach (var d in canonicalDoors)
        {
            double dPerp = d.Axis == WallAxis.X ? d.Center.Z : d.Center.X;
            double dAlong = d.Axis == WallAxis.X ? d.Center.X : d.Center.Z;
            double panelHalf = (d.Width / 0.780) * 0.5;

            int bestIdx = -1;
            double bestScore = double.MaxValue;
            for (int ri = 0; ri < bridgedRuns.Count; ri++)
            {
                var r = bridgedRuns[ri];
                if (r.Axis != d.Axis) continue;
                double perpDiff = Math.Abs(r.Perp - dPerp);
                if (perpDiff > 1.15) continue;
                double alongDist = dAlong < r.From ? (r.From - dAlong) : (dAlong > r.To ? (dAlong - r.To) : 0.0);
                if (alongDist > 2.85) continue;
                double score = perpDiff * 4.0 + alongDist;
                if (score < bestScore) { bestScore = score; bestIdx = ri; }
            }

            if (bestIdx >= 0)
            {
                var r = bridgedRuns[bestIdx];
                GroundPoint snappedCenter = d.Axis == WallAxis.X
                    ? new GroundPoint(dAlong, r.Perp)
                    : new GroundPoint(r.Perp, dAlong);
                var snapped = d with { Center = snappedCenter };
                snappedDoors[d.SourceKey] = snapped;
                runOpenings[bestIdx].Add(snapped);
                bridgedRuns[bestIdx] = r with
                {
                    From = Math.Min(r.From, dAlong - panelHalf),
                    To = Math.Max(r.To, dAlong + panelHalf)
                };
            }
            else
            {
                // Isolated doorway wall (e.g. 15880 across the central corridor where both jambs were skipped doorway lintels)
                snappedDoors[d.SourceKey] = d;
                bridgedRuns.Add(new KlamathToxicWallRun(
                    d.Axis, dPerp, dAlong - panelHalf, dAlong + panelHalf,
                    KlamathToxicWallStyle.MilitaryBunker, 2.70, 0.38,
                    Array.Empty<KlamathToxicDoorOpening>(), Array.Empty<string>()));
                runOpenings.Add(new List<KlamathToxicDoorOpening> { d });
            }
        }

        // Attach openings back onto bridgedRuns and discard short 2D-sprite doorway-jamb overhang stubs (<1.35m with no door)
        // which otherwise spawn stray standalone pillars in open vestibule/cell floors!
        var cleanRuns = new List<KlamathToxicWallRun>(bridgedRuns.Count);
        for (int i = 0; i < bridgedRuns.Count; i++)
        {
            var r = bridgedRuns[i] with
            {
                Openings = runOpenings[i]
                    .OrderBy(d => bridgedRuns[i].Axis == WallAxis.X ? d.Center.X : d.Center.Z)
                    .ToArray()
            };
            if (r.Openings.Length == 0 && r.Length < 1.35)
                continue;
            cleanRuns.Add(r);
        }
        var runs = cleanRuns.ToArray();

        // 4. Weld perpendicular X x Z wall endpoints right into watertight corners (up to 1.45m gap so extended doorway walls
        //    such as 14300, 14280 & 15880 lock tightly into their bounding perpendicular corridor/room walls!).
        bool CrossesAnyDoor(WallAxis axis, double perp, double a, double b)
        {
            double lo = Math.Min(a, b), hi = Math.Max(a, b);
            return snappedDoors.Values.Any(d =>
                Math.Abs((axis == WallAxis.X ? d.Center.Z : d.Center.X) - perp) < 0.70
                && (axis == WallAxis.X ? d.Center.X : d.Center.Z) >= lo + 0.10
                && (axis == WallAxis.X ? d.Center.X : d.Center.Z) <= hi - 0.10);
        }

        const double weldTol = 1.45;
        for (int xi = 0; xi < runs.Length; xi++)
        {
            if (runs[xi].Axis != WallAxis.X) continue;
            for (int zi = 0; zi < runs.Length; zi++)
            {
                if (runs[zi].Axis != WallAxis.Z) continue;
                var xr = runs[xi];
                var zr = runs[zi];
                if (zr.Perp < xr.From - weldTol || zr.Perp > xr.To + weldTol
                    || xr.Perp < zr.From - weldTol || xr.Perp > zr.To + weldTol)
                    continue;

                if (zr.Perp < xr.From && !CrossesAnyDoor(WallAxis.X, xr.Perp, zr.Perp, xr.From))
                    runs[xi] = xr = xr with { From = zr.Perp };
                else if (zr.Perp > xr.To && !CrossesAnyDoor(WallAxis.X, xr.Perp, xr.To, zr.Perp))
                    runs[xi] = xr = xr with { To = zr.Perp };

                if (xr.Perp < zr.From && !CrossesAnyDoor(WallAxis.Z, zr.Perp, xr.Perp, zr.From))
                    runs[zi] = zr = zr with { From = xr.Perp };
                else if (xr.Perp > zr.To && !CrossesAnyDoor(WallAxis.Z, zr.Perp, zr.To, xr.Perp))
                    runs[zi] = zr = zr with { To = xr.Perp };
            }
        }

        // Locate West Comms/Server partition Bulletproof Glass Window (vwin01/vwin04 at 14296/14297)
        var winObjs = _layout.Objects
            .Where(o => o.Kind == PreviewKind.Scenery && KlamathCanyonCatalog.NormalizeStem(sceneryArt(o)) is "vwin01" or "vwin04")
            .ToList();
        GroundPoint? rawWinCenter = winObjs.Count > 0
            ? new GroundPoint(winObjs.Average(o => o.Position.X), winObjs.Average(o => o.Position.Z))
            : null;
        Vector3? snappedWindowPos = null;
        bool placedWindowWall = false;

        var preCarvedPerRun = new List<(double From, double To, string AssetPath, string Key, string Label)>[runs.Length];
        for (int ri = 0; ri < runs.Length; ri++)
        {
            KlamathToxicWallRun run = runs[ri];
            var carved = new List<(double From, double To, string AssetPath, string Key, string Label)>();

            // 1. Place modular beveled FO4 armored doorway arches (HitSmRmWallExLg01: 78.0% clear opening ratio!)
            foreach (KlamathToxicDoorOpening d in run.Openings)
            {
                double dAlong = run.Axis == WallAxis.X ? d.Center.X : d.Center.Z;
                double panelW = d.Width / 0.780;
                double f0 = dAlong - panelW * 0.5;
                double f1 = dAlong + panelW * 0.5;
                carved.Add((f0, f1, KlamathToxicCavesCatalog.HitWallDoorwayLgAsset,
                    $"wall:e2:doorframe_{d.Tile}", $"BunkerDoorFrame_{d.Tile}"));
            }

            // 2. Place circular armored porthole window wall (HitSmRmWallWinRnd01) on West Comms partition wall!
            if (!placedWindowWall && rawWinCenter is { } wc && run.Axis == WallAxis.X && Math.Abs(wc.Z - run.Perp) <= 1.05)
            {
                double winAlong = wc.X;
                if (winAlong >= run.From + 0.55 && winAlong <= run.To - 0.55)
                {
                    double halfW = 1.05;
                    double f0 = Math.Max(run.From, winAlong - halfW);
                    double f1 = Math.Min(run.To, winAlong + halfW);
                    bool overlapsDoor = carved.Any(c => f0 < c.To + 0.04 && f1 > c.From - 0.04);
                    if (!overlapsDoor && f1 - f0 >= 1.35)
                    {
                        carved.Add((f0, f1, KlamathToxicCavesCatalog.HitWallWindowAsset,
                            "wall:e2:window_14296", "BunkerWindowWall_14296"));
                        snappedWindowPos = Point(run.PointAt((f0 + f1) * 0.5), 0f);
                        placedWindowWall = true;
                    }
                }
            }

            carved.Sort((a, b) => a.From.CompareTo(b.From));
            for (int ci = 0; ci + 1 < carved.Count; ci++)
            {
                if (carved[ci].To > carved[ci + 1].From)
                {
                    double mid = (carved[ci].To + carved[ci + 1].From) * 0.5;
                    carved[ci] = carved[ci] with { To = mid };
                    carved[ci + 1] = carved[ci + 1] with { From = mid };
                }
            }
            preCarvedPerRun[ri] = carved;
        }

        var e2BunkerKit = new ModularWallKitSpec(
            KeyPrefix: "wall:e2",
            LabelPrefix: "BunkerWall",
            FullPrimaryAsset: KlamathToxicCavesCatalog.HitWall01Asset,
            HalfAsset: KlamathToxicCavesCatalog.HitWallHalfAsset,
            QuarterAsset: KlamathToxicCavesCatalog.HitWallQuarterAsset,
            ShortAsset: KlamathToxicCavesCatalog.HitWallShortAsset,
            EndCapAsset: KlamathToxicCavesCatalog.HitWallEndCapAsset,
            CornerLAsset: KlamathToxicCavesCatalog.HitCornerLAsset,
            CornerTightAsset: KlamathToxicCavesCatalog.HitCornerTightAsset,
            JunctionTAsset: KlamathToxicCavesCatalog.HitJunctionTAsset,
            JunctionXAsset: KlamathToxicCavesCatalog.HitJunctionXAsset,
            ScaleY: E2WallScaleY,
            ChooseFullPanel: (ri, si, pi, _, _) =>
            {
                uint h = (uint)((ri * 73856093) ^ (si * 19349663) ^ (pi * 83492791));
                string asset = (h % 14u) switch
                {
                    0u => KlamathToxicCavesCatalog.HitWall03Asset,
                    1u or 2u or 3u or 4u => KlamathToxicCavesCatalog.HitWall02Asset,
                    _ => KlamathToxicCavesCatalog.HitWall01Asset
                };
                return (asset, 0f, false, h);
            });

        EmitModularWallNetwork(runs, preCarvedPerRun, e2BunkerKit, wallCutoutBatches);

        EmitKlamathMultiMeshBatches(parent, wallCutoutBatches, applyWallCutout: true, castShadow: true);
        return (snappedWindowPos, snappedDoors);
    }

    private void BuildKlamathToxicE2Doors(
        Node3D root,
        Dictionary<string, KlamathToxicDoorOpening> snappedDoors,
        Func<PreviewObject, string> sceneryArt,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null) return;
        var doorsNode = new Node3D { Name = "KlamathToxicE2_Doors" };
        _klamathDoorsNode = doorsNode;
        root.AddChild(doorsNode);

        foreach (PreviewObject doorObj in _layout.Objects)
        {
            if (doorObj.Kind != PreviewKind.Door) continue;
            string art = sceneryArt(doorObj);
            string stem = KlamathCanyonCatalog.NormalizeStem(art);
            string doorPath = KlamathToxicCavesCatalog.DoorAsset(art);
            ArroyoAsset? asset = LoadArroyoAsset(doorPath);
            if (asset == null) { _toxicMissingCount++; continue; }

            bool isElev = stem == "velev08";
            snappedDoors.TryGetValue(doorObj.Source.Key, out KlamathToxicDoorOpening? opening);
            WallAxis axis = opening?.Axis ?? (stem == "brndor01" ? WallAxis.Z : WallAxis.X);
            GroundPoint center = opening?.Center ?? doorObj.Position;
            double width = opening?.Width ?? (isElev ? 1.88 : 1.46);
            double height = opening?.Height ?? (isElev ? 1.92 : 1.88);

            EmitKlamathToxicDoorInstance(doorsNode, doorObj, asset, axis, center, width, height,
                isElevatorDoor: isElev, isBunkerDoor: !isElev, pickShapeCache);
        }
    }

    private void BuildKlamathToxicE2PropsAndFx(
        Node3D propsNode,
        Node3D fxNode,
        Func<PreviewObject, string> sceneryArt,
        Func<PreviewObject, string> itemArt,
        Vector3? snappedWindowPos,
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null) return;

        var batchesShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var batchesNoShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        bool placedBulletproofGlass = false;
        bool placedElevatorCar = false;

        static void AddBatch(Dictionary<string, List<Transform3D>> dict, string path, Transform3D tf)
        {
            if (!dict.TryGetValue(path, out var list))
                dict[path] = list = new List<Transform3D>();
            list.Add(tf);
        }

        void RegisterPlacedProp(PreviewObject obj, string filterKey, ArroyoAsset asset, Transform3D tf, float yaw, bool solidBlocker, float shrink)
        {
            RegisterKlamath3DPickForAsset(propsNode, obj, filterKey, asset, tf, pickShapeCache);
            Aabb wb = TransformAabb(asset.Bounds, tf);
            Vector3 c = new(wb.Position.X + wb.Size.X * 0.5f, MathF.Max(0f, wb.Position.Y), wb.Position.Z + wb.Size.Z * 0.5f);
            float rad = Math.Clamp(MathF.Max(wb.Size.X, wb.Size.Z) * 0.48f, 0.42f, 1.45f);
            var rec = new KlamathInspectorProp(obj, wb, c, yaw, rad, filterKey);
            _klamathInspectorPose[obj.Source.Key] = rec;
            _klamathInspectorPicks.Add(rec);
            if (solidBlocker)
                solidBounds.Add((wb, shrink));
        }

        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind == PreviewKind.Scenery)
            {
                string art = sceneryArt(obj);
                string stem = KlamathCanyonCatalog.NormalizeStem(art);
                KlamathToxicPropSpec? spec = KlamathToxicCavesCatalog.TryResolveScenery(
                    art, obj.Source.Header.Pid, obj.Source.Header.Tile, obj.Source.Offset, 2);

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                    SuppressAllKlamathBodyVisuals(body);

                if (spec == null || spec.Category == KlamathToxicPropCategory.SuppressOnly)
                    continue;

                if (spec.Category == KlamathToxicPropCategory.LightSourceOnly)
                {
                    var light = new OmniLight3D
                    {
                        Name = $"ToxicE2Light_{obj.Source.Offset}",
                        Position = Point(obj.Position, 2.75f),
                        LightColor = new Color("dce8e0"),
                        LightEnergy = 1.15f,
                        OmniRange = 13.5f,
                        OmniAttenuation = 1.32f,
                        ShadowEnabled = false,
                        DistanceFadeEnabled = false
                    };
                    fxNode.AddChild(light);
                    _klamathLights.Add(light);
                    _toxicPropCount++;
                    continue;
                }

                // Glowing cracked cyan-blue Bulletproof Glass Window seated inside the HitWallWindow circular armored porthole!
                if (spec.Category == KlamathToxicPropCategory.BulletproofGlass)
                {
                    Vector3 wp = snappedWindowPos.HasValue
                        ? new Vector3(snappedWindowPos.Value.X, 1.33f, snappedWindowPos.Value.Z)
                        : Point(obj.Position, 1.33f);
                    if (!placedBulletproofGlass)
                    {
                        placedBulletproofGlass = true;
                        var glassMesh = _worldResources.Own(new CylinderMesh
                        {
                            TopRadius = 0.56f,
                            BottomRadius = 0.56f,
                            Height = 0.08f,
                            RadialSegments = 24
                        });
                        var glassMat = _worldResources.Own(new StandardMaterial3D
                        {
                            AlbedoColor = new Color(0.22f, 0.72f, 0.96f, 0.58f),
                            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                            EmissionEnabled = true,
                            Emission = new Color("2ca8ff"),
                            EmissionEnergyMultiplier = 1.25f,
                            Roughness = 0.14f,
                            Metallic = 0.12f,
                            CullMode = BaseMaterial3D.CullModeEnum.Disabled
                        });
                        fxNode.AddChild(new MeshInstance3D
                        {
                            Name = "BunkerBulletproofGlassPane",
                            Mesh = glassMesh,
                            MaterialOverride = glassMat,
                            Position = wp,
                            Rotation = new Vector3(Mathf.Pi * 0.5f, 0f, 0f),
                            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                        });

                        var glassGlow = new OmniLight3D
                        {
                            Name = "BunkerWindowCyanGlow",
                            Position = wp + new Vector3(0f, 0.15f, 0.65f),
                            LightColor = new Color("5cc8ff"),
                            LightEnergy = 0.75f,
                            OmniRange = 5.5f,
                            OmniAttenuation = 1.45f,
                            ShadowEnabled = false,
                            DistanceFadeEnabled = false
                        };
                        fxNode.AddChild(glassGlow);
                        _klamathLights.Add(glassGlow);
                    }
                    RegisterToxicPickBox(propsNode, obj, "scenery", wp, new Vector3(1.10f, 1.15f, 0.36f));
                    _toxicPropCount++;
                    continue;
                }

                // Industrial Elevator Car & Shaft behind Elevator Door 14280 (velev07 + velev06 share the recessed shaft bay)
                if (spec.Category == KlamathToxicPropCategory.ElevatorShaft)
                {
                    Vector3 shaftCenter = Point(FalloutGrid.HexCenter(13880) - _layout.Origin, 0f) + new Vector3(0.05f, 0f, -0.35f);
                    if (!placedElevatorCar)
                    {
                        placedElevatorCar = true;
                        ArroyoAsset? carAsset = LoadArroyoAsset(KlamathToxicCavesCatalog.ElevatorCarAsset);
                        if (carAsset != null)
                        {
                            float wMax = MathF.Max(0.05f, MathF.Max(carAsset.Bounds.Size.X, carAsset.Bounds.Size.Z));
                            float scY = Math.Clamp(2.55f / MathF.Max(0.05f, carAsset.Bounds.Size.Y * (2.25f / wMax)), 0.75f, 1.35f);
                            Transform3D carTf = GroundedTransform(carAsset, shaftCenter, 2.25f, 0f, sinkY: 0.01f, scaleYMult: scY);
                            string carPath = KlamathToxicCavesCatalog.ElevatorCarAsset;
                            bool cSolid = false, cShadow = true, cCutout = false;
                            float cShrink = 0.12f;
                            if (ResolveAuthoredPropPlacement(obj.Source.Key, "map_object", $"ElevatorCar_{obj.Source.Offset}",
                                    ref carPath, ref carAsset, ref carTf, ref cSolid, ref cShrink, ref cShadow, ref cCutout,
                                    out bool cHidden, sourceObject: obj, filterKey: "scenery") && !cHidden)
                            {
                                AddBatch(cShadow ? batchesShadow : batchesNoShadow, carPath, carTf);
                            }
                            if (!cHidden)
                                RegisterPlacedProp(obj, "scenery", carAsset, carTf, 0f, cSolid, cShrink);
                        }
                        else { _toxicMissingCount++; }

                        ArroyoAsset? shaftAsset = LoadArroyoAsset(KlamathToxicCavesCatalog.ElevatorShaftAsset);
                        if (shaftAsset != null)
                        {
                            Transform3D shTf = GroundedTransform(shaftAsset, shaftCenter + new Vector3(0f, 0f, -0.05f), 2.58f, 0f, sinkY: 0.01f, scaleYMult: 1.85f);
                            string shPath = KlamathToxicCavesCatalog.ElevatorShaftAsset;
                            bool sSolid = false, sShadow = true, sCutout = false;
                            float sShrink = 0.12f;
                            if (ResolveAuthoredPropPlacement("dress:e2:elevator_shaft_liner", "dressing", "ElevatorShaftLiner",
                                    ref shPath, ref shaftAsset, ref shTf, ref sSolid, ref sShrink, ref sShadow, ref sCutout,
                                    out bool sHidden) && !sHidden)
                            {
                                AddBatch(sShadow ? batchesShadow : batchesNoShadow, shPath, shTf);
                            }
                        }
                    }
                    else
                    {
                        RegisterToxicPickBox(propsNode, obj, "scenery", shaftCenter + new Vector3(0f, 1.25f, 0f), new Vector3(2.2f, 2.4f, 2.2f));
                    }
                    _toxicPropCount++;
                    continue;
                }

                if (string.IsNullOrEmpty(spec.AssetPath))
                    continue;

                ArroyoAsset? asset = LoadArroyoAsset(spec.AssetPath);
                if (asset == null)
                {
                    _toxicMissingCount++;
                    continue;
                }

                Vector3 pos = Point(obj.Position, spec.MountHeightY);
                float yaw = spec.YawRadians;
                float targetW = spec.TargetWidth;
                float targetH = spec.TargetHeight;
                float scaleY = spec.ScaleYMult;
                bool solidBlocker = spec.SolidBlocker;
                float blockerShrink = spec.BlockerShrink;

                // Per-landmark fine wall-snapping & orientation verified directly against gecko_e2_north/south_nowalls.png!
                int tile = obj.Source.Header.Tile;
                if (stem == "robcomp2") // 14872: cleanly inside NE vestibule corner in front of North wall behind Sentry Bot (15073)!
                {
                    pos += new Vector3(-0.08f, 0f, 0.34f);
                    yaw = -Mathf.Pi * 0.25f;
                }
                else if (stem == "robcomp3") // 15072: industrial floor docking pad directly under Sentry Bot station
                {
                    pos = Point(FalloutGrid.HexCenter(15073) - _layout.Origin, 0.012f) + new Vector3(0.18f, 0f, -0.18f);
                    yaw = 0f;
                }
                else if (stem == "glcomp02") // 13696, 13700, 13702: 3 server towers backed flush against NW server room North wall
                {
                    pos += new Vector3(0f, 0f, -0.22f);
                    yaw = 0f;
                }
                else if (stem is "bvs35" or "bvs47") // 14691, 14695: mainframe consoles backed flush against Comms North wall
                {
                    pos += new Vector3(0f, 0f, -0.18f);
                    yaw = 0f;
                }
                else if (stem == "bvs32") // 14493: broken monitor terminal between the two consoles against North wall
                {
                    pos += new Vector3(0f, 0f, -0.12f);
                    yaw = 0f;
                }
                else if (stem == "bvs24") // 14476: North vestibule wall vent fan
                {
                    pos += new Vector3(0f, 0f, -0.28f);
                    yaw = 0f;
                }
                else if (stem is "bvs21" or "bvs23") // 17070, 18670, 20270: East side-cell wall vent fans facing West (-X)
                {
                    pos += new Vector3(0.26f, 0f, 0f);
                    yaw = -Mathf.Pi * 0.5f;
                }
                else if (stem == "wire02") // 14474: North vestibule wall electrical fusebox panel
                {
                    pos += new Vector3(0f, 0f, -0.32f);
                    yaw = 0f;
                }
                else if (stem is "bvs37" or "bvs38") // 15696, 15700: Ruined office chairs facing North (-Z) toward Comms Desks
                {
                    yaw = Mathf.Pi;
                }
                else if (stem == "bvs25") // 14484: Damaged bunker table in NW vestibule corner
                {
                    pos += new Vector3(0f, 0f, -0.08f);
                    yaw = 0f;
                }
                else if (stem == "bigshlf1") // Horizontal X-axis heavy armory shelves
                {
                    pos += new Vector3(0f, 0f, tile == 21884 ? 0f : -0.14f);
                    yaw = Mathf.Pi * 0.5f; // Kla_Tox_ArmoryShelf native length is Z -> rotate 90° to align with X!
                }
                else if (stem == "bigshlf2") // Vertical Z-axis heavy armory shelves (16472 East cell 1, 22476/22480/22490 South Vault)
                {
                    pos += tile == 16472 ? new Vector3(0.16f, 0f, 0f) : new Vector3(0f, 0f, -0.34f);
                    yaw = 0f;
                }

                if (targetH > 0.08f && asset.Bounds.Size.Y > 0.01f)
                {
                    float wMax = MathF.Max(0.05f, MathF.Max(asset.Bounds.Size.X, asset.Bounds.Size.Z));
                    float uniformScale = targetW / wMax;
                    float curH = asset.Bounds.Size.Y * uniformScale;
                    if (curH > 0.01f)
                        scaleY = Math.Clamp(targetH / curH, 0.55f, 1.65f);
                }

                Transform3D tf = GroundedTransform(asset, pos, targetW, yaw, sinkY: spec.SinkY, scaleYMult: scaleY);
                string effPath = spec.AssetPath;
                ArroyoAsset effAsset = asset;
                bool effSolid = solidBlocker;
                float effShrink = blockerShrink;
                bool effShadow = spec.CastShadow;
                bool effCutout = false;
                bool emitBatch = ResolveAuthoredPropPlacement(
                    obj.Source.Key, "map_object", $"{spec.DisplayLabel}_{obj.Source.Offset}",
                    ref effPath, ref effAsset, ref tf,
                    ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                    out bool hidden, sourceObject: obj, filterKey: "scenery");
                if (hidden) continue;
                if (emitBatch)
                    AddBatch(effShadow ? batchesShadow : batchesNoShadow, effPath, tf);

                RegisterPlacedProp(obj, "scenery", effAsset, tf, yaw, effSolid, effShrink);
                _toxicPropCount++;
            }
            else if (obj.Kind == PreviewKind.Item)
            {
                int pid = obj.Source.Header.Pid;
                string stem = KlamathCanyonCatalog.NormalizeStem(itemArt(obj));
                bool isDesk = pid is KlamathToxicCavesCatalog.Desk2Pid or KlamathToxicCavesCatalog.Desk4Pid
                    || stem is "dskglow2" or "dskglow4";
                bool isLocker5 = pid == KlamathToxicCavesCatalog.Locker5Pid || stem == "locker5";
                bool isLocker6 = pid == KlamathToxicCavesCatalog.Locker6Pid || stem == "locker6";
                if (!isDesk && !isLocker5 && !isLocker6) continue;

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                {
                    SuppressAllKlamathBodyVisuals(body);
                    body.SetMeta("prop_model", true);
                }

                string itemPath;
                float targetW, targetH, yaw;
                Vector3 offset;
                string label;

                if (isDesk)
                {
                    itemPath = KlamathToxicCavesCatalog.MilitaryDeskAsset;
                    targetW = 1.62f;
                    targetH = 0.78f;
                    yaw = 0f; // Long axis along X, facing South (+Z) toward office chairs 15696/15700
                    offset = Vector3.Zero;
                    label = "MilitaryDesk";
                }
                else
                {
                    const string rustyLockerPath = "res://Assets/Klamath/ToxicCaves/Kla_Tox_MilitaryLocker.glb";
                    itemPath = ResourceLoader.Exists(rustyLockerPath) ? rustyLockerPath : KlamathToxicCavesCatalog.MilitaryLockerAsset;
                    targetW = 0.76f;
                    targetH = 1.88f;
                    // locker5 (19287, 19289, 20877) sits against North walls facing South (+Z -> yaw=0);
                    // locker6 (21471, 21671) sits against South Vault East wall facing West (-X -> yaw=-PI/2)!
                    yaw = isLocker6 ? -Mathf.Pi * 0.5f : 0f;
                    offset = isLocker6 ? new Vector3(0.18f, 0f, 0f) : new Vector3(0f, 0f, -0.22f);
                    label = "MilitaryLocker";
                }

                ArroyoAsset? itemAsset = LoadArroyoAsset(itemPath);
                if (itemAsset == null) { _toxicMissingCount++; continue; }

                Vector3 pos = Point(obj.Position, 0f) + offset;
                float wMax = MathF.Max(0.05f, MathF.Max(itemAsset.Bounds.Size.X, itemAsset.Bounds.Size.Z));
                float scaleY = Math.Clamp(targetH / MathF.Max(0.05f, itemAsset.Bounds.Size.Y * (targetW / wMax)), 0.70f, 1.45f);
                Transform3D tf = GroundedTransform(itemAsset, pos, targetW, yaw, sinkY: 0.01f, scaleYMult: scaleY);

                bool effSolid = true, effShadow = true, effCutout = false;
                float effShrink = 0.12f;
                bool emitItem = ResolveAuthoredPropPlacement(
                    obj.Source.Key, "map_object", $"{label}_{obj.Source.Offset}",
                    ref itemPath, ref itemAsset, ref tf,
                    ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                    out bool hiddenItem, sourceObject: obj, filterKey: "item");
                if (hiddenItem) continue;
                if (emitItem)
                    AddBatch(effShadow ? batchesShadow : batchesNoShadow, itemPath, tf);
                RegisterPlacedProp(obj, "item", itemAsset, tf, yaw, solidBlocker: effSolid, shrink: effShrink);
                _toxicPropCount++;
            }
        }

        // Patinate bright aluminum FO4 metal tables into weathered dark rusted military steel (matching gecko_e2_south_nowalls.png!)
        Material? rustedTableMat = null;
        if (LoadArroyoAsset(KlamathToxicCavesCatalog.BunkerMetalTableAsset) is { Parts.Length: > 0 } tblAsset)
        {
            Material? rawTblMat = tblAsset.Parts[0].Material
                ?? (tblAsset.Parts[0].Mesh.GetSurfaceCount() > 0 ? tblAsset.Parts[0].Mesh.SurfaceGetMaterial(0) : null);
            if (rawTblMat is BaseMaterial3D tblBm)
            {
                var copy = _worldResources.Own((BaseMaterial3D)tblBm.Duplicate());
                copy.AlbedoColor = new Color(0.46f, 0.34f, 0.28f);
                copy.Roughness = MathF.Max(copy.Roughness, 0.86f);
                rustedTableMat = copy;
            }
        }

        if (rustedTableMat != null && batchesShadow.Remove(KlamathToxicCavesCatalog.BunkerMetalTableAsset, out var tblTfs))
        {
            var tblDict = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase)
            {
                [KlamathToxicCavesCatalog.BunkerMetalTableAsset] = tblTfs
            };
            EmitKlamathMultiMeshBatches(propsNode, tblDict, applyWallCutout: false, castShadow: true, materialOverride: rustedTableMat);
        }

        EmitKlamathMultiMeshBatches(propsNode, batchesShadow, applyWallCutout: false, castShadow: true);
        EmitKlamathMultiMeshBatches(propsNode, batchesNoShadow, applyWallCutout: false, castShadow: false);
    }

    private void BuildKlamathToxicE2Dressing(
        Node3D propsNode,
        Node3D fxNode,
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds)
    {
        if (_layout == null) return;

        var batchesShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var batchesNoShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        static void AddBatch(Dictionary<string, List<Transform3D>> dict, string path, Transform3D tf)
        {
            if (!dict.TryGetValue(path, out var list))
                dict[path] = list = new List<Transform3D>();
            list.Add(tf);
        }

        Vector3 TilePt(int tile, float y = 0f) => Point(FalloutGrid.HexCenter(tile) - _layout.Origin, y);

        void PlaceDress(
            string key,
            string assetPath,
            Vector3 pos,
            float yaw = 0f,
            float uniformScale = 1.0f,
            float sinkY = 0.008f,
            bool solidBlocker = false,
            float blockerShrink = 0.08f,
            bool castShadow = true)
        {
            ArroyoAsset? a = LoadArroyoAsset(assetPath);
            if (a == null) { _toxicMissingCount++; return; }
            Vector3 sz = a.Bounds.Size;
            float baseW = MathF.Max(0.05f, MathF.Max(sz.X, sz.Z)) * uniformScale;
            Transform3D tf = GroundedTransform(a, pos, baseW, yaw, sinkY: sinkY, scaleYMult: 1f);
            string effPath = assetPath;
            ArroyoAsset effAsset = a;
            bool effSolid = solidBlocker;
            float effShrink = blockerShrink;
            bool effShadow = castShadow;
            bool effCutout = false;
            bool emit = ResolveAuthoredPropPlacement(
                key, "dressing", key,
                ref effPath, ref effAsset, ref tf,
                ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                out bool hidden);
            if (hidden) return;
            if (emit)
                AddBatch(effShadow ? batchesShadow : batchesNoShadow, effPath, tf);
            if (effSolid)
                solidBounds.Add((TransformAabb(effAsset.Bounds, tf), effShrink));
        }

        // --- A. North Elevator Vestibule (individual FO4 mod props!) ---
        PlaceDress("dress:e2:vest_mat",         KlamathToxicCavesCatalog.FloorMatMedAsset,      TilePt(14480, 0.010f) + new Vector3(0f, 0f, 0.18f), yaw: 0f, uniformScale: 0.92f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e2:elev_btn",         KlamathToxicCavesCatalog.ElevatorButtonAsset,   TilePt(14278, 1.32f) + new Vector3(0.18f, 0f, 0.22f), yaw: 0f, uniformScale: 0.015f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e2:sign_rad_elev",    KlamathToxicCavesCatalog.RadWarningSignAsset,   TilePt(14283, 1.56f) + new Vector3(-0.08f, 0f, 0.22f), yaw: 0f, uniformScale: 0.014f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e2:sign_elec_vest",   KlamathToxicCavesCatalog.SignElecAsset,         TilePt(14474, 2.08f) + new Vector3(0f, 0f, -0.32f), yaw: 0f, uniformScale: 1.05f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e2:vest_toolbox",     KlamathToxicCavesCatalog.ToolboxAsset,          TilePt(14484, 0.78f) + new Vector3(0.28f, 0f, -0.08f), yaw: 0.35f, uniformScale: 0.95f, sinkY: 0f);
        PlaceDress("dress:e2:vest_debris",      KlamathToxicCavesCatalog.TileDebris01Asset,     TilePt(15084, 0.008f), yaw: 0.45f, uniformScale: 0.72f, sinkY: 0f, castShadow: false);

        // --- B. West Comms Office & Back Server Room ---
        // Desktop clutter, typewriter & radio mic resting cleanly on top of Comms Desks 15296 & 15300 (Y = 0.78m!)
        PlaceDress("dress:e2:desk1_clutter",    KlamathToxicCavesCatalog.DeskClutterAAsset,     TilePt(15296, 0.78f) + new Vector3(-0.12f, 0f, 0f), yaw: 0.08f, uniformScale: 0.95f, sinkY: 0f);
        PlaceDress("dress:e2:desk1_radio",      KlamathToxicCavesCatalog.RadioMicAsset,         TilePt(15296, 0.78f) + new Vector3(0.46f, 0f, -0.10f), yaw: -0.45f, uniformScale: 1.0f, sinkY: 0f);
        PlaceDress("dress:e2:desk2_clutter",    KlamathToxicCavesCatalog.DeskClutterBAsset,     TilePt(15300, 0.78f) + new Vector3(0.18f, 0f, 0f), yaw: -0.06f, uniformScale: 0.95f, sinkY: 0f);
        PlaceDress("dress:e2:desk2_typewriter", KlamathToxicCavesCatalog.TypewriterAsset,       TilePt(15300, 0.78f) + new Vector3(-0.42f, 0f, 0.04f), yaw: 0.15f, uniformScale: 1.0f, sinkY: 0f);
        // Comms Office filing cabinets, microfiche, paper archive boxes & scattered documents
        PlaceDress("dress:e2:comms_filecab",    KlamathToxicCavesCatalog.FileCabinet03Asset,    TilePt(15703, 0f) + new Vector3(-0.22f, 0f, 0.15f), yaw: Mathf.Pi * 0.5f, uniformScale: 0.92f, solidBlocker: true);
        PlaceDress("dress:e2:comms_box1",       KlamathToxicCavesCatalog.BoxPapers01Asset,      TilePt(15491, 0f) + new Vector3(0.25f, 0f, 0.35f), yaw: 0.22f, uniformScale: 1.15f);
        PlaceDress("dress:e2:comms_box2",       KlamathToxicCavesCatalog.BoxPapers02Asset,      TilePt(15491, 0f) + new Vector3(-0.20f, 0f, 0.42f), yaw: -0.35f, uniformScale: 1.05f);
        PlaceDress("dress:e2:comms_papers1",    KlamathToxicCavesCatalog.PaperDebris01Asset,    TilePt(15098, 0.010f), yaw: 0.65f, uniformScale: 0.85f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e2:comms_papers2",    KlamathToxicCavesCatalog.PaperDebris02Asset,    TilePt(15092, 0.010f), yaw: 2.10f, uniformScale: 0.80f, sinkY: 0f, castShadow: false);
        // Back Server Room microfiche & archive crates (strictly INSIDE cols 96..103!)
        PlaceDress("dress:e2:srv_microfiche",   KlamathToxicCavesCatalog.MicroficheAsset,       TilePt(14098, 0f) + new Vector3(0.10f, 0f, -0.15f), yaw: Mathf.Pi * 0.5f, uniformScale: 0.88f, solidBlocker: true);
        PlaceDress("dress:e2:srv_box",          KlamathToxicCavesCatalog.BoxPapers03Asset,      TilePt(14103, 0f) + new Vector3(-0.15f, 0f, -0.15f), yaw: 0.42f, uniformScale: 1.15f);

        // --- C. Central Corridor & 6 Side Armory / Storage Cells (strictly tucked clear of doors & corridors!) ---
        PlaceDress("dress:e2:corr_debris1",     KlamathToxicCavesCatalog.TileDebris02Asset,     TilePt(17281, 0.008f), yaw: 0.30f, uniformScale: 0.72f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e2:corr_papers",      KlamathToxicCavesCatalog.PaperDebris03Asset,    TilePt(19081, 0.010f), yaw: 1.25f, uniformScale: 0.85f, sinkY: 0f, castShadow: false);

        // West Cell 1 (Shelf 16289): Military crates & ammo boxes in SW corner
        PlaceDress("dress:e2:wc1_crate",        KlamathToxicCavesCatalog.VaultCrateAsset,       TilePt(17091, 0f) + new Vector3(-0.12f, 0f, 0.12f), yaw: 0.12f, uniformScale: 0.95f, solidBlocker: true);
        PlaceDress("dress:e2:wc1_ammo1",        KlamathToxicCavesCatalog.AmmoBoxAsset,          TilePt(17091, 0.50f) + new Vector3(-0.10f, 0f, 0.10f), yaw: 0.48f, uniformScale: 1.05f, sinkY: 0f);
        PlaceDress("dress:e2:wc1_ammo2",        KlamathToxicCavesCatalog.AmmoBoxAsset,          TilePt(17089, 0f) + new Vector3(0f, 0f, 0.22f), yaw: -0.25f, uniformScale: 1.10f);

        // West Cell 2 (Shelf 17887): Footlocker & archive boxes in SW corner
        PlaceDress("dress:e2:wc2_footlocker",   KlamathToxicCavesCatalog.FootLockerAsset,       TilePt(18691, 0f) + new Vector3(-0.10f, 0f, 0.12f), yaw: 0.18f, uniformScale: 1.10f, solidBlocker: true);
        PlaceDress("dress:e2:wc2_box",          KlamathToxicCavesCatalog.BoxPapers03Asset,      TilePt(18689, 0f) + new Vector3(0.05f, 0f, 0.20f), yaw: 0.55f, uniformScale: 1.15f);

        // West Cell 3 (Lockers 19287/19289): Military footlocker & step ladder
        PlaceDress("dress:e2:wc3_footlocker",   KlamathToxicCavesCatalog.FootLockerAsset,       TilePt(20291, 0f) + new Vector3(-0.10f, 0f, 0.10f), yaw: -0.15f, uniformScale: 1.12f, solidBlocker: true);
        PlaceDress("dress:e2:wc3_stepladder",   KlamathToxicCavesCatalog.StepLadderAsset,       TilePt(20287, 0f) + new Vector3(0.15f, 0f, 0.10f), yaw: 0.65f, uniformScale: 0.92f);

        // East Cell 1 (Shelf 16472): Wheeled flatbed cart & Vault crate in SE corner
        PlaceDress("dress:e2:ec1_cart",         KlamathToxicCavesCatalog.FlatbedCartAsset,      TilePt(17074, 0f) + new Vector3(0.10f, 0f, 0.12f), yaw: -0.22f, uniformScale: 0.95f, solidBlocker: true);
        PlaceDress("dress:e2:ec1_ammo",         KlamathToxicCavesCatalog.AmmoBoxAsset,          TilePt(17074, 0.25f) + new Vector3(0.10f, 0f, 0.12f), yaw: 0.35f, uniformScale: 1.05f, sinkY: 0f);

        // East Cell 2 (Shelf 17875): Vault military crate & ammo stack in SE corner
        PlaceDress("dress:e2:ec2_crate",        KlamathToxicCavesCatalog.VaultCrateAsset,       TilePt(18673, 0f) + new Vector3(0.15f, 0f, 0.15f), yaw: -0.18f, uniformScale: 0.95f, solidBlocker: true);
        PlaceDress("dress:e2:ec2_ammo",         KlamathToxicCavesCatalog.AmmoBoxAsset,          TilePt(18675, 0f) + new Vector3(0f, 0f, 0.20f), yaw: 0.45f, uniformScale: 1.15f);

        // East Cell 3 (Shelf 19473): Wheeled garage cart & toolbox
        PlaceDress("dress:e2:ec3_cart",         KlamathToxicCavesCatalog.CartGarageAsset,       TilePt(20273, 0f) + new Vector3(0.14f, 0f, 0.14f), yaw: 0.30f, uniformScale: 0.92f, solidBlocker: true);
        PlaceDress("dress:e2:ec3_debris",       KlamathToxicCavesCatalog.TileDebris03Asset,     TilePt(19874, 0.008f), yaw: 1.10f, uniformScale: 0.65f, sinkY: 0f, castShadow: false);

        // --- D. South Vault / Main Armory Room (20877..22490) ---
        PlaceDress("dress:e2:vault_safe",       KlamathToxicCavesCatalog.SafeOpenAsset,         TilePt(20891, 0f) + new Vector3(-0.18f, 0f, -0.18f), yaw: 0.35f, uniformScale: 1.05f, solidBlocker: true);
        PlaceDress("dress:e2:vault_footlocker", KlamathToxicCavesCatalog.FootLockerAsset,       TilePt(21480, 0f) + new Vector3(0.35f, 0f, 0.15f), yaw: 0.22f, uniformScale: 1.08f, solidBlocker: true);
        PlaceDress("dress:e2:vault_crate1",     KlamathToxicCavesCatalog.VaultCrateAsset,       TilePt(22286, 0f) + new Vector3(-0.10f, 0f, 0.15f), yaw: 0.08f, uniformScale: 1.02f, solidBlocker: true);
        PlaceDress("dress:e2:vault_ammo1",      KlamathToxicCavesCatalog.AmmoBoxAsset,          TilePt(22286, 0.54f) + new Vector3(-0.10f, 0f, 0.15f), yaw: -0.30f, uniformScale: 1.12f, sinkY: 0f);
        PlaceDress("dress:e2:vault_ammo2",      KlamathToxicCavesCatalog.AmmoBoxAsset,          TilePt(21073, 0.80f) + new Vector3(-0.32f, 0f, 0.05f), yaw: 0.28f, uniformScale: 1.05f, sinkY: 0f);
        PlaceDress("dress:e2:vault_toolcase",   KlamathToxicCavesCatalog.ToolCaseAsset,         TilePt(21073, 0.80f) + new Vector3(0.28f, 0f, -0.04f), yaw: -0.18f, uniformScale: 1.10f, sinkY: 0f);
        PlaceDress("dress:e2:vault_deskclut",   KlamathToxicCavesCatalog.DeskClutterCAsset,     TilePt(21086, 0.80f) + new Vector3(0f, 0f, 0f), yaw: 0.12f, uniformScale: 0.95f, sinkY: 0f);
        PlaceDress("dress:e2:vault_modcrate",   KlamathToxicCavesCatalog.ModCrateAsset,         TilePt(21086, 0.80f) + new Vector3(-0.36f, 0f, 0.16f), yaw: -0.42f, uniformScale: 1.20f, sinkY: 0f);
        PlaceDress("dress:e2:vault_debris",     KlamathToxicCavesCatalog.HighTechDebris03Asset, TilePt(21873, 0.008f), yaw: 0.85f, uniformScale: 0.62f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e2:vault_sign",       KlamathToxicCavesCatalog.SignSafety03Asset,     TilePt(20875, 1.72f) + new Vector3(0f, 0f, -0.30f), yaw: 0f, uniformScale: 1.05f, sinkY: 0f, castShadow: false);

        EmitKlamathMultiMeshBatches(propsNode, batchesShadow, applyWallCutout: false, castShadow: true);
        EmitKlamathMultiMeshBatches(propsNode, batchesNoShadow, applyWallCutout: false, castShadow: false);

        // --- E. Cinematic Pre-War Military Bunker Industrial Room Lighting ---
        void AddBunkerLight(string name, int tile, float y, Color col, float energy, float range)
        {
            var l = new OmniLight3D
            {
                Name = name,
                Position = TilePt(tile, y),
                LightColor = col,
                LightEnergy = energy,
                OmniRange = range,
                OmniAttenuation = 1.32f,
                ShadowEnabled = false,
                DistanceFadeEnabled = false
            };
            fxNode.AddChild(l);
            _klamathLights.Add(l);
        }

        AddBunkerLight("BunkerLight_ElevatorShaft", 13880, 2.55f, new Color("ffc478"), 1.55f, 8.5f);
        AddBunkerLight("BunkerLight_SentryBay",     15074, 2.70f, new Color("d6ece2"), 1.25f, 10.5f);
        AddBunkerLight("BunkerLight_ServerRoom",    13899, 2.65f, new Color("96dcff"), 1.15f, 9.5f);
        AddBunkerLight("BunkerLight_CommsOffice",   15097, 2.75f, new Color("e2ecdf"), 1.35f, 11.5f);
        AddBunkerLight("BunkerLight_WestCells",     18089, 2.65f, new Color("d8ddd0"), 1.05f, 12.0f);
        AddBunkerLight("BunkerLight_EastCells",     18074, 2.65f, new Color("d8ddd0"), 1.05f, 12.0f);
        AddBunkerLight("BunkerLight_SouthVaultW",   21686, 2.75f, new Color("e8dfcc"), 1.25f, 12.5f);
        AddBunkerLight("BunkerLight_SouthVaultE",   21675, 2.75f, new Color("e8dfcc"), 1.25f, 12.5f);
    }

    // -------------------------------------------------------------------------------------------------------------
    // Elevation 1 — Modular Subterranean Broken-Brick Sewer Labyrinth + Pre-War Military Bunker Wing (100% FO4 Individual Assets!)
    // -------------------------------------------------------------------------------------------------------------

    private sealed record E1WallLine(
        WallAxis Axis,
        double Perp,
        double From,
        double To,
        double HalfThickness,
        bool IsBunker);

    private sealed record E1SewerBreachSite(
        Vector3 Center,
        WallAxis Axis,
        float InwardSign,
        float PanelLength,
        uint Seed);

    /// <summary>
    /// Builds Elevation 1 (<c>klatoxcv.map</c>, Map 12 — Subterranean Brick Sewer Labyrinth &amp; East Military Bunker Wing)
    /// from 100% individual standalone Fallout 4 / <c>Toxic Cave v1.esp</c> mod 3D assets (zero monolithic merged GLBs!):
    /// intact &amp; jagged open-breach brick sewer walls (<c>SewerKit</c>), structural square sewer columns, collapsed brick
    /// chunks, damp earth mounds, glowing subterranean cave fungus (<c>SewerProps</c>), modular HighTech bunker walls framing
    /// Elevator Door (<c>15852</c>) &amp; Generator Door (<c>18252</c>), Power Generator (<c>18647</c>), Ladder Up (<c>15148</c>),
    /// Lit Wall Torch (<c>15347</c>), Wall Locker (<c>17248</c>), 9 barred sewer drains, 100+ barrels, glowing radioactive goo
    /// rivers &amp; rising toxic steam — all editable in the Hybrid Map Editor (<c>ResolveAuthoredPropPlacement</c> + Layer-2
    /// terrain brush + open broken-brick wall breaches ready for Layer-3B voxel cave sculpting behind modeled walls!).
    /// </summary>
    private void BuildKlamathToxicElevation1(
        Func<int, string> tileArt,
        Func<PreviewObject, string> wallArt,
        Func<PreviewObject, string> sceneryArt,
        Func<PreviewObject, string> itemArt)
    {
        if (_layout == null || _campaign == null) return;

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
            return sprite == null ? Array.Empty<WallSegment>() : WallFootprint.Of(sprite, h.Tile, h.X, h.Y, _layout.Origin, baseBand: 0);
        }

        _klamathToxicPlan = KlamathToxicCavesBuilder.Build(
            _campaign.CurrentMap,
            1,
            _layout.Floors,
            _layout.Objects,
            _layout.Origin,
            tileArt,
            wallArt,
            sceneryArt,
            ResolveFootprint);

        _klamathToxicRoot = new Node3D { Name = "KlamathToxicCaves_E1_ModularSewer" };
        _world.AddChild(_klamathToxicRoot);

        // 1. Editable PBR Dual-Biome Floor (weathered sewer brick paving + bunker concrete + rusted grates + dark earth surround)
        _klamathToxicFloorNode = new Node3D { Name = "KlamathToxicE1_SewerFloor" };
        _klamathToxicRoot.AddChild(_klamathToxicFloorNode);
        BuildKlamathToxicE1FloorMesh(_klamathToxicFloorNode, _klamathToxicPlan);

        // 2. Dual-Zone 100% Individual Modular Double-Sided Walls:
        //    - SewerKit intact & jagged BROKEN brick walls + square structural columns (real open holes for Voxel Cave Brush!)
        //    - BunkerKit HighTech concrete/steel walls, beveled doorway arches & corner columns for Elevator + Generator wing
        _klamathToxicWallsNode = new Node3D { Name = "KlamathToxicE1_ModularWalls" };
        _klamathToxicRoot.AddChild(_klamathToxicWallsNode);
        var pickShapeCache = new Dictionary<Mesh, Shape3D>();
        var solidBounds = new List<(Aabb Bounds, float ShrinkMargin)>();
        var (snappedDoors, placedWalls, breachSites) = BuildKlamathToxicE1ModularWalls(
            _klamathToxicWallsNode, _klamathToxicPlan, tileArt, sceneryArt);

        // 3. Interactive Animated Bunker & Elevator Doors (15852 & 18252) snapped dead-center inside modular beveled arches
        BuildKlamathToxicE1Doors(_klamathToxicRoot, snappedDoors, sceneryArt, pickShapeCache);

        // 4. All .map Scenery Objects, Container Items, Goo Rivers, Toxic Steam & Individual Breach/Bunker Storytelling Dressing
        _klamathToxicPropsNode = new Node3D { Name = "KlamathToxicE1_PhysicalProps" };
        _klamathToxicRoot.AddChild(_klamathToxicPropsNode);
        _klamathToxicFxNode = new Node3D { Name = "KlamathToxicE1_GooSteamLights" };
        _klamathToxicRoot.AddChild(_klamathToxicFxNode);
        BuildKlamathToxicE1PropsAndFx(
            _klamathToxicPropsNode, _klamathToxicFxNode, sceneryArt, itemArt, placedWalls, solidBounds, pickShapeCache);
        BuildKlamathToxicE1Dressing(
            _klamathToxicPropsNode, _klamathToxicFxNode, placedWalls, breachSites, solidBounds);

        // 5. Suppress ALL provisional 2D/cube wall visuals on E1 (HexNavigation physical wall blocking stays 100% active!)
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind == PreviewKind.Wall && _bodies.TryGetValue(obj.Source.Key, out StaticBody3D? wBody))
                SuppressAllKlamathBodyVisuals(wBody);
        }

        // 6. Synchronize 3D physical prop footprints (Power Generator, barrels, crates, consoles) + sculpted cave voxels!
        RegisterKlamath3DFootprintBlockers(PrologueWorldMap.ToxicCaves, solidBounds, _activeCaveVoxelBlockedHexes);

        GD.Print($"KLAMATH_TOXIC_3D_OK: mode=MODULAR_SEWER_E1, elev=1, tiles={_klamathToxicPlan.TileCount}, wallRuns={_klamathToxicPlan.WallRuns.Length}, wallsPlaced={placedWalls.Count}, breaches={breachSites.Count}, doors={_klamathDoors.Count}, goo={_toxicGooCount}, props={_toxicPropCount}, blockers={solidBounds.Count}, lights={_klamathLights.Count}, missing={_toxicMissingCount}.");
    }

    private void BuildKlamathToxicE1FloorMesh(Node3D parent, KlamathToxicTerrainPlan plan)
    {
        if (plan.Indices.Length == 0) return;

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
            cols[i] = new Color(plan.VertexColors[i * 4], plan.VertexColors[i * 4 + 1], plan.VertexColors[i * 4 + 2], plan.VertexColors[i * 4 + 3]);
        }

        ApplyAuthoredTerrainDeltaToMesh(verts, norms, plan.Indices);
        Aabb terrainBounds = ComputeVertexAabb(verts);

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

        _klamathToxicE1FloorShader ??= _resources.Own(new Shader { Code = KlamathToxicE1FloorShaderCode });
        var mat = _worldResources.Own(new ShaderMaterial { Shader = _klamathToxicE1FloorShader });

        Texture2D? LoadTex(string path) => ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
        string td = KlamathToxicCavesCatalog.ToxicTexDir;
        const string dt = "res://Assets/Klamath/Downtown/Textures/";

        if (LoadTex(td + "KlaTox_SewerBrickFloor_albedo.png") is { } sa) mat.SetShaderParameter("brick_albedo", sa);
        if (LoadTex(td + "KlaTox_SewerBrickFloor_normal.png") is { } sn) mat.SetShaderParameter("brick_normal", sn);
        if (LoadTex(td + "KlaTox_SewerBrickFloor_orm.png") is { } so) mat.SetShaderParameter("brick_orm", so);

        if (LoadTex(td + "KlaTox_BunkerFloor_albedo.png") is { } ba) mat.SetShaderParameter("bunker_albedo", ba);
        if (LoadTex(td + "KlaTox_BunkerFloor_normal.png") is { } bn) mat.SetShaderParameter("bunker_normal", bn);
        if (LoadTex(td + "KlaTox_BunkerFloor_orm.png") is { } bo) mat.SetShaderParameter("bunker_orm", bo);

        if (LoadTex(dt + "KlaStreet_FO4GrateIron_albedo.png") is { } ga) mat.SetShaderParameter("grate_albedo", ga);
        if (LoadTex(dt + "KlaStreet_FO4GrateIron_normal.png") is { } gn) mat.SetShaderParameter("grate_normal", gn);
        if (LoadTex(dt + "KlaStreet_FO4GrateIron_orm.png") is { } go) mat.SetShaderParameter("grate_orm", go);

        if (LoadTex(td + "KlaTox_FO4CaveMud_albedo.png") is { } ma) mat.SetShaderParameter("mud_albedo", ma);
        if (LoadTex(td + "KlaTox_FO4CaveMud_normal.png") is { } mn) mat.SetShaderParameter("mud_normal", mn);
        if (LoadTex(td + "KlaTox_FO4CaveMud_orm.png") is { } mo) mat.SetShaderParameter("mud_orm", mo);

        var terrainMeshNode = new MeshInstance3D
        {
            Name = "KlamathToxicE1_TerrainMesh",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        parent.AddChild(terrainMeshNode);
        RegisterAuthoredTerrainMesh(
            terrainMeshNode,
            mat,
            terrainBounds,
            new[] { "Sewer Brick Paving (Base)", "Bunker Concrete (R)", "Steel Grate (G)", "Subterranean Cave Earth (B)" });

        var skirtMesh = _worldResources.Own(new PlaneMesh { Size = new Vector2(420f, 420f) });
        var skirtMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("0b0a09"),
            Roughness = 0.98f,
            Metallic = 0f
        });
        Vector3 midPt = _layout != null
            ? Point(FalloutGrid.HexCenter(18492) - _layout.Origin, -0.85f)
            : new Vector3(0f, -0.85f, 0f);
        parent.AddChild(new MeshInstance3D
        {
            Name = "KlamathToxicOuterSkirt",
            Mesh = skirtMesh,
            MaterialOverride = skirtMat,
            Position = midPt,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }

    private void EmitKlamathToxicTintedBatch(
        Node3D parent,
        string assetPath,
        List<Transform3D> transforms,
        Color tint,
        float minRoughness,
        float metallicOverride,
        bool applyWallCutout,
        bool castShadow,
        bool skipFlatSkirtParts = false)
    {
        if (transforms.Count == 0) return;
        ArroyoAsset? asset = LoadArroyoAsset(assetPath);
        if (asset == null) return;

        for (int pi = 0; pi < asset.Parts.Length; pi++)
        {
            ArroyoPart part = asset.Parts[pi];
            if (skipFlatSkirtParts && part.Mesh.GetAabb().Size.Y < 0.015f)
                continue;
            var mm = _worldResources.Own(new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = part.Mesh,
                InstanceCount = transforms.Count
            });
            for (int i = 0; i < transforms.Count; i++)
                SetMultiMeshInstanceTransform(mm, i, transforms[i] * part.Transform);

            Material? rawMat = part.Material
                ?? (part.Mesh.GetSurfaceCount() > 0 ? part.Mesh.SurfaceGetMaterial(0) : null);
            Material? finalMat = rawMat;
            if (rawMat is BaseMaterial3D bm)
            {
                var copy = _worldResources.Own((BaseMaterial3D)bm.Duplicate());
                copy.AlbedoColor = new Color(
                    copy.AlbedoColor.R * tint.R,
                    copy.AlbedoColor.G * tint.G,
                    copy.AlbedoColor.B * tint.B,
                    copy.AlbedoColor.A);
                if (minRoughness >= 0f)
                    copy.Roughness = MathF.Max(copy.Roughness, minRoughness);
                if (metallicOverride >= 0f)
                    copy.Metallic = metallicOverride;
                finalMat = copy;
            }

            var mmi = new MultiMeshInstance3D
            {
                Name = $"{Path.GetFileNameWithoutExtension(assetPath)}_tint_p{pi}",
                Multimesh = mm,
                MaterialOverride = finalMat,
                CastShadow = castShadow
                    ? GeometryInstance3D.ShadowCastingSetting.On
                    : GeometryInstance3D.ShadowCastingSetting.Off
            };
            parent.AddChild(mmi);
            if (applyWallCutout)
                ApplyWallCutoutToNode(mmi);
        }
    }

    private (
        Dictionary<string, KlamathToxicDoorOpening> SnappedDoors,
        List<E1WallLine> PlacedWalls,
        List<E1SewerBreachSite> BreachSites) BuildKlamathToxicE1ModularWalls(
        Node3D parent,
        KlamathToxicTerrainPlan plan,
        Func<int, string> tileArt,
        Func<PreviewObject, string> sceneryArt)
    {
        var snappedDoors = new Dictionary<string, KlamathToxicDoorOpening>(StringComparer.Ordinal);
        var placedWalls = new List<E1WallLine>();
        var breachSites = new List<E1SewerBreachSite>();
        if (_layout == null) return (snappedDoors, placedWalls, breachSites);

        const float E1BunkerScaleY = 0.90f; // 2.70m matching SewerKit brick walls (2.70m native!)

        var wallCutoutBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        static void AddBatch(Dictionary<string, List<Transform3D>> dict, string assetPath, Transform3D tf)
        {
            if (!dict.TryGetValue(assetPath, out var list))
                dict[assetPath] = list = new List<Transform3D>();
            list.Add(tf);
        }

        // Fast floor classifier separating playable sewer brick floor vs Military Bunker interior vs dark outer bedrock!
        var playableSquares = new HashSet<int>();
        var bunkerSquares = new HashSet<int>();
        foreach (PreviewFloor fl in _layout.Floors)
        {
            string art = tileArt((int)(fl.Raw & 0xFFF));
            var w = KlamathToxicCavesBuilder.ClassifyFloorTile(art);
            if (w.A <= 0.5f)
            {
                playableSquares.Add(fl.Square);
                int sqCol = fl.Square % 100;
                // Floor squares are 2x2 hexes, so hex col <= 58 corresponds to floor square col <= 29!
                if (w.G > 0.5f || (w.B > 0.5f && sqCol <= 29))
                    bunkerSquares.Add(fl.Square);
            }
        }
        bool IsOuterBedrock(double wx, double wz)
        {
            int? sq = FalloutGrid.SquareAt(new GroundPoint(wx + _layout.Origin.X, wz + _layout.Origin.Z));
            return sq is not int s || !playableSquares.Contains(s);
        }
        bool IsSewerFloor(double wx, double wz)
        {
            int? sq = FalloutGrid.SquareAt(new GroundPoint(wx + _layout.Origin.X, wz + _layout.Origin.Z));
            return sq is int s && playableSquares.Contains(s) && !bunkerSquares.Contains(s);
        }

        // Collect protected solid-brick mount zones (Ladder 15148, Wall Torch 15347, and all 9 sewer09/10 wall drains!)
        // so those props NEVER float across an open jagged broken-brick hole!
        var protectedMountPoints = new List<GroundPoint>();
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind != PreviewKind.Scenery) continue;
            string stem = KlamathCanyonCatalog.NormalizeStem(sceneryArt(obj));
            if (stem is "ladder" or "atorch1" or "sewer09" or "sewer10"
                || obj.Source.Header.Pid is KlamathToxicCavesCatalog.LadderUpPid or KlamathToxicCavesCatalog.WallTorchPid)
            {
                protectedMountPoints.Add(obj.Position);
            }
        }

        void PlaceWallModule(
            string authKey,
            string label,
            string assetPath,
            Vector3 centerPos,
            float targetLenX,
            float yaw,
            float scaleY = 1.0f,
            bool uniformColumn = false)
        {
            ArroyoAsset? asset = LoadArroyoAsset(assetPath);
            if (asset == null) { _toxicMissingCount++; return; }
            Vector3 sz = asset.Bounds.Size;
            float sx = uniformColumn ? 1.0f : (targetLenX / MathF.Max(0.05f, sz.X));
            Basis rot = new(Vector3.Up, yaw);
            Basis basis = rot * Basis.FromScale(new Vector3(sx, scaleY, 1.0f));
            Vector3 anchor = asset.Bounds.Position + new Vector3(sz.X * 0.5f, 0f, sz.Z * 0.5f);
            var tf = new Transform3D(basis, centerPos - basis * anchor);

            string effPath = assetPath;
            ArroyoAsset effAsset = asset;
            bool effSolid = false, effShadow = true, effCutout = true;
            float effShrink = 0.08f;
            bool emit = ResolveAuthoredPropPlacement(
                authKey, "dressing", label,
                ref effPath, ref effAsset, ref tf,
                ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                out bool hidden, filterKey: "wall");
            if (!hidden && emit)
                AddBatch(wallCutoutBatches, effPath, tf);
        }

        // =========================================================================================================
        // ZONE A — PRE-WAR MILITARY BUNKER WING (East Elevator Shaft, Vestibule & Smiley's Generator Room)
        // =========================================================================================================
        var canonicalDoors = new List<KlamathToxicDoorOpening>();
        foreach (PreviewObject doorObj in _layout.Objects)
        {
            if (doorObj.Kind != PreviewKind.Door) continue;
            string art = sceneryArt(doorObj);
            string stem = KlamathCanyonCatalog.NormalizeStem(art);
            bool isElev = stem == "velev08";
            WallAxis axis = stem == "brndor01" ? WallAxis.Z : WallAxis.X;
            double width = isElev ? 1.88 : 1.46;
            double height = isElev ? 1.92 : 1.88;
            canonicalDoors.Add(new KlamathToxicDoorOpening(doorObj.Source.Key, art, doorObj.Source.Header.Tile, axis, doorObj.Position, width, height));
        }

        var bunkerRunsRaw = new List<KlamathToxicWallRun>();
        foreach (WallAxis axis in new[] { WallAxis.X, WallAxis.Z })
        {
            var axisRuns = plan.WallRuns
                .Where(r => r.Style == KlamathToxicWallStyle.MilitaryBunker && r.Axis == axis)
                .OrderBy(r => r.Perp)
                .ToList();
            var bands = new List<List<KlamathToxicWallRun>>();
            foreach (var r in axisRuns)
            {
                var b = bands.LastOrDefault();
                if (b != null && Math.Abs(r.Perp - b.Average(x => x.Perp)) <= 0.55)
                    b.Add(r);
                else
                    bands.Add(new List<KlamathToxicWallRun> { r });
            }
            foreach (var band in bands)
            {
                double meanPerp = band.Average(r => r.Perp);
                var sorted = band.OrderBy(r => r.From).ToList();
                var merged = new List<(double From, double To)>();
                foreach (var r in sorted)
                {
                    if (merged.Count == 0) { merged.Add((r.From, r.To)); continue; }
                    var last = merged[^1];
                    double gap = r.From - last.To;
                    bool doorBridges = gap > 0.75 && gap <= 5.20 && canonicalDoors.Any(d =>
                        d.Axis == axis
                        && Math.Abs((axis == WallAxis.X ? d.Center.Z : d.Center.X) - meanPerp) <= 1.05
                        && (axis == WallAxis.X ? d.Center.X : d.Center.Z) >= last.To - 1.50
                        && (axis == WallAxis.X ? d.Center.X : d.Center.Z) <= r.From + 1.50);
                    if (gap <= 0.75 || doorBridges)
                        merged[^1] = (last.From, Math.Max(last.To, r.To));
                    else
                        merged.Add((r.From, r.To));
                }
                foreach (var (f, t) in merged)
                {
                    bunkerRunsRaw.Add(new KlamathToxicWallRun(
                        axis, meanPerp, f, t, KlamathToxicWallStyle.MilitaryBunker,
                        2.70, 0.38, Array.Empty<KlamathToxicDoorOpening>(), Array.Empty<string>()));
                }
            }
        }

        var bunkerRunOpenings = bunkerRunsRaw.Select(_ => new List<KlamathToxicDoorOpening>()).ToList();
        foreach (var d in canonicalDoors)
        {
            double dPerp = d.Axis == WallAxis.X ? d.Center.Z : d.Center.X;
            double dAlong = d.Axis == WallAxis.X ? d.Center.X : d.Center.Z;
            double panelHalf = (d.Width / 0.780) * 0.5;

            int bestIdx = -1;
            double bestScore = double.MaxValue;
            for (int ri = 0; ri < bunkerRunsRaw.Count; ri++)
            {
                var r = bunkerRunsRaw[ri];
                if (r.Axis != d.Axis) continue;
                double perpDiff = Math.Abs(r.Perp - dPerp);
                if (perpDiff > 1.15) continue;
                double alongDist = dAlong < r.From ? (r.From - dAlong) : (dAlong > r.To ? (dAlong - r.To) : 0.0);
                if (alongDist > 2.85) continue;
                double score = perpDiff * 4.0 + alongDist;
                if (score < bestScore) { bestScore = score; bestIdx = ri; }
            }

            if (bestIdx >= 0)
            {
                var r = bunkerRunsRaw[bestIdx];
                GroundPoint snappedCenter = d.Axis == WallAxis.X
                    ? new GroundPoint(dAlong, r.Perp)
                    : new GroundPoint(r.Perp, dAlong);
                var snapped = d with { Center = snappedCenter };
                snappedDoors[d.SourceKey] = snapped;
                bunkerRunOpenings[bestIdx].Add(snapped);
                bunkerRunsRaw[bestIdx] = r with
                {
                    From = Math.Min(r.From, dAlong - panelHalf),
                    To = Math.Max(r.To, dAlong + panelHalf)
                };
            }
            else
            {
                snappedDoors[d.SourceKey] = d;
                bunkerRunsRaw.Add(new KlamathToxicWallRun(
                    d.Axis, dPerp, dAlong - panelHalf, dAlong + panelHalf,
                    KlamathToxicWallStyle.MilitaryBunker, 2.70, 0.38,
                    Array.Empty<KlamathToxicDoorOpening>(), Array.Empty<string>()));
                bunkerRunOpenings.Add(new List<KlamathToxicDoorOpening> { d });
            }
        }

        var cleanBunkerRuns = new List<KlamathToxicWallRun>(bunkerRunsRaw.Count);
        for (int i = 0; i < bunkerRunsRaw.Count; i++)
        {
            var r = bunkerRunsRaw[i] with
            {
                Openings = bunkerRunOpenings[i]
                    .OrderBy(d => bunkerRunsRaw[i].Axis == WallAxis.X ? d.Center.X : d.Center.Z)
                    .ToArray()
            };
            if (r.Openings.Length == 0 && r.Length < 1.35) continue;
            cleanBunkerRuns.Add(r);
        }
        var bunkerRuns = cleanBunkerRuns.ToArray();

        bool CrossesBunkerDoor(WallAxis axis, double perp, double a, double b)
        {
            double lo = Math.Min(a, b), hi = Math.Max(a, b);
            return snappedDoors.Values.Any(d =>
                Math.Abs((axis == WallAxis.X ? d.Center.Z : d.Center.X) - perp) < 0.70
                && (axis == WallAxis.X ? d.Center.X : d.Center.Z) >= lo + 0.10
                && (axis == WallAxis.X ? d.Center.X : d.Center.Z) <= hi - 0.10);
        }

        var bunkerCorners = new List<GroundPoint>();
        for (int xi = 0; xi < bunkerRuns.Length; xi++)
        {
            if (bunkerRuns[xi].Axis != WallAxis.X) continue;
            for (int zi = 0; zi < bunkerRuns.Length; zi++)
            {
                if (bunkerRuns[zi].Axis != WallAxis.Z) continue;
                var xr = bunkerRuns[xi];
                var zr = bunkerRuns[zi];
                if (zr.Perp < xr.From - 1.45 || zr.Perp > xr.To + 1.45
                    || xr.Perp < zr.From - 1.45 || xr.Perp > zr.To + 1.45)
                    continue;

                if (zr.Perp < xr.From && !CrossesBunkerDoor(WallAxis.X, xr.Perp, zr.Perp, xr.From))
                    bunkerRuns[xi] = xr = xr with { From = zr.Perp };
                else if (zr.Perp > xr.To && !CrossesBunkerDoor(WallAxis.X, xr.Perp, xr.To, zr.Perp))
                    bunkerRuns[xi] = xr = xr with { To = zr.Perp };

                if (xr.Perp < zr.From && !CrossesBunkerDoor(WallAxis.Z, zr.Perp, xr.Perp, zr.From))
                    bunkerRuns[zi] = zr = zr with { From = xr.Perp };
                else if (xr.Perp > zr.To && !CrossesBunkerDoor(WallAxis.Z, zr.Perp, zr.To, xr.Perp))
                    bunkerRuns[zi] = zr = zr with { To = xr.Perp };

                if (zr.Perp >= xr.From - 0.35 && zr.Perp <= xr.To + 0.35
                    && xr.Perp >= zr.From - 0.35 && xr.Perp <= zr.To + 0.35)
                {
                    var pt = new GroundPoint(zr.Perp, xr.Perp);
                    if (!bunkerCorners.Any(cp => Math.Abs(cp.X - pt.X) < 0.50 && Math.Abs(cp.Z - pt.Z) < 0.50))
                        bunkerCorners.Add(pt);
                }
            }
        }

        var bunkerPreCarved = new List<(double From, double To, string AssetPath, string Key, string Label)>[bunkerRuns.Length];
        for (int ri = 0; ri < bunkerRuns.Length; ri++)
        {
            var run = bunkerRuns[ri];
            placedWalls.Add(new E1WallLine(run.Axis, run.Perp, run.From, run.To, 0.19, IsBunker: true));
            var carved = new List<(double From, double To, string AssetPath, string Key, string Label)>();
            foreach (KlamathToxicDoorOpening d in run.Openings)
            {
                double dAlong = run.Axis == WallAxis.X ? d.Center.X : d.Center.Z;
                double panelW = d.Width / 0.780;
                carved.Add((dAlong - panelW * 0.5, dAlong + panelW * 0.5,
                    KlamathToxicCavesCatalog.HitWallDoorwayLgAsset,
                    $"wall:e1:bunker_doorframe_{d.Tile}", $"BunkerDoorFrame_{d.Tile}"));
            }
            carved.Sort((a, b) => a.From.CompareTo(b.From));
            bunkerPreCarved[ri] = carved;
        }

        var e1BunkerKit = new ModularWallKitSpec(
            KeyPrefix: "wall:e1:bunker",
            LabelPrefix: "BunkerWall",
            FullPrimaryAsset: KlamathToxicCavesCatalog.HitWall01Asset,
            HalfAsset: KlamathToxicCavesCatalog.HitWallHalfAsset,
            QuarterAsset: KlamathToxicCavesCatalog.HitWallQuarterAsset,
            ShortAsset: KlamathToxicCavesCatalog.HitWallShortAsset,
            EndCapAsset: KlamathToxicCavesCatalog.HitWallEndCapAsset,
            CornerLAsset: KlamathToxicCavesCatalog.HitCornerLAsset,
            CornerTightAsset: KlamathToxicCavesCatalog.HitCornerTightAsset,
            JunctionTAsset: KlamathToxicCavesCatalog.HitJunctionTAsset,
            JunctionXAsset: KlamathToxicCavesCatalog.HitJunctionXAsset,
            ScaleY: E1BunkerScaleY,
            ChooseFullPanel: (ri, si, pi, _, _) =>
            {
                uint h = (uint)((ri * 73856093) ^ (si * 19349663) ^ (pi * 83492791));
                string asset = (h % 10u) switch
                {
                    0u => KlamathToxicCavesCatalog.HitWall03Asset,
                    1u or 2u or 3u => KlamathToxicCavesCatalog.HitWall02Asset,
                    _ => KlamathToxicCavesCatalog.HitWall01Asset
                };
                return (asset, 0f, false, h);
            });

        EmitModularWallNetwork(bunkerRuns, bunkerPreCarved, e1BunkerKit, wallCutoutBatches);

        // =========================================================================================================
        // ZONE B — SUBTERRANEAN BROKEN & INTACT BRICK SEWER LABYRINTH (100% Individual SewerKit Brick Walls + Columns!)
        // =========================================================================================================
        string[] brokenBrickPool =
        {
            KlamathToxicCavesCatalog.BrickWallHole03Asset,
            KlamathToxicCavesCatalog.BrickWallHole04Asset,
            KlamathToxicCavesCatalog.BrickWallHole05Asset,
            KlamathToxicCavesCatalog.BrickWallHole06Asset,
            KlamathToxicCavesCatalog.BrickWallHole07Asset,
            KlamathToxicCavesCatalog.BrickWallHole08Asset,
            KlamathToxicCavesCatalog.BrickWallHole09Asset
        };

        // Re-cluster CaveRock + CaveRim runs together into unified full-height (2.70m) orthogonal brick sewer walls
        var sewerRunsList = new List<KlamathToxicWallRun>();
        foreach (WallAxis axis in new[] { WallAxis.X, WallAxis.Z })
        {
            var axisRuns = plan.WallRuns
                .Where(r => r.Style is KlamathToxicWallStyle.CaveRock or KlamathToxicWallStyle.CaveRim && r.Axis == axis)
                .OrderBy(r => r.Perp)
                .ToList();
            var bands = new List<List<KlamathToxicWallRun>>();
            foreach (var r in axisRuns)
            {
                var b = bands.LastOrDefault();
                if (b != null && Math.Abs(r.Perp - b.Average(x => x.Perp)) <= 0.85)
                    b.Add(r);
                else
                    bands.Add(new List<KlamathToxicWallRun> { r });
            }
            foreach (var band in bands)
            {
                double meanPerp = band.Average(r => r.Perp);
                var sorted = band.OrderBy(r => r.From).ToList();
                var merged = new List<(double From, double To)>();
                foreach (var r in sorted)
                {
                    if (merged.Count == 0) { merged.Add((r.From, r.To)); continue; }
                    var last = merged[^1];
                    double gap = r.From - last.To;
                    // Only bridge small seam gaps (<= 0.92m) so we NEVER seal off an open brick sewer tunnel intersection!
                    if (gap <= 0.92)
                        merged[^1] = (last.From, Math.Max(last.To, r.To));
                    else
                        merged.Add((r.From, r.To));
                }
                foreach (var (f, t) in merged)
                {
                    if (t - f < 1.05) continue;

                    // Trim each sewer run to ONLY sub-spans bordering actual playable SEWER floor (eliminates 100% of
                    // interior-bedrock waffle cross-ribs AND redundant brick walls glued behind Military Bunker concrete walls!).
                    const double sampleStep = 0.42;
                    int nSamples = Math.Max(2, (int)Math.Ceiling((t - f) / sampleStep));
                    var active = new bool[nSamples];
                    var bothOpen = new bool[nSamples];
                    for (int si = 0; si < nSamples; si++)
                    {
                        double along = f + (t - f) * ((si + 0.5) / nSamples);
                        double pX = axis == WallAxis.X ? along : meanPerp + 0.92;
                        double pZ = axis == WallAxis.X ? meanPerp + 0.92 : along;
                        double mX = axis == WallAxis.X ? along : meanPerp - 0.92;
                        double mZ = axis == WallAxis.X ? meanPerp - 0.92 : along;
                        bool plusSewer = IsSewerFloor(pX, pZ);
                        bool minusSewer = IsSewerFloor(mX, mZ);
                        active[si] = plusSewer || minusSewer;
                        bothOpen[si] = plusSewer && minusSewer;
                    }

                    // Extract contiguous active sub-spans
                    int cur = 0;
                    while (cur < nSamples)
                    {
                        if (!active[cur]) { cur++; continue; }
                        int end = cur;
                        while (end + 1 < nSamples && (active[end + 1] || (end + 2 < nSamples && active[end + 2])))
                            end++;

                        double subF = Math.Max(f, f + (t - f) * ((double)cur / nSamples) - 0.40);
                        double subT = Math.Min(t, f + (t - f) * ((double)(end + 1) / nSamples) + 0.40);
                        double subLen = subT - subF;

                        int openBothCount = 0;
                        int spanSamples = end - cur + 1;
                        for (int k = cur; k <= end; k++)
                            if (bothOpen[k]) openBothCount++;

                        // Discard short 2D-sprite wall stubs jutting out into open playable floor (e.g. Ladder Alcove stub!)
                        bool isFloorIntrudingStub = subLen < 2.95 && openBothCount * 2 >= spanSamples;

                        // Discard brick wall runs duplicating an adjacent parallel MilitaryBunker wall within 1.25m
                        bool hugsBunkerWall = bunkerRuns.Any(br =>
                            br.Axis == axis
                            && Math.Abs(br.Perp - meanPerp) <= 1.25
                            && Math.Min(subT, br.To) - Math.Max(subF, br.From) > 0.75);

                        if (subLen >= 1.15 && !isFloorIntrudingStub && !hugsBunkerWall)
                        {
                            sewerRunsList.Add(new KlamathToxicWallRun(
                                axis, meanPerp, subF, subT, KlamathToxicWallStyle.CaveRock,
                                2.70, 0.40, Array.Empty<KlamathToxicDoorOpening>(), Array.Empty<string>()));
                        }

                        cur = end + 1;
                    }
                }
            }
        }

        var sewerRuns = sewerRunsList.ToArray();
        var sewerColumns = new List<(GroundPoint Pt, bool IsCorner)>();
        void AddSewerColumn(GroundPoint pt, bool isCorner)
        {
            if (sewerColumns.Any(c => Math.Abs(c.Pt.X - pt.X) < 0.72 && Math.Abs(c.Pt.Z - pt.Z) < 0.72))
                return;
            // Never drop a sewer column overlapping a MilitaryBunker corner
            if (bunkerCorners.Any(bc => Math.Abs(bc.X - pt.X) < 0.65 && Math.Abs(bc.Z - pt.Z) < 0.65))
                return;
            sewerColumns.Add((pt, isCorner));
        }

        // Weld perpendicular X x Z brick sewer corners cleanly up to 2.40m when the corner sits near/on bedrock
        // (closes NE Ladder/Egg alcove corner slits cleanly while never sealing open playable corridors!),
        // and trim tiny wall overhang tails (< 0.72m) past L-corners so clean corners never sprout stray T/X arms!
        for (int xi = 0; xi < sewerRuns.Length; xi++)
        {
            if (sewerRuns[xi].Axis != WallAxis.X) continue;
            for (int zi = 0; zi < sewerRuns.Length; zi++)
            {
                if (sewerRuns[zi].Axis != WallAxis.Z) continue;
                var xr = sewerRuns[xi];
                var zr = sewerRuns[zi];
                if (zr.Perp < xr.From - 2.40 || zr.Perp > xr.To + 2.40
                    || xr.Perp < zr.From - 2.40 || xr.Perp > zr.To + 2.40)
                    continue;

                var pt = new GroundPoint(zr.Perp, xr.Perp);
                double xGap = zr.Perp < xr.From ? xr.From - zr.Perp : (zr.Perp > xr.To ? zr.Perp - xr.To : 0.0);
                double zGap = xr.Perp < zr.From ? zr.From - xr.Perp : (xr.Perp > zr.To ? xr.Perp - zr.To : 0.0);
                if (Math.Max(xGap, zGap) > 0.55)
                {
                    bool nearBedrock = IsOuterBedrock(pt.X, pt.Z)
                        || IsOuterBedrock(pt.X + 1.05, pt.Z) || IsOuterBedrock(pt.X - 1.05, pt.Z)
                        || IsOuterBedrock(pt.X, pt.Z + 1.05) || IsOuterBedrock(pt.X, pt.Z - 1.05);
                    if (!nearBedrock) continue;
                    // Guard: never bridge a long extension (> 1.1m) straight across open walkable sewer floor on BOTH sides!
                    if (xGap > 1.10)
                    {
                        double mx = zr.Perp < xr.From ? (zr.Perp + xr.From) * 0.5 : (xr.To + zr.Perp) * 0.5;
                        if (IsSewerFloor(mx, xr.Perp + 0.65) && IsSewerFloor(mx, xr.Perp - 0.65)) continue;
                    }
                    if (zGap > 1.10)
                    {
                        double mz = xr.Perp < zr.From ? (xr.Perp + zr.From) * 0.5 : (zr.To + xr.Perp) * 0.5;
                        if (IsSewerFloor(zr.Perp + 0.65, mz) && IsSewerFloor(zr.Perp - 0.65, mz)) continue;
                    }
                }

                if (zr.Perp < xr.From) sewerRuns[xi] = xr = xr with { From = zr.Perp };
                else if (zr.Perp > xr.To) sewerRuns[xi] = xr = xr with { To = zr.Perp };

                if (xr.Perp < zr.From) sewerRuns[zi] = zr = zr with { From = xr.Perp };
                else if (xr.Perp > zr.To) sewerRuns[zi] = zr = zr with { To = xr.Perp };

                // Snap short stray overhang nubs (< 0.72m) flush into the corner intersection so L-corners stay razor-clean!
                if (zr.Perp > xr.From && zr.Perp - xr.From < 0.72 && xr.To - zr.Perp > 0.90)
                    sewerRuns[xi] = xr = xr with { From = zr.Perp };
                else if (zr.Perp < xr.To && xr.To - zr.Perp < 0.72 && zr.Perp - xr.From > 0.90)
                    sewerRuns[xi] = xr = xr with { To = zr.Perp };

                if (xr.Perp > zr.From && xr.Perp - zr.From < 0.72 && zr.To - xr.Perp > 0.90)
                    sewerRuns[zi] = zr = zr with { From = xr.Perp };
                else if (xr.Perp < zr.To && zr.To - xr.Perp < 0.72 && xr.Perp - zr.From > 0.90)
                    sewerRuns[zi] = zr = zr with { To = xr.Perp };
            }
        }

        for (int ri = 0; ri < sewerRuns.Length; ri++)
        {
            var run = sewerRuns[ri];
            placedWalls.Add(new E1WallLine(run.Axis, run.Perp, run.From, run.To, 0.21, IsBunker: false));
        }

        bool IsProtectedBrickMount(KlamathToxicWallRun run, double pMid, double actualLen) =>
            protectedMountPoints.Any(mp =>
            {
                double perpD = run.Axis == WallAxis.X ? Math.Abs(mp.Z - run.Perp) : Math.Abs(mp.X - run.Perp);
                double alongD = run.Axis == WallAxis.X ? Math.Abs(mp.X - pMid) : Math.Abs(mp.Z - pMid);
                return perpD <= 1.55 && alongD <= actualLen * 0.55 + 0.45;
            });

        var sewerPreCarved = Enumerable.Range(0, sewerRuns.Length)
            .Select(_ => new List<(double From, double To, string AssetPath, string Key, string Label)>())
            .ToArray();

        var e1SewerKit = new ModularWallKitSpec(
            KeyPrefix: "wall:e1:brick",
            LabelPrefix: "SewerBrickWall",
            FullPrimaryAsset: KlamathToxicCavesCatalog.BrickWall01Asset,
            HalfAsset: KlamathToxicCavesCatalog.BrickWallHalfAsset,
            QuarterAsset: KlamathToxicCavesCatalog.BrickWallQuarterAsset,
            ShortAsset: KlamathToxicCavesCatalog.BrickWallShortAsset,
            EndCapAsset: KlamathToxicCavesCatalog.BrickWallEndCapAsset,
            CornerLAsset: KlamathToxicCavesCatalog.BrickCornerLAsset,
            CornerTightAsset: KlamathToxicCavesCatalog.BrickCornerTightAsset,
            JunctionTAsset: KlamathToxicCavesCatalog.BrickJunctionTAsset,
            JunctionXAsset: KlamathToxicCavesCatalog.BrickJunctionXAsset,
            ScaleY: 1.0f,
            ChooseFullPanel: (ri, si, pi, pMid, actualLen) =>
            {
                uint h = (uint)((ri * 73856093) ^ (si * 19349663) ^ (pi * 83492791) ^ 0x4C2D9F11u);
                h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
                bool useBroken = !IsProtectedBrickMount(sewerRuns[ri], pMid, actualLen) && ((h % 100u) < 48u);
                if (useBroken)
                {
                    string brokenAsset = brokenBrickPool[(h >> 7) % (uint)brokenBrickPool.Length];
                    float flip = ((h & 1u) != 0u) ? Mathf.Pi : 0f;
                    return (brokenAsset, flip, true, h);
                }
                string intactAsset = ((h >> 4) % 3u) == 0u
                    ? KlamathToxicCavesCatalog.BrickWall04Asset
                    : KlamathToxicCavesCatalog.BrickWall01Asset;
                return (intactAsset, 0f, false, h);
            },
            ChooseHalfPanel: (ri, si, pi, pMid, actualLen) =>
            {
                uint h = (uint)((ri * 37476139) ^ (si * 66826526) ^ (pi * 22468225) ^ 0x1A7B3C5Du);
                h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
                bool useBroken = !IsProtectedBrickMount(sewerRuns[ri], pMid, actualLen) && actualLen >= 1.38 && ((h % 100u) < 35u);
                if (useBroken)
                {
                    float flip = ((h & 1u) != 0u) ? Mathf.Pi : 0f;
                    return (KlamathToxicCavesCatalog.BrickWallHoleHalfAsset, flip, true, h);
                }
                return (KlamathToxicCavesCatalog.BrickWallHalfAsset, 0f, false, h);
            },
            OnBrokenPanelPlaced: (run, pMid, actualLen, h) =>
            {
                double plusX = run.Axis == WallAxis.X ? pMid : run.Perp + 1.05;
                double plusZ = run.Axis == WallAxis.X ? run.Perp + 1.05 : pMid;
                double minusX = run.Axis == WallAxis.X ? pMid : run.Perp - 1.05;
                double minusZ = run.Axis == WallAxis.X ? run.Perp - 1.05 : pMid;
                bool plusOuter = IsOuterBedrock(plusX, plusZ);
                bool minusOuter = IsOuterBedrock(minusX, minusZ);

                float inwardSign;
                if (!plusOuter && minusOuter) inwardSign = 1f;
                else if (plusOuter && !minusOuter) inwardSign = -1f;
                else if (!plusOuter && !minusOuter) inwardSign = run.Axis == WallAxis.X ? 1f : -1f;
                else inwardSign = 0f;

                if (inwardSign != 0f)
                    breachSites.Add(new E1SewerBreachSite(Point(run.PointAt(pMid), 0f), run.Axis, inwardSign, (float)actualLen, h));
            },
            OnMidBayColumn: pt => AddSewerColumn(pt, isCorner: false));

        EmitModularWallNetwork(sewerRuns, sewerPreCarved, e1SewerKit, wallCutoutBatches);

        // Emit decorative mid-corridor vertical structural bay columns (strictly between straight full bays — never overlapping L/T/X junctions!)
        for (int ci = 0; ci < sewerColumns.Count; ci++)
        {
            var (pt, _) = sewerColumns[ci];
            string colAsset = (ci & 1) == 0 ? KlamathToxicCavesCatalog.SewerColumnAsset : KlamathToxicCavesCatalog.BrickPillarAsset;
            PlaceWallModule(
                $"wall:e1:sewer_col_{ci}",
                $"SewerBayColumn_{ci}",
                colAsset,
                Point(pt, 0f),
                targetLenX: 0.46f,
                yaw: 0f,
                scaleY: 1.0f,
                uniformColumn: true);
        }

        // Patinate standalone bay columns to dark aged charcoal-iron/stone (BrickWall04 now uses its clean Z-fight-free authentic FO4 brick!)
        if (wallCutoutBatches.Remove(KlamathToxicCavesCatalog.SewerColumnAsset, out var colTfs))
        {
            EmitKlamathToxicTintedBatch(parent, KlamathToxicCavesCatalog.SewerColumnAsset, colTfs,
                tint: new Color(0.42f, 0.45f, 0.42f), minRoughness: 0.84f, metallicOverride: -1f,
                applyWallCutout: true, castShadow: true);
        }
        if (wallCutoutBatches.Remove(KlamathToxicCavesCatalog.BrickPillarAsset, out var pilTfs))
        {
            EmitKlamathToxicTintedBatch(parent, KlamathToxicCavesCatalog.BrickPillarAsset, pilTfs,
                tint: new Color(0.54f, 0.50f, 0.46f), minRoughness: 0.86f, metallicOverride: -1f,
                applyWallCutout: true, castShadow: true);
        }

        EmitKlamathMultiMeshBatches(parent, wallCutoutBatches, applyWallCutout: true, castShadow: true);
        return (snappedDoors, placedWalls, breachSites);
    }

    private void BuildKlamathToxicE1Doors(
        Node3D root,
        Dictionary<string, KlamathToxicDoorOpening> snappedDoors,
        Func<PreviewObject, string> sceneryArt,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null) return;
        var doorsNode = new Node3D { Name = "KlamathToxicE1_Doors" };
        _klamathDoorsNode = doorsNode;
        root.AddChild(doorsNode);

        foreach (PreviewObject doorObj in _layout.Objects)
        {
            if (doorObj.Kind != PreviewKind.Door) continue;
            string art = sceneryArt(doorObj);
            string stem = KlamathCanyonCatalog.NormalizeStem(art);
            string doorPath = KlamathToxicCavesCatalog.DoorAsset(art);
            ArroyoAsset? asset = LoadArroyoAsset(doorPath);
            if (asset == null) { _toxicMissingCount++; continue; }

            bool isElev = stem == "velev08";
            snappedDoors.TryGetValue(doorObj.Source.Key, out KlamathToxicDoorOpening? opening);
            WallAxis axis = opening?.Axis ?? (stem == "brndor01" ? WallAxis.Z : WallAxis.X);
            GroundPoint center = opening?.Center ?? doorObj.Position;
            double width = opening?.Width ?? (isElev ? 1.88 : 1.46);
            double height = opening?.Height ?? (isElev ? 1.92 : 1.88);

            EmitKlamathToxicDoorInstance(doorsNode, doorObj, asset, axis, center, width, height,
                isElevatorDoor: isElev, isBunkerDoor: !isElev, pickShapeCache);
        }
    }

    private void RegisterToxicPickBox(Node3D parent, PreviewObject obj, string filterKey, Vector3 center, Vector3 size, float yaw = 0f)
    {
        var body = new StaticBody3D
        {
            Name = $"ToxPick_{obj.Source.Offset}",
            CollisionLayer = KlamathPick3DLayer,
            CollisionMask = 0,
            Position = center
        };
        var shape = _worldResources.Own(new BoxShape3D { Size = size });
        body.AddChild(new CollisionShape3D { Shape = shape });
        parent.AddChild(body);
        _klamath3DPickBodies[body.GetInstanceId()] = (obj, filterKey);

        var wb = new Aabb(center - size * 0.5f, size);
        float rad = Math.Clamp(MathF.Max(size.X, size.Z) * 0.5f, 0.38f, 1.35f);
        var rec = new KlamathInspectorProp(obj, wb, new Vector3(center.X, MathF.Max(0f, wb.Position.Y), center.Z), yaw, rad, filterKey);
        _klamathInspectorPose[obj.Source.Key] = rec;
        _klamathInspectorPicks.Add(rec);
    }

    private void BuildKlamathToxicE1PropsAndFx(
        Node3D propsNode,
        Node3D fxNode,
        Func<PreviewObject, string> sceneryArt,
        Func<PreviewObject, string> itemArt,
        IReadOnlyList<E1WallLine> placedWalls,
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null) return;

        _klamathToxicGooShader ??= _resources.Own(new Shader { Code = KlamathToxicGooRiverShaderCode });
        _klamathToxicSteamShader ??= _resources.Own(new Shader { Code = KlamathToxicSteamShaderCode });

        var gooMat = _worldResources.Own(new ShaderMaterial { Shader = _klamathToxicGooShader });
        var gooPlane = _worldResources.Own(new PlaneMesh { Size = new Vector2(2.04f, 2.04f) });
        var steamMat = _worldResources.Own(new ShaderMaterial { Shader = _klamathToxicSteamShader });
        var steamQuad = _worldResources.Own(new QuadMesh { Size = new Vector2(1.68f, 2.15f) });

        // Dark recessed hollow pipe backing disc placed directly behind every wall sewer drain grate (sewer09/10)
        var drainVoidDisc = _worldResources.Own(new CylinderMesh { TopRadius = 0.49f, BottomRadius = 0.49f, Height = 0.03f, RadialSegments = 20 });
        var drainVoidMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("070907"),
            Roughness = 0.96f,
            Metallic = 0f
        });

        // Glowing green goo disc seated inside the open top of every barrel7 (RadBarrelGoo)
        var barrelGooDisk = _worldResources.Own(new CylinderMesh { TopRadius = 0.27f, BottomRadius = 0.27f, Height = 0.04f, RadialSegments = 16 });
        var barrelGooMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("4eff26"),
            EmissionEnabled = true,
            Emission = new Color("48ff22"),
            EmissionEnergyMultiplier = 2.4f,
            Roughness = 0.14f,
            Metallic = 0f
        });

        var batchesShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var batchesNoShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var gooPositions = new List<Vector3>();
        var gooLightClusters = new List<Vector3>();
        bool placedElevatorCar = false;

        static void AddBatch(Dictionary<string, List<Transform3D>> dict, string path, Transform3D tf)
        {
            if (!dict.TryGetValue(path, out var list))
                dict[path] = list = new List<Transform3D>();
            list.Add(tf);
        }

        // Dynamic wall-face snapper: locks ladders, torches, wall drains, wall locker, vents & consoles mathematically flush
        // against the ACTUAL placed double-sided 3D brick or bunker wall face (zero floating, zero wall clipping!).
        Vector3 SnapToWallFace(Vector3 rawPos, WallAxis axis, float inwardSign, float propHalfDepth, bool preferBunker)
        {
            E1WallLine? best = null;
            double bestDist = 1.65;
            double pPerp = axis == WallAxis.X ? rawPos.Z : rawPos.X;
            double pAlong = axis == WallAxis.X ? rawPos.X : rawPos.Z;

            foreach (E1WallLine w in placedWalls)
            {
                if (w.Axis != axis) continue;
                if (preferBunker && !w.IsBunker) continue;
                if (pAlong < w.From - 0.65 || pAlong > w.To + 0.65) continue;
                double d = Math.Abs(pPerp - w.Perp);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = w;
                }
            }

            if (best == null && preferBunker)
            {
                foreach (E1WallLine w in placedWalls)
                {
                    if (w.Axis != axis) continue;
                    if (pAlong < w.From - 0.65 || pAlong > w.To + 0.65) continue;
                    double d = Math.Abs(pPerp - w.Perp);
                    if (d < bestDist) { bestDist = d; best = w; }
                }
            }

            if (best == null) return rawPos;
            float snappedPerp = (float)(best.Perp + inwardSign * (best.HalfThickness + propHalfDepth));
            return axis == WallAxis.X
                ? new Vector3(rawPos.X, rawPos.Y, snappedPerp)
                : new Vector3(snappedPerp, rawPos.Y, rawPos.Z);
        }

        void RegisterPlacedProp(PreviewObject obj, string filterKey, ArroyoAsset asset, Transform3D tf, float yaw, bool solidBlocker, float shrink)
        {
            RegisterKlamath3DPickForAsset(propsNode, obj, filterKey, asset, tf, pickShapeCache);
            Aabb wb = TransformAabb(asset.Bounds, tf);
            Vector3 c = new(wb.Position.X + wb.Size.X * 0.5f, MathF.Max(0f, wb.Position.Y), wb.Position.Z + wb.Size.Z * 0.5f);
            float rad = Math.Clamp(MathF.Max(wb.Size.X, wb.Size.Z) * 0.48f, 0.42f, 1.45f);
            var rec = new KlamathInspectorProp(obj, wb, c, yaw, rad, filterKey);
            _klamathInspectorPose[obj.Source.Key] = rec;
            _klamathInspectorPicks.Add(rec);
            if (solidBlocker)
                solidBounds.Add((wb, shrink));
        }

        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind == PreviewKind.Scenery)
            {
                string art = sceneryArt(obj);
                string stem = KlamathCanyonCatalog.NormalizeStem(art);
                KlamathToxicPropSpec? spec = KlamathToxicCavesCatalog.TryResolveScenery(
                    art, obj.Source.Header.Pid, obj.Source.Header.Tile, obj.Source.Offset, 1);

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                    SuppressAllKlamathBodyVisuals(body);

                if (spec == null || spec.Category is KlamathToxicPropCategory.SuppressOnly or KlamathToxicPropCategory.SewerBrickPatch)
                    continue;

                if (spec.Category == KlamathToxicPropCategory.LightSourceOnly)
                {
                    bool isBunker = obj.Source.Header.Tile % 200 <= 58;
                    var light = new OmniLight3D
                    {
                        Name = $"ToxicE1Light_{obj.Source.Offset}",
                        Position = Point(obj.Position, 2.65f),
                        LightColor = isBunker ? new Color("dcebe2") : new Color("b8c69a"),
                        LightEnergy = isBunker ? 1.05f : 0.72f,
                        OmniRange = isBunker ? 11.5f : 10.5f,
                        OmniAttenuation = 1.38f,
                        ShadowEnabled = false,
                        DistanceFadeEnabled = false
                    };
                    fxNode.AddChild(light);
                    _klamathLights.Add(light);
                    _toxicPropCount++;
                    continue;
                }

                if (spec.Category == KlamathToxicPropCategory.RadioactiveGoo)
                {
                    float yLift = 0.022f + (obj.Source.Offset % 7) * 0.0005f;
                    Vector3 wp = Point(obj.Position, yLift);
                    gooPositions.Add(wp);
                    _toxicGooCount++;

                    if (!gooLightClusters.Any(c => c.DistanceSquaredTo(wp) < 3.6f * 3.6f))
                    {
                        gooLightClusters.Add(wp);
                        var gooLight = new OmniLight3D
                        {
                            Name = $"ToxicE1GooGlow_{obj.Source.Offset}",
                            Position = wp + new Vector3(0f, 0.72f, 0f),
                            LightColor = new Color("54ff3c"),
                            LightEnergy = 1.15f,
                            OmniRange = 6.8f,
                            OmniAttenuation = 1.45f,
                            ShadowEnabled = false,
                            DistanceFadeEnabled = false
                        };
                        fxNode.AddChild(gooLight);
                        _klamathLights.Add(gooLight);
                    }

                    var gooBounds = new Aabb(wp - new Vector3(0.62f, 0.05f, 0.62f), new Vector3(1.24f, 0.14f, 1.24f));
                    var gooRec = new KlamathInspectorProp(obj, gooBounds, wp, 0f, 0.62f, "scenery");
                    _klamathInspectorPose[obj.Source.Key] = gooRec;
                    _klamathInspectorPicks.Add(gooRec);
                    continue;
                }

                if (spec.Category == KlamathToxicPropCategory.ToxicSteam)
                {
                    Vector3 wp = Point(obj.Position, 0.98f);
                    var steamRoot = new Node3D { Name = $"ToxicE1Steam_{obj.Source.Offset}", Position = wp };
                    steamRoot.AddChild(new MeshInstance3D { Mesh = steamQuad, MaterialOverride = steamMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
                    steamRoot.AddChild(new MeshInstance3D { Mesh = steamQuad, MaterialOverride = steamMat, Rotation = new Vector3(0f, Mathf.Pi * 0.5f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
                    fxNode.AddChild(steamRoot);
                    _toxicPropCount++;
                    continue;
                }

                if (spec.Category == KlamathToxicPropCategory.WallTorch)
                {
                    Vector3 wp = SnapToWallFace(Point(obj.Position, 1.48f), WallAxis.X, inwardSign: 1f, propHalfDepth: 0.05f, preferBunker: false);
                    var holder = new Node3D { Name = $"ToxicWallTorch_{obj.Source.Offset}", Position = wp };
                    fxNode.AddChild(holder);
                    Vector3 localFlame = new(0f, 0.48f, 0.22f);
                    if (PropScene(KitTorch) is { } torchScene)
                    {
                        var model = torchScene.Instantiate<Node3D>();
                        model.Scale = Vector3.One * 0.72f;
                        holder.AddChild(model);
                        IgniteKitCoalBed(model, 3.8f, _worldResources);
                        Vector3 chama = model.GetNodeOrNull<Node3D>("Tocha_Chama")?.Position ?? new Vector3(0f, 0.93f, 0.46f);
                        localFlame = chama * 0.72f;
                    }
                    Vector3 flameWorld = holder.Transform * localFlame;
                    AttachTempleHdFire(holder, localFlame, flameWorld, TempleFireKind.Torch, obj.Source.Offset, _worldResources);

                    var torchLight = new OmniLight3D
                    {
                        Name = $"ToxicTorchLight_{obj.Source.Offset}",
                        Position = flameWorld + new Vector3(0f, 0.15f, 0.35f),
                        LightColor = new Color("ff9e4a"),
                        LightEnergy = 2.35f,
                        OmniRange = 10.5f,
                        OmniAttenuation = 1.35f,
                        ShadowEnabled = false,
                        DistanceFadeEnabled = false
                    };
                    fxNode.AddChild(torchLight);
                    _klamathLights.Add(torchLight);
                    RegisterTempleFlickerLight(torchLight, TempleFireKind.Torch, obj.Source.Offset);
                    RegisterToxicPickBox(propsNode, obj, "scenery", wp + new Vector3(0f, 0.25f, 0.10f), new Vector3(0.55f, 1.05f, 0.55f));
                    _toxicPropCount++;
                    continue;
                }

                // Industrial Elevator Car & Shaft recessed inside the North bunker shaft behind Elevator Door 15852
                if (spec.Category == KlamathToxicPropCategory.ElevatorShaft)
                {
                    Vector3 shaftCenter = Point(FalloutGrid.HexCenter(15452) - _layout.Origin, 0f) + new Vector3(0.05f, 0f, -0.30f);
                    if (!placedElevatorCar)
                    {
                        placedElevatorCar = true;
                        ArroyoAsset? carAsset = LoadArroyoAsset(KlamathToxicCavesCatalog.ElevatorCarAsset);
                        if (carAsset != null)
                        {
                            float wMax = MathF.Max(0.05f, MathF.Max(carAsset.Bounds.Size.X, carAsset.Bounds.Size.Z));
                            float scY = Math.Clamp(2.55f / MathF.Max(0.05f, carAsset.Bounds.Size.Y * (2.25f / wMax)), 0.75f, 1.35f);
                            Transform3D carTf = GroundedTransform(carAsset, shaftCenter, 2.25f, 0f, sinkY: 0.01f, scaleYMult: scY);
                            string carPath = KlamathToxicCavesCatalog.ElevatorCarAsset;
                            bool cSolid = false, cShadow = true, cCutout = false;
                            float cShrink = 0.12f;
                            if (ResolveAuthoredPropPlacement(obj.Source.Key, "map_object", $"ElevatorCar_{obj.Source.Offset}",
                                    ref carPath, ref carAsset, ref carTf, ref cSolid, ref cShrink, ref cShadow, ref cCutout,
                                    out bool cHidden, sourceObject: obj, filterKey: "scenery") && !cHidden)
                            {
                                AddBatch(cShadow ? batchesShadow : batchesNoShadow, carPath, carTf);
                            }
                            if (!cHidden)
                                RegisterPlacedProp(obj, "scenery", carAsset, carTf, 0f, cSolid, cShrink);
                        }
                        else { _toxicMissingCount++; }

                        ArroyoAsset? shaftAsset = LoadArroyoAsset(KlamathToxicCavesCatalog.ElevatorShaftAsset);
                        if (shaftAsset != null)
                        {
                            Transform3D shTf = GroundedTransform(shaftAsset, shaftCenter + new Vector3(0f, 0f, -0.05f), 2.58f, 0f, sinkY: 0.01f, scaleYMult: 1.85f);
                            string shPath = KlamathToxicCavesCatalog.ElevatorShaftAsset;
                            bool sSolid = false, sShadow = true, sCutout = false;
                            float sShrink = 0.12f;
                            if (ResolveAuthoredPropPlacement("dress:e1:elevator_shaft_liner", "dressing", "ElevatorShaftLiner",
                                    ref shPath, ref shaftAsset, ref shTf, ref sSolid, ref sShrink, ref sShadow, ref sCutout,
                                    out bool sHidden) && !sHidden)
                            {
                                AddBatch(sShadow ? batchesShadow : batchesNoShadow, shPath, shTf);
                            }
                        }
                    }
                    else
                    {
                        RegisterToxicPickBox(propsNode, obj, "scenery", shaftCenter + new Vector3(0f, 1.25f, 0f), new Vector3(2.2f, 2.4f, 2.2f));
                    }
                    _toxicPropCount++;
                    continue;
                }

                if (string.IsNullOrEmpty(spec.AssetPath))
                    continue;

                ArroyoAsset? asset = LoadArroyoAsset(spec.AssetPath);
                if (asset == null)
                {
                    _toxicMissingCount++;
                    continue;
                }

                Vector3 pos = Point(obj.Position, spec.MountHeightY);
                float yaw = spec.YawRadians;
                float targetW = spec.TargetWidth;
                float targetH = spec.TargetHeight;
                float scaleY = spec.ScaleYMult;
                bool solidBlocker = spec.SolidBlocker;
                float blockerShrink = spec.BlockerShrink;

                // Per-landmark precision wall-face snapping verified directly against gecko_e1_bunker_walls.png & gecko_e1_ladder.png!
                if (spec.Category == KlamathToxicPropCategory.LadderUp)
                {
                    // Ladder Up (15148): seated flush against North brick wall facing South (+Z) right beside Lit Wall Torch 15347!
                    pos = SnapToWallFace(Point(obj.Position, 0.01f), WallAxis.X, inwardSign: 1f, propHalfDepth: 0.05f, preferBunker: false);
                    yaw = 0f;
                }
                else if (spec.Category == KlamathToxicPropCategory.SewerDrainGrate)
                {
                    // Barred circular sewer drains (sewer09 on North X-walls, sewer10 on East Z-walls) anchored at floor level
                    // with recessed hollow culvert backing strictly BEHIND the metallic iron grate bars!
                    bool isNorth = stem == "sewer09";
                    pos = SnapToWallFace(Point(obj.Position, 0.02f), isNorth ? WallAxis.X : WallAxis.Z,
                        inwardSign: isNorth ? 1f : -1f, propHalfDepth: 0.06f, preferBunker: false);
                    yaw = isNorth ? 0f : -Mathf.Pi * 0.5f;
                    targetW = 1.08f;
                    targetH = 1.08f;

                    Vector3 backOffset = isNorth ? new Vector3(0f, 0.54f, -0.045f) : new Vector3(0.045f, 0.54f, 0f);
                    Vector3 discRot = isNorth
                        ? new Vector3(Mathf.Pi * 0.5f, 0f, 0f)
                        : new Vector3(0f, 0f, Mathf.Pi * 0.5f);
                    fxNode.AddChild(new MeshInstance3D
                    {
                        Name = $"SewerDrainVoid_{obj.Source.Offset}",
                        Mesh = drainVoidDisc,
                        MaterialOverride = drainVoidMat,
                        Position = pos + backOffset,
                        Rotation = discRot,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                    });
                }
                else if (stem == "bvs30") // 16449: Damaged Monitor Bank backed flush against East bunker vestibule wall
                {
                    pos = SnapToWallFace(Point(obj.Position, 0f), WallAxis.Z, inwardSign: -1f, propHalfDepth: 0.34f, preferBunker: true);
                    yaw = -Mathf.Pi * 0.5f;
                }
                else if (stem == "bvs44") // 19246: Power Control Computer backed flush against East Generator Room wall
                {
                    pos = SnapToWallFace(Point(obj.Position, 0f), WallAxis.Z, inwardSign: -1f, propHalfDepth: 0.34f, preferBunker: true);
                    yaw = -Mathf.Pi * 0.5f;
                }
                else if (stem is "bvs21" or "bvs23") // 17048, 17848, 19844: East bunker wall vent fans
                {
                    pos = SnapToWallFace(Point(obj.Position, 1.48f), WallAxis.Z, inwardSign: -1f, propHalfDepth: 0.07f, preferBunker: true);
                    yaw = -Mathf.Pi * 0.5f;
                }
                else if (stem == "wire02") // 16858: Bunker entrance wing electrical fusebox facing South (+Z)
                {
                    pos = SnapToWallFace(Point(obj.Position, 1.12f), WallAxis.X, inwardSign: 1f, propHalfDepth: 0.06f, preferBunker: true);
                    yaw = 0f;
                }
                else if (stem == "chair7") // 19247: Office chair facing East (+X) toward Power Control Computer 19246
                {
                    yaw = Mathf.Pi * 0.5f;
                }
                else if (spec.Category is KlamathToxicPropCategory.RadBarrelClosed or KlamathToxicPropCategory.RadBarrelGoo or KlamathToxicPropCategory.SteelBarrel)
                {
                    // Tight shrink margin so 100+ corridor barrels block their hexes faithfully without pinching narrow sewer turns
                    blockerShrink = 0.16f;
                }

                if (targetH > 0.08f && asset.Bounds.Size.Y > 0.01f)
                {
                    float wMax = MathF.Max(0.05f, MathF.Max(asset.Bounds.Size.X, asset.Bounds.Size.Z));
                    float uniformScale = targetW / wMax;
                    float curH = asset.Bounds.Size.Y * uniformScale;
                    if (curH > 0.01f)
                        scaleY = Math.Clamp(targetH / curH, 0.55f, 1.65f);
                }

                Transform3D tf = GroundedTransform(asset, pos, targetW, yaw, sinkY: spec.SinkY, scaleYMult: scaleY);
                string effPath = spec.AssetPath;
                ArroyoAsset effAsset = asset;
                bool effSolid = solidBlocker;
                float effShrink = blockerShrink;
                bool effShadow = spec.CastShadow;
                bool effCutout = false;
                bool emitBatch = ResolveAuthoredPropPlacement(
                    obj.Source.Key, "map_object", $"{spec.DisplayLabel}_{obj.Source.Offset}",
                    ref effPath, ref effAsset, ref tf,
                    ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                    out bool hidden, sourceObject: obj, filterKey: "scenery");
                if (hidden) continue;
                if (emitBatch)
                    AddBatch(effShadow ? batchesShadow : batchesNoShadow, effPath, tf);

                RegisterPlacedProp(obj, "scenery", effAsset, tf, yaw, effSolid, effShrink);
                _toxicPropCount++;

                // Bubbling glowing green radioactive goo surface seated inside every open barrel7!
                if (spec.Category == KlamathToxicPropCategory.RadBarrelGoo)
                {
                    Aabb wb = TransformAabb(effAsset.Bounds, tf);
                    fxNode.AddChild(new MeshInstance3D
                    {
                        Name = $"E1BarrelGoo_{obj.Source.Offset}",
                        Mesh = barrelGooDisk,
                        MaterialOverride = barrelGooMat,
                        Position = new Vector3(
                            wb.Position.X + wb.Size.X * 0.5f,
                            wb.Position.Y + wb.Size.Y - 0.10f,
                            wb.Position.Z + wb.Size.Z * 0.5f),
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                    });
                }
                else if (spec.Category == KlamathToxicPropCategory.PowerGenerator)
                {
                    var genLight = new OmniLight3D
                    {
                        Name = $"PowerGeneratorGlow_{obj.Source.Offset}",
                        Position = Point(obj.Position, 2.20f),
                        LightColor = new Color("74d2ff"),
                        LightEnergy = 1.65f,
                        OmniRange = 9.5f,
                        OmniAttenuation = 1.35f,
                        ShadowEnabled = false,
                        DistanceFadeEnabled = false
                    };
                    fxNode.AddChild(genLight);
                    _klamathLights.Add(genLight);
                    RegisterTempleFlickerLight(genLight, TempleFireKind.Brazier, obj.Source.Offset);
                }
                else if (spec.Category == KlamathToxicPropCategory.GlowingEgg)
                {
                    var eggLight = new OmniLight3D
                    {
                        Name = $"ToxicEggGlow_{obj.Source.Offset}",
                        Position = Point(obj.Position, 0.35f),
                        LightColor = new Color("86ff3d"),
                        LightEnergy = 0.55f,
                        OmniRange = 3.2f,
                        OmniAttenuation = 1.6f,
                        ShadowEnabled = false,
                        DistanceFadeEnabled = false
                    };
                    fxNode.AddChild(eggLight);
                    _klamathLights.Add(eggLight);
                }
            }
            else if (obj.Kind == PreviewKind.Item)
            {
                int pid = obj.Source.Header.Pid;
                string stem = KlamathCanyonCatalog.NormalizeStem(itemArt(obj));
                bool isWallLocker = pid == KlamathToxicCavesCatalog.WallLockerPid || stem == "walllkr4";
                if (!isWallLocker) continue;

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                {
                    SuppressAllKlamathBodyVisuals(body);
                    body.SetMeta("prop_model", true);
                }

                string itemPath = KlamathToxicCavesCatalog.WallLockerAsset;
                ArroyoAsset? itemAsset = LoadArroyoAsset(itemPath);
                if (itemAsset == null) { _toxicMissingCount++; continue; }

                // WallLocker (17248): mounted flush on East bunker vestibule wall (c=48) facing West (-X)!
                Vector3 pos = SnapToWallFace(Point(obj.Position, 1.08f), WallAxis.Z, inwardSign: -1f, propHalfDepth: 0.14f, preferBunker: true);
                float yaw = -Mathf.Pi * 0.5f;
                float targetW = 0.78f;
                float targetH = 0.72f;
                float wMax = MathF.Max(0.05f, MathF.Max(itemAsset.Bounds.Size.X, itemAsset.Bounds.Size.Z));
                float scaleY = Math.Clamp(targetH / MathF.Max(0.05f, itemAsset.Bounds.Size.Y * (targetW / wMax)), 0.70f, 1.45f);
                Transform3D tf = GroundedTransform(itemAsset, pos, targetW, yaw, sinkY: 0f, scaleYMult: scaleY);

                bool effSolid = false, effShadow = true, effCutout = false;
                float effShrink = 0.08f;
                bool emitItem = ResolveAuthoredPropPlacement(
                    obj.Source.Key, "map_object", $"WallLocker_{obj.Source.Offset}",
                    ref itemPath, ref itemAsset, ref tf,
                    ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                    out bool hiddenItem, sourceObject: obj, filterKey: "item");
                if (hiddenItem) continue;
                if (emitItem)
                    AddBatch(effShadow ? batchesShadow : batchesNoShadow, itemPath, tf);
                RegisterPlacedProp(obj, "item", itemAsset, tf, yaw, solidBlocker: effSolid, shrink: effShrink);
                _toxicPropCount++;
            }
        }

        if (gooPositions.Count > 0)
        {
            var gooMulti = _worldResources.Own(new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = gooPlane,
                InstanceCount = gooPositions.Count,
                VisibleInstanceCount = gooPositions.Count
            });
            for (int i = 0; i < gooPositions.Count; i++)
                SetMultiMeshInstanceTransform(gooMulti, i, new Transform3D(Basis.Identity, gooPositions[i]));
            fxNode.AddChild(new MultiMeshInstance3D
            {
                Name = "ToxicGooRiverBatch",
                Multimesh = gooMulti,
                MaterialOverride = gooMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        // Patinate wall sewer drains (brushed weathered gunmetal-rust iron bars proud of dark culvert shadow!) & bunker tech
        if (batchesNoShadow.Remove(KlamathToxicCavesCatalog.SewerDrainGrateAsset, out var drainTfs))
            EmitKlamathToxicTintedBatch(propsNode, KlamathToxicCavesCatalog.SewerDrainGrateAsset, drainTfs,
                new Color(0.62f, 0.58f, 0.52f), minRoughness: 0.42f, metallicOverride: 0.72f, applyWallCutout: false, castShadow: false);
        if (batchesShadow.Remove(KlamathToxicCavesCatalog.ServerTowerAsset, out var srvTfs))
            EmitKlamathToxicTintedBatch(propsNode, KlamathToxicCavesCatalog.ServerTowerAsset, srvTfs,
                new Color(0.68f, 0.72f, 0.70f), minRoughness: 0.68f, metallicOverride: -1f, applyWallCutout: false, castShadow: true);
        if (batchesShadow.Remove(KlamathToxicCavesCatalog.ComputerConsoleAsset, out var conTfs))
            EmitKlamathToxicTintedBatch(propsNode, KlamathToxicCavesCatalog.ComputerConsoleAsset, conTfs,
                new Color(0.68f, 0.72f, 0.70f), minRoughness: 0.68f, metallicOverride: -1f, applyWallCutout: false, castShadow: true);
        if (batchesShadow.Remove(KlamathToxicCavesCatalog.PowerGeneratorAsset, out var genTfs))
            EmitKlamathToxicTintedBatch(propsNode, KlamathToxicCavesCatalog.PowerGeneratorAsset, genTfs,
                new Color(0.76f, 0.79f, 0.82f), minRoughness: 0.56f, metallicOverride: -1f, applyWallCutout: false, castShadow: true);

        EmitKlamathMultiMeshBatches(propsNode, batchesShadow, applyWallCutout: false, castShadow: true);
        EmitKlamathMultiMeshBatches(propsNode, batchesNoShadow, applyWallCutout: false, castShadow: false);
    }

    private void BuildKlamathToxicE1Dressing(
        Node3D propsNode,
        Node3D fxNode,
        IReadOnlyList<E1WallLine> placedWalls,
        IReadOnlyList<E1SewerBreachSite> breachSites,
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds)
    {
        if (_layout == null) return;

        var batchesShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var batchesNoShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        static void AddBatch(Dictionary<string, List<Transform3D>> dict, string path, Transform3D tf)
        {
            if (!dict.TryGetValue(path, out var list))
                dict[path] = list = new List<Transform3D>();
            list.Add(tf);
        }

        Vector3 TilePt(int tile, float y = 0f) => Point(FalloutGrid.HexCenter(tile) - _layout.Origin, y);

        void PlaceDress(
            string key,
            string assetPath,
            Vector3 pos,
            float yaw = 0f,
            float targetWidth = 0f,
            float uniformScale = 1.0f,
            float sinkY = 0.01f,
            float scaleYMult = 1.0f,
            bool solidBlocker = false,
            float blockerShrink = 0.08f,
            bool castShadow = true)
        {
            ArroyoAsset? a = LoadArroyoAsset(assetPath);
            if (a == null) { _toxicMissingCount++; return; }
            Vector3 sz = a.Bounds.Size;
            float baseW = targetWidth > 0.01f
                ? targetWidth
                : MathF.Max(0.05f, MathF.Max(sz.X, sz.Z)) * uniformScale;
            Transform3D tf = GroundedTransform(a, pos, baseW, yaw, sinkY: sinkY, scaleYMult: scaleYMult);
            string effPath = assetPath;
            ArroyoAsset effAsset = a;
            bool effSolid = solidBlocker;
            float effShrink = blockerShrink;
            bool effShadow = castShadow;
            bool effCutout = false;
            bool emit = ResolveAuthoredPropPlacement(
                key, "dressing", key,
                ref effPath, ref effAsset, ref tf,
                ref effSolid, ref effShrink, ref effShadow, ref effCutout,
                out bool hidden);
            if (hidden) return;
            if (emit)
                AddBatch(effShadow ? batchesShadow : batchesNoShadow, effPath, tf);
            if (effSolid)
                solidBounds.Add((TransformAabb(effAsset.Bounds, tf), effShrink));
        }

        // --- A. Iconic FO4 Broken-Brick Breach Spills (collapsed brick chunks, damp mud mounds, loose bricks & glowing fungus!) ---
        string[] chunkPool =
        {
            KlamathToxicCavesCatalog.BrickWallChunk01Asset,
            KlamathToxicCavesCatalog.BrickWallChunk02Asset,
            KlamathToxicCavesCatalog.BrickWallChunk03Asset,
            KlamathToxicCavesCatalog.BrickWallChunk04Asset
        };
        string[] brickSmPool =
        {
            KlamathToxicCavesCatalog.BrickDebrisSm01Asset,
            KlamathToxicCavesCatalog.BrickDebrisSm02Asset,
            KlamathToxicCavesCatalog.BrickDebrisSm03Asset,
            KlamathToxicCavesCatalog.BrickDebrisSm04Asset
        };
        string[] fungusPool =
        {
            KlamathToxicCavesCatalog.FungusStalk01Asset,
            KlamathToxicCavesCatalog.FungusStalk02Asset,
            KlamathToxicCavesCatalog.FungusStalk03Asset,
            KlamathToxicCavesCatalog.FungusStalk04Asset
        };

        var fungusLights = new List<Vector3>();
        for (int bi = 0; bi < breachSites.Count; bi++)
        {
            E1SewerBreachSite b = breachSites[bi];
            uint h = b.Seed;
            Vector3 inward = b.Axis == WallAxis.X
                ? new Vector3(0f, 0f, b.InwardSign)
                : new Vector3(b.InwardSign, 0f, 0f);
            Vector3 tangent = b.Axis == WallAxis.X
                ? new Vector3(1f, 0f, 0f)
                : new Vector3(0f, 0f, 1f);
            float baseYaw = b.Axis == WallAxis.X ? (b.InwardSign > 0f ? 0f : Mathf.Pi) : (b.InwardSign > 0f ? Mathf.Pi * 0.5f : -Mathf.Pi * 0.5f);
            float alongJitter = (((h >> 3) % 11u) / 10f - 0.5f) * 0.70f;

            // 1. Loose fallen red-brown bricks spilled cleanly onto the brick flagstones in front of the breach
            PlaceDress(
                $"dress:e1:breach_bricks_{bi}",
                brickSmPool[h % (uint)brickSmPool.Length],
                b.Center + inward * 0.54f + tangent * (alongJitter * 0.6f) + new Vector3(0f, 0.008f, 0f),
                yaw: baseYaw + (((h >> 6) % 7u) - 3f) * 0.22f,
                targetWidth: 1.48f,
                sinkY: 0.0f,
                castShadow: false);

            // 2. Damp subterranean earth/mud mound spilling right out of ~55% of jagged brick wall breaches
            bool hasMudMound = (h % 10u) < 6u;
            if (hasMudMound)
            {
                Vector3 moundPos = b.Center + inward * 0.36f + tangent * alongJitter;
                PlaceDress(
                    $"dress:e1:breach_mud_{bi}",
                    KlamathToxicCavesCatalog.CaveMoundMud04Asset,
                    moundPos,
                    yaw: baseYaw + (((h >> 11) % 9u) - 4f) * 0.28f,
                    targetWidth: 1.18f,
                    sinkY: 0.06f,
                    scaleYMult: 0.68f,
                    castShadow: true);
            }

            // 3. Broken leaning masonry brick chunk wedged beside ~40% of breaches (iconic FO4 reference silhouette!)
            if (((h >> 4) % 10u) < 4u)
            {
                float sideSign = ((h & 2u) == 0u) ? 1f : -1f;
                Vector3 chunkPos = b.Center + inward * 0.28f + tangent * (sideSign * 0.52f);
                PlaceDress(
                    $"dress:e1:breach_chunk_{bi}",
                    chunkPool[(h >> 8) % (uint)chunkPool.Length],
                    chunkPos,
                    yaw: baseYaw + Mathf.Pi * 0.5f + sideSign * 0.24f,
                    targetWidth: 0.96f,
                    sinkY: 0.05f,
                    scaleYMult: 0.72f,
                    castShadow: true);
            }

            // 4. Glowing yellow-green subterranean cave fungus clusters sprouting on ~50% of breach mud/rubble mounds!
            if (((h >> 9) % 10u) < 5u)
            {
                Vector3 fCenter = b.Center + inward * 0.42f + tangent * (alongJitter + 0.14f);
                int stalks = 2 + (int)((h >> 13) % 2u);
                for (int si = 0; si < stalks; si++)
                {
                    float ox = (si - 0.5f) * 0.24f;
                    float oz = ((si & 1) == 0 ? 0.08f : -0.10f);
                    float fScale = 1.42f + ((h >> (si * 3)) % 5u) * 0.14f;
                    PlaceDress(
                        $"dress:e1:breach_fungus_{bi}_{si}",
                        fungusPool[(h + (uint)si) % (uint)fungusPool.Length],
                        fCenter + tangent * ox + inward * oz + new Vector3(0f, hasMudMound ? 0.12f : 0.01f, 0f),
                        yaw: ((h + (uint)si * 53u) % 360u) * (Mathf.Pi / 180f),
                        uniformScale: fScale,
                        sinkY: 0.01f,
                        castShadow: false);
                }

                if (!fungusLights.Any(p => p.DistanceSquaredTo(fCenter) < 4.5f * 4.5f))
                {
                    fungusLights.Add(fCenter);
                    var fLight = new OmniLight3D
                    {
                        Name = $"SewerFungusGlow_{bi}",
                        Position = fCenter + inward * 0.35f + new Vector3(0f, 0.55f, 0f),
                        LightColor = new Color("92ff38"),
                        LightEnergy = 0.88f,
                        OmniRange = 4.4f,
                        OmniAttenuation = 1.48f,
                        ShadowEnabled = false,
                        DistanceFadeEnabled = false
                    };
                    fxNode.AddChild(fLight);
                    _klamathLights.Add(fLight);
                }
            }
        }

        // --- B. Vertical Rusted Sewer Drainpipes mounted along long intact brick sewer walls ---
        int pipeIdx = 0;
        for (int wi = 0; wi < placedWalls.Count; wi++)
        {
            E1WallLine w = placedWalls[wi];
            if (w.IsBunker || (w.To - w.From) < 4.8) continue;
            // Mount one clean vertical cast-iron drainpipe per long brick corridor wall facing the camera (+Z or -X)
            double along = (w.From + w.To) * 0.5;
            float inwardSign = w.Axis == WallAxis.X ? 1f : -1f;
            Vector3 pipePos = w.Axis == WallAxis.X
                ? new Vector3((float)along, 0.02f, (float)(w.Perp + inwardSign * (w.HalfThickness + 0.07)))
                : new Vector3((float)(w.Perp + inwardSign * (w.HalfThickness + 0.07)), 0.02f, (float)along);
            // Skip if directly colliding with a breach site
            if (breachSites.Any(bs => bs.Center.DistanceSquaredTo(pipePos) < 1.35f * 1.35f)) continue;
            PlaceDress(
                $"dress:e1:sewer_pipe_{pipeIdx++}",
                KlamathToxicCavesCatalog.SewerPipeWall01Asset,
                pipePos,
                yaw: w.Axis == WallAxis.X ? 0f : -Mathf.Pi * 0.5f,
                uniformScale: 1.12f,
                sinkY: 0.0f,
                castShadow: true);
        }

        // --- C. East Pre-War Military Bunker Wing Storytelling Props (Elevator Vestibule & Smiley's Generator Room) ---
        Vector3 SnapBunker(int tile, float y, WallAxis axis, float inwardSign, float depth)
        {
            Vector3 raw = TilePt(tile, y);
            E1WallLine? best = null;
            double bestDist = 1.65;
            double pPerp = axis == WallAxis.X ? raw.Z : raw.X;
            double pAlong = axis == WallAxis.X ? raw.X : raw.Z;
            foreach (E1WallLine w in placedWalls)
            {
                if (!w.IsBunker || w.Axis != axis) continue;
                if (pAlong < w.From - 0.65 || pAlong > w.To + 0.65) continue;
                double d = Math.Abs(pPerp - w.Perp);
                if (d < bestDist) { bestDist = d; best = w; }
            }
            if (best == null) return raw;
            float sp = (float)(best.Perp + inwardSign * (best.HalfThickness + depth));
            return axis == WallAxis.X ? new Vector3(raw.X, y, sp) : new Vector3(sp, y, raw.Z);
        }

        // Elevator Vestibule (floor mat, call button, reactor/exit signage, wall debris — strictly below 2.70m wall cap!)
        PlaceDress("dress:e1:vest_mat",         KlamathToxicCavesCatalog.FloorMatMedAsset,      TilePt(16252, 0.010f), yaw: 0f, uniformScale: 0.96f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e1:elev_btn",         KlamathToxicCavesCatalog.ElevatorButtonAsset,   SnapBunker(15850, 1.30f, WallAxis.X, 1f, 0.04f), yaw: 0f, uniformScale: 0.015f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e1:sign_rad_elev",    KlamathToxicCavesCatalog.RadWarningSignAsset,   SnapBunker(15855, 1.54f, WallAxis.X, 1f, 0.04f), yaw: 0f, uniformScale: 0.014f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e1:sign_reactor",     KlamathToxicCavesCatalog.SignReactorRightAsset, SnapBunker(18255, 1.88f, WallAxis.X, 1f, 0.03f), yaw: 0f, uniformScale: 0.88f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e1:sign_exit",        KlamathToxicCavesCatalog.SignExitLeftAsset,     SnapBunker(16848, 1.88f, WallAxis.Z, -1f, 0.03f), yaw: -Mathf.Pi * 0.5f, uniformScale: 0.88f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e1:vest_debris",      KlamathToxicCavesCatalog.TileDebris01Asset,     TilePt(17655, 0.008f), yaw: 0.65f, uniformScale: 0.68f, sinkY: 0f, castShadow: false);

        // Generator Room (Smiley's sanctuary around Power Generator 18647: toolbox, gas canister, safety sign, debris)
        PlaceDress("dress:e1:gen_sign_safety",  KlamathToxicCavesCatalog.SignSafetyBg03Asset,   SnapBunker(18844, 1.48f, WallAxis.Z, -1f, 0.03f), yaw: -Mathf.Pi * 0.5f, uniformScale: 0.52f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e1:gen_toolbox",      KlamathToxicCavesCatalog.ToolboxAsset,          TilePt(19450, 0f) + new Vector3(0.15f, 0f, 0.12f), yaw: 0.42f, uniformScale: 0.98f, sinkY: 0.01f);
        PlaceDress("dress:e1:gen_canister",     KlamathToxicCavesCatalog.GasCanisterAsset,      TilePt(18445, 0f) + new Vector3(-0.12f, 0f, 0.18f), yaw: -0.25f, uniformScale: 1.25f, sinkY: 0.01f);
        PlaceDress("dress:e1:gen_debris",       KlamathToxicCavesCatalog.HighTechDebris01Asset, TilePt(19651, 0.008f), yaw: 1.15f, uniformScale: 0.58f, sinkY: 0f, castShadow: false);

        // Ladder Alcove atmospheric brick rubble & glowing fungus accent right near the sewer entrance!
        PlaceDress("dress:e1:ladder_bricks",    KlamathToxicCavesCatalog.BrickDebrisSm02Asset,  TilePt(15749, 0.008f), yaw: 0.40f, targetWidth: 1.35f, sinkY: 0f, castShadow: false);
        PlaceDress("dress:e1:ladder_fungus1",   KlamathToxicCavesCatalog.FungusStalk01Asset,    TilePt(15550, 0.01f) + new Vector3(0.15f, 0f, -0.10f), yaw: 0.35f, uniformScale: 1.65f, sinkY: 0.01f, castShadow: false);
        PlaceDress("dress:e1:ladder_fungus2",   KlamathToxicCavesCatalog.FungusStalk03Asset,    TilePt(15550, 0.01f) + new Vector3(-0.12f, 0f, 0.08f), yaw: 2.15f, uniformScale: 1.45f, sinkY: 0.01f, castShadow: false);

        // Emit ONLY the real 3D loose broken bricks (skipping the 1mm flat ground-decal skirt submesh!) & darken masonry/mud
        foreach (string rubblePath in brickSmPool)
        {
            if (batchesNoShadow.Remove(rubblePath, out var rTfs))
                EmitKlamathToxicTintedBatch(propsNode, rubblePath, rTfs,
                    new Color(0.54f, 0.46f, 0.38f), minRoughness: 0.86f, metallicOverride: 0f,
                    applyWallCutout: false, castShadow: false, skipFlatSkirtParts: true);
        }
        foreach (string chunkPath in chunkPool)
        {
            if (batchesShadow.Remove(chunkPath, out var cTfs))
                EmitKlamathToxicTintedBatch(propsNode, chunkPath, cTfs,
                    new Color(0.36f, 0.31f, 0.26f), minRoughness: 0.88f, metallicOverride: 0f, applyWallCutout: false, castShadow: true);
        }
        if (batchesShadow.Remove(KlamathToxicCavesCatalog.CaveMoundMud04Asset, out var mudTfs))
        {
            EmitKlamathToxicTintedBatch(propsNode, KlamathToxicCavesCatalog.CaveMoundMud04Asset, mudTfs,
                new Color(0.36f, 0.31f, 0.25f), minRoughness: 0.84f, metallicOverride: 0f, applyWallCutout: false, castShadow: true);
        }

        EmitKlamathMultiMeshBatches(propsNode, batchesShadow, applyWallCutout: false, castShadow: true);
        EmitKlamathMultiMeshBatches(propsNode, batchesNoShadow, applyWallCutout: false, castShadow: false);

        // --- D. Moody Subterranean Sewer & Industrial Bunker Accent Lighting ---
        void AddE1Light(string name, int tile, float y, Color col, float energy, float range)
        {
            var l = new OmniLight3D
            {
                Name = name,
                Position = TilePt(tile, y),
                LightColor = col,
                LightEnergy = energy,
                OmniRange = range,
                OmniAttenuation = 1.35f,
                ShadowEnabled = false,
                DistanceFadeEnabled = false
            };
            fxNode.AddChild(l);
            _klamathLights.Add(l);
        }

        // Cool industrial Pre-War Bunker lights (clean architectural contrast against the moody toxic green brick sewer!)
        AddE1Light("E1Bunker_Shaft",      15452, 2.55f, new Color("ffc478"), 1.55f, 8.5f);
        AddE1Light("E1Bunker_Vestibule",  17052, 2.75f, new Color("dcebe2"), 1.25f, 11.5f);
        AddE1Light("E1Bunker_Generator",  19048, 2.75f, new Color("bce6ff"), 1.20f, 10.5f);

        // Moody greenish-ochre sewer tunnel fills (restrained so glowing goo rivers, fungus spores & ladder torch pop!)
        AddE1Light("E1Sewer_NorthWest",   13298, 2.65f, new Color("9eb478"), 0.58f, 13.5f);
        AddE1Light("E1Sewer_NorthEast",   13274, 2.65f, new Color("8cc06e"), 0.62f, 13.5f);
        AddE1Light("E1Sewer_WestAlcove",  16146, 2.60f, new Color("c4a678"), 0.56f, 11.5f);
        AddE1Light("E1Sewer_WestHall",    17726, 2.65f, new Color("9cae7c"), 0.58f, 13.5f);
        AddE1Light("E1Sewer_Central",     18496, 2.65f, new Color("86c268"), 0.62f, 14.0f);
        AddE1Light("E1Sewer_EastGoo",     18864, 2.65f, new Color("7cd458"), 0.66f, 13.5f);
        AddE1Light("E1Sewer_SouthWest",   20912, 2.65f, new Color("98aa78"), 0.56f, 13.5f);
        AddE1Light("E1Sewer_SouthEast",   23280, 2.65f, new Color("8eb872"), 0.60f, 14.0f);
    }

    private void ApplyKlamathToxicFilterVisibility()
    {
        if (_klamathToxicRoot == null || !IsInstanceValid(_klamathToxicRoot)) return;
        _klamathToxicRoot.Visible = ArchitectureActive;
        if (_klamathToxicWallsNode != null && IsInstanceValid(_klamathToxicWallsNode))
            _klamathToxicWallsNode.Visible = ArchitectureActive && _hud.Filters["wall"];
        if (_klamathToxicPropsNode != null && IsInstanceValid(_klamathToxicPropsNode))
            _klamathToxicPropsNode.Visible = ArchitectureActive && _hud.Filters["scenery"];
        if (_klamathToxicFxNode != null && IsInstanceValid(_klamathToxicFxNode))
            _klamathToxicFxNode.Visible = ArchitectureActive && _hud.Filters["scenery"];
        if (_klamathDoorsNode != null && IsInstanceValid(_klamathDoorsNode))
            _klamathDoorsNode.Visible = ArchitectureActive && _hud.Filters["exit"];
    }

    private async Task CheckKlamathToxicCavesScene()
    {
        async Task Frames(int count)
        {
            for (int i = 0; i < count; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("KlamathToxicCaves check failed: " + msg);
        }

        Assert(_campaign != null && _campaign.CurrentMap == PrologueWorldMap.ToxicCaves,
            $"Expected Klamath Toxic Caves map ({PrologueWorldMap.ToxicCaves}), got {_campaign?.CurrentMap}.");
        Assert(ArchitectureActive, "3D presentation mode must be active for Klamath Toxic Caves check.");

        int totalMissing = 0;
        int totalGoo = 0;
        int totalProps = 0;
        int totalDoors = 0;
        bool sawSmiley = false;
        bool sawSentry = false;

        async Task AssertPick3D(string label, Func<PreviewObject, bool> predicate, float zoom = 11.5f)
        {
            PreviewObject target = _layout!.Objects.FirstOrDefault(predicate)
                ?? throw new InvalidOperationException($"KlamathToxicCaves pick target '{label}' not found on elev {_elevation}.");
            Assert(_klamathInspectorPose.TryGetValue(target.Source.Key, out KlamathInspectorProp? pose),
                $"Target '{label}' missing from _klamathInspectorPose on elev {_elevation}.");
            _yaw = DefaultIsometricYaw;
            _camera.Size = zoom;
            Vector3 c = pose!.WorldBounds.GetCenter();
            _focus = new Vector3(c.X, 0f, c.Z);
            UpdateCamera();
            await Frames(3);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            Vector2 sp = _camera.UnprojectPosition(c);
            PreviewObject? inspHit = InspectorObjectAtScreen(sp);
            PreviewObject? gameHit = InteractionObjectAtScreen(sp);
            Assert(inspHit?.Source.Key == target.Source.Key || gameHit?.Source.Key == target.Source.Key,
                $"Rule 13 3D pick miss on elev {_elevation} for '{label}' (expected {target.Source.Key}, insp={inspHit?.Source.Key ?? "null"}, game={gameHit?.Source.Key ?? "null"}).");
        }

        foreach (int elev in new[] { 0, 1, 2 })
        {
            if (_elevation != elev)
            {
                ChangeElevation(elev);
                await Frames(4);
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            }

            Assert(KlamathToxicActive && KlamathToxicTerrainActive && _klamathToxicWallsNode != null && _klamathToxicPropsNode != null,
                $"Toxic Caves 3D scene did not load on elevation {elev}.");
            Assert(_toxicMissingCount == 0, $"Missing {_toxicMissingCount} Toxic Caves assets on elevation {elev}.");
            totalMissing += _toxicMissingCount;
            totalGoo += _toxicGooCount;
            totalProps += _toxicPropCount;
            totalDoors += _klamathDoors.Count;

            var unmapped = new List<string>();
            foreach (PreviewObject obj in _layout!.Objects)
            {
                if (obj.Kind != PreviewKind.Scenery) continue;
                string art = ArtName("art/scenery/scenery.lst", obj.Source.Header.Fid & 0xFFF);
                if (KlamathToxicCavesCatalog.TryResolveScenery(art, obj.Source.Header.Pid, obj.Source.Header.Tile, obj.Source.Offset, elev) == null)
                    unmapped.Add($"{art}(pid=0x{obj.Source.Header.Pid:X8}@t{obj.Source.Header.Tile})");
            }
            Assert(unmapped.Count == 0, $"Unmapped scenery FRMs on elev {elev}: {string.Join(", ", unmapped.Distinct().Take(12))}");

            if (elev == 1)
                sawSmiley = _layout.Objects.Any(o => o.Kind == PreviewKind.Critter && o.Source.Header.Pid == KlamathToxicCavesCatalog.SmileyPid);
            if (elev == 2)
                sawSentry = _layout.Objects.Any(o => o.Kind == PreviewKind.Critter && o.Source.Header.Pid == KlamathToxicCavesCatalog.SentryBotPid);

            if (elev == 0)
            {
                SetOriginalFloor(true);
                await Frames(2);
                Assert(!_klamathToxicFloorNode!.Visible && _originalFloor != null && _originalFloor.Visible,
                    "Original floor toggle [O] did not swap Toxic Caves floor on elev 0.");
                SetOriginalFloor(false);
                await Frames(2);
                Assert(_klamathToxicFloorNode.Visible, "Disabling [O] did not restore Toxic Caves floor on elev 0.");
            }

            if (_klamathDoors.Count > 0)
            {
                var sampleDoor = _klamathDoors.Values.First();
                float closedYaw = sampleDoor.Pivot.Rotation.Y;
                PoseKlamathDoor(sampleDoor, open: true);
                Assert(MathF.Abs(sampleDoor.Pivot.Rotation.Y - closedYaw) > 0.5f,
                    $"Toxic Caves 3D door did not swing open on elev {elev}.");
                PoseKlamathDoor(sampleDoor, open: false);
            }

            SetCameraFollow(false);
            if (elev == 0)
            {
                // Verify real 3D mesh picking on ALL key E0 physical props (Rule §13)!
                await AssertPick3D("LadderDown (20879)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == KlamathToxicCavesCatalog.Elev0LadderDownTile && o.Source.Header.Pid == KlamathToxicCavesCatalog.LadderDownPid);
                await AssertPick3D("AlcoveLocker (23712)", o => o.Kind == PreviewKind.Item && o.Source.Header.Tile == 23712);
                await AssertPick3D("AlcoveDoor (23107)", o => o.Kind == PreviewKind.Door && o.Source.Header.Tile == KlamathToxicCavesCatalog.Elev0AlcoveDoorTile);
                await AssertPick3D("RustedMetalTable (24305)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 24305);
                await AssertPick3D("AlcoveCrates (23705)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 23705);
                await AssertPick3D("RadGooBarrel (18107)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 18107 && o.Source.Header.Pid == 0x02000228);
            }
            else if (elev == 1)
            {
                await AssertPick3D("PowerGenerator (18647)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == KlamathToxicCavesCatalog.Elev1GeneratorTile);
                await AssertPick3D("ElevatorDoor E1 (15852)", o => o.Kind == PreviewKind.Door && o.Source.Header.Tile == KlamathToxicCavesCatalog.Elev1ElevatorDoorTile);
                await AssertPick3D("GeneratorDoor E1 (18252)", o => o.Kind == PreviewKind.Door && o.Source.Header.Tile == KlamathToxicCavesCatalog.Elev1GeneratorDoorTile);
                await AssertPick3D("WallLocker (17248)", o => o.Kind == PreviewKind.Item && o.Source.Header.Tile == 17248);
                await AssertPick3D("LadderUp (15148)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == KlamathToxicCavesCatalog.Elev1LadderUpTile && o.Source.Header.Pid == KlamathToxicCavesCatalog.LadderUpPid);
                await AssertPick3D("PowerControlComputer (19246)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 19246);
            }
            else if (elev == 2)
            {
                await AssertPick3D("ElevatorDoor E2 (14280)", o => o.Kind == PreviewKind.Door && o.Source.Header.Tile == KlamathToxicCavesCatalog.Elev2ElevatorDoorTile);
                await AssertPick3D("RobotPod (14872)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == KlamathToxicCavesCatalog.Elev2RobotPodTileA);
                await AssertPick3D("ServerTower (13700)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 13700);
                await AssertPick3D("ArmoryShelf (16289)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 16289);
                await AssertPick3D("CommDesk (15300)", o => o.Kind == PreviewKind.Item && o.Source.Header.Tile == 15300);
                await AssertPick3D("SouthVaultLocker (20877)", o => o.Kind == PreviewKind.Item && o.Source.Header.Tile == 20877);
            }

            if (_capture != null)
            {
                Vector3 TilePt(int tile) => Point(FalloutGrid.HexCenter(tile) - _layout.Origin, 0f);
                _yaw = DefaultIsometricYaw;
                if (elev == 0)
                {
                    _camera.Size = 24f;
                    _focus = TilePt(19906);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e0-01-overview.png"));

                    _camera.Size = 15.5f;
                    _focus = TilePt(18534);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e0-02-entrance.png"));

                    _camera.Size = 11.5f;
                    _focus = TilePt(23508);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e0-03-alcove.png"));

                    _camera.Size = 13.5f;
                    _focus = TilePt(19707);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e0-04-goo-barrels.png"));

                    _camera.Size = 13.5f;
                    _focus = TilePt(20881);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e0-05-ladder-down.png"));
                }
                else if (elev == 1)
                {
                    _camera.Size = 36.0f;
                    _focus = TilePt(18492);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e1-01-overview.png"));

                    _camera.Size = 16.5f;
                    _focus = TilePt(17650);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e1-02-bunker-generator-smiley.png"));

                    _camera.Size = 15.0f;
                    _focus = TilePt(13885);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e1-03-sewer-broken-walls.png"));

                    _camera.Size = 16.0f;
                    _focus = TilePt(18868);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e1-04-goo-barrels-drains.png"));

                    _camera.Size = 13.5f;
                    _focus = TilePt(15546);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e1-05-ladder-torch.png"));

                    _camera.Size = 11.5f;
                    _focus = TilePt(19496);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e1-06-sewer-closeup.png"));
                }
                else if (elev == 2)
                {
                    _camera.Size = 28.0f;
                    _focus = TilePt(17882);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e2-01-overview.png"));

                    _camera.Size = 15.0f;
                    _focus = TilePt(14680);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e2-02-elevator-sentry.png"));

                    _camera.Size = 14.5f;
                    _focus = TilePt(14897);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e2-03-comms-servers.png"));

                    _camera.Size = 17.0f;
                    _focus = TilePt(18081);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e2-04-corridor-cells.png"));

                    _camera.Size = 16.5f;
                    _focus = TilePt(21681);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e2-05-south-vault.png"));

                    // Opposite-side angle revealing Comms Office desks 15296/15300, chairs 15696/15700 & desktop props!
                    _yaw = DefaultIsometricYaw + Mathf.Pi;
                    _camera.Size = 14.5f;
                    _focus = TilePt(15298);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e2-06-comms-desks.png"));
                    _yaw = DefaultIsometricYaw;
                }
            }
        }

        Assert(sawSmiley, "Expected Smiley the Trapper on Toxic Caves elevation 1.");
        Assert(sawSentry, "Expected Sentry Bot Mark II on Toxic Caves elevation 2.");
        ChangeElevation(0);
        await Frames(2);

        GD.Print($"KLAMATH_TOXIC_CAVES_TEST_OK: mode=SCULPTED_E0_MODULAR_E1_E2, elevations=3, doors={totalDoors}, goo={totalGoo}, picks={totalProps}, smiley={sawSmiley}, sentry={sawSentry}, missing={totalMissing}.");
    }
}
