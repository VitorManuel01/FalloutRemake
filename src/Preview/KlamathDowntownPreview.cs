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
    private sealed record KlamathInspectorProp(PreviewObject Obj, Aabb WorldBounds, Vector3 Center, float YawRadians, float Radius, string FilterKey);

    private bool _klamathSceneTest;
    private bool _klamathMallTest;
    private Node3D? _klamathRoot;
    private Node3D? _klamathWallsNode;
    private Node3D? _klamathRoofsNode;
    private Node3D? _klamathDoorsNode;
    private Node3D? _klamathPropsNode;
    private KlamathWallPlan? _klamathWallPlan;
    private readonly List<KlamathRoofRegion> _klamathRoofs = new();
    private readonly Dictionary<string, KlamathDoorVisual> _klamathDoors = new(StringComparer.Ordinal);
    private readonly List<OmniLight3D> _klamathLights = new();
    private readonly Dictionary<string, string> _klamathLabels = new(StringComparer.Ordinal);
    private const uint KlamathPick3DLayer = 8u; // Layer 4: real 3D mesh picking bodies (zero interference with Layer 1)
    private readonly Dictionary<string, KlamathInspectorProp> _klamathInspectorPose = new(StringComparer.Ordinal);
    private readonly List<KlamathInspectorProp> _klamathInspectorPicks = new();
    private readonly Dictionary<ulong, (PreviewObject Obj, string FilterKey)> _klamath3DPickBodies = new();
    private int _klamathWallCount, _klamathPropCount, _klamathSignCount, _klamathMissingCount;

    private bool KlamathDowntownActive => ArchitectureActive && _klamathRoot != null && IsInstanceValid(_klamathRoot);

    private void ClearKlamathDowntownState()
    {
        _klamathRoot = null;
        _klamathWallsNode = null;
        _klamathRoofsNode = null;
        _klamathDoorsNode = null;
        _klamathPropsNode = null;
        _klamathWallPlan = null;
        _klamathRoofs.Clear();
        _klamathDoors.Clear();
        _klamathLights.Clear();
        _klamathLabels.Clear();
        _klamathInspectorPose.Clear();
        _klamathInspectorPicks.Clear();
        _klamath3DPickBodies.Clear();
        _klamathWallCount = _klamathPropCount = _klamathSignCount = _klamathMissingCount = 0;
    }

    private void BuildKlamathDowntown()
    {
        ClearKlamathDowntownState();
        if (_layout == null || _campaign == null || !ArchitectureActive
            || !KlamathSceneryCatalog.IsKlamathUrbanMap(_campaign.CurrentMap))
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
        _klamathWallsNode = wallsNode;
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
                bool isWarehouseRun = run.NegFaceStyle == KlamathWallStyle.WarehouseMetal || run.PosFaceStyle == KlamathWallStyle.WarehouseMetal;
                string? opAsset = (op.Kind == KlamathOpeningKind.Door && !isShackRun && !isWarehouseRun)
                    ? (run.IsInteriorDivider
                        ? KlamathSceneryCatalog.DoorwayInteriorAsset
                        : KlamathSceneryCatalog.OpeningModuleAsset(KlamathOpeningKind.ArtDecoDoor, isBrick, vSeed))
                    : KlamathSceneryCatalog.OpeningModuleAsset(op.Kind, isBrick, vSeed);
                if (opAsset == null) continue;
                float opBaseY = op.Kind == KlamathOpeningKind.WarehouseWindow ? (float)op.BottomY : 0f;
                AddBatchTransform(wallBatches, opAsset, new Transform3D(new Basis(Vector3.Up, openYaw), Point(run.PointAt(op.CenterAlong), opBaseY)));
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
            bool isFence = piece.Kind is KlamathWallPieceKind.FenceRail or KlamathWallPieceKind.FencePost
                or KlamathWallPieceKind.ChainlinkPanel or KlamathWallPieceKind.ChainlinkDamaged or KlamathWallPieceKind.ChainlinkPost;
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
        _klamathRoofsNode = roofsRoot;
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
        _klamathDoorsNode = doorsNode;
        _klamathRoot.AddChild(doorsNode);
        var doorsByKey = _layout.Objects.Where(o => o.Kind == PreviewKind.Door).ToDictionary(o => o.Source.Key);
        foreach (KlamathDoorPlacement dp in _klamathWallPlan.Doors)
        {
            if (!doorsByKey.TryGetValue(dp.SourceKey, out PreviewObject? doorObj)) continue;
            bool isVicMainDoor = _campaign.CurrentMap == PrologueWorldMap.Downtown
                && Math.Abs(dp.Center.X - 14.59) < 1.5 && Math.Abs(dp.Center.Z - (-33.50)) < 1.5;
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

            bool isWarehouseGarageDoor = dp.ArtName.StartsWith("wareh13", StringComparison.OrdinalIgnoreCase);
            bool isUrbanWoodDoor = !isVicMainDoor && !dp.IsFenceGate && !isWarehouseGarageDoor && doorPath.Contains("Wood", StringComparison.OrdinalIgnoreCase);
            bool isUrbanMetalDoor = !isVicMainDoor && !dp.IsFenceGate && !isWarehouseGarageDoor && !isUrbanWoodDoor;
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
            // Register door pose for effortless Inspector Mode picking & yellow directional gizmo
            float halfW = (float)(dp.Width * 0.5);
            Vector3 dHalf = dp.Axis == WallAxis.X ? new Vector3(halfW, (float)(dp.Height * 0.5), 0.16f) : new Vector3(0.16f, (float)(dp.Height * 0.5), halfW);
            Vector3 dCenter = Point(dp.Center, (float)(dp.Height * 0.5));
            var doorPick = new KlamathInspectorProp(doorObj, new Aabb(dCenter - dHalf, dHalf * 2f), Point(dp.Center, 0f), baseYaw, MathF.Max(0.55f, halfW), "exit");
            _klamathInspectorPose[dp.SourceKey] = doorPick;
            _klamathInspectorPicks.Add(doorPick);
            if (_bodies.TryGetValue(dp.SourceKey, out StaticBody3D? dBody))
                SuppressAllKlamathBodyVisuals(dBody);
        }

        // 4. Build Scenery, Containers, Furniture, Street Fixtures, Flora, Signage & Classic Slaughterhouse Gore
        var propsNode = new Node3D { Name = "KlamathProps" };
        _klamathPropsNode = propsNode;
        _klamathRoot.AddChild(propsNode);

        var propBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var foliageBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var brownBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
        var pickShapeCache = new Dictionary<Mesh, Shape3D>();
        int warmLightsAdded = 0;

        // First hide invisible map blockers & unmapped auxiliary barriers/lights
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Hidden || obj.Kind is not (PreviewKind.Scenery or PreviewKind.Item)) continue;
            string art = obj.Kind == PreviewKind.Item ? ItemArt(obj) : SceneryArt(obj);
            if (string.IsNullOrEmpty(art)) continue;
            if (art.Equals("block.frm", StringComparison.OrdinalIgnoreCase)
                || (KlamathSceneryCatalog.TryResolveProp(art, obj.Source.Header.Tile) == null
                    && EntityPresentation.Role(obj.Source) is EntityVisualRole.Barrier or EntityVisualRole.LightSource))
            {
                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? auxBody))
                    SuppressAllKlamathBodyVisuals(auxBody);
            }
        }

        // Run Pure .NET multi-tile pair fusion & deduplication!
        KlamathPlannedProp[] plannedProps = KlamathSceneryCatalog.PlanProps(_layout.Objects, SceneryArt, ItemArt, _campaign.CurrentMap);

        // Three-pass placement:
        // Pass 0 places ALL beds & wide vehicle wrecks first & records their exact 3D AABBs;
        // Pass 1 places tables, desks, dressers, fixtures & clutter (pushing props cleanly outside placed beds AND wrecked cars!);
        // Pass 2 aligns dining/office/pool chairs cleanly to their placed tables/desks AND separates chairs from beds/vehicles!
        static bool IsBedPassProp(KlamathPlannedProp p) =>
            p.Spec.SnapHeadboardToWall || p.ArtStem is "bed1" or "bed2";
        static bool IsWideVehicleProp(KlamathPlannedProp p) =>
            p.Spec.Category == KlamathPropCategory.Vehicle && p.Spec.TargetWidth > 1.8f;
        static bool IsPass0AnchorProp(KlamathPlannedProp p) =>
            IsBedPassProp(p) || IsWideVehicleProp(p);
        static bool IsAlignableChair(string stem) =>
            stem is "ss104" or "ss105" or "ss108" or "ss109" or "ss110" or "ss112" or "ss114" or "ss118" or "bvs03" or "char04";
        static bool IsDiningTableStem(string stem) =>
            stem is "ss101" or "tbl1000" or "tbl2000" or "tbl3000" or "bvs26" or "bvs28" or "ltable3" or "ltable5" or "table1" or "table2" or "tblmetl2" or "tblrust4";

        var placedTables = new List<(string Stem, GroundPoint Center, double HalfX, double HalfZ, bool IsRound)>();
        var placedDesks = new List<(GroundPoint Center, float Yaw)>();
        var placedBedRects = new List<(double MinX, double MaxX, double MinZ, double MaxZ)>();
        var placedFloorBeds = new Dictionary<int, (GroundPoint Center, float MattressTopY, float Yaw)>();
        var placedVehicleRects = new List<(double MinX, double MaxX, double MinZ, double MaxZ)>();
        var solidFootprintBounds = new List<(Aabb Bounds, float ShrinkMargin)>();

        // Exact lookup of interior dark wood floor squares so interior props ground cleanly onto EmitDeck's exact Y
        // (never floating onto adjacent exterior sidewalk +0.045m or asphalt +0.10m elevations!)
        var woodFloorSquares = new HashSet<int>();
        if (_klamathTerrainPlan?.WoodFloorTiles != null)
        {
            foreach (KlamathWoodFloorTile wt in _klamathTerrainPlan.WoodFloorTiles)
                woodFloorSquares.Add(wt.Square);
        }

        float SampleKlamathPropGroundY(GroundPoint pos)
        {
            if (_klamathTerrainPlan == null) return 0f;
            int? sq = FalloutGrid.SquareAt(new GroundPoint(pos.X + _klamathTerrainPlan.Origin.X, pos.Z + _klamathTerrainPlan.Origin.Z));
            if (sq.HasValue && woodFloorSquares.Contains(sq.Value))
                return MathF.Max(0.0055f, _klamathTerrainPlan.SampleTerrainHeight(pos) + 0.0055f);
            return _klamathTerrainPlan.SampleSurfaceHeight(pos);
        }

        void PlacePlannedProp(KlamathPlannedProp planned, bool chairPass)
        {
            PreviewObject obj = planned.Primary;
            KlamathPropSpec spec = planned.Spec;

            // Suppress provisional pink obstacle boxes for EVERY planned prop (both Pass 0/1 and Pass 2 chairs!)
            foreach (string coveredKey in planned.CoveredKeys)
            {
                if (_bodies.TryGetValue(coveredKey, out StaticBody3D? body))
                {
                    body.SetMeta("prop_model", true);
                    SuppressAllKlamathBodyVisuals(body);
                }
                _klamathLabels[coveredKey] = spec.DisplayLabel;
            }

            if (spec.Category == KlamathPropCategory.SuppressOnly) return;

            if (spec.SuppressOnAsphaltOrInterior && _klamathTerrainPlan != null
                && IsKlamathAsphaltOrInterior(planned.Position, _klamathTerrainPlan))
                return;

            // Reuse klagraz's approved 5-piece authentic FO4 empty bottles & tin cans scatter for trash3.frm (PID 0x02000139 · FID 0x02000102)!
            if (planned.ArtStem == "trash3")
            {
                GroundPoint bcPos = planned.Position;
                if (_klamathWallPlan != null)
                {
                    var compactBox = new Aabb(new Vector3(-0.30f, 0f, -0.30f), new Vector3(0.60f, 0.36f, 0.60f));
                    bcPos = PushClearOfKlamathWalls(bcPos, spec with { PreserveNativeScale = true }, compactBox, spec.YawRadians, _klamathWallPlan);
                }
                BuildKlamathUrbanBottlesAndCans(propsNode, obj, planned.CoveredKeys, bcPos, spec.YawRadians, SampleKlamathPropGroundY, propBatches, pickShapeCache);
                _klamathPropCount++;
                return;
            }

            ArroyoAsset? asset = LoadArroyoAsset(spec.AssetPath);
            if (asset == null) { _klamathMissingCount++; return; }

            GroundPoint placePos = planned.Position;
            float yaw = spec.YawRadians;

            // Item 2: Position Footlocker (ID 108) cleanly centered right at the foot of its adjacent bed facing +Z toward the camera!
            if (planned.ArtStem == "footlkr1" && placedBedRects.Count > 0)
            {
                var nearBed = placedBedRects
                    .Select(b => (Rect: b, Cx: 0.5 * (b.MinX + b.MaxX), Cz: 0.5 * (b.MinZ + b.MaxZ)))
                    .OrderBy(b => (b.Cx - placePos.X) * (b.Cx - placePos.X) + (b.Cz - placePos.Z) * (b.Cz - placePos.Z))
                    .First();
                double bd2 = (nearBed.Cx - placePos.X) * (nearBed.Cx - placePos.X) + (nearBed.Cz - placePos.Z) * (nearBed.Cz - placePos.Z);
                if (bd2 <= 3.6 * 3.6)
                {
                    placePos = new GroundPoint(nearBed.Cx, nearBed.Rect.MaxZ + 0.34);
                    yaw = 0f;
                }
            }
            // Review 1: Sidewalk fixtures follow the parallel building facade behind them so Golden Gecko's streetlamp stays on the SOUTH sidewalk right beside the fire hydrant!
            if (spec.PlaceAtSidewalkCurb && _klamathTerrainPlan != null)
                placePos = SnapToKlamathSidewalkCurb(placePos, _klamathTerrainPlan, _klamathWallPlan);

            if (spec.FaceNearestStreet && _klamathTerrainPlan != null)
                yaw = ResolveNearestKlamathStreetYaw(placePos, _klamathTerrainPlan, yaw, _klamathWallPlan);

            // Review 20: Orient every indoor/outhouse wall-backed toilet strictly toward its room's doorway with tank flush against back wall!
            if (planned.ArtStem is "toilet1" or "toilet2" or "toilet5" && spec.SnapBackToWall && _klamathWallPlan != null)
            {
                (placePos, yaw) = SnapToiletFacingNearestDoor(placePos, spec, asset.Bounds, yaw, _klamathWallPlan);
            }
            // Reviews 4, 7, 12, 23: Real-AABB snapping against OUR 3D walls for beds, dressers, bookcases, couches, leaning boards & corner computer desk!
            else if ((spec.SnapBackToWall || spec.SnapHeadboardToWall) && _klamathWallPlan != null)
            {
                (placePos, yaw) = SnapBackToNearestKlamathWall(placePos, spec, asset.Bounds, yaw, _klamathWallPlan);
            }
            // Reviews 3, 21, 24: Align chairs cleanly to their placed tables/desks during Pass 2!
            else if (chairPass)
            {
                if (planned.ArtStem == "bvs03" && placedDesks.Count > 0)
                {
                    var nearDesk = placedDesks
                        .OrderBy(d => (d.Center.X - placePos.X) * (d.Center.X - placePos.X) + (d.Center.Z - placePos.Z) * (d.Center.Z - placePos.Z))
                        .First();
                    double d2 = (nearDesk.Center.X - placePos.X) * (nearDesk.Center.X - placePos.X) + (nearDesk.Center.Z - placePos.Z) * (nearDesk.Center.Z - placePos.Z);
                    if (d2 <= 3.0 * 3.0)
                    {
                        // Tuck chair neatly right in front of desk1's kneewell facing straight into the desk!
                        placePos = new GroundPoint(nearDesk.Center.X + MathF.Sin(nearDesk.Yaw) * 0.72, nearDesk.Center.Z + MathF.Cos(nearDesk.Yaw) * 0.72);
                        yaw = nearDesk.Yaw + Mathf.Pi;
                    }
                }
                else if (planned.ArtStem == "char04" && obj.Source.Header.Tile is 18874 or 18876 or 18878)
                {
                    // Review 24: All 3 Bathhouse concrete chairs face ClassicPoolTable (ID 302) cleanly clear of flamp5!
                    var poolTable = placedTables.FirstOrDefault(t => t.Stem == "tbl3000" && Math.Abs(t.Center.X - placePos.X) < 3.6 && Math.Abs(t.Center.Z - placePos.Z) < 3.6);
                    if (poolTable.Stem != null)
                        yaw = MathF.Atan2((float)(poolTable.Center.X - placePos.X), (float)(poolTable.Center.Z - placePos.Z));
                }
                else if (planned.ArtStem.StartsWith("ss1", StringComparison.Ordinal) && placedTables.Count > 0)
                {
                    var bestTbl = placedTables
                        .Select(t => (Tbl: t, Dist: Math.Sqrt((t.Center.X - placePos.X) * (t.Center.X - placePos.X) + (t.Center.Z - placePos.Z) * (t.Center.Z - placePos.Z))))
                        .OrderBy(x => x.Dist)
                        .First();
                    if (bestTbl.Dist <= 2.75)
                    {
                        var t = bestTbl.Tbl;
                        double dx = placePos.X - t.Center.X;
                        double dz = placePos.Z - t.Center.Z;
                        double len = Math.Sqrt(dx * dx + dz * dz);
                        if (len > 0.05)
                        {
                            if (t.IsRound)
                            {
                                double ux = dx / len, uz = dz / len;
                                double seatDist = Math.Max(t.HalfX, t.HalfZ) + 0.36;
                                placePos = new GroundPoint(t.Center.X + ux * seatDist, t.Center.Z + uz * seatDist);
                            }
                            else
                            {
                                // Snap onto clean orthogonal side of rectangular table (preserving side-by-side offset when 2 chairs share a long side!)
                                double normX = Math.Abs(dx) / Math.Max(0.25, t.HalfX);
                                double normZ = Math.Abs(dz) / Math.Max(0.25, t.HalfZ);
                                if (normX > normZ)
                                {
                                    double sx = dx >= 0 ? 1.0 : -1.0;
                                    double clampedZ = Math.Clamp(placePos.Z, t.Center.Z - Math.Max(0.10, t.HalfZ - 0.25), t.Center.Z + Math.Max(0.10, t.HalfZ - 0.25));
                                    placePos = new GroundPoint(t.Center.X + sx * (t.HalfX + 0.36), clampedZ);
                                }
                                else
                                {
                                    double sz = dz >= 0 ? 1.0 : -1.0;
                                    double clampedX = Math.Clamp(placePos.X, t.Center.X - Math.Max(0.10, t.HalfX - 0.25), t.Center.X + Math.Max(0.10, t.HalfX - 0.25));
                                    placePos = new GroundPoint(clampedX, t.Center.Z + sz * (t.HalfZ + 0.36));
                                }
                            }
                            // Face strictly toward the table center!
                            yaw = MathF.Atan2((float)(t.Center.X - placePos.X), (float)(t.Center.Z - placePos.Z));
                        }
                    }
                }
            }

            // Seat bedroom skeleton (arbones @ 17700) directly centered & flush on top of its same-tile floor mattress (bed2)!
            bool seatedOnFloorBed = false;
            float bedSeatTopY = 0f;
            if (planned.ArtStem == "arbones" && placedFloorBeds.TryGetValue(obj.Source.Header.Tile, out var bedSpot))
            {
                placePos = bedSpot.Center;
                yaw = bedSpot.Yaw + 0.14f;
                bedSeatTopY = bedSpot.MattressTopY;
                seatedOnFloorBed = true;
            }

            // Reviews 11, 12, 22, 26: Real-AABB wall clearance against OUR 3D walls!
            if (!seatedOnFloorBed && spec.AvoidWallClip && !spec.SnapBackToWall && !spec.SnapHeadboardToWall && _klamathWallPlan != null)
                placePos = PushClearOfKlamathWalls(placePos, spec, asset.Bounds, yaw, _klamathWallPlan);

            // Review 10: Guarantee chairs, dressers & bedroom tables NEVER overlap any placed bed's real 3D footprint!
            if (placedBedRects.Count > 0 && !IsBedPassProp(planned)
                && (chairPass || planned.ArtStem == "dresr3" || IsDiningTableStem(planned.ArtStem)))
            {
                float pScale = ComputeKlamathPropScale(asset.Bounds, spec);
                float pc = MathF.Abs(MathF.Cos(yaw)), ps = MathF.Abs(MathF.Sin(yaw));
                double phx = chairPass ? 0.34 : Math.Clamp((pc * asset.Bounds.Size.X + ps * asset.Bounds.Size.Z) * 0.5 * pScale, 0.30, 1.10);
                double phz = chairPass ? 0.34 : Math.Clamp((ps * asset.Bounds.Size.X + pc * asset.Bounds.Size.Z) * 0.5 * pScale, 0.30, 1.10);
                GroundPoint pushed = PushClearOfPlacedBeds(placePos, phx, phz, placedBedRects);
                if (pushed != placePos)
                {
                    placePos = pushed;
                    if (_klamathWallPlan != null)
                        placePos = PushClearOfKlamathWalls(placePos, spec, asset.Bounds, yaw, _klamathWallPlan);
                }
            }

            // Guarantee street fixtures (newspaper boxes, crates, barrels, trash cans, junk) NEVER embed inside any wrecked car's 3D chassis!
            if (placedVehicleRects.Count > 0 && !IsWideVehicleProp(planned) && !spec.WallMounted
                && spec.Category is not (KlamathPropCategory.Signage or KlamathPropCategory.SuppressOnly))
            {
                float vScale = ComputeKlamathPropScale(asset.Bounds, spec);
                float vc = MathF.Abs(MathF.Cos(yaw)), vs = MathF.Abs(MathF.Sin(yaw));
                double vhx = Math.Clamp((vc * asset.Bounds.Size.X + vs * asset.Bounds.Size.Z) * 0.5 * vScale, 0.24, 1.15);
                double vhz = Math.Clamp((vs * asset.Bounds.Size.X + vc * asset.Bounds.Size.Z) * 0.5 * vScale, 0.24, 1.15);
                GroundPoint pushedV = PushClearOfPlacedBeds(placePos, vhx, vhz, placedVehicleRects, pad: 0.18);
                if (pushedV != placePos)
                {
                    placePos = pushedV;
                    if (_klamathWallPlan != null)
                        placePos = PushClearOfKlamathWalls(placePos, spec, asset.Bounds, yaw, _klamathWallPlan);
                }
            }

            float groundY = 0f;
            if (!spec.WallMounted && _klamathTerrainPlan != null)
            {
                // Review 15: Sample min across 4 chassis corners + center for wide vehicle wrecks so cars NEVER hover over terrain slopes!
                if (spec.Category == KlamathPropCategory.Vehicle && spec.TargetWidth > 1.8f)
                {
                    float yc = SampleKlamathPropGroundY(placePos);
                    float y1 = SampleKlamathPropGroundY(new GroundPoint(placePos.X - 1.15, placePos.Z - 0.65));
                    float y2 = SampleKlamathPropGroundY(new GroundPoint(placePos.X + 1.15, placePos.Z - 0.65));
                    float y3 = SampleKlamathPropGroundY(new GroundPoint(placePos.X - 1.15, placePos.Z + 0.65));
                    float y4 = SampleKlamathPropGroundY(new GroundPoint(placePos.X + 1.15, placePos.Z + 0.65));
                    groundY = MathF.Min(yc, MathF.Min(MathF.Min(y1, y2), MathF.Min(y3, y4))) - 0.025f;
                }
                else
                {
                    groundY = SampleKlamathPropGroundY(placePos);
                }
            }
            if (spec.Category == KlamathPropCategory.Flora && !spec.DisplayLabel.Equals("Tree", StringComparison.Ordinal))
                groundY -= 0.022f;
            Vector3 worldPos = seatedOnFloorBed
                ? Point(placePos, bedSeatTopY)
                : Point(placePos, spec.HeightOffset + groundY);
            bool skipMeshOverDoor = false;

            if (spec.WallMounted && _klamathWallPlan != null)
                (worldPos, yaw, skipMeshOverDoor) = SnapToNearestKlamathWall(placePos, spec, yaw, _klamathWallPlan);

            if (!skipMeshOverDoor && Fo4GoreCatalog.ByName(spec.GoreSet) is { } goreSet)
            {
                // Push multi-part floor gore sets (dedbrom2, bone05) cleanly clear of nearby slaughterhouse walls!
                if (_klamathWallPlan != null && goreSet.Parts.Count > 0 && goreSet != Fo4GoreCatalog.ButcherTable && goreSet != Fo4GoreCatalog.BloodBarrel)
                {
                    Aabb? combined = null;
                    foreach (Fo4GorePart part in goreSet.Parts)
                    {
                        if (LoadArroyoAsset(part.Asset) is not { } pa) continue;
                        float sz = (float)(goreSet.MetresPerUnit * part.Size);
                        Basis pose = (new Basis(Vector3.Forward, Mathf.DegToRad((float)-part.RotZ))
                            * new Basis(Vector3.Up, Mathf.DegToRad((float)part.RotY))
                            * new Basis(Vector3.Right, Mathf.DegToRad((float)part.RotX))).Scaled(Vector3.One * sz);
                        Aabb lb = TransformAabb(pa.Bounds, new Transform3D(pose, Vector3.Zero));
                        Vector3 centre = lb.Position + lb.Size * 0.5f;
                        var off = new Vector3((float)(part.X * goreSet.MetresPerUnit) - centre.X, (float)(part.Y * goreSet.MetresPerUnit) - lb.Position.Y,
                            (float)(part.Z * goreSet.MetresPerUnit) - centre.Z);
                        Aabb pb = new(lb.Position + off, lb.Size);
                        combined = combined.HasValue ? combined.Value.Merge(pb) : pb;
                    }
                    if (combined.HasValue)
                    {
                        Aabb cb = combined.Value;
                        GroundPoint cleanPos = PushClearOfKlamathWalls(placePos, new KlamathPropSpec(goreSet.Parts[0].Asset, MathF.Max(cb.Size.X, cb.Size.Z), MathF.Max(cb.Size.Y, 1.0f),
                            KlamathPropCategory.Clutter, "Gore", PreserveNativeScale: true), cb, yaw, _klamathWallPlan);
                        float cleanGy = _klamathTerrainPlan?.SampleSurfaceHeight(cleanPos) ?? groundY;
                        worldPos = Point(cleanPos, spec.HeightOffset + cleanGy);
                    }
                }
                // A FO4 gore set (butcher's table, blood barrel, modular brahmin remains, dead brahmin, bones): models + blood decals + Layer 4 3D picking!
                Aabb? goreBounds = null;
                if (!PlaceFo4GoreSet(goreSet, worldPos, yaw, propsNode, propBatches, (partAsset, partTf) =>
                {
                    RegisterKlamath3DPickForAsset(propsNode, obj, "scenery", partAsset, partTf, pickShapeCache);
                    Aabb pb = TransformAabb(partAsset.Bounds, partTf);
                    goreBounds = goreBounds.HasValue ? goreBounds.Value.Merge(pb) : pb;
                }))
                    _klamathMissingCount++;
                if (goreBounds.HasValue)
                {
                    Aabb gb = goreBounds.Value;
                    Vector3 gCenter = new(gb.Position.X + gb.Size.X * 0.5f, gb.Position.Y, gb.Position.Z + gb.Size.Z * 0.5f);
                    float gRad = Math.Clamp(MathF.Max(gb.Size.X, gb.Size.Z) * 0.52f, 0.45f, 1.55f);
                    var gRec = new KlamathInspectorProp(obj, gb, gCenter, yaw, gRad, "scenery");
                    foreach (string coveredKey in planned.CoveredKeys) _klamathInspectorPose[coveredKey] = gRec;
                    _klamathInspectorPicks.Add(gRec);
                }
                _klamathPropCount++;
                return;
            }

            if (!skipMeshOverDoor)
            {
                Transform3D tf = BuildKlamathPropTransform(asset.Bounds, worldPos, spec, yaw);
                Aabb preBounds = TransformAabb(asset.Bounds, tf);

                bool defaultSolid = false;
                float defaultShrink = 0.10f;
                bool isTreeSolid = false;
                if (!spec.WallMounted && obj.Kind != PreviewKind.Item && planned.ArtStem is not ("traphol" or "hole2"))
                {
                    if (spec.Category == KlamathPropCategory.Vehicle) { defaultSolid = true; defaultShrink = 0.08f; }
                    else if (spec.Category == KlamathPropCategory.Container) { defaultSolid = true; defaultShrink = 0.08f; }
                    else if (spec.Category == KlamathPropCategory.StreetFixture && !spec.AnimatedFlame) { defaultSolid = true; defaultShrink = 0.06f; }
                    else if (spec.Category == KlamathPropCategory.Furniture && !IsAlignableChair(planned.ArtStem) && preBounds.Size.Y >= 0.42f) { defaultSolid = true; defaultShrink = 0.10f; }
                    else if (spec.Category == KlamathPropCategory.Flora && spec.DisplayLabel.Equals("Tree", StringComparison.Ordinal)) { defaultSolid = true; defaultShrink = 0.02f; isTreeSolid = true; }
                    else if (spec.Category == KlamathPropCategory.Clutter && preBounds.Size.Y >= 0.55f && MathF.Max(preBounds.Size.X, preBounds.Size.Z) >= 0.62f) { defaultSolid = true; defaultShrink = 0.10f; }
                }

                string effAssetPath = spec.AssetPath;
                ArroyoAsset effAsset = asset;
                bool effSolid = defaultSolid;
                float effShrink = defaultShrink;
                bool effCastShadow = true;
                bool effWallCutout = spec.Category == KlamathPropCategory.Flora && (spec.DisplayLabel is "Tree" or "Wild Plant" or "Bush");

                bool emitProp = ResolveAuthoredPropPlacement(
                    obj.Source.Key,
                    "map_object",
                    $"{spec.DisplayLabel}_{obj.Source.Offset}",
                    ref effAssetPath,
                    ref effAsset,
                    ref tf,
                    ref effSolid,
                    ref effShrink,
                    ref effCastShadow,
                    ref effWallCutout,
                    out bool hiddenByOverride,
                    sourceObject: obj);

                if (hiddenByOverride)
                    return;

                Aabb worldBounds = TransformAabb(effAsset.Bounds, tf);

                // Record tables, desks & beds during Pass 1 for Pass 2 alignment & overlap clearance!
                if (!chairPass)
                {
                    if (IsDiningTableStem(planned.ArtStem))
                    {
                        bool isRound = planned.ArtStem is "tbl1000" or "tbl2000" or "table1" or "table2";
                        placedTables.Add((planned.ArtStem, placePos, worldBounds.Size.X * 0.5, worldBounds.Size.Z * 0.5, isRound));
                    }
                    else if (planned.ArtStem == "desk1")
                    {
                        placedDesks.Add((placePos, yaw));
                    }
                    else if (spec.SnapHeadboardToWall || planned.ArtStem is "bed1" or "bed2")
                    {
                        placedBedRects.Add((worldBounds.Position.X, worldBounds.End.X, worldBounds.Position.Z, worldBounds.End.Z));
                        if (planned.ArtStem == "bed2")
                            placedFloorBeds[obj.Source.Header.Tile] = (placePos, groundY + 0.265f, yaw);
                    }
                    else if (IsWideVehicleProp(planned))
                    {
                        placedVehicleRects.Add((worldBounds.Position.X, worldBounds.End.X, worldBounds.Position.Z, worldBounds.End.Z));
                    }
                }

                // Collect solid 3D prop footprints so hex pathfinding blocks the real 3D object volumes!
                if (effSolid)
                {
                    if (isTreeSolid && string.Equals(effAssetPath, spec.AssetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        Vector3 tc = worldBounds.GetCenter();
                        solidFootprintBounds.Add((new Aabb(new Vector3(tc.X - 0.32f, worldBounds.Position.Y, tc.Z - 0.32f), new Vector3(0.64f, 2.0f, 0.64f)), effShrink));
                    }
                    else
                    {
                        solidFootprintBounds.Add((worldBounds, effShrink));
                    }
                }

                // Register actual placed 3D prop AABB & facing yaw for effortless Inspector Mode clicking & yellow directional circle!
                string filterKey = "scenery";
                bool isVerticalShaftPortal = planned.ArtStem is "traphol" or "hole2";
                Vector3 pickCenter = isVerticalShaftPortal
                    ? new(worldPos.X, groundY + 0.03f, worldPos.Z)
                    : new(worldBounds.Position.X + worldBounds.Size.X * 0.5f, worldBounds.Position.Y, worldBounds.Position.Z + worldBounds.Size.Z * 0.5f);
                float pickRad = isVerticalShaftPortal
                    ? 0.68f
                    : Math.Clamp(MathF.Max(worldBounds.Size.X, worldBounds.Size.Z) * 0.52f, 0.45f, 1.55f);
                var inspRec = new KlamathInspectorProp(obj, worldBounds, pickCenter, yaw, pickRad, filterKey);
                foreach (string coveredKey in planned.CoveredKeys)
                    _klamathInspectorPose[coveredKey] = inspRec;
                _klamathInspectorPicks.Add(inspRec);

                if (emitProp)
                {
                    bool swappedAsset = !string.Equals(effAssetPath, spec.AssetPath, StringComparison.OrdinalIgnoreCase);
                    if (swappedAsset)
                    {
                        var targetBatches = effWallCutout ? foliageBatches : propBatches;
                        if (!targetBatches.TryGetValue(effAssetPath, out var slist))
                            targetBatches[effAssetPath] = slist = new List<Transform3D>();
                        slist.Add(tf);
                        RegisterKlamath3DPickForAsset(propsNode, obj, filterKey, effAsset, tf, pickShapeCache);
                        _klamathPropCount++;
                    }
                    else if (spec.Category == KlamathPropCategory.Signage)
                    {
                        SpawnKlamathSingleNode(propsNode, $"Sign_{obj.Source.Offset}", effAsset, tf, castShadow: effCastShadow);
                        RegisterKlamath3DPickForAsset(propsNode, obj, filterKey, effAsset, tf, pickShapeCache);
                        _klamathSignCount++;
                    }
                    else if (obj.Kind == PreviewKind.Item && planned.ArtStem is "pelt2itm" or "pelt1itm" or "book" or "sledge" or "beer"
                        && _bodies.TryGetValue(obj.Source.Key, out StaticBody3D? itemBody))
                    {
                        // Attach pickupable 3D floor items (Golden Gecko Pelt, Cat's Paw Magazine, Sledgehammer, Nuka-Cola) directly to
                        // their StaticBody3D so picking them up immediately removes the 3D mesh from the floor, plus Rule 13 3D picking!
                        Transform3D localTf = new Transform3D(Basis.Identity, -itemBody.Position) * tf;
                        SpawnKlamathSingleNode(itemBody, $"PickupItem_{obj.Source.Offset}", effAsset, localTf, castShadow: effCastShadow);
                        RegisterKlamath3DPickForAsset(propsNode, obj, filterKey, effAsset, tf, pickShapeCache);
                        _klamathPropCount++;
                    }
                    else if (spec.TintEarthBrown)
                    {
                        if (!brownBatches.TryGetValue(effAssetPath, out var blist))
                            brownBatches[effAssetPath] = blist = new List<Transform3D>();
                        blist.Add(tf);
                        _klamathPropCount++;
                    }
                    else
                    {
                        // Authentic GECKO Mall weathering tints preserving full PBR textures (dark rusted newsp3/4/5, yellow-ochre arrow1/2/3, matching wood planks njunk3/4!)
                        Color? mallWeatherTint = KlamathSceneryCatalog.IsKlamathMallMap(_campaign.CurrentMap)
                            ? planned.ArtStem switch
                            {
                                "newsp3" or "newsp4" or "newsp5" => new Color(0.36f, 0.29f, 0.23f),
                                "arrow1" or "arrow2" or "arrow3" => new Color(1.25f, 0.90f, 0.32f),
                                "njunk3" or "njunk4" => new Color(0.68f, 0.60f, 0.52f),
                                _ => null
                            }
                            : null;
                        bool registerMallPick = KlamathSceneryCatalog.IsKlamathMallMap(_campaign.CurrentMap)
                            && (spec.Category is KlamathPropCategory.Vehicle or KlamathPropCategory.Container or KlamathPropCategory.Furniture or KlamathPropCategory.StreetFixture
                                || planned.ArtStem is "njunk1" or "njunk2" or "njunk3" or "njunk4" or "njunk5" or "njunk6" or "njunk7"
                                    or "rake1" or "rake3" or "brl1000" or "brl2000" or "barrel" or "barrel4" or "barrel5"
                                    or "boxes1" or "boxes2" or "boxes3" or "boxes4" or "crate1" or "crate2" or "crate3" or "crate4"
                                    or "arbones" or "rug2" or "traphol" or "hole2"
                                || planned.ArtStem.StartsWith("mstr", StringComparison.Ordinal));
                        if (mallWeatherTint.HasValue)
                        {
                            SpawnKlamathSingleNode(propsNode, $"TintedProp_{obj.Source.Offset}", effAsset, tf, castShadow: effCastShadow, albedoMultiply: mallWeatherTint.Value);
                        }
                        else
                        {
                            // Double-sided foliage & trees (Kla_Canyon_Tree_A/B/C, GreenShrub_A/B, bushes) go through
                            // foliageBatches (applyWallCutout: true) for the double-sided normal hemisphere guard & player cutout!
                            var targetBatches = effWallCutout ? foliageBatches : propBatches;
                            if (!targetBatches.TryGetValue(effAssetPath, out var plist))
                                targetBatches[effAssetPath] = plist = new List<Transform3D>();
                            plist.Add(tf);
                        }
                        if (registerMallPick || planned.ArtStem is "njunk3" or "njunk4" or "arbones")
                            RegisterKlamath3DPickForAsset(propsNode, obj, filterKey, effAsset, tf, pickShapeCache);
                        _klamathPropCount++;
                    }
                }
            }

            if (spec.EmitWarmLight && (spec.AnimatedFlame || warmLightsAdded < 20))
            {
                bool isGooseneckPole = spec.PlaceAtSidewalkCurb && spec.FaceNearestStreet;
                bool isBurningBarrel = spec.AnimatedFlame && planned.ArtStem == "barrel";
                float lightY = isGooseneckPole
                    ? 2.55f
                    : isBurningBarrel
                        ? 1.24f
                        : spec.AnimatedFlame
                            // A campfire's light hangs over its flames (70 FO4 units, 0.9 m), not among the stones it would blow out.
                            ? 70f * 0.0128f
                            : (spec.Category == KlamathPropCategory.StreetFixture && !spec.WallMounted
                                ? 2.35f : MathF.Min(2.02f, spec.HeightOffset + 0.56f));
                GroundPoint lightGround = isGooseneckPole
                    ? new GroundPoint(placePos.X + MathF.Sin(yaw) * 1.35f, placePos.Z + MathF.Cos(yaw) * 1.35f)
                    : placePos;
                var light = new OmniLight3D
                {
                    Name = $"KlaLight_{obj.Source.Offset}",
                    Position = Point(lightGround, groundY + lightY),
                    LightColor = spec.AnimatedFlame ? new Color("ff8c38") : (spec.WallMounted ? new Color("f4ece2") : new Color("fff2e2")),
                    LightEnergy = isBurningBarrel ? 1.45f : (spec.AnimatedFlame ? 1.85f : (spec.WallMounted ? 0.28f : 0.62f)),
                    OmniRange = isBurningBarrel ? 5.8f : (spec.AnimatedFlame ? 6.8f : (spec.WallMounted ? 4.2f : 5.2f)),
                    OmniAttenuation = spec.AnimatedFlame ? 1.45f : 1.75f,
                    ShadowEnabled = false
                };
                propsNode.AddChild(light);
                _klamathLights.Add(light);
                if (spec.AnimatedFlame)
                    RegisterTempleFlickerLight(light, isBurningBarrel ? TempleFireKind.Torch : TempleFireKind.Campfire, obj.Source.Offset);
                else
                    warmLightsAdded++;
            }

            if (spec.AnimatedFlame)
            {
                if (planned.ArtStem == "barrel")
                {
                    // Burning Metal Barrel (PID 0x02000001): flame rises cleanly above the 0.90m open steel drum rim!
                    Vector3 barrelFireWorld = Point(placePos, groundY + 0.90f);
                    AttachTempleHdFire(propsNode, barrelFireWorld, barrelFireWorld, TempleFireKind.Torch, obj.Source.Offset, _worldResources);
                }
                else
                {
                    // FO4's fire on the logs of its campfire: 15 units over the model's origin, the ground being the top of
                    // the ash mound FO4 rests it on (KlamathSceneryCatalog.Fo4CampfireGroundUnits), at 0.0128 m per unit.
                    Vector3 fireWorld = Point(placePos, groundY + (15f - KlamathSceneryCatalog.Fo4CampfireGroundUnits) * 0.0128f);
                    AttachTempleHdFire(propsNode, fireWorld, fireWorld, TempleFireKind.Campfire, obj.Source.Offset, _worldResources);
                }
            }
        }

        foreach (KlamathPlannedProp p in plannedProps)
            if (IsPass0AnchorProp(p)) PlacePlannedProp(p, chairPass: false);
        foreach (KlamathPlannedProp p in plannedProps)
            if (!IsPass0AnchorProp(p) && !IsAlignableChair(p.ArtStem)) PlacePlannedProp(p, chairPass: false);
        foreach (KlamathPlannedProp p in plannedProps)
            if (!IsPass0AnchorProp(p) && IsAlignableChair(p.ArtStem)) PlacePlannedProp(p, chairPass: true);

        // 4b. Classic Fallout 2 Visceral Slaughterhouse Gore for all authored dead critters in Klamath Downtown (Item 9!)
        BuildKlamathSlaughterhouseGore(propsNode, propBatches, pickShapeCache);

        EmitKlamathMultiMeshBatches(propsNode, propBatches, applyWallCutout: false, castShadow: true);
        if (foliageBatches.Count > 0)
            EmitKlamathMultiMeshBatches(propsNode, foliageBatches, applyWallCutout: true, castShadow: true);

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
        RegisterKlamath3DFootprintBlockers(_campaign.CurrentMap, solidFootprintBounds);
        int winOpenings = _klamathWallPlan!.Runs.Sum(r => r.Openings.Count(o => o.Kind is KlamathOpeningKind.Window or KlamathOpeningKind.ShackWindow or KlamathOpeningKind.VicShutterHatch or KlamathOpeningKind.WarehouseWindow));
        int doorOpenings = _klamathWallPlan.Runs.Sum(r => r.Openings.Count(o => IsDoorOpeningKind(o.Kind)));
        GD.Print($"KLAMATH_DOWNTOWN_3D_OK: {_klamathWallPlan.Runs.Length} continuous runs ({winOpenings} windows/shutters, {doorOpenings} doorways), {_klamathWallPlan.Corners.Length} corners, {_klamathWallPlan.Ruins.Length} KitV2 ruins, {_klamathWallPlan.Pieces.Length} fences, {_klamathRoofs.Count} wall-snapped roofs, {_klamathDoors.Count} 3D doors, {_klamathPropCount} props, {_klamathSignCount} signs ({_klamathMissingCount} missing).");
    }

    private static Transform3D BuildKlamathWallTransform(Aabb bounds, KlamathWallPiece piece)
    {
        Vector3 sz = bounds.Size;
        if (piece.Kind is KlamathWallPieceKind.CinderColumn or KlamathWallPieceKind.FencePost or KlamathWallPieceKind.ChainlinkPost)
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
        // Klamath Mall Warehouse Roll-Up Shutter Doors (wareh05/06/13): snap centered right inside their carved WarehouseGarageDoor wall bay!
        if (spec.DisplayLabel == "Warehouse Roll-Up Door")
        {
            double bestGD = 2.60;
            GroundPoint bestGp = rawPos;
            float bestYaw = defaultYaw;
            foreach (KlamathWallRun r in plan.Runs)
            {
                foreach (KlamathWallOpening op in r.Openings)
                {
                    if (op.Kind != KlamathOpeningKind.WarehouseGarageDoor) continue;
                    GroundPoint gp = r.PointAt(op.CenterAlong);
                    double d = Math.Sqrt((gp.X - rawPos.X) * (gp.X - rawPos.X) + (gp.Z - rawPos.Z) * (gp.Z - rawPos.Z));
                    if (d < bestGD)
                    {
                        bestGD = d;
                        bestGp = gp;
                        bestYaw = r.Axis == WallAxis.X ? 0f : Mathf.Pi * 0.5f;
                    }
                }
            }
            return (Point(bestGp, heightOffset), bestYaw, false);
        }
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
        // Review 8: For wall lamps (wlamp3/wlamp7), mount strictly on the ACTUAL side of the wall where rawPos sits, with lantern facing strictly OUTWARD!
        if (spec.Category == KlamathPropCategory.StreetFixture)
        {
            double bestLampScore = double.MaxValue;
            KlamathWallRun? bestLampWall = null;
            foreach (KlamathWallRun run in plan.Runs)
            {
                double along = run.Axis == WallAxis.X ? rawPos.X : rawPos.Z;
                double perp = run.Axis == WallAxis.X ? rawPos.Z : rawPos.X;
                if (along < run.From - 0.35 || along > run.To + 0.35) continue;
                double d = Math.Abs(perp - run.Perp);
                if (d > 1.85) continue;
                double score = d + (run.Axis == expectedAxis ? -0.35 : 0.0);
                if (score < bestLampScore) { bestLampScore = score; bestLampWall = run; }
            }
            if (bestLampWall == null)
                return (Point(rawPos, heightOffset), defaultYaw, false);

            double lampAlong = bestLampWall.Axis == WallAxis.X ? rawPos.X : rawPos.Z;
            foreach (KlamathWallOpening op in bestLampWall.Openings)
            {
                double maxClear = op.Kind == KlamathOpeningKind.VicBulkheadDoor ? 2.15 : 0.85;
                if (!IsDoorOpeningKind(op.Kind) || Math.Abs(lampAlong - op.CenterAlong) > maxClear) continue;
                if (op.Kind == KlamathOpeningKind.VicBulkheadDoor)
                    return (Point(rawPos, heightOffset), defaultYaw, true);
                heightOffset = MathF.Max(heightOffset, 2.28f);
            }

            double rawPerp = bestLampWall.Axis == WallAxis.X ? rawPos.Z : rawPos.X;
            double side = rawPerp >= bestLampWall.Perp ? 1.0 : -1.0;
            // Wall-mount plate sits strictly at local Z=0 (V4 Kla_Classic_WallLamp.glb!) so placing at halfT + 0.015 kisses the wall face cleanly!
            double mountOffset = bestLampWall.Thickness * 0.5 + 0.015;
            GroundPoint lampSnapped = bestLampWall.Axis == WallAxis.X
                ? new GroundPoint(lampAlong, bestLampWall.Perp + side * mountOffset)
                : new GroundPoint(bestLampWall.Perp + side * mountOffset, lampAlong);
            float outYaw = bestLampWall.Axis == WallAxis.X
                ? (side >= 0 ? 0f : Mathf.Pi)
                : (side >= 0 ? Mathf.Pi * 0.5f : -Mathf.Pi * 0.5f);
            return (Point(lampSnapped, heightOffset), outYaw, false);
        }

        // Items 10, 12, 16: Wall mirrors (bath01/bath02) & Wall Locker (walllkr2) mount strictly
        // on the INTERIOR wall face with flat back (local Z=0) kissing plaster and front facing into the room!
        if (spec.DisplayLabel is "Mirror" or "Wall Locker")
        {
            double bestMirDist = 2.25;
            KlamathWallRun? bestMir = null;
            foreach (KlamathWallRun run in plan.Runs)
            {
                if (run.Axis != expectedAxis) continue;
                double along = expectedAxis == WallAxis.X ? rawPos.X : rawPos.Z;
                double perp = expectedAxis == WallAxis.X ? rawPos.Z : rawPos.X;
                if (along < run.From - 0.35 || along > run.To + 0.35) continue;
                double d = Math.Abs(perp - run.Perp);
                if (d < bestMirDist) { bestMirDist = d; bestMir = run; }
            }
            if (bestMir == null)
                return (Point(rawPos, heightOffset), defaultYaw, false);

            double mAlong = bestMir.Axis == WallAxis.X ? rawPos.X : rawPos.Z;
            double mPerp = bestMir.Axis == WallAxis.X ? rawPos.Z : rawPos.X;
            double mSide;
            if (!bestMir.IsInteriorDivider && bestMir.NegIsInside != bestMir.PosIsInside)
                mSide = bestMir.PosIsInside ? 1.0 : -1.0;
            else
                mSide = mPerp >= bestMir.Perp ? 1.0 : -1.0;

            double mountOff = bestMir.Thickness * 0.5 + 0.015;
            GroundPoint mirPos = bestMir.Axis == WallAxis.X
                ? new GroundPoint(mAlong, bestMir.Perp + mSide * mountOff)
                : new GroundPoint(bestMir.Perp + mSide * mountOff, mAlong);
            float mirYaw = bestMir.Axis == WallAxis.X
                ? (mSide >= 0 ? 0f : Mathf.Pi)
                : (mSide >= 0 ? Mathf.Pi * 0.5f : -Mathf.Pi * 0.5f);
            return (Point(mirPos, heightOffset), mirYaw, false);
        }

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
        {
            // Fallback for chain-link fence mounted Mall signage (klasign1 "TRAPPER TOWN", sign08 "CRIMSON CARAVAN"):
            // snap flush onto the camera-facing front of the nearest ChainlinkFence panel!
            if (spec.Category == KlamathPropCategory.Signage)
            {
                double bestCl = 2.60;
                KlamathWallPiece? bestPiece = null;
                foreach (KlamathWallPiece pc in plan.Pieces)
                {
                    if (pc.Style != KlamathWallStyle.ChainlinkFence
                        || pc.Kind is not (KlamathWallPieceKind.ChainlinkPanel or KlamathWallPieceKind.ChainlinkDamaged))
                        continue;
                    double dx = pc.Center.X - rawPos.X, dz = pc.Center.Z - rawPos.Z;
                    double d = Math.Sqrt(dx * dx + dz * dz);
                    if (d < bestCl) { bestCl = d; bestPiece = pc; }
                }
                if (bestPiece != null)
                {
                    GroundPoint fSnap = bestPiece.Axis == WallAxis.X
                        ? new GroundPoint(rawPos.X, bestPiece.Center.Z + 0.14)
                        : new GroundPoint(bestPiece.Center.X - 0.14, rawPos.Z);
                    float fYaw = bestPiece.Axis == WallAxis.X ? 0f : -Mathf.Pi * 0.5f;
                    return (Point(fSnap, heightOffset), fYaw, false);
                }
            }
            return (Point(rawPos, heightOffset), defaultYaw, false);
        }

        double alongVal = expectedAxis == WallAxis.X ? rawPos.X : rawPos.Z;
        // Center wide wall-mounted signs into their solid bay between windows/doorways (Blades Razors sign ID 310!),
        // while wall posters (Pin-up, Ripper, Wanted) stay at their exact GECKO RPU hex positions and only clamp away
        // from genuine opening overlaps so side-by-side Bathhouse lobby posters never collapse onto the same midpoint!
        if (spec.Category == KlamathPropCategory.Signage && best.Openings.Length > 0)
        {
            bool isPoster = spec.DisplayLabel.Contains("Poster", StringComparison.Ordinal);
            double signHalf = spec.TargetWidth * 0.5;
            double openingPad = isPoster ? 0.08 : 0.65;
            bool nearOpening = best.Openings.Any(o => Math.Abs(alongVal - o.CenterAlong) < o.Width * 0.5 + signHalf + openingPad);
            if (nearOpening)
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

                    alongVal = (!isPoster && chosen.A1 - chosen.A0 <= spec.TargetWidth + 3.40)
                        ? 0.5 * (chosen.A0 + chosen.A1)
                        : ClampIntoBay(alongVal, chosen, signHalf);
                }
            }
        }

        // Place flush against the camera-facing front surface (+Z for WallAxis.X; -X for WallAxis.Z) + 0.088m proud of window sills & pilasters
        double halfT = best.Thickness * 0.5 + 0.088;
        GroundPoint snapped = expectedAxis == WallAxis.X
            ? new GroundPoint(alongVal, best.Perp + halfT)
            : new GroundPoint(best.Perp - halfT, alongVal);
        return (Point(snapped, heightOffset), defaultYaw, false);
    }

    private static float ComputeKlamathPropScale(Aabb bounds, KlamathPropSpec spec)
    {
        if (spec.PreserveNativeScale) return 1.0f;
        Vector3 sz = bounds.Size;
        float maxHoriz = spec.LayFlatOnBack
            ? MathF.Max(0.05f, MathF.Max(sz.X, sz.Y))
            : MathF.Max(0.05f, MathF.Max(sz.X, sz.Z));
        float h = MathF.Max(0.05f, spec.LayFlatOnBack ? sz.Z : sz.Y);
        float sw = spec.TargetWidth / maxHoriz;
        float sh = spec.TargetHeight / h;
        return Math.Clamp(MathF.Min(sw, sh * 1.15f), 0.002f, 4.0f);
    }

    private static Transform3D BuildKlamathPropTransform(Aabb bounds, Vector3 worldPos, KlamathPropSpec spec, float yaw)
    {
        Vector3 sz = bounds.Size;
        float scale = ComputeKlamathPropScale(bounds, spec);

        if (spec.LayFlatOnBack)
        {
            // Lay upright FO4 skeleton (face along -Z, height along +Y) flat on its back facing skyward, flush on groundY.
            Basis flatBasis = (new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, Mathf.Pi * 0.5f)).Scaled(Vector3.One * scale);
            Aabb rotBox = TransformAabb(bounds, new Transform3D(flatBasis, Vector3.Zero));
            Vector3 origin = worldPos - new Vector3(
                rotBox.Position.X + rotBox.Size.X * 0.5f,
                rotBox.Position.Y,
                rotBox.Position.Z + rotBox.Size.Z * 0.5f);
            return new Transform3D(flatBasis, origin);
        }

        // Open Rat Caves sewer shafts (traphol / hole2) author their bore center at (0,0) and floor plane at Y=0
        // with subterranean shaft & ladder descending to Y=-1.86m -> preserve exact authored origin!
        if (spec.DisplayLabel is "Manhole" or "Ladder")
        {
            Basis shaftBasis = new Basis(Vector3.Up, yaw).Scaled(Vector3.One * scale);
            return new Transform3D(shaftBasis, worldPos);
        }

        // Gooseneck streetlamps keep XY pole base at (0,0); Wall lamps & Mirrors keep Z mount plate at 0 so back kisses wall flush!
        Vector3 centerOff = (spec.PlaceAtSidewalkCurb && spec.FaceNearestStreet && spec.DisplayLabel != "Mailbox")
            ? new(0f, -bounds.Position.Y, 0f)
            : (spec.WallMounted && (spec.Category == KlamathPropCategory.StreetFixture || spec.DisplayLabel == "Mirror"))
                ? new(-(bounds.Position.X + sz.X * 0.5f), -bounds.Position.Y, 0f)
                : new(
                    -(bounds.Position.X + sz.X * 0.5f),
                    -bounds.Position.Y,
                    -(bounds.Position.Z + sz.Z * 0.5f));

        Basis rotBasis = MathF.Abs(spec.TiltRollRadians) > 0.01f
            ? new Basis(Vector3.Up, yaw) * new Basis(Vector3.Forward, spec.TiltRollRadians)
            : new Basis(Vector3.Up, yaw);

        return new Transform3D(Basis.Identity, worldPos)
            * new Transform3D(rotBasis.Scaled(Vector3.One * scale), Vector3.Zero)
            * new Transform3D(Basis.Identity, centerOff);
    }

    private static Aabb TransformAabb(Aabb local, Transform3D tf)
    {
        Vector3 p0 = local.Position;
        Vector3 s = local.Size;
        Vector3 mn = new(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 mx = new(float.MinValue, float.MinValue, float.MinValue);
        for (int ix = 0; ix < 2; ix++)
        for (int iy = 0; iy < 2; iy++)
        for (int iz = 0; iz < 2; iz++)
        {
            Vector3 w = tf * new Vector3(p0.X + ix * s.X, p0.Y + iy * s.Y, p0.Z + iz * s.Z);
            mn = new Vector3(MathF.Min(mn.X, w.X), MathF.Min(mn.Y, w.Y), MathF.Min(mn.Z, w.Z));
            mx = new Vector3(MathF.Max(mx.X, w.X), MathF.Max(mx.Y, w.Y), MathF.Max(mx.Z, w.Z));
        }
        return new Aabb(mn, mx - mn);
    }

    private static bool IsKlamathAsphaltOrInterior(GroundPoint localPos, KlamathTerrainPlan terrain)
    {
        foreach (KlamathRoofCluster rc in terrain.RoofClusters)
        {
            if (rc.ContainsPoint(localPos, terrain.Origin, margin: 0.40))
                return true;
        }
        int? sq = FalloutGrid.SquareAt(new GroundPoint(localPos.X + terrain.Origin.X, localPos.Z + terrain.Origin.Z));
        if (!sq.HasValue) return false;
        int gx = 99 - (sq.Value % 100);
        int gz = sq.Value / 100;
        int sx = Math.Clamp(gx * KlamathTerrainBuilder.SubRes + 2, 0, terrain.SplatWidth - 1);
        int sz = Math.Clamp(gz * KlamathTerrainBuilder.SubRes + 2, 0, terrain.SplatHeight - 1);
        int idx = (sz * terrain.SplatWidth + sx) * 4;
        if (idx + 3 >= terrain.SplatRgba.Length) return false;
        // R = Asphalt road, A = Wood Interior floor
        return terrain.SplatRgba[idx] > 100 || terrain.SplatRgba[idx + 3] > 100;
    }

    /// <summary>
    /// Samples Klamath's asphalt road splatmap around a streetlamp pole (and checks any immediate parallel building facade
    /// directly behind it so corner-adjacent fixtures like Golden Gecko's streetlamp t=19330 stay on the SOUTH sidewalk
    /// beside the fire hydrant!) and returns the exact yaw pointing OUT OVER the nearest street (Review 1!).
    /// </summary>
    private static float ResolveNearestKlamathStreetYaw(
        GroundPoint localPos,
        KlamathTerrainPlan terrain,
        float fallbackYaw,
        KlamathWallPlan? wallPlan = null)
    {
        // Review 1: If an exterior building facade runs parallel right behind this sidewalk fixture (within 1.50m perp,
        // allowing 1.95m corner-extension so t=19330 at (-47.63,-28.50) locks onto Golden Gecko's South facade!), use its outward normal!
        if (wallPlan != null)
        {
            double bestWallScore = double.MaxValue;
            float bestWallYaw = fallbackYaw;
            bool foundWall = false;
            foreach (KlamathWallRun run in wallPlan.Runs)
            {
                if (run.IsInteriorDivider) continue;
                double along = run.Axis == WallAxis.X ? localPos.X : localPos.Z;
                double perp = run.Axis == WallAxis.X ? localPos.Z : localPos.X;
                double da = along < run.From ? run.From - along : along > run.To ? along - run.To : 0.0;
                if (da > 1.95) continue;
                double dp = Math.Abs(perp - run.Perp);
                if (dp < 0.20 || dp > 2.15) continue;
                double side = perp >= run.Perp ? 1.0 : -1.0;
                // Only match if fixture is on the EXTERIOR side of this facade (checking exterior face style too so roof-overhang RedBrick/ArtDeco facades like Buckner West are never skipped!)
                bool sideIsExterior = side > 0
                    ? (!run.PosIsInside || run.PosFaceStyle != KlamathWallStyle.InteriorPlaster)
                    : (!run.NegIsInside || run.NegFaceStyle != KlamathWallStyle.InteriorPlaster);
                if (!sideIsExterior) continue;
                double score = dp + da * 0.85;
                if (score < bestWallScore)
                {
                    bestWallScore = score;
                    bestWallYaw = run.Axis == WallAxis.X
                        ? (side > 0 ? 0f : Mathf.Pi)
                        : (side > 0 ? Mathf.Pi * 0.5f : -Mathf.Pi * 0.5f);
                    foundWall = true;
                }
            }
            if (foundWall) return bestWallYaw;
        }

        double sumDx = 0.0, sumDz = 0.0, totalW = 0.0;
        double bestDistSq = double.MaxValue;
        double nearestDx = 0.0, nearestDz = 0.0;

        for (double ox = -7.0; ox <= 7.0; ox += 0.85)
        {
            for (double oz = -7.0; oz <= 7.0; oz += 0.85)
            {
                double d2 = ox * ox + oz * oz;
                if (d2 < 0.8 * 0.8 || d2 > 7.2 * 7.2) continue;
                int? sq = FalloutGrid.SquareAt(new GroundPoint(localPos.X + ox + terrain.Origin.X, localPos.Z + oz + terrain.Origin.Z));
                if (!sq.HasValue) continue;
                int gx = 99 - (sq.Value % 100);
                int gz = sq.Value / 100;
                if ((uint)gx >= KlamathTerrainBuilder.GridSize || (uint)gz >= KlamathTerrainBuilder.GridSize) continue;
                int sx = Math.Clamp(gx * KlamathTerrainBuilder.SubRes + 2, 0, terrain.SplatWidth - 1);
                int sz = Math.Clamp(gz * KlamathTerrainBuilder.SubRes + 2, 0, terrain.SplatHeight - 1);
                int idx = (sz * terrain.SplatWidth + sx) * 4;
                if (idx >= terrain.SplatRgba.Length || terrain.SplatRgba[idx] < 140) continue;

                double w = 1.0 / (d2 + 0.5);
                sumDx += ox * w;
                sumDz += oz * w;
                totalW += w;
                if (d2 < bestDistSq)
                {
                    bestDistSq = d2;
                    nearestDx = ox;
                    nearestDz = oz;
                }
            }
        }

        if (totalW <= 1e-6) return fallbackYaw;
        double vx = sumDx / totalW;
        double vz = sumDz / totalW;
        if (vx * vx + vz * vz < 0.04) { vx = nearestDx; vz = nearestDz; }
        // Snap cleanly to the dominant street-perpendicular cardinal direction (+Z, -Z, +X, -X)
        if (Math.Abs(vx) >= Math.Abs(vz))
            return vx >= 0 ? Mathf.Pi * 0.5f : -Mathf.Pi * 0.5f;
        return vz >= 0 ? 0f : Mathf.Pi;
    }

    /// <summary>
    /// Moves sidewalk street fixtures (streetlamps, broken lamp stubs, fire hydrants, stop signs) away from building
    /// facades and places them cleanly ON the concrete sidewalk ~0.46m back from the asphalt street curb — NEVER inside
    /// a wall and NEVER out on the asphalt roadway (Items 5 &amp; 6!).
    /// </summary>
    private static GroundPoint SnapToKlamathSidewalkCurb(
        GroundPoint rawPos,
        KlamathTerrainPlan terrain,
        KlamathWallPlan? wallPlan)
    {
        static bool IsAsphaltAt(GroundPoint p, KlamathTerrainPlan t)
        {
            int? sq = FalloutGrid.SquareAt(new GroundPoint(p.X + t.Origin.X, p.Z + t.Origin.Z));
            if (!sq.HasValue) return false;
            int gx = 99 - (sq.Value % 100);
            int gz = sq.Value / 100;
            if ((uint)gx >= KlamathTerrainBuilder.GridSize || (uint)gz >= KlamathTerrainBuilder.GridSize) return false;
            GroundPoint c = FalloutGrid.SquareCenter(sq.Value) - t.Origin;
            double u = Math.Clamp((p.X - (c.X - FalloutGrid.FloorWidth * 0.5)) / FalloutGrid.FloorWidth, 0.0, 0.999);
            double v = Math.Clamp((p.Z - (c.Z - FalloutGrid.FloorDepth * 0.5)) / FalloutGrid.FloorDepth, 0.0, 0.999);
            int sx = Math.Clamp(gx * KlamathTerrainBuilder.SubRes + (int)(u * KlamathTerrainBuilder.SubRes), 0, t.SplatWidth - 1);
            int sz = Math.Clamp(gz * KlamathTerrainBuilder.SubRes + (int)(v * KlamathTerrainBuilder.SubRes), 0, t.SplatHeight - 1);
            int idx = (sz * t.SplatWidth + sx) * 4;
            return idx < t.SplatRgba.Length && t.SplatRgba[idx] > 125;
        }

        static bool IsOnSidewalk(GroundPoint p, KlamathTerrainPlan t)
            => t.StreetPlan != null && t.StreetPlan.SampleSidewalkElevation(p, t.Origin) > 0.005f;

        float streetYaw = ResolveNearestKlamathStreetYaw(rawPos, terrain, 0f, wallPlan);
        // Unit vector pointing strictly toward nearest asphalt street (+Z for 0, -Z for PI, +X for +PI/2, -X for -PI/2)
        double dx = Math.Round(Math.Sin(streetYaw));
        double dz = Math.Round(Math.Cos(streetYaw));
        if (Math.Abs(dx) < 0.5 && Math.Abs(dz) < 0.5) return rawPos;

        // Walk along (dx, dz) in 6cm increments to find the exact 3D curb lip where raised concrete sidewalk ends and asphalt begins!
        double? tCurb = null;
        bool sawSidewalk = false;
        for (double t = -1.2; t <= 4.6; t += 0.06)
        {
            var probe = new GroundPoint(rawPos.X + dx * t, rawPos.Z + dz * t);
            bool onSw = IsOnSidewalk(probe, terrain);
            bool onAsp = IsAsphaltAt(probe, terrain);
            if (onSw && !onAsp)
            {
                sawSidewalk = true;
                continue;
            }
            if ((sawSidewalk && !onSw) || onAsp)
            {
                tCurb = t;
                break;
            }
        }
        if (!tCurb.HasValue) return rawPos;

        // Place strictly ON the concrete sidewalk, 0.38m behind the 3D curb lip (clearly near street, NEVER on asphalt!)
        double tTarget = tCurb.Value - 0.38;

        // Guarantee >= 0.88m clearance from any building wall parallel to this street (never inside/hugging walls!)
        if (wallPlan != null)
        {
            WallAxis wallAxis = Math.Abs(dz) > 0.5 ? WallAxis.X : WallAxis.Z;
            foreach (KlamathWallRun run in wallPlan.Runs)
            {
                if (run.Axis != wallAxis) continue;
                double along = wallAxis == WallAxis.X ? rawPos.X : rawPos.Z;
                if (along < run.From - 0.65 || along > run.To + 0.65) continue;
                double rawPerp = wallAxis == WallAxis.X ? rawPos.Z : rawPos.X;
                double dir = wallAxis == WallAxis.X ? dz : dx;
                double signedFromWall = (rawPerp - run.Perp) * dir;
                if (signedFromWall > -0.90 && signedFromWall < 2.2)
                {
                    double minClearT = (run.Thickness * 0.5 + 0.88) - signedFromWall;
                    if (tTarget < minClearT)
                        tTarget = Math.Min(minClearT, tCurb.Value - 0.24);
                }
            }
        }

        tTarget = Math.Clamp(tTarget, -1.2, 3.0);
        var placed = new GroundPoint(rawPos.X + dx * tTarget, rawPos.Z + dz * tTarget);
        // Hard safety check: if the placed point stepped off concrete onto asphalt, nudge 0.28m back onto concrete sidewalk
        if (IsAsphaltAt(placed, terrain))
            placed = new GroundPoint(placed.X - dx * 0.28, placed.Z - dz * 0.28);
        return placed;
    }

    /// <summary>
    /// Orients every Klamath toilet (<c>toilet1/2/5</c>) strictly facing its room's doorway (+Z) with its rear tank (-Z)
    /// snapped flush against the opposite wall (Review 20!).
    /// </summary>
    private static (GroundPoint Pos, float Yaw) SnapToiletFacingNearestDoor(
        GroundPoint rawPos,
        KlamathPropSpec spec,
        Aabb bounds,
        float defaultYaw,
        KlamathWallPlan plan)
    {
        float faceYaw = defaultYaw;
        KlamathDoorPlacement? nearDoor = plan.Doors
            .Where(d => !d.IsFenceGate)
            .OrderBy(d => (d.Center.X - rawPos.X) * (d.Center.X - rawPos.X) + (d.Center.Z - rawPos.Z) * (d.Center.Z - rawPos.Z))
            .FirstOrDefault();
        if (nearDoor != null)
        {
            double dx = nearDoor.Center.X - rawPos.X;
            double dz = nearDoor.Center.Z - rawPos.Z;
            if (dx * dx + dz * dz <= 5.5 * 5.5)
            {
                if (Math.Abs(dx) >= Math.Abs(dz))
                    faceYaw = dx >= 0 ? Mathf.Pi * 0.5f : -Mathf.Pi * 0.5f;
                else
                    faceYaw = dz >= 0 ? 0f : Mathf.Pi;
            }
        }

        // Back wall sits directly opposite faceYaw (i.e. along (-sin(faceYaw), -cos(faceYaw)))!
        double fx = Math.Round(Math.Sin(faceYaw));
        double fz = Math.Round(Math.Cos(faceYaw));
        WallAxis backAxis = Math.Abs(fz) > 0.5 ? WallAxis.X : WallAxis.Z;
        float scale = ComputeKlamathPropScale(bounds, spec);
        double halfDepth = Math.Clamp(bounds.Size.Z * 0.5 * scale, 0.24, 0.48);

        KlamathWallRun? backWall = null;
        double bestDist = 1.85;
        foreach (KlamathWallRun run in plan.Runs)
        {
            if (run.Axis != backAxis) continue;
            double along = backAxis == WallAxis.X ? rawPos.X : rawPos.Z;
            double perp = backAxis == WallAxis.X ? rawPos.Z : rawPos.X;
            if (along < run.From - 0.15 || along > run.To + 0.15) continue;
            // Must lie strictly BEHIND the toilet along -facing direction!
            double signedBehind = backAxis == WallAxis.X ? (perp - run.Perp) * fz : (perp - run.Perp) * fx;
            if (signedBehind < -0.25 || signedBehind > bestDist) continue;
            bestDist = Math.Abs(signedBehind);
            backWall = run;
        }

        if (backWall == null)
            return (PushClearOfKlamathWalls(rawPos, spec, bounds, faceYaw, plan), faceYaw);

        double off = backWall.Thickness * 0.5 + halfDepth + 0.04;
        GroundPoint snapped = backAxis == WallAxis.X
            ? new GroundPoint(rawPos.X, backWall.Perp + fz * off)
            : new GroundPoint(backWall.Perp + fx * off, rawPos.Z);
        return (PushClearOfKlamathWalls(snapped, spec, bounds, faceYaw, plan), faceYaw);
    }

    /// <summary>
    /// Snaps wall-backed furniture (bookcases, fridges, lockers, broken dressers, tire couches, leaning wood boards,
    /// slim corner computer desk) AND bedroom beds (<see cref="KlamathPropSpec.SnapHeadboardToWall"/>) cleanly with their
    /// real-AABB back/headboard (-Z) flush against OUR 3D solid walls, respecting exact FO2 bed orientations &amp; avoiding
    /// windows/doors/corners (Reviews 4, 7, 12, 23!).
    /// </summary>
    private static (GroundPoint Pos, float Yaw) SnapBackToNearestKlamathWall(
        GroundPoint rawPos,
        KlamathPropSpec spec,
        Aabb bounds,
        float defaultYaw,
        KlamathWallPlan plan)
    {
        bool isBed = spec.SnapHeadboardToWall;
        bool isLowStill = spec.DisplayLabel == "Distillery Still Table";
        bool isMailbox = spec.DisplayLabel == "Mailbox";
        bool isLeaningProp = spec.DisplayLabel is "Ruined Mattress" or "Ruined Twin Mattress" or "Destroyed Mattress" or "Old Wood Boards";
        bool isWallPew = spec.DisplayLabel is "Wooden Pew" or "Broken Wooden Pew";
        bool isWallAppliance = spec.DisplayLabel is "Bathtub" or "Nuka-Cola Machine" or "Refrigerator" or "Wood Stove";
        float scale = ComputeKlamathPropScale(bounds, spec);
        double halfWidth = Math.Clamp(bounds.Size.X * 0.5 * scale, 0.24, 1.62);
        // For Old Wood Boards (Kla_Prop_FO4_WoodPlankPile.glb), upright leaning planks sit around Z=-0.35m while loose ground splinters extend further;
        // using 0.34m seats the tall upright planks flush against the wall with zero floating air gap!
        double halfDepth = spec.DisplayLabel == "Old Wood Boards"
            ? 0.34
            : Math.Clamp(bounds.Size.Z * 0.5 * scale, 0.16, 1.15);

        double maxDist = isBed ? 3.85 : (isLowStill || isMailbox || isLeaningProp || isWallPew || isWallAppliance ? 2.65 : 1.85);
        double bestScore = double.MaxValue;
        KlamathWallRun? best = null;

        // Expected wall normal from defaultYaw: 0 (+Z) / PI (-Z) -> WallAxis.X; +PI/2 (+X) / -PI/2 (-X) -> WallAxis.Z!
        double prefFx = Math.Round(Math.Sin(defaultYaw));
        double prefFz = Math.Round(Math.Cos(defaultYaw));
        WallAxis prefAxis = Math.Abs(prefFx) > 0.5 ? WallAxis.Z : WallAxis.X;

        foreach (KlamathWallRun run in plan.Runs)
        {
            if (isMailbox && run.IsInteriorDivider) continue;
            double along = run.Axis == WallAxis.X ? rawPos.X : rawPos.Z;
            double perp = run.Axis == WallAxis.X ? rawPos.Z : rawPos.X;
            if (along < run.From + 0.10 || along > run.To - 0.10) continue;
            // Item 14: Never snap a bed or furniture across ANY doorway (check full furniture half-width + door clearance)!
            double doorHalfClear = isBed ? (halfWidth + 0.35) : 0.30;
            if (run.Openings.Any(o => IsDoorOpeningKind(o.Kind) && Math.Abs(along - o.CenterAlong) < o.Width * 0.5 + doorHalfClear)) continue;
            double d = Math.Abs(perp - run.Perp);
            if (d > maxDist) continue;

            double side = perp >= run.Perp ? 1.0 : -1.0;
            if (isMailbox)
            {
                bool sideIsExterior = side > 0
                    ? (!run.PosIsInside || run.PosFaceStyle != KlamathWallStyle.InteriorPlaster)
                    : (!run.NegIsInside || run.NegFaceStyle != KlamathWallStyle.InteriorPlaster);
                if (!sideIsExterior) continue;
            }
            bool blocksWindow = !isLowStill && !isMailbox && !isLeaningProp && run.Openings.Any(o => !IsDoorOpeningKind(o.Kind) && Math.Abs(along - o.CenterAlong) < o.Width * 0.5 + 0.42);
            double score = d;
            if (isBed)
            {
                // Review 4 & V5 Item 14: Strongly follow exact FO2 FRM headboard wall (North Wall(X) for bed5/7/ss122/ss123; East Wall(Z) for bed6/8/ss120)
                // Windows only incur a gentle penalty (we can slide the bed slightly along the same preferred wall clear of the window!)
                bool matchesAxis = run.Axis == prefAxis;
                bool matchesSide = matchesAxis && ((run.Axis == WallAxis.X && side * prefFz > 0.5) || (run.Axis == WallAxis.Z && side * prefFx > 0.5));
                if (!matchesAxis) score += 2.60;
                else if (!matchesSide) score += 1.90;
                if (blocksWindow) score += 0.65;
            }
            else if (isLowStill)
            {
                // Item 15: Alembic Still benches run along WallAxis.X against South walls (Buckner & Golden Gecko!)
                bool matchesAxis = run.Axis == prefAxis;
                bool matchesSide = matchesAxis && ((run.Axis == WallAxis.X && side * prefFz > 0.5) || (run.Axis == WallAxis.Z && side * prefFx > 0.5));
                if (!matchesAxis) score += 2.50;
                else if (!matchesSide) score += 1.20;
            }
            else if (isLeaningProp || isWallPew)
            {
                // Leaning ruined mattresses, paired wood planks & wooden pews follow their exact FO2 FRM wall axis!
                bool matchesAxis = run.Axis == prefAxis;
                bool matchesSide = matchesAxis && ((run.Axis == WallAxis.X && side * prefFz > 0.5) || (run.Axis == WallAxis.Z && side * prefFx > 0.5));
                if (!matchesAxis) score += 1.85;
                else if (!matchesSide) score += 0.85;
            }
            else if (isWallAppliance)
            {
                bool matchesAxis = run.Axis == prefAxis;
                bool matchesSide = matchesAxis && ((run.Axis == WallAxis.X && side * prefFz > 0.5) || (run.Axis == WallAxis.Z && side * prefFx > 0.5));
                bool strongPref = spec.DisplayLabel != "Refrigerator" || MathF.Abs(defaultYaw) > 0.5f;
                if (!matchesAxis) score += strongPref ? 1.85 : 0.45;
                else if (!matchesSide) score += strongPref ? 0.95 : 0.25;
                if (blocksWindow) score += 0.35;
            }
            else if (isMailbox)
            {
                // Keep mailbox flush against the closest exterior building wall (no arbitrary axis bias)
                if (run.Openings.Any(o => !IsDoorOpeningKind(o.Kind) && Math.Abs(along - o.CenterAlong) < o.Width * 0.5 + 0.25)) score += 0.30;
            }
            else
            {
                if (blocksWindow) score += 0.85;
                if (run.Axis != prefAxis) score += 0.30;
            }

            if (score < bestScore)
            {
                bestScore = score;
                best = run;
            }
        }
        // Allow leaning props placed right against a ChainlinkFence (e.g., ID 632 njunk1 under Crimson Caravan sign!) to win cleanly over distant walls!
        if (isLeaningProp)
        {
            double bestFenceScore = Math.Min(bestScore - 0.15, 1.85);
            KlamathWallPiece? bestFence = null;
            foreach (KlamathWallPiece pc in plan.Pieces)
            {
                if (pc.Style != KlamathWallStyle.ChainlinkFence
                    || pc.Kind is not (KlamathWallPieceKind.ChainlinkPanel or KlamathWallPieceKind.ChainlinkDamaged))
                    continue;
                double along = pc.Axis == WallAxis.X ? rawPos.X : rawPos.Z;
                double cAlong = pc.Axis == WallAxis.X ? pc.Center.X : pc.Center.Z;
                if (Math.Abs(along - cAlong) > pc.Length * 0.5 + 0.45) continue;
                double perp = pc.Axis == WallAxis.X ? rawPos.Z : rawPos.X;
                double cPerp = pc.Axis == WallAxis.X ? pc.Center.Z : pc.Center.X;
                double d = Math.Abs(perp - cPerp);
                double fScore = d + (pc.Axis == prefAxis ? 0.0 : 1.50);
                if (fScore < bestFenceScore) { bestFenceScore = fScore; bestFence = pc; }
            }
            if (bestFence != null)
            {
                double fOff = 0.08 + halfDepth + 0.02;
                if (bestFence.Axis == WallAxis.X)
                {
                    double side = rawPos.Z >= bestFence.Center.Z ? 1.0 : -1.0;
                    return (new GroundPoint(rawPos.X, bestFence.Center.Z + side * fOff), side >= 0 ? 0f : Mathf.Pi);
                }
                else
                {
                    double side = rawPos.X >= bestFence.Center.X ? 1.0 : -1.0;
                    return (new GroundPoint(bestFence.Center.X + side * fOff, rawPos.Z), side >= 0 ? Mathf.Pi * 0.5f : -Mathf.Pi * 0.5f);
                }
            }
        }
        if (best == null)
        {
            return (PushClearOfKlamathWalls(rawPos, spec, bounds, defaultYaw, plan), defaultYaw);
        }

        double alongVal = best.Axis == WallAxis.X ? rawPos.X : rawPos.Z;
        double propHalfAlong = halfWidth;

        // Slide bookcases/dressers/lockers/fridges/beds clear of doorways & narrow windows
        // (leaning props & low stills stay below upper windows, only avoiding doorways!)
        if (!isLowStill && best.Openings.Length > 0)
        {
            var blockingOps = isLeaningProp
                ? best.Openings.Where(o => IsDoorOpeningKind(o.Kind)).OrderBy(o => o.CenterAlong).ToArray()
                : best.Openings.OrderBy(o => o.CenterAlong).ToArray();
            bool overlapsAny = blockingOps.Any(o => (isBed ? IsDoorOpeningKind(o.Kind) || Math.Abs(alongVal - o.CenterAlong) < o.Width * 0.5 + 0.32 : true)
                && Math.Abs(alongVal - o.CenterAlong) < o.Width * 0.5 + propHalfAlong + 0.08);
            if (overlapsAny)
            {
                var clearBays = new List<(double A0, double A1)>();
                double cur = best.From + 0.22;
                foreach (var o in blockingOps)
                {
                    double cut0 = o.CenterAlong - o.Width * 0.5 - 0.08;
                    double cut1 = o.CenterAlong + o.Width * 0.5 + 0.08;
                    if (cut0 - cur >= propHalfAlong * 1.75)
                        clearBays.Add((cur, cut0));
                    cur = Math.Max(cur, cut1);
                }
                if (best.To - 0.22 - cur >= propHalfAlong * 1.75)
                    clearBays.Add((cur, best.To - 0.22));

                if (clearBays.Count > 0)
                {
                    static double ClampBay(double v, (double A0, double A1) b, double hw)
                    {
                        double lo = b.A0 + hw, hi = b.A1 - hw;
                        return lo <= hi ? Math.Clamp(v, lo, hi) : 0.5 * (b.A0 + b.A1);
                    }
                    var chosen = clearBays.OrderBy(b => Math.Abs(ClampBay(alongVal, b, propHalfAlong) - alongVal)).First();
                    alongVal = ClampBay(alongVal, chosen, propHalfAlong);
                }
                else
                {
                    double lo = best.From + 0.24 + propHalfAlong;
                    double hi = best.To - 0.24 - propHalfAlong;
                    if (lo <= hi) alongVal = Math.Clamp(alongVal, lo, hi);
                }
            }
        }
        else
        {
            // Keep beds & low stills cleanly inside the wall run endpoints so sides NEVER clip into perpendicular corner walls!
            double lo = best.From + 0.24 + propHalfAlong;
            double hi = best.To - 0.24 - propHalfAlong;
            if (lo <= hi)
                alongVal = Math.Clamp(alongVal, lo, hi);
        }

        double offset = best.Thickness * 0.5 + halfDepth + (isLeaningProp ? 0.012 : (isWallAppliance ? 0.025 : 0.045));
        GroundPoint snappedPos;
        float faceYaw;
        if (best.Axis == WallAxis.X)
        {
            double side = rawPos.Z >= best.Perp ? 1.0 : -1.0;
            faceYaw = side >= 0 ? 0f : Mathf.Pi;
            snappedPos = new GroundPoint(alongVal, best.Perp + side * offset);
        }
        else
        {
            double side = rawPos.X >= best.Perp ? 1.0 : -1.0;
            faceYaw = side >= 0 ? Mathf.Pi * 0.5f : -Mathf.Pi * 0.5f;
            snappedPos = new GroundPoint(best.Perp + side * offset, alongVal);
        }

        // Extra safety pass against perpendicular walls & ruins so corner beds/dressers NEVER penetrate the adjacent side wall!
        snappedPos = PushClearOfKlamathWalls(snappedPos, spec, bounds, faceYaw, plan, ignoreRun: best);
        return (snappedPos, faceYaw);
    }

    /// <summary>
    /// Spawns the approved 5-piece unmodified Fallout 4 empty bottles &amp; tin cans scatter for
    /// <c>trash3.frm</c> (<c>PID 0x02000139 · FID 0x02000102</c>), matching <c>klagraz.map</c> with full Layer 4 3D picking.
    /// </summary>
    private void BuildKlamathUrbanBottlesAndCans(
        Node3D propsNode,
        PreviewObject obj,
        string[] coveredKeys,
        GroundPoint centerPos,
        float clusterYaw,
        Func<GroundPoint, float> sampleGroundY,
        Dictionary<string, List<Transform3D>> propBatches,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        (string Path, float Dx, float Dz, float Height, bool Lying, float LocalYaw)[] pieces =
        {
            (KlamathGrazingCatalog.EmptyNukaBottleAsset,  0.00f,  0.00f, 0.34f, false, 0.35f),
            (KlamathGrazingCatalog.EmptyBeerBottleAsset,  0.16f, -0.10f, 0.36f, true,  0.72f),
            (KlamathGrazingCatalog.EmptyTinCan01Asset,   -0.17f,  0.09f, 0.19f, false, 1.45f),
            (KlamathGrazingCatalog.EmptyTinCan02Asset,    0.15f,  0.14f, 0.19f, true,  2.35f),
            (KlamathGrazingCatalog.EmptyBeerBottleAsset, -0.12f, -0.16f, 0.34f, true,  4.10f),
        };

        float cosY = MathF.Cos(clusterYaw);
        float sinY = MathF.Sin(clusterYaw);
        Aabb clusterBounds = default;
        bool hasBounds = false;

        foreach (var p in pieces)
        {
            ArroyoAsset? pieceAsset = LoadArroyoAsset(p.Path);
            if (pieceAsset == null)
            {
                _klamathMissingCount++;
                continue;
            }

            float wx = (float)centerPos.X + p.Dx * cosY - p.Dz * sinY;
            float wz = (float)centerPos.Z + p.Dx * sinY + p.Dz * cosY;
            float gy = sampleGroundY(new GroundPoint(wx, wz));

            float scale = p.Height / Math.Max(0.01f, pieceAsset.Bounds.Size.Y);
            Basis basis = new Basis(Vector3.Up, clusterYaw + p.LocalYaw);
            if (p.Lying)
                basis *= new Basis(Vector3.Right, Mathf.Pi * 0.5f);
            basis = basis.Scaled(Vector3.One * scale);

            Aabb rotLocal = TransformAabb(pieceAsset.Bounds, new Transform3D(basis, Vector3.Zero));
            Vector3 origin = new(
                wx - (rotLocal.Position.X + rotLocal.Size.X * 0.5f),
                (gy - 0.004f) - rotLocal.Position.Y,
                wz - (rotLocal.Position.Z + rotLocal.Size.Z * 0.5f));
            var tf = new Transform3D(basis, origin);

            if (!propBatches.TryGetValue(p.Path, out var list))
                propBatches[p.Path] = list = new List<Transform3D>();
            list.Add(tf);

            RegisterKlamath3DPickForAsset(propsNode, obj, "scenery", pieceAsset, tf, pickShapeCache);
            Aabb wb = TransformAabb(pieceAsset.Bounds, tf);
            clusterBounds = hasBounds ? clusterBounds.Merge(wb) : wb;
            hasBounds = true;
        }

        if (hasBounds)
        {
            float baseGroundY = sampleGroundY(centerPos);
            Vector3 pickCenter = new(
                clusterBounds.Position.X + clusterBounds.Size.X * 0.5f,
                baseGroundY,
                clusterBounds.Position.Z + clusterBounds.Size.Z * 0.5f);
            float pickRad = Math.Clamp(MathF.Max(clusterBounds.Size.X, clusterBounds.Size.Z) * 0.55f, 0.36f, 0.90f);
            var inspRec = new KlamathInspectorProp(obj, clusterBounds, pickCenter, clusterYaw, pickRad, "scenery");
            foreach (string ck in coveredKeys)
                _klamathInspectorPose[ck] = inspRec;
            _klamathInspectorPicks.Add(inspRec);
        }
    }

    /// <summary>
    /// Ensures EVERY prop uses its REAL rotated GLB bounding box to stay strictly clear of OUR 3D walls &amp; ruins
    /// (Reviews 7, 11, 12, 22, 26!).
    /// </summary>
    private static GroundPoint PushClearOfKlamathWalls(
        GroundPoint rawPos,
        KlamathPropSpec spec,
        Aabb bounds,
        float yaw,
        KlamathWallPlan plan,
        KlamathWallRun? ignoreRun = null)
    {
        float scale = ComputeKlamathPropScale(bounds, spec);
        float c = MathF.Abs(MathF.Cos(yaw)), s = MathF.Abs(MathF.Sin(yaw));
        float localDepth = spec.LayFlatOnBack ? bounds.Size.Y : bounds.Size.Z;
        double extraMargin = spec.Category == KlamathPropCategory.Vehicle ? 0.32
            : (spec.LayFlatOnBack || spec.GoreSet != null || spec.DisplayLabel == "Gore") ? 0.24
            : 0.06;
        double halfX = Math.Clamp((c * bounds.Size.X + s * localDepth) * 0.5 * scale, 0.16, 1.85);
        double halfZ = Math.Clamp((s * bounds.Size.X + c * localDepth) * 0.5 * scale, 0.16, 1.85);

        double px = rawPos.X, pz = rawPos.Z;

        void ResolveSegment(WallAxis axis, double from, double to, double perp, double thick, double hx, double hz, ref double x, ref double z)
        {
            double along = axis == WallAxis.X ? x : z;
            double halfAlong = axis == WallAxis.X ? hx : hz;
            if (along < from - halfAlong - 0.08 || along > to + halfAlong + 0.08) return;
            double halfPerp = axis == WallAxis.X ? hz : hx;
            double minClear = thick * 0.5 + halfPerp + extraMargin;
            if (axis == WallAxis.X)
            {
                double delta = z - perp;
                if (Math.Abs(delta) < minClear)
                    z = perp + (delta >= 0 ? 1.0 : -1.0) * minClear;
            }
            else
            {
                double delta = x - perp;
                if (Math.Abs(delta) < minClear)
                    x = perp + (delta >= 0 ? 1.0 : -1.0) * minClear;
            }
        }

        for (int pass = 0; pass < 2; pass++)
        {
            foreach (KlamathWallRun run in plan.Runs)
            {
                if (ReferenceEquals(run, ignoreRun)) continue;
                ResolveSegment(run.Axis, run.From, run.To, run.Perp, run.Thickness, halfX, halfZ, ref px, ref pz);
            }
            foreach (KlamathRuinRun ruin in plan.Ruins)
                ResolveSegment(ruin.Axis, ruin.From, ruin.To, ruin.Perp, ruin.Thickness, halfX, halfZ, ref px, ref pz);
        }

        return new GroundPoint(px, pz);
    }

    private static GroundPoint PushClearOfPlacedBeds(
        GroundPoint pos,
        double halfX,
        double halfZ,
        List<(double MinX, double MaxX, double MinZ, double MaxZ)> bedRects,
        double pad = 0.12)
    {
        double px = pos.X, pz = pos.Z;
        foreach (var b in bedRects)
        {
            double minX = b.MinX - halfX - pad, maxX = b.MaxX + halfX + pad;
            double minZ = b.MinZ - halfZ - pad, maxZ = b.MaxZ + halfZ + pad;
            if (px <= minX || px >= maxX || pz <= minZ || pz >= maxZ) continue;
            double dL = px - minX, dR = maxX - px, dN = pz - minZ, dS = maxZ - pz;
            double m = Math.Min(Math.Min(dL, dR), Math.Min(dN, dS));
            if (m == dL) px = minX;
            else if (m == dR) px = maxX;
            else if (m == dN) pz = minZ;
            else pz = maxZ;
        }
        return new GroundPoint(px, pz);
    }

    /// <summary>
    /// The slaughterhouse's dead critters as modular FO4 remains (<see cref="Fo4GoreCatalog"/>):
    /// dead Brahmins dispatch by death animation FID — <c>0x35</c> (right head severed &amp; missing), <c>0x38</c> (left head
    /// severed nearby), <c>0x3B</c> (torn torso + leg + small chunks + distant head), and <c>0x3E</c> (standard full carcass) —
    /// pig rats use FO4's mole rat carcass, and dead geckos/dogs keep their 3D bodies over generous FO4 blood pools.
    /// Every placed part registers Layer 4 3D picking while preserving the source <see cref="StaticBody3D"/> transform &amp; loot.
    /// </summary>
    private void BuildKlamathSlaughterhouseGore(
        Node3D propsNode,
        Dictionary<string, List<Transform3D>> propBatches,
        Dictionary<Mesh, Shape3D> pickShapeCache)
    {
        if (_layout == null || _campaign == null) return;

        void AddSet(PreviewObject obj, Fo4GoreSet set, GroundPoint pos, float yaw)
        {
            GroundPoint clean = pos;
            if (_klamathWallPlan != null && set.Parts.Count > 0)
            {
                // Compute full multi-part footprint (including severed heads!) so NO part clips into slaughterhouse walls!
                Aabb? combined = null;
                foreach (Fo4GorePart part in set.Parts)
                {
                    if (LoadArroyoAsset(part.Asset) is not { } pa) continue;
                    float sz = (float)(set.MetresPerUnit * part.Size);
                    Basis pose = (new Basis(Vector3.Forward, Mathf.DegToRad((float)-part.RotZ))
                        * new Basis(Vector3.Up, Mathf.DegToRad((float)part.RotY))
                        * new Basis(Vector3.Right, Mathf.DegToRad((float)part.RotX))).Scaled(Vector3.One * sz);
                    Aabb lb = TransformAabb(pa.Bounds, new Transform3D(pose, Vector3.Zero));
                    Vector3 centre = lb.Position + lb.Size * 0.5f;
                    var off = new Vector3((float)(part.X * set.MetresPerUnit) - centre.X, (float)(part.Y * set.MetresPerUnit) - lb.Position.Y,
                        (float)(part.Z * set.MetresPerUnit) - centre.Z);
                    Aabb pb = new(lb.Position + off, lb.Size);
                    combined = combined.HasValue ? combined.Value.Merge(pb) : pb;
                }
                if (combined.HasValue)
                {
                    Aabb cb = combined.Value;
                    clean = PushClearOfKlamathWalls(pos, new KlamathPropSpec(set.Parts[0].Asset, MathF.Max(cb.Size.X, cb.Size.Z), MathF.Max(cb.Size.Y, 1.0f),
                        KlamathPropCategory.Clutter, "Gore", PreserveNativeScale: true), cb, yaw, _klamathWallPlan);
                }
            }
            float gy = _klamathTerrainPlan?.SampleSurfaceHeight(clean) ?? 0f;
            if (!PlaceFo4GoreSet(set, Point(clean, gy), yaw, propsNode, propBatches, (partAsset, partTf) =>
            {
                RegisterKlamath3DPickForAsset(propsNode, obj, "critter", partAsset, partTf, pickShapeCache);
            }))
                _klamathMissingCount++;
            _klamathPropCount++;
        }

        foreach (PreviewObject obj in _layout.Objects)
        {
            if (!FriendlyIsCorpse(obj)) continue;
            int pid = obj.Source.Header.Pid;
            int anim = (obj.Source.Header.Fid >> 16) & 0xFF;
            float yaw = CreatureYaw(FalloutGrid.Facing(obj.Source.Header.Rotation));

            if (pid == BrahminPid || pid == KlamathSceneryCatalog.PigRatPid)
            {
                if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body))
                    SuppressAllKlamathBodyVisuals(body);
                Fo4GoreSet set = pid == KlamathSceneryCatalog.PigRatPid
                    ? Fo4GoreCatalog.PigRatCarcass
                    : anim switch
                    {
                        0x35 => Fo4GoreCatalog.BrahminRightHeadMissing, // FID 0x0135000F (mabromrf.frm)
                        0x38 => Fo4GoreCatalog.BrahminLeftHeadSevered,  // FID 0x0138000F (mabromri.frm)
                        0x3B => Fo4GoreCatalog.BrahminExploded,         // FID 0x013B000F (mabromrl.frm)
                        _ => Fo4GoreCatalog.BrahminCarcass              // FID 0x013E000F (mabromro.frm)
                    };
                AddSet(obj, set, obj.Position, yaw);
            }
            else
                AddSet(obj, Fo4GoreCatalog.BloodOnly(obj.Source.Offset, pid == DogPid ? 2.2 : 1.9), obj.Position, yaw);
        }
    }

    private void SpawnKlamathSingleNode(Node3D parent, string name, ArroyoAsset asset, Transform3D tf, bool castShadow, Color? albedoMultiply = null)
    {
        var holder = new Node3D { Name = name, Transform = tf };
        parent.AddChild(holder);
        foreach (ArroyoPart part in asset.Parts)
        {
            Material? mat = part.Material;
            if (albedoMultiply.HasValue)
            {
                Material? raw = mat ?? (part.Mesh.GetSurfaceCount() > 0 ? part.Mesh.SurfaceGetMaterial(0) : null);
                if (raw is BaseMaterial3D srcMat)
                {
                    var dup = _worldResources.Own((BaseMaterial3D)srcMat.Duplicate());
                    Color c = srcMat.AlbedoColor;
                    Color m = albedoMultiply.Value;
                    dup.AlbedoColor = new Color(MathF.Min(1f, c.R * m.R), MathF.Min(1f, c.G * m.G), MathF.Min(1f, c.B * m.B), c.A);
                    dup.Roughness = MathF.Max(dup.Roughness, 0.86f);
                    mat = dup;
                }
            }
            var mi = new MeshInstance3D
            {
                Mesh = part.Mesh,
                MaterialOverride = mat,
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
                    SetMultiMeshInstanceTransform(mm, i, transforms[i] * part.Transform);

                // Put gore carcasses/bones/severed parts on Visual Layer 2 so Layer-1 ground blood decals NEVER stain
                // over white bones, exposed ribs, or severed heads (keep butcher table & blood barrels on Layer 1 for top/lid blood!).
                bool skipGroundBloodDecals = assetPath.StartsWith(Fo4GoreCatalog.GoreDir, StringComparison.OrdinalIgnoreCase)
                    && !assetPath.Contains("IndustrialMetalTableLarge01", StringComparison.OrdinalIgnoreCase)
                    && !assetPath.Contains("MetalBarrel01", StringComparison.OrdinalIgnoreCase);
                var mmi = new MultiMeshInstance3D
                {
                    Name = $"{Path.GetFileNameWithoutExtension(assetPath)}_p{pi}",
                    Multimesh = mm,
                    MaterialOverride = materialOverride ?? part.Material,
                    CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                    Layers = skipGroundBloodDecals ? 2u : 1u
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

    private void PoseKlamathDoor(KlamathDoorVisual visual, bool open)
    {
        if (!IsInstanceValid(visual.Pivot)) return;
        float openDelta = visual.IsFenceGate ? Mathf.Pi * 0.45f : Mathf.Pi * 0.48f;
        visual.Pivot.Rotation = new Vector3(0f, visual.BaseYaw + (open ? openDelta : 0f), 0f);
    }

    private void UpdateKlamathRoofOcclusion()
    {
        if (_klamathRoofs.Count == 0 || _layout == null) return;
        bool baseVisible = ArchitectureActive && _hud.Filters["roof"];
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

    private void ApplyKlamathFilterVisibility()
    {
        ApplyKlamathCanyonFilterVisibility();
        if (_klamathRoot == null || !IsInstanceValid(_klamathRoot)) return;
        _klamathRoot.Visible = ArchitectureActive;
        if (_klamathWallsNode != null && IsInstanceValid(_klamathWallsNode))
            _klamathWallsNode.Visible = ArchitectureActive && _hud.Filters["wall"];
        if (_klamathPropsNode != null && IsInstanceValid(_klamathPropsNode))
            _klamathPropsNode.Visible = ArchitectureActive && _hud.Filters["scenery"];
        if (_klamathDoorsNode != null && IsInstanceValid(_klamathDoorsNode))
            _klamathDoorsNode.Visible = ArchitectureActive && _hud.Filters["exit"];
        UpdateKlamathRoofOcclusion();
    }

    private bool TryGetKlamathInspectorPose(string key, out Vector3 center, out float yaw, out float radius)
    {
        if (_klamathInspectorPose.TryGetValue(key, out KlamathInspectorProp? rec))
        {
            center = rec.Center;
            yaw = rec.YawRadians;
            radius = rec.Radius;
            return true;
        }
        center = Vector3.Zero;
        yaw = 0f;
        radius = 0.72f;
        return false;
    }

    private static bool TryRayIntersectAabb(Vector3 origin, Vector3 dir, Aabb box, out float tHit)
    {
        float tMin = 0f, tMax = 700f;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = origin[axis], d = dir[axis];
            float b0 = box.Position[axis], b1 = box.End[axis];
            if (MathF.Abs(d) < 1e-6f)
            {
                if (o < b0 || o > b1) { tHit = 0f; return false; }
            }
            else
            {
                float inv = 1f / d;
                float t0 = (b0 - o) * inv;
                float t1 = (b1 - o) * inv;
                if (t0 > t1) (t0, t1) = (t1, t0);
                tMin = MathF.Max(tMin, t0);
                tMax = MathF.Min(tMax, t1);
                if (tMin > tMax) { tHit = 0f; return false; }
            }
        }
        tHit = tMin;
        return true;
    }

    private Shape3D? GetOrCreatePickShapeForMesh(Mesh mesh, Dictionary<Mesh, Shape3D> cache)
    {
        if (cache.TryGetValue(mesh, out Shape3D? existing))
            return existing;
        int faceCount = 0;
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            Godot.Collections.Array arrays = mesh.SurfaceGetArrays(s);
            if (arrays.Count > (int)Mesh.ArrayType.Index && arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.PackedInt32Array)
                faceCount += arrays[(int)Mesh.ArrayType.Index].AsInt32Array().Length / 3;
            else if (arrays.Count > (int)Mesh.ArrayType.Vertex && arrays[(int)Mesh.ArrayType.Vertex].VariantType == Variant.Type.PackedVector3Array)
                faceCount += arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length / 3;
        }
        Shape3D shape;
        if (faceCount > 0 && faceCount <= 5000)
        {
            shape = _worldResources.Own(mesh.CreateTrimeshShape());
        }
        else
        {
            Aabb b = mesh.GetAabb();
            shape = _worldResources.Own(new BoxShape3D
            {
                Size = new Vector3(MathF.Max(0.08f, b.Size.X), MathF.Max(0.08f, b.Size.Y), MathF.Max(0.08f, b.Size.Z))
            });
        }
        cache[mesh] = shape;
        return shape;
    }

    /// <summary>
    /// Registers pixel-accurate 3D picking colliders on <see cref="KlamathPick3DLayer"/> matching the exact visual mesh
    /// geometry and world transform of a placed 3D object so players can click ANY part of the 3D object to inspect or
    /// interact with it in both Normal Gameplay and Inspector Mode without ever turning off 3D architecture.
    /// </summary>
    private void RegisterKlamath3DPickForAsset(
        Node3D parent,
        PreviewObject obj,
        string filterKey,
        ArroyoAsset asset,
        Transform3D worldTransform,
        Dictionary<Mesh, Shape3D> shapeCache)
    {
        var body = new StaticBody3D
        {
            Name = $"Pick3D_{obj.Source.Offset}",
            CollisionLayer = KlamathPick3DLayer,
            CollisionMask = 0,
            Transform = worldTransform
        };
        bool added = false;
        foreach (ArroyoPart part in asset.Parts)
        {
            Shape3D? shape = GetOrCreatePickShapeForMesh(part.Mesh, shapeCache);
            if (shape == null) continue;
            Transform3D partTf = part.Transform;
            if (shape is BoxShape3D)
            {
                Aabb mb = part.Mesh.GetAabb();
                partTf = partTf * new Transform3D(Basis.Identity, mb.Position + mb.Size * 0.5f);
            }
            body.AddChild(new CollisionShape3D { Shape = shape, Transform = partTf });
            added = true;
        }
        if (!added)
        {
            body.QueueFree();
            return;
        }
        parent.AddChild(body);
        _klamath3DPickBodies[body.GetInstanceId()] = (obj, filterKey);
    }

    /// <summary>
    /// Registers pixel-accurate 3D picking colliders from an already-instantiated <see cref="Node3D"/> hierarchy
    /// (e.g. a GLTF wall torch or custom 3D prop) on <see cref="KlamathPick3DLayer"/>.
    /// </summary>
    private Aabb RegisterKlamath3DPickForNodeHierarchy(
        Node3D parent,
        PreviewObject obj,
        string filterKey,
        Node3D visualRoot,
        Transform3D rootWorldTransform,
        Dictionary<Mesh, Shape3D> shapeCache)
    {
        var body = new StaticBody3D
        {
            Name = $"Pick3DNode_{obj.Source.Offset}",
            CollisionLayer = KlamathPick3DLayer,
            CollisionMask = 0,
            Transform = rootWorldTransform
        };
        bool hasBounds = false;
        Aabb worldBounds = default;

        void Walk(Node node, Transform3D localAccum)
        {
            if (node is MeshInstance3D mi && mi.Mesh != null)
            {
                Shape3D? shape = GetOrCreatePickShapeForMesh(mi.Mesh, shapeCache);
                if (shape != null)
                {
                    Transform3D colTf = localAccum;
                    if (shape is BoxShape3D)
                    {
                        Aabb mb = mi.Mesh.GetAabb();
                        colTf = colTf * new Transform3D(Basis.Identity, mb.Position + mb.Size * 0.5f);
                    }
                    body.AddChild(new CollisionShape3D { Shape = shape, Transform = colTf });
                }
                Aabb wb = TransformAabb(mi.Mesh.GetAabb(), rootWorldTransform * localAccum);
                worldBounds = hasBounds ? worldBounds.Merge(wb) : wb;
                hasBounds = true;
            }
            foreach (Node child in node.GetChildren())
            {
                Transform3D next = child is Node3D n3 ? localAccum * n3.Transform : localAccum;
                Walk(child, next);
            }
        }

        Walk(visualRoot, Transform3D.Identity);
        if (hasBounds)
        {
            parent.AddChild(body);
            _klamath3DPickBodies[body.GetInstanceId()] = (obj, filterKey);
        }
        else
        {
            body.QueueFree();
        }
        return worldBounds;
    }

    private PreviewObject? RaycastKlamath3DPickLayer(Vector2 screen, bool inspectorMode, out float hitDistance)
    {
        hitDistance = float.MaxValue;
        if (_klamath3DPickBodies.Count == 0 || !ArchitectureActive)
            return null;

        Vector3 rayOrigin = _camera.ProjectRayOrigin(screen);
        Vector3 rayDir = _camera.ProjectRayNormal(screen);
        Vector3 rayEnd = rayOrigin + rayDir * 700f;
        var excluded = new Godot.Collections.Array<Rid>();

        for (int attempt = 0; attempt < 12; attempt++)
        {
            using var query = PhysicsRayQueryParameters3D.Create(rayOrigin, rayEnd, KlamathPick3DLayer);
            if (excluded.Count > 0) query.Exclude = excluded;
            using var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
            if (!hit.TryGetValue("collider", out Variant val) || val.AsGodotObject() is not StaticBody3D body)
                return null;
            if (!_klamath3DPickBodies.TryGetValue(body.GetInstanceId(), out var rec))
            {
                excluded.Add(body.GetRid());
                continue;
            }
            bool filterAllowed = !inspectorMode || (!_hud.Filters.TryGetValue(rec.FilterKey, out bool fOn) || fOn);
            if (!filterAllowed || !VisibleObject(rec.Obj))
            {
                excluded.Add(body.GetRid());
                continue;
            }
            if (hit.TryGetValue("position", out Variant posVar))
                hitDistance = rayOrigin.DistanceTo(posVar.AsVector3());
            return rec.Obj;
        }
        return null;
    }

    /// <summary>
    /// Unified 3D-first picking for Klamath scenes (both Inspector Mode and Normal Gameplay Mode):
    /// 1. Living critters &amp; fallen 3D corpses (exact posed 3D bounds);
    /// 2. Pixel-accurate Layer 4 3D mesh trimesh raycast (hitting any visible part of the placed 3D object);
    /// 3. Placed 3D prop world AABBs (preferring small interactive items/props over large enclosing canopies).
    /// </summary>
    private PreviewObject? TryPickKlamath3DObject(Vector2 screen, bool inspectorMode)
    {
        if (!ArchitectureActive || !(KlamathDowntownActive || KlamathCanyonActive || KlamathGrazingActive || KlamathTrappingActive || KlamathToxicActive))
            return null;

        Vector3 rayOrigin = _camera.ProjectRayOrigin(screen);
        Vector3 rayDir = _camera.ProjectRayNormal(screen);

        // 1. Visible critters FIRST using their REAL 3D collision AABBs (living mobs & fallen 3D corpses!)
        float bestCritterT = float.MaxValue;
        PreviewObject? bestCritter = null;
        if (_layout != null && (!inspectorMode || _hud.Filters["critter"]))
        {
            foreach (PreviewObject obj in _layout.Objects)
            {
                if (obj.Kind != PreviewKind.Critter || !VisibleObject(obj)) continue;
                if (!TryGetCritterWorldAabb(obj, out Aabb critBox)) continue;
                if (TryRayIntersectAabb(rayOrigin, rayDir, critBox.Grow(0.10f), out float t) && t < bestCritterT)
                {
                    bestCritterT = t;
                    bestCritter = obj;
                }
            }
        }
        // 2. Pixel-accurate real 3D mesh raycast on Layer 4 (KlamathPick3DLayer)
        PreviewObject? trimeshHit = RaycastKlamath3DPickLayer(screen, inspectorMode, out float trimeshT);
        if (bestCritter != null && trimeshHit != null)
            return trimeshT + 0.45f < bestCritterT ? trimeshHit : bestCritter;
        if (bestCritter != null)
            return bestCritter;
        if (trimeshHit != null)
            return trimeshHit;

        // 3. Placed 3D world AABB fallback (covers Downtown/Canyon props and small edge-click tolerance on items/torches!)
        if (_klamathInspectorPicks.Count > 0)
        {
            float bestInteractiveT = float.MaxValue;
            PreviewObject? bestInteractive = null;
            float bestSceneryT = float.MaxValue;
            PreviewObject? bestScenery = null;

            foreach (KlamathInspectorProp rec in _klamathInspectorPicks)
            {
                if (inspectorMode && _hud.Filters.TryGetValue(rec.FilterKey, out bool fOn) && !fOn) continue;
                if (!VisibleObject(rec.Obj)) continue;
                float pad = rec.Obj.Kind is PreviewKind.Item or PreviewKind.Door ? 0.10f : (inspectorMode ? 0.08f : 0.04f);
                Aabb padded = rec.WorldBounds.Grow(pad);
                if (!TryRayIntersectAabb(rayOrigin, rayDir, padded, out float t)) continue;

                // Prioritize compact interactive items/containers/doors over huge enclosing tree canopies
                if (rec.Obj.Kind is PreviewKind.Item or PreviewKind.Door)
                {
                    if (t < bestInteractiveT) { bestInteractiveT = t; bestInteractive = rec.Obj; }
                }
                else
                {
                    // On normal gameplay, avoid letting oversized AABB corners of giant trees hijack ground clicks
                    // when the trimesh raycast already missed the actual visible tree geometry!
                    if (!inspectorMode && _klamath3DPickBodies.Count > 0 && MathF.Max(rec.WorldBounds.Size.X, rec.WorldBounds.Size.Z) > 2.2f)
                        continue;
                    if (t < bestSceneryT) { bestSceneryT = t; bestScenery = rec.Obj; }
                }
            }

            if (bestInteractive != null) return bestInteractive;
            if (bestScenery != null) return bestScenery;
        }

        return null;
    }

    /// <summary>
    /// Effortless Inspector Mode object picking: ray-tests actual placed 3D Klamath props, doors, and critters using
    /// real 3D mesh colliders and world bounds (respecting the separate Roof/Wall/Critter/Object toggles!) before
    /// falling back to legacy physics picking.
    /// </summary>
    private PreviewObject? InspectorObjectAtScreen(Vector2 screen)
    {
        PreviewObject? picked3D = TryPickKlamath3DObject(screen, inspectorMode: true);
        if (picked3D != null) return picked3D;

        PreviewObject? fallback = InteractionObjectAtScreen(screen);
        // Never allow stale invisible 2D hex placeholder cubes to fire ghost hits when a real 3D model owns that object!
        if (fallback != null && ArchitectureActive && _klamathInspectorPose.ContainsKey(fallback.Source.Key))
            return null;
        return fallback;
    }

    /// <summary>
    /// Synchronizes Fallout 2's hex navigation grid with the actual solid 3D mesh footprints of placed Klamath props
    /// (wrecked cars, wall-snapped mailbox, furniture, boulders, tree trunks, and the crashed Vertibird) while strictly
    /// protecting every door, exit, arrival hex, ladder, and critter/container approach.
    /// </summary>
    private readonly record struct OrientedSolidFootprint(Aabb LocalBounds, Transform3D Transform, float ShrinkMargin);

    private void RegisterKlamath3DFootprintBlockers(
        int mapId,
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds,
        IEnumerable<int>? explicitBlockedHexes = null,
        HexBlockOverrides? authoredHexBlocks = null,
        List<OrientedSolidFootprint>? orientedBounds = null)
    {
        if (_campaign == null || _layout == null || _doors == null) return;
        if (authoredHexBlocks == null)
            RecordLastFootprintInputs(mapId, solidBounds, explicitBlockedHexes, orientedBounds);
        bool hasManualHexOverrides = authoredHexBlocks != null && (authoredHexBlocks.Block.Length > 0 || authoredHexBlocks.Unblock.Length > 0);
        bool hasOriented = orientedBounds != null && orientedBounds.Count > 0;
        if (!ArchitectureActive || (solidBounds.Count == 0 && !hasOriented && explicitBlockedHexes == null && !hasManualHexOverrides))
        {
            _campaign.SetExtraBlockedHexes(mapId, _elevation, null);
            _navigation = _doors.Navigation(_elevation);
            return;
        }

        _campaign.SetExtraBlockedHexes(mapId, _elevation, null);
        HexNavigation baseNav = _doors.Navigation(_elevation);

        var protectedHexes = new HashSet<int>();
        void Protect(int hex, bool withNeighbors = false)
        {
            if (!HexNavigation.Valid(hex)) return;
            protectedHexes.Add(hex);
            if (withNeighbors)
            {
                for (int d = 0; d < 6; d++)
                    if (FalloutGrid.Neighbor(hex, d) is int n) protectedHexes.Add(n);
            }
        }

        if (_map != null && _elevation == _map.Prefix.Header.EnteringElevation)
            Protect(_map.Prefix.Header.EnteringTile, withNeighbors: true);
        if (_travel != null && _travel.Location.Elevation == _elevation)
            Protect(_travel.Location.Hex, withNeighbors: true);
        if (_walker != null)
            Protect(_walker.CurrentHex, withNeighbors: true);

        if (mapId == PrologueWorldMap.Downtown)
        {
            Protect(21871, withNeighbors: true);
            Protect(22699, withNeighbors: true);
            Protect(17704, withNeighbors: true);
        }
        else if (mapId == PrologueWorldMap.Mall)
        {
            Protect(28479, withNeighbors: true); // East arrival from Downtown
            Protect(28278, withNeighbors: true);
            Protect(10690, withNeighbors: true); // NW Rat Caves manhole (traphol)
            Protect(13469, withNeighbors: true); // North Garage Rat Caves ladder (hole2)
            Protect(24677, withNeighbors: true); // Chrysalis Motors Highwayman (carspec2)
            Protect(16072, withNeighbors: true); // Scripted Nuka-Cola machine (zinuke.int)
            Protect(17073, withNeighbors: true); // Pickupable Nuka-Cola bottle
        }
        else if (mapId == PrologueWorldMap.Canyon)
        {
            Protect(20060, withNeighbors: true);
            Protect(18472, withNeighbors: true);
            Protect(17102, withNeighbors: true);
            Protect(19701, withNeighbors: true);
        }
        else if (mapId == PrologueWorldMap.Grazing)
        {
            Protect(KlamathGrazingCatalog.ScriptedArrivalTile, withNeighbors: true);
            Protect(KlamathGrazingCatalog.TorrGuardTile, withNeighbors: true);
            Protect(KlamathGrazingCatalog.ShackDoorwayTile, withNeighbors: true);
            Protect(24327, withNeighbors: true); // Shack interior center walkable pad
            Protect(KlamathGrazingCatalog.RadscorpionLimbsTile, withNeighbors: true);
            Protect(KlamathGrazingCatalog.ShackBookcaseTile, withNeighbors: true);
        }
        else if (mapId == PrologueWorldMap.TrappingCaves)
        {
            Protect(KlamathTrappingCatalog.DefaultEnteringTile, withNeighbors: true);
            Protect(KlamathTrappingCatalog.ShackDoorTile, withNeighbors: true);
            Protect(KlamathTrappingCatalog.ShackDoorwayTile, withNeighbors: true);
            Protect(KlamathTrappingCatalog.ShackLightTile, withNeighbors: true); // Shack interior center walkable pad
            Protect(KlamathTrappingCatalog.StillTile, withNeighbors: true);
            Protect(KlamathTrappingCatalog.FirewoodTileA, withNeighbors: true);
            Protect(KlamathTrappingCatalog.FirewoodTileB, withNeighbors: true);
            Protect(KlamathTrappingCatalog.BoozeTileA, withNeighbors: true);
            Protect(KlamathTrappingCatalog.BoozeTileB, withNeighbors: true);
            Protect(KlamathTrappingCatalog.NorthBookcaseTile, withNeighbors: true);
            Protect(KlamathTrappingCatalog.EastBookcaseTile, withNeighbors: true);
        }
        else if (mapId == PrologueWorldMap.ToxicCaves)
        {
            if (_elevation == 0)
            {
                Protect(KlamathToxicCavesCatalog.Elev0EntryTile, withNeighbors: true);
                Protect(18335, withNeighbors: true); // Smiley rescue arrival hex
                Protect(KlamathToxicCavesCatalog.Elev0AlcoveDoorTile, withNeighbors: true);
                Protect(KlamathToxicCavesCatalog.Elev0LadderDownTile, withNeighbors: true);
            }
            else if (_elevation == 1)
            {
                Protect(KlamathToxicCavesCatalog.Elev1LadderUpTile, withNeighbors: true);
                Protect(KlamathToxicCavesCatalog.Elev1TorchTile, withNeighbors: true);
                Protect(15652, withNeighbors: true); // Elevator trigger
                Protect(KlamathToxicCavesCatalog.Elev1ElevatorDoorTile, withNeighbors: true);
                Protect(16052, withNeighbors: true); // Elevator arrival
                Protect(KlamathToxicCavesCatalog.Elev1GeneratorDoorTile, withNeighbors: true);
                Protect(KlamathToxicCavesCatalog.Elev1GeneratorTile, withNeighbors: true);
                Protect(KlamathToxicCavesCatalog.Elev1SmileyTile, withNeighbors: true);
            }
            else if (_elevation == 2)
            {
                Protect(14080, withNeighbors: true); // Elevator trigger
                Protect(KlamathToxicCavesCatalog.Elev2ElevatorDoorTile, withNeighbors: true);
                Protect(14480, withNeighbors: true); // Elevator arrival
                Protect(KlamathToxicCavesCatalog.Elev2SentryBotTile, withNeighbors: true);
                Protect(KlamathToxicCavesCatalog.Elev2RobotPodTileA, withNeighbors: true);
                Protect(KlamathToxicCavesCatalog.Elev2RobotPodTileB, withNeighbors: true);
            }
        }

        var interactableTargets = new List<int>();
        foreach (PreviewObject obj in _layout.Objects)
        {
            int tile = obj.Source.Header.Tile;
            if (!HexNavigation.Valid(tile)) continue;
            if (obj.Kind == PreviewKind.Door || obj.Kind == PreviewKind.Exit)
                Protect(tile, withNeighbors: true);
            else if (obj.Kind == PreviewKind.Critter || obj.Kind == PreviewKind.Item)
            {
                Protect(tile, withNeighbors: false);
                interactableTargets.Add(tile);
            }
            else if (IsLadder(obj) || IsScriptedUse(obj))
                Protect(tile, withNeighbors: true);
        }

        var candidateBlocked = new HashSet<int>();
        foreach (var (bounds, shrink) in solidBounds)
        {
            float minX = bounds.Position.X + shrink;
            float maxX = bounds.End.X - shrink;
            float minZ = bounds.Position.Z + shrink;
            float maxZ = bounds.End.Z - shrink;
            if (maxX < minX) { float mid = 0.5f * (bounds.Position.X + bounds.End.X); minX = mid - 0.14f; maxX = mid + 0.14f; }
            if (maxZ < minZ) { float mid = 0.5f * (bounds.Position.Z + bounds.End.Z); minZ = mid - 0.14f; maxZ = mid + 0.14f; }

            for (double x = minX - 0.15; x <= maxX + 0.15; x += 0.35)
            {
                for (double z = minZ - 0.15; z <= maxZ + 0.15; z += 0.35)
                {
                    int? hexOpt = FalloutGrid.HexAt(new GroundPoint(x + _layout.Origin.X, z + _layout.Origin.Z));
                    if (hexOpt is not int hex || !HexNavigation.Valid(hex)) continue;
                    if (protectedHexes.Contains(hex) || baseNav.IsExit(hex) || !baseNav.Walkable(hex)) continue;
                    GroundPoint hc = FalloutGrid.HexCenter(hex) - _layout.Origin;
                    if (hc.X >= minX - 0.24 && hc.X <= maxX + 0.24 && hc.Z >= minZ - 0.24 && hc.Z <= maxZ + 0.24)
                        candidateBlocked.Add(hex);
                }
            }
        }
        if (orientedBounds != null)
        {
            foreach (OrientedSolidFootprint fp in orientedBounds)
            {
                float scaleX = fp.Transform.Basis.Column0.Length();
                float scaleZ = fp.Transform.Basis.Column2.Length();
                if (scaleX <= 1e-4f || scaleZ <= 1e-4f) continue;
                Aabb worldBox = TransformAabb(fp.LocalBounds, fp.Transform);
                float halfWorldX = MathF.Max(0.14f, fp.LocalBounds.Size.X * 0.5f * scaleX - fp.ShrinkMargin);
                float halfWorldZ = MathF.Max(0.14f, fp.LocalBounds.Size.Z * 0.5f * scaleZ - fp.ShrinkMargin);
                Vector3 localCenter = fp.LocalBounds.GetCenter();
                float worldCenterY = (fp.Transform * localCenter).Y;
                Transform3D invTf = fp.Transform.AffineInverse();

                for (double x = worldBox.Position.X - 0.15; x <= worldBox.End.X + 0.15; x += 0.35)
                {
                    for (double z = worldBox.Position.Z - 0.15; z <= worldBox.End.Z + 0.15; z += 0.35)
                    {
                        int? hexOpt = FalloutGrid.HexAt(new GroundPoint(x + _layout.Origin.X, z + _layout.Origin.Z));
                        if (hexOpt is not int hex || !HexNavigation.Valid(hex)) continue;
                        if (protectedHexes.Contains(hex) || baseNav.IsExit(hex) || !baseNav.Walkable(hex)) continue;
                        GroundPoint hc = FalloutGrid.HexCenter(hex) - _layout.Origin;
                        Vector3 localPt = invTf * new Vector3((float)hc.X, worldCenterY, (float)hc.Z);
                        float dxWorld = MathF.Abs(localPt.X - localCenter.X) * scaleX;
                        float dzWorld = MathF.Abs(localPt.Z - localCenter.Z) * scaleZ;
                        if (dxWorld <= halfWorldX + 0.24f && dzWorld <= halfWorldZ + 0.24f)
                            candidateBlocked.Add(hex);
                    }
                }
            }
        }
        if (explicitBlockedHexes != null)
        {
            foreach (int hex in explicitBlockedHexes)
                if (HexNavigation.Valid(hex) && !protectedHexes.Contains(hex) && !baseNav.IsExit(hex) && baseNav.Walkable(hex))
                    candidateBlocked.Add(hex);
        }

        foreach (int targetHex in interactableTargets)
        {
            int walkableBefore = 0;
            int walkableAfter = 0;
            int? bestRestore = null;
            for (int d = 0; d < 6; d++)
            {
                if (FalloutGrid.Neighbor(targetHex, d) is not int n || !baseNav.Walkable(n) || baseNav.IsExit(n)) continue;
                walkableBefore++;
                if (!candidateBlocked.Contains(n)) walkableAfter++;
                else bestRestore ??= n;
            }
            if (walkableBefore > 0 && walkableAfter == 0 && bestRestore.HasValue)
                candidateBlocked.Remove(bestRestore.Value);
        }

        if (authoredHexBlocks != null)
            candidateBlocked = MapAuthoringStore.MergeHexBlocks(candidateBlocked, authoredHexBlocks, protectedHexes);

        _campaign.SetExtraBlockedHexes(mapId, _elevation, candidateBlocked);
        _navigation = _doors.Navigation(_elevation);
        GD.Print($"KLAMATH_3D_BLOCKERS_OK: map={mapId}, elev={_elevation}, props={solidBounds.Count + (orientedBounds?.Count ?? 0)}, extra_blocked_hexes={candidateBlocked.Count}.");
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
        ApplyKlamathFilterVisibility();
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

            // --- Dedicated 12-Item Prop & Slaughterhouse Gore Audit Close-Ups! ---
            // Item 1: Brahmin Corral Fence & X-Braced Gate
            _camera.Size = 12.0f;
            _focus = new Vector3(-4.0f, 0f, 7.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-01-corral.png"));

            // Items 2, 3, 4: SE House Exterior Pots + Unlit Oil Drum + Wooden Hand-Cart (wall clearance!)
            _camera.Size = 9.0f;
            _focus = new Vector3(-23.5f, 0f, 16.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-02-pots-barrels-cart.png"));

            // Item 7: Gooseneck Streetlamps corridor (all facing street!) + broken stub
            _camera.Size = 16.0f;
            _focus = new Vector3(-26.0f, 0f, -24.0f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-07-streetlights.png"));

            // Item 8 & 10: Firepit Ruin Camp (stand under ruined roof overhang at 23356 so campfire, bowl, dirty mat & spool table are 100% visible!)
            _walkerNode.Position = TilePos(23356);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 9.2f;
            _focus = new Vector3(-72.0f, 0f, -9.2f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-08-firepit-camp.png"));
            _walkerNode.Position = savedWalkerPos;
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(2);

            // Item 10: NW Trash & Scrap Yard (FO4 trash/scrap piles, stacked crates, tires & grey cobble rubble!)
            _camera.Size = 12.5f;
            _focus = new Vector3(-36.5f, 0f, -71.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-10-trash-yard.png"));

            // Item 11: Dunton's SW Shack Corner alternating hollow concrete cinderblock stack (cnx1002!)
            _camera.Size = 6.2f;
            _focus = new Vector3(-24.8f, 0.5f, -45.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-11-cinderblock.png"));

            // Item 12: Single non-overlapping wrecked car east of Vic's Shack (fused car5!)
            _camera.Size = 8.5f;
            _focus = new Vector3(30.4f, 0f, -34.2f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-12-car-wreck.png"));

            // Item 9: Dunton's Slaughterhouse ROOF REVEALED — 7 dead butchered animals, blood pools, entrails, bloody butcher table & blood barrels!
            _walkerNode.Position = TilePos(15095);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(4);
            _camera.Size = 11.2f;
            _focus = new Vector3(-16.2f, 0f, -51.0f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-09-slaughterhouse-gore.png"));

            // Item 9b: Tight close-up of Dunton's right slaughter room (stand at 15493 to cut south wall & reveal ALL gore: Butcher Table, Blood Barrels, Brahmin, Dog, Golden Gecko & PigRat!)
            _walkerNode.Position = TilePos(15493);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(4);
            _camera.Size = 9.2f;
            _focus = new Vector3(-14.0f, 0f, -50.2f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-09b-slaughterhouse-right.png"));

            // Item 9 & 14: NW Big Junk+Rock Pile (njunk1, junk2, rock07/09/10, chair2, table4, weed05/07/08, tires!)
            _walkerNode.Position = savedWalkerPos;
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 10.5f;
            _focus = new Vector3(-37.5f, 0f, -68.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-13-njunk1-big-pile.png"));

            // Item 10, 15, 16: Blades North Breach (hex 20931 OPEN!), Ruined Armchair (chair2), Dirty Floor Double Bed (bed1), Tire Couch (char06)!
            _walkerNode.Position = TilePos(21526);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 11.5f;
            _focus = new Vector3(-47.5f, 0f, -18.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-14-blades-breach-20931.png"));

            // Item 32, 33, 35, 37, 38: Golden Gecko North room close-up (flat Elvis, Food Box bigbox2, Smashed Broken Dresser, dining chairs!)
            _walkerNode.Position = TilePos(15318);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 9.5f;
            _focus = new Vector3(-37.5f, 0f, -49.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-15-gecko-elvis-foodbox.png"));

            // Item 36 & 41: Golden Gecko SE Bar close-up (stand at 18718 to cut south wall & reveal Alembic Still Table bar01 + fused ltable5+6!)
            _walkerNode.Position = TilePos(18718);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 9.5f;
            _focus = new Vector3(-37.5f, 0f, -32.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-16-still-table-bar01.png"));

            // Item 12 & 26: Bathhouse South interior (stand at 18674 to cut south wall & reveal ClassicStreetLightV1 flamp5 + ClassicConcreteChair char04!)
            _walkerNode.Position = TilePos(18674);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 9.2f;
            _focus = new Vector3(0.5f, 0f, -31.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-17-bathhouse-flamp5-chairs.png"));

            // Item 7 & 39: SW Ruined House interior (stand at 26535 to reveal FO4 Footlocker footlkr1 + ClassicCouchTire char05/06!)
            _walkerNode.Position = TilePos(26535);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 10.5f;
            _focus = new Vector3(-47.0f, 0f, 8.0f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "prop-18-footlocker-sw.png"));

            // --- V4 26-Review Dedicated Close-Up Audit Shots! ---
            // V4-01 (Rev 1): Golden Gecko streetlamp right beside fire hydrant on SOUTH sidewalk!
            _walkerNode.Position = savedWalkerPos;
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(2);
            _camera.Size = 8.2f;
            _focus = new Vector3(-45.5f, 0f, -28.0f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v4-01-gecko-streetlamp-hydrant.png"));

            // V4-02 (Rev 18): BOTH North & South Brahmin Corrals closed 100% watertight on all 4 sides!
            _camera.Size = 18.0f;
            _focus = new Vector3(-15.0f, 0f, -62.0f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v4-02a-north-corral-closed.png"));
            _camera.Size = 14.5f;
            _focus = new Vector3(-5.2f, 0f, 11.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v4-02b-south-corral-closed.png"));

            // V4-03 (Rev 21, 22, 23): Buckner House interior — HomeOfficeDesk + Chair ID 16, CornerComputerDesk (mdesk1+2), bvs26 ID 534!
            _walkerNode.Position = Point(bucknerRoof.Cluster.Center, 0f);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 11.5f;
            _focus = new Vector3(-0.8f, 0f, -13.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v4-03-buckner-desks-tables.png"));

            // V4-04 (Rev 4, 8, 24, 25, 26): Bathhouse interior — PoolTable + 3 chairs + flamp5, LongTable + TabletopContainer, njunk1 ID 394, wlamp3, East Beds (76, 354, 350, 342) + Dressers!
            _walkerNode.Position = TilePos(18676);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 10.5f;
            _focus = new Vector3(-2.0f, 0f, -33.2f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v4-04a-bathhouse-pool-longtable.png"));
            _walkerNode.Position = TilePos(16674);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 13.5f;
            _focus = new Vector3(3.5f, 0f, -46.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v4-04b-bathhouse-beds-lamps-njunk394.png"));
            _walkerNode.Position = TilePos(16480);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 8.2f;
            _focus = new Vector3(-3.5f, 0f, -41.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v4-04c-bathhouse-storage-njunk394.png"));

            // V4-05 (Rev 20): Toilets facing doorways (East restroom + NE outhouse)
            _walkerNode.Position = TilePos(20860);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 7.2f;
            _focus = new Vector3(13.8f, 0f, -19.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v4-05-toilets-facing-door.png"));

            // V4-06 (Rev 3, 4, 5): SE House interior dining chairs + bed ID 28 + Cart ID 440 outside wall!
            if (seHouseRoof != null)
            {
                _walkerNode.Position = Point(seHouseRoof.Cluster.Center, 0f);
                _occlusionDirty = true;
                UpdateWallOcclusion();
                await Frames(3);
                _camera.Size = 12.5f;
                _focus = new Vector3(-25.0f, 0f, 10.5f);
                UpdateCamera();
                await Frames(4);
                await Capture(Path.ChangeExtension(_capture, "v4-06-sehouse-chairs-bed28-cart440.png"));
            }

            // V4-07 (Rev 4, 6, 9, 10, 11): Golden Gecko North bedrooms (bed5 ID 244, bed/chair clearance, broken table4, broken dresser) + Blades (beds 664, 714, 624, FO4 dirty floor mattress, leaning boards)!
            if (geckoRoof != null)
            {
                _walkerNode.Position = Point(geckoRoof.Cluster.Center, 0f);
                _occlusionDirty = true;
                UpdateWallOcclusion();
                await Frames(3);
                _camera.Size = 11.0f;
                _focus = new Vector3(-37.5f, 0f, -45.5f);
                UpdateCamera();
                await Frames(4);
                await Capture(Path.ChangeExtension(_capture, "v4-07a-gecko-beds-tables-dressers.png"));
            }
            _walkerNode.Position = TilePos(22934);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 12.5f;
            _focus = new Vector3(-47.5f, 0f, -14.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v4-07b-blades-beds-mattress-boards.png"));

            // --- V5 20-Item Complete Visual Verification Close-Ups! ---
            // V5-01 (#1): Door ID 54 SE ruined house — standard dark wood planks eroding organically into Klamath desert dirt!
            if (seHouseRoof != null)
                _walkerNode.Position = Point(seHouseRoof.Cluster.Center, 0f);
            else
                _walkerNode.Position = TilePos(27902);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 10.5f;
            _focus = new Vector3(-23.5f, 0f, 15.2f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-01-door54-eroded-wood-floor.png"));

            // V5-02 (#2): SW House Footlocker ID 108 centered at foot of bed facing +Z toward camera!
            _walkerNode.Position = TilePos(26535);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 7.8f;
            _focus = new Vector3(-51.5f, 0f, 7.6f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-02-sw-footlocker108.png"));

            // V5-03 (#3, #8, #12): Bathhouse Large Metal Table ID 302 + Mirror ID 374 on North wall + flat Broken Dresser ID 1048!
            _walkerNode.Position = TilePos(18676);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 9.5f;
            _focus = new Vector3(-1.2f, 0f, -32.8f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-03a-bathhouse-metaltable302.png"));

            _walkerNode.Position = TilePos(16066);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 9.5f;
            _focus = new Vector3(6.2f, 0f, -46.8f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-03b-bathhouse-mirror374-dresr1048.png"));

            // V5-04 (#4): Western ruined building stone-ring campfire ID 170 with REAL FO4 HD flames, embers & smoke!
            _hud.Filters["roof"] = false;
            ApplyFilters();
            _walkerNode.Position = TilePos(22958);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 6.5f;
            _focus = new Vector3(-71.88f, 0f, -10.50f);
            UpdateCamera();
            await Frames(6);
            await Capture(Path.ChangeExtension(_capture, "v5-04-campfire-fo4-fire.png"));
            _hud.Filters["roof"] = true;
            ApplyFilters();

            // V5-05 (#5): Dunton's Slaughterhouse showing Brahmin ID 42 (t=15300) lying 100% FLAT DEAD in gore!
            _walkerNode.Position = TilePos(15100);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 10.5f;
            _focus = new Vector3(-19.5f, 0f, -48.8f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-05-slaughterhouse-brahmin42-flat.png"));

            // V5-06 (#6, #10, #13, #14, #15, #16, #17, #18): Buckner House complete interior close-ups!
            _walkerNode.Position = Point(bucknerRoof.Cluster.Center, 0f);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 12.0f;
            _focus = new Vector3(0.2f, 0f, -11.0f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-06a-buckner-desk428-chair16-mirror20-bed572-still420.png"));

            // V5-06b (#17, #18): Stand at Golden Gecko Pelt ID 28 (t=21471) so interior wall cuts cleanly to reveal pickupable pelt over eroded carpt29 floor hole!
            _walkerNode.Position = TilePos(21471);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 6.4f;
            _focus = new Vector3(3.46f, 0f, -17.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-06b-buckner-pelt28-floor-hole.png"));

            // V5-06c (#14, #15): Unobstructed NW->SE view into Buckner South rooms showing Bed ID 572 flush on East wall clear of doorway & Still ID 420 flush on South wall!
            float savedYaw = _yaw;
            _hud.Filters["roof"] = false;
            ApplyFilters();
            _walkerNode.Position = new Vector3(4.2f, 0f, -6.2f);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            _yaw = savedYaw - Mathf.Pi * 0.5f;
            _camera.Size = 10.6f;
            _focus = new Vector3(0.6f, 0f, -6.8f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-06c-buckner-bed572-still420.png"));
            _yaw = savedYaw;
            _hud.Filters["roof"] = true;
            ApplyFilters();

            // V5-07 (#11, #19): Buckner House SW corner Mailbox ID 270 flush against wall + NE/North RedBrick exterior walls!
            _walkerNode.Position = savedWalkerPos;
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(2);
            _camera.Size = 8.2f;
            _focus = new Vector3(-11.5f, 0f, -3.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-07a-buckner-mailbox270.png"));

            // V5-07c (Item 1): Wrecked car + Newspaper Box / Crates clearance & 3D car hex blocking close-up!
            var newsboxProp = _klamathInspectorPicks.FirstOrDefault(p =>
                _klamathLabels.TryGetValue(p.Obj.Source.Key, out string? lbl) && lbl == "Newspaper Box");
            if (newsboxProp != null)
            {
                Vector3 nbCenter = newsboxProp.WorldBounds.GetCenter();
                _camera.Size = 7.8f;
                _focus = new Vector3(nbCenter.X, 0f, nbCenter.Z);
                UpdateCamera();
                await Frames(4);
                await Capture(Path.ChangeExtension(_capture, "v5-07c-wrecked-car-newsbox.png"));
            }
            var carProp = _klamathInspectorPicks.FirstOrDefault(p =>
                _klamathLabels.TryGetValue(p.Obj.Source.Key, out string? lbl) && (lbl == "Wrecked Car" || lbl == "Burned Car Wreck"));
            if (carProp != null && _navigation != null)
            {
                Vector3 carCenter = carProp.WorldBounds.GetCenter();
                int? carCenterHex = FalloutGrid.HexAt(new GroundPoint(carCenter.X + _layout!.Origin.X, carCenter.Z + _layout.Origin.Z));
                Assert(carCenterHex.HasValue && !_navigation.Walkable(carCenterHex.Value),
                    $"Wrecked car center hex {carCenterHex} remained walkable.");
            }

            _yaw = savedYaw + Mathf.Pi; // Rotate 180 deg to inspect Buckner's North (back) & East exterior facades!
            _camera.Size = 14.5f;
            _focus = new Vector3(-2.5f, 0f, -15.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-07b-buckner-back-east-redbrick.png"));
            _yaw = savedYaw;

            // V5-08 (#3, #9, #20): Blades Razors Billboard ID 310 centered cleanly between doors + Armchair 594 with ZERO black floor + Metal Table 656!
            _walkerNode.Position = TilePos(21526);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 10.5f;
            _focus = new Vector3(-48.5f, 0f, -3.5f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-08a-blades-sign310-metaltable656.png"));

            _camera.Size = 7.6f;
            _focus = new Vector3(-45.2f, 0f, -20.2f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-08b-blades-armchair594-wood-eroded.png"));

            // V5-09 (#7, #8, #10, #15): Golden Gecko Alembic Still ID 174 flush to wall (180 deg unobstructed interior view!) + Broken Dresser 304 + Snapped Pipe trash4 (t=17909) + Shelves ID 20 (t=17299)!
            _hud.Filters["roof"] = false;
            ApplyFilters();
            _yaw = savedYaw + Mathf.Pi;
            _camera.Size = 8.8f;
            _focus = new Vector3(-37.2f, 0f, -31.8f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-09a-gecko-still174-wall.png"));
            _yaw = savedYaw;
            _hud.Filters["roof"] = true;
            ApplyFilters();

            _walkerNode.Position = TilePos(17699);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 11.0f;
            _focus = new Vector3(-24.8f, 0f, -37.2f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-09b-dresr304-snappedpipe-wshelv20.png"));

            // V5-11: Verify all 4 ruined wall exterior/interior face orientations (hexes 29321, 31298, 22962, 13839)!
            _walkerNode.Position = savedWalkerPos;
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(2);
            _camera.Size = 6.8f;
            _focus = new Vector3(-40.3f, 0f, 21.2f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-11a-ruin-29321.png"));

            _yaw = savedYaw + Mathf.Pi;
            _camera.Size = 8.4f;
            _focus = new Vector3(-19.9f, 0f, 32.0f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-11b-ruin-31298.png"));

            _camera.Size = 7.4f;
            _focus = new Vector3(-74.6f, 0f, -11.0f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-11c-ruin-22962.png"));

            _camera.Size = 10.6f;
            _focus = new Vector3(31.2f, 0f, -57.2f);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "v5-11d-ruin-13839.png"));
            _yaw = savedYaw;

            // V5-10 (Inspector Mode Walk-Mode Hover Hex + Yellow Gizmo): Verify real screen-raycast hover displays live hex in Inspector HUD & on red hex cursor!
            _hud.SetInspectionVisible(true);
            _hud.Filters["roof"] = false;
            ApplyFilters();
            Assert(_klamathRoofs.All(r => !r.Node.Visible), "Inspector 'Tetos' filter did not hide all Klamath roofs.");
            if (!_walkMode) ToggleWalkMode();
            _camera.Size = 9.5f;
            _focus = new Vector3(0.5f, 0f, -9.5f);
            UpdateCamera();
            await Frames(3);
            bool savedCheckingNav = _checkingNavigation;
            _checkingNavigation = true;
            try
            {
                Vector2 hoverScreen = _camera.UnprojectPosition(TilePos(23672));
                RouteHoverAtScreen(hoverScreen);
                Assert(_hud.HoverHexText == "Hex: 23672" && _hoverCost != null && _hoverCost.Visible && _hoverCost.Text == "23672",
                    $"Inspector walk-mode hover hex did not display live hex 23672 (hud='{_hud.HoverHexText}', cursor='{_hoverCost?.Text}').");
                await Frames(3);
                await Capture(Path.ChangeExtension(_capture, "v5-10-inspector-walk-hover-hex.png"));
            }
            finally
            {
                _checkingNavigation = savedCheckingNav;
            }
            if (_walkMode) ToggleWalkMode();

            _camera.Size = 9.0f;
            _focus = new Vector3(-0.87f, 0f, -32.50f);
            UpdateCamera();
            await Frames(3);
            PreviewObject? poolObj = _layout!.Objects.FirstOrDefault(o => o.Source.Header.Tile == 18476 && o.Kind == PreviewKind.Scenery);
            if (poolObj != null)
            {
                SelectObject(poolObj);
                Assert(_highlight != null && _highlight.Visible && _highlight.Layers == 1 && _arrow != null && _arrow.Visible && _arrow.Layers == 1,
                    "Inspector Mode yellow directional circle & facing arrow must be visible when selecting an object.");
                await Frames(3);
                await Capture(Path.ChangeExtension(_capture, "v4-08-inspector-yellow-gizmo.png"));
            }
            _hud.Filters["roof"] = true;
            _hud.SetInspectionVisible(false);
            ApplyFilters();
            Assert(_highlight is not { Visible: true } && _arrow is not { Visible: true },
                "Exiting Inspector Mode must immediately hide the yellow directional gizmo.");

            // --- Polish Pass Verification Close-Ups (Items 3, 4, 5, 6, 7 vs GECKO RPU!) ---
            // Assert ripsign2 (17080), Cat's Paw Magazine (13709), Sledgehammer (14088), and njunk4 (19296) all resolved & registered!
            PreviewObject ripperObj = _layout!.Objects.Single(o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 17080 && o.Source.Header.Pid == 0x02000383);
            PreviewObject catspawObj = _layout.Objects.Single(o => o.Kind == PreviewKind.Item && o.Source.Header.Tile == 13709 && o.Source.Header.Pid == 0x000000E1);
            PreviewObject sledgeObj = _layout.Objects.Single(o => o.Kind == PreviewKind.Item && o.Source.Header.Tile == 14088 && o.Source.Header.Pid == 0x00000006);
            PreviewObject njunk4Obj = _layout.Objects.Single(o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 19296 && o.Source.Header.Pid == 0x02000112);
            Assert(_klamathInspectorPose.ContainsKey(ripperObj.Source.Key), "Missing 3D placement for ripsign2.frm @ 17080.");
            Assert(_klamathInspectorPose.ContainsKey(catspawObj.Source.Key), "Missing 3D placement for Cat's Paw Magazine (book.frm) @ 13709.");
            Assert(_klamathInspectorPose.ContainsKey(sledgeObj.Source.Key), "Missing 3D placement for Sledgehammer (sledge.frm) @ 14088.");
            Assert(_klamathInspectorPose.ContainsKey(njunk4Obj.Source.Key), "Missing 3D placement for njunk4 FO4 WoodPlankPile @ 19296.");
            Assert(_bodies[catspawObj.Source.Key].Visible && _bodies[sledgeObj.Source.Key].Visible,
                $"Pickup item body hidden: catspaw={_bodies[catspawObj.Source.Key].Visible}, sledge={_bodies[sledgeObj.Source.Key].Visible}");
            GD.Print($"POLISH_BOUNDS: ripper={_klamathInspectorPose[ripperObj.Source.Key].WorldBounds} catspaw={_klamathInspectorPose[catspawObj.Source.Key].WorldBounds} sledge={_klamathInspectorPose[sledgeObj.Source.Key].WorldBounds} njunk4={_klamathInspectorPose[njunk4Obj.Source.Key].WorldBounds}");

            // P1: Blades Razors sign lowered cleanly below wall cap (hex 24530)
            _walkerNode.Position = savedWalkerPos;
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(2);
            _camera.Size = 9.0f;
            _focus = TilePos(24530);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "polish-01-blades-sign.png"));

            // P2: Bathhouse sign lowered (19078) + Bathhouse North lobby posters full-sized including ripsign2 "RIPPER!" (17078/17080/17082/17068)!
            _hud.Filters["roof"] = false;
            ApplyFilters();
            _camera.Size = 12.5f;
            _focus = TilePos(18077);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "polish-02-bathhouse-sign-posters-ripper.png"));
            Vector2 ripPt = _camera.UnprojectPosition(_klamathInspectorPose[ripperObj.Source.Key].WorldBounds.GetCenter());
            Assert(InspectorObjectAtScreen(ripPt)?.Source.Key == ripperObj.Source.Key && InteractionObjectAtScreen(ripPt)?.Source.Key == ripperObj.Source.Key,
                $"Rule 13 3D pick failed for ripsign2 @ 17080: insp={InspectorObjectAtScreen(ripPt)?.Source.Key ?? "null"}, game={InteractionObjectAtScreen(ripPt)?.Source.Key ?? "null"}.");

            // P3: Vic's Traders sign lowered (17458)
            _hud.Filters["roof"] = true;
            ApplyFilters();
            _camera.Size = 9.5f;
            _focus = TilePos(17458);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "polish-03-vics-sign.png"));

            // P4: Cat's Paw Magazine (FO4 MagazineGecko_Open @ 13709 inside outhouse right in front of toilet — player stands 0.8m SW at 13710 so cutout opens wall cleanly!)
            _hud.Filters["roof"] = false;
            ApplyFilters();
            _walkerNode.Position = TilePos(13710);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(3);
            _camera.Size = 4.2f;
            _focus = _klamathInspectorPose[catspawObj.Source.Key].WorldBounds.GetCenter();
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "polish-04-catspaw-magazine.png"));
            Vector2 magPt = _camera.UnprojectPosition(_klamathInspectorPose[catspawObj.Source.Key].WorldBounds.GetCenter());
            Assert(InspectorObjectAtScreen(magPt)?.Source.Key == catspawObj.Source.Key && InteractionObjectAtScreen(magPt)?.Source.Key == catspawObj.Source.Key,
                $"Rule 13 3D pick failed for Cat's Paw Magazine @ 13709: insp={InspectorObjectAtScreen(magPt)?.Source.Key ?? "null"}, game={InteractionObjectAtScreen(magPt)?.Source.Key ?? "null"}.");

            // P5: Sledgehammer (FO4 Sledgehammer @ 14088 on slaughterhouse floor beside Butcher Table — player stands clear!)
            _walkerNode.Position = savedWalkerPos;
            _occlusionDirty = true;
            UpdateWallOcclusion();
            await Frames(2);
            _camera.Size = 4.6f;
            _focus = _klamathInspectorPose[sledgeObj.Source.Key].WorldBounds.GetCenter();
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "polish-05-sledgehammer.png"));
            Vector2 sledgePt = _camera.UnprojectPosition(_klamathInspectorPose[sledgeObj.Source.Key].WorldBounds.GetCenter());
            Assert(InspectorObjectAtScreen(sledgePt)?.Source.Key == sledgeObj.Source.Key && InteractionObjectAtScreen(sledgePt)?.Source.Key == sledgeObj.Source.Key,
                $"Rule 13 3D pick failed for Sledgehammer @ 14088: insp={InspectorObjectAtScreen(sledgePt)?.Source.Key ?? "null"}, game={InteractionObjectAtScreen(sledgePt)?.Source.Key ?? "null"}.");

            // P6: njunk4 FO4 ScrapMetalPile at 19296 (exterior), plus 21121 & 22560 (with roofs off so interior/ruin overhang is unobstructed!)
            _hud.Filters["roof"] = true;
            ApplyFilters();
            _camera.Size = 8.4f;
            _focus = TilePos(19296);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "polish-06-wanted-njunk4.png"));
            Vector2 nj4Pt = _camera.UnprojectPosition(_klamathInspectorPose[njunk4Obj.Source.Key].WorldBounds.GetCenter());
            Assert(InspectorObjectAtScreen(nj4Pt)?.Source.Key == njunk4Obj.Source.Key && InteractionObjectAtScreen(nj4Pt)?.Source.Key == njunk4Obj.Source.Key,
                $"Rule 13 3D pick failed for njunk4 @ 19296: insp={InspectorObjectAtScreen(nj4Pt)?.Source.Key ?? "null"}, game={InteractionObjectAtScreen(nj4Pt)?.Source.Key ?? "null"}.");

            _hud.Filters["roof"] = false;
            ApplyFilters();
            _camera.Size = 7.6f;
            _focus = TilePos(21121);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "polish-06b-njunk4-21121.png"));

            _camera.Size = 7.6f;
            _focus = TilePos(22560);
            UpdateCamera();
            await Frames(4);
            await Capture(Path.ChangeExtension(_capture, "polish-06c-njunk4-22560.png"));
            _hud.Filters["roof"] = true;
            ApplyFilters();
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
