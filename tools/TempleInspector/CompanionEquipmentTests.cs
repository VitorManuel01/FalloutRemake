using System.Buffers.Binary;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

internal static class CompanionEquipmentTests
{
    private const string Ally = "map3:ally", Other = "map3:other-ally", Pot = "map3:pot";
    private const string Gun = "map3:pistol", Ammo = "map3:jhp-b", Spear = "map3:spear";
    private const string Ant = "map3:near-ant";
    private const int HumanPid = 0x01000A10;

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private const string Stim = "map3:stimpak";

    // A Stimpak PRO (RPU fields, AiDrugTests): heals 10–20 HP.
    private static Prototype StimpakPrototype() => CombatTests.Item(40, DrugPrototypeData.Subtype, 125, 0, put =>
    {
        int[] stats = { -2, 35, -1 }, immediate = { 10, 20, 0 };
        for (int i = 0; i < 3; i++) { put(57 + 4 * i, stats[i]); put(69 + 4 * i, immediate[i]); put(85 + 4 * i, 0); put(101 + 4 * i, 0); }
        put(81, 0); put(97, 0); put(113, 0);
    });

    // The spear with a minimum Strength of 1, which the test ally meets.
    private static Prototype LightSpear() => CombatTests.Item(7, 3, 122, 0xA054, put =>
    { put(57, 4); put(61, 3); put(65, 10); put(69, 0); put(73, 2); put(77, 8); put(81, 0x5000007); put(85, 1); put(89, 4); put(93, 6); put(101, -1); put(113, -1); });

    private const string FloorKnife = "map3:floor-knife";
    // A knife of Strength 1 (WorldCritterPickupTests' PRO otherwise) lying beside the ally.
    private static Prototype LightKnife() => CombatTests.Item(4, 3, 122, 0x43, put =>
    { put(57, 1); put(61, 1); put(65, 6); put(69, 0); put(73, 1); put(77, 1); put(85, 1); put(89, 3); put(93, 3); put(101, -1); put(113, -1); });

    private static MapDocument Map(bool heavy = false, bool stimpak = false, bool lightSpear = false, bool floorKnife = false)
    {
        MapDocument map = WorldFirearmTests.Map();
        if (floorKnife)
        {
            MapObject knife = CombatTests.Blocker(FalloutGrid.Neighbor(20301, 4)!.Value, 0, 4, FloorKnife) is var k ? k with { Subtype = 3 } : null!;
            var floorObjects = map.ObjectLayers[0].Objects.Append(knife).ToArray();
            map = map with { ObjectLayers = new[] { map.ObjectLayers[0] with { Objects = floorObjects, DeclaredCount = floorObjects.Length } },
                Prototypes = map.Prototypes.Append(LightKnife()).ToArray() };
        }
        if (lightSpear) map = map with { Prototypes = map.Prototypes.Select(pr => pr.Pid == 7 && pr.Type == 0 ? LightSpear() : pr).ToArray() };
        if (stimpak)
        {
            var layer = map.ObjectLayers[0];
            var objects0 = layer.Objects.Select(o => o.Key != Pot ? o : o with
            {
                InventoryCount = o.InventoryCount + 1,
                Inventory = o.Inventory.Append(new InventoryEntry(0, 1, CombatTests.Blocker(-1, 0, 40, Stim) with
                    { Subtype = DrugPrototypeData.Subtype, Header = CombatTests.Blocker(-1, 0, 40, Stim).Header with { Tile = -1 }, State = new Dictionary<string, int>() })).ToArray()
            }).ToArray();
            map = map with { ObjectLayers = new[] { layer with { Objects = objects0 } }, Prototypes = map.Prototypes.Append(StimpakPrototype()).ToArray() };
        }
        byte[] bytes = (byte[])CombatTests.AntPrototype(pid: HumanPid).RawBytes.Clone();
        void Set(int offset, int value) => BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(offset, 4), value);
        Set(48, 3);                 // Strength supports the pistol but not the spear.
        Set(48 + 4 * 5, 8);        // Agility and bonus AP put reload and a shot in the same turn.
        Set(48 + 4 * 8, 12);
        Set(48 + 4 * 13, 25);
        Set(328, 100);
        Prototype human = PrototypeCatalog.Read(new GameResource("proto/critters/ally.pro", "synthetic", bytes), HumanPid);
        var objects = map.ObjectLayers[0].Objects.Concat(new[]
        {
            CombatTests.Critter(20301, HumanPid, 6, 0, Ally),
            CombatTests.Critter(20302, HumanPid, 6, 0, Other)
        }).ToArray();
        var prototypes = map.Prototypes.Append(human).ToArray();
        if (heavy)
        {
            Prototype pistol = prototypes.Single(p => p.Pid == 8);
            byte[] heavyPistol = (byte[])pistol.RawBytes.Clone();
            BinaryPrimitives.WriteInt32BigEndian(heavyPistol.AsSpan(44, 4), 120);
            prototypes[Array.IndexOf(prototypes, pistol)] =
                PrototypeCatalog.Read(new GameResource(pistol.Resource.Path, "synthetic", heavyPistol), pistol.Pid);
        }
        return map with { Prototypes = prototypes, ObjectLayers = new[] { map.ObjectLayers[0] with { Objects = objects, DeclaredCount = objects.Length } } };
    }

    private static WorldSession CompanionEquipmentRestore(WorldSession world, bool stimpak, IReadOnlyDictionary<int, AiPacket> packets, bool lightSpear = false) =>
        WorldSession.Restore(_ => Map(false, stimpak, lightSpear), new[] { 3 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog",
            aiPackets: packets,
            companionEligible: (map, source) => map.Prefix.Header.MapIndex == 3 && source.Header.Pid == HumanPid && source.Key is Ally or Other);

    private static WorldSession Restore(WorldCheckpoint checkpoint, bool heavy = false) =>
        WorldSession.Restore(_ => Map(heavy), new[] { 3 }, checkpoint, "catalog",
            companionEligible: (map, source) => map.Prefix.Header.MapIndex == 3 && source.Header.Pid == HumanPid && source.Key is Ally or Other);

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("An invalid companion checkpoint was accepted.");
    }

    private static WorldSession World(bool heavy = false, bool stimpak = false, IReadOnlyDictionary<int, AiPacket>? aiPackets = null, bool lightSpear = false,
        IReadOnlyDictionary<int, PartyMemberOptions>? partyMembers = null, bool floorKnife = false)
    {
        var world = new WorldSession(_ => Map(heavy, stimpak, lightSpear, floorKnife), new[] { 3 }, aiPackets: aiPackets, partyMembers: partyMembers);
        world.Current.Travel.Arrive(new(3, 0, 20101, 0));
        world.JoinCompanionEquipmentTest(Ally);
        world.SetFollowerHex(Ally, 20301);
        Assert(world.Current.Doors.Toggle("map3:door", 20301, 0, false) == DoorUseStatus.Ready, "Open the fixture door.");
        return world;
    }

    private static CarriedItem Take(WorldSession world, string key, int quantity = 1)
    {
        Assert(world.TakeItem(Pot, key, quantity, false) == ItemTakeStatus.Ready, $"Collect {key}.");
        return world.Carried.Single(c => c.Source.Key == key);
    }

    private static CombatSession Begin(WorldSession world, string foe = Ant) =>
        world.BeginCombat(new(world.Location, new[] { foe }, "player"), world.PlayerWeapon(), new Low());

    private static CombatantState StartAllyTurn(CombatSession fight)
    {
        Assert(fight.Execute(CombatActionProposal.EndTurn("player")).Status == CombatActionStatus.Ready, "End the player's turn.");
        return fight.Active is { Id: Ally } ally ? ally : throw new Exception($"Expected the ally's turn, got {fight.Active?.Id}.");
    }

    public static void Run(Action<string, Action> check)
    {
        check("Combat Control a companion played by its packet with no weapon fetches the knife lying beside it into its bag (within its carry weight) and keeps it in hand", () =>
        {
            int number = CritterPrototypeData.Read(Map().Prototypes.Single(pr => pr.Pid == HumanPid)).AiPacket;
            var packet = new AiPacket("ALLY TEST", number, 50, 0, 0, 100, 0, 0, 1, 0, 0, -1, 0, AiPacket.OnYourOwn, AiPacket.Closest, 0, -1);
            var packets = new Dictionary<int, AiPacket> { [number] = packet, [7] = packet with { Name = "ANT TEST", Number = 7 } };
            CombatSession Play(WorldSession world, bool full)
            {
                world.CompanionsAutomated = true;
                CombatSession fight = Begin(world);
                CombatantState ally = fight.Get(Ally);
                Assert(ally is { CarryRoom: > 0, HeldItemKey: null } && !ally.Weapon.IsItem, "The ally starts unarmed with room in its bag.");
                if (full) ally.CarryRoom = 0;
                Assert(fight.Execute(CombatActionProposal.EndTurn("player")).Status == CombatActionStatus.Ready && fight.Active == ally, "The ally's turn did not come.");
                CombatAi.TakeTurn(fight);
                return fight;
            }

            WorldSession world = World(aiPackets: packets, floorKnife: true);
            CombatSession fight = Play(world, full: false);
            CombatantState fetched = fight.Get(Ally);
            Assert(fight.Log.OfType<CritterPickedUp>().SingleOrDefault() is { CombatantId: Ally, ItemKey: $"floor:{FloorKnife}", Pid: 4 }
                && fetched.HeldItemKey == $"floor:{FloorKnife}" && fetched.Weapon.Pid == 4,
                $"The ally did not fetch and wield the knife ({fetched.HeldItemKey}, PID {fetched.Weapon.Pid}).");
            for (int guard = 0; !fight.Turn.Over && guard < 40; guard++)
                if (fight.Active!.IsPlayer) fight.Execute(CombatActionProposal.EndTurn("player")); else CombatAi.TakeTurn(fight);
            if (!fight.Turn.Over) fight.Execute(CombatActionProposal.LeaveCombat("player"));
            var applied = world.CommitCombat(fight);
            Assert(applied == CombatCommitStatus.Ready && world.CompanionItems(Ally).SingleOrDefault() is { Source.Key: FloorKnife, Quantity: 1 }
                && world.CompanionWeapon(Ally) == new HeldItem(3, FloorKnife) && world.Current.Items.Contents(FloorKnife).All(c => c.Quantity == 0),
                $"The knife did not go from the floor to the ally's bag and hand ({applied}, {world.CompanionWeapon(Ally)}).");
            var restored = WorldSession.Restore(_ => Map(false, false, false, true), new[] { 3 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog",
                aiPackets: packets, companionEligible: (map, source) => map.Prefix.Header.MapIndex == 3 && source.Header.Pid == HumanPid && source.Key is Ally or Other);
            Assert(restored.CompanionWeapon(Ally) == new HeldItem(3, FloorKnife) && restored.CompanionItems(Ally).Single().Source.Key == FloorKnife,
                "The save lost the knife the ally fetched.");

            WorldSession crowded = World(aiPackets: packets, floorKnife: true);
            CombatSession refused = Play(crowded, full: true);
            Assert(!refused.Log.OfType<CritterPickedUp>().Any(), "An ally with a full bag fetched the knife (CE itemAdd refuses it past its carry weight).");
            crowded.AbandonCombat();
        });

        check("Combat Control best-weapon button (CE W): the companion lets go of its weapon, takes the best of its bag by best_weapon and reloads it from its bag", () =>
        {
            int number = CritterPrototypeData.Read(Map().Prototypes.Single(pr => pr.Pid == HumanPid)).AiPacket;
            var all = new HashSet<int>(Enumerable.Range(-1, 10));
            var options = new Dictionary<int, PartyMemberOptions> { [HumanPid] = new(HumanPid, all, all, all, all, all, all, all) };
            WorldSession Setup(int bestWeapon, bool ammo, out CarriedItem pistol)
            {
                var packet = new AiPacket("ALLY TEST", number, 50, 0, 0, 100, 0, 0, 1, 0, 0, -1, bestWeapon, AiPacket.OnYourOwn, AiPacket.Closest, 0, -1);
                WorldSession world = World(aiPackets: new Dictionary<int, AiPacket> { [number] = packet }, lightSpear: true, partyMembers: options);
                pistol = Take(world, Gun);
                CarriedItem spear = Take(world, Spear);
                Assert(world.GiveCompanionItem(Ally, pistol, 1) == ItemTakeStatus.Ready && world.GiveCompanionItem(Ally, spear, 1) == ItemTakeStatus.Ready
                    && world.EquipCompanionWeapon(Ally, pistol) == HandStatus.Ready, "Give the ally the empty pistol, in hand, and the spear.");
                if (ammo) Assert(world.GiveCompanionItem(Ally, Take(world, Ammo), 1) == ItemTakeStatus.Ready, "Give the ally the top box (10 rounds).");
                return world;
            }

            WorldSession melee = Setup(bestWeapon: 1, ammo: true, out _);
            Assert(melee.UseCompanionBestWeapon(Ally, new Low()) is { Weapon: { ItemKey: Spear }, RoundsLoaded: 0, Message: 670 }
                && melee.CompanionWeapon(Ally) == new HeldItem(3, Spear), "best_weapon melee takes the spear and answers \"Okay.\" (proto.msg 670).");

            WorldSession ranged = Setup(bestWeapon: 4, ammo: true, out CarriedItem gun);
            Assert(ranged.UseCompanionBestWeapon(Ally, new Low()) is { Weapon: { ItemKey: Gun }, RoundsLoaded: 10, Message: 670 }
                && ranged.CompanionWeapon(Ally) == new HeldItem(3, Gun) && ranged.WeaponLoad(3, gun.Source).Rounds == 10
                && !ranged.CompanionItems(Ally).Any(c => c.Source.Key == Ammo)
                && ranged.Current.Items.Balance(Pot, Ammo) is { Consumed: 1, InCustody: 0 },
                "best_weapon ranged keeps the pistol and loads the 10 rounds of its box, which is used up.");
            var restored = WorldSession.Restore(_ => Map(false, false, true), new[] { 3 }, CheckpointFile.Decode(CheckpointFile.Encode(ranged.Capture("catalog"))), "catalog",
                companionEligible: (map, source) => map.Prefix.Header.MapIndex == 3 && source.Header.Pid == HumanPid && source.Key is Ally or Other);
            Assert(restored.CompanionWeapon(Ally) == new HeldItem(3, Gun) && restored.WeaponLoad(3, gun.Source).Rounds == 10, "The save lost the loaded pistol.");

            WorldSession empty = Setup(bestWeapon: 4, ammo: false, out _);
            Assert(empty.UseCompanionBestWeapon(Ally, new Low()) is { Weapon: null, Message: null } && empty.CompanionWeapon(Ally) == null,
                "With no usable weapon (an empty pistol, no ammunition, a spear its packet refuses) the hand stays empty and it says nothing.");

            WorldSession unlisted = World(lightSpear: true);
            Assert(unlisted.UseCompanionBestWeapon(Ally, new Low()) == null, "A companion party.txt does not list has no Combat Control.");
        });

        check("Combat Control a companion played by its packet puts away its empty gun and wields the spear of its bag; the switch and the load stay after the fight", () =>
        {
            int number = CritterPrototypeData.Read(Map().Prototypes.Single(pr => pr.Pid == HumanPid)).AiPacket;
            var packet = new AiPacket("ALLY TEST", number, 50, 0, 0, 100, 0, 0, 1, 0, 0, -1, 0, AiPacket.OnYourOwn, AiPacket.Closest, 0, -1);
            var packets = new Dictionary<int, AiPacket> { [number] = packet, [7] = packet with { Name = "ANT TEST", Number = 7 } };
            WorldSession world = World(aiPackets: packets, lightSpear: true);
            CarriedItem pistol = Take(world, Gun), spear = Take(world, Spear);
            Assert(world.GiveCompanionItem(Ally, pistol, 1) == ItemTakeStatus.Ready && world.GiveCompanionItem(Ally, spear, 1) == ItemTakeStatus.Ready
                && world.EquipCompanionWeapon(Ally, pistol) == HandStatus.Ready, "Give the ally the empty pistol, in hand, and the spear.");
            world.CompanionsAutomated = true;
            CombatSession fight = Begin(world);
            CombatantState ally = fight.Get(Ally);
            Assert(ally.CarriedWeapons.Count == 2 && ally.HeldItemKey == $"3|{Gun}" && ally.Weapon is { Pid: 8, Rounds: 0 }
                && ally.CarriedWeapons.Single(w => w.ItemKey == $"3|{Spear}").Secondary == null,
                $"The ally's AI does not weigh the two weapons of its bag (or may throw the spear): {string.Join(",", ally.CarriedWeapons.Select(w => w.ItemKey + "/" + (w.Secondary != null)))} held {ally.HeldItemKey} PID {ally.Weapon.Pid} rounds {ally.Weapon.Rounds}.");
            Assert(fight.Execute(CombatActionProposal.EndTurn("player")).Status == CombatActionStatus.Ready && fight.Active == ally, "The ally's turn did not come.");
            CombatAi.TakeTurn(fight);
            Assert(ally.HeldItemKey == $"3|{Spear}" && ally.Weapon.Pid == 7 && ally.WeaponLoads.ContainsKey($"3|{Gun}"),
                $"The ally did not put away the empty pistol and wield the spear ({ally.HeldItemKey}, PID {ally.Weapon.Pid}).");
            for (int guard = 0; !fight.Turn.Over && guard < 40; guard++)
                if (fight.Active!.IsPlayer) fight.Execute(CombatActionProposal.EndTurn("player")); else CombatAi.TakeTurn(fight);
            if (!fight.Turn.Over) fight.Execute(CombatActionProposal.LeaveCombat("player"));
            var applied = world.CommitCombat(fight);
            Assert(applied == CombatCommitStatus.Ready && world.CompanionWeapon(Ally) == new HeldItem(3, Spear)
                && world.WeaponLoad(3, pistol.Source).Rounds == 0 && world.CompanionItems(Ally).Length == 2,
                $"The spear is not the ally's weapon after the fight ({applied}, {world.CompanionWeapon(Ally)}).");
            var restored = CompanionEquipmentRestore(world, stimpak: false, packets, lightSpear: true);
            Assert(restored.CompanionWeapon(Ally) == new HeldItem(3, Spear), "The save lost the ally's switch to the spear.");
            world.CompanionsAutomated = false;
            CombatSession manual = Begin(world, "map3:far-ant");
            Assert(manual.Get(Ally) is { AutoTurns: false, HeldItemKey: null } manualAlly && manualAlly.CarriedWeapons.Count == 0 && manualAlly.Weapon.Pid == 7,
                "Under the player's control (CMP-001) the ally holds the spear and weighs no bag weapons.");
            world.AbandonCombat();
        });

        check("Combat Control a companion played by its packet takes a healing drug from its bag (chem_use 60%) and the unit leaves the bag when the fight applies", () =>
        {
            int number = CritterPrototypeData.Read(Map().Prototypes.Single(pr => pr.Pid == HumanPid)).AiPacket;
            var packet = new AiPacket("ALLY TEST", number, 50, 0, 0, 100, 0, 1, 1, 0, 0, -1, 0, AiPacket.OnYourOwn, AiPacket.Closest, 1, -1);
            // The ant fights with its zclrat packet (7); a plain one serves.
            var packets = new Dictionary<int, AiPacket> { [number] = packet, [7] = packet with { Name = "ANT TEST", Number = 7, ChemUse = 0 } };
            WorldSession world = World(stimpak: true, aiPackets: packets);
            CarriedItem stim = Take(world, Stim);
            Assert(world.GiveCompanionItem(Ally, stim, 1) == ItemTakeStatus.Ready, "Give the ally the Stimpak.");
            world.CompanionsAutomated = true;
            // The far ant lets the dude leave the fight afterwards.
            CombatSession fight = Begin(world, "map3:far-ant");
            CombatantState ally = fight.Get(Ally);
            Assert(ally is { AutoTurns: true } && ally.CarriedDrugs.Single() is { Pid: 40, Quantity: 1 }, "The ally's AI does not see the drug in its bag.");
            ally.HitPoints = 1; // below 60% of its maximum
            int wounded = ally.HitPoints;
            Assert(fight.Execute(CombatActionProposal.EndTurn("player")).Status == CombatActionStatus.Ready && fight.Active == ally, "The ally's turn did not come.");
            CombatAi.TakeTurn(fight);
            Assert(ally.CarriedDrugs.Single().Taken == 1 && ally.HitPoints > wounded, $"The ally did not take its Stimpak below 60% HP (HP {wounded} → {ally.HitPoints}).");
            for (int guard = 0; !fight.Turn.Over && !fight.Active!.IsPlayer && guard < 10; guard++) CombatAi.TakeTurn(fight);
            if (!fight.Turn.Over) fight.Execute(CombatActionProposal.LeaveCombat("player"));
            var applied = world.CommitCombat(fight);
            Assert(applied == CombatCommitStatus.Ready && !world.CompanionItems(Ally).Any(c => c.Source.Key == Stim)
                && world.Current.Items.Balance(Pot, Stim) is { Original: 1, InCustody: 0, Consumed: 1 },
                $"The Stimpak did not leave the ally's bag as a consumed unit ({applied}, {world.Current.Items.Balance(Pot, Stim)}, over {fight.Turn.Over}).");
            var restored = CompanionEquipmentRestore(world, stimpak: true, packets);
            Assert(!restored.CompanionItems(Ally).Any(c => c.Source.Key == Stim), "The save brought the used Stimpak back.");
        });

        check("CMP-001 companion custody validates weight, minimum Strength and ownership before touching hands", () =>
        {
            WorldSession heavy = World(heavy: true);
            CarriedItem tooHeavy = Take(heavy, Gun);
            Assert(heavy.GiveCompanionItem(Ally, tooHeavy, 1) == ItemTakeStatus.OverCapacity && heavy.CompanionItems(Ally).Length == 0
                && heavy.Carried.Single() == tooHeavy, "A refused transfer leaves both inventories unchanged.");

            WorldSession world = World();
            world.JoinCompanionEquipmentTest(Other);
            CarriedItem spear = Take(world, Spear);
            CarriedItem pistol = Take(world, Gun);
            Assert(world.Wield(pistol, Hand.Left, false) == HandStatus.Ready, "Equip the pistol on the player.");
            Assert(world.GiveCompanionItem(Ally, spear, 1) == ItemTakeStatus.Ready
                && world.EquipCompanionWeapon(Ally, spear) == HandStatus.Unsupported, "The ally lacks the spear's minimum Strength.");
            Assert(world.GiveCompanionItem(Ally, pistol, 2) == ItemTakeStatus.InvalidQuantity && world.Held(Hand.Left) != null, "Reject excess units.");
            Assert(world.GiveCompanionItem(Ally, pistol, 1) == ItemTakeStatus.Ready && world.Held(Hand.Left) == null
                && world.Carried.Length == 0 && world.CompanionItems(Ally).Length == 2, "Giving the equipped weapon clears the player's hand.");
            Assert(world.EquipCompanionWeapon(Other, pistol) == HandStatus.NoItem
                && world.EquipCompanionWeapon(Ally, pistol) == HandStatus.Ready
                && world.CompanionWeapon(Ally) == new HeldItem(3, Gun), "Only the owner can equip it.");
            Assert(world.TakeCompanionItem(Other, pistol, 1) == ItemTakeStatus.NoItem
                && world.TakeCompanionItem(Ally, pistol, 1) == ItemTakeStatus.Ready
                && world.CompanionWeapon(Ally) == null && world.Carried.Single() == pistol, "Taking it back clears the ally's hand.");
        });

        check("CMP-001 firing consumes the ally's ammo, saves the magazine to the same weapon and awards no ally kill XP", () =>
        {
            WorldSession world = World();
            CarriedItem pistol = Take(world, Gun), ammo = Take(world, Ammo, 2);
            world.GiveCompanionItem(Ally, pistol, 1);
            Assert(world.EquipCompanionWeapon(Ally, pistol) == HandStatus.Ready, "Equip the ally.");
            CombatSession noAmmo = Begin(world);
            StartAllyTurn(noAmmo);
            Assert(noAmmo.Preview(CombatActionProposal.Reload(Ally)).Status == CombatActionStatus.NoItem,
                "An ally with no ammo cannot borrow player rounds of the right caliber.");
            world.AbandonCombat();

            Assert(world.GiveCompanionItem(Ally, ammo, 1) == ItemTakeStatus.Ready, "Pass the partially filled box.");
            CombatSession abandoned = Begin(world);
            CombatantState abandonedAlly = StartAllyTurn(abandoned);
            Assert(abandoned.Execute(CombatActionProposal.Reload(Ally)).Status == CombatActionStatus.Ready
                && abandonedAlly.Ammunition.Single().Rounds == 0, "The reload empties the box during the fight.");
            world.AbandonCombat();
            Assert(world.CompanionItems(Ally).Single(c => c.Source.Key == Ammo).Quantity == 1
                && world.WeaponLoad(3, pistol.Source).Rounds == 0, "Abandoning preserves the box and empty magazine.");

            CombatSession fight = Begin(world);
            CombatantState ally = StartAllyTurn(fight);
            Assert(ally.Ammunition.Single().Rounds == 10 && fight.Get("player").Ammunition.Single().Rounds == 24
                && !ReferenceEquals(ally.Ammunition.Single(), fight.Get("player").Ammunition.Single()), "Separate pools even for the same item source.");
            Assert(world.TakeCompanionItem(Ally, pistol, 1) == ItemTakeStatus.Busy
                && world.EquipCompanionWeapon(Ally, pistol) == HandStatus.InCombat, "Custody and equipment stay fixed during a fight.");
            Assert(fight.Execute(CombatActionProposal.Reload(Ally)).Events.OfType<WeaponReloaded>().Single().RoundsLoaded == 10,
                "Only the ally's top box reloads the pistol.");
            var shot = fight.Execute(CombatActionProposal.Attack(Ally, Ant));
            Assert(shot.Events.OfType<AttackResolved>().SingleOrDefault() is { Hit: true, AttackerId: Ally }
                && ally.Weapon.Rounds == 9 && fight.Turn.Over, $"The ally shoots and wins ({shot.Status}).");
            Assert(world.CommitCombat(fight) == CombatCommitStatus.Ready && world.Experience == 0
                && world.Defeated.Single().PartyKiller == Ally, "Commit the ally's kill with zero player XP.");
            Assert(world.WeaponLoad(3, pistol.Source).Rounds == 9 && world.CarriedRounds(world.Carried.Single()) == 24
                && world.CompanionItems(Ally).Single().Source.Key == Gun
                && world.Current.Items.Balance(Pot, Ammo) is { Original: 3, Carried: 1, Remaining: 1, Consumed: 1, InCustody: 0 },
                "The empty box is consumed from the ally custody and the loaded gun keeps nine rounds.");
            Assert(world.CommitCombat(fight) == CombatCommitStatus.InvalidFight, "The same outcome cannot be applied twice.");
            CombatSession next = Begin(world, "map3:far-ant");
            Assert(next.Get(Ally).Weapon is { Pid: 8, Rounds: 9 } && next.Get(Ally).Ammunition.Count == 0,
                "A new fight uses the committed magazine and box quantities.");
            world.AbandonCombat();
            Assert(world.TakeCompanionItem(Ally, pistol, 1) == ItemTakeStatus.Ready
                && world.Wield(pistol, Hand.Left, false) == HandStatus.Ready && world.PlayerWeapon().Rounds == 9,
                "A loaded gun retains its own magazine on transfer.");
        });

        check("CMP-001 transfers merge partial ammo boxes and an abandoned shot leaves custody intact", () =>
        {
            WorldSession world = World();
            CarriedItem pistol = Take(world, Gun), ammo = Take(world, Ammo, 2);
            world.GiveCompanionItem(Ally, ammo, 1);
            world.Wield(pistol, Hand.Left, false);
            Assert(world.Reload(Hand.Left, false) == ReloadStatus.Ready && world.CarriedRounds(world.Carried.Single(c => c.Source.Key == Ammo)) == 12,
                "The player uses twelve of its own twenty-four.");
            Assert(world.GiveCompanionItem(Ally, ammo, 1) == ItemTakeStatus.Ready
                && world.GiveCompanionItem(Ally, pistol, 1) == ItemTakeStatus.Ready
                && world.EquipCompanionWeapon(Ally, pistol) == HandStatus.Ready, "Merge the two partial boxes and transfer the loaded pistol.");
            Assert(world.CompanionItems(Ally).Single(c => c.Source.Key == Ammo).Quantity == 1
                && world.Current.Items.Balance(Pot, Ammo) is { Carried: 0, InCustody: 1, Consumed: 1 }, "One box holds the remaining 22 rounds.");
            CombatSession fight = Begin(world);
            CombatantState ally = StartAllyTurn(fight);
            Assert(ally.Ammunition.Single().Rounds == 22 && ally.Weapon.Rounds == 12, "The ally receives all the rounds.");
            var shot = fight.Execute(CombatActionProposal.Attack(Ally, Ant));
            Assert(shot.Status == CombatActionStatus.Ready && fight.Turn.Over && ally.Weapon.Rounds == 11, "Spend a round in the fight.");
            world.AbandonCombat();
            Assert(world.CommitCombat(fight) == CombatCommitStatus.InvalidFight && world.WeaponLoad(3, pistol.Source).Rounds == 12,
                "Abandoning the fight discards the ally's shot.");
            Assert(world.TakeCompanionItem(Ally, ammo, 1) == ItemTakeStatus.Ready
                && world.CarriedRounds(world.Carried.Single(c => c.Source.Key == Ammo)) == 22, "Returning the box preserves its partial load.");
        });

        check("CMP-001 a fallen companion keeps their equipment available to recover at the corpse", () =>
        {
            WorldSession world = World();
            CarriedItem pistol = Take(world, Gun), ammo = Take(world, Ammo, 2);
            world.Wield(pistol, Hand.Left, false);
            Assert(world.Reload(Hand.Left, false) == ReloadStatus.Ready, "Load the pistol before passing it to the ally.");
            world.GiveCompanionItem(Ally, pistol, 1);
            world.GiveCompanionItem(Ally, ammo, 1);
            world.EquipCompanionWeapon(Ally, pistol);
            CombatSession fight = Begin(world);
            CombatantState ally = fight.Get(Ally);
            fight.ApplyExplosion(ally.Hex, 0, 50, 50);
            fight.ApplyExplosion(fight.Get(Ant).Hex, 0, 50, 50);
            Assert(!ally.Alive && world.CommitCombat(fight) == CombatCommitStatus.Ready, "The ally fell while the player won.");
            world = Restore(CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))));
            world.Current.Travel.Arrive(world.Location with { Hex = 22200 });
            Assert(world.TakeCompanionItem(Ally, pistol, 1) == ItemTakeStatus.Unavailable, "Recovery requires the player to be at the corpse.");
            world.Current.Travel.Arrive(world.Location with { Hex = ally.Hex });
            Assert(world.CompanionItems(Ally).Length == 2
                && world.TakeCompanionItem(Ally, pistol, 1) == ItemTakeStatus.Ready
                && world.WeaponLoad(3, pistol.Source).Rounds == 12, "Recover the weapon with its magazine.");
            Assert(world.TakeCompanionItem(Ally, ammo, 1) == ItemTakeStatus.Ready
                && world.CarriedRounds(world.Carried.Single(c => c.Source.Key == Ammo)) == 22
                && world.CompanionItems(Ally).Length == 0, "Recover the spare rounds once.");
        });

        check("CMP-001 checkpoint restores companion custody, rounds, magazine and zero-XP kills", () =>
        {
            WorldSession world = World();
            CarriedItem pistol = Take(world, Gun), ammo = Take(world, Ammo, 3);
            Assert(world.GiveCompanionItem(Ally, pistol, 1) == ItemTakeStatus.Ready
                && world.GiveCompanionItem(Ally, ammo, 2) == ItemTakeStatus.Ready
                && world.EquipCompanionWeapon(Ally, pistol) == HandStatus.Ready, "Set up companion gear and split a source stack.");

            CombatSession fight = Begin(world);
            StartAllyTurn(fight);
            Assert(fight.Execute(CombatActionProposal.Reload(Ally)).Status == CombatActionStatus.Ready
                && fight.Execute(CombatActionProposal.Attack(Ally, Ant)).Status == CombatActionStatus.Ready
                && world.CommitCombat(fight) == CombatCommitStatus.Ready, "Reload, shoot and commit the fight.");

            byte[] first = CheckpointFile.Encode(world.Capture("catalog"));
            WorldCheckpoint checkpoint = CheckpointFile.Decode(first);
            WorldSession restored = Restore(checkpoint);
            Assert(first.SequenceEqual(CheckpointFile.Encode(restored.Capture("catalog"))), "The same checkpoint is captured after restoration.");
            Assert(restored.CompanionItems(Ally).Length == 2 && restored.CompanionWeapon(Ally) == new HeldItem(3, Gun)
                && restored.CarriedRounds(restored.Carried.Single()) == 24
                && restored.Current.Items.Balance(Pot, Ammo) is { Original: 3, InCustody: 1, Carried: 1, Consumed: 1 }
                && restored.Experience == 0 && restored.Defeated.Single().PartyKiller == Ally,
                "The restored world keeps the same custody, player rounds and kill attribution.");
            CombatSession next = Begin(restored, "map3:far-ant");
            Assert(next.Get(Ally).Weapon.Rounds == 11 && next.Get(Ally).Ammunition.Single().Rounds == 22
                && next.Get("player").Ammunition.Single().Rounds == 24, "Another fight opens with the saved equipment and separate ammo.");
            restored.AbandonCombat();
            Assert(restored.TakeCompanionItem(Ally, pistol, 1) == ItemTakeStatus.Ready
                && restored.WeaponLoad(3, pistol.Source).Rounds == 11, "Returning the weapon keeps its saved magazine.");
        });

        check("CMP-001 checkpoint rejects unknown companions, forged equipment and inconsistent ammo custody", () =>
        {
            WorldSession world = World();
            CarriedItem pistol = Take(world, Gun), ammo = Take(world, Ammo, 2);
            world.GiveCompanionItem(Ally, pistol, 1);
            world.GiveCompanionItem(Ally, ammo, 1);
            world.EquipCompanionWeapon(Ally, pistol);
            WorldCheckpoint checkpoint = world.Capture("catalog");
            SavedCompanionEquipment ally = checkpoint.Companions!.Single();
            SavedCompanionAmmo box = ally.Ammo!.Single();
            SavedArea area = checkpoint.Areas.Single();
            var altered = new[]
            {
                checkpoint with { Companions = null },
                checkpoint with { Companions = Array.Empty<SavedCompanionEquipment>() },
                checkpoint with { Companions = new[] { ally, ally } },
                checkpoint with { Companions = new[] { ally with { Key = Ant } } },
                checkpoint with { Companions = new[] { ally with { Weapon = new HeldItem(3, Ammo) } } },
                checkpoint with { Companions = new[] { ally with { Weapon = new HeldItem(126, Gun) } } },
                checkpoint with { Companions = new[] { ally with { Ammo = null } } },
                checkpoint with { Companions = new[] { ally with { Ammo = new[] { box with { Rounds = 0 } } } } },
                checkpoint with { Companions = new[] { ally with { Ammo = new[] { box with { Rounds = 24 } } } } },
                checkpoint with { Companions = new[] { ally with { Ammo = new[] { box with { Rounds = 25 } } } } },
                checkpoint with { Companions = new[] { ally with { Ammo = new[] { box with { Source = new HeldItem(3, Gun) } } } } },
                checkpoint with { Areas = new[] { area with { Stored = null } } },
                checkpoint with { Areas = new[] { area with
                    { Stored = area.Stored!.Select(item => item with { DestinationOwnerKey = $"party:{Other}" }).ToArray() } } },
            };
            foreach (WorldCheckpoint invalid in altered) Reject(() => Restore(CheckpointFile.Decode(CheckpointFile.Encode(invalid))));
            Reject(() => WorldSession.Restore(_ => Map(), new[] { 3 }, checkpoint, "catalog"));
            Assert(world.CompanionItems(Ally).Length == 2 && world.WeaponLoad(3, pistol.Source).Rounds == 0,
                "Rejected restores leave the original world intact.");

            WorldSession heavy = World(heavy: true);
            Take(heavy, Gun);
            WorldCheckpoint heavySave = heavy.Capture("catalog");
            Assert(Restore(heavySave, heavy: true).Carried.Single().Source.Key == Gun, "The player can carry the heavier pistol.");
            Reject(() => Restore(heavySave with
            {
                Areas = new[] { heavySave.Areas.Single() with { Stored = new[] { new StoredItem(Pot, Gun, 1, 3, $"party:{Ally}") } } },
                Companions = new[] { heavySave.Companions!.Single() with { Weapon = new HeldItem(3, Gun) } },
            }, heavy: true));
        });
    }

    private sealed class Low : ICombatRandom
    {
        public int Between(int min, int max) => min;
    }
}
