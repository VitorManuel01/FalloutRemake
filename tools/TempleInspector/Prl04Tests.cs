using System;
using System.IO;
using System.Linq;
using System.Text;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

internal static class Prl04Tests
{
    public static void Run(Action<string, Action> check)
    {
        check("PRL-04 MapCatalog parses music and ambient_sfx (including space-separated Map 003 quirk) without breaking equality", () =>
        {
            string txt =
                "[Map 000]\nlookup_name=Plain\nmap_name=plain\n" +
                "[Map 001]\nlookup_name=Arroyo Caves\nmap_name=arcaves\nmusic=13CARVRN\nambient_sfx=water:40, animal:15 animal:10, pebble:5\n" +
                "[Map 002]\nlookup_name=Arroyo Village\nmap_name=arvillag\nmusic=17arroyo\nambient_sfx=gntlwin1:25, gntlwind:25, dogbark:20, gustwind:5\n";
            var catalog = new MapCatalog(new GameResource("data/maps.txt", "synthetic", Encoding.Latin1.GetBytes(txt)));
            Assert(catalog.Get(0) == new MapCatalogEntry(0, "Plain", "maps/plain.map"));
            Assert(catalog.Get(1).Music == "13carvrn" && catalog.Get(1).AmbientSfx?.Count == 4);
            Assert(catalog.Get(2).Music == "17arroyo" && catalog.Get(2).AmbientSfx?.Count == 4);
            Assert(AmbientAudioCatalog.MusicTrackForMap(2, catalog) == "17arroyo");
            Assert(AmbientAudioCatalog.MusicTrackForMap(4) == AmbientAudioCatalog.ArroyoMusic);
            Assert(AmbientAudioCatalog.MusicTrackForMap(3) == AmbientAudioCatalog.CavesMusic);
        });

        check("PRL-04 AmbientAudioCatalog picks weighted ambient SFX and resolves terrain footsteps and new creature prefixes", () =>
        {
            var pool = new[] { new MapAmbientSfx("gntlwind", 50), new MapAmbientSfx("dogbark", 50) };
            Assert(AmbientAudioCatalog.PickAmbientSfx(pool, 0.1) == "sound/sfx/gntlwind.acm");
            Assert(AmbientAudioCatalog.PickAmbientSfx(pool, 0.9) == "sound/sfx/dogbark.acm");
            Assert(AmbientAudioCatalog.PickAmbientSfx(pool, 0.1, p => p.Contains("dogbark")) == "sound/sfx/dogbark.acm");

            var (step0, pitch0, _) = AmbientAudioCatalog.Footstep(TerrainAudioSurface.WoodBridge, 0, _ => true);
            var (step1, pitch1, _) = AmbientAudioCatalog.Footstep(TerrainAudioSurface.Stone, 1, _ => true);
            Assert(step0 == "sound/sfx/footstep.acm" && step1 == "sound/sfx/footste1.acm" && pitch0 < pitch1);

            Assert(CombatSfxResolver.CritterPrefix(CombatSfxResolver.BrahminPid) == "mabrom");
            Assert(CombatSfxResolver.CritterPrefix(CombatSfxResolver.DogPid) == "maddog");
            Assert(CombatSfxResolver.CritterPrefix(CombatSfxResolver.SporePlantPid) == "mathng");
        });

        check("PRL-04 GameData resolves loose root sound/music/*.acm without altering DAT source priority", () =>
        {
            string dir = Path.Combine(Path.GetFullPath("work"), "prl04-music-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(dir, "sound", "music"));
                WriteEmptyDat(Path.Combine(dir, "master.dat"));
                WriteEmptyDat(Path.Combine(dir, "critter.dat"));
                byte[] acmStub = { 0x97, 0x28, 0x03, 0x01, 0x10, 0x00, 0x00, 0x00 };
                File.WriteAllBytes(Path.Combine(dir, "sound", "music", "17arroyo.acm"), acmStub);

                var data = new GameData(dir);
                Assert(data.HasMusic("17arroyo") && data.HasMusic("sound/music/17arroyo.acm") && !data.HasMusic("nonexistent"));
                Assert(data.ReadMusic("17arroyo").Bytes.SequenceEqual(acmStub));
                Assert(GameData.NormalizeMusicPath("03WRLDMP") == "sound/music/03wrldmp.acm");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        });

        check("PRL-04 ArroyoSceneryCatalog maps exterior landmarks, respects NaturePresentation, and clusters yurts and Great Bridge", () =>
        {
            MapObject template = WorldTests.Map(3, 4).ObjectLayers[0].Objects[0];
            MapObject MakeObj(int offset, int pid, int fid, int tile, int? subtype = 5) => template with
            {
                Key = "syn:" + offset,
                Offset = offset,
                Subtype = subtype,
                Inventory = Array.Empty<InventoryEntry>(),
                Header = template.Header with { Tile = tile, Pid = pid, Fid = fid, Sid = -1, ScriptIndex = -1 }
            };

            // Well (Vanilla well1.frm 0x0200017F & RPU well2.frm 0x020001C2), campfire, wooden fence, gate, corn, cactus, skull pole, cart in Arroyo Village (Map 4)
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(1, 33554815, 33554817, 22524))?.Category == ArroyoSceneryCategory.Well);
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(101, 33554882, 0x020001CC, 22524))?.Category == ArroyoSceneryCategory.Well);
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(2, 33555044, 33555054, 20516)) is { Category: ArroyoSceneryCategory.Campfire, EmitWarmLight: true });
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(3, 50331799, 50331977, 14060, null))?.Category == ArroyoSceneryCategory.Fence);
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(4, 33554519, 33554557, 15663, 0))?.Category == ArroyoSceneryCategory.FenceGate);
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(5, 33554801, 33554802, 18080))?.Category == ArroyoSceneryCategory.Crop);
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(6, 33555372, 33555383, 22891))?.Category == ArroyoSceneryCategory.TribalProp);

            // Must NOT override NaturePresentation rocks on Map 4 or Temple caves (Map 3)
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(7, 33554524, 33554611, 20000)) == null);
            Assert(ArroyoSceneryCatalog.ResolveSingle(3, MakeObj(8, 33555044, 33555054, 20000)) == null);

            // Cluster 1 yurt from combined ybk1* (965..970) and yar1* (1219..1224) wall segments
            var yurtObjs = Enumerable.Range(0, 6).Select(i =>
            {
                int tile = (70 + i / 3) * 200 + (108 + i % 3);
                MapObject src = MakeObj(100 + i, 50332572 + i, (3 << 24) | (965 + i), tile, null);
                return new PreviewObject(src, PreviewKind.Wall, FalloutGrid.HexCenter(tile), false);
            }).Concat(Enumerable.Range(0, 6).Select(i =>
            {
                int tile = (72 + i / 3) * 200 + (109 + i % 3);
                MapObject src = MakeObj(200 + i, 50332825 + i, (3 << 24) | (1219 + i), tile, null);
                return new PreviewObject(src, PreviewKind.Wall, FalloutGrid.HexCenter(tile), false);
            })).ToArray();
            ArroyoStructureCluster[] yurts = ArroyoSceneryCatalog.BuildStructures(4, yurtObjs);
            Assert(yurts.Length == 1 && yurts[0].Category == ArroyoSceneryCategory.Yurt && yurts[0].MemberKeys.Length == 12);
            // yar1* (FID 1219..1230) must use open side-entrance lodge (no wooden door!)
            Assert(yurts[0].AssetPath.EndsWith("ArroyoLodgeOpenSide.glb", StringComparison.Ordinal));
            Assert(Math.Abs(yurts[0].YawRadians) < 1e-4f);

            // yar2* (FID 1231..1242) must use open front-right lodge (no wooden door!)
            var yurtSeObjs = Enumerable.Range(0, 6).Select(i =>
            {
                int tile = (70 + i / 3) * 200 + (108 + i % 3);
                MapObject src = MakeObj(220 + i, 50332572 + i, (3 << 24) | (965 + i), tile, null);
                return new PreviewObject(src, PreviewKind.Wall, FalloutGrid.HexCenter(tile), false);
            }).Concat(Enumerable.Range(0, 6).Select(i =>
            {
                int tile = (72 + i / 3) * 200 + (109 + i % 3);
                MapObject src = MakeObj(230 + i, 50332837 + i, (3 << 24) | (1231 + i), tile, null);
                return new PreviewObject(src, PreviewKind.Wall, FalloutGrid.HexCenter(tile), false);
            })).ToArray();
            ArroyoStructureCluster[] yurtsSe = ArroyoSceneryCatalog.BuildStructures(4, yurtSeObjs);
            Assert(yurtsSe.Length == 1 && yurtsSe[0].AssetPath.Contains("ArroyoLodgeOpenEnd", StringComparison.Ordinal));

            // Wooden handcart (cart1.frm) and loose shovel (PID 289)
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(240, 33554800, (2 << 24) | 369, 24527))?.AssetPath.EndsWith("ArroyoWoodCart.glb", StringComparison.Ordinal) == true);
            Assert(ArroyoSceneryCatalog.IsArroyoGroundShovel(MakeObj(241, 289, (0 << 24) | 12, 24728, 5)));

            // Temple of Trials exit cave cliff assembly (mount01/02/07/08) on Map 4
            var cliffObjs = new[]
            {
                new PreviewObject(MakeObj(245, 33555123, (2 << 24) | 701, 7679), PreviewKind.Scenery, FalloutGrid.HexCenter(7679), false),
                new PreviewObject(MakeObj(246, 33555803, (2 << 24) | 1381, 8501), PreviewKind.Scenery, FalloutGrid.HexCenter(8501), false),
            };
            ArroyoStructureCluster[] cliffs = ArroyoSceneryCatalog.BuildStructures(4, cliffObjs);
            Assert(cliffs.Length == 1 && cliffs[0].Id == "ArroyoTempleExitCliff" && cliffs[0].AssetPath.EndsWith("ArroyoCaveEntrance.glb", StringComparison.Ordinal));

            // MapScrollBounds round-trip screen<->world math, viewport edge clamping & narrow-map centering
            GroundPoint sample = FalloutGrid.HexCenter(20517);
            var (sx, sy) = FalloutGrid.OriginalScreen(sample);
            GroundPoint back = MapScrollBounds.FromOriginalScreen(sx, sy);
            Assert(Math.Abs(back.X - sample.X) < 1e-6 && Math.Abs(back.Z - sample.Z) < 1e-6);

            var bounds = new MapScrollBounds(3200, 4656, -28, 1220, 387);
            GroundPoint farNW = bounds.ClampCameraFocus(new GroundPoint(-400, -400), sample, 23.0, 16.0 / 9.0);
            var (clampedX, clampedY) = FalloutGrid.OriginalScreen(new GroundPoint(farNW.X + sample.X, farNW.Z + sample.Z));
            double halfH = 23.0 * MapScrollBounds.PixelsPerOrthoUnit * 0.5;
            double halfW = halfH * (16.0 / 9.0);
            Assert(Math.Abs((clampedX - halfW) - bounds.VisibleMinX) < 0.01);
            Assert(Math.Abs((clampedY - halfH) - bounds.VisibleMinY) < 0.01);
            Assert(bounds.ContainsPlayableHex(20517) && !bounds.ContainsPlayableHex(0));

            // Narrow map (like arbridge) centers horizontally cleanly when viewport is wider than map
            var narrow = new MapScrollBounds(4016, 4112, 260, 1148, 156);
            GroundPoint panned = narrow.ClampCameraFocus(new GroundPoint(250, 0), sample, 23.0, 16.0 / 9.0);
            var (nx, _) = FalloutGrid.OriginalScreen(new GroundPoint(panned.X + sample.X, panned.Z + sample.Z));
            Assert(Math.Abs(nx - (narrow.VisibleMinX + narrow.VisibleMaxX) * 0.5) < 0.01);

            // Cluster Vault Dweller carved stone head monument (head1..3.frm) in Map 4
            var heads = new[]
            {
                new PreviewObject(MakeObj(250, 33555369, (2 << 24) | 948, 23704), PreviewKind.Scenery, FalloutGrid.HexCenter(23704), false),
                new PreviewObject(MakeObj(251, 33555370, (2 << 24) | 949, 23709), PreviewKind.Scenery, FalloutGrid.HexCenter(23709), false),
                new PreviewObject(MakeObj(252, 33555371, (2 << 24) | 950, 23700), PreviewKind.Scenery, FalloutGrid.HexCenter(23700), false),
            };
            ArroyoStructureCluster[] monument = ArroyoSceneryCatalog.BuildStructures(4, heads);
            Assert(monument.Length == 1 && monument[0].Id == "ArroyoVaultDwellerMonument" && monument[0].MemberKeys.Length == 3);

            // Cluster Great Bridge railing span in Map 5 (arbridge.map)
            var bridgeRails = Enumerable.Range(0, 12).Select(i =>
            {
                int tile = (102 + i * 2) * 200 + 107;
                MapObject src = MakeObj(300 + i, 50332849 + i, (3 << 24) | (1243 + i), tile, null);
                return new PreviewObject(src, PreviewKind.Wall, FalloutGrid.HexCenter(tile), false);
            }).ToArray();
            ArroyoStructureCluster[] bridge = ArroyoSceneryCatalog.BuildStructures(5, bridgeRails);
            Assert(bridge.Length == 1 && bridge[0].Category == ArroyoSceneryCategory.Bridge && bridge[0].RepeatSegments >= 2);
            Assert(bridge[0].AssetPath.EndsWith("ArroyoGreatBridge.glb", StringComparison.Ordinal));
            Assert(Math.Abs(bridge[0].YawRadians) < 1e-4f && Math.Abs(bridge[0].Center.X - (bridgeRails[0].Position.X + 1.30)) < 0.05);

            // ArroyoBridgeCanyon rim contours, deep abyss relief & exact 0-pixel-drift isometric camera-ray ledge projection
            Assert(!ArroyoBridgeCanyon.IsInsideCanyonBand(3872, 620)); // Mynoc stands flush on North rim
            Assert(ArroyoBridgeCanyon.IsInsideCanyonBand(4000, 780));  // Central gorge abyss under bridge
            Assert(!ArroyoBridgeCanyon.IsInsideCanyonBand(3840, 1124)); // South plateau dead tree flush at Y=0
            Assert(ArroyoBridgeCanyon.EvaluateCanyonElevation(3960, 760) < -10.0f); // Deep central chasm
            Assert(ArroyoBridgeCanyon.EvaluateCanyonElevation(3540, 745) is < -2.0f and > -4.5f); // West mid-cliff shelf
            GroundPoint origin = FalloutGrid.HexCenter(16686);
            GroundPoint eastSaguaroLocal = FalloutGrid.HexCenter(23500) - origin;
            var projected = ArroyoBridgeCanyon.ProjectPropToCanyonLedge(eastSaguaroLocal, origin, 33554496);
            Assert(projected.HasValue && projected.Value.TargetY < -4.0f);
            var (sxBefore, syBefore) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(23500));
            var (sxAfter, syAfterBase) = FalloutGrid.OriginalScreen(new GroundPoint(projected!.Value.ShiftedLocalPos.X + origin.X, projected.Value.ShiftedLocalPos.Z + origin.Z));
            double syAfterProjected = syAfterBase - projected.Value.TargetY * Math.Cos(Math.Atan(ArroyoBridgeCanyon.CameraPitchTan)) * MapScrollBounds.PixelsPerOrthoUnit;
            Assert(Math.Abs(sxAfter - sxBefore) < 0.05 && Math.Abs(syAfterProjected - syBefore) < 0.25);
        });

        check("PRL-04 ArroyoTerrainBuilder stitches seamless shared vertices, classifies biomes and carves Map 5 canyon chasm relief", () =>
        {
            Assert(ArroyoTerrainBuilder.ClassifyTileArt("edg5000.frm") == ArroyoTerrainLayer.Desert);
            Assert(ArroyoTerrainBuilder.ClassifyTileArt("road02.frm") == ArroyoTerrainLayer.Path);
            Assert(ArroyoTerrainBuilder.ClassifyTileArt("gar2001.frm") == ArroyoTerrainLayer.Garden);
            Assert(ArroyoTerrainBuilder.ClassifyTileArt("mnta00.frm") == ArroyoTerrainLayer.Rocky);
            Assert(ArroyoTerrainBuilder.ClassifyTileArt("head00.frm") == ArroyoTerrainLayer.Rocky);
            Assert(ArroyoTerrainBuilder.ClassifyTileArt("brda01.frm") == ArroyoTerrainLayer.Chasm);

            // Build a 6x6 Map 5 patch where the inner 4x4 is chasm (brda00) surrounded by a desert mesa rim (edg500)
            var floors = new System.Collections.Generic.List<PreviewFloor>();
            for (int r = 50; r < 56; r++)
            {
                for (int c = 50; c < 56; c++)
                {
                    int sq = r * 100 + c;
                    bool chasm = r is >= 51 and <= 54 && c is >= 51 and <= 54;
                    ushort raw = chasm ? (ushort)2 : (ushort)1;
                    floors.Add(new PreviewFloor(sq, raw, FalloutGrid.SquareCenter(sq)));
                }
            }
            ArroyoTerrainPlan plan = ArroyoTerrainBuilder.Build(
                5,
                floors,
                new GroundPoint(0, 0),
                id => id == 2 ? "brda00.frm" : "edg500.frm");

            Assert(plan.TileCount == 36 && plan.ChasmTileCount == 16);
            // 6x6 stitched cells share (7x7 = 49) vertices and emit 36*2*3 = 216 triangle indices
            Assert(plan.Positions.Length == 49 * 3 && plan.Indices.Length == 36 * 6);
            // Inner 3x3 chasm vertices sink below 0 while every mesa rim vertex stays flush at Y = 0
            Assert(plan.SunkenVertexCount == 9);
            float minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 1; i < plan.Positions.Length; i += 3)
            {
                minY = MathF.Min(minY, plan.Positions[i]);
                maxY = MathF.Max(maxY, plan.Positions[i]);
            }
            Assert(maxY == 0f && MathF.Abs(minY - ArroyoTerrainBuilder.ChasmDeepDepth) < 0.01f);
            // Splatmap marks chasm center strongly in alpha channel and SampleHeight reports sunken gorge elevation
            int centerGx = 99 - 52, centerGz = 52;
            Assert(plan.SplatRgba[(centerGz * 100 + centerGx) * 4 + 3] >= 200);
            Assert(plan.SampleHeight(FalloutGrid.SquareCenter(52 * 100 + 52)) < -2.0f);
            Assert(plan.SampleHeight(FalloutGrid.SquareCenter(50 * 100 + 50)) == 0f);
        });

        check("PRL-04 ArroyoNpcCatalog casts Arroyo humans (Elder/Hakunin/Mynoc/villagers), spears and vanilla Talking Heads", () =>
        {
            MapObject template = WorldTests.Map(3, 4).ObjectLayers[0].Objects[0];
            MapObject MakeCritter(int offset, int pid) => template with
            {
                Key = "npc:" + offset,
                Offset = offset,
                Inventory = Array.Empty<InventoryEntry>(),
                Header = template.Header with { Pid = pid }
            };

            ArroyoNpcSpec? elder = ArroyoNpcCatalog.Resolve(4, MakeCritter(1, ArroyoNpcCatalog.ElderPid), "ahelder.int");
            ArroyoNpcSpec? hakunin = ArroyoNpcCatalog.Resolve(4, MakeCritter(2, ArroyoNpcCatalog.HakuninPid), "ahhakun.int");
            ArroyoNpcSpec? mynoc = ArroyoNpcCatalog.Resolve(5, MakeCritter(3, ArroyoNpcCatalog.MynocPid), "acmynoc.int");
            ArroyoNpcSpec? nagor = ArroyoNpcCatalog.Resolve(4, MakeCritter(4, ArroyoNpcCatalog.VillagerMalePid), "acnagor.int");
            ArroyoNpcSpec? morlis = ArroyoNpcCatalog.Resolve(4, MakeCritter(5, ArroyoNpcCatalog.VillagerFemalePid), "acmorlis.int");
            ArroyoNpcSpec? klint = ArroyoNpcCatalog.Resolve(126, MakeCritter(6, ArroyoNpcCatalog.VillagerMalePid), "acklint.int");

            Assert(elder is { Role: ArroyoNpcRole.Elder, TalkingHeadPrefix: "elder", SpeechFolder: "elder", IsFemale: true });
            Assert(hakunin is { Role: ArroyoNpcRole.Hakunin, TalkingHeadPrefix: "hakun", SpeechFolder: "hakun", SupportsBarter: true });
            Assert(mynoc is { Role: ArroyoNpcRole.Mynoc, CarriesSpear: true, TalkingHeadPrefix: null, DialogMsgFile: "acmynoc.msg" });
            Assert(nagor is { Role: ArroyoNpcRole.Nagor, DialogMsgFile: "acnagor.msg" });
            Assert(morlis is { Role: ArroyoNpcRole.Morlis, IsFemale: true, DialogMsgFile: "acmorlis.msg" });
            Assert(klint is { Role: ArroyoNpcRole.Klint, CarriesSpear: true, DialogMsgFile: "acklint.msg" });
            // Must not claim non-human critters or Map 3 Temple actors
            Assert(ArroyoNpcCatalog.Resolve(4, MakeCritter(7, CombatSfxResolver.BrahminPid), "acbrahmn.int") == null);
            Assert(ArroyoNpcCatalog.Resolve(3, MakeCritter(8, ArroyoNpcCatalog.VillagerMalePid), "acvillgr.int") == null);
        });
    }

    private static void WriteEmptyDat(string path)
    {
        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        bw.Write(0); // file count
        bw.Write(4); // tree size
        bw.Write(12); // file size
    }

    private static void Assert(bool condition)
    {
        if (!condition) throw new InvalidOperationException("PRL-04 synthetic test assertion failed.");
    }
}
