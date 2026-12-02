using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// Units critters of one area used up in fights (optional, inside v14): the drugs they took left their MAP inventories.
/// <see cref="Released"/>: units of their own MAP items they threw, which lie on the ground (ground rows) or went on.
/// </summary>
public sealed record SavedCritterItems([property: JsonRequired] int Map, [property: JsonRequired] ConsumedItem[] Rows,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ConsumedItem[]? Released = null);

public sealed partial class WorldSession
{
    // CE gDrugDescriptions: the addiction global dudeIsAddicted reads for each drug.
    internal static readonly (int Pid, string Global)[] AddictionGlobals =
    {
        (106, "GVAR_NUKA_COLA_ADDICT"), (87, "GVAR_BUFF_OUT_ADDICT"), (53, "GVAR_MENTATS_ADDICT"), (110, "GVAR_PSYCHO_ADDICT"),
        (48, "GVAR_RADAWAY_ADDICT"), (124, "GVAR_ALCOHOL_ADDICT"), (125, "GVAR_ALCOHOL_ADDICT"), (259, "GVAR_ADDICT_JET"),
    };

    /// <summary>
    /// CE dudeIsAddicted(pid): the drug's addiction global (by its vault13.gam name) is set; a drug outside the list, or a
    /// global the data does not name, is not.
    /// </summary>
    internal bool PlayerAddictedTo(int pid)
    {
        int index = Array.FindIndex(AddictionGlobals, a => a.Pid == pid);
        if (index < 0 || ScriptProfile()?.GlobalNames.TryGetValue(AddictionGlobals[index].Global, out int global) != true) return false;
        return GlobalValue(global) != 0;
    }

    /// <summary>
    /// What _ai_check_drugs reads of a map critter: every drug stack it carries (item subtype 2), in inventory order, with
    /// the units it still holds, then the drugs stored with it. A drug whose PRO cannot be read is left out.
    /// </summary>
    internal void EquipCarriedDrugs(CombatantState foe, int map, MapObject critter)
    {
        ArgumentNullException.ThrowIfNull(foe); ArgumentNullException.ThrowIfNull(critter);
        if (!_areas.TryGetValue(map, out WorldArea? area)) return;
        var drugs = new List<CombatDrug>();
        foreach (InventoryEntry entry in critter.Inventory)
            if (area.Items.Balance(critter.Key, entry.Object.Key) is { Remaining: > 0 and var remaining } && DrugOf(area.Items.PrototypeOf(entry.Object)) is { } data)
                drugs.Add(new CombatDrug(entry.Object.Key, data, remaining));
        foreach (var (sourceMap, row, key) in StoredWithCritter(critter.Key))
            if (DrugOf(_areas[sourceMap].Items.PrototypeOf(_areas[sourceMap].Items.Source(row.OwnerKey, row.ItemKey)!)) is { } data)
                drugs.Add(new CombatDrug(key, data, row.Quantity));
        foe.CarriedDrugs = drugs;
    }

    /// <summary>
    /// A companion played by its AI packet takes the drugs of its bag (_ai_check_drugs reads the critter's inventory): each
    /// drug stack of its custody, with the units it holds. The units it takes leave the bag when the fight is applied.
    /// </summary>
    private void EquipCompanionDrugs(CombatantState ally, string key)
    {
        var drugs = new List<CombatDrug>();
        // Only drugs the save can account for as consumed (CanRestoreConsumedItem): the verified ones and the companion drugs.
        foreach (var (area, row, item) in CompanionStock(key))
            if (area.Items.PrototypeOf(item.Source) is { } prototype && CanRestoreConsumedItem(prototype) && DrugOf(prototype) is { } data)
            {
                int sourceMap = area.Map.Prefix.Header.MapIndex;
                string fightKey = $"party:{sourceMap}:{row.OwnerKey}:{row.ItemKey}";
                _fightItems[fightKey] = new StoredItemWith(sourceMap, row.OwnerKey, row.ItemKey, ally.Id, (row.DestinationMap, row.DestinationOwnerKey));
                drugs.Add(new CombatDrug(fightKey, data, row.Quantity));
            }
        ally.CarriedDrugs = drugs;
    }

    private static DrugPrototypeData? DrugOf(Prototype? prototype)
    {
        if (prototype is not { Type: 0, Subtype: DrugPrototypeData.Subtype }) return null;
        try { return DrugPrototypeData.Read(prototype); } catch (InvalidDataException) { return null; }
    }

    // Where an item a fight's critter holds or may pick up is: its own MAP item, a stored row with it (planted, or picked up
    // before), a ground row of this map (kept by the area of its source), or a loose floor item of this map.
    private abstract record FightItem;
    private sealed record OwnItem(string Critter, string ItemKey) : FightItem;
    // A row stored with a critter of this map, or (Destination set) a row of a companion's bag, which lives with its origin map.
    private sealed record StoredItemWith(int SourceMap, string OwnerKey, string ItemKey, string Critter, (int Map, string Owner)? Destination = null) : FightItem
    {
        public bool Holds(StoredItem row, int currentMap) => row.OwnerKey == OwnerKey && row.ItemKey == ItemKey
            && (Destination is { } d ? row.DestinationMap == d.Map && row.DestinationOwnerKey == d.Owner
                : row.DestinationMap == currentMap && row.DestinationOwnerKey == Critter);
    }
    private sealed record GroundItemAt(int SourceMap, string OwnerKey, string ItemKey, ActorLocation Place) : FightItem;
    private sealed record FloorItem(string OwnerKey, string ItemKey) : FightItem;
    private readonly Dictionary<string, FightItem> _fightItems = new(StringComparer.Ordinal);

    // The rows stored with a critter of this map, with the key the fight knows them by.
    private IEnumerable<(int SourceMap, StoredItem Row, string Key)> StoredWithCritter(string critter)
    {
        foreach (WorldArea area in Areas)
        {
            int sourceMap = area.Map.Prefix.Header.MapIndex;
            foreach (StoredItem row in area.Items.Stored.Where(r => r.DestinationMap == CurrentMap && r.DestinationOwnerKey == critter && r.Quantity > 0))
            {
                string key = StoredKey(sourceMap, row);
                _fightItems[key] = new StoredItemWith(sourceMap, row.OwnerKey, row.ItemKey, critter);
                yield return (sourceMap, row, key);
            }
        }
    }

    private static string GroundKey(int sourceMap, GroundItem row) =>
        $"ground:{sourceMap}:{row.Place.Map}:{row.Place.Elevation}:{row.Place.Hex}:{row.OwnerKey}:{row.ItemKey}";

    /// <summary>
    /// The items lying on this map that a fight's critter may find (_ai_search_environ): the ground rows of every area
    /// placed here and the loose floor items the dude could take: weapons, drugs and ammunition (a ground row holds full
    /// boxes, the player's partial one never leaves him; a floor item's top box may miss rounds).
    /// </summary>
    private IEnumerable<CombatGroundItem> FightGroundItems()
    {
        var items = new List<CombatGroundItem>();
        foreach (WorldArea area in Areas)
        {
            int sourceMap = area.Map.Prefix.Header.MapIndex;
            foreach (GroundItem row in area.Items.CaptureGround().Where(r => r.Place.Map == CurrentMap))
                if (area.Items.Source(row.OwnerKey, row.ItemKey) is { } source
                    && GroundItemOf(GroundKey(sourceMap, row), sourceMap, source, area.Items.PrototypeOf(source), row.Quantity, row.Place.Hex, row.Place.Elevation,
                        area.Items.Balance(row.OwnerKey, row.ItemKey)?.Original == 1, row.Quantity * Box(sourceMap, source)) is { } item)
                {
                    _fightItems[item.Key] = new GroundItemAt(sourceMap, row.OwnerKey, row.ItemKey, row.Place);
                    items.Add(item);
                }
        }
        foreach (MapObject loose in Current.Map.ObjectLayers.SelectMany(l => l.Objects).Where(o => Current.Items.IsFloorItem(o.Key)
            && Current.Items.ContainerStatus(o.Key) == ItemTakeStatus.Ready))
            foreach (ContainerItem content in Current.Items.Contents(loose.Key).Where(c => c.Quantity > 0))
                if (GroundItemOf($"floor:{loose.Key}", CurrentMap, content.Source, Current.Items.PrototypeOf(content.Source), content.Quantity,
                    loose.Header.Tile, loose.Header.Elevation, Current.Items.Balance(loose.Key, content.Source.Key)?.Original == 1,
                    OwnerRounds(CurrentMap, loose.Key, content.Source)) is { } item)
                {
                    _fightItems[item.Key] = new FloorItem(loose.Key, content.Source.Key);
                    items.Add(item);
                }
        return items;
    }

    private CombatGroundItem? GroundItemOf(string key, int map, MapObject source, Prototype? prototype, int quantity, int hex, int elevation, bool singleSource,
        int rounds)
    {
        if (!HexNavigation.Valid(hex) || quantity <= 0) return null;
        long? weight = UnitWeight(map, source) is long unit ? unit * quantity : null;
        if (IsAmmo(prototype))
            return rounds <= 0 ? null : new CombatGroundItem(key, hex, elevation, source.Header.Pid, quantity)
                { Ammo = AmmoPrototypeData.Read(prototype!), Rounds = rounds, Weight = weight };
        if (DrugOf(prototype) is { } drug)
            return new CombatGroundItem(key, hex, elevation, source.Header.Pid, quantity) { Drug = drug, Weight = weight, PartyPickable = weight != null && CanRestoreConsumedItem(prototype) };
        if (CarriedWeaponOf(map, key, source, prototype, quantity, quantity, null) is not { } weapon) return null;
        // CompanionWeaponFor's rules but strength, which the picker checks: no thrown or flame weapon, a gun of one unit.
        bool companionWeapon = weapon.PrimaryMode is not (WeaponAttackMode.None or WeaponAttackMode.Throw or WeaponAttackMode.Flame)
            && (!weapon.Primary.UsesAmmo || singleSource && SourceItem(map, source.Key) != null);
        return new CombatGroundItem(key, hex, elevation, source.Header.Pid, quantity)
        {
            Weapon = weapon,
            AnimationCode = weapon.Primary.AnimationCode, PrimaryMode = weapon.PrimaryMode, SecondaryMode = weapon.SecondaryMode,
            Weight = weight, PartyPickable = weight != null && companionWeapon
        };
    }

    /// <summary>The fight's critters picked up this ground row: the dude cannot take it meanwhile.</summary>
    private bool GroundTakenInFight(int sourceMap, GroundItem row) => _activeFight?.GroundTakenInFight(GroundKey(sourceMap, row)) == true;
    public bool IsGroundItemTakenInFight(int sourceMap, GroundItem row) => GroundTakenInFight(sourceMap, row);

    // Before the fight applies: what its critters did with items can still be done (nothing else took those units).
    private bool FoeItemsValid(CombatSession fight)
    {
        var own = new Dictionary<(string, string), int>();
        var stored = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (CritterItemMove move in fight.ItemMoves)
        {
            if (move.Kind == CritterItemMoveKind.PickUp)
            {
                bool present = _fightItems.GetValueOrDefault(move.ItemKey) switch
                {
                    GroundItemAt g => _areas.TryGetValue(g.SourceMap, out var a) && a.Items.CaptureGround().Any(r => r.OwnerKey == g.OwnerKey && r.ItemKey == g.ItemKey && r.Place == g.Place),
                    FloorItem f => Current.Items.Contents(f.OwnerKey).Any(c => c.Source.Key == f.ItemKey && c.Quantity >= move.Quantity),
                    null => move.ItemKey.StartsWith("thrown:", StringComparison.Ordinal),
                    _ => false
                };
                if (!present) return false;
            }
            else if (_fightItems.GetValueOrDefault(move.ItemKey) is StoredItemWith s)
                stored[move.ItemKey] = stored.GetValueOrDefault(move.ItemKey) + move.Quantity;
            else if (!_fightItems.ContainsKey(move.ItemKey) && !move.ItemKey.StartsWith("thrown:", StringComparison.Ordinal)
                && fight.ItemMoves.All(m => m.Kind != CritterItemMoveKind.PickUp || m.ItemKey != move.ItemKey))
                own[(move.CritterId, move.ItemKey)] = own.GetValueOrDefault((move.CritterId, move.ItemKey)) + move.Quantity;
        }
        return own.All(u => Current.Items.Balance(u.Key.Item1, u.Key.Item2) is { Remaining: var r } && r >= u.Value)
            && stored.All(u => _fightItems[u.Key] is StoredItemWith s && _areas[s.SourceMap].Items.Stored
                .FirstOrDefault(r => s.Holds(r, CurrentMap)) is { } row && row.Quantity >= u.Value);
    }

    /// <summary>
    /// Applying a fight: what its critters did with items, in order. A pick-up takes the ground row (or the floor item) and
    /// stores it with the critter; its own thrown units go back to its inventory. A throw leaves a unit on the landing hex:
    /// from its own MAP item (ReleaseByCritter) or from what is stored with it. A drug leaves its inventory: its own item
    /// (UseByCritter) or a stored unit, consumed.
    /// </summary>
    private void CommitFoeItems(CombatSession fight)
    {
        KeepFightHands(fight);
        var where = new Dictionary<string, FightItem>(_fightItems, StringComparer.Ordinal);
        // Ammunition the critters found here or had stored with them: where it was and what its top box missed then.
        var foundAmmo = fight.Combatants.Where(c => !c.IsPlayer && !c.DudeParty)
            .SelectMany(c => c.Ammunition.Where(a => _fightItems.ContainsKey(a.Key)).Select(a => (Critter: c.Id, Stack: a, Before: _fightItems[a.Key])))
            .Select(x => (x.Critter, x.Stack, x.Before, Missing: x.Before switch
            {
                FloorItem f when Current.Items.Source(f.OwnerKey, f.ItemKey) is { } source => Deficits(CurrentMap, source, Box(CurrentMap, source)).Container,
                StoredItemWith => _ammoDeficits.GetValueOrDefault((((StoredItemWith)x.Before).SourceMap, x.Stack.Key)).Container,
                _ => 0,
            })).ToArray();
        void Fail() => throw new InvalidOperationException("An item a critter used or picked up is no longer where the fight left it.");
        StoredItem StoredRow(StoredItemWith s) => _areas[s.SourceMap].Items.Stored.FirstOrDefault(r => s.Holds(r, CurrentMap))
            ?? throw new InvalidOperationException("A stored item is gone.");
        // A companion's find goes to its bag, which lives with its origin map (party:<key>).
        (int Map, string Owner)? Bag(string critter) =>
            fight.Combatants.FirstOrDefault(c => c.Id == critter) is { PartyMember: true } && CompanionAt(CurrentMap, critter) is { Origin: var origin }
                ? (origin, CompanionDestination(critter)) : null;
        for (int i = 0; i < fight.ItemMoves.Count; i++)
        {
            CritterItemMove move = fight.ItemMoves[i];
            FightItem item = where.GetValueOrDefault(move.ItemKey) ?? new OwnItem(move.CritterId, move.ItemKey);
            switch (move.Kind)
            {
                case CritterItemMoveKind.PickUp when item is GroundItemAt g:
                {
                    ItemTransferSession items = _areas[g.SourceMap].Items;
                    GroundItem row = items.CaptureGround().FirstOrDefault(r => r.OwnerKey == g.OwnerKey && r.ItemKey == g.ItemKey && r.Place == g.Place) ?? throw new InvalidOperationException("A ground item is gone.");
                    if (Bag(move.CritterId) is { } bag)
                    {
                        if (items.PickUp(row) != ItemTakeStatus.Ready) Fail();
                        items.Store(row.OwnerKey, row.ItemKey, row.Quantity, bag.Map, bag.Owner);
                        where[move.ItemKey] = new StoredItemWith(g.SourceMap, row.OwnerKey, row.ItemKey, move.CritterId, bag);
                    }
                    else if (g.SourceMap == CurrentMap && row.OwnerKey == move.CritterId && items.ReleasedQuantity(row.ItemKey) >= row.Quantity && items.Unrelease(row))
                        where[move.ItemKey] = new OwnItem(move.CritterId, row.ItemKey);
                    else
                    {
                        if (items.PickUp(row) != ItemTakeStatus.Ready) Fail();
                        items.Store(row.OwnerKey, row.ItemKey, row.Quantity, CurrentMap, move.CritterId);
                        where[move.ItemKey] = new StoredItemWith(g.SourceMap, row.OwnerKey, row.ItemKey, move.CritterId);
                    }
                    break;
                }
                case CritterItemMoveKind.PickUp when item is FloorItem f:
                {
                    if (!Current.Items.TakeForCritter(f.OwnerKey, f.ItemKey, move.Quantity)) Fail();
                    var bag = Bag(move.CritterId);
                    Current.Items.Store(f.OwnerKey, f.ItemKey, move.Quantity, bag?.Map ?? CurrentMap, bag?.Owner ?? move.CritterId);
                    where[move.ItemKey] = new StoredItemWith(CurrentMap, f.OwnerKey, f.ItemKey, move.CritterId, bag);
                    break;
                }
                case CritterItemMoveKind.Throw:
                {
                    var place = new ActorLocation(CurrentMap, move.Elevation, move.LandingHex, 0);
                    if (item is OwnItem own)
                    {
                        if (!Current.Items.ReleaseByCritter(own.Critter, own.ItemKey, place)) Fail();
                        where[$"thrown:{i}"] = new GroundItemAt(CurrentMap, own.Critter, own.ItemKey, place);
                    }
                    else if (item is StoredItemWith s)
                    {
                        ItemTransferSession items = _areas[s.SourceMap].Items;
                        items.Retrieve(StoredRow(s), 1);
                        if (items.Drop(s.OwnerKey, s.ItemKey, place) != ItemUseStatus.Ready) Fail();
                        where[$"thrown:{i}"] = new GroundItemAt(s.SourceMap, s.OwnerKey, s.ItemKey, place);
                    }
                    else Fail();
                    break;
                }
                case CritterItemMoveKind.Drug:
                case CritterItemMoveKind.Spend:
                    if (item is OwnItem mine) { if (!Current.Items.UseByCritter(mine.Critter, mine.ItemKey, move.Quantity)) Fail(); }
                    else if (item is StoredItemWith s)
                    {
                        ItemTransferSession items = _areas[s.SourceMap].Items;
                        items.Retrieve(StoredRow(s), move.Quantity);
                        if (items.ConsumeCarried(s.OwnerKey, s.ItemKey, move.Quantity) != ItemUseStatus.Ready) Fail();
                    }
                    else Fail();
                    break;
                default:
                    Fail();
                    break;
            }
        }
        foreach (var (critter, stack, before, missing) in foundAmmo) SettleFoundAmmo(critter, stack, before, where[stack.Key], missing, StoredRow);
        _fightItems.Clear();
    }

    /// <summary>
    /// Ammunition a critter found (on the ground, a floor item) or had stored with it, once the fight's moves are applied:
    /// the stack is stored with it, its emptied boxes are gone (weaponReload, _obj_destroy) and its partial top box misses
    /// what is left of the rounds spent, under the stored key's pool. A floor item's own missing rounds went with the stack.
    /// </summary>
    private void SettleFoundAmmo(string critter, CombatAmmo stack, FightItem before, FightItem after, int missing, Func<StoredItemWith, StoredItem> storedRow)
    {
        int used = stack.StartRounds - stack.Rounds;
        if (after is OwnItem own && Current.Items.Source(own.Critter, own.ItemKey) is { } ownSource)
        {
            if (used <= 0) return;
            var (p, c) = Deficits(CurrentMap, ownSource, Box(CurrentMap, ownSource));
            _ammoDeficits[(CurrentMap, ownSource.Key)] = (p, c + used);
            return;
        }
        if (after is not StoredItemWith { Destination: null } s) return;
        ItemTransferSession items = _areas[s.SourceMap].Items;
        MapObject source = items.Source(s.OwnerKey, s.ItemKey) ?? throw new InvalidOperationException("Found ammunition has no source.");
        int box = Box(s.SourceMap, source);
        if (box == 0) return;
        // The floor item's own missing rounds left with the whole stack (its MAP ammoQuantity no longer counts: none remain).
        if (before is FloorItem && _ammoDeficits.TryGetValue((CurrentMap, source.Key), out var floor))
        {
            if (floor.Player == 0) _ammoDeficits.Remove((CurrentMap, source.Key));
            else _ammoDeficits[(CurrentMap, source.Key)] = (floor.Player, 0);
        }
        string storedKey = $"stored:{s.SourceMap}:{critter}:{s.ItemKey}";
        missing += used;
        StoredItem row = storedRow(s);
        int empty = Math.Min(row.Quantity, missing / box);
        if (empty > 0)
        {
            items.Retrieve(row, empty);
            if (items.ConsumeCarried(s.OwnerKey, s.ItemKey, empty) != ItemUseStatus.Ready)
                throw new InvalidOperationException("An emptied ammunition box could not be dropped.");
            missing -= empty * box;
        }
        int left = items.Stored.FirstOrDefault(r => s.Holds(r, CurrentMap))?.Quantity ?? 0;
        if (left == 0 || missing <= 0) _ammoDeficits.Remove((s.SourceMap, storedKey));
        else _ammoDeficits[(s.SourceMap, storedKey)] = (0, missing);
    }

    // A critter's right hand as its last fight left it (CE keeps the wielded item's flag in its inventory): the item key
    // its next fight knows it by (its own, or stored:...), null for an empty hand.
    private readonly Dictionary<(int Map, string Critter), string?> _critterHands = new();

    /// <summary>
    /// A fight starts with the hand the last one left (<see cref="_critterHands"/>): the item it held, when it still carries
    /// it, with its ammunition; an empty hand, or a held item now gone, strikes naturally.
    /// </summary>
    private void KeepCritterHand(CombatantState foe, int map, MapObject critter)
    {
        if (_critterHands.TryGetValue((map, critter.Key), out string? key))
        {
            if (key != null && foe.CarriedWeapons.FirstOrDefault(w => w.ItemKey == key) is { } held)
            {
                foe.Weapon = held.Primary; foe.SecondMode = held.Secondary; foe.HeldItemKey = key;
                foe.SecondModeAnimates = held.SecondaryAnimates;
                if (foe.Ammunition.Count == 0) foe.Ammunition = CritterAmmunition(map, critter);
            }
            else
            {
                if (foe.HeldItemKey != null || foe.Weapon.IsItem) foe.Weapon = foe.NaturalWeapon ?? CombatWeapon.Unarmed();
                foe.SecondMode = null; foe.HeldItemKey = null;
            }
        }
        foe.HeldAtStart = foe.HeldItemKey;
    }

    // Applying a fight: a critter whose hand changed (it wielded another weapon, put its gun away, lost or threw what it
    // held) keeps that hand. A weapon it picked up here is stored with it now (stored:<map>:<critter>:<item>).
    private void KeepFightHands(CombatSession fight)
    {
        foreach (CombatantState foe in fight.Combatants.Where(c => !c.IsPlayer && !c.DudeParty && c.HeldItemKey != c.HeldAtStart))
        {
            string? key = foe.HeldItemKey;
            if (key != null && _fightItems.TryGetValue(key, out FightItem? item))
                key = item switch
                {
                    GroundItemAt g => $"stored:{g.SourceMap}:{foe.Id}:{g.ItemKey}",
                    FloorItem f => $"stored:{CurrentMap}:{foe.Id}:{f.ItemKey}",
                    StoredItemWith or OwnItem => key,
                    _ => null,
                };
            else if (key != null && Current.Map.FindObject(foe.Id)?.Inventory.Any(e => e.Object.Key == key) != true) continue;
            _critterHands[(CurrentMap, foe.Id)] = key;
        }
    }

    private SavedCritterHand[]? CaptureCritterHands() => _critterHands.Count == 0 ? null
        : _critterHands.OrderBy(p => p.Key.Map).ThenBy(p => p.Key.Critter, StringComparer.Ordinal).Select(p => new SavedCritterHand(p.Key.Map, p.Key.Critter, p.Value)).ToArray();

    private void RestoreCritterHands(SavedCritterHand[]? saved)
    {
        foreach (SavedCritterHand hand in saved ?? Array.Empty<SavedCritterHand>())
        {
            if (hand == null || string.IsNullOrWhiteSpace(hand.Critter) || !_areas.ContainsKey(hand.Map) || hand.Item is { Length: 0 }
                || !_critterHands.TryAdd((hand.Map, hand.Critter), hand.Item))
                throw new InvalidDataException("Checkpoint critter hands name an unknown area or repeat a critter.");
        }
    }

    private SavedCritterItems[]? CaptureCritterUsed()
    {
        var rows = Areas.Select(a => new SavedCritterItems(a.Map.Prefix.Header.MapIndex, a.Items.CaptureCritterUsed(),
            a.Items.CaptureReleased() is { Length: > 0 } released ? released : null)).Where(r => r.Rows.Length > 0 || r.Released != null).ToArray();
        return rows.Length == 0 ? null : rows;
    }

    private void RestoreCritterUsed(SavedCritterItems[]? saved)
    {
        var seen = new HashSet<int>();
        foreach (SavedCritterItems row in saved ?? Array.Empty<SavedCritterItems>())
        {
            if (row?.Rows == null || row.Released is { Length: 0 } || !seen.Add(row.Map) || !_areas.TryGetValue(row.Map, out WorldArea? area))
                throw new InvalidDataException("Checkpoint critter items name an unknown or repeated area.");
            area.Items.RestoreCritterUsed(row.Rows);
            if (row.Released != null) area.Items.RestoreReleased(row.Released);
        }
    }

    /// <summary>A critter of this map that may hold stored items it picked up.</summary>
    private bool CritterPickupDestination(int map, string owner) => _areas.TryGetValue(map, out var area)
        && area.Map.AllObjects.Any(o => o.Key == owner && o.Header.Pid >> 24 == 1);
}
