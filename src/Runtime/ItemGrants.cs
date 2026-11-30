using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed partial class ItemTransferSession
{
    // Granted misc items have their own checkpoint receipt. They still participate in ordinary chest custody.
    private sealed record Grant(string OwnerKey, MapObject Source, Prototype Prototype, int Quantity);
    private readonly Dictionary<string, Grant> _grants = new(StringComparer.Ordinal);

    internal bool HasElderGrant(string ownerKey, string capsKey, string flaskKey) => _grants.Count - _scriptGrants.Count == 2
        && GrantMatches(ownerKey, capsKey, ArroyoElderQuestProfile.ElderCapsAmount)
        && GrantMatches(ownerKey, flaskKey, ArroyoElderQuestProfile.FlaskQuantity);

    private bool GrantMatches(string ownerKey, string key, int quantity) =>
        _grants.TryGetValue(key, out var grant) && grant.OwnerKey == ownerKey && grant.Quantity == quantity
        && _taken.GetValueOrDefault(key) == new TakenItem(ownerKey, key, quantity)
        && !_uses.Values.Any(u => u.ItemKey == key) && !_consumed.ContainsKey(key);

    internal void GrantElderItems(string ownerKey, MapObject caps, MapObject flask, Prototype capsPrototype, Prototype flaskPrototype)
    {
        // The caller validates quest/source fingerprints and weight before entering this atomic mutation.
        if (_grants.Count != _scriptGrants.Count || _taken.ContainsKey(caps.Key) || _taken.ContainsKey(flask.Key) || caps.Key == flask.Key
            || !_owners.TryGetValue(ownerKey, out var owner)
            || !owner.Inventory.Any(e => e.Object == caps && e.Quantity == ArroyoElderQuestProfile.ElderCapsAmount)
            || caps.Header.Pid != ArroyoElderQuestProfile.CapsPid || flask.Header.Pid != ArroyoElderQuestProfile.FlaskPid
            || flask.Offset != -1 || !flask.Key.StartsWith("grant:elder:", StringComparison.Ordinal))
            throw new InvalidDataException("Elder item grant source is unavailable or already allocated.");
        var grants = new[] {
            new Grant(ownerKey, caps, capsPrototype, ArroyoElderQuestProfile.ElderCapsAmount),
            new Grant(ownerKey, flask, flaskPrototype, ArroyoElderQuestProfile.FlaskQuantity) };
        foreach (Grant grant in grants)
        {
            _grants.Add(grant.Source.Key, grant);
            _taken.Add(grant.Source.Key, new(ownerKey, grant.Source.Key, grant.Quantity));
        }
        Revision++;
    }

    // PRL-02 dialogue scripts: items an NPC hands over (its own MAP inventory entry) or creates (create_object_sid), and
    // carried units a script takes away. Both live in the script ledger (SavedScriptWorld), which re-applies them on load.
    private readonly HashSet<string> _scriptGrants = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConsumedItem> _scriptTaken = new(StringComparer.Ordinal);
    private int ScriptTakenQuantity(string itemKey) => _scriptTaken.GetValueOrDefault(itemKey)?.Quantity ?? 0;
    internal bool IsGrant(string key) => _grants.ContainsKey(key);
    internal bool IsScriptGrant(string key) => _scriptGrants.Contains(key);
    internal int GrantedQuantity(string key) => _grants.TryGetValue(key, out var grant) ? grant.Quantity : 0;
    internal MapObject? OwnerInventoryItem(string ownerKey, int pid) => _owners.GetValueOrDefault(ownerKey)?.Inventory
        .Where(e => e.Object.Header.Pid == pid).Select(e => e.Object).FirstOrDefault();
    internal int OwnerRemaining(string ownerKey, int pid) => _owners.GetValueOrDefault(ownerKey)?.Inventory.Where(e => e.Object.Header.Pid == pid)
        .Sum(e => e.Quantity - (_taken.GetValueOrDefault(e.Object.Key)?.Quantity ?? 0) - DestroyedQuantity(e.Object.Key)) ?? 0;
    private void IncludeGrantedStockInCorpseLoot(TakenItem taken)
    {
        if (IsScriptGrant(taken.ItemKey))
            _grants[taken.ItemKey] = _grants[taken.ItemKey] with { Quantity = taken.Quantity };
    }

    internal bool CanGrantBarterItem(string ownerKey, MapObject item, int quantity)
    {
        InventoryEntry? entry = _owners.GetValueOrDefault(ownerKey)?.Inventory.FirstOrDefault(row => row.Object == item);
        if (entry == null || quantity <= 0) return false;
        var taken = _taken.GetValueOrDefault(item.Key);
        return (taken == null || taken.OwnerKey == ownerKey && IsScriptGrant(item.Key))
            && quantity <= entry.Quantity - (taken?.Quantity ?? 0) - DestroyedQuantity(item.Key);
    }
    /// <summary>Adds units to a script grant (an NPC's own inventory item, or a created item with an offset of -1).</summary>
    /// <summary>Whether a script may grant <paramref name="ownerKey"/>'s items (see <see cref="GrantScriptItem"/>).</summary>
    // KLA-001 slice 35: scripted scenery may create items too (the Mall's Highwayman, kscorveg's use_p_proc).
    internal bool CanGrantScriptItem(string ownerKey, bool created) => _owners.ContainsKey(ownerKey) || created && (_critters.Contains(ownerKey) || _scriptedScenery.Contains(ownerKey));
    internal void GrantScriptItem(string ownerKey, MapObject source, Prototype prototype, int quantity)
    {
        bool created = source.Offset == -1 && source.Key.StartsWith("grant:script:", StringComparison.Ordinal);
        // A created item (create_object) may come from any critter of the MAP, even one the MAP gives no inventory (KLA-001:
        // Klamath's merchants keep their goods in boxes); an NPC's own item still needs that NPC's MAP inventory.
        if (quantity <= 0 || !_owners.ContainsKey(ownerKey) && !(created && (_critters.Contains(ownerKey) || _scriptedScenery.Contains(ownerKey))))
            throw new InvalidDataException("Script item grant owner or quantity is invalid.");
        bool owned = _owners.TryGetValue(ownerKey, out var holder) && holder.Inventory.Any(e => e.Object == source);
        if (created == owned || prototype.Pid != source.Header.Pid || prototype.Type != 0) throw new InvalidDataException("Script item grant source is invalid.");
        int total = quantity + (_grants.TryGetValue(source.Key, out var existing) ? existing.Quantity : 0);
        if (existing != null && (existing.OwnerKey != ownerKey || !_scriptGrants.Contains(source.Key))) throw new InvalidDataException("Script grant collides with another grant.");
        if (owned && total > holder!.Inventory.Where(e => e.Object == source).Sum(e => e.Quantity) - DestroyedQuantity(source.Key))
            throw new InvalidDataException("Script grant exceeds the NPC's inventory.");
        if (existing == null && _taken.ContainsKey(source.Key)) throw new InvalidDataException("Script grant source was already taken.");
        _grants[source.Key] = new Grant(ownerKey, source, prototype, total);
        _taken[source.Key] = new(ownerKey, source.Key, total);
        _scriptGrants.Add(source.Key); Revision++;
    }
    /// <summary>Takes carried units away for a script: a script grant shrinks; a collected item gets a script-taken row.</summary>
    internal bool TakeForScript(string itemKey, int quantity)
    {
        if (quantity <= 0 || !_taken.TryGetValue(itemKey, out var row) || CarriedQuantity(itemKey) < quantity) return false;
        if (_scriptGrants.Contains(itemKey))
        {
            var grant = _grants[itemKey]; int left = grant.Quantity - quantity;
            if (left < UsedQuantity(itemKey)) return false;
            if (left == 0) { _grants.Remove(itemKey); _taken.Remove(itemKey); _scriptGrants.Remove(itemKey); }
            else { _grants[itemKey] = grant with { Quantity = left }; _taken[itemKey] = row with { Quantity = left }; }
        }
        else _scriptTaken[itemKey] = new(row.OwnerKey, itemKey, quantity + ScriptTakenQuantity(itemKey));
        Revision++; return true;
    }
    internal (string Owner, int Pid, int Quantity, bool Created, string Key)[] ScriptGrantRows() => _scriptGrants.Select(k => _grants[k])
        .Select(g => (g.OwnerKey, g.Source.Header.Pid, g.Quantity, g.Source.Offset == -1, g.Source.Key)).ToArray();
    /// <summary>Owner of items a MAP script created on the floor (argarden's herbs): no container, the MAP itself.</summary>
    internal const string SpawnOwnerPrefix = "spawn:";
    /// <summary>
    /// An item a MAP script created and moved to a floor hex (create_object_sid + move_to): a script grant whose units all
    /// lie on the ground, so it is picked up like any dropped item. <paramref name="place"/> null restores the grant alone
    /// (the ground rows come back with the area's ground block).
    /// </summary>
    internal void SpawnScriptItem(MapObject source, Prototype prototype, int quantity, ActorLocation? place)
    {
        string owner = SpawnOwnerPrefix + MapId;
        _grants.TryGetValue(source.Key, out var existing);
        if (quantity <= 0 || source.Offset != -1 || !source.Key.StartsWith("grant:script:", StringComparison.Ordinal)
            || existing != null && (existing.OwnerKey != owner || place == null) || prototype.Pid != source.Header.Pid || prototype.Type != 0
            || place is { } p && (!HexNavigation.Valid(p.Hex) || p.Map != MapId))
            throw new InvalidDataException("Script floor item is invalid or already exists.");
        // One stack per PID, as CE stacks identical items; each placement is its own ground row (rows at one hex merge).
        int total = quantity + (existing?.Quantity ?? 0);
        _grants[source.Key] = new Grant(owner, existing?.Source ?? source, prototype, total);
        _taken[source.Key] = new(owner, source.Key, total);
        _scriptGrants.Add(source.Key);
        if (place != null)
        {
            var spot = place with { Rotation = 0 };
            int index = _ground.FindIndex(g => g.ItemKey == source.Key && g.Place == spot);
            if (index >= 0) _ground[index] = _ground[index] with { Quantity = checked(_ground[index].Quantity + quantity) };
            else _ground.Add(new GroundItem(owner, source.Key, quantity, spot));
        }
        Revision++;
    }
    internal int GroundUnitsAt(int pid, int elevation, int hex) => _ground.Where(g => g.Place.Hex == hex && g.Place.Elevation == elevation
        && (_grants.TryGetValue(g.ItemKey, out var grant) ? grant.Source.Header.Pid : _owners.GetValueOrDefault(g.OwnerKey)?.Inventory
            .FirstOrDefault(e => e.Object.Key == g.ItemKey)?.Object.Header.Pid) == pid).Sum(g => g.Quantity);
    internal ConsumedItem[] CaptureScriptTaken() => _scriptTaken.Values.OrderBy(c => c.ItemKey, StringComparer.Ordinal).ToArray();
    internal void RestoreScriptTaken(ConsumedItem[] rows)
    {
        _scriptTaken.Clear();
        foreach (var row in rows)
        {
            if (row?.OwnerKey == null || row.ItemKey == null || row.Quantity <= 0 || _taken.GetValueOrDefault(row.ItemKey)?.OwnerKey != row.OwnerKey
                || _scriptGrants.Contains(row.ItemKey) || !_scriptTaken.TryAdd(row.ItemKey, row) || CarriedQuantity(row.ItemKey) < 0)
                throw new InvalidDataException("Script-taken item source or quantity is invalid.");
        }
        Revision++;
    }
    internal void RestoreScriptConsumed(IEnumerable<ConsumedItem> rows, Func<Prototype?, bool> consumable)
    {
        foreach (var row in rows)
        {
            if (row?.ItemKey == null || !IsScriptGrant(row.ItemKey) || !_grants.TryGetValue(row.ItemKey, out var grant)
                || row.OwnerKey != grant.OwnerKey || row.Quantity <= 0 || row.Quantity > CarriedQuantity(row.ItemKey)
                || !consumable(grant.Prototype) || !_consumed.TryAdd(row.ItemKey, row))
                throw new InvalidDataException("Consumed script item source or quantity is invalid.");
        }
    }

    // KLA-001 4b: units a box's own restock created inside it (a Klamath merchant box). One row per box and PID, keyed by the
    // created item (grant:script:{map}:{box}:{pid}); buying moves units out of the row into a script grant to the dude.
    private sealed record BoxStock(string OwnerKey, MapObject Source, Prototype Prototype, int Quantity);
    private readonly Dictionary<string, BoxStock> _boxStock = new(StringComparer.Ordinal);
    internal bool IsBoxStock(string key) => _boxStock.ContainsKey(key);
    internal int BoxStockQuantity(string key) => _boxStock.TryGetValue(key, out var row) ? row.Quantity : 0;
    internal string? BoxStockOwner(string key) => _boxStock.TryGetValue(key, out var row) ? row.OwnerKey : null;
    internal void AddBoxStock(string ownerKey, MapObject source, Prototype prototype, int quantity)
    {
        if (!_owners.TryGetValue(ownerKey, out var owner) || owner.Header.Pid >> 24 != 0)
            throw new InvalidDataException("Box stock needs a container.");
        AddCreatedStock(ownerKey, source, prototype, quantity);
    }

    internal void AddMerchantWeapon(MapObject npc, MapObject source, Prototype prototype)
    {
        if (!_critters.Contains(npc.Key) || IsBoxStock(source.Key))
            throw new InvalidDataException("Duplicate or invalid Klamath combat weapon.");
        _owners.TryAdd(npc.Key, npc);
        _bodies.Add(npc.Key);
        AddCreatedStock(npc.Key, source, prototype, 1);
    }

    private void AddCreatedStock(string ownerKey, MapObject source, Prototype prototype, int quantity)
    {
        if (quantity <= 0 || prototype.Pid != source.Header.Pid
            || prototype.Type != 0 || source.Offset != -1 || !source.Key.StartsWith("grant:script:", StringComparison.Ordinal)
            || _boxStock.TryGetValue(source.Key, out var existing) && existing.OwnerKey != ownerKey
            || _grants.TryGetValue(source.Key, out var grant) && grant.OwnerKey != ownerKey)
            throw new InvalidDataException("Box stock owner or source is invalid.");
        _boxStock[source.Key] = new(ownerKey, existing?.Source ?? source, prototype, checked((existing?.Quantity ?? 0) + quantity));
        Revision++;
    }
    internal bool TakeBoxStock(string key, int quantity)
    {
        if (quantity <= 0 || !_boxStock.TryGetValue(key, out var row) || row.Quantity < quantity) return false;
        if (row.Quantity == quantity) _boxStock.Remove(key); else _boxStock[key] = row with { Quantity = row.Quantity - quantity };
        Revision++; return true;
    }
    internal (string Owner, int Pid, int Quantity)[] CaptureBoxStock(bool merchantWeapons = false) => _boxStock.Values
        .Where(s => _bodies.Contains(s.OwnerKey) == merchantWeapons).OrderBy(s => s.OwnerKey, StringComparer.Ordinal)
        .ThenBy(s => s.Source.Header.Pid).Select(s => (s.OwnerKey, s.Source.Header.Pid, s.Quantity)).ToArray();

    /// <summary>A Klamath merchant's verified box (KLA-001), by NPC key; null for anyone else. Set by the world.</summary>
    internal Func<string, string?>? MerchantBoxOf { get; set; }
    private readonly HashSet<string> _klamathMerchants = new(StringComparer.Ordinal);
    private readonly HashSet<string> _movedInventories = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _merchantBoxRecipients = new(StringComparer.Ordinal);
    /// <summary>A verified merchant's body can be looted even when the MAP gives it no inventory.</summary>
    internal void RegisterMerchantBody(MapObject npc)
    {
        if (npc.Header.Pid >> 24 != 1) throw new InvalidDataException("Not a Klamath critter.");
        _klamathMerchants.Add(npc.Key);
        _owners.TryAdd(npc.Key, npc); _bodies.Add(npc.Key);
    }
    /// <summary>CE talk_p_proc's move_obj_inven_to_obj(self_obj, box) after end_dialogue: the merchant's own goods go to its box.</summary>
    internal void MoveInventoryToBox(string npc)
    {
        if (MerchantBoxOf?.Invoke(npc) == null || !_owners.ContainsKey(npc)) throw new InvalidDataException("Inventory move to an unverified box.");
        if (_movedInventories.Add(npc)) Revision++;
    }
    internal void ClearKlamathMerchantState()
    {
        if (_boxStock.Count == 0 && _movedInventories.Count == 0 && _destroyedGoods.Count == 0 && _merchantBoxRecipients.Count == 0) return;
        _boxStock.Clear(); _movedInventories.Clear(); _destroyedGoods.Clear(); _merchantBoxRecipients.Clear(); Revision++;
    }

    // KLA-001: a merchant's own MAP goods that its box's restock destroyed as surplus once a talk had moved them there.
    private readonly Dictionary<string, ConsumedItem> _destroyedGoods = new(StringComparer.Ordinal);
    private int DestroyedQuantity(string itemKey) => (_destroyedGoods.GetValueOrDefault(itemKey)?.Quantity ?? 0)
        + (_critterUsed.GetValueOrDefault(itemKey)?.Quantity ?? 0);

    // Units a critter used up in a fight leave its own inventory: drugs it took (_ai_check_drugs: itemRemove, _obj_destroy)
    // and weapons it threw (_action_ranged: itemRemove).
    private readonly Dictionary<string, ConsumedItem> _critterUsed = new(StringComparer.Ordinal);
    /// <summary>A critter used up units of an item of its own MAP inventory (a drug or a throw in a fight); false when it holds fewer.</summary>
    internal bool UseByCritter(string critter, string itemKey, int quantity)
    {
        if (quantity <= 0 || !_bodies.Contains(critter) || Balance(critter, itemKey) is not { Remaining: var remaining } || remaining < quantity) return false;
        _critterUsed[itemKey] = new(critter, itemKey, quantity + (_critterUsed.GetValueOrDefault(itemKey)?.Quantity ?? 0)); Revision++;
        return true;
    }
    internal ConsumedItem[] CaptureCritterUsed() => _critterUsed.Values.OrderBy(c => c.ItemKey, StringComparer.Ordinal).ToArray();
    /// <summary>Before body loot: each row stays within the critter's MAP inventory less what was taken from it.</summary>
    internal void RestoreCritterUsed(IEnumerable<ConsumedItem> rows)
    {
        foreach (var row in rows)
        {
            if (row?.OwnerKey == null || row.ItemKey == null || row.Quantity <= 0 || !_bodies.Contains(row.OwnerKey)
                || _owners[row.OwnerKey].Inventory.FirstOrDefault(e => e.Object.Key == row.ItemKey) is not { } entry
                || row.Quantity + (_taken.GetValueOrDefault(row.ItemKey)?.Quantity ?? 0) + DestroyedQuantity(row.ItemKey) > entry.Quantity
                || !_critterUsed.TryAdd(row.ItemKey, row))
                throw new InvalidDataException("Checkpoint item a critter used is invalid.");
        }
        Revision++;
    }
    /// <summary>A living merchant's own goods in <paramref name="box"/> (moved there by a talk), with the units left.</summary>
    internal (string Npc, MapObject Item, int Remaining)[] MovedGoods(string box) => _movedInventories
        .Where(npc => MerchantBoxOf?.Invoke(npc) == box)
        .OrderBy(npc => npc, StringComparer.Ordinal)
        .SelectMany(npc => _owners[npc].Inventory.Select(e => (npc, e.Object, e.Quantity - (_taken.GetValueOrDefault(e.Object.Key)?.Quantity ?? 0) - DestroyedQuantity(e.Object.Key))))
        .Where(g => g.Item3 > 0).ToArray();
    /// <summary>The restock destroys units of a merchant's own good that sit in its box.</summary>
    internal void DestroyMovedGoods(string npc, string itemKey, int quantity)
    {
        if (quantity <= 0 || MovedGoods(MerchantBoxOf?.Invoke(npc) ?? "").FirstOrDefault(g => g.Npc == npc && g.Item.Key == itemKey) is not { Item: not null } good
            || good.Remaining < quantity) throw new InvalidDataException("The restock destroys a merchant good its box does not hold.");
        _destroyedGoods[itemKey] = new(npc, itemKey, quantity + DestroyedQuantity(itemKey)); Revision++;
    }
    internal ConsumedItem[] CaptureDestroyedGoods() => _destroyedGoods.Values.OrderBy(d => d.ItemKey, StringComparer.Ordinal).ToArray();
    /// <summary>After the grants, body loot and moved inventories: the units stay within the merchant's MAP inventory.</summary>
    internal void RestoreDestroyedGoods(IEnumerable<ConsumedItem> rows)
    {
        foreach (var row in rows)
        {
            if (row?.OwnerKey == null || row.ItemKey == null || row.Quantity <= 0 || !_movedInventories.Contains(row.OwnerKey)
                || MerchantBoxOf?.Invoke(row.OwnerKey) == null || _owners[row.OwnerKey].Inventory.FirstOrDefault(e => e.Object.Key == row.ItemKey) is not { } entry
                || row.Quantity + (_taken.GetValueOrDefault(row.ItemKey)?.Quantity ?? 0) > entry.Quantity || !_destroyedGoods.TryAdd(row.ItemKey, row))
                throw new InvalidDataException("Checkpoint destroyed merchant good is invalid.");
        }
        Revision++;
    }
    internal string[] CaptureMovedInventories() => _movedInventories.OrderBy(k => k, StringComparer.Ordinal).ToArray();
    /// <summary>The box whose goods a dead merchant's corpse holds; null while it lives.</summary>
    internal string? DeadMerchantBox(string npc) =>
        MerchantBoxOf?.Invoke(npc) is { } box && DeadMerchantOf(box) == npc ? box : null;
    internal bool IsDeadMerchantBox(string box) => DeadMerchantOf(box) != null;
    private string? DeadMerchantOf(string box) => _merchantBoxRecipients.GetValueOrDefault(box);
    internal void ReceiveMerchantBox(string npc)
    {
        if (MerchantBoxOf?.Invoke(npc) is { } box && _merchantBoxRecipients.TryAdd(box, npc)) Revision++;
    }
    internal string[] CaptureMerchantBoxRecipients() => _merchantBoxRecipients.Values.OrderBy(k => k, StringComparer.Ordinal).ToArray();
    internal void RestoreMerchantBoxRecipient(string npc)
    {
        if (MerchantBoxOf?.Invoke(npc) is not { } box || CorpseHex?.Invoke(npc) == null || !_merchantBoxRecipients.TryAdd(box, npc))
            throw new InvalidDataException("Checkpoint merchant box recipient is not a unique corpse for the box.");
    }
    /// <summary>Looting box goods from a dead merchant: the units leave the stock row as a created grant from the box.</summary>
    internal ItemTakeStatus CanTakeCorpseStock(string ownerKey, string key, int quantity, ActorLocation actor, HexNavigation navigation, bool moving)
    {
        if (CorpseStockOwner(ownerKey, key) == null) return ItemTakeStatus.NoItem;
        if (quantity <= 0 || quantity > BoxStockQuantity(key)) return ItemTakeStatus.InvalidQuantity;
        return InteractionStatus(_owners[ownerKey], actor, navigation, moving);
    }
    internal void TakeCorpseStock(string ownerKey, string key, int quantity)
    {
        var row = _boxStock[key];
        if (CorpseStockOwner(ownerKey, key) != row.OwnerKey || !TakeBoxStock(key, quantity)) throw new InvalidDataException("Stale corpse stock take.");
        GrantScriptItem(row.OwnerKey, row.Source, row.Prototype, quantity);
    }
    internal string? CorpseStockOwner(string corpse, string key) => BoxStockOwner(key) is { } owner
        && (owner == DeadMerchantBox(corpse) || owner == corpse && CorpseHex?.Invoke(corpse) != null) ? owner : null;

    internal (string Npc, MapObject Item, int Remaining)? CorpseMovedGood(string corpse, string key) =>
        DeadMerchantBox(corpse) is { } box && MovedGoods(box).FirstOrDefault(g => g.Item.Key == key) is { Item: not null } good ? good : null;

    internal bool HasMerchantCorpseStock(string corpse) => DeadMerchantBox(corpse) != null
        || CorpseHex?.Invoke(corpse) != null && _boxStock.Values.Any(s => s.OwnerKey == corpse);

    internal void ClearScriptItems()
    {
        foreach (string key in _scriptGrants) { _grants.Remove(key); _taken.Remove(key); }
        _scriptGrants.Clear(); _scriptTaken.Clear(); _boxStock.Clear(); Revision++;
    }
}
