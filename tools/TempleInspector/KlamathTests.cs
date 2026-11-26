using System.IO;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.TempleInspector;

/// <summary>KLA-001: the city.txt entrance parser of the Klamath audit.</summary>
internal static class KlamathTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    public static void Run(Action<string, Action> check)
    {
        check("KLA-001 city.txt entrances: only the asked area, state/position/lookup/start kept, comments dropped, a malformed line refused", () =>
        {
            const string city = "[Area 01]\nentrance_0=On,1,2,Arroyo Village,-1,-1,0\n"
                + "[Area 02]                ; Klamath\narea_name=Klamath\nentrance_0=On,309,203,Klamath Downtown,-1,-1,0 ; town\n"
                + "entrance_3=Off,292,315,Klamath Trapping Caves,0,14289,2\n[Area 03]\nentrance_0=On,5,5,Den Business,-1,-1,0\n";
            var e = KlamathAudit.Entrances(city, 2);
            Assert(e.Count == 2 && e[0] == new KlamathAudit.CityEntrance(0, true, 309, 203, "Klamath Downtown", -1, -1, 0)
                && e[1] == new KlamathAudit.CityEntrance(3, false, 292, 315, "Klamath Trapping Caves", 0, 14289, 2), "The Klamath entrances were not read as written.");
            Assert(KlamathAudit.Entrances(city, 9).Count == 0, "An absent area yielded entrances.");
            bool refused = false;
            try { KlamathAudit.Entrances("[Area 02]\nentrance_0=On,1,2,Klamath Downtown\n", 2); } catch (InvalidDataException) { refused = true; }
            Assert(refused, "A short entrance line was accepted.");
        });
        check("KLA-001 ladders: a ladder loads its map at the packed tile/rotation/elevation, map 0 stays on the map, scripted or far ones refuse, save/load keeps it", () =>
        {
            const int up = 0x02000101, down = 0x02000102, stairs = 0x02000103;
            static int Built(int tile, int rotation, int elevation) => tile | rotation << 26 | elevation << 29;
            var maps = new Dictionary<int, MapDocument>
            {
                [10] = Ladders(WorldTests.Map(10, 9), new[] { (down, 20300, 0, 11, Built(20501, 3, 0), -1), (down, 20900, 0, 11, Built(20501, 3, 0), 0x03000001) }, 0),
                [11] = Ladders(WorldTests.Map(11, 9), new[] { (up, 20500, 0, 10, Built(20302, 2, 0), -1), (down, 20502, 0, 0, Built(20701, 4, 1), -1),
                    (stairs, 20700, 1, 0, Built(20504, 0, 0), -1) }, 1),
                [9] = WorldTests.Map(9, 10),
            };
            var world = new WorldSession(id => maps[id], new[] { 9, 10, 11 }, 10);
            world.Current.Travel.Arrive(new(10, 0, 20700, 0));
            Assert(world.InspectLadder("map10:ladder0", false).Status == ExitStatus.NoExit, "A ladder far from the actor was usable.");
            world.Current.Travel.Arrive(new(10, 0, 20301, 0));
            Assert(world.Ladders.Count == 2, "The Mall ladders were not listed.");
            world.Current.Travel.Arrive(new(10, 0, 20901, 0));
            Assert(world.InspectLadder("map10:ladder1", false).Status == ExitStatus.Invalid, "A scripted ladder was usable.");
            world.Current.Travel.Arrive(new(10, 0, 20301, 0));
            Assert(world.InspectLadder("map10:ladder0", true).Status == ExitStatus.Busy, "A moving actor used a ladder.");
            var option = world.UseLadder("map10:ladder0", false);
            Assert(option.Status == ExitStatus.Ready && world.CurrentMap == 11 && world.Location == new ActorLocation(11, 0, 20501, 3)
                && world.EnteredMaps.SequenceEqual(new[] { 10, 11 }), "The manhole did not load the Rat Caves at its packed destination.");
            world.Current.Travel.Arrive(new(11, 0, 20503, 5));
            Assert(world.UseLadder("map11:ladder1", false).Status == ExitStatus.Ready && world.CurrentMap == 11
                && world.Location == new ActorLocation(11, 1, 20701, 5), "A map-0 ladder did not move the actor down on the same map, keeping its rotation.");
            var saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            var loaded = WorldSession.Restore(id => maps[id], new[] { 9, 10, 11 }, saved, "catalog", 10);
            Assert(loaded.CurrentMap == 11 && loaded.Location == world.Location && loaded.EnteredMaps.SequenceEqual(world.EnteredMaps), "Save/load lost the ladder trip.");
            Assert(loaded.UseLadder("map11:ladder2", false).Status == ExitStatus.Ready && loaded.Location == new ActorLocation(11, 0, 20504, 5),
                "Stairs with map 0 did not climb on the same map.");
            loaded.Current.Travel.Arrive(new(11, 0, 20499, 0));
            Assert(loaded.UseLadder("map11:ladder0", false).Status == ExitStatus.Ready && loaded.Location == new ActorLocation(10, 0, 20302, 2),
                "The ladder up did not return to the Mall.");
        });
        check("KLA-001 Klamath travel: map-0 exit grids open the world map, town entrances open on entry, load_map uses the map's own entry", () =>
        {
            var downtown = WorldTests.Map(9, 0);
            var maps = new Dictionary<int, MapDocument> { [9] = downtown with { Source = downtown.Source with { Path = "maps/kladwtwn.map" } }, [10] = WorldTests.Map(10, 9), [14] = WorldTests.Map(14, 9) };
            var world = new WorldSession(id => maps[id], new[] { 9, 10, 14 }, 9);
            Assert(world.InspectExit(false).Status == ExitStatus.WorldMap && world.OpenWorldMap(false) && world.OnWorldMap,
                "An exit grid aimed at map 0 did not open the world map (CE mapSetTransition).");
            Assert(world.WorldMapPosition == PrologueWorldMap.Klamath, "Downtown's world map did not start at Klamath.");
            Assert(world.KlamathEntranceOpen(9) && !world.KlamathEntranceOpen(10) && !world.KlamathEntranceOpen(14) && !world.KlamathEntranceOpen(11),
                "Only Downtown may start open; x/y -1 entrances never open.");
            Assert(world.EnterWorldMapArea(PrologueWorldMap.KlamathArea, 10) == null, "A closed Mall entrance was entered.");
            var arrival = world.EnterWorldMapArea(PrologueWorldMap.KlamathArea, 9);
            Assert(arrival == new ActorLocation(9, 0, 20100, 0) && world.CurrentMap == 9, "The Downtown entrance did not use the map's entry.");
            var grazing = world.LoadMapFromScript(14);
            Assert(grazing.Status == ExitStatus.Ready && world.CurrentMap == 14 && world.Location == new ActorLocation(14, 0, 20100, 0), "load_map did not use the map's own entry.");
            Assert(world.LoadMapFromScript(14).Status == ExitStatus.Invalid && world.LoadMapFromScript(0).Status == ExitStatus.Invalid
                && world.LoadMapFromScript(77).Status == ExitStatus.UnavailableMap, "load_map accepted the current map, the world map or an unlisted map.");
            world.Current.Travel.Arrive(new(14, 0, 20100, 0));
            Assert(world.UseExit(false).Status == ExitStatus.Ready && world.CurrentMap == 9, "The Grazing exit did not return to Downtown.");
            Assert(PrologueWorldMap.KlamathEntrances.Count(e => e.OnTownMap) == 3 && PrologueWorldMap.CampaignMaps.Count == 12, "The Klamath profile changed.");
        });
        check("KLA-001 adding Ardin and Smiley restores existing dialogue checkpoints, with Toxic Caves still hidden", () =>
        {
            var assembly = new ScriptDialogueTests.Asm();
            assembly.Proc("talk_p_proc").Int(0).Int(7).Op(0x80C2).End();
            var program = assembly.Build(0);
            var programs = new Dictionary<string, IntProgram>
            {
                [ScriptDialogueTests.Path] = program,
                [ScriptDialogueProfile.ElderProgram] = program,
                [KlamathSulik.Program] = program,
            };
            ScriptDialogueProfile Profile() => new(programs, new Dictionary<int, int>(), _ => null, _ => null, _ => "NPC", _ => 8);
            var oldProfile = Profile();
            var village = ScriptDialogueTests.Village(program);
            var world = new WorldSession(_ => village, new[] { 4 }, 4, scriptProfile: () => oldProfile);
            Assert(world.BeginScriptTalk("map4:npc", false)?.Stop == IntDialogueStop.Halted, "No prior dialogue state to restore.");
            var checkpoint = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));

            programs.Add(ScriptDialogueProfile.ArdinProgram, program);
            var ardinProfile = Profile();
            var afterArdin = WorldSession.Restore(_ => village, new[] { 4 }, checkpoint, "catalog", 4, scriptProfile: () => ardinProfile).Capture("catalog");
            programs.Add(KlamathSmiley.Program, program);
            var newProfile = Profile();
            Assert(newProfile.Fingerprint != ardinProfile.Fingerprint && ardinProfile.Fingerprint != oldProfile.Fingerprint,
                "An added dialogue program did not change its profile.");
            foreach (WorldCheckpoint save in new[] { checkpoint, afterArdin })
            {
                var restored = WorldSession.Restore(_ => village, new[] { 4 }, save, "catalog", 4, scriptProfile: () => newProfile);
                Assert(restored.ScriptVariable(IntVariableScope.ScriptLocal, 0, 4, ScriptDialogueTests.NpcSid) == 7
                    && !restored.WorldMapAreaKnown(PrologueWorldMap.ToxicCavesArea)
                    && restored.SmileyEscort == null && !restored.SmileyRescued, "The old checkpoint changed the quest state.");
            }
        });
        check("KLA-001 template doors: open/close when unlocked, refuse when locked or trapped, RPU lockpick unlocks once for its XP, saves keep it", () =>
        {
            var template = WorldTests.Map(10, 9).ObjectLayers[0].Objects[1];
            MapObject Door(int i, int tile) => template with { Key = $"door{i}", Offset = 300 + i,
                Header = template.Header with { Id = 300 + i, Tile = tile, Sid = 0x03000000 + i }, State = new Dictionary<string, int> { ["openFlags"] = 0 } };
            MapObject[] doors = { Door(0, 20300), Door(1, 20500), Door(2, 20700), Door(3, 20900), Door(4, 21100), Door(5, 21300) };
            var rpu = new TemplateDoorScript("scripts/ksmalldr.int", 1, 3, 0, true, -20, 45);
            var templates = new Dictionary<string, TemplateDoorInstance>
            {
                ["door0"] = new(rpu with { StartsLocked = false }, false, false),
                ["door1"] = new(rpu, true, false),
                ["door2"] = new(rpu with { LockpickModifier = null, LockpickExperience = null }, true, false), // Vanilla procedures
                ["door3"] = new(rpu, false, true),                                                           // trap armed
                ["door4"] = new(rpu, true, false),
            };
            DoorSession Session()
            {
                var session = new DoorSession(doors);
                session.UseTemplateDoors(templates);
                return session;
            }
            int Beside(int tile) => FalloutGrid.Neighbor(tile, 0)!.Value;
            var s = Session();
            Assert(s.Get("door1")!.IsLocked && !s.Get("door0")!.IsLocked && s.Get("door5")!.Scripted, "map_enter's lock was not applied.");
            Assert(s.Toggle("door0", Beside(20300), 0, false) == DoorUseStatus.Ready && s.Get("door0")!.IsOpen, "An unlocked template door did not open.");
            Assert(s.Toggle("door1", Beside(20500), 0, false) == DoorUseStatus.Locked, "A locked template door opened.");
            Assert(s.Toggle("door3", Beside(20900), 0, false) == DoorUseStatus.ScriptRequired
                && s.Toggle("door5", Beside(21300), 0, false) == DoorUseStatus.ScriptRequired, "A trapped template or a non-template scripted door opened.");
            Assert(s.CanLockpick("door2", Beside(20700), 0, false) == DoorUseStatus.ScriptRequired
                && s.CanLockpick("door0", Beside(20300), 0, false) == DoorUseStatus.ScriptRequired, "A Vanilla lock or a relock was accepted.");
            LockpickRequest? asked = null;
            var failed = s.UseLockpick("door1", Beside(20500), 0, false, r => { asked = r; return SkillRollOutcome.Failure; });
            Assert(failed.Status == DoorUseStatus.Ready && s.Get("door1")!.IsLocked && asked == new LockpickRequest("door1", 9, -20, LockpickAction.Unlock),
                "A failed pick changed the lock or asked the wrong roll.");
            s.UseLockpick("door4", Beside(21100), 0, false, _ => SkillRollOutcome.CriticalFailure);
            Assert(s.Get("door4")!.IsJammed && s.CanLockpick("door4", Beside(21100), 0, false) == DoorUseStatus.Jammed, "A critical failure did not jam the lock.");
            int gained = 0; s.ExperienceGained += xp => gained += xp;
            var picked = s.UseLockpick("door1", Beside(20500), 0, false, _ => SkillRollOutcome.Success);
            Assert(picked.ExperienceAwarded == 45 && gained == 45 && !s.Get("door1")!.IsLocked && s.TemplateExperience == 45, "The pick did not unlock for 45 XP.");
            Assert(s.CanLockpick("door1", Beside(20500), 0, false) == DoorUseStatus.ScriptRequired
                && s.Toggle("door1", Beside(20500), 0, false) == DoorUseStatus.Ready, "The picked door did not open, or could be picked again.");
            var restored = Session(); restored.Restore(s.Capture());
            Assert(restored.TemplateExperience == 45 && restored.Get("door1")!.IsOpen && restored.Get("door4")!.IsJammed, "Save/load lost the picked or jammed door.");
            var saved = s.Capture();
            SavedDoor Edit(string key, Func<SavedDoor, SavedDoor> change) => change(saved.Doors.Single(d => d.Key == key));
            foreach (var bad in new[]
            {
                Edit("door2", d => d with { OpenFlags = d.OpenFlags & ~DoorSession.Locked }),           // a Vanilla lock opened
                Edit("door0", d => d with { OpenFlags = d.OpenFlags | DoorSession.Locked }),            // an open-template door locked
                Edit("door4", d => d with { OpenFlags = d.OpenFlags & ~DoorSession.Locked }),            // jammed and unlocked
            })
            {
                bool refused = false;
                try { Session().Restore(saved with { Doors = saved.Doors.Select(d => d.Key == bad.Key ? bad : d).ToArray() }); }
                catch (InvalidDataException) { refused = true; }
                Assert(refused, $"A checkpoint with an impossible {bad.Key} was accepted.");
            }
        });
        check("KLA-003 Fallout 4 2K interior & exterior wear catalog resolves all 12 sculpted/feathered GLBs and 2K PBR textures", () =>
        {
            var intVariants = Enumerable.Range(0, 7)
                .Select(i => KlamathSceneryCatalog.InteriorDecayAsset(KlamathInteriorDecayKind.WoodLathSpall, i))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Assert(intVariants.Length == 7, $"Expected 7 distinct WoodLathSpall variants (A..G), got {intVariants.Length}.");

            var extVariants = Enumerable.Range(0, 4)
                .Select(i => KlamathSceneryCatalog.ExteriorWearAsset(i))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Assert(extVariants.Length == 4, $"Expected 4 distinct ExteriorWear variants (A..D), got {extVariants.Length}.");

            var extHeavyVariants = Enumerable.Range(0, 4)
                .Select(i => KlamathSceneryCatalog.ExteriorWearAsset(i, heavyDamage: true))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Assert(extHeavyVariants.Length == 4, $"Expected 4 distinct ExteriorHeavyDmg variants (A..D), got {extHeavyVariants.Length}.");

            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            if (!Directory.Exists(Path.Combine(repoRoot, "Assets")))
                repoRoot = @"C:\Dev\FalloutRemakeGemini";

            foreach (string resPath in intVariants.Concat(extVariants).Concat(extHeavyVariants).Append(
                KlamathSceneryCatalog.InteriorDecayAsset(KlamathInteriorDecayKind.WoodLathHeavy, 0)).Append(
                KlamathSceneryCatalog.InteriorDecayAsset(KlamathInteriorDecayKind.CeilingSoot, 0)).Append(
                KlamathSceneryCatalog.InteriorDecayAsset(KlamathInteriorDecayKind.BaseRot, 0)).Append(
                KlamathSceneryCatalog.InteriorDecayAsset(KlamathInteriorDecayKind.BrickSpall, 0)).Append(
                KlamathSceneryCatalog.InteriorDecayAsset(KlamathInteriorDecayKind.BrickSpall, 1)))
            {
                string diskPath = Path.Combine(repoRoot, resPath.Replace("res://", "").Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(diskPath), $"Missing KitV2 2K wear GLB on disk: {diskPath}");
            }

            foreach (string texPrefix in new[] { "KlaWall_DarkArtDeco", "KlaWall_TrimDark", "KlaWall_RedBrick", "KlaWall_InteriorPlaster", "KlaFO4_WoodLath", "KlaFO4_ExposedBrick", "KlaFO4_RubbleChunks", "KlaWall_InteriorDecayAtlas", "KlaFO4_ExteriorWearAtlas", "KlaFO4_ExteriorDamageAtlas" })
            {
                string alb = Path.Combine(repoRoot, "Assets", "Klamath", "Downtown", "Textures", $"{texPrefix}_albedo.png");
                string nrm = Path.Combine(repoRoot, "Assets", "Klamath", "Downtown", "Textures", $"{texPrefix}_normal.png");
                string orm = Path.Combine(repoRoot, "Assets", "Klamath", "Downtown", "Textures", $"{texPrefix}_orm.png");
                Assert(File.Exists(alb) && File.Exists(nrm) && File.Exists(orm), $"Missing 2K FO4 PBR texture set for {texPrefix}.");
            }

            Assert(Math.Abs(KlamathWallBuilder.InteriorWallHeight - KlamathWallBuilder.ExteriorWallHeight) < 1e-6,
                "Interior and exterior urban walls must share identical height for flush L/T/Cross wall-top continuity.");
            Assert(Math.Abs(KlamathWallBuilder.InteriorWallThickness - KlamathWallBuilder.UrbanWallThickness) < 1e-6,
                "Interior and exterior urban walls must share uniform FO2 wall-top thickness.");
        });
        check("KLA-004 Fallout 4 2K street/sidewalk/curb kit classifies epagh asphalt, builds rounded corners, and resolves all FO4 street GLBs & textures", () =>
        {
            Assert(KlamathTerrainBuilder.ClassifyFloorArt("epagh077.frm") == KlamathTerrainLayer.Asphalt, "epagh077 must classify as Asphalt.");
            Assert(KlamathTerrainBuilder.ClassifyFloorArt("epagh012.frm") == KlamathTerrainLayer.Asphalt, "epagh012 must classify as Asphalt.");
            Assert(KlamathTerrainBuilder.ClassifyFloorArt("road05.frm") == KlamathTerrainLayer.Asphalt, "road05 must classify as Asphalt.");
            Assert(KlamathTerrainBuilder.ClassifyFloorArt("rndcrn06.frm") == KlamathTerrainLayer.Sidewalk, "rndcrn06 must classify as Sidewalk.");

            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            if (!Directory.Exists(Path.Combine(repoRoot, "Assets")))
                repoRoot = @"C:\Dev\FalloutRemakeGemini";

            foreach (KlamathStreetPropKind kind in Enum.GetValues<KlamathStreetPropKind>())
            {
                for (int v = 0; v < 2; v++)
                {
                    string resPath = KlamathSceneryCatalog.StreetPropAsset(kind, v);
                    string diskPath = Path.Combine(repoRoot, resPath.Replace("res://", "").Replace('/', Path.DirectorySeparatorChar));
                    Assert(File.Exists(diskPath), $"Missing FO4 street KitV2 GLB on disk: {diskPath}");
                }
            }

            foreach (string texPrefix in new[]
            {
                "KlaStreet_FO4Asphalt", "KlaStreet_FO4AsphaltDamaged", "KlaStreet_FO4Sidewalk",
                "KlaStreet_FO4SidewalkCracked", "KlaStreet_FO4Curb", "KlaStreet_FO4Rubble",
                "KlaStreet_FO4GrateIron", "KlaStreet_FO4PotholeDecals", "KlaStreet_FO4Manhole"
            })
            {
                string alb = Path.Combine(repoRoot, "Assets", "Klamath", "Downtown", "Textures", $"{texPrefix}_albedo.png");
                string nrm = Path.Combine(repoRoot, "Assets", "Klamath", "Downtown", "Textures", $"{texPrefix}_normal.png");
                string orm = Path.Combine(repoRoot, "Assets", "Klamath", "Downtown", "Textures", $"{texPrefix}_orm.png");
                Assert(File.Exists(alb) && File.Exists(nrm) && File.Exists(orm), $"Missing 2K FO4 street PBR texture set for {texPrefix}.");
            }
        });
        check("KLA-005 physical 3D sculpted terrain, thick fractured asphalt slab, carved 3D craters, and crumbling concrete slabs preserve flat interiors", () =>
        {
            var tiles = new SquareTile[10000];
            var floors = new List<PreviewFloor>();
            for (int r = 40; r < 52; r++)
            {
                for (int c = 40; c < 52; c++)
                {
                    int sq = r * 100 + c;
                    ushort fid = (r, c) switch
                    {
                        ( >= 42 and <= 44, >= 42 and <= 49) => 2, // road01 / epagh53 asphalt road
                        (45, >= 42 and <= 49) => 3,               // curb20 crumbling concrete
                        ( >= 46 and <= 48, >= 42 and <= 45) => 4, // tp159 interior wood floor (must stay strictly flat Y=0!)
                        ( >= 46 and <= 48, >= 47 and <= 50) => 5, // gar2000 3D tilled garden furrows
                        _ => 6                                     // edg5000 undulating 3D frontier dirt
                    };
                    uint raw = (1u << 16) | fid;
                    tiles[sq] = new SquareTile(raw);
                    floors.Add(new PreviewFloor(sq, raw, FalloutGrid.SquareCenter(sq)));
                }
            }
            var layer = new MapLayer(0, tiles);
            KlamathTerrainPlan plan = KlamathTerrainBuilder.Build(9, layer, floors, new GroundPoint(0, 0), id => id switch
            {
                2 => "epagh053.frm",
                3 => "curb20.frm",
                4 => "tp159.frm",
                5 => "gar2000.frm",
                _ => "edg5000.frm"
            });

            Assert(plan.TerrainHeights != null && plan.SurfaceHeights != null && plan.HeightGridWidth == 601,
                "High-res 6x6 sculpted 3D terrain heightfield was not generated.");
            float minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 1; i < plan.Positions.Length; i += 3)
            {
                if (plan.Positions[i] < minY) minY = plan.Positions[i];
                if (plan.Positions[i] > maxY) maxY = plan.Positions[i];
            }
            Assert(maxY - minY > 0.06f, $"Sculpted 3D terrain lacked physical vertical relief (range={maxY - minY:F4}m).");

            // Interior building tile center must remain strictly flat at Y = 0
            GroundPoint interiorCenter = FalloutGrid.SquareCenter(47 * 100 + 43);
            Assert(MathF.Abs(plan.SampleTerrainHeight(interiorCenter)) < 0.002f,
                "Interior building floor terrain must stay strictly flat at Y=0.");

            KlamathStreetPlan sp = plan.StreetPlan!;
            Assert(sp.AsphaltMesh != null && sp.AsphaltMesh.TriangleCount > 100 && sp.AsphaltMesh.FracturedEdgeCount > 10,
                "Thick 3D fractured asphalt mesh with vertical broken cross-section lips was not generated.");
            Assert(sp.BrokenConcreteMesh != null && sp.BrokenConcreteMesh.TriangleCount > 20 && sp.BrokenConcreteMesh.FracturedEdgeCount > 4,
                "Thick 3D crumbling concrete slab mesh (curb20..35) was not generated.");
            Assert(sp.PotholeCraters != null && sp.PotholeCraters.Length > 0,
                "Carved 3D pothole craters were not generated for epagh053 asphalt.");
            Assert(sp.CropMounds != null && sp.CropMounds.Length > 0,
                "Individual raised 3D plantation soil rows were not generated for gar* garden tiles.");
            Assert(plan.VertexColors != null && plan.VertexColors.Length == (plan.Positions.Length / 3) * 4,
                "High-res per-vertex terrain color mask for crop rows was not generated.");
            Assert(sp.StreetProps.All(p => p.Kind != KlamathStreetPropKind.PotholeDecal),
                "Flat alpha PotholeDecal quads should be replaced by physical 3D carved craters.");
        });
    }

    // Scenery stairs/ladders with their prototypes (type 2, subtype 1/3/4) added to a synthetic map; layers up to `elevations`.
    private static MapDocument Ladders(MapDocument map, (int Pid, int Tile, int Elevation, int Map, int Built, int Sid)[] ladders, int elevations)
    {
        var template = map.ObjectLayers[0].Objects[0];
        var objects = ladders.Select((l, i) => template with
        {
            Key = $"map{map.Prefix.Header.MapIndex}:ladder{i}", Offset = 200 + i, Subtype = null,
            Header = template.Header with { Id = 200 + i, Tile = l.Tile, Elevation = l.Elevation, Pid = l.Pid, Fid = 0x02000001, Flags = 0, Sid = l.Sid },
            State = new Dictionary<string, int> { ["destinationMap"] = l.Map, ["destinationBuiltTile"] = l.Built },
        }).ToArray();
        var protos = new[] { (0x02000101, 3), (0x02000102, 4), (0x02000103, 1) }.Select(p =>
            new Prototype(p.Item1, 2, p.Item2, 0x02000001, null, new ResourceIdentity($"proto/scenery/{p.Item1 & 0xFFFFFF:D8}.pro", "synthetic", 0, "pro"), new byte[64])).ToArray();
        var layers = Enumerable.Range(0, elevations + 1).Select(e => new ObjectLayer(e, 0, 0, Array.Empty<MapObject>())).ToArray();
        for (int e = 0; e <= elevations; e++)
        {
            var own = (e == 0 ? map.ObjectLayers[0].Objects : Array.Empty<MapObject>()).Concat(objects.Where(o => o.Header.Elevation == e)).ToArray();
            layers[e] = new ObjectLayer(e, 0, own.Length, own);
        }
        var prefix = map.Prefix with { Layers = Enumerable.Range(0, elevations + 1).Select(e => new MapLayer(e, Array.Empty<SquareTile>())).ToArray() };
        return map with { Prefix = prefix, ObjectLayers = layers, Prototypes = protos };
    }
}
