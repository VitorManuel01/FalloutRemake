using System.Buffers.Binary;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>PRL-02 Spore Plants: Long Limbs reach, a creature that cannot walk, and acsporpl's destroy_p_proc counter.</summary>
internal static class SporePlantTests
{
    private const int PlantSidA = 0x04000071, PlantSidB = 0x04000072;
    private static Prototype PlantPrototype()
    {
        var ant = CombatTests.AntPrototype(experience: 85, pid: WorldSession.SporePlantPid);
        byte[] bytes = (byte[])ant.RawBytes.Clone();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(44, 4), 0x61E0); // the shipped flags: Long Limbs, no knockback, no limbs...
        return PrototypeCatalog.Read(new GameResource(ant.Resource.Path, "synthetic", bytes), WorldSession.SporePlantPid);
    }
    private static MapDocument Village(bool scripted)
    {
        var map = WorldTests.Map(4, 3);
        var a = CombatTests.Critter(20500, WorldSession.SporePlantPid, 6, 7, "map4:plant-a");
        var b = CombatTests.Critter(30500, WorldSession.SporePlantPid, 6, 7, "map4:plant-b");
        a = a with { Header = a.Header with { Sid = PlantSidA } }; b = b with { Header = b.Header with { Sid = PlantSidB } };
        var identity = new ResourceIdentity(ArroyoSporePlantProfile.Program, "synthetic", ArroyoSporePlantProfile.Size, scripted ? ArroyoSporePlantProfile.Hash : "other");
        return map with
        {
            ObjectLayers = new[] { new ObjectLayer(0, 0, 4, map.ObjectLayers[0].Objects.Append(a).Append(b).ToArray()) },
            Prototypes = new[] { PlantPrototype() },
            Prefix = map.Prefix with { GlobalVariables = new int[5] }, // arvillag's five map variables
            ScriptBindings = new[] { new ScriptBinding(PlantSidA, 300, identity), new ScriptBinding(PlantSidB, 300, identity) },
        };
    }
    private static ScriptDialogueProfile Profile(bool verified) => new(new Dictionary<string, IntProgram>(), new Dictionary<int, int>(),
        _ => null, _ => null, _ => "Spore Plant", _ => 4) { SporePlantsVerified = verified };

    public static void Run(Action<string, Action> check)
    {
        check("PRL-02 a bare-handed critter with CRITTER_LONG_LIMBS reaches 2 hexes; the temple creatures keep reach 1", () =>
        {
            var plant = CombatantState.FromMapCritter(CombatTests.Critter(20500, WorldSession.SporePlantPid, 6, 7, "p"), CritterPrototypeData.Read(PlantPrototype()), "plant");
            var ant = CombatantState.FromMapCritter(CombatTests.Critter(20500, 0x0100017E, 6, 7, "a"), CritterPrototypeData.Read(CombatTests.AntPrototype()), "ant");
            Assert(plant.Weapon.Range == 2 && ant.Weapon.Range == 1);
        });
        check("PRL-02 a Spore Plant notices the player only within its reach, never walks, and strikes from 2 hexes", () =>
        {
            var village = Village(true); var profile = Profile(true);
            MapDocument Load(int id) => id == 4 ? village : WorldTests.Map(id, 4);
            var world = new WorldSession(Load, new[] { 3, 4 }, 4, scriptProfile: () => profile);
            int three = 20500 + 600, two = 20500 + 400;
            world.Current.Travel.Arrive(new(4, 0, three, 0));
            Assert(FalloutRemake.Geometry.FalloutGrid.Distance(three, 20500) == 3 && world.FindEncounter(world.Location) == null);
            world.Current.Travel.Arrive(new(4, 0, two, 0));
            Assert(FalloutRemake.Geometry.FalloutGrid.Distance(two, 20500) == 2);
            var encounter = world.FindEncounter(world.Location);
            Assert(encounter != null && encounter.FoeKeys.SequenceEqual(new[] { "map4:plant-a" }));
            var fight = world.BeginCombat(encounter!, CombatWeapon.Unarmed(), new SeededCombatRandom(3));
            var plant = fight.Get("map4:plant-a");
            Assert(plant.Immobile && plant.Weapon.Range == 2 && fight.Movement.Path(plant, two - 200) == null);
            for (int guard = 0; guard < 20 && fight.Active?.Id != plant.Id && !fight.Turn.Over; guard++) fight.Execute(CombatActionProposal.EndTurn(fight.Active!.Id));
            Assert(fight.Active?.Id == plant.Id && fight.Execute(CombatActionProposal.Move(plant.Id, 20501)).Status == CombatActionStatus.Unreachable);
            int before = fight.Log.Count;
            CombatAi.TakeTurn(fight);
            Assert(plant.Hex == 20500 && fight.Log.Skip(before).OfType<AttackResolved>().Any(a => a.AttackerId == plant.Id && a.TargetId == "player"));
            world.AbandonCombat();
        });
        check("PRL-02 acsporpl destroy_p_proc counts each plant; the second pays 100 XP and GVAR 9 = 7; a save keeps the counter with the deaths", () =>
        {
            var village = Village(true); var profile = Profile(true);
            MapDocument Load(int id) => id == 4 ? village : WorldTests.Map(id, 4);
            var world = new WorldSession(Load, new[] { 3, 4 }, 4, scriptProfile: () => profile);
            var killed = world.DebugKillHostilesOnMap();
            Assert(killed.Length == 2 && world.ScriptVariable(IntVariableScope.Map, 1, 4) == 2 && world.ScriptVariable(IntVariableScope.GameGlobal, 9) == 7
                && world.ScriptExperience == 100 && world.Experience == 2 * 85 + 100 && world.TakeDeathLines().Length == 2 && world.TakeDeathLines().Length == 0);
            var saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            var restored = WorldSession.Restore(Load, new[] { 3, 4 }, saved, "catalog", 4, scriptProfile: () => profile);
            Assert(restored.Experience == world.Experience && restored.ScriptVariable(IntVariableScope.Map, 1, 4) == 2);
            var tampered = saved with { Script = saved.Script! with { MapVariables = new[] { new SavedScriptMapVar(4, 1, 1) } } };
            Rejects(() => WorldSession.Restore(Load, new[] { 3, 4 }, tampered, "catalog", 4, scriptProfile: () => profile));
            // Unverified scripts: the plants still die and pay their PRO XP, but destroy_p_proc does not run.
            var plain = new WorldSession(id => id == 4 ? Village(false) : WorldTests.Map(id, 4), new[] { 3, 4 }, 4, scriptProfile: () => Profile(true));
            plain.DebugKillHostilesOnMap();
            Assert(plain.Experience == 2 * 85 && plain.ScriptVariable(IntVariableScope.GameGlobal, 9) == 0 && plain.TakeDeathLines().Length == 0);
        });
        check("PRL-02 Spore Plants never wander out of combat and are immune to knockback (CRITTER_NO_KNOCKBACK 0x4000)", () =>
        {
            var village = Village(true);
            var world = new WorldSession(id => id == 4 ? village : WorldTests.Map(id, 4), new[] { 3, 4 }, 4, scriptProfile: () => Profile(true));
            var rng = new SeededCombatRandom(7);
            for (int step = 0; step < 30; step++)
            {
                string[] moved = world.AdvanceTime(200, rng).Wandered;
                Assert(!moved.Contains("map4:plant-a") && !moved.Contains("map4:plant-b"));
            }
            var plant = CombatantState.FromMapCritter(CombatTests.Critter(20500, WorldSession.SporePlantPid, 6, 7, "p"), CritterPrototypeData.Read(PlantPrototype()), "plant");
            Assert(plant.NoKnockback);
        });
        check("CE unarmed kick knockback pushes mobile foes 1-2 hexes along attack vector, stops at obstacles, and respects Prone/NoKnockback", () =>
        {
            var nav = new HexNavigation(Array.Empty<MapObject>(), 0);
            int playerHex = 20500;
            int targetHex = FalloutRemake.Geometry.FalloutGrid.Neighbor(playerHex, 2)!.Value;
            int expected1 = FalloutRemake.Geometry.FalloutGrid.Neighbor(targetHex, 2)!.Value;
            int expected2 = FalloutRemake.Geometry.FalloutGrid.Neighbor(expected1, 2)!.Value;
            var stats = DerivedCombatStats.ForCharacter(new Special(10, 5, 5, 5, 5, 8, 5));
            var strongKick = CombatWeapon.Unarmed(DamageType.Normal) with { Name = "Roundhouse Kick", Kick = true, BonusDamage = 18 };
            var player = new CombatantState("player", "Chosen One", null, 0, true, playerHex, 0, stats, strongKick, stats.MaxHitPoints);
            var foeStats = DerivedCombatStats.ForCharacter(new Special(5, 5, 10, 5, 5, 5, 5));
            var foe = new CombatantState("foe", "Raider", 0x01000112, 1, false, targetHex, 0, foeStats, CombatWeapon.Unarmed(), foeStats.MaxHitPoints);
            // Day 0 (CriticalsAllowed == false): rolls are hit=1 (hit), dmgRoll=25 (in 19..25) -> 25/10 = 2 hexes!
            var session = new CombatSession(new[] { player, foe }, nav, new CombatTests.Scripted(1, 25), initiatorId: "player");
            var res = session.Execute(CombatActionProposal.Attack("player", "foe"));
            var kb = res.Events.OfType<CombatantKnockedBack>().SingleOrDefault();
            Assert(kb != null && kb.FromHex == targetHex && kb.ToHex == expected2 && kb.Distance == 2 && !kb.StaysProne && foe.Hex == expected2);

            // Immobile / NoKnockback target stays rooted on its hex even after heavy kick damage.
            var rooted = new CombatantState("plant", "Spore Plant", WorldSession.SporePlantPid, 1, false, targetHex, 0, foeStats, CombatWeapon.Unarmed(), foeStats.MaxHitPoints) { Immobile = true, NoKnockback = true };
            var player2 = new CombatantState("player", "Chosen One", null, 0, true, playerHex, 0, stats, strongKick, stats.MaxHitPoints);
            var session2 = new CombatSession(new[] { player2, rooted }, nav, new CombatTests.Scripted(1, 25), initiatorId: "player");
            var res2 = session2.Execute(CombatActionProposal.Attack("player", "plant"));
            Assert(!res2.Events.OfType<CombatantKnockedBack>().Any() && rooted.Hex == targetHex);
        });
        check("FO2/RPU walk-less critters (Spore Plant, Turrets, Eggs) auto-set Immobile in FromMapCritter and constructor", () =>
        {
            var plant = CombatantState.FromMapCritter(CombatTests.Critter(20500, WorldSession.SporePlantPid, 6, 7, "p"), CritterPrototypeData.Read(PlantPrototype()), "plant");
            Assert(plant.Immobile && plant.NoKnockback);
            Assert(CombatantState.IsImmobileArt(0x01000041) && CombatantState.IsImmobileArt(0x0100005A) && CombatantState.IsImmobileArt(0x01000065));
            Assert(!CombatantState.IsImmobileArt(0x01000001));
            var direct = new CombatantState("plant2", "Spore Plant", WorldSession.SporePlantPid, 7, false, 20500, 0,
                DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 10);
            Assert(direct.Immobile);
        });
        check("Arroyo 2-plant garden regression: late-joining Plant B via TryJoinNearbyEncounterCritters stays Immobile, and CombatAi with packet 5 never walks or flees", () =>
        {
            // Exact [Spore Plant] packet 5 from FO2 / RPU data/ai.txt: max_dist=1, aggression=100, best_weapon=unarmed_over_thrown (6), min_hp=0, min_to_hit=0.
            var packet5 = new AiPacket("Spore Plant", 5, MaxDistance: 1, MinToHit: 0, MinHitPoints: 0, Aggression: 100, HurtTooMuch: 0,
                SecondaryFrequency: 10, CalledFrequency: 10, Chance: 0, AreaAttackMode: -1, RunAwayMode: -1, BestWeapon: 6, Distance: -1, AttackWho: -1, ChemUse: -1, Disposition: -1);
            var map = WorldTests.Map(4, 3);
            int hexA = 20500;
            int hexB = 20500 + 1000; // 5 hexes south of Plant A (both easily inside PE*2 sight, like Hakunin's garden 11497 & 12095)
            var a = CombatTests.Critter(hexA, WorldSession.SporePlantPid, 6, 7, "map4:plant-a");
            var b = CombatTests.Critter(hexB, WorldSession.SporePlantPid, 6, 7, "map4:plant-b");
            a = a with { Header = a.Header with { Sid = PlantSidA } };
            b = b with { Header = b.Header with { Sid = PlantSidB } };
            var identity = new ResourceIdentity(ArroyoSporePlantProfile.Program, "synthetic", ArroyoSporePlantProfile.Size, ArroyoSporePlantProfile.Hash);
            var garden = map with
            {
                ObjectLayers = new[] { new ObjectLayer(0, 0, 4, map.ObjectLayers[0].Objects.Append(a).Append(b).ToArray()) },
                Prototypes = new[] { PlantPrototype() },
                Prefix = map.Prefix with { GlobalVariables = new int[5] },
                ScriptBindings = new[] { new ScriptBinding(PlantSidA, 300, identity), new ScriptBinding(PlantSidB, 300, identity) },
            };
            var profile = Profile(true);
            var world = new WorldSession(id => id == 4 ? garden : WorldTests.Map(id, 4), new[] { 3, 4 }, 4,
                aiPackets: new Dictionary<int, AiPacket> { [5] = packet5 }, scriptProfile: () => profile);

            // Player enters 2 hexes from Plant A (3 hexes from Plant B): only Plant A starts combat.
            int startHex = hexA + 400; // distance 2 from hexA, distance 3 from hexB
            Assert(FalloutGrid.Distance(startHex, hexA) == 2 && FalloutGrid.Distance(startHex, hexB) == 3);
            world.Current.Travel.Arrive(new(4, 0, startHex, 0));
            var encounter = world.FindEncounter(world.Location);
            Assert(encounter != null && encounter.FoeKeys.SequenceEqual(new[] { "map4:plant-a" }));
            var fight = world.BeginCombat(encounter!, CombatWeapon.Unarmed(), new SeededCombatRandom(11));

            // Run Plant A's first turn at distance 2 (packet 5 max_dist=1 < reach 2): must strike, NOT walk, NOT disengage, and Plant B (at dist 3) must NOT join yet!
            for (int guard = 0; guard < 10 && !fight.Turn.Over && fight.Active?.Id != "player"; guard++) CombatAi.TakeTurn(fight);
            var plantA = fight.Get("map4:plant-a");
            Assert(plantA.Immobile && plantA.Hex == hexA && !plantA.Disengaging && !plantA.Fleeing);
            Assert(fight.Combatants.All(c => c.Id != "map4:plant-b"));

            // Player steps 1 hex south (distance 3 from Plant A, distance 2 from Plant B): Plant B dynamically joins via TryJoinNearbyEncounterCritters!
            int stepToB = hexA + 600;
            Assert(FalloutGrid.Distance(stepToB, hexA) == 3 && FalloutGrid.Distance(stepToB, hexB) == 2);
            var moveRes = fight.Execute(CombatActionProposal.Move("player", stepToB));
            Assert(moveRes.Status == CombatActionStatus.Ready);
            fight.Execute(CombatActionProposal.EndTurn("player"));

            var plantB = fight.Combatants.FirstOrDefault(c => c.Id == "map4:plant-b");
            Assert(plantB != null && plantB.Immobile && plantB.Hex == hexB);

            // Let both Plant A and Plant B take full AI turns across rounds: NEITHER plant may EVER move a single hex!
            for (int round = 0; round < 3 && !fight.Turn.Over; round++)
            {
                while (!fight.Turn.Over && fight.Active?.Id != "player") CombatAi.TakeTurn(fight);
                if (!fight.Turn.Over && fight.Active?.Id == "player") fight.Execute(CombatActionProposal.EndTurn("player"));
            }
            Assert(plantA.Hex == hexA && plantB!.Hex == hexB);
            Assert(!plantA.Fleeing && !plantB!.Fleeing);
            Assert(plantA.Disengaged || plantA.Disengaging); // Player moved out of Plant A's reach (dist 3 > 2), so Plant A disengages cleanly without walking!
            Assert(!fight.Log.OfType<CombatantMoved>().Any(m => m.CombatantId != "player"));
            Assert(!fight.Movement.Follows(plantB!, new[] { hexB - 200 }));
            world.AbandonCombat();
        });
    }
    private static void Rejects(Action action)
    {
        try { action(); } catch (InvalidDataException) { return; }
        throw new Exception("Spore Plant fixture accepted an invalid state.");
    }
    private static void Assert(bool condition) { if (!condition) throw new Exception("Spore Plant assertion failed."); }
}
