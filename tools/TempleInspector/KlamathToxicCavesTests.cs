using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

/// <summary>Synthetic Pure .NET verification for Klamath Toxic Caves (Map 12, Elevations 0/1/2) catalog, terrain &amp; wall builder.</summary>
internal static class KlamathToxicCavesTests
{
    public static void Run(Action<string, Action> check)
    {
        check("Klamath Toxic Caves catalog maps all verified KLATOXCV scenery FRMs across elevations 0, 1 and 2", () =>
        {
            Assert(KlamathToxicCavesCatalog.IsKlamathToxicCavesMap(12));
            Assert(!KlamathToxicCavesCatalog.IsKlamathToxicCavesMap(13));
            Assert(!KlamathToxicCavesCatalog.IsKlamathToxicCavesMap(9));

            (string Frm, int Pid, int Elev, KlamathToxicPropCategory Expected)[] expected =
            {
                ("block.frm", KlamathToxicCavesCatalog.LightSourcePid, 0, KlamathToxicPropCategory.LightSourceOnly),
                ("block.frm", 0x02000043, 0, KlamathToxicPropCategory.SuppressOnly),
                ("BLACK002.frm", 0x020008F8, 0, KlamathToxicPropCategory.SuppressOnly),
                ("BLACK003.frm", 0x020008F9, 1, KlamathToxicPropCategory.SuppressOnly),
                ("elevstub.frm", 0x0200050D, 1, KlamathToxicPropCategory.SuppressOnly),
                ("goop01.frm", 0x020003D9, 0, KlamathToxicPropCategory.RadioactiveGoo),
                ("goop02.frm", 0x020003DA, 1, KlamathToxicPropCategory.RadioactiveGoo),
                ("GOOP03.FRM", 0x020003DB, 1, KlamathToxicPropCategory.RadioactiveGoo),
                ("GOOP04.FRM", 0x020003DC, 0, KlamathToxicPropCategory.RadioactiveGoo),
                ("steam01.frm", 0x020004A4, 1, KlamathToxicPropCategory.ToxicSteam),
                ("barrel6.frm", 0x02000227, 1, KlamathToxicPropCategory.RadBarrelClosed),
                ("barrel7.frm", 0x02000228, 0, KlamathToxicPropCategory.RadBarrelGoo),
                ("barrel2.frm", 0x0200018C, 1, KlamathToxicPropCategory.SteelBarrel),
                ("barrel3.frm", 0x0200018D, 1, KlamathToxicPropCategory.SteelBarrel),
                ("barrel4.frm", 0x0200018E, 1, KlamathToxicPropCategory.SteelBarrel),
                ("barrel5.frm", 0x0200018F, 1, KlamathToxicPropCategory.SteelBarrel),
                ("brl1000.frm", 0x02000005, 1, KlamathToxicPropCategory.SteelBarrel),
                ("brl2000.frm", 0x02000006, 1, KlamathToxicPropCategory.SteelBarrel),
                ("sewer01.frm", 0x02000081, 1, KlamathToxicPropCategory.SewerBrickPatch),
                ("sewer02.frm", 0x02000082, 1, KlamathToxicPropCategory.SewerBrickPatch),
                ("sewer03.frm", 0x02000083, 1, KlamathToxicPropCategory.SewerBrickPatch),
                ("sewer04.frm", 0x02000084, 1, KlamathToxicPropCategory.SewerBrickPatch),
                ("sewer05.frm", 0x02000085, 1, KlamathToxicPropCategory.SewerBrickPatch),
                ("sewer06.frm", 0x02000086, 1, KlamathToxicPropCategory.SewerBrickPatch),
                ("sewer08.frm", 0x02000088, 1, KlamathToxicPropCategory.SewerFloorDrain),
                ("sewer09.frm", 0x02000089, 1, KlamathToxicPropCategory.SewerDrainGrate),
                ("sewer10.frm", 0x0200008A, 1, KlamathToxicPropCategory.SewerDrainGrate),
                ("LADRDWN.FRM", KlamathToxicCavesCatalog.LadderDownPid, 0, KlamathToxicPropCategory.LadderDown),
                ("ladder.frm", KlamathToxicCavesCatalog.LadderUpPid, 1, KlamathToxicPropCategory.LadderUp),
                ("atorch1.frm", KlamathToxicCavesCatalog.WallTorchPid, 1, KlamathToxicPropCategory.WallTorch),
                ("power1.frm", KlamathToxicCavesCatalog.PowerGeneratorPid, 1, KlamathToxicPropCategory.PowerGenerator),
                ("velev06.frm", 0x020001D4, 1, KlamathToxicPropCategory.ElevatorShaft),
                ("velev07.frm", 0x020001D5, 2, KlamathToxicPropCategory.ElevatorShaft),
                ("robcomp2.frm", 0x0200033F, 2, KlamathToxicPropCategory.RobotPod),
                ("robcomp3.frm", 0x02000340, 2, KlamathToxicPropCategory.RobotPod),
                ("glcomp02.frm", 0x0200022A, 2, KlamathToxicPropCategory.ServerTower),
                ("bvs30.frm", 0x02000321, 1, KlamathToxicPropCategory.ServerTower),
                ("bvs35.frm", 0x02000326, 2, KlamathToxicPropCategory.ComputerConsole),
                ("bvs44.frm", 0x0200032F, 1, KlamathToxicPropCategory.ComputerConsole),
                ("bvs47.frm", 0x02000332, 2, KlamathToxicPropCategory.ComputerConsole),
                ("bvs32.frm", 0x02000323, 2, KlamathToxicPropCategory.BrokenMonitor),
                ("bvs21.frm", 0x02000318, 1, KlamathToxicPropCategory.WallVentFan),
                ("bvs23.frm", 0x0200031A, 2, KlamathToxicPropCategory.WallVentFan),
                ("bvs24.frm", 0x0200031B, 2, KlamathToxicPropCategory.WallVentFan),
                ("vwin01.frm", 0x02000093, 2, KlamathToxicPropCategory.BulletproofGlass),
                ("vwin04.frm", 0x02000096, 2, KlamathToxicPropCategory.BulletproofGlass),
                ("wire02.frm", 0x020000A7, 1, KlamathToxicPropCategory.WallWire),
                ("bigshlf1.frm", 0x02000239, 2, KlamathToxicPropCategory.ArmoryShelf),
                ("bigshlf2.frm", 0x0200023A, 2, KlamathToxicPropCategory.ArmoryShelf),
                ("tblrust1.frm", 0x02000260, 2, KlamathToxicPropCategory.Furniture),
                ("tblrust3.frm", 0x02000262, 0, KlamathToxicPropCategory.Furniture),
                ("bvs25.frm", 0x0200031C, 2, KlamathToxicPropCategory.Furniture),
                ("table3.frm", 0x0200012E, 0, KlamathToxicPropCategory.Furniture),
                ("chair7.frm", 0x020000EB, 1, KlamathToxicPropCategory.Furniture),
                ("bvs37.frm", 0x02000328, 2, KlamathToxicPropCategory.Furniture),
                ("bvs38.frm", 0x02000329, 2, KlamathToxicPropCategory.Furniture),
                ("boxes2.frm", 0x020000DD, 0, KlamathToxicPropCategory.Clutter),
                ("boxes3.frm", 0x020000DE, 1, KlamathToxicPropCategory.Clutter),
                ("boxes4.frm", 0x020000DF, 1, KlamathToxicPropCategory.Clutter),
                ("MREGGS1.frm", 0x020008BF, 1, KlamathToxicPropCategory.GlowingEgg),
                ("MREGGS3.frm", 0x020008C1, 1, KlamathToxicPropCategory.GlowingEgg),
                ("MREGGS4.frm", 0x020008C2, 1, KlamathToxicPropCategory.GlowingEgg),
                ("MREGGS8.frm", 0x020008C6, 1, KlamathToxicPropCategory.GlowingEgg),
                ("rock01.frm", 0x0200004A, 0, KlamathToxicPropCategory.CaveRock),
                ("rock02.frm", 0x0200004B, 0, KlamathToxicPropCategory.CaveRock),
                ("rock03.frm", 0x0200004E, 0, KlamathToxicPropCategory.CaveRock),
                ("rock04.frm", 0x0200004F, 0, KlamathToxicPropCategory.CaveRock),
                ("rock05.frm", 0x02000050, 0, KlamathToxicPropCategory.CaveRock),
                ("rock06.frm", 0x02000051, 0, KlamathToxicPropCategory.CaveRock),
                ("eggs6.frm", 0x02000373, 0, KlamathToxicPropCategory.Pebbles),
                ("eggs7.frm", 0x02000374, 0, KlamathToxicPropCategory.Pebbles),
                ("weed02.frm", 0x02000067, 0, KlamathToxicPropCategory.EntranceScrub),
                ("weed04.frm", 0x02000069, 0, KlamathToxicPropCategory.EntranceScrub),
                ("weed07.frm", 0x0200006C, 0, KlamathToxicPropCategory.EntranceScrub),
                ("weed25.frm", 0x0200007E, 0, KlamathToxicPropCategory.EntranceScrub),
                ("bush3.frm", 0x0200023F, 0, KlamathToxicPropCategory.EntranceScrub),
                ("weed19.frm", 0x02000078, 0, KlamathToxicPropCategory.Pebbles),
                ("weed20.frm", 0x02000079, 0, KlamathToxicPropCategory.Pebbles),
                ("weed21.frm", 0x0200007A, 0, KlamathToxicPropCategory.Pebbles),
                ("weed22.frm", 0x0200007B, 0, KlamathToxicPropCategory.Pebbles),
                ("weed23.frm", 0x0200007C, 0, KlamathToxicPropCategory.Pebbles),
            };

            for (int i = 0; i < expected.Length; i++)
            {
                var (frm, pid, elev, cat) = expected[i];
                var spec = KlamathToxicCavesCatalog.TryResolveScenery(frm, pid, 16000 + i * 2, 100 + i, elev);
                Assert(spec != null && spec.Category == cat,
                    $"FRM {frm} (elev {elev}) expected {cat}, got {spec?.Category.ToString() ?? "null"}.");
            }

            // Verify authentic Toxic Cave v1.esp mod / FO4 bindings
            Assert(KlamathToxicCavesCatalog.DoorAsset("velev08.frm") == KlamathToxicCavesCatalog.ElevatorDoorAsset);
            Assert(KlamathToxicCavesCatalog.DoorAsset("brndor01.frm") == KlamathToxicCavesCatalog.BunkerDoorAsset);
            Assert(KlamathToxicCavesCatalog.DoorAsset("brndor02.frm") == KlamathToxicCavesCatalog.BunkerDoorAsset);
            Assert(KlamathToxicCavesCatalog.DoorAsset("wdoor3.frm") == KlamathToxicCavesCatalog.MineAlcoveDoorAsset);
            Assert(KlamathToxicCavesCatalog.ElectronicLockpickAsset.EndsWith("Kla_Tox_ElectronicLockpick.glb", StringComparison.Ordinal));
            Assert(KlamathToxicCavesCatalog.TryResolveScenery("power1.frm", KlamathToxicCavesCatalog.PowerGeneratorPid, 18647, 1, 1)?.AssetPath
                == KlamathToxicCavesCatalog.PowerGeneratorAsset);
            Assert(KlamathToxicCavesCatalog.TryResolveScenery("barrel6.frm", 0x02000227, 13070, 2, 1)?.AssetPath
                == KlamathToxicCavesCatalog.RadBarrelClosedAsset);
            Assert(KlamathToxicCavesCatalog.TryResolveScenery("barrel7.frm", 0x02000228, 13067, 3, 1)?.AssetPath
                == KlamathToxicCavesCatalog.RadBarrelOpenAsset);
        });

        check("Klamath Toxic Caves builder classifies floor biomes, merges bunker & cave walls and carves doorway openings", () =>
        {
            Assert(KlamathToxicCavesBuilder.ClassifyWall("ca007.frm") == KlamathToxicWallStyle.CaveRock);
            Assert(KlamathToxicCavesBuilder.ClassifyWall("ca059.frm") == KlamathToxicWallStyle.CaveRim);
            Assert(KlamathToxicCavesBuilder.ClassifyWall("dv1004.frm") == KlamathToxicWallStyle.MilitaryBunker);
            Assert(KlamathToxicCavesBuilder.ClassifyWall("velvdr04.frm") == KlamathToxicWallStyle.MilitaryBunker);
            Assert(KlamathToxicCavesBuilder.ClassifyWall("MINEDOR2.FRM") == KlamathToxicWallStyle.MineCorrugated);
            Assert(KlamathToxicCavesBuilder.ClassifyWall("block.frm") == KlamathToxicWallStyle.Ignore);
            Assert(KlamathToxicCavesBuilder.IsOverheadDoorwayLintel("dv1035.frm"));
            Assert(KlamathToxicCavesBuilder.IsOverheadDoorwayLintel("dv1041.frm"));
            Assert(!KlamathToxicCavesBuilder.IsOverheadDoorwayLintel("dv1004.frm"));

            Assert(KlamathToxicCavesBuilder.ClassifyFloorTile("cav4009.frm").A > 0.9f);
            Assert(KlamathToxicCavesBuilder.ClassifyFloorTile("brick01.frm").R > 0.9f);
            Assert(KlamathToxicCavesBuilder.ClassifyFloorTile("brn1000.frm").G > 0.9f);
            Assert(KlamathToxicCavesBuilder.ClassifyFloorTile("vtgst015.frm").B > 0.9f);
            Assert(KlamathToxicCavesBuilder.ClassifyFloorTile("grt2001.frm").B > 0.9f);
            var caveW = KlamathToxicCavesBuilder.ClassifyFloorTile("cav1000.frm");
            Assert(caveW.R == 0f && caveW.G == 0f && caveW.B == 0f && caveW.A == 0f);

            GroundPoint origin = FalloutGrid.HexCenter(KlamathToxicCavesCatalog.Elev1ElevatorDoorTile);
            var floors = new List<PreviewFloor>();
            for (int r = 36; r <= 44; r++)
            {
                for (int c = 24; c <= 32; c++)
                {
                    uint raw = r == 36 || r == 44 ? 1u : (c <= 27 ? 2u : (c == 28 ? 3u : 4u));
                    int sq = r * 100 + c;
                    floors.Add(new PreviewFloor(sq, raw, FalloutGrid.SquareCenter(sq) - origin));
                }
            }

            PreviewObject MakeObj(string key, PreviewKind kind, int pid, int tile)
            {
                var hdr = new ObjectHeader(0, tile, 0, 0, 0, 0, 0, 0, pid, 0, 0, pid, -1, 0, 0, 0, -1, -1);
                var mo = new MapObject(key, 0, 0, 1, 0, hdr, 0, 0, 0, null, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
                return new PreviewObject(mo, kind, FalloutGrid.HexCenter(tile) - origin, false);
            }

            var w1 = MakeObj("w1", PreviewKind.Wall, 0x0300029E, 15849);
            var w2 = MakeObj("w2", PreviewKind.Wall, 0x0300029E, 15855);
            var d1 = MakeObj("d1", PreviewKind.Door, KlamathToxicCavesCatalog.ElevatorDoorPid, 15852);
            var wZ = MakeObj("wz", PreviewKind.Wall, 0x030002AD, 15648);
            var objs = new List<PreviewObject> { w1, w2, d1, wZ };

            KlamathToxicTerrainPlan plan = KlamathToxicCavesBuilder.Build(
                KlamathToxicCavesCatalog.ToxicCavesMapId,
                1,
                floors,
                objs,
                origin,
                id => id switch { 1 => "cav4009.frm", 2 => "brn1000.frm", 3 => "vtgst015.frm", _ => "brick01.frm" },
                o => o.Source.Key == "wz" ? "dv1019.frm" : "dv1004.frm",
                o => o.Kind == PreviewKind.Door ? "velev08.frm" : "",
                o =>
                {
                    if (o.Source.Key == "w1") return new[] { new WallSegment(WallAxis.X, new GroundPoint(0.8, 0.0), new GroundPoint(2.6, 0.0)) };
                    if (o.Source.Key == "w2") return new[] { new WallSegment(WallAxis.X, new GroundPoint(-2.6, 0.0), new GroundPoint(-0.8, 0.0)) };
                    if (o.Source.Key == "d1") return new[] { new WallSegment(WallAxis.X, new GroundPoint(-0.8, 0.0), new GroundPoint(0.8, 0.0)) };
                    return new[] { new WallSegment(WallAxis.Z, new GroundPoint(2.5, -2.2), new GroundPoint(2.5, 0.2)) };
                });

            Assert(plan.TileCount == floors.Count && plan.PlayableTileCount > 0 && plan.Indices.Length > 0);
            // Verify Godot CW front-face normal (c - a) x (b - a) points +Y upward!
            int ia = plan.Indices[0], ib = plan.Indices[1], ic = plan.Indices[2];
            float e1x = plan.Positions[ic * 3] - plan.Positions[ia * 3];
            float e1z = plan.Positions[ic * 3 + 2] - plan.Positions[ia * 3 + 2];
            float e2x = plan.Positions[ib * 3] - plan.Positions[ia * 3];
            float e2z = plan.Positions[ib * 3 + 2] - plan.Positions[ia * 3 + 2];
            float ny = e1z * e2x - e1x * e2z;
            Assert(ny > 0f, $"Terrain triangle winding must face +Y (Godot CW), got ny={ny}.");
            Assert(plan.Doors.Length == 1 && plan.Doors[0].Tile == 15852);
            Assert(plan.WallRuns.Length == 2, $"Expected 2 merged bunker runs (X with carved door + Z), got {plan.WallRuns.Length}");
            Assert(plan.WallRuns[0].Openings.Length + plan.WallRuns[1].Openings.Length == 1, "Door opening was not carved into merged X run.");
            Assert(plan.Corners.Length == 1, $"Expected 1 watertight corner pilaster, got {plan.Corners.Length}");
        });
    }

    private static void Assert(bool condition, string message = "KlamathToxicCaves assertion failed.")
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
