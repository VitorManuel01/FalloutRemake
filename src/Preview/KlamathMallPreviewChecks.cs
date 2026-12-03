using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    /// <summary>
    /// End-to-end visual &amp; functional verification harness for Klamath Trapper Town / Mall (maps/klamall.map, Map 10).
    /// Verifies 5-layer urban terrain, warehouse &amp; strip-mall roofs + skylight monitors, continuous walls + chain-link fences,
    /// zero missing GLBs, zero unmapped non-block props, per-building roof reveal, [O] floor toggle, Rule 13 Layer 4 3D picking
    /// on all hero interactive objects, and captures all 8 GECKO-aligned zones (exterior + revealed interiors).
    /// </summary>
    private async Task CheckKlamathMallScene()
    {
        async Task Frames(int count = 4)
        {
            for (int i = 0; i < count; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        Assert(_campaign?.CurrentMap == PrologueWorldMap.Mall,
            $"Klamath Mall check must start in Klamath Trapper Town / Mall (Map 10), got {_campaign?.CurrentMap}.");
        Assert(ArchitectureActive, "Klamath Mall check requires ArchitectureActive (3D kit).");
        Assert(_klamathTerrainPlan != null && _klamathTerrainPlan.TileCount >= 3000 && _klamathTerrainPlan.RoofClusters.Length >= 5,
            $"Klamath Mall terrain plan incomplete: tiles={_klamathTerrainPlan?.TileCount}, roofs={_klamathTerrainPlan?.RoofClusters.Length}.");
        Assert(_klamathWallPlan != null && _klamathWallPlan.Runs.Length >= 40 && _klamathWallPlan.Corners.Length >= 15
            && _klamathWallPlan.Pieces.Length >= 50 && _klamathDoors.Count >= 10 && _klamathPropCount >= 300 && _klamathSignCount >= 4,
            $"Klamath Mall 3D assembly incomplete: runs={_klamathWallPlan?.Runs.Length}, corners={_klamathWallPlan?.Corners.Length}, pieces={_klamathWallPlan?.Pieces.Length}, doors={_klamathDoors.Count}, props={_klamathPropCount}, signs={_klamathSignCount}.");
        Assert(_klamathMissingCount == 0, $"Klamath Mall had {_klamathMissingCount} missing 3D GLB assets.");

        // Audit any unmapped non-block scenery/item FRMs so nothing silently falls back to boxes!
        var unmappedFrms = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PreviewObject obj in _layout!.Objects)
        {
            if (obj.Hidden || obj.Kind is not (PreviewKind.Scenery or PreviewKind.Item)) continue;
            string lst = obj.Kind == PreviewKind.Item ? "art/items/items.lst" : "art/scenery/scenery.lst";
            string art = ArtName(lst, obj.Source.Header.Fid & 0xFFF);
            if (string.IsNullOrEmpty(art)) continue;
            string clean = art.EndsWith(".frm", StringComparison.OrdinalIgnoreCase) ? art[..^4] : art;
            if (clean.Equals("block", StringComparison.OrdinalIgnoreCase)) continue;
            if (_klamathDoors.ContainsKey(obj.Source.Key)) continue;
            if (KlamathSceneryCatalog.TryResolveProp(art, obj.Source.Header.Tile) == null)
                unmappedFrms.Add($"{obj.Kind}:{clean}");
        }
        Assert(unmappedFrms.Count == 0, $"Klamath Mall still has {unmappedFrms.Count} unmapped non-block FRMs: {string.Join(", ", unmappedFrms)}");
        GD.Print("KLAMATH_MALL_UNMAPPED (0): all non-block Mall scenery & item FRMs resolved.");

        // Verify NW dead peasant (10894, FID 0x013F0028) is properly recognized as a corpse & posed flat (NEVER standing!)
        PreviewObject deadPeasant = _layout!.Objects.Single(o => o.Kind == PreviewKind.Critter
            && o.Source.Header.Tile == 10894 && o.Source.Header.Pid == 0x01000043);
        Assert(FriendlyIsCorpse(deadPeasant), "NW Strong Peasant (10894, FID 0x013F0028) must be recognized as a corpse.");
        Assert(_creatureModels.TryGetValue(deadPeasant.Source.Key, out ActorRig? corpseRig) && corpseRig.CorpseApplied,
            "NW dead Strong Peasant (10894) 3D rig must be posed flat in corpse state (not standing).");

        // 1. Toggle [O] Original Floor & restore cleanly
        SetOriginalFloor(true);
        await Frames(2);
        Assert(!_klamathTerrain!.Visible && _originalFloor != null && _originalFloor.Visible,
            "[O] did not hide Klamath Mall PBR terrain.");
        SetOriginalFloor(false);
        await Frames(3);
        Assert(_klamathTerrain.Visible && !_floor!.Visible,
            "Disabling [O] did not restore Klamath Mall PBR terrain.");

        Vector3 TilePos(int hex) => Point(FalloutGrid.HexCenter(hex) - _layout!.Origin, 0f);
        Vector3 savedWalkerPos = _walkerNode!.Position;

        void MoveWalker(int hex)
        {
            _walkerNode!.Position = TilePos(hex);
            _occlusionDirty = true;
            UpdateWallOcclusion();
        }

        // 2. Verify warehouse & garage roof cluster hide when player stands inside West Warehouse (17943) and North Garage (14272)
        int visibleBefore = _klamathRoofs.Count(r => r.Node.Visible);
        Assert(visibleBefore == _klamathRoofs.Count, $"Expected all {_klamathRoofs.Count} roofs visible outside, got {visibleBefore}.");

        MoveWalker(17943); // Inside West Warehouse
        await Frames(3);
        int visibleInWare = _klamathRoofs.Count(r => r.Node.Visible);
        Assert(visibleInWare == _klamathRoofs.Count - 1,
            $"Expected exactly West Warehouse roof hidden when standing at 17943 (got {visibleInWare}/{_klamathRoofs.Count} visible).");

        MoveWalker(14272); // Inside North Garage
        await Frames(3);
        int visibleInGarage = _klamathRoofs.Count(r => r.Node.Visible);
        Assert(visibleInGarage == _klamathRoofs.Count - 1,
            $"Expected exactly North Garage roof hidden when standing at 14272 (got {visibleInGarage}/{_klamathRoofs.Count} visible).");

        _walkerNode.Position = savedWalkerPos;
        _occlusionDirty = true;
        UpdateWallOcclusion();
        await Frames(3);
        Assert(_klamathRoofs.Count(r => r.Node.Visible) == _klamathRoofs.Count,
            "Mall roofs did not restore when returning player outside.");

        // 2b. Automated full-map ground-seating audit: flag ANY non-wall-mounted floor prop floating > 4.5cm above its floor!
        var woodSqAudit = new HashSet<int>();
        if (_klamathTerrainPlan?.WoodFloorTiles != null)
            foreach (KlamathWoodFloorTile wt in _klamathTerrainPlan.WoodFloorTiles) woodSqAudit.Add(wt.Square);
        int floatingCount = 0;
        var floatingSamples = new List<string>();
        foreach (KlamathInspectorProp rec in _klamathInspectorPicks)
        {
            if (rec.Obj.Kind is not (PreviewKind.Scenery or PreviewKind.Item)) continue;
            string lst = rec.Obj.Kind == PreviewKind.Item ? "art/items/items.lst" : "art/scenery/scenery.lst";
            string art = ArtName(lst, rec.Obj.Source.Header.Fid & 0xFFF);
            string stem = art.EndsWith(".frm", StringComparison.OrdinalIgnoreCase) ? art[..^4].ToLowerInvariant() : art.ToLowerInvariant();
            if (stem is "traphol" or "hole2" or "arbones" or "tbltop03" or "tbltop11" or "book" or "sledge" or "beer" or "elvis" or "pelt1itm" or "pelt2itm") continue;
            KlamathPropSpec? sp = KlamathSceneryCatalog.TryResolveProp(art, rec.Obj.Source.Header.Tile);
            if (sp == null || sp.WallMounted || sp.HeightOffset > 0.01f || sp.Category == KlamathPropCategory.Signage) continue;
            var gp = new GroundPoint(rec.WorldBounds.GetCenter().X, rec.WorldBounds.GetCenter().Z);
            int? sq = FalloutGrid.SquareAt(new GroundPoint(gp.X + _klamathTerrainPlan!.Origin.X, gp.Z + _klamathTerrainPlan.Origin.Z));
            float expectedY = sq.HasValue && woodSqAudit.Contains(sq.Value)
                ? MathF.Max(0.0055f, _klamathTerrainPlan.SampleTerrainHeight(gp) + 0.0055f)
                : _klamathTerrainPlan.SampleSurfaceHeight(gp);
            float lift = rec.WorldBounds.Position.Y - expectedY;
            if (lift > 0.045f)
            {
                floatingCount++;
                if (floatingSamples.Count < 12)
                    floatingSamples.Add($"id={rec.Obj.Source.Header.Id} hex={rec.Obj.Source.Header.Tile} {stem} lift=+{lift:F3}m (minY={rec.WorldBounds.Position.Y:F3} floorY={expectedY:F3})");
            }
        }
        GD.Print($"KLAMATH_MALL_GROUND_AUDIT: floating={floatingCount} {(floatingSamples.Count > 0 ? string.Join("; ", floatingSamples) : "(all floor props seated flush)")}");
        Assert(floatingCount == 0, $"Klamath Mall has {floatingCount} floating floor props: {string.Join("; ", floatingSamples)}");

        // 2c. Verify restored Art-Deco doorway near hex 22732, OPEN breach at 22132, 15916 internal cross (no interior brass pillar),
        // 15710 ruin welded to perpendicular wall 15910, and EVERY WarehouseWindow strictly clamped inside its wall run!
        GroundPoint door22732Pos = FalloutGrid.HexCenter(22732) - _layout!.Origin;
        bool hasDoor22732 = _klamathWallPlan!.Runs.Any(r => r.Openings.Any(o =>
        {
            if (o.Kind is not (KlamathOpeningKind.Door or KlamathOpeningKind.ArtDecoDoor)) return false;
            GroundPoint op = r.PointAt(o.CenterAlong);
            double dx = op.X - door22732Pos.X, dz = op.Z - door22732Pos.Z;
            return dx * dx + dz * dz <= 1.35 * 1.35;
        }));
        Assert(hasDoor22732, "Expected restored Art-Deco doorway opening near hex 22732 (nec168+nec169 beside ruin nec132).");

        GroundPoint hex22132Pos = FalloutGrid.HexCenter(22132) - _layout!.Origin;
        bool blocked22132 = _klamathWallPlan.Runs.Any(r => r.Axis == WallAxis.Z
            && Math.Abs(r.Perp - hex22132Pos.X) < 0.70 && hex22132Pos.Z >= r.From - 0.08 && hex22132Pos.Z <= r.To + 0.08);
        Assert(!blocked22132, "Hex 22132 must remain an OPEN walkable breach (not covered by an intact wall run).");

        GroundPoint hex15916Pos = FalloutGrid.HexCenter(15916) - _layout!.Origin;
        bool hasCross15916Z = _klamathWallPlan.Runs.Any(r => r.Axis == WallAxis.Z
            && Math.Abs(r.Perp - hex15916Pos.X) < 0.70 && hex15916Pos.Z >= r.From - 0.10 && hex15916Pos.Z <= r.To + 0.10);
        Assert(hasCross15916Z, "Hex 15916 (nec124) must form a complete interior Axis-Z cross wall.");
        bool hasBadBrass15916 = _klamathWallPlan.Corners.Any(c => c.IsExteriorArtDecoCorner
            && Math.Abs(c.Center.X - hex15916Pos.X) < 0.95 && Math.Abs(c.Center.Z - hex15916Pos.Z) < 0.95);
        Assert(!hasBadBrass15916, "Hex 15916 interior cross must NOT spawn an exterior Art-Deco brass corner pillar.");

        GroundPoint hex15710Pos = FalloutGrid.HexCenter(15710) - _layout!.Origin;
        bool welded15710 = _klamathWallPlan.Ruins.Any(r => r.Axis == WallAxis.Z
            && Math.Abs(r.Perp - hex15710Pos.X) < 0.85 && hex15710Pos.Z >= r.From - 0.65 && hex15710Pos.Z <= r.To + 0.65
            && r.ConnectsAtTo);
        Assert(welded15710, "Hex 15710 broken ruin (nec140) must weld onto perpendicular intact wall 15910 (ConnectsAtTo == true).");

        foreach (KlamathWallRun wr in _klamathWallPlan.Runs)
        {
            foreach (KlamathWallOpening op in wr.Openings)
            {
                if (op.Kind != KlamathOpeningKind.WarehouseWindow) continue;
                Assert(op.CenterAlong - op.Width * 0.5 >= wr.From + 0.08 && op.CenterAlong + op.Width * 0.5 <= wr.To - 0.08,
                    $"WarehouseWindow at {op.CenterAlong:F2} protrudes past wall run [{wr.From:F2}..{wr.To:F2}].");
            }
        }

        // 3. Rule 13 automated 3D picking verification on hero Mall objects (Inspector + Normal Gameplay mode!)
        async Task AssertPick3D(string label, Func<PreviewObject, bool> match, int? walkerHex = null, float zoom = 11.5f, Vector3? targetPoint = null, Vector3? targetOffset = null)
        {
            if (walkerHex.HasValue)
            {
                MoveWalker(walkerHex.Value);
                await Frames(2);
            }
            PreviewObject target = _layout!.Objects.First(match);
            Assert(_klamathInspectorPose.TryGetValue(target.Source.Key, out KlamathInspectorProp? prop),
                $"Missing Layer 4 3D picking registration for {label} ({target.Source.Key}).");
            Vector3 center3D = (targetPoint ?? prop!.WorldBounds.GetCenter()) + (targetOffset ?? Vector3.Zero);
            _yaw = DefaultIsometricYaw;
            _camera.Size = zoom;
            _focus = new Vector3(center3D.X, 0f, center3D.Z);
            UpdateCamera();
            await Frames(2);
            Vector2 screenPt = _camera.UnprojectPosition(center3D);
            PreviewObject? inspHit = InspectorObjectAtScreen(screenPt);
            PreviewObject? gameHit = InteractionObjectAtScreen(screenPt);
            Assert(inspHit?.Source.Key == target.Source.Key,
                $"3D Inspector pick failed for {label}: expected {target.Source.Key} (tile={target.Source.Header.Tile}), got {inspHit?.Source.Key ?? "null"} (kind={inspHit?.Kind}, tile={inspHit?.Source.Header.Tile}, pid=0x{inspHit?.Source.Header.Pid ?? 0:X8}).");
            Assert(gameHit?.Source.Key == target.Source.Key,
                $"3D Gameplay pick failed for {label}: expected {target.Source.Key} (tile={target.Source.Header.Tile}), got {gameHit?.Source.Key ?? "null"} (kind={gameHit?.Kind}, tile={gameHit?.Source.Header.Tile}, pid=0x{gameHit?.Source.Header.Pid ?? 0:X8}).");
        }

        await AssertPick3D("Highwayman (carspec2 @ 24677)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 24677 && o.Source.Header.Pid == 0x020003F2, zoom: 14.0f);
        await AssertPick3D("Nuka-Cola Machine (cola @ 16072)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 16072 && o.Source.Header.Pid == 0x020000C2);
        await AssertPick3D("Nuka-Cola Bottle (beer @ 17073)", o => o.Kind == PreviewKind.Item && o.Source.Header.Tile == 17073 && o.Source.Header.Pid == 0x0000006A, zoom: 8.5f);
        await AssertPick3D("Trapper Town Sign (klasign1 @ 27884)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 27884 && o.Source.Header.Pid == 0x020004A9);
        await AssertPick3D("GUNS Sign (sign04 @ 15890)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 15890 && o.Source.Header.Pid == 0x02000365);
        await AssertPick3D("Crimson Caravan Sign (sign08 @ 19738)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 19738 && o.Source.Header.Pid == 0x02000369);
        await AssertPick3D("NW Manhole (traphol @ 10690)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 10690 && o.Source.Header.Pid == 0x020000C5,
            walkerHex: 10891, zoom: 10.5f, targetPoint: TilePos(10690) + new Vector3(0.0f, 0.05f, -0.54f));
        await AssertPick3D("Roadster (car4 @ 28515)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 28515 && o.Source.Header.Pid == 0x020000E3, zoom: 13.0f);
        await AssertPick3D("Garage Floor Hatch (hole2 @ 13469)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 13469 && o.Source.Header.Pid == 0x02000248,
            walkerHex: 14272, zoom: 10.5f, targetPoint: TilePos(13469) + new Vector3(0.0f, 0.09f, -0.54f));
        await AssertPick3D("Warehouse Shelf (bigshlf4 @ 18142)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 18142 && o.Source.Header.Pid == 0x0200023C, walkerHex: 17943);
        await AssertPick3D("Bedroom Skeleton (arbones @ 17700)", o => o.Kind == PreviewKind.Item && o.Source.Header.Tile == 17700 && o.Source.Header.Pid == 0x000000FA, walkerHex: 17900, zoom: 9.5f);
        await AssertPick3D("Broken Pew (necpew3 ID 32 @ 20083)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 20083 && o.Source.Header.Id == 32, zoom: 10.0f);
        await AssertPick3D("Ruined Twin Mattress (njunk2 ID 370 @ 21684)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 21684 && o.Source.Header.Id == 370, zoom: 10.0f);
        await AssertPick3D("Ruined Mattress (njunk1 ID 632 @ 19936)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 19936 && o.Source.Header.Id == 632, zoom: 10.0f);
        await AssertPick3D("Destroyed Mattress (njunk7 ID 540 @ 21925)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 21925 && o.Source.Header.Id == 540, zoom: 10.0f);
        await AssertPick3D("Garden Rake (rake3 ID 314 @ 30302)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 30302 && o.Source.Header.Id == 314, zoom: 9.0f);
        await AssertPick3D("Metal Barrel (brl2000 ID 814 @ 12867)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 12867 && o.Source.Header.Id == 814, walkerHex: 14272, zoom: 10.0f);
        await AssertPick3D("Outhouse Toilet (toilet5 ID 498 @ 20135)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 20135 && o.Source.Header.Id == 498, zoom: 9.5f);
        await AssertPick3D("Woven Rug (rug2 ID 3413 @ 22319)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 22319 && o.Source.Header.Id == 3413, walkerHex: 22319, zoom: 9.5f);
        await AssertPick3D("NE Diner Fridge (fridge ID 950 @ 13449)", o => o.Kind == PreviewKind.Item && o.Source.Header.Tile == 13449 && o.Source.Header.Id == 950, walkerHex: 13846, zoom: 9.5f);
        await AssertPick3D("SW Shack Bathtub (tub1 ID 684 @ 20950)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 20950 && o.Source.Header.Id == 684, zoom: 9.5f);
        await AssertPick3D("SW Shack Footlocker (footlkr2 ID 65 @ 20946)", o => o.Kind == PreviewKind.Item && o.Source.Header.Tile == 20946 && o.Source.Header.Id == 65, walkerHex: 20946, zoom: 9.0f);
        await AssertPick3D("Blades Wood Boards (njunk4 ID 260 @ 24493)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 24493 && o.Source.Header.Id == 260, zoom: 9.5f);
        await AssertPick3D("Hallway Wood Boards (njunk4 ID 626 @ 21329)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 21329 && o.Source.Header.Id == 626, walkerHex: 21329, zoom: 9.5f);
        await AssertPick3D("SW Shack Stove (sstove3 ID 452 @ 24138)", o => o.Kind == PreviewKind.Scenery && o.Source.Header.Tile == 24138 && o.Source.Header.Id == 452, walkerHex: 23142, zoom: 9.5f);

        // Restore walker outside for clean exterior captures
        _walkerNode.Position = savedWalkerPos;
        _occlusionDirty = true;
        UpdateWallOcclusion();
        await Frames(3);

        // 4. Capture all 8 GECKO-aligned zones (exterior + revealed interiors)
        if (_capture != null)
        {
            SetNavigationGrid(false);
            _hud.SetInspectionVisible(false);
            if (_hud.Modular != null) _hud.Modular.Visible = false;
            _yaw = DefaultIsometricYaw;

            async Task Snap(string suffix, int centerHex, float size, int? insideHex = null)
            {
                if (insideHex.HasValue) MoveWalker(insideHex.Value);
                else
                {
                    _walkerNode!.Position = savedWalkerPos;
                    _occlusionDirty = true;
                    UpdateWallOcclusion();
                }
                await Frames(2);
                _camera.Size = size;
                _focus = TilePos(centerHex);
                UpdateCamera();
                await Frames(2);
                string path = string.IsNullOrEmpty(suffix) ? _capture : Path.ChangeExtension(_capture, suffix);
                await Capture(path);
            }

            // Main overview (full Trapper Town / Mall roofs + layout)
            await Snap("", 20105, 36.0f);

            // Z1: West Warehouse + SW Corrugated Shack (exterior + both revealed interiors)
            await Snap("z1-west-ware-shack.png", 19546, 22.0f);
            await Snap("z1-west-ware-interior.png", 17943, 15.5f, insideHex: 17943);
            await Snap("z1-shack-interior.png", 23142, 15.5f, insideHex: 23142);

            // Z2: South Parking Lot (car1, car2b, car4, truck2) + Trapper Camp + Blades Sign
            await Snap("z2-south-parking-cars.png", 27310, 21.5f);

            // Z3: East Highwayman (carspec2) + Chain-Link Fence + Trapper Town Sign + Stop/Arrow + SE Garden
            await Snap("z3-east-highwayman-gate.png", 26282, 21.5f);

            // Z4: Central Strip Mall + GUNS Shop (exterior + Gun Shop interior + Strip Mall bedroom/office interior)
            await Snap("z4-central-mall-guns.png", 18304, 23.0f);
            await Snap("z4-gunshop-interior.png", 14286, 15.0f, insideHex: 14286);
            await Snap("z4-strip-interior.png", 19105, 19.5f, insideHex: 18505);

            // Z5: North Garage + Nuka-Cola Machine + Beer + Car5 (exterior + interior w/ hole2 hatch)
            await Snap("z5-north-garage-nuka.png", 14274, 19.5f);
            await Snap("z5-north-garage-interior.png", 14272, 15.0f, insideHex: 14272);

            // Z6/Z8: NW Manhole (traphol) + Dead Peasant w/ Blood Pool + Chain-Link Fence (exterior + revealed NW room interior!)
            await Snap("z6-nw-manhole-corpse.png", 10894, 14.5f);
            await Snap("z6-nw-manhole-interior.png", 10891, 14.0f, insideHex: 10891);

            // Z7: NE Buildings + Street (newsp3/4/5, arrow1/3, firehy, mailbx + NE room interior w/ fridge)
            await Snap("z7-ne-buildings.png", 15654, 21.0f);
            await Snap("z7-ne-interior.png", 13846, 14.5f, insideHex: 13846);

            // Targeted Close-Up Verification Captures (for every user-reported audit item!)
            async Task SnapYaw(string suffix, int centerHex, float size, float yawRad, int? insideHex = null, float focusY = 0f)
            {
                if (insideHex.HasValue) MoveWalker(insideHex.Value);
                else
                {
                    _walkerNode!.Position = savedWalkerPos;
                    _occlusionDirty = true;
                    UpdateWallOcclusion();
                }
                await Frames(2);
                _yaw = yawRad;
                _camera.Size = size;
                _focus = TilePos(centerHex) + new Vector3(0f, focusY, 0f);
                UpdateCamera();
                await Frames(2);
                await Capture(Path.ChangeExtension(_capture, suffix));
            }

            await SnapYaw("fix-window-19546-ext.png", 19546, 5.2f, DefaultIsometricYaw, focusY: 1.55f);
            await SnapYaw("fix-window-19546-int.png", 19546, 5.2f, DefaultIsometricYaw + Mathf.Pi, insideHex: 17943, focusY: 1.55f);
            await SnapYaw("fix-manhole-10690.png", 10690, 5.8f, DefaultIsometricYaw, insideHex: 10891);
            await SnapYaw("fix-hole2-13469.png", 13469, 8.2f, DefaultIsometricYaw, insideHex: 14272);
            await SnapYaw("fix-doorway-22732.png", 22732, 9.5f, DefaultIsometricYaw);
            await SnapYaw("fix-obj32-370-376.png", 21085, 11.5f, DefaultIsometricYaw, insideHex: 21085);
            await SnapYaw("fix-obj540-21925.png", 21925, 9.5f, DefaultIsometricYaw, insideHex: 21925);
            await SnapYaw("fix-obj356-17316.png", 17316, 8.5f, DefaultIsometricYaw, insideHex: 17316);
            await SnapYaw("fix-obj356-23101.png", 23101, 9.0f, DefaultIsometricYaw, insideHex: 23101);
            await SnapYaw("fix-obj314-rake-30302.png", 30302, 7.2f, DefaultIsometricYaw);
            await SnapYaw("fix-barrels-12867.png", 13267, 8.2f, DefaultIsometricYaw, insideHex: 14272);
            await SnapYaw("fix-trash3-trees.png", 24138, 12.0f, DefaultIsometricYaw, insideHex: 23142);

            // Round-2 Targeted Close-Ups for ALL 11 user corrections + Rule 5 leaning props
            await SnapYaw("fix2-15916-cross-15710-ruin.png", 15913, 12.5f, DefaultIsometricYaw, insideHex: 16514);
            await SnapYaw("fix2-22132-breach-626.png", 21931, 11.5f, DefaultIsometricYaw, insideHex: 21329);
            await SnapYaw("fix2-chairs-194-216-218-260.png", 26503, 14.5f, DefaultIsometricYaw);
            await SnapYaw("fix2-shack-65-684-498-632.png", 20542, 13.5f, DefaultIsometricYaw, insideHex: 20946);
            await SnapYaw("fix2-stove-452.png", 23740, 9.5f, DefaultIsometricYaw, insideHex: 23142);
            await SnapYaw("fix2-ware-gray-win-cola28.png", 15674, 12.5f, DefaultIsometricYaw);
            await SnapYaw("fix2-fridge-950.png", 13449, 8.5f, DefaultIsometricYaw + Mathf.Pi * 0.5f, insideHex: 13846);
            await SnapYaw("fix2-rug-3413.png", 22319, 8.5f, DefaultIsometricYaw, insideHex: 22319);
            await SnapYaw("fix2-skel-704.png", 17700, 6.8f, DefaultIsometricYaw, insideHex: 17900);
            await SnapYaw("fix2-crates-19726.png", 19727, 8.5f, DefaultIsometricYaw, insideHex: 19727);
            await SnapYaw("fix2-njunk-north-mid.png", 14514, 14.0f, DefaultIsometricYaw, insideHex: 14514);
            await SnapYaw("fix2-njunk-20901.png", 20901, 10.0f, DefaultIsometricYaw, insideHex: 20901);
            _yaw = DefaultIsometricYaw;
        }

        // Restore walker outside cleanly
        _walkerNode.Position = savedWalkerPos;
        _occlusionDirty = true;
        UpdateWallOcclusion();

        GD.Print($"KLAMATH_MALL_TEST_OK: terrain={_klamathTerrainPlan!.TileCount}, roofs={_klamathRoofs.Count}, walls={_klamathWallCount}, fences={_klamathWallPlan!.Pieces.Length}, doors={_klamathDoors.Count}, props={_klamathPropCount}, signs={_klamathSignCount}, missing=0.");
    }
}
