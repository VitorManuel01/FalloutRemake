using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>
/// AI audit: grenades and rockets (CE attackCompute, _compute_explosion_on_extras, _combat_safety_invalidate_weapon and
/// _ai_try_attack's _ai_move_away).
/// </summary>
internal static class ExplosiveTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    const int Centre = 20100;

    // The Frag Grenade's PRO shape: thrown (mode 5), 20-35 explosion damage, range 15, 4 AP.
    internal static WeaponPrototypeData FragData(int damageType = 6, int pid = 25) => WeaponPrototypeData.Read(CombatTests.Item(pid, 3, 122, 0x5, put =>
    { put(57, 0); put(61, 20); put(65, 35); put(69, damageType); put(73, 15); put(85, 3); put(89, 4); put(97, -1); put(101, -1); put(113, -1); }));
    static CombatWeapon Frag() => CombatWeapon.Primary("Frag Grenade", FragData());
    // A rocket launcher's shape: a single shot (mode 6) of explosion damage.
    static CombatWeapon Rocket() => CombatWeapon.Primary("Rocket Launcher", WeaponPrototypeData.Read(CombatTests.Item(13, 3, 122, 0x6, put =>
    { put(61, 35); put(65, 100); put(69, 6); put(73, 40); put(85, 6); put(89, 6); put(97, -1); put(101, -1); put(113, -1); })));
    // Armor whose explosion DR is 26 and DT 6 (CE's friend test needs DR x (35 - DT) / 100 above 0).
    static ArmorPrototypeData Armor() => ArmorPrototypeData.Read(CombatTests.Item(1, 0, 129, 0, put =>
    { put(57, 15); for (int i = 0; i < 7; i++) { put(61 + 4 * i, 20 + i); put(89 + 4 * i, i); } put(117, -1); put(121, 7); put(125, 8); }));

    static CombatantState Hero(CombatWeapon weapon, int hex = Centre)
    {
        var stats = DerivedCombatStats.ForCharacter(Special.Neutral);
        return new("player", "p", null, 0, true, hex, 0, stats, weapon, stats.MaxHitPoints);
    }
    static CombatantState AntAt(int hex, string key) =>
        CombatantState.FromMapCritter(CombatTests.Critter(hex, 0x0100017E, 6, 1, key), CritterPrototypeData.Read(CombatTests.AntPrototype()), key);
    static CombatantState Raider(string id, int hex, CombatWeapon weapon, int intelligence = 5, bool armored = false, AiPacket? ai = null,
        params CarriedWeapon[] carried)
    {
        var special = new Special(5, 5, 5, 5, intelligence, 5, 5);
        return new(id, id, null, 1, false, hex, 0, DerivedCombatStats.ForCharacter(special, armored ? Armor() : null), weapon, 30)
            { Ai = ai, CarriedWeapons = carried, HeldItemKey = carried.Length > 0 ? carried[0].ItemKey : null };
    }
    static AiPacket Packet(int distance = AiPacket.Charge) => new("Raider", 99, 30, 0, 0, 50, 0, 40, 1000000, 0, -1, -1, -1, distance, -1, -1, -1);
    static CombatSession Fight(HexNavigation navigation, ICombatRandom random, string initiator, params CombatantState[] combatants) =>
        new(combatants, navigation, random, initiator);
    static HexNavigation Open() => new(Array.Empty<MapObject>(), 0);
    sealed class Low : ICombatRandom { public int Between(int min, int max) => min; }

    public static void Run(Action<string, Action> check)
    {
        check("CE weaponGetDamageRadius and isGrenade: a thrown explosion, plasma or EMP weapon bursts over 2 hexes, an explosive single shot over 3", () =>
        {
            CombatWeapon frag = Frag(), plasma = CombatWeapon.Primary("Plasma Grenade", FragData(3, 26)), emp = CombatWeapon.Primary("Pulse Grenade", FragData(5, 27));
            CombatWeapon fire = CombatWeapon.Primary("Fire throw", FragData(2, 900)), rocket = Rocket();
            Assert(frag is { Grenade: true, Explodes: true, BlastRadius: 2, DamageRadius: 2 } && plasma is { Grenade: true, BlastRadius: 2 }
                && emp is { Grenade: true, DamageRadius: 2 }, "Grenades.");
            Assert(fire is { Grenade: false, Explodes: false, BlastRadius: 0, DamageRadius: 0 }, "Fire damage is no grenade in CE (the RPU Molotov deals explosion damage, so it is one).");
            Assert(rocket is { Grenade: false, Explodes: true, BlastRadius: 3, DamageRadius: 3 }, "The rocket.");
            Assert(CombatWeapon.Unarmed(DamageType.Explosion) is { Explodes: false, DamageRadius: 0 }, "No blast for a natural attack.");
        });
        check("_compute_explosion_on_extras walks ring by ring from the north-east hex, clockwise: 6 hexes per ring and step, the center left out", () =>
        {
            int[] tiles = CombatSession.BlastTiles(Centre, 3).ToArray();
            Assert(tiles.Length == 36 && tiles.Distinct().Count() == 36 && !tiles.Contains(Centre), "6 + 12 + 18 hexes.");
            Assert(tiles.Take(6).All(t => FalloutGrid.Distance(Centre, t) == 1) && tiles.Skip(6).Take(12).All(t => FalloutGrid.Distance(Centre, t) == 2)
                && tiles.Skip(18).All(t => FalloutGrid.Distance(Centre, t) == 3), "Ring by ring.");
            Assert(tiles.Take(6).SequenceEqual(Enumerable.Range(0, 6).Select(r => FalloutGrid.Neighbor(Centre, r)!.Value)), "NE, E, SE, SW, W, NW.");
            Assert(tiles[6] == OriginalPathfinder.TileInDirection(Centre, 0, 2), "The second ring starts two hexes north-east.");
        });
        check("a grenade that hits bursts on the defender's hex: the others within 2 take its damage x2, out of reach nothing; the grenade is spent", () =>
        {
            int target = Centre + 600;
            CombatantState hero = Hero(Frag()), ant = AntAt(target, "ant"), near = AntAt(FalloutGrid.Neighbor(target, 1)!.Value, "near"),
                second = AntAt(OriginalPathfinder.TileInDirection(target, 4, 2), "second"), far = AntAt(OriginalPathfinder.TileInDirection(target, 2, 3), "far");
            var fight = Fight(Open(), new CombatTests.Scripted(1, 20, 21, 22), "player", hero, ant, near, second, far);
            fight.Execute(CombatActionProposal.Attack("player", "ant"));
            WeaponExploded blast = fight.Log.OfType<WeaponExploded>().Single();
            Assert(blast is { CenterHex: var c, Radius: 2, Backwash: null, DamageType: DamageType.Explosion } && c == target, "On the ant's hex, the thrower clear.");
            Assert(blast.Hits.Select(h => (h.TargetId, h.DamageRoll)).SequenceEqual(new[] { ("near", 21), ("second", 22) }) && far.HitPoints == 6, "Ring 1, then ring 2.");
            Assert(!near.Alive && !second.Alive && fight.Log.OfType<CombatantDied>().Select(d => d.CombatantId).OrderBy(x => x).SequenceEqual(new[] { "ant", "near", "second" }),
                "All three die.");
            Assert(fight.Log.OfType<WeaponThrown>().Single() is { Spent: true, LandingHex: var l } && l == target && !hero.Weapon.IsItem, "Spent on the ant's hex.");
        });
        check("the blast meets critters outside the fight too (CE's list holds the whole map): one in reach joins as it is struck, engaging the dude", () =>
        {
            int target = Centre + 600, besideHex = FalloutGrid.Neighbor(target, 1)!.Value, awayHex = OriginalPathfinder.TileInDirection(target, 2, 3);
            CombatantState hero = Hero(Frag()), ant = AntAt(target, "ant");
            CombatantState bystander = AntAt(besideHex, "bystander"), away = AntAt(awayHex, "away");
            var fight = Fight(Open(), new CombatTests.Scripted(1, 20, 21), "player", hero, ant);
            var asked = new List<int>();
            fight.Bystander = (tile, elevation) =>
            {
                asked.Add(tile);
                return elevation == 0 && tile == besideHex ? bystander : tile == awayHex ? away : null;
            };
            fight.Execute(CombatActionProposal.Attack("player", "ant"));
            WeaponExploded blast = fight.Log.OfType<WeaponExploded>().Single();
            Assert(blast.Hits.Select(h => (h.TargetId, h.DamageRoll)).SequenceEqual(new[] { ("bystander", 21) }), $"Struck: [{string.Join(",", blast.Hits.Select(h => h.TargetId))}].");
            Assert(fight.Combatants.Contains(bystander) && !fight.Combatants.Contains(away) && fight.Log.OfType<CombatantJoined>().Single().CombatantId == "bystander"
                && !asked.Contains(awayHex) && asked.Contains(besideHex), "Only the critter within the radius joins.");
            Assert(!bystander.Alive || bystander is { Engaging: true, WhoHitMe: "player" }, "It takes the dude as its foe.");
        });
        check("a missed grenade lands 1 to distance / 2 hexes from the defender in a random direction; the defender and the thrower may be caught (backwash)", () =>
        {
            int target = Centre + 400, toward = OriginalStraightPath.RotationTo(target, Centre), landing = FalloutGrid.Neighbor(target, toward)!.Value;
            CombatantState hero = Hero(Frag()), ant = AntAt(target, "ant");
            int hp = hero.HitPoints;
            var fight = Fight(Open(), new CombatTests.Scripted(100, 1, toward, 20, 20), "player", hero, ant);
            fight.Execute(CombatActionProposal.Attack("player", "ant"));
            WeaponExploded blast = fight.Log.OfType<WeaponExploded>().Single();
            Assert(blast.CenterHex == landing && FalloutGrid.Distance(Centre, landing) == 1, "A hex from each.");
            Assert(blast.Hits.Single().TargetId == "ant" && !ant.Alive, "The missed ant is caught in the blast.");
            Assert(blast.Backwash is { TargetId: "player", Damage: > 0 } own && hero.HitPoints == hp - own.Damage && own.HitPoints == hero.HitPoints, "Backwash.");
            Assert(fight.Log.OfType<WeaponThrown>().Single() is { Spent: true, LandingHex: var l } && l == landing, "Spent where it landed.");
        });
        check("only scenery shields from a blast: a wall between a critter and the center keeps it out, a critter in the way does not", () =>
        {
            int target = Centre + 600, wallHex = FalloutGrid.Neighbor(target, 1)!.Value;
            var walled = new HexNavigation(new[] { CombatTests.Blocker(wallHex, 3, 0x03000001, "wall") }, 0);
            CombatantState hero = Hero(Frag()), ant = AntAt(target, "ant"), behind = AntAt(OriginalPathfinder.TileInDirection(target, 1, 2), "behind"),
                shielded = AntAt(FalloutGrid.Neighbor(target, 4)!.Value, "front"), back = AntAt(OriginalPathfinder.TileInDirection(target, 4, 2), "back");
            var fight = Fight(walled, new CombatTests.Scripted(1, 20, 21, 22), "player", hero, ant, behind, shielded, back);
            fight.Execute(CombatActionProposal.Attack("player", "ant"));
            WeaponExploded blast = fight.Log.OfType<WeaponExploded>().Single();
            Assert(blast.Hits.Select(h => h.TargetId).SequenceEqual(new[] { "front", "back" }) && behind.HitPoints == 6, "The wall shields; the ant in front does not.");
        });
        check("CE _combat_safety_invalidate_weapon with a radius: a protected friend nearer the target than the radius is unsafe; IN below 5 shrinks it", () =>
        {
            CombatantState hero = Hero(CombatWeapon.Unarmed(), Centre + 1200);
            int target = hero.Hex;
            CombatantState thrower = Raider("raider", Centre, Frag()), friend = Raider("friend", FalloutGrid.Neighbor(target, 0)!.Value, CombatWeapon.Unarmed(), armored: true);
            var fight = Fight(Open(), new Low(), "raider", thrower, hero, friend);
            Assert(fight.WeaponEndangersFriends(thrower, hero), "A friend a hex from the target.");
            friend.HitPoints = 0;
            Assert(!fight.WeaponEndangersFriends(thrower, hero), "A dead one does not count.");
            var bare = Fight(Open(), new Low(), "raider", Raider("raider", Centre, Frag()), Hero(CombatWeapon.Unarmed(), target),
                Raider("bare", FalloutGrid.Neighbor(target, 0)!.Value, CombatWeapon.Unarmed()));
            Assert(!bare.WeaponEndangersFriends(bare.Get("raider"), bare.Get("player")), "No explosion DR: CE does not protect it.");
            CombatantState twoAway = Raider("friend", OriginalPathfinder.TileInDirection(target, 0, 2), CombatWeapon.Unarmed(), armored: true);
            var spaced = Fight(Open(), new Low(), "raider", Raider("raider", Centre, Frag()), Hero(CombatWeapon.Unarmed(), target), twoAway);
            Assert(!spaced.WeaponEndangersFriends(spaced.Get("raider"), spaced.Get("player")), "Two hexes is not nearer than the radius.");
            var dim = Fight(Open(), new Low(), "raider", Raider("raider", Centre, Frag(), intelligence: 4), Hero(CombatWeapon.Unarmed(), target),
                Raider("friend", FalloutGrid.Neighbor(target, 0)!.Value, CombatWeapon.Unarmed(), armored: true));
            Assert(!dim.WeaponEndangersFriends(dim.Get("raider"), dim.Get("player")), "IN 4: a radius of 1 reaches nobody.");

            var close = Fight(Open(), new Low(), "raider", Raider("raider", FalloutGrid.Neighbor(target, 3)!.Value, Frag()), Hero(CombatWeapon.Unarmed(), target));
            Assert(close.WeaponEndangersFriends(close.Get("raider"), close.Get("player")), "Within its own blast, unsafe without a safe distance.");
            Assert(!close.WeaponEndangersFriends(close.Get("raider"), close.Get("player"), movesAway: true, out int safe) && safe == 2, "radius - 1 + 1.");
        });
        check("_ai_try_attack: a raider standing within its own grenade's blast steps back (_ai_move_away) and throws; told to stay, it does not throw", () =>
        {
            int heroHex = FalloutGrid.Neighbor(Centre, 1)!.Value;
            CarriedWeapon frags = new("frags", Frag(), null, 150) { Quantity = 2 };
            CombatantState raider = Raider("raider", Centre, Frag(), ai: Packet(), carried: frags);
            CombatantState hero = Hero(CombatWeapon.Unarmed(), heroHex);
            var fight = Fight(Open(), new Low(), "raider", raider, hero);
            var events = CombatAi.TakeTurn(fight);
            int moved = Array.FindIndex(events, e => e is CombatantMoved), blast = Array.FindIndex(events, e => e is WeaponExploded);
            Assert(moved >= 0 && blast > moved, "Steps back, then throws.");
            WeaponExploded exploded = (WeaponExploded)events[blast];
            Assert(exploded.Backwash == null && FalloutGrid.Distance(((CombatantMoved)events[moved]).To, heroHex) == 3, "Two hexes back, out of the blast.");
            Assert(fight.ItemMoves.Single() == new CritterItemMove(CritterItemMoveKind.Spend, "raider", "frags", 1) && raider.HeldItemKey == "frags", "One grenade spent.");

            CombatantState staying = Raider("raider", Centre, Frag(), ai: Packet(AiPacket.Stay), carried: frags);
            var held = CombatAi.TakeTurn(Fight(Open(), new Low(), "raider", staying, Hero(CombatWeapon.Unarmed(), heroHex)));
            Assert(!held.OfType<WeaponExploded>().Any() && !held.OfType<CombatantMoved>().Any(), "It holds its grenade.");
        });
        check("_ai_try_attack: a protected friend near the target makes the raider put the grenade away for another weapon", () =>
        {
            int heroHex = OriginalPathfinder.TileInDirection(Centre, 2, 4);
            CarriedWeapon frags = new("frags", Frag(), null, 150) { Quantity = 2 };
            CarriedWeapon knife = new("knife", new CombatWeapon("Knife", 4, WeaponAttackType.Melee, 1, 6, DamageType.Normal, 1, 3, 0, DerivedCombatStats.MeleeWeapons) { AnimationCode = 1 }, null, 40);
            CombatantState raider = Raider("raider", Centre, Frag(), ai: Packet(), carried: new[] { frags, knife });
            CombatantState friend = Raider("friend", FalloutGrid.Neighbor(heroHex, 0)!.Value, CombatWeapon.Unarmed(), armored: true, ai: Packet());
            var events = CombatAi.TakeTurn(Fight(Open(), new Low(), "raider", raider, Hero(CombatWeapon.Unarmed(), heroHex), friend));
            Assert(!events.OfType<WeaponExploded>().Any() && raider.HeldItemKey == "knife", $"The knife, not the grenade ({raider.HeldItemKey}).");
        });
    }
}
