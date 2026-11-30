using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>AI critters fetching what lies on the ground (CE _ai_search_environ, _ai_retrieve_object) and its world effects.</summary>
internal static class AiGroundItemTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    const int Centre = 20100;

    static AiPacket Packet(int chemUse = -1) => new("Raider", 99, 30, 0, 0, 50, 0, 40, 1000000, 0, -1, -1, -1, -1, -1, chemUse, -1);
    static CombatWeapon Knife() => new("Knife", 4, WeaponAttackType.Melee, 1, 6, DamageType.Normal, 1, 3, 0, DerivedCombatStats.MeleeWeapons) { AnimationCode = 1 };
    static CombatGroundItem KnifeAt(int hex) => new("ground:knife", hex, 0, 4, 1)
        { Weapon = new CarriedWeapon("ground:knife", Knife(), null, 40) { PrimaryMode = WeaponAttackMode.Swing }, AnimationCode = 1, PrimaryMode = WeaponAttackMode.Swing };
    static CombatGroundItem StimpakAt(int hex) => new("ground:stims", hex, 0, 40, 1) { Drug = AiDrugTests.Stimpak() };

    static CombatantState Raider(int hp = 30) =>
        new("raider", "raider", null, 1, false, Centre, 0, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), hp) { Ai = Packet() };
    static CombatantState Hero(int hex, bool armed = true)
    {
        CombatWeapon pistol = new("10mm pistol", 8, WeaponAttackType.Ranged, 5, 12, DamageType.Normal, 25, 5, 3, DerivedCombatStats.SmallGuns) { AnimationCode = 5 };
        return new("player", "p", null, 0, true, hex, 0, DerivedCombatStats.ForCharacter(Special.Neutral), armed ? pistol : CombatWeapon.Unarmed(), 30);
    }
    static CombatSession Fight(CombatantState raider, CombatantState hero, params CombatGroundItem[] ground)
    {
        var fight = new CombatSession(new[] { raider, hero }, new HexNavigation(Array.Empty<MapObject>(), 0), new Low(), "raider");
        fight.GroundItems = () => ground;
        return fight;
    }
    sealed class Low : ICombatRandom { public int Between(int min, int max) => min; }
    static int Toward(int from, int steps) { int hex = from; for (int i = 0; i < steps; i++) hex = FalloutGrid.Neighbor(hex, 4)!.Value; return hex; }

    public static void Run(Action<string, Action> check)
    {
        check("_ai_switch_weapons with nothing carried: the raider walks beside a knife on the ground, picks it up (3 AP) and wields it", () =>
        {
            CombatantState raider = Raider();
            var fight = Fight(raider, Hero(FalloutGrid.Neighbor(Centre, 1)!.Value), KnifeAt(Toward(Centre, 2)));
            var events = CombatAi.TakeTurn(fight);
            Assert(events.OfType<CritterPickedUp>().Single() is { ItemKey: "ground:knife", Pid: 4, ActionPointsSpent: 3 }, "Picked up.");
            Assert(events.OfType<CritterWielded>().Single().ItemKey == "ground:knife" && raider.HeldItemKey == "ground:knife" && raider.Weapon.Pid == 4, "Wielded.");
            Assert(fight.ItemMoves.Single() == new CritterItemMove(CritterItemMoveKind.PickUp, "raider", "ground:knife", 1) && fight.GroundTakenInFight("ground:knife")
                && !fight.GroundAt(0).Any(), "Recorded; gone from the ground.");
        });
        check("_ai_retrieve_object out of reach this turn: the raider keeps the item for next turn (aiInfoSetLastItem) and does not attack", () =>
        {
            CombatantState raider = Raider();
            // 7 hexes: within PE 5 + 5 but beyond its 7 AP less the 3 the pick-up needs.
            var fight = Fight(raider, Hero(FalloutGrid.Neighbor(Centre, 1)!.Value), KnifeAt(Toward(Centre, 7)));
            var events = CombatAi.TakeTurn(fight);
            Assert(!events.OfType<CritterPickedUp>().Any() && !events.OfType<AttackResolved>().Any() && raider.LastItem == "ground:knife", "Walked, waits.");
        });
        check("_ai_check_drugs with no drug carried: a hurt raider fetches a stimpak on the ground and takes it; a healthy one leaves it", () =>
        {
            CombatantState hurt = Raider(hp: 10);
            var fight = Fight(hurt, Hero(FalloutGrid.Neighbor(Centre, 1)!.Value, armed: false), StimpakAt(Toward(Centre, 1)));
            var events = CombatAi.TakeTurn(fight);
            Assert(events.OfType<CritterPickedUp>().Single().ItemKey == "ground:stims" && events.OfType<CritterTookDrug>().Single() is { ItemKey: "ground:stims", HitPoints: 20 },
                "3 AP to pick it up, 2 to take it: 10 + 10 HP.");
            Assert(fight.ItemMoves.Select(m => m.Kind).SequenceEqual(new[] { CritterItemMoveKind.PickUp, CritterItemMoveKind.Drug }), "Pick-up, then the dose.");
            CombatantState healthy = Raider();
            Assert(!CombatAi.TakeTurn(Fight(healthy, Hero(FalloutGrid.Neighbor(Centre, 1)!.Value, armed: false), StimpakAt(Toward(Centre, 1)))).OfType<CritterPickedUp>().Any(),
                "aiCanUseItem: not hurt enough.");
        });
    }
}
