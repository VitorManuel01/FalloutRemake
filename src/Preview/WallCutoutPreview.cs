using System;
using System.Collections.Generic;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Classic Fallout 2-inspired circular/egg visibility cutout shader around the player whenever the Chosen One stands
/// behind ANY wall, tent, pillar, cliff, monument or tree. Preserves full PBR materials (albedo, vertex-color cavity AO,
/// normal map, ORM roughness/metallic/AO, alpha-scissor foliage) and keeps shadow-map passes 100% solid.
/// </summary>
public partial class TemplePreview
{
    private const string WallCutoutShaderBody = @"
uniform vec4 albedo_color : source_color = vec4(1.0);
uniform float use_vertex_color = 0.0;
uniform vec2 uv_scale = vec2(1.0);
uniform vec2 uv_offset = vec2(0.0);
uniform float has_albedo_tex = 0.0;
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform float alpha_scissor_threshold = 0.0;

uniform float has_normal_tex = 0.0;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap, repeat_enable;
uniform float normal_scale = 1.0;

uniform float has_roughness_tex = 0.0;
uniform sampler2D roughness_tex : hint_roughness_g, filter_linear_mipmap, repeat_enable;
uniform vec4 roughness_channel = vec4(0.0, 1.0, 0.0, 0.0);
uniform float roughness_val = 0.9;

uniform float has_metallic_tex = 0.0;
uniform sampler2D metallic_tex : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform vec4 metallic_channel = vec4(0.0, 0.0, 1.0, 0.0);
uniform float metallic_val = 0.0;
uniform float specular_val = 0.5;

uniform float has_ao_tex = 0.0;
uniform sampler2D ao_tex : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform vec4 ao_channel = vec4(1.0, 0.0, 0.0, 0.0);
uniform float ao_light_affect = 0.0;
uniform float urban_weathering = 0.0;

uniform float cutout_active = 0.0;
uniform vec3 cutout_player_pos = vec3(0.0);
uniform vec3 cutout_cam_dir = vec3(0.0, 0.7, 0.7);
uniform vec3 cutout_cam_right = vec3(1.0, 0.0, 0.0);
uniform vec3 cutout_cam_up = vec3(0.0, 0.7, -0.7);

varying vec3 v_cutout_world_pos;

float bayer8x8(vec2 p) {
    int x = int(floor(p.x)) & 7;
    int y = int(floor(p.y)) & 7;
    int z = x ^ y;
    int b = ((((y & 1) << 1) | (z & 1)) << 4)
          | (((y & 2) | ((z & 2) >> 1)) << 2)
          | (((y & 4) >> 1) | ((z & 4) >> 2));
    return (float(b) + 0.5) / 64.0;
}

float klaHash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

float klaNoise2D(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = klaHash21(i);
    float b = klaHash21(i + vec2(1.0, 0.0));
    float c = klaHash21(i + vec2(0.0, 1.0));
    float d = klaHash21(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

void vertex() {
    v_cutout_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    vec2 uv = UV * uv_scale + uv_offset;
    vec4 tex = has_albedo_tex > 0.5 ? texture(albedo_tex, uv) : vec4(1.0);
    if (alpha_scissor_threshold > 0.001 && (tex.a * albedo_color.a) < alpha_scissor_threshold) {
        discard;
    }

    // Apply Fallout 2 circular/egg visibility window ONLY during the main camera pass (never punch holes in shadow maps)
    // and ONLY on fragments strictly between the camera and the player's vertical body segment (feet to head).
    // Testing against the vertical segment (instead of a single chest point) guarantees close vertical walls (e.g. tent
    // walls right in front of the player's legs) cut out cleanly from boots to head while never cutting walls behind them.
    if (cutout_active > 0.5) {
        vec3 pass_cam_dir = normalize(INV_VIEW_MATRIX[2].xyz);
        if (dot(pass_cam_dir, cutout_cam_dir) > 0.985) {
            float body_y = clamp(v_cutout_world_pos.y, cutout_player_pos.y - 0.95, cutout_player_pos.y + 0.95);
            vec3 closest_body_pt = vec3(cutout_player_pos.x, body_y, cutout_player_pos.z);
            float depth = dot(v_cutout_world_pos - closest_body_pt, cutout_cam_dir);
            if (depth > 0.04) {
                vec3 rel = v_cutout_world_pos - cutout_player_pos;
                float dx = dot(rel, cutout_cam_right);
                float dy = dot(rel, cutout_cam_up);
                // Classic Fallout 2 egg silhouette (egg.frm): full body clearance with subtle upward egg taper.
                float egg_y = dy / 1.65;
                float egg_w = 1.28 * (1.0 - 0.15 * clamp(egg_y, -0.4, 1.0));
                float oval = length(vec2(dx / egg_w, egg_y));
                if (oval < 1.08) {
                    float depth_fade = smoothstep(0.04, 0.16, depth);
                    float hole = (1.0 - smoothstep(0.84, 1.06, oval)) * depth_fade;
                    if (hole > 0.98 || hole > bayer8x8(FRAGCOORD.xy)) {
                        discard;
                    }
                }
            }
        }
    }

    vec3 col = albedo_color.rgb * tex.rgb;
    if (use_vertex_color > 0.5) {
        col *= COLOR.rgb;
    }
    float weather_rough_add = 0.0;
    float weather_ao_mul = 1.0;
    float dec_nrm_fade = 1.0;
    if (urban_weathering > 2.5) {
        // Interior Feathered 2K Decal Mode (urban_weathering = 3.0):
        // Matches world-space height floor-damp & ceiling-smoke gradation of InteriorPlaster WITHOUT scrambling atlas UVs!
        float im1 = klaNoise2D(v_cutout_world_pos.xz * 0.14 + vec2(v_cutout_world_pos.y * 0.08));
        float base_h = 0.24 + 0.28 * im1;
        float base_damp = 1.0 - smoothstep(0.02, base_h, v_cutout_world_pos.y);
        col *= mix(1.0, 0.76, base_damp);
        weather_ao_mul *= mix(1.0, 0.68, base_damp);
        weather_rough_add += base_damp * 0.04;

        float ceil_smoke = smoothstep(1.82, 2.36, v_cutout_world_pos.y);
        col *= (1.0 - ceil_smoke * 0.15);
        weather_ao_mul *= (1.0 - ceil_smoke * 0.16);
    } else if (urban_weathering > 1.5) {
        // Interior Post-War Aging Mode (urban_weathering = 2.0):
        // Clean Fallout 2 neutral-grey plaster with smooth greyscale time-aging gradation (ZERO brown blotches or wiggly lines!)
        if (has_albedo_tex > 0.5) {
            vec2 uv_alt = uv * 0.43 + vec2(3.17, 5.89);
            float st_blend = smoothstep(0.25, 0.75, klaNoise2D(v_cutout_world_pos.xz * 0.16 + vec2(v_cutout_world_pos.y * 0.10)));
            col = mix(col, albedo_color.rgb * texture(albedo_tex, uv_alt).rgb, st_blend * 0.46);
        }
        float im1 = klaNoise2D(v_cutout_world_pos.xz * 0.14 + vec2(v_cutout_world_pos.y * 0.08));
        float im2 = klaNoise2D(v_cutout_world_pos.xz * 0.45 - vec2(v_cutout_world_pos.y * 0.22));
        float v_streak = klaNoise2D(vec2((v_cutout_world_pos.x - v_cutout_world_pos.z) * 1.15, v_cutout_world_pos.y * 0.14));
        float im = im1 * 0.55 + im2 * 0.25 + v_streak * 0.20;
        // Smooth pure greyscale gradation showing passage of time
        col *= mix(0.90, 1.07, im);

        // Subtle pure-greyscale rising floor shadow/damp & upper ceiling smoke gradation
        float base_h = 0.24 + 0.28 * im1;
        float base_damp = 1.0 - smoothstep(0.02, base_h, v_cutout_world_pos.y);
        col *= mix(1.0, 0.76, base_damp);
        weather_ao_mul *= mix(1.0, 0.68, base_damp);
        weather_rough_add += base_damp * 0.04;

        float ceil_smoke = smoothstep(1.82, 2.36, v_cutout_world_pos.y);
        col *= (1.0 - ceil_smoke * 0.15);
        weather_ao_mul *= (1.0 - ceil_smoke * 0.16);
        weather_rough_add += (im - 0.5) * 0.05;
    } else if (urban_weathering > 0.5) {
        // Non-repeating world-space macro weathering: localized grime blotches, ground splashback dust/damp, and cornice/sill rust drips!
        float macro1 = klaNoise2D(v_cutout_world_pos.xz * 0.13 + vec2(v_cutout_world_pos.y * 0.07));
        float macro2 = klaNoise2D(v_cutout_world_pos.xz * 0.42 - vec2(v_cutout_world_pos.y * 0.19));
        float macro = macro1 * 0.65 + macro2 * 0.35;
        col *= mix(0.82, 1.16, macro);

        // Lower ground splashback dirt & damp tide mark (y = 0..0.58m)
        float splash_h = 0.28 + 0.34 * macro1;
        float splash = 1.0 - smoothstep(0.02, splash_h, v_cutout_world_pos.y);
        col = mix(col, col * vec3(0.58, 0.52, 0.45) + vec3(0.032, 0.024, 0.016), splash * 0.62);
        weather_ao_mul *= mix(1.0, 0.66, splash);
        weather_rough_add += splash * 0.08;

        // Localized vertical rainwater/rust streaks below cornice (y = 1.65..2.46m)
        float drip_n = klaNoise2D(vec2((v_cutout_world_pos.x + v_cutout_world_pos.z) * 1.85, v_cutout_world_pos.y * 0.22));
        float cornice_band = smoothstep(1.55, 2.38, v_cutout_world_pos.y) * (1.0 - smoothstep(2.42, 2.56, v_cutout_world_pos.y));
        float rust_drip = smoothstep(0.64, 0.88, drip_n) * cornice_band;
        col = mix(col, vec3(0.16, 0.075, 0.042), rust_drip * 0.42);
        weather_ao_mul *= (1.0 - cornice_band * 0.18 - rust_drip * 0.20);
        weather_rough_add += (macro - 0.5) * 0.09 + rust_drip * 0.08;
    }
    ALBEDO = col;
    //DECAL_ALPHA_OUTPUT

    //DOUBLE_SIDED_FOLIAGE_GUARD

    if (has_normal_tex > 0.5) {
        NORMAL_MAP = texture(normal_tex, uv).rgb;
        NORMAL_MAP_DEPTH = (alpha_scissor_threshold > 0.001 ? normal_scale * 0.65 : normal_scale) * dec_nrm_fade;
    }
    ROUGHNESS = clamp((has_roughness_tex > 0.5 ? dot(texture(roughness_tex, uv), roughness_channel) * roughness_val : roughness_val) + weather_rough_add, 0.08, 0.99);
    METALLIC = has_metallic_tex > 0.5 ? dot(texture(metallic_tex, uv), metallic_channel) * metallic_val : metallic_val;
    SPECULAR = specular_val;
    if (has_ao_tex > 0.5 || urban_weathering > 0.5) {
        float base_ao = has_ao_tex > 0.5 ? dot(texture(ao_tex, uv), ao_channel) : 1.0;
        AO = base_ao * weather_ao_mul;
        AO_LIGHT_AFFECT = max(ao_light_affect, urban_weathering > 0.5 ? 0.62 : 0.0);
    }
}
";

    private const string WallCutoutDoubleSidedNormalGuard = @"
    // Double-sided foliage/bark cards (including NIF->glTF exports whose vertex normals disagree with
    // triangle winding, such as Yucca TrunkBark/FlowerBeard and DeadScrub/DeadA branches):
    // keep NORMAL in the camera-facing hemisphere so Forward+ SSAO never shoots rays behind the card
    // into solid depth and crushes ambient to pitch black, and add soft foliage backlight translucency.
    if (dot(NORMAL, VIEW) < 0.0) {
        NORMAL = -NORMAL;
        TANGENT = -TANGENT;
        BINORMAL = -BINORMAL;
    }
    vec3 world_up_view = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
    if (alpha_scissor_threshold > 0.001) {
        if (dot(NORMAL, world_up_view) < 0.18) {
            NORMAL = normalize(mix(NORMAL, world_up_view, 0.55));
        }
        BACKLIGHT = col * 0.45;
    } else {
        if (dot(NORMAL, world_up_view) < -0.15) {
            NORMAL = normalize(mix(NORMAL, world_up_view, 0.35));
        }
        BACKLIGHT = col * 0.12;
    }
";

    private static readonly string WallCutoutShaderBack =
        "shader_type spatial;\nrender_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;\n"
        + WallCutoutShaderBody.Replace("//DECAL_ALPHA_OUTPUT", "").Replace("//DOUBLE_SIDED_FOLIAGE_GUARD", "");
    private static readonly string WallCutoutShaderDoubleSided =
        "shader_type spatial;\nrender_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;\n"
        + WallCutoutShaderBody.Replace("//DECAL_ALPHA_OUTPUT", "").Replace("//DOUBLE_SIDED_FOLIAGE_GUARD", WallCutoutDoubleSidedNormalGuard);
    private static readonly string WallCutoutShaderDecalBlend =
        "shader_type spatial;\nrender_mode blend_mix, depth_draw_never, cull_back, diffuse_burley, specular_schlick_ggx;\n"
        + WallCutoutShaderBody
            .Replace("//DECAL_ALPHA_OUTPUT", "float dec_alpha = clamp(tex.a * albedo_color.a, 0.0, 1.0);\n    if (dec_alpha < 0.008) { discard; }\n    ALPHA = dec_alpha;\n    dec_nrm_fade = smoothstep(0.02, 0.25, dec_alpha);")
            .Replace("//DOUBLE_SIDED_FOLIAGE_GUARD", "");

    private Shader? _wallCutoutShaderBack;
    private Shader? _wallCutoutShaderDouble;
    private Shader? _wallCutoutShaderDecal;
    private readonly Dictionary<ulong, ShaderMaterial> _cutoutMaterialCache = new();
    private readonly List<ShaderMaterial> _cutoutMaterials = new();
    private readonly Dictionary<ulong, Mesh> _cutoutMeshCache = new();
    private bool _lastCutoutActive;
    private Vector3 _lastCutoutPlayerPos, _lastCutoutCamDir, _lastCutoutCamRight, _lastCutoutCamUp;

    private static Vector4 ChannelMask(BaseMaterial3D.TextureChannel channel) => channel switch
    {
        BaseMaterial3D.TextureChannel.Green => new Vector4(0f, 1f, 0f, 0f),
        BaseMaterial3D.TextureChannel.Blue => new Vector4(0f, 0f, 1f, 0f),
        BaseMaterial3D.TextureChannel.Alpha => new Vector4(0f, 0f, 0f, 1f),
        _ => new Vector4(1f, 0f, 0f, 0f)
    };

    private ShaderMaterial? GetOrCreateWallCutoutMaterial(Material? source)
    {
        if (source is not BaseMaterial3D std) return null;
        bool isDecalBlend = std.HasMeta("decal_blend") && std.GetMeta("decal_blend").AsBool();
        // Skip transparent/additive FX materials (flames, smoke, glass, water) unless marked as a wall-mounted feathered decal!
        if (!isDecalBlend && (std.Transparency is BaseMaterial3D.TransparencyEnum.Alpha or BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass
            || std.ShadingMode == BaseMaterial3D.ShadingModeEnum.Unshaded))
            return null;

        ulong id = std.GetInstanceId();
        if (_cutoutMaterialCache.TryGetValue(id, out ShaderMaterial? cached) && IsInstanceValid(cached))
            return cached;

        _wallCutoutShaderBack ??= _resources.Own(new Shader { Code = WallCutoutShaderBack });
        _wallCutoutShaderDouble ??= _resources.Own(new Shader { Code = WallCutoutShaderDoubleSided });
        _wallCutoutShaderDecal ??= _resources.Own(new Shader { Code = WallCutoutShaderDecalBlend });

        Shader shader = isDecalBlend
            ? _wallCutoutShaderDecal
            : (std.CullMode == BaseMaterial3D.CullModeEnum.Disabled ? _wallCutoutShaderDouble : _wallCutoutShaderBack);
        var mat = _resources.Own(new ShaderMaterial { Shader = shader });
        mat.SetShaderParameter("albedo_color", std.AlbedoColor);
        mat.SetShaderParameter("use_vertex_color", std.VertexColorUseAsAlbedo ? 1f : 0f);
        mat.SetShaderParameter("uv_scale", new Vector2(std.Uv1Scale.X, std.Uv1Scale.Y));
        mat.SetShaderParameter("uv_offset", new Vector2(std.Uv1Offset.X, std.Uv1Offset.Y));
        if (std.AlbedoTexture != null)
        {
            mat.SetShaderParameter("has_albedo_tex", 1f);
            mat.SetShaderParameter("albedo_tex", std.AlbedoTexture);
        }
        if (std.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor)
            mat.SetShaderParameter("alpha_scissor_threshold", std.AlphaScissorThreshold);
        if (std.NormalEnabled && std.NormalTexture != null)
        {
            mat.SetShaderParameter("has_normal_tex", 1f);
            mat.SetShaderParameter("normal_tex", std.NormalTexture);
            mat.SetShaderParameter("normal_scale", std.NormalScale);
        }
        mat.SetShaderParameter("roughness_val", std.Roughness);
        mat.SetShaderParameter("metallic_val", std.Metallic);
        mat.SetShaderParameter("specular_val", std.MetallicSpecular);
        if (std is OrmMaterial3D ormMat && ormMat.OrmTexture != null)
        {
            mat.SetShaderParameter("has_ao_tex", 1f);
            mat.SetShaderParameter("ao_tex", ormMat.OrmTexture);
            mat.SetShaderParameter("ao_channel", new Vector4(1f, 0f, 0f, 0f));
            mat.SetShaderParameter("ao_light_affect", std.AOLightAffect);
            mat.SetShaderParameter("has_roughness_tex", 1f);
            mat.SetShaderParameter("roughness_tex", ormMat.OrmTexture);
            mat.SetShaderParameter("roughness_channel", new Vector4(0f, 1f, 0f, 0f));
            mat.SetShaderParameter("has_metallic_tex", 1f);
            mat.SetShaderParameter("metallic_tex", ormMat.OrmTexture);
            mat.SetShaderParameter("metallic_channel", new Vector4(0f, 0f, 1f, 0f));
        }
        else if (std is StandardMaterial3D sMat)
        {
            if (sMat.RoughnessTexture != null)
            {
                mat.SetShaderParameter("has_roughness_tex", 1f);
                mat.SetShaderParameter("roughness_tex", sMat.RoughnessTexture);
                mat.SetShaderParameter("roughness_channel", ChannelMask(sMat.RoughnessTextureChannel));
            }
            if (sMat.MetallicTexture != null)
            {
                mat.SetShaderParameter("has_metallic_tex", 1f);
                mat.SetShaderParameter("metallic_tex", sMat.MetallicTexture);
                mat.SetShaderParameter("metallic_channel", ChannelMask(sMat.MetallicTextureChannel));
            }
            if (sMat.AOEnabled && sMat.AOTexture != null)
            {
                mat.SetShaderParameter("has_ao_tex", 1f);
                mat.SetShaderParameter("ao_tex", sMat.AOTexture);
                mat.SetShaderParameter("ao_channel", ChannelMask(sMat.AOTextureChannel));
                mat.SetShaderParameter("ao_light_affect", sMat.AOLightAffect);
            }
        }
        if (std.HasMeta("urban_weathering"))
            mat.SetShaderParameter("urban_weathering", (float)std.GetMeta("urban_weathering").AsDouble());

        // Seed with current camera/player cutout state so freshly built meshes match immediately.
        mat.SetShaderParameter("cutout_active", _lastCutoutActive ? 1f : 0f);
        mat.SetShaderParameter("cutout_player_pos", _lastCutoutPlayerPos);
        mat.SetShaderParameter("cutout_cam_dir", _lastCutoutCamDir);
        mat.SetShaderParameter("cutout_cam_right", _lastCutoutCamRight);
        mat.SetShaderParameter("cutout_cam_up", _lastCutoutCamUp);

        _cutoutMaterialCache[id] = mat;
        _cutoutMaterials.Add(mat);
        return mat;
    }

    private void ApplyWallCutoutToMesh(MeshInstance3D meshInst)
    {
        if (!IsInstanceValid(meshInst) || meshInst.Mesh == null) return;
        if (meshInst.MaterialOverride != null)
        {
            if (GetOrCreateWallCutoutMaterial(meshInst.MaterialOverride) is { } over)
                meshInst.MaterialOverride = over;
            return;
        }
        int count = meshInst.Mesh.GetSurfaceCount();
        for (int i = 0; i < count; i++)
        {
            Material? surfaceMat = meshInst.GetSurfaceOverrideMaterial(i) ?? meshInst.Mesh.SurfaceGetMaterial(i);
            if (GetOrCreateWallCutoutMaterial(surfaceMat) is { } cutout)
                meshInst.SetSurfaceOverrideMaterial(i, cutout);
        }
    }

    private void ApplyWallCutoutToNode(Node root)
    {
        if (!IsInstanceValid(root)) return;
        if (root is MeshInstance3D direct) ApplyWallCutoutToMesh(direct);
        foreach (Node child in root.GetChildren())
            ApplyWallCutoutToNode(child);
    }

    private void ApplyWallCutoutToMultiMesh(MultiMeshInstance3D mmInst)
    {
        if (!IsInstanceValid(mmInst) || mmInst.Multimesh?.Mesh is not { } mesh) return;
        if (mmInst.MaterialOverride != null)
        {
            if (GetOrCreateWallCutoutMaterial(mmInst.MaterialOverride) is { } over)
                mmInst.MaterialOverride = over;
            return;
        }
        int count = mesh.GetSurfaceCount();
        if (count == 0) return;
        if (count == 1)
        {
            if (GetOrCreateWallCutoutMaterial(mesh.SurfaceGetMaterial(0)) is { } single)
                mmInst.MaterialOverride = single;
            return;
        }
        ulong meshId = mesh.GetInstanceId();
        if (!_cutoutMeshCache.TryGetValue(meshId, out Mesh? converted) || !IsInstanceValid(converted))
        {
            converted = _resources.Own((Mesh)mesh.Duplicate(false));
            bool changed = false;
            for (int i = 0; i < count; i++)
            {
                if (GetOrCreateWallCutoutMaterial(converted.SurfaceGetMaterial(i)) is { } cutout)
                {
                    converted.SurfaceSetMaterial(i, cutout);
                    changed = true;
                }
            }
            if (!changed) return;
            _cutoutMeshCache[meshId] = converted;
        }
        mmInst.Multimesh.Mesh = converted;
    }

    private void UpdateWallCutoutUniforms(bool active)
    {
        Vector3 basePos = _playerRig != null && IsInstanceValid(_playerRig.Model)
            ? _playerRig.Model.GlobalPosition
            : (_walkerNode != null && IsInstanceValid(_walkerNode) ? _walkerNode.Position : Vector3.Zero);
        Vector3 playerPos = basePos + new Vector3(0f, 0.95f, 0f);
        Basis camBasis = _camera.GlobalTransform.Basis;
        Vector3 camDir = camBasis.Z.Normalized();
        Vector3 camRight = camBasis.X.Normalized();
        Vector3 camUp = camBasis.Y.Normalized();

        if (active == _lastCutoutActive
            && (!active || (playerPos.IsEqualApprox(_lastCutoutPlayerPos)
                && camDir.IsEqualApprox(_lastCutoutCamDir)
                && camRight.IsEqualApprox(_lastCutoutCamRight)
                && camUp.IsEqualApprox(_lastCutoutCamUp))))
            return;

        _lastCutoutActive = active;
        _lastCutoutPlayerPos = playerPos;
        _lastCutoutCamDir = camDir;
        _lastCutoutCamRight = camRight;
        _lastCutoutCamUp = camUp;

        float flag = active ? 1f : 0f;
        for (int i = _cutoutMaterials.Count - 1; i >= 0; i--)
        {
            ShaderMaterial mat = _cutoutMaterials[i];
            if (!IsInstanceValid(mat)) { _cutoutMaterials.RemoveAt(i); continue; }
            mat.SetShaderParameter("cutout_active", flag);
            if (active)
            {
                mat.SetShaderParameter("cutout_player_pos", playerPos);
                mat.SetShaderParameter("cutout_cam_dir", camDir);
                mat.SetShaderParameter("cutout_cam_right", camRight);
                mat.SetShaderParameter("cutout_cam_up", camUp);
            }
        }
    }

    private void ClearWallCutoutCache()
    {
        _cutoutMaterialCache.Clear();
        _cutoutMaterials.Clear();
        _cutoutMeshCache.Clear();
        _wallCutoutShaderBack = null;
        _wallCutoutShaderDouble = null;
        _lastCutoutActive = false;
    }
}
