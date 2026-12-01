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
/// Full 3-elevation 3D presentation for Klamath Toxic Caves (<c>maps/klatoxcv.map</c>, Map 12 —
/// Elevations 0, 1 and 2) using the authentic assembled Fallout 4 Toxic Caves mod cell
/// (<c>Toxic Cave v1.esp</c> -> <c>AAAToxiccave01</c>, converted directly via <c>FalloutAssetPipeline</c>
/// into <c>Assets/Klamath/ToxicCaves/ModCell/Kla_Tox_Mod_E{0,1,2}_{Floor,Walls,Props}.glb</c>):
/// <list type="bullet">
///   <item>Zero invented procedural walls or synthetic floors: every cave cliff, brick sewer corridor,
///   HighTech military bunker room, glowing rad barrel, Wattz generator, elevator cab, robot pod,
///   armory shelf, server bank, office desk, locker, pipe, vent, and the mod's custom
///   <c>ElectronicLockPick1.nif</c> comes verbatim from <c>Toxic Cave v1.esp</c> at its authored
///   3D coordinates, aligned onto Fallout 2's <c>klatoxcv.map</c> hex grid per elevation;</item>
///   <item>Applies Fallout 2's circular <c>WallCutout</c> shader to every mod wall layer
///   (<c>Kla_Tox_Mod_E*_Walls.glb</c>) while keeping floors (<c>Floor</c>) and interior set dressing
///   (<c>Props</c>) solid, plus seamless glowing bubbling radioactive goo pools (<c>goop01..04</c>),
///   toxic vapor plumes (<c>steam01</c>), animated interactive mod doors (<c>_klamathDoors</c>), and
///   HD fire wall torch (<c>atorch1</c>);</item>
///   <item>Preserves 100% of Fallout 2 RPU gameplay (<c>WorldKlamathGoo</c>, <c>WorldKlamathElevator</c>,
///   <c>WorldKlamathSentry</c>, <c>WorldKlamathSmiley</c>), <c>[O]</c> Original Floor toggling, and
///   Rule §13 Layer-4 3D picking across all 3 elevations.</item>
/// </list>
/// </summary>
public partial class TemplePreview
{
    private const string KlamathToxicGooRiverShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec3 deep_color : source_color = vec3(0.06, 0.28, 0.04);
uniform vec3 slime_color : source_color = vec3(0.22, 0.76, 0.10);
uniform vec3 bubble_color : source_color = vec3(0.58, 1.00, 0.20);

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
    vec2 wp = v_world_pos.xz;
    float edge_warp = (g_noise(wp * 2.4) - 0.5) * 0.32 + (g_noise(wp * 5.8 + 4.3) - 0.5) * 0.14;
    float r = length(p) + edge_warp;
    float mask = smoothstep(0.98, 0.56, r);
    if (mask < 0.04) discard;

    float flow1 = g_noise(wp * 1.45 + vec2(TIME * 0.14, -TIME * 0.11));
    float flow2 = g_noise(wp * 3.10 + vec2(-TIME * 0.18, TIME * 0.15) + flow1 * 0.85);
    float bubbles = smoothstep(0.73, 0.88, g_noise(wp * 5.6 + vec2(TIME * 0.22, TIME * 0.26)));
    float froth = smoothstep(0.60, 0.85, flow2);

    vec3 col = mix(deep_color, slime_color, flow1 * 0.55 + froth * 0.45);
    col = mix(col, bubble_color, bubbles * 0.72);

    ALBEDO = col;
    ROUGHNESS = 0.14;
    SPECULAR = 0.85;
    EMISSION = (slime_color * (0.58 + 0.45 * flow2) + bubble_color * bubbles * 1.05) * mask;
    ALPHA = clamp(mask * 0.94, 0.0, 0.94);
}
";

    private const string KlamathToxicSteamShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded;

uniform vec3 steam_color : source_color = vec3(0.32, 0.42, 0.28);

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
    float alpha = horiz * vert * smoothstep(0.30, 0.78, puff) * 0.34;
    if (alpha < 0.02) discard;
    ALBEDO = steam_color * mix(0.72, 1.15, puff);
    ALPHA = alpha;
}
";

    private bool _klamathToxicCavesTest;
    private Shader? _klamathToxicGooShader;
    private Shader? _klamathToxicSteamShader;
    private Node3D? _klamathToxicRoot;
    private Node3D? _klamathToxicFloorNode;
    private Node3D? _klamathToxicWallsNode;
    private Node3D? _klamathToxicPropsNode;
    private Node3D? _klamathToxicFxNode;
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
        _toxicPropCount = _toxicGooCount = _toxicMissingCount = 0;
    }

    /// <summary>
    /// Calibrated per-elevation alignment transform mapping the authentic <c>Toxic Cave v1.esp</c>
    /// (<c>AAAToxiccave01</c>) mod cell GLBs (baked at 1/64 m/FO4u with pure rigid rotation) onto
    /// Fallout 2's <c>klatoxcv.map</c> hex coordinates relative to <paramref name="origin"/>
    /// (<c>PreviewLayout.Origin = FalloutGrid.HexCenter(EnteringTile)</c>).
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

    /// <summary>
    /// Exact mod doorway anchors from <c>Toxic Cave v1.esp</c> (in baked mod GLB local coordinates)
    /// so interactive animated FO4 doors snap cleanly inside the real mod doorframes.
    /// </summary>
    private static readonly (Vector3 LocalPos, WallAxis Axis, double Width, double Height)[] ToxicModDoorsE0 =
    {
        (new Vector3(0.0f, 0.0f, 12.0f), WallAxis.X, 1.32, 2.25), // BarnDoorSmR01 (Alcove Door)
    };

    private static readonly (Vector3 LocalPos, WallAxis Axis, double Width, double Height)[] ToxicModDoorsE1 =
    {
        (new Vector3(32.0f, 0.0f, -8.2645f), WallAxis.X, 1.90, 2.38), // ElevatorDoorOutUtility
        (new Vector3(26.75f, 0.0f, 3.0f), WallAxis.X, 1.62, 2.34),    // HitDoorLg01 (Generator Room Door)
    };

    private static readonly (Vector3 LocalPos, WallAxis Axis, double Width, double Height)[] ToxicModDoorsE2 =
    {
        (new Vector3(3.25f, 0.0f, -19.5f), WallAxis.Z, 1.90, 2.38),   // ElevatorDoorOutUtility (opens -X into lobby)
        (new Vector3(-1.0f, 0.0f, -17.75f), WallAxis.Z, 1.62, 2.34),  // Comm Room Entry Door
        (new Vector3(-22.0f, 0.0f, -18.0f), WallAxis.X, 1.62, 2.34),  // Comm Server Annex Door
        (new Vector3(2.0f, 0.0f, -9.0f), WallAxis.X, 1.62, 2.34),     // Central Hallway Entry Door
        (new Vector3(-2.0f, 0.0f, -5.0f), WallAxis.Z, 1.62, 2.34),    // West Bay 1 Door
        (new Vector3(-2.0f, 0.0f, 3.0f), WallAxis.Z, 1.62, 2.34),     // West Bay 2 Door
        (new Vector3(-2.0f, 0.0f, 11.0f), WallAxis.Z, 1.62, 2.34),    // West Bay 3 Door
        (new Vector3(3.0f, 0.0f, -8.0f), WallAxis.Z, 1.62, 2.34),     // East Bay 1 Door
        (new Vector3(3.0f, 0.0f, 0.0f), WallAxis.Z, 1.62, 2.34),      // East Bay 2 Door
        (new Vector3(3.0f, 0.0f, 8.0f), WallAxis.Z, 1.62, 2.34),      // East Bay 3 Door
        (new Vector3(2.0f, 0.0f, 12.0f), WallAxis.X, 1.62, 2.34),     // South Vault Door
    };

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

    private void BuildKlamathToxicCaves()
    {
        ClearKlamathToxicCavesState();
        if (_layout == null || _campaign == null || _map == null || !ArchitectureActive
            || !KlamathToxicCavesCatalog.IsKlamathToxicCavesMap(_campaign.CurrentMap))
            return;

        string SceneryArt(PreviewObject o) => ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF);
        string ItemArt(PreviewObject o) => ArtName("art/items/items.lst", o.Source.Header.Fid & 0xFFF);

        Transform3D levelTf = GetToxicModLevelTransform(_elevation, _layout.Origin);

        _klamathToxicRoot = new Node3D { Name = $"KlamathToxicCavesMod_E{_elevation}" };
        _world.AddChild(_klamathToxicRoot);

        // 1. Authentic Toxic Cave v1.esp Floor Layer + dark subterranean outer skirt
        _klamathToxicFloorNode = new Node3D { Name = $"KlamathToxicModFloor_E{_elevation}" };
        _klamathToxicRoot.AddChild(_klamathToxicFloorNode);
        if (InstantiateToxicModLayer(KlamathToxicCavesCatalog.ModCellFloorAsset(_elevation), "ModFloorMesh", levelTf, applyCutout: false, castShadows: true) is { } floorInst)
            _klamathToxicFloorNode.AddChild(floorInst);

        var skirtMesh = _worldResources.Own(new PlaneMesh { Size = new Vector2(300f, 300f) });
        var skirtMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color("100f0e"),
            Roughness = 0.98f,
            Metallic = 0f
        });
        _klamathToxicFloorNode.AddChild(new MeshInstance3D
        {
            Name = "KlamathToxicOuterSkirt",
            Mesh = skirtMesh,
            MaterialOverride = skirtMat,
            Position = new Vector3(levelTf.Origin.X, -0.55f, levelTf.Origin.Z),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });

        // 2. Authentic Toxic Cave v1.esp Walls Layer (with Fallout 2 circular WallCutout!)
        if (InstantiateToxicModLayer(KlamathToxicCavesCatalog.ModCellWallsAsset(_elevation), $"KlamathToxicModWalls_E{_elevation}", levelTf, applyCutout: true, castShadows: true) is { } wallsInst)
        {
            _klamathToxicWallsNode = wallsInst;
            _klamathToxicRoot.AddChild(wallsInst);
        }

        // 3. Authentic Toxic Cave v1.esp Props Layer (barrels, generator, pod, shelves, consoles, desks, lockers, ElectronicLockPick1!)
        if (InstantiateToxicModLayer(KlamathToxicCavesCatalog.ModCellPropsAsset(_elevation), $"KlamathToxicModProps_E{_elevation}", levelTf, applyCutout: false, castShadows: true) is { } propsInst)
        {
            _klamathToxicPropsNode = propsInst;
            _klamathToxicRoot.AddChild(propsInst);
        }

        // 4. Interactive animated mod doors synced to FO2 _doors & _klamathDoors
        var pickShapeCache = new Dictionary<Mesh, Shape3D>();
        BuildKlamathToxicDoors(_klamathToxicRoot, levelTf, SceneryArt, pickShapeCache);

        // 5. Dynamic FX (glowing radioactive goo rivers, toxic steam, wall torch fire, FO2 subterranean lights)
        //    + suppress ALL provisional placeholder cubes + register Rule §13 Layer-4 3D picking on all interactive FO2 objects!
        _klamathToxicFxNode = new Node3D { Name = $"KlamathToxicFxAndPicks_E{_elevation}" };
        _klamathToxicRoot.AddChild(_klamathToxicFxNode);
        BuildKlamathToxicEffectsAndPicking(_klamathToxicFxNode, SceneryArt, ItemArt, pickShapeCache);

        // Hide ALL provisional wall cubes on this elevation
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind == PreviewKind.Wall && _bodies.TryGetValue(obj.Source.Key, out StaticBody3D? wBody))
                SuppressAllKlamathBodyVisuals(wBody);
        }

        // Keep original FO2 hex navigation intact (zero artificial blockers breaking mod corridors!)
        RegisterKlamath3DFootprintBlockers(PrologueWorldMap.ToxicCaves, new List<(Aabb, float)>());

        GD.Print($"KLAMATH_TOXIC_3D_OK: mode=FO4_MOD_CELL, elev={_elevation}, doors={_klamathDoors.Count}, goo={_toxicGooCount}, picks={_toxicPropCount}, missing={_toxicMissingCount}.");
    }

    private void BuildKlamathToxicDoors(
        Node3D root,
        Transform3D levelTf,
        Func<PreviewObject, string> sceneryArt,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null) return;
        var doorsNode = new Node3D { Name = "KlamathToxicDoors" };
        _klamathDoorsNode = doorsNode;
        root.AddChild(doorsNode);

        var modDoorList = (_elevation switch
        {
            0 => ToxicModDoorsE0,
            1 => ToxicModDoorsE1,
            _ => ToxicModDoorsE2,
        }).Select(d => (WorldPos: levelTf * d.LocalPos, d.Axis, d.Width, d.Height)).ToList();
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

            WallAxis axis = (_elevation == 2 && isElevatorDoor)
                ? WallAxis.Z
                : (stem == "brndor01" ? WallAxis.Z : WallAxis.X);
            double width = isElevatorDoor ? 1.88 : (isBunkerDoor ? 1.56 : 1.32);
            double height = isElevatorDoor ? 2.38 : (isBunkerDoor ? 2.32 : 2.24);
            GroundPoint center = doorObj.Position;

            // Snap interactive door cleanly into the closest matching real FO4 mod doorway when nearby!
            int bestIdx = -1;
            double bestDist = 10.5;
            for (int i = 0; i < modDoorList.Count; i++)
            {
                if (usedModDoors.Contains(i)) continue;
                var md = modDoorList[i];
                if (md.Axis != axis) continue;
                double d = Math.Sqrt(Math.Pow(md.WorldPos.X - center.X, 2) + Math.Pow(md.WorldPos.Z - center.Z, 2));
                if (d < bestDist)
                {
                    bestDist = d;
                    bestIdx = i;
                }
            }
            if (bestIdx >= 0)
            {
                usedModDoors.Add(bestIdx);
                var md = modDoorList[bestIdx];
                center = new GroundPoint(md.WorldPos.X, md.WorldPos.Z);
                width = md.Width;
                height = md.Height;
            }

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
            float targetThick = isElevatorDoor ? 0.22f : (isBunkerDoor ? 0.18f : 0.12f);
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
                leaf.AddChild(new MeshInstance3D
                {
                    Mesh = part.Mesh,
                    MaterialOverride = part.Material,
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

    private void BuildKlamathToxicEffectsAndPicking(
        Node3D parent,
        Func<PreviewObject, string> sceneryArt,
        Func<PreviewObject, string> itemArt,
        Dictionary<Mesh, Shape3D> pickShapeCache)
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

                // Register clean Layer-4 3D pick box for every interactive/inspectable FO2 scenery object
                // (Power Generator, Ladders, Robot Pod, Armory Shelves, Computers, Barrels, etc. already live in the mod cell!)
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
                $"Toxic Caves authentic FO4 mod cell did not load on elevation {elev}.");
            Assert(_toxicMissingCount == 0, $"Missing {_toxicMissingCount} Toxic Caves mod assets on elevation {elev}.");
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
                    "Original floor toggle [O] did not swap Toxic Caves mod floor on elev 0.");
                SetOriginalFloor(false);
                await Frames(2);
                Assert(_klamathToxicFloorNode.Visible, "Disabling [O] did not restore Toxic Caves mod floor on elev 0.");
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
                await AssertPick3D("LadderDown (20879)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == KlamathToxicCavesCatalog.Elev0LadderDownTile && o.Source.Header.Pid == KlamathToxicCavesCatalog.LadderDownPid);
                await AssertPick3D("AlcoveLocker (23712)", o => o.Kind == PreviewKind.Item && o.Source.Header.Tile == 23712);
                await AssertPick3D("AlcoveDoor (23107)", o => o.Kind == PreviewKind.Door && o.Source.Header.Tile == KlamathToxicCavesCatalog.Elev0AlcoveDoorTile);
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
                    _focus = TilePt(19510);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e0-01-overview.png"));

                    _camera.Size = 12.5f;
                    _focus = TilePt(23508);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e0-02-alcove.png"));

                    _camera.Size = 14.5f;
                    _focus = TilePt(20879);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e0-03-ladder-down.png"));
                }
                else if (elev == 1)
                {
                    _camera.Size = 14.5f;
                    _focus = TilePt(15546);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e1-01-ladder-torch.png"));

                    _camera.Size = 22f;
                    _focus = TilePt(17696);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e1-02-sewer-goo-tunnels.png"));

                    _camera.Size = 18.5f;
                    _focus = TilePt(17452);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e1-03-bunker-vestibule-generator.png"));
                }
                else if (elev == 2)
                {
                    _camera.Size = 16.5f;
                    _focus = TilePt(14880);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e2-01-elevator-sentry-pod.png"));

                    _camera.Size = 17.5f;
                    _focus = TilePt(14896);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e2-02-comm-room.png"));

                    _camera.Size = 22.5f;
                    _focus = TilePt(19480);
                    UpdateCamera(); await Frames(4);
                    await Capture(Path.ChangeExtension(_capture, "e2-03-armory-bays-south.png"));
                }
            }
        }

        Assert(sawSmiley, "Expected Smiley the Trapper on Toxic Caves elevation 1.");
        Assert(sawSentry, "Expected Sentry Bot Mark II on Toxic Caves elevation 2.");
        ChangeElevation(0);
        await Frames(2);

        GD.Print($"KLAMATH_TOXIC_CAVES_TEST_OK: mode=FO4_MOD_CELL, elevations=3, doors={totalDoors}, goo={totalGoo}, picks={totalProps}, smiley={sawSmiley}, sentry={sawSentry}, missing={totalMissing}.");
    }
}
