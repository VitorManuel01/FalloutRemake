using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Shaded continuous 3D PBR terrain for Arroyo exterior maps (<c>arvillag.map</c> Map 4, <c>arbridge.map</c> Map 5,
/// <c>argarden.map</c> Map 35) built from <see cref="ArroyoTerrainPlan"/> + 5 seamless Mojave PBR texture layers packed
/// into <see cref="Texture2DArray"/>s (4 samplers total). Cleanly yields to <c>[O]</c> original floor tiles and
/// <c>[P]</c> provisional comparison mode without touching Map 3 or Map 126.
/// </summary>
public partial class TemplePreview
{
    private const string ArroyoTerrainDir = "res://Assets/Arroyo/Terrain/";
    private static readonly string[] ArroyoTerrainStems =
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
uniform float world_uv_scale = 0.24;
uniform float normal_strength = 0.85;

varying vec3 v_world_pos;
varying vec3 v_world_normal;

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

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
    // Organic edge perturbation so biome transitions break up Fallout 2's square tile boundaries naturally.
    float edge_n1 = value_noise(v_world_pos.xz * 0.45) - 0.5;
    float edge_n2 = value_noise(v_world_pos.xz * 1.15 + 17.3) - 0.5;
    vec2 jitter_uv = UV + vec2(edge_n1, edge_n2) * 0.0045;
    vec4 splat = texture(splat_map, clamp(jitter_uv, vec2(0.001), vec2(0.999)));

    // Steep canyon slopes & deep chasm floor automatically transition into shadowed cliff rock.
    float slope_rock = smoothstep(0.92, 0.55, v_world_normal.y);
    float depth_chasm = smoothstep(-0.25, -3.2, v_world_pos.y);
    float w_chasm = clamp(max(splat.a, max(slope_rock * 0.9, depth_chasm)), 0.0, 1.0);
    float rem = max(0.0, 1.0 - w_chasm);

    float w_path = splat.r * rem;
    float w_garden = splat.g * rem;
    float w_rocky = splat.b * rem;
    float sum_rgb = w_path + w_garden + w_rocky;
    if (sum_rgb > rem && sum_rgb > 0.0001) {
        float norm_f = rem / sum_rgb;
        w_path *= norm_f;
        w_garden *= norm_f;
        w_rocky *= norm_f;
    }
    float w_desert = max(0.0, rem - (w_path + w_garden + w_rocky));

    vec2 uv = v_world_pos.xz * world_uv_scale;
    // Secondary rotated macro blend breaks up distant desert tiling seamlessly.
    vec2 uv_macro = mat2(vec2(0.866, -0.5), vec2(0.5, 0.866)) * (v_world_pos.xz * 0.095);

    vec3 a0 = mix(texture(albedo_layers, vec3(uv, 0.0)).rgb, texture(albedo_layers, vec3(uv_macro, 0.0)).rgb, 0.28);
    vec3 a1 = texture(albedo_layers, vec3(uv, 1.0)).rgb;
    vec3 a2 = texture(albedo_layers, vec3(uv, 2.0)).rgb;
    vec3 a3 = texture(albedo_layers, vec3(uv, 3.0)).rgb;
    vec3 a4 = texture(albedo_layers, vec3(uv * 0.85, 4.0)).rgb;

    vec3 albedo = a0 * w_desert + a1 * w_path + a2 * w_garden + a3 * w_rocky + a4 * w_chasm;

    // Warm Mojave earth balance + gentle macro sun-baked color variation + canyon depth darkening.
    float macro_tone = 0.91 + 0.16 * value_noise(v_world_pos.xz * 0.075);
    float chasm_ao = mix(1.0, 0.36, smoothstep(-0.3, -5.2, v_world_pos.y));
    albedo *= vec3(1.06, 0.98, 0.88) * macro_tone * chasm_ao;

    vec3 n0 = texture(normal_layers, vec3(uv, 0.0)).rgb;
    vec3 n1 = texture(normal_layers, vec3(uv, 1.0)).rgb;
    vec3 n2 = texture(normal_layers, vec3(uv, 2.0)).rgb;
    vec3 n3 = texture(normal_layers, vec3(uv, 3.0)).rgb;
    vec3 n4 = texture(normal_layers, vec3(uv * 0.85, 4.0)).rgb;
    vec3 norm_blend = normalize((n0 * w_desert + n1 * w_path + n2 * w_garden + n3 * w_rocky + n4 * w_chasm) * 2.0 - 1.0);

    vec3 orm0 = texture(orm_layers, vec3(uv, 0.0)).rgb;
    vec3 orm1 = texture(orm_layers, vec3(uv, 1.0)).rgb;
    vec3 orm2 = texture(orm_layers, vec3(uv, 2.0)).rgb;
    vec3 orm3 = texture(orm_layers, vec3(uv, 3.0)).rgb;
    vec3 orm4 = texture(orm_layers, vec3(uv * 0.85, 4.0)).rgb;
    vec3 orm = orm0 * w_desert + orm1 * w_path + orm2 * w_garden + orm3 * w_rocky + orm4 * w_chasm;

    ALBEDO = albedo;
    NORMAL_MAP = norm_blend * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = normal_strength;
    AO = clamp(orm.r * chasm_ao, 0.25, 1.0);
    ROUGHNESS = clamp(orm.g, 0.74, 0.97);
    METALLIC = 0.0;
}
";

    private Shader? _arroyoTerrainShader;
    private Texture2DArray? _arroyoTerrainAlbedoArray;
    private Texture2DArray? _arroyoTerrainNormalArray;
    private Texture2DArray? _arroyoTerrainOrmArray;
    private bool _arroyoTerrainTexturesTried;
    private MeshInstance3D? _arroyoTerrain;
    private ArroyoTerrainPlan? _arroyoTerrainPlan;

    private bool EnsureArroyoTerrainTextures()
    {
        if (_arroyoTerrainTexturesTried)
            return _arroyoTerrainAlbedoArray != null && _arroyoTerrainNormalArray != null && _arroyoTerrainOrmArray != null;
        _arroyoTerrainTexturesTried = true;

        _arroyoTerrainAlbedoArray = LoadTerrainLayerArray("_albedo.png", "albedo");
        _arroyoTerrainNormalArray = LoadTerrainLayerArray("_normal.png", "normal");
        _arroyoTerrainOrmArray = LoadTerrainLayerArray("_orm.png", "orm");
        if (_arroyoTerrainAlbedoArray == null || _arroyoTerrainNormalArray == null || _arroyoTerrainOrmArray == null)
        {
            GD.Print("ARROYO_TERRAIN_TEXTURES_UNAVAILABLE: falling back to shaded tile floor.");
            return false;
        }
        _arroyoTerrainShader = _resources.Own(new Shader { Code = ArroyoTerrainShaderCode });
        GD.Print($"ARROYO_TERRAIN_PBR_READY: {ArroyoTerrainStems.Length} seamless Mojave PBR layers loaded into Texture2DArrays.");
        return true;
    }

    private Texture2DArray? LoadTerrainLayerArray(string suffix, string label)
    {
        const int targetSize = 512;
        var slices = new Godot.Collections.Array<Image>();
        var owned = new List<Image>();
        try
        {
            foreach (string stem in ArroyoTerrainStems)
            {
                string path = ArroyoTerrainDir + stem + suffix;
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
        if (_layout == null || _campaign == null || !ArroyoSceneryCatalog.IsArroyoExteriorMap(_campaign.CurrentMap))
            return;
        if (!EnsureArroyoTerrainTextures() || _arroyoTerrainShader == null)
            return;

        ArroyoTerrainPlan plan = ArroyoTerrainBuilder.Build(
            _campaign.CurrentMap,
            _layout.Floors,
            _layout.Origin,
            tileId => ArtName("art/tiles/tiles.lst", tileId));
        if (plan.Indices.Length == 0) return;

        int vertCount = plan.Positions.Length / 3;
        var verts = new Vector3[vertCount];
        var norms = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        for (int i = 0; i < vertCount; i++)
        {
            verts[i] = new Vector3(plan.Positions[i * 3], plan.Positions[i * 3 + 1], plan.Positions[i * 3 + 2]);
            norms[i] = new Vector3(plan.Normals[i * 3], plan.Normals[i * 3 + 1], plan.Normals[i * 3 + 2]);
            uvs[i] = new Vector2(plan.SplatUvs[i * 2], plan.SplatUvs[i * 2 + 1]);
        }

        using var resources = new ResourceScope();
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Tangent] = plan.Tangents;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = plan.Indices;

        var mesh = resources.Own(new ArrayMesh());
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

        using var splatImg = Image.CreateFromData(plan.SplatWidth, plan.SplatHeight, false, Image.Format.Rgba8, plan.SplatRgba);
        var splatTex = resources.Own(ImageTexture.CreateFromImage(splatImg));

        var mat = resources.Own(new ShaderMaterial { Shader = _arroyoTerrainShader });
        mat.SetShaderParameter("splat_map", splatTex);
        mat.SetShaderParameter("albedo_layers", _arroyoTerrainAlbedoArray!);
        mat.SetShaderParameter("normal_layers", _arroyoTerrainNormalArray!);
        mat.SetShaderParameter("orm_layers", _arroyoTerrainOrmArray!);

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
        _world.AddChild(node);
        _arroyoTerrain = node;
        _arroyoTerrainPlan = plan;
        ApplyFloorVisibility();
        GD.Print($"ARROYO_TERRAIN_READY: map {plan.MapId}; {plan.TileCount} floor cells stitched into {vertCount} shared vertices ({plan.ChasmTileCount} chasm tiles, {plan.SunkenVertexCount} sunken gorge vertices).");
    }

    private bool ArroyoTerrainActive => _arroyoTerrain != null && IsInstanceValid(_arroyoTerrain) && ArchitectureActive && !_useOriginalFloor;
}
