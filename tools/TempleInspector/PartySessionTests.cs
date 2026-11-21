using System.IO;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

/// <summary>CMP-001 (Full Party Control): a party member fights on the dude's side and its turns are played by hand.</summary>
internal static class PartySessionTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static int Tile(int column, int row) => row * 200 + 199 - column;
    static CombatantState Dude(int hex)
    {
        var stats = DerivedCombatStats.ForCharacter(Special.Neutral);
        return new("player", "Escolhido", null, 0, true, hex, 0, stats, CombatWeapon.Unarmed(), stats.MaxHitPoints);
    }
    static CombatantState Ally(int hex) => CombatantState.FromPartyMember(CombatTests.Critter(Tile(1, 1), 0x0100017E, 6, 1, "dog"),
        CritterPrototypeData.Read(CombatTests.AntPrototype()), "Smoke", hex, 0);
    static CombatantState Foe(int hex) => CombatantState.FromMapCritter(CombatTests.Critter(hex, 0x0100017E, 6, 1, "ant"),
        CritterPrototypeData.Read(CombatTests.AntPrototype()), "Formiga");
    static HexNavigation Open() => new(Array.Empty<MapObject>(), 0);

    public static void Run(Action<string, Action> check)
    {
        check("combat CMP-001 a party member is the player's to play: it gets its turn without a danger, the AI refuses it, it bites and ends it; the dude's own actions stay his", () =>
        {
            int dudeHex = Tile(10, 10), allyHex = Tile(11, 10), foeHex = Tile(12, 10);
            CombatantState dude = Dude(dudeHex), ally = Ally(allyHex), foe = Foe(foeHex);
            Assert(ally is { PartyMember: true, PlayerControlled: true, IsPlayer: false, Team: 0, Id: "dog", HitPoints: 6 } && dude.PlayerControlled && !foe.PlayerControlled,
                "The party member is not a player-controlled team-0 combatant.");
            var fight = new CombatSession(new[] { dude, ally, foe }, Open(), new SeededCombatRandom(3), initiatorId: "player", smartEndRules: true);
            int guard = 0;
            while (fight.Active != ally && !fight.Turn.Over && guard++ < 20)
            {
                if (fight.Active!.IsPlayer) fight.Execute(CombatActionProposal.EndTurn("player"));
                else CombatAi.TakeTurn(fight);
            }
            // Without a danger of its own it still acts (a foe would have been skipped), and it never holds the dude as one.
            Assert(fight.Active == ally && ally.WhoHitMe != "player" && ally.ActionPoints == ally.Stats.MaxActionPoints, $"The party member's turn was skipped ({fight.Active?.Id}).");
            bool refused = false;
            try { CombatAi.TakeTurn(fight); } catch (InvalidOperationException) { refused = true; }
            Assert(refused && fight.Active == ally, "The AI played the party member's turn.");
            Assert(fight.Preview(CombatActionProposal.OpenInventory("dog")).Status == CombatActionStatus.InvalidTarget
                && fight.Preview(CombatActionProposal.LeaveCombat("dog")).Status == CombatActionStatus.InvalidTarget
                && fight.Preview(CombatActionProposal.SwitchHand("dog")).Status == CombatActionStatus.NoItem
                && fight.Preview(CombatActionProposal.Attack("dog", "ant", HitLocation.Head)).Status == CombatActionStatus.CannotAim
                && fight.Preview(CombatActionProposal.UndoMove("dog")).Status == CombatActionStatus.UndoUnavailable, "The party member took one of the dude's actions.");
            int ap = ally.ActionPoints;
            var bite = fight.Execute(CombatActionProposal.Attack("dog", "ant"));
            Assert(bite.Status == CombatActionStatus.Ready && ally.ActionPoints < ap && bite.Events.OfType<AttackResolved>().Single().AttackerId == "dog",
                $"The party member could not bite: {bite.Status}.");
            var ended = fight.Execute(CombatActionProposal.EndTurn("dog"));
            Assert(ended.Status == CombatActionStatus.Ready && fight.Active != ally, "The party member's turn did not end.");
        });

        check("combat CMP-001 a party member fights only on the dude's team", () =>
        {
            var stats = DerivedCombatStats.ForCharacter(Special.Neutral);
            var turncoat = new CombatantState("dog", "Smoke", null, 1, false, Tile(11, 10), 0, stats, CombatWeapon.Unarmed(), stats.MaxHitPoints) { PartyMember = true };
            bool refused = false;
            try { _ = new CombatSession(new[] { Dude(Tile(10, 10)), turncoat, Foe(Tile(14, 10)) }, Open(), new SeededCombatRandom(1)); }
            catch (InvalidDataException) { refused = true; }
            Assert(refused, "A party member on another team was accepted.");
            refused = false;
            try { _ = new CombatSession(new[] { Ally(Tile(11, 10)), Foe(Tile(14, 10)) }, Open(), new SeededCombatRandom(1)); }
            catch (InvalidDataException) { refused = true; }
            Assert(refused, "A party member fought without the dude.");
        });

        check("combat CMP-001 the defeat of the dude ends the fight while his ally lives", () =>
        {
            var dude = Dude(Tile(10, 10));
            var ally = Ally(Tile(12, 10));
            var foe = Foe(Tile(10, 11));
            var fight = new CombatSession(new[] { dude, ally, foe }, Open(), new CombatTests.Scripted(100), "player");
            var events = fight.ApplyExplosion(dude.Hex, 0, 100, 100);
            Assert(!dude.Alive && ally.Alive && foe.Alive && fight.Active == null
                && fight.Turn is { Over: true, WinningTeam: 1 } && events.OfType<CombatEnded>().Count() == 1,
                "The party kept playing after the protagonist's defeat.");
        });

        check("combat CMP-001 a fallen ally gives no XP to the dude", () =>
        {
            var dude = Dude(Tile(10, 10));
            var ally = Ally(Tile(12, 10));
            var foe = Foe(Tile(10, 11));
            var fight = new CombatSession(new[] { dude, ally, foe }, Open(), new CombatTests.Scripted(100), "player");
            var events = fight.ApplyExplosion(ally.Hex, 0, 100, 100);
            Assert(!ally.Alive && fight.Turn.ExperienceAwarded == 0
                && events.OfType<CombatantDied>().Single() == new CombatantDied(ally.Id, CombatSession.ExplosionKiller, 0),
                "A friendly explosive kill gave XP for the party member.");
        });
    }
}
