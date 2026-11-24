using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Seamless continuous 5-layer PBR ground for Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9):
/// Oregon frontier dry dirt (base), weathered cracked asphalt roads (R), pre-war concrete sidewalk
/// slabs with expansion joints (G), dark tilled garden soil furrows (B), and weathered dark wooden
/// interior floorboards (A), plus a wide outer dirt skirt. Cleanly yields to [O] original floor tiles
/// and [P] provisional mode.
/// </summary>
public partial class TemplePreview
{
    private const string KlamathTerrainShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D splat_map : filter_linear, repeat_disable;
uniform sampler2DArray albedo_layers : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray normal_layers : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray orm_layers : filter_linear_mipmap_anisotropic, repeat_enable;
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
    // Subtle organic jitter on dirt/asphalt/garden edges; keep interior wood & sidewalks tight
    float n1 = k_vnoise(v_world_pos.xz * 0.55) - 0.5;
    float n2 = k_vnoise(v_world_pos.xz * 1.45 + 9.2) - 0.5;
    vec4 raw_splat = texture(splat_map, clamp(UV, vec2(0.001), vec2(0.999)));
    vec4 jit_splat = texture(splat_map, clamp(UV + vec2(n1, n2) * 0.0038, vec2(0.001), vec2(0.999)));

    float w_wood = smoothstep(0.32, 0.72, raw_splat.a);
    float w_sidewalk = smoothstep(0.28, 0.68, raw_splat.g) * (1.0 - w_wood);
    float w_asphalt = smoothstep(0.18, 0.62, jit_splat.r) * (1.0 - w_wood) * (1.0 - w_sidewalk);
    float w_garden = smoothstep(0.20, 0.62, jit_splat.b) * (1.0 - w_wood) * (1.0 - w_sidewalk) * (1.0 - w_asphalt);
    float w_dirt = max(0.0, 1.0 - (w_wood + w_sidewalk + w_asphalt + w_garden));

    vec2 uv = v_world_pos.xz * world_uv_scale;
    float macro = k_fbm(v_world_pos.xz * 0.14);
    float micro = k_fbm(v_world_pos.xz * 1.85);

    // Sample Arroyo seamless 1024px base layers and re-grade for Oregon frontier Klamath palette
    vec3 dirt_tex = texture(albedo_layers, vec3(uv, 0.0)).rgb;
    vec3 path_tex = texture(albedo_layers, vec3(uv * 1.25, 1.0)).rgb;
    vec3 gard_tex = texture(albedo_layers, vec3(uv * 1.15, 2.0)).rgb;
    vec3 rock_tex = texture(albedo_layers, vec3(uv * 1.10, 3.0)).rgb;

    vec3 n_dirt = texture(normal_layers, vec3(uv, 0.0)).rgb * 2.0 - 1.0;
    vec3 n_rock = texture(normal_layers, vec3(uv * 1.10, 3.0)).rgb * 2.0 - 1.0;
    vec3 n_gard = texture(normal_layers, vec3(uv * 1.15, 2.0)).rgb * 2.0 - 1.0;

    // 0. Oregon Frontier Dirt (rich dusty brown-taupe earth matching kladwtwn.map)
    vec3 dirt_col = mix(dirt_tex, path_tex, 0.35) * vec3(0.56, 0.50, 0.43) * mix(0.82, 1.12, macro);

    // 1. Weathered Pre-War Cracked Asphalt Road (dark charcoal black-grey with subtle dust in crevices)
    float crack_f = abs(k_fbm(v_world_pos.xz * 0.85) - 0.50);
    float asphalt_crack = smoothstep(0.042, 0.008, crack_f);
    float road_dust = smoothstep(0.55, 0.88, macro) * 0.12;
    vec3 asphalt_col = mix(vec3(0.028, 0.030, 0.034), vec3(0.054, 0.056, 0.058), micro) * (0.78 + 0.42 * rock_tex.g);
    asphalt_col = mix(asphalt_col, dirt_col * 0.48, road_dust + asphalt_crack * 0.24);
    asphalt_col *= (1.0 - asphalt_crack * 0.42);

    // 2. Pre-War Concrete Sidewalk Slabs (weathered medium-dark cool slate concrete with subtle expansion seams)
    vec2 slab_uv = fract(v_world_pos.xz / vec2(1.73205, 2.0));
    float seam_x = smoothstep(0.036, 0.008, min(slab_uv.x, 1.0 - slab_uv.x));
    float seam_z = smoothstep(0.030, 0.007, min(slab_uv.y, 1.0 - slab_uv.y));
    float slab_seam = max(seam_x, seam_z);
    float slab_id = k_hash21(floor(v_world_pos.xz / vec2(1.73205, 2.0)));
    vec3 sidewalk_col = vec3(0.095, 0.100, 0.108) * mix(0.86, 1.10, slab_id) * (0.78 + 0.42 * rock_tex.r);
    sidewalk_col = mix(sidewalk_col, dirt_col * 0.50, smoothstep(0.60, 0.88, macro) * 0.16);
    sidewalk_col *= (1.0 - slab_seam * 0.36);

    // 3. Tilled Dark Garden Soil (hoed rows matching Klamath central garden & cornfields)
    float furrow = sin(v_world_pos.x * 8.5 + k_vnoise(v_world_pos.xz * 1.4) * 1.8) * 0.5 + 0.5;
    vec3 garden_col = gard_tex * vec3(0.44, 0.39, 0.32) * mix(0.74, 1.14, furrow);

    // 4. Dark Interior Wood Plank Floorboards (aged dark walnut Buckner / Golden Gecko / Bathhouse floors)
    vec2 plank_coord = v_world_pos.xz * vec2(1.0 / 0.24, 1.0 / 1.45);
    float plank_row = floor(plank_coord.x);
    float plank_j = floor(plank_coord.y + k_hash21(vec2(plank_row, 3.1)) * 1.7);
    float plank_var = k_hash21(vec2(plank_row, plank_j));
    float plank_edge_x = smoothstep(0.09, 0.02, min(fract(plank_coord.x), 1.0 - fract(plank_coord.x)));
    float plank_edge_y = smoothstep(0.025, 0.005, min(fract(plank_coord.y + k_hash21(vec2(plank_row, 3.1)) * 1.7), 1.0 - fract(plank_coord.y + k_hash21(vec2(plank_row, 3.1)) * 1.7)));
    float wood_grain = k_vnoise(vec2(v_world_pos.x * 26.0, v_world_pos.z * 3.8 + plank_var * 9.0));
    vec3 wood_col = mix(vec3(0.082, 0.058, 0.040), vec3(0.140, 0.098, 0.068), wood_grain * 0.6 + plank_var * 0.4);
    wood_col *= (1.0 - max(plank_edge_x * 0.55, plank_edge_y * 0.40));

    vec3 albedo = dirt_col * w_dirt
        + asphalt_col * w_asphalt
        + sidewalk_col * w_sidewalk
        + garden_col * w_garden
        + wood_col * w_wood;

    vec3 norm = normalize(
        n_dirt * (w_dirt + w_wood * 0.35)
        + n_rock * (w_asphalt + w_sidewalk)
        + n_gard * w_garden
        + vec3(0.0, 0.0, 0.65 * w_wood));

    float rough = 0.92 * w_dirt + 0.86 * w_asphalt + 0.84 * w_sidewalk + 0.94 * w_garden + 0.78 * w_wood;
    float ao = 1.0 - slab_seam * 0.28 * w_sidewalk - asphalt_crack * 0.25 * w_asphalt - plank_edge_x * 0.22 * w_wood;

    ALBEDO = albedo;
    NORMAL_MAP = norm * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = 0.85;
    ROUGHNESS = clamp(rough, 0.68, 0.98);
    AO = clamp(ao, 0.45, 1.0);
    METALLIC = 0.0;
}
";

    private Shader? _klamathTerrainShader;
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

        var mat = _worldResources.Own(new ShaderMaterial { Shader = _klamathTerrainShader });
        mat.SetShaderParameter("splat_map", splatTex);
        mat.SetShaderParameter("albedo_layers", _arroyoTerrainAlbedoArray!);
        mat.SetShaderParameter("normal_layers", _arroyoTerrainNormalArray!);
        mat.SetShaderParameter("orm_layers", _arroyoTerrainOrmArray!);
        mat.SetShaderParameter("world_uv_scale", 0.24f);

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
            AlbedoColor = new Color("4c4338"),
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

        GD.Print($"KLAMATH_TERRAIN_OK: {_klamathTerrainPlan.TileCount} floor tiles, {_klamathTerrainPlan.RoofTileCount} roof tiles across {_klamathTerrainPlan.RoofClusters.Length} buildings.");
    }
}
