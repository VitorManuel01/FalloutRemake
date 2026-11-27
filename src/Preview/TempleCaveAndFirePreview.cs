using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Subterranean Temple of Trials (<c>arcaves.map</c>, Map 3) cave environment, Cameron's cavern
/// architecture (rocky cave walls, 4 round pillars <c>acavcol1</c>, boulders, cave floor),
/// HD Fallout 4 animated flipbook fire FX for torches/braziers/firepits, live firelight flicker,
/// and proximity-attenuated Fallout 4 PCM fire crackling audio. Presentation only.
/// </summary>
public partial class TemplePreview
{
    private const string TempleCaveDir = "res://Assets/TempleOfTrials/Cave/";
    private const string TempleFireDir = "res://Assets/TempleOfTrials/FireFX/";

    private static readonly string[] TempleCaveWallGlbs =
    {
        TempleCaveDir + "TempleCaveWall02.glb",
        TempleCaveDir + "TempleCaveWall03.glb",
        TempleCaveDir + "TempleCaveWallMed01.glb",
        TempleCaveDir + "TempleCaveWallMed02.glb"
    };

    private static readonly string[] TempleCaveRockGlbs =
    {
        TempleCaveDir + "TempleCaveRock01.glb",
        TempleCaveDir + "TempleCaveRock02.glb",
        TempleCaveDir + "TempleCaveRock03.glb"
    };

    private const string TempleCaveFormationGlb = TempleCaveDir + "TempleCaveFormation01.glb";

    private enum TempleFireKind { Torch, Brazier, BlazingBrazier, Firepit, Campfire, FireBarrel }

    private sealed record TempleFlickerLight(
        OmniLight3D Light,
        Vector3 BasePosition,
        float BaseEnergy,
        Color BaseColor,
        float Phase,
        float Amplitude,
        float Speed,
        TempleFireKind Kind);

    // -------------------------------------------------------------------------
    // HD Fallout 4 Flipbook Fire Shader (smooth inter-frame cross-fade + physical blackbody ramp)
    // Uses blend_mix so stacked HD flame tongues retain rich orange-gold fluid detail with zero whiteout!
    // -------------------------------------------------------------------------
    private const string TempleHdFireShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded, fog_disabled;

uniform sampler2D flipbook_tex : filter_linear_mipmap, repeat_disable;
uniform float cols = 16.0;
uniform float rows = 8.0;
uniform float fps = 26.0;
instance uniform float phase_offset = 0.0;
uniform float emission_boost = 1.85;
uniform float core_boost = 1.15;
uniform float alpha_strength = 1.0;
uniform bool billboard_y = true;

vec4 sample_frame(float idx, vec2 uv) {
    float total = cols * rows;
    float fi = mod(floor(idx), total);
    float c = mod(fi, cols);
    float r = floor(fi / cols);
    vec2 cell_uv = (vec2(c, r) + clamp(uv, vec2(0.015), vec2(0.985))) / vec2(cols, rows);
    return texture(flipbook_tex, cell_uv);
}

void vertex() {
    if (billboard_y) {
        vec3 right = normalize(vec3(INV_VIEW_MATRIX[0].x, 0.0, INV_VIEW_MATRIX[0].z));
        vec3 up = vec3(0.0, 1.0, 0.0);
        vec3 fwd = cross(right, up);
        float sx = length(MODEL_MATRIX[0].xyz);
        float sy = length(MODEL_MATRIX[1].xyz);
        float sz = length(MODEL_MATRIX[2].xyz);
        MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
            vec4(right * sx, 0.0),
            vec4(up * sy, 0.0),
            vec4(fwd * sz, 0.0),
            MODEL_MATRIX[3]
        );
    }
}

void fragment() {
    float total = cols * rows;
    float t = TIME * fps + phase_offset * total;
    float f0 = floor(t);
    float f1 = f0 + 1.0;
    float blend = fract(t);

    // Subtle upward thermal wave distortion so flames dance organically even at close zoom
    vec2 uv = UV;
    float sway = sin(TIME * 6.5 + phase_offset * 19.0 + (1.0 - uv.y) * 5.0) * 0.020 * (1.0 - uv.y);
    uv.x = clamp(uv.x + sway, 0.0, 1.0);

    vec4 s0 = sample_frame(f0, uv);
    vec4 s1 = sample_frame(f1, uv);
    vec4 s = mix(s0, s1, blend);

    // FO4 fire flipbooks encode heat/veins in grayscale RGB (outer rim ~0.42 -> bright core ~0.95) & silhouette in alpha
    float luma = dot(s.rgb, vec3(0.299, 0.587, 0.114));
    float mask = s.a;
    // Soft radial/edge fade so zero rectangular card edges ever appear
    float edge_x = smoothstep(0.0, 0.14, uv.x) * smoothstep(1.0, 0.86, uv.x);
    float edge_y = smoothstep(0.0, 0.08, uv.y) * smoothstep(1.0, 0.84, uv.y);
    float density = clamp(mask * edge_x * edge_y, 0.0, 1.0);

    // Normalize FO4 flame luminance contrast so outer tongues glow fiery crimson-orange and inner veins glow golden-hot
    float heat = clamp((luma - 0.34) / 0.58, 0.0, 1.0);
    float core_bias = (1.0 - abs(uv.x - 0.5) * 1.5) * smoothstep(0.12, 0.85, uv.y);
    float temp = clamp(heat * (0.72 + 0.48 * clamp(core_bias, 0.0, 1.0)) * core_boost, 0.0, 1.0);

    // Rich physical blackbody flame color ramp (low blue keeps ACES vibrant orange-gold instead of washing to white!)
    vec3 c_deep = vec3(0.82, 0.09, 0.005);
    vec3 c_mid  = vec3(1.00, 0.34, 0.018);
    vec3 c_gold = vec3(1.00, 0.66, 0.085);
    vec3 c_core = vec3(1.00, 0.90, 0.38);
    vec3 col = mix(c_deep, c_mid, smoothstep(0.05, 0.38, temp));
    col = mix(col, c_gold, smoothstep(0.35, 0.72, temp));
    col = mix(col, c_core, smoothstep(0.70, 0.98, temp));

    float out_alpha = smoothstep(0.06, 0.48, density) * alpha_strength;
    if (out_alpha < 0.015) discard;
    ALBEDO = col * emission_boost * (0.58 + 0.72 * temp);
    ALPHA = clamp(out_alpha, 0.0, 0.96);
}
";

    // Rising subtle smoke wisps above Cameron's central firepit (uses FO4_FireWispAnim.png)
    private const string TempleFireSmokeShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded, fog_disabled;

uniform sampler2D wisp_tex : source_color, filter_linear_mipmap, repeat_disable;
uniform float cols = 8.0;
uniform float rows = 4.0;
uniform float fps = 12.0;
instance uniform float phase_offset = 0.0;
uniform float opacity = 0.24;

vec4 sample_wisp(float idx, vec2 uv) {
    float total = cols * rows;
    float fi = mod(floor(idx), total);
    float c = mod(fi, cols);
    float r = floor(fi / cols);
    return texture(wisp_tex, (vec2(c, r) + clamp(uv, vec2(0.02), vec2(0.98))) / vec2(cols, rows));
}

void vertex() {
    vec3 right = normalize(vec3(INV_VIEW_MATRIX[0].x, 0.0, INV_VIEW_MATRIX[0].z));
    vec3 up = vec3(0.0, 1.0, 0.0);
    vec3 fwd = cross(right, up);
    float sx = length(MODEL_MATRIX[0].xyz);
    float sy = length(MODEL_MATRIX[1].xyz);
    float sz = length(MODEL_MATRIX[2].xyz);
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
        vec4(right * sx, 0.0),
        vec4(up * sy, 0.0),
        vec4(fwd * sz, 0.0),
        MODEL_MATRIX[3]
    );
}

void fragment() {
    float total = cols * rows;
    float t = TIME * fps + phase_offset * total;
    vec4 s = mix(sample_wisp(floor(t), UV), sample_wisp(floor(t) + 1.0, UV), fract(t));
    float fade_x = smoothstep(0.0, 0.25, UV.x) * smoothstep(1.0, 0.75, UV.x);
    float fade_y = smoothstep(0.0, 0.28, UV.y) * smoothstep(1.0, 0.25, UV.y);
    float a = s.a * fade_x * fade_y * opacity;
    if (a < 0.008) discard;
    // Warm lit base smoke fading to dark charcoal soot higher up
    vec3 col = mix(vec3(0.09, 0.075, 0.065), vec3(0.32, 0.16, 0.07), smoothstep(0.45, 0.95, UV.y));
    ALBEDO = col;
    ALPHA = a;
}
";

    // Soft additive fire glow halo (uses FO4_FireGlow.png)
    private const string TempleFireGlowShaderCode = @"
shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded, fog_disabled;

uniform sampler2D glow_tex : source_color, filter_linear_mipmap, repeat_disable;
uniform vec3 tint_color = vec3(1.0, 0.36, 0.05);
instance uniform float intensity = 0.20;
instance uniform float phase_offset = 0.0;

void vertex() {
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
        INV_VIEW_MATRIX[0] * length(MODEL_MATRIX[0].xyz),
        INV_VIEW_MATRIX[1] * length(MODEL_MATRIX[1].xyz),
        INV_VIEW_MATRIX[2] * length(MODEL_MATRIX[2].xyz),
        MODEL_MATRIX[3]
    );
}

void fragment() {
    vec4 g = texture(glow_tex, UV);
    float pulse = 0.88 + 0.12 * sin(TIME * 11.3 + phase_offset * 17.0) * cos(TIME * 6.7 + phase_offset * 9.0);
    float m = g.a * g.r * pulse;
    if (m < 0.005) discard;
    ALBEDO = tint_color * intensity * pulse;
    ALPHA = clamp(m, 0.0, 1.0);
}
";

    // Rising procedural glowing ember sparks (zero CPU particle allocation per frame!)
    private const string TempleFireEmbersShaderCode = @"
shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded, fog_disabled;

instance uniform float phase_offset = 0.0;
instance uniform float spark_count = 7.0;
instance uniform float speed = 0.85;
instance uniform float brightness = 2.8;

float hash11(float p) {
    p = fract(p * 0.1031);
    p *= p + 33.33;
    p *= p + p;
    return fract(p);
}

void vertex() {
    vec3 right = normalize(vec3(INV_VIEW_MATRIX[0].x, 0.0, INV_VIEW_MATRIX[0].z));
    vec3 up = vec3(0.0, 1.0, 0.0);
    vec3 fwd = cross(right, up);
    float sx = length(MODEL_MATRIX[0].xyz);
    float sy = length(MODEL_MATRIX[1].xyz);
    float sz = length(MODEL_MATRIX[2].xyz);
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
        vec4(right * sx, 0.0),
        vec4(up * sy, 0.0),
        vec4(fwd * sz, 0.0),
        MODEL_MATRIX[3]
    );
}

void fragment() {
    // UV.y = 1 at bottom, 0 at top in Godot QuadMesh
    float h = 1.0 - UV.y;
    float glow = 0.0;
    for (float i = 0.0; i < 8.0; i += 1.0) {
        if (i >= spark_count) break;
        float seed = i * 13.71 + phase_offset * 41.3;
        float life = fract(TIME * (speed * (0.75 + 0.5 * hash11(seed))) + hash11(seed + 4.1));
        float sx = 0.5 + (hash11(seed + 1.7) - 0.5) * (0.28 + 0.42 * life)
                 + sin(TIME * 4.2 + seed + life * 6.0) * 0.07 * life;
        float sy = life * 0.92;
        vec2 d = (vec2(UV.x, h) - vec2(sx, sy)) * vec2(1.0, 0.72);
        float dist = length(d);
        float rad = mix(0.022, 0.008, life);
        float s = smoothstep(rad, rad * 0.12, dist) * sin(life * 3.14159);
        glow += s;
    }
    if (glow < 0.02) discard;
    vec3 col = mix(vec3(1.0, 0.36, 0.04), vec3(1.0, 0.88, 0.35), clamp(glow, 0.0, 1.0));
    ALBEDO = col * brightness;
    ALPHA = clamp(glow, 0.0, 1.0);
}
";

    // PBR Subterranean Cave Surround, Playable Cave Floor & Triplanar Sculpted Cavern Cliff Shader
    // Blends FO4 1K CaveSurround (dark striated outer bedrock), FO4 CaveWall01 (triplanar chunky cliff rock),
    // and FO4 CaveFloorRock + CaveFloorMud (Cameron's cave dirt) via vertex colors:
    // R = playable cave floor weight, G = near-room brightness / AO, B = sculpted cliff wall mask.
    private const string TempleCaveTerrainShaderCode = @"
shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform sampler2D surround_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D surround_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D surround_rough  : filter_linear_mipmap, repeat_enable;

uniform sampler2D wall_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D wall_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D wall_rough  : filter_linear_mipmap, repeat_enable;

uniform sampler2D floor_rock_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D floor_rock_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D floor_rock_rough  : filter_linear_mipmap, repeat_enable;

uniform sampler2D floor_mud_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D floor_mud_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D floor_mud_rough  : filter_linear_mipmap, repeat_enable;

varying vec3 v_world_pos;
varying vec3 v_world_norm;
varying vec4 v_weights;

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

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_norm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    v_weights = COLOR;
}

void fragment() {
    vec2 wp = v_world_pos.xz;
    // Diagonal striation rotated slightly so rock grain echoes FO2's cav4009 subterranean bedrock
    vec2 suv = mat2(vec2(0.866, -0.5), vec2(0.5, 0.866)) * (wp * 0.24);
    vec2 fuv1 = wp * 0.28;
    vec2 fuv2 = wp * 0.19 + vec2(13.7, -8.3);

    float macro = vnoise(wp * 0.14) * 0.65 + vnoise(wp * 0.37) * 0.35;
    float micro = vnoise(wp * 1.15);

    // 1) Outer cave surround & upper mountain bedrock plateau (dark striated rough cave rock, FO2 cav4009!)
    vec3 sur_raw = pow(max(texture(surround_albedo, suv).rgb, vec3(0.0001)), vec3(0.68));
    vec3 sur_rock = texture(floor_rock_albedo, suv * 0.82).rgb;
    float strata = vnoise(vec2(suv.x * 5.2, suv.y * 1.10)) * 0.62 + vnoise(vec2(suv.x * 10.5, suv.y * 2.2)) * 0.38;
    vec3 sur_c = mix(sur_raw * 2.15, sur_rock * 1.00, 0.42) * vec3(0.76, 0.72, 0.66);
    sur_c *= (0.62 + 0.66 * strata) * (0.80 + 0.34 * macro);
    vec3 sur_n = normalize(mix(texture(surround_normal, suv).rgb, texture(floor_rock_normal, suv * 0.82).rgb, 0.38));
    float sur_r = clamp(texture(surround_rough, suv).r * 1.04, 0.80, 0.98);
    float near_room = clamp(v_weights.g, 0.0, 1.0);
    sur_c *= mix(0.72, 1.08, near_room);

    // 2) Playable cavern floor (Cameron's chamber & tunnel: natural earthy grey-brown packed cave dirt + pebbles!)
    vec3 fr_c = texture(floor_rock_albedo, fuv1).rgb;
    vec3 fr_n = texture(floor_rock_normal, fuv1).rgb;
    float fr_r = texture(floor_rock_rough, fuv1).r;
    vec3 fm_c = texture(floor_mud_albedo, fuv2).rgb;
    vec3 fm_n = texture(floor_mud_normal, fuv2).rgb;
    float fm_r = texture(floor_mud_rough, fuv2).r;
    float mud_w = smoothstep(0.32, 0.72, macro);
    vec3 flr_c = mix(fr_c, fm_c, mud_w) * vec3(1.38, 1.34, 1.28) * (0.86 + 0.22 * micro);
    vec3 flr_n = normalize(mix(fr_n, fm_n, mud_w));
    float flr_r = clamp(mix(fr_r, fm_r, mud_w), 0.74, 0.96);

    // 3) Triplanar sculpted cavern rock cliff walls (FO4 CaveWall01 + vertical rock rib crevices!)
    float cliff_mask = clamp(v_weights.b, 0.0, 1.0);
    float playable = clamp(v_weights.r, 0.0, 1.0);
    vec3 base_c = mix(sur_c, flr_c, playable);
    vec3 base_n = mix(sur_n, flr_n, playable);
    float base_r = mix(sur_r, flr_r, playable);
    float base_nd = mix(1.45, 1.10, playable);

    if (cliff_mask > 0.005) {
        vec3 bn = pow(max(abs(v_world_norm), vec3(0.001)), vec3(4.0));
        bn /= (bn.x + bn.y + bn.z);
        vec2 uv_x = vec2(v_world_pos.z * 0.34, v_world_pos.y * 0.42);
        vec2 uv_z = vec2(v_world_pos.x * 0.34, v_world_pos.y * 0.42);
        vec2 uv_y = v_world_pos.xz * 0.30;
        vec3 wc = texture(wall_albedo, uv_x).rgb * bn.x
                + texture(wall_albedo, uv_y).rgb * bn.y
                + texture(wall_albedo, uv_z).rgb * bn.z;
        vec3 wn = normalize(texture(wall_normal, uv_x).rgb * bn.x
                          + texture(wall_normal, uv_y).rgb * bn.y
                          + texture(wall_normal, uv_z).rgb * bn.z);
        float wr = texture(wall_rough, uv_x).r * bn.x
                 + texture(wall_rough, uv_y).r * bn.y
                 + texture(wall_rough, uv_z).r * bn.z;

        // Vertical sculpted cavern striations & crevice shading matching Fallout 2's iconic carved cave cliffs!
        float rib = vnoise(vec2((v_world_pos.x * 0.85 - v_world_pos.z * 0.52) * 2.6, v_world_pos.y * 0.48)) * 0.65
                  + vnoise(vec2((v_world_pos.x * 0.52 + v_world_pos.z * 0.85) * 5.2, v_world_pos.y * 0.95)) * 0.35;
        float crevice = smoothstep(0.22, 0.78, rib);
        float foot_ao = 0.68 + 0.32 * smoothstep(0.02, 0.58, v_world_pos.y);
        float crest_fade = smoothstep(2.12, 2.52, v_world_pos.y);
        vec3 cliff_c = wc * vec3(1.48, 1.22, 1.04) * (0.56 + 0.68 * crevice) * foot_ao;
        // Melt upper cliff rim into dark subterranean bedrock near the cavern, matching outer surround seamlessly at the far edge!
        cliff_c = mix(cliff_c, sur_c * mix(1.0, 0.56, near_room), crest_fade);
        vec3 cliff_n = normalize(mix(wn, sur_n, crest_fade * 0.72));
        float cliff_r = clamp(mix(wr, sur_r, crest_fade), 0.78, 0.98);

        float slope = 1.0 - clamp(v_world_norm.y, 0.0, 1.0);
        float wall_w = clamp(max(smoothstep(0.06, 0.30, slope), smoothstep(0.14, 0.55, v_world_pos.y)) * cliff_mask, 0.0, 1.0);
        base_c = mix(base_c, cliff_c, wall_w);
        base_n = normalize(mix(base_n, cliff_n, wall_w));
        base_r = mix(base_r, cliff_r, wall_w);
        base_nd = mix(base_nd, 1.65, wall_w);
    }

    ALBEDO = base_c;
    NORMAL_MAP = base_n;
    NORMAL_MAP_DEPTH = base_nd;
    ROUGHNESS = base_r;
    SPECULAR = mix(0.14, 0.20, playable);
    METALLIC = 0.0;
}
";

    private Shader? _templeHdFireShader;
    private Shader? _templeFireSmokeShader;
    private Shader? _templeFireGlowShader;
    private Shader? _templeFireEmbersShader;
    private Shader? _templeCaveTerrainShader;
    private ShaderMaterial? _templeCaveTerrainMat;
    private ShaderMaterial? _templeFireGlowMat;
    private ShaderMaterial? _templeFireEmbersMat;
    private ShaderMaterial? _templeFireSmokeMat;
    private readonly Dictionary<string, ShaderMaterial> _templeFireMatCache = new();
    private readonly Dictionary<(int W, int H), QuadMesh> _templeFireQuadCache = new();
    private readonly Dictionary<(ulong MatId, int EnergyKey), StandardMaterial3D> _templeCoalMatCache = new();

    private Texture2D? _fo4FireTorchTex;
    private Texture2D? _fo4FireLoopTex;
    private Texture2D? _fo4FireWispTex;
    private Texture2D? _fo4FireGlowTex;

    private Node3D? _templeCaveRoot;
    private Node3D? _templeCaveFloorNode;
    private Node3D? _templeCaveSurroundNode;
    private readonly List<TempleFlickerLight> _templeFlickerLights = new();
    private readonly List<Vector3> _templeSmallFirePositions = new();
    private readonly List<Vector3> _templeLargeFirePositions = new();
    private float _templeFireTime;

    private AudioStreamPlayer? _fireSmallLoopPlayer;
    private AudioStreamPlayer? _fireMediumLoopPlayer;
    private AudioStreamWav? _fireSmallLoopWav;
    private AudioStreamWav? _fireMediumLoopWav;

    private bool IsTempleMap => _map != null && _map.Prefix.Header.MapIndex == 3;

    private bool IsTempleCaveSurroundFloor(PreviewFloor floor)
    {
        string art = ArtName("art/tiles/tiles.lst", (int)(floor.Raw & 0xFFF));
        return art.Equals("cav4009.frm", StringComparison.OrdinalIgnoreCase)
            || art.Equals("cav4010.frm", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsTemplePlayableCaveFloor(PreviewFloor floor)
    {
        string art = ArtName("art/tiles/tiles.lst", (int)(floor.Raw & 0xFFF));
        return art.StartsWith("cav", StringComparison.OrdinalIgnoreCase) && !IsTempleCaveSurroundFloor(floor);
    }

    private void ClearTempleCaveAndFireState()
    {
        _templeFlickerLights.Clear();
        _templeSmallFirePositions.Clear();
        _templeLargeFirePositions.Clear();
        _templeCaveRoot = null;
        _templeCaveFloorNode = null;
        _templeCaveSurroundNode = null;
        StopFireLoopAudio();
    }

    private void EnsureTempleFireResources()
    {
        _templeHdFireShader ??= _resources.Own(new Shader { Code = TempleHdFireShaderCode });
        _templeFireSmokeShader ??= _resources.Own(new Shader { Code = TempleFireSmokeShaderCode });
        _templeFireGlowShader ??= _resources.Own(new Shader { Code = TempleFireGlowShaderCode });
        _templeFireEmbersShader ??= _resources.Own(new Shader { Code = TempleFireEmbersShaderCode });
        _fo4FireTorchTex ??= LoadOptionalTexture(TempleFireDir + "FO4_FireTorchAnim.png");
        _fo4FireLoopTex ??= LoadOptionalTexture(TempleFireDir + "FO4_FireLoopAnim.png");
        _fo4FireWispTex ??= LoadOptionalTexture(TempleFireDir + "FO4_FireWispAnim.png");
        _fo4FireGlowTex ??= LoadOptionalTexture(TempleFireDir + "FO4_FireGlow.png");
    }

    private Texture2D? LoadOptionalTexture(string path) =>
        ResourceLoader.Exists(path) ? _resources.Own(ResourceLoader.Load<Texture2D>(path)) : null;

    private static uint TempleHash(int a, int b)
    {
        uint h = (uint)a * 73856093u ^ (uint)b * 19349663u ^ 0x9E3779B9u;
        h ^= h >> 16; h *= 0x85EBCA6Bu; h ^= h >> 13; h *= 0xC2B2AE35u; h ^= h >> 16;
        return h;
    }

    private static float TempleHash01(int a, int b) => (TempleHash(a, b) & 0xFFFFu) / 65535f;

    /// <summary>
    /// Attaches authentic Fallout 4 HD animated flipbook fire, soft glow halo, rising sparks,
    /// and (for roaring firepits) curling smoke wisps directly to a torch, brazier, or firepit socket.
    /// </summary>
    private void AttachTempleHdFire(Node3D parent, Vector3 localPos, Vector3 worldPos, TempleFireKind kind, int seed, ResourceScope resources, float invParentScale = 1f)
    {
        EnsureTempleFireResources();
        float phase = TempleHash01(seed, (int)kind + 7);

        var fxRoot = new Node3D { Name = $"HdFireFx_{kind}_{seed}", Position = localPos, Scale = Vector3.One * invParentScale };
        parent.AddChild(fxRoot);

        // Register spatial fire audio anchor (real Fallout 4 PCM fire crackling loops!)
        if (kind is TempleFireKind.Firepit or TempleFireKind.Campfire or TempleFireKind.BlazingBrazier)
            _templeLargeFirePositions.Add(worldPos);
        else
            _templeSmallFirePositions.Add(worldPos);

        Texture2D? torchTex = _fo4FireTorchTex;
        Texture2D? loopTex = _fo4FireLoopTex ?? torchTex;

        QuadMesh GetSharedQuad(Vector2 size)
        {
            var key = ((int)MathF.Round(size.X * 1000f), (int)MathF.Round(size.Y * 1000f));
            if (!_templeFireQuadCache.TryGetValue(key, out QuadMesh? q))
            {
                q = _resources.Own(new QuadMesh { Size = size });
                _templeFireQuadCache[key] = q;
            }
            return q;
        }

        void AddFlameCard(string name, Texture2D? tex, float cols, float rows, float fps, Vector2 size, Vector3 offset,
            float rotY, float boost, float coreBoost, float alphaStr, bool billboardY, float phaseShift)
        {
            if (tex == null) return;
            string matKey = $"{tex.GetInstanceId()}_{(int)cols}_{(int)rows}_{(int)fps}_{(int)(boost * 100)}_{(int)(coreBoost * 100)}_{(int)(alphaStr * 100)}_{(billboardY ? 1 : 0)}";
            if (!_templeFireMatCache.TryGetValue(matKey, out ShaderMaterial? mat))
            {
                mat = _resources.Own(new ShaderMaterial { Shader = _templeHdFireShader! });
                mat.SetShaderParameter("flipbook_tex", tex);
                mat.SetShaderParameter("cols", cols);
                mat.SetShaderParameter("rows", rows);
                mat.SetShaderParameter("fps", fps);
                mat.SetShaderParameter("emission_boost", boost);
                mat.SetShaderParameter("core_boost", coreBoost);
                mat.SetShaderParameter("alpha_strength", alphaStr);
                mat.SetShaderParameter("billboard_y", billboardY);
                _templeFireMatCache[matKey] = mat;
            }
            var mi = new MeshInstance3D
            {
                Name = name,
                Mesh = GetSharedQuad(size),
                MaterialOverride = mat,
                Position = offset + new Vector3(0f, size.Y * 0.44f, 0f),
                Rotation = new Vector3(0f, rotY, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            mi.SetInstanceShaderParameter("phase_offset", (phase + phaseShift) % 1.0f);
            fxRoot.AddChild(mi);
        }

        void AddGlow(float radius, Vector3 offset, float intensity)
        {
            if (_fo4FireGlowTex == null) return;
            if (_templeFireGlowMat == null)
            {
                _templeFireGlowMat = _resources.Own(new ShaderMaterial { Shader = _templeFireGlowShader! });
                _templeFireGlowMat.SetShaderParameter("glow_tex", _fo4FireGlowTex);
                _templeFireGlowMat.SetShaderParameter("tint_color", new Vector3(1.0f, 0.36f, 0.05f));
            }
            var mi = new MeshInstance3D
            {
                Name = "FireGlowHalo",
                Mesh = GetSharedQuad(new Vector2(radius, radius)),
                MaterialOverride = _templeFireGlowMat,
                Position = offset,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            mi.SetInstanceShaderParameter("intensity", intensity);
            mi.SetInstanceShaderParameter("phase_offset", phase);
            fxRoot.AddChild(mi);
        }

        void AddEmbers(Vector2 size, Vector3 offset, float count, float speed, float brightness)
        {
            _templeFireEmbersMat ??= _resources.Own(new ShaderMaterial { Shader = _templeFireEmbersShader! });
            var mi = new MeshInstance3D
            {
                Name = "FireEmbers",
                Mesh = GetSharedQuad(size),
                MaterialOverride = _templeFireEmbersMat,
                Position = offset + new Vector3(0f, size.Y * 0.5f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            mi.SetInstanceShaderParameter("phase_offset", phase);
            mi.SetInstanceShaderParameter("spark_count", count);
            mi.SetInstanceShaderParameter("speed", speed);
            mi.SetInstanceShaderParameter("brightness", brightness);
            fxRoot.AddChild(mi);
        }

        switch (kind)
        {
            case TempleFireKind.Torch:
                AddFlameCard("TorchFlameMain", torchTex, 16f, 8f, 26f, new Vector2(0.50f, 0.78f), new Vector3(0f, -0.04f, 0f), 0f, 1.95f, 1.15f, 1.0f, true, 0f);
                AddFlameCard("TorchFlameCore", torchTex, 16f, 8f, 30f, new Vector2(0.34f, 0.56f), new Vector3(0f, -0.02f, 0f), 0f, 1.75f, 1.28f, 0.82f, true, 0.43f);
                AddGlow(0.72f, new Vector3(0f, 0.24f, 0f), 0.16f);
                AddEmbers(new Vector2(0.48f, 0.78f), new Vector3(0f, 0.08f, 0f), 4f, 0.92f, 2.2f);
                break;

            case TempleFireKind.Brazier:
                // Standing pedestal braziers (brazr001.frm — scorpion room, entry hall, antechamber)
                AddFlameCard("BrazierBed", loopTex, 8f, 4f, 18f, new Vector2(0.52f, 0.36f), new Vector3(0f, -0.04f, 0f), 0f, 1.35f, 0.95f, 0.72f, true, 0f);
                AddFlameCard("BrazierFlameMain", torchTex, 16f, 8f, 25f, new Vector2(0.58f, 0.76f), new Vector3(0f, -0.04f, 0f), 0f, 1.85f, 1.16f, 0.98f, true, 0.18f);
                AddFlameCard("BrazierFlameTongue", torchTex, 16f, 8f, 29f, new Vector2(0.42f, 0.62f), new Vector3(0.06f, -0.02f, -0.04f), 0f, 1.70f, 1.24f, 0.85f, true, 0.61f);
                AddGlow(0.95f, new Vector3(0f, 0.22f, 0f), 0.18f);
                AddEmbers(new Vector2(0.68f, 0.95f), new Vector3(0f, 0.08f, 0f), 5f, 0.85f, 2.4f);
                break;

            case TempleFireKind.BlazingBrazier:
                // Tall roaring exit braziers flanking Cameron's Vault door (brazr002.frm, User Image 1!)
                AddFlameCard("BlazingBed", loopTex, 8f, 4f, 20f, new Vector2(0.66f, 0.48f), new Vector3(0f, -0.04f, 0f), 0f, 1.45f, 1.00f, 0.75f, true, 0f);
                AddFlameCard("BlazingTongueA", torchTex, 16f, 8f, 26f, new Vector2(0.76f, 1.22f), new Vector3(0f, -0.04f, 0f), 0f, 2.00f, 1.18f, 1.0f, true, 0.15f);
                AddFlameCard("BlazingTongueB", torchTex, 16f, 8f, 29f, new Vector2(0.58f, 0.98f), new Vector3(-0.08f, -0.02f, 0.05f), 0f, 1.80f, 1.26f, 0.88f, true, 0.49f);
                AddFlameCard("BlazingTongueC", torchTex, 16f, 8f, 24f, new Vector2(0.52f, 0.88f), new Vector3(0.09f, -0.03f, -0.05f), 0f, 1.70f, 1.20f, 0.80f, true, 0.79f);
                AddGlow(1.25f, new Vector3(0f, 0.36f, 0f), 0.21f);
                AddEmbers(new Vector2(0.88f, 1.42f), new Vector3(0f, 0.14f, 0f), 7f, 0.95f, 2.6f);
                break;

            case TempleFireKind.Campfire:
                // Outdoor stone-ring campfire (Klamath woodfire & Arroyo Village campfires — real FO4 HD flames + smoke + audio!)
                AddFlameCard("CampEmberBed", loopTex, 8f, 4f, 18f, new Vector2(0.68f, 0.42f), new Vector3(0f, -0.04f, 0f), 0f, 1.48f, 0.98f, 0.78f, true, 0f);
                AddFlameCard("CampTongueMain", torchTex, 16f, 8f, 25f, new Vector2(0.72f, 0.96f), new Vector3(0f, -0.05f, 0f), 0f, 1.98f, 1.18f, 1.0f, true, 0.14f);
                AddFlameCard("CampTongueL", torchTex, 16f, 8f, 28f, new Vector2(0.50f, 0.74f), new Vector3(-0.14f, -0.04f, -0.06f), 0f, 1.78f, 1.22f, 0.88f, true, 0.47f);
                AddFlameCard("CampTongueR", torchTex, 16f, 8f, 24f, new Vector2(0.48f, 0.70f), new Vector3(0.15f, -0.04f, 0.05f), 0f, 1.72f, 1.18f, 0.84f, true, 0.76f);
                AddGlow(1.18f, new Vector3(0f, 0.28f, 0f), 0.19f);
                AddEmbers(new Vector2(0.95f, 1.35f), new Vector3(0f, 0.12f, 0f), 6f, 0.84f, 2.5f);
                if (_fo4FireWispTex != null)
                {
                    if (_templeFireSmokeMat == null)
                    {
                        _templeFireSmokeMat = _resources.Own(new ShaderMaterial { Shader = _templeFireSmokeShader! });
                        _templeFireSmokeMat.SetShaderParameter("wisp_tex", _fo4FireWispTex);
                        _templeFireSmokeMat.SetShaderParameter("cols", 8f);
                        _templeFireSmokeMat.SetShaderParameter("rows", 4f);
                        _templeFireSmokeMat.SetShaderParameter("fps", 11f);
                        _templeFireSmokeMat.SetShaderParameter("opacity", 0.22f);
                    }
                    var smokeMi = new MeshInstance3D
                    {
                        Name = "CampfireSmokeWisps",
                        Mesh = GetSharedQuad(new Vector2(1.05f, 1.50f)),
                        MaterialOverride = _templeFireSmokeMat,
                        Position = new Vector3(0f, 1.02f, 0f),
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                    };
                    smokeMi.SetInstanceShaderParameter("phase_offset", phase);
                    fxRoot.AddChild(smokeMi);
                }
                break;

            case TempleFireKind.FireBarrel:
                // Burning metal oil drum (real FO4 HD flames + embers + subtle smoke + FO4 small fire loop audio!)
                AddFlameCard("BarrelBed", loopTex, 8f, 4f, 19f, new Vector2(0.52f, 0.34f), new Vector3(0f, -0.04f, 0f), 0f, 1.42f, 1.00f, 0.76f, true, 0f);
                AddFlameCard("BarrelTongueA", torchTex, 16f, 8f, 26f, new Vector2(0.58f, 0.84f), new Vector3(0f, -0.04f, 0f), 0f, 1.92f, 1.18f, 0.98f, true, 0.21f);
                AddFlameCard("BarrelTongueB", torchTex, 16f, 8f, 29f, new Vector2(0.42f, 0.64f), new Vector3(0.06f, -0.03f, -0.05f), 0f, 1.75f, 1.24f, 0.84f, true, 0.64f);
                AddGlow(0.92f, new Vector3(0f, 0.24f, 0f), 0.17f);
                AddEmbers(new Vector2(0.68f, 1.05f), new Vector3(0f, 0.10f, 0f), 5f, 0.88f, 2.3f);
                break;

            case TempleFireKind.Firepit:
                // Cameron's roaring central stone hearth firepit (firepit.frm, User Image 1!)
                AddFlameCard("PitEmberBed", loopTex, 8f, 4f, 18f, new Vector2(1.42f, 0.68f), new Vector3(0f, -0.08f, 0f), 0f, 1.42f, 0.95f, 0.78f, true, 0f);
                AddFlameCard("PitTongueCenter", torchTex, 16f, 8f, 25f, new Vector2(1.18f, 1.42f), new Vector3(0f, -0.08f, 0f), 0f, 2.05f, 1.20f, 1.0f, true, 0.11f);
                AddFlameCard("PitTongueW", torchTex, 16f, 8f, 27f, new Vector2(0.92f, 1.16f), new Vector3(-0.34f, -0.08f, -0.18f), 0f, 1.82f, 1.15f, 0.90f, true, 0.36f);
                AddFlameCard("PitTongueE", torchTex, 16f, 8f, 24f, new Vector2(0.94f, 1.14f), new Vector3(0.36f, -0.08f, -0.12f), 0f, 1.82f, 1.15f, 0.90f, true, 0.62f);
                AddFlameCard("PitTongueS", torchTex, 16f, 8f, 28f, new Vector2(0.86f, 1.04f), new Vector3(0.06f, -0.09f, 0.30f), 0f, 1.72f, 1.12f, 0.86f, true, 0.85f);
                AddGlow(2.15f, new Vector3(0f, 0.38f, 0f), 0.22f);
                AddEmbers(new Vector2(1.85f, 2.15f), new Vector3(0f, 0.18f, 0f), 8f, 0.78f, 2.7f);
                if (_fo4FireWispTex != null)
                {
                    if (_templeFireSmokeMat == null)
                    {
                        _templeFireSmokeMat = _resources.Own(new ShaderMaterial { Shader = _templeFireSmokeShader! });
                        _templeFireSmokeMat.SetShaderParameter("wisp_tex", _fo4FireWispTex);
                        _templeFireSmokeMat.SetShaderParameter("cols", 8f);
                        _templeFireSmokeMat.SetShaderParameter("rows", 4f);
                        _templeFireSmokeMat.SetShaderParameter("fps", 11f);
                        _templeFireSmokeMat.SetShaderParameter("opacity", 0.22f);
                    }
                    var smokeMi = new MeshInstance3D
                    {
                        Name = "FirepitSmokeWisps",
                        Mesh = GetSharedQuad(new Vector2(2.1f, 2.6f)),
                        MaterialOverride = _templeFireSmokeMat,
                        Position = new Vector3(0f, 1.65f, 0f),
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                    };
                    smokeMi.SetInstanceShaderParameter("phase_offset", phase);
                    fxRoot.AddChild(smokeMi);
                }
                break;
        }
    }

    /// <summary>
    /// Enhances the coal/ember bed surfaces on lit kit braziers and Cameron's firepit at runtime
    /// so coals glow hot molten amber-orange without modifying any kit .gltf file on disk.
    /// Reuses cached shared materials to keep GPU uniform-set usage minimal.
    /// </summary>
    private void IgniteKitCoalBed(Node3D propModel, float glowEnergy, ResourceScope resources)
    {
        int energyKey = (int)MathF.Round(glowEnergy * 10f);
        foreach (MeshInstance3D mi in propModel.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
        {
            if (mi.Mesh == null) continue;
            for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
            {
                Material? mat = mi.GetActiveMaterial(s);
                string rname = mat?.ResourceName ?? "";
                if (mat is not StandardMaterial3D std) continue;
                bool isCoalOrEmber = rname.Contains("Brasa", StringComparison.OrdinalIgnoreCase)
                    || rname.Contains("Carvao", StringComparison.OrdinalIgnoreCase)
                    || rname.Contains("Ember", StringComparison.OrdinalIgnoreCase)
                    || rname.Contains("Coal", StringComparison.OrdinalIgnoreCase)
                    || rname.Contains("Fogo", StringComparison.OrdinalIgnoreCase)
                    || rname.Contains("Chama", StringComparison.OrdinalIgnoreCase)
                    || (std.EmissionEnabled && std.Emission.R > 0.2f);
                if (!isCoalOrEmber) continue;
                var cacheKey = (std.GetInstanceId(), energyKey);
                if (!_templeCoalMatCache.TryGetValue(cacheKey, out StandardMaterial3D? lit))
                {
                    lit = _resources.Own((StandardMaterial3D)std.Duplicate());
                    lit.EmissionEnabled = true;
                    lit.Emission = new Color(1.0f, 0.34f, 0.04f);
                    lit.EmissionEnergyMultiplier = glowEnergy;
                    _templeCoalMatCache[cacheKey] = lit;
                }
                mi.SetSurfaceOverrideMaterial(s, lit);
            }
        }
    }

    /// <summary>
    /// Builds the subterranean cave surround (all elevations), Cameron's playable cave floor,
    /// sculpted 3D cave rock walls, cave boulders (<c>drock1..8</c>), and 4 round cave pillars
    /// (<c>acavcol1.frm</c> -> <c>Coluna_Caverna_acavcol1.gltf</c>) for <c>arcaves.map</c> (Map 3).
    /// </summary>
    private void BuildTempleCaveEnvironment(ResourceScope resources)
    {
        if (!IsTempleMap || !ArchitectureActive || _layout == null || _architecture == null) return;

        _templeCaveRoot = new Node3D { Name = "TempleCaveEnvironment" };
        _architecture.AddChild(_templeCaveRoot);

        // 1) Stitched subterranean cave surround (cav4009/4010 + seamless outer skirt) + playable cave floor (Cameron cavern)
        BuildTempleCaveTerrainMeshes(resources);

        // 2) Cameron's 4 carved grey round columns (acavcol1.frm is Kind==Wall in arcaves.map!)
        if (PropScene("Coluna_Caverna_acavcol1") is { } colScene)
        {
            float k = (float)TempleArchitecture.KitScale;
            foreach (PreviewObject col in _layout.Objects.Where(o => !o.Hidden && o.Kind == PreviewKind.Wall
                && ArtName("art/walls/walls.lst", o.Source.Header.Fid & 0xFFF).Equals("acavcol1.frm", StringComparison.OrdinalIgnoreCase)))
            {
                var node = colScene.Instantiate<Node3D>();
                node.Name = $"CavernColumn_{col.Source.Header.Tile}";
                node.Transform = new Transform3D(Basis.Identity.Scaled(Vector3.One * k), Point(col.Position, 0f));
                ApplyWallCutoutToNode(node);
                _templeCaveRoot.AddChild(node);
                foreach (MeshInstance3D mi in node.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
                {
                    mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
                    _architectureParts.Add(new(mi, new[] { col.Source.Key }));
                }
            }
        }

        // 3) Sculpted 3D jagged FO4 cave rock walls along Cameron's cavern & corridor (ca* walls on Elev 2)
        //    plus outer subterranean cavern rim outcrops hugging exterior ca053..ca065 walls!
        BuildTempleCaveRockWallsAndBoulders(resources);

        // 4) Hide provisional cylinders on flat cave gravel decals (eggs5/6/7) and smoke01 (replaced by HD smoke)
        foreach (PreviewObject obj in _layout.Objects.Where(o => !o.Hidden && o.Kind == PreviewKind.Scenery))
        {
            string art = ArtName("art/scenery/scenery.lst", obj.Source.Header.Fid & 0xFFF);
            if (art.Equals("smoke01.frm", StringComparison.OrdinalIgnoreCase)
                || art.Equals("eggs5.frm", StringComparison.OrdinalIgnoreCase)
                || art.Equals("eggs6.frm", StringComparison.OrdinalIgnoreCase)
                || art.Equals("eggs7.frm", StringComparison.OrdinalIgnoreCase))
            {
                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                    foreach (MeshInstance3D m in body.GetChildren().OfType<MeshInstance3D>())
                        m.Visible = false;
            }
        }
    }

    private void BuildTempleCaveTerrainMeshes(ResourceScope resources)
    {
        if (_layout == null || _templeCaveRoot == null) return;
        _templeCaveTerrainShader ??= _resources.Own(new Shader { Code = TempleCaveTerrainShaderCode });

        if (_templeCaveTerrainMat == null)
        {
            _templeCaveTerrainMat = _resources.Own(new ShaderMaterial { Shader = _templeCaveTerrainShader });
            void BindTex(string param, string file)
            {
                if (LoadOptionalTexture(TempleCaveDir + file) is { } tex)
                    _templeCaveTerrainMat.SetShaderParameter(param, tex);
            }
            BindTex("surround_albedo", "FO4_CaveSurround_D.png");
            BindTex("surround_normal", "FO4_CaveSurround_N.png");
            BindTex("surround_rough", "FO4_CaveSurround_R.png");
            BindTex("wall_albedo", "FO4_CaveWall01_D.png");
            BindTex("wall_normal", "FO4_CaveWall01_N.png");
            BindTex("wall_rough", "FO4_CaveWall01_R.png");
            BindTex("floor_rock_albedo", "FO4_CaveFloorRock_D.png");
            BindTex("floor_rock_normal", "FO4_CaveFloorRock_N.png");
            BindTex("floor_rock_rough", "FO4_CaveFloorRock_R.png");
            BindTex("floor_mud_albedo", "FO4_CaveFloorMud_D.png");
            BindTex("floor_mud_normal", "FO4_CaveFloorMud_N.png");
            BindTex("floor_mud_rough", "FO4_CaveFloorMud_R.png");
        }
        ShaderMaterial mat = _templeCaveTerrainMat;

        var pitSet = (_pitModel != null ? _pit?.CutSquares : null)?.ToHashSet() ?? new HashSet<int>();
        var templeSquares = new HashSet<int>();
        var playableCaveSquares = new HashSet<int>();
        var surroundSquares = new HashSet<int>();
        var squareCenters = new Dictionary<int, GroundPoint>();

        foreach (PreviewFloor fl in _layout.Floors)
        {
            squareCenters[fl.Square] = fl.Position;
            if (IsTempleFloor(fl) || pitSet.Contains(fl.Square))
                templeSquares.Add(fl.Square);
            else if (IsTemplePlayableCaveFloor(fl))
                playableCaveSquares.Add(fl.Square);
            else if (IsTempleCaveSurroundFloor(fl))
                surroundSquares.Add(fl.Square);
        }

        // Compute distance-to-interior (in floor squares) so cave surround stays low/flat right at walls,
        // rises subtly into textured subterranean rock mass outside rooms, and dims gracefully at the outer rim.
        var interiorSquares = new HashSet<int>(templeSquares);
        interiorSquares.UnionWith(playableCaveSquares);

        var distToInterior = new Dictionary<int, int>();
        var bfs = new Queue<int>();
        foreach (int sq in interiorSquares) { distToInterior[sq] = 0; bfs.Enqueue(sq); }
        while (bfs.Count > 0)
        {
            int cur = bfs.Dequeue();
            int d = distToInterior[cur];
            if (d >= 12) continue;
            int col = cur % 100, row = cur / 100;
            for (int dr = -1; dr <= 1; dr++)
                for (int dc = -1; dc <= 1; dc++)
                {
                    if (dr == 0 && dc == 0) continue;
                    int nr = row + dr, nc = col + dc;
                    if (nr is < 0 or >= 100 || nc is < 0 or >= 100) continue;
                    int nsq = nr * 100 + nc;
                    if (distToInterior.ContainsKey(nsq)) continue;
                    distToInterior[nsq] = d + 1;
                    bfs.Enqueue(nsq);
                }
        }

        // Build stitched grid covering playable cave squares + cave surround squares + outer rim skirt
        GroundPoint origin = _layout.Origin;

        // Determine bounding grid of active map squares so we also add a 14-square outer dark bedrock skirt
        int minCol = 99, maxCol = 0, minRow = 99, maxRow = 0;
        foreach (PreviewFloor fl in _layout.Floors)
        {
            int c = fl.Square % 100, r = fl.Square / 100;
            if (c < minCol) minCol = c; if (c > maxCol) maxCol = c;
            if (r < minRow) minRow = r; if (r > maxRow) maxRow = r;
        }
        int pad = 12;
        int c0 = Math.Max(-pad, minCol - pad), c1 = Math.Min(99 + pad, maxCol + pad);
        int r0 = Math.Max(-pad, minRow - pad), r1 = Math.Min(99 + pad, maxRow + pad);

        // Compute world XZ for any virtual grid vertex (vc, vr) matching FalloutGrid.SquareCenter(sq)
        // Note: SquareCenter(r*100+c) has X decreasing as c increases (westward) and Z increasing as r increases (southward).
        GroundPoint sq00 = FalloutGrid.SquareCenter(0) - origin;
        GroundPoint sq10 = FalloutGrid.SquareCenter(1) - origin;
        GroundPoint sq01 = FalloutGrid.SquareCenter(100) - origin;
        double stepCx = sq10.X - sq00.X; // ~ -1.734
        double stepRz = sq01.Z - sq00.Z; // ~ +2.000
        double baseVx = sq00.X - stepCx * 0.5;
        double baseVz = sq00.Z - stepRz * 0.5;

        ArrayMesh BuildRegionMesh(bool playableOnly)
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);

            Vector3 VertexPos(int vc, int vr, out Color vcol)
            {
                float wx = (float)(baseVx + vc * stepCx);
                float wz = (float)(baseVz + vr * stepRz);
                // Inspect the 4 adjacent squares around vertex (vc, vr)
                int adjPlayable = 0, adjTemple = 0;
                int minDist = 14;
                for (int dr = -1; dr <= 0; dr++)
                    for (int dc = -1; dc <= 0; dc++)
                    {
                        int sc = vc + dc, sr = vr + dr;
                        if (sc is >= 0 and < 100 && sr is >= 0 and < 100)
                        {
                            int sq = sr * 100 + sc;
                            if (playableCaveSquares.Contains(sq)) adjPlayable++;
                            if (templeSquares.Contains(sq)) adjTemple++;
                            if (distToInterior.TryGetValue(sq, out int d) && d < minDist) minDist = d;
                        }
                    }

                float h;
                float playableW;
                float nearRoomW;
                if (playableOnly)
                {
                    // Flat walkable cave dirt floor at Y=0 with ultra-subtle +/-1.5cm organic micro-variation
                    float n = (TempleHash01(vc + 500, vr + 900) - 0.5f) * 0.028f;
                    h = adjTemple > 0 ? -0.008f : n;
                    playableW = 1.0f;
                    nearRoomW = 1.0f;
                }
                else
                {
                    // Outer subterranean cave surround bedrock: sits slightly below Y=0 right next to stone walls
                    // so it NEVER pokes through Temple tiles or the pit, rising gently to textured rugged rock outside!
                    float jitter = (TempleHash01(vc + 300, vr + 700) - 0.5f) * 0.34f
                        + MathF.Sin(wx * 0.27f + wz * 0.19f) * 0.14f;
                    if (adjTemple > 0 || adjPlayable > 0)
                        h = -0.05f;
                    else if (minDist <= 2)
                        h = 0.04f + MathF.Abs(jitter) * 0.32f;
                    else
                        h = 0.14f + jitter * 0.55f;
                    playableW = 0.0f;
                    nearRoomW = Math.Clamp(1.0f - (minDist - 1) / 8.5f, 0.0f, 1.0f);
                }
                vcol = new Color(playableW, nearRoomW, 0f, 1f);
                return new Vector3(wx, h, wz);
            }

            void EmitQuad(int sc, int sr)
            {
                Vector3 p00 = VertexPos(sc, sr, out Color k00);
                Vector3 p10 = VertexPos(sc + 1, sr, out Color k10);
                Vector3 p01 = VertexPos(sc, sr + 1, out Color k01);
                Vector3 p11 = VertexPos(sc + 1, sr + 1, out Color k11);
                Vector2 u00 = new(p00.X * 0.25f, p00.Z * 0.25f);
                Vector2 u10 = new(p10.X * 0.25f, p10.Z * 0.25f);
                Vector2 u01 = new(p01.X * 0.25f, p01.Z * 0.25f);
                Vector2 u11 = new(p11.X * 0.25f, p11.Z * 0.25f);
                // Note: stepCx < 0 and stepRz > 0, so (p00, p01, p11) and (p00, p11, p10) face +Y upward!
                st.SetUV(u00); st.SetColor(k00); st.AddVertex(p00);
                st.SetUV(u01); st.SetColor(k01); st.AddVertex(p01);
                st.SetUV(u11); st.SetColor(k11); st.AddVertex(p11);

                st.SetUV(u00); st.SetColor(k00); st.AddVertex(p00);
                st.SetUV(u11); st.SetColor(k11); st.AddVertex(p11);
                st.SetUV(u10); st.SetColor(k10); st.AddVertex(p10);
            }

            if (playableOnly)
            {
                foreach (int sq in playableCaveSquares)
                    EmitQuad(sq % 100, sq / 100);
            }
            else
            {
                for (int sr = r0; sr <= r1; sr++)
                    for (int sc = c0; sc <= c1; sc++)
                    {
                        bool inBounds = sc is >= 0 and < 100 && sr is >= 0 and < 100;
                        int sq = inBounds ? sr * 100 + sc : -1;
                        if (inBounds && (templeSquares.Contains(sq) || playableCaveSquares.Contains(sq)))
                            continue;
                        EmitQuad(sc, sr);
                    }
            }

            st.GenerateNormals();
            st.GenerateTangents();
            return st.Commit();
        }

        // A) Playable Cave Floor / Sculpted Cameron Cavern (continuous carved rock walls + floor + dark mountain mass!)
        // Only engage the sculpted Cameron cavern on maps that actually have the RPU cavern chamber (e.g. >= 16 playable
        // cave squares around firepit 15127); Vanilla Elevation 2 has a stone Temple room and falls back to flat cave floor tiles.
        bool builtSculptedCameronCavern = _layout.Elevation == 2 && playableCaveSquares.Count >= 16
            && BuildCameronSculptedCavernMesh(resources, mat, playableCaveSquares);
        if (!builtSculptedCameronCavern && playableCaveSquares.Count > 0)
        {
            ArrayMesh floorMesh = resources.Own(BuildRegionMesh(playableOnly: true));
            var floorInst = new MeshInstance3D
            {
                Name = "TemplePlayableCaveFloor",
                Mesh = floorMesh,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            _templeCaveRoot.AddChild(floorInst);
            _templeCaveFloorNode = floorInst;
        }

        // B) Subterranean Cave Surround Bedrock (outside all Temple rooms on Elevations 0, 1, and 2)
        // Skip squares already covered seamlessly by TempleCameronSculptedCavern on RPU Elevation 2.
        ArrayMesh BuildSurroundExcludingCameron()
        {
            if (!builtSculptedCameronCavern) return BuildRegionMesh(playableOnly: false);
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            for (int sr = r0; sr <= r1; sr++)
                for (int sc = c0; sc <= c1; sc++)
                {
                    bool inBounds = sc is >= 0 and < 100 && sr is >= 0 and < 100;
                    int sq = inBounds ? sr * 100 + sc : -1;
                    if (inBounds && (templeSquares.Contains(sq) || playableCaveSquares.Contains(sq)))
                        continue;
                    float cx = (float)(baseVx + (sc + 0.5) * stepCx);
                    float cz = (float)(baseVz + (sr + 0.5) * stepRz);
                    // Exclude the region cleanly owned by the high-res TempleCameronSculptedCavern mesh
                    if (cx >= -43.0f && cx <= 5.0f && cz >= -95.0f && cz <= -45.6f)
                        continue;
                    Vector3 p00 = SurroundVertex(sc, sr, out Color k00);
                    Vector3 p10 = SurroundVertex(sc + 1, sr, out Color k10);
                    Vector3 p01 = SurroundVertex(sc, sr + 1, out Color k01);
                    Vector3 p11 = SurroundVertex(sc + 1, sr + 1, out Color k11);
                    st.SetUV(new Vector2(p00.X * 0.25f, p00.Z * 0.25f)); st.SetColor(k00); st.AddVertex(p00);
                    st.SetUV(new Vector2(p01.X * 0.25f, p01.Z * 0.25f)); st.SetColor(k01); st.AddVertex(p01);
                    st.SetUV(new Vector2(p11.X * 0.25f, p11.Z * 0.25f)); st.SetColor(k11); st.AddVertex(p11);
                    st.SetUV(new Vector2(p00.X * 0.25f, p00.Z * 0.25f)); st.SetColor(k00); st.AddVertex(p00);
                    st.SetUV(new Vector2(p11.X * 0.25f, p11.Z * 0.25f)); st.SetColor(k11); st.AddVertex(p11);
                    st.SetUV(new Vector2(p10.X * 0.25f, p10.Z * 0.25f)); st.SetColor(k10); st.AddVertex(p10);
                }
            st.GenerateNormals();
            st.GenerateTangents();
            return st.Commit();

            Vector3 SurroundVertex(int vc, int vr, out Color vcol)
            {
                float wx = (float)(baseVx + vc * stepCx);
                float wz = (float)(baseVz + vr * stepRz);
                int adjPlayable = 0, adjTemple = 0;
                int minDist = 14;
                for (int dr = -1; dr <= 0; dr++)
                    for (int dc = -1; dc <= 0; dc++)
                    {
                        int sc2 = vc + dc, sr2 = vr + dr;
                        if (sc2 is >= 0 and < 100 && sr2 is >= 0 and < 100)
                        {
                            int sq2 = sr2 * 100 + sc2;
                            if (playableCaveSquares.Contains(sq2)) adjPlayable++;
                            if (templeSquares.Contains(sq2)) adjTemple++;
                            if (distToInterior.TryGetValue(sq2, out int d) && d < minDist) minDist = d;
                        }
                    }
                float jitter = (TempleHash01(vc + 300, vr + 700) - 0.5f) * 0.34f
                    + MathF.Sin(wx * 0.27f + wz * 0.19f) * 0.14f;
                float h = (adjTemple > 0 || adjPlayable > 0) ? -0.05f
                    : minDist <= 2 ? 0.04f + MathF.Abs(jitter) * 0.32f
                    : 0.14f + jitter * 0.55f;
                float nearRoomW = Math.Clamp(1.0f - (minDist - 1) / 8.5f, 0.0f, 1.0f);
                vcol = new Color(0f, nearRoomW, 0f, 1f);
                return new Vector3(wx, h, wz);
            }
        }

        ArrayMesh surroundMesh = resources.Own(BuildSurroundExcludingCameron());
        var surroundInst = new MeshInstance3D
        {
            Name = "TempleCaveSurroundBedrock",
            Mesh = surroundMesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        _templeCaveRoot.AddChild(surroundInst);
        _templeCaveSurroundNode = surroundInst;
    }

    private static float Smoothstep(float edge0, float edge1, float x)
    {
        float span = edge1 - edge0;
        if (MathF.Abs(span) < 1e-5f) return x >= edge1 ? 1f : 0f;
        float t = Math.Clamp((x - edge0) / span, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float ValueNoise2D(float x, float z)
    {
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        float fx = x - ix, fz = z - iz;
        fx = fx * fx * (3f - 2f * fx);
        fz = fz * fz * (3f - 2f * fz);
        float a = TempleHash01(ix + 1024, iz + 2048);
        float b = TempleHash01(ix + 1025, iz + 2048);
        float c = TempleHash01(ix + 1024, iz + 2049);
        float d = TempleHash01(ix + 1025, iz + 2049);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fz);
    }

    /// <summary>
    /// Builds a continuous, high-resolution (0.34 m) SDF-sculpted 3D cavern mesh for Cameron's chamber &amp; corridor
    /// on Elevation 2: flat walkable cavern dirt floor rising seamlessly into continuous ribbed cavern rock cliffs
    /// (2.55–2.72 m tall) that wrap into BOTH ends and behind Cameron's stone Vault door wall and melt into the solid
    /// dark subterranean bedrock plateau, while applying an exact isometric camera-ray cutaway along the SW foreground.
    /// </summary>
    private bool BuildCameronSculptedCavernMesh(ResourceScope resources, ShaderMaterial mat, HashSet<int> playableCaveSquares)
    {
        if (_layout == null || _map == null || _templeCaveRoot == null) return false;

        // Closed-door navigation so EVERY ca* cave wall, block.frm, stone wall, and closed Vault door bounds the flood-fill!
        var closedNav = new HexNavigation(_map.ObjectLayers.Single(l => l.Elevation == _layout.Elevation).Objects, _layout.Elevation);

        bool NearPlayableCaveSquare(GroundPoint absHex)
        {
            if (FalloutGrid.SquareAt(absHex) is not int sq) return false;
            if (playableCaveSquares.Contains(sq)) return true;
            int sc = sq % 100, sr = sq / 100;
            for (int dr = -1; dr <= 1; dr++)
                for (int dc = -1; dc <= 1; dc++)
                {
                    int nc = sc + dc, nr = sr + dr;
                    if (nc is >= 0 and < 100 && nr is >= 0 and < 100 && playableCaveSquares.Contains(nr * 100 + nc))
                        return true;
                }
            return false;
        }

        // 1) Flood-fill ONLY the genuine interior playable cavity of Cameron's chamber & entrance corridor!
        //    (Never use un-flooded Walkable() because Fallout 2's exterior cav4009 void outside the 1-hex ca* walls is empty!)
        int seedHex = -1;
        int firepitTile = _layout.Objects.FirstOrDefault(o => !o.Hidden && o.Kind == PreviewKind.Scenery
            && ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF).Equals("firepit.frm", StringComparison.OrdinalIgnoreCase))?.Source.Header.Tile ?? 15127;
        for (int r = 0; r <= 5 && seedHex < 0; r++)
        {
            for (int t = 0; t < 40000; t++)
            {
                if (FalloutGrid.Distance(t, firepitTile) != r) continue;
                if (!closedNav.Walkable(t)) continue;
                GroundPoint p = FalloutGrid.HexCenter(t) - _layout.Origin;
                if (p.Z > -76.5 && p.Z < -46.0 && NearPlayableCaveSquare(FalloutGrid.HexCenter(t)))
                {
                    seedHex = t;
                    break;
                }
            }
        }
        if (seedHex < 0) return false;

        var interiorHexes = new HashSet<int> { seedHex };
        var cavityPoints = new List<(float X, float Z, float Radius)>();
        var bfs = new Queue<int>();
        bfs.Enqueue(seedHex);
        while (bfs.Count > 0)
        {
            int cur = bfs.Dequeue();
            GroundPoint cp = FalloutGrid.HexCenter(cur) - _layout.Origin;
            cavityPoints.Add(((float)cp.X, (float)cp.Z, 0.56f));
            for (int dir = 0; dir < 6; dir++)
            {
                if (FalloutGrid.Neighbor(cur, dir) is not int nt) continue;
                if (interiorHexes.Contains(nt) || !closedNav.Walkable(nt)) continue;
                GroundPoint absNext = FalloutGrid.HexCenter(nt);
                GroundPoint np = absNext - _layout.Origin;
                if (np.Z <= -76.82 || np.Z >= -45.28 || np.X <= -32.5 || np.X >= -4.0) continue;
                if (!NearPlayableCaveSquare(absNext)) continue;
                interiorHexes.Add(nt);
                bfs.Enqueue(nt);
            }
        }

        // Keep Cameron's 2 blazing exit braziers, central firepit, 4 round columns, and interior rubble cleanly inside the carved floor
        bool NearInterior(float x, float z, float maxDist)
        {
            float m2 = maxDist * maxDist;
            for (int i = 0; i < cavityPoints.Count; i++)
            {
                float dx = x - cavityPoints[i].X, dz = z - cavityPoints[i].Z;
                if (dx * dx + dz * dz <= m2) return true;
            }
            return false;
        }
        int baseCavityCount = cavityPoints.Count;
        foreach (PreviewObject obj in _layout.Objects.Where(o => !o.Hidden && o.Position.Z < -45.5 && o.Position.Z > -76.85 && o.Position.X > -31.5 && o.Position.X < -4.0))
        {
            float ox = (float)obj.Position.X, oz = (float)obj.Position.Z;
            if (!NearInterior(ox, oz, 1.85f)) continue;
            if (obj.Kind == PreviewKind.Scenery)
            {
                string art = ArtName("art/scenery/scenery.lst", obj.Source.Header.Fid & 0xFFF);
                if (art.StartsWith("brazr", StringComparison.OrdinalIgnoreCase))
                    cavityPoints.Add((ox, oz, 0.70f));
                else if (art.Equals("firepit.frm", StringComparison.OrdinalIgnoreCase))
                    cavityPoints.Add((ox, oz, 1.34f));
                else if (art.StartsWith("drock", StringComparison.OrdinalIgnoreCase))
                    cavityPoints.Add((ox, oz, 0.46f));
            }
            else if (obj.Kind == PreviewKind.Wall && ArtName("art/walls/walls.lst", obj.Source.Header.Fid & 0xFFF).Equals("acavcol1.frm", StringComparison.OrdinalIgnoreCase))
            {
                cavityPoints.Add((ox, oz, 0.74f));
            }
        }
        if (baseCavityCount == 0) return false;

        // Collect genuine cave-wall torches (East cavern wall + NE corridor wall) so the sculpted cliff hugs right behind each iron sconce!
        var elevLights = _layout.Objects.Where(o => EntityPresentation.Role(o.Source) == EntityVisualRole.LightSource).ToArray();
        var caveTorches = new List<(float X, float Z, float Fx, float Fz)>();
        foreach (PreviewObject ct in _layout.Objects.Where(o => !o.Hidden && o.Kind == PreviewKind.Scenery
            && TorchPids.Contains(o.Source.Header.Pid) && o.Position.Z < -46.5 && o.Position.Z > -76.0 && o.Position.X > -28.0 && o.Position.X < -4.0))
        {
            if (_wallPlan?.Draws(ct.Position, 1.50) == true) continue;
            PreviewObject? em = elevLights.Where(l => FalloutGrid.Distance(l.Source.Header.Tile, ct.Source.Header.Tile) <= 2)
                .MinBy(l => FalloutGrid.Distance(l.Source.Header.Tile, ct.Source.Header.Tile));
            GroundPoint tw = em != null ? em.Position - ct.Position : new GroundPoint(-1, 0);
            double len = Math.Sqrt(tw.X * tw.X + tw.Z * tw.Z);
            if (len < 1e-6) { tw = new GroundPoint(-1, 0); len = 1; }
            float fx = (float)(tw.X / len), fz = (float)(tw.Z / len);
            // Torch wall-mount socket sits at ct.Position + face * WallHalfThickness (~0.27m in front of tile center)
            float wallOff = (float)TempleArchitecture.WallHalfThickness;
            caveTorches.Add(((float)ct.Position.X + fx * wallOff, (float)ct.Position.Z + fz * wallOff, fx, fz));
        }

        // Signed distance to open cavity boundary (<= 0 inside playable cavern floor, > 0 into solid cavern rock wall)
        float CavitySdf(float wx, float wz)
        {
            float best = float.PositiveInfinity;
            for (int i = 0; i < cavityPoints.Count; i++)
            {
                var cp = cavityPoints[i];
                float dx = wx - cp.X;
                float dz = wz - cp.Z;
                float d = MathF.Sqrt(dx * dx + dz * dz) - cp.Radius;
                if (d < best) best = d;
            }
            return best;
        }

        // Signed distance to the carved exit tunnel directly behind Cameron's Vault door (tile 13528, Z=-77.0, X=-19.05).
        // Keeping this tunnel separate from CavitySdf guarantees the SW cutaway ray-march never trims Cameron's left rock flank,
        // while carving a 100% open walkable cave exit passage (Y=0) behind the Vault doorway arch (X in [-20.28, -17.82] at the
        // threshold, widening behind the brick wall to [-20.28, -15.95] across Z in [-81.1, -76.5] covering Arroyo exits 13328..13325)!
        static float ExitTunnelSdf(float wx, float wz)
        {
            float maxX = Mathf.Lerp(-17.82f, -15.95f, Smoothstep(-77.12f, -77.85f, wz));
            const float minTx = -20.28f;
            const float minTz = -81.15f;
            const float maxTz = -76.50f;
            float dx = MathF.Max(minTx - wx, wx - maxX);
            float dz = MathF.Max(minTz - wz, wz - maxTz);
            if (dx <= 0f && dz <= 0f) return MathF.Max(dx, dz);
            float ox = MathF.Max(0f, dx), oz = MathF.Max(0f, dz);
            return MathF.Sqrt(ox * ox + oz * oz);
        }

        // Exact isometric camera-ray direction into the screen (yaw -30 deg -> away = (+0.5, -0.866)):
        // Vertices whose raised height (2.6m) would project onto the playable floor along (+0.5, -0.866)
        // stay cleanly cut away along the SW foreground edge, leaving NW/N/NE/E/corridor cliffs full height!
        const float awayX = 0.50f;
        const float awayZ = -0.8660254f;

        const float minX = -44.0f, maxX = 6.0f, step = 0.34f;
        const float minZ = -96.0f, maxZ = -45.22f;
        int nx = (int)MathF.Ceiling((maxX - minX) / step) + 1;
        int nz = (int)MathF.Ceiling((maxZ - minZ) / step) + 1;
        int vertCount = nx * nz;

        var verts = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var cols = new Color[vertCount];

        for (int iz = 0; iz < nz; iz++)
        {
            float wz = MathF.Min(maxZ, minZ + iz * step);
            for (int ix = 0; ix < nx; ix++)
            {
                float wx = MathF.Min(maxX, minX + ix * step);
                int vi = iz * nx + ix;

                float sdf = CavitySdf(wx, wz);
                float tunnelSdf = ExitTunnelSdf(wx, wz);

                // Behind the LEFT and RIGHT stone flanks of Cameron's Vault door wall (outside the open archway tunnel!):
                // Solid living cavern rock rises immediately behind both brick flanks so the doorway wall is deeply embedded
                // into the mountain, while the center doorway opening stays 100% open into the carved exit tunnel!
                bool behindCameronFlank = wz <= -77.04f && wx >= -25.8f && wx <= -12.6f && tunnelSdf > 0.08f;
                float chamberWallSdf = sdf;
                if (behindCameronFlank)
                {
                    float backPush = (-76.98f - wz) * 2.45f;
                    chamberWallSdf = MathF.Max(chamberWallSdf, backPush);
                }
                // CSG union of Cameron's main chamber cavity + the open carved exit tunnel behind the Vault door
                float wallSdf = MathF.Min(chamberWallSdf, tunnelSdf);

                // Organic rock contour warping so the cavern wall curves like hand-carved natural cave stone
                float nCoarse = ValueNoise2D(wx * 0.28f + 3.1f, wz * 0.28f - 4.7f);
                float nMed = ValueNoise2D(wx * 0.72f - 8.3f, wz * 0.72f + 5.2f);
                float nFine = ValueNoise2D(wx * 1.65f + 11.4f, wz * 1.65f - 2.9f);
                float warp = (nCoarse - 0.5f) * 0.44f + (nMed - 0.5f) * 0.20f;

                // Evaluate exact isometric camera-ray cutaway (0 = SW foreground cutaway, 1 = NW/N/NE/E/corridor full cliff!)
                // Only cut down vertices whose raised height would actually occlude playable floor along (+0.5, -0.866) at pitch 25.66 deg!
                float cutaway = 1.0f;
                float rayMaxH = 3.20f;
                if (wallSdf > -0.10f && !behindCameronFlank && wz > -77.2f)
                {
                    float minRay = float.PositiveInfinity;
                    float firstHitT = float.PositiveInfinity;
                    for (int s = 1; s <= 10; s++)
                    {
                        float t = s * 0.48f; // spans 0.48m .. 4.80m along camera sightline
                        float rs = CavitySdf(wx + awayX * t, wz + awayZ * t);
                        if (rs < minRay) minRay = rs;
                        if (rs < 0.08f && t < firstHitT) firstHitT = t;
                    }
                    if (firstHitT < 2.65f)
                    {
                        // True SW foreground edge right in front of playable floor: cut cleanly away
                        cutaway = Smoothstep(0.06f, 0.95f, minRay);
                    }
                    else if (firstHitT < 4.85f)
                    {
                        // Distant inner-elbow ray graze (e.g. NE corridor elbow below SE column): keep continuous cliff wall
                        // up to non-occluding height (~2.1-2.5m) instead of carving a notch behind torch 17724!
                        rayMaxH = MathF.Max(1.95f, (firstHitT - 0.35f) * 0.52f);
                    }
                }

                // Seamless join right up to the north back face of the stone antechamber doorway wall (Z = -45.28)
                // without ever poking through the stone wall or touching chest 20132 on the south side!
                float southTaper = Smoothstep(-45.24f, -45.88f, wz);

                // Smooth outer far-dark-edge taper so TempleCameronSculptedCavern stitches invisibly into TempleCaveSurroundBedrock
                float outerBlend = Smoothstep(minX, minX + 4.5f, wx)
                    * Smoothstep(maxX, maxX - 4.5f, wx)
                    * Smoothstep(minZ, minZ + 4.5f, wz);

                // Keep the exit tunnel's doorway threshold cleanly framed without warp bleeding into the open arch
                float tunnelWarpScale = Smoothstep(0.05f, 0.95f, tunnelSdf);
                float wallDepth = MathF.Max(0f, wallSdf + warp * Smoothstep(0.05f, 0.85f, wallSdf) * tunnelWarpScale);

                float h;
                float playableW;
                float cliffMask;
                if (wallSdf <= 0.08f)
                {
                    // Flat walkable cavern dirt floor at Y=0 with ultra-subtle +/-1.4cm organic micro-variation
                    h = (nFine - 0.5f) * 0.028f;
                    playableW = 1.0f;
                    cliffMask = 0.0f;
                }
                else
                {
                    // Steep, dramatic carved rock cliff rising from Y=0.0m up to Y=2.55..2.75m mountain crest!
                    float rise = Smoothstep(0.04f, 1.72f, wallDepth);
                    float steepCurve = MathF.Pow(rise, 0.72f); // bold steep cavern wall face, rounded natural brow
                    float slopeFactor = 4.0f * rise * (1.0f - rise); // peaks cleanly on the vertical cliff face

                    // Sculpted vertical rock ribs, gullies & stratified ledges matching Fallout 2's hand-carved cave walls!
                    float ribNoise = MathF.Sin((wx * 0.85f - wz * 0.52f) * 2.8f + nCoarse * 4.2f) * 0.22f
                                   + MathF.Sin((wx * 0.52f + wz * 0.85f) * 4.4f - nMed * 3.1f) * 0.09f;
                    float crag = (nMed - 0.5f) * 0.28f + (nFine - 0.5f) * 0.12f;
                    float plateauH = 2.58f + (nCoarse - 0.5f) * 0.24f + (nMed - 0.5f) * 0.11f;
                    float cliffH = steepCurve * plateauH + slopeFactor * (ribNoise + crag);
                    cliffH = MathF.Min(cliffH, rayMaxH);

                    // Behind Cameron's LEFT and RIGHT stone wall flanks (outside the open doorway arch!), embed solidly up to Y=2.56m!
                    if (behindCameronFlank)
                    {
                        float flankMargin = Smoothstep(0.08f, 0.72f, tunnelSdf);
                        float capBlend = Smoothstep(-77.04f, -77.52f, wz) * flankMargin;
                        cliffH = MathF.Max(cliffH, capBlend * (2.56f + (nMed - 0.5f) * 0.12f));
                    }

                    // Seat each cave-wall iron torch bracket flush INTO the cliff face (rock rises to ~2.1m directly behind
                    // the iron backplate at along <= 0.0, sloping steeply down in front of the flame cup at along > +0.12)!
                    for (int ti = 0; ti < caveTorches.Count; ti++)
                    {
                        var ct = caveTorches[ti];
                        float tx = wx - ct.X, tz = wz - ct.Z;
                        float along = tx * ct.Fx + tz * ct.Fz; // +along = into room toward flame tip, -along = into cliff behind sconce
                        float across = MathF.Abs(-tx * ct.Fz + tz * ct.Fx);
                        if (across < 0.72f && along > -0.45f && along < 0.75f)
                        {
                            float sideMask = 1.0f - Smoothstep(0.28f, 0.72f, across);
                            if (along <= 0.04f)
                            {
                                // Ensure solid rock backing directly behind the iron bracket so NO torch ever floats!
                                float backSupport = sideMask * (1.0f - Smoothstep(-0.02f, 0.04f, along)) * Smoothstep(-0.45f, -0.14f, along);
                                cliffH = MathF.Max(cliffH, backSupport * 2.15f);
                            }
                            else
                            {
                                // Keep the flame cup and front of the sconce 100% clear of rock
                                float frontClear = sideMask * (1.0f - Smoothstep(0.32f, 0.75f, along));
                                float maxAllowedH = Mathf.Lerp(1.35f, 0.18f, Smoothstep(0.04f, 0.34f, along));
                                cliffH = Mathf.Lerp(cliffH, MathF.Min(cliffH, maxAllowedH), frontClear);
                            }
                        }
                    }

                    float effectiveCut = cutaway * southTaper * outerBlend;
                    float flatRimH = -0.02f + (nMed - 0.5f) * 0.08f;
                    float outerRimH = 0.12f + (nMed - 0.5f) * 0.10f;
                    float baseRimH = Mathf.Lerp(outerRimH, flatRimH, outerBlend);
                    h = Mathf.Lerp(baseRimH, cliffH, effectiveCut);

                    // Prevent any rock from protruding into stone Temple walls (antechamber wall at Z=-45.0)
                    if (!behindCameronFlank && wz > -47.2f && _wallPlan?.Draws(new GroundPoint(wx, wz), 0.30) == true)
                        h = MathF.Min(h, -0.02f);

                    playableW = 1.0f - Smoothstep(0.06f, 0.55f, wallSdf);
                    cliffMask = effectiveCut;
                }

                float nearRoomW = Math.Clamp(1.0f - MathF.Max(0f, wallSdf - 1.0f) / 9.5f, 0.0f, 1.0f);
                verts[vi] = new Vector3(wx, h, wz);
                uvs[vi] = new Vector2(wx * 0.25f, wz * 0.25f);
                cols[vi] = new Color(playableW, nearRoomW, cliffMask, 1f);
            }
        }

        int quadCount = (nx - 1) * (nz - 1);
        var indices = new int[quadCount * 6];
        int ii = 0;
        for (int iz = 0; iz < nz - 1; iz++)
        {
            for (int ix = 0; ix < nx - 1; ix++)
            {
                int v00 = iz * nx + ix;
                int v10 = v00 + 1;
                int v01 = v00 + nx;
                int v11 = v01 + 1;
                // +X increasing, +Z increasing -> clockwise from +Y is (v00, v10, v11) and (v00, v11, v01)!
                indices[ii++] = v00; indices[ii++] = v10; indices[ii++] = v11;
                indices[ii++] = v00; indices[ii++] = v11; indices[ii++] = v01;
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
            tangents[i * 4] = t.X;
            tangents[i * 4 + 1] = t.Y;
            tangents[i * 4 + 2] = t.Z;
            tangents[i * 4 + 3] = 1f;
        }

        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Tangent] = tangents;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Color] = cols;
        arrays[(int)Mesh.ArrayType.Index] = indices;

        var mesh = resources.Own(new ArrayMesh());
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        var inst = new MeshInstance3D
        {
            Name = "TempleCameronSculptedCavern",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On
        };
        _templeCaveRoot.AddChild(inst);
        _templeCaveFloorNode = inst;

        // Build a seamless sculpted rock tunnel roof overhang directly ABOVE the carved exit tunnel (Y = 2.26..2.58m):
        // - Keeps Cameron's brick wall top embedded in solid continuous mountain rock (hiding the grey exit band from above).
        // - Sits cleanly ABOVE the 2.24m wall / 2.02m Vault door opening so when the door opens, you look unobstructed
        //   straight through the archway into the passable cave exit tunnel & Arroyo exit!
        BuildCameronExitTunnelRoof(resources, mat);
        return true;
    }

    private void BuildCameronExitTunnelRoof(ResourceScope resources, ShaderMaterial mat)
    {
        if (_templeCaveRoot == null) return;
        const float rMinX = -22.6f, rMaxX = -14.2f, rStep = 0.34f;
        const float rMinZ = -83.2f, rMaxZ = -77.15f;
        int rnx = (int)MathF.Ceiling((rMaxX - rMinX) / rStep) + 1;
        int rnz = (int)MathF.Ceiling((rMaxZ - rMinZ) / rStep) + 1;
        int rvCount = rnx * rnz;

        var rVerts = new Vector3[rvCount];
        var rUvs = new Vector2[rvCount];
        var rCols = new Color[rvCount];
        for (int iz = 0; iz < rnz; iz++)
        {
            float wz = MathF.Min(rMaxZ, rMinZ + iz * rStep);
            float lipBlend = Smoothstep(-77.15f, -77.68f, wz);
            for (int ix = 0; ix < rnx; ix++)
            {
                float wx = MathF.Min(rMaxX, rMinX + ix * rStep);
                int vi = iz * rnx + ix;
                float nCoarse = ValueNoise2D(wx * 0.28f + 3.1f, wz * 0.28f - 4.7f);
                float nMed = ValueNoise2D(wx * 0.72f - 8.3f, wz * 0.72f + 5.2f);
                float plateauH = 2.58f + (nCoarse - 0.5f) * 0.24f + (nMed - 0.5f) * 0.11f;
                // Meet the back edge of the 2.24m brick wall cleanly at Y=2.26m, rising immediately to exact plateauH!
                float y = Mathf.Lerp(2.26f, plateauH, lipBlend);
                rVerts[vi] = new Vector3(wx, y, wz);
                rUvs[vi] = new Vector2(wx * 0.25f, wz * 0.25f);
                // Match TempleCameronSculptedCavern plateau vertex colors so the seam is 100% invisible!
                rCols[vi] = new Color(0f, 0.85f, 1.0f, 1f);
            }
        }

        var rIdx = new int[(rnx - 1) * (rnz - 1) * 6];
        int ri = 0;
        for (int iz = 0; iz < rnz - 1; iz++)
            for (int ix = 0; ix < rnx - 1; ix++)
            {
                int v00 = iz * rnx + ix, v10 = v00 + 1, v01 = v00 + rnx, v11 = v01 + 1;
                rIdx[ri++] = v00; rIdx[ri++] = v10; rIdx[ri++] = v11;
                rIdx[ri++] = v00; rIdx[ri++] = v11; rIdx[ri++] = v01;
            }

        var rNorms = new Vector3[rvCount];
        for (int i = 0; i < rIdx.Length; i += 3)
        {
            Vector3 a = rVerts[rIdx[i]], b = rVerts[rIdx[i + 1]], c = rVerts[rIdx[i + 2]];
            Vector3 n = (c - a).Cross(b - a);
            rNorms[rIdx[i]] += n; rNorms[rIdx[i + 1]] += n; rNorms[rIdx[i + 2]] += n;
        }
        var rTangents = new float[rvCount * 4];
        for (int i = 0; i < rvCount; i++)
        {
            Vector3 n = rNorms[i].LengthSquared() > 1e-8f ? rNorms[i].Normalized() : Vector3.Up;
            rNorms[i] = n;
            Vector3 t = new Vector3(1f - n.X * n.X, -n.Y * n.X, -n.Z * n.X);
            t = t.LengthSquared() > 1e-8f ? t.Normalized() : Vector3.Right;
            rTangents[i * 4] = t.X; rTangents[i * 4 + 1] = t.Y; rTangents[i * 4 + 2] = t.Z; rTangents[i * 4 + 3] = 1f;
        }

        using var rArrays = new Godot.Collections.Array();
        rArrays.Resize((int)Mesh.ArrayType.Max);
        rArrays[(int)Mesh.ArrayType.Vertex] = rVerts;
        rArrays[(int)Mesh.ArrayType.Normal] = rNorms;
        rArrays[(int)Mesh.ArrayType.Tangent] = rTangents;
        rArrays[(int)Mesh.ArrayType.TexUV] = rUvs;
        rArrays[(int)Mesh.ArrayType.Color] = rCols;
        rArrays[(int)Mesh.ArrayType.Index] = rIdx;

        var roofMesh = resources.Own(new ArrayMesh());
        roofMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, rArrays);
        var roofInst = new MeshInstance3D
        {
            Name = "CameronExitTunnelRoof",
            Mesh = roofMesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On
        };
        (_templeCaveFloorNode ?? _templeCaveRoot).AddChild(roofInst);

        // Subtle cool daylight bounce inside the exit tunnel behind Cameron's Vault door so opening the door
        // clearly reveals the passable passage leading out of the Temple toward Arroyo Village!
        var exitBounce = new OmniLight3D
        {
            Name = "CameronExitDaylightBounce",
            Position = new Vector3(-18.3f, 1.35f, -79.2f),
            LightColor = new Color(0.86f, 0.80f, 0.68f),
            LightEnergy = 0.55f,
            OmniRange = 5.4f,
            OmniAttenuation = 1.45f,
            ShadowEnabled = false,
            DistanceFadeEnabled = false
        };
        _templeCaveRoot.AddChild(exitBounce);
    }

    private void BuildTempleCaveRockWallsAndBoulders(ResourceScope resources)
    {
        if (_layout == null || _map == null || _templeCaveRoot == null) return;

        // Exact world-height scaleY helper so FO4 rubble/alcove props match Cameron's cavern scale cleanly
        static float ScaleYForHeight(ArroyoAsset asset, float targetWidth, float targetHeight)
        {
            float maxHoriz = MathF.Max(0.01f, MathF.Max(asset.Bounds.Size.X, asset.Bounds.Size.Z));
            float naturalH = (targetWidth / maxHoriz) * MathF.Max(0.01f, asset.Bounds.Size.Y);
            return Math.Clamp(targetHeight / naturalH, 0.16f, 1.65f);
        }

        ArroyoAsset?[] rockAssets = TempleCaveRockGlbs.Select(LoadArroyoAsset).Where(a => a != null).ToArray();
        ArroyoAsset? formationAsset = LoadArroyoAsset(TempleCaveFormationGlb);

        // 1) Replace drock1..8.frm cave floor rubble in Cameron's cavern with low authentic FO4 rock clusters (User Image 1!)
        if (rockAssets.Length > 0)
        {
            foreach (PreviewObject drock in _layout.Objects.Where(o => !o.Hidden && o.Kind == PreviewKind.Scenery
                && ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF).StartsWith("drock", StringComparison.OrdinalIgnoreCase)))
            {
                int idx = (int)(TempleHash(drock.Source.Header.Tile, drock.Source.Offset) % (uint)rockAssets.Length);
                ArroyoAsset asset = rockAssets[idx]!;
                float targetW = 0.62f + TempleHash01(drock.Source.Header.Tile, 19) * 0.28f;
                float targetH = 0.22f + TempleHash01(drock.Source.Header.Tile, 41) * 0.12f;
                float yaw = TempleHash01(drock.Source.Header.Tile, 31) * Mathf.Tau;
                var node = asset.Scene.Instantiate<Node3D>();
                node.Name = $"CaveBoulder_{drock.Source.Header.Tile}";
                node.Transform = GroundedTransform(asset, Point(drock.Position, 0f), targetW, yaw, sinkY: 0.06f, scaleYMult: ScaleYForHeight(asset, targetW, targetH));
                ApplyWallCutoutToNode(node);
                _templeCaveRoot.AddChild(node);
                foreach (MeshInstance3D mi in node.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
                {
                    mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
                    _architectureParts.Add(new(mi, new[] { drock.Source.Key }));
                }
                if (_bodies.TryGetValue(drock.Source.Key, out StaticBody3D? body))
                    foreach (MeshInstance3D m in body.GetChildren().OfType<MeshInstance3D>())
                        m.Visible = false;
            }
        }

        // 2) Signature sculptural rock formation nestled organically into the NE back-right alcove behind pillar 14521 (RPU Elev 2!)
        bool hasSculptedCavern = _templeCaveFloorNode != null && _templeCaveFloorNode.Name == "TempleCameronSculptedCavern";
        if (hasSculptedCavern && formationAsset != null)
        {
            GroundPoint alc = FalloutGrid.HexCenter(13918) - _layout.Origin;
            GroundPoint formationPos = new(alc.X + 0.55, alc.Z - 0.55);
            if (_wallPlan?.Draws(formationPos, 1.35) != true)
            {
                var formNode = formationAsset.Scene.Instantiate<Node3D>();
                formNode.Name = "CavernBackAlcoveFormation";
                formNode.Transform = GroundedTransform(formationAsset, Point(formationPos, 0f), 2.35f, 0.55f, sinkY: 0.34f, scaleYMult: ScaleYForHeight(formationAsset, 2.35f, 2.02f));
                ApplyWallCutoutToNode(formNode);
                _templeCaveRoot.AddChild(formNode);
                foreach (MeshInstance3D mi in formNode.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
                {
                    mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
                    _architectureParts.Add(new(mi, Array.Empty<string>()));
                }
            }
        }
    }

    private void ApplyTempleCaveVisibility()
    {
        bool floorVis = _hud.Filters["floor"] && !_useOriginalFloor;
        if (_templeCaveFloorNode != null && IsInstanceValid(_templeCaveFloorNode))
            _templeCaveFloorNode.Visible = floorVis;
        if (_templeCaveSurroundNode != null && IsInstanceValid(_templeCaveSurroundNode))
            _templeCaveSurroundNode.Visible = floorVis;
    }

    private const int MaxTempleShadowLights = 10;

    /// <summary>
    /// Keeps real-time cubemap shadows enabled on the nearest active Temple torches, braziers, and firepit
    /// around the current camera focus (capped to <see cref="MaxTempleShadowLights"/> so wide zoom-outs never
    /// allocate 200+ simultaneous shadow passes or exhaust the D3D12 descriptor heap).
    /// </summary>
    private void UpdateTempleShadowBudget()
    {
        int count = _templeFlickerLights.Count;
        if (count == 0) return;

        // Sort candidate indices by priority-weighted XZ distance from current camera focus
        // (Firepit & BlazingBrazier get a small priority bonus so Cameron's hearth always casts shadows).
        Span<(int Index, float Score)> ranked = count <= 64
            ? stackalloc (int, float)[count]
            : new (int, float)[count];
        for (int i = 0; i < count; i++)
        {
            TempleFlickerLight fl = _templeFlickerLights[i];
            float dx = fl.BasePosition.X - _focus.X;
            float dz = fl.BasePosition.Z - _focus.Z;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            float bonus = fl.Kind switch
            {
                TempleFireKind.Firepit => -6.0f,
                TempleFireKind.BlazingBrazier => -3.5f,
                TempleFireKind.Brazier => -1.5f,
                _ => 0f
            };
            ranked[i] = (i, dist + bonus);
        }

        // Partial insertion sort for top MaxTempleShadowLights (count is <= ~40, zero GC allocations!)
        int limit = Math.Min(MaxTempleShadowLights, count);
        for (int i = 0; i < limit; i++)
        {
            int best = i;
            for (int j = i + 1; j < count; j++)
                if (ranked[j].Score < ranked[best].Score) best = j;
            if (best != i) (ranked[i], ranked[best]) = (ranked[best], ranked[i]);
        }

        for (int i = 0; i < count; i++)
        {
            OmniLight3D light = _templeFlickerLights[ranked[i].Index].Light;
            if (!IsInstanceValid(light)) continue;
            bool shouldCast = i < limit;
            if (light.ShadowEnabled != shouldCast)
                light.ShadowEnabled = shouldCast;
        }
    }

    private void RegisterTempleFlickerLight(OmniLight3D light, TempleFireKind kind, int seed)
    {
        float phase = TempleHash01(seed, 101) * Mathf.Tau;
        float amp = kind switch
        {
            TempleFireKind.Firepit => 0.14f,
            TempleFireKind.BlazingBrazier => 0.12f,
            TempleFireKind.Brazier => 0.10f,
            _ => 0.09f
        };
        float speed = 5.4f + TempleHash01(seed, 211) * 2.8f;
        _templeFlickerLights.Add(new TempleFlickerLight(light, light.Position, light.LightEnergy, light.LightColor, phase, amp, speed, kind));
    }

    private void EnsureFireAudioPlayers()
    {
        if (_fireSmallLoopPlayer == null)
        {
            _fireSmallLoopPlayer = new AudioStreamPlayer { Name = "TempleFireSmallLoop", VolumeDb = -80f };
            AddChild(_fireSmallLoopPlayer);
        }
        if (_fireMediumLoopPlayer == null)
        {
            _fireMediumLoopPlayer = new AudioStreamPlayer { Name = "TempleFireMediumLoop", VolumeDb = -80f };
            AddChild(_fireMediumLoopPlayer);
        }
        if (_fireSmallLoopWav == null && ResourceLoader.Exists(TempleFireDir + "FO4_FireSmall_Loop.wav"))
        {
            if (ResourceLoader.Load<AudioStreamWav>(TempleFireDir + "FO4_FireSmall_Loop.wav") is { } wav)
            {
                _fireSmallLoopWav = _resources.Own((AudioStreamWav)wav.Duplicate());
                _fireSmallLoopWav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
                _fireSmallLoopWav.LoopBegin = 0;
                _fireSmallLoopWav.LoopEnd = _fireSmallLoopWav.Data.Length / 2; // 16-bit mono samples
                _fireSmallLoopPlayer.Stream = _fireSmallLoopWav;
            }
        }
        if (_fireMediumLoopWav == null && ResourceLoader.Exists(TempleFireDir + "FO4_FireMedium_Loop.wav"))
        {
            if (ResourceLoader.Load<AudioStreamWav>(TempleFireDir + "FO4_FireMedium_Loop.wav") is { } wav)
            {
                _fireMediumLoopWav = _resources.Own((AudioStreamWav)wav.Duplicate());
                _fireMediumLoopWav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
                _fireMediumLoopWav.LoopBegin = 0;
                _fireMediumLoopWav.LoopEnd = _fireMediumLoopWav.Data.Length / 2;
                _fireMediumLoopPlayer.Stream = _fireMediumLoopWav;
            }
        }
    }

    private void StopFireLoopAudio()
    {
        if (_fireSmallLoopPlayer != null && IsInstanceValid(_fireSmallLoopPlayer) && _fireSmallLoopPlayer.Playing)
            _fireSmallLoopPlayer.Stop();
        if (_fireMediumLoopPlayer != null && IsInstanceValid(_fireMediumLoopPlayer) && _fireMediumLoopPlayer.Playing)
            _fireMediumLoopPlayer.Stop();
    }

    private void UpdateTempleFireFxAndAudio(double delta)
    {
        // 1) Organic multi-harmonic firelight flicker on Temple torches, braziers & Cameron's firepit
        if (_templeFlickerLights.Count > 0)
        {
            _templeFireTime += (float)delta;
            float t = _templeFireTime;
            for (int i = 0; i < _templeFlickerLights.Count; i++)
            {
                TempleFlickerLight fl = _templeFlickerLights[i];
                if (!IsInstanceValid(fl.Light)) continue;
                float wave = MathF.Sin(t * fl.Speed + fl.Phase) * 0.55f
                    + MathF.Sin(t * (fl.Speed * 2.13f) + fl.Phase * 1.7f) * 0.30f
                    + MathF.Cos(t * (fl.Speed * 3.41f) + fl.Phase * 0.6f) * 0.15f;
                float mult = 1.0f + wave * fl.Amplitude;
                fl.Light.LightEnergy = fl.BaseEnergy * mult;
                fl.Light.Position = fl.BasePosition + new Vector3(
                    MathF.Cos(t * 4.3f + fl.Phase) * 0.018f,
                    wave * 0.028f,
                    MathF.Sin(t * 3.9f + fl.Phase) * 0.018f);
                // Warm-shift color slightly deeper orange on low flicker dips
                float shift = Math.Clamp(wave * 0.045f, -0.05f, 0.05f);
                fl.Light.LightColor = new Color(
                    Math.Clamp(fl.BaseColor.R, 0f, 1f),
                    Math.Clamp(fl.BaseColor.G + shift, 0.30f, 0.85f),
                    Math.Clamp(fl.BaseColor.B + shift * 0.6f, 0.08f, 0.55f));
            }
        }

        // 2) Proximity-attenuated authentic Fallout 4 looping fire crackling audio (torches/braziers & firepit)
        if (_test || !_ambientAudioEnabled || !ArchitectureActive)
        {
            StopFireLoopAudio();
            return;
        }
        bool hasSmall = _templeSmallFirePositions.Count > 0;
        bool hasLarge = _templeLargeFirePositions.Count > 0;
        if (!hasSmall && !hasLarge)
        {
            StopFireLoopAudio();
            return;
        }
        EnsureFireAudioPlayers();
        Vector3 listener = _walkerNode != null && IsInstanceValid(_walkerNode) ? _walkerNode.Position : _focus;

        void UpdateLoop(AudioStreamPlayer? player, List<Vector3> sources, float maxDist, float nearDb, float farDb)
        {
            if (player == null || !IsInstanceValid(player) || player.Stream == null || sources.Count == 0)
            {
                if (player != null && IsInstanceValid(player) && player.Playing) player.Stop();
                return;
            }
            float bestSq = float.PositiveInfinity;
            for (int i = 0; i < sources.Count; i++)
            {
                float d2 = listener.DistanceSquaredTo(sources[i]);
                if (d2 < bestSq) bestSq = d2;
            }
            float dist = MathF.Sqrt(bestSq);
            if (dist >= maxDist)
            {
                if (player.Playing) player.Stop();
                return;
            }
            float falloff = MathF.Pow(1.0f - Math.Clamp(dist / maxDist, 0f, 1f), 1.45f);
            float targetDb = Mathf.Lerp(farDb, nearDb, falloff);
            player.VolumeDb = targetDb;
            if (!player.Playing) player.Play();
        }

        UpdateLoop(_fireSmallLoopPlayer, _templeSmallFirePositions, maxDist: 13.5f, nearDb: -15.5f, farDb: -42f);
        UpdateLoop(_fireMediumLoopPlayer, _templeLargeFirePositions, maxDist: 20.0f, nearDb: -10.5f, farDb: -40f);
    }
}
