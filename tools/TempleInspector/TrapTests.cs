using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>The Temple's spear traps (ATSrTrp/SprTrp spatial scripts): noticing, firing, disarming and checkpoints.</summary>
internal static class TrapTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static void Reject(Action action, string message) { try { action(); } catch (InvalidDataException) { return; } throw new Exception(message); }

    const int Start = 20101;
    static int WanderTile(int column, int row) => row * 200 + 199 - column;
    // A straight walkable line from the start: the trap lies 3 hexes out, its spear flies from 6 hexes past it.
    static int Along(int steps) { int tile = Start; for (int i = 0; i < steps; i++) tile = FalloutGrid.Neighbor(tile, 1)!.Value; return tile; }
    static readonly TempleTrap Trap = new(0x01000004, 172, "scripts/atsrtrp0.int", Along(3), 0, 5, 4, Along(9));
    static TempleTrapProfile Profile(MapDocument map) => TempleTrapProfile.For(map.Prefix.Header.MapIndex == 3 ? new[] { Trap } : Array.Empty<TempleTrap>());

    static WorldSession World()
    {
        var world = new WorldSession(_ => WorldCombatTests.Map(), new[] { 3, 126 }, trapProfile: Profile);
        world.Current.Travel.Arrive(new(3, 0, Start, 0));
        return world;
    }
    static TrapResult Step(WorldSession world, int hex, params int[] rolls)
    {
        world.Current.Travel.Arrive(world.Location with { Hex = hex });
        return world.EnterTrapHex(new CombatTests.Scripted(rolls));
    }
    static WorldSession Load(WorldCheckpoint checkpoint) => WorldSession.Restore(_ => WorldCombatTests.Map(), new[] { 3, 126 }, checkpoint, "catalog", trapProfile: Profile);
    static WorldCheckpoint Saved(WorldSession world) => CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
    static TrapPlate Plate(WorldSession world) => world.Traps.Single().Plate;

    public static void Run(Action<string, Action> check)
    {
        check("spatial_p_proc notices a trap within PE and its radius: do_check(PE, min(0, PE - 2 x distance)) on a d10, which stops the walk", () =>
        {
            var world = World();
            Assert(world.PlayerStats().Special.Perception == 5 && FalloutGrid.Distance(Start, Trap.Tile) == 3, "PE 5, 3 hexes away.");
            Assert(Step(world, Start, 5) is { Events.Length: 0, Stop: false } && Plate(world) == TrapPlate.Hidden, "3 hexes: 5 - 1 = 4 to roll; a 5 misses it.");
            Assert(Step(world, Start, 4) is { Stop: true, Lethal: false } r && r.Events.Single() == new TrapEvent(TrapEventKind.Noticed, Trap.Sid) && Plate(world) == TrapPlate.Armed,
                "A 4 sees the raised plate.");
            Assert(Step(world, Along(1)) is { Events.Length: 0 }, "Found once: no more rolls.");
            var far = World();
            Assert(Step(far, Along(1), 6).Events.Length == 0 && Step(far, Along(1), 5).Events.Single().Kind == TrapEventKind.Noticed, "2 hexes: no penalty, a 5.");
        });
        check("stepping on the trap fires the spear: do_check(AG, 0) dodges it past by 3 hexes, else 1-4 damage through armor; it fires once", () =>
        {
            var world = World();
            int hp = world.HitPoints;
            TrapResult hit = Step(world, Trap.Tile, 6, 6, 3);
            Assert(hit.Events.Single() == new TrapEvent(TrapEventKind.Hit, Trap.Sid, 3, Trap.Tile) && !hit.Stop && world.HitPoints == hp - 3 && Plate(world) == TrapPlate.Sprung,
                "Not seen (a 6 on 5), not dodged (a 6 on AG 5): 3 damage, the plate sprung.");
            Assert(Step(world, Trap.Tile).Events.Length == 0 && world.HitPoints == hp - 3, "Its map variable is set: it never fires again.");
            var dodger = World();
            TrapResult dodged = Step(dodger, Trap.Tile, 6, 5);
            Assert(dodged.Events.Single() == new TrapEvent(TrapEventKind.Dodged, Trap.Sid, SpearLanding: Start) && dodger.HitPoints == hp,
                "A 5 dodges: the spear from 6 hexes past flies on 3 hexes beyond the player.");
            var seen = World();
            Step(seen, Start, 4);
            Assert(Step(seen, Trap.Tile, 6, 1).Events.Single().Kind == TrapEventKind.Hit, "Seen, then walked onto anyway: it still fires.");
        });
        check("a spear that would kill is reported without applying anything (the preview ends the game)", () =>
        {
            WorldCheckpoint saved = Saved(World());
            var hurt = Load(saved with { Combat = new SavedCombat(Array.Empty<DefeatedCritter>(), 0, 2) });
            hurt.Current.Travel.Arrive(new(3, 0, Start, 0));
            Assert(Step(hurt, Trap.Tile, 6, 6, 2) is { Lethal: true } && hurt.HitPoints == 2 && Plate(hurt) == TrapPlate.Hidden, "2 HP, 2 damage: lethal, nothing changed.");
        });
        check("Traps on the armed plate from beside it: roll_vs_skill success disarms it for 25 XP once, a failure leaves it, a critical failure sets it off", () =>
        {
            var world = World();
            Assert(world.CanDisarmTrap(Trap.Sid, false) == TrapUseStatus.NoTrap, "Not found yet.");
            Step(world, Start, 4);
            Assert(world.CanDisarmTrap(Trap.Sid, false) == TrapUseStatus.TooFar, "3 hexes away.");
            Step(world, Along(2));
            Assert(world.CanDisarmTrap(Trap.Sid, true) == TrapUseStatus.Busy && world.CanDisarmTrap(Trap.Sid, false) == TrapUseStatus.Ready, "Beside it, standing.");
            Assert(world.DisarmTrap(Trap.Sid, new CombatTests.Scripted(100), false).Events.Single().Kind == TrapEventKind.DisarmFailed && Plate(world) == TrapPlate.Armed,
                "A 100 fails (no critical die before day 1).");
            int xp = world.Experience;
            Assert(world.DisarmTrap(Trap.Sid, new CombatTests.Scripted(1), false).Events.Single() == new TrapEvent(TrapEventKind.Disarmed, Trap.Sid, Experience: 25)
                && world.Experience == xp + 25 && world.TrapExperience == 25 && Plate(world) == TrapPlate.Disarmed && world.CanDisarmTrap(Trap.Sid, false) == TrapUseStatus.Inactive,
                "Disarmed: 25 XP.");
            Assert(Step(world, Trap.Tile).Events.Length == 0, "A disarmed trap does not fire.");
            var clumsy = World();
            clumsy.AdvanceTime((int)CriticalRules.TicksPerDay);
            Step(clumsy, Start, 4); Step(clumsy, Along(2));
            int hp = clumsy.HitPoints;
            var set = clumsy.DisarmTrap(Trap.Sid, new CombatTests.Scripted(100, 1, 6, 2), false);
            Assert(set.Events.Select(e => e.Kind).SequenceEqual(new[] { TrapEventKind.SetOff, TrapEventKind.Hit }) && set.Events[1].SpearLanding == Along(2)
                && clumsy.HitPoints == hp - 2 && Plate(clumsy) == TrapPlate.Sprung && clumsy.TrapExperience == 0, "Day 1: a 100 and a critical 1 set it off at the player.");
        });
        check("checkpoints keep each trap's found, sprung and disarmed state with its XP; forged rows are refused; fights leave the traps alone", () =>
        {
            var world = World();
            Step(world, Start, 4); Step(world, Along(2));
            world.DisarmTrap(Trap.Sid, new CombatTests.Scripted(1), false);
            WorldCheckpoint saved = Saved(world);
            Assert(saved.Traps!.Single() == new SavedTrap(3, Trap.Sid, Noticed: true, Disarmed: true), "Saved.");
            var restored = Load(saved);
            Assert(Plate(restored) == TrapPlate.Disarmed && restored.Experience == world.Experience, "Restored with its XP.");
            Assert(Saved(World()).Traps == null, "Untouched traps save nothing.");
            foreach (SavedTrap[] bad in new[]
            {
                Array.Empty<SavedTrap>(), new[] { new SavedTrap(3, 42, Noticed: true) }, new[] { new SavedTrap(3, Trap.Sid) },
                new[] { new SavedTrap(3, Trap.Sid, true, true, true) }, new[] { new SavedTrap(3, Trap.Sid, Disarmed: true) },
                new[] { new SavedTrap(3, Trap.Sid, Noticed: true), new SavedTrap(3, Trap.Sid, Sprung: true) }
            })
                Reject(() => Load(saved with { Traps = bad }), "Forged trap accepted.");
            var fighting = World();
            fighting.BeginCombat(WorldCombatTests.NearAnt(fighting), WorldCombatTests.Spear(), new Low());
            Assert(Step(fighting, Trap.Tile).Events.Length == 0, "In a fight the world's own step does not run them: the fight's moves do.");
        });
        check("RPU programs: roll_vs_stat draws a d100 before the PE d10 (critical on d100 + LK - 5 above 95); Light Step keeps the spear in the wall on random(0, 1) = 1", () =>
        {
            TempleTrap rpu = Trap with { Rules = TrapRules.Rpu };
            var none = new SavedTrap(3, rpu.Sid);
            TrapMover dude = new(5, 5, 5, false), light = dude with { LightStep = true };
            var plain = WorldSession.TrapStep(rpu, none, 2, Along(1), dude, new CombatTests.Scripted(95, 5));
            Assert(plain.Events.Single() == new TrapEvent(TrapEventKind.Noticed, rpu.Sid) && plain.Stop && plain.State.Noticed, "95 + 0 is not above 95: a plain notice.");
            var lucky = WorldSession.TrapStep(rpu, none, 2, Along(1), dude, new CombatTests.Scripted(96, 5));
            Assert(lucky.Events.Single().Critical, "96: the critical message.");
            var missed = WorldSession.TrapStep(rpu, none, 2, Along(1), dude, new CombatTests.Scripted(1, 6));
            Assert(missed.Events.Length == 0 && missed.Rolled, "The failed d10 check must report its roll without emitting a trap event.");
            Assert(WorldSession.TrapStep(Trap, none, 2, Along(1), dude, new CombatTests.Scripted(5)).Events.Single() is { Critical: false }, "Vanilla draws no d100.");
            var stepped = WorldSession.TrapStep(rpu, none with { Noticed = true }, 0, Trap.Tile, light, new CombatTests.Scripted(1));
            Assert(stepped.Events.Single() == new TrapEvent(TrapEventKind.Avoided, rpu.Sid) && stepped.Damage == 0 && stepped.State.Sprung, "Light Step and a 1: no spear, the trap spent.");
            var unlucky = WorldSession.TrapStep(rpu, none with { Noticed = true }, 0, Trap.Tile, light, new CombatTests.Scripted(0, 6, 3));
            Assert(unlucky.Events.Single() == new TrapEvent(TrapEventKind.Hit, rpu.Sid, 3, Trap.Tile), "A 0: the spear flies.");
            var bare = WorldSession.TrapStep(rpu, none with { Noticed = true }, 0, Trap.Tile, dude, new CombatTests.Scripted(1, 6, 2));
            Assert(bare.Events.Single().Kind == TrapEventKind.Hit, "Without the perk the random(0, 1) is still drawn and the spear flies.");
            Assert(WorldSession.TrapStep(Trap, none with { Noticed = true }, 0, Trap.Tile, light, new CombatTests.Scripted(6, 2)).Events.Single().Kind == TrapEventKind.Hit,
                "Vanilla ignores Light Step.");
        });
        check("a fight's move runs each entered hex's traps: a notice ends the walk there for the AP of the hexes walked; a spear can kill the walker", () =>
        {
            int Tile(int i) => Along(i);
            var mover = new CombatantState("p", "p", null, 0, true, Tile(0), 0, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 30);
            var other = new CombatantState("a", "a", null, 1, false, Tile(8), 0, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 30);
            var fight = new CombatSession(new[] { mover, other }, new HexNavigation(Array.Empty<MapObject>(), 0), new Low(), "p");
            int steps = 0;
            fight.Entered = (who, hex) => ++steps == 2 ? (true, 0, new CombatEvent[] { new TrapTriggered(who.Id, 7, TrapEventKind.Noticed, 0, null) }, true) : (false, 0, Array.Empty<CombatEvent>(), false);
            int ap = mover.ActionPoints;
            var moved = fight.Execute(CombatActionProposal.Move("p", Tile(4))).Events;
            Assert(moved.OfType<CombatantMoved>().Single() is { ActionPointsSpent: 2 } m && m.To == m.Path[1] && m.Path.Length == 2 && mover.Hex == m.To && mover.ActionPoints == ap - 2
                && moved.OfType<TrapTriggered>().Single().Kind == TrapEventKind.Noticed, "Stopped on the second hex for 2 AP, the notice logged after the move.");
            fight.Entered = (who, hex) => (false, 40, new CombatEvent[] { new TrapTriggered(who.Id, 7, TrapEventKind.Hit, 40, hex) }, true);
            var killed = fight.Execute(CombatActionProposal.Move("p", Tile(5))).Events;
            Assert(killed.OfType<CombatantDied>().Single() == new CombatantDied("p", CombatSession.TrapKiller, 0) && killed.OfType<CombatantMoved>().Single().Path.Length == 1
                && fight.Turn.Over, "The spear kills it on its first hex; no XP.");
        });
        check("in a world fight the traps run on the fight's copy: a notice halts the player and shows the plate, dropped with the fight", () =>
        {
            var world = World();
            var fight = world.BeginCombat(WorldCombatTests.NearAnt(world), WorldCombatTests.Spear(), new Low());
            for (int guard = 0; guard < 10 && fight.Active is not { IsPlayer: true }; guard++) ProvisionalMeleeBehavior.TakeTurn(fight);
            var events = fight.Execute(CombatActionProposal.Move("player", Trap.Tile)).Events;
            Assert(events.OfType<TrapTriggered>().Single() is { Kind: TrapEventKind.Noticed, CombatantId: "player" } && events.OfType<CombatantMoved>().Single().Path.Length == 1
                && Plate(world) == TrapPlate.Armed, "A d10 of 1: seen on the first step, which ends the walk.");
            world.AbandonCombat();
            Assert(Plate(world) == TrapPlate.Hidden && Saved(world).Traps == null, "Dropped with the fight.");
        });
        check("wandering creatures run the traps of their walk: a spear hurts or kills them (no XP, a trapped corpse the checkpoint keeps)", () =>
        {
            int near = WanderTile(99, 103), first = OriginalPathfinder.TileInDirection(near, 3, 1), second = OriginalPathfinder.TileInDirection(near, 3, 2);
            TempleTrapProfile Two(MapDocument map) => TempleTrapProfile.For(new TempleTrap(1, 172, "scripts/atsrtrp0.int", first, 0, 0, 4, Along(9)),
                new TempleTrap(2, 173, "scripts/atsrtrp1.int", second, 0, 0, 5, Along(9)));
            var world = new WorldSession(_ => WorldCombatTests.Map(), new[] { 3, 126 }, trapProfile: Two);
            // Timers 1/5/5 s; at tick 10 the near ant walks rotation 3, 2 hexes: first hex PE 2 misses (3), AG 4 fails (5), 4
            // damage; second hex the same, 8 in all on its 6 HP: it dies there and draws no next timer.
            var random = new CombatTests.Scripted(1, 5, 5, 3, 2, 3, 5, 4, 3, 5, 4);
            world.AdvanceTime(10, random);
            Assert(random.Left == 0 && world.Defeated.Single() is { Key: "map3:near-ant", Trapped: true } d && d.Hex == second && world.CombatExperience == 0
                && world.WanderTrapEvents.Count(e => e.Event.Kind == TrapEventKind.Hit) == 2 && !world.WanderTimers.ContainsKey("map3:near-ant"), "Killed by the second spear.");
            WorldCheckpoint saved = Saved(world);
            var restored = WorldSession.Restore(_ => WorldCombatTests.Map(), new[] { 3, 126 }, saved, "catalog", trapProfile: Two);
            Assert(restored.Defeated.Single().Trapped && restored.Experience == world.Experience, "A trapped corpse gives no XP and loads.");
            Reject(() => WorldSession.Restore(_ => WorldCombatTests.Map(), new[] { 3, 126 }, saved with { Combat = saved.Combat! with { Defeated = new[] { world.Defeated.Single() with { Trapped = false } } } },
                "catalog", trapProfile: Two), "An untrapped corpse without its XP accepted.");
            var hurt = new WorldSession(_ => WorldCombatTests.Map(), new[] { 3, 126 }, trapProfile: map => TempleTrapProfile.For(new TempleTrap(1, 172, "scripts/atsrtrp0.int", first, 0, 0, 4, Along(9))));
            hurt.AdvanceTime(10, new CombatTests.Scripted(1, 5, 5, 3, 2, 3, 5, 4, 4));
            Assert(hurt.Survivors.Single() is { Key: "map3:near-ant", HitPoints: 2 } v && v.Hex == second && hurt.Defeated.Count == 0, "One spear: 2 HP left, the walk goes on.");
        });
        check("discovered armed traps are avoided by exploration routes unless chosen deliberately as destination, and cleared on disarm/spring", () =>
        {
            var world = World();
            Assert(world.Current.Doors.Navigation(0).FindRoute(Along(2), Along(4)).Tiles.SequenceEqual(new[] { Along(2), Trap.Tile, Along(4) }),
                "Hidden trap must remain transparent to exploration routing.");
            Step(world, Along(2), 1);
            Assert(Plate(world) == TrapPlate.Armed, "Trap should now be armed.");
            HexNavigation nav = world.Current.Doors.Navigation(0);
            Assert(nav.IsHazard(Trap.Tile), "Armed trap must be marked as hazard.");
            HexRoute beyond = nav.FindRoute(Along(2), Along(4));
            Assert(beyond.Status == RouteStatus.Ready && !beyond.Tiles.Contains(Trap.Tile) && beyond.Tiles.Length == 4,
                "Route past an armed trap must automatically detour around it.");
            HexRoute deliberate = nav.FindRoute(Along(2), Trap.Tile);
            Assert(deliberate.Status == RouteStatus.Ready && deliberate.Tiles.SequenceEqual(new[] { Along(2), Trap.Tile }),
                "Choosing the armed trap hex itself as destination must remain reachable.");
            HexRoute offTrap = nav.FindRoute(Trap.Tile, Along(4));
            Assert(offTrap.Status == RouteStatus.Ready && offTrap.Tiles[0] == Trap.Tile, "Actor standing on an armed trap must still be able to step off.");

            // Without any detour around the armed trap, non-trap destinations stay unreachable instead of stepping through it.
            int[] wallAroundTarget = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(Along(4), d)!.Value)
                .Where(h => h != Trap.Tile).ToArray();
            var chokeMap = WorldCombatTests.Map();
            var chokeObjects = chokeMap.ObjectLayers[0].Objects.Concat(wallAroundTarget.Select((h, i) => CombatTests.Blocker(h, 3, 0x03000001, $"choke:{i}"))).ToArray();
            chokeMap = chokeMap with { ObjectLayers = new[] { chokeMap.ObjectLayers[0] with { Objects = chokeObjects, DeclaredCount = chokeObjects.Length } } };
            var choked = new WorldSession(_ => chokeMap, new[] { 3, 126 }, trapProfile: Profile);
            choked.Current.Travel.Arrive(new(3, 0, Along(2), 0));
            choked.EnterTrapHex(new CombatTests.Scripted(1));
            HexNavigation chokedNav = choked.Current.Doors.Navigation(0);
            Assert(chokedNav.FindRoute(Along(2), Along(4)).Status == RouteStatus.Unreachable,
                "Without a detour, destination beyond an armed trap must not route through the trap accidentally.");
            Assert(chokedNav.FindRoute(Along(2), Trap.Tile).Status == RouteStatus.Ready,
                "Deliberately choosing the armed trap in a choke point still targets it.");

            world.DisarmTrap(Trap.Sid, new CombatTests.Scripted(1), false);
            Assert(Plate(world) == TrapPlate.Disarmed && !world.Current.Doors.Navigation(0).IsHazard(Trap.Tile)
                && world.Current.Doors.Navigation(0).FindRoute(Along(2), Along(4)).Tiles.SequenceEqual(new[] { Along(2), Trap.Tile, Along(4) }),
                "Disarming the trap restores straight traversal.");
        });
        check("combat pathing (player and AI) and wandering NPCs avoid discovered armed traps unless the player deliberately targets the trap", () =>
        {
            var world = World();
            Step(world, Along(2), 1);
            Assert(Plate(world) == TrapPlate.Armed, "Armed trap before fight.");
            var fight = world.BeginCombat(WorldCombatTests.NearAnt(world), WorldCombatTests.Spear(), new Low());
            CombatantState player = fight.Get("player");
            int[]? detour = fight.Movement.Path(player, Along(4));
            Assert(detour != null && !detour.Contains(Trap.Tile) && detour.Length == 3,
                "Combat move past an armed trap must detour around it.");
            int[]? deliberate = fight.Movement.Path(player, Trap.Tile);
            Assert(deliberate != null && deliberate.SequenceEqual(new[] { Trap.Tile }),
                "Combat move targeting the armed trap deliberately must reach it.");
            int[]? ranged = fight.Movement.Path(player, h => h == Trap.Tile || h == Along(4));
            Assert(ranged != null && !ranged.Contains(Trap.Tile),
                "Generic combat goal predicates must not accidentally land on an armed trap.");
            Assert(!fight.Movement.Follows(player, new[] { Trap.Tile, Along(4) }),
                "Explicit multi-step combat path must not cross an armed trap mid-route.");

            // AI combatant navigating past an armed trap routes around it rather than stepping on it.
            int aiStart = Along(4);
            var aiPlayer = new CombatantState("p", "p", null, 0, true, Along(1), 0, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 30);
            var aiFoe = new CombatantState("npc", "npc", 0x0100017E, 1, false, aiStart, 0, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 20)
                { Ai = AiTests.Rat() };
            var aiNav = new HexNavigation(Array.Empty<MapObject>(), 0, hazardHexes: new[] { Trap.Tile });
            var aiSession = new CombatSession(new[] { aiFoe, aiPlayer }, aiNav, new Low(), "npc");
            CombatAi.TakeTurn(aiSession);
            Assert(!aiSession.Log.OfType<CombatantMoved>().Any(m => m.CombatantId == "npc" && m.Path.Contains(Trap.Tile)),
                "Combat AI must route around discovered armed traps.");

            // Wandering NPCs avoid a trap once discovered (whether noticed by the player or by an NPC).
            int near = WanderTile(99, 103), first = OriginalPathfinder.TileInDirection(near, 3, 1), second = OriginalPathfinder.TileInDirection(near, 3, 2);
            TempleTrapProfile One(MapDocument map) => TempleTrapProfile.For(new TempleTrap(1, 172, "scripts/atsrtrp0.int", first, 0, 1, 4, Along(9)));
            var wanderWorld = new WorldSession(_ => WorldCombatTests.Map(), new[] { 3, 126 }, trapProfile: One);
            wanderWorld.Current.Travel.Arrive(new(3, 0, OriginalPathfinder.TileInDirection(first, 1, 1), 0));
            Assert(wanderWorld.EnterTrapHex(new Low()).Events.Any(e => e.Kind == TrapEventKind.Noticed), "Trap discovered.");
            wanderWorld.Current.Travel.Arrive(new(3, 0, Start, 0));
            // Ant attempts rotation 3 distance 2 -> straight path crosses `first`, so OriginalPathfinder detours around `first`.
            wanderWorld.AdvanceTime(10, new CombatTests.Scripted(1, 5, 5, 3, 2, 5));
            Assert(wanderWorld.Defeated.Count == 0 && wanderWorld.WanderTrapEvents.Count == 0
                && wanderWorld.Survivors.Single() is { Key: "map3:near-ant" } ant && ant.Hex == second,
                "Wandering NPC must detour around the discovered armed trap instead of triggering it.");
        });
    }

    sealed class Low : ICombatRandom { public int Between(int min, int max) => min; }
}
