using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

/// <summary>Synthetic Pure .NET verification for Klamath Trapping Grounds (Map 13, klatrap.map) catalog &amp; sculpted 3D terrain builder.</summary>
internal static class KlamathTrappingTests
{
    public static void Run(Action<string, Action> check)
    {
        check("Klamath Trapping catalog maps all 54 verified KLATRAP scenery FRMs cleanly", () =>
        {
            Assert(KlamathTrappingCatalog.IsKlamathTrappingMap(13));
            Assert(!KlamathTrappingCatalog.IsKlamathTrappingMap(14));
            Assert(!KlamathTrappingCatalog.IsKlamathTrappingMap(9));

            // Interior shack light source (PID 0x0200008D at hex 20531)
            Assert(KlamathTrappingCatalog.TryResolveScenery("block.frm", KlamathTrappingCatalog.ShackLightSourcePid, KlamathTrappingCatalog.ShackLightTile, 10)
                is { Category: KlamathTrappingPropCategory.LightSourceOnly });

            // Technical invisible blockers & flat micro-dirt overlays suppressed cleanly
            foreach (string sup in new[] { "block.frm", "weed10.frm", "weed12.frm", "weed13.frm", "weed18.frm", "weed19.frm", "weed20.frm", "weed21.frm" })
                Assert(KlamathTrappingCatalog.TryResolveScenery(sup, 0x02000043, 15000, 12)
                    is { Category: KlamathTrappingPropCategory.SuppressOnly });

            // All non-technical KLATRAP scenery FRMs resolve to concrete authentic categories
            (string Frm, KlamathTrappingPropCategory Expected)[] allExpected =
            {
                ("still.frm", KlamathTrappingPropCategory.Still),
                ("TREE7.FRM", KlamathTrappingPropCategory.Tree),
                ("TREE8.FRM", KlamathTrappingPropCategory.Tree),
                ("TREE9.FRM", KlamathTrappingPropCategory.Tree),
                ("tree1.frm", KlamathTrappingPropCategory.DeadTree),
                ("tree3.frm", KlamathTrappingPropCategory.DeadTree),
                ("tree4.frm", KlamathTrappingPropCategory.DeadTree),
                ("tree5.frm", KlamathTrappingPropCategory.DeadTree),
                ("tree6.frm", KlamathTrappingPropCategory.DeadTree),
                ("rock07.frm", KlamathTrappingPropCategory.BoulderMound),
                ("rock08.frm", KlamathTrappingPropCategory.BoulderMound),
                ("rock09.frm", KlamathTrappingPropCategory.BoulderMound),
                ("rock10.frm", KlamathTrappingPropCategory.BoulderMound),
                ("drock1.frm", KlamathTrappingPropCategory.BoulderMound),
                ("drock2.frm", KlamathTrappingPropCategory.BoulderMound),
                ("drock3.frm", KlamathTrappingPropCategory.BoulderMound),
                ("drock8.frm", KlamathTrappingPropCategory.BoulderMound),
                ("drock4.frm", KlamathTrappingPropCategory.Cobbles),
                ("drock5.frm", KlamathTrappingPropCategory.Cobbles),
                ("drock6.frm", KlamathTrappingPropCategory.Cobbles),
                ("drock7.frm", KlamathTrappingPropCategory.Cobbles),
                ("roks.frm", KlamathTrappingPropCategory.Cobbles),
                ("roks2.frm", KlamathTrappingPropCategory.Cobbles),
                ("roks3.frm", KlamathTrappingPropCategory.Cobbles),
                ("slimeis4.frm", KlamathTrappingPropCategory.Cobbles),
                ("eggs5.frm", KlamathTrappingPropCategory.Pebbles),
                ("eggs6.frm", KlamathTrappingPropCategory.Pebbles),
                ("eggs7.frm", KlamathTrappingPropCategory.Pebbles),
                ("MARYJ01.FRM", KlamathTrappingPropCategory.GreenShrub),
                ("MARYJ02.FRM", KlamathTrappingPropCategory.GreenShrub),
                ("bush1.frm", KlamathTrappingPropCategory.GreenShrub),
                ("bush3.frm", KlamathTrappingPropCategory.DryBush),
                ("weed01.frm", KlamathTrappingPropCategory.GoldenGrass),
                ("weed02.frm", KlamathTrappingPropCategory.GoldenGrass),
                ("weed03.frm", KlamathTrappingPropCategory.GoldenGrass),
                ("weed04.frm", KlamathTrappingPropCategory.GoldenGrass),
                ("weed24.frm", KlamathTrappingPropCategory.GoldenGrass),
                ("weed25.frm", KlamathTrappingPropCategory.GoldenGrass),
                ("weed26.frm", KlamathTrappingPropCategory.GoldenGrass),
                ("weed07.frm", KlamathTrappingPropCategory.Clutter),
                ("weed09.frm", KlamathTrappingPropCategory.Clutter),
                ("weed05.frm", KlamathTrappingPropCategory.Clutter),
                ("weed08.frm", KlamathTrappingPropCategory.Clutter),
                ("weed16.frm", KlamathTrappingPropCategory.Clutter),
                ("weed17.frm", KlamathTrappingPropCategory.Clutter),
                ("tirs002.frm", KlamathTrappingPropCategory.Clutter),
                ("boxes4.frm", KlamathTrappingPropCategory.Clutter),
                ("barrel.frm", KlamathTrappingPropCategory.Clutter),
                ("barrel2.frm", KlamathTrappingPropCategory.Clutter),
                ("barrel3.frm", KlamathTrappingPropCategory.Clutter),
                ("barrel4.frm", KlamathTrappingPropCategory.Clutter),
                ("trash3.frm", KlamathTrappingPropCategory.BottlesAndCans),
                ("trash4.frm", KlamathTrappingPropCategory.Clutter),
                ("bed4.frm", KlamathTrappingPropCategory.Furniture),
                ("bone03.frm", KlamathTrappingPropCategory.BonePile),
            };
            for (int i = 0; i < allExpected.Length; i++)
            {
                var spec = KlamathTrappingCatalog.TryResolveScenery(allExpected[i].Frm, 0x02000100 + i, 16000 + i * 2, 100 + i);
                Assert(spec != null && spec.Category == allExpected[i].Expected,
                    $"FRM {allExpected[i].Frm} expected {allExpected[i].Expected}, got {spec?.Category.ToString() ?? "null"}.");
            }

            // Hero asset bindings verified against FO4/DLC/Repository assets (Rules 1, 2 & §12)
            var stillSpec = KlamathTrappingCatalog.TryResolveScenery("still.frm", KlamathTrappingCatalog.StillPid, KlamathTrappingCatalog.StillTile, 1);
            Assert(stillSpec != null && stillSpec.AssetPath == KlamathTrappingCatalog.MoonshineStillAsset && MathF.Abs(stillSpec.YawRadians) < 0.001f);
            Assert(KlamathTrappingCatalog.TryResolveScenery("bed4.frm", KlamathTrappingCatalog.ShackBedPid, KlamathTrappingCatalog.ShackBedTile, 2)?.AssetPath == KlamathTrappingCatalog.GroundBedrollAsset);
            Assert(KlamathTrappingCatalog.TryResolveScenery("boxes4.frm", 0x020000DF, KlamathTrappingCatalog.ShackBoxesTile, 3)?.AssetPath == KlamathTrappingCatalog.BrokenCratesSmAsset);
            Assert(KlamathTrappingCatalog.TryResolveScenery("weed05.frm", 0x0200006A, 20542, 4)?.AssetPath == KlamathTrappingCatalog.DirtMoundBarrelDoorAsset);
            Assert(KlamathTrappingCatalog.TryResolveScenery("weed08.frm", 0x0200006D, 21933, 5)?.AssetPath == KlamathTrappingCatalog.DirtMoundTireAsset);
            Assert(KlamathTrappingCatalog.TryResolveScenery("trash4.frm", 0x0200013A, 19921, 6)?.AssetPath == KlamathTrappingCatalog.SnappedPipeAsset);
            Assert(KlamathTrappingCatalog.TryResolveScenery("barrel4.frm", 0x0200018E, 21732, 7)?.AssetPath == KlamathTrappingCatalog.OilDrumStack2Asset);
            var bone03Spec = KlamathTrappingCatalog.TryResolveScenery("bone03.frm", 0x02000054, 15694, 8);
            Assert(bone03Spec != null && bone03Spec.Category == KlamathTrappingPropCategory.BonePile && bone03Spec.AssetPath == KlamathTrappingCatalog.BonePile03Asset);
            Assert(KlamathTrappingCatalog.BoozeBottleAsset.EndsWith("Kla_Trap_BoozeBottle.glb", StringComparison.Ordinal));
            Assert(KlamathTrappingCatalog.FirewoodAsset.EndsWith("ArroyoFirewood.glb", StringComparison.Ordinal));
            Assert(!KlamathWallBuilder.IsOverheadLintelArt("jdd1004.frm"), "jdd1004.frm is a solid corrugated wall jamb, never an overhead doorway lintel.");
            Assert(KlamathWallBuilder.IsOverheadLintelArt("jdd1005.frm"), "jdd1005.frm must stay classified as an overhead doorway lintel.");
        });

        check("Klamath Trapping terrain builder flattens still shack & gecko hexes while sculpting boulder ridges", () =>
        {
            GroundPoint origin = FalloutGrid.HexCenter(KlamathTrappingCatalog.DefaultEnteringTile);
            var floors = new List<PreviewFloor>();
            for (int row = 32; row <= 62; row++)
            {
                for (int col = 40; col <= 74; col++)
                {
                    int sq = row * 100 + col;
                    bool isShack = col is >= 64 and <= 67 && row is >= 49 and <= 53;
                    bool isTrail = row is >= 45 and <= 47;
                    uint raw = isShack ? 1380u : (isTrail ? 191u : 179u);
                    floors.Add(new PreviewFloor(sq, raw, FalloutGrid.SquareCenter(sq) - origin));
                }
            }

            PreviewObject MakeObj(int offset, int tile, int pid, PreviewKind kind)
            {
                var src = new MapObject($"o:{offset}", offset, 0, 0, 0,
                    new ObjectHeader(offset, tile, 0, 0, 0, 0, 0, 0, pid, 0, 0, pid, -1, 0, 0, 0, -1, -1),
                    0, 0, 0, null, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
                return new PreviewObject(src, kind, FalloutGrid.HexCenter(tile) - origin, false);
            }

            var objects = new List<PreviewObject>
            {
                MakeObj(1, KlamathTrappingCatalog.StillTile, KlamathTrappingCatalog.StillPid, PreviewKind.Scenery),
                MakeObj(2, KlamathTrappingCatalog.ShackDoorTile, KlamathTrappingCatalog.ShackDoorPid, PreviewKind.Door),
                MakeObj(3, 19540, KlamathTrappingCatalog.GoldenGeckoPid, PreviewKind.Critter),
                MakeObj(4, 15700, 0x0200005B, PreviewKind.Scenery), // rock08 boulder ridge out in woodland (sq r=39, c=50)
            };

            GroundPoint stillPos = FalloutGrid.HexCenter(KlamathTrappingCatalog.StillTile) - origin;
            var roofSquares = new List<int>();
            for (int r = 49; r <= 53; r++)
                for (int c = 64; c <= 67; c++)
                    roofSquares.Add(r * 100 + c);
            var shackRoof = new KlamathRoofCluster(
                "KlaRoof_00",
                KlamathRoofStyle.CorrugatedShack,
                roofSquares.ToArray(),
                new HashSet<int>(roofSquares),
                stillPos.X - 3.5, stillPos.X + 3.5, stillPos.Z - 4.0, stillPos.Z + 4.0,
                stillPos);

            KlamathTrappingPlan plan = KlamathTrappingBuilder.Build(
                KlamathTrappingCatalog.TrappingMapId,
                floors,
                objects,
                new[] { shackRoof },
                origin,
                id => id == 1380 ? "aft1005.frm" : (id == 191 ? "edg5000.frm" : "edg2003.frm"),
                o => o.Source.Header.Pid == 0x0200005B ? "rock08.frm" : "still.frm");

            Assert(plan.TileCount == floors.Count && plan.Indices.Length > 0 && plan.Shack != null,
                $"Trapping terrain plan incomplete: tiles={plan.TileCount}, tris={plan.Indices.Length / 3}.");

            float stillH = plan.SampleTerrainHeight(stillPos);
            Assert(MathF.Abs(stillH) < 0.015f, $"Expected flat Y=0 still shack pad, got {stillH:F3}m.");

            float doorH = plan.SampleTerrainHeight(FalloutGrid.HexCenter(KlamathTrappingCatalog.ShackDoorTile) - origin);
            Assert(MathF.Abs(doorH) < 0.015f, $"Expected flat Y=0 shack doorway apron, got {doorH:F3}m.");

            float arrivalH = plan.SampleTerrainHeight(new GroundPoint(0, 0));
            Assert(MathF.Abs(arrivalH) < 0.015f, $"Expected flat Y=0 arrival hex, got {arrivalH:F3}m.");

            float rockH = plan.SampleTerrainHeight(FalloutGrid.HexCenter(15700) - origin);
            Assert(rockH > 0.04f, $"Expected woodland boulder ridge lift > 0.04m, got {rockH:F3}m.");
        });
    }

    private static void Assert(bool condition, string? message = null)
    {
        if (!condition) throw new InvalidOperationException(message ?? "KlamathTrappingTests assertion failed.");
    }
}
