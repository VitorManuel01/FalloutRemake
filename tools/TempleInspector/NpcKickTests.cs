using FalloutRemake.Runtime.Combat;

/// <summary>CE _combat_attack: anyone but the dude turns a bare-handed punch into a kick on 1d4 = 1 when its art has the kick.</summary>
internal static partial class CombatTests
{
    static void RunNpcKickChecks(Action<string, Action> check)
    {
        // A bare-handed human beside the dude, acting first; the dude keeps the spear unless a test says otherwise.
        (CombatSession Fight, CombatantState Warrior, CombatantState Dude, Scripted Random) Duel(Scripted random, bool? canKick, CombatWeapon? warriorWeapon = null, CombatWeapon? dudeWeapon = null, bool dudeFirst = false)
        {
            var dude = Player(Tile(100, 100), dudeWeapon);
            var stats = DerivedCombatStats.ForCharacter(Special.Neutral);
            var warrior = new CombatantState("warrior", "Guerreiro", 0x01000001, 1, false, Tile(100, 101), 0, stats, warriorWeapon ?? CombatWeapon.Unarmed(), stats.MaxHitPoints) { CanKick = canKick };
            return (new CombatSession(new[] { dude, warrior }, Open(), random, dudeFirst ? dude.Id : warrior.Id), warrior, dude, random);
        }
        AttackResolved Strike(CombatSession fight, string attacker, string target) =>
            fight.Execute(CombatActionProposal.Attack(attacker, target)).Events.OfType<AttackResolved>().Single();

        check("COM CE _combat_attack: a critter's punch becomes a kick on 1d4 = 1 when its art kicks, with the punch's AP and damage; the punch stays its blow", () =>
        {
            var probe = Duel(new Scripted(), canKick: true);
            int minRoll = probe.Fight.Preview(CombatActionProposal.Attack(probe.Warrior.Id, probe.Dude.Id)).Damage!.MinRoll;
            var kicked = Duel(new Scripted(1, 1, minRoll), canKick: true);
            AttackResolved kick = Strike(kicked.Fight, kicked.Warrior.Id, kicked.Dude.Id);
            var punched = Duel(new Scripted(2, 1, minRoll), canKick: true);
            AttackResolved punch = Strike(punched.Fight, punched.Warrior.Id, punched.Dude.Id);
            Assert(kick is { Kick: true, Hit: true, ActionPointsSpent: 3 } && punch is { Kick: false, Hit: true, ActionPointsSpent: 3 }
                && kick.Damage == punch.Damage && kick.DamageRoll == punch.DamageRoll, "The kick costs and hurts like the punch.");
            Assert(!kicked.Warrior.Weapon.Kick && kicked.Warrior.Weapon == CombatWeapon.Unarmed()
                && kicked.Random.Left == 0 && punched.Random.Left == 0, "The punch stays its blow; every roll used.");
        });
        check("COM CE _combat_attack: the 1d4 is rolled even when the art has no kick; never for the dude, a held weapon, or a critter whose art is unknown", () =>
        {
            var noArt = Duel(new Scripted(1, 100), canKick: false);
            Assert(!Strike(noArt.Fight, noArt.Warrior.Id, noArt.Dude.Id).Kick && noArt.Random.Left == 0, "Rolled, but no kick art.");
            var unknown = Duel(new Scripted(100), canKick: null);
            Assert(!Strike(unknown.Fight, unknown.Warrior.Id, unknown.Dude.Id).Kick && unknown.Random.Left == 0, "Unknown art: no roll.");
            var spear = CombatWeapon.Primary("Lança", FalloutRemake.Import.WeaponPrototypeData.Read(Spear()));
            var armed = Duel(new Scripted(100), canKick: true, warriorWeapon: spear);
            Assert(!Strike(armed.Fight, armed.Warrior.Id, armed.Dude.Id).Kick && armed.Random.Left == 0, "A spear: no roll.");
            var dude = Duel(new Scripted(100), canKick: true, dudeWeapon: CombatWeapon.Unarmed(), dudeFirst: true);
            Assert(!Strike(dude.Fight, dude.Dude.Id, dude.Warrior.Id).Kick && dude.Random.Left == 0, "The dude punches as chosen.");
        });
    }
}
