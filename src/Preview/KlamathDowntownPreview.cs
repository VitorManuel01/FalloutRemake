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
/// Full 3D presentation layer for Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9):
/// continuous beveled Art-Deco basalt &amp; 3-zone Buckner masonry walls, sinusoidal corrugated tin shacks,
/// sculpted Blender <c>KitV2</c> corners/windows/doorways/organic rebar ruins, Vic's Vault bulkhead doorway &amp;
/// armored shutter hatch, wall-snapped recessed &amp; vaporized 2nd-story roofs, hinge-animated 3D doors,
/// 1:1 classic furniture &amp; street fixtures, burning barrels/lamps, and all 11 Klamath exclusive 3D signs/posters.
/// Preserves every original <see cref="StaticBody3D"/> picking ID, collision shape, navigation hex, and checkpoint.
/// </summary>
public partial class TemplePreview
{
    private sealed record KlamathRoofRegion(KlamathRoofCluster Cluster, Node3D Node);
    private sealed record KlamathDoorVisual(PreviewObject Door, Node3D Pivot, float BaseYaw, bool IsFenceGate);

    private bool _klamathSceneTest;
    private Node3D? _klamathRoot;
    private KlamathWallPlan? _klamathWallPlan;
    private readonly List<KlamathRoofRegion> _klamathRoofs = new();
    private readonly Dictionary<string, KlamathDoorVisual> _klamathDoors = new(StringComparer.Ordinal);
    private readonly List<OmniLight3D> _klamathLights = new();
    private readonly Dictionary<string, string> _klamathLabels = new(StringComparer.Ordinal);
    private int _klamathWallCount, _klamathPropCount, _klamathSignCount, _klamathMissingCount;

    private bool KlamathDowntownActive => ArchitectureActive && _klamathRoot != null && IsInstanceValid(_klamathRoot);

    private void ClearKlamathDowntownState()
    {
        _klamathRoot = null;
        _klamathWallPlan = null;
        _klamathRoofs.Clear();
        _klamathDoors.Clear();
        _klamathLights.Clear();
        _klamathLabels.Clear();
        _klamathWallCount = _klamathPropCount = _klamathSignCount = _klamathMissingCount = 0;
    }

    private void BuildKlamathDowntown()
    {
        ClearKlamathDowntownState();
        if (_layout == null || _campaign == null || !ArchitectureActive
            || !KlamathSceneryCatalog.IsKlamathDowntownMap(_campaign.CurrentMap))
            return;

        _klamathRoot = new Node3D { Name = "KlamathDowntown3D" };
        _world.AddChild(_klamathRoot);

        // Reuse Arroyo campfire flame shader if needed for Klamath burning barrels & firepit
        _campfireFlameShader ??= _resources.Own(new Shader { Code = CampfireFlameShaderCode });

        // 1. Build modular walls, fences, and aligned door placements from WallFootprint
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
            // CRITICAL: baseBand = 0 for all normal walls (Axis-Z walls slope 36px vertically per tile!).
            // Use baseBand = 14 ONLY on half-jamb doorway arches so Axis-Z walls are never chopped!
            int band = (obj.Kind == PreviewKind.Wall && KlamathWallBuilder.IsDoorJambArchArt(art)) ? 14 : 0;
            return sprite == null ? Array.Empty<WallSegment>() : WallFootprint.Of(sprite, h.Tile, h.X, h.Y, _layout.Origin, baseBand: band);
        }

        string WallArt(PreviewObject o) => ArtName("art/walls/walls.lst", o.Source.Header.Fid & 0xFFF);
        string SceneryArt(PreviewObject o) => ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF);
        string ItemArt(PreviewObject o) => ArtName("art/items/items.lst", o.Source.Header.Fid & 0xFFF);

        _klamathWallPlan = KlamathWallBuilder.Build(
            _layout.Objects,
            WallArt,
            SceneryArt,
            ResolveFootprint,
            _klamathTerrainPlan?.RoofClusters,
            _layout.Origin);

        var wallsNode = new Node3D { Name = "KlamathWalls" };
        _klamathRoot.AddChild(wallsNode);

        // Emit continuous dual-sided PBR architectural walls (beveled Art-Deco, 3-zone Buckner masonry, sinusoidal shacks)
        BuildKlamathWallMeshes(wallsNode, _klamathWallPlan);
        _klamathWallCount = _klamathWallPlan.Runs.Length + _klamathWallPlan.Corners.Length + _klamathWallPlan.Ruins.Length;

        var wallBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var fenceBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        void AddBatchTransform(Dictionary<string, List<Transform3D>> dict, string path, Transform3D tf)
        {
            if (LoadArroyoAsset(path) == null) { _klamathMissingCount++; return; }
            if (!dict.TryGetValue(path, out var list))
                dict[path] = list = new List<Transform3D>();
            list.Add(tf);
        }

        // 1a. Batch sculpted Blender KitV2 exterior corners (exact Pivot = (0,0,0), outer corner at (-X, +Z) for Yaw=0)
        foreach (KlamathCornerJoint corner in _klamathWallPlan.Corners)
        {
            string? cAsset = KlamathSceneryCatalog.CornerModuleAsset(corner.Kind);
            if (cAsset == null) continue;
            AddBatchTransform(wallBatches, cAsset, new Transform3D(new Basis(Vector3.Up, corner.YawRadians), Point(corner.Center, 0f)));
        }

        // 1b. Batch sculpted Blender KitV2 windows (3 broken-glass variants!), Art-Deco doorways, inline bronze-coffer pilasters, & Vic's hero modules!
        int openSeed = 1;
        foreach (KlamathWallRun run in _klamathWallPlan.Runs)
        {
            bool isBrick = run.NegFaceStyle == KlamathWallStyle.RedBrick || run.PosFaceStyle == KlamathWallStyle.RedBrick;
            bool isShackRun = IsShackStyle(run.NegFaceStyle) || IsShackStyle(run.PosFaceStyle);
            float openYaw = run.Axis == WallAxis.X
                ? ((run.PosIsInside && !run.NegIsInside) ? Mathf.Pi : 0f)
                : ((run.NegIsInside && !run.PosIsInside) ? Mathf.Pi * 0.5f : -Mathf.Pi * 0.5f);

            foreach (KlamathWallOpening op in run.Openings)
            {
                int vSeed = (int)HashU32((int)Math.Round((op.CenterAlong + run.Perp * 3.1) * 10.0) + openSeed++);
                string? opAsset = (op.Kind == KlamathOpeningKind.Door && !isShackRun)
                    ? (run.IsInteriorDivider
                        ? KlamathSceneryCatalog.DoorwayInteriorAsset
                        : KlamathSceneryCatalog.OpeningModuleAsset(KlamathOpeningKind.ArtDecoDoor, isBrick, vSeed))
                    : KlamathSceneryCatalog.OpeningModuleAsset(op.Kind, isBrick, vSeed);
                if (opAsset == null) continue;
                AddBatchTransform(wallBatches, opAsset, new Transform3D(new Basis(Vector3.Up, openYaw), Point(run.PointAt(op.CenterAlong), 0f)));
            }
        }

        // 1c. Ruined wall segments are built procedurally by EmitRuinGeometry together with the intact walls
        //     (same materials and world-space UVs), so they no longer come from the KitV2 ruin GLBs.

        // 1c.2. Batch sculpted 3D Interior Wood-Lath & Brick-Under-Plaster Decay Modules (nec071..089 & nec115..124)!
        if (_klamathWallPlan.InteriorDecays != null)
        {
            foreach (KlamathInteriorDecayPlacement dec in _klamathWallPlan.InteriorDecays)
            {
                string decAsset = KlamathSceneryCatalog.InteriorDecayAsset(dec.Kind, dec.VariantSeed);
                AddBatchTransform(wallBatches, decAsset, new Transform3D(new Basis(Vector3.Up, dec.YawRadians), Point(dec.WallFacePos, 0f)));
            }
        }

        // 1c.3. Batch 2K Fallout 4 Exterior Facade Wear & Heavy Breach Modules aligned to Art-Deco coffer panels & Buckner brick bays!
        if (_klamathWallPlan.ExteriorWears != null)
        {
            foreach (KlamathExteriorWearPlacement extWear in _klamathWallPlan.ExteriorWears)
            {
                string extAsset = KlamathSceneryCatalog.ExteriorWearAsset(extWear.VariantSeed, extWear.HeavyDamage);
                AddBatchTransform(wallBatches, extAsset, new Transform3D(new Basis(Vector3.Up, extWear.YawRadians), Point(extWear.WallFacePos, 0f)));
            }
        }

        // 1d. Batch corral fences
        foreach (KlamathWallPiece piece in _klamathWallPlan.Pieces)
        {
            string assetPath = KlamathSceneryCatalog.WallModuleAsset(piece.Style, piece.Kind, piece.VariantSeed);
            ArroyoAsset? asset = LoadArroyoAsset(assetPath);
            if (asset == null) { _klamathMissingCount++; continue; }

            Transform3D tf = BuildKlamathWallTransform(asset.Bounds, piece);
            bool isFence = piece.Kind is KlamathWallPieceKind.FenceRail or KlamathWallPieceKind.FencePost;
            if (isFence && _klamathTerrainPlan != null)
            {
                float fenceY = _klamathTerrainPlan.SampleSurfaceHeight(piece.Center);
                tf.Origin = new Vector3(tf.Origin.X, tf.Origin.Y + fenceY, tf.Origin.Z);
            }
            var dict = isFence ? fenceBatches : wallBatches;
            if (!dict.TryGetValue(assetPath, out var list))
                dict[assetPath] = list = new List<Transform3D>();
            list.Add(tf);
            _klamathWallCount++;
        }

        EmitKlamathMultiMeshBatches(wallsNode, wallBatches, applyWallCutout: true, castShadow: true);
        EmitKlamathMultiMeshBatches(wallsNode, fenceBatches, applyWallCutout: false, castShadow: true);

        // Hide ALL provisional wall boxes & debug blocker overlays for walls handled by KlamathWallPlan
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind != PreviewKind.Wall) continue;
            if (!_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body)) continue;
            SuppressAllKlamathBodyVisuals(body);
        }

        // 2. Build precision wall-snapped per-building 3D roofs (recessed parapet roofs, sinusoidal shack roofs & vaporized 2nd-story ruins!)
        var roofsRoot = new Node3D { Name = "KlamathRoofs" };
        _klamathRoot.AddChild(roofsRoot);
        if (_klamathTerrainPlan != null)
        {
            foreach (KlamathRoofCluster cluster in _klamathTerrainPlan.RoofClusters)
            {
                var bldgNode = new Node3D { Name = cluster.Id };
                roofsRoot.AddChild(bldgNode);
                BuildKlamathFittedRoof(bldgNode, cluster, _klamathWallPlan, _layout.Origin);
                _klamathRoofs.Add(new KlamathRoofRegion(cluster, bldgNode));
            }
        }

        // 3. Build hinge-animated 3D doors aligned to their wall runs
        var doorsNode = new Node3D { Name = "KlamathDoors" };
        _klamathRoot.AddChild(doorsNode);
        var doorsByKey = _layout.Objects.Where(o => o.Kind == PreviewKind.Door).ToDictionary(o => o.Source.Key);
        foreach (KlamathDoorPlacement dp in _klamathWallPlan.Doors)
        {
            if (!doorsByKey.TryGetValue(dp.SourceKey, out PreviewObject? doorObj)) continue;
            bool isVicMainDoor = Math.Abs(dp.Center.X - 14.59) < 1.5 && Math.Abs(dp.Center.Z - (-33.50)) < 1.5;
            string doorPath = isVicMainDoor
                ? KlamathSceneryCatalog.VicIndustrialDoorAsset
                : KlamathSceneryCatalog.DoorAsset(dp.ArtName, dp.IsFenceGate);
            ArroyoAsset? asset = LoadArroyoAsset(doorPath);
            if (asset == null) { _klamathMissingCount++; continue; }

            var pivot = new Node3D { Name = $"KlaDoor_{doorObj.Source.Offset}" };
            doorsNode.AddChild(pivot);

            float baseYaw = dp.Axis == WallAxis.X ? 0f : -Mathf.Pi * 0.5f;
            Vector3 hingeOffset = dp.Axis == WallAxis.X
                ? new Vector3(-(float)(dp.Width * 0.5), 0f, 0f)
                : new Vector3(0f, 0f, -(float)(dp.Width * 0.5));
            pivot.Position = Point(dp.Center, 0f) + hingeOffset;

            Vector3 sz = asset.Bounds.Size;
            bool meshLongZ = sz.Z > sz.X;
            float meshWidth = MathF.Max(0.05f, meshLongZ ? sz.Z : sz.X);
            float meshThick = MathF.Max(0.02f, meshLongZ ? sz.X : sz.Z);
            float meshHeight = MathF.Max(0.05f, sz.Y);

            float sx = (float)dp.Width / meshWidth;
            float sy = (float)dp.Height / meshHeight;
            float targetThick = dp.IsFenceGate ? 0.14f : 0.14f;
            float st = Math.Clamp(targetThick / meshThick, 0.45f, 1.45f);

            var leaf = new Node3D { Name = "Leaf" };
            pivot.AddChild(leaf);
            leaf.Position = new Vector3((float)(dp.Width * 0.5), 0f, 0f);

            float meshRot = meshLongZ ? Mathf.Pi * 0.5f : 0f;
            Vector3 scaleVec = meshLongZ ? new Vector3(st, sy, sx) : new Vector3(sx, sy, st);
            Vector3 centerOff = new(
                -(asset.Bounds.Position.X + sz.X * 0.5f),
                -asset.Bounds.Position.Y,
                -(asset.Bounds.Position.Z + sz.Z * 0.5f));
            Basis meshBasis = new Basis(Vector3.Up, meshRot) * Basis.FromScale(scaleVec);
            var meshRootTf = new Transform3D(meshBasis, Vector3.Zero)
                * new Transform3D(Basis.Identity, centerOff);

            bool isUrbanWoodDoor = !isVicMainDoor && !dp.IsFenceGate && doorPath.Contains("Wood", StringComparison.OrdinalIgnoreCase);
            bool isUrbanMetalDoor = !isVicMainDoor && !dp.IsFenceGate && !isUrbanWoodDoor;
            foreach (ArroyoPart part in asset.Parts)
            {
                Material? rawDoorMat = part.Material ?? (part.Mesh.GetSurfaceCount() > 0 ? part.Mesh.SurfaceGetMaterial(0) : null);
                Material? doorMat = part.Material;
                if ((isUrbanWoodDoor || isUrbanMetalDoor) && rawDoorMat is BaseMaterial3D srcDoorMat)
                {
                    var dMat = _worldResources.Own((BaseMaterial3D)srcDoorMat.Duplicate());
                    // Authentic FO2 dark desaturated weathered charcoal-brown wood doors & dark matte iron doors!
                    float avgRgb = (srcDoorMat.AlbedoColor.R + srcDoorMat.AlbedoColor.G + srcDoorMat.AlbedoColor.B) / 3f;
                    dMat.AlbedoColor = isUrbanWoodDoor
                        ? new Color(avgRgb * 0.185f, avgRgb * 0.150f, avgRgb * 0.125f)
                        : new Color(avgRgb * 0.22f, avgRgb * 0.225f, avgRgb * 0.235f);
                    dMat.Roughness = MathF.Max(srcDoorMat.Roughness, 0.90f);
                    doorMat = dMat;
                }
                var mi = new MeshInstance3D
                {
                    Mesh = part.Mesh,
                    MaterialOverride = doorMat,
                    Transform = meshRootTf * part.Transform,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On
                };
                leaf.AddChild(mi);
            }

            pivot.Rotation = new Vector3(0f, baseYaw, 0f);
            _klamathDoors[dp.SourceKey] = new KlamathDoorVisual(doorObj, pivot, baseYaw, dp.IsFenceGate);
            if (_bodies.TryGetValue(dp.SourceKey, out StaticBody3D? dBody))
                SuppressAllKlamathBodyVisuals(dBody);
        }

        // 4. Build Scenery, Containers, Furniture, Street Fixtures, Flora, and 11 Exclusive Signage/Posters
        var propsNode = new Node3D { Name = "KlamathProps" };
        _klamathRoot.AddChild(propsNode);

        var propBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var brownBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        int warmLightsAdded = 0;

        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Hidden) continue;
            if (obj.Kind is not (PreviewKind.Scenery or PreviewKind.Item)) continue;

            string art = obj.Kind == PreviewKind.Item ? ItemArt(obj) : SceneryArt(obj);
            if (string.IsNullOrEmpty(art)) continue;

            if (art.Equals("block.frm", StringComparison.OrdinalIgnoreCase))
            {
                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? blkBody))
                    SuppressAllKlamathBodyVisuals(blkBody);
                continue;
            }

            KlamathPropSpec? spec = KlamathSceneryCatalog.TryResolveProp(art, obj.Source.Header.Tile);
            if (spec == null)
            {
                if (EntityPresentation.Role(obj.Source) is EntityVisualRole.Barrier or EntityVisualRole.LightSource
                    && _bodies.TryGetValue(obj.Source.Key, out StaticBody3D? auxBody))
                    SuppressAllKlamathBodyVisuals(auxBody);
                continue;
            }

            if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
            {
                body.SetMeta("prop_model", true);
                SuppressAllKlamathBodyVisuals(body);
            }

            if (spec.Category == KlamathPropCategory.SuppressOnly) continue;

            ArroyoAsset? asset = LoadArroyoAsset(spec.AssetPath);
            if (asset == null) { _klamathMissingCount++; continue; }

            float groundY = !spec.WallMounted && _klamathTerrainPlan != null
                ? _klamathTerrainPlan.SampleSurfaceHeight(obj.Position)
                : 0f;
            // Seat non-tree crops/plants 2cm deeper into curved raised 3D soil mounds so stalks & foliage never hover on slopes
            if (spec.Category == KlamathPropCategory.Flora && !spec.DisplayLabel.Equals("Tree", StringComparison.Ordinal))
                groundY -= 0.022f;
            Vector3 worldPos = Point(obj.Position, spec.HeightOffset + groundY);
            float yaw = spec.YawRadians;
            bool skipMeshOverDoor = false;

            if (spec.WallMounted && _klamathWallPlan != null)
                (worldPos, yaw, skipMeshOverDoor) = SnapToNearestKlamathWall(obj.Position, spec, yaw, _klamathWallPlan);

            if (!skipMeshOverDoor)
            {
                Transform3D tf = BuildKlamathPropTransform(asset.Bounds, worldPos, spec, yaw);

                if (spec.Category == KlamathPropCategory.Signage)
                {
                    SpawnKlamathSingleNode(propsNode, $"Sign_{obj.Source.Offset}", asset, tf, castShadow: true);
                    _klamathSignCount++;
                }
                else if (spec.TintEarthBrown)
                {
                    if (!brownBatches.TryGetValue(spec.AssetPath, out var blist))
                        brownBatches[spec.AssetPath] = blist = new List<Transform3D>();
                    blist.Add(tf);
                    _klamathPropCount++;
                }
                else
                {
                    if (!propBatches.TryGetValue(spec.AssetPath, out var plist))
                        propBatches[spec.AssetPath] = plist = new List<Transform3D>();
                    plist.Add(tf);
                    _klamathPropCount++;
                }
            }

            _klamathLabels[obj.Source.Key] = spec.DisplayLabel;

            if (spec.EmitWarmLight && warmLightsAdded < 18)
            {
                float lightY = spec.Category == KlamathPropCategory.StreetFixture && !spec.AnimatedFlame && !spec.WallMounted
                    ? 2.65f : MathF.Min(2.02f, spec.HeightOffset + 0.35f);
                var light = new OmniLight3D
                {
                    Name = $"KlaLight_{obj.Source.Offset}",
                    Position = Point(obj.Position, lightY),
                    LightColor = spec.AnimatedFlame ? new Color("ffab60") : (spec.WallMounted ? new Color("f4ece2") : new Color("fff2e2")),
                    LightEnergy = spec.AnimatedFlame ? 1.45f : (spec.WallMounted ? 0.28f : 0.62f),
                    OmniRange = spec.AnimatedFlame ? 5.6f : (spec.WallMounted ? 4.2f : 5.0f),
                    OmniAttenuation = 1.75f,
                    ShadowEnabled = false
                };
                propsNode.AddChild(light);
                _klamathLights.Add(light);
                warmLightsAdded++;
            }

            if (spec.AnimatedFlame)
            {
                AddKlamathFlame(propsNode, Point(obj.Position, groundY + (spec.Category == KlamathPropCategory.StreetFixture && spec.DisplayLabel.Contains("Barrel") ? 0.92f : 0.28f)), obj.Source.Offset);
            }
        }

        EmitKlamathMultiMeshBatches(propsNode, propBatches, applyWallCutout: false, castShadow: true);

        if (brownBatches.Count > 0)
        {
            var mireMat = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color("231b17"),
                Roughness = 0.95f,
                Metallic = 0f
            });
            EmitKlamathMultiMeshBatches(propsNode, brownBatches, applyWallCutout: false, castShadow: false, materialOverride: mireMat);
        }

        ApplyDoorVisuals(animate: false);
        UpdateKlamathRoofOcclusion();
        int winOpenings = _klamathWallPlan!.Runs.Sum(r => r.Openings.Count(o => o.Kind is KlamathOpeningKind.Window or KlamathOpeningKind.ShackWindow or KlamathOpeningKind.VicShutterHatch));
        int doorOpenings = _klamathWallPlan.Runs.Sum(r => r.Openings.Count(o => IsDoorOpeningKind(o.Kind)));
        GD.Print($"KLAMATH_DOWNTOWN_3D_OK: {_klamathWallPlan.Runs.Length} continuous runs ({winOpenings} windows/shutters, {doorOpenings} doorways), {_klamathWallPlan.Corners.Length} corners, {_klamathWallPlan.Ruins.Length} KitV2 ruins, {_klamathWallPlan.Pieces.Length} fences, {_klamathRoofs.Count} wall-snapped roofs, {_klamathDoors.Count} 3D doors, {_klamathPropCount} props, {_klamathSignCount} signs ({_klamathMissingCount} missing).");
    }

    private static Transform3D BuildKlamathWallTransform(Aabb bounds, KlamathWallPiece piece)
    {
        Vector3 sz = bounds.Size;
        if (piece.Kind is KlamathWallPieceKind.CinderColumn or KlamathWallPieceKind.FencePost)
        {
            float sx = (float)piece.Length / MathF.Max(0.05f, sz.X);
            float sy = (float)piece.Height / MathF.Max(0.05f, sz.Y);
            float st = (float)piece.Thickness / MathF.Max(0.05f, sz.Z);
            Vector3 cOff = new(-(bounds.Position.X + sz.X * 0.5f), -bounds.Position.Y, -(bounds.Position.Z + sz.Z * 0.5f));
            return new Transform3D(Basis.Identity, Point(piece.Center, 0f))
                * new Transform3D(Basis.FromScale(new Vector3(sx, sy, st)), Vector3.Zero)
                * new Transform3D(Basis.Identity, cOff);
        }

        bool meshLongZ = sz.Z > sz.X;
        float meshLen = MathF.Max(0.05f, meshLongZ ? sz.Z : sz.X);
        float meshThick = MathF.Max(0.05f, meshLongZ ? sz.X : sz.Z);
        float meshH = MathF.Max(0.05f, sz.Y);

        float scaleLen = (float)piece.Length / meshLen;
        float scaleH = (float)piece.Height / meshH;
        float targetThick = piece.Style == KlamathWallStyle.DarkRuin ? MathF.Max(0.50f, meshThick * 0.65f) : (float)piece.Thickness;
        float scaleThick = Math.Clamp(targetThick / meshThick, 0.38f, 1.35f);

        float yaw = (piece.Axis, meshLongZ) switch
        {
            (WallAxis.X, false) => 0f,
            (WallAxis.X, true) => Mathf.Pi * 0.5f,
            (WallAxis.Z, false) => Mathf.Pi * 0.5f,
            (WallAxis.Z, true) => 0f,
            _ => 0f
        };

        Vector3 scaleVec = meshLongZ
            ? new Vector3(scaleThick, scaleH, scaleLen)
            : new Vector3(scaleLen, scaleH, scaleThick);

        Vector3 centerOff = new(
            -(bounds.Position.X + sz.X * 0.5f),
            -bounds.Position.Y,
            -(bounds.Position.Z + sz.Z * 0.5f));

        Basis meshBasis = new Basis(Vector3.Up, yaw) * Basis.FromScale(scaleVec);
        return new Transform3D(Basis.Identity, Point(piece.Center, 0f))
            * new Transform3D(meshBasis, Vector3.Zero)
            * new Transform3D(Basis.Identity, centerOff);
    }

    private static (Vector3 Pos, float Yaw, bool SkipMesh) SnapToNearestKlamathWall(
        GroundPoint rawPos,
        KlamathPropSpec spec,
        float defaultYaw,
        KlamathWallPlan plan)
    {
        float heightOffset = spec.HeightOffset;
        if (spec.Category == KlamathPropCategory.StreetFixture)
        {
            foreach (KlamathWallRun r in plan.Runs)
            {
                foreach (KlamathWallOpening op in r.Openings)
                {
                    if (op.Kind != KlamathOpeningKind.VicBulkheadDoor) continue;
                    GroundPoint dp = r.PointAt(op.CenterAlong);
                    if ((dp.X - rawPos.X) * (dp.X - rawPos.X) + (dp.Z - rawPos.Z) * (dp.Z - rawPos.Z) <= 2.2 * 2.2)
                        return (Point(rawPos, heightOffset), defaultYaw, true);
                }
            }
        }
        WallAxis expectedAxis = MathF.Abs(defaultYaw) > 0.7f ? WallAxis.Z : WallAxis.X;
        double bestDist = 1.85;
        KlamathWallRun? best = null;
        foreach (KlamathWallRun run in plan.Runs)
        {
            if (run.Axis != expectedAxis) continue;
            double along = expectedAxis == WallAxis.X ? rawPos.X : rawPos.Z;
            double perp = expectedAxis == WallAxis.X ? rawPos.Z : rawPos.X;
            if (along < run.From - 0.45 || along > run.To + 0.45) continue;
            double d = Math.Abs(perp - run.Perp);
            if (d < bestDist)
            {
                bestDist = d;
                best = run;
            }
        }

        if (best == null)
            return (Point(rawPos, heightOffset), defaultYaw, false);

        double alongVal = expectedAxis == WallAxis.X ? rawPos.X : rawPos.Z;
        // Center/clamp wall-mounted signage (e.g. Golden Gecko sign klasign2!) into the solid bay between windows/doorways so signs NEVER cover windows!
        if (spec.Category == KlamathPropCategory.Signage && best.Openings.Length > 0)
        {
            double signHalf = spec.TargetWidth * 0.5;
            bool overlapsOpening = best.Openings.Any(o => Math.Abs(alongVal - o.CenterAlong) < o.Width * 0.5 + signHalf + 0.06);
            if (overlapsOpening)
            {
                var orderedOps = best.Openings.OrderBy(o => o.CenterAlong).ToArray();
                var clearBays = new List<(double A0, double A1)>();
                double cur = best.From + 0.18;
                foreach (var o in orderedOps)
                {
                    double cut0 = o.CenterAlong - o.Width * 0.5 - 0.10;
                    double cut1 = o.CenterAlong + o.Width * 0.5 + 0.10;
                    if (cut0 - cur >= spec.TargetWidth * 0.85)
                        clearBays.Add((cur, cut0));
                    cur = Math.Max(cur, cut1);
                }
                if (best.To - 0.18 - cur >= spec.TargetWidth * 0.85)
                    clearBays.Add((cur, best.To - 0.18));

                if (clearBays.Count > 0)
                {
                    static double ClampIntoBay(double val, (double A0, double A1) b, double halfW)
                    {
                        double lo = b.A0 + halfW, hi = b.A1 - halfW;
                        return lo <= hi ? Math.Clamp(val, lo, hi) : 0.5 * (b.A0 + b.A1);
                    }

                    var chosen = clearBays.OrderBy(b => Math.Abs(ClampIntoBay(alongVal, b, signHalf) - alongVal)).First();

                    alongVal = (chosen.A1 - chosen.A0 <= spec.TargetWidth + 1.15)
                        ? 0.5 * (chosen.A0 + chosen.A1)
                        : ClampIntoBay(alongVal, chosen, signHalf);
                }
            }
        }
        // Prevent wall lanterns (wlamp3/wlamp7) from floating in the middle of doorway leaves or Vic's Vault bulkhead!
        if (spec.Category == KlamathPropCategory.StreetFixture)
        {
            foreach (KlamathWallOpening op in best.Openings)
            {
                double maxClear = op.Kind == KlamathOpeningKind.VicBulkheadDoor ? 2.15 : 0.85;
                if (!IsDoorOpeningKind(op.Kind) || Math.Abs(alongVal - op.CenterAlong) > maxClear) continue;
                if (op.Kind == KlamathOpeningKind.VicBulkheadDoor)
                    return (Point(rawPos, heightOffset), defaultYaw, true);
                heightOffset = MathF.Max(heightOffset, 2.28f);
            }
        }

        // Place flush against the camera-facing front surface (+Z for WallAxis.X; -X for WallAxis.Z) + 0.088m proud of window sills & pilasters
        double halfT = best.Thickness * 0.5 + 0.088;
        GroundPoint snapped = expectedAxis == WallAxis.X
            ? new GroundPoint(alongVal, best.Perp + halfT)
            : new GroundPoint(best.Perp - halfT, alongVal);
        return (Point(snapped, heightOffset), defaultYaw, false);
    }

    private static Transform3D BuildKlamathPropTransform(Aabb bounds, Vector3 worldPos, KlamathPropSpec spec, float yaw)
    {
        Vector3 sz = bounds.Size;
        float scale;
        if (spec.PreserveNativeScale)
        {
            scale = 1.0f;
        }
        else
        {
            float maxHoriz = MathF.Max(0.05f, MathF.Max(sz.X, sz.Z));
            float h = MathF.Max(0.05f, sz.Y);
            float sw = spec.TargetWidth / maxHoriz;
            float sh = spec.TargetHeight / h;
            scale = Math.Clamp(MathF.Min(sw, sh * 1.15f), 0.002f, 4.0f);
        }

        Vector3 centerOff = new(
            -(bounds.Position.X + sz.X * 0.5f),
            -bounds.Position.Y,
            -(bounds.Position.Z + sz.Z * 0.5f));

        return new Transform3D(Basis.Identity, worldPos)
            * new Transform3D(new Basis(Vector3.Up, yaw).Scaled(Vector3.One * scale), Vector3.Zero)
            * new Transform3D(Basis.Identity, centerOff);
    }

    private void SpawnKlamathSingleNode(Node3D parent, string name, ArroyoAsset asset, Transform3D tf, bool castShadow)
    {
        var holder = new Node3D { Name = name, Transform = tf };
        parent.AddChild(holder);
        foreach (ArroyoPart part in asset.Parts)
        {
            var mi = new MeshInstance3D
            {
                Mesh = part.Mesh,
                MaterialOverride = part.Material,
                Transform = part.Transform,
                CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off
            };
            holder.AddChild(mi);
        }
    }

    private void EmitKlamathMultiMeshBatches(
        Node3D parent,
        Dictionary<string, List<Transform3D>> batches,
        bool applyWallCutout,
        bool castShadow,
        Material? materialOverride = null)
    {
        foreach (var (assetPath, transforms) in batches)
        {
            if (transforms.Count == 0) continue;
            ArroyoAsset? asset = LoadArroyoAsset(assetPath);
            if (asset == null) continue;

            for (int pi = 0; pi < asset.Parts.Length; pi++)
            {
                ArroyoPart part = asset.Parts[pi];
                bool isKitV2 = assetPath.StartsWith(KlamathSceneryCatalog.KitV2Dir, StringComparison.OrdinalIgnoreCase);
                var mm = _worldResources.Own(new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = isKitV2 && materialOverride == null ? UnifyKlamathKitMesh(part.Mesh) : part.Mesh,
                    InstanceCount = transforms.Count
                });
                for (int i = 0; i < transforms.Count; i++)
                    mm.SetInstanceTransform(i, transforms[i] * part.Transform);

                var mmi = new MultiMeshInstance3D
                {
                    Name = $"{Path.GetFileNameWithoutExtension(assetPath)}_p{pi}",
                    Multimesh = mm,
                    MaterialOverride = materialOverride ?? part.Material,
                    CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off
                };
                if (applyWallCutout)
                {
                    if (assetPath.StartsWith(KlamathSceneryCatalog.KitV2Dir, StringComparison.OrdinalIgnoreCase))
                    {
                        bool isWearModule = assetPath.Contains("Spall", StringComparison.OrdinalIgnoreCase)
                            || assetPath.Contains("LathWall", StringComparison.OrdinalIgnoreCase)
                            || assetPath.Contains("WallHole", StringComparison.OrdinalIgnoreCase)
                            || assetPath.Contains("CeilingSoot", StringComparison.OrdinalIgnoreCase)
                            || assetPath.Contains("BaseRot", StringComparison.OrdinalIgnoreCase)
                            || assetPath.Contains("Exterior_Wear", StringComparison.OrdinalIgnoreCase)
                            || assetPath.Contains("Exterior_HeavyDmg", StringComparison.OrdinalIgnoreCase);
                        bool isInteriorWear = isWearModule && !assetPath.Contains("Exterior_", StringComparison.OrdinalIgnoreCase);

                        BaseMaterial3D? primaryMat = (mmi.MaterialOverride as BaseMaterial3D)
                            ?? (part.Mesh.GetSurfaceCount() > 0 ? part.Mesh.SurfaceGetMaterial(0) as BaseMaterial3D : null);
                        bool isWindowModule = assetPath.Contains("Window_", StringComparison.OrdinalIgnoreCase);
                        bool isAlphaBlendPart = (isWearModule || isWindowModule)
                            && primaryMat?.Transparency is BaseMaterial3D.TransparencyEnum.Alpha or BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
                        if (isAlphaBlendPart)
                            mmi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;

                        float wMode = isWearModule
                            ? (isInteriorWear ? 3f : 0f)
                            : isWindowModule ? 1f
                            : (assetPath.Contains("Interior", StringComparison.OrdinalIgnoreCase) ? 2f : 1f);

                        if (mmi.MaterialOverride is BaseMaterial3D kitMat)
                        {
                            kitMat.SetMeta("urban_weathering", wMode);
                            if ((isWearModule || isWindowModule) && kitMat.Transparency is BaseMaterial3D.TransparencyEnum.Alpha or BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass)
                                kitMat.SetMeta("decal_blend", true);
                        }
                        int sc = part.Mesh.GetSurfaceCount();
                        for (int s = 0; s < sc; s++)
                        {
                            if (part.Mesh.SurfaceGetMaterial(s) is BaseMaterial3D surfMat)
                            {
                                bool surfDecal = (isWearModule || isWindowModule)
                                    && surfMat.Transparency is BaseMaterial3D.TransparencyEnum.Alpha or BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
                                surfMat.SetMeta("urban_weathering", wMode);
                                if (surfDecal)
                                    surfMat.SetMeta("decal_blend", true);
                            }
                        }
                    }
                    ApplyWallCutoutToMultiMesh(mmi);
                }
                parent.AddChild(mmi);
            }
        }
    }

    private void AddKlamathFlame(Node3D parent, Vector3 pos, int seed)
    {
        if (_campfireFlameShader == null) return;
        var quad = _worldResources.Own(new QuadMesh { Size = new Vector2(0.42f, 0.56f) });
        var mat = _worldResources.Own(new ShaderMaterial { Shader = _campfireFlameShader });
        mat.SetShaderParameter("phase_offset", (seed % 37) * 0.43f);
        for (int i = 0; i < 2; i++)
        {
            var flame = new MeshInstance3D
            {
                Name = $"KlaFlame_{seed}_{i}",
                Mesh = quad,
                MaterialOverride = mat,
                Position = pos + new Vector3(0f, 0.24f, 0f),
                Rotation = new Vector3(0f, i * Mathf.Pi * 0.5f + 0.4f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            parent.AddChild(flame);
        }
    }

    private void PoseKlamathDoor(KlamathDoorVisual visual, bool open)
    {
        if (!IsInstanceValid(visual.Pivot)) return;
        float openDelta = visual.IsFenceGate ? Mathf.Pi * 0.45f : Mathf.Pi * 0.48f;
        visual.Pivot.Rotation = new Vector3(0f, visual.BaseYaw + (open ? openDelta : 0f), 0f);
    }

    private void UpdateKlamathRoofOcclusion()
    {
        if (_klamathRoofs.Count == 0 || _layout == null) return;
        bool baseVisible = ArchitectureActive && _hud.Filters["wall"];
        bool canReveal = _revealActor && _walkerNode != null && _elevation == _travel?.Location.Elevation;
        GroundPoint player = _walkerNode != null
            ? new GroundPoint(_walkerNode.Position.X, _walkerNode.Position.Z)
            : new GroundPoint(0, 0);

        foreach (KlamathRoofRegion reg in _klamathRoofs)
        {
            if (!IsInstanceValid(reg.Node)) continue;
            bool inside = canReveal && reg.Cluster.ContainsPoint(player, _layout.Origin, margin: 0.65);
            reg.Node.Visible = baseVisible && !inside;
        }
    }

    private static void SuppressAllKlamathBodyVisuals(Node root)
    {
        foreach (Node child in root.GetChildren())
        {
            if (child is VisualInstance3D vis)
                SuppressVisualLayerSafely(vis);
            if (child.GetChildCount() > 0)
                SuppressAllKlamathBodyVisuals(child);
        }
    }

    private void ApplyKlamathVisibility()
    {
        if (_klamathRoot == null || !IsInstanceValid(_klamathRoot)) return;
        _klamathRoot.Visible = ArchitectureActive;
        UpdateKlamathRoofOcclusion();
    }

    /// <summary>
    /// End-to-end Godot presentation &amp; visual capture verification for Klamath Downtown 3D (--klamath-scene-test).
    /// Verifies 5-layer terrain, wall-snapped roof clusters, KitV2 sculpted architecture, 3D doors, exclusive signage,
    /// building roof reveal when entering Buckner House, [O] floor toggle, and captures overview + critique close-ups.
    /// </summary>
    private async Task CheckKlamathDowntownScene()
    {
        async Task Frames(int count = 3)
        {
            for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        Assert(_campaign?.CurrentMap == PrologueWorldMap.Downtown, "Klamath scene check must start in Klamath Downtown (Map 9).");
        Assert(_klamathTerrainPlan != null && _klamathTerrainPlan.TileCount >= 3000 && _klamathTerrainPlan.RoofClusters.Length >= 10,
            $"Klamath terrain plan incomplete: tiles={_klamathTerrainPlan?.TileCount}, roofs={_klamathTerrainPlan?.RoofClusters.Length}.");
        Assert(_klamathWallPlan != null && _klamathWallPlan.Runs.Length >= 40 && _klamathWallPlan.Corners.Length >= 20
            && _klamathWallPlan.Ruins.Length == 18 && _klamathDoors.Count >= 30 && _klamathPropCount >= 300 && _klamathSignCount >= 9,
            $"Klamath Downtown 3D assembly incomplete: runs={_klamathWallPlan?.Runs.Length}, corners={_klamathWallPlan?.Corners.Length}, ruins={_klamathWallPlan?.Ruins.Length}, doors={_klamathDoors.Count}, props={_klamathPropCount}, signs={_klamathSignCount}.");
        Assert(_klamathMissingCount == 0, $"Klamath Downtown had {_klamathMissingCount} missing 3D GLB assets.");

        // 1. Toggle [O] Original Floor & restore cleanly
        SetOriginalFloor(true);
        Assert(!_klamathTerrain!.Visible && _originalFloor != null && _originalFloor.Visible, "[O] did not hide Klamath PBR terrain.");
        SetOriginalFloor(false);
        Assert(_klamathTerrain.Visible && !_floor!.Visible, "Disabling [O] did not restore Klamath PBR terrain.");

        Vector3 TilePos(int hex) => Point(FalloutGrid.HexCenter(hex) - _layout!.Origin, 0f);

        if (_capture != null)
        {
            // 2. Town arrival / Buckner House / Bulletin Board / Brahmin corral overview
            _camera.Size = 23f;
            _focus = new Vector3(-6f, 0f, -6f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "overview.png"));

            // 3. West Street: The Golden Gecko + Blades Razors vaporized 2nd-story roof + North blast crater
            _camera.Size = 18.5f;
            _focus = new Vector3(-46f, 0f, -15f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "gecko-blades.png"));

            // 4. North-East: Bathhouse + Vic's Shack (with roof ON, Bulkhead Doorway & Shutter Hatch!) + Outhouses
            _camera.Size = 18.5f;
            _focus = new Vector3(5f, 0f, -35f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "bathhouse-vics.png"));

            // 5. Close-up on Buckner House SW/NW street + STOP sign + Bulletin Board
            _camera.Size = 11.5f;
            _focus = new Vector3(-11f, 0f, -6f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "street-closeup.png"));

            // 5b. Direct Critique Close-Up Angles (matching every user screenshot!)
            // Critique 1: Dunton's Shed SW corner & corrugated eave alignment
            _camera.Size = 8.5f;
            _focus = new Vector3(-22.5f, 0f, -45.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "critique-dunton-sw.png"));

            // Critique 2: Blades East corner next to STOP sign + SE Ruined House vaporized roof
            _camera.Size = 13.5f;
            _focus = new Vector3(-34f, 0f, 3f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "critique-blades-se-ruin.png"));

            // Critique 3: Vic's Shack exterior close-up (Industrial White Door, Exhaust Pipe, Tanks, Bolted Corner, Shutter Hatch!)
            _camera.Size = 9.5f;
            _focus = new Vector3(17.5f, 0f, -31.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "critique-vics-exterior.png"));

            // Critique 4: 2K Art-Deco Relief + BrassSlot 4-coffer corner + broken-glass 2x6 windows close-up
            KlamathCornerJoint? brassCorner = _klamathWallPlan!.Corners.FirstOrDefault(c => c.Kind == KlamathCornerKind.BrassSlot);
            if (brassCorner != null)
            {
                _camera.Size = 7.4f;
                _focus = Point(brassCorner.Center, 0f) + new Vector3(1.5f, 0f, -1.2f);
                UpdateCamera();
                await Frames(4);
                await Capture(Path.ChangeExtension(_capture, "critique-artdeco-closeup.png"));
            }

            // Critique 5: Golden Gecko Sign & See-Through Broken 2x6 Windows (exact match to Images 4 & 5!)
            _camera.Size = 6.2f;
            _focus = new Vector3(-39.1f, 0f, -29.3f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "critique-gecko-sign-windows.png"));

            // Critique 6: RingCage / Fins exterior corner close-up
            KlamathCornerJoint? ringCorner = _klamathWallPlan.Corners.FirstOrDefault(c => c.Kind == KlamathCornerKind.RingCage)
                ?? _klamathWallPlan.Corners.FirstOrDefault(c => c.Kind == KlamathCornerKind.Fins);
            if (ringCorner != null)
            {
                _camera.Size = 7.4f;
                _focus = Point(ringCorner.Center, 0f) + new Vector3(1.2f, 0f, -1.0f);
                UpdateCamera();
                await Frames(4);
                await Capture(Path.ChangeExtension(_capture, "critique-ringcage-closeup.png"));
            }

            // V3 corner close-ups: of each kind, the corner whose ornament faces the camera best.
            var toCamera = new Vector2(Mathf.Sin(_yaw), Mathf.Cos(_yaw));
            foreach (KlamathCornerKind kind in new[] { KlamathCornerKind.Boss, KlamathCornerKind.Fins, KlamathCornerKind.StoneBeetle, KlamathCornerKind.StackedQuoin })
            {
                KlamathCornerJoint? best = _klamathWallPlan.Corners
                    .Where(c => c.Kind == kind)
                    .OrderByDescending(c => new Vector2(-Mathf.Cos(c.YawRadians) + Mathf.Sin(c.YawRadians), Mathf.Sin(c.YawRadians) + Mathf.Cos(c.YawRadians)).Normalized().Dot(toCamera))
                    .FirstOrDefault();
                if (best == null) continue;
                _camera.Size = 4.6f;
                _focus = Point(best.Center, 0f) + new Vector3(0f, 1.1f, 0f);
                UpdateCamera();
                await Frames(4);
                await Capture(Path.ChangeExtension(_capture, $"corner-{kind.ToString().ToLowerInvariant()}.png"));
                _camera.Size = 2.9f;
                _focus = Point(best.Center, 0f) + new Vector3(0f, 1.3f, 0f);
                UpdateCamera();
                await Frames(4);
                await Capture(Path.ChangeExtension(_capture, $"corner-{kind.ToString().ToLowerInvariant()}-close.png"));
            }

            // Ruin close-ups: the free broken ends of the first ruins.
            int ruinShot = 0;
            foreach (KlamathRuinRun ruin in _klamathWallPlan.Ruins.Where(r => !r.ConnectsAtFrom || !r.ConnectsAtTo).Take(3))
            {
                double end = !ruin.ConnectsAtTo ? ruin.To : ruin.From;
                var gp = ruin.Axis == WallAxis.X ? new GroundPoint(end, ruin.Perp) : new GroundPoint(ruin.Perp, end);
                _camera.Size = 5.2f;
                _focus = Point(gp, 0f) + new Vector3(0f, 0.9f, 0f);
                UpdateCamera();
                await Frames(4);
                await Capture(Path.ChangeExtension(_capture, $"ruin-end-{ruinShot++}.png"));
            }
            int allShot = 0;
            foreach (KlamathRuinRun ruin in _klamathWallPlan.Ruins)
            {
                double mid = 0.5 * (ruin.From + ruin.To);
                var gp = ruin.Axis == WallAxis.X ? new GroundPoint(mid, ruin.Perp) : new GroundPoint(ruin.Perp, mid);
                _camera.Size = 6.0f;
                _focus = Point(gp, 0f) + new Vector3(0f, 0.9f, 0f);
                UpdateCamera();
                await Frames(3);
                await Capture(Path.ChangeExtension(_capture, $"ruin-all-{allShot++:00}.png"));
            }
            int breachShot = 0;
            foreach (KlamathRuinRun ruin in _klamathWallPlan.Ruins.Where(r => r.ConnectsAtFrom && r.ConnectsAtTo && r.To - r.From > 0.9).Take(2))
            {
                double mid = 0.5 * (ruin.From + ruin.To);
                var gp = ruin.Axis == WallAxis.X ? new GroundPoint(mid, ruin.Perp) : new GroundPoint(ruin.Perp, mid);
                _camera.Size = 4.2f;
                _focus = Point(gp, 0f) + new Vector3(0f, 1.0f, 0f);
                UpdateCamera();
                await Frames(4);
                await Capture(Path.ChangeExtension(_capture, $"ruin-breach-{breachShot++}.png"));
            }
        }

        // 6. Test per-building roof reveal by placing player inside Buckner House
        KlamathRoofRegion? bucknerRoof = _klamathRoofs
            .OrderBy(r => Math.Abs(r.Cluster.Center.X - (-3.0)) + Math.Abs(r.Cluster.Center.Z - (-12.0)))
            .FirstOrDefault();
        Assert(bucknerRoof != null, "Could not locate Buckner House roof cluster.");
        Assert(bucknerRoof!.Node.Visible, "Buckner House roof should be visible while player is outside.");
        Vector3 savedWalkerPos = _walkerNode!.Position;
        _walkerNode.Position = Point(bucknerRoof.Cluster.Center, 0f);
        _occlusionDirty = true;
        UpdateWallOcclusion();
        await Frames(3);
        Assert(!bucknerRoof.Node.Visible, "Buckner House roof did not hide when player stood inside building.");
        Assert(_klamathRoofs.Count(r => r.Node.Visible) >= _klamathRoofs.Count - 2, "Hiding Buckner roof hid unrelated buildings.");

        if (_capture != null)
        {
            _camera.Size = 15.5f;
            _focus = Point(bucknerRoof.Cluster.Center, 0f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "buckner-interior.png"));

            // Buckner Interior Close-up (matching user screenshot 1 media_1795573371886_7843d778.jpg!)
            _camera.Size = 9.8f;
            _focus = Point(bucknerRoof.Cluster.Center, 0f) + new Vector3(1.5f, 0f, -1.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "buckner-interior-closeup.png"));

            // Blades Razors Interior (exact match to original Fallout 2 reference media_1795573386374_bab1d616.jpg!)
            _walkerNode.Position = TilePos(22934);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 13.2f;
            _focus = new Vector3(-47.2f, 0f, -11.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "blades-interior.png"));

            // Vic's Shack interior (roof revealed — shows interior timber framing, diamond mesh window, bulkhead & shutter!)
            _walkerNode.Position = TilePos(18052);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 10.5f;
            _focus = TilePos(18454);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "vics-interior.png"));

            // Bathhouse Interior (exact match to media_1795654222817_0b18fd53.jpg!)
            _walkerNode.Position = TilePos(16674);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 14.0f;
            _focus = TilePos(16674);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "bathhouse-interior.png"));

            // Golden Gecko Interior (exact match to media_1795654232814_7effb68c.jpg!)
            KlamathRoofRegion? geckoRoof = _klamathRoofs
                .OrderBy(r => Math.Abs(r.Cluster.Center.X - (-40.0)) + Math.Abs(r.Cluster.Center.Z - (-35.0)))
                .FirstOrDefault();
            if (geckoRoof != null)
            {
                _walkerNode.Position = Point(geckoRoof.Cluster.Center, 0f);
                _occlusionDirty = true;
                UpdateWallOcclusion();
                await Frames(3);
                _camera.Size = 14.2f;
                _focus = Point(geckoRoof.Cluster.Center, 0f);
                UpdateCamera();
                await Frames(4);
                await Capture(Path.ChangeExtension(_capture, "gecko-interior.png"));
            }

            // SE Ruined House Interior (exact match to media_1795654259118_bea73ca8.jpg!)
            KlamathRoofRegion? seHouseRoof = _klamathRoofs
                .OrderBy(r => Math.Abs(r.Cluster.Center.X - (-26.0)) + Math.Abs(r.Cluster.Center.Z - 7.0))
                .FirstOrDefault();
            if (seHouseRoof != null)
            {
                _walkerNode.Position = Point(seHouseRoof.Cluster.Center, 0f);
                _occlusionDirty = true;
                UpdateWallOcclusion();
                await Frames(3);
                _camera.Size = 13.5f;
                _focus = Point(seHouseRoof.Cluster.Center, 0f) + new Vector3(1.5f, 0f, 1.5f);
                UpdateCamera();
                await Frames(4);
                await Capture(Path.ChangeExtension(_capture, "se-house-interior.png"));
            }
            _walkerNode.Position = TilePos(16674);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(2);

            // Direct Critique Close-up: Bathhouse Storage Room Wall & Doorway + Re-Entrant Joint (exact match to Image 6!)
            _camera.Size = 6.8f;
            _focus = new Vector3(-0.8f, 0f, -41.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "critique-bathhouse-storage.png"));

            // Direct Critique Close-up: Clean Neutral-Grey Interior Plaster, Feathered Decay & See-Through WallHole (Images 1, 2, 3!)
            _camera.Size = 6.2f;
            _focus = new Vector3(3.6f, 0f, -45.2f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "critique-plaster-closeup.png"));

            // Ultra-Close-Up: Blades NE Ruined Room 2K Fallout 4 Wood-Lath Heavy Breach + 3D Floor Rubble & Brick Spall!
            _walkerNode.Position = TilePos(22934);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 6.4f;
            _focus = new Vector3(-47.5f, 0f, -15.8f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "critique-fo4-lath-rubble-closeup.png"));

            // Restore walker outside for exterior ruin & corner close-ups
            _walkerNode.Position = savedWalkerPos;
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);

            // NE Ruin (nec040 Turbine Boss corner + organic diagonal concrete & curved S-bent rebar!)
            _camera.Size = 9.5f;
            _focus = TilePos(15840);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "ruin-ne.png"));

            _camera.Size = 10.0f;
            _focus = TilePos(19143);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "ruin-wanted.png"));

            _camera.Size = 11.0f;
            _focus = TilePos(22958);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "ruin-firepit.png"));

            _camera.Size = 10.5f;
            _focus = TilePos(22346);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "blades-recess.png"));

            _camera.Size = 14.0f;
            _focus = TilePos(14499);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "dunton-shack.png"));
        }

        _walkerNode.Position = savedWalkerPos;
        _occlusionDirty = true;
        UpdateWallOcclusion();
        await Frames(2);
        Assert(bucknerRoof.Node.Visible, "Buckner House roof did not reappear after leaving building.");

        // 7. Test 3D door swing animation on a real Klamath door
        var sampleDoor = _klamathDoors.Values.First();
        float closedYaw = sampleDoor.Pivot.Rotation.Y;
        PoseKlamathDoor(sampleDoor, open: true);
        Assert(MathF.Abs(sampleDoor.Pivot.Rotation.Y - closedYaw) > 0.5f, "Klamath 3D door pivot did not swing open.");
        PoseKlamathDoor(sampleDoor, open: false);

        GD.Print($"KLAMATH_SCENE_TEST_OK: terrain={_klamathTerrainPlan!.TileCount}, roofs={_klamathRoofs.Count}, walls={_klamathWallCount}, doors={_klamathDoors.Count}, props={_klamathPropCount}, signs={_klamathSignCount}, missing=0.");
    }
}
