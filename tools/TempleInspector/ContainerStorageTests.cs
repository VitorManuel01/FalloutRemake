using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

internal static class ContainerStorageTests
{
    static void Assert(bool ok, string message) { if (!ok) throw new Exception(message); }
    static MapDocument Map(int id = 3, int quantity = 5)
    {
        var map = DuelRulesTests.WorldWithSpearMap();
        var pot = map.ObjectLayers[0].Objects.Single(o => o.Key == "map3:pot");
        pot = pot with { Inventory = pot.Inventory.Select(e => e.Object.Header.Pid == 7 ? e with { Quantity = quantity } : e).ToArray() };
        var destinations = new[] { pot with { Key = "dest-a", Header = pot.Header with { Tile = 20110 }, InventoryCount = 0, Inventory = Array.Empty<InventoryEntry>() },
            pot with { Key = "dest-b", Header = pot.Header with { Tile = 20120 }, InventoryCount = 0, Inventory = Array.Empty<InventoryEntry>() } };
        return map with { Prefix = map.Prefix with { Header = map.Prefix.Header with { MapIndex = id, ScriptIndex = 25 } },
            ObjectLayers = new[] { map.ObjectLayers[0] with { Objects = map.ObjectLayers[0].Objects.Where(o => o.Key != pot.Key).Append(pot).Concat(destinations).ToArray(),
                DeclaredCount = map.ObjectLayers[0].DeclaredCount + 2 } } };
    }
    static WorldSession New(int quantity = 5) => new(id => Map(id, quantity), new[] { 3, 126 });
    static WorldSession Load(WorldCheckpoint saved, int quantity = 5) => WorldSession.Restore(id => Map(id, quantity), new[] { 3, 126 }, CheckpointFile.Decode(CheckpointFile.Encode(saved)), "catalog");
    static void Beside(WorldSession world, string owner)
    {
        var source = world.Current.Items.Owner(owner)!; var nav = world.Current.Doors.Navigation(0);
        int tile = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(source.Header.Tile, d)).Where(t => t.HasValue && nav.Walkable(t.Value) && !nav.IsExit(t.Value)).First()!.Value;
        world.Current.Travel.Arrive(new(world.CurrentMap, 0, tile, 0));
    }
    static CarriedItem Starter(WorldSession world) => world.Carried.Single(world.IsStartingItem);
    public static void Run(Action<string, Action> check)
    {
        check("container drag: full ammo boxes and a loaded weapon retain exact rounds through storage and save; partial box stays carried", () =>
        {
            MapDocument AmmoMap()
            {
                var map = WorldFirearmTests.Map(); var pot = map.ObjectLayers[0].Objects.Single(o => o.Key == "map3:pot");
                var destination = pot with { Key = "dest-a", Header = pot.Header with { Tile = 20110 }, InventoryCount = 0, Inventory = Array.Empty<InventoryEntry>() };
                return map with { ObjectLayers = new[] { map.ObjectLayers[0] with { Objects = map.ObjectLayers[0].Objects.Append(destination).ToArray(), DeclaredCount = map.ObjectLayers[0].DeclaredCount + 1 } } };
            }
            var world = new WorldSession(_ => AmmoMap(), new[] { 3, 126 }); Beside(world, "map3:pot");
            Assert(world.TakeItem("map3:pot", "map3:pistol", 1, false) == ItemTakeStatus.Ready && world.TakeItem("map3:pot", "map3:jhp-b", 3, false) == ItemTakeStatus.Ready, "Collect source weapon/ammo.");
            CarriedItem Item(string key) => world.Carried.Single(i => i.Source.Key == key);
            world.Wield(Item("map3:pistol"), Hand.Left, false); world.Reload(Hand.Left, false);
            Assert(world.HandWeapon(Hand.Left).Rounds == 12 && world.CarriedRounds(Item("map3:jhp-b")) == 46, "Known source round budget.");
            Beside(world, "dest-a");
            Assert(world.CanDepositItem(Item("map3:jhp-b"), "dest-a", 2, false) == ItemTakeStatus.Unsupported, "Do not lose the partial-box deficit.");
            Assert(world.DepositItem(Item("map3:jhp-b"), "dest-a", 1, false) == ItemTakeStatus.Ready && world.CarriedRounds(Item("map3:jhp-b")) == 22, "Deposit one full box, keep the partial one.");
            Assert(world.DepositItem(Item("map3:pistol"), "dest-a", 1, false) == ItemTakeStatus.Ready && world.Held(Hand.Left) == null, "Store the loaded weapon.");
            world = WorldSession.Restore(_ => AmmoMap(), new[] { 3, 126 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog");
            Assert(world.TakeAllItems("dest-a", false) == ItemTakeStatus.Ready && world.CarriedRounds(Item("map3:jhp-b")) == 46, "Retrieve full box without resetting pool deficits.");
            world.Wield(Item("map3:pistol"), Hand.Left, false); Assert(world.HandWeapon(Hand.Left).Rounds == 12, "Loaded rounds survive the store.");
        });
        check("starting spear ground pickup resolves the script-created source and preserves its single unit", () =>
        {
            var world = New(); Beside(world, "dest-a"); var item = Starter(world); var saved = world.Capture("catalog");
            var ground = new GroundItem(item.OwnerKey, item.Source.Key, 1, world.Location);
            world = Load(saved with { Areas = saved.Areas.Select(a => a.Map == 3 ? a with { Ground = new[] { ground } } : a).ToArray() });
            Assert(world.CanPickUp(3, ground, false) == ItemTakeStatus.Ready && world.PickUp(3, ground, false) == ItemTakeStatus.Ready
                && Starter(world).Quantity == 1 && world.GroundItems.Length == 0, "Resolve and reclaim the synthetic starting source.");
        });
        check("container drag: starting spear deposits, releases hands, persists without duplication and retrieves its exact source", () =>
        {
            var world = New(); var item = Starter(world); Beside(world, "dest-a");
            Assert(world.Wield(item, Hand.Left, false) == HandStatus.Ready, "Wield initial spear.");
            Assert(world.DepositItem(item, "dest-a", 1, false) == ItemTakeStatus.Ready && !world.Carried.Any(world.IsStartingItem) && world.Held(Hand.Left) == null, "Deposit releases carried hands.");
            world = Load(world.Capture("catalog"));
            Assert(!world.Carried.Any(world.IsStartingItem) && world.Current.Items.Balance(item.OwnerKey, item.Source.Key) is { Carried: 0, InCustody: 1 }, "Persisted store, no new starter.");
            var line = world.ContainerContents("dest-a").Single();
            Assert(world.TakeItem("dest-a", line.Key, 1, false) == ItemTakeStatus.Ready && Starter(world).Source.Key == item.Source.Key && Starter(world).Source.Offset == -1, "Original script-created identity returns.");
            world.Reset(); Assert(world.Carried.Count(world.IsStartingItem) == 1 && world.ContainerContents("dest-a").Length == 0, "New game resets storage.");
        });
        check("container drag: source stack splits into two destinations while return to origin conserves every unit", () =>
        {
            var world = New(); world.Current.Items.Restore(new[] { new TakenItem("map3:pot", "map3:spear", 5) });
            CarriedItem Item() => world.Carried.Single(i => i.Source.Key == "map3:spear");
            Beside(world, "dest-a"); Assert(world.DepositItem(Item(), "dest-a", 2, false) == ItemTakeStatus.Ready, "Two units.");
            Beside(world, "dest-b"); Assert(world.DepositItem(Item(), "dest-b", 1, false) == ItemTakeStatus.Ready, "One unit.");
            Beside(world, "map3:pot"); Assert(world.ReturnItem(3, "map3:pot", "map3:spear", 2, false) == ItemTakeStatus.Ready, "Only the remaining carried units return.");
            Assert(world.Current.Items.Balance("map3:pot", "map3:spear") is { Original: 5, Remaining: 2, Carried: 0, InCustody: 3 }, "Conservation across four locations.");
            world = Load(world.Capture("catalog")); Beside(world, "dest-a");
            Assert(world.TakeAllItems("dest-a", false) == ItemTakeStatus.Ready && Item().Quantity == 2 && world.ContainerContents("dest-b").Single().Quantity == 1, "Take all respects other destination.");
        });
        check("container drag: cross-map storage preserves source map, item identity and checkpoint allocation", () =>
        {
            var world = New(); var item = Starter(world);
            Assert(world.UseExit(false).Status == ExitStatus.Ready && world.CurrentMap == 126, "Visit second map.");
            Beside(world, "dest-a"); Assert(world.DepositItem(item, "dest-a", 1, false) == ItemTakeStatus.Ready, "Deposit foreign source.");
            world = Load(world.Capture("catalog")); var line = world.ContainerContents("dest-a").Single();
            Assert(line.SourceMap == 3 && world.TakeItem("dest-a", line.Key, 1, false) == ItemTakeStatus.Ready && Starter(world).Map == 3, "Source map survives retrieval.");
        });
        check("container drag: invalid destination, quantity, moving and stale carried source never mutate the ledger", () =>
        {
            var world = New(); var item = Starter(world); Beside(world, "dest-a"); var before = CheckpointFile.Encode(world.Capture("catalog"));
            Assert(world.DepositItem(item, "dest-a", 0, false) == ItemTakeStatus.InvalidQuantity && world.DepositItem(item, "dest-a", 2, false) == ItemTakeStatus.InvalidQuantity, "Quantity validation.");
            Assert(world.DepositItem(item, "dest-a", 1, true) == ItemTakeStatus.Busy && world.DepositItem(item, "missing", 1, false) != ItemTakeStatus.Ready, "Access validation.");
            Assert(before.SequenceEqual(CheckpointFile.Encode(world.Capture("catalog"))), "No mutation on refusal.");
            Assert(world.DepositItem(item, "dest-a", 1, false) == ItemTakeStatus.Ready && world.DepositItem(item, "dest-a", 1, false) == ItemTakeStatus.NoItem, "Duplicate drag cannot duplicate units.");
        });
        check("container drag: corrupt, duplicate, excessive and overlapping stored allocations are rejected without replacing the live world", () =>
        {
            var world = New(); var item = Starter(world); Beside(world, "dest-a"); world.DepositItem(item, "dest-a", 1, false);
            var saved = world.Capture("catalog"); var row = saved.Areas.Single(a => a.Map == 3).Stored!.Single();
            foreach (var rows in new[] { new[] { row with { Quantity = 2 } }, new[] { row with { Quantity = 0 } }, new[] { row, row },
                new[] { row with { DestinationOwnerKey = "missing" } }, new[] { row with { DestinationMap = 999 } }, new[] { row with { ItemKey = "forged" } } })
                Reject(saved with { Areas = saved.Areas.Select(a => a.Map == 3 ? a with { Stored = rows } : a).ToArray() });
            Reject(saved with { Version = 13 });
            Reject(saved with { Areas = saved.Areas.Select(a => a.Map == 3 ? a with { Ground = new[] { new GroundItem(row.OwnerKey, row.ItemKey, 1, new(3, 0, 20100, 0)) } } : a).ToArray() });
            Assert(!world.Carried.Any(world.IsStartingItem) && world.ContainerContents("dest-a").Single().Quantity == 1, "Live world remains intact.");
            void Reject(WorldCheckpoint bad) { try { Load(bad); } catch (InvalidDataException) { return; } throw new Exception("Invalid storage accepted."); }
        });
        check("container drag: overweight take-all is atomic and older v14 saves omit empty storage", () =>
        {
            var world = New(100); Assert(!System.Text.Encoding.UTF8.GetString(CheckpointFile.Encode(world.Capture("catalog"))).Contains("\"Stored\""), "Old save shape retained when unused.");
            world.Current.Items.Restore(new[] { new TakenItem("map3:pot", "map3:spear", 100) }); var item = world.Carried.Single(i => i.Source.Key == "map3:spear");
            Beside(world, "dest-a"); Assert(world.DepositItem(item, "dest-a", 100, false) == ItemTakeStatus.Ready, "Put down heavy stack.");
            var before = CheckpointFile.Encode(world.Capture("catalog"));
            Assert(world.CanTakeAllItems("dest-a", false) == ItemTakeStatus.OverCapacity && world.TakeAllItems("dest-a", false) == ItemTakeStatus.OverCapacity, "Weight enforced.");
            Assert(before.SequenceEqual(CheckpointFile.Encode(world.Capture("catalog"))), "No partial transfer.");
        });
    }
}
