using System.Buffers.Binary;
using System.Text;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>
/// PRL-02 what follows a theft: the critter_p_proc rules read from bytecode, a caught dude attacked on sight, a passive
/// critter that fights only once hit (damage_p_proc → GVAR 7, destroy_p_proc → karma), planting into the target, and
/// argarden's Make_Geckos with its counters and save.
/// </summary>
internal static class ArroyoHostilityTests
{
    private const int Npc = ScriptDialogueTests.NpcSid, Team = 2;
    private static ScriptDialogueTests.Asm AttackDude(ScriptDialogueTests.Asm a) => a.Op(0x80BF).Int(0).Int(1).Int(0).Int(0).Int(30000).Int(0).Int(0).Op(0x80D0);
    // acwarior's shape: caught (LVAR 5 == 2) and seen → LVAR 5 = 1, attack; GVAR 7 == 1 → attack. pickup_p_proc: LVAR 5 = 2.
    private static IntProgram Program(int caughtValue = 2)
    {
        var a = new ScriptDialogueTests.Asm();
        a.Proc("critter_p_proc").Ref("enemy").Int(5).Op(0x80C1).Int(caughtValue).Op(0x8033).Op(0x80BC).Op(0x80BF).Op(0x80DC).Op(0x803E).Op(0x802F)
            .Int(5).Int(1).Op(0x80C2);
        AttackDude(a).Mark("enemy").Ref("done").Int(7).Op(0x80C5).Int(1).Op(0x8033).Op(0x802F);
        AttackDude(a).Mark("done").End();
        // TRAIT_OBJECT 6 = OBJECT_TEAM_NUM, 5 = OBJECT_AI_PACKET (CE critterSetTrait), in the scripts' order.
        a.Proc("map_enter_p_proc").Int(0).Int(25).Op(0x8013).Op(0x80BC).Int(1).Int(6).Int(Team).Op(0x8102).Op(0x801A)
            .Op(0x80BC).Int(1).Int(5).Int(1).Op(0x8102).Op(0x801A).End();
        a.Proc("pickup_p_proc").Int(5).Int(2).Op(0x80C2).End();
        a.Proc("damage_p_proc").Int(6).Int(1).Op(0x80C2).Int(7).Int(1).Op(0x80C6).End();
        a.Proc("destroy_p_proc").Int(0).Int(0).Op(0x80C5).Int(15).Op(0x803A).Op(0x80C6).End();
        return a.Build(0);
    }
    private static Prototype Critter(int bodyType)
    {
        var ant = CombatTests.AntPrototype(pid: 0x01000003);
        byte[] bytes = (byte[])ant.RawBytes.Clone(); BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(400, 4), bodyType);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(48 + 4 * 12, 4), 150); // STAT_CARRY_WEIGHT (the ant has none)
        return PrototypeCatalog.Read(new GameResource(ant.Resource.Path, "synthetic", bytes), 0x01000003);
    }
    private static (WorldSession World, Func<int, MapDocument> Load, ScriptDialogueProfile Profile, Queue<int> Dice) Make(int bodyType = 0)
    {
        var program = Program();
        var village = ScriptDialogueTests.Village(program);
        village = village with { Prototypes = village.Prototypes.Append(Critter(bodyType)).ToArray() };
        string Skill(int id) => id switch { 570 => "Caught: %s.", 571 => "Stolen: %s.", 572 => "Caught planting: %s.", 573 => "Planted: %s.", _ => $"[{id}]" };
        var profile = new ScriptDialogueProfile(new Dictionary<string, IntProgram>(), new Dictionary<int, int>(), _ => null, _ => null, _ => "Spear", _ => 8, Skill)
            .WithSkillPrograms(new Dictionary<string, IntProgram> { [ScriptDialogueTests.Path] = program }, Skill, id => id switch { 26 => "No room.", 29 => "You gain %d XP.", _ => "?" });
        MapDocument Load(int id) => id == 4 ? village : WorldTests.Map(id, 4);
        var dice = new Queue<int>();
        var world = new WorldSession(Load, new[] { 3, 4 }, 4, scriptProfile: () => profile) { ScriptRandom = (min, max) => dice.Count > 0 ? dice.Dequeue() : max };
        world.Current.Travel.Arrive(new(4, 0, FalloutGrid.Neighbor(20700, 0)!.Value, 0));
        return (world, Load, profile, dice);
    }
    private static int Local(WorldSession world, int index) => world.ScriptVariable(IntVariableScope.ScriptLocal, index, 4, Npc);

    public static void Run(Action<string, Action> check)
    {
        check("PRL-02 critter_p_proc rules come from bytecode: acwarior's caught-and-seen attack with its map_enter team; a changed operand is no rule", () =>
        {
            var rule = ArroyoHostilityProfile.Verify(Program());
            Assert(rule is { AttacksWhenCaught: true, FleesWhenWronged: false, SkipMap: null, Packet: 1, Team: Team });
            Assert(ArroyoHostilityProfile.Verify(Program(caughtValue: 3)) == null);
        });
        check("PRL-02 a dude caught stealing is attacked on sight (pickup_p_proc LVAR 5 = 2, then set to 1 as the fight opens)", () =>
        {
            var (world, _, _, dice) = Make();
            Assert(world.FindEncounter(world.Location) == null);
            world.BeginSteal("map4:npc", false);
            foreach (int v in new[] { 1, 100, 1, 100 }) dice.Enqueue(v); // steal success, catch success → caught
            Assert(world.StealItem(world.StealItems!.Single().Key).Status == StealMoveStatus.Caught && world.EndSteal().Caught && Local(world, 5) == 2);
            var encounter = world.FindEncounter(world.Location);
            Assert(encounter != null && encounter.FoeKeys.Contains("map4:npc") && encounter.PassiveKeys?.Contains("map4:npc") != true);
            var fight = world.BeginCombat(encounter!, world.PlayerWeapon(), new SeededCombatRandom(3));
            Assert(Local(world, 5) == 1 && fight.Combatants.Single(c => !c.IsPlayer).Team == Team);
        });
        check("PRL-02 a passive critter neither wakes nor acts until hit; the blow runs damage_p_proc (GVAR 7) and its death destroy_p_proc; a save keeps the corpse", () =>
        {
            var (world, load, profile, _) = Make();
            var manual = world.FindManualEncounter(world.Location);
            Assert(manual != null && manual.PassiveKeys!.Contains("map4:npc"));
            var fight = world.BeginCombat(manual!, world.PlayerWeapon(), new SeededCombatRandom(5));
            Assert(fight.Combatants.Single(c => !c.IsPlayer).Passive);
            // Out of the combatant list (CE _combat_should_end would end a fight with nobody else in it), it is struck at once.
            Assert(!fight.Turn.Over && fight.Active?.IsPlayer == true && !fight.Combatants.Single(c => !c.IsPlayer).ParticipatingInCombat
                && world.ScriptVariable(IntVariableScope.GameGlobal, 7) == 0);
            fight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
            for (int guard = 0; guard < 200 && !fight.Turn.Over; guard++)
            {
                if (fight.Active?.IsPlayer != true) { CombatAi.TakeTurn(fight); continue; }
                if (fight.Execute(CombatActionProposal.Attack("player", "map4:npc")).Status != CombatActionStatus.Ready) fight.Execute(CombatActionProposal.EndTurn("player"));
            }
            Assert(fight.Turn.Over && world.ScriptVariable(IntVariableScope.GameGlobal, 7) == 1 && Local(world, 6) == 1);
            Assert(world.CommitCombat(fight) == CombatCommitStatus.Ready && world.IsDefeated(4, "map4:npc") && world.ScriptVariable(IntVariableScope.GameGlobal, 0) == -15);
            var restored = WorldSession.Restore(load, new[] { 3, 4 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4, scriptProfile: () => profile);
            Assert(restored.IsDefeated(4, "map4:npc") && CheckpointFile.Encode(restored.Capture("catalog")).SequenceEqual(CheckpointFile.Encode(world.Capture("catalog"))));
        });
        check("PRL-02 planting (CE isPlanting): a non-biped has no room (inventry.msg 26), a biped takes the item back, a caught plant runs pickup_p_proc", () =>
        {
            var (quad, _, _, qdice) = Make(bodyType: 1);
            quad.BeginSteal("map4:npc", false);
            foreach (int v in new[] { 1, 1 }) qdice.Enqueue(v); // critical steal: the catch is never rolled
            var taken = quad.StealItem(quad.StealItems!.Single().Key);
            if (taken.Status != StealMoveStatus.Stolen || quad.PlantItems!.Single().Item.Source.Header.Pid != ScriptDialogueTests.GivenPid)
                throw new Exception($"steal {taken.Status} {taken.Message}; plantable {string.Join(",", quad.PlantItems!.Select(p => p.Name + p.Quantity))}");
            foreach (int v in new[] { 1, 1 }) qdice.Enqueue(v);
            var refused = quad.PlantItem(quad.PlantItems!.Single().Item);
            Assert(refused.Status == StealMoveStatus.NoRoom && refused.Message == "No room." && quad.Carried.Single().Quantity == 1);

            var (world, _, _, dice) = Make();
            world.BeginSteal("map4:npc", false);
            foreach (int v in new[] { 1, 1 }) dice.Enqueue(v);
            world.StealItem(world.StealItems!.Single().Key);
            foreach (int v in new[] { 1, 1 }) dice.Enqueue(v);
            var plant = world.PlantItem(world.PlantItems!.Single().Item);
            Assert(plant.Status == StealMoveStatus.Planted && plant.Message == "Planted: Spear." && world.Carried.Length == 0 && world.StealItems!.Single().Quantity == 1);
            var end = world.EndSteal();
            Assert(end.Experience == 30 && !end.Caught);

            var (caught, _, _, cdice) = Make();
            caught.BeginSteal("map4:npc", false);
            foreach (int v in new[] { 1, 1 }) cdice.Enqueue(v);
            caught.StealItem(caught.StealItems!.Single().Key);
            foreach (int v in new[] { 100, 100, 1, 100 }) cdice.Enqueue(v); // the plant roll fails, the catch succeeds
            var spotted = caught.PlantItem(caught.PlantItems!.Single().Item);
            Assert(spotted.Status == StealMoveStatus.Caught && spotted.Message == "Caught planting: Spear." && caught.Carried.Single().Quantity == 1);
            Assert(caught.EndSteal() is { Caught: true, Experience: 0 } && Local(caught, 5) == 2);
        });
        check("PRL-02 argarden Make_Geckos (before the herbs): 4-7 Little and 1 Tough Lil Gecko, a blocked hex moves 6 away, a death lowers its counter; a save keeps them", () =>
        {
            var garden = ArgardenHerbTests.Garden();
            var herbProfile = new ScriptDialogueProfile(new Dictionary<string, IntProgram>(), new Dictionary<int, int>(), _ => null, _ => null, _ => "Herb", _ => 4)
                { ArgardenVerified = true, GeckosVerified = true };
            var protos = new[] { CombatTests.AntPrototype(pid: ArroyoGeckoProfile.LittlePid), CombatTests.AntPrototype(pid: ArroyoGeckoProfile.ToughPid) };
            MapDocument Load(int id) => id == 35 ? garden : WorldTests.Map(id, 35);
            Prototype Runtime(int pid) => protos.FirstOrDefault(p => p.Pid == pid) ?? throw new KeyNotFoundException();
            var dice = new Queue<int>();
            var world = new WorldSession(Load, new[] { 3, 4, 35 }, 4, runtimePrototype: Runtime, scriptProfile: () => herbProfile) { ScriptRandom = (min, max) => dice.Dequeue() };
            // Little: count 4, each at (cycle, dir 0, dist 0); the 4th cycle repeats 18682 (taken). Tough: random(1,1), dist 1. Then the herbs.
            foreach (int v in new[] { 4, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 1, 2, 0, 0, 0, 0, 2, 0, 1, 0, 0 }) dice.Enqueue(v);
            world.Current.Travel.Arrive(new(4, 0, 20100, 0));
            Assert(world.UseExit(false).Status == ExitStatus.Ready && world.CurrentMap == 35 && dice.Count == 0);
            var geckos = world.SpawnedCritters.ToArray();
            Assert(geckos.Length == 5 && geckos.Count(g => g.Pid == ArroyoGeckoProfile.LittlePid) == 4 && geckos[0].Tile == 18682 && geckos[3].Tile != 18682
                && world.ScriptVariable(IntVariableScope.Map, ArroyoGeckoProfile.LittleCounter, 35) == 4 && world.ScriptVariable(IntVariableScope.Map, ArroyoGeckoProfile.ToughCounter, 35) == 1
                && geckos.All(g => world.Current.Map.AllObjects.Any(o => o.Key == g.Key && o.Header.Tile == g.Tile)));
            // The Tough Lil Gecko is hostile, the Little ones are not: only it falls to the debug kill.
            Assert(world.DebugKillHostilesOnMap().SequenceEqual(new[] { geckos[4].Key }) && world.ScriptVariable(IntVariableScope.Map, ArroyoGeckoProfile.ToughCounter, 35) == 0);
            var restored = WorldSession.Restore(Load, new[] { 3, 4, 35 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4,
                runtimePrototype: Runtime, scriptProfile: () => herbProfile);
            Assert(restored.SpawnedCritters.Count == 5 && restored.IsDefeated(35, geckos[4].Key)
                && CheckpointFile.Encode(restored.Capture("catalog")).SequenceEqual(CheckpointFile.Encode(world.Capture("catalog"))));
            // Without the verified gecko profile the save is refused (its critters could not be rebuilt).
            var plain = new ScriptDialogueProfile(new Dictionary<string, IntProgram>(), new Dictionary<int, int>(), _ => null, _ => null, _ => "Herb", _ => 4) { ArgardenVerified = true };
            try { WorldSession.Restore(Load, new[] { 3, 4, 35 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4, runtimePrototype: Runtime, scriptProfile: () => plain); throw new Exception("Accepted."); }
            catch (InvalidDataException) { }
        });
        check("PRL-02 argarden Kill_Brat (GVAR 191 == 3, MVAR 6 == 0): a boy with a spear, a Tough Lil Gecko facing him and, with MVAR 7 still 0, a dog are created dead (no XP); the spear is looted; a save keeps the scene", () =>
        {
            var (world, load, runtime, profile) = BratGarden(new Dictionary<int, int> { [ArroyoBratProfile.DogGlobal] = ArroyoBratProfile.Refused });
            Assert(world.UseExit(false).Status == ExitStatus.Ready && world.CurrentMap == 35);
            var all = world.SpawnedCritters.ToArray();
            var scene = all.Where(c => c.Unscripted).ToArray();
            Assert(all.Length == 8 && scene.Select(c => c.Pid).SequenceEqual(ArroyoBratProfile.CreatedPids) && scene.All(c => world.Defeated.Any(d => d.Key == c.Key && d.ByScript))
                && world.CombatExperience == 0 && world.ScriptVariable(IntVariableScope.Map, ArroyoBratProfile.SceneVariable, 35) == 1
                && world.ScriptVariable(IntVariableScope.Map, ArroyoBratProfile.DogDeadVariable, 35) == 0
                && world.ScriptVariable(IntVariableScope.Map, ArroyoGeckoProfile.ToughCounter, 35) == 1);
            var (boy, gecko) = (scene[0], scene[1]);
            Assert(boy.Items!.SequenceEqual(new[] { ArroyoBratProfile.SpearPid }) && gecko.Rotation == OriginalStraightPath.RotationTo(gecko.Tile, boy.Tile));
            // The scene's gecko is not hostile (no script) and Make_Geckos' counters ignore it.
            Assert(world.DebugKillHostilesOnMap().All(k => !scene.Any(c => c.Key == k)));
            var nav = world.Current.Doors.Navigation(0);
            int stand = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(boy.Tile, d)).OfType<int>().First(nav.Walkable);
            world.Current.Travel.Arrive(new(35, 0, stand, 0));
            var spear = world.Current.Items.Contents(boy.Key).Single();
            Assert(spear.Source.Header.Pid == ArroyoBratProfile.SpearPid && world.TakeItem(boy.Key, spear.Source.Key, 1, false) == ItemTakeStatus.Ready
                && world.Carried.Any(c => c.Source.Key == spear.Source.Key));
            var restored = WorldSession.Restore(load, new[] { 3, 4, 35 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4,
                runtimePrototype: runtime, scriptProfile: () => profile);
            Assert(restored.SpawnedCritters.Count == 8 && restored.Carried.Any(c => c.Source.Key == spear.Source.Key)
                && CheckpointFile.Encode(restored.Capture("catalog")).SequenceEqual(CheckpointFile.Encode(world.Capture("catalog"))));
            // Without the verified Kill_Brat profile the scene's critters cannot be rebuilt.
            var plain = new ScriptDialogueProfile(new Dictionary<string, IntProgram>(), profile.GlobalDefaults, _ => null, _ => null, _ => "Herb", _ => 4)
                { ArgardenVerified = true, GeckosVerified = true };
            try { WorldSession.Restore(load, new[] { 3, 4, 35 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4, runtimePrototype: runtime, scriptProfile: () => plain); throw new Exception("Accepted."); }
            catch (InvalidDataException) { }
        });
        check("PRL-02 Kill_Brat waits for Nagor's refusal (GVAR 191 == 3); acgecko destroy_p_proc puts a pelt (PID 276) in the corpse only with Gecko Skinning (perk 73)", () =>
        {
            var (quest, _, _, _) = BratGarden(new Dictionary<int, int> { [ArroyoBratProfile.DogGlobal] = 1 });
            Assert(quest.UseExit(false).Status == ExitStatus.Ready && quest.SpawnedCritters.All(c => !c.Unscripted)
                && quest.ScriptVariable(IntVariableScope.Map, ArroyoBratProfile.SceneVariable, 35) == 0);
            string tough = quest.SpawnedCritters.Single(c => c.Pid == ArroyoGeckoProfile.ToughPid).Key;
            Assert(quest.DebugKillHostilesOnMap().SequenceEqual(new[] { tough }) && quest.SpawnedCritters.Single(c => c.Key == tough).Items == null);

            var (skinner, _, _, _) = BratGarden(new Dictionary<int, int> { [ArroyoBratProfile.DogGlobal] = 1 });
            // No quest grants Gecko Skinning before Klamath: the perk is set directly to reach the script's branch.
            typeof(WorldSession).GetField("_perks", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .SetValue(skinner, new PerkRanks(new[] { new ChosenPerk(Perk.GeckoSkinning, 2) }));
            Assert(skinner.UseExit(false).Status == ExitStatus.Ready);
            string skinned = skinner.SpawnedCritters.Single(c => c.Pid == ArroyoGeckoProfile.ToughPid).Key;
            Assert(skinner.DebugKillHostilesOnMap().SequenceEqual(new[] { skinned })
                && skinner.SpawnedCritters.Single(c => c.Key == skinned).Items!.SequenceEqual(new[] { ArroyoGeckoProfile.PeltPid })
                && skinner.Current.Items.IsBody(skinned) && skinner.Current.Items.Contents(skinned).Single().Source.Header.Pid == ArroyoGeckoProfile.PeltPid);
        });
        check("PRL-04 Arroyo Geckos patrol via acgecko timed_event, use Team 49 / AI Packet 39 (Wimpy Gecko), resolve magko2/FO4 SFX, and passive bystanders stay out of ParticipatingInCombat", () =>
        {
            Assert(ArroyoGeckoProfile.Team == 49 && ArroyoGeckoProfile.Packet == 39);
            Assert(CombatSfxResolver.CritterPrefix(ArroyoGeckoProfile.LittlePid) == "magko2"
                && CombatSfxResolver.CritterPrefix(ArroyoGeckoProfile.ToughPid) == "magko2"
                && CombatSfxResolver.CritterPrefix(WorldSession.GoldenGeckoPid) == "magcko");
            Assert(Fo4CombatSounds.Category(CombatSoundCue.CreatureAttack, critterPid: ArroyoGeckoProfile.LittlePid) == "gecko_attack"
                && Fo4CombatSounds.Category(CombatSoundCue.CreatureHurt, critterPid: ArroyoGeckoProfile.ToughPid) == "gecko_hurt"
                && Fo4CombatSounds.Category(CombatSoundCue.CreatureDeath, critterPid: ArroyoGeckoProfile.ToughPid) == "gecko_death");

            var (world, _, _, _) = BratGarden(new Dictionary<int, int> { [ArroyoBratProfile.DogGlobal] = 1 });
            Assert(world.UseExit(false).Status == ExitStatus.Ready);
            var spawned = world.SpawnedCritters.Where(c => !c.Unscripted).ToArray();
            Assert(spawned.Length >= 5);
            // Advance 12 seconds of game time (120 ticks) with seeded random -> geckos schedule 5s timers and patrol 3-6 hexes.
            var rng = new SeededCombatRandom(42);
            var wandered = new HashSet<string>(StringComparer.Ordinal);
            for (int step = 0; step < 30; step++)
            {
                var adv = world.AdvanceTime(10, rng);
                foreach (string k in adv.Wandered) wandered.Add(k);
            }
            Assert(wandered.Count > 0 && world.TakeCritterRuns().Length > 0);
            Assert(wandered.Any(k => world.Survivors.Any(s => s.Key == k)));

            // Passive bystanders (e.g. Arroyo villagers) are NOT ParticipatingInCombat while unengaged; active fighters are.
            var (village, _, _, _) = Make();
            var manual = village.FindManualEncounter(village.Location)!;
            var fight = village.BeginCombat(manual, village.PlayerWeapon(), new SeededCombatRandom(7));
            Assert(fight.Get("player").ParticipatingInCombat && !fight.Combatants.Single(c => !c.IsPlayer).ParticipatingInCombat);
        });
        check("Combat turn cycles: Round 1 initiator flips cleanly to Sequence order in Rounds 2..4 with zero skipped enemies", () =>
        {
            var nav = new HexNavigation(Array.Empty<MapObject>(), 0);
            var playerStats = DerivedCombatStats.ForCharacter(new Special(5, 6, 5, 5, 5, 6, 5)); // SEQ 12
            var slowStats = DerivedCombatStats.ForCharacter(new Special(4, 2, 4, 1, 1, 5, 3));   // SEQ 4
            var ai = new AiPacket("Test", 7, 15, 0, 0, 45, 0, 10, 1000, 0, -1, -1, -1, -1, -1, -1, -1);
            var player = new CombatantState("player", "Dude", null, 0, true, 20100, 0, playerStats, CombatWeapon.Unarmed(), playerStats.MaxHitPoints);
            var foeA = new CombatantState("foeA", "Gecko A", ArroyoGeckoProfile.ToughPid, 49, false, OriginalPathfinder.TileInDirection(20100, 0, 1), 0, slowStats, CombatWeapon.Unarmed(), slowStats.MaxHitPoints) { Ai = ai };
            var foeB = new CombatantState("foeB", "Gecko B", ArroyoGeckoProfile.LittlePid, 49, false, OriginalPathfinder.TileInDirection(20100, 3, 1), 0, slowStats, CombatWeapon.Unarmed(), slowStats.MaxHitPoints) { Ai = ai };
            var session = new CombatSession(new[] { player, foeA, foeB }, nav, new SeededCombatRandom(11), initiatorId: "foeA");

            // Round 1: foeA (initiator) -> player (SEQ 12) -> foeB (SEQ 4)
            Assert(session.Turn.Round == 1 && session.Active?.Id == "foeA");
            session.Execute(CombatActionProposal.EndTurn("foeA"));
            Assert(session.Turn.Round == 1 && session.Active?.Id == "player");
            session.Execute(CombatActionProposal.EndTurn("player"));
            Assert(session.Turn.Round == 1 && session.Active?.Id == "foeB");
            session.Execute(CombatActionProposal.EndTurn("foeB"));

            // Rounds 2..4: strictly [player, foeA, foeB] every single round (no skips, no double turns inside a round)
            for (int r = 2; r <= 4; r++)
            {
                Assert(session.Turn.Round == r && session.Active?.Id == "player");
                session.Execute(CombatActionProposal.EndTurn("player"));
                Assert(session.Turn.Round == r && session.Active?.Id == "foeA");
                session.Execute(CombatActionProposal.EndTurn("foeA"));
                Assert(session.Turn.Round == r && session.Active?.Id == "foeB");
                session.Execute(CombatActionProposal.EndTurn("foeB"));
            }

            // 1v1 initiator flip: Round 1 = [foe, player] -> Round 2 = [player, foe] -> Round 3 = [player, foe]
            var p1 = new CombatantState("player", "Dude", null, 0, true, 20100, 0, playerStats, CombatWeapon.Unarmed(), playerStats.MaxHitPoints);
            var f1 = new CombatantState("foe", "Gecko", ArroyoGeckoProfile.ToughPid, 49, false, OriginalPathfinder.TileInDirection(20100, 0, 1), 0, slowStats, CombatWeapon.Unarmed(), slowStats.MaxHitPoints) { Ai = ai };
            var duel = new CombatSession(new[] { p1, f1 }, nav, new SeededCombatRandom(13), initiatorId: "foe");
            Assert(duel.Turn.Round == 1 && duel.Active?.Id == "foe");
            duel.Execute(CombatActionProposal.EndTurn("foe"));
            Assert(duel.Turn.Round == 1 && duel.Active?.Id == "player");
            duel.Execute(CombatActionProposal.EndTurn("player"));
            Assert(duel.Turn.Round == 2 && duel.Active?.Id == "player"); // FO2 CE: Sequence flip at start of Round 2
            duel.Execute(CombatActionProposal.EndTurn("player"));
            Assert(duel.Turn.Round == 2 && duel.Active?.Id == "foe");
            duel.Execute(CombatActionProposal.EndTurn("foe"));
            Assert(duel.Turn.Round == 3 && duel.Active?.Id == "player");
        });
    }
    // The argarden fixture with every critter and item PRO the scene creates; Kill_Brat's profile marked verified.
    private static (WorldSession World, Func<int, MapDocument> Load, Func<int, Prototype> Runtime, ScriptDialogueProfile Profile) BratGarden(Dictionary<int, int> globals)
    {
        var garden = ArgardenHerbTests.Garden();
        var profile = new ScriptDialogueProfile(new Dictionary<string, IntProgram>(), globals, _ => null, _ => null, _ => "Herb", _ => 4)
            { ArgardenVerified = true, GeckosVerified = true, BratVerified = true };
        var protos = new[] { CombatTests.AntPrototype(pid: ArroyoGeckoProfile.LittlePid), CombatTests.AntPrototype(pid: ArroyoGeckoProfile.ToughPid),
            CombatTests.AntPrototype(pid: ArroyoBratProfile.VillagerPid), CombatTests.AntPrototype(pid: ArroyoBratProfile.DogPid), CombatTests.Spear(),
            CombatTests.Item(ArroyoGeckoProfile.PeltPid, 3, 122, 0, put => { put(44, 1); }) };
        MapDocument Load(int id) => id == 35 ? garden : WorldTests.Map(id, 35);
        Prototype Runtime(int pid) => protos.FirstOrDefault(p => p.Pid == pid) ?? throw new KeyNotFoundException();
        var world = new WorldSession(Load, new[] { 3, 4, 35 }, 4, runtimePrototype: Runtime, scriptProfile: () => profile) { ScriptRandom = (min, max) => min };
        world.Current.Travel.Arrive(new(4, 0, 20100, 0));
        return (world, Load, Runtime, profile);
    }
    private static void Assert(bool condition) { if (!condition) throw new Exception("Arroyo hostility assertion failed."); }
}
