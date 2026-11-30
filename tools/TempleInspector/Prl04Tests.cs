using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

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

            // Wooden handcart (cart1.frm -> Classic Prop Pack FarmersWoodenWheelBarrow globally!) and loose shovel (PID 289)
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(240, 33554800, (2 << 24) | 369, 24527))?.AssetPath.EndsWith("Kla_Classic_WheelBarrow.glb", StringComparison.Ordinal) == true);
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

            // Temple of Trials Entrance (Map 126, artemple.map): cluster facade + braziers, keep NaturePresentation intact,
            // resolve cohesive Arroyo grove trees and verify pure-math walkable stair elevation & ray-picking!
            Assert(ArroyoSceneryCatalog.IsArroyoExteriorMap(126));
            Assert(ArroyoSceneryCatalog.ResolveSingle(126, MakeObj(400, 33555377, 33555388, 19523)) == null); // NaturePresentation untouched
            Assert(ArroyoSceneryCatalog.ResolveTempleEntranceTree(MakeObj(400, 33555377, 33555388, 19523))?.Category == ArroyoSceneryCategory.Tree);
            Assert(ArroyoSceneryCatalog.ResolveTempleEntranceRock(MakeObj(402, 33554522, 33554609, 21106))?.Category == ArroyoSceneryCategory.Rock);
            Assert(ArroyoSceneryCatalog.IsArroyoGroundRock(MakeObj(403, 19, 53, 21503, 5)));
            Assert(ArroyoSceneryCatalog.ResolveSingle(126, MakeObj(401, 33555374, 33555385, 21303))?.AssetPath.EndsWith("ArroyoSkullTotem.glb", StringComparison.Ordinal) == true);
            GroundPoint artOrigin = FalloutGrid.HexCenter(18492);
            var templeObjs = new[]
            {
                new PreviewObject(MakeObj(410, 33555792, 33555806, 13085), PreviewKind.Scenery, FalloutGrid.HexCenter(13085) - artOrigin, false),
                new PreviewObject(MakeObj(411, 33555797, 33555811, 17294), PreviewKind.Scenery, FalloutGrid.HexCenter(17294) - artOrigin, false),
                new PreviewObject(MakeObj(412, 33555798, 33555812, 17278), PreviewKind.Scenery, FalloutGrid.HexCenter(17278) - artOrigin, false),
            };
            ArroyoStructureCluster[] templeClusters = ArroyoSceneryCatalog.BuildStructures(126, templeObjs);
            Assert(templeClusters.Length == 1 && templeClusters[0].Id == "ArroyoTempleEntrance"
                && templeClusters[0].AssetPath.EndsWith("ArroyoTempleEntrance.glb", StringComparison.Ordinal)
                && templeClusters[0].MemberKeys.Length == 3);
            GroundPoint tAnchor = templeClusters[0].Center;
            GroundPoint plazaHex = FalloutGrid.HexCenter(18492) - artOrigin;
            GroundPoint canonicalStart = FalloutGrid.HexCenter(ArroyoTempleEntrance.CanonicalStartHex) - artOrigin;
            GroundPoint landingHex = FalloutGrid.HexCenter(16486) - artOrigin;
            GroundPoint doorwayExitHex = FalloutGrid.HexCenter(15686) - artOrigin;
            Assert(ArroyoTempleEntrance.SampleWalkableY(plazaHex, tAnchor) == 0f);
            float startY = ArroyoTempleEntrance.SampleWalkableY(canonicalStart, tAnchor);
            Assert(startY > 0.35f && startY < ArroyoTempleEntrance.LandingFloorY - 0.35f);
            Assert(Math.Abs(ArroyoTempleEntrance.SampleWalkableY(landingHex, tAnchor) - ArroyoTempleEntrance.LandingFloorY) < 0.01f);
            Assert(Math.Abs(ArroyoTempleEntrance.SampleWalkableY(doorwayExitHex, tAnchor) - ArroyoTempleEntrance.LandingFloorY) < 0.01f);
            Assert(ArroyoTempleEntrance.TryIntersectWalkableSurface(landingHex.X, ArroyoTempleEntrance.LandingFloorY + 5.0, landingHex.Z, 0.0, -1.0, 0.0, tAnchor, out GroundPoint hitLanding)
                && Math.Abs(hitLanding.X - landingHex.X) < 0.01 && Math.Abs(hitLanding.Z - landingHex.Z) < 0.01);
            Assert(ArroyoTempleEntrance.TryIntersectWalkableSurface(canonicalStart.X, startY + 5.0, canonicalStart.Z, 0.0, -1.0, 0.0, tAnchor, out GroundPoint hitStair)
                && Math.Abs(hitStair.X - canonicalStart.X) < 0.01 && Math.Abs(hitStair.Z - canonicalStart.Z) < 0.01);

            // Perimeter forest mask populates West/East/South/Ultrawide borders while keeping central plaza, Klint & Village exit clear
            Assert(ArroyoTempleEntrance.IsPerimeterForestZone(3200, 650));   // West forest flank
            Assert(ArroyoTempleEntrance.IsPerimeterForestZone(2750, 850));   // Far-west 21:9 ultrawide flank
            Assert(ArroyoTempleEntrance.IsPerimeterForestZone(4850, 600));   // East forest flank
            Assert(ArroyoTempleEntrance.IsPerimeterForestZone(5300, 450));   // Far-east 21:9 ultrawide flank
            Assert(ArroyoTempleEntrance.IsPerimeterForestZone(4450, 920));   // South-east woodland
            Assert(!ArroyoTempleEntrance.IsPerimeterForestZone(4064, 476));  // Central sandy plaza (EnteringTile 18492)
            Assert(!ArroyoTempleEntrance.IsPerimeterForestZone(4048, 680));  // Klint clearing
            Assert(!ArroyoTempleEntrance.IsPerimeterForestZone(3845, 848));  // SW Arroyo Village exit clearing
            Assert(!ArroyoTempleEntrance.IsPerimeterForestZone(3400, 280));  // Behind west rock cliff face

            // Canonical artemple.int New Game entry: TempleTravel.Entry() places Chosen One on hex 17488, rot 5 (mid-stairs)
            MapDocument rawTemple = WorldTests.Map(126, 3);
            MapDocument canonicalTemple = rawTemple with
            {
                Prefix = rawTemple.Prefix with
                {
                    Header = rawTemple.Prefix.Header with { ScriptIndex = WorldSession.ArTempleMapScriptIndex, EnteringTile = 18492, EnteringRotation = 2 }
                }
            };
            var templeTravel = new TempleTravel(canonicalTemple, DoorSession.FromMap(canonicalTemple));
            Assert(templeTravel.Location == new ActorLocation(126, 0, ArroyoTempleEntrance.CanonicalStartHex, ArroyoTempleEntrance.CanonicalStartRotation));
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

            // Garment casting: Elder & Hakunin wear hooded MonkRobe; Arroyo men wear Cameron outfit; women wear Cameron pants + top
            Assert(elder!.Garment == NpcGarmentKind.MonkRobe && hakunin!.Garment == NpcGarmentKind.MonkRobe);
            Assert(mynoc!.Garment == NpcGarmentKind.ArroyoCameronMale && nagor!.Garment == NpcGarmentKind.ArroyoCameronMale);
            Assert(morlis!.Garment == NpcGarmentKind.ArroyoCameronFemaleTopPants);
            Assert(klint!.Garment == NpcGarmentKind.None); // Klint uses Cameron.glb directly
            ArroyoNpcSpec? maleVil = ArroyoNpcCatalog.Resolve(4, MakeCritter(10, ArroyoNpcCatalog.VillagerMalePid), "acvillgr.int");
            ArroyoNpcSpec? femaleVil = ArroyoNpcCatalog.Resolve(4, MakeCritter(11, ArroyoNpcCatalog.VillagerFemalePid), "acvillgr.int");
            Assert(maleVil is { Garment: NpcGarmentKind.ArroyoCameronMale } && femaleVil is { Garment: NpcGarmentKind.ArroyoCameronFemaleTopPants });
            Assert(ArroyoNpcCatalog.IsRobeCritterFid(0x0100001F) && ArroyoNpcCatalog.IsRobeCritterFid(0x01000063) && ArroyoNpcCatalog.IsRobeCritterFid(0x01000002));
            Assert(!ArroyoNpcCatalog.IsRobeCritterFid(0x01000003) && !ArroyoNpcCatalog.IsRobeCritterFid(0x0200001F));
        });

        check("PRL-04 ExitZoneMap covers multi-row exitgrd1..8 footprints and resolves interior zone clicks to front-row exit triggers", () =>
        {
            MapDocument map = WorldTests.Map(5, 4);
            MapObject tpl = map.ObjectLayers[0].Objects[0];
            // Build an enclosed southern corridor (walls on west/east edges, front row of exitgrd3 World Map exits across row 120,
            // plus solid bottom wall at row 126 so BFS from player at row 116 cannot loop around the sides).
            var objs = new List<MapObject>();
            int off = 1000;
            for (int r = 114; r <= 126; r++)
            {
                foreach (int wallCol in new[] { 98, 108 })
                {
                    int wh = r * 200 + wallCol;
                    objs.Add(tpl with
                    {
                        Key = $"w:{wh}", Offset = off++, Inventory = Array.Empty<InventoryEntry>(),
                        Header = tpl.Header with { Pid = 0x03000001, Fid = 0x03000001, Tile = wh, Elevation = 0, Flags = 0 },
                        State = new Dictionary<string, int>()
                    });
                }
            }
            for (int c = 98; c <= 108; c++)
            {
                int wh = 126 * 200 + c;
                objs.Add(tpl with
                {
                    Key = $"wb:{wh}", Offset = off++, Inventory = Array.Empty<InventoryEntry>(),
                    Header = tpl.Header with { Pid = 0x03000001, Fid = 0x03000001, Tile = wh, Elevation = 0, Flags = 0 },
                    State = new Dictionary<string, int>()
                });
            }
            for (int c = 99; c <= 107; c++)
            {
                int hex = 120 * 200 + c;
                // Mix destinationMap = -1 (arbridge flanks) and -2 (arbridge center) just like real Fallout 2 arbridge.map!
                int dm = c <= 101 || c >= 105 ? -1 : TempleTravel.WorldMapDestination;
                objs.Add(tpl with
                {
                    Key = $"wm:{hex}",
                    Offset = off++,
                    Inventory = Array.Empty<InventoryEntry>(),
                    Header = tpl.Header with { Pid = 0x05000012, Fid = 0x05000013, Tile = hex, Elevation = 0, Flags = 0 },
                    State = new Dictionary<string, int> { ["destinationMap"] = dm, ["destinationElevation"] = 0, ["destinationTile"] = -1, ["destinationRotation"] = 0 }
                });
            }
            MapDocument synthetic = map with { ObjectLayers = new[] { map.ObjectLayers[0] with { Objects = objs.ToArray() } } };
            PreviewLayout layout = PreviewLayout.Create(synthetic, 0);
            HexNavigation nav = HexNavigation.FromMap(synthetic, 0);
            var travel = new TempleTravel(synthetic, DoorSession.FromMap(synthetic));
            Assert(travel.InspectExitAt(0, 120 * 200 + 100).Status == ExitStatus.WorldMap);
            Assert(travel.InspectExitAt(0, 120 * 200 + 103).Status == ExitStatus.WorldMap);
            ExitZoneMap zoneMap = ExitZoneMap.Build(layout, nav, _ => true);

            Assert(zoneMap.Polygons.Count == 9 && zoneMap.Polygons.All(p => p.IsWorldMap));
            // Multi-row exitgrd3 (32x96 extending 83px downward) covers hexes strictly behind the front exit row (row > 120)!
            int frontHex = 120 * 200 + 103;
            int deeperHex = zoneMap.AllZoneHexes.First(h => h / 200 >= 122 && !nav.IsExit(h));
            Assert(zoneMap.ContainsHex(frontHex) && zoneMap.ContainsHex(deeperHex));
            // BFS from player above the band stops at row 120 (StopAtExits), so deeperHex is unreachable directly
            // until ExitZoneMap resolves it cleanly to the closest front-row exit hex!
            int playerHex = 116 * 200 + 103;
            HexReachability reach = nav.ReachableFrom(playerHex);
            Assert(reach.Distance(frontHex) >= 0 && reach.Distance(deeperHex) < 0);
            int? resolved = zoneMap.ResolveWalkableExitTarget(deeperHex, nav, reach);
            Assert(resolved is int rHex && nav.IsExit(rHex) && reach.Distance(rHex) >= 0 && FalloutGrid.Distance(rHex, deeperHex) <= 5);
        });

        check("PRL-04 ExitZoneMap resolves straight-line front exit without looping around open-sided or wide exit strips", () =>
        {
            MapDocument map = WorldTests.Map(9, 4);
            MapObject tpl = map.ObjectLayers[0].Objects[0];
            var objs = new List<MapObject>();
            // Open-sided 15-hex-wide multi-row exit band (NO side walls, like Klamath Downtown!):
            // Front row of exitgrd3 World Map anchors at row 120, cols 90..104; a blocked rock sits at an interior back hex.
            int nextId = 50000;
            for (int col = 90; col <= 104; col++)
            {
                objs.Add(tpl with
                {
                    Key = $"open-exit-{col}",
                    Offset = nextId++,
                    Inventory = Array.Empty<InventoryEntry>(),
                    Header = tpl.Header with { Pid = 0x05000012, Fid = 0x05000013, Tile = 120 * 200 + col, Elevation = 0, Flags = 0 },
                    State = new Dictionary<string, int> { ["destinationMap"] = -2, ["destinationElevation"] = 0, ["destinationTile"] = -1, ["destinationRotation"] = 0 }
                });
            }
            // Also place a SEPARATE destination exit (Map 10) at row 115 cols 95..99 to verify we NEVER cross a foreign exit!
            for (int col = 95; col <= 99; col++)
            {
                objs.Add(tpl with
                {
                    Key = $"foreign-exit-{col}",
                    Offset = nextId++,
                    Inventory = Array.Empty<InventoryEntry>(),
                    Header = tpl.Header with { Pid = 0x05000010, Fid = 0x05000011, Tile = 115 * 200 + col, Elevation = 0, Flags = 0 },
                    State = new Dictionary<string, int> { ["destinationMap"] = 10, ["destinationElevation"] = 0, ["destinationTile"] = -1, ["destinationRotation"] = 0 }
                });
            }
            int blockedBackHex = 122 * 200 + 97;
            objs.Add(tpl with
            {
                Key = "back-rock",
                Offset = nextId++,
                Inventory = Array.Empty<InventoryEntry>(),
                Header = tpl.Header with { Pid = 0x02000001, Fid = 0x02000001, Tile = blockedBackHex, Elevation = 0, Flags = 0 },
                State = new Dictionary<string, int>()
            });

            MapDocument synthetic = map with { ObjectLayers = new[] { map.ObjectLayers[0] with { Objects = objs.ToArray() } } };
            PreviewLayout layout = PreviewLayout.Create(synthetic, 0);
            HexNavigation nav = HexNavigation.FromMap(synthetic, 0);
            ExitZoneMap zoneMap = ExitZoneMap.Build(layout, nav, _ => true);

            // 1) Open-sided back-row click directly behind the middle of the strip (col 97, row 123):
            //    StopAtExits BFS CAN reach it by looping around col 89 or col 105 (~16+ steps!),
            //    but ResolveWalkableExitTarget must resolve straight to row 120 col 97 (4 steps, ZERO detour!).
            int player = 116 * 200 + 97;
            int backClick = 123 * 200 + 97;
            HexReachability reach = nav.ReachableFrom(player);
            Assert(zoneMap.ContainsHex(backClick) && reach.Distance(backClick) >= 12);
            int? straightTarget = zoneMap.ResolveWalkableExitTarget(backClick, nav, reach);
            Assert(straightTarget is int st && reach.Distance(st) == 4 && st / 200 == 120);

            // 2) Unwalkable rock inside the painted exit quad (row 122, col 97): must still resolve straight to row 120 (4 steps)!
            Assert(zoneMap.ContainsHex(blockedBackHex) && !nav.Walkable(blockedBackHex));
            int? rockTarget = zoneMap.ResolveWalkableExitTarget(blockedBackHex, nav, reach);
            Assert(rockTarget is int rt && reach.Distance(rt) == 4 && rt / 200 == 120);

            // 3) Clicking far end of the same strip at an angle from close to the front row must walk straight into the band
            //    instead of skirting parallel along the entire exit strip!
            int nearEast = 119 * 200 + 104;
            HexReachability reachNear = nav.ReachableFrom(nearEast);
            int farWestClick = 120 * 200 + 90;
            int? angledTarget = zoneMap.ResolveWalkableExitTarget(farWestClick, nav, reachNear);
            Assert(angledTarget is int at && reachNear.Distance(at) <= 2);

            // 4) Foreign exit isolation: player above Map 10 strip (row 112, col 97) clicking Map -2 strip (row 120, col 97)
            //    must route AROUND Map 10's exit anchors and NEVER produce a route crossing any Map 10 exit marker!
            int aboveForeign = 112 * 200 + 97;
            HexReachability reachAbove = nav.ReachableFrom(aboveForeign);
            int? aroundForeign = zoneMap.ResolveWalkableExitTarget(120 * 200 + 97, nav, reachAbove);
            Assert(aroundForeign.HasValue && reachAbove.Distance(aroundForeign.Value) >= 0);
            int[] pathAround = reachAbove.PathTo(aroundForeign!.Value);
            Assert(pathAround.All(h => !nav.IsExit(h) || h == aroundForeign.Value));
            Assert(zoneMap.TryGetZone(aroundForeign.Value, out var afZone) && afZone.DestinationMap == -2);
        });

        check("PRL-04 WorldSession.DebugTeleport loads any catalog map, validates walkable landing hex and preserves session", () =>
        {
            var maps = new Dictionary<int, MapDocument>
            {
                [3] = WorldTests.Map(3, 4),
                [4] = WorldTests.Map(4, 5),
                [9] = WorldTests.Map(9, 4)
            };
            var session = new WorldSession(id => maps[id], new[] { 3, 4 }, initialMap: 3);
            Assert(session.CurrentMap == 3);
            // Teleport directly to a map outside initial allowed list (Map 9) at custom hex!
            ActorLocation? jumped = session.DebugTeleport(9, elevation: 0, hex: 20105, rotation: 3);
            Assert(jumped is { Map: 9, Elevation: 0, Hex: 20105, Rotation: 3 });
            Assert(session.CurrentMap == 9 && session.Location == jumped);
            // Teleport to Map 4 default entry
            ActorLocation? back = session.DebugTeleport(4);
            Assert(back is { Map: 4, Elevation: 0 } && session.CurrentMap == 4);
            // Missing map returns null cleanly without altering CurrentMap
            Assert(session.DebugTeleport(999) == null && session.CurrentMap == 4);
        });

        check("PRL-04 WorldSession.DebugTeleport resolves canonical intra-map exit entry on non-default elevations", () =>
        {
            string rpuDir = @"D:\Dev\FalloutReference\Fallout2RestorationProject\fallout2\Fallout 2 English";
            if (!Directory.Exists(rpuDir)) return;
            var gd = new GameData(rpuDir);
            var catalog = new MapCatalog(gd.Read("data/maps.txt"));
            var session = new WorldSession(id => catalog.Load(gd, id), new[] { 3, 4, 5, 35, 126 }, initialMap: 3);
            // Elev 1 & Elev 2 must land on real staircase entries (29096 & 25114), NEVER on Elev 0's void tile 28906!
            ActorLocation? e1 = session.DebugTeleport(3, elevation: 1);
            Assert(e1 is { Map: 3, Elevation: 1, Hex: 29096, Rotation: 5 });
            ActorLocation? e2 = session.DebugTeleport(3, elevation: 2);
            Assert(e2 is { Map: 3, Elevation: 2, Hex: 25114, Rotation: 5 });
            // Auto elevation on other maps lands inside playable bounds on their real entry hex
            ActorLocation? bridge = session.DebugTeleport(5);
            Assert(bridge is { Map: 5, Elevation: 0 } && bridge.Hex > 0);
        });

        check("PRL-04 AmbientAudioCatalog footstep gait modulation differentiates walk, run and sneak", () =>
        {
            var walk = AmbientAudioCatalog.Footstep(TerrainAudioSurface.Dirt, 0, _ => true, running: false, sneaking: false);
            var run = AmbientAudioCatalog.Footstep(TerrainAudioSurface.Dirt, 0, _ => true, running: true, sneaking: false);
            var sneak = AmbientAudioCatalog.Footstep(TerrainAudioSurface.Dirt, 0, _ => true, running: false, sneaking: true);
            Assert(walk.Path != null && run.VolumeDb > walk.VolumeDb && sneak.VolumeDb < walk.VolumeDb);
            Assert(run.PitchScale > walk.PitchScale && sneak.PitchScale < walk.PitchScale);
        });

        check("PRL-04 WorldSession.InspectExitAt and UseExitAt transition cleanly from non-anchor exit zone hex", () =>
        {
            var maps = new Dictionary<int, MapDocument>
            {
                [4] = WorldTests.Map(4, 5),
                [5] = WorldTests.Map(5, 4)
            };
            var session = new WorldSession(id => maps[id], new[] { 4, 5 }, initialMap: 4);
            // WorldTests.Map(4, 5) has an exit marker to Map 5 on elevation 0; find its anchor hex and a neighbor.
            int anchorHex = maps[4].ObjectLayers[0].Objects
                .First(o => ((o.Header.Pid >> 24) & 0xFF) == 5 && o.State.TryGetValue("destinationMap", out int dm) && dm == 5)
                .Header.Tile;
            int nearbyHex = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(anchorHex, d))
                .First(h => h.HasValue && h.Value != anchorHex)!.Value;
            session.Current.Travel.Arrive(new(4, 0, nearbyHex, 0));
            // Player is NOT on anchorHex itself, yet InspectExitAt/UseExitAt with the zone's anchorHex triggers travel!
            Assert(session.InspectExit(moving: false).Status == ExitStatus.NoExit);
            Assert(session.InspectExitAt(0, anchorHex, moving: false).Status == ExitStatus.Ready);
            ExitOption used = session.UseExitAt(0, anchorHex, moving: false);
            Assert(used.Status == ExitStatus.Ready && session.CurrentMap == 5);
        });

        check("PRL-04 Arroyo Village revamp maps authentic firepit/beds/bowls/hay, keeps barrel clear of trough, and nudges wall-clipping yurt props", () =>
        {
            MapObject template = WorldTests.Map(3, 4).ObjectLayers[0].Objects[0];
            MapObject MakeObj(int offset, int pid, int fid, int tile) => template with
            {
                Key = "syn:" + offset,
                Offset = offset,
                Subtype = 5,
                Inventory = Array.Empty<InventoryEntry>(),
                Header = template.Header with { Tile = tile, Pid = pid, Fid = fid, Sid = -1, ScriptIndex = -1 }
            };

            // Authentic village revamp mappings
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(1, 33555044, (2 << 24) | 622, 20516)) is { Category: ArroyoSceneryCategory.Campfire, EmitWarmLight: true } fireSpec
                && fireSpec.AssetPath == KlamathSceneryCatalog.Fo4CampfireAsset);
            ArroyoPropSpec? bed1 = ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(2, 33555380, (2 << 24) | 959, 13709));
            ArroyoPropSpec? bed2 = ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(3, 33555381, (2 << 24) | 960, 18914));
            Assert(bed1 != null && bed2 != null
                && bed1.AssetPath.EndsWith("ArroyoTribalBed.glb", StringComparison.Ordinal)
                && bed2.AssetPath.EndsWith("ArroyoTribalBed.glb", StringComparison.Ordinal)
                && MathF.Abs(bed2.ExtraYawRadians - bed1.ExtraYawRadians - MathF.PI * 0.5f) < 0.01f);
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(4, 33554640, (2 << 24) | 15, 27506))?.AssetPath.EndsWith("ArroyoGroundBedroll.glb", StringComparison.Ordinal) == true);
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(5, 33554795, (2 << 24) | 364, 25522))?.AssetPath.EndsWith("V13_MortarPestle.glb", StringComparison.Ordinal) == true);
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(6, 33554796, (2 << 24) | 365, 22284))?.AssetPath.EndsWith("ArroyoShallowBowl.glb", StringComparison.Ordinal) == true);
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(7, 33555682, (2 << 24) | 1261, 13052))?.AssetPath.EndsWith("ArroyoHayPile.glb", StringComparison.Ordinal) == true);
            Assert(ArroyoSceneryCatalog.ResolveSingle(4, MakeObj(9, 33555372, (2 << 24) | 951, 22891))?.AssetPath.EndsWith("ArroyoSkullTotem.glb", StringComparison.Ordinal) == true);
            Assert(ArroyoSceneryCatalog.IsYurtAccessory(MakeObj(8, 33554816, (2 << 24) | 386, 25121))); // ypole1.frm

            // Brahmin corral water trough + water barrel must have >= 0.50m edge-to-edge clearance (zero overlap!)
            var (tPos, tW, bPos, bW) = ArroyoSceneryCatalog.BrahminCorralTroughAndBarrel();
            double centerDist = Math.Sqrt((tPos.X - bPos.X) * (tPos.X - bPos.X) + (tPos.Z - bPos.Z) * (tPos.Z - bPos.Z));
            Assert(centerDist - (tW * 0.5 + bW * 0.5) >= 0.50);

            // Yurt clearance nudges exterior wall-clipping pots outward and interior corner shelves/chests inward
            var sideYurt = new ArroyoStructureCluster(
                "ArroyoYurt_4_5", ArroyoSceneryCategory.Yurt, "res://Assets/Arroyo/Overhaul/ArroyoLodgeOpenSide.glb",
                "Tenda", new GroundPoint(27.28, 12.50), 7.31f, 10.25f, 0f, 1, Array.Empty<string>());
            // Exterior South-wall pot (hex 23886 rel=(-0.43, +5.00)) pushed cleanly outside South canvas (dz >= 5.20 + 0.50)
            GroundPoint extPot = ArroyoSceneryCatalog.ComputeYurtClearancePosition(new GroundPoint(26.85, 17.50), 0.28f, 0.28f, new[] { sideYurt });
            Assert(extPot.Z - sideYurt.Center.Z >= 5.65);
            // Exterior West-wall pot (hex 22890 rel=(-3.90, 0.00)) pushed cleanly outside West canvas (dx <= -4.45)
            GroundPoint extPotW = ArroyoSceneryCatalog.ComputeYurtClearancePosition(new GroundPoint(23.38, 12.50), 0.22f, 0.22f, new[] { sideYurt });
            Assert(extPotW.X - sideYurt.Center.X <= -4.45);
            // Interior corner shelf (hex 22483 rel=(+2.17, -2.50)) nudged inward from East/North corner
            GroundPoint intShelf = ArroyoSceneryCatalog.ComputeYurtClearancePosition(new GroundPoint(29.44, 10.00), 0.24f, 0.74f, new[] { sideYurt });
            Assert(intShelf.X < 29.44 && intShelf.Z > 10.00);
        });

        check("KLA-001 KlamathTerrainBuilder classifies 5 urban layers and extracts connected building roof clusters", () =>
        {
            Assert(KlamathTerrainBuilder.ClassifyFloorArt("road05.frm") == KlamathTerrainLayer.Asphalt);
            Assert(KlamathTerrainBuilder.ClassifyFloorArt("curb16.frm") == KlamathTerrainLayer.Sidewalk);
            Assert(KlamathTerrainBuilder.ClassifyFloorArt("gar2002.frm") == KlamathTerrainLayer.Garden);
            Assert(KlamathTerrainBuilder.ClassifyFloorArt("tp159.frm") == KlamathTerrainLayer.WoodInterior);
            Assert(KlamathTerrainBuilder.ClassifyFloorArt("edg5000.frm") == KlamathTerrainLayer.Dirt);
            Assert(KlamathTerrainBuilder.ClassifyRoofArt("grof025.frm") == KlamathRoofStyle.FlatWoodMetal);
            Assert(KlamathTerrainBuilder.ClassifyRoofArt("plk1000.frm") == KlamathRoofStyle.CorrugatedShack);
            Assert(KlamathTerrainBuilder.ClassifyRoofArt("enfl047.frm") == KlamathRoofStyle.FlatTar);

            var tiles = new SquareTile[10000];
            for (int i = 0; i < tiles.Length; i++) tiles[i] = new SquareTile(0x00010001);
            var floors = new System.Collections.Generic.List<PreviewFloor>();
            for (int r = 40; r < 44; r++)
            {
                for (int c = 40; c < 44; c++)
                {
                    int sq = r * 100 + c;
                    ushort fid = (r == 40) ? (ushort)2 : (ushort)3; // 2=road, 3=tp wood
                    ushort rid = (r is >= 41 and <= 42 && c is >= 41 and <= 42) ? (ushort)4 : (ushort)1; // 4=grof roof
                    uint raw = ((uint)rid << 16) | fid;
                    tiles[sq] = new SquareTile(raw);
                    floors.Add(new PreviewFloor(sq, raw, FalloutGrid.SquareCenter(sq)));
                }
            }
            var layer = new MapLayer(0, tiles);
            KlamathTerrainPlan plan = KlamathTerrainBuilder.Build(9, layer, floors, new GroundPoint(0, 0), id => id switch
            {
                2 => "road01.frm",
                3 => "tp159.frm",
                4 => "grof025.frm",
                _ => "edg5000.frm"
            });
            Assert(plan.TileCount == 16 && plan.RoofTileCount == 4 && plan.RoofClusters.Length == 1);
            Assert(plan.RoofClusters[0].Style == KlamathRoofStyle.FlatWoodMetal);
            Assert(plan.RoofClusters[0].ContainsPoint(plan.RoofClusters[0].Center, new GroundPoint(0, 0)));
        });

        check("KLA-001 KlamathWallBuilder & KlamathSceneryCatalog filter lintels, build continuous dual-sided runs, narrow windows, doors, corners, and map all 11 signs", () =>
        {
            Assert(KlamathWallBuilder.IsOverheadLintelArt("nec108.frm") && KlamathWallBuilder.IsOverheadLintelArt("dorfrm1.frm"));
            Assert(KlamathWallBuilder.IsDoorJambArchArt("nec087.frm") && !KlamathWallBuilder.IsDoorJambArchArt("nec103.frm"));
            Assert(KlamathWallBuilder.ClassifyWallArt("nec108.frm") == KlamathWallStyle.Ignore);
            Assert(KlamathWallBuilder.ClassifyWallArt("nec053.frm") == KlamathWallStyle.RedBrick);
            Assert(KlamathWallBuilder.ClassifyWallArt("nec162.frm") == KlamathWallStyle.RedBrick && KlamathWallBuilder.IsWindowArt("nec162.frm"));
            Assert(KlamathWallBuilder.ClassifyWallArt("nec096.frm") == KlamathWallStyle.InteriorPlaster);
            Assert(KlamathWallBuilder.ClassifyWallArt("nec078.frm") == KlamathWallStyle.InteriorPlaster);
            Assert(KlamathWallBuilder.ClassifyWallArt("nec014.frm") == KlamathWallStyle.DarkArtDeco);
            Assert(KlamathWallBuilder.ClassifyWallArt("nec130.frm") == KlamathWallStyle.DarkRuin);
            Assert(KlamathWallBuilder.ClassifyWallArt("nec146.frm") == KlamathWallStyle.DarkWindow && KlamathWallBuilder.IsWindowArt("nec146.frm"));
            Assert(KlamathWallBuilder.ClassifyWallArt("jas1000.frm") == KlamathWallStyle.ShackCorrugated);
            Assert(KlamathWallBuilder.ClassifyWallArt("corn001.frm") == KlamathWallStyle.ShackCorrugated);
            Assert(KlamathWallBuilder.ClassifyWallArt("cnx1002.frm") == KlamathWallStyle.CinderColumn);
            Assert(KlamathWallBuilder.ClassifyWallArt("gizw001.frm") == KlamathWallStyle.ShackMetal);
            Assert(KlamathWallBuilder.ClassifyWallArt("jds2000.frm") == KlamathWallStyle.ShackMetal);
            Assert(KlamathWallBuilder.ClassifyWallArt("fen7001.frm") == KlamathWallStyle.CorralFence);
            Assert(KlamathWallBuilder.ClassifyWallArt("block.frm") == KlamathWallStyle.Ignore);
            Assert(KlamathTerrainBuilder.IsEmptyOrRuinTrimRoofArt("fom1000.frm") && KlamathTerrainBuilder.IsEmptyOrRuinTrimRoofArt("tp040.frm"));
            Assert(!KlamathTerrainBuilder.IsEmptyOrRuinTrimRoofArt("grof025.frm") && !KlamathTerrainBuilder.IsEmptyOrRuinTrimRoofArt("tp107.frm"));
            Assert(KlamathTerrainBuilder.ClassifyFloorArt("carpt17.frm") == KlamathTerrainLayer.Dirt);

            // Verify all 12 exclusive Klamath signage/poster FRMs (including ripsign2.frm!) resolve cleanly
            foreach (string frm in new[] { "bucksign.frm", "klasign2.frm", "klasign3.frm", "vicsign.frm", "bladsign.frm", "posts.frm", "wantsign.frm", "girlp005.frm", "girlp011.frm", "girlp017.frm", "ripsign2.frm", "elvis.frm" })
            {
                KlamathPropSpec? spec = KlamathSceneryCatalog.TryResolveProp(frm, 100);
                Assert(spec != null && spec.Category == KlamathPropCategory.Signage && spec.AssetPath.StartsWith(KlamathSceneryCatalog.SignDir, StringComparison.Ordinal));
            }
            Assert(KlamathSceneryCatalog.TryResolveProp("book.frm", 13709)?.AssetPath.EndsWith("Kla_Item_FO4_Magazine.glb", StringComparison.Ordinal) == true);
            Assert(KlamathSceneryCatalog.TryResolveProp("sledge.frm", 14088)?.AssetPath.EndsWith("Kla_Item_FO4_Sledgehammer.glb", StringComparison.Ordinal) == true);
            Assert(KlamathSceneryCatalog.TryResolveProp("njunk4.frm", 19296)?.AssetPath.EndsWith("Kla_Prop_FO4_ScrapMetalPile.glb", StringComparison.Ordinal) == true);
            Assert(KlamathSceneryCatalog.TryResolveProp("firehy.frm", 1)?.AssetPath.EndsWith("Kla_Classic_FireHydrant.glb", StringComparison.Ordinal) == true);
            Assert(KlamathSceneryCatalog.TryResolveProp("sstove1.frm", 1)?.AssetPath.EndsWith("Kla_V13_Stove01.glb", StringComparison.Ordinal) == true);
            Assert(KlamathSceneryCatalog.TryResolveProp("stop1.frm", 1)?.AssetPath.EndsWith("Kla_Prop_StopSign.glb", StringComparison.Ordinal) == true);

            // Verify continuous L-corner chaining, lintel exclusion, narrow window carving, synced doorway opening, and watertight corner joint
            MapObject tmpl = WorldTests.Map(3, 4).ObjectLayers[0].Objects[0];
            PreviewObject MkWall(int off, double x, double z) => new(tmpl with { Key = "w:" + off, Offset = off, Header = tmpl.Header with { Pid = (3 << 24) | off } }, PreviewKind.Wall, new GroundPoint(x, z), false);
            PreviewObject MkDoor(int off, double x, double z) => new(tmpl with { Key = "d:" + off, Offset = off, Subtype = 0, Header = tmpl.Header with { Pid = (2 << 24) | off } }, PreviewKind.Door, new GroundPoint(x, z), false);
            var objs = new[]
            {
                MkWall(1, -2.0, 0), MkWall(2, -1.0, 0), MkDoor(3, 0.0, 0), MkWall(4, 1.0, 0), MkWall(5, 2.0, 0), MkWall(9, 2.6, 0),
                MkWall(6, 0.0, 0), // overhead lintel nec108.frm — must be ignored!
                MkWall(7, 3.2, 1.0), MkWall(8, 3.2, 2.0) // perpendicular Z wall forming an L-corner at (3.2, 0)
            };
            KlamathWallPlan wplan = KlamathWallBuilder.Build(
                objs,
                o => o.Source.Offset switch { 6 => "nec108.frm", 5 => "nec162.frm", _ => "nec053.frm" },
                _ => "wdoor1.frm",
                o => o.Source.Offset is 7 or 8
                    ? new[] { new WallSegment(WallAxis.Z, new GroundPoint(3.2, o.Position.Z - 0.6), new GroundPoint(3.2, o.Position.Z + 0.6)) }
                    : new[] { new WallSegment(WallAxis.X, new GroundPoint(o.Position.X - 0.6, 0), new GroundPoint(o.Position.X + 0.6, 0)) });

            Assert(wplan.Runs.Length == 2);
            KlamathWallRun xRun = wplan.Runs.Single(r => r.Axis == WallAxis.X);
            Assert(xRun.PosFaceStyle == KlamathWallStyle.RedBrick);
            Assert(xRun.Openings.Any(o => o.Kind == KlamathOpeningKind.Door && Math.Abs(o.Width - KlamathWallBuilder.DoorOpeningWidth) < 0.01));
            Assert(xRun.Openings.Any(o => o.Kind == KlamathOpeningKind.Window && Math.Abs(o.Width - KlamathWallBuilder.NarrowWindowWidth) < 0.01));
            Assert(wplan.Doors.Length == 1 && wplan.Doors[0].Axis == WallAxis.X);
            Assert(wplan.Corners.Length == 1 && Math.Abs(wplan.Corners[0].Center.X - 3.2) < 0.05 && Math.Abs(wplan.Corners[0].Center.Z) < 0.05);
            Assert(wplan.CoveredWallKeys.Contains("w:6")); // lintel key still covered so provisional box is hidden
        });

        check("KLA-002 Klamath KitV2 trims roof overhangs, eliminates sideways ruin artifacts, and maps sculpted corners & hero modules", () =>
        {
            // 1. Eave & blast-border roof trim strips excluded so roofs never overflow 1.7-2.2m into streets
            foreach (string trim in new[] { "jrt1000.frm", "plk5000.frm", "plk6000.frm", "ruf3000.frm", "ruf4000.frm", "tp084.frm", "tp092.frm", "tp100.frm", "reserved.frm", "road02.frm" })
                Assert(KlamathTerrainBuilder.IsEmptyOrRuinTrimRoofArt(trim));
            foreach (string solid in new[] { "grof025.frm", "enfl045.frm", "plk1000.frm", "ruf1000.frm", "tp107.frm" })
                Assert(!KlamathTerrainBuilder.IsEmptyOrRuinTrimRoofArt(solid));

            // 2. nec091 interior lintel & KitV2 corner/opening/ruin/parapet 2K asset mappings
            Assert(KlamathWallBuilder.IsOverheadLintelArt("nec091.frm"));
            Assert(KlamathWallBuilder.ClassifyCornerKind("nec040.frm") == KlamathCornerKind.Boss);
            Assert(KlamathWallBuilder.ClassifyCornerKind("nec043.frm") == KlamathCornerKind.Boss);
            Assert(KlamathWallBuilder.ClassifyCornerKind("nec044.frm") == KlamathCornerKind.Boss);
            Assert(KlamathWallBuilder.ClassifyCornerKind("necrn01.frm") == KlamathCornerKind.AtlasGlobe);
            Assert(KlamathWallBuilder.ClassifyCornerKind("necrn05.frm") == KlamathCornerKind.Fins);
            Assert(KlamathWallBuilder.ClassifyCornerKind("necrn09.frm") == KlamathCornerKind.TubeReactor);
            Assert(KlamathWallBuilder.ClassifyCornerKind("necrn13.frm") == KlamathCornerKind.RingCage);
            Assert(KlamathWallBuilder.ClassifyCornerKind("necrn17.frm") == KlamathCornerKind.BrassSlot);
            Assert(KlamathWallBuilder.ClassifyCornerKind("necrn19.frm") == KlamathCornerKind.BrassSlot);
            Assert(KlamathWallBuilder.ClassifyCornerKind("nec001.frm") == KlamathCornerKind.StoneBeetle);
            Assert(KlamathWallBuilder.ClassifyCornerKind("nec012.frm") == KlamathCornerKind.StackedQuoin);
            Assert(KlamathWallBuilder.ClassifyCornerKind("nec020.frm") == KlamathCornerKind.StackedQuoin);
            foreach (KlamathCornerKind ck in new[] {
                KlamathCornerKind.Boss, KlamathCornerKind.Fins, KlamathCornerKind.BrassSlot,
                KlamathCornerKind.StoneBeetle, KlamathCornerKind.StackedQuoin, KlamathCornerKind.BrickQuoin,
                KlamathCornerKind.ShackBolted, KlamathCornerKind.RingCage, KlamathCornerKind.AtlasGlobe, KlamathCornerKind.TubeReactor })
            {
                Assert(KlamathSceneryCatalog.CornerModuleAsset(ck)?.StartsWith(KlamathSceneryCatalog.KitV2Dir, StringComparison.Ordinal) == true);
            }
            Assert(KlamathSceneryCatalog.CornerModuleAsset(KlamathCornerKind.Plain) == null);
            Assert(KlamathSceneryCatalog.OpeningModuleAsset(KlamathOpeningKind.VicBulkheadDoor, false)?.EndsWith("Kla_V2_Vic_BulkheadDoorway.glb", StringComparison.Ordinal) == true);
            Assert(KlamathSceneryCatalog.OpeningModuleAsset(KlamathOpeningKind.VicShutterHatch, false)?.EndsWith("Kla_V2_Vic_ShutterWall.glb", StringComparison.Ordinal) == true);
            Assert(KlamathSceneryCatalog.OpeningModuleAsset(KlamathOpeningKind.Window, true)?.EndsWith("Kla_V2_Window_Brick2x6.glb", StringComparison.Ordinal) == true);
            Assert(KlamathSceneryCatalog.OpeningModuleAsset(KlamathOpeningKind.Window, false, 0)?.EndsWith("Kla_V2_Window_ArtDeco2x6_A.glb", StringComparison.Ordinal) == true);
            Assert(KlamathSceneryCatalog.OpeningModuleAsset(KlamathOpeningKind.Window, false, 1)?.EndsWith("Kla_V2_Window_ArtDeco2x6_B.glb", StringComparison.Ordinal) == true);
            Assert(KlamathSceneryCatalog.OpeningModuleAsset(KlamathOpeningKind.Window, false, 2)?.EndsWith("Kla_V2_Window_ArtDeco2x6_C.glb", StringComparison.Ordinal) == true);
            Assert(KlamathSceneryCatalog.RuinSlopeAsset(true, false).EndsWith("Kla_V2_Ruin_SlopeRight.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.RuinSlopeAsset(false, true).EndsWith("Kla_V2_Ruin_SlopeLeft.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.RuinSlopeAsset(true, false, 0).EndsWith("Kla_V2_Ruin_SlopeRight_A.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.RuinSlopeAsset(true, false, 1).EndsWith("Kla_V2_Ruin_SlopeRight_B.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.UpperBlastParapetVariantAsset(0).EndsWith("Kla_V2_UpperBlastParapet_A.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.UpperBlastParapetVariantAsset(3).EndsWith("Kla_V2_UpperBlastParapet_D.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.PilasterBronzeCofferAsset.StartsWith(KlamathSceneryCatalog.KitV2Dir, StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.VicIndustrialDoorAsset.StartsWith(KlamathSceneryCatalog.KitV2Dir, StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.DoorwayInteriorAsset.EndsWith("Kla_V2_Doorway_Interior.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.InteriorDecayAsset(KlamathInteriorDecayKind.WoodLathHeavy, 0).EndsWith("Kla_V2_Interior_LathWall_Heavy.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.InteriorDecayAsset(KlamathInteriorDecayKind.BrickSpall, 0).EndsWith("Kla_V2_Interior_BrickSpall.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.InteriorDecayAsset(KlamathInteriorDecayKind.BrickSpall, 1).EndsWith("Kla_V2_Interior_BrickSpall_B.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.InteriorDecayAsset(KlamathInteriorDecayKind.WoodLathSpall, 0).EndsWith("Kla_V2_Interior_LathSpall_A.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.InteriorDecayAsset(KlamathInteriorDecayKind.WoodLathSpall, 1).EndsWith("Kla_V2_Interior_LathSpall_B.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.InteriorDecayAsset(KlamathInteriorDecayKind.WoodLathSpall, 5).EndsWith("Kla_V2_Interior_LathSpall_F.glb", StringComparison.Ordinal));
            Assert(KlamathSceneryCatalog.OpeningModuleAsset(KlamathOpeningKind.InteriorWallHole, false)?.EndsWith("Kla_V2_Interior_WallHole.glb", StringComparison.Ordinal) == true);

            // 3. Multi-segment nec130 (Axis.X ruin with jagged base rubble) must NEVER emit a perpendicular Axis.Z sideways ruin!
            MapObject tmpl = WorldTests.Map(3, 4).ObjectLayers[0].Objects[0];
            var ruinObj = new PreviewObject(
                tmpl with { Key = "r:1", Offset = 1, Header = tmpl.Header with { Pid = (3 << 24) | 1 } },
                PreviewKind.Wall,
                new GroundPoint(0, 0),
                false);
            KlamathWallPlan rplan = KlamathWallBuilder.Build(
                new[] { ruinObj },
                _ => "nec130.frm",
                _ => "",
                _ => new[]
                {
                    new WallSegment(WallAxis.X, new GroundPoint(-0.7, 0), new GroundPoint(0.7, 0)),
                    new WallSegment(WallAxis.Z, new GroundPoint(0, -0.5), new GroundPoint(0, 0.5))
                });
            Assert(rplan.Ruins.Length == 1 && rplan.Ruins[0].Axis == WallAxis.X);

            // 4. Interior-facing window sprites (nec148..151, nec125..126) still carve windows while keeping unroofed ruin
            //    faces properly oriented (plaster facing inside, DarkArtDeco facing outside), never flipping walls inside-out!
            Assert(KlamathWallBuilder.ClassifyWallArt("NEC150b.frm") == KlamathWallStyle.InteriorPlaster && KlamathWallBuilder.IsWindowArt("NEC150b.frm"));
            Assert(KlamathWallBuilder.ClassifyWallArt("nec148.frm") == KlamathWallStyle.InteriorPlaster && KlamathWallBuilder.IsWindowArt("nec148.frm"));
            PreviewObject MkRuinWall(int off, double x, double z) => new(tmpl with { Key = "rw:" + off, Offset = off, Header = tmpl.Header with { Pid = (3 << 24) | off } }, PreviewKind.Wall, new GroundPoint(x, z), false);
            var northRuinObjs = new[] { MkRuinWall(10, -2.0, 20.0), MkRuinWall(11, -1.0, 20.0), MkRuinWall(12, 0.0, 20.0) };
            KlamathWallPlan nrPlan = KlamathWallBuilder.Build(
                northRuinObjs,
                o => o.Source.Offset == 11 ? "NEC150b.frm" : "nec078.frm",
                _ => "",
                o => new[] { new WallSegment(WallAxis.X, new GroundPoint(o.Position.X - 0.6, 20.0), new GroundPoint(o.Position.X + 0.6, 20.0)) });
            Assert(nrPlan.Runs.Length == 1);
            Assert(nrPlan.Runs[0].NegFaceStyle == KlamathWallStyle.DarkArtDeco && nrPlan.Runs[0].PosFaceStyle == KlamathWallStyle.InteriorPlaster);
            Assert(!nrPlan.Runs[0].NegIsInside && nrPlan.Runs[0].PosIsInside);
            Assert(nrPlan.Runs[0].Openings.Any(o => o.Kind == KlamathOpeningKind.Window));

            var eastRuinObjs = new[] { MkRuinWall(20, -20.0, 28.0), MkRuinWall(21, -20.0, 29.0), MkRuinWall(22, -20.0, 30.0) };
            KlamathWallPlan erPlan = KlamathWallBuilder.Build(
                eastRuinObjs,
                o => o.Source.Offset == 21 ? "nec148.frm" : "nec082.frm",
                _ => "",
                o => new[] { new WallSegment(WallAxis.Z, new GroundPoint(-20.0, o.Position.Z - 0.6), new GroundPoint(-20.0, o.Position.Z + 0.6)) });
            Assert(erPlan.Runs.Length == 1);
            Assert(erPlan.Runs[0].NegFaceStyle == KlamathWallStyle.InteriorPlaster && erPlan.Runs[0].PosFaceStyle == KlamathWallStyle.DarkArtDeco);
            Assert(erPlan.Runs[0].NegIsInside && !erPlan.Runs[0].PosIsInside);
            Assert(erPlan.Runs[0].Openings.Any(o => o.Kind == KlamathOpeningKind.Window));

            // 5. Unroofed collinear wall continuing from a ruined roof cluster edge (e.g. SW ruin West wall into KlaRoof_12)
            //    inherits interior (+X) vs exterior (-X) from the roof cluster boundary rather than flipping inside-out!
            var westRuinObjs = new[] { MkRuinWall(30, -75.4, -13.0), MkRuinWall(31, -75.4, -12.0), MkRuinWall(32, -75.4, -10.0) };
            var ruinRoof = new KlamathRoofCluster("KlaRoof_Test", KlamathRoofStyle.RuinedRoof, Array.Empty<int>(), new HashSet<int>(), -75.42, -68.49, -9.38, -3.38, new GroundPoint(-72.0, -6.4));
            KlamathWallPlan wrPlan = KlamathWallBuilder.Build(
                westRuinObjs,
                _ => "nec085.frm",
                _ => "",
                o => new[] { new WallSegment(WallAxis.Z, new GroundPoint(-75.43, o.Position.Z - 0.6), new GroundPoint(-75.43, o.Position.Z + 0.6)) },
                new[] { ruinRoof });
            Assert(wrPlan.Runs.Length == 1);
            Assert(wrPlan.Runs[0].NegFaceStyle == KlamathWallStyle.DarkArtDeco && wrPlan.Runs[0].PosFaceStyle == KlamathWallStyle.InteriorPlaster);
            Assert(!wrPlan.Runs[0].NegIsInside && wrPlan.Runs[0].PosIsInside);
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
