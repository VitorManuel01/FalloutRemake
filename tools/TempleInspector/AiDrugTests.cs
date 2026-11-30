using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>Critters taking the drugs they carry (CE _ai_check_drugs, _item_d_take_drug, _perform_drug_effect).</summary>
internal static class AiDrugTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    const int Centre = 20100;

    // The PROs' fields (RPU, --combat-ai-report): Stimpak heals 10–20 HP; Beer and Booze take 1 PE (back after 30 minutes).
    static DrugPrototypeData Drug(int pid, int[] stats, int[] immediate, int delay = 0, int[]? first = null, int addiction = 0) =>
        DrugPrototypeData.Read(CombatTests.Item(pid, DrugPrototypeData.Subtype, 125, 0, put =>
        {
            for (int i = 0; i < 3; i++) { put(57 + 4 * i, stats[i]); put(69 + 4 * i, immediate[i]); put(85 + 4 * i, first?[i] ?? 0); put(101 + 4 * i, 0); }
            put(81, delay); put(97, 0); put(113, addiction);
        }));
    internal static DrugPrototypeData Stimpak() => Drug(40, new[] { -2, 35, -1 }, new[] { 10, 20, 0 });
    static DrugPrototypeData Beer() => Drug(124, new[] { 1, -1, -1 }, new[] { -1, 0, 0 }, 30, new[] { 1, 0, 0 });
    static DrugPrototypeData Booze() => Drug(125, new[] { 1, -1, -1 }, new[] { -1, 0, 0 }, 30, new[] { 1, 0, 0 });

    static AiPacket Packet(int chemUse, params int[] desire) => new("Raider", 99, 30, 0, 0, 50, 0, 40, 1000000, 0, -1, -1, -1, -1, -1, chemUse, -1)
        { ChemPrimaryDesire = desire.Concat(Enumerable.Repeat(-1, 3)).Take(3).ToArray() };
    static CombatantState Raider(AiPacket ai, int hp, params CombatDrug[] drugs) =>
        new("raider", "raider", null, 1, false, Centre, 0, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), hp)
            { Ai = ai, CarriedDrugs = drugs };
    static CombatantState Hero() => new("player", "p", null, 0, true, FalloutGrid.Neighbor(Centre, 1)!.Value, 0,
        DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 30);
    static CombatSession Fight(params CombatantState[] combatants) => new(combatants, new HexNavigation(Array.Empty<MapObject>(), 0), new Low(), "raider");
    sealed class Low : ICombatRandom { public int Between(int min, int max) => min; }
    // Counts the dice; the lowest value each time.
    sealed class Counting : ICombatRandom { public int Rolls; public int Between(int min, int max) { Rolls++; return min; } }

    public static void Run(Action<string, Action> check)
    {
        check("_ai_check_drugs: below half its HP (no chem_use) a raider takes its first healing drug for 2 AP before it fights", () =>
        {
            // ForCharacter(Neutral) has 30 max HP: 14 is below 15; a 10-HP stimpak brings it to 24 and the search ends.
            var stims = new CombatDrug("stims", Stimpak(), 2);
            CombatantState raider = Raider(Packet(-1), 14, new CombatDrug("beer", Beer(), 1), stims);
            var events = CombatAi.TakeTurn(Fight(raider, Hero()));
            Assert(events.OfType<CritterTookDrug>().Single() == new CritterTookDrug("raider", "stims", 40, 24, 2), "One stimpak.");
            Assert(Array.FindIndex(events, e => e is CritterTookDrug) < Array.FindIndex(events, e => e is AttackResolved), "Before the attack.");
            Assert(stims is { Quantity: 1, Taken: 1 } && raider.CarriedDrugs[0].Taken == 0, "The beer is not a healing drug.");
            CombatantState healthy = Raider(Packet(-1), 16, new CombatDrug("stims", Stimpak(), 2));
            Assert(!CombatAi.TakeTurn(Fight(healthy, Hero())).OfType<CritterTookDrug>().Any(), "At half its HP or more, none.");
        });
        check("chem_use: clean takes nothing; stims_when_hurt_lots waits for 30%, stims_when_hurt_little takes them at 60%", () =>
        {
            Assert(!CombatAi.TakeTurn(Fight(Raider(Packet(0), 2, new CombatDrug("stims", Stimpak(), 2)), Hero())).OfType<CritterTookDrug>().Any(), "Clean.");
            Assert(!CombatAi.TakeTurn(Fight(Raider(Packet(2), 9, new CombatDrug("stims", Stimpak(), 2)), Hero())).OfType<CritterTookDrug>().Any(), "9 of 30 is 30%.");
            Assert(CombatAi.TakeTurn(Fight(Raider(Packet(2), 8, new CombatDrug("stims", Stimpak(), 2)), Hero())).OfType<CritterTookDrug>().Count() == 1, "8 is below.");
            Assert(CombatAi.TakeTurn(Fight(Raider(Packet(1), 17, new CombatDrug("stims", Stimpak(), 2)), Hero())).OfType<CritterTookDrug>().Count() == 1, "17 is below 18.");
        });
        check("chem_use always: the other drugs, chem_primary_desire first, while 2 AP remain; sometimes takes one, and only every third round", () =>
        {
            CombatantState drinker = Raider(Packet(5, 125), 30, new CombatDrug("beer", Beer(), 1), new CombatDrug("booze", Booze(), 1));
            var events = CombatAi.TakeTurn(Fight(drinker, Hero()));
            Assert(events.OfType<CritterTookDrug>().Select(d => d.ItemKey).SequenceEqual(new[] { "booze", "beer" }), "Booze (desired), then beer.");
            CombatantState once = Raider(Packet(3), 30, new CombatDrug("beer", Beer(), 1), new CombatDrug("booze", Booze(), 1));
            var fight = Fight(once, Hero());
            Assert(fight.CombatTurns == 0 && CombatAi.TakeTurn(fight).OfType<CritterTookDrug>().Count() == 1, "Sometimes: one, in the first round.");
            CombatantState stims = Raider(Packet(5), 30, new CombatDrug("stims", Stimpak(), 2));
            Assert(!CombatAi.TakeTurn(Fight(stims, Hero())).OfType<CritterTookDrug>().Any(), "Healing drugs are left for when it is hurt.");
        });
        check("_item_d_take_drug on a critter: HP heals up to its maximum and ends its flight; PE drops on its PRO stats; the addiction die rolls unless the dude is addicted", () =>
        {
            var random = new Counting();
            CombatantState ant = CombatantState.FromMapCritter(CombatTests.Critter(Centre, 0x0100017E, 2, 1, "ant"),
                CritterPrototypeData.Read(CombatTests.AntPrototype()), "ant");
            var fight = new CombatSession(new[] { ant, Hero() }, new HexNavigation(Array.Empty<MapObject>(), 0), random, "ant");
            ant.Fleeing = true;
            int rolls = random.Rolls;
            Assert(fight.TakeDrug(ant, new CombatDrug("stims", Stimpak(), 1)) && ant.HitPoints == ant.Stats.MaxHitPoints && !ant.Fleeing
                && random.Rolls - rolls == 2, "10 HP (capped at 6), the flight ends; the heal and the addiction die.");
            int perception = ant.Stats.Special.Perception;
            Assert(fight.TakeDrug(ant, new CombatDrug("beer", Beer(), 1)) && ant.Stats.Special.Perception == perception - 1 && ant.DrugEvents[124] == 1, "PE 2 to 1; its +1 queued.");
            fight.PlayerAddicted = pid => pid == 124;
            rolls = random.Rolls;
            Assert(fight.TakeDrug(ant, new CombatDrug("beer", Beer(), 1)) && random.Rolls == rolls, "An addicted dude: no die (CE dudeIsAddicted).");
        });
    }
}
