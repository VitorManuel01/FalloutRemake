using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

public sealed partial class WorldSession
{
    private sealed class CompanionEquipment(int strength)
    {
        public int Strength { get; } = strength;
        public HeldItem? Weapon { get; set; }
        public Dictionary<HeldItem, int> AmmoRounds { get; } = new();
    }

    private readonly Dictionary<(int Map, string Key), CompanionEquipment> _companionEquipment = new();

    // Recruitment will need to supply verified membership and restore it before restoring item custody.
    // Until then only the synthetic world uses this entry point.
    internal void JoinCompanionEquipmentTest(string key)
    {
        if (_activeFight != null || CompanionSource(CurrentMap, key) is not { } source
            || IsDefeated(CurrentMap, key) || source.Header.Elevation != Location.Elevation
            || !Current.Map.Prototypes.Any(p => p.Pid == source.Header.Pid && p.Type == 1))
            throw new InvalidOperationException("The companion must be a living map critter on the current elevation.");
        var prototype = CritterPrototypeData.Read(Current.Map.Prototypes.Single(p => p.Pid == source.Header.Pid));
        if (prototype.KillType is not (0 or 1))
            throw new InvalidOperationException("Only human companions can use this equipment.");
        _companionEquipment.Add((CurrentMap, key), new(DerivedCombatStats.FromCritter(prototype).Special.Strength));
    }

    private MapObject? CompanionSource(int map, string key) => _areas.TryGetValue(map, out var area)
        ? area.Map.ObjectLayers.SelectMany(layer => layer.Objects).FirstOrDefault(o => o.Key == key && o.Header.Pid >> 24 == 1)
        : null;

    private CompanionEquipment? AvailableEquipment(string key, bool recoverFromCorpse = false)
    {
        if (!_companionEquipment.TryGetValue((CurrentMap, key), out var equipment)) return null;
        if (PartyMembers().Any(member => member.Key == key)) return equipment;
        if (!recoverFromCorpse || !_defeated.TryGetValue((CurrentMap, key), out var corpse) || corpse.Elevation != Location.Elevation
            || FalloutGrid.Distance(corpse.Hex, Location.Hex) > 1) return null;
        HexNavigation navigation = Current.Doors.Navigation(Location.Elevation);
        return navigation.Walkable(Location.Hex) && !navigation.IsExit(Location.Hex) ? equipment : null;
    }

    // These custodies have no physical container and are never exposed by the ordinary loot API.
    private static string CompanionDestination(string key) => $"party:{key}";
    private IEnumerable<(WorldArea Area, StoredItem Row, CarriedItem Item)> CompanionStock(string key)
    {
        foreach (WorldArea area in Areas)
        {
            foreach (StoredItem row in area.Items.Stored.Where(s => s.DestinationMap == CurrentMap && s.DestinationOwnerKey == CompanionDestination(key)))
            {
                MapObject source = area.Items.Source(row.OwnerKey, row.ItemKey)!;
                yield return (area, row, new(area.Map.Prefix.Header.MapIndex, row.OwnerKey, source, row.Quantity));
            }
        }
    }

    public CarriedItem[] CompanionItems(string key) => AvailableEquipment(key, recoverFromCorpse: true) != null
        ? CompanionStock(key).Select(s => s.Item).ToArray() : Array.Empty<CarriedItem>();

    private static HeldItem StockIdentity(CarriedItem item) => new(item.Map, item.Source.Key);
    private static bool SameStock(CarriedItem a, CarriedItem b) => a.Map == b.Map && a.OwnerKey == b.OwnerKey && a.Source.Key == b.Source.Key;
    private static int Boxes(long rounds, int box) => (int)((rounds + box - 1) / box);

    public ItemTakeStatus GiveCompanionItem(string key, CarriedItem item, int quantity) => MoveCompanionItem(key, item, quantity, give: true);
    public ItemTakeStatus TakeCompanionItem(string key, CarriedItem item, int quantity) => MoveCompanionItem(key, item, quantity, give: false);

    private ItemTakeStatus MoveCompanionItem(string key, CarriedItem item, int quantity, bool give)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_activeFight != null) return ItemTakeStatus.Busy;
        if (AvailableEquipment(key, recoverFromCorpse: !give) is not { } equipment) return ItemTakeStatus.Unavailable;
        var stock = CompanionStock(key).ToArray();
        var companion = stock.FirstOrDefault(s => SameStock(s.Item, item));
        CarriedItem? player = Carried.FirstOrDefault(c => SameStock(c, item));
        CarriedItem? source = give ? player : companion.Item;
        if (source == null) return ItemTakeStatus.NoItem;
        if (quantity <= 0 || quantity > source.Quantity) return ItemTakeStatus.InvalidQuantity;

        HeldItem id = StockIdentity(source);
        ItemTransferSession items = _areas[source.Map].Items;
        if (give && companion.Row == null && items.Stored.Length >= ItemTransferSession.MaxUses) return ItemTakeStatus.Unsupported;
        int box = Box(source.Map, source.Source);
        int merged = 0, playerAfter = 0, companionAfter = 0;
        if (box > 0)
        {
            int playerRounds = player == null ? 0 : CarriedRounds(player);
            int allyRounds = equipment.AmmoRounds.GetValueOrDefault(id);
            int availableRounds = give ? playerRounds : allyRounds;
            // Move the top box first, then full boxes. Two partial tops can merge on arrival.
            int rounds = availableRounds - (source.Quantity - quantity) * box;
            long destination = (give ? allyRounds : playerRounds) + (long)rounds;
            if (destination > int.MaxValue) return ItemTakeStatus.Unsupported;
            playerAfter = give ? playerRounds - rounds : (int)destination;
            companionAfter = give ? (int)destination : allyRounds - rounds;
            int destinationBoxes = give ? companion.Item?.Quantity ?? 0 : player?.Quantity ?? 0;
            merged = destinationBoxes + quantity - Boxes(destination, box);
        }

        long? unitWeight = UnitWeight(source.Map, source.Source);
        long? destinationWeight = give
            ? CarryWeight.Total(stock.Select(s => (UnitWeight(s.Item.Map, s.Item.Source), s.Item.Quantity)))
            : CarriedWeight;
        int capacity = give ? CarryWeight.CapacityForStrength(equipment.Strength) : CarryCapacity;
        if (!unitWeight.HasValue || !destinationWeight.HasValue) return ItemTakeStatus.WeightUnavailable;
        if (destinationWeight.Value > capacity || unitWeight.Value * (quantity - merged) > capacity - destinationWeight.Value)
            return ItemTakeStatus.OverCapacity;

        if (box > 0)
        {
            var (_, containerDeficit) = Deficits(source.Map, source.Source, box);
            _ammoDeficits[(source.Map, source.Source.Key)] = ((int)((long)Boxes(playerAfter, box) * box - playerAfter), containerDeficit);
            SetCompanionRounds(equipment, id, companionAfter);
        }
        if (give) items.Store(source.OwnerKey, source.Source.Key, quantity, CurrentMap, CompanionDestination(key), merged);
        else
        {
            if (equipment.Weapon == id && source.Quantity == quantity) equipment.Weapon = null;
            items.Retrieve(companion.Row!, quantity, merged);
        }
        return ItemTakeStatus.Ready;
    }

    private static void SetCompanionRounds(CompanionEquipment equipment, HeldItem id, int rounds)
    {
        if (rounds == 0) equipment.AmmoRounds.Remove(id);
        else equipment.AmmoRounds[id] = rounds;
    }

    public HeldItem? CompanionWeapon(string key) => AvailableEquipment(key)?.Weapon;

    public HandStatus EquipCompanionWeapon(string key, CarriedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_activeFight != null) return HandStatus.InCombat;
        if (AvailableEquipment(key) is not { } equipment
            || CompanionStock(key).FirstOrDefault(s => SameStock(s.Item, item)).Item is not { } held) return HandStatus.NoItem;
        if (PrototypeOf(held) is not { Type: 0, Subtype: WeaponPrototypeData.Subtype } prototype) return HandStatus.NotWeapon;
        WeaponPrototypeData data = WeaponPrototypeData.Read(prototype);
        if (equipment.Strength < data.MinStrength || data.PrimaryMode is WeaponAttackMode.None or WeaponAttackMode.Throw or WeaponAttackMode.Flame
            || data.AmmoCapacity > 0 && _areas[held.Map].Items.Balance(held.OwnerKey, held.Source.Key)?.Original != 1
            || LoadedWeapon(held, data, second: false) == null)
            return HandStatus.Unsupported;
        equipment.Weapon = StockIdentity(held);
        return HandStatus.Ready;
    }

    private CombatWeapon? EquippedCompanionWeapon(CompanionEquipment equipment, CarriedItem item) =>
        StockIdentity(item) == equipment.Weapon && PrototypeOf(item) is { } prototype
            ? LoadedWeapon(item, WeaponPrototypeData.Read(prototype), second: false) : null;

    private (CombatWeapon? Weapon, CombatAmmo[] Ammo) CompanionArms(string key)
    {
        if (!_companionEquipment.TryGetValue((CurrentMap, key), out var equipment)) return (null, Array.Empty<CombatAmmo>());
        CombatWeapon? weapon = null;
        var ammunition = new List<CombatAmmo>();
        foreach (var (_, _, item) in CompanionStock(key))
        {
            weapon ??= EquippedCompanionWeapon(equipment, item);
            if (equipment.AmmoRounds.TryGetValue(StockIdentity(item), out int rounds)
                && _areas[item.Map].Items.PrototypeOf(item.Source) is { } ammo)
                ammunition.Add(new(AmmoKey(item.Map, item.OwnerKey, item.Source.Key), AmmoPrototypeData.Read(ammo), rounds));
        }
        return (weapon, ammunition.ToArray());
    }

    private void CommitCompanionFirearms(CombatSession fight, Dictionary<(int Map, string Key), (int AmmoPid, int Rounds)> loads)
    {
        foreach (CombatantState ally in fight.Combatants.Where(c => c.PartyMember))
        {
            if (!_companionEquipment.TryGetValue((CurrentMap, ally.Id), out var equipment)) continue;
            foreach (var (area, row, item) in CompanionStock(ally.Id).ToArray())
            {
                HeldItem id = StockIdentity(item);
                if (id == equipment.Weapon && ally.Weapon is { UsesAmmo: true } gun)
                    loads[(id.Map, id.ItemKey)] = (gun.AmmoPid, gun.Rounds);
                if (ally.Ammunition.FirstOrDefault(a => a.Key == AmmoKey(item.Map, item.OwnerKey, item.Source.Key)) is not { } stack)
                    continue;
                int empty = row.Quantity - Boxes(stack.Rounds, Box(item.Map, item.Source));
                SetCompanionRounds(equipment, id, stack.Rounds);
                if (empty > 0) area.Items.Retrieve(row, empty, discarded: empty);
            }
        }
    }
}
