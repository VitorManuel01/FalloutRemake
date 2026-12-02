using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>Map critters picking up what lies on the map in a fight, and the units they threw: commit, checkpoints, loot.</summary>
internal static class WorldCritterPickupTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static int Tile(int column, int row) => row * 200 + 199 - column;

    // The Knife's PRO (swing 1-6, thrust as its second mode).
    static Prototype KnifePrototype() => CombatTests.Item(4, 3, 122, 0x43, put =>
    { put(57, 1); put(61, 1); put(65, 6); put(69, 0); put(73, 1); put(77, 1); put(85, 2); put(89, 3); put(93, 3); put(101, -1); put(113, -1); });
    static Prototype RockPrototype() => CombatTests.Item(19, 3, 122, 0x15, put =>
    { put(57, 0); put(61, 1); put(65, 4); put(69, 0); put(73, 15); put(77, 1); put(85, 1); put(89, 4); put(93, 3); put(101, -1); put(113, -1); });

    // WorldCombatTests' map 3 with a knife lying 2 hexes from the near ant, which carries two rocks.
    static MapDocument Map()
    {
        var baseMap = WorldCombatTests.Map();
        MapObject knife = CombatTests.Blocker(Tile(99, 105), 0, 4, "map3:floor-knife") is var k ? k with { Subtype = 3 } : null!;
        MapObject rock = CombatTests.Blocker(-1, 0, 19, "map3:ant-rocks") is var r ? r with { Subtype = 3, Header = r.Header with { Tile = -1 } } : null!;
        var objects = baseMap.ObjectLayers[0].Objects.Select(o => o.Key == "map3:near-ant"
            ? o with { InventoryCount = 1, Inventory = new[] { new InventoryEntry(0, 2, rock) } } : o).Append(knife).ToArray();
        return baseMap with { ObjectLayers = new[] { baseMap.ObjectLayers[0] with { Objects = objects, DeclaredCount = objects.Length } },
            Prototypes = baseMap.Prototypes.Append(KnifePrototype()).Append(RockPrototype()).ToArray() };
    }

    static readonly Dictionary<int, AiPacket> Packets = new() { [7] = new("Rat", 7, 30, 0, 0, 50, 0, 40, 1000000, 0, -1, -1, -1, -1, -1, -1, -1) };
    static WorldSession World()
    {
        var world = new WorldSession(_ => Map(), new[] { 3, 126 }, aiPackets: Packets);
        world.Current.Travel.Arrive(new(3, 0, 20101, 0));
        return world;
    }
    static Prototype Jhp() => CombatTests.Item(29, 4, 81, 0, put => { put(57, 8); put(61, 24); put(65, 0); put(69, 25); put(73, 2); put(77, 1); });
    static CombatSession Fight(WorldSession world) => world.BeginCombat(WorldCombatTests.NearAnt(world),
        CombatWeapon.Primary("Pistola", WeaponPrototypeData.Read(CombatTests.Pistol()), AmmoPrototypeData.Read(Jhp()), 12), new Low());
    static WorldCheckpoint Saved(WorldSession world) => CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));

    public static void Run(Action<string, Action> check)
    {
        check("a map critter picks up a knife lying on the MAP floor in the fight; applied, the knife is stored with it, on its body and in checkpoints", () =>
        {
            var world = World();
            var fight = Fight(world);
            for (int guard = 0; guard < 80 && !fight.Turn.Over; guard++)
            {
                if (fight.Active is not { IsPlayer: true }) { CombatAi.TakeTurn(fight); continue; }
                bool picked = fight.Log.OfType<CritterPickedUp>().Any();
                if (!picked || fight.Execute(CombatActionProposal.Attack("player", "map3:near-ant")).Status != CombatActionStatus.Ready)
                    fight.Execute(CombatActionProposal.EndTurn("player"));
            }
            Assert(fight.Log.OfType<CritterPickedUp>().Single() is { ItemKey: "floor:map3:floor-knife", Pid: 4 }, "The ant fetched the knife.");
            Assert(world.CommitCombat(fight) == CombatCommitStatus.Ready, "Applied.");
            Assert(world.Current.Items.Contents("map3:floor-knife").All(c => c.Quantity == 0), "Gone from the floor.");
            ContainerItem stored = world.ContainerContents("map3:near-ant").Single(c => c.Source.Key == "map3:floor-knife");
            Assert(stored.Quantity == 1 && stored.TransferKey != null, "On the ant's body.");
            var restored = WorldSession.Restore(_ => Map(), new[] { 3, 126 }, Saved(world), "catalog", aiPackets: Packets);
            Assert(restored.ContainerContents("map3:near-ant").Single(c => c.Source.Key == "map3:floor-knife").Quantity == 1
                && restored.Current.Items.Contents("map3:floor-knife").All(c => c.Quantity == 0), "Restored.");
        });
        check("a critter keeps the hand its fight left (CE keeps the wielded flag): the rocks it took in hand are in its hand next fight, through a checkpoint", () =>
        {
            var world = World();
            var fight = Fight(world);
            CombatantState ant = fight.Get("map3:near-ant");
            fight.Cheats = new CombatCheats(PlayerInvulnerable: true);
            for (int guard = 0; guard < 120 && !fight.Turn.Over && ant.HeldItemKey != "map3:ant-rocks"; guard++)
            {
                if (fight.Active is not { IsPlayer: true }) { CombatAi.TakeTurn(fight); continue; }
                fight.Execute(CombatActionProposal.EndTurn("player"));
            }
            Assert(ant.HeldItemKey == "map3:ant-rocks" && ant.Weapon.Pid == 19, $"The ant wields its rocks ({ant.HeldItemKey}).");
            // It then wants to stop (fleeing past max_dist): the dude ends the fight with it standing.
            ant.Fleeing = true; ant.Disengaging = true;
            while (fight.Active is not { IsPlayer: true } && !fight.Turn.Over) CombatAi.TakeTurn(fight);
            Assert(fight.Execute(CombatActionProposal.LeaveCombat("player")).Status == CombatActionStatus.Ready && ant.Alive, "Ended with the ant standing.");
            Assert(world.CommitCombat(fight) == CombatCommitStatus.Ready, "Applied.");
            const string Kept = "map3:ant-rocks";
            Assert(Saved(world).Combat!.CritterHands is [{ Map: 3, Critter: "map3:near-ant", Item: Kept }], "The hand is saved.");
            var restored = WorldSession.Restore(_ => Map(), new[] { 3, 126 }, Saved(world), "catalog", aiPackets: Packets);
            var next = restored.BeginCombat(WorldCombatTests.NearAnt(restored),
                CombatWeapon.Primary("Pistola", WeaponPrototypeData.Read(CombatTests.Pistol()), AmmoPrototypeData.Read(Jhp()), 12), new Low());
            Assert(next.Get("map3:near-ant") is { HeldItemKey: Kept, Weapon.Pid: 19 }, $"The next fight starts with the rocks in hand ({next.Get("map3:near-ant").HeldItemKey}).");
            restored.AbandonCombat();
            Assert(WorldSession.Restore(_ => Map(), new[] { 3, 126 }, Saved(restored), "catalog", aiPackets: Packets) is { } again
                && Saved(again).Combat!.CritterHands?.Single().Item == Kept, "Kept through another checkpoint.");
        });
        check("units a critter that still lives threw lie on the ground: checkpoints keep them, and the dude picks them up", () =>
        {
            var world = World();
            var place = new ActorLocation(3, 0, 20101, 0);
            Assert(world.Current.Items.ReleaseByCritter("map3:near-ant", "map3:ant-rocks", place), "A rock thrown.");
            Assert(world.GroundItems.Single().Item is { OwnerKey: "map3:near-ant", ItemKey: "map3:ant-rocks", Quantity: 1 }
                && world.Current.Items.Balance("map3:near-ant", "map3:ant-rocks") is { Remaining: 1 }, "On the ground; one left with the ant.");
            var restored = WorldSession.Restore(_ => Map(), new[] { 3, 126 }, Saved(world), "catalog", aiPackets: Packets);
            var (sourceMap, row) = restored.GroundItems.Single();
            Assert(restored.Current.Items.Balance("map3:near-ant", "map3:ant-rocks") is { Remaining: 1 } && restored.PickUp(sourceMap, row, false) == ItemTakeStatus.Ready
                && restored.Carried.Single(c => c.Source.Key == "map3:ant-rocks").Quantity == 1, "The living ant's rock is the dude's now.");
            var again = WorldSession.Restore(_ => Map(), new[] { 3, 126 }, Saved(restored), "catalog", aiPackets: Packets);
            Assert(again.Carried.Single(c => c.Source.Key == "map3:ant-rocks").Quantity == 1, "Carried through a checkpoint too.");
            Assert(world.Current.Items.Unrelease(world.Current.Items.CaptureGround().Single()) && world.Current.Items.Balance("map3:near-ant", "map3:ant-rocks") is { Remaining: 2 },
                "The ant picks its own rock back up.");
        });
    }

    sealed class Low : ICombatRandom { public int Between(int min, int max) => min; }
}
