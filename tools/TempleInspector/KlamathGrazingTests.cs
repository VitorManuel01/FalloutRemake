using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

/// <summary>Synthetic Pure .NET verification for Klamath Grazing Area (Map 14) catalog &amp; sculpted 3D terrain builder.</summary>
internal static class KlamathGrazingTests
{
    public static void Run(Action<string, Action> check)
    {
        check("Klamath Grazing catalog maps all 58 verified KLAGRAZ scenery FRMs cleanly", () =>
        {
            Assert(KlamathGrazingCatalog.IsKlamathGrazingMap(14));
            Assert(!KlamathGrazingCatalog.IsKlamathGrazingMap(48));
            Assert(!KlamathGrazingCatalog.IsKlamathGrazingMap(9));

            // Light source PID 0x0200008D inside the shack
            Assert(KlamathGrazingCatalog.TryResolveScenery("block.frm", KlamathGrazingCatalog.ShackLightSourcePid, 24126, 10)
                is { Category: KlamathGrazingPropCategory.LightSourceOnly });

            // Technical blockers & flat dirt overlays suppressed cleanly
            foreach (string sup in new[] { "block.frm", "weed10.frm", "weed13.frm", "weed23.frm" })
                Assert(KlamathGrazingCatalog.TryResolveScenery(sup, 0x02000043, 15000, 12)
                    is { Category: KlamathGrazingPropCategory.SuppressOnly });

            // All 54 non-technical KLAGRAZ scenery FRMs resolve to non-null concrete categories
            (string Frm, KlamathGrazingPropCategory Expected)[] allExpected =
            {
                ("TREE7.FRM", KlamathGrazingPropCategory.Tree),
                ("TREE8.FRM", KlamathGrazingPropCategory.Tree),
                ("TREE9.FRM", KlamathGrazingPropCategory.Tree),
                ("tree1.frm", KlamathGrazingPropCategory.DeadTree),
                ("tree4.frm", KlamathGrazingPropCategory.DeadTree),
                ("tree5.frm", KlamathGrazingPropCategory.DeadTree),
                ("tree6.frm", KlamathGrazingPropCategory.DeadTree),
                ("rock07.frm", KlamathGrazingPropCategory.BoulderMound),
                ("rock08.frm", KlamathGrazingPropCategory.BoulderMound),
                ("rock09.frm", KlamathGrazingPropCategory.BoulderMound),
                ("rock10.frm", KlamathGrazingPropCategory.BoulderMound),
                ("drock1.frm", KlamathGrazingPropCategory.BoulderMound),
                ("drock2.frm", KlamathGrazingPropCategory.BoulderMound),
                ("drock3.frm", KlamathGrazingPropCategory.BoulderMound),
                ("drock8.frm", KlamathGrazingPropCategory.BoulderMound),
                ("drock4.frm", KlamathGrazingPropCategory.Cobbles),
                ("drock5.frm", KlamathGrazingPropCategory.Cobbles),
                ("drock6.frm", KlamathGrazingPropCategory.Cobbles),
                ("drock7.frm", KlamathGrazingPropCategory.Cobbles),
                ("roks.frm", KlamathGrazingPropCategory.Cobbles),
                ("roks2.frm", KlamathGrazingPropCategory.Cobbles),
                ("roks3.frm", KlamathGrazingPropCategory.Cobbles),
                ("slimeis1.frm", KlamathGrazingPropCategory.Cobbles),
                ("slimeis2.frm", KlamathGrazingPropCategory.Cobbles),
                ("slimeis3.frm", KlamathGrazingPropCategory.Cobbles),
                ("slimeis4.frm", KlamathGrazingPropCategory.Cobbles),
                ("eggs5.frm", KlamathGrazingPropCategory.Pebbles),
                ("eggs6.frm", KlamathGrazingPropCategory.Pebbles),
                ("eggs7.frm", KlamathGrazingPropCategory.Pebbles),
                ("MARYJ01.FRM", KlamathGrazingPropCategory.GreenShrub),
                ("MARYJ02.FRM", KlamathGrazingPropCategory.GreenShrub),
                ("bush1.frm", KlamathGrazingPropCategory.GreenShrub),
                ("bush3.frm", KlamathGrazingPropCategory.DryBush),
                ("weed01.frm", KlamathGrazingPropCategory.GoldenGrass),
                ("weed02.frm", KlamathGrazingPropCategory.GoldenGrass),
                ("weed03.frm", KlamathGrazingPropCategory.GoldenGrass),
                ("weed04.frm", KlamathGrazingPropCategory.GoldenGrass),
                ("weed14.frm", KlamathGrazingPropCategory.GoldenGrass),
                ("weed24.frm", KlamathGrazingPropCategory.GoldenGrass),
                ("weed25.frm", KlamathGrazingPropCategory.GoldenGrass),
                ("weed26.frm", KlamathGrazingPropCategory.GoldenGrass),
                ("weed07.frm", KlamathGrazingPropCategory.Clutter),
                ("weed09.frm", KlamathGrazingPropCategory.Clutter),
                ("weed05.frm", KlamathGrazingPropCategory.Clutter),
                ("weed06.frm", KlamathGrazingPropCategory.Clutter),
                ("weed08.frm", KlamathGrazingPropCategory.Clutter),
                ("weed16.frm", KlamathGrazingPropCategory.Clutter),
                ("bed2.frm", KlamathGrazingPropCategory.Furniture),
                ("table2.frm", KlamathGrazingPropCategory.Furniture),
                ("POT001.frm", KlamathGrazingPropCategory.Clutter),
                ("POT003.frm", KlamathGrazingPropCategory.Clutter),
                ("POT004.frm", KlamathGrazingPropCategory.Clutter),
                ("ARCANM03.frm", KlamathGrazingPropCategory.Clutter),
                ("ARCANM05.frm", KlamathGrazingPropCategory.Clutter),
                ("ARCANM06.frm", KlamathGrazingPropCategory.Clutter),
                ("woodfire.frm", KlamathGrazingPropCategory.Campfire),
                ("atorch3.frm", KlamathGrazingPropCategory.WallTorch),
                ("SMOKE01.frm", KlamathGrazingPropCategory.SmokePlume),
                ("tum1000.frm", KlamathGrazingPropCategory.Clutter),
                ("trash2.frm", KlamathGrazingPropCategory.Clutter),
                ("trash3.frm", KlamathGrazingPropCategory.BottlesAndCans),
                ("mstr42.frm", KlamathGrazingPropCategory.BrahminDung),
                ("mstr51.frm", KlamathGrazingPropCategory.BrahminDung),
                ("FLIES01.frm", KlamathGrazingPropCategory.Flies),
                ("DEDBROM1.FRM", KlamathGrazingPropCategory.GoreCarcass),
                ("DEDBROM3.FRM", KlamathGrazingPropCategory.GoreCarcass),
                ("DEDBROM4.FRM", KlamathGrazingPropCategory.GoreCarcass),
                ("DEDBROM5.FRM", KlamathGrazingPropCategory.GoreCarcass),
                ("DEDBROM6.FRM", KlamathGrazingPropCategory.GoreCarcass),
                ("BLOOD02.FRM", KlamathGrazingPropCategory.BloodPool),
                ("BLOOD03.FRM", KlamathGrazingPropCategory.BloodPool),
                ("BLOOD05.FRM", KlamathGrazingPropCategory.BloodPool),
                ("BLOOD07.FRM", KlamathGrazingPropCategory.BloodPool),
                ("BLOOD09.FRM", KlamathGrazingPropCategory.BloodPool),
                ("bone05.frm", KlamathGrazingPropCategory.Bones),
            };
            for (int i = 0; i < allExpected.Length; i++)
            {
                var spec = KlamathGrazingCatalog.TryResolveScenery(allExpected[i].Frm, 0x02000100 + i, 16000 + i * 2, 100 + i);
                Assert(spec != null && spec.Category == allExpected[i].Expected,
                    $"FRM {allExpected[i].Frm} expected {allExpected[i].Expected}, got {spec?.Category.ToString() ?? "null"}.");
            }

            // Verify user-approved authentic FO4 / F34 / Repository asset bindings (Rule 12: zero procedural placeholders!)
            Assert(KlamathGrazingCatalog.TryResolveScenery("table2.frm", 0x0200012D, 25130, 1)?.AssetPath == KlamathGrazingCatalog.SquarePedestalTableAsset);
            Assert(KlamathGrazingCatalog.TryResolveScenery("atorch3.frm", 0x0200055D, 23526, 2)?.AssetPath == KlamathGrazingCatalog.WallTorchAsset);
            var bedSpec = KlamathGrazingCatalog.TryResolveScenery("bed2.frm", 0x020000CF, 24126, 3);
            Assert(bedSpec != null && bedSpec.AssetPath == KlamathGrazingCatalog.OldDoubleBedAsset && MathF.Abs(bedSpec.YawRadians) < 0.001f,
                $"Expected bed2 mapped to FO4 OldDoubleBed rotated N-S (YawRadians=0), got {bedSpec?.AssetPath} yaw={bedSpec?.YawRadians}.");
            Assert(KlamathGrazingCatalog.TryResolveScenery("DEDBROM1.FRM", 0x02000513, 23500, 10)?.GoreSet == Fo4GoreCatalog.BrahminTornParts.Name);
            Assert(KlamathGrazingCatalog.TryResolveScenery("DEDBROM3.FRM", 0x02000515, 24701, 11)?.GoreSet == Fo4GoreCatalog.BrahminTornParts.Name);
            Assert(KlamathGrazingCatalog.TryResolveScenery("DEDBROM4.FRM", 0x02000516, 23699, 12)?.GoreSet == Fo4GoreCatalog.BrahminLegOnly.Name);
            Assert(KlamathGrazingCatalog.TryResolveScenery("DEDBROM5.FRM", 0x02000517, 25306, 13)?.GoreSet == Fo4GoreCatalog.BrahminHeadOnlyAlt.Name);
            Assert(KlamathGrazingCatalog.TryResolveScenery("DEDBROM6.FRM", 0x02000518, 23301, 14)?.GoreSet == Fo4GoreCatalog.BrahminHeadOnly.Name);
            Assert(KlamathGrazingCatalog.TryResolveScenery("BLOOD07.FRM", 0x0200052F, 25305, 15)?.GoreSet == Fo4GoreCatalog.BloodWithBones.Name);
            Assert(KlamathGrazingCatalog.TryResolveScenery("BLOOD09.FRM", 0x02000531, 23501, 16)?.GoreSet == Fo4GoreCatalog.BloodWithBones.Name);
            Assert(KlamathGrazingCatalog.TryResolveScenery("bone05.frm", 0x02000056, 27708, 17)?.GoreSet == Fo4GoreCatalog.BoneHeap.Name);
            var trash3Spec = KlamathGrazingCatalog.TryResolveScenery("trash3.frm", KlamathGrazingCatalog.BottlesTrashPid, 24328, 4);
            Assert(trash3Spec != null && trash3Spec.Category == KlamathGrazingPropCategory.BottlesAndCans);
            Assert(KlamathGrazingCatalog.EmptyTinCan01Asset.EndsWith("Kla_Prop_FO4_TinCan01.glb", StringComparison.Ordinal));
            Assert(KlamathGrazingCatalog.EmptyTinCan02Asset.EndsWith("Kla_Prop_FO4_TinCan02.glb", StringComparison.Ordinal));
            Assert(KlamathGrazingCatalog.EmptyBeerBottleAsset.EndsWith("Kla_Prop_FO4_BeerBottleEmpty.glb", StringComparison.Ordinal));
            Assert(KlamathGrazingCatalog.EmptyNukaBottleAsset.EndsWith("Kla_Prop_FO4_NukaBottleEmpty.glb", StringComparison.Ordinal));
            Assert(KlamathGrazingCatalog.TryResolveScenery("FLIES01.frm", 0x02000919, 16694, 5)?.AssetPath == KlamathGrazingCatalog.FliesAnimTextureAsset);
            var gooPaths = new HashSet<string>(StringComparer.Ordinal);
            for (int m = 42; m <= 51; m++)
            {
                var g = KlamathGrazingCatalog.TryResolveScenery($"mstr{m}.frm", 0x020002E2 + (m - 42), 16500 + m, m * 17);
                Assert(g != null && (g.AssetPath == KlamathGrazingCatalog.BioGooPile01Asset
                    || g.AssetPath == KlamathGrazingCatalog.BioGooPileSM01Asset
                    || g.AssetPath == KlamathGrazingCatalog.BioGooPileSM02Asset),
                    $"Unexpected biological goo asset path for mstr{m}: {g?.AssetPath}");
                gooPaths.Add(g!.AssetPath);
            }
            Assert(gooPaths.Count == 3, $"Expected all 3 FO4 Mirelurk_NestPile biological goo variants across mstr42..51, got {gooPaths.Count}.");
            Assert(KlamathGrazingCatalog.RadscorpionLimbsAsset.EndsWith("Kla_Item_RadscorpionClaw.glb", StringComparison.Ordinal));
        });

        check("Klamath Grazing terrain builder flattens shack interior & critter hexes while sculpting woodland boulder talus", () =>
        {
            GroundPoint origin = FalloutGrid.HexCenter(KlamathGrazingCatalog.DefaultEnteringTile);
            var floors = new List<PreviewFloor>();
            for (int gz = 40; gz <= 70; gz++)
            {
                for (int gx = 28; gx <= 58; gx++)
                {
                    int sq = gz * 100 + (99 - gx);
                    uint tileId = (gz >= 55 && gx >= 34 && gx <= 46) ? 191u : 150u;
                    floors.Add(new PreviewFloor(sq, tileId, FalloutGrid.SquareCenter(sq) - origin));
                }
            }

            PreviewObject MakeObj(int offset, int tile, int pid, PreviewKind kind)
            {
                var src = new MapObject($"o:{offset}", offset, 0, 0, 0,
                    new ObjectHeader(offset, tile, 0, 0, 0, 0, 0, 0, pid, 0, 0, pid, -1, 0, 0, 0, -1, -1),
                    0, 0, 0, null, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
                return new PreviewObject(src, kind, FalloutGrid.HexCenter(tile) - origin, false);
            }

            // Build a synthetic corrugated shack roof cluster matching KLAGRAZ.MAP's shack bounds X=[4.26..12.92], Z=[8.62..18.62]
            var roofSquares = new List<int>();
            for (int r = 59; r <= 63; r++)
                for (int c = 61; c <= 65; c++)
                    roofSquares.Add(r * 100 + c);
            var shackRoof = new KlamathRoofCluster(
                "KlaRoof_00",
                KlamathRoofStyle.CorrugatedShack,
                roofSquares.ToArray(),
                new HashSet<int>(roofSquares),
                4.26, 12.92, 8.62, 18.62,
                new GroundPoint(8.59, 13.62));

            var objs = new List<PreviewObject>
            {
                MakeObj(1, KlamathGrazingCatalog.TorrGuardTile, 0x0100001C, PreviewKind.Critter),
                MakeObj(2, 16099, KlamathCreatureCatalog.WeakBrahminPid, PreviewKind.Critter),
                MakeObj(3, KlamathGrazingCatalog.ShackCampfireTile, 0x02000264, PreviewKind.Scenery),
                MakeObj(4, 18738, 0x0200005A, PreviewKind.Scenery), // rock07 boulder mound out in woodland
            };

            string ScenArt(PreviewObject o) => o.Source.Header.Pid switch
            {
                0x02000264 => "woodfire.frm",
                0x0200005A => "rock07.frm",
                _ => ""
            };

            KlamathGrazingPlan plan = KlamathGrazingBuilder.Build(
                KlamathGrazingCatalog.GrazingMapId,
                floors, objs, new[] { shackRoof }, origin,
                id => id == 191 ? "edg5000.frm" : "edg2003.frm",
                ScenArt);

            Assert(plan.TileCount == floors.Count && plan.Indices.Length > 0 && plan.Shack != null);

            // Shack interior & doorway must sit strictly flat at Y ~ 0
            float shackCenterH = plan.SampleTerrainHeight(new GroundPoint(plan.Shack!.CenterX, plan.Shack.CenterZ));
            float doorwayH = plan.SampleTerrainHeight(FalloutGrid.HexCenter(KlamathGrazingCatalog.ShackDoorwayTile) - origin);
            Assert(MathF.Abs(shackCenterH) < 0.015f, $"Shack center height not flat: {shackCenterH}");
            Assert(MathF.Abs(doorwayH) < 0.015f, $"Shack doorway height not flat: {doorwayH}");

            // Woodland boulder mound lifts terrain naturally outside flat anchors
            float rockH = plan.SampleTerrainHeight(FalloutGrid.HexCenter(18738) - origin);
            Assert(rockH > 0.04f, $"Expected boulder mound lift > 0.04m, got {rockH}");

            // Torr guard post & Brahmin spawn hexes stay cleanly level
            float torrH = plan.SampleTerrainHeight(FalloutGrid.HexCenter(KlamathGrazingCatalog.TorrGuardTile) - origin);
            float brahminH = plan.SampleTerrainHeight(FalloutGrid.HexCenter(16099) - origin);
            Assert(MathF.Abs(torrH) < 0.02f && MathF.Abs(brahminH) < 0.02f);
        });
    }

    private static void Assert(bool condition, string? message = null)
    {
        if (!condition) throw new InvalidOperationException(message ?? "KlamathGrazingTests assertion failed.");
    }
}
