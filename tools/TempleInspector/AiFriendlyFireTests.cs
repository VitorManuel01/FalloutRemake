using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>AI audit: CE _cai_retargetTileFromFriendlyFire and _cai_attackWouldIntersect.</summary>
internal static class AiFriendlyFireTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    const int Centre = 20100;

    static AiPacket Packet() => new("Raider", 99, 30, 0, 0, 50, 0, 40, 1000000, 0, -1, -1, -1, AiPacket.Charge, -1, -1, -1);
    static CombatWeapon Pistol() => new("10mm pistol", 8, WeaponAttackType.Ranged, 5, 12, DamageType.Normal, 25, 5, 3, DerivedCombatStats.SmallGuns) { AnimationCode = 5 };
    static CombatantState Raider(string id, int hex, CombatWeapon weapon, int rotation = 0, int intelligence = 5) =>
        new(id, id, null, 1, false, hex, 0, DerivedCombatStats.ForCharacter(new Special(5, 5, 5, 5, intelligence, 5, 5)), weapon, 30)
            { Ai = Packet(), Rotation = rotation };
    static CombatantState Hero(int hex) =>
        new("player", "p", null, 0, true, hex, 0, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 30);
    static CombatSession Fight(string initiator, params CombatantState[] combatants) =>
        new(combatants, new HexNavigation(Array.Empty<MapObject>(), 0), new Low(), initiator);
    sealed class Low : ICombatRandom { public int Between(int min, int max) => min; }

    public static void Run(Action<string, Action> check)
    {
        check("_cai_attackWouldIntersect: an armed teammate's line of fire meets the critter first; unarmed, it never does", () =>
        {
            int heroHex = OriginalPathfinder.TileInDirection(Centre, 2, 6), between = OriginalPathfinder.TileInDirection(Centre, 2, 3);
            CombatantState gunner = Raider("gunner", Centre, Pistol(), rotation: 2), runner = Raider("runner", between, CombatWeapon.Unarmed()), hero = Hero(heroHex);
            var fight = Fight("gunner", gunner, runner, hero);
            Assert(fight.AttackWouldIntersect(gunner, hero, runner), "In the line.");
            CombatantState aside = Raider("aside", OriginalPathfinder.TileInDirection(Centre, 1, 3), CombatWeapon.Unarmed());
            Assert(!Fight("gunner", gunner, aside, hero).AttackWouldIntersect(gunner, hero, aside), "Off the line.");
            CombatantState fists = Raider("fists", Centre, CombatWeapon.Unarmed(), rotation: 2);
            Assert(!Fight("fists", fists, runner, hero).AttackWouldIntersect(fists, hero, runner), "No weapon, no line of fire.");
        });
        check("_cai_retargetTileFromFriendlyFire: closing in on the target a stronger gunner aims at, a raider in its line heads for a hex beside the target", () =>
        {
            int heroHex = OriginalPathfinder.TileInDirection(Centre, 2, 8), start = OriginalPathfinder.TileInDirection(Centre, 2, 2);
            CombatantState gunner = Raider("gunner", Centre, Pistol(), rotation: 2), runner = Raider("runner", start, CombatWeapon.Unarmed()), hero = Hero(heroHex);
            gunner.LastTarget = "player";
            var fight = Fight("runner", runner, gunner, hero);
            CombatAi.TakeTurn(fight);
            int[] aside = { FalloutGrid.Neighbor(heroHex, 3)!.Value, FalloutGrid.Neighbor(heroHex, 1)!.Value };
            CombatantMoved first = fight.Log.OfType<CombatantMoved>().First(m => m.CombatantId == "runner");
            Assert(aside.Contains(first.To), $"Beside the target off the gunner's line ({first.To}; {string.Join(", ", aside)}).");

            // Without the gunner aiming at the dude (no last target), the raider walks straight in.
            CombatantState idle = Raider("gunner", Centre, Pistol(), rotation: 2), direct = Raider("runner", start, CombatWeapon.Unarmed());
            var plain = Fight("runner", direct, idle, Hero(heroHex));
            CombatAi.TakeTurn(plain);
            int straight = plain.Log.OfType<CombatantMoved>().First(m => m.CombatantId == "runner").To;
            Assert(FalloutGrid.Distance(straight, heroHex) == 1 && !aside.Contains(straight), $"Straight in ({straight}).");

            // A teammate without a weapon item keeps no line of fire clear.
            CombatantState weak = Raider("gunner", Centre, CombatWeapon.Unarmed(), rotation: 2), alone = Raider("runner", start, Pistol());
            weak.LastTarget = "player";
            var weaker = Fight("runner", alone, weak, Hero(heroHex));
            Assert(!weaker.AttackWouldIntersect(weak, weaker.Get("player"), alone), "An unarmed teammate has no line of fire to keep clear.");
        });
    }
}
