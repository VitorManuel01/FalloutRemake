using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Full 3D presentation layer for Klamath Canyon (<c>maps/klacanyn.map</c>, Map 48 — Crashed Vertibird):
/// <list type="bullet">
///   <item>High-resolution 4x4-per-tile sculpted 3D Oregon frontier canyon earth mesh with natural undulations,
///   depressed worn dirt trails, raised rocky talus embankments under every boulder cairn &amp; cliff foot,
///   and a physical 3D Vertibird crash crater bowl, plowed horseshoe impact berm, and scorched skid trench;</item>
///   <item>Hero Crashed Classic Enclave VB-02 Vertibird (<c>Kla_Canyon_VertibirdCrashed.glb</c>) replacing
///   <c>VERTI10..18.FRM</c> with authentic 6-blade yellow-tipped rotors (intact NW star, crumpled/snapped SE rotor),
///   smashed nose cables &amp; scorched hull shrapnel while preserving all 6 original <see cref="StaticBody3D"/> picking
///   volumes and original <c>pro_scen.msg</c> text (<c>169700</c>);</item>
///   <item>Two-tier stratified Project Mojave NW canyon escarpment (<c>mount01..06</c> / <c>mnta..c</c>) with dark
///   upper-left canyon cleft, talus boulders, and perched golden rim grass;</item>
///   <item>GPU-instanced dense slender dark Oregon canyon forest (<c>TREE7/8/9</c>, <c>tree1/5</c>), stacked rounded
///   canyon boulder cairns (<c>rock07..10</c>), scattered cobbles (<c>roks*</c>), pebbles (<c>eggs*</c>), lush deep-green
///   shrubs (<c>MARYJ01/02</c>), tall golden canyon bunchgrass (<c>weed01..04/24..26</c>), petrified wood (<c>weed09</c>),
///   sick wild corn (<c>CORN6</c>), classic Fallout visceral blood pools under both dead Enclave Power Armor soldiers,
///   and seamless outer perimeter woodland extending beyond the map scroll blockers.</item>
/// </list>
/// Strictly visual: zero collision bodies added and zero <c>_bodies[key].Position</c> mutations.
/// </summary>
public partial class TemplePreview
{
    private const string KlamathCanyonTerrainShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2DArray albedo_layers : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray normal_layers : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray orm_layers : filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D rubble_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_orm : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform float world_uv_scale = 0.34;
uniform sampler2D authored_splat_map : filter_linear, repeat_disable;
uniform vec4 authored_splat_bounds = vec4(-50.0, -50.0, 50.0, 50.0);
uniform float use_authored_splat = 0.0;

varying vec3 v_world_pos;
varying vec3 v_world_nrm;
varying vec4 v_vcol; // R=CoarseGravel/Talus, G=ForestFloor, B=CrashScorch, A=SmoothTrailDust

float kc_hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

float kc_vnoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(kc_hash21(i), kc_hash21(i + vec2(1.0, 0.0)), f.x),
        mix(kc_hash21(i + vec2(0.0, 1.0)), kc_hash21(i + vec2(1.0, 1.0)), f.x),
        f.y);
}

float kc_fbm(vec2 p) {
    float v = 0.0;
    float a = 0.54;
    mat2 rot = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
    for (int i = 0; i < 3; i++) {
        v += a * kc_vnoise(p);
        p = rot * p * 2.04 + vec2(11.3, 7.7);
        a *= 0.46;
    }
    return v;
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_nrm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    v_vcol = COLOR;
}

void fragment() {
    vec2 wp = v_world_pos.xz;
    float wy = v_world_pos.y;
    vec2 uv = wp * world_uv_scale;
    mat2 rot_uv = mat2(vec2(0.866, 0.500), vec2(-0.500, 0.866));
    vec2 uv_macro = (rot_uv * wp) * 0.105;

    float macro = kc_fbm(wp * 0.12);
    float mid_n = kc_fbm(wp * 0.48 + vec2(4.1, 8.7));
    float micro_peb = kc_vnoise(wp * 7.8) * 0.6 + kc_vnoise(wp * 16.4 + 3.1) * 0.4;
    float fine_grit = (micro_peb - 0.5) * 0.22;
    float slope = clamp(1.0 - v_world_nrm.y, 0.0, 1.0);

    // Base Klamath Frontier Canyon Earth (warm dry dusty ochre-brown matching FO2 KLACANYN!)
    vec3 a_desert = mix(
        texture(albedo_layers, vec3(uv, 0.0)).rgb,
        texture(albedo_layers, vec3(uv_macro, 0.0)).rgb,
        0.30);
    vec3 a_path = texture(albedo_layers, vec3(uv * 1.15, 1.0)).rgb;
    vec3 a_rock = texture(albedo_layers, vec3(uv * 1.25, 3.0)).rgb;
    vec3 a_rub = mix(
        texture(rubble_albedo, wp * 0.64).rgb,
        texture(rubble_albedo, (rot_uv * wp) * 0.36).rgb,
        0.38);

    vec3 n_dirt = texture(normal_layers, vec3(uv, 0.0)).rgb * 2.0 - 1.0;
    vec3 n_path = texture(normal_layers, vec3(uv * 1.15, 1.0)).rgb * 2.0 - 1.0;
    vec3 n_rock = texture(normal_layers, vec3(uv * 1.25, 3.0)).rgb * 2.0 - 1.0;
    vec3 n_rub = texture(rubble_normal, wp * 0.64).rgb * 2.0 - 1.0;

    vec3 orm_dirt = texture(orm_layers, vec3(uv, 0.0)).rgb;
    vec3 orm_rock = texture(orm_layers, vec3(uv * 1.25, 3.0)).rgb;
    vec3 orm_rub = texture(rubble_orm, wp * 0.64).rgb;

    vec3 raw_earth = mix(a_desert, a_path, 0.45);
    float luma = dot(raw_earth, vec3(0.2126, 0.7152, 0.0722));
    vec3 earth_desat = mix(raw_earth, vec3(luma), 0.45);

    // 1) Smooth worn sunlit canyon trails & Vertibird clearing (edg5* — dusty compact ochre-brown dirt!)
    vec3 col = earth_desat * vec3(0.47, 0.41, 0.35) * mix(0.85, 1.14, macro) * (1.0 + fine_grit * 0.55);
    vec3 nrm = normalize(mix(n_dirt, n_path, 0.42));
    float rough = clamp(orm_dirt.g * 0.90 + 0.14, 0.84, 0.98);
    float ao = clamp(orm_dirt.r, 0.58, 1.0);

    float w_trail = clamp(v_vcol.a * (0.76 + 0.24 * mid_n), 0.0, 1.0);
    vec3 trail_col = earth_desat * vec3(0.53, 0.45, 0.35) * mix(0.90, 1.10, macro);
    col = mix(col, trail_col, w_trail * 0.78);

    // 2) Coarse pebble-strewn gravelly canyon earth (edg1..4* off-trail + boulder talus + cliff toe!)
    // Warm earthy grey-umber rubble & pebbles — ZERO cool blue-grey tint!
    float w_rock = clamp(v_vcol.r * (0.78 + 0.34 * mid_n) + smoothstep(0.05, 0.24, slope) * 0.85, 0.0, 1.0);
    float rub_luma = dot(a_rub, vec3(0.2126, 0.7152, 0.0722));
    vec3 warm_rub = mix(a_rub, vec3(rub_luma), 0.56) * vec3(0.67, 0.58, 0.47);
    float rock_luma = dot(a_rock, vec3(0.2126, 0.7152, 0.0722));
    vec3 warm_rock = mix(a_rock, vec3(rock_luma), 0.50) * vec3(0.45, 0.39, 0.32);
    // Crisp high-contrast dark pebble flecks mimicking FO2 edg1..4* rocky canyon soil!
    float peb_contrast = mix(0.70, 1.30, smoothstep(0.26, 0.74, micro_peb));
    vec3 gravel_col = mix(warm_rock, warm_rub, 0.64) * mix(0.84, 1.15, macro) * peb_contrast;
    col = mix(col, gravel_col, w_rock * 0.88);
    nrm = normalize(mix(nrm, mix(n_rock, n_rub, 0.62), w_rock * 0.86));
    rough = mix(rough, clamp(mix(orm_rock.g, orm_rub.g, 0.55) + 0.08, 0.85, 0.99), w_rock * 0.82);
    ao = mix(ao, clamp(orm_rub.r * mix(0.78, 1.05, micro_peb), 0.42, 1.0), w_rock * 0.78);

    // 3) Oregon woodland floor under dense dark canyon trees (richer darker dry needle/twig earth)
    float w_forest = clamp(v_vcol.g * (0.68 + 0.42 * mid_n), 0.0, 1.0);
    vec3 forest_col = col * vec3(0.74, 0.71, 0.67) * mix(0.84, 1.08, kc_vnoise(wp * 2.6));
    col = mix(col, forest_col, w_forest * 0.58);

    // 4) Physical 3D elevation relief shading (depressed impact crater bowls darken; plowed berms catch warm dust)
    float low_pit = smoothstep(0.015, -0.22, wy);
    float high_crest = smoothstep(0.08, 0.30, wy);
    col *= mix(1.0, 0.58, low_pit * 0.90);
    col *= mix(1.0, 1.14, high_crest * 0.62);
    col *= mix(1.0, 0.80, smoothstep(0.03, 0.22, slope));

    // 5) Vertibird Crash Crater Scorch, Churned Subsoil & Aged Oil/Soot Stains!
    float w_scorch = clamp(v_vcol.b * (0.78 + 0.36 * kc_fbm(wp * 0.90 + vec2(3.3, -2.1))), 0.0, 1.0);
    vec3 scorch_col = mix(warm_rub * vec3(0.40, 0.35, 0.30), vec3(0.030, 0.026, 0.023), 0.56 + low_pit * 0.28);
    col = mix(col, scorch_col, w_scorch * 0.88);
    nrm = normalize(mix(nrm, n_rub, w_scorch * 0.75));
    ao *= mix(1.0, 0.58, w_scorch * 0.88);
    rough = mix(rough, 0.94, w_scorch * 0.65);

    if (use_authored_splat > 0.5) {
        vec2 sp_span = max(authored_splat_bounds.zw - authored_splat_bounds.xy, vec2(0.001));
        vec2 sp_uv = (wp - authored_splat_bounds.xy) / sp_span;
        if (sp_uv.x >= 0.0 && sp_uv.x <= 1.0 && sp_uv.y >= 0.0 && sp_uv.y <= 1.0) {
            vec4 asp = texture(authored_splat_map, sp_uv);
            float amask = clamp(asp.a, 0.0, 1.0);
            if (amask > 0.002) {
                vec3 p_col = trail_col;
                vec3 p_nrm = normalize(mix(n_dirt, n_path, 0.42));
                float p_rough = 0.90;
                float r_w = clamp(asp.r, 0.0, 1.0);
                float g_w = clamp(asp.g, 0.0, 1.0);
                float b_w = clamp(asp.b, 0.0, 1.0);
                p_col = mix(p_col, gravel_col, r_w);
                p_nrm = normalize(mix(p_nrm, normalize(mix(n_rock, n_rub, 0.62)), r_w));
                p_col = mix(p_col, trail_col * vec3(0.68, 0.65, 0.60), g_w);
                p_col = mix(p_col, scorch_col, b_w);
                p_nrm = normalize(mix(p_nrm, n_rub, b_w));
                p_rough = mix(p_rough, 0.95, b_w);
                col = mix(col, p_col, amask);
                nrm = normalize(mix(nrm, p_nrm, amask));
                rough = mix(rough, p_rough, amask);
            }
        }
    }

    ALBEDO = col;
    NORMAL_MAP = nrm * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = mix(1.10, 1.56, max(w_rock, w_scorch));
    ROUGHNESS = rough;
    METALLIC = 0.0;
    SPECULAR = 0.09;
    AO = clamp(ao * mix(1.0, 0.70, low_pit * 0.70), 0.32, 1.0);
    AO_LIGHT_AFFECT = 0.64;
}
";

    private bool _klamathCanyonTest;
    private MeshInstance3D? _klamathCanyonTerrain;
    private Node3D? _klamathCanyonRoot;
    private Node3D? _klamathCanyonPropsNode;
    private Node3D? _klamathCanyonCliffNode;
    private KlamathCanyonPlan? _klamathCanyonPlan;
    private Shader? _klamathCanyonTerrainShader;
    private int _canyonPropCount, _canyonTreeCount, _canyonMissingCount;

    private bool KlamathCanyonTerrainActive => ArchitectureActive && !_useOriginalFloor
        && _klamathCanyonTerrain != null && IsInstanceValid(_klamathCanyonTerrain);

    private bool KlamathCanyonActive => ArchitectureActive && _klamathCanyonRoot != null && IsInstanceValid(_klamathCanyonRoot);

    private void ClearKlamathCanyonState()
    {
        _klamathCanyonTerrain = null;
        _klamathCanyonRoot = null;
        _klamathCanyonPropsNode = null;
        _klamathCanyonCliffNode = null;
        _klamathCanyonPlan = null;
        _canyonPropCount = _canyonTreeCount = _canyonMissingCount = 0;
    }

    private void BuildKlamathCanyon()
    {
        ClearKlamathCanyonState();
        if (_layout == null || _campaign == null || _map == null || !ArchitectureActive
            || !KlamathCanyonCatalog.IsKlamathCanyonMap(_campaign.CurrentMap))
            return;
        if (!EnsureArroyoTerrainTextures())
            return;

        string TileArt(int id) => ArtName("art/tiles/tiles.lst", id);
        string SceneryArt(PreviewObject o) => ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF);

        // 1. Build Pure .NET sculpted 3D canyon terrain, Vertibird impact crater & landmark placement plan
        _klamathCanyonPlan = KlamathCanyonBuilder.Build(
            _campaign.CurrentMap,
            _layout.Floors,
            _layout.Objects,
            _layout.Origin,
            TileArt,
            SceneryArt);

        if (_klamathCanyonPlan.Indices.Length > 0)
            BuildKlamathCanyonTerrainMesh(_klamathCanyonPlan);

        _klamathCanyonRoot = new Node3D { Name = "KlamathCanyon3D" };
        _world.AddChild(_klamathCanyonRoot);

        // 2. Build NW Canyon Mountain Escarpment (two-tier Project Mojave cliffs + dark canyon cleft + rim grass + talus)
        _klamathCanyonCliffNode = new Node3D { Name = "KlamathCanyonCliffAssembly" };
        _klamathCanyonRoot.AddChild(_klamathCanyonCliffNode);
        BuildKlamathCanyonCliffAssembly(_klamathCanyonCliffNode, _worldResources);

        // 3. Build Hero Crashed Unmarked VB-02 Vertibird + Classic Fallout blood pools under both dead Enclave soldiers
        _klamathCanyonPropsNode = new Node3D { Name = "KlamathCanyonProps" };
        _klamathCanyonRoot.AddChild(_klamathCanyonPropsNode);

        var canyonSolidBounds = new List<(Aabb Bounds, float ShrinkMargin)>();
        var canyonVertibirdBlockedHexes = new List<int>();

        BuildKlamathCanyonVertibird(_klamathCanyonPropsNode, canyonVertibirdBlockedHexes);
        BuildKlamathCanyonEnclaveGore(_klamathCanyonPropsNode);

        // 4. GPU-instanced Canyon Forest (TREE7/8/9, tree1/5), Stacked Boulder Cairns (rock07..10), Cobbles, Pebbles,
        //    Green Shrubs (MARYJ01/02), Dry Bushes (bush3), Sick Corn (CORN6), Petrified Wood, & Tall Golden Bunchgrass!
        BuildKlamathCanyonSceneryBatches(_klamathCanyonPropsNode, SceneryArt, canyonSolidBounds);

        // 5. Seamless outer perimeter woodland beyond map scroll borders (strictly visual, zero void edges!)
        BuildKlamathCanyonPerimeterWoodland(_klamathCanyonPropsNode);

        // Hide ALL provisional wall/block stand-in volumes on Canyon (54 invisible block.frm walls!)
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind == PreviewKind.Wall && _bodies.TryGetValue(obj.Source.Key, out StaticBody3D? wBody))
                SuppressAllKlamathBodyVisuals(wBody);
        }

        RegisterKlamath3DFootprintBlockers(PrologueWorldMap.Canyon, canyonSolidBounds, canyonVertibirdBlockedHexes);

        GD.Print($"KLAMATH_CANYON_3D_OK: tiles={_klamathCanyonPlan.TileCount} ({_klamathCanyonPlan.Indices.Length / 3} sculpted terrain tris), vertibird={(_klamathCanyonPlan.Vertibird != null ? 1 : 0)}, trees={_canyonTreeCount}, props={_canyonPropCount}, missing={_canyonMissingCount}.");
    }

    private void BuildKlamathCanyonTerrainMesh(KlamathCanyonPlan plan)
    {
        _klamathCanyonTerrainShader ??= _resources.Own(new Shader { Code = KlamathCanyonTerrainShaderCode });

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
            cols[i] = new Color(
                plan.VertexColors[i * 4 + 0],
                plan.VertexColors[i * 4 + 1],
                plan.VertexColors[i * 4 + 2],
                plan.VertexColors[i * 4 + 3]);
        }

        ApplyAuthoredTerrainDeltaToMesh(verts, norms, plan.Indices);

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

        var mat = _worldResources.Own(new ShaderMaterial { Shader = _klamathCanyonTerrainShader });
        mat.SetShaderParameter("albedo_layers", _arroyoTerrainAlbedoArray!);
        mat.SetShaderParameter("normal_layers", _arroyoTerrainNormalArray!);
        mat.SetShaderParameter("orm_layers", _arroyoTerrainOrmArray!);
        mat.SetShaderParameter("world_uv_scale", 0.34f);
        BindKlamathStreetPbr(mat, "rubble", "KlaStreet_FO4Rubble");

        _klamathCanyonTerrain = new MeshInstance3D
        {
            Name = "KlamathCanyonShadedTerrain",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On
        };
        RegisterAuthoredTerrainMesh(
            _klamathCanyonTerrain, mat, ComputeVertexAabb(verts),
            new[] { "Canyon Dirt (Base)", "Rocky Gravel (R)", "Woodland Soil (G)", "Dark Mud/Scorch (B)" });
        _world.AddChild(_klamathCanyonTerrain);

        // Wide seamless outer frontier canyon dirt skirt below Y=-0.38 so deep inspector zoom never exposes void
        var skirtMesh = _worldResources.Own(new PlaneMesh { Size = new Vector2(280f, 280f) });
        var skirtMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("4c4237"),
            Roughness = 0.96f,
            Metallic = 0f
        });
        _klamathCanyonTerrain.AddChild(new MeshInstance3D
        {
            Name = "KlamathCanyonOuterSkirt",
            Mesh = skirtMesh,
            MaterialOverride = skirtMat,
            Position = new Vector3(-8f, -0.38f, -12f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }

    private void BuildKlamathCanyonVertibird(Node3D parent, List<int> blockedHexes)
    {
        if (_layout == null || _klamathCanyonPlan?.Vertibird is not { } vb) return;

        // Keep all 6 original VERTI10..15 StaticBody3Ds Visible=true & CollisionLayer=1 (preserving KLA-001 checks & original FO2 text!)
        // and suppress ONLY their brown provisional cylinder stand-in child meshes.
        PreviewObject? primaryObj = null;
        foreach (string key in vb.MemberKeys)
        {
            if (_bodies.TryGetValue(key, out StaticBody3D? body))
                SuppressAllKlamathBodyVisuals(body);
        }
        primaryObj = _layout.Objects.FirstOrDefault(o => o.Source.Key == vb.PrimaryKey);

        ArroyoAsset? vbAsset = LoadArroyoAsset(KlamathCanyonCatalog.VertibirdCrashedAsset);
        if (vbAsset == null)
        {
            _canyonMissingCount++;
            return;
        }

        // Native exported scale is already calibrated (~14.4m wingspan, nose along local +Z, embedded keel Z=-0.16m)
        Vector3 worldPos = Point(vb.Center, vb.BaseY + 0.04f);
        var basis = new Basis(Vector3.Up, vb.YawRadians);
        var tf = new Transform3D(basis, worldPos);

        SpawnKlamathSingleNode(parent, "CrashedVertibird", vbAsset, tf, castShadow: true);
        _canyonPropCount++;

        // Block hexes strictly under the Vertibird's real oriented fuselage + engine wing/nacelle T-footprint
        // (leaving open dirt around tail/nose and beside both Enclave Power Armor corpses 100% walkable!)
        Transform3D invTf = tf.AffineInverse();
        Aabb worldBounds = TransformAabb(vbAsset.Bounds, tf);
        for (double x = worldBounds.Position.X; x <= worldBounds.End.X; x += 0.40)
        {
            for (double z = worldBounds.Position.Z; z <= worldBounds.End.Z; z += 0.40)
            {
                int? hexOpt = FalloutGrid.HexAt(new GroundPoint(x + _layout.Origin.X, z + _layout.Origin.Z));
                if (hexOpt is not int hex || !HexNavigation.Valid(hex)) continue;
                GroundPoint hc = FalloutGrid.HexCenter(hex) - _layout.Origin;
                Vector3 loc = invTf * Point(hc, vb.BaseY + 0.04f);
                bool inFuselage = MathF.Abs(loc.X) <= 1.75f && loc.Z >= -4.85f && loc.Z <= 4.10f;
                bool inWingNacelles = MathF.Abs(loc.X) <= 5.15f && loc.Z >= -1.25f && loc.Z <= 1.55f;
                if (inFuselage || inWingNacelles)
                    blockedHexes.Add(hex);
            }
        }

        // Register real 3D Vertibird AABB & heading for effortless Inspector Mode clicking & yellow directional ring!
        if (primaryObj != null)
        {
            Vector3 pickCenter = new(worldBounds.Position.X + worldBounds.Size.X * 0.5f, vb.BaseY, worldBounds.Position.Z + worldBounds.Size.Z * 0.5f);
            var inspRec = new KlamathInspectorProp(primaryObj, worldBounds, pickCenter, vb.YawRadians, 1.55f, "scenery");
            foreach (string key in vb.MemberKeys)
                _klamathInspectorPose[key] = inspRec;
            _klamathInspectorPicks.Add(inspRec);
        }
    }

    private void BuildKlamathCanyonEnclaveGore(Node3D parent)
    {
        if (_layout == null || _klamathCanyonPlan == null) return;

        // FO4 blood decals under both dead Enclave soldiers, projected onto the earth beneath their chests.
        (int Tile, double Width, float Yaw, double Dx, double Dz)[] pools =
        {
            (KlamathCanyonCatalog.EnclaveWestCorpseTile, 1.9, 0.35f, 0.56, 0.22),
            (KlamathCanyonCatalog.EnclaveSeCorpseTile, 1.5, 1.90f, -0.14, 0.10),
        };
        foreach (var p in pools)
        {
            GroundPoint raw = FalloutGrid.HexCenter(p.Tile) - _layout.Origin;
            GroundPoint pos = new(raw.X + p.Dx, raw.Z + p.Dz);
            PlaceFo4GoreSet(Fo4GoreCatalog.BloodOnly(p.Tile, p.Width), Point(pos, _klamathCanyonPlan.SampleTerrainHeight(pos)), p.Yaw, parent, null);
        }
    }

    private static void TintCanyonCliffHierarchy(Node node, ResourceScope resources, Color tint)
    {
        if (node is MeshInstance3D mi && mi.Mesh != null)
        {
            int sc = mi.Mesh.GetSurfaceCount();
            for (int s = 0; s < sc; s++)
            {
                Material? baseMat = mi.GetSurfaceOverrideMaterial(s) ?? mi.Mesh.SurfaceGetMaterial(s);
                if (baseMat is StandardMaterial3D std)
                {
                    var dup = resources.Own((StandardMaterial3D)std.Duplicate());
                    dup.AlbedoColor = new Color(
                        std.AlbedoColor.R * tint.R,
                        std.AlbedoColor.G * tint.G,
                        std.AlbedoColor.B * tint.B,
                        std.AlbedoColor.A);
                    dup.Roughness = MathF.Max(std.Roughness, 0.90f);
                    dup.Metallic = 0f;
                    mi.SetSurfaceOverrideMaterial(s, dup);
                }
            }
        }
        foreach (Node child in node.GetChildren())
            TintCanyonCliffHierarchy(child, resources, tint);
    }

    private void BuildKlamathCanyonCliffAssembly(Node3D container, ResourceScope resources)
    {
        if (_layout == null) return;

        ArroyoAsset? cliffVertA = LoadArroyoAsset(KlamathCanyonCatalog.GardenCliffDir + "PM_CliffVertA.glb");
        ArroyoAsset? cliffVertB = LoadArroyoAsset(KlamathCanyonCatalog.GardenCliffDir + "PM_CliffVertB.glb");
        ArroyoAsset? cliffVertC = LoadArroyoAsset(KlamathCanyonCatalog.GardenCliffDir + "PM_CliffVertC.glb");
        ArroyoAsset? cliffCanyon01 = LoadArroyoAsset(KlamathCanyonCatalog.GardenCliffDir + "PM_CliffCanyon01.glb");
        ArroyoAsset? cliffCanyon02 = LoadArroyoAsset(KlamathCanyonCatalog.GardenCliffDir + "PM_CliffCanyon02.glb");
        ArroyoAsset? cliffCanyon03 = LoadArroyoAsset(KlamathCanyonCatalog.GardenCliffDir + "PM_CliffCanyon03.glb");
        ArroyoAsset? fallback = cliffCanyon01 ?? cliffVertA;
        if (fallback == null) { _canyonMissingCount++; return; }

        // Harmonize Project Mojave reddish cliff stone & pale grey top gravel into dusty warm Oregon ochre-shale matching KLACANYN!
        Color cliffTint = new(0.68f, 0.67f, 0.58f);
        Color darkCleftTint = new(0.24f, 0.22f, 0.19f);

        // Compute exact world-space azimuth aligning local +X along KLACANYN.MAP's NW cliff foot diagonal (SW -> NE)
        GroundPoint pLeft = MapScrollBounds.FromOriginalScreen(3080.0, KlamathCanyonPlan.NwCliffFootScreenY(3080.0));
        GroundPoint pRight = MapScrollBounds.FromOriginalScreen(4260.0, KlamathCanyonPlan.NwCliffFootScreenY(4260.0));
        float cliffBaseYaw = MathF.Atan2(-(float)(pRight.Z - pLeft.Z), (float)(pRight.X - pLeft.X));

        void PlaceCliff(
            string name,
            ArroyoAsset? asset,
            double sx,
            double dyPx,
            float targetLenX,
            float targetHeightY,
            float targetDepthZ,
            float yawOffsetDeg,
            float sinkY = 0.95f,
            Color? overrideTint = null)
        {
            asset ??= fallback;
            GroundPoint abs = MapScrollBounds.FromOriginalScreen(sx, KlamathCanyonPlan.NwCliffFootScreenY(sx) + dyPx);
            var local = new GroundPoint(abs.X - _layout.Origin.X, abs.Z - _layout.Origin.Z);
            float sxAsset = Math.Max(0.01f, asset.Bounds.Size.X);
            float syAsset = Math.Max(0.01f, asset.Bounds.Size.Y);
            float szAsset = Math.Max(0.01f, asset.Bounds.Size.Z);
            bool swapXZ = szAsset > sxAsset;
            float baseLen = swapXZ ? szAsset : sxAsset;
            float baseDep = swapXZ ? sxAsset : szAsset;
            float scaleLen = targetLenX / baseLen;
            float scaleH = targetHeightY / syAsset;
            float scaleDep = targetDepthZ / baseDep;
            float yaw = cliffBaseYaw + Mathf.DegToRad(yawOffsetDeg) + (swapXZ ? Mathf.Pi * 0.5f : 0f);
            Vector3 scaleVec = swapXZ
                ? new Vector3(scaleDep, scaleH, scaleLen)
                : new Vector3(scaleLen, scaleH, scaleDep);
            Vector3 anchor = asset.Bounds.Position + new Vector3(asset.Bounds.Size.X * 0.5f, 0f, asset.Bounds.Size.Z * 0.5f);
            var basis = new Basis(Vector3.Up, yaw).Scaled(scaleVec);

            var node = asset.Scene.Instantiate<Node3D>();
            node.Name = name;
            node.Transform = new Transform3D(basis, Point(local, -sinkY) - basis * anchor);
            TintCanyonCliffHierarchy(node, resources, overrideTint ?? cliffTint);
            container.AddChild(node);
        }

        // === TIER 1: CONTINUOUS INTERLOCKING STRATIFIED NW CANYON WALL (mount01..06 / mnta..c) ===
        PlaceCliff("CanyonCliff_Front0_FarLeft",   cliffCanyon01, 2820, -68, 17.5f, 8.6f, 10.6f,  4f, sinkY: 1.55f);
        PlaceCliff("CanyonCliff_Front1_Left",      cliffCanyon02, 3090, -58, 17.0f, 8.4f, 10.4f, -5f, sinkY: 1.15f);
        PlaceCliff("CanyonCliff_Front2_LeftMid",   cliffVertA,    3350, -46, 16.5f, 8.7f, 10.4f,  6f, sinkY: 1.05f); // mount05 vertical rock fold
        PlaceCliff("CanyonCliff_Front3_Center",    cliffCanyon02, 3610, -52, 17.2f, 8.8f, 10.6f, -4f, sinkY: 1.05f); // mount06 arch
        PlaceCliff("CanyonCliff_Front4_Overhang",  cliffCanyon01, 3870, -50, 17.4f, 8.9f, 10.8f,  3f, sinkY: 1.05f); // mount01 overhang
        PlaceCliff("CanyonCliff_Front5_RightSpur", cliffCanyon03, 4120, -48, 16.2f, 8.5f, 10.4f, -10f, sinkY: 1.05f);
        PlaceCliff("CanyonCliff_Front6_FarRight",  cliffVertA,    4360, -64, 16.5f, 8.2f, 10.0f,  6f, sinkY: 1.10f);

        // Rock buttresses sealing lower cliff seams & giving iconic FO2 vertical fold silhouette (mount05)
        PlaceCliff("CanyonCliff_ButtressL", cliffCanyon03, 3330, -24, 9.2f, 5.2f, 6.2f, -11f, sinkY: 0.95f);
        PlaceCliff("CanyonCliff_ButtressR", cliffCanyon03, 3760, -24, 9.4f, 5.0f, 6.0f,  13f, sinkY: 0.95f);

        // === TIER 2: TOWERING REAR CANYON CREST BEHIND THE SHADOWED UPPER-LEFT CLEFT (mount03/04!) ===
        PlaceCliff("CanyonCliff_Rear0_FarLeft",   cliffVertB,    2860, -238, 20.0f, 11.4f, 13.0f, -6f, sinkY: 0.95f);
        PlaceCliff("CanyonCliff_Rear1_LeftMid",   cliffCanyon02, 3200, -246, 20.8f, 11.8f, 13.5f,  5f, sinkY: 0.95f);
        PlaceCliff("CanyonCliff_Rear2_Center",    cliffVertB,    3540, -240, 20.0f, 11.6f, 13.2f, -4f, sinkY: 0.95f);
        PlaceCliff("CanyonCliff_Rear3_Right",     cliffVertA,    3890, -222, 21.0f, 11.2f, 13.5f,  8f, sinkY: 0.95f);
        PlaceCliff("CanyonCliff_Rear4_FarRight",  cliffCanyon01, 4240, -218, 20.0f, 10.8f, 13.0f, -5f, sinkY: 0.95f);

        // Shadowed rocky canyon cleft fill strictly tucked INSIDE the gap between Tier 1 & Tier 2 (ZERO protruding boxes!)
        PlaceCliff("CanyonCliff_CleftRockL", cliffCanyon03, 3260, -142, 13.5f, 4.4f, 7.2f,  8f, sinkY: 0.65f, overrideTint: darkCleftTint);
        PlaceCliff("CanyonCliff_CleftRockR", cliffCanyon03, 3640, -142, 14.0f, 4.2f, 7.2f, -7f, sinkY: 0.65f, overrideTint: darkCleftTint);

        // Grounding matte dark canyon talus boulders along the entire cliff toe (sealing the left base smoothly!)
        ArroyoAsset? darkRockA = LoadArroyoAsset(KlamathCanyonCatalog.ArroyoBridgeDir + "BridgeDarkRock01.glb");
        ArroyoAsset? darkRockB = LoadArroyoAsset(KlamathCanyonCatalog.ArroyoBridgeDir + "BridgeDarkRock02.glb");
        ArroyoAsset? canyonPileC = LoadArroyoAsset(KlamathCanyonCatalog.BoulderMoundCAsset);
        ArroyoAsset?[] rockPool = { darkRockA, darkRockB, canyonPileC ?? darkRockA };

        (double Sx, double DyPx, float Width, float ScaleY, int AssetIdx, float Yaw)[] talus =
        {
            (2870,  6, 4.2f, 0.85f, 0, 0.8f),
            (2975,  8, 3.8f, 0.80f, 1, 2.1f),
            (3075,  6, 3.5f, 0.82f, 2, 0.4f),
            (3205, 12, 3.0f, 0.74f, 1, 1.8f),
            (3340, 10, 3.4f, 0.82f, 2, 2.5f),
            (3485, 14, 3.6f, 0.86f, 0, 0.9f),
            (3640,  8, 3.1f, 0.76f, 1, 1.4f),
            (3810, 10, 3.3f, 0.78f, 0, 4.1f),
            (3980,  6, 2.9f, 0.70f, 2, 2.2f),
            (4140,  8, 3.4f, 0.80f, 1, 5.1f),
        };
        for (int r = 0; r < talus.Length; r++)
        {
            var tr = talus[r];
            ArroyoAsset? asset = rockPool[tr.AssetIdx % rockPool.Length];
            if (asset == null) continue;
            GroundPoint abs = MapScrollBounds.FromOriginalScreen(tr.Sx, KlamathCanyonPlan.NwCliffFootScreenY(tr.Sx) + tr.DyPx);
            var local = new GroundPoint(abs.X - _layout.Origin.X, abs.Z - _layout.Origin.Z);
            float gy = _klamathCanyonPlan?.SampleTerrainHeight(local) ?? 0f;
            var node = asset.Scene.Instantiate<Node3D>();
            node.Name = $"CanyonCliffTalus_{r}";
            node.Transform = GroundedTransform(asset, Point(local, gy), tr.Width, tr.Yaw, sinkY: 0.32f, scaleYMult: tr.ScaleY);
            container.AddChild(node);
        }

        // Organic perched dry straw grass pockets on the cliff ridge lip (natural clumps, never a ruler-straight line!)
        ArrayMesh rimGrass = BuildKlamathCanyonGrassMesh(resources, variant: 0);
        (double Sx, double DyPx, float Y, int Count, float Spread)[] rimPockets =
        {
            (3135, -72, 7.15f, 4, 0.95f), // Iconic upper-left rim clump visible in FO2 closeup!
            (3390, -68, 7.35f, 3, 0.80f),
            (3635, -76, 7.30f, 4, 1.05f),
            (3920, -70, 7.40f, 3, 0.85f),
        };
        var rimTransforms = new List<Transform3D>();
        int rSeed = 7101;
        foreach (var pkt in rimPockets)
        {
            for (int k = 0; k < pkt.Count; k++)
            {
                double ox = (HashFloat(rSeed++, 11) - 0.5) * pkt.Spread * 42.0;
                double oy = (HashFloat(rSeed++, 17) - 0.5) * pkt.Spread * 24.0;
                double sx = pkt.Sx + ox;
                double sy = KlamathCanyonPlan.NwCliffFootScreenY(sx) + pkt.DyPx + oy;
                GroundPoint abs = MapScrollBounds.FromOriginalScreen(sx, sy);
                Vector3 pos = Point(new GroundPoint(abs.X - _layout.Origin.X, abs.Z - _layout.Origin.Z), pkt.Y);
                float w = 0.85f + HashFloat(rSeed++, 19) * 0.42f;
                float yaw = HashFloat(rSeed++, 37) * Mathf.Tau;
                rimTransforms.Add(GoldenGrassTransform(pos, w, 0.92f + HashFloat(rSeed++, 43) * 0.24f, yaw, sinkY: 0.12f));
            }
        }
        if (rimTransforms.Count > 0)
        {
            var multi = resources.Own(new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = rimGrass,
                InstanceCount = rimTransforms.Count,
                VisibleInstanceCount = rimTransforms.Count
            });
            for (int i = 0; i < rimTransforms.Count; i++)
                SetMultiMeshInstanceTransform(multi, i, rimTransforms[i]);
            container.AddChild(new MultiMeshInstance3D
            {
                Name = "CanyonCliffRimGrass",
                Multimesh = multi,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }
    }

    private ArrayMesh BuildKlamathCanyonGrassMesh(ResourceScope resources, int variant)
    {
        // Slightly sun-bleached dry Oregon straw-ochre canyon bunchgrass (less neon yellow, closer to FO2 weed01..04!)
        ArrayMesh mesh = BuildGoldenDesertGrassMesh(resources, variant);
        if (mesh.GetSurfaceCount() > 0 && mesh.SurfaceGetMaterial(0) is StandardMaterial3D std)
        {
            var muted = resources.Own((StandardMaterial3D)std.Duplicate());
            muted.AlbedoColor = new Color(
                std.AlbedoColor.R * 0.82f,
                std.AlbedoColor.G * 0.77f,
                std.AlbedoColor.B * 0.66f,
                std.AlbedoColor.A);
            mesh.SurfaceSetMaterial(0, muted);
        }
        return mesh;
    }

    private void BuildKlamathCanyonSceneryBatches(
        Node3D parent,
        Func<PreviewObject, string> sceneryArt,
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds)
    {
        if (_layout == null || _klamathCanyonPlan == null) return;

        var batchesShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var batchesNoShadow = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var foliageBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var grassA = new List<Transform3D>(512);
        var grassB = new List<Transform3D>(512);

        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind != PreviewKind.Scenery) continue;
            string art = sceneryArt(obj);
            KlamathCanyonPropSpec? spec = KlamathCanyonCatalog.TryResolveScenery(art, obj.Source.Header.Pid, obj.Source.Header.Tile, obj.Source.Offset);
            if (spec == null) continue;

            if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                SuppressAllKlamathBodyVisuals(body);

            if (spec.Category == KlamathCanyonPropCategory.SuppressOnly)
                continue;

            float groundY = _klamathCanyonPlan.SampleTerrainHeight(obj.Position);

            if (spec.UseGoldenGrass)
            {
                int count = Math.Max(1, spec.GrassTuftCount);
                for (int g = 0; g < count; g++)
                {
                    float ang = spec.YawRadians + g * (Mathf.Tau / count) + HashFloat(obj.Source.Offset + g * 17, 11) * 0.45f;
                    float rad = count == 1 ? 0f : spec.GrassSpread * (0.55f + HashFloat(obj.Source.Offset + g * 31, 29) * 0.45f);
                    var gp = new GroundPoint(obj.Position.X + MathF.Cos(ang) * rad, obj.Position.Z + MathF.Sin(ang) * rad);
                    float gy = _klamathCanyonPlan.SampleTerrainHeight(gp);
                    float tw = spec.TargetWidth * (0.86f + HashFloat(obj.Source.Offset + g * 13, 41) * 0.28f);
                    float thMult = spec.TargetHeight * (0.90f + HashFloat(obj.Source.Offset + g * 23, 53) * 0.24f);
                    Transform3D gtf = GoldenGrassTransform(Point(gp, gy), tw, thMult, ang, sinkY: spec.SinkY);
                    if (((obj.Source.Header.Tile + g) & 1) == 0) grassA.Add(gtf);
                    else grassB.Add(gtf);
                }
                _canyonPropCount++;
                continue;
            }

            ArroyoAsset? asset = LoadArroyoAsset(spec.AssetPath);
            if (asset == null)
            {
                _canyonMissingCount++;
                continue;
            }

            float scaleYMult = 1f;
            float maxHoriz = Math.Max(0.01f, Math.Max(asset.Bounds.Size.X, asset.Bounds.Size.Z));
            float uniformScale = spec.PreserveNativeScale ? 1f : (spec.TargetWidth / maxHoriz);
            if (!spec.PreserveNativeScale && spec.TargetHeight > 0.01f && asset.Bounds.Size.Y > 0.01f)
            {
                float naturalH = asset.Bounds.Size.Y * uniformScale;
                scaleYMult = Math.Clamp(spec.TargetHeight / naturalH, 0.55f, 1.65f);
            }

            // Slight organic tilt on trees & boulders so dense forest feels natural, never stiff soldiers
            float tiltX = spec.Category == KlamathCanyonPropCategory.Tree
                ? (HashFloat(obj.Source.Offset, 71) - 0.5f) * 0.09f
                : 0f;
            float tiltZ = spec.Category == KlamathCanyonPropCategory.Tree
                ? (HashFloat(obj.Source.Offset, 83) - 0.5f) * 0.09f
                : 0f;

            var basis = new Basis(Vector3.Up, spec.YawRadians)
                * new Basis(Vector3.Right, tiltX)
                * new Basis(Vector3.Back, tiltZ);
            basis = basis.Scaled(new Vector3(uniformScale, uniformScale * scaleYMult, uniformScale));
            Vector3 anchor = new(
                asset.Bounds.Position.X + asset.Bounds.Size.X * 0.5f,
                asset.Bounds.Position.Y,
                asset.Bounds.Position.Z + asset.Bounds.Size.Z * 0.5f);
            var tf = new Transform3D(basis, Point(obj.Position, groundY - spec.SinkY) - basis * anchor);

            bool isFoliageCard = spec.Category is KlamathCanyonPropCategory.Tree or KlamathCanyonPropCategory.GreenShrub or KlamathCanyonPropCategory.DryBush;
            bool castShadow = spec.Category is not (KlamathCanyonPropCategory.Pebbles or KlamathCanyonPropCategory.Cobbles);
            string effAssetPath = spec.AssetPath;
            ArroyoAsset effAsset = asset;
            bool effSolid = spec.Category is KlamathCanyonPropCategory.BoulderMound or KlamathCanyonPropCategory.Tree;
            float effShrink = spec.Category == KlamathCanyonPropCategory.BoulderMound ? 0.18f : 0.02f;
            bool effCastShadow = castShadow;
            bool effWallCutout = isFoliageCard;

            bool emitBatch = ResolveAuthoredPropPlacement(
                obj.Source.Key,
                "map_object",
                $"{spec.Category}_{obj.Source.Offset}",
                ref effAssetPath,
                ref effAsset,
                ref tf,
                ref effSolid,
                ref effShrink,
                ref effCastShadow,
                ref effWallCutout,
                out bool hiddenByOverride,
                sourceObject: obj);

            if (hiddenByOverride) continue;

            if (emitBatch)
            {
                var dict = effWallCutout ? foliageBatches : (effCastShadow ? batchesShadow : batchesNoShadow);
                if (!dict.TryGetValue(effAssetPath, out var list))
                    dict[effAssetPath] = list = new List<Transform3D>();
                list.Add(tf);
            }

            if (spec.Category == KlamathCanyonPropCategory.Tree) _canyonTreeCount++;
            else _canyonPropCount++;

            // Register major landmarks (trees, boulder mounds, petrified wood, corn, shrubs) for Inspector Mode clicking!
            if (spec.Category is KlamathCanyonPropCategory.Tree or KlamathCanyonPropCategory.BoulderMound
                or KlamathCanyonPropCategory.GreenShrub or KlamathCanyonPropCategory.Crop or KlamathCanyonPropCategory.Clutter
                || effSolid)
            {
                Aabb wb = TransformAabb(effAsset.Bounds, tf);
                Vector3 pickCenter = new(wb.Position.X + wb.Size.X * 0.5f, groundY, wb.Position.Z + wb.Size.Z * 0.5f);
                float rad = Math.Clamp(MathF.Max(wb.Size.X, wb.Size.Z) * 0.45f, 0.48f, 1.45f);
                var inspRec = new KlamathInspectorProp(obj, wb, pickCenter, spec.YawRadians, rad, "scenery");
                _klamathInspectorPose[obj.Source.Key] = inspRec;
                _klamathInspectorPicks.Add(inspRec);

                if (effSolid)
                {
                    if (spec.Category == KlamathCanyonPropCategory.Tree && string.Equals(effAssetPath, spec.AssetPath, StringComparison.OrdinalIgnoreCase))
                        solidBounds.Add((new Aabb(new Vector3(pickCenter.X - 0.28f, groundY, pickCenter.Z - 0.28f), new Vector3(0.56f, 2.2f, 0.56f)), effShrink));
                    else
                        solidBounds.Add((wb, effShrink));
                }
            }
        }

        EmitKlamathMultiMeshBatches(parent, foliageBatches, applyWallCutout: true, castShadow: true);
        EmitKlamathMultiMeshBatches(parent, batchesShadow, applyWallCutout: false, castShadow: true);
        EmitKlamathMultiMeshBatches(parent, batchesNoShadow, applyWallCutout: false, castShadow: false);

        void EmitGrassBatch(string name, int variant, List<Transform3D> transforms)
        {
            if (transforms.Count == 0) return;
            ArrayMesh mesh = BuildKlamathCanyonGrassMesh(_worldResources, variant);
            var multi = _worldResources.Own(new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = mesh,
                InstanceCount = transforms.Count,
                VisibleInstanceCount = transforms.Count
            });
            for (int i = 0; i < transforms.Count; i++)
                SetMultiMeshInstanceTransform(multi, i, transforms[i]);
            parent.AddChild(new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = multi,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        EmitGrassBatch("CanyonGoldenGrass_A", 0, grassA);
        EmitGrassBatch("CanyonGoldenGrass_B", 1, grassB);
    }

    private void BuildKlamathCanyonPerimeterWoodland(Node3D parent)
    {
        if (_layout == null || _klamathCanyonPlan == null) return;

        // Extend the dark canyon forest seamlessly outside the BLACK002/003 scroll border (North, East, South, West)
        // so camera edges and Inspector free-camera pan see an unbroken Oregon wilderness instead of bare skirt edges!
        string[] treePaths =
        {
            KlamathCanyonCatalog.TreeAAsset,
            KlamathCanyonCatalog.TreeBAsset,
            KlamathCanyonCatalog.TreeCAsset
        };
        var extraTrees = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        void AddBorderTree(double sx, double sy, int seed)
        {
            // Never place extra trees inside the playable viewport rectangle (OriginalScreen sx 3140..5300, sy 75..920)
            if (sx > 3140.0 && sx < 5300.0 && sy > 75.0 && sy < 920.0) return;
            // Never place trees on top of the NW canyon mountain wall
            if (sx >= 2850.0 && sx <= 4420.0 && sy < KlamathCanyonPlan.NwCliffFootScreenY(sx) + 25.0) return;

            GroundPoint abs = MapScrollBounds.FromOriginalScreen(sx, sy);
            var local = new GroundPoint(abs.X - _layout.Origin.X, abs.Z - _layout.Origin.Z);
            float gy = _klamathCanyonPlan.SampleTerrainHeight(local);
            string path = treePaths[Math.Abs(seed) % treePaths.Length];
            ArroyoAsset? asset = LoadArroyoAsset(path);
            if (asset == null) return;
            float w = 2.55f + HashFloat(seed, 17) * 0.72f;
            float yaw = HashFloat(seed, 43) * Mathf.Tau;
            Transform3D tf = GroundedTransform(asset, Point(local, gy), w, yaw, sinkY: 0.14f, scaleYMult: 0.96f + HashFloat(seed, 59) * 0.22f);
            if (!extraTrees.TryGetValue(path, out var list))
                extraTrees[path] = list = new List<Transform3D>();
            list.Add(tf);
        }

        int s = 9101;
        // Dense unbroken South & North border woodland bands (in FalloutGrid.OriginalScreen pixels)
        for (double sx = 2860; sx <= 5640; sx += 64.0)
        {
            AddBorderTree(sx + (HashFloat(s++, 3) - 0.5) * 34.0, 932.0 + HashFloat(s++, 5) * 95.0, s);
            AddBorderTree(sx + (HashFloat(s++, 7) - 0.5) * 38.0, 1035.0 + HashFloat(s++, 9) * 125.0, s);
            if (sx > 4360.0)
                AddBorderTree(sx + (HashFloat(s++, 11) - 0.5) * 36.0, 42.0 - HashFloat(s++, 13) * 125.0, s);
        }
        // Dense unbroken West & East border woodland bands
        for (double sy = 90; sy <= 1060; sy += 58.0)
        {
            AddBorderTree(3085.0 - HashFloat(s++, 19) * 185.0, sy + (HashFloat(s++, 21) - 0.5) * 28.0, s);
            AddBorderTree(5325.0 + HashFloat(s++, 23) * 195.0, sy + (HashFloat(s++, 29) - 0.5) * 28.0, s);
        }

        EmitKlamathMultiMeshBatches(parent, extraTrees, applyWallCutout: true, castShadow: true);
    }

    private void ApplyKlamathCanyonFilterVisibility()
    {
        ApplyKlamathGrazingFilterVisibility();
        ApplyKlamathTrappingFilterVisibility();
        ApplyKlamathToxicFilterVisibility();
        if (_klamathCanyonRoot == null || !IsInstanceValid(_klamathCanyonRoot)) return;
        _klamathCanyonRoot.Visible = ArchitectureActive;
        if (_klamathCanyonCliffNode != null && IsInstanceValid(_klamathCanyonCliffNode))
            _klamathCanyonCliffNode.Visible = ArchitectureActive && _hud.Filters["wall"];
        if (_klamathCanyonPropsNode != null && IsInstanceValid(_klamathCanyonPropsNode))
            _klamathCanyonPropsNode.Visible = ArchitectureActive && _hud.Filters["scenery"];
    }

    /// <summary>
    /// End-to-end Godot presentation &amp; visual capture verification for Klamath Canyon 3D (--klamath-canyon-test).
    /// Launches directly into <c>KLACANYN.MAP</c> (Map 48), verifies sculpted 3D canyon terrain, crashed Enclave VB-02
    /// Vertibird, NW canyon escarpment, stacked boulder cairns, dark Oregon forest, Mr. Handy, Torr &amp; both Enclave
    /// Power Armor corpses with blood pools, and captures full multi-angle QA screenshots.
    /// </summary>
    private async Task CheckKlamathCanyonScene()
    {
        async Task Frames(int count = 4)
        {
            for (int i = 0; i < count; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        try
        {
            Assert(_campaign != null && _campaign.CurrentMap == PrologueWorldMap.Canyon,
                $"Klamath Canyon check did not start on Map 48 (got {_campaign?.CurrentMap}).");
            Assert(ArchitectureActive, "Klamath Canyon check requires ArchitectureActive (3D kit).");
            Assert(_klamathCanyonPlan != null && _klamathCanyonPlan.TileCount >= 1400 && _klamathCanyonPlan.Vertibird != null,
                $"Klamath Canyon plan incomplete: tiles={_klamathCanyonPlan?.TileCount}, vertibird={_klamathCanyonPlan?.Vertibird != null}.");
            Assert(_canyonMissingCount == 0, $"Klamath Canyon missing {_canyonMissingCount} 3D assets.");
            Assert(_canyonTreeCount >= 300, $"Klamath Canyon tree count too low: {_canyonTreeCount}.");

            // Verify all 6 original VERTI10..15 StaticBody3Ds remain Visible & pickable (KLA-001 compatibility!)
            int visibleVertiBodies = _layout!.Objects.Count(o => o.Source.Header.Pid is >= 0x020006A1 and <= 0x020006A6 && _bodies[o.Source.Key].Visible);
            Assert(visibleVertiBodies == 6, $"Expected 6 visible VERTI10..15 StaticBody3D bodies, got {visibleVertiBodies}.");

            // Verify Claude's Mr. Handy & both Enclave Power Armor corpses are attached cleanly!
            PreviewObject CanyonObj(int tile, int pid) => _layout.Objects.Single(o => o.Source.Header.Tile == tile && o.Source.Header.Pid == pid);
            var robot = CanyonObj(18472, 0x010000AC);
            var seBody = CanyonObj(19701, 0x01000124);
            var westBody = CanyonObj(17102, 0x01000123);
            Assert(_creatureModels.TryGetValue(robot.Source.Key, out ActorRig? handyRig)
                && handyRig.Spec.Path == KlamathCreatureCatalog.MrHandyModel,
                "Mr. Handy 3D model not attached on Klamath Canyon.");
            Assert(new[] { seBody, westBody }.All(c => _creatureModels.TryGetValue(c.Source.Key, out ActorRig? r)
                && r.Spec.Path == KlamathCreatureCatalog.EnclavePowerArmorModel && r.CorpseApplied),
                "Both Enclave Advanced Power Armor corpses must be attached and dead.");

            // Let skeleton death poses settle and verify BOTH Enclave Power Armor corpses are selectable directly on their 3D armored bodies!
            await Frames(4);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            _yaw = DefaultIsometricYaw;
            _camera.Size = 14.0f;
            _focus = Point(_klamathCanyonPlan!.Vertibird!.Center, 0f);
            UpdateCamera();
            await Frames(3);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            foreach (PreviewObject corpse in new[] { seBody, westBody })
            {
                bool hasCorpseBox = TryGetCritterWorldAabb(corpse, out Aabb corpseBox);
                Assert(_creatureModels[corpse.Source.Key].CorpseColliderFitted && hasCorpseBox,
                    $"Corpse {corpse.Source.Key} did not fit its 3D skeleton collision bounds.");
                Vector2 corpseScreen = _camera.UnprojectPosition(corpseBox.GetCenter());
                PreviewObject? gamePick = InteractionObjectAtScreen(corpseScreen);
                PreviewObject? inspPick = InspectorObjectAtScreen(corpseScreen);
                Assert(gamePick?.Source.Key == corpse.Source.Key,
                    $"Gameplay click on 3D Enclave corpse {corpse.Source.Key} picked {gamePick?.Source.Key ?? "null"} instead.");
                Assert(inspPick?.Source.Key == corpse.Source.Key,
                    $"Inspector click on 3D Enclave corpse {corpse.Source.Key} picked {inspPick?.Source.Key ?? "null"} instead.");
            }
            // Verify Vertibird fuselage center hex is blocked in navigation AND manual combat includes every living Canyon critter!
            int? vbCenterHex = FalloutGrid.HexAt(new GroundPoint(_klamathCanyonPlan.Vertibird.Center.X + _layout.Origin.X, _klamathCanyonPlan.Vertibird.Center.Z + _layout.Origin.Z));
            Assert(vbCenterHex.HasValue && _navigation != null && !_navigation.Walkable(vbCenterHex.Value),
                $"Vertibird fuselage center hex {vbCenterHex} remained walkable.");
            CombatEncounter? canyonManual = _campaign!.FindManualEncounter(_campaign.Location);
            Assert(canyonManual != null && canyonManual.FoeKeys.Contains(robot.Source.Key),
                "Manual combat on Klamath Canyon did not include Mr. Handy.");

            // Verify [O] Original Floor toggle yields cleanly and restores sculpted 3D canyon terrain
            SetOriginalFloor(true);
            await Frames(2);
            Assert(!KlamathCanyonTerrainActive && _klamathCanyonTerrain?.Visible == false,
                "Klamath Canyon 3D terrain did not yield to [O] original floor tiles.");
            SetOriginalFloor(false);
            await Frames(3);
            Assert(KlamathCanyonTerrainActive && _klamathCanyonTerrain?.Visible == true,
                "Klamath Canyon 3D terrain did not restore after [O] toggle.");

            if (_capture != null)
            {
                _hud.SetInspectionVisible(false);
                if (_hud.Modular != null) _hud.Modular.Visible = false;

                GroundPoint vbC = _klamathCanyonPlan!.Vertibird!.Center;
                GroundPoint robotP = robot.Position;
                GroundPoint entryP = FalloutGrid.HexCenter(20060) - _layout.Origin;

                // 1. Hero Crashed Enclave Vertibird + both Enclave Power Armor corpses + blood pools + NW cliff (standard isometric!)
                _yaw = DefaultIsometricYaw;
                _camera.Size = 22.0f;
                _focus = Point(vbC, 0f);
                await Frames(6);
                await Capture(_capture);

                // 2. Hero Close-up on Crashed Vertibird nose, crater, rotors & both Enclave Power Armor corpses!
                _camera.Size = 13.5f;
                _focus = Point(new GroundPoint(vbC.X - 0.8, vbC.Z + 1.2), 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "vertibird-closeup.png"));

                // 3. NW Canyon Mountain Escarpment, dark canyon cleft, boulder bastions & forest!
                _camera.Size = 23.0f;
                GroundPoint nwAbs = MapScrollBounds.FromOriginalScreen(3520.0, 260.0);
                _focus = Point(new GroundPoint(nwAbs.X - _layout.Origin.X, nwAbs.Z - _layout.Origin.Z), 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "nw-cliff-boulders.png"));

                // 4. Eastern Forest Trail, Weak Mr. Handy robot (tile 18472), golden bunchgrass & arrival clearing!
                _camera.Size = 22.0f;
                _focus = Point(new GroundPoint((robotP.X + entryP.X) * 0.5, (robotP.Z + entryP.Z) * 0.5), 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "east-trail-mrhandy.png"));

                // 5. Full Panoramic Overview of entire Klamath Canyon (matching FO2 overview framing!)
                _camera.Size = 36.0f;
                GroundPoint midAbs = MapScrollBounds.FromOriginalScreen(4150.0, 440.0);
                _focus = Point(new GroundPoint(midAbs.X - _layout.Origin.X, midAbs.Z - _layout.Origin.Z), 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "overview.png"));

                // 6. Reverse / Side Angle of Vertibird + Crater + NW Cliff (verifying 3D volume, zero floating parts!)
                _yaw = DefaultIsometricYaw + Mathf.Pi * 0.5f;
                _camera.Size = 17.5f;
                _focus = Point(vbC, 0f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "vertibird-side3d.png"));

                // 7. Tight Close-up of Unmarked Vertibird Hull & BOTH Rotor-to-Nacelle Drivetrains!
                _yaw = DefaultIsometricYaw;
                _camera.Size = 9.2f;
                _focus = Point(new GroundPoint(vbC.X + 0.3, vbC.Z - 0.2), 1.4f);
                await Frames(5);
                await Capture(Path.ChangeExtension(_capture, "vertibird-rotors-closeup.png"));

                _yaw = DefaultIsometricYaw;
            }

            // 8. Live Combat QA against Weak Mr. Handy: verify exact attack facing (zero wrong-way punches),
            //    visual melee step-in contact lunge, and Mr. Handy's upright hover posture + forward-tilting glide!
            {
                const int fightApproachHex = 18670; // 2 hexes East of Multihex Mr. Handy (18472) — walkable outside combat!
                const int fightMeleeHex = 18671;    // 1 hex East of Mr. Handy (passable once combat starts!)
                ActorLocation savedLoc = _travel!.Location;
                bool savedForceAnim = _forceCombatAnimation;
                try
                {
                    var fightStart = savedLoc with { Hex = fightApproachHex, Rotation = 0 };
                    _travel.Arrive(fightStart);
                    _walkerNode!.Position = Point(FalloutGrid.HexCenter(fightApproachHex) - _layout.Origin, 0f);
                    if (_playerRig != null)
                    {
                        _playerRig.Last = _walkerNode.Position;
                        _playerRig.Lag = Vector3.Zero;
                        _playerRig.Yaw = _playerRig.BaseYaw = CreatureYaw(FalloutGrid.Facing(0));
                        _playerRig.Model.Rotation = new Vector3(0f, _playerRig.BaseYaw, 0f);
                    }
                    _forceCombatAnimation = false;
                    _combatSeed = 777UL;
                    StartCombat(new CombatEncounter(fightStart, new[] { robot.Source.Key }, "player"));
                    Assert(_combat != null && _combat.Active is { IsPlayer: true }, "Live Mr. Handy combat QA did not start on player turn.");
                    // Step 1 hex into melee contact (18671) instantaneously, then set a sideways facing (rot=0 NE)
                    // to prove attack start & hover snap straight onto Mr. Handy!
                    CombatActionResult stepIn = _combat.Execute(CombatActionProposal.Move("player", fightMeleeHex));
                    Assert(stepIn.Status == CombatActionStatus.Ready, $"Move into melee hex {fightMeleeHex} failed: {stepIn.Status}");
                    ApplyCombatResult(stepIn);
                    _combat.Get("player").Rotation = 0; // NE, deliberately facing away from Mr. Handy!
                    if (_playerRig != null)
                    {
                        _playerRig.Last = _walkerNode.Position;
                        _playerRig.Lag = Vector3.Zero;
                        _playerRig.Yaw = _playerRig.BaseYaw = CreatureYaw(FalloutGrid.Facing(0));
                        _playerRig.Model.Rotation = new Vector3(0f, _playerRig.BaseYaw, 0f);
                    }
                    _forceCombatAnimation = true;
                    StaticBody3D handyBody = _bodies[robot.Source.Key];

                    // Frame tight combat close-up matching player camera
                    _yaw = DefaultIsometricYaw;
                    _camera.Size = 6.2f;
                    _focus = (_walkerNode.Position + handyBody.GlobalPosition) * 0.5f + new Vector3(0f, 0.7f, 0f);
                    UpdateCamera();
                    await Frames(4);

                    // 8a. Verify player attack immediately snaps facing dead-center toward Mr. Handy + lunges into clean contact!
                    Vector3 toHandy = handyBody.GlobalPosition - _walkerNode.GlobalPosition;
                    float expectedPlayerYaw = CreatureYaw(new GroundPoint(toHandy.X, toHandy.Z));
                    CombatActionResult punchRes = _combat!.Execute(CombatActionProposal.Attack("player", robot.Source.Key));
                    Assert(punchRes.Status == CombatActionStatus.Ready, $"Unarmed attack against Mr. Handy refused: {punchRes.Status}");
                    ApplyCombatResult(punchRes);
                    Assert(_playerRig != null && Mathf.Abs(Mathf.Wrap(_playerRig.Model.Rotation.Y - expectedPlayerYaw, -Mathf.Pi, Mathf.Pi)) < 0.08f,
                        $"Player did not face Mr. Handy on attack start (got {_playerRig?.Model.Rotation.Y:F2}, expected {expectedPlayerYaw:F2}).");
                    Assert(_playerRig!.AttackLungeDistance >= 0.15f,
                        $"Player unarmed attack did not trigger close-in melee lunge (dist={_playerRig.AttackLungeDistance:F2}).");

                    // Advance right up to HitFrame (~0.45s) and capture live mid-punch contact!
                    ulong punchWaitStart = Time.GetTicksMsec();
                    while (Time.GetTicksMsec() - punchWaitStart < 440)
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    Assert(Mathf.Abs(Mathf.Wrap(_playerRig.Model.Rotation.Y - expectedPlayerYaw, -Mathf.Pi, Mathf.Pi)) < 0.10f,
                        $"Player drifted off target during unarmed strike (got {_playerRig.Model.Rotation.Y:F2}, expected {expectedPlayerYaw:F2}).");
                    float towardDot = new Vector2(_playerRig.Model.Position.X, _playerRig.Model.Position.Z)
                        .Dot(new Vector2(toHandy.X, toHandy.Z).Normalized());
                    Assert(towardDot >= 0.12f, $"Player did not visibly step into melee contact at HitFrame (towardDot={towardDot:F2}m).");
                    Assert(handyRig!.ThrusterFlame != null && handyRig.ThrusterFlame.Visible,
                        "Mr. Handy live thruster exhaust flame was not visible.");
                    if (_capture != null)
                        await Capture(Path.ChangeExtension(_capture, "combat-player-punch.png"));

                    // 8b. Verify Mr. Handy upright hover movement (forward tilt + upright WalkForward clip + downward thruster flame)
                    //     gliding West across open ground so full silhouette & thruster exhaust are clearly visible!
                    int moveStepHex = FalloutGrid.Neighbor(18472, 4)!.Value; // 1 hex West into clear canyon dirt
                    PlaceCombatant(_combat.Get(robot.Source.Key), new[] { moveStepHex });
                    ulong moveWaitStart = Time.GetTicksMsec();
                    while (Time.GetTicksMsec() - moveWaitStart < 210)
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    Assert(handyRig.HoverPitch < -0.05f,
                        $"Mr. Handy did not tilt forward while gliding (HoverPitch={handyRig.HoverPitch:F3}).");
                    if (_capture != null)
                    {
                        _focus = handyBody.GlobalPosition + new Vector3(0.4f, 0.65f, 0f);
                        UpdateCamera();
                        await Capture(Path.ChangeExtension(_capture, "combat-mrhandy-move.png"));
                    }
                    // Glide back to melee range (18472), then trigger Mr. Handy's melee slash and capture clean side-by-side contact!
                    while (Time.GetTicksMsec() - moveWaitStart < 520)
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    KillCombatTweens();
                    handyBody.Position = CombatPoint(_combat.Get(robot.Source.Key), 18472);
                    handyRig.Last = handyBody.Position;
                    handyRig.Lag = Vector3.Zero;
                    handyRig.Moving = 0f;
                    await Frames(2);
                    if (PrepareAttackAnimation(handyBody) is { Clip: { } hClip, DurationSeconds: var hDur, HitFrameSeconds: var hHit })
                    {
                        PlayPreparedAttackAnimation(handyBody, "player", hClip);
                        StartMeleeAttackLunge(handyBody, "player", CombatWeapon.Unarmed(), hHit, hDur);
                        ulong handyAtkStart = Time.GetTicksMsec();
                        while (Time.GetTicksMsec() - handyAtkStart < (ulong)(hHit * 920))
                            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                        if (_capture != null)
                        {
                            _focus = (_walkerNode.Position + handyBody.GlobalPosition) * 0.5f + new Vector3(0f, 0.7f, 0f);
                            UpdateCamera();
                            await Capture(Path.ChangeExtension(_capture, "combat-mrhandy-attack.png"));
                        }
                    }
                }
                finally
                {
                    _forceCombatAnimation = savedForceAnim;
                    _combatSeed = null;
                    DiscardCombat();
                    _travel.Arrive(savedLoc);
                }
            }

            GD.Print($"KLAMATH_CANYON_TEST_OK: tiles={_klamathCanyonPlan!.TileCount}, trees={_canyonTreeCount}, props={_canyonPropCount}, missing=0.");
            await Shutdown(0);
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }
}
