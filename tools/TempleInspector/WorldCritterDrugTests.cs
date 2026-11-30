using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>Map critters taking the drugs of their MAP inventory in a fight: the commit, checkpoints and the loot.</summary>
internal static class WorldCritterDrugTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    static Prototype StimpakPrototype() => CombatTests.Item(40, DrugPrototypeData.Subtype, 125, 0, put =>
    { put(57, -2); put(61, 35); put(65, -1); put(69, 10); put(73, 20); put(77, 0); put(81, 0); put(97, 0); put(113, 0); });

    static MapObject Carried(string key, int pid, int subtype) => CombatTests.Blocker(-1, 0, pid, key) is var b
        ? b with { Subtype = subtype, Header = b.Header with { Tile = -1 } } : null!;
    static Prototype RockPrototype() => CombatTests.Item(19, 3, 122, 0x15, put =>
    { put(57, 0); put(61, 1); put(65, 4); put(69, 0); put(73, 15); put(77, 1); put(85, 1); put(89, 4); put(93, 3); put(101, -1); put(113, -1); });

    // WorldCombatTests' map 3 with the near ant (6 max HP) at 2 HP, carrying two stimpaks (or two rocks).
    static MapDocument Map(bool rocks = false)
    {
        var inventory = new[] { rocks ? new InventoryEntry(0, 2, Carried("map3:ant-rocks", 19, 3)) : new InventoryEntry(0, 2, Carried("map3:ant-stims", 40, DrugPrototypeData.Subtype)) };
        var baseMap = WorldCombatTests.Map();
        var objects = baseMap.ObjectLayers[0].Objects.Select(o => o.Key == "map3:near-ant"
            ? o with { InventoryCount = 1, Inventory = inventory, State = new Dictionary<string, int>(o.State) { ["hp"] = 2 } } : o).ToArray();
        return baseMap with { ObjectLayers = new[] { baseMap.ObjectLayers[0] with { Objects = objects } },
            Prototypes = baseMap.Prototypes.Append(StimpakPrototype()).Append(RockPrototype()).ToArray() };
    }

    static readonly Dictionary<int, AiPacket> Packets = new() { [7] = new("Rat", 7, 30, 0, 0, 50, 0, 40, 1000000, 0, -1, -1, -1, -1, -1, -1, -1) };
    static WorldSession World(bool rocks = false)
    {
        var world = new WorldSession(_ => Map(rocks), new[] { 3, 126 }, aiPackets: Packets);
        world.Current.Travel.Arrive(new(3, 0, 20101, 0));
        return world;
    }
    static CombatSession Fight(WorldSession world) => world.BeginCombat(WorldCombatTests.NearAnt(world),
        CombatWeapon.Primary("Pistola", WeaponPrototypeData.Read(CombatTests.Pistol()), AmmoPrototypeData.Read(Jhp()), 12), new Low());
    static Prototype Jhp() => CombatTests.Item(29, 4, 81, 0, put => { put(57, 8); put(61, 24); put(65, 0); put(69, 25); put(73, 2); put(77, 1); });

    public static void Run(Action<string, Action> check)
    {
        check("a map critter takes the stimpaks of its MAP inventory in the fight; applied, they leave its inventory, checkpoints and its body included", () =>
        {
            var world = World();
            var fight = Fight(world);
            CombatantState ant = fight.Get("map3:near-ant");
            Assert(ant.CarriedDrugs.Single() is { ItemKey: "map3:ant-stims", Pid: 40, Quantity: 2 }, "Two stimpaks to take.");
            for (int guard = 0; guard < 80 && !fight.Turn.Over; guard++)
            {
                if (fight.Active is not { IsPlayer: true }) { CombatAi.TakeTurn(fight); continue; }
                bool dosed = fight.Log.OfType<CritterTookDrug>().Any();
                if (!dosed || fight.Execute(CombatActionProposal.Attack("player", "map3:near-ant")).Status != CombatActionStatus.Ready)
                    fight.Execute(CombatActionProposal.EndTurn("player"));
            }
            int taken = fight.Log.OfType<CritterTookDrug>().Count();
            Assert(taken >= 1 && fight.Log.OfType<CritterTookDrug>().First() == new CritterTookDrug("map3:near-ant", "map3:ant-stims", 40, 6, 2), "2 HP + 10, capped at 6.");
            Assert(!ant.Alive && world.CommitCombat(fight) == CombatCommitStatus.Ready, "The ant falls; the fight is applied.");
            Assert(world.Current.Items.Balance("map3:near-ant", "map3:ant-stims") is { Remaining: var left } && left == 2 - taken, "Taken doses left the body.");
            WorldCheckpoint saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            Assert(saved.Combat!.CritterUsed!.Single() is { Map: 3 } row && row.Rows.Single() == new ConsumedItem("map3:near-ant", "map3:ant-stims", taken), "Saved.");
            var restored = WorldSession.Restore(_ => Map(), new[] { 3, 126 }, saved, "catalog", aiPackets: Packets);
            Assert(restored.Current.Items.Balance("map3:near-ant", "map3:ant-stims") is { Remaining: var again } && again == 2 - taken, "Restored.");
            var tampered = saved with { Combat = saved.Combat with { CritterUsed = new[] { new SavedCritterItems(3, new[] { new ConsumedItem("map3:near-ant", "map3:ant-stims", 3) }) } } };
            try { WorldSession.Restore(_ => Map(), new[] { 3, 126 }, tampered, "catalog", aiPackets: Packets); throw new Exception("Three of two accepted."); }
            catch (InvalidDataException) { }
        });
        check("a map critter throws the rocks of its MAP inventory at the armed dude; applied, the units thrown leave its inventory and checkpoints keep it", () =>
        {
            var world = World(rocks: true);
            var fight = Fight(world);
            CombatantState ant = fight.Get("map3:near-ant");
            Assert(ant.CarriedWeapons.Single() is { ItemKey: "map3:ant-rocks", Quantity: 2 } && !ant.Weapon.IsItem, "Two rocks carried, none held.");
            for (int guard = 0; guard < 80 && !fight.Turn.Over; guard++)
            {
                if (fight.Active is not { IsPlayer: true }) { CombatAi.TakeTurn(fight); continue; }
                bool thrown = fight.Log.OfType<WeaponThrown>().Any(t => t.AttackerId == "map3:near-ant");
                if (!thrown || fight.Execute(CombatActionProposal.Attack("player", "map3:near-ant")).Status != CombatActionStatus.Ready)
                    fight.Execute(CombatActionProposal.EndTurn("player"));
            }
            int thrownUnits = fight.Log.OfType<WeaponThrown>().Count(t => t.AttackerId == "map3:near-ant");
            Assert(thrownUnits >= 1 && ant.ThrownUnits["map3:ant-rocks"] == thrownUnits && world.CommitCombat(fight) == CombatCommitStatus.Ready, "Thrown, then applied.");
            Assert(world.Current.Items.Balance("map3:near-ant", "map3:ant-rocks") is { Remaining: var left } && left == 2 - thrownUnits, "Gone from the body.");
            WorldCheckpoint saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            var restored = WorldSession.Restore(_ => Map(rocks: true), new[] { 3, 126 }, saved, "catalog", aiPackets: Packets);
            Assert(restored.Current.Items.Balance("map3:near-ant", "map3:ant-rocks") is { Remaining: var again } && again == 2 - thrownUnits, "Restored.");
        });
        check("a fight dropped without being applied leaves the critter's drugs as the MAP has them", () =>
        {
            var world = World();
            var fight = Fight(world);
            for (int guard = 0; guard < 6 && !fight.Log.OfType<CritterTookDrug>().Any(); guard++)
                if (fight.Active is { IsPlayer: true }) fight.Execute(CombatActionProposal.EndTurn("player")); else CombatAi.TakeTurn(fight);
            Assert(fight.Log.OfType<CritterTookDrug>().Any(), "The ant took one.");
            world.AbandonCombat();
            Assert(world.Capture("catalog").Combat?.CritterUsed == null && Fight(world).Get("map3:near-ant").CarriedDrugs.Single().Quantity == 2, "Nothing changed.");
        });
    }

    sealed class Low : ICombatRandom { public int Between(int min, int max) => min; }
}
