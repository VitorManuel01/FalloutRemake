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
        a.Proc("map_enter_p_proc").Int(0).Int(25).Op(0x8013).Op(0x80BC).Int(1).Int(6).Int(1).Op(0x8102).Op(0x801A)
            .Op(0x80BC).Int(1).Int(5).Int(Team).Op(0x8102).Op(0x801A).End();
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
            for (int i = 0; i < 3; i++) fight.Execute(CombatActionProposal.EndTurn("player"));
            Assert(!fight.Turn.Over && !fight.Log.OfType<AttackResolved>().Any(a => a.AttackerId != "player") && world.ScriptVariable(IntVariableScope.GameGlobal, 7) == 0);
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
    }
    private static void Assert(bool condition) { if (!condition) throw new Exception("Arroyo hostility assertion failed."); }
}
