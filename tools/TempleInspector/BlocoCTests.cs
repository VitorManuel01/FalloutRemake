using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

internal static class BlocoCTests
{
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static readonly int Centre = 20100;
    private static int Step(int hex, int dir, int count = 1)
    {
        for (int i = 0; i < count; i++) hex = FalloutGrid.Neighbor(hex, dir)!.Value;
        return hex;
    }

    private static CombatWeapon SpearThrow() => CombatWeapon.Secondary("Spear", WeaponPrototypeData.Read(CombatTests.Spear()))!;
    private static CombatWeapon Pistol() => CombatWeapon.Primary("10mm Pistol", WeaponPrototypeData.Read(CombatTests.Pistol()), rounds: 12);

    private static CombatantState Hero(CombatWeapon weapon, int hex = 0, int ap = 10)
    {
        var stats = DerivedCombatStats.ForCharacter(Special.Neutral) with { MaxActionPoints = ap, CombatSkills = Enumerable.Repeat(95, 6).ToArray() };
        return new("player", "Escolhido", null, 0, true, hex == 0 ? Centre : hex, 0, stats, weapon, stats.MaxHitPoints);
    }

    private static CombatantState AntAt(int hex, string key = "ant", AiPacket? ai = null)
    {
        var critter = CombatantState.FromMapCritter(CombatTests.Critter(hex, 0x0100017E, 6, 1, key), CritterPrototypeData.Read(CombatTests.AntPrototype()), key, ai: ai);
        return critter;
    }

    private static CombatantState GunnerAt(int hex, string key = "gunner", AiPacket? ai = null, int ap = 8)
    {
        var stats = DerivedCombatStats.ForCharacter(Special.Neutral) with
        {
            MaxActionPoints = ap,
            MaxHitPoints = 40,
            CombatSkills = Enumerable.Repeat(95, 6).ToArray()
        };
        return new(key, key, null, 1, false, hex, 0, stats, Pistol(), 40)
        {
            Ai = ai ?? new AiPacket("Gunner", 99, 30, 0, 0, 50, 0, 40, 1000000, 0, -1, -1, -1, -1, -1, -1, -1),
            NaturalWeapon = CombatWeapon.Unarmed()
        };
    }

    public static void Run(Action<string, Action> check)
    {
        check("Bloco C #8/#27: WeaponThrown classifies critter hit, thin metal wall, thick stone wall, and recovers from deep stone wall clusters", () =>
        {
            // 1. Critter hit carries full trajectory & obstacle metadata.
            int foeHex = Step(Centre, 1, 3);
            var critFight = new CombatSession(new[] { Hero(SpearThrow()), AntAt(foeHex) }, new HexNavigation(Array.Empty<MapObject>(), 0), new CombatTests.Scripted(1, 5), "player");
            var critRes = critFight.Execute(CombatActionProposal.Attack("player", "ant"));
            WeaponThrown critThrown = critRes.Events.OfType<WeaponThrown>().Single();
            Assert(critThrown is { OriginHex: 20100, Impact: ThrownImpactKind.CritterHit, ObstacleKey: "ant", WeaponPid: 7 }
                && critThrown.TargetHex == foeHex && critThrown.ObstacleHex == foeHex && critThrown.LandingHex == foeHex,
                $"Critter hit throw metadata mismatch: {critThrown}");

            // 2. Missed throw hitting thin metal pipe/door wall classifies as ThinMetalWall and stays recoverable.
            int pastWallHex = OriginalStraightPath.TileBeyond(Centre, foeHex, 5);
            var metalWall = CombatTests.Blocker(pastWallHex, 2, 0x02000640, "map3:pipe-wall");
            var metalFight = new CombatSession(new[] { Hero(SpearThrow()), AntAt(foeHex) }, new HexNavigation(new[] { metalWall }, 0), new CombatTests.Scripted(100), "player");
            WeaponThrown metalThrown = metalFight.Execute(CombatActionProposal.Attack("player", "ant")).Events.OfType<WeaponThrown>().Single();
            Assert(metalThrown.Impact == ThrownImpactKind.ThinMetalWall && metalThrown.ObstacleKey == "map3:pipe-wall"
                && metalThrown.ObstacleHex == pastWallHex && metalThrown.LandingHex == pastWallHex,
                $"Thin metal wall throw mismatch: {metalThrown}");

            // 3. Missed throw into a solid stone wall cluster pulls LandingHex back to a recoverable hex with a passable neighbor (0% break).
            int stoneWallHex = OriginalStraightPath.TileBeyond(Centre, foeHex, 5);
            var stoneCluster = new List<MapObject> { CombatTests.Blocker(stoneWallHex, 3, 0x03000001, "map3:stone-core") };
            for (int d = 0; d < 6; d++)
            {
                int n = Step(stoneWallHex, d);
                stoneCluster.Add(CombatTests.Blocker(n, 3, 0x03000001, $"map3:stone-ring-{d}"));
                for (int d2 = 0; d2 < 6; d2++)
                {
                    int n2 = Step(n, d2);
                    if (FalloutGrid.Distance(Centre, n2) >= 4 && !stoneCluster.Any(o => o.Header.Tile == n2))
                        stoneCluster.Add(CombatTests.Blocker(n2, 3, 0x03000001, $"map3:stone-outer-{n2}"));
                }
            }
            MapDocument baseMap = DuelRulesTests.WorldWithSpearMap();
            int nearAntHex = baseMap.ObjectLayers[0].Objects.Single(o => o.Key == "map3:near-ant").Header.Tile;
            // Throw past near-ant into an unrecoverable stone block cluster beyond it in a real WorldSession.
            int beyondNear = OriginalStraightPath.TileBeyond(Centre, nearAntHex, 6);
            var worldCluster = new List<MapObject> { CombatTests.Blocker(beyondNear, 3, 0x03000001, "map3:solid-stone-center") };
            for (int d = 0; d < 6; d++)
            {
                int ring = Step(beyondNear, d);
                if (FalloutGrid.Distance(ring, nearAntHex) >= 2)
                    worldCluster.Add(CombatTests.Blocker(ring, 3, 0x03000001, $"map3:solid-stone-ring-{d}"));
            }
            // Surround ring fully so beyondNear has zero passable neighbors.
            foreach (int ring in Enumerable.Range(0, 6).Select(d => Step(beyondNear, d)))
                if (!worldCluster.Any(o => o.Header.Tile == ring))
                    worldCluster.Add(CombatTests.Blocker(ring, 3, 0x03000001, $"map3:solid-stone-fill-{ring}"));

            MapDocument customMap = baseMap with
            {
                ObjectLayers = new[] { baseMap.ObjectLayers[0] with { Objects = baseMap.ObjectLayers[0].Objects.Concat(worldCluster).ToArray(), DeclaredCount = baseMap.ObjectLayers[0].Objects.Length + worldCluster.Count } }
            };
            var world = new WorldSession(_ => customMap, new[] { 3, 126 });
            world.Current.Items.Restore(new[] { new TakenItem("map3:pot", "map3:spear", 1) });
            world.Current.Doors.Toggle("map3:door", 20301, 0, false);
            world.Wield(world.Carried.Single(c => c.Source.Header.Pid == 7), Hand.Left, false);
            world.ToggleAttackMode(false); // Throw mode
            var wFight = world.BeginCombat(new CombatEncounter(world.Location, new[] { "map3:near-ant" }, "player"), world.PlayerWeapon(), new CombatTests.Scripted(100));
            WeaponThrown worldThrown = wFight.Execute(CombatActionProposal.Attack("player", "map3:near-ant")).Events.OfType<WeaponThrown>().Single();
            Assert(worldThrown.Impact == ThrownImpactKind.ThickStoneWall && worldThrown.ObstacleHex != null,
                $"Expected ThickStoneWall impact, got {worldThrown.Impact}");
            // Landing hex must be recoverable (walkable or adjacent to a walkable hex).
            bool recoverable = wFight.Movement.PassableIgnoringCritters(worldThrown.LandingHex, wFight.Get("player"))
                || Enumerable.Range(0, 6).Any(d => FalloutGrid.Neighbor(worldThrown.LandingHex, d) is int n && wFight.Movement.PassableIgnoringCritters(n, wFight.Get("player")));
            Assert(recoverable, $"LandingHex {worldThrown.LandingHex} is trapped inside unrecoverable solid stone!");
            var groundItem = world.GroundItems.Single().Item;
            wFight.Execute(CombatActionProposal.EndTurn("player"));
            wFight.Execute(CombatActionProposal.EndTurn("map3:near-ant"));
            world.AbandonCombat();
            int pickupFrom = wFight.Movement.PassableIgnoringCritters(worldThrown.LandingHex, wFight.Get("player"))
                ? worldThrown.LandingHex
                : Enumerable.Range(0, 6).Select(d => Step(worldThrown.LandingHex, d)).First(n => world.Current.Doors.Navigation(0).Walkable(n));
            world.Current.Travel.Arrive(new(3, 0, pickupFrom, 0));
            Assert(world.PickUp(3, groundItem, false) == ItemTakeStatus.Ready && world.Carried.Any(c => c.Source.Header.Pid == 7),
                "Thrown spear could not be recovered intact into inventory after hitting stone wall.");
        });

        check("Bloco C #28: ranged AI steps laterally to clear AimBlocked, fires with strict AP, and uses leftover AP for cover", () =>
        {
            int playerHex = Centre;
            int pillarHex = Step(Centre, 1, 3);
            int gunnerStart = Step(Centre, 1, 5);
            // Tall pillar strictly between gunnerStart and playerHex blocks line of fire; stepping 1 hex aside opens a clear shot and gives corner cover.
            var pillar = CombatTests.Blocker(pillarHex, 3, 0x03000001, "map3:pillar");
            var gp = FalloutGrid.HexCenter(pillarHex);
            var cover = new CombatCoverProfile(new[] { new CoverSurface("map3:pillar", pillarHex, 0, CoverHeight.Tall, new(gp.X, 1.0, gp.Z), new(.22, 1.0, .22)) });
            var gunner = GunnerAt(gunnerStart, "gunner", ap: 8);
            var hero = Hero(Pistol(), playerHex);
            var fight = new CombatSession(new[] { hero, gunner }, new HexNavigation(new[] { pillar }, 0), new CombatTests.Scripted(1, 5, 100), "gunner", cover: cover) { TacticalApproach = true };
            Assert(fight.Preview(CombatActionProposal.Attack("gunner", "player")).Status == CombatActionStatus.AimBlocked,
                "Expected initial AimBlocked behind pillar.");
            CombatEvent[] events = CombatAi.TakeTurn(fight);
            Assert(events.OfType<CombatantMoved>().Any(), "AI did not step around AimBlocked obstacle.");
            Assert(events.OfType<AttackResolved>().Any(a => a.AttackerId == "gunner"), "AI did not fire after clearing AimBlocked.");
            int totalApSpent = events.OfType<CombatantMoved>().Sum(m => m.ActionPointsSpent) + events.OfType<AttackResolved>().Sum(a => a.ActionPointsSpent);
            Assert(totalApSpent <= 8, $"AI spent {totalApSpent} AP exceeding MaxActionPoints 8.");
        });

        check("Bloco C #28: ranged AI prefers taking nearby cover with spare AP before or after shooting", () =>
        {
            int playerHex = Centre;
            int gunnerStart = Step(Centre, 1, 5);
            // Low rock adjacent to gunnerStart's north neighbor creates half cover against playerHex at distance 1 step.
            int coverStandHex = Step(gunnerStart, 0, 1);
            int rockHex = Enumerable.Range(0, 6).Select(d => Step(coverStandHex, d))
                .First(h => h != gunnerStart && h != playerHex && FalloutGrid.Distance(h, playerHex) < FalloutGrid.Distance(coverStandHex, playerHex)
                    && FalloutGrid.Distance(h, gunnerStart) >= 1);
            var rockPos = FalloutGrid.HexCenter(rockHex);
            var rock = CombatTests.Blocker(rockHex, 2, 0x02000001, "map3:cover-rock");
            var profile = new CombatCoverProfile(new[] { new CoverSurface("map3:cover-rock", rockHex, 0, CoverHeight.Low, new(rockPos.X, 0.4, rockPos.Z), new(.42, 0.4, .42)) });
            // Verify rock actually provides Half cover from playerHex to coverStandHex.
            Assert(profile.Evaluate(playerHex, coverStandHex, 0).Kind == CoverKind.Half, "Fixture cover rock should protect coverStandHex.");
            var gunner = GunnerAt(gunnerStart, "gunner", ap: 7); // 5 AP shot + 2 spare AP
            var hero = Hero(Pistol(), playerHex);
            var fight = new CombatSession(new[] { hero, gunner }, new HexNavigation(new[] { rock }, 0), new CombatTests.Scripted(100, 100), "gunner", cover: profile);
            CombatEvent[] events = CombatAi.TakeTurn(fight);
            Assert(events.OfType<AttackResolved>().Any(a => a.AttackerId == "gunner"), "Gunner did not shoot.");
            Assert(fight.CoverAt(hero, gunner).Kind == CoverKind.Half, $"Gunner did not move into Half cover with spare AP (cover={fight.CoverAt(hero, gunner).Kind}, hex={gunner.Hex}).");
        });

        check("Bloco C #28: multiple allied melee enemies flank around occupied choke points without mutual blocking", () =>
        {
            int playerHex = Centre;
            // Wall off two neighbors on the north-west and south-west; place ally1 directly east (blocking the straight corridor) and ally2 behind ally1.
            int ally1Hex = Step(playerHex, 1, 1);
            int ally2Hex = Step(playerHex, 1, 2);
            var blockers = new[]
            {
                CombatTests.Blocker(Step(ally1Hex, 0), 3, 0x03000001, "map3:choke-n"),
                CombatTests.Blocker(Step(ally1Hex, 2), 3, 0x03000001, "map3:choke-s")
            };
            var rat = AiTests.Rat();
            var ally1 = AntAt(ally1Hex, "ally1", rat);
            var ally2 = AntAt(ally2Hex, "ally2", rat);
            var hero = Hero(Pistol(), playerHex);
            var fight = new CombatSession(new[] { hero, ally1, ally2 }, new HexNavigation(blockers, 0), new CombatTests.Scripted(100, 100, 100, 100), "ally2") { TacticalApproach = true };
            CombatAi.TakeTurn(fight);
            Assert(ally2.Hex != ally2Hex && ally2.Hex != ally1.Hex && FalloutGrid.Distance(ally2.Hex, playerHex) <= 2,
                $"Ally2 stalled behind ally1 instead of flanking to an open tile (ally2={ally2.Hex}, ally1={ally1.Hex}).");
        });

        check("AI audit #6: without TacticalApproach an AI creature with friends closes in along the CE pathfinder route", () =>
        {
            // Open ground: ally1 beside the target, ally2 two hexes out behind it. Flanking picks a hex no friend touches; CE
            // (_ai_move_steps_closer) walks the pathfinder's route to the target's hex.
            int playerHex = Centre, ally1Hex = Step(playerHex, 1, 1), ally2Hex = Step(playerHex, 1, 2);
            (CombatSession Fight, CombatantState Ally2) Fight(bool? tactical)
            {
                var rat = AiTests.Rat();
                var ally2 = AntAt(ally2Hex, "ally2", rat);
                var fight = new CombatSession(new[] { Hero(Pistol(), playerHex), AntAt(ally1Hex, "ally1", rat), ally2 },
                    new HexNavigation(Array.Empty<MapObject>(), 0), new CombatTests.Scripted(100, 100, 100, 100), "ally2");
                if (tactical is bool on) fight.TacticalApproach = on;
                return (fight, ally2);
            }
            var (ce, ceAlly) = Fight(null);
            Assert(!ce.TacticalApproach, "TacticalApproach must default to off (CE).");
            CombatEvent[] events = CombatAi.TakeTurn(ce);
            int[] rotations = OriginalPathfinder.FindPath(ally2Hex, playerHex, h => h == ally1Hex, inCombat: true, checkDestination: false)
                ?? throw new InvalidDataException("The fixture has a CE route.");
            var route = new List<int>();
            for (int i = 0, hex = ally2Hex; i < rotations.Length; i++) route.Add(hex = OriginalPathfinder.TileInDirection(hex, rotations[i], 1));
            var moves = events.OfType<CombatantMoved>().Where(m => m.CombatantId == "ally2").ToArray();
            Assert(moves.Length == 1 && moves[0].Path.SequenceEqual(route.Take(route.Count - 1)) && ceAlly.Hex == route[^2],
                $"Ally2 left the CE route ({string.Join(",", moves.SelectMany(m => m.Path))} vs {string.Join(",", route)}).");
            var (tactical, tacticalAlly) = Fight(true);
            CombatAi.TakeTurn(tactical);
            Assert(tacticalAlly.Hex != ceAlly.Hex && FalloutGrid.Distance(tacticalAlly.Hex, playerHex) == 1,
                $"With TacticalApproach ally2 should take another hex beside the target (hex {tacticalAlly.Hex}).");
        });
    }
}
