using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

/// <summary>Synthetic Pure .NET verification for Klamath Trapper Town / Mall (maps/klamall.map, Map 10).</summary>
internal static class KlamathMallTests
{
    public static void Run(Action<string, Action> check)
    {
        check("Klamath Mall map routing, wall classification & warehouse skylight roof clusters", () =>
        {
            Assert(KlamathSceneryCatalog.IsKlamathMallMap(10));
            Assert(!KlamathSceneryCatalog.IsKlamathMallMap(9));
            Assert(!KlamathSceneryCatalog.IsKlamathMallMap(14));
            Assert(KlamathSceneryCatalog.IsKlamathUrbanMap(9));
            Assert(KlamathSceneryCatalog.IsKlamathUrbanMap(10));
            Assert(!KlamathSceneryCatalog.IsKlamathUrbanMap(14));
            Assert(!KlamathSceneryCatalog.IsKlamathUrbanMap(48));

            // CRITICAL: chain-link security fence ("fence*") must classify BEFORE wooden Brahmin corral ("fen*")
            foreach (string art in new[] { "fence00.frm", "fence04.frm", "fence12.frm", "fence23.frm" })
                Assert(KlamathWallBuilder.ClassifyWallArt(art) == KlamathWallStyle.ChainlinkFence,
                    $"Expected ChainlinkFence for {art}, got {KlamathWallBuilder.ClassifyWallArt(art)}.");
            Assert(KlamathWallBuilder.ClassifyWallArt("fen01.frm") == KlamathWallStyle.CorralFence);

            // Warehouse metal walls & overhead doorway lintels
            foreach (string art in new[] { "ware001.frm", "ware005.frm", "ware015.frm" })
                Assert(KlamathWallBuilder.ClassifyWallArt(art) == KlamathWallStyle.WarehouseMetal,
                    $"Expected WarehouseMetal for {art}, got {KlamathWallBuilder.ClassifyWallArt(art)}.");
            foreach (string lintel in new[] { "ware016.frm", "ware018.frm", "ware020.frm", "inside3.frm" })
            {
                Assert(KlamathWallBuilder.IsOverheadLintelArt(lintel), $"Expected overhead lintel for {lintel}.");
                Assert(KlamathWallBuilder.ClassifyWallArt(lintel) == KlamathWallStyle.Ignore,
                    $"Overhead lintel {lintel} must classify as Ignore.");
            }

            // Warehouse roof classification & skylight square extraction
            Assert(KlamathTerrainBuilder.ClassifyRoofArt("wroof001.frm") == KlamathRoofStyle.WarehouseMetal);
            Assert(KlamathTerrainBuilder.ClassifyRoofArt("extra004.frm") == KlamathRoofStyle.WarehouseMetal);

            GroundPoint origin = FalloutGrid.HexCenter(25684);
            var tiles = new SquareTile[10000];
            Array.Fill(tiles, new SquareTile(1u << 16)); // RoofId 1 = grid000 (no roof)
            var floors = new List<PreviewFloor>();
            int skylightSq = 52 * 100 + 52;
            for (int gz = 50; gz <= 55; gz++)
            {
                for (int gx = 45; gx <= 50; gx++)
                {
                    int sq = gz * 100 + (99 - gx);
                    uint floorId = 10u; // road/concrete floor
                    uint roofId = sq == skylightSq ? 201u : 200u;
                    uint raw = floorId | (roofId << 16);
                    tiles[sq] = new SquareTile(raw);
                    floors.Add(new PreviewFloor(sq, raw, FalloutGrid.SquareCenter(sq) - origin));
                }
            }
            var layer = new MapLayer(0, tiles);
            KlamathTerrainPlan terrain = KlamathTerrainBuilder.Build(
                KlamathSceneryCatalog.MallMapId,
                layer,
                floors,
                origin,
                id => id switch { 10 => "cmt001.frm", 200 => "wroof001.frm", 201 => "extra004.frm", _ => "edg2003.frm" });
            Assert(terrain.RoofClusters.Length == 1, $"Expected 1 warehouse roof cluster, got {terrain.RoofClusters.Length}.");
            KlamathRoofCluster cluster = terrain.RoofClusters[0];
            Assert(cluster.Style == KlamathRoofStyle.WarehouseMetal, $"Expected WarehouseMetal roof style, got {cluster.Style}.");
            Assert(cluster.SkylightSquares != null && cluster.SkylightSquares.Contains(skylightSq),
                "Expected extra004 skylight square to be recorded on WarehouseMetal roof cluster.");
        });

        check("Klamath Mall catalog resolves all hero signage, vehicles, industrial doors, portals & props", () =>
        {
            Assert(KlamathSceneryCatalog.WallModuleAsset(KlamathWallStyle.ChainlinkFence, KlamathWallPieceKind.ChainlinkPanel, 0).EndsWith("Kla_Mall_Chainlink_Straight.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.WallModuleAsset(KlamathWallStyle.ChainlinkFence, KlamathWallPieceKind.ChainlinkDamaged, 0).EndsWith("Kla_Mall_Chainlink_Damaged.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.WallModuleAsset(KlamathWallStyle.ChainlinkFence, KlamathWallPieceKind.ChainlinkPost, 0).EndsWith("Kla_Mall_Chainlink_Post.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.OpeningModuleAsset(KlamathOpeningKind.WarehouseWindow, false)?.EndsWith("Kla_Mall_WarehouseWindow.glb", StringComparison.Ordinal) == true);
            Assert(KlamathSceneryCatalog.DoorAsset("wareh13.frm", false).EndsWith("Kla_Mall_GarageDoor.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.DoorAsset("wareh11.frm", false).EndsWith("Kla_Door_CommercialMetal.glb", StringComparison.Ordinal));

            (string Frm, KlamathPropCategory Category, string ExpectedEnd)[] expectedProps =
            {
                ("klasign1.frm", KlamathPropCategory.Signage, "Kla_Sign_TrapperTown.glb"),
                ("sign04.frm", KlamathPropCategory.Signage, "Kla_Sign_Guns.glb"),
                ("sign08.frm", KlamathPropCategory.Signage, "Kla_Sign_CrimsonCaravan.glb"),
                ("carspec2.frm", KlamathPropCategory.Vehicle, "Kla_Mall_Highwayman.glb"),
                ("car1.frm", KlamathPropCategory.Vehicle, "Kla_Mall_Car1_Sedan.glb"),
                ("car2b.frm", KlamathPropCategory.Vehicle, "Kla_Mall_Car2b_Fastback.glb"),
                ("car4.frm", KlamathPropCategory.Vehicle, "Kla_Mall_Car4_Roadster.glb"),
                ("truck2.frm", KlamathPropCategory.Vehicle, "Kla_Mall_Truck2_Tanker.glb"),
                ("cola.frm", KlamathPropCategory.Container, "Kla_Mall_NukaColaMachine.glb"),
                ("beer.frm", KlamathPropCategory.Clutter, "Kla_Mall_NukaColaBottle.glb"),
                ("bigshlf1.frm", KlamathPropCategory.Furniture, "Kla_Mall_MetalShelf02.glb"),
                ("bigshlf4.frm", KlamathPropCategory.Furniture, "Kla_Mall_MetalShelf01.glb"),
                ("traphol.frm", KlamathPropCategory.StreetFixture, "Kla_Mall_ManholeOpen.glb"),
                ("hole2.frm", KlamathPropCategory.StreetFixture, "Kla_Mall_FloorHatchLadder.glb"),
                ("necpew2.frm", KlamathPropCategory.Furniture, "Kla_Mall_ChurchPew.glb"),
                ("necpew3.frm", KlamathPropCategory.Furniture, "Kla_Mall_ChurchPewBroken.glb"),
                ("sstove3.frm", KlamathPropCategory.Furniture, "Kla_V13_Stove01.glb"),
                ("desk2.frm", KlamathPropCategory.Container, "Kla_Prop_HomeOfficeDesk.glb"),
                ("desk2_b.frm", KlamathPropCategory.Container, "Kla_Prop_HomeOfficeDesk.glb"),
                ("locker6.frm", KlamathPropCategory.Container, "Kla_Prop_Locker.glb"),
                ("walllkr2.frm", KlamathPropCategory.Container, "Kla_Mall_WallLocker.glb"),
                ("footlkr2.frm", KlamathPropCategory.Container, "Kla_Prop_Footlocker.glb"),
                ("tbltop03.frm", KlamathPropCategory.Container, "Kla_Prop_TabletopContainer.glb"),
                ("tire001.frm", KlamathPropCategory.Clutter, "Kla_Prop_TireStack3.glb"),
                ("tire002.frm", KlamathPropCategory.Clutter, "Kla_Prop_TireStack2.glb"),
                ("tirs000.frm", KlamathPropCategory.Clutter, "Kla_Prop_TireStack3.glb"),
                ("brl1000.frm", KlamathPropCategory.Clutter, "Kla_Prop_OilDrum01.glb"),
                ("brl2000.frm", KlamathPropCategory.Clutter, "Kla_Prop_OilDrum02.glb"),
                ("barrel5.frm", KlamathPropCategory.Clutter, "Kla_Mall_OilDrumStack3.glb"),
                ("barrel.frm", KlamathPropCategory.Clutter, "Kla_Prop_OilDrum01.glb"),
                ("rake3.frm", KlamathPropCategory.Clutter, "Kla_Mall_Rake.glb"),
                ("trash3.frm", KlamathPropCategory.Clutter, "Kla_Prop_FO4_NukaBottleEmpty.glb"),
                ("cab1.frm", KlamathPropCategory.Flora, "Kla_Mall_Cabbage.glb"),
                ("cab2.frm", KlamathPropCategory.Flora, "Kla_Mall_Cabbage.glb"),
                ("tum1000.frm", KlamathPropCategory.Flora, "ArroyoTumbleweed.glb"),
                ("maryj01.frm", KlamathPropCategory.Flora, "Kla_Canyon_GreenShrub_A.glb"),
                ("maryj02.frm", KlamathPropCategory.Flora, "Kla_Canyon_GreenShrub_B.glb"),
                ("tree7.frm", KlamathPropCategory.Flora, "Kla_Canyon_Tree_A.glb"),
                ("tree8.frm", KlamathPropCategory.Flora, "Kla_Canyon_Tree_B.glb"),
                ("tree9.frm", KlamathPropCategory.Flora, "Kla_Canyon_Tree_C.glb"),
                ("njunk1.frm", KlamathPropCategory.Clutter, "Kla_Mall_MattressLean_Wide.glb"),
                ("njunk2.frm", KlamathPropCategory.Clutter, "Kla_Mall_MattressLean_Twin.glb"),
                ("njunk3.frm", KlamathPropCategory.Clutter, "Kla_Prop_FO4_WoodPlankPile.glb"),
                ("njunk4.frm", KlamathPropCategory.Clutter, "Kla_Prop_FO4_WoodPlankPile.glb"),
                ("njunk7.frm", KlamathPropCategory.Clutter, "Kla_Mall_MattressLean_Destroyed.glb"),
                ("weed07.frm", KlamathPropCategory.Flora, "Kla_Canyon_DryScrubMound.glb"),
                ("weed09.frm", KlamathPropCategory.Clutter, "Kla_Canyon_PetrifiedWood.glb"),
                ("weed15.frm", KlamathPropCategory.Clutter, "Kla_Prop_MetalScrap_Med.glb"),
                ("mstr45.frm", KlamathPropCategory.Clutter, "Kla_BioGoo_MirelurkPile"),
                ("wareh05.frm", KlamathPropCategory.StreetFixture, "Kla_Mall_GarageDoor.glb"),
                ("wareh06.frm", KlamathPropCategory.StreetFixture, "Kla_Mall_GarageDoorDmg.glb"),
                ("wareh12.frm", KlamathPropCategory.StreetFixture, "Kla_Door_CommercialMetal.glb"),
                ("arrow1.frm", KlamathPropCategory.StreetFixture, "Kla_Classic_StreetSignPost.glb"),
                ("arrow2.frm", KlamathPropCategory.StreetFixture, "Kla_Classic_StreetSignPost.glb"),
                ("arrow3.frm", KlamathPropCategory.StreetFixture, "Kla_Classic_StreetSignPost.glb"),
                ("newsp3.frm", KlamathPropCategory.StreetFixture, "Kla_Prop_NewsDispenser.glb"),
                ("newsp4.frm", KlamathPropCategory.StreetFixture, "Kla_Prop_NewsDispenser.glb"),
                ("newsp5.frm", KlamathPropCategory.StreetFixture, "Kla_Prop_NewsDispenser.glb"),
                ("drock2.frm", KlamathPropCategory.Clutter, "Kla_Prop_CobbleRubble.glb"),
                ("drock8.frm", KlamathPropCategory.Clutter, "Kla_Prop_CobbleRubble.glb"),
            };

            for (int i = 0; i < expectedProps.Length; i++)
            {
                var (frm, cat, suffix) = expectedProps[i];
                KlamathPropSpec? spec = KlamathSceneryCatalog.TryResolveProp(frm, 15000 + i);
                Assert(spec != null && spec.Category == cat && (spec.AssetPath.EndsWith(suffix, StringComparison.Ordinal) || spec.AssetPath.Contains(suffix, StringComparison.Ordinal)),
                    $"FRM {frm} expected ({cat}, *{suffix}), got ({spec?.Category.ToString() ?? "null"}, {spec?.AssetPath ?? "null"}).");
            }

            // Warehouse wall-embedded window sprites suppress cleanly (carved into wall runs instead)
            foreach (string win in new[] { "wareh01.frm", "wareh02.frm", "wareh03.frm", "wareh04.frm" })
                Assert(KlamathSceneryCatalog.TryResolveProp(win, 18000)?.Category == KlamathPropCategory.SuppressOnly);
        });

        check("Klamath Mall PlanProps fuses multi-tile vehicles/desks & applies GECKO RPU overrides cleanly", () =>
        {
            GroundPoint origin = FalloutGrid.HexCenter(25684);
            var artByKey = new Dictionary<string, string>(StringComparer.Ordinal);
            int seq = 1;

            PreviewObject Add(int tile, int rot, PreviewKind kind, string art)
            {
                int id = seq++;
                string key = $"m:{id}";
                artByKey[key] = art;
                var src = new MapObject(key, id, 0, 0, 0,
                    new ObjectHeader(id, tile, 0, 0, 0, 0, 0, rot, 0x02000100 + id, 0, 0, 0x02000100 + id, -1, 0, 0, 0, -1, -1),
                    0, 0, 0, null, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
                return new PreviewObject(src, kind, FalloutGrid.HexCenter(tile) - origin, false);
            }

            var objs = new List<PreviewObject>
            {
                // Multi-tile vehicles & office desk
                Add(26119, 0, PreviewKind.Scenery, "car1.frm"),
                Add(26121, 1, PreviewKind.Scenery, "car1.frm"),
                Add(27119, 0, PreviewKind.Scenery, "car2b.frm"),
                Add(27121, 4, PreviewKind.Scenery, "car2b.frm"),
                Add(29315, 0, PreviewKind.Scenery, "truck2.frm"),
                Add(29317, 1, PreviewKind.Scenery, "truck2.frm"),
                Add(16673, 0, PreviewKind.Scenery, "car5.frm"),
                Add(16873, 0, PreviewKind.Scenery, "car5.frm"),
                Add(19100, 0, PreviewKind.Scenery, "desk2.frm"),
                Add(19101, 0, PreviewKind.Scenery, "desk2_b.frm"),

                // Exact Mall GECKO RPU overrides
                Add(17700, 0, PreviewKind.Item, "arbones.frm"),
                Add(19738, 0, PreviewKind.Scenery, "sign08.frm"),
                Add(19936, 0, PreviewKind.Scenery, "njunk1.frm"),
                Add(20135, 0, PreviewKind.Scenery, "toilet5.frm"),
                Add(24138, 0, PreviewKind.Scenery, "sstove3.frm"),
                Add(13449, 0, PreviewKind.Scenery, "fridge.frm"),
            };

            KlamathPlannedProp[] mallPlan = KlamathSceneryCatalog.PlanProps(
                objs,
                o => artByKey[o.Source.Key],
                o => artByKey[o.Source.Key],
                KlamathSceneryCatalog.MallMapId);

            // All 5 pairs fused from 10 source objects into 5 single props + 6 override props = 11 total
            Assert(mallPlan.Length == 11, $"Expected 11 planned Mall props after pair fusion, got {mallPlan.Length}.");

            KlamathPlannedProp car1 = mallPlan.Single(p => p.ArtStem == "car1");
            Assert(car1.CoveredKeys.Length == 2 && MathF.Abs(car1.Spec.YawRadians) < 0.001f);

            KlamathPlannedProp car2b = mallPlan.Single(p => p.ArtStem == "car2b");
            Assert(car2b.CoveredKeys.Length == 2 && MathF.Abs(car2b.Spec.YawRadians - MathF.PI * 0.5f) < 0.001f);

            KlamathPlannedProp truck2 = mallPlan.Single(p => p.ArtStem == "truck2");
            Assert(truck2.CoveredKeys.Length == 2 && MathF.Abs(truck2.Spec.YawRadians - MathF.PI * 0.5f) < 0.001f);

            KlamathPlannedProp desk2 = mallPlan.Single(p => p.ArtStem == "desk2");
            Assert(desk2.CoveredKeys.Length == 2 && desk2.Spec.AssetPath.EndsWith("Kla_Prop_HomeOfficeDesk.glb", StringComparison.Ordinal));

            KlamathPlannedProp mallCar5 = mallPlan.Single(p => p.ArtStem == "car5");
            Assert(mallCar5.CoveredKeys.Length == 2
                && MathF.Abs(mallCar5.Spec.YawRadians - MathF.PI * 0.5f) < 0.001f
                && MathF.Abs(mallCar5.Spec.TargetWidth - 3.85f) < 0.01f);

            // Verify Downtown car5 stays untouched (zero regression!)
            KlamathPlannedProp[] dwtwnPlan = KlamathSceneryCatalog.PlanProps(
                objs.Where(o => artByKey[o.Source.Key] == "car5.frm"),
                o => artByKey[o.Source.Key],
                o => artByKey[o.Source.Key],
                KlamathSceneryCatalog.DowntownMapId);
            Assert(dwtwnPlan.Length == 1
                && MathF.Abs(dwtwnPlan[0].Spec.YawRadians - 0.42f) < 0.001f
                && MathF.Abs(dwtwnPlan[0].Spec.TargetWidth - 3.15f) < 0.01f,
                "Downtown car5 fusion must preserve 0.42 rad yaw and 3.15m width.");

            // Verify Mall GECKO overrides (round 2)
            KlamathPlannedProp arbones = mallPlan.Single(p => p.ArtStem == "arbones");
            Assert(MathF.Abs(arbones.Spec.TargetWidth - 1.58f) < 0.01f && MathF.Abs(arbones.Spec.HeightOffset) < 0.001f,
                "Bedroom skeleton must use realistic 1.58m scale and seat onto bed2 at placement time (no hardcoded 0.42m float).");

            KlamathPlannedProp sign08 = mallPlan.Single(p => p.ArtStem == "sign08");
            GroundPoint expectedFencePos = FalloutGrid.HexCenter(19534) - origin;
            Assert(Math.Abs(sign08.Position.X - expectedFencePos.X) < 0.01 && Math.Abs(sign08.Position.Z - expectedFencePos.Z) < 0.01,
                "Crimson Caravan sign08 must shift onto chain-link fence hex 19534.");

            KlamathPlannedProp njunk1 = mallPlan.Single(p => p.ArtStem == "njunk1");
            Assert(njunk1.Spec.AssetPath.EndsWith("Kla_Mall_MattressLean_Wide.glb", StringComparison.Ordinal)
                && njunk1.Spec.SnapBackToWall
                && Math.Abs(njunk1.Position.Z - (expectedFencePos.Z + 0.32)) < 0.05,
                "ID 632 njunk1 must shift forward onto chain-link fence beneath Crimson Caravan sign.");

            KlamathPlannedProp toilet5 = mallPlan.Single(p => p.ArtStem == "toilet5");
            Assert(toilet5.Spec.AssetPath.EndsWith("Kla_Mall_OuthouseToilet.glb", StringComparison.Ordinal) && !toilet5.Spec.SnapBackToWall,
                "ID 498 toilet5 must use authentic FO4 Far Harbor outhouse toilet GLB.");

            KlamathPlannedProp sstove3 = mallPlan.Single(p => p.ArtStem == "sstove3");
            GroundPoint expectedStovePos = FalloutGrid.HexCenter(23739) - origin;
            Assert(Math.Abs(sstove3.Position.X - expectedStovePos.X) < 0.01 && Math.Abs(sstove3.Position.Z - expectedStovePos.Z) < 0.01
                && sstove3.Spec.SnapBackToWall && MathF.Abs(sstove3.Spec.YawRadians - (-MathF.PI * 0.5f)) < 0.001f,
                "ID 452 SW Shack stove must shift cleanly inside SE corner (hex 23739) snapped against East wall.");

            KlamathPlannedProp fridge = mallPlan.Single(p => p.ArtStem == "fridge");
            Assert(MathF.Abs(fridge.Spec.YawRadians - MathF.PI * 0.5f) < 0.001f && fridge.Spec.SnapBackToWall,
                "ID 950 NE Diner fridge must snap cleanly against West wall facing East.");

            // Verify swapped char03 (+PI/2) / char04 (PI) chair rotations & rug2 anti-z-fight height lift
            KlamathPropSpec? char03 = KlamathSceneryCatalog.TryResolveProp("char03.frm", 26509);
            KlamathPropSpec? char04 = KlamathSceneryCatalog.TryResolveProp("char04.frm", 27904);
            KlamathPropSpec? rug2 = KlamathSceneryCatalog.TryResolveProp("rug2.frm", 22319);
            Assert(char03 != null && MathF.Abs(char03.YawRadians - MathF.PI * 0.5f) < 0.001f, "char03 must face +X (+PI/2).");
            Assert(char04 != null && MathF.Abs(char04.YawRadians - MathF.PI) < 0.001f, "char04 must face -Z (PI).");
            Assert(rug2 != null && rug2.HeightOffset >= 0.015f, "rug2 must lift >= 1.5cm above WoodFloorTiles to prevent z-fighting.");
        });

        check("Klamath WallBuilder keeps hex 22132 open breach while bridging doorway 22732, welds 15710 perpendicular ruin, forms 15916 cross & clamps warehouse windows", () =>
        {
            GroundPoint origin = FalloutGrid.HexCenter(22732);
            var artByKey = new Dictionary<string, string>(StringComparer.Ordinal);
            int seq = 1;

            PreviewObject AddObj(int tile, PreviewKind kind, string art)
            {
                int id = seq++;
                string key = $"w:{id}";
                artByKey[key] = art;
                var src = new MapObject(key, id, 0, 0, 0,
                    new ObjectHeader(id, tile, 0, 0, 0, 0, 0, 0, (kind == PreviewKind.Wall ? 0x03000100 : 0x02000100) + id, 0, 0, 0x03000100 + id, -1, 0, 0, 0, -1, -1),
                    0, 0, 0, null, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
                return new PreviewObject(src, kind, FalloutGrid.HexCenter(tile) - origin, false);
            }

            // 1) Hex 22132 open breach + 22732 doorway test
            var breachObjs = new List<PreviewObject>
            {
                AddObj(21532, PreviewKind.Wall, "nec015.frm"),
                AddObj(21732, PreviewKind.Wall, "nec017.frm"),
                AddObj(21932, PreviewKind.Wall, "nec131.frm"), // DarkRuin north of open breach 22132
                // hex 22132 intentionally EMPTY (open walkable breach!)
                AddObj(22332, PreviewKind.Wall, "nec132.frm"), // DarkRuin south of breach / north of doorway 22732
                AddObj(22532, PreviewKind.Wall, "nec168.frm"), // Doorway lintel north half
                AddObj(22932, PreviewKind.Wall, "nec169.frm"), // Doorway lintel south half
                AddObj(23132, PreviewKind.Wall, "nec013.frm"),
                AddObj(23332, PreviewKind.Wall, "nec014.frm"),
            };
            KlamathWallPlan breachPlan = KlamathWallBuilder.Build(
                breachObjs,
                o => artByKey[o.Source.Key],
                o => artByKey[o.Source.Key],
                o => new[] { new WallSegment(WallAxis.Z, new GroundPoint(o.Position.X, o.Position.Z - 0.50), new GroundPoint(o.Position.X, o.Position.Z + 0.50)) },
                roofClusters: null,
                origin: origin);

            GroundPoint hex22132 = FalloutGrid.HexCenter(22132) - origin;
            Assert(!breachPlan.Runs.Any(r => r.Axis == WallAxis.Z && Math.Abs(r.Perp - hex22132.X) < 0.75 && hex22132.Z >= r.From - 0.10 && hex22132.Z <= r.To + 0.10),
                "Hex 22132 must remain an OPEN walkable breach (never bridged by an intact wall run!).");
            Assert(breachPlan.Runs.Any(r => r.Openings.Any(op => op.Kind is KlamathOpeningKind.Door or KlamathOpeningKind.ArtDecoDoor)),
                "Doorway 22732 (nec168+nec169) must still be carved cleanly.");
            Assert(breachPlan.Ruins.Any(r => r.ConnectsAtFrom) && breachPlan.Ruins.Any(r => r.ConnectsAtTo),
                "Expected north ruin 21932 (ConnectsAtFrom) and south ruin 22332 (ConnectsAtTo) welded cleanly to their respective intact walls.");

            // 2) Hex 15916 internal cross (nec124) & Hex 15710 perpendicular ruin weld (nec140 -> 15910 cath24)
            var crossObjs = new List<PreviewObject>
            {
                AddObj(15516, PreviewKind.Wall, "nec140.frm"),
                AddObj(15710, PreviewKind.Wall, "nec140.frm"),
                AddObj(15908, PreviewKind.Wall, "nec003.frm"),
                AddObj(15909, PreviewKind.Wall, "nec011.frm"),
                AddObj(15910, PreviewKind.Wall, "cath24.frm"),
                AddObj(15911, PreviewKind.Wall, "nec008.frm"),
                AddObj(15912, PreviewKind.Wall, "nec003.frm"),
                AddObj(15913, PreviewKind.Wall, "nec011.frm"),
                AddObj(15914, PreviewKind.Wall, "nec009.frm"),
                AddObj(15915, PreviewKind.Wall, "nec008.frm"),
                AddObj(15916, PreviewKind.Wall, "nec124.frm"),
                AddObj(15917, PreviewKind.Wall, "nec076.frm"),
                AddObj(15716, PreviewKind.Wall, "nec103.frm"),
                AddObj(16316, PreviewKind.Wall, "nec102.frm"),
                AddObj(16516, PreviewKind.Wall, "nec103.frm"),
            };
            double row79WallZ = (FalloutGrid.HexCenter(15916) - origin).Z;
            KlamathWallPlan crossPlan = KlamathWallBuilder.Build(
                crossObjs,
                o => artByKey[o.Source.Key],
                o => artByKey[o.Source.Key],
                o =>
                {
                    string a = artByKey[o.Source.Key];
                    bool isZ = a is "nec102.frm" or "nec103.frm" or "nec140.frm";
                    return isZ
                        ? new[] { new WallSegment(WallAxis.Z, new GroundPoint(o.Position.X, o.Position.Z - 0.55), new GroundPoint(o.Position.X, o.Position.Z + 0.55)) }
                        : new[] { new WallSegment(WallAxis.X, new GroundPoint(o.Position.X - 0.55, row79WallZ), new GroundPoint(o.Position.X + 0.55, row79WallZ)) };
                },
                roofClusters: null,
                origin: origin);

            GroundPoint hex15916 = FalloutGrid.HexCenter(15916) - origin;
            Assert(crossPlan.Runs.Any(r => r.Axis == WallAxis.Z && Math.Abs(r.Perp - hex15916.X) < 0.75 && hex15916.Z >= r.From - 0.1 && hex15916.Z <= r.To + 0.1),
                "Hex 15916 (nec124) must bridge 15716..16316 along Axis-Z into a complete 4-way cross.");
            var badCorners = crossPlan.Corners.Where(c => c.IsExteriorArtDecoCorner && Math.Abs(c.Center.X - hex15916.X) < 0.95 && Math.Abs(c.Center.Z - hex15916.Z) < 0.95).ToArray();
            Assert(badCorners.Length == 0,
                $"4-way cross at hex 15916 must NEVER spawn an exterior Art-Deco brass corner pillar. hex=({hex15916.X:F2},{hex15916.Z:F2}) corners=[{string.Join("; ", badCorners.Select(c => $"({c.Center.X:F2},{c.Center.Z:F2}) yaw={c.YawRadians:F2}"))}] runs=[{string.Join("; ", crossPlan.Runs.Select(r => $"{r.Axis} perp={r.Perp:F2} [{r.From:F2}..{r.To:F2}] int={r.IsInteriorDivider}"))}]");
            Assert(crossPlan.Ruins.Any(r => r.Axis == WallAxis.Z && r.ConnectsAtTo),
                "Perpendicular ruin 15710 (nec140) must weld onto intact Axis-X wall 15910 (ConnectsAtTo == true).");

            // 3) Warehouse window corner clamp (hex 15678 near SE corner 15878)
            var wareObjs = new List<PreviewObject>
            {
                AddObj(14678, PreviewKind.Wall, "ware005.frm"),
                AddObj(14878, PreviewKind.Wall, "ware006.frm"),
                AddObj(15078, PreviewKind.Wall, "ware005.frm"),
                AddObj(15278, PreviewKind.Wall, "ware006.frm"),
                AddObj(15478, PreviewKind.Wall, "ware005.frm"),
                AddObj(15678, PreviewKind.Wall, "ware006.frm"),
                AddObj(15678, PreviewKind.Scenery, "wareh01.frm"),
                AddObj(15878, PreviewKind.Wall, "ware004.frm"),
            };
            KlamathWallPlan warePlan = KlamathWallBuilder.Build(
                wareObjs,
                o => artByKey[o.Source.Key],
                o => artByKey[o.Source.Key],
                _ => Array.Empty<WallSegment>(),
                roofClusters: null,
                origin: origin);
            KlamathWallRun wareRun = warePlan.Runs.Single(r => r.Axis == WallAxis.Z);
            KlamathWallOpening winOp = wareRun.Openings.Single(op => op.Kind == KlamathOpeningKind.WarehouseWindow);
            Assert(winOp.CenterAlong - winOp.Width * 0.5 >= wareRun.From + 0.10 && winOp.CenterAlong + winOp.Width * 0.5 <= wareRun.To - 0.10,
                $"Warehouse window [{winOp.CenterAlong - winOp.Width * 0.5:F2}..{winOp.CenterAlong + winOp.Width * 0.5:F2}] protruded past wall run [{wareRun.From:F2}..{wareRun.To:F2}].");
        });
    }

    private static void Assert(bool condition, string? message = null)
    {
        if (!condition) throw new InvalidOperationException(message ?? "KlamathMallTests assertion failed.");
    }
}
