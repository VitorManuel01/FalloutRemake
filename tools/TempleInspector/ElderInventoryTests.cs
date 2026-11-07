using System.Buffers.Binary;
using System.Text.Json.Nodes;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

internal static class ElderInventoryTests
{
    internal static Prototype RewardPrototype(int pid)
    {
        bool flask = pid == ArroyoElderQuestProfile.FlaskPid;
        byte[] raw = new byte[69];
        BinaryPrimitives.WriteInt32BigEndian(raw.AsSpan(44), flask ? 2 : 0);
        BinaryPrimitives.WriteInt32BigEndian(raw.AsSpan(52), flask ? 117440676 : 117440552);
        return new(pid, 0, 5, flask ? 41 : 3, -1,
            new($"proto/items/{pid:D8}.pro", "synthetic audited reward fixture", raw.Length,
                flask ? ArroyoElderQuestProfile.FlaskPrototypeHash : ArroyoElderQuestProfile.CapsPrototypeHash), raw);
    }

    internal static MapDocument Enrich(MapDocument village)
    {
        var profile = new ArroyoElderQuestProfile(village.Source.Sha256 == ArroyoRewardProfile.RpuMapHash);
        var layers = village.ObjectLayers.Select(l => l with { Objects = l.Objects.Select(o =>
        {
            if (o.Key != profile.ActorKey) return o;
            var caps = o with { Key = profile.CapsItemKey, Offset = profile.IsRpu ? 232940 : ArroyoElderQuestProfile.ElderCapsOffset,
                Header = o.Header with { Id = 322, Tile = -1, Pid = 41, Fid = 3, Flags = 8, Sid = -1, ScriptIndex = -1 },
                Subtype = 5, InventoryCount = 0, Inventory = Array.Empty<InventoryEntry>() };
            return o with { InventoryCount = 1, Inventory = new[] { new InventoryEntry(0, 152, caps) } };
        }).ToArray() }).ToArray();
        return village with { ObjectLayers = layers, Prototypes = village.Prototypes.Where(p => p.Pid is not (41 or 267))
            .Concat(new[] { RewardPrototype(41), RewardPrototype(267) }).ToArray() };
    }

    private static WorldSession Fresh() => ArroyoElderStateTests.SessionFixture().World;
    private static WorldSession Restore(WorldSession source, WorldCheckpoint saved, Func<MapDocument, MapDocument>? changeVillage = null,
        Func<int, Prototype>? runtimePrototype = null)
    {
        var maps = source.Areas.ToDictionary(a => a.Map.Prefix.Header.MapIndex, a => a.Map);
        MapDocument Load(int id) => id == 4 && changeVillage != null ? changeVillage(maps[id]) : maps.GetValueOrDefault(id) ?? WorldTests.Map(id, 3);
        var (_, temple, _) = WorldTempleSpeechTests.Fixture();
        return WorldSession.Restore(Load, new[] { 3, 4, 126 }, saved, "catalog", runtimePrototype: runtimePrototype,
            templeProfile: _ => temple, arroyoProfile: map => new ArroyoRewardProfile(map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash),
            elderProfile: map => new ArroyoElderStateProfile(map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash));
    }

    private static void Grant(WorldSession world) => world.CommitElderQuestDialogue(world.Current.Map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash
        ? new[] { 10960, 16468 } : new[] { 11836, 17934 });
    private static int Quantity(WorldSession world, int pid) => world.Carried.Where(c => c.Source.Header.Pid == pid).Sum(c => c.Quantity);
    private static WorldSession FillCapacity(WorldSession source, WorldCheckpoint saved, int free=0)
    {
        var cargo = ItemTransferTests.Map();
        var world = Restore(source, saved, map =>
        {
            var prototypes = cargo.Prototypes.Select(p =>
            {
                byte[] raw = p.RawBytes.ToArray();
                if (p.Pid == 49) BinaryPrimitives.WriteInt32BigEndian(raw.AsSpan(44), source.CarryCapacity-free);
                return p with { RawBytes = raw };
            });
            return map with {
                ObjectLayers = map.ObjectLayers.Select(l => l.Elevation == 0 ? l with { Objects = l.Objects.Concat(cargo.ObjectLayers[0].Objects).ToArray() } : l).ToArray(),
                Prototypes = map.Prototypes.Where(p => p.Pid is not (49 or 243)).Concat(prototypes).ToArray() };
        });
        ActorLocation original = world.Location;
        var nav = world.Current.Doors.Navigation(0);
        int near = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(20500, d)!.Value).First(h => nav.Walkable(h) && !nav.IsExit(h));
        world.Current.Travel.Arrive(new(4, 0, near, 0));
        Assert(world.TakeItem("owner", "item", 1, false) == ItemTakeStatus.Ready && world.CarriedWeight == world.CarryCapacity-free);
        world.Current.Travel.Arrive(original);
        return world;
    }
    private static void ReturnCargo(WorldSession world)
    {
        var original=world.Location;
        var nav=world.Current.Doors.Navigation(0);
        int near=Enumerable.Range(0,6).Select(d=>FalloutGrid.Neighbor(20500,d)!.Value).First(h=>nav.Walkable(h) && !nav.IsExit(h));
        world.Current.Travel.Arrive(new(4,0,near,0));
        Assert(world.ReturnAllItems(4,"owner",false)==ItemTakeStatus.Ready);
        world.Current.Travel.Arrive(original);
    }
    private static void Assert(bool value) { if (!value) throw new InvalidDataException("Elder inventory assertion failed."); }
    private static void Reject(Action action)
    { try { action(); } catch (InvalidDataException) { return; } throw new InvalidDataException("Invalid elder inventory was accepted."); }

    public static void Run(Action<string, Action> check)
    {
        check("Elder Node015 delivers source Caps and one explicitly created flask atomically without changing original records", () =>
        {
            var world = Fresh(); var profile = new ArroyoElderQuestProfile();
            var original = world.Current.Map; var owner = original.ObjectLayers.SelectMany(l => l.Objects).Single(o => o.Key == profile.ActorKey);
            Grant(world);
            Assert(world.ElderItemsDelivered && !world.ElderItemsPending && Quantity(world, 41) == 152 && Quantity(world, 267) == 1 && world.CarriedWeight == 2);
            Assert(world.Current.Items.Contents(owner.Key).Single(c => c.Source.Header.Pid == 41).Quantity == 0
                && owner.Inventory.Single().Quantity == 152 && world.Current.Map == original);
            var caps = world.Carried.Single(c => c.Source.Header.Pid == 41);
            var flask = world.Carried.Single(c => c.Source.Header.Pid == 267);
            Assert(caps.Source == owner.Inventory.Single().Object && flask.Source.Key.StartsWith("grant:elder:")
                && flask.Source.Offset == -1 && flask.Source.Header.Id == -1 && flask.Source.RecordLength == 0);
            Assert(world.Current.Items.Capture().Length == 0 && world.Capture("catalog").ElderInventory == new SavedElderInventory(true));
            Reject(() => Grant(world)); Assert(Quantity(world, 41) == 152 && Quantity(world, 267) == 1);
        });
        check("Elder reminder never duplicates delivered items across repeated checkpoints", () =>
        {
            var world = Fresh(); Grant(world);
            world.CommitElderQuestRepeatDialogue(new[] { 13974, 15826 });
            for (int i = 0; i < 2; i++)
            {
                var saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
                world = Restore(world, saved);
                Assert(saved.Version == 14 && world.ElderItemsDelivered && Quantity(world, 41) == 152 && Quantity(world, 267) == 1 && world.CarriedWeight == 2);
                Assert(world.ClaimElderItems() == ItemTakeStatus.Unavailable);
            }
        });
        check("Legacy projected Elder rewards remain pending until explicit weighted collection and are then delivered once", () =>
        {
            foreach (int version in new[] {10,11,12,13})
            {
            var source = Fresh(); Grant(source);
            var current=source.Capture("catalog");
            var legacy = current with { Version = version, Profile = "neutral-v"+version, ElderInventory = null,
                Character=version<12 ? null : current.Character, Duel=version<12 ? null : current.Duel,
                Skills=version<13 ? null : current.Skills,
                Areas=current.Areas.Select(a=>version<11 ? a with {Consumed=null} : a).ToArray() };
            var world = Restore(source, legacy);
            Assert(world.ElderItemsPending && !world.ElderItemsDelivered && world.CarriedCount == 0);
            world = Restore(world, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))));
            Assert(world.ElderItemsPending && world.ClaimElderItems(true) == ItemTakeStatus.Busy && world.CarriedCount == 0);
            Assert(world.ClaimElderItems() == ItemTakeStatus.Ready && world.ElderItemsDelivered && Quantity(world, 41) == 152 && Quantity(world, 267) == 1);
            Assert(world.ClaimElderItems() == ItemTakeStatus.Unavailable);
            }
        });
        check("Elder receipt rejects deletion forgery source duplication and downgrade without manufacturing a second grant", () =>
        {
            var world = Fresh(); Grant(world); var saved = world.Capture("catalog");
            Reject(() => Restore(world, saved with { ElderInventory = null }));
            Reject(() => Restore(world, saved with { Version = 13, Profile = "neutral-v13" }));
            Reject(() => Restore(world, saved with { Elder = null }));
            var caps = world.Carried.Single(c => c.Source.Header.Pid == 41);
            Reject(() => Restore(world, saved with { Areas = saved.Areas.Select(a => a.Map == 4
                ? a with { Taken = new[] { new TakenItem(caps.OwnerKey, caps.Source.Key, 152) } } : a).ToArray() }));
            var json = JsonNode.Parse(CheckpointFile.Encode(saved))!.AsObject(); json.Remove("ElderInventory");
            Reject(() => CheckpointFile.Decode(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString())));
            json = JsonNode.Parse(CheckpointFile.Encode(saved))!.AsObject(); json["ElderInventory"] = new JsonObject();
            Reject(() => CheckpointFile.Decode(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString())));
        });
        check("Elder grants participate in Temple chest custody without returning them to a living or dead NPC", () =>
        {
            var world = Fresh(); Grant(world); var area = world.Current;
            var caps = world.Carried.Single(c => c.Source.Header.Pid == 41); var flask = world.Carried.Single(c => c.Source.Header.Pid == 267);
            area.Items.CorpseHex = _ => 18915;
            Assert(world.CanReturnItem(4, caps.OwnerKey, caps.Source.Key, 1, false) == ItemTakeStatus.Unavailable
                && world.CanReturnAllItems(4, caps.OwnerKey, false) == ItemTakeStatus.Unavailable);
            var custody = area.Items.DepositAll(); Assert(custody.Sum(c => c.Quantity) == 153 && world.CarriedCount == 0);
            var clone = new ItemTransferSession(area.Map);
            clone.GrantElderItems(caps.OwnerKey, caps.Source, flask.Source, RewardPrototype(41), RewardPrototype(267));
            clone.RestoreCustody(custody);
            Assert(clone.Carried.Length == 0 && clone.ReleaseCustody() == 153 && clone.Carried.Sum(c => c.Quantity) == 153);
            Assert(area.Items.ReleaseCustody() == 153 && world.CarriedWeight == 2);
        });
        check("Elder flask PRO can come from runtime data rather than a MAP dependency", () =>
        {
            var source = Fresh();
            var world = Restore(source, source.Capture("catalog"), map => map with { Prototypes = map.Prototypes.Where(p => p.Pid != 267).ToArray() }, RewardPrototype);
            Grant(world);
            var flask = world.Carried.Single(c => c.Source.Header.Pid == 267);
            Assert(world.CarriedWeight == 2 && world.InventoryPrototype(4, flask.Source)?.InventoryFid == 117440676);
            world = Restore(world, world.Capture("catalog"), runtimePrototype: RewardPrototype);
            Assert(Quantity(world, 267) == 1 && world.CarriedWeight == 2);
        });
        check("Elder missing reward infrastructure refuses the whole dialogue commit without partial flags or items", () =>
        {
            var source = Fresh();
            foreach (bool removeCaps in new[] { false, true })
            {
                var world = Restore(source, source.Capture("catalog"), map => map with
                { Prototypes = map.Prototypes.Where(p => p.Pid != (removeCaps ? 41 : 267)).ToArray() });
                byte[] before = CheckpointFile.Encode(world.Capture("catalog"));
                Reject(() => Grant(world));
                Assert(before.SequenceEqual(CheckpointFile.Encode(world.Capture("catalog"))) && world.CarriedCount == 0 && !world.ElderQuestGranted);
            }
        });
        check("Overweight Node015 refuses both items and all quest effects atomically then permits an exact-capacity grant", () =>
        {
            var source = Fresh(); var world = FillCapacity(source, source.Capture("catalog"));
            byte[] before = CheckpointFile.Encode(world.Capture("catalog"));
            Reject(() => Grant(world));
            Assert(before.SequenceEqual(CheckpointFile.Encode(world.Capture("catalog"))) && !world.ElderQuestGranted
                && Quantity(world, 41) == 0 && Quantity(world, 267) == 0);
            // Leave exactly the flask's 2 pounds of room; the Caps weigh zero.
            world=FillCapacity(source,source.Capture("catalog"),free:2);
            Grant(world); Assert(world.ElderItemsDelivered && world.CarriedWeight == world.CarryCapacity);
        });
        check("Legacy pending reward stays pending under excess weight and can be collected once after freeing capacity", () =>
        {
            var source = Fresh(); Grant(source);
            var legacy = source.Capture("catalog") with { Version = 13, Profile = "neutral-v13", ElderInventory = null };
            var world = FillCapacity(source, legacy); byte[] before = CheckpointFile.Encode(world.Capture("catalog"));
            Assert(world.ClaimElderItems() == ItemTakeStatus.OverCapacity && world.ElderItemsPending
                && before.SequenceEqual(CheckpointFile.Encode(world.Capture("catalog")))) ;
            ReturnCargo(world);
            Assert(world.ClaimElderItems() == ItemTakeStatus.Ready && !world.ElderItemsPending && Quantity(world, 41) == 152 && Quantity(world, 267) == 1);
        });
        check("RPU Elder reward keeps its own inventory identities and profile across inactive-map saves and reload", () =>
        {
            var world=ArroyoElderStateTests.SessionFixture(isRpu:true).World;
            Grant(world);
            var caps=world.Carried.Single(c=>c.Source.Header.Pid==41);
            Assert(caps.Source.Key==ArroyoRewardProfile.RpuMapHash+":232940");
            world.Current.Travel.Arrive(new(4,0,20517,0));
            Assert(world.UseExit(false).Status==ExitStatus.Ready && world.CurrentMap==3);
            var saved=CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            world=Restore(world,saved);
            Assert(world.CurrentMap==3 && world.ElderItemsDelivered && world.ElderQuestGranted
                && world.ElderQuestState!.Profile==new ArroyoElderQuestProfile(true).Fingerprint
                && Quantity(world,41)==152 && Quantity(world,267)==1 && world.CarriedWeight==2);
        });
        check("Elder Node015 first accepted during a repeat talk delivers exactly one inventory grant", () =>
        {
            var world=Fresh();
            world.CommitElderQuestDialogue(new[] {11868,16348});
            Assert(!world.ElderQuestGranted && !world.ElderItemsDelivered && world.CarriedCount==0);
            world.CommitElderQuestRepeatDialogue(new[] {13870,17934});
            Assert(world.ElderItemsDelivered && Quantity(world,41)==152 && Quantity(world,267)==1);
            world=Restore(world,world.Capture("catalog"));
            Assert(world.ElderQuestRepeatDialogue!=null && world.ElderItemsDelivered && world.CarriedWeight==2);
        });
    }
}
