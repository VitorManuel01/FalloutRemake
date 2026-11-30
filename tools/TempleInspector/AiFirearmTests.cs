using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>Creatures with firearms (CE _ai_pick_hit_mode, _combat_safety_invalidate_weapon, _ai_try_attack's reload and switch).</summary>
internal static class AiFirearmTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    const int Centre = 20100;

    // The shipped 10mm SMG's fields (--firearm-report) and 10mm JHP.
    static WeaponPrototypeData Smg() => WeaponPrototypeData.Read(CombatTests.Item(9, 3, 122, 0x76, put =>
    { put(61, 5); put(65, 12); put(73, 25); put(77, 20); put(85, 4); put(89, 5); put(93, 6); put(101, -1); put(105, 10); put(109, 8); put(113, 29); put(117, 30); }));
    static AmmoPrototypeData Jhp() => AmmoPrototypeData.Read(CombatTests.Item(29, 4, 81, 0, put => { put(57, 8); put(61, 24); put(65, 0); put(69, 25); put(73, 2); put(77, 1); }));

    // A gunner's packet: min_to_hit 0, secondary_freq 40, the area_attack_mode and best_weapon under test.
    static AiPacket Packet(int areaAttackMode, int bestWeapon = -1) =>
        new("Gunner", 99, 30, 0, 0, 50, 0, 40, 1000000, 0, areaAttackMode, -1, bestWeapon, -1, -1, -1, -1);

    static CombatantState Gunner(AiPacket ai, int rounds, int hex = Centre, Func<DerivedCombatStats, DerivedCombatStats>? stats = null, params CombatAmmo[] ammo)
    {
        var s = (stats ?? (x => x))(DerivedCombatStats.ForCharacter(Special.Neutral));
        return new("raider", "raider", null, 1, false, hex, 0, s, CombatWeapon.Primary("SMG", Smg(), Jhp(), rounds), 30)
            { Ai = ai, SecondMode = CombatWeapon.Secondary("SMG", Smg()), NaturalWeapon = CombatWeapon.Unarmed(), Ammunition = ammo };
    }
    static CombatantState Hero(int hex) => new("player", "p", null, 0, true, hex, 0, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 30);
    static CombatantState Friend(int hex, int resistance)
    {
        var s = DerivedCombatStats.ForCharacter(Special.Neutral);
        s = s with { DamageResistance = s.DamageResistance.Select((r, i) => i == 0 ? resistance : r).ToArray() };
        return new("friend", "friend", null, 1, false, hex, 0, s, CombatWeapon.Unarmed(), 30);
    }
    static CombatSession Fight(params CombatantState[] combatants) => new(combatants, new HexNavigation(Array.Empty<MapObject>(), 0), new Low(), "raider");
    sealed class Low : ICombatRandom { public int Between(int min, int max) => min; }
    // The lowest value everywhere but the called shot's location draw (0..8).
    sealed class Drawn(HitLocation location) : ICombatRandom
    {
        public int Between(int min, int max) => min == 0 && max == (int)HitLocation.Uncalled ? (int)location : min;
    }

    // The tile 3 hexes out on the burst's left line toward a target 5 hexes away.
    static int LeftLine(int target)
    {
        int rotation = OriginalStraightPath.RotationTo(target, Centre);
        int end = OriginalStraightPath.TileBeyond(Centre, FalloutGrid.Neighbor(target, (rotation + 1) % 6)!.Value, 20), found = -1;
        OriginalStraightPath.FirstBlocked(Centre, end, t => { if (FalloutGrid.Distance(Centre, t) == 3) { found = t; return true; } return false; }, nodeStep: 32);
        return found;
    }

    public static void Run(Action<string, Action> check)
    {
        check("CE _weapPrefOrderings: no preference allows guns, melee or melee_over_ranged decide, random allows nothing", () =>
        {
            Assert(CombatAi.Prefers(Packet(-1), WeaponAttackType.Ranged) && !CombatAi.Prefers(Packet(-1, 1), WeaponAttackType.Ranged)
                && CombatAi.Prefers(Packet(-1, 2), WeaponAttackType.Ranged) && CombatAi.Prefers(Packet(-1, 4), WeaponAttackType.Ranged)
                && !CombatAi.Prefers(Packet(-1, 7), WeaponAttackType.Ranged) && CombatAi.Prefers(Packet(-1, 5), WeaponAttackType.Unarmed), "Preferences.");
        });
        check("area_attack_mode always: the gunner bursts 10 of its 30 rounds at a target in reach, then has too few AP for more", () =>
        {
            CombatantState raider = Gunner(Packet(0), 30), hero = Hero(Centre + 1000);
            var fight = Fight(raider, hero);
            var events = CombatAi.TakeTurn(fight);
            Assert(events.OfType<BurstFired>().Single() is { AttackerId: "raider", RoundsFired: 10 } && events.OfType<AmmoSpent>().Single() == new AmmoSpent("raider", 10, 20)
                && raider.Weapon is { Burst: true, Rounds: 20 }, "One burst.");
        });
        check("be_careful bursts only when safe: a teammate with DR on a line makes it fire single shots; one with no DR does not count (CE's test)", () =>
        {
            Func<DerivedCombatStats, DerivedCombatStats> sure = s => s with { CombatSkills = s.CombatSkills.Select((v, i) => i == DerivedCombatStats.SmallGuns ? 200 : v).ToArray() };
            int target = Centre + 1000;
            CombatantState raider = Gunner(Packet(3), 30, stats: sure), hero = Hero(target), armored = Friend(LeftLine(target), 20);
            var events = CombatAi.TakeTurn(Fight(raider, hero, armored));
            Assert(!events.OfType<BurstFired>().Any() && events.OfType<AttackResolved>().Single().AttackerId == "raider" && armored.HitPoints == 30
                && events.OfType<AmmoSpent>().Single() == new AmmoSpent("raider", 1, 29), "A single shot: the burst would strike the armored friend.");
            CombatantState bare = Friend(LeftLine(target), 0), careless = Gunner(Packet(3), 30, stats: sure);
            var burst = CombatAi.TakeTurn(Fight(careless, Hero(target), bare));
            Assert(burst.OfType<BurstFired>().Single().Others.Any(o => o.TargetId == "friend"), "DR 0: DR x (max - DT) / 100 is 0, so the burst goes and strikes the friend.");
        });
        check("area_attack_mode always with a burst that endangers a friend: _ai_switch_weapons finds no other weapon, so the gunner closes in to punch", () =>
        {
            int target = Centre + 1000;
            CombatantState raider = Gunner(Packet(0), 30), hero = Hero(target), armored = Friend(LeftLine(target), 20);
            var events = CombatAi.TakeTurn(Fight(raider, hero, armored));
            Assert(!events.OfType<BurstFired>().Any() && !events.OfType<AmmoSpent>().Any() && events.OfType<CombatantMoved>().Any() && raider.Weapon.Pid == 9
                && armored.HitPoints == 30, "No burst and no single shot (CE HIT_MODE_PUNCH); it walks in, the SMG still held at the turn's end.");
        });
        check("an empty gun reloads from the first fitting stack's top box only (CE weaponReload, reload AP), then fires; with nothing to load it is put away", () =>
        {
            var box = new CombatAmmo("box", Jhp(), 30);
            CombatantState raider = Gunner(Packet(-1, 1), 0, ammo: box), hero = Hero(Centre + 1000);
            var events = CombatAi.TakeTurn(Fight(raider, hero));
            Assert(events.OfType<WeaponReloaded>().Single() == new WeaponReloaded("raider", "box", 29, 6, 6, 2) && events.OfType<AmmoSpent>().Single() == new AmmoSpent("raider", 1, 5)
                && raider.Weapon is { Pid: 9, Burst: false, Rounds: 5 } && box.Rounds == 24, "30 rounds are a 6-round top on a full 24: the top's 6 load; best_weapon melee keeps the single shot.");
            CombatantState dry = Gunner(Packet(-1, 1), 0), target = Hero(Centre + 1000);
            var walked = CombatAi.TakeTurn(Fight(dry, target));
            Assert(dry.Weapon.Pid == null && dry.PutAway is { Pid: 9, Rounds: 0 } && !walked.OfType<AmmoSpent>().Any() && walked.OfType<CombatantMoved>().Any(),
                "Put away (its load kept for the world): it walks in to strike with its own blow.");
        });
        check("a gun the AP cannot pay for gives way to the creature's own blow for the turn; the gun stays held", () =>
        {
            // IN 4: no called shot (_ai_called_shot needs 5).
            CombatantState raider = Gunner(Packet(-1, 1), 12, Centre, s => s with { MaxActionPoints = 4, Special = s.Special with { Intelligence = 4 } }), hero = Hero(Centre + 200);
            var events = CombatAi.TakeTurn(Fight(raider, hero));
            Assert(events.OfType<AttackResolved>().Single() is { AttackerId: "raider", ActionPointsSpent: 3 } && !events.OfType<AmmoSpent>().Any()
                && raider.Weapon is { Pid: 9, Rounds: 12 }, "A 3 AP punch instead of the 5 AP shot; the SMG is back in hand.");
        });
        check("_ai_called_shot with a gun at a critter that is not the player: the right arm's penalty, the weapon of the hand the drawn location names", () =>
        {
            // CE passes the hit mode (right weapon primary, 2) as the location and the drawn location as the hit mode: head (0)
            // names the empty left hand, so the unarmed chance decides; right arm (2) names the gun in the right hand.
            Func<DerivedCombatStats, DerivedCombatStats> smart = s => s with { Special = s.Special with { Intelligence = 5 } };
            CombatantState Foe() => new("mutant", "mutant", null, 0, false, Centre + 1000, 0, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 30);
            CombatSession Setup(AiPacket packet, ICombatRandom random) =>
                new(new[] { Gunner(packet, 12, Centre, smart), Foe(), Hero(Centre - 2000) }, new HexNavigation(Array.Empty<MapObject>(), 0), random, "raider");
            // The chances as the raider's turn sees them (the mutant's AC counts the AP it holds).
            var setup = Setup(Packet(-1, 1), new Low());
            CombatantState probe = setup.Get("raider"), foe = setup.Get("mutant");
            int gun = Math.Min(CombatResolver.MaximumChance, CombatResolver.ToHit(probe, foe, HitLocation.RightArm).Raw);
            probe.Weapon = CombatWeapon.Unarmed();
            int unarmed = Math.Min(CombatResolver.MaximumChance, CombatResolver.ToHit(probe, foe, HitLocation.RightArm).Raw);
            Assert(unarmed > gun, $"Fixture: the unarmed chance ({unarmed}) beats the gun's at 5 hexes ({gun}).");
            AiPacket aiming = new("Gunner", 99, 30, unarmed, 0, 50, 0, 40, 1, 0, -1, -1, 1, -1, -1, -1, -1);
            HitLocation Shot(HitLocation drawn)
            {
                // The player stands 10 hexes away; the mutant is the one that hit the raider (_ai_danger_source).
                var fight = Setup(aiming, new Drawn(drawn));
                fight.Get("raider").WhoHitMe = "mutant";
                return CombatAi.TakeTurn(fight).OfType<AttackResolved>().First(a => a.AttackerId == "raider") is { TargetId: "mutant" } shot ? shot.Location
                    : throw new Exception("The raider shot someone other than the mutant.");
            }
            Assert(Shot(HitLocation.Head) == HitLocation.Head, "Head: the left hand's unarmed chance meets min_to_hit, so the raider aims at a critter.");
            Assert(Shot(HitLocation.RightArm) == HitLocation.Torso, "Right arm: the gun's chance falls short of min_to_hit, torso.");
        });
    }
}
