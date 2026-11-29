using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>An item a debug grant can hand over: which container holds it and how many are left there.</summary>
public sealed record DebugGrantableItem(string OwnerKey, string ItemKey, int Pid, int Quantity, int Elevation, MapObject Source);

public sealed partial class ItemTransferSession
{
    internal const string DebugArsenalOwner = "debug:arsenal";

    private bool IsVirtualInventoryOwner(string key) => IsStartingKit(key) || key == DebugArsenalOwner;

    internal void InstallDebugArsenal(IReadOnlyList<(Prototype Prototype, InventoryEntry Entry)> stock)
    {
        if (stock.Count == 0) return;
        InventoryEntry[] inventory = stock.Select(s => s.Entry).ToArray();
        var header = new ObjectHeader(-1, -1, 0, 0, 0, 0, 0, 0, -1, 0, 0, -1, 0, 0, 0, 0, -1, -1);
        _owners.Add(DebugArsenalOwner, new MapObject(DebugArsenalOwner, -1, 0, 0, 0, header,
            inventory.Length, inventory.Length, 0, 1, new Dictionary<string, int>(), inventory));
        foreach (var (prototype, _) in stock) _prototypes.TryAdd(prototype.Pid, prototype);
    }

    internal MapObject? DebugArsenalSource(int pid) => _owners.GetValueOrDefault(DebugArsenalOwner)?.Inventory
        .FirstOrDefault(e => e.Object.Header.Pid == pid)?.Object;

    internal MapObject? DebugArsenalSource(string key) => _owners.GetValueOrDefault(DebugArsenalOwner)?.Inventory
        .FirstOrDefault(e => e.Object.Key == key)?.Object;

    internal ItemTakeStatus TakeFromDebugArsenal(MapObject source)
    {
        ItemTakeStatus status = Eligibility(DebugArsenalOwner, source.Key, out _, out InventoryEntry? entry);
        if (status != ItemTakeStatus.Ready) return status;
        int taken = _taken.GetValueOrDefault(source.Key)?.Quantity ?? 0;
        if (taken >= entry!.Quantity) return ItemTakeStatus.Empty;
        _taken[source.Key] = new(DebugArsenalOwner, source.Key, taken + 1);
        Revision++;
        return ItemTakeStatus.Ready;
    }
}

/// <summary>
/// Development commands behind the debug panel. Grants and combat outcomes use the regular inventory and combat records.
/// </summary>
public sealed partial class WorldSession
{
    private static readonly int[] DebugWeaponPids =
        { StartingSpearPid, 8, 9, 10, 18, 22, 23, 94, 122, 143, 161, 162, 241, 242, 261, 268, 283, 287, 296, 299 };
    private const int DebugAmmoBoxesPerType = 10;

    // Fixed keys allow the ordinary inventory checkpoint to restore collected, dropped and consumed debug stock.
    // Install only in the initial area's inventory session so changing maps cannot duplicate the supply.
    private void InstallDebugArsenal(WorldArea area)
    {
        int map = area.Map.Prefix.Header.MapIndex;
        var stock = new List<(Prototype, InventoryEntry)>();
        var ammoPids = new HashSet<int>();
        Prototype? Find(int pid) => area.Map.Prototypes.FirstOrDefault(p => p.Pid == pid) ?? RuntimePrototype(pid);
        MapObject Source(Prototype prototype) => SpawnedItem($"debug:arsenal:{prototype.Pid}", map, prototype);

        foreach (int pid in DebugWeaponPids)
        {
            if (Find(pid) is not { Type: 0, Subtype: WeaponPrototypeData.Subtype } prototype) continue;
            var weapon = WeaponPrototypeData.Read(prototype);
            MapObject source = Source(prototype);
            if (weapon.AmmoCapacity > 0 && Find(weapon.AmmoPid) is { Type: 0, Subtype: AmmoPrototypeData.Subtype } ammo
                && AmmoPrototypeData.Read(ammo).Caliber == weapon.Caliber)
            {
                source = source with { State = new Dictionary<string, int>
                    { ["ammoTypePid"] = ammo.Pid, ["ammoQuantity"] = weapon.AmmoCapacity } };
                if (ammoPids.Add(ammo.Pid)) stock.Add((ammo, new InventoryEntry(-1, DebugAmmoBoxesPerType, Source(ammo))));
            }
            stock.Add((prototype, new InventoryEntry(-1, 1, source)));
        }
        area.Items.InstallDebugArsenal(stock);
    }

    public IReadOnlyList<Prototype> DebugArsenalWeapons() => DebugWeaponPids
        .Where(pid => _areas[InitialMap].Items.DebugArsenalSource(pid) != null)
        .Select(pid => ItemPrototype(InitialMap, pid)!).ToArray();

    public bool DebugArsenalHasAmmo(int weaponPid) => DebugArsenalAmmoPid(weaponPid) > 0;

    private int DebugArsenalAmmoPid(int weaponPid)
    {
        ItemTransferSession supply = _areas[InitialMap].Items;
        int pid = supply.DebugArsenalSource(weaponPid)?.State.GetValueOrDefault("ammoTypePid", -1) ?? -1;
        return pid > 0 && supply.DebugArsenalSource(pid) != null ? pid : -1;
    }

    public ItemTakeStatus DebugGrantArsenalWeapon(int pid) => DebugWeaponPids.Contains(pid)
        ? DebugGrantArsenalStock(pid) : ItemTakeStatus.Unavailable;

    public ItemTakeStatus DebugGrantArsenalAmmo(int weaponPid) => DebugGrantArsenalStock(DebugArsenalAmmoPid(weaponPid));

    private ItemTakeStatus DebugGrantArsenalStock(int pid)
    {
        ItemTransferSession supply = _areas[InitialMap].Items;
        if (InCombat || OnWorldMap || supply.DebugArsenalSource(pid) is not { } source) return ItemTakeStatus.Unavailable;
        long? unit = UnitWeight(InitialMap, source), carried = CarriedWeight;
        if (!unit.HasValue || !carried.HasValue) return ItemTakeStatus.WeightUnavailable;
        if (unit.Value > CarryCapacity - carried.Value) return ItemTakeStatus.OverCapacity;
        ItemTakeStatus status = supply.TakeFromDebugArsenal(source);
        if (status == ItemTakeStatus.Ready) AmmoTaken(InitialMap, ItemTransferSession.DebugArsenalOwner, source, 1);
        return status;
    }

    private static bool IsDebugKlamathTrainingSource(MapDocument map, MapObject source) =>
        map.Prefix.Header.MapIndex is PrologueWorldMap.Downtown or PrologueWorldMap.Mall
        && source.Header.Pid >> 24 == 1
        && map.ScriptBindings.Any(b => b.Sid == source.Header.Sid && b.Program.Path is
            KlamathTownsfolk.Citizen or KlamathTownsfolk.BuckhornCustomer or KlamathTownsfolk.GoldenGeckoCustomer or KlamathTownsfolk.Trapper);

    public IReadOnlyList<MapObject> DebugKlamathTrainingTargets()
    {
        if (CurrentMap is not (PrologueWorldMap.Downtown or PrologueWorldMap.Mall) || InCombat || OnWorldMap)
            return Array.Empty<MapObject>();
        return Current.Map.ObjectLayers.Where(l => l.Elevation == Location.Elevation).SelectMany(l => l.Objects)
            .Where(o => IsDebugKlamathTrainingSource(Current.Map, o))
            .Select(o => EffectiveObject(CurrentMap, o))
            .Where(o => HexNavigation.Valid(o.Header.Tile) && o.Header.Tile != Location.Hex
                && (o.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(CurrentMap, o.Key)
                && !_companionEquipment.ContainsKey((CurrentMap, o.Key))
                && CritterPrototype(CurrentMap, o.Header.Pid) is { } proto
                && o.State.GetValueOrDefault("hp", 1) > 0
                && o.State.GetValueOrDefault("team", CritterPrototypeData.Read(proto).Team) != 0)
            .OrderBy(o => FalloutGrid.Distance(Location.Hex, o.Header.Tile)).ThenBy(o => o.Key, StringComparer.Ordinal).ToArray();
    }

    public CombatEncounter? DebugKlamathTrainingEncounter(string key) => DebugKlamathTrainingTargets().Any(o => o.Key == key)
        ? new CombatEncounter(Location, new[] { key }, "player") : null;

    /// <summary>Items in the current map's containers that a grant can take.</summary>
    public IReadOnlyList<DebugGrantableItem> DebugGrantableItems() => Current.Items.Containers
        .SelectMany(owner => Current.Items.Contents(owner.Key).Where(i => i.Quantity > 0)
            .Select(i => new DebugGrantableItem(owner.Key, i.Source.Key, i.Source.Header.Pid, i.Quantity, owner.Header.Elevation, i.Source)))
        .ToArray();

    /// <summary>Takes <paramref name="quantity"/> of a container item into the player's inventory without walking there (weight still counts).</summary>
    public ItemTakeStatus DebugGrantItem(string ownerKey, string itemKey, int quantity)
    {
        ArgumentNullException.ThrowIfNull(ownerKey);
        ArgumentNullException.ThrowIfNull(itemKey);
        if (InCombat) return ItemTakeStatus.Unavailable;
        MapObject? owner = Current.Items.Containers.FirstOrDefault(o => o.Key == ownerKey);
        if (owner == null) return ItemTakeStatus.Unavailable;
        HexNavigation navigation = Current.Doors.Navigation(owner.Header.Elevation);
        int tile = owner.Header.Tile;
        int? beside = new[] { (int?)tile }.Concat(Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(tile, d)))
            .FirstOrDefault(h => h.HasValue && navigation.Walkable(h.Value) && !navigation.IsExit(h.Value));
        if (beside == null) return ItemTakeStatus.Unavailable;
        var reach = new ActorLocation(CurrentMap, owner.Header.Elevation, beside.Value, Location.Rotation);
        ItemTakeStatus status = Current.Items.CanTake(ownerKey, itemKey, quantity, reach, navigation, false);
        if (status != ItemTakeStatus.Ready) return status;
        MapObject source = Current.Items.Contents(ownerKey).Single(i => i.Source.Key == itemKey).Source;
        long? unit = UnitWeight(CurrentMap, source), carried = CarriedWeight;
        if (!unit.HasValue || !carried.HasValue) return ItemTakeStatus.WeightUnavailable;
        if (carried.Value > CarryCapacity || unit.Value * quantity > CarryCapacity - carried.Value) return ItemTakeStatus.OverCapacity;
        status = Current.Items.Take(ownerKey, itemKey, quantity, reach, navigation, false);
        if (status == ItemTakeStatus.Ready) AmmoTaken(CurrentMap, ownerKey, Current.Items.Carried.Single(c => c.Source.Key == itemKey).Source, quantity);
        return status;
    }

    /// <summary>
    /// Kills every encounter critter of the current map still standing (outside a fight): each is recorded defeated where it
    /// stands, with its PRO experience, as a won fight records it. Returns the keys killed.
    /// </summary>
    public string[] DebugKillHostilesOnMap()
    {
        if (InCombat) return Array.Empty<string>();
        var killed = new List<string>();
        foreach (MapObject critter in Current.Map.ObjectLayers.SelectMany(l => l.Objects).Select(o => EffectiveObject(CurrentMap, o))
                     .Where(o => HostileCritter(CurrentMap, o) && HexNavigation.Valid(o.Header.Tile) && (o.Header.Flags & HexNavigation.Hidden) == 0
                         && !IsDefeated(CurrentMap, o.Key) && o.State.GetValueOrDefault("team", 1) != 0)
                     .ToArray())
        {
            Prototype? prototype = Current.Map.Prototypes.FirstOrDefault(p => p.Pid == critter.Header.Pid);
            if (prototype == null) continue;
            int experience = CritterPrototypeData.Read(prototype).Experience;
            _survivors.Remove((CurrentMap, critter.Key));
            _wanderTimers.Remove(critter.Key);
            _defeated[(CurrentMap, critter.Key)] = new DefeatedCritter(CurrentMap, critter.Key, critter.Header.Pid, critter.Header.Elevation, critter.Header.Tile);
            RunDeathScripts(new[] { (CurrentMap, critter.Key) }, _ => false);
            _combatExperience += experience;
            killed.Add(critter.Key);
        }
        return killed.ToArray();
    }
}
