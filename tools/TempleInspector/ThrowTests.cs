using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>The spear's second attack: CE's throw rules, the line of fire, the stray shot and the spear left on the ground.</summary>
internal static class ThrowTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static readonly int Centre = 20100;
    static CombatWeapon Spear() => CombatWeapon.Primary("Spear", WeaponPrototypeData.Read(CombatTests.Spear()));
    static CombatWeapon Thrown() => CombatWeapon.Secondary("Spear", WeaponPrototypeData.Read(CombatTests.Spear()))!;
    static CombatantState Hero(CombatWeapon weapon, Special? special = null)
    {
        var stats = DerivedCombatStats.ForCharacter(special ?? Special.Neutral);
        return new("player", "p", null, 0, true, Centre, 0, stats, weapon, stats.MaxHitPoints);
    }
    static CombatantState AntAt(int hex, string key = "ant") =>
        CombatantState.FromMapCritter(CombatTests.Critter(hex, 0x0100017E, 6, 1, key), CritterPrototypeData.Read(CombatTests.AntPrototype()), key);
    static CombatSession Fight(HexNavigation navigation, ICombatRandom random, params CombatantState[] combatants) => new(combatants, navigation, random, "player");
    static HexNavigation Open() => new(Array.Empty<MapObject>(), 0);

    public static void Run(Action<string, Action> check)
    {
        check("the spear's second attack is CE's throw: Throwing skill, its second range and AP, no melee damage bonus, at most 3 x ST hexes away", () =>
        {
            CombatWeapon thrust = Spear(), thrown = Thrown();
            Assert(!thrust.Throws && thrust.Range == 2 && thrust.ActionPoints == 4 && thrust.SkillIndex == DerivedCombatStats.MeleeWeapons && thrust.AddsMeleeDamage, "The thrust.");
            Assert(thrown.Throws && thrown.IsSecondary && thrown.Range == 8 && thrown.ActionPoints == 6 && thrown.SkillIndex == DerivedCombatStats.Throwing
                && !thrown.AddsMeleeDamage && thrown.IsRanged && thrown.MinDamage == thrust.MinDamage && thrown.MaxDamage == thrust.MaxDamage, "The throw.");
            Assert(CombatWeapon.Secondary("Pistola", WeaponPrototypeData.Read(CombatTests.Pistol())) == null, "No second attack, no second mode.");
            Assert(CombatSession.Range(Hero(thrown)) == 8 && CombatSession.Range(Hero(thrown, new Special(2, 5, 5, 5, 5, 5, 5))) == 6
                && CombatSession.Range(Hero(thrust, new Special(1, 5, 5, 5, 5, 5, 5))) == 2, "ST 5: 8 hexes; ST 2: 6; a thrust keeps its reach.");
            var estimate = DamageCalculator.Estimate(Hero(thrown, new Special(10, 5, 5, 5, 5, 5, 5)), AntAt(Centre + 600));
            Assert(estimate.MaxRoll == thrust.MaxDamage, "Melee damage never joins a throw.");
        });
        check("a throw that hits leaves the spear on the struck creature's hex; without the world the hand falls back to its bare blow", () =>
        {
            CombatantState hero = Hero(Thrown()), ant = AntAt(Centre + 600);
            var fight = Fight(Open(), new CombatTests.Scripted(1, 5), hero, ant);
            CombatActionPreview preview = fight.Preview(CombatActionProposal.Attack("player", "ant"));
            Assert(preview.Status == CombatActionStatus.Ready && preview.ActionPointCost == 6 && preview.ToHit!.SkillIndex == DerivedCombatStats.Throwing, "Three hexes away, 6 AP.");
            fight.Execute(CombatActionProposal.Attack("player", "ant"));
            Assert(fight.Log.OfType<AttackResolved>().Single().Hit && fight.Log.OfType<WeaponThrown>().Single() is { Weapon: "Spear" } thrown && thrown.LandingHex == ant.Hex
                && hero.Weapon is { Pid: null, Name: "Desarmado" }, "Hit: on the ant's hex, the hand empty.");
        });
        check("a missed throw flies on its range past the target (CE _tile_num_beyond) and strikes the first creature beyond it, which keeps the spear", () =>
        {
            CombatantState hero = Hero(Thrown()), ant = AntAt(Centre + 600);
            int landing = OriginalStraightPath.TileBeyond(Centre, ant.Hex, 8);
            Assert(FalloutGrid.Distance(Centre, landing) == 8 && FalloutGrid.Distance(ant.Hex, landing) == 5, "Eight hexes out, five past the ant.");
            var fight = Fight(Open(), new CombatTests.Scripted(100), hero, ant);
            fight.Execute(CombatActionProposal.Attack("player", "ant"));
            Assert(!fight.Log.OfType<StrayHit>().Any() && fight.Log.OfType<WeaponThrown>().Single().LandingHex == landing, "Nobody beyond: it lands eight hexes out.");

            hero = Hero(Thrown()); ant = AntAt(Centre + 600);
            CombatantState behind = AntAt(OriginalStraightPath.TileBeyond(Centre, ant.Hex, 5), "behind");
            fight = Fight(Open(), new CombatTests.Scripted(100, 7), hero, ant, behind);
            fight.Execute(CombatActionProposal.Attack("player", "ant"));
            Assert(fight.Log.OfType<StrayHit>().Single() is { TargetId: "behind", DamageRoll: 7 } stray && behind.HitPoints == Math.Max(0, 6 - stray.Damage) && ant.HitPoints == 6
                && fight.Log.OfType<WeaponThrown>().Single().LandingHex == behind.Hex, "The ant behind takes the stray throw, which lands on its hex.");
        });
        check("CE _combat_check_bad_shot: a wall in the line refuses a throw or a reach-2 thrust; each standing creature in the way costs a throw 10 to hit", () =>
        {
            var wall = new HexNavigation(new[] { CombatTests.Blocker(Centre + 200, 3, 0x03000001, "wall") }, 0);
            Assert(Fight(wall, new CombatTests.Scripted(), Hero(Thrown()), AntAt(Centre + 600)).Preview(CombatActionProposal.Attack("player", "ant")).Status == CombatActionStatus.AimBlocked,
                "Throw over a wall: refused.");
            Assert(Fight(wall, new CombatTests.Scripted(), Hero(Spear()), AntAt(Centre + 400)).Preview(CombatActionProposal.Attack("player", "ant")).Status == CombatActionStatus.AimBlocked,
                "The spear's reach of 2 past a wall: refused.");
            var thrown = Hero(Thrown());
            int clear = Fight(Open(), new CombatTests.Scripted(), thrown, AntAt(Centre + 600)).Preview(CombatActionProposal.Attack("player", "ant")).ToHit!.DistanceModifier;
            thrown = Hero(Thrown());
            CombatActionPreview crowded = Fight(Open(), new CombatTests.Scripted(), thrown, AntAt(Centre + 600), AntAt(Centre + 200, "between"))
                .Preview(CombatActionProposal.Attack("player", "ant"));
            Assert(crowded.Status == CombatActionStatus.Ready && crowded.ToHit!.DistanceModifier == clear - 10, "One ant in the way: -10.");
            var shoot = new HexNavigation(new[] { CombatTests.Blocker(Centre + 200, 2, 0x02000001, "bush") with { Header = CombatTests.Blocker(Centre + 200, 2, 0x02000001, "bush").Header with { Flags = HexNavigation.NoBlock } } }, 0);
            Assert(shoot.Walkable(Centre + 200) && shoot.ShotBlockersAt(Centre + 200).Count == 1, "Scenery walkers pass but shots do not (no shoot-through flag).");
            var through = new HexNavigation(new[] { CombatTests.Blocker(Centre + 200, 2, 0x02000001, "grass") with { Header = CombatTests.Blocker(Centre + 200, 2, 0x02000001, "grass").Header with { Flags = HexNavigation.NoBlock | HexNavigation.ShootThru } } }, 0);
            Assert(through.ShotBlockersAt(Centre + 200).Count == 0, "Walk- and shoot-through scenery stops nothing.");
        });
        check("in the world a held spear switches to its throw; thrown, it leaves the hand and the bag for the ground, survives the checkpoint and is picked up beside it", () =>
        {
            var world = DuelRulesTests.WorldWithSpear();
            CarriedItem spear = world.Carried.Single(c => c.Source.Header.Pid == 7);
            Assert(world.ToggleAttackMode(false) == HandStatus.NoItem, "Bare hand: nothing to switch.");
            world.Wield(spear, Hand.Left, false);
            Assert(world.ToggleAttackMode(true) == HandStatus.Busy && world.ToggleAttackMode(false) == HandStatus.Ready && world.UsesSecondMode(Hand.Left)
                && world.PlayerWeapon() is { Throws: true, ActionPoints: 6 }, "The spear's throw.");
            Assert(world.ToggleAttackMode(false) == HandStatus.Ready && !world.PlayerWeapon().Throws && world.ToggleAttackMode(false) == HandStatus.Ready, "Back and forth.");
            // CycleAttackMode walks: Thrust -> Thrust (Aimed) -> Throw -> Throw (Aimed) -> Thrust; ToggleAttackMode stays strict 2-state.
            world.ToggleAttackMode(false); // return to Thrust
            Assert(!world.UsesSecondMode(Hand.Left) && !world.UsesAimedMode(Hand.Left), "Starts on Thrust.");
            Assert(world.CycleAttackMode(false) == HandStatus.Ready && !world.UsesSecondMode(Hand.Left) && world.UsesAimedMode(Hand.Left), "1 -> Thrust Aimed.");
            Assert(world.CycleAttackMode(false) == HandStatus.Ready && world.UsesSecondMode(Hand.Left) && !world.UsesAimedMode(Hand.Left), "2 -> Throw.");
            Assert(world.CycleAttackMode(false) == HandStatus.Ready && world.UsesSecondMode(Hand.Left) && world.UsesAimedMode(Hand.Left), "3 -> Throw Aimed.");
            Assert(world.CycleAttackMode(false) == HandStatus.Ready && !world.UsesSecondMode(Hand.Left) && !world.UsesAimedMode(Hand.Left), "4 -> back to Thrust.");
            world.ToggleAttackMode(false); // put back on Throw before the shut-door throw assertion below.
            // The closed door (hex 20300) stands between the player (20100) and the near ant (20700).
            var shut = world.BeginCombat(new CombatEncounter(world.Location, new[] { "map3:near-ant" }, "player"), world.PlayerWeapon(), new CombatTests.Scripted());
            Assert(shut.Preview(CombatActionProposal.Attack("player", "map3:near-ant")).Status == CombatActionStatus.AimBlocked, "The closed door blocks the throw.");
            world.AbandonCombat();
            Assert(world.Current.Doors.Toggle("map3:door", 20301, 0, false) == DoorUseStatus.Ready, "Door opened.");
            var fight = world.BeginCombat(new CombatEncounter(world.Location, new[] { "map3:near-ant" }, "player"), world.PlayerWeapon(), new CombatTests.Scripted(1, 5));
            CombatantState player = fight.Get("player"), ant = fight.Get("map3:near-ant");
            CombatActionPreview throwing = fight.Preview(CombatActionProposal.Attack("player", ant.Id));
            Assert(throwing.Status == CombatActionStatus.Ready && throwing.ActionPointCost == 6, $"A throw at the near ant ({throwing.Status}).");
            fight.Execute(CombatActionProposal.Attack("player", ant.Id));
            WeaponThrown thrown = fight.Log.OfType<WeaponThrown>().Single();
            var (map, row) = world.GroundItems.Single();
            Assert(thrown.LandingHex == ant.Hex && world.Held(Hand.Left) == null && player.Weapon.Pid == null && !world.Carried.Any(c => c.Source.Header.Pid == 7)
                && map == 3 && row.Place == new ActorLocation(3, 0, ant.Hex, 0) && row.Quantity == 1
                && world.Current.Items.Balance(row.OwnerKey, row.ItemKey) is { Carried: 0, OnGround: 1 }, "Out of the hand and the bag, on the ant's hex.");
            Assert(world.CanPickUp(3, world.GroundItems.Single().Item, false) == ItemTakeStatus.TooFar, "Three hexes away: out of reach.");
            world.AbandonCombat();
            var saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            WorldSession Load(WorldCheckpoint checkpoint) => WorldSession.Restore(_ => DuelRulesTests.WorldWithSpearMap(), new[] { 3, 126 }, checkpoint, "catalog");
            SavedArea area = saved.Areas.Single(a => a.Map == 3);
            Assert(area.Ground is { Length: 1 } && Load(saved).GroundItems.Single().Item == row, "The ground row comes back.");
            foreach (GroundItem[]? bad in new[] { new[] { row with { Quantity = 2 } }, new[] { row with { Place = row.Place with { Map = 99 } } },
                new[] { row with { Place = row.Place with { Rotation = 1 } } }, new[] { row, row }, Array.Empty<GroundItem>() })
                try { Load(saved with { Areas = saved.Areas.Select(a => a.Map == 3 ? a with { Ground = bad } : a).ToArray() }); throw new Exception("Forged ground accepted."); }
                catch (InvalidDataException) { }
            world.Current.Travel.Arrive(new(3, 0, 20100, 0));
            Assert(world.CanPickUp(3, row, false) == ItemTakeStatus.TooFar && world.CanPickUp(3, row, true) == ItemTakeStatus.Busy, "Too far, or walking.");
            world.Current.Travel.Arrive(new(3, 0, 20500, 0));
            ItemTakeStatus picked = world.PickUp(3, row, false);
            Assert(picked == ItemTakeStatus.Ready && world.GroundItems.Length == 0 && world.Carried.Any(c => c.Source.Header.Pid == 7)
                && world.Held(Hand.Left) == null, $"Picked up into the bag, not the hand ({picked}).");
            world.Reset();
            Assert(world.GroundItems.Length == 0, "A new game leaves nothing on the ground.");
        });
        check("CE _report_explosion (the dude as source): kills give their XP, none when the blast kills him too; survivors hold him as their danger; outside combat the first survivor starts the fight", () =>
        {
            // In combat: a passive ant that survives the blast turns on the player; the killed one gives its experience.
            CombatantState hero = Hero(Spear()), hurt = AntAt(Centre + 1000, "hurt"), slain = AntAt(Centre + 1200, "slain");
            hurt.Passive = true;
            var fight = Fight(Open(), new CombatTests.Scripted(1, 80), hero, hurt, slain);
            Assert(hurt.WhoHitMe == null, "A passive ant holds no danger before the blast.");
            fight.ApplyExplosion(hurt.Hex, 1, 1, 80);
            CombatantDied died = fight.Log.OfType<CombatantDied>().Single();
            Assert(hurt.Alive && !hurt.Passive && hurt.WhoHitMe == "player" && !slain.Alive && died.CombatantId == "slain"
                && died.KillerId == CombatSession.ExplosionKiller && died.Experience == slain.Experience && slain.Experience > 0
                && fight.Turn.ExperienceAwarded == slain.Experience && !fight.Turn.Over, $"In-combat blast: {died.KillerId} {died.Experience} XP.");
            // The blast that kills the dude gives nothing (_combat_give_exps returns for a dead dude).
            CombatantState doomed = Hero(Spear()), beside = AntAt(Centre + 200, "beside");
            var lethal = Fight(Open(), new CombatTests.Scripted(400, 400), doomed, beside);
            lethal.ApplyExplosion(Centre, 1, 400, 400);
            Assert(!doomed.Alive && !beside.Alive && lethal.Turn.ExperienceAwarded == 0
                && lethal.Log.OfType<CombatantDied>().All(d => d.Experience == 0 && d.KillerId == CombatSession.ExplosionKiller), "A lethal blast gives no XP.");

            // Outside combat: a survivor requests the fight and attacks first; a kill gives its XP and survives a save.
            var world = DuelRulesTests.WorldWithSpear();
            MapObject near = world.Current.Map.AllObjects.Single(o => o.Key == "map3:near-ant");
            var at = new ActorLocation(3, near.Header.Elevation, near.Header.Tile, 0);
            var scratch = world.ApplyExplosion(at, 0, 0, 0, 0, new CombatTests.Scripted(0), out bool died0);
            CombatEncounter? provoked = world.ExplosionEncounter();
            Assert(!died0 && scratch.Hits.Single() is { TargetId: "map3:near-ant", Damage: 0 } && provoked is { InitiatorKey: "map3:near-ant" }
                && provoked.FoeKeys[0] == "map3:near-ant" && provoked.UnawareKeys?.Contains("map3:near-ant") != true && world.ExplosionEncounter() == null,
                "The struck ant requests the fight once.");
            var opened = world.BeginCombat(provoked!, world.PlayerWeapon(), new CombatTests.Scripted());
            Assert(opened.Active?.Id == "map3:near-ant" && opened.Get("map3:near-ant").WhoHitMe == "player", "The struck ant acts first, against the player.");
            world.AbandonCombat();
            int before = world.Experience;
            world.ApplyExplosion(at, 0, 400, 400, 0, new CombatTests.Scripted(400), out bool died1);
            int gained = CritterPrototypeData.Read(world.Current.Map.Prototypes.Single(p => p.Pid == near.Header.Pid)).Experience;
            Assert(!died1 && world.IsDefeated(3, "map3:near-ant") && world.Defeated.Single().Trapped == false && gained > 0
                && world.Experience == before + gained && world.CombatExperience == gained && world.ExplosionEncounter() == null, "The blast's kill gives its XP.");
            var restored = WorldSession.Restore(_ => DuelRulesTests.WorldWithSpearMap(), new[] { 3, 126 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog");
            Assert(restored.CombatExperience == gained && restored.IsDefeated(3, "map3:near-ant"), "The explosion kill and its XP load back.");
        });
        check("carried items (equipped weapons, grants and stacks) can be dropped on the ground and picked back up; plastic explosives can be wielded in hands and detonated in exploration or turn-based combat", () =>
        {
            var world = DuelRulesTests.WorldWithSpear();
            CarriedItem spear = world.Carried.Single(c => c.Source.Header.Pid == 7);
            world.Wield(spear, Hand.Left, false);
            Assert(world.CanDropItem(spear, 1, true) == ItemTakeStatus.Busy && world.CanDropItem(spear, 2, false) == ItemTakeStatus.InvalidQuantity
                && world.CanDropItem(spear, 1, false) == ItemTakeStatus.Ready, "Drop guards.");
            Assert(world.DropItem(spear, 1, false) == ItemTakeStatus.Ready && world.Held(Hand.Left) == null
                && !world.Carried.Any(c => c.Source.Header.Pid == 7) && world.GroundItems.Length == 1,
                "Dropping an equipped spear unwields it and places it on the current hex.");
            GroundItem dropped = world.GroundItems.Single().Item;
            Assert(world.PickUp(3, dropped, false) == ItemTakeStatus.Ready && world.GroundItems.Length == 0
                && world.Carried.Any(c => c.Source.Header.Pid == 7), "Picked back up from the ground.");

            // Manual encounter includes unaware foes that do not perceive the player and allows immediate LeaveCombat.
            CombatEncounter? manual = world.FindManualEncounter(world.Location);
            Assert(manual != null && manual.InitiatorKey == "player" && manual.UnawareKeys != null && manual.UnawareKeys.Count > 0, "Manual encounter found.");
            var manualFight = world.BeginCombat(manual!, world.PlayerWeapon(), new CombatTests.Scripted(50));
            Assert(!manualFight.AwareEnemies(manualFight.Get("player")).Any(), "Far foes behind closed doors do not perceive the player.");
            CombatActionResult left = manualFight.Execute(CombatActionProposal.LeaveCombat("player"));
            Assert(left.Status == CombatActionStatus.Ready && manualFight.Turn.Over && manualFight.Left
                && world.CommitCombat(manualFight) == CombatCommitStatus.Ready && world.Survivors.Count == 0,
                "Leaving manual combat with untouched unaware foes succeeds and leaves no survivor delta.");

            // Combat explosion AoE damages combatants within blast radius and advances round clock by 50 ticks.
            CombatantState hero = Hero(Spear()), ant = AntAt(Centre + 800);
            var fight = Fight(Open(), new CombatTests.Scripted(60, 60), hero, ant);
            long startTicks = fight.GameTime;
            fight.Execute(CombatActionProposal.EndTurn("player"));
            fight.Execute(CombatActionProposal.EndTurn("ant"));
            Assert(fight.GameTime == startTicks + PoisonRules.CombatRoundTicks, "One full combat round advances GameTime by 50 ticks (5 seconds).");
            CombatEvent[] blast = fight.ApplyExplosion(ant.Hex, 3, 40, 80, 10);
            Assert(blast.OfType<ExplosionTriggered>().Single().Hits.Any(h => h.TargetId == "ant" && h.Damage >= 40)
                && !ant.Alive && fight.Turn.Over, "Explosion AoE in combat kills the ant and ends the fight.");
        });
    }
}
