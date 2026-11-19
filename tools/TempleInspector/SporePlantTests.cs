using System.Buffers.Binary;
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
    }
    private static void Rejects(Action action)
    {
        try { action(); } catch (InvalidDataException) { return; }
        throw new Exception("Spore Plant fixture accepted an invalid state.");
    }
    private static void Assert(bool condition) { if (!condition) throw new Exception("Spore Plant assertion failed."); }
}
