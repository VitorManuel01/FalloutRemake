using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>Map critters armed from their MAP inventory (CE critterGetItem2): the fight, its commit, checkpoints and the loot.</summary>
internal static class WorldCritterArmsTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    static Prototype Jhp() => CombatTests.Item(29, 4, 81, 0, put => { put(57, 8); put(61, 24); put(65, 0); put(69, 25); put(73, 2); put(77, 1); });
    static MapObject Item(string key, int pid, int subtype, int flags, Dictionary<string, int> state) => CombatTests.Blocker(-1, 0, pid, key) with
        { Subtype = subtype, Header = CombatTests.Blocker(-1, 0, pid, key).Header with { Tile = -1, Flags = flags }, State = state };

    // WorldCombatTests' map 3 with the near ant holding the given items (an empty 10mm pistol in its right hand and two JHP
    // boxes whose top has 10 rounds, by default).
    static MapDocument Map(params InventoryEntry[]? inventory)
    {
        inventory = inventory is { Length: > 0 } ? inventory : new[]
        {
            new InventoryEntry(0, 1, Item("map3:ant-pistol", 8, 3, WorldSession.InRightHand, new() { ["ammoQuantity"] = 0, ["ammoTypePid"] = 29 })),
            new InventoryEntry(0, 2, Item("map3:ant-jhp", 29, 4, 0, new() { ["ammoQuantity"] = 10 }))
        };
        var baseMap = WorldCombatTests.Map();
        var objects = baseMap.ObjectLayers[0].Objects.Select(o => o.Key == "map3:near-ant" ? o with { InventoryCount = inventory.Length, Inventory = inventory } : o).ToArray();
        return baseMap with { ObjectLayers = new[] { baseMap.ObjectLayers[0] with { Objects = objects } },
            Prototypes = baseMap.Prototypes.Append(CombatTests.Pistol()).Append(Jhp()).Append(CombatTests.Spear()).ToArray() };
    }

    // The ants' script packet (Rat 7) letting them use guns: min_to_hit 0, no area_attack_mode, no best_weapon.
    static readonly Dictionary<int, AiPacket> Packets = new() { [7] = new("Rat", 7, 30, 0, 0, 50, 0, 40, 1000000, 0, -1, -1, -1, -1, -1, -1, -1) };

    static WorldSession World(Func<MapDocument> map)
    {
        var world = new WorldSession(_ => map(), new[] { 3, 126 }, aiPackets: Packets);
        world.Current.Travel.Arrive(new(3, 0, 20101, 0));
        return world;
    }
    static WorldCheckpoint Saved(WorldSession world) => CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
    static int Rounds(WorldSession world, string key) => world.Carried.SingleOrDefault(c => c.Source.Key == key) is { } c ? world.CarriedRounds(c) : 0;
    // The player's own loaded pistol, passed straight to the fight.
    static CombatWeapon PlayerPistol() => CombatWeapon.Primary("Pistola", WeaponPrototypeData.Read(CombatTests.Pistol()), AmmoPrototypeData.Read(Jhp()), 12);
    static CombatSession Fight(WorldSession world) => world.BeginCombat(WorldCombatTests.NearAnt(world), PlayerPistol(), new Low());

    public static void Run(Action<string, Action> check)
    {
        check("a map critter fights with the weapon in its right hand: its MAP load, its own blow kept aside, its ammunition in inventory order", () =>
        {
            CombatantState ant = Fight(World(() => Map())).Get("map3:near-ant");
            Assert(ant.Weapon is { Pid: 8, Rounds: 0, AmmoPid: 29 } && ant.NaturalWeapon is { IsItem: false } && ant.Ammunition.Single() is { Key: "3|map3:near-ant|map3:ant-jhp", Rounds: 34 },
                "Pistol, empty; 2 boxes of 24 with a 10-round top.");
            var bare = Fight(World(WorldCombatTests.Map)).Get("map3:near-ant");
            Assert(bare.Weapon.IsItem == false && bare.NaturalWeapon == null && bare.Ammunition.Count == 0, "Nothing held: the natural blow as before.");
        });
        check("what a critter cannot fight with leaves its own blow: nothing in the right hand, a thrown weapon, a stack of guns, a load the game cannot read", () =>
        {
            CombatantState Ant(params InventoryEntry[] items) => Fight(World(() => Map(items))).Get("map3:near-ant");
            var pistol = Item("map3:ant-pistol", 8, 3, WorldSession.InRightHand, new() { ["ammoQuantity"] = 0, ["ammoTypePid"] = 29 });
            Assert(!Ant(new InventoryEntry(0, 1, pistol with { Header = pistol.Header with { Flags = 0 } })).Weapon.IsItem, "Carried, not held.");
            Assert(!Ant(new InventoryEntry(0, 2, pistol)).Weapon.IsItem, "Two pistols share one load in CE.");
            Assert(!Ant(new InventoryEntry(0, 1, pistol with { State = new Dictionary<string, int> { ["ammoQuantity"] = 5, ["ammoTypePid"] = 4242 } })).Weapon.IsItem, "Unreadable load.");
            Assert(Ant(new InventoryEntry(0, 1, Item("map3:ant-spear", 7, 3, WorldSession.InRightHand, new()))).Weapon is { Pid: 7, AttackType: WeaponAttackType.Melee },
                "A spear is thrust (its throw stays unused by the AI).");
        });
        check("an armed critter reloads its top box in the fight; applied, the gun keeps its rounds, the emptied box goes when picked up, checkpoints keep both", () =>
        {
            var world = World(() => Map());
            var fight = Fight(world);
            for (int guard = 0; guard < 80 && !fight.Turn.Over; guard++)
            {
                if (fight.Active is not { IsPlayer: true }) { CombatAi.TakeTurn(fight); continue; }
                bool reloaded = fight.Log.OfType<WeaponReloaded>().Any(r => r.CombatantId == "map3:near-ant");
                if (!reloaded || fight.Execute(CombatActionProposal.Attack("player", "map3:near-ant")).Status != CombatActionStatus.Ready)
                    fight.Execute(CombatActionProposal.EndTurn("player"));
            }
            CombatantState ant = fight.Get("map3:near-ant");
            int left = (ant.Weapon.IsItem ? ant.Weapon : ant.PutAway!).Rounds;
            Assert(fight.Log.OfType<WeaponReloaded>().Single(r => r.CombatantId == "map3:near-ant") is { RoundsLoaded: 10, Rounds: 10, AmmoPid: 29 }
                && ant.Ammunition.Single().Rounds == 24 && !ant.Alive && world.CommitCombat(fight) == CombatCommitStatus.Ready, "The 10-round top loads, then the ant falls.");
            WorldCheckpoint saved = Saved(world);
            Assert(saved.Firearms!.Weapons!.Single() == new SavedWeaponLoad(3, "map3:ant-pistol", 29, left)
                && saved.Firearms.Ammo!.Single() == new SavedAmmoPool(3, "map3:ant-jhp", 0, 24), "Load and a whole emptied box saved.");
            var restored = WorldSession.Restore(_ => Map(), new[] { 3, 126 }, saved, "catalog", aiPackets: Packets);
            foreach (WorldSession looter in new[] { world, restored })
            {
                int corpse = looter.Defeated.Single().Hex;
                // Beside the corpse, off the exit grid.
                foreach (int side in Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(corpse, d)!.Value))
                {
                    try { looter.Current.Travel.Arrive(new(3, 0, side, 0)); } catch (InvalidDataException) { continue; }
                    if (looter.CanTakeItem("map3:near-ant", "map3:ant-jhp", 1, false) == ItemTakeStatus.Ready) break;
                }
                Assert(looter.TakeItem("map3:near-ant", "map3:ant-jhp", 1, false) == ItemTakeStatus.Ready && Rounds(looter, "map3:ant-jhp") == 0
                    && looter.Current.Items.Balance("map3:near-ant", "map3:ant-jhp") is { Remaining: 1 }, "The first box taken is the emptied one: it is dropped.");
                Assert(looter.TakeItem("map3:near-ant", "map3:ant-jhp", 1, false) == ItemTakeStatus.Ready && Rounds(looter, "map3:ant-jhp") == 24, "The full box.");
                // CE lets a corpse's held items be looted; the item routing here still refuses equipped items (a held flag).
                MapObject pistol = looter.Current.Map.ObjectLayers[0].Objects.Single(o => o.Key == "map3:near-ant").Inventory.Single(e => e.Object.Key == "map3:ant-pistol").Object;
                Assert(looter.TakeItem("map3:near-ant", "map3:ant-pistol", 1, false) == ItemTakeStatus.Unsupported && looter.WeaponLoad(3, pistol) == (29, left),
                    "The held pistol stays on the corpse with the rounds it kept.");
            }
            Assert(fight.Log.OfType<AmmoSpent>().Where(a => a.CombatantId == "map3:near-ant").Sum(a => a.Rounds) == 10 - left, "Every round the ant fired.");
        });
        check("a fight dropped without being applied leaves the critter's gun and boxes as the MAP has them", () =>
        {
            var world = World(() => Map());
            var fight = Fight(world);
            CombatAi.TakeTurn(fight);
            Assert(fight.Log.OfType<WeaponReloaded>().Any(), "The ant reloaded.");
            world.AbandonCombat();
            Assert(world.Capture("catalog").Firearms == null, "Nothing changed in the world.");
            var again = Fight(world).Get("map3:near-ant");
            Assert(again.Weapon.Rounds == 0 && again.Ammunition.Single().Rounds == 34, "As the MAP has them.");
        });
    }

    sealed class Low : ICombatRandom { public int Between(int min, int max) => min; }
}
