using System.IO;
using System.Text;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

/// <summary>
/// Combat Control: party.txt (CE partyMembersInit) and a party member played by its AI packet, with CE's party-only branch of
/// _ai_danger_source (disposition and attack_who).
/// </summary>
internal static class CompanionAiTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static int Tile(int column, int row) => row * 200 + 199 - column;
    static HexNavigation Open() => new(Array.Empty<MapObject>(), 0);
    static string LastLog = "";

    static AiPacket Packet(int attackWho, int disposition = 0, int distance = AiPacket.OnYourOwn) =>
        new("PARTY TEST", 77, 50, 0, 0, 100, 0, 1, 1, 0, 0, -1, 0, distance, attackWho, 0, disposition);

    static CombatantState Dude(int hex)
    {
        var stats = DerivedCombatStats.ForCharacter(Special.Neutral);
        return new("player", "Escolhido", null, 0, true, hex, 0, stats, CombatWeapon.Unarmed(), stats.MaxHitPoints);
    }
    static CombatantState Ally(int hex, AiPacket? ai) => CombatantState.FromPartyMember(CombatTests.Critter(Tile(1, 1), 0x0100017E, 6, 1, "dog"),
        CritterPrototypeData.Read(CombatTests.AntPrototype()), "Sulik", hex, 0, autoTurns: ai);
    static CombatantState Foe(int hex, string key) => CombatantState.FromMapCritter(CombatTests.Critter(hex, 0x0100017E, 6, 1, key),
        CritterPrototypeData.Read(CombatTests.AntPrototype()), key);

    /// <summary>Plays to the ally's turn (the dude and the foes pass), lets its AI play it and returns whom it attacked.</summary>
    static string? AllyTarget(CombatSession fight, CombatantState ally, Action<CombatSession>? before = null)
    {
        for (int guard = 0; fight.Active != ally && !fight.Turn.Over && guard < 20; guard++)
            fight.Execute(CombatActionProposal.EndTurn(fight.Active!.Id));
        Assert(fight.Active == ally, "The ally's turn never came.");
        before?.Invoke(fight);
        var events = CombatAi.TakeTurn(fight);
        LastLog = string.Join(" | ", events.Select(e => e.ToString()));
        return events.OfType<AttackResolved>().FirstOrDefault(e => e.AttackerId == ally.Id)?.TargetId;
    }

    public static void Run(Action<string, Action> check)
    {
        check("Combat Control party.txt: the Party Member sections in a row, each key list in CE's tables, none at 0 for run_away_mode and disposition", () =>
        {
            const string text = """
                [Party Member 0]   ; dude
                party_member_pid=16777216
                [Party Member 1]   ; pMSulik_PID
                party_member_pid=16777313
                area_attack_mode=always, sometimes, be_careful
                run_away_mode=none, tourniquet, never
                best_weapon=no_pref, melee, unarmed
                disposition=none, custom, defensive, aggressive, berserk
                [Party Member 3]
                party_member_pid=16777314
                """;
            var members = PartyMemberCatalog.Read(Encoding.Latin1.GetBytes(text));
            Assert(members.Count == 2 && members.ContainsKey(16777216) && !members.ContainsKey(16777314), "The sections were not read in a row from 0.");
            var sulik = members[16777313];
            Assert(sulik.SupportsAreaAttackMode(3) && !sulik.SupportsAreaAttackMode(2), "area_attack_mode was misread.");
            // tourniquet is run-away mode 4 (coward 0 .. never 5), read one past it.
            Assert(sulik.SupportsRunAwayMode(4) && sulik.SupportsRunAwayMode(5) && !sulik.SupportsRunAwayMode(0), "run_away_mode was misread.");
            Assert(sulik.SupportsDisposition(0) && !sulik.SupportsDisposition(1) && sulik.SupportsDisposition(4) && !sulik.SupportsDisposition(-1),
                "disposition was misread.");
            Assert(sulik.SupportsBestWeapon(5) && !sulik.SupportsBestWeapon(4) && !sulik.SupportsDistance(0) && !sulik.SupportsChemUse(0),
                "An unlisted key was offered.");
            bool refused = false;
            try { PartyMemberCatalog.Read(Encoding.Latin1.GetBytes("[Party Member 0]\nparty_member_pid=1\ndistance=far\n")); }
            catch (InvalidDataException) { refused = true; }
            Assert(refused, "An unknown party.txt word was accepted.");
        });

        check("Combat Control a party member with AutoTurns is played by its packet: the AI takes its turn, it stays on the dude's party and may aim", () =>
        {
            CombatantState dude = Dude(Tile(10, 10)), ally = Ally(Tile(11, 10), Packet(AiPacket.Closest)), foe = Foe(Tile(12, 10), "ant");
            Assert(ally is { PartyMember: true, AutoTurns: true, PlayerControlled: false, DudeParty: true, Team: 0 } && !foe.DudeParty,
                "The automated party member is not on the dude's party.");
            foe.WhoHitMe = "player";
            var fight = new CombatSession(new[] { dude, ally, foe }, Open(), new SeededCombatRandom(3), initiatorId: "player", smartEndRules: true);
            string? bitten = AllyTarget(fight, ally, f =>
                Assert(f.Preview(CombatActionProposal.Attack("dog", "ant", HitLocation.Head)).Status != CombatActionStatus.CannotAim,
                    "The automated party member cannot aim."));
            Assert(bitten == "ant" && ally.LastTarget == "ant", $"The automated party member did not attack the foe ({bitten}).");
        });

        check("Combat Control _ai_danger_source for a party member: whomever keeps its danger, closest drops it, whomever_attacking_me takes who attacks the dude", () =>
        {
            // near: beside the ally, holds the ally as its danger; far: 2 hexes away, attacks the dude.
            (CombatSession Fight, CombatantState Ally) Setup(int attackWho, int disposition = 0)
            {
                CombatantState dude = Dude(Tile(10, 10)), ally = Ally(Tile(11, 10), Packet(attackWho, disposition)),
                    near = Foe(Tile(12, 10), "near"), far = Foe(Tile(13, 10), "far");
                var fight = new CombatSession(new[] { dude, ally, near, far }, Open(), new SeededCombatRandom(5), initiatorId: "player", smartEndRules: true);
                // Set on the ally's turn: the session's opening and the others' turns rewrite who holds whom.
                return (fight, ally);
            }
            string? Target(int attackWho, bool farFlees = false, int disposition = 0)
            {
                var (fight, ally) = Setup(attackWho, disposition);
                return AllyTarget(fight, ally, f =>
                {
                    CombatantState near = f.Get("near"), far = f.Get("far");
                    near.WhoHitMe = "dog"; far.WhoHitMe = "player";
                    near.LastTarget = "dog"; far.LastTarget = "player";
                    ally.WhoHitMe = "far"; ally.LastTarget = null;
                    far.Fleeing = farFlees;
                });
            }
            Assert(Target(AiPacket.Whomever) == "far", $"attack_who whomever did not keep its danger ({Target(AiPacket.Whomever)}): {LastLog}");
            Assert(Target(AiPacket.Closest) == "near", $"attack_who closest did not drop its danger for the nearest attacker ({Target(AiPacket.Closest)}).");
            Assert(Target(AiPacket.WhomeverAttackingMe) == "far", $"attack_who whomever_attacking_me did not pick the dude's attacker ({Target(AiPacket.WhomeverAttackingMe)}).");
            // Defensive (2) ignores fleeing critters: the dude's fleeing attacker is not chased.
            Assert(Target(AiPacket.WhomeverAttackingMe, farFlees: true, disposition: 2) == "near", "A defensive party member chased a fleeing critter.");
        });
    }
}
