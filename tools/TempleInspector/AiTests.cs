using System.Text;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

internal static class AiTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static int Tile(int column, int row) => row * 200 + 199 - column;
    static int Walk(int from, int direction, int steps) { for (int i = 0; i < steps; i++) from = FalloutGrid.Neighbor(from, direction)!.Value; return from; }
    static readonly int Centre = Tile(100, 100);

    // The Rat packet's numbers (ai.txt [Rat]: max_dist 15, min_to_hit 0, min_hp 0, hurt_too_much blind, called_freq 1000000).
    internal static AiPacket Rat(int minHp = 0, int minToHit = 0, int calledFrequency = 1000000, int maxDistance = 15) =>
        new("Rat", 7, maxDistance, minToHit, minHp, 45, 0x40, 40, calledFrequency, 0, -1, -1, -1, -1, -1, -1, -1);

    static CombatantState Ant(int hex, string key, AiPacket ai, Func<DerivedCombatStats, DerivedCombatStats>? stats = null, int rotation = 4)
    {
        var source = CombatTests.Critter(hex, 0x0100017E, 6, 1, key);
        source = source with { Header = source.Header with { Rotation = rotation } };
        var ant = CombatantState.FromMapCritter(source, CritterPrototypeData.Read(CombatTests.AntPrototype()), key, ai: ai);
        return stats == null ? ant : new CombatantState(ant.Id, ant.Name, ant.Pid, ant.Team, false, ant.Hex, 0, stats(ant.Stats), ant.Weapon, ant.HitPoints, ant.Experience)
            { Ai = ai, KillType = ant.KillType, Rotation = ant.Rotation };
    }
    static CombatantState Hero(int hex = 0, CombatWeapon? weapon = null) =>
        new("player", "p", null, 0, true, hex == 0 ? Centre : hex, 0, DerivedCombatStats.ForCharacter(Special.Neutral), weapon ?? CombatWeapon.Unarmed(), 30);
    // Ends the player's turns until the given creature acts.
    static void Until(CombatSession fight, string id)
    {
        for (int guard = 0; guard < 10 && !fight.Turn.Over && fight.Active!.Id != id; guard++) fight.Execute(CombatActionProposal.EndTurn("player"));
    }
    static CombatSession Fight(IEnumerable<CombatantState> combatants, string initiator, params int[] rolls) =>
        new(combatants, new HexNavigation(Array.Empty<MapObject>(), 0), new CombatTests.Scripted(rolls), initiator);

    const string Packets = """
        ; comment line
        [Rat]
        aggression=45
        attack_end=50140
        attack_start=50140
        called_freq=1000000
        chance=0
        color=58
        font=101
        hurt_too_much=blind
        max_dist=15
        min_hp=0
        min_to_hit=0
        miss_end=50160
        miss_start=50160
        move_end=50120
        move_start=50120
        outline_color=55
        packet_num=7
        run_end=50100
        run_start=50100
        secondary_freq=40
        [Dumar]
        aggression=10
        attack_end=1
        attack_start=1
        called_freq=10
        chance=15
        color=1
        disposition=none
        distance=Charge
        font=1
        hurt_too_much=crippled_legs, blind
        max_dist=10
        min_hp=10
        min_to_hit=10
        miss_end=1
        miss_start=1
        move_end=1
        move_start=1
        outline_color=1
        packet_num=143
        run_away_mode=coward
        run_end=1
        run_start=1
        secondary_freq=5000
        [Copy]
        aggression=0
        attack_end=1
        attack_start=1
        called_freq=1
        chance=0
        color=1
        font=1
        max_dist=1
        min_hp=0
        min_to_hit=0
        miss_end=1
        miss_start=1
        move_end=1
        move_start=1
        outline_color=1
        packet_num=7
        run_end=1
        run_start=1
        secondary_freq=1
        """;

    sealed class Lowest : ICombatRandom { public int Between(int min, int max) => min; }

    public static void Run(Action<string, Action> check)
    {
        check("ai.txt taunt fields as aiInit reads them: font, palette colors, the run/move/attack/miss ranges, the eight hit ranges with the groin's end + 1", () =>
        {
            var rat = AiPacketCatalog.Read(Encoding.Latin1.GetBytes(Packets))[7];
            Assert(rat is { Font: 101, Color: 58, OutlineColor: 55 } && rat.Run == new AiMessageRange(50100, 50100) && rat.Move == new AiMessageRange(50120, 50120)
                && rat.Attack == new AiMessageRange(50140, 50140) && rat.Miss == new AiMessageRange(50160, 50160) && rat.Hit.All(h => h == AiMessageRange.None),
                "The Rat's ranges (no hit keys: empty).");
            var hit = AiPacketCatalog.Read(Encoding.Latin1.GetBytes(Packets.Replace("run_start=50100", string.Join((char)10, "run_start=50100", "hit_head_start=1000", "hit_head_end=1004", "hit_groin_start=1070", "hit_groin_end=1074"))))[7];
            Assert(hit.Hit[0] == new AiMessageRange(1000, 1004) && hit.Hit[7] == new AiMessageRange(1070, 1075) && hit.Hit[3] == AiMessageRange.None,
                "Head as written; the groin's end one past it (ai->hit[HIT_LOCATION_GROIN].end++).");
        });
        check("_combatai_msg: d100 against the packet's chance, a line in the range; melee taunts the attack and its hit, the first step closer and the run taunt once; the dude and a ranged shot's attacker-side outcome stay silent", () =>
        {
            var lines = new Dictionary<int, string> { [10] = "attack", [20] = "torso", [30] = "miss", [40] = "move", [50] = "run" };
            AiPacket Talker(int chance, int minHp = 0) => Rat(minHp: minHp) with
            {
                Chance = chance, Attack = new(10, 10), Miss = new(30, 30), Move = new(40, 40), Run = new(50, 50),
                Hit = Enumerable.Range(0, 8).Select(i => i == (int)HitLocation.Torso ? new AiMessageRange(20, 20) : AiMessageRange.None).ToArray()
            };
            CombatSession Talking(CombatSession fight) { fight.Taunts = new CombatTaunts(id => lines.GetValueOrDefault(id), new Lowest()); return fight; }
            CombatSession Session(params CombatantState[] fighters) => new(fighters, new HexNavigation(Array.Empty<MapObject>(), 0), new Lowest(), fighters[^1].Id);
            // Beside the dude: each blow is the attack line, then (the dude alive) the hit line, both the ant's.
            var melee = Talking(Session(Hero(), Ant(Walk(Centre, 1, 1), "ant", Talker(100))));
            CombatAi.TakeTurn(melee);
            var log = melee.Log.ToList();
            var taunts = log.OfType<CombatantTaunted>().ToArray();
            int blows = log.OfType<AttackResolved>().Count();
            Assert(blows > 0 && taunts.Length == 2 * blows && taunts.All(t => t.CombatantId == "ant" && t.Color == 0)
                && taunts.Select(t => t.Text).SequenceEqual(Enumerable.Repeat(new[] { "attack", "torso" }, blows).SelectMany(x => x)),
                $"Attack then hit, once per blow ({string.Join(",", taunts.Select(t => t.Text))}).");
            int first = log.FindIndex(e => e is AttackResolved);
            Assert(log[first - 1] is CombatantTaunted { Type: AiMessageType.Attack } && log[first + 1] is CombatantTaunted { Type: AiMessageType.Hit, MessageId: 20 },
                "The attack line before the blow, the hit line after it.");
            // Chance 0: d100 (here 1) is above it, silence.
            var quiet = Talking(Session(Hero(), Ant(Walk(Centre, 1, 1), "ant", Talker(0))));
            CombatAi.TakeTurn(quiet);
            Assert(!quiet.Log.OfType<CombatantTaunted>().Any() && quiet.Log.OfType<AttackResolved>().Any(), "Chance 0 never talks.");
            // Three hexes out: one move line, before the step.
            var far = Talking(Session(Hero(), Ant(Walk(Centre, 1, 3), "ant", Talker(100))));
            CombatAi.TakeTurn(far);
            var farLog = far.Log.ToList();
            Assert(farLog.OfType<CombatantTaunted>().Count(t => t.Type == AiMessageType.Move) == 1
                && farLog.FindIndex(e => e is CombatantTaunted { Type: AiMessageType.Move }) < farLog.FindIndex(e => e is CombatantMoved), "One move line, then the walk.");
            // Below min_hp: the run line goes with the run, and nothing else is said.
            var runner = Talking(Session(Hero(), Ant(Walk(Centre, 1, 3), "ant", Talker(100, minHp: 7))));
            CombatAi.TakeTurn(runner);
            Assert(runner.Log.OfType<CombatantTaunted>().Select(t => (t.Type, t.Text)).SequenceEqual(new[] { (AiMessageType.Run, "run") })
                && runner.Log.OfType<CombatantFleeing>().Any(), "One run line as it flees.");
            // Without Taunts the log has no lines at all.
            var plain = Session(Hero(), Ant(Walk(Centre, 1, 1), "ant", Talker(100)));
            CombatAi.TakeTurn(plain);
            Assert(!plain.Log.OfType<CombatantTaunted>().Any(), "No CombatTaunts, no taunts.");
            // The dude shoots the ant: _action_ranged makes the struck defender speak; the dude never does.
            var pistol = CombatWeapon.Primary("pistol", WeaponPrototypeData.Read(CombatTests.Pistol()), rounds: 12);
            var shot = Talking(Session(Ant(Walk(Centre, 1, 3), "ant", Talker(100)), Hero(weapon: pistol)));
            Assert(shot.Execute(CombatActionProposal.Attack("player", "ant")).Status == CombatActionStatus.Ready, "The dude fires.");
            Assert(shot.Log.OfType<CombatantTaunted>().Select(t => (t.CombatantId, t.Type)).SequenceEqual(new[] { ("ant", AiMessageType.Hit) }),
                $"Only the ant's hit line ({string.Join(",", shot.Log.OfType<CombatantTaunted>())}).");
        });
        check("ai.txt packets parse as CE aiInit: required integers, hurt_too_much flags, enumerated keys with CE's off-by-one, first packet number wins", () =>
        {
            var packets = AiPacketCatalog.Read(Encoding.Latin1.GetBytes(Packets));
            AiPacket rat = Rat(), none = rat with { };
            AiPacket Plain(AiPacket p) => p with { Font = 0, Color = 0, OutlineColor = 0, Run = none.Run, Move = none.Move, Attack = none.Attack, Miss = none.Miss, Hit = rat.Hit, ChemPrimaryDesire = rat.ChemPrimaryDesire };
            Assert(Plain(packets[7]) == (rat with { Hit = rat.Hit }) && packets.Count == 2, "Rat, and the later packet 7 ignored.");
            Assert(packets[143] is { MaxDistance: 10, MinToHit: 10, MinHitPoints: 10, CalledFrequency: 10, Chance: 15, Distance: AiPacket.Charge, HurtTooMuch: 0x4C,
                RunAwayMode: 0, Disposition: -1, AttackWho: -1 }, "Dumar-like packet.");
            try { AiPacketCatalog.Read(Encoding.Latin1.GetBytes(Packets.Replace("max_dist=15", ""))); throw new Exception("Missing max_dist accepted."); }
            catch (InvalidDataException) { }
        });
        check("a creature closes in along the CE pathfinder's route to the player's hex, drops the last step and strikes; the plain blow names the torso", () =>
        {
            int start = Walk(Centre, 1, 3);
            var fight = Fight(new[] { Hero(), Ant(start, "ant", Rat()) }, "ant", 1, 1);
            CombatAi.TakeTurn(fight);
            int[] route = OriginalPathfinder.FindPath(start, Centre, _ => false, inCombat: true, checkDestination: false)!;
            int[] expected = route.Take(2).Aggregate(new List<int>(), (hexes, r) => { hexes.Add(OriginalPathfinder.TileInDirection(hexes.Count == 0 ? start : hexes[^1], r, 1)); return hexes; }).ToArray();
            Assert(fight.Log.OfType<CombatantMoved>().Single().Path.SequenceEqual(expected), "The CE route, minus the occupied last hex.");
            Assert(fight.Log.OfType<AttackResolved>().Single() is { AttackerId: "ant", Location: HitLocation.Torso, ActionPointsSpent: 3, Chance: 53 }
                && fight.Active!.IsPlayer && fight.Get("ant").WhoHitMe == "player", "One blow with the 3 AP left, then the turn ends.");
            // Out of AP after closing in: no blow, no stall.
            var far = Fight(new[] { Hero(), Ant(Walk(Centre, 1, 4), "ant", Rat()) }, "ant");
            CombatAi.TakeTurn(far);
            Assert(far.Log.OfType<CombatantMoved>().Single().Path.Length == 3 && !far.Log.OfType<AttackResolved>().Any() && far.Active!.IsPlayer, "Closed in, then ended the turn.");
        });
        check("called shots follow _ai_called_shot: one draw in called_freq while an aimed blow is affordable, IN 5 picks a location, min_to_hit read with CE's swapped arguments", () =>
        {
            int beside = Walk(Centre, 1, 1);
            Func<DerivedCombatStats, DerivedCombatStats> smart = s => s with { Special = s.Special with { Intelligence = 5 } };
            var aimed = Fight(new[] { Hero(), Ant(beside, "ant", Rat(calledFrequency: 1), smart) }, "ant", 1, 0, 1, 1);
            CombatAi.TakeTurn(aimed);
            Assert(aimed.Log.OfType<AttackResolved>().Single() is { Location: HitLocation.Head, ActionPointsSpent: 4, Chance: 33 },
                "Head: +1 AP, -20 to hit for an unarmed blow (65 - AC 5 - 7 AP the player holds - 20).");
            // The check reads the right leg's chance (65 - 12 - 10 = 43) whatever the location: at min_to_hit 44 it falls back to the torso.
            var careful = Fight(new[] { Hero(), Ant(beside, "ant", Rat(minToHit: 44, calledFrequency: 1), smart) }, "ant", 1, 6, 1, 1);
            CombatAi.TakeTurn(careful);
            Assert(careful.Log.OfType<AttackResolved>().Single() is { Location: HitLocation.Torso, ActionPointsSpent: 3 }, "Below min_to_hit: torso, after both draws.");
            var plain = Fight(new[] { Hero(), Ant(beside, "ant", Rat(calledFrequency: 1)) }, "ant", 1, 1, 1);
            CombatAi.TakeTurn(plain);
            Assert(plain.Log.OfType<AttackResolved>().Single().Location == HitLocation.Torso, "IN 1: no location draw.");
        });
        check("too hurt (min_hp, hurt_too_much) or unable to hit, a creature flees each turn and disengages past max_dist; fleeing too, it stays in the list (CE maneuver == DISENGAGING) and the dude ends the fight", () =>
        {
            var fight = Fight(new[] { Hero(), Ant(Walk(Centre, 1, 3), "ant", Rat(minHp: 7)) }, "ant");
            var ant = fight.Get("ant");
            CombatAi.TakeTurn(fight);
            Assert(fight.Log.OfType<CombatantFleeing>().Single() is { CombatantId: "ant", Reason: "below min_hp" } && ant.Fleeing
                && FalloutGrid.Distance(ant.Hex, Centre) == 8 && fight.Active!.IsPlayer, "Ran 5 hexes straight away.");
            Assert(fight.Preview(CombatActionProposal.LeaveCombat("player")).Status == CombatActionStatus.Ready, "A fleeing creature wants to stop.");
            Until(fight, "ant"); CombatAi.TakeTurn(fight);
            Until(fight, "ant"); CombatAi.TakeTurn(fight);
            Assert(FalloutGrid.Distance(ant.Hex, Centre) == 18 && !ant.Disengaging && fight.Log.OfType<CombatantFleeing>().Count() == 1, "Still fleeing, below max_dist.");
            Until(fight, "ant"); CombatAi.TakeTurn(fight);
            Assert(FalloutGrid.Distance(ant.Hex, Centre) == 18, "Past max_dist: disengaging, no step.");
            Until(fight, "player");
            Assert(ant.Disengaging && ant.Fleeing && ant.InFight && !fight.Turn.Over && !fight.Log.OfType<CombatantDisengaged>().Any(),
                "Fleeing and disengaging: still in the list after the round's end.");
            Assert(fight.Preview(CombatActionProposal.LeaveCombat("player")).Status == CombatActionStatus.Ready, "The dude may end the fight.");
            var blind = Fight(new[] { Hero(), Ant(Walk(Centre, 1, 3), "ant", Rat()) }, "ant");
            blind.Get("ant").SetConditions(DamageFlags.Blind);
            CombatAi.TakeTurn(blind);
            Assert(blind.Log.OfType<CombatantFleeing>().Single().Reason == "hurt_too_much", "Blind is what the Rat packet fears.");
            var hopeless = Fight(new[] { Hero(), Ant(Walk(Centre, 1, 1), "ant", Rat(minToHit: 95)) }, "ant");
            CombatAi.TakeTurn(hopeless);
            Assert(hopeless.Log.OfType<CombatantFleeing>().Single().Reason == "cannot possibly hit" && !hopeless.Log.OfType<AttackResolved>().Any(), "Below min_to_hit even point blank.");
        });
        check("whoHitMe bookkeeping: creatures hold the player, the player its target; a friend's death unseen by its killer sends an onlooker 10 hexes from the corpse", () =>
        {
            // The near ant (east, 2 hexes) dies to the spear; the far ant (11 hexes east, facing west) sees it fall but not the player.
            int near = Walk(Centre, 1, 2), far = Walk(Centre, 1, 11);
            var fight = Fight(new[] { Hero(weapon: WorldCombatTests.Spear()), Ant(near, "near", Rat()), Ant(far, "far", Rat()) }, "player", 1, 11);
            var watcher = fight.Get("far");
            Assert(watcher.WhoHitMe == "player" && watcher.Engaging && fight.Get("player").WhoHitMe == null, "Every creature that noticed the player holds it.");
            watcher.Engaging = false;
            fight.Execute(CombatActionProposal.Attack("player", "near"));
            Assert(!fight.Get("near").Alive && fight.Get("player").WhoHitMe == "near" && fight.Get("near").WhoHitMe == "player"
                && watcher.Engaging && watcher.FriendlyDead == "near", "The watcher remembers the corpse.");
            fight.Execute(CombatActionProposal.EndTurn("player"));
            Assert(fight.Active == watcher, "The watcher's turn.");
            CombatAi.TakeTurn(fight);
            // It closes in on the player with all its AP; none are left to keep away from the corpse, so it still remembers it.
            Assert(fight.Log.OfType<CombatantMoved>().Single(m => m.CombatantId == "far").Path.Length == 5 && watcher.FriendlyDead == "near", "Moved toward its danger.");
            Assert(CombatAi.Rating(fight.Get("player")) == 10 + fight.Get("player").EffectiveArmorClass && CombatAi.Rating(fight.Get("near")) == 0, "_combatai_rating.");
        });
        check("the world gives temple creatures their script packets (ants Rat 7, radscorpions Scorpion 8, Cameron Dumar 143) and keeps a disengaged creature as a survivor", () =>
        {
            var packets = new Dictionary<int, AiPacket> { [7] = Rat(minHp: 7), [8] = Rat() with { Name = "Scorpion", Number = 8 } };
            var world = new WorldSession(_ => WorldCombatTests.Map(), new[] { 3, 126 }, aiPackets: packets);
            var fight = world.BeginCombat(WorldCombatTests.NearAnt(world, "map3:far-ant"), WorldCombatTests.Spear(), new CombatTests.Scripted());
            var ant = fight.Get("map3:far-ant");
            Assert(ant.Ai == packets[7] && fight.Get("player").Ai == null, "Rat packet from zclrat.");
            for (int guard = 0; guard < 20 && !fight.Turn.Over; guard++)
                if (fight.Active!.IsPlayer) fight.Execute(CombatActionProposal.EndTurn("player")); else CombatAi.TakeTurn(fight);
            Assert(fight.Turn.Over && ant.Disengaged && world.CommitCombat(fight) == CombatCommitStatus.Ready
                && world.Survivors.Single() is { Key: "map3:far-ant", HitPoints: 6 } s && s.Hex == ant.Hex && world.Defeated.Count == 0, "Survivor where it stopped.");
            Assert(new WorldSession(_ => WorldCombatTests.Map(), new[] { 3, 126 }).BeginCombat(WorldCombatTests.NearAnt(world, "map3:far-ant"), WorldCombatTests.Spear(),
                new CombatTests.Scripted()).Get("map3:far-ant").Ai == null, "Without ai.txt, the provisional behavior stays.");
            try { new WorldSession(_ => WorldCombatTests.Map(), new[] { 3, 126 }, aiPackets: new Dictionary<int, AiPacket>()).BeginCombat(WorldCombatTests.NearAnt(world, "map3:far-ant"),
                    WorldCombatTests.Spear(), new CombatTests.Scripted()); throw new Exception("A missing packet was accepted."); }
            catch (InvalidDataException) { }
            Assert(WorldSession.ScriptPackets[0x0100017E] == 7 && WorldSession.ScriptPackets[0x01000005] == 8 && WorldSession.CameronPacket == 143, "Script packets.");
        });
        check("a critter without a script packet fights with the one its map record stores (CE critterDataRead), else its PRO default", () =>
        {
            const int citizen = 0x01000017, child = 0x01000034;
            int Tile(int column, int row) => row * 200 + 199 - column;
            MapDocument map = WorldCombatTests.Map();
            MapObject stored = CombatTests.Critter(Tile(98, 104), citizen, 6, 1, "map3:citizen");
            stored = stored with { State = new Dictionary<string, int>(stored.State) { ["aiPacket"] = 24 } };
            var objects = map.ObjectLayers[0].Objects.Append(stored).Append(CombatTests.Critter(Tile(100, 104), child, 6, 1, "map3:child")).ToArray();
            map = map with { ObjectLayers = new[] { map.ObjectLayers[0] with { Objects = objects, DeclaredCount = objects.Length } },
                Prototypes = map.Prototypes.Append(CombatTests.AntPrototype(pid: citizen)).Append(CombatTests.AntPrototype(pid: child)).ToArray() };
            // The synthetic PRO leaves its AI packet field (offset 36) at 0.
            var packets = new Dictionary<int, AiPacket> { [7] = Rat(), [24] = Rat() with { Name = "Tough Citizen", Number = 24 }, [0] = Rat() with { Name = "Default", Number = 0 } };
            var world = new WorldSession(_ => map, new[] { 3, 126 }, aiPackets: packets);
            var fight = world.BeginCombat(new CombatEncounter(world.Location, new[] { "map3:near-ant", "map3:citizen", "map3:child" }, "map3:near-ant"),
                WorldCombatTests.Spear(), new CombatTests.Scripted());
            Assert(fight.Get("map3:near-ant").Ai == packets[7] && fight.Get("map3:citizen").Ai == packets[24] && fight.Get("map3:child").Ai == packets[0],
                "Script packet, then the map record's, then the PRO's.");
        });
    }
}
