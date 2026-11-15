using FalloutRemake.Import;
using FalloutRemake.Runtime;

/// <summary>
/// The new game's spear: a new game opens artemple.map, whose map_enter_p_proc calls Initial_Inven on the first run
/// (metarule 14): PID_SPEAR (7) created into dude_obj's inventory. The project's new game opens the Temple caves (map 3,
/// arcaves), where the kit is given. Every character starts with it carried, not wielded.
/// </summary>
internal static class StartingInventoryTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    // The synthetic Temple caves: map 3 with arcaves' map script index and a spear the MAP places (its header model).
    static MapDocument TempleMap()
    {
        MapDocument map = DuelRulesTests.WorldWithSpearMap();
        return map with { Prefix = map.Prefix with { Header = map.Prefix.Header with { ScriptIndex = WorldSession.TempleMapScriptIndex } } };
    }
    static WorldSession NewGame() => new(_ => TempleMap(), new[] { 3, 126 });
    static WorldSession Load(WorldCheckpoint checkpoint) => WorldSession.Restore(_ => TempleMap(), new[] { 3, 126 }, checkpoint, "catalog");
    static string Kit => WorldSession.StartingKitKey(3);
    static CarriedItem[] Spears(WorldSession world) => world.Carried.Where(c => c.OwnerKey == Kit && c.Source.Header.Pid == 7).ToArray();

    public static void Run(Action<string, Action> check)
    {
        check("Initial_Inven (artemple): a new game in the Temple caves carries one spear (PID 7) from the starting kit, not wielded; other maps give none", () =>
        {
            var world = NewGame();
            CarriedItem[] spears = Spears(world);
            Assert(spears.Length == 1 && spears[0].Quantity == 1 && spears[0].Map == 3 && spears[0].Source.Offset == -1 && spears[0].Source.Key == Kit + ":spear"
                && (spears[0].Source.Header.Flags & 0x07000001) == 0, "One spear from the kit, created (no MAP offset), out of the hands.");
            Assert(world.Held(Hand.Left) == null && world.Held(Hand.Right) == null && world.PlayerWeapon().Pid == null, "Carried, not wielded.");
            Assert(world.Carried.Count(c => c.Source.Header.Pid == 7) == 1, "The MAP's own spear stays in its pot.");
            var other = new WorldSession(_ => DuelRulesTests.WorldWithSpearMap(), new[] { 3, 126 });
            Assert(other.Carried.Length == 0, "A map 3 without the Temple caves' script gives nothing.");
            Assert(world.Wield(spears[0], Hand.Left, false) == HandStatus.Ready && world.PlayerWeapon().Pid == 7, "It can be wielded like any spear.");
        });
        check("the starting kit is no container: not listed, no owner on the map, never taken from or returned to", () =>
        {
            var world = NewGame();
            Assert(world.Current.Items.IsStartingKit(Kit) && world.Current.Items.Containers.All(c => c.Key != Kit) && world.Current.Items.Owner(Kit) == null,
                "Not a container, no place.");
            Assert(world.Current.Items.ContainerStatus(Kit) == ItemTakeStatus.Unavailable, "Unreachable.");
            Assert(world.CanReturnItem(3, Kit, Kit + ":spear", 1, false) == ItemTakeStatus.Unavailable
                && world.CanReturnAllItems(3, Kit, false) == ItemTakeStatus.Unavailable, "Nothing goes back into it.");
        });
        check("the starting spear survives the checkpoint as the kit's TakenItem, a new game gives it back, and a save made before the kit carries it once", () =>
        {
            var world = NewGame();
            WorldCheckpoint saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            SavedArea area = saved.Areas.Single(a => a.Map == 3);
            Assert(area.Taken!.Contains(new TakenItem(Kit, Kit + ":spear", 1)), "Saved as an ordinary collected item.");
            Assert(Spears(Load(saved)).Length == 1, "Loaded: one spear.");
            WorldCheckpoint before = saved with { Areas = saved.Areas.Select(a => a.Map == 3 ? a with { Taken = a.Taken!.Where(t => t.OwnerKey != Kit).ToArray() } : a).ToArray() };
            Assert(Spears(Load(before)).Length == 1, "A save without it still began with it.");
            world.Reset();
            Assert(Spears(world).Length == 1, "Reset: a new game, the spear again (once).");
            world.Current.Items.Restore(Array.Empty<TakenItem>());
            Assert(Spears(world).Length == 1, "Area rows restored without the kit's row: the spear is still given.");
            foreach (TakenItem bad in new[] { new TakenItem(Kit, Kit + ":spear", 2), new TakenItem(Kit, "start:3:other", 1), new TakenItem("start:3:fake", Kit + ":spear", 1) })
                try { Load(saved with { Areas = saved.Areas.Select(a => a.Map == 3 ? a with { Taken = a.Taken!.Where(t => t.OwnerKey != Kit).Append(bad).ToArray() } : a).ToArray() }); throw new Exception("Forged kit row accepted."); }
                catch (InvalidDataException) { }
        });
        check("a thrown starting spear lying on the ground crosses the checkpoint on the ground and is not given again", () =>
        {
            var world = NewGame();
            WorldCheckpoint saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            var ground = new GroundItem(Kit, Kit + ":spear", 1, new ActorLocation(3, 0, 20500, 0));
            WorldSession loaded = Load(saved with { Areas = saved.Areas.Select(a => a.Map == 3 ? a with { Ground = new[] { ground } } : a).ToArray() });
            Assert(Spears(loaded).Length == 0 && loaded.GroundItems.Single().Item == ground
                && loaded.Current.Items.Balance(Kit, Kit + ":spear") is { Carried: 0, OnGround: 1 }, "On the ground, not in the bag, not duplicated.");
        });
    }
}
