using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>The Sneak mode: CE sneakEventProcess, isWithinPerception against a sneaking dude, fights, Silent Death and checkpoints.</summary>
internal static class SneakTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static void Reject(Action action, string message) { try { action(); } catch (InvalidDataException) { return; } throw new Exception(message); }
    static int Tile(int column, int row) => row * 200 + 199 - column;

    static WorldSession World() => new(_ => WorldCombatTests.Map(), new[] { 3, 126 });
    static WorldCheckpoint Saved(WorldSession world) => CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
    static WorldSession Load(WorldCheckpoint checkpoint) => WorldSession.Restore(_ => WorldCombatTests.Map(), new[] { 3, 126 }, checkpoint, "catalog");
    static CombatantState Fighter(string id, int team, bool player, int hex, DerivedCombatStats? stats = null) =>
        new(id, id, null, team, player, hex, 0, stats ?? DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 30);

    public static void Run(Action<string, Action> check)
    {
        check("isWithinPerception against the dude's sneak: a working one quarters each reach (one hex less above 120 Sneak), a failed one leaves two thirds", () =>
        {
            DudeSneak off = default, working = new(true, true, 100), expert = new(true, true, 121), failed = new(true, false, 100);
            Assert(off.Reach(25) == 25 && working.Reach(25) == 6 && expert.Reach(25) == 5 && failed.Reach(25) == 16
                && working.Reach(5) == 1 && expert.Reach(5) == 0 && failed.Reach(5) == 3 && working.Reach(10) == 2, "Reaches of a PE 5 watcher.");
            int watcher = Tile(100, 100), ahead6 = OriginalPathfinder.TileInDirection(watcher, 0, 6), ahead7 = OriginalPathfinder.TileInDirection(watcher, 0, 7);
            int behind1 = OriginalPathfinder.TileInDirection(watcher, 3, 1), behind2 = OriginalPathfinder.TileInDirection(watcher, 3, 2);
            bool Sees(int target, DudeSneak sneak, bool fight = false) => CritterSight.WithinPerception(watcher, 0, false, 5, target, fight, sneak);
            Assert(Sees(ahead7, off) && Sees(ahead6, working) && !Sees(ahead7, working) && Sees(ahead7, failed), "The front cone: 25, 6 and 16 hexes.");
            Assert(Sees(behind1, working) && !Sees(behind2, working) && !Sees(behind1, expert) && Sees(behind2, working, fight: true), "Behind: 1 hex, none above 120, 2 in a fight.");
        });
        check("sneakEventProcess: a success holds 60 s, a failure retries sooner the higher the skill; the critical die is drawn only from day 1", () =>
        {
            Assert(new[] { 80, 81, 101, 136, 171, 201, 251 }.Select(SneakRules.RetryTicks).SequenceEqual(new[] { 600, 400, 300, 200, 150, 120, 100 }), "Retry tiers.");
            long day0 = CriticalRules.GameStartTicks, day1 = CriticalRules.TicksPerDay;
            Assert(SneakRules.Check(40, 5, day0, new CombatTests.Scripted(40)) == (true, 600) && SneakRules.Check(90, 5, day0, new CombatTests.Scripted(91)) == (false, 400)
                && SneakRules.Check(140, 5, day0, new CombatTests.Scripted(100)) == (true, 600), "One d100 before day 1; above 100 Sneak the plain roll cannot fail.");
            var random = new CombatTests.Scripted(41, 100);
            Assert(SneakRules.Check(40, 5, day1, random) == (false, 600) && random.Left == 0, "Day 1 draws the critical die too.");
        });
        check("the Sneak mode in the world: on rolls at once, the event rolls again on game time, off forgets it; a fight refuses the toggle; leaving the map ends it", () =>
        {
            var world = World();
            Assert(!world.Sneaking && world.Sneak == default && world.Sheet.Skill(CharacterSkill.Sneak) == 20, "Off; Sneak 5 + 3 x AG 5.");
            long start = CriticalRules.GameStartTicks;
            Assert(world.ToggleSneak(new CombatTests.Scripted(20)) == SneakToggleStatus.Ready && world.Sneak == new DudeSneak(true, true, 20) && world.SneakNextCheck == start + 600, "A 20 works for 60 s.");
            world.AdvanceTime(599, sneakRandom: new CombatTests.Scripted());
            Assert(world.Sneak.Working, "No event before its time.");
            world.AdvanceTime(1, sneakRandom: new CombatTests.Scripted(21));
            Assert(world.Sneak == new DudeSneak(true, false, 20) && world.SneakNextCheck == start + 1200, "The event at 60 s fails on a 21: seen at two thirds, next in 60 s (Sneak 20).");
            world.AdvanceTime(1500);
            Assert(world.SneakNextCheck == start + 1200, "Without a random source the due event waits.");
            world.AdvanceTime(1, sneakRandom: new CombatTests.Scripted(1, 1));
            Assert(world.Sneak.Working && world.SneakNextCheck == start + 2400, "Both due events roll at the next advance.");
            Assert(world.ToggleSneak(new CombatTests.Scripted()) == SneakToggleStatus.Ready && !world.Sneaking && world.Sneak == default, "Off draws nothing.");
            world.ToggleSneak(new CombatTests.Scripted(1));
            world.BeginCombat(WorldCombatTests.NearAnt(world), WorldCombatTests.Spear(), new Low());
            Assert(world.ToggleSneak(new CombatTests.Scripted()) == SneakToggleStatus.InCombat && world.Sneaking, "Not toggled in a fight here.");
            var traveller = new WorldSession(id => WorldTests.Map(id, id == 3 ? 126 : 3), new[] { 3, 126 });
            traveller.ToggleSneak(new CombatTests.Scripted(1));
            Assert(traveller.UseExit(false).Status == ExitStatus.Ready && traveller.CurrentMap == 126 && !traveller.Sneaking, "_queue_leaving_map clears it.");
        });
        check("a critter that would see the dude misses a working sneak: the far ant's front reach of 10 hexes drops to 2, a failed sneak leaves 6", () =>
        {
            int far = Tile(99, 150), spot = OriginalPathfinder.TileInDirection(far, 0, 5);
            WorldSession At(params int[] sneakRoll)
            {
                var world = World();
                world.Current.Travel.Arrive(new(3, 0, spot, 0));
                if (sneakRoll.Length > 0) world.ToggleSneak(new CombatTests.Scripted(sneakRoll));
                return world;
            }
            Assert(At().FindEncounter(At().Location) is { InitiatorKey: "map3:far-ant" }, "Plain: 5 hexes in front of a PE 2 ant.");
            var hidden = At(20);
            Assert(hidden.FindEncounter(hidden.Location) == null, "Sneaking: 10 / 4 = 2 hexes.");
            var clumsy = At(21);
            Assert(clumsy.FindEncounter(clumsy.Location) is { InitiatorKey: "map3:far-ant" }, "A failed sneak: 6 hexes still reach.");
        });
        check("a fight keeps the sneak: watchers that lose the dude let it leave, the event rolls after each round, and an applied fight hands it back", () =>
        {
            int Hex(int i) => OriginalPathfinder.TileInDirection(Tile(100, 100), 0, i);
            CombatSession Fight(ICombatRandom random, DudeSneak sneak, long next)
            {
                // The foe faces away (rotation 0, the dude behind it at 3 hexes): PE 5 x 2 around in a fight.
                var fight = new CombatSession(new[] { Fighter("p", 0, true, Hex(0)), Fighter("a", 1, false, Hex(3)) }, new HexNavigation(Array.Empty<MapObject>(), 0), random, "p");
                fight.BeginSneak(sneak, next);
                return fight;
            }
            long start = CriticalRules.GameStartTicks;
            Assert(Fight(new Low(), default, 0).Preview(CombatActionProposal.LeaveCombat("p")).Status == CombatActionStatus.EnemiesAware, "Plain: 3 hexes within 10.");
            var fight = Fight(new Low(), new DudeSneak(true, true, 20), start + 10);
            Assert(fight.Preview(CombatActionProposal.LeaveCombat("p")).Status == CombatActionStatus.Ready && !fight.AwareEnemies(fight.Get("p")).Any(), "Sneaking: 10 / 4 = 2 hexes.");
            var noisy = Fight(new High(), new DudeSneak(true, true, 20), start + 10);
            foreach (string id in new[] { noisy.Active!.Id, noisy.Combatants.Single(c => c.Id != noisy.Active!.Id).Id }) noisy.Execute(CombatActionProposal.EndTurn(id));
            Assert(noisy.PlayerSneak == new DudeSneak(true, false, 20) && noisy.SneakNext == start + 610
                && noisy.AwareEnemies(noisy.Get("p")).Any(), "After the round the event rolls a 100: failed, 10 x 2 / 3 = 6 hexes.");
            var world = World();
            world.ToggleSneak(new CombatTests.Scripted(1));
            var applied = world.BeginCombat(WorldCombatTests.NearAnt(world), WorldCombatTests.Spear(), new Low());
            Assert(applied.PlayerSneak == new DudeSneak(true, true, 20) && world.Sneak == applied.PlayerSneak, "The world's sneak enters the fight.");
        });
        check("Silent Death doubles the sneaking dude's melee damage on a back that does not have it as who hit it", () =>
        {
            var perk = DerivedCombatStats.ForCharacter(Special.Neutral) with { Perks = PerkRanks.None.With(new ChosenPerk(Perk.SilentDeath, 18)) };
            int Damage(bool sneaking, bool noticed, int targetRotation = 0)
            {
                CombatantState dude = Fighter("p", 0, true, Tile(100, 100), perk), foe = Fighter("a", 1, false, FalloutGrid.Neighbor(Tile(100, 100), 0)!.Value);
                var fight = new CombatSession(new[] { dude, foe }, new HexNavigation(Array.Empty<MapObject>(), 0), new Low(), "p");
                if (sneaking) fight.BeginSneak(new DudeSneak(true, false, 20), 0);
                foe.Rotation = targetRotation;
                if (!noticed) foe.WhoHitMe = null;
                return fight.Execute(CombatActionProposal.Attack("p", "a")).Events.OfType<AttackResolved>().Single().Damage;
            }
            int plain = Damage(false, false);
            Assert(plain > 0 && Damage(true, false) == 2 * plain, "From behind, unnoticed: doubled (the mode alone counts, working or not).");
            Assert(Damage(true, true) == plain && Damage(true, false, targetRotation: 3) == plain, "A foe that has the dude as its danger, or faces it, takes the plain blow.");
        });
        check("checkpoints keep the Sneak mode with its last roll and next event; forged events are refused; a reset turns it off", () =>
        {
            var world = World();
            Assert(Saved(world).Sneak == null, "Off saves nothing.");
            world.ToggleSneak(new CombatTests.Scripted(21));
            WorldCheckpoint saved = Saved(world);
            long start = CriticalRules.GameStartTicks;
            Assert(saved.Sneak == new SavedSneak(false, start + 600), "Saved.");
            var restored = Load(saved);
            Assert(restored.Sneak == new DudeSneak(true, false, 20) && restored.SneakNextCheck == start + 600, "Restored.");
            Reject(() => Load(saved with { Sneak = new SavedSneak(true, start + 601) }), "An event further than 60 s accepted.");
            Reject(() => Load(saved with { Sneak = new SavedSneak(true, start - 1) }), "An event before the game began accepted.");
            world.Reset();
            Assert(!world.Sneaking && Saved(world).Sneak == null, "Reset.");
        });
    }

    sealed class Low : ICombatRandom { public int Between(int min, int max) => min; }
    sealed class High : ICombatRandom { public int Between(int min, int max) => max; }
}
