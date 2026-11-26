using System;
using System.Collections.Generic;
using System.IO;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Dedicated 3D presentation layer for the Arroyo Temple of Trials Entrance (<c>maps/artemple.map</c>, Map 126):
/// <list type="bullet">
///   <item>Monumental custom sculpted Temple of Trials facade (<c>ArroyoTempleEntrance.glb</c>) aligned directly
///   to Fallout 2's twin braziers (<c>tiles 17294 &amp; 17278</c>), central staircase (placing canonical start
///   <c>hex 17488, rot 5</c> squarely halfway up the steps), upper stone landing (<c>hex 16486</c>) and recessed
///   arched doorway exits (<c>15686/15885/15887</c>);</item>
///   <item>Two living ceremonial fire braziers with procedural charred-coal &amp; glowing-ember mounds, restrained
///   amber-gold animated flame ribbons, soft desert smoke wisps and flickering firelight (<see cref="_arroyoLights"/>);</item>
///   <item>Ultrawide continuous stratified Arroyo mountain cliff escarpment built from real Project Mojave &amp; FO4
///   cliff modules (<c>PM_CliffCanyon01..03</c>, <c>PM_CliffVertA/B/C</c>) color-harmonized and interlocked across
///   both rock flanks and rear ridge;</item>
///   <item>Dense, multi-layered Arroyo desert perimeter woodland (<c>BuildTemplePerimeterForest</c>) filling all outer
///   West, East, cliff-foot and South borders across full 21:9 ultrawide framing on both RPU and Vanilla installs
///   with varied Arroyo trees, saguaros, barrel cacti, agave/creosote bushes, Mojave boulders and golden grass;</item>
///   <item>Pure-math walkable stair elevation &amp; ray-picking helpers (<see cref="SampleWalkableGroundY"/>,
///   <see cref="TryPickTempleWalkableHex"/>) so the Chosen One physically climbs the 3D stone steps with zero clipping.</item>
/// </list>
/// Strictly visual: zero collision bodies added; all Fallout 2 hex picking, navigation, blockers and checkpoints stay intact.
/// </summary>
public partial class TemplePreview
{
    private GroundPoint? _arroyoTempleEntranceAnchor;
    private Shader? _templeBrazierEmberShader;

    private const string TempleBrazierEmberShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform float phase_offset = 0.0;

float hash21(vec2 p) {
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 34.5);
    return fract(p.x * p.y);
}

// Voronoi coal-chunk field: returns (dist_to_center, edge_crack_factor, cell_seed)
vec3 coal_voronoi(vec2 p) {
    vec2 g = floor(p);
    vec2 f = fract(p);
    float d1 = 8.0;
    float d2 = 8.0;
    float best_id = 0.0;
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            vec2 o = vec2(float(x), float(y));
            vec2 c = g + o;
            vec2 rnd = vec2(hash21(c), hash21(c + vec2(41.3, 19.7)));
            vec2 diff = o + 0.16 + 0.68 * rnd - f;
            float d = dot(diff, diff);
            if (d < d1) {
                d2 = d1;
                d1 = d;
                best_id = rnd.x;
            } else if (d < d2) {
                d2 = d;
            }
        }
    }
    float edge = sqrt(d2) - sqrt(d1);
    return vec3(sqrt(d1), smoothstep(0.24, 0.02, edge), best_id);
}

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float r = length(p);
    vec3 c1 = coal_voronoi(UV * 11.0 + vec2(phase_offset, phase_offset * 0.7));
    vec3 c2 = coal_voronoi(UV * 22.0 + vec2(-phase_offset * 1.3, 3.1));

    // Breathing molten ember heat strongest near bowl center, cooling to dark charred ash near the stone rim
    float center_heat = smoothstep(1.02, 0.18, r);
    float breath = 0.78 + 0.22 * sin(TIME * 3.4 + phase_offset + c1.z * 6.28);
    float cracks = clamp(c1.y * 0.85 + c2.y * 0.45, 0.0, 1.0) * center_heat;
    float hot_core = smoothstep(0.45, 0.92, cracks) * smoothstep(0.75, 0.05, r);

    // Dark charred charcoal chunks (matte black-brown) with glowing orange-red incandescent fissures between them
    vec3 charcoal = mix(vec3(0.045, 0.032, 0.026), vec3(0.11, 0.075, 0.055), c1.z * 0.7 + (1.0 - c2.y) * 0.3);
    vec3 glow_red = vec3(1.0, 0.24, 0.02);
    vec3 glow_gold = vec3(1.0, 0.68, 0.14);
    vec3 ember_col = mix(glow_red, glow_gold, hot_core);

    ALBEDO = mix(charcoal, vec3(0.28, 0.09, 0.02), cracks * 0.75);
    ROUGHNESS = mix(0.95, 0.68, cracks);
    METALLIC = 0.0;
    EMISSION = ember_col * (cracks * 2.15 + hot_core * 1.45) * breath;
}
";

    private bool TempleEntranceElevationActive =>
        _campaign?.CurrentMap == ArroyoSceneryCatalog.TempleMapId
        && _arroyoTempleEntranceAnchor.HasValue
        && _natureEnabled
        && ArchitectureActive
        && !_natureTest
        && !_coverTallAuditTest;

    /// <summary>
    /// Returns the visual ground elevation (meters above <c>Y = 0</c>) for walkable actors, route indicators and
    /// exit highlights at layout-local ground coordinates. Returns <c>0</c> outside Map 126's central temple stairs.
    /// </summary>
    private float SampleWalkableGroundY(GroundPoint localPos) =>
        TempleEntranceElevationActive
            ? ArroyoTempleEntrance.SampleWalkableY(localPos, _arroyoTempleEntranceAnchor!.Value)
            : (KlamathTerrainActive && _klamathTerrainPlan?.StreetPlan != null && _layout != null
                ? _klamathTerrainPlan.StreetPlan.SampleSidewalkElevation(localPos, _layout.Origin)
                : 0f);

    /// <summary>
    /// Intersects a screen-space picking ray against the elevated Temple of Trials central staircase &amp; upper
    /// stone landing when active, returning the Fallout 2 hex directly under the cursor.
    /// </summary>
    private bool TryPickTempleWalkableHex(Vector3 rayOrigin, Vector3 rayDir, out int hex)
    {
        hex = -1;
        if (!TempleEntranceElevationActive || _layout == null) return false;
        if (!ArroyoTempleEntrance.TryIntersectWalkableSurface(
                rayOrigin.X, rayOrigin.Y, rayOrigin.Z,
                rayDir.X, rayDir.Y, rayDir.Z,
                _arroyoTempleEntranceAnchor!.Value,
                out GroundPoint hitLocal))
            return false;

        int? resolved = FalloutGrid.HexAt(new GroundPoint(hitLocal.X + _layout.Origin.X, hitLocal.Z + _layout.Origin.Z));
        if (!resolved.HasValue) return false;
        hex = resolved.Value;
        return true;
    }

    private void SyncTempleExitZonesElevation()
    {
        if (_exitGridZonesNode == null || !IsInstanceValid(_exitGridZonesNode)) return;
        foreach (Node child in _exitGridZonesNode.GetChildren())
        {
            if (child is not MeshInstance3D mi) continue;
            if (!mi.HasMeta("exit_cluster_center_x") || !mi.HasMeta("exit_cluster_center_z")) continue;
            float cx = (float)mi.GetMeta("exit_cluster_center_x").AsDouble();
            float cz = (float)mi.GetMeta("exit_cluster_center_z").AsDouble();
            float gy = SampleWalkableGroundY(new GroundPoint(cx, cz));
            Transform3D tf = mi.Transform;
            tf.Origin = new Vector3(tf.Origin.X, gy + 0.032f, tf.Origin.Z);
            mi.Transform = tf;
        }
    }

    private readonly Dictionary<(ulong SourceId, uint ColorRgba), StandardMaterial3D> _tintedStoneMaterialCache = new();

    private void TintNodeStoneMaterials(Node root, Color albedoMultiplier, ResourceScope resources)
    {
        uint colorKey = albedoMultiplier.ToRgba32();
        foreach (Node ch in root.FindChildren("*", nameof(MeshInstance3D), true, false))
        {
            if (ch is not MeshInstance3D mi || mi.Mesh == null) continue;
            int surfCount = mi.Mesh.GetSurfaceCount();
            for (int s = 0; s < surfCount; s++)
            {
                Material? src = mi.GetActiveMaterial(s);
                if (src is not StandardMaterial3D std) continue;
                var cacheKey = (std.GetInstanceId(), colorKey);
                if (!_tintedStoneMaterialCache.TryGetValue(cacheKey, out StandardMaterial3D? clone) || !IsInstanceValid(clone))
                {
                    clone = _resources.Own((StandardMaterial3D)std.Duplicate());
                    clone.AlbedoColor = new Color(
                        std.AlbedoColor.R * albedoMultiplier.R,
                        std.AlbedoColor.G * albedoMultiplier.G,
                        std.AlbedoColor.B * albedoMultiplier.B,
                        std.AlbedoColor.A);
                    _tintedStoneMaterialCache[cacheKey] = clone;
                }
                mi.SetSurfaceOverrideMaterial(s, clone);
            }
        }
    }

    private void BuildTempleEntranceAssembly(
        Node3D container,
        ArroyoAsset templeAsset,
        GroundPoint anchor,
        ResourceScope resources)
    {
        _arroyoTempleEntranceAnchor = anchor;
        Vector3 anchorWorld = Point(anchor, 0f);

        // 1) Hero sculpted Temple of Trials Entrance GLB:
        // Local origin is architecturally pre-centered at X=0 (doorway/face/brazier symmetry), Y=0 (base), Z=0 (brazier line).
        // Grade stone albedo subtly deeper/warmer weathered sandstone so it carries ancient Fallout 2 weight under Arroyo's sun
        // and harmonizes seamlessly with the flanking Project Mojave canyon escarpment.
        var templeNode = templeAsset.Scene.Instantiate<Node3D>();
        templeNode.Name = "TempleEntranceHeroFacade";
        var heroBasis = Basis.FromScale(new Vector3(
            ArroyoTempleEntrance.ScaleX,
            ArroyoTempleEntrance.ScaleY,
            ArroyoTempleEntrance.ScaleZ));
        templeNode.Transform = new Transform3D(heroBasis, Point(anchor, -ArroyoTempleEntrance.SinkY));
        TintNodeStoneMaterials(templeNode, new Color(0.80f, 0.74f, 0.67f), resources);
        container.AddChild(templeNode);

        // 2) Deep ancient shadowed cavern backing tucked inside the rear of the hollow entrance hallway
        var deepShadowMat = resources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("070504"),
            Roughness = 1.0f,
            Metallic = 0.0f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        });
        container.AddChild(new MeshInstance3D
        {
            Name = "TempleDoorwayDarkBack",
            Mesh = resources.Own(new BoxMesh { Size = new Vector3(4.6f, 4.4f, 0.45f) }),
            MaterialOverride = deepShadowMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = new Transform3D(Basis.Identity, anchorWorld + new Vector3(0f, ArroyoTempleEntrance.LandingFloorY + 2.0f, -12.05f))
        });

        // Subtle warm dim interior floor depth shadow just inside the threshold
        if (_caveThresholdShadowShader != null)
        {
            var threshMat = resources.Own(new ShaderMaterial { Shader = _caveThresholdShadowShader });
            container.AddChild(new MeshInstance3D
            {
                Name = "TempleDoorwayThresholdShadow",
                Mesh = resources.Own(new QuadMesh { Size = new Vector2(4.2f, 5.8f) }),
                MaterialOverride = threshMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Transform = new Transform3D(
                    new Basis(Vector3.Right, -Mathf.Pi * 0.5f),
                    anchorWorld + new Vector3(0f, ArroyoTempleEntrance.LandingFloorY + 0.025f, -8.3f))
            });
        }

        // 3) Twin burning ceremonial Temple Braziers (Left tile 17294, Right tile 17278):
        // Dark charred charcoal beds fissured with breathing molten ember cracks, restrained amber-gold animated
        // flame ribbons, gentle desert smoke wisps and flickering firelight.
        _templeBrazierEmberShader ??= _resources.Own(new Shader { Code = TempleBrazierEmberShaderCode });
        var ashCrustMat = resources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("150e0b"),
            Roughness = 0.96f,
            Metallic = 0.0f
        });
        Mesh emberMoundMesh = resources.Own(new SphereMesh { Radius = 0.48f, Height = 0.24f, RadialSegments = 18, Rings = 8 });
        Mesh ashRimMesh = resources.Own(new CylinderMesh { TopRadius = 0.54f, BottomRadius = 0.40f, Height = 0.12f, RadialSegments = 16 });
        Mesh flameQuad = resources.Own(new QuadMesh { Size = new Vector2(0.72f, 0.78f), CenterOffset = new Vector3(0f, 0.36f, 0f) });
        Mesh smokeQuad = resources.Own(new QuadMesh { Size = new Vector2(0.80f, 0.80f) });

        for (int sideIdx = 0; sideIdx < 2; sideIdx++)
        {
            float sign = sideIdx == 0 ? -1f : 1f;
            string sideTag = sideIdx == 0 ? "Left" : "Right";
            float phaseBase = sideIdx == 0 ? 0.7f : 3.9f;
            Vector3 bowlPos = anchorWorld + new Vector3(sign * ArroyoTempleEntrance.BrazierHalfSpan, ArroyoTempleEntrance.BrazierEmberY - 0.04f, 0f);

            var brazierFx = new Node3D { Name = $"TempleBrazierFire_{sideTag}", Position = bowlPos };
            var emberMat = resources.Own(new ShaderMaterial { Shader = _templeBrazierEmberShader });
            emberMat.SetShaderParameter("phase_offset", phaseBase);

            brazierFx.AddChild(new MeshInstance3D
            {
                Name = "AshBed",
                Mesh = ashRimMesh,
                MaterialOverride = ashCrustMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(0f, -0.02f, 0f)
            });
            brazierFx.AddChild(new MeshInstance3D
            {
                Name = "EmberMound",
                Mesh = emberMoundMesh,
                MaterialOverride = emberMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(0f, 0.05f, 0f)
            });

            if (_campfireFlameShader != null)
            {
                for (int r = 0; r < 3; r++)
                {
                    var fMat = resources.Own(new ShaderMaterial { Shader = _campfireFlameShader });
                    fMat.SetShaderParameter("phase_offset", phaseBase + r * 2.15f);
                    fMat.SetShaderParameter("core_color", new Color(1.0f, 0.88f, 0.38f));
                    fMat.SetShaderParameter("outer_color", new Color(1.0f, 0.34f, 0.04f));
                    float angle = r * (Mathf.Pi / 3f) + sideIdx * 0.4f;
                    float scale = r == 0 ? 0.96f : (r == 1 ? 0.84f : 0.72f);
                    brazierFx.AddChild(new MeshInstance3D
                    {
                        Name = $"Flame_{r}",
                        Mesh = flameQuad,
                        MaterialOverride = fMat,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                        Transform = new Transform3D(
                            new Basis(Vector3.Up, angle).Scaled(new Vector3(scale, scale * 0.95f, scale)),
                            new Vector3(0f, 0.06f, 0f))
                    });
                }
            }

            if (_campfireSmokeShader != null)
            {
                for (int s = 0; s < 2; s++)
                {
                    var sMat = resources.Own(new ShaderMaterial { Shader = _campfireSmokeShader });
                    sMat.SetShaderParameter("phase_offset", sideIdx * 0.37f + s * 0.50f);
                    brazierFx.AddChild(new MeshInstance3D
                    {
                        Name = $"Smoke_{s}",
                        Mesh = smokeQuad,
                        MaterialOverride = sMat,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                        Transform = new Transform3D(
                            new Basis(Vector3.Up, -0.52f + s * 0.35f),
                            new Vector3(0f, 0.62f, 0f))
                    });
                }
            }
            container.AddChild(brazierFx);

            var light = new OmniLight3D
            {
                Name = $"TempleBrazierLight_{sideTag}",
                Position = anchorWorld + new Vector3(sign * ArroyoTempleEntrance.BrazierHalfSpan, ArroyoTempleEntrance.BrazierRimY + 0.40f, 0.15f),
                LightColor = new Color("ff9234"),
                LightEnergy = 1.45f,
                OmniRange = 9.0f,
                OmniAttenuation = 1.55f,
                ShadowEnabled = false
            };
            _world.AddChild(light);
            _arroyoLights.Add(light);
        }

        // 4) Ultrawide Continuous Stratified Arroyo Mountain Cliff Escarpment (REAL Project Mojave & FO4 cliff modules!)
        BuildTempleCliffEscarpment(container, anchorWorld, resources);

        // 5) Dense Wall-to-Wall Arroyo Desert Perimeter Woodland (West, East, Cliff-Foot & South flanks)
        // Eliminates every empty desert border even on 21:9 ultrawide monitors on both Vanilla and RPU installs!
        BuildTemplePerimeterForest(container, anchor, resources);
    }

    private void BuildTempleCliffEscarpment(Node3D container, Vector3 anchorWorld, ResourceScope resources)
    {
        ArroyoAsset? cliffCanyon01 = LoadArroyoAsset(GardenCliffDir + "PM_CliffCanyon01.glb");
        ArroyoAsset? cliffCanyon02 = LoadArroyoAsset(GardenCliffDir + "PM_CliffCanyon02.glb");
        ArroyoAsset? cliffCanyon03 = LoadArroyoAsset(GardenCliffDir + "PM_CliffCanyon03.glb");
        ArroyoAsset? cliffVertA = LoadArroyoAsset(GardenCliffDir + "PM_CliffVertA.glb");
        ArroyoAsset? cliffVertB = LoadArroyoAsset(GardenCliffDir + "PM_CliffVertB.glb");
        ArroyoAsset? cliffVertC = LoadArroyoAsset(GardenCliffDir + "PM_CliffVertC.glb");

        Color cliffStoneHarmony = new(1.26f, 1.20f, 1.10f);

        void PlaceCliff(string name, ArroyoAsset? asset, float relX, float relZ, float widthX, float heightY, float depthZ, float yawDeg, float sinkY = 0.95f)
        {
            if (asset == null) return;
            float sx = Math.Max(0.01f, asset.Bounds.Size.X);
            float sy = Math.Max(0.01f, asset.Bounds.Size.Y);
            float sz = Math.Max(0.01f, asset.Bounds.Size.Z);
            bool alongZ = sz > sx;
            float yaw = Mathf.DegToRad(yawDeg) + (alongZ ? Mathf.Pi * 0.5f : 0f);
            float scaleLen = widthX / Math.Max(sx, sz);
            float scaleDep = depthZ / Math.Min(sx, sz);
            float scaleH = heightY / sy;
            Vector3 scaleVec = alongZ
                ? new Vector3(scaleDep, scaleH, scaleLen)
                : new Vector3(scaleLen, scaleH, scaleDep);
            Vector3 localAnchor = asset.Bounds.Position + new Vector3(sx * 0.5f, 0f, sz * 0.5f);
            var basis = new Basis(Vector3.Up, yaw).Scaled(scaleVec);

            var node = asset.Scene.Instantiate<Node3D>();
            node.Name = name;
            node.Transform = new Transform3D(basis, anchorWorld + new Vector3(relX, -sinkY, relZ) - basis * localAnchor);
            TintNodeStoneMaterials(node, cliffStoneHarmony, resources);
            container.AddChild(node);
        }

        // === LEFT / WEST STRATIFIED CLIFF WING (extends continuously off far-left 21:9 ultrawide edge!) ===
        PlaceCliff("TempleCliff_Left0_Shoulder",  cliffCanyon01, -13.8f, -10.4f, 16.5f, 14.8f, 11.4f,  14f, sinkY: 1.05f);
        PlaceCliff("TempleCliff_Left1_Mid",       cliffVertA,    -21.8f, -11.0f, 17.2f, 14.4f, 11.6f,   6f, sinkY: 1.05f);
        PlaceCliff("TempleCliff_Left2_Outer",     cliffCanyon02, -30.2f, -11.6f, 18.0f, 14.0f, 11.8f,  -4f, sinkY: 1.05f);
        PlaceCliff("TempleCliff_Left3_FarWestA",  cliffVertC,    -38.8f, -12.0f, 18.5f, 13.8f, 11.8f,   8f, sinkY: 1.05f);
        PlaceCliff("TempleCliff_Left4_FarWestB",  cliffCanyon01, -47.5f, -12.2f, 19.0f, 13.6f, 12.0f,  -5f, sinkY: 1.05f);
        PlaceCliff("TempleCliff_Left5_UltraWest", cliffVertB,    -56.8f, -12.6f, 19.5f, 13.4f, 12.0f,   7f, sinkY: 1.05f);
        PlaceCliff("TempleCliff_LeftButtress",    cliffCanyon03, -13.6f,  -5.8f,  9.8f,  8.0f,  6.8f,  20f, sinkY: 0.90f);

        // === RIGHT / EAST STRATIFIED CLIFF WING (extends continuously off far-right 21:9 ultrawide edge!) ===
        PlaceCliff("TempleCliff_Right0_Shoulder", cliffCanyon02,  14.2f,  -9.6f, 16.8f, 15.0f, 11.6f, -12f, sinkY: 1.05f);
        PlaceCliff("TempleCliff_Right1_Mid",      cliffVertB,     22.8f, -10.4f, 17.4f, 14.6f, 11.6f,  -5f, sinkY: 1.05f);
        PlaceCliff("TempleCliff_Right2_Outer",    cliffCanyon01,  31.6f, -11.4f, 18.2f, 14.2f, 11.8f,   8f, sinkY: 1.05f);
        PlaceCliff("TempleCliff_Right3_FarEastA", cliffVertA,     40.5f, -12.4f, 18.8f, 13.8f, 11.8f,  -7f, sinkY: 1.05f);
        PlaceCliff("TempleCliff_Right4_FarEastB", cliffCanyon02,  49.6f, -13.2f, 19.4f, 13.6f, 12.0f,   6f, sinkY: 1.05f);
        PlaceCliff("TempleCliff_Right5_UltraEast",cliffVertC,     58.8f, -14.0f, 19.8f, 13.4f, 12.0f,  -6f, sinkY: 1.05f);
        PlaceCliff("TempleCliff_RightButtress",   cliffCanyon03,  13.8f,  -5.6f, 10.2f,  8.6f,  7.0f, -18f, sinkY: 0.90f);

        // === TOWERING REAR MOUNTAIN CREST (closes full ultrawide upper horizon behind the carved Temple brow!) ===
        PlaceCliff("TempleCliff_Rear00_UltraL",   cliffCanyon01, -46.0f, -21.0f, 24.0f, 17.0f, 14.5f,   4f, sinkY: 0.90f);
        PlaceCliff("TempleCliff_Rear0_FarLeft",   cliffVertB,    -28.0f, -20.5f, 23.0f, 17.4f, 14.2f,  -6f, sinkY: 0.90f);
        PlaceCliff("TempleCliff_Rear1_Left",      cliffCanyon02, -12.5f, -19.8f, 23.0f, 17.8f, 14.2f,   5f, sinkY: 0.90f);
        PlaceCliff("TempleCliff_Rear2_Center",    cliffVertA,      1.5f, -19.6f, 23.0f, 17.6f, 14.2f,  -3f, sinkY: 0.90f);
        PlaceCliff("TempleCliff_Rear3_Right",     cliffCanyon01,  16.5f, -19.6f, 23.0f, 17.4f, 14.2f,   7f, sinkY: 0.90f);
        PlaceCliff("TempleCliff_Rear4_FarRight",  cliffVertC,     31.5f, -20.2f, 23.0f, 17.0f, 14.2f,  -5f, sinkY: 0.90f);
        PlaceCliff("TempleCliff_Rear5_UltraR",    cliffVertA,     48.0f, -21.2f, 24.0f, 16.8f, 14.5f,   6f, sinkY: 0.90f);

        // === GROUNDING MOJAVE TALUS BOULDERS ALONG EXTENDED CLIFF FEET ===
        ArroyoAsset? darkRockA = LoadArroyoAsset(ArroyoBridgeDir + "BridgeDarkRock01.glb") ?? LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder04.glb");
        ArroyoAsset? darkRockB = LoadArroyoAsset(ArroyoBridgeDir + "BridgeDarkRock02.glb") ?? LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder04.glb");
        ArroyoAsset? boulder = LoadArroyoAsset(ArroyoOverhaulDir + "ArroyoBoulder04.glb");
        ArroyoAsset?[] rockPool = { darkRockA, darkRockB, boulder };

        (float Rx, float Rz, float Width, float ScaleY, int AssetIdx, float Yaw)[] talusRocks =
        {
            (-13.4f, -1.8f, 3.3f, 0.76f, 0, 0.5f),
            (-18.2f, -4.6f, 4.0f, 0.84f, 1, 1.9f),
            (-24.2f, -5.8f, 3.8f, 0.80f, 2, 2.7f),
            (-31.4f, -6.2f, 4.2f, 0.82f, 0, 1.2f),
            (-39.0f, -6.4f, 4.0f, 0.78f, 1, 3.8f),
            (-47.2f, -6.8f, 4.4f, 0.82f, 2, 0.9f),
            ( 14.0f, -2.2f, 3.4f, 0.78f, 1, 1.1f),
            ( 18.8f, -4.4f, 4.0f, 0.84f, 0, 4.1f),
            ( 25.2f, -5.6f, 3.9f, 0.78f, 2, 0.6f),
            ( 32.8f, -6.4f, 4.2f, 0.82f, 0, 2.4f),
            ( 41.0f, -7.2f, 4.1f, 0.80f, 1, 5.0f),
            ( 49.5f, -7.8f, 4.3f, 0.82f, 2, 1.6f),
        };
        for (int r = 0; r < talusRocks.Length; r++)
        {
            var tr = talusRocks[r];
            ArroyoAsset? asset = rockPool[tr.AssetIdx % rockPool.Length];
            if (asset == null) continue;
            var rockNode = asset.Scene.Instantiate<Node3D>();
            rockNode.Name = $"TempleCliffTalus_{r}";
            rockNode.Transform = GroundedTransform(
                asset,
                anchorWorld + new Vector3(tr.Rx, 0f, tr.Rz),
                tr.Width,
                tr.Yaw,
                sinkY: 0.30f,
                scaleYMult: tr.ScaleY);
            container.AddChild(rockNode);
        }

        // Authentic subtle dry golden desert grass tufts hugging the outer stone tower bases & plaza edges
        ArrayMesh grassMesh = BuildGoldenDesertGrassMesh(resources, variant: 0);
        (float Rx, float Rz, float W, float H, float Yaw)[] plazaAccents =
        {
            (-10.2f,  1.2f, 0.92f, 0.92f, 0.4f),
            ( -9.3f,  1.6f, 0.76f, 0.84f, 2.1f),
            ( -7.4f,  2.0f, 0.76f, 0.80f, 1.3f),
            (  7.8f,  2.0f, 0.78f, 0.82f, 3.4f),
            ( 10.6f,  1.4f, 0.94f, 0.92f, 0.9f),
            ( 11.7f,  2.4f, 0.84f, 0.86f, 4.7f),
            ( 12.6f,  3.8f, 1.02f, 0.96f, 1.8f),
            ( 13.4f,  4.2f, 0.86f, 0.88f, 5.1f),
        };
        var multi = resources.Own(new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = grassMesh,
            InstanceCount = plazaAccents.Length,
            VisibleInstanceCount = plazaAccents.Length
        });
        for (int i = 0; i < plazaAccents.Length; i++)
        {
            var g = plazaAccents[i];
            multi.SetInstanceTransform(i, GoldenGrassTransform(anchorWorld + new Vector3(g.Rx, 0f, g.Rz), g.W, g.H, g.Yaw, sinkY: 0.02f));
        }
        container.AddChild(new MultiMeshInstance3D
        {
            Name = "TemplePlazaAccentGrass",
            Multimesh = multi,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            LodBias = 1.0f
        });
    }

    /// <summary>
    /// Populates a dense, multi-layered Arroyo desert forest wrapping the West, East, cliff-foot, and South/Bottom-Left
    /// borders of <c>artemple.map</c> across full 21:9 ultrawide camera framing (eliminating all empty desert borders on
    /// both Vanilla and RPU installs while strictly keeping the open Temple forecourt, Klint's clearing, walking lane
    /// and SW Arroyo Village exit clearing 100% authentic and clear).
    /// </summary>
    private void BuildTemplePerimeterForest(Node3D container, GroundPoint templeAnchor, ResourceScope resources)
    {
        if (_layout == null) return;

        (string Path, float BaseWidth, float SinkY)[] treePalette =
        {
            (ArroyoOverhaulDir + "ArroyoTreeCedarA.glb",  2.65f, 0.06f),
            (ArroyoOverhaulDir + "ArroyoTreeCanyonA.glb", 2.45f, 0.06f),
            (ArroyoOverhaulDir + "ArroyoTreeCanyonB.glb", 2.55f, 0.06f),
            (ArroyoBridgeDir + "BridgeDeadScrub03.glb",   3.25f, 0.08f),
            (ArroyoBridgeDir + "BridgeDeadScrub04.glb",   3.35f, 0.08f),
            (ArroyoOverhaulDir + "ArroyoTreeDeadA.glb",   2.95f, 0.08f),
        };
        string[] saguaroPalette =
        {
            ArroyoVault13Dir + "V13_SaguaroCactus01.glb",
            ArroyoVault13Dir + "V13_SaguaroCactus02.glb",
            ArroyoVault13Dir + "V13_SaguaroCactus03.glb",
            ArroyoBridgeDir + "BridgeSaguaro01.glb",
            ArroyoBridgeDir + "BridgeSaguaro02.glb",
        };
        string[] scrubPalette =
        {
            ArroyoVault13Dir + "V13_Agave01.glb",
            ArroyoVault13Dir + "V13_Agave02.glb",
            ArroyoVault13Dir + "V13_CreosoteBush01.glb",
            ArroyoVault13Dir + "V13_CreosoteBush02.glb",
            ArroyoBridgeDir + "BridgeGreenBush01.glb",
            ArroyoBridgeDir + "BridgeGreenBush02.glb",
        };
        string[] rockPalette =
        {
            ArroyoBridgeDir + "BridgeDarkRock01.glb",
            ArroyoBridgeDir + "BridgeDarkRock02.glb",
            ArroyoOverhaulDir + "ArroyoBoulder04.glb",
        };
        string barrelCactusPath = ArroyoBridgeDir + "BridgeBarrelCactus.glb";

        // Reuse current-map navigation & exit-zone maps if already initialized in BuildWorld(), falling back to
        // building on demand — guaranteeing 0 perimeter trees ever sprout inside the SW Arroyo Village exit pad or on interior walkable corridor hexes!
        HexNavigation? mapNav = _navigation ?? _doors?.Navigation(_elevation) ?? (_map != null ? HexNavigation.FromMap(_map, _elevation) : null);
        ExitZoneMap? mapExits = mapNav != null ? EnsureExitZoneMap(mapNav) : _exitZoneMap;

        // Collect all existing map trees, rocks, cacti, NPCs, totems, items & exit-zone hexes so perimeter forest never collides with them!
        var occupied = new List<(GroundPoint Pos, float MinDist)>(512);
        if (mapExits != null)
        {
            foreach (int exitHex in mapExits.AllZoneHexes)
                occupied.Add((FalloutGrid.HexCenter(exitHex) - _layout.Origin, 2.25f));
        }
        foreach (PreviewObject o in _layout.Objects)
        {
            if (o.Hidden) continue;
            if (o.Kind == PreviewKind.Exit)
                occupied.Add((o.Position, 2.50f));
            else if (o.Kind == PreviewKind.Critter)
                occupied.Add((o.Position, 2.50f));
            else if (o.Kind == PreviewKind.Item)
                occupied.Add((o.Position, 1.50f));
            else if (o.Kind == PreviewKind.Scenery)
            {
                int pid = o.Source.Header.Pid;
                if (pid is 33555374) // Klint's Skull Pole totem
                    occupied.Add((o.Position, 2.20f));
                else if (pid is 33555377 or 33555378 or 33555379 or 33554751 or 33554752 or 33554753
                    or 33554496 or 33554497)
                    occupied.Add((o.Position, 1.85f));
                else if (pid is 33554522 or 33554523 or 33554524 or 33554525 or 33554710 or 33554711 or 33554712)
                    occupied.Add((o.Position, 1.45f));
            }
        }

        var batched = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var grassA = new List<Transform3D>(1024);
        var grassB = new List<Transform3D>(1024);

        Vector3 LocalFromScreen(double sx, double sy)
        {
            GroundPoint abs = MapScrollBounds.FromOriginalScreen(sx, sy);
            return Point(abs - _layout.Origin, 0f);
        }

        void QueueProp(string fullPath, Vector3 localPos, float width, float yaw, float sinkY = 0f, float scaleYMult = 1f)
        {
            ArroyoAsset? a = LoadArroyoAsset(fullPath);
            if (a == null) return;
            if (!batched.TryGetValue(fullPath, out var list))
                batched[fullPath] = list = new List<Transform3D>(128);
            list.Add(GroundedTransform(a, localPos, width, yaw, sinkY, scaleYMult));
        }

        void QueueGrass(Vector3 localPos, float width, float heightMult, float yaw, int seed)
        {
            Transform3D tf = GoldenGrassTransform(localPos, width, heightMult, yaw, sinkY: 0.02f);
            if ((seed & 1) == 0) grassA.Add(tf);
            else grassB.Add(tf);
        }

        bool IsSpotClear(double sx, double sy, float extraRadius = 0f, bool allowInInnerClearing = false)
        {
            if (!allowInInnerClearing && !ArroyoTempleEntrance.IsPerimeterForestZone(sx, sy))
                return false;
            GroundPoint abs = MapScrollBounds.FromOriginalScreen(sx, sy);
            GroundPoint loc = abs - _layout.Origin;
            if (ArroyoTempleEntrance.IsInsideTempleFootprint(loc, templeAnchor))
                return false;

            int? hex = FalloutGrid.HexAt(abs);
            if (hex.HasValue && mapExits != null && mapExits.ContainsHex(hex.Value))
                return false;

            // Never plant a visual-only tree on an interior walkable hex inside Fallout 2's playable corridor!
            if (!allowInInnerClearing && hex.HasValue && _scrollBounds != null && _scrollBounds.ContainsPlayableHex(hex.Value)
                && mapNav != null && mapNav.Walkable(hex.Value)
                && sx >= 3735.0 && sx <= 4405.0 && sy <= 940.0)
                return false;

            foreach (var (pos, minD) in occupied)
            {
                double dx = loc.X - pos.X, dz = loc.Z - pos.Z;
                double r = minD + extraRadius;
                if (dx * dx + dz * dz < r * r) return false;
            }
            return true;
        }

        void PlaceTreeCluster(double sx, double sy, int seed, float sizeMult = 1.0f)
        {
            if (!IsSpotClear(sx, sy)) return;
            GroundPoint loc = MapScrollBounds.FromOriginalScreen(sx, sy) - _layout.Origin;
            occupied.Add((loc, 1.72f));

            var t = treePalette[(int)(ArroyoHash(seed, 19) % (uint)treePalette.Length)];
            float scaleVar = (0.84f + HashFloat(seed, 31) * 0.36f) * sizeMult;
            float yaw = HashFloat(seed, 47) * Mathf.Tau;
            Vector3 pos = Point(loc, 0f);
            QueueProp(t.Path, pos, t.BaseWidth * scaleVar, yaw, t.SinkY);

            // Golden bunchgrass tufts hugging tree roots
            int tufts = (seed % 3 == 0) ? 2 : 1;
            for (int g = 0; g < tufts; g++)
            {
                float ga = HashFloat(seed + g * 17, 61) * Mathf.Tau;
                double gx = sx + MathF.Cos(ga) * (16f + g * 14f);
                double gy = sy + MathF.Sin(ga) * (11f + g * 9f);
                if (gy > ArroyoTempleEntrance.CliffFootScreenY(gx) + 8.0)
                {
                    QueueGrass(
                        LocalFromScreen(gx, gy),
                        0.82f + HashFloat(seed + g * 11, 71) * 0.36f,
                        0.86f + HashFloat(seed + g * 13, 73) * 0.32f,
                        ga,
                        seed + g);
                }
            }

            // Organic understory companions: agave/creosote bushes, Mojave boulders, barrel cacti & saguaros!
            uint sub = ArroyoHash(seed, 97) % 12u;
            float oa = HashFloat(seed, 83) * Mathf.Tau;
            double ox = sx + MathF.Cos(oa) * 28.0;
            double oy = sy + MathF.Sin(oa) * 18.0;
            if (sub <= 3u && IsSpotClear(ox, oy, extraRadius: -0.5f))
            {
                string bush = scrubPalette[(int)(ArroyoHash(seed, 107) % (uint)scrubPalette.Length)];
                float bw = bush.Contains("Agave", StringComparison.Ordinal) ? 1.05f : 1.38f;
                QueueProp(bush, LocalFromScreen(ox, oy), bw * (0.85f + HashFloat(seed, 109) * 0.30f), yaw + 1.2f, sinkY: 0.04f);
            }
            else if (sub is 4u or 5u && IsSpotClear(ox, oy, extraRadius: -0.4f))
            {
                string rock = rockPalette[(int)(ArroyoHash(seed, 113) % (uint)rockPalette.Length)];
                QueueProp(rock, LocalFromScreen(ox, oy), 1.35f + HashFloat(seed, 127) * 0.65f, yaw + 0.7f, sinkY: 0.16f, scaleYMult: 0.78f);
            }
            else if (sub == 6u && IsSpotClear(ox, oy))
            {
                QueueProp(barrelCactusPath, LocalFromScreen(ox, oy), 1.04f + HashFloat(seed, 131) * 0.24f, yaw, sinkY: 0.05f, scaleYMult: 1.04f);
            }
            else if (sub == 7u && IsSpotClear(ox, oy, extraRadius: 0.2f))
            {
                string sag = saguaroPalette[(int)(ArroyoHash(seed, 137) % (uint)saguaroPalette.Length)];
                QueueProp(sag, LocalFromScreen(ox, oy), 1.18f + HashFloat(seed, 139) * 0.22f, yaw, sinkY: 0.08f);
            }
        }

        // 1) Dense Main Perimeter Forest Grid covering the ENTIRE ultrawide frame (sx = 2460..5680, sy = 155..1290)
        //    Carves cleanly around the Temple facade, cliffs, open sandy courtyard, Klint's clearing & Village exit!
        int seedIdx = 1000;
        for (double sy = 155.0; sy <= 1290.0; sy += 46.0)
        {
            for (double sx = 2460.0; sx <= 5680.0; sx += 56.0)
            {
                seedIdx++;
                double jx = (HashFloat(seedIdx, 13) - 0.5f) * 34.0;
                double jy = (HashFloat(seedIdx, 29) - 0.5f) * 26.0;
                double px = sx + jx, py = sy + jy;
                if (!ArroyoTempleEntrance.IsPerimeterForestZone(px, py)) continue;

                // Slightly denser canopy in the deep outer flanks so no empty bald desert patches ever show through!
                float sizeMult = (px < 3680.0 || px > 4480.0 || py > 920.0) ? 1.06f : 0.96f;
                PlaceTreeCluster(px, py, seedIdx, sizeMult);
            }
        }

        // 2) Cliff-Foot Foothill Flora Band (matching User Image 2's iconic saguaros, agave, bushes, rocks & golden grass
        //    tucked right below the left cliff wall and hugging the upper-right cliff wall beside the right tower!)
        int footIdx = 9000;
        for (double sx = 2560.0; sx <= 3760.0; sx += 62.0)
        {
            footIdx++;
            double baseY = ArroyoTempleEntrance.CliffFootScreenY(sx) + 22.0 + (HashFloat(footIdx, 17) - 0.5f) * 18.0;
            if (!IsSpotClear(sx, baseY, extraRadius: -0.4f)) continue;
            uint pick = ArroyoHash(footIdx, 23) % 5u;
            float yaw = HashFloat(footIdx, 41) * Mathf.Tau;
            if (pick == 0u)
                QueueProp(saguaroPalette[footIdx % saguaroPalette.Length], LocalFromScreen(sx, baseY), 1.24f, yaw, sinkY: 0.08f);
            else if (pick == 1u)
                QueueProp(rockPalette[footIdx % rockPalette.Length], LocalFromScreen(sx, baseY), 1.85f, yaw, sinkY: 0.20f, scaleYMult: 0.76f);
            else if (pick == 2u)
                QueueProp(scrubPalette[footIdx % scrubPalette.Length], LocalFromScreen(sx, baseY), 1.25f, yaw, sinkY: 0.04f);
            else
                QueueProp(barrelCactusPath, LocalFromScreen(sx, baseY), 1.06f, yaw, sinkY: 0.05f, scaleYMult: 1.04f);
            QueueGrass(LocalFromScreen(sx + 14.0, baseY + 8.0), 0.95f, 0.94f, yaw, footIdx);
        }

        // Upper-right cliff-foot tree, rock & saguaro/agave accent band immediately east of the right tower (User Image 2!)
        for (double sx = 4385.0; sx <= 5580.0; sx += 52.0)
        {
            footIdx++;
            double baseY = ArroyoTempleEntrance.CliffFootScreenY(sx) + 22.0 + (HashFloat(footIdx, 19) - 0.5f) * 18.0;
            if (!IsSpotClear(sx, baseY, extraRadius: -0.4f)) continue;
            uint pick = ArroyoHash(footIdx, 31) % 5u;
            float yaw = HashFloat(footIdx, 43) * Mathf.Tau;
            if (pick == 0u)
                PlaceTreeCluster(sx, baseY + 6.0, footIdx + 400, sizeMult: 0.94f);
            else if (pick == 1u)
                QueueProp(rockPalette[footIdx % rockPalette.Length], LocalFromScreen(sx, baseY), 1.95f, yaw, sinkY: 0.22f, scaleYMult: 0.78f);
            else if (pick == 2u)
                QueueProp(saguaroPalette[footIdx % saguaroPalette.Length], LocalFromScreen(sx, baseY), 1.22f, yaw, sinkY: 0.08f);
            else
                QueueProp(scrubPalette[footIdx % scrubPalette.Length], LocalFromScreen(sx, baseY), 1.30f, yaw, sinkY: 0.04f);
            QueueGrass(LocalFromScreen(sx - 12.0, baseY + 10.0), 0.96f, 0.96f, yaw, footIdx);
        }

        // 3) Iconic Mojave boulder mound framing Klint's eastern flank (User Image 2 — strictly on non-walkable rock hexes!)
        (double Sx, double Sy, float W, float SyMult, int RockIdx, float Yaw)[] klintRocks =
        {
            (4135, 672, 1.95f, 0.82f, 0, 0.8f),
            (4168, 692, 1.65f, 0.76f, 1, 2.3f),
            (4152, 650, 1.45f, 0.72f, 2, 4.1f),
        };
        for (int k = 0; k < klintRocks.Length; k++)
        {
            var kr = klintRocks[k];
            GroundPoint abs = MapScrollBounds.FromOriginalScreen(kr.Sx, kr.Sy);
            int? hex = FalloutGrid.HexAt(abs);
            if (hex.HasValue && mapNav != null && mapNav.Walkable(hex.Value)) continue;
            QueueProp(rockPalette[kr.RockIdx % rockPalette.Length], Point(abs - _layout.Origin, 0f), kr.W, kr.Yaw, sinkY: 0.16f, scaleYMult: kr.SyMult);
            QueueGrass(Point(abs - _layout.Origin, 0f) + new Vector3(-0.55f, 0f, 0.55f), 0.85f, 0.88f, kr.Yaw, 9500 + k);
        }

        // Emit all perimeter woodland MultiMesh batches (zero per-tree scene node overhead, crisp 60+ FPS!)
        var forestRoot = new Node3D { Name = "TemplePerimeterForest" };
        foreach (var (assetPath, transforms) in batched)
        {
            if (transforms.Count == 0) continue;
            ArroyoAsset? asset = LoadArroyoAsset(assetPath);
            if (asset == null) continue;
            string stem = Path.GetFileNameWithoutExtension(assetPath);
            bool tallCutout = stem.Contains("Tree", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("Scrub", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("Saguaro", StringComparison.OrdinalIgnoreCase);

            foreach (ArroyoPart part in asset.Parts)
            {
                var multi = resources.Own(new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = part.Mesh,
                    InstanceCount = transforms.Count,
                    VisibleInstanceCount = transforms.Count
                });
                for (int i = 0; i < transforms.Count; i++)
                    multi.SetInstanceTransform(i, transforms[i] * part.Transform);
                var node = new MultiMeshInstance3D
                {
                    Name = "TempleForest_" + stem,
                    Multimesh = multi,
                    MaterialOverride = part.Material,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                    LodBias = 0.80f
                };
                if (tallCutout)
                    ApplyWallCutoutToMultiMesh(node);
                forestRoot.AddChild(node);
            }
        }

        void EmitForestGrass(string name, ArrayMesh mesh, List<Transform3D> list)
        {
            if (list.Count == 0) return;
            var multi = resources.Own(new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = mesh,
                InstanceCount = list.Count,
                VisibleInstanceCount = list.Count
            });
            for (int i = 0; i < list.Count; i++)
                multi.SetInstanceTransform(i, list[i]);
            forestRoot.AddChild(new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = multi,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                LodBias = 1.0f
            });
        }
        EmitForestGrass("TempleForestGrassA", BuildGoldenDesertGrassMesh(resources, 0), grassA);
        EmitForestGrass("TempleForestGrassB", BuildGoldenDesertGrassMesh(resources, 1), grassB);

        container.AddChild(forestRoot);
    }
}
