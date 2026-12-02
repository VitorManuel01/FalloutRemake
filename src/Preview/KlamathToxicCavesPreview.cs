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

    private bool _klamathToxicCavesTest;
    private Shader? _klamathToxicE0FloorShader;
    private Shader? _klamathToxicE0CavernShader;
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

    /// <summary>
    /// Calibrated per-elevation alignment transform for Elevations 1 &amp; 2 until their dedicated sculpted rebuild passes.
    /// </summary>
    private static Transform3D GetToxicModLevelTransform(int elevation, GroundPoint origin)
    {
        (Vector3 scale, float absX, float absZ) = elevation switch
        {
            0 => (new Vector3(0.7886f, 0.90f, 1.2791f), 81.014f, 99.920f),
            1 => (new Vector3(1.4084f, 1.02f, 1.4611f), 86.528f, 88.284f),
            _ => (new Vector3(1.0936f, 1.00f, 0.9953f), 100.924f, 89.090f),
        };
        return new Transform3D(
            Basis.FromScale(scale),
            new Vector3(absX - (float)origin.X, 0.0f, absZ - (float)origin.Z));
    }

    private static readonly (Vector3 LocalPos, WallAxis Axis, double Width, double Height)[] ToxicModDoorsE1 =
    {
        (new Vector3(32.0f, 0.0f, -8.2645f), WallAxis.X, 1.90, 2.38),
        (new Vector3(26.75f, 0.0f, 3.0f), WallAxis.X, 1.62, 2.34),
    };

    private static readonly (Vector3 LocalPos, WallAxis Axis, double Width, double Height)[] ToxicModDoorsE2 =
    {
        (new Vector3(3.25f, 0.0f, -19.5f), WallAxis.Z, 1.90, 2.38),
        (new Vector3(-1.0f, 0.0f, -17.75f), WallAxis.Z, 1.62, 2.34),
        (new Vector3(-22.0f, 0.0f, -18.0f), WallAxis.X, 1.62, 2.34),
        (new Vector3(2.0f, 0.0f, -9.0f), WallAxis.X, 1.62, 2.34),
        (new Vector3(-2.0f, 0.0f, -5.0f), WallAxis.Z, 1.62, 2.34),
        (new Vector3(-2.0f, 0.0f, 3.0f), WallAxis.Z, 1.62, 2.34),
        (new Vector3(-2.0f, 0.0f, 11.0f), WallAxis.Z, 1.62, 2.34),
        (new Vector3(3.0f, 0.0f, -8.0f), WallAxis.Z, 1.62, 2.34),
        (new Vector3(3.0f, 0.0f, 0.0f), WallAxis.Z, 1.62, 2.34),
        (new Vector3(3.0f, 0.0f, 8.0f), WallAxis.Z, 1.62, 2.34),
        (new Vector3(2.0f, 0.0f, 12.0f), WallAxis.X, 1.62, 2.34),
    };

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

        // Elevations 1 & 2 preserved cleanly until their dedicated elevation rebuild passes
        BuildKlamathToxicLegacyModElevation(SceneryArt, ItemArt);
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
        BuildKlamathToxicE0SculptedWalls(_klamathToxicWallsNode, _klamathToxicPlan, solidBounds);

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

        // 6. Synchronize 3D solid prop footprints (barrels, locker, tables, crates) with HexNavigation!
        RegisterKlamath3DFootprintBlockers(PrologueWorldMap.ToxicCaves, solidBounds);

        GD.Print($"KLAMATH_TOXIC_3D_OK: mode=SCULPTED_CAVE_KIT, elev=0, tiles={_klamathToxicPlan.TileCount}, wallRuns={_klamathToxicPlan.WallRuns.Length}, corners={_klamathToxicPlan.Corners.Length}, doors={_klamathDoors.Count}, goo={_toxicGooCount}, props={_toxicPropCount}, blockers={solidBounds.Count}, lights={_klamathLights.Count}, missing={_toxicMissingCount}.");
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

        parent.AddChild(new MeshInstance3D
        {
            Name = "KlamathToxicE0_TerrainMesh",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });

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
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds)
    {
        if (_layout == null) return;

        // 1. SINGLE CONTINUOUS STEEP NEAR-90° ORGANICALLY SCULPTED 3D CAVERN SHELL (CaveE0_SculptedCavern.glb):
        //    Uses exact extracted FO4 Toxic Caves mod cavewall01 + commonwealthrockslab01cave + cavefloormud01
        //    albedo + true triplanar normal maps, steep excavated clay/rock walls with deep vertical carved ribs,
        //    uniform 2.42m height, seamless continuous exterior roof mass, and integrated player WallCutout!
        Vector3 anchor20100 = Point(FalloutGrid.HexCenter(20100) - _layout.Origin, 0f);
        ArroyoAsset? cavernShell = LoadArroyoAsset(KlamathToxicCavesCatalog.CaveE0SculptedCavernAsset);
        if (cavernShell != null)
        {
            _klamathToxicE0CavernShader ??= _resources.Own(new Shader { Code = KlamathToxicE0CavernShaderCode });
            var cavernMat = _worldResources.Own(new ShaderMaterial { Shader = _klamathToxicE0CavernShader });
            Texture2D? LoadTex(string p) => ResourceLoader.Exists(p) ? ResourceLoader.Load<Texture2D>(p) : null;
            string td = KlamathToxicCavesCatalog.ToxicTexDir;
            if (LoadTex(td + "KlaTox_FO4CaveWall_albedo.png") is { } wa) cavernMat.SetShaderParameter("wall_albedo", wa);
            if (LoadTex(td + "KlaTox_FO4CaveWall_normal.png") is { } wn) cavernMat.SetShaderParameter("wall_normal", wn);
            if (LoadTex(td + "KlaTox_FO4RockSlab01_albedo.png") is { } ra) cavernMat.SetShaderParameter("rock_albedo", ra);
            if (LoadTex(td + "KlaTox_FO4RockSlab01_normal.png") is { } rn) cavernMat.SetShaderParameter("rock_normal", rn);
            if (LoadTex(td + "KlaTox_FO4CaveMud_albedo.png") is { } ma) cavernMat.SetShaderParameter("mud_albedo", ma);
            _cutoutMaterials.Add(cavernMat);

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

        void PlaceGrounded(
            Dictionary<string, List<Transform3D>> batch,
            string assetPath,
            Vector3 pos,
            float targetW,
            float yaw,
            float sinkY = 0.02f,
            float scaleYMult = 1f,
            bool solidBlocker = false,
            float blockerShrink = 0.12f)
        {
            ArroyoAsset? a = LoadArroyoAsset(assetPath);
            if (a == null) { _toxicMissingCount++; return; }
            Transform3D tf = GroundedTransform(a, pos, targetW, yaw, sinkY: sinkY, scaleYMult: scaleYMult);
            AddBatch(batch, assetPath, tf);
            if (solidBlocker)
                solidBounds.Add((TransformAabb(a.Bounds, tf), blockerShrink));
        }

        void PlaceNative(
            Dictionary<string, List<Transform3D>> batch,
            string assetPath,
            Vector3 pos,
            float yaw,
            float uniformScale = 1f,
            float sinkY = 0.02f,
            bool solidBlocker = false,
            float blockerShrink = -0.04f)
        {
            ArroyoAsset? a = LoadArroyoAsset(assetPath);
            if (a == null) { _toxicMissingCount++; return; }
            Vector3 sz = a.Bounds.Size;
            float baseW = MathF.Max(0.05f, MathF.Max(sz.X, sz.Z)) * uniformScale;
            Transform3D tf = GroundedTransform(a, pos, baseW, yaw, sinkY: sinkY, scaleYMult: 1f);
            AddBatch(batch, assetPath, tf);
            if (solidBlocker)
                solidBounds.Add((TransformAabb(a.Bounds, tf), blockerShrink));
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
            AddBatch(tallCutoutBatches, KlamathToxicCavesCatalog.CaveMineBulkheadAsset, tf);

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
        PlaceGrounded(solidBatches, KlamathToxicCavesCatalog.ForkliftAsset, forkliftPos,
            targetW: 2.85f, yaw: 0.38f, sinkY: 0.02f, scaleYMult: 1.0f, solidBlocker: true, blockerShrink: 0.15f);
        PlaceGrounded(solidBatches, KlamathToxicCavesCatalog.OrangeCrateAsset, forkliftPos + new Vector3(-1.80f, 0f, 0.85f),
            targetW: 1.22f, yaw: 0.25f, sinkY: 0.02f, solidBlocker: true, blockerShrink: 0.08f);
        PlaceGrounded(solidBatches, KlamathToxicCavesCatalog.WoodCrate02Asset, forkliftPos + new Vector3(1.55f, 0f, 1.05f),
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
        foreach (var (pPos, pYaw, pW, pAlt) in fo4Pallets)
        {
            string pPath = pAlt ? KlamathToxicCavesCatalog.WoodWalkway02Asset : KlamathToxicCavesCatalog.WoodWalkway01Asset;
            PlaceGrounded(flatWalkwayBatches, pPath, pPos, targetW: pW, yaw: pYaw, sinkY: 0.11f, scaleYMult: 0.72f);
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
        foreach (var (sPos, faceYaw, isPanel) in fo4Shoring)
        {
            if (isPanel)
            {
                PlaceNative(shoringPanelBatches, KlamathToxicCavesCatalog.TimberShoringAsset, sPos,
                    yaw: faceYaw + Mathf.Pi * 0.5f, uniformScale: 1.0f, sinkY: 0.04f, solidBlocker: true, blockerShrink: -0.06f);
            }
            else
            {
                PlaceNative(shoringPostBatches, KlamathToxicCavesCatalog.TimberPostAsset, sPos,
                    yaw: faceYaw, uniformScale: 1.0f, sinkY: 0.04f, solidBlocker: true, blockerShrink: -0.06f);
            }
        }

        // 6. AUTHENTIC FO4 HOODED MINING WORK-LAMPS (HoodedLamp02) MOUNTED DIRECTLY ON REAL TIMBER POSTS!
        void AddMineWorkLamp(string name, Vector3 postPos, float faceYaw, float energy, float range)
        {
            Vector3 fwd = new(MathF.Sin(faceYaw), 0f, MathF.Cos(faceYaw));
            PlaceGrounded(tallCutoutBatches, KlamathToxicCavesCatalog.HoodedLampAsset, postPos + new Vector3(0f, 1.86f, 0f) + fwd * 0.14f,
                targetW: 0.54f, yaw: faceYaw, sinkY: 0f);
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
        AddMineWorkLamp("MineLamp_WestEntry",   Anchor20100Pt(-33.77f, -12.54f, 0f),  0.00f, 1.05f, 9.5f);
        AddMineWorkLamp("MineLamp_ForkliftBay", Anchor20100Pt(-16.18f,  -4.19f, 0f), -0.96f, 1.35f, 10.5f);
        AddMineWorkLamp("MineLamp_LadderShaft", Anchor20100Pt( 17.58f,   1.49f, 0f), -0.32f, 1.45f, 11.0f);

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
        foreach (var (rPath, rPos, rW, rYaw, rSink, rSy, rBlock) in fo4Rocks)
        {
            PlaceGrounded(solidBatches, rPath, rPos, targetW: rW, yaw: rYaw, sinkY: rSink, scaleYMult: rSy,
                solidBlocker: rBlock, blockerShrink: 0.22f);
        }

        // 8. DRAMATIC FO4 COLLAPSED ROCK & RUSTED STEEL GIRDER CAVE-IN BEHIND EAST LADDER CHAMBER (toxic.e0-03!)
        Vector3 collapsePos = Anchor20100Pt(22.04f, 4.85f, 0f);
        PlaceGrounded(solidBatches, KlamathToxicCavesCatalog.CollapseDebris01Asset, collapsePos,
            targetW: 4.85f, yaw: -0.55f, sinkY: 0.12f, scaleYMult: 0.92f, solidBlocker: true, blockerShrink: 0.25f);
        PlaceGrounded(solidBatches, KlamathToxicCavesCatalog.CaveMoundRocks02Asset, collapsePos + new Vector3(-1.30f, 0f, -1.00f),
            targetW: 3.15f, yaw: 1.25f, sinkY: 0.22f, scaleYMult: 0.92f, solidBlocker: true, blockerShrink: 0.20f);
        PlaceGrounded(solidBatches, KlamathToxicCavesCatalog.FloorRockSlab02Asset, collapsePos + new Vector3(-1.80f, 0f, 1.35f),
            targetW: 2.80f, yaw: 2.35f, sinkY: 0.18f, scaleYMult: 0.76f, solidBlocker: true, blockerShrink: 0.20f);

        // 9. Bioluminescent FO4 cave fungus tucked naturally along damp wall footings near the goo pools
        if (LoadArroyoAsset(KlamathToxicCavesCatalog.GlowingFungusAsset) is { } fungusAsset)
        {
            int[] fungusHexes = { 18105, 19713, 19895, 20080 };
            foreach (int fh in fungusHexes)
            {
                float fyaw = HashFloat(fh, 79) * Mathf.Tau;
                Transform3D ftf = GroundedTransform(fungusAsset, TilePt(fh, 0f) + new Vector3(0f, 0f, 0.30f), 0.44f, fyaw, sinkY: 0.02f);
                AddBatch(solidBatches, KlamathToxicCavesCatalog.GlowingFungusAsset, ftf);
            }
        }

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

        // Emit batches cleanly!
        EmitKlamathMultiMeshBatches(parent, shoringPanelBatches, applyWallCutout: true, castShadow: true,
            materialOverride: WeatheredTimberMat(KlamathToxicCavesCatalog.TimberShoringAsset, new Color(0.42f, 0.34f, 0.27f)));
        EmitKlamathMultiMeshBatches(parent, shoringPostBatches, applyWallCutout: true, castShadow: true,
            materialOverride: WeatheredTimberMat(KlamathToxicCavesCatalog.TimberPostAsset, new Color(0.35f, 0.28f, 0.21f)));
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
            if (!isElevatorDoor && !isBunkerDoor && part.Material is BaseMaterial3D baseMat)
            {
                // Weather wdoor3.frm into dark rustic industrial wood matching MINEDOR corrugated bulkhead (gecko_e0_alcove_walls.png)
                var weathered = _worldResources.Own((BaseMaterial3D)baseMat.Duplicate());
                weathered.AlbedoColor = new Color(0.52f, 0.42f, 0.34f);
                weathered.Roughness = MathF.Max(weathered.Roughness, 0.88f);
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
                    ArroyoAsset? collarAsset = LoadArroyoAsset(KlamathToxicCavesCatalog.LadderPitCollarAsset);
                    if (collarAsset != null)
                    {
                        Transform3D collarTf = GroundedTransform(collarAsset, wp, 2.08f, 0.35f, sinkY: 0.08f, scaleYMult: 0.90f);
                        AddBatch(batchesShadow, KlamathToxicCavesCatalog.LadderPitCollarAsset, collarTf);
                        RegisterKlamath3DPickForAsset(propsNode, obj, "scenery", collarAsset, collarTf, pickShapeCache);
                    }
                    else
                    {
                        _toxicMissingCount++;
                    }

                    // Real FO4 metal ladder descending cleanly down inside the open concrete shaft (top rails rise ~0.50m above collar!)
                    ArroyoAsset? ladderAsset = LoadArroyoAsset(KlamathToxicCavesCatalog.MetalLadderAsset);
                    if (ladderAsset != null)
                    {
                        float ladScale = 0.56f / MathF.Max(0.05f, MathF.Max(ladderAsset.Bounds.Size.X, ladderAsset.Bounds.Size.Z));
                        float ladTotalH = ladderAsset.Bounds.Size.Y * ladScale;
                        float ladSink = MathF.Max(0f, ladTotalH - 0.52f);
                        Transform3D ladTf = GroundedTransform(ladderAsset, wp + new Vector3(0.22f, 0f, -0.22f), 0.56f, -Mathf.Pi * 0.25f, sinkY: ladSink, scaleYMult: 1.0f);
                        AddBatch(batchesShadow, KlamathToxicCavesCatalog.MetalLadderAsset, ladTf);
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
                AddBatch(spec.CastShadow ? batchesShadow : batchesNoShadow, spec.AssetPath, tf);

                // Open Radioactive Goo Barrels (barrel7): add glowing green goo liquid inside the open rim!
                if (spec.Category == KlamathToxicPropCategory.RadBarrelGoo)
                {
                    Aabb bWb = TransformAabb(asset.Bounds, tf);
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
                    RegisterPlacedProp(obj, "scenery", asset, tf, yaw, spec.SolidBlocker, spec.BlockerShrink);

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
                ArroyoAsset? lockerAsset = LoadArroyoAsset(rustyLockerPath) ?? LoadArroyoAsset(KlamathToxicCavesCatalog.MilitaryLockerAsset);
                if (lockerAsset == null) { _toxicMissingCount++; continue; }

                // GECKO verified (gecko_e0_alcove_nowalls.png): upright tall rusted metal locker at 23712 against NW/SW alcove wall,
                // louvered front door facing SE (+Z/+X into the alcove)!
                Vector3 pos = Point(obj.Position, 0f) + new Vector3(0.18f, 0f, 0.22f);
                float yaw = 0.22f; // Kla_Tox_MilitaryLocker front louvers face +Z -> slightly angled SE into alcove
                float wMax = MathF.Max(0.05f, MathF.Max(lockerAsset.Bounds.Size.X, lockerAsset.Bounds.Size.Z));
                float scaleY = Math.Clamp(1.88f / MathF.Max(0.05f, lockerAsset.Bounds.Size.Y * (0.76f / wMax)), 0.70f, 1.45f);
                Transform3D tf = GroundedTransform(lockerAsset, pos, 0.76f, yaw, sinkY: 0.01f, scaleYMult: scaleY);
                AddBatch(batchesShadow, ResourceLoader.Exists(rustyLockerPath) ? rustyLockerPath : KlamathToxicCavesCatalog.MilitaryLockerAsset, tf);
                RegisterPlacedProp(obj, "item", lockerAsset, tf, yaw, solidBlocker: true, shrink: 0.12f);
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
                gooMulti.SetInstanceTransform(i, new Transform3D(Basis.Identity, gooPositions[i]));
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
    // Elevations 1 & 2 (kept functional until their dedicated sculpted rebuild passes)
    // -------------------------------------------------------------------------------------------------------------

    private Node3D? InstantiateToxicModLayer(string assetPath, string name, Transform3D levelTf, bool applyCutout, bool castShadows)
    {
        if (!ResourceLoader.Exists(assetPath))
        {
            _toxicMissingCount++;
            GD.PushWarning($"Toxic Caves mod layer missing: {assetPath}");
            return null;
        }
        PackedScene? packed = ResourceLoader.Load<PackedScene>(assetPath);
        if (packed == null)
        {
            _toxicMissingCount++;
            return null;
        }
        var instance = packed.Instantiate<Node3D>();
        instance.Name = name;
        instance.Transform = levelTf;

        void ConfigureMeshes(Node n)
        {
            if (n is MeshInstance3D mi)
            {
                mi.CastShadow = castShadows
                    ? GeometryInstance3D.ShadowCastingSetting.On
                    : GeometryInstance3D.ShadowCastingSetting.Off;
            }
            foreach (Node ch in n.GetChildren())
                ConfigureMeshes(ch);
        }
        ConfigureMeshes(instance);

        if (applyCutout)
            ApplyWallCutoutToNode(instance);
        return instance;
    }

    private void BuildKlamathToxicLegacyModElevation(Func<PreviewObject, string> sceneryArt, Func<PreviewObject, string> itemArt)
    {
        if (_layout == null) return;
        Transform3D levelTf = GetToxicModLevelTransform(_elevation, _layout.Origin);

        _klamathToxicRoot = new Node3D { Name = $"KlamathToxicCavesMod_E{_elevation}" };
        _world.AddChild(_klamathToxicRoot);

        _klamathToxicFloorNode = new Node3D { Name = $"KlamathToxicModFloor_E{_elevation}" };
        _klamathToxicRoot.AddChild(_klamathToxicFloorNode);
        if (InstantiateToxicModLayer(KlamathToxicCavesCatalog.ModCellFloorAsset(_elevation), "ModFloorMesh", levelTf, applyCutout: false, castShadows: true) is { } floorInst)
            _klamathToxicFloorNode.AddChild(floorInst);

        var skirtMesh = _worldResources.Own(new PlaneMesh { Size = new Vector2(300f, 300f) });
        var skirtMat = _worldResources.Own(new StandardMaterial3D { AlbedoColor = new Color("100f0e"), Roughness = 0.98f, Metallic = 0f });
        _klamathToxicFloorNode.AddChild(new MeshInstance3D
        {
            Name = "KlamathToxicOuterSkirt",
            Mesh = skirtMesh,
            MaterialOverride = skirtMat,
            Position = new Vector3(levelTf.Origin.X, -0.55f, levelTf.Origin.Z),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });

        if (InstantiateToxicModLayer(KlamathToxicCavesCatalog.ModCellWallsAsset(_elevation), $"KlamathToxicModWalls_E{_elevation}", levelTf, applyCutout: true, castShadows: true) is { } wallsInst)
        {
            _klamathToxicWallsNode = wallsInst;
            _klamathToxicRoot.AddChild(wallsInst);
        }

        if (InstantiateToxicModLayer(KlamathToxicCavesCatalog.ModCellPropsAsset(_elevation), $"KlamathToxicModProps_E{_elevation}", levelTf, applyCutout: false, castShadows: true) is { } propsInst)
        {
            _klamathToxicPropsNode = propsInst;
            _klamathToxicRoot.AddChild(propsInst);
        }

        var pickShapeCache = new Dictionary<Mesh, Shape3D>();
        BuildKlamathToxicLegacyModDoors(_klamathToxicRoot, levelTf, sceneryArt, pickShapeCache);

        _klamathToxicFxNode = new Node3D { Name = $"KlamathToxicFxAndPicks_E{_elevation}" };
        _klamathToxicRoot.AddChild(_klamathToxicFxNode);
        BuildKlamathToxicLegacyEffectsAndPicking(_klamathToxicFxNode, sceneryArt, itemArt);

        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind == PreviewKind.Wall && _bodies.TryGetValue(obj.Source.Key, out StaticBody3D? wBody))
                SuppressAllKlamathBodyVisuals(wBody);
        }

        RegisterKlamath3DFootprintBlockers(PrologueWorldMap.ToxicCaves, new List<(Aabb, float)>());
        GD.Print($"KLAMATH_TOXIC_3D_OK: mode=FO4_MOD_CELL, elev={_elevation}, doors={_klamathDoors.Count}, goo={_toxicGooCount}, picks={_toxicPropCount}, missing={_toxicMissingCount}.");
    }

    private void BuildKlamathToxicLegacyModDoors(
        Node3D root,
        Transform3D levelTf,
        Func<PreviewObject, string> sceneryArt,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null) return;
        var doorsNode = new Node3D { Name = "KlamathToxicDoors" };
        _klamathDoorsNode = doorsNode;
        root.AddChild(doorsNode);

        var modDoorList = (_elevation == 1 ? ToxicModDoorsE1 : ToxicModDoorsE2)
            .Select(d => (WorldPos: levelTf * d.LocalPos, d.Axis, d.Width, d.Height)).ToList();
        var usedModDoors = new HashSet<int>();

        foreach (PreviewObject doorObj in _layout.Objects)
        {
            if (doorObj.Kind != PreviewKind.Door) continue;
            string art = sceneryArt(doorObj);
            string stem = KlamathCanyonCatalog.NormalizeStem(art);
            string doorPath = KlamathToxicCavesCatalog.DoorAsset(art);
            ArroyoAsset? asset = LoadArroyoAsset(doorPath);
            if (asset == null) { _toxicMissingCount++; continue; }

            bool isElevatorDoor = stem == "velev08";
            bool isBunkerDoor = stem is "brndor01" or "brndor02";
            WallAxis axis = (_elevation == 2 && isElevatorDoor) ? WallAxis.Z : (stem == "brndor01" ? WallAxis.Z : WallAxis.X);
            double width = isElevatorDoor ? 1.88 : (isBunkerDoor ? 1.56 : 1.32);
            double height = isElevatorDoor ? 2.38 : (isBunkerDoor ? 2.32 : 2.24);
            GroundPoint center = doorObj.Position;

            int bestIdx = -1;
            double bestDist = 10.5;
            for (int i = 0; i < modDoorList.Count; i++)
            {
                if (usedModDoors.Contains(i)) continue;
                var md = modDoorList[i];
                if (md.Axis != axis) continue;
                double d = Math.Sqrt(Math.Pow(md.WorldPos.X - center.X, 2) + Math.Pow(md.WorldPos.Z - center.Z, 2));
                if (d < bestDist) { bestDist = d; bestIdx = i; }
            }
            if (bestIdx >= 0)
            {
                usedModDoors.Add(bestIdx);
                var md = modDoorList[bestIdx];
                center = new GroundPoint(md.WorldPos.X, md.WorldPos.Z);
                width = md.Width;
                height = md.Height;
            }

            EmitKlamathToxicDoorInstance(doorsNode, doorObj, asset, axis, center, width, height, isElevatorDoor, isBunkerDoor, pickShapeCache);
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

    private void BuildKlamathToxicLegacyEffectsAndPicking(
        Node3D parent,
        Func<PreviewObject, string> sceneryArt,
        Func<PreviewObject, string> itemArt)
    {
        if (_layout == null) return;

        _klamathToxicGooShader ??= _resources.Own(new Shader { Code = KlamathToxicGooRiverShaderCode });
        _klamathToxicSteamShader ??= _resources.Own(new Shader { Code = KlamathToxicSteamShaderCode });

        var gooMat = _worldResources.Own(new ShaderMaterial { Shader = _klamathToxicGooShader });
        var gooPlane = _worldResources.Own(new PlaneMesh { Size = new Vector2(1.66f, 1.66f) });
        var steamMat = _worldResources.Own(new ShaderMaterial { Shader = _klamathToxicSteamShader });
        var steamQuad = _worldResources.Own(new QuadMesh { Size = new Vector2(1.05f, 1.85f) });

        var gooPositions = new List<Vector3>();
        var gooLightClusters = new List<Vector3>();

        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind == PreviewKind.Scenery)
            {
                string art = sceneryArt(obj);
                KlamathToxicPropSpec? spec = KlamathToxicCavesCatalog.TryResolveScenery(
                    art, obj.Source.Header.Pid, obj.Source.Header.Tile, obj.Source.Offset, _elevation);

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                    SuppressAllKlamathBodyVisuals(body);

                if (spec == null || spec.Category == KlamathToxicPropCategory.SuppressOnly)
                    continue;

                if (spec.Category == KlamathToxicPropCategory.LightSourceOnly)
                {
                    bool isBunker = _elevation == 2 || (_elevation == 1 && obj.Source.Header.Tile % 200 <= 58);
                    var light = new OmniLight3D
                    {
                        Name = $"ToxicLight_{obj.Source.Offset}",
                        Position = Point(obj.Position, 2.55f),
                        LightColor = isBunker ? new Color("e2ece4") : new Color("dfd4c2"),
                        LightEnergy = isBunker ? 0.95f : 0.85f,
                        OmniRange = isBunker ? 11.5f : 10.5f,
                        OmniAttenuation = 1.38f,
                        ShadowEnabled = false,
                        DistanceFadeEnabled = false
                    };
                    parent.AddChild(light);
                    _klamathLights.Add(light);
                    _toxicPropCount++;
                    continue;
                }

                if (spec.Category == KlamathToxicPropCategory.RadioactiveGoo)
                {
                    float yLift = 0.045f + (obj.Source.Offset % 7) * 0.0005f;
                    Vector3 wp = Point(obj.Position, yLift);
                    gooPositions.Add(wp);
                    _toxicGooCount++;

                    if (!gooLightClusters.Any(c => c.DistanceSquaredTo(wp) < 3.8f * 3.8f))
                    {
                        gooLightClusters.Add(wp);
                        var gooLight = new OmniLight3D
                        {
                            Name = $"ToxicGooGlow_{obj.Source.Offset}",
                            Position = wp + new Vector3(0f, 0.65f, 0f),
                            LightColor = new Color("4eff38"),
                            LightEnergy = 0.82f,
                            OmniRange = 5.6f,
                            OmniAttenuation = 1.55f,
                            ShadowEnabled = false,
                            DistanceFadeEnabled = false
                        };
                        parent.AddChild(gooLight);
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
                    Vector3 wp = Point(obj.Position, 0.96f);
                    var steamRoot = new Node3D { Name = $"ToxicSteam_{obj.Source.Offset}", Position = wp };
                    steamRoot.AddChild(new MeshInstance3D { Mesh = steamQuad, MaterialOverride = steamMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
                    steamRoot.AddChild(new MeshInstance3D { Mesh = steamQuad, MaterialOverride = steamMat, Rotation = new Vector3(0f, Mathf.Pi * 0.5f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
                    parent.AddChild(steamRoot);
                    _toxicPropCount++;
                    continue;
                }

                if (spec.Category == KlamathToxicPropCategory.WallTorch)
                {
                    Vector3 wp = Point(obj.Position, 1.55f);
                    var holder = new Node3D { Name = $"ToxicWallTorch_{obj.Source.Offset}", Position = wp };
                    parent.AddChild(holder);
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
                        Position = flameWorld + new Vector3(0f, 0.15f, 0.25f),
                        LightColor = new Color("ff9e4a"),
                        LightEnergy = 1.65f,
                        OmniRange = 8.4f,
                        OmniAttenuation = 1.40f,
                        ShadowEnabled = false,
                        DistanceFadeEnabled = false
                    };
                    parent.AddChild(torchLight);
                    _klamathLights.Add(torchLight);
                    RegisterTempleFlickerLight(torchLight, TempleFireKind.Torch, obj.Source.Offset);
                    RegisterToxicPickBox(parent, obj, "scenery", wp + new Vector3(0f, 0.25f, 0f), new Vector3(0.55f, 1.05f, 0.55f));
                    _toxicPropCount++;
                    continue;
                }

                if (spec.Category == KlamathToxicPropCategory.SewerBrickPatch)
                    continue;

                float pickW = Math.Clamp(spec.TargetWidth, 0.65f, 2.20f);
                float pickH = Math.Clamp(spec.TargetHeight > 0.1f ? spec.TargetHeight : 0.90f, 0.45f, 2.30f);
                Vector3 pickCenter = Point(obj.Position, spec.MountHeightY + pickH * 0.5f);
                RegisterToxicPickBox(parent, obj, "scenery", pickCenter, new Vector3(pickW, pickH, pickW), spec.YawRadians);
                _toxicPropCount++;

                if (spec.Category == KlamathToxicPropCategory.PowerGenerator)
                {
                    var genLight = new OmniLight3D
                    {
                        Name = $"PowerGeneratorGlow_{obj.Source.Offset}",
                        Position = Point(obj.Position, 2.05f),
                        LightColor = new Color("74c8ff"),
                        LightEnergy = 1.25f,
                        OmniRange = 8.2f,
                        OmniAttenuation = 1.40f,
                        ShadowEnabled = false,
                        DistanceFadeEnabled = false
                    };
                    parent.AddChild(genLight);
                    _klamathLights.Add(genLight);
                    RegisterTempleFlickerLight(genLight, TempleFireKind.Brazier, obj.Source.Offset);
                }
            }
            else if (obj.Kind == PreviewKind.Item)
            {
                int pid = obj.Source.Header.Pid;
                string stem = KlamathCanyonCatalog.NormalizeStem(itemArt(obj));
                bool isContainerProp = pid is KlamathToxicCavesCatalog.Locker5Pid or KlamathToxicCavesCatalog.Locker6Pid
                    or KlamathToxicCavesCatalog.WallLockerPid or KlamathToxicCavesCatalog.Desk2Pid or KlamathToxicCavesCatalog.Desk4Pid
                    || stem is "locker5" or "locker6" or "walllkr4" or "dskglow2" or "dskglow4";
                if (!isContainerProp) continue;

                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                {
                    SuppressAllKlamathBodyVisuals(body);
                    body.SetMeta("prop_model", true);
                }

                bool isWallLocker = pid == KlamathToxicCavesCatalog.WallLockerPid || stem == "walllkr4";
                bool isDesk = pid is KlamathToxicCavesCatalog.Desk2Pid or KlamathToxicCavesCatalog.Desk4Pid || stem is "dskglow2" or "dskglow4";
                Vector3 sz = isWallLocker ? new Vector3(0.82f, 1.05f, 0.65f) : (isDesk ? new Vector3(1.55f, 0.85f, 0.90f) : new Vector3(0.80f, 1.85f, 0.72f));
                float cy = isWallLocker ? 1.40f : sz.Y * 0.5f;
                RegisterToxicPickBox(parent, obj, "item", Point(obj.Position, cy), sz);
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
                gooMulti.SetInstanceTransform(i, new Transform3D(Basis.Identity, gooPositions[i]));
            parent.AddChild(new MultiMeshInstance3D
            {
                Name = "ToxicGooRiverBatch",
                Multimesh = gooMulti,
                MaterialOverride = gooMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }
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
                await AssertPick3D("WallLocker (17248)", o => o.Kind == PreviewKind.Item && o.Source.Header.Tile == 17248);
                await AssertPick3D("LadderUp (15148)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == KlamathToxicCavesCatalog.Elev1LadderUpTile && o.Source.Header.Pid == KlamathToxicCavesCatalog.LadderUpPid);
            }
            else if (elev == 2)
            {
                await AssertPick3D("ElevatorDoor E2 (14280)", o => o.Kind == PreviewKind.Door && o.Source.Header.Tile == KlamathToxicCavesCatalog.Elev2ElevatorDoorTile);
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
                    _camera.Size = 18.5f;
                    _focus = TilePt(17452);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e1-01-bunker-vestibule.png"));
                }
                else if (elev == 2)
                {
                    _camera.Size = 18.5f;
                    _focus = TilePt(14880);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e2-01-elevator-sentry.png"));
                }
            }
        }

        Assert(sawSmiley, "Expected Smiley the Trapper on Toxic Caves elevation 1.");
        Assert(sawSentry, "Expected Sentry Bot Mark II on Toxic Caves elevation 2.");
        ChangeElevation(0);
        await Frames(2);

        GD.Print($"KLAMATH_TOXIC_CAVES_TEST_OK: mode=SCULPTED_E0, elevations=3, doors={totalDoors}, goo={totalGoo}, picks={totalProps}, smiley={sawSmiley}, sentry={sawSentry}, missing={totalMissing}.");
    }
}
