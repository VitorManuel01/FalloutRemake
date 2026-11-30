using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>The AI's weapon choice from what it carries (CE _ai_switch_weapons, _ai_search_inven_weap, _ai_best_weapon).</summary>
internal static class AiWeaponChoiceTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    const int Centre = 20100;

    // min_to_hit 0, no preference (ranged, thrown, melee, unarmed) unless given.
    static AiPacket Packet(int bestWeapon = -1) => new("Raider", 99, 30, 0, 0, 50, 0, 40, 1000000, 0, -1, -1, bestWeapon, -1, -1, -1, -1);

    static CombatWeapon Melee(string name, int pid, int min, int max, int code) =>
        new(name, pid, WeaponAttackType.Melee, min, max, DamageType.Normal, 1, 3, 0, DerivedCombatStats.MeleeWeapons) { AnimationCode = code };
    static CarriedWeapon Knife => new("knife", Melee("Knife", 4, 1, 6, 1), null, 40);
    static CarriedWeapon Spear => new("spear", Melee("Spear", 7, 3, 10, 4), null, 20);
    static CarriedWeapon Sledge => new("sledge", Melee("Sledgehammer", 6, 9, 16, 3), null, 10);
    // The Rock's PRO (RPU): thrown 1-4, range 15, 4 AP, its second mode a punch.
    internal static WeaponPrototypeData RockData() => WeaponPrototypeData.Read(CombatTests.Item(19, 3, 122, 0x15, put =>
    { put(57, 0); put(61, 1); put(65, 4); put(69, 0); put(73, 15); put(77, 1); put(85, 1); put(89, 4); put(93, 3); put(101, -1); put(113, -1); }));
    static CarriedWeapon Rocks(int units) => new("rocks", CombatWeapon.Primary("Rock", RockData()), null, 0) { Quantity = units };

    static CombatantState Raider(AiPacket ai, params CarriedWeapon[] carried) =>
        new("raider", "raider", null, 1, false, Centre, 0, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 30)
            { Ai = ai, CarriedWeapons = carried };
    static CombatantState Hero(bool armed)
    {
        CombatWeapon pistol = new("10mm pistol", 8, WeaponAttackType.Ranged, 5, 12, DamageType.Normal, 25, 5, 3, DerivedCombatStats.SmallGuns) { AnimationCode = 5 };
        return new("player", "p", null, 0, true, FalloutGrid.Neighbor(Centre, 1)!.Value, 0, DerivedCombatStats.ForCharacter(Special.Neutral),
            armed ? pistol : CombatWeapon.Unarmed(), 30);
    }
    static CombatSession Fight(params CombatantState[] combatants) => new(combatants, new HexNavigation(Array.Empty<MapObject>(), 0), new Low(), "raider");
    sealed class Low : ICombatRandom { public int Between(int min, int max) => min; }

    public static void Run(Action<string, Action> check)
    {
        check("_ai_switch_weapons: unarmed against the armed dude, the raider wields the best weapon it carries before striking", () =>
        {
            // _ai_best_weapon in inventory order: the knife ranks over bare hands (melee before unarmed); the spear is within
            // 5 points of the knife's average but cheaper, so the knife stays; the sledgehammer averages 9 points more.
            CombatantState raider = Raider(Packet(), Knife, Spear, Sledge);
            var events = CombatAi.TakeTurn(Fight(raider, Hero(armed: true)));
            int wielded = Array.FindIndex(events, e => e is CritterWielded), attack = Array.FindIndex(events, e => e is AttackResolved);
            Assert(events.OfType<CritterWielded>().Single() == new CritterWielded("raider", "sledge", 6) && wielded < attack && attack >= 0, "Wielded first.");
            Assert(raider.Weapon.Pid == 6 && raider.HeldItemKey == "sledge" && raider.NaturalWeapon is { IsItem: false }, "Holds the sledgehammer.");
        });
        check("_ai_best_weapon: same rank within 5 points of average damage takes the pricier; a hidden item wins at once", () =>
        {
            CombatantState raider = Raider(Packet(), Spear, Knife);
            CombatAi.TakeTurn(Fight(raider, Hero(armed: true)));
            Assert(raider.HeldItemKey == "knife", $"The pricier knife, not {raider.HeldItemKey}.");
            CombatantState clawed = Raider(Packet(), Sledge, Knife with { Hidden = true });
            CombatAi.TakeTurn(Fight(clawed, Hero(armed: true)));
            Assert(clawed.HeldItemKey == "knife", "The hidden item.");
        });
        check("_ai_try_attack: a fair fist fight (a biped dude showing no weapon) keeps the raider's fists", () =>
        {
            CombatantState raider = Raider(Packet(), Sledge);
            var events = CombatAi.TakeTurn(Fight(raider, Hero(armed: false)));
            Assert(!events.OfType<CritterWielded>().Any() && !raider.Weapon.IsItem && events.OfType<AttackResolved>().Any(), "Punches.");
            CombatantState noPunchArt = Raider(Packet(), Sledge);
            noPunchArt.CanPunch = false;
            CombatAi.TakeTurn(Fight(noPunchArt, Hero(armed: false)));
            Assert(noPunchArt.HeldItemKey == "sledge", "Without punch art it looks for a weapon.");
        });
        check("_ai_can_use_weapon: a weapon whose animation the critter's art lacks, or that best_weapon rules out, is not taken", () =>
        {
            CombatantState raider = Raider(Packet(), Knife, Sledge with { PrimaryAnimates = false });
            CombatAi.TakeTurn(Fight(raider, Hero(armed: true)));
            Assert(raider.HeldItemKey == "knife", "The knife: no sledgehammer art.");
            CombatantState unarmedOnly = Raider(Packet(bestWeapon: 5), Knife, Sledge);
            var events = CombatAi.TakeTurn(Fight(unarmedOnly, Hero(armed: true)));
            Assert(unarmedOnly.HeldItemKey == null && !events.OfType<CritterWielded>().Any(), "best_weapon unarmed keeps its fists.");
            CombatantState dog = new("raider", "dog", null, 1, false, Centre, 0, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 30)
                { Ai = Packet(), CarriedWeapons = new[] { Sledge }, BodyType = 1 };
            CombatAi.TakeTurn(Fight(dog, Hero(armed: true)));
            Assert(dog.HeldItemKey == null, "Only bipeds and robots search their inventory.");
        });
        check("_ai_try_attack out of ammunition with none to load: the gun is put away with its load and a carried knife wielded", () =>
        {
            CombatWeapon smg = new("SMG", 9, WeaponAttackType.Ranged, 5, 12, DamageType.Normal, 25, 5, 4, DerivedCombatStats.SmallGuns)
                { AnimationCode = 6, AmmoCapacity = 30, Rounds = 0, Caliber = 8, AmmoPid = 29 };
            CombatantState raider = new("raider", "raider", null, 1, false, Centre, 0, DerivedCombatStats.ForCharacter(Special.Neutral), smg, 30)
                { Ai = Packet(), NaturalWeapon = CombatWeapon.Unarmed(), CarriedWeapons = new[] { new CarriedWeapon("smg", smg, null, 300), Knife } };
            raider.HeldItemKey = "smg";
            var events = CombatAi.TakeTurn(Fight(raider, Hero(armed: true)));
            var wields = events.OfType<CritterWielded>().ToArray();
            Assert(wields.Length == 2 && wields[0] == new CritterWielded("raider", null, null) && wields[1].ItemKey == "knife", "Put away, then the knife.");
            Assert(raider.HeldItemKey == "knife" && raider.WeaponLoads["smg"].Rounds == 0 && raider.PutAway?.Pid == 9 && events.OfType<AttackResolved>().Any(),
                "The SMG keeps its (empty) load; the knife strikes.");
        });
        check("_action_ranged for a critter: it throws one rock of its stack, the rest stays in hand; after the last it strikes with its own blow", () =>
        {
            // ST 5 throws 15 hexes; the dude stands 5 away, armed, so the unarmed raider takes up its rocks.
            CombatantState raider = Raider(Packet(), Rocks(2));
            CombatantState hero = Hero(armed: true);
            hero.Hex = Centre + 1000;
            var fight = Fight(raider, hero);
            var first = CombatAi.TakeTurn(fight);
            Assert(first.OfType<CritterWielded>().Single().ItemKey == "rocks" && first.OfType<WeaponThrown>().Count() == 1
                && raider.ThrownUnits["rocks"] == 1 && raider.HeldItemKey == "rocks" && raider.Weapon.Throws, "One rock thrown (4 of 7 AP); one left in hand.");
            // A new round may start with the dude (sequence).
            for (int guard = 0; guard < 4 && fight.Active is { IsPlayer: true }; guard++) fight.Execute(CombatActionProposal.EndTurn("player"));
            var second = CombatAi.TakeTurn(fight);
            Assert(second.OfType<WeaponThrown>().Count() == 1 && raider.ThrownUnits["rocks"] == 2 && raider.HeldItemKey == null && !raider.Weapon.IsItem,
                "The last rock: the hand is empty.");
        });
        check("CritterArtIndex: critters.lst names and _art_get_code's weapon animation suffixes", () =>
        {
            Assert(CritterArtIndex.Suffix(1, WeaponAttackMode.Swing) == "dg" && CritterArtIndex.Suffix(1, WeaponAttackMode.Thrust) == "df"
                && CritterArtIndex.Suffix(6, WeaponAttackMode.Burst) == "ik" && CritterArtIndex.Suffix(7, WeaponAttackMode.Single) == "jj"
                && CritterArtIndex.Suffix(4, WeaponAttackMode.Throw) == "gm" && CritterArtIndex.Suffix(0, WeaponAttackMode.Throw) == "as"
                && CritterArtIndex.Suffix(0, WeaponAttackMode.Punch) == "aq" && CritterArtIndex.Suffix(0, WeaponAttackMode.Single) == null
                && CritterArtIndex.Suffix(11, WeaponAttackMode.Swing) == null, "Suffixes.");
            var art = new CritterArtIndex(new[] { "reserv,11,1", "HMWARR,11,1\r", "hfprim" }, () => new[] { "art/critters/hmwarrdg.frm", "art/critters/hmwarraq.frm" });
            Assert(art.Name(0x01000001) == "hmwarr" && art.Animates(0x01000001, 1, WeaponAttackMode.Swing) && art.Animates(0x01000001, 0, WeaponAttackMode.Punch)
                && !art.Animates(0x01000001, 5, WeaponAttackMode.Single) && !art.Animates(0x01000002, 1, WeaponAttackMode.Swing) && art.Name(0x01000009) == null,
                "Warrior art swings a knife and punches, but fires no pistol.");
        });
    }
}
