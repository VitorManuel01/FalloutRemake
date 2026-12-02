using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed record StoredItem([property: JsonRequired] string OwnerKey, [property: JsonRequired] string ItemKey,
    [property: JsonRequired] int Quantity, [property: JsonRequired] int DestinationMap, [property: JsonRequired] string DestinationOwnerKey);

public sealed partial class ItemTransferSession
{
    private readonly List<StoredItem> _stored = new();
    internal StoredItem[] Stored => _stored.OrderBy(s => s.ItemKey, StringComparer.Ordinal).ThenBy(s => s.DestinationMap)
        .ThenBy(s => s.DestinationOwnerKey, StringComparer.Ordinal).ToArray();
    internal int StoredQuantity(string key) => checked((int)_stored.Where(s => s.ItemKey == key).Sum(s => (long)s.Quantity));
    internal MapObject? Source(string owner, string key) => _grants.TryGetValue(key, out var grant) && grant.OwnerKey == owner ? grant.Source
        : _owners.GetValueOrDefault(owner)?.Inventory.FirstOrDefault(e => e.Object.Key == key)?.Object;
    internal ItemTakeStatus AccessContainer(string key, ActorLocation actor, HexNavigation navigation, bool moving)
    {
        ItemTakeStatus status = ContainerStatus(key);
        return status != ItemTakeStatus.Ready ? status : InteractionStatus(_owners[key], actor, navigation, moving);
    }
    internal void Store(string owner, string key, int quantity, int map, string destination, int discarded = 0)
    {
        if (quantity <= 0 || discarded < 0 || discarded > quantity
            || _taken.GetValueOrDefault(key)?.OwnerKey != owner || CarriedQuantity(key) < quantity)
            throw new InvalidDataException("Invalid container deposit allocation.");
        int index = _stored.FindIndex(s => s.ItemKey == key && s.DestinationMap == map && s.DestinationOwnerKey == destination);
        int kept = quantity - discarded;
        if (index < 0 && kept > 0) _stored.Add(new(owner, key, kept, map, destination));
        if (index >= 0) _stored[index] = _stored[index] with { Quantity = checked(_stored[index].Quantity + kept) };
        DiscardStoredUnits(owner, key, discarded);
        Revision++;
    }
    internal void Retrieve(StoredItem row, int quantity, int discarded = 0)
    {
        int index = _stored.IndexOf(row);
        if (index < 0 || quantity <= 0 || quantity > row.Quantity || discarded < 0 || discarded > quantity)
            throw new InvalidDataException("Stale stored item transfer.");
        if (quantity == row.Quantity) _stored.RemoveAt(index); else _stored[index] = row with { Quantity = row.Quantity - quantity };
        DiscardStoredUnits(row.OwnerKey, row.ItemKey, discarded);
        Revision++;
    }

    // Empty ammunition boxes disappear when their rounds are merged or loaded into a weapon.
    private void DiscardStoredUnits(string owner, string key, int quantity)
    {
        if (quantity > 0)
            _consumed[key] = new(owner, key, quantity + (_consumed.GetValueOrDefault(key)?.Quantity ?? 0));
    }
    internal void RestoreStored(StoredItem[] rows, Func<StoredItem, bool> destinationValid)
    {
        if (rows.Length == 0 || rows.Length > MaxUses || _stored.Count != 0) throw new InvalidDataException("Invalid stored item ledger.");
        var identities = new HashSet<(string, int, string)>();
        var quantities = new Dictionary<string, long>();
        foreach (var row in rows)
        {
            if (row?.OwnerKey == null || row.ItemKey == null || row.DestinationOwnerKey == null || row.Quantity <= 0
                || _taken.GetValueOrDefault(row.ItemKey)?.OwnerKey != row.OwnerKey || Source(row.OwnerKey, row.ItemKey) == null
                || !destinationValid(row) || !identities.Add((row.ItemKey, row.DestinationMap, row.DestinationOwnerKey)))
                throw new InvalidDataException("Stored item identity or destination is invalid.");
            quantities[row.ItemKey] = quantities.GetValueOrDefault(row.ItemKey) + row.Quantity;
            if (quantities[row.ItemKey] > CarriedQuantity(row.ItemKey)) throw new InvalidDataException("Stored allocations exceed carried source units.");
        }
        _stored.AddRange(rows); Revision++;
    }
}

public sealed partial class WorldSession
{
    private string StoredKey(int map, StoredItem row) => $"stored:{map}:{row.DestinationOwnerKey}:{row.ItemKey}";
    private (WorldArea Area, StoredItem Row)? StoredAt(string owner, string key)
    {
        foreach (var area in Areas) foreach (var row in area.Items.Stored)
            if (StoredWith(owner, row) && StoredKey(area.Map.Prefix.Header.MapIndex, row) == key) return (area, row);
        return null;
    }
    // KLA-001: goods sold to a Klamath merchant's box lie in its corpse once it dies (and no longer in the box).
    private bool StoredWith(string owner, StoredItem row) => row.DestinationMap == CurrentMap
        && (row.DestinationOwnerKey == Current.Items.DeadMerchantBox(owner)
            || row.DestinationOwnerKey == owner && !Current.Items.IsDeadMerchantBox(owner));
    public ContainerItem[] ContainerContents(string owner) => Current.Items.Contents(owner).Select(i => i with { SourceMap = CurrentMap })
        .Concat(Areas.SelectMany(a => a.Items.Stored.Where(s => StoredWith(owner, s))
            .Select(s => new ContainerItem(a.Items.Source(s.OwnerKey, s.ItemKey)!, s.Quantity, a.Map.Prefix.Header.MapIndex, StoredKey(a.Map.Prefix.Header.MapIndex, s)))))
        .ToArray();

    /// <summary>Fast check for whether <paramref name="owner"/> currently holds any item with Quantity > 0.</summary>
    public bool HasContainerLoot(string owner)
    {
        foreach (ContainerItem item in Current.Items.Contents(owner))
            if (item.Quantity > 0) return true;
        foreach (WorldArea area in Areas)
        {
            StoredItem[] stored = area.Items.Stored;
            for (int i = 0; i < stored.Length; i++)
                if (StoredWith(owner, stored[i]) && stored[i].Quantity > 0)
                    return true;
        }
        return false;
    }
    private bool ValidStorageDestination(int map, string owner) => _areas.TryGetValue(map, out var area)
        && !area.Items.IsBody(owner) && area.Items.ContainerStatus(owner) == ItemTakeStatus.Ready;
    public ItemTakeStatus CanDepositItem(CarriedItem item, string owner, int quantity, bool moving)
    {
        if (_activeFight != null) return ItemTakeStatus.Busy;
        ItemTakeStatus access = Current.Items.AccessContainer(owner, Location, Current.Doors.Navigation(Location.Elevation), moving);
        if (access != ItemTakeStatus.Ready) return access;
        if (!ValidStorageDestination(CurrentMap, owner)) return ItemTakeStatus.Unavailable;
        var actual = Carried.FirstOrDefault(i => i.Map == item.Map && i.OwnerKey == item.OwnerKey && i.Source.Key == item.Source.Key);
        if (actual == null) return ItemTakeStatus.NoItem;
        if (quantity <= 0 || quantity > actual.Quantity) return ItemTakeStatus.InvalidQuantity;
        if (actual.Map == CurrentMap && actual.OwnerKey == owner) return CanReturnItem(actual.Map, owner, actual.Source.Key, quantity, moving);
        // Stored ammo boxes are full; leave the pool's one partially used box carried.
        if (_ammoDeficits.GetValueOrDefault((actual.Map, actual.Source.Key)).Player != 0 && quantity == actual.Quantity) return ItemTakeStatus.Unsupported;
        if (_areas[actual.Map].Items.Stored.Length >= ItemTransferSession.MaxUses) return ItemTakeStatus.Unsupported;
        return ItemTakeStatus.Ready;
    }
    public ItemTakeStatus DepositItem(CarriedItem item, string owner, int quantity, bool moving)
    {
        ItemTakeStatus status = CanDepositItem(item, owner, quantity, moving);
        if (status != ItemTakeStatus.Ready) return status;
        if (item.Map == CurrentMap && item.OwnerKey == owner) return ReturnItem(item.Map, owner, item.Source.Key, quantity, moving);
        _areas[item.Map].Items.Store(item.OwnerKey, item.Source.Key, quantity, CurrentMap, owner); return ItemTakeStatus.Ready;
    }
    private ItemTakeStatus CanRetrieveStored(string owner, string key, int quantity, bool moving)
    {
        if (_activeFight != null) return ItemTakeStatus.Busy;
        ItemTakeStatus access = Current.Items.AccessContainer(owner, Location, Current.Doors.Navigation(Location.Elevation), moving);
        if (access != ItemTakeStatus.Ready) return access;
        if (StoredAt(owner, key) is not { } source) return ItemTakeStatus.NoItem;
        if (quantity <= 0 || quantity > source.Row.Quantity) return ItemTakeStatus.InvalidQuantity;
        long? weight = UnitWeight(source.Area.Map.Prefix.Header.MapIndex, source.Area.Items.Source(source.Row.OwnerKey, source.Row.ItemKey)!), carried = CarriedWeight;
        return !weight.HasValue || !carried.HasValue ? ItemTakeStatus.WeightUnavailable
            : carried.Value > CarryCapacity || weight.Value * quantity > CarryCapacity - carried.Value ? ItemTakeStatus.OverCapacity : ItemTakeStatus.Ready;
    }
    private void RestoreStorage(WorldCheckpoint checkpoint)
    {
        foreach (var area in checkpoint.Areas.Where(a => a.Stored != null))
        {
            var items = _areas[area.Map].Items;
            items.RestoreStored(area.Stored!, row =>
            {
                bool npc = PlantDestination(row.DestinationMap, row.DestinationOwnerKey)
                    || RpuBarterDestination(row.DestinationMap, row.DestinationOwnerKey)
                    || KlamathBoxDestination(row.DestinationMap, row.DestinationOwnerKey);
                bool sameOwner = row.DestinationMap == area.Map && row.DestinationOwnerKey == row.OwnerKey;
                return (npc || CompanionStorageDestination(row.DestinationMap, row.DestinationOwnerKey)
                    || ValidStorageDestination(row.DestinationMap, row.DestinationOwnerKey) || CritterPickupDestination(row.DestinationMap, row.DestinationOwnerKey))
                    && (!sameOwner || npc && items.IsGrant(row.ItemKey));
            });
        }
    }
    private bool HasStoredIn(string owner) => Areas.Any(a => a.Items.Stored.Any(s => s.DestinationMap == CurrentMap && s.DestinationOwnerKey == owner));
    private ItemTakeStatus CanTakeAllWithStorage(string owner, bool moving)
    {
        if (_activeFight != null) return ItemTakeStatus.Busy;
        ItemTakeStatus native = Current.Items.CanTakeAll(owner, Location, Current.Doors.Navigation(Location.Elevation), moving);
        if (native is not (ItemTakeStatus.Ready or ItemTakeStatus.Empty)) return native;
        foreach (var line in ContainerContents(owner).Where(l => l.TransferKey != null))
        {
            ItemTakeStatus status = CanRetrieveStored(owner, line.Key, line.Quantity, moving);
            if (status != ItemTakeStatus.Ready) return status;
        }
        long? weight = CarryWeight.Total(ContainerContents(owner).Where(l => l.Quantity > 0).Select(l => (UnitWeight(l.SourceMap!.Value, l.Source), l.Quantity)));
        long? carried = CarriedWeight;
        return !weight.HasValue || !carried.HasValue ? ItemTakeStatus.WeightUnavailable
            : carried.Value > CarryCapacity || weight.Value > CarryCapacity - carried.Value ? ItemTakeStatus.OverCapacity : ItemTakeStatus.Ready;
    }
    private ItemTakeStatus TakeAllWithStorage(string owner, bool moving)
    {
        ItemTakeStatus status = CanTakeAllWithStorage(owner, moving);
        if (status != ItemTakeStatus.Ready) return status;
        var native = Current.Items.Contents(owner).Where(l => l.Quantity > 0).ToArray();
        if (native.Length > 0)
        {
            Current.Items.TakeAll(owner, Location, Current.Doors.Navigation(Location.Elevation), moving);
            foreach (var line in native) AmmoTaken(CurrentMap, owner, line.Source, line.Quantity);
        }
        foreach (var area in Areas) foreach (var row in area.Items.Stored.Where(s => s.DestinationMap == CurrentMap && s.DestinationOwnerKey == owner).ToArray())
        {
            area.Items.Retrieve(row, row.Quantity);
            StoredAmmoTaken(area.Map.Prefix.Header.MapIndex, row, StoredKey(area.Map.Prefix.Header.MapIndex, row));
        }
        return ItemTakeStatus.Ready;
    }
}
