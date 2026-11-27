using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>KLA-001 slice 29: CE radiation sickness (critter.cc _critter_check_rads, radiationEventProcess, _process_rads).</summary>
internal static class RadiationTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static WorldSession World() => new(_ => WorldCombatTests.Map(), new[] { 3, 126 });
    static WorldSession Reload(WorldSession world) => WorldSession.Restore(_ => WorldCombatTests.Map(), new[] { 3, 126 },
        CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog");
    const long Day = RadiationRules.TicksPerDay, Hour = RadiationRules.TicksPerHour;

    // Advances the clock to tick `to` in steps AdvanceTime accepts.
    static WorldTimeAdvance Until(WorldSession world, long to)
    {
        WorldTimeAdvance step = world.AdvanceTime(0);
        while (world.GameTime < to && !step.Died) step = world.AdvanceTime((int)Math.Min(int.MaxValue, to - world.GameTime));
        return step;
    }

    public static void Run(Action<string, Action> check)
    {
        check("RadAway and Rad-X in a fight cost the inventory's AP, Rad-X raises the fight's resistance and RadAway rolls addiction only when not addicted", () =>
        {
            var world = WorldDrugTests.World(carried: 0);
            // Hurt's script, then RadAway's addiction roll (5 within 10%), the ant's miss (99) and the spear's kill (1, 11).
            var fight = WorldDrugTests.Hurt(world, 5, 99, 1, 11);
            CombatantState hero = fight.Get("player");
            Assert(fight.Preview(CombatActionProposal.UseRadiationDrug("player", RadiationDrugProfile.RadXPid)).Status == CombatActionStatus.NoItem,
                "A fight without carried Rad-X offered it.");
            hero.RadXDoses = 1; hero.RadAwayDoses = 1; fight.PlayerRadAwayAddictionChance = 10;
            int ap = hero.ActionPoints, cost = fight.Preview(CombatActionProposal.UseRadiationDrug("player", RadiationDrugProfile.RadXPid)).ActionPointCost;
            // CE's inventory: opening it is the cost; the drugs taken while it stays open are free.
            fight.Execute(CombatActionProposal.OpenInventory("player"));
            Assert(fight.Preview(CombatActionProposal.UseRadiationDrug("player", RadiationDrugProfile.RadXPid)).ActionPointCost == 0, "A drug cost AP with the inventory open.");
            fight.Execute(CombatActionProposal.UseRadiationDrug("player", RadiationDrugProfile.RadXPid));
            var radAway = fight.Execute(CombatActionProposal.UseRadiationDrug("player", RadiationDrugProfile.RadAwayPid)).Events.OfType<RadiationDrugUsed>().Single();
            Assert(cost > 0 && hero.ActionPoints == ap - cost && hero.RadXDoses == 0 && hero.RadAwayDoses == 0 && fight.PlayerRadiationResistanceBonus == 50
                && radAway is { Pid: RadiationDrugProfile.RadAwayPid, AddictionRoll: 5 } && fight.PlayerRadAwayAddicted
                && fight.Log.OfType<RadiationDrugUsed>().First() is { Pid: RadiationDrugProfile.RadXPid, AddictionRoll: null },
                $"Radiation drugs in the fight: AP {hero.ActionPoints}/{ap} cost {cost}, bonus {fight.PlayerRadiationResistanceBonus}, {radAway}.");
            Assert(fight.Preview(CombatActionProposal.UseRadiationDrug("player", RadiationDrugProfile.RadAwayPid)).Status == CombatActionStatus.NoItem, "A used-up dose was offered.");
            WorldDrugTests.Win(fight);
            // Doses the dude does not carry cannot settle.
            Assert(world.CommitCombat(fight) == CombatCommitStatus.InvalidFight, "A fight's radiation drugs settled without carried units.");
            // Already addicted: the fight draws no roll (the script holds none for it).
            var addicted = WorldDrugTests.World(carried: 0);
            var second = WorldDrugTests.Hurt(addicted, 99, 1, 11);
            second.Get("player").RadAwayDoses = 1; second.PlayerRadAwayAddicted = true;
            var again = second.Execute(CombatActionProposal.UseRadiationDrug("player", RadiationDrugProfile.RadAwayPid)).Events.OfType<RadiationDrugUsed>().Single();
            Assert(again.AddictionRoll == null, "An addicted dude rolled addiction again.");
            WorldDrugTests.Win(second);
        });
        check("a RadAway addiction loads only with its queued withdrawal: a start within 14400 minutes, an end within 10080 (perk 57: -20 resistance)", () =>
        {
            var world = World();
            WorldCheckpoint saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            WorldSession Load(SavedDrugs drugs) => WorldSession.Restore(_ => WorldCombatTests.Map(), new[] { 3, 126 }, saved with { Drugs = drugs }, "catalog");
            long now = world.GameTime;
            var onset = Load(new SavedDrugs(new int[7], Array.Empty<SavedDrugEvent>(), true, new SavedWithdrawal(now + 14400 * 600L, true)));
            Assert(onset.RadAwayAddicted && !onset.InRadAwayWithdrawal && onset.ScriptVariable(IntVariableScope.GameGlobal, 25) == 1, "Addicted before the onset.");
            int resistance = world.Sheet.RadiationResistance;
            var withdrawal = Load(new SavedDrugs(new int[7], Array.Empty<SavedDrugEvent>(), true, new SavedWithdrawal(now + 10080 * 600L, false)));
            Assert(withdrawal.InRadAwayWithdrawal && withdrawal.Sheet.RadiationResistance == Math.Max(0, resistance - 20), "Withdrawal's -20 resistance.");
            foreach (var forged in new[]
            {
                new SavedDrugs(new int[7], Array.Empty<SavedDrugEvent>(), true, null),
                new SavedDrugs(new int[7], Array.Empty<SavedDrugEvent>(), null, new SavedWithdrawal(now + 600, true)),
                new SavedDrugs(new int[7], Array.Empty<SavedDrugEvent>(), true, new SavedWithdrawal(now + 14400 * 600L + 1, true)),
                new SavedDrugs(new int[7], Array.Empty<SavedDrugEvent>(), true, new SavedWithdrawal(now + 10080 * 600L + 1, false)),
            })
            {
                bool refused = false;
                try { Load(forged); } catch (InvalidDataException) { refused = true; }
                Assert(refused, "A forged RadAway addiction was accepted.");
            }
        });
        check("radiation levels and penalties are CE's: 100/200/400/600/1000 rads, Endurance +2..-8, the table row is level - 1", () =>
        {
            Assert(RadiationRules.Level(99) == 0 && RadiationRules.Level(100) == 1 && RadiationRules.Level(200) == 2 && RadiationRules.Level(400) == 3
                && RadiationRules.Level(600) == 4 && RadiationRules.Level(1000) == 5, "Levels.");
            Assert(RadiationRules.EnduranceModifiers.SequenceEqual(new[] { 2, 0, -2, -4, -6, -8 }), "Endurance modifiers.");
            Assert(RadiationRules.Penalties[0].All(v => v == 0) && RadiationRules.Penalties[5].SequenceEqual(new[] { -6, -5, -5, -5, -3, -6, -20, -10 }), "Penalty rows.");
        });
        check("a radiated dude rolls Endurance at midnight; a failure worsens the level, and its damage event comes 4..18 h later", () =>
        {
            var world = World();
            world.ExposeRadiation(450);
            int strength = world.Sheet.Effective.Strength, agility = world.Sheet.Effective.Agility, endurance = world.Sheet.Effective.Endurance;
            int hp = world.HitPoints, rate = world.Sheet.HealingRate;
            // Level 3 (Endurance 5 - 4 = 1): a 4 fails, so level 4; the damage event 10 hours after midnight.
            world.RadiationRandom = new CombatTests.Scripted(4, 10);
            Until(world, Day - 1);
            Assert(world.Radiated && world.RadiationEvents.Count == 0, "Nothing before midnight.");
            Until(world, Day);
            Assert(!world.Radiated && world.RadiationEvents.SequenceEqual(new[] { new SavedRadiationEvent(Day + 10 * Hour, 4, false) }), "Midnight check.");
            world = Reload(world);
            Assert(world.RadiationEvents.Single() == new SavedRadiationEvent(Day + 10 * Hour, 4, false) && world.RadiationSicknessLevel == 0, "Restored queue.");
            world.TakeRadiationLines();
            Until(world, Day + 10 * Hour);
            Assert(world.RadiationSicknessLevel == 4 && world.Sheet.Effective.Strength == strength - 2 && world.Sheet.Effective.Agility == agility - 2
                && world.Sheet.Effective.Endurance == endurance - 1 && world.HitPoints == hp - 5 && world.Sheet.HealingRate == Math.Max(0, rate - 5)
                && world.RadiationEvents.SequenceEqual(new[] { new SavedRadiationEvent(Day + 10 * Hour + 7 * Day, 4, true) })
                && world.TakeRadiationLines().SequenceEqual(new[] { "[misc 1003]" }), $"Level 3 penalties and their healing in 7 days: lvl {world.RadiationSicknessLevel} ST {world.Sheet.Effective.Strength}/{strength} AG {world.Sheet.Effective.Agility}/{agility} EN {world.Sheet.Effective.Endurance}/{endurance} HP {world.HitPoints}/{hp} HR {world.Sheet.HealingRate}/{rate} ev {string.Join(",", world.RadiationEvents)} lines {string.Join("|", world.TakeRadiationLines())}");
            // The penalties follow the queued healing event through a load, and the next midnights check nothing new.
            world = Reload(world);
            Assert(world.Sheet.Effective.Strength == strength - 2 && world.HitPoints == hp - 5, "Restored penalties.");
            Until(world, Day + 10 * Hour + 7 * Day - 1);
            Assert(world.RadiationSicknessLevel == 4 && world.RadiationEvents.Count == 1, "Still sick a tick before.");
            world.TakeRadiationLines();
            Until(world, Day + 10 * Hour + 7 * Day);
            Assert(world.RadiationSicknessLevel == 0 && world.RadiationEvents.Count == 0 && world.Sheet.Effective.Strength == strength
                && world.HitPoints == hp && world.TakeRadiationLines().SequenceEqual(new[] { "[misc 3003]" }), "Healed after 7 days.");
        });
        check("a passed Endurance roll keeps the level; a worse level ends the pending one first; rads under 100 can still sicken", () =>
        {
            var world = World();
            world.ExposeRadiation(50);
            world.RadiationRandom = new CombatTests.Scripted(7, 4);   // level 0: Endurance 5 + 2 = 7 passes, level 0 queues nothing
            Until(world, Day);
            Assert(!world.Radiated && world.RadiationEvents.Count == 0, "A pass at level 0 queues nothing.");
            world.ExposeRadiation(1);
            world.RadiationRandom = new CombatTests.Scripted(8, 4);    // 8 > 7 fails: level 1 (minor, no penalty), 4 h later
            Until(world, 2 * Day + 4 * Hour);
            Assert(world.RadiationSicknessLevel == 1 && world.Sheet.Effective.Strength == 5, "Minor sickness: message only.");
            world.ExposeRadiation(400);                                   // 451 rads: level 3; a 1 passes Endurance 5 - 4
            world.RadiationRandom = new CombatTests.Scripted(1, 18);
            Until(world, 3 * Day);
            Assert(world.RadiationEvents.Count == 2 && world.RadiationEvents.Single(e => !e.Healing) == new SavedRadiationEvent(3 * Day + 18 * Hour, 3, false), "Worse level queued.");
            world.TakeRadiationLines();
            Until(world, 3 * Day + 18 * Hour);
            Assert(world.RadiationSicknessLevel == 3 && world.RadiationEvents.Single() == new SavedRadiationEvent(3 * Day + 18 * Hour + 7 * Day, 3, true)
                && world.TakeRadiationLines().SequenceEqual(new[] { "[misc 3003]", "[misc 1002]" }), "The minor level healed first, then level 3.");
        });
        check("radiation sickness kills when a primary stat drops below 1 (misc.msg 1006); forged queues are refused", () =>
        {
            var world = World();
            world.ExposeRadiation(1200);
            world.RadiationRandom = new CombatTests.Scripted(10, 4);  // level 5 fails (5 - 8): level 6, Strength 5 - 6 < 1
            Until(world, Day);
            WorldTimeAdvance step = Until(world, Day + 4 * Hour);
            string[] deathLines = world.TakeRadiationLines();
            Assert(step.Died && world.RadiationDeath && deathLines.SequenceEqual(new[] { "[misc 1007]", "[misc 1005]", "[misc 1006]" }), $"Death from radiation: {step.Died} {world.RadiationDeath} lines {string.Join("|", deathLines)}");
            var sick = World();
            sick.ExposeRadiation(250);
            sick.RadiationRandom = new CombatTests.Scripted(1, 5);
            Until(sick, Day);
            WorldCheckpoint saved = CheckpointFile.Decode(CheckpointFile.Encode(sick.Capture("catalog")));
            var queue = saved.Combat!.RadiationSickness!;
            foreach (var forged in new[]
            {
                queue with { Events = queue.Events.Append(queue.Events[0] with { DueTick = queue.Events[0].DueTick + 1 }).ToArray() },
                queue with { Events = new[] { queue.Events[0] with { Level = 7 } } },
                queue with { Events = new[] { queue.Events[0] with { DueTick = sick.GameTime + 19 * Hour } } },
                queue with { Radiated = false, Events = Array.Empty<SavedRadiationEvent>() },
            })
            {
                bool refused = false;
                try { WorldSession.Restore(_ => WorldCombatTests.Map(), new[] { 3, 126 }, saved with { Combat = saved.Combat with { RadiationSickness = forged } }, "catalog"); }
                catch (InvalidDataException) { refused = true; }
                Assert(refused, "A forged radiation queue was accepted.");
            }
        });
    }
}
