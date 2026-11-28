using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>Synthetic Pure .NET verification for Klamath Canyon (Map 48) catalog &amp; sculpted 3D terrain/crater builder.</summary>
internal static class KlamathCanyonTests
{
    public static void Run(Action<string, Action> check)
    {
        check("Klamath Canyon catalog maps all 48 verified KLACANYN scenery FRMs cleanly", () =>
        {
            Assert(KlamathCanyonCatalog.IsKlamathCanyonMap(48));
            Assert(!KlamathCanyonCatalog.IsKlamathCanyonMap(9));

            // Trees
            Assert(KlamathCanyonCatalog.TryResolveScenery("TREE7.FRM", 0x020003B1, 15000, 100) is { Category: KlamathCanyonPropCategory.Tree, AssetPath: KlamathCanyonCatalog.TreeAAsset });
            Assert(KlamathCanyonCatalog.TryResolveScenery("TREE8.FRM", 0x020003B2, 15002, 104) is { Category: KlamathCanyonPropCategory.Tree, AssetPath: KlamathCanyonCatalog.TreeBAsset });
            Assert(KlamathCanyonCatalog.TryResolveScenery("TREE9.FRM", 0x020003B3, 15004, 108) is { Category: KlamathCanyonPropCategory.Tree, AssetPath: KlamathCanyonCatalog.TreeCAsset });
            Assert(KlamathCanyonCatalog.TryResolveScenery("tree1.frm", 0x0200013C, 15006, 112) is { Category: KlamathCanyonPropCategory.Tree });
            Assert(KlamathCanyonCatalog.TryResolveScenery("tree5.frm", 0x02000140, 15008, 116) is { Category: KlamathCanyonPropCategory.Tree });

            // Stacked boulder cairns, cobbles, pebbles, petrified wood, dead scrub, shrubs, golden grass & sick corn
            Assert(KlamathCanyonCatalog.TryResolveScenery("rock07.frm", 0x0200005A, 16000, 120) is { Category: KlamathCanyonPropCategory.BoulderMound, AssetPath: KlamathCanyonCatalog.BoulderMoundAAsset });
            Assert(KlamathCanyonCatalog.TryResolveScenery("rock08.frm", 0x0200005B, 16002, 124) is { Category: KlamathCanyonPropCategory.BoulderMound, AssetPath: KlamathCanyonCatalog.BoulderMoundBAsset });
            Assert(KlamathCanyonCatalog.TryResolveScenery("rock09.frm", 0x0200005C, 16004, 128) is { Category: KlamathCanyonPropCategory.BoulderMound, AssetPath: KlamathCanyonCatalog.BoulderMoundCAsset });
            Assert(KlamathCanyonCatalog.TryResolveScenery("rock10.frm", 0x0200005D, 16006, 132) is { Category: KlamathCanyonPropCategory.BoulderMound, AssetPath: KlamathCanyonCatalog.BoulderMoundDAsset });
            Assert(KlamathCanyonCatalog.TryResolveScenery("roks2.frm", 0x02000117, 16008, 136) is { Category: KlamathCanyonPropCategory.Cobbles });
            Assert(KlamathCanyonCatalog.TryResolveScenery("eggs7.frm", 0x02000374, 16010, 140) is { Category: KlamathCanyonPropCategory.Pebbles });
            Assert(KlamathCanyonCatalog.TryResolveScenery("MARYJ02.FRM", 0x020003B0, 16012, 144) is { Category: KlamathCanyonPropCategory.GreenShrub });
            Assert(KlamathCanyonCatalog.TryResolveScenery("bush3.frm", 0x0200023F, 16014, 148) is { Category: KlamathCanyonPropCategory.DryBush });
            Assert(KlamathCanyonCatalog.TryResolveScenery("weed01.frm", 0x02000066, 16016, 152) is { Category: KlamathCanyonPropCategory.GoldenGrass, UseGoldenGrass: true });
            Assert(KlamathCanyonCatalog.TryResolveScenery("weed02.frm", 0x02000067, 16018, 156) is { Category: KlamathCanyonPropCategory.GoldenGrass, GrassTuftCount: 3 });
            Assert(KlamathCanyonCatalog.TryResolveScenery("weed07.frm", 0x0200006C, 16020, 160) is { Category: KlamathCanyonPropCategory.Clutter, AssetPath: KlamathCanyonCatalog.DryScrubMoundAsset });
            Assert(KlamathCanyonCatalog.TryResolveScenery("weed09.frm", 0x0200006E, 16022, 164) is { Category: KlamathCanyonPropCategory.Clutter, AssetPath: KlamathCanyonCatalog.PetrifiedWoodAsset });
            Assert(KlamathCanyonCatalog.TryResolveScenery("CORN6.FRM", 0x020003C5, 16024, 168) is { Category: KlamathCanyonPropCategory.Crop });

            // Technical blockers, black masks, Vertibird parts & NW mounts are suppressed cleanly
            foreach (string sup in new[] { "block.frm", "BLACK002.frm", "BLACK003.frm", "VERTI10.FRM", "VERTI16.FRM", "mount01.frm", "mount06.frm" })
                Assert(KlamathCanyonCatalog.TryResolveScenery(sup, 0x02000043, 17000, 172) is { Category: KlamathCanyonPropCategory.SuppressOnly });
        });

        check("Klamath Canyon terrain builder sculpts 3D Vertibird impact crater, boulder talus, and keeps critter hexes level", () =>
        {
            GroundPoint origin = FalloutGrid.HexCenter(21871);
            var floors = new List<PreviewFloor>();
            for (int gz = 30; gz <= 55; gz++)
            {
                for (int gx = 40; gx <= 65; gx++)
                {
                    int sq = gz * 100 + (99 - gx);
                    uint tileId = (gz <= 34 && gx <= 56) ? 1503u : 191u;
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

            var objs = new List<PreviewObject>
            {
                MakeObj(1, 17699, KlamathCanyonCatalog.VertibirdNosePid, PreviewKind.Scenery),
                MakeObj(2, 17096, KlamathCanyonCatalog.VertibirdMidPid, PreviewKind.Scenery),
                MakeObj(3, 17092, KlamathCanyonCatalog.VertibirdTailPid, PreviewKind.Scenery),
                MakeObj(4, 16901, KlamathCanyonCatalog.VertibirdNwRotorPid, PreviewKind.Scenery),
                MakeObj(5, 18896, KlamathCanyonCatalog.VertibirdSeRotorPid, PreviewKind.Scenery),
                MakeObj(6, KlamathCanyonCatalog.EnclaveWestCorpseTile, 0x01000123, PreviewKind.Critter),
                MakeObj(7, KlamathCanyonCatalog.EnclaveSeCorpseTile, 0x01000124, PreviewKind.Critter),
                MakeObj(8, 18472, 0x010000AC, PreviewKind.Critter),
                MakeObj(9, 15298, 0x0200005A, PreviewKind.Scenery), // rock07 boulder mound
            };

            string ScenArt(PreviewObject o) => o.Source.Header.Pid switch
            {
                KlamathCanyonCatalog.VertibirdNosePid => "VERTI10.FRM",
                KlamathCanyonCatalog.VertibirdMidPid => "VERTI13.FRM",
                KlamathCanyonCatalog.VertibirdTailPid => "VERTI14.FRM",
                KlamathCanyonCatalog.VertibirdNwRotorPid => "VERTI11.FRM",
                KlamathCanyonCatalog.VertibirdSeRotorPid => "VERTI12.FRM",
                0x0200005A => "rock07.frm",
                _ => ""
            };

            KlamathCanyonPlan plan = KlamathCanyonBuilder.Build(
                48, floors, objs, origin,
                id => id == 1503 ? "mnta000.frm" : "edg5000.frm",
                ScenArt);

            Assert(plan.TileCount == floors.Count && plan.MountainTileCount > 0 && plan.Indices.Length > 0);
            Assert(plan.Vertibird != null && plan.Vertibird.MemberKeys.Length == 5);
            // Vertibird impact bowl must depress terrain under the forward belly/nose
            float craterH = plan.SampleTerrainHeight(plan.Vertibird!.Center);
            Assert(craterH < -0.05f);
            // Boulder mound must lift terrain beneath it
            float rockH = plan.SampleTerrainHeight(FalloutGrid.HexCenter(15298) - origin);
            Assert(rockH > 0.05f);
            // Critter hexes stay cleanly level at Y ~ 0 so Mr. Handy & Enclave Power Armor corpses never float or sink
            float westCorpseH = plan.SampleTerrainHeight(FalloutGrid.HexCenter(KlamathCanyonCatalog.EnclaveWestCorpseTile) - origin);
            float seCorpseH = plan.SampleTerrainHeight(FalloutGrid.HexCenter(KlamathCanyonCatalog.EnclaveSeCorpseTile) - origin);
            float handyH = plan.SampleTerrainHeight(FalloutGrid.HexCenter(18472) - origin);
            Assert(MathF.Abs(westCorpseH) < 0.02f && MathF.Abs(seCorpseH) < 0.02f && MathF.Abs(handyH) < 0.02f);
        });

        check("Mr. Handy and Klamath robot/rodent SFX never fall back to human voice or unarmed punch sounds", () =>
        {
            Assert(CombatSfxResolver.CritterPrefix(CombatSfxResolver.MrHandyPid) == "mahand");
            Assert(CombatSfxResolver.CritterPrefix(CombatSfxResolver.SentryBotPid) == "marobo");
            Assert(CombatSfxResolver.CritterPrefix(CombatSfxResolver.RepairBotPid) == "marobt");
            Assert(CombatSfxResolver.CritterPrefix(CombatSfxResolver.RatPid) == "masrat");
            Assert(CombatSfxResolver.CritterPrefix(CombatSfxResolver.MoleRatPid) == "mamrat");
            Assert(CombatSfxResolver.CritterPrefix(CombatSfxResolver.WeakBrahminPid) == "mabrom");
            Assert(CombatSfxResolver.IsNonHumanCreature(CombatSfxResolver.MrHandyPid));
            Assert(CombatSfxResolver.IsRobotCreature(CombatSfxResolver.MrHandyPid));

            var handyFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "sound/sfx/mahandaa.acm", "sound/sfx/mahandao.acm", "sound/sfx/mahandaq.acm",
                "sound/sfx/mahandba.acm", "sound/sfx/mahandbk.acm", "sound/sfx/mahandbl.acm",
                "sound/sfx/hmxxxxan.acm", "sound/sfx/hmxxxxao.acm", "sound/sfx/hmxxxxba.acm",
                "sound/sfx/wh11fxx1.acm"
            };
            bool Exists(string p) => handyFiles.Contains(p);

            // Attack uses mechanical mahandaq.acm; FO4 unarmed punch override must be null for non-human robots!
            var (atk, _) = CombatSfxResolver.WeaponAttack('\0', false, false, CombatSfxResolver.MrHandyPid, 0, 0, Exists);
            Assert(atk == "sound/sfx/mahandaq.acm");
            Assert(Fo4CombatSounds.Category(CombatSoundCue.WeaponSwing, '\0', CombatSfxResolver.MrHandyPid) == null);
            Assert(Fo4CombatSounds.Category(CombatSoundCue.WeaponHit, '\0', CombatSfxResolver.MrHandyPid) == null);
            Assert(Fo4CombatSounds.Category(CombatSoundCue.CreatureAttack, '\0', CombatSfxResolver.MrHandyPid) == null);

            // Miss/dodge on Mr. Handy (which lacks mahandan.acm) must NEVER fall back to human hmxxxxan.acm!
            var (_, missSfx) = CombatSfxResolver.AttackImpact('\0', false, false, CombatSfxResolver.MrHandyPid, 0, 0, Exists);
            Assert(missSfx != null && missSfx.StartsWith("sound/sfx/mahand", StringComparison.OrdinalIgnoreCase));

            // Hit pain & death resolve strictly mahand* clips
            var (_, painSfx) = CombatSfxResolver.AttackImpact('\0', false, true, CombatSfxResolver.MrHandyPid, 0, 0, Exists);
            Assert(painSfx == "sound/sfx/mahandao.acm");
            string? deathSfx = CombatSfxResolver.CritterDeath(CombatSfxResolver.MrHandyPid, 0, heavyOrCritical: true, variant: 1, Exists);
            Assert(deathSfx is "sound/sfx/mahandba.acm" or "sound/sfx/mahandbk.acm" or "sound/sfx/mahandbl.acm");
        });

        check("HexNavigation extraBlockedHexes blocks 3D prop footprints while keeping exits walkable", () =>
        {
            int start = 20100;
            int mid = FalloutGrid.Neighbor(start, 1)!.Value;
            int goal = FalloutGrid.Neighbor(mid, 1)!.Value;
            var exitObj = CombatTests.Blocker(goal, 0, 0x05000010, "map:exit");

            var nav = new HexNavigation(new[] { exitObj }, 0, extraBlockedHexes: new[] { mid, goal });
            Assert(!nav.Walkable(mid));
            Assert(nav.IsExit(goal) && nav.Walkable(goal));
            HexRoute route = nav.FindRoute(start, goal);
            Assert(route.Status == RouteStatus.Ready && !route.Tiles.Contains(mid));
        });

        check("FindManualEncounter admits every living unscripted MAP critter as a targetable passive combatant while excluding preexisting dead bodies", () =>
        {
            const int BystanderPid = 0x01000034; // Child / unscripted townsfolk
            int playerHex = 20100;
            int liveHex = FalloutGrid.Neighbor(playerHex, 0)!.Value;
            int corpseHex = FalloutGrid.Neighbor(playerHex, 3)!.Value;
            MapObject liveBystander = CombatTests.Critter(liveHex, BystanderPid, hp: 6, team: 7, key: "map9:bystander");
            MapObject deadCorpse = CombatTests.Critter(corpseHex, BystanderPid, hp: 0, team: 7, key: "map9:dead") with
            {
                State = new Dictionary<string, int> { ["hp"] = 0, ["team"] = 7, ["results"] = (int)DamageFlags.Dead }
            };
            MapDocument baseMap = WorldTests.Map(9, 48);
            MapDocument map = baseMap with
            {
                ObjectLayers = new[]
                {
                    baseMap.ObjectLayers[0] with
                    {
                        Objects = baseMap.ObjectLayers[0].Objects.Append(liveBystander).Append(deadCorpse).ToArray(),
                        DeclaredCount = baseMap.ObjectLayers[0].Objects.Length + 2
                    }
                },
                Prototypes = baseMap.Prototypes.Append(CombatTests.AntPrototype(pid: BystanderPid)).ToArray()
            };
            MapDocument Load(int id) => id == 9 ? map : WorldTests.Map(id, 9);
            var world = new WorldSession(Load, new[] { 9, 48 }, initialMap: 9);
            world.Current.Travel.Arrive(new(9, 0, playerHex, 0));

            CombatEncounter? manual = world.FindManualEncounter(world.Location);
            Assert(manual != null && manual.FoeKeys.Contains("map9:bystander") && manual.PassiveKeys!.Contains("map9:bystander"));
            Assert(!manual!.FoeKeys.Contains("map9:dead"));

            CombatSession fight = world.BeginCombat(manual, world.PlayerWeapon(), new CombatTests.Scripted(1, 3));
            fight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
            Assert(fight.Execute(CombatActionProposal.Attack("player", "map9:bystander")).Status == CombatActionStatus.Ready);
            Assert(fight.Turn.Over && world.CommitCombat(fight) == CombatCommitStatus.Ready && world.IsDefeated(9, "map9:bystander"));

            WorldCheckpoint saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            WorldSession restored = WorldSession.Restore(Load, new[] { 9, 48 }, saved, "catalog", initialMap: 9);
            Assert(restored.IsDefeated(9, "map9:bystander"));
        });

        check("Multihex combatants (Mr. Handy) allow stepping into adjacent melee hexes in both CombatMovement and TempleTravel during combat", () =>
        {
            const int RobotPid = CombatSfxResolver.MrHandyPid;
            int robotHex = 18472;
            int meleeHex = FalloutGrid.Neighbor(robotHex, 1)!.Value;   // 18671 (dist 1)
            int approachHex = FalloutGrid.Neighbor(meleeHex, 1)!.Value; // 18670 (dist 2)
            MapObject rawRobot = CombatTests.Critter(robotHex, RobotPid, hp: 6, team: 80, key: "map48:mrhandy");
            MapObject multihexRobot = rawRobot with
            {
                Header = rawRobot.Header with { Flags = rawRobot.Header.Flags | HexNavigation.Multihex }
            };
            MapDocument baseMap = WorldTests.Map(48, 9);
            MapDocument map = baseMap with
            {
                ObjectLayers = new[]
                {
                    baseMap.ObjectLayers[0] with
                    {
                        Objects = baseMap.ObjectLayers[0].Objects.Append(multihexRobot).ToArray(),
                        DeclaredCount = baseMap.ObjectLayers[0].Objects.Length + 1
                    }
                },
                Prototypes = baseMap.Prototypes.Append(CombatTests.AntPrototype(pid: RobotPid)).ToArray()
            };
            MapDocument Load(int id) => id == 48 ? map : WorldTests.Map(id, 48);
            var world = new WorldSession(Load, new[] { 9, 48 }, initialMap: 48);
            world.Current.Travel.Arrive(new(48, 0, approachHex, 4));

            // Outside combat, Multihex keeps adjacent hex blocked in exploration navigation.
            Assert(!world.Current.Doors.Navigation(0).Walkable(meleeHex));

            // Inside combat, stepping into melee range succeeds in BOTH CombatSession AND TempleTravel.MoveTo!
            var encounter = new CombatEncounter(world.Location, new[] { "map48:mrhandy" }, "player");
            CombatSession fight = world.BeginCombat(encounter, CombatWeapon.Unarmed(), new CombatTests.Scripted(1, 3));
            Assert(world.Current.Doors.Navigation(0).Walkable(meleeHex));
            CombatActionResult move = fight.Execute(CombatActionProposal.Move("player", meleeHex));
            Assert(move.Status == CombatActionStatus.Ready && fight.Get("player").Hex == meleeHex);
            world.Current.Travel.MoveTo(meleeHex);
            Assert(world.Location.Hex == meleeHex);
            Assert(fight.Preview(CombatActionProposal.Attack("player", "map48:mrhandy")).Status == CombatActionStatus.Ready);
        });
    }

    private static void Assert(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Klamath Canyon synthetic assertion failed.");
    }
}
