using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

public sealed partial class WorldSession
{
    private sealed class CompanionEquipment(int strength, bool travelsInKlamath = false)
    {
        public int Strength { get; } = strength;
        public bool TravelsInKlamath { get; } = travelsInKlamath;
        public ActorLocation? Position { get; set; }
        public int SulikTeam { get; set; }
        public HeldItem? Weapon { get; set; }
        public Dictionary<HeldItem, int> AmmoRounds { get; } = new();
        /// <summary>Combat Control: the packet its disposition chose (null: its own) and its edited custom packet.</summary>
        public int? PacketNumber { get; set; }
        public AiPacket? CustomPacket { get; set; }
    }

    private readonly Dictionary<(int Map, string Key), CompanionEquipment> _companionEquipment = new();

    // Synthetic worlds supply their own recruitment rule and human identity.
    internal void JoinCompanionEquipmentTest(string key)
    {
        if (_activeFight != null || CompanionSource(CurrentMap, key) is not { } source
            || IsDefeated(CurrentMap, key) || source.Header.Elevation != Location.Elevation
            || HumanCompanionStrength(CurrentMap, source) is not int strength)
            throw new InvalidOperationException("The companion must be a living human on the current elevation.");
        _companionEquipment.Add((CurrentMap, key), new(strength));
    }

    private int? HumanCompanionStrength(int map, MapObject source)
    {
        if (_areas[map].Map.Prototypes.FirstOrDefault(p => p.Pid == source.Header.Pid && p.Type == 1) is not { } prototype)
            return null;
        var critter = CritterPrototypeData.Read(prototype);
        return critter.KillType is 0 or 1 ? DerivedCombatStats.FromCritter(critter).Special.Strength : null;
    }

    private MapObject? CompanionSource(int map, string key) => _areas.TryGetValue(map, out var area)
        ? area.Map.ObjectLayers.SelectMany(layer => layer.Objects).FirstOrDefault(o => o.Key == key && o.Header.Pid >> 24 == 1)
        : null;

    private (int Origin, CompanionEquipment Equipment)? CompanionAt(int map, string key)
    {
        if (_companionEquipment.TryGetValue((map, key), out var local) && (local.Position?.Map ?? map) == map)
            return (map, local);
        const int origin = PrologueWorldMap.Downtown;
        return map != origin && _companionEquipment.TryGetValue((origin, key), out var traveler) && traveler.Position?.Map == map
            ? (origin, traveler) : null;
    }

    private CompanionEquipment? AvailableEquipment(string key, bool recoverFromCorpse = false)
    {
        if (CompanionAt(CurrentMap, key) is not { Equipment: var equipment }) return null;
        if (PartyMembers().Any(member => member.Key == key)) return equipment;
        if (!recoverFromCorpse || !_defeated.TryGetValue((CurrentMap, key), out var corpse) || corpse.Elevation != Location.Elevation
            || FalloutGrid.Distance(corpse.Hex, Location.Hex) > 1) return null;
        HexNavigation navigation = Current.Doors.Navigation(Location.Elevation);
        return navigation.Walkable(Location.Hex) && !navigation.IsExit(Location.Hex) ? equipment : null;
    }

    public MapObject[] CompanionEquipmentMembers() => _activeFight != null ? Array.Empty<MapObject>()
        : PartyMembers().Where(m => CompanionAt(CurrentMap, m.Key) != null).ToArray();

    // These custodies have no physical container and are never exposed by the ordinary loot API.
    private const string CompanionDestinationPrefix = "party:";
    private static string CompanionDestination(string key) => CompanionDestinationPrefix + key;
    private IEnumerable<(WorldArea Area, StoredItem Row, CarriedItem Item)> CompanionStock(string key, int? destinationMap = null)
    {
        int map = destinationMap ?? CompanionAt(CurrentMap, key)?.Origin ?? CurrentMap;
        foreach (WorldArea area in Areas)
        {
            foreach (StoredItem row in area.Items.Stored.Where(s => s.DestinationMap == map && s.DestinationOwnerKey == CompanionDestination(key)))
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

    public ItemTakeStatus GiveCompanionItem(string key, CarriedItem item, int quantity) =>
        MoveCompanionItem(key, item, quantity, give: true, apply: true);
    public ItemTakeStatus TakeCompanionItem(string key, CarriedItem item, int quantity) =>
        MoveCompanionItem(key, item, quantity, give: false, apply: true);
    public ItemTakeStatus CanTransferCompanionItem(string key, CarriedItem item, int quantity, bool give) =>
        MoveCompanionItem(key, item, quantity, give, apply: false);

    private ItemTakeStatus MoveCompanionItem(string key, CarriedItem item, int quantity, bool give, bool apply)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_activeFight != null) return ItemTakeStatus.Busy;
        if (AvailableEquipment(key, recoverFromCorpse: !give) is not { } equipment
            || CompanionAt(CurrentMap, key) is not { Origin: var origin }) return ItemTakeStatus.Unavailable;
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
            // The firearm checkpoint tracks boxes by their original inventory source.
            if (SourceItem(source.Map, source.Source.Key) == null) return ItemTakeStatus.Unsupported;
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
        if (!apply) return ItemTakeStatus.Ready;

        if (box > 0)
        {
            var (_, containerDeficit) = Deficits(source.Map, source.Source, box);
            _ammoDeficits[(source.Map, source.Source.Key)] = ((int)((long)Boxes(playerAfter, box) * box - playerAfter), containerDeficit);
            SetCompanionRounds(equipment, id, companionAfter);
        }
        if (give) items.Store(source.OwnerKey, source.Source.Key, quantity, origin, CompanionDestination(key), merged);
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
        if (CompanionWeaponFor(held, equipment.Strength, prototype) == null) return HandStatus.Unsupported;
        equipment.Weapon = StockIdentity(held);
        return HandStatus.Ready;
    }

    private CombatWeapon? CompanionWeaponFor(CarriedItem item, int strength, Prototype prototype)
    {
        WeaponPrototypeData data = WeaponPrototypeData.Read(prototype);
        if (strength < data.MinStrength || data.PrimaryMode is WeaponAttackMode.None or WeaponAttackMode.Throw or WeaponAttackMode.Flame
            || data.AmmoCapacity > 0 && (SourceItem(item.Map, item.Source.Key) == null
                || _areas[item.Map].Items.Balance(item.OwnerKey, item.Source.Key)?.Original != 1))
            return null;
        return LoadedWeapon(item, data, second: false);
    }

    private CombatWeapon? EquippedCompanionWeapon(CompanionEquipment equipment, CarriedItem item) =>
        StockIdentity(item) == equipment.Weapon && PrototypeOf(item) is { } prototype
            ? LoadedWeapon(item, WeaponPrototypeData.Read(prototype), second: false) : null;

    private (CombatWeapon? Weapon, CombatAmmo[] Ammo) CompanionArms(string key)
    {
        if (CompanionAt(CurrentMap, key) is not { Equipment: var equipment }) return (null, Array.Empty<CombatAmmo>());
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

    // A bag weapon as the AI weighs it: its stock identity (source map and item key).
    private static string CompanionWeaponKey(HeldItem id) => $"{id.Map}|{id.ItemKey}";
    private static HeldItem? CompanionWeaponId(string key) =>
        key.IndexOf('|') is int bar and > 0 && int.TryParse(key.AsSpan(0, bar), out int map) ? new(map, key[(bar + 1)..]) : null;

    /// <summary>
    /// Combat Control: a companion played by its packet weighs every weapon of its bag (_ai_search_inven_weap over its
    /// inventory, best_weapon deciding), the equipped one in its right hand, with the art checks of its FID. Only the weapons
    /// the companion could equip here (<see cref="CompanionWeaponFor"/>: its strength, no thrown or flame weapon, a gun of one
    /// unit) are offered; the switches and loads are applied with the fight.
    /// </summary>
    private void EquipCompanionWeapons(CombatantState ally, string key, int fid)
    {
        if (CompanionAt(CurrentMap, key) is not { Equipment: var equipment }) return;
        CritterArtIndex? art = ScriptProfile()?.CritterArt;
        ally.Animates = art == null ? null : (code, mode) => art.Animates(fid, code, mode);
        var carried = new List<CarriedWeapon>();
        foreach (var (_, row, item) in CompanionStock(key))
            if (PrototypeOf(item) is { Type: 0, Subtype: WeaponPrototypeData.Subtype } prototype
                && CompanionWeaponFor(item, equipment.Strength, prototype) != null
                && CarriedWeaponOf(item.Map, CompanionWeaponKey(StockIdentity(item)), item.Source, prototype, row.Quantity, row.Quantity, ally) is { } weapon)
                // A throw (the spear's other mode) would leave the bag on the ground, which the fight does not apply for it.
                carried.Add(weapon.SecondaryMode == WeaponAttackMode.Throw ? weapon with { Secondary = null } : weapon);
        ally.CarriedWeapons = carried;
        if (equipment.Weapon is { } held && ally.Weapon.IsItem && carried.FirstOrDefault(w => w.ItemKey == CompanionWeaponKey(held)) is { } inHand)
        {
            ally.HeldItemKey = inHand.ItemKey;
            ally.SecondMode = inHand.Secondary is { } second && ally.Weapon.UsesAmmo
                ? second with { Rounds = ally.Weapon.Rounds, AmmoPid = ally.Weapon.AmmoPid, Ammo = ally.Weapon.Ammo } : inHand.Secondary;
            ally.SecondModeAnimates = inHand.SecondaryAnimates;
        }
        ally.CanPunch = art?.Animates(fid, 0, WeaponAttackMode.Punch) ?? true;
        ally.CanKick = art?.Animates(fid, 0, WeaponAttackMode.Kick);
        // The room its bag still has (MoveCompanionItem's rule); an unknown weight leaves none.
        long? bagWeight = CarryWeight.Total(CompanionStock(key).Select(s => (UnitWeight(s.Item.Map, s.Item.Source), s.Item.Quantity)));
        ally.CarryRoom = bagWeight is long used ? Math.Max(0, CarryWeight.CapacityForStrength(equipment.Strength) - used) : 0;
    }

    private void CommitCompanionFirearms(CombatSession fight, Dictionary<(int Map, string Key), (int AmmoPid, int Rounds)> loads)
    {
        foreach (CombatantState ally in fight.Combatants.Where(c => c.PartyMember))
        {
            if (CompanionAt(CurrentMap, ally.Id) is not { Equipment: var equipment }) continue;
            if (ally.AutoTurns)
            {
                // _ai_switch_weapons: the weapons it let go of keep their loads; the one in its hand is its equipped weapon now
                // (none after a gun out of ammunition left the hand) and keeps what it fired.
                // A weapon it picked up in the fight is named by the ground or floor item it came from (stored in its bag next).
                HeldItem? Identity(string weaponKey) => CompanionWeaponId(weaponKey) ?? _fightItems.GetValueOrDefault(weaponKey) switch
                {
                    GroundItemAt g => new HeldItem(g.SourceMap, g.ItemKey),
                    FloorItem f => new HeldItem(CurrentMap, f.ItemKey),
                    _ => null
                };
                foreach (var (weaponKey, weapon) in ally.WeaponLoads)
                    if (weapon.UsesAmmo && Identity(weaponKey) is { } let) loads[(let.Map, let.ItemKey)] = (weapon.AmmoPid, weapon.Rounds);
                HeldItem? inHand = ally.HeldItemKey is string heldKey ? Identity(heldKey) : null;
                if (inHand is { } hand && ally.Weapon is { UsesAmmo: true } current) loads[(hand.Map, hand.ItemKey)] = (current.AmmoPid, current.Rounds);
                if (inHand != null || equipment.Weapon is { } before && ally.CarriedWeapons.Any(w => w.ItemKey == CompanionWeaponKey(before)))
                    equipment.Weapon = inHand;
            }
            if (!ally.AutoTurns && equipment.Weapon is { } id && ally.Weapon is { UsesAmmo: true } gun
                && CompanionStock(ally.Id).Any(s => StockIdentity(s.Item) == id))
                loads[(id.Map, id.ItemKey)] = (gun.AmmoPid, gun.Rounds);
            SpendCompanionAmmo(ally.Id, equipment, ally.Ammunition);
        }
    }

    // The bag's ammunition stacks keep the rounds a fight or a reload left them; emptied boxes are dropped.
    private void SpendCompanionAmmo(string key, CompanionEquipment equipment, IReadOnlyList<CombatAmmo> ammunition)
    {
        foreach (var (area, row, item) in CompanionStock(key).ToArray())
        {
            if (ammunition.FirstOrDefault(a => a.Key == AmmoKey(item.Map, item.OwnerKey, item.Source.Key)) is not { } stack) continue;
            int empty = row.Quantity - Boxes(stack.Rounds, Box(item.Map, item.Source));
            SetCompanionRounds(equipment, StockIdentity(item), stack.Rounds);
            if (empty > 0) area.Items.Retrieve(row, empty, discarded: empty);
        }
    }
}
